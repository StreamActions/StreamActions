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
using StreamActions.Core.Loyalty;
using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using Xunit;

namespace StreamActions.Core.Tests.Loyalty;

/// <summary>
/// Unit tests for <see cref="LoyaltyPointsService"/> and <see cref="LoyaltyEconomyHostedService"/>.
/// </summary>
public sealed class LoyaltyPointsServiceTests
{
    #region CalculateTierMultiplier

    [Theory]
    [InlineData(SubscriptionTier.None, 1.0)]
    [InlineData(SubscriptionTier.Tier1, 1.5)]
    [InlineData(SubscriptionTier.Tier2, 2.0)]
    [InlineData(SubscriptionTier.Tier3, 3.0)]
    [Trait("Member", "CalculateTierMultiplier")]
    public void CalculateTierMultiplierWhenConfiguredReturnsExpectedMultiplier(SubscriptionTier tier, double expected)
    {
        WorkspaceLoyaltySettings settings = new()
        {
            Tier1Multiplier = 1.5m,
            Tier2Multiplier = 2.0m,
            Tier3Multiplier = 3.0m,
        };

        LoyaltyPointsService service = new();
        decimal actual = service.CalculateTierMultiplier(tier, settings);

        _ = actual.Should().Be((decimal)expected);
    }

    [Fact]
    [Trait("Member", "CalculateTierMultiplier")]
    public void CalculateTierMultiplierWhenNegativeConfiguredFloorsAtZero()
    {
        WorkspaceLoyaltySettings settings = new() { Tier1Multiplier = -2.5m };
        LoyaltyPointsService service = new();

        _ = service.CalculateTierMultiplier(SubscriptionTier.Tier1, settings).Should().Be(0m);
    }

    #endregion

    #region ParseSubscriptionTier

    [Theory]
    [InlineData("1000", SubscriptionTier.Tier1)]
    [InlineData("1", SubscriptionTier.Tier1)]
    [InlineData("tier1", SubscriptionTier.Tier1)]
    [InlineData("Tier 1", SubscriptionTier.Tier1)]
    [InlineData("2000", SubscriptionTier.Tier2)]
    [InlineData("2", SubscriptionTier.Tier2)]
    [InlineData("TIER2", SubscriptionTier.Tier2)]
    [InlineData("3000", SubscriptionTier.Tier3)]
    [InlineData("3", SubscriptionTier.Tier3)]
    [InlineData("tier3", SubscriptionTier.Tier3)]
    [InlineData(null, SubscriptionTier.None)]
    [InlineData("", SubscriptionTier.None)]
    [InlineData("prime", SubscriptionTier.None)]
    [Trait("Member", "ParseSubscriptionTier")]
    public void ParseSubscriptionTierWhenGivenRawTokenMapsExpectedTier(string? rawTier, SubscriptionTier expected)
    {
        LoyaltyPointsService service = new();
        _ = service.ParseSubscriptionTier(rawTier).Should().Be(expected);
    }

    #endregion

    #region BalanceMutations

    [Fact]
    [Trait("Member", "AddPointsAsync")]
    public async Task AddAndTakeAndSetPointsMaintainNonNegativeBalanceClampingAtZero()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Guid workspaceId = Guid.CreateVersion7();
        FakeTimeProvider timeProvider = new(new DateTimeOffset(2026, 7, 1, 12, 0, 0, TimeSpan.Zero));
        InMemoryViewerProfileStore store = new(timeProvider);
        LoyaltyPointsService service = new(store, new InMemoryLoyaltySettingsStore(), timeProvider: timeProvider);

        _ = (await service.GetBalanceAsync(workspaceId, "twitch", "u1", ct)).Should().Be(0L);

        ViewerLoyaltyProfile added = await service.AddPointsAsync(workspaceId, "TWITCH", "U1", 120, ct);
        _ = added.Points.Should().Be(120L);

        ViewerLoyaltyProfile partialTake = await service.TakePointsAsync(workspaceId, "twitch", "u1", 50, ct);
        _ = partialTake.Points.Should().Be(70L);

        ViewerLoyaltyProfile clampedTake = await service.TakePointsAsync(workspaceId, "twitch", "u1", 500, ct);
        _ = clampedTake.Points.Should().Be(0L);

        ViewerLoyaltyProfile setResult = await service.SetPointsAsync(workspaceId, "twitch", "u1", 250, ct);
        _ = setResult.Points.Should().Be(250L);

        Func<Task> negativeAdd = async () => _ = await service.AddPointsAsync(workspaceId, "twitch", "u1", -1, ct).ConfigureAwait(false);
        Func<Task> negativeTake = async () => _ = await service.TakePointsAsync(workspaceId, "twitch", "u1", -1, ct).ConfigureAwait(false);
        Func<Task> negativeSet = async () => _ = await service.SetPointsAsync(workspaceId, "twitch", "u1", -1, ct).ConfigureAwait(false);

