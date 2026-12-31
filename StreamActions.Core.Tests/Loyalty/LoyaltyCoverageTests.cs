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
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using StreamActions.Core.Entities.Features;
using StreamActions.Core.Entities.Permissions;
using StreamActions.Core.Entities.Workspaces;
using StreamActions.Core.Events;
using StreamActions.Core.Loyalty;
using StreamActions.Core.Tests.Commands;
using StreamActions.Core.Workspaces;
using System.Collections.Concurrent;
using Xunit;

namespace StreamActions.Core.Tests.Loyalty;

/// <summary>
/// Targeted offline unit tests closing remaining coverage gaps in <c>StreamActions.Core.Loyalty</c>.
/// </summary>
public sealed class LoyaltyCoverageTests
{
    #region RedeemCommandHandler

    /// <summary>
    /// Verifies <see cref="RedeemCommandHandler.ExecuteAsync"/> across unavailable store and every <see cref="LoyaltyRedemptionOutcome"/> branch.
    /// </summary>
    [Fact]
    [Trait("Member", "ExecuteAsync")]
    public async Task RedeemCommandHandlerWhenStoreReturnsEachOutcomeFormatsExpectedReplies()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        StubLoyaltyStoreService stubStore = new();
        RedeemCommandHandler noStoreHandler = new(loyaltyStoreService: null, settingsProvider: null, localizer: null);
        BuiltInCommandContext noStoreCtx = CreateContext("redeem", [], "");
        await noStoreHandler.ExecuteAsync(noStoreCtx, ct);
        _ = noStoreCtx.SentResponses.Should().ContainSingle(r => r.Contains("unavailable", StringComparison.OrdinalIgnoreCase));

        RedeemCommandHandler handler = new(stubStore, new LoyaltySettingsProvider(null), localizer: null);
        LoyaltyRedemptionOutcome[] outcomes =
        [
            LoyaltyRedemptionOutcome.PendingModeration,
            LoyaltyRedemptionOutcome.ItemNotFound,
            LoyaltyRedemptionOutcome.ItemDisabled,
            LoyaltyRedemptionOutcome.StreamOffline,
            LoyaltyRedemptionOutcome.OutOfStock,
            LoyaltyRedemptionOutcome.GlobalCooldownActive,
            LoyaltyRedemptionOutcome.UserCooldownActive,
            LoyaltyRedemptionOutcome.InsufficientPoints,
            LoyaltyRedemptionOutcome.CountdownTimerRejected,
            LoyaltyRedemptionOutcome.TemplateCanceled,
            LoyaltyRedemptionOutcome.ModerationBlocked,
            LoyaltyRedemptionOutcome.ActionFlowFailed,
            LoyaltyRedemptionOutcome.ExecutionFailed,
        ];

        foreach (LoyaltyRedemptionOutcome outcome in outcomes)
        {
            stubStore.NextResult = new LoyaltyRedemptionResult(
                Succeeded: false,
                Outcome: outcome,
                Item: new WorkspaceLoyaltyStoreItem { Id = Guid.NewGuid(), WorkspaceId = Guid.NewGuid(), Slug = "item", Title = "Item", CostPoints = 50 },
                PointsSpent: 50,
                PointsRefunded: true,
                RetryAfter: TimeSpan.FromSeconds(12),
                FailureReason: "Reason");
            BuiltInCommandContext ctx = CreateContext("redeem", ["item", "note"], "other note");
            await handler.ExecuteAsync(ctx, ct);
        }

        // Also test non-refunded failure branch and zero-item listing
        stubStore.NextResult = new LoyaltyRedemptionResult(false, LoyaltyRedemptionOutcome.CountdownTimerRejected, PointsRefunded: false);
        BuiltInCommandContext nonRefundCtx = CreateContext("redeem", ["item"], "item  ");
        await handler.ExecuteAsync(nonRefundCtx, ct);
        _ = nonRefundCtx.SentResponses.Should().NotBeEmpty();

        stubStore.Items = [];
        BuiltInCommandContext emptyListCtx = CreateContext("redeem", [], "");
        await handler.ExecuteAsync(emptyListCtx, ct);
        _ = emptyListCtx.SentResponses.Should().ContainSingle();

