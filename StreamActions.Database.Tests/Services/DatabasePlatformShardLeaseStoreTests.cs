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
using StreamActions.Core.Configuration;
using StreamActions.Core.Entities.Configuration;
using StreamActions.Core.Plugins;
using StreamActions.Database.Services;
using Xunit;

namespace StreamActions.Database.Tests.Services;

/// <summary>
/// Integration tests for <see cref="DatabasePlatformShardLeaseStore"/> against real SQLite databases.
/// </summary>
public sealed class DatabasePlatformShardLeaseStoreTests
{
    #region TryAcquireShardLeaseAsync
    [Fact]
    [Trait("Member", "TryAcquireShardLeaseAsync")]
    public async Task TryAcquireShardLeaseAsync_ConcurrentCasRaceAllowsStrictlyOneWinner()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using TestSqliteContextFactory factory = new();
        FakeTimeProvider timeProvider = new(new DateTimeOffset(2026, 6, 1, 12, 0, 0, TimeSpan.Zero));
        DatabaseClusterLeaseStore clusterStore = new(factory);

        DatabasePlatformShardLeaseStore storeA = CreateStore(factory, clusterStore, "source-a", NodeMode.Source, timeProvider);
        DatabasePlatformShardLeaseStore storeB = CreateStore(factory, clusterStore, "source-b", NodeMode.Source, timeProvider);
        DatabasePlatformShardLeaseStore storeC = CreateStore(factory, clusterStore, "source-c", NodeMode.Source, timeProvider);

        await storeA.EnsureShardSlotsAsync("Twitch", "conduit:default", "conduit-1", 4, ct);

        Task<long?>[] racers =
        [
            Task.Run(async () => await storeA.TryAcquireShardLeaseAsync("twitch", "conduit:default", 1, 0, PlatformShardTransportKind.WebSocket).ConfigureAwait(false)),
            Task.Run(async () => await storeB.TryAcquireShardLeaseAsync("twitch", "conduit:default", 1, 0, PlatformShardTransportKind.WebSocket).ConfigureAwait(false)),
            Task.Run(async () => await storeC.TryAcquireShardLeaseAsync("twitch", "conduit:default", 1, 0, PlatformShardTransportKind.WebSocket).ConfigureAwait(false)),
        ];

        long?[] results = await Task.WhenAll(racers);
        _ = results.Where(static r => r.HasValue).Should().ContainSingle().Which.Should().Be(1);
        _ = results.Count(static r => !r.HasValue).Should().Be(2);

