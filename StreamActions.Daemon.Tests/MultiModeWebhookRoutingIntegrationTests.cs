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
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http.Connections.Client;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using StreamActions.Core.Auth;
using StreamActions.Core.Entities.Auth;
using StreamActions.Core.Entities.Workspaces;
using StreamActions.Core.Plugins;
using StreamActions.Core.Workspaces;
using StreamActions.Twitch.UI.EventSub;
using StreamActions.Web.Cluster;
using StreamActions.Web.Hubs;
using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using Xunit;

namespace StreamActions.Daemon.Tests;

/// <summary>
/// Multi-mode <see cref="WebApplicationFactory{TEntryPoint}"/> integration tests verifying
/// source-only webhook mounting under <c>/webhooks/*</c> and end-to-end signed webhook forwarding
/// from a headless <see cref="NodeMode.Source"/> node strictly to the owning <see cref="NodeMode.Sink"/> shard.
/// </summary>
[Collection("SentrySdk")]
public sealed class MultiModeWebhookRoutingIntegrationTests
{
    /// <summary>
    /// Valid 256-bit+ shared secret used for cluster SignalR authentication across test hosts.
    /// </summary>
    private const string _validClusterSecret = "cluster-shared-secret-256-bit-minimum-key-0123456789abcdef";

    /// <summary>
    /// Shared HMAC-SHA256 signing secret for Twitch EventSub webhook notifications in cluster forwarding tests.
    /// </summary>
    private const string _twitchWebhookSecret = "cluster-eventsub-webhook-signing-secret-12345";

    #region MultiModeWebhookExposure

    /// <summary>
    /// Verifies that headless <see cref="NodeMode.Source"/> (<c>--no-web</c>) exposes plugin webhook, health, and metrics endpoints
    /// while leaving Blazor pages, external trigger APIs, and UI SignalR hubs unmapped (<c>404</c>).
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous test execution.</returns>
    [Fact]
    [Trait("Member", "MapPluginWebhookEndpoints")]
    public async Task SourceNoWeb_MapsWebhooksHealthAndMetrics_AndReturns404ForWebUiApisAndHubs()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Guid workspaceId = Guid.NewGuid();
        Guid conduitId = Guid.NewGuid();
        using TempDaemonDirectories dirs = new();
        using DaemonModeFactory factory = new(dirs, NodeMode.Source, $"source-noweb-{Guid.NewGuid():N}", noWeb: true);
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage twitchEventSub = await PostEmptyJsonAsync(client, $"/webhooks/twitch/eventsub/{workspaceId:D}", ct);
        using HttpResponseMessage twitchConduit = await PostEmptyJsonAsync(client, $"/webhooks/twitch/conduit/{conduitId:D}/0", ct);
        using HttpResponseMessage integrations = await PostEmptyJsonAsync(client, $"/webhooks/integrations/{workspaceId:D}/kofi", ct);
        using HttpResponseMessage health = await client.GetAsync(new Uri("/healthz", UriKind.Relative), ct);
        using HttpResponseMessage ready = await client.GetAsync(new Uri("/readyz", UriKind.Relative), ct);
        using HttpResponseMessage metrics = await client.GetAsync(new Uri("/metrics", UriKind.Relative), ct);

        using HttpResponseMessage home = await client.GetAsync(new Uri("/", UriKind.Relative), ct);
        using HttpResponseMessage adminSettings = await client.GetAsync(new Uri("/admin/settings", UriKind.Relative), ct);
        using HttpResponseMessage externalTrigger = await PostEmptyJsonAsync(client, $"/api/v1/workspaces/{workspaceId:D}/triggers/test", ct);
        using HttpResponseMessage overlayHub = await client.PostAsync(
            new Uri("/hubs/overlay/negotiate?negotiateVersion=1", UriKind.Relative),
            null,
            ct);

        _ = twitchEventSub.StatusCode.Should().NotBe(HttpStatusCode.NotFound);
        _ = twitchConduit.StatusCode.Should().NotBe(HttpStatusCode.NotFound);
        _ = integrations.StatusCode.Should().NotBe(HttpStatusCode.NotFound);
        _ = health.StatusCode.Should().Be(HttpStatusCode.OK);
        _ = ready.StatusCode.Should().Be(HttpStatusCode.OK);
        _ = metrics.StatusCode.Should().Be(HttpStatusCode.OK);

