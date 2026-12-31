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
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using StreamActions.Core.Cluster;
using StreamActions.Core.Configuration;
using StreamActions.Core.Entities.Configuration;
using StreamActions.Core.Plugins;
using Xunit;

namespace StreamActions.Core.Tests.Cluster;

/// <summary>
/// Unit tests for <see cref="InMemoryPlatformShardLeaseStore"/>.
/// </summary>
public sealed class InMemoryPlatformShardLeaseStoreTests
{
    #region TryAcquireShardLeaseAsync
    [Fact]
    [Trait("Member", "TryAcquireShardLeaseAsync")]
    public async Task TryAcquireShardLeaseAsyncEnforcesFencingTokenExpiryAndHandoffTakeover()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        FakeTimeProvider timeProvider = new(new DateTimeOffset(2026, 6, 1, 12, 0, 0, TimeSpan.Zero));
        InMemoryClusterLeaseStore clusterStore = new();
        SwitchableNodeTopology topology = new("source-a", NodeMode.Source);
        BootstrapOptions options = new()
        {
            Node = new NodeBootstrapOptions { InstanceId = "source-a", Mode = NodeMode.Source, LeaseDurationSeconds = 15 },
        };
        InMemoryPlatformShardLeaseStore store = new(clusterStore, topology, Options.Create(options), timeProvider);

        await store.EnsureShardSlotsAsync("Twitch", "conduit:default", "conduit-1", 3, ct);
        await store.EnsureShardSlotsAsync("twitch", "conduit:default", "conduit-2", 3, ct);

        IReadOnlyList<PlatformShardLease> seeded = await store.GetShardLeasesAsync("twitch", "conduit:default", ct);
        _ = seeded.Should().HaveCount(3);
        _ = seeded.Should().OnlyContain(static s => s.ExternalCoordinatorId == "conduit-2");

        // Initial acquisition fails on wrong fencing token, succeeds on token 0.
        _ = (await store.TryAcquireShardLeaseAsync("twitch", "conduit:default", 0, 99, PlatformShardTransportKind.WebSocket, ct)).Should().BeNull();
        long? token1 = await store.TryAcquireShardLeaseAsync("twitch", "conduit:default", 0, 0, PlatformShardTransportKind.WebSocket, ct);
        _ = token1.Should().Be(1);

        // Renew updates expiry and optional status without overwriting status when null.
        timeProvider.Advance(TimeSpan.FromSeconds(5));
        _ = (await store.TryRenewShardLeaseAsync("twitch", "conduit:default", 0, 1, "enabled", ct)).Should().BeTrue();
        _ = (await store.TryRenewShardLeaseAsync("twitch", "conduit:default", 0, 1, null, ct)).Should().BeTrue();
        _ = (await store.TryRenewShardLeaseAsync("twitch", "conduit:default", 0, 99, "bad", ct)).Should().BeFalse();

        // Active unexpired lease rejects peer acquisition.
        topology.InstanceId = "source-b";
        _ = (await store.TryAcquireShardLeaseAsync("twitch", "conduit:default", 0, 1, PlatformShardTransportKind.Webhook, ct)).Should().BeNull();

        // Handoff allows immediate peer takeover and resets IsHandingOff.
        topology.InstanceId = "source-a";
        _ = (await store.MarkShardHandingOffAsync("twitch", "conduit:default", 0, "source-b", ct)).Should().BeTrue();
        _ = (await store.TryRenewShardLeaseAsync("twitch", "conduit:default", 0, 1, "enabled", ct)).Should().BeFalse();
        topology.InstanceId = "source-b";
        long? token2 = await store.TryAcquireShardLeaseAsync("twitch", "conduit:default", 0, 1, PlatformShardTransportKind.Webhook, ct);
        _ = token2.Should().Be(2);

        // Expiry allows takeover after lease duration.
        timeProvider.Advance(TimeSpan.FromSeconds(20));
        topology.InstanceId = "source-a";
        long? token3 = await store.TryAcquireShardLeaseAsync("twitch", "conduit:default", 0, 2, PlatformShardTransportKind.WebSocket, ct);
        _ = token3.Should().Be(3);

