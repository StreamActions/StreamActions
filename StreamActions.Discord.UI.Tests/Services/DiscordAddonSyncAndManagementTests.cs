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
using StreamActions.Abstractions.Events;
using StreamActions.Abstractions.Messaging;
using StreamActions.Abstractions.Platforms;
using StreamActions.Discord.Models;
using StreamActions.Discord.RateLimiting;
using StreamActions.Discord.UI.Abstractions;
using StreamActions.Discord.UI.Actions;
using StreamActions.Discord.UI.Platforms;
using StreamActions.Discord.UI.Plugins;
using StreamActions.Discord.UI.Services;
using StreamActions.Discord.UI.Tests.TestDoubles;
using System.Globalization;
using Xunit;

namespace StreamActions.Discord.UI.Tests.Services;

/// <summary>
/// Offline unit and Kestrel tests covering <see cref="DiscordRoleSyncService"/>,
/// <see cref="DiscordLiveAnnouncementService"/>, <see cref="DiscordContentFeedPosterService"/>,
/// <see cref="DiscordChatRelayService"/>, <see cref="DiscordManagementService"/>, and
/// <see cref="DiscordBackgroundSyncHostedService"/>.
/// </summary>
public sealed class DiscordAddonSyncAndManagementTests
{
    private static readonly string[] _botRoles = ["4100"];

    #region Helper Builders

    private static DiscordWorkspaceSessionProvider CreateSessionProvider(
        Guid workspaceId,
        Uri baseUri,
        TimeProvider? clock = null)
    {
        StubPlatformSessionCredentialProvider creds = new();
        creds.SetDiscordBotCredentials(workspaceId, "111111111111111111", "bot-tok", "999000111222333444");

        return new DiscordWorkspaceSessionProvider(
            creds,
            new DiscordRateLimiter(new DiscordRateLimitOptions { TimeProvider = clock ?? TimeProvider.System }),
            new StubPermissionService(),
            new DiscordOAuthEndpointOptions { ApiBaseUri = baseUri },
            httpClientFactory: null,
            explicitHttpClient: null,
            timeProvider: clock);
    }

    #endregion Helper Builders

    #region DiscordRoleSyncService

