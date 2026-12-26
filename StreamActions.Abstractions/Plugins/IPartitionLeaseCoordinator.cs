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

namespace StreamActions.Abstractions.Plugins;

/// <summary>
/// Provides details when the local node acquires or releases virtual partition leases for a cluster role.
/// </summary>
public sealed class PartitionOwnershipChangedEventArgs : EventArgs
{
    /// <summary>
    /// Initializes a new instance of the <see cref="PartitionOwnershipChangedEventArgs"/> class.
    /// </summary>
    /// <param name="role">The cluster role whose bucket ownership changed (for example, <c>source</c> or <c>sink</c>).</param>
    /// <param name="ownedBuckets">The complete sorted set of bucket identifiers currently owned by this node.</param>
    /// <param name="acquiredBuckets">The bucket identifiers newly acquired during the transition.</param>
    /// <param name="releasedBuckets">The bucket identifiers released or lost during the transition.</param>
    public PartitionOwnershipChangedEventArgs(
        string role,
        IReadOnlyCollection<int> ownedBuckets,
        IReadOnlyCollection<int> acquiredBuckets,
        IReadOnlyCollection<int> releasedBuckets)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(role);
        ArgumentNullException.ThrowIfNull(ownedBuckets);
        ArgumentNullException.ThrowIfNull(acquiredBuckets);
        ArgumentNullException.ThrowIfNull(releasedBuckets);

        this.Role = role;
        this.OwnedBuckets = ownedBuckets;
        this.AcquiredBuckets = acquiredBuckets;
        this.ReleasedBuckets = releasedBuckets;
    }

    /// <summary>
    /// Gets the cluster role whose bucket ownership changed.
    /// </summary>
    public string Role { get; }

    /// <summary>
    /// Gets the complete collection of virtual bucket identifiers currently owned by this node.
    /// </summary>
    public IReadOnlyCollection<int> OwnedBuckets { get; }

    /// <summary>
    /// Gets the virtual bucket identifiers newly acquired during this ownership change.
    /// </summary>
    public IReadOnlyCollection<int> AcquiredBuckets { get; }

    /// <summary>
    /// Gets the virtual bucket identifiers released or lost during this ownership change.
    /// </summary>
    public IReadOnlyCollection<int> ReleasedBuckets { get; }
}

/// <summary>
/// Coordinates virtual partition bucket leases and ownership transitions for a clustered host node.
/// </summary>
public interface IPartitionLeaseCoordinator
{
    /// <summary>
    /// Gets the active shard assignment mode for this node.
    /// </summary>
    ShardAssignmentMode AssignmentMode { get; }

    /// <summary>
    /// Gets the configured total number of virtual partition buckets.
    /// </summary>
    int VirtualBucketCount { get; }

    /// <summary>
    /// Occurs when the set of virtual partition buckets owned by this node changes.
    /// </summary>
    event EventHandler<PartitionOwnershipChangedEventArgs>? OwnershipChanged;

    /// <summary>
    /// Returns the collection of virtual bucket identifiers currently owned by this node for <paramref name="role"/>.
    /// </summary>
    /// <param name="role">The cluster role name (for example, <c>source</c> or <c>sink</c>).</param>
    /// <returns>A read-only collection of owned virtual bucket identifiers.</returns>
    IReadOnlyCollection<int> GetOwnedBuckets(string role);

    /// <summary>
    /// Determines whether this node currently holds an active lease for <paramref name="bucketId"/> under <paramref name="role"/>.
    /// </summary>
    /// <param name="role">The cluster role name (for example, <c>source</c> or <c>sink</c>).</param>
    /// <param name="bucketId">The zero-based virtual bucket identifier.</param>
    /// <returns><see langword="true"/> if this node currently owns the bucket; otherwise, <see langword="false"/>.</returns>
    bool IsBucketOwned(string role, int bucketId);

    /// <summary>
    /// Returns the current fencing token held by this node for <paramref name="bucketId"/> under <paramref name="role"/>, if owned.
    /// </summary>
    /// <param name="role">The cluster role name (for example, <c>source</c> or <c>sink</c>).</param>
    /// <param name="bucketId">The zero-based virtual bucket identifier.</param>
    /// <returns>The fencing token if owned by this node; otherwise, <see langword="null"/>.</returns>
    long? GetFencingToken(string role, int bucketId);

    /// <summary>
    /// Triggers an immediate lease renewal and partition rebalance pass.
    /// </summary>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous rebalance operation.</returns>
    ValueTask TriggerRebalanceAsync(CancellationToken cancellationToken = default);
}

