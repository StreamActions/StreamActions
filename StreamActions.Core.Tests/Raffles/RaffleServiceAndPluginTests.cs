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
using StreamActions.Core.Commands;
using StreamActions.Core.Engagement;
using StreamActions.Core.Entities.Features;
using StreamActions.Core.Entities.Permissions;
using StreamActions.Core.Entities.Workspaces;
using StreamActions.Core.Events;
using StreamActions.Core.Loyalty;
using StreamActions.Core.Messaging;
using StreamActions.Core.Permissions;
using StreamActions.Core.Raffles;
using StreamActions.Core.Workspaces;
using System.Diagnostics.CodeAnalysis;
using Xunit;

namespace StreamActions.Core.Tests.Raffles;

/// <summary>
/// Comprehensive unit tests for <see cref="RaffleService"/>, <see cref="RaffleWinnerChatCatchInterceptor"/>,
/// <see cref="RaffleKeywordEntryInterceptor"/>, <see cref="RaffleActiveEngagementContributor"/>,
/// <see cref="RaffleAutoCloseParticipant"/>, <see cref="RaffleCommandHandler"/>,
/// <see cref="TicketCommandHandler"/>, and <see cref="RafflesPlugin"/>.
/// </summary>
public sealed class RaffleServiceAndPluginTests
{
    #region OpenAsync

    /// <summary>
    /// Verifies that <see cref="RaffleService.OpenAsync"/> enforces <see cref="WorkspaceEngagementSettings.MaxActiveRaffles"/>,
    /// maintains at most one active primary raffle per workspace, and initializes <see cref="WorkspaceRaffle.ClosesAtUtc"/>.
    /// </summary>
    [Fact]
    [Trait("Member", "OpenAsync")]
    public async Task OpenAsyncWhenLimitReachedEnforcesMaxActiveRafflesAndPrimaryUniqueness()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Guid workspaceId = Guid.CreateVersion7();
        FakeTimeProvider fakeTime = new(new DateTimeOffset(2026, 12, 6, 10, 0, 0, TimeSpan.Zero));
        InMemoryRaffleStore raffleStore = new();
        InMemoryEngagementSettingsStore settingsStore = new(new WorkspaceEngagementSettings
        {
            WorkspaceId = workspaceId,
            MaxActiveRaffles = 2,
        });
        RaffleService service = new(raffleStore, settingsStore, timeProvider: fakeTime);

        WorkspaceRaffle r1 = await service.CreateDraftAsync(new RaffleDraft(workspaceId, "Raffle One", AutoCloseDurationSeconds: 120), ct);
        WorkspaceRaffle r2 = await service.CreateDraftAsync(new RaffleDraft(workspaceId, "Raffle Two"), ct);
        WorkspaceRaffle r3 = await service.CreateDraftAsync(new RaffleDraft(workspaceId, "Raffle Three"), ct);

        WorkspaceRaffle opened1 = await service.OpenAsync(workspaceId, r1.Id, cancellationToken: ct);
        _ = opened1.IsPrimary.Should().BeTrue();
        _ = opened1.ClosesAtUtc.Should().Be(fakeTime.GetUtcNow().AddSeconds(120));

        WorkspaceRaffle opened2 = await service.OpenAsync(workspaceId, r2.Id, setAsPrimary: true, cancellationToken: ct);
        _ = opened2.IsPrimary.Should().BeTrue();
        _ = (await service.GetByIdAsync(workspaceId, r1.Id, cancellationToken: ct))!.IsPrimary.Should().BeFalse();

