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
using System.Collections.Frozen;
using System.Diagnostics.CodeAnalysis;
using System.Threading.Channels;

namespace StreamActions.Core.Cluster;

/// <summary>
/// Coordinates dynamic virtual partition leases across clustered <see cref="NodeMode.Source"/> and <see cref="NodeMode.Sink"/> nodes
/// using Rendezvous Hashing and atomic compare-and-swap lease transitions.
/// </summary>
public sealed partial class DynamicPartitionLeaseCoordinator : IPartitionLeaseCoordinator, IHostedLifecycleService, IDisposable
{
    /// <summary>
    /// Default short handoff wait ceiling during graceful <see cref="NodeMode.Source"/> draining.
    /// </summary>
    private static readonly TimeSpan _defaultSourceHandoffWait = TimeSpan.FromSeconds(5);

    /// <summary>
    /// Polling cadence used while waiting for peers to claim handed-off <see cref="NodeMode.Source"/> leases.
    /// </summary>
    private static readonly TimeSpan _handoffPollInterval = TimeSpan.FromMilliseconds(250);

    /// <summary>
    /// Backing store for node membership heartbeats and atomic virtual partition leases.
    /// </summary>
    private readonly IClusterLeaseStore _leaseStore;

    /// <summary>
    /// Active topology metadata of the local host node.
    /// </summary>
    private readonly INodeTopology _nodeTopology;

    /// <summary>
    /// Shared node drain lifecycle state.
    /// </summary>
    private readonly INodeLifecycleState _lifecycleState;

    /// <summary>
    /// Host node bootstrap configuration options.
    /// </summary>
    private readonly NodeBootstrapOptions _nodeOptions;

    /// <summary>
    /// Optional cluster event bus used to publish and receive immediate rebalance notifications.
    /// </summary>
    private readonly IEventBus? _eventBus;

    /// <summary>
    /// Optional provider reporting the local node's aggregate relative load score for heartbeat updates.
    /// </summary>
    private readonly INodeLoadScoreProvider? _loadScoreProvider;

    /// <summary>
    /// Time provider driving lease timestamps, expiration checks, and periodic renewal ticks.
    /// </summary>
    private readonly TimeProvider _timeProvider;

    /// <summary>
    /// Logger for lease coordinator diagnostics.
    /// </summary>
    private readonly ILogger<DynamicPartitionLeaseCoordinator> _logger;

    /// <summary>
    /// Normalized partition role managed by this node (<c>source</c> or <c>sink</c>), or <see langword="null"/> when non-leasing.
    /// </summary>
    private readonly string? _activeRole;

    /// <summary>
    /// Whether this node actively acquires and renews virtual partition leases.
    /// </summary>
    private readonly bool _shouldRunLeasing;

    /// <summary>
    /// Whether this node registers periodic heartbeats in the cluster membership table.
    /// </summary>
    private readonly bool _shouldHeartbeat;

    /// <summary>
    /// Configured lease time-to-live duration.
    /// </summary>
    private readonly TimeSpan _leaseDuration;

    /// <summary>
    /// Configured periodic heartbeat and lease renewal interval.
    /// </summary>
    private readonly TimeSpan _renewInterval;

    /// <summary>
    /// Configured maximum graceful drain timeout.
    /// </summary>
    private readonly TimeSpan _gracefulDrainTimeout;

    /// <summary>
    /// Effective handoff wait ceiling for <see cref="NodeMode.Source"/> graceful drain.
    /// </summary>
    private readonly TimeSpan _sourceHandoffWait;

    /// <summary>
    /// UTC timestamp recorded when this coordinator instance was created.
    /// </summary>
    private readonly DateTimeOffset _startedAtUtc;

    /// <summary>
    /// Running assembly version reported in node heartbeat records.
    /// </summary>
    private readonly string? _softwareVersion;

    /// <summary>
    /// Gate serializing rebalance passes and graceful drain lease transitions.
    /// </summary>
    private readonly SemaphoreSlim _rebalanceGate = new(1, 1);

