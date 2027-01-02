/*
 * This file is part of StreamActions.
 * Copyright © 2019-2027 StreamActions Team (streamactions.github.io)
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
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using StreamActions.Core.Cluster;
using StreamActions.Core.Configuration;
using StreamActions.Core.Entities.Configuration;
using StreamActions.Core.Events;
using StreamActions.Core.Plugins;
using System.Diagnostics.CodeAnalysis;
using Xunit;

namespace StreamActions.Core.Tests.Cluster;

/// <summary>
/// Unit tests for <see cref="DynamicPartitionLeaseCoordinator"/>, <see cref="DefaultWorkspaceShardRouter"/> dynamic routing,
/// and <see cref="ClusterEventSerializer"/> rebalance event serialization.
/// </summary>
public sealed class DynamicPartitionLeaseCoordinatorTests
{
    #region RebalanceOnceAsync
    [Fact]
    [Trait("Member", "RebalanceOnceAsync")]
    public async Task RebalanceOnceAsyncScaleUpOneToTwoToFourSinksHasZeroOverlapAndFullCoverage()
    {
        FakeTimeProvider timeProvider = new(new DateTimeOffset(2026, 6, 1, 12, 0, 0, TimeSpan.Zero));
        InMemoryClusterLeaseStore store = new();
        using InMemoryEventBus eventBus = new(NullLogger<InMemoryEventBus>.Instance);

        using DynamicPartitionLeaseCoordinator sink0 = CreateCoordinator("sink-0", NodeMode.Sink, store, eventBus, timeProvider);
        List<PartitionOwnershipChangedEventArgs> sink0Events = [];
        sink0.OwnershipChanged += (_, args) => sink0Events.Add(args);

        await sink0.RebalanceOnceAsync(TestContext.Current.CancellationToken);
        _ = sink0.GetOwnedBuckets("sink").Should().HaveCount(256);
        _ = sink0Events.Should().ContainSingle();
        _ = sink0Events[0].AcquiredBuckets.Should().HaveCount(256);
        _ = sink0Events[0].ReleasedBuckets.Should().BeEmpty();

        // Scale up to 2 sinks: sink-1 registers heartbeat, sink-0 surrenders surplus, sink-1 claims them.
        using DynamicPartitionLeaseCoordinator sink1 = CreateCoordinator("sink-1", NodeMode.Sink, store, eventBus, timeProvider);
        await sink1.RebalanceOnceAsync(TestContext.Current.CancellationToken);
        await sink0.RebalanceOnceAsync(TestContext.Current.CancellationToken);
        await sink1.RebalanceOnceAsync(TestContext.Current.CancellationToken);

        IReadOnlyCollection<int> twoNode0 = sink0.GetOwnedBuckets("sink");
        IReadOnlyCollection<int> twoNode1 = sink1.GetOwnedBuckets("sink");
        _ = (twoNode0.Count + twoNode1.Count).Should().Be(256);
        _ = twoNode0.Intersect(twoNode1).Should().BeEmpty();
        _ = twoNode0.Union(twoNode1).Should().HaveCount(256);

        // Scale up to 4 sinks.
        using DynamicPartitionLeaseCoordinator sink2 = CreateCoordinator("sink-2", NodeMode.Sink, store, eventBus, timeProvider);
        using DynamicPartitionLeaseCoordinator sink3 = CreateCoordinator("sink-3", NodeMode.Sink, store, eventBus, timeProvider);
        await sink2.RebalanceOnceAsync(TestContext.Current.CancellationToken);
        await sink3.RebalanceOnceAsync(TestContext.Current.CancellationToken);
        await sink0.RebalanceOnceAsync(TestContext.Current.CancellationToken);
        await sink1.RebalanceOnceAsync(TestContext.Current.CancellationToken);
        await sink2.RebalanceOnceAsync(TestContext.Current.CancellationToken);
        await sink3.RebalanceOnceAsync(TestContext.Current.CancellationToken);

        DynamicPartitionLeaseCoordinator[] all = [sink0, sink1, sink2, sink3];
        HashSet<int> union = [];
        int totalOwned = 0;
        foreach (DynamicPartitionLeaseCoordinator node in all)
        {
            IReadOnlyCollection<int> owned = node.GetOwnedBuckets("sink");
            _ = owned.Should().NotBeEmpty();
            totalOwned += owned.Count;
            foreach (int bucket in owned)
            {
                _ = union.Add(bucket).Should().BeTrue("every bucket must belong to at most one node");
            }
        }

        _ = totalOwned.Should().Be(256);
        _ = union.Should().HaveCount(256);
    }

    [Fact]
    [Trait("Member", "RebalanceOnceAsync")]
    public async Task RebalanceOnceAsyncCrashRecoveryAfterLeaseExpirySurvivingNodeReclaimsWithHigherFencingToken()
    {
        FakeTimeProvider timeProvider = new(new DateTimeOffset(2026, 6, 1, 12, 0, 0, TimeSpan.Zero));
        InMemoryClusterLeaseStore store = new();
        using InMemoryEventBus eventBus = new(NullLogger<InMemoryEventBus>.Instance);

        using DynamicPartitionLeaseCoordinator sink0 = CreateCoordinator("sink-0", NodeMode.Sink, store, eventBus, timeProvider, leaseDurationSeconds: 15);
        using DynamicPartitionLeaseCoordinator sink1 = CreateCoordinator("sink-1", NodeMode.Sink, store, eventBus, timeProvider, leaseDurationSeconds: 15);

        await sink0.RebalanceOnceAsync(TestContext.Current.CancellationToken);
        await sink1.RebalanceOnceAsync(TestContext.Current.CancellationToken);
        await sink0.RebalanceOnceAsync(TestContext.Current.CancellationToken);
        await sink1.RebalanceOnceAsync(TestContext.Current.CancellationToken);

        IReadOnlyList<ClusterPartitionLeaseEntity> beforeCrash = await store.GetPartitionLeasesAsync("sink", TestContext.Current.CancellationToken);
        Dictionary<int, long> crashedTokens = beforeCrash
            .Where(static l => l.OwnerInstanceId == "sink-1")
            .ToDictionary(static l => l.BucketId, static l => l.FencingToken);
        _ = crashedTokens.Should().NotBeEmpty();

        // Simulate sink-1 hard crash: it stops heartbeating while time advances past LeaseDurationSeconds (15s).
        timeProvider.Advance(TimeSpan.FromSeconds(16));

        await sink0.RebalanceOnceAsync(TestContext.Current.CancellationToken);

        _ = sink0.GetOwnedBuckets("sink").Should().HaveCount(256);
        foreach ((int bucketId, long previousToken) in crashedTokens)
        {
            long? newToken = sink0.GetFencingToken("sink", bucketId);
            _ = newToken.Should().NotBeNull();
            _ = newToken!.Value.Should().BeGreaterThan(previousToken);
        }
    }
    #endregion

    #region StoppingAsync
    [Fact]
    [Trait("Member", "StoppingAsync")]
    public async Task StoppingAsyncScaleDownFourToTwoSinksReleasesImmediatelyAndSurvivorsReclaimWithHigherFencingTokens()
    {
        FakeTimeProvider timeProvider = new(new DateTimeOffset(2026, 6, 1, 12, 0, 0, TimeSpan.Zero));
        InMemoryClusterLeaseStore store = new();
        using InMemoryEventBus eventBus = new(NullLogger<InMemoryEventBus>.Instance);

        NodeLifecycleState state0 = new(timeProvider);
        NodeLifecycleState state1 = new(timeProvider);
        NodeLifecycleState state2 = new(timeProvider);
        NodeLifecycleState state3 = new(timeProvider);

        using DynamicPartitionLeaseCoordinator sink0 = CreateCoordinator("sink-0", NodeMode.Sink, store, eventBus, timeProvider, lifecycleState: state0);
        using DynamicPartitionLeaseCoordinator sink1 = CreateCoordinator("sink-1", NodeMode.Sink, store, eventBus, timeProvider, lifecycleState: state1);
        using DynamicPartitionLeaseCoordinator sink2 = CreateCoordinator("sink-2", NodeMode.Sink, store, eventBus, timeProvider, lifecycleState: state2);
        using DynamicPartitionLeaseCoordinator sink3 = CreateCoordinator("sink-3", NodeMode.Sink, store, eventBus, timeProvider, lifecycleState: state3);

        await sink0.RebalanceOnceAsync(TestContext.Current.CancellationToken);
        await sink1.RebalanceOnceAsync(TestContext.Current.CancellationToken);
        await sink2.RebalanceOnceAsync(TestContext.Current.CancellationToken);
        await sink3.RebalanceOnceAsync(TestContext.Current.CancellationToken);
        await sink0.RebalanceOnceAsync(TestContext.Current.CancellationToken);
        await sink1.RebalanceOnceAsync(TestContext.Current.CancellationToken);
        await sink2.RebalanceOnceAsync(TestContext.Current.CancellationToken);
        await sink3.RebalanceOnceAsync(TestContext.Current.CancellationToken);

        IReadOnlyList<ClusterPartitionLeaseEntity> beforeDrain = await store.GetPartitionLeasesAsync("sink", TestContext.Current.CancellationToken);
        Dictionary<int, long> drainedTokens = beforeDrain
            .Where(static l => l.OwnerInstanceId is "sink-2" or "sink-3")
            .ToDictionary(static l => l.BucketId, static l => l.FencingToken);
        _ = drainedTokens.Should().NotBeEmpty();

        await sink2.StoppingAsync(CancellationToken.None);
        await sink3.StoppingAsync(CancellationToken.None);

        _ = state2.IsDraining.Should().BeTrue();
        _ = state3.IsDraining.Should().BeTrue();
        _ = sink2.GetOwnedBuckets("sink").Should().BeEmpty();
        _ = sink3.GetOwnedBuckets("sink").Should().BeEmpty();

        await sink0.RebalanceOnceAsync(TestContext.Current.CancellationToken);
        await sink1.RebalanceOnceAsync(TestContext.Current.CancellationToken);

        IReadOnlyCollection<int> owned0 = sink0.GetOwnedBuckets("sink");
        IReadOnlyCollection<int> owned1 = sink1.GetOwnedBuckets("sink");
        _ = (owned0.Count + owned1.Count).Should().Be(256);
        _ = owned0.Intersect(owned1).Should().BeEmpty();

        foreach ((int bucketId, long previousToken) in drainedTokens)
        {
            long? newToken = sink0.GetFencingToken("sink", bucketId) ?? sink1.GetFencingToken("sink", bucketId);
            _ = newToken.Should().NotBeNull();
            _ = newToken!.Value.Should().BeGreaterThan(previousToken);
        }
    }

    [Fact]
    [Trait("Member", "StoppingAsync")]
    public async Task StoppingAsyncSourceNodeGracefulDrainMarksHandingOffPublishesEventAndReleasesRemaining()
    {
        FakeTimeProvider timeProvider = new(new DateTimeOffset(2026, 6, 1, 12, 0, 0, TimeSpan.Zero));
        InMemoryClusterLeaseStore store = new();
        using InMemoryEventBus eventBus = new(NullLogger<InMemoryEventBus>.Instance);
        NodeLifecycleState sourceState = new(timeProvider);

        List<ClusterPartitionRebalanceEvent> rebalanceEvents = [];
        TaskCompletionSource eventReceived = new(TaskCreationOptions.RunContinuationsAsynchronously);
        using IDisposable sub = eventBus.Subscribe<ClusterPartitionRebalanceEvent>((evt, ct) =>
        {
            rebalanceEvents.Add(evt);
            _ = eventReceived.TrySetResult();
            return ValueTask.CompletedTask;
        });

        using DynamicPartitionLeaseCoordinator source0 = CreateCoordinator(
            "source-0",
            NodeMode.Source,
            store,
            eventBus,
            timeProvider,
            lifecycleState: sourceState,
            sourceHandoffWait: TimeSpan.Zero);

        await source0.RebalanceOnceAsync(TestContext.Current.CancellationToken);
        _ = source0.GetOwnedBuckets("source").Should().HaveCount(256);

        await source0.StoppingAsync(CancellationToken.None);
        await eventReceived.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

        _ = sourceState.IsDraining.Should().BeTrue();
        _ = source0.GetOwnedBuckets("source").Should().BeEmpty();
        _ = rebalanceEvents.Should().ContainSingle(static e => e.Role == "source" && e.Reason == "source_draining" && e.OriginInstanceId == "source-0");

        IReadOnlyList<ClusterPartitionLeaseEntity> leases = await store.GetPartitionLeasesAsync("source", TestContext.Current.CancellationToken);
        _ = leases.Should().OnlyContain(static l => l.OwnerInstanceId == null && !l.IsHandingOff && l.FencingToken == 2);
    }
    #endregion

    #region StartAsync
    /// <summary>
    /// Verifies that constructing, starting, triggering rebalance, and stopping
    /// <see cref="DynamicPartitionLeaseCoordinator"/> succeeds cleanly for non-leased node modes.
    /// </summary>
    /// <param name="mode">The node operational mode under test.</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous test execution.</returns>
    [Theory]
    [InlineData(NodeMode.AllInOne)]
    [InlineData(NodeMode.Web)]
    [InlineData(NodeMode.Hub)]
    [Trait("Member", "StartAsync")]
    public async Task StartAsyncNonLeasedModesConstructStartAndStopCleanly(NodeMode mode)
    {
        FakeTimeProvider timeProvider = new(new DateTimeOffset(2026, 6, 1, 12, 0, 0, TimeSpan.Zero));
        InMemoryClusterLeaseStore store = new();
        using InMemoryEventBus eventBus = new(NullLogger<InMemoryEventBus>.Instance);

        Func<Task> lifecycle = async () =>
        {
            using DynamicPartitionLeaseCoordinator coordinator = CreateCoordinator($"node-{mode}", mode, store, eventBus, timeProvider);
            await coordinator.StartAsync(TestContext.Current.CancellationToken).ConfigureAwait(false);
            await coordinator.TriggerRebalanceAsync(TestContext.Current.CancellationToken).ConfigureAwait(false);
            _ = coordinator.GetOwnedBuckets("source").Should().BeEmpty();
            _ = coordinator.GetOwnedBuckets("sink").Should().BeEmpty();
            await coordinator.StoppingAsync(CancellationToken.None).ConfigureAwait(false);
            await coordinator.StopAsync(CancellationToken.None).ConfigureAwait(false);
        };

        _ = await lifecycle.Should().NotThrowAsync();
    }
    #endregion

    #region StopAsync
    [Fact]
    [Trait("Member", "StopAsync")]
    public async Task StopAsyncConcurrentStopAndDisposeAndRepeatedCallsNeverThrowsObjectDisposedException()
    {
        FakeTimeProvider timeProvider = new(new DateTimeOffset(2026, 6, 1, 12, 0, 0, TimeSpan.Zero));
        InMemoryClusterLeaseStore store = new();
        using InMemoryEventBus eventBus = new(NullLogger<InMemoryEventBus>.Instance);

        using DynamicPartitionLeaseCoordinator coordinator = CreateCoordinator("sink-0", NodeMode.Sink, store, eventBus, timeProvider);
        await coordinator.StartAsync(CancellationToken.None);

        Func<Task> concurrentShutdown = async () =>
        {
            Task stopTask = Task.Run(() => coordinator.StopAsync(CancellationToken.None));
            Task disposeTask = Task.Run(coordinator.Dispose);
            await Task.WhenAll(stopTask, disposeTask).ConfigureAwait(false);
            await coordinator.StopAsync(CancellationToken.None).ConfigureAwait(false);
            coordinator.Dispose();
        };

        _ = await concurrentShutdown.Should().NotThrowAsync();
    }
    #endregion

    #region DefaultWorkspaceShardRouter
    [Fact]
    [Trait("Member", "IsWorkspaceOwnedByCurrentNode")]
    public async Task DefaultWorkspaceShardRouterDynamicVsStaticModeRoutesAccordingly()
    {
        FakeTimeProvider timeProvider = new(new DateTimeOffset(2026, 6, 1, 12, 0, 0, TimeSpan.Zero));
        InMemoryClusterLeaseStore store = new();
        using InMemoryEventBus eventBus = new(NullLogger<InMemoryEventBus>.Instance);

        using DynamicPartitionLeaseCoordinator sink0 = CreateCoordinator("sink-0", NodeMode.Sink, store, eventBus, timeProvider, virtualBucketCount: 64);
        using DynamicPartitionLeaseCoordinator sink1 = CreateCoordinator("sink-1", NodeMode.Sink, store, eventBus, timeProvider, virtualBucketCount: 64);

        await sink0.RebalanceOnceAsync(TestContext.Current.CancellationToken);
        await sink1.RebalanceOnceAsync(TestContext.Current.CancellationToken);
        await sink0.RebalanceOnceAsync(TestContext.Current.CancellationToken);
        await sink1.RebalanceOnceAsync(TestContext.Current.CancellationToken);

        DefaultNodeTopology topology0 = new(new NodeBootstrapOptions
        {
            InstanceId = "sink-0",
            Mode = NodeMode.Sink,
            ShardId = 0,
            TotalShards = 1,
            ShardingMode = ShardAssignmentMode.DynamicLease,
            VirtualBucketCount = 64,
        });
        DefaultNodeTopology topology1 = new(new NodeBootstrapOptions
        {
            InstanceId = "sink-1",
            Mode = NodeMode.Sink,
            ShardId = 0,
            TotalShards = 1,
            ShardingMode = ShardAssignmentMode.DynamicLease,
            VirtualBucketCount = 64,
        });

        DefaultWorkspaceShardRouter router0 = new(topology0, sink0);
        DefaultWorkspaceShardRouter router1 = new(topology1, sink1);

        for (int i = 0; i < 40; i++)
        {
            Guid workspaceId = Guid.NewGuid();
            int shard0 = router0.GetShardForWorkspace(workspaceId);
            int shard1 = router1.GetShardForWorkspace(workspaceId);
            _ = shard0.Should().Be(shard1);
            _ = shard0.Should().BeInRange(0, 63);
            _ = (router0.IsWorkspaceOwnedByCurrentNode(workspaceId) ^ router1.IsWorkspaceOwnedByCurrentNode(workspaceId)).Should().BeTrue();
        }

        // Static mode ignores dynamic lease ownership and falls back to TotalShards/ShardId.
        DefaultNodeTopology staticTopology = new(new NodeBootstrapOptions
        {
            InstanceId = "sink-0",
            Mode = NodeMode.Sink,
            ShardId = 1,
            TotalShards = 3,
            ShardingMode = ShardAssignmentMode.Static,
        });
        DefaultWorkspaceShardRouter staticRouter = new(staticTopology);
        Guid sampleWorkspace = Guid.Parse("aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee");
        int expectedStaticShard = DefaultWorkspaceShardRouter.ComputeShardForWorkspace(sampleWorkspace, 3);
        _ = staticRouter.GetShardForWorkspace(sampleWorkspace).Should().Be(expectedStaticShard);
        _ = staticRouter.IsWorkspaceOwnedByCurrentNode(sampleWorkspace).Should().Be(expectedStaticShard == 1);
    }
    #endregion

    #region ClusterEventSerializer
    [Fact]
    [Trait("Member", "Serialize")]
    public void ClusterEventSerializerClusterPartitionRebalanceEventRoundTripsWithBroadcastAll()
    {
        ClusterPartitionRebalanceEvent evt = new(
            "sink",
            "sink_draining",
            "sink-2",
            new DateTimeOffset(2026, 6, 1, 12, 30, 0, TimeSpan.Zero));

        _ = ClusterEventSerializer.IsAllowedEventType(typeof(ClusterPartitionRebalanceEvent)).Should().BeTrue();
        _ = ClusterEventSerializer.GetRoutingTarget<ClusterPartitionRebalanceEvent>().Should().Be(ClusterRoutingTarget.BroadcastAll);

        ClusterEventEnvelope envelope = ClusterEventSerializer.Serialize(evt, "sink-2", evt.TriggeredAtUtc);
        object deserialized = ClusterEventSerializer.Deserialize(envelope);
        _ = deserialized.Should().Be(evt);
    }
    #endregion

    #region StaticHeartbeatAndLoadScore
    [Fact]
    [Trait("Member", "StartAsync")]
    public async Task StartAsyncStaticMultiShardSourceHeartbeatsWithLoadScore()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        DateTimeOffset now = new(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);
        FakeTimeProvider timeProvider = new(now);
        InMemoryClusterLeaseStore store = new();
        BootstrapOptions bootstrapOptions = new()
        {
            Node = new NodeBootstrapOptions
            {
                InstanceId = "source-static-0",
                Mode = NodeMode.Source,
                ShardId = 0,
                TotalShards = 2,
                ShardingMode = ShardAssignmentMode.Static,
                LeaseDurationSeconds = 15,
                LeaseRenewIntervalSeconds = 60,
            },
        };

        DefaultNodeTopology topology = new(bootstrapOptions.Node);
        using DynamicPartitionLeaseCoordinator coordinator = new(
            store,
            topology,
            new NodeLifecycleState(timeProvider),
            Options.Create(bootstrapOptions),
            eventBus: null,
            timeProvider,
            logger: null,
            loadScoreProvider: new FixedLoadScoreProvider(4.5d));

        await coordinator.StartAsync(ct);
        try
        {
            IReadOnlyList<ClusterNodeEntity> nodes = await store.GetActiveNodesAsync(now.AddSeconds(-15), NodeMode.Source, cancellationToken: ct);
            ClusterNodeEntity node = nodes.Should().ContainSingle().Subject;
            _ = node.InstanceId.Should().Be("source-static-0");
            _ = node.LoadScore.Should().BeApproximately(4.5d, 0.0001d);
        }
        finally
        {
            await coordinator.StopAsync(ct);
        }
    }

    /// <summary>
    /// Verifies that a singleton <see cref="IPlatformShardParticipant"/> injecting <see cref="IPartitionLeaseCoordinator"/>
    /// and <see cref="IWorkspaceShardRouter"/> resolves without a DI cycle and participates in lazy reconciliation.
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous test execution.</returns>
    [Fact]
    [Trait("Member", "PlatformShardCoordinatorHostedService")]
    public async Task AddStreamActionsCoreWhenShardParticipantDependsOnLeaseCoordinatorAndRouterResolvesWithoutCycle()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        IConfiguration configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Bootstrap:Node:InstanceId"] = "source-di-cycle-test",
                ["Bootstrap:Node:Mode"] = nameof(NodeMode.Source),
                ["Bootstrap:Node:ShardingMode"] = nameof(ShardAssignmentMode.DynamicLease),
            })
            .Build();

        ServiceCollection services = new();
        _ = services.AddLogging();
        _ = services.AddStreamActionsCore(configuration);
        _ = services.AddSingleton<IPlatformShardParticipant, CyclicShardParticipantStub>();

        using ServiceProvider provider = services.BuildServiceProvider(new ServiceProviderOptions
        {
            ValidateScopes = true,
        });

        IPartitionLeaseCoordinator leaseCoordinator = provider.GetRequiredService<IPartitionLeaseCoordinator>();
        PlatformShardCoordinatorHostedService shardCoordinator = provider.GetRequiredService<PlatformShardCoordinatorHostedService>();
        CyclicShardParticipantStub participant = provider.GetServices<IPlatformShardParticipant>()
            .OfType<CyclicShardParticipantStub>()
            .Should()
            .ContainSingle()
            .Subject;

        _ = participant.LeaseCoordinator.Should().BeSameAs(leaseCoordinator);
        _ = participant.ShardRouter.Should().NotBeNull();

        await shardCoordinator.ReconcileOnceAsync(ct);
        double score = await shardCoordinator.GetCurrentLoadScoreAsync(ct);

        _ = participant.ReconcileCalls.Should().Be(1);
        _ = score.Should().BeApproximately(3.25d, 0.0001d);
    }
    #endregion

    /// <summary>
    /// Shard participant stub intentionally depending on <see cref="IPartitionLeaseCoordinator"/> and <see cref="IWorkspaceShardRouter"/>
    /// to guard against singleton constructor cycles.
    /// </summary>
    /// <param name="leaseCoordinator">The partition lease coordinator.</param>
    /// <param name="shardRouter">The workspace shard router.</param>
    [SuppressMessage("Performance", "CA1812:Avoid uninstantiated internal classes", Justification = "Activated by dependency injection to verify cycle-free singleton resolution.")]
    private sealed class CyclicShardParticipantStub(
        IPartitionLeaseCoordinator leaseCoordinator,
        IWorkspaceShardRouter shardRouter) : IPlatformShardParticipant
    {
        /// <inheritdoc/>
        public string PlatformId => "stub";

        /// <summary>
        /// Gets the injected <see cref="IPartitionLeaseCoordinator"/>.
        /// </summary>
        public IPartitionLeaseCoordinator LeaseCoordinator { get; } = leaseCoordinator;

        /// <summary>
        /// Gets the injected <see cref="IWorkspaceShardRouter"/>.
        /// </summary>
        public IWorkspaceShardRouter ShardRouter { get; } = shardRouter;

        /// <summary>
        /// Gets the number of times <see cref="ReconcileShardsAsync"/> was invoked.
        /// </summary>
        public int ReconcileCalls { get; private set; }

        public bool SupportsDynamicShardScaling => throw new NotImplementedException();

        /// <inheritdoc/>
        public ValueTask<double> GetCurrentLoadScoreAsync(CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(3.25d);

        /// <inheritdoc/>
        public ValueTask ReconcileShardsAsync(PlatformShardReconcileContext context, CancellationToken cancellationToken = default)
        {
            this.ReconcileCalls++;
            return ValueTask.CompletedTask;
        }

        /// <inheritdoc/>
        public ValueTask PrepareForDrainAsync(CancellationToken cancellationToken = default) =>
            ValueTask.CompletedTask;
    }

    /// <summary>
    /// Fixed <see cref="INodeLoadScoreProvider"/> stub for heartbeat load score verification.
    /// </summary>
    /// <param name="score">The fixed load score to return.</param>
    private sealed class FixedLoadScoreProvider(double score) : INodeLoadScoreProvider
    {
        /// <inheritdoc/>
        public ValueTask<double> GetCurrentLoadScoreAsync(CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(score);
    }

    /// <summary>
    /// Creates a configured <see cref="DynamicPartitionLeaseCoordinator"/> for testing.
    /// </summary>
    private static DynamicPartitionLeaseCoordinator CreateCoordinator(
        string instanceId,
        NodeMode mode,
        IClusterLeaseStore store,
        IEventBus eventBus,
        FakeTimeProvider timeProvider,
        NodeLifecycleState? lifecycleState = null,
        int virtualBucketCount = 256,
        int leaseDurationSeconds = 15,
        TimeSpan? sourceHandoffWait = null)
    {
        BootstrapOptions bootstrapOptions = new()
        {
            Node = new NodeBootstrapOptions
            {
                InstanceId = instanceId,
                Mode = mode,
                ShardingMode = ShardAssignmentMode.DynamicLease,
                VirtualBucketCount = virtualBucketCount,
                LeaseDurationSeconds = leaseDurationSeconds,
                LeaseRenewIntervalSeconds = 5,
                GracefulDrainTimeoutSeconds = 30,
            },
        };

        DefaultNodeTopology topology = new(bootstrapOptions.Node);
        return new DynamicPartitionLeaseCoordinator(
            store,
            topology,
            lifecycleState ?? new NodeLifecycleState(timeProvider),
            Options.Create(bootstrapOptions),
            eventBus,
            timeProvider,
            logger: null,
            sourceHandoffWait: sourceHandoffWait);
    }
}
