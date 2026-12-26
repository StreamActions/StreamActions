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

using FluentAssertions;
using StreamActions.Core.Events;
using StreamActions.Core.Plugins;
using StreamActions.Web.Cluster;
using Xunit;

namespace StreamActions.Web.Tests.Cluster;

/// <summary>
/// Unit tests for dynamic virtual bucket routing, peer Hub exclusion, and connection snapshots in <see cref="ClusterNodeRegistry"/>.
/// </summary>
public sealed class ClusterNodeRegistryTests
{
    #region GetTargetConnectionIds
    [Fact]
    [Trait("Member", "GetTargetConnectionIds")]
    public void GetTargetConnectionIds_WhenDynamicSinkBucketsConfigured_RoutesOnlyToOwningSinkAndExcludesEmptyAndHubPeers()
    {
        const int virtualBucketCount = 16;
        Guid workspaceId = new(42, 0, 0, 0, 0, 0, 0, 0, 0, 0, 1);
        int owningBucket = DefaultWorkspaceShardRouter.ComputeShardForWorkspace(workspaceId, virtualBucketCount);
        int otherBucket = (owningBucket + 1) % virtualBucketCount;

        ClusterNodeRegistry registry = new();
        registry.Register(
            "conn-sink-owner",
            new ClusterNodeRegistration(
                "sink-owner",
                NodeMode.Sink,
                ShardId: 0,
                TotalShards: 1,
                OwnedBuckets: [owningBucket],
                VirtualBucketCount: virtualBucketCount));
        registry.Register(
            "conn-sink-other",
            new ClusterNodeRegistration(
                "sink-other",
                NodeMode.Sink,
                ShardId: 0,
                TotalShards: 1,
                OwnedBuckets: [otherBucket],
                VirtualBucketCount: virtualBucketCount));
        registry.Register(
            "conn-sink-empty",
            new ClusterNodeRegistration(
                "sink-empty",
                NodeMode.Sink,
                ShardId: 0,
                TotalShards: 1,
                OwnedBuckets: [],
                VirtualBucketCount: virtualBucketCount));
        registry.Register(
            "conn-hub-peer",
            new ClusterNodeRegistration(
                "hub-peer-1",
                NodeMode.Hub,
                ShardId: 0,
                TotalShards: 1,
                RunsWebFrontend: false,
                IsHubPeer: true));

        ClusterEventEnvelope sinkEnvelope = new(
            nameof(ClusterInboundChatMessageEvent),
            "{}",
            "source-0",
            ClusterRoutingTarget.OwningSinkShard,
            workspaceId,
            DateTimeOffset.UtcNow);

        IReadOnlyList<string> sinkTargets = registry.GetTargetConnectionIds(sinkEnvelope, senderConnectionId: null);
        _ = sinkTargets.Should().ContainSingle().Which.Should().Be("conn-sink-owner");

        ClusterEventEnvelope broadcastEnvelope = new(
            nameof(CacheTagInvalidatedEvent),
            "{}",
            "source-0",
            ClusterRoutingTarget.BroadcastAll,
            WorkspaceId: null,
            DateTimeOffset.UtcNow);

        IReadOnlyList<string> broadcastTargets = registry.GetTargetConnectionIds(broadcastEnvelope, senderConnectionId: null);
        _ = broadcastTargets.Should().BeEquivalentTo(["conn-sink-owner", "conn-sink-other", "conn-sink-empty"]);
        _ = broadcastTargets.Should().NotContain("conn-hub-peer");
    }

