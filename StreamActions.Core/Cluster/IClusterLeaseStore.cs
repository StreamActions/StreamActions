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

using StreamActions.Core.Entities.Configuration;

namespace StreamActions.Core.Cluster;

/// <summary>
/// Persists cluster node membership heartbeats and atomic compare-and-swap virtual partition leases.
/// </summary>
public interface IClusterLeaseStore
{
    /// <summary>
    /// Inserts or updates a cluster node's membership metadata and heartbeat timestamp.
    /// </summary>
    /// <param name="node">The node snapshot to upsert.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous operation.</returns>
    ValueTask UpsertNodeHeartbeatAsync(ClusterNodeEntity node, CancellationToken cancellationToken = default);

    /// <summary>
    /// Marks the specified node as gracefully draining in the membership table.
    /// </summary>
    /// <param name="instanceId">The node instance identifier.</param>
    /// <param name="nowUtc">The current UTC timestamp.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous operation.</returns>
    ValueTask MarkNodeDrainingAsync(string instanceId, DateTimeOffset nowUtc, CancellationToken cancellationToken = default);

    /// <summary>
    /// Removes the specified node entry from the membership table.
    /// </summary>
    /// <param name="instanceId">The node instance identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous operation.</returns>
    ValueTask RemoveNodeAsync(string instanceId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Queries cluster nodes whose last heartbeat is at or after <paramref name="activeSinceUtc"/>.
    /// </summary>
    /// <param name="activeSinceUtc">The inclusive minimum heartbeat UTC timestamp.</param>
    /// <param name="modeFilter">Optional filter matching <see cref="ClusterNodeEntity.Mode"/>.</param>
    /// <param name="hostsClusterHubFilter">Optional filter matching <see cref="ClusterNodeEntity.HostsClusterHub"/>.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A read-only list of matching active node entries.</returns>
    ValueTask<IReadOnlyList<ClusterNodeEntity>> GetActiveNodesAsync(
        DateTimeOffset activeSinceUtc,
        NodeMode? modeFilter = null,
        bool? hostsClusterHubFilter = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Idempotently ensures virtual partition lease rows <c>0 .. <paramref name="bucketCount"/> - 1</c> exist for <paramref name="role"/>.
    /// </summary>
    /// <param name="role">The cluster role name (for example, <c>source</c> or <c>sink</c>).</param>
    /// <param name="bucketCount">The total number of virtual buckets to ensure.</param>
    /// <param name="nowUtc">The current UTC timestamp used for newly seeded rows.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous operation.</returns>
    ValueTask EnsurePartitionRowsAsync(
        string role,
        int bucketCount,
        DateTimeOffset nowUtc,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Returns all partition lease rows configured for <paramref name="role"/> ordered by bucket identifier.
    /// </summary>
    /// <param name="role">The cluster role name (for example, <c>source</c> or <c>sink</c>).</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A read-only list of partition lease rows.</returns>
    ValueTask<IReadOnlyList<ClusterPartitionLeaseEntity>> GetPartitionLeasesAsync(
        string role,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Atomically attempts to acquire the lease for (<paramref name="role"/>, <paramref name="bucketId"/>) using compare-and-swap on <paramref name="expectedFencingToken"/>.
    /// </summary>
    /// <param name="role">The cluster role name.</param>
    /// <param name="bucketId">The virtual bucket identifier.</param>
    /// <param name="instanceId">The acquiring node instance identifier.</param>
    /// <param name="expectedFencingToken">The expected current fencing token for CAS validation.</param>
    /// <param name="nowUtc">The current UTC timestamp.</param>
    /// <param name="expiresAtUtc">The lease expiration UTC timestamp.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The new monotonically incremented fencing token if acquired; otherwise, <see langword="null"/>.</returns>
    ValueTask<long?> TryAcquireLeaseAsync(
        string role,
        int bucketId,
        string instanceId,
        long expectedFencingToken,
        DateTimeOffset nowUtc,
        DateTimeOffset expiresAtUtc,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Renews an active lease owned by <paramref name="instanceId"/> when not handing off.
    /// </summary>
    /// <param name="role">The cluster role name.</param>
    /// <param name="bucketId">The virtual bucket identifier.</param>
    /// <param name="instanceId">The owning node instance identifier.</param>
    /// <param name="nowUtc">The current UTC timestamp.</param>
    /// <param name="expiresAtUtc">The extended lease expiration UTC timestamp.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns><see langword="true"/> if the lease was renewed; otherwise, <see langword="false"/>.</returns>
    ValueTask<bool> TryRenewLeaseAsync(
        string role,
        int bucketId,
        string instanceId,
        DateTimeOffset nowUtc,
        DateTimeOffset expiresAtUtc,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Marks a lease currently owned by <paramref name="instanceId"/> as gracefully handing off so a peer may claim it.
    /// </summary>
    /// <param name="role">The cluster role name.</param>
    /// <param name="bucketId">The virtual bucket identifier.</param>
    /// <param name="instanceId">The owning node instance identifier.</param>
    /// <param name="nowUtc">The current UTC timestamp.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns><see langword="true"/> if the lease was marked handing off; otherwise, <see langword="false"/>.</returns>
    ValueTask<bool> MarkLeaseHandingOffAsync(
        string role,
        int bucketId,
        string instanceId,
        DateTimeOffset nowUtc,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Releases a single lease owned by <paramref name="instanceId"/>, clearing ownership and incrementing its fencing token.
    /// </summary>
    /// <param name="role">The cluster role name.</param>
    /// <param name="bucketId">The virtual bucket identifier.</param>
    /// <param name="instanceId">The owning node instance identifier.</param>
    /// <param name="nowUtc">The current UTC timestamp.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous operation.</returns>
    ValueTask ReleaseLeaseAsync(
        string role,
        int bucketId,
        string instanceId,
        DateTimeOffset nowUtc,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Cleanly releases all leases owned by <paramref name="instanceId"/> across all roles, incrementing each row's fencing token.
    /// </summary>
    /// <param name="instanceId">The owning node instance identifier.</param>
    /// <param name="nowUtc">The current UTC timestamp.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous operation.</returns>
    ValueTask ReleaseAllLeasesForInstanceAsync(
        string instanceId,
        DateTimeOffset nowUtc,
        CancellationToken cancellationToken = default);
}

