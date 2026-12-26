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
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using StreamActions.Core;
using StreamActions.Core.Configuration;
using StreamActions.Core.Entities.Features;
using StreamActions.Core.Entities.Workspaces;
using StreamActions.Core.Events;
using StreamActions.Core.Moderation;
using StreamActions.Core.Plugins;
using StreamActions.Database.Services;
using System.Collections.Concurrent;
using Xunit;

namespace StreamActions.Database.Tests;

/// <summary>
/// Integration tests for <see cref="DatabaseAnnouncementQueueService"/> covering EF Core persistence, restart recovery,
/// mandatory alert screening, audit-logged moderation overrides, pre-air review, composable holds, overflow policies,
/// sequential playback drain, mid-playback hide policies, offline grace, chat-sync modes, and test/replay isolation.
/// </summary>
public sealed class DatabaseAnnouncementQueueServiceTests
{
    #region RegistrationAndRestartPersistence

    [Fact]
    [Trait("Member", "AddStreamActionsDatabase")]
    public void AddStreamActionsDatabase_ReplacesInMemoryQueueServiceWithDatabaseAnnouncementQueueService()
    {
        IConfigurationRoot config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Bootstrap:Database:Provider"] = "Sqlite",
                ["Bootstrap:Database:ConnectionString"] = "Data Source=:memory:",
            })
            .Build();

        ServiceCollection services = new();
        _ = services.AddLogging();
        _ = services.AddDataProtection();
        _ = services.AddStreamActionsCore(config);
        _ = services.AddStreamActionsDatabase(config);

        using ServiceProvider provider = services.BuildServiceProvider();
        IAnnouncementQueueService resolved = provider.GetRequiredService<IAnnouncementQueueService>();
        _ = resolved.Should().BeOfType<DatabaseAnnouncementQueueService>();
    }

    [Fact]
    [Trait("Member", "EnqueueAsync")]
    public async Task EnqueueAsync_AcrossServiceRestart_RestoresHoldsTimedPausePolicyAndQueueItems()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        DateTimeOffset t0 = new(2026, 8, 1, 12, 0, 0, TimeSpan.Zero);
        FakeTimeProvider fakeTime = new(t0);
        using TestSqliteContextFactory factory = new();
        (_, Guid workspaceId) = await factory.SeedWorkspaceAsync(ct);

        RecordingOverlayDispatcher overlay1 = new();
        RecordingChatDispatcher chat1 = new();
        Guid queuedId;
        Guid reviewId;
        Guid heldId;

        using (DatabaseAnnouncementQueueService firstInstance = new(factory, overlay1, chat1, timeProvider: fakeTime))
        {
            await firstInstance.ConfigureWorkspacePolicyAsync(
                new AnnouncementQueuePolicy(
                    workspaceId,
                    PreAirReviewEnabled: true,
                    PreAirReviewDelaySeconds: 30,
                    PreAirReviewCategories: ["resub"],
                    InterAlertDelayMs: 0),
                ct);

            await firstInstance.SetManualPauseUntilAsync(workspaceId, t0.AddMinutes(5), cancellationToken: ct);
            await firstInstance.SetHoldReasonAsync(workspaceId, QueuePauseReason.SceneRule, cancellationToken: ct);
            await firstInstance.SetTtsMutedAsync(workspaceId, true, ct);

            queuedId = (await firstInstance.EnqueueAsync(
                new AnnouncementEnqueueRequest(workspaceId, "twitch", "ch1", "follow", OverlayMessage: "Follow 1"),
                ct)).ItemId;
            reviewId = (await firstInstance.EnqueueAsync(
                new AnnouncementEnqueueRequest(workspaceId, "twitch", "ch1", "resub", OverlayMessage: "Resub 1"),
                ct)).ItemId;
            heldId = (await firstInstance.EnqueueAsync(
                new AnnouncementEnqueueRequest(workspaceId, "twitch", "ch1", "cheer", OverlayMessage: "Bad cheer", IsModerationHeld: true, ModerationHoldReason: "Blocked"),
                ct)).ItemId;
        }

        // Simulate daemon restart by creating a new service instance against the same SQLite database.
        RecordingOverlayDispatcher overlay2 = new();
        RecordingChatDispatcher chat2 = new();
        using DatabaseAnnouncementQueueService restartedInstance = new(factory, overlay2, chat2, timeProvider: fakeTime);

        _ = (await restartedInstance.GetActiveHoldReasonsAsync(workspaceId, cancellationToken: ct))
            .Should().Be(QueuePauseReason.Manual | QueuePauseReason.SceneRule);
        _ = (await restartedInstance.IsTtsMutedAsync(workspaceId, ct)).Should().BeTrue();
        _ = (await restartedInstance.GetItemsAsync(workspaceId, AnnouncementItemStatus.Queued, ct))
            .Should().ContainSingle(x => x.ItemId == queuedId);
        _ = (await restartedInstance.GetItemsAsync(workspaceId, AnnouncementItemStatus.PendingReview, ct))
            .Should().ContainSingle(x => x.ItemId == reviewId);
        _ = (await restartedInstance.GetItemsAsync(workspaceId, AnnouncementItemStatus.HeldForModeration, ct))
            .Should().ContainSingle(x => x.ItemId == heldId);

        // Timed Manual pause auto-resumes at t0 + 5m without clearing SceneRule.
        fakeTime.Advance(TimeSpan.FromMinutes(5));
        _ = await restartedInstance.ProcessDueItemsAsync(workspaceId, ct);

        _ = (await restartedInstance.GetActiveHoldReasonsAsync(workspaceId, cancellationToken: ct))
            .Should().Be(QueuePauseReason.SceneRule);
        // PendingReview auto-approved to Queued after 30s, but still held by SceneRule.
        _ = (await restartedInstance.GetItemsAsync(workspaceId, AnnouncementItemStatus.Queued, ct)).Should().HaveCount(2);
        _ = overlay2.Dispatched.Should().BeEmpty();

        // Clearing SceneRule drains the persisted queued items sequentially!
        await restartedInstance.ClearHoldReasonAsync(workspaceId, QueuePauseReason.SceneRule, cancellationToken: ct);
        _ = overlay2.Dispatched.Select(static x => x.Message).Should().Equal("Follow 1");
        _ = await restartedInstance.AcknowledgePlaybackCompletedAsync(workspaceId, queuedId, ct);
        _ = overlay2.Dispatched.Select(static x => x.Message).Should().Equal("Follow 1", "Resub 1");
    }

    #endregion

    #region MandatoryModerationAndAudit

    [Fact]
    [Trait("Member", "ApproveItemWithAuditAsync")]
    public async Task EnqueueAsync_WithMandatoryModerationScreening_HoldsBroadcastsAuditsAndEnforcesHoldBounds()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        DateTimeOffset t0 = new(2026, 8, 1, 12, 0, 0, TimeSpan.Zero);
        FakeTimeProvider fakeTime = new(t0);
        using TestSqliteContextFactory factory = new();
        (Guid panelUserId, Guid workspaceId) = await factory.SeedWorkspaceAsync(ct);

        RecordingOverlayDispatcher overlay = new();
        RecordingChatDispatcher chat = new();
        StubModerationService moderation = new();
        AuditLogService auditLogService = new(factory, timeProvider: fakeTime);
        using InMemoryEventBus eventBus = new(NullLogger<InMemoryEventBus>.Instance);

        ConcurrentQueue<ModerationEvent> moderationEvents = new();
        TaskCompletionSource threeModEvents = new(TaskCreationOptions.RunContinuationsAsynchronously);
        using IDisposable sub = eventBus.Subscribe<ModerationEvent>((evt, cancellationToken) =>
        {
            if (evt.WorkspaceId == workspaceId && evt.EventType == "alert.held_for_moderation")
            {
                moderationEvents.Enqueue(evt);
                if (moderationEvents.Count >= 3)
                {
                    _ = threeModEvents.TrySetResult();
                }
            }

            return ValueTask.CompletedTask;
        });

        using DatabaseAnnouncementQueueService service = new(
            factory,
            overlay,
            chat,
            moderation,
            auditLogService,
            timeProvider: fakeTime,
            eventBus: eventBus);

        await service.ConfigureWorkspacePolicyAsync(
            new AnnouncementQueuePolicy(
                workspaceId,
                ModerationHoldTtlSeconds: 120,
                MaxModerationHeldItemsPerWorkspace: 2,
                InterAlertDelayMs: 0),
            ct);

        // 1. Follow failing moderation while BurstShield is active -> dropped immediately.
        await service.SetHoldReasonAsync(workspaceId, QueuePauseReason.BurstShield, AnnouncementHoldScope.FollowAlerts, cancellationToken: ct);
        AnnouncementEnqueueResult followDropped = await service.EnqueueAsync(
            new AnnouncementEnqueueRequest(
                workspaceId,
                "twitch",
                "ch1",
                "follow",
                ActorDisplayName: "bad_actor",
                OverlayMessage: "bad_actor followed!"),
            ct);
        _ = followDropped.WasDropped.Should().BeTrue();
        _ = followDropped.Status.Should().Be(AnnouncementItemStatus.Dropped);

        // 2. Non-follow viewer input screened automatically by IModerationService -> HeldForModeration + ModerationEvent.
        AnnouncementEnqueueResult held1 = await service.EnqueueAsync(
            new AnnouncementEnqueueRequest(
                workspaceId,
                "twitch",
                "ch1",
                "cheer",
                ActorUserId: "u1",
                ActorDisplayName: "Viewer1",
                ViewerMessageText: "bad phrase one",
                OverlayMessage: "Viewer1 cheered: bad phrase one",
                ChatMessageText: "Viewer1 cheered: bad phrase one",
                KeepAcrossStreams: true),
            ct);
        _ = held1.Status.Should().Be(AnnouncementItemStatus.HeldForModeration);
        _ = held1.Item!.KeepAcrossStreams.Should().BeFalse();

        AnnouncementEnqueueResult held2 = await service.EnqueueAsync(
            new AnnouncementEnqueueRequest(
                workspaceId,
                "twitch",
                "ch1",
                "resub",
                ActorUserId: "u2",
                ActorDisplayName: "Viewer2",
                ViewerMessageText: "bad phrase two",
                OverlayMessage: "Viewer2 resubbed: bad phrase two",
                ChatMessageText: "Viewer2 resubbed: bad phrase two"),
            ct);

        // 3. MaxModerationHoldDepth = 2 -> DropOldest evicts held1 when held3 arrives.
        AnnouncementEnqueueResult held3 = await service.EnqueueAsync(
            new AnnouncementEnqueueRequest(
                workspaceId,
                "twitch",
                "ch1",
                "tip",
                ActorUserId: "u3",
                ActorDisplayName: "Viewer3",
                ViewerMessageText: "bad phrase three",
                OverlayMessage: "Viewer3 tipped: bad phrase three",
                ChatMessageText: "Viewer3 tipped: bad phrase three"),
            ct);

        await threeModEvents.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);
        _ = moderationEvents.Should().HaveCount(3);
        _ = (await service.GetItemsAsync(workspaceId, AnnouncementItemStatus.HeldForModeration, ct))
            .Select(static x => x.ItemId)
            .Should().Equal(held2.ItemId, held3.ItemId);
        _ = (await service.GetItemsAsync(workspaceId, AnnouncementItemStatus.Dropped, ct))
            .Select(static x => x.ItemId)
            .Should().Contain(held1.ItemId);

        // 4. OverrideApproveRedacted with RedactedMessageOverride + audit log entry.
        bool approvedRedacted = await service.ApproveItemWithAuditAsync(
            workspaceId,
            held2.ItemId,
            stripViewerMessage: true,
            redactedMessageOverride: "Viewer2 resubbed (message redacted)",
            moderatedByPanelUserId: panelUserId,
            moderatorDisplayName: "ModAlice",
            cancellationToken: ct);
        _ = approvedRedacted.Should().BeTrue();
        _ = overlay.Dispatched.Should().ContainSingle(static x => x.Message == "Viewer2 resubbed (message redacted)");
        _ = chat.Messages.Should().ContainSingle(static x => x.Message == "Viewer2 resubbed (message redacted)");

        // 5. RejectItemWithAuditAsync -> Rejected + audit log entry.
        bool rejected = await service.RejectItemWithAuditAsync(
            workspaceId,
            held3.ItemId,
            moderatedByPanelUserId: panelUserId,
            moderatorDisplayName: "ModAlice",
            cancellationToken: ct);
        _ = rejected.Should().BeTrue();

        IReadOnlyList<WorkspaceAuditLog> auditLogs = await auditLogService.GetRecentAsync(workspaceId, 10, ct);
        _ = auditLogs.Should().HaveCount(2);

        WorkspaceAuditLog approveAudit = auditLogs.Should().ContainSingle(static a => a.ActionType == "AnnouncementQueue.OverrideApproveRedacted").Subject;
        _ = approveAudit.ActorUserId.Should().Be(panelUserId);
        _ = approveAudit.EntityId.Should().Be(held2.ItemId.ToString("D"));
        _ = approveAudit.AfterJsonRedacted.Should().Contain("AnnouncementQueueItem").And.Contain("BannedPhrases").And.Contain("Rule-Bad");

        WorkspaceAuditLog rejectAudit = auditLogs.Should().ContainSingle(static a => a.ActionType == "AnnouncementQueue.Reject").Subject;
        _ = rejectAudit.ActorUserId.Should().Be(panelUserId);
        _ = rejectAudit.EntityId.Should().Be(held3.ItemId.ToString("D"));
    }

    [Fact]
    [Trait("Member", "NotifyStreamOfflineAsync")]
    public async Task HeldForModeration_HonorsMinOfModerationTtlAndPostStreamGraceAcrossReconnectVsOffline()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        DateTimeOffset t0 = new(2026, 8, 1, 12, 0, 0, TimeSpan.Zero);
        FakeTimeProvider fakeTime = new(t0);
        using TestSqliteContextFactory factory = new();
        (_, Guid workspaceId) = await factory.SeedWorkspaceAsync(ct);

        using DatabaseAnnouncementQueueService service = new(factory, timeProvider: fakeTime);
        await service.ConfigureWorkspacePolicyAsync(
            new AnnouncementQueuePolicy(
                workspaceId,
                StreamOfflinePolicy: StreamOfflinePolicy.KeepAcrossStreams,
                ModerationHoldTtlSeconds: 600),
            ct);

        // Held at t0 (ModerationHoldTtl = 600s -> t0 + 10m).
        AnnouncementEnqueueResult heldReconnect = await service.EnqueueAsync(
            new AnnouncementEnqueueRequest(workspaceId, "twitch", "ch1", "cheer", OverlayMessage: "Held 1", IsModerationHeld: true, KeepAcrossStreams: true),
            ct);

        // Stream goes offline with 3m grace -> reconnects after 2m -> held item survives reconnect!
        await service.NotifyStreamOfflineAsync(workspaceId, postStreamGracePeriodMinutes: 3, ct);
        fakeTime.Advance(TimeSpan.FromMinutes(2));
        await service.NotifyStreamOnlineAsync(workspaceId, ct);

        fakeTime.Advance(TimeSpan.FromMinutes(2)); // total 4m < 10m hold TTL
        _ = (await service.ProcessDueItemsAsync(workspaceId, ct)).Should().Be(0);
        _ = (await service.GetItemsAsync(workspaceId, AnnouncementItemStatus.HeldForModeration, ct))
            .Should().ContainSingle(x => x.ItemId == heldReconnect.ItemId);

        // Now stream goes offline with 2m grace (t0 + 6m) < hold TTL (t0 + 10m) and stays offline.
        await service.NotifyStreamOfflineAsync(workspaceId, postStreamGracePeriodMinutes: 2, ct);
        fakeTime.Advance(TimeSpan.FromMinutes(2));
        _ = (await service.ProcessDueItemsAsync(workspaceId, ct)).Should().Be(1);
        _ = (await service.GetItemsAsync(workspaceId, AnnouncementItemStatus.Expired, ct))
            .Should().ContainSingle(x => x.ItemId == heldReconnect.ItemId);
    }

    #endregion

    #region PreAirReviewAndOverflowAndQuotas

    [Fact]
    [Trait("Member", "ProcessDueItemsAsync")]
    public async Task PendingReview_SupportsPerCategoryDelaysAutoApprovalApproveNowAndStripViewerMessage()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        DateTimeOffset t0 = new(2026, 8, 1, 12, 0, 0, TimeSpan.Zero);
        FakeTimeProvider fakeTime = new(t0);
        using TestSqliteContextFactory factory = new();
        (_, Guid workspaceId) = await factory.SeedWorkspaceAsync(ct);

        RecordingOverlayDispatcher overlay = new();
        using DatabaseAnnouncementQueueService service = new(factory, overlay, timeProvider: fakeTime);

        await service.ConfigureWorkspacePolicyAsync(
            new AnnouncementQueuePolicy(
                workspaceId,
                PreAirReviewEnabled: true,
                PreAirReviewDelaySeconds: 10,
                PreAirReviewCategories: ["resub", "cheer"],
                InterAlertDelayMs: 0,
                PerCategoryReviewDelaySeconds: new Dictionary<string, int>
                {
                    ["cheer"] = 30,
                }),
            ct);

        AnnouncementEnqueueResult resub = await service.EnqueueAsync(
            new AnnouncementEnqueueRequest(workspaceId, "twitch", "ch1", "resub", OverlayMessage: "Resub 10s", OverlayDurationSeconds: 1d),
            ct);
        AnnouncementEnqueueResult cheer = await service.EnqueueAsync(
            new AnnouncementEnqueueRequest(workspaceId, "twitch", "ch1", "cheer", ViewerMessageText: "raw text", OverlayMessage: "User cheered: raw text", OverlayDurationSeconds: 1d),
            ct);

        _ = resub.Status.Should().Be(AnnouncementItemStatus.PendingReview);
        _ = resub.Item!.ReviewExpiresAtUtc.Should().Be(t0.AddSeconds(10));
        _ = cheer.Status.Should().Be(AnnouncementItemStatus.PendingReview);
        _ = cheer.Item!.ReviewExpiresAtUtc.Should().Be(t0.AddSeconds(30));

        // Approve Without Viewer Message on cheer immediately before delay expires.
        _ = (await service.ApproveItemWithAuditAsync(workspaceId, cheer.ItemId, stripViewerMessage: true, cancellationToken: ct)).Should().BeTrue();
        _ = overlay.Dispatched.Should().ContainSingle(static x => x.Message == "User cheered");

        // Acknowledge cheer playback completed, then advance 10s for resub auto-approval.
        _ = (await service.AcknowledgePlaybackCompletedAsync(workspaceId, cheer.ItemId, ct)).Should().BeTrue();
        fakeTime.Advance(TimeSpan.FromSeconds(10));
        _ = (await service.ProcessDueItemsAsync(workspaceId, ct)).Should().BeGreaterThanOrEqualTo(1);
        _ = overlay.Dispatched.Select(static x => x.Message).Should().Equal("User cheered", "Resub 10s");
    }

    [Fact]
    [Trait("Member", "EnqueueAsync")]
    public async Task OverflowPolicies_DropOldestDropLowestPriorityCoalesceSummaryAndQuotaCap_WorkCorrectly()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        DateTimeOffset t0 = new(2026, 8, 1, 12, 0, 0, TimeSpan.Zero);
        FakeTimeProvider fakeTime = new(t0);
        using TestSqliteContextFactory factory = new();
        (_, Guid workspaceId) = await factory.SeedWorkspaceAsync(ct);

        // 1. DropLowestPriority preserves sub/cheer/tip/superchat over follow.
        using (DatabaseAnnouncementQueueService service = new(factory, timeProvider: fakeTime))
        {
            await service.SetHoldReasonAsync(workspaceId, QueuePauseReason.Manual, cancellationToken: ct);
            await service.ConfigureWorkspacePolicyAsync(
                new AnnouncementQueuePolicy(
                    workspaceId,
                    MaxQueuedItemsPerWorkspace: 3,
                    OverflowPolicy: AnnouncementOverflowPolicy.DropLowestPriority),
                ct);

            AnnouncementEnqueueResult sub = await service.EnqueueAsync(new AnnouncementEnqueueRequest(workspaceId, "twitch", "ch1", "sub", OverlayMessage: "Sub"), ct);
            AnnouncementEnqueueResult follow1 = await service.EnqueueAsync(new AnnouncementEnqueueRequest(workspaceId, "twitch", "ch1", "follow", OverlayMessage: "Follow1"), ct);
            AnnouncementEnqueueResult cheer = await service.EnqueueAsync(new AnnouncementEnqueueRequest(workspaceId, "twitch", "ch1", "cheer", OverlayMessage: "Cheer"), ct);
            AnnouncementEnqueueResult superchat = await service.EnqueueAsync(new AnnouncementEnqueueRequest(workspaceId, "youtube", "ch1", "superchat", OverlayMessage: "SuperChat"), ct);

            IReadOnlyList<AnnouncementQueueItem> queued = await service.GetItemsAsync(workspaceId, AnnouncementItemStatus.Queued, ct);
            _ = queued.Select(static x => x.ItemId).Should().BeEquivalentTo([sub.ItemId, cheer.ItemId, superchat.ItemId]);
            _ = (await service.GetItemsAsync(workspaceId, AnnouncementItemStatus.Dropped, ct)).Should().ContainSingle(x => x.ItemId == follow1.ItemId);

            // Incoming follow when full of high-priority items is dropped.
            AnnouncementEnqueueResult rejectedFollow = await service.EnqueueAsync(new AnnouncementEnqueueRequest(workspaceId, "twitch", "ch1", "follow", OverlayMessage: "Follow2"), ct);
            _ = rejectedFollow.WasDropped.Should().BeTrue();
            _ = await service.ClearQueuedAsync(workspaceId, ct);

            // 2. CoalesceSummary merges overflow follows into a single summary item.
            await service.ConfigureWorkspacePolicyAsync(
                new AnnouncementQueuePolicy(
                    workspaceId,
                    MaxQueuedItemsPerWorkspace: 2,
                    OverflowPolicy: AnnouncementOverflowPolicy.CoalesceSummary),
                ct);

            _ = await service.EnqueueAsync(new AnnouncementEnqueueRequest(workspaceId, "twitch", "ch1", "follow", OverlayMessage: "F1"), ct);
            _ = await service.EnqueueAsync(new AnnouncementEnqueueRequest(workspaceId, "twitch", "ch1", "follow", OverlayMessage: "F2"), ct);
            _ = await service.EnqueueAsync(new AnnouncementEnqueueRequest(workspaceId, "twitch", "ch1", "follow", OverlayMessage: "F3"), ct);

            IReadOnlyList<AnnouncementQueueItem> coalesced = await service.GetItemsAsync(workspaceId, AnnouncementItemStatus.Queued, ct);
            _ = coalesced.Should().HaveCount(2);
            _ = coalesced.Should().Contain(static x => x.OverlayMessage == "2 new follows");
            _ = await service.ClearQueuedAsync(workspaceId, ct);
        }

        // 3. WorkspaceResourceQuotas.MaxQueuedAnnouncementsPerWorkspace cap via IServiceScopeFactory -> IPermissionService.
        using ServiceProvider quotaSp = new ServiceCollection()
            .AddSingleton<IPermissionService>(new FixedQuotaPermissionService(maxQueuedAnnouncements: 2))
            .BuildServiceProvider();

        using DatabaseAnnouncementQueueService quotaService = new(
            factory,
            scopeFactory: quotaSp.GetRequiredService<IServiceScopeFactory>(),
            timeProvider: fakeTime);

        await quotaService.ConfigureWorkspacePolicyAsync(
            new AnnouncementQueuePolicy(
                workspaceId,
                MaxQueuedItemsPerWorkspace: 100,
                OverflowPolicy: AnnouncementOverflowPolicy.DropOldest),
            ct);

        AnnouncementEnqueueResult q1 = await quotaService.EnqueueAsync(new AnnouncementEnqueueRequest(workspaceId, "twitch", "ch1", "follow", OverlayMessage: "Q1"), ct);
        AnnouncementEnqueueResult q2 = await quotaService.EnqueueAsync(new AnnouncementEnqueueRequest(workspaceId, "twitch", "ch1", "follow", OverlayMessage: "Q2"), ct);
        AnnouncementEnqueueResult q3 = await quotaService.EnqueueAsync(new AnnouncementEnqueueRequest(workspaceId, "twitch", "ch1", "follow", OverlayMessage: "Q3"), ct);

        IReadOnlyList<AnnouncementQueueItem> quotaQueued = await quotaService.GetItemsAsync(workspaceId, AnnouncementItemStatus.Queued, ct);
        _ = quotaQueued.Select(static x => x.ItemId).Should().Equal(q2.ItemId, q3.ItemId);
        _ = (await quotaService.GetItemsAsync(workspaceId, AnnouncementItemStatus.Dropped, ct)).Should().Contain(x => x.ItemId == q1.ItemId);
    }

    #endregion

    #region SequentialDrainTtlHidePolicyAndModes

    [Fact]
    [Trait("Member", "ProcessDueItemsAsync")]
    public async Task SequentialDrain_InterAlertDelayAckTimeoutFallbackAndMidPlaybackHidePolicies_WorkCorrectly()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        DateTimeOffset t0 = new(2026, 8, 1, 12, 0, 0, TimeSpan.Zero);
        FakeTimeProvider fakeTime = new(t0);
        using TestSqliteContextFactory factory = new();
        (_, Guid workspaceId) = await factory.SeedWorkspaceAsync(ct);

        RecordingOverlayDispatcher overlay = new();
        using DatabaseAnnouncementQueueService service = new(factory, overlay, timeProvider: fakeTime);
        Guid overlayId = Guid.NewGuid();

        await service.ConfigureWorkspacePolicyAsync(
            new AnnouncementQueuePolicy(
                workspaceId,
                InterAlertDelayMs: 500,
                MidPlaybackHidePolicy: MidPlaybackHidePolicy.RequeueAtHead,
                ItemTtlSeconds: 60),
            ct);

        AnnouncementEnqueueResult first = await service.EnqueueAsync(
            new AnnouncementEnqueueRequest(workspaceId, "twitch", "ch1", "cheer", OverlayMessage: "First", OverlayDurationSeconds: 5d, TargetOverlayIds: [overlayId]),
            ct);
        AnnouncementEnqueueResult second = await service.EnqueueAsync(
            new AnnouncementEnqueueRequest(workspaceId, "twitch", "ch1", "cheer", OverlayMessage: "Second", OverlayDurationSeconds: 4d, TargetOverlayIds: [overlayId]),
            ct);
        AnnouncementEnqueueResult third = await service.EnqueueAsync(
            new AnnouncementEnqueueRequest(workspaceId, "twitch", "ch1", "cheer", OverlayMessage: "Third", OverlayDurationSeconds: 4d, TargetOverlayIds: [overlayId]),
            ct);

        _ = first.Status.Should().Be(AnnouncementItemStatus.Playing);
        _ = second.Status.Should().Be(AnnouncementItemStatus.Queued);
        _ = third.Status.Should().Be(AnnouncementItemStatus.Queued);
        _ = overlay.Dispatched.Select(static x => x.Message).Should().Equal("First");

        // Mid-playback hide with RequeueAtHead returns 'First' to head of Queued.
        _ = (await service.HandleMidPlaybackHiddenAsync(workspaceId, overlayId, ct)).Should().Be(1);
        _ = (await service.GetItemsAsync(workspaceId, AnnouncementItemStatus.Queued, ct))
            .Select(static x => x.ItemId)
            .Should().Equal(first.ItemId, second.ItemId, third.ItemId);

        // Advance past InterAlertDelayMs and drain 'First' again.
        fakeTime.Advance(TimeSpan.FromMilliseconds(500));
        _ = await service.ProcessDueItemsAsync(workspaceId, ct);
        _ = overlay.Dispatched.Select(static x => x.Message).Should().Equal("First", "First");

        // Playback ACK completes 'First' at t0 + 2.5s; 'Second' waits 500ms inter-alert delay.
        fakeTime.Advance(TimeSpan.FromSeconds(2));
        _ = (await service.AcknowledgePlaybackCompletedAsync(workspaceId, first.ItemId, ct)).Should().BeTrue();
        _ = overlay.Dispatched.Select(static x => x.Message).Should().Equal("First", "First");

        fakeTime.Advance(TimeSpan.FromMilliseconds(500));
        _ = await service.ProcessDueItemsAsync(workspaceId, ct);
        _ = overlay.Dispatched.Select(static x => x.Message).Should().Equal("First", "First", "Second");

        // Duration timeout fallback completes 'Second' after 4s + 500ms inter-alert delay -> dispatches 'Third'.
        fakeTime.Advance(TimeSpan.FromSeconds(4.5));
        _ = await service.ProcessDueItemsAsync(workspaceId, ct);
        _ = overlay.Dispatched.Select(static x => x.Message).Should().Equal("First", "First", "Second", "Third");

        // Switch MidPlaybackHidePolicy to MarkCompleted and verify 'Third' is marked Completed on hide.
        await service.ConfigureWorkspacePolicyAsync(
            new AnnouncementQueuePolicy(
                workspaceId,
                InterAlertDelayMs: 500,
                MidPlaybackHidePolicy: MidPlaybackHidePolicy.MarkCompleted,
                ItemTtlSeconds: 60),
            ct);
        _ = (await service.HandleMidPlaybackHiddenAsync(workspaceId, overlayId, ct)).Should().Be(1);
        _ = (await service.GetItemsAsync(workspaceId, AnnouncementItemStatus.Completed, ct))
            .Select(static x => x.ItemId)
            .Should().Contain([first.ItemId, second.ItemId, third.ItemId]);

        // Verify ItemTtlSeconds expires paused queued items.
        await service.SetHoldReasonAsync(workspaceId, QueuePauseReason.Manual, cancellationToken: ct);
        AnnouncementEnqueueResult expiring = await service.EnqueueAsync(
            new AnnouncementEnqueueRequest(workspaceId, "twitch", "ch1", "follow", OverlayMessage: "Expiring"),
            ct);
        fakeTime.Advance(TimeSpan.FromSeconds(60));
        _ = await service.ProcessDueItemsAsync(workspaceId, ct);
        _ = (await service.GetItemsAsync(workspaceId, AnnouncementItemStatus.Expired, ct))
            .Should().Contain(x => x.ItemId == expiring.ItemId);
    }

    [Fact]
    [Trait("Member", "EnqueueAsync")]
    public async Task ChatSyncModes_TestAndReplayIsolation_WorkCorrectly()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        DateTimeOffset t0 = new(2026, 8, 1, 12, 0, 0, TimeSpan.Zero);
        FakeTimeProvider fakeTime = new(t0);
        using TestSqliteContextFactory factory = new();
        (_, Guid workspaceId) = await factory.SeedWorkspaceAsync(ct);

        RecordingOverlayDispatcher overlay = new();
        RecordingChatDispatcher chat = new();
        using DatabaseAnnouncementQueueService service = new(factory, overlay, chat, timeProvider: fakeTime);

        await service.ConfigureWorkspacePolicyAsync(new AnnouncementQueuePolicy(workspaceId, InterAlertDelayMs: 0), ct);
        await service.SetHoldReasonAsync(workspaceId, QueuePauseReason.Manual, cancellationToken: ct);

        // IsTest with BypassManualPauseOnTest=true dispatches directly to overlay without DB persistence.
        AnnouncementEnqueueResult testRes = await service.EnqueueAsync(
            new AnnouncementEnqueueRequest(
                workspaceId,
                "twitch",
                "ch1",
                "custom_alert",
                OverlayMessage: "Test Only",
                ChatMessageText: "Should not send",
                IsTest: true,
                BypassManualPauseOnTest: true),
            ct);
        _ = testRes.DispatchedImmediately.Should().BeTrue();
        _ = overlay.Dispatched.Should().ContainSingle(static x => x.Message == "Test Only");
        _ = chat.Messages.Should().BeEmpty();
        _ = (await service.GetItemsAsync(workspaceId, cancellationToken: ct)).Should().BeEmpty();

        // Coupled, OverlayOnly (immediate chat while overlay queued), Independent (routed to IndependentChatChannelId).
        AnnouncementEnqueueResult coupled = await service.EnqueueAsync(
            new AnnouncementEnqueueRequest(workspaceId, "twitch", "default-ch", "sub", OverlayMessage: "Coupled O", ChatMessageText: "Coupled C", ChatSyncMode: AnnouncementChatSyncMode.Coupled),
            ct);
        _ = await service.EnqueueAsync(
            new AnnouncementEnqueueRequest(workspaceId, "twitch", "default-ch", "cheer", OverlayMessage: "OverlayOnly O", ChatMessageText: "OverlayOnly C", ChatSyncMode: AnnouncementChatSyncMode.OverlayOnly),
            ct);
        _ = await service.EnqueueAsync(
            new AnnouncementEnqueueRequest(workspaceId, "twitch", "default-ch", "raid", OverlayMessage: "Independent O", ChatMessageText: "Independent C", ChatSyncMode: AnnouncementChatSyncMode.Independent, IndependentChatChannelId: "alerts-ch"),
            ct);

        _ = chat.Messages.Should().HaveCount(2);
        _ = chat.Messages.Should().ContainSingle(static m => m.ChannelId == "default-ch" && m.Message == "OverlayOnly C" && m.Priority == OutboundChatPriority.EventAnnouncement);
        _ = chat.Messages.Should().ContainSingle(static m => m.ChannelId == "alerts-ch" && m.Message == "Independent C" && m.Priority == OutboundChatPriority.EventAnnouncement);

        await service.ClearHoldReasonAsync(workspaceId, QueuePauseReason.Manual, cancellationToken: ct);
        _ = await service.AcknowledgePlaybackCompletedAsync(workspaceId, coupled.ItemId, ct);

        _ = chat.Messages.Should().ContainSingle(static m => m.ChannelId == "default-ch" && m.Message == "Coupled C");

        // ReplayItemAsync replays completed item with IsReplay = true.
        _ = (await service.ReplayItemAsync(workspaceId, coupled.ItemId, ct)).Should().BeTrue();
        IReadOnlyList<AnnouncementQueueItem> allItems = await service.GetItemsAsync(workspaceId, cancellationToken: ct);
        _ = allItems.Should().ContainSingle(static x => x.IsReplay && x.OverlayMessage == "Coupled O");
    }

    [Fact]
    [Trait("Member", "NotifyStreamOfflineAsync")]
    public async Task StreamOfflinePolicies_ExpireAfterGraceKeepAcrossStreamsAndAutoDiscardImmediately_WorkCorrectly()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        DateTimeOffset t0 = new(2026, 8, 1, 12, 0, 0, TimeSpan.Zero);
        FakeTimeProvider fakeTime = new(t0);
        using TestSqliteContextFactory factory = new();
        (_, Guid wsExpire) = await factory.SeedWorkspaceAsync(ct);
        (_, Guid wsKeep) = await factory.SeedWorkspaceAsync(ct);
        (_, Guid wsDiscard) = await factory.SeedWorkspaceAsync(ct);

        using DatabaseAnnouncementQueueService service = new(factory, timeProvider: fakeTime);
        await service.SetHoldReasonAsync(wsExpire, QueuePauseReason.Manual, cancellationToken: ct);
        await service.SetHoldReasonAsync(wsKeep, QueuePauseReason.Manual, cancellationToken: ct);
        await service.SetHoldReasonAsync(wsDiscard, QueuePauseReason.Manual, cancellationToken: ct);

        await service.ConfigureWorkspacePolicyAsync(new AnnouncementQueuePolicy(wsExpire, StreamOfflinePolicy: StreamOfflinePolicy.ExpireAfterPostStreamGrace), ct);
        await service.ConfigureWorkspacePolicyAsync(new AnnouncementQueuePolicy(wsKeep, StreamOfflinePolicy: StreamOfflinePolicy.KeepAcrossStreams), ct);
        await service.ConfigureWorkspacePolicyAsync(new AnnouncementQueuePolicy(wsDiscard, StreamOfflinePolicy: StreamOfflinePolicy.AutoDiscardImmediately), ct);

        _ = await service.EnqueueAsync(new AnnouncementEnqueueRequest(wsExpire, "twitch", "c1", "follow", OverlayMessage: "Expire"), ct);
        _ = await service.EnqueueAsync(new AnnouncementEnqueueRequest(wsKeep, "twitch", "c1", "follow", OverlayMessage: "Keep"), ct);
        _ = await service.EnqueueAsync(new AnnouncementEnqueueRequest(wsDiscard, "twitch", "c1", "follow", OverlayMessage: "Discard"), ct);

        await service.NotifyStreamOfflineAsync(wsExpire, postStreamGracePeriodMinutes: 5, ct);
        await service.NotifyStreamOfflineAsync(wsKeep, postStreamGracePeriodMinutes: 5, ct);
        await service.NotifyStreamOfflineAsync(wsDiscard, postStreamGracePeriodMinutes: 5, ct);

        _ = (await service.GetItemsAsync(wsDiscard, AnnouncementItemStatus.Dropped, ct)).Should().ContainSingle();

        fakeTime.Advance(TimeSpan.FromMinutes(5));
        _ = await service.ProcessDueItemsAsync(cancellationToken: ct);

        _ = (await service.GetItemsAsync(wsExpire, AnnouncementItemStatus.Expired, ct)).Should().ContainSingle();
        _ = (await service.GetItemsAsync(wsKeep, AnnouncementItemStatus.Queued, ct)).Should().ContainSingle();
    }

    #endregion

    private sealed class RecordingOverlayDispatcher : IOverlayAlertDispatcher
    {
        public List<(Guid WorkspaceId, string Message)> Dispatched { get; } = [];

        public ValueTask DispatchAlertAsync(
            Guid workspaceId,
            string file,
            double durationSeconds = 5,
            double volume = 1,
            string? css = null,
            string? message = null,
            CancellationToken cancellationToken = default)
        {
            this.Dispatched.Add((workspaceId, message ?? file));
            return ValueTask.CompletedTask;
        }

        public ValueTask DispatchAlertTextAsync(
            Guid workspaceId,
            string message,
            double durationSeconds = 5,
            string? css = null,
            CancellationToken cancellationToken = default)
        {
            this.Dispatched.Add((workspaceId, message));
            return ValueTask.CompletedTask;
        }

        public ValueTask DispatchSoundAsync(
            Guid workspaceId,
            string hook,
            double volume = 1,
            CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
    }

    private sealed class RecordingChatDispatcher : IOutboundChatDispatcher
    {
        public List<OutboundChatMessage> Messages { get; } = [];

        public ValueTask EnqueueAsync(OutboundChatMessage message, CancellationToken cancellationToken = default)
        {
            this.Messages.Add(message);
            return ValueTask.CompletedTask;
        }
    }

    private sealed class StubModerationService : IModerationService
    {
        public ValueTask<ModerationResult> EvaluateAndEnforceMessageAsync(
            IChatMessage message,
            string? currentGame = null,
            string? currentTitle = null,
            bool isSuspiciousUser = false,
            CancellationToken cancellationToken = default) => throw new NotImplementedException();

        public ValueTask<ModerationSimulationResult> SimulateAsync(
            Guid workspaceId,
            string sampleText,
            string? currentGame = null,
            string? currentTitle = null,
            bool isFirstMessage = false,
            int? accountAgeDays = null,
            bool isSuspiciousUser = false,
            CancellationToken cancellationToken = default) => throw new NotImplementedException();

        public ValueTask<AlertPayloadModerationResult> EvaluateAlertPayloadAsync(
            Guid workspaceId,
            string? actorDisplayName,
            string? viewerMessageText,
            string eventCategory,
            string? currentGame = null,
            string? currentTitle = null,
            CancellationToken cancellationToken = default)
        {
            bool bad = (actorDisplayName?.Contains("bad", StringComparison.OrdinalIgnoreCase) ?? false)
                || (viewerMessageText?.Contains("bad", StringComparison.OrdinalIgnoreCase) ?? false);

            return ValueTask.FromResult(bad
                ? new AlertPayloadModerationResult
                {
                    IsAllowed = false,
                    MatchedRuleId = Guid.NewGuid(),
                    MatchedRuleName = "Rule-Bad",
                    FilterCategory = ModerationFilterCategory.BannedPhrases,
                    Reason = "Matched blocked term 'bad'",
                    NormalizedMatchedText = "bad",
                }
                : new AlertPayloadModerationResult { IsAllowed = true });
        }

        public ValueTask<int> ResetUserStrikesAsync(
            Guid workspaceId,
            string platformId,
            string platformUserId,
            ModerationFilterCategory? category = null,
            string? forgivenByUserId = null,
            CancellationToken cancellationToken = default) => ValueTask.FromResult(0);

        public FilterValidationResult ValidateFilterRule(ModerationFilterRule rule) => FilterValidationResult.Valid();

        public void InvalidateWorkspaceCache(Guid workspaceId)
        {
        }
    }

    #region ClusterEvents

    [Fact]
    [Trait("Member", "EnqueueAsync")]
    public async Task Mutations_PublishClusterAnnouncementQueueChangedEventWithOriginAndChangeKind()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        DateTimeOffset now = new(2026, 12, 25, 4, 50, 0, TimeSpan.Zero);
        FakeTimeProvider fakeTime = new(now);
        using TestSqliteContextFactory factory = new();
        (_, Guid workspaceId) = await factory.SeedWorkspaceAsync(ct);

        using InMemoryEventBus bus = new(NullLogger<InMemoryEventBus>.Instance);
        DefaultNodeTopology topology = new(new NodeBootstrapOptions { InstanceId = "sink-node-1", Mode = NodeMode.Sink });

        RecordingOverlayDispatcher overlay = new();
        RecordingChatDispatcher chat = new();
        using DatabaseAnnouncementQueueService service = new(
            factory,
            overlay,
            chat,
            timeProvider: fakeTime,
            eventBus: bus,
            nodeTopology: topology);

        await service.ConfigureWorkspacePolicyAsync(
            new AnnouncementQueuePolicy(
                workspaceId,
                PreAirReviewEnabled: true,
                PreAirReviewDelaySeconds: 30,
                PreAirReviewCategories: ["follow"],
                InterAlertDelayMs: 0),
            ct);

        ConcurrentQueue<ClusterAnnouncementQueueChangedEvent> events = new();
        TaskCompletionSource sevenReceived = new(TaskCreationOptions.RunContinuationsAsynchronously);
        using IDisposable sub = bus.Subscribe<ClusterAnnouncementQueueChangedEvent>((evt, cancellationToken) =>
        {
            if (evt.ChangeKind == "policy")
            {
                return ValueTask.CompletedTask;
            }

            events.Enqueue(evt);
            if (events.Count >= 7)
            {
                _ = sevenReceived.TrySetResult();
            }

            return ValueTask.CompletedTask;
        });

        // 1. Pause
        await service.SetHoldReasonAsync(workspaceId, QueuePauseReason.Manual, cancellationToken: ct);

        // 2. Enqueue held item (PreAirReview holds it)
        AnnouncementEnqueueResult enqueued1 = await service.EnqueueAsync(
            new AnnouncementEnqueueRequest(workspaceId, "twitch", "ch1", "follow", OverlayMessage: "Alert 1"),
            ct);

        // 3. Approve (while paused so it stays queued)
        _ = await service.ApproveItemAsync(workspaceId, enqueued1.ItemId, cancellationToken: ct);

        // 4. Clear queued
        _ = await service.ClearQueuedAsync(workspaceId, ct);

        // 5. Enqueue second item for reject
        AnnouncementEnqueueResult enqueued2 = await service.EnqueueAsync(
            new AnnouncementEnqueueRequest(workspaceId, "twitch", "ch1", "follow", OverlayMessage: "Alert 2"),
            ct);

        // 6. Reject
        _ = await service.RejectItemAsync(workspaceId, enqueued2.ItemId, ct);

        // 7. Resume (plus enqueue+skip check)
        await service.ClearHoldReasonAsync(workspaceId, QueuePauseReason.Manual, cancellationToken: ct);

        await sevenReceived.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);

        List<ClusterAnnouncementQueueChangedEvent> captured = [.. events];
        _ = captured.Should().HaveCount(7);
        _ = captured.Should().OnlyContain(e => e.WorkspaceId == workspaceId && e.OriginInstanceId == "sink-node-1");
        _ = captured.Select(static e => e.ChangeKind).Should().Equal(
            "pause",
            "enqueue",
            "approve",
            "clear",
            "enqueue",
            "reject",
            "resume");

        // Also verify skip publishes "skip".
        TaskCompletionSource skipReceived = new(TaskCreationOptions.RunContinuationsAsynchronously);
        using IDisposable skipSub = bus.Subscribe<ClusterAnnouncementQueueChangedEvent>((evt, cancellationToken) =>
        {
            if (evt.ChangeKind == "skip")
            {
                _ = skipReceived.TrySetResult();
            }

            return ValueTask.CompletedTask;
        });

        _ = await service.EnqueueAsync(
            new AnnouncementEnqueueRequest(workspaceId, "twitch", "ch1", "sub", OverlayMessage: "Now Playing"),
            ct);
        bool skipped = await service.SkipCurrentAsync(workspaceId, ct);
        _ = skipped.Should().BeTrue();
        await skipReceived.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);
    }

    #endregion

    private sealed class FixedQuotaPermissionService(int maxQueuedAnnouncements) : IPermissionService
    {
        public ValueTask<PermissionEvaluationResult> EvaluateAsync(
            Guid workspaceId,
            PlatformUserIdentity actor,
            string permissionKey,
            CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(new PermissionEvaluationResult(true, PermissionState.Allow, "Allowed"));

        public ValueTask<bool> IsAllowedAsync(
            Guid workspaceId,
            PlatformUserIdentity actor,
            string permissionKey,
            CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(true);

        public ValueTask<WorkspaceResourceQuotas> GetEffectiveResourceQuotasAsync(
            Guid workspaceId,
            CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(new WorkspaceResourceQuotas(MaxQueuedAnnouncementsPerWorkspace: maxQueuedAnnouncements));

        public ValueTask<PermissionAuditBreakdown> ExplainWorkspacePermissionAsync(
            Guid workspaceId,
            string permissionKey,
            bool viewerIsRootOrGlobalAdmin = true,
            CancellationToken cancellationToken = default) => throw new NotImplementedException();

        public ValueTask<IReadOnlyList<PermissionAuditBreakdown>> ExplainWorkspacePermissionsAsync(
            Guid workspaceId,
            bool viewerIsRootOrGlobalAdmin = true,
            CancellationToken cancellationToken = default) => throw new NotImplementedException();

        public ValueTask<PermissionAuditBreakdown> ExplainUserPermissionAsync(
            Guid workspaceId,
            PlatformUserIdentity actor,
            string permissionKey,
            bool viewerIsRootOrGlobalAdmin = false,
            CancellationToken cancellationToken = default) => throw new NotImplementedException();

        public ValueTask<IReadOnlyList<PermissionAuditBreakdown>> ExplainUserPermissionsAsync(
            Guid workspaceId,
            PlatformUserIdentity actor,
            bool viewerIsRootOrGlobalAdmin = false,
            CancellationToken cancellationToken = default) => throw new NotImplementedException();

        public ValueTask InvalidateWorkspaceAsync(Guid workspaceId, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        public ValueTask InvalidateGlobalAsync(CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
    }
}