    /// <summary>
    /// Coalescing signal channel waking the background rebalance loop on timer ticks or cluster events.
    /// </summary>
    private readonly Channel<bool> _rebalanceChannel = Channel.CreateBounded<bool>(new BoundedChannelOptions(1)
    {
        FullMode = BoundedChannelFullMode.DropWrite,
        SingleReader = true,
        SingleWriter = false,
    });

    /// <summary>
    /// Atomically swapped immutable snapshot of currently owned buckets and their fencing tokens.
    /// </summary>
    private PartitionSnapshot _snapshot = PartitionSnapshot.Empty;

    /// <summary>
    /// Whether virtual partition rows for <see cref="_activeRole"/> have been seeded in <see cref="_leaseStore"/>.
    /// </summary>
    private bool _rowsSeeded;

    /// <summary>
    /// Event bus subscription handle for <see cref="ClusterPartitionRebalanceEvent"/>.
    /// </summary>
    private IDisposable? _rebalanceSubscription;

    /// <summary>
    /// Cancellation token source controlling the background periodic renewal loop.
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
    /// Initializes a new instance of the <see cref="DynamicPartitionLeaseCoordinator"/> class.
    /// </summary>
    /// <param name="leaseStore">The cluster lease store.</param>
    /// <param name="nodeTopology">The active node topology.</param>
    /// <param name="lifecycleState">The shared node drain lifecycle state.</param>
    /// <param name="bootstrapOptions">The host bootstrap options.</param>
    /// <param name="eventBus">Optional local/cluster event bus.</param>
    /// <param name="timeProvider">Optional time provider.</param>
    /// <param name="logger">Optional logger.</param>
    /// <param name="loadScoreProvider">Optional provider supplying the local node's relative load score.</param>
    [ActivatorUtilitiesConstructor]
    public DynamicPartitionLeaseCoordinator(
        IClusterLeaseStore leaseStore,
        INodeTopology nodeTopology,
        INodeLifecycleState lifecycleState,
        IOptions<BootstrapOptions> bootstrapOptions,
        IEventBus? eventBus = null,
        TimeProvider? timeProvider = null,
        ILogger<DynamicPartitionLeaseCoordinator>? logger = null,
        INodeLoadScoreProvider? loadScoreProvider = null)
        : this(leaseStore, nodeTopology, lifecycleState, bootstrapOptions, eventBus, timeProvider, logger, sourceHandoffWait: null, loadScoreProvider)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="DynamicPartitionLeaseCoordinator"/> class with an explicit source handoff wait override for testing.
    /// </summary>
    /// <param name="leaseStore">The cluster lease store.</param>
    /// <param name="nodeTopology">The active node topology.</param>
    /// <param name="lifecycleState">The shared node drain lifecycle state.</param>
    /// <param name="bootstrapOptions">The host bootstrap options.</param>
    /// <param name="eventBus">Optional local/cluster event bus.</param>
    /// <param name="timeProvider">Optional time provider.</param>
    /// <param name="logger">Optional logger.</param>
    /// <param name="sourceHandoffWait">Optional override for the maximum source handoff wait during graceful draining.</param>
    /// <param name="loadScoreProvider">Optional provider supplying the local node's relative load score.</param>
    internal DynamicPartitionLeaseCoordinator(
        IClusterLeaseStore leaseStore,
        INodeTopology nodeTopology,
        INodeLifecycleState lifecycleState,
        IOptions<BootstrapOptions> bootstrapOptions,
        IEventBus? eventBus,
        TimeProvider? timeProvider,
        ILogger<DynamicPartitionLeaseCoordinator>? logger,
        TimeSpan? sourceHandoffWait,
        INodeLoadScoreProvider? loadScoreProvider = null)
    {
        ArgumentNullException.ThrowIfNull(leaseStore);
        ArgumentNullException.ThrowIfNull(nodeTopology);
        ArgumentNullException.ThrowIfNull(lifecycleState);
        ArgumentNullException.ThrowIfNull(bootstrapOptions);

        this._leaseStore = leaseStore;
        this._nodeTopology = nodeTopology;
        this._lifecycleState = lifecycleState;
        this._nodeOptions = bootstrapOptions.Value.Node;
        this._eventBus = eventBus;
        this._loadScoreProvider = loadScoreProvider;
        this._timeProvider = timeProvider ?? TimeProvider.System;
        this._logger = logger ?? NullLogger<DynamicPartitionLeaseCoordinator>.Instance;

        this.AssignmentMode = this._nodeOptions.ShardingMode;
        this.VirtualBucketCount = Math.Max(1, this._nodeOptions.VirtualBucketCount);
        this._activeRole = this._nodeTopology.Mode switch
        {
            NodeMode.Source => "source",
            NodeMode.Sink => "sink",
            NodeMode.AllInOne or NodeMode.Web or NodeMode.Hub => null,
            _ => null,
        };
        this._shouldRunLeasing = this.AssignmentMode == ShardAssignmentMode.DynamicLease && this._activeRole is not null;
        this._shouldHeartbeat = this.AssignmentMode == ShardAssignmentMode.DynamicLease
            || this._nodeTopology.HostsClusterHub
            || (this._nodeTopology.Mode is NodeMode.Source or NodeMode.Sink && this._nodeTopology.TotalShards > 1);
        this._leaseDuration = TimeSpan.FromSeconds(Math.Max(1, this._nodeOptions.LeaseDurationSeconds));
        this._renewInterval = TimeSpan.FromSeconds(Math.Max(1, this._nodeOptions.LeaseRenewIntervalSeconds));
        this._gracefulDrainTimeout = TimeSpan.FromSeconds(Math.Max(0, this._nodeOptions.GracefulDrainTimeoutSeconds));

        TimeSpan requestedHandoffWait = sourceHandoffWait ?? _defaultSourceHandoffWait;
        this._sourceHandoffWait = requestedHandoffWait < TimeSpan.Zero
            ? TimeSpan.Zero
            : (requestedHandoffWait > this._gracefulDrainTimeout ? this._gracefulDrainTimeout : requestedHandoffWait);

        this._startedAtUtc = this._timeProvider.GetUtcNow();
        this._softwareVersion = typeof(DynamicPartitionLeaseCoordinator).Assembly.GetName().Version?.ToString();
    }

