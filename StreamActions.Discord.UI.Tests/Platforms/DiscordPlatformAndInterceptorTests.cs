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
using Microsoft.Extensions.Time.Testing;
using StreamActions.Abstractions.Messaging;
using StreamActions.Abstractions.Permissions;
using StreamActions.Abstractions.Platforms;
using StreamActions.Abstractions.Plugins;
using StreamActions.Discord.Gateway;
using StreamActions.Discord.Gateway.Events;
using StreamActions.Discord.Interactions;
using StreamActions.Discord.Models;
using StreamActions.Discord.Permissions;
using StreamActions.Discord.RateLimiting;
using StreamActions.Discord.UI.Abstractions;
using StreamActions.Discord.UI.Actions;
using StreamActions.Discord.UI.Platforms;
using StreamActions.Discord.UI.Plugins;
using StreamActions.Discord.UI.Services;
using StreamActions.Discord.UI.Tests.TestDoubles;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using Xunit;

namespace StreamActions.Discord.UI.Tests.Platforms;

/// <summary>
/// Offline unit and Kestrel loopback tests for <see cref="DiscordPlatformOAuthProvider"/>,
/// <see cref="DiscordGuildOnboardingService"/>, <see cref="DiscordWorkspaceSessionProvider"/>,
/// <see cref="DiscordChatPlatform"/>, and <see cref="DiscordOutboundChatInterceptor"/>.
/// </summary>
public sealed class DiscordPlatformAndInterceptorTests
{
    private static readonly string[] _oauthScopes = ["identify", "guilds"];

    /// <summary>
    /// Generous wait budget for loopback Kestrel Gateway handshakes and asynchronous rebalance transitions under heavy parallel CI load.
    /// </summary>
    private static readonly TimeSpan _gatewayWaitTimeout = TimeSpan.FromSeconds(20);

    /// <summary>
    /// Polling interval used while awaiting asynchronous state convergence in <see cref="WaitUntilAsync"/>.
    /// </summary>
    private static readonly TimeSpan _waitPollInterval = TimeSpan.FromMilliseconds(25);

    #region Helper Builders

    private static DiscordPlatformContextBundle CreatePlatformContext(
        Uri baseUri,
        StubPermissionService? permissions = null,
        StubPlatformSessionCredentialProvider? credentials = null,
        InMemoryWorkspacePlatformRegistry? registry = null,
        InMemoryWorkspaceKeyValueStore? kvStore = null,
        FakeTimeProvider? clock = null,
        DiscordPluginOptions? pluginOptions = null,
        Uri? gatewayUri = null)
    {
        FakeTimeProvider time = clock ?? new FakeTimeProvider(new DateTimeOffset(2026, 6, 15, 12, 0, 0, TimeSpan.Zero));
        InMemoryWorkspaceKeyValueStore store = kvStore ?? new InMemoryWorkspaceKeyValueStore();
        InMemoryWorkspacePlatformRegistry platformRegistry = registry ?? new InMemoryWorkspacePlatformRegistry();
        InMemoryPlatformRoleRosterSync rosterSync = new();
        StubPermissionService permService = permissions ?? new StubPermissionService();
        StubPlatformSessionCredentialProvider credProvider = credentials ?? new StubPlatformSessionCredentialProvider();
        DiscordRateLimiter rateLimiter = new(new DiscordRateLimitOptions { TimeProvider = time });
        DiscordOAuthEndpointOptions endpoints = new()
        {
            ApiBaseUri = baseUri,
            AuthorizeEndpoint = new Uri(baseUri, "/oauth2/authorize"),
            TokenEndpoint = new Uri(baseUri, "/oauth2/token"),
            RevokeEndpoint = new Uri(baseUri, "/oauth2/token/revoke"),
            GatewayUri = gatewayUri,
        };

        DiscordWorkspaceSessionProvider sessionProvider = new(
            credProvider,
            rateLimiter,
            permService,
            endpoints,
            httpClientFactory: null,
            explicitHttpClient: null,
            timeProvider: time);

        DiscordWebhookGuardService webhookGuard = new();
        DiscordRoleMappingService roleMapping = new(store, rosterSync);
        DiscordMessageCacheService messageCache = new(permService, time);
        DiscordAuditLogService auditLog = new(store, messageCache, sessionProvider, new DiscordPluginOptions(), time);
        StubPlatformEngagementBridge engagementBridge = new();
        RecordingOutboundChatDispatcher outbound = new();
        RecordingInboundChatIngress inbound = new();
        RecordingPlatformEventCoordinator eventCoordinator = new();
        TestCommandDispatcher commandDispatcher = new();
        StubModerationEvaluator modEvaluator = new();
        TestNodeTopology nodeTopology = new() { TotalShards = 4 };
        DiscordSlashCommandSyncService slashSync = new(store, sessionProvider, engagementBridge);

        DiscordCommunityAutomationService communityAutomation = new(
            store,
            auditLog,
            sessionProvider,
            modEvaluator,
            eventCoordinator,
            time);

        DiscordRolePanelService rolePanel = new(store, sessionProvider);
        DiscordInteractionRouterService interactionRouter = new(
            slashSync,
            rolePanel,
            sessionProvider,
            roleMapping,
            engagementBridge,
            commandDispatcher,
            eventCoordinator,
            timeProvider: time);

        DiscordChatRelayService relay = new(store, webhookGuard, sessionProvider, modEvaluator, outbound);

        return new DiscordPlatformContextBundle(
            Time: time,
            Store: store,
            Registry: platformRegistry,
            Permissions: permService,
            Credentials: credProvider,
            RateLimiter: rateLimiter,
            SessionProvider: sessionProvider,
            MessageCache: messageCache,
            AuditLog: auditLog,
            CommunityAutomation: communityAutomation,
            EventCoordinator: eventCoordinator,
            InboundIngress: inbound,
            InteractionRouter: interactionRouter,
            RolePanel: rolePanel,
            RoleMapping: roleMapping,
            Relay: relay,
            NodeTopology: nodeTopology,
            Endpoints: endpoints,
            PluginOptions: pluginOptions ?? new DiscordPluginOptions());
    }

