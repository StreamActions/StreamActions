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
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using StreamActions.Core.Counters;
using StreamActions.Core.Entities.Features;
using StreamActions.Core.Entities.Permissions;
using StreamActions.Core.Entities.Workspaces;
using StreamActions.Core.Events;
using StreamActions.Core.Loyalty;
using StreamActions.Core.Messaging;
using StreamActions.Core.Moderation;
using StreamActions.Core.Overlays;
using StreamActions.Core.Tests.Commands;
using StreamActions.Core.Workspaces;
using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using Xunit;

namespace StreamActions.Core.Tests.Loyalty;

/// <summary>
/// Unit tests for <see cref="PointsCommandHandler"/>, <see cref="UserManagementCommandHandler"/>,
/// <see cref="ChatMessagePipeline"/> loyalty wiring, and <see cref="PlatformEventCoordinator"/> ledger-immediate loyalty hooks.
/// </summary>
public sealed class LoyaltyCommandsAndPipelineTests
{
    #region PointsCommandHandler

    [Fact]
    [Trait("Member", "PointsCommandHandler")]
    public async Task PointsCommandHandlerSupportsBalanceTopTransferAndModeratedAdminSubcommands()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Guid workspaceId = CommandTestHarness.DefaultWorkspaceId;
        FakeTimeProvider fakeTime = new(new DateTimeOffset(2026, 7, 3, 12, 0, 0, TimeSpan.Zero));
        InMemoryViewerProfileStore profileStore = new(fakeTime);
        InMemoryLoyaltySettingsStore settingsStore = new();
        settingsStore.UpsertDirect(new WorkspaceLoyaltySettings
        {
            WorkspaceId = workspaceId,
            IsLoyaltyEnabled = true,
            CurrencySingularName = "star",
            CurrencyPluralName = "stars",
        });

        profileStore.SeedProfile(new ViewerLoyaltyProfile(Guid.CreateVersion7(), workspaceId, "twitch", "u1", "alice", "Alice", 200, 0, 0, fakeTime.GetUtcNow()));
        profileStore.SeedProfile(new ViewerLoyaltyProfile(Guid.CreateVersion7(), workspaceId, "twitch", "u2", "bob", "Bob", 50, 0, 0, fakeTime.GetUtcNow()));

        ViewerProfileService viewerProfileService = new(profileStore, settingsStore, timeProvider: fakeTime);
        await viewerProfileService.ObserveChatMessageAsync(workspaceId, "twitch", "u1", "alice", "Alice", ct);

        LoyaltyPointsService pointsService = new(profileStore, settingsStore, viewerProfileService, fakeTime);
        LoyaltySettingsProvider settingsProvider = new(settingsStore);

        await using CommandTestHarness.DispatcherTestRig rig = CommandTestHarness.CreateRig();
        rig.PermissionStore.Grants.Add(new PermissionGrant
        {
            Id = Guid.NewGuid(),
            GroupId = rig.ModeratorGroupId,
            PermissionKey = BuiltInPermissionKeys.UiLoyaltyManage,
            State = PermissionState.Allow,
        });
        PointsCommandHandler pointsHandler = new(
            pointsService,
            profileStore,
            settingsProvider,
            scopeFactory: null,
            permissionService: rig.PermissionService,
            localizer: rig.Localizer);
        rig.BuiltInRegistry.Register(pointsHandler);

        // 1. !points -> self balance
        CommandDispatchResult selfResult = await rig.Dispatcher.DispatchAsync(
            CommandTestHarness.CreateChatCommand("points", userId: "u1", username: "alice", displayName: "Alice"),
            ct);
        _ = selfResult.Executed.Should().BeTrue();
        _ = rig.OutboundDispatcher.Messages[^1].Message.Should().Contain("200 stars");

        // 2. !points @bob -> target balance
        CommandDispatchResult targetResult = await rig.Dispatcher.DispatchAsync(
            CommandTestHarness.CreateChatCommand("points", ["@bob"], userId: "u1", username: "alice", displayName: "Alice"),
            ct);
        _ = targetResult.Executed.Should().BeTrue();
        _ = rig.OutboundDispatcher.Messages[^1].Message.Should().Contain("Bob has 50 stars");

        // 3. !points top 2 -> leaderboard
        CommandDispatchResult topResult = await rig.Dispatcher.DispatchAsync(
            CommandTestHarness.CreateChatCommand("points", ["top", "2"], userId: "u1", username: "alice", displayName: "Alice"),
            ct);
        _ = topResult.Executed.Should().BeTrue();
        _ = rig.OutboundDispatcher.Messages[^1].Message.Should().Contain("1. Alice (200), 2. Bob (50)");

