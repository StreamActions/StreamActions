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
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Connections.Client;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Caching.Hybrid;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using StreamActions.Core.Auth;
using StreamActions.Core.Entities.Auth;
using StreamActions.Core.Entities.Workspaces;
using StreamActions.Core.Events;
using StreamActions.Core.Messaging;
using StreamActions.Core.Overlays;
using StreamActions.Core.Plugins;
using StreamActions.Core.Security;
using StreamActions.Core.Workspaces;
using StreamActions.Daemon;
using StreamActions.Web.Cluster;
using StreamActions.Web.Hubs;
using StreamActions.Web.Overlays;
using System.Collections.Concurrent;
using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Xunit;
using XunitTestContext = Xunit.TestContext;

namespace StreamActions.Web.Tests.Cluster;

/// <summary>
/// Multi-host <see cref="WebApplicationFactory{TEntryPoint}"/> integration tests for
/// <see cref="ClusterAuthenticationValidator"/>, <see cref="ClusterEventBusHub"/>,
/// <see cref="SignalREventBus"/>, shard-aware Source/Sink routing, cross-Web overlay fanout,
/// cross-node <see cref="HybridCache"/> invalidation, and co-hosted hub mode.
/// </summary>
[Collection("SentrySdk")]
public sealed class DistributedShardingIntegrationTests
{
    private const string _validClusterSecret = "cluster-shared-secret-256-bit-minimum-key-0123456789abcdef";

    #region ClusterAuthenticationValidator

    [Fact]
    [Trait("Member", "ClusterAuthenticationValidator")]
    public async Task ClusterAuth_EnforcesFailClosedSharedSecretEntropyAndTrustedClientCertificates()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        using TempDaemonDirectories hubDirs = new();
        using DaemonClusterFactory hubFactory = new(
            hubDirs,
            NodeMode.Hub,
            instanceId: "hub-auth-test",
            clusterSecret: _validClusterSecret);
        using HttpClient client = hubFactory.CreateClient();

        // Missing secret -> 401 Unauthorized.
        using HttpRequestMessage missingReq = new(HttpMethod.Post, new Uri("/hubs/cluster-bus/negotiate?negotiateVersion=1", UriKind.Relative));
        HttpResponseMessage missingResp = await client.SendAsync(missingReq, ct);
        _ = missingResp.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        // Wrong secret -> 401 Unauthorized.
        using HttpRequestMessage wrongReq = new(HttpMethod.Post, new Uri("/hubs/cluster-bus/negotiate?negotiateVersion=1", UriKind.Relative));
        wrongReq.Headers.Add(ClusterAuthenticationValidator.ClusterSecretHeaderName, "wrong-secret-value-with-plenty-of-bytes-1234567890");
        HttpResponseMessage wrongResp = await client.SendAsync(wrongReq, ct);
        _ = wrongResp.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        // Valid >= 256-bit secret -> 200 OK on negotiate.
        using HttpRequestMessage validReq = new(HttpMethod.Post, new Uri("/hubs/cluster-bus/negotiate?negotiateVersion=1", UriKind.Relative));
        validReq.Headers.Add(ClusterAuthenticationValidator.ClusterSecretHeaderName, _validClusterSecret);
        HttpResponseMessage validResp = await client.SendAsync(validReq, ct);
        _ = validResp.StatusCode.Should().Be(HttpStatusCode.OK);

        // Hub mode maps only /hubs/cluster-bus + health probes (Blazor UI returns 404).
        HttpResponseMessage rootResp = await client.GetAsync(new Uri("/", UriKind.Relative), ct);
        HttpResponseMessage healthResp = await client.GetAsync(new Uri("/healthz", UriKind.Relative), ct);
        _ = rootResp.StatusCode.Should().Be(HttpStatusCode.NotFound);
        _ = healthResp.StatusCode.Should().Be(HttpStatusCode.OK);

        // Configured secret shorter than 256 bits -> 403 Forbidden (fail closed even if caller presents the short secret).
        using TempDaemonDirectories shortDirs = new();
        using DaemonClusterFactory shortSecretHub = new(
            shortDirs,
            NodeMode.Hub,
            instanceId: "hub-short-secret",
            clusterSecret: "too-short-secret");
        using HttpClient shortClient = shortSecretHub.CreateClient();
        using HttpRequestMessage shortReq = new(HttpMethod.Post, new Uri("/hubs/cluster-bus/negotiate?negotiateVersion=1", UriKind.Relative));
        shortReq.Headers.Add(ClusterAuthenticationValidator.ClusterSecretHeaderName, "too-short-secret");
        HttpResponseMessage shortResp = await shortClient.SendAsync(shortReq, ct);
        _ = shortResp.StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // Trusted X.509 client certificate SHA-256 thumbprint validation.
        using ECDsa ecdsa = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        CertificateRequest certRequest = new("CN=streamactions-cluster-peer", ecdsa, HashAlgorithmName.SHA256);
        using X509Certificate2 clientCert = certRequest.CreateSelfSigned(
            DateTimeOffset.UtcNow.AddMinutes(-5),
            DateTimeOffset.UtcNow.AddDays(1));
        string thumbprint = clientCert.GetCertHashString(HashAlgorithmName.SHA256);

        using TempDaemonDirectories certDirs = new();
        using DaemonClusterFactory certHub = new(
            certDirs,
            NodeMode.Hub,
            instanceId: "hub-cert-auth",
            trustedCertThumbprints: thumbprint);
        _ = certHub.CreateClient();

        ClusterAuthenticationValidator validator = certHub.Services.GetRequiredService<ClusterAuthenticationValidator>();
        DefaultHttpContext certHttpContext = new();
        certHttpContext.Connection.ClientCertificate = clientCert;
        _ = validator.Validate(certHttpContext).IsAuthenticated.Should().BeTrue();