    [Fact]
    [Trait("Member", nameof(DiscordRoleSyncService.SyncMemberEntitlementsAsync))]
    public async Task RoleSyncGrantsEntitlementsAndXpRanksHonorsHierarchyAndRespectsGracePeriod()
    {
        List<string> roleMutations = [];
        List<string> memberRoles = ["4002"];
        KestrelMockServer mock = await KestrelMockServer.StartAsync(async context =>
        {
            string path = context.Request.Path.Value ?? string.Empty;
            if (path.EndsWith("/guilds/111111111111111111", StringComparison.Ordinal) && context.Request.Method == "GET")
            {
                await KestrelMockServer.WriteJsonAsync(context, 200, new { id = "111111111111111111", name = "Test Guild", owner_id = "888000" }).ConfigureAwait(false);
                return;
            }

            if (path.EndsWith("/users/@me", StringComparison.Ordinal) && context.Request.Method == "GET")
            {
                await KestrelMockServer.WriteJsonAsync(context, 200, new { id = "999000111222333444", username = "Bot" }).ConfigureAwait(false);
                return;
            }

            if (path.Contains("/guilds/", StringComparison.Ordinal) && path.EndsWith("/roles", StringComparison.Ordinal))
            {
                await KestrelMockServer.WriteJsonAsync(context, 200, new object[]
                {
                    new { id = "4001", name = "TwitchSub", position = 2, managed = false, permissions = "0" },
                    new { id = "4002", name = "VIP", position = 3, managed = false, permissions = "0" },
                    new { id = "4003", name = "LegendRank", position = 4, managed = false, permissions = "0" },
                    new { id = "4099", name = "AboveBot", position = 10, managed = false, permissions = "0" },
                    new { id = "4100", name = "BotRole", position = 6, managed = true, permissions = ((ulong)Discord.Permissions.DiscordPermissions.ManageRoles).ToString(CultureInfo.InvariantCulture) },
                }).ConfigureAwait(false);
                return;
            }

            if (path.Contains("/members/999000111222333444", StringComparison.Ordinal) && context.Request.Method == "GET")
            {
                await KestrelMockServer.WriteJsonAsync(context, 200, new { user = new { id = "999000111222333444" }, roles = _botRoles }).ConfigureAwait(false);
                return;
            }

            if (path.Contains("/members/333", StringComparison.Ordinal) && context.Request.Method == "GET")
            {
                await KestrelMockServer.WriteJsonAsync(context, 200, new { user = new { id = "333" }, roles = memberRoles }).ConfigureAwait(false);
                return;
            }

            if (path.Contains("/roles/", StringComparison.Ordinal))
            {
                roleMutations.Add($"{context.Request.Method} {path}");
                context.Response.StatusCode = 204;
                return;
            }

            context.Response.StatusCode = 204;
        });

        await using (mock.ConfigureAwait(false))
        {
            Guid workspaceId = Guid.NewGuid();
            FakeTimeProvider clock = new(new DateTimeOffset(2026, 6, 15, 12, 0, 0, TimeSpan.Zero));
            InMemoryWorkspaceKeyValueStore kvStore = new();
            StubLoyaltyRankProvider rankProvider = new();
            rankProvider.SetRank(workspaceId, "twitch", "333", "Legend");
            DiscordWorkspaceSessionProvider sessionProvider = CreateSessionProvider(workspaceId, mock.BaseUri, clock);
            DiscordRoleSyncService service = new(kvStore, sessionProvider, rankProvider, clock);

            await service.SaveConfigAsync(
                workspaceId,
                new DiscordRoleSyncConfig(
                    Enabled: true,
                    ExpirationGracePeriodMinutes: 60,
                    Mappings:
                    [
                        new DiscordRoleSyncMapping("twitch_sub", null, "4001"),
                        new DiscordRoleSyncMapping("vip", null, "4002"),
                        new DiscordRoleSyncMapping("xp_rank", "Legend", "4003"),
                        new DiscordRoleSyncMapping("moderator", null, "4099"),
                    ]),
                TestContext.Current.CancellationToken);

            // User holds twitch_sub + Legend XP rank + moderator (role 4099 skipped by hierarchy), lost VIP (4002 -> scheduled for grace period, NOT immediately deleted)
            int changes = await service.SyncMemberEntitlementsAsync(
                workspaceId,
                "333",
                ["twitch_sub", "moderator"],
                streamPlatformId: "twitch",
                streamUserIdOrLogin: "333",
                cancellationToken: TestContext.Current.CancellationToken);

            _ = changes.Should().BeGreaterThanOrEqualTo(3);
            _ = roleMutations.Should().Contain(r => r.StartsWith("PUT ", StringComparison.Ordinal) && r.EndsWith("/roles/4001", StringComparison.Ordinal));
            _ = roleMutations.Should().Contain(r => r.StartsWith("PUT ", StringComparison.Ordinal) && r.EndsWith("/roles/4003", StringComparison.Ordinal));
            _ = roleMutations.Should().NotContain(r => r.EndsWith("/roles/4099", StringComparison.Ordinal));
            _ = roleMutations.Should().NotContain(r => r.StartsWith("DELETE ", StringComparison.Ordinal) && r.EndsWith("/roles/4002", StringComparison.Ordinal));

            // Before grace period expires: sweep removes 0
            _ = (await service.ProcessExpiredRemovalsAsync(workspaceId, TestContext.Current.CancellationToken)).Should().Be(0);

            // Also store a temp role expiration and advance FakeTimeProvider past 61 minutes
            await kvStore.SetAsync(
                workspaceId,
                DiscordActionBlockCatalogFactory.TempRolesTable,
                DiscordActionBlockCatalogFactory.TempRolesSection,
                "333:4001",
                clock.GetUtcNow().AddMinutes(30).ToString("O"),
                TestContext.Current.CancellationToken);

            clock.Advance(TimeSpan.FromMinutes(65));
            int expiredRemoved = await service.ProcessExpiredRemovalsAsync(workspaceId, TestContext.Current.CancellationToken);
            _ = expiredRemoved.Should().Be(2);
            _ = roleMutations.Should().Contain(r => r.StartsWith("DELETE ", StringComparison.Ordinal) && r.EndsWith("/roles/4002", StringComparison.Ordinal));
            _ = roleMutations.Should().Contain(r => r.StartsWith("DELETE ", StringComparison.Ordinal) && r.EndsWith("/roles/4001", StringComparison.Ordinal));

            // HandleViewerLevelUpAsync triggers XP rank sync
            int levelUpChanges = await service.HandleViewerLevelUpAsync(
                new ViewerLevelUpEvent(workspaceId, "twitch", "333", "Viewer", 9, 10, 1000L, "Legend", null, clock.GetUtcNow()),
                "333",
                ["twitch_sub"],
                TestContext.Current.CancellationToken);
            _ = levelUpChanges.Should().BeGreaterThanOrEqualTo(0);
        }
    }

