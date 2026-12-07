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
using Microsoft.Extensions.Caching.Hybrid;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using StreamActions.Core.Configuration;
using StreamActions.Core.Engagement;
using StreamActions.Core.Entities.Features;
using StreamActions.Core.Entities.Permissions;
using StreamActions.Core.Entities.Workspaces;
using StreamActions.Core.Events;
using StreamActions.Core.Localization;
using StreamActions.Core.Loyalty;
using StreamActions.Core.Permissions;
using StreamActions.Core.Platforms;
using StreamActions.Core.Plugins;
using StreamActions.Core.Queues;
using StreamActions.Core.Tests.Commands;
using StreamActions.Core.Workspaces;
using System.Diagnostics.CodeAnalysis;
using Xunit;

namespace StreamActions.Core.Tests.Queues;

/// <summary>
/// Comprehensive unit tests for <see cref="ViewerQueueService"/>, <see cref="ViewerQueueActiveEngagementContributor"/>,
/// <see cref="ViewerQueueAutoCloseParticipant"/>, <see cref="ViewerQueueCategoryWatcherHostedService"/>,
/// <see cref="QueueCommandHandler"/>, and <see cref="QueuesPlugin"/>.
/// </summary>
public sealed class ViewerQueueServiceAndPluginTests
{
    #region OpenAndPrimaryAndMaxActive

    /// <summary>
    /// Verifies that <see cref="ViewerQueueService.OpenAsync"/> enforces <see cref="WorkspaceEngagementSettings.MaxActiveQueues"/>
    /// and maintains at most one active primary queue per workspace.
    /// </summary>
    [Fact]
    [Trait("Member", "OpenAsync")]
    public async Task OpenAsyncEnforcesMaxActiveQueuesAndSingleActivePrimary()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Guid workspaceId = Guid.CreateVersion7();
        FakeTimeProvider fakeTime = new(new DateTimeOffset(2026, 12, 1, 10, 0, 0, TimeSpan.Zero));
        InMemoryQueueStore queueStore = new();
        InMemoryEngagementSettingsStore settingsStore = new(new WorkspaceEngagementSettings
        {
            WorkspaceId = workspaceId,
            MaxActiveQueues = 2,
        });
        ViewerQueueService service = new(queueStore, settingsStore, timeProvider: fakeTime);

        WorkspaceViewerQueue q1 = await service.CreateDraftAsync(new ViewerQueueDraft(workspaceId, "Queue One"), ct);
        WorkspaceViewerQueue q2 = await service.CreateDraftAsync(new ViewerQueueDraft(workspaceId, "Queue Two"), ct);
        WorkspaceViewerQueue q3 = await service.CreateDraftAsync(new ViewerQueueDraft(workspaceId, "Queue Three"), ct);

        WorkspaceViewerQueue opened1 = await service.OpenAsync(workspaceId, q1.Id, cancellationToken: ct);
        _ = opened1.IsPrimary.Should().BeTrue();

        WorkspaceViewerQueue opened2 = await service.OpenAsync(workspaceId, q2.Id, setAsPrimary: true, cancellationToken: ct);
        _ = opened2.IsPrimary.Should().BeTrue();
        _ = (await service.GetByIdAsync(workspaceId, q1.Id, cancellationToken: ct))!.IsPrimary.Should().BeFalse();