    [Fact]
    [Trait("Member", "GetTargetConnectionIds")]
    public void GetTargetConnectionIds_WhenDynamicSourceBucketsConfigured_RoutesOnlyToOwningSource()
    {
        const int virtualBucketCount = 32;
        Guid workspaceId = new(77, 0, 0, 0, 0, 0, 0, 0, 0, 0, 2);
        int owningBucket = DefaultWorkspaceShardRouter.ComputeShardForWorkspace(workspaceId, virtualBucketCount);
        int otherBucket = (owningBucket + 3) % virtualBucketCount;

        ClusterNodeRegistry registry = new();
        registry.Register(
            "conn-source-owner",
            new ClusterNodeRegistration(
                "source-owner",
                NodeMode.Source,
                ShardId: 0,
                TotalShards: 1,
                OwnedBuckets: [owningBucket],
                VirtualBucketCount: virtualBucketCount));
        registry.Register(
            "conn-source-other",
            new ClusterNodeRegistration(
                "source-other",
                NodeMode.Source,
                ShardId: 0,
                TotalShards: 1,
                OwnedBuckets: [otherBucket],
                VirtualBucketCount: virtualBucketCount));
        registry.Register(
            "conn-source-empty",
            new ClusterNodeRegistration(
                "source-empty",
                NodeMode.Source,
                ShardId: 0,
                TotalShards: 1,
                OwnedBuckets: [],
                VirtualBucketCount: virtualBucketCount));

        ClusterEventEnvelope sourceEnvelope = new(
            nameof(ClusterOutboundChatDispatchEvent),
            "{}",
            "sink-0",
            ClusterRoutingTarget.OwningSourceShard,
            workspaceId,
            DateTimeOffset.UtcNow);

        IReadOnlyList<string> sourceTargets = registry.GetTargetConnectionIds(sourceEnvelope, senderConnectionId: null);
        _ = sourceTargets.Should().ContainSingle().Which.Should().Be("conn-source-owner");
    }
    #endregion

    #region IsNodeEligibleForEnvelope
    [Fact]
    [Trait("Member", "IsNodeEligibleForEnvelope")]
    public void IsNodeEligibleForEnvelope_WhenDynamicBucketsEmpty_ReturnsFalseForSinkAndSource()
    {
        Guid workspaceId = Guid.NewGuid();
        ClusterEventEnvelope sinkEnvelope = new(
            nameof(ClusterInboundChatMessageEvent),
            "{}",
            "origin-1",
            ClusterRoutingTarget.OwningSinkShard,
            workspaceId,
            DateTimeOffset.UtcNow);
        ClusterEventEnvelope sourceEnvelope = new(
            nameof(ClusterOutboundChatDispatchEvent),
            "{}",
            "origin-1",
            ClusterRoutingTarget.OwningSourceShard,
            workspaceId,
            DateTimeOffset.UtcNow);

        bool sinkEligible = ClusterNodeRegistry.IsNodeEligibleForEnvelope(
            NodeMode.Sink,
            shardId: 0,
            totalShards: 1,
            "sink-0",
            sinkEnvelope,
            runsWebFrontend: false,
            ownedBuckets: [],
            virtualBucketCount: 16);

        bool sourceEligible = ClusterNodeRegistry.IsNodeEligibleForEnvelope(
            NodeMode.Source,
            shardId: 0,
            totalShards: 1,
            "source-0",
            sourceEnvelope,
            runsWebFrontend: false,
            ownedBuckets: [],
            virtualBucketCount: 16);

        _ = sinkEligible.Should().BeFalse();
        _ = sourceEligible.Should().BeFalse();
    }
    #endregion

    #region GetConnectedCount
    [Fact]
    [Trait("Member", "GetConnectedCount")]
    public void GetConnectedCountAndSnapshot_WhenClientAndHubPeersRegistered_ExcludesHubPeersFromClientSnapshot()
    {
        ClusterNodeRegistry registry = new();
        registry.Register("conn-1", new ClusterNodeRegistration("sink-0", NodeMode.Sink, 0, 2));
        registry.Register("conn-2", new ClusterNodeRegistration("web-0", NodeMode.Web, 0, 1));
        registry.Register("conn-peer", new ClusterNodeRegistration("hub-1", NodeMode.Hub, 0, 1, IsHubPeer: true));

        _ = registry.GetConnectedCount().Should().Be(2);
        _ = registry.GetConnectedPeerSnapshot()
            .Select(static p => p.InstanceId)
            .Should()
            .BeEquivalentTo(["sink-0", "web-0"]);
        _ = registry.GetConnectedNodes().Should().HaveCount(3);
    }
    #endregion
}
