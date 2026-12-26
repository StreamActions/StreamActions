/*
 * This file is part of StreamActions.
 * Copyright © 2019-2026 StreamActions Team (streamactions.github.io)
 *
 * StreamActions is free software: you can redistribute it and/or modify
 * it under the terms of the GNU Affero General Public License as published by
 * the Free Software Foundation, either version 3 of the License, or
 * (at your option) any later version.
 *
 * StreamActions is distributed in the hope that it will be useful,
 * but WITHOUT ANY WARRANTY; without even the implied warranty of
 * MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
 * GNU Affero General Public License for more details.
 *
 * You should have received a copy of the GNU Affero General Public License
 * along with StreamActions.  If not, see <https://www.gnu.org/licenses/>.
 */

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using StreamActions.Core.Configuration;
using StreamActions.Core.Workspaces;
using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;

namespace StreamActions.Core.Plugins;

/// <summary>
/// Periodically polls enabled signed plugin repositories with conditional <c>If-None-Match</c> (<c>ETag</c>) requests
/// and computes available SemVer + <c>pluginApiVersion</c>-compatible updates for installed external plugins.
/// </summary>
public sealed partial class PluginRepositoryUpdateScanner : IPluginRepositoryUpdateScanner, IHostedService, IDisposable
{
    /// <summary>
    /// Default scan interval in minutes when <see cref="IInstanceSettingsService"/> is unavailable.
    /// </summary>
    private const int _defaultScanIntervalMinutes = 360;

    /// <summary>
    /// Backing store for configured repositories and trusted publisher keys.
    /// </summary>
    private readonly IPluginRepositoryStore _repositoryStore;

    /// <summary>
    /// Repository manager providing verified feed fetches and installed plugin discovery.
    /// </summary>
    private readonly PluginRepositoryManager _repositoryManager;

    /// <summary>
    /// Host bootstrap options providing immutable security policy ceilings.
    /// </summary>
    private readonly IOptions<BootstrapOptions> _bootstrapOptions;

    /// <summary>
    /// Time provider driving both <see cref="PeriodicTimer"/> scheduling and snapshot timestamps.
    /// </summary>
    private readonly TimeProvider _timeProvider;

    /// <summary>
    /// Logger for background scan diagnostics.
    /// </summary>
    private readonly ILogger<PluginRepositoryUpdateScanner> _logger;

    /// <summary>
    /// Optional instance settings service controlling auto-scan enablement and interval.
    /// </summary>
    private readonly IInstanceSettingsService? _instanceSettingsService;

    /// <summary>
    /// Effective host plugin SDK API version used to filter compatible updates.
    /// </summary>
    private readonly Version _hostApiVersion;

    /// <summary>
    /// Effective running host semantic version used for <c>minHostVersion</c> filtering.
    /// </summary>
    private readonly Version _hostVersion;

    /// <summary>
    /// Cached verified repository indexes keyed by repository identifier for <c>304 Not Modified</c> reuse.
    /// </summary>
    private readonly ConcurrentDictionary<string, CachedVerifiedIndex> _cachedIndexes = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Gate serializing on-demand and periodic repository scans.
    /// </summary>
    private readonly SemaphoreSlim _scanGate = new(1, 1);

    /// <summary>
    /// Latest computed plugin update snapshot.
    /// </summary>
    private PluginUpdateAvailabilitySnapshot _latestSnapshot = new([], LastCheckedAtUtc: null);

    /// <summary>
    /// Cancellation source stopping the background timer loop on host shutdown.
    /// </summary>
    private CancellationTokenSource? _stoppingCts;

    /// <summary>
    /// Running background periodic timer loop task.
    /// </summary>
    private Task? _backgroundTask;

    /// <summary>
    /// Disposal state flag (<c>0</c> active, <c>1</c> disposed).
    /// </summary>
    private int _disposed;

    /// <summary>
    /// Optional test hook signaled whenever a scan iteration finishes.
    /// </summary>
    internal event Action? ScanCompletedForTests;

