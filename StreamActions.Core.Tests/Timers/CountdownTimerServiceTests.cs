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
using StreamActions.Core.Entities.Features;
using StreamActions.Core.Events;
using StreamActions.Core.Loyalty;
using StreamActions.Core.Overlays;
using StreamActions.Core.Templates;
using StreamActions.Core.Tests.Templates;
using StreamActions.Core.Timers;
using Xunit;

namespace StreamActions.Core.Tests.Timers;

/// <summary>
/// Comprehensive <see cref="FakeTimeProvider"/> unit tests for <see cref="CountdownTimerService"/>,
/// zero-crossing modes, <c>{timer}</c> AST tag evaluation, cumulative cap enforcement,
/// Channel Point / Loyalty Store auto-refunds, platform/SimulcastPeer rules, rounding,
/// deduplication, smart stream-session buffering, and <see cref="PlatformEventCoordinator"/> integration.
/// </summary>
public sealed class CountdownTimerServiceTests
{
    #region ZeroModesAndTimerTag

    /// <summary>
    /// Verifies all 5 <see cref="CountdownTimerZeroMode"/> modes, <c>HH:MM:SS</c> >=24h formatting,
    /// <c>{countdown}</c>/<c>{timeleft}</c> template placeholders, and <c>{timer "&lt;nameOrSlug&gt;"}</c> AST tag output.
    /// </summary>
    [Fact]
    [Trait("Member", "FormatDisplay")]
    public async Task AllFiveZeroModesAndTimerTagEvaluateDeterministicallyWithFakeTimeProvider()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        FakeTimeProvider fakeTime = new(new DateTimeOffset(2026, 12, 19, 12, 0, 0, TimeSpan.Zero));
        Guid workspaceId = Guid.NewGuid();
        using CountdownTimerService service = new(timeProvider: fakeTime);

        WorkspaceCountdownTimer stopTimer = await service.CreateTimerAsync(
            new CreateCountdownTimerRequest(
                workspaceId,
                "Stop Timer",
                "stop-timer",
                InitialDurationSeconds: 10,
                DisplayTemplate: "Left: {TIMELEFT}",
                ZeroMode: CountdownTimerZeroMode.StopOnZero),
            ct);

        WorkspaceCountdownTimer blankTimer = await service.CreateTimerAsync(
            new CreateCountdownTimerRequest(
                workspaceId,
                "Blank Timer",
                "blank-timer",
                InitialDurationSeconds: 10,
                ZeroMode: CountdownTimerZeroMode.BlankOnZero),
            ct);

        WorkspaceCountdownTimer customTimer = await service.CreateTimerAsync(
            new CreateCountdownTimerRequest(
                workspaceId,
                "Custom Timer",
                "custom-timer",
                InitialDurationSeconds: 10,
                DisplayTemplate: "T-{countdown}",
                ZeroMode: CountdownTimerZeroMode.CustomTextOnZero,
                ZeroCustomText: "TIME IS UP!"),
            ct);

        WorkspaceCountdownTimer resumeTimer = await service.CreateTimerAsync(
            new CreateCountdownTimerRequest(
                workspaceId,
                "Resume Timer",
                "resume-timer",
                InitialDurationSeconds: 10,
                ZeroMode: CountdownTimerZeroMode.StopOnZeroAllowTriggeredResume),
            ct);

        WorkspaceCountdownTimer negativeTimer = await service.CreateTimerAsync(
            new CreateCountdownTimerRequest(
                workspaceId,
                "Negative Timer",
                "negative-timer",
                InitialDurationSeconds: 10,
                ZeroMode: CountdownTimerZeroMode.AllowNegative),
            ct);

        WorkspaceCountdownTimer marathonTimer = await service.CreateTimerAsync(
            new CreateCountdownTimerRequest(
                workspaceId,
                "Marathon Timer",
                "marathon",
                InitialDurationSeconds: (25 * 3600) + 61),
            ct);

        _ = await service.StartAsync(workspaceId, stopTimer.Id, ct);
        _ = await service.StartAsync(workspaceId, blankTimer.Id, ct);
        _ = await service.StartAsync(workspaceId, customTimer.Id, ct);
        _ = await service.StartAsync(workspaceId, resumeTimer.Id, ct);
        _ = await service.StartAsync(workspaceId, negativeTimer.Id, ct);

        // Advance 15 seconds past zero (all 10s timers hit 0 at +10s).
        fakeTime.Advance(TimeSpan.FromSeconds(15));
        _ = await service.ProcessDueTransitionsAsync(ct);

        // 1. StopOnZero latches at 00:00:00 and ignores subsequent triggers.
        CountdownTimerTriggerOutcome stopTrigger = await service.TriggerExternalAsync(
            new ExternalCountdownTimerTriggerRequest(workspaceId, "stop-timer", IncreaseSeconds: 30),
            ct);
        _ = stopTrigger.Accepted.Should().BeFalse();

        // 2. StopOnZeroAllowTriggeredResume stopped at 00:00:00 and auto-resumes on valid trigger.
        CountdownTimerSnapshot? resumeAtZero = await service.GetTimerByIdAsync(workspaceId, resumeTimer.Id, ct);
        _ = resumeAtZero!.Timer.RunStatus.Should().Be(CountdownTimerRunStatus.Stopped);
        _ = resumeAtZero.FormattedDisplayText.Should().Be("00:00:00");

        CountdownTimerTriggerOutcome resumed = await service.TriggerExternalAsync(
            new ExternalCountdownTimerTriggerRequest(workspaceId, "resume-timer", IncreaseSeconds: 45),
            ct);
        _ = resumed.Accepted.Should().BeTrue();
        _ = resumed.Snapshot!.Timer.RunStatus.Should().Be(CountdownTimerRunStatus.Running);
        _ = resumed.Snapshot.FormattedRemaining.Should().Be("00:00:45");

        fakeTime.Advance(TimeSpan.FromSeconds(5));

        TagEvaluationDependencies deps = new()
        {
            CountdownTimerService = service,
            TimeProvider = fakeTime,
        };
        TagRegistry registry = CoreTagRegistryFactory.CreateDefaultRegistry();
        ChatCommand msg = TemplateTestHarness.CreateChatCommand(workspaceId: workspaceId);

