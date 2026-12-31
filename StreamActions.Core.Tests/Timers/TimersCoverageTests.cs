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
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using StreamActions.Core.Commands;
using StreamActions.Core.Entities.Configuration;
using StreamActions.Core.Entities.Features;
using StreamActions.Core.Entities.Workspaces;
using StreamActions.Core.Events;
using StreamActions.Core.Templates;
using StreamActions.Core.Tests.Commands;
using StreamActions.Core.Timers;
using System.Collections.Concurrent;
using Xunit;

namespace StreamActions.Core.Tests.Timers;

/// <summary>
/// Targeted offline unit tests covering remaining branches and CRUD/error paths in <c>StreamActions.Core.Timers</c>.
/// </summary>
public sealed class TimersCoverageTests
{
    #region CreateTimerAsync

    /// <summary>
    /// Verifies negative default external increase and duplicate slug rejection on <see cref="CountdownTimerService.CreateTimerAsync"/>.
    /// </summary>
    [Fact]
    [Trait("Member", "CreateTimerAsync")]
    public async Task CreateTimerAsyncWhenNegativeDefaultExternalOrDuplicateSlugThrowsExpectedException()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        FakeTimeProvider fakeTime = new(new DateTimeOffset(2026, 12, 19, 12, 0, 0, TimeSpan.Zero));
        using CountdownTimerService service = new(timeProvider: fakeTime);
        Guid workspaceId = Guid.NewGuid();

        Func<Task> negativeExternal = () => service.CreateTimerAsync(
            new CreateCountdownTimerRequest(
                workspaceId,
                "Bad Default",
                DefaultExternalAppIncreaseSeconds: -5),
            ct).AsTask();
        _ = await negativeExternal.Should().ThrowAsync<ArgumentOutOfRangeException>();

        _ = await service.CreateTimerAsync(
            new CreateCountdownTimerRequest(workspaceId, "Subathon", TimerSlug: "subathon"),
            ct);