    /// <summary>
    /// Initializes a new instance of the <see cref="PluginRepositoryUpdateScanner"/> class for dependency injection.
    /// </summary>
    /// <param name="repositoryStore">The repository and trusted key persistence store.</param>
    /// <param name="repositoryManager">The plugin repository manager.</param>
    /// <param name="bootstrapOptions">The host bootstrap options.</param>
    /// <param name="timeProvider">The time provider.</param>
    /// <param name="logger">The logger instance.</param>
    /// <param name="instanceSettingsService">Optional instance settings service.</param>
    [ActivatorUtilitiesConstructor]
    public PluginRepositoryUpdateScanner(
        IPluginRepositoryStore repositoryStore,
        PluginRepositoryManager repositoryManager,
        IOptions<BootstrapOptions> bootstrapOptions,
        TimeProvider timeProvider,
        ILogger<PluginRepositoryUpdateScanner> logger,
        IInstanceSettingsService? instanceSettingsService = null)
        : this(
            repositoryStore,
            repositoryManager,
            bootstrapOptions,
            timeProvider,
            logger,
            instanceSettingsService,
            hostApiVersion: null,
            hostVersion: null)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="PluginRepositoryUpdateScanner"/> class with explicit version overrides for tests.
    /// </summary>
    /// <param name="repositoryStore">The repository and trusted key persistence store.</param>
    /// <param name="repositoryManager">The plugin repository manager.</param>
    /// <param name="bootstrapOptions">The host bootstrap options.</param>
    /// <param name="timeProvider">The time provider.</param>
    /// <param name="logger">The logger instance.</param>
    /// <param name="instanceSettingsService">Optional instance settings service.</param>
    /// <param name="hostApiVersion">Optional host plugin SDK API version override.</param>
    /// <param name="hostVersion">Optional host semantic version override.</param>
    internal PluginRepositoryUpdateScanner(
        IPluginRepositoryStore repositoryStore,
        PluginRepositoryManager repositoryManager,
        IOptions<BootstrapOptions> bootstrapOptions,
        TimeProvider timeProvider,
        ILogger<PluginRepositoryUpdateScanner> logger,
        IInstanceSettingsService? instanceSettingsService = null,
        Version? hostApiVersion = null,
        Version? hostVersion = null)
    {
        ArgumentNullException.ThrowIfNull(repositoryStore);
        ArgumentNullException.ThrowIfNull(repositoryManager);
        ArgumentNullException.ThrowIfNull(bootstrapOptions);
        ArgumentNullException.ThrowIfNull(timeProvider);
        ArgumentNullException.ThrowIfNull(logger);

        this._repositoryStore = repositoryStore;
        this._repositoryManager = repositoryManager;
        this._bootstrapOptions = bootstrapOptions;
        this._timeProvider = timeProvider;
        this._logger = logger;
        this._instanceSettingsService = instanceSettingsService;
        this._hostApiVersion = hostApiVersion ?? PluginHostEnvironment.DefaultHostApiVersion;
        this._hostVersion = hostVersion ?? PluginHostEnvironment.DefaultHostApiVersion;
    }

