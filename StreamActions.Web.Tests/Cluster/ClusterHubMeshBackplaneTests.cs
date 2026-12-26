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
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http.Connections.Client;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using StreamActions.Core.Cluster;
using StreamActions.Core.Configuration;
using StreamActions.Core.Entities.Configuration;
using StreamActions.Core.Events;
using StreamActions.Core.Plugins;
using StreamActions.Web.Cluster;
using StreamActions.Web.Hubs;
using System.Collections.Concurrent;
using Xunit;
using XunitTestContext = Xunit.TestContext;

namespace StreamActions.Web.Tests.Cluster;

/// <summary>
/// Multi-Hub in-memory mesh and dynamic bucket re-registration tests for
/// <see cref="SignalRClusterHubMeshBackplane"/>, <see cref="ClusterEventBusHub"/>, and <see cref="SignalREventBus"/>.
/// </summary>
public sealed class ClusterHubMeshBackplaneTests
{
    private const string _clusterSecret = "cluster-shared-secret-256-bit-minimum-key-0123456789abcdef";

    #region SignalRClusterHubMeshBackplane
    [Fact]
    [Trait("Member", "SignalRClusterHubMeshBackplane")]
    public async Task MultiHubMesh_RelaysOneHopBetweenHubReplicasWithoutLoopsAndRemovesStalePeers()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        FakeTimeProvider timeProvider = new(new DateTimeOffset(2026, 6, 1, 12, 0, 0, TimeSpan.Zero));
        InMemoryClusterLeaseStore sharedLeaseStore = new();
        MultiPeerTestServerConfigurator peerRouter = new();

        await using WebApplication hub0App = BuildHubHost("hub-0", "https://hub0.internal", sharedLeaseStore, peerRouter, timeProvider);
        await using WebApplication hub1App = BuildHubHost("hub-1", "https://hub1.internal", sharedLeaseStore, peerRouter, timeProvider);

        await hub0App.StartAsync(ct);
        await hub1App.StartAsync(ct);

        TestServer hub0Server = hub0App.GetTestServer();
        TestServer hub1Server = hub1App.GetTestServer();
        peerRouter.RegisterServer("hub0.internal", hub0Server);
        peerRouter.RegisterServer("hub1.internal", hub1Server);

        DateTimeOffset now = timeProvider.GetUtcNow();
        await sharedLeaseStore.UpsertNodeHeartbeatAsync(new ClusterNodeEntity
        {
            InstanceId = "hub-0",
            Mode = NodeMode.Hub,
            HostsClusterHub = true,
            HubPeerUrl = "https://hub0.internal",
            StartedAtUtc = now,
            LastHeartbeatUtc = now,
        }, ct);
        await sharedLeaseStore.UpsertNodeHeartbeatAsync(new ClusterNodeEntity
        {
            InstanceId = "hub-1",
            Mode = NodeMode.Hub,
            HostsClusterHub = true,
            HubPeerUrl = "https://hub1.internal",
            StartedAtUtc = now,
            LastHeartbeatUtc = now,
        }, ct);

        SignalRClusterHubMeshBackplane hub0Backplane = hub0App.Services.GetRequiredService<SignalRClusterHubMeshBackplane>();
        SignalRClusterHubMeshBackplane hub1Backplane = hub1App.Services.GetRequiredService<SignalRClusterHubMeshBackplane>();

        await hub0Backplane.RefreshPeerHubsAsync(ct);
        await hub1Backplane.RefreshPeerHubsAsync(ct);

        _ = hub0Backplane.ConnectedPeerHubCount.Should().Be(1);
        _ = hub0Backplane.GetConnectedPeerHubUrls().Should().ContainSingle().Which.Should().Be("https://hub1.internal/hubs/cluster-bus");
        _ = hub1Backplane.ConnectedPeerHubCount.Should().Be(1);
        _ = hub1Backplane.GetConnectedPeerHubUrls().Should().ContainSingle().Which.Should().Be("https://hub0.internal/hubs/cluster-bus");

        // Connect source-0 to hub-0 and sink-0 to hub-1.
        await using SignalREventBus source0 = CreateClientBus("source-0", NodeMode.Source, "https://hub0.internal", hub0Server);
        await using SignalREventBus sink0 = CreateClientBus("sink-0", NodeMode.Sink, "https://hub1.internal", hub1Server);

