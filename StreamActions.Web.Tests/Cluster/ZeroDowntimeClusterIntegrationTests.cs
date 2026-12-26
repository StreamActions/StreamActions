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
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http.Connections.Client;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Caching.Hybrid;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using StreamActions.Core.Messaging;
using StreamActions.Core.Plugins;
using StreamActions.Daemon;
using StreamActions.Web.Cluster;
using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using Xunit;
using XunitTestContext = Xunit.TestContext;

namespace StreamActions.Web.Tests.Cluster;

/// <summary>
/// Multi-host <see cref="WebApplicationFactory{TEntryPoint}"/> integration tests proving zero-downtime
/// multi-Hub mesh relay, dynamic <see cref="NodeMode.Sink"/> lease autoscaling, readiness drain probing,
/// and Prometheus <c>/metrics</c> exposition.
/// </summary>
[Collection("SentrySdk")]
public sealed class ZeroDowntimeClusterIntegrationTests
{
    /// <summary>
    /// Valid 256-bit+ shared secret used for cluster SignalR authentication across test hosts.
    /// </summary>
    private const string _validClusterSecret = "cluster-shared-secret-256-bit-minimum-key-0123456789abcdef";

    #region MultiReplicaHubMesh

    /// <summary>
    /// Verifies that two Hub replicas connected over <see cref="SignalRClusterHubMeshBackplane"/> relay
    /// inbound chat, outbound chat, and <see cref="HybridCache"/> invalidation across Hubs with zero duplicates,
    /// and that draining Hub v1 flips <c>/readyz</c> to <c>503</c> while Hub v2 stays <c>200</c>.
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous test execution.</returns>
    [Fact]
    [Trait("Member", "SignalRClusterHubMeshBackplane")]
    public async Task MultiReplicaHubMesh_RelaysAcrossHubV1AndHubV2AndFlipsReadinessOnDrain()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        using TempDaemonDirectories hub1Dirs = new();
        using TempDaemonDirectories hub2Dirs = new();
        using TempDaemonDirectories sourceDirs = new();
        using TempDaemonDirectories sinkDirs = new();
        using TempDaemonDirectories web1Dirs = new();

        MultiPeerTestServerConfigurator peerRouter = new();
        DaemonClusterFactory hub1Factory = new(
            hub1Dirs,
            NodeMode.Hub,
            instanceId: "hub-v1",
            clusterSecret: _validClusterSecret,
            hubPeerUrl: "http://hub-v1.local",
            peerHubUrls: "http://hub-v2.local",
            connectionConfigurator: peerRouter);
        DaemonClusterFactory? hub2Factory = null;
        DaemonClusterFactory? source0Factory = null;
        DaemonClusterFactory? sink0Factory = null;
        DaemonClusterFactory? web1Factory = null;

