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
using StreamActions.Core.Entities.Configuration;
using StreamActions.Database.Services;
using Xunit;

namespace StreamActions.Database.Tests.Services;

/// <summary>
/// Integration tests for <see cref="DatabaseClusterLeaseStore"/> against real SQLite databases.
/// </summary>
public sealed class DatabaseClusterLeaseStoreTests
{
    #region TryAcquireLeaseAsync
    [Fact]
    [Trait("Member", "TryAcquireLeaseAsync")]
    public async Task TryAcquireLeaseAsyncConcurrentCasRaceOnSameBucketAllowsStrictlyOneWinner()
    {
        using TestSqliteContextFactory factory = new();
        DatabaseClusterLeaseStore store = new(factory);
        DateTimeOffset now = new(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);

        await store.EnsurePartitionRowsAsync("sink", 16, now, TestContext.Current.CancellationToken);

        Task<long?>[] racers =
        [
            Task.Run(async () => await store.TryAcquireLeaseAsync("sink", 3, "sink-a", 0, now, now.AddSeconds(15)).ConfigureAwait(false)),
            Task.Run(async () => await store.TryAcquireLeaseAsync("sink", 3, "sink-b", 0, now, now.AddSeconds(15)).ConfigureAwait(false)),
            Task.Run(async () => await store.TryAcquireLeaseAsync("sink", 3, "sink-c", 0, now, now.AddSeconds(15)).ConfigureAwait(false)),
        ];

        long?[] results = await Task.WhenAll(racers);
        long?[] winners = [.. results.Where(static r => r.HasValue)];

        _ = winners.Should().ContainSingle();
        _ = winners[0].Should().Be(1);
        _ = results.Count(static r => !r.HasValue).Should().Be(2);

        IReadOnlyList<ClusterPartitionLeaseEntity> leases = await store.GetPartitionLeasesAsync("sink", TestContext.Current.CancellationToken);
        ClusterPartitionLeaseEntity bucket3 = leases.Single(static l => l.BucketId == 3);
        _ = bucket3.FencingToken.Should().Be(1);
        _ = bucket3.OwnerInstanceId.Should().BeOneOf("sink-a", "sink-b", "sink-c");
    }

    [Fact]
    [Trait("Member", "TryAcquireLeaseAsync")]
    public async Task TryAcquireLeaseAsyncActiveUnexpiredLeaseFailsUntilExpiredOrHandingOff()
    {
        using TestSqliteContextFactory factory = new();
        DatabaseClusterLeaseStore store = new(factory);
        DateTimeOffset now = new(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);

        await store.EnsurePartitionRowsAsync("source", 4, now, TestContext.Current.CancellationToken);
        long? firstToken = await store.TryAcquireLeaseAsync("source", 1, "source-a", 0, now, now.AddSeconds(15), TestContext.Current.CancellationToken);
        _ = firstToken.Should().Be(1);

        // Active lease cannot be stolen before expiration.
        long? prematureSteal = await store.TryAcquireLeaseAsync("source", 1, "source-b", 1, now.AddSeconds(5), now.AddSeconds(20), TestContext.Current.CancellationToken);
        _ = prematureSteal.Should().BeNull();

        // After expiration, peer can take over with expected FencingToken == 1.
        long? expiredTakeover = await store.TryAcquireLeaseAsync("source", 1, "source-b", 1, now.AddSeconds(16), now.AddSeconds(31), TestContext.Current.CancellationToken);
        _ = expiredTakeover.Should().Be(2);

        // Marking handing off allows immediate takeover before expiration.
        bool handedOff = await store.MarkLeaseHandingOffAsync("source", 1, "source-b", now.AddSeconds(17), TestContext.Current.CancellationToken);
        _ = handedOff.Should().BeTrue();
        long? handoffTakeover = await store.TryAcquireLeaseAsync("source", 1, "source-c", 2, now.AddSeconds(18), now.AddSeconds(33), TestContext.Current.CancellationToken);
        _ = handoffTakeover.Should().Be(3);
    }
    #endregion