        await source0.StartAsync(ct);
        await sink0.StartAsync(ct);

        ConcurrentQueue<CacheTagInvalidatedEvent> sinkReceived = new();
        TaskCompletionSource sinkSignal = new(TaskCreationOptions.RunContinuationsAsynchronously);
        using IDisposable sub = sink0.Subscribe<CacheTagInvalidatedEvent>((evt, cancellationToken) =>
        {
            sinkReceived.Enqueue(evt);
            _ = sinkSignal.TrySetResult();
            return ValueTask.CompletedTask;
        });

        await source0.PublishAsync(
            new CacheTagInvalidatedEvent("tag-1", "source-0", timeProvider.GetUtcNow()),
            ct);

        await sinkSignal.Task.WaitAsync(TimeSpan.FromSeconds(10), ct);
        await Task.Delay(100, ct);

        // Delivered exactly once across the 2-Hub mesh (never looped back or doubled).
        _ = sinkReceived.Should().ContainSingle(static e => e.OriginInstanceId == "source-0" && e.Tag == "tag-1");

        // Calling PublishToPeerHubsAsync with HopCount >= 1 must be a strict no-op.
        ClusterEventEnvelope alreadyRelayed = new(
            nameof(CacheTagInvalidatedEvent),
            "{}",
            "source-0",
            ClusterRoutingTarget.BroadcastAll,
            null,
            timeProvider.GetUtcNow(),
            HopCount: 1);
        await hub1Backplane.PublishToPeerHubsAsync(alreadyRelayed, ct);
        await Task.Delay(50, ct);
        _ = sinkReceived.Should().ContainSingle();

        // When hub-1 disappears from active lease store, hub-0 removes its stale peer connection.
        await sharedLeaseStore.RemoveNodeAsync("hub-1", ct);
        await hub0Backplane.RefreshPeerHubsAsync(ct);
        _ = hub0Backplane.ConnectedPeerHubCount.Should().Be(0);
        _ = hub0Backplane.GetConnectedPeerHubUrls().Should().BeEmpty();