    #endregion DiscordRoleSyncService

    #region DiscordLiveAnnouncementService

    [Fact]
    [Trait("Member", nameof(DiscordLiveAnnouncementService.HandleStreamLifecycleChangedAsync))]
    public async Task LiveAnnouncementPostsOnOnlineEditsOnUpdateAndDeletesOrShowsVodSummaryOnOffline()
    {
        List<string> liveRequests = [];
        KestrelMockServer mock = await KestrelMockServer.StartAsync(async context =>
        {
            string method = context.Request.Method;
            string path = context.Request.Path.Value ?? string.Empty;
            string body = context.Items["CapturedBody"]?.ToString() ?? string.Empty;
            liveRequests.Add($"{method} {path} -> {body}");

            if (method is "POST" or "PATCH")
            {
                await KestrelMockServer.WriteJsonAsync(context, 200, new { id = "77001", channel_id = "222222222222222222", content = "live" }).ConfigureAwait(false);
                return;
            }

            context.Response.StatusCode = 204;
        });

        await using (mock.ConfigureAwait(false))
        {
            Guid workspaceId = Guid.NewGuid();
            FakeTimeProvider clock = new(new DateTimeOffset(2026, 6, 15, 12, 0, 0, TimeSpan.Zero));
            InMemoryWorkspaceKeyValueStore kvStore = new();
            TestEventBus eventBus = new();
            DiscordWorkspaceSessionProvider sessionProvider = CreateSessionProvider(workspaceId, mock.BaseUri, clock: clock);
            using DiscordLiveAnnouncementService service = new(kvStore, sessionProvider, eventBus, clock);

            await service.SaveConfigAsync(
                workspaceId,
                new DiscordLiveAnnouncementConfig(
                    Enabled: true,
                    AnnouncementChannelId: "222222222222222222",
                    MessageTemplate: "@here We are live!",
                    DeleteOnOffline: false),
                TestContext.Current.CancellationToken);

            // Online -> POST + persists tracker
            await eventBus.PublishAsync(
                new StreamLifecycleChangedEvent(workspaceId, "twitch", PlatformEventOrigin.Primary, "chan1", IsOnline: true, Title: "Speedrun Attempt", CategoryName: "Retro", OccurredAtUtc: clock.GetUtcNow()),
                TestContext.Current.CancellationToken);

            IReadOnlyList<string> trackerKeys = await kvStore.GetKeysAsync(
                workspaceId,
                DiscordLiveAnnouncementService.TrackerTable,
                DiscordLiveAnnouncementService.TrackerSection,
                TestContext.Current.CancellationToken);
            _ = trackerKeys.Should().Contain("twitch:chan1");

            // Update -> PATCH
            await service.HandleNormalizedEventAsync(
                new NormalizedPlatformEvent(
                    workspaceId,
                    "twitch",
                    PlatformEventOrigin.Primary,
                    "chan1",
                    "chan1",
                    "evt-upd",
                    "channel.update",
                    OccurredAtUtc: clock.GetUtcNow(),
                    Metadata: new Dictionary<string, string> { ["title"] = "Updated Boss Run", ["category"] = "RPG" }),
                TestContext.Current.CancellationToken);

            // Offline (DeleteOnOffline == false) -> PATCH to Offline/VOD summary
            clock.Advance(TimeSpan.FromHours(1));
            await eventBus.PublishAsync(
                new StreamLifecycleChangedEvent(workspaceId, "twitch", PlatformEventOrigin.Primary, "chan1", IsOnline: false, Title: "Updated Boss Run", CategoryName: "RPG", OccurredAtUtc: clock.GetUtcNow()),
                TestContext.Current.CancellationToken);

            _ = liveRequests.Should().Contain(r => r.StartsWith("POST /channels/222222222222222222/messages", StringComparison.Ordinal) && r.Contains("Speedrun Attempt", StringComparison.Ordinal));
            _ = liveRequests.Should().Contain(r => r.StartsWith("PATCH /channels/222222222222222222/messages/77001", StringComparison.Ordinal) && r.Contains("Updated Boss Run", StringComparison.Ordinal));
            _ = liveRequests.Should().Contain(r => r.StartsWith("PATCH /channels/222222222222222222/messages/77001", StringComparison.Ordinal) && r.Contains("Offline (VOD Summary)", StringComparison.Ordinal));

            // Now test DeleteOnOffline == true
            await service.SaveConfigAsync(
                workspaceId,
                new DiscordLiveAnnouncementConfig(Enabled: true, AnnouncementChannelId: "222222222222222222", DeleteOnOffline: true),
                TestContext.Current.CancellationToken);

            await service.HandleStreamLifecycleChangedAsync(
                new StreamLifecycleChangedEvent(workspaceId, "youtube", PlatformEventOrigin.Primary, "yt1", IsOnline: true, Title: "YT Stream", OccurredAtUtc: clock.GetUtcNow()),
                TestContext.Current.CancellationToken);
            await service.HandleStreamLifecycleChangedAsync(
                new StreamLifecycleChangedEvent(workspaceId, "youtube", PlatformEventOrigin.Primary, "yt1", IsOnline: false, Title: "YT Stream", OccurredAtUtc: clock.GetUtcNow()),
                TestContext.Current.CancellationToken);

            _ = liveRequests.Should().Contain(r => r.StartsWith("DELETE /channels/222222222222222222/messages/77001", StringComparison.Ordinal));
        }
    }

