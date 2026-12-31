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

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using StreamActions.Core.Cluster;
using StreamActions.Core.Configuration;
using StreamActions.Core.Entities.Configuration;
using System.Diagnostics.CodeAnalysis;

namespace StreamActions.Database.Services;

/// <summary>
/// Cross-provider Entity Framework Core implementation of <see cref="IPlatformShardLeaseStore"/> using atomic compare-and-swap updates.
/// </summary>
public sealed class DatabasePlatformShardLeaseStore : IPlatformShardLeaseStore
{
    /// <summary>
    /// Database context factory used to create short-lived per-operation contexts.
    /// </summary>
    private readonly IDbContextFactory<StreamActionsDbContext> _dbContextFactory;

    /// <summary>
    /// Cluster lease store providing active source node heartbeat records.
    /// </summary>
    private readonly IClusterLeaseStore _clusterLeaseStore;

    /// <summary>
    /// Active topology metadata of the local host node.
    /// </summary>
    private readonly INodeTopology _nodeTopology;

    /// <summary>
    /// Time provider supplying lease timestamps and expiration checks.
    /// </summary>
    private readonly TimeProvider _timeProvider;

    /// <summary>
    /// Configured lease duration applied to acquired and renewed shard leases.
    /// </summary>
    private readonly TimeSpan _leaseDuration;

