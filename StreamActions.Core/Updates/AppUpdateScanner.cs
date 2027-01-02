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
using StreamActions.Core.Entities.Configuration;
using StreamActions.Core.Plugins;
using StreamActions.Core.Workspaces;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace StreamActions.Core.Updates;

/// <summary>
/// Periodically polls the StreamActions GitHub Releases endpoint using conditional <c>If-None-Match</c> (<c>ETag</c>)
/// requests and SemVer 2.0.0 precedence checks, honoring rate-limit backoff and failing silently when offline.
/// </summary>
public sealed partial class AppUpdateScanner : IAppUpdateScanner, IHostedService, IDisposable
{
    /// <summary>
    /// Official GitHub REST API endpoint returning the latest stable StreamActions release.
    /// </summary>
    public const string LatestReleaseApiUrl = "https://api.github.com/repos/StreamActions/StreamActions/releases/latest";

    /// <summary>
    /// Required HTTPS prefix for release links surfaced in the panel UI.
    /// </summary>
    public const string AllowedReleaseUrlPrefix = "https://github.com/StreamActions/StreamActions/releases/";

    /// <summary>
    /// Maximum length allowed for persisted or displayed release tag names.
    /// </summary>
    public const int MaxVersionTagLength = 64;

    /// <summary>
    /// Maximum permitted response payload size in bytes (256 KiB).
    /// </summary>
    private const long _maxResponseBytes = 256L * 1024L;

    /// <summary>
    /// Maximum backoff ceiling applied when remote rate-limit headers request a wait.
    /// </summary>
    private static readonly TimeSpan _maxBackoffDuration = TimeSpan.FromHours(24);

    /// <summary>
    /// Default rate-limit backoff applied when a <c>429</c> or depleted <c>403</c> response omits timing headers.
    /// </summary>
    private static readonly TimeSpan _defaultRateLimitBackoff = TimeSpan.FromMinutes(15);

    /// <summary>
    /// Shared JSON serializer options for parsing GitHub Releases responses.
    /// </summary>
    private static readonly JsonSerializerOptions _jsonOptions = new(JsonSerializerDefaults.Web);

    /// <summary>
    /// SSRF-hardened outbound HTTP client used to query the releases endpoint.
    /// </summary>
    private readonly ISafeExternalHttpClient _httpClient;

    /// <summary>
    /// Time provider driving <see cref="PeriodicTimer"/> scheduling, backoff evaluation, and snapshot timestamps.
    /// </summary>
    private readonly TimeProvider _timeProvider;

    /// <summary>
    /// Logger for update check diagnostics.
    /// </summary>
    private readonly ILogger<AppUpdateScanner> _logger;

    /// <summary>
    /// Optional instance settings service controlling auto-check enablement and polling interval.
    /// </summary>
    private readonly IInstanceSettingsService? _instanceSettingsService;

    /// <summary>
    /// Running application semantic version with build metadata stripped.
    /// </summary>
    private readonly string _currentVersion;

    /// <summary>
    /// Target releases endpoint URL.
    /// </summary>
    private readonly string _latestReleaseUrl;

    /// <summary>
    /// Gate serializing periodic and on-demand update checks.
    /// </summary>
    private readonly SemaphoreSlim _scanGate = new(1, 1);

    /// <summary>
    /// Cached HTTP <c>ETag</c> sent on subsequent <c>If-None-Match</c> requests.
    /// </summary>
    private string? _cachedETag;

    /// <summary>
    /// Cached latest valid release tag name from the last accepted <c>200 OK</c> response.
    /// </summary>
    private string? _cachedLatestVersionTag;

    /// <summary>
    /// Cached validated GitHub Release URL from the last accepted <c>200 OK</c> response.
    /// </summary>
    private Uri? _cachedReleaseUrl;

    /// <summary>
    /// Cached update availability flag from the last accepted <c>200 OK</c> response.
    /// </summary>
    private bool _cachedIsUpdateAvailable;

