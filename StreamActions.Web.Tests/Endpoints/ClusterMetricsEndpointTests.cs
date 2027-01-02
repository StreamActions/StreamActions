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
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using StreamActions.Core.Cluster;
using StreamActions.Core.Configuration;
using StreamActions.Core.Events;
using StreamActions.Core.Plugins;
using StreamActions.Web.Cluster;
using StreamActions.Web.Endpoints;
using StreamActions.Web.Overlays;
using StreamActions.Web.Security;
using System.Net;
using System.Threading.RateLimiting;
using Xunit;
using XunitTestContext = Xunit.TestContext;

namespace StreamActions.Web.Tests.Endpoints;

/// <summary>
/// Unit tests for Prometheus text exposition output from <see cref="ClusterMetricsEndpointExtensions.MapClusterMetrics"/>.
/// </summary>
public sealed class ClusterMetricsEndpointTests
{
    #region MapClusterMetrics
    [Fact]
    [Trait("Member", "MapClusterMetrics")]
    public async Task MapClusterMetrics_WhenScraped_EmitsPrometheusClusterDrainOverlayAndMemoryGauges()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        NodeLifecycleState lifecycleState = new();
        ClusterNodeRegistry registry = new();
        registry.Register("conn-1", new ClusterNodeRegistration("sink-1", NodeMode.Sink, 0, 1));
        registry.Register("conn-2", new ClusterNodeRegistration("web-1", NodeMode.Web, 0, 1));
        registry.Register("conn-peer", new ClusterNodeRegistration("hub-2", NodeMode.Hub, 0, 1, IsHubPeer: true));

        using OverlayPresenceTracker overlayTracker = new();
        await overlayTracker.RegisterConnectionAsync("ov-1", Guid.NewGuid(), Guid.NewGuid(), isVisible: true, isProgramActive: true, cancellationToken: ct);
        await overlayTracker.RegisterConnectionAsync("ov-2", Guid.NewGuid(), Guid.NewGuid(), isVisible: true, isProgramActive: true, cancellationToken: ct);

        StubPartitionLeaseCoordinator leaseCoordinator = new([1, 4, 9]);
        StubClusterHubBackplane hubBackplane = new(2);
        StubPlatformShardMetricsProvider shardMetricsProvider = new(
            new PlatformShardMetricsSnapshot(
                new Dictionary<(string PlatformId, PlatformShardTransportKind TransportKind), int>
                {
                    [("twitch", PlatformShardTransportKind.Webhook)] = 3,
                    [("discord", PlatformShardTransportKind.WebSocket)] = 2,
                },
                TotalReassignments: 7,
                TotalReconciliations: 4,
                TotalReconcileErrors: 0,
                LastLoadScore: 4.25d,
                LastReconciledAtUtc: DateTimeOffset.UtcNow));
        StubNodeLoadScoreProvider loadScoreProvider = new(4.25d);
        NodeBootstrapOptions nodeOptions = new()
        {
            InstanceId = "sink-0",
            Mode = NodeMode.Sink,
        };

        WebApplicationBuilder builder = WebApplication.CreateBuilder();
        _ = builder.WebHost.UseTestServer();
        _ = builder.Services.AddSingleton<INodeLifecycleState>(lifecycleState);
        _ = builder.Services.AddSingleton<IPartitionLeaseCoordinator>(leaseCoordinator);
        _ = builder.Services.AddSingleton<INodeTopology>(new DefaultNodeTopology(nodeOptions));
        _ = builder.Services.AddSingleton(registry);
        _ = builder.Services.AddSingleton<IClusterHubBackplane>(hubBackplane);
        _ = builder.Services.AddSingleton<IOverlayPresenceTracker>(overlayTracker);
        _ = builder.Services.AddSingleton<IPlatformShardMetricsProvider>(shardMetricsProvider);
        _ = builder.Services.AddSingleton<INodeLoadScoreProvider>(loadScoreProvider);
        _ = builder.Services.AddSingleton(Options.Create(new BootstrapOptions { Node = nodeOptions }));
        _ = builder.Services.AddRateLimiter(static options =>
            _ = options.AddPolicy(RateLimitPolicyNames.PublicPortalRead, static _ => RateLimitPartition.GetNoLimiter("test")));

        await using WebApplication app = builder.Build();
        _ = app.UseRateLimiter();
        _ = app.MapClusterMetrics();
        await app.StartAsync(ct);

        using HttpClient client = app.GetTestClient();
        HttpResponseMessage activeResponse = await client.GetAsync(new Uri("/metrics", UriKind.Relative), ct);
        _ = activeResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        _ = activeResponse.Content.Headers.ContentType?.ToString().Should().Be("text/plain; version=0.0.4; charset=utf-8");

