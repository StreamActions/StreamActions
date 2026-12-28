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
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using StreamActions.Core.Actions;
using StreamActions.Core.Entities.Configuration;
using StreamActions.Core.Entities.Features;
using StreamActions.Core.Events;
using StreamActions.Core.Moderation;
using StreamActions.Core.Overlays;
using StreamActions.Core.Timers;
using StreamActions.Core.Workspaces;
using System.Collections.Concurrent;
using Xunit;

namespace StreamActions.Core.Tests.Events;

/// <summary>
/// Unit tests for <see cref="PlatformEventCoordinator"/> covering Steps 1 through 5 of the inbound platform event pipeline.
/// </summary>
public sealed class PlatformEventCoordinatorTests
{
    #region ProcessEventAsync

    [Fact]
    [Trait("Member", "ProcessEventAsync")]
    public async Task ProcessEventAsyncWhenReplayDuplicateMessageIdDropsImmediatelyWithoutRunningHooks()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using CoordinatorTestHarness harness = new();

        NormalizedPlatformEvent evt = new(
            harness.WorkspaceId,
            "twitch",
            PlatformEventOrigin.Primary,
            "ch-1",
            "streamer",
            "dup-msg-1",
            "follow",
            ActorUserId: "u-1",
            ActorLogin: "follower1",
            ActorDisplayName: "Follower1");

        PlatformEventProcessingResult first = await harness.Coordinator.ProcessEventAsync(evt, ct);
        PlatformEventProcessingResult second = await harness.Coordinator.ProcessEventAsync(evt, ct);

