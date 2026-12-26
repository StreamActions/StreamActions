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
using StreamActions.Core.Cluster;
using StreamActions.Core.Entities.Configuration;

namespace StreamActions.Database.Services;

/// <summary>
/// Cross-provider Entity Framework Core implementation of <see cref="IClusterLeaseStore"/> using atomic compare-and-swap updates.
/// </summary>
public sealed class DatabaseClusterLeaseStore : IClusterLeaseStore
{
    /// <summary>
    /// Database context factory used to create short-lived per-operation contexts.
    /// </summary>
    private readonly IDbContextFactory<StreamActionsDbContext> _dbContextFactory;

    /// <summary>
    /// Initializes a new instance of the <see cref="DatabaseClusterLeaseStore"/> class.
    /// </summary>
    /// <param name="dbContextFactory">The database context factory.</param>
    public DatabaseClusterLeaseStore(IDbContextFactory<StreamActionsDbContext> dbContextFactory)
    {
        ArgumentNullException.ThrowIfNull(dbContextFactory);
        this._dbContextFactory = dbContextFactory;
    }

    /// <inheritdoc/>
    public async ValueTask UpsertNodeHeartbeatAsync(ClusterNodeEntity node, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(node);
        ArgumentException.ThrowIfNullOrWhiteSpace(node.InstanceId);

        string normalizedInstanceId = node.InstanceId.Trim();
        string? hubPeerUrl = string.IsNullOrWhiteSpace(node.HubPeerUrl) ? null : node.HubPeerUrl.Trim();
        string? softwareVersion = string.IsNullOrWhiteSpace(node.SoftwareVersion) ? null : node.SoftwareVersion.Trim();

        StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            int updated = await db.ClusterNodes
                .Where(x => x.InstanceId == normalizedInstanceId)
                .ExecuteUpdateAsync(setters => setters
                    .SetProperty(static x => x.Mode, node.Mode)
                    .SetProperty(static x => x.RunsWebFrontend, node.RunsWebFrontend)
                    .SetProperty(static x => x.HostsClusterHub, node.HostsClusterHub)
                    .SetProperty(static x => x.HubPeerUrl, hubPeerUrl)
                    .SetProperty(static x => x.SoftwareVersion, softwareVersion)
                    .SetProperty(static x => x.IsDraining, node.IsDraining)
                    .SetProperty(static x => x.LoadScore, node.LoadScore)
                    .SetProperty(static x => x.StartedAtUtc, node.StartedAtUtc)
                    .SetProperty(static x => x.LastHeartbeatUtc, node.LastHeartbeatUtc),
                    cancellationToken)
                .ConfigureAwait(false);

            if (updated > 0)
            {
                return;
            }

            _ = db.ClusterNodes.Add(new ClusterNodeEntity
            {
                InstanceId = normalizedInstanceId,
                Mode = node.Mode,
                RunsWebFrontend = node.RunsWebFrontend,
                HostsClusterHub = node.HostsClusterHub,
                HubPeerUrl = hubPeerUrl,
                SoftwareVersion = softwareVersion,
                IsDraining = node.IsDraining,
                LoadScore = node.LoadScore,
                StartedAtUtc = node.StartedAtUtc,
                LastHeartbeatUtc = node.LastHeartbeatUtc,
            });

            try
            {
                _ = await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (DbUpdateException)
            {
                db.ChangeTracker.Clear();
                _ = await db.ClusterNodes
                    .Where(x => x.InstanceId == normalizedInstanceId)
                    .ExecuteUpdateAsync(setters => setters
                        .SetProperty(static x => x.Mode, node.Mode)
                        .SetProperty(static x => x.RunsWebFrontend, node.RunsWebFrontend)
                        .SetProperty(static x => x.HostsClusterHub, node.HostsClusterHub)
                        .SetProperty(static x => x.HubPeerUrl, hubPeerUrl)
                        .SetProperty(static x => x.SoftwareVersion, softwareVersion)
                        .SetProperty(static x => x.IsDraining, node.IsDraining)
                        .SetProperty(static x => x.LoadScore, node.LoadScore)
                        .SetProperty(static x => x.StartedAtUtc, node.StartedAtUtc)
                        .SetProperty(static x => x.LastHeartbeatUtc, node.LastHeartbeatUtc),
                        cancellationToken)
                    .ConfigureAwait(false);
            }
        }
    }

