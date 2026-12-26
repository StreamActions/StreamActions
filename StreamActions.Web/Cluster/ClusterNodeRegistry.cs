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

using StreamActions.Core.Events;
using StreamActions.Core.Plugins;
using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;

namespace StreamActions.Web.Cluster;

/// <summary>
/// Thread-safe registry of connected cluster peer nodes on <c>/hubs/cluster-bus</c>,
/// computing shard-aware recipient lists for <see cref="ClusterEventEnvelope"/> routing.
/// </summary>
public sealed class ClusterNodeRegistry
{
    /// <summary>
    /// Connected cluster peer registrations keyed by SignalR connection identifier.
    /// </summary>
    private readonly ConcurrentDictionary<string, ClusterNodeRegistration> _nodes = new(StringComparer.Ordinal);

    /// <summary>
    /// Registers or updates the cluster node metadata associated with <paramref name="connectionId"/>.
    /// </summary>
    /// <param name="connectionId">The SignalR connection identifier.</param>
    /// <param name="registration">The peer node registration metadata.</param>
    public void Register(string connectionId, ClusterNodeRegistration registration)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionId);
        ArgumentNullException.ThrowIfNull(registration);
        ArgumentException.ThrowIfNullOrWhiteSpace(registration.InstanceId);

        int normalizedTotalShards = Math.Max(1, registration.TotalShards);
        int normalizedShardId = Math.Clamp(registration.ShardId, 0, normalizedTotalShards - 1);
        string normalizedInstanceId = registration.InstanceId.Trim();
        int normalizedVirtualBucketCount = Math.Max(0, registration.VirtualBucketCount);
        int[]? ownedBucketsCopy = registration.OwnedBuckets is null
            ? null
            : [.. registration.OwnedBuckets];

        this._nodes[connectionId] = registration with
        {
            InstanceId = normalizedInstanceId,
            ShardId = normalizedShardId,
            TotalShards = normalizedTotalShards,
            OwnedBuckets = ownedBucketsCopy,
            VirtualBucketCount = normalizedVirtualBucketCount,
        };

        foreach (KeyValuePair<string, ClusterNodeRegistration> entry in this._nodes)
        {
            if (!string.Equals(entry.Key, connectionId, StringComparison.Ordinal)
                && string.Equals(entry.Value.InstanceId, normalizedInstanceId, StringComparison.Ordinal))
            {
                _ = this._nodes.TryRemove(entry.Key, out _);
            }
        }
    }

    /// <summary>
    /// Attempts to remove the peer registration associated with <paramref name="connectionId"/>.
    /// </summary>
    /// <param name="connectionId">The disconnected SignalR connection identifier.</param>
    /// <param name="removed">When this method returns <see langword="true"/>, contains the removed registration.</param>
    /// <returns><see langword="true"/> if an entry was removed; otherwise, <see langword="false"/>.</returns>
    public bool TryUnregister(string connectionId, [NotNullWhen(true)] out ClusterNodeRegistration? removed)
    {
        if (string.IsNullOrWhiteSpace(connectionId))
        {
            removed = null;
            return false;
        }

        return this._nodes.TryRemove(connectionId, out removed);
    }

    /// <summary>
    /// Returns a snapshot of all currently connected node registrations (including peer Hub connections).
    /// </summary>
    /// <returns>A read-only list of connected <see cref="ClusterNodeRegistration"/> entries.</returns>
    public IReadOnlyList<ClusterNodeRegistration> GetConnectedNodes() =>
        [.. this._nodes.Values];

    /// <summary>
    /// Returns the number of currently connected client peer nodes (excluding Hub-to-Hub mesh connections).
    /// </summary>
    /// <returns>The connected client peer count.</returns>
    public int GetConnectedCount()
    {
        int count = 0;
        foreach (ClusterNodeRegistration registration in this._nodes.Values)
        {
            if (!registration.IsHubPeer)
            {
                count++;
            }
        }

        return count;
    }

    /// <summary>
    /// Returns a snapshot of all currently connected client peer node registrations (excluding Hub-to-Hub mesh connections).
    /// </summary>
    /// <returns>A read-only list of connected client peer <see cref="ClusterNodeRegistration"/> entries.</returns>
    public IReadOnlyList<ClusterNodeRegistration> GetConnectedPeerSnapshot()
    {
        List<ClusterNodeRegistration> peers = [];
        foreach (ClusterNodeRegistration registration in this._nodes.Values)
        {
            if (!registration.IsHubPeer)
            {
                peers.Add(registration);
            }
        }

        return peers;
    }

    /// <summary>
    /// Computes the exact recipient SignalR connection identifiers for <paramref name="envelope"/>,
    /// always excluding <paramref name="senderConnectionId"/>, Hub-to-Hub mesh peer connections,
    /// and any connection matching <see cref="ClusterEventEnvelope.OriginInstanceId"/>.
    /// </summary>
    /// <param name="envelope">The cluster wire envelope to route.</param>
    /// <param name="senderConnectionId">Optional originating SignalR connection identifier to exclude.</param>
    /// <returns>The list of target SignalR connection identifiers.</returns>
    public IReadOnlyList<string> GetTargetConnectionIds(
        ClusterEventEnvelope envelope,
        string? senderConnectionId)
    {
        ArgumentNullException.ThrowIfNull(envelope);

        List<string> targets = [];
        foreach (KeyValuePair<string, ClusterNodeRegistration> entry in this._nodes)
        {
            if (!string.IsNullOrEmpty(senderConnectionId)
                && string.Equals(entry.Key, senderConnectionId, StringComparison.Ordinal))
            {
                continue;
            }

            ClusterNodeRegistration peer = entry.Value;
            if (peer.IsHubPeer)
            {
                continue;
            }

            if (IsNodeEligibleForEnvelope(
                peer.Mode,
                peer.ShardId,
                peer.TotalShards,
                peer.InstanceId,
                envelope,
                peer.RunsWebFrontend,
                peer.OwnedBuckets,
                peer.VirtualBucketCount))
            {
                targets.Add(entry.Key);
            }
        }

        return targets;
    }

    /// <summary>
    /// Determines whether a node with the given static topology and instance identifier is a valid recipient for <paramref name="envelope"/>.
    /// </summary>
    /// <param name="mode">The candidate node's <see cref="NodeMode"/>.</param>
    /// <param name="shardId">The candidate node's zero-based shard index.</param>
    /// <param name="totalShards">The candidate node's total shard count.</param>
    /// <param name="instanceId">The candidate node's instance identifier.</param>
    /// <param name="envelope">The cluster event envelope being routed.</param>
    /// <param name="runsWebFrontend">Whether the candidate node co-hosts the Blazor web frontend and overlay hubs.</param>
    /// <returns><see langword="true"/> if the node should receive <paramref name="envelope"/>; otherwise, <see langword="false"/>.</returns>
    public static bool IsNodeEligibleForEnvelope(
        NodeMode mode,
        int shardId,
        int totalShards,
        string instanceId,
        ClusterEventEnvelope envelope,
        bool runsWebFrontend = false) =>
        IsNodeEligibleForEnvelope(
            mode,
            shardId,
            totalShards,
            instanceId,
            envelope,
            runsWebFrontend,
            ownedBuckets: null,
            virtualBucketCount: 0);

    /// <summary>
    /// Determines whether a node with the given topology, optional dynamic virtual bucket leases, and instance identifier
    /// is a valid recipient for <paramref name="envelope"/>.
    /// </summary>
    /// <param name="mode">The candidate node's <see cref="NodeMode"/>.</param>
    /// <param name="shardId">The candidate node's zero-based shard index.</param>
    /// <param name="totalShards">The candidate node's total shard count.</param>
    /// <param name="instanceId">The candidate node's instance identifier.</param>
    /// <param name="envelope">The cluster event envelope being routed.</param>
    /// <param name="runsWebFrontend">Whether the candidate node co-hosts the Blazor web frontend and overlay hubs.</param>
    /// <param name="ownedBuckets">Optional virtual partition buckets currently owned by the candidate node.</param>
    /// <param name="virtualBucketCount">Total configured virtual partition buckets when dynamic leasing is active.</param>
    /// <returns><see langword="true"/> if the node should receive <paramref name="envelope"/>; otherwise, <see langword="false"/>.</returns>
    public static bool IsNodeEligibleForEnvelope(
        NodeMode mode,
        int shardId,
        int totalShards,
        string instanceId,
        ClusterEventEnvelope envelope,
        bool runsWebFrontend,
        IReadOnlyCollection<int>? ownedBuckets,
        int virtualBucketCount = 0)
    {
        ArgumentNullException.ThrowIfNull(envelope);

        return !string.Equals(instanceId, envelope.OriginInstanceId, StringComparison.Ordinal)
            && envelope.Target switch
            {
                ClusterRoutingTarget.OwningSinkShard when envelope.WorkspaceId is Guid sinkWorkspaceId =>
                    mode == NodeMode.AllInOne
                    || (mode == NodeMode.Sink
                        && IsShardOrBucketMatch(sinkWorkspaceId, shardId, totalShards, ownedBuckets, virtualBucketCount)),

                ClusterRoutingTarget.OwningSourceShard when envelope.WorkspaceId is Guid sourceWorkspaceId =>
                    mode == NodeMode.AllInOne
                    || (mode == NodeMode.Source
                        && IsShardOrBucketMatch(sourceWorkspaceId, shardId, totalShards, ownedBuckets, virtualBucketCount)),

                ClusterRoutingTarget.AllWebNodes =>
                    mode is NodeMode.Web or NodeMode.AllInOne || runsWebFrontend,

                ClusterRoutingTarget.BroadcastAll => true,

                _ => true,
            };
    }

    /// <summary>
    /// Evaluates whether <paramref name="workspaceId"/> routes to a candidate node using dynamic virtual bucket ownership
    /// when <paramref name="virtualBucketCount"/> &gt; 0 and <paramref name="ownedBuckets"/> is provided, or static shard modulo otherwise.
    /// </summary>
    /// <param name="workspaceId">The target workspace identifier.</param>
    /// <param name="shardId">The candidate node's zero-based static shard index.</param>
    /// <param name="totalShards">The configured static total shard count.</param>
    /// <param name="ownedBuckets">The candidate node's dynamically leased virtual bucket identifiers, if active.</param>
    /// <param name="virtualBucketCount">The total virtual bucket count, if dynamic leasing is active.</param>
    /// <returns><see langword="true"/> if the candidate node owns <paramref name="workspaceId"/>; otherwise, <see langword="false"/>.</returns>
    private static bool IsShardOrBucketMatch(
        Guid workspaceId,
        int shardId,
        int totalShards,
        IReadOnlyCollection<int>? ownedBuckets,
        int virtualBucketCount)
    {
        if (virtualBucketCount > 0 && ownedBuckets is not null)
        {
            int bucket = DefaultWorkspaceShardRouter.ComputeShardForWorkspace(workspaceId, virtualBucketCount);
            return ownedBuckets.Contains(bucket);
        }

        return DefaultWorkspaceShardRouter.ComputeShardForWorkspace(workspaceId, Math.Max(1, totalShards)) == shardId;
    }
}
