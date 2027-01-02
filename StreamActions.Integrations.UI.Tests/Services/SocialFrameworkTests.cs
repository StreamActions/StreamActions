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
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Time.Testing;
using StreamActions.Abstractions.Actions;
using StreamActions.Abstractions.Commands;
using StreamActions.Abstractions.Events;
using StreamActions.Abstractions.Messaging;
using StreamActions.Abstractions.Permissions;
using StreamActions.Abstractions.Platforms;
using StreamActions.Abstractions.Security;
using StreamActions.Abstractions.Storage;
using StreamActions.Core.Configuration;
using StreamActions.Core.Events;
using StreamActions.Core.Permissions;
using StreamActions.Daemon.Services;
using StreamActions.Integrations.Common;
using StreamActions.Integrations.Social;
using StreamActions.Integrations.UI.Actions;
using StreamActions.Integrations.UI.Commands;
using StreamActions.Integrations.UI.Plugins;
using StreamActions.Integrations.UI.Services;
using StreamActions.Integrations.UI.Services.Social;
using StreamActions.Integrations.UI.Tests.TestDoubles;
using System.Collections.Concurrent;
using System.Text.Json;
using Xunit;
using XunitTestContext = Xunit.TestContext;

namespace StreamActions.Integrations.UI.Tests.Services;

/// <summary>
/// Unit tests for the shared social media polling, auto-posting, repost rewards, content feed providers,
/// Action Block handlers, built-in commands, and DI wiring.
/// </summary>
public sealed class SocialFrameworkTests
{
    #region SocialWorkspaceConfigStore

    /// <summary>
    /// Verifies that <see cref="SocialWorkspaceConfigStore.SaveConfigAsync"/> clamps poll delays,
    /// auto-post cooldowns, periodic interval minimums, and own-post retention TTLs.
    /// </summary>
    /// <returns>A task representing the asynchronous test execution.</returns>
    [Fact]
    [Trait("Member", "SaveConfigAsync")]
    public async Task SaveConfigAsync_WhenValuesBelowMinimums_ClampsAllBounds()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        Guid workspaceId = Guid.NewGuid();
        InMemoryWorkspaceKeyValueStore kv = new();
        SocialWorkspaceConfigStore store = new(kv);

        SocialWorkspaceConfig raw = new()
        {
            OwnPostsRetentionMinutes = 5,
            Platforms = new Dictionary<string, SocialPlatformSettings>
            {
                [IntegrationProviderIds.Mastodon] = new()
                {
                    Enabled = true,
                    Posts = new() { PollDelaySeconds = 1, EnableChatAnnouncements = true },
                    Mentions = new() { PollDelaySeconds = 5, EnableChatAnnouncements = true },
                    Reposts = new() { PollDelaySeconds = 10, EnableRepostRewards = true },
                },
            },
            AutoPost = new()
            {
                GoLiveCooldownMinutes = 0,
                GameChangeCooldownMinutes = 1,
                PeriodicIntervalMinutes = 30,
            },
            RepostRewards = new()
            {
                PointsAmount = -50,
                CooldownMinutes = -10,
            },
        };

        SocialWorkspaceConfig saved = await store.SaveConfigAsync(workspaceId, raw, ct);
        SocialPlatformSettings mastodon = saved.GetPlatform(IntegrationProviderIds.Mastodon);