        PlatformShardLease lease = (await storeA.GetShardLeasesAsync("twitch", "conduit:default", ct)).Single(static l => l.ShardIndex == 1);
        _ = lease.FencingToken.Should().Be(1);
        _ = lease.OwnerInstanceId.Should().BeOneOf("source-a", "source-b", "source-c");
    }

    [Fact]
    [Trait("Member", "TryAcquireShardLeaseAsync")]
    public async Task TryAcquireShardLeaseAsync_EnforcesExpiryAndHandoffTakeoverOnSqlite()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using TestSqliteContextFactory factory = new();
        FakeTimeProvider timeProvider = new(new DateTimeOffset(2026, 6, 1, 12, 0, 0, TimeSpan.Zero));
        DatabaseClusterLeaseStore clusterStore = new(factory);

        DatabasePlatformShardLeaseStore storeA = CreateStore(factory, clusterStore, "source-a", NodeMode.Source, timeProvider);
        DatabasePlatformShardLeaseStore storeB = CreateStore(factory, clusterStore, "source-b", NodeMode.Source, timeProvider);
        DatabasePlatformShardLeaseStore storeC = CreateStore(factory, clusterStore, "source-c", NodeMode.Source, timeProvider);

        await storeA.EnsureShardSlotsAsync("twitch", "conduit:main", "conduit-123", 2, ct);
        long? firstToken = await storeA.TryAcquireShardLeaseAsync("twitch", "conduit:main", 0, 0, PlatformShardTransportKind.WebSocket, ct);
        _ = firstToken.Should().Be(1);

        // Renew updates expiry and status; null status preserves existing status.
        timeProvider.Advance(TimeSpan.FromSeconds(5));
        _ = (await storeA.TryRenewShardLeaseAsync("twitch", "conduit:main", 0, 1, "enabled", ct)).Should().BeTrue();
        _ = (await storeA.TryRenewShardLeaseAsync("twitch", "conduit:main", 0, 1, null, ct)).Should().BeTrue();

        // Active unexpired lease rejects peer takeover.
        _ = (await storeB.TryAcquireShardLeaseAsync("twitch", "conduit:main", 0, 1, PlatformShardTransportKind.Webhook, ct)).Should().BeNull();

        // Expiry permits takeover with expected fencing token.
        timeProvider.Advance(TimeSpan.FromSeconds(16));
        long? expiredToken = await storeB.TryAcquireShardLeaseAsync("twitch", "conduit:main", 0, 1, PlatformShardTransportKind.Webhook, ct);
        _ = expiredToken.Should().Be(2);

        // Handoff permits immediate takeover before expiry and resets IsHandingOff.
        _ = (await storeB.MarkShardHandingOffAsync("twitch", "conduit:main", 0, "source-c", ct)).Should().BeTrue();
        _ = (await storeB.TryRenewShardLeaseAsync("twitch", "conduit:main", 0, 2, "enabled", ct)).Should().BeFalse();
        long? handoffToken = await storeC.TryAcquireShardLeaseAsync("twitch", "conduit:main", 0, 2, PlatformShardTransportKind.WebSocket, ct);
        _ = handoffToken.Should().Be(3);

        PlatformShardLease updated = (await storeC.GetShardLeasesAsync("twitch", "conduit:main", ct))[0];
        _ = updated.OwnerInstanceId.Should().Be("source-c");
        _ = updated.FencingToken.Should().Be(3);
        _ = updated.IsHandingOff.Should().BeFalse();
        _ = updated.PendingOwnerInstanceId.Should().BeNull();
        _ = updated.ShardStatus.Should().Be("enabled");
        _ = updated.TransportKind.Should().Be(PlatformShardTransportKind.WebSocket);
        _ = updated.ExternalCoordinatorId.Should().Be("conduit-123");
    }
    #endregion

    #region PruneReleasedShardSlotsAboveAsync
    [Fact]
    [Trait("Member", "PruneReleasedShardSlotsAboveAsync")]
    public async Task PruneReleasedShardSlotsAboveAsync_RefusesOwnedSlotsAndDeletesReleasedSlots()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using TestSqliteContextFactory factory = new();
        FakeTimeProvider timeProvider = new(new DateTimeOffset(2026, 6, 1, 12, 0, 0, TimeSpan.Zero));
        DatabaseClusterLeaseStore clusterStore = new(factory);
        DatabasePlatformShardLeaseStore store = CreateStore(factory, clusterStore, "source-a", NodeMode.Source, timeProvider);

        await store.EnsureShardSlotsAsync("twitch", "conduit:default", "conduit-1", 4, ct);
        _ = await store.TryAcquireShardLeaseAsync("twitch", "conduit:default", 2, 0, PlatformShardTransportKind.WebSocket, ct);

        int pruned = await store.PruneReleasedShardSlotsAboveAsync("twitch", "conduit:default", 1, ct);
        _ = pruned.Should().Be(2);
        _ = (await store.GetShardLeasesAsync("twitch", "conduit:default", ct)).Select(static s => s.ShardIndex).Should().Equal(0, 2);

        await store.ReleaseShardLeaseAsync("twitch", "conduit:default", 2, ct);
        int prunedAfterRelease = await store.PruneReleasedShardSlotsAboveAsync("twitch", "conduit:default", 1, ct);
        _ = prunedAfterRelease.Should().Be(1);
        _ = (await store.GetShardLeasesAsync("twitch", "conduit:default", ct)).Select(static s => s.ShardIndex).Should().Equal(0);
    }
    #endregion

    #region IsSourceLeaderAsync
    [Fact]
    [Trait("Member", "IsSourceLeaderAsync")]
    public async Task IsSourceLeaderAsync_ElectsLowestOrdinalNonDrainingActiveSourceNode()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        DateTimeOffset now = new(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);
        using TestSqliteContextFactory factory = new();
        FakeTimeProvider timeProvider = new(now);
        DatabaseClusterLeaseStore clusterStore = new(factory);

        DatabasePlatformShardLeaseStore allInOne = CreateStore(factory, clusterStore, "aio-1", NodeMode.AllInOne, timeProvider);
        DatabasePlatformShardLeaseStore sourceA = CreateStore(factory, clusterStore, "source-a", NodeMode.Source, timeProvider, shardId: 1, totalShards: 2);
        DatabasePlatformShardLeaseStore sourceB = CreateStore(factory, clusterStore, "source-b", NodeMode.Source, timeProvider, shardId: 0, totalShards: 2);
        DatabasePlatformShardLeaseStore sink = CreateStore(factory, clusterStore, "sink-0", NodeMode.Sink, timeProvider);

        _ = (await allInOne.IsSourceLeaderAsync(ct)).Should().BeTrue();
        _ = (await sink.IsSourceLeaderAsync(ct)).Should().BeFalse();

        // With no active source rows yet, ShardId == 0 acts as leader fallback.
        _ = (await sourceB.IsSourceLeaderAsync(ct)).Should().BeTrue();
        _ = (await sourceA.IsSourceLeaderAsync(ct)).Should().BeFalse();

        await clusterStore.UpsertNodeHeartbeatAsync(new ClusterNodeEntity { InstanceId = "source-a", Mode = NodeMode.Source, LastHeartbeatUtc = now }, ct);
        await clusterStore.UpsertNodeHeartbeatAsync(new ClusterNodeEntity { InstanceId = "source-b", Mode = NodeMode.Source, LastHeartbeatUtc = now }, ct);

        _ = (await sourceA.IsSourceLeaderAsync(ct)).Should().BeTrue();
        _ = (await sourceB.IsSourceLeaderAsync(ct)).Should().BeFalse();

        await clusterStore.MarkNodeDrainingAsync("source-a", now, ct);
        _ = (await sourceB.IsSourceLeaderAsync(ct)).Should().BeTrue();
        _ = (await sourceA.IsSourceLeaderAsync(ct)).Should().BeFalse();
    }
    #endregion

    /// <summary>
    /// Creates a <see cref="DatabasePlatformShardLeaseStore"/> backed by <paramref name="factory"/>.
    /// </summary>
    /// <param name="factory">The SQLite database context factory.</param>
    /// <param name="clusterStore">The cluster lease store.</param>
    /// <param name="instanceId">The local node instance identifier.</param>
    /// <param name="mode">The local node mode.</param>
    /// <param name="timeProvider">The fake time provider.</param>
    /// <param name="shardId">The zero-based static shard identifier.</param>
    /// <param name="totalShards">The total static shard count.</param>
    /// <returns>A configured <see cref="DatabasePlatformShardLeaseStore"/>.</returns>
    private static DatabasePlatformShardLeaseStore CreateStore(
        TestSqliteContextFactory factory,
        DatabaseClusterLeaseStore clusterStore,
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
        return new DatabasePlatformShardLeaseStore(
            factory,
            clusterStore,
            new DefaultNodeTopology(options.Node),
            Options.Create(options),
            timeProvider);
    }
}
