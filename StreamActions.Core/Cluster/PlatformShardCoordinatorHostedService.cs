/*
 * This file is part of StreamActions.
 * Copyright © 2019-2027 StreamActions Team (streamactions.github.io)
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
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using StreamActions.Core.Configuration;
using StreamActions.Core.Entities.Configuration;
using StreamActions.Core.Workspaces;
using System.Diagnostics.CodeAnalysis;
using System.Threading.Channels;

namespace StreamActions.Core.Cluster;

/// <summary>
/// Reports the local node's aggregate relative load score for cluster heartbeats and weighted shard placement.
/// </summary>
public interface INodeLoadScoreProvider
{
    /// <summary>
    /// Computes the local node's current aggregate relative load score.
    /// </summary>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A non-negative finite relative load score.</returns>
    ValueTask<double> GetCurrentLoadScoreAsync(CancellationToken cancellationToken = default);
}

/// <summary>
/// Captures a point-in-time read-only snapshot of platform-managed shard coordination metrics.
/// </summary>
/// <param name="OwnedShardsByPlatformAndTransport">Owned shard counts keyed by normalized platform identifier and transport kind.</param>
/// <param name="TotalReassignments">Total number of recorded shard ownership reassignments on this node.</param>
/// <param name="TotalReconciliations">Total number of completed reconciliation passes on this node.</param>
/// <param name="TotalReconcileErrors">Total number of isolated participant reconciliation errors on this node.</param>
/// <param name="LastLoadScore">The most recently computed aggregate load score.</param>
/// <param name="LastReconciledAtUtc">The UTC timestamp of the most recent reconciliation pass, if any.</param>
public sealed record PlatformShardMetricsSnapshot(
    IReadOnlyDictionary<(string PlatformId, PlatformShardTransportKind TransportKind), int> OwnedShardsByPlatformAndTransport,
    long TotalReassignments,
    long TotalReconciliations,
    long TotalReconcileErrors,
    double LastLoadScore,
    DateTimeOffset? LastReconciledAtUtc);

/// <summary>
/// Exposes read-only platform shard coordination metrics and lets participants publish owned-shard and reassignment counters.
/// </summary>
public interface IPlatformShardMetricsProvider
{
    /// <summary>
    /// Returns a point-in-time snapshot of platform shard coordination metrics on the local node.
    /// </summary>
    /// <returns>A <see cref="PlatformShardMetricsSnapshot"/> instance.</returns>
    PlatformShardMetricsSnapshot GetSnapshot();

    /// <summary>
    /// Replaces the reported owned shard counts by transport for the specified <paramref name="platformId"/>.
    /// </summary>
    /// <param name="platformId">The platform identifier.</param>
    /// <param name="countsByTransport">The current owned shard counts grouped by <see cref="PlatformShardTransportKind"/>.</param>
    void ReportOwnedShards(string platformId, IReadOnlyDictionary<PlatformShardTransportKind, int> countsByTransport);

    /// <summary>
    /// Increments the total shard reassignment counter.
    /// </summary>
    /// <param name="delta">The non-negative number of reassignments to add.</param>
    void RecordReassignments(long delta = 1);
}

/// <summary>
/// Coordinates opt-in <see cref="IPlatformShardParticipant"/> implementations on source nodes,
/// reconciling on startup, periodically, and on <see cref="IInstanceSettingsService.SettingsChanged"/>.
/// </summary>
public sealed partial class PlatformShardCoordinatorHostedService
    : IHostedLifecycleService, INodeLoadScoreProvider, IPlatformShardMetricsProvider, IDisposable
{
    /// <summary>
    /// Default workspace count threshold when <see cref="IInstanceSettingsService"/> is unavailable.
    /// </summary>
    private const int _defaultWorkspaceThreshold = 2;

    /// <summary>
    /// Optional root service provider used to lazily resolve registered <see cref="IPlatformShardParticipant"/> instances without DI cycles.
    /// </summary>
    private readonly IServiceProvider? _serviceProvider;

    /// <summary>
    /// Registered platform shard participants participating in reconciliation and graceful drain, or <see langword="null"/> until lazily resolved.
    /// </summary>
    private IReadOnlyList<IPlatformShardParticipant>? _participants;

    /// <summary>
    /// Lease store providing active source node discovery and leadership checks.
    /// </summary>
    private readonly IPlatformShardLeaseStore _leaseStore;

    /// <summary>
    /// Active topology metadata of the local host node.
    /// </summary>
    private readonly INodeTopology _nodeTopology;

    /// <summary>
    /// Shared node drain lifecycle state.
    /// </summary>
    private readonly INodeLifecycleState _lifecycleState;

    /// <summary>
    /// Optional instance settings service supplying workspace thresholds, webhook base URL, and reload notifications.
    /// </summary>
    private readonly IInstanceSettingsService? _instanceSettingsService;

    /// <summary>
    /// Time provider driving periodic reconciliation intervals and timestamps.
    /// </summary>
    private readonly TimeProvider _timeProvider;

    /// <summary>
    /// Logger for coordinator diagnostics.
    /// </summary>
    private readonly ILogger<PlatformShardCoordinatorHostedService> _logger;

    /// <summary>
    /// Interval between periodic reconciliation ticks.
    /// </summary>
    private readonly TimeSpan _reconcileInterval;

    /// <summary>
    /// Gate serializing reconciliation passes and graceful drain preparation.
    /// </summary>
    private readonly SemaphoreSlim _reconcileGate = new(1, 1);

    /// <summary>
    /// Coalescing signal channel waking the background reconciliation loop on ticks or settings changes.
    /// </summary>
    private readonly Channel<bool> _reconcileChannel = Channel.CreateBounded<bool>(new BoundedChannelOptions(1)
    {
        FullMode = BoundedChannelFullMode.DropWrite,
        SingleReader = true,
        SingleWriter = false,
    });

    /// <summary>
    /// Lock guarding owned-shard metrics and last reconciliation timestamp snapshots.
    /// </summary>
    private readonly Lock _metricsLock = new();

    /// <summary>
    /// Reported owned shard counts keyed by normalized platform identifier and transport kind.
    /// </summary>
    private readonly Dictionary<(string PlatformId, PlatformShardTransportKind TransportKind), int> _ownedShardCounts = [];

    /// <summary>
    /// Total number of recorded shard reassignments.
    /// </summary>
    private long _totalReassignments;

    /// <summary>
    /// Total number of completed reconciliation passes.
    /// </summary>
    private long _totalReconciliations;

    /// <summary>
    /// Total number of isolated participant reconciliation errors.
    /// </summary>
    private long _totalReconcileErrors;

    /// <summary>
    /// Bit-encoded most recently computed aggregate load score.
    /// </summary>
    private long _lastLoadScoreBits;

    /// <summary>
    /// UTC timestamp of the most recent completed reconciliation pass.
    /// </summary>
    private DateTimeOffset? _lastReconciledAtUtc;

    /// <summary>
    /// Whether this service is currently subscribed to <see cref="IInstanceSettingsService.SettingsChanged"/>.
    /// </summary>
    private bool _subscribedToSettings;

    /// <summary>
    /// Cancellation token source controlling the background periodic reconciliation loop.
    /// </summary>
    private CancellationTokenSource? _stoppingCts;

    /// <summary>
    /// Active background loop task, if started.
    /// </summary>
    private Task? _backgroundTask;

    /// <summary>
    /// Disposal guard flag (<c>0</c> = active, <c>1</c> = disposed).
    /// </summary>
    private int _disposed;

    /// <summary>
    /// Initializes a new instance of the <see cref="PlatformShardCoordinatorHostedService"/> class.
    /// </summary>
    /// <param name="participants">The registered platform shard participants.</param>
    /// <param name="leaseStore">The platform shard lease store.</param>
    /// <param name="nodeTopology">The active node topology.</param>
    /// <param name="lifecycleState">The shared node drain lifecycle state.</param>
    /// <param name="bootstrapOptions">The host bootstrap options containing reconciliation cadence settings.</param>
    /// <param name="instanceSettingsService">Optional instance settings service.</param>
    /// <param name="timeProvider">Optional time provider; defaults to <see cref="TimeProvider.System"/>.</param>
    /// <param name="logger">Optional logger.</param>
    public PlatformShardCoordinatorHostedService(
        IEnumerable<IPlatformShardParticipant> participants,
        IPlatformShardLeaseStore leaseStore,
        INodeTopology nodeTopology,
        INodeLifecycleState lifecycleState,
        IOptions<BootstrapOptions> bootstrapOptions,
        IInstanceSettingsService? instanceSettingsService = null,
        TimeProvider? timeProvider = null,
        ILogger<PlatformShardCoordinatorHostedService>? logger = null)
        : this(
            leaseStore,
            nodeTopology,
            lifecycleState,
            bootstrapOptions,
            instanceSettingsService,
            timeProvider,
            logger)
    {
        ArgumentNullException.ThrowIfNull(participants);
        this._participants = [.. participants];
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="PlatformShardCoordinatorHostedService"/> class for DI activation,
    /// resolving <see cref="IPlatformShardParticipant"/> instances lazily from <paramref name="serviceProvider"/> to break singleton cycles.
    /// </summary>
    /// <param name="serviceProvider">The host service provider used for lazy participant resolution.</param>
    /// <param name="leaseStore">The platform shard lease store.</param>
    /// <param name="nodeTopology">The active node topology.</param>
    /// <param name="lifecycleState">The shared node drain lifecycle state.</param>
    /// <param name="bootstrapOptions">The host bootstrap options containing reconciliation cadence settings.</param>
    /// <param name="instanceSettingsService">Optional instance settings service.</param>
    /// <param name="timeProvider">Optional time provider; defaults to <see cref="TimeProvider.System"/>.</param>
    /// <param name="logger">Optional logger.</param>
    internal PlatformShardCoordinatorHostedService(
        IServiceProvider serviceProvider,
        IPlatformShardLeaseStore leaseStore,
        INodeTopology nodeTopology,
        INodeLifecycleState lifecycleState,
        IOptions<BootstrapOptions> bootstrapOptions,
        IInstanceSettingsService? instanceSettingsService = null,
        TimeProvider? timeProvider = null,
        ILogger<PlatformShardCoordinatorHostedService>? logger = null)
        : this(
            leaseStore,
            nodeTopology,
            lifecycleState,
            bootstrapOptions,
            instanceSettingsService,
            timeProvider,
            logger)
    {
        ArgumentNullException.ThrowIfNull(serviceProvider);
        this._serviceProvider = serviceProvider;
    }

    /// <summary>
    /// Initializes shared state for <see cref="PlatformShardCoordinatorHostedService"/> constructors.
    /// </summary>
    /// <param name="leaseStore">The platform shard lease store.</param>
    /// <param name="nodeTopology">The active node topology.</param>
    /// <param name="lifecycleState">The shared node drain lifecycle state.</param>
    /// <param name="bootstrapOptions">The host bootstrap options containing reconciliation cadence settings.</param>
    /// <param name="instanceSettingsService">Optional instance settings service.</param>
    /// <param name="timeProvider">Optional time provider; defaults to <see cref="TimeProvider.System"/>.</param>
    /// <param name="logger">Optional logger.</param>
    private PlatformShardCoordinatorHostedService(
        IPlatformShardLeaseStore leaseStore,
        INodeTopology nodeTopology,
        INodeLifecycleState lifecycleState,
        IOptions<BootstrapOptions> bootstrapOptions,
        IInstanceSettingsService? instanceSettingsService,
        TimeProvider? timeProvider,
        ILogger<PlatformShardCoordinatorHostedService>? logger)
    {
        ArgumentNullException.ThrowIfNull(leaseStore);
        ArgumentNullException.ThrowIfNull(nodeTopology);
        ArgumentNullException.ThrowIfNull(lifecycleState);
        ArgumentNullException.ThrowIfNull(bootstrapOptions);

        this._leaseStore = leaseStore;
        this._nodeTopology = nodeTopology;
        this._lifecycleState = lifecycleState;
        this._instanceSettingsService = instanceSettingsService;
        this._timeProvider = timeProvider ?? TimeProvider.System;
        this._logger = logger ?? NullLogger<PlatformShardCoordinatorHostedService>.Instance;
        this._reconcileInterval = TimeSpan.FromSeconds(Math.Max(1, bootstrapOptions.Value.Node.LeaseRenewIntervalSeconds));
    }

    /// <inheritdoc/>
    public ValueTask<double> GetCurrentLoadScoreAsync(CancellationToken cancellationToken = default) =>
        this.ComputeAggregateLoadScoreAsync(cancellationToken);

    /// <summary>
    /// Computes the aggregate relative load score across all registered <see cref="IPlatformShardParticipant"/> instances.
    /// </summary>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The non-negative finite aggregate load score.</returns>
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Load score calculation must isolate individual participant failures so heartbeats continue.")]
    public async ValueTask<double> ComputeAggregateLoadScoreAsync(CancellationToken cancellationToken = default)
    {
        double total = 0.0d;
        foreach (IPlatformShardParticipant participant in this.ResolveParticipants())
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                double score = await participant.GetCurrentLoadScoreAsync(cancellationToken).ConfigureAwait(false);
                if (double.IsFinite(score) && score > 0.0d)
                {
                    total += score;
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                LogParticipantLoadScoreError(this._logger, participant.PlatformId, ex);
            }
        }

        _ = Interlocked.Exchange(ref this._lastLoadScoreBits, BitConverter.DoubleToInt64Bits(total));
        return total;
    }

    /// <inheritdoc/>
    public PlatformShardMetricsSnapshot GetSnapshot()
    {
        Dictionary<(string PlatformId, PlatformShardTransportKind TransportKind), int> countsCopy;
        DateTimeOffset? lastReconciledAtUtc;

        lock (this._metricsLock)
        {
            countsCopy = new Dictionary<(string PlatformId, PlatformShardTransportKind TransportKind), int>(this._ownedShardCounts);
            lastReconciledAtUtc = this._lastReconciledAtUtc;
        }

        return new PlatformShardMetricsSnapshot(
            countsCopy,
            Interlocked.Read(ref this._totalReassignments),
            Interlocked.Read(ref this._totalReconciliations),
            Interlocked.Read(ref this._totalReconcileErrors),
            BitConverter.Int64BitsToDouble(Interlocked.Read(ref this._lastLoadScoreBits)),
            lastReconciledAtUtc);
    }

    /// <inheritdoc/>
    [SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase", Justification = "StreamActions normalizes platform identifiers to lowercase invariant.")]
    public void ReportOwnedShards(string platformId, IReadOnlyDictionary<PlatformShardTransportKind, int> countsByTransport)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(platformId);
        ArgumentNullException.ThrowIfNull(countsByTransport);

        string normalizedPlatformId = platformId.Trim().ToLowerInvariant();
        lock (this._metricsLock)
        {
            List<(string PlatformId, PlatformShardTransportKind TransportKind)> existingKeys = [];
            foreach ((string PlatformId, PlatformShardTransportKind TransportKind) key in this._ownedShardCounts.Keys)
            {
                if (string.Equals(key.PlatformId, normalizedPlatformId, StringComparison.Ordinal))
                {
                    existingKeys.Add(key);
                }
            }

            foreach ((string PlatformId, PlatformShardTransportKind TransportKind) key in existingKeys)
            {
                _ = this._ownedShardCounts.Remove(key);
            }

            foreach (KeyValuePair<PlatformShardTransportKind, int> entry in countsByTransport)
            {
                this._ownedShardCounts[(normalizedPlatformId, entry.Key)] = Math.Max(0, entry.Value);
            }
        }
    }

    /// <inheritdoc/>
    public void RecordReassignments(long delta = 1)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(delta);
        if (delta > 0)
        {
            _ = Interlocked.Add(ref this._totalReassignments, delta);
        }
    }

    /// <summary>
    /// Executes a single reconciliation pass across all registered <see cref="IPlatformShardParticipant"/> instances.
    /// </summary>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="Task"/> representing the reconciliation pass.</returns>
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Each participant reconciliation must be isolated so a failure in one platform does not block others.")]
    public async Task ReconcileOnceAsync(CancellationToken cancellationToken = default)
    {
        if (Volatile.Read(ref this._disposed) != 0 || !this._nodeTopology.RunsPlatformSources)
        {
            return;
        }

        try
        {
            await this._reconcileGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (ObjectDisposedException)
        {
            return;
        }

        try
        {
            if (Volatile.Read(ref this._disposed) != 0)
            {
                return;
            }

            int workspaceThreshold = _defaultWorkspaceThreshold;
            string? publicWebhookBaseUrl = null;
            if (this._instanceSettingsService is not null)
            {
                InstanceSettings settings = await this._instanceSettingsService
                    .GetAsync(cancellationToken)
                    .ConfigureAwait(false);
                workspaceThreshold = settings.PlatformShardingWorkspaceThreshold > 0
                    ? settings.PlatformShardingWorkspaceThreshold
                    : _defaultWorkspaceThreshold;
                publicWebhookBaseUrl = settings.PublicWebhookBaseUrl;
            }

            IReadOnlyList<ActiveSourceNodeInfo> activeNodes = await this._leaseStore
                .GetActiveSourceNodesAsync(cancellationToken)
                .ConfigureAwait(false);
            bool isLeader = await this._leaseStore
                .IsSourceLeaderAsync(cancellationToken)
                .ConfigureAwait(false);

            PlatformShardReconcileContext context = new(
                this._nodeTopology.InstanceId,
                isLeader,
                this._lifecycleState.IsDraining,
                activeNodes,
                workspaceThreshold,
                publicWebhookBaseUrl);

            foreach (IPlatformShardParticipant participant in this.ResolveParticipants())
            {
                cancellationToken.ThrowIfCancellationRequested();
                try
                {
                    await participant.ReconcileShardsAsync(context, cancellationToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    _ = Interlocked.Increment(ref this._totalReconcileErrors);
                    LogParticipantReconcileError(this._logger, participant.PlatformId, ex);
                }
            }

            _ = Interlocked.Increment(ref this._totalReconciliations);
            lock (this._metricsLock)
            {
                this._lastReconciledAtUtc = this._timeProvider.GetUtcNow();
            }
        }
        finally
        {
            if (Volatile.Read(ref this._disposed) == 0)
            {
                try
                {
                    _ = this._reconcileGate.Release();
                }
                catch (ObjectDisposedException)
                {
                    // Expected if Dispose ran concurrently.
                }
            }
        }
    }

    /// <inheritdoc/>
    public Task StartingAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    /// <inheritdoc/>
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref this._disposed) != 0, this);
        cancellationToken.ThrowIfCancellationRequested();

        if (!this._nodeTopology.RunsPlatformSources)
        {
            return;
        }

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

        if (this._instanceSettingsService is not null && !this._subscribedToSettings)
        {
            this._instanceSettingsService.SettingsChanged += this.OnSettingsChanged;
            this._subscribedToSettings = true;
        }

        await this.ReconcileOnceAsync(cancellationToken).ConfigureAwait(false);
        this._backgroundTask = this.RunBackgroundLoopAsync(stoppingToken);
    }

    /// <inheritdoc/>
    public Task StartedAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    /// <inheritdoc/>
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Graceful drain must isolate participant errors so every platform gets a chance to mark shards as handing off.")]
    public async Task StoppingAsync(CancellationToken cancellationToken)
    {
        this.UnsubscribeFromSettings();
        this._lifecycleState.MarkDraining();

        if (Volatile.Read(ref this._disposed) != 0 || !this._nodeTopology.RunsPlatformSources)
        {
            return;
        }

        try
        {
            await this._reconcileGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (ObjectDisposedException)
        {
            return;
        }

        try
        {
            foreach (IPlatformShardParticipant participant in this.ResolveParticipants())
            {
                try
                {
                    await participant.PrepareForDrainAsync(cancellationToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    LogParticipantDrainError(this._logger, participant.PlatformId, ex);
                }
            }
        }
        finally
        {
            if (Volatile.Read(ref this._disposed) == 0)
            {
                try
                {
                    _ = this._reconcileGate.Release();
                }
                catch (ObjectDisposedException)
                {
                    // Expected if Dispose ran concurrently.
                }
            }
        }
    }

    /// <inheritdoc/>
    public async Task StopAsync(CancellationToken cancellationToken)
    {
        this.UnsubscribeFromSettings();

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
        catch (ObjectDisposedException)
        {
            // Expected when Dispose races concurrently with StopAsync.
        }
        finally
        {
            stoppingCts.Dispose();
        }
    }

    /// <inheritdoc/>
    public Task StoppedAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    /// <inheritdoc/>
    public void Dispose()
    {
        if (Interlocked.Exchange(ref this._disposed, 1) != 0)
        {
            return;
        }

        this.UnsubscribeFromSettings();

        CancellationTokenSource? stoppingCts = Interlocked.Exchange(ref this._stoppingCts, null);
        _ = Interlocked.Exchange(ref this._backgroundTask, null);

        if (stoppingCts is not null)
        {
            try
            {
                stoppingCts.Cancel();
            }
            catch (ObjectDisposedException)
            {
                // Expected if StopAsync already disposed the CTS.
            }
            finally
            {
                stoppingCts.Dispose();
            }
        }

        _ = this._reconcileChannel.Writer.TryComplete();
        this._reconcileGate.Dispose();
    }

    /// <summary>
    /// Returns the injected or lazily resolved <see cref="IPlatformShardParticipant"/> instances.
    /// </summary>
    /// <returns>The active read-only list of registered shard participants.</returns>
    private IReadOnlyList<IPlatformShardParticipant> ResolveParticipants()
    {
        IReadOnlyList<IPlatformShardParticipant>? cached = Volatile.Read(ref this._participants);
        if (cached is not null)
        {
            return cached;
        }

        if (this._serviceProvider is null || Volatile.Read(ref this._disposed) != 0)
        {
            return [];
        }

        IReadOnlyList<IPlatformShardParticipant> resolved = [.. this._serviceProvider.GetServices<IPlatformShardParticipant>()];
        return Interlocked.CompareExchange(ref this._participants, resolved, null) ?? resolved;
    }

    /// <summary>
    /// Enqueues a coalesced reconciliation pass when instance settings change.
    /// </summary>
    /// <param name="sender">The event source.</param>
    /// <param name="e">The updated instance settings event arguments.</param>
    private void OnSettingsChanged(object? sender, InstanceSettingsChangedEventArgs e)
    {
        if (Volatile.Read(ref this._disposed) == 0 && !this._lifecycleState.IsDraining)
        {
            _ = this._reconcileChannel.Writer.TryWrite(true);
        }
    }

    /// <summary>
    /// Unsubscribes from <see cref="IInstanceSettingsService.SettingsChanged"/> if currently subscribed.
    /// </summary>
    private void UnsubscribeFromSettings()
    {
        if (this._instanceSettingsService is not null && this._subscribedToSettings)
        {
            this._instanceSettingsService.SettingsChanged -= this.OnSettingsChanged;
            this._subscribedToSettings = false;
        }
    }

    /// <summary>
    /// Runs the combined periodic timer and coalesced reconciliation consumer loop until cancellation.
    /// </summary>
    /// <param name="cancellationToken">Token canceled when the host stops.</param>
    /// <returns>A <see cref="Task"/> representing the background execution loop.</returns>
    private Task RunBackgroundLoopAsync(CancellationToken cancellationToken)
    {
        Task timerTask = this.RunTimerLoopAsync(cancellationToken);
        Task consumerTask = this.RunConsumerLoopAsync(cancellationToken);
        return Task.WhenAll(timerTask, consumerTask);
    }

    /// <summary>
    /// Signals the reconciliation channel on each periodic timer tick.
    /// </summary>
    /// <param name="cancellationToken">Token canceled when the host stops.</param>
    /// <returns>A <see cref="Task"/> representing the timer loop.</returns>
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Background timer loop must isolate unexpected failures so future reconciliations continue.")]
    private async Task RunTimerLoopAsync(CancellationToken cancellationToken)
    {
        using PeriodicTimer timer = new(this._reconcileInterval, this._timeProvider);
        try
        {
            while (await timer.WaitForNextTickAsync(cancellationToken).ConfigureAwait(false))
            {
                _ = this._reconcileChannel.Writer.TryWrite(true);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Expected during shutdown.
        }
        catch (Exception ex)
        {
            LogBackgroundLoopError(this._logger, ex);
        }
    }

    /// <summary>
    /// Consumes coalesced reconciliation signals and runs <see cref="ReconcileOnceAsync"/> sequentially.
    /// </summary>
    /// <param name="cancellationToken">Token canceled when the host stops.</param>
    /// <returns>A <see cref="Task"/> representing the consumer loop.</returns>
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Background reconciliation consumer must isolate transient errors so subsequent ticks recover.")]
    private async Task RunConsumerLoopAsync(CancellationToken cancellationToken)
    {
        try
        {
            await foreach (bool _ in this._reconcileChannel.Reader.ReadAllAsync(cancellationToken).ConfigureAwait(false))
            {
                try
                {
                    await this.ReconcileOnceAsync(cancellationToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    break;
                }
                catch (Exception ex)
                {
                    LogBackgroundLoopError(this._logger, ex);
                }
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Expected during shutdown.
        }
    }

    /// <summary>
    /// Logs an isolated failure while reconciling a single platform shard participant.
    /// </summary>
    /// <param name="logger">The logger instance.</param>
    /// <param name="platformId">The participant platform identifier.</param>
    /// <param name="exception">The exception thrown by the participant.</param>
    [LoggerMessage(Level = LogLevel.Warning, Message = "Platform shard reconciliation failed for platform {PlatformId}.")]
    private static partial void LogParticipantReconcileError(ILogger logger, string platformId, Exception exception);

    /// <summary>
    /// Logs an isolated failure while preparing a single platform shard participant for drain.
    /// </summary>
    /// <param name="logger">The logger instance.</param>
    /// <param name="platformId">The participant platform identifier.</param>
    /// <param name="exception">The exception thrown by the participant.</param>
    [LoggerMessage(Level = LogLevel.Warning, Message = "Platform shard drain preparation failed for platform {PlatformId}.")]
    private static partial void LogParticipantDrainError(ILogger logger, string platformId, Exception exception);

    /// <summary>
    /// Logs an isolated failure while querying a participant's relative load score.
    /// </summary>
    /// <param name="logger">The logger instance.</param>
    /// <param name="platformId">The participant platform identifier.</param>
    /// <param name="exception">The exception thrown by the participant.</param>
    [LoggerMessage(Level = LogLevel.Warning, Message = "Platform shard load score query failed for platform {PlatformId}.")]
    private static partial void LogParticipantLoadScoreError(ILogger logger, string platformId, Exception exception);

    /// <summary>
    /// Logs an unexpected failure in the background shard reconciliation loop.
    /// </summary>
    /// <param name="logger">The logger instance.</param>
    /// <param name="exception">The exception that occurred.</param>
    [LoggerMessage(Level = LogLevel.Warning, Message = "Background platform shard coordinator loop tick failed.")]
    private static partial void LogBackgroundLoopError(ILogger logger, Exception exception);
}