        _ = first.Accepted.Should().BeTrue();
        _ = second.Accepted.Should().BeFalse();
        _ = second.IsDuplicateReplay.Should().BeTrue();
        _ = second.WasDropped.Should().BeTrue();
        _ = harness.BurstShield.GetStatus(harness.WorkspaceId).RecentFollowCount.Should().Be(1);
        _ = harness.Overlay.TextAlerts.Should().ContainSingle();
    }

    [Fact]
    [Trait("Member", "ProcessEventAsync")]
    public async Task ProcessEventAsyncWhenFollowFailsModerationDuringActiveBurstShieldDropsImmediately()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using CoordinatorTestHarness harness = new();

        _ = await harness.ModerationStore.UpsertFilterRuleAsync(new ModerationFilterRule
        {
            Id = Guid.NewGuid(),
            WorkspaceId = harness.WorkspaceId,
            Name = "Blocked Follow Name",
            Category = ModerationFilterCategory.BannedPhrases,
            RuleType = ModerationFilterRuleType.Phrase,
            Pattern = "badactor",
            IsEnabled = true,
        }, ct);

        await harness.QueueService.SetHoldReasonAsync(
            harness.WorkspaceId,
            QueuePauseReason.BurstShield,
            AnnouncementHoldScope.FollowAlerts,
            "streamer",
            ct);

        TaskCompletionSource followEventTcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
        PlatformFollowReceivedEvent? receivedFollow = null;
        using IDisposable sub = harness.EventBus.Subscribe<PlatformFollowReceivedEvent>((e, _ct) =>
        {
            receivedFollow = e;
            _ = followEventTcs.TrySetResult();
            return ValueTask.CompletedTask;
        });

        PlatformEventProcessingResult result = await harness.Coordinator.ProcessEventAsync(
            new NormalizedPlatformEvent(
                harness.WorkspaceId,
                "twitch",
                PlatformEventOrigin.Primary,
                "ch-1",
                "streamer",
                "follow-bad-1",
                "follow",
                ActorUserId: "u-bad",
                ActorLogin: "badactor_99",
                ActorDisplayName: "badactor_99"),
            ct);

        await followEventTcs.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);

        _ = receivedFollow.Should().NotBeNull();
        _ = result.Accepted.Should().BeFalse();
        _ = result.WasDropped.Should().BeTrue();
        _ = result.AnnouncementStatus.Should().Be(AnnouncementItemStatus.Dropped);
        _ = harness.Overlay.TextAlerts.Should().BeEmpty();
    }

    [Fact]
    [Trait("Member", "ProcessEventAsync")]
    public async Task ProcessEventAsyncWhenAlertFailsModerationEvenForBroadcasterRoutesToHeldForModerationWithoutBypass()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using CoordinatorTestHarness harness = new();

        _ = await harness.ModerationStore.UpsertFilterRuleAsync(new ModerationFilterRule
        {
            Id = Guid.NewGuid(),
            WorkspaceId = harness.WorkspaceId,
            Name = "No Bad Words",
            Category = ModerationFilterCategory.BannedPhrases,
            RuleType = ModerationFilterRuleType.Phrase,
            Pattern = "forbiddenword",
            IsEnabled = true,
        }, ct);

        PlatformEventProcessingResult result = await harness.Coordinator.ProcessEventAsync(
            new NormalizedPlatformEvent(
                harness.WorkspaceId,
                "twitch",
                PlatformEventOrigin.Primary,
                "ch-1",
                "streamer",
                "resub-bad-1",
                "resub",
                ActorUserId: "broadcaster-1",
                ActorLogin: "broadcaster",
                ActorDisplayName: "Broadcaster",
                ViewerMessageText: "Hello forbiddenword world",
                Metadata: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    ["actorDesignations"] = nameof(PlatformUserDesignations.Broadcaster),
                }),
            ct);

        _ = result.Accepted.Should().BeFalse();
        _ = result.WasHeldForModeration.Should().BeTrue();
        _ = result.AnnouncementStatus.Should().Be(AnnouncementItemStatus.HeldForModeration);
        _ = harness.Overlay.TextAlerts.Should().BeEmpty();
        _ = harness.Chat.Messages.Should().BeEmpty();
        _ = harness.TriggerDispatcher.DispatchedEvents.Should().BeEmpty();
    }

    [Fact]
    [Trait("Member", "ProcessEventAsync")]
    public async Task ProcessEventAsyncWhenActorHasExplicitDenyForActionRunCommandBlocksRoutineAndPresentation()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using CoordinatorTestHarness harness = new();
        _ = harness.PermissionService.DeniedUsers.Add("blocked-user");

        PlatformEventProcessingResult result = await harness.Coordinator.ProcessEventAsync(
            new NormalizedPlatformEvent(
                harness.WorkspaceId,
                "twitch",
                PlatformEventOrigin.Primary,
                "ch-1",
                "streamer",
                "cheer-denied-1",
                "cheer",
                ActorUserId: "blocked-user",
                ActorLogin: "blocked",
                ActorDisplayName: "BlockedUser",
                ViewerMessageText: "Clean cheer message"),
            ct);

        _ = result.Accepted.Should().BeFalse();
        _ = result.WasBlockedByPermission.Should().BeTrue();
        _ = harness.TriggerDispatcher.DispatchedEvents.Should().BeEmpty();
        _ = harness.Overlay.TextAlerts.Should().BeEmpty();
        _ = harness.Chat.Messages.Should().BeEmpty();
    }

    [Fact]
    [Trait("Member", "ProcessEventAsync")]
    public async Task ProcessEventAsyncWhenStreamOnlineAndOfflineUsesInstanceSettingsGraceAndPublishesLifecycleEvent()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using CoordinatorTestHarness harness = new();
        harness.InstanceSettings.Settings.PostStreamGracePeriodMinutes = 12;

        await harness.QueueService.SetHoldReasonAsync(harness.WorkspaceId, QueuePauseReason.Manual, AnnouncementHoldScope.All, cancellationToken: ct);
        _ = await harness.QueueService.EnqueueAsync(
            new AnnouncementEnqueueRequest(harness.WorkspaceId, "twitch", "ch-1", "subscribe", OverlayMessage: "Sub alert"),
            ct);

        List<StreamLifecycleChangedEvent> lifecycleEvents = [];
        TaskCompletionSource twoLifecycleTcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
        using IDisposable sub = harness.EventBus.Subscribe<StreamLifecycleChangedEvent>((e, _ct) =>
        {
            lifecycleEvents.Add(e);
            if (lifecycleEvents.Count >= 2)
            {
                _ = twoLifecycleTcs.TrySetResult();
            }

            return ValueTask.CompletedTask;
        });

        _ = await harness.Coordinator.ProcessEventAsync(
            new NormalizedPlatformEvent(
                harness.WorkspaceId,
                "twitch",
                PlatformEventOrigin.Primary,
                "ch-1",
                "streamer",
                "stream-on-1",
                "stream.online"),
            ct);

        _ = await harness.Coordinator.ProcessEventAsync(
            new NormalizedPlatformEvent(
                harness.WorkspaceId,
                "twitch",
                PlatformEventOrigin.Primary,
                "ch-1",
                "streamer",
                "stream-off-1",
                "stream.offline"),
            ct);

        await twoLifecycleTcs.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);

        _ = lifecycleEvents.Select(static e => e.IsOnline).Should().Equal(true, false);
        _ = harness.TriggerDispatcher.DispatchedEvents.Select(static e => e.TriggerId)
            .Should().Equal(BuiltInTriggerIds.StreamOnline, BuiltInTriggerIds.StreamOffline);

        // Advance 12 minutes -> queued announcement expires via PostStreamGracePeriodMinutes = 12.
        harness.TimeProvider.Advance(TimeSpan.FromMinutes(12));
        _ = (await harness.QueueService.ProcessDueItemsAsync(harness.WorkspaceId, ct)).Should().Be(1);
        _ = (await harness.QueueService.GetItemsAsync(harness.WorkspaceId, AnnouncementItemStatus.Expired, ct)).Should().ContainSingle();
    }

    [Fact]
    [Trait("Member", "ProcessEventAsync")]
    public async Task ProcessEventAsyncWhenCombinedGiftSubsArriveForwardsLedgerImmediatelyAndDebouncesPresentation()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using CoordinatorTestHarness harness = new();
        harness.EventSettingsStore.Settings.GiftSubAnnouncementMode = GiftSubAnnouncementMode.Combined;
        harness.EventSettingsStore.Settings.GiftSubDebounceSeconds = 2;

        PlatformEventProcessingResult r1 = await harness.Coordinator.ProcessEventAsync(
            new NormalizedPlatformEvent(
                harness.WorkspaceId,
                "twitch",
                PlatformEventOrigin.Primary,
                "ch-1",
                "streamer",
                "gift-1",
                "gift_sub",
                ActorUserId: "g1",
                ActorLogin: "alice",
                ActorDisplayName: "Alice",
                TargetUserId: "t1",
                TargetLogin: "bob",
                TargetDisplayName: "Bob"),
            ct);

        PlatformEventProcessingResult r2 = await harness.Coordinator.ProcessEventAsync(
            new NormalizedPlatformEvent(
                harness.WorkspaceId,
                "twitch",
                PlatformEventOrigin.Primary,
                "ch-1",
                "streamer",
                "gift-2",
                "gift_sub",
                ActorUserId: "g1",
                ActorLogin: "alice",
                ActorDisplayName: "Alice",
                TargetUserId: "t2",
                TargetLogin: "carol",
                TargetDisplayName: "Carol"),
            ct);

        _ = r1.Accepted.Should().BeTrue();
        _ = r1.WasDebounced.Should().BeTrue();
        _ = r2.Accepted.Should().BeTrue();
        _ = r2.WasDebounced.Should().BeTrue();
        _ = harness.TriggerDispatcher.DispatchedEvents.Should().HaveCount(2);
        _ = harness.Overlay.TextAlerts.Should().BeEmpty();

        harness.TimeProvider.Advance(TimeSpan.FromSeconds(2));
        _ = await harness.GiftSubAggregator.FlushDueWindowsAsync(cancellationToken: ct);

        _ = harness.Overlay.TextAlerts.Should().ContainSingle(static a =>
            a.Message == "Alice gifted 2 Tier 1 subs to Bob, Carol!");
        _ = harness.Chat.Messages.Should().ContainSingle(static m =>
            m.Message == "Alice gifted 2 Tier 1 subs to Bob, Carol!"
            && m.Priority == OutboundChatPriority.EventAnnouncement);
    }

    [Fact]
    [Trait("Member", "ProcessEventAsync")]
    public async Task ProcessEventAsyncWhenStreamLifecycleOrChannelUpdateArrivesUpdatesStreamSessionTracker()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using CoordinatorTestHarness harness = new();

        _ = await harness.Coordinator.ProcessEventAsync(
            new NormalizedPlatformEvent(
                harness.WorkspaceId,
                "twitch",
                PlatformEventOrigin.Primary,
                "ch-1",
                "streamer",
                "evt-online-1",
                "stream.online",
                Metadata: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    ["streamId"] = "s-100",
                    ["categoryName"] = "Celeste",
                    ["title"] = "Morning Run",
                }),
            ct);

        StreamSessionState? liveState = harness.SessionTracker.GetSessionState(harness.WorkspaceId, "twitch");
        _ = liveState.Should().NotBeNull();
        _ = liveState!.IsOnline.Should().BeTrue();
        _ = liveState.CurrentGame.Should().Be("Celeste");
        _ = liveState.CurrentTitle.Should().Be("Morning Run");

        _ = await harness.Coordinator.ProcessEventAsync(
            new NormalizedPlatformEvent(
                harness.WorkspaceId,
                "twitch",
                PlatformEventOrigin.Primary,
                "ch-1",
                "streamer",
                "evt-update-1",
                "channel.update",
                Metadata: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    ["categoryName"] = "Hollow Knight",
                    ["title"] = "Afternoon Run",
                }),
            ct);

        StreamSessionState? updatedState = harness.SessionTracker.GetSessionState(harness.WorkspaceId, "twitch");
        _ = updatedState!.IsOnline.Should().BeTrue();
        _ = updatedState.CurrentGame.Should().Be("Hollow Knight");
        _ = updatedState.CurrentTitle.Should().Be("Afternoon Run");

        _ = await harness.Coordinator.ProcessEventAsync(
            new NormalizedPlatformEvent(
                harness.WorkspaceId,
                "twitch",
                PlatformEventOrigin.Primary,
                "ch-1",
                "streamer",
                "evt-offline-1",
                "stream.offline"),
            ct);

        StreamSessionState? offlineState = harness.SessionTracker.GetSessionState(harness.WorkspaceId, "twitch");
        _ = offlineState!.IsOnline.Should().BeFalse();
    }

    [Fact]
    [Trait("Member", "ProcessEventAsync")]
    public async Task ProcessEventAsyncWhenCleanRaidMeetsSettingsTriggersAutoShoutoutOnlyWhenCleanAndAboveThreshold()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using CoordinatorTestHarness harness = new();
        harness.EventSettingsStore.Settings = new WorkspaceEventSettings
        {
            WorkspaceId = harness.WorkspaceId,
            AutoShoutoutOnRaidEnabled = true,
            AutoShoutoutMinRaidViewers = 5,
        };

        _ = await harness.ModerationStore.UpsertFilterRuleAsync(new ModerationFilterRule
        {
            Id = Guid.NewGuid(),
            WorkspaceId = harness.WorkspaceId,
            Name = "Blocked Raider",
            Category = ModerationFilterCategory.BannedPhrases,
            RuleType = ModerationFilterRuleType.Phrase,
            Pattern = "badraider",
            IsEnabled = true,
        }, ct);

        // Below viewer threshold -> no shoutout.
        _ = await harness.Coordinator.ProcessEventAsync(
            new NormalizedPlatformEvent(
                harness.WorkspaceId,
                "twitch",
                PlatformEventOrigin.Primary,
                "ch-1",
                "streamer",
                "raid-small",
                "raid",
                ActorUserId: "u-small",
                ActorLogin: "smallraider",
                ActorDisplayName: "SmallRaider",
                Metadata: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["viewerCount"] = "2" }),
            ct);

        // Held for moderation -> no shoutout.
        _ = await harness.Coordinator.ProcessEventAsync(
            new NormalizedPlatformEvent(
                harness.WorkspaceId,
                "twitch",
                PlatformEventOrigin.Primary,
                "ch-1",
                "streamer",
                "raid-bad",
                "raid",
                ActorUserId: "u-bad",
                ActorLogin: "badraider",
                ActorDisplayName: "BadRaider",
                Metadata: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["viewerCount"] = "25" }),
            ct);

        // Clean raid meeting minimum viewer count -> triggers auto-shoutout.
        _ = await harness.Coordinator.ProcessEventAsync(
            new NormalizedPlatformEvent(
                harness.WorkspaceId,
                "twitch",
                PlatformEventOrigin.Primary,
                "ch-1",
                "streamer",
                "raid-good",
                "raid",
                ActorUserId: "u-good",
                ActorLogin: "goodraider",
                ActorDisplayName: "GoodRaider",
                Metadata: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["viewerCount"] = "12" }),
            ct);

        _ = harness.ShoutoutService.Requests.Should().ContainSingle(static r => r.ToBroadcasterId == "u-good" && r.ViewerCount == 12);
    }

    [Fact]
    [Trait("Member", "CreateDefaultTriggers")]
    public void CreateDefaultTriggersContainsAllStreamCharityMerchWishlistAndSocialTriggers()
    {
        IReadOnlyList<ITriggerDescriptor> triggers = CoreActionBlockCatalogFactory.CreateDefaultTriggers();
        HashSet<string> ids = [.. triggers.Select(static t => t.TriggerId)];

        _ = ids.Should().Contain(
        [
            BuiltInTriggerIds.ChannelUpdate,
            BuiltInTriggerIds.CharityDonation,
            BuiltInTriggerIds.CharityMilestone,
            BuiltInTriggerIds.CharityPollUpdate,
            BuiltInTriggerIds.CharityRewardClaimed,
            BuiltInTriggerIds.MerchOrder,
            BuiltInTriggerIds.WishlistGift,
            BuiltInTriggerIds.WishlistContribution,
            BuiltInTriggerIds.SocialPost,
            BuiltInTriggerIds.SocialMention,
            BuiltInTriggerIds.SocialRepost,
        ]);
    }

    [Fact]
    [Trait("Member", "ProcessEventAsync")]
    public async Task ProcessEventAsyncWhenChannelUpdateArrivesUpdatesTrackerAndFiresTriggerWithoutEnqueueingAlert()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using CoordinatorTestHarness harness = new();

        PlatformEventProcessingResult result = await harness.Coordinator.ProcessEventAsync(
            new NormalizedPlatformEvent(
                harness.WorkspaceId,
                "twitch",
                PlatformEventOrigin.Primary,
                "ch-1",
                "streamer",
                "evt-update-trigger-1",
                "channel.update",
                Metadata: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    ["categoryId"] = "509658",
                    ["categoryName"] = "Just Chatting",
                    ["title"] = "Charity Prep",
                }),
            ct);

        _ = result.Accepted.Should().BeTrue();
        StreamSessionState? updatedState = harness.SessionTracker.GetSessionState(harness.WorkspaceId, "twitch");
        _ = updatedState.Should().NotBeNull();
        _ = updatedState!.CurrentGame.Should().Be("Just Chatting");
        _ = updatedState.CurrentTitle.Should().Be("Charity Prep");
        _ = harness.TriggerDispatcher.DispatchedEvents.Should().ContainSingle(static e =>
            e.TriggerId == BuiltInTriggerIds.ChannelUpdate
            && e.Payload["title"] == "Charity Prep"
            && e.Payload["categoryName"] == "Just Chatting");
        _ = harness.Overlay.TextAlerts.Should().BeEmpty();
        _ = harness.Chat.Messages.Should().BeEmpty();
    }

    [Theory]
    [Trait("Member", "ProcessEventAsync")]
    [InlineData("charity")]
    [InlineData("merch")]
    [InlineData("wishlist")]
    [InlineData("membership")]
    public async Task ProcessEventAsyncWhenExtendedAlertCategoriesFailModerationHoldEvenForBroadcaster(string eventType)
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using CoordinatorTestHarness harness = new();

        _ = await harness.ModerationStore.UpsertFilterRuleAsync(new ModerationFilterRule
        {
            Id = Guid.NewGuid(),
            WorkspaceId = harness.WorkspaceId,
            Name = "No Bad Words",
            Category = ModerationFilterCategory.BannedPhrases,
            RuleType = ModerationFilterRuleType.Phrase,
            Pattern = "forbiddenword",
            IsEnabled = true,
        }, ct);

        List<OverlayGoalBarUpdatedEvent> goalEvents = [];
        using IDisposable goalSub = harness.EventBus.Subscribe<OverlayGoalBarUpdatedEvent>((e, cancellationToken) =>
        {
            goalEvents.Add(e);
            return ValueTask.CompletedTask;
        });

        PlatformEventProcessingResult result = await harness.Coordinator.ProcessEventAsync(
            new NormalizedPlatformEvent(
                harness.WorkspaceId,
                "twitch",
                PlatformEventOrigin.Primary,
                "ch-1",
                "streamer",
                $"held-{eventType}-1",
                eventType,
                ActorUserId: "broadcaster-1",
                ActorLogin: "broadcaster",
                ActorDisplayName: "Broadcaster",
                ViewerMessageText: "Hello forbiddenword world",
                Metadata: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    ["actorDesignations"] = nameof(PlatformUserDesignations.Broadcaster),
                    ["amount"] = "25.00",
                    ["currency"] = "USD",
                }),
            ct);

        _ = result.Accepted.Should().BeFalse();
        _ = result.WasHeldForModeration.Should().BeTrue();
        _ = result.AnnouncementStatus.Should().Be(AnnouncementItemStatus.HeldForModeration);
        _ = harness.Overlay.TextAlerts.Should().BeEmpty();
        _ = harness.Chat.Messages.Should().BeEmpty();
        _ = harness.TriggerDispatcher.DispatchedEvents.Should().BeEmpty();
        _ = goalEvents.Should().BeEmpty();
    }

    [Fact]
    [Trait("Member", "ProcessEventAsync")]
    public async Task ProcessEventAsyncWhenIsTestTruePropagatesIsTestSkipsDedupAndTimersAndHonorsModerationHold()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using CoordinatorTestHarness harness = new();

        WorkspaceCountdownTimer timer = await harness.CountdownTimerService.CreateTimerAsync(
            new CreateCountdownTimerRequest(harness.WorkspaceId, "Charity Timer", "charity-timer", InitialDurationSeconds: 100),
            ct);
        _ = await harness.CountdownTimerService.UpsertPlatformTriggerAsync(
            harness.WorkspaceId,
            timer.Id,
            "twitch",
            isEnabled: true,
            new CountdownTimerPlatformTriggerConfig
            {
                TipRule = new CountdownTimerAmountRule
                {
                    Enabled = true,
                    UnitQuantity = 4m,
                    IncreaseSeconds = 10,
                    CalculationMode = CountdownTimerCalculationMode.DivisionRounding,
                    RoundingMode = CountdownTimerRoundingMode.HalfUp,
                    CurrencyMode = CountdownTimerCurrencyMode.ConvertToTargetCurrency,
                    TargetCurrency = "USD",
                },
            },
            ct);
        _ = await harness.CountdownTimerService.StartAsync(harness.WorkspaceId, timer.Id, ct);

        _ = await harness.ModerationStore.UpsertFilterRuleAsync(new ModerationFilterRule
        {
            Id = Guid.NewGuid(),
            WorkspaceId = harness.WorkspaceId,
            Name = "No Bad Words",
            Category = ModerationFilterCategory.BannedPhrases,
            RuleType = ModerationFilterRuleType.Phrase,
            Pattern = "forbiddenword",
            IsEnabled = true,
        }, ct);

        TaskCompletionSource<OverlayGoalBarUpdatedEvent> goalTcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
        using IDisposable goalSub = harness.EventBus.Subscribe<OverlayGoalBarUpdatedEvent>((e, cancellationToken) =>
        {
            _ = goalTcs.TrySetResult(e);
            return ValueTask.CompletedTask;
        });

        NormalizedPlatformEvent cleanTest = new(
            harness.WorkspaceId,
            "twitch",
            PlatformEventOrigin.Primary,
            "ch-1",
            "streamer",
            "test-msg-same-id",
            "core.stream.charity_donation",
            ActorUserId: "u-test",
            ActorLogin: "tester",
            ActorDisplayName: "Tester",
            ViewerMessageText: "Clean test donation",
            Metadata: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["isTest"] = "true",
                ["amount"] = "5.00",
                ["currency"] = "EUR",
                ["provider"] = "twitch",
            });

        PlatformEventProcessingResult firstClean = await harness.Coordinator.ProcessEventAsync(cleanTest, ct);
        PlatformEventProcessingResult secondClean = await harness.Coordinator.ProcessEventAsync(cleanTest, ct);
        OverlayGoalBarUpdatedEvent goalEvent = await goalTcs.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);

        _ = firstClean.Accepted.Should().BeTrue();
        _ = secondClean.Accepted.Should().BeTrue();
        _ = secondClean.IsDuplicateReplay.Should().BeFalse();
        _ = (await harness.CountdownTimerService.GetTimerByIdAsync(harness.WorkspaceId, timer.Id, ct))!.RemainingSeconds.Should().Be(100);
        _ = (await harness.QueueService.GetItemsAsync(harness.WorkspaceId, cancellationToken: ct)).Should().BeEmpty();
        _ = goalEvent.IsTest.Should().BeTrue();
        _ = goalEvent.GoalType.Should().Be("charity");
        _ = goalEvent.CurrentValue.Should().Be(5.00m);

        PlatformEventProcessingResult heldTest = await harness.Coordinator.ProcessEventAsync(
            cleanTest with { ViewerMessageText = "Contains forbiddenword" },
            ct);

        _ = heldTest.Accepted.Should().BeFalse();
        _ = heldTest.WasHeldForModeration.Should().BeTrue();
        _ = heldTest.AnnouncementStatus.Should().Be(AnnouncementItemStatus.HeldForModeration);
        _ = (await harness.QueueService.GetItemsAsync(harness.WorkspaceId, cancellationToken: ct)).Should().BeEmpty();
        _ = harness.Overlay.TextAlerts.Should().HaveCount(2);
    }

    [Theory]
    [Trait("Member", "ProcessEventAsync")]
    [InlineData("core.stream.charity_donation")]
    [InlineData("core.stream.wishlist_gift")]
    [InlineData("core.stream.wishlist_contribution")]
    public async Task ProcessEventAsyncWhenNonTestCharityOrWishlistEventArrivesAppliesFxAndDivisionRoundingToCountdownTimer(string eventType)
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using CoordinatorTestHarness harness = new();

        WorkspaceCountdownTimer timer = await harness.CountdownTimerService.CreateTimerAsync(
            new CreateCountdownTimerRequest(harness.WorkspaceId, "FX Timer", "fx-timer", InitialDurationSeconds: 100),
            ct);
        _ = await harness.CountdownTimerService.UpsertPlatformTriggerAsync(
            harness.WorkspaceId,
            timer.Id,
            "twitch",
            isEnabled: true,
            new CountdownTimerPlatformTriggerConfig
            {
                TipRule = new CountdownTimerAmountRule
                {
                    Enabled = true,
                    UnitQuantity = 4m,
                    IncreaseSeconds = 10,
                    CalculationMode = CountdownTimerCalculationMode.DivisionRounding,
                    RoundingMode = CountdownTimerRoundingMode.HalfUp,
                    CurrencyMode = CountdownTimerCurrencyMode.ConvertToTargetCurrency,
                    TargetCurrency = "USD",
                },
            },
            ct);
        _ = await harness.CountdownTimerService.StartAsync(harness.WorkspaceId, timer.Id, ct);

        // 5 EUR * 1.2 = 6 USD -> (6 / 4) * 10 = 15s added.
        PlatformEventProcessingResult result = await harness.Coordinator.ProcessEventAsync(
            new NormalizedPlatformEvent(
                harness.WorkspaceId,
                "twitch",
                PlatformEventOrigin.Primary,
                "ch-1",
                "streamer",
                $"fx-{eventType}",
                eventType,
                ActorUserId: "u-donor",
                ActorLogin: "donor",
                ActorDisplayName: "Donor",
                Metadata: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    ["amount"] = "5.00",
                    ["currency"] = "EUR",
                }),
            ct);

        _ = result.Accepted.Should().BeTrue();
        _ = (await harness.CountdownTimerService.GetTimerByIdAsync(harness.WorkspaceId, timer.Id, ct))!.RemainingSeconds.Should().Be(115);
    }

    [Theory]
    [Trait("Member", "ProcessEventAsync")]
    [InlineData("tip", "tips", "10.50", null, "10.50", null)]
    [InlineData("channel.charity_campaign.progress", "charity", null, "250.00", "250.00", "1000.00")]
    [InlineData("membership", "memberships", "9.99", null, "9.99", "50.00")]
    public async Task ProcessEventAsyncWhenCleanGoalEventArrivesPublishesOverlayGoalBarUpdatedEvent(
        string eventType,
        string expectedGoalType,
        string? amount,
        string? currentAmount,
        string expectedCurrent,
        string? targetAmount)
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using CoordinatorTestHarness harness = new();

        TaskCompletionSource<OverlayGoalBarUpdatedEvent> goalTcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
        using IDisposable sub = harness.EventBus.Subscribe<OverlayGoalBarUpdatedEvent>((e, cancellationToken) =>
        {
            _ = goalTcs.TrySetResult(e);
            return ValueTask.CompletedTask;
        });

        Dictionary<string, string> metadata = new(StringComparer.OrdinalIgnoreCase)
        {
            ["currency"] = "USD",
            ["provider"] = "twitch",
        };
        if (amount is not null)
        {
            metadata["amount"] = amount;
        }

        if (currentAmount is not null)
        {
            metadata["currentAmount"] = currentAmount;
        }

        if (targetAmount is not null)
        {
            metadata["targetAmount"] = targetAmount;
        }

        PlatformEventProcessingResult result = await harness.Coordinator.ProcessEventAsync(
            new NormalizedPlatformEvent(
                harness.WorkspaceId,
                "twitch",
                PlatformEventOrigin.Primary,
                "ch-1",
                "streamer",
                $"goal-{eventType}",
                eventType,
                ActorUserId: "u-goal",
                ActorLogin: "supporter",
                ActorDisplayName: "Supporter",
                Metadata: metadata),
            ct);

        OverlayGoalBarUpdatedEvent published = await goalTcs.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);

        _ = result.Accepted.Should().BeTrue();
        _ = published.WorkspaceId.Should().Be(harness.WorkspaceId);
        _ = published.GoalType.Should().Be(expectedGoalType);
        _ = published.CurrentValue.Should().Be(decimal.Parse(expectedCurrent, System.Globalization.CultureInfo.InvariantCulture));
        _ = published.TargetValue.Should().Be(targetAmount is null ? null : decimal.Parse(targetAmount, System.Globalization.CultureInfo.InvariantCulture));
        _ = published.Currency.Should().Be("USD");
        _ = published.SourceProvider.Should().Be("twitch");
        _ = published.IsTest.Should().BeFalse();
    }

    #endregion

    /// <summary>
    /// Self-contained test harness wiring real coordinator components with deterministic fakes.
    /// </summary>
    private sealed class CoordinatorTestHarness : IDisposable
    {
        public Guid WorkspaceId { get; } = Guid.NewGuid();
        public FakeTimeProvider TimeProvider { get; } = new(new DateTimeOffset(2026, 6, 1, 12, 0, 0, TimeSpan.Zero));
        public RecordingOverlayDispatcher Overlay { get; } = new();
        public RecordingChatDispatcher Chat { get; } = new();
        public InMemoryAnnouncementQueueService QueueService { get; }
        public InMemoryModerationStore ModerationStore { get; }
        public RaidBurstShieldService BurstShield { get; }
        public ModerationService ModerationService { get; }
        public InMemoryEventBus EventBus { get; } = new(NullLogger<InMemoryEventBus>.Instance);
        public EventReplayDeduplicationService ReplayDeduplication { get; }
        public GiftSubDebounceAggregator GiftSubAggregator { get; }
        public RecordingTriggerDispatcher TriggerDispatcher { get; } = new();
        public StubWorkspaceEventSettingsStore EventSettingsStore { get; }
        public StubInstanceSettingsService InstanceSettings { get; } = new();
        public StubPermissionService PermissionService { get; } = new();
        public StreamSessionTracker SessionTracker { get; }
        public RecordingRaidShoutoutService ShoutoutService { get; } = new();
        public CountdownTimerService CountdownTimerService { get; }
        public PlatformEventCoordinator Coordinator { get; }

        public CoordinatorTestHarness()
        {
            this.QueueService = new InMemoryAnnouncementQueueService(this.Overlay, this.Chat, this.TimeProvider);
            this.ModerationStore = new InMemoryModerationStore(this.TimeProvider);
            this.BurstShield = new RaidBurstShieldService(this.ModerationStore, this.QueueService, timeProvider: this.TimeProvider);
            PermitService permitService = new(this.ModerationStore, this.TimeProvider);
            ModerationPolicyEvaluator evaluator = new(this.TimeProvider);
            ModerationEnforcementExecutor executor = new(this.Chat);
            this.ModerationService = new ModerationService(
                this.ModerationStore,
                permitService,
                evaluator,
                executor,
                this.PermissionService,
                TldLinkFilter.Default,
                timeProvider: this.TimeProvider);
            this.ReplayDeduplication = new EventReplayDeduplicationService(timeProvider: this.TimeProvider);
            this.GiftSubAggregator = new GiftSubDebounceAggregator(this.TimeProvider);
            this.EventSettingsStore = new StubWorkspaceEventSettingsStore(this.WorkspaceId);
            this.SessionTracker = new StreamSessionTracker(this.TimeProvider);
            this.CountdownTimerService = new CountdownTimerService(
                currencyExchangeRateService: new FixedExchangeRateService(1.2m),
                timeProvider: this.TimeProvider);

            this.Coordinator = new PlatformEventCoordinator(
                this.ReplayDeduplication,
                this.QueueService,
                this.GiftSubAggregator,
                this.ModerationService,
                this.BurstShield,
                this.TriggerDispatcher,
                this.EventBus,
                this.EventSettingsStore,
                this.InstanceSettings,
                permissionService: this.PermissionService,
                timeProvider: this.TimeProvider,
                streamSessionTracker: this.SessionTracker,
                raidShoutoutService: this.ShoutoutService,
                countdownTimerService: this.CountdownTimerService);
        }

        public void Dispose()
        {
            this.CountdownTimerService.Dispose();
            this.SessionTracker.Dispose();
            this.GiftSubAggregator.Dispose();
            this.EventBus.Dispose();
        }
    }

    private sealed class FixedExchangeRateService(decimal rateToUsd) : ICurrencyExchangeRateService
    {
        public ValueTask<CurrencyConversionResult> ConvertAsync(
            decimal amount,
            string fromCurrency,
            string toCurrency,
            CancellationToken cancellationToken = default)
        {
            decimal rate = string.Equals(fromCurrency, toCurrency, StringComparison.OrdinalIgnoreCase) ? 1m : rateToUsd;
            return ValueTask.FromResult(new CurrencyConversionResult(
                amount,
                fromCurrency.ToUpperInvariant(),
                amount * rate,
                toCurrency.ToUpperInvariant(),
                rate,
                false));
        }

        public ValueTask<IReadOnlyDictionary<string, decimal>> GetRatesAsync(
            string baseCurrency,
            CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyDictionary<string, decimal>>(new Dictionary<string, decimal> { ["USD"] = rateToUsd });
    }

    private sealed class RecordingRaidShoutoutService : IRaidShoutoutService
    {
        public List<RaidAutoShoutoutRequest> Requests { get; } = [];

        public ValueTask<RaidShoutoutExecutionResult> ExecuteRaidAutoShoutoutAsync(
            RaidAutoShoutoutRequest request,
            CancellationToken cancellationToken = default)
        {
            this.Requests.Add(request);
            return ValueTask.FromResult(new RaidShoutoutExecutionResult(true, "Shoutout!", NativeShoutoutOutcome.Sent, false));
        }

        public ValueTask<RaidShoutoutExecutionResult> ExecuteManualShoutoutAsync(
            ManualShoutoutRequest request,
            CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(new RaidShoutoutExecutionResult(false, null, NativeShoutoutOutcome.Sent, false));

        public ValueTask<int> ProcessQueuedShoutoutsAsync(CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(0);

        public int GetQueuedCount(Guid workspaceId, string platformId, string fromBroadcasterId) => 0;
    }

    private sealed class RecordingOverlayDispatcher : IOverlayAlertDispatcher
    {
        public ConcurrentQueue<(Guid WorkspaceId, string Message)> TextAlerts { get; } = new();

        public ValueTask DispatchAlertAsync(
            Guid workspaceId,
            string file,
            double durationSeconds = 5,
            double volume = 1,
            string? css = null,
            string? message = null,
            CancellationToken cancellationToken = default)
        {
            this.TextAlerts.Enqueue((workspaceId, message ?? file));
            return ValueTask.CompletedTask;
        }

        public ValueTask DispatchAlertTextAsync(
            Guid workspaceId,
            string message,
            double durationSeconds = 5,
            string? css = null,
            CancellationToken cancellationToken = default)
        {
            this.TextAlerts.Enqueue((workspaceId, message));
            return ValueTask.CompletedTask;
        }

        public ValueTask DispatchSoundAsync(Guid workspaceId, string hook, double volume = 1, CancellationToken cancellationToken = default) =>
            ValueTask.CompletedTask;
    }

    private sealed class RecordingChatDispatcher : IOutboundChatDispatcher
    {
        public ConcurrentQueue<OutboundChatMessage> Messages { get; } = new();

        public ValueTask EnqueueAsync(OutboundChatMessage message, CancellationToken cancellationToken = default)
        {
            this.Messages.Enqueue(message);
            return ValueTask.CompletedTask;
        }
    }

    private sealed class RecordingTriggerDispatcher : IActionBlockTriggerDispatcher
    {
        public ConcurrentQueue<ActionBlockTriggerEvent> DispatchedEvents { get; } = new();

        public ValueTask<IReadOnlyList<ActionExecutionTrace>> DispatchEventTriggerAsync(
            ActionBlockTriggerEvent triggerEvent,
            CancellationToken cancellationToken = default)
        {
            this.DispatchedEvents.Enqueue(triggerEvent);
            return ValueTask.FromResult<IReadOnlyList<ActionExecutionTrace>>([]);
        }

        public void RecordStreamStatusChange(Guid workspaceId, bool isLive)
        {
        }

        public ValueTask<int> EvaluateDueSchedulesAsync(CancellationToken cancellationToken = default) => ValueTask.FromResult(0);
    }

    private sealed class StubWorkspaceEventSettingsStore(Guid workspaceId) : IWorkspaceEventSettingsStore
    {
        public WorkspaceEventSettings Settings { get; set; } = new() { WorkspaceId = workspaceId };

        public ValueTask<WorkspaceEventSettings> GetAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this.Settings);

        public ValueTask<WorkspaceEventSettings> UpsertAsync(WorkspaceEventSettings settings, CancellationToken cancellationToken = default)
        {
            this.Settings = settings;
            return ValueTask.FromResult(settings);
        }
    }

    private sealed class StubInstanceSettingsService : IInstanceSettingsService
    {
        public InstanceSettings Settings { get; set; } = new();

        public event EventHandler<InstanceSettingsChangedEventArgs>? SettingsChanged
        {
            add { }
            remove { }
        }

        public ValueTask<InstanceSettings> GetAsync(CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this.Settings);

        public ValueTask UpdateAsync(InstanceSettings settings, CancellationToken cancellationToken = default)
        {
            this.Settings = settings;
            return ValueTask.CompletedTask;
        }
    }

    private sealed class StubPermissionService : IPermissionService
    {
        public HashSet<string> DeniedUsers { get; } = new(StringComparer.OrdinalIgnoreCase);

        public ValueTask<PermissionEvaluationResult> EvaluateAsync(
            Guid workspaceId,
            PlatformUserIdentity actor,
            string permissionKey,
            CancellationToken cancellationToken = default) => string.Equals(permissionKey, BuiltInPermissionKeys.ActionRunCommand, StringComparison.Ordinal)
                && this.DeniedUsers.Contains(actor.PlatformUserId)
                ? ValueTask.FromResult(new PermissionEvaluationResult(
                    IsAllowed: false,
                    PermissionState.Deny,
                    "Explicitly denied."))
                : ValueTask.FromResult(new PermissionEvaluationResult(
                IsAllowed: true,
                PermissionState.Allow,
                "Allowed."));

        public ValueTask<bool> IsAllowedAsync(Guid workspaceId, PlatformUserIdentity actor, string permissionKey, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(!this.DeniedUsers.Contains(actor.PlatformUserId));

        public ValueTask InvalidateWorkspaceAsync(Guid workspaceId, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
        public ValueTask InvalidateGlobalAsync(CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
        public ValueTask<PermissionAuditBreakdown> ExplainWorkspacePermissionAsync(Guid workspaceId, string permissionKey, bool viewerIsRootOrGlobalAdmin = true, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
        public ValueTask<IReadOnlyList<PermissionAuditBreakdown>> ExplainWorkspacePermissionsAsync(Guid workspaceId, bool viewerIsRootOrGlobalAdmin = true, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
        public ValueTask<PermissionAuditBreakdown> ExplainUserPermissionAsync(Guid workspaceId, PlatformUserIdentity actor, string permissionKey, bool viewerIsRootOrGlobalAdmin = false, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
        public ValueTask<IReadOnlyList<PermissionAuditBreakdown>> ExplainUserPermissionsAsync(Guid workspaceId, PlatformUserIdentity actor, bool viewerIsRootOrGlobalAdmin = false, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
        public ValueTask<WorkspaceResourceQuotas> GetEffectiveResourceQuotasAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(WorkspaceResourceQuotas.DefaultBaseline);
    }
}
