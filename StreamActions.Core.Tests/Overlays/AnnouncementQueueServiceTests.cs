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
using StreamActions.Core.Events;
using StreamActions.Core.Overlays;
using System.Collections.Concurrent;
using Xunit;

namespace StreamActions.Core.Tests.Overlays;

/// <summary>
/// Unit tests for lifecycle, moderation holds, pre-air review, offline policies, and chat-sync modes in <see cref="InMemoryAnnouncementQueueService"/>.
/// </summary>
public sealed class AnnouncementQueueServiceTests
{
    #region EnqueueAsync

    [Theory]
    [Trait("Member", "EnqueueAsync")]
    [InlineData(AnnouncementHoldScope.FollowAlerts, "follow")]
    [InlineData(AnnouncementHoldScope.All, "FOLLOW")]
    public async Task EnqueueAsyncWhenFollowFailsModerationAndBurstShieldActiveDropsImmediately(
        AnnouncementHoldScope holdScope,
        string eventCategory)
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        FakeTimeProvider fakeTime = new(new DateTimeOffset(2026, 6, 1, 12, 0, 0, TimeSpan.Zero));
        RecordingOverlayDispatcher overlay = new();
        RecordingChatDispatcher chat = new();
        InMemoryAnnouncementQueueService service = new(overlay, chat, fakeTime);
        Guid workspaceId = Guid.NewGuid();

        await service.SetHoldReasonAsync(workspaceId, QueuePauseReason.BurstShield, holdScope, "mychannel", ct);

        AnnouncementEnqueueResult result = await service.EnqueueAsync(
            new AnnouncementEnqueueRequest(
                workspaceId,
                "twitch",
                "ch1",
                eventCategory,
                ChannelName: "mychannel",
                ActorUserId: "u1",
                ActorDisplayName: "bad_follower",
                OverlayMessage: "bad_follower followed!",
                ChatMessageText: "bad_follower followed!",
                IsModerationHeld: true,
                ModerationHoldReason: "Blocked term"),
            ct);