        Func<Task> openThird = async () =>
            _ = await service.OpenAsync(workspaceId, r3.Id, cancellationToken: ct).ConfigureAwait(false);
        _ = await openThird.Should().ThrowAsync<InvalidOperationException>().WithMessage("*maximum of 2*");
    }

    #endregion

    #region EnterAsync

    /// <summary>
    /// Verifies weighted ticket calculation across <see cref="RaffleWeightStackingMode.HighestMatch"/> and
    /// <see cref="RaffleWeightStackingMode.Additive"/> for tiers, roles, Discord roles, custom groups, and multipliers,
    /// charging <see cref="WorkspaceRaffle.EntryCostPoints"/> ONLY for purchased entries and clamping by <see cref="WorkspaceRaffle.MaxTotalTicketsPerViewer"/>.
    /// </summary>
    [Fact]
    [Trait("Member", "EnterAsync")]
    public async Task EnterAsyncWeightedModesEntryCostAndMaxTotalTicketsCapCalculatesTicketsAndChargesOnlyPurchased()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Guid workspaceId = Guid.CreateVersion7();
        Guid customGroupId = Guid.CreateVersion7();
        FakeTimeProvider fakeTime = new(new DateTimeOffset(2026, 12, 6, 10, 0, 0, TimeSpan.Zero));

        InMemoryRaffleStore raffleStore = new();
        InMemoryViewerProfileStore profileStore = new();
        InMemoryPermissionStore permissionStore = new();

        Guid viewerId = profileStore.SeedViewer(workspaceId, "twitch", "u1", "WeightedViewer", points: 1000);
        profileStore.LinkIdentity(workspaceId, viewerId, "discord", "d1", "WeightedDiscord");
        permissionStore.SetRoster(workspaceId, "twitch", "u1", PlatformUserDesignations.Follower | PlatformUserDesignations.Vip | PlatformUserDesignations.Subscriber);
        permissionStore.SetUserGroups(workspaceId, "discord", "d1", [customGroupId]);

        EngagementEligibilityEvaluator evaluator = new(permissionStore, viewerProfileStore: profileStore);
        RaffleService service = new(
            raffleStore,
            eligibilityEvaluator: evaluator,
            profileStore: profileStore,
            permissionStore: permissionStore,
            timeProvider: fakeTime);

        List<RaffleWeightRule> rules =
        [
            new(RaffleWeightRuleKind.Follower, BonusEntries: 1),
            new(RaffleWeightRuleKind.Vip, BonusEntries: 3),
            new(RaffleWeightRuleKind.SubscriptionTier, BonusEntries: 0, TicketMultiplier: 2.0, MinimumSubscriptionTier: 1),
            new(RaffleWeightRuleKind.CustomGroup, BonusEntries: 4, CustomGroupId: customGroupId),
            new(RaffleWeightRuleKind.DiscordRole, BonusEntries: 2, DiscordRoleId: "boosters"),
        ];

        // 1. HighestMatch: purchased = 2 -> SubTier 2x gives +2, Vip gives +3, CustomGroup gives +4, DiscordRole gives +2 -> max = +4 -> 2 + 4 = 6.
        WorkspaceRaffle highestRaffle = await service.CreateDraftAsync(new RaffleDraft(
            workspaceId,
            "Highest Match Raffle",
            EntryCostPoints: 50,
            MaxEntriesPerViewer: 3,
            WeightStackingMode: RaffleWeightStackingMode.HighestMatch,
            WeightRules: rules), ct);
        _ = await service.OpenAsync(workspaceId, highestRaffle.Id, cancellationToken: ct);

        RaffleEnterResult highestResult = await service.EnterAsync(new RaffleEnterRequest(
            workspaceId,
            highestRaffle.Id,
            "twitch",
            "u1",
            "WeightedViewer",
            RequestedEntries: 2,
            DiscordRoleIds: ["boosters"]), ct);

        _ = highestResult.Succeeded.Should().BeTrue();
        _ = highestResult.PointsCharged.Should().Be(100); // 2 * 50 only; zero charge for bonus tickets
        _ = highestResult.Entry!.PurchasedEntries.Should().Be(2);
        _ = highestResult.Entry.BonusEntries.Should().Be(4);
        _ = highestResult.Entry.EffectiveTickets.Should().Be(6);
        _ = (await profileStore.GetProfileAsync(workspaceId, "twitch", "u1", ct))!.Points.Should().Be(900);

        // Exceeding MaxEntriesPerViewer (2 + 2 > 3) is rejected without charging points.
        RaffleEnterResult overLimit = await service.EnterAsync(new RaffleEnterRequest(
            workspaceId,
            highestRaffle.Id,
            "twitch",
            "u1",
            "WeightedViewer",
            RequestedEntries: 2), ct);
        _ = overLimit.Succeeded.Should().BeFalse();
        _ = overLimit.FailureReason.Should().Be("max_entries_reached");
        _ = (await profileStore.GetProfileAsync(workspaceId, "twitch", "u1", ct))!.Points.Should().Be(900);

        // 2. Additive without cap: purchased = 2 -> 1 + 3 + 2 (2x) + 4 + 2 = 12 bonus -> 14 total.
        // With MaxTotalTicketsPerViewer = 10 -> clamped to 10 (purchased 2, bonus 8).
        WorkspaceRaffle additiveRaffle = await service.CreateDraftAsync(new RaffleDraft(
            workspaceId,
            "Additive Capped Raffle",
            EntryCostPoints: 50,
            MaxEntriesPerViewer: 3,
            MaxTotalTicketsPerViewer: 10,
            WeightStackingMode: RaffleWeightStackingMode.Additive,
            WeightRules: rules), ct);
        _ = await service.OpenAsync(workspaceId, additiveRaffle.Id, cancellationToken: ct);

        RaffleEnterResult additiveResult = await service.EnterAsync(new RaffleEnterRequest(
            workspaceId,
            additiveRaffle.Id,
            "twitch",
            "u1",
            "WeightedViewer",
            RequestedEntries: 2,
            DiscordRoleIds: ["boosters"]), ct);

        _ = additiveResult.Succeeded.Should().BeTrue();
        _ = additiveResult.PointsCharged.Should().Be(100);
        _ = additiveResult.Entry!.PurchasedEntries.Should().Be(2);
        _ = additiveResult.Entry.BonusEntries.Should().Be(8);
        _ = additiveResult.Entry.EffectiveTickets.Should().Be(10);
        _ = (await profileStore.GetProfileAsync(workspaceId, "twitch", "u1", ct))!.Points.Should().Be(800);
    }

    /// <summary>
    /// Verifies that <see cref="RaffleService.EnterAsync"/> enforces <see cref="EngagementEligibilityRules.AllowedPlatformIds"/>
    /// separately for chat channels vs non-chat channels (requiring a linked identity on an allowed platform).
    /// </summary>
    [Fact]
    [Trait("Member", "EnterAsync")]
    public async Task EnterAsyncAllowedPlatformIdsEnforcesChatVsNonChatLinkedIdentityRules()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Guid workspaceId = Guid.CreateVersion7();

        InMemoryRaffleStore raffleStore = new();
        InMemoryViewerProfileStore profileStore = new();
        Guid linkedViewerId = profileStore.SeedViewer(workspaceId, "twitch", "tw1", "LinkedUser", points: 100);
        profileStore.LinkIdentity(workspaceId, linkedViewerId, "portal", "p1", "LinkedPortal");
        _ = profileStore.SeedViewer(workspaceId, "portal", "unlinked", "UnlinkedPortal", points: 100);

        EngagementEligibilityEvaluator evaluator = new(viewerProfileStore: profileStore);
        RaffleService service = new(raffleStore, eligibilityEvaluator: evaluator, profileStore: profileStore);

        WorkspaceRaffle raffle = await service.CreateDraftAsync(new RaffleDraft(
            workspaceId,
            "Twitch Only Raffle",
            EligibilityRules: new EngagementEligibilityRules(AllowedPlatformIds: ["twitch"])), ct);
        _ = await service.OpenAsync(workspaceId, raffle.Id, cancellationToken: ct);

        // Chat entry from kick is blocked.
        RaffleEnterResult kickChat = await service.EnterAsync(new RaffleEnterRequest(
            workspaceId, raffle.Id, "kick", "k1", "KickUser", IsNonChatChannel: false), ct);
        _ = kickChat.Succeeded.Should().BeFalse();
        _ = kickChat.FailureReason.Should().Be("platform_not_allowed");

        // Non-chat entry from unlinked portal viewer is blocked.
        RaffleEnterResult unlinkedPortal = await service.EnterAsync(new RaffleEnterRequest(
            workspaceId, raffle.Id, "portal", "unlinked", "UnlinkedPortal", IsNonChatChannel: true), ct);
        _ = unlinkedPortal.Succeeded.Should().BeFalse();
        _ = unlinkedPortal.FailureReason.Should().Be("linked_platform_required");

        // Non-chat entry from portal viewer linked to twitch succeeds under canonical ViewerProfileId.
        RaffleEnterResult linkedPortal = await service.EnterAsync(new RaffleEnterRequest(
            workspaceId, raffle.Id, "portal", "p1", "LinkedPortal", IsNonChatChannel: true), ct);
        _ = linkedPortal.Succeeded.Should().BeTrue();
        _ = linkedPortal.Entry!.ViewerProfileId.Should().Be(linkedViewerId);
    }

    #endregion

    #region CancelAndClearAsync

    /// <summary>
    /// Verifies that <see cref="RaffleService.CancelAndClearAsync"/> atomically refunds <see cref="WorkspaceRaffleEntry.PointsPaid"/>
    /// to every unrefunded entrant's canonical profile when <see cref="WorkspaceRaffle.RefundOnCancelBeforeDraw"/> is true
    /// and zero winners have been drawn, and skips refunds after a winner is drawn.
    /// </summary>
    [Fact]
    [Trait("Member", "CancelAndClearAsync")]
    public async Task CancelAndClearAsyncBeforeDrawVsAfterDrawRefundsOnlyBeforeWinnerDrawn()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Guid workspaceId = Guid.CreateVersion7();

        InMemoryRaffleStore raffleStore = new();
        InMemoryViewerProfileStore profileStore = new();
        _ = profileStore.SeedViewer(workspaceId, "twitch", "u1", "Alice", points: 200);
        _ = profileStore.SeedViewer(workspaceId, "twitch", "u2", "Bob", points: 150);

        EngagementEligibilityEvaluator evaluator = new(viewerProfileStore: profileStore);
        RaffleService service = new(raffleStore, eligibilityEvaluator: evaluator, profileStore: profileStore);

        // Pre-draw cancel -> full refund.
        WorkspaceRaffle preDrawRaffle = await service.CreateDraftAsync(new RaffleDraft(
            workspaceId,
            "Refundable Raffle",
            EntryCostPoints: 50,
            MaxEntriesPerViewer: 2,
            RefundOnCancelBeforeDraw: true), ct);
        _ = await service.OpenAsync(workspaceId, preDrawRaffle.Id, cancellationToken: ct);

        _ = await service.EnterAsync(new RaffleEnterRequest(workspaceId, preDrawRaffle.Id, "twitch", "u1", "Alice", RequestedEntries: 2), ct);
        _ = await service.EnterAsync(new RaffleEnterRequest(workspaceId, preDrawRaffle.Id, "twitch", "u2", "Bob", RequestedEntries: 1), ct);
        _ = (await profileStore.GetProfileAsync(workspaceId, "twitch", "u1", ct))!.Points.Should().Be(100);
        _ = (await profileStore.GetProfileAsync(workspaceId, "twitch", "u2", ct))!.Points.Should().Be(100);

        RaffleCancelResult cancelResult = await service.CancelAndClearAsync(workspaceId, preDrawRaffle.Id, ct);
        _ = cancelResult.ClearedEntryCount.Should().Be(2);
        _ = cancelResult.RefundedCount.Should().Be(2);
        _ = cancelResult.TotalPointsRefunded.Should().Be(150);
        _ = cancelResult.Raffle.Status.Should().Be(EngagementInstanceStatus.Closed);
        _ = cancelResult.Raffle.Entries.Should().OnlyContain(static e => e.PointsRefunded && e.IsRemovedFromPool);
        _ = (await profileStore.GetProfileAsync(workspaceId, "twitch", "u1", ct))!.Points.Should().Be(200);
        _ = (await profileStore.GetProfileAsync(workspaceId, "twitch", "u2", ct))!.Points.Should().Be(150);

        // Post-draw cancel -> no refund because winners.Count > 0.
        WorkspaceRaffle postDrawRaffle = await service.CreateDraftAsync(new RaffleDraft(
            workspaceId,
            "Post Draw Raffle",
            EntryCostPoints: 50,
            RefundOnCancelBeforeDraw: true), ct);
        _ = await service.OpenAsync(workspaceId, postDrawRaffle.Id, cancellationToken: ct);
        _ = await service.EnterAsync(new RaffleEnterRequest(workspaceId, postDrawRaffle.Id, "twitch", "u1", "Alice"), ct);
        _ = await service.EnterAsync(new RaffleEnterRequest(workspaceId, postDrawRaffle.Id, "twitch", "u2", "Bob"), ct);

        RaffleDrawResult draw = await service.DrawWinnerAsync(workspaceId, postDrawRaffle.Id, isReroll: false, ct);
        _ = draw.Succeeded.Should().BeTrue();

        RaffleCancelResult postDrawCancel = await service.CancelAndClearAsync(workspaceId, postDrawRaffle.Id, ct);
        _ = postDrawCancel.RefundedCount.Should().Be(0);
        _ = postDrawCancel.TotalPointsRefunded.Should().Be(0);
        _ = (await profileStore.GetProfileAsync(workspaceId, "twitch", "u1", ct))!.Points.Should().Be(150);
        _ = (await profileStore.GetProfileAsync(workspaceId, "twitch", "u2", ct))!.Points.Should().Be(100);
    }

    #endregion

    #region DrawWinnerAsync

    /// <summary>
    /// Verifies that <see cref="RaffleService.DrawWinnerAsync"/> supports <c>Open</c> and <c>Locked</c> raffles,
    /// removes ALL tickets of the winning canonical profile when <see cref="WorkspaceRaffle.RemoveWinnerOnRedraw"/> is true,
    /// and preserves them when false.
    /// </summary>
    [Fact]
    [Trait("Member", "DrawWinnerAsync")]
    public async Task DrawWinnerAsyncRemoveWinnerOnRedrawRemovesAllWinnerTicketsFromSubsequentDraws()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Guid workspaceId = Guid.CreateVersion7();

        InMemoryRaffleStore raffleStore = new();
        InMemoryViewerProfileStore profileStore = new();
        _ = profileStore.SeedViewer(workspaceId, "twitch", "u1", "Alice", points: 0);
        _ = profileStore.SeedViewer(workspaceId, "twitch", "u2", "Bob", points: 0);

        RaffleService service = new(raffleStore, profileStore: profileStore);

        // Single-winner removal leaves Bob as the only eligible entrant for reroll, then empties pool on third draw.
        WorkspaceRaffle raffle = await service.CreateDraftAsync(new RaffleDraft(
            workspaceId,
            "Redraw Removal Raffle",
            MaxEntriesPerViewer: 5,
            RemoveWinnerOnRedraw: true), ct);
        _ = await service.OpenAsync(workspaceId, raffle.Id, cancellationToken: ct);
        _ = await service.EnterAsync(new RaffleEnterRequest(workspaceId, raffle.Id, "twitch", "u1", "Alice", RequestedEntries: 5), ct);
        _ = await service.EnterAsync(new RaffleEnterRequest(workspaceId, raffle.Id, "twitch", "u2", "Bob", RequestedEntries: 5), ct);

        // Allowed in Locked state too.
        _ = await service.LockAsync(workspaceId, raffle.Id, ct);

        RaffleDrawResult firstDraw = await service.DrawWinnerAsync(workspaceId, raffle.Id, isReroll: false, ct);
        _ = firstDraw.Succeeded.Should().BeTrue();
        _ = firstDraw.Raffle!.Entries.Single(e => e.ViewerProfileId == firstDraw.Winner!.ViewerProfileId).IsRemovedFromPool.Should().BeTrue();

        RaffleDrawResult reroll = await service.DrawWinnerAsync(workspaceId, raffle.Id, isReroll: true, ct);
        _ = reroll.Succeeded.Should().BeTrue();
        _ = reroll.Winner!.IsReroll.Should().BeTrue();
        _ = reroll.Winner.DrawSequence.Should().Be(2);
        _ = reroll.Winner.ViewerProfileId.Should().NotBe(firstDraw.Winner!.ViewerProfileId);

        RaffleDrawResult thirdDraw = await service.DrawWinnerAsync(workspaceId, raffle.Id, isReroll: true, ct);
        _ = thirdDraw.Succeeded.Should().BeFalse();
        _ = thirdDraw.FailureReason.Should().Be("no_eligible_entries");

        // When RemoveWinnerOnRedraw == false, a single entrant can be redrawn repeatedly.
        WorkspaceRaffle keepWinnerRaffle = await service.CreateDraftAsync(new RaffleDraft(
            workspaceId,
            "Keep Winner Raffle",
            RemoveWinnerOnRedraw: false), ct);
        _ = await service.OpenAsync(workspaceId, keepWinnerRaffle.Id, cancellationToken: ct);
        _ = await service.EnterAsync(new RaffleEnterRequest(workspaceId, keepWinnerRaffle.Id, "twitch", "u1", "Alice"), ct);

        RaffleDrawResult k1 = await service.DrawWinnerAsync(workspaceId, keepWinnerRaffle.Id, isReroll: false, ct);
        RaffleDrawResult k2 = await service.DrawWinnerAsync(workspaceId, keepWinnerRaffle.Id, isReroll: true, ct);
        _ = k1.Succeeded.Should().BeTrue();
        _ = k2.Succeeded.Should().BeTrue();
        _ = k2.Winner!.ViewerProfileId.Should().Be(k1.Winner!.ViewerProfileId);
    }

    /// <summary>
    /// Verifies cross-raffle repeat-winner cooldowns for both <see cref="WorkspaceRaffle.RepeatWinnerCooldownHours"/>
    /// (via <see cref="FakeTimeProvider"/>) and <see cref="WorkspaceRaffle.RepeatWinnerCooldownRaffles"/>,
    /// plus bypass via <see cref="WorkspaceRaffle.AllowRepeatWinnersOverride"/>.
    /// </summary>
    [Fact]
    [Trait("Member", "DrawWinnerAsync")]
    public async Task DrawWinnerAsyncCrossRaffleCooldownHoursRafflesAndOverrideExcludesOrAllowsPriorWinners()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Guid workspaceId = Guid.CreateVersion7();
        FakeTimeProvider fakeTime = new(new DateTimeOffset(2026, 12, 6, 10, 0, 0, TimeSpan.Zero));

        InMemoryRaffleStore raffleStore = new();
        InMemoryViewerProfileStore profileStore = new();
        Guid aliceId = profileStore.SeedViewer(workspaceId, "twitch", "u1", "Alice", points: 0);
        Guid bobId = profileStore.SeedViewer(workspaceId, "twitch", "u2", "Bob", points: 0);

        RaffleService service = new(raffleStore, profileStore: profileStore, timeProvider: fakeTime);

        // Raffle 1: Alice wins at t0.
        WorkspaceRaffle r1 = await service.CreateDraftAsync(new RaffleDraft(workspaceId, "Raffle 1"), ct);
        _ = await service.OpenAsync(workspaceId, r1.Id, cancellationToken: ct);
        _ = await service.EnterAsync(new RaffleEnterRequest(workspaceId, r1.Id, "twitch", "u1", "Alice"), ct);
        RaffleDrawResult r1Win = await service.DrawWinnerAsync(workspaceId, r1.Id, cancellationToken: ct);
        _ = r1Win.Winner!.ViewerProfileId.Should().Be(aliceId);
        _ = await service.CloseAsync(workspaceId, r1.Id, ct);

        // Raffle 2 (1 hour later, 2-hour cooldown): Alice is excluded, so only Bob can win.
        fakeTime.Advance(TimeSpan.FromHours(1));
        WorkspaceRaffle r2 = await service.CreateDraftAsync(new RaffleDraft(
            workspaceId,
            "Raffle 2",
            RepeatWinnerCooldownHours: 2), ct);
        _ = await service.OpenAsync(workspaceId, r2.Id, cancellationToken: ct);
        _ = await service.EnterAsync(new RaffleEnterRequest(workspaceId, r2.Id, "twitch", "u1", "Alice"), ct);
        _ = await service.EnterAsync(new RaffleEnterRequest(workspaceId, r2.Id, "twitch", "u2", "Bob"), ct);

        RaffleDrawResult r2Win = await service.DrawWinnerAsync(workspaceId, r2.Id, cancellationToken: ct);
        _ = r2Win.Succeeded.Should().BeTrue();
        _ = r2Win.Winner!.ViewerProfileId.Should().Be(bobId);
        _ = await service.CloseAsync(workspaceId, r2.Id, ct);

        // Raffle 3 (2 hours after R1, 1 prior raffle cooldown): Bob won R2 (last 1 raffle), so Bob is excluded and Alice wins!
        fakeTime.Advance(TimeSpan.FromHours(1));
        WorkspaceRaffle r3 = await service.CreateDraftAsync(new RaffleDraft(
            workspaceId,
            "Raffle 3",
            RepeatWinnerCooldownRaffles: 1), ct);
        _ = await service.OpenAsync(workspaceId, r3.Id, cancellationToken: ct);
        _ = await service.EnterAsync(new RaffleEnterRequest(workspaceId, r3.Id, "twitch", "u1", "Alice"), ct);
        _ = await service.EnterAsync(new RaffleEnterRequest(workspaceId, r3.Id, "twitch", "u2", "Bob"), ct);

        RaffleDrawResult r3Win = await service.DrawWinnerAsync(workspaceId, r3.Id, cancellationToken: ct);
        _ = r3Win.Succeeded.Should().BeTrue();
        _ = r3Win.Winner!.ViewerProfileId.Should().Be(aliceId);
        _ = await service.CloseAsync(workspaceId, r3.Id, ct);

        // Raffle 4 with AllowRepeatWinnersOverride == true bypasses both hour and raffle cooldowns.
        WorkspaceRaffle r4 = await service.CreateDraftAsync(new RaffleDraft(
            workspaceId,
            "Raffle 4 Override",
            RepeatWinnerCooldownHours: 24,
            RepeatWinnerCooldownRaffles: 5,
            AllowRepeatWinnersOverride: true), ct);
        _ = await service.OpenAsync(workspaceId, r4.Id, cancellationToken: ct);
        _ = await service.EnterAsync(new RaffleEnterRequest(workspaceId, r4.Id, "twitch", "u1", "Alice"), ct);

        RaffleDrawResult r4Win = await service.DrawWinnerAsync(workspaceId, r4.Id, cancellationToken: ct);
        _ = r4Win.Succeeded.Should().BeTrue();
        _ = r4Win.Winner!.ViewerProfileId.Should().Be(aliceId);
    }

    #endregion

    #region RaffleWinnerChatCatchInterceptor

    /// <summary>
    /// Verifies cross-platform Live Winner Chat Catch via <see cref="RaffleWinnerChatCatchInterceptor"/>:
    /// resolves canonical <see cref="WorkspaceViewerProfile"/> across linked platforms, records claim metadata
    /// on the first post-draw message, streams <see cref="RaffleWinnerChatMessageEvent"/> for every message during
    /// the catch window, expires deterministically via <see cref="FakeTimeProvider"/>, and never consumes messages.
    /// </summary>
    [Fact]
    [Trait("Member", "TryInterceptAsync")]
    public async Task RaffleWinnerChatCatchInterceptorCrossPlatformClaimAndExpiryRecordsFirstClaimAndStreamsUntilDeadline()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Guid workspaceId = Guid.CreateVersion7();
        FakeTimeProvider fakeTime = new(new DateTimeOffset(2026, 12, 6, 12, 0, 0, TimeSpan.Zero));
        using InMemoryEventBus eventBus = new(NullLogger<InMemoryEventBus>.Instance);

        InMemoryRaffleStore raffleStore = new();
        InMemoryViewerProfileStore profileStore = new();
        InMemoryViewerIdentityService identityService = new(profileStore);

        Guid canonicalId = profileStore.SeedViewer(workspaceId, "twitch", "tw-winner", "TwitchWinner", points: 0);
        profileStore.LinkIdentity(workspaceId, canonicalId, "discord", "dc-winner", "DiscordWinner");

        RaffleService service = new(raffleStore, identityService: identityService, profileStore: profileStore, eventBus: eventBus, timeProvider: fakeTime);
        RaffleWinnerChatCatchInterceptor interceptor = new(raffleStore, identityService, profileStore, eventBus, fakeTime);

        _ = interceptor.Order.Should().Be(50);
        _ = interceptor.ReceiveCommandMessages.Should().BeTrue();

        List<RaffleWinnerChatMessageEvent> observedChatEvents = [];
        TaskCompletionSource<int> twoMessagesTcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
        using IDisposable sub = eventBus.Subscribe<RaffleWinnerChatMessageEvent>((evt, token) =>
        {
            observedChatEvents.Add(evt);
            if (observedChatEvents.Count >= 2)
            {
                _ = twoMessagesTcs.TrySetResult(observedChatEvents.Count);
            }

            return ValueTask.CompletedTask;
        });

        WorkspaceRaffle raffle = await service.CreateDraftAsync(new RaffleDraft(
            workspaceId,
            "Cross-Platform Catch Raffle",
            WinnerClaimTimeoutSeconds: 60), ct);
        _ = await service.OpenAsync(workspaceId, raffle.Id, cancellationToken: ct);
        _ = await service.EnterAsync(new RaffleEnterRequest(workspaceId, raffle.Id, "twitch", "tw-winner", "TwitchWinner"), ct);

        RaffleDrawResult draw = await service.DrawWinnerAsync(workspaceId, raffle.Id, cancellationToken: ct);
        _ = draw.Succeeded.Should().BeTrue();
        _ = draw.Winner!.ClaimDeadlineUtc.Should().Be(fakeTime.GetUtcNow().AddSeconds(60));

        // 1. First post-draw message arrives on linked Discord account at +15s (even as a !command).
        fakeTime.Advance(TimeSpan.FromSeconds(15));
        bool consumed1 = await interceptor.TryInterceptAsync(
            CreateChatMessage(workspaceId, "discord", "dc-winner", "DiscordWinner", "!hi I won!", PlatformUserDesignations.None),
            ct);
        _ = consumed1.Should().BeFalse();

        // 2. Second message arrives on Twitch at +30s.
        fakeTime.Advance(TimeSpan.FromSeconds(15));
        bool consumed2 = await interceptor.TryInterceptAsync(
            CreateChatMessage(workspaceId, "twitch", "tw-winner", "TwitchWinner", "Thank you!", PlatformUserDesignations.None),
            ct);
        _ = consumed2.Should().BeFalse();

        _ = await twoMessagesTcs.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);

        _ = observedChatEvents.Should().HaveCount(2);
        _ = observedChatEvents[0].IsFirstClaimMessage.Should().BeTrue();
        _ = observedChatEvents[0].PlatformId.Should().Be("discord");
        _ = observedChatEvents[0].Message.Should().Be("!hi I won!");
        _ = observedChatEvents[1].IsFirstClaimMessage.Should().BeFalse();
        _ = observedChatEvents[1].PlatformId.Should().Be("twitch");

        WorkspaceRaffle? reloaded = await service.GetByIdAsync(workspaceId, raffle.Id, cancellationToken: ct);
        WorkspaceRaffleWinner winnerRecord = reloaded!.Winners.Single();
        _ = winnerRecord.ClaimedPlatformId.Should().Be("discord");
        _ = winnerRecord.ClaimedMessage.Should().Be("!hi I won!");
        _ = winnerRecord.ClaimedAtUtc.Should().Be(new DateTimeOffset(2026, 12, 6, 12, 0, 15, TimeSpan.Zero));

        // 3. Advance past 60s ClaimDeadlineUtc -> subsequent messages are no longer caught.
        fakeTime.Advance(TimeSpan.FromSeconds(35)); // +65s total
        bool consumed3 = await interceptor.TryInterceptAsync(
            CreateChatMessage(workspaceId, "twitch", "tw-winner", "TwitchWinner", "Too late message", PlatformUserDesignations.None),
            ct);
        _ = consumed3.Should().BeFalse();
        await Task.Delay(50, ct);
        _ = observedChatEvents.Should().HaveCount(2);
    }

    #endregion

    #region LockUnlockAndAutoClose

    /// <summary>
    /// Verifies Lock/Unlock timer pause and resume via <see cref="EngagementLifecycleHelper"/> and
    /// <see cref="RaffleAutoCloseParticipant"/> sending one-time <see cref="WorkspaceRaffle.WarningBeforeCloseSeconds"/>
    /// warnings and closing expired raffles scoped to <see cref="EngagementEligibilityRules.AllowedPlatformIds"/>.
    /// </summary>
    [Fact]
    [Trait("Member", "LockAsync")]
    public async Task LockUnlockAndAutoCloseParticipantPausesResumesAndDispatchesScopedAnnouncements()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Guid workspaceId = Guid.CreateVersion7();
        FakeTimeProvider fakeTime = new(new DateTimeOffset(2026, 12, 6, 14, 0, 0, TimeSpan.Zero));

        InMemoryRaffleStore raffleStore = new();
        InMemoryWorkspaceStore workspaceStore = new();
        workspaceStore.Platforms[workspaceId] =
        [
            new WorkspacePlatform { Id = Guid.CreateVersion7(), WorkspaceId = workspaceId, PlatformId = "twitch", PlatformChannelId = "ch-tw", Role = PlatformRole.Primary },
            new WorkspacePlatform { Id = Guid.CreateVersion7(), WorkspaceId = workspaceId, PlatformId = "youtube", PlatformChannelId = "ch-yt", Role = PlatformRole.SimulcastPeer },
        ];

        RecordingOutboundDispatcher outbound = new();
        EngagementAnnouncementDispatcher announcementDispatcher = new(outbound, workspaceStore);
        RaffleService service = new(raffleStore, timeProvider: fakeTime);
        RaffleAutoCloseParticipant participant = new(raffleStore, service, announcementDispatcher);

        WorkspaceRaffle raffle = await service.CreateDraftAsync(new RaffleDraft(
            workspaceId,
            "Scoped Timer Raffle",
            EligibilityRules: new EngagementEligibilityRules(AllowedPlatformIds: ["twitch"]),
            AutoCloseDurationSeconds: 120,
            WarningBeforeCloseSeconds: 30,
            AnnounceOnAutoClose: true), ct);

        _ = await service.OpenAsync(workspaceId, raffle.Id, cancellationToken: ct);

        // Advance 50s (70s remaining) -> Lock pauses remaining 70s.
        fakeTime.Advance(TimeSpan.FromSeconds(50));
        WorkspaceRaffle locked = await service.LockAsync(workspaceId, raffle.Id, ct);
        _ = locked.ClosesAtUtc.Should().BeNull();
        _ = locked.PausedRemainingSeconds.Should().Be(70);

        // While locked, advancing 100s does not expire timer.
        fakeTime.Advance(TimeSpan.FromSeconds(100));
        _ = (await participant.ProcessTimersAsync(fakeTime.GetUtcNow(), ct)).Should().Be(0);

        // Unlock resumes 70s countdown.
        WorkspaceRaffle unlocked = await service.UnlockAsync(workspaceId, raffle.Id, ct);
        _ = unlocked.ClosesAtUtc.Should().Be(fakeTime.GetUtcNow().AddSeconds(70));
        _ = unlocked.PausedRemainingSeconds.Should().BeNull();

        // Advance 45s (25s remaining <= 30s warning) -> sends warning once to twitch only.
        fakeTime.Advance(TimeSpan.FromSeconds(45));
        _ = (await participant.ProcessTimersAsync(fakeTime.GetUtcNow(), ct)).Should().Be(1);
        _ = (await participant.ProcessTimersAsync(fakeTime.GetUtcNow().AddSeconds(5), ct)).Should().Be(0);

        _ = outbound.Messages.Should().ContainSingle(static m => m.PlatformId == "twitch" && m.Message.Contains("closing in", StringComparison.OrdinalIgnoreCase));

        // Advance past deadline -> closes raffle and announces summary to twitch only.
        fakeTime.Advance(TimeSpan.FromSeconds(30));
        _ = (await participant.ProcessTimersAsync(fakeTime.GetUtcNow(), ct)).Should().Be(1);

        WorkspaceRaffle? closed = await service.GetByIdAsync(workspaceId, raffle.Id, cancellationToken: ct);
        _ = closed!.Status.Should().Be(EngagementInstanceStatus.Closed);
        _ = outbound.Messages.Should().HaveCount(2);
        _ = outbound.Messages.Should().OnlyContain(static m => m.PlatformId == "twitch");
    }

    #endregion

    #region BuildCloneDraftAsync

    /// <summary>
    /// Verifies that <see cref="RaffleService.BuildCloneDraftAsync"/> returns an unsaved <see cref="RaffleDraft"/>
    /// copying all settings, weight rules, cooldowns, redraw, and timer config while clearing entries/winners/timers
    /// and performing ZERO database writes.
    /// </summary>
    [Fact]
    [Trait("Member", "BuildCloneDraftAsync")]
    public async Task BuildCloneDraftAsyncCopiesAllConfigurationAndPerformsZeroWrites()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Guid workspaceId = Guid.CreateVersion7();
        InMemoryRaffleStore raffleStore = new();
        RaffleService service = new(raffleStore);

        WorkspaceRaffle source = await service.CreateDraftAsync(new RaffleDraft(
            workspaceId,
            "VIP Giveaway",
            Slug: "vip-giveaway",
            Keyword: "vipwin",
            EligibilityRules: new EngagementEligibilityRules(AllowEveryone: false, RequireVip: true, AllowedPlatformIds: ["twitch"]),
            EntryCostPoints: 75,
            MaxEntriesPerViewer: 4,
            MaxTotalTicketsPerViewer: 12,
            RefundOnCancelBeforeDraw: false,
            WeightStackingMode: RaffleWeightStackingMode.Additive,
            WeightRules: [new RaffleWeightRule(RaffleWeightRuleKind.Vip, BonusEntries: 5)],
            RemoveWinnerOnRedraw: false,
            RepeatWinnerCooldownHours: 12,
            RepeatWinnerCooldownRaffles: 3,
            AllowRepeatWinnersOverride: true,
            WinnerClaimTimeoutSeconds: 90,
            AutoCloseDurationSeconds: 300,
            WarningBeforeCloseSeconds: 45,
            AnnounceOnAutoClose: false), ct);

        _ = await service.OpenAsync(workspaceId, source.Id, cancellationToken: ct);
        _ = await service.EnterAsync(new RaffleEnterRequest(workspaceId, source.Id, "twitch", "u1", "VipUser", Designations: PlatformUserDesignations.Vip), ct);
        _ = await service.DrawWinnerAsync(workspaceId, source.Id, cancellationToken: ct);

        int writesBeforeClone = raffleStore.WriteCount;
        RaffleDraft clone = await service.BuildCloneDraftAsync(workspaceId, source.Id, ct);

        _ = raffleStore.WriteCount.Should().Be(writesBeforeClone);
        _ = clone.Title.Should().Be("VIP Giveaway (Copy)");
        _ = clone.Slug.Should().Be("vip-giveaway-copy");
        _ = clone.Status.Should().Be(EngagementInstanceStatus.Draft);
        _ = clone.IsPrimary.Should().BeFalse();
        _ = clone.Keyword.Should().Be("vipwin");
        _ = clone.EntryCostPoints.Should().Be(75);
        _ = clone.MaxEntriesPerViewer.Should().Be(4);
        _ = clone.MaxTotalTicketsPerViewer.Should().Be(12);
        _ = clone.RefundOnCancelBeforeDraw.Should().BeFalse();
        _ = clone.WeightStackingMode.Should().Be(RaffleWeightStackingMode.Additive);
        _ = clone.WeightRules.Should().ContainSingle(static r => r.Kind == RaffleWeightRuleKind.Vip && r.BonusEntries == 5);
        _ = clone.RemoveWinnerOnRedraw.Should().BeFalse();
        _ = clone.RepeatWinnerCooldownHours.Should().Be(12);
        _ = clone.RepeatWinnerCooldownRaffles.Should().Be(3);
        _ = clone.AllowRepeatWinnersOverride.Should().BeTrue();
        _ = clone.WinnerClaimTimeoutSeconds.Should().Be(90);
        _ = clone.AutoCloseDurationSeconds.Should().Be(300);
        _ = clone.WarningBeforeCloseSeconds.Should().Be(45);
        _ = clone.AnnounceOnAutoClose.Should().BeFalse();
        _ = clone.ClosesAtUtc.Should().BeNull();
        _ = clone.PausedRemainingSeconds.Should().BeNull();
        _ = clone.CloseWarningSentAtUtc.Should().BeNull();
    }

    #endregion

    #region CheckActiveEngagementAsync

    /// <summary>
    /// Verifies that <see cref="RaffleActiveEngagementContributor"/> blocks identity unlink while a viewer holds
    /// an entry in an <c>Open</c> or <c>Locked</c> raffle and unblocks once closed.
    /// </summary>
    [Fact]
    [Trait("Member", "CheckActiveEngagementAsync")]
    public async Task RaffleActiveEngagementContributorWhenViewerEnteredInOpenOrLockedRaffleBlocksUnlinkUntilClosed()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Guid workspaceId = Guid.CreateVersion7();

        InMemoryRaffleStore raffleStore = new();
        InMemoryViewerProfileStore profileStore = new();
        Guid profileId = profileStore.SeedViewer(workspaceId, "twitch", "u1", "Entrant", points: 0);
        profileStore.LinkIdentity(workspaceId, profileId, "discord", "d1", "EntrantDiscord");

        RaffleService raffleService = new(raffleStore, profileStore: profileStore);
        ActiveEngagementGuard guard = new([new RaffleActiveEngagementContributor(raffleStore)]);

        WorkspaceRaffle raffle = await raffleService.CreateDraftAsync(new RaffleDraft(workspaceId, "Guard Raffle"), ct);
        _ = await raffleService.OpenAsync(workspaceId, raffle.Id, cancellationToken: ct);
        _ = await raffleService.EnterAsync(new RaffleEnterRequest(workspaceId, raffle.Id, "twitch", "u1", "Entrant"), ct);

        ActiveEngagementCheckResult whileOpen = await guard.EvaluateAsync(workspaceId, profileId, "discord", "d1", ct);
        _ = whileOpen.IsBlocked.Should().BeTrue();
        _ = whileOpen.BlockingFeature.Should().Be("raffle");

        _ = await raffleService.LockAsync(workspaceId, raffle.Id, ct);
        ActiveEngagementCheckResult whileLocked = await guard.EvaluateAsync(workspaceId, profileId, "discord", "d1", ct);
        _ = whileLocked.IsBlocked.Should().BeTrue();

        _ = await raffleService.CloseAsync(workspaceId, raffle.Id, ct);
        ActiveEngagementCheckResult afterClosed = await guard.EvaluateAsync(workspaceId, profileId, "discord", "d1", ct);
        _ = afterClosed.IsBlocked.Should().BeFalse();
    }

    #endregion

    #region CommandsAndPlugin

    /// <summary>
    /// Verifies <see cref="RafflesPlugin"/> permission/command registration and end-to-end execution of
    /// <c>!raffle</c> (<c>open|lock|unlock|close|draw|reroll|cancel|enter|status</c>) and <c>!ticket &lt;count&gt;</c>.
    /// </summary>
    [Fact]
    [Trait("Member", "ExecuteAsync")]
    public async Task RaffleAndTicketCommandsLifecycleEntryDrawRerollAndCancelWorkEndToEnd()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Guid workspaceId = Guid.CreateVersion7();

        InMemoryRaffleStore raffleStore = new();
        InMemoryViewerProfileStore profileStore = new();
        _ = profileStore.SeedViewer(workspaceId, "twitch", "viewer1", "ViewerOne", points: 500);
        _ = profileStore.SeedViewer(workspaceId, "twitch", "viewer2", "ViewerTwo", points: 500);

        RaffleService service = new(raffleStore, profileStore: profileStore);
        RaffleCommandHandler raffleHandler = new(service, scopeFactory: null, permissionService: null);
        TicketCommandHandler ticketHandler = new(service);
        RafflesPlugin plugin = new(raffleHandler, ticketHandler);

        BuiltInCommandRegistry registry = new([]);
        PermissionRegistry permissionRegistry = new();
        ServiceCollection spServices = new();
        _ = spServices.AddSingleton<IBuiltInCommandRegistry>(registry);
        _ = spServices.AddSingleton<IPermissionRegistry>(permissionRegistry);
        using ServiceProvider sp = spServices.BuildServiceProvider();

        await plugin.InitializeAsync(new StubPluginContext(sp), ct);
        _ = plugin.Id.Should().Be("core.raffles");
        _ = permissionRegistry.GetByKey(RafflesPlugin.UiRafflesViewPermissionKey).Should().NotBeNull();
        _ = permissionRegistry.GetByKey(RafflesPlugin.UiRafflesManagePermissionKey).Should().NotBeNull();
        _ = registry.ResolveByCommandId("bot.raffle").Should().NotBeNull();
        _ = registry.ResolveByCommandId("bot.ticket").Should().NotBeNull();

        WorkspaceRaffle draft = await service.CreateDraftAsync(new RaffleDraft(
            workspaceId,
            "Chat Prize",
            Slug: "prize",
            EntryCostPoints: 20,
            MaxEntriesPerViewer: 3), ct);

        RecordingOutboundDispatcher outbound = new();
        PlatformUserIdentity broadcaster = new("twitch", "broadcaster", "Broadcaster", PlatformUserDesignations.Broadcaster);
        PlatformUserIdentity viewer1 = new("twitch", "viewer1", "ViewerOne", PlatformUserDesignations.Follower);
        PlatformUserIdentity viewer2 = new("twitch", "viewer2", "ViewerTwo", PlatformUserDesignations.Follower);

        // Viewer cannot open a raffle.
        BuiltInCommandContext deniedOpen = CreateCommandContext(workspaceId, viewer1, "raffle", "bot.raffle", ["open", "prize"], outbound);
        await raffleHandler.ExecuteAsync(deniedOpen, ct);
        _ = deniedOpen.Result!.Status.Should().Be(CommandDispatchStatus.PermissionDenied);

        // Broadcaster opens via !raffle open prize.
        await raffleHandler.ExecuteAsync(CreateCommandContext(workspaceId, broadcaster, "raffle", "bot.raffle", ["open", "prize"], outbound), ct);
        _ = outbound.Messages[^1].Message.Should().Contain("now open");

        // Viewer1 enters 2 tickets via !ticket 2.
        await ticketHandler.ExecuteAsync(CreateCommandContext(workspaceId, viewer1, "ticket", "bot.ticket", ["2"], outbound), ct);
        _ = outbound.Messages[^1].Message.Should().Contain("2 ticket(s)");

        // Viewer2 enters via !raffle enter.
        await raffleHandler.ExecuteAsync(CreateCommandContext(workspaceId, viewer2, "raffle", "bot.raffle", ["enter"], outbound), ct);
        _ = outbound.Messages[^1].Message.Should().Contain("1 ticket(s)");

        // Status check via !raffle status.
        await raffleHandler.ExecuteAsync(CreateCommandContext(workspaceId, viewer1, "raffle", "bot.raffle", ["status"], outbound), ct);
        _ = outbound.Messages[^1].Message.Should().Contain("2 entrant(s), 3 ticket(s)");

        // Lock -> Draw -> Reroll -> Unlock -> Close.
        await raffleHandler.ExecuteAsync(CreateCommandContext(workspaceId, broadcaster, "raffle", "bot.raffle", ["lock"], outbound), ct);
        _ = outbound.Messages[^1].Message.Should().Contain("now locked");

        await raffleHandler.ExecuteAsync(CreateCommandContext(workspaceId, broadcaster, "raffle", "bot.raffle", ["draw"], outbound), ct);
        _ = outbound.Messages[^1].Message.Should().Contain("winner #1");

        await raffleHandler.ExecuteAsync(CreateCommandContext(workspaceId, broadcaster, "raffle", "bot.raffle", ["reroll"], outbound), ct);
        _ = outbound.Messages[^1].Message.Should().Contain("rerolled winner #2");

        await raffleHandler.ExecuteAsync(CreateCommandContext(workspaceId, broadcaster, "raffle", "bot.raffle", ["unlock"], outbound), ct);
        _ = outbound.Messages[^1].Message.Should().Contain("now unlocked");

        await raffleHandler.ExecuteAsync(CreateCommandContext(workspaceId, broadcaster, "raffle", "bot.raffle", ["close"], outbound), ct);
        _ = outbound.Messages[^1].Message.Should().Contain("now closed");

        // Second raffle: !raffle cancel refunds points.
        WorkspaceRaffle r2 = await service.CreateDraftAsync(new RaffleDraft(workspaceId, "Cancelable", Slug: "cancelable", EntryCostPoints: 30), ct);
        _ = await service.OpenAsync(workspaceId, r2.Id, setAsPrimary: true, cancellationToken: ct);
        await ticketHandler.ExecuteAsync(CreateCommandContext(workspaceId, viewer1, "ticket", "bot.ticket", ["1"], outbound), ct);
        await raffleHandler.ExecuteAsync(CreateCommandContext(workspaceId, broadcaster, "raffle", "bot.raffle", ["cancel"], outbound), ct);
        _ = outbound.Messages[^1].Message.Should().Contain("30 points refunded");
        _ = (await profileStore.GetProfileAsync(workspaceId, "twitch", "viewer1", ct))!.Points.Should().Be(460);
    }

    /// <summary>
    /// Verifies that <see cref="ServiceCollectionExtensions.AddStreamActionsCore"/> resolves all raffle services,
    /// <see cref="IBuiltInCommandRegistry"/>, <see cref="IChatMessagePipeline"/>, <see cref="IBareChatMessageInterceptor"/>,
    /// <see cref="IActiveEngagementContributor"/>, <see cref="IEngagementAutoCloseParticipant"/>, and <see cref="RafflesPlugin"/>
    /// with zero DI constructor cycles.
    /// </summary>
    [Fact]
    [Trait("Member", "AddStreamActionsCore")]
    public void AddStreamActionsCoreResolvesRaffleServicesAndRegistriesWithoutCycle()
    {
        IConfiguration configuration = new ConfigurationBuilder()
            .AddInMemoryCollection([])
            .Build();

        ServiceCollection services = new();
        _ = services.AddLogging();
        _ = services.AddStreamActionsCore(configuration);

        using ServiceProvider provider = services.BuildServiceProvider(new ServiceProviderOptions
        {
            ValidateOnBuild = false,
            ValidateScopes = true,
        });

        _ = provider.GetRequiredService<IRaffleService>().Should().BeOfType<RaffleService>();
        _ = provider.GetRequiredService<IBuiltInCommandRegistry>().Should().NotBeNull();
        _ = provider.GetRequiredService<IChatMessagePipeline>().Should().NotBeNull();
        _ = provider.GetServices<IBareChatMessageInterceptor>().Should().Contain(static i => i is RaffleWinnerChatCatchInterceptor);
        _ = provider.GetServices<IBareChatMessageInterceptor>().Should().Contain(static i => i is RaffleKeywordEntryInterceptor);
        _ = provider.GetServices<IActiveEngagementContributor>().Should().Contain(static c => c is RaffleActiveEngagementContributor);
        _ = provider.GetServices<IEngagementAutoCloseParticipant>().Should().Contain(static p => p is RaffleAutoCloseParticipant);
        _ = provider.GetServices<IPlugin>().Should().Contain(static p => p is RafflesPlugin);
    }

    #endregion

    /// <summary>
    /// Creates an inbound test <see cref="IChatMessage"/>.
    /// </summary>
    private static StubChatMessage CreateChatMessage(
        Guid workspaceId,
        string platformId,
        string userId,
        string displayName,
        string rawText,
        PlatformUserDesignations designations) =>
        new(workspaceId, platformId, userId, displayName, rawText, designations);

    /// <summary>
    /// Creates a <see cref="BuiltInCommandContext"/> capturing replies into <paramref name="outbound"/>.
    /// </summary>
    private static BuiltInCommandContext CreateCommandContext(
        Guid workspaceId,
        PlatformUserIdentity actor,
        string trigger,
        string commandId,
        IReadOnlyList<string> args,
        RecordingOutboundDispatcher outbound)
    {
        StubChatInvocation invocation = new(workspaceId, actor, trigger, args);
        return new BuiltInCommandContext(
            invocation,
            commandId,
            trigger,
            isSubCommandInvocation: false,
            args,
            string.Join(' ', args),
            actorIdentity: actor,
            outboundDispatcher: outbound,
            channelIdResolver: static (_, _, _) => ValueTask.FromResult<string?>("chan-1"));
    }

    /// <summary>
    /// In-memory <see cref="IRaffleStore"/> test double with write counter.
    /// </summary>
    private sealed class InMemoryRaffleStore : IRaffleStore
    {
        /// <summary>
        /// Stored raffles keyed by identifier.
        /// </summary>
        private readonly Dictionary<Guid, WorkspaceRaffle> _raffles = [];

        /// <summary>
        /// Gets the count of mutating persistence calls.
        /// </summary>
        public int WriteCount { get; private set; }

        /// <inheritdoc/>
        public ValueTask<WorkspaceRaffle?> GetByIdAsync(Guid workspaceId, Guid raffleId, bool includeDetails = true, CancellationToken cancellationToken = default)
        {
            WorkspaceRaffle? r = this._raffles.Values.FirstOrDefault(x => x.WorkspaceId == workspaceId && x.Id == raffleId);
            return ValueTask.FromResult(r is null ? null : CloneRaffle(r, includeDetails));
        }

        /// <inheritdoc/>
        public ValueTask<WorkspaceRaffle?> GetBySlugAsync(Guid workspaceId, string slug, bool includeDetails = true, CancellationToken cancellationToken = default)
        {
            string normalized = EngagementSlugHelper.NormalizeSlug(slug, "raffle");
            WorkspaceRaffle? r = this._raffles.Values.FirstOrDefault(x => x.WorkspaceId == workspaceId && string.Equals(x.Slug, normalized, StringComparison.OrdinalIgnoreCase));
            return ValueTask.FromResult(r is null ? null : CloneRaffle(r, includeDetails));
        }

        /// <inheritdoc/>
        public ValueTask<WorkspaceRaffle?> GetPrimaryActiveAsync(Guid workspaceId, bool includeDetails = true, CancellationToken cancellationToken = default)
        {
            WorkspaceRaffle? r = this._raffles.Values.FirstOrDefault(x =>
                x.WorkspaceId == workspaceId
                && x.IsPrimary
                && (x.Status is EngagementInstanceStatus.Open or EngagementInstanceStatus.Locked));
            return ValueTask.FromResult(r is null ? null : CloneRaffle(r, includeDetails));
        }

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<WorkspaceRaffle>> ListByWorkspaceAsync(Guid workspaceId, bool includeClosed = true, bool includeDetails = true, CancellationToken cancellationToken = default)
        {
            IReadOnlyList<WorkspaceRaffle> result = [.. this._raffles.Values
                .Where(x => x.WorkspaceId == workspaceId && (includeClosed || x.Status != EngagementInstanceStatus.Closed))
                .OrderByDescending(static x => x.IsPrimary)
                .ThenBy(static x => x.Status)
                .ThenByDescending(static x => x.CreatedAtUtc)
                .Select(x => CloneRaffle(x, includeDetails))];
            return ValueTask.FromResult(result);
        }

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<string>> GetExistingSlugsAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<string>>([.. this._raffles.Values.Where(x => x.WorkspaceId == workspaceId).Select(static x => x.Slug)]);

        /// <inheritdoc/>
        public ValueTask<int> CountActiveAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._raffles.Values.Count(x => x.WorkspaceId == workspaceId && (x.Status is EngagementInstanceStatus.Open or EngagementInstanceStatus.Locked)));

        /// <inheritdoc/>
        public ValueTask<WorkspaceRaffle> UpsertRaffleAsync(WorkspaceRaffle raffle, CancellationToken cancellationToken = default)
        {
            this.WriteCount++;
            if (raffle.IsPrimary && (raffle.Status is EngagementInstanceStatus.Open or EngagementInstanceStatus.Locked))
            {
                foreach (WorkspaceRaffle other in this._raffles.Values.Where(x => x.WorkspaceId == raffle.WorkspaceId && x.Id != raffle.Id && x.IsPrimary && (x.Status is EngagementInstanceStatus.Open or EngagementInstanceStatus.Locked)))
                {
                    other.IsPrimary = false;
                }
            }

            WorkspaceRaffle stored = CloneRaffle(raffle, includeDetails: false);
            if (this._raffles.TryGetValue(raffle.Id, out WorkspaceRaffle? existing))
            {
                foreach (WorkspaceRaffleEntry e in existing.Entries)
                {
                    stored.Entries.Add(CloneEntry(e));
                }

                foreach (WorkspaceRaffleWinner w in existing.Winners)
                {
                    stored.Winners.Add(CloneWinner(w));
                }
            }

            this._raffles[raffle.Id] = stored;
            return ValueTask.FromResult(CloneRaffle(stored, includeDetails: true));
        }

        /// <inheritdoc/>
        public ValueTask<WorkspaceRaffle?> SetPrimaryAsync(Guid workspaceId, Guid raffleId, DateTimeOffset updatedAtUtc, CancellationToken cancellationToken = default)
        {
            this.WriteCount++;
            if (!this._raffles.TryGetValue(raffleId, out WorkspaceRaffle? target) || target.WorkspaceId != workspaceId)
            {
                return ValueTask.FromResult<WorkspaceRaffle?>(null);
            }

            foreach (WorkspaceRaffle other in this._raffles.Values.Where(x => x.WorkspaceId == workspaceId && x.Id != raffleId))
            {
                other.IsPrimary = false;
            }

            target.IsPrimary = true;
            target.UpdatedAtUtc = updatedAtUtc;
            return ValueTask.FromResult<WorkspaceRaffle?>(CloneRaffle(target, includeDetails: true));
        }

        /// <inheritdoc/>
        public ValueTask<WorkspaceRaffleEntry> UpsertEntryAsync(WorkspaceRaffleEntry entry, CancellationToken cancellationToken = default)
        {
            this.WriteCount++;
            WorkspaceRaffle raffle = this._raffles[entry.RaffleId];
            WorkspaceRaffleEntry? existing = raffle.Entries.FirstOrDefault(e => e.ViewerProfileId == entry.ViewerProfileId);
            if (existing is not null)
            {
                _ = raffle.Entries.Remove(existing);
            }

            WorkspaceRaffleEntry stored = CloneEntry(entry);
            raffle.Entries.Add(stored);
            return ValueTask.FromResult(CloneEntry(stored));
        }

        /// <inheritdoc/>
        public ValueTask UpdateEntriesAsync(IReadOnlyList<WorkspaceRaffleEntry> entries, CancellationToken cancellationToken = default)
        {
            this.WriteCount++;
            foreach (WorkspaceRaffleEntry updated in entries)
            {
                if (this._raffles.TryGetValue(updated.RaffleId, out WorkspaceRaffle? raffle))
                {
                    WorkspaceRaffleEntry? existing = raffle.Entries.FirstOrDefault(e => e.Id == updated.Id);
                    if (existing is not null)
                    {
                        existing.PointsRefunded = updated.PointsRefunded;
                        existing.IsRemovedFromPool = updated.IsRemovedFromPool;
                        existing.UpdatedAtUtc = updated.UpdatedAtUtc;
                    }
                }
            }

            return ValueTask.CompletedTask;
        }

        /// <inheritdoc/>
        public ValueTask<WorkspaceRaffleWinner> AddWinnerAsync(WorkspaceRaffleWinner winner, Guid? removeEntryIdFromPool = null, DateTimeOffset? updatedAtUtc = null, CancellationToken cancellationToken = default)
        {
            this.WriteCount++;
            WorkspaceRaffle raffle = this._raffles[winner.RaffleId];
            WorkspaceRaffleWinner stored = CloneWinner(winner);
            raffle.Winners.Add(stored);

            if (removeEntryIdFromPool.HasValue)
            {
                WorkspaceRaffleEntry? entry = raffle.Entries.FirstOrDefault(e => e.Id == removeEntryIdFromPool.Value);
                if (entry is not null)
                {
                    entry.IsRemovedFromPool = true;
                    entry.UpdatedAtUtc = updatedAtUtc ?? winner.DrawnAtUtc;
                }
            }

            return ValueTask.FromResult(CloneWinner(stored));
        }

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<WorkspaceRaffleWinner>> ListWinnersByWorkspaceAsync(Guid workspaceId, CancellationToken cancellationToken = default)
        {
            IReadOnlyList<WorkspaceRaffleWinner> result = [.. this._raffles.Values
                .Where(r => r.WorkspaceId == workspaceId)
                .SelectMany(static r => r.Winners)
                .OrderByDescending(static w => w.DrawnAtUtc)
                .ThenByDescending(static w => w.DrawSequence)
                .Select(CloneWinner)];
            return ValueTask.FromResult(result);
        }

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<WorkspaceRaffleWinner>> GetActiveWinnerWatchesAsync(Guid workspaceId, Guid viewerProfileId, DateTimeOffset utcNow, CancellationToken cancellationToken = default)
        {
            IReadOnlyList<WorkspaceRaffleWinner> result = [.. this._raffles.Values
                .Where(r => r.WorkspaceId == workspaceId)
                .SelectMany(static r => r.Winners)
                .Where(w => w.ViewerProfileId == viewerProfileId && w.ClaimDeadlineUtc.HasValue && w.ClaimDeadlineUtc.Value > utcNow)
                .OrderByDescending(static w => w.DrawnAtUtc)
                .Select(CloneWinner)];
            return ValueTask.FromResult(result);
        }

        /// <inheritdoc/>
        public ValueTask<(bool Updated, WorkspaceRaffleWinner? Winner)> RecordWinnerClaimAsync(Guid workspaceId, Guid winnerId, DateTimeOffset claimedAtUtc, string claimedPlatformId, string claimedMessage, CancellationToken cancellationToken = default)
        {
            this.WriteCount++;
            WorkspaceRaffleWinner? winner = this._raffles.Values
                .Where(r => r.WorkspaceId == workspaceId)
                .SelectMany(static r => r.Winners)
                .FirstOrDefault(w => w.Id == winnerId);

            if (winner is null)
            {
                return ValueTask.FromResult<(bool, WorkspaceRaffleWinner?)>((false, null));
            }

            if (winner.ClaimedAtUtc.HasValue)
            {
                return ValueTask.FromResult<(bool, WorkspaceRaffleWinner?)>((false, CloneWinner(winner)));
            }

            winner.ClaimedAtUtc = claimedAtUtc;
            winner.ClaimedPlatformId = claimedPlatformId;
            winner.ClaimedMessage = claimedMessage;
            return ValueTask.FromResult<(bool, WorkspaceRaffleWinner?)>((true, CloneWinner(winner)));
        }

        /// <inheritdoc/>
        public ValueTask<bool> DeleteRaffleAsync(Guid workspaceId, Guid raffleId, CancellationToken cancellationToken = default)
        {
            this.WriteCount++;
            return ValueTask.FromResult(this._raffles.TryGetValue(raffleId, out WorkspaceRaffle? r) && r.WorkspaceId == workspaceId && this._raffles.Remove(raffleId));
        }

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<WorkspaceRaffle>> GetOpenRafflesWithDueTimersAsync(DateTimeOffset utcNow, CancellationToken cancellationToken = default)
        {
            IReadOnlyList<WorkspaceRaffle> result = [.. this._raffles.Values
                .Where(r => r.Status == EngagementInstanceStatus.Open
                    && r.ClosesAtUtc.HasValue
                    && (r.ClosesAtUtc.Value <= utcNow
                        || (r.WarningBeforeCloseSeconds is > 0
                            && !r.CloseWarningSentAtUtc.HasValue
                            && (r.ClosesAtUtc.Value - utcNow) <= TimeSpan.FromSeconds(r.WarningBeforeCloseSeconds.Value))))
                .Select(r => CloneRaffle(r, includeDetails: true))];
            return ValueTask.FromResult(result);
        }

        /// <inheritdoc/>
        public ValueTask<bool> HasActiveEntryAsync(Guid workspaceId, Guid viewerProfileId, string? platformId = null, string? platformUserId = null, CancellationToken cancellationToken = default)
        {
            bool found = this._raffles.Values
                .Where(r => r.WorkspaceId == workspaceId && (r.Status is EngagementInstanceStatus.Open or EngagementInstanceStatus.Locked))
                .SelectMany(static r => r.Entries)
                .Any(e =>
                    (viewerProfileId != Guid.Empty && e.ViewerProfileId == viewerProfileId)
                    || (!string.IsNullOrWhiteSpace(platformId)
                        && !string.IsNullOrWhiteSpace(platformUserId)
                        && string.Equals(e.PlatformId, platformId, StringComparison.OrdinalIgnoreCase)
                        && string.Equals(e.PlatformUserId, platformUserId, StringComparison.OrdinalIgnoreCase)));
            return ValueTask.FromResult(found);
        }

        /// <summary>
        /// Clones a raffle entity.
        /// </summary>
        private static WorkspaceRaffle CloneRaffle(WorkspaceRaffle source, bool includeDetails)
        {
            WorkspaceRaffle clone = new()
            {
                Id = source.Id,
                WorkspaceId = source.WorkspaceId,
                Title = source.Title,
                Slug = source.Slug,
                IsPrimary = source.IsPrimary,
                Status = source.Status,
                Keyword = source.Keyword,
                EligibilityRulesJson = source.EligibilityRulesJson,
                EntryCostPoints = source.EntryCostPoints,
                MaxEntriesPerViewer = source.MaxEntriesPerViewer,
                MaxTotalTicketsPerViewer = source.MaxTotalTicketsPerViewer,
                RefundOnCancelBeforeDraw = source.RefundOnCancelBeforeDraw,
                WeightStackingMode = source.WeightStackingMode,
                WeightRulesJson = source.WeightRulesJson,
                RemoveWinnerOnRedraw = source.RemoveWinnerOnRedraw,
                RepeatWinnerCooldownHours = source.RepeatWinnerCooldownHours,
                RepeatWinnerCooldownRaffles = source.RepeatWinnerCooldownRaffles,
                AllowRepeatWinnersOverride = source.AllowRepeatWinnersOverride,
                WinnerClaimTimeoutSeconds = source.WinnerClaimTimeoutSeconds,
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

            if (includeDetails)
            {
                foreach (WorkspaceRaffleEntry e in source.Entries)
                {
                    clone.Entries.Add(CloneEntry(e));
                }

                foreach (WorkspaceRaffleWinner w in source.Winners.OrderBy(static w => w.DrawSequence))
                {
                    clone.Winners.Add(CloneWinner(w));
                }
            }

            return clone;
        }

        /// <summary>
        /// Clones a raffle entry.
        /// </summary>
        private static WorkspaceRaffleEntry CloneEntry(WorkspaceRaffleEntry source) => new()
        {
            Id = source.Id,
            WorkspaceId = source.WorkspaceId,
            RaffleId = source.RaffleId,
            ViewerProfileId = source.ViewerProfileId,
            PlatformId = source.PlatformId,
            PlatformUserId = source.PlatformUserId,
            DisplayName = source.DisplayName,
            PurchasedEntries = source.PurchasedEntries,
            BonusEntries = source.BonusEntries,
            EffectiveTickets = source.EffectiveTickets,
            PointsPaid = source.PointsPaid,
            PointsRefunded = source.PointsRefunded,
            IsRemovedFromPool = source.IsRemovedFromPool,
            EnteredAtUtc = source.EnteredAtUtc,
            UpdatedAtUtc = source.UpdatedAtUtc,
        };

        /// <summary>
        /// Clones a raffle winner.
        /// </summary>
        private static WorkspaceRaffleWinner CloneWinner(WorkspaceRaffleWinner source) => new()
        {
            Id = source.Id,
            WorkspaceId = source.WorkspaceId,
            RaffleId = source.RaffleId,
            ViewerProfileId = source.ViewerProfileId,
            PlatformId = source.PlatformId,
            PlatformUserId = source.PlatformUserId,
            DisplayName = source.DisplayName,
            DrawSequence = source.DrawSequence,
            IsReroll = source.IsReroll,
            ClaimDeadlineUtc = source.ClaimDeadlineUtc,
            ClaimedAtUtc = source.ClaimedAtUtc,
            ClaimedPlatformId = source.ClaimedPlatformId,
            ClaimedMessage = source.ClaimedMessage,
            DrawnAtUtc = source.DrawnAtUtc,
        };
    }

    /// <summary>
    /// In-memory <see cref="IEngagementSettingsStore"/> test double.
    /// </summary>
    private sealed class InMemoryEngagementSettingsStore(WorkspaceEngagementSettings settings) : IEngagementSettingsStore
    {
        /// <inheritdoc/>
        public ValueTask<WorkspaceEngagementSettings?> GetAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<WorkspaceEngagementSettings?>(settings);

        /// <inheritdoc/>
        public ValueTask<WorkspaceEngagementSettings> GetOrDefaultAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(settings);

        /// <inheritdoc/>
        public ValueTask<WorkspaceEngagementSettings> UpsertAsync(WorkspaceEngagementSettings updated, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(updated);
    }

    /// <summary>
    /// In-memory <see cref="IViewerProfileStore"/> test double supporting canonical profiles, linked identities, points spending, and refunds.
    /// </summary>
    [SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase", Justification = "Tests normalize keys in lowercase invariant.")]
    private sealed class InMemoryViewerProfileStore : IViewerProfileStore
    {
        /// <summary>
        /// Canonical profiles keyed by profile ID.
        /// </summary>
        private readonly Dictionary<Guid, WorkspaceViewerProfile> _profiles = [];

        /// <summary>
        /// Identity lookup keyed by <c>(WorkspaceId, PlatformId, PlatformUserId)</c>.
        /// </summary>
        private readonly Dictionary<(Guid WorkspaceId, string PlatformId, string PlatformUserId), Guid> _identityMap = [];

        /// <summary>
        /// Seeds a canonical viewer profile with a primary platform identity and starting points balance.
        /// </summary>
        public Guid SeedViewer(Guid workspaceId, string platformId, string userId, string displayName, long points)
        {
            string normP = platformId.Trim().ToLowerInvariant();
            string normU = userId.Trim().ToLowerInvariant();
            Guid profileId = Guid.CreateVersion7();

            WorkspaceViewerProfile profile = new()
            {
                Id = profileId,
                WorkspaceId = workspaceId,
                LastKnownLogin = normU,
                LastKnownDisplayName = displayName,
                Points = points,
                UpdatedAtUtc = DateTimeOffset.UtcNow,
            };
            profile.Identities.Add(new WorkspaceViewerIdentity
            {
                Id = Guid.CreateVersion7(),
                WorkspaceId = workspaceId,
                ViewerProfileId = profileId,
                PlatformId = normP,
                PlatformUserId = normU,
                NormalizedLogin = normU,
                DisplayName = displayName,
                IsPrimary = true,
                LinkedAtUtc = DateTimeOffset.UtcNow,
            });

            this._profiles[profileId] = profile;
            this._identityMap[(workspaceId, normP, normU)] = profileId;
            return profileId;
        }

        /// <summary>
        /// Links an additional platform identity onto <paramref name="profileId"/>.
        /// </summary>
        public void LinkIdentity(Guid workspaceId, Guid profileId, string platformId, string userId, string displayName)
        {
            string normP = platformId.Trim().ToLowerInvariant();
            string normU = userId.Trim().ToLowerInvariant();
            WorkspaceViewerProfile profile = this._profiles[profileId];
            profile.Identities.Add(new WorkspaceViewerIdentity
            {
                Id = Guid.CreateVersion7(),
                WorkspaceId = workspaceId,
                ViewerProfileId = profileId,
                PlatformId = normP,
                PlatformUserId = normU,
                NormalizedLogin = normU,
                DisplayName = displayName,
                IsPrimary = false,
                LinkedAtUtc = DateTimeOffset.UtcNow,
            });
            this._identityMap[(workspaceId, normP, normU)] = profileId;
        }

        /// <inheritdoc/>
        public ValueTask<Guid?> ResolveProfileIdAsync(Guid workspaceId, string platformId, string platformUserId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._identityMap.TryGetValue((workspaceId, platformId.Trim().ToLowerInvariant(), platformUserId.Trim().ToLowerInvariant()), out Guid id) ? (Guid?)id : null);

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<WorkspaceViewerIdentity>> GetIdentitiesAsync(Guid workspaceId, Guid viewerProfileId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<WorkspaceViewerIdentity>>(this._profiles.TryGetValue(viewerProfileId, out WorkspaceViewerProfile? p) ? [.. p.Identities] : []);

        /// <inheritdoc/>
        public ValueTask<WorkspaceViewerProfile?> GetCanonicalProfileAsync(Guid workspaceId, Guid viewerProfileId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._profiles.GetValueOrDefault(viewerProfileId));

        /// <inheritdoc/>
        public ValueTask<ViewerLoyaltyProfile?> GetProfileAsync(Guid workspaceId, string platformId, string platformUserId, CancellationToken cancellationToken = default) => !this._identityMap.TryGetValue((workspaceId, platformId.Trim().ToLowerInvariant(), platformUserId.Trim().ToLowerInvariant()), out Guid profileId)
                || !this._profiles.TryGetValue(profileId, out WorkspaceViewerProfile? profile)
                ? ValueTask.FromResult<ViewerLoyaltyProfile?>(null)
                : ValueTask.FromResult<ViewerLoyaltyProfile?>(new ViewerLoyaltyProfile(
                    profile.Id,
                    workspaceId,
                    platformId,
                    platformUserId,
                    profile.LastKnownLogin,
                    profile.LastKnownDisplayName,
                    profile.Points,
                    0L,
                    0L,
                    profile.UpdatedAtUtc));

        /// <inheritdoc/>
        public ValueTask<bool> TrySpendPointsAsync(Guid workspaceId, string platformId, string platformUserId, long cost, CancellationToken cancellationToken = default)
        {
            if (cost == 0L)
            {
                return ValueTask.FromResult(true);
            }

            if (!this._identityMap.TryGetValue((workspaceId, platformId.Trim().ToLowerInvariant(), platformUserId.Trim().ToLowerInvariant()), out Guid profileId)
                || !this._profiles.TryGetValue(profileId, out WorkspaceViewerProfile? profile)
                || profile.Points < cost)
            {
                return ValueTask.FromResult(false);
            }

            profile.Points -= cost;
            return ValueTask.FromResult(true);
        }

        /// <inheritdoc/>
        public ValueTask<ViewerLoyaltyProfile> AdjustPointsAsync(Guid workspaceId, string platformId, string platformUserId, long delta, CancellationToken cancellationToken = default)
        {
            Guid profileId = this._identityMap[(workspaceId, platformId.Trim().ToLowerInvariant(), platformUserId.Trim().ToLowerInvariant())];
            WorkspaceViewerProfile profile = this._profiles[profileId];
            profile.Points += delta;
            return ValueTask.FromResult(new ViewerLoyaltyProfile(
                profile.Id,
                workspaceId,
                platformId,
                platformUserId,
                profile.LastKnownLogin,
                profile.LastKnownDisplayName,
                profile.Points,
                0L,
                0L,
                profile.UpdatedAtUtc));
        }

        /// <inheritdoc/>
        public ValueTask<ViewerLoyaltyProfile?> GetProfileByLoginAsync(Guid workspaceId, string platformId, string login, CancellationToken cancellationToken = default) => ValueTask.FromResult<ViewerLoyaltyProfile?>(null);

        /// <inheritdoc/>
        public ValueTask<ViewerLoyaltyProfile> GetOrCreateProfileAsync(Guid workspaceId, string platformId, string platformUserId, string login, string displayName, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<ViewerLoyaltyProfile>> GetTopByPointsAsync(Guid workspaceId, int count = 10, CancellationToken cancellationToken = default) => ValueTask.FromResult<IReadOnlyList<ViewerLoyaltyProfile>>([]);

        /// <inheritdoc/>
        public ValueTask AddWatchTimeAndXpAsync(Guid workspaceId, string platformId, string platformUserId, long watchTimeSecondsDelta, long chatXpDelta, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc/>
        public ValueTask FlushIdentityUpdatesAsync(IReadOnlyList<ViewerIdentityFlushItem> items, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc/>
        public ValueTask FlushTelemetryDeltasAsync(IReadOnlyList<ViewerTelemetryFlushItem> items, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc/>
        public ValueTask<FollowRecordResult> RecordFollowAsync(Guid workspaceId, string platformId, string platformUserId, string? login, string? displayName, DateTimeOffset followedAtUtc, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<bool> HasEverFollowedAsync(Guid workspaceId, string platformId, string platformUserId, CancellationToken cancellationToken = default) => ValueTask.FromResult(false);

        /// <inheritdoc/>
        public ValueTask<ViewerLoyaltyProfile> SetPointsAsync(Guid workspaceId, string platformId, string platformUserId, long points, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<PointTransferResult> TryTransferPointsAsync(Guid workspaceId, string platformId, string fromPlatformUserId, string toPlatformUserId, long amount, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<PointTransferResult> TryTransferPointsAsync(Guid workspaceId, string fromPlatformId, string fromPlatformUserId, string toPlatformId, string toPlatformUserId, long amount, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<ViewerIdentityLinkResult> ConnectIdentityAsync(Guid workspaceId, Guid targetProfileId, string platformId, string platformUserId, string? login, string? displayName, DateTimeOffset linkedAtUtc, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<ViewerIdentityUnlinkResult> DisconnectIdentityAsync(Guid workspaceId, Guid viewerProfileId, string platformId, string platformUserId, DateTimeOffset unlinkedAtUtc, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<InactivityDecayResult> ApplyInactivityDecayAsync(Guid workspaceId, DateTimeOffset inactiveBeforeUtc, LoyaltyDecayMode mode, decimal decayValue, long floorPoints, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<ViewerProfileMergeResult> MergeProfilesAsync(Guid workspaceId, string sourcePlatformId, string sourcePlatformUserId, string targetPlatformId, string targetPlatformUserId, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<ViewerDataErasureResult> DeleteViewerDataAsync(Guid workspaceId, string platformId, string platformUserId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }

    /// <summary>
    /// In-memory <see cref="IViewerIdentityService"/> delegating to <see cref="InMemoryViewerProfileStore"/>.
    /// </summary>
    private sealed class InMemoryViewerIdentityService(InMemoryViewerProfileStore profileStore) : IViewerIdentityService
    {
        /// <inheritdoc/>
        public ValueTask<ViewerIdentityLinkResult> ConnectIdentityAsync(Guid workspaceId, Guid targetProfileId, string platformId, string platformUserId, string? login = null, string? displayName = null, Guid? actorUserId = null, string? actorDisplayName = null, AuditSource auditSource = AuditSource.WebUI, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<ViewerIdentityUnlinkResult> DisconnectIdentityAsync(Guid workspaceId, Guid viewerProfileId, string platformId, string platformUserId, Guid? actorUserId = null, string? actorDisplayName = null, AuditSource auditSource = AuditSource.WebUI, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<WorkspaceViewerIdentity>> GetIdentitiesAsync(Guid workspaceId, Guid viewerProfileId, CancellationToken cancellationToken = default) =>
            profileStore.GetIdentitiesAsync(workspaceId, viewerProfileId, cancellationToken);

        /// <inheritdoc/>
        public ValueTask<Guid?> ResolveProfileIdAsync(Guid workspaceId, string platformId, string platformUserId, CancellationToken cancellationToken = default) =>
            profileStore.ResolveProfileIdAsync(workspaceId, platformId, platformUserId, cancellationToken);
    }

    /// <summary>
    /// In-memory <see cref="IPermissionStore"/> storing role rosters and custom group memberships.
    /// </summary>
    [SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase", Justification = "Tests normalize keys in lowercase invariant.")]
    private sealed class InMemoryPermissionStore : IPermissionStore
    {
        /// <summary>
        /// Stored platform role rosters.
        /// </summary>
        private readonly Dictionary<(Guid WorkspaceId, string PlatformId, string UserId), WorkspacePlatformRoleRoster> _rosters = [];

        /// <summary>
        /// Stored custom permission group memberships.
        /// </summary>
        private readonly Dictionary<(Guid WorkspaceId, string PlatformId, string UserId), List<Guid>> _groups = [];

        /// <summary>
        /// Seeds platform designations for a user.
        /// </summary>
        public void SetRoster(Guid workspaceId, string platformId, string userId, PlatformUserDesignations designations)
        {
            string normP = platformId.Trim().ToLowerInvariant();
            string normU = userId.Trim().ToLowerInvariant();
            this._rosters[(workspaceId, normP, normU)] = new WorkspacePlatformRoleRoster
            {
                Id = Guid.CreateVersion7(),
                WorkspaceId = workspaceId,
                PlatformId = normP,
                PlatformUserId = normU,
                Designations = designations,
            };
        }

        /// <summary>
        /// Seeds custom permission group memberships for a user.
        /// </summary>
        public void SetUserGroups(Guid workspaceId, string platformId, string userId, IReadOnlyList<Guid> groupIds)
        {
            string normP = platformId.Trim().ToLowerInvariant();
            string normU = userId.Trim().ToLowerInvariant();
            this._groups[(workspaceId, normP, normU)] = [.. groupIds];
        }

        /// <inheritdoc/>
        public ValueTask<WorkspacePlatformRoleRoster?> GetPlatformRoleRosterAsync(Guid workspaceId, string platformId, string platformUserId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._rosters.GetValueOrDefault((workspaceId, platformId.Trim().ToLowerInvariant(), platformUserId.Trim().ToLowerInvariant())));

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<Guid>> GetUserGroupIdsAsync(Guid workspaceId, string platformId, string platformUserId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<Guid>>(this._groups.TryGetValue((workspaceId, platformId.Trim().ToLowerInvariant(), platformUserId.Trim().ToLowerInvariant()), out List<Guid>? g) ? g : []);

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
        public ValueTask<IReadOnlyList<UserPermissionOverride>> GetUserOverridesAsync(Guid workspaceId, string platformId, string platformUserId, CancellationToken cancellationToken = default) => ValueTask.FromResult<IReadOnlyList<UserPermissionOverride>>([]);

        /// <inheritdoc/>
        public ValueTask SetUserOverrideAsync(UserPermissionOverride userOverride, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc/>
        public ValueTask UpsertRoleRosterAsync(WorkspacePlatformRoleRoster entry, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc/>
        public ValueTask SeedBuiltInWorkspaceGroupsAsync(Guid workspaceId, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
    }

    /// <summary>
    /// In-memory <see cref="IWorkspaceStore"/> supplying attached platforms.
    /// </summary>
    private sealed class InMemoryWorkspaceStore : IWorkspaceStore
    {
        /// <summary>
        /// Gets the platforms dictionary keyed by workspace ID.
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
        public ValueTask<WorkspacePlatform?> GetPlatformAsync(Guid workspaceId, string platformId, CancellationToken cancellationToken = default) => ValueTask.FromResult<WorkspacePlatform?>(null);

        /// <inheritdoc/>
        public ValueTask<WorkspacePlatform> UpsertPlatformAsync(WorkspacePlatform platform, string? plaintextCustomClientSecret = null, CancellationToken cancellationToken = default) => ValueTask.FromResult(platform);

        /// <inheritdoc/>
        public ValueTask<PlatformOAuthAppCredentials?> GetCustomOAuthAppAsync(Guid workspaceId, string platformId, CancellationToken cancellationToken = default) => ValueTask.FromResult<PlatformOAuthAppCredentials?>(null);

        /// <inheritdoc/>
        public ValueTask<WorkspacePlatform> SetCustomOAuthAppAsync(Guid workspaceId, string platformId, string? clientId, string? clientSecret, Uri? redirectUri = null, bool clearClientSecret = false, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<bool> RemovePlatformAsync(Guid workspaceId, string platformId, CancellationToken cancellationToken = default) => ValueTask.FromResult(false);
    }

    /// <summary>
    /// Recording <see cref="IOutboundChatDispatcher"/> capturing enqueued announcements.
    /// </summary>
    private sealed class RecordingOutboundDispatcher : IOutboundChatDispatcher
    {
        /// <summary>
        /// Gets the captured outbound messages.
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
    /// Stub <see cref="IPluginContext"/> for plugin initialization tests.
    /// </summary>
    private sealed class StubPluginContext(IServiceProvider services) : IPluginContext
    {
        /// <inheritdoc/>
        public IServiceProvider Services { get; } = services;

        /// <inheritdoc/>
        public IEventBus EventBus => throw new NotSupportedException();

        /// <inheritdoc/>
        public Microsoft.Extensions.Logging.ILoggerFactory LoggerFactory => NullLoggerFactory.Instance;
    }

    /// <summary>
    /// Stub <see cref="ICommandInvocation"/> for command handler tests.
    /// </summary>
    private sealed class StubChatInvocation(
        Guid workspaceId,
        PlatformUserIdentity actor,
        string trigger,
        IReadOnlyList<string> args) : ICommandInvocation
    {
        /// <inheritdoc/>
        public Guid WorkspaceId { get; } = workspaceId;

        /// <inheritdoc/>
        public string PlatformId => actor.PlatformId;

        /// <inheritdoc/>
        public IChatUser Sender { get; } = new StubChatUser(actor.PlatformId, actor.PlatformUserId, actor.Username, actor.Designations);

        /// <inheritdoc/>
        public string RawText => $"!{trigger} {this.RawArguments}".Trim();

        /// <inheritdoc/>
        public string MessageId => "msg-1";

        /// <inheritdoc/>
        public DateTimeOffset ReceivedAtUtc => DateTimeOffset.UtcNow;

        /// <inheritdoc/>
        public string Prefix => "!";

        /// <inheritdoc/>
        public string Trigger => trigger;

        /// <inheritdoc/>
        public IReadOnlyList<string> Arguments { get; } = args;

        /// <inheritdoc/>
        public string RawArguments => string.Join(' ', this.Arguments);

        /// <inheritdoc/>
        public IReadOnlyDictionary<string, string> Metadata { get; } = new Dictionary<string, string>();
    }

    /// <summary>
    /// Stub <see cref="IChatMessage"/> for interceptor testing.
    /// </summary>
    private sealed class StubChatMessage(
        Guid workspaceId,
        string platformId,
        string userId,
        string displayName,
        string rawText,
        PlatformUserDesignations designations) : IChatMessage
    {
        /// <inheritdoc/>
        public Guid WorkspaceId { get; } = workspaceId;

        /// <inheritdoc/>
        public string PlatformId { get; } = platformId;

        /// <inheritdoc/>
        public string MessageId { get; } = Guid.CreateVersion7().ToString("N");

        /// <inheritdoc/>
        public IChatUser Sender { get; } = new StubChatUser(platformId, userId, displayName, designations);

        /// <inheritdoc/>
        public string RawText { get; } = rawText;

        /// <inheritdoc/>
        public DateTimeOffset ReceivedAtUtc { get; } = DateTimeOffset.UtcNow;

        /// <inheritdoc/>
        public IChatChannel Channel { get; } = new StubChatChannel(workspaceId, platformId);

        /// <inheritdoc/>
        public string? ReplyToMessageId => null;

        /// <inheritdoc/>
        public bool IsAction => false;

        /// <inheritdoc/>
        public IReadOnlyDictionary<string, string> Metadata { get; } = new Dictionary<string, string>();
    }

    /// <summary>
    /// Stub <see cref="IChatChannel"/>.
    /// </summary>
    private sealed class StubChatChannel(Guid workspaceId, string platformId) : IChatChannel
    {
        /// <inheritdoc/>
        public Guid WorkspaceId { get; } = workspaceId;

        /// <inheritdoc/>
        public string PlatformId { get; } = platformId;

        /// <inheritdoc/>
        public string ChannelId => "chan-1";

        /// <inheritdoc/>
        public string ChannelName => "testchannel";
    }

    /// <summary>
    /// Stub <see cref="IChatUser"/>.
    /// </summary>
    private sealed class StubChatUser(
        string platformId,
        string userId,
        string displayName,
        PlatformUserDesignations designations) : IChatUser
    {
        /// <inheritdoc/>
        public string PlatformId { get; } = platformId;

        /// <inheritdoc/>
        public string PlatformUserId { get; } = userId;

        /// <inheritdoc/>
        public string Username { get; } = displayName;

        /// <inheritdoc/>
        public string DisplayName { get; } = displayName;

        /// <inheritdoc/>
        public PlatformUserDesignations Designations { get; } = designations;
    }
}