        await source0.StopAsync(ct);
        await sink0.StopAsync(ct);
        await hub0Backplane.StopAsync(ct);
        await hub1Backplane.StopAsync(ct);
        await hub0App.StopAsync(ct);
        await hub1App.StopAsync(ct);
    }

    [Fact]
    [Trait("Member", "SignalREventBus")]
    public async Task SignalREventBus_WhenLeaseOwnershipChanges_ImmediatelyReregistersUpdatedBucketsWithHub()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        FakeTimeProvider timeProvider = new(new DateTimeOffset(2026, 6, 1, 12, 0, 0, TimeSpan.Zero));
        InMemoryClusterLeaseStore sharedLeaseStore = new();
        MultiPeerTestServerConfigurator peerRouter = new();

        await using WebApplication hubApp = BuildHubHost("hub-dyn", "https://hubdyn.internal", sharedLeaseStore, peerRouter, timeProvider);
        await hubApp.StartAsync(ct);
        TestServer hubServer = hubApp.GetTestServer();

        Guid wsA = new(1, 0, 0, 0, 0, 0, 0, 0, 0, 0, 1);
        Guid wsB = new(2, 0, 0, 0, 0, 0, 0, 0, 0, 0, 1);
        int bucketA = DefaultWorkspaceShardRouter.ComputeShardForWorkspace(wsA, 16);
        int bucketB = DefaultWorkspaceShardRouter.ComputeShardForWorkspace(wsB, 16);
        if (bucketA == bucketB)
        {
            wsB = new(3, 0, 0, 0, 0, 0, 0, 0, 0, 0, 1);
            bucketB = DefaultWorkspaceShardRouter.ComputeShardForWorkspace(wsB, 16);
        }

        MutableLeaseCoordinator leaseCoordinator = new([bucketA], virtualBucketCount: 16);
        await using SignalREventBus sinkBus = CreateClientBus("sink-dyn", NodeMode.Sink, "https://hubdyn.internal", hubServer, leaseCoordinator);
        await sinkBus.StartAsync(ct);

        ClusterNodeRegistry hubRegistry = hubApp.Services.GetRequiredService<ClusterNodeRegistry>();
        _ = hubRegistry.GetConnectedPeerSnapshot().Should().ContainSingle(n =>
            n.InstanceId == "sink-dyn"
            && n.VirtualBucketCount == 16
            && n.OwnedBuckets != null
            && n.OwnedBuckets.Contains(bucketA));

        leaseCoordinator.SetOwnedBuckets("sink", [bucketB]);

        // Poll briefly for async SignalR re-registration to arrive at Hub registry.
        DateTime deadline = DateTime.UtcNow.AddSeconds(5);
        while (DateTime.UtcNow < deadline)
        {
            ClusterNodeRegistration? current = hubRegistry.GetConnectedPeerSnapshot()
                .FirstOrDefault(static n => n.InstanceId == "sink-dyn");
            if (current?.OwnedBuckets is not null && current.OwnedBuckets.Contains(bucketB) && !current.OwnedBuckets.Contains(bucketA))
            {
                break;
            }

            await Task.Delay(25, ct);
        }

        ClusterNodeRegistration updated = hubRegistry.GetConnectedPeerSnapshot().Single(static n => n.InstanceId == "sink-dyn");
        _ = updated.OwnedBuckets.Should().BeEquivalentTo([bucketB]);

        await sinkBus.StopAsync(ct);
        await hubApp.StopAsync(ct);
    }
    #endregion

    /// <summary>
    /// Builds an isolated SignalR Hub <see cref="WebApplication"/> backed by <see cref="TestServer"/>.
    /// </summary>
    private static WebApplication BuildHubHost(
        string instanceId,
        string hubPeerUrl,
        IClusterLeaseStore leaseStore,
        IClusterHubConnectionConfigurator connectionConfigurator,
        TimeProvider timeProvider)
    {
        NodeBootstrapOptions nodeOptions = new()
        {
            InstanceId = instanceId,
            Mode = NodeMode.Hub,
            HostClusterHub = true,
            HubPeerUrl = hubPeerUrl,
            ClusterSharedSecret = _clusterSecret,
            LeaseDurationSeconds = 30,
            LeaseRenewIntervalSeconds = 60,
        };
        IOptions<BootstrapOptions> options = Options.Create(new BootstrapOptions { Node = nodeOptions });
        DefaultNodeTopology topology = new(nodeOptions);

        WebApplicationBuilder builder = WebApplication.CreateBuilder();
        _ = builder.WebHost.UseTestServer();
        _ = builder.Services.AddSingleton(options);
        _ = builder.Services.AddSingleton<INodeTopology>(topology);
        _ = builder.Services.AddSingleton(leaseStore);
        _ = builder.Services.AddSingleton(connectionConfigurator);
        _ = builder.Services.AddSingleton(timeProvider);
        _ = builder.Services.AddSingleton<ClusterAuthenticationValidator>();
        _ = builder.Services.AddSingleton<ClusterNodeRegistry>();
        _ = builder.Services.AddSingleton<SignalRClusterHubMeshBackplane>();
        _ = builder.Services.AddSingleton<IClusterHubBackplane>(static sp => sp.GetRequiredService<SignalRClusterHubMeshBackplane>());
        _ = builder.Services.AddSignalR();

        WebApplication app = builder.Build();
        _ = app.UseClusterEventBusAuthentication();
        _ = app.MapClusterEventBusHub();
        return app;
    }

    /// <summary>
    /// Creates a client <see cref="SignalREventBus"/> targeting a specific in-memory <see cref="TestServer"/>.
    /// </summary>
    private static SignalREventBus CreateClientBus(
        string instanceId,
        NodeMode mode,
        string backplaneUrl,
        TestServer hubServer,
        IPartitionLeaseCoordinator? leaseCoordinator = null)
    {
        NodeBootstrapOptions nodeOptions = new()
        {
            InstanceId = instanceId,
            Mode = mode,
            ShardId = 0,
            TotalShards = 1,
            SignalRBackplaneUrl = backplaneUrl,
            ClusterSharedSecret = _clusterSecret,
        };
        return leaseCoordinator is null
            ? new SignalREventBus(
                Options.Create(new BootstrapOptions { Node = nodeOptions }),
                new DefaultNodeTopology(nodeOptions),
                new ClusterNodeRegistry(),
                hubContext: null,
                new SingleServerConfigurator(hubServer))
            : new SignalREventBus(
                Options.Create(new BootstrapOptions { Node = nodeOptions }),
                new DefaultNodeTopology(nodeOptions),
                new ClusterNodeRegistry(),
                hubContext: null,
                new SingleServerConfigurator(hubServer),
                timeProvider: null,
                logger: null,
                innerBusLogger: null,
                leaseCoordinator: leaseCoordinator);
    }

    /// <summary>
    /// Routes peer Hub URLs by host name to their corresponding <see cref="TestServer"/> transport handlers.
    /// </summary>
    private sealed class MultiPeerTestServerConfigurator : IClusterHubConnectionConfigurator
    {
        /// <summary>
        /// Registered test servers keyed by host name.
        /// </summary>
        private readonly ConcurrentDictionary<string, TestServer> _servers = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// Registers a <see cref="TestServer"/> for <paramref name="host"/>.
        /// </summary>
        /// <param name="host">The URI host name.</param>
        /// <param name="server">The test server instance.</param>
        public void RegisterServer(string host, TestServer server) => this._servers[host] = server;

        /// <inheritdoc/>
        public void Configure(HttpConnectionOptions options) =>
            throw new InvalidOperationException("Use ConfigureForPeerHub for multi-Hub test routing.");

        /// <inheritdoc/>
        public void ConfigureForPeerHub(Uri peerHubUrl, HttpConnectionOptions options)
        {
            TestServer server = this._servers[peerHubUrl.Host];
            ConfigureTestServerTransport(server, options);
        }
    }

    /// <summary>
    /// Routes all client Hub connections to a single <see cref="TestServer"/>.
    /// </summary>
    /// <param name="server">The target test server.</param>
    private sealed class SingleServerConfigurator(TestServer server) : IClusterHubConnectionConfigurator
    {
        /// <inheritdoc/>
        public void Configure(HttpConnectionOptions options) => ConfigureTestServerTransport(server, options);
    }

    /// <summary>
    /// Configures SignalR HTTP and WebSocket factories to route through <paramref name="server"/>.
    /// </summary>
    /// <param name="server">The target test server.</param>
    /// <param name="options">The connection options to configure.</param>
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
    /// Mutable <see cref="IPartitionLeaseCoordinator"/> test double raising <see cref="OwnershipChanged"/> on bucket updates.
    /// </summary>
    /// <param name="initialBuckets">Initial owned virtual buckets.</param>
    /// <param name="virtualBucketCount">Total virtual bucket count.</param>
    private sealed class MutableLeaseCoordinator(IReadOnlyCollection<int> initialBuckets, int virtualBucketCount) : IPartitionLeaseCoordinator
    {
        /// <summary>
        /// Current owned virtual buckets.
        /// </summary>
        private IReadOnlyCollection<int> _owned = [.. initialBuckets];

        /// <inheritdoc/>
        public ShardAssignmentMode AssignmentMode => ShardAssignmentMode.DynamicLease;

        /// <inheritdoc/>
        public int VirtualBucketCount => virtualBucketCount;

        /// <inheritdoc/>
        public event EventHandler<PartitionOwnershipChangedEventArgs>? OwnershipChanged;

        /// <inheritdoc/>
        public IReadOnlyCollection<int> GetOwnedBuckets(string role) => this._owned;

        /// <inheritdoc/>
        public bool IsBucketOwned(string role, int bucketId) => this._owned.Contains(bucketId);

        /// <inheritdoc/>
        public long? GetFencingToken(string role, int bucketId) => 1L;

        /// <inheritdoc/>
        public ValueTask TriggerRebalanceAsync(CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <summary>
        /// Replaces owned buckets and raises <see cref="OwnershipChanged"/>.
        /// </summary>
        /// <param name="role">The role name.</param>
        /// <param name="nextBuckets">The updated bucket collection.</param>
        public void SetOwnedBuckets(string role, IReadOnlyCollection<int> nextBuckets)
        {
            IReadOnlyCollection<int> previous = this._owned;
            this._owned = [.. nextBuckets];
            this.OwnershipChanged?.Invoke(
                this,
                new PartitionOwnershipChangedEventArgs(
                    role,
                    this._owned,
                    [.. nextBuckets.Except(previous)],
                    [.. previous.Except(nextBuckets)]));
        }
    }
}
