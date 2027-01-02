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
using System.Text.Json;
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
    [Trait("Member", nameof(DiscordContentFeedConfig.ResolveChannelId))]
    public async Task ContentFeedConfigWhenDeserializingLegacyJsonPreservesTwitchAndYouTubeRouting()
    {
        Guid workspaceId = Guid.NewGuid();
        FakeTimeProvider clock = new(new DateTimeOffset(2026, 6, 15, 12, 0, 0, TimeSpan.Zero));
        InMemoryWorkspaceKeyValueStore kvStore = new();
        DiscordWorkspaceSessionProvider sessionProvider = CreateSessionProvider(workspaceId, new Uri("http://localhost:8080"), clock: clock);
        DiscordContentFeedPosterService poster = new(kvStore, [], sessionProvider, clock);

        await kvStore.SetAsync(
            workspaceId,
            "discord_settings",
            "content_feed",
            "config",
            """{"enabled":true,"twitchClipsChannelId":"222222222222222222","youTubeVideosChannelId":"222222222222222299","maxItemsPerPoll":7}""",
            TestContext.Current.CancellationToken);

        DiscordContentFeedConfig loaded = await poster.GetConfigAsync(workspaceId, TestContext.Current.CancellationToken);

        _ = loaded.Enabled.Should().BeTrue();
        _ = loaded.MaxItemsPerPoll.Should().Be(7);
        _ = loaded.PlatformChannelIds.Should().BeNull();
        _ = loaded.PlatformActivityChannelIds.Should().BeNull();
        _ = loaded.ResolveChannelId("twitch", "clip").Should().Be("222222222222222222");
        _ = loaded.ResolveChannelId("YOUTUBE", "video").Should().Be("222222222222222299");
        _ = loaded.HasAnyChannelForPlatform("twitch").Should().BeTrue();
        _ = loaded.HasAnyChannelForPlatform("youtube").Should().BeTrue();
        _ = loaded.HasAnyChannelForPlatform("mastodon").Should().BeFalse();
    }

    [Fact]
    [Trait("Member", nameof(DiscordContentFeedPosterService.PollAndPostAsync))]
    public async Task PollAndPostAsyncWithSocialPlatformsRoutesByPlatformAndUsesAccentColors()
    {
        List<(string Path, string Body)> requests = [];
        KestrelMockServer mock = await KestrelMockServer.StartAsync(async context =>
        {
            requests.Add((context.Request.Path.Value ?? string.Empty, context.Items["CapturedBody"]?.ToString() ?? string.Empty));
            await KestrelMockServer.WriteJsonAsync(context, 200, new { id = "99010", channel_id = "222222222222222222" }).ConfigureAwait(false);
        });

        await using (mock.ConfigureAwait(false))
        {
            Guid workspaceId = Guid.NewGuid();
            FakeTimeProvider clock = new(new DateTimeOffset(2026, 6, 15, 12, 0, 0, TimeSpan.Zero));
            InMemoryWorkspaceKeyValueStore kvStore = new();
            DiscordWorkspaceSessionProvider sessionProvider = CreateSessionProvider(workspaceId, mock.BaseUri, clock: clock);

            TrackingContentFeedProvider mastodon = new("mastodon")
            {
                Items = [new PlatformContentFeedItem("mastodon", "m-1", "Mastodon post", new Uri("https://mastodon.social/@user/1"), clock.GetUtcNow(), ContentType: "posts")],
            };
            TrackingContentFeedProvider bluesky = new("bluesky")
            {
                Items = [new PlatformContentFeedItem("bluesky", "b-1", "Bluesky post", new Uri("https://bsky.app/profile/user/post/1"), clock.GetUtcNow(), ContentType: "posts")],
            };
            TrackingContentFeedProvider threads = new("threads")
            {
                Items = [new PlatformContentFeedItem("threads", "t-1", "Threads post", new Uri("https://www.threads.net/@user/post/1"), clock.GetUtcNow(), ContentType: "posts")],
            };
            TrackingContentFeedProvider custom = new("customsocial")
            {
                Items = [new PlatformContentFeedItem("customsocial", "c-1", "Custom post", new Uri("https://example.com/post/1"), clock.GetUtcNow(), ContentType: "posts")],
            };

            DiscordContentFeedPosterService poster = new(kvStore, [mastodon, bluesky, threads, custom], sessionProvider, clock);
            await poster.SaveConfigAsync(
                workspaceId,
                new DiscordContentFeedConfig(
                    Enabled: true,
                    PlatformChannelIds: new Dictionary<string, string>
                    {
                        ["Mastodon"] = "333333333333333301",
                        ["bluesky"] = "333333333333333302",
                        ["THREADS"] = "333333333333333303",
                        ["customsocial"] = "333333333333333304",
                    }),
                TestContext.Current.CancellationToken);

            int posted = await poster.PollAndPostAsync(workspaceId, TestContext.Current.CancellationToken);

            _ = posted.Should().Be(4);
            _ = requests.Should().HaveCount(4);

            AssertPostedColor(requests, "/channels/333333333333333301/messages", 0x6364FF);
            AssertPostedColor(requests, "/channels/333333333333333302/messages", 0x0085FF);
            AssertPostedColor(requests, "/channels/333333333333333303/messages", 0x101010);
            AssertPostedColor(requests, "/channels/333333333333333304/messages", 0x5865F2);
        }
    }

    [Fact]
    [Trait("Member", nameof(DiscordContentFeedPosterService.PollAndPostAsync))]
    public async Task PollAndPostAsyncWithActivityOverridesAndAliasesRoutesItemsAndFallsBackToPlatformDefault()
    {
        List<(string Path, string Body)> requests = [];
        KestrelMockServer mock = await KestrelMockServer.StartAsync(async context =>
        {
            requests.Add((context.Request.Path.Value ?? string.Empty, context.Items["CapturedBody"]?.ToString() ?? string.Empty));
            await KestrelMockServer.WriteJsonAsync(context, 200, new { id = "99020", channel_id = "444444444444444400" }).ConfigureAwait(false);
        });

        await using (mock.ConfigureAwait(false))
        {
            Guid workspaceId = Guid.NewGuid();
            FakeTimeProvider clock = new(new DateTimeOffset(2026, 6, 15, 12, 0, 0, TimeSpan.Zero));
            InMemoryWorkspaceKeyValueStore kvStore = new();
            DiscordWorkspaceSessionProvider sessionProvider = CreateSessionProvider(workspaceId, mock.BaseUri, clock: clock);

            TrackingContentFeedProvider mastodon = new("mastodon")
            {
                Items =
                [
                    new PlatformContentFeedItem("mastodon", "p-1", "Post", new Uri("https://mastodon.social/@u/p1"), clock.GetUtcNow(), ContentType: "posts"),
                    new PlatformContentFeedItem("mastodon", "m-1", "Mention", new Uri("https://mastodon.social/@u/m1"), clock.GetUtcNow(), ContentType: "mentions"),
                    new PlatformContentFeedItem("mastodon", "r-1", "Reply", new Uri("https://mastodon.social/@u/r1"), clock.GetUtcNow(), ContentType: "reply"),
                    new PlatformContentFeedItem("mastodon", "q-1", "Quote", new Uri("https://mastodon.social/@u/q1"), clock.GetUtcNow(), ContentType: "quote"),
                    new PlatformContentFeedItem("mastodon", "rp-1", "Repost", new Uri("https://mastodon.social/@u/rp1"), clock.GetUtcNow(), ContentType: "reposts"),
                    new PlatformContentFeedItem("mastodon", "other-1", "Other", new Uri("https://mastodon.social/@u/o1"), clock.GetUtcNow(), ContentType: "bookmark"),
                ],
            };

            DiscordContentFeedPosterService poster = new(kvStore, [mastodon], sessionProvider, clock);
            await poster.SaveConfigAsync(
                workspaceId,
                new DiscordContentFeedConfig(
                    Enabled: true,
                    PlatformChannelIds: new Dictionary<string, string>
                    {
                        ["mastodon"] = "444444444444444400",
                    },
                    PlatformActivityChannelIds: new Dictionary<string, IReadOnlyDictionary<string, string>>
                    {
                        ["Mastodon"] = new Dictionary<string, string>
                        {
                            ["Posts"] = "444444444444444401",
                            ["Mentions"] = "444444444444444402",
                            ["Reposts"] = "444444444444444403",
                        },
                    }),
                TestContext.Current.CancellationToken);

            int posted = await poster.PollAndPostAsync(workspaceId, TestContext.Current.CancellationToken);

            _ = posted.Should().Be(6);
            _ = requests.Should().Contain(r => r.Path.EndsWith("/channels/444444444444444401/messages", StringComparison.Ordinal) && r.Body.Contains("https://mastodon.social/@u/p1", StringComparison.Ordinal));
            _ = requests.Should().Contain(r => r.Path.EndsWith("/channels/444444444444444402/messages", StringComparison.Ordinal) && r.Body.Contains("https://mastodon.social/@u/m1", StringComparison.Ordinal));
            _ = requests.Should().Contain(r => r.Path.EndsWith("/channels/444444444444444402/messages", StringComparison.Ordinal) && r.Body.Contains("https://mastodon.social/@u/r1", StringComparison.Ordinal));
            _ = requests.Should().Contain(r => r.Path.EndsWith("/channels/444444444444444402/messages", StringComparison.Ordinal) && r.Body.Contains("https://mastodon.social/@u/q1", StringComparison.Ordinal));
            _ = requests.Should().Contain(r => r.Path.EndsWith("/channels/444444444444444403/messages", StringComparison.Ordinal) && r.Body.Contains("https://mastodon.social/@u/rp1", StringComparison.Ordinal));
            _ = requests.Should().Contain(r => r.Path.EndsWith("/channels/444444444444444400/messages", StringComparison.Ordinal) && r.Body.Contains("https://mastodon.social/@u/o1", StringComparison.Ordinal));
        }
    }

    [Fact]
    [Trait("Member", nameof(DiscordContentFeedPosterService.PollAndPostAsync))]
    public async Task PollAndPostAsyncWhenFeedContainsDiscordMentionsSanitizesEmbedAndSuppressesAllowedMentions()
    {
        List<string> bodies = [];
        KestrelMockServer mock = await KestrelMockServer.StartAsync(async context =>
        {
            bodies.Add(context.Items["CapturedBody"]?.ToString() ?? string.Empty);
            await KestrelMockServer.WriteJsonAsync(context, 200, new { id = "99030", channel_id = "555555555555555501" }).ConfigureAwait(false);
        });

        await using (mock.ConfigureAwait(false))
        {
            Guid workspaceId = Guid.NewGuid();
            FakeTimeProvider clock = new(new DateTimeOffset(2026, 6, 15, 12, 0, 0, TimeSpan.Zero));
            InMemoryWorkspaceKeyValueStore kvStore = new();
            DiscordWorkspaceSessionProvider sessionProvider = CreateSessionProvider(workspaceId, mock.BaseUri, clock: clock);

            TrackingContentFeedProvider bluesky = new("bluesky")
            {
                Items =
                [
                    new PlatformContentFeedItem(
                        "bluesky",
                        "san-1",
                        "Ping @everyone @here <@&123> <@!456> <@789> <#111> Update",
                        new Uri("https://bsky.app/profile/alice/post/san1"),
                        clock.GetUtcNow(),
                        AuthorName: "Alice @everyone <@&123> <@!456> <@789> <#111> @here",
                        ContentType: "posts @everyone <#111>"),
                ],
            };

            DiscordContentFeedPosterService poster = new(kvStore, [bluesky], sessionProvider, clock);
            await poster.SaveConfigAsync(
                workspaceId,
                new DiscordContentFeedConfig(
                    Enabled: true,
                    PlatformChannelIds: new Dictionary<string, string>
                    {
                        ["bluesky"] = "555555555555555501",
                    }),
                TestContext.Current.CancellationToken);

            int posted = await poster.PollAndPostAsync(workspaceId, TestContext.Current.CancellationToken);

            _ = posted.Should().Be(1);
            string body = bodies.Should().ContainSingle().Which;
            using JsonDocument doc = JsonDocument.Parse(body);
            JsonElement root = doc.RootElement;
            JsonElement embed = root.GetProperty("embeds")[0];

            string? title = embed.GetProperty("title").GetString();
            string? author = embed.GetProperty("author").GetProperty("name").GetString();
            string? footer = embed.GetProperty("footer").GetProperty("text").GetString();

            _ = title.Should().Be("Ping Update");
            _ = author.Should().Be("Alice");
            _ = footer.Should().Be("bluesky • posts");

            JsonElement allowedMentions = root.GetProperty("allowed_mentions");
            _ = allowedMentions.GetProperty("parse").GetArrayLength().Should().Be(0);
            _ = allowedMentions.GetProperty("replied_user").GetBoolean().Should().BeFalse();
        }
    }

    [Fact]
    [Trait("Member", nameof(DiscordContentFeedPosterService.PollAndPostAsync))]
    public async Task PollAndPostAsyncWhenProvidersAreUnconfiguredOrInvalidSkipsWithoutCallingProvider()
    {
        KestrelMockServer mock = await KestrelMockServer.StartAsync(async context => await KestrelMockServer.WriteJsonAsync(context, 200, new { id = "99040", channel_id = "666666666666666601" }).ConfigureAwait(false));

        await using (mock.ConfigureAwait(false))
        {
            Guid workspaceId = Guid.NewGuid();
            FakeTimeProvider clock = new(new DateTimeOffset(2026, 6, 15, 12, 0, 0, TimeSpan.Zero));
            InMemoryWorkspaceKeyValueStore kvStore = new();
            DiscordWorkspaceSessionProvider sessionProvider = CreateSessionProvider(workspaceId, mock.BaseUri, clock: clock);

            TrackingContentFeedProvider unconfigured = new("mastodon");
            TrackingContentFeedProvider invalidSnowflake = new("threads");
            TrackingContentFeedProvider configured = new("bluesky")
            {
                Items = [new PlatformContentFeedItem("bluesky", "ok-1", "Hello", new Uri("https://bsky.app/profile/u/post/ok1"), clock.GetUtcNow(), ContentType: "posts")],
            };

            DiscordContentFeedPosterService poster = new(kvStore, [unconfigured, invalidSnowflake, configured], sessionProvider, clock);
            await poster.SaveConfigAsync(
                workspaceId,
                new DiscordContentFeedConfig(
                    Enabled: true,
                    PlatformChannelIds: new Dictionary<string, string>
                    {
                        ["threads"] = "not-a-snowflake",
                        ["bluesky"] = "666666666666666601",
                    }),
                TestContext.Current.CancellationToken);

            int posted = await poster.PollAndPostAsync(workspaceId, TestContext.Current.CancellationToken);

            _ = posted.Should().Be(1);
            _ = unconfigured.CallCount.Should().Be(0);
            _ = invalidSnowflake.CallCount.Should().Be(0);
            _ = configured.CallCount.Should().Be(1);
        }
    }

    /// <summary>
    /// Asserts that a request targeting <paramref name="expectedPathSuffix"/> carried the expected embed color.
    /// </summary>
    /// <param name="requests">The captured REST requests.</param>
    /// <param name="expectedPathSuffix">The expected channel messages route suffix.</param>
    /// <param name="expectedColor">The expected 24-bit RGB embed color.</param>
    private static void AssertPostedColor(List<(string Path, string Body)> requests, string expectedPathSuffix, int expectedColor)
    {
        (string Path, string Body) match = requests.Should().ContainSingle(r => r.Path.EndsWith(expectedPathSuffix, StringComparison.Ordinal)).Which;
        using JsonDocument doc = JsonDocument.Parse(match.Body);
        _ = doc.RootElement.GetProperty("embeds")[0].GetProperty("color").GetInt32().Should().Be(expectedColor);
    }

    /// <summary>
    /// Stub <see cref="IPlatformContentFeedProvider"/> that counts calls to <see cref="GetLatestItemsAsync"/>.
    /// </summary>
    /// <param name="platformId">The platform identifier reported by the provider.</param>
    private sealed class TrackingContentFeedProvider(string platformId) : IPlatformContentFeedProvider
    {
        /// <inheritdoc />
        public string PlatformId { get; } = platformId;

        /// <summary>
        /// Gets the number of times <see cref="GetLatestItemsAsync"/> was invoked.
        /// </summary>
        public int CallCount { get; private set; }

        /// <summary>
        /// Gets or sets the items returned by <see cref="GetLatestItemsAsync"/>.
        /// </summary>
        public IReadOnlyList<PlatformContentFeedItem> Items { get; set; } = [];

        /// <inheritdoc />
        public ValueTask<IReadOnlyList<PlatformContentFeedItem>> GetLatestItemsAsync(
            Guid workspaceId,
            int maxResults = 5,
            CancellationToken cancellationToken = default)
        {
            this.CallCount++;
            return ValueTask.FromResult(this.Items);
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
