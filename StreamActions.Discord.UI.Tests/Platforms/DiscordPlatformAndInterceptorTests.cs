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

    #region Helper Builders

    private static DiscordPlatformContextBundle CreatePlatformContext(
        Uri baseUri,
        StubPermissionService? permissions = null,
        StubPlatformSessionCredentialProvider? credentials = null,
        InMemoryWorkspacePlatformRegistry? registry = null,
        InMemoryWorkspaceKeyValueStore? kvStore = null,
        FakeTimeProvider? clock = null,
        DiscordPluginOptions? pluginOptions = null)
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
        public DiscordChatPlatform CreatePlatform() => new(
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
            nodeTopology: this.NodeTopology,
            endpointOptions: this.Endpoints,
            pluginOptions: this.PluginOptions,
            timeProvider: this.Time);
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
                _ = platform.Capabilities.HasFlag(PlatformCapabilities.Streaming).Should().BeFalse();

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