        // 4. !points transfer @bob 75 -> atomic transfer
        CommandDispatchResult transferResult = await rig.Dispatcher.DispatchAsync(
            CommandTestHarness.CreateChatCommand("points", ["transfer", "@bob", "75"], userId: "u1", username: "alice", displayName: "Alice"),
            ct);
        _ = transferResult.Executed.Should().BeTrue();
        _ = (await pointsService.GetBalanceAsync(workspaceId, "twitch", "u1", ct)).Should().Be(125L);
        _ = (await pointsService.GetBalanceAsync(workspaceId, "twitch", "u2", ct)).Should().Be(125L);

        // 5. Viewer cannot run add/take/set/all
        CommandDispatchResult deniedAdd = await rig.Dispatcher.DispatchAsync(
            CommandTestHarness.CreateChatCommand("points", ["add", "bob", "100"], userId: "u1", username: "alice", displayName: "Alice"),
            ct);
        _ = deniedAdd.Status.Should().Be(CommandDispatchStatus.PermissionDenied);

        // 6. Moderator can run add, take, set, and all
        _ = await rig.Dispatcher.DispatchAsync(
            CommandTestHarness.CreateChatCommand("points", ["add", "bob", "25"], userId: "mod1", username: "mod", displayName: "Mod", designations: PlatformUserDesignations.Moderator),
            ct);
        _ = (await pointsService.GetBalanceAsync(workspaceId, "twitch", "u2", ct)).Should().Be(150L);

        _ = await rig.Dispatcher.DispatchAsync(
            CommandTestHarness.CreateChatCommand("points", ["take", "bob", "50"], userId: "mod1", username: "mod", displayName: "Mod", designations: PlatformUserDesignations.Moderator),
            ct);
        _ = (await pointsService.GetBalanceAsync(workspaceId, "twitch", "u2", ct)).Should().Be(100L);

        _ = await rig.Dispatcher.DispatchAsync(
            CommandTestHarness.CreateChatCommand("points", ["set", "bob", "1"], userId: "mod1", username: "mod", displayName: "Mod", designations: PlatformUserDesignations.Moderator),
            ct);
        _ = (await pointsService.GetBalanceAsync(workspaceId, "twitch", "u2", ct)).Should().Be(1L);
        _ = rig.OutboundDispatcher.Messages[^1].Message.Should().Contain("1 star");