        Func<Task> openThird = async () => _ = await service.OpenAsync(workspaceId, q3.Id, cancellationToken: ct).ConfigureAwait(false);
        _ = await openThird.Should().ThrowAsync<InvalidOperationException>().WithMessage("*maximum of 2*");
    }

    #endregion

    #region LockAndUnlock

    /// <summary>
    /// Verifies that <see cref="ViewerQueueService.LockAsync"/> pauses <see cref="WorkspaceViewerQueue.ClosesAtUtc"/>
    /// into <see cref="WorkspaceViewerQueue.PausedRemainingSeconds"/> and <see cref="ViewerQueueService.UnlockAsync"/>
    /// resumes the deadline cleanly, while <see cref="ViewerQueueService.PickNextAsync"/> works in both <c>Open</c> and <c>Locked</c> states.
    /// </summary>
    [Fact]
    [Trait("Member", "LockAsync")]
    public async Task LockAndUnlockAsyncPausesAndResumesAutoCloseTimerAndAllowsPickingWhileLocked()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Guid workspaceId = Guid.CreateVersion7();
        DateTimeOffset t0 = new(2026, 12, 1, 12, 0, 0, TimeSpan.Zero);
        FakeTimeProvider fakeTime = new(t0);
        InMemoryQueueStore queueStore = new();
        ViewerQueueService service = new(queueStore, timeProvider: fakeTime);

        WorkspaceViewerQueue draft = await service.CreateDraftAsync(new ViewerQueueDraft(
            workspaceId,
            "Locked Pick Queue",
            AutoCloseDurationSeconds: 120), ct);
        WorkspaceViewerQueue opened = await service.OpenAsync(workspaceId, draft.Id, cancellationToken: ct);
        _ = opened.ClosesAtUtc.Should().Be(t0.AddSeconds(120));

        _ = await service.JoinAsync(new ViewerQueueJoinRequest(workspaceId, draft.Id, "twitch", "u1", "Alice"), ct);
        _ = await service.JoinAsync(new ViewerQueueJoinRequest(workspaceId, draft.Id, "twitch", "u2", "Bob"), ct);

        fakeTime.Advance(TimeSpan.FromSeconds(45));
        WorkspaceViewerQueue locked = await service.LockAsync(workspaceId, draft.Id, ct);
        _ = locked.Status.Should().Be(EngagementInstanceStatus.Locked);
        _ = locked.ClosesAtUtc.Should().BeNull();
        _ = locked.PausedRemainingSeconds.Should().Be(75);

        // Joining is blocked while Locked, but PickNextAsync succeeds in FIFO order.
        ViewerQueueJoinResult joinWhileLocked = await service.JoinAsync(
            new ViewerQueueJoinRequest(workspaceId, draft.Id, "twitch", "u3", "Carol"), ct);
        _ = joinWhileLocked.Succeeded.Should().BeFalse();
        _ = joinWhileLocked.FailureReason.Should().Be("queue_not_open");

        ViewerQueuePickResult pickedWhileLocked = await service.PickNextAsync(workspaceId, draft.Id, 1, ct);
        _ = pickedWhileLocked.Succeeded.Should().BeTrue();
        _ = pickedWhileLocked.Picked.Should().ContainSingle(static e => e.DisplayName == "Alice" && e.Status == ViewerQueueEntryStatus.Picked);

        // Advance 10 minutes while locked; remaining 75s timer stays paused and resumes from unlock time.
        fakeTime.Advance(TimeSpan.FromMinutes(10));
        WorkspaceViewerQueue unlocked = await service.UnlockAsync(workspaceId, draft.Id, ct);
        _ = unlocked.Status.Should().Be(EngagementInstanceStatus.Open);
        _ = unlocked.PausedRemainingSeconds.Should().BeNull();
        _ = unlocked.ClosesAtUtc.Should().Be(fakeTime.GetUtcNow().AddSeconds(75));
    }

    #endregion

    #region BuildCloneDraftAsync

    /// <summary>
    /// Verifies that <see cref="ViewerQueueService.BuildCloneDraftAsync"/> returns an unsaved Draft DTO
    /// with copied settings, rules, and category binding, cleared entries and timers, suffixed title and unique slug,
    /// while performing ZERO database writes.
    /// </summary>
    [Fact]
    [Trait("Member", "BuildCloneDraftAsync")]
    public async Task BuildCloneDraftAsyncReturnsUnsavedDraftWithClearedEntriesAndTimersAndPerformsZeroWrites()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Guid workspaceId = Guid.CreateVersion7();
        FakeTimeProvider fakeTime = new(new DateTimeOffset(2026, 12, 1, 14, 0, 0, TimeSpan.Zero));
        InMemoryQueueStore queueStore = new();
        ViewerQueueService service = new(queueStore, timeProvider: fakeTime);

        EngagementEligibilityRules rules = new(
            AllowEveryone: false,
            RequireFollower: true,
            MinimumPointsBalance: 100,
            AllowedPlatformIds: ["twitch", "kick"]);

        WorkspaceViewerQueue source = await service.CreateDraftAsync(new ViewerQueueDraft(
            WorkspaceId: workspaceId,
            Title: "Mario Kart",
            Slug: "mario-kart",
            EligibilityRules: rules,
            MaxSize: 16,
            EntryCostPoints: 50,
            RefundOnLeave: true,
            RefundOnCancel: true,
            BoundGameCategory: "Mario Kart 8 Deluxe",
            BoundPlatformCategoryId: "999",
            AutoActivateOnCategoryMatch: true,
            PromoteToPrimaryOnAutoActivate: true,
            AutoCloseDurationSeconds: 600,
            WarningBeforeCloseSeconds: 60,
            AnnounceOnAutoClose: true), ct);

        _ = await service.OpenAsync(workspaceId, source.Id, cancellationToken: ct);
        int writesBeforeClone = queueStore.WriteCount;

        ViewerQueueDraft cloneDraft = await service.BuildCloneDraftAsync(workspaceId, source.Id, ct);

        _ = queueStore.WriteCount.Should().Be(writesBeforeClone);
        _ = cloneDraft.Status.Should().Be(EngagementInstanceStatus.Draft);
        _ = cloneDraft.IsPrimary.Should().BeFalse();
        _ = cloneDraft.Title.Should().Be("Mario Kart (Copy)");
        _ = cloneDraft.Slug.Should().Be("mario-kart-copy");
        _ = cloneDraft.Entries.Should().BeEmpty();
        _ = cloneDraft.ClosesAtUtc.Should().BeNull();
        _ = cloneDraft.PausedRemainingSeconds.Should().BeNull();
        _ = cloneDraft.CloseWarningSentAtUtc.Should().BeNull();
        _ = cloneDraft.MaxSize.Should().Be(16);
        _ = cloneDraft.EntryCostPoints.Should().Be(50);
        _ = cloneDraft.RefundOnLeave.Should().BeTrue();
        _ = cloneDraft.RefundOnCancel.Should().BeTrue();
        _ = cloneDraft.BoundGameCategory.Should().Be("Mario Kart 8 Deluxe");
        _ = cloneDraft.BoundPlatformCategoryId.Should().Be("999");
        _ = cloneDraft.AutoActivateOnCategoryMatch.Should().BeTrue();
        _ = cloneDraft.PromoteToPrimaryOnAutoActivate.Should().BeTrue();
        _ = cloneDraft.EligibilityRules.Should().BeEquivalentTo(rules);
    }

    #endregion

    #region JoinLeavePickClearRefunds

    /// <summary>
    /// Verifies eligibility evaluation (chat vs non-chat), canonical <c>ViewerProfileId</c> duplicate checks,
    /// <c>MaxSize</c>, atomic point charges, leave/clear refunds for waiting entrants only,
    /// and that picked entrants are never refunded.
    /// </summary>
    [Fact]
    [Trait("Member", "JoinAsync")]
    public async Task JoinLeavePickAndClearEnforcesCanonicalDuplicatesEligibilityPointsAndNeverRefundsPicked()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Guid workspaceId = Guid.CreateVersion7();
        DateTimeOffset t0 = new(2026, 12, 2, 10, 0, 0, TimeSpan.Zero);
        FakeTimeProvider fakeTime = new(t0);
        InMemoryQueueStore queueStore = new();
        InMemoryViewerProfileStore profileStore = new(fakeTime);
        InMemoryPermissionStore permissionStore = new();

        Guid linkedProfileId = Guid.CreateVersion7();
        profileStore.SeedCanonicalProfile(new WorkspaceViewerProfile
        {
            Id = linkedProfileId,
            WorkspaceId = workspaceId,
            LastKnownLogin = "linkeduser",
            LastKnownDisplayName = "LinkedUser",
            Points = 300,
            UpdatedAtUtc = t0,
            Identities =
            {
                new WorkspaceViewerIdentity { Id = Guid.CreateVersion7(), WorkspaceId = workspaceId, ViewerProfileId = linkedProfileId, PlatformId = "twitch", PlatformUserId = "tw-1", DisplayName = "LinkedUser", IsPrimary = true, LinkedAtUtc = t0 },
                new WorkspaceViewerIdentity { Id = Guid.CreateVersion7(), WorkspaceId = workspaceId, ViewerProfileId = linkedProfileId, PlatformId = "discord", PlatformUserId = "dc-1", DisplayName = "LinkedUser", IsPrimary = false, LinkedAtUtc = t0 },
            },
        });
        profileStore.SeedProfile(new ViewerLoyaltyProfile(Guid.CreateVersion7(), workspaceId, "twitch", "tw-2", "bob", "Bob", 200, 0, 0, t0));
        profileStore.SeedProfile(new ViewerLoyaltyProfile(Guid.CreateVersion7(), workspaceId, "twitch", "tw-3", "carol", "Carol", 200, 0, 0, t0));

        EngagementEligibilityEvaluator evaluator = new(permissionStore, viewerProfileStore: profileStore);
        ViewerQueueService service = new(
            queueStore,
            eligibilityEvaluator: evaluator,
            profileStore: profileStore,
            timeProvider: fakeTime);

        WorkspaceViewerQueue queue = await service.CreateDraftAsync(new ViewerQueueDraft(
            WorkspaceId: workspaceId,
            Title: "Paid Squads",
            MaxSize: 2,
            EntryCostPoints: 100,
            RefundOnLeave: true,
            RefundOnCancel: true,
            EligibilityRules: new EngagementEligibilityRules(
                AllowEveryone: true,
                MinimumPointsBalance: 150,
                AllowedPlatformIds: ["twitch"])), ct);
        _ = await service.OpenAsync(workspaceId, queue.Id, cancellationToken: ct);

        // Non-chat Discord join succeeds because canonical profile has linked "twitch" identity.
        ViewerQueueJoinResult linkedJoin = await service.JoinAsync(new ViewerQueueJoinRequest(
            workspaceId, queue.Id, "discord", "dc-1", "LinkedUser", IsNonChatChannel: true, ViewerProfileId: linkedProfileId), ct);
        _ = linkedJoin.Succeeded.Should().BeTrue();
        _ = (await profileStore.GetProfileAsync(workspaceId, "twitch", "tw-1", ct))!.Points.Should().Be(200);

        // Joining again via Twitch with the same canonical profile is blocked as duplicate!
        ViewerQueueJoinResult dupJoin = await service.JoinAsync(new ViewerQueueJoinRequest(
            workspaceId, queue.Id, "twitch", "tw-1", "LinkedUser"), ct);
        _ = dupJoin.Succeeded.Should().BeFalse();
        _ = dupJoin.FailureReason.Should().Be("already_in_queue");

        // Bob joins (fills MaxSize=2); Carol is rejected for queue_full.
        _ = (await service.JoinAsync(new ViewerQueueJoinRequest(workspaceId, queue.Id, "twitch", "tw-2", "Bob"), ct)).Succeeded.Should().BeTrue();
        ViewerQueueJoinResult fullJoin = await service.JoinAsync(new ViewerQueueJoinRequest(
            workspaceId, queue.Id, "twitch", "tw-3", "Carol"), ct);
        _ = fullJoin.Succeeded.Should().BeFalse();
        _ = fullJoin.FailureReason.Should().Be("queue_full");

        // LinkedUser is picked -> marked Picked, never refunded!
        ViewerQueuePickResult pick = await service.PickNextAsync(workspaceId, queue.Id, 1, ct);
        _ = pick.Picked.Should().ContainSingle(e => e.ViewerProfileId == linkedProfileId && e.Status == ViewerQueueEntryStatus.Picked);
        _ = (await profileStore.GetProfileAsync(workspaceId, "twitch", "tw-1", ct))!.Points.Should().Be(200);

        // Picked user attempting LeaveAsync fails and gets no refund.
        ViewerQueueLeaveResult pickedLeave = await service.LeaveAsync(workspaceId, queue.Id, "twitch", "tw-1", linkedProfileId, ct);
        _ = pickedLeave.Succeeded.Should().BeFalse();
        _ = (await profileStore.GetProfileAsync(workspaceId, "twitch", "tw-1", ct))!.Points.Should().Be(200);

        // Carol joins now that waiting count is 1 < MaxSize=2, then leaves voluntarily -> refunded 100 points once.
        _ = (await service.JoinAsync(new ViewerQueueJoinRequest(workspaceId, queue.Id, "twitch", "tw-3", "Carol"), ct)).Succeeded.Should().BeTrue();
        _ = (await profileStore.GetProfileAsync(workspaceId, "twitch", "tw-3", ct))!.Points.Should().Be(100);

        ViewerQueueLeaveResult carolLeave = await service.LeaveAsync(workspaceId, queue.Id, "twitch", "tw-3", cancellationToken: ct);
        _ = carolLeave.Succeeded.Should().BeTrue();
        _ = carolLeave.PointsRefunded.Should().BeTrue();
        _ = carolLeave.RefundedAmount.Should().Be(100);
        _ = (await profileStore.GetProfileAsync(workspaceId, "twitch", "tw-3", ct))!.Points.Should().Be(200);

        // ClearAsync cancels remaining Waiting Bob (refunds 100 -> 200) and never refunds Picked LinkedUser (stays 200).
        ViewerQueueClearResult clearResult = await service.ClearAsync(workspaceId, queue.Id, cancellationToken: ct);
        _ = clearResult.CanceledCount.Should().Be(1);
        _ = clearResult.RefundedCount.Should().Be(1);
        _ = clearResult.TotalPointsRefunded.Should().Be(100);
        _ = (await profileStore.GetProfileAsync(workspaceId, "twitch", "tw-2", ct))!.Points.Should().Be(200);
        _ = (await profileStore.GetProfileAsync(workspaceId, "twitch", "tw-1", ct))!.Points.Should().Be(200);
    }

    /// <summary>
    /// Verifies that when <see cref="WorkspaceViewerQueue.EntryCostPoints"/> is <c>0</c> with a
    /// <see cref="EngagementEligibilityRules.MinimumPointsBalance"/> gate, eligibility checks balance without deducting points.
    /// </summary>
    [Fact]
    [Trait("Member", "JoinAsync")]
    public async Task JoinAsyncWhenEntryCostIsZeroWithMinimumBalanceChecksBalanceWithoutDeductingPoints()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Guid workspaceId = Guid.CreateVersion7();
        DateTimeOffset t0 = new(2026, 12, 2, 11, 0, 0, TimeSpan.Zero);
        FakeTimeProvider fakeTime = new(t0);
        InMemoryQueueStore queueStore = new();
        InMemoryViewerProfileStore profileStore = new(fakeTime);
        profileStore.SeedProfile(new ViewerLoyaltyProfile(Guid.CreateVersion7(), workspaceId, "twitch", "u1", "rich", "Rich", 500, 0, 0, t0));
        profileStore.SeedProfile(new ViewerLoyaltyProfile(Guid.CreateVersion7(), workspaceId, "twitch", "u2", "poor", "Poor", 50, 0, 0, t0));

        EngagementEligibilityEvaluator evaluator = new(viewerProfileStore: profileStore);
        ViewerQueueService service = new(queueStore, eligibilityEvaluator: evaluator, profileStore: profileStore, timeProvider: fakeTime);

        WorkspaceViewerQueue queue = await service.CreateDraftAsync(new ViewerQueueDraft(
            workspaceId,
            "Balance Gate",
            EntryCostPoints: 0,
            EligibilityRules: new EngagementEligibilityRules(MinimumPointsBalance: 100)), ct);
        _ = await service.OpenAsync(workspaceId, queue.Id, cancellationToken: ct);

        ViewerQueueJoinResult poorJoin = await service.JoinAsync(new ViewerQueueJoinRequest(workspaceId, queue.Id, "twitch", "u2", "Poor"), ct);
        _ = poorJoin.Succeeded.Should().BeFalse();
        _ = poorJoin.FailureReason.Should().Be("insufficient_points_balance");

        ViewerQueueJoinResult richJoin = await service.JoinAsync(new ViewerQueueJoinRequest(workspaceId, queue.Id, "twitch", "u1", "Rich"), ct);
        _ = richJoin.Succeeded.Should().BeTrue();
        _ = richJoin.Entry!.PointsPaid.Should().Be(0);
        _ = (await profileStore.GetProfileAsync(workspaceId, "twitch", "u1", ct))!.Points.Should().Be(500);
    }

    #endregion

    #region ActiveEngagementAndAutoCloseAndCategoryWatcher

    /// <summary>
    /// Verifies that <see cref="ViewerQueueActiveEngagementContributor"/> blocks identity unlink while a viewer
    /// has a <see cref="ViewerQueueEntryStatus.Waiting"/> entry in an active queue and unblocks once picked or cleared.
    /// </summary>
    [Fact]
    [Trait("Member", "CheckActiveEngagementAsync")]
    public async Task ViewerQueueActiveEngagementContributorBlocksWhileWaitingAndUnblocksWhenPicked()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Guid workspaceId = Guid.CreateVersion7();
        Guid profileId = Guid.CreateVersion7();
        InMemoryQueueStore queueStore = new();
        ViewerQueueService service = new(queueStore);
        ViewerQueueActiveEngagementContributor contributor = new(queueStore);

        WorkspaceViewerQueue queue = await service.CreateDraftAsync(new ViewerQueueDraft(workspaceId, "Guard Queue"), ct);
        _ = await service.OpenAsync(workspaceId, queue.Id, cancellationToken: ct);
        _ = await service.JoinAsync(new ViewerQueueJoinRequest(workspaceId, queue.Id, "twitch", "u1", "Alice", ViewerProfileId: profileId), ct);

        ActiveEngagementCheckResult blocked = await contributor.CheckActiveEngagementAsync(workspaceId, profileId, "twitch", "u1", ct);
        _ = blocked.IsBlocked.Should().BeTrue();
        _ = blocked.BlockingFeature.Should().Be("viewer_queue");

        _ = await service.PickNextAsync(workspaceId, queue.Id, 1, ct);

        ActiveEngagementCheckResult unblocked = await contributor.CheckActiveEngagementAsync(workspaceId, profileId, "twitch", "u1", ct);
        _ = unblocked.IsBlocked.Should().BeFalse();
    }

    /// <summary>
    /// Verifies that <see cref="ViewerQueueAutoCloseParticipant"/> sends <see cref="WorkspaceViewerQueue.WarningBeforeCloseSeconds"/>
    /// once (persisting <see cref="WorkspaceViewerQueue.CloseWarningSentAtUtc"/>) and auto-closes expired queues
    /// scoped strictly to <see cref="EngagementEligibilityRules.AllowedPlatformIds"/>.
    /// </summary>
    [Fact]
    [Trait("Member", "ProcessTimersAsync")]
    public async Task ViewerQueueAutoCloseParticipantSendsSingleWarningAndAutoClosesExpiredQueueScopedToAllowedPlatforms()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Guid workspaceId = Guid.CreateVersion7();
        DateTimeOffset t0 = new(2026, 12, 2, 14, 0, 0, TimeSpan.Zero);
        FakeTimeProvider fakeTime = new(t0);
        InMemoryQueueStore queueStore = new();
        ViewerQueueService service = new(queueStore, timeProvider: fakeTime);
        RecordingOutboundChatDispatcher outbound = new();
        InMemoryWorkspaceStore workspaceStore = new();
        workspaceStore.Platforms[workspaceId] =
        [
            new WorkspacePlatform { Id = Guid.CreateVersion7(), WorkspaceId = workspaceId, PlatformId = "twitch", Role = PlatformRole.Primary, PlatformChannelId = "tw-chan" },
            new WorkspacePlatform { Id = Guid.CreateVersion7(), WorkspaceId = workspaceId, PlatformId = "kick", Role = PlatformRole.SimulcastPeer, PlatformChannelId = "kk-chan" },
        ];
        DefaultStreamStatusProvider statusProvider = new();
        statusProvider.SetPlatformStatus(workspaceId, "twitch", isLive: true);
        statusProvider.SetPlatformStatus(workspaceId, "kick", isLive: true);

        EngagementAnnouncementDispatcher announcer = new(outbound, workspaceStore, statusProvider);
        ViewerQueueAutoCloseParticipant participant = new(queueStore, service, announcer);

        WorkspaceViewerQueue queue = await service.CreateDraftAsync(new ViewerQueueDraft(
            workspaceId,
            "Timed Queue",
            EligibilityRules: new EngagementEligibilityRules(AllowedPlatformIds: ["twitch"]),
            AutoCloseDurationSeconds: 120,
            WarningBeforeCloseSeconds: 30,
            AnnounceOnAutoClose: true), ct);
        _ = await service.OpenAsync(workspaceId, queue.Id, cancellationToken: ct);

        // Before warning threshold: 0 actions.
        _ = (await participant.ProcessTimersAsync(t0.AddSeconds(60), ct)).Should().Be(0);

        // Inside 30s warning window: sends 1 warning scoped to twitch only.
        _ = (await participant.ProcessTimersAsync(t0.AddSeconds(95), ct)).Should().Be(1);
        _ = outbound.Messages.Should().ContainSingle(static m => m.PlatformId == "twitch" && m.Message.Contains("closing in", StringComparison.OrdinalIgnoreCase));

        // Second tick still before close: does NOT send duplicate warning.
        _ = (await participant.ProcessTimersAsync(t0.AddSeconds(105), ct)).Should().Be(0);
        _ = outbound.Messages.Should().ContainSingle();

        // At expiration: closes queue and announces closure on twitch only.
        _ = (await participant.ProcessTimersAsync(t0.AddSeconds(120), ct)).Should().Be(1);
        _ = (await service.GetByIdAsync(workspaceId, queue.Id, cancellationToken: ct))!.Status.Should().Be(EngagementInstanceStatus.Closed);
        _ = outbound.Messages.Should().HaveCount(2);
        _ = outbound.Messages[1].PlatformId.Should().Be("twitch");
        _ = outbound.Messages[1].Message.Should().Contain("closed");
    }

    /// <summary>
    /// Verifies that <see cref="ViewerQueueCategoryWatcherHostedService"/> auto-opens and optionally promotes
    /// category-bound draft queues on <c>channel.update</c> <see cref="NormalizedPlatformEvent"/>
    /// and <see cref="StreamLifecycleChangedEvent"/> (<c>IsOnline == true</c>).
    /// </summary>
    [Fact]
    [Trait("Member", "StartAsync")]
    public async Task ViewerQueueCategoryWatcherHostedServiceAutoOpensAndPromotesMatchingQueuesOnChannelUpdateAndStreamOnline()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Guid workspaceId = Guid.CreateVersion7();
        DateTimeOffset t0 = new(2026, 12, 2, 16, 0, 0, TimeSpan.Zero);
        FakeTimeProvider fakeTime = new(t0);
        using InMemoryEventBus eventBus = new(NullLogger<InMemoryEventBus>.Instance);
        InMemoryQueueStore queueStore = new();
        ViewerQueueService service = new(queueStore, eventBus: eventBus, timeProvider: fakeTime);

        WorkspaceViewerQueue byName = await service.CreateDraftAsync(new ViewerQueueDraft(
            workspaceId,
            "MK8 Queue",
            BoundGameCategory: "Mario Kart 8 Deluxe",
            AutoActivateOnCategoryMatch: true,
            PromoteToPrimaryOnAutoActivate: true), ct);

        WorkspaceViewerQueue byCatId = await service.CreateDraftAsync(new ViewerQueueDraft(
            workspaceId,
            "Valorant Queue",
            BoundPlatformCategoryId: "516575",
            AutoActivateOnCategoryMatch: true,
            PromoteToPrimaryOnAutoActivate: false), ct);

        using ViewerQueueCategoryWatcherHostedService watcher = new(eventBus, queueStore, service);

        TaskCompletionSource openedTwoTcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
        int openedCount = 0;
        using IDisposable sub = eventBus.Subscribe<ViewerQueueUpdatedEvent>((evt, cancellationToken) =>
        {
            if (evt.EventType == "Opened" && Interlocked.Increment(ref openedCount) >= 2)
            {
                _ = openedTwoTcs.TrySetResult();
            }

            return ValueTask.CompletedTask;
        });

        await watcher.StartAsync(ct);
        try
        {
            await eventBus.PublishAsync(new NormalizedPlatformEvent(
                workspaceId,
                "twitch",
                PlatformEventOrigin.Primary,
                "chan-1",
                "streamer",
                "msg-1",
                "channel.update",
                Metadata: new Dictionary<string, string> { ["categoryName"] = "mario kart 8 deluxe" }), ct);

            await eventBus.PublishAsync(new StreamLifecycleChangedEvent(
                workspaceId,
                "twitch",
                PlatformEventOrigin.Primary,
                "chan-1",
                IsOnline: true,
                CategoryId: "516575",
                CategoryName: "VALORANT"), ct);

            await openedTwoTcs.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);

            WorkspaceViewerQueue? reloadedByName = await service.GetByIdAsync(workspaceId, byName.Id, cancellationToken: ct);
            WorkspaceViewerQueue? reloadedByCatId = await service.GetByIdAsync(workspaceId, byCatId.Id, cancellationToken: ct);

            _ = reloadedByName!.Status.Should().Be(EngagementInstanceStatus.Open);
            _ = reloadedByName.IsPrimary.Should().BeTrue();
            _ = reloadedByCatId!.Status.Should().Be(EngagementInstanceStatus.Open);
        }
        finally
        {
            await watcher.StopAsync(ct);
        }
    }

    #endregion

    #region QueuesPluginAndCommands

    /// <summary>
    /// Verifies <see cref="QueuesPlugin"/> permissions (<c>ui.queues.view</c>, <c>ui.queues.manage</c>),
    /// localization catalog (<c>locales/en-US/queues.json</c>), and all <c>!queue</c> sub-commands
    /// targeting both explicit slugs and the active <c>IsPrimary</c> queue.
    /// </summary>
    [Fact]
    [Trait("Member", "ExecuteAsync")]
    public async Task QueuesPluginCommandsAndPermissionsSupportSlugAndPrimaryRoutingAndGating()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        DateTimeOffset t0 = new(2026, 12, 4, 14, 0, 0, TimeSpan.Zero);
        FakeTimeProvider fakeTime = new(t0);
        InMemoryQueueStore queueStore = new();
        ViewerQueueService service = new(queueStore, timeProvider: fakeTime);

        await using CommandTestHarness.DispatcherTestRig rig = CommandTestHarness.CreateRig();
        rig.PermissionStore.Grants.Add(new PermissionGrant
        {
            Id = Guid.NewGuid(),
            GroupId = rig.ModeratorGroupId,
            PermissionKey = QueuesPlugin.UiQueuesManagePermissionKey,
            State = PermissionState.Allow,
        });

        ServiceCollection pluginServices = new();
        _ = pluginServices.AddSingleton<IBuiltInCommandRegistry>(rig.BuiltInRegistry);
        _ = pluginServices.AddSingleton<IPermissionRegistry>(rig.PermissionRegistry);
        _ = pluginServices.AddSingleton<IViewerQueueService>(service);
        _ = pluginServices.AddSingleton(new QueueCommandHandler(service, identityService: null, scopeFactory: null, permissionService: rig.PermissionService, localizer: rig.Localizer));
        using ServiceProvider pluginProvider = pluginServices.BuildServiceProvider();

        QueuesPlugin plugin = new();
        await plugin.InitializeAsync(new TestPluginContext(pluginProvider), ct);
        await plugin.InitializeAsync(new TestPluginContext(pluginProvider), ct);

        _ = rig.PermissionRegistry.GetByKey(QueuesPlugin.UiQueuesViewPermissionKey).Should().NotBeNull();
        _ = rig.PermissionRegistry.GetByKey(QueuesPlugin.UiQueuesManagePermissionKey).Should().NotBeNull();
        _ = rig.BuiltInRegistry.ResolveByCommandId("bot.queue").Should().NotBeNull();

        WorkspaceViewerQueue squad = await service.CreateDraftAsync(new ViewerQueueDraft(CommandTestHarness.DefaultWorkspaceId, "Squad Games", "squad"), ct);

        // Viewer cannot open queue.
        CommandDispatchResult viewerOpen = await rig.Dispatcher.DispatchAsync(
            CommandTestHarness.CreateChatCommand("queue", ["squad", "open"], userId: "v1", username: "viewer1", displayName: "Viewer1"),
            ct);
        _ = viewerOpen.Status.Should().Be(CommandDispatchStatus.PermissionDenied);

        // Moderator opens by slug (!queue squad open).
        CommandDispatchResult modOpen = await rig.Dispatcher.DispatchAsync(
            CommandTestHarness.CreateChatCommand("queue", ["squad", "open"], userId: "m1", username: "mod1", displayName: "Mod1", designations: PlatformUserDesignations.Moderator),
            ct);
        _ = modOpen.Executed.Should().BeTrue();
        _ = (await service.GetByIdAsync(CommandTestHarness.DefaultWorkspaceId, squad.Id, cancellationToken: ct))!.IsPrimary.Should().BeTrue();

        // Bare !queue reports primary status; !queue join / position / list / pick / lock / unlock / leave / clear / close work.
        _ = (await rig.Dispatcher.DispatchAsync(CommandTestHarness.CreateChatCommand("queue", userId: "v1", username: "viewer1", displayName: "Viewer1"), ct)).Executed.Should().BeTrue();
        _ = rig.OutboundDispatcher.Messages[^1].Message.Should().Contain("Squad Games");

        _ = (await rig.Dispatcher.DispatchAsync(CommandTestHarness.CreateChatCommand("queue", ["join", "ready"], userId: "v1", username: "viewer1", displayName: "Viewer1"), ct)).Executed.Should().BeTrue();
        _ = rig.OutboundDispatcher.Messages[^1].Message.Should().Contain("#1");

        _ = (await rig.Dispatcher.DispatchAsync(CommandTestHarness.CreateChatCommand("queue", ["join"], userId: "v2", username: "viewer2", displayName: "Viewer2"), ct)).Executed.Should().BeTrue();
        _ = (await rig.Dispatcher.DispatchAsync(CommandTestHarness.CreateChatCommand("queue", ["position"], userId: "v2", username: "viewer2", displayName: "Viewer2"), ct)).Executed.Should().BeTrue();
        _ = rig.OutboundDispatcher.Messages[^1].Message.Should().Contain("#2 of 2");

        _ = (await rig.Dispatcher.DispatchAsync(CommandTestHarness.CreateChatCommand("queue", ["list"], userId: "v1", username: "viewer1", displayName: "Viewer1"), ct)).Executed.Should().BeTrue();
        _ = rig.OutboundDispatcher.Messages[^1].Message.Should().Contain("1. Viewer1").And.Contain("2. Viewer2");

        _ = (await rig.Dispatcher.DispatchAsync(CommandTestHarness.CreateChatCommand("queue", ["lock"], userId: "m1", username: "mod1", displayName: "Mod1", designations: PlatformUserDesignations.Moderator), ct)).Executed.Should().BeTrue();
        _ = (await rig.Dispatcher.DispatchAsync(CommandTestHarness.CreateChatCommand("queue", ["next", "1"], userId: "m1", username: "mod1", displayName: "Mod1", designations: PlatformUserDesignations.Moderator), ct)).Executed.Should().BeTrue();
        _ = rig.OutboundDispatcher.Messages[^1].Message.Should().Contain("Viewer1");

        _ = (await rig.Dispatcher.DispatchAsync(CommandTestHarness.CreateChatCommand("queue", ["unlock"], userId: "m1", username: "mod1", displayName: "Mod1", designations: PlatformUserDesignations.Moderator), ct)).Executed.Should().BeTrue();
        _ = (await rig.Dispatcher.DispatchAsync(CommandTestHarness.CreateChatCommand("queue", ["leave"], userId: "v2", username: "viewer2", displayName: "Viewer2"), ct)).Executed.Should().BeTrue();
        _ = (await rig.Dispatcher.DispatchAsync(CommandTestHarness.CreateChatCommand("queue", ["clear"], userId: "m1", username: "mod1", displayName: "Mod1", designations: PlatformUserDesignations.Moderator), ct)).Executed.Should().BeTrue();
        _ = (await rig.Dispatcher.DispatchAsync(CommandTestHarness.CreateChatCommand("queue", ["close"], userId: "m1", username: "mod1", displayName: "Mod1", designations: PlatformUserDesignations.Moderator), ct)).Executed.Should().BeTrue();
        _ = (await service.GetByIdAsync(CommandTestHarness.DefaultWorkspaceId, squad.Id, cancellationToken: ct))!.Status.Should().Be(EngagementInstanceStatus.Closed);

        await plugin.ShutdownAsync(ct);
    }

    /// <summary>
    /// Verifies that <see cref="StreamActionsLocalizer"/> loads <c>locales/en-US/queues.json</c>.
    /// </summary>
    [Fact]
    [Trait("Member", "GetResponseTemplateAsync")]
    public async Task StreamActionsLocalizerLoadsEnUsQueuesCatalog()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        ServiceCollection services = new();
        _ = services.AddHybridCache();
        using ServiceProvider cacheProvider = services.BuildServiceProvider();
        HybridCache cache = cacheProvider.GetRequiredService<HybridCache>();

        string localesDir = Path.Combine(AppContext.BaseDirectory, "locales");
        StreamActionsLocalizer localizer = new(
            cache,
            Options.Create(new LocalizationOptions { LocalesDirectory = localesDir }),
            NullLogger<StreamActionsLocalizer>.Instance);

        Guid workspaceId = Guid.CreateVersion7();
        _ = (await localizer.GetResponseTemplateAsync(workspaceId, "queues", "queueOpened", cancellationToken: ct)).Should().NotBeNullOrWhiteSpace();
        _ = (await localizer.ResolveCommandIdAsync(workspaceId, "queue", cancellationToken: ct)).Should().Be("bot.queue");
    }

    #endregion

    #region AddStreamActionsCore

    /// <summary>
    /// Verifies that <see cref="ServiceCollectionExtensions.AddStreamActionsCore"/> and <see cref="CorePluginStartup"/>
    /// register viewer queue services, contributors, participants, hosted watchers, and <see cref="QueuesPlugin"/>
    /// without captive dependencies.
    /// </summary>
    [Fact]
    [Trait("Member", "AddStreamActionsCore")]
    public void AddStreamActionsCoreRegistersQueueServicesContributorsAndPlugin()
    {
        IConfiguration configuration = new ConfigurationBuilder().Build();
        ServiceCollection services = new();
        _ = services.AddLogging();
        _ = services.AddStreamActionsCore(configuration);
        new CorePluginStartup().ConfigureServices(services, new PluginHostEnvironment("StreamActions.Core", new DefaultNodeTopology(new NodeBootstrapOptions())));

        using ServiceProvider provider = services.BuildServiceProvider(new ServiceProviderOptions
        {
            ValidateScopes = true,
            ValidateOnBuild = false,
        });

        _ = provider.GetRequiredService<IViewerQueueService>().Should().BeOfType<ViewerQueueService>();
        _ = provider.GetServices<IActiveEngagementContributor>().OfType<ViewerQueueActiveEngagementContributor>().Should().ContainSingle();
        _ = provider.GetServices<IEngagementAutoCloseParticipant>().OfType<ViewerQueueAutoCloseParticipant>().Should().ContainSingle();
        _ = provider.GetServices<IHostedService>().OfType<ViewerQueueCategoryWatcherHostedService>().Should().ContainSingle();
        _ = provider.GetServices<IPlugin>().OfType<QueuesPlugin>().Should().ContainSingle();
    }

    #endregion

    /// <summary>
    /// In-memory <see cref="IViewerQueueStore"/> test double tracking write count for zero-write clone verification.
    /// </summary>
    private sealed class InMemoryQueueStore : IViewerQueueStore
    {
        /// <summary>
        /// Stored queues keyed by identifier.
        /// </summary>
        private readonly Dictionary<Guid, WorkspaceViewerQueue> _queues = [];

        /// <summary>
        /// Gets the total number of mutating persistence calls observed.
        /// </summary>
        public int WriteCount { get; private set; }

        /// <inheritdoc/>
        public ValueTask<WorkspaceViewerQueue?> GetByIdAsync(Guid workspaceId, Guid queueId, bool includeEntries = true, CancellationToken cancellationToken = default)
        {
            WorkspaceViewerQueue? q = this._queues.Values.FirstOrDefault(x => x.WorkspaceId == workspaceId && x.Id == queueId);
            return ValueTask.FromResult(q is null ? null : CloneQueue(q, includeEntries));
        }

        /// <inheritdoc/>
        public ValueTask<WorkspaceViewerQueue?> GetBySlugAsync(Guid workspaceId, string slug, bool includeEntries = true, CancellationToken cancellationToken = default)
        {
            string normalized = EngagementSlugHelper.NormalizeSlug(slug, "queue");
            WorkspaceViewerQueue? q = this._queues.Values.FirstOrDefault(x => x.WorkspaceId == workspaceId && string.Equals(x.Slug, normalized, StringComparison.OrdinalIgnoreCase));
            return ValueTask.FromResult(q is null ? null : CloneQueue(q, includeEntries));
        }

        /// <inheritdoc/>
        public ValueTask<WorkspaceViewerQueue?> GetPrimaryActiveAsync(Guid workspaceId, bool includeEntries = true, CancellationToken cancellationToken = default)
        {
            WorkspaceViewerQueue? q = this._queues.Values.FirstOrDefault(x =>
                x.WorkspaceId == workspaceId
                && x.IsPrimary
                && (x.Status is EngagementInstanceStatus.Open or EngagementInstanceStatus.Locked));
            return ValueTask.FromResult(q is null ? null : CloneQueue(q, includeEntries));
        }

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<WorkspaceViewerQueue>> ListByWorkspaceAsync(Guid workspaceId, bool includeClosed = true, bool includeEntries = true, CancellationToken cancellationToken = default)
        {
            IReadOnlyList<WorkspaceViewerQueue> result = [.. this._queues.Values
                .Where(x => x.WorkspaceId == workspaceId && (includeClosed || x.Status != EngagementInstanceStatus.Closed))
                .Select(x => CloneQueue(x, includeEntries))];
            return ValueTask.FromResult(result);
        }

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<string>> GetExistingSlugsAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<string>>([.. this._queues.Values.Where(x => x.WorkspaceId == workspaceId).Select(static x => x.Slug)]);

        /// <inheritdoc/>
        public ValueTask<int> CountActiveAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._queues.Values.Count(x =>
                x.WorkspaceId == workspaceId && (x.Status is EngagementInstanceStatus.Open or EngagementInstanceStatus.Locked)));

        /// <inheritdoc/>
        public ValueTask<WorkspaceViewerQueue> UpsertQueueAsync(WorkspaceViewerQueue queue, CancellationToken cancellationToken = default)
        {
            this.WriteCount++;
            if (queue.IsPrimary && (queue.Status is EngagementInstanceStatus.Open or EngagementInstanceStatus.Locked))
            {
                foreach (WorkspaceViewerQueue other in this._queues.Values.Where(x => x.WorkspaceId == queue.WorkspaceId && x.Id != queue.Id))
                {
                    other.IsPrimary = false;
                }
            }

            WorkspaceViewerQueue stored = CloneQueue(queue, includeEntries: false);
            if (this._queues.TryGetValue(queue.Id, out WorkspaceViewerQueue? existing))
            {
                foreach (WorkspaceViewerQueueEntry existingEntry in existing.Entries)
                {
                    stored.Entries.Add(CloneEntry(existingEntry));
                }
            }

            this._queues[queue.Id] = stored;
            return ValueTask.FromResult(CloneQueue(stored, includeEntries: true));
        }

        /// <inheritdoc/>
        public ValueTask<WorkspaceViewerQueue?> SetPrimaryAsync(Guid workspaceId, Guid queueId, DateTimeOffset updatedAtUtc, CancellationToken cancellationToken = default)
        {
            this.WriteCount++;
            if (!this._queues.TryGetValue(queueId, out WorkspaceViewerQueue? target) || target.WorkspaceId != workspaceId)
            {
                return ValueTask.FromResult<WorkspaceViewerQueue?>(null);
            }

            foreach (WorkspaceViewerQueue other in this._queues.Values.Where(x => x.WorkspaceId == workspaceId && x.Id != queueId))
            {
                other.IsPrimary = false;
            }

            target.IsPrimary = true;
            target.UpdatedAtUtc = updatedAtUtc;
            return ValueTask.FromResult<WorkspaceViewerQueue?>(CloneQueue(target, includeEntries: true));
        }

        /// <inheritdoc/>
        public ValueTask<WorkspaceViewerQueueEntry> AddEntryAsync(WorkspaceViewerQueueEntry entry, CancellationToken cancellationToken = default)
        {
            this.WriteCount++;
            WorkspaceViewerQueue queue = this._queues[entry.QueueId];
            WorkspaceViewerQueueEntry clone = CloneEntry(entry);
            queue.Entries.Add(clone);
            return ValueTask.FromResult(CloneEntry(clone));
        }

        /// <inheritdoc/>
        public ValueTask<WorkspaceViewerQueueEntry> UpdateEntryAsync(WorkspaceViewerQueueEntry entry, CancellationToken cancellationToken = default)
        {
            this.WriteCount++;
            WorkspaceViewerQueue queue = this._queues[entry.QueueId];
            WorkspaceViewerQueueEntry existing = queue.Entries.First(e => e.Id == entry.Id);
            CopyEntry(entry, existing);
            return ValueTask.FromResult(CloneEntry(existing));
        }

        /// <inheritdoc/>
        public ValueTask UpdateEntriesAsync(IReadOnlyList<WorkspaceViewerQueueEntry> entries, CancellationToken cancellationToken = default)
        {
            this.WriteCount++;
            foreach (WorkspaceViewerQueueEntry entry in entries)
            {
                WorkspaceViewerQueue queue = this._queues[entry.QueueId];
                WorkspaceViewerQueueEntry existing = queue.Entries.First(e => e.Id == entry.Id);
                CopyEntry(entry, existing);
            }

            return ValueTask.CompletedTask;
        }

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<WorkspaceViewerQueue>> GetOpenQueuesWithDueTimersAsync(DateTimeOffset utcNow, CancellationToken cancellationToken = default)
        {
            IReadOnlyList<WorkspaceViewerQueue> result = [.. this._queues.Values
                .Where(x => x.Status == EngagementInstanceStatus.Open
                    && x.ClosesAtUtc.HasValue
                    && (x.ClosesAtUtc.Value <= utcNow
                        || (x.WarningBeforeCloseSeconds is > 0
                            && !x.CloseWarningSentAtUtc.HasValue
                            && (x.ClosesAtUtc.Value - utcNow) <= TimeSpan.FromSeconds(x.WarningBeforeCloseSeconds.Value))))
                .Select(x => CloneQueue(x, includeEntries: false))];
            return ValueTask.FromResult(result);
        }

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<WorkspaceViewerQueue>> GetAutoActivateCandidatesAsync(Guid workspaceId, CancellationToken cancellationToken = default)
        {
            IReadOnlyList<WorkspaceViewerQueue> result = [.. this._queues.Values
                .Where(x => x.WorkspaceId == workspaceId && x.Status == EngagementInstanceStatus.Draft && x.AutoActivateOnCategoryMatch)
                .Select(x => CloneQueue(x, includeEntries: false))];
            return ValueTask.FromResult(result);
        }

        /// <inheritdoc/>
        public ValueTask<bool> HasActiveWaitingEntryAsync(Guid workspaceId, Guid viewerProfileId, string? platformId = null, string? platformUserId = null, CancellationToken cancellationToken = default)
        {
            bool found = this._queues.Values
                .Where(q => q.WorkspaceId == workspaceId && (q.Status is EngagementInstanceStatus.Open or EngagementInstanceStatus.Locked))
                .SelectMany(static q => q.Entries)
                .Any(e => e.Status == ViewerQueueEntryStatus.Waiting
                    && ((viewerProfileId != Guid.Empty && e.ViewerProfileId == viewerProfileId)
                        || (!string.IsNullOrWhiteSpace(platformId)
                            && !string.IsNullOrWhiteSpace(platformUserId)
                            && string.Equals(e.PlatformId, platformId, StringComparison.OrdinalIgnoreCase)
                            && string.Equals(e.PlatformUserId, platformUserId, StringComparison.OrdinalIgnoreCase))));
            return ValueTask.FromResult(found);
        }

        /// <summary>
        /// Clones a queue entity.
        /// </summary>
        private static WorkspaceViewerQueue CloneQueue(WorkspaceViewerQueue source, bool includeEntries)
        {
            WorkspaceViewerQueue clone = new()
            {
                Id = source.Id,
                WorkspaceId = source.WorkspaceId,
                Title = source.Title,
                Slug = source.Slug,
                IsPrimary = source.IsPrimary,
                Status = source.Status,
                EligibilityRulesJson = source.EligibilityRulesJson,
                MaxSize = source.MaxSize,
                EntryCostPoints = source.EntryCostPoints,
                RefundOnLeave = source.RefundOnLeave,
                RefundOnCancel = source.RefundOnCancel,
                BoundGameCategory = source.BoundGameCategory,
                NormalizedBoundGameCategory = source.NormalizedBoundGameCategory,
                BoundPlatformCategoryId = source.BoundPlatformCategoryId,
                AutoActivateOnCategoryMatch = source.AutoActivateOnCategoryMatch,
                PromoteToPrimaryOnAutoActivate = source.PromoteToPrimaryOnAutoActivate,
                AutoCloseDurationSeconds = source.AutoCloseDurationSeconds,
                ClosesAtUtc = source.ClosesAtUtc,
                PausedRemainingSeconds = source.PausedRemainingSeconds,
                WarningBeforeCloseSeconds = source.WarningBeforeCloseSeconds,
                CloseWarningSentAtUtc = source.CloseWarningSentAtUtc,
                AnnounceOnAutoClose = source.AnnounceOnAutoClose,
                CreatedAtUtc = source.CreatedAtUtc,
                UpdatedAtUtc = source.UpdatedAtUtc,
                ClosedAtUtc = source.ClosedAtUtc,
            };

            if (includeEntries)
            {
                foreach (WorkspaceViewerQueueEntry entry in source.Entries.OrderBy(static e => e.Position))
                {
                    clone.Entries.Add(CloneEntry(entry));
                }
            }

            return clone;
        }

        /// <summary>
        /// Clones a queue entry entity.
        /// </summary>
        private static WorkspaceViewerQueueEntry CloneEntry(WorkspaceViewerQueueEntry e) => new()
        {
            Id = e.Id,
            WorkspaceId = e.WorkspaceId,
            QueueId = e.QueueId,
            ViewerProfileId = e.ViewerProfileId,
            PlatformId = e.PlatformId,
            PlatformUserId = e.PlatformUserId,
            DisplayName = e.DisplayName,
            Note = e.Note,
            Status = e.Status,
            Position = e.Position,
            PointsPaid = e.PointsPaid,
            PointsRefunded = e.PointsRefunded,
            JoinedAtUtc = e.JoinedAtUtc,
            PickedAtUtc = e.PickedAtUtc,
            UpdatedAtUtc = e.UpdatedAtUtc,
        };

        /// <summary>
        /// Copies mutable entry fields.
        /// </summary>
        private static void CopyEntry(WorkspaceViewerQueueEntry source, WorkspaceViewerQueueEntry target)
        {
            target.Status = source.Status;
            target.PointsRefunded = source.PointsRefunded;
            target.PickedAtUtc = source.PickedAtUtc;
            target.UpdatedAtUtc = source.UpdatedAtUtc;
        }
    }

    /// <summary>
    /// In-memory <see cref="IEngagementSettingsStore"/> test double.
    /// </summary>
    /// <param name="initial">Initial settings snapshot.</param>
    private sealed class InMemoryEngagementSettingsStore(WorkspaceEngagementSettings initial) : IEngagementSettingsStore
    {
        /// <summary>
        /// Persisted settings value.
        /// </summary>
        private WorkspaceEngagementSettings _settings = initial;

        /// <inheritdoc/>
        public ValueTask<WorkspaceEngagementSettings?> GetAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<WorkspaceEngagementSettings?>(this._settings.WorkspaceId == workspaceId ? this._settings : null);

        /// <inheritdoc/>
        public ValueTask<WorkspaceEngagementSettings> GetOrDefaultAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._settings.WorkspaceId == workspaceId ? this._settings : new WorkspaceEngagementSettings { WorkspaceId = workspaceId });

        /// <inheritdoc/>
        public ValueTask<WorkspaceEngagementSettings> UpsertAsync(WorkspaceEngagementSettings settings, CancellationToken cancellationToken = default)
        {
            this._settings = settings;
            return ValueTask.FromResult(settings);
        }
    }

    /// <summary>
    /// In-memory <see cref="IViewerProfileStore"/> test double supporting canonical profiles, point spending, and refunds.
    /// </summary>
    /// <param name="timeProvider">The time provider.</param>
    [SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase", Justification = "Platform and user keys are normalized to lowercase invariant in tests.")]
    private sealed class InMemoryViewerProfileStore(TimeProvider timeProvider) : IViewerProfileStore
    {
        /// <summary>
        /// Canonical profiles keyed by profile ID.
        /// </summary>
        private readonly Dictionary<Guid, WorkspaceViewerProfile> _profiles = [];

        /// <summary>
        /// Identity lookup keyed by <c>(WorkspaceId, PlatformId, PlatformUserId)</c>.
        /// </summary>
        private readonly Dictionary<(Guid, string, string), Guid> _identityMap = [];

        /// <summary>
        /// Seeds a canonical profile with linked identities.
        /// </summary>
        public void SeedCanonicalProfile(WorkspaceViewerProfile profile)
        {
            this._profiles[profile.Id] = profile;
            foreach (WorkspaceViewerIdentity identity in profile.Identities)
            {
                this._identityMap[(profile.WorkspaceId, identity.PlatformId.ToLowerInvariant(), identity.PlatformUserId.ToLowerInvariant())] = profile.Id;
            }
        }

        /// <summary>
        /// Seeds a single-platform viewer profile.
        /// </summary>
        public void SeedProfile(ViewerLoyaltyProfile loyalty)
        {
            WorkspaceViewerProfile profile = new()
            {
                Id = loyalty.Id,
                WorkspaceId = loyalty.WorkspaceId,
                LastKnownLogin = loyalty.LastKnownLogin,
                LastKnownDisplayName = loyalty.LastKnownDisplayName,
                Points = loyalty.Points,
                UpdatedAtUtc = loyalty.UpdatedAtUtc,
                Identities =
                {
                    new WorkspaceViewerIdentity
                    {
                        Id = Guid.CreateVersion7(),
                        WorkspaceId = loyalty.WorkspaceId,
                        ViewerProfileId = loyalty.Id,
                        PlatformId = loyalty.PlatformId.ToLowerInvariant(),
                        PlatformUserId = loyalty.PlatformUserId.ToLowerInvariant(),
                        DisplayName = loyalty.LastKnownDisplayName,
                        IsPrimary = true,
                        LinkedAtUtc = loyalty.UpdatedAtUtc,
                    },
                },
            };
            this.SeedCanonicalProfile(profile);
        }

        /// <inheritdoc/>
        public ValueTask<ViewerLoyaltyProfile?> GetProfileAsync(Guid workspaceId, string platformId, string platformUserId, CancellationToken cancellationToken = default) => !this._identityMap.TryGetValue((workspaceId, platformId.ToLowerInvariant(), platformUserId.ToLowerInvariant()), out Guid id)
                || !this._profiles.TryGetValue(id, out WorkspaceViewerProfile? p)
                ? ValueTask.FromResult<ViewerLoyaltyProfile?>(null)
                : ValueTask.FromResult<ViewerLoyaltyProfile?>(new ViewerLoyaltyProfile(
                p.Id, p.WorkspaceId, platformId, platformUserId, p.LastKnownLogin, p.LastKnownDisplayName, p.Points, p.WatchTimeSeconds, p.ChatXp, p.UpdatedAtUtc));

        /// <inheritdoc/>
        public ValueTask<ViewerLoyaltyProfile?> GetProfileByLoginAsync(Guid workspaceId, string platformId, string login, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<ViewerLoyaltyProfile?>(null);

        /// <inheritdoc/>
        public ValueTask<ViewerLoyaltyProfile> GetOrCreateProfileAsync(Guid workspaceId, string platformId, string platformUserId, string login, string displayName, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<ViewerLoyaltyProfile>> GetTopByPointsAsync(Guid workspaceId, int count = 10, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<ViewerLoyaltyProfile>>([]);

        /// <inheritdoc/>
        public ValueTask<ViewerLoyaltyProfile> AdjustPointsAsync(Guid workspaceId, string platformId, string platformUserId, long delta, CancellationToken cancellationToken = default)
        {
            Guid id = this._identityMap[(workspaceId, platformId.ToLowerInvariant(), platformUserId.ToLowerInvariant())];
            WorkspaceViewerProfile p = this._profiles[id];
            p.Points += delta;
            p.UpdatedAtUtc = timeProvider.GetUtcNow();
            return ValueTask.FromResult(new ViewerLoyaltyProfile(p.Id, p.WorkspaceId, platformId, platformUserId, p.LastKnownLogin, p.LastKnownDisplayName, p.Points, p.WatchTimeSeconds, p.ChatXp, p.UpdatedAtUtc));
        }

        /// <inheritdoc/>
        public ValueTask<bool> TrySpendPointsAsync(Guid workspaceId, string platformId, string platformUserId, long cost, CancellationToken cancellationToken = default)
        {
            if (!this._identityMap.TryGetValue((workspaceId, platformId.ToLowerInvariant(), platformUserId.ToLowerInvariant()), out Guid id))
            {
                return ValueTask.FromResult(false);
            }

            WorkspaceViewerProfile p = this._profiles[id];
            if (p.Points < cost)
            {
                return ValueTask.FromResult(false);
            }

            p.Points -= cost;
            p.UpdatedAtUtc = timeProvider.GetUtcNow();
            return ValueTask.FromResult(true);
        }

        /// <inheritdoc/>
        public ValueTask AddWatchTimeAndXpAsync(Guid workspaceId, string platformId, string platformUserId, long watchTimeSecondsDelta, long chatXpDelta, CancellationToken cancellationToken = default) =>
            ValueTask.CompletedTask;

        /// <inheritdoc/>
        public ValueTask FlushIdentityUpdatesAsync(IReadOnlyList<ViewerIdentityFlushItem> items, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc/>
        public ValueTask FlushTelemetryDeltasAsync(IReadOnlyList<ViewerTelemetryFlushItem> items, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc/>
        public ValueTask<FollowRecordResult> RecordFollowAsync(Guid workspaceId, string platformId, string platformUserId, string? login, string? displayName, DateTimeOffset followedAtUtc, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<bool> HasEverFollowedAsync(Guid workspaceId, string platformId, string platformUserId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(false);

        /// <inheritdoc/>
        public ValueTask<ViewerLoyaltyProfile> SetPointsAsync(Guid workspaceId, string platformId, string platformUserId, long points, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<PointTransferResult> TryTransferPointsAsync(Guid workspaceId, string platformId, string fromPlatformUserId, string toPlatformUserId, long amount, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<PointTransferResult> TryTransferPointsAsync(Guid workspaceId, string fromPlatformId, string fromPlatformUserId, string toPlatformId, string toPlatformUserId, long amount, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<Guid?> ResolveProfileIdAsync(Guid workspaceId, string platformId, string platformUserId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._identityMap.TryGetValue((workspaceId, platformId.ToLowerInvariant(), platformUserId.ToLowerInvariant()), out Guid id) ? (Guid?)id : null);

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<WorkspaceViewerIdentity>> GetIdentitiesAsync(Guid workspaceId, Guid viewerProfileId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<WorkspaceViewerIdentity>>(this._profiles.TryGetValue(viewerProfileId, out WorkspaceViewerProfile? p) ? [.. p.Identities] : []);

        /// <inheritdoc/>
        public ValueTask<WorkspaceViewerProfile?> GetCanonicalProfileAsync(Guid workspaceId, Guid viewerProfileId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._profiles.GetValueOrDefault(viewerProfileId));

        /// <inheritdoc/>
        public ValueTask<ViewerIdentityLinkResult> ConnectIdentityAsync(Guid workspaceId, Guid targetProfileId, string platformId, string platformUserId, string? login, string? displayName, DateTimeOffset linkedAtUtc, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<ViewerIdentityUnlinkResult> DisconnectIdentityAsync(Guid workspaceId, Guid viewerProfileId, string platformId, string platformUserId, DateTimeOffset unlinkedAtUtc, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<InactivityDecayResult> ApplyInactivityDecayAsync(Guid workspaceId, DateTimeOffset inactiveBeforeUtc, LoyaltyDecayMode mode, decimal decayValue, long floorPoints, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<ViewerProfileMergeResult> MergeProfilesAsync(Guid workspaceId, string sourcePlatformId, string sourcePlatformUserId, string targetPlatformId, string targetPlatformUserId, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<ViewerDataErasureResult> DeleteViewerDataAsync(Guid workspaceId, string platformId, string platformUserId, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }

    /// <summary>
    /// Minimal <see cref="IPluginContext"/> exposing a service provider for unit testing.
    /// </summary>
    /// <param name="services">The backing service provider.</param>
    private sealed class TestPluginContext(IServiceProvider services) : IPluginContext
    {
        /// <inheritdoc/>
        public IServiceProvider Services { get; } = services;

        /// <inheritdoc/>
        public IEventBus EventBus => throw new NotSupportedException();

        /// <inheritdoc/>
        public ILoggerFactory LoggerFactory => NullLoggerFactory.Instance;
    }

    /// <summary>
    /// Recording <see cref="IOutboundChatDispatcher"/> for announcement assertions.
    /// </summary>
    private sealed class RecordingOutboundChatDispatcher : IOutboundChatDispatcher
    {
        /// <summary>
        /// Gets the recorded outbound chat messages.
        /// </summary>
        public List<OutboundChatMessage> Messages { get; } = [];

        /// <inheritdoc/>
        public ValueTask EnqueueAsync(OutboundChatMessage message, CancellationToken cancellationToken = default)
        {
            this.Messages.Add(message);
            return ValueTask.CompletedTask;
        }
    }

    /// <summary>
    /// Minimal <see cref="IWorkspaceStore"/> returning configured workspace platforms.
    /// </summary>
    private sealed class InMemoryWorkspaceStore : IWorkspaceStore
    {
        /// <summary>
        /// Platform lists keyed by workspace identifier.
        /// </summary>
        public Dictionary<Guid, List<WorkspacePlatform>> Platforms { get; } = [];

        /// <inheritdoc/>
        public ValueTask<Workspace?> GetByIdAsync(Guid workspaceId, CancellationToken cancellationToken = default) => ValueTask.FromResult<Workspace?>(null);

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<Workspace>> GetByOwnerAsync(Guid ownerUserId, CancellationToken cancellationToken = default) => ValueTask.FromResult<IReadOnlyList<Workspace>>([]);

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<Workspace>> GetAllAsync(CancellationToken cancellationToken = default) => ValueTask.FromResult<IReadOnlyList<Workspace>>([]);

        /// <inheritdoc/>
        public ValueTask<Workspace> CreateWorkspaceAsync(Workspace workspace, WorkspacePlatform? primaryPlatform = null, CancellationToken cancellationToken = default) => ValueTask.FromResult(workspace);

        /// <inheritdoc/>
        public ValueTask<Workspace> UpdateWorkspaceAsync(Workspace workspace, CancellationToken cancellationToken = default) => ValueTask.FromResult(workspace);

        /// <inheritdoc/>
        public ValueTask<bool> DeleteWorkspaceAsync(Guid workspaceId, CancellationToken cancellationToken = default) => ValueTask.FromResult(false);

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<WorkspacePlatform>> GetPlatformsAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<WorkspacePlatform>>(this.Platforms.GetValueOrDefault(workspaceId) ?? []);

        /// <inheritdoc/>
        public ValueTask<WorkspacePlatform?> GetPlatformAsync(Guid workspaceId, string platformId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<WorkspacePlatform?>(null);

        /// <inheritdoc/>
        public ValueTask<WorkspacePlatform> UpsertPlatformAsync(WorkspacePlatform platform, string? plaintextCustomClientSecret = null, CancellationToken cancellationToken = default) => ValueTask.FromResult(platform);

        /// <inheritdoc/>
        public ValueTask<WorkspacePlatform> SetCustomOAuthAppAsync(Guid workspaceId, string platformId, string? clientId, string? clientSecret, Uri? redirectUri = null, bool clearClientSecret = false, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<PlatformOAuthAppCredentials?> GetCustomOAuthAppAsync(Guid workspaceId, string platformId, CancellationToken cancellationToken = default) => ValueTask.FromResult<PlatformOAuthAppCredentials?>(null);

        /// <inheritdoc/>
        public ValueTask<bool> RemovePlatformAsync(Guid workspaceId, string platformId, CancellationToken cancellationToken = default) => ValueTask.FromResult(false);
    }

    /// <summary>
    /// Minimal <see cref="IPermissionStore"/> stub for eligibility evaluator tests.
    /// </summary>
    private sealed class InMemoryPermissionStore : IPermissionStore
    {
        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<PermissionGroup>> GetGroupsAsync(Guid? workspaceId, CancellationToken cancellationToken = default) => ValueTask.FromResult<IReadOnlyList<PermissionGroup>>([]);

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<PermissionGrant>> GetGrantsAsync(Guid groupId, CancellationToken cancellationToken = default) => ValueTask.FromResult<IReadOnlyList<PermissionGrant>>([]);

        /// <inheritdoc/>
        public ValueTask<PermissionState> EvaluatePermissionAsync(Guid workspaceId, IReadOnlyCollection<Guid> groupIds, string permissionKey, CancellationToken cancellationToken = default) => ValueTask.FromResult(PermissionState.Inherit);

        /// <inheritdoc/>
        public ValueTask<Workspace?> GetWorkspaceAsync(Guid workspaceId, CancellationToken cancellationToken = default) => ValueTask.FromResult<Workspace?>(null);

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<PermissionGroup>> GetGlobalGroupsForWorkspaceAsync(Guid workspaceId, CancellationToken cancellationToken = default) => ValueTask.FromResult<IReadOnlyList<PermissionGroup>>([]);

        /// <inheritdoc/>
        public ValueTask AssignWorkspaceToGlobalGroupAsync(Guid workspaceId, Guid globalGroupId, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc/>
        public ValueTask RemoveWorkspaceFromGlobalGroupAsync(Guid workspaceId, Guid globalGroupId, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<Guid>> GetUserGroupIdsAsync(Guid workspaceId, string platformId, string platformUserId, CancellationToken cancellationToken = default) => ValueTask.FromResult<IReadOnlyList<Guid>>([]);

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<UserPermissionOverride>> GetUserOverridesAsync(Guid workspaceId, string platformId, string platformUserId, CancellationToken cancellationToken = default) => ValueTask.FromResult<IReadOnlyList<UserPermissionOverride>>([]);

        /// <inheritdoc/>
        public ValueTask<WorkspacePlatformRoleRoster?> GetPlatformRoleRosterAsync(Guid workspaceId, string platformId, string platformUserId, CancellationToken cancellationToken = default) => ValueTask.FromResult<WorkspacePlatformRoleRoster?>(null);

        /// <inheritdoc/>
        public ValueTask<PermissionGroup> UpsertGroupAsync(PermissionGroup group, CancellationToken cancellationToken = default) => ValueTask.FromResult(group);

        /// <inheritdoc/>
        public ValueTask DeleteGroupAsync(Guid groupId, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc/>
        public ValueTask SetGrantAsync(Guid groupId, string permissionKey, PermissionState state, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc/>
        public ValueTask SetGrantsBatchAsync(Guid groupId, IReadOnlyDictionary<string, PermissionState> grants, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc/>
        public ValueTask<PermissionGroup> SeedDefaultGlobalGroupAsync(IReadOnlyCollection<string>? enabledDangerousFeatureKeys = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<PermissionGroupMember>> GetGroupMembersAsync(Guid groupId, CancellationToken cancellationToken = default) => ValueTask.FromResult<IReadOnlyList<PermissionGroupMember>>([]);

        /// <inheritdoc/>
        public ValueTask AddGroupMemberAsync(PermissionGroupMember member, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc/>
        public ValueTask RemoveGroupMemberAsync(Guid groupId, string platformId, string platformUserId, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc/>
        public ValueTask SetUserOverrideAsync(UserPermissionOverride userOverride, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc/>
        public ValueTask UpsertRoleRosterAsync(WorkspacePlatformRoleRoster entry, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc/>
        public ValueTask SeedBuiltInWorkspaceGroupsAsync(Guid workspaceId, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
    }
}