        Func<Task> duplicate = () => service.CreateTimerAsync(
            new CreateCountdownTimerRequest(workspaceId, "Subathon Two", TimerSlug: "SUBATHON"),
            ct).AsTask();
        _ = await duplicate.Should().ThrowAsync<InvalidOperationException>();
    }

    #endregion

    #region UpdateAndDeleteTimerAsync

    /// <summary>
    /// Verifies <see cref="CountdownTimerService.UpdateTimerAsync"/>, <see cref="CountdownTimerService.ListTimersAsync"/>,
    /// <see cref="CountdownTimerService.GetTimerAsync"/>, and <see cref="CountdownTimerService.DeleteTimerAsync"/> across valid and invalid inputs.
    /// </summary>
    [Fact]
    [Trait("Member", "UpdateTimerAsync")]
    public async Task UpdateListGetAndDeleteTimerAsyncWhenExercisedAcrossStatesMaintainConsistentState()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        FakeTimeProvider fakeTime = new(new DateTimeOffset(2026, 12, 19, 12, 0, 0, TimeSpan.Zero));
        using CountdownTimerService service = new(timeProvider: fakeTime);
        Guid workspaceId = Guid.NewGuid();

        WorkspaceCountdownTimer first = await service.CreateTimerAsync(
            new CreateCountdownTimerRequest(workspaceId, "First", "first", InitialDurationSeconds: 600),
            ct);
        WorkspaceCountdownTimer second = await service.CreateTimerAsync(
            new CreateCountdownTimerRequest(workspaceId, "Second", "second", InitialDurationSeconds: 300, ZeroMode: CountdownTimerZeroMode.AllowNegative),
            ct);

        Func<Task> negativeDefault = () => service.UpdateTimerAsync(
            new UpdateCountdownTimerRequest(workspaceId, first.Id, "First", DefaultExternalAppIncreaseSeconds: -1),
            ct).AsTask();
        _ = await negativeDefault.Should().ThrowAsync<ArgumentOutOfRangeException>();

        Func<Task> invalidCap = () => service.UpdateTimerAsync(
            new UpdateCountdownTimerRequest(workspaceId, first.Id, "First", InitialDurationSeconds: 600, MaxTotalDurationSeconds: 500),
            ct).AsTask();
        _ = await invalidCap.Should().ThrowAsync<ArgumentOutOfRangeException>();

        Func<Task> notFound = () => service.UpdateTimerAsync(
            new UpdateCountdownTimerRequest(workspaceId, Guid.NewGuid(), "Missing"),
            ct).AsTask();
        _ = await notFound.Should().ThrowAsync<KeyNotFoundException>();

        Func<Task> slugConflict = () => service.UpdateTimerAsync(
            new UpdateCountdownTimerRequest(workspaceId, second.Id, "Second", TimerSlug: "first"),
            ct).AsTask();
        _ = await slugConflict.Should().ThrowAsync<InvalidOperationException>();

        // Untouched stopped timer resets RemainingSecondsAtAnchor when InitialDurationSeconds changes.
        WorkspaceCountdownTimer updatedFirst = await service.UpdateTimerAsync(
            new UpdateCountdownTimerRequest(
                workspaceId,
                first.Id,
                "First Renamed",
                TimerSlug: null,
                InitialDurationSeconds: 900,
                MaxTotalDurationSeconds: 1800,
                DisplayTemplate: " ",
                ZeroMode: CountdownTimerZeroMode.CustomTextOnZero,
                ZeroCustomText: "Done!",
                AllowIncreaseWhilePaused: true,
                DefaultExternalAppIncreaseSeconds: 120),
            ct);
        _ = updatedFirst.RemainingSecondsAtAnchor.Should().Be(900);
        _ = updatedFirst.DisplayTemplate.Should().Be("{timeleft}");
        _ = updatedFirst.ZeroCustomText.Should().Be("Done!");

        // Negative remaining gets clamped to 0 when switching away from AllowNegative.
        _ = await service.AdjustManualDurationAsync(workspaceId, second.Id, -400, cancellationToken: ct);
        WorkspaceCountdownTimer clampedSecond = await service.UpdateTimerAsync(
            new UpdateCountdownTimerRequest(
                workspaceId,
                second.Id,
                "Second Clamped",
                TimerSlug: "second",
                InitialDurationSeconds: 300,
                ZeroMode: CountdownTimerZeroMode.StopOnZero,
                ZeroCustomText: "   "),
            ct);
        _ = clampedSecond.RemainingSecondsAtAnchor.Should().Be(0);
        _ = clampedSecond.ZeroCustomText.Should().BeNull();

        IReadOnlyList<CountdownTimerSnapshot> list = await service.ListTimersAsync(workspaceId, ct);
        _ = list.Should().HaveCount(2);

        _ = (await service.GetTimerAsync(workspaceId, "   ", ct)).Should().BeNull();
        _ = (await service.GetTimerAsync(workspaceId, "nonexistent", ct)).Should().BeNull();
        _ = (await service.GetTimerAsync(workspaceId, "second", ct)).Should().NotBeNull();
        _ = (await service.GetTimerByIdAsync(Guid.NewGuid(), first.Id, ct)).Should().BeNull();

        _ = (await service.DeleteTimerAsync(workspaceId, Guid.NewGuid(), ct)).Should().BeFalse();
        _ = (await service.DeleteTimerAsync(workspaceId, first.Id, ct)).Should().BeTrue();
        _ = (await service.ListTimersAsync(workspaceId, ct)).Should().ContainSingle();
    }

    #endregion

    #region AdjustManualDurationAsync

    /// <summary>
    /// Verifies zero-delta rejection, missing timer handling, positive adjustments, and negative clamping across running and stopped states.
    /// </summary>
    [Fact]
    [Trait("Member", "AdjustManualDurationAsync")]
    public async Task AdjustManualDurationAsyncWhenCalledWithZeroMissingPositiveOrNegativeDeltaReturnsExpectedOutcomes()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        FakeTimeProvider fakeTime = new(new DateTimeOffset(2026, 12, 19, 12, 0, 0, TimeSpan.Zero));
        using CountdownTimerService service = new(timeProvider: fakeTime);
        Guid workspaceId = Guid.NewGuid();

        CountdownTimerTriggerOutcome zeroDelta = await service.AdjustManualDurationAsync(workspaceId, Guid.NewGuid(), 0, cancellationToken: ct);
        _ = zeroDelta.Accepted.Should().BeFalse();

        CountdownTimerTriggerOutcome missing = await service.AdjustManualDurationAsync(workspaceId, Guid.NewGuid(), 30, cancellationToken: ct);
        _ = missing.Accepted.Should().BeFalse();

        WorkspaceCountdownTimer timer = await service.CreateTimerAsync(
            new CreateCountdownTimerRequest(workspaceId, "Manual", "manual", InitialDurationSeconds: 100, ZeroMode: CountdownTimerZeroMode.StopOnZeroAllowTriggeredResume),
            ct);
        _ = await service.StartAsync(workspaceId, timer.Id, ct);

        CountdownTimerTriggerOutcome positiveDefault = await service.AdjustManualDurationAsync(workspaceId, timer.Id, 50, actorName: "mod1", description: null, ct);
        _ = positiveDefault.Accepted.Should().BeTrue();
        _ = positiveDefault.AppliedDeltaSeconds.Should().Be(50);

        CountdownTimerTriggerOutcome positiveCustom = await service.AdjustManualDurationAsync(workspaceId, timer.Id, 20, actorName: "mod1", description: "Bonus time", ct);
        _ = positiveCustom.Accepted.Should().BeTrue();

        CountdownTimerTriggerOutcome negativeClampToStopped = await service.AdjustManualDurationAsync(workspaceId, timer.Id, -500, actorName: " ", description: " ", ct);
        _ = negativeClampToStopped.Accepted.Should().BeTrue();
        _ = negativeClampToStopped.Snapshot!.RemainingSeconds.Should().Be(0);
        _ = negativeClampToStopped.Snapshot.Timer.RunStatus.Should().Be(CountdownTimerRunStatus.Stopped);

        WorkspaceCountdownTimer latchTimer = await service.CreateTimerAsync(
            new CreateCountdownTimerRequest(workspaceId, "Latch", "latch", InitialDurationSeconds: 50, ZeroMode: CountdownTimerZeroMode.StopOnZero),
            ct);
        _ = await service.StartAsync(workspaceId, latchTimer.Id, ct);
        CountdownTimerTriggerOutcome latched = await service.AdjustManualDurationAsync(workspaceId, latchTimer.Id, -100, actorName: "admin", description: "Cut short", ct);
        _ = latched.Snapshot!.Timer.RunStatus.Should().Be(CountdownTimerRunStatus.LatchedAtZero);

        IReadOnlyList<WorkspaceCountdownTimerHistoryEntry> history = await service.GetTriggerHistoryAsync(workspaceId, timer.Id, cancellationToken: ct);
        _ = history.Should().HaveCount(3);
    }

    #endregion

    #region PlatformTriggersAndHistory

    /// <summary>
    /// Verifies platform trigger upsert/overwrite/list/delete, history delete, and malformed trigger JSON fallback.
    /// </summary>
    [Fact]
    [Trait("Member", "GetPlatformTriggersAsync")]
    public async Task PlatformTriggersAndHistoryWhenManagedThroughServiceAndStoreHandleUpdatesMissingAndMalformedJson()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        FakeTimeProvider fakeTime = new(new DateTimeOffset(2026, 12, 19, 12, 0, 0, TimeSpan.Zero));
        SpyCountdownTimerStore store = new(fakeTime);
        using CountdownTimerService service = new(store: store, timeProvider: fakeTime);
        Guid workspaceId = Guid.NewGuid();

        WorkspaceCountdownTimer rawCreated = new()
        {
            Id = Guid.CreateVersion7(),
            WorkspaceId = workspaceId,
            Name = "Raw",
            TimerSlug = "raw",
            InitialDurationSeconds = 60,
            RemainingSecondsAtAnchor = 60,
            CreatedAtUtc = default,
        };
        WorkspaceCountdownTimer storedRaw = await store.UpsertTimerAsync(rawCreated, ct);
        _ = storedRaw.CreatedAtUtc.Should().Be(fakeTime.GetUtcNow());

        _ = (await store.DeleteHistoryAsync(workspaceId, storedRaw.Id, ct)).Should().Be(0);
        _ = (await service.GetTriggerHistoryAsync(workspaceId, storedRaw.Id, cancellationToken: ct)).Should().BeEmpty();

        CountdownTimerPlatformTriggerConfig config = new()
        {
            FollowIncreaseSeconds = 30,
            ChannelPointRewards =
            [
                new CountdownTimerChannelPointRewardRule { RewardId = "", RewardTitle = "Add Time", IncreaseSeconds = 45, IsEnabled = true },
            ],
        };
        CountdownTimerPlatformTriggerSummary firstSave = await service.UpsertPlatformTriggerAsync(workspaceId, storedRaw.Id, "Twitch", true, config, ct);
        CountdownTimerPlatformTriggerSummary overwrite = await service.UpsertPlatformTriggerAsync(workspaceId, storedRaw.Id, "twitch", false, config, ct);
        _ = overwrite.Entity.Id.Should().Be(firstSave.Entity.Id);

        _ = await store.UpsertPlatformTriggerAsync(new WorkspaceCountdownTimerPlatformTrigger
        {
            Id = Guid.CreateVersion7(),
            WorkspaceId = workspaceId,
            TimerId = storedRaw.Id,
            PlatformId = "blank",
            IsEnabled = true,
            ConfigJson = "   ",
        }, ct);
        _ = await store.UpsertPlatformTriggerAsync(new WorkspaceCountdownTimerPlatformTrigger
        {
            Id = Guid.CreateVersion7(),
            WorkspaceId = workspaceId,
            TimerId = storedRaw.Id,
            PlatformId = "nulljson",
            IsEnabled = true,
            ConfigJson = "null",
        }, ct);
        _ = await store.UpsertPlatformTriggerAsync(new WorkspaceCountdownTimerPlatformTrigger
        {
            Id = Guid.CreateVersion7(),
            WorkspaceId = workspaceId,
            TimerId = storedRaw.Id,
            PlatformId = "badjson",
            IsEnabled = true,
            ConfigJson = "{not-valid-json",
        }, ct);

        IReadOnlyList<CountdownTimerPlatformTriggerSummary> triggers = await service.GetPlatformTriggersAsync(workspaceId, storedRaw.Id, ct);
        _ = triggers.Should().HaveCount(4);

        _ = (await service.DeletePlatformTriggerAsync(workspaceId, storedRaw.Id, "  ", ct)).Should().BeFalse();
        _ = (await service.DeletePlatformTriggerAsync(workspaceId, Guid.NewGuid(), "twitch", ct)).Should().BeFalse();
        _ = (await service.DeletePlatformTriggerAsync(workspaceId, storedRaw.Id, "twitch", ct)).Should().BeTrue();

        _ = (await service.DeleteTriggerHistoryAsync(workspaceId, storedRaw.Id, ct)).Should().Be(0);
    }

    #endregion

    #region ExternalAndLoyaltyAndChannelPointTriggers

    /// <summary>
    /// Verifies validation and matching fallbacks in external API triggers, loyalty store increases, and channel point handlers.
    /// </summary>
    [Fact]
    [Trait("Member", "TriggerExternalAsync")]
    public async Task ExternalLoyaltyAndChannelPointTriggersWhenInputsVaryValidateAndMatchCorrectly()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        FakeTimeProvider fakeTime = new(new DateTimeOffset(2026, 12, 19, 12, 0, 0, TimeSpan.Zero));
        using CountdownTimerService service = new(timeProvider: fakeTime);
        Guid workspaceId = Guid.NewGuid();

        _ = (await service.TriggerExternalAsync(new ExternalCountdownTimerTriggerRequest(workspaceId, " "), ct)).Accepted.Should().BeFalse();
        _ = (await service.TriggerExternalAsync(new ExternalCountdownTimerTriggerRequest(workspaceId, "missing"), ct)).Accepted.Should().BeFalse();

        WorkspaceCountdownTimer timer = await service.CreateTimerAsync(
            new CreateCountdownTimerRequest(workspaceId, "Events", "events", InitialDurationSeconds: 100, DefaultExternalAppIncreaseSeconds: 0),
            ct);
        _ = await service.StartAsync(workspaceId, timer.Id, ct);

        _ = (await service.TriggerExternalAsync(new ExternalCountdownTimerTriggerRequest(workspaceId, "events"), ct)).Accepted.Should().BeFalse();
        CountdownTimerTriggerOutcome extOk = await service.TriggerExternalAsync(
            new ExternalCountdownTimerTriggerRequest(workspaceId, "events", AppName: null, ViewerName: "Viewer", EventDescription: null, IncreaseSeconds: 25),
            ct);
        _ = extOk.Accepted.Should().BeTrue();
        _ = extOk.AppliedDeltaSeconds.Should().Be(25);

        _ = (await service.TryIncreaseFromLoyaltyStoreAsync(workspaceId, " ", TimeSpan.FromSeconds(10), "twitch", "u1", "Alice", ct)).Accepted.Should().BeFalse();
        _ = (await service.TryIncreaseFromLoyaltyStoreAsync(workspaceId, "events", TimeSpan.FromMilliseconds(500), "twitch", "u1", "Alice", ct)).Accepted.Should().BeFalse();
        _ = (await service.TryIncreaseFromLoyaltyStoreAsync(workspaceId, "missing", TimeSpan.FromSeconds(10), "twitch", "u1", "Alice", ct)).Accepted.Should().BeFalse();
        _ = (await service.TryIncreaseFromLoyaltyStoreAsync(workspaceId, "events", TimeSpan.FromSeconds(10), "", "u1", "", ct)).Accepted.Should().BeTrue();

        _ = await service.UpsertPlatformTriggerAsync(
            workspaceId,
            timer.Id,
            "twitch",
            isEnabled: true,
            new CountdownTimerPlatformTriggerConfig
            {
                ChannelPointRewards =
                [
                    new CountdownTimerChannelPointRewardRule { RewardId = "disabled", RewardTitle = "Disabled", IncreaseSeconds = 30, IsEnabled = false },
                    new CountdownTimerChannelPointRewardRule { RewardId = "", RewardTitle = "Extend 1m", IncreaseSeconds = 60, IsEnabled = true },
                ],
            },
            ct);

        ChannelPointRedemptionHandlerResult blankPlatform = await service.HandleChannelPointRedemptionAsync(
            new ChannelPointRedemptionRequestedEvent(workspaceId, " ", "c1", "r1", "rw1", "Extend 1m", 100, null, "u1", "alice", "Alice", null, fakeTime.GetUtcNow()),
            ct);
        _ = blankPlatform.Handled.Should().BeFalse();

        ChannelPointRedemptionHandlerResult noMatch = await service.HandleChannelPointRedemptionAsync(
            new ChannelPointRedemptionRequestedEvent(workspaceId, "twitch", "c1", "r2", "disabled", "Other", 100, null, "u1", "alice", "Alice", null, fakeTime.GetUtcNow()),
            ct);
        _ = noMatch.Handled.Should().BeFalse();

        ChannelPointRedemptionHandlerResult titleMatch = await service.HandleChannelPointRedemptionAsync(
            new ChannelPointRedemptionRequestedEvent(workspaceId, "twitch", "c1", "r3", "unknown-id", "extend 1m", 100, null, "u1", "alice", "", null, fakeTime.GetUtcNow()),
            ct);
        _ = titleMatch.Handled.Should().BeTrue();
        _ = titleMatch.Succeeded.Should().BeTrue();

        Action nullCpHandler = () => _ = new CountdownTimerChannelPointHandler(null!);
        _ = nullCpHandler.Should().Throw<ArgumentNullException>();

        Action nullLoyaltyHandler = () => _ = new CountdownTimerLoyaltyStoreHandler(null!);
        _ = nullLoyaltyHandler.Should().Throw<ArgumentNullException>();
    }

    #endregion

    #region FormatDisplayAndPlatformEvents

    /// <summary>
    /// Verifies <see cref="CountdownTimerService.FormatDisplay"/>, tier aliases, offline state transitions,
    /// platform event rule variants, and pre-stream cap clamping.
    /// </summary>
    [Fact]
    [Trait("Member", "FormatDisplay")]
    public async Task FormatDisplayAndPlatformEventsWhenExercisedAcrossRulesAndAliasesComputeAccurateDeltas()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        FakeTimeProvider fakeTime = new(new DateTimeOffset(2026, 12, 19, 12, 0, 0, TimeSpan.Zero));
        using CountdownTimerService service = new(timeProvider: fakeTime);
        Guid workspaceId = Guid.NewGuid();

        WorkspaceCountdownTimer timer = await service.CreateTimerAsync(
            new CreateCountdownTimerRequest(workspaceId, "Rules", "rules", InitialDurationSeconds: 100, MaxTotalDurationSeconds: 105),
            ct);
        _ = service.FormatDisplay(timer).Should().Be("00:01:40");
        _ = service.FormatDisplay(timer, fakeTime.GetUtcNow()).Should().Be("00:01:40");
        _ = service.Invoking(s => s.FormatDisplay(null!)).Should().Throw<ArgumentNullException>();

        _ = await service.UpsertPlatformTriggerAsync(
            workspaceId,
            timer.Id,
            "twitch",
            isEnabled: true,
            new CountdownTimerPlatformTriggerConfig
            {
                FollowIncreaseSeconds = 0,
                DirectSubTierSeconds = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase)
                {
                    ["1"] = 10,
                    ["2"] = 20,
                    ["3"] = 30,
                    ["prime"] = 15,
                    ["default"] = 5,
                },
                UseSeparateGiftedSubAmounts = true,
                GiftedSubTierSeconds = [],
                TipRule = new CountdownTimerAmountRule
                {
                    Enabled = true,
                    UnitQuantity = 1m,
                    IncreaseSeconds = 10,
                    CurrencyMode = CountdownTimerCurrencyMode.NoConversion,
                    TargetCurrency = "USD",
                    CalculationMode = CountdownTimerCalculationMode.DivisionRounding,
                    RoundingMode = CountdownTimerRoundingMode.Floor,
                },
                SuperChatRule = new CountdownTimerAmountRule
                {
                    Enabled = true,
                    UnitQuantity = 1m,
                    IncreaseSeconds = 2,
                    CurrencyMode = CountdownTimerCurrencyMode.NoConversion,
                    TargetCurrency = "USD",
                },
                StickerRule = new CountdownTimerAmountRule
                {
                    Enabled = true,
                    UnitQuantity = 1m,
                    IncreaseSeconds = 3,
                    CurrencyMode = CountdownTimerCurrencyMode.NoConversion,
                    TargetCurrency = "USD",
                },
            },
            ct);

        // Stream online -> PreStreamBuffering -> buffer triggers exceeding cap -> stream offline -> Idle
        _ = await service.HandlePlatformEventAsync(new CountdownTimerPlatformEventRequest(workspaceId, "twitch", "stream.online"), ct);
        _ = await service.HandlePlatformEventAsync(new CountdownTimerPlatformEventRequest(workspaceId, "twitch", "stream.offline"), ct);
        _ = await service.HandlePlatformEventAsync(new CountdownTimerPlatformEventRequest(workspaceId, "twitch", "stream.offline"), ct);

        _ = await service.StartAsync(workspaceId, timer.Id, ct);

        // Zero follow, empty tier aliases, empty gift tier map, monetary variants, unknown event
        _ = (await service.HandlePlatformEventAsync(new CountdownTimerPlatformEventRequest(workspaceId, "twitch", "follow", ActorUserId: "u1"), ct)).AffectedTimerCount.Should().Be(0);
        _ = (await service.HandlePlatformEventAsync(new CountdownTimerPlatformEventRequest(workspaceId, "twitch", "gift_sub", Tier: "1000", GiftCount: 1), ct)).AffectedTimerCount.Should().Be(0);
        _ = (await service.HandlePlatformEventAsync(new CountdownTimerPlatformEventRequest(workspaceId, "twitch", "unknown_evt"), ct)).AffectedTimerCount.Should().Be(0);

        CountdownTimerPlatformEventBatchResult subTier1 = await service.HandlePlatformEventAsync(new CountdownTimerPlatformEventRequest(workspaceId, "twitch", "subscribe", Tier: "1000"), ct);
        _ = subTier1.AffectedTimerCount.Should().Be(1);

        CountdownTimerPlatformEventBatchResult tipRes = await service.HandlePlatformEventAsync(
            new CountdownTimerPlatformEventRequest(workspaceId, "twitch", "tip", SubEventType: "superchat", Amount: 1m, Currency: ""),
            ct);
        _ = tipRes.AffectedTimerCount.Should().Be(0);

        _ = await service.HandlePlatformEventAsync(new CountdownTimerPlatformEventRequest(workspaceId, "twitch", "resub", Tier: "2000"), ct);
        _ = await service.HandlePlatformEventAsync(new CountdownTimerPlatformEventRequest(workspaceId, "twitch", "subscribe", Tier: "3000"), ct);
        _ = await service.HandlePlatformEventAsync(new CountdownTimerPlatformEventRequest(workspaceId, "twitch", "subscribe", Tier: "TWITCH_PRIME"), ct);
        _ = await service.HandlePlatformEventAsync(new CountdownTimerPlatformEventRequest(workspaceId, "twitch", "subscribe", Tier: "custom"), ct);
        _ = await service.HandlePlatformEventAsync(new CountdownTimerPlatformEventRequest(workspaceId, "twitch", "superchat", Amount: 2m, Currency: "USD"), ct);
        _ = await service.HandlePlatformEventAsync(new CountdownTimerPlatformEventRequest(workspaceId, "twitch", "supersticker", Amount: 2m, Currency: "USD"), ct);
        _ = await service.HandlePlatformEventAsync(new CountdownTimerPlatformEventRequest(workspaceId, "twitch", "charity", Amount: 2m, Currency: "USD"), ct);
        _ = await service.HandlePlatformEventAsync(new CountdownTimerPlatformEventRequest(workspaceId, "twitch", "wishlist_gift", Amount: 2m, Currency: "USD"), ct);
        _ = await service.HandlePlatformEventAsync(new CountdownTimerPlatformEventRequest(workspaceId, "twitch", "wishlist_contribution", Amount: 2m, Currency: "USD"), ct);
        _ = await service.HandlePlatformEventAsync(new CountdownTimerPlatformEventRequest(workspaceId, "twitch", "tip", SubEventType: "sticker", Amount: 2m, Currency: "USD"), ct);
        _ = await service.HandlePlatformEventAsync(new CountdownTimerPlatformEventRequest(workspaceId, "twitch", "tip", SubEventType: null, Amount: 2m, Currency: "USD"), ct);

        // Pre-stream buffer clamping when total exceeds cap
        WorkspaceCountdownTimer cappedTimer = await service.CreateTimerAsync(
            new CreateCountdownTimerRequest(workspaceId, "BufferCap", "buffercap", InitialDurationSeconds: 100, MaxTotalDurationSeconds: 105),
            ct);
        _ = await service.UpsertPlatformTriggerAsync(
            workspaceId,
            cappedTimer.Id,
            "twitch",
            isEnabled: true,
            new CountdownTimerPlatformTriggerConfig { FollowIncreaseSeconds = 10 },
            ct);
        _ = await service.HandlePlatformEventAsync(new CountdownTimerPlatformEventRequest(workspaceId, "twitch", "stream.online"), ct);
        _ = await service.HandlePlatformEventAsync(new CountdownTimerPlatformEventRequest(workspaceId, "twitch", "follow", ActorUserId: "f1"), ct);
        _ = await service.HandlePlatformEventAsync(new CountdownTimerPlatformEventRequest(workspaceId, "twitch", "follow", ActorUserId: "f2"), ct);
        _ = await service.StartAsync(workspaceId, cappedTimer.Id, ct);
        CountdownTimerSnapshot? cappedSnapshot = await service.GetTimerByIdAsync(workspaceId, cappedTimer.Id, ct);
        _ = cappedSnapshot!.Timer.CumulativeNetIncreaseSeconds.Should().Be(5);
    }

    #endregion

    #region CurrencyExchangeRateService

    /// <summary>
    /// Verifies <see cref="CurrencyExchangeRateService.GetRatesAsync"/>, URL formatting, missing/corrupt fallback handling,
    /// and JSON payload parsing edge cases.
    /// </summary>
    [Fact]
    [Trait("Member", "GetRatesAsync")]
    public async Task CurrencyExchangeRateServiceWhenPayloadOrFallbackVariesHandlesSuccessAndFailuresCleanly()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        FakeTimeProvider fakeTime = new(new DateTimeOffset(2026, 12, 19, 12, 0, 0, TimeSpan.Zero));
        InMemoryFxStore store = new();

        CurrencyExchangeRateService noClient = new(httpClient: null, cache: null, store: null, timeProvider: fakeTime);
        Func<Task> noClientCall = () => noClient.GetRatesAsync("USD", ct).AsTask();
        _ = await noClientCall.Should().ThrowAsync<InvalidOperationException>();

        Func<Task> blankBase = () => noClient.GetRatesAsync(" ", ct).AsTask();
        _ = await blankBase.Should().ThrowAsync<ArgumentException>();

        StubSafeHttpClient http = new(new SafeExternalHttpResponse(200, """{"rates":{"EUR":"0.92","":1.5,"BAD":true,"ZERO":0}}""", new Dictionary<string, IReadOnlyList<string>>(), new Uri("https://fx.test/rates")));
        CurrencyExchangeRateOptions customOpts = new()
        {
            BaseEndpointUrl = "https://fx.test/latest",
            ProviderName = " ",
            CacheTtl = TimeSpan.Zero,
            RequestTimeout = TimeSpan.Zero,
        };
        ServiceCollection services = new();
        _ = services.AddHybridCache();
        using ServiceProvider sp = services.BuildServiceProvider();
        HybridCache cache = sp.GetRequiredService<HybridCache>();

        CurrencyExchangeRateService liveSvc = new(http, cache, store, Options.Create(customOpts), fakeTime);
        IReadOnlyDictionary<string, decimal> rates = await liveSvc.GetRatesAsync("usd", ct);
        _ = rates.Should().ContainKey("EUR").WhoseValue.Should().Be(0.92m);
        _ = http.LastUrl.Should().Be("https://fx.test/latest?from=USD");

        Func<Task> missingTarget = () => liveSvc.ConvertAsync(10m, "USD", "JPY", ct).AsTask();
        _ = await missingTarget.Should().ThrowAsync<InvalidOperationException>();

        // Query string URL without {base}, empty payload, corrupt fallback, null fallback
        StubSafeHttpClient emptyHttp = new(new SafeExternalHttpResponse(200, "   ", new Dictionary<string, IReadOnlyList<string>>(), new Uri("https://fx.test/rates")));
        CurrencyExchangeRateService fallbackEmpty = new(
            emptyHttp,
            cache: null,
            store: store,
            Options.Create(new CurrencyExchangeRateOptions { BaseEndpointUrl = "https://fx.test/latest?token=1" }),
            fakeTime);
        CurrencyConversionResult usedStored = await fallbackEmpty.ConvertAsync(10m, "USD", "EUR", ct);
        _ = usedStored.UsedFallbackCache.Should().BeTrue();
        _ = emptyHttp.LastUrl.Should().Be("https://fx.test/latest?token=1&from=USD");

        InMemoryFxStore badStore = new();
        await badStore.UpsertAsync(new CurrencyExchangeRateCacheEntry { BaseCurrency = "GBP", RatesJson = "{corrupt", FetchedAtUtc = fakeTime.GetUtcNow() }, ct);
        StubSafeHttpClient noRatesHttp = new(new SafeExternalHttpResponse(200, """{"amount":1}""", new Dictionary<string, IReadOnlyList<string>>(), new Uri("https://fx.test/rates")));
        CurrencyExchangeRateService badFallbackSvc = new(noRatesHttp, cache: null, store: badStore, timeProvider: fakeTime);
        Func<Task> failBadFallback = () => badFallbackSvc.GetRatesAsync("GBP", ct).AsTask();
        _ = await failBadFallback.Should().ThrowAsync<InvalidOperationException>();

        await badStore.UpsertAsync(new CurrencyExchangeRateCacheEntry { BaseCurrency = "CAD", RatesJson = "null", FetchedAtUtc = fakeTime.GetUtcNow() }, ct);
        CurrencyExchangeRateService nullFallbackSvc = new(noRatesHttp, cache: null, store: badStore, timeProvider: fakeTime);
        Func<Task> failNullFallback = () => nullFallbackSvc.GetRatesAsync("CAD", ct).AsTask();
        _ = await failNullFallback.Should().ThrowAsync<InvalidOperationException>();

        await badStore.UpsertAsync(new CurrencyExchangeRateCacheEntry { BaseCurrency = "AUD", RatesJson = "   ", FetchedAtUtc = fakeTime.GetUtcNow() }, ct);
        CurrencyExchangeRateService emptyFallbackSvc = new(noRatesHttp, cache: null, store: badStore, timeProvider: fakeTime);
        Func<Task> failEmptyFallback = () => emptyFallbackSvc.GetRatesAsync("AUD", ct).AsTask();
        _ = await failEmptyFallback.Should().ThrowAsync<InvalidOperationException>();

        using CancellationTokenSource canceled = new();
        await canceled.CancelAsync();
        CurrencyExchangeRateService canceledSvc = new(new CancelingHttpClient(), cache: null, store: store, timeProvider: fakeTime);
        Func<Task> canceledCall = () => canceledSvc.GetRatesAsync("USD", canceled.Token).AsTask();
        _ = await canceledCall.Should().ThrowAsync<OperationCanceledException>();
    }

    #endregion

    #region SmartTimerService

    /// <summary>
    /// Verifies <see cref="SmartTimerService"/> guard paths, <see cref="SmartTimerService.ParseTargetScope"/>,
    /// fallback target resolution, error isolation, and command marking.
    /// </summary>
    [Fact]
    [Trait("Member", "EvaluateWorkspaceTimersAsync")]
    public async Task SmartTimerServiceWhenConfiguredWithEdgeCasesCoversGuardsScopeParsingAndFallbacks()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        FakeTimeProvider fakeTime = new(new DateTimeOffset(2026, 12, 19, 12, 0, 0, TimeSpan.Zero));
        ITagRegistry tags = CoreTagRegistryFactory.CreateDefaultRegistry();
        Guid workspaceId = Guid.NewGuid();

        // ParseTargetScope variations
        _ = SmartTimerService.ParseTargetScope(null).Should().Be(OutboundTargetScope.OriginPlatform);
        _ = SmartTimerService.ParseTargetScope("plain text").Should().Be(OutboundTargetScope.OriginPlatform);
        _ = SmartTimerService.ParseTargetScope("[1,2]").Should().Be(OutboundTargetScope.OriginPlatform);
        _ = SmartTimerService.ParseTargetScope("{broken").Should().Be(OutboundTargetScope.OriginPlatform);
        _ = SmartTimerService.ParseTargetScope("""{"targetScope":"AllActiveStreamPlatforms"}""").Should().Be(OutboundTargetScope.AllActiveStreamPlatforms);
        _ = SmartTimerService.ParseTargetScope("""{"TargetScope":1}""").Should().Be(OutboundTargetScope.PrimaryPlatformOnly);
        _ = SmartTimerService.ParseTargetScope("""{"TargetScope":2}""").Should().Be(OutboundTargetScope.AllActiveStreamPlatforms);
        _ = SmartTimerService.ParseTargetScope("""{"metadata":{"simulcast":true}}""").Should().Be(OutboundTargetScope.AllActiveStreamPlatforms);
        _ = SmartTimerService.ParseTargetScope("""{"targetScope":"UnknownScope"}""").Should().Be(OutboundTargetScope.OriginPlatform);
        _ = SmartTimerService.ParseTargetScope("""{"targetScope":99}""").Should().Be(OutboundTargetScope.OriginPlatform);
        _ = SmartTimerService.ParseTargetScope("""{"targetScope":true}""").Should().Be(OutboundTargetScope.OriginPlatform);
        _ = SmartTimerService.ParseTargetScope("""{"metadata":{"targetScope":2}}""").Should().Be(OutboundTargetScope.AllActiveStreamPlatforms);
        _ = SmartTimerService.ParseTargetScope("""{"metadata":"not-an-object"}""").Should().Be(OutboundTargetScope.OriginPlatform);

        SmartTimerService noRepo = new(tags, timeProvider: fakeTime);
        noRepo.RecordChatLine(Guid.Empty);
        _ = (await noRepo.EvaluateDueTimersAsync(ct)).Should().Be(0);
        _ = (await noRepo.EvaluateWorkspaceTimersAsync(Guid.Empty, ct)).Should().Be(0);
        _ = (await noRepo.EvaluateWorkspaceTimersAsync(workspaceId, ct)).Should().Be(0);
        await noRepo.MarkTimerSentFromCommandAsync(Guid.Empty, Guid.NewGuid(), ct);

        InMemorySmartTimerRepo repo = new();
        CommandTestHarness.InMemoryWorkspaceStore wsStore = new();
        wsStore.Workspaces[workspaceId] = new Workspace { Id = workspaceId, Name = " ", PrimaryPlatformId = "" };
        wsStore.Platforms[(workspaceId, "twitch")] = new WorkspacePlatform { Id = Guid.NewGuid(), WorkspaceId = workspaceId, PlatformId = "twitch", PlatformChannelId = "ch-1" };

        SmartTimerService svc = new(
            tags,
            timerRepository: repo,
            workspaceStore: wsStore,
            streamStatusProvider: new StubActiveStreamStatus(["twitch"]),
            outboundDispatcher: null,
            timeProvider: fakeTime);

        _ = (await svc.EvaluateWorkspaceTimersAsync(workspaceId, ct)).Should().Be(0);
        repo.Timers.Add(new WorkspaceTimer { Id = Guid.NewGuid(), WorkspaceId = workspaceId, PoolName = " ", IsEnabled = true, IntervalSeconds = 60, RoutineJson = "hi" });
        _ = (await svc.EvaluateWorkspaceTimersAsync(workspaceId, ct)).Should().Be(0);

        WorkspaceTimer zeroInterval = new() { Id = Guid.NewGuid(), WorkspaceId = workspaceId, PoolName = "zero", IsEnabled = true, IntervalSeconds = 0, RoutineJson = "hi" };
        repo.Timers.Add(zeroInterval);
        _ = (await svc.EvaluateWorkspaceTimersAsync(workspaceId, ct)).Should().Be(0);

        WorkspaceTimer emptyMsg = new() { Id = Guid.NewGuid(), WorkspaceId = workspaceId, PoolName = "empty", IsEnabled = true, IntervalSeconds = 10, RoutineJson = """{"steps":[]}""" };
        WorkspaceTimer gameTimer = new() { Id = Guid.NewGuid(), WorkspaceId = workspaceId, PoolName = "game", IsEnabled = true, IntervalSeconds = 10, GameRestriction = "Hollow Knight", RoutineJson = "Playing HK!" };
        repo.Timers.Add(emptyMsg);
        repo.Timers.Add(gameTimer);

        await svc.MarkTimerSentFromCommandAsync(workspaceId, Guid.NewGuid(), ct);
        await svc.MarkTimerSentFromCommandAsync(workspaceId, gameTimer.Id, ct);

        fakeTime.Advance(TimeSpan.FromSeconds(15));
        _ = (await svc.EvaluateWorkspaceTimersAsync(workspaceId, ct)).Should().Be(1);

        // Sequential removal fallback + workspace exception isolation
        ThrowingTimerRepo throwingRepo = new();
        SmartTimerService throwingSvc = new(tags, timerRepository: throwingRepo, workspaceStore: wsStore, timeProvider: fakeTime);
        _ = (await throwingSvc.EvaluateDueTimersAsync(ct)).Should().Be(0);
    }

    #endregion

    #region HostedServices

    /// <summary>
    /// Verifies <see cref="SmartTimerHostedService"/> and <see cref="CountdownTimerHostedService"/>
    /// honor <see cref="INodeTopology.RunsProcessingSinks"/> and survive transient tick exceptions.
    /// </summary>
    [Fact]
    [Trait("Member", "ExecuteAsync")]
    public async Task TimerHostedServicesWhenNonSinkOrTickFailsSkipOrRecoverCleanly()
    {
        FakeTimeProvider fakeTime = new(new DateTimeOffset(2026, 12, 19, 12, 0, 0, TimeSpan.Zero));
        StubTopology nonSink = new(runsSinks: false);
        StubSmartTimerService smartStub = new();
        StubCountdownTimerService countdownStub = new();

        using SmartTimerHostedService smartNonSink = new(smartStub, fakeTime, pollInterval: TimeSpan.FromSeconds(1), nodeTopology: nonSink);
        await smartNonSink.StartAsync(TestContext.Current.CancellationToken);
        await smartNonSink.StopAsync(TestContext.Current.CancellationToken);
        _ = smartStub.CallCount.Should().Be(0);

        using CountdownTimerHostedService countdownNonSink = new(countdownStub, fakeTime, pollInterval: TimeSpan.FromSeconds(1), nodeTopology: nonSink);
        await countdownNonSink.StartAsync(TestContext.Current.CancellationToken);
        await countdownNonSink.StopAsync(TestContext.Current.CancellationToken);
        _ = countdownStub.CallCount.Should().Be(0);

        smartStub.ThrowOnNext = true;
        using SmartTimerHostedService smartRunning = new(smartStub, fakeTime, pollInterval: TimeSpan.FromSeconds(1));
        await smartRunning.StartAsync(TestContext.Current.CancellationToken);
        DateTimeOffset smartDeadline = DateTimeOffset.UtcNow.AddSeconds(5);
        while (!smartStub.TickCompleted.Task.IsCompleted && DateTimeOffset.UtcNow < smartDeadline)
        {
            await Task.Delay(15, TestContext.Current.CancellationToken);
            fakeTime.Advance(TimeSpan.FromSeconds(1));
        }

        _ = await smartStub.TickCompleted.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        await smartRunning.StopAsync(TestContext.Current.CancellationToken);

        countdownStub.ThrowOnNext = true;
        using CountdownTimerHostedService countdownRunning = new(countdownStub, fakeTime, pollInterval: TimeSpan.FromSeconds(1));
        await countdownRunning.StartAsync(TestContext.Current.CancellationToken);
        DateTimeOffset countdownDeadline = DateTimeOffset.UtcNow.AddSeconds(5);
        while (!countdownStub.TickCompleted.Task.IsCompleted && DateTimeOffset.UtcNow < countdownDeadline)
        {
            await Task.Delay(15, TestContext.Current.CancellationToken);
            fakeTime.Advance(TimeSpan.FromSeconds(1));
        }

        _ = await countdownStub.TickCompleted.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        await countdownRunning.StopAsync(TestContext.Current.CancellationToken);
    }

    /// <summary>
    /// Verifies default in-memory countdown store CRUD, subscription tier alias resolution,
    /// and <see cref="SmartTimerService"/> fallback target resolution and command-marking guards.
    /// </summary>
    [Fact]
    [Trait("Member", "ResolveOriginTargetAsync")]
    public async Task InMemoryStoreTierAliasesAndSmartTimerFallbacksWhenExercisedCoverRemainingBranches()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        FakeTimeProvider fakeTime = new(new DateTimeOffset(2026, 12, 19, 12, 0, 0, TimeSpan.Zero));
        Guid workspaceId = Guid.NewGuid();

        using CountdownTimerService defaultSvc = new(timeProvider: fakeTime);
        _ = (await defaultSvc.GetTimerByIdAsync(workspaceId, Guid.NewGuid(), ct)).Should().BeNull();
        _ = (await defaultSvc.DeletePlatformTriggerAsync(workspaceId, Guid.NewGuid(), "twitch", ct)).Should().BeFalse();
        _ = (await defaultSvc.DeleteTriggerHistoryAsync(workspaceId, Guid.NewGuid(), ct)).Should().Be(0);
        _ = (await defaultSvc.GetTriggerHistoryAsync(workspaceId, Guid.NewGuid(), limit: 10, ct)).Should().BeEmpty();

        WorkspaceCountdownTimer created = await defaultSvc.CreateTimerAsync(
            new CreateCountdownTimerRequest(workspaceId, "Default Store", "default-store", InitialDurationSeconds: 60),
            ct);
        _ = await defaultSvc.UpdateTimerAsync(
            new UpdateCountdownTimerRequest(workspaceId, created.Id, Name: "Default Store Updated"),
            ct);
        _ = (await defaultSvc.GetTimerByIdAsync(workspaceId, created.Id, ct)).Should().NotBeNull();

        Func<Task> startMissing = () => defaultSvc.StartAsync(workspaceId, Guid.NewGuid(), ct).AsTask();
        _ = await startMissing.Should().ThrowAsync<KeyNotFoundException>();
        _ = await defaultSvc.StartAsync(workspaceId, created.Id, ct);
        _ = await defaultSvc.StartAsync(workspaceId, created.Id, ct);

        CountdownTimerPlatformTriggerConfig tierConfig = new()
        {
            DirectSubTierSeconds = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase)
            {
                ["1"] = 10,
                ["2"] = 20,
                ["3"] = 30,
                ["1000"] = 15,
                ["2000"] = 25,
                ["3000"] = 35,
                ["prime"] = 12,
                ["default"] = 5,
            },
        };
        _ = await defaultSvc.UpsertPlatformTriggerAsync(workspaceId, created.Id, "twitch", true, tierConfig, ct);
        _ = await defaultSvc.UpsertPlatformTriggerAsync(workspaceId, created.Id, "twitch", false, tierConfig, ct);
        _ = (await defaultSvc.DeletePlatformTriggerAsync(workspaceId, created.Id, "twitch", ct)).Should().BeTrue();
        _ = (await defaultSvc.DeletePlatformTriggerAsync(workspaceId, created.Id, "twitch", ct)).Should().BeFalse();

        _ = await defaultSvc.UpsertPlatformTriggerAsync(workspaceId, created.Id, "youtube", true, tierConfig, ct);
        string[] tiers = ["1", "2", "3", "tier1", "tier2", "tier3", "1000", "2000", "3000", "prime", "unknown"];
        foreach (string tier in tiers)
        {
            _ = await defaultSvc.HandlePlatformEventAsync(
                new CountdownTimerPlatformEventRequest(
                    workspaceId,
                    "youtube",
                    "subscribe",
                    ActorUserId: "u1",
                    ActorDisplayName: "Alice",
                    Tier: tier),
                ct);
        }

        _ = (await defaultSvc.GetTriggerHistoryAsync(workspaceId, created.Id, limit: 50, ct)).Should().NotBeEmpty();
        _ = (await defaultSvc.DeleteTriggerHistoryAsync(workspaceId, created.Id, ct)).Should().BeGreaterThan(0);

        // Cover SmartTimerService.ResolveOriginTargetAsync fallback to active stream platform + MarkTimerSentFromCommandAsync guards
        ITagRegistry tags = CoreTagRegistryFactory.CreateDefaultRegistry();
        InMemorySmartTimerRepo repo = new();
        CommandTestHarness.InMemoryWorkspaceStore wsStore = new();
        wsStore.Workspaces[workspaceId] = new Workspace { Id = workspaceId, Name = " ", PrimaryPlatformId = "" };
        wsStore.Platforms[(workspaceId, "youtube")] = new WorkspacePlatform { Id = Guid.NewGuid(), WorkspaceId = workspaceId, PlatformId = "youtube", PlatformChannelId = "yt-chan" };

        WorkspaceTimer disabled = new() { Id = Guid.NewGuid(), WorkspaceId = workspaceId, PoolName = "p", IsEnabled = false, IntervalSeconds = 10, RoutineJson = "x" };
        WorkspaceTimer noPool = new() { Id = Guid.NewGuid(), WorkspaceId = workspaceId, PoolName = " ", IsEnabled = true, IntervalSeconds = 10, RoutineJson = "x" };
        WorkspaceTimer eligible = new() { Id = Guid.NewGuid(), WorkspaceId = workspaceId, PoolName = "p", IsEnabled = true, IntervalSeconds = 10, RoutineJson = "Hello!" };
        WorkspaceTimer wrongGame = new() { Id = Guid.NewGuid(), WorkspaceId = workspaceId, PoolName = "g", IsEnabled = true, IntervalSeconds = 10, GameRestriction = "Other", RoutineJson = "Other!" };
        repo.Timers.AddRange([disabled, noPool, eligible, wrongGame]);

        SmartTimerService smartSvc = new(
            tags,
            timerRepository: repo,
            workspaceStore: wsStore,
            streamStatusProvider: new StubActiveStreamStatus(["youtube"]),
            outboundDispatcher: null,
            timeProvider: fakeTime);

        await smartSvc.MarkTimerSentFromCommandAsync(workspaceId, disabled.Id, ct);
        await smartSvc.MarkTimerSentFromCommandAsync(workspaceId, noPool.Id, ct);
        await smartSvc.MarkTimerSentFromCommandAsync(workspaceId, wrongGame.Id, ct);
        await smartSvc.MarkTimerSentFromCommandAsync(workspaceId, eligible.Id, ct);
        smartSvc.RecordChatLine(workspaceId);
        fakeTime.Advance(TimeSpan.FromSeconds(15));
        _ = (await smartSvc.EvaluateWorkspaceTimersAsync(workspaceId, ct)).Should().Be(1);
    }

    #endregion

    /// <summary>
    /// Minimal in-memory <see cref="ICountdownTimerStore"/> mirroring the service fallback behavior for store branch tests.
    /// </summary>
    /// <param name="timeProvider">The clock used to populate default creation timestamps.</param>
    private sealed class SpyCountdownTimerStore(TimeProvider timeProvider) : ICountdownTimerStore
    {
        /// <summary>Stored timers keyed by ID.</summary>
        private readonly ConcurrentDictionary<Guid, WorkspaceCountdownTimer> _timers = new();

        /// <summary>Stored triggers keyed by timer ID and platform ID.</summary>
        private readonly ConcurrentDictionary<Guid, ConcurrentDictionary<string, WorkspaceCountdownTimerPlatformTrigger>> _triggers = new();

        /// <summary>Stored history entries keyed by timer ID.</summary>
        private readonly ConcurrentDictionary<Guid, List<WorkspaceCountdownTimerHistoryEntry>> _history = new();

        /// <inheritdoc />
        public ValueTask<IReadOnlyList<WorkspaceCountdownTimer>> ListTimersAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<WorkspaceCountdownTimer>>([.. this._timers.Values.Where(t => t.WorkspaceId == workspaceId)]);

        /// <inheritdoc />
        public ValueTask<IReadOnlyList<WorkspaceCountdownTimer>> ListDueCandidateTimersAsync(CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<WorkspaceCountdownTimer>>([.. this._timers.Values]);

        /// <inheritdoc />
        public ValueTask<WorkspaceCountdownTimer?> GetTimerByIdAsync(Guid workspaceId, Guid timerId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._timers.TryGetValue(timerId, out WorkspaceCountdownTimer? found) && found.WorkspaceId == workspaceId ? found : null);

        /// <inheritdoc />
        public ValueTask<WorkspaceCountdownTimer?> GetTimerBySlugOrNameAsync(Guid workspaceId, string nameOrSlug, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._timers.Values.FirstOrDefault(t =>
                t.WorkspaceId == workspaceId
                && (string.Equals(t.TimerSlug, nameOrSlug, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(t.Name, nameOrSlug, StringComparison.OrdinalIgnoreCase))));

        /// <inheritdoc />
        public ValueTask<WorkspaceCountdownTimer> UpsertTimerAsync(WorkspaceCountdownTimer timer, CancellationToken cancellationToken = default)
        {
            if (timer.CreatedAtUtc == default)
            {
                timer.CreatedAtUtc = timeProvider.GetUtcNow();
            }

            this._timers[timer.Id] = timer;
            return ValueTask.FromResult(timer);
        }

        /// <inheritdoc />
        public ValueTask<bool> DeleteTimerAsync(Guid workspaceId, Guid timerId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._timers.TryGetValue(timerId, out WorkspaceCountdownTimer? t) && t.WorkspaceId == workspaceId && this._timers.TryRemove(timerId, out _));

        /// <inheritdoc />
        public ValueTask<IReadOnlyList<WorkspaceCountdownTimerPlatformTrigger>> GetPlatformTriggersAsync(Guid workspaceId, Guid timerId, CancellationToken cancellationToken = default) =>
            this._triggers.TryGetValue(timerId, out ConcurrentDictionary<string, WorkspaceCountdownTimerPlatformTrigger>? map)
                ? ValueTask.FromResult<IReadOnlyList<WorkspaceCountdownTimerPlatformTrigger>>([.. map.Values.Where(x => x.WorkspaceId == workspaceId)])
                : ValueTask.FromResult<IReadOnlyList<WorkspaceCountdownTimerPlatformTrigger>>([]);

        /// <inheritdoc />
        public ValueTask<WorkspaceCountdownTimerPlatformTrigger> UpsertPlatformTriggerAsync(WorkspaceCountdownTimerPlatformTrigger trigger, CancellationToken cancellationToken = default)
        {
            ConcurrentDictionary<string, WorkspaceCountdownTimerPlatformTrigger> map = this._triggers.GetOrAdd(trigger.TimerId, static _ => new(StringComparer.OrdinalIgnoreCase));
            if (map.TryGetValue(trigger.PlatformId, out WorkspaceCountdownTimerPlatformTrigger? existing))
            {
                trigger.Id = existing.Id;
            }

            map[trigger.PlatformId] = trigger;
            return ValueTask.FromResult(trigger);
        }

        /// <inheritdoc />
        public ValueTask<bool> DeletePlatformTriggerAsync(Guid workspaceId, Guid timerId, string platformId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._triggers.TryGetValue(timerId, out ConcurrentDictionary<string, WorkspaceCountdownTimerPlatformTrigger>? map)
                && map.TryGetValue(platformId, out WorkspaceCountdownTimerPlatformTrigger? existing)
                && existing.WorkspaceId == workspaceId
                && map.TryRemove(platformId, out _));

        /// <inheritdoc />
        public ValueTask<IReadOnlyList<WorkspaceCountdownTimerHistoryEntry>> GetHistoryAsync(Guid workspaceId, Guid timerId, int limit = 200, CancellationToken cancellationToken = default) =>
            this._history.TryGetValue(timerId, out List<WorkspaceCountdownTimerHistoryEntry>? list)
                ? ValueTask.FromResult<IReadOnlyList<WorkspaceCountdownTimerHistoryEntry>>([.. list.Where(e => e.WorkspaceId == workspaceId).Take(limit)])
                : ValueTask.FromResult<IReadOnlyList<WorkspaceCountdownTimerHistoryEntry>>([]);

        /// <inheritdoc />
        public ValueTask AddHistoryEntryAsync(WorkspaceCountdownTimerHistoryEntry entry, CancellationToken cancellationToken = default)
        {
            this._history.GetOrAdd(entry.TimerId, static _ => []).Add(entry);
            return ValueTask.CompletedTask;
        }

        /// <inheritdoc />
        public ValueTask<int> DeleteHistoryAsync(Guid workspaceId, Guid timerId, CancellationToken cancellationToken = default) =>
            this._history.TryGetValue(timerId, out List<WorkspaceCountdownTimerHistoryEntry>? list)
                ? ValueTask.FromResult(list.RemoveAll(e => e.WorkspaceId == workspaceId))
                : ValueTask.FromResult(0);
    }

    /// <summary>
    /// Simple in-memory exchange rate cache store.
    /// </summary>
    private sealed class InMemoryFxStore : ICurrencyExchangeRateStore
    {
        /// <summary>Cached entries by base currency code.</summary>
        private readonly ConcurrentDictionary<string, CurrencyExchangeRateCacheEntry> _entries = new(StringComparer.OrdinalIgnoreCase);

        /// <inheritdoc />
        public ValueTask<CurrencyExchangeRateCacheEntry?> GetByBaseCurrencyAsync(string baseCurrency, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._entries.GetValueOrDefault(baseCurrency));

        /// <inheritdoc />
        public ValueTask UpsertAsync(CurrencyExchangeRateCacheEntry entry, CancellationToken cancellationToken = default)
        {
            this._entries[entry.BaseCurrency] = entry;
            return ValueTask.CompletedTask;
        }
    }

    /// <summary>
    /// Stub <see cref="ISafeExternalHttpClient"/> returning a fixed response and capturing the requested URL.
    /// </summary>
    /// <param name="response">Fixed HTTP response.</param>
    private sealed class StubSafeHttpClient(SafeExternalHttpResponse response) : ISafeExternalHttpClient
    {
        /// <summary>Gets the most recent request URL sent through this stub.</summary>
        public string? LastUrl { get; private set; }

        /// <inheritdoc />
        public ValueTask<SafeExternalHttpResponse> SendAsync(SafeExternalHttpRequest request, CancellationToken cancellationToken = default)
        {
            this.LastUrl = request.Url;
            return ValueTask.FromResult(response);
        }
    }

    /// <summary>
    /// Stub <see cref="ISafeExternalHttpClient"/> that always throws <see cref="OperationCanceledException"/>.
    /// </summary>
    private sealed class CancelingHttpClient : ISafeExternalHttpClient
    {
        /// <inheritdoc />
        public ValueTask<SafeExternalHttpResponse> SendAsync(SafeExternalHttpRequest request, CancellationToken cancellationToken = default) =>
            throw new OperationCanceledException(cancellationToken);
    }

    /// <summary>
    /// Minimal in-memory <see cref="ITimerRepository"/> for smart timer coverage tests.
    /// </summary>
    private sealed class InMemorySmartTimerRepo : ITimerRepository
    {
        /// <summary>Stored timers.</summary>
        public List<WorkspaceTimer> Timers { get; } = [];

        /// <inheritdoc />
        public ValueTask<IReadOnlyList<WorkspaceTimer>> GetTimersAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<WorkspaceTimer>>([.. this.Timers.Where(t => t.WorkspaceId == workspaceId)]);

        /// <inheritdoc />
        public ValueTask<WorkspaceTimer?> GetByIdAsync(Guid workspaceId, Guid timerId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this.Timers.FirstOrDefault(t => t.WorkspaceId == workspaceId && t.Id == timerId));

        /// <inheritdoc />
        public ValueTask<WorkspaceTimer?> GetByCommandTriggerAsync(Guid workspaceId, string trigger, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<WorkspaceTimer?>(null);

        /// <inheritdoc />
        public ValueTask<WorkspaceTimer> UpsertAsync(WorkspaceTimer timer, CancellationToken cancellationToken = default)
        {
            _ = this.Timers.RemoveAll(t => t.Id == timer.Id);
            this.Timers.Add(timer);
            return ValueTask.FromResult(timer);
        }

        /// <inheritdoc />
        public ValueTask DeleteAsync(Guid workspaceId, Guid timerId, CancellationToken cancellationToken = default)
        {
            _ = this.Timers.RemoveAll(t => t.WorkspaceId == workspaceId && t.Id == timerId);
            return ValueTask.CompletedTask;
        }
    }

    /// <summary>
    /// <see cref="ITimerRepository"/> that throws on reads to verify per-workspace fault isolation.
    /// </summary>
    private sealed class ThrowingTimerRepo : ITimerRepository
    {
        /// <inheritdoc />
        public ValueTask<IReadOnlyList<WorkspaceTimer>> GetTimersAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("Simulated timer repo outage.");

        /// <inheritdoc />
        public ValueTask<WorkspaceTimer?> GetByIdAsync(Guid workspaceId, Guid timerId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<WorkspaceTimer?>(null);

        /// <inheritdoc />
        public ValueTask<WorkspaceTimer?> GetByCommandTriggerAsync(Guid workspaceId, string trigger, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<WorkspaceTimer?>(null);

        /// <inheritdoc />
        public ValueTask<WorkspaceTimer> UpsertAsync(WorkspaceTimer timer, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(timer);

        /// <inheritdoc />
        public ValueTask DeleteAsync(Guid workspaceId, Guid timerId, CancellationToken cancellationToken = default) =>
            ValueTask.CompletedTask;
    }

    /// <summary>
    /// Stub <see cref="IStreamStatusProvider"/> returning fixed active platforms.
    /// </summary>
    /// <param name="activePlatforms">Active platform identifiers.</param>
    private sealed class StubActiveStreamStatus(IReadOnlyList<string> activePlatforms) : IStreamStatusProvider
    {
        /// <inheritdoc />
        public ValueTask<bool> IsStreamLiveAsync(Guid workspaceId, string? platformId = null, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(true);

        /// <inheritdoc />
        public ValueTask<string?> GetCurrentGameCategoryAsync(Guid workspaceId, string? platformId = null, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<string?>("Other Game");

        /// <inheritdoc />
        public ValueTask<IReadOnlyList<string>> GetActiveStreamPlatformIdsAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(activePlatforms);
    }

    /// <summary>
    /// Minimal <see cref="INodeTopology"/> stub controlling sink execution.
    /// </summary>
    /// <param name="runsSinks">Whether processing sinks run on this node.</param>
    private sealed class StubTopology(bool runsSinks) : INodeTopology
    {
        /// <inheritdoc />
        public string InstanceId => "test-node";

        /// <inheritdoc />
        public NodeMode Mode => runsSinks ? NodeMode.AllInOne : NodeMode.Source;

        /// <inheritdoc />
        public int ShardId => 0;

        /// <inheritdoc />
        public int TotalShards => 1;

        /// <inheritdoc />
        public bool RunsPlatformSources => true;

        /// <inheritdoc />
        public bool RunsProcessingSinks => runsSinks;

        /// <inheritdoc />
        public bool RunsWebFrontend => false;

        /// <inheritdoc />
        public bool HostsClusterHub => false;
    }

    /// <summary>
    /// Stub <see cref="ISmartTimerService"/> supporting fault injection and completion signaling.
    /// </summary>
    private sealed class StubSmartTimerService : ISmartTimerService
    {
        /// <summary>Gets the number of tick evaluations observed.</summary>
        public int CallCount { get; private set; }

        /// <summary>Gets or sets whether the next tick throws a transient exception.</summary>
        public bool ThrowOnNext { get; set; }

        /// <summary>Gets the completion signal fired once a tick finishes.</summary>
        public TaskCompletionSource<bool> TickCompleted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        /// <inheritdoc />
        public void RecordChatLine(Guid workspaceId) { }

        /// <inheritdoc />
        public ValueTask<int> EvaluateDueTimersAsync(CancellationToken cancellationToken = default)
        {
            this.CallCount++;
            _ = this.TickCompleted.TrySetResult(true);
            return this.ThrowOnNext ? throw new InvalidOperationException("Transient tick failure.") : ValueTask.FromResult(0);
        }

        /// <inheritdoc />
        public ValueTask<int> EvaluateWorkspaceTimersAsync(Guid workspaceId, CancellationToken cancellationToken = default) => ValueTask.FromResult(0);

        /// <inheritdoc />
        public ValueTask MarkTimerSentFromCommandAsync(Guid workspaceId, Guid timerId, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
    }

    /// <summary>
    /// Stub <see cref="ICountdownTimerService"/> supporting fault injection and completion signaling.
    /// </summary>
    private sealed class StubCountdownTimerService : ICountdownTimerService
    {
        /// <inheritdoc />
        public event EventHandler<CountdownTimerChangedEventArgs>? TimerChanged
        {
            add { }
            remove { }
        }

        /// <summary>Gets the number of transition ticks observed.</summary>
        public int CallCount { get; private set; }

        /// <summary>Gets or sets whether the next tick throws a transient exception.</summary>
        public bool ThrowOnNext { get; set; }

        /// <summary>Gets the completion signal fired once a tick finishes.</summary>
        public TaskCompletionSource<bool> TickCompleted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        /// <inheritdoc />
        public ValueTask<WorkspaceCountdownTimer> CreateTimerAsync(CreateCountdownTimerRequest request, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc />
        public ValueTask<WorkspaceCountdownTimer> UpdateTimerAsync(UpdateCountdownTimerRequest request, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc />
        public ValueTask<bool> DeleteTimerAsync(Guid workspaceId, Guid timerId, CancellationToken cancellationToken = default) => ValueTask.FromResult(false);

        /// <inheritdoc />
        public ValueTask<IReadOnlyList<CountdownTimerSnapshot>> ListTimersAsync(Guid workspaceId, CancellationToken cancellationToken = default) => ValueTask.FromResult<IReadOnlyList<CountdownTimerSnapshot>>([]);

        /// <inheritdoc />
        public ValueTask<CountdownTimerSnapshot?> GetTimerAsync(Guid workspaceId, string nameOrSlug, CancellationToken cancellationToken = default) => ValueTask.FromResult<CountdownTimerSnapshot?>(null);

        /// <inheritdoc />
        public ValueTask<CountdownTimerSnapshot?> GetTimerByIdAsync(Guid workspaceId, Guid timerId, CancellationToken cancellationToken = default) => ValueTask.FromResult<CountdownTimerSnapshot?>(null);

        /// <inheritdoc />
        public ValueTask<CountdownTimerSnapshot> StartAsync(Guid workspaceId, Guid timerId, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc />
        public ValueTask<CountdownTimerSnapshot> PauseAsync(Guid workspaceId, Guid timerId, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc />
        public ValueTask<CountdownTimerSnapshot> ResumeAsync(Guid workspaceId, Guid timerId, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc />
        public ValueTask<CountdownTimerSnapshot> ResetAsync(Guid workspaceId, Guid timerId, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc />
        public ValueTask<CountdownTimerTriggerOutcome> AdjustManualDurationAsync(Guid workspaceId, Guid timerId, long deltaSeconds, string? actorName = null, string? description = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc />
        public ValueTask<IReadOnlyList<CountdownTimerPlatformTriggerSummary>> GetPlatformTriggersAsync(Guid workspaceId, Guid timerId, CancellationToken cancellationToken = default) => ValueTask.FromResult<IReadOnlyList<CountdownTimerPlatformTriggerSummary>>([]);

        /// <inheritdoc />
        public ValueTask<CountdownTimerPlatformTriggerSummary> UpsertPlatformTriggerAsync(Guid workspaceId, Guid timerId, string platformId, bool isEnabled, CountdownTimerPlatformTriggerConfig config, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc />
        public ValueTask<bool> DeletePlatformTriggerAsync(Guid workspaceId, Guid timerId, string platformId, CancellationToken cancellationToken = default) => ValueTask.FromResult(false);

        /// <inheritdoc />
        public ValueTask<IReadOnlyList<WorkspaceCountdownTimerHistoryEntry>> GetTriggerHistoryAsync(Guid workspaceId, Guid timerId, int limit = 200, CancellationToken cancellationToken = default) => ValueTask.FromResult<IReadOnlyList<WorkspaceCountdownTimerHistoryEntry>>([]);

        /// <inheritdoc />
        public ValueTask<int> DeleteTriggerHistoryAsync(Guid workspaceId, Guid timerId, CancellationToken cancellationToken = default) => ValueTask.FromResult(0);

        /// <inheritdoc />
        public ValueTask<CountdownTimerTriggerOutcome> TriggerExternalAsync(ExternalCountdownTimerTriggerRequest request, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc />
        public ValueTask<CountdownTimerIncreaseResult> TryIncreaseFromLoyaltyStoreAsync(Guid workspaceId, string timerSlug, TimeSpan increaseDuration, string platformId, string platformUserId, string displayName, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc />
        public ValueTask<ChannelPointRedemptionHandlerResult> HandleChannelPointRedemptionAsync(ChannelPointRedemptionRequestedEvent redemption, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc />
        public ValueTask<CountdownTimerPlatformEventBatchResult> HandlePlatformEventAsync(CountdownTimerPlatformEventRequest request, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc />
        public ValueTask<int> ProcessDueTransitionsAsync(CancellationToken cancellationToken = default)
        {
            this.CallCount++;
            _ = this.TickCompleted.TrySetResult(true);
            return this.ThrowOnNext ? throw new InvalidOperationException("Transient countdown failure.") : ValueTask.FromResult(0);
        }

        /// <inheritdoc />
        public string FormatDisplay(WorkspaceCountdownTimer timer, DateTimeOffset? utcNow = null) => "00:00:00";
    }
}