    #endregion DiscordLiveAnnouncementService

    #region DiscordContentFeedPosterService & DiscordChatRelayService

    [Fact]
    [Trait("Member", nameof(DiscordContentFeedPosterService.PollAndPostAsync))]
    public async Task ContentFeedPosterPostsTwitchClipsAndYouTubeVideosAndDeduplicates()
    {
        List<string> postedUrls = [];
        KestrelMockServer mock = await KestrelMockServer.StartAsync(async context =>
        {
            postedUrls.Add(context.Items["CapturedBody"]?.ToString() ?? string.Empty);
            await KestrelMockServer.WriteJsonAsync(context, 200, new { id = "99001", channel_id = "222222222222222222" }).ConfigureAwait(false);
        });

        await using (mock.ConfigureAwait(false))
        {
            Guid workspaceId = Guid.NewGuid();
            FakeTimeProvider clock = new(new DateTimeOffset(2026, 6, 15, 12, 0, 0, TimeSpan.Zero));
            InMemoryWorkspaceKeyValueStore kvStore = new();
            DiscordWorkspaceSessionProvider sessionProvider = CreateSessionProvider(workspaceId, mock.BaseUri, clock: clock);

            StubPlatformContentFeedProvider twitchFeed = new("twitch")
            {
                Items = [new PlatformContentFeedItem("twitch", "clip-1", "Epic Clip", new Uri("https://clips.twitch.tv/EpicClip"), clock.GetUtcNow(), ContentType: "clip")],
            };
            StubPlatformContentFeedProvider ytFeed = new("youtube")
            {
                Items = [new PlatformContentFeedItem("youtube", "vid-1", "New Video", new Uri("https://youtube.com/watch?v=abc"), clock.GetUtcNow(), ContentType: "video")],
            };

            DiscordContentFeedPosterService poster = new(kvStore, [twitchFeed, ytFeed], sessionProvider, clock);
            await poster.SaveConfigAsync(
                workspaceId,
                new DiscordContentFeedConfig(
                    Enabled: true,
                    TwitchClipsChannelId: "222222222222222222",
                    YouTubeVideosChannelId: "222222222222222299"),
                TestContext.Current.CancellationToken);

            int firstCount = await poster.PollAndPostAsync(workspaceId, TestContext.Current.CancellationToken);
            int secondCount = await poster.PollAndPostAsync(workspaceId, TestContext.Current.CancellationToken);

            _ = firstCount.Should().Be(2);
            _ = secondCount.Should().Be(0);
            _ = postedUrls.Should().Contain(p => p.Contains("clips.twitch.tv/EpicClip", StringComparison.Ordinal));
            _ = postedUrls.Should().Contain(p => p.Contains("youtube.com/watch?v=abc", StringComparison.Ordinal));
        }
    }

