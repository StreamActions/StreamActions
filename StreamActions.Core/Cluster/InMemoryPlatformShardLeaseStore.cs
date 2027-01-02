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

using Microsoft.Extensions.Options;
using StreamActions.Core.Configuration;
using StreamActions.Core.Entities.Configuration;
using System.Diagnostics.CodeAnalysis;

namespace StreamActions.Core.Cluster;

/// <summary>
/// Thread-safe in-memory implementation of <see cref="IPlatformShardLeaseStore"/> for tests and non-database environments.
/// </summary>
public sealed class InMemoryPlatformShardLeaseStore : IPlatformShardLeaseStore
{
    /// <summary>
    /// Cluster lease store providing active source node heartbeat metadata.
    /// </summary>
    private readonly IClusterLeaseStore _clusterLeaseStore;

    /// <summary>
    /// Active topology metadata of the local host node.
    /// </summary>
    private readonly INodeTopology _nodeTopology;

    /// <summary>
    /// Time provider supplying lease timestamps and expiration evaluation.
    /// </summary>
    private readonly TimeProvider _timeProvider;

    /// <summary>
    /// Configured lease duration applied to acquired and renewed shard leases.
    /// </summary>
    private readonly TimeSpan _leaseDuration;

    /// <summary>
    /// Synchronization lock ensuring atomic compare-and-swap transitions across shard leases.
    /// </summary>
    private readonly Lock _gate = new();

    /// <summary>
    /// Stored shard lease records keyed by normalized (<c>PlatformId</c>, <c>ScopeKey</c>, <c>ShardIndex</c>).
    /// </summary>
    private readonly Dictionary<(string PlatformId, string ScopeKey, int ShardIndex), PlatformShardLeaseEntity> _leases = [];

    /// <summary>
    /// Initializes a new instance of the <see cref="InMemoryPlatformShardLeaseStore"/> class.
    /// </summary>
    /// <param name="clusterLeaseStore">The cluster lease store providing active node heartbeats.</param>
    /// <param name="nodeTopology">The active topology of the local node.</param>
    /// <param name="bootstrapOptions">The host bootstrap options containing lease duration settings.</param>
    /// <param name="timeProvider">Optional time provider; defaults to <see cref="TimeProvider.System"/>.</param>
    public InMemoryPlatformShardLeaseStore(
        IClusterLeaseStore clusterLeaseStore,
        INodeTopology nodeTopology,
        IOptions<BootstrapOptions> bootstrapOptions,
        TimeProvider? timeProvider = null)
    {
        ArgumentNullException.ThrowIfNull(clusterLeaseStore);
        ArgumentNullException.ThrowIfNull(nodeTopology);
        ArgumentNullException.ThrowIfNull(bootstrapOptions);

        this._clusterLeaseStore = clusterLeaseStore;
        this._nodeTopology = nodeTopology;
        this._timeProvider = timeProvider ?? TimeProvider.System;
        this._leaseDuration = TimeSpan.FromSeconds(Math.Max(1, bootstrapOptions.Value.Node.LeaseDurationSeconds));
    }

    /// <inheritdoc/>
    public async ValueTask<IReadOnlyList<ActiveSourceNodeInfo>> GetActiveSourceNodesAsync(
        CancellationToken cancellationToken = default)
    {
        DateTimeOffset cutoff = this._timeProvider.GetUtcNow() - this._leaseDuration;
        IReadOnlyList<ClusterNodeEntity> nodes = await this._clusterLeaseStore
            .GetActiveNodesAsync(cutoff, cancellationToken: cancellationToken)
            .ConfigureAwait(false);

        List<ActiveSourceNodeInfo> activeSources = [];
        foreach (ClusterNodeEntity node in nodes)
        {
            if (node.Mode is NodeMode.Source or NodeMode.AllInOne)
            {
                activeSources.Add(new ActiveSourceNodeInfo(
                    node.InstanceId,
                    node.IsDraining,
                    node.LoadScore,
                    node.LastHeartbeatUtc));
            }
        }

        activeSources.Sort(static (a, b) => StringComparer.Ordinal.Compare(a.InstanceId, b.InstanceId));
        return activeSources;
    }