        PlatformShardLease updated = (await store.GetShardLeasesAsync("twitch", "conduit:default", ct))[0];
        _ = updated.OwnerInstanceId.Should().Be("source-a");
        _ = updated.ShardStatus.Should().Be("enabled");
        _ = updated.IsHandingOff.Should().BeFalse();
        _ = updated.PendingOwnerInstanceId.Should().BeNull();
        _ = updated.TransportKind.Should().Be(PlatformShardTransportKind.WebSocket);
    }
    #endregion

    #region PruneReleasedShardSlotsAboveAsync
    [Fact]
    [Trait("Member", "PruneReleasedShardSlotsAboveAsync")]
    public async Task PruneReleasedShardSlotsAboveAsyncDeletesOnlyUnownedSlotsAtOrAboveThreshold()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        FakeTimeProvider timeProvider = new(new DateTimeOffset(2026, 6, 1, 12, 0, 0, TimeSpan.Zero));
        InMemoryClusterLeaseStore clusterStore = new();
        InMemoryPlatformShardLeaseStore store = CreateStore(clusterStore, "source-a", NodeMode.Source, timeProvider);

        await store.EnsureShardSlotsAsync("twitch", "conduit:default", "conduit-1", 4, ct);
        _ = await store.TryAcquireShardLeaseAsync("twitch", "conduit:default", 2, 0, PlatformShardTransportKind.WebSocket, ct);

        int pruned = await store.PruneReleasedShardSlotsAboveAsync("twitch", "conduit:default", 1, ct);
        _ = pruned.Should().Be(2);

        IReadOnlyList<PlatformShardLease> remaining = await store.GetShardLeasesAsync("twitch", "conduit:default", ct);
        _ = remaining.Select(static s => s.ShardIndex).Should().Equal(0, 2);

        await store.ReleaseAllOwnedShardLeasesAsync(ct);
        int prunedAfterRelease = await store.PruneReleasedShardSlotsAboveAsync("twitch", "conduit:default", 1, ct);
        _ = prunedAfterRelease.Should().Be(1);
        _ = (await store.GetShardLeasesAsync("twitch", "conduit:default", ct)).Select(static s => s.ShardIndex).Should().Equal(0);
    }
    #endregion

    #region IsSourceLeaderAsync
    [Fact]
    [Trait("Member", "IsSourceLeaderAsync")]
    public async Task IsSourceLeaderAsyncSelectsLowestOrdinalActiveNonDrainingSourceOrFallback()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        DateTimeOffset now = new(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);
        FakeTimeProvider timeProvider = new(now);
        InMemoryClusterLeaseStore clusterStore = new();

        InMemoryPlatformShardLeaseStore allInOne = CreateStore(clusterStore, "aio-1", NodeMode.AllInOne, timeProvider);
        _ = (await allInOne.IsSourceLeaderAsync(ct)).Should().BeTrue();

        InMemoryPlatformShardLeaseStore emptyShard0 = CreateStore(clusterStore, "source-z", NodeMode.Source, timeProvider, shardId: 0, totalShards: 2);
        InMemoryPlatformShardLeaseStore emptyShard1 = CreateStore(clusterStore, "source-a", NodeMode.Source, timeProvider, shardId: 1, totalShards: 2);
        _ = (await emptyShard0.IsSourceLeaderAsync(ct)).Should().BeTrue();
        _ = (await emptyShard1.IsSourceLeaderAsync(ct)).Should().BeFalse();

        await clusterStore.UpsertNodeHeartbeatAsync(new ClusterNodeEntity { InstanceId = "source-a", Mode = NodeMode.Source, LastHeartbeatUtc = now }, ct);
        await clusterStore.UpsertNodeHeartbeatAsync(new ClusterNodeEntity { InstanceId = "source-z", Mode = NodeMode.Source, LastHeartbeatUtc = now }, ct);
        _ = (await emptyShard1.IsSourceLeaderAsync(ct)).Should().BeTrue();
        _ = (await emptyShard0.IsSourceLeaderAsync(ct)).Should().BeFalse();

        await clusterStore.MarkNodeDrainingAsync("source-a", now, ct);
        _ = (await emptyShard0.IsSourceLeaderAsync(ct)).Should().BeTrue();
        _ = (await emptyShard1.IsSourceLeaderAsync(ct)).Should().BeFalse();
    }
    #endregion

    /// <summary>
    /// Mutable <see cref="INodeTopology"/> stub allowing a single in-memory store instance to simulate multiple source nodes.
    /// </summary>
    /// <param name="instanceId">The initial instance identifier.</param>
    /// <param name="mode">The node operational mode.</param>
    private sealed class SwitchableNodeTopology(string instanceId, NodeMode mode) : INodeTopology
    {
        /// <inheritdoc/>
        public string InstanceId { get; set; } = instanceId;

        /// <inheritdoc/>
        public NodeMode Mode { get; } = mode;

        /// <inheritdoc/>
        public int ShardId => 0;

        /// <inheritdoc/>
        public int TotalShards => 1;
    }

    /// <summary>
    /// Creates an <see cref="InMemoryPlatformShardLeaseStore"/> sharing <paramref name="clusterStore"/>.
    /// </summary>
    /// <param name="clusterStore">The backing cluster lease store.</param>
    /// <param name="instanceId">The local node instance identifier.</param>
    /// <param name="mode">The local node mode.</param>
    /// <param name="timeProvider">The fake time provider.</param>
    /// <param name="shardId">The zero-based static shard identifier.</param>
    /// <param name="totalShards">The total static shard count.</param>
    /// <returns>A configured <see cref="InMemoryPlatformShardLeaseStore"/>.</returns>
    private static InMemoryPlatformShardLeaseStore CreateStore(
        IClusterLeaseStore clusterStore,
        string instanceId,
        NodeMode mode,
        TimeProvider timeProvider,
        int shardId = 0,
        int totalShards = 1)
    {
        BootstrapOptions options = new()
        {
            Node = new NodeBootstrapOptions
            {
                InstanceId = instanceId,
                Mode = mode,
                ShardId = shardId,
                TotalShards = totalShards,
                LeaseDurationSeconds = 15,
            },
        };
        return new InMemoryPlatformShardLeaseStore(
            clusterStore,
            new DefaultNodeTopology(options.Node),
            Options.Create(options),
            timeProvider);
    }
}