    /// <inheritdoc/>
    public ShardAssignmentMode AssignmentMode { get; }

    /// <inheritdoc/>
    public int VirtualBucketCount { get; }

    /// <inheritdoc/>
    public event EventHandler<PartitionOwnershipChangedEventArgs>? OwnershipChanged;

    /// <inheritdoc/>
    public IReadOnlyCollection<int> GetOwnedBuckets(string role)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(role);

        return !this._shouldRunLeasing
            || !string.Equals(role.Trim(), this._activeRole, StringComparison.OrdinalIgnoreCase)
            ? []
            : (IReadOnlyCollection<int>)Volatile.Read(ref this._snapshot).Buckets;
    }

    /// <inheritdoc/>
    public bool IsBucketOwned(string role, int bucketId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(role);

        return this._shouldRunLeasing
            && string.Equals(role.Trim(), this._activeRole, StringComparison.OrdinalIgnoreCase) && Volatile.Read(ref this._snapshot).Buckets.Contains(bucketId);
    }

    /// <inheritdoc/>
    public long? GetFencingToken(string role, int bucketId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(role);

        return !this._shouldRunLeasing
            || !string.Equals(role.Trim(), this._activeRole, StringComparison.OrdinalIgnoreCase)
            ? null
            : Volatile.Read(ref this._snapshot).FencingTokens.TryGetValue(bucketId, out long token)
            ? token
            : null;
    }

    /// <inheritdoc/>
    public async ValueTask TriggerRebalanceAsync(CancellationToken cancellationToken = default)
    {
        if (Volatile.Read(ref this._disposed) != 0 || !this._shouldRunLeasing)
        {
            return;
        }

        await this.RebalanceOnceAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc/>
    public Task StartingAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    /// <inheritdoc/>
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref this._disposed) != 0, this);
        cancellationToken.ThrowIfCancellationRequested();

        if (!this._shouldHeartbeat)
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

        if (this._shouldRunLeasing)
        {
            DateTimeOffset now = this._timeProvider.GetUtcNow();
            await this._leaseStore
                .EnsurePartitionRowsAsync(this._activeRole!, this.VirtualBucketCount, now, cancellationToken)
                .ConfigureAwait(false);
            this._rowsSeeded = true;

            await this.RebalanceOnceAsync(cancellationToken).ConfigureAwait(false);

            if (this._eventBus is not null)
            {
                IDisposable subscription = this._eventBus.Subscribe<ClusterPartitionRebalanceEvent>((evt, ct) =>
                {
                    if (string.Equals(evt.Role, this._activeRole, StringComparison.OrdinalIgnoreCase)
                        && !string.Equals(evt.OriginInstanceId, this._nodeTopology.InstanceId, StringComparison.Ordinal))
                    {
                        _ = this._rebalanceChannel.Writer.TryWrite(true);
                    }

                    return ValueTask.CompletedTask;
                });

                Interlocked.Exchange(ref this._rebalanceSubscription, subscription)?.Dispose();
            }
        }
        else
        {
            await this.UpsertHeartbeatIfActiveAsync(this._timeProvider.GetUtcNow(), cancellationToken).ConfigureAwait(false);
        }

        this._backgroundTask = this.RunBackgroundLoopAsync(stoppingToken);
    }

    /// <inheritdoc/>
    public Task StartedAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    /// <inheritdoc/>
    public async Task StoppingAsync(CancellationToken cancellationToken)
    {
        this._lifecycleState.MarkDraining();

        if (Volatile.Read(ref this._disposed) != 0 || !this._shouldHeartbeat)
        {
            return;
        }

        DateTimeOffset now = this._timeProvider.GetUtcNow();
        string myId = this._nodeTopology.InstanceId;
        await this._leaseStore.MarkNodeDrainingAsync(myId, now, cancellationToken).ConfigureAwait(false);

        if (!this._shouldRunLeasing)
        {
            return;
        }

        try
        {
            await this._rebalanceGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (ObjectDisposedException)
        {
            return;
        }

        try
        {
            if (this._nodeTopology.Mode == NodeMode.Source)
            {
                await this.DrainSourceNodeAsync(myId, now, cancellationToken).ConfigureAwait(false);
            }
            else if (this._nodeTopology.Mode == NodeMode.Sink)
            {
                await this.DrainSinkNodeAsync(myId, now, cancellationToken).ConfigureAwait(false);
            }
        }
        finally
        {
            _ = this._rebalanceGate.Release();
        }
    }

    /// <inheritdoc/>
    public async Task StopAsync(CancellationToken cancellationToken)
    {
        Interlocked.Exchange(ref this._rebalanceSubscription, null)?.Dispose();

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

        Interlocked.Exchange(ref this._rebalanceSubscription, null)?.Dispose();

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

        _ = this._rebalanceChannel.Writer.TryComplete();
        this._rebalanceGate.Dispose();
    }

    /// <summary>
    /// Executes a single deterministic heartbeat, lease renewal, cooperative surrender, and acquisition pass.
    /// </summary>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="Task"/> representing the rebalance pass.</returns>
    internal async Task RebalanceOnceAsync(CancellationToken cancellationToken = default)
    {
        if (Volatile.Read(ref this._disposed) != 0)
        {
            return;
        }

        try
        {
            await this._rebalanceGate.WaitAsync(cancellationToken).ConfigureAwait(false);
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

            DateTimeOffset now = this._timeProvider.GetUtcNow();
            if (!this._lifecycleState.IsDraining && this._shouldHeartbeat)
            {
                await this.UpsertHeartbeatIfActiveAsync(now, cancellationToken).ConfigureAwait(false);
            }

            if (!this._shouldRunLeasing || this._lifecycleState.IsDraining)
            {
                return;
            }

            if (!this._rowsSeeded)
            {
                await this._leaseStore
                    .EnsurePartitionRowsAsync(this._activeRole!, this.VirtualBucketCount, now, cancellationToken)
                    .ConfigureAwait(false);
                this._rowsSeeded = true;
            }

            DateTimeOffset cutoff = now - this._leaseDuration;
            DateTimeOffset expiresAt = now + this._leaseDuration;
            IReadOnlyList<ClusterNodeEntity> activeNodes = await this._leaseStore
                .GetActiveNodesAsync(cutoff, modeFilter: this._nodeTopology.Mode, cancellationToken: cancellationToken)
                .ConfigureAwait(false);

            List<string> activePeerIds = [];
            foreach (ClusterNodeEntity node in activeNodes)
            {
                if (!node.IsDraining && node.LastHeartbeatUtc > cutoff)
                {
                    activePeerIds.Add(node.InstanceId);
                }
            }

            List<string> sortedPeers = RendezvousPartitionAssigner.NormalizeAndSortPeers(activePeerIds);
            if (sortedPeers.Count == 0)
            {
                sortedPeers = [this._nodeTopology.InstanceId];
            }

            IReadOnlyList<ClusterPartitionLeaseEntity> leases = await this._leaseStore
                .GetPartitionLeasesAsync(this._activeRole!, cancellationToken)
                .ConfigureAwait(false);

            string myId = this._nodeTopology.InstanceId;
            Dictionary<int, long> nextTokens = [];
            bool releasedSurplus = false;

            foreach (ClusterPartitionLeaseEntity lease in leases)
            {
                if (lease.BucketId < 0 || lease.BucketId >= this.VirtualBucketCount)
                {
                    continue;
                }

                if (!string.Equals(lease.OwnerInstanceId, myId, StringComparison.Ordinal))
                {
                    continue;
                }

                string desiredOwner = RendezvousPartitionAssigner.SelectOwnerFromSortedPeers(lease.BucketId, sortedPeers);
                if (string.Equals(desiredOwner, myId, StringComparison.Ordinal))
                {
                    if (lease.IsHandingOff)
                    {
                        long? reacquired = await this._leaseStore
                            .TryAcquireLeaseAsync(this._activeRole!, lease.BucketId, myId, lease.FencingToken, now, expiresAt, cancellationToken)
                            .ConfigureAwait(false);
                        if (reacquired.HasValue)
                        {
                            nextTokens[lease.BucketId] = reacquired.Value;
                        }
                    }
                    else
                    {
                        bool renewed = await this._leaseStore
                            .TryRenewLeaseAsync(this._activeRole!, lease.BucketId, myId, now, expiresAt, cancellationToken)
                            .ConfigureAwait(false);
                        if (renewed)
                        {
                            nextTokens[lease.BucketId] = lease.FencingToken;
                        }
                    }
                }
                else
                {
                    await this._leaseStore
                        .ReleaseLeaseAsync(this._activeRole!, lease.BucketId, myId, now, cancellationToken)
                        .ConfigureAwait(false);
                    releasedSurplus = true;
                }
            }

            if (releasedSurplus && this._eventBus is not null)
            {
                await this._eventBus
                    .PublishAsync(
                        new ClusterPartitionRebalanceEvent(this._activeRole!, "cooperative_surrender", myId, now),
                        cancellationToken)
                    .ConfigureAwait(false);
            }

            foreach (ClusterPartitionLeaseEntity lease in leases)
            {
                if (lease.BucketId < 0 || lease.BucketId >= this.VirtualBucketCount)
                {
                    continue;
                }

                if (string.Equals(lease.OwnerInstanceId, myId, StringComparison.Ordinal))
                {
                    continue;
                }

                string desiredOwner = RendezvousPartitionAssigner.SelectOwnerFromSortedPeers(lease.BucketId, sortedPeers);
                if (!string.Equals(desiredOwner, myId, StringComparison.Ordinal))
                {
                    continue;
                }

                bool canAttempt = lease.OwnerInstanceId is null
                    || lease.IsHandingOff
                    || lease.LeaseExpiresAtUtc <= now;
                if (!canAttempt)
                {
                    continue;
                }

                long? acquiredToken = await this._leaseStore
                    .TryAcquireLeaseAsync(this._activeRole!, lease.BucketId, myId, lease.FencingToken, now, expiresAt, cancellationToken)
                    .ConfigureAwait(false);
                if (acquiredToken.HasValue)
                {
                    nextTokens[lease.BucketId] = acquiredToken.Value;
                }
            }

            this.SwapSnapshotAndNotify(this._activeRole!, nextTokens);
        }
        finally
        {
            if (Volatile.Read(ref this._disposed) == 0)
            {
                try
                {
                    _ = this._rebalanceGate.Release();
                }
                catch (ObjectDisposedException)
                {
                    // Expected if Dispose ran concurrently.
                }
            }
        }
    }

    /// <summary>
    /// Marks <see cref="NodeMode.Source"/> leases as handing off, optionally waits briefly for peers to claim them, and releases any remainder.
    /// </summary>
    /// <param name="instanceId">The draining source node instance identifier.</param>
    /// <param name="nowUtc">The UTC timestamp when draining started.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="Task"/> representing the drain sequence.</returns>
    private async Task DrainSourceNodeAsync(string instanceId, DateTimeOffset nowUtc, CancellationToken cancellationToken)
    {
        IReadOnlyList<ClusterPartitionLeaseEntity> leases = await this._leaseStore
            .GetPartitionLeasesAsync(this._activeRole!, cancellationToken)
            .ConfigureAwait(false);

        int handedOffCount = 0;
        foreach (ClusterPartitionLeaseEntity lease in leases)
        {
            if (string.Equals(lease.OwnerInstanceId, instanceId, StringComparison.Ordinal))
            {
                if (await this._leaseStore
                    .MarkLeaseHandingOffAsync(this._activeRole!, lease.BucketId, instanceId, nowUtc, cancellationToken)
                    .ConfigureAwait(false))
                {
                    handedOffCount++;
                }
            }
        }

        if (handedOffCount > 0)
        {
            if (this._eventBus is not null)
            {
                await this._eventBus
                    .PublishAsync(
                        new ClusterPartitionRebalanceEvent(this._activeRole!, "source_draining", instanceId, nowUtc),
                        cancellationToken)
                    .ConfigureAwait(false);
            }

            DateTimeOffset cutoff = nowUtc - this._leaseDuration;
            IReadOnlyList<ClusterNodeEntity> peers = await this._leaseStore
                .GetActiveNodesAsync(cutoff, modeFilter: NodeMode.Source, cancellationToken: cancellationToken)
                .ConfigureAwait(false);

            bool hasOtherPeers = false;
            foreach (ClusterNodeEntity peer in peers)
            {
                if (!peer.IsDraining
                    && peer.LastHeartbeatUtc > cutoff
                    && !string.Equals(peer.InstanceId, instanceId, StringComparison.Ordinal))
                {
                    hasOtherPeers = true;
                    break;
                }
            }

            if (hasOtherPeers && this._sourceHandoffWait > TimeSpan.Zero)
            {
                DateTimeOffset deadline = this._timeProvider.GetUtcNow() + this._sourceHandoffWait;
                while (this._timeProvider.GetUtcNow() < deadline)
                {
                    IReadOnlyList<ClusterPartitionLeaseEntity> currentLeases = await this._leaseStore
                        .GetPartitionLeasesAsync(this._activeRole!, cancellationToken)
                        .ConfigureAwait(false);

                    bool anyStillOwned = false;
                    foreach (ClusterPartitionLeaseEntity current in currentLeases)
                    {
                        if (string.Equals(current.OwnerInstanceId, instanceId, StringComparison.Ordinal))
                        {
                            anyStillOwned = true;
                            break;
                        }
                    }

                    if (!anyStillOwned)
                    {
                        break;
                    }

                    TimeSpan remaining = deadline - this._timeProvider.GetUtcNow();
                    if (remaining <= TimeSpan.Zero)
                    {
                        break;
                    }

                    TimeSpan delay = remaining < _handoffPollInterval ? remaining : _handoffPollInterval;
                    await Task.Delay(delay, this._timeProvider, cancellationToken).ConfigureAwait(false);
                }
            }
        }

        await this._leaseStore
            .ReleaseAllLeasesForInstanceAsync(instanceId, this._timeProvider.GetUtcNow(), cancellationToken)
            .ConfigureAwait(false);

        this.SwapSnapshotAndNotify(this._activeRole!, []);
    }

    /// <summary>
    /// Immediately releases all leases owned by a draining <see cref="NodeMode.Sink"/> node and notifies peers.
    /// </summary>
    /// <param name="instanceId">The draining sink node instance identifier.</param>
    /// <param name="nowUtc">The UTC timestamp when draining started.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="Task"/> representing the drain sequence.</returns>
    private async Task DrainSinkNodeAsync(string instanceId, DateTimeOffset nowUtc, CancellationToken cancellationToken)
    {
        await this._leaseStore
            .ReleaseAllLeasesForInstanceAsync(instanceId, nowUtc, cancellationToken)
            .ConfigureAwait(false);

        this.SwapSnapshotAndNotify(this._activeRole!, []);

        if (this._eventBus is not null)
        {
            await this._eventBus
                .PublishAsync(
                    new ClusterPartitionRebalanceEvent(this._activeRole!, "sink_draining", instanceId, nowUtc),
                    cancellationToken)
                .ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Upserts this node's heartbeat record when not draining.
    /// </summary>
    /// <param name="nowUtc">The current UTC timestamp.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the upsert operation.</returns>
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Load score calculation errors must not prevent cluster heartbeats from succeeding.")]
    private async ValueTask UpsertHeartbeatIfActiveAsync(DateTimeOffset nowUtc, CancellationToken cancellationToken)
    {
        if (this._lifecycleState.IsDraining)
        {
            return;
        }

        double loadScore = 0.0d;
        if (this._loadScoreProvider is not null)
        {
            try
            {
                double reported = await this._loadScoreProvider.GetCurrentLoadScoreAsync(cancellationToken).ConfigureAwait(false);
                if (double.IsFinite(reported) && reported > 0.0d)
                {
                    loadScore = reported;
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                LogLoadScoreError(this._logger, ex);
            }
        }

        ClusterNodeEntity entity = new()
        {
            InstanceId = this._nodeTopology.InstanceId,
            Mode = this._nodeTopology.Mode,
            RunsWebFrontend = this._nodeTopology.RunsWebFrontend,
            HostsClusterHub = this._nodeTopology.HostsClusterHub,
            HubPeerUrl = string.IsNullOrWhiteSpace(this._nodeOptions.HubPeerUrl) ? null : this._nodeOptions.HubPeerUrl.Trim(),
            SoftwareVersion = this._softwareVersion,
            IsDraining = false,
            LoadScore = loadScore,
            StartedAtUtc = this._startedAtUtc,
            LastHeartbeatUtc = nowUtc,
        };

        await this._leaseStore.UpsertNodeHeartbeatAsync(entity, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Atomically replaces the active bucket ownership snapshot and raises <see cref="OwnershipChanged"/> when buckets changed.
    /// </summary>
    /// <param name="role">The active role name.</param>
    /// <param name="nextTokens">The newly owned bucket-to-fencing-token map.</param>
    private void SwapSnapshotAndNotify(string role, Dictionary<int, long> nextTokens)
    {
        FrozenSet<int> nextBuckets = nextTokens.Keys.ToFrozenSet();
        PartitionSnapshot nextSnapshot = new(nextBuckets, nextTokens.ToFrozenDictionary());
        PartitionSnapshot previousSnapshot = Interlocked.Exchange(ref this._snapshot, nextSnapshot);

        List<int> acquired = [];
        foreach (int bucket in nextBuckets)
        {
            if (!previousSnapshot.Buckets.Contains(bucket))
            {
                acquired.Add(bucket);
            }
        }

        List<int> released = [];
        foreach (int bucket in previousSnapshot.Buckets)
        {
            if (!nextBuckets.Contains(bucket))
            {
                released.Add(bucket);
            }
        }

        if (acquired.Count == 0 && released.Count == 0)
        {
            return;
        }

        acquired.Sort();
        released.Sort();
        List<int> owned = [.. nextBuckets];
        owned.Sort();

        this.OwnershipChanged?.Invoke(
            this,
            new PartitionOwnershipChangedEventArgs(role, owned, acquired, released));
    }

    /// <summary>
    /// Runs the combined periodic renewal timer and rebalance signal consumer loop until cancellation.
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
    /// Signals the rebalance channel on each periodic renewal timer tick.
    /// </summary>
    /// <param name="cancellationToken">Token canceled when the host stops.</param>
    /// <returns>A <see cref="Task"/> representing the timer loop.</returns>
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Background timer loop must isolate unexpected failures so future heartbeats continue.")]
    private async Task RunTimerLoopAsync(CancellationToken cancellationToken)
    {
        using PeriodicTimer timer = new(this._renewInterval, this._timeProvider);
        try
        {
            while (await timer.WaitForNextTickAsync(cancellationToken).ConfigureAwait(false))
            {
                _ = this._rebalanceChannel.Writer.TryWrite(true);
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
    /// Consumes coalesced rebalance signals and runs <see cref="RebalanceOnceAsync"/> sequentially.
    /// </summary>
    /// <param name="cancellationToken">Token canceled when the host stops.</param>
    /// <returns>A <see cref="Task"/> representing the consumer loop.</returns>
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Background rebalance consumer must isolate transient store errors so subsequent ticks recover.")]
    private async Task RunConsumerLoopAsync(CancellationToken cancellationToken)
    {
        try
        {
            await foreach (bool _ in this._rebalanceChannel.Reader.ReadAllAsync(cancellationToken).ConfigureAwait(false))
            {
                try
                {
                    await this.RebalanceOnceAsync(cancellationToken).ConfigureAwait(false);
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
    /// Logs unexpected background lease coordinator failures.
    /// </summary>
    /// <param name="logger">The logger instance.</param>
    /// <param name="exception">The exception that occurred.</param>
    [LoggerMessage(Level = LogLevel.Warning, Message = "Background partition lease rebalance tick failed.")]
    private static partial void LogBackgroundLoopError(ILogger logger, Exception exception);

    /// <summary>
    /// Logs failures raised when querying the local node load score provider during heartbeats.
    /// </summary>
    /// <param name="logger">The logger instance.</param>
    /// <param name="exception">The exception that occurred.</param>
    [LoggerMessage(Level = LogLevel.Warning, Message = "Failed to query node load score during cluster heartbeat; defaulting to 0.")]
    private static partial void LogLoadScoreError(ILogger logger, Exception exception);

    /// <summary>
    /// Immutable point-in-time snapshot of owned buckets and their fencing tokens.
    /// </summary>
    /// <param name="Buckets">The frozen set of owned virtual bucket identifiers.</param>
    /// <param name="FencingTokens">The frozen mapping from owned bucket identifier to fencing token.</param>
    private sealed record PartitionSnapshot(
        FrozenSet<int> Buckets,
        FrozenDictionary<int, long> FencingTokens)
    {
        /// <summary>
        /// Empty initial partition snapshot.
        /// </summary>
        public static PartitionSnapshot Empty { get; } = new(
            [],
            FrozenDictionary<int, long>.Empty);
    }
}