    /// <inheritdoc/>
    public async ValueTask<bool> IsSourceLeaderAsync(CancellationToken cancellationToken = default)
    {
        if (this._nodeTopology.Mode == NodeMode.AllInOne)
        {
            return true;
        }

        if (!this._nodeTopology.RunsPlatformSources)
        {
            return false;
        }

        IReadOnlyList<ActiveSourceNodeInfo> activeSources = await this
            .GetActiveSourceNodesAsync(cancellationToken)
            .ConfigureAwait(false);

        string? leaderInstanceId = null;
        foreach (ActiveSourceNodeInfo node in activeSources)
        {
            if (node.IsDraining)
            {
                continue;
            }

            if (leaderInstanceId is null || StringComparer.Ordinal.Compare(node.InstanceId, leaderInstanceId) < 0)
            {
                leaderInstanceId = node.InstanceId;
            }
        }

        return leaderInstanceId is null
            ? this._nodeTopology.TotalShards <= 1 || this._nodeTopology.ShardId == 0
            : string.Equals(leaderInstanceId, this._nodeTopology.InstanceId, StringComparison.Ordinal);
    }

    /// <inheritdoc/>
    public ValueTask<IReadOnlyList<PlatformShardLease>> GetShardLeasesAsync(
        string platformId,
        string scopeKey,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(platformId);
        ArgumentException.ThrowIfNullOrWhiteSpace(scopeKey);
        cancellationToken.ThrowIfCancellationRequested();

        string normalizedPlatformId = NormalizePlatformId(platformId);
        string normalizedScopeKey = scopeKey.Trim();
        List<PlatformShardLease> results = [];

        lock (this._gate)
        {
            foreach (PlatformShardLeaseEntity entry in this._leases.Values)
            {
                if (string.Equals(entry.PlatformId, normalizedPlatformId, StringComparison.Ordinal)
                    && string.Equals(entry.ScopeKey, normalizedScopeKey, StringComparison.Ordinal))
                {
                    results.Add(ToRecord(entry));
                }
            }
        }

        results.Sort(static (a, b) => a.ShardIndex.CompareTo(b.ShardIndex));
        return ValueTask.FromResult<IReadOnlyList<PlatformShardLease>>(results);
    }

    /// <inheritdoc/>
    public ValueTask EnsureShardSlotsAsync(
        string platformId,
        string scopeKey,
        string? externalCoordinatorId,
        int desiredShardCount,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(platformId);
        ArgumentException.ThrowIfNullOrWhiteSpace(scopeKey);
        ArgumentOutOfRangeException.ThrowIfLessThan(desiredShardCount, 0);
        cancellationToken.ThrowIfCancellationRequested();

        string normalizedPlatformId = NormalizePlatformId(platformId);
        string normalizedScopeKey = scopeKey.Trim();
        string? normalizedCoordinatorId = externalCoordinatorId?.Trim();
        DateTimeOffset nowUtc = this._timeProvider.GetUtcNow();

        lock (this._gate)
        {
            if (externalCoordinatorId is not null)
            {
                string? coordinatorValue = string.IsNullOrWhiteSpace(normalizedCoordinatorId) ? null : normalizedCoordinatorId;
                foreach (PlatformShardLeaseEntity existing in this._leases.Values)
                {
                    if (string.Equals(existing.PlatformId, normalizedPlatformId, StringComparison.Ordinal)
                        && string.Equals(existing.ScopeKey, normalizedScopeKey, StringComparison.Ordinal))
                    {
                        existing.ExternalCoordinatorId = coordinatorValue;
                        existing.UpdatedAtUtc = nowUtc;
                    }
                }
            }

            string? initialCoordinatorId = string.IsNullOrWhiteSpace(normalizedCoordinatorId) ? null : normalizedCoordinatorId;
            for (int shardIndex = 0; shardIndex < desiredShardCount; shardIndex++)
            {
                (string PlatformId, string ScopeKey, int ShardIndex) key = (normalizedPlatformId, normalizedScopeKey, shardIndex);
                if (!this._leases.ContainsKey(key))
                {
                    this._leases[key] = new PlatformShardLeaseEntity
                    {
                        PlatformId = normalizedPlatformId,
                        ScopeKey = normalizedScopeKey,
                        ExternalCoordinatorId = initialCoordinatorId,
                        ShardIndex = shardIndex,
                        OwnerInstanceId = null,
                        FencingToken = 0,
                        TransportKind = PlatformShardTransportKind.WebSocket,
                        ShardStatus = null,
                        IsHandingOff = false,
                        PendingOwnerInstanceId = null,
                        LeaseAcquiredAtUtc = nowUtc,
                        LeaseExpiresAtUtc = nowUtc,
                        UpdatedAtUtc = nowUtc,
                    };
                }
            }
        }

        return ValueTask.CompletedTask;
    }