        _ = result.WasDropped.Should().BeTrue();
        _ = result.Status.Should().Be(AnnouncementItemStatus.Dropped);
        _ = result.DispatchedImmediately.Should().BeFalse();
        _ = overlay.TextAlerts.Should().BeEmpty();
        _ = chat.Messages.Should().BeEmpty();
    }

    [Fact]
    [Trait("Member", "EnqueueAsync")]
    public async Task EnqueueAsyncWhenNonFollowFailsModerationRoutesToBoundedFailClosedHeldForModeration()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        DateTimeOffset t0 = new(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);
        FakeTimeProvider fakeTime = new(t0);
        RecordingOverlayDispatcher overlay = new();
        RecordingChatDispatcher chat = new();
        InMemoryAnnouncementQueueService service = new(overlay, chat, fakeTime);
        Guid workspaceId = Guid.NewGuid();

        await service.ConfigureWorkspacePolicyAsync(
            new AnnouncementQueuePolicy(
                workspaceId,
                ModerationHoldTtlSeconds: 120,
                MaxModerationHeldItemsPerWorkspace: 2),
            ct);

        AnnouncementEnqueueResult first = await service.EnqueueAsync(
            new AnnouncementEnqueueRequest(
                workspaceId,
                "twitch",
                "ch1",
                "cheer",
                ViewerMessageText: "bad text",
                OverlayMessage: "User cheered: bad text",
                ChatMessageText: "User cheered: bad text",
                IsModerationHeld: true,
                KeepAcrossStreams: true),
            ct);

        AnnouncementEnqueueResult second = await service.EnqueueAsync(
            new AnnouncementEnqueueRequest(
                workspaceId,
                "twitch",
                "ch1",
                "resub",
                ViewerMessageText: "bad text 2",
                OverlayMessage: "User resubbed: bad text 2",
                IsModerationHeld: true),
            ct);

        AnnouncementEnqueueResult thirdOverCapacity = await service.EnqueueAsync(
            new AnnouncementEnqueueRequest(
                workspaceId,
                "twitch",
                "ch1",
                "tip",
                ViewerMessageText: "bad text 3",
                OverlayMessage: "User tipped: bad text 3",
                IsModerationHeld: true),
            ct);

        _ = first.Status.Should().Be(AnnouncementItemStatus.HeldForModeration);
        _ = first.Item!.KeepAcrossStreams.Should().BeFalse();
        _ = first.Item.ModerationExpiresAtUtc.Should().Be(t0.AddSeconds(120));
        _ = second.Status.Should().Be(AnnouncementItemStatus.HeldForModeration);
        _ = thirdOverCapacity.WasDropped.Should().BeTrue();
        _ = thirdOverCapacity.Status.Should().Be(AnnouncementItemStatus.Dropped);
        _ = overlay.TextAlerts.Should().BeEmpty();
        _ = chat.Messages.Should().BeEmpty();
    }

    [Fact]
    [Trait("Member", "EnqueueAsync")]
    public async Task EnqueueAsyncWhenChatSyncModesConfiguredDispatchesCoupledOverlayOnlyOrIndependentCorrectly()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        FakeTimeProvider fakeTime = new(new DateTimeOffset(2026, 6, 1, 12, 0, 0, TimeSpan.Zero));
        RecordingOverlayDispatcher overlay = new();
        RecordingChatDispatcher chat = new();
        InMemoryAnnouncementQueueService service = new(overlay, chat, fakeTime);
        Guid workspaceId = Guid.NewGuid();

        await service.SetHoldReasonAsync(workspaceId, QueuePauseReason.Manual, AnnouncementHoldScope.All, cancellationToken: ct);

        AnnouncementEnqueueResult coupledResult = await service.EnqueueAsync(
            new AnnouncementEnqueueRequest(
                workspaceId,
                "twitch",
                "default-ch",
                "subscribe",
                OverlayMessage: "Coupled overlay",
                ChatMessageText: "Coupled chat",
                ChatSyncMode: AnnouncementChatSyncMode.Coupled),
            ct);

        AnnouncementEnqueueResult overlayOnlyResult = await service.EnqueueAsync(
            new AnnouncementEnqueueRequest(
                workspaceId,
                "twitch",
                "default-ch",
                "cheer",
                OverlayMessage: "OverlayOnly overlay",
                ChatMessageText: "OverlayOnly suppressed chat",
                ChatSyncMode: AnnouncementChatSyncMode.OverlayOnly),
            ct);

        AnnouncementEnqueueResult independentResult = await service.EnqueueAsync(
            new AnnouncementEnqueueRequest(
                workspaceId,
                "twitch",
                "default-ch",
                "raid",
                OverlayMessage: "Independent overlay",
                ChatMessageText: "Independent chat",
                ChatSyncMode: AnnouncementChatSyncMode.Independent,
                IndependentChatChannelId: "alerts-channel"),
            ct);

        _ = coupledResult.Status.Should().Be(AnnouncementItemStatus.Queued);
        _ = overlayOnlyResult.Status.Should().Be(AnnouncementItemStatus.Queued);
        _ = independentResult.Status.Should().Be(AnnouncementItemStatus.Queued);
        _ = overlay.TextAlerts.Should().BeEmpty();
        _ = chat.Messages.Should().ContainSingle(static m =>
            m.ChannelId == "alerts-channel"
            && m.Message == "Independent chat"
            && m.Priority == OutboundChatPriority.EventAnnouncement);

        await service.ClearHoldReasonAsync(workspaceId, QueuePauseReason.Manual, AnnouncementHoldScope.All, cancellationToken: ct);

        _ = overlay.TextAlerts.Select(static a => a.Message).Should().Equal(
            "Coupled overlay",
            "OverlayOnly overlay",
            "Independent overlay");

        _ = chat.Messages.Should().HaveCount(2);
        _ = chat.Messages.Should().ContainSingle(static m =>
            m.ChannelId == "default-ch"
            && m.Message == "Coupled chat"
            && m.Priority == OutboundChatPriority.EventAnnouncement);
    }

    #endregion

    #region ProcessDueItemsAsync

    [Fact]
    [Trait("Member", "ProcessDueItemsAsync")]
    public async Task ProcessDueItemsAsyncWhenModerationHoldExpiresNeverAutoApprovesAndMarksExpired()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        DateTimeOffset t0 = new(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);
        FakeTimeProvider fakeTime = new(t0);
        RecordingOverlayDispatcher overlay = new();
        RecordingChatDispatcher chat = new();
        InMemoryAnnouncementQueueService service = new(overlay, chat, fakeTime);
        Guid workspaceId = Guid.NewGuid();

        await service.ConfigureWorkspacePolicyAsync(
            new AnnouncementQueuePolicy(workspaceId, ModerationHoldTtlSeconds: 60),
            ct);

        AnnouncementEnqueueResult enqueued = await service.EnqueueAsync(
            new AnnouncementEnqueueRequest(
                workspaceId,
                "twitch",
                "ch1",
                "resub",
                ViewerMessageText: "bad phrase",
                OverlayMessage: "User resubbed: bad phrase",
                ChatMessageText: "User resubbed: bad phrase",
                IsModerationHeld: true),
            ct);

        fakeTime.Advance(TimeSpan.FromSeconds(59));
        _ = (await service.ProcessDueItemsAsync(workspaceId, ct)).Should().Be(0);
        _ = (await service.GetItemsAsync(workspaceId, AnnouncementItemStatus.HeldForModeration, ct)).Should().ContainSingle();

        fakeTime.Advance(TimeSpan.FromSeconds(1));
        int processed = await service.ProcessDueItemsAsync(workspaceId, ct);

        _ = processed.Should().Be(1);
        IReadOnlyList<AnnouncementQueueItem> expired = await service.GetItemsAsync(workspaceId, AnnouncementItemStatus.Expired, ct);
        _ = expired.Should().ContainSingle(x => x.ItemId == enqueued.ItemId);
        _ = overlay.TextAlerts.Should().BeEmpty();
        _ = chat.Messages.Should().BeEmpty();
    }

    [Fact]
    [Trait("Member", "ProcessDueItemsAsync")]
    public async Task ProcessDueItemsAsyncWhenPreAirReviewDelayElapsesAutoApprovesToQueuedAndDispatchesIfUnpaused()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        DateTimeOffset t0 = new(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);
        FakeTimeProvider fakeTime = new(t0);
        RecordingOverlayDispatcher overlay = new();
        RecordingChatDispatcher chat = new();
        InMemoryAnnouncementQueueService service = new(overlay, chat, fakeTime);
        Guid workspaceId = Guid.NewGuid();

        await service.ConfigureWorkspacePolicyAsync(
            new AnnouncementQueuePolicy(
                workspaceId,
                PreAirReviewEnabled: true,
                PreAirReviewDelaySeconds: 15,
                PreAirReviewCategories: ["resub"]),
            ct);

        AnnouncementEnqueueResult unpausedResub = await service.EnqueueAsync(
            new AnnouncementEnqueueRequest(
                workspaceId,
                "twitch",
                "ch1",
                "resub",
                OverlayMessage: "Clean resub",
                ChatMessageText: "Clean resub"),
            ct);

        _ = unpausedResub.Status.Should().Be(AnnouncementItemStatus.PendingReview);
        _ = unpausedResub.Item!.ReviewExpiresAtUtc.Should().Be(t0.AddSeconds(15));

        fakeTime.Advance(TimeSpan.FromSeconds(14));
        _ = (await service.ProcessDueItemsAsync(workspaceId, ct)).Should().Be(0);
        _ = overlay.TextAlerts.Should().BeEmpty();

        fakeTime.Advance(TimeSpan.FromSeconds(1));
        int processed = await service.ProcessDueItemsAsync(workspaceId, ct);

        _ = processed.Should().Be(1);
        _ = overlay.TextAlerts.Should().ContainSingle(static a => a.Message == "Clean resub");
        _ = chat.Messages.Should().ContainSingle(static m => m.Message == "Clean resub");

        // Verify auto-approval still moves PendingReview -> Queued when paused without premature dispatch.
        await service.SetHoldReasonAsync(workspaceId, QueuePauseReason.Manual, AnnouncementHoldScope.All, cancellationToken: ct);
        AnnouncementEnqueueResult pausedResub = await service.EnqueueAsync(
            new AnnouncementEnqueueRequest(
                workspaceId,
                "twitch",
                "ch1",
                "resub",
                OverlayMessage: "Paused resub",
                ChatMessageText: "Paused resub"),
            ct);

        _ = pausedResub.Status.Should().Be(AnnouncementItemStatus.PendingReview);
        fakeTime.Advance(TimeSpan.FromSeconds(15));
        _ = (await service.ProcessDueItemsAsync(workspaceId, ct)).Should().Be(1);

        IReadOnlyList<AnnouncementQueueItem> queued = await service.GetItemsAsync(workspaceId, AnnouncementItemStatus.Queued, ct);
        _ = queued.Should().ContainSingle(x => x.ItemId == pausedResub.ItemId);
        _ = overlay.TextAlerts.Should().HaveCount(1);
    }

    #endregion

    #region NotifyStreamOfflineAsync

    [Fact]
    [Trait("Member", "NotifyStreamOfflineAsync")]
    public async Task NotifyStreamOfflineAsyncWhenAutoDiscardImmediatelyDiscardsNormalItemsWhileLettingModerationHoldSurviveGrace()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        DateTimeOffset t0 = new(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);
        FakeTimeProvider fakeTime = new(t0);
        InMemoryAnnouncementQueueService service = new(timeProvider: fakeTime);
        Guid workspaceId = Guid.NewGuid();

        await service.ConfigureWorkspacePolicyAsync(
            new AnnouncementQueuePolicy(
                workspaceId,
                StreamOfflinePolicy: StreamOfflinePolicy.AutoDiscardImmediately,
                PreAirReviewEnabled: true,
                PreAirReviewDelaySeconds: 30,
                PreAirReviewCategories: ["cheer"],
                ModerationHoldTtlSeconds: 600),
            ct);
        await service.SetHoldReasonAsync(workspaceId, QueuePauseReason.Manual, AnnouncementHoldScope.All, cancellationToken: ct);

        AnnouncementEnqueueResult normalQueued = await service.EnqueueAsync(
            new AnnouncementEnqueueRequest(workspaceId, "twitch", "ch1", "follow", OverlayMessage: "Follow"),
            ct);
        AnnouncementEnqueueResult normalPending = await service.EnqueueAsync(
            new AnnouncementEnqueueRequest(workspaceId, "twitch", "ch1", "cheer", OverlayMessage: "Cheer"),
            ct);
        AnnouncementEnqueueResult heldItem = await service.EnqueueAsync(
            new AnnouncementEnqueueRequest(workspaceId, "twitch", "ch1", "resub", OverlayMessage: "Held", IsModerationHeld: true),
            ct);

        await service.NotifyStreamOfflineAsync(workspaceId, postStreamGracePeriodMinutes: 5, ct);

        IReadOnlyList<AnnouncementQueueItem> dropped = await service.GetItemsAsync(workspaceId, AnnouncementItemStatus.Dropped, ct);
        _ = dropped.Select(static x => x.ItemId).Should().Contain([normalQueued.ItemId, normalPending.ItemId]);

        IReadOnlyList<AnnouncementQueueItem> stillHeld = await service.GetItemsAsync(workspaceId, AnnouncementItemStatus.HeldForModeration, ct);
        _ = stillHeld.Should().ContainSingle(x => x.ItemId == heldItem.ItemId);

        fakeTime.Advance(TimeSpan.FromMinutes(5));
        _ = (await service.ProcessDueItemsAsync(workspaceId, ct)).Should().Be(1);
        _ = (await service.GetItemsAsync(workspaceId, AnnouncementItemStatus.Expired, ct)).Should().ContainSingle(x => x.ItemId == heldItem.ItemId);
    }

    [Fact]
    [Trait("Member", "NotifyStreamOfflineAsync")]
    public async Task NotifyStreamOfflineAsyncWhenExpireAfterPostStreamGraceClearsGraceIfStreamOnlineArrivesInTime()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        DateTimeOffset t0 = new(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);
        FakeTimeProvider fakeTime = new(t0);
        InMemoryAnnouncementQueueService service = new(timeProvider: fakeTime);
        Guid workspaceId = Guid.NewGuid();

        await service.ConfigureWorkspacePolicyAsync(
            new AnnouncementQueuePolicy(workspaceId, StreamOfflinePolicy: StreamOfflinePolicy.ExpireAfterPostStreamGrace),
            ct);
        await service.SetHoldReasonAsync(workspaceId, QueuePauseReason.Manual, AnnouncementHoldScope.All, cancellationToken: ct);

        AnnouncementEnqueueResult surviving = await service.EnqueueAsync(
            new AnnouncementEnqueueRequest(workspaceId, "twitch", "ch1", "follow", OverlayMessage: "Follow"),
            ct);

        await service.NotifyStreamOfflineAsync(workspaceId, postStreamGracePeriodMinutes: 10, ct);
        fakeTime.Advance(TimeSpan.FromMinutes(5));
        await service.NotifyStreamOnlineAsync(workspaceId, ct);

        fakeTime.Advance(TimeSpan.FromMinutes(10));
        _ = (await service.ProcessDueItemsAsync(workspaceId, ct)).Should().Be(0);
        _ = (await service.GetItemsAsync(workspaceId, AnnouncementItemStatus.Queued, ct)).Should().ContainSingle(x => x.ItemId == surviving.ItemId);
    }

    [Fact]
    [Trait("Member", "NotifyStreamOfflineAsync")]
    public async Task NotifyStreamOfflineAsyncWhenKeepAcrossStreamsPreservesNormalItemsWhileExpiringModerationHoldAtGraceEnd()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        DateTimeOffset t0 = new(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);
        FakeTimeProvider fakeTime = new(t0);
        InMemoryAnnouncementQueueService service = new(timeProvider: fakeTime);
        Guid workspaceId = Guid.NewGuid();

        await service.ConfigureWorkspacePolicyAsync(
            new AnnouncementQueuePolicy(
                workspaceId,
                StreamOfflinePolicy: StreamOfflinePolicy.KeepAcrossStreams,
                ModerationHoldTtlSeconds: 3600),
            ct);
        await service.SetHoldReasonAsync(workspaceId, QueuePauseReason.Manual, AnnouncementHoldScope.All, cancellationToken: ct);

        AnnouncementEnqueueResult normalItem = await service.EnqueueAsync(
            new AnnouncementEnqueueRequest(workspaceId, "twitch", "ch1", "subscribe", OverlayMessage: "Sub"),
            ct);
        AnnouncementEnqueueResult heldItem = await service.EnqueueAsync(
            new AnnouncementEnqueueRequest(workspaceId, "twitch", "ch1", "resub", OverlayMessage: "Held", IsModerationHeld: true, KeepAcrossStreams: true),
            ct);

        await service.NotifyStreamOfflineAsync(workspaceId, postStreamGracePeriodMinutes: 15, ct);
        fakeTime.Advance(TimeSpan.FromMinutes(15));
        _ = (await service.ProcessDueItemsAsync(workspaceId, ct)).Should().Be(1);

        _ = (await service.GetItemsAsync(workspaceId, AnnouncementItemStatus.Queued, ct)).Should().ContainSingle(x => x.ItemId == normalItem.ItemId);
        _ = (await service.GetItemsAsync(workspaceId, AnnouncementItemStatus.Expired, ct)).Should().ContainSingle(x => x.ItemId == heldItem.ItemId);
    }

    #endregion

    #region ApproveItemAsync

    [Fact]
    [Trait("Member", "ApproveItemAsync")]
    public async Task ApproveItemAsyncWhenStripViewerMessageTrueStripsViewerTextAndDispatchesCleanAlert()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        FakeTimeProvider fakeTime = new(new DateTimeOffset(2026, 6, 1, 12, 0, 0, TimeSpan.Zero));
        RecordingOverlayDispatcher overlay = new();
        RecordingChatDispatcher chat = new();
        InMemoryAnnouncementQueueService service = new(overlay, chat, fakeTime);
        Guid workspaceId = Guid.NewGuid();

        AnnouncementEnqueueResult held = await service.EnqueueAsync(
            new AnnouncementEnqueueRequest(
                workspaceId,
                "twitch",
                "ch1",
                "cheer",
                ViewerMessageText: "bad phrase",
                OverlayMessage: "Viewer cheered: bad phrase",
                ChatMessageText: "Viewer cheered: bad phrase",
                IsModerationHeld: true),
            ct);

        bool approved = await service.ApproveItemAsync(workspaceId, held.ItemId, stripViewerMessage: true, ct);

        _ = approved.Should().BeTrue();
        _ = overlay.TextAlerts.Should().ContainSingle(static a => a.Message == "Viewer cheered");
        _ = chat.Messages.Should().ContainSingle(static m => m.Message == "Viewer cheered");
        IReadOnlyList<AnnouncementQueueItem> completed = await service.GetItemsAsync(workspaceId, AnnouncementItemStatus.Completed, ct);
        _ = completed.Should().ContainSingle(x => x.ItemId == held.ItemId && x.ViewerMessageText == null);
    }

    #endregion

    #region RejectItemAsync

    [Fact]
    [Trait("Member", "RejectItemAsync")]
    public async Task RejectItemAsyncWhenHeldForModerationMarksRejectedAndDoesNotDispatch()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        RecordingOverlayDispatcher overlay = new();
        RecordingChatDispatcher chat = new();
        InMemoryAnnouncementQueueService service = new(overlay, chat);
        Guid workspaceId = Guid.NewGuid();

        AnnouncementEnqueueResult held = await service.EnqueueAsync(
            new AnnouncementEnqueueRequest(
                workspaceId,
                "twitch",
                "ch1",
                "resub",
                OverlayMessage: "Bad alert",
                IsModerationHeld: true),
            ct);

        bool rejected = await service.RejectItemAsync(workspaceId, held.ItemId, ct);

        _ = rejected.Should().BeTrue();
        _ = (await service.GetItemsAsync(workspaceId, AnnouncementItemStatus.Rejected, ct)).Should().ContainSingle(x => x.ItemId == held.ItemId);
        _ = overlay.TextAlerts.Should().BeEmpty();
        _ = chat.Messages.Should().BeEmpty();
    }

    #endregion

    #region PanicAndQueueManagement

    [Fact]
    [Trait("Member", "SetTtsMutedAsync")]
    public async Task SetTtsMutedAsyncAndSkipCurrentAsyncUpdateStateAndPublishEvents()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        DateTimeOffset t0 = new(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);
        FakeTimeProvider fakeTime = new(t0);
        RecordingOverlayDispatcher overlay = new();
        RecordingChatDispatcher chat = new();
        using InMemoryEventBus eventBus = new(NullLogger<InMemoryEventBus>.Instance);
        InMemoryAnnouncementQueueService service = new(overlay, chat, fakeTime, eventBus: eventBus);
        Guid workspaceId = Guid.NewGuid();

        ConcurrentQueue<AnnouncementQueueUpdatedEvent> events = new();
        TaskCompletionSource threeEventsReceived = new(TaskCreationOptions.RunContinuationsAsynchronously);
        using IDisposable subscription = eventBus.Subscribe<AnnouncementQueueUpdatedEvent>((evt, cancellationToken) =>
        {
            if (evt.WorkspaceId == workspaceId)
            {
                events.Enqueue(evt);
                if (events.Count >= 3)
                {
                    _ = threeEventsReceived.TrySetResult();
                }
            }

            return ValueTask.CompletedTask;
        });

        _ = (await service.IsTtsMutedAsync(workspaceId, ct)).Should().BeFalse();

        await service.SetTtsMutedAsync(workspaceId, true, ct);
        _ = (await service.IsTtsMutedAsync(workspaceId, ct)).Should().BeTrue();

        _ = await service.EnqueueAsync(
            new AnnouncementEnqueueRequest(
                workspaceId,
                "twitch",
                "ch1",
                "cheer",
                OverlayMessage: "Active cheer",
                OverlayDurationSeconds: 10d),
            ct);

        _ = (await service.SkipCurrentAsync(workspaceId, ct)).Should().BeTrue();
        _ = (await service.SkipCurrentAsync(workspaceId, ct)).Should().BeFalse();

        await threeEventsReceived.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);
        _ = events.Should().HaveCount(3);
    }

    [Fact]
    [Trait("Member", "ReorderItemAsync")]
    public async Task ReorderItemAsyncPlayNextNowAsyncReplayItemAsyncAndClearQueuedAsyncManageQueueItems()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        DateTimeOffset t0 = new(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);
        FakeTimeProvider fakeTime = new(t0);
        RecordingOverlayDispatcher overlay = new();
        RecordingChatDispatcher chat = new();
        using InMemoryEventBus eventBus = new(NullLogger<InMemoryEventBus>.Instance);
        InMemoryAnnouncementQueueService service = new(overlay, chat, fakeTime, eventBus: eventBus);
        Guid workspaceId = Guid.NewGuid();

        await service.SetHoldReasonAsync(workspaceId, QueuePauseReason.Manual, AnnouncementHoldScope.All, cancellationToken: ct);

        AnnouncementEnqueueResult first = await service.EnqueueAsync(
            new AnnouncementEnqueueRequest(workspaceId, "twitch", "ch1", "follow", OverlayMessage: "First", ChatMessageText: "First"),
            ct);
        AnnouncementEnqueueResult second = await service.EnqueueAsync(
            new AnnouncementEnqueueRequest(workspaceId, "twitch", "ch1", "follow", OverlayMessage: "Second", ChatMessageText: "Second"),
            ct);
        AnnouncementEnqueueResult third = await service.EnqueueAsync(
            new AnnouncementEnqueueRequest(workspaceId, "twitch", "ch1", "follow", OverlayMessage: "Third", ChatMessageText: "Third"),
            ct);
        AnnouncementEnqueueResult held = await service.EnqueueAsync(
            new AnnouncementEnqueueRequest(workspaceId, "twitch", "ch1", "cheer", OverlayMessage: "Held", IsModerationHeld: true),
            ct);

        _ = (await service.ReorderItemAsync(workspaceId, third.ItemId, 0, ct)).Should().BeTrue();
        _ = (await service.ReorderItemAsync(workspaceId, held.ItemId, 0, ct)).Should().BeFalse();

        IReadOnlyList<AnnouncementQueueItem> reordered = await service.GetItemsAsync(workspaceId, AnnouncementItemStatus.Queued, ct);
        _ = reordered.Select(static x => x.ItemId).Should().Equal(third.ItemId, first.ItemId, second.ItemId);

        _ = (await service.PlayNextNowAsync(workspaceId, second.ItemId, ct)).Should().BeTrue();
        _ = (await service.PlayNextNowAsync(workspaceId, held.ItemId, ct)).Should().BeFalse();
        _ = overlay.TextAlerts.Select(static x => x.Message).Should().Equal("Second");

        _ = (await service.ReplayItemAsync(workspaceId, second.ItemId, ct)).Should().BeTrue();
        _ = (await service.ReplayItemAsync(workspaceId, first.ItemId, ct)).Should().BeFalse();
        _ = overlay.TextAlerts.Select(static x => x.Message).Should().Equal("Second", "Second");

        int cleared = await service.ClearQueuedAsync(workspaceId, ct);
        _ = cleared.Should().Be(2);
        _ = (await service.GetItemsAsync(workspaceId, AnnouncementItemStatus.Queued, ct)).Should().BeEmpty();
        _ = (await service.GetItemsAsync(workspaceId, AnnouncementItemStatus.HeldForModeration, ct)).Should().ContainSingle(x => x.ItemId == held.ItemId);
    }

    #endregion

    /// <summary>
    /// Captures dispatched overlay alerts in order.
    /// </summary>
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

        public ValueTask DispatchSoundAsync(
            Guid workspaceId,
            string hook,
            double volume = 1,
            CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
    }

    /// <summary>
    /// Captures outbound chat messages in order.
    /// </summary>
    private sealed class RecordingChatDispatcher : IOutboundChatDispatcher
    {
        public ConcurrentQueue<OutboundChatMessage> Messages { get; } = new();

        public ValueTask EnqueueAsync(OutboundChatMessage message, CancellationToken cancellationToken = default)
        {
            this.Messages.Enqueue(message);
            return ValueTask.CompletedTask;
        }
    }
}