    private sealed record DiscordPlatformContextBundle(
        FakeTimeProvider Time,
        InMemoryWorkspaceKeyValueStore Store,
        InMemoryWorkspacePlatformRegistry Registry,
        StubPermissionService Permissions,
        StubPlatformSessionCredentialProvider Credentials,
        DiscordRateLimiter RateLimiter,
        DiscordWorkspaceSessionProvider SessionProvider,
        DiscordMessageCacheService MessageCache,
        DiscordAuditLogService AuditLog,
        DiscordCommunityAutomationService CommunityAutomation,
        RecordingPlatformEventCoordinator EventCoordinator,
        RecordingInboundChatIngress InboundIngress,
        DiscordInteractionRouterService InteractionRouter,
        DiscordRolePanelService RolePanel,
        DiscordRoleMappingService RoleMapping,
        DiscordChatRelayService Relay,
        TestNodeTopology NodeTopology,
        DiscordOAuthEndpointOptions Endpoints,
        DiscordPluginOptions PluginOptions)
    {
        public DiscordChatPlatform CreatePlatform(
            INodeTopology? nodeTopology = null,
            IWorkspaceShardRouter? shardRouter = null,
            IPlatformShardLeaseStore? platformShardLeaseStore = null,
            IPartitionLeaseCoordinator? partitionLeaseCoordinator = null) => new(
            this.SessionProvider,
            this.Registry,
            this.MessageCache,
            this.AuditLog,
            this.CommunityAutomation,
            this.InteractionRouter,
            this.RolePanel,
            this.RoleMapping,
            this.Relay,
            this.InboundIngress,
            this.EventCoordinator,
            this.Permissions,
            nodeTopology: nodeTopology ?? this.NodeTopology,
            shardRouter: shardRouter,
            endpointOptions: this.Endpoints,
            pluginOptions: this.PluginOptions,
            timeProvider: this.Time,
            platformShardLeaseStore: platformShardLeaseStore,
            partitionLeaseCoordinator: partitionLeaseCoordinator);

        /// <summary>
        /// Captures a Discord Gateway IDENTIFY payload after sending Hello over an in-process WebSocket.
        /// </summary>
        /// <param name="socket">The accepted server-side WebSocket.</param>
        /// <param name="cancellationToken">A token to abort waiting during server shutdown.</param>
        /// <returns>The captured IDENTIFY JSON payload, or <see langword="null"/> if the socket closed first.</returns>
        public static async Task<string?> HandleGatewayHelloAndCaptureIdentifyAsync(
            WebSocket socket,
            CancellationToken cancellationToken = default)
        {
            byte[] hello = Encoding.UTF8.GetBytes("{\"op\":10,\"d\":{\"heartbeat_interval\":30000}}");
            await socket.SendAsync(hello, WebSocketMessageType.Text, endOfMessage: true, cancellationToken).ConfigureAwait(false);

            byte[] buffer = new byte[4096];
            string? identify = null;
            while (socket.State == WebSocketState.Open)
            {
                WebSocketReceiveResult result;
                try
                {
                    result = await socket.ReceiveAsync(buffer, cancellationToken).ConfigureAwait(false);
                }
                catch (WebSocketException)
                {
                    break;
                }
                catch (OperationCanceledException)
                {
                    break;
                }

                if (result.MessageType == WebSocketMessageType.Close)
                {
                    break;
                }

                if (result.Count > 0)
                {
                    identify = Encoding.UTF8.GetString(buffer, 0, result.Count);
                    break;
                }
            }

            return identify;
        }

        /// <summary>
        /// Keeps a mocked Gateway WebSocket open until closed by the client or aborted by server shutdown.
        /// </summary>
        /// <param name="socket">The accepted server-side WebSocket.</param>
        /// <param name="cancellationToken">A token to abort draining during server shutdown.</param>
        /// <returns>A <see cref="Task"/> completing once the WebSocket closes or is aborted.</returns>
        public static async Task DrainGatewayWebSocketAsync(
            WebSocket socket,
            CancellationToken cancellationToken = default)
        {
            byte[] buffer = new byte[4096];
            while (socket.State == WebSocketState.Open)
            {
                try
                {
                    WebSocketReceiveResult result = await socket.ReceiveAsync(buffer, cancellationToken).ConfigureAwait(false);
                    if (result.MessageType == WebSocketMessageType.Close)
                    {
                        if (socket.State == WebSocketState.CloseReceived)
                        {
                            try
                            {
                                await socket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "Closing", cancellationToken).ConfigureAwait(false);
                            }
                            catch (WebSocketException)
                            {
                            }
                            catch (InvalidOperationException)
                            {
                            }
                            catch (OperationCanceledException)
                            {
                            }
                        }

                        break;
                    }
                }
                catch (WebSocketException)
                {
                    break;
                }
                catch (OperationCanceledException)
                {
                    break;
                }
            }
        }