        try
        {
            using HttpClient hub1Client = hub1Factory.CreateClient();
            peerRouter.RegisterServer("hub-v1.local", hub1Factory.Server);

            hub2Factory = new DaemonClusterFactory(
                hub2Dirs,
                NodeMode.Hub,
                instanceId: "hub-v2",
                clusterSecret: _validClusterSecret,
                hubPeerUrl: "http://hub-v2.local",
                peerHubUrls: "http://hub-v1.local",
                connectionConfigurator: peerRouter);
            using HttpClient hub2Client = hub2Factory.CreateClient();
            peerRouter.RegisterServer("hub-v2.local", hub2Factory.Server);

            SignalRClusterHubMeshBackplane hub1Backplane = hub1Factory.Services.GetRequiredService<SignalRClusterHubMeshBackplane>();
            SignalRClusterHubMeshBackplane hub2Backplane = hub2Factory.Services.GetRequiredService<SignalRClusterHubMeshBackplane>();
            await hub1Backplane.RefreshPeerHubsAsync(ct);
            await hub2Backplane.RefreshPeerHubsAsync(ct);

            _ = hub1Backplane.ConnectedPeerHubCount.Should().BeGreaterThanOrEqualTo(1);
            _ = hub2Backplane.ConnectedPeerHubCount.Should().BeGreaterThanOrEqualTo(1);

            source0Factory = new DaemonClusterFactory(
                sourceDirs,
                NodeMode.Source,
                instanceId: "source-0",
                shardId: 0,
                totalShards: 1,
                backplaneUrl: "http://hub-v1.local",
                clusterSecret: _validClusterSecret,
                connectionConfigurator: new TestServerClusterConnectionConfigurator(hub1Factory.Server));
            _ = source0Factory.CreateClient();

            sink0Factory = new DaemonClusterFactory(
                sinkDirs,
                NodeMode.Sink,
                instanceId: "sink-0",
                shardId: 0,
                totalShards: 1,
                backplaneUrl: "http://hub-v2.local",
                clusterSecret: _validClusterSecret,
                connectionConfigurator: new TestServerClusterConnectionConfigurator(hub2Factory.Server));
            _ = sink0Factory.CreateClient();

            web1Factory = new DaemonClusterFactory(
                web1Dirs,
                NodeMode.Web,
                instanceId: "web-1",
                backplaneUrl: "http://hub-v2.local",
                clusterSecret: _validClusterSecret,
                connectionConfigurator: new TestServerClusterConnectionConfigurator(hub2Factory.Server));
            _ = web1Factory.CreateClient();

            IEventBus sourceBus = source0Factory.Services.GetRequiredService<IEventBus>();
            IEventBus sinkBus = sink0Factory.Services.GetRequiredService<IEventBus>();
            IEventBus web1Bus = web1Factory.Services.GetRequiredService<IEventBus>();

            Guid workspaceId = Guid.NewGuid();

            ConcurrentQueue<ClusterInboundChatMessageEvent> sinkInboundReceived = new();
            TaskCompletionSource sinkInboundSignal = new(TaskCreationOptions.RunContinuationsAsynchronously);
            using IDisposable sinkInboundSub = sinkBus.Subscribe<ClusterInboundChatMessageEvent>((evt, token) =>
            {
                if (evt.WorkspaceId == workspaceId)
                {
                    sinkInboundReceived.Enqueue(evt);
                    _ = sinkInboundSignal.TrySetResult();
                }

                return ValueTask.CompletedTask;
            });

            TaskCompletionSource<ClusterOutboundChatDispatchEvent> sourceOutboundSignal = new(TaskCreationOptions.RunContinuationsAsynchronously);
            using IDisposable sourceOutboundSub = sourceBus.Subscribe<ClusterOutboundChatDispatchEvent>((evt, token) =>
            {
                if (evt.Message.WorkspaceId == workspaceId)
                {
                    _ = sourceOutboundSignal.TrySetResult(evt);
                }

                return ValueTask.CompletedTask;
            });

            IChatMessagePipeline sourcePipeline = source0Factory.Services.GetRequiredService<IChatMessagePipeline>();
            _ = await sourcePipeline.ProcessChatMessageAsync(
                CreateInboundChatMessage(workspaceId, "mesh-msg-1", "!hello"),
                cancellationToken: ct);

            await sinkInboundSignal.Task.WaitAsync(TimeSpan.FromSeconds(15), ct);

            IOutboundChatDispatcher sinkOutbound = sink0Factory.Services.GetRequiredService<IOutboundChatDispatcher>();
            await sinkOutbound.EnqueueAsync(
                new OutboundChatMessage(workspaceId, "twitch", "ch-1", "Mesh reply!", OutboundChatPriority.CommandReply),
                ct);

            ClusterOutboundChatDispatchEvent outbound = await sourceOutboundSignal.Task.WaitAsync(TimeSpan.FromSeconds(15), ct);
            _ = outbound.Message.Message.Should().Be("Mesh reply!");
            _ = outbound.OriginInstanceId.Should().Be("sink-0");

            // Seed L1 HybridCache on Web 1, then invalidate the tag from Sink 0 across Hub v2.
            HybridCache web1Cache = web1Factory.Services.GetRequiredService<HybridCache>();
            IClusterCacheInvalidator sinkInvalidator = sink0Factory.Services.GetRequiredService<IClusterCacheInvalidator>();
            string cacheKey = $"mesh-cache:{workspaceId:N}";
            string cacheTag = $"workspace:{workspaceId:N}:mesh";
            int web1FactoryCalls = 0;

            string initialWeb1 = await web1Cache.GetOrCreateAsync(
                cacheKey,
                _ =>
                {
                    web1FactoryCalls++;
                    return ValueTask.FromResult("v1");
                },
                tags: [cacheTag],
                cancellationToken: ct);
            _ = initialWeb1.Should().Be("v1");
            _ = web1FactoryCalls.Should().Be(1);

            // Second read hits L1 cache with zero factory execution.
            _ = await web1Cache.GetOrCreateAsync(
                cacheKey,
                _ =>
                {
                    web1FactoryCalls++;
                    return ValueTask.FromResult("v2");
                },
                tags: [cacheTag],
                cancellationToken: ct);
            _ = web1FactoryCalls.Should().Be(1);

            TaskCompletionSource web1Invalidated = new(TaskCreationOptions.RunContinuationsAsynchronously);
            using IDisposable web1CacheSub = web1Bus.Subscribe<CacheTagInvalidatedEvent>((evt, token) =>
            {
                if (string.Equals(evt.Tag, cacheTag, StringComparison.Ordinal))
                {
                    _ = web1Invalidated.TrySetResult();
                }

                return ValueTask.CompletedTask;
            });

            await sinkInvalidator.InvalidateTagAsync(cacheTag, ct);
            await web1Invalidated.Task.WaitAsync(TimeSpan.FromSeconds(10), ct);

            string refreshedWeb1 = string.Empty;
            await WaitUntilAsync(
                async () =>
                {
                    refreshedWeb1 = await web1Cache.GetOrCreateAsync(
                        cacheKey,
                        _ =>
                        {
                            web1FactoryCalls++;
                            return ValueTask.FromResult("v2");
                        },
                        tags: [cacheTag],
                        cancellationToken: ct).ConfigureAwait(false);
                    return string.Equals(refreshedWeb1, "v2", StringComparison.Ordinal);
                },
                TimeSpan.FromSeconds(10),
                ct);

            _ = refreshedWeb1.Should().Be("v2");
            _ = web1FactoryCalls.Should().Be(2);
            _ = sinkInboundReceived.Should().ContainSingle(e => e.WorkspaceId == workspaceId && e.MessageId == "mesh-msg-1");

            // Drain Hub v1 -> /readyz must report 503 while Hub v2 stays 200.
            INodeLifecycleState hub1Lifecycle = hub1Factory.Services.GetRequiredService<INodeLifecycleState>();
            hub1Lifecycle.MarkDraining();

            HttpResponseMessage hub1Ready = await hub1Client.GetAsync(new Uri("/readyz", UriKind.Relative), ct);
            HttpResponseMessage hub2Ready = await hub2Client.GetAsync(new Uri("/readyz", UriKind.Relative), ct);
            _ = hub1Ready.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);
            _ = hub2Ready.StatusCode.Should().Be(HttpStatusCode.OK);
        }
        finally
        {
            await DisposeClusterFactoriesAsync(
                CancellationToken.None,
                web1Factory,
                sink0Factory,
                source0Factory,
                hub2Factory,
                hub1Factory);
        }
    }

    #endregion

    #region DynamicSinkAutoscaling

    /// <summary>
    /// Verifies dynamic virtual bucket partitioning during <see cref="NodeMode.Sink"/> scale-up and graceful scale-down,
    /// ensuring strict bucket ownership routing with zero cross-shard duplicate execution.
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous test execution.</returns>
    [Fact]
    [Trait("Member", "DynamicPartitionLeaseCoordinator")]
    public async Task DynamicSinkAutoscaling_ScaleUpAndGracefulScaleDown_RoutesStrictlyToBucketOwnerWithZeroDuplicates()
    {
        const int virtualBuckets = 16;
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        using TempDaemonDirectories sharedDbDirs = new();
        _ = Directory.CreateDirectory(sharedDbDirs.DataDir);
        string sharedConnectionString = $"Data Source={Path.Combine(sharedDbDirs.DataDir, "shared-cluster.db")}";

        using TempDaemonDirectories hubDirs = new();
        using TempDaemonDirectories sourceDirs = new();
        using TempDaemonDirectories sinkADirs = new();
        using TempDaemonDirectories sinkBDirs = new();

        DaemonClusterFactory hubFactory = new(
            hubDirs,
            NodeMode.Hub,
            instanceId: "hub-dyn",
            clusterSecret: _validClusterSecret,
            shardingMode: ShardAssignmentMode.DynamicLease,
            virtualBucketCount: virtualBuckets,
            databaseConnectionString: sharedConnectionString);

        DaemonClusterFactory? source0Factory = null;
        DaemonClusterFactory? sinkAFactory = null;
        DaemonClusterFactory? sinkBFactory = null;

        try
        {
            _ = hubFactory.CreateClient();
            ClusterNodeRegistry hubRegistry = hubFactory.Services.GetRequiredService<ClusterNodeRegistry>();
            IClusterHubConnectionConfigurator hubConfigurator = new TestServerClusterConnectionConfigurator(hubFactory.Server);

            source0Factory = new DaemonClusterFactory(
                sourceDirs,
                NodeMode.Source,
                instanceId: "source-dyn-0",
                backplaneUrl: "http://localhost",
                clusterSecret: _validClusterSecret,
                shardingMode: ShardAssignmentMode.DynamicLease,
                virtualBucketCount: virtualBuckets,
                databaseConnectionString: sharedConnectionString,
                connectionConfigurator: hubConfigurator);

            sinkAFactory = new DaemonClusterFactory(
                sinkADirs,
                NodeMode.Sink,
                instanceId: "sink-a",
                backplaneUrl: "http://localhost",
                clusterSecret: _validClusterSecret,
                shardingMode: ShardAssignmentMode.DynamicLease,
                virtualBucketCount: virtualBuckets,
                databaseConnectionString: sharedConnectionString,
                connectionConfigurator: hubConfigurator);

            _ = source0Factory.CreateClient();
            _ = sinkAFactory.CreateClient();

            IPartitionLeaseCoordinator sinkACoordinator = sinkAFactory.Services.GetRequiredService<IPartitionLeaseCoordinator>();
            _ = sinkACoordinator.GetOwnedBuckets("sink").Should().HaveCount(virtualBuckets);

            // Boot Sink B sharing the same SQLite DB & Hub, then rebalance both Sinks.
            sinkBFactory = new DaemonClusterFactory(
                sinkBDirs,
                NodeMode.Sink,
                instanceId: "sink-b",
                backplaneUrl: "http://localhost",
                clusterSecret: _validClusterSecret,
                shardingMode: ShardAssignmentMode.DynamicLease,
                virtualBucketCount: virtualBuckets,
                databaseConnectionString: sharedConnectionString,
                connectionConfigurator: hubConfigurator);

            _ = sinkBFactory.CreateClient();
            IPartitionLeaseCoordinator sinkBCoordinator = sinkBFactory.Services.GetRequiredService<IPartitionLeaseCoordinator>();

            await sinkACoordinator.TriggerRebalanceAsync(ct);
            await sinkBCoordinator.TriggerRebalanceAsync(ct);

            IReadOnlyCollection<int> ownedByA = sinkACoordinator.GetOwnedBuckets("sink");
            IReadOnlyCollection<int> ownedByB = sinkBCoordinator.GetOwnedBuckets("sink");
            _ = ownedByA.Should().NotBeEmpty();
            _ = ownedByB.Should().NotBeEmpty();
            _ = ownedByA.Intersect(ownedByB).Should().BeEmpty();
            _ = ownedByA.Union(ownedByB).Should().HaveCount(virtualBuckets);

            // Wait deterministically for Hub's ClusterNodeRegistry to reflect the updated OwnedBuckets for both Sinks.
            await WaitUntilAsync(
                () =>
                {
                    IReadOnlyList<ClusterNodeRegistration> peers = hubRegistry.GetConnectedPeerSnapshot();
                    ClusterNodeRegistration? regA = peers.FirstOrDefault(static p => p.InstanceId == "sink-a");
                    ClusterNodeRegistration? regB = peers.FirstOrDefault(static p => p.InstanceId == "sink-b");
                    return new ValueTask<bool>(
                        regA?.OwnedBuckets is not null
                        && regB?.OwnedBuckets is not null
                        && regA.OwnedBuckets.Order().SequenceEqual(ownedByA.Order())
                        && regB.OwnedBuckets.Order().SequenceEqual(ownedByB.Order()));
                },
                TimeSpan.FromSeconds(10),
                ct);

            Guid wsA = FindWorkspaceForBuckets(ownedByA, virtualBuckets);
            Guid wsB = FindWorkspaceForBuckets(ownedByB, virtualBuckets);

            IEventBus sinkABus = sinkAFactory.Services.GetRequiredService<IEventBus>();
            IEventBus sinkBBus = sinkBFactory.Services.GetRequiredService<IEventBus>();

            ConcurrentQueue<ClusterInboundChatMessageEvent> sinkAReceived = new();
            ConcurrentQueue<ClusterInboundChatMessageEvent> sinkBReceived = new();
            TaskCompletionSource sinkAFirstSignal = new(TaskCreationOptions.RunContinuationsAsynchronously);
            TaskCompletionSource sinkBSignal = new(TaskCreationOptions.RunContinuationsAsynchronously);
            TaskCompletionSource sinkASecondSignal = new(TaskCreationOptions.RunContinuationsAsynchronously);
            TaskCompletionSource sinkAReclaimedWsBSignal = new(TaskCreationOptions.RunContinuationsAsynchronously);

            using IDisposable subSinkA = sinkABus.Subscribe<ClusterInboundChatMessageEvent>((evt, token) =>
            {
                sinkAReceived.Enqueue(evt);
                if (evt.WorkspaceId == wsA && string.Equals(evt.MessageId, "msg-wsA-1", StringComparison.Ordinal))
                {
                    _ = sinkAFirstSignal.TrySetResult();
                }
                else if (evt.WorkspaceId == wsA && string.Equals(evt.MessageId, "msg-wsA-2", StringComparison.Ordinal))
                {
                    _ = sinkASecondSignal.TrySetResult();
                }
                else if (evt.WorkspaceId == wsB && string.Equals(evt.MessageId, "msg-wsB-reclaimed", StringComparison.Ordinal))
                {
                    _ = sinkAReclaimedWsBSignal.TrySetResult();
                }

                return ValueTask.CompletedTask;
            });

            using IDisposable subSinkB = sinkBBus.Subscribe<ClusterInboundChatMessageEvent>((evt, token) =>
            {
                sinkBReceived.Enqueue(evt);
                if (evt.WorkspaceId == wsB && string.Equals(evt.MessageId, "msg-wsB-1", StringComparison.Ordinal))
                {
                    _ = sinkBSignal.TrySetResult();
                }

                return ValueTask.CompletedTask;
            });

            IChatMessagePipeline sourcePipeline = source0Factory.Services.GetRequiredService<IChatMessagePipeline>();
            _ = await sourcePipeline.ProcessChatMessageAsync(CreateInboundChatMessage(wsA, "msg-wsA-1", "!a1"), cancellationToken: ct);
            _ = await sourcePipeline.ProcessChatMessageAsync(CreateInboundChatMessage(wsB, "msg-wsB-1", "!b1"), cancellationToken: ct);
            // Send a follow-up message to wsA after wsB so FIFO Hub->Sink delivery guarantees any erroneous wsB delivery to Sink A has arrived.
            _ = await sourcePipeline.ProcessChatMessageAsync(CreateInboundChatMessage(wsA, "msg-wsA-2", "!a2"), cancellationToken: ct);

            await Task.WhenAll(
                sinkAFirstSignal.Task.WaitAsync(TimeSpan.FromSeconds(15), ct),
                sinkBSignal.Task.WaitAsync(TimeSpan.FromSeconds(15), ct),
                sinkASecondSignal.Task.WaitAsync(TimeSpan.FromSeconds(15), ct));

            _ = sinkAReceived.Should().ContainSingle(e => e.MessageId == "msg-wsA-1")
                .And.ContainSingle(e => e.MessageId == "msg-wsA-2")
                .And.NotContain(e => e.WorkspaceId == wsB);
            _ = sinkBReceived.Should().ContainSingle(e => e.MessageId == "msg-wsB-1")
                .And.NotContain(e => e.WorkspaceId == wsA);

            // Gracefully stop Sink B (StoppingAsync releases its leases), then rebalance Sink A to reclaim 16/16 buckets.
            await DisposeClusterFactoriesAsync(CancellationToken.None, sinkBFactory);
            sinkBFactory = null;

            await sinkACoordinator.TriggerRebalanceAsync(ct);
            IReadOnlyCollection<int> reclaimedByA = sinkACoordinator.GetOwnedBuckets("sink");
            _ = reclaimedByA.Should().HaveCount(virtualBuckets);

            await WaitUntilAsync(
                () =>
                {
                    IReadOnlyList<ClusterNodeRegistration> peers = hubRegistry.GetConnectedPeerSnapshot();
                    ClusterNodeRegistration? regA = peers.FirstOrDefault(static p => p.InstanceId == "sink-a");
                    bool sinkBGone = peers.All(static p => !string.Equals(p.InstanceId, "sink-b", StringComparison.Ordinal));
                    return new ValueTask<bool>(
                        sinkBGone
                        && regA?.OwnedBuckets is not null
                        && regA.OwnedBuckets.Count == virtualBuckets);
                },
                TimeSpan.FromSeconds(10),
                ct);

            _ = await sourcePipeline.ProcessChatMessageAsync(
                CreateInboundChatMessage(wsB, "msg-wsB-reclaimed", "!b-reclaimed"),
                cancellationToken: ct);
            await sinkAReclaimedWsBSignal.Task.WaitAsync(TimeSpan.FromSeconds(15), ct);
            _ = sinkAReceived.Should().ContainSingle(e => e.WorkspaceId == wsB && e.MessageId == "msg-wsB-reclaimed");
        }
        finally
        {
            await DisposeClusterFactoriesAsync(CancellationToken.None, sinkBFactory, sinkAFactory, source0Factory, hubFactory);
        }
    }

    #endregion

    #region MetricsAndReadiness

    /// <summary>
    /// Verifies that <c>GET /readyz</c> flips from <c>200 OK</c> to <c>503 Service Unavailable</c> on drain
    /// and that <c>GET /metrics</c> exposes Prometheus <c>0.0.4</c> cluster and runtime gauges.
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous test execution.</returns>
    [Fact]
    [Trait("Member", "ClusterMetricsEndpointExtensions")]
    public async Task MetricsAndReadinessEndpoints_ExposePrometheusGaugesAndReflectDrainState()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        using TempDaemonDirectories sinkDirs = new();

        using DaemonClusterFactory sinkHubFactory = new(
            sinkDirs,
            NodeMode.Sink,
            instanceId: "sink-metrics",
            hostClusterHub: true,
            clusterSecret: _validClusterSecret,
            shardingMode: ShardAssignmentMode.DynamicLease,
            virtualBucketCount: 16);

        try
        {
            using HttpClient client = sinkHubFactory.CreateClient();

            HttpResponseMessage readyBeforeDrain = await client.GetAsync(new Uri("/readyz", UriKind.Relative), ct);
            _ = readyBeforeDrain.StatusCode.Should().Be(HttpStatusCode.OK);

            HttpResponseMessage metricsBeforeDrain = await client.GetAsync(new Uri("/metrics", UriKind.Relative), ct);
            _ = metricsBeforeDrain.StatusCode.Should().Be(HttpStatusCode.OK);
            _ = metricsBeforeDrain.Content.Headers.ContentType?.ToString().Should().StartWith("text/plain; version=0.0.4");
            string initialMetricsBody = await metricsBeforeDrain.Content.ReadAsStringAsync(ct);
            _ = initialMetricsBody.Should().Contain("streamactions_node_draining 0");

            INodeLifecycleState lifecycleState = sinkHubFactory.Services.GetRequiredService<INodeLifecycleState>();
            lifecycleState.MarkDraining();

            HttpResponseMessage readyAfterDrain = await client.GetAsync(new Uri("/readyz", UriKind.Relative), ct);
            _ = readyAfterDrain.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);

            HttpResponseMessage metricsAfterDrain = await client.GetAsync(new Uri("/metrics", UriKind.Relative), ct);
            _ = metricsAfterDrain.StatusCode.Should().Be(HttpStatusCode.OK);
            _ = metricsAfterDrain.Content.Headers.ContentType?.ToString().Should().StartWith("text/plain; version=0.0.4");
            string drainedMetricsBody = await metricsAfterDrain.Content.ReadAsStringAsync(ct);

            _ = drainedMetricsBody.Should().Contain("streamactions_node_draining 1")
                .And.Contain("streamactions_cluster_owned_buckets{role=\"sink\"} 16")
                .And.Contain("streamactions_cluster_hub_connections")
                .And.Contain("streamactions_cluster_peer_hubs_connected")
                .And.Contain("streamactions_process_working_set_bytes")
                .And.Contain("streamactions_gc_heap_bytes");
        }
        finally
        {
            await DisposeClusterFactoriesAsync(CancellationToken.None, sinkHubFactory);
        }
    }

    #endregion

    /// <summary>
    /// Finds a deterministic workspace <see cref="Guid"/> whose dynamic virtual bucket belongs to <paramref name="ownedBuckets"/>.
    /// </summary>
    /// <param name="ownedBuckets">The set of owned virtual bucket identifiers.</param>
    /// <param name="virtualBucketCount">The total virtual bucket count.</param>
    /// <returns>A workspace <see cref="Guid"/> hashing into <paramref name="ownedBuckets"/>.</returns>
    private static Guid FindWorkspaceForBuckets(IReadOnlyCollection<int> ownedBuckets, int virtualBucketCount)
    {
        for (int i = 1; i < 10_000; i++)
        {
            Guid candidate = new(i, 0, 0, 0, 0, 0, 0, 0, 0, 0, 1);
            int bucket = DefaultWorkspaceShardRouter.ComputeShardForWorkspace(candidate, virtualBucketCount);
            if (ownedBuckets.Contains(bucket))
            {
                return candidate;
            }
        }

        throw new InvalidOperationException("Could not locate a workspace GUID matching the target owned buckets.");
    }

    /// <summary>
    /// Creates a sample inbound <see cref="ChatMessage"/> for routing tests.
    /// </summary>
    /// <param name="workspaceId">The target workspace identifier.</param>
    /// <param name="messageId">The unique message identifier.</param>
    /// <param name="rawText">The raw message text.</param>
    /// <returns>A populated <see cref="ChatMessage"/> instance.</returns>
    private static ChatMessage CreateInboundChatMessage(Guid workspaceId, string messageId, string rawText) =>
        new(
            workspaceId,
            "twitch",
            messageId,
            new ChatUser("twitch", "user-1", "viewer1", "Viewer1", PlatformUserDesignations.Subscriber),
            new ChatChannel(workspaceId, "twitch", "ch-1", "broadcaster"),
            rawText,
            DateTimeOffset.UtcNow);

    /// <summary>
    /// Polls <paramref name="condition"/> until it returns <see langword="true"/> or <paramref name="timeout"/> expires.
    /// </summary>
    /// <param name="condition">The asynchronous predicate to evaluate.</param>
    /// <param name="timeout">The maximum wait duration.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="Task"/> completing once <paramref name="condition"/> becomes <see langword="true"/>.</returns>
    /// <exception cref="TimeoutException">Thrown when <paramref name="condition"/> remains <see langword="false"/> past <paramref name="timeout"/>.</exception>
    private static async Task WaitUntilAsync(
        Func<ValueTask<bool>> condition,
        TimeSpan timeout,
        CancellationToken cancellationToken)
    {
        long startTimestamp = TimeProvider.System.GetTimestamp();
        while (true)
        {
            if (await condition().ConfigureAwait(false))
            {
                return;
            }

            if (TimeProvider.System.GetElapsedTime(startTimestamp) >= timeout)
            {
                throw new TimeoutException($"Condition was not satisfied within {timeout}.");
            }

            await Task.Delay(25, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Configures SignalR HTTP and WebSocket transport factories to target <paramref name="server"/> in memory.
    /// </summary>
    /// <param name="server">The target <see cref="TestServer"/> instance.</param>
    /// <param name="options">The SignalR HTTP connection options to configure.</param>
    private static void ConfigureTestServerTransport(TestServer server, HttpConnectionOptions options)
    {
        options.HttpMessageHandlerFactory = _ => server.CreateHandler();
        options.WebSocketFactory = async (context, cancellationToken) =>
        {
            WebSocketClient wsClient = server.CreateWebSocketClient();
            wsClient.ConfigureRequest = req =>
            {
                foreach (KeyValuePair<string, string> header in context.Options.Headers)
                {
                    req.Headers[header.Key] = header.Value;
                }
            };
            return await wsClient.ConnectAsync(context.Uri, cancellationToken).ConfigureAwait(false);
        };
    }

    /// <summary>
    /// Gracefully stops any active <see cref="SignalREventBus"/> instances and disposes non-null <see cref="DaemonClusterFactory"/> hosts.
    /// </summary>
    /// <param name="cancellationToken">A token to monitor for shutdown cancellation.</param>
    /// <param name="factories">The cluster factories to stop and dispose in order.</param>
    /// <returns>A <see cref="Task"/> completing once all factories are disposed.</returns>
    private static async Task DisposeClusterFactoriesAsync(
        CancellationToken cancellationToken,
        params DaemonClusterFactory?[] factories)
    {
        foreach (DaemonClusterFactory? factory in factories)
        {
            if (factory is null)
            {
                continue;
            }

            SignalREventBus? bus = factory.Services.GetService<SignalREventBus>();
            if (bus is not null)
            {
                await bus.StopAsync(cancellationToken).ConfigureAwait(false);
            }
        }

        foreach (DaemonClusterFactory? factory in factories)
        {
            if (factory is not null)
            {
                await factory.DisposeAsync().ConfigureAwait(false);
            }
        }
    }

    /// <summary>
    /// Routes per-Hub peer URLs by host name to their corresponding in-memory <see cref="TestServer"/> instances.
    /// </summary>
    private sealed class MultiPeerTestServerConfigurator : IClusterHubConnectionConfigurator
    {
        /// <summary>
        /// Registered <see cref="TestServer"/> instances keyed by host name.
        /// </summary>
        private readonly ConcurrentDictionary<string, TestServer> _servers = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// Registers <paramref name="server"/> for peer Hub connections targeting <paramref name="host"/>.
        /// </summary>
        /// <param name="host">The URI host name.</param>
        /// <param name="server">The target test server.</param>
        public void RegisterServer(string host, TestServer server) => this._servers[host] = server;

        /// <inheritdoc/>
        public void Configure(HttpConnectionOptions options) =>
            throw new InvalidOperationException("Use ConfigureForPeerHub for multi-Hub peer mesh routing.");

        /// <inheritdoc/>
        public void ConfigureForPeerHub(Uri peerHubUrl, HttpConnectionOptions options)
        {
            if (this._servers.TryGetValue(peerHubUrl.Host, out TestServer? server))
            {
                ConfigureTestServerTransport(server, options);
                return;
            }

            options.HttpMessageHandlerFactory = static _ => new UnavailablePeerHttpMessageHandler();
        }
    }

    /// <summary>
    /// Stub HTTP handler returning an immediate connection error before a peer Hub <see cref="TestServer"/> starts.
    /// </summary>
    private sealed class UnavailablePeerHttpMessageHandler : HttpMessageHandler
    {
        /// <inheritdoc/>
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken) =>
            throw new HttpRequestException("Peer Hub TestServer has not started yet.");
    }

    /// <summary>
    /// Routes client SignalR backplane connections to a single <see cref="TestServer"/>.
    /// </summary>
    /// <param name="hubTestServer">The target Hub <see cref="TestServer"/>.</param>
    private sealed class TestServerClusterConnectionConfigurator(TestServer hubTestServer) : IClusterHubConnectionConfigurator
    {
        /// <inheritdoc/>
        public void Configure(HttpConnectionOptions options) => ConfigureTestServerTransport(hubTestServer, options);
    }

    /// <summary>
    /// Ephemeral per-node directory tree cleaned up when disposed.
    /// </summary>
    private sealed class TempDaemonDirectories : IDisposable
    {
        /// <summary>
        /// Initializes a new instance of the <see cref="TempDaemonDirectories"/> class.
        /// </summary>
        public TempDaemonDirectories()
        {
            this.Root = Path.Combine(Path.GetTempPath(), $"sa-zd-cluster-test-{Guid.NewGuid():N}");
            this.ConfigDir = Path.Combine(this.Root, "config");
            this.DataDir = Path.Combine(this.Root, "data");
            this.LogDir = Path.Combine(this.Root, "logs");
            this.PluginsDir = Path.Combine(this.Root, "plugins");
            this.BackupDir = Path.Combine(this.Root, "backups");
        }

        /// <summary>
        /// Gets the root temporary directory path.
        /// </summary>
        public string Root { get; }

        /// <summary>
        /// Gets the node config directory path.
        /// </summary>
        public string ConfigDir { get; }

        /// <summary>
        /// Gets the node data directory path.
        /// </summary>
        public string DataDir { get; }

        /// <summary>
        /// Gets the node log directory path.
        /// </summary>
        public string LogDir { get; }

        /// <summary>
        /// Gets the node plugins directory path.
        /// </summary>
        public string PluginsDir { get; }

        /// <summary>
        /// Gets the node backup directory path.
        /// </summary>
        public string BackupDir { get; }

        /// <inheritdoc/>
        public void Dispose()
        {
            if (Directory.Exists(this.Root))
            {
                try
                {
                    Directory.Delete(this.Root, recursive: true);
                }
                catch (IOException)
                {
                }
                catch (UnauthorizedAccessException)
                {
                }
            }
        }
    }

    /// <summary>
    /// Configures an in-memory <see cref="WebApplicationFactory{TEntryPoint}"/> daemon host with cluster, sharding, and mesh settings.
    /// </summary>
    /// <param name="dirs">Isolated per-node directory paths.</param>
    /// <param name="mode">The host operational <see cref="NodeMode"/>.</param>
    /// <param name="instanceId">The unique cluster instance identifier.</param>
    /// <param name="shardId">The zero-based static shard index.</param>
    /// <param name="totalShards">The static shard count.</param>
    /// <param name="hostClusterHub">Whether a non-Hub node co-hosts the cluster SignalR hub.</param>
    /// <param name="hostWebFrontend">Whether a single-shard node co-hosts the Blazor web frontend.</param>
    /// <param name="backplaneUrl">The SignalR cluster backplane URL.</param>
    /// <param name="clusterSecret">The shared cluster authentication secret.</param>
    /// <param name="shardingMode">The shard assignment strategy.</param>
    /// <param name="virtualBucketCount">The total virtual bucket count for dynamic leasing.</param>
    /// <param name="hubPeerUrl">The peer Hub advertisement URL for this Hub.</param>
    /// <param name="peerHubUrls">Comma- or semicolon-separated peer Hub URLs for Hub mesh connections.</param>
    /// <param name="databaseConnectionString">Optional shared SQLite database connection string.</param>
    /// <param name="connectionConfigurator">Optional custom SignalR connection configurator.</param>
    /// <param name="leaseDurationSeconds">Lease expiration duration in seconds.</param>
    /// <param name="leaseRenewIntervalSeconds">Heartbeat and lease renewal interval in seconds.</param>
    private sealed class DaemonClusterFactory(
        TempDaemonDirectories dirs,
        NodeMode mode,
        string instanceId,
        int shardId = 0,
        int totalShards = 1,
        bool hostClusterHub = false,
        bool hostWebFrontend = false,
        string? backplaneUrl = null,
        string? clusterSecret = null,
        ShardAssignmentMode shardingMode = ShardAssignmentMode.Static,
        int virtualBucketCount = 256,
        string? hubPeerUrl = null,
        string? peerHubUrls = null,
        string? databaseConnectionString = null,
        IClusterHubConnectionConfigurator? connectionConfigurator = null,
        int leaseDurationSeconds = 30,
        int leaseRenewIntervalSeconds = 30) : WebApplicationFactory<Program>
    {
        /// <inheritdoc/>
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            _ = builder.UseEnvironment("Testing");
            _ = builder.ConfigureLogging(static logging => logging.ClearProviders());
            _ = builder.UseSetting("Bootstrap:Paths:ConfigDir", dirs.ConfigDir);
            _ = builder.UseSetting("Bootstrap:Paths:DataDir", dirs.DataDir);
            _ = builder.UseSetting("Bootstrap:Paths:LogDir", dirs.LogDir);
            _ = builder.UseSetting("Bootstrap:Paths:PluginsDir", dirs.PluginsDir);
            _ = builder.UseSetting("Bootstrap:Paths:BackupDir", dirs.BackupDir);
            _ = builder.UseSetting("Bootstrap:Node:Mode", mode.ToString());
            _ = builder.UseSetting("Bootstrap:Node:InstanceId", instanceId);
            _ = builder.UseSetting("Bootstrap:Node:ShardId", shardId.ToString(CultureInfo.InvariantCulture));
            _ = builder.UseSetting("Bootstrap:Node:TotalShards", totalShards.ToString(CultureInfo.InvariantCulture));
            _ = builder.UseSetting("Bootstrap:Node:HostClusterHub", hostClusterHub ? "true" : "false");
            _ = builder.UseSetting("Bootstrap:Node:HostWebFrontend", hostWebFrontend ? "true" : "false");
            _ = builder.UseSetting("Bootstrap:Node:ShardingMode", shardingMode.ToString());
            _ = builder.UseSetting("Bootstrap:Node:VirtualBucketCount", virtualBucketCount.ToString(CultureInfo.InvariantCulture));
            _ = builder.UseSetting("Bootstrap:Node:LeaseDurationSeconds", leaseDurationSeconds.ToString(CultureInfo.InvariantCulture));
            _ = builder.UseSetting("Bootstrap:Node:LeaseRenewIntervalSeconds", leaseRenewIntervalSeconds.ToString(CultureInfo.InvariantCulture));
            _ = builder.UseSetting("Bootstrap:Sentry:Enabled", "false");

            if (!string.IsNullOrWhiteSpace(backplaneUrl))
            {
                _ = builder.UseSetting("Bootstrap:Node:SignalRBackplaneUrl", backplaneUrl);
            }

            if (!string.IsNullOrWhiteSpace(clusterSecret))
            {
                _ = builder.UseSetting("Bootstrap:Node:ClusterSharedSecret", clusterSecret);
            }

            if (!string.IsNullOrWhiteSpace(hubPeerUrl))
            {
                _ = builder.UseSetting("Bootstrap:Node:HubPeerUrl", hubPeerUrl);
            }

            if (!string.IsNullOrWhiteSpace(peerHubUrls))
            {
                _ = builder.UseSetting("Bootstrap:Node:PeerHubUrls", peerHubUrls);
            }

            if (!string.IsNullOrWhiteSpace(databaseConnectionString))
            {
                _ = builder.UseSetting("Bootstrap:Database:ConnectionString", databaseConnectionString);
            }

            if (connectionConfigurator is not null)
            {
                _ = builder.ConfigureServices(services =>
                {
                    _ = services.RemoveAll<IClusterHubConnectionConfigurator>();
                    _ = services.AddSingleton(connectionConfigurator);
                });
            }
        }
    }
}