        _ = home.StatusCode.Should().Be(HttpStatusCode.NotFound);
        _ = adminSettings.StatusCode.Should().Be(HttpStatusCode.NotFound);
        _ = externalTrigger.StatusCode.Should().Be(HttpStatusCode.NotFound);
        _ = overlayHub.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    /// <summary>
    /// Verifies that <see cref="NodeMode.Web"/> serves the panel, trigger API, and SignalR hubs while returning <c>404</c> on <c>/webhooks/*</c>.
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous test execution.</returns>
    [Fact]
    [Trait("Member", "MapStreamActionsWeb")]
    public async Task WebMode_ServesPanelApiAndSignalR_AndReturns404ForWebhooks()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Guid workspaceId = Guid.NewGuid();
        using TempDaemonDirectories dirs = new();
        using DaemonModeFactory factory = new(dirs, NodeMode.Web, $"web-only-{Guid.NewGuid():N}", noWeb: false);
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage home = await client.GetAsync(new Uri("/", UriKind.Relative), ct);
        using HttpResponseMessage externalTrigger = await PostEmptyJsonAsync(client, $"/api/v1/workspaces/{workspaceId:D}/triggers/test", ct);
        using HttpResponseMessage overlayHub = await client.PostAsync(
            new Uri("/hubs/overlay/negotiate?negotiateVersion=1", UriKind.Relative),
            null,
            ct);
        using HttpResponseMessage twitchWebhook = await PostEmptyJsonAsync(client, $"/webhooks/twitch/eventsub/{workspaceId:D}", ct);
        using HttpResponseMessage integrationsWebhook = await PostEmptyJsonAsync(client, $"/webhooks/integrations/{workspaceId:D}/kofi", ct);

        _ = home.StatusCode.Should().Be(HttpStatusCode.OK);
        _ = externalTrigger.StatusCode.Should().NotBe(HttpStatusCode.NotFound);
        _ = overlayHub.StatusCode.Should().NotBe(HttpStatusCode.NotFound);
        _ = twitchWebhook.StatusCode.Should().Be(HttpStatusCode.NotFound);
        _ = integrationsWebhook.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    /// <summary>
    /// Verifies that <see cref="NodeMode.AllInOne"/> serves both <c>/webhooks/*</c> and the Blazor Web frontend.
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous test execution.</returns>
    [Fact]
    [Trait("Member", "MapStreamActionsWeb")]
    public async Task AllInOneMode_ServesBothWebhooksAndWebFrontend()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Guid workspaceId = Guid.NewGuid();
        using TempDaemonDirectories dirs = new();
        using DaemonModeFactory factory = new(dirs, NodeMode.AllInOne, $"all-in-one-{Guid.NewGuid():N}", noWeb: false);
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage home = await client.GetAsync(new Uri("/", UriKind.Relative), ct);
        using HttpResponseMessage twitchWebhook = await PostEmptyJsonAsync(client, $"/webhooks/twitch/eventsub/{workspaceId:D}", ct);
        using HttpResponseMessage integrationsWebhook = await PostEmptyJsonAsync(client, $"/webhooks/integrations/{workspaceId:D}/kofi", ct);