    /// <inheritdoc/>
    public ValueTask<int> PruneReleasedShardSlotsAboveAsync(
        string platformId,
        string scopeKey,
        int targetShardCount,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(platformId);
        ArgumentException.ThrowIfNullOrWhiteSpace(scopeKey);
        ArgumentOutOfRangeException.ThrowIfLessThan(targetShardCount, 0);
        cancellationToken.ThrowIfCancellationRequested();

        string normalizedPlatformId = NormalizePlatformId(platformId);
        string normalizedScopeKey = scopeKey.Trim();
        List<(string PlatformId, string ScopeKey, int ShardIndex)> keysToRemove = [];

        lock (this._gate)
        {
            foreach (KeyValuePair<(string PlatformId, string ScopeKey, int ShardIndex), PlatformShardLeaseEntity> pair in this._leases)
            {
                PlatformShardLeaseEntity entry = pair.Value;
                if (string.Equals(entry.PlatformId, normalizedPlatformId, StringComparison.Ordinal)
                    && string.Equals(entry.ScopeKey, normalizedScopeKey, StringComparison.Ordinal)
                    && entry.ShardIndex >= targetShardCount
                    && entry.OwnerInstanceId is null)
                {
                    keysToRemove.Add(pair.Key);
                }
            }

            foreach ((string PlatformId, string ScopeKey, int ShardIndex) key in keysToRemove)
            {
                _ = this._leases.Remove(key);
            }
        }

        return ValueTask.FromResult(keysToRemove.Count);
    }

    /// <inheritdoc/>
    public ValueTask<long?> TryAcquireShardLeaseAsync(
        string platformId,
        string scopeKey,
        int shardIndex,
        long expectedFencingToken,
        PlatformShardTransportKind transportKind,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(platformId);
        ArgumentException.ThrowIfNullOrWhiteSpace(scopeKey);
        cancellationToken.ThrowIfCancellationRequested();

        string normalizedPlatformId = NormalizePlatformId(platformId);
        string normalizedScopeKey = scopeKey.Trim();
        string currentInstanceId = this._nodeTopology.InstanceId;
        DateTimeOffset nowUtc = this._timeProvider.GetUtcNow();
        DateTimeOffset expiresAtUtc = nowUtc + this._leaseDuration;

        lock (this._gate)
        {
            if (!this._leases.TryGetValue((normalizedPlatformId, normalizedScopeKey, shardIndex), out PlatformShardLeaseEntity? lease))
            {
                return ValueTask.FromResult<long?>(null);
            }

            if (lease.FencingToken != expectedFencingToken)
            {
                return ValueTask.FromResult<long?>(null);
            }

            bool isAcquirable = lease.OwnerInstanceId is null
                || string.Equals(lease.OwnerInstanceId, currentInstanceId, StringComparison.Ordinal)
                || lease.LeaseExpiresAtUtc <= nowUtc
                || lease.IsHandingOff;

            if (!isAcquirable)
            {
                return ValueTask.FromResult<long?>(null);
            }

            long nextFencingToken = expectedFencingToken + 1;
            lease.OwnerInstanceId = currentInstanceId;
            lease.FencingToken = nextFencingToken;
            lease.TransportKind = transportKind;
            lease.IsHandingOff = false;
            lease.PendingOwnerInstanceId = null;
            lease.LeaseAcquiredAtUtc = nowUtc;
            lease.LeaseExpiresAtUtc = expiresAtUtc;
            lease.UpdatedAtUtc = nowUtc;

            return ValueTask.FromResult<long?>(nextFencingToken);
        }
    }

    /// <inheritdoc/>
    public ValueTask<bool> TryRenewShardLeaseAsync(
        string platformId,
        string scopeKey,
        int shardIndex,
        long fencingToken,
        string? shardStatus = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(platformId);
        ArgumentException.ThrowIfNullOrWhiteSpace(scopeKey);
        cancellationToken.ThrowIfCancellationRequested();

        string normalizedPlatformId = NormalizePlatformId(platformId);
        string normalizedScopeKey = scopeKey.Trim();
        string currentInstanceId = this._nodeTopology.InstanceId;
        DateTimeOffset nowUtc = this._timeProvider.GetUtcNow();
        DateTimeOffset expiresAtUtc = nowUtc + this._leaseDuration;

        lock (this._gate)
        {
            if (!this._leases.TryGetValue((normalizedPlatformId, normalizedScopeKey, shardIndex), out PlatformShardLeaseEntity? lease))
            {
                return ValueTask.FromResult(false);
            }

            if (!string.Equals(lease.OwnerInstanceId, currentInstanceId, StringComparison.Ordinal)
                || lease.FencingToken != fencingToken
                || lease.IsHandingOff)
            {
                return ValueTask.FromResult(false);
            }

            lease.LeaseExpiresAtUtc = expiresAtUtc;
            lease.UpdatedAtUtc = nowUtc;
            if (shardStatus is not null)
            {
                lease.ShardStatus = string.IsNullOrWhiteSpace(shardStatus) ? null : shardStatus.Trim();
            }

            return ValueTask.FromResult(true);
        }
    }

