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
    /// Initializes a new instance of the <see cref="DefaultWorkspaceShardRouter"/> class.
    /// </summary>
    /// <param name="nodeTopology">The active node topology.</param>
    public DefaultWorkspaceShardRouter(INodeTopology nodeTopology)
    {
        ArgumentNullException.ThrowIfNull(nodeTopology);
        this._nodeTopology = nodeTopology;
    }

    /// <inheritdoc/>
    public bool IsWorkspaceOwnedByCurrentNode(Guid workspaceId) =>
        this.GetShardForWorkspace(workspaceId) == this._nodeTopology.ShardId;

    /// <inheritdoc/>
    public int GetShardForWorkspace(Guid workspaceId)
    {
        int totalShards = Math.Max(1, this._nodeTopology.TotalShards);
        if (totalShards == 1)
        {
            return 0;
        }

        Span<byte> guidBytes = stackalloc byte[16];
        _ = workspaceId.TryWriteBytes(guidBytes);
        Span<byte> hash = stackalloc byte[32];
        _ = SHA256.HashData(guidBytes, hash);
        uint partitionKey = BinaryPrimitives.ReadUInt32LittleEndian(hash);
        return (int)(partitionKey % (uint)totalShards);
    }
}