        using ECDsa untrustedKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        CertificateRequest untrustedReq = new("CN=rogue-peer", untrustedKey, HashAlgorithmName.SHA256);
        using X509Certificate2 untrustedCert = untrustedReq.CreateSelfSigned(
            DateTimeOffset.UtcNow.AddMinutes(-5),
            DateTimeOffset.UtcNow.AddDays(1));
        DefaultHttpContext untrustedContext = new();
        untrustedContext.Connection.ClientCertificate = untrustedCert;
        _ = validator.Validate(untrustedContext).IsAuthenticated.Should().BeFalse();
    }

    #endregion

    #region DistributedSourceSinkSharding

    [Fact]
    [Trait("Member", "ClusterEventBusHub")]
    public async Task MultiSourceAndMultiSink_RoutesInboundChatAndOutboundDispatchToOwningShardWithZeroDuplicates()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        using TempDaemonDirectories hubDirs = new();
        using TempDaemonDirectories sink0Dirs = new();
        using TempDaemonDirectories sink1Dirs = new();
        using TempDaemonDirectories source0Dirs = new();

        DaemonClusterFactory hubFactory = new(hubDirs, NodeMode.Hub, "hub-0", clusterSecret: _validClusterSecret);
        DaemonClusterFactory sink0Factory = new(
            sink0Dirs,
            NodeMode.Sink,
            "sink-0",
            shardId: 0,
            totalShards: 2,
            backplaneUrl: "http://localhost",
            clusterSecret: _validClusterSecret,
            hubTestServer: hubFactory.Server);
        DaemonClusterFactory sink1Factory = new(
            sink1Dirs,
            NodeMode.Sink,
            "sink-1",
            shardId: 1,
            totalShards: 2,
            backplaneUrl: "http://localhost",
            clusterSecret: _validClusterSecret,
            hubTestServer: hubFactory.Server);
        DaemonClusterFactory source0Factory = new(
            source0Dirs,
            NodeMode.Source,
            "source-0",
            shardId: 0,
            totalShards: 1,
            backplaneUrl: "http://localhost",
            clusterSecret: _validClusterSecret,
            hubTestServer: hubFactory.Server);

        try
        {
            _ = hubFactory.CreateClient();
            _ = sink0Factory.CreateClient();
            _ = sink1Factory.CreateClient();
            _ = source0Factory.CreateClient();

            ClusterNodeRegistry hubRegistry = hubFactory.Services.GetRequiredService<ClusterNodeRegistry>();
            _ = hubRegistry.GetConnectedNodes()
                .Select(static node => node.InstanceId)
                .Should()
                .Contain(["sink-0", "sink-1", "source-0"]);

            Guid wsShard0 = FindWorkspaceForShard(shardId: 0, totalShards: 2);
            Guid wsShard1 = FindWorkspaceForShard(shardId: 1, totalShards: 2);

            IEventBus sink0Bus = sink0Factory.Services.GetRequiredService<IEventBus>();
            IEventBus sink1Bus = sink1Factory.Services.GetRequiredService<IEventBus>();
            IEventBus sourceBus = source0Factory.Services.GetRequiredService<IEventBus>();

            ConcurrentQueue<ClusterInboundChatMessageEvent> sink0Received = new();
            ConcurrentQueue<ClusterInboundChatMessageEvent> sink1Received = new();
            TaskCompletionSource sink0Signal = new(TaskCreationOptions.RunContinuationsAsynchronously);
            TaskCompletionSource sink1Signal = new(TaskCreationOptions.RunContinuationsAsynchronously);

            using IDisposable subSink0 = sink0Bus.Subscribe<ClusterInboundChatMessageEvent>((evt, token) =>
            {
                sink0Received.Enqueue(evt);
                _ = sink0Signal.TrySetResult();
                return ValueTask.CompletedTask;
            });
            using IDisposable subSink1 = sink1Bus.Subscribe<ClusterInboundChatMessageEvent>((evt, token) =>
            {
                sink1Received.Enqueue(evt);
                _ = sink1Signal.TrySetResult();
                return ValueTask.CompletedTask;
            });

            IChatMessagePipeline sourcePipeline = source0Factory.Services.GetRequiredService<IChatMessagePipeline>();

            // Ingest chat on Source for Shard 0 and Shard 1 workspaces.
            ChatMessage msgForShard0 = CreateInboundChatMessage(wsShard0, "msg-shard-0", "!ping");
            ChatMessage msgForShard1 = CreateInboundChatMessage(wsShard1, "msg-shard-1", "!pong");

            _ = await sourcePipeline.ProcessChatMessageAsync(msgForShard0, cancellationToken: ct);
            _ = await sourcePipeline.ProcessChatMessageAsync(msgForShard1, cancellationToken: ct);

            await sink0Signal.Task.WaitAsync(TimeSpan.FromSeconds(15), ct);
            await sink1Signal.Task.WaitAsync(TimeSpan.FromSeconds(15), ct);

            // Allow brief settle window to verify no duplicate deliveries occurred on the wrong shard.
            await Task.Delay(150, ct);

            _ = sink0Received.Should().ContainSingle(e => e.WorkspaceId == wsShard0 && e.MessageId == "msg-shard-0");
            _ = sink1Received.Should().ContainSingle(e => e.WorkspaceId == wsShard1 && e.MessageId == "msg-shard-1");

            // Now verify outbound chat dispatch from Sink 0 routes back to owning Source shard.
            TaskCompletionSource<ClusterOutboundChatDispatchEvent> sourceOutboundSignal = new(TaskCreationOptions.RunContinuationsAsynchronously);
            using IDisposable subSource = sourceBus.Subscribe<ClusterOutboundChatDispatchEvent>((evt, token) =>
            {
                _ = sourceOutboundSignal.TrySetResult(evt);
                return ValueTask.CompletedTask;
            });

            IOutboundChatDispatcher sink0Outbound = sink0Factory.Services.GetRequiredService<IOutboundChatDispatcher>();
            await sink0Outbound.EnqueueAsync(
                new OutboundChatMessage(wsShard0, "twitch", "ch-1", "Pong!", OutboundChatPriority.CommandReply),
                ct);

            ClusterOutboundChatDispatchEvent routedOutbound = await sourceOutboundSignal.Task.WaitAsync(TimeSpan.FromSeconds(15), ct);
            _ = routedOutbound.Message.WorkspaceId.Should().Be(wsShard0);
            _ = routedOutbound.Message.Message.Should().Be("Pong!");
            _ = routedOutbound.OriginInstanceId.Should().Be("sink-0");
        }
        finally
        {
            await DisposeClusterFactoriesAsync(CancellationToken.None, source0Factory, sink1Factory, sink0Factory, hubFactory);
        }
    }

    /// <summary>
    /// Verifies that re-registering an instance with a new SignalR connection identifier replaces
    /// any stale connection entry for that instance so routed envelopes are delivered once.
    /// </summary>
    [Fact]
    [Trait("Member", "ClusterNodeRegistry")]
    public void ClusterNodeRegistry_WhenPeerReconnectsWithNewConnectionId_ReplacesStaleEntryWithZeroDuplicates()
    {
        ClusterNodeRegistry registry = new();
        Guid workspaceId = FindWorkspaceForShard(shardId: 0, totalShards: 2);
        ClusterNodeRegistration sink0 = new("sink-0", NodeMode.Sink, ShardId: 0, TotalShards: 2);

        registry.Register("conn-old", sink0);
        registry.Register("conn-new", sink0);

        ClusterEventEnvelope envelope = new(
            nameof(ClusterInboundChatMessageEvent),
            "{}",
            "source-0",
            ClusterRoutingTarget.OwningSinkShard,
            workspaceId,
            DateTimeOffset.UtcNow);

        IReadOnlyList<string> targets = registry.GetTargetConnectionIds(envelope, senderConnectionId: "conn-source");
        _ = targets.Should().ContainSingle().Which.Should().Be("conn-new");
        _ = registry.GetConnectedNodes().Should().ContainSingle(static node => node.InstanceId == "sink-0");
    }

    /// <summary>
    /// Verifies that <see cref="ClusterRoutingTarget.AllWebNodes"/> targets <see cref="NodeMode.Web"/>,
    /// <see cref="NodeMode.AllInOne"/>, and co-hosted <see cref="NodeMode.Sink"/>, <see cref="NodeMode.Source"/>,
    /// or <see cref="NodeMode.Hub"/> peers with <c>RunsWebFrontend = true</c>, while excluding headless peers.
    /// </summary>
    [Fact]
    [Trait("Member", "ClusterNodeRegistry")]
    public void ClusterNodeRegistry_AllWebNodes_IncludesWebOptInPeersAndExcludesHeadlessPeers()
    {
        ClusterNodeRegistry registry = new();
        registry.Register("conn-web", new ClusterNodeRegistration("web-0", NodeMode.Web, ShardId: 0, TotalShards: 1));
        registry.Register("conn-all", new ClusterNodeRegistration("all-0", NodeMode.AllInOne, ShardId: 0, TotalShards: 1));
        registry.Register("conn-sink-web", new ClusterNodeRegistration("sink-web", NodeMode.Sink, ShardId: 0, TotalShards: 1, RunsWebFrontend: true));
        registry.Register("conn-source-web", new ClusterNodeRegistration("source-web", NodeMode.Source, ShardId: 0, TotalShards: 1, RunsWebFrontend: true));
        registry.Register("conn-hub-web", new ClusterNodeRegistration("hub-web", NodeMode.Hub, ShardId: 0, TotalShards: 1, RunsWebFrontend: true));
        registry.Register("conn-sink-headless", new ClusterNodeRegistration("sink-headless", NodeMode.Sink, ShardId: 0, TotalShards: 1, RunsWebFrontend: false));
        registry.Register("conn-source-headless", new ClusterNodeRegistration("source-headless", NodeMode.Source, ShardId: 0, TotalShards: 1, RunsWebFrontend: false));
        registry.Register("conn-hub-headless", new ClusterNodeRegistration("hub-headless", NodeMode.Hub, ShardId: 0, TotalShards: 1, RunsWebFrontend: false));

        ClusterEventEnvelope envelope = new(
            nameof(ClusterOverlayAlertDispatchEvent),
            "{}",
            "origin-node",
            ClusterRoutingTarget.AllWebNodes,
            Guid.NewGuid(),
            DateTimeOffset.UtcNow);

        IReadOnlyList<string> targets = registry.GetTargetConnectionIds(envelope, senderConnectionId: null);
        _ = targets.Should().BeEquivalentTo(
            ["conn-web", "conn-all", "conn-sink-web", "conn-source-web", "conn-hub-web"]);
    }

    #endregion

    #region MultiWebOverlayFanoutAndCacheInvalidation

    [Fact]
    [Trait("Member", "OverlayClusterBridgeHostedService")]
    public async Task MultiWebPodsAndSink_SyncOverlayPresenceFanoutAlertsAndInvalidateHybridCache()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        using TempDaemonDirectories hubDirs = new();
        using TempDaemonDirectories sinkDirs = new();
        using TempDaemonDirectories web1Dirs = new();
        using TempDaemonDirectories web2Dirs = new();

        DaemonClusterFactory hubFactory = new(hubDirs, NodeMode.Hub, "hub-web", clusterSecret: _validClusterSecret);
        DaemonClusterFactory sinkFactory = new(
            sinkDirs,
            NodeMode.Sink,
            "sink-web-test",
            shardId: 0,
            totalShards: 1,
            backplaneUrl: "http://localhost",
            clusterSecret: _validClusterSecret,
            hubTestServer: hubFactory.Server);
        DaemonClusterFactory web1Factory = new(
            web1Dirs,
            NodeMode.Web,
            "web-pod-1",
            backplaneUrl: "http://localhost",
            clusterSecret: _validClusterSecret,
            hubTestServer: hubFactory.Server);
        DaemonClusterFactory web2Factory = new(
            web2Dirs,
            NodeMode.Web,
            "web-pod-2",
            backplaneUrl: "http://localhost",
            clusterSecret: _validClusterSecret,
            hubTestServer: hubFactory.Server);

        try
        {
            _ = hubFactory.CreateClient();
            _ = sinkFactory.CreateClient();
            _ = web1Factory.CreateClient();
            _ = web2Factory.CreateClient();

            // Seed workspace + overlay + verifier token on Web Pod 2 (representing shared DB state).
            IPanelUserStore web2Users = web2Factory.Services.GetRequiredService<IPanelUserStore>();
            PanelUser owner = await web2Users.CreateUserAsync(
                new PanelUser { DisplayName = "cluster_owner", IsRoot = false, IsGlobalAdmin = false },
                new UserLoginIdentity { ProviderId = "twitch", ProviderUserId = "cluster-owner-1", ProviderUsername = "cluster_owner" },
                ct);
            IWorkspaceStore web2Workspaces = web2Factory.Services.GetRequiredService<IWorkspaceStore>();
            Workspace workspace = await web2Workspaces.CreateWorkspaceAsync(
                new Workspace { OwnerUserId = owner.Id, Name = "ClusterOverlayWs", PrimaryPlatformId = "twitch" },
                new WorkspacePlatform { PlatformId = "twitch", Role = PlatformRole.Primary, PlatformChannelId = "cluster-owner-1" },
                ct);

            IWorkspaceOverlayService web2Overlays = web2Factory.Services.GetRequiredService<IWorkspaceOverlayService>();
            OverlaySaveResult createdOverlay = await web2Overlays.CreateAsync(
                new OverlayCreateRequest(workspace.Id, "Main Alerts", "main-alerts", 1920, 1080),
                ct);
            Guid overlayId = createdOverlay.Overlay!.Id;

            IVerifierTokenService web2Tokens = web2Factory.Services.GetRequiredService<IVerifierTokenService>();
            VerifierTokenCreationResult token = await web2Tokens.CreateTokenAsync(
                new CreateVerifierTokenRequest(workspace.Id, "OBS Browser Source", [VerifierTokenScopes.OverlayView], overlayId),
                ct);

            IOverlayPresenceTracker sinkPresence = sinkFactory.Services.GetRequiredService<IOverlayPresenceTracker>();
            IOverlayPresenceTracker web1Presence = web1Factory.Services.GetRequiredService<IOverlayPresenceTracker>();

            TaskCompletionSource sinkPresenceReceived = new(TaskCreationOptions.RunContinuationsAsynchronously);
            TaskCompletionSource web1PresenceReceived = new(TaskCreationOptions.RunContinuationsAsynchronously);
            sinkPresence.PresenceChanged += (_, args) =>
            {
                if (args.WorkspaceId == workspace.Id && args.WorkspaceVisibleCount > 0)
                {
                    _ = sinkPresenceReceived.TrySetResult();
                }
            };
            web1Presence.PresenceChanged += (_, args) =>
            {
                if (args.WorkspaceId == workspace.Id && args.WorkspaceVisibleCount > 0)
                {
                    _ = web1PresenceReceived.TrySetResult();
                }
            };

            // Connect an OBS client to Web Pod 2's OverlayHub.
            TaskCompletionSource<OverlayAlertDispatchDto> overlayAlertReceived = new(TaskCreationOptions.RunContinuationsAsynchronously);
            HubConnection obsClient = new HubConnectionBuilder()
                .WithUrl(new Uri("http://localhost/hubs/overlay"), options =>
                {
                    options.HttpMessageHandlerFactory = _ => web2Factory.Server.CreateHandler();
                    options.WebSocketFactory = CreateTestServerWebSocketFactory(web2Factory.Server);
                })
                .Build();
            await using (obsClient.ConfigureAwait(false))
            {
                _ = obsClient.On<OverlayAlertDispatchDto>(
                    "OnOverlayAlertAsync",
                    dto => _ = overlayAlertReceived.TrySetResult(dto));

                await obsClient.StartAsync(ct);
                _ = await obsClient.InvokeAsync<OverlaySnapshotDto>("JoinOverlayAsync", overlayId, token.RawToken, false, ct);
                await obsClient.InvokeAsync("ReportVisibilityAsync", overlayId, true, true, ct);

                // Verify OverlayPresenceTracker propagated visibility to both Sink and Web Pod 1!
                await sinkPresenceReceived.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);
                await web1PresenceReceived.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);
                _ = sinkPresence.GetVisibleRendererCount(workspace.Id, overlayId).Should().Be(1);
                _ = web1Presence.GetVisibleRendererCount(workspace.Id, overlayId).Should().Be(1);

                // Trigger an alert via IAnnouncementQueueService on Sink -> Web Pod 2 delivers it to the connected OBS OverlayHub client!
                IAnnouncementQueueService sinkQueue = sinkFactory.Services.GetRequiredService<IAnnouncementQueueService>();
                _ = await sinkQueue.EnqueueAsync(
                    new AnnouncementEnqueueRequest(
                        workspace.Id,
                        "twitch",
                        "ch-1",
                        "cheer",
                        ChannelName: "cluster_owner",
                        ActorUserId: "u-cheer",
                        ActorDisplayName: "CheerFan",
                        OverlayMessage: "Cluster Cheer!",
                        OverlayFile: "cheer.webm",
                        OverlayDurationSeconds: 4.0,
                        OverlayVolume: 0.75,
                        IsTest: true),
                    ct);

                OverlayAlertDispatchDto deliveredAlert = await overlayAlertReceived.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);
                _ = deliveredAlert.WorkspaceId.Should().Be(workspace.Id);
                _ = deliveredAlert.File.Should().Be("cheer.webm");
                _ = deliveredAlert.Message.Should().Be("Cluster Cheer!");

                // Also verify ClusterAnnouncementQueueChangedEvent from Web Pod 1 triggers Sink drain check.
                ConcurrentQueue<ClusterAnnouncementQueueChangedEvent> sinkQueueEvents = new();
                TaskCompletionSource sinkQueueNotified = new(TaskCreationOptions.RunContinuationsAsynchronously);
                IEventBus sinkEventBus = sinkFactory.Services.GetRequiredService<IEventBus>();
                using IDisposable sinkQueueSub = sinkEventBus.Subscribe<ClusterAnnouncementQueueChangedEvent>((evt, cancellationToken) =>
                {
                    sinkQueueEvents.Enqueue(evt);
                    _ = sinkQueueNotified.TrySetResult();
                    return ValueTask.CompletedTask;
                });

                IEventBus web1Bus = web1Factory.Services.GetRequiredService<IEventBus>();
                await web1Bus.PublishAsync(
                    new ClusterAnnouncementQueueChangedEvent(workspace.Id, "default", "approve", "web-pod-1", DateTimeOffset.UtcNow),
                    ct);
                await sinkQueueNotified.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);
                _ = sinkQueueEvents.Should().ContainSingle(e => e.WorkspaceId == workspace.Id && e.ChangeKind == "approve");

                // Verify cross-node HybridCache invalidation from Web Pod 1 -> Web Pod 2.
                HybridCache web1Cache = web1Factory.Services.GetRequiredService<HybridCache>();
                HybridCache web2Cache = web2Factory.Services.GetRequiredService<HybridCache>();
                IClusterCacheInvalidator web1Invalidator = web1Factory.Services.GetRequiredService<IClusterCacheInvalidator>();
                IEventBus web2Bus = web2Factory.Services.GetRequiredService<IEventBus>();

                string cacheKey = $"cmd-cache:{workspace.Id:N}";
                string cacheTag = $"workspace:{workspace.Id:N}:commands";
                int web2FactoryCalls = 0;

                _ = await web1Cache.GetOrCreateAsync(
                    cacheKey,
                    _ => ValueTask.FromResult("v1"),
                    tags: [cacheTag],
                    cancellationToken: ct);

                string initialWeb2 = await web2Cache.GetOrCreateAsync(
                    cacheKey,
                    _ =>
                    {
                        web2FactoryCalls++;
                        return ValueTask.FromResult("v1");
                    },
                    tags: [cacheTag],
                    cancellationToken: ct);
                _ = initialWeb2.Should().Be("v1");
                _ = web2FactoryCalls.Should().Be(1);

                // Second read on Web Pod 2 hits L1 cache (no factory call).
                _ = await web2Cache.GetOrCreateAsync(
                    cacheKey,
                    _ =>
                    {
                        web2FactoryCalls++;
                        return ValueTask.FromResult("v2");
                    },
                    tags: [cacheTag],
                    cancellationToken: ct);
                _ = web2FactoryCalls.Should().Be(1);

                TaskCompletionSource web2Invalidated = new(TaskCreationOptions.RunContinuationsAsynchronously);
                using IDisposable cacheEventSub = web2Bus.Subscribe<CacheTagInvalidatedEvent>((evt, cancellationToken) =>
                {
                    if (string.Equals(evt.Tag, cacheTag, StringComparison.Ordinal))
                    {
                        _ = web2Invalidated.TrySetResult();
                    }

                    return ValueTask.CompletedTask;
                });

                await web1Invalidator.InvalidateTagAsync(cacheTag, ct);
                await web2Invalidated.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);

                // Poll until ClusterCacheInvalidationHostedService's RemoveByTagAsync call completes.
                long invalidationPollStart = TimeProvider.System.GetTimestamp();
                string refreshedWeb2 = string.Empty;
                while (true)
                {
                    refreshedWeb2 = await web2Cache.GetOrCreateAsync(
                        cacheKey,
                        _ =>
                        {
                            web2FactoryCalls++;
                            return ValueTask.FromResult("v2");
                        },
                        tags: [cacheTag],
                        cancellationToken: ct);

                    if (string.Equals(refreshedWeb2, "v2", StringComparison.Ordinal)
                        || TimeProvider.System.GetElapsedTime(invalidationPollStart) >= TimeSpan.FromSeconds(10))
                    {
                        break;
                    }

                    await Task.Delay(10, ct);
                }

                _ = refreshedWeb2.Should().Be("v2");
                _ = web2FactoryCalls.Should().Be(2);
            }
        }
        finally
        {
            await DisposeClusterFactoriesAsync(CancellationToken.None, web2Factory, web1Factory, sinkFactory, hubFactory);
        }
    }

    #endregion

    #region CoHostedHub

    [Fact]
    [Trait("Member", "SignalREventBus")]
    public async Task CoHostedWebHub_ServesUiAndRoutesClusterEventsDirectlyWithConnectedSink()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        using TempDaemonDirectories webHubDirs = new();
        using TempDaemonDirectories sinkDirs = new();

        DaemonClusterFactory coHostedWeb = new(
            webHubDirs,
            NodeMode.Web,
            instanceId: "web-cohosted-hub",
            hostClusterHub: true,
            clusterSecret: _validClusterSecret);
        DaemonClusterFactory sinkFactory = new(
            sinkDirs,
            NodeMode.Sink,
            instanceId: "sink-cohosted-peer",
            shardId: 0,
            totalShards: 1,
            backplaneUrl: "http://localhost",
            clusterSecret: _validClusterSecret,
            hubTestServer: coHostedWeb.Server);
        using TempDaemonDirectories coHostedSinkDirs = new();
        DaemonClusterFactory coHostedSink = new(
            coHostedSinkDirs,
            NodeMode.Sink,
            instanceId: "sink-cohosted-hub",
            hostClusterHub: true,
            clusterSecret: _validClusterSecret);

        try
        {
            using HttpClient webClient = coHostedWeb.CreateClient();

            // Co-hosted Web node serves both Blazor UI and /hubs/cluster-bus.
            HttpResponseMessage homeResp = await webClient.GetAsync(new Uri("/", UriKind.Relative), ct);
            _ = homeResp.StatusCode.Should().Be(HttpStatusCode.OK);

            _ = sinkFactory.CreateClient();

            IEventBus webBus = coHostedWeb.Services.GetRequiredService<IEventBus>();
            IEventBus sinkBus = sinkFactory.Services.GetRequiredService<IEventBus>();

            Guid workspaceId = Guid.NewGuid();
            TaskCompletionSource<CommandsInvalidatedEvent> sinkReceived = new(TaskCreationOptions.RunContinuationsAsynchronously);
            TaskCompletionSource<OverlayControlEvent> webReceived = new(TaskCreationOptions.RunContinuationsAsynchronously);

            using IDisposable sinkSub = sinkBus.Subscribe<CommandsInvalidatedEvent>((evt, cancellationToken) =>
            {
                if (evt.WorkspaceId == workspaceId)
                {
                    _ = sinkReceived.TrySetResult(evt);
                }

                return ValueTask.CompletedTask;
            });
            using IDisposable webSub = webBus.Subscribe<OverlayControlEvent>((evt, cancellationToken) =>
            {
                if (evt.WorkspaceId == workspaceId)
                {
                    _ = webReceived.TrySetResult(evt);
                }

                return ValueTask.CompletedTask;
            });

            await webBus.PublishAsync(new CommandsInvalidatedEvent(workspaceId), ct);
            _ = await sinkReceived.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);

            await sinkBus.PublishAsync(
                new OverlayControlEvent(workspaceId, Guid.NewGuid(), "show_layer", "alert-box", true, null, false, DateTimeOffset.UtcNow),
                ct);
            OverlayControlEvent deliveredToWeb = await webReceived.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);
            _ = deliveredToWeb.TargetId.Should().Be("alert-box");

            // Also verify a Sink with --no-web and --host-cluster-hub serves /hubs/cluster-bus + health probes without Blazor UI.
            using HttpClient sinkHubClient = coHostedSink.CreateClient();

            HttpResponseMessage sinkHome = await sinkHubClient.GetAsync(new Uri("/", UriKind.Relative), ct);
            HttpResponseMessage sinkHealth = await sinkHubClient.GetAsync(new Uri("/healthz", UriKind.Relative), ct);
            using HttpRequestMessage sinkNegotiate = new(HttpMethod.Post, new Uri("/hubs/cluster-bus/negotiate?negotiateVersion=1", UriKind.Relative));
            sinkNegotiate.Headers.Add(ClusterAuthenticationValidator.ClusterSecretHeaderName, _validClusterSecret);
            HttpResponseMessage sinkHubResp = await sinkHubClient.SendAsync(sinkNegotiate, ct);

            _ = sinkHome.StatusCode.Should().Be(HttpStatusCode.NotFound);
            _ = sinkHealth.StatusCode.Should().Be(HttpStatusCode.OK);
            _ = sinkHubResp.StatusCode.Should().Be(HttpStatusCode.OK);
        }
        finally
        {
            await DisposeClusterFactoriesAsync(CancellationToken.None, coHostedSink, sinkFactory, coHostedWeb);
        }
    }

    [Fact]
    [Trait("Member", "SignalREventBus")]
    public async Task SingleShardSink_WithHostWebAndHostClusterHub_CoHostsWebOverlayHubAndClusterBusWithConnectedSource()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        using TempDaemonDirectories sinkDirs = new();
        using TempDaemonDirectories sourceDirs = new();

        DaemonClusterFactory coHostedSink = new(
            sinkDirs,
            NodeMode.Sink,
            instanceId: "sink-web-hub",
            shardId: 0,
            totalShards: 1,
            hostClusterHub: true,
            hostWebFrontend: true,
            clusterSecret: _validClusterSecret);
        DaemonClusterFactory sourceFactory = new(
            sourceDirs,
            NodeMode.Source,
            instanceId: "source-peer-0",
            shardId: 0,
            totalShards: 1,
            backplaneUrl: "http://localhost",
            clusterSecret: _validClusterSecret,
            hubTestServer: coHostedSink.Server);

        try
        {
            using HttpClient sinkClient = coHostedSink.CreateClient();

            HttpResponseMessage homeResp = await sinkClient.GetAsync(new Uri("/", UriKind.Relative), ct);
            _ = homeResp.StatusCode.Should().Be(HttpStatusCode.OK);

            using HttpRequestMessage negotiateReq = new(HttpMethod.Post, new Uri("/hubs/cluster-bus/negotiate?negotiateVersion=1", UriKind.Relative));
            negotiateReq.Headers.Add(ClusterAuthenticationValidator.ClusterSecretHeaderName, _validClusterSecret);
            HttpResponseMessage negotiateResp = await sinkClient.SendAsync(negotiateReq, ct);
            _ = negotiateResp.StatusCode.Should().Be(HttpStatusCode.OK);

            _ = sourceFactory.CreateClient();

            ClusterNodeRegistry sinkRegistry = coHostedSink.Services.GetRequiredService<ClusterNodeRegistry>();
            _ = sinkRegistry.GetConnectedNodes()
                .Select(static node => node.InstanceId)
                .Should()
                .Contain("source-peer-0");

            IPanelUserStore sinkUsers = coHostedSink.Services.GetRequiredService<IPanelUserStore>();
            PanelUser owner = await sinkUsers.CreateUserAsync(
                new PanelUser { DisplayName = "sink_cohost_owner", IsRoot = false, IsGlobalAdmin = false },
                new UserLoginIdentity { ProviderId = "twitch", ProviderUserId = "sink-cohost-1", ProviderUsername = "sink_cohost_owner" },
                ct);
            IWorkspaceStore sinkWorkspaces = coHostedSink.Services.GetRequiredService<IWorkspaceStore>();
            Workspace workspace = await sinkWorkspaces.CreateWorkspaceAsync(
                new Workspace { OwnerUserId = owner.Id, Name = "SinkCoHostWs", PrimaryPlatformId = "twitch" },
                new WorkspacePlatform { PlatformId = "twitch", Role = PlatformRole.Primary, PlatformChannelId = "sink-cohost-1" },
                ct);

            IWorkspaceOverlayService sinkOverlays = coHostedSink.Services.GetRequiredService<IWorkspaceOverlayService>();
            OverlaySaveResult createdOverlay = await sinkOverlays.CreateAsync(
                new OverlayCreateRequest(workspace.Id, "Main Alerts", "main-alerts", 1920, 1080),
                ct);
            Guid overlayId = createdOverlay.Overlay!.Id;

            IVerifierTokenService sinkTokens = coHostedSink.Services.GetRequiredService<IVerifierTokenService>();
            VerifierTokenCreationResult token = await sinkTokens.CreateTokenAsync(
                new CreateVerifierTokenRequest(workspace.Id, "OBS Browser Source", [VerifierTokenScopes.OverlayView], overlayId),
                ct);

            TaskCompletionSource<OverlayAlertDispatchDto> overlayAlertReceived = new(TaskCreationOptions.RunContinuationsAsynchronously);
            HubConnection obsClient = new HubConnectionBuilder()
                .WithUrl(new Uri("http://localhost/hubs/overlay"), options =>
                {
                    options.HttpMessageHandlerFactory = _ => coHostedSink.Server.CreateHandler();
                    options.WebSocketFactory = CreateTestServerWebSocketFactory(coHostedSink.Server);
                })
                .Build();
            await using (obsClient.ConfigureAwait(false))
            {
                _ = obsClient.On<OverlayAlertDispatchDto>(
                    "OnOverlayAlertAsync",
                    dto => _ = overlayAlertReceived.TrySetResult(dto));

                await obsClient.StartAsync(ct);
                _ = await obsClient.InvokeAsync<OverlaySnapshotDto>("JoinOverlayAsync", overlayId, token.RawToken, false, ct);
                await obsClient.InvokeAsync("ReportVisibilityAsync", overlayId, true, true, ct);

                IAnnouncementQueueService sinkQueue = coHostedSink.Services.GetRequiredService<IAnnouncementQueueService>();
                _ = await sinkQueue.EnqueueAsync(
                    new AnnouncementEnqueueRequest(
                        workspace.Id,
                        "twitch",
                        "ch-1",
                        "cheer",
                        ChannelName: "sink_cohost_owner",
                        ActorUserId: "u-cheer",
                        ActorDisplayName: "CheerFan",
                        OverlayMessage: "CoHosted Sink Alert!",
                        OverlayFile: "cheer.webm",
                        OverlayDurationSeconds: 4.0,
                        OverlayVolume: 0.75,
                        IsTest: true),
                    ct);

                OverlayAlertDispatchDto deliveredAlert = await overlayAlertReceived.Task.WaitAsync(TimeSpan.FromSeconds(10), ct);
                _ = deliveredAlert.WorkspaceId.Should().Be(workspace.Id);
                _ = deliveredAlert.Message.Should().Be("CoHosted Sink Alert!");
            }

            IEventBus sinkBus = coHostedSink.Services.GetRequiredService<IEventBus>();
            IEventBus sourceBus = sourceFactory.Services.GetRequiredService<IEventBus>();

            TaskCompletionSource<ClusterInboundChatMessageEvent> sinkInboundSignal = new(TaskCreationOptions.RunContinuationsAsynchronously);
            using IDisposable sinkInboundSub = sinkBus.Subscribe<ClusterInboundChatMessageEvent>((evt, cancellationToken) =>
            {
                if (evt.WorkspaceId == workspace.Id && evt.MessageId == "msg-cohost-1")
                {
                    _ = sinkInboundSignal.TrySetResult(evt);
                }

                return ValueTask.CompletedTask;
            });

            TaskCompletionSource<ClusterOutboundChatDispatchEvent> sourceOutboundSignal = new(TaskCreationOptions.RunContinuationsAsynchronously);
            using IDisposable sourceOutboundSub = sourceBus.Subscribe<ClusterOutboundChatDispatchEvent>((evt, cancellationToken) =>
            {
                if (evt.Message.WorkspaceId == workspace.Id)
                {
                    _ = sourceOutboundSignal.TrySetResult(evt);
                }

                return ValueTask.CompletedTask;
            });

            IChatMessagePipeline sourcePipeline = sourceFactory.Services.GetRequiredService<IChatMessagePipeline>();
            _ = await sourcePipeline.ProcessChatMessageAsync(
                CreateInboundChatMessage(workspace.Id, "msg-cohost-1", "!hello"),
                cancellationToken: ct);

            ClusterInboundChatMessageEvent routedInbound = await sinkInboundSignal.Task.WaitAsync(TimeSpan.FromSeconds(15), ct);
            _ = routedInbound.MessageId.Should().Be("msg-cohost-1");

            IOutboundChatDispatcher sinkOutbound = coHostedSink.Services.GetRequiredService<IOutboundChatDispatcher>();
            await sinkOutbound.EnqueueAsync(
                new OutboundChatMessage(workspace.Id, "twitch", "ch-1", "Hi from co-hosted sink!", OutboundChatPriority.CommandReply),
                ct);

            ClusterOutboundChatDispatchEvent routedOutbound = await sourceOutboundSignal.Task.WaitAsync(TimeSpan.FromSeconds(15), ct);
            _ = routedOutbound.Message.Message.Should().Be("Hi from co-hosted sink!");
            _ = routedOutbound.OriginInstanceId.Should().Be("sink-web-hub");
        }
        finally
        {
            await DisposeClusterFactoriesAsync(CancellationToken.None, sourceFactory, coHostedSink);
        }
    }

    #endregion

    private static Guid FindWorkspaceForShard(int shardId, int totalShards)
    {
        for (int i = 1; i < 10_000; i++)
        {
            Guid candidate = new(i, 0, 0, 0, 0, 0, 0, 0, 0, 0, 1);
            if (DefaultWorkspaceShardRouter.ComputeShardForWorkspace(candidate, totalShards) == shardId)
            {
                return candidate;
            }
        }

        throw new InvalidOperationException($"Could not locate workspace GUID for shard {shardId}/{totalShards}.");
    }

    private static ChatMessage CreateInboundChatMessage(Guid workspaceId, string messageId, string rawText) =>
        new(
            workspaceId,
            "twitch",
            messageId,
            new ChatUser("twitch", "user-1", "viewer1", "Viewer1", PlatformUserDesignations.Subscriber),
            new ChatChannel(workspaceId, "twitch", "ch-1", "broadcaster"),
            rawText,
            DateTimeOffset.UtcNow);

    private static Func<WebSocketConnectionContext, CancellationToken, ValueTask<System.Net.WebSockets.WebSocket>> CreateTestServerWebSocketFactory(
        TestServer server) =>
        async (context, cancellationToken) =>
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

    private static async Task DisposeClusterFactoriesAsync(
        CancellationToken cancellationToken,
        params DaemonClusterFactory[] factories)
    {
        foreach (DaemonClusterFactory factory in factories)
        {
            SignalREventBus? bus = factory.Services.GetService<SignalREventBus>();
            if (bus is not null)
            {
                await bus.StopAsync(cancellationToken).ConfigureAwait(false);
            }
        }

        foreach (DaemonClusterFactory factory in factories)
        {
            await factory.DisposeAsync().ConfigureAwait(false);
        }
    }

    private sealed class TestServerClusterConnectionConfigurator(TestServer hubTestServer) : IClusterHubConnectionConfigurator
    {
        public void Configure(HttpConnectionOptions options)
        {
            options.HttpMessageHandlerFactory = _ => hubTestServer.CreateHandler();
            options.WebSocketFactory = CreateTestServerWebSocketFactory(hubTestServer);
        }
    }

    private sealed class TempDaemonDirectories : IDisposable
    {
        public TempDaemonDirectories()
        {
            this.Root = Path.Combine(Path.GetTempPath(), $"sa-cluster-test-{Guid.NewGuid():N}");
            this.ConfigDir = Path.Combine(this.Root, "config");
            this.DataDir = Path.Combine(this.Root, "data");
            this.LogDir = Path.Combine(this.Root, "logs");
            this.PluginsDir = Path.Combine(this.Root, "plugins");
            this.BackupDir = Path.Combine(this.Root, "backups");
        }

        public string Root { get; }

        public string ConfigDir { get; }

        public string DataDir { get; }

        public string LogDir { get; }

        public string PluginsDir { get; }

        public string BackupDir { get; }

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
        string? trustedCertThumbprints = null,
        TestServer? hubTestServer = null) : WebApplicationFactory<Program>
    {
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
            _ = builder.UseSetting("Bootstrap:Node:ShardId", shardId.ToString(System.Globalization.CultureInfo.InvariantCulture));
            _ = builder.UseSetting("Bootstrap:Node:TotalShards", totalShards.ToString(System.Globalization.CultureInfo.InvariantCulture));
            _ = builder.UseSetting("Bootstrap:Node:HostClusterHub", hostClusterHub ? "true" : "false");
            _ = builder.UseSetting("Bootstrap:Node:HostWebFrontend", hostWebFrontend ? "true" : "false");
            _ = builder.UseSetting("Bootstrap:Sentry:Enabled", "false");

            if (!string.IsNullOrWhiteSpace(backplaneUrl))
            {
                _ = builder.UseSetting("Bootstrap:Node:SignalRBackplaneUrl", backplaneUrl);
            }

            if (!string.IsNullOrWhiteSpace(clusterSecret))
            {
                _ = builder.UseSetting("Bootstrap:Node:ClusterSharedSecret", clusterSecret);
            }

            if (!string.IsNullOrWhiteSpace(trustedCertThumbprints))
            {
                _ = builder.UseSetting("Bootstrap:Node:TrustedClusterCertThumbprints", trustedCertThumbprints);
            }

            if (hubTestServer is not null)
            {
                _ = builder.ConfigureServices(services =>
                {
                    _ = services.RemoveAll<IClusterHubConnectionConfigurator>();
                    _ = services.AddSingleton<IClusterHubConnectionConfigurator>(
                        new TestServerClusterConnectionConfigurator(hubTestServer));
                });
            }
        }
    }
}