        _ = saved.OwnPostsRetentionMinutes.Should().Be(60);
        _ = mastodon.GetEffectivePollDelaySeconds(SocialPollType.Posts).Should().Be(15);
        _ = mastodon.GetEffectivePollDelaySeconds(SocialPollType.Mentions).Should().Be(60);
        _ = mastodon.GetEffectivePollDelaySeconds(SocialPollType.Reposts).Should().Be(60);
        _ = saved.AutoPost!.GoLiveCooldownMinutes.Should().Be(1);
        _ = saved.AutoPost.GameChangeCooldownMinutes.Should().Be(5);
        _ = saved.AutoPost.PeriodicIntervalMinutes.Should().Be(180);
        _ = saved.RepostRewards!.PointsAmount.Should().Be(0);
        _ = saved.RepostRewards.CooldownMinutes.Should().Be(0);
    }

    #endregion SocialWorkspaceConfigStore

    #region SocialPollerService

    /// <summary>
    /// Verifies that <see cref="SocialPollerService.PollWorkspaceOnceAsync"/> primes on first run,
    /// after prolonged downtime, and after a linked account change without announcing or awarding stale rewards.
    /// </summary>
    /// <returns>A task representing the asynchronous test execution.</returns>
    [Fact]
    [Trait("Member", "PollWorkspaceOnceAsync")]
    public async Task PollWorkspaceOnceAsync_OnFirstRunDowntimeAndAccountChange_RunsPrimeOnlyWithoutAnnouncements()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        Guid workspaceId = Guid.NewGuid();
        FakeTimeProvider clock = new(new DateTimeOffset(2026, 12, 1, 12, 0, 0, TimeSpan.Zero));
        InMemoryWorkspaceKeyValueStore kv = new();
        SocialWorkspaceConfigStore configStore = new(kv);
        WorkspaceIntegrationLedgerService ledger = new(kv);
        RecordingChatDispatcher chat = new();
        RecordingPlatformEventCoordinator coordinator = new();
        FakeSocialPlatform mastodon = new(IntegrationProviderIds.Mastodon, "Mastodon", supportsRepostRewards: true)
        {
            FetchResponses =
            {
                [SocialPollType.Posts] =
                [
                    CreateItem("p1", IntegrationProviderIds.Mastodon, SocialItemType.Post, "acct-1", "alice", "Historical post", clock.GetUtcNow().AddMinutes(-5)),
                ],
                [SocialPollType.Reposts] =
                [
                    CreateItem("r1", IntegrationProviderIds.Mastodon, SocialItemType.Repost, "viewer-1", "bob", "Historical repost", clock.GetUtcNow().AddMinutes(-4)),
                ],
            },
        };
        StubSocialPlatformResolver resolver = new(mastodon);
        InMemoryViewerLoyaltyStore loyalty = new();
        using SocialRepostRewardService rewardService = new(kv, configStore, resolver, loyalty, chat, clock);

        _ = await configStore.SaveConfigAsync(
            workspaceId,
            new SocialWorkspaceConfig
            {
                Platforms = new Dictionary<string, SocialPlatformSettings>
                {
                    [IntegrationProviderIds.Mastodon] = new()
                    {
                        Enabled = true,
                        LinkedAccountId = "acct-1",
                        Posts = new() { EnableChatAnnouncements = true, EnableDiscordAnnouncements = true, PollDelaySeconds = 15 },
                        Reposts = new() { EnableRepostRewards = true, EnableChatAnnouncements = true, PollDelaySeconds = 60 },
                    },
                },
                RepostRewards = new() { Enabled = true, PointsAmount = 50, CooldownMinutes = 240 },
            },
            ct);

        using SocialPollerService poller = new(kv, configStore, resolver, ledger, rewardService, coordinator, moderationEvaluator: null, chat, clock);

        // First run: primeOnly
        SocialPollCycleResult first = await poller.PollWorkspaceOnceAsync(workspaceId, ct);
        _ = first.PrimedFeeds.Should().Be(2);
        _ = first.ItemsAnnounced.Should().Be(0);
        _ = first.RepostRewardsAwarded.Should().Be(0);
        _ = chat.Messages.Should().BeEmpty();

        // Advance past downtime threshold (> 3600s) and add newer post: primeOnly again
        clock.Advance(TimeSpan.FromMinutes(65));
        mastodon.FetchResponses[SocialPollType.Posts] =
        [
            CreateItem("p2", IntegrationProviderIds.Mastodon, SocialItemType.Post, "acct-1", "alice", "Post during downtime", clock.GetUtcNow()),
        ];
        SocialPollCycleResult afterDowntime = await poller.PollWorkspaceOnceAsync(workspaceId, ct);
        _ = afterDowntime.PrimedFeeds.Should().Be(2);
        _ = afterDowntime.ItemsAnnounced.Should().Be(0);
        _ = chat.Messages.Should().BeEmpty();

        // Advance 2 minutes and switch linked account: primeOnly again
        clock.Advance(TimeSpan.FromMinutes(2));
        SocialWorkspaceConfig updated = await configStore.GetConfigAsync(workspaceId, ct);
        Dictionary<string, SocialPlatformSettings> nextPlatforms = new(updated.Platforms!)
        {
            [IntegrationProviderIds.Mastodon] = updated.GetPlatform(IntegrationProviderIds.Mastodon) with { LinkedAccountId = "acct-2" },
        };
        _ = await configStore.SaveConfigAsync(workspaceId, updated with { Platforms = nextPlatforms }, ct);
        mastodon.FetchResponses[SocialPollType.Posts] =
        [
            CreateItem("p3", IntegrationProviderIds.Mastodon, SocialItemType.Post, "acct-2", "alice2", "Other account post", clock.GetUtcNow()),
        ];

        SocialPollCycleResult afterAccountChange = await poller.PollWorkspaceOnceAsync(workspaceId, ct);
        _ = afterAccountChange.PrimedFeeds.Should().Be(2);
        _ = afterAccountChange.ItemsAnnounced.Should().Be(0);
        _ = chat.Messages.Should().BeEmpty();
    }

    /// <summary>
    /// Verifies that persisted own-post TTL memory suppresses self-created posts across poller restarts within 1 hour,
    /// and mentions exclude the streamer's own account ID.
    /// </summary>
    /// <returns>A task representing the asynchronous test execution.</returns>
    [Fact]
    [Trait("Member", "PollWorkspaceOnceAsync")]
    public async Task PollWorkspaceOnceAsync_WithPersistedOwnPostsAndSelfMention_SuppressesBothAcrossRestart()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        Guid workspaceId = Guid.NewGuid();
        FakeTimeProvider clock = new(new DateTimeOffset(2026, 12, 1, 14, 0, 0, TimeSpan.Zero));
        InMemoryWorkspaceKeyValueStore kv = new();
        SocialWorkspaceConfigStore configStore = new(kv);
        WorkspaceIntegrationLedgerService ledger = new(kv);
        RecordingChatDispatcher chat = new();
        RecordingPlatformEventCoordinator coordinator = new();
        FakeSocialPlatform bluesky = new(IntegrationProviderIds.Bluesky, "Bluesky", supportsRepostRewards: true);
        StubSocialPlatformResolver resolver = new(bluesky);
        using SocialRepostRewardService rewardService = new(kv, configStore, resolver, loyaltyStore: null, chatDispatcher: chat, clock);

        _ = await configStore.SaveConfigAsync(
            workspaceId,
            new SocialWorkspaceConfig
            {
                Platforms = new Dictionary<string, SocialPlatformSettings>
                {
                    [IntegrationProviderIds.Bluesky] = new()
                    {
                        Enabled = true,
                        LinkedAccountId = "did:plc:streamer",
                        Posts = new() { EnableChatAnnouncements = true, PollDelaySeconds = 15 },
                        Mentions = new() { EnableChatAnnouncements = true, PollDelaySeconds = 60 },
                    },
                },
            },
            ct);

        using (SocialPollerService beforeRestart = new(kv, configStore, resolver, ledger, rewardService, coordinator, null, chat, clock))
        {
            _ = await beforeRestart.PollWorkspaceOnceAsync(workspaceId, ct); // prime
            await beforeRestart.RegisterOwnPostAsync(workspaceId, IntegrationProviderIds.Bluesky, "at://did:plc:streamer/post/bot1", ct);
        }

        // Advance 10 minutes (< 1h TTL) and instantiate a fresh poller simulating restart.
        clock.Advance(TimeSpan.FromMinutes(10));
        bluesky.FetchResponses[SocialPollType.Posts] =
        [
            CreateItem("at://did:plc:streamer/post/bot1", IntegrationProviderIds.Bluesky, SocialItemType.Post, "did:plc:streamer", "me.bsky.social", "Bot auto post", clock.GetUtcNow().AddSeconds(-30)),
            CreateItem("at://did:plc:streamer/post/human1", IntegrationProviderIds.Bluesky, SocialItemType.Post, "did:plc:streamer", "me.bsky.social", "Human post", clock.GetUtcNow()),
        ];
        bluesky.FetchResponses[SocialPollType.Mentions] =
        [
            CreateItem("m-self", IntegrationProviderIds.Bluesky, SocialItemType.Mention, "did:plc:streamer", "me.bsky.social", "Self mention", clock.GetUtcNow().AddSeconds(-10)),
            CreateItem("m-viewer", IntegrationProviderIds.Bluesky, SocialItemType.Mention, "did:plc:viewer", "viewer.bsky.social", "Hey streamer!", clock.GetUtcNow()),
        ];

        using SocialPollerService afterRestart = new(kv, configStore, resolver, ledger, rewardService, coordinator, null, chat, clock);
        SocialPollCycleResult result = await afterRestart.PollWorkspaceOnceAsync(workspaceId, ct);

        _ = result.ItemsSuppressedOwnPost.Should().Be(1);
        _ = result.ItemsSuppressedOwnAccount.Should().Be(1);
        _ = result.ItemsAnnounced.Should().Be(2);
        _ = chat.Messages.Should().HaveCount(2);
        _ = chat.Messages.Select(static m => m.Message).Should().NotContain(static msg => msg.Contains("Bot auto post", StringComparison.Ordinal));
        _ = chat.Messages.Select(static m => m.Message).Should().NotContain(static msg => msg.Contains("Self mention", StringComparison.Ordinal));
    }

    /// <summary>
    /// Verifies that polling caps announcements at 3 oldest-first while storing the newest item in the ledger,
    /// routes viewer items through coordinator and moderation, and sanitizes chat and Discord text.
    /// </summary>
    /// <returns>A task representing the asynchronous test execution.</returns>
    [Fact]
    [Trait("Member", "PollWorkspaceOnceAsync")]
    public async Task PollWorkspaceOnceAsync_WithFiveItemsModerationAndUnsafeText_CapsAtThreeSanitizesAndBlocksFlagged()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        Guid workspaceId = Guid.NewGuid();
        FakeTimeProvider clock = new(new DateTimeOffset(2026, 12, 1, 15, 0, 0, TimeSpan.Zero));
        InMemoryWorkspaceKeyValueStore kv = new();
        SocialWorkspaceConfigStore configStore = new(kv);
        WorkspaceIntegrationLedgerService ledger = new(kv);
        RecordingChatDispatcher chat = new();
        RecordingPlatformEventCoordinator coordinator = new();
        StubModerationEvaluator moderation = new(text => text.Contains("badword", StringComparison.OrdinalIgnoreCase));
        FakeSocialPlatform mastodon = new(IntegrationProviderIds.Mastodon, "Mastodon", supportsRepostRewards: true);
        StubSocialPlatformResolver resolver = new(mastodon);
        using SocialRepostRewardService rewardService = new(kv, configStore, resolver, null, chat, clock);

        _ = await configStore.SaveConfigAsync(
            workspaceId,
            new SocialWorkspaceConfig
            {
                Platforms = new Dictionary<string, SocialPlatformSettings>
                {
                    [IntegrationProviderIds.Mastodon] = new()
                    {
                        Enabled = true,
                        LinkedAccountId = "acct-streamer",
                        Posts = new() { EnableChatAnnouncements = true, EnableDiscordAnnouncements = true, PollDelaySeconds = 15 },
                        Mentions = new() { EnableChatAnnouncements = true, EnableDiscordAnnouncements = true, PollDelaySeconds = 60 },
                    },
                },
            },
            ct);

        using SocialPollerService poller = new(kv, configStore, resolver, ledger, rewardService, coordinator, moderation, chat, clock);
        _ = await poller.PollWorkspaceOnceAsync(workspaceId, ct); // prime

        clock.Advance(TimeSpan.FromMinutes(2));
        DateTimeOffset baseTime = clock.GetUtcNow();
        mastodon.FetchResponses[SocialPollType.Posts] =
        [
            CreateItem("p5", IntegrationProviderIds.Mastodon, SocialItemType.Post, "acct-streamer", "streamer", "Fifth post newest", baseTime.AddSeconds(5)),
            CreateItem("p1", IntegrationProviderIds.Mastodon, SocialItemType.Post, "acct-streamer", "streamer", "/.ban First post " + new string('x', 300), baseTime.AddSeconds(1)),
            CreateItem("p3", IntegrationProviderIds.Mastodon, SocialItemType.Post, "acct-streamer", "streamer", "Third post @everyone <@&123>", baseTime.AddSeconds(3)),
            CreateItem("p2", IntegrationProviderIds.Mastodon, SocialItemType.Post, "acct-streamer", "streamer", "Second post @here <#99>", baseTime.AddSeconds(2)),
            CreateItem("p4", IntegrationProviderIds.Mastodon, SocialItemType.Post, "acct-streamer", "streamer", "Fourth post", baseTime.AddSeconds(4)),
        ];
        mastodon.FetchResponses[SocialPollType.Mentions] =
        [
            CreateItem("m-bad", IntegrationProviderIds.Mastodon, SocialItemType.Mention, "viewer-bad", "bad", "Contains badword here", baseTime.AddSeconds(1)),
            CreateItem("m-good", IntegrationProviderIds.Mastodon, SocialItemType.Reply, "viewer-ok", "good", "/hello @everyone <@!42>", baseTime.AddSeconds(2)),
        ];

        SocialPollCycleResult result = await poller.PollWorkspaceOnceAsync(workspaceId, ct);

        _ = result.ItemsBlockedByModeration.Should().Be(1);
        _ = result.ItemsAnnounced.Should().Be(4); // 3 posts + 1 approved mention

        SocialLedgerEntry? latestPost = await ledger.GetLatestSocialByPlatformAsync(workspaceId, IntegrationProviderIds.Mastodon, ct);
        _ = latestPost.Should().NotBeNull();
        _ = latestPost.Id.Should().Be("p5");

        _ = chat.Messages.Should().OnlyContain(static m => m.Message.Length <= 250 && !m.Message.StartsWith('/') && !m.Message.StartsWith('.'));
        _ = chat.Messages.Should().NotContain(static m => m.Message.Contains("badword", StringComparison.OrdinalIgnoreCase));
        _ = chat.Messages.Should().NotContain(static m => m.Message.Contains("Fourth post", StringComparison.Ordinal));
        _ = chat.Messages.Should().NotContain(static m => m.Message.Contains("Fifth post", StringComparison.Ordinal));

        _ = coordinator.Events.Should().Contain(static e => e.EventType == "core.social.post");
        _ = coordinator.Events.Should().Contain(static e => e.EventType == "core.social.mention");

        IReadOnlyList<SocialPendingFeedItem> pendingFeed = await poller.GetPendingFeedItemsAsync(workspaceId, IntegrationProviderIds.Mastodon, 10, ct);
        _ = pendingFeed.Should().HaveCount(4);
        _ = pendingFeed.Should().NotContain(static f => f.Title.Contains("@everyone", StringComparison.OrdinalIgnoreCase));
        _ = pendingFeed.Should().NotContain(static f => f.Title.Contains("@here", StringComparison.OrdinalIgnoreCase));
        _ = pendingFeed.Should().NotContain(static f => f.Title.Contains("<@&123>", StringComparison.Ordinal));
        _ = pendingFeed.Should().NotContain(static f => f.Title.Contains("<@!42>", StringComparison.Ordinal));
        _ = pendingFeed.Should().NotContain(static f => f.Title.Contains("<#99>", StringComparison.Ordinal));
    }

    /// <summary>
    /// Verifies that <see cref="SocialPollerService"/> only polls enabled feed categories and skips Threads reposts.
    /// </summary>
    /// <returns>A task representing the asynchronous test execution.</returns>
    [Fact]
    [Trait("Member", "PollWorkspaceOnceAsync")]
    public async Task PollWorkspaceOnceAsync_WithDisabledFeedsAndThreadsReposts_OnlyPollsSupportedEnabledFeeds()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        Guid workspaceId = Guid.NewGuid();
        InMemoryWorkspaceKeyValueStore kv = new();
        SocialWorkspaceConfigStore configStore = new(kv);
        WorkspaceIntegrationLedgerService ledger = new(kv);
        FakeSocialPlatform threads = new(IntegrationProviderIds.Threads, "Threads", supportsRepostRewards: false);
        StubSocialPlatformResolver resolver = new(threads);
        using SocialRepostRewardService rewardService = new(kv, configStore, resolver);

        _ = await configStore.SaveConfigAsync(
            workspaceId,
            new SocialWorkspaceConfig
            {
                Platforms = new Dictionary<string, SocialPlatformSettings>
                {
                    [IntegrationProviderIds.Threads] = new()
                    {
                        Enabled = true,
                        LinkedAccountId = "threads-1",
                        Posts = new() { EnableChatAnnouncements = true },
                        Mentions = new() { EnableChatAnnouncements = false, EnableDiscordAnnouncements = false },
                        Reposts = new() { EnableRepostRewards = true, EnableChatAnnouncements = true },
                    },
                },
            },
            ct);

        using SocialPollerService poller = new(kv, configStore, resolver, ledger, rewardService);
        _ = await poller.PollWorkspaceOnceAsync(workspaceId, ct);

        _ = threads.FetchedPollTypes.Should().Equal(SocialPollType.Posts);
    }

    #endregion SocialPollerService

    #region SocialAutoPostService

    /// <summary>
    /// Verifies template rendering, dry-run preview counts, overflow truncation, and rejection reporting.
    /// </summary>
    /// <returns>A task representing the asynchronous test execution.</returns>
    [Fact]
    [Trait("Member", "PreviewAutoPostAsync")]
    public async Task PreviewAutoPostAsync_WithLongTemplateAndMixedOverflowPolicies_ComputesCountsAndOverflowCorrectly()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        Guid workspaceId = Guid.NewGuid();
        InMemoryWorkspaceKeyValueStore kv = new();
        SocialWorkspaceConfigStore configStore = new(kv);
        WorkspaceIntegrationLedgerService ledger = new(kv);
        StubSocialPlatformResolver resolver = new();
        using SocialRepostRewardService rewardService = new(kv, configStore, resolver);
        using SocialPollerService poller = new(kv, configStore, resolver, ledger, rewardService);
        using SocialAutoPostService autoPost = new(kv, configStore, resolver, poller);

        _ = await configStore.SaveConfigAsync(
            workspaceId,
            new SocialWorkspaceConfig
            {
                Platforms = new Dictionary<string, SocialPlatformSettings>
                {
                    [IntegrationProviderIds.Bluesky] = new() { Enabled = true, OverflowBehavior = SocialOverflowBehaviors.Truncate },
                    [IntegrationProviderIds.Threads] = new() { Enabled = true, OverflowBehavior = SocialOverflowBehaviors.Reject },
                },
            },
            ct);

        string rendered = autoPost.RenderTemplate(
            "LIVE: {title} | {game} ({uptime}){nl}{stream_url}",
            "Boss Rush",
            "Action RPG",
            TimeSpan.FromMinutes(95),
            new Uri("https://twitch.tv/example"));
        _ = rendered.Should().Be("LIVE: Boss Rush | Action RPG (1h 35m)\nhttps://twitch.tv/example");

        string longTitle = new('A', 600);
        IReadOnlyList<SocialAutoPostPreviewItem> previews = await autoPost.PreviewAutoPostAsync(
            workspaceId,
            "{title}",
            longTitle,
            null,
            null,
            null,
            ct);

        SocialAutoPostPreviewItem bluesky = previews.Should().ContainSingle(static p => p.PlatformId == IntegrationProviderIds.Bluesky).Subject;
        _ = bluesky.WasTruncated.Should().BeTrue();
        _ = bluesky.WasRejected.Should().BeFalse();
        _ = bluesky.FinalGraphemeCount.Should().BeLessThanOrEqualTo(300);

        SocialAutoPostPreviewItem threads = previews.Should().ContainSingle(static p => p.PlatformId == IntegrationProviderIds.Threads).Subject;
        _ = threads.WasRejected.Should().BeTrue();
        _ = threads.WasTruncated.Should().BeFalse();
        _ = threads.RejectionReason.Should().NotBeNullOrWhiteSpace();
    }

    /// <summary>
    /// Verifies persisted go-live (15m) and game-change (1h) cooldowns, non-empty game guard,
    /// periodic interval (&gt;= 180m) reset while offline, parallel fan-out, and own-post suppression recording.
    /// </summary>
    /// <returns>A task representing the asynchronous test execution.</returns>
    [Fact]
    [Trait("Member", "HandleStreamOnlineAsync")]
    public async Task AutoPostLifecycle_EnforcesCooldownsOfflineResetParallelDispatchAndOwnPostRecording()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        Guid workspaceId = Guid.NewGuid();
        FakeTimeProvider clock = new(new DateTimeOffset(2026, 12, 1, 16, 0, 0, TimeSpan.Zero));
        InMemoryWorkspaceKeyValueStore kv = new();
        SocialWorkspaceConfigStore configStore = new(kv);
        WorkspaceIntegrationLedgerService ledger = new(kv);
        FakeSocialPlatform mastodon = new(IntegrationProviderIds.Mastodon, "Mastodon", supportsRepostRewards: true);
        FakeSocialPlatform bluesky = new(IntegrationProviderIds.Bluesky, "Bluesky", supportsRepostRewards: true);
        StubSocialPlatformResolver resolver = new(mastodon, bluesky);
        using SocialRepostRewardService rewardService = new(kv, configStore, resolver, null, null, clock);
        using SocialPollerService poller = new(kv, configStore, resolver, ledger, rewardService, null, null, null, clock);

        _ = await configStore.SaveConfigAsync(
            workspaceId,
            new SocialWorkspaceConfig
            {
                Platforms = new Dictionary<string, SocialPlatformSettings>
                {
                    [IntegrationProviderIds.Mastodon] = new() { Enabled = true, LinkedAccountId = "m1" },
                    [IntegrationProviderIds.Bluesky] = new() { Enabled = true, LinkedAccountId = "b1" },
                },
                AutoPost = new()
                {
                    GoLiveEnabled = true,
                    GoLiveCooldownMinutes = 15,
                    GameChangeEnabled = true,
                    GameChangeCooldownMinutes = 60,
                    PeriodicWhileLiveEnabled = true,
                    PeriodicIntervalMinutes = 180,
                    StreamUrl = new Uri("https://twitch.tv/example"),
                },
            },
            ct);

        using (SocialAutoPostService autoPostBeforeRestart = new(kv, configStore, resolver, poller, safeHttpClient: null, clock))
        {
            SocialAutoPostDispatchResult goLive1 = await autoPostBeforeRestart.HandleStreamOnlineAsync(workspaceId, "Opening", "RPG", null, ct);
            _ = goLive1.SucceededCount.Should().Be(2);
            _ = mastodon.PublishedPosts.Should().HaveCount(1);
            _ = bluesky.PublishedPosts.Should().HaveCount(1);
        }

        // Restart simulator: go-live cooldown persisted across instances.
        clock.Advance(TimeSpan.FromMinutes(10));
        using SocialAutoPostService autoPost = new(kv, configStore, resolver, poller, safeHttpClient: null, clock);
        SocialAutoPostDispatchResult goLiveCooldown = await autoPost.HandleStreamOnlineAsync(workspaceId, "Restart", "RPG", null, ct);
        _ = goLiveCooldown.SucceededCount.Should().Be(0);
        _ = goLiveCooldown.SkippedReason.Should().Contain("cooldown");

        // Empty game guard blocks game-change post.
        SocialAutoPostDispatchResult emptyGame = await autoPost.HandleChannelUpdateAsync(workspaceId, "New title", "   ", null, ct);
        _ = emptyGame.SucceededCount.Should().Be(0);
        _ = emptyGame.SkippedReason.Should().Contain("empty");

        // Valid game change posts once, then respects 60m cooldown.
        SocialAutoPostDispatchResult game1 = await autoPost.HandleChannelUpdateAsync(workspaceId, "New title", "Puzzle", null, ct);
        _ = game1.SucceededCount.Should().Be(2);
        clock.Advance(TimeSpan.FromMinutes(30));
        SocialAutoPostDispatchResult gameCooldown = await autoPost.HandleChannelUpdateAsync(workspaceId, "New title 2", "Strategy", null, ct);
        _ = gameCooldown.SucceededCount.Should().Be(0);
        _ = gameCooldown.SkippedReason.Should().Contain("cooldown");

        // Periodic tick before 180m elapsed does not post.
        SocialAutoPostDispatchResult periodicEarly = await autoPost.ProcessPeriodicTickAsync(workspaceId, ct);
        _ = periodicEarly.SucceededCount.Should().Be(0);

        // Going offline resets periodic timer; coming back online waits full 180m.
        await autoPost.HandleStreamOfflineAsync(workspaceId, ct);
        SocialAutoPostDispatchResult offlineTick = await autoPost.ProcessPeriodicTickAsync(workspaceId, ct);
        _ = offlineTick.SkippedReason.Should().Contain("offline");

        clock.Advance(TimeSpan.FromMinutes(20));
        _ = await autoPost.HandleStreamOnlineAsync(workspaceId, "Round 2", "Strategy", null, ct);
        clock.Advance(TimeSpan.FromMinutes(179));
        _ = (await autoPost.ProcessPeriodicTickAsync(workspaceId, ct)).SucceededCount.Should().Be(0);

        clock.Advance(TimeSpan.FromMinutes(1));
        SocialAutoPostDispatchResult periodicDue = await autoPost.ProcessPeriodicTickAsync(workspaceId, ct);
        _ = periodicDue.SucceededCount.Should().Be(2);

        // Verify persisted ownPosts memory contains the published post IDs.
        string? ownPostsJson = await kv.GetStringAsync(
            workspaceId,
            SocialWorkspaceDefaults.SettingsTableName,
            SocialWorkspaceDefaults.SocialSectionName,
            SocialWorkspaceDefaults.OwnPostsVariableName,
            null,
            ct);
        _ = ownPostsJson.Should().NotBeNullOrWhiteSpace();
        _ = ownPostsJson.Should().Contain(mastodon.PublishedPosts[^1].PostId);
        _ = ownPostsJson.Should().NotContain(mastodon.PublishedPosts[0].PostId);
    }

    /// <summary>
    /// Verifies that <see cref="SocialAutoPostService.FetchThumbnailBytesAsync"/> enforces the 1 MiB response cap
    /// through <see cref="ISafeExternalHttpClient"/>.
    /// </summary>
    /// <returns>A task representing the asynchronous test execution.</returns>
    [Fact]
    [Trait("Member", "FetchThumbnailBytesAsync")]
    public async Task FetchThumbnailBytesAsync_WhenThumbnailExceedsOneMiB_ReturnsFailure()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        Guid workspaceId = Guid.NewGuid();
        InMemoryWorkspaceKeyValueStore kv = new();
        SocialWorkspaceConfigStore configStore = new(kv);
        WorkspaceIntegrationLedgerService ledger = new(kv);
        StubSocialPlatformResolver resolver = new();
        using SocialRepostRewardService rewardService = new(kv, configStore, resolver);
        using SocialPollerService poller = new(kv, configStore, resolver, ledger, rewardService);

        StubSafeExternalHttpClient oversizedClient = new(
            new SafeExternalHttpBytesResponse(
                200,
                new byte[SocialWorkspaceDefaults.MaxThumbnailBytes + 1],
                false,
                null,
                "image/png",
                new Dictionary<string, IReadOnlyList<string>>()));

        using SocialAutoPostService autoPost = new(kv, configStore, resolver, poller, oversizedClient);
        SocialLinkCardFetchResult oversized = await autoPost.FetchThumbnailBytesAsync(workspaceId, new Uri("https://cdn.example.com/big.png"), ct);
        _ = oversized.Succeeded.Should().BeFalse();
        _ = oversized.ErrorMessage.Should().Contain("1048576");
        _ = oversizedClient.LastMaxResponseBytes.Should().Be(SocialWorkspaceDefaults.MaxThumbnailBytes);

        StubSafeExternalHttpClient validClient = new(
            new SafeExternalHttpBytesResponse(
                200,
                new byte[512],
                false,
                null,
                "image/png",
                new Dictionary<string, IReadOnlyList<string>>()));

        using SocialAutoPostService validAutoPost = new(kv, configStore, resolver, poller, validClient);
        SocialLinkCardFetchResult valid = await validAutoPost.FetchThumbnailBytesAsync(workspaceId, new Uri("https://cdn.example.com/ok.png"), ct);
        _ = valid.Succeeded.Should().BeTrue();
        _ = valid.Content.Should().HaveCount(512);
    }

    #endregion SocialAutoPostService

    #region SocialRepostRewardService

    /// <summary>
    /// Verifies handle registration rejects duplicate claims and Threads, and repost processing is uncapped per poll,
    /// deduplicated by immutable <see cref="SocialItem.AuthorId"/>, and enforces the persisted 4-hour cooldown.
    /// </summary>
    /// <returns>A task representing the asynchronous test execution.</returns>
    [Fact]
    [Trait("Member", "ProcessRepostsAsync")]
    public async Task RepostRewards_ValidatesRegistrationsDeduplicatesByAuthorIdAndEnforcesFourHourCooldown()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        Guid workspaceId = Guid.NewGuid();
        FakeTimeProvider clock = new(new DateTimeOffset(2026, 12, 1, 18, 0, 0, TimeSpan.Zero));
        InMemoryWorkspaceKeyValueStore kv = new();
        SocialWorkspaceConfigStore configStore = new(kv);
        InMemoryViewerLoyaltyStore loyalty = new();
        RecordingChatDispatcher chat = new();

        FakeSocialPlatform bluesky = new(IntegrationProviderIds.Bluesky, "Bluesky", supportsRepostRewards: true);
        FakeSocialPlatform threads = new(IntegrationProviderIds.Threads, "Threads", supportsRepostRewards: false);
        for (int index = 1; index <= 5; index++)
        {
            bluesky.HandleDirectory[$"viewer{index}.bsky.social"] = $"did:plc:v{index}";
        }

        StubSocialPlatformResolver resolver = new(bluesky, threads);
        _ = await configStore.SaveConfigAsync(
            workspaceId,
            new SocialWorkspaceConfig
            {
                Platforms = new Dictionary<string, SocialPlatformSettings>
                {
                    [IntegrationProviderIds.Bluesky] = new() { Enabled = true, LinkedAccountId = "did:plc:streamer" },
                    [IntegrationProviderIds.Threads] = new() { Enabled = true, LinkedAccountId = "threads-1" },
                },
                RepostRewards = new()
                {
                    Enabled = true,
                    PointsAmount = 100,
                    CooldownMinutes = 240,
                    AnnounceInChat = true,
                },
            },
            ct);

        using SocialRepostRewardService service = new(kv, configStore, resolver, loyalty, chat, clock);

        // Threads rejected cleanly.
        SocialHandleRegistrationResult threadsReg = await service.RegisterViewerHandleAsync(workspaceId, IntegrationProviderIds.Threads, "u-t", "Threader", "threader", cancellationToken: ct);
        _ = threadsReg.Succeeded.Should().BeFalse();

        // Register 5 viewers on Bluesky.
        for (int index = 1; index <= 5; index++)
        {
            SocialHandleRegistrationResult reg = await service.RegisterViewerHandleAsync(
                workspaceId,
                IntegrationProviderIds.Bluesky,
                $"u{index}",
                $"Viewer{index}",
                $"@viewer{index}.bsky.social",
                cancellationToken: ct);
            _ = reg.Succeeded.Should().BeTrue();
        }

        // Duplicate claim by another viewer rejected.
        SocialHandleRegistrationResult duplicate = await service.RegisterViewerHandleAsync(
            workspaceId,
            IntegrationProviderIds.Bluesky,
            "u-thief",
            "Thief",
            "viewer1.bsky.social",
            cancellationToken: ct);
        _ = duplicate.Succeeded.Should().BeFalse();

        // Process 5 distinct viewers + 1 duplicate AuthorId in the same poll (uncapped > MaxAnnouncePerPoll = 3).
        List<SocialItem> reposts =
        [
            CreateItem("r1", IntegrationProviderIds.Bluesky, SocialItemType.Repost, "did:plc:v1", "viewer1.bsky.social", "rp", clock.GetUtcNow()),
            CreateItem("r1-dup", IntegrationProviderIds.Bluesky, SocialItemType.Repost, "did:plc:v1", "viewer1.bsky.social", "rp", clock.GetUtcNow()),
            CreateItem("r2", IntegrationProviderIds.Bluesky, SocialItemType.Repost, "did:plc:v2", "viewer2.bsky.social", "rp", clock.GetUtcNow()),
            CreateItem("r3", IntegrationProviderIds.Bluesky, SocialItemType.Repost, "did:plc:v3", "viewer3.bsky.social", "rp", clock.GetUtcNow()),
            CreateItem("r4", IntegrationProviderIds.Bluesky, SocialItemType.Repost, "did:plc:v4", "viewer4.bsky.social", "rp", clock.GetUtcNow()),
            CreateItem("r5", IntegrationProviderIds.Bluesky, SocialItemType.Repost, "did:plc:v5", "viewer5.bsky.social", "rp", clock.GetUtcNow()),
        ];

        SocialRepostRewardOutcome outcome = await service.ProcessRepostsAsync(workspaceId, IntegrationProviderIds.Bluesky, reposts, ct);
        _ = outcome.AwardedCount.Should().Be(5);
        _ = outcome.SkippedDuplicateAuthorCount.Should().Be(1);
        _ = chat.Messages.Should().HaveCount(5);

        // Within 4h cooldown: skipped.
        clock.Advance(TimeSpan.FromHours(2));
        SocialRepostRewardOutcome cooldownOutcome = await service.ProcessRepostsAsync(workspaceId, IntegrationProviderIds.Bluesky, [reposts[0]], ct);
        _ = cooldownOutcome.AwardedCount.Should().Be(0);
        _ = cooldownOutcome.SkippedCooldownCount.Should().Be(1);

        // After 4h cooldown elapsed: awarded again.
        clock.Advance(TimeSpan.FromHours(2));
        SocialRepostRewardOutcome afterCooldown = await service.ProcessRepostsAsync(workspaceId, IntegrationProviderIds.Bluesky, [reposts[0]], ct);
        _ = afterCooldown.AwardedCount.Should().Be(1);
        ViewerLoyaltyProfile? profile = await loyalty.GetProfileAsync(workspaceId, "twitch", "u1", ct);
        _ = profile!.Points.Should().Be(200);
    }

    #endregion SocialRepostRewardService

    #region SocialActionBlockHandlers

    /// <summary>
    /// Verifies live execution and <c>DryRun</c> preview behavior across <c>mastodon.post_status</c>,
    /// <c>bluesky.post</c>, and <c>threads.post</c> Action Block handlers.
    /// </summary>
    /// <returns>A task representing the asynchronous test execution.</returns>
    [Fact]
    [Trait("Member", "ExecuteAsync")]
    public async Task SocialActionHandlers_SupportDryRunWithoutApiCallsAndPublishInLiveMode()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        Guid workspaceId = Guid.NewGuid();
        InMemoryWorkspaceKeyValueStore kv = new();
        SocialWorkspaceConfigStore configStore = new(kv);
        WorkspaceIntegrationLedgerService ledger = new(kv);
        FakeSocialPlatform mastodon = new(IntegrationProviderIds.Mastodon, "Mastodon", supportsRepostRewards: true);
        FakeSocialPlatform bluesky = new(IntegrationProviderIds.Bluesky, "Bluesky", supportsRepostRewards: true);
        FakeSocialPlatform threads = new(IntegrationProviderIds.Threads, "Threads", supportsRepostRewards: false);
        StubSocialPlatformResolver resolver = new(mastodon, bluesky, threads);
        using SocialRepostRewardService rewardService = new(kv, configStore, resolver);
        using SocialPollerService poller = new(kv, configStore, resolver, ledger, rewardService);

        MastodonPostStatusActionHandler mastodonHandler = new(configStore, resolver, poller);
        BlueskyPostActionHandler blueskyHandler = new(configStore, resolver, poller);
        ThreadsPostActionHandler threadsHandler = new(configStore, resolver, poller);

        StubActionExecutionContext dryRunContext = new(workspaceId, dryRun: true);
        string? dryOutput = await mastodonHandler.ExecuteAsync(
            dryRunContext,
            new Dictionary<string, string> { ["text"] = "Preview status", ["visibility"] = "unlisted" },
            ct);
        _ = mastodon.PublishedPosts.Should().BeEmpty();
        using JsonDocument doc = JsonDocument.Parse(dryOutput!);
        _ = doc.RootElement.GetProperty("dryRun").GetBoolean().Should().BeTrue();
        _ = doc.RootElement.GetProperty("actionId").GetString().Should().Be("mastodon.post_status");

        StubActionExecutionContext liveContext = new(workspaceId, dryRun: false);
        string? bskyUrl = await blueskyHandler.ExecuteAsync(
            liveContext,
            new Dictionary<string, string>
            {
                ["text"] = "Check out stream!",
                ["link_uri"] = "https://example.com/stream",
                ["link_title"] = "Live",
            },
            ct);
        _ = bskyUrl.Should().NotBeNullOrWhiteSpace();
        _ = bluesky.PublishedPosts.Should().ContainSingle().Which.LinkCard!.Url.Should().Be(new Uri("https://example.com/stream"));

        string? threadsUrl = await threadsHandler.ExecuteAsync(
            liveContext,
            new Dictionary<string, string> { ["text"] = "Live on Threads!", ["link_attachment"] = "https://example.com/threads" },
            ct);
        _ = threadsUrl.Should().NotBeNullOrWhiteSpace();
        _ = threads.PublishedPosts.Should().ContainSingle().Which.LinkCard!.Url.Should().Be(new Uri("https://example.com/threads"));
    }

    #endregion SocialActionBlockHandlers

    #region SocialBuiltInCommandHandlersAndFeeds

    /// <summary>
    /// Verifies <c>!social</c>, <c>!mastodon</c>, <c>!bluesky</c>, and <c>!threads</c> commands
    /// as well as <see cref="SocialContentFeedProviderBase"/> outputs.
    /// </summary>
    /// <returns>A task representing the asynchronous test execution.</returns>
    [Fact]
    [Trait("Member", "SocialBuiltInCommands")]
    public async Task BuiltInCommandsAndFeedProviders_ReturnLedgerDataManageHandlesAndReportThreadsRepostsUnsupported()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        Guid workspaceId = Guid.NewGuid();
        InMemoryWorkspaceKeyValueStore kv = new();
        SocialWorkspaceConfigStore configStore = new(kv);
        WorkspaceIntegrationLedgerService ledger = new(kv);
        FakeSocialPlatform mastodon = new(IntegrationProviderIds.Mastodon, "Mastodon", supportsRepostRewards: true);
        mastodon.HandleDirectory["@alice@example.social"] = "acct-42";
        FakeSocialPlatform threads = new(IntegrationProviderIds.Threads, "Threads", supportsRepostRewards: false);
        StubSocialPlatformResolver resolver = new(mastodon, threads);
        using SocialRepostRewardService rewardService = new(kv, configStore, resolver);
        using SocialPollerService poller = new(kv, configStore, resolver, ledger, rewardService);

        await ledger.SetLatestSocialByActivityAsync(
            workspaceId,
            "post",
            new SocialLedgerEntry { Id = "p1", Text = "Latest post", PlatformId = IntegrationProviderIds.Mastodon, Url = new Uri("https://example.social/@alice/1") },
            ct);
        await ledger.SetLatestSocialByPlatformAsync(
            workspaceId,
            IntegrationProviderIds.Mastodon,
            new SocialLedgerEntry { Id = "p1", Text = "Latest mastodon post", PlatformId = IntegrationProviderIds.Mastodon },
            ct);

        SocialBuiltInCommandHandler socialCmd = new(ledger, rewardService);
        MastodonBuiltInCommandHandler mastodonCmd = new(ledger, rewardService);
        ThreadsBuiltInCommandHandler threadsCmd = new(ledger, rewardService);

        BuiltInCommandContext socialCtx = CreateCommandContext(workspaceId, "social", ["lastpost"]);
        await socialCmd.ExecuteAsync(socialCtx, ct);
        _ = socialCtx.SentResponses.Should().ContainSingle().Which.Should().Contain("Latest post");

        BuiltInCommandContext regCtx = CreateCommandContext(workspaceId, "mastodon", ["register", "@alice@example.social"]);
        await mastodonCmd.ExecuteAsync(regCtx, ct);
        _ = regCtx.SentResponses.Should().ContainSingle().Which.Should().Contain("Linked your Mastodon account");

        BuiltInCommandContext unregCtx = CreateCommandContext(workspaceId, "mastodon", ["unregister"]);
        await mastodonCmd.ExecuteAsync(unregCtx, ct);
        _ = unregCtx.SentResponses.Should().ContainSingle().Which.Should().Contain("Unlinked your Mastodon account");

        BuiltInCommandContext threadsRepostCtx = CreateCommandContext(workspaceId, "threads", ["lastrepost"]);
        await threadsCmd.ExecuteAsync(threadsRepostCtx, ct);
        _ = threadsRepostCtx.SentResponses.Should().ContainSingle().Which.Should().Contain("does not support repost");

        MastodonContentFeedProvider feedProvider = new(poller);
        _ = feedProvider.PlatformId.Should().Be(IntegrationProviderIds.Mastodon);
        IReadOnlyList<PlatformContentFeedItem> emptyItems = await feedProvider.GetLatestItemsAsync(workspaceId, 5, ct);
        _ = emptyItems.Should().BeEmpty();
    }

    #endregion SocialBuiltInCommandHandlersAndFeeds

    #region DependencyInjection

    /// <summary>
    /// Verifies that all social framework services, hosted service, content feed providers, action handlers,
    /// and built-in commands resolve cleanly under strict DI validation (<c>ValidateScopes</c> + <c>ValidateOnBuild</c>).
    /// </summary>
    /// <returns>A task representing the asynchronous test execution.</returns>
    [Fact]
    [Trait("Member", "ConfigureServices")]
    public async Task IntegrationsPluginStartup_RegistersAllSocialServicesUnderStrictDiValidation()
    {
        ServiceCollection services = [];
        _ = services.AddLogging();
        _ = services.AddHybridCache();
        _ = services.AddSingleton<IEventBus, InMemoryEventBus>();
        _ = services.AddSingleton<IPermissionRegistry, PermissionRegistry>();
        _ = services.AddSingleton<IWorkspaceKeyValueStore>(static _ => new InMemoryWorkspaceKeyValueStore());

        BootstrapOptions bootstrapOptions = new()
        {
            Paths = new PathBootstrapOptions
            {
                DataDir = Path.Combine(Path.GetTempPath(), $"sa-social-di-{Guid.NewGuid():N}"),
            },
        };

        _ = PluginStartupHost.DiscoverAndConfigure(services, [typeof(IntegrationsPluginStartup).Assembly], bootstrapOptions);

        await using ServiceProvider provider = services.BuildServiceProvider(new ServiceProviderOptions
        {
            ValidateScopes = true,
            ValidateOnBuild = true,
        });

        _ = provider.GetRequiredService<ISocialWorkspaceConfigStore>().Should().BeOfType<SocialWorkspaceConfigStore>();
        _ = provider.GetRequiredService<ISocialWorkspacePlatformResolver>().Should().BeOfType<DefaultSocialWorkspacePlatformResolver>();
        _ = provider.GetRequiredService<ISocialRepostRewardService>().Should().BeOfType<SocialRepostRewardService>();
        _ = provider.GetRequiredService<ISocialPollerService>().Should().BeOfType<SocialPollerService>();
        _ = provider.GetRequiredService<ISocialAutoPostService>().Should().BeOfType<SocialAutoPostService>();

        _ = provider.GetServices<IHostedService>().OfType<SocialPollerHostedService>().Should().ContainSingle();
        _ = provider.GetServices<IPlatformContentFeedProvider>().Select(static p => p.PlatformId)
            .Should().BeEquivalentTo([IntegrationProviderIds.Mastodon, IntegrationProviderIds.Bluesky, IntegrationProviderIds.Threads]);
        _ = provider.GetServices<IPlatformActionHandler>().Select(static h => h.ActionId)
            .Should().Contain(["mastodon.post_status", "bluesky.post", "threads.post"]);
        _ = provider.GetServices<IBuiltInCommandHandler>().Select(static c => c.DefaultSubCommandTrigger)
            .Should().Contain(["social", "mastodon", "bluesky", "threads"]);
    }

    #endregion DependencyInjection

    #region Helpers

    /// <summary>
    /// Creates a synthetic <see cref="SocialItem"/> for unit tests.
    /// </summary>
    /// <param name="id">The item identifier.</param>
    /// <param name="providerId">The platform identifier.</param>
    /// <param name="itemType">The item classification.</param>
    /// <param name="authorId">The author account identifier.</param>
    /// <param name="authorHandle">The author handle.</param>
    /// <param name="text">The item text.</param>
    /// <param name="publishedAt">The publication timestamp.</param>
    /// <returns>The constructed <see cref="SocialItem"/>.</returns>
    private static SocialItem CreateItem(
        string id,
        string providerId,
        SocialItemType itemType,
        string authorId,
        string authorHandle,
        string text,
        DateTimeOffset publishedAt) =>
        new()
        {
            Id = id,
            ProviderId = providerId,
            ItemType = itemType,
            AuthorId = authorId,
            AuthorHandle = authorHandle,
            AuthorDisplayName = authorHandle,
            Text = text,
            Url = new Uri($"https://example.social/{providerId}/{Uri.EscapeDataString(id)}"),
            PublishedAt = publishedAt,
        };

    /// <summary>
    /// Creates a minimal <see cref="BuiltInCommandContext"/> for testing social commands.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="trigger">The matched command trigger.</param>
    /// <param name="args">The command arguments.</param>
    /// <returns>The constructed <see cref="BuiltInCommandContext"/>.</returns>
    private static BuiltInCommandContext CreateCommandContext(Guid workspaceId, string trigger, string[] args)
    {
        string rawArgs = string.Join(' ', args);
        ChatCommand command = new(
            workspaceId,
            "twitch",
            "msg-1",
            new ChatUser("twitch", "viewer-1", "viewer1", "Viewer One", PlatformUserDesignations.None),
            new ChatChannel(workspaceId, "twitch", "chan-1", "channel"),
            $"!{trigger} {rawArgs}",
            DateTimeOffset.UnixEpoch,
            "!",
            trigger,
            args,
            rawArgs);
        return new BuiltInCommandContext(
            command,
            $"integrations.{trigger}",
            trigger,
            isSubCommandInvocation: false,
            args,
            rawArgs);
    }

    #endregion Helpers

    #region Test Doubles

    /// <summary>
    /// Configurable <see cref="ISocialPlatform"/> test double.
    /// </summary>
    /// <param name="id">Canonical platform ID.</param>
    /// <param name="displayName">Display name.</param>
    /// <param name="supportsRepostRewards">Whether repost rewards are supported.</param>
    private sealed class FakeSocialPlatform(string id, string displayName, bool supportsRepostRewards) : ISocialPlatform
    {
        /// <summary>
        /// Monotonic post ID counter.
        /// </summary>
        private int _postSequence;

        /// <summary>
        /// Configured responses keyed by poll type.
        /// </summary>
        public Dictionary<SocialPollType, IReadOnlyList<SocialItem>> FetchResponses { get; } = [];

        /// <summary>
        /// Recorded poll types requested through <see cref="FetchAsync"/>.
        /// </summary>
        public List<SocialPollType> FetchedPollTypes { get; } = [];

        /// <summary>
        /// Recorded posts created via <see cref="CreatePostAsync"/>.
        /// </summary>
        public List<(string Text, SocialLinkCard? LinkCard, string PostId)> PublishedPosts { get; } = [];

        /// <summary>
        /// Handle-to-account-ID mapping used by <see cref="ResolveAccountIdAsync"/>.
        /// </summary>
        public Dictionary<string, string> HandleDirectory { get; } = new(StringComparer.OrdinalIgnoreCase);

        /// <inheritdoc/>
        public string Id => id;

        /// <inheritdoc/>
        public string DisplayName => displayName;

        /// <inheritdoc/>
        public bool IsConfigured => true;

        /// <inheritdoc/>
        public string? AccountName => $"{id}_account";

        /// <inheritdoc/>
        public Uri? ProfileUrl => new($"https://example.social/{id}");

        /// <summary>
        /// Poll types exposed when repost rewards are supported.
        /// </summary>
        private static readonly HashSet<SocialPollType> _allPollTypes =
            [SocialPollType.Posts, SocialPollType.Mentions, SocialPollType.Reposts];

        /// <summary>
        /// Poll types exposed when repost rewards are unsupported.
        /// </summary>
        private static readonly HashSet<SocialPollType> _noRepostPollTypes =
            [SocialPollType.Posts, SocialPollType.Mentions];

        /// <inheritdoc/>
        public IReadOnlySet<SocialPollType> SupportedPollTypes { get; } = supportsRepostRewards
            ? _allPollTypes
            : _noRepostPollTypes;

        /// <inheritdoc/>
        public bool SupportsRepostRewards => supportsRepostRewards;

        /// <inheritdoc/>
        public Task<SocialFetchResult> FetchAsync(SocialPollType pollType, string? cursor = null, CancellationToken cancellationToken = default)
        {
            this.FetchedPollTypes.Add(pollType);
            IReadOnlyList<SocialItem> items = this.FetchResponses.TryGetValue(pollType, out IReadOnlyList<SocialItem>? configured)
                ? configured
                : [];
            return Task.FromResult(new SocialFetchResult { Succeeded = true, Items = items, NextCursor = cursor });
        }

        /// <inheritdoc/>
        public Task<SocialPostResult> CreatePostAsync(string text, SocialLinkCard? linkCard = null, CancellationToken cancellationToken = default)
        {
            int next = Interlocked.Increment(ref this._postSequence);
            string postId = $"{id}-post-{next}";
            this.PublishedPosts.Add((text, linkCard, postId));
            return Task.FromResult(new SocialPostResult
            {
                Succeeded = true,
                PostId = postId,
                PostUrl = new Uri($"https://example.social/{id}/posts/{postId}"),
            });
        }

        /// <inheritdoc/>
        public Task<string?> ResolveAccountIdAsync(string handle, CancellationToken cancellationToken = default) =>
            Task.FromResult(this.HandleDirectory.TryGetValue(handle, out string? accountId) ? accountId : null);
    }

    /// <summary>
    /// Stub <see cref="ISocialWorkspacePlatformResolver"/> returning pre-registered platform doubles.
    /// </summary>
    /// <param name="platforms">The test platforms to expose.</param>
    private sealed class StubSocialPlatformResolver(params ISocialPlatform[] platforms) : ISocialWorkspacePlatformResolver
    {
        /// <summary>
        /// Registered platforms keyed by lowercase platform ID.
        /// </summary>
        private readonly Dictionary<string, ISocialPlatform> _platforms = platforms.ToDictionary(static p => p.Id, StringComparer.OrdinalIgnoreCase);

        /// <inheritdoc/>
        public ValueTask<ISocialPlatform?> ResolvePlatformAsync(Guid workspaceId, string platformId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._platforms.TryGetValue(platformId, out ISocialPlatform? platform) ? platform : null);

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<ISocialPlatform>> ResolveConfiguredPlatformsAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<ISocialPlatform>>([.. this._platforms.Values]);
    }

    /// <summary>
    /// Recording <see cref="IOutboundChatDispatcher"/> test double.
    /// </summary>
    private sealed class RecordingChatDispatcher : IOutboundChatDispatcher
    {
        /// <summary>
        /// Captured outbound messages.
        /// </summary>
        private readonly ConcurrentQueue<OutboundChatMessage> _messages = new();

        /// <summary>
        /// Gets all recorded outbound chat messages.
        /// </summary>
        public IReadOnlyList<OutboundChatMessage> Messages => [.. this._messages];

        /// <inheritdoc/>
        public ValueTask EnqueueAsync(OutboundChatMessage message, CancellationToken cancellationToken = default)
        {
            this._messages.Enqueue(message);
            return ValueTask.CompletedTask;
        }
    }

    /// <summary>
    /// Stub <see cref="IPlatformModerationEvaluator"/> flagging messages matching a predicate.
    /// </summary>
    /// <param name="shouldFlag">Predicate returning true when a message must be blocked.</param>
    private sealed class StubModerationEvaluator(Func<string, bool> shouldFlag) : IPlatformModerationEvaluator
    {
        /// <inheritdoc/>
        public ValueTask<(bool IsFlagged, string? Reason)> EvaluateMessageAsync(
            Guid workspaceId,
            string platformId,
            string channelId,
            string userId,
            string username,
            string message,
            PlatformUserDesignations designations = PlatformUserDesignations.None,
            CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(shouldFlag(message) ? (true, "blocked by rule") : (false, null));
    }

    /// <summary>
    /// In-memory <see cref="IViewerLoyaltyStore"/> tracking point balances for repost reward tests.
    /// </summary>
    private sealed class InMemoryViewerLoyaltyStore : IViewerLoyaltyStore
    {
        /// <summary>
        /// Stored viewer profiles keyed by workspace, platform, and user ID.
        /// </summary>
        private readonly ConcurrentDictionary<(Guid WorkspaceId, string PlatformId, string UserId), ViewerLoyaltyProfile> _profiles = new();

        /// <inheritdoc/>
        public ValueTask<ViewerLoyaltyProfile?> GetProfileAsync(Guid workspaceId, string platformId, string platformUserId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._profiles.TryGetValue((workspaceId, platformId, platformUserId), out ViewerLoyaltyProfile? profile) ? profile : null);

        /// <inheritdoc/>
        public ValueTask<ViewerLoyaltyProfile?> GetProfileByLoginAsync(Guid workspaceId, string platformId, string login, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<ViewerLoyaltyProfile?>(null);

        /// <inheritdoc/>
        public ValueTask<ViewerLoyaltyProfile> GetOrCreateProfileAsync(Guid workspaceId, string platformId, string platformUserId, string login, string displayName, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._profiles.GetOrAdd(
                (workspaceId, platformId, platformUserId),
                static key => new ViewerLoyaltyProfile(Guid.NewGuid(), key.WorkspaceId, key.PlatformId, key.UserId, key.UserId, key.UserId, 0, 0, 0, DateTimeOffset.UtcNow)));

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<ViewerLoyaltyProfile>> GetTopByPointsAsync(Guid workspaceId, int count = 10, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<ViewerLoyaltyProfile>>([]);

        /// <inheritdoc/>
        public ValueTask<ViewerLoyaltyProfile> AdjustPointsAsync(Guid workspaceId, string platformId, string platformUserId, long delta, CancellationToken cancellationToken = default)
        {
            ViewerLoyaltyProfile updated = this._profiles.AddOrUpdate(
                (workspaceId, platformId, platformUserId),
                key => new ViewerLoyaltyProfile(Guid.NewGuid(), key.WorkspaceId, key.PlatformId, key.UserId, key.UserId, key.UserId, delta, 0, 0, DateTimeOffset.UtcNow),
                (_, existing) => existing with { Points = existing.Points + delta, UpdatedAtUtc = DateTimeOffset.UtcNow });
            return ValueTask.FromResult(updated);
        }

        /// <inheritdoc/>
        public ValueTask<bool> TrySpendPointsAsync(Guid workspaceId, string platformId, string platformUserId, long cost, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(false);

        /// <inheritdoc/>
        public ValueTask AddWatchTimeAndXpAsync(Guid workspaceId, string platformId, string platformUserId, long watchTimeSecondsDelta, long chatXpDelta, CancellationToken cancellationToken = default) =>
            ValueTask.CompletedTask;
    }

    /// <summary>
    /// Stub <see cref="ISafeExternalHttpClient"/> returning a fixed binary response and capturing <c>maxResponseBytes</c>.
    /// </summary>
    /// <param name="response">The configured binary response.</param>
    private sealed class StubSafeExternalHttpClient(SafeExternalHttpBytesResponse response) : ISafeExternalHttpClient
    {
        /// <summary>
        /// Gets the last <c>maxResponseBytes</c> value supplied to <see cref="SendBytesAsync"/>.
        /// </summary>
        public long LastMaxResponseBytes { get; private set; }

        /// <inheritdoc/>
        public ValueTask<SafeExternalHttpResponse> SendAsync(SafeExternalHttpRequest request, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<SafeExternalHttpBytesResponse> SendBytesAsync(SafeExternalHttpRequest request, long maxResponseBytes, CancellationToken cancellationToken = default)
        {
            this.LastMaxResponseBytes = maxResponseBytes;
            return ValueTask.FromResult(response);
        }
    }

    /// <summary>
    /// Minimal <see cref="IActionExecutionContext"/> test double for social Action Block tests.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="dryRun">Whether dry-run mode is active.</param>
    private sealed class StubActionExecutionContext(Guid workspaceId, bool dryRun) : IActionExecutionContext
    {
        /// <summary>
        /// Mutable variable map.
        /// </summary>
        private readonly Dictionary<string, string> _variables = new(StringComparer.OrdinalIgnoreCase);

        /// <inheritdoc/>
        public Guid WorkspaceId => workspaceId;

        /// <inheritdoc/>
        public Guid ExecutionId { get; } = Guid.NewGuid();

        /// <inheritdoc/>
        public int CallDepth => 0;

        /// <inheritdoc/>
        public IReadOnlyList<Guid> ActiveTaskStack => [];

        /// <inheritdoc/>
        public string PlatformId => "twitch";

        /// <inheritdoc/>
        public string ChannelId => "chan-1";

        /// <inheritdoc/>
        public bool DryRun => dryRun;

        /// <inheritdoc/>
        public PlatformUserIdentity ActorIdentity { get; } = new("twitch", "broadcaster", "broadcaster", PlatformUserDesignations.Broadcaster);

        /// <inheritdoc/>
        public TimeProvider TimeProvider => TimeProvider.System;

        /// <inheritdoc/>
        public IServiceProvider? ServiceProvider => null;

        /// <inheritdoc/>
        public IReadOnlyDictionary<string, string> Variables => this._variables;

        /// <inheritdoc/>
        public ValueTask<string> ResolveTemplateAsync(string? templateText, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(templateText ?? string.Empty);

        /// <inheritdoc/>
        public void SetVariable(string name, string value) => this._variables[name] = value;

        /// <inheritdoc/>
        public bool TryGetVariable(string name, out string? value) => this._variables.TryGetValue(name, out value);

        /// <inheritdoc/>
        public ValueTask<bool> EvaluateConditionAsync(ActionBlockConditionGroup? condition, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(true);

        /// <inheritdoc/>
        public ValueTask DelayAsync(TimeSpan duration, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc/>
        public ValueTask SendOutboundMessageAsync(string messageTemplate, string? platformId, string? channelId, OutboundTargetScope targetScope, CommandDeliveryMode deliveryMode, string? replyToMessageId, CancellationToken cancellationToken = default) =>
            ValueTask.CompletedTask;

        /// <inheritdoc/>
        public ValueTask ExecuteIfAsync(ActionBlockConditionGroup condition, IReadOnlyList<ActionBlock> thenBlocks, IReadOnlyList<ActionBlock>? elseBlocks, CancellationToken cancellationToken = default) =>
            ValueTask.CompletedTask;

        /// <inheritdoc/>
        public ValueTask PerformSubTaskAsync(Guid targetTaskId, IReadOnlyDictionary<string, string> arguments, string? resultVariablePrefix, CancellationToken cancellationToken = default) =>
            ValueTask.CompletedTask;

        /// <inheritdoc/>
        public ValueTask SetProfileEnabledAsync(Guid targetProfileId, bool isEnabled, CancellationToken cancellationToken = default) =>
            ValueTask.CompletedTask;

        /// <inheritdoc/>
        public ValueTask InvokePlatformActionAsync(string actionId, IReadOnlyDictionary<string, string> parameters, string? outputVariableName, CancellationToken cancellationToken = default) =>
            ValueTask.CompletedTask;

        /// <inheritdoc/>
        public ValueTask InvokeScriptAsync(Guid scriptId, string? entryFunction, IReadOnlyDictionary<string, string>? arguments, string? outputVariableName, CancellationToken cancellationToken = default) =>
            ValueTask.CompletedTask;
    }

    #endregion Test Doubles
}