    [Fact]
    [Trait("Member", nameof(DiscordChatRelayService.RelayStreamMessageToDiscordAsync))]
    public async Task ChatRelayImpersonatesViaGuildWebhookFiltersCommandsBlockedModAndPreventsEchoLoops()
    {
        List<string> webhookBodies = [];
        KestrelMockServer mock = await KestrelMockServer.StartAsync(async context =>
        {
            string path = context.Request.Path.Value ?? string.Empty;
            if (path.EndsWith("/webhooks", StringComparison.Ordinal))
            {
                await KestrelMockServer.WriteJsonAsync(context, 200, new[]
                {
                    new { id = "555555555555555555", guild_id = "111111111111111111", channel_id = "222222222222222222", token = "hook-tok" },
                }).ConfigureAwait(false);
                return;
            }

            if (path.Contains("/webhooks/", StringComparison.Ordinal))
            {
                webhookBodies.Add(context.Items["CapturedBody"]?.ToString() ?? string.Empty);
                await KestrelMockServer.WriteJsonAsync(context, 200, new { id = "99001", content = "relayed" }).ConfigureAwait(false);
                return;
            }

            context.Response.StatusCode = 204;
        });

        await using (mock.ConfigureAwait(false))
        {
            Guid workspaceId = Guid.NewGuid();
            InMemoryWorkspaceKeyValueStore kvStore = new();
            RecordingOutboundChatDispatcher outbound = new();
            DiscordWebhookGuardService webhookGuard = new();
            DiscordWorkspaceSessionProvider sessionProvider = CreateSessionProvider(workspaceId, mock.BaseUri);
            StubModerationEvaluator modEvaluator = new();
            DiscordChatRelayService relay = new(kvStore, webhookGuard, sessionProvider, modEvaluator, outbound);

            await relay.SaveConfigAsync(
                workspaceId,
                new DiscordChatRelayConfig(
                    Enabled: true,
                    DiscordChannelId: "222222222222222222",
                    WebhookId: "555555555555555555",
                    WebhookToken: "hook-tok",
                    RelayStreamToDiscord: true,
                    RelayDiscordToStream: true,
                    TargetStreamPlatformId: "twitch",
                    BlockedUserIds: ["blocked-user"]),
                TestContext.Current.CancellationToken);

            ChatChannel twitchChannel = new(workspaceId, "twitch", "chan1", "Chan1");
            // Command starting with ! is filtered
            _ = (await relay.RelayStreamMessageToDiscordAsync(new ChatMessage(workspaceId, "twitch", "m1", new ChatUser("twitch", "u1", "u1", "Viewer1"), twitchChannel, "!uptime", DateTimeOffset.UtcNow), cancellationToken: TestContext.Current.CancellationToken)).Should().BeFalse();
            // Blocked user is filtered
            _ = (await relay.RelayStreamMessageToDiscordAsync(new ChatMessage(workspaceId, "twitch", "m2", new ChatUser("twitch", "blocked-user", "blocked", "Blocked"), twitchChannel, "hello", DateTimeOffset.UtcNow), cancellationToken: TestContext.Current.CancellationToken)).Should().BeFalse();
            // Moderated message is filtered
            _ = (await relay.RelayStreamMessageToDiscordAsync(new ChatMessage(workspaceId, "twitch", "m3", new ChatUser("twitch", "u2", "u2", "Viewer2"), twitchChannel, "badword", DateTimeOffset.UtcNow), cancellationToken: TestContext.Current.CancellationToken)).Should().BeFalse();
            // Clean stream message relays via guild-scoped webhook
            _ = (await relay.RelayStreamMessageToDiscordAsync(new ChatMessage(workspaceId, "twitch", "m4", new ChatUser("twitch", "u2", "u2", "StreamerFan"), twitchChannel, "Great stream!", DateTimeOffset.UtcNow), new Uri("https://cdn.example.com/avatar.png"), TestContext.Current.CancellationToken)).Should().BeTrue();
            _ = webhookBodies.Should().ContainSingle(b => b.Contains("StreamerFan", StringComparison.Ordinal) && b.Contains("Great stream!", StringComparison.Ordinal));

            // Echo prevention: webhook echoes back in Discord Gateway must NOT relay back to Twitch
            _ = (await relay.RelayDiscordMessageToStreamAsync(workspaceId, new DiscordMessage
            {
                Id = "d1",
                ChannelId = "222222222222222222",
                WebhookId = "555555555555555555",
                Content = "Great stream!",
                Author = new DiscordUser { Id = "555555555555555555", Username = "StreamerFan", Bot = true },
            }, PlatformUserDesignations.None, TestContext.Current.CancellationToken)).Should().BeFalse();

            // Real Discord user message relays to Twitch
            _ = (await relay.RelayDiscordMessageToStreamAsync(workspaceId, new DiscordMessage
            {
                Id = "d2",
                ChannelId = "222222222222222222",
                Content = "Hi Twitch chat!",
                Author = new DiscordUser { Id = "333", Username = "duser", GlobalName = "DUser" },
            }, PlatformUserDesignations.None, TestContext.Current.CancellationToken)).Should().BeTrue();
            _ = outbound.Messages.Should().ContainSingle(m => m.Message.Contains("[Discord] DUser: Hi Twitch chat!", StringComparison.Ordinal));
        }
    }