        _ = await rig.Dispatcher.DispatchAsync(
            CommandTestHarness.CreateChatCommand("points", ["all", "40"], userId: "mod1", username: "mod", displayName: "Mod", designations: PlatformUserDesignations.Moderator),
            ct);
        _ = (await pointsService.GetBalanceAsync(workspaceId, "twitch", "u1", ct)).Should().Be(165L);
    }

    #endregion

    #region UserManagementCommandHandler

    [Fact]
    [Trait("Member", "UserManagementCommandHandler")]
    public async Task UserManagementCommandHandlerSupportsCrossPlatformMergeAndGdprEraseWithPermissionGating()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Guid workspaceId = CommandTestHarness.DefaultWorkspaceId;
        FakeTimeProvider fakeTime = new(new DateTimeOffset(2026, 7, 3, 12, 0, 0, TimeSpan.Zero));
        InMemoryViewerProfileStore profileStore = new(fakeTime);
        InMemoryLoyaltySettingsStore settingsStore = new();
        ViewerProfileService viewerProfileService = new(profileStore, settingsStore, timeProvider: fakeTime);

        profileStore.SeedProfile(new ViewerLoyaltyProfile(Guid.CreateVersion7(), workspaceId, "discord", "d-1", "alice_dc", "AliceDC", 300, 120, 40, fakeTime.GetUtcNow()));
        profileStore.SeedProfile(new ViewerLoyaltyProfile(Guid.CreateVersion7(), workspaceId, "twitch", "t-1", "alice", "Alice", 200, 60, 10, fakeTime.GetUtcNow()));

        await using CommandTestHarness.DispatcherTestRig rig = CommandTestHarness.CreateRig();
        rig.PermissionStore.Grants.Add(new PermissionGrant
        {
            Id = Guid.NewGuid(),
            GroupId = rig.ModeratorGroupId,
            PermissionKey = BuiltInPermissionKeys.UiLoyaltyManage,
            State = PermissionState.Allow,
        });
        UserManagementCommandHandler userHandler = new(viewerProfileService, profileStore, rig.Localizer);
        rig.BuiltInRegistry.Register(userHandler);

        // Unprivileged viewer denied
        CommandDispatchResult denied = await rig.Dispatcher.DispatchAsync(
            CommandTestHarness.CreateChatCommand("bot", ["user", "merge", "discord:alice_dc", "twitch:alice"], userId: "u1", username: "alice", displayName: "Alice"),
            ct);
        _ = denied.Status.Should().Be(CommandDispatchStatus.PermissionDenied);

        // Broadcaster merges discord:alice_dc -> twitch:alice
        CommandDispatchResult mergeResult = await rig.Dispatcher.DispatchAsync(
            CommandTestHarness.CreateChatCommand("bot", ["user", "merge", "discord:alice_dc", "twitch:alice"], userId: "broadcaster", username: "streamer", displayName: "Streamer", designations: PlatformUserDesignations.Broadcaster),
            ct);
        _ = mergeResult.Executed.Should().BeTrue();
        _ = (await profileStore.GetProfileAsync(workspaceId, "discord", "d-1", ct)).Should().BeNull();
        ViewerLoyaltyProfile? merged = await profileStore.GetProfileAsync(workspaceId, "twitch", "t-1", ct);
        _ = merged.Should().NotBeNull();
        _ = merged!.Points.Should().Be(500L);

        // Moderator erases twitch:alice
        CommandDispatchResult eraseResult = await rig.Dispatcher.DispatchAsync(
            CommandTestHarness.CreateChatCommand("bot", ["user", "erase", "alice"], userId: "mod1", username: "mod", displayName: "Mod", designations: PlatformUserDesignations.Moderator),
            ct);
        _ = eraseResult.Executed.Should().BeTrue();
        _ = (await profileStore.GetProfileAsync(workspaceId, "twitch", "t-1", ct)).Should().BeNull();
    }

    [Fact]
    [Trait("Member", "UserManagementCommandHandler")]
    public async Task UserManagementCommandHandlerMergeCommandRejectsSameCanonicalProfileAndRecordsAuditLog()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Guid workspaceId = CommandTestHarness.DefaultWorkspaceId;
        FakeTimeProvider fakeTime = new(new DateTimeOffset(2026, 7, 3, 12, 0, 0, TimeSpan.Zero));
        InMemoryViewerProfileStore profileStore = new(fakeTime);
        InMemoryLoyaltySettingsStore settingsStore = new();
        InMemoryAuditLogService auditLogService = new();
        ViewerProfileService viewerProfileService = new(profileStore, settingsStore, timeProvider: fakeTime, auditLogService: auditLogService);

        Guid sharedProfileId = Guid.CreateVersion7();
        profileStore.SeedProfile(new ViewerLoyaltyProfile(sharedProfileId, workspaceId, "twitch", "t-1", "alice", "Alice", 200, 60, 10, fakeTime.GetUtcNow()));
        profileStore.LinkIdentity(workspaceId, sharedProfileId, "discord", "d-1", "alice_dc", "AliceDC");
        profileStore.SeedProfile(new ViewerLoyaltyProfile(Guid.CreateVersion7(), workspaceId, "youtube", "y-1", "alice_yt", "AliceYT", 50, 30, 5, fakeTime.GetUtcNow()));

        await using CommandTestHarness.DispatcherTestRig rig = CommandTestHarness.CreateRig();
        UserManagementCommandHandler userHandler = new(viewerProfileService, profileStore, rig.Localizer);
        rig.BuiltInRegistry.Register(userHandler);

        // Merging two identities already on the same canonical profile is rejected
        CommandDispatchResult sameProfileResult = await rig.Dispatcher.DispatchAsync(
            CommandTestHarness.CreateChatCommand("bot", ["user", "merge", "discord:alice_dc", "twitch:alice"], userId: "broadcaster", username: "streamer", displayName: "Streamer", designations: PlatformUserDesignations.Broadcaster),
            ct);
        _ = sameProfileResult.Executed.Should().BeTrue();
        _ = rig.OutboundDispatcher.Messages[^1].Message.Should().Contain("must differ");
        _ = auditLogService.Entries.Should().BeEmpty();

        // Merging youtube:alice_yt into twitch:alice succeeds and records a ChatCommand audit log
        CommandDispatchResult mergeResult = await rig.Dispatcher.DispatchAsync(
            CommandTestHarness.CreateChatCommand("bot", ["user", "merge", "youtube:alice_yt", "twitch:alice"], userId: "broadcaster", username: "streamer", displayName: "Streamer", designations: PlatformUserDesignations.Broadcaster),
            ct);
        _ = mergeResult.Executed.Should().BeTrue();
        _ = (await profileStore.GetProfileAsync(workspaceId, "twitch", "t-1", ct))!.Points.Should().Be(250L);
        _ = auditLogService.Entries.Should().ContainSingle();
        _ = auditLogService.Entries[0].Source.Should().Be(AuditSource.ChatCommand);
        _ = auditLogService.Entries[0].ActionType.Should().Be("ViewerProfileMerged");
        _ = auditLogService.Entries[0].ActorDisplayName.Should().Be("Streamer");
    }

    #endregion

    #region ChatMessagePipelineWiring

    [Fact]
    [Trait("Member", "ProcessChatMessageAsync")]
    public async Task ChatMessagePipelineObservesIdentityAndAccruesXpOnAllowedMessagesAndSkipsBlockedMessages()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Guid workspaceId = CommandTestHarness.DefaultWorkspaceId;
        FakeTimeProvider fakeTime = new(new DateTimeOffset(2026, 7, 3, 12, 0, 0, TimeSpan.Zero));
        InMemoryViewerProfileStore profileStore = new(fakeTime);
        InMemoryLoyaltySettingsStore settingsStore = new();
        settingsStore.UpsertDirect(new WorkspaceLoyaltySettings
        {
            WorkspaceId = workspaceId,
            IsLoyaltyEnabled = true,
            IsXpEnabled = true,
            XpPerChatMessage = 20,
            XpChatCooldownSeconds = 60,
        });

        ViewerProfileService viewerProfileService = new(profileStore, settingsStore, timeProvider: fakeTime);
        StubModerationService moderationService = new();

        ChatMessagePipeline pipeline = new(
            moderationService,
            timeProvider: fakeTime,
            viewerProfileService: viewerProfileService);

        ChatCommand blockedMsg = CommandTestHarness.CreateChatCommand("hello", userId: "u-blocked", username: "blocked", displayName: "Blocked");
        _ = await pipeline.ProcessChatMessageAsync(
            new ChatMessage(workspaceId, "twitch", "m1", blockedMsg.Sender, blockedMsg.Channel, "badword", fakeTime.GetUtcNow(), null, false),
            cancellationToken: ct);

        _ = (await viewerProfileService.GetEffectiveProfileAsync(workspaceId, "twitch", "u-blocked", ct)).Should().BeNull();

        ChatCommand allowedMsg = CommandTestHarness.CreateChatCommand("hello", userId: "u-good", username: "gooduser", displayName: "GoodUser");
        _ = await pipeline.ProcessChatMessageAsync(
            new ChatMessage(workspaceId, "twitch", "m2", allowedMsg.Sender, allowedMsg.Channel, "hello stream!", fakeTime.GetUtcNow(), null, false),
            cancellationToken: ct);

        ViewerLoyaltyProfile? effective = await viewerProfileService.GetEffectiveProfileAsync(workspaceId, "twitch", "u-good", ct);
        _ = effective.Should().NotBeNull();
        _ = effective!.LastKnownLogin.Should().Be("gooduser");
        _ = effective.LastKnownDisplayName.Should().Be("GoodUser");
        _ = effective.ChatXp.Should().Be(20L);
    }

    #endregion

    #region PlatformEventCoordinatorWiring

    [Fact]
    [Trait("Member", "ProcessEventAsync")]
    public async Task PlatformEventCoordinatorExecutesLedgerImmediateFollowSubResubAndGiftSubAwardsEvenWhenAlertsHeldOrPaused()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Guid workspaceId = Guid.CreateVersion7();
        FakeTimeProvider fakeTime = new(new DateTimeOffset(2026, 7, 3, 12, 0, 0, TimeSpan.Zero));
        InMemoryViewerProfileStore profileStore = new(fakeTime);
        InMemoryLoyaltySettingsStore settingsStore = new();
        settingsStore.UpsertDirect(new WorkspaceLoyaltySettings
        {
            WorkspaceId = workspaceId,
            IsLoyaltyEnabled = true,
            SubBaseAwardPoints = 100,
            ResubBaseAwardPoints = 150,
            GiftSubGiverPointsPerSub = 100,
            AwardGiftSubRecipientBonus = true,
            GiftSubRecipientBonusPoints = 40,
            Tier1Multiplier = 1.5m,
            Tier2Multiplier = 2.0m,
            Tier3Multiplier = 3.0m,
        });

        ViewerProfileService viewerProfileService = new(profileStore, settingsStore, timeProvider: fakeTime);
        LoyaltyPointsService pointsService = new(profileStore, settingsStore, viewerProfileService, fakeTime);

        using InMemoryEventBus eventBus = new(NullLogger<InMemoryEventBus>.Instance);
        InMemoryModerationStore moderationStore = new();
        _ = await moderationStore.UpsertFilterRuleAsync(new ModerationFilterRule
        {
            Id = Guid.CreateVersion7(),
            WorkspaceId = workspaceId,
            Name = "Hold badphrase",
            Category = ModerationFilterCategory.BannedPhrases,
            RuleType = ModerationFilterRuleType.Phrase,
            Pattern = "badphrase",
            IsEnabled = true,
        }, ct);

        CommandTestHarness.RecordingOutboundChatDispatcher chatDispatcher = new();
        InMemoryAnnouncementQueueService queueService = new(outboundChatDispatcher: chatDispatcher, timeProvider: fakeTime);
        await queueService.SetHoldReasonAsync(workspaceId, QueuePauseReason.Manual, AnnouncementHoldScope.All, "streamer", ct);

        using GiftSubDebounceAggregator giftSubAggregator = new(fakeTime);
        IEventReplayDeduplicationService replayDedup = new EventReplayDeduplicationService(timeProvider: fakeTime);
        ModerationService moderationService = new(moderationStore, new PermitService(moderationStore, fakeTime), new ModerationPolicyEvaluator(fakeTime), new ModerationEnforcementExecutor(chatDispatcher), timeProvider: fakeTime);

        PlatformEventCoordinator coordinator = new(
            replayDedup,
            queueService,
            giftSubAggregator,
            moderationService: moderationService,
            eventBus: eventBus,
            timeProvider: fakeTime,
            viewerProfileService: viewerProfileService,
            loyaltyPointsService: pointsService);

        // 1. Follow while queue is paused -> HasEverFollowed persisted immediately!
        PlatformEventProcessingResult followRes = await coordinator.ProcessEventAsync(
            new NormalizedPlatformEvent(
                workspaceId,
                "twitch",
                PlatformEventOrigin.Primary,
                "ch-1",
                "streamer",
                "evt-follow",
                "follow",
                ActorUserId: "follower-1",
                ActorLogin: "follower1",
                ActorDisplayName: "Follower1",
                OccurredAtUtc: fakeTime.GetUtcNow()),
            ct);
        _ = followRes.Accepted.Should().BeTrue();
        _ = (await viewerProfileService.HasEverFollowedAsync(workspaceId, "twitch", "follower-1", ct)).Should().BeTrue();

        // 2. Subscribe held for moderation (badphrase in ViewerMessageText) -> sub bonus STILL awarded immediately!
        PlatformEventProcessingResult subRes = await coordinator.ProcessEventAsync(
            new NormalizedPlatformEvent(
                workspaceId,
                "twitch",
                PlatformEventOrigin.Primary,
                "ch-1",
                "streamer",
                "evt-sub",
                "subscribe",
                ActorUserId: "sub-1",
                ActorLogin: "sub1",
                ActorDisplayName: "Sub1",
                ViewerMessageText: "badphrase message",
                Metadata: new Dictionary<string, string> { ["tier"] = "2000" }),
            ct);
        _ = subRes.WasHeldForModeration.Should().BeTrue();
        _ = (await pointsService.GetBalanceAsync(workspaceId, "twitch", "sub-1", ct)).Should().Be(200L);

        // 3. Resub -> resub bonus with Tier3 multiplier (150 * 3 = 450)
        _ = await coordinator.ProcessEventAsync(
            new NormalizedPlatformEvent(
                workspaceId,
                "twitch",
                PlatformEventOrigin.Primary,
                "ch-1",
                "streamer",
                "evt-resub",
                "resub",
                ActorUserId: "resub-1",
                ActorLogin: "resub1",
                ActorDisplayName: "Resub1",
                Metadata: new Dictionary<string, string> { ["sub_tier"] = "3000" }),
            ct);
        _ = (await pointsService.GetBalanceAsync(workspaceId, "twitch", "resub-1", ct)).Should().Be(450L);

        // 4. Gift sub -> giver (2 * 100 * 1.5 = 300) + recipient (40) awarded immediately!
        _ = await coordinator.ProcessEventAsync(
            new NormalizedPlatformEvent(
                workspaceId,
                "twitch",
                PlatformEventOrigin.Primary,
                "ch-1",
                "streamer",
                "evt-giftsub",
                "gift_sub",
                ActorUserId: "giver-1",
                ActorLogin: "giver1",
                ActorDisplayName: "Giver1",
                TargetUserId: "recipient-1",
                Metadata: new Dictionary<string, string> { ["tier"] = "1000", ["total"] = "2" }),
            ct);
        _ = (await pointsService.GetBalanceAsync(workspaceId, "twitch", "giver-1", ct)).Should().Be(300L);
        _ = (await pointsService.GetBalanceAsync(workspaceId, "twitch", "recipient-1", ct)).Should().Be(40L);
    }

    #endregion

    #region AddStreamActionsCore

    [Fact]
    [Trait("Member", "AddStreamActionsCore")]
    public async Task AddStreamActionsCoreRegistersLoyaltyEconomyCountersAndBuiltInCommandsWithoutCaptiveDependencies()
    {
        ConfigurationBuilder configBuilder = new();
        IConfiguration configuration = configBuilder.Build();

        ServiceCollection services = new();
        _ = services.AddLogging();
        _ = services.AddStreamActionsCore(configuration);

        ServiceProvider provider = services.BuildServiceProvider(new ServiceProviderOptions
        {
            ValidateScopes = true,
            ValidateOnBuild = false,
        });

        await using (provider.ConfigureAwait(false))
        {
            _ = provider.GetRequiredService<ILoyaltyPointsService>().Should().NotBeNull();
            _ = provider.GetRequiredService<ICounterService>().Should().NotBeNull();

            IEnumerable<IHostedService> hostedServices = provider.GetServices<IHostedService>();
            _ = hostedServices.Should().ContainSingle(static s => s is LoyaltyEconomyHostedService);

            IBuiltInCommandRegistry registry = provider.GetRequiredService<IBuiltInCommandRegistry>();
            _ = registry.ResolveByCommandId("bot.points").Should().NotBeNull();
            _ = registry.ResolveByCommandId("bot.user").Should().NotBeNull();
        }
    }

    #endregion

    /// <summary>
    /// Stub moderation service blocking messages containing <c>"badword"</c>.
    /// </summary>
    private sealed class StubModerationService : IModerationService
    {
        /// <inheritdoc/>
        public ValueTask<ModerationResult> EvaluateAndEnforceMessageAsync(IChatMessage message, string? currentGame = null, string? currentTitle = null, bool isSuspiciousUser = false, CancellationToken cancellationToken = default) =>
            message.RawText.Contains("badword", StringComparison.OrdinalIgnoreCase)
                ? ValueTask.FromResult(new ModerationResult
                {
                    IsAllowed = false,
                    RecommendedAction = ModerationActionType.DeleteOnly,
                    FilterCategory = ModerationFilterCategory.BannedPhrases,
                    MatchedRuleName = "BlockedWord",
                })
                : ValueTask.FromResult(new ModerationResult { IsAllowed = true });

        /// <inheritdoc/>
        public ValueTask<AlertPayloadModerationResult> EvaluateAlertPayloadAsync(Guid workspaceId, string? actorDisplayName, string? viewerMessageText, string eventCategory, string? currentGame = null, string? currentTitle = null, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(new AlertPayloadModerationResult { IsAllowed = true });

        /// <inheritdoc/>
        public ValueTask<ModerationSimulationResult> SimulateAsync(Guid workspaceId, string sampleText, string? currentGame = null, string? currentTitle = null, bool isFirstMessage = false, int? accountAgeDays = null, bool isSuspiciousUser = false, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<int> ResetUserStrikesAsync(Guid workspaceId, string platformId, string platformUserId, ModerationFilterCategory? category = null, string? forgivenByUserId = null, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(0);

        /// <inheritdoc/>
        public FilterValidationResult ValidateFilterRule(ModerationFilterRule rule) =>
            throw new NotSupportedException();

        /// <inheritdoc/>
        public void InvalidateWorkspaceCache(Guid workspaceId)
        {
        }
    }

    /// <summary>
    /// In-memory <see cref="IViewerProfileStore"/> test double supporting merge, erasure, follow tracking, and points.
    /// </summary>
    private sealed class InMemoryViewerProfileStore(TimeProvider timeProvider) : IViewerProfileStore
    {
        /// <summary>
        /// Stored viewer profiles keyed by normalized <c>(WorkspaceId, PlatformId, PlatformUserId)</c>.
        /// </summary>
        private readonly ConcurrentDictionary<(Guid WorkspaceId, string PlatformId, string PlatformUserId), ViewerLoyaltyProfile> _profiles = new();

        /// <summary>
        /// Maps normalized identity keys to canonical profile identifiers.
        /// </summary>
        private readonly ConcurrentDictionary<(Guid WorkspaceId, string PlatformId, string PlatformUserId), Guid> _identityToProfile = new();

        /// <summary>
        /// Seeds a viewer profile into memory.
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
        public ValueTask<ViewerLoyaltyProfile?> GetProfileAsync(Guid workspaceId, string platformId, string platformUserId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._profiles.GetValueOrDefault(NormalizeKey(workspaceId, platformId, platformUserId)));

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
        public ValueTask AddWatchTimeAndXpAsync(Guid workspaceId, string platformId, string platformUserId, long watchTimeSecondsDelta, long chatXpDelta, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc/>
        public ValueTask FlushIdentityUpdatesAsync(IReadOnlyList<ViewerIdentityFlushItem> items, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc/>
        public ValueTask FlushTelemetryDeltasAsync(IReadOnlyList<ViewerTelemetryFlushItem> items, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc/>
        public ValueTask<FollowRecordResult> RecordFollowAsync(Guid workspaceId, string platformId, string platformUserId, string? login, string? displayName, DateTimeOffset followedAtUtc, CancellationToken cancellationToken = default)
        {
            (Guid, string, string) key = NormalizeKey(workspaceId, platformId, platformUserId);
            bool isFirst = false;
            ViewerLoyaltyProfile updated = this._profiles.AddOrUpdate(
                key,
                _ =>
                {
                    isFirst = true;
                    return new ViewerLoyaltyProfile(Guid.CreateVersion7(), workspaceId, key.Item2, key.Item3, login ?? string.Empty, displayName ?? string.Empty, 0, 0, 0, timeProvider.GetUtcNow(), true, followedAtUtc);
                },
                (_, existing) =>
                {
                    isFirst = !existing.HasEverFollowed;
                    return existing with { HasEverFollowed = true, FirstFollowedAtUtc = existing.FirstFollowedAtUtc ?? followedAtUtc };
                });

            return ValueTask.FromResult(new FollowRecordResult(isFirst, updated.FirstFollowedAtUtc ?? followedAtUtc, updated));
        }

        /// <inheritdoc/>
        public ValueTask<bool> HasEverFollowedAsync(Guid workspaceId, string platformId, string platformUserId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._profiles.TryGetValue(NormalizeKey(workspaceId, platformId, platformUserId), out ViewerLoyaltyProfile? p) && p.HasEverFollowed);

        /// <inheritdoc/>
        public ValueTask<ViewerLoyaltyProfile> SetPointsAsync(Guid workspaceId, string platformId, string platformUserId, long points, CancellationToken cancellationToken = default)
        {
            (Guid, string, string) key = NormalizeKey(workspaceId, platformId, platformUserId);
            ViewerLoyaltyProfile updated = this._profiles.AddOrUpdate(
                key,
                _ => new ViewerLoyaltyProfile(Guid.CreateVersion7(), workspaceId, key.Item2, key.Item3, string.Empty, string.Empty, points, 0, 0, timeProvider.GetUtcNow()),
                (_, existing) => existing with { Points = points, UpdatedAtUtc = timeProvider.GetUtcNow() });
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
            if (!this._profiles.TryGetValue(fromKey, out ViewerLoyaltyProfile? fromProfile) || fromProfile.Points < amount)
            {
                return ValueTask.FromResult(new PointTransferResult(false, "Insufficient points."));
            }

            ViewerLoyaltyProfile updatedFrom = fromProfile with { Points = fromProfile.Points - amount };
            this._profiles[fromKey] = updatedFrom;
            ViewerLoyaltyProfile updatedTo = this._profiles.AddOrUpdate(
                toKey,
                _ => new ViewerLoyaltyProfile(Guid.CreateVersion7(), workspaceId, toKey.Item2, toKey.Item3, string.Empty, string.Empty, amount, 0, 0, timeProvider.GetUtcNow()),
                (_, existing) => existing with { Points = existing.Points + amount });

            return ValueTask.FromResult(new PointTransferResult(true, null, updatedFrom, updatedTo));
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

        /// <inheritdoc/>
        public ValueTask<InactivityDecayResult> ApplyInactivityDecayAsync(Guid workspaceId, DateTimeOffset inactiveBeforeUtc, LoyaltyDecayMode mode, decimal decayValue, long floorPoints, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(new InactivityDecayResult(0, 0L));

        /// <inheritdoc/>
        public ValueTask<ViewerProfileMergeResult> MergeProfilesAsync(Guid workspaceId, string sourcePlatformId, string sourcePlatformUserId, string targetPlatformId, string targetPlatformUserId, CancellationToken cancellationToken = default)
        {
            (Guid, string, string) srcKey = NormalizeKey(workspaceId, sourcePlatformId, sourcePlatformUserId);
            (Guid, string, string) dstKey = NormalizeKey(workspaceId, targetPlatformId, targetPlatformUserId);
            if (this._identityToProfile.TryGetValue(srcKey, out Guid srcProfileId)
                && this._identityToProfile.TryGetValue(dstKey, out Guid dstProfileId)
                && srcProfileId == dstProfileId)
            {
                throw new InvalidOperationException("Source and target viewer identities already belong to the same canonical profile.");
            }

            if (!this._profiles.TryRemove(srcKey, out ViewerLoyaltyProfile? src))
            {
                return ValueTask.FromResult(new ViewerProfileMergeResult(false, this._profiles.GetValueOrDefault(dstKey), 0));
            }

            _ = this._identityToProfile.TryRemove(srcKey, out _);
            ViewerLoyaltyProfile merged = this._profiles.AddOrUpdate(
                dstKey,
                _ => src with { PlatformId = dstKey.Item2, PlatformUserId = dstKey.Item3 },
                (_, existing) => existing with
                {
                    Points = existing.Points + src.Points,
                    WatchTimeSeconds = existing.WatchTimeSeconds + src.WatchTimeSeconds,
                    ChatXp = existing.ChatXp + src.ChatXp,
                    HasEverFollowed = existing.HasEverFollowed || src.HasEverFollowed,
                });

            this._identityToProfile[dstKey] = merged.Id;
            return ValueTask.FromResult(new ViewerProfileMergeResult(true, merged, 0));
        }

        /// <inheritdoc/>
        public ValueTask<ViewerDataErasureResult> DeleteViewerDataAsync(Guid workspaceId, string platformId, string platformUserId, CancellationToken cancellationToken = default)
        {
            bool removed = this._profiles.TryRemove(NormalizeKey(workspaceId, platformId, platformUserId), out _);
            return ValueTask.FromResult(new ViewerDataErasureResult(removed ? 1 : 0, 0, 0, 0, 0, 0, 0, 0));
        }

        /// <summary>
        /// Normalizes viewer keys to lowercase invariant.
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
        /// Stored settings by workspace identifier.
        /// </summary>
        private readonly ConcurrentDictionary<Guid, WorkspaceLoyaltySettings> _settings = new();

        /// <summary>
        /// Inserts settings directly for test setup.
        /// </summary>
        public void UpsertDirect(WorkspaceLoyaltySettings settings) => this._settings[settings.WorkspaceId] = settings;

        /// <inheritdoc/>
        public ValueTask<WorkspaceLoyaltySettings?> GetAsync(Guid workspaceId, CancellationToken cancellationToken = default) => ValueTask.FromResult(this._settings.GetValueOrDefault(workspaceId));

        /// <inheritdoc/>
        public ValueTask<WorkspaceLoyaltySettings> GetOrDefaultAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._settings.TryGetValue(workspaceId, out WorkspaceLoyaltySettings? s) ? s : new WorkspaceLoyaltySettings { WorkspaceId = workspaceId });

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<Guid>> GetAllEnabledWorkspaceIdsAsync(CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<Guid>>([.. this._settings.Keys]);

        /// <inheritdoc/>
        public ValueTask<WorkspaceLoyaltySettings> UpsertAsync(WorkspaceLoyaltySettings settings, CancellationToken cancellationToken = default)
        {
            this._settings[settings.WorkspaceId] = settings;
            return ValueTask.FromResult(settings);
        }
    }

    /// <summary>
    /// In-memory <see cref="IAuditLogService"/> test double.
    /// </summary>
    private sealed class InMemoryAuditLogService : IAuditLogService
    {
        /// <summary>
        /// Recorded audit log entries.
        /// </summary>
        public List<WorkspaceAuditLog> Entries { get; } = [];

        /// <inheritdoc/>
        public ValueTask RecordAsync(WorkspaceAuditLog entry, CancellationToken cancellationToken = default)
        {
            this.Entries.Add(entry);
            return ValueTask.CompletedTask;
        }

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<WorkspaceAuditLog>> GetRecentAsync(Guid workspaceId, int count = 50, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<WorkspaceAuditLog>>([.. this.Entries.Where(x => x.WorkspaceId == workspaceId).OrderByDescending(x => x.TimestampUtc).Take(count)]);
    }
}