    /// <summary>
    /// UTC timestamp before which outbound checks are paused due to remote rate limiting.
    /// </summary>
    private DateTimeOffset? _nextAllowedCheckAtUtc;

    /// <summary>
    /// Latest computed application update snapshot.
    /// </summary>
    private AppUpdateAvailabilitySnapshot _latestSnapshot;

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
    /// Optional test hook signaled whenever a scan invocation finishes.
    /// </summary>
    internal event Action? ScanCompletedForTests;

    /// <summary>
    /// Initializes a new instance of the <see cref="AppUpdateScanner"/> class for dependency injection.
    /// </summary>
    /// <param name="httpClient">The SSRF-hardened external HTTP client.</param>
    /// <param name="timeProvider">The time provider.</param>
    /// <param name="logger">The logger instance.</param>
    /// <param name="instanceSettingsService">Optional instance settings service.</param>
    [ActivatorUtilitiesConstructor]
    public AppUpdateScanner(
        ISafeExternalHttpClient httpClient,
        TimeProvider timeProvider,
        ILogger<AppUpdateScanner> logger,
        IInstanceSettingsService? instanceSettingsService = null)
        : this(
            httpClient,
            timeProvider,
            logger,
            instanceSettingsService,
            currentVersionOverride: null,
            latestReleaseUrlOverride: null)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="AppUpdateScanner"/> class with test overrides.
    /// </summary>
    /// <param name="httpClient">The SSRF-hardened external HTTP client.</param>
    /// <param name="timeProvider">The time provider.</param>
    /// <param name="logger">The logger instance.</param>
    /// <param name="instanceSettingsService">Optional instance settings service.</param>
    /// <param name="currentVersionOverride">Optional running version override for deterministic tests.</param>
    /// <param name="latestReleaseUrlOverride">Optional endpoint URL override for local Kestrel tests.</param>
    internal AppUpdateScanner(
        ISafeExternalHttpClient httpClient,
        TimeProvider timeProvider,
        ILogger<AppUpdateScanner> logger,
        IInstanceSettingsService? instanceSettingsService = null,
        string? currentVersionOverride = null,
        string? latestReleaseUrlOverride = null)
    {
        ArgumentNullException.ThrowIfNull(httpClient);
        ArgumentNullException.ThrowIfNull(timeProvider);
        ArgumentNullException.ThrowIfNull(logger);

        this._httpClient = httpClient;
        this._timeProvider = timeProvider;
        this._logger = logger;
        this._instanceSettingsService = instanceSettingsService;
        this._currentVersion = NormalizeVersionTag(currentVersionOverride)
            ?? ResolveCurrentVersion(typeof(AppUpdateScanner).Assembly);
        this._latestReleaseUrl = string.IsNullOrWhiteSpace(latestReleaseUrlOverride)
            ? LatestReleaseApiUrl
            : latestReleaseUrlOverride.Trim();
        this._latestSnapshot = new AppUpdateAvailabilitySnapshot(
            this._currentVersion,
            LatestVersionTag: null,
            ReleaseUrl: null,
            IsUpdateAvailable: false,
            LastCheckedAtUtc: null);
    }