        _ = home.StatusCode.Should().Be(HttpStatusCode.OK);
        _ = twitchWebhook.StatusCode.Should().NotBe(HttpStatusCode.NotFound);
        _ = integrationsWebhook.StatusCode.Should().NotBe(HttpStatusCode.NotFound);
    }

    /// <summary>
    /// Verifies that <see cref="NodeMode.Sink"/> and <see cref="NodeMode.Hub"/> nodes do not map <c>/webhooks/*</c>.
    /// </summary>
    /// <param name="mode">The non-source node mode under test.</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous test execution.</returns>
    [Theory]
    [Trait("Member", "MapPluginWebhookEndpoints")]
    [InlineData(NodeMode.Sink)]
    [InlineData(NodeMode.Hub)]
    public async Task NonSourceModes_Return404ForWebhooks(NodeMode mode)
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Guid workspaceId = Guid.NewGuid();
        using TempDaemonDirectories dirs = new();
        using DaemonModeFactory factory = new(
            dirs,
            mode,
            $"{mode}-{Guid.NewGuid():N}",
            noWeb: true,
            clusterSecret: mode == NodeMode.Hub ? _validClusterSecret : null);
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage twitchWebhook = await PostEmptyJsonAsync(client, $"/webhooks/twitch/eventsub/{workspaceId:D}", ct);
        using HttpResponseMessage integrationsWebhook = await PostEmptyJsonAsync(client, $"/webhooks/integrations/{workspaceId:D}/kofi", ct);

        _ = twitchWebhook.StatusCode.Should().Be(HttpStatusCode.NotFound);
        _ = integrationsWebhook.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    #endregion

    #region EndToEndWebhookForwarding

    /// <summary>
    /// Verifies that a signed Twitch EventSub webhook POST received by a headless <see cref="NodeMode.Source"/> node
    /// for a workspace owned by <see cref="NodeMode.Sink"/> shard 1 is forwarded across <see cref="ClusterEventBusHub"/>
    /// strictly to shard 1 and never delivered to shard 0.
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous test execution.</returns>
    [Fact]
    [Trait("Member", "MapPluginWebhookEndpoints")]
    public async Task SignedTwitchWebhook_OnHeadlessSourceNode_ForwardsStrictlyToOwningSinkShard()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using TempDaemonDirectories hubDirs = new();
        using TempDaemonDirectories sink0Dirs = new();
        using TempDaemonDirectories sink1Dirs = new();
        using TempDaemonDirectories source0Dirs = new();

        DaemonModeFactory hubFactory = new(hubDirs, NodeMode.Hub, "hub-wh", noWeb: true, clusterSecret: _validClusterSecret);
        DaemonModeFactory sink0Factory = new(
            sink0Dirs,
            NodeMode.Sink,
            "sink-wh-0",
            noWeb: true,
            shardId: 0,
            totalShards: 2,
            backplaneUrl: "http://localhost",
            clusterSecret: _validClusterSecret,
            hubTestServer: hubFactory.Server);
        DaemonModeFactory sink1Factory = new(
            sink1Dirs,
            NodeMode.Sink,
            "sink-wh-1",
            noWeb: true,
            shardId: 1,
            totalShards: 2,
            backplaneUrl: "http://localhost",
            clusterSecret: _validClusterSecret,
            hubTestServer: hubFactory.Server);
        DaemonModeFactory source0Factory = new(
            source0Dirs,
            NodeMode.Source,
            "source-wh-0",
            noWeb: true,
            shardId: 0,
            totalShards: 1,
            backplaneUrl: "http://localhost",
            clusterSecret: _validClusterSecret,
            hubTestServer: hubFactory.Server,
            configureServices: static services => _ = services.Configure<TwitchEventSubWebhookOptions>(static options =>
            {
                options.Enabled = true;
                options.Secret = _twitchWebhookSecret;
            }));

        try
        {
            _ = hubFactory.CreateClient();
            _ = sink0Factory.CreateClient();
            _ = sink1Factory.CreateClient();
            using HttpClient sourceClient = source0Factory.CreateClient();

            ClusterNodeRegistry hubRegistry = hubFactory.Services.GetRequiredService<ClusterNodeRegistry>();
            _ = hubRegistry.GetConnectedNodes()
                .Select(static node => node.InstanceId)
                .Should()
                .Contain(["sink-wh-0", "sink-wh-1", "source-wh-0"]);

            Guid wsShard0 = FindWorkspaceForShard(shardId: 0, totalShards: 2);
            Guid wsShard1 = FindWorkspaceForShard(shardId: 1, totalShards: 2);

            IPanelUserStore sourceUsers = source0Factory.Services.GetRequiredService<IPanelUserStore>();
            PanelUser owner = await sourceUsers.CreateUserAsync(
                new PanelUser { DisplayName = "webhook_owner", IsRoot = false, IsGlobalAdmin = false },
                new UserLoginIdentity { ProviderId = "twitch", ProviderUserId = "webhook-owner-1", ProviderUsername = "webhook_owner" },
                ct);
            IWorkspaceStore sourceWorkspaces = source0Factory.Services.GetRequiredService<IWorkspaceStore>();
            _ = await sourceWorkspaces.CreateWorkspaceAsync(
                new Workspace { Id = wsShard0, OwnerUserId = owner.Id, Name = "WebhookWs0", PrimaryPlatformId = "twitch" },
                new WorkspacePlatform { PlatformId = "twitch", Role = PlatformRole.Primary, PlatformChannelId = "1001" },
                ct);
            _ = await sourceWorkspaces.CreateWorkspaceAsync(
                new Workspace { Id = wsShard1, OwnerUserId = owner.Id, Name = "WebhookWs1", PrimaryPlatformId = "twitch" },
                new WorkspacePlatform { PlatformId = "twitch", Role = PlatformRole.Primary, PlatformChannelId = "1002" },
                ct);

            IEventBus sink0Bus = sink0Factory.Services.GetRequiredService<IEventBus>();
            IEventBus sink1Bus = sink1Factory.Services.GetRequiredService<IEventBus>();

            ConcurrentQueue<NormalizedPlatformEvent> sink0Events = new();
            ConcurrentQueue<NormalizedPlatformEvent> sink1Events = new();
            TaskCompletionSource sink1Signal = new(TaskCreationOptions.RunContinuationsAsynchronously);
            TaskCompletionSource sink0SentinelSignal = new(TaskCreationOptions.RunContinuationsAsynchronously);

            using IDisposable subSink0 = sink0Bus.Subscribe<NormalizedPlatformEvent>((evt, token) =>
            {
                sink0Events.Enqueue(evt);
                if (evt.WorkspaceId == wsShard0)
                {
                    _ = sink0SentinelSignal.TrySetResult();
                }

                return ValueTask.CompletedTask;
            });
            using IDisposable subSink1 = sink1Bus.Subscribe<NormalizedPlatformEvent>((evt, token) =>
            {
                sink1Events.Enqueue(evt);
                if (evt.WorkspaceId == wsShard1)
                {
                    _ = sink1Signal.TrySetResult();
                }

                return ValueTask.CompletedTask;
            });

            DateTimeOffset now = DateTimeOffset.UtcNow;
            string shard1MessageId = Guid.NewGuid().ToString("D");
            string shard0MessageId = Guid.NewGuid().ToString("D");

            using HttpRequestMessage shard1Request = CreateSignedTwitchFollowRequest(wsShard1, shard1MessageId, now, _twitchWebhookSecret);
            using HttpResponseMessage shard1Response = await sourceClient.SendAsync(shard1Request, ct);
            _ = shard1Response.StatusCode.Should().Be(HttpStatusCode.Accepted);

            // Send a follow-up signed webhook for shard 0 so FIFO Hub delivery proves shard 0 did not receive shard 1's event.
            using HttpRequestMessage shard0Request = CreateSignedTwitchFollowRequest(wsShard0, shard0MessageId, now, _twitchWebhookSecret);
            using HttpResponseMessage shard0Response = await sourceClient.SendAsync(shard0Request, ct);
            _ = shard0Response.StatusCode.Should().Be(HttpStatusCode.Accepted);

            await Task.WhenAll(
                sink1Signal.Task.WaitAsync(TimeSpan.FromSeconds(15), ct),
                sink0SentinelSignal.Task.WaitAsync(TimeSpan.FromSeconds(15), ct));

            _ = sink1Events.Should().ContainSingle(e => e.WorkspaceId == wsShard1 && e.MessageId == shard1MessageId)
                .And.NotContain(e => e.WorkspaceId == wsShard0);
            _ = sink0Events.Should().ContainSingle(e => e.WorkspaceId == wsShard0 && e.MessageId == shard0MessageId)
                .And.NotContain(e => e.WorkspaceId == wsShard1);
        }
        finally
        {
            await DisposeFactoriesAsync(CancellationToken.None, source0Factory, sink1Factory, sink0Factory, hubFactory);
        }
    }

    #endregion

    /// <summary>
    /// Posts an empty JSON object payload while disposing the request content deterministically.
    /// </summary>
    /// <param name="client">The target HTTP client.</param>
    /// <param name="path">The relative request path.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The HTTP response message.</returns>
    private static async Task<HttpResponseMessage> PostEmptyJsonAsync(
        HttpClient client,
        string path,
        CancellationToken cancellationToken)
    {
        using StringContent content = new("{}", Encoding.UTF8, "application/json");
        return await client.PostAsync(new Uri(path, UriKind.Relative), content, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Creates an HMAC-SHA256-signed Twitch EventSub <c>channel.follow</c> notification HTTP request.
    /// </summary>
    /// <param name="workspaceId">The target workspace identifier.</param>
    /// <param name="messageId">The unique EventSub message identifier.</param>
    /// <param name="timestamp">The message timestamp header value.</param>
    /// <param name="secret">The webhook signing secret.</param>
    /// <returns>The signed <see cref="HttpRequestMessage"/>.</returns>
    private static HttpRequestMessage CreateSignedTwitchFollowRequest(
        Guid workspaceId,
        string messageId,
        DateTimeOffset timestamp,
        string secret)
    {
        string timestampString = timestamp.UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture);
        string body = $$"""
            {
              "subscription": {
                "id": "11111111-1111-1111-1111-111111111111",
                "type": "channel.follow",
                "version": "2",
                "status": "enabled"
              },
              "event": {
                "broadcaster_user_id": "1001",
                "broadcaster_user_login": "host",
                "user_id": "2002",
                "user_login": "follower",
                "user_name": "Follower",
                "followed_at": "{{timestampString}}"
              }
            }
            """;

        byte[] bodyBytes = Encoding.UTF8.GetBytes(body);
        using IncrementalHash hmac = IncrementalHash.CreateHMAC(HashAlgorithmName.SHA256, Encoding.UTF8.GetBytes(secret));
        hmac.AppendData(Encoding.UTF8.GetBytes(messageId));
        hmac.AppendData(Encoding.UTF8.GetBytes(timestampString));
        hmac.AppendData(bodyBytes);
        string signature = "sha256=" + Convert.ToHexStringLower(hmac.GetHashAndReset());

        HttpRequestMessage request = new(HttpMethod.Post, new Uri($"/webhooks/twitch/eventsub/{workspaceId:D}", UriKind.Relative))
        {
            Content = new ByteArrayContent(bodyBytes),
        };
        request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
        request.Headers.Add("Twitch-Eventsub-Message-Id", messageId);
        request.Headers.Add("Twitch-Eventsub-Message-Timestamp", timestampString);
        request.Headers.Add("Twitch-Eventsub-Message-Signature", signature);
        request.Headers.Add("Twitch-Eventsub-Message-Type", "notification");
        request.Headers.Add("Twitch-Eventsub-Subscription-Type", "channel.follow");
        request.Headers.Add("Twitch-Eventsub-Subscription-Version", "2");
        return request;
    }

    /// <summary>
    /// Finds a deterministic workspace <see cref="Guid"/> that routes to <paramref name="shardId"/>.
    /// </summary>
    /// <param name="shardId">The target shard index.</param>
    /// <param name="totalShards">The total shard count.</param>
    /// <returns>A matching workspace <see cref="Guid"/>.</returns>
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

    /// <summary>
    /// Gracefully stops any active <see cref="SignalREventBus"/> instances and disposes test host factories.
    /// </summary>
    /// <param name="cancellationToken">A token to monitor for shutdown cancellation.</param>
    /// <param name="factories">The factories to stop and dispose.</param>
    /// <returns>A <see cref="Task"/> completing once all factories are disposed.</returns>
    private static async Task DisposeFactoriesAsync(
        CancellationToken cancellationToken,
        params DaemonModeFactory[] factories)
    {
        foreach (DaemonModeFactory factory in factories)
        {
            SignalREventBus? bus = factory.Services.GetService<SignalREventBus>();
            if (bus is not null)
            {
                await bus.StopAsync(cancellationToken).ConfigureAwait(false);
            }
        }

        foreach (DaemonModeFactory factory in factories)
        {
            await factory.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Configures SignalR client connections to target an in-memory <see cref="TestServer"/>.
    /// </summary>
    /// <param name="hubTestServer">The target Hub <see cref="TestServer"/>.</param>
    private sealed class TestServerClusterConnectionConfigurator(TestServer hubTestServer) : IClusterHubConnectionConfigurator
    {
        /// <inheritdoc/>
        public void Configure(HttpConnectionOptions options)
        {
            options.HttpMessageHandlerFactory = _ => hubTestServer.CreateHandler();
            options.WebSocketFactory = async (context, cancellationToken) =>
            {
                WebSocketClient wsClient = hubTestServer.CreateWebSocketClient();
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
    }

    /// <summary>
    /// Ephemeral isolated directory layout for a test daemon instance.
    /// </summary>
    private sealed class TempDaemonDirectories : IDisposable
    {
        /// <summary>
        /// Initializes a new instance of the <see cref="TempDaemonDirectories"/> class.
        /// </summary>
        public TempDaemonDirectories()
        {
            this.Root = Path.Combine(Path.GetTempPath(), $"sa-webhook-mode-test-{Guid.NewGuid():N}");
            this.ConfigDir = Path.Combine(this.Root, "config");
            this.DataDir = Path.Combine(this.Root, "data");
            this.LogDir = Path.Combine(this.Root, "logs");
            this.PluginsDir = Path.Combine(this.Root, "plugins");
            this.BackupDir = Path.Combine(this.Root, "backups");
        }

        /// <summary>
        /// Gets the temporary root directory.
        /// </summary>
        public string Root { get; }

        /// <summary>
        /// Gets the node configuration directory.
        /// </summary>
        public string ConfigDir { get; }

        /// <summary>
        /// Gets the node data directory.
        /// </summary>
        public string DataDir { get; }

        /// <summary>
        /// Gets the node log directory.
        /// </summary>
        public string LogDir { get; }

        /// <summary>
        /// Gets the node plugins directory.
        /// </summary>
        public string PluginsDir { get; }

        /// <summary>
        /// Gets the node backup directory.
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
    /// Configures an in-memory <see cref="WebApplicationFactory{TEntryPoint}"/> for a specific <see cref="NodeMode"/>.
    /// </summary>
    /// <param name="dirs">Isolated node directories.</param>
    /// <param name="mode">The node operational mode.</param>
    /// <param name="instanceId">The unique instance identifier.</param>
    /// <param name="noWeb">Whether <c>--no-web</c> is enabled.</param>
    /// <param name="shardId">The zero-based static shard identifier.</param>
    /// <param name="totalShards">The total static shard count.</param>
    /// <param name="backplaneUrl">Optional SignalR backplane Hub URL.</param>
    /// <param name="clusterSecret">Optional cluster shared secret.</param>
    /// <param name="hubTestServer">Optional in-memory Hub test server.</param>
    /// <param name="configureServices">Optional additional DI configuration callback.</param>
    private sealed class DaemonModeFactory(
        TempDaemonDirectories dirs,
        NodeMode mode,
        string instanceId,
        bool noWeb,
        int shardId = 0,
        int totalShards = 1,
        string? backplaneUrl = null,
        string? clusterSecret = null,
        TestServer? hubTestServer = null,
        Action<IServiceCollection>? configureServices = null) : WebApplicationFactory<Program>
    {
        /// <inheritdoc/>
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            _ = builder.UseEnvironment("Testing");
            _ = builder.ConfigureLogging(static logging => logging.ClearProviders());
            _ = builder.UseSetting("NoWeb", noWeb ? "true" : "false");
            _ = builder.UseSetting("Bootstrap:Paths:ConfigDir", dirs.ConfigDir);
            _ = builder.UseSetting("Bootstrap:Paths:DataDir", dirs.DataDir);
            _ = builder.UseSetting("Bootstrap:Paths:LogDir", dirs.LogDir);
            _ = builder.UseSetting("Bootstrap:Paths:PluginsDir", dirs.PluginsDir);
            _ = builder.UseSetting("Bootstrap:Paths:BackupDir", dirs.BackupDir);
            _ = builder.UseSetting("Bootstrap:Node:Mode", mode.ToString());
            _ = builder.UseSetting("Bootstrap:Node:InstanceId", instanceId);
            _ = builder.UseSetting("Bootstrap:Node:ShardId", shardId.ToString(CultureInfo.InvariantCulture));
            _ = builder.UseSetting("Bootstrap:Node:TotalShards", totalShards.ToString(CultureInfo.InvariantCulture));
            _ = builder.UseSetting("Bootstrap:Sentry:Enabled", "false");

            if (!string.IsNullOrWhiteSpace(backplaneUrl))
            {
                _ = builder.UseSetting("Bootstrap:Node:SignalRBackplaneUrl", backplaneUrl);
            }

            if (!string.IsNullOrWhiteSpace(clusterSecret))
            {
                _ = builder.UseSetting("Bootstrap:Node:ClusterSharedSecret", clusterSecret);
            }

            if (hubTestServer is not null || configureServices is not null)
            {
                _ = builder.ConfigureServices(services =>
                {
                    if (hubTestServer is not null)
                    {
                        _ = services.RemoveAll<IClusterHubConnectionConfigurator>();
                        _ = services.AddSingleton<IClusterHubConnectionConfigurator>(
                            new TestServerClusterConnectionConfigurator(hubTestServer));
                    }

                    configureServices?.Invoke(services);
                });
            }
        }
    }
}