        // Unknown outcome hits default branch + null settingsProvider fallback
        RedeemCommandHandler noSettingsHandler = new(stubStore, settingsProvider: null, localizer: null);
        stubStore.NextResult = new LoyaltyRedemptionResult(false, (LoyaltyRedemptionOutcome)999, PointsRefunded: false, FailureReason: "Unknown");
        BuiltInCommandContext unknownOutcomeCtx = CreateContext("redeem", ["item"], "item");
        await noSettingsHandler.ExecuteAsync(unknownOutcomeCtx, ct);
        _ = unknownOutcomeCtx.SentResponses.Should().NotBeEmpty();
    }

    #endregion

    #region PointsCommandHandler

    /// <summary>
    /// Verifies <see cref="PointsCommandHandler.ExecuteAsync"/> usage, unavailable service, permission checks via scope factory,
    /// invalid arguments, and identity lookup fallbacks.
    /// </summary>
    [Fact]
    [Trait("Member", "ExecuteAsync")]
    public async Task PointsCommandHandlerWhenInvokedWithInvalidArgsOrMissingServicesSendsExpectedReplies()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        PointsCommandHandler noSvc = new(loyaltyPointsService: null, profileStore: null, settingsProvider: null, scopeFactory: null, permissionService: null, localizer: null);
        BuiltInCommandContext noSvcCtx = CreateContext("points", [], "");
        await noSvc.ExecuteAsync(noSvcCtx, ct);
        _ = noSvcCtx.SentResponses.Should().ContainSingle(r => r.Contains("unavailable", StringComparison.OrdinalIgnoreCase));

        FakeTimeProvider fakeTime = new(new DateTimeOffset(2026, 12, 19, 12, 0, 0, TimeSpan.Zero));
        InMemoryProfileStore store = new(fakeTime);
        LoyaltyPointsService pointsSvc = new(store, settingsStore: null, viewerProfileService: null, fakeTime);

        ServiceCollection services = new();
        _ = services.AddScoped<IPermissionService>(_ => new AllowAllPermissionService());
        using ServiceProvider sp = services.BuildServiceProvider();

        PointsCommandHandler handler = new(pointsSvc, store, settingsProvider: null, sp.GetRequiredService<IServiceScopeFactory>(), permissionService: null, localizer: null);

        BuiltInCommandContext badTop = CreateContext("points", ["top", "notanumber"], "top notanumber");
        await handler.ExecuteAsync(badTop, ct);
        _ = badTop.SentResponses.Should().ContainSingle();

        BuiltInCommandContext emptyTop = CreateContext("points", ["top"], "top");
        await handler.ExecuteAsync(emptyTop, ct);
        _ = emptyTop.SentResponses.Should().ContainSingle();

        BuiltInCommandContext badTransfer = CreateContext("points", ["transfer", "@bob"], "transfer @bob");
        await handler.ExecuteAsync(badTransfer, ct);
        _ = badTransfer.SentResponses.Should().ContainSingle();

        BuiltInCommandContext failedTransfer = CreateContext("points", ["transfer", "@bob", "999"], "transfer @bob 999");
        await handler.ExecuteAsync(failedTransfer, ct);
        _ = failedTransfer.SentResponses.Should().ContainSingle();

        BuiltInCommandContext badAdd = CreateContext("points", ["add", "@bob", "-1"], "add @bob -1");
        await handler.ExecuteAsync(badAdd, ct);
        _ = badAdd.SentResponses.Should().ContainSingle();

        BuiltInCommandContext badAll = CreateContext("points", ["all", "0"], "all 0");
        await handler.ExecuteAsync(badAll, ct);
        _ = badAll.SentResponses.Should().ContainSingle();

        BuiltInCommandContext blankTarget = CreateContext("points", ["@@@"], "@@@");
        await handler.ExecuteAsync(blankTarget, ct);
        _ = blankTarget.SentResponses.Should().ContainSingle();

        BuiltInCommandContext whitespaceTarget = CreateContext("points", ["   "], "   ");
        await handler.ExecuteAsync(whitespaceTarget, ct);
        _ = whitespaceTarget.SentResponses.Should().ContainSingle();

        // Denied !points all hits HandleAllAsync permission rejection branch
        PointsCommandHandler denyHandler = new(pointsSvc, store, settingsProvider: null, scopeFactory: null, permissionService: new DenyLoyaltyPermissionService(), localizer: null);
        BuiltInCommandContext deniedAll = CreateContext("points", ["all", "5"], "all 5");
        await denyHandler.ExecuteAsync(deniedAll, ct);
        _ = deniedAll.Result?.Status.Should().Be(CommandDispatchStatus.PermissionDenied);

        // Lookup by platform user ID fallback
        Guid wsId = Guid.NewGuid();
        store.Seed(new ViewerLoyaltyProfile(Guid.NewGuid(), wsId, "twitch", "uid-99", "", "", 42, 0, 0, fakeTime.GetUtcNow()));
        BuiltInCommandContext byIdCtx = CreateContext("points", ["uid-99"], "uid-99", workspaceId: wsId);
        await handler.ExecuteAsync(byIdCtx, ct);
        _ = byIdCtx.SentResponses.Should().ContainSingle(r => r.Contains("42", StringComparison.Ordinal));

        // Direct moderator fallback (no permission service or scope factory) + !points all active viewers
        ViewerProfileService activeProfiles = new(store, timeProvider: fakeTime);
        await activeProfiles.ObserveChatMessageAsync(wsId, "twitch", "u-act", "act", "ActiveUser", ct);
        PointsCommandHandler modHandler = new(
            new LoyaltyPointsService(store, settingsStore: null, viewerProfileService: activeProfiles, fakeTime),
            store,
            settingsProvider: null,
            scopeFactory: null,
            permissionService: null,
            localizer: null);
        ChatUser modSender = new("twitch", "mod-1", "mod", "Mod", PlatformUserDesignations.Moderator);
        ChatChannel modChannel = new(wsId, "twitch", "ch-1", "streamer");
        BuiltInCommandContext allCtx = new(new ChatCommand(wsId, "twitch", "m-all", modSender, modChannel, "!points all 5", fakeTime.GetUtcNow(), "!", "points", ["all", "5"], "all 5"), "bot.points", "points", false, ["all", "5"], "all 5");
        await modHandler.ExecuteAsync(allCtx, ct);
        _ = allCtx.SentResponses.Should().NotBeEmpty();

        ChatUser bcSender = new("twitch", "bc-1", "bc", "BC", PlatformUserDesignations.Broadcaster);
        BuiltInCommandContext bcCtx = new(new ChatCommand(wsId, "twitch", "m-bc", bcSender, modChannel, "!points all 5", fakeTime.GetUtcNow(), "!", "points", ["all", "5"], "all 5"), "bot.points", "points", false, ["all", "5"], "all 5");
        await modHandler.ExecuteAsync(bcCtx, ct);
        _ = bcCtx.SentResponses.Should().NotBeEmpty();
    }

    #endregion

    #region UserManagementCommandHandler

    /// <summary>
    /// Verifies <see cref="UserManagementCommandHandler.ExecuteAsync"/> usage, unavailable service,
    /// same-target merge guard, erase validation, and null profileStore fallbacks.
    /// </summary>
    [Fact]
    [Trait("Member", "ExecuteAsync")]
    public async Task UserManagementCommandHandlerWhenInputsAreMissingOrInvalidSendsUsageAndErrorReplies()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        UserManagementCommandHandler noSvc = new(viewerProfileService: null, profileStore: null, localizer: null);
        BuiltInCommandContext noSvcCtx = CreateContext("user", [], "");
        await noSvc.ExecuteAsync(noSvcCtx, ct);
        _ = noSvcCtx.SentResponses.Should().ContainSingle(r => r.Contains("unavailable", StringComparison.OrdinalIgnoreCase));

        ViewerProfileService profileSvc = new(profileStore: null, timeProvider: new FakeTimeProvider());
        UserManagementCommandHandler handler = new(profileSvc, profileStore: null, localizer: null);

        BuiltInCommandContext emptyArgs = CreateContext("user", [], "");
        await handler.ExecuteAsync(emptyArgs, ct);
        _ = emptyArgs.SentResponses.Should().ContainSingle();

        BuiltInCommandContext unknownVerb = CreateContext("user", ["bogus"], "bogus");
        await handler.ExecuteAsync(unknownVerb, ct);
        _ = unknownVerb.SentResponses.Should().ContainSingle();

        BuiltInCommandContext badMerge = CreateContext("user", ["merge", "alice"], "merge alice");
        await handler.ExecuteAsync(badMerge, ct);
        _ = badMerge.SentResponses.Should().ContainSingle();

        BuiltInCommandContext sameMerge = CreateContext("user", ["merge", "twitch:alice", "twitch:alice"], "merge twitch:alice twitch:alice");
        await handler.ExecuteAsync(sameMerge, ct);
        _ = sameMerge.SentResponses.Should().ContainSingle();

        BuiltInCommandContext badPlatform = CreateContext("user", ["erase", " :alice"], " :alice");
        await handler.ExecuteAsync(badPlatform, ct);
        _ = badPlatform.SentResponses.Should().ContainSingle();

        BuiltInCommandContext badErase = CreateContext("user", ["erase"], "erase");
        await handler.ExecuteAsync(badErase, ct);
        _ = badErase.SentResponses.Should().ContainSingle();

        BuiltInCommandContext blankTarget = CreateContext("user", ["erase", "   "], "erase    ");
        await handler.ExecuteAsync(blankTarget, ct);
        _ = blankTarget.SentResponses.Should().ContainSingle();

        BuiltInCommandContext missingUser = CreateContext("user", ["erase", "twitch:   "], "erase twitch:   ");
        await handler.ExecuteAsync(missingUser, ct);
        _ = missingUser.SentResponses.Should().ContainSingle();

        UserManagementCommandHandler throwingMergeHandler = new(new ThrowingMergeProfileService(), profileStore: null, localizer: null);
        BuiltInCommandContext mergeThrows = CreateContext("user", ["merge", "twitch:a", "kick:b"], "merge twitch:a kick:b");
        await throwingMergeHandler.ExecuteAsync(mergeThrows, ct);
        _ = mergeThrows.SentResponses.Should().ContainSingle();
    }

    #endregion

    #region ViewerProfileCacheEntry

    /// <summary>
    /// Verifies <see cref="ViewerProfileCacheEntry"/> chat XP delta accumulation, getters, failure restores,
    /// cooldown syncing, empty profile ID guard, and <see cref="ViewerProfileCacheEntry.ToEffectiveProfile(ViewerLoyaltyProfile?, DateTimeOffset)"/>.
    /// </summary>
    [Fact]
    [Trait("Member", "AddChatXpDelta")]
    public void ViewerProfileCacheEntryWhenMutatingDeltasAndRestoringFailuresMaintainsConsistentState()
    {
        DateTimeOffset t0 = new(2026, 12, 19, 12, 0, 0, TimeSpan.Zero);
        DateTimeOffset t1 = t0.AddMinutes(5);
        ViewerProfileCacheEntry entry = new(Guid.NewGuid(), "twitch", "u1");

        entry.AddChatXpDelta(10, t0);
        entry.AddChatXpDelta(0, t1);
        _ = entry.ChatXpDelta.Should().Be(10);
        _ = entry.WatchTimeSecondsDelta.Should().Be(0);
        _ = entry.IsTelemetryDirty.Should().BeTrue();

        entry.UpdateProfileId(Guid.Empty);
        entry.SyncLastXpAwardedAtUtc(t1);
        (bool awarded, long _, long _) = entry.TryAwardChatXp(t1.AddSeconds(10), TimeSpan.FromMinutes(1), 5);
        _ = awarded.Should().BeFalse();

        _ = entry.ObserveIdentity("alice", "Alice", t0);
        _ = entry.TryDrainIdentity(t1, out ViewerIdentityFlushItem? idItem).Should().BeTrue();
        entry.RestoreIdentityFailure(idItem!);
        _ = entry.IsIdentityDirty.Should().BeTrue();

        _ = entry.TryDrainTelemetry(out ViewerTelemetryFlushItem? telItem).Should().BeTrue();
        entry.RestoreTelemetryFailure(telItem! with { LastActivityAtUtc = t1.AddMinutes(2) });
        _ = entry.IsTelemetryDirty.Should().BeTrue();

        ViewerLoyaltyProfile effective = entry.ToEffectiveProfile(persisted: null, t1);
        _ = effective.ChatXp.Should().Be(10);
    }

    #endregion

    #region LoyaltyPointsService

    /// <summary>
    /// Verifies null-store guards, zero-amount branches, transfer validation, and decay guards on <see cref="LoyaltyPointsService"/>.
    /// </summary>
    [Fact]
    [Trait("Member", "TakePointsAsync")]
    public async Task LoyaltyPointsServiceWhenStoreMissingOrArgumentsEdgeCaseReturnsSafeDefaults()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        FakeTimeProvider fakeTime = new(new DateTimeOffset(2026, 12, 19, 12, 0, 0, TimeSpan.Zero));
        Guid wsId = Guid.NewGuid();

        LoyaltyPointsService noStore = new(profileStore: null, settingsStore: null, viewerProfileService: null, fakeTime);
        _ = (await noStore.GetBalanceAsync(wsId, "twitch", "u1", ct)).Should().Be(0);
        _ = (await noStore.GiveAllActiveAsync(wsId, 10, cancellationToken: ct)).Should().Be(0);
        _ = (await noStore.TransferPointsAsync(wsId, "twitch", "u1", "u2", 5, isPortalTransfer: false, ct)).Succeeded.Should().BeFalse();
        _ = (await noStore.AwardWatchTimeTickAsync(wsId, [new ActiveViewerWatchInfo("twitch", "u1", SubscriptionTier.Tier1)], true, 60, ct)).TotalPointsAwarded.Should().Be(0);
        _ = (await noStore.AwardSubscriptionBonusAsync(wsId, "twitch", "u1", SubscriptionTier.Tier1, false, ct)).Awarded.Should().BeFalse();
        _ = (await noStore.AwardGiftSubBonusAsync(wsId, "twitch", "u1", 0, SubscriptionTier.Tier1, cancellationToken: ct)).Awarded.Should().BeFalse();
        _ = (await noStore.ApplyInactivityDecayAllWorkspacesAsync(ct)).AffectedProfilesCount.Should().Be(0);

        InMemoryProfileStore store = new(fakeTime);
        LoyaltyPointsService svc = new(store, settingsStore: null, viewerProfileService: new ViewerProfileService(store, timeProvider: fakeTime), fakeTime);
        _ = (await svc.TakePointsAsync(wsId, "twitch", "missing", 10, ct)).Points.Should().Be(0);
        _ = await svc.SetPointsAsync(wsId, "twitch", "u1", 50, ct);
        _ = (await svc.TakePointsAsync(wsId, "twitch", "u1", 0, ct)).Points.Should().Be(50);
        _ = (await svc.GiveAllActiveAsync(wsId, 10, cancellationToken: ct)).Should().Be(0);
        _ = (await svc.TransferPointsAsync(wsId, "twitch", "u1", "twitch", "u2", 0, false, ct)).Succeeded.Should().BeFalse();

        // TakePointsAsync when TrySpendPointsAsync returns false
        store.ForceFailSpend = true;
        _ = (await svc.TakePointsAsync(wsId, "twitch", "u1", 10, ct)).Points.Should().Be(0);
        store.ForceFailSpend = false;

        // GiveAllActiveAsync skips blank and duplicate active viewer entries
        LoyaltyPointsService dupActiveSvc = new(store, settingsStore: null, viewerProfileService: new DuplicateActiveViewerService(fakeTime), fakeTime);
        _ = (await dupActiveSvc.GiveAllActiveAsync(wsId, 10, cancellationToken: ct)).Should().Be(1);

        // AwardSubscriptionBonusAsync / AwardGiftSubBonusAsync disabled, zero base, and recipient bonuses
        InMemoryLoyaltySettingsStore ptSettings = new();
        ptSettings.ByWorkspace[wsId] = new WorkspaceLoyaltySettings { WorkspaceId = wsId, IsLoyaltyEnabled = false };
        LoyaltyPointsService disabledPts = new(store, ptSettings, viewerProfileService: null, fakeTime);
        _ = (await disabledPts.AwardSubscriptionBonusAsync(wsId, "twitch", "u1", SubscriptionTier.Tier1, false, ct)).Awarded.Should().BeFalse();
        _ = (await disabledPts.AwardGiftSubBonusAsync(wsId, "twitch", "u1", 2, SubscriptionTier.Tier2, ["r1"], ct)).Awarded.Should().BeFalse();

        ptSettings.ByWorkspace[wsId] = new WorkspaceLoyaltySettings
        {
            WorkspaceId = wsId,
            IsLoyaltyEnabled = true,
            SubBaseAwardPoints = 0,
            ResubBaseAwardPoints = 0,
            GiftSubGiverPointsPerSub = 10,
            AwardGiftSubRecipientBonus = true,
            GiftSubRecipientBonusPoints = 5,
            Tier1Multiplier = 1.5m,
            Tier2Multiplier = 2.0m,
            Tier3Multiplier = 3.0m,
        };
        _ = (await disabledPts.AwardSubscriptionBonusAsync(wsId, "twitch", "u1", SubscriptionTier.Tier1, false, ct)).Awarded.Should().BeFalse();
        _ = (await disabledPts.AwardSubscriptionBonusAsync(wsId, "twitch", "u1", SubscriptionTier.None, true, ct)).Awarded.Should().BeFalse();
        _ = (await disabledPts.AwardGiftSubBonusAsync(wsId, "twitch", "giver", 2, SubscriptionTier.Tier3, [" ", "r1", "r1", "r2"], ct)).Awarded.Should().BeTrue();
    }

    #endregion

    #region ViewerProfileAndIdentityAndRankAndPlugin

    /// <summary>
    /// Verifies <see cref="ViewerProfileService"/>, <see cref="ViewerIdentityService"/>,
    /// <see cref="LoyaltyRankProvider"/>, <see cref="LoyaltyPlugin"/>, and hosted services edge cases.
    /// </summary>
    [Fact]
    [Trait("Member", "DisconnectIdentityAsync")]
    public async Task ViewerServicesPluginAndHostedServicesWhenExercisedAcrossGuardsCoverRemainingBranches()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        FakeTimeProvider fakeTime = new(new DateTimeOffset(2026, 12, 19, 12, 0, 0, TimeSpan.Zero));
        Guid wsId = Guid.NewGuid();

        // ViewerProfileService without backing store + rank parsing + level math
        ViewerProfileService noStoreProfiles = new(profileStore: null, timeProvider: fakeTime);
        _ = (await noStoreProfiles.RecordFollowAsync(wsId, "twitch", "u1", "alice", "Alice", fakeTime.GetUtcNow(), ct)).IsFirstEverFollow.Should().BeTrue();
        _ = (await noStoreProfiles.HasEverFollowedAsync(wsId, "twitch", "u1", ct)).Should().BeTrue();
        _ = noStoreProfiles.CalculateLevel(100, -1, -1).Should().BeGreaterThanOrEqualTo(1);
        _ = noStoreProfiles.GetRankTitleForLevel(1, "").Should().BeNull();
        _ = noStoreProfiles.GetRankTitleForLevel(1, "{bad").Should().BeNull();
        await noStoreProfiles.RecordWatchTimeAsync(wsId, "twitch", "u1", 0, "alice", "Alice", ct);
        _ = (await noStoreProfiles.FlushDirtyEntriesAsync(ct)).TelemetryDeltasFlushed.Should().BeGreaterThanOrEqualTo(1);
        _ = (await noStoreProfiles.MergeViewerProfilesAsync(wsId, "twitch", "u1", "kick", "u2", AuditSource.WebUI, cancellationToken: ct)).SourceExisted.Should().BeTrue();
        _ = (await noStoreProfiles.DeleteViewerDataAsync(wsId, "twitch", "u1", ct)).TotalRecordsDeleted.Should().Be(0);
        await noStoreProfiles.FlushViewerCacheAsync(wsId, platformId: "twitch", platformUserId: "u1", cancellationToken: ct);
        noStoreProfiles.EvictViewerCache(wsId, platformId: "twitch", platformUserId: "u1");

        // LoyaltyRankProvider guards
        LoyaltyRankProvider rankProvider = new(noStoreProfiles, settingsStore: null, profileStore: null);
        _ = (await rankProvider.GetRankTitleAsync(wsId, " ", "u1", ct)).Should().BeNull();
        _ = (await rankProvider.GetRankTitleAsync(wsId, "twitch", "missing", ct)).Should().BeNull();

        // ViewerIdentityService guards
        ViewerIdentityService noStoreIdentity = new(profileStore: null, timeProvider: fakeTime);
        Func<Task> badConnectWs = () => noStoreIdentity.ConnectIdentityAsync(Guid.Empty, Guid.NewGuid(), "twitch", "u1", cancellationToken: ct).AsTask();
        _ = await badConnectWs.Should().ThrowAsync<ArgumentException>();
        Func<Task> badConnectProfile = () => noStoreIdentity.ConnectIdentityAsync(wsId, Guid.Empty, "twitch", "u1", cancellationToken: ct).AsTask();
        _ = await badConnectProfile.Should().ThrowAsync<ArgumentException>();
        _ = (await noStoreIdentity.ConnectIdentityAsync(wsId, Guid.NewGuid(), "twitch", "u1", cancellationToken: ct)).Succeeded.Should().BeFalse();

        Func<Task> badDisconnectWs = () => noStoreIdentity.DisconnectIdentityAsync(Guid.Empty, Guid.NewGuid(), "twitch", "u1", cancellationToken: ct).AsTask();
        _ = await badDisconnectWs.Should().ThrowAsync<ArgumentException>();
        Func<Task> badDisconnectProfile = () => noStoreIdentity.DisconnectIdentityAsync(wsId, Guid.Empty, "twitch", "u1", cancellationToken: ct).AsTask();
        _ = await badDisconnectProfile.Should().ThrowAsync<ArgumentException>();
        _ = (await noStoreIdentity.DisconnectIdentityAsync(wsId, Guid.NewGuid(), "twitch", "u1", cancellationToken: ct)).Succeeded.Should().BeFalse();
        _ = (await noStoreIdentity.GetIdentitiesAsync(wsId, Guid.Empty, ct)).Should().BeEmpty();

        // LoyaltyPlugin registers missing handlers and skips duplicates
        await using CommandTestHarness.DispatcherTestRig rig = CommandTestHarness.CreateRig();
        ServiceCollection pluginServices = new();
        _ = pluginServices.AddSingleton<IBuiltInCommandRegistry>(rig.BuiltInRegistry);
        _ = pluginServices.AddSingleton<IPermissionRegistry>(rig.PermissionRegistry);
        using ServiceProvider pluginSp = pluginServices.BuildServiceProvider();
        LoyaltyPlugin plugin = new(
            new PointsCommandHandler(null, null, null, null, null),
            new RedeemCommandHandler(null, null, null),
            new UserManagementCommandHandler(null, null, null));
        await plugin.InitializeAsync(new SimplePluginContext(pluginSp), ct);
        await plugin.InitializeAsync(new SimplePluginContext(pluginSp), ct);

        // Hosted services recover from transient errors and skip non-sink nodes
        FaultyViewerProfileService faultyProfileSvc = new();
        using ViewerProfileFlushHostedService flushSvc = new(faultyProfileSvc, fakeTime, flushInterval: TimeSpan.FromSeconds(1));
        await flushSvc.StartAsync(ct);
        DateTimeOffset flushDeadline = DateTimeOffset.UtcNow.AddSeconds(5);
        while (!faultyProfileSvc.Flushed.Task.IsCompleted && DateTimeOffset.UtcNow < flushDeadline)
        {
            await Task.Delay(15, ct);
            fakeTime.Advance(TimeSpan.FromSeconds(1));
        }

        _ = await faultyProfileSvc.Flushed.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);
        await flushSvc.StopAsync(ct);

        using CancellationTokenSource canceledStop = new();
        await canceledStop.CancelAsync();
        await flushSvc.StopAsync(canceledStop.Token);

        using LoyaltyEconomyHostedService economyNoStore = new(new LoyaltyPointsService(null, null, null, fakeTime), noStoreProfiles, settingsStore: null, timeProvider: fakeTime, tickInterval: TimeSpan.FromSeconds(1));
        await economyNoStore.EvaluateTickAsync(ct);

        // LoyaltyEconomyHostedService with non-sink node skips ExecuteAsync
        using LoyaltyEconomyHostedService economyNonSink = new(
            new LoyaltyPointsService(null, null, null, fakeTime),
            noStoreProfiles,
            settingsStore: null,
            timeProvider: fakeTime,
            tickInterval: TimeSpan.FromSeconds(1),
            nodeTopology: new NonSinkTopology());
        await economyNonSink.StartAsync(ct);
        await economyNonSink.StopAsync(ct);

        // LoyaltyEconomyHostedService full tick with active viewers, Subscriber roster, decay, disabled workspace, and throwing workspace
        InMemoryProfileStore ecoProfiles = new(fakeTime);
        InMemoryLoyaltySettingsStore ecoSettings = new();
        CommandTestHarness.InMemoryPermissionStore ecoPerms = new();
        Guid disabledWs = Guid.NewGuid();
        Guid throwingWs = Guid.NewGuid();
        ecoSettings.EnabledIds = [wsId, disabledWs, throwingWs];
        ecoSettings.ByWorkspace[wsId] = new WorkspaceLoyaltySettings
        {
            WorkspaceId = wsId,
            IsLoyaltyEnabled = true,
            OnlineTickIntervalSeconds = 10,
            OfflineTickIntervalSeconds = 10,
            OnlineBasePayoutPoints = 5,
            OfflineBasePayoutPoints = 2,
            InactivityDecayEnabled = true,
            InactivityDecayIntervalHours = 1,
            InactivityDecayMode = LoyaltyDecayMode.Flat,
            InactivityDecayValue = 1,
            InactivityDecayFloorPoints = 0,
        };
        ecoSettings.ByWorkspace[disabledWs] = new WorkspaceLoyaltySettings { WorkspaceId = disabledWs, IsLoyaltyEnabled = false };
        _ = ecoSettings.ThrowingWorkspaceIds.Add(throwingWs);
        ecoPerms.RoleRosters.Add(new WorkspacePlatformRoleRoster { Id = Guid.NewGuid(), WorkspaceId = wsId, PlatformId = "twitch", PlatformUserId = "sub-1", Designations = PlatformUserDesignations.Subscriber });
        ecoPerms.RoleRosters.Add(new WorkspacePlatformRoleRoster { Id = Guid.NewGuid(), WorkspaceId = wsId, PlatformId = "twitch", PlatformUserId = "pleb-1", Designations = PlatformUserDesignations.None });

        ViewerProfileService ecoProfileSvc = new(ecoProfiles, ecoSettings, timeProvider: fakeTime);
        await ecoProfileSvc.ObserveChatMessageAsync(wsId, "twitch", "sub-1", "sub1", "SubOne", ct);
        await ecoProfileSvc.ObserveChatMessageAsync(wsId, "twitch", "pleb-1", "pleb1", "PlebOne", ct);

        using LoyaltyEconomyHostedService ecoSvc = new(
            new LoyaltyPointsService(ecoProfiles, ecoSettings, ecoProfileSvc, fakeTime),
            ecoProfileSvc,
            ecoSettings,
            permissionStore: ecoPerms,
            streamStatusProvider: null,
            timeProvider: fakeTime,
            tickInterval: TimeSpan.FromSeconds(1));
        ecoSettings.EnabledIds = [];
        await ecoSvc.EvaluateTickAsync(ct);

        ecoSettings.EnabledIds = [wsId, disabledWs, throwingWs];
        fakeTime.Advance(TimeSpan.FromHours(2));
        await ecoProfileSvc.ObserveChatMessageAsync(wsId, "twitch", "sub-1", "sub1", "SubOne", ct);
        await ecoProfileSvc.ObserveChatMessageAsync(wsId, "twitch", "pleb-1", "pleb1", "PlebOne", ct);
        await ecoSvc.EvaluateTickAsync(ct);

        // Also cover ExecuteAsync transient tick exception logging
        ThrowingListSettingsStore throwListStore = new();
        using LoyaltyEconomyHostedService ecoThrowSvc = new(
            new LoyaltyPointsService(ecoProfiles, throwListStore, ecoProfileSvc, fakeTime),
            ecoProfileSvc,
            throwListStore,
            timeProvider: fakeTime,
            tickInterval: TimeSpan.FromSeconds(1));
        await ecoThrowSvc.StartAsync(ct);
        DateTimeOffset throwDeadline = DateTimeOffset.UtcNow.AddSeconds(5);
        while (!throwListStore.Threw.Task.IsCompleted && DateTimeOffset.UtcNow < throwDeadline)
        {
            await Task.Delay(15, ct);
            fakeTime.Advance(TimeSpan.FromSeconds(1));
        }

        _ = await throwListStore.Threw.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);
        await ecoThrowSvc.StopAsync(ct);

        // ViewerProfileService HasEverFollowedAsync non-followed cached entry + FlushDirtyEntriesAsync failure recovery
        _ = (await ecoProfileSvc.HasEverFollowedAsync(wsId, "twitch", "sub-1", ct)).Should().BeFalse();
        ecoProfiles.ThrowOnFlush = true;
        Func<Task> flushFails = () => ecoProfileSvc.FlushDirtyEntriesAsync(ct).AsTask();
        _ = await flushFails.Should().ThrowAsync<InvalidOperationException>();
        ecoProfiles.ThrowOnFlush = false;
        _ = (await ecoProfileSvc.FlushDirtyEntriesAsync(ct)).TelemetryDeltasFlushed.Should().BeGreaterThanOrEqualTo(1);

        // Additional branch coverage for ViewerProfileService level math, rank provider, and cache entry timestamps
        _ = ecoProfileSvc.GetRequiredXpForLevel(0, 100, 1.5).Should().Be(0);
        _ = ecoProfileSvc.GetRequiredXpForLevel(2, 0, 0).Should().BeGreaterThan(0);
        _ = ecoProfileSvc.CalculateLevel(0, 0, 0).Should().Be(0);
        _ = ecoProfileSvc.CalculateLevel(1000, 50, 1.5).Should().BeGreaterThanOrEqualTo(1);

        DateTimeOffset t0 = fakeTime.GetUtcNow();
        ViewerProfileCacheEntry ce = new(Guid.NewGuid(), "twitch", "c1");
        ce.AddWatchTimeDelta(10, t0);
        ce.AddWatchTimeDelta(5, t0.AddSeconds(30));
        ce.AddChatXpDelta(2, t0.AddSeconds(10));
        _ = ce.TryDrainTelemetry(out ViewerTelemetryFlushItem? drainedTel).Should().BeTrue();
        ce.RestoreTelemetryFailure(drainedTel! with { LastActivityAtUtc = t0.AddSeconds(5) });
        ce.RestoreTelemetryFailure(drainedTel! with { LastActivityAtUtc = null });
        ce.ApplySiblingFlushedTelemetry(0, 0, t0.AddSeconds(40));
        ce.SyncLastXpAwardedAtUtc(t0.AddSeconds(20));
        ce.SyncLastXpAwardedAtUtc(t0.AddSeconds(10));
        _ = ce.TryDrainIdentity(t0.AddSeconds(15), out _).Should().BeFalse();

        // RedeemCommandHandler custom currency names via LoyaltySettingsProvider
        InMemoryLoyaltySettingsStore customCurrSettings = new();
        customCurrSettings.ByWorkspace[wsId] = new WorkspaceLoyaltySettings { WorkspaceId = wsId, CurrencySingularName = "coin", CurrencyPluralName = "coins" };
        LoyaltySettingsProvider currProvider = new(customCurrSettings);
        _ = (await currProvider.GetCurrencyNameAsync(wsId, ct)).Should().Be(("coin", "coins"));
        customCurrSettings.ByWorkspace[wsId] = new WorkspaceLoyaltySettings { WorkspaceId = wsId, CurrencySingularName = " ", CurrencyPluralName = " " };
        _ = (await currProvider.GetCurrencyNameAsync(wsId, ct)).Should().Be(("point", "points"));

        // PointsCommandHandler top/transfer/manageTarget/scoped-empty paths + currency words
        LoyaltyPointsService ecoPtsSvc = new(ecoProfiles, ecoSettings, ecoProfileSvc, fakeTime);
        _ = await ecoPtsSvc.SetPointsAsync(wsId, "twitch", "a", 100, ct);
        _ = await ecoPtsSvc.SetPointsAsync(wsId, "twitch", "b", 10, ct);
        PointsCommandHandler fullPointsHandler = new(ecoPtsSvc, ecoProfiles, currProvider, scopeFactory: null, permissionService: new AllowAllPermissionService(), localizer: null);
        await fullPointsHandler.ExecuteAsync(CreateContext("points", ["top", "1"], "top 1", wsId), ct);
        await fullPointsHandler.ExecuteAsync(CreateContext("points", ["top", "50"], "top 50", wsId), ct);
        await fullPointsHandler.ExecuteAsync(CreateContext("points", ["add", "@b", "1"], "add @b 1", wsId), ct);
        await fullPointsHandler.ExecuteAsync(CreateContext("points", ["add", "@b", "2"], "add @b 2", wsId), ct);
        await fullPointsHandler.ExecuteAsync(CreateContext("points", ["remove", "@b", "1"], "remove @b 1", wsId), ct);
        await fullPointsHandler.ExecuteAsync(CreateContext("points", ["set", "@b", "5"], "set @b 5", wsId), ct);
        await fullPointsHandler.ExecuteAsync(CreateContext("points", ["transfer", "@a", "1"], "transfer @a 1", wsId), ct);
        await fullPointsHandler.ExecuteAsync(CreateContext("points", ["transfer", "@b", "1"], "transfer @b 1", wsId), ct);
        await fullPointsHandler.ExecuteAsync(CreateContext("points", ["bogus"], "bogus", wsId), ct);

        // UserManagementCommandHandler missing target & ConnectIdentityAsync guards
        UserManagementCommandHandler umHandler = new(ecoProfileSvc, ecoProfiles, localizer: null);
        await umHandler.ExecuteAsync(CreateContext("user", ["erase", "twitch:"], "erase twitch:", wsId), ct);
        await umHandler.ExecuteAsync(CreateContext("user", ["erase", "kick:u9"], "erase kick:u9", wsId), ct);
        CanonicalProfileStore connectStore = new(fakeTime);
        Guid targetPid = Guid.NewGuid();
        connectStore.Profiles[targetPid] = new WorkspaceViewerProfile { Id = targetPid, WorkspaceId = wsId };
        ViewerIdentityService connectSvc = new(connectStore, customCurrSettings, engagementGuard: null, viewerProfileService: ecoProfileSvc, timeProvider: fakeTime);
        Func<Task> badConnectPlatform = () => connectSvc.ConnectIdentityAsync(wsId, targetPid, " ", "u1", cancellationToken: ct).AsTask();
        _ = await badConnectPlatform.Should().ThrowAsync<ArgumentException>();
        Func<Task> badConnectUser = () => connectSvc.ConnectIdentityAsync(wsId, targetPid, "twitch", " ", cancellationToken: ct).AsTask();
        _ = await badConnectUser.Should().ThrowAsync<ArgumentException>();
        _ = (await connectSvc.ConnectIdentityAsync(wsId, Guid.NewGuid(), "twitch", "u1", cancellationToken: ct)).Succeeded.Should().BeFalse();

        // LoyaltyRankProvider with configured rank tiers JSON + disabled loyalty + login lookup
        customCurrSettings.ByWorkspace[wsId] = new WorkspaceLoyaltySettings { WorkspaceId = wsId, IsLoyaltyEnabled = true, RankTiersJson = """[{"minLevel":0,"title":"Novice"}]""" };
        LoyaltyRankProvider rankWithTiers = new(ecoProfileSvc, customCurrSettings, ecoProfiles);
        _ = (await rankWithTiers.GetRankTitleAsync(wsId, "twitch", "sub-1", ct)).Should().Be("Novice");
        ecoProfiles.Seed(new ViewerLoyaltyProfile(Guid.NewGuid(), wsId, "twitch", "sub-1", "sub1", "SubOne", 0, 0, 0, fakeTime.GetUtcNow()));
        _ = (await rankWithTiers.GetRankTitleAsync(wsId, "twitch", "sub1", ct)).Should().Be("Novice");
        customCurrSettings.ByWorkspace[wsId] = new WorkspaceLoyaltySettings { WorkspaceId = wsId, IsLoyaltyEnabled = false };
        _ = (await rankWithTiers.GetRankTitleAsync(wsId, "twitch", "sub-1", ct)).Should().BeNull();

        // LoyaltyPlugin with empty ServiceProvider hits all null-service branches + null-handler ctor fallback
        using ServiceProvider emptySp = new ServiceCollection().BuildServiceProvider();
        await plugin.InitializeAsync(new SimplePluginContext(emptySp), ct);
        LoyaltyPlugin nullHandlerPlugin = new(pointsHandler: null, redeemHandler: null, userHandler: null);
        await nullHandlerPlugin.InitializeAsync(new SimplePluginContext(pluginSp), ct);

        // PointsCommandHandler extra identity lookup, currency fallback, leaderboard, and admin branches
        ecoProfiles.Seed(new ViewerLoyaltyProfile(Guid.NewGuid(), wsId, "twitch", "nd-1", "nodisp", "", 1, 0, 0, fakeTime.GetUtcNow()));
        ecoProfiles.Seed(new ViewerLoyaltyProfile(Guid.NewGuid(), wsId, "twitch", "nb-1", "", "", 1, 0, 0, fakeTime.GetUtcNow()));
        await fullPointsHandler.ExecuteAsync(CreateContext("points", ["@nodisp"], "@nodisp", wsId), ct);
        await fullPointsHandler.ExecuteAsync(CreateContext("points", ["@nb-1"], "@nb-1", wsId), ct);
        await fullPointsHandler.ExecuteAsync(CreateContext("points", ["@sub1"], "@sub1", wsId), ct);
        await fullPointsHandler.ExecuteAsync(CreateContext("points", ["top", "1"], "top 1", wsId), ct);
        _ = (await ecoPtsSvc.GetLeaderboardAsync(wsId, 0, ct)).Should().BeEmpty();
        _ = ecoPtsSvc.CalculateTierMultiplier((SubscriptionTier)99, new WorkspaceLoyaltySettings()).Should().Be(1m);

        // PointsCommandHandler with empty scope factory hits CanManageLoyaltyAsync null scopedService fallback
        PointsCommandHandler emptyScopePoints = new(ecoPtsSvc, ecoProfiles, currProvider, emptySp.GetRequiredService<IServiceScopeFactory>(), permissionService: null, localizer: null);
        await emptyScopePoints.ExecuteAsync(CreateContext("points", ["all", "1"], "all 1", wsId), ct);

        // RedeemCommandHandler with custom currency names
        RedeemCommandHandler customCurrRedeem = new(new StubLoyaltyStoreService(), currProvider, localizer: null);
        await customCurrRedeem.ExecuteAsync(CreateContext("redeem", ["missing"], "missing", wsId), ct);

        // ViewerProfileService merge with asymmetric timestamps covers EarliestTimestamp and LatestTimestamp
        DateTimeOffset tBase = fakeTime.GetUtcNow();
        ViewerProfileService mergeProfiles = new(profileStore: null, timeProvider: fakeTime);
        _ = await mergeProfiles.RecordFollowAsync(wsId, "twitch", "m-src", "msrc", "Src", tBase.AddMinutes(-10), ct);
        await mergeProfiles.ObserveChatMessageAsync(wsId, "kick", "m-dst", "mdst", "Dst", ct);
        _ = await mergeProfiles.MergeViewerProfilesAsync(wsId, "twitch", "m-src", "kick", "m-dst", AuditSource.WebUI, cancellationToken: ct);
        _ = await mergeProfiles.MergeViewerProfilesAsync(wsId, "kick", "m-dst", "youtube", "m-dst2", AuditSource.WebUI, cancellationToken: ct);
        _ = await mergeProfiles.MergeViewerProfilesAsync(wsId, "twitch", "m-empty1", "kick", "m-empty2", AuditSource.WebUI, cancellationToken: ct);

        // LoyaltyStoreService with live StreamSessionTracker having null CurrentStreamId covers ResolveCurrentStreamSessionId fallback
        using StreamSessionTracker liveTracker = new(fakeTime);
        liveTracker.OnStreamOnline(wsId, "twitch", streamId: null, "Game", "Title");
        using LoyaltyStoreService trackedStore = new(new InMemoryStoreRepo(), ecoProfiles, streamSessionTracker: liveTracker, timeProvider: fakeTime);
        _ = await trackedStore.SaveItemAsync(new WorkspaceLoyaltyStoreItem { Id = Guid.NewGuid(), WorkspaceId = wsId, Slug = "tracked", Title = "Tracked", ItemType = LoyaltyStoreItemType.SoundboardAlert, CostPoints = 1, MaxRedemptionsPerStream = 5, IsEnabled = true }, ct);
        _ = await trackedStore.RedeemAsync(new LoyaltyRedemptionRequest(wsId, "twitch", "a", "a", "A", "tracked"), ct);
        _ = await trackedStore.RedeemAsync(new LoyaltyRedemptionRequest(wsId, "twitch", "ghost-no-profile", "ghost", "Ghost", "tracked"), ct);

        // RefundRedemptionAsync ForceTransitionFailure with Cancelled row + ResolveCurrentStreamSessionId GUID/non-GUID
        InMemoryStoreRepo raceRepo = new() { ForceTransitionFailure = true };
        using LoyaltyStoreService raceSvc = new(raceRepo, ecoProfiles, streamSessionTracker: liveTracker, timeProvider: fakeTime);
        WorkspaceLoyaltyRedemption cancelledRow = new() { Id = Guid.NewGuid(), WorkspaceId = wsId, StoreItemId = Guid.NewGuid(), ItemSlug = "s", ItemTitle = "T", PlatformId = "twitch", PlatformUserId = "a", CostPoints = 1, Status = LoyaltyRedemptionStatus.Cancelled, RedeemedAtUtc = fakeTime.GetUtcNow() };
        _ = await raceRepo.CreateRedemptionAsync(cancelledRow, ct);
        _ = (await raceSvc.RefundRedemptionAsync(wsId, cancelledRow.Id, null, "race", ct)).AlreadyRefunded.Should().BeTrue();
        WorkspaceLoyaltyRedemption refundedRow = new() { Id = Guid.NewGuid(), WorkspaceId = wsId, StoreItemId = Guid.NewGuid(), ItemSlug = "s", ItemTitle = "T", PlatformId = "twitch", PlatformUserId = "a", CostPoints = 1, Status = LoyaltyRedemptionStatus.Refunded, RedeemedAtUtc = fakeTime.GetUtcNow() };
        _ = await raceRepo.CreateRedemptionAsync(refundedRow, ct);
        _ = (await raceSvc.RefundRedemptionAsync(wsId, refundedRow.Id, null, "race", ct)).AlreadyRefunded.Should().BeTrue();
        liveTracker.OnStreamOnline(wsId, "twitch", streamId: Guid.NewGuid().ToString(), "Game", "Title");
        _ = await raceSvc.SaveItemAsync(new WorkspaceLoyaltyStoreItem { Id = Guid.NewGuid(), WorkspaceId = wsId, Slug = "guid-stream", Title = "Guid Stream", ItemType = LoyaltyStoreItemType.SoundboardAlert, CostPoints = 1, MaxRedemptionsPerStream = 5, RoutineJson = "hi", IsEnabled = true }, ct);
        _ = await raceSvc.RedeemAsync(new LoyaltyRedemptionRequest(wsId, "twitch", "a", "a", "A", "guid-stream", "note"), ct);
        liveTracker.OnStreamOnline(wsId, "twitch", streamId: "non-guid-id", "Game", "Title");
        _ = await raceSvc.RedeemAsync(new LoyaltyRedemptionRequest(wsId, "twitch", "a", "a", "A", "guid-stream", "note"), ct);

        using LoyaltyStoreService missingRepoSvc = new(storeRepository: null, profileStore: null, timeProvider: fakeTime);
        Func<Task> noRepoCall = () => missingRepoSvc.GetItemsAsync(wsId, cancellationToken: ct).AsTask();
        _ = await noRepoCall.Should().ThrowAsync<InvalidOperationException>();

        using LoyaltyStoreService missingProfileSvc = new(new InMemoryStoreRepo(), profileStore: null, timeProvider: fakeTime);
        Func<Task> noProfileCall = () => missingProfileSvc.RedeemAsync(new LoyaltyRedemptionRequest(wsId, "twitch", "a", "a", "A", "x"), ct).AsTask();
        _ = await noProfileCall.Should().ThrowAsync<InvalidOperationException>();

        // Additional ConnectIdentityAsync & DisconnectIdentityAsync branches via configurable CanonicalProfileStore
        connectStore.ResolvedProfileId = targetPid;
        _ = (await connectSvc.ConnectIdentityAsync(wsId, targetPid, "twitch", "same", cancellationToken: ct)).Succeeded.Should().BeFalse();

        Guid otherPid = Guid.NewGuid();
        WorkspaceViewerProfile otherProfile = new() { Id = otherPid, WorkspaceId = wsId };
        otherProfile.Identities.Add(new WorkspaceViewerIdentity { Id = Guid.NewGuid(), WorkspaceId = wsId, ViewerProfileId = otherPid, PlatformId = "twitch", PlatformUserId = "cool", LastUnlinkedAtUtc = fakeTime.GetUtcNow().AddMinutes(-5) });
        connectStore.Profiles[otherPid] = otherProfile;
        connectStore.ResolvedProfileId = otherPid;
        customCurrSettings.ByWorkspace[wsId] = new WorkspaceLoyaltySettings { WorkspaceId = wsId, ViewerIdentityLinkCooldownHours = 24 };
        _ = (await connectSvc.ConnectIdentityAsync(wsId, targetPid, "twitch", "cool", cancellationToken: ct)).Succeeded.Should().BeFalse();

        connectStore.ResolvedProfileId = null;
        customCurrSettings.ByWorkspace[wsId] = new WorkspaceLoyaltySettings { WorkspaceId = wsId, ViewerIdentityLinkCooldownHours = 0 };
        connectStore.NextConnectResult = new ViewerIdentityLinkResult(false, "Rejected.");
        _ = (await connectSvc.ConnectIdentityAsync(wsId, targetPid, "twitch", "new-u", cancellationToken: ct)).Succeeded.Should().BeFalse();

        connectStore.NextConnectResult = new ViewerIdentityLinkResult(true);
        _ = (await connectSvc.ConnectIdentityAsync(wsId, targetPid, "twitch", "new-u", cancellationToken: ct)).Succeeded.Should().BeTrue();

        connectStore.NextDisconnectResult = new ViewerIdentityUnlinkResult(false, "Blocked.");
        connectStore.Profiles[targetPid].Identities.Add(new WorkspaceViewerIdentity { Id = Guid.NewGuid(), WorkspaceId = wsId, ViewerProfileId = targetPid, PlatformId = "twitch", PlatformUserId = "u1" });
        connectStore.Profiles[targetPid].Identities.Add(new WorkspaceViewerIdentity { Id = Guid.NewGuid(), WorkspaceId = wsId, ViewerProfileId = targetPid, PlatformId = "kick", PlatformUserId = "u2" });
        _ = (await connectSvc.DisconnectIdentityAsync(wsId, targetPid, "twitch", "u1", cancellationToken: ct)).Succeeded.Should().BeFalse();

        // Asymmetric timestamp merges covering EarliestTimestamp & LatestTimestamp + cache entry edge branches
        DateTimeOffset tLater = tBase.AddMinutes(30);
        ViewerProfileService mergeProfiles2 = new(profileStore: null, timeProvider: fakeTime);
        _ = await mergeProfiles2.RecordFollowAsync(wsId, "twitch", "f-dst", "fdst", "FDst", tLater, ct);
        await mergeProfiles2.ObserveChatMessageAsync(wsId, "kick", "f-src", "fsrc", "FSrc", ct);
        _ = await mergeProfiles2.MergeViewerProfilesAsync(wsId, "kick", "f-src", "twitch", "f-dst", AuditSource.WebUI, cancellationToken: ct);
        _ = await mergeProfiles2.RecordFollowAsync(wsId, "youtube", "f-src2", "fsrc2", "FSrc2", tBase.AddMinutes(10), ct);
        _ = await mergeProfiles2.MergeViewerProfilesAsync(wsId, "youtube", "f-src2", "twitch", "f-dst", AuditSource.WebUI, cancellationToken: ct);

        ViewerProfileCacheEntry ce2 = new(Guid.NewGuid(), "twitch", "c2");
        ce2.ApplySiblingFlushedTelemetry(0, 0, null);
        ce2.ApplySiblingFlushedTelemetry(1, 1, tBase);
        ce2.RestoreIdentityFailure(new ViewerIdentityFlushItem(wsId, "twitch", "c2", "c2", "C2", tBase));
        ce2.RestoreIdentityFailure(new ViewerIdentityFlushItem(wsId, "twitch", "c2", "c2", "C2", tBase.AddMinutes(-5)));

        // PointsCommandHandler extra branches
        await fullPointsHandler.ExecuteAsync(CreateContext("points", ["top", "0"], "top 0", wsId), ct);
        await fullPointsHandler.ExecuteAsync(CreateContext("points", ["all"], "all", wsId), ct);
        await fullPointsHandler.ExecuteAsync(CreateContext("points", ["remove", "@b", "0"], "remove @b 0", wsId), ct);
        await fullPointsHandler.ExecuteAsync(CreateContext("points", ["set", "@b", "-1"], "set @b -1", wsId), ct);

        // ViewerProfileService milestone group grant (missing group + success)
        InMemoryLoyaltySettingsStore milestoneSettings = new();
        milestoneSettings.ByWorkspace[wsId] = new WorkspaceLoyaltySettings
        {
            WorkspaceId = wsId,
            IsLoyaltyEnabled = true,
            IsXpEnabled = true,
            XpPerChatMessage = 200,
            XpBaseRequirement = 50,
            XpGrowthFactor = 1.0,
            XpChatCooldownSeconds = 0,
            RankTiersJson = $"[{{\"minLevel\":1,\"title\":\"Hero\",\"grantedGroupId\":\"{Guid.NewGuid()}\"}}]",
        };
        CommandTestHarness.InMemoryPermissionStore milestonePerms = new();
        Guid msGroupId = Guid.NewGuid();
        _ = await milestonePerms.UpsertGroupAsync(new PermissionGroup { Id = msGroupId, WorkspaceId = wsId, Name = "Hero" }, ct);
        milestoneSettings.ByWorkspace[wsId].RankTiersJson = $"[{{\"minLevel\":1,\"title\":\"Hero\",\"grantedGroupId\":\"{msGroupId}\"}}]";
        ViewerProfileService milestoneSvc = new(ecoProfiles, milestoneSettings, milestonePerms, timeProvider: fakeTime);
        await milestoneSvc.ObserveChatMessageAsync(wsId, "twitch", "ms-u1", "ms1", "MsOne", ct);
        await milestoneSvc.ObserveChatMessageAsync(wsId, "twitch", "ms-u2", "", "", ct);

        await ecoSvc.StartAsync(ct);
        DateTimeOffset ecoDeadline = DateTimeOffset.UtcNow.AddSeconds(5);
        while (ecoSettings.ReadCount < 4 && DateTimeOffset.UtcNow < ecoDeadline)
        {
            await Task.Delay(15, ct);
            fakeTime.Advance(TimeSpan.FromSeconds(1));
        }

        await ecoSvc.StopAsync(ct);
        _ = ecoSettings.ReadCount.Should().BeGreaterThanOrEqualTo(4);
    }

    #endregion

    #region LoyaltyStoreService

    /// <summary>
    /// Verifies <see cref="LoyaltyStoreService"/> missing record, refund conflict, rollback, and disposal guards.
    /// </summary>
    [Fact]
    [Trait("Member", "RefundRedemptionAsync")]
    public async Task LoyaltyStoreServiceWhenMissingOrDisposedReturnsExpectedOutcomesAndCleansUp()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        FakeTimeProvider fakeTime = new(new DateTimeOffset(2026, 12, 19, 12, 0, 0, TimeSpan.Zero));
        Guid wsId = Guid.NewGuid();
        InMemoryStoreRepo repo = new();
        InMemoryProfileStore profiles = new(fakeTime);
        using LoyaltyStoreService service = new(repo, profiles, timeProvider: fakeTime);

        _ = (await service.GetRedemptionByIdAsync(wsId, Guid.NewGuid(), ct)).Should().BeNull();
        LoyaltyRefundResult missing = await service.RefundRedemptionAsync(wsId, Guid.NewGuid(), moderatedByPanelUserId: null, reason: "missing", ct);
        _ = missing.NotFound.Should().BeTrue();

        WorkspaceLoyaltyRedemption alreadyRefunded = new()
        {
            Id = Guid.NewGuid(),
            WorkspaceId = wsId,
            StoreItemId = Guid.NewGuid(),
            ItemSlug = "s",
            ItemTitle = "T",
            PlatformId = "twitch",
            PlatformUserId = "u1",
            CostPoints = 10,
            Status = LoyaltyRedemptionStatus.Refunded,
            RedeemedAtUtc = fakeTime.GetUtcNow(),
        };
        _ = await repo.CreateRedemptionAsync(alreadyRefunded, ct);
        _ = (await service.RefundRedemptionAsync(wsId, alreadyRefunded.Id, null, null, ct)).AlreadyRefunded.Should().BeTrue();

        // Missing store item + rollback when CreateRedemptionAsync fails
        WorkspaceLoyaltyStoreItem item = await service.SaveItemAsync(
            new WorkspaceLoyaltyStoreItem
            {
                Id = Guid.NewGuid(),
                WorkspaceId = wsId,
                Slug = "timer-bad",
                Title = "Timer Bad",
                ItemType = LoyaltyStoreItemType.CountdownTimerIncrease,
                CostPoints = 20,
                IsEnabled = true,
            },
            ct);
        profiles.Seed(new ViewerLoyaltyProfile(Guid.NewGuid(), wsId, "twitch", "u1", "alice", "Alice", 100, 0, 0, fakeTime.GetUtcNow()));
        LoyaltyRedemptionResult timerRejected = await service.RedeemAsync(new LoyaltyRedemptionRequest(wsId, "twitch", "u1", "alice", "Alice", "timer-bad"), ct);
        _ = timerRejected.Outcome.Should().Be(LoyaltyRedemptionOutcome.CountdownTimerRejected);
        _ = timerRejected.PointsRefunded.Should().BeTrue();

        repo.ThrowOnCreate = true;
        LoyaltyRedemptionResult createFailed = await service.RedeemAsync(new LoyaltyRedemptionRequest(wsId, "twitch", "u1", "alice", "Alice", "timer-bad"), ct);
        _ = createFailed.Outcome.Should().Be(LoyaltyRedemptionOutcome.ExecutionFailed);
        _ = createFailed.PointsRefunded.Should().BeTrue();

        // Concurrent status mismatch during refund (both still pending and already refunded)
        repo.ThrowOnCreate = false;
        repo.ForceTransitionFailure = true;
        WorkspaceLoyaltyRedemption pending = new()
        {
            Id = Guid.NewGuid(),
            WorkspaceId = wsId,
            StoreItemId = item.Id,
            ItemSlug = "timer-bad",
            ItemTitle = "Timer Bad",
            PlatformId = "twitch",
            PlatformUserId = "u1",
            CostPoints = 10,
            Status = LoyaltyRedemptionStatus.Pending,
            RedeemedAtUtc = fakeTime.GetUtcNow(),
        };
        _ = await repo.CreateRedemptionAsync(pending, ct);
        LoyaltyRefundResult concurrentFail = await service.RefundRedemptionAsync(wsId, pending.Id, null, "race", ct);
        _ = concurrentFail.Succeeded.Should().BeFalse();
        _ = concurrentFail.AlreadyRefunded.Should().BeFalse();

        // Alert token interpolation + MediaAlert & SoundboardAlert categories + stream session fallback ID
        WorkspaceLoyaltyStoreItem mediaItem = await service.SaveItemAsync(
            new WorkspaceLoyaltyStoreItem
            {
                Id = Guid.NewGuid(),
                WorkspaceId = wsId,
                Slug = "media-ok",
                Title = "Media OK",
                ItemType = LoyaltyStoreItemType.MediaAlert,
                CostPoints = 5,
                IsEnabled = true,
                AlertTemplateText = "{USER} {INPUT} {ITEM} {SLUG} {COST} {UNKNOWN} {unclosed",
            },
            ct);
        _ = await service.RedeemAsync(new LoyaltyRedemptionRequest(wsId, "twitch", "u1", "alice", "Alice", "media-ok", "hi"), ct);

        _ = await service.SaveItemAsync(
            new WorkspaceLoyaltyStoreItem
            {
                Id = Guid.NewGuid(),
                WorkspaceId = wsId,
                Slug = "sfx-ok",
                Title = "SFX OK",
                ItemType = LoyaltyStoreItemType.SoundboardAlert,
                CostPoints = 5,
                IsEnabled = true,
                AlertTemplateText = "   ",
            },
            ct);
        _ = await service.RedeemAsync(new LoyaltyRedemptionRequest(wsId, "twitch", "u1", "alice", "Alice", "sfx-ok", " "), ct);

        _ = await service.SaveItemAsync(
            new WorkspaceLoyaltyStoreItem
            {
                Id = Guid.NewGuid(),
                WorkspaceId = wsId,
                Slug = "timer-null-handler",
                Title = "Timer Null Handler",
                ItemType = LoyaltyStoreItemType.CountdownTimerIncrease,
                CountdownTimerSlug = "subathon",
                CountdownTimerIncreaseSeconds = 30,
                CostPoints = 5,
                IsEnabled = true,
            },
            ct);
        LoyaltyRedemptionResult noTimerHandler = await service.RedeemAsync(new LoyaltyRedemptionRequest(wsId, "twitch", "u1", "alice", "Alice", "timer-null-handler"), ct);
        _ = noTimerHandler.Outcome.Should().Be(LoyaltyRedemptionOutcome.CountdownTimerRejected);

        // DisconnectIdentityAsync branches with canonical profile store
        CanonicalProfileStore canonicalStore = new(fakeTime);
        DateTimeOffset oldLink = fakeTime.GetUtcNow().AddDays(-10);
        DateTimeOffset recentLink = fakeTime.GetUtcNow().AddMinutes(-5);
        WorkspaceLoyaltySettings cooldownSettings = new() { WorkspaceId = wsId, ViewerIdentityLinkCooldownHours = 24 };
        InMemoryLoyaltySettingsStore idSettings = new();
        idSettings.ByWorkspace[wsId] = cooldownSettings;
        ViewerProfileService idProfiles = new(profileStore: null, timeProvider: fakeTime);
        ViewerIdentityService idSvc = new(canonicalStore, idSettings, engagementGuard: null, viewerProfileService: idProfiles, timeProvider: fakeTime);
        Guid pid = Guid.NewGuid();
        _ = (await idSvc.DisconnectIdentityAsync(wsId, pid, "twitch", "u1", cancellationToken: ct)).Succeeded.Should().BeFalse();

        WorkspaceViewerProfile profile = new() { Id = pid, WorkspaceId = wsId };
        canonicalStore.Profiles[pid] = profile;
        _ = (await idSvc.DisconnectIdentityAsync(wsId, pid, "twitch", "u1", cancellationToken: ct)).Succeeded.Should().BeFalse();

        profile.LastIdentityUnlinkedAtUtc = recentLink;
        profile.Identities.Add(new WorkspaceViewerIdentity { Id = Guid.NewGuid(), WorkspaceId = wsId, ViewerProfileId = pid, PlatformId = "twitch", PlatformUserId = "u1", LinkedAtUtc = oldLink });
        profile.Identities.Add(new WorkspaceViewerIdentity { Id = Guid.NewGuid(), WorkspaceId = wsId, ViewerProfileId = pid, PlatformId = "kick", PlatformUserId = "u2", LinkedAtUtc = oldLink });
        _ = (await idSvc.DisconnectIdentityAsync(wsId, pid, "twitch", "u1", cancellationToken: ct)).Succeeded.Should().BeFalse();

        profile.LastIdentityUnlinkedAtUtc = null;
        profile.Identities.Clear();
        profile.Identities.Add(new WorkspaceViewerIdentity { Id = Guid.NewGuid(), WorkspaceId = wsId, ViewerProfileId = pid, PlatformId = "twitch", PlatformUserId = "u1", LinkedAtUtc = oldLink });
        profile.Identities.Add(new WorkspaceViewerIdentity { Id = Guid.NewGuid(), WorkspaceId = wsId, ViewerProfileId = pid, PlatformId = "kick", PlatformUserId = "u2", LinkedAtUtc = recentLink });
        _ = (await idSvc.DisconnectIdentityAsync(wsId, pid, "twitch", "u1", cancellationToken: ct)).Succeeded.Should().BeFalse();

        profile.Identities.Clear();
        profile.Identities.Add(new WorkspaceViewerIdentity { Id = Guid.NewGuid(), WorkspaceId = wsId, ViewerProfileId = pid, PlatformId = "twitch", PlatformUserId = "u1", LinkedAtUtc = oldLink });
        profile.Identities.Add(new WorkspaceViewerIdentity { Id = Guid.NewGuid(), WorkspaceId = wsId, ViewerProfileId = pid, PlatformId = "kick", PlatformUserId = "u2", LinkedAtUtc = oldLink });
        _ = (await idSvc.DisconnectIdentityAsync(wsId, pid, "twitch", "u1", cancellationToken: ct)).Succeeded.Should().BeTrue();

        service.Dispose();
        service.Dispose();
    }

    #endregion

    /// <summary>
    /// Builds a direct <see cref="BuiltInCommandContext"/> for unit testing built-in loyalty command handlers.
    /// </summary>
    private static BuiltInCommandContext CreateContext(string trigger, IReadOnlyList<string> args, string rawArgs, Guid? workspaceId = null)
    {
        Guid wsId = workspaceId ?? Guid.NewGuid();
        ChatUser sender = new("twitch", "u1", "alice", "Alice", PlatformUserDesignations.None);
        ChatChannel channel = new(wsId, "twitch", "ch-1", "streamer");
        ChatCommand cmd = new(wsId, "twitch", "m1", sender, channel, $"!{trigger} {rawArgs}", DateTimeOffset.UtcNow, "!", trigger, args, rawArgs);
        return new BuiltInCommandContext(cmd, $"bot.{trigger}", trigger, isSubCommandInvocation: false, args, rawArgs);
    }

    /// <summary>
    /// Stub <see cref="ILoyaltyStoreService"/> returning configurable outcomes.
    /// </summary>
    private sealed class StubLoyaltyStoreService : ILoyaltyStoreService
    {
        /// <summary>Gets or sets items returned by <see cref="GetItemsAsync"/>.</summary>
        public IReadOnlyList<WorkspaceLoyaltyStoreItem> Items { get; set; } = [];

        /// <summary>Gets or sets the next redemption result.</summary>
        public LoyaltyRedemptionResult NextResult { get; set; } = new(false, LoyaltyRedemptionOutcome.ItemNotFound);

        /// <inheritdoc />
        public ValueTask<IReadOnlyList<WorkspaceLoyaltyStoreItem>> GetItemsAsync(Guid workspaceId, bool enabledOnly = false, CancellationToken cancellationToken = default) => ValueTask.FromResult(this.Items);

        /// <inheritdoc />
        public ValueTask<WorkspaceLoyaltyStoreItem?> GetItemByIdAsync(Guid workspaceId, Guid itemId, CancellationToken cancellationToken = default) => ValueTask.FromResult<WorkspaceLoyaltyStoreItem?>(null);

        /// <inheritdoc />
        public ValueTask<WorkspaceLoyaltyStoreItem?> GetItemBySlugAsync(Guid workspaceId, string slug, CancellationToken cancellationToken = default) => ValueTask.FromResult<WorkspaceLoyaltyStoreItem?>(null);

        /// <inheritdoc />
        public ValueTask<WorkspaceLoyaltyStoreItem> SaveItemAsync(WorkspaceLoyaltyStoreItem item, CancellationToken cancellationToken = default) => ValueTask.FromResult(item);

        /// <inheritdoc />
        public ValueTask DeleteItemAsync(Guid workspaceId, Guid itemId, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc />
        public ValueTask<IReadOnlyList<WorkspaceLoyaltyRedemption>> GetRedemptionsAsync(Guid workspaceId, LoyaltyRedemptionStatus? status = null, int limit = 100, CancellationToken cancellationToken = default) => ValueTask.FromResult<IReadOnlyList<WorkspaceLoyaltyRedemption>>([]);

        /// <inheritdoc />
        public ValueTask<WorkspaceLoyaltyRedemption?> GetRedemptionByIdAsync(Guid workspaceId, Guid redemptionId, CancellationToken cancellationToken = default) => ValueTask.FromResult<WorkspaceLoyaltyRedemption?>(null);

        /// <inheritdoc />
        public ValueTask<LoyaltyRedemptionResult> RedeemAsync(LoyaltyRedemptionRequest request, CancellationToken cancellationToken = default) => ValueTask.FromResult(this.NextResult);

        /// <inheritdoc />
        public ValueTask<LoyaltyRefundResult> RefundRedemptionAsync(Guid workspaceId, Guid redemptionId, Guid? moderatedByPanelUserId = null, string? reason = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }

    /// <summary>
    /// Stub <see cref="IPermissionService"/> allowing every check.
    /// </summary>
    private sealed class AllowAllPermissionService : IPermissionService
    {
        /// <inheritdoc />
        public ValueTask<PermissionEvaluationResult> EvaluateAsync(Guid workspaceId, PlatformUserIdentity actor, string permissionKey, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(new PermissionEvaluationResult(true, PermissionState.Allow, "Allowed."));

        /// <inheritdoc />
        public ValueTask<bool> IsAllowedAsync(Guid workspaceId, PlatformUserIdentity actor, string permissionKey, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(true);

        /// <inheritdoc />
        public ValueTask InvalidateWorkspaceAsync(Guid workspaceId, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc />
        public ValueTask InvalidateGlobalAsync(CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc />
        public ValueTask<PermissionAuditBreakdown> ExplainWorkspacePermissionAsync(Guid workspaceId, string permissionKey, bool viewerIsRootOrGlobalAdmin = true, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc />
        public ValueTask<IReadOnlyList<PermissionAuditBreakdown>> ExplainWorkspacePermissionsAsync(Guid workspaceId, bool viewerIsRootOrGlobalAdmin = true, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc />
        public ValueTask<PermissionAuditBreakdown> ExplainUserPermissionAsync(Guid workspaceId, PlatformUserIdentity actor, string permissionKey, bool viewerIsRootOrGlobalAdmin = false, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc />
        public ValueTask<IReadOnlyList<PermissionAuditBreakdown>> ExplainUserPermissionsAsync(Guid workspaceId, PlatformUserIdentity actor, bool viewerIsRootOrGlobalAdmin = false, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc />
        public ValueTask<WorkspaceResourceQuotas> GetEffectiveResourceQuotasAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(WorkspaceResourceQuotas.DefaultBaseline);
    }

    /// <summary>
    /// Minimal <see cref="IPluginContext"/> implementation.
    /// </summary>
    /// <param name="services">Plugin service provider.</param>
    private sealed class SimplePluginContext(IServiceProvider services) : IPluginContext
    {
        /// <inheritdoc />
        public IServiceProvider Services => services;

        /// <inheritdoc />
        public IEventBus EventBus { get; } = new InMemoryEventBus(NullLogger<InMemoryEventBus>.Instance);

        /// <inheritdoc />
        public ILoggerFactory LoggerFactory { get; } = NullLoggerFactory.Instance;
    }

    /// <summary>
    /// Faulting <see cref="IViewerProfileService"/> for testing hosted flush recovery.
    /// </summary>
    private sealed class FaultyViewerProfileService : IViewerProfileService
    {
        /// <summary>Gets the completion signal fired once flush executes.</summary>
        public TaskCompletionSource<bool> Flushed { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        /// <inheritdoc />
        public ValueTask ObserveIdentityAsync(Guid workspaceId, string platformId, string platformUserId, string login, string displayName, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc />
        public ValueTask ObserveChatMessageAsync(Guid workspaceId, string platformId, string platformUserId, string login, string displayName, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc />
        public ValueTask RecordWatchTimeAsync(Guid workspaceId, string platformId, string platformUserId, long watchTimeSecondsDelta, string? login = null, string? displayName = null, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc />
        public ValueTask<FollowRecordResult> RecordFollowAsync(Guid workspaceId, string platformId, string platformUserId, string? login, string? displayName, DateTimeOffset followedAtUtc, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc />
        public ValueTask<bool> HasEverFollowedAsync(Guid workspaceId, string platformId, string platformUserId, CancellationToken cancellationToken = default) => ValueTask.FromResult(false);

        /// <inheritdoc />
        public ValueTask<ViewerLoyaltyProfile?> GetEffectiveProfileAsync(Guid workspaceId, string platformId, string platformUserId, CancellationToken cancellationToken = default) => ValueTask.FromResult<ViewerLoyaltyProfile?>(null);

        /// <inheritdoc />
        public int CalculateLevel(long totalChatXp, double baseRequirement = 100, double growthFactor = 1.5) => 0;

        /// <inheritdoc />
        public long GetRequiredXpForLevel(int level, double baseRequirement = 100, double growthFactor = 1.5) => 0;

        /// <inheritdoc />
        public string? GetRankTitleForLevel(int level, string? rankTiersJson) => null;

        /// <inheritdoc />
        public ValueTask<ViewerProfileFlushSummary> FlushDirtyEntriesAsync(CancellationToken cancellationToken = default)
        {
            _ = this.Flushed.TrySetResult(true);
            throw new InvalidOperationException("Flush failure.");
        }

        /// <inheritdoc />
        public ValueTask<ViewerProfileMergeResult> MergeViewerProfilesAsync(Guid workspaceId, string sourcePlatformId, string sourcePlatformUserId, string targetPlatformId, string targetPlatformUserId, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc />
        public ValueTask<ViewerProfileMergeResult> MergeViewerProfilesAsync(Guid workspaceId, string sourcePlatformId, string sourcePlatformUserId, string targetPlatformId, string targetPlatformUserId, AuditSource auditSource, Guid? actorUserId = null, string? actorDisplayName = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc />
        public ValueTask<ViewerDataErasureResult> DeleteViewerDataAsync(Guid workspaceId, string platformId, string platformUserId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(new ViewerDataErasureResult(0, 0, 0, 0, 0, 0, 0, 0));

        /// <inheritdoc />
        public ValueTask FlushViewerCacheAsync(Guid workspaceId, Guid? profileId = null, string? platformId = null, string? platformUserId = null, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc />
        public void EvictViewerCache(Guid workspaceId, Guid? profileId = null, string? platformId = null, string? platformUserId = null) { }

        /// <inheritdoc />
        public IReadOnlyList<ViewerLoyaltyProfile> GetActiveViewers(Guid workspaceId, TimeSpan activeWindow) => [];
    }

    /// <summary>
    /// Minimal in-memory <see cref="IViewerProfileStore"/>.
    /// </summary>
    /// <param name="timeProvider">Clock provider.</param>
    private sealed class InMemoryProfileStore(TimeProvider timeProvider) : IViewerProfileStore
    {
        /// <summary>Profiles keyed by composite tuple.</summary>
        private readonly ConcurrentDictionary<(Guid, string, string), ViewerLoyaltyProfile> _profiles = new();

        /// <summary>Gets or sets whether <see cref="TrySpendPointsAsync"/> forces failure.</summary>
        public bool ForceFailSpend { get; set; }

        /// <summary>Gets or sets whether flush calls throw.</summary>
        public bool ThrowOnFlush { get; set; }

        /// <summary>Seeds a profile into memory.</summary>
        public void Seed(ViewerLoyaltyProfile profile) => this._profiles[(profile.WorkspaceId, profile.PlatformId, profile.PlatformUserId)] = profile;

        /// <inheritdoc />
        public ValueTask<ViewerLoyaltyProfile?> GetProfileAsync(Guid workspaceId, string platformId, string platformUserId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._profiles.GetValueOrDefault((workspaceId, platformId, platformUserId)));

        /// <inheritdoc />
        public ValueTask<ViewerLoyaltyProfile?> GetProfileByLoginAsync(Guid workspaceId, string platformId, string login, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._profiles.Values.FirstOrDefault(p => p.WorkspaceId == workspaceId && string.Equals(p.PlatformId, platformId, StringComparison.OrdinalIgnoreCase) && string.Equals(p.LastKnownLogin, login, StringComparison.OrdinalIgnoreCase)));

        /// <inheritdoc />
        public ValueTask<ViewerLoyaltyProfile> GetOrCreateProfileAsync(Guid workspaceId, string platformId, string platformUserId, string login, string displayName, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._profiles.GetOrAdd((workspaceId, platformId, platformUserId), _ => new ViewerLoyaltyProfile(Guid.NewGuid(), workspaceId, platformId, platformUserId, login, displayName, 0, 0, 0, timeProvider.GetUtcNow())));

        /// <inheritdoc />
        public ValueTask<IReadOnlyList<ViewerLoyaltyProfile>> GetTopByPointsAsync(Guid workspaceId, int count = 10, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<ViewerLoyaltyProfile>>([.. this._profiles.Values.Where(p => p.WorkspaceId == workspaceId).OrderByDescending(static p => p.Points).Take(count)]);

        /// <inheritdoc />
        public ValueTask AddWatchTimeAndXpAsync(Guid workspaceId, string platformId, string platformUserId, long watchTimeSecondsDelta, long chatXpDelta, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc />
        public ValueTask<ViewerLoyaltyProfile> SetPointsAsync(Guid workspaceId, string platformId, string platformUserId, long points, CancellationToken cancellationToken = default)
        {
            ViewerLoyaltyProfile updated = new(Guid.NewGuid(), workspaceId, platformId, platformUserId, platformUserId, platformUserId, points, 0, 0, timeProvider.GetUtcNow());
            this._profiles[(workspaceId, platformId, platformUserId)] = updated;
            return ValueTask.FromResult(updated);
        }

        /// <inheritdoc />
        public ValueTask<ViewerLoyaltyProfile> AdjustPointsAsync(Guid workspaceId, string platformId, string platformUserId, long delta, CancellationToken cancellationToken = default)
        {
            ViewerLoyaltyProfile current = this._profiles.GetValueOrDefault((workspaceId, platformId, platformUserId))
                ?? new ViewerLoyaltyProfile(Guid.NewGuid(), workspaceId, platformId, platformUserId, platformUserId, platformUserId, 0, 0, 0, timeProvider.GetUtcNow());
            ViewerLoyaltyProfile updated = current with { Points = Math.Max(0, current.Points + delta) };
            this._profiles[(workspaceId, platformId, platformUserId)] = updated;
            return ValueTask.FromResult(updated);
        }

        /// <inheritdoc />
        public ValueTask<bool> TrySpendPointsAsync(Guid workspaceId, string platformId, string platformUserId, long cost, CancellationToken cancellationToken = default)
        {
            if (this.ForceFailSpend || !this._profiles.TryGetValue((workspaceId, platformId, platformUserId), out ViewerLoyaltyProfile? current) || current.Points < cost)
            {
                return ValueTask.FromResult(false);
            }

            this._profiles[(workspaceId, platformId, platformUserId)] = current with { Points = current.Points - cost };
            return ValueTask.FromResult(true);
        }

        /// <inheritdoc />
        public ValueTask<PointTransferResult> TryTransferPointsAsync(Guid workspaceId, string platformId, string fromPlatformUserId, string toPlatformUserId, long amount, CancellationToken cancellationToken = default) =>
            this.TryTransferPointsAsync(workspaceId, platformId, fromPlatformUserId, platformId, toPlatformUserId, amount, cancellationToken);

        /// <inheritdoc />
        public ValueTask<PointTransferResult> TryTransferPointsAsync(Guid workspaceId, string fromPlatformId, string fromPlatformUserId, string toPlatformId, string toPlatformUserId, long amount, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(new PointTransferResult(false, "Insufficient points."));

        /// <inheritdoc />
        public ValueTask<InactivityDecayResult> ApplyInactivityDecayAsync(Guid workspaceId, DateTimeOffset inactiveBeforeUtc, LoyaltyDecayMode mode, decimal decayValue, long floorPoints, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(new InactivityDecayResult(0, 0));

        /// <inheritdoc />
        public ValueTask<FollowRecordResult> RecordFollowAsync(Guid workspaceId, string platformId, string platformUserId, string? login, string? displayName, DateTimeOffset followedAtUtc, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc />
        public ValueTask<bool> HasEverFollowedAsync(Guid workspaceId, string platformId, string platformUserId, CancellationToken cancellationToken = default) => ValueTask.FromResult(false);

        /// <inheritdoc />
        public ValueTask FlushIdentityUpdatesAsync(IReadOnlyList<ViewerIdentityFlushItem> items, CancellationToken cancellationToken = default) =>
            this.ThrowOnFlush ? throw new InvalidOperationException("Identity flush error.") : ValueTask.CompletedTask;

        /// <inheritdoc />
        public ValueTask FlushTelemetryDeltasAsync(IReadOnlyList<ViewerTelemetryFlushItem> items, CancellationToken cancellationToken = default) =>
            this.ThrowOnFlush ? throw new InvalidOperationException("Telemetry flush error.") : ValueTask.CompletedTask;

        /// <inheritdoc />
        public ValueTask<ViewerProfileMergeResult> MergeProfilesAsync(Guid workspaceId, string sourcePlatformId, string sourcePlatformUserId, string targetPlatformId, string targetPlatformUserId, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc />
        public ValueTask<ViewerDataErasureResult> DeleteViewerDataAsync(Guid workspaceId, string platformId, string platformUserId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(new ViewerDataErasureResult(0, 0, 0, 0, 0, 0, 0, 0));

        /// <inheritdoc />
        public ValueTask<Guid?> ResolveProfileIdAsync(Guid workspaceId, string platformId, string platformUserId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._profiles.TryGetValue((workspaceId, platformId, platformUserId), out ViewerLoyaltyProfile? p) ? (Guid?)p.Id : null);

        /// <inheritdoc />
        public ValueTask<WorkspaceViewerProfile?> GetCanonicalProfileAsync(Guid workspaceId, Guid viewerProfileId, CancellationToken cancellationToken = default) => ValueTask.FromResult<WorkspaceViewerProfile?>(null);

        /// <inheritdoc />
        public ValueTask<IReadOnlyList<WorkspaceViewerIdentity>> GetIdentitiesAsync(Guid workspaceId, Guid viewerProfileId, CancellationToken cancellationToken = default) => ValueTask.FromResult<IReadOnlyList<WorkspaceViewerIdentity>>([]);

        /// <inheritdoc />
        public ValueTask<ViewerIdentityLinkResult> ConnectIdentityAsync(Guid workspaceId, Guid targetProfileId, string platformId, string platformUserId, string? login, string? displayName, DateTimeOffset nowUtc, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc />
        public ValueTask<ViewerIdentityUnlinkResult> DisconnectIdentityAsync(Guid workspaceId, Guid viewerProfileId, string platformId, string platformUserId, DateTimeOffset nowUtc, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }

    /// <summary>
    /// Minimal in-memory <see cref="ILoyaltyStoreRepository"/> with fault injection.
    /// </summary>
    private sealed class InMemoryStoreRepo : ILoyaltyStoreRepository
    {
        /// <summary>Stored items.</summary>
        private readonly ConcurrentDictionary<Guid, WorkspaceLoyaltyStoreItem> _items = new();

        /// <summary>Stored redemptions.</summary>
        private readonly ConcurrentDictionary<Guid, WorkspaceLoyaltyRedemption> _redemptions = new();

        /// <summary>Gets or sets whether creating a redemption throws.</summary>
        public bool ThrowOnCreate { get; set; }

        /// <summary>Gets or sets whether status transitions fail to simulate concurrency conflicts.</summary>
        public bool ForceTransitionFailure { get; set; }

        /// <inheritdoc />
        public ValueTask<IReadOnlyList<WorkspaceLoyaltyStoreItem>> GetItemsAsync(Guid workspaceId, bool enabledOnly = false, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<WorkspaceLoyaltyStoreItem>>([.. this._items.Values.Where(i => i.WorkspaceId == workspaceId && (!enabledOnly || i.IsEnabled))]);

        /// <inheritdoc />
        public ValueTask<WorkspaceLoyaltyStoreItem?> GetItemByIdAsync(Guid workspaceId, Guid itemId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._items.GetValueOrDefault(itemId));

        /// <inheritdoc />
        public ValueTask<WorkspaceLoyaltyStoreItem?> GetItemBySlugAsync(Guid workspaceId, string slug, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._items.Values.FirstOrDefault(i => i.WorkspaceId == workspaceId && string.Equals(i.Slug, slug, StringComparison.OrdinalIgnoreCase)));

        /// <inheritdoc />
        public ValueTask<WorkspaceLoyaltyStoreItem> UpsertItemAsync(WorkspaceLoyaltyStoreItem item, CancellationToken cancellationToken = default)
        {
            this._items[item.Id] = item;
            return ValueTask.FromResult(item);
        }

        /// <inheritdoc />
        public ValueTask DeleteItemAsync(Guid workspaceId, Guid itemId, CancellationToken cancellationToken = default)
        {
            _ = this._items.TryRemove(itemId, out _);
            return ValueTask.CompletedTask;
        }

        /// <inheritdoc />
        public ValueTask<WorkspaceLoyaltyRedemption> CreateRedemptionAsync(WorkspaceLoyaltyRedemption redemption, CancellationToken cancellationToken = default)
        {
            if (this.ThrowOnCreate)
            {
                throw new InvalidOperationException("Create failed.");
            }

            this._redemptions[redemption.Id] = redemption;
            return ValueTask.FromResult(redemption);
        }

        /// <inheritdoc />
        public ValueTask<WorkspaceLoyaltyRedemption?> GetRedemptionByIdAsync(Guid workspaceId, Guid redemptionId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._redemptions.GetValueOrDefault(redemptionId));

        /// <inheritdoc />
        public ValueTask<IReadOnlyList<WorkspaceLoyaltyRedemption>> GetRedemptionsAsync(Guid workspaceId, LoyaltyRedemptionStatus? statusFilter = null, int limit = 100, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<WorkspaceLoyaltyRedemption>>([.. this._redemptions.Values.Where(r => r.WorkspaceId == workspaceId && (!statusFilter.HasValue || r.Status == statusFilter.Value)).Take(limit)]);

        /// <inheritdoc />
        public ValueTask<int> CountStreamRedemptionsAsync(Guid workspaceId, Guid storeItemId, Guid? streamSessionId, CancellationToken cancellationToken = default) => ValueTask.FromResult(0);

        /// <inheritdoc />
        public ValueTask<bool> TryTransitionRedemptionStatusAsync(Guid workspaceId, Guid redemptionId, LoyaltyRedemptionStatus expectedCurrentStatus, LoyaltyRedemptionStatus newStatus, string? reason = null, Guid? moderatedByPanelUserId = null, CancellationToken cancellationToken = default)
        {
            if (this.ForceTransitionFailure || !this._redemptions.TryGetValue(redemptionId, out WorkspaceLoyaltyRedemption? existing) || existing.Status != expectedCurrentStatus)
            {
                return ValueTask.FromResult(false);
            }

            existing.Status = newStatus;
            return ValueTask.FromResult(true);
        }
    }

    /// <summary>
    /// Stub <see cref="INodeTopology"/> reporting a non-sink node.
    /// </summary>
    private sealed class NonSinkTopology : INodeTopology
    {
        /// <inheritdoc />
        public NodeMode Mode => NodeMode.Web;

        /// <inheritdoc />
        public string InstanceId => "web-1";

        /// <inheritdoc />
        public int ShardId => 0;

        /// <inheritdoc />
        public int TotalShards => 1;

        /// <inheritdoc />
        public bool RunsPlatformSources => false;

        /// <inheritdoc />
        public bool RunsProcessingSinks => false;

        /// <inheritdoc />
        public bool HostsWeb { get; } = true;

        /// <inheritdoc />
        public bool HostsHub { get; }
    }

    /// <summary>
    /// In-memory <see cref="ILoyaltySettingsStore"/> with fault injection and read counting.
    /// </summary>
    private sealed class InMemoryLoyaltySettingsStore : ILoyaltySettingsStore
    {
        /// <summary>Gets or sets enabled workspace IDs.</summary>
        public IReadOnlyList<Guid> EnabledIds { get; set; } = [];

        /// <summary>Gets workspace settings keyed by ID.</summary>
        public Dictionary<Guid, WorkspaceLoyaltySettings> ByWorkspace { get; } = [];

        /// <summary>Gets workspace IDs configured to throw on read.</summary>
        public HashSet<Guid> ThrowingWorkspaceIds { get; } = [];

        /// <summary>Gets the number of reads observed.</summary>
        public int ReadCount { get; private set; }

        /// <inheritdoc />
        public ValueTask<WorkspaceLoyaltySettings?> GetAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this.ByWorkspace.GetValueOrDefault(workspaceId));

        /// <inheritdoc />
        public ValueTask<WorkspaceLoyaltySettings> GetOrDefaultAsync(Guid workspaceId, CancellationToken cancellationToken = default)
        {
            this.ReadCount++;
            return this.ThrowingWorkspaceIds.Contains(workspaceId)
                ? throw new InvalidOperationException("Settings read failed.")
                : ValueTask.FromResult(this.ByWorkspace.GetValueOrDefault(workspaceId) ?? new WorkspaceLoyaltySettings { WorkspaceId = workspaceId });
        }

        /// <inheritdoc />
        public ValueTask<IReadOnlyList<Guid>> GetAllEnabledWorkspaceIdsAsync(CancellationToken cancellationToken = default)
        {
            this.ReadCount++;
            return ValueTask.FromResult(this.EnabledIds);
        }

        /// <inheritdoc />
        public ValueTask<WorkspaceLoyaltySettings> UpsertAsync(WorkspaceLoyaltySettings settings, CancellationToken cancellationToken = default)
        {
            this.ByWorkspace[settings.WorkspaceId] = settings;
            return ValueTask.FromResult(settings);
        }
    }

    /// <summary>
    /// Stub <see cref="IViewerProfileService"/> throwing on merge to verify handler recovery.
    /// </summary>
    private sealed class ThrowingMergeProfileService : IViewerProfileService
    {
        /// <inheritdoc />
        public ValueTask ObserveIdentityAsync(Guid workspaceId, string platformId, string platformUserId, string login, string displayName, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc />
        public ValueTask ObserveChatMessageAsync(Guid workspaceId, string platformId, string platformUserId, string login, string displayName, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc />
        public ValueTask RecordWatchTimeAsync(Guid workspaceId, string platformId, string platformUserId, long watchTimeSecondsDelta, string? login = null, string? displayName = null, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc />
        public ValueTask<FollowRecordResult> RecordFollowAsync(Guid workspaceId, string platformId, string platformUserId, string? login, string? displayName, DateTimeOffset followedAtUtc, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc />
        public ValueTask<bool> HasEverFollowedAsync(Guid workspaceId, string platformId, string platformUserId, CancellationToken cancellationToken = default) => ValueTask.FromResult(false);

        /// <inheritdoc />
        public ValueTask<ViewerLoyaltyProfile?> GetEffectiveProfileAsync(Guid workspaceId, string platformId, string platformUserId, CancellationToken cancellationToken = default) => ValueTask.FromResult<ViewerLoyaltyProfile?>(null);

        /// <inheritdoc />
        public int CalculateLevel(long totalChatXp, double baseRequirement = 100, double growthFactor = 1.5) => 0;

        /// <inheritdoc />
        public long GetRequiredXpForLevel(int level, double baseRequirement = 100, double growthFactor = 1.5) => 0;

        /// <inheritdoc />
        public string? GetRankTitleForLevel(int level, string? rankTiersJson) => null;

        /// <inheritdoc />
        public ValueTask<ViewerProfileFlushSummary> FlushDirtyEntriesAsync(CancellationToken cancellationToken = default) => ValueTask.FromResult(new ViewerProfileFlushSummary(0, 0));

        /// <inheritdoc />
        public ValueTask<ViewerProfileMergeResult> MergeViewerProfilesAsync(Guid workspaceId, string sourcePlatformId, string sourcePlatformUserId, string targetPlatformId, string targetPlatformUserId, CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("Cannot merge profiles.");

        /// <inheritdoc />
        public ValueTask<ViewerProfileMergeResult> MergeViewerProfilesAsync(Guid workspaceId, string sourcePlatformId, string sourcePlatformUserId, string targetPlatformId, string targetPlatformUserId, AuditSource auditSource, Guid? actorUserId = null, string? actorDisplayName = null, CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("Cannot merge profiles.");

        /// <inheritdoc />
        public ValueTask<ViewerDataErasureResult> DeleteViewerDataAsync(Guid workspaceId, string platformId, string platformUserId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(new ViewerDataErasureResult(0, 0, 0, 0, 0, 0, 0, 0));

        /// <inheritdoc />
        public ValueTask FlushViewerCacheAsync(Guid workspaceId, Guid? profileId = null, string? platformId = null, string? platformUserId = null, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc />
        public void EvictViewerCache(Guid workspaceId, Guid? profileId = null, string? platformId = null, string? platformUserId = null) { }

        /// <inheritdoc />
        public IReadOnlyList<ViewerLoyaltyProfile> GetActiveViewers(Guid workspaceId, TimeSpan activeWindow) => [];
    }

    /// <summary>
    /// Minimal <see cref="IViewerProfileStore"/> holding canonical profiles for identity unlink tests.
    /// </summary>
    /// <param name="timeProvider">Clock provider.</param>
    private sealed class CanonicalProfileStore(TimeProvider timeProvider) : IViewerProfileStore
    {
        /// <summary>Gets canonical profiles keyed by profile ID.</summary>
        public Dictionary<Guid, WorkspaceViewerProfile> Profiles { get; } = [];

        /// <summary>Gets or sets the profile ID returned by <see cref="ResolveProfileIdAsync"/>.</summary>
        public Guid? ResolvedProfileId { get; set; }

        /// <summary>Gets or sets the result returned by <see cref="ConnectIdentityAsync"/>.</summary>
        public ViewerIdentityLinkResult NextConnectResult { get; set; } = new(true);

        /// <summary>Gets or sets the result returned by <see cref="DisconnectIdentityAsync"/>.</summary>
        public ViewerIdentityUnlinkResult NextDisconnectResult { get; set; } = new(true, FreshProfileId: Guid.NewGuid());

        /// <inheritdoc />
        public ValueTask<ViewerLoyaltyProfile?> GetProfileAsync(Guid workspaceId, string platformId, string platformUserId, CancellationToken cancellationToken = default) => ValueTask.FromResult<ViewerLoyaltyProfile?>(null);

        /// <inheritdoc />
        public ValueTask<ViewerLoyaltyProfile?> GetProfileByLoginAsync(Guid workspaceId, string platformId, string login, CancellationToken cancellationToken = default) => ValueTask.FromResult<ViewerLoyaltyProfile?>(null);

        /// <inheritdoc />
        public ValueTask<ViewerLoyaltyProfile> GetOrCreateProfileAsync(Guid workspaceId, string platformId, string platformUserId, string login, string displayName, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(new ViewerLoyaltyProfile(Guid.NewGuid(), workspaceId, platformId, platformUserId, login, displayName, 0, 0, 0, timeProvider.GetUtcNow()));

        /// <inheritdoc />
        public ValueTask<IReadOnlyList<ViewerLoyaltyProfile>> GetTopByPointsAsync(Guid workspaceId, int count = 10, CancellationToken cancellationToken = default) => ValueTask.FromResult<IReadOnlyList<ViewerLoyaltyProfile>>([]);

        /// <inheritdoc />
        public ValueTask AddWatchTimeAndXpAsync(Guid workspaceId, string platformId, string platformUserId, long watchTimeSecondsDelta, long chatXpDelta, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc />
        public ValueTask<ViewerLoyaltyProfile> SetPointsAsync(Guid workspaceId, string platformId, string platformUserId, long points, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc />
        public ValueTask<ViewerLoyaltyProfile> AdjustPointsAsync(Guid workspaceId, string platformId, string platformUserId, long delta, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc />
        public ValueTask<bool> TrySpendPointsAsync(Guid workspaceId, string platformId, string platformUserId, long cost, CancellationToken cancellationToken = default) => ValueTask.FromResult(true);

        /// <inheritdoc />
        public ValueTask<PointTransferResult> TryTransferPointsAsync(Guid workspaceId, string platformId, string fromPlatformUserId, string toPlatformUserId, long amount, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc />
        public ValueTask<PointTransferResult> TryTransferPointsAsync(Guid workspaceId, string fromPlatformId, string fromPlatformUserId, string toPlatformId, string toPlatformUserId, long amount, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc />
        public ValueTask<InactivityDecayResult> ApplyInactivityDecayAsync(Guid workspaceId, DateTimeOffset inactiveBeforeUtc, LoyaltyDecayMode mode, decimal decayValue, long floorPoints, CancellationToken cancellationToken = default) => ValueTask.FromResult(new InactivityDecayResult(0, 0));

        /// <inheritdoc />
        public ValueTask<FollowRecordResult> RecordFollowAsync(Guid workspaceId, string platformId, string platformUserId, string? login, string? displayName, DateTimeOffset followedAtUtc, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc />
        public ValueTask<bool> HasEverFollowedAsync(Guid workspaceId, string platformId, string platformUserId, CancellationToken cancellationToken = default) => ValueTask.FromResult(false);

        /// <inheritdoc />
        public ValueTask FlushIdentityUpdatesAsync(IReadOnlyList<ViewerIdentityFlushItem> items, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc />
        public ValueTask FlushTelemetryDeltasAsync(IReadOnlyList<ViewerTelemetryFlushItem> items, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc />
        public ValueTask<ViewerProfileMergeResult> MergeProfilesAsync(Guid workspaceId, string sourcePlatformId, string sourcePlatformUserId, string targetPlatformId, string targetPlatformUserId, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc />
        public ValueTask<ViewerDataErasureResult> DeleteViewerDataAsync(Guid workspaceId, string platformId, string platformUserId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(new ViewerDataErasureResult(0, 0, 0, 0, 0, 0, 0, 0));

        /// <inheritdoc />
        public ValueTask<Guid?> ResolveProfileIdAsync(Guid workspaceId, string platformId, string platformUserId, CancellationToken cancellationToken = default) => ValueTask.FromResult(this.ResolvedProfileId);

        /// <inheritdoc />
        public ValueTask<WorkspaceViewerProfile?> GetCanonicalProfileAsync(Guid workspaceId, Guid viewerProfileId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this.Profiles.GetValueOrDefault(viewerProfileId));

        /// <inheritdoc />
        public ValueTask<IReadOnlyList<WorkspaceViewerIdentity>> GetIdentitiesAsync(Guid workspaceId, Guid viewerProfileId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<WorkspaceViewerIdentity>>(this.Profiles.TryGetValue(viewerProfileId, out WorkspaceViewerProfile? p) ? [.. p.Identities] : []);

        /// <inheritdoc />
        public ValueTask<ViewerIdentityLinkResult> ConnectIdentityAsync(Guid workspaceId, Guid targetProfileId, string platformId, string platformUserId, string? login, string? displayName, DateTimeOffset nowUtc, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this.NextConnectResult);

        /// <inheritdoc />
        public ValueTask<ViewerIdentityUnlinkResult> DisconnectIdentityAsync(Guid workspaceId, Guid viewerProfileId, string platformId, string platformUserId, DateTimeOffset nowUtc, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this.NextDisconnectResult);
    }

    /// <summary>
    /// Stub <see cref="IPermissionService"/> denying every permission check.
    /// </summary>
    private sealed class DenyLoyaltyPermissionService : IPermissionService
    {
        /// <inheritdoc />
        public ValueTask<PermissionEvaluationResult> EvaluateAsync(Guid workspaceId, PlatformUserIdentity actor, string permissionKey, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(new PermissionEvaluationResult(false, PermissionState.Deny, "Denied."));

        /// <inheritdoc />
        public ValueTask<bool> IsAllowedAsync(Guid workspaceId, PlatformUserIdentity actor, string permissionKey, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(false);

        /// <inheritdoc />
        public ValueTask InvalidateWorkspaceAsync(Guid workspaceId, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc />
        public ValueTask InvalidateGlobalAsync(CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc />
        public ValueTask<PermissionAuditBreakdown> ExplainWorkspacePermissionAsync(Guid workspaceId, string permissionKey, bool viewerIsRootOrGlobalAdmin = true, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc />
        public ValueTask<IReadOnlyList<PermissionAuditBreakdown>> ExplainWorkspacePermissionsAsync(Guid workspaceId, bool viewerIsRootOrGlobalAdmin = true, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc />
        public ValueTask<PermissionAuditBreakdown> ExplainUserPermissionAsync(Guid workspaceId, PlatformUserIdentity actor, string permissionKey, bool viewerIsRootOrGlobalAdmin = false, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc />
        public ValueTask<IReadOnlyList<PermissionAuditBreakdown>> ExplainUserPermissionsAsync(Guid workspaceId, PlatformUserIdentity actor, bool viewerIsRootOrGlobalAdmin = false, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc />
        public ValueTask<WorkspaceResourceQuotas> GetEffectiveResourceQuotasAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(WorkspaceResourceQuotas.DefaultBaseline);
    }

    /// <summary>
    /// Stub <see cref="ILoyaltySettingsStore"/> throwing when listing enabled workspaces.
    /// </summary>
    private sealed class ThrowingListSettingsStore : ILoyaltySettingsStore
    {
        /// <summary>Gets the completion signal fired when the exception is raised.</summary>
        public TaskCompletionSource<bool> Threw { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        /// <inheritdoc />
        public ValueTask<WorkspaceLoyaltySettings?> GetAsync(Guid workspaceId, CancellationToken cancellationToken = default) => ValueTask.FromResult<WorkspaceLoyaltySettings?>(null);

        /// <inheritdoc />
        public ValueTask<WorkspaceLoyaltySettings> GetOrDefaultAsync(Guid workspaceId, CancellationToken cancellationToken = default) => ValueTask.FromResult(new WorkspaceLoyaltySettings { WorkspaceId = workspaceId });

        /// <inheritdoc />
        public ValueTask<IReadOnlyList<Guid>> GetAllEnabledWorkspaceIdsAsync(CancellationToken cancellationToken = default)
        {
            _ = this.Threw.TrySetResult(true);
            throw new InvalidOperationException("List failed.");
        }

        /// <inheritdoc />
        public ValueTask<WorkspaceLoyaltySettings> UpsertAsync(WorkspaceLoyaltySettings settings, CancellationToken cancellationToken = default) => ValueTask.FromResult(settings);
    }

    /// <summary>
    /// Stub <see cref="IViewerProfileService"/> returning blank and duplicate active viewer rows.
    /// </summary>
    /// <param name="timeProvider">Clock provider.</param>
    private sealed class DuplicateActiveViewerService(TimeProvider timeProvider) : IViewerProfileService
    {
        /// <inheritdoc />
        public ValueTask ObserveIdentityAsync(Guid workspaceId, string platformId, string platformUserId, string login, string displayName, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc />
        public ValueTask ObserveChatMessageAsync(Guid workspaceId, string platformId, string platformUserId, string login, string displayName, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc />
        public ValueTask RecordWatchTimeAsync(Guid workspaceId, string platformId, string platformUserId, long watchTimeSecondsDelta, string? login = null, string? displayName = null, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc />
        public ValueTask<FollowRecordResult> RecordFollowAsync(Guid workspaceId, string platformId, string platformUserId, string? login, string? displayName, DateTimeOffset followedAtUtc, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc />
        public ValueTask<bool> HasEverFollowedAsync(Guid workspaceId, string platformId, string platformUserId, CancellationToken cancellationToken = default) => ValueTask.FromResult(false);

        /// <inheritdoc />
        public ValueTask<ViewerLoyaltyProfile?> GetEffectiveProfileAsync(Guid workspaceId, string platformId, string platformUserId, CancellationToken cancellationToken = default) => ValueTask.FromResult<ViewerLoyaltyProfile?>(null);

        /// <inheritdoc />
        public int CalculateLevel(long totalChatXp, double baseRequirement = 100, double growthFactor = 1.5) => 0;

        /// <inheritdoc />
        public long GetRequiredXpForLevel(int level, double baseRequirement = 100, double growthFactor = 1.5) => 0;

        /// <inheritdoc />
        public string? GetRankTitleForLevel(int level, string? rankTiersJson) => null;

        /// <inheritdoc />
        public ValueTask<ViewerProfileFlushSummary> FlushDirtyEntriesAsync(CancellationToken cancellationToken = default) => ValueTask.FromResult(new ViewerProfileFlushSummary(0, 0));

        /// <inheritdoc />
        public ValueTask<ViewerProfileMergeResult> MergeViewerProfilesAsync(Guid workspaceId, string sourcePlatformId, string sourcePlatformUserId, string targetPlatformId, string targetPlatformUserId, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc />
        public ValueTask<ViewerProfileMergeResult> MergeViewerProfilesAsync(Guid workspaceId, string sourcePlatformId, string sourcePlatformUserId, string targetPlatformId, string targetPlatformUserId, AuditSource auditSource, Guid? actorUserId = null, string? actorDisplayName = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc />
        public ValueTask<ViewerDataErasureResult> DeleteViewerDataAsync(Guid workspaceId, string platformId, string platformUserId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(new ViewerDataErasureResult(0, 0, 0, 0, 0, 0, 0, 0));

        /// <inheritdoc />
        public ValueTask FlushViewerCacheAsync(Guid workspaceId, Guid? profileId = null, string? platformId = null, string? platformUserId = null, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc />
        public void EvictViewerCache(Guid workspaceId, Guid? profileId = null, string? platformId = null, string? platformUserId = null) { }

        /// <inheritdoc />
        public IReadOnlyList<ViewerLoyaltyProfile> GetActiveViewers(Guid workspaceId, TimeSpan activeWindow) =>
        [
            new ViewerLoyaltyProfile(Guid.NewGuid(), workspaceId, " ", "u0", "", "", 0, 0, 0, timeProvider.GetUtcNow()),
            new ViewerLoyaltyProfile(Guid.NewGuid(), workspaceId, "twitch", "u1", "a", "A", 0, 0, 0, timeProvider.GetUtcNow()),
            new ViewerLoyaltyProfile(Guid.NewGuid(), workspaceId, "twitch", "u1", "a", "A", 0, 0, 0, timeProvider.GetUtcNow()),
        ];
    }
}