    /// <inheritdoc/>
    public ValueTask<AppUpdateAvailabilitySnapshot> GetLatestSnapshotAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return ValueTask.FromResult(Volatile.Read(ref this._latestSnapshot));
    }

    /// <inheritdoc/>
    public async ValueTask<AppUpdateAvailabilitySnapshot> ScanNowAsync(CancellationToken cancellationToken = default)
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
    /// Validates that a release URL string is an absolute HTTPS URL under <see cref="AllowedReleaseUrlPrefix"/>
    /// with no userinfo, non-default port, backslashes, or traversal segments.
    /// </summary>
    /// <param name="rawUrl">The raw URL string to validate.</param>
    /// <returns>The validated <see cref="Uri"/>, or <see langword="null"/> if invalid or disallowed.</returns>
    public static Uri? ValidateReleaseUrl(string? rawUrl) =>
        !string.IsNullOrWhiteSpace(rawUrl) && Uri.TryCreate(rawUrl.Trim(), UriKind.Absolute, out Uri? uri)
            ? ValidateReleaseUrl(uri)
            : null;

    /// <summary>
    /// Validates that a release <see cref="Uri"/> is an absolute HTTPS URL under <see cref="AllowedReleaseUrlPrefix"/>
    /// with no userinfo, non-default port, backslashes, or traversal segments.
    /// </summary>
    /// <param name="rawUrl">The <see cref="Uri"/> to validate.</param>
    /// <returns>The validated <see cref="Uri"/>, or <see langword="null"/> if invalid or disallowed.</returns>
    public static Uri? ValidateReleaseUrl(Uri? rawUrl)
    {
        if (rawUrl is null || !rawUrl.IsAbsoluteUri)
        {
            return null;
        }

        string original = rawUrl.OriginalString.Trim();
        return !original.StartsWith(AllowedReleaseUrlPrefix, StringComparison.OrdinalIgnoreCase)
            || original.Contains('\\', StringComparison.Ordinal)
            || original.Contains("..", StringComparison.Ordinal)
            || !string.Equals(rawUrl.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)
            || !string.Equals(rawUrl.Host, "github.com", StringComparison.OrdinalIgnoreCase)
            || !rawUrl.IsDefaultPort
            || !string.IsNullOrEmpty(rawUrl.UserInfo)
            || !rawUrl.AbsoluteUri.StartsWith(AllowedReleaseUrlPrefix, StringComparison.OrdinalIgnoreCase)
            ? null
            : rawUrl;
    }

    /// <summary>
    /// Extracts the running application semantic version from <see cref="AssemblyInformationalVersionAttribute"/>,
    /// stripping build metadata (<c>+commitsha</c>) and any single leading <c>v</c> prefix.
    /// </summary>
    /// <param name="assembly">The assembly whose version metadata is inspected.</param>
    /// <returns>A normalized semantic version string suitable for display and SemVer comparison.</returns>
    internal static string ResolveCurrentVersion(Assembly assembly)
    {
        ArgumentNullException.ThrowIfNull(assembly);

        string? informational = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        string? normalized = NormalizeVersionTag(informational);
        if (normalized is not null && PluginArchiveValidator.TryParseSemVer(normalized, out _))
        {
            return normalized;
        }

        Version? assemblyVersion = assembly.GetName().Version;
        return assemblyVersion is not null
            ? string.Create(
                CultureInfo.InvariantCulture,
                $"{assemblyVersion.Major}.{assemblyVersion.Minor}.{Math.Max(0, assemblyVersion.Build)}")
            : "0.0.0";
    }

    /// <summary>
    /// Trims whitespace, strips a single leading <c>v</c>/<c>V</c>, and strips any <c>+buildmetadata</c> suffix.
    /// </summary>
    /// <param name="rawTag">The raw version or release tag string.</param>
    /// <returns>The normalized version string, or <see langword="null"/> if blank.</returns>
    internal static string? NormalizeVersionTag(string? rawTag)
    {
        if (string.IsNullOrWhiteSpace(rawTag))
        {
            return null;
        }

        string trimmed = rawTag.Trim();
        if (trimmed.StartsWith('v') || trimmed.StartsWith('V'))
        {
            trimmed = trimmed[1..];
        }

        int plusIndex = trimmed.IndexOf('+', StringComparison.Ordinal);
        if (plusIndex >= 0)
        {
            trimmed = trimmed[..plusIndex];
        }

        trimmed = trimmed.Trim();
        return string.IsNullOrWhiteSpace(trimmed) ? null : trimmed;
    }

    /// <summary>
    /// Compares <paramref name="candidateTag"/> against <paramref name="currentVersion"/> using SemVer 2.0.0 precedence.
    /// </summary>
    /// <param name="candidateTag">The remote release version tag.</param>
    /// <param name="currentVersion">The running application version.</param>
    /// <returns><see langword="true"/> if both parse as valid SemVer 2.0.0 and <paramref name="candidateTag"/> is strictly newer.</returns>
    internal static bool IsNewerVersion(string? candidateTag, string currentVersion)
    {
        string? normalizedCandidate = NormalizeVersionTag(candidateTag);
        string? normalizedCurrent = NormalizeVersionTag(currentVersion);
        return normalizedCandidate is not null
            && normalizedCurrent is not null
            && PluginArchiveValidator.TryParseSemVer(normalizedCandidate, out _)
            && PluginArchiveValidator.TryParseSemVer(normalizedCurrent, out _) && PluginArchiveValidator.CompareSemVer(normalizedCandidate, normalizedCurrent) > 0;
    }

    /// <summary>
    /// Runs the periodic background timer loop using <see cref="PeriodicTimer"/> and <see cref="TimeProvider"/>.
    /// </summary>
    /// <param name="cancellationToken">Token canceled when the host shuts down.</param>
    /// <returns>A <see cref="Task"/> representing the background loop.</returns>
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Background periodic timer ticks must isolate unexpected failures so future checks continue.")]
    private async Task RunPeriodicLoopAsync(CancellationToken cancellationToken)
    {
        try
        {
            int currentIntervalMinutes = InstanceSettings.DefaultAppUpdateScanIntervalMinutes;
            try
            {
                (_, currentIntervalMinutes) = await this.GetScanSettingsAsync(cancellationToken).ConfigureAwait(false);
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

                    if (!autoScanEnabled)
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
    /// Executes a single serialized update check against the configured GitHub Releases endpoint.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Handles <c>200 OK</c> (release JSON payload), <c>304 Not Modified</c> (conditional ETag cache reuse),
    /// <c>403 Forbidden</c> / <c>429 Too Many Requests</c> (rate-limit backoff using <c>Retry-After</c> and <c>X-RateLimit-Reset</c>),
    /// and transient network or HTTP failures silently without throwing.
    /// </para>
    /// </remarks>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The refreshed <see cref="AppUpdateAvailabilitySnapshot"/>.</returns>
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Update checks must fail silently when offline or when remote responses are malformed.")]
    private async ValueTask<AppUpdateAvailabilitySnapshot> ScanInternalAsync(CancellationToken cancellationToken)
    {
        DateTimeOffset now = this._timeProvider.GetUtcNow();

        if (this._nextAllowedCheckAtUtc.HasValue && now < this._nextAllowedCheckAtUtc.Value)
        {
            AppUpdateAvailabilitySnapshot current = Volatile.Read(ref this._latestSnapshot);
            AppUpdateAvailabilitySnapshot backoffSnapshot = current with
            {
                NextAllowedCheckAtUtc = this._nextAllowedCheckAtUtc,
            };
            Volatile.Write(ref this._latestSnapshot, backoffSnapshot);
            return backoffSnapshot;
        }

        Dictionary<string, string> headers = new(StringComparer.OrdinalIgnoreCase)
        {
            ["User-Agent"] = $"StreamActions/{this._currentVersion}",
            ["Accept"] = "application/vnd.github+json",
        };

        SafeExternalHttpBytesResponse response;
        try
        {
            response = await this._httpClient.SendBytesAsync(
                new SafeExternalHttpRequest(
                    this._latestReleaseUrl,
                    HttpMethod.Get,
                    Headers: headers,
                    IfNoneMatch: this._cachedETag),
                _maxResponseBytes,
                cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            LogUpdateCheckFailed(this._logger, ex.Message);
            return this.PublishSnapshot(now, this._nextAllowedCheckAtUtc, "Unable to reach release feed.");
        }

        if (response.IsNotModified)
        {
            if (!string.IsNullOrWhiteSpace(response.ETag))
            {
                this._cachedETag = response.ETag;
            }

            this._nextAllowedCheckAtUtc = null;
            return this.PublishSnapshot(now, nextAllowedCheckAtUtc: null, lastError: null);
        }

        if (response.StatusCode is 403 or 429)
        {
            DateTimeOffset? retryAt = ComputeRateLimitBackoff(response.StatusCode, response.Headers, now);
            if (retryAt.HasValue)
            {
                this._nextAllowedCheckAtUtc = retryAt;
            }

            string errorMessage = $"Release feed returned HTTP {response.StatusCode}.";
            LogUpdateCheckFailed(this._logger, errorMessage);
            return this.PublishSnapshot(now, this._nextAllowedCheckAtUtc, errorMessage);
        }

        if (!response.IsSuccessStatusCode)
        {
            DateTimeOffset? retryAfter = ParseRetryAfter(response.Headers, now);
            if (retryAfter.HasValue)
            {
                this._nextAllowedCheckAtUtc = retryAfter;
            }

            string errorMessage = $"Release feed returned HTTP {response.StatusCode}.";
            LogUpdateCheckFailed(this._logger, errorMessage);
            return this.PublishSnapshot(now, this._nextAllowedCheckAtUtc, errorMessage);
        }

        GitHubLatestReleasePayload? payload;
        try
        {
            payload = JsonSerializer.Deserialize<GitHubLatestReleasePayload>(response.Content, _jsonOptions);
        }
        catch (JsonException ex)
        {
            LogUpdateCheckFailed(this._logger, ex.Message);
            return this.PublishSnapshot(now, nextAllowedCheckAtUtc: null, "Release feed returned malformed JSON.");
        }

        if (payload is null || payload.Draft || payload.Prerelease)
        {
            this._cachedLatestVersionTag = null;
            this._cachedReleaseUrl = null;
            this._cachedIsUpdateAvailable = false;
            this._nextAllowedCheckAtUtc = null;
            if (!string.IsNullOrWhiteSpace(response.ETag))
            {
                this._cachedETag = response.ETag;
            }

            return this.PublishSnapshot(now, nextAllowedCheckAtUtc: null, lastError: null);
        }

        string? rawTag = payload.TagName?.Trim();
        string? normalizedCandidate = NormalizeVersionTag(rawTag);
        if (string.IsNullOrWhiteSpace(rawTag)
            || rawTag.Length > MaxVersionTagLength
            || normalizedCandidate is null
            || !PluginArchiveValidator.TryParseSemVer(normalizedCandidate, out _))
        {
            LogUpdateCheckFailed(this._logger, "Release tag is missing or not valid SemVer 2.0.0.");
            return this.PublishSnapshot(now, nextAllowedCheckAtUtc: null, "Release feed returned an invalid version tag.");
        }

        Uri? validatedUrl = !string.IsNullOrWhiteSpace(payload.HtmlUrl)
            && Uri.TryCreate(payload.HtmlUrl.Trim(), UriKind.Absolute, out Uri? candidateUri)
            ? ValidateReleaseUrl(candidateUri)
            : null;
        if (validatedUrl is null)
        {
            LogUpdateCheckFailed(this._logger, "Release html_url failed allowed prefix validation.");
            this._cachedLatestVersionTag = null;
            this._cachedReleaseUrl = null;
            this._cachedIsUpdateAvailable = false;
            this._nextAllowedCheckAtUtc = null;
            return this.PublishSnapshot(now, nextAllowedCheckAtUtc: null, "Release URL failed origin validation.");
        }

        this._cachedETag = string.IsNullOrWhiteSpace(response.ETag) ? null : response.ETag;
        this._cachedLatestVersionTag = rawTag;
        this._cachedReleaseUrl = validatedUrl;
        this._cachedIsUpdateAvailable = IsNewerVersion(rawTag, this._currentVersion);
        this._nextAllowedCheckAtUtc = null;

        return this.PublishSnapshot(now, nextAllowedCheckAtUtc: null, lastError: null);
    }

    /// <summary>
    /// Builds and atomically publishes an updated <see cref="AppUpdateAvailabilitySnapshot"/> from cached release state.
    /// </summary>
    /// <param name="checkedAtUtc">The UTC timestamp of the check attempt.</param>
    /// <param name="nextAllowedCheckAtUtc">Optional rate-limit backoff deadline.</param>
    /// <param name="lastError">Optional sanitized error summary.</param>
    /// <returns>The published <see cref="AppUpdateAvailabilitySnapshot"/>.</returns>
    private AppUpdateAvailabilitySnapshot PublishSnapshot(
        DateTimeOffset checkedAtUtc,
        DateTimeOffset? nextAllowedCheckAtUtc,
        string? lastError)
    {
        AppUpdateAvailabilitySnapshot snapshot = new(
            this._currentVersion,
            this._cachedLatestVersionTag,
            this._cachedReleaseUrl,
            this._cachedIsUpdateAvailable,
            checkedAtUtc,
            nextAllowedCheckAtUtc,
            lastError);
        Volatile.Write(ref this._latestSnapshot, snapshot);
        return snapshot;
    }

    /// <summary>
    /// Computes the next allowed check timestamp from <c>Retry-After</c>, <c>X-RateLimit-Reset</c>, or a default backoff window.
    /// </summary>
    /// <param name="statusCode">The HTTP status code (<c>403</c> or <c>429</c>).</param>
    /// <param name="headers">The response headers dictionary.</param>
    /// <param name="now">The current UTC timestamp.</param>
    /// <returns>A bounded future UTC deadline, or <see langword="null"/> if the response is not rate-limited.</returns>
    private static DateTimeOffset? ComputeRateLimitBackoff(
        int statusCode,
        IReadOnlyDictionary<string, IReadOnlyList<string>> headers,
        DateTimeOffset now)
    {
        DateTimeOffset? retryAfter = ParseRetryAfter(headers, now);
        if (retryAfter.HasValue)
        {
            return retryAfter;
        }

        if (TryGetFirstHeaderValue(headers, "X-RateLimit-Reset", out string? resetRaw)
            && long.TryParse(resetRaw.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out long resetEpoch))
        {
            DateTimeOffset resetAt = DateTimeOffset.FromUnixTimeSeconds(resetEpoch);
            if (resetAt > now)
            {
                return ClampBackoff(resetAt, now);
            }
        }

        bool isDepleted = TryGetFirstHeaderValue(headers, "X-RateLimit-Remaining", out string? remainingRaw)
            && string.Equals(remainingRaw.Trim(), "0", StringComparison.Ordinal);
        return statusCode == 429 || isDepleted ? now + _defaultRateLimitBackoff : null;
    }

    /// <summary>
    /// Parses an HTTP <c>Retry-After</c> header expressed as either delta-seconds or an HTTP-date.
    /// </summary>
    /// <param name="headers">The response headers dictionary.</param>
    /// <param name="now">The current UTC timestamp.</param>
    /// <returns>A bounded future UTC deadline, or <see langword="null"/> when absent or invalid.</returns>
    private static DateTimeOffset? ParseRetryAfter(
        IReadOnlyDictionary<string, IReadOnlyList<string>> headers,
        DateTimeOffset now)
    {
        if (!TryGetFirstHeaderValue(headers, "Retry-After", out string? rawValue))
        {
            return null;
        }

        string trimmed = rawValue.Trim();
        if (long.TryParse(trimmed, NumberStyles.Integer, CultureInfo.InvariantCulture, out long delaySeconds) && delaySeconds > 0)
        {
            double clampedSeconds = Math.Min(delaySeconds, _maxBackoffDuration.TotalSeconds);
            return now.AddSeconds(clampedSeconds);
        }

        return DateTimeOffset.TryParse(trimmed, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out DateTimeOffset retryDate)
            && retryDate > now
            ? ClampBackoff(retryDate, now)
            : null;
    }

    /// <summary>
    /// Clamps a remote backoff deadline to at most <see cref="_maxBackoffDuration"/> after <paramref name="now"/>.
    /// </summary>
    /// <param name="candidate">The parsed future deadline.</param>
    /// <param name="now">The current UTC timestamp.</param>
    /// <returns>The clamped deadline.</returns>
    private static DateTimeOffset ClampBackoff(DateTimeOffset candidate, DateTimeOffset now)
    {
        DateTimeOffset maxDeadline = now + _maxBackoffDuration;
        return candidate > maxDeadline ? maxDeadline : candidate;
    }

    /// <summary>
    /// Reads the first non-blank header value matching <paramref name="headerName"/> case-insensitively.
    /// </summary>
    /// <param name="headers">The response headers dictionary.</param>
    /// <param name="headerName">The target header name.</param>
    /// <param name="value">Receives the first non-blank value on success.</param>
    /// <returns><see langword="true"/> if found; otherwise, <see langword="false"/>.</returns>
    private static bool TryGetFirstHeaderValue(
        IReadOnlyDictionary<string, IReadOnlyList<string>> headers,
        string headerName,
        [NotNullWhen(true)] out string? value)
    {
        value = null;
        if (headers.TryGetValue(headerName, out IReadOnlyList<string>? values))
        {
            foreach (string entry in values)
            {
                if (!string.IsNullOrWhiteSpace(entry))
                {
                    value = entry;
                    return true;
                }
            }
        }

        return false;
    }

    /// <summary>
    /// Reads the effective auto-scan toggle and clamped scan interval from <see cref="IInstanceSettingsService"/>.
    /// </summary>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The auto-scan flag and clamped interval in minutes.</returns>
    private async ValueTask<(bool AutoScanEnabled, int IntervalMinutes)> GetScanSettingsAsync(CancellationToken cancellationToken)
    {
        if (this._instanceSettingsService is null)
        {
            return (true, InstanceSettings.DefaultAppUpdateScanIntervalMinutes);
        }

        InstanceSettings settings = await this._instanceSettingsService
            .GetAsync(cancellationToken)
            .ConfigureAwait(false);
        int interval = settings.AppUpdateScanIntervalMinutes <= 0
            ? InstanceSettings.DefaultAppUpdateScanIntervalMinutes
            : Math.Clamp(
                settings.AppUpdateScanIntervalMinutes,
                InstanceSettings.MinAppUpdateScanIntervalMinutes,
                InstanceSettings.MaxAppUpdateScanIntervalMinutes);
        return (settings.AppUpdateAutoScanEnabled, interval);
    }

    /// <summary>
    /// Logs an application update check failure.
    /// </summary>
    /// <param name="logger">The logger instance.</param>
    /// <param name="reason">The sanitized diagnostic failure reason.</param>
    [LoggerMessage(Level = LogLevel.Warning, Message = "Application update check failed: {Reason}")]
    private static partial void LogUpdateCheckFailed(ILogger logger, string reason);

    /// <summary>
    /// Logs an unexpected exception during a background periodic update check tick.
    /// </summary>
    /// <param name="logger">The logger instance.</param>
    /// <param name="exception">The exception thrown during scanning.</param>
    [LoggerMessage(Level = LogLevel.Warning, Message = "Background application update check encountered an error.")]
    private static partial void LogPeriodicScanFailed(ILogger logger, Exception exception);

    /// <summary>
    /// Minimal subset of a GitHub Release JSON payload; release body fields are intentionally omitted.
    /// </summary>
    private sealed record GitHubLatestReleasePayload
    {
        /// <summary>
        /// Gets the Git tag name associated with the release.
        /// </summary>
        [JsonPropertyName("tag_name")]
        public string? TagName { get; init; }

        /// <summary>
        /// Gets the HTML page URL for the release.
        /// </summary>
        [JsonPropertyName("html_url")]
        public string? HtmlUrl { get; init; }

        /// <summary>
        /// Gets a value indicating whether the release is a draft.
        /// </summary>
        [JsonPropertyName("draft")]
        public bool Draft { get; init; }

        /// <summary>
        /// Gets a value indicating whether the release is a prerelease.
        /// </summary>
        [JsonPropertyName("prerelease")]
        public bool Prerelease { get; init; }
    }
}