        _ = await negativeAdd.Should().ThrowAsync<ArgumentOutOfRangeException>();
        _ = await negativeTake.Should().ThrowAsync<ArgumentOutOfRangeException>();
        _ = await negativeSet.Should().ThrowAsync<ArgumentOutOfRangeException>();
    }

    #endregion

    #region TransferPointsAsync

    [Fact]
    [Trait("Member", "TransferPointsAsync")]
    public async Task TransferPointsAsyncHandlesSuccessInsufficientFundsAndSelfTransfer()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Guid workspaceId = Guid.CreateVersion7();
        FakeTimeProvider timeProvider = new(new DateTimeOffset(2026, 7, 1, 12, 0, 0, TimeSpan.Zero));
        InMemoryViewerProfileStore store = new(timeProvider);
        LoyaltyPointsService service = new(store, timeProvider: timeProvider);

        _ = await service.SetPointsAsync(workspaceId, "twitch", "alice", 200, ct);
        _ = await service.SetPointsAsync(workspaceId, "twitch", "bob", 50, ct);

        PointTransferResult success = await service.TransferPointsAsync(workspaceId, "twitch", "alice", "bob", 75, ct);
        _ = success.Succeeded.Should().BeTrue();
        _ = success.FromProfile!.Points.Should().Be(125L);
        _ = success.ToProfile!.Points.Should().Be(125L);

        PointTransferResult insufficient = await service.TransferPointsAsync(workspaceId, "twitch", "alice", "bob", 500, ct);
        _ = insufficient.Succeeded.Should().BeFalse();
        _ = (await service.GetBalanceAsync(workspaceId, "twitch", "alice", ct)).Should().Be(125L);
        _ = (await service.GetBalanceAsync(workspaceId, "twitch", "bob", ct)).Should().Be(125L);

        PointTransferResult selfTransfer = await service.TransferPointsAsync(workspaceId, "twitch", "alice", "ALICE", 10, ct);
        _ = selfTransfer.Succeeded.Should().BeFalse();
    }

    [Fact]
    [Trait("Member", "TransferPointsAsync")]
    public async Task TransferPointsAsyncEnforcesPolicyFlagsBoundsLinkedSelfTransferAndCooldownAcrossLinkedIdentities()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Guid workspaceId = Guid.CreateVersion7();
        FakeTimeProvider timeProvider = new(new DateTimeOffset(2026, 7, 1, 12, 0, 0, TimeSpan.Zero));
        InMemoryViewerProfileStore store = new(timeProvider);
        InMemoryLoyaltySettingsStore settingsStore = new();
        LoyaltyPointsService service = new(store, settingsStore, timeProvider: timeProvider);

        ViewerLoyaltyProfile aliceTwitch = await service.SetPointsAsync(workspaceId, "twitch", "alice-tw", 500, ct);
        store.LinkIdentity(workspaceId, aliceTwitch.Id, "discord", "alice-dc", "alice_dc", "AliceDC");
        _ = await service.SetPointsAsync(workspaceId, "discord", "bob-dc", 100, ct);

        // Self-transfer across linked identities (twitch -> discord) rejected
        PointTransferResult linkedSelf = await service.TransferPointsAsync(
            workspaceId, "twitch", "alice-tw", "discord", "alice-dc", 50, isPortalTransfer: false, ct);
        _ = linkedSelf.Succeeded.Should().BeFalse();

        // Transfer disabled globally
        _ = await settingsStore.UpsertAsync(new WorkspaceLoyaltySettings
        {
            WorkspaceId = workspaceId,
            AllowPointTransfers = false,
            AllowPortalPointTransfers = true,
            MinPointTransferAmount = 10,
            MaxPointTransferAmount = 100,
            PointTransferCooldownSeconds = 60,
        }, ct);
        _ = (await service.TransferPointsAsync(workspaceId, "twitch", "alice-tw", "discord", "bob-dc", 25, isPortalTransfer: false, ct)).Succeeded.Should().BeFalse();

        // Portal transfer disabled while chat transfer allowed
        _ = await settingsStore.UpsertAsync(new WorkspaceLoyaltySettings
        {
            WorkspaceId = workspaceId,
            AllowPointTransfers = true,
            AllowPortalPointTransfers = false,
            MinPointTransferAmount = 10,
            MaxPointTransferAmount = 100,
            PointTransferCooldownSeconds = 60,
        }, ct);
        _ = (await service.TransferPointsAsync(workspaceId, "twitch", "alice-tw", "discord", "bob-dc", 25, isPortalTransfer: true, ct)).Succeeded.Should().BeFalse();

        // Min / Max bounds
        _ = (await service.TransferPointsAsync(workspaceId, "twitch", "alice-tw", "discord", "bob-dc", 5, isPortalTransfer: false, ct)).Succeeded.Should().BeFalse();
        _ = (await service.TransferPointsAsync(workspaceId, "twitch", "alice-tw", "discord", "bob-dc", 150, isPortalTransfer: false, ct)).Succeeded.Should().BeFalse();

        // Cross-platform transfer succeeds (failed attempts did NOT consume cooldown)
        PointTransferResult crossPlatform = await service.TransferPointsAsync(workspaceId, "twitch", "alice-tw", "discord", "bob-dc", 50, isPortalTransfer: false, ct);
        _ = crossPlatform.Succeeded.Should().BeTrue();
        _ = (await service.GetBalanceAsync(workspaceId, "twitch", "alice-tw", ct)).Should().Be(450L);
        _ = (await service.GetBalanceAsync(workspaceId, "discord", "alice-dc", ct)).Should().Be(450L);
        _ = (await service.GetBalanceAsync(workspaceId, "discord", "bob-dc", ct)).Should().Be(150L);

        // Cooldown applies across linked identities (alice-dc cannot bypass cooldown triggered by alice-tw)
        _ = (await service.TransferPointsAsync(workspaceId, "discord", "alice-dc", "discord", "bob-dc", 20, isPortalTransfer: false, ct)).Succeeded.Should().BeFalse();

        timeProvider.Advance(TimeSpan.FromSeconds(60));
        _ = (await service.TransferPointsAsync(workspaceId, "discord", "alice-dc", "discord", "bob-dc", 20, isPortalTransfer: false, ct)).Succeeded.Should().BeTrue();
        _ = (await service.GetBalanceAsync(workspaceId, "twitch", "alice-tw", ct)).Should().Be(430L);
        _ = (await service.GetBalanceAsync(workspaceId, "discord", "bob-dc", ct)).Should().Be(170L);
    }

    #endregion

    #region GiveAllActiveAsync

    [Fact]
    [Trait("Member", "GiveAllActiveAsync")]
    public async Task GiveAllActiveAsyncAwardsOnlyViewersInsideActiveWindow()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Guid workspaceId = Guid.CreateVersion7();
        FakeTimeProvider timeProvider = new(new DateTimeOffset(2026, 7, 1, 12, 0, 0, TimeSpan.Zero));
        InMemoryViewerProfileStore store = new(timeProvider);
        InMemoryLoyaltySettingsStore settingsStore = new();
        ViewerProfileService profileService = new(store, settingsStore, timeProvider: timeProvider);
        LoyaltyPointsService service = new(store, settingsStore, profileService, timeProvider);

        await profileService.ObserveChatMessageAsync(workspaceId, "twitch", "stale", "stale", "Stale", ct);
        timeProvider.Advance(TimeSpan.FromMinutes(20));
        await profileService.ObserveChatMessageAsync(workspaceId, "twitch", "active1", "active1", "Active1", ct);
        await profileService.RecordWatchTimeAsync(workspaceId, "twitch", "active2", 60, "active2", "Active2", ct);

        int awardedCount = await service.GiveAllActiveAsync(workspaceId, 100, cancellationToken: ct);

        _ = awardedCount.Should().Be(2);
        _ = (await service.GetBalanceAsync(workspaceId, "twitch", "active1", ct)).Should().Be(100L);
        _ = (await service.GetBalanceAsync(workspaceId, "twitch", "active2", ct)).Should().Be(100L);
        _ = (await service.GetBalanceAsync(workspaceId, "twitch", "stale", ct)).Should().Be(0L);
    }

    #endregion

    #region AwardWatchTimeTickAsync

    [Fact]
    [Trait("Member", "AwardWatchTimeTickAsync")]
    public async Task AwardWatchTimeTickAsyncAppliesTierMultipliersOnlineAndOfflineAndRecordsWatchTime()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Guid workspaceId = Guid.CreateVersion7();
        FakeTimeProvider timeProvider = new(new DateTimeOffset(2026, 7, 1, 12, 0, 0, TimeSpan.Zero));
        InMemoryViewerProfileStore store = new(timeProvider);
        InMemoryLoyaltySettingsStore settingsStore = new();
        settingsStore.UpsertDirect(new WorkspaceLoyaltySettings
        {
            WorkspaceId = workspaceId,
            IsLoyaltyEnabled = true,
            OnlineBasePayoutPoints = 10,
            OfflineBasePayoutPoints = 4,
            Tier1Multiplier = 1.5m,
            Tier2Multiplier = 2.0m,
            Tier3Multiplier = 3.0m,
        });

        ViewerProfileService profileService = new(store, settingsStore, timeProvider: timeProvider);
        LoyaltyPointsService service = new(store, settingsStore, profileService, timeProvider);

        ActiveViewerWatchInfo[] viewers =
        [
            new("twitch", "v0", SubscriptionTier.None, "v0", "V0"),
            new("twitch", "v1", SubscriptionTier.Tier1, "v1", "V1"),
            new("twitch", "v2", SubscriptionTier.Tier2, "v2", "V2"),
            new("twitch", "v3", SubscriptionTier.Tier3, "v3", "V3"),
        ];

        WatchTimeTickResult onlineTick = await service.AwardWatchTimeTickAsync(workspaceId, viewers, isStreamOnline: true, elapsedSeconds: 300, ct);
        _ = onlineTick.WasLoyaltyEnabled.Should().BeTrue();
        _ = onlineTick.ViewersProcessed.Should().Be(4);
        _ = onlineTick.TotalPointsAwarded.Should().Be(10 + 15 + 20 + 30);

        _ = (await service.GetBalanceAsync(workspaceId, "twitch", "v0", ct)).Should().Be(10L);
        _ = (await service.GetBalanceAsync(workspaceId, "twitch", "v1", ct)).Should().Be(15L);
        _ = (await service.GetBalanceAsync(workspaceId, "twitch", "v2", ct)).Should().Be(20L);
        _ = (await service.GetBalanceAsync(workspaceId, "twitch", "v3", ct)).Should().Be(30L);

        WatchTimeTickResult offlineTick = await service.AwardWatchTimeTickAsync(workspaceId, viewers, isStreamOnline: false, elapsedSeconds: 600, ct);
        _ = offlineTick.TotalPointsAwarded.Should().Be(4 + 6 + 8 + 12);

        ViewerLoyaltyProfile? v1Profile = await profileService.GetEffectiveProfileAsync(workspaceId, "twitch", "v1", ct);
        _ = v1Profile!.WatchTimeSeconds.Should().Be(900L);
    }

    [Fact]
    [Trait("Member", "AwardWatchTimeTickAsync")]
    public async Task AwardWatchTimeTickAsyncWhenLoyaltyDisabledRecordsWatchTimeWithoutAwardingPoints()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Guid workspaceId = Guid.CreateVersion7();
        FakeTimeProvider timeProvider = new(new DateTimeOffset(2026, 7, 1, 12, 0, 0, TimeSpan.Zero));
        InMemoryViewerProfileStore store = new(timeProvider);
        InMemoryLoyaltySettingsStore settingsStore = new();
        settingsStore.UpsertDirect(new WorkspaceLoyaltySettings
        {
            WorkspaceId = workspaceId,
            IsLoyaltyEnabled = false,
            OnlineBasePayoutPoints = 50,
        });

        ViewerProfileService profileService = new(store, settingsStore, timeProvider: timeProvider);
        LoyaltyPointsService service = new(store, settingsStore, profileService, timeProvider);

        WatchTimeTickResult result = await service.AwardWatchTimeTickAsync(
            workspaceId,
            [new ActiveViewerWatchInfo("twitch", "v1", SubscriptionTier.Tier3, "v1", "V1")],
            isStreamOnline: true,
            elapsedSeconds: 180,
            ct);

        _ = result.WasLoyaltyEnabled.Should().BeFalse();
        _ = result.TotalPointsAwarded.Should().Be(0L);
        _ = (await service.GetBalanceAsync(workspaceId, "twitch", "v1", ct)).Should().Be(0L);
        _ = (await profileService.GetEffectiveProfileAsync(workspaceId, "twitch", "v1", ct))!.WatchTimeSeconds.Should().Be(180L);
    }

    #endregion

    #region AwardSubscriptionAndGiftSubBonuses

    [Fact]
    [Trait("Member", "AwardSubscriptionBonusAsync")]
    public async Task AwardSubscriptionBonusAsyncAppliesSubAndResubTierMultipliers()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Guid workspaceId = Guid.CreateVersion7();
        FakeTimeProvider timeProvider = new(new DateTimeOffset(2026, 7, 1, 12, 0, 0, TimeSpan.Zero));
        InMemoryViewerProfileStore store = new(timeProvider);
        InMemoryLoyaltySettingsStore settingsStore = new();
        settingsStore.UpsertDirect(new WorkspaceLoyaltySettings
        {
            WorkspaceId = workspaceId,
            IsLoyaltyEnabled = true,
            SubBaseAwardPoints = 100,
            ResubBaseAwardPoints = 150,
            Tier1Multiplier = 1.5m,
            Tier2Multiplier = 2.0m,
            Tier3Multiplier = 3.0m,
        });

        LoyaltyPointsService service = new(store, settingsStore, timeProvider: timeProvider);

        PointsAwardResult newSub = await service.AwardSubscriptionBonusAsync(workspaceId, "twitch", "sub1", SubscriptionTier.Tier2, isResub: false, ct);
        _ = newSub.Awarded.Should().BeTrue();
        _ = newSub.PointsAwarded.Should().Be(200L);

        PointsAwardResult resub = await service.AwardSubscriptionBonusAsync(workspaceId, "twitch", "sub2", SubscriptionTier.Tier3, isResub: true, ct);
        _ = resub.Awarded.Should().BeTrue();
        _ = resub.PointsAwarded.Should().Be(450L);
    }

    [Fact]
    [Trait("Member", "AwardGiftSubBonusAsync")]
    public async Task AwardGiftSubBonusAsyncAwardsGiverMultiplierAndRespectsRecipientToggle()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Guid workspaceId = Guid.CreateVersion7();
        FakeTimeProvider timeProvider = new(new DateTimeOffset(2026, 7, 1, 12, 0, 0, TimeSpan.Zero));
        InMemoryViewerProfileStore store = new(timeProvider);
        InMemoryLoyaltySettingsStore settingsStore = new();
        settingsStore.UpsertDirect(new WorkspaceLoyaltySettings
        {
            WorkspaceId = workspaceId,
            IsLoyaltyEnabled = true,
            GiftSubGiverPointsPerSub = 100,
            Tier2Multiplier = 2.0m,
            AwardGiftSubRecipientBonus = false,
            GiftSubRecipientBonusPoints = 50,
        });

        LoyaltyPointsService service = new(store, settingsStore, timeProvider: timeProvider);

        PointsAwardResult disabledRecipients = await service.AwardGiftSubBonusAsync(
            workspaceId,
            "twitch",
            "giver",
            giftCount: 3,
            SubscriptionTier.Tier2,
            recipientPlatformUserIds: ["rec1", "rec2"],
            ct);

        _ = disabledRecipients.PointsAwarded.Should().Be(600L);
        _ = disabledRecipients.RecipientCount.Should().Be(0);
        _ = (await service.GetBalanceAsync(workspaceId, "twitch", "rec1", ct)).Should().Be(0L);

        settingsStore.UpsertDirect(new WorkspaceLoyaltySettings
        {
            WorkspaceId = workspaceId,
            IsLoyaltyEnabled = true,
            GiftSubGiverPointsPerSub = 100,
            Tier1Multiplier = 1.5m,
            AwardGiftSubRecipientBonus = true,
            GiftSubRecipientBonusPoints = 50,
        });

        PointsAwardResult enabledRecipients = await service.AwardGiftSubBonusAsync(
            workspaceId,
            "twitch",
            "giver",
            giftCount: 2,
            SubscriptionTier.Tier1,
            recipientPlatformUserIds: ["rec1", "REC1", "rec2"],
            ct);

        _ = enabledRecipients.PointsAwarded.Should().Be(300L);
        _ = enabledRecipients.RecipientCount.Should().Be(2);
        _ = enabledRecipients.RecipientBonusPointsAwarded.Should().Be(100L);
        _ = (await service.GetBalanceAsync(workspaceId, "twitch", "giver", ct)).Should().Be(900L);
        _ = (await service.GetBalanceAsync(workspaceId, "twitch", "rec1", ct)).Should().Be(50L);
        _ = (await service.GetBalanceAsync(workspaceId, "twitch", "rec2", ct)).Should().Be(50L);
    }

    #endregion

    #region ApplyInactivityDecayAsync

    [Fact]
    [Trait("Member", "ApplyInactivityDecayAsync")]
    public async Task ApplyInactivityDecayAsyncSupportsPercentageFlatFloorAndDisabledStates()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Guid wsPercentage = Guid.CreateVersion7();
        Guid wsFlat = Guid.CreateVersion7();
        Guid wsDisabled = Guid.CreateVersion7();
        DateTimeOffset t0 = new(2026, 7, 1, 12, 0, 0, TimeSpan.Zero);
        FakeTimeProvider timeProvider = new(t0);
        InMemoryViewerProfileStore store = new(timeProvider);
        InMemoryLoyaltySettingsStore settingsStore = new();

        store.SeedProfile(new ViewerLoyaltyProfile(Guid.CreateVersion7(), wsPercentage, "twitch", "inactive", "inactive", "Inactive", 1000, 0, 0, t0.AddDays(-40), LastActivityAtUtc: t0.AddDays(-40)));
        store.SeedProfile(new ViewerLoyaltyProfile(Guid.CreateVersion7(), wsPercentage, "twitch", "nearfloor", "nearfloor", "NearFloor", 110, 0, 0, t0.AddDays(-40), LastActivityAtUtc: t0.AddDays(-40)));
        store.SeedProfile(new ViewerLoyaltyProfile(Guid.CreateVersion7(), wsPercentage, "twitch", "active", "active", "Active", 1000, 0, 0, t0.AddDays(-5), LastActivityAtUtc: t0.AddDays(-5)));

        settingsStore.UpsertDirect(new WorkspaceLoyaltySettings
        {
            WorkspaceId = wsPercentage,
            IsLoyaltyEnabled = true,
            InactivityDecayEnabled = true,
            InactivityDecayDays = 30,
            InactivityDecayMode = LoyaltyDecayMode.Percentage,
            InactivityDecayValue = 20m,
            InactivityDecayFloorPoints = 100,
        });

        store.SeedProfile(new ViewerLoyaltyProfile(Guid.CreateVersion7(), wsFlat, "twitch", "flatUser", "flatuser", "FlatUser", 140, 0, 0, t0.AddDays(-20), LastActivityAtUtc: t0.AddDays(-20)));
        settingsStore.UpsertDirect(new WorkspaceLoyaltySettings
        {
            WorkspaceId = wsFlat,
            IsLoyaltyEnabled = true,
            InactivityDecayEnabled = true,
            InactivityDecayDays = 14,
            InactivityDecayMode = LoyaltyDecayMode.Flat,
            InactivityDecayValue = 60m,
            InactivityDecayFloorPoints = 100,
        });

        store.SeedProfile(new ViewerLoyaltyProfile(Guid.CreateVersion7(), wsDisabled, "twitch", "exempt", "exempt", "Exempt", 500, 0, 0, t0.AddDays(-60), LastActivityAtUtc: t0.AddDays(-60)));
        settingsStore.UpsertDirect(new WorkspaceLoyaltySettings
        {
            WorkspaceId = wsDisabled,
            IsLoyaltyEnabled = true,
            InactivityDecayEnabled = false,
            InactivityDecayDays = 30,
        });

        LoyaltyPointsService service = new(store, settingsStore, timeProvider: timeProvider);

        InactivityDecayResult disabledRes = await service.ApplyInactivityDecayAsync(wsDisabled, ct);
        _ = disabledRes.AffectedProfilesCount.Should().Be(0);
        _ = (await service.GetBalanceAsync(wsDisabled, "twitch", "exempt", ct)).Should().Be(500L);

        InactivityDecayResult allRes = await service.ApplyInactivityDecayAllWorkspacesAsync(ct);
        _ = allRes.AffectedProfilesCount.Should().Be(3);
        _ = allRes.TotalPointsDecayed.Should().Be(200L + 10L + 40L);
        _ = (await service.GetBalanceAsync(wsPercentage, "twitch", "inactive", ct)).Should().Be(800L);
        _ = (await service.GetBalanceAsync(wsPercentage, "twitch", "nearfloor", ct)).Should().Be(100L);
        _ = (await service.GetBalanceAsync(wsPercentage, "twitch", "active", ct)).Should().Be(1000L);
        _ = (await service.GetBalanceAsync(wsFlat, "twitch", "flatUser", ct)).Should().Be(100L);
    }

    #endregion

    #region LoyaltyEconomyHostedService

    [Fact]
    [Trait("Member", "ExecuteAsync")]
    public async Task LoyaltyEconomyHostedServiceRunsPeriodicWatchTimeTicksAndInactivityDecay()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Guid workspaceId = Guid.CreateVersion7();
        DateTimeOffset t0 = new(2026, 7, 1, 12, 0, 0, TimeSpan.Zero);
        FakeTimeProvider fakeTime = new(t0);
        InMemoryViewerProfileStore store = new(fakeTime);
        InMemoryLoyaltySettingsStore settingsStore = new();

        store.SeedProfile(new ViewerLoyaltyProfile(
            Guid.CreateVersion7(),
            workspaceId,
            "twitch",
            "stale",
            "stale",
            "Stale",
            500,
            0,
            0,
            t0.AddDays(-10),
            LastActivityAtUtc: t0.AddDays(-10)));

        settingsStore.UpsertDirect(new WorkspaceLoyaltySettings
        {
            WorkspaceId = workspaceId,
            IsLoyaltyEnabled = true,
            OnlineTickIntervalSeconds = 60,
            OfflineTickIntervalSeconds = 0,
            OnlineBasePayoutPoints = 25,
            InactivityDecayEnabled = true,
            InactivityDecayDays = 7,
            InactivityDecayMode = LoyaltyDecayMode.Flat,
            InactivityDecayValue = 100m,
            InactivityDecayFloorPoints = 0,
            InactivityDecayIntervalHours = 1,
        });

        TaskCompletionSource<long> tickSignaled = new(TaskCreationOptions.RunContinuationsAsynchronously);
        store.OnPointsAdjusted = (userId, balance) =>
        {
            if (string.Equals(userId, "active", StringComparison.Ordinal) && balance >= 25L)
            {
                _ = tickSignaled.TrySetResult(balance);
            }
        };

        TaskCompletionSource<long> decaySignaled = new(TaskCreationOptions.RunContinuationsAsynchronously);
        store.OnDecayApplied = decayed =>
        {
            if (decayed > 0L)
            {
                _ = decaySignaled.TrySetResult(decayed);
            }
        };

        ViewerProfileService profileService = new(store, settingsStore, timeProvider: fakeTime);
        LoyaltyPointsService pointsService = new(store, settingsStore, profileService, fakeTime);
        StubStreamStatusProvider statusProvider = new(isLive: true);

        await profileService.ObserveChatMessageAsync(workspaceId, "twitch", "active", "active", "Active", ct);

        TaskCompletionSource timerArmed = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TimerArmedTimeProvider hostedTime = new(fakeTime, () => timerArmed.TrySetResult());

        using LoyaltyEconomyHostedService hosted = new(
            pointsService,
            profileService,
            settingsStore,
            statusProvider,
            hostedTime,
            NullLogger<LoyaltyEconomyHostedService>.Instance,
            TimeSpan.FromSeconds(60));

        await hosted.StartAsync(ct);
        try
        {
            await timerArmed.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);
            fakeTime.Advance(TimeSpan.FromSeconds(60));

            long awardedBalance = await tickSignaled.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);
            _ = awardedBalance.Should().Be(25L);

            // Advance to 1 hour total elapsed to trigger scheduled inactivity decay.
            fakeTime.Advance(TimeSpan.FromMinutes(59));

            long decayed = await decaySignaled.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);
            _ = decayed.Should().Be(100L);
            _ = (await pointsService.GetBalanceAsync(workspaceId, "twitch", "stale", ct)).Should().Be(400L);
        }
        finally
        {
            await hosted.StopAsync(ct);
        }
    }

    #endregion

    /// <summary>
    /// In-memory <see cref="IViewerProfileStore"/> test double supporting points, transfers, and decay.
    /// </summary>
    private sealed class InMemoryViewerProfileStore(TimeProvider timeProvider) : IViewerProfileStore
    {
        /// <summary>
        /// Stored viewer profiles keyed by <c>(WorkspaceId, PlatformId, PlatformUserId)</c>.
        /// </summary>
        private readonly ConcurrentDictionary<(Guid WorkspaceId, string PlatformId, string PlatformUserId), ViewerLoyaltyProfile> _profiles = new();

        /// <summary>
        /// Maps normalized identity keys to canonical profile identifiers when identities are linked.
        /// </summary>
        private readonly ConcurrentDictionary<(Guid WorkspaceId, string PlatformId, string PlatformUserId), Guid> _identityToProfile = new();

        /// <summary>
        /// Optional callback invoked after <see cref="AdjustPointsAsync"/> updates a profile.
        /// </summary>
        public Action<string, long>? OnPointsAdjusted { get; set; }

        /// <summary>
        /// Optional callback invoked after <see cref="ApplyInactivityDecayAsync"/> finishes.
        /// </summary>
        public Action<long>? OnDecayApplied { get; set; }

        /// <summary>
        /// Seeds an initial <see cref="ViewerLoyaltyProfile"/> directly into memory.
        /// </summary>
        [SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase", Justification = "Test store normalizes keys to lowercase invariant.")]
        public void SeedProfile(ViewerLoyaltyProfile profile)
        {
            (Guid, string, string) key = (profile.WorkspaceId, profile.PlatformId.Trim().ToLowerInvariant(), profile.PlatformUserId.Trim().ToLowerInvariant());
            this._profiles[key] = profile;
            this._identityToProfile[key] = profile.Id;
        }

        /// <summary>
        /// Links an alternate identity onto an existing canonical profile identifier in memory.
        /// </summary>
        public void LinkIdentity(Guid workspaceId, Guid targetProfileId, string platformId, string platformUserId, string login, string displayName)
        {
            (Guid, string, string) key = NormalizeKey(workspaceId, platformId, platformUserId);
            this._identityToProfile[key] = targetProfileId;
            ViewerLoyaltyProfile? canonical = this._profiles.Values.FirstOrDefault(p => p.WorkspaceId == workspaceId && p.Id == targetProfileId);
            if (canonical is not null)
            {
                this._profiles[key] = canonical with { PlatformId = key.Item2, PlatformUserId = key.Item3, LastKnownLogin = login, LastKnownDisplayName = displayName };
            }
        }

        /// <inheritdoc/>
        public ValueTask<ViewerLoyaltyProfile?> GetProfileAsync(Guid workspaceId, string platformId, string platformUserId, CancellationToken cancellationToken = default)
        {
            (Guid, string, string) key = NormalizeKey(workspaceId, platformId, platformUserId);
            if (!this._identityToProfile.TryGetValue(key, out Guid profileId))
            {
                return ValueTask.FromResult(this._profiles.GetValueOrDefault(key));
            }

            ViewerLoyaltyProfile? canonical = this._profiles.Values.FirstOrDefault(p => p.WorkspaceId == workspaceId && p.Id == profileId);
            return ValueTask.FromResult(canonical is null ? null : canonical with { PlatformId = key.Item2, PlatformUserId = key.Item3 });
        }

        /// <inheritdoc/>
        public ValueTask<ViewerLoyaltyProfile?> GetProfileByLoginAsync(Guid workspaceId, string platformId, string login, CancellationToken cancellationToken = default)
        {
            string normalizedPlatform = NormalizePart(platformId);
            string normalizedLogin = NormalizePart(login);
            return ValueTask.FromResult(this._profiles.Values.FirstOrDefault(p =>
                p.WorkspaceId == workspaceId
                && string.Equals(p.PlatformId, normalizedPlatform, StringComparison.Ordinal)
                && string.Equals(p.LastKnownLogin, normalizedLogin, StringComparison.OrdinalIgnoreCase)));
        }

        /// <inheritdoc/>
        public ValueTask<ViewerLoyaltyProfile> GetOrCreateProfileAsync(Guid workspaceId, string platformId, string platformUserId, string login, string displayName, CancellationToken cancellationToken = default)
        {
            (Guid, string, string) key = NormalizeKey(workspaceId, platformId, platformUserId);
            ViewerLoyaltyProfile profile = this._profiles.AddOrUpdate(
                key,
                _ => new ViewerLoyaltyProfile(Guid.CreateVersion7(), workspaceId, key.Item2, key.Item3, login, displayName, 0, 0, 0, timeProvider.GetUtcNow()),
                (_, existing) => existing with { LastKnownLogin = login, LastKnownDisplayName = displayName, UpdatedAtUtc = timeProvider.GetUtcNow() });
            return ValueTask.FromResult(profile);
        }

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<ViewerLoyaltyProfile>> GetTopByPointsAsync(Guid workspaceId, int count = 10, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<ViewerLoyaltyProfile>>([.. this._profiles.Values.Where(p => p.WorkspaceId == workspaceId).OrderByDescending(p => p.Points).Take(count)]);

        /// <inheritdoc/>
        public ValueTask<ViewerLoyaltyProfile> AdjustPointsAsync(Guid workspaceId, string platformId, string platformUserId, long delta, CancellationToken cancellationToken = default)
        {
            (Guid, string, string) key = NormalizeKey(workspaceId, platformId, platformUserId);
            ViewerLoyaltyProfile updated = this._profiles.AddOrUpdate(
                key,
                _ => new ViewerLoyaltyProfile(Guid.CreateVersion7(), workspaceId, key.Item2, key.Item3, string.Empty, string.Empty, delta, 0, 0, timeProvider.GetUtcNow()),
                (_, existing) => existing with { Points = existing.Points + delta, UpdatedAtUtc = timeProvider.GetUtcNow() });
            this.OnPointsAdjusted?.Invoke(key.Item3, updated.Points);
            return ValueTask.FromResult(updated);
        }

        /// <inheritdoc/>
        public ValueTask<bool> TrySpendPointsAsync(Guid workspaceId, string platformId, string platformUserId, long cost, CancellationToken cancellationToken = default)
        {
            (Guid, string, string) key = NormalizeKey(workspaceId, platformId, platformUserId);
            if (!this._profiles.TryGetValue(key, out ViewerLoyaltyProfile? existing) || existing.Points < cost)
            {
                return ValueTask.FromResult(false);
            }

            this._profiles[key] = existing with { Points = existing.Points - cost, UpdatedAtUtc = timeProvider.GetUtcNow() };
            return ValueTask.FromResult(true);
        }

        /// <inheritdoc/>
        public ValueTask AddWatchTimeAndXpAsync(Guid workspaceId, string platformId, string platformUserId, long watchTimeSecondsDelta, long chatXpDelta, CancellationToken cancellationToken = default) =>
            ValueTask.CompletedTask;

        /// <inheritdoc/>
        public ValueTask FlushIdentityUpdatesAsync(IReadOnlyList<ViewerIdentityFlushItem> items, CancellationToken cancellationToken = default) =>
            ValueTask.CompletedTask;

        /// <inheritdoc/>
        public ValueTask FlushTelemetryDeltasAsync(IReadOnlyList<ViewerTelemetryFlushItem> items, CancellationToken cancellationToken = default)
        {
            foreach (ViewerTelemetryFlushItem item in items)
            {
                (Guid, string, string) key = NormalizeKey(item.WorkspaceId, item.PlatformId, item.PlatformUserId);
                _ = this._profiles.AddOrUpdate(
                    key,
                    _ => new ViewerLoyaltyProfile(Guid.CreateVersion7(), item.WorkspaceId, key.Item2, key.Item3, string.Empty, string.Empty, 0, item.WatchTimeSecondsDelta, item.ChatXpDelta, timeProvider.GetUtcNow(), false, null, item.LastActivityAtUtc),
                    (_, existing) => existing with
                    {
                        WatchTimeSeconds = existing.WatchTimeSeconds + item.WatchTimeSecondsDelta,
                        ChatXp = existing.ChatXp + item.ChatXpDelta,
                        LastActivityAtUtc = item.LastActivityAtUtc ?? existing.LastActivityAtUtc,
                    });
            }

            return ValueTask.CompletedTask;
        }

        /// <inheritdoc/>
        public ValueTask<FollowRecordResult> RecordFollowAsync(Guid workspaceId, string platformId, string platformUserId, string? login, string? displayName, DateTimeOffset followedAtUtc, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<bool> HasEverFollowedAsync(Guid workspaceId, string platformId, string platformUserId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(false);

        /// <inheritdoc/>
        public ValueTask<ViewerLoyaltyProfile> SetPointsAsync(Guid workspaceId, string platformId, string platformUserId, long points, CancellationToken cancellationToken = default)
        {
            (Guid, string, string) key = NormalizeKey(workspaceId, platformId, platformUserId);
            ViewerLoyaltyProfile updated = this._profiles.AddOrUpdate(
                key,
                _ => new ViewerLoyaltyProfile(Guid.CreateVersion7(), workspaceId, key.Item2, key.Item3, string.Empty, string.Empty, points, 0, 0, timeProvider.GetUtcNow()),
                (_, existing) => existing with { Points = points, UpdatedAtUtc = timeProvider.GetUtcNow() });
            this._identityToProfile[key] = updated.Id;
            return ValueTask.FromResult(updated);
        }

        /// <inheritdoc/>
        public ValueTask<PointTransferResult> TryTransferPointsAsync(Guid workspaceId, string platformId, string fromPlatformUserId, string toPlatformUserId, long amount, CancellationToken cancellationToken = default) =>
            this.TryTransferPointsAsync(workspaceId, platformId, fromPlatformUserId, platformId, toPlatformUserId, amount, cancellationToken);

        /// <inheritdoc/>
        public ValueTask<PointTransferResult> TryTransferPointsAsync(Guid workspaceId, string fromPlatformId, string fromPlatformUserId, string toPlatformId, string toPlatformUserId, long amount, CancellationToken cancellationToken = default)
        {
            (Guid, string, string) fromKey = NormalizeKey(workspaceId, fromPlatformId, fromPlatformUserId);
            (Guid, string, string) toKey = NormalizeKey(workspaceId, toPlatformId, toPlatformUserId);
            if (amount <= 0L)
            {
                return ValueTask.FromResult(new PointTransferResult(false, "Transfer amount must be positive."));
            }

            if (fromKey.Equals(toKey))
            {
                return ValueTask.FromResult(new PointTransferResult(false, "Cannot transfer points to the same viewer."));
            }

            Guid? fromProfileId = this._identityToProfile.TryGetValue(fromKey, out Guid fpId) ? fpId : null;
            Guid? toProfileId = this._identityToProfile.TryGetValue(toKey, out Guid tpId) ? tpId : null;
            if (fromProfileId.HasValue && toProfileId.HasValue && fromProfileId.Value == toProfileId.Value)
            {
                return ValueTask.FromResult(new PointTransferResult(false, "Cannot transfer points between your own linked identities."));
            }

            ViewerLoyaltyProfile? fromProfile = fromProfileId.HasValue
                ? this._profiles.Values.FirstOrDefault(p => p.WorkspaceId == workspaceId && p.Id == fromProfileId.Value)
                : this._profiles.GetValueOrDefault(fromKey);
            if (fromProfile is null || fromProfile.Points < amount)
            {
                return ValueTask.FromResult(new PointTransferResult(false, "Insufficient points."));
            }

            ViewerLoyaltyProfile updatedFrom = fromProfile with { Points = fromProfile.Points - amount, UpdatedAtUtc = timeProvider.GetUtcNow() };
            this.UpdateCanonicalProfile(workspaceId, updatedFrom.Id, updatedFrom);

            ViewerLoyaltyProfile? existingTo = toProfileId.HasValue
                ? this._profiles.Values.FirstOrDefault(p => p.WorkspaceId == workspaceId && p.Id == toProfileId.Value)
                : this._profiles.GetValueOrDefault(toKey);
            ViewerLoyaltyProfile updatedTo;
            if (existingTo is null)
            {
                updatedTo = new ViewerLoyaltyProfile(Guid.CreateVersion7(), workspaceId, toKey.Item2, toKey.Item3, string.Empty, string.Empty, amount, 0, 0, timeProvider.GetUtcNow());
                this._profiles[toKey] = updatedTo;
                this._identityToProfile[toKey] = updatedTo.Id;
            }
            else
            {
                updatedTo = existingTo with { Points = existingTo.Points + amount, UpdatedAtUtc = timeProvider.GetUtcNow() };
                this.UpdateCanonicalProfile(workspaceId, updatedTo.Id, updatedTo);
            }

            return ValueTask.FromResult(new PointTransferResult(true, null, updatedFrom with { PlatformId = fromKey.Item2, PlatformUserId = fromKey.Item3 }, updatedTo with { PlatformId = toKey.Item2, PlatformUserId = toKey.Item3 }));
        }

        /// <inheritdoc/>
        public ValueTask<Guid?> ResolveProfileIdAsync(Guid workspaceId, string platformId, string platformUserId, CancellationToken cancellationToken = default)
        {
            (Guid, string, string) key = NormalizeKey(workspaceId, platformId, platformUserId);
            return ValueTask.FromResult(this._identityToProfile.TryGetValue(key, out Guid profileId) ? (Guid?)profileId : null);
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

        /// <summary>
        /// Updates all stored entries mapped to the specified canonical profile identifier.
        /// </summary>
        private void UpdateCanonicalProfile(Guid workspaceId, Guid profileId, ViewerLoyaltyProfile updated)
        {
            foreach (KeyValuePair<(Guid WorkspaceId, string PlatformId, string PlatformUserId), Guid> pair in this._identityToProfile)
            {
                if (pair.Key.WorkspaceId == workspaceId && pair.Value == profileId)
                {
                    this._profiles[pair.Key] = updated with { PlatformId = pair.Key.PlatformId, PlatformUserId = pair.Key.PlatformUserId };
                }
            }
        }

        /// <inheritdoc/>
        public ValueTask<InactivityDecayResult> ApplyInactivityDecayAsync(Guid workspaceId, DateTimeOffset inactiveBeforeUtc, LoyaltyDecayMode mode, decimal decayValue, long floorPoints, CancellationToken cancellationToken = default)
        {
            int affected = 0;
            long totalDecayed = 0L;

            foreach (KeyValuePair<(Guid WorkspaceId, string PlatformId, string PlatformUserId), ViewerLoyaltyProfile> pair in this._profiles.ToArray())
            {
                ViewerLoyaltyProfile profile = pair.Value;
                if (profile.WorkspaceId != workspaceId || profile.Points <= floorPoints)
                {
                    continue;
                }

                DateTimeOffset lastActive = profile.LastActivityAtUtc ?? profile.UpdatedAtUtc;
                if (lastActive >= inactiveBeforeUtc)
                {
                    continue;
                }

                long deduction = mode == LoyaltyDecayMode.Percentage
                    ? (long)Math.Floor(profile.Points * (Math.Clamp(decayValue, 0m, 100m) / 100m))
                    : (long)Math.Floor(decayValue);

                if (deduction <= 0L)
                {
                    continue;
                }

                long newPoints = Math.Max(floorPoints, profile.Points - deduction);
                long actualDecayed = profile.Points - newPoints;
                if (actualDecayed <= 0L)
                {
                    continue;
                }

                this._profiles[pair.Key] = profile with { Points = newPoints };
                affected++;
                totalDecayed += actualDecayed;
            }

            this.OnDecayApplied?.Invoke(totalDecayed);
            return ValueTask.FromResult(new InactivityDecayResult(affected, totalDecayed));
        }

        /// <inheritdoc/>
        public ValueTask<ViewerProfileMergeResult> MergeProfilesAsync(Guid workspaceId, string sourcePlatformId, string sourcePlatformUserId, string targetPlatformId, string targetPlatformUserId, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<ViewerDataErasureResult> DeleteViewerDataAsync(Guid workspaceId, string platformId, string platformUserId, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        /// <summary>
        /// Normalizes a viewer key to lowercase invariant.
        /// </summary>
        [SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase", Justification = "Test store normalizes keys to lowercase invariant.")]
        private static (Guid, string, string) NormalizeKey(Guid workspaceId, string platformId, string platformUserId) =>
            (workspaceId, platformId.Trim().ToLowerInvariant(), platformUserId.Trim().ToLowerInvariant());

        /// <summary>
        /// Normalizes a single string identifier to lowercase invariant.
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
        /// Stored settings keyed by workspace identifier.
        /// </summary>
        private readonly ConcurrentDictionary<Guid, WorkspaceLoyaltySettings> _settings = new();

        /// <summary>
        /// Inserts or replaces settings synchronously during test setup.
        /// </summary>
        public void UpsertDirect(WorkspaceLoyaltySettings settings) => this._settings[settings.WorkspaceId] = settings;

        /// <inheritdoc/>
        public ValueTask<WorkspaceLoyaltySettings?> GetAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._settings.GetValueOrDefault(workspaceId));

        /// <inheritdoc/>
        public ValueTask<WorkspaceLoyaltySettings> GetOrDefaultAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._settings.TryGetValue(workspaceId, out WorkspaceLoyaltySettings? s) ? s : new WorkspaceLoyaltySettings { WorkspaceId = workspaceId });

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<Guid>> GetAllEnabledWorkspaceIdsAsync(CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<Guid>>([.. this._settings.Values.Where(x => x.IsLoyaltyEnabled).Select(x => x.WorkspaceId)]);

        /// <inheritdoc/>
        public ValueTask<WorkspaceLoyaltySettings> UpsertAsync(WorkspaceLoyaltySettings settings, CancellationToken cancellationToken = default)
        {
            this._settings[settings.WorkspaceId] = settings;
            return ValueTask.FromResult(settings);
        }
    }

    /// <summary>
    /// Stub <see cref="IStreamStatusProvider"/> returning a configurable live status.
    /// </summary>
    private sealed class StubStreamStatusProvider(bool isLive) : IStreamStatusProvider
    {
        /// <inheritdoc/>
        public ValueTask<bool> IsStreamLiveAsync(Guid workspaceId, string? platformId = null, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(isLive);

        /// <inheritdoc/>
        public ValueTask<string?> GetCurrentGameCategoryAsync(Guid workspaceId, string? platformId = null, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<string?>(null);

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<string>> GetActiveStreamPlatformIdsAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<string>>(isLive ? ["twitch"] : []);
    }

    /// <summary>
    /// Delegating <see cref="TimeProvider"/> that signals when a scheduled timer has been armed.
    /// </summary>
    private sealed class TimerArmedTimeProvider(TimeProvider inner, Action onTimerArmed) : TimeProvider
    {
        /// <inheritdoc/>
        public override TimeZoneInfo LocalTimeZone => inner.LocalTimeZone;

        /// <inheritdoc/>
        public override long TimestampFrequency => inner.TimestampFrequency;

        /// <inheritdoc/>
        public override DateTimeOffset GetUtcNow() => inner.GetUtcNow();

        /// <inheritdoc/>
        public override long GetTimestamp() => inner.GetTimestamp();

        /// <inheritdoc/>
        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            ITimer innerTimer = inner.CreateTimer(callback, state, dueTime, period);
            if (dueTime != Timeout.InfiniteTimeSpan)
            {
                onTimerArmed();
            }

            return new TrackingTimer(innerTimer, onTimerArmed);
        }

        /// <summary>
        /// Delegating <see cref="ITimer"/> that signals when <see cref="Change"/> arms a finite due time.
        /// </summary>
        private sealed class TrackingTimer(ITimer innerTimer, Action onTimerArmed) : ITimer
        {
            /// <inheritdoc/>
            public bool Change(TimeSpan dueTime, TimeSpan period)
            {
                bool changed = innerTimer.Change(dueTime, period);
                if (dueTime != Timeout.InfiniteTimeSpan)
                {
                    onTimerArmed();
                }

                return changed;
            }

            /// <inheritdoc/>
            public void Dispose() => innerTimer.Dispose();

            /// <inheritdoc/>
            public ValueTask DisposeAsync() => innerTimer.DisposeAsync();
        }
    }
}