        /// <summary>
        /// Extracts the <c>[shardId, numShards]</c> tuple from a Discord Gateway IDENTIFY payload.
        /// </summary>
        public static (int ShardId, int NumShards) ParseIdentifyShardTuple(string payload)
        {
            using JsonDocument doc = JsonDocument.Parse(payload);
            JsonElement shard = doc.RootElement.GetProperty("d").GetProperty("shard");
            return (shard[0].GetInt32(), shard[1].GetInt32());
        }
    }

    /// <summary>
    /// Polls <paramref name="condition"/> using a monotonic clock until it returns <see langword="true"/> or <paramref name="timeout"/> elapses.
    /// </summary>
    /// <param name="condition">The asynchronous predicate representing the expected converged state.</param>
    /// <param name="timeout">The maximum wait duration before throwing <see cref="TimeoutException"/>.</param>
    /// <param name="description">A short label identifying the awaited state transition in timeout failures.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="Task"/> completing once <paramref name="condition"/> returns <see langword="true"/>.</returns>
    /// <exception cref="TimeoutException"><paramref name="condition"/> did not return <see langword="true"/> within <paramref name="timeout"/>.</exception>
    private static async Task WaitUntilAsync(
        Func<CancellationToken, ValueTask<bool>> condition,
        TimeSpan timeout,
        string description,
        CancellationToken cancellationToken)
    {
        long startedAt = Stopwatch.GetTimestamp();
        while (!await condition(cancellationToken).ConfigureAwait(false))
        {
            if (Stopwatch.GetElapsedTime(startedAt) >= timeout)
            {
                throw new TimeoutException($"Timed out after {timeout} waiting for {description}.");
            }

            await Task.Delay(_waitPollInterval, cancellationToken).ConfigureAwait(false);
        }
    }

    #endregion Helper Builders

    #region DiscordPlatformOAuthProvider

    [Fact]
    [Trait("Member", nameof(DiscordPlatformOAuthProvider.BuildAuthorizationUri))]
    public void BuildAuthAndBotInviteUrisIncludeExpectedParameters()
    {
        DiscordPlatformOAuthProvider provider = new(new DiscordOAuthEndpointOptions());
        _ = provider.PlatformId.Should().Be("discord");
        _ = provider.DefaultLoginScopes.Should().Equal("identify");
        _ = provider.DefaultBroadcasterScopes.Should().Equal("identify", "guilds");
        _ = provider.DefaultBotScopes.Should().Equal("bot", "applications.commands");

        Uri authUri = provider.BuildAuthorizationUri(
            "app-123",
            new Uri("https://panel.example.com/callback"),
            scopes: null,
            state: "state-abc",
            codeChallenge: "challenge-xyz");

        _ = authUri.AbsoluteUri.Should().Contain("client_id=app-123");
        _ = authUri.AbsoluteUri.Should().Contain("state=state-abc");
        _ = authUri.AbsoluteUri.Should().Contain("code_challenge=challenge-xyz");
        _ = authUri.AbsoluteUri.Should().Contain("code_challenge_method=S256");

        Uri inviteUri = provider.BuildBotInviteUri(
            "app-123",
            new Uri("https://panel.example.com/bot-done"),
            DiscordPermissions.Administrator,
            guildId: "111111111111111111",
            disableGuildSelect: true,
            state: "bot-state");

        _ = inviteUri.AbsoluteUri.Should().Contain("guild_id=111111111111111111");
        _ = inviteUri.AbsoluteUri.Should().Contain("disable_guild_select=true");
        _ = inviteUri.AbsoluteUri.Should().Contain("scope=bot%20applications.commands");
    }

    [Fact]
    [Trait("Member", nameof(DiscordPlatformOAuthProvider.ExchangeCodeAsync))]
    public async Task OAuthExchangeRefreshValidateAndRevokeWorkOverKestrel()
    {
        KestrelMockServer mock = await KestrelMockServer.StartAsync(async context =>
        {
            string path = context.Request.Path.Value ?? string.Empty;
            if (path.EndsWith("/oauth2/token", StringComparison.Ordinal))
            {
                await KestrelMockServer.WriteJsonAsync(context, 200, new
                {
                    access_token = "tok-access-1",
                    refresh_token = "tok-refresh-1",
                    token_type = "Bearer",
                    expires_in = 3600,
                    scope = "identify guilds",
                }).ConfigureAwait(false);
                return;
            }

            if (path.EndsWith("/oauth2/@me", StringComparison.Ordinal))
            {
                string? auth = context.Request.Headers.Authorization.ToString();
                if (string.Equals(auth, "Bearer bad-token", StringComparison.Ordinal))
                {
                    context.Response.StatusCode = 401;
                    return;
                }

                await KestrelMockServer.WriteJsonAsync(context, 200, new
                {
                    application = new { id = "999000111222333444" },
                    user = new { id = "888000111222333444", username = "tester", global_name = "Tester" },
                    scopes = _oauthScopes,
                    expires = DateTimeOffset.UtcNow.AddHours(1),
                }).ConfigureAwait(false);
                return;
            }

            if (path.EndsWith("/oauth2/token/revoke", StringComparison.Ordinal))
            {
                context.Response.StatusCode = 200;
                return;
            }

            context.Response.StatusCode = 404;
        });

        await using (mock.ConfigureAwait(false))
        {
            FakeTimeProvider clock = new(new DateTimeOffset(2026, 6, 15, 12, 0, 0, TimeSpan.Zero));
            DiscordPlatformOAuthProvider provider = new(
                new DiscordOAuthEndpointOptions
                {
                    ApiBaseUri = mock.BaseUri,
                    AuthorizeEndpoint = new Uri(mock.BaseUri, "/oauth2/authorize"),
                    TokenEndpoint = new Uri(mock.BaseUri, "/oauth2/token"),
                    RevokeEndpoint = new Uri(mock.BaseUri, "/oauth2/token/revoke"),
                },
                timeProvider: clock);

            PlatformOAuthTokenResult exchanged = await provider.ExchangeCodeAsync(
                "app-123",
                "secret-xyz",
                "code-99",
                new Uri("https://panel.example.com/callback"),
                codeVerifier: "verifier-123456789012345678901234567890123456",
                cancellationToken: TestContext.Current.CancellationToken);

            _ = exchanged.AccessToken.Should().Be("tok-access-1");
            _ = exchanged.PlatformUserId.Should().Be("888000111222333444");
            _ = exchanged.ExpiresAtUtc.Should().Be(clock.GetUtcNow().AddSeconds(3600));

            PlatformOAuthTokenResult refreshed = await provider.RefreshTokenAsync(
                "app-123",
                "secret-xyz",
                "tok-refresh-1",
                TestContext.Current.CancellationToken);
            _ = refreshed.AccessToken.Should().Be("tok-access-1");

            PlatformTokenValidationResult valid = await provider.ValidateTokenAsync("tok-access-1", TestContext.Current.CancellationToken);
            _ = valid.IsValid.Should().BeTrue();
            _ = valid.PlatformUsername.Should().Be("tester");

            PlatformTokenValidationResult invalid = await provider.ValidateTokenAsync("bad-token", TestContext.Current.CancellationToken);
            _ = invalid.IsValid.Should().BeFalse();

            await provider.RevokeTokenWithSecretAsync("app-123", "secret-xyz", "tok-access-1", TestContext.Current.CancellationToken);
            await provider.RevokeTokenAsync("app-123", "tok-access-1", TestContext.Current.CancellationToken);
            _ = mock.CapturedRequests.Should().Contain(r => r.PathAndQuery.EndsWith("/oauth2/token/revoke", StringComparison.Ordinal));
        }
    }

    #endregion DiscordPlatformOAuthProvider

    #region DiscordGuildOnboardingService & DiscordWorkspaceSessionProvider

    [Fact]
    [Trait("Member", nameof(DiscordGuildOnboardingService.BindGuildAsync))]
    public async Task BindGuildStrictlyEnforcesPrimaryAndAddonFeatureGatesAndStoresGuildId()
    {
        Guid workspaceId = Guid.NewGuid();
        InMemoryWorkspacePlatformRegistry registry = new();
        StubPermissionService permissions = new() { DefaultAllow = false };
        DiscordGuildOnboardingService onboarding = new(registry, permissions);

        DiscordGuildOnboardingResult deniedPrimary = await onboarding.BindGuildAsync(
            workspaceId,
            PlatformRole.Primary,
            "111111111111111111",
            "My Guild",
            cancellationToken: TestContext.Current.CancellationToken);
        _ = deniedPrimary.Succeeded.Should().BeFalse();
        _ = deniedPrimary.ErrorReason.Should().Contain(BuiltInPermissionKeys.FeaturePlatformDiscordStandalone);

        permissions.SetPermission(BuiltInPermissionKeys.FeaturePlatformDiscordStandalone, true);
        DiscordGuildOnboardingResult allowedPrimary = await onboarding.BindGuildAsync(
            workspaceId,
            PlatformRole.Primary,
            "111111111111111111",
            "My Guild",
            cancellationToken: TestContext.Current.CancellationToken);
        _ = allowedPrimary.Succeeded.Should().BeTrue();

        WorkspacePlatformAttachment? byChannel = await onboarding.FindWorkspaceByGuildAsync(
            "111111111111111111",
            TestContext.Current.CancellationToken);
        _ = byChannel.Should().NotBeNull();
        _ = byChannel!.PlatformChannelId.Should().Be("111111111111111111");
        _ = byChannel.Role.Should().Be(PlatformRole.Primary);

        DiscordGuildOnboardingResult deniedAddon = await onboarding.BindGuildAsync(
            workspaceId,
            PlatformRole.Addon,
            "222222222222222222",
            "Addon Guild",
            cancellationToken: TestContext.Current.CancellationToken);
        _ = deniedAddon.Succeeded.Should().BeFalse();
        _ = deniedAddon.ErrorReason.Should().Contain(BuiltInPermissionKeys.FeatureAddonDiscord);

        permissions.SetPermission(BuiltInPermissionKeys.FeatureAddonDiscord, true);
        DiscordGuildOnboardingResult allowedAddon = await onboarding.BindGuildAsync(
            workspaceId,
            PlatformRole.Addon,
            "222222222222222222",
            "Addon Guild",
            cancellationToken: TestContext.Current.CancellationToken);
        _ = allowedAddon.Succeeded.Should().BeTrue();
    }

    [Fact]
    [Trait("Member", nameof(DiscordWorkspaceSessionProvider.GetSessionAsync))]
    public async Task SessionProviderResolvesRootAndCustomBotAndConfiguresRateLimitBucket()
    {
        Guid workspaceId = Guid.NewGuid();
        StubPermissionService permissions = new()
        {
            Quotas = WorkspaceResourceQuotas.DefaultBaseline with { MaxDiscordRestRequestsPerMinute = 75 },
        };
        StubPlatformSessionCredentialProvider credentials = new();
        DiscordRateLimiter rateLimiter = new();
        DiscordWorkspaceSessionProvider provider = new(
            credentials,
            rateLimiter,
            permissions,
            new DiscordOAuthEndpointOptions(),
            httpClientFactory: null,
            explicitHttpClient: null);

        credentials.SetDiscordBotCredentials(workspaceId, "111111111111111111", "root-bot-token", "999111222333444555");

        DiscordWorkspaceSessionLease? rootLease = await provider.GetSessionAsync(workspaceId, TestContext.Current.CancellationToken);
        _ = rootLease.Should().NotBeNull();
        await using (rootLease!.ConfigureAwait(false))
        {
            _ = rootLease.BotToken.Should().Be("root-bot-token");
            _ = rootLease.ScopeWorkspaceId.Should().BeNull();
            _ = rootLease.GuildId.Should().Be("111111111111111111");
            _ = rootLease.ApplicationId.Should().Be("999111222333444555");

            _ = rateLimiter.RemoveWorkspaceLimit(rootLease.WorkspaceRateLimitKey).Should().BeTrue();
        }
    }

    #endregion DiscordGuildOnboardingService & DiscordWorkspaceSessionProvider

    #region DiscordChatPlatform

    [Fact]
    [Trait("Member", nameof(DiscordChatPlatform))]
    public async Task ChatPlatformCapabilitiesIntentsShardingAndRestActionsMatchContract()
    {
        KestrelMockServer mock = await KestrelMockServer.StartAsync(async context =>
        {
            string path = context.Request.Path.Value ?? string.Empty;
            if (path.Contains("/messages", StringComparison.Ordinal) && context.Request.Method == "POST")
            {
                await KestrelMockServer.WriteJsonAsync(context, 200, new { id = "7001", channel_id = "222222222222222222", content = "ok" }).ConfigureAwait(false);
                return;
            }

            if (path.Contains("/members/", StringComparison.Ordinal) && context.Request.Method == "PATCH")
            {
                await KestrelMockServer.WriteJsonAsync(context, 200, new { user = new { id = "333333333333333333" } }).ConfigureAwait(false);
                return;
            }

            context.Response.StatusCode = 204;
        });

        await using (mock.ConfigureAwait(false))
        {
            Guid workspaceId = Guid.NewGuid();
            DiscordPlatformContextBundle bundle = CreatePlatformContext(
                mock.BaseUri,
                pluginOptions: new DiscordPluginOptions { AllowMessageContentIntentByDefault = false });
            bundle.Permissions.SetPermission(BuiltInPermissionKeys.FeatureDiscordMessageCache, false);
            await bundle.CommunityAutomation.SaveModerationConfigAsync(workspaceId, new DiscordModerationConfig(Enabled: false), TestContext.Current.CancellationToken);

            bundle.Credentials.SetDiscordBotCredentials(workspaceId, "111111111111111111", "bot-tok", "999000");

            await bundle.Registry.UpsertPlatformAttachmentAsync(workspaceId, "discord", PlatformRole.Primary, "111111111111111111", cancellationToken: TestContext.Current.CancellationToken);

            DiscordChatPlatform platform = bundle.CreatePlatform();
            await using (platform.ConfigureAwait(false))
            {
                _ = platform.PlatformId.Should().Be("discord");
                _ = platform.MaxMessageLength.Should().Be(2000);
                _ = platform.Capabilities.HasFlag(PlatformCapabilities.PrimaryWorkspace).Should().BeTrue();
                _ = platform.Capabilities.HasFlag(PlatformCapabilities.WorkspaceAddon).Should().BeTrue();
                _ = platform.Capabilities.HasFlag(PlatformCapabilities.Chat).Should().BeTrue();
                _ = platform.Capabilities.HasFlag(PlatformCapabilities.SlashCommands).Should().BeTrue();
                _ = platform.Capabilities.HasFlag(PlatformCapabilities.Moderation).Should().BeTrue();
                _ = platform.Capabilities.HasFlag(PlatformCapabilities.PlatformManagedSharding).Should().BeTrue();
                _ = platform.Capabilities.HasFlag(PlatformCapabilities.Streaming).Should().BeFalse();
                _ = platform.SupportsDynamicShardScaling.Should().BeFalse();

                // MessageContent intent stays disabled when moderation + message cache are both disabled
                (DiscordGatewayIntents noMcIntents, bool noMc) = await platform.ComputeWorkspaceIntentsAsync(workspaceId, TestContext.Current.CancellationToken);
                _ = noMc.Should().BeFalse();
                _ = noMcIntents.HasFlag(DiscordGatewayIntents.GuildPresences).Should().BeFalse();
                _ = noMcIntents.HasFlag(DiscordGatewayIntents.MessageContent).Should().BeFalse();

                // Enabling FeatureDiscordMessageCache opts into MessageContent without ever requesting GuildPresences
                bundle.Permissions.SetPermission(BuiltInPermissionKeys.FeatureDiscordMessageCache, true);
                (DiscordGatewayIntents mcIntents, bool withMc) = await platform.ComputeWorkspaceIntentsAsync(workspaceId, TestContext.Current.CancellationToken);
                _ = withMc.Should().BeTrue();
                _ = mcIntents.HasFlag(DiscordGatewayIntents.MessageContent).Should().BeTrue();
                _ = mcIntents.HasFlag(DiscordGatewayIntents.GuildPresences).Should().BeFalse();

                // Shard calculation formula: (guild_id >> 22) % num_shards
                _ = platform.GetShardIndexForGuild("111111111111111111").Should().Be((int)((111111111111111111UL >> 22) % 4UL));

                await platform.SendMessageAsync(workspaceId, "222222222222222222", "Hello guild", cancellationToken: TestContext.Current.CancellationToken);
                await platform.DeleteMessageAsync(workspaceId, "222222222222222222", "7001", TestContext.Current.CancellationToken);
                await platform.TimeoutUserAsync(workspaceId, "222222222222222222", "333333333333333333", TimeSpan.FromMinutes(5), "Spam", TestContext.Current.CancellationToken);
                await platform.BanUserAsync(workspaceId, "222222222222222222", "333333333333333333", "Severe", TestContext.Current.CancellationToken);

                _ = mock.CapturedRequests.Should().Contain(r => r.Method == "POST" && r.PathAndQuery.Contains("/channels/222222222222222222/messages", StringComparison.Ordinal));
                _ = mock.CapturedRequests.Should().Contain(r => r.Method == "DELETE" && r.PathAndQuery.Contains("/messages/7001", StringComparison.Ordinal));
                _ = mock.CapturedRequests.Should().Contain(r => r.Method == "PATCH" && r.PathAndQuery.Contains("/members/333333333333333333", StringComparison.Ordinal));
                _ = mock.CapturedRequests.Should().Contain(r => r.Method == "PUT" && r.PathAndQuery.Contains("/bans/333333333333333333", StringComparison.Ordinal));

                // Dispatch MESSAGE_CREATE, THREAD_CREATE, VOICE_STATE_UPDATE
                DiscordGatewayDispatchEvent created = new()
                {
                    EventName = "MESSAGE_CREATE",
                    ParsedEvent = new DiscordMessage
                    {
                        Id = "9001",
                        GuildId = "111111111111111111",
                        ChannelId = "222222222222222222",
                        Content = "Hello from Discord",
                        Author = new DiscordUser { Id = "444444444444444444", Username = "viewer1" },
                    },
                };
                await platform.HandleGatewayDispatchAsync(
                    knownWorkspaceId: null,
                    created,
                    TestContext.Current.CancellationToken);

                _ = bundle.InboundIngress.Messages.Should().ContainSingle(m => m.MessageId == "9001" && m.PlatformId == "discord");
                _ = bundle.MessageCache.TryGetMessage(workspaceId, "9001").Should().NotBeNull();

                await platform.HandleGatewayDispatchAsync(
                    knownWorkspaceId: null,
                    new DiscordGatewayDispatchEvent
                    {
                        EventName = "THREAD_CREATE",
                        ParsedEvent = new DiscordChannel { Id = "9901", GuildId = "111111111111111111", Name = "Discussion", OwnerId = "444444444444444444" },
                    },
                    TestContext.Current.CancellationToken);

                await platform.HandleGatewayDispatchAsync(
                    knownWorkspaceId: null,
                    new DiscordGatewayDispatchEvent
                    {
                        EventName = "VOICE_STATE_UPDATE",
                        ParsedEvent = new DiscordVoiceState { GuildId = "111111111111111111", ChannelId = "5501", UserId = "444444444444444444", SelfMute = true },
                    },
                    TestContext.Current.CancellationToken);

                _ = bundle.EventCoordinator.Events.Select(e => e.EventType).Should().Contain([DiscordTriggerIds.ThreadCreated, DiscordTriggerIds.VoiceStateUpdated]);
            }
        }
    }

    [Fact]
    [Trait("Member", nameof(DiscordChatPlatform.HandleGatewayDispatchAsync))]
    public async Task ChatPlatformDispatchesModerationMemberReactionBulkDeleteAndAuditEvents()
    {
        KestrelMockServer mock = await KestrelMockServer.StartAsync(async context =>
        {
            string path = context.Request.Path.Value ?? string.Empty;
            if (path.Contains("/messages", StringComparison.Ordinal) && context.Request.Method == "POST")
            {
                await KestrelMockServer.WriteJsonAsync(context, 200, new { id = "7002", channel_id = "222222222222222222", content = "ok" }).ConfigureAwait(false);
                return;
            }

            if (path.Contains("/members/", StringComparison.Ordinal) && context.Request.Method == "PATCH")
            {
                await KestrelMockServer.WriteJsonAsync(context, 200, new { user = new { id = "333333333333333333" } }).ConfigureAwait(false);
                return;
            }

            context.Response.StatusCode = 204;
        });

        await using (mock.ConfigureAwait(false))
        {
            Guid workspaceId = Guid.NewGuid();
            DiscordPlatformContextBundle bundle = CreatePlatformContext(mock.BaseUri);
            bundle.Credentials.SetDiscordBotCredentials(workspaceId, "111111111111111111", "bot-tok", "999000");
            await bundle.Registry.UpsertPlatformAttachmentAsync(workspaceId, "discord", PlatformRole.Primary, "111111111111111111", cancellationToken: TestContext.Current.CancellationToken);
            await bundle.AuditLog.SaveConfigAsync(
                workspaceId,
                new DiscordAuditLogConfig
                {
                    Enabled = true,
                    AuditChannelId = "222222222222222299",
                    LogMessageEdits = true,
                    LogMessageDeletes = true,
                    LogMemberEvents = true,
                },
                TestContext.Current.CancellationToken);

            DiscordChatPlatform platform = bundle.CreatePlatform();
            await using (platform.ConfigureAwait(false))
            {
                // Moderation REST method + non-source node ConnectWorkspaceAsync skip
                await platform.TimeoutUserAsync(workspaceId, "222222222222222222", "333333333333333333", TimeSpan.FromSeconds(30), "Warned", TestContext.Current.CancellationToken);

                bundle.NodeTopology.Mode = NodeMode.Web;
                await platform.ConnectWorkspaceAsync(workspaceId, TestContext.Current.CancellationToken);
                await platform.DisconnectWorkspaceAsync(workspaceId, TestContext.Current.CancellationToken);

                // GUILD_CREATE caches guild name, MESSAGE_CREATE -> MESSAGE_UPDATE -> MESSAGE_DELETE -> MESSAGE_DELETE_BULK
                await platform.HandleGatewayDispatchAsync(
                    null,
                    new DiscordGatewayDispatchEvent { EventName = "GUILD_CREATE", ParsedEvent = new DiscordGuildCreateEvent { Id = "111111111111111111", Name = "Stream Guild" } },
                    TestContext.Current.CancellationToken);
                await platform.HandleGatewayDispatchAsync(
                    null,
                    new DiscordGatewayDispatchEvent
                    {
                        EventName = "GUILD_AUDIT_LOG_ENTRY_CREATE",
                        ParsedEvent = new DiscordGuildAuditLogEntryCreateEvent { GuildId = "111111111111111111", ActionType = 72, UserId = "999", Reason = "Cleanup" },
                    },
                    TestContext.Current.CancellationToken);
                await platform.HandleGatewayDispatchAsync(
                    null,
                    new DiscordGatewayDispatchEvent
                    {
                        EventName = "MESSAGE_CREATE",
                        ParsedEvent = new DiscordMessage { Id = "9010", GuildId = "111111111111111111", ChannelId = "222222222222222222", Content = "before", Author = new DiscordUser { Id = "444", Username = "u1" } },
                    },
                    TestContext.Current.CancellationToken);
                await platform.HandleGatewayDispatchAsync(
                    null,
                    new DiscordGatewayDispatchEvent
                    {
                        EventName = "MESSAGE_UPDATE",
                        ParsedEvent = new DiscordMessage { Id = "9010", GuildId = "111111111111111111", ChannelId = "222222222222222222", Content = "after", Author = new DiscordUser { Id = "444", Username = "u1" } },
                    },
                    TestContext.Current.CancellationToken);
                await platform.HandleGatewayDispatchAsync(
                    null,
                    new DiscordGatewayDispatchEvent
                    {
                        EventName = "MESSAGE_DELETE",
                        ParsedEvent = new DiscordMessageDeleteEvent { GuildId = "111111111111111111", ChannelId = "222222222222222222", Id = "9010" },
                    },
                    TestContext.Current.CancellationToken);
                await platform.HandleGatewayDispatchAsync(
                    null,
                    new DiscordGatewayDispatchEvent
                    {
                        EventName = "MESSAGE_DELETE_BULK",
                        ParsedEvent = new DiscordMessageDeleteBulkEvent { GuildId = "111111111111111111", ChannelId = "222222222222222222", Ids = ["9011", "9012"] },
                    },
                    TestContext.Current.CancellationToken);

                // Member lifecycle + reactions + interaction ping
                await platform.HandleGatewayDispatchAsync(
                    null,
                    new DiscordGatewayDispatchEvent
                    {
                        EventName = "GUILD_MEMBER_ADD",
                        ParsedEvent = new DiscordGuildMemberEvent { GuildId = "111111111111111111", User = new DiscordUser { Id = "444", Username = "u1" } },
                    },
                    TestContext.Current.CancellationToken);
                await platform.HandleGatewayDispatchAsync(
                    null,
                    new DiscordGatewayDispatchEvent
                    {
                        EventName = "GUILD_MEMBER_UPDATE",
                        ParsedEvent = new DiscordGuildMemberUpdateEvent { GuildId = "111111111111111111", User = new DiscordUser { Id = "444", Username = "u1" }, Roles = ["4001"] },
                    },
                    TestContext.Current.CancellationToken);
                await platform.HandleGatewayDispatchAsync(
                    null,
                    new DiscordGatewayDispatchEvent
                    {
                        EventName = "GUILD_MEMBER_REMOVE",
                        ParsedEvent = new DiscordGuildMemberRemoveEvent { GuildId = "111111111111111111", User = new DiscordUser { Id = "444", Username = "u1" } },
                    },
                    TestContext.Current.CancellationToken);
                await platform.HandleGatewayDispatchAsync(
                    null,
                    new DiscordGatewayDispatchEvent
                    {
                        EventName = "MESSAGE_REACTION_ADD",
                        ParsedEvent = new DiscordMessageReactionAddEvent { GuildId = "111111111111111111", ChannelId = "222222222222222222", MessageId = "9015", UserId = "444", Emoji = new DiscordEmoji { Name = "🔥" } },
                    },
                    TestContext.Current.CancellationToken);
                await platform.HandleGatewayDispatchAsync(
                    null,
                    new DiscordGatewayDispatchEvent
                    {
                        EventName = "MESSAGE_REACTION_REMOVE",
                        ParsedEvent = new DiscordMessageReactionRemoveEvent { GuildId = "111111111111111111", ChannelId = "222222222222222222", MessageId = "9015", UserId = "444", Emoji = new DiscordEmoji { Name = "🔥" } },
                    },
                    TestContext.Current.CancellationToken);
                await platform.HandleGatewayDispatchAsync(
                    null,
                    new DiscordGatewayDispatchEvent
                    {
                        EventName = "INTERACTION_CREATE",
                        ParsedEvent = new DiscordInteraction { Id = "700000000000000002", ApplicationId = "999000", Token = "t-ping", GuildId = "111111111111111111", Type = DiscordInteraction.DiscordInteractionTypes.Ping },
                    },
                    TestContext.Current.CancellationToken);

                _ = bundle.EventCoordinator.Events.Select(e => e.EventType).Should().Contain(
                [
                    DiscordTriggerIds.MessageEdited,
                    DiscordTriggerIds.MessageDeleted,
                    DiscordTriggerIds.MessageBulkDeleted,
                    DiscordTriggerIds.MemberJoined,
                    DiscordTriggerIds.MemberRoleChanged,
                    DiscordTriggerIds.MemberLeft,
                    DiscordTriggerIds.ReactionAdded,
                    DiscordTriggerIds.ReactionRemoved,
                ]);
                _ = mock.CapturedRequests.Should().Contain(r => r.Method == "PATCH" && r.PathAndQuery.Contains("/members/333333333333333333", StringComparison.Ordinal));
                _ = mock.CapturedRequests.Should().Contain(r => r.Body.Contains("Message Edited", StringComparison.Ordinal));
                _ = mock.CapturedRequests.Should().Contain(r => r.Body.Contains("Bulk Messages Deleted", StringComparison.Ordinal));
            }
        }
    }

    [Fact]
    [Trait("Member", nameof(DiscordChatPlatform.ReconcileShardsAsync))]
    public async Task ReconcileShardsAsyncTwoSourceNodesClaimDisjointShardsWithGlobalNumShards()
    {
        ConcurrentQueue<(int ShardId, int NumShards)> identifiedShards = new();
        TaskCompletionSource allFourIdentified = new(TaskCreationOptions.RunContinuationsAsynchronously);

        KestrelMockServer mock = await KestrelMockServer.StartAsync(
            context =>
            {
                context.Response.StatusCode = 204;
                return Task.CompletedTask;
            },
            async (socket, httpContext) =>
            {
                string? identify = await DiscordPlatformContextBundle
                    .HandleGatewayHelloAndCaptureIdentifyAsync(socket, httpContext.RequestAborted)
                    .ConfigureAwait(false);
                if (!string.IsNullOrWhiteSpace(identify))
                {
                    identifiedShards.Enqueue(DiscordPlatformContextBundle.ParseIdentifyShardTuple(identify));
                    if (identifiedShards.Count >= 4)
                    {
                        _ = allFourIdentified.TrySetResult();
                    }
                }

                await DiscordPlatformContextBundle
                    .DrainGatewayWebSocketAsync(socket, httpContext.RequestAborted)
                    .ConfigureAwait(false);
            });

        await using (mock.ConfigureAwait(false))
        {
            Guid workspaceId = Guid.NewGuid();
            FakeTimeProvider clock = new(new DateTimeOffset(2026, 6, 15, 12, 0, 0, TimeSpan.Zero));
            DiscordPlatformContextBundle bundle = CreatePlatformContext(mock.BaseUri, clock: clock, gatewayUri: mock.WebSocketUri);
            bundle.Credentials.SetDiscordBotCredentials(workspaceId, "111111111111111111", "root-bot-tok", "999000");

            InMemorySharedPlatformShardLeaseStore sharedStore = new(clock);
            DateTimeOffset now = clock.GetUtcNow();
            IReadOnlyList<ActiveSourceNodeInfo> activeNodes =
            [
                new("source-a", IsDraining: false, LoadScore: 0.0d, LastHeartbeatUtc: now),
                new("source-b", IsDraining: false, LoadScore: 0.0d, LastHeartbeatUtc: now),
            ];
            sharedStore.SetActiveSourceNodes(activeNodes);

            TestNodeTopology topologyA = new() { InstanceId = "source-a", Mode = NodeMode.Source, ShardId = 0, TotalShards = 4 };
            TestNodeTopology topologyB = new() { InstanceId = "source-b", Mode = NodeMode.Source, ShardId = 1, TotalShards = 4 };

            DiscordChatPlatform nodeA = bundle.CreatePlatform(topologyA, platformShardLeaseStore: sharedStore.CreateNodeStore("source-a"));
            DiscordChatPlatform nodeB = bundle.CreatePlatform(topologyB, platformShardLeaseStore: sharedStore.CreateNodeStore("source-b"));
            await using (nodeA.ConfigureAwait(false))
            await using (nodeB.ConfigureAwait(false))
            {
                await nodeA.ConnectWorkspaceAsync(workspaceId, TestContext.Current.CancellationToken);
                await nodeB.ConnectWorkspaceAsync(workspaceId, TestContext.Current.CancellationToken);

                await allFourIdentified.Task.WaitAsync(_gatewayWaitTimeout, TestContext.Current.CancellationToken);

                IReadOnlyList<PlatformShardLease> leases = sharedStore.GetLeases("discord", "root");
                _ = leases.Should().HaveCount(4);
                int[] shardsA = [.. leases.Where(static l => l.OwnerInstanceId == "source-a").Select(static l => l.ShardIndex)];
                int[] shardsB = [.. leases.Where(static l => l.OwnerInstanceId == "source-b").Select(static l => l.ShardIndex)];

                _ = shardsA.Should().Equal(0, 2);
                _ = shardsB.Should().Equal(1, 3);
                _ = shardsA.Should().NotIntersectWith(shardsB);
                _ = identifiedShards.Should().OnlyContain(static pair => pair.NumShards == 4);
                _ = identifiedShards.Select(static pair => pair.ShardId).Should().BeEquivalentTo([0, 1, 2, 3]);
                _ = (await nodeA.GetCurrentLoadScoreAsync(TestContext.Current.CancellationToken)).Should().Be(2.0d);
                _ = (await nodeB.GetCurrentLoadScoreAsync(TestContext.Current.CancellationToken)).Should().Be(2.0d);
            }
        }
    }

    [Fact]
    [Trait("Member", nameof(DiscordChatPlatform.HandleGatewayDispatchAsync))]
    public async Task HandleGatewayDispatchAsyncSharedRootBotUnownedWorkspacePublishesWhileCustomBotDrops()
    {
        Guid workspaceId = Guid.NewGuid();
        DiscordPlatformContextBundle bundle = CreatePlatformContext(new Uri("http://127.0.0.1:9"));
        await bundle.Registry.UpsertPlatformAttachmentAsync(workspaceId, "discord", PlatformRole.Primary, "111111111111111111", cancellationToken: TestContext.Current.CancellationToken);

        TestWorkspaceShardRouter unownedRouter = new(_ => false);
        DiscordChatPlatform platform = bundle.CreatePlatform(shardRouter: unownedRouter);
        await using (platform.ConfigureAwait(false))
        {
            DiscordGatewayDispatchEvent messageEvent = new()
            {
                EventName = "MESSAGE_CREATE",
                ParsedEvent = new DiscordMessage
                {
                    Id = "9101",
                    GuildId = "111111111111111111",
                    ChannelId = "222222222222222222",
                    Content = "Forwarded from shared root bot",
                    Author = new DiscordUser { Id = "444444444444444444", Username = "viewer1" },
                },
            };

            DiscordGatewayDispatchEvent threadEvent = new()
            {
                EventName = "THREAD_CREATE",
                ParsedEvent = new DiscordChannel { Id = "9911", GuildId = "111111111111111111", Name = "Cross-shard thread", OwnerId = "444444444444444444" },
            };

            // Shared root bot dispatch (knownWorkspaceId is null) must NOT be dropped when source shard router returns false
            await platform.HandleGatewayDispatchAsync(knownWorkspaceId: null, messageEvent, TestContext.Current.CancellationToken);
            await platform.HandleGatewayDispatchAsync(knownWorkspaceId: null, threadEvent, TestContext.Current.CancellationToken);

            _ = bundle.InboundIngress.Messages.Should().ContainSingle(static m => m.MessageId == "9101");
            _ = bundle.EventCoordinator.Events.Should().ContainSingle(static e => e.EventType == DiscordTriggerIds.ThreadCreated);

            // Custom bot dispatch (knownWorkspaceId is set) remains gated by workspace ownership
            await platform.HandleGatewayDispatchAsync(knownWorkspaceId: workspaceId, threadEvent, TestContext.Current.CancellationToken);
            _ = bundle.EventCoordinator.Events.Should().ContainSingle(static e => e.EventType == DiscordTriggerIds.ThreadCreated);
        }
    }

    [Fact]
    [Trait("Member", nameof(DiscordChatPlatform.PrepareForDrainAsync))]
    public async Task PrepareForDrainAsyncMarksOwnedRootShardsHandingOffAndSecondNodeTakesOver()
    {
        ConcurrentQueue<(int ShardId, int NumShards)> identifiedShards = new();
        TaskCompletionSource initialShardsConnected = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource takeoverShardsConnected = new(TaskCreationOptions.RunContinuationsAsynchronously);

        KestrelMockServer mock = await KestrelMockServer.StartAsync(
            context =>
            {
                context.Response.StatusCode = 204;
                return Task.CompletedTask;
            },
            async (socket, httpContext) =>
            {
                string? identify = await DiscordPlatformContextBundle
                    .HandleGatewayHelloAndCaptureIdentifyAsync(socket, httpContext.RequestAborted)
                    .ConfigureAwait(false);
                if (!string.IsNullOrWhiteSpace(identify))
                {
                    identifiedShards.Enqueue(DiscordPlatformContextBundle.ParseIdentifyShardTuple(identify));
                    if (identifiedShards.Count >= 2)
                    {
                        _ = initialShardsConnected.TrySetResult();
                    }

                    if (identifiedShards.Count >= 4)
                    {
                        _ = takeoverShardsConnected.TrySetResult();
                    }
                }

                await DiscordPlatformContextBundle
                    .DrainGatewayWebSocketAsync(socket, httpContext.RequestAborted)
                    .ConfigureAwait(false);
            });

        await using (mock.ConfigureAwait(false))
        {
            Guid workspaceId = Guid.NewGuid();
            FakeTimeProvider clock = new(new DateTimeOffset(2026, 6, 15, 12, 0, 0, TimeSpan.Zero));
            DiscordPlatformContextBundle bundle = CreatePlatformContext(mock.BaseUri, clock: clock, gatewayUri: mock.WebSocketUri);
            bundle.Credentials.SetDiscordBotCredentials(workspaceId, "111111111111111111", "root-bot-tok", "999000");

            InMemorySharedPlatformShardLeaseStore sharedStore = new(clock);
            DateTimeOffset now = clock.GetUtcNow();
            IReadOnlyList<ActiveSourceNodeInfo> initialNodes =
            [
                new("source-a", IsDraining: false, LoadScore: 0.0d, LastHeartbeatUtc: now),
                new("source-b", IsDraining: false, LoadScore: 0.0d, LastHeartbeatUtc: now),
            ];
            sharedStore.SetActiveSourceNodes(initialNodes);

            TestNodeTopology topologyA = new() { InstanceId = "source-a", Mode = NodeMode.Source, ShardId = 0, TotalShards = 2 };
            TestNodeTopology topologyB = new() { InstanceId = "source-b", Mode = NodeMode.Source, ShardId = 1, TotalShards = 2 };

            DiscordChatPlatform nodeA = bundle.CreatePlatform(topologyA, platformShardLeaseStore: sharedStore.CreateNodeStore("source-a"));
            DiscordChatPlatform nodeB = bundle.CreatePlatform(topologyB, platformShardLeaseStore: sharedStore.CreateNodeStore("source-b"));
            await using (nodeA.ConfigureAwait(false))
            await using (nodeB.ConfigureAwait(false))
            {
                await nodeA.ConnectWorkspaceAsync(workspaceId, TestContext.Current.CancellationToken);
                await nodeB.ConnectWorkspaceAsync(workspaceId, TestContext.Current.CancellationToken);
                await initialShardsConnected.Task.WaitAsync(_gatewayWaitTimeout, TestContext.Current.CancellationToken);

                await nodeA.PrepareForDrainAsync(TestContext.Current.CancellationToken);

                IReadOnlyList<PlatformShardLease> afterDrain = sharedStore.GetLeases("discord", "root");
                _ = afterDrain.Should().ContainSingle(static l => l.ShardIndex == 0 && l.OwnerInstanceId == "source-a" && l.IsHandingOff);

                IReadOnlyList<ActiveSourceNodeInfo> drainingNodes =
                [
                    new("source-a", IsDraining: true, LoadScore: 1.0d, LastHeartbeatUtc: now),
                    new("source-b", IsDraining: false, LoadScore: 1.0d, LastHeartbeatUtc: now),
                ];
                sharedStore.SetActiveSourceNodes(drainingNodes);

                await nodeB.ReconcileShardsAsync(
                    new PlatformShardReconcileContext("source-b", IsSourceLeader: true, IsCurrentNodeDraining: false, drainingNodes, WorkspaceThreshold: 1, PublicWebhookBaseUrl: null),
                    TestContext.Current.CancellationToken);
                await nodeA.ReconcileShardsAsync(
                    new PlatformShardReconcileContext("source-a", IsSourceLeader: false, IsCurrentNodeDraining: true, drainingNodes, WorkspaceThreshold: 1, PublicWebhookBaseUrl: null),
                    TestContext.Current.CancellationToken);

                await takeoverShardsConnected.Task.WaitAsync(_gatewayWaitTimeout, TestContext.Current.CancellationToken);

                IReadOnlyList<PlatformShardLease> afterTakeover = sharedStore.GetLeases("discord", "root");
                _ = afterTakeover.Should().OnlyContain(static l => l.OwnerInstanceId == "source-b" && !l.IsHandingOff);
                _ = (await nodeB.GetCurrentLoadScoreAsync(TestContext.Current.CancellationToken)).Should().Be(2.0d);
                _ = (await nodeA.GetCurrentLoadScoreAsync(TestContext.Current.CancellationToken)).Should().Be(0.0d);
            }
        }
    }

    [Fact]
    [Trait("Member", nameof(DiscordChatPlatform.ConnectWorkspaceAsync))]
    public async Task OwnershipChangedCustomBotReactsToSourceAcquireAndReleaseAndDisposeUnsubscribes()
    {
        int connectCount = 0;
        TaskCompletionSource firstConnect = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource secondConnect = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource firstDisconnect = new(TaskCreationOptions.RunContinuationsAsynchronously);

        KestrelMockServer mock = await KestrelMockServer.StartAsync(
            context =>
            {
                context.Response.StatusCode = 204;
                return Task.CompletedTask;
            },
            async (socket, httpContext) =>
            {
                _ = await DiscordPlatformContextBundle
                    .HandleGatewayHelloAndCaptureIdentifyAsync(socket, httpContext.RequestAborted)
                    .ConfigureAwait(false);
                int current = Interlocked.Increment(ref connectCount);
                if (current == 1)
                {
                    _ = firstConnect.TrySetResult();
                }
                else if (current == 2)
                {
                    _ = secondConnect.TrySetResult();
                }

                await DiscordPlatformContextBundle
                    .DrainGatewayWebSocketAsync(socket, httpContext.RequestAborted)
                    .ConfigureAwait(false);
                if (current == 1)
                {
                    _ = firstDisconnect.TrySetResult();
                }
            });

        await using (mock.ConfigureAwait(false))
        {
            Guid workspaceId = Guid.NewGuid();
            FakeTimeProvider clock = new(new DateTimeOffset(2026, 6, 15, 12, 0, 0, TimeSpan.Zero));
            DiscordPlatformContextBundle bundle = CreatePlatformContext(mock.BaseUri, clock: clock, gatewayUri: mock.WebSocketUri);
            bundle.Credentials.SetDiscordBotCredentials(workspaceId, "111111111111111111", "custom-bot-tok", "999111", scopeWorkspaceId: workspaceId);

            bool owned = false;
            TestWorkspaceShardRouter router = new(_ => Volatile.Read(ref owned)) { FixedShard = 3 };
            TestNodeTopology sourceTopology = new() { InstanceId = "source-0", Mode = NodeMode.Source, ShardId = 0, TotalShards = 2 };
            StubPartitionLeaseCoordinator leaseCoordinator = new(ShardAssignmentMode.DynamicLease, virtualBucketCount: 8);

            DiscordChatPlatform platform = bundle.CreatePlatform(
                nodeTopology: sourceTopology,
                shardRouter: router,
                partitionLeaseCoordinator: leaseCoordinator);

            await using (platform.ConfigureAwait(false))
            {
                _ = leaseCoordinator.SubscriberCount.Should().Be(1);

                await platform.ConnectWorkspaceAsync(workspaceId, TestContext.Current.CancellationToken);
                _ = platform.IsWorkspaceConnected(workspaceId).Should().BeFalse();

                // Non-source role transitions are ignored
                leaseCoordinator.RaiseOwnershipChanged("sink", [3], [3], []);
                _ = platform.IsWorkspaceConnected(workspaceId).Should().BeFalse();

                // Acquiring the source bucket connects the custom bot coordinator
                Volatile.Write(ref owned, true);
                leaseCoordinator.RaiseOwnershipChanged("source", [3], [3], []);
                await firstConnect.Task.WaitAsync(_gatewayWaitTimeout, TestContext.Current.CancellationToken);
                await WaitUntilAsync(
                    async ct => platform.IsWorkspaceConnected(workspaceId) && await platform.GetCurrentLoadScoreAsync(ct).ConfigureAwait(false) == 1.0d,
                    _gatewayWaitTimeout,
                    "custom bot connection and load score update after source acquire",
                    TestContext.Current.CancellationToken);
                _ = platform.IsWorkspaceConnected(workspaceId).Should().BeTrue();
                _ = (await platform.GetCurrentLoadScoreAsync(TestContext.Current.CancellationToken)).Should().Be(1.0d);

                // Releasing the source bucket stops and disposes the custom bot coordinator
                Volatile.Write(ref owned, false);
                leaseCoordinator.RaiseOwnershipChanged("source", [], [], [3]);
                await firstDisconnect.Task.WaitAsync(_gatewayWaitTimeout, TestContext.Current.CancellationToken);
                await WaitUntilAsync(
                    async ct => !platform.IsWorkspaceConnected(workspaceId) && await platform.GetCurrentLoadScoreAsync(ct).ConfigureAwait(false) == 0.0d,
                    _gatewayWaitTimeout,
                    "custom bot disconnection and load score release after source release",
                    TestContext.Current.CancellationToken);
                _ = platform.IsWorkspaceConnected(workspaceId).Should().BeFalse();
                _ = (await platform.GetCurrentLoadScoreAsync(TestContext.Current.CancellationToken)).Should().Be(0.0d);

                // Re-acquiring the source bucket reconnects the custom bot coordinator
                Volatile.Write(ref owned, true);
                leaseCoordinator.RaiseOwnershipChanged("source", [3], [3], []);
                await secondConnect.Task.WaitAsync(_gatewayWaitTimeout, TestContext.Current.CancellationToken);
                await WaitUntilAsync(
                    async ct => platform.IsWorkspaceConnected(workspaceId) && await platform.GetCurrentLoadScoreAsync(ct).ConfigureAwait(false) == 1.0d,
                    _gatewayWaitTimeout,
                    "custom bot reconnection and load score update after source re-acquire",
                    TestContext.Current.CancellationToken);
                _ = platform.IsWorkspaceConnected(workspaceId).Should().BeTrue();
                _ = (await platform.GetCurrentLoadScoreAsync(TestContext.Current.CancellationToken)).Should().Be(1.0d);

                await platform.DisposeAsync();
                _ = leaseCoordinator.SubscriberCount.Should().Be(0);

                Volatile.Write(ref owned, false);
                leaseCoordinator.RaiseOwnershipChanged("source", [], [], [3]);
            }
        }
    }

    #endregion DiscordChatPlatform

    #region DiscordOutboundChatInterceptor

    [Theory]
    [InlineData("/timeout 333333333333333333 120 Spam", "PATCH", "/members/333333333333333333")]
    [InlineData("/ban 333333333333333333 Abuse", "PUT", "/bans/333333333333333333")]
    [InlineData("/unban 333333333333333333 Appeal", "DELETE", "/bans/333333333333333333")]
    [InlineData("/kick 333333333333333333 RuleBreak", "DELETE", "/members/333333333333333333")]
    [InlineData("/purge 90001 90002", "POST", "/messages/bulk-delete")]
    [InlineData("/purge 90001", "DELETE", "/messages/90001")]
    [InlineData("/slowmode 15", "PATCH", "/channels/222222222222222222")]
    [InlineData("/role add 333333333333333333 444444444444444444", "PUT", "/roles/444444444444444444")]
    [InlineData("/role remove 333333333333333333 444444444444444444", "DELETE", "/roles/444444444444444444")]
    [Trait("Member", nameof(DiscordOutboundChatInterceptor.InterceptAsync))]
    public async Task InterceptorRedirectsPrivilegedActionBlockCommandsWhenAuthorized(
        string commandText,
        string expectedMethod,
        string expectedPathFragment)
    {
        KestrelMockServer mock = await KestrelMockServer.StartAsync(async context =>
        {
            string path = context.Request.Path.Value ?? string.Empty;
            if (path.EndsWith("/messages", StringComparison.Ordinal) && context.Request.Method == "GET")
            {
                await KestrelMockServer.WriteJsonAsync(context, 200, new[]
                {
                    new { id = "90001", channel_id = "222222222222222222", content = "a" },
                    new { id = "90002", channel_id = "222222222222222222", content = "b" },
                }).ConfigureAwait(false);
                return;
            }

            if (path.Contains("/channels/", StringComparison.Ordinal) && context.Request.Method == "PATCH")
            {
                await KestrelMockServer.WriteJsonAsync(context, 200, new { id = "222222222222222222", type = 0, rate_limit_per_user = 15 }).ConfigureAwait(false);
                return;
            }

            if (path.Contains("/members/", StringComparison.Ordinal) && context.Request.Method == "PATCH")
            {
                await KestrelMockServer.WriteJsonAsync(context, 200, new { user = new { id = "333333333333333333" } }).ConfigureAwait(false);
                return;
            }

            context.Response.StatusCode = 204;
        });

        await using (mock.ConfigureAwait(false))
        {
            Guid workspaceId = Guid.NewGuid();
            DiscordPlatformContextBundle bundle = CreatePlatformContext(
                mock.BaseUri,
                pluginOptions: new DiscordPluginOptions { AllowMessageContentIntentByDefault = false });
            bundle.Credentials.SetDiscordBotCredentials(workspaceId, "111111111111111111", "bot-tok", "999");

            DiscordOutboundChatInterceptor interceptor = new(bundle.SessionProvider, bundle.Permissions, bundle.Time);
            PlatformUserIdentity actor = new("discord", "777", "moduser", PlatformUserDesignations.Moderator);

            OutboundChatMessage msg = new(
                WorkspaceId: workspaceId,
                PlatformId: "discord",
                ChannelId: "222222222222222222",
                Message: commandText,
                Source: OutboundChatMessageSource.ActionBlock,
                TriggeringActor: actor);

            // Simulcast multi-platform broadcast without single-platform targeting must reject
            OutboundChatInterceptionResult multiSimulcastResult = await interceptor.InterceptAsync(
                new OutboundChatInterceptionContext(workspaceId, "discord", "222222222222222222", commandText, msg, IsSimulcasting: true, IsSinglePlatformTarget: false),
                TestContext.Current.CancellationToken);
            _ = multiSimulcastResult.Action.Should().Be(OutboundChatInterceptionAction.Reject);

            // Dry run must cancel with zero HTTP calls
            OutboundChatInterceptionResult dryRunResult = await interceptor.InterceptAsync(
                new OutboundChatInterceptionContext(workspaceId, "discord", "222222222222222222", commandText, msg, IsSimulcasting: false, IsSinglePlatformTarget: true, IsDryRun: true),
                TestContext.Current.CancellationToken);
            _ = dryRunResult.Action.Should().Be(OutboundChatInterceptionAction.Cancel);
            _ = mock.CapturedRequests.Should().BeEmpty();

            // Real execution issues the Discord REST call
            OutboundChatInterceptionResult liveResult = await interceptor.InterceptAsync(
                new OutboundChatInterceptionContext(workspaceId, "discord", "222222222222222222", commandText, msg, IsSimulcasting: false, IsSinglePlatformTarget: true, IsDryRun: false),
                TestContext.Current.CancellationToken);
            _ = liveResult.Action.Should().Be(OutboundChatInterceptionAction.Cancel);
            _ = mock.CapturedRequests.Should().Contain(r => r.Method == expectedMethod && r.PathAndQuery.Contains(expectedPathFragment, StringComparison.Ordinal));
        }
    }

    [Fact]
    [Trait("Member", nameof(DiscordOutboundChatInterceptor.InterceptAsync))]
    public async Task InterceptorFormatsMeEmotesForAllSourcesAndBlocksUnauthorizedOrNonActionBlockPrivilegedCommands()
    {
        Guid workspaceId = Guid.NewGuid();
        DiscordPlatformContextBundle bundle = CreatePlatformContext(new Uri("http://127.0.0.1:9"));
        DiscordOutboundChatInterceptor interceptor = new(bundle.SessionProvider, bundle.Permissions, bundle.Time);

        OutboundChatMessage meMsg = new(
            WorkspaceId: workspaceId,
            PlatformId: "discord",
            ChannelId: "222222222222222222",
            Message: "/me waves hello",
            Source: OutboundChatMessageSource.Timer);

        OutboundChatInterceptionResult meResult = await interceptor.InterceptAsync(
            new OutboundChatInterceptionContext(workspaceId, "discord", "222222222222222222", meMsg.Message, meMsg, IsSimulcasting: true, IsSinglePlatformTarget: false),
            TestContext.Current.CancellationToken);
        _ = meResult.Action.Should().Be(OutboundChatInterceptionAction.Modify);
        _ = meResult.ModifiedMessage.Should().Be("*waves hello*");

        // Non-ActionBlock privileged command must reject
        OutboundChatMessage timerBan = new(
            WorkspaceId: workspaceId,
            PlatformId: "discord",
            ChannelId: "222222222222222222",
            Message: "/ban 333333333333333333",
            Source: OutboundChatMessageSource.Timer,
            TriggeringActor: new PlatformUserIdentity("discord", "777", "moduser", PlatformUserDesignations.Broadcaster));

        OutboundChatInterceptionResult nonActionBlockResult = await interceptor.InterceptAsync(
            new OutboundChatInterceptionContext(workspaceId, "discord", "222222222222222222", timerBan.Message, timerBan, IsSimulcasting: false, IsSinglePlatformTarget: true),
            TestContext.Current.CancellationToken);
        _ = nonActionBlockResult.Action.Should().Be(OutboundChatInterceptionAction.Reject);

        // Denied permission must reject
        bundle.Permissions.SetPermission(DiscordActionPermissions.Timeout, false);
        OutboundChatMessage deniedTimeout = new(
            WorkspaceId: workspaceId,
            PlatformId: "discord",
            ChannelId: "222222222222222222",
            Message: "/timeout 333333333333333333 60",
            Source: OutboundChatMessageSource.ActionBlock,
            TriggeringActor: new PlatformUserIdentity("discord", "888", "viewer", PlatformUserDesignations.None));

        OutboundChatInterceptionResult deniedResult = await interceptor.InterceptAsync(
            new OutboundChatInterceptionContext(workspaceId, "discord", "222222222222222222", deniedTimeout.Message, deniedTimeout, IsSimulcasting: false, IsSinglePlatformTarget: true),
            TestContext.Current.CancellationToken);
        _ = deniedResult.Action.Should().Be(OutboundChatInterceptionAction.Reject);
    }

    #endregion DiscordOutboundChatInterceptor
}