        string body = await activeResponse.Content.ReadAsStringAsync(ct);
        _ = body.Should().Contain("# TYPE streamactions_node_draining gauge");
        _ = body.Should().Contain("streamactions_node_draining 0\n");
        _ = body.Should().Contain("# TYPE streamactions_node_load_score gauge");
        _ = body.Should().Contain("streamactions_node_load_score 4.25\n");
        _ = body.Should().Contain("# TYPE streamactions_platform_shards_owned gauge");
        _ = body.Should().Contain("streamactions_platform_shards_owned{platform=\"discord\",transport=\"websocket\"} 2\n");
        _ = body.Should().Contain("streamactions_platform_shards_owned{platform=\"twitch\",transport=\"webhook\"} 3\n");
        _ = body.Should().Contain("# TYPE streamactions_platform_conduit_shard_reassignments_total counter");
        _ = body.Should().Contain("streamactions_platform_conduit_shard_reassignments_total{platform=\"all\"} 7\n");
        _ = body.Should().Contain("streamactions_cluster_owned_buckets{role=\"sink\"} 3\n");
        _ = body.Should().Contain("streamactions_cluster_hub_connections 2\n");
        _ = body.Should().Contain("streamactions_cluster_peer_hubs_connected 2\n");
        _ = body.Should().Contain("streamactions_overlay_visible_renderers 2\n");
        _ = body.Should().Contain("streamactions_process_working_set_bytes ");
        _ = body.Should().Contain("streamactions_gc_heap_bytes ");

        lifecycleState.MarkDraining();
        string drainingBody = await client.GetStringAsync(new Uri("/metrics", UriKind.Relative), ct);
        _ = drainingBody.Should().Contain("streamactions_node_draining 1\n");

        await app.StopAsync(ct);
    }
    #endregion

    /// <summary>
    /// Minimal <see cref="IPartitionLeaseCoordinator"/> stub supplying deterministic owned bucket counts.
    /// </summary>
    /// <param name="ownedBuckets">The owned bucket identifiers to expose.</param>
    private sealed class StubPartitionLeaseCoordinator(IReadOnlyCollection<int> ownedBuckets) : IPartitionLeaseCoordinator
    {
        /// <inheritdoc/>
        public ShardAssignmentMode AssignmentMode => ShardAssignmentMode.DynamicLease;

        /// <inheritdoc/>
        public int VirtualBucketCount => 256;

        /// <inheritdoc/>
        public event EventHandler<PartitionOwnershipChangedEventArgs>? OwnershipChanged
        {
            add { }
            remove { }
        }

        /// <inheritdoc/>
        public IReadOnlyCollection<int> GetOwnedBuckets(string role) => ownedBuckets;

        /// <inheritdoc/>
        public bool IsBucketOwned(string role, int bucketId) => ownedBuckets.Contains(bucketId);

        /// <inheritdoc/>
        public long? GetFencingToken(string role, int bucketId) => 1L;

        /// <inheritdoc/>
        public ValueTask TriggerRebalanceAsync(CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
    }

    /// <summary>
    /// Minimal <see cref="IClusterHubBackplane"/> stub exposing connected peer Hub count.
    /// </summary>
    /// <param name="connectedCount">The simulated connected peer Hub count.</param>
    private sealed class StubClusterHubBackplane(int connectedCount) : IClusterHubBackplane
    {
        /// <inheritdoc/>
        public int ConnectedPeerHubCount => connectedCount;

        /// <inheritdoc/>
        public IReadOnlyCollection<string> GetConnectedPeerHubUrls() => [];

        /// <inheritdoc/>
        public ValueTask PublishToPeerHubsAsync(ClusterEventEnvelope envelope, CancellationToken cancellationToken = default) =>
            ValueTask.CompletedTask;
    }

    /// <summary>
    /// Minimal <see cref="IPlatformShardMetricsProvider"/> stub supplying a deterministic snapshot.
    /// </summary>
    /// <param name="snapshot">The snapshot to return.</param>
    private sealed class StubPlatformShardMetricsProvider(PlatformShardMetricsSnapshot snapshot) : IPlatformShardMetricsProvider
    {
        /// <inheritdoc/>
        public PlatformShardMetricsSnapshot GetSnapshot() => snapshot;

        /// <inheritdoc/>
        public void ReportOwnedShards(string platformId, IReadOnlyDictionary<PlatformShardTransportKind, int> countsByTransport)
        {
        }

        /// <inheritdoc/>
        public void RecordReassignments(long delta = 1)
        {
        }
    }

    /// <summary>
    /// Minimal <see cref="INodeLoadScoreProvider"/> stub supplying a fixed node load score.
    /// </summary>
    /// <param name="score">The load score to return.</param>
    private sealed class StubNodeLoadScoreProvider(double score) : INodeLoadScoreProvider
    {
        /// <inheritdoc/>
        public ValueTask<double> GetCurrentLoadScoreAsync(CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(score);
    }
}
