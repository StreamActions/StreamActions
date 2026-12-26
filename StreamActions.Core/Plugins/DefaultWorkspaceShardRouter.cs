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

using System.Buffers.Binary;
using System.Security.Cryptography;

namespace StreamActions.Core.Plugins;

/// <summary>
/// Default <see cref="IWorkspaceShardRouter"/> using deterministic SHA-256 modulo partitioning across configured cluster shards.
/// </summary>
public sealed class DefaultWorkspaceShardRouter : IWorkspaceShardRouter
{
    /// <summary>
    /// Active node topology used to resolve shard counts and current node ownership.
    /// </summary>
    private readonly INodeTopology _nodeTopology;

    /// <summary>
    /// Optional dynamic partition lease coordinator used when <see cref="ShardAssignmentMode.DynamicLease"/> is enabled.
    /// </summary>
    private readonly IPartitionLeaseCoordinator? _leaseCoordinator;

    /// <summary>
    /// Initializes a new instance of the <see cref="DefaultWorkspaceShardRouter"/> class.
    /// </summary>
    /// <param name="nodeTopology">The active node topology.</param>
    /// <param name="leaseCoordinator">Optional dynamic partition lease coordinator.</param>
    public DefaultWorkspaceShardRouter(
        INodeTopology nodeTopology,
        IPartitionLeaseCoordinator? leaseCoordinator = null)
    {
        ArgumentNullException.ThrowIfNull(nodeTopology);
        this._nodeTopology = nodeTopology;
        this._leaseCoordinator = leaseCoordinator;
    }

    /// <inheritdoc/>
    public bool IsWorkspaceOwnedByCurrentNode(Guid workspaceId)
    {
        if (this.IsDynamicLeaseActive())
        {
            string role = this._nodeTopology.Mode == NodeMode.Source ? "source" : "sink";
            int bucketId = this.GetShardForWorkspace(workspaceId);
            return this._leaseCoordinator!.IsBucketOwned(role, bucketId);
        }

        return this.GetShardForWorkspace(workspaceId) == this._nodeTopology.ShardId;
    }

    /// <inheritdoc/>
    public int GetShardForWorkspace(Guid workspaceId) =>
        this.IsDynamicLeaseActive()
            ? ComputeShardForWorkspace(workspaceId, this._leaseCoordinator!.VirtualBucketCount)
            : ComputeShardForWorkspace(workspaceId, this._nodeTopology.TotalShards);

    /// <summary>
    /// Determines whether dynamic virtual bucket leasing applies to the current node.
    /// </summary>
    /// <returns><see langword="true"/> when <see cref="ShardAssignmentMode.DynamicLease"/> is active for a source or sink node; otherwise, <see langword="false"/>.</returns>
    private bool IsDynamicLeaseActive() =>
        this._leaseCoordinator is { AssignmentMode: ShardAssignmentMode.DynamicLease }
        && this._nodeTopology.Mode is NodeMode.Source or NodeMode.Sink;

    /// <summary>
    /// Deterministically computes the zero-based shard index for <paramref name="workspaceId"/> across <paramref name="totalShards"/>.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="totalShards">The total number of shards in the target shard pool.</param>
    /// <returns>The deterministic zero-based shard index.</returns>
    public static int ComputeShardForWorkspace(Guid workspaceId, int totalShards)
    {
        int effectiveTotalShards = Math.Max(1, totalShards);
        if (effectiveTotalShards == 1)
        {
            return 0;
        }

        Span<byte> guidBytes = stackalloc byte[16];
        _ = workspaceId.TryWriteBytes(guidBytes);
        Span<byte> hash = stackalloc byte[32];
        _ = SHA256.HashData(guidBytes, hash);
        uint partitionKey = BinaryPrimitives.ReadUInt32LittleEndian(hash);
        return (int)(partitionKey % (uint)effectiveTotalShards);
    }
}