    /// <summary>
    /// Initializes a new instance of the <see cref="DatabasePlatformShardLeaseStore"/> class.
    /// </summary>
    /// <param name="dbContextFactory">The database context factory.</param>
    /// <param name="clusterLeaseStore">The cluster lease store providing active node heartbeats.</param>
    /// <param name="nodeTopology">The active topology of the local node.</param>
    /// <param name="bootstrapOptions">The host bootstrap options containing lease duration settings.</param>
    /// <param name="timeProvider">Optional time provider; defaults to <see cref="TimeProvider.System"/>.</param>
    public DatabasePlatformShardLeaseStore(
        IDbContextFactory<StreamActionsDbContext> dbContextFactory,
        IClusterLeaseStore clusterLeaseStore,
        INodeTopology nodeTopology,
        IOptions<BootstrapOptions> bootstrapOptions,
        TimeProvider? timeProvider = null)
    {
        ArgumentNullException.ThrowIfNull(dbContextFactory);
        ArgumentNullException.ThrowIfNull(clusterLeaseStore);
        ArgumentNullException.ThrowIfNull(nodeTopology);
        ArgumentNullException.ThrowIfNull(bootstrapOptions);

        this._dbContextFactory = dbContextFactory;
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
    public async ValueTask<IReadOnlyList<PlatformShardLease>> GetShardLeasesAsync(
        string platformId,
        string scopeKey,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(platformId);
        ArgumentException.ThrowIfNullOrWhiteSpace(scopeKey);

        string normalizedPlatformId = NormalizePlatformId(platformId);
        string normalizedScopeKey = scopeKey.Trim();

        StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            List<PlatformShardLeaseEntity> entities = await db.PlatformShardLeases
                .AsNoTracking()
                .Where(x => x.PlatformId == normalizedPlatformId && x.ScopeKey == normalizedScopeKey)
                .OrderBy(static x => x.ShardIndex)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);

            List<PlatformShardLease> results = new(entities.Count);
            foreach (PlatformShardLeaseEntity entity in entities)
            {
                results.Add(ToRecord(entity));
            }

            return results;
        }
    }

    /// <inheritdoc/>
    public async ValueTask EnsureShardSlotsAsync(
        string platformId,
        string scopeKey,
        string? externalCoordinatorId,
        int desiredShardCount,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(platformId);
        ArgumentException.ThrowIfNullOrWhiteSpace(scopeKey);
        ArgumentOutOfRangeException.ThrowIfLessThan(desiredShardCount, 0);

        string normalizedPlatformId = NormalizePlatformId(platformId);
        string normalizedScopeKey = scopeKey.Trim();
        string? coordinatorValue = string.IsNullOrWhiteSpace(externalCoordinatorId) ? null : externalCoordinatorId.Trim();
        DateTimeOffset nowUtc = this._timeProvider.GetUtcNow();

        StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            if (externalCoordinatorId is not null)
            {
                _ = await db.PlatformShardLeases
                    .Where(x => x.PlatformId == normalizedPlatformId && x.ScopeKey == normalizedScopeKey)
                    .ExecuteUpdateAsync(setters => setters
                        .SetProperty(static x => x.ExternalCoordinatorId, coordinatorValue)
                        .SetProperty(static x => x.UpdatedAtUtc, nowUtc),
                        cancellationToken)
                    .ConfigureAwait(false);
            }

            if (desiredShardCount == 0)
            {
                return;
            }

            List<int> existingIndices = await db.PlatformShardLeases
                .AsNoTracking()
                .Where(x => x.PlatformId == normalizedPlatformId && x.ScopeKey == normalizedScopeKey)
                .Select(static x => x.ShardIndex)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);

            HashSet<int> existingSet = [.. existingIndices];
            List<PlatformShardLeaseEntity> missing = [];
            for (int shardIndex = 0; shardIndex < desiredShardCount; shardIndex++)
            {
                if (!existingSet.Contains(shardIndex))
                {
                    missing.Add(CreateSlotEntity(normalizedPlatformId, normalizedScopeKey, coordinatorValue, shardIndex, nowUtc));
                }
            }

            if (missing.Count == 0)
            {
                return;
            }

            db.PlatformShardLeases.AddRange(missing);
            try
            {
                _ = await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (DbUpdateException)
            {
                // Concurrent startup across multiple source nodes may seed the same shard slots simultaneously.
                db.ChangeTracker.Clear();
                List<int> currentIndices = await db.PlatformShardLeases
                    .AsNoTracking()
                    .Where(x => x.PlatformId == normalizedPlatformId
                        && x.ScopeKey == normalizedScopeKey
                        && x.ShardIndex >= 0
                        && x.ShardIndex < desiredShardCount)
                    .Select(static x => x.ShardIndex)
                    .ToListAsync(cancellationToken)
                    .ConfigureAwait(false);

                HashSet<int> currentSet = [.. currentIndices];
                for (int shardIndex = 0; shardIndex < desiredShardCount; shardIndex++)
                {
                    if (!currentSet.Contains(shardIndex))
                    {
                        _ = db.PlatformShardLeases.Add(CreateSlotEntity(normalizedPlatformId, normalizedScopeKey, coordinatorValue, shardIndex, nowUtc));
                    }
                }

                if (db.ChangeTracker.HasChanges())
                {
                    _ = await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
                }
            }
        }
    }

    /// <inheritdoc/>
    public async ValueTask<int> PruneReleasedShardSlotsAboveAsync(
        string platformId,
        string scopeKey,
        int targetShardCount,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(platformId);
        ArgumentException.ThrowIfNullOrWhiteSpace(scopeKey);
        ArgumentOutOfRangeException.ThrowIfLessThan(targetShardCount, 0);

        string normalizedPlatformId = NormalizePlatformId(platformId);
        string normalizedScopeKey = scopeKey.Trim();

        StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            return await db.PlatformShardLeases
                .Where(x => x.PlatformId == normalizedPlatformId
                    && x.ScopeKey == normalizedScopeKey
                    && x.ShardIndex >= targetShardCount
                    && x.OwnerInstanceId == null)
                .ExecuteDeleteAsync(cancellationToken)
                .ConfigureAwait(false);
        }
    }

    /// <inheritdoc/>
    public async ValueTask<long?> TryAcquireShardLeaseAsync(
        string platformId,
        string scopeKey,
        int shardIndex,
        long expectedFencingToken,
        PlatformShardTransportKind transportKind,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(platformId);
        ArgumentException.ThrowIfNullOrWhiteSpace(scopeKey);

        string normalizedPlatformId = NormalizePlatformId(platformId);
        string normalizedScopeKey = scopeKey.Trim();
        string currentInstanceId = this._nodeTopology.InstanceId;
        DateTimeOffset nowUtc = this._timeProvider.GetUtcNow();
        DateTimeOffset expiresAtUtc = nowUtc + this._leaseDuration;

        StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            PlatformShardLeaseEntity? current = await db.PlatformShardLeases
                .AsNoTracking()
                .FirstOrDefaultAsync(
                    x => x.PlatformId == normalizedPlatformId
                        && x.ScopeKey == normalizedScopeKey
                        && x.ShardIndex == shardIndex,
                    cancellationToken)
                .ConfigureAwait(false);

            if (current is null || current.FencingToken != expectedFencingToken)
            {
                return null;
            }

            // Evaluate DateTimeOffset expiry in C# because EF Core SQLite cannot translate DateTimeOffset ordering comparisons.
            bool isAcquirable = current.OwnerInstanceId is null
                || string.Equals(current.OwnerInstanceId, currentInstanceId, StringComparison.Ordinal)
                || current.LeaseExpiresAtUtc <= nowUtc
                || current.IsHandingOff;

            if (!isAcquirable)
            {
                return null;
            }

            long nextFencingToken = expectedFencingToken + 1;
            int updated = await db.PlatformShardLeases
                .Where(x => x.PlatformId == normalizedPlatformId
                    && x.ScopeKey == normalizedScopeKey
                    && x.ShardIndex == shardIndex
                    && x.FencingToken == expectedFencingToken)
                .ExecuteUpdateAsync(setters => setters
                    .SetProperty(static x => x.OwnerInstanceId, currentInstanceId)
                    .SetProperty(static x => x.FencingToken, nextFencingToken)
                    .SetProperty(static x => x.TransportKind, transportKind)
                    .SetProperty(static x => x.IsHandingOff, false)
                    .SetProperty(static x => x.PendingOwnerInstanceId, (string?)null)
                    .SetProperty(static x => x.LeaseAcquiredAtUtc, nowUtc)
                    .SetProperty(static x => x.LeaseExpiresAtUtc, expiresAtUtc)
                    .SetProperty(static x => x.UpdatedAtUtc, nowUtc),
                    cancellationToken)
                .ConfigureAwait(false);

            return updated == 1 ? nextFencingToken : null;
        }
    }

    /// <inheritdoc/>
    public async ValueTask<bool> TryRenewShardLeaseAsync(
        string platformId,
        string scopeKey,
        int shardIndex,
        long fencingToken,
        string? shardStatus = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(platformId);
        ArgumentException.ThrowIfNullOrWhiteSpace(scopeKey);

        string normalizedPlatformId = NormalizePlatformId(platformId);
        string normalizedScopeKey = scopeKey.Trim();
        string currentInstanceId = this._nodeTopology.InstanceId;
        DateTimeOffset nowUtc = this._timeProvider.GetUtcNow();
        DateTimeOffset expiresAtUtc = nowUtc + this._leaseDuration;

        StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            int updated;
            if (shardStatus is not null)
            {
                string? normalizedStatus = string.IsNullOrWhiteSpace(shardStatus) ? null : shardStatus.Trim();
                updated = await db.PlatformShardLeases
                    .Where(x => x.PlatformId == normalizedPlatformId
                        && x.ScopeKey == normalizedScopeKey
                        && x.ShardIndex == shardIndex
                        && x.OwnerInstanceId == currentInstanceId
                        && x.FencingToken == fencingToken
                        && !x.IsHandingOff)
                    .ExecuteUpdateAsync(setters => setters
                        .SetProperty(static x => x.LeaseExpiresAtUtc, expiresAtUtc)
                        .SetProperty(static x => x.UpdatedAtUtc, nowUtc)
                        .SetProperty(static x => x.ShardStatus, normalizedStatus),
                        cancellationToken)
                    .ConfigureAwait(false);
            }
            else
            {
                updated = await db.PlatformShardLeases
                    .Where(x => x.PlatformId == normalizedPlatformId
                        && x.ScopeKey == normalizedScopeKey
                        && x.ShardIndex == shardIndex
                        && x.OwnerInstanceId == currentInstanceId
                        && x.FencingToken == fencingToken
                        && !x.IsHandingOff)
                    .ExecuteUpdateAsync(setters => setters
                        .SetProperty(static x => x.LeaseExpiresAtUtc, expiresAtUtc)
                        .SetProperty(static x => x.UpdatedAtUtc, nowUtc),
                        cancellationToken)
                    .ConfigureAwait(false);
            }

            return updated == 1;
        }
    }

    /// <inheritdoc/>
    public async ValueTask<bool> MarkShardHandingOffAsync(
        string platformId,
        string scopeKey,
        int shardIndex,
        string? pendingOwnerInstanceId = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(platformId);
        ArgumentException.ThrowIfNullOrWhiteSpace(scopeKey);

        string normalizedPlatformId = NormalizePlatformId(platformId);
        string normalizedScopeKey = scopeKey.Trim();
        string currentInstanceId = this._nodeTopology.InstanceId;
        string? normalizedPendingOwner = string.IsNullOrWhiteSpace(pendingOwnerInstanceId) ? null : pendingOwnerInstanceId.Trim();
        DateTimeOffset nowUtc = this._timeProvider.GetUtcNow();

        StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            int updated = await db.PlatformShardLeases
                .Where(x => x.PlatformId == normalizedPlatformId
                    && x.ScopeKey == normalizedScopeKey
                    && x.ShardIndex == shardIndex
                    && x.OwnerInstanceId == currentInstanceId)
                .ExecuteUpdateAsync(setters => setters
                    .SetProperty(static x => x.IsHandingOff, true)
                    .SetProperty(static x => x.PendingOwnerInstanceId, normalizedPendingOwner)
                    .SetProperty(static x => x.UpdatedAtUtc, nowUtc),
                    cancellationToken)
                .ConfigureAwait(false);

            return updated == 1;
        }
    }

    /// <inheritdoc/>
    public async ValueTask ReleaseShardLeaseAsync(
        string platformId,
        string scopeKey,
        int shardIndex,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(platformId);
        ArgumentException.ThrowIfNullOrWhiteSpace(scopeKey);

        string normalizedPlatformId = NormalizePlatformId(platformId);
        string normalizedScopeKey = scopeKey.Trim();
        string currentInstanceId = this._nodeTopology.InstanceId;
        DateTimeOffset nowUtc = this._timeProvider.GetUtcNow();

        StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            _ = await db.PlatformShardLeases
                .Where(x => x.PlatformId == normalizedPlatformId
                    && x.ScopeKey == normalizedScopeKey
                    && x.ShardIndex == shardIndex
                    && x.OwnerInstanceId == currentInstanceId)
                .ExecuteUpdateAsync(setters => setters
                    .SetProperty(static x => x.OwnerInstanceId, (string?)null)
                    .SetProperty(static x => x.IsHandingOff, false)
                    .SetProperty(static x => x.PendingOwnerInstanceId, (string?)null)
                    .SetProperty(static x => x.FencingToken, static x => x.FencingToken + 1)
                    .SetProperty(static x => x.LeaseExpiresAtUtc, nowUtc)
                    .SetProperty(static x => x.UpdatedAtUtc, nowUtc),
                    cancellationToken)
                .ConfigureAwait(false);
        }
    }

    /// <inheritdoc/>
    public async ValueTask ReleaseAllOwnedShardLeasesAsync(CancellationToken cancellationToken = default)
    {
        string currentInstanceId = this._nodeTopology.InstanceId;
        DateTimeOffset nowUtc = this._timeProvider.GetUtcNow();

        StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            _ = await db.PlatformShardLeases
                .Where(x => x.OwnerInstanceId == currentInstanceId)
                .ExecuteUpdateAsync(setters => setters
                    .SetProperty(static x => x.OwnerInstanceId, (string?)null)
                    .SetProperty(static x => x.IsHandingOff, false)
                    .SetProperty(static x => x.PendingOwnerInstanceId, (string?)null)
                    .SetProperty(static x => x.FencingToken, static x => x.FencingToken + 1)
                    .SetProperty(static x => x.LeaseExpiresAtUtc, nowUtc)
                    .SetProperty(static x => x.UpdatedAtUtc, nowUtc),
                    cancellationToken)
                .ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Creates an initial unowned <see cref="PlatformShardLeaseEntity"/> row for slot seeding.
    /// </summary>
    /// <param name="normalizedPlatformId">The normalized platform identifier.</param>
    /// <param name="normalizedScopeKey">The trimmed coordination scope key.</param>
    /// <param name="externalCoordinatorId">The optional external coordinator identifier.</param>
    /// <param name="shardIndex">The zero-based shard index.</param>
    /// <param name="nowUtc">The current UTC timestamp.</param>
    /// <returns>A newly initialized <see cref="PlatformShardLeaseEntity"/>.</returns>
    private static PlatformShardLeaseEntity CreateSlotEntity(
        string normalizedPlatformId,
        string normalizedScopeKey,
        string? externalCoordinatorId,
        int shardIndex,
        DateTimeOffset nowUtc) =>
        new()
        {
            PlatformId = normalizedPlatformId,
            ScopeKey = normalizedScopeKey,
            ExternalCoordinatorId = externalCoordinatorId,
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

    /// <summary>
    /// Normalizes a platform identifier to trimmed lowercase invariant form.
    /// </summary>
    /// <param name="platformId">The raw platform identifier.</param>
    /// <returns>The normalized platform identifier.</returns>
    [SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase", Justification = "StreamActions normalizes platform identifiers to lowercase invariant.")]
    private static string NormalizePlatformId(string platformId) => platformId.Trim().ToLowerInvariant();

    /// <summary>
    /// Maps a persisted entity row to an immutable <see cref="PlatformShardLease"/> snapshot record.
    /// </summary>
    /// <param name="entity">The persisted shard lease entity.</param>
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
