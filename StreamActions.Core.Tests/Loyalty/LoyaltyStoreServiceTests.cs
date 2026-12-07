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
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using StreamActions.Core.Configuration;
using StreamActions.Core.Entities.Features;
using StreamActions.Core.Events;
using StreamActions.Core.Localization;
using StreamActions.Core.Loyalty;
using StreamActions.Core.Moderation;
using StreamActions.Core.Overlays;
using StreamActions.Core.Plugins;
using StreamActions.Core.Tests.Commands;
using System.Diagnostics.CodeAnalysis;
using Xunit;

namespace StreamActions.Core.Tests.Loyalty;

/// <summary>
/// Unit tests for <see cref="LoyaltyStoreService"/>, <see cref="RedeemCommandHandler"/>,
/// <see cref="LoyaltyPlugin"/>, and <c>locales/en-US/loyalty.json</c>.
/// </summary>
public sealed class LoyaltyStoreServiceTests
{
    #region StoreCrudAndPreChecks

    /// <summary>
    /// Verifies catalog CRUD normalization/validation, disabled/missing item handling, and <c>RequireStreamLive</c> enforcement.
    /// </summary>
    [Fact]
    [Trait("Member", "SaveItemAsync")]
    public async Task SaveItemAsyncAndPreChecksHandleCrudMissingDisabledAndLiveRequirements()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Guid workspaceId = Guid.CreateVersion7();
        FakeTimeProvider fakeTime = new(new DateTimeOffset(2026, 8, 1, 12, 0, 0, TimeSpan.Zero));
        InMemoryLoyaltyStoreRepository repository = new(fakeTime);
        InMemoryViewerProfileStore profileStore = new(fakeTime);
        using StreamSessionTracker sessionTracker = new(fakeTime);
        using LoyaltyStoreService service = new(
            repository,
            profileStore,
            streamStatusProvider: sessionTracker,
            streamSessionTracker: sessionTracker,
            timeProvider: fakeTime);

        Func<Task> negativeCost = () => service.SaveItemAsync(new WorkspaceLoyaltyStoreItem
        {
            WorkspaceId = workspaceId,
            Slug = "bad",
            Title = "Bad",
            CostPoints = -5,
        }, ct).AsTask();
        _ = await negativeCost.Should().ThrowAsync<ArgumentOutOfRangeException>();

        WorkspaceLoyaltyStoreItem liveItem = await service.SaveItemAsync(new WorkspaceLoyaltyStoreItem
        {
            WorkspaceId = workspaceId,
            Slug = "  AirHorn  ",
            Title = "  Air Horn  ",
            ItemType = LoyaltyStoreItemType.SoundboardAlert,
            CostPoints = 50,
            SoundAssetKey = "airhorn.wav",
            RequireStreamLive = true,
            IsEnabled = true,
        }, ct);

        _ = liveItem.Slug.Should().Be("airhorn");
        _ = liveItem.Title.Should().Be("Air Horn");

        WorkspaceLoyaltyStoreItem disabledItem = await service.SaveItemAsync(new WorkspaceLoyaltyStoreItem
        {
            WorkspaceId = workspaceId,
            Slug = "disabled-item",
            Title = "Disabled Item",
            CostPoints = 10,
            IsEnabled = false,
        }, ct);

        IReadOnlyList<WorkspaceLoyaltyStoreItem> allItems = await service.GetItemsAsync(workspaceId, enabledOnly: false, ct);
        IReadOnlyList<WorkspaceLoyaltyStoreItem> enabledItems = await service.GetItemsAsync(workspaceId, enabledOnly: true, ct);
        _ = allItems.Should().HaveCount(2);
        _ = enabledItems.Should().ContainSingle(i => i.Id == liveItem.Id);
        _ = (await service.GetItemByIdAsync(workspaceId, liveItem.Id, ct)).Should().NotBeNull();
        _ = (await service.GetItemBySlugAsync(workspaceId, "AIRHORN", ct)).Should().NotBeNull();

        profileStore.SeedProfile(new ViewerLoyaltyProfile(
            Guid.CreateVersion7(), workspaceId, "twitch", "u1", "alice", "Alice", 500, 0, 0, fakeTime.GetUtcNow()));

        LoyaltyRedemptionResult notFound = await service.RedeemAsync(
            new LoyaltyRedemptionRequest(workspaceId, "twitch", "u1", "alice", "Alice", "missing"), ct);
        _ = notFound.Succeeded.Should().BeFalse();
        _ = notFound.Outcome.Should().Be(LoyaltyRedemptionOutcome.ItemNotFound);

        LoyaltyRedemptionResult disabled = await service.RedeemAsync(
            new LoyaltyRedemptionRequest(workspaceId, "twitch", "u1", "alice", "Alice", "disabled-item"), ct);
        _ = disabled.Succeeded.Should().BeFalse();
        _ = disabled.Outcome.Should().Be(LoyaltyRedemptionOutcome.ItemDisabled);

        LoyaltyRedemptionResult offline = await service.RedeemAsync(
            new LoyaltyRedemptionRequest(workspaceId, "twitch", "u1", "alice", "Alice", "airhorn"), ct);
        _ = offline.Succeeded.Should().BeFalse();
        _ = offline.Outcome.Should().Be(LoyaltyRedemptionOutcome.StreamOffline);

        sessionTracker.OnStreamOnline(workspaceId, "twitch", streamId: "stream-1");

        LoyaltyRedemptionResult live = await service.RedeemAsync(
            new LoyaltyRedemptionRequest(workspaceId, "twitch", "u1", "alice", "Alice", "airhorn"), ct);
        _ = live.Succeeded.Should().BeTrue();
        _ = live.Outcome.Should().Be(LoyaltyRedemptionOutcome.Fulfilled);
        _ = live.RemainingBalance.Should().Be(450L);