    /// <inheritdoc/>
    public ValueTask<PluginUpdateAvailabilitySnapshot> GetLatestSnapshotAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return ValueTask.FromResult(Volatile.Read(ref this._latestSnapshot));
    }

    /// <inheritdoc/>
    public async ValueTask<PluginUpdateAvailabilitySnapshot> ScanNowAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref this._disposed) != 0, this);
        await this._scanGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return await this.ScanInternalAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _ = this._scanGate.Release();
            this.ScanCompletedForTests?.Invoke();
        }
    }

    /// <inheritdoc/>
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref this._disposed) != 0, this);
        cancellationToken.ThrowIfCancellationRequested();

        CancellationTokenSource nextCts = new();
        CancellationToken stoppingToken = nextCts.Token;
        CancellationTokenSource? previousCts = Interlocked.Exchange(ref this._stoppingCts, nextCts);
        if (previousCts is not null)
        {
            try
            {
                await previousCts.CancelAsync().ConfigureAwait(false);
            }
            finally
            {
                previousCts.Dispose();
            }
        }

        if (Volatile.Read(ref this._disposed) != 0)
        {
            if (Interlocked.CompareExchange(ref this._stoppingCts, null, nextCts) == nextCts)
            {
                try
                {
                    await nextCts.CancelAsync().ConfigureAwait(false);
                }
                finally
                {
                    nextCts.Dispose();
                }
            }

            ObjectDisposedException.ThrowIf(true, this);
        }

        this._backgroundTask = this.RunPeriodicLoopAsync(stoppingToken);
    }

    /// <inheritdoc/>
    public async Task StopAsync(CancellationToken cancellationToken)
    {
        CancellationTokenSource? stoppingCts = Interlocked.Exchange(ref this._stoppingCts, null);
        Task? backgroundTask = Interlocked.Exchange(ref this._backgroundTask, null);

        if (stoppingCts is null)
        {
            return;
        }

        try
        {
            await stoppingCts.CancelAsync().ConfigureAwait(false);
            if (backgroundTask is not null)
            {
                try
                {
                    await backgroundTask.WaitAsync(cancellationToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    // Expected during shutdown cancellation.
                }
            }
        }
        finally
        {
            stoppingCts.Dispose();
        }
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        if (Interlocked.Exchange(ref this._disposed, 1) != 0)
        {
            return;
        }

        CancellationTokenSource? stoppingCts = Interlocked.Exchange(ref this._stoppingCts, null);
        _ = Interlocked.Exchange(ref this._backgroundTask, null);

        if (stoppingCts is not null)
        {
            try
            {
                stoppingCts.Cancel();
            }
            finally
            {
                stoppingCts.Dispose();
            }
        }

        this._scanGate.Dispose();
    }

    /// <summary>
    /// Runs the periodic background timer loop using <see cref="PeriodicTimer"/> and <see cref="TimeProvider"/>.
    /// </summary>
    /// <param name="cancellationToken">Token canceled when the host shuts down.</param>
    /// <returns>A <see cref="Task"/> representing the background loop.</returns>
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Background periodic timer ticks must isolate unexpected failures so future scans continue.")]
    private async Task RunPeriodicLoopAsync(CancellationToken cancellationToken)
    {
        try
        {
            int currentIntervalMinutes = _defaultScanIntervalMinutes;
            try
            {
                currentIntervalMinutes = await this.GetEffectiveIntervalMinutesAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                return;
            }
            catch (ObjectDisposedException) when (cancellationToken.IsCancellationRequested || Volatile.Read(ref this._disposed) != 0)
            {
                return;
            }
            catch (Exception ex)
            {
                LogPeriodicScanFailed(this._logger, ex);
            }

            using PeriodicTimer timer = new(TimeSpan.FromMinutes(currentIntervalMinutes), this._timeProvider);

            while (await timer.WaitForNextTickAsync(cancellationToken).ConfigureAwait(false))
            {
                try
                {
                    (bool autoScanEnabled, int nextIntervalMinutes) = await this.GetScanSettingsAsync(cancellationToken).ConfigureAwait(false);
                    if (nextIntervalMinutes != currentIntervalMinutes)
                    {
                        currentIntervalMinutes = nextIntervalMinutes;
                        timer.Period = TimeSpan.FromMinutes(currentIntervalMinutes);
                    }

                    if (!autoScanEnabled || this._bootstrapOptions.Value.Security.DisableExternalPlugins)
                    {
                        continue;
                    }

                    _ = await this.ScanNowAsync(cancellationToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (ObjectDisposedException) when (cancellationToken.IsCancellationRequested || Volatile.Read(ref this._disposed) != 0)
                {
                    return;
                }
                catch (Exception ex)
                {
                    LogPeriodicScanFailed(this._logger, ex);
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Normal shutdown.
        }
    }

    /// <summary>
    /// Performs the serialized repository poll, conditional <c>ETag</c> reuse, signature verification, and update comparison.
    /// </summary>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The refreshed <see cref="PluginUpdateAvailabilitySnapshot"/>.</returns>
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "A single failing repository feed must not abort update scans for other feeds.")]
    private async ValueTask<PluginUpdateAvailabilitySnapshot> ScanInternalAsync(CancellationToken cancellationToken)
    {
        BootstrapOptions bootstrap = this._bootstrapOptions.Value;
        DateTimeOffset now = this._timeProvider.GetUtcNow();

        if (bootstrap.Security.DisableExternalPlugins)
        {
            PluginUpdateAvailabilitySnapshot disabledSnapshot = new([], now);
            Volatile.Write(ref this._latestSnapshot, disabledSnapshot);
            return disabledSnapshot;
        }

        IReadOnlyList<InstalledPluginInfo> installed = await this._repositoryManager
            .GetInstalledPluginsAsync(cancellationToken)
            .ConfigureAwait(false);

        List<InstalledPluginInfo> externalInstalled =
        [
            .. installed.Where(static p => !p.IsBuiltIn && p.PendingOperation != StagedPluginOperation.Install),
        ];

        IReadOnlyList<PluginRepositorySource> repositories = await this._repositoryStore
            .GetRepositoriesAsync(cancellationToken)
            .ConfigureAwait(false);
        IReadOnlyList<PluginTrustedKey> trustedKeys = await this._repositoryStore
            .GetTrustedKeysAsync(cancellationToken)
            .ConfigureAwait(false);

        List<PluginRepositoryIndex> activeIndexes = [];
        foreach (PluginRepositorySource repository in repositories)
        {
            if (!repository.IsEnabled)
            {
                continue;
            }

            try
            {
                string? ifNoneMatch = null;
                if (this._cachedIndexes.TryGetValue(repository.Id, out CachedVerifiedIndex? cached)
                    && string.Equals(cached.IndexUrl, repository.IndexUrl, StringComparison.Ordinal))
                {
                    ifNoneMatch = cached.ETag ?? repository.ETag;
                }

                (bool success, PluginRepositoryIndex? index, string? responseETag, string? error) = await this._repositoryManager
                    .FetchVerifiedIndexAsync(
                        repository,
                        trustedKeys,
                        bootstrap.Security.PluginSignaturePolicy,
                        cancellationToken,
                        ifNoneMatch)
                    .ConfigureAwait(false);

                if (!success)
                {
                    if (!string.IsNullOrWhiteSpace(error))
                    {
                        LogRepositoryScanFailed(this._logger, repository.Id, error);
                    }

                    continue;
                }

                if (index is not null)
                {
                    this._cachedIndexes[repository.Id] = new CachedVerifiedIndex(repository.IndexUrl, responseETag, index);
                    activeIndexes.Add(index);
                }
                else if (cached is not null)
                {
                    // 304 Not Modified: reuse cached verified index.
                    activeIndexes.Add(cached.Index);
                }
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                LogRepositoryScanFailed(this._logger, repository.Id, ex.Message);
            }
        }

        string hostVersionString = this._hostVersion.ToString(3);
        Dictionary<string, AvailablePluginUpdate> bestUpdatesByPluginId = new(StringComparer.OrdinalIgnoreCase);

        foreach (InstalledPluginInfo plugin in externalInstalled)
        {
            if (!PluginArchiveValidator.TryParseSemVer(plugin.Version, out _))
            {
                continue;
            }

            foreach (PluginRepositoryIndex index in activeIndexes)
            {
                PluginRepositoryPackageEntry? package = index.Packages.FirstOrDefault(
                    p => string.Equals(p.Id, plugin.Id, StringComparison.OrdinalIgnoreCase));
                if (package?.Versions is null)
                {
                    continue;
                }

                foreach (PluginRepositoryVersionEntry candidate in package.Versions)
                {
                    if (!PluginRepositoryManager.IsVersionCompatible(candidate, this._hostApiVersion, hostVersionString, out _))
                    {
                        continue;
                    }

                    if (PluginArchiveValidator.CompareSemVer(candidate.Version, plugin.Version) <= 0)
                    {
                        continue;
                    }

                    if (!bestUpdatesByPluginId.TryGetValue(plugin.Id, out AvailablePluginUpdate? currentBest)
                        || PluginArchiveValidator.CompareSemVer(candidate.Version, currentBest.LatestVersion) > 0)
                    {
                        bestUpdatesByPluginId[plugin.Id] = new AvailablePluginUpdate(
                            plugin.Id,
                            plugin.Version,
                            candidate.Version.Trim(),
                            candidate.ReleaseNotesUrl);
                    }
                }
            }
        }

        IReadOnlyList<AvailablePluginUpdate> orderedUpdates =
        [
            .. bestUpdatesByPluginId.Values.OrderBy(static u => u.PluginId, StringComparer.OrdinalIgnoreCase),
        ];

        PluginUpdateAvailabilitySnapshot snapshot = new(orderedUpdates, now);
        Volatile.Write(ref this._latestSnapshot, snapshot);
        return snapshot;
    }

    /// <summary>
    /// Reads the effective auto-scan flag and scan interval from <see cref="IInstanceSettingsService"/> when available.
    /// </summary>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The auto-scan flag and positive interval in minutes.</returns>
    private async ValueTask<(bool AutoScanEnabled, int IntervalMinutes)> GetScanSettingsAsync(CancellationToken cancellationToken)
    {
        if (this._instanceSettingsService is null)
        {
            return (true, _defaultScanIntervalMinutes);
        }

        Entities.Configuration.InstanceSettings settings = await this._instanceSettingsService
            .GetAsync(cancellationToken)
            .ConfigureAwait(false);
        int interval = settings.PluginUpdateScanIntervalMinutes > 0
            ? settings.PluginUpdateScanIntervalMinutes
            : _defaultScanIntervalMinutes;
        return (settings.PluginUpdateAutoScanEnabled, interval);
    }

    /// <summary>
    /// Reads the effective scan interval in minutes.
    /// </summary>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The positive scan interval in minutes.</returns>
    private async ValueTask<int> GetEffectiveIntervalMinutesAsync(CancellationToken cancellationToken)
    {
        (_, int intervalMinutes) = await this.GetScanSettingsAsync(cancellationToken).ConfigureAwait(false);
        return intervalMinutes;
    }

    /// <summary>
    /// Logs a repository poll failure during an update scan.
    /// </summary>
    /// <param name="logger">The logger instance.</param>
    /// <param name="repositoryId">The repository identifier.</param>
    /// <param name="reason">The diagnostic failure reason.</param>
    [LoggerMessage(Level = LogLevel.Warning, Message = "Plugin update scan failed for repository '{RepositoryId}': {Reason}")]
    private static partial void LogRepositoryScanFailed(ILogger logger, string repositoryId, string reason);

    /// <summary>
    /// Logs an unexpected exception during a background periodic scan tick.
    /// </summary>
    /// <param name="logger">The logger instance.</param>
    /// <param name="exception">The exception thrown during scanning.</param>
    [LoggerMessage(Level = LogLevel.Warning, Message = "Background plugin repository update scan encountered an error.")]
    private static partial void LogPeriodicScanFailed(ILogger logger, Exception exception);

    /// <summary>
    /// Cached verified catalog index associated with a repository feed URL and HTTP <c>ETag</c>.
    /// </summary>
    /// <param name="IndexUrl">The repository index URL when cached.</param>
    /// <param name="ETag">The HTTP <c>ETag</c> associated with the cached index.</param>
    /// <param name="Index">The verified <see cref="PluginRepositoryIndex"/>.</param>
    private sealed record CachedVerifiedIndex(string IndexUrl, string? ETag, PluginRepositoryIndex Index);
}