        _ = (await EvaluateTagAsync("{timer \"Stop Timer\"}", msg, registry, deps, fakeTime, ct)).Should().Be("Left: 00:00:00");
        _ = (await EvaluateTagAsync("{timer \"blank-timer\"}", msg, registry, deps, fakeTime, ct)).Should().Be(string.Empty);
        _ = (await EvaluateTagAsync("{timer \"custom-timer\"}", msg, registry, deps, fakeTime, ct)).Should().Be("TIME IS UP!");
        _ = (await EvaluateTagAsync("{timer \"resume-timer\"}", msg, registry, deps, fakeTime, ct)).Should().Be("00:00:40");
        _ = (await EvaluateTagAsync("{timer \"negative-timer\"}", msg, registry, deps, fakeTime, ct)).Should().Be("-00:00:10");
        _ = (await EvaluateTagAsync("{timer \"marathon\"}", msg, registry, deps, fakeTime, ct)).Should().Be("25:01:01");
    }

    #endregion

    #region CumulativeCapAndAutoRefunds

    /// <summary>
    /// Verifies that <see cref="WorkspaceCountdownTimer.MaxTotalDurationSeconds"/> enforces cumulative total duration
    /// (<c>InitialDurationSeconds + CumulativeNetIncreaseSeconds</c>) rather than remaining balance,
    /// and automatically refunds both Channel Point and Loyalty Store redemptions when capped or rejected.
    /// </summary>
    [Fact]
    [Trait("Member", "HandleChannelPointRedemptionAsync")]
    public async Task CumulativeCapEnforcesTotalAddedAndAutoRefundsChannelPointsAndLoyaltyStore()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        FakeTimeProvider fakeTime = new(new DateTimeOffset(2026, 12, 19, 12, 0, 0, TimeSpan.Zero));
        Guid workspaceId = Guid.NewGuid();
        using CountdownTimerService timerService = new(timeProvider: fakeTime);

        // Initial 300s, Cap 420s -> only 120s of cumulative net increase headroom regardless of elapsed time.
        WorkspaceCountdownTimer timer = await timerService.CreateTimerAsync(
            new CreateCountdownTimerRequest(
                workspaceId,
                "Subathon",
                "subathon",
                InitialDurationSeconds: 300,
                MaxTotalDurationSeconds: 420),
            ct);

        string cpRewardId = Guid.CreateVersion7().ToString();
        string cpRedemptionId1 = Guid.CreateVersion7().ToString();
        string cpRedemptionId2 = Guid.CreateVersion7().ToString();

        _ = await timerService.UpsertPlatformTriggerAsync(
            workspaceId,
            timer.Id,
            "twitch",
            isEnabled: true,
            new CountdownTimerPlatformTriggerConfig
            {
                ChannelPointRewards =
                [
                    new CountdownTimerChannelPointRewardRule
                    {
                        RewardId = cpRewardId,
                        RewardTitle = "Add 60s",
                        IncreaseSeconds = 60,
                        IsEnabled = true,
                    },
                ],
            },
            ct);

        _ = await timerService.StartAsync(workspaceId, timer.Id, ct);

        // Run for 200 seconds so remaining balance is 100s, while cumulative total is still 300s (120s headroom).
        fakeTime.Advance(TimeSpan.FromSeconds(200));

        // 1. External trigger for +90s -> accepted, 30s headroom left.
        CountdownTimerTriggerOutcome ext1 = await timerService.TriggerExternalAsync(
            new ExternalCountdownTimerTriggerRequest(workspaceId, "subathon", "Deck", "Alice", IncreaseSeconds: 90),
            ct);
        _ = ext1.Accepted.Should().BeTrue();
        _ = ext1.AppliedDeltaSeconds.Should().Be(90);
        _ = ext1.WasClamped.Should().BeFalse();
        _ = ext1.Snapshot!.RemainingCapHeadroomSeconds.Should().Be(30);

        // 2. Channel point +60s -> clamped to remaining 30s headroom (cumulative hits 420s cap).
        RecordingChannelPointUpdater cpUpdater = new();
        CountdownTimerChannelPointHandler cpHandler = new(timerService);
        ChannelPointRedemptionLifecycleService cpLifecycle = new(
            updaters: [cpUpdater],
            handlers: [cpHandler],
            timeProvider: fakeTime);

        ChannelPointRedemptionLifecycleResult cpFirst = await cpLifecycle.ProcessRedemptionAsync(
            new ChannelPointRedemptionRequestedEvent(
                workspaceId, "twitch", "ch1", cpRedemptionId1, cpRewardId, "Add 60s", 500, null, "u1", "bob", "Bob", null, fakeTime.GetUtcNow()),
            cancellationToken: ct);
        _ = cpFirst.Fulfilled.Should().BeTrue();
        _ = cpUpdater.Updates.Should().ContainSingle(static u => u.Fulfill);

        // 3. Channel point +60s when cap is 0 headroom -> handler returns Handled:true, Succeeded:false -> auto-refund (CANCELED).
        ChannelPointRedemptionLifecycleResult cpSecond = await cpLifecycle.ProcessRedemptionAsync(
            new ChannelPointRedemptionRequestedEvent(
                workspaceId, "twitch", "ch1", cpRedemptionId2, cpRewardId, "Add 60s", 500, null, "u1", "bob", "Bob", null, fakeTime.GetUtcNow()),
            cancellationToken: ct);
        _ = cpSecond.Fulfilled.Should().BeFalse();
        _ = cpSecond.Outcome.Should().Be(ChannelPointRedemptionOutcome.CanceledHandlerRejected);
        _ = cpUpdater.Updates.Should().HaveCount(2);
        _ = cpUpdater.Updates[1].Fulfill.Should().BeFalse();

        // 4. Loyalty Store redemption when cap is 0 headroom -> auto-refunded.
        InMemoryLoyaltyRepo loyaltyRepo = new();
        InMemoryProfileStore profileStore = new(fakeTime);
        profileStore.Seed(workspaceId, "twitch", "u1", "bob", "Bob", 1000);
        using LoyaltyStoreService loyaltyStore = new(
            loyaltyRepo,
            profileStore,
            countdownTimerHandler: new CountdownTimerLoyaltyStoreHandler(timerService),
            timeProvider: fakeTime);
        _ = await loyaltyStore.SaveItemAsync(new WorkspaceLoyaltyStoreItem
        {
            WorkspaceId = workspaceId,
            Slug = "add-time",
            Title = "Add Time",
            ItemType = LoyaltyStoreItemType.CountdownTimerIncrease,
            CostPoints = 250,
            CountdownTimerSlug = "subathon",
            CountdownTimerIncreaseSeconds = 60,
            IsEnabled = true,
        }, ct);

        LoyaltyRedemptionResult storeRejected = await loyaltyStore.RedeemAsync(
            new LoyaltyRedemptionRequest(workspaceId, "twitch", "u1", "bob", "Bob", "add-time"),
            ct);
        _ = storeRejected.Succeeded.Should().BeFalse();
        _ = storeRejected.Outcome.Should().Be(LoyaltyRedemptionOutcome.CountdownTimerRejected);
        _ = storeRejected.PointsRefunded.Should().BeTrue();
        _ = storeRejected.RemainingBalance.Should().Be(1000L);
    }

    #endregion

    #region PlatformRulesAndDeduplication

    /// <summary>
    /// Verifies per-platform and <c>SimulcastPeer</c> trigger rules: direct vs separately configured gifted Tier 1/2/3 subs,
    /// <c>subscribe</c> vs <c>resub</c> deduplication per recipient while allowing multiple gift batches from the same gifter,
    /// and permanent follow deduplication via <see cref="IViewerProfileService.HasEverFollowedAsync"/> and <see cref="PlatformEventCoordinator"/>.
    /// </summary>
    [Fact]
    [Trait("Member", "HandlePlatformEventAsync")]
    public async Task PlatformAndSimulcastPeerTriggersHonorTierSeparateGiftsAndDeduplication()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        FakeTimeProvider fakeTime = new(new DateTimeOffset(2026, 12, 19, 12, 0, 0, TimeSpan.Zero));
        Guid workspaceId = Guid.NewGuid();
        InMemoryProfileStore profileStore = new(fakeTime);
        profileStore.Seed(workspaceId, "twitch", "repeat-follower", "repeat", "Repeat", 0, hasEverFollowed: true);
        ViewerProfileService profileService = new(profileStore, timeProvider: fakeTime);

        using CountdownTimerService service = new(
            viewerProfileService: profileService,
            timeProvider: fakeTime);

        WorkspaceCountdownTimer timer = await service.CreateTimerAsync(
            new CreateCountdownTimerRequest(workspaceId, "Simulcast Timer", "sim", InitialDurationSeconds: 1000),
            ct);

        // Twitch primary: separate gifted sub amounts.
        _ = await service.UpsertPlatformTriggerAsync(
            workspaceId,
            timer.Id,
            "twitch",
            isEnabled: true,
            new CountdownTimerPlatformTriggerConfig
            {
                FollowIncreaseSeconds = 15,
                DirectSubTierSeconds = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase)
                {
                    ["1000"] = 60,
                    ["2000"] = 120,
                    ["3000"] = 300,
                },
                UseSeparateGiftedSubAmounts = true,
                GiftedSubTierSeconds = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase)
                {
                    ["1000"] = 45,
                    ["2000"] = 90,
                    ["3000"] = 180,
                },
            },
            ct);

        // SimulcastPeer (YouTube): shared direct & gifted sub amounts.
        _ = await service.UpsertPlatformTriggerAsync(
            workspaceId,
            timer.Id,
            "youtube",
            isEnabled: true,
            new CountdownTimerPlatformTriggerConfig
            {
                FollowIncreaseSeconds = 10,
                DirectSubTierSeconds = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase)
                {
                    ["1000"] = 50,
                },
                UseSeparateGiftedSubAmounts = false,
            },
            ct);

        _ = await service.StartAsync(workspaceId, timer.Id, ct);

        // 1. Personal subscribe + resub for same Twitch recipient -> resub deduplicated.
        CountdownTimerPlatformEventBatchResult sub1 = await service.HandlePlatformEventAsync(
            new CountdownTimerPlatformEventRequest(workspaceId, "twitch", "subscribe", ActorUserId: "u1", ActorDisplayName: "Alice", Tier: "1000"),
            ct);
        _ = sub1.AffectedTimerCount.Should().Be(1);
        _ = sub1.Outcomes[0].AppliedDeltaSeconds.Should().Be(60);

        CountdownTimerPlatformEventBatchResult resubSame = await service.HandlePlatformEventAsync(
            new CountdownTimerPlatformEventRequest(workspaceId, "twitch", "resub", ActorUserId: "u1", ActorDisplayName: "Alice", Tier: "1000"),
            ct);
        _ = resubSame.AffectedTimerCount.Should().Be(0);
        _ = resubSame.Outcomes[0].WasDeduplicated.Should().BeTrue();

        // 2. Two gift sub batches from same gifter -> neither blocked; uses GiftedSubTierSeconds (Tier 2 = 90s * count).
        CountdownTimerPlatformEventBatchResult giftBatch1 = await service.HandlePlatformEventAsync(
            new CountdownTimerPlatformEventRequest(workspaceId, "twitch", "gift_sub", ActorUserId: "gifter1", ActorDisplayName: "Gifter", Tier: "2000", GiftCount: 3),
            ct);
        _ = giftBatch1.Outcomes[0].AppliedDeltaSeconds.Should().Be(270);

        CountdownTimerPlatformEventBatchResult giftBatch2 = await service.HandlePlatformEventAsync(
            new CountdownTimerPlatformEventRequest(workspaceId, "twitch", "gift_sub", ActorUserId: "gifter1", ActorDisplayName: "Gifter", Tier: "3000", GiftCount: 2),
            ct);
        _ = giftBatch2.Outcomes[0].AppliedDeltaSeconds.Should().Be(360);

        // 3. SimulcastPeer (YouTube) gifted subs fall back to DirectSubTierSeconds when UseSeparateGiftedSubAmounts == false.
        CountdownTimerPlatformEventBatchResult ytGift = await service.HandlePlatformEventAsync(
            new CountdownTimerPlatformEventRequest(workspaceId, "youtube", "gift_sub", ActorUserId: "yt-g1", ActorDisplayName: "YT Gifter", Tier: "1000", GiftCount: 2),
            ct);
        _ = ytGift.Outcomes[0].AppliedDeltaSeconds.Should().Be(100);

        // 4. Permanent follow dedup: viewer who already followed previously is blocked; brand-new follower counts once.
        CountdownTimerPlatformEventBatchResult repeatFollow = await service.HandlePlatformEventAsync(
            new CountdownTimerPlatformEventRequest(workspaceId, "twitch", "follow", ActorUserId: "repeat-follower", ActorDisplayName: "Repeat"),
            ct);
        _ = repeatFollow.AffectedTimerCount.Should().Be(0);
        _ = repeatFollow.Outcomes[0].WasDeduplicated.Should().BeTrue();

        CountdownTimerPlatformEventBatchResult newFollow1 = await service.HandlePlatformEventAsync(
            new CountdownTimerPlatformEventRequest(workspaceId, "twitch", "follow", ActorUserId: "new-follower", ActorDisplayName: "Newbie"),
            ct);
        _ = newFollow1.Outcomes[0].AppliedDeltaSeconds.Should().Be(15);

        CountdownTimerPlatformEventBatchResult newFollow2 = await service.HandlePlatformEventAsync(
            new CountdownTimerPlatformEventRequest(workspaceId, "twitch", "follow", ActorUserId: "new-follower", ActorDisplayName: "Newbie"),
            ct);
        _ = newFollow2.AffectedTimerCount.Should().Be(0);
        _ = newFollow2.Outcomes[0].WasDeduplicated.Should().BeTrue();

        // Total: 1000 + 60 + 270 + 360 + 100 + 15 = 1805
        CountdownTimerSnapshot? finalSnap = await service.GetTimerByIdAsync(workspaceId, timer.Id, ct);
        _ = finalSnap!.RemainingSeconds.Should().Be(1805);
    }

    /// <summary>
    /// Verifies <see cref="PlatformEventCoordinator"/> Step 2 ledger-immediate hooks: first follow adds time even after
    /// <see cref="IViewerProfileService.RecordFollowAsync"/> runs, while repeat follow is blocked, and cheer/tip/subs flow immediately.
    /// </summary>
    [Fact]
    [Trait("Member", "ProcessEventAsync")]
    public async Task PlatformEventCoordinatorStep2HooksHonorIsFirstEverFollowAndImmediateEvents()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        FakeTimeProvider fakeTime = new(new DateTimeOffset(2026, 12, 19, 12, 0, 0, TimeSpan.Zero));
        Guid workspaceId = Guid.NewGuid();
        InMemoryProfileStore profileStore = new(fakeTime);
        ViewerProfileService profileService = new(profileStore, timeProvider: fakeTime);
        using CountdownTimerService timerService = new(viewerProfileService: profileService, timeProvider: fakeTime);

        WorkspaceCountdownTimer timer = await timerService.CreateTimerAsync(
            new CreateCountdownTimerRequest(workspaceId, "Main", "main", InitialDurationSeconds: 100),
            ct);
        _ = await timerService.UpsertPlatformTriggerAsync(
            workspaceId,
            timer.Id,
            "twitch",
            isEnabled: true,
            new CountdownTimerPlatformTriggerConfig
            {
                FollowIncreaseSeconds = 30,
                BitsRule = new CountdownTimerAmountRule
                {
                    Enabled = true,
                    UnitQuantity = 100m,
                    IncreaseSeconds = 20,
                    MinimumAmount = 100m,
                    CalculationMode = CountdownTimerCalculationMode.PerEach,
                },
            },
            ct);
        _ = await timerService.StartAsync(workspaceId, timer.Id, ct);

        using InMemoryEventBus bus = new(NullLogger<InMemoryEventBus>.Instance);
        using GiftSubDebounceAggregator giftAgg = new(fakeTime);
        PlatformEventCoordinator coordinator = new(
            new EventReplayDeduplicationService(timeProvider: fakeTime),
            new InMemoryAnnouncementQueueService(timeProvider: fakeTime),
            giftAgg,
            eventBus: bus,
            timeProvider: fakeTime,
            viewerProfileService: profileService,
            countdownTimerService: timerService);

        // First-ever follow -> RecordFollowAsync returns IsFirstEverFollow=true -> timer adds 30s.
        _ = await coordinator.ProcessEventAsync(
            new NormalizedPlatformEvent(workspaceId, "twitch", PlatformEventOrigin.Primary, "c1", "chan", "msg-f1", "follow", "f-user-1", "fuser", "FUser"),
            ct);
        _ = (await timerService.GetTimerByIdAsync(workspaceId, timer.Id, ct))!.RemainingSeconds.Should().Be(130);

        // Repeat follow (different message id, same user after unfollow/refollow) -> IsFirstEverFollow=false -> blocked!
        _ = await coordinator.ProcessEventAsync(
            new NormalizedPlatformEvent(workspaceId, "twitch", PlatformEventOrigin.Primary, "c1", "chan", "msg-f2", "follow", "f-user-1", "fuser", "FUser"),
            ct);
        _ = (await timerService.GetTimerByIdAsync(workspaceId, timer.Id, ct))!.RemainingSeconds.Should().Be(130);

        // Cheer 250 bits -> PerEach 100 bits = +20s -> 2 * 20 = +40s.
        _ = await coordinator.ProcessEventAsync(
            new NormalizedPlatformEvent(
                workspaceId, "twitch", PlatformEventOrigin.Primary, "c1", "chan", "msg-c1", "cheer", "c-user", "cheerer", "Cheerer",
                Metadata: new Dictionary<string, string> { ["bits"] = "250" }),
            ct);
        _ = (await timerService.GetTimerByIdAsync(workspaceId, timer.Id, ct))!.RemainingSeconds.Should().Be(170);
    }

    #endregion

    #region CalculationRoundingAndCurrencyModes

    /// <summary>
    /// Verifies <see cref="CountdownTimerCalculationMode.PerEach"/> vs <see cref="CountdownTimerCalculationMode.DivisionRounding"/>
    /// across all 4 rounding modes (<c>Floor</c>, <c>Ceiling</c>, <c>HalfUp</c>, <c>HalfEven</c>),
    /// <see cref="CountdownTimerCurrencyMode.ConvertToTargetCurrency"/> vs <see cref="CountdownTimerCurrencyMode.NoConversion"/>,
    /// and <c>MinimumAmount</c> filtering.
    /// </summary>
    [Theory]
    [Trait("Member", "HandlePlatformEventAsync")]
    [InlineData(CountdownTimerCalculationMode.PerEach, CountdownTimerRoundingMode.Floor, CountdownTimerCurrencyMode.ConvertToTargetCurrency, 10)] // 5 EUR = 6 USD -> floor(6/4)*10 = 10s
    [InlineData(CountdownTimerCalculationMode.DivisionRounding, CountdownTimerRoundingMode.Floor, CountdownTimerCurrencyMode.ConvertToTargetCurrency, 15)] // (6/4)*10 = 15s
    [InlineData(CountdownTimerCalculationMode.DivisionRounding, CountdownTimerRoundingMode.Floor, CountdownTimerCurrencyMode.NoConversion, 12)] // (5/4)*10 = 12.5 -> floor 12s
    [InlineData(CountdownTimerCalculationMode.DivisionRounding, CountdownTimerRoundingMode.Ceiling, CountdownTimerCurrencyMode.NoConversion, 13)] // 12.5 -> ceiling 13s
    [InlineData(CountdownTimerCalculationMode.DivisionRounding, CountdownTimerRoundingMode.HalfUp, CountdownTimerCurrencyMode.NoConversion, 13)] // 12.5 -> awayFromZero 13s
    [InlineData(CountdownTimerCalculationMode.DivisionRounding, CountdownTimerRoundingMode.HalfEven, CountdownTimerCurrencyMode.NoConversion, 12)] // 12.5 -> toEven 12s
    public async Task CalculationAndCurrencyModesProduceExactExpectedSeconds(
        CountdownTimerCalculationMode calcMode,
        CountdownTimerRoundingMode roundingMode,
        CountdownTimerCurrencyMode currencyMode,
        long expectedAddedSeconds)
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        FakeTimeProvider fakeTime = new(new DateTimeOffset(2026, 12, 19, 12, 0, 0, TimeSpan.Zero));
        Guid workspaceId = Guid.NewGuid();
        StubExchangeRateService fxService = new(rateEurToUsd: 1.2m);
        using CountdownTimerService service = new(currencyExchangeRateService: fxService, timeProvider: fakeTime);

        WorkspaceCountdownTimer timer = await service.CreateTimerAsync(
            new CreateCountdownTimerRequest(workspaceId, "Rounding Test", "rounding", InitialDurationSeconds: 100),
            ct);
        _ = await service.UpsertPlatformTriggerAsync(
            workspaceId,
            timer.Id,
            "streamelements",
            isEnabled: true,
            new CountdownTimerPlatformTriggerConfig
            {
                TipRule = new CountdownTimerAmountRule
                {
                    Enabled = true,
                    UnitQuantity = 4m,
                    IncreaseSeconds = 10,
                    MinimumAmount = 5m,
                    CalculationMode = calcMode,
                    RoundingMode = roundingMode,
                    CurrencyMode = currencyMode,
                    TargetCurrency = "USD",
                },
            },
            ct);
        _ = await service.StartAsync(workspaceId, timer.Id, ct);

        // Below minimum (3 EUR -> 3.6 USD < 5 USD minimum) -> ignored.
        CountdownTimerPlatformEventBatchResult belowMin = await service.HandlePlatformEventAsync(
            new CountdownTimerPlatformEventRequest(workspaceId, "streamelements", "tip", Amount: 3m, Currency: "EUR"),
            ct);
        _ = belowMin.AffectedTimerCount.Should().Be(0);

        // 5 EUR -> 6 USD (or raw 5 under NoConversion).
        CountdownTimerPlatformEventBatchResult result = await service.HandlePlatformEventAsync(
            new CountdownTimerPlatformEventRequest(workspaceId, "streamelements", "tip", Amount: 5m, Currency: "EUR"),
            ct);
        _ = result.AffectedTimerCount.Should().Be(1);
        _ = result.Outcomes[0].AppliedDeltaSeconds.Should().Be(expectedAddedSeconds);
    }

    #endregion

    #region SmartInUseDetectionAndHostedService

    /// <summary>
    /// Verifies smart 30-minute pre-stream buffering, <c>StartAsync</c> application, <c>ResetAsync</c> + <c>StartAsync</c>
    /// re-application within 30 minutes, <c>DeleteTriggerHistoryAsync</c> clearing the buffer, and 30-minute expiration
    /// into <see cref="CountdownTimerSessionState.DormantForStream"/>.
    /// </summary>
    [Fact]
    [Trait("Member", "HandlePlatformEventAsync")]
    public async Task SmartDetectionPreStreamBufferStartResetReapplyDeleteAndDormantWorksAcrossTimeProviderWindows()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        FakeTimeProvider fakeTime = new(new DateTimeOffset(2026, 12, 19, 12, 0, 0, TimeSpan.Zero));
        Guid workspaceId = Guid.NewGuid();
        using CountdownTimerService service = new(timeProvider: fakeTime);

        WorkspaceCountdownTimer timer = await service.CreateTimerAsync(
            new CreateCountdownTimerRequest(workspaceId, "Smart Timer", "smart", InitialDurationSeconds: 600),
            ct);
        _ = await service.UpsertPlatformTriggerAsync(
            workspaceId,
            timer.Id,
            "twitch",
            isEnabled: true,
            new CountdownTimerPlatformTriggerConfig
            {
                DirectSubTierSeconds = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase) { ["1000"] = 60 },
            },
            ct);

        // 1. stream.online -> enters PreStreamBuffering.
        _ = await service.HandlePlatformEventAsync(
            new CountdownTimerPlatformEventRequest(workspaceId, "twitch", "stream.online"),
            ct);
        _ = (await service.GetTimerByIdAsync(workspaceId, timer.Id, ct))!.Timer.SessionState
            .Should().Be(CountdownTimerSessionState.PreStreamBuffering);

        // 2. Trigger during first 30m -> buffered (WasBuffered=true), base remaining untouched.
        fakeTime.Advance(TimeSpan.FromMinutes(5));
        CountdownTimerPlatformEventBatchResult bufferedSub = await service.HandlePlatformEventAsync(
            new CountdownTimerPlatformEventRequest(workspaceId, "twitch", "subscribe", ActorUserId: "sub1", ActorDisplayName: "Sub1", Tier: "1000"),
            ct);
        _ = bufferedSub.Outcomes[0].WasBuffered.Should().BeTrue();
        _ = (await service.GetTimerByIdAsync(workspaceId, timer.Id, ct))!.RemainingSeconds.Should().Be(600);
        IReadOnlyList<WorkspaceCountdownTimerHistoryEntry> history = await service.GetTriggerHistoryAsync(workspaceId, timer.Id, cancellationToken: ct);
        _ = history.Should().ContainSingle().Which.WasBuffered.Should().BeTrue();

        // 3. StartAsync -> marks ActiveInUse and applies buffered +60s -> 660s.
        CountdownTimerSnapshot started = await service.StartAsync(workspaceId, timer.Id, ct);
        _ = started.Timer.SessionState.Should().Be(CountdownTimerSessionState.ActiveInUse);
        _ = started.RemainingSeconds.Should().Be(660);

        // 4. ResetAsync followed by StartAsync within 30m -> resets to 600s and re-applies buffered +60s -> 660s!
        fakeTime.Advance(TimeSpan.FromMinutes(5));
        CountdownTimerSnapshot resetSnap = await service.ResetAsync(workspaceId, timer.Id, ct);
        _ = resetSnap.RemainingSeconds.Should().Be(600);

        CountdownTimerSnapshot restarted = await service.StartAsync(workspaceId, timer.Id, ct);
        _ = restarted.RemainingSeconds.Should().Be(660);

        // 5. Explicit DeleteTriggerHistoryAsync clears buffer -> Reset + Start stays at 600s.
        int deleted = await service.DeleteTriggerHistoryAsync(workspaceId, timer.Id, ct);
        _ = deleted.Should().Be(1);
        _ = await service.ResetAsync(workspaceId, timer.Id, ct);
        CountdownTimerSnapshot afterDeleteStart = await service.StartAsync(workspaceId, timer.Id, ct);
        _ = afterDeleteStart.RemainingSeconds.Should().Be(600);

        // 6. Second timer never started within 30m -> transitions to DormantForStream and ignores triggers.
        WorkspaceCountdownTimer dormantTimer = await service.CreateTimerAsync(
            new CreateCountdownTimerRequest(workspaceId, "Dormant Timer", "dormant", InitialDurationSeconds: 300),
            ct);
        _ = await service.UpsertPlatformTriggerAsync(
            workspaceId,
            dormantTimer.Id,
            "twitch",
            isEnabled: true,
            new CountdownTimerPlatformTriggerConfig
            {
                DirectSubTierSeconds = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase) { ["1000"] = 60 },
            },
            ct);

        _ = await service.HandlePlatformEventAsync(
            new CountdownTimerPlatformEventRequest(workspaceId, "twitch", "stream.online"),
            ct);
        _ = await service.HandlePlatformEventAsync(
            new CountdownTimerPlatformEventRequest(workspaceId, "twitch", "subscribe", ActorUserId: "d1", Tier: "1000"),
            ct);

        fakeTime.Advance(TimeSpan.FromMinutes(30));
        _ = await service.ProcessDueTransitionsAsync(ct);

        CountdownTimerSnapshot? dormantSnap = await service.GetTimerByIdAsync(workspaceId, dormantTimer.Id, ct);
        _ = dormantSnap!.Timer.SessionState.Should().Be(CountdownTimerSessionState.DormantForStream);
        _ = dormantSnap.BufferedTriggerCount.Should().Be(0);

        CountdownTimerTriggerOutcome ignoredWhileDormant = await service.TriggerExternalAsync(
            new ExternalCountdownTimerTriggerRequest(workspaceId, "dormant", IncreaseSeconds: 30),
            ct);
        _ = ignoredWhileDormant.Accepted.Should().BeFalse();
    }

    /// <summary>
    /// Verifies <see cref="WorkspaceCountdownTimer.AllowIncreaseWhilePaused"/> gating and the 30-minute
    /// <see cref="CountdownTimerSessionState.OfflineGraceWindow"/> reconnect continuation vs session-end cleanup.
    /// </summary>
    [Fact]
    [Trait("Member", "PauseAsync")]
    public async Task SmartDetectionPausedIncreaseAndOfflineGraceWindowBehaveAsSpecified()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        FakeTimeProvider fakeTime = new(new DateTimeOffset(2026, 12, 19, 12, 0, 0, TimeSpan.Zero));
        Guid workspaceId = Guid.NewGuid();
        using CountdownTimerService service = new(timeProvider: fakeTime);

        WorkspaceCountdownTimer pausedBlocked = await service.CreateTimerAsync(
            new CreateCountdownTimerRequest(workspaceId, "Blocked Pause", "paused-blocked", InitialDurationSeconds: 500, AllowIncreaseWhilePaused: false),
            ct);
        WorkspaceCountdownTimer pausedAllowed = await service.CreateTimerAsync(
            new CreateCountdownTimerRequest(workspaceId, "Allowed Pause", "paused-allowed", InitialDurationSeconds: 3600, AllowIncreaseWhilePaused: true),
            ct);

        _ = await service.UpsertPlatformTriggerAsync(
            workspaceId,
            pausedAllowed.Id,
            "twitch",
            isEnabled: true,
            new CountdownTimerPlatformTriggerConfig
            {
                DirectSubTierSeconds = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase) { ["1000"] = 60 },
            },
            ct);

        _ = await service.StartAsync(workspaceId, pausedBlocked.Id, ct);
        _ = await service.StartAsync(workspaceId, pausedAllowed.Id, ct);

        _ = await service.PauseAsync(workspaceId, pausedBlocked.Id, ct);
        _ = await service.PauseAsync(workspaceId, pausedAllowed.Id, ct);

        _ = (await service.TriggerExternalAsync(new ExternalCountdownTimerTriggerRequest(workspaceId, "paused-blocked", IncreaseSeconds: 30), ct))
            .Accepted.Should().BeFalse();
        _ = (await service.TriggerExternalAsync(new ExternalCountdownTimerTriggerRequest(workspaceId, "paused-allowed", IncreaseSeconds: 30), ct))
            .Accepted.Should().BeTrue();

        // Resume pausedAllowed and subscribe once -> dedup recorded.
        _ = await service.StartAsync(workspaceId, pausedAllowed.Id, ct);
        _ = await service.HandlePlatformEventAsync(
            new CountdownTimerPlatformEventRequest(workspaceId, "twitch", "subscribe", ActorUserId: "sub-x", Tier: "1000"),
            ct);

        // stream.offline -> enters OfflineGraceWindow.
        _ = await service.HandlePlatformEventAsync(
            new CountdownTimerPlatformEventRequest(workspaceId, "twitch", "stream.offline"),
            ct);
        _ = (await service.GetTimerByIdAsync(workspaceId, pausedAllowed.Id, ct))!.Timer.SessionState
            .Should().Be(CountdownTimerSessionState.OfflineGraceWindow);

        // Reconnect within 30 minutes (e.g. 15m) -> resumes ActiveInUse preserving dedup state.
        fakeTime.Advance(TimeSpan.FromMinutes(15));
        _ = await service.HandlePlatformEventAsync(
            new CountdownTimerPlatformEventRequest(workspaceId, "twitch", "stream.online"),
            ct);
        _ = (await service.GetTimerByIdAsync(workspaceId, pausedAllowed.Id, ct))!.Timer.SessionState
            .Should().Be(CountdownTimerSessionState.ActiveInUse);

        // sub-x is still deduplicated across the brief disconnect.
        CountdownTimerPlatformEventBatchResult dedupedAfterReconnect = await service.HandlePlatformEventAsync(
            new CountdownTimerPlatformEventRequest(workspaceId, "twitch", "resub", ActorUserId: "sub-x", Tier: "1000"),
            ct);
        _ = dedupedAfterReconnect.AffectedTimerCount.Should().Be(0);

        // Disconnect again and exceed 30-minute offline grace window -> session ends (Idle) and dedup clears.
        _ = await service.HandlePlatformEventAsync(
            new CountdownTimerPlatformEventRequest(workspaceId, "twitch", "stream.offline"),
            ct);
        fakeTime.Advance(TimeSpan.FromMinutes(31));
        _ = await service.ProcessDueTransitionsAsync(ct);

        CountdownTimerSnapshot? ended = await service.GetTimerByIdAsync(workspaceId, pausedAllowed.Id, ct);
        _ = ended!.Timer.SessionState.Should().Be(CountdownTimerSessionState.Idle);
        _ = ended.Timer.RunStatus.Should().Be(CountdownTimerRunStatus.Stopped);

        // Next session allows sub-x again.
        _ = await service.StartAsync(workspaceId, pausedAllowed.Id, ct);
        CountdownTimerPlatformEventBatchResult newSessionSub = await service.HandlePlatformEventAsync(
            new CountdownTimerPlatformEventRequest(workspaceId, "twitch", "subscribe", ActorUserId: "sub-x", Tier: "1000"),
            ct);
        _ = newSessionSub.AffectedTimerCount.Should().Be(1);
    }

    /// <summary>
    /// Verifies that <see cref="CountdownTimerHostedService"/> drives <see cref="ICountdownTimerService.ProcessDueTransitionsAsync"/>
    /// via <see cref="FakeTimeProvider"/> ticks.
    /// </summary>
    [Fact]
    [Trait("Member", "ExecuteAsync")]
    public async Task CountdownTimerHostedServiceTicksProcessDueTransitionsWithFakeTimeProvider()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        FakeTimeProvider fakeTime = new(new DateTimeOffset(2026, 12, 19, 12, 0, 0, TimeSpan.Zero));
        Guid workspaceId = Guid.NewGuid();
        using CountdownTimerService service = new(timeProvider: fakeTime);

        WorkspaceCountdownTimer timer = await service.CreateTimerAsync(
            new CreateCountdownTimerRequest(workspaceId, "Hosted", "hosted", InitialDurationSeconds: 5, ZeroMode: CountdownTimerZeroMode.StopOnZero),
            ct);
        _ = await service.StartAsync(workspaceId, timer.Id, ct);

        TaskCompletionSource tcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
        service.TimerChanged += (_, args) =>
        {
            if (args.TimerId == timer.Id && args.ChangeType == "transitioned")
            {
                _ = tcs.TrySetResult();
            }
        };

        using CountdownTimerHostedService hosted = new(service, fakeTime, pollInterval: TimeSpan.FromSeconds(5));
        await hosted.StartAsync(ct);
        try
        {
            DateTimeOffset deadline = DateTimeOffset.UtcNow.AddSeconds(5);
            while (!tcs.Task.IsCompleted && DateTimeOffset.UtcNow < deadline)
            {
                await Task.Delay(15, ct);
                fakeTime.Advance(TimeSpan.FromSeconds(5));
            }

            await tcs.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);

            CountdownTimerSnapshot? snap = await service.GetTimerByIdAsync(workspaceId, timer.Id, ct);
            _ = snap!.Timer.RunStatus.Should().Be(CountdownTimerRunStatus.LatchedAtZero);
        }
        finally
        {
            await hosted.StopAsync(ct);
        }
    }

    #endregion

    private static async ValueTask<string> EvaluateTagAsync(
        string template,
        ChatCommand message,
        TagRegistry registry,
        TagEvaluationDependencies deps,
        TimeProvider timeProvider,
        CancellationToken ct)
    {
        TemplateParseResult parsed = TemplateParser.Parse(template);
        TagEvaluationContext ctx = new(message, registry, dependencies: deps, timeProvider: timeProvider);
        TagResult result = await TemplateEvaluator.EvaluateAsync(parsed.Root, ctx, cancellationToken: ct).ConfigureAwait(false);
        return result.Value;
    }

    private sealed class StubExchangeRateService(decimal rateEurToUsd) : ICurrencyExchangeRateService
    {
        public ValueTask<CurrencyConversionResult> ConvertAsync(
            decimal amount,
            string sourceCurrency,
            string targetCurrency,
            CancellationToken cancellationToken = default)
        {
            decimal rate = string.Equals(sourceCurrency, "EUR", StringComparison.OrdinalIgnoreCase)
                && string.Equals(targetCurrency, "USD", StringComparison.OrdinalIgnoreCase)
                ? rateEurToUsd
                : 1m;
            return ValueTask.FromResult(new CurrencyConversionResult(
                amount,
                sourceCurrency.ToUpperInvariant(),
                amount * rate,
                targetCurrency.ToUpperInvariant(),
                rate,
                false));
        }

        public ValueTask<IReadOnlyDictionary<string, decimal>> GetRatesAsync(
            string baseCurrency,
            CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyDictionary<string, decimal>>(new Dictionary<string, decimal> { ["USD"] = rateEurToUsd });
    }

    private sealed class RecordingChannelPointUpdater : IChannelPointRedemptionUpdater
    {
        public string PlatformId => "twitch";

        public List<(Guid RedemptionId, bool Fulfill)> Updates { get; } = [];

        public ValueTask<bool> UpdateRedemptionStatusAsync(
            Guid workspaceId,
            string channelId,
            Guid rewardId,
            Guid redemptionId,
            bool fulfill,
            CancellationToken cancellationToken = default)
        {
            this.Updates.Add((redemptionId, fulfill));
            return ValueTask.FromResult(true);
        }
    }

    private sealed class InMemoryLoyaltyRepo : ILoyaltyStoreRepository
    {
        private readonly Dictionary<Guid, WorkspaceLoyaltyStoreItem> _items = [];
        private readonly Dictionary<Guid, WorkspaceLoyaltyRedemption> _redemptions = [];

        public ValueTask<IReadOnlyList<WorkspaceLoyaltyStoreItem>> GetItemsAsync(Guid workspaceId, bool enabledOnly = false, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<WorkspaceLoyaltyStoreItem>>([.. this._items.Values.Where(i => i.WorkspaceId == workspaceId && (!enabledOnly || i.IsEnabled))]);

        public ValueTask<WorkspaceLoyaltyStoreItem?> GetItemByIdAsync(Guid workspaceId, Guid itemId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._items.GetValueOrDefault(itemId));

        public ValueTask<WorkspaceLoyaltyStoreItem?> GetItemBySlugAsync(Guid workspaceId, string slug, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._items.Values.FirstOrDefault(i => i.WorkspaceId == workspaceId && string.Equals(i.Slug, slug, StringComparison.OrdinalIgnoreCase)));

        public ValueTask<WorkspaceLoyaltyStoreItem> UpsertItemAsync(WorkspaceLoyaltyStoreItem item, CancellationToken cancellationToken = default)
        {
            if (item.Id == Guid.Empty)
            {
                item.Id = Guid.CreateVersion7();
            }

            this._items[item.Id] = item;
            return ValueTask.FromResult(item);
        }

        public ValueTask DeleteItemAsync(Guid workspaceId, Guid itemId, CancellationToken cancellationToken = default)
        {
            _ = this._items.Remove(itemId);
            return ValueTask.CompletedTask;
        }

        public ValueTask<WorkspaceLoyaltyRedemption> CreateRedemptionAsync(WorkspaceLoyaltyRedemption redemption, CancellationToken cancellationToken = default)
        {
            if (redemption.Id == Guid.Empty)
            {
                redemption.Id = Guid.CreateVersion7();
            }

            this._redemptions[redemption.Id] = redemption;
            return ValueTask.FromResult(redemption);
        }

        public ValueTask<WorkspaceLoyaltyRedemption?> GetRedemptionByIdAsync(Guid workspaceId, Guid redemptionId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._redemptions.GetValueOrDefault(redemptionId));

        public ValueTask<IReadOnlyList<WorkspaceLoyaltyRedemption>> GetRedemptionsAsync(Guid workspaceId, LoyaltyRedemptionStatus? status = null, int limit = 100, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<WorkspaceLoyaltyRedemption>>([.. this._redemptions.Values.Where(r => r.WorkspaceId == workspaceId && (!status.HasValue || r.Status == status.Value)).Take(limit)]);

        public ValueTask<int> CountStreamRedemptionsAsync(Guid workspaceId, Guid storeItemId, Guid? streamSessionId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(0);

        public ValueTask<bool> TryTransitionRedemptionStatusAsync(
            Guid workspaceId,
            Guid redemptionId,
            LoyaltyRedemptionStatus expectedCurrentStatus,
            LoyaltyRedemptionStatus newStatus,
            string? cancellationReason = null,
            Guid? moderatedByPanelUserId = null,
            CancellationToken cancellationToken = default)
        {
            if (this._redemptions.TryGetValue(redemptionId, out WorkspaceLoyaltyRedemption? row)
                && row.Status == expectedCurrentStatus)
            {
                row.Status = newStatus;
                row.CancellationReason = cancellationReason;
                row.ModeratedByPanelUserId = moderatedByPanelUserId;
                return ValueTask.FromResult(true);
            }

            return ValueTask.FromResult(false);
        }
    }

    private sealed class InMemoryProfileStore(TimeProvider timeProvider) : IViewerProfileStore
    {
        private readonly Dictionary<(Guid WorkspaceId, string PlatformId, string UserId), ViewerLoyaltyProfile> _profiles = [];
        private readonly Dictionary<(Guid WorkspaceId, string PlatformId, string UserId), bool> _followed = [];

        public void Seed(Guid workspaceId, string platformId, string userId, string login, string displayName, long points, bool hasEverFollowed = false)
        {
            (Guid, string, string) key = (workspaceId, platformId, userId);
            this._profiles[key] = new ViewerLoyaltyProfile(
                Guid.CreateVersion7(), workspaceId, platformId, userId, login, displayName, points, 0, 0, timeProvider.GetUtcNow(),
                HasEverFollowed: hasEverFollowed,
                FirstFollowedAtUtc: hasEverFollowed ? timeProvider.GetUtcNow() : null);
            this._followed[key] = hasEverFollowed;
        }

        public ValueTask<ViewerLoyaltyProfile?> GetProfileAsync(Guid workspaceId, string platformId, string platformUserId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._profiles.GetValueOrDefault((workspaceId, platformId, platformUserId)));

        public ValueTask<ViewerLoyaltyProfile?> GetProfileByLoginAsync(Guid workspaceId, string platformId, string login, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._profiles.Values.FirstOrDefault(p => p.WorkspaceId == workspaceId && string.Equals(p.LastKnownLogin, login, StringComparison.OrdinalIgnoreCase)));

        public ValueTask<ViewerLoyaltyProfile> GetOrCreateProfileAsync(Guid workspaceId, string platformId, string platformUserId, string login, string displayName, CancellationToken cancellationToken = default)
        {
            (Guid, string, string) key = (workspaceId, platformId, platformUserId);
            ViewerLoyaltyProfile profile = this._profiles.GetValueOrDefault(key)
                ?? new ViewerLoyaltyProfile(Guid.CreateVersion7(), workspaceId, platformId, platformUserId, login, displayName, 0, 0, 0, timeProvider.GetUtcNow());
            this._profiles[key] = profile;
            return ValueTask.FromResult(profile);
        }

        public ValueTask<IReadOnlyList<ViewerLoyaltyProfile>> GetTopByPointsAsync(Guid workspaceId, int count = 10, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<ViewerLoyaltyProfile>>([.. this._profiles.Values.Where(p => p.WorkspaceId == workspaceId).OrderByDescending(p => p.Points).Take(count)]);

        public ValueTask<ViewerLoyaltyProfile> AdjustPointsAsync(Guid workspaceId, string platformId, string platformUserId, long delta, CancellationToken cancellationToken = default)
        {
            (Guid, string, string) key = (workspaceId, platformId, platformUserId);
            ViewerLoyaltyProfile existing = this._profiles.GetValueOrDefault(key)
                ?? new ViewerLoyaltyProfile(Guid.CreateVersion7(), workspaceId, platformId, platformUserId, platformUserId, platformUserId, 0, 0, 0, timeProvider.GetUtcNow());
            ViewerLoyaltyProfile updated = existing with { Points = existing.Points + delta, UpdatedAtUtc = timeProvider.GetUtcNow() };
            this._profiles[key] = updated;
            return ValueTask.FromResult(updated);
        }

        public ValueTask<ViewerLoyaltyProfile> SetPointsAsync(Guid workspaceId, string platformId, string platformUserId, long points, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public ValueTask<bool> TrySpendPointsAsync(Guid workspaceId, string platformId, string platformUserId, long cost, CancellationToken cancellationToken = default)
        {
            (Guid, string, string) key = (workspaceId, platformId, platformUserId);
            if (!this._profiles.TryGetValue(key, out ViewerLoyaltyProfile? existing) || existing.Points < cost)
            {
                return ValueTask.FromResult(false);
            }

            this._profiles[key] = existing with { Points = existing.Points - cost };
            return ValueTask.FromResult(true);
        }

        public ValueTask AddWatchTimeAndXpAsync(Guid workspaceId, string platformId, string platformUserId, long watchTimeSecondsDelta, long chatXpDelta, CancellationToken cancellationToken = default) =>
            ValueTask.CompletedTask;

        public ValueTask<PointTransferResult> TryTransferPointsAsync(Guid workspaceId, string platformId, string fromPlatformUserId, string toPlatformUserId, long amount, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public ValueTask<PointTransferResult> TryTransferPointsAsync(Guid workspaceId, string fromPlatformId, string fromPlatformUserId, string toPlatformId, string toPlatformUserId, long amount, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public ValueTask<FollowRecordResult> RecordFollowAsync(Guid workspaceId, string platformId, string platformUserId, string? login, string? displayName, DateTimeOffset followedAtUtc, CancellationToken cancellationToken = default)
        {
            (Guid, string, string) key = (workspaceId, platformId, platformUserId);
            bool already = this._followed.GetValueOrDefault(key);
            this._followed[key] = true;
            ViewerLoyaltyProfile profile = this._profiles.GetValueOrDefault(key)
                ?? new ViewerLoyaltyProfile(Guid.CreateVersion7(), workspaceId, platformId, platformUserId, login ?? platformUserId, displayName ?? platformUserId, 0, 0, 0, followedAtUtc, HasEverFollowed: true, FirstFollowedAtUtc: followedAtUtc);
            this._profiles[key] = profile with { HasEverFollowed = true, FirstFollowedAtUtc = profile.FirstFollowedAtUtc ?? followedAtUtc };
            return ValueTask.FromResult(new FollowRecordResult(!already, profile.FirstFollowedAtUtc ?? followedAtUtc, this._profiles[key]));
        }

        public ValueTask<bool> HasEverFollowedAsync(Guid workspaceId, string platformId, string platformUserId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._followed.GetValueOrDefault((workspaceId, platformId, platformUserId)));

        public ValueTask FlushIdentityUpdatesAsync(IReadOnlyList<ViewerIdentityFlushItem> items, CancellationToken cancellationToken = default) =>
            ValueTask.CompletedTask;

        public ValueTask FlushTelemetryDeltasAsync(IReadOnlyList<ViewerTelemetryFlushItem> items, CancellationToken cancellationToken = default) =>
            ValueTask.CompletedTask;

        public ValueTask<Guid?> ResolveProfileIdAsync(Guid workspaceId, string platformId, string platformUserId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<Guid?>(null);

        public ValueTask<IReadOnlyList<Entities.Features.WorkspaceViewerIdentity>> GetIdentitiesAsync(Guid workspaceId, Guid viewerProfileId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<Entities.Features.WorkspaceViewerIdentity>>([]);

        public ValueTask<Entities.Features.WorkspaceViewerProfile?> GetCanonicalProfileAsync(Guid workspaceId, Guid viewerProfileId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<Entities.Features.WorkspaceViewerProfile?>(null);

        public ValueTask<ViewerIdentityLinkResult> ConnectIdentityAsync(Guid workspaceId, Guid targetProfileId, string platformId, string platformUserId, string? login, string? displayName, DateTimeOffset linkedAtUtc, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public ValueTask<ViewerIdentityUnlinkResult> DisconnectIdentityAsync(Guid workspaceId, Guid viewerProfileId, string platformId, string platformUserId, DateTimeOffset unlinkedAtUtc, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public ValueTask<InactivityDecayResult> ApplyInactivityDecayAsync(Guid workspaceId, DateTimeOffset inactiveBeforeUtc, LoyaltyDecayMode mode, decimal decayValue, long floorPoints, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public ValueTask<ViewerProfileMergeResult> MergeProfilesAsync(Guid workspaceId, string sourcePlatformId, string sourcePlatformUserId, string targetPlatformId, string targetPlatformUserId, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public ValueTask<ViewerDataErasureResult> DeleteViewerDataAsync(Guid workspaceId, string platformId, string platformUserId, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }
}