    #region NodeMembership
    [Fact]
    [Trait("Member", "UpsertNodeHeartbeatAsync")]
    public async Task UpsertNodeHeartbeatAsyncFiltersMarkDrainingAndRemovesOnSqlite()
    {
        using TestSqliteContextFactory factory = new();
        DatabaseClusterLeaseStore store = new(factory);
        DateTimeOffset now = new(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);

        await store.UpsertNodeHeartbeatAsync(new ClusterNodeEntity
        {
            InstanceId = "sink-1",
            Mode = NodeMode.Sink,
            RunsWebFrontend = false,
            HostsClusterHub = false,
            SoftwareVersion = "1.0.0",
            StartedAtUtc = now.AddMinutes(-10),
            LastHeartbeatUtc = now,
        }, TestContext.Current.CancellationToken);

        await store.UpsertNodeHeartbeatAsync(new ClusterNodeEntity
        {
            InstanceId = "hub-1",
            Mode = NodeMode.Hub,
            RunsWebFrontend = true,
            HostsClusterHub = true,
            HubPeerUrl = "https://hub-1:5001",
            StartedAtUtc = now.AddMinutes(-10),
            LastHeartbeatUtc = now.AddSeconds(-5),
        }, TestContext.Current.CancellationToken);

        await store.UpsertNodeHeartbeatAsync(new ClusterNodeEntity
        {
            InstanceId = "sink-stale",
            Mode = NodeMode.Sink,
            StartedAtUtc = now.AddMinutes(-10),
            LastHeartbeatUtc = now.AddSeconds(-30),
        }, TestContext.Current.CancellationToken);

        IReadOnlyList<ClusterNodeEntity> activeSinks = await store.GetActiveNodesAsync(now.AddSeconds(-15), modeFilter: NodeMode.Sink, cancellationToken: TestContext.Current.CancellationToken);
        _ = activeSinks.Should().ContainSingle(static n => n.InstanceId == "sink-1");

        IReadOnlyList<ClusterNodeEntity> activeHubs = await store.GetActiveNodesAsync(now.AddSeconds(-15), hostsClusterHubFilter: true, cancellationToken: TestContext.Current.CancellationToken);
        _ = activeHubs.Should().ContainSingle(static n => n.InstanceId == "hub-1" && n.HubPeerUrl == "https://hub-1:5001");

        await store.MarkNodeDrainingAsync("sink-1", now.AddSeconds(1), TestContext.Current.CancellationToken);
        IReadOnlyList<ClusterNodeEntity> afterDrain = await store.GetActiveNodesAsync(now.AddSeconds(-15), modeFilter: NodeMode.Sink, cancellationToken: TestContext.Current.CancellationToken);
        _ = afterDrain.Should().ContainSingle(static n => n.InstanceId == "sink-1" && n.IsDraining);

        await store.RemoveNodeAsync("sink-1", TestContext.Current.CancellationToken);
        IReadOnlyList<ClusterNodeEntity> afterRemove = await store.GetActiveNodesAsync(now.AddSeconds(-15), modeFilter: NodeMode.Sink, cancellationToken: TestContext.Current.CancellationToken);
        _ = afterRemove.Should().BeEmpty();
    }
    #endregion

    #region LifecycleOperations
    [Fact]
    [Trait("Member", "ReleaseAllLeasesForInstanceAsync")]
    public async Task RenewReleaseAndReleaseAllIncrementFencingTokensAndClearOwnershipOnSqlite()
    {
        using TestSqliteContextFactory factory = new();
        DatabaseClusterLeaseStore store = new(factory);
        DateTimeOffset now = new(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);

        await store.EnsurePartitionRowsAsync("sink", 4, now, TestContext.Current.CancellationToken);
        await store.EnsurePartitionRowsAsync("sink", 4, now, TestContext.Current.CancellationToken); // Idempotent second call.
        await store.EnsurePartitionRowsAsync("source", 2, now, TestContext.Current.CancellationToken);

        _ = await store.TryAcquireLeaseAsync("sink", 0, "node-1", 0, now, now.AddSeconds(15), TestContext.Current.CancellationToken);
        _ = await store.TryAcquireLeaseAsync("sink", 1, "node-1", 0, now, now.AddSeconds(15), TestContext.Current.CancellationToken);
        _ = await store.TryAcquireLeaseAsync("source", 0, "node-1", 0, now, now.AddSeconds(15), TestContext.Current.CancellationToken);

        bool renewed = await store.TryRenewLeaseAsync("sink", 0, "node-1", now.AddSeconds(5), now.AddSeconds(20), TestContext.Current.CancellationToken);
        _ = renewed.Should().BeTrue();
        bool wrongOwnerRenew = await store.TryRenewLeaseAsync("sink", 0, "node-2", now.AddSeconds(5), now.AddSeconds(20), TestContext.Current.CancellationToken);
        _ = wrongOwnerRenew.Should().BeFalse();

        await store.ReleaseLeaseAsync("sink", 0, "node-1", now.AddSeconds(6), TestContext.Current.CancellationToken);
        IReadOnlyList<ClusterPartitionLeaseEntity> sinkLeasesAfterSingleRelease = await store.GetPartitionLeasesAsync("sink", TestContext.Current.CancellationToken);
        ClusterPartitionLeaseEntity bucket0 = sinkLeasesAfterSingleRelease.Single(static l => l.BucketId == 0);
        _ = bucket0.OwnerInstanceId.Should().BeNull();
        _ = bucket0.IsHandingOff.Should().BeFalse();
        _ = bucket0.FencingToken.Should().Be(2);

        await store.ReleaseAllLeasesForInstanceAsync("node-1", now.AddSeconds(7), TestContext.Current.CancellationToken);

        IReadOnlyList<ClusterPartitionLeaseEntity> sinkLeases = await store.GetPartitionLeasesAsync("sink", TestContext.Current.CancellationToken);
        IReadOnlyList<ClusterPartitionLeaseEntity> sourceLeases = await store.GetPartitionLeasesAsync("source", TestContext.Current.CancellationToken);

        ClusterPartitionLeaseEntity sinkBucket1 = sinkLeases.Single(static l => l.BucketId == 1);
        _ = sinkBucket1.OwnerInstanceId.Should().BeNull();
        _ = sinkBucket1.FencingToken.Should().Be(2);

        ClusterPartitionLeaseEntity sourceBucket0 = sourceLeases.Single(static l => l.BucketId == 0);
        _ = sourceBucket0.OwnerInstanceId.Should().BeNull();
        _ = sourceBucket0.FencingToken.Should().Be(2);
    }
    #endregion
}