    #endregion DiscordContentFeedPosterService & DiscordChatRelayService

    #region DiscordManagementService & DiscordBackgroundSyncHostedService

    [Fact]
    [Trait("Member", nameof(DiscordManagementService.GetSummaryAsync))]
    public async Task ManagementFacadeAndBackgroundSweepCoordinateConfigsAndTimers()
    {
        KestrelMockServer mock = await KestrelMockServer.StartAsync(async context =>
        {
            string path = context.Request.Path.Value ?? string.Empty;
            if (path.EndsWith("/commands", StringComparison.Ordinal))
            {
                await KestrelMockServer.WriteJsonAsync(context, 200, Array.Empty<object>()).ConfigureAwait(false);
                return;
            }

            if (path.EndsWith("/roles", StringComparison.Ordinal))
            {
                await KestrelMockServer.WriteJsonAsync(context, 200, new[] { new { id = "4100", name = "BotRole", position = 5, managed = true } }).ConfigureAwait(false);
                return;
            }

            if (path.Contains("/members/999000111222333444", StringComparison.Ordinal))
            {
                await KestrelMockServer.WriteJsonAsync(context, 200, new { user = new { id = "999000111222333444" }, roles = _botRoles }).ConfigureAwait(false);
                return;
            }

            if (path.Contains("/messages", StringComparison.Ordinal))
            {
                await KestrelMockServer.WriteJsonAsync(context, 200, new { id = "88001" }).ConfigureAwait(false);
                return;
            }

            context.Response.StatusCode = 204;
        });

        await using (mock.ConfigureAwait(false))
        {
            Guid workspaceId = Guid.NewGuid();
            FakeTimeProvider clock = new(new DateTimeOffset(2026, 6, 15, 12, 0, 0, TimeSpan.Zero));
            InMemoryWorkspaceKeyValueStore kvStore = new();
            InMemoryWorkspacePlatformRegistry registry = new();
            InMemoryPlatformRoleRosterSync roster = new();
            StubPermissionService perms = new();
            DiscordWorkspaceSessionProvider sessionProvider = CreateSessionProvider(workspaceId, mock.BaseUri, clock);
            DiscordGuildOnboardingService onboarding = new(registry, perms);
            DiscordMessageCacheService cache = new(perms, clock);
            DiscordAuditLogService audit = new(kvStore, cache, sessionProvider, new DiscordPluginOptions(), clock);
            DiscordRoleMappingService roleMapping = new(kvStore, roster);
            DiscordSlashCommandSyncService slashSync = new(kvStore, sessionProvider);
            DiscordRolePanelService rolePanel = new(kvStore, sessionProvider);
            DiscordCommunityAutomationService community = new(kvStore, audit, sessionProvider, timeProvider: clock);
            DiscordInteractionRouterService router = new(slashSync, rolePanel, sessionProvider, timeProvider: clock);
            DiscordWebhookGuardService guard = new();
            DiscordRoleSyncService roleSync = new(kvStore, sessionProvider, timeProvider: clock);
            using DiscordLiveAnnouncementService liveAnnounce = new(kvStore, sessionProvider, timeProvider: clock);
            StubPlatformContentFeedProvider ytFeed = new("youtube")
            {
                Items = [new PlatformContentFeedItem("youtube", "v-sweep", "Sweep Video", new Uri("https://youtube.com/watch?v=sweep"), clock.GetUtcNow())],
            };
            DiscordContentFeedPosterService contentFeed = new(kvStore, [ytFeed], sessionProvider, clock);
            DiscordChatRelayService chatRelay = new(kvStore, guard, sessionProvider);
            DiscordChatPlatform chatPlatform = new(
                sessionProvider,
                registry,
                cache,
                audit,
                community,
                router,
                rolePanel,
                roleMapping,
                chatRelay);

            await using (chatPlatform.ConfigureAwait(false))
            {
                DiscordManagementService management = new(
                    onboarding,
                    sessionProvider,
                    chatPlatform,
                    cache,
                    roleMapping,
                    slashSync,
                    rolePanel,
                    community,
                    audit,
                    roleSync,
                    liveAnnounce,
                    contentFeed,
                    chatRelay);

                _ = await management.BindGuildAsync(workspaceId, PlatformRole.Addon, "111111111111111111", "Managed Guild", TestContext.Current.CancellationToken);
                await management.SaveRoleMappingsAsync(workspaceId, new DiscordRoleMappingConfig([new("4001", "Sub", PlatformUserDesignations.Subscriber)]), TestContext.Current.CancellationToken);
                _ = await management.SaveAndSyncSlashCommandsAsync(workspaceId, [new DiscordSlashCommandDefinition("hello", "Says hello")], TestContext.Current.CancellationToken);
                _ = await management.SaveAndPublishRolePanelAsync(workspaceId, new DiscordRolePanelConfig("p1", "222222222222222222", null, "Roles", "Desc", DiscordRolePanelModes.Toggle, DiscordRolePanelStyles.Buttons, []), TestContext.Current.CancellationToken);
                await management.SaveCommunitySettingsAsync(workspaceId, new DiscordModerationConfig(), new DiscordWelcomeLeaveConfig(), [], new DiscordAuditLogConfig(), TestContext.Current.CancellationToken);
                await management.SaveAddonSettingsAsync(workspaceId, new DiscordRoleSyncConfig(), new DiscordLiveAnnouncementConfig(), new DiscordContentFeedConfig(Enabled: true, YouTubeVideosChannelId: "222222222222222222"), new DiscordChatRelayConfig(), TestContext.Current.CancellationToken);

                DiscordWorkspaceSummary summary = await management.GetSummaryAsync(workspaceId, TestContext.Current.CancellationToken);
                _ = summary.IsConnected.Should().BeTrue();
                _ = summary.GuildId.Should().Be("111111111111111111");
                _ = summary.GuildName.Should().Be("Managed Guild");
                _ = summary.ActiveRole.Should().Be(PlatformRole.Addon);
                _ = summary.SlashCommands.Should().ContainSingle(c => c.Name == "hello");
                _ = summary.RolePanels.Should().ContainSingle(p => p.PanelId == "p1");

                using DiscordBackgroundSyncHostedService hosted = new(
                    registry,
                    roleSync,
                    contentFeed,
                    Options.Create(new DiscordPluginOptions { ContentFeedPollInterval = TimeSpan.Zero }),
                    clock);
                await hosted.RunSweepOnceAsync(TestContext.Current.CancellationToken);
                _ = mock.CapturedRequests.Should().Contain(r => r.Body.Contains("https://youtube.com/watch?v=sweep", StringComparison.Ordinal));
            }
        }
    }

    #endregion DiscordManagementService & DiscordBackgroundSyncHostedService
}