    /// <inheritdoc/>
    public ValueTask<bool> MarkShardHandingOffAsync(
        string platformId,
        string scopeKey,
        int shardIndex,
        string? pendingOwnerInstanceId = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(platformId);
        ArgumentException.ThrowIfNullOrWhiteSpace(scopeKey);
        cancellationToken.ThrowIfCancellationRequested();

        string normalizedPlatformId = NormalizePlatformId(platformId);
        string normalizedScopeKey = scopeKey.Trim();
        string currentInstanceId = this._nodeTopology.InstanceId;
        DateTimeOffset nowUtc = this._timeProvider.GetUtcNow();

        lock (this._gate)
        {
            if (!this._leases.TryGetValue((normalizedPlatformId, normalizedScopeKey, shardIndex), out PlatformShardLeaseEntity? lease))
            {
                return ValueTask.FromResult(false);
            }

            if (!string.Equals(lease.OwnerInstanceId, currentInstanceId, StringComparison.Ordinal))
            {
                return ValueTask.FromResult(false);
            }

            lease.IsHandingOff = true;
            lease.PendingOwnerInstanceId = string.IsNullOrWhiteSpace(pendingOwnerInstanceId) ? null : pendingOwnerInstanceId.Trim();
            lease.UpdatedAtUtc = nowUtc;
            return ValueTask.FromResult(true);
        }
    }

    /// <inheritdoc/>
    public ValueTask ReleaseShardLeaseAsync(
        string platformId,
        string scopeKey,
        int shardIndex,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(platformId);
        ArgumentException.ThrowIfNullOrWhiteSpace(scopeKey);
        cancellationToken.ThrowIfCancellationRequested();

        string normalizedPlatformId = NormalizePlatformId(platformId);
        string normalizedScopeKey = scopeKey.Trim();
        string currentInstanceId = this._nodeTopology.InstanceId;
        DateTimeOffset nowUtc = this._timeProvider.GetUtcNow();

        lock (this._gate)
        {
            if (this._leases.TryGetValue((normalizedPlatformId, normalizedScopeKey, shardIndex), out PlatformShardLeaseEntity? lease)
                && string.Equals(lease.OwnerInstanceId, currentInstanceId, StringComparison.Ordinal))
            {
                lease.OwnerInstanceId = null;
                lease.IsHandingOff = false;
                lease.PendingOwnerInstanceId = null;
                lease.FencingToken++;
                lease.LeaseExpiresAtUtc = nowUtc;
                lease.UpdatedAtUtc = nowUtc;
            }
        }

        return ValueTask.CompletedTask;
    }

    /// <inheritdoc/>
    public ValueTask ReleaseAllOwnedShardLeasesAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        string currentInstanceId = this._nodeTopology.InstanceId;
        DateTimeOffset nowUtc = this._timeProvider.GetUtcNow();

        lock (this._gate)
        {
            foreach (PlatformShardLeaseEntity lease in this._leases.Values)
            {
                if (string.Equals(lease.OwnerInstanceId, currentInstanceId, StringComparison.Ordinal))
                {
                    lease.OwnerInstanceId = null;
                    lease.IsHandingOff = false;
                    lease.PendingOwnerInstanceId = null;
                    lease.FencingToken++;
                    lease.LeaseExpiresAtUtc = nowUtc;
                    lease.UpdatedAtUtc = nowUtc;
                }
            }
        }

        return ValueTask.CompletedTask;
    }

    /// <summary>
    /// Normalizes a platform identifier to trimmed lowercase invariant form.
    /// </summary>
    /// <param name="platformId">The raw platform identifier.</param>
    /// <returns>The normalized platform identifier.</returns>
    [SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase", Justification = "StreamActions normalizes platform identifiers to lowercase invariant.")]
    private static string NormalizePlatformId(string platformId) => platformId.Trim().ToLowerInvariant();

    /// <summary>
    /// Maps a mutable entity instance to an immutable <see cref="PlatformShardLease"/> snapshot record.
    /// </summary>
    /// <param name="entity">The shard lease entity.</param>
    /// <returns>An immutable <see cref="PlatformShardLease"/> snapshot.</returns>
    private static PlatformShardLease ToRecord(PlatformShardLeaseEntity entity) =>
        new(
            entity.PlatformId,
            entity.ScopeKey,
            entity.ExternalCoordinatorId,
            entity.ShardIndex,
            entity.OwnerInstanceId,
            entity.FencingToken,
            entity.TransportKind,
            entity.ShardStatus,
            entity.IsHandingOff,
            entity.PendingOwnerInstanceId,
            entity.LeaseAcquiredAtUtc,
            entity.LeaseExpiresAtUtc,
            entity.UpdatedAtUtc);
}