    /// <inheritdoc/>
    public async ValueTask MarkNodeDrainingAsync(string instanceId, DateTimeOffset nowUtc, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(instanceId);

        string normalizedInstanceId = instanceId.Trim();
        StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            _ = await db.ClusterNodes
                .Where(x => x.InstanceId == normalizedInstanceId)
                .ExecuteUpdateAsync(setters => setters
                    .SetProperty(static x => x.IsDraining, true)
                    .SetProperty(static x => x.LastHeartbeatUtc, nowUtc),
                    cancellationToken)
                .ConfigureAwait(false);
        }
    }

    /// <inheritdoc/>
    public async ValueTask RemoveNodeAsync(string instanceId, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(instanceId);

        string normalizedInstanceId = instanceId.Trim();
        StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            _ = await db.ClusterNodes
                .Where(x => x.InstanceId == normalizedInstanceId)
                .ExecuteDeleteAsync(cancellationToken)
                .ConfigureAwait(false);
        }
    }

    /// <inheritdoc/>
    public async ValueTask<IReadOnlyList<ClusterNodeEntity>> GetActiveNodesAsync(
        DateTimeOffset activeSinceUtc,
        NodeMode? modeFilter = null,
        bool? hostsClusterHubFilter = null,
        CancellationToken cancellationToken = default)
    {
        StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            IQueryable<ClusterNodeEntity> query = db.ClusterNodes.AsNoTracking();
            if (modeFilter.HasValue)
            {
                NodeMode mode = modeFilter.Value;
                query = query.Where(x => x.Mode == mode);
            }

            if (hostsClusterHubFilter.HasValue)
            {
                bool hostsClusterHub = hostsClusterHubFilter.Value;
                query = query.Where(x => x.HostsClusterHub == hostsClusterHub);
            }

            // Filter DateTimeOffset thresholds client-side because EF Core SQLite cannot translate DateTimeOffset ordering comparisons.
            List<ClusterNodeEntity> candidates = await query
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);

            List<ClusterNodeEntity> active = [];
            foreach (ClusterNodeEntity node in candidates)
            {
                if (node.LastHeartbeatUtc >= activeSinceUtc)
                {
                    active.Add(node);
                }
            }

            active.Sort(static (a, b) => StringComparer.Ordinal.Compare(a.InstanceId, b.InstanceId));
            return active;
        }
    }

    /// <inheritdoc/>
    public async ValueTask EnsurePartitionRowsAsync(
        string role,
        int bucketCount,
        DateTimeOffset nowUtc,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(role);
        ArgumentOutOfRangeException.ThrowIfLessThan(bucketCount, 1);

        string normalizedRole = NormalizeRole(role);
        StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            List<int> existingBuckets = await db.ClusterPartitionLeases
                .AsNoTracking()
                .Where(x => x.Role == normalizedRole)
                .Select(static x => x.BucketId)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);

            HashSet<int> existingSet = [.. existingBuckets];
            List<ClusterPartitionLeaseEntity> missing = [];
            for (int bucketId = 0; bucketId < bucketCount; bucketId++)
            {
                if (!existingSet.Contains(bucketId))
                {
                    missing.Add(new ClusterPartitionLeaseEntity
                    {
                        Role = normalizedRole,
                        BucketId = bucketId,
                        OwnerInstanceId = null,
                        FencingToken = 0,
                        IsHandingOff = false,
                        PendingOwnerInstanceId = null,
                        LeaseAcquiredAtUtc = nowUtc,
                        LeaseExpiresAtUtc = nowUtc,
                        UpdatedAtUtc = nowUtc,
                    });
                }
            }

            if (missing.Count == 0)
            {
                return;
            }

            db.ClusterPartitionLeases.AddRange(missing);
            try
            {
                _ = await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (DbUpdateException)
            {
                // Concurrent startup across multiple nodes may seed the same partition rows simultaneously.
                db.ChangeTracker.Clear();
                List<int> currentBuckets = await db.ClusterPartitionLeases
                    .AsNoTracking()
                    .Where(x => x.Role == normalizedRole && x.BucketId >= 0 && x.BucketId < bucketCount)
                    .Select(static x => x.BucketId)
                    .ToListAsync(cancellationToken)
                    .ConfigureAwait(false);

                HashSet<int> currentSet = [.. currentBuckets];
                for (int bucketId = 0; bucketId < bucketCount; bucketId++)
                {
                    if (!currentSet.Contains(bucketId))
                    {
                        _ = db.ClusterPartitionLeases.Add(new ClusterPartitionLeaseEntity
                        {
                            Role = normalizedRole,
                            BucketId = bucketId,
                            OwnerInstanceId = null,
                            FencingToken = 0,
                            IsHandingOff = false,
                            PendingOwnerInstanceId = null,
                            LeaseAcquiredAtUtc = nowUtc,
                            LeaseExpiresAtUtc = nowUtc,
                            UpdatedAtUtc = nowUtc,
                        });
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
    public async ValueTask<IReadOnlyList<ClusterPartitionLeaseEntity>> GetPartitionLeasesAsync(
        string role,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(role);

        string normalizedRole = NormalizeRole(role);
        StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            return await db.ClusterPartitionLeases
                .AsNoTracking()
                .Where(x => x.Role == normalizedRole)
                .OrderBy(static x => x.BucketId)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);
        }
    }

    /// <inheritdoc/>
    public async ValueTask<long?> TryAcquireLeaseAsync(
        string role,
        int bucketId,
        string instanceId,
        long expectedFencingToken,
        DateTimeOffset nowUtc,
        DateTimeOffset expiresAtUtc,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(role);
        ArgumentException.ThrowIfNullOrWhiteSpace(instanceId);

        string normalizedRole = NormalizeRole(role);
        string normalizedInstanceId = instanceId.Trim();

        StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            ClusterPartitionLeaseEntity? current = await db.ClusterPartitionLeases
                .AsNoTracking()
                .FirstOrDefaultAsync(x => x.Role == normalizedRole && x.BucketId == bucketId, cancellationToken)
                .ConfigureAwait(false);

            if (current is null || current.FencingToken != expectedFencingToken)
            {
                return null;
            }

            // Evaluate DateTimeOffset expiry in C# so SQLite and server providers share identical behavior.
            bool isAcquirable = current.OwnerInstanceId is null
                || string.Equals(current.OwnerInstanceId, normalizedInstanceId, StringComparison.Ordinal)
                || current.IsHandingOff
                || current.LeaseExpiresAtUtc <= nowUtc;

            if (!isAcquirable)
            {
                return null;
            }

            long nextFencingToken = expectedFencingToken + 1;
            int updated = await db.ClusterPartitionLeases
                .Where(x => x.Role == normalizedRole && x.BucketId == bucketId && x.FencingToken == expectedFencingToken)
                .ExecuteUpdateAsync(setters => setters
                    .SetProperty(static x => x.OwnerInstanceId, normalizedInstanceId)
                    .SetProperty(static x => x.FencingToken, nextFencingToken)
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
    public async ValueTask<bool> TryRenewLeaseAsync(
        string role,
        int bucketId,
        string instanceId,
        DateTimeOffset nowUtc,
        DateTimeOffset expiresAtUtc,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(role);
        ArgumentException.ThrowIfNullOrWhiteSpace(instanceId);

        string normalizedRole = NormalizeRole(role);
        string normalizedInstanceId = instanceId.Trim();

        StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            int updated = await db.ClusterPartitionLeases
                .Where(x => x.Role == normalizedRole
                    && x.BucketId == bucketId
                    && x.OwnerInstanceId == normalizedInstanceId
                    && !x.IsHandingOff)
                .ExecuteUpdateAsync(setters => setters
                    .SetProperty(static x => x.LeaseExpiresAtUtc, expiresAtUtc)
                    .SetProperty(static x => x.UpdatedAtUtc, nowUtc),
                    cancellationToken)
                .ConfigureAwait(false);

            return updated == 1;
        }
    }

    /// <inheritdoc/>
    public async ValueTask<bool> MarkLeaseHandingOffAsync(
        string role,
        int bucketId,
        string instanceId,
        DateTimeOffset nowUtc,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(role);
        ArgumentException.ThrowIfNullOrWhiteSpace(instanceId);

        string normalizedRole = NormalizeRole(role);
        string normalizedInstanceId = instanceId.Trim();

        StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            int updated = await db.ClusterPartitionLeases
                .Where(x => x.Role == normalizedRole
                    && x.BucketId == bucketId
                    && x.OwnerInstanceId == normalizedInstanceId)
                .ExecuteUpdateAsync(setters => setters
                    .SetProperty(static x => x.IsHandingOff, true)
                    .SetProperty(static x => x.UpdatedAtUtc, nowUtc),
                    cancellationToken)
                .ConfigureAwait(false);

            return updated == 1;
        }
    }

    /// <inheritdoc/>
    public async ValueTask ReleaseLeaseAsync(
        string role,
        int bucketId,
        string instanceId,
        DateTimeOffset nowUtc,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(role);
        ArgumentException.ThrowIfNullOrWhiteSpace(instanceId);

        string normalizedRole = NormalizeRole(role);
        string normalizedInstanceId = instanceId.Trim();

        StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            _ = await db.ClusterPartitionLeases
                .Where(x => x.Role == normalizedRole
                    && x.BucketId == bucketId
                    && x.OwnerInstanceId == normalizedInstanceId)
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
    public async ValueTask ReleaseAllLeasesForInstanceAsync(
        string instanceId,
        DateTimeOffset nowUtc,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(instanceId);

        string normalizedInstanceId = instanceId.Trim();
        StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            _ = await db.ClusterPartitionLeases
                .Where(x => x.OwnerInstanceId == normalizedInstanceId)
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
    /// Normalizes a cluster role string cleanly across standard <c>source</c>/<c>sink</c> and custom roles.
    /// </summary>
    /// <param name="role">The role string to normalize.</param>
    /// <returns>The normalized role string.</returns>
    private static string NormalizeRole(string role)
    {
        string trimmed = role.Trim();
        return string.Equals(trimmed, "source", StringComparison.OrdinalIgnoreCase)
            ? "source"
            : string.Equals(trimmed, "sink", StringComparison.OrdinalIgnoreCase)
            ? "sink"
            : trimmed.ToUpperInvariant();
    }
}