        await service.DeleteItemAsync(workspaceId, disabledItem.Id, ct);
        _ = (await service.GetItemByIdAsync(workspaceId, disabledItem.Id, ct)).Should().BeNull();
    }

    #endregion

    #region StockAndSessions

    /// <summary>
    /// Verifies <c>MaxRedemptionsPerStream</c> concurrency safety and automatic reset across stream sessions.
    /// </summary>
    [Fact]
    [Trait("Member", "RedeemAsync")]
    public async Task RedeemAsyncEnforcesMaxRedemptionsPerStreamConcurrentlyAndResetsAcrossSessions()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Guid workspaceId = Guid.CreateVersion7();
        FakeTimeProvider fakeTime = new(new DateTimeOffset(2026, 8, 1, 12, 0, 0, TimeSpan.Zero));
        InMemoryLoyaltyStoreRepository repository = new(fakeTime);
        InMemoryViewerProfileStore profileStore = new(fakeTime);
        using StreamSessionTracker sessionTracker = new(fakeTime);
        using LoyaltyStoreService service = new(
            repository,
            profileStore,
            streamStatusProvider: sessionTracker,
            streamSessionTracker: sessionTracker,
            timeProvider: fakeTime);

        _ = await service.SaveItemAsync(new WorkspaceLoyaltyStoreItem
        {
            WorkspaceId = workspaceId,
            Slug = "limited",
            Title = "Limited Drop",
            ItemType = LoyaltyStoreItemType.CustomRoutine,
            CostPoints = 100,
            MaxRedemptionsPerStream = 2,
            IsEnabled = true,
        }, ct);

        for (int i = 0; i < 6; i++)
        {
            profileStore.SeedProfile(new ViewerLoyaltyProfile(
                Guid.CreateVersion7(), workspaceId, "twitch", $"u{i}", $"user{i}", $"User{i}", 500, 0, 0, fakeTime.GetUtcNow()));
        }

        sessionTracker.OnStreamOnline(workspaceId, "twitch", streamId: "session-alpha");

        Task<LoyaltyRedemptionResult>[] tasks =
        [
            .. Enumerable.Range(0, 6).Select(i =>
                service.RedeemAsync(
                    new LoyaltyRedemptionRequest(workspaceId, "twitch", $"u{i}", $"user{i}", $"User{i}", "limited"),
                    ct).AsTask()),
        ];

        LoyaltyRedemptionResult[] results = await Task.WhenAll(tasks);
        _ = results.Count(static r => r.Succeeded).Should().Be(2);
        _ = results.Count(static r => r.Outcome == LoyaltyRedemptionOutcome.OutOfStock).Should().Be(4);

        // Next stream session resets the per-stream cap.
        sessionTracker.OnStreamOffline(workspaceId, "twitch");
        fakeTime.Advance(TimeSpan.FromHours(1));
        sessionTracker.OnStreamOnline(workspaceId, "twitch", streamId: "session-beta");

        LoyaltyRedemptionResult nextSessionResult = await service.RedeemAsync(
            new LoyaltyRedemptionRequest(workspaceId, "twitch", "u5", "user5", "User5", "limited"), ct);
        _ = nextSessionResult.Succeeded.Should().BeTrue();
        _ = nextSessionResult.Outcome.Should().Be(LoyaltyRedemptionOutcome.Fulfilled);
    }

    #endregion

    #region CooldownsAndInsufficientPoints

    /// <summary>
    /// Verifies global and per-user cooldowns with <see cref="FakeTimeProvider"/> and rollback on insufficient points.
    /// </summary>
    [Fact]
    [Trait("Member", "RedeemAsync")]
    public async Task RedeemAsyncEnforcesGlobalAndUserCooldownsAndRestoresCooldownOnInsufficientPoints()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Guid workspaceId = Guid.CreateVersion7();
        FakeTimeProvider fakeTime = new(new DateTimeOffset(2026, 8, 1, 12, 0, 0, TimeSpan.Zero));
        InMemoryLoyaltyStoreRepository repository = new(fakeTime);
        InMemoryViewerProfileStore profileStore = new(fakeTime);
        using LoyaltyStoreService service = new(repository, profileStore, timeProvider: fakeTime);

        _ = await service.SaveItemAsync(new WorkspaceLoyaltyStoreItem
        {
            WorkspaceId = workspaceId,
            Slug = "horn",
            Title = "Horn",
            ItemType = LoyaltyStoreItemType.SoundboardAlert,
            CostPoints = 100,
            GlobalCooldownSeconds = 10,
            UserCooldownSeconds = 30,
            IsEnabled = true,
        }, ct);

        profileStore.SeedProfile(new ViewerLoyaltyProfile(
            Guid.CreateVersion7(), workspaceId, "twitch", "u-poor", "poor", "Poor", 20, 0, 0, fakeTime.GetUtcNow()));
        profileStore.SeedProfile(new ViewerLoyaltyProfile(
            Guid.CreateVersion7(), workspaceId, "twitch", "u1", "alice", "Alice", 500, 0, 0, fakeTime.GetUtcNow()));
        profileStore.SeedProfile(new ViewerLoyaltyProfile(
            Guid.CreateVersion7(), workspaceId, "twitch", "u2", "bob", "Bob", 500, 0, 0, fakeTime.GetUtcNow()));

        // Poor viewer fails with InsufficientPoints -> cooldown must NOT be locked for Alice.
        LoyaltyRedemptionResult poorResult = await service.RedeemAsync(
            new LoyaltyRedemptionRequest(workspaceId, "twitch", "u-poor", "poor", "Poor", "horn"), ct);
        _ = poorResult.Succeeded.Should().BeFalse();
        _ = poorResult.Outcome.Should().Be(LoyaltyRedemptionOutcome.InsufficientPoints);

        // Alice succeeds immediately.
        LoyaltyRedemptionResult aliceFirst = await service.RedeemAsync(
            new LoyaltyRedemptionRequest(workspaceId, "twitch", "u1", "alice", "Alice", "horn"), ct);
        _ = aliceFirst.Succeeded.Should().BeTrue();

        // Bob is blocked by global cooldown (10s).
        LoyaltyRedemptionResult bobBlocked = await service.RedeemAsync(
            new LoyaltyRedemptionRequest(workspaceId, "twitch", "u2", "bob", "Bob", "horn"), ct);
        _ = bobBlocked.Succeeded.Should().BeFalse();
        _ = bobBlocked.Outcome.Should().Be(LoyaltyRedemptionOutcome.GlobalCooldownActive);
        _ = bobBlocked.RetryAfter.Should().Be(TimeSpan.FromSeconds(10));

        // Advance 12s -> global cooldown expired, Alice still blocked by user cooldown (30s), Bob succeeds.
        fakeTime.Advance(TimeSpan.FromSeconds(12));
        LoyaltyRedemptionResult aliceUserCd = await service.RedeemAsync(
            new LoyaltyRedemptionRequest(workspaceId, "twitch", "u1", "alice", "Alice", "horn"), ct);
        _ = aliceUserCd.Succeeded.Should().BeFalse();
        _ = aliceUserCd.Outcome.Should().Be(LoyaltyRedemptionOutcome.UserCooldownActive);
        _ = aliceUserCd.RetryAfter.Should().Be(TimeSpan.FromSeconds(18));

        LoyaltyRedemptionResult bobAllowed = await service.RedeemAsync(
            new LoyaltyRedemptionRequest(workspaceId, "twitch", "u2", "bob", "Bob", "horn"), ct);
        _ = bobAllowed.Succeeded.Should().BeTrue();

        // Advance 30s -> Alice can redeem again.
        fakeTime.Advance(TimeSpan.FromSeconds(30));
        LoyaltyRedemptionResult aliceSecond = await service.RedeemAsync(
            new LoyaltyRedemptionRequest(workspaceId, "twitch", "u1", "alice", "Alice", "horn"), ct);
        _ = aliceSecond.Succeeded.Should().BeTrue();
    }

    #endregion

    #region RoutineCancelAndActionBlocks

    /// <summary>
    /// Verifies <c>{cancel}</c> template routines automatically refund points, restore cooldowns, and mark redemptions <see cref="LoyaltyRedemptionStatus.Refunded"/>.
    /// </summary>
    [Fact]
    [Trait("Member", "RedeemAsync")]
    public async Task RedeemAsyncRefundsPointsAndRestoresCooldownWhenRoutineTriggersCancel()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Guid workspaceId = Guid.CreateVersion7();
        FakeTimeProvider fakeTime = new(new DateTimeOffset(2026, 8, 1, 12, 0, 0, TimeSpan.Zero));
        InMemoryLoyaltyStoreRepository repository = new(fakeTime);
        InMemoryViewerProfileStore profileStore = new(fakeTime);
        using LoyaltyStoreService service = new(repository, profileStore, timeProvider: fakeTime);

        _ = await service.SaveItemAsync(new WorkspaceLoyaltyStoreItem
        {
            WorkspaceId = workspaceId,
            Slug = "cancel-item",
            Title = "Cancelable Item",
            ItemType = LoyaltyStoreItemType.CustomRoutine,
            CostPoints = 150,
            GlobalCooldownSeconds = 60,
            RoutineJson = "{cancel} nope",
            IsEnabled = true,
        }, ct);

        profileStore.SeedProfile(new ViewerLoyaltyProfile(
            Guid.CreateVersion7(), workspaceId, "twitch", "u1", "alice", "Alice", 300, 0, 0, fakeTime.GetUtcNow()));

        LoyaltyRedemptionResult canceled = await service.RedeemAsync(
            new LoyaltyRedemptionRequest(workspaceId, "twitch", "u1", "alice", "Alice", "cancel-item"), ct);

        _ = canceled.Succeeded.Should().BeFalse();
        _ = canceled.Outcome.Should().Be(LoyaltyRedemptionOutcome.TemplateCanceled);
        _ = canceled.PointsRefunded.Should().BeTrue();
        _ = canceled.RemainingBalance.Should().Be(300L);
        _ = canceled.Redemption.Should().NotBeNull();
        _ = canceled.Redemption.Status.Should().Be(LoyaltyRedemptionStatus.Refunded);

        // Cooldown was restored, so a second attempt can run without waiting 60s.
        LoyaltyRedemptionResult secondAttempt = await service.RedeemAsync(
            new LoyaltyRedemptionRequest(workspaceId, "twitch", "u1", "alice", "Alice", "cancel-item"), ct);
        _ = secondAttempt.Outcome.Should().Be(LoyaltyRedemptionOutcome.TemplateCanceled);
    }

    /// <summary>
    /// Verifies Action Block task execution passes initial variables on success and auto-refunds on failure.
    /// </summary>
    [Fact]
    [Trait("Member", "RedeemAsync")]
    public async Task RedeemAsyncExecutesActionBlockTaskAndAutoRefundsOnTaskFailure()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Guid workspaceId = Guid.CreateVersion7();
        FakeTimeProvider fakeTime = new(new DateTimeOffset(2026, 8, 1, 12, 0, 0, TimeSpan.Zero));
        InMemoryLoyaltyStoreRepository repository = new(fakeTime);
        InMemoryViewerProfileStore profileStore = new(fakeTime);
        StubActionFlowRunner flowRunner = new();
        using LoyaltyStoreService service = new(
            repository,
            profileStore,
            actionFlowRunner: flowRunner,
            timeProvider: fakeTime);

        Guid taskId = Guid.CreateVersion7();
        _ = await service.SaveItemAsync(new WorkspaceLoyaltyStoreItem
        {
            WorkspaceId = workspaceId,
            Slug = "run-flow",
            Title = "Run Flow",
            ItemType = LoyaltyStoreItemType.ActionBlockTask,
            CostPoints = 120,
            ActionTaskId = taskId,
            IsEnabled = true,
        }, ct);

        profileStore.SeedProfile(new ViewerLoyaltyProfile(
            Guid.CreateVersion7(), workspaceId, "twitch", "u1", "alice", "Alice", 300, 0, 0, fakeTime.GetUtcNow()));

        flowRunner.ShouldSucceed = true;
        LoyaltyRedemptionResult success = await service.RedeemAsync(
            new LoyaltyRedemptionRequest(workspaceId, "twitch", "u1", "alice", "Alice", "run-flow", UserInput: "go!"), ct);

        _ = success.Succeeded.Should().BeTrue();
        _ = success.Outcome.Should().Be(LoyaltyRedemptionOutcome.Fulfilled);
        _ = success.RemainingBalance.Should().Be(180L);
        _ = flowRunner.LastRequest.Should().NotBeNull();
        _ = flowRunner.LastRequest!.TaskId.Should().Be(taskId);
        _ = flowRunner.LastRequest.TriggerId.Should().Be(LoyaltyStoreService.LoyaltyStoreRedeemTriggerId);
        _ = flowRunner.LastRequest.InitialVariables.Should().ContainKey("itemSlug").WhoseValue.Should().Be("run-flow");
        _ = flowRunner.LastRequest.InitialVariables.Should().ContainKey("userInput").WhoseValue.Should().Be("go!");

        flowRunner.ShouldSucceed = false;
        flowRunner.FailureReason = "Flow exploded";
        LoyaltyRedemptionResult failure = await service.RedeemAsync(
            new LoyaltyRedemptionRequest(workspaceId, "twitch", "u1", "alice", "Alice", "run-flow"), ct);

        _ = failure.Succeeded.Should().BeFalse();
        _ = failure.Outcome.Should().Be(LoyaltyRedemptionOutcome.ActionFlowFailed);
        _ = failure.PointsRefunded.Should().BeTrue();
        _ = failure.RemainingBalance.Should().Be(180L);
        _ = failure.Redemption!.Status.Should().Be(LoyaltyRedemptionStatus.Refunded);
    }

    #endregion

    #region SoundboardTtsAndModeration

    /// <summary>
    /// Verifies soundboard/TTS/media dispatch and viewer input moderation (held for review vs blocked auto-refund).
    /// </summary>
    [Fact]
    [Trait("Member", "RedeemAsync")]
    public async Task RedeemAsyncDispatchesSoundAndTtsAndScreensViewerInputThroughModeration()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Guid workspaceId = Guid.CreateVersion7();
        FakeTimeProvider fakeTime = new(new DateTimeOffset(2026, 8, 1, 12, 0, 0, TimeSpan.Zero));
        InMemoryLoyaltyStoreRepository repository = new(fakeTime);
        InMemoryViewerProfileStore profileStore = new(fakeTime);
        RecordingOverlayDispatcher overlayDispatcher = new();
        InMemoryModerationStore moderationStore = new();
        _ = await moderationStore.UpsertFilterRuleAsync(new ModerationFilterRule
        {
            Id = Guid.CreateVersion7(),
            WorkspaceId = workspaceId,
            Name = "Banned word",
            Category = ModerationFilterCategory.BannedPhrases,
            RuleType = ModerationFilterRuleType.Phrase,
            Pattern = "badword",
            IsEnabled = true,
        }, ct);

        CommandTestHarness.RecordingOutboundChatDispatcher chatDispatcher = new();
        ModerationService moderationService = new(
            moderationStore,
            new PermitService(moderationStore, fakeTime),
            new ModerationPolicyEvaluator(fakeTime),
            new ModerationEnforcementExecutor(chatDispatcher),
            timeProvider: fakeTime);
        InMemoryAnnouncementQueueService queueService = new(
            outboundChatDispatcher: chatDispatcher,
            timeProvider: fakeTime);

        using LoyaltyStoreService serviceWithQueue = new(
            repository,
            profileStore,
            overlayAlertDispatcher: overlayDispatcher,
            moderationService: moderationService,
            announcementQueueService: queueService,
            timeProvider: fakeTime);

        _ = await serviceWithQueue.SaveItemAsync(new WorkspaceLoyaltyStoreItem
        {
            WorkspaceId = workspaceId,
            Slug = "tts",
            Title = "TTS Shoutout",
            ItemType = LoyaltyStoreItemType.TtsMessage,
            CostPoints = 75,
            SoundAssetKey = "chime.wav",
            AlertTemplateText = "{user} says: {input}",
            IsEnabled = true,
        }, ct);

        profileStore.SeedProfile(new ViewerLoyaltyProfile(
            Guid.CreateVersion7(), workspaceId, "twitch", "u1", "alice", "Alice", 400, 0, 0, fakeTime.GetUtcNow()));

        // Clean input -> dispatches sound & interpolated alert text.
        LoyaltyRedemptionResult cleanResult = await serviceWithQueue.RedeemAsync(
            new LoyaltyRedemptionRequest(workspaceId, "twitch", "u1", "alice", "Alice", "tts", UserInput: "Great stream!"), ct);

        _ = cleanResult.Succeeded.Should().BeTrue();
        _ = cleanResult.Outcome.Should().Be(LoyaltyRedemptionOutcome.Fulfilled);
        _ = cleanResult.RemainingBalance.Should().Be(325L);
        _ = overlayDispatcher.Sounds.Should().ContainSingle(static s => s.Hook == "chime.wav");
        _ = overlayDispatcher.AlertTexts.Should().ContainSingle(static t => t.Message == "Alice says: Great stream!");

        // Blocked input with queue service -> HeldForModeration & PendingModeration (points reserved, not dispatched).
        overlayDispatcher.Sounds.Clear();
        overlayDispatcher.AlertTexts.Clear();

        LoyaltyRedemptionResult heldResult = await serviceWithQueue.RedeemAsync(
            new LoyaltyRedemptionRequest(workspaceId, "twitch", "u1", "alice", "Alice", "tts", UserInput: "contains badword here"), ct);

        _ = heldResult.Succeeded.Should().BeTrue();
        _ = heldResult.Outcome.Should().Be(LoyaltyRedemptionOutcome.PendingModeration);
        _ = heldResult.PointsRefunded.Should().BeFalse();
        _ = heldResult.RemainingBalance.Should().Be(250L);
        _ = heldResult.Redemption!.Status.Should().Be(LoyaltyRedemptionStatus.Pending);
        _ = overlayDispatcher.Sounds.Should().BeEmpty();
        _ = overlayDispatcher.AlertTexts.Should().BeEmpty();
        IReadOnlyList<AnnouncementQueueItem> heldItems = await queueService.GetItemsAsync(workspaceId, AnnouncementItemStatus.HeldForModeration, ct);
        _ = heldItems.Should().ContainSingle();

        // Blocked input WITHOUT queue service -> fail closed, auto-refunds.
        using LoyaltyStoreService serviceWithoutQueue = new(
            repository,
            profileStore,
            overlayAlertDispatcher: overlayDispatcher,
            moderationService: moderationService,
            announcementQueueService: null,
            timeProvider: fakeTime);

        LoyaltyRedemptionResult blockedResult = await serviceWithoutQueue.RedeemAsync(
            new LoyaltyRedemptionRequest(workspaceId, "twitch", "u1", "alice", "Alice", "tts", UserInput: "badword again"), ct);

        _ = blockedResult.Succeeded.Should().BeFalse();
        _ = blockedResult.Outcome.Should().Be(LoyaltyRedemptionOutcome.ModerationBlocked);
        _ = blockedResult.PointsRefunded.Should().BeTrue();
        _ = blockedResult.RemainingBalance.Should().Be(250L);
        _ = blockedResult.Redemption!.Status.Should().Be(LoyaltyRedemptionStatus.Refunded);
    }

    #endregion

    #region CountdownTimerAndRefunds

    /// <summary>
    /// Verifies countdown timer extension acceptance and cap rejection with automatic point refund.
    /// </summary>
    [Fact]
    [Trait("Member", "RedeemAsync")]
    public async Task RedeemAsyncInvokesCountdownTimerHandlerAndAutoRefundsWhenRejected()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Guid workspaceId = Guid.CreateVersion7();
        FakeTimeProvider fakeTime = new(new DateTimeOffset(2026, 8, 1, 12, 0, 0, TimeSpan.Zero));
        InMemoryLoyaltyStoreRepository repository = new(fakeTime);
        InMemoryViewerProfileStore profileStore = new(fakeTime);
        StubCountdownTimerHandler timerHandler = new();
        using LoyaltyStoreService service = new(
            repository,
            profileStore,
            countdownTimerHandler: timerHandler,
            timeProvider: fakeTime);

        _ = await service.SaveItemAsync(new WorkspaceLoyaltyStoreItem
        {
            WorkspaceId = workspaceId,
            Slug = "add-time",
            Title = "Add 5 Minutes",
            ItemType = LoyaltyStoreItemType.CountdownTimerIncrease,
            CostPoints = 200,
            CountdownTimerSlug = "subathon",
            CountdownTimerIncreaseSeconds = 300,
            IsEnabled = true,
        }, ct);

        profileStore.SeedProfile(new ViewerLoyaltyProfile(
            Guid.CreateVersion7(), workspaceId, "twitch", "u1", "alice", "Alice", 500, 0, 0, fakeTime.GetUtcNow()));

        timerHandler.Accepted = true;
        LoyaltyRedemptionResult accepted = await service.RedeemAsync(
            new LoyaltyRedemptionRequest(workspaceId, "twitch", "u1", "alice", "Alice", "add-time"), ct);
        _ = accepted.Succeeded.Should().BeTrue();
        _ = accepted.Outcome.Should().Be(LoyaltyRedemptionOutcome.Fulfilled);
        _ = accepted.RemainingBalance.Should().Be(300L);
        _ = timerHandler.LastTimerSlug.Should().Be("subathon");
        _ = timerHandler.LastDuration.Should().Be(TimeSpan.FromSeconds(300));

        timerHandler.Accepted = false;
        timerHandler.RejectionReason = "MaxTotalDuration cap reached.";
        LoyaltyRedemptionResult rejected = await service.RedeemAsync(
            new LoyaltyRedemptionRequest(workspaceId, "twitch", "u1", "alice", "Alice", "add-time"), ct);
        _ = rejected.Succeeded.Should().BeFalse();
        _ = rejected.Outcome.Should().Be(LoyaltyRedemptionOutcome.CountdownTimerRejected);
        _ = rejected.PointsRefunded.Should().BeTrue();
        _ = rejected.RemainingBalance.Should().Be(300L);
        _ = rejected.Redemption!.Status.Should().Be(LoyaltyRedemptionStatus.Refunded);
    }

    /// <summary>
    /// Verifies moderator <see cref="LoyaltyStoreService.RefundRedemptionAsync"/> refunds points strictly once under repeated or concurrent calls.
    /// </summary>
    [Fact]
    [Trait("Member", "RefundRedemptionAsync")]
    public async Task RefundRedemptionAsyncIsIdempotentAndRefundsPointsStrictlyOnce()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Guid workspaceId = Guid.CreateVersion7();
        Guid modPanelUserId = Guid.CreateVersion7();
        FakeTimeProvider fakeTime = new(new DateTimeOffset(2026, 8, 1, 12, 0, 0, TimeSpan.Zero));
        InMemoryLoyaltyStoreRepository repository = new(fakeTime);
        InMemoryViewerProfileStore profileStore = new(fakeTime);
        using LoyaltyStoreService service = new(repository, profileStore, timeProvider: fakeTime);

        _ = await service.SaveItemAsync(new WorkspaceLoyaltyStoreItem
        {
            WorkspaceId = workspaceId,
            Slug = "reward",
            Title = "Reward",
            ItemType = LoyaltyStoreItemType.CustomRoutine,
            CostPoints = 100,
            IsEnabled = true,
        }, ct);

        profileStore.SeedProfile(new ViewerLoyaltyProfile(
            Guid.CreateVersion7(), workspaceId, "twitch", "u1", "alice", "Alice", 250, 0, 0, fakeTime.GetUtcNow()));

        LoyaltyRedemptionResult redeemed = await service.RedeemAsync(
            new LoyaltyRedemptionRequest(workspaceId, "twitch", "u1", "alice", "Alice", "reward"), ct);
        _ = redeemed.Succeeded.Should().BeTrue();
        _ = redeemed.RemainingBalance.Should().Be(150L);

        Guid redemptionId = redeemed.Redemption!.Id;

        Task<LoyaltyRefundResult>[] refundTasks =
        [
            .. Enumerable.Range(0, 5).Select(_ =>
                service.RefundRedemptionAsync(workspaceId, redemptionId, modPanelUserId, "Moderator refund", ct).AsTask()),
        ];

        LoyaltyRefundResult[] refundResults = await Task.WhenAll(refundTasks);
        _ = refundResults.Count(static r => r.Succeeded).Should().Be(1);
        _ = refundResults.Count(static r => !r.Succeeded).Should().Be(4);

        LoyaltyRefundResult repeatRefund = await service.RefundRedemptionAsync(workspaceId, redemptionId, modPanelUserId, "Duplicate", ct);
        _ = repeatRefund.Succeeded.Should().BeFalse();
        _ = repeatRefund.AlreadyRefunded.Should().BeTrue();

        ViewerLoyaltyProfile? profile = await profileStore.GetProfileAsync(workspaceId, "twitch", "u1", ct);
        _ = profile!.Points.Should().Be(250L);

        IReadOnlyList<WorkspaceLoyaltyRedemption> refundedRows = await service.GetRedemptionsAsync(workspaceId, LoyaltyRedemptionStatus.Refunded, 10, ct);
        _ = refundedRows.Should().ContainSingle(r => r.Id == redemptionId && r.ModeratedByPanelUserId == modPanelUserId);
    }

    #endregion

    #region RedeemCommandHandler

    /// <summary>
    /// Verifies <c>!redeem</c> listing, item redemption with input, routine replies, and refund notices.
    /// </summary>
    [Fact]
    [Trait("Member", "RedeemCommandHandler")]
    public async Task RedeemCommandHandlerSupportsListingAndRedeemingWithClearFeedback()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Guid workspaceId = CommandTestHarness.DefaultWorkspaceId;
        FakeTimeProvider fakeTime = new(new DateTimeOffset(2026, 8, 1, 12, 0, 0, TimeSpan.Zero));
        InMemoryLoyaltyStoreRepository repository = new(fakeTime);
        InMemoryViewerProfileStore profileStore = new(fakeTime);
        InMemoryLoyaltySettingsStore settingsStore = new();
        settingsStore.UpsertDirect(new WorkspaceLoyaltySettings
        {
            WorkspaceId = workspaceId,
            IsLoyaltyEnabled = true,
            CurrencySingularName = "coin",
            CurrencyPluralName = "coins",
        });

        RecordingOverlayDispatcher overlayDispatcher = new();
        StubCountdownTimerHandler timerHandler = new() { Accepted = false, RejectionReason = "Capped" };
        using LoyaltyStoreService storeService = new(
            repository,
            profileStore,
            overlayAlertDispatcher: overlayDispatcher,
            countdownTimerHandler: timerHandler,
            timeProvider: fakeTime);
        LoyaltySettingsProvider settingsProvider = new(settingsStore);

        await using CommandTestHarness.DispatcherTestRig rig = CommandTestHarness.CreateRig();
        RedeemCommandHandler handler = new(storeService, settingsProvider, rig.Localizer);
        rig.BuiltInRegistry.Register(handler);

        // 1. Empty store list
        _ = await rig.Dispatcher.DispatchAsync(
            CommandTestHarness.CreateChatCommand("redeem", userId: "u1", username: "alice", displayName: "Alice"),
            ct);
        _ = rig.OutboundDispatcher.Messages[^1].Message.Should().Contain("no loyalty store rewards");

        // Seed items & balance
        _ = await storeService.SaveItemAsync(new WorkspaceLoyaltyStoreItem
        {
            WorkspaceId = workspaceId,
            Slug = "shout",
            Title = "Shoutout",
            ItemType = LoyaltyStoreItemType.TtsMessage,
            CostPoints = 1,
            AlertTemplateText = "{user}: {input}",
            IsEnabled = true,
        }, ct);
        _ = await storeService.SaveItemAsync(new WorkspaceLoyaltyStoreItem
        {
            WorkspaceId = workspaceId,
            Slug = "timer",
            Title = "Extend Timer",
            ItemType = LoyaltyStoreItemType.CountdownTimerIncrease,
            CostPoints = 50,
            CountdownTimerSlug = "main",
            CountdownTimerIncreaseSeconds = 60,
            IsEnabled = true,
        }, ct);
        _ = await storeService.SaveItemAsync(new WorkspaceLoyaltyStoreItem
        {
            WorkspaceId = workspaceId,
            Slug = "greet",
            Title = "Greet",
            ItemType = LoyaltyStoreItemType.CustomRoutine,
            CostPoints = 10,
            RoutineJson = "Greetings {sender}!",
            IsEnabled = true,
        }, ct);

        profileStore.SeedProfile(new ViewerLoyaltyProfile(
            Guid.CreateVersion7(), workspaceId, "twitch", "u1", "alice", "Alice", 100, 0, 0, fakeTime.GetUtcNow()));

        // 2. !redeem -> lists enabled items
        _ = await rig.Dispatcher.DispatchAsync(
            CommandTestHarness.CreateChatCommand("redeem", userId: "u1", username: "alice", displayName: "Alice"),
            ct);
        _ = rig.OutboundDispatcher.Messages[^1].Message.Should().Contain("shout (1 coin)").And.Contain("timer (50 coins)");

        // 3. !redeem shout Hello chat! -> dispatches alert and replies
        _ = await rig.Dispatcher.DispatchAsync(
            CommandTestHarness.CreateChatCommand("redeem", ["shout", "Hello", "chat!"], rawArguments: "shout Hello chat!", userId: "u1", username: "alice", displayName: "Alice"),
            ct);
        _ = overlayDispatcher.AlertTexts.Should().ContainSingle(static a => a.Message == "Alice: Hello chat!");
        _ = rig.OutboundDispatcher.Messages[^1].Message.Should().Contain("redeemed Shoutout for 1 coin");

        // 4. !redeem greet -> outputs rendered template reply
        _ = await rig.Dispatcher.DispatchAsync(
            CommandTestHarness.CreateChatCommand("redeem", ["greet"], userId: "u1", username: "alice", displayName: "Alice"),
            ct);
        _ = rig.OutboundDispatcher.Messages[^1].Message.Should().Be("Greetings Alice!");

        // 5. !redeem timer -> timer cap rejection + refund confirmation
        _ = await rig.Dispatcher.DispatchAsync(
            CommandTestHarness.CreateChatCommand("redeem", ["timer"], userId: "u1", username: "alice", displayName: "Alice"),
            ct);
        _ = rig.OutboundDispatcher.Messages[^1].Message.Should().Contain("refunded");
        _ = (await profileStore.GetProfileAsync(workspaceId, "twitch", "u1", ct))!.Points.Should().Be(89L);
    }

    #endregion

    #region LoyaltyPluginAndLocalization

    /// <summary>
    /// Verifies <see cref="LoyaltyPlugin"/> registers commands and permissions idempotently and <see cref="CorePluginStartup"/> / <see cref="ServiceCollectionExtensions.AddStreamActionsCore"/> wire all loyalty services cleanly.
    /// </summary>
    [Fact]
    [Trait("Member", "InitializeAsync")]
    public async Task LoyaltyPluginRegistersCommandsAndPermissionsAndCoreDiWiresServicesWithoutDuplicates()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        ServiceCollection services = new();
        IConfiguration configuration = new ConfigurationBuilder().Build();
        _ = services.AddLogging();
        _ = services.AddStreamActionsCore(configuration);

        PluginHostEnvironment env = new("StreamActions.Core", new DefaultNodeTopology(new NodeBootstrapOptions()));
        new CorePluginStartup().ConfigureServices(services, env);

        using ServiceProvider provider = services.BuildServiceProvider(new ServiceProviderOptions
        {
            ValidateScopes = true,
            ValidateOnBuild = false,
        });

        _ = provider.GetRequiredService<ILoyaltyStoreService>().Should().BeOfType<LoyaltyStoreService>();
        IReadOnlyList<IPlugin> plugins = [.. provider.GetServices<IPlugin>()];
        LoyaltyPlugin loyaltyPlugin = plugins.OfType<LoyaltyPlugin>().Should().ContainSingle().Subject;
        _ = loyaltyPlugin.Id.Should().Be("core.loyalty");

        IBuiltInCommandRegistry commandRegistry = provider.GetRequiredService<IBuiltInCommandRegistry>();
        IPermissionRegistry permissionRegistry = provider.GetRequiredService<IPermissionRegistry>();
        TestPluginContext pluginContext = new(provider);

        await loyaltyPlugin.InitializeAsync(pluginContext, ct);
        await loyaltyPlugin.InitializeAsync(pluginContext, ct);

        _ = commandRegistry.ResolveByCommandId("bot.points").Should().NotBeNull();
        _ = commandRegistry.ResolveByCommandId("bot.redeem").Should().NotBeNull();
        _ = commandRegistry.ResolveByCommandId("bot.user").Should().NotBeNull();

        _ = permissionRegistry.GetByKey(LoyaltyPlugin.UiLoyaltyStoreManagePermissionKey).Should().NotBeNull();
        _ = permissionRegistry.GetByKey(LoyaltyPlugin.CommandUserMergePermissionKey).Should().NotBeNull();
        _ = permissionRegistry.GetByKey(LoyaltyPlugin.CommandUserErasePermissionKey).Should().NotBeNull();

        await loyaltyPlugin.ShutdownAsync(ct);
    }

    /// <summary>
    /// Verifies <see cref="StreamActionsLocalizer"/> loads <c>locales/en-US/loyalty.json</c> responses and commands.
    /// </summary>
    [Fact]
    [Trait("Member", "GetResponseTemplateAsync")]
    public async Task StreamActionsLocalizerLoadsEnUsLoyaltyCatalog()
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
        string? redeemSuccess = await localizer.GetResponseTemplateAsync(workspaceId, "loyalty", "redeemSuccess", cancellationToken: ct);
        string? pointsSelf = await localizer.GetResponseTemplateAsync(workspaceId, "loyalty", "pointsSelfBalance", cancellationToken: ct);
        string? resolvedRedeemCommand = await localizer.ResolveCommandIdAsync(workspaceId, "redeem", cancellationToken: ct);
        string? resolvedPointsCommand = await localizer.ResolveCommandIdAsync(workspaceId, "points", cancellationToken: ct);
        string? resolvedUserCommand = await localizer.ResolveCommandIdAsync(workspaceId, "user", cancellationToken: ct);

        _ = redeemSuccess.Should().NotBeNullOrWhiteSpace();
        _ = pointsSelf.Should().NotBeNullOrWhiteSpace();
        _ = resolvedRedeemCommand.Should().Be("bot.redeem");
        _ = resolvedPointsCommand.Should().Be("bot.points");
        _ = resolvedUserCommand.Should().Be("bot.user");
    }

    #endregion

    /// <summary>
    /// Thread-safe in-memory <see cref="ILoyaltyStoreRepository"/> test double.
    /// </summary>
    /// <param name="timeProvider">Time provider for timestamps.</param>
    private sealed class InMemoryLoyaltyStoreRepository(TimeProvider timeProvider) : ILoyaltyStoreRepository
    {
        /// <summary>
        /// Lock protecting store items and redemption records.
        /// </summary>
        private readonly Lock _lock = new();

        /// <summary>
        /// Persisted store items keyed by identifier.
        /// </summary>
        private readonly Dictionary<Guid, WorkspaceLoyaltyStoreItem> _items = [];

        /// <summary>
        /// Persisted redemption records keyed by identifier.
        /// </summary>
        private readonly Dictionary<Guid, WorkspaceLoyaltyRedemption> _redemptions = [];

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<WorkspaceLoyaltyStoreItem>> GetItemsAsync(
            Guid workspaceId,
            bool enabledOnly = false,
            CancellationToken cancellationToken = default)
        {
            lock (this._lock)
            {
                IReadOnlyList<WorkspaceLoyaltyStoreItem> result =
                [
                    .. this._items.Values
                        .Where(x => x.WorkspaceId == workspaceId && (!enabledOnly || x.IsEnabled))
                        .OrderBy(static x => x.Title, StringComparer.OrdinalIgnoreCase),
                ];
                return ValueTask.FromResult(result);
            }
        }

        /// <inheritdoc/>
        public ValueTask<WorkspaceLoyaltyStoreItem?> GetItemByIdAsync(
            Guid workspaceId,
            Guid itemId,
            CancellationToken cancellationToken = default)
        {
            lock (this._lock)
            {
                return ValueTask.FromResult(
                    this._items.TryGetValue(itemId, out WorkspaceLoyaltyStoreItem? item) && item.WorkspaceId == workspaceId
                        ? item
                        : null);
            }
        }

        /// <inheritdoc/>
        [SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase", Justification = "Test repository normalizes slugs to lowercase invariant.")]
        public ValueTask<WorkspaceLoyaltyStoreItem?> GetItemBySlugAsync(
            Guid workspaceId,
            string slug,
            CancellationToken cancellationToken = default)
        {
            string normalized = slug.Trim().ToLowerInvariant();
            lock (this._lock)
            {
                return ValueTask.FromResult(this._items.Values.FirstOrDefault(
                    x => x.WorkspaceId == workspaceId && string.Equals(x.Slug, normalized, StringComparison.OrdinalIgnoreCase)));
            }
        }

        /// <inheritdoc/>
        [SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase", Justification = "Test repository normalizes slugs to lowercase invariant.")]
        public ValueTask<WorkspaceLoyaltyStoreItem> UpsertItemAsync(
            WorkspaceLoyaltyStoreItem item,
            CancellationToken cancellationToken = default)
        {
            lock (this._lock)
            {
                Guid id = item.Id == Guid.Empty ? Guid.CreateVersion7() : item.Id;
                DateTimeOffset now = timeProvider.GetUtcNow();
                WorkspaceLoyaltyStoreItem stored = new()
                {
                    Id = id,
                    WorkspaceId = item.WorkspaceId,
                    Slug = item.Slug.Trim().ToLowerInvariant(),
                    Title = item.Title.Trim(),
                    Description = item.Description ?? string.Empty,
                    ItemType = item.ItemType,
                    CostPoints = item.CostPoints,
                    GlobalCooldownSeconds = item.GlobalCooldownSeconds,
                    UserCooldownSeconds = item.UserCooldownSeconds,
                    MaxRedemptionsPerStream = item.MaxRedemptionsPerStream,
                    RoutineJson = string.IsNullOrEmpty(item.RoutineJson) ? "{}" : item.RoutineJson,
                    ActionTaskId = item.ActionTaskId,
                    SoundAssetKey = item.SoundAssetKey,
                    AlertTemplateText = item.AlertTemplateText,
                    CountdownTimerSlug = item.CountdownTimerSlug,
                    CountdownTimerIncreaseSeconds = item.CountdownTimerIncreaseSeconds,
                    RequireStreamLive = item.RequireStreamLive,
                    IsEnabled = item.IsEnabled,
                    CreatedAtUtc = item.CreatedAtUtc == default ? now : item.CreatedAtUtc,
                    UpdatedAtUtc = now,
                };
                this._items[id] = stored;
                return ValueTask.FromResult(stored);
            }
        }

        /// <inheritdoc/>
        public ValueTask DeleteItemAsync(Guid workspaceId, Guid itemId, CancellationToken cancellationToken = default)
        {
            lock (this._lock)
            {
                if (this._items.TryGetValue(itemId, out WorkspaceLoyaltyStoreItem? item) && item.WorkspaceId == workspaceId)
                {
                    _ = this._items.Remove(itemId);
                }
            }

            return ValueTask.CompletedTask;
        }

        /// <inheritdoc/>
        public ValueTask<WorkspaceLoyaltyRedemption> CreateRedemptionAsync(
            WorkspaceLoyaltyRedemption redemption,
            CancellationToken cancellationToken = default)
        {
            lock (this._lock)
            {
                Guid id = redemption.Id == Guid.Empty ? Guid.CreateVersion7() : redemption.Id;
                WorkspaceLoyaltyRedemption stored = new()
                {
                    Id = id,
                    WorkspaceId = redemption.WorkspaceId,
                    StoreItemId = redemption.StoreItemId,
                    ItemSlug = redemption.ItemSlug,
                    ItemTitle = redemption.ItemTitle,
                    PlatformId = redemption.PlatformId,
                    PlatformUserId = redemption.PlatformUserId,
                    RedeemerLogin = redemption.RedeemerLogin,
                    RedeemerDisplayName = redemption.RedeemerDisplayName,
                    CostPoints = redemption.CostPoints,
                    UserInput = redemption.UserInput,
                    StreamSessionId = redemption.StreamSessionId,
                    Status = redemption.Status,
                    CancellationReason = redemption.CancellationReason,
                    ModeratedByPanelUserId = redemption.ModeratedByPanelUserId,
                    RedeemedAtUtc = redemption.RedeemedAtUtc == default ? timeProvider.GetUtcNow() : redemption.RedeemedAtUtc,
                    ResolvedAtUtc = redemption.ResolvedAtUtc,
                };
                this._redemptions[id] = stored;
                return ValueTask.FromResult(CloneRedemption(stored));
            }
        }

        /// <inheritdoc/>
        public ValueTask<WorkspaceLoyaltyRedemption?> GetRedemptionByIdAsync(
            Guid workspaceId,
            Guid redemptionId,
            CancellationToken cancellationToken = default)
        {
            lock (this._lock)
            {
                return ValueTask.FromResult(
                    this._redemptions.TryGetValue(redemptionId, out WorkspaceLoyaltyRedemption? row) && row.WorkspaceId == workspaceId
                        ? CloneRedemption(row)
                        : null);
            }
        }

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<WorkspaceLoyaltyRedemption>> GetRedemptionsAsync(
            Guid workspaceId,
            LoyaltyRedemptionStatus? status = null,
            int limit = 100,
            CancellationToken cancellationToken = default)
        {
            lock (this._lock)
            {
                IReadOnlyList<WorkspaceLoyaltyRedemption> results =
                [
                    .. this._redemptions.Values
                        .Where(x => x.WorkspaceId == workspaceId && (!status.HasValue || x.Status == status.Value))
                        .OrderByDescending(static x => x.RedeemedAtUtc)
                        .Take(limit)
                        .Select(CloneRedemption),
                ];
                return ValueTask.FromResult(results);
            }
        }

        /// <inheritdoc/>
        public ValueTask<int> CountStreamRedemptionsAsync(
            Guid workspaceId,
            Guid storeItemId,
            Guid? streamSessionId,
            CancellationToken cancellationToken = default)
        {
            lock (this._lock)
            {
                int count = this._redemptions.Values.Count(x =>
                    x.WorkspaceId == workspaceId
                    && x.StoreItemId == storeItemId
                    && x.Status != LoyaltyRedemptionStatus.Refunded
                    && (!streamSessionId.HasValue || x.StreamSessionId == streamSessionId.Value));
                return ValueTask.FromResult(count);
            }
        }

        /// <inheritdoc/>
        public ValueTask<bool> TryTransitionRedemptionStatusAsync(
            Guid workspaceId,
            Guid redemptionId,
            LoyaltyRedemptionStatus expectedCurrentStatus,
            LoyaltyRedemptionStatus newStatus,
            string? cancellationReason = null,
            Guid? moderatedByPanelUserId = null,
            CancellationToken cancellationToken = default)
        {
            lock (this._lock)
            {
                if (!this._redemptions.TryGetValue(redemptionId, out WorkspaceLoyaltyRedemption? existing)
                    || existing.WorkspaceId != workspaceId
                    || existing.Status != expectedCurrentStatus)
                {
                    return ValueTask.FromResult(false);
                }

                existing.Status = newStatus;
                existing.CancellationReason = cancellationReason;
                existing.ModeratedByPanelUserId = moderatedByPanelUserId;
                existing.ResolvedAtUtc = timeProvider.GetUtcNow();
                return ValueTask.FromResult(true);
            }
        }

        /// <summary>
        /// Creates a snapshot copy of <paramref name="source"/> to prevent caller-side mutation leaks.
        /// </summary>
        private static WorkspaceLoyaltyRedemption CloneRedemption(WorkspaceLoyaltyRedemption source) =>
            new()
            {
                Id = source.Id,
                WorkspaceId = source.WorkspaceId,
                StoreItemId = source.StoreItemId,
                ItemSlug = source.ItemSlug,
                ItemTitle = source.ItemTitle,
                PlatformId = source.PlatformId,
                PlatformUserId = source.PlatformUserId,
                RedeemerLogin = source.RedeemerLogin,
                RedeemerDisplayName = source.RedeemerDisplayName,
                CostPoints = source.CostPoints,
                UserInput = source.UserInput,
                StreamSessionId = source.StreamSessionId,
                Status = source.Status,
                CancellationReason = source.CancellationReason,
                ModeratedByPanelUserId = source.ModeratedByPanelUserId,
                RedeemedAtUtc = source.RedeemedAtUtc,
                ResolvedAtUtc = source.ResolvedAtUtc,
            };
    }

    /// <summary>
    /// Thread-safe in-memory <see cref="IViewerProfileStore"/> test double.
    /// </summary>
    /// <param name="timeProvider">Time provider for profile updates.</param>
    private sealed class InMemoryViewerProfileStore(TimeProvider timeProvider) : IViewerProfileStore
    {
        /// <summary>
        /// Lock synchronizing atomic point checks and deductions.
        /// </summary>
        private readonly Lock _lock = new();

        /// <summary>
        /// Stored viewer profiles keyed by normalized <c>(WorkspaceId, PlatformId, PlatformUserId)</c>.
        /// </summary>
        private readonly Dictionary<(Guid WorkspaceId, string PlatformId, string PlatformUserId), ViewerLoyaltyProfile> _profiles = [];

        /// <summary>
        /// Seeds a viewer profile into memory.
        /// </summary>
        public void SeedProfile(ViewerLoyaltyProfile profile)
        {
            lock (this._lock)
            {
                this._profiles[NormalizeKey(profile.WorkspaceId, profile.PlatformId, profile.PlatformUserId)] = profile;
            }
        }

        /// <inheritdoc/>
        public ValueTask<ViewerLoyaltyProfile?> GetProfileAsync(Guid workspaceId, string platformId, string platformUserId, CancellationToken cancellationToken = default)
        {
            lock (this._lock)
            {
                return ValueTask.FromResult(this._profiles.GetValueOrDefault(NormalizeKey(workspaceId, platformId, platformUserId)));
            }
        }

        /// <inheritdoc/>
        public ValueTask<ViewerLoyaltyProfile?> GetProfileByLoginAsync(Guid workspaceId, string platformId, string login, CancellationToken cancellationToken = default)
        {
            string normalizedPlatform = NormalizePart(platformId);
            string normalizedLogin = NormalizePart(login);
            lock (this._lock)
            {
                return ValueTask.FromResult(this._profiles.Values.FirstOrDefault(p =>
                    p.WorkspaceId == workspaceId
                    && string.Equals(p.PlatformId, normalizedPlatform, StringComparison.Ordinal)
                    && string.Equals(p.LastKnownLogin, normalizedLogin, StringComparison.OrdinalIgnoreCase)));
            }
        }

        /// <inheritdoc/>
        public ValueTask<ViewerLoyaltyProfile> GetOrCreateProfileAsync(Guid workspaceId, string platformId, string platformUserId, string login, string displayName, CancellationToken cancellationToken = default)
        {
            (Guid, string, string) key = NormalizeKey(workspaceId, platformId, platformUserId);
            lock (this._lock)
            {
                ViewerLoyaltyProfile profile = this._profiles.TryGetValue(key, out ViewerLoyaltyProfile? existing)
                    ? existing with { LastKnownLogin = login, LastKnownDisplayName = displayName, UpdatedAtUtc = timeProvider.GetUtcNow() }
                    : new ViewerLoyaltyProfile(Guid.CreateVersion7(), workspaceId, key.Item2, key.Item3, login, displayName, 0, 0, 0, timeProvider.GetUtcNow());
                this._profiles[key] = profile;
                return ValueTask.FromResult(profile);
            }
        }

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<ViewerLoyaltyProfile>> GetTopByPointsAsync(Guid workspaceId, int count = 10, CancellationToken cancellationToken = default)
        {
            lock (this._lock)
            {
                return ValueTask.FromResult<IReadOnlyList<ViewerLoyaltyProfile>>(
                    [.. this._profiles.Values.Where(p => p.WorkspaceId == workspaceId).OrderByDescending(p => p.Points).Take(count)]);
            }
        }

        /// <inheritdoc/>
        public ValueTask<ViewerLoyaltyProfile> AdjustPointsAsync(Guid workspaceId, string platformId, string platformUserId, long delta, CancellationToken cancellationToken = default)
        {
            (Guid, string, string) key = NormalizeKey(workspaceId, platformId, platformUserId);
            lock (this._lock)
            {
                ViewerLoyaltyProfile updated = this._profiles.TryGetValue(key, out ViewerLoyaltyProfile? existing)
                    ? existing with { Points = existing.Points + delta, UpdatedAtUtc = timeProvider.GetUtcNow() }
                    : new ViewerLoyaltyProfile(Guid.CreateVersion7(), workspaceId, key.Item2, key.Item3, string.Empty, string.Empty, delta, 0, 0, timeProvider.GetUtcNow());
                this._profiles[key] = updated;
                return ValueTask.FromResult(updated);
            }
        }

        /// <inheritdoc/>
        public ValueTask<bool> TrySpendPointsAsync(Guid workspaceId, string platformId, string platformUserId, long cost, CancellationToken cancellationToken = default)
        {
            (Guid, string, string) key = NormalizeKey(workspaceId, platformId, platformUserId);
            lock (this._lock)
            {
                if (!this._profiles.TryGetValue(key, out ViewerLoyaltyProfile? existing) || existing.Points < cost)
                {
                    return ValueTask.FromResult(false);
                }

                this._profiles[key] = existing with { Points = existing.Points - cost, UpdatedAtUtc = timeProvider.GetUtcNow() };
                return ValueTask.FromResult(true);
            }
        }

        /// <inheritdoc/>
        public ValueTask AddWatchTimeAndXpAsync(Guid workspaceId, string platformId, string platformUserId, long watchTimeSecondsDelta, long chatXpDelta, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc/>
        public ValueTask FlushIdentityUpdatesAsync(IReadOnlyList<ViewerIdentityFlushItem> items, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc/>
        public ValueTask FlushTelemetryDeltasAsync(IReadOnlyList<ViewerTelemetryFlushItem> items, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc/>
        public ValueTask<FollowRecordResult> RecordFollowAsync(Guid workspaceId, string platformId, string platformUserId, string? login, string? displayName, DateTimeOffset followedAtUtc, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<bool> HasEverFollowedAsync(Guid workspaceId, string platformId, string platformUserId, CancellationToken cancellationToken = default) => ValueTask.FromResult(false);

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
        public ValueTask<Guid?> ResolveProfileIdAsync(Guid workspaceId, string platformId, string platformUserId, CancellationToken cancellationToken = default)
        {
            lock (this._lock)
            {
                return ValueTask.FromResult(this._profiles.TryGetValue(NormalizeKey(workspaceId, platformId, platformUserId), out ViewerLoyaltyProfile? profile) ? (Guid?)profile.Id : null);
            }
        }

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<WorkspaceViewerIdentity>> GetIdentitiesAsync(Guid workspaceId, Guid viewerProfileId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<WorkspaceViewerIdentity>>([]);

        /// <inheritdoc/>
        public ValueTask<WorkspaceViewerProfile?> GetCanonicalProfileAsync(Guid workspaceId, Guid viewerProfileId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<WorkspaceViewerProfile?>(null);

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

        /// <summary>
        /// Normalizes a composite viewer key.
        /// </summary>
        private static (Guid WorkspaceId, string PlatformId, string PlatformUserId) NormalizeKey(Guid workspaceId, string platformId, string platformUserId) =>
            (workspaceId, NormalizePart(platformId), NormalizePart(platformUserId));

        /// <summary>
        /// Normalizes a platform or user identifier part.
        /// </summary>
        [SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase", Justification = "Test store normalizes keys to lowercase invariant.")]
        private static string NormalizePart(string value) => value.Trim().ToLowerInvariant();
    }

    /// <summary>
    /// In-memory <see cref="ILoyaltySettingsStore"/> test double.
    /// </summary>
    private sealed class InMemoryLoyaltySettingsStore : ILoyaltySettingsStore
    {
        /// <summary>
        /// Stored workspace settings.
        /// </summary>
        private readonly Dictionary<Guid, WorkspaceLoyaltySettings> _settings = [];

        /// <summary>
        /// Inserts or replaces settings directly for test setup.
        /// </summary>
        public void UpsertDirect(WorkspaceLoyaltySettings settings) => this._settings[settings.WorkspaceId] = settings;

        /// <inheritdoc/>
        public ValueTask<WorkspaceLoyaltySettings?> GetAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._settings.GetValueOrDefault(workspaceId));

        /// <inheritdoc/>
        public ValueTask<WorkspaceLoyaltySettings> GetOrDefaultAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._settings.GetValueOrDefault(workspaceId) ?? new WorkspaceLoyaltySettings { WorkspaceId = workspaceId });

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<Guid>> GetAllEnabledWorkspaceIdsAsync(CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<Guid>>([.. this._settings.Values.Where(static s => s.IsLoyaltyEnabled).Select(static s => s.WorkspaceId)]);

        /// <inheritdoc/>
        public ValueTask<WorkspaceLoyaltySettings> UpsertAsync(WorkspaceLoyaltySettings settings, CancellationToken cancellationToken = default)
        {
            this._settings[settings.WorkspaceId] = settings;
            return ValueTask.FromResult(settings);
        }
    }

    /// <summary>
    /// Configurable stub <see cref="IActionFlowRunner"/> recording the last executed request.
    /// </summary>
    private sealed class StubActionFlowRunner : IActionFlowRunner
    {
        /// <summary>
        /// Gets or sets whether execution succeeds.
        /// </summary>
        public bool ShouldSucceed { get; set; } = true;

        /// <summary>
        /// Gets or sets the failure reason when <see cref="ShouldSucceed"/> is <see langword="false"/>.
        /// </summary>
        public string? FailureReason { get; set; }

        /// <summary>
        /// Gets the last received <see cref="ActionExecutionRequest"/>.
        /// </summary>
        public ActionExecutionRequest? LastRequest { get; private set; }

        /// <inheritdoc/>
        public ValueTask<ActionExecutionTrace> ExecuteAsync(ActionExecutionRequest request, CancellationToken cancellationToken = default)
        {
            this.LastRequest = request;
            return ValueTask.FromResult(new ActionExecutionTrace(
                Guid.CreateVersion7(),
                this.ShouldSucceed,
                TotalExecutedSteps: 1,
                TimeSpan.FromMilliseconds(5),
                [],
                request.InitialVariables ?? new Dictionary<string, string>(),
                [],
                this.ShouldSucceed ? null : this.FailureReason));
        }
    }

    /// <summary>
    /// Recording <see cref="IOverlayAlertDispatcher"/> test double.
    /// </summary>
    private sealed class RecordingOverlayDispatcher : IOverlayAlertDispatcher
    {
        /// <summary>
        /// Gets recorded sound hook dispatches.
        /// </summary>
        public List<(Guid WorkspaceId, string Hook)> Sounds { get; } = [];

        /// <summary>
        /// Gets recorded alert text dispatches.
        /// </summary>
        public List<(Guid WorkspaceId, string Message)> AlertTexts { get; } = [];

        /// <inheritdoc/>
        public ValueTask DispatchAlertAsync(
            Guid workspaceId,
            string file,
            double durationSeconds = 5,
            double volume = 1,
            string? css = null,
            string? message = null,
            CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc/>
        public ValueTask DispatchAlertTextAsync(
            Guid workspaceId,
            string message,
            double durationSeconds = 5,
            string? css = null,
            CancellationToken cancellationToken = default)
        {
            this.AlertTexts.Add((workspaceId, message));
            return ValueTask.CompletedTask;
        }

        /// <inheritdoc/>
        public ValueTask DispatchSoundAsync(
            Guid workspaceId,
            string hook,
            double volume = 1,
            CancellationToken cancellationToken = default)
        {
            this.Sounds.Add((workspaceId, hook));
            return ValueTask.CompletedTask;
        }
    }

    /// <summary>
    /// Configurable stub <see cref="ILoyaltyStoreCountdownTimerHandler"/> test double.
    /// </summary>
    private sealed class StubCountdownTimerHandler : ILoyaltyStoreCountdownTimerHandler
    {
        /// <summary>
        /// Gets or sets whether timer increase requests are accepted.
        /// </summary>
        public bool Accepted { get; set; } = true;

        /// <summary>
        /// Gets or sets the optional rejection reason.
        /// </summary>
        public string? RejectionReason { get; set; }

        /// <summary>
        /// Gets the last timer slug requested.
        /// </summary>
        public string? LastTimerSlug { get; private set; }

        /// <summary>
        /// Gets the last increase duration requested.
        /// </summary>
        public TimeSpan? LastDuration { get; private set; }

        /// <inheritdoc/>
        public ValueTask<CountdownTimerIncreaseResult> TryIncreaseTimerAsync(
            Guid workspaceId,
            string timerSlug,
            TimeSpan increaseDuration,
            string platformId,
            string platformUserId,
            string displayName,
            CancellationToken cancellationToken = default)
        {
            this.LastTimerSlug = timerSlug;
            this.LastDuration = increaseDuration;
            return ValueTask.FromResult(new CountdownTimerIncreaseResult(this.Accepted, this.RejectionReason));
        }
    }

    /// <summary>
    /// Minimal <see cref="IPluginContext"/> test double.
    /// </summary>
    /// <param name="services">The service provider exposed to plugins.</param>
    private sealed class TestPluginContext(IServiceProvider services) : IPluginContext
    {
        /// <inheritdoc/>
        public IServiceProvider Services => services;

        /// <inheritdoc/>
        public static string PluginId => "core.loyalty";

        /// <inheritdoc/>
        public IPluginHostEnvironment HostEnvironment { get; } =
            new PluginHostEnvironment("StreamActions.Core", new DefaultNodeTopology(new NodeBootstrapOptions()));

        public IEventBus EventBus => throw new NotImplementedException();

        public ILoggerFactory LoggerFactory => throw new NotImplementedException();
    }
}
