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
using StreamActions.Core.Commands;
using StreamActions.Core.Engagement;
using StreamActions.Core.Entities.Features;
using StreamActions.Core.Entities.Permissions;
using StreamActions.Core.Entities.Workspaces;
using StreamActions.Core.Events;
using StreamActions.Core.Loyalty;
using StreamActions.Core.Messaging;
using StreamActions.Core.Moderation;
using StreamActions.Core.Permissions;
using StreamActions.Core.Platforms;
using StreamActions.Core.Polls;
using StreamActions.Core.Scripting;
using StreamActions.Core.Tests.Commands;
using StreamActions.Core.Workspaces;
using Xunit;

namespace StreamActions.Core.Tests.Engagement;

/// <summary>
/// Unit and integration tests for shared multi-instance engagement infrastructure,
/// <see cref="IBareChatMessageInterceptor"/> in <see cref="ChatMessagePipeline"/>,
/// and <c>CurrentCategoryId</c> tracking in <see cref="StreamSessionTracker"/>.
/// </summary>
public sealed class EngagementInfrastructureTests
{
    #region EngagementEligibilityRules

    [Fact]
    [Trait("Member", "ToJson")]
    public void EngagementEligibilityRulesJsonRoundTripAndMalformedFallbackWorkCorrectly()
    {
        Guid groupId = Guid.CreateVersion7();
        EngagementEligibilityRules original = new(
            AllowEveryone: false,
            RequireFollower: true,
            RequireVip: true,
            MinimumSubscriptionTier: 2,
            AllowedDiscordRoleIds: ["role-1", "role-2"],
            AllowedCustomGroupIds: [groupId],
            MinimumPointsBalance: 250,
            AllowedPlatformIds: ["twitch", "kick"]);

        string json = original.ToJson();
        EngagementEligibilityRules? roundTripped = EngagementEligibilityRules.FromJson(json);

        _ = roundTripped.Should().NotBeNull();
        _ = roundTripped!.AllowEveryone.Should().BeFalse();
        _ = roundTripped.RequireFollower.Should().BeTrue();
        _ = roundTripped.RequireVip.Should().BeTrue();
        _ = roundTripped.MinimumSubscriptionTier.Should().Be(2);
        _ = roundTripped.AllowedDiscordRoleIds.Should().Equal("role-1", "role-2");
        _ = roundTripped.AllowedCustomGroupIds.Should().Equal(groupId);
        _ = roundTripped.MinimumPointsBalance.Should().Be(250);
        _ = roundTripped.AllowedPlatformIds.Should().Equal("twitch", "kick");

        _ = EngagementEligibilityRules.FromJson("   ").Should().BeNull();
        EngagementEligibilityRules fallback = EngagementEligibilityRules.FromJsonOrDefault("{not-valid-json");
        _ = fallback.AllowEveryone.Should().BeTrue();
        _ = fallback.RequireFollower.Should().BeFalse();
    }

    #endregion

    #region EvaluateAsync

    [Fact]
    [Trait("Member", "EvaluateAsync")]
    public async Task EvaluateAsyncWhenChatPlatformDisallowedOrAllowedEnforcesAllowedPlatformIds()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Guid workspaceId = Guid.CreateVersion7();
        EngagementEligibilityEvaluator evaluator = new();
        EngagementEligibilityRules rules = new(AllowedPlatformIds: ["twitch"]);

        EngagementEligibilityResult disallowed = await evaluator.EvaluateAsync(
            new EngagementEligibilityRequest(workspaceId, "kick", "u1", rules, IsNonChatChannel: false),
            ct);
        _ = disallowed.IsEligible.Should().BeFalse();
        _ = disallowed.FailureReason.Should().Be("platform_not_allowed");

        EngagementEligibilityResult allowed = await evaluator.EvaluateAsync(
            new EngagementEligibilityRequest(workspaceId, "Twitch", "u1", rules, IsNonChatChannel: false),
            ct);
        _ = allowed.IsEligible.Should().BeTrue();
        _ = allowed.FailureReason.Should().BeNull();
    }

    [Fact]
    [Trait("Member", "EvaluateAsync")]
    public async Task EvaluateAsyncWhenNonChatChannelRequiresLinkedAllowedPlatformAndScopesRoleChecksToAllowedIdentities()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Guid workspaceId = Guid.CreateVersion7();
        Guid profileWithoutTwitch = Guid.CreateVersion7();
        Guid profileWithTwitchAndKick = Guid.CreateVersion7();

        InMemoryViewerStore viewerStore = new();
        viewerStore.AddProfile(
            new WorkspaceViewerProfile
            {
                Id = profileWithoutTwitch,
                WorkspaceId = workspaceId,
                Points = 1000,
            },
            [
                new WorkspaceViewerIdentity
                {
                    Id = Guid.CreateVersion7(),
                    WorkspaceId = workspaceId,
                    ViewerProfileId = profileWithoutTwitch,
                    PlatformId = "kick",
                    PlatformUserId = "k-1",
                },
            ]);

        viewerStore.AddProfile(
            new WorkspaceViewerProfile
            {
                Id = profileWithTwitchAndKick,
                WorkspaceId = workspaceId,
                Points = 500,
            },
            [
                new WorkspaceViewerIdentity
                {
                    Id = Guid.CreateVersion7(),
                    WorkspaceId = workspaceId,
                    ViewerProfileId = profileWithTwitchAndKick,
                    PlatformId = "kick",
                    PlatformUserId = "k-2",
                },
                new WorkspaceViewerIdentity
                {
                    Id = Guid.CreateVersion7(),
                    WorkspaceId = workspaceId,
                    ViewerProfileId = profileWithTwitchAndKick,
                    PlatformId = "twitch",
                    PlatformUserId = "t-2",
                },
            ]);

        InMemoryPermissionStore permissionStore = new();
        permissionStore.SetRoster(workspaceId, "kick", "k-2", PlatformUserDesignations.Vip);
        permissionStore.SetRoster(workspaceId, "twitch", "t-2", PlatformUserDesignations.None);

        EngagementEligibilityEvaluator evaluator = new(
            permissionStore: permissionStore,
            viewerIdentityService: viewerStore,
            viewerProfileStore: viewerStore);

        EngagementEligibilityRules rules = new(
            AllowEveryone: false,
            RequireVip: true,
            AllowedPlatformIds: ["twitch"]);

        EngagementEligibilityResult noLinkedAllowed = await evaluator.EvaluateAsync(
            new EngagementEligibilityRequest(
                workspaceId,
                "portal",
                string.Empty,
                rules,
                IsNonChatChannel: true,
                ViewerProfileId: profileWithoutTwitch),
            ct);
        _ = noLinkedAllowed.IsEligible.Should().BeFalse();
        _ = noLinkedAllowed.FailureReason.Should().Be("linked_platform_required");

        // Kick VIP must NOT count when AllowedPlatformIds restricts to ["twitch"].
        EngagementEligibilityResult disallowedIdentityVip = await evaluator.EvaluateAsync(
            new EngagementEligibilityRequest(
                workspaceId,
                "discord",
                "d-2",
                rules,
                IsNonChatChannel: true,
                ViewerProfileId: profileWithTwitchAndKick),
            ct);
        _ = disallowedIdentityVip.IsEligible.Should().BeFalse();
        _ = disallowedIdentityVip.FailureReason.Should().Be("vip_required");

        // Granting VIP on the linked Twitch identity satisfies the rule.
        permissionStore.SetRoster(workspaceId, "twitch", "t-2", PlatformUserDesignations.Vip);
        EngagementEligibilityResult allowedIdentityVip = await evaluator.EvaluateAsync(
            new EngagementEligibilityRequest(
                workspaceId,
                "discord",
                "d-2",
                rules,
                IsNonChatChannel: true,
                ViewerProfileId: profileWithTwitchAndKick),
            ct);
        _ = allowedIdentityVip.IsEligible.Should().BeTrue();
        _ = allowedIdentityVip.CanonicalProfileId.Should().Be(profileWithTwitchAndKick);
    }

    [Fact]
    [Trait("Member", "EvaluateAsync")]
    public async Task EvaluateAsyncEvaluatesPointsRolesTiersDiscordRolesAndCustomGroupsAcrossLinkedIdentities()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Guid workspaceId = Guid.CreateVersion7();
        Guid profileId = Guid.CreateVersion7();
        Guid customGroupId = Guid.CreateVersion7();

        InMemoryViewerStore viewerStore = new();
        viewerStore.AddProfile(
            new WorkspaceViewerProfile
            {
                Id = profileId,
                WorkspaceId = workspaceId,
                Points = 150,
            },
            [
                new WorkspaceViewerIdentity
                {
                    Id = Guid.CreateVersion7(),
                    WorkspaceId = workspaceId,
                    ViewerProfileId = profileId,
                    PlatformId = "twitch",
                    PlatformUserId = "t-1",
                },
                new WorkspaceViewerIdentity
                {
                    Id = Guid.CreateVersion7(),
                    WorkspaceId = workspaceId,
                    ViewerProfileId = profileId,
                    PlatformId = "discord",
                    PlatformUserId = "d-1",
                },
            ]);

        InMemoryPermissionStore permissionStore = new();
        permissionStore.SetUserGroups(workspaceId, "discord", "d-1", [customGroupId]);
        permissionStore.SetRoster(workspaceId, "twitch", "t-1", PlatformUserDesignations.Follower);

        EngagementEligibilityEvaluator evaluator = new(
            permissionStore: permissionStore,
            viewerIdentityService: viewerStore,
            viewerProfileStore: viewerStore);

        // MinimumPointsBalance check against canonical profile points.
        EngagementEligibilityResult lowBalance = await evaluator.EvaluateAsync(
            new EngagementEligibilityRequest(
                workspaceId,
                "twitch",
                "t-1",
                new EngagementEligibilityRules(MinimumPointsBalance: 200)),
            ct);
        _ = lowBalance.IsEligible.Should().BeFalse();
        _ = lowBalance.FailureReason.Should().Be("insufficient_points_balance");
        _ = lowBalance.CurrentPoints.Should().Be(150);

        // EntryCostPoints check against canonical profile points.
        EngagementEligibilityResult highEntryCost = await evaluator.EvaluateAsync(
            new EngagementEligibilityRequest(
                workspaceId,
                "twitch",
                "t-1",
                new EngagementEligibilityRules(),
                EntryCostPoints: 200),
            ct);
        _ = highEntryCost.IsEligible.Should().BeFalse();
        _ = highEntryCost.FailureReason.Should().Be("insufficient_points");

        // Follower from persisted roster.
        EngagementEligibilityResult followerPass = await evaluator.EvaluateAsync(
            new EngagementEligibilityRequest(
                workspaceId,
                "twitch",
                "t-1",
                new EngagementEligibilityRules(AllowEveryone: false, RequireFollower: true, MinimumPointsBalance: 100),
                EntryCostPoints: 150),
            ct);
        _ = followerPass.IsEligible.Should().BeTrue();

        // Subscription tier 2 check fails on Tier 1 and passes on Tier 2/3.
        EngagementEligibilityRules tier2Rule = new(AllowEveryone: false, MinimumSubscriptionTier: 2);
        EngagementEligibilityResult tier1Fail = await evaluator.EvaluateAsync(
            new EngagementEligibilityRequest(workspaceId, "twitch", "t-1", tier2Rule, SubscriptionTier: 1),
            ct);
        _ = tier1Fail.IsEligible.Should().BeFalse();
        _ = tier1Fail.FailureReason.Should().Be("subscription_tier_required");

        EngagementEligibilityResult tier3Pass = await evaluator.EvaluateAsync(
            new EngagementEligibilityRequest(workspaceId, "twitch", "t-1", tier2Rule, SubscriptionTier: 3),
            ct);
        _ = tier3Pass.IsEligible.Should().BeTrue();

        // Discord role check.
        EngagementEligibilityRules discordRule = new(AllowEveryone: false, AllowedDiscordRoleIds: ["booster"]);
        EngagementEligibilityResult discordFail = await evaluator.EvaluateAsync(
            new EngagementEligibilityRequest(workspaceId, "discord", "d-1", discordRule, DiscordRoleIds: ["member"]),
            ct);
        _ = discordFail.IsEligible.Should().BeFalse();
        _ = discordFail.FailureReason.Should().Be("discord_role_required");

        EngagementEligibilityResult discordPass = await evaluator.EvaluateAsync(
            new EngagementEligibilityRequest(workspaceId, "discord", "d-1", discordRule, DiscordRoleIds: ["booster"]),
            ct);
        _ = discordPass.IsEligible.Should().BeTrue();

        // Custom group membership resolved across linked Discord identity when entering from Twitch.
        EngagementEligibilityRules groupRule = new(AllowEveryone: false, AllowedCustomGroupIds: [customGroupId]);
        EngagementEligibilityResult groupPass = await evaluator.EvaluateAsync(
            new EngagementEligibilityRequest(workspaceId, "twitch", "t-1", groupRule),
            ct);
        _ = groupPass.IsEligible.Should().BeTrue();
    }

    #endregion

    #region EngagementLifecycleHelper

    [Theory]
    [Trait("Member", "CanTransition")]
    [InlineData(EngagementInstanceStatus.Draft, EngagementInstanceStatus.Open, true)]
    [InlineData(EngagementInstanceStatus.Open, EngagementInstanceStatus.Locked, true)]
    [InlineData(EngagementInstanceStatus.Open, EngagementInstanceStatus.Closed, true)]
    [InlineData(EngagementInstanceStatus.Locked, EngagementInstanceStatus.Open, true)]
    [InlineData(EngagementInstanceStatus.Locked, EngagementInstanceStatus.Closed, true)]
    [InlineData(EngagementInstanceStatus.Draft, EngagementInstanceStatus.Locked, false)]
    [InlineData(EngagementInstanceStatus.Draft, EngagementInstanceStatus.Closed, false)]
    [InlineData(EngagementInstanceStatus.Open, EngagementInstanceStatus.Draft, false)]
    [InlineData(EngagementInstanceStatus.Locked, EngagementInstanceStatus.Draft, false)]
    [InlineData(EngagementInstanceStatus.Closed, EngagementInstanceStatus.Open, false)]
    [InlineData(EngagementInstanceStatus.Closed, EngagementInstanceStatus.Locked, false)]
    [InlineData(EngagementInstanceStatus.Closed, EngagementInstanceStatus.Closed, false)]
    public void CanTransitionEnforcesDraftOpenLockedClosedGraph(
        EngagementInstanceStatus current,
        EngagementInstanceStatus target,
        bool expected)
    {
        _ = EngagementLifecycleHelper.CanTransition(current, target).Should().Be(expected);

        Action ensure = () => EngagementLifecycleHelper.EnsureCanTransition(current, target);
        if (expected)
        {
            _ = ensure.Should().NotThrow();
        }
        else
        {
            _ = ensure.Should().Throw<InvalidOperationException>();
        }
    }

    [Fact]
    [Trait("Member", "PauseOnLock")]
    public void PauseOnLockAndResumeOnUnlockWithFakeTimeProviderPreservesRemainingSeconds()
    {
        DateTimeOffset t0 = new(2026, 8, 1, 14, 0, 0, TimeSpan.Zero);
        FakeTimeProvider fakeTime = new(t0);
        DateTimeOffset initialClosesAt = t0.AddMinutes(2);

        // Advance 30s -> 90s remain when locked.
        fakeTime.Advance(TimeSpan.FromSeconds(30));
        EngagementTimerPauseState paused = EngagementLifecycleHelper.PauseOnLock(initialClosesAt, fakeTime);
        _ = paused.ClosesAtUtc.Should().BeNull();
        _ = paused.PausedRemainingSeconds.Should().Be(90);

        // Remain locked for 10 minutes; unlocking resumes 90s from unlock time.
        fakeTime.Advance(TimeSpan.FromMinutes(10));
        EngagementTimerPauseState resumed = EngagementLifecycleHelper.ResumeOnUnlock(paused.PausedRemainingSeconds, fakeTime);
        _ = resumed.PausedRemainingSeconds.Should().BeNull();
        _ = resumed.ClosesAtUtc.Should().Be(fakeTime.GetUtcNow().AddSeconds(90));

        // Null ClosesAtUtc remains null on Lock/Unlock.
        EngagementTimerPauseState unscheduledPaused = EngagementLifecycleHelper.PauseOnLock(null, fakeTime);
        _ = unscheduledPaused.ClosesAtUtc.Should().BeNull();
        _ = unscheduledPaused.PausedRemainingSeconds.Should().BeNull();

        EngagementTimerPauseState unscheduledResumed = EngagementLifecycleHelper.ResumeOnUnlock(null, fakeTime);
        _ = unscheduledResumed.ClosesAtUtc.Should().BeNull();
        _ = unscheduledResumed.PausedRemainingSeconds.Should().BeNull();
    }

    #endregion

    #region EngagementSlugHelper

    [Fact]
    [Trait("Member", "NormalizeSlug")]
    public void EngagementSlugHelperNormalizesDeduplicatesAndClonesWithin64Chars()
    {
        _ = EngagementSlugHelper.NormalizeSlug("  Best Game?! 2026 -- Poll  ").Should().Be("best-game-2026-poll");
        _ = EngagementSlugHelper.NormalizeSlug("!!!").Should().Be("item");

        string longInput = new('a', 80);
        string normalizedLong = EngagementSlugHelper.NormalizeSlug(longInput);
        _ = normalizedLong.Should().HaveLength(64);

        string[] existing = ["best-game", "best-game-2"];
        _ = EngagementSlugHelper.BuildUniqueSlug("Best Game", existing).Should().Be("best-game-3");

        string uniqueLong = EngagementSlugHelper.BuildUniqueSlug(longInput, [normalizedLong]);
        _ = uniqueLong.Should().HaveLength(64);
        _ = uniqueLong.Should().EndWith("-2");

        _ = EngagementSlugHelper.BuildCloneTitle("Viewer Raffle").Should().Be("Viewer Raffle (Copy)");
        _ = EngagementSlugHelper.BuildCloneSlug("Viewer Raffle").Should().Be("viewer-raffle-copy");
        _ = EngagementSlugHelper.BuildCloneSlug("Viewer Raffle", ["viewer-raffle-copy"]).Should().Be("viewer-raffle-copy-2");

        string longCopy = EngagementSlugHelper.BuildCloneSlug(longInput);
        _ = longCopy.Should().HaveLength(64);
        _ = longCopy.Should().EndWith("-copy");
    }

    #endregion

    #region DispatchAutoCloseWarningAsync

    [Fact]
    [Trait("Member", "DispatchAutoCloseWarningAsync")]
    public async Task EngagementAnnouncementDispatcherScopesStrictlyToAllowedPlatformIdsWhenNonEmpty()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Guid workspaceId = Guid.CreateVersion7();
        RecordingOutboundDispatcher outbound = new();
        StubWorkspaceStore workspaceStore = new(
        [
            new WorkspacePlatform
            {
                Id = Guid.CreateVersion7(),
                WorkspaceId = workspaceId,
                PlatformId = "twitch",
                Role = PlatformRole.Primary,
                PlatformChannelId = "tw-chan",
            },
            new WorkspacePlatform
            {
                Id = Guid.CreateVersion7(),
                WorkspaceId = workspaceId,
                PlatformId = "kick",
                Role = PlatformRole.SimulcastPeer,
                PlatformChannelId = "kick-chan",
            },
        ]);
        DefaultStreamStatusProvider streamStatus = new();
        streamStatus.SetPlatformStatus(workspaceId, "twitch", isLive: true);
        streamStatus.SetPlatformStatus(workspaceId, "kick", isLive: true);

        EngagementAnnouncementDispatcher dispatcher = new(outbound, workspaceStore, streamStatus);

        int scopedCount = await dispatcher.DispatchAutoCloseWarningAsync(
            workspaceId,
            EngagementFeatureType.Poll,
            "Next Game",
            TimeSpan.FromSeconds(30),
            allowedPlatformIds: ["kick"],
            cancellationToken: ct);

        _ = scopedCount.Should().Be(1);
        _ = outbound.Messages.Should().ContainSingle();
        _ = outbound.Messages[0].PlatformId.Should().Be("kick");
        _ = outbound.Messages[0].ChannelId.Should().Be("kick-chan");
        _ = outbound.Messages[0].Priority.Should().Be(OutboundChatPriority.EventAnnouncement);
        _ = outbound.Messages[0].TargetScope.Should().Be(OutboundTargetScope.OriginPlatform);
        _ = outbound.Messages[0].Message.Should().Contain("Next Game").And.Contain("30s");

        outbound.Messages.Clear();
        int simulcastCount = await dispatcher.DispatchClosedAsync(
            workspaceId,
            EngagementFeatureType.Raffle,
            "Giveaway",
            allowedPlatformIds: null,
            cancellationToken: ct);

        _ = simulcastCount.Should().Be(2);
        _ = outbound.Messages.Select(static m => (m.PlatformId, m.ChannelId))
            .Should().BeEquivalentTo([("twitch", "tw-chan"), ("kick", "kick-chan")]);
    }

    #endregion

    #region RunTickAsync

    [Fact]
    [Trait("Member", "RunTickAsync")]
    public async Task RunTickAsyncUsesFakeTimeProviderAndIsolatesParticipantFailures()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        DateTimeOffset t0 = new(2026, 9, 1, 10, 0, 0, TimeSpan.Zero);
        FakeTimeProvider fakeTime = new(t0);
        RecordingParticipant p1 = new(processedCount: 2);
        FailingParticipant failing = new();
        RecordingParticipant p2 = new(processedCount: 3);

        using EngagementTimerWorkerHostedService worker = new(
            [p1, failing, p2],
            fakeTime,
            NullLogger<EngagementTimerWorkerHostedService>.Instance);

        int count1 = await worker.RunTickAsync(ct);
        _ = count1.Should().Be(5);
        _ = p1.InvokedAtUtc.Should().Equal(t0);
        _ = p2.InvokedAtUtc.Should().Equal(t0);

        fakeTime.Advance(TimeSpan.FromSeconds(15));
        int count2 = await worker.RunTickAsync(ct);
        _ = count2.Should().Be(5);
        _ = p1.InvokedAtUtc.Should().Equal(t0, t0.AddSeconds(15));
    }

    #endregion

    #region CheckCollisionAsync

    [Fact]
    [Trait("Member", "CheckCollisionAsync")]
    public async Task CheckCollisionAsyncDetectsCollisionsAcrossBuiltInCustomScriptAndAdditionalProvidersWithExcludeId()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Guid workspaceId = Guid.CreateVersion7();
        Guid existingPollId = Guid.CreateVersion7();
        Guid otherPollId = Guid.CreateVersion7();

        BuiltInCommandRegistry builtInRegistry = new([new StubBuiltInCommand()]);
        StubCommandRepository commandRepo = new(
        [
            new CustomCommand
            {
                Id = Guid.CreateVersion7(),
                WorkspaceId = workspaceId,
                Trigger = "!discord",
                AliasesJson = "[\"!dc\",\"!socials\"]",
                IsEnabled = true,
            },
        ]);
        StubScriptStore scriptStore = new(
        [
            new WorkspaceScript
            {
                Id = Guid.CreateVersion7(),
                WorkspaceId = workspaceId,
                Path = "scripts/heist.js",
                IsEnabled = true,
                RegisteredCommands = [new ScriptCommandRegistration("!heist")],
            },
        ]);
        StubAdditionalTriggerProvider additionalProvider = new(
        [
            new AdditionalCommandTriggerEntry(existingPollId, "!vote", "Poll", "Existing Poll"),
            new AdditionalCommandTriggerEntry(otherPollId, "pick", "Poll", "Other Poll"),
        ]);

        WorkspaceCommandCollisionChecker checker = new(
            builtInRegistry,
            commandRepo,
            scriptStore,
            [additionalProvider]);

        // Root "bot" command.
        CommandCollisionResult botCollision = await checker.CheckCollisionAsync(workspaceId, " !BOT ", cancellationToken: ct);
        _ = botCollision.HasCollision.Should().BeTrue();
        _ = botCollision.NormalizedTrigger.Should().Be("bot");
        _ = botCollision.CollisionSource.Should().Be("BuiltIn");

        // Built-in sub-command, optional top-level, and candidate top-level triggers.
        _ = (await checker.CheckCollisionAsync(workspaceId, "stubsub", cancellationToken: ct)).HasCollision.Should().BeTrue();
        _ = (await checker.CheckCollisionAsync(workspaceId, "!optalias", cancellationToken: ct)).HasCollision.Should().BeTrue();
        _ = (await checker.CheckCollisionAsync(workspaceId, "subalias", cancellationToken: ct)).HasCollision.Should().BeTrue();

        // Custom command primary & alias.
        CommandCollisionResult customCollision = await checker.CheckCollisionAsync(workspaceId, "discord", cancellationToken: ct);
        _ = customCollision.HasCollision.Should().BeTrue();
        _ = customCollision.CollisionSource.Should().Be("CustomCommand");

        CommandCollisionResult aliasCollision = await checker.CheckCollisionAsync(workspaceId, "!DC", cancellationToken: ct);
        _ = aliasCollision.HasCollision.Should().BeTrue();
        _ = aliasCollision.CollisionSource.Should().Be("CustomCommandAlias");

        // ClearScript registered command.
        CommandCollisionResult scriptCollision = await checker.CheckCollisionAsync(workspaceId, "heist", cancellationToken: ct);
        _ = scriptCollision.HasCollision.Should().BeTrue();
        _ = scriptCollision.CollisionSource.Should().Be("Script");

        // Additional provider collision without and with excludeEntityId.
        CommandCollisionResult pollCollision = await checker.CheckCollisionAsync(workspaceId, "!vote", cancellationToken: ct);
        _ = pollCollision.HasCollision.Should().BeTrue();
        _ = pollCollision.CollisionSource.Should().Be("Poll");

        CommandCollisionResult excludedSelf = await checker.CheckCollisionAsync(
            workspaceId,
            "!vote",
            excludeEntityId: existingPollId,
            cancellationToken: ct);
        _ = excludedSelf.HasCollision.Should().BeFalse();

        CommandCollisionResult otherPollStillCollides = await checker.CheckCollisionAsync(
            workspaceId,
            "!pick",
            excludeEntityId: existingPollId,
            cancellationToken: ct);
        _ = otherPollStillCollides.HasCollision.Should().BeTrue();

        CommandCollisionResult free = await checker.CheckCollisionAsync(workspaceId, "!raffle2", cancellationToken: ct);
        _ = free.HasCollision.Should().BeFalse();
        _ = free.NormalizedTrigger.Should().Be("raffle2");
    }

    #endregion

    #region ProcessChatMessageAsync

    [Fact]
    [Trait("Member", "ProcessChatMessageAsync")]
    public async Task ProcessChatMessageAsyncRunsOrderedBareChatInterceptorsAndSkipsKeywordOrCommandWhenConsumed()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using CommandTestHarness.DispatcherTestRig rig = CommandTestHarness.CreateRig();
        RecordingKeywordService keywordService = new();
        StubModerationService moderation = new();

        List<string> callLog = [];
        RecordingBareChatInterceptor nonCommandHighOrder = new(
            order: 20,
            receiveCommandMessages: false,
            shouldConsume: static msg => string.Equals(msg.RawText, "1", StringComparison.Ordinal),
            onInvoke: _ => callLog.Add("noncmd-20"));
        RecordingBareChatInterceptor commandInterceptor = new(
            order: 10,
            receiveCommandMessages: true,
            shouldConsume: static msg => string.Equals(msg.RawText, "!intercepted", StringComparison.Ordinal),
            onInvoke: _ => callLog.Add("cmd-10"));

        ChatMessagePipeline pipeline = new(
            moderation,
            rig.Dispatcher,
            keywordService,
            bareChatInterceptors: [nonCommandHighOrder, commandInterceptor]);

        // 1. Moderated message never reaches interceptors.
        ChatMessagePipelineResult moderated = await pipeline.ProcessChatMessageAsync(CreateChatMessage("badword"), cancellationToken: ct);
        _ = moderated.Moderation.IsAllowed.Should().BeFalse();
        _ = callLog.Should().BeEmpty();

        // 2. Non-command message runs ordered interceptors (Order 10 then 20) and skips keyword listener if consumed.
        ChatMessagePipelineResult consumedBare = await pipeline.ProcessChatMessageAsync(CreateChatMessage("1"), cancellationToken: ct);
        _ = consumedBare.ConsumedByInterceptor.Should().BeTrue();
        _ = callLog.Should().Equal("cmd-10", "noncmd-20");
        _ = keywordService.EvaluatedMessages.Should().BeEmpty();

        // 3. Non-consumed non-command message reaches keyword listener.
        callLog.Clear();
        ChatMessagePipelineResult passthroughBare = await pipeline.ProcessChatMessageAsync(CreateChatMessage("hello"), cancellationToken: ct);
        _ = passthroughBare.ConsumedByInterceptor.Should().BeFalse();
        _ = callLog.Should().Equal("cmd-10", "noncmd-20");
        _ = keywordService.EvaluatedMessages.Should().Equal("hello");

        // 4. Command message skips ReceiveCommandMessages == false interceptor, runs ReceiveCommandMessages == true interceptor.
        callLog.Clear();
        ChatMessagePipelineResult consumedCmd = await pipeline.ProcessChatMessageAsync(CreateChatMessage("!intercepted"), cancellationToken: ct);
        _ = consumedCmd.ConsumedByInterceptor.Should().BeTrue();
        _ = consumedCmd.CommandDispatch.Should().BeNull();
        _ = callLog.Should().Equal("cmd-10");
    }

    #endregion

    #region CurrentCategoryId

    [Fact]
    [Trait("Member", "OnStreamOnline")]
    public async Task StreamSessionTrackerTracksCurrentCategoryIdFromEventsAndDirectCalls()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        FakeTimeProvider fakeTime = new(new DateTimeOffset(2026, 9, 1, 12, 0, 0, TimeSpan.Zero));
        using InMemoryEventBus eventBus = new(NullLogger<InMemoryEventBus>.Instance);
        using StreamSessionTracker tracker = new(fakeTime, eventBus);
        Guid workspaceId = Guid.CreateVersion7();

        // Default StreamSessionState CurrentCategoryId is null.
        StreamSessionState defaultState = new(workspaceId, "twitch", IsOnline: false);
        _ = defaultState.CurrentCategoryId.Should().BeNull();

        await eventBus.PublishAsync(
            new StreamLifecycleChangedEvent(
                workspaceId,
                "twitch",
                PlatformEventOrigin.Primary,
                "ch-1",
                IsOnline: true,
                StreamId: "s-1",
                Title: "Live",
                CategoryId: "cat-100",
                CategoryName: "Hollow Knight"),
            ct);

        await WaitUntilAsync(
            () => ValueTask.FromResult(tracker.GetSessionState(workspaceId, "twitch")?.CurrentCategoryId == "cat-100"),
            ct);

        _ = tracker.GetSessionState(workspaceId, "twitch")!.CurrentCategoryId.Should().Be("cat-100");

        await eventBus.PublishAsync(
            new NormalizedPlatformEvent(
                workspaceId,
                "twitch",
                PlatformEventOrigin.Primary,
                "ch-1",
                "streamer",
                "evt-1",
                "channel.update",
                Metadata: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    ["categoryId"] = "cat-200",
                    ["categoryName"] = "Silksong",
                    ["title"] = "Updated",
                }),
            ct);

        await WaitUntilAsync(
            () => ValueTask.FromResult(tracker.GetSessionState(workspaceId, "twitch")?.CurrentCategoryId == "cat-200"),
            ct);

        StreamSessionState updated = tracker.GetSessionState(workspaceId, "twitch")!;
        _ = updated.CurrentCategoryId.Should().Be("cat-200");
        _ = updated.CurrentGame.Should().Be("Silksong");
        _ = updated.CurrentTitle.Should().Be("Updated");
    }

    #endregion

    #region AddStreamActionsCore

    [Fact]
    [Trait("Member", "AddStreamActionsCore")]
    public async Task AddStreamActionsCoreRegistersEngagementServicesAndTimerHostedService()
    {
        IConfiguration configuration = new ConfigurationBuilder().Build();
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
            _ = provider.GetRequiredService<IEngagementEligibilityEvaluator>().Should().BeOfType<EngagementEligibilityEvaluator>();
            _ = provider.GetRequiredService<IEngagementAnnouncementDispatcher>().Should().BeOfType<EngagementAnnouncementDispatcher>();
            _ = provider.GetRequiredService<IWorkspaceCommandCollisionChecker>().Should().BeOfType<WorkspaceCommandCollisionChecker>();
            _ = provider.GetServices<IHostedService>().OfType<EngagementTimerWorkerHostedService>().Should().ContainSingle();
        }
    }

    /// <summary>
    /// Regression test verifying that resolving <see cref="IWorkspaceCommandCollisionChecker"/>,
    /// <see cref="IPollService"/>, <see cref="IBuiltInCommandRegistry"/>, and <see cref="IPlugin"/>
    /// in either order never deadlocks through a circular DI dependency and still detects built-in
    /// command collisions (including <c>!poll</c> and <c>!vote</c>).
    /// </summary>
    [Theory]
    [Trait("Member", "AddStreamActionsCore")]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AddStreamActionsCoreResolvesCollisionCheckerAndBuiltInRegistryWithoutCycleInBothOrders(bool resolveRegistryFirst)
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        IConfiguration configuration = new ConfigurationBuilder().Build();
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
            IWorkspaceCommandCollisionChecker checker;
            IBuiltInCommandRegistry registry;

            if (resolveRegistryFirst)
            {
                registry = provider.GetRequiredService<IBuiltInCommandRegistry>();
                _ = provider.GetRequiredService<IPollService>();
                checker = provider.GetRequiredService<IWorkspaceCommandCollisionChecker>();
            }
            else
            {
                checker = provider.GetRequiredService<IWorkspaceCommandCollisionChecker>();
                _ = provider.GetRequiredService<IPollService>();
                registry = provider.GetRequiredService<IBuiltInCommandRegistry>();
            }

            IReadOnlyList<IPlugin> plugins = [.. provider.GetServices<IPlugin>()];
            _ = plugins.Should().Contain(static p => p is PollsPlugin);
            _ = registry.ResolveByCommandId("bot.poll").Should().NotBeNull();
            _ = registry.ResolveByCommandId("bot.vote").Should().NotBeNull();

            Guid workspaceId = Guid.CreateVersion7();
            CommandCollisionResult pollCollision = await checker.CheckCollisionAsync(workspaceId, "!poll", cancellationToken: ct);
            CommandCollisionResult voteCollision = await checker.CheckCollisionAsync(workspaceId, "!vote", cancellationToken: ct);
            CommandCollisionResult freeResult = await checker.CheckCollisionAsync(workspaceId, "!customvote42", cancellationToken: ct);

            _ = pollCollision.HasCollision.Should().BeTrue();
            _ = pollCollision.CollisionSource.Should().Be("BuiltIn");
            _ = voteCollision.HasCollision.Should().BeTrue();
            _ = voteCollision.CollisionSource.Should().Be("BuiltIn");
            _ = freeResult.HasCollision.Should().BeFalse();
        }
    }

    #endregion

    /// <summary>
    /// Creates an inbound <see cref="ChatMessage"/> for interceptor pipeline tests.
    /// </summary>
    private static ChatMessage CreateChatMessage(string rawText) =>
        new(
            CommandTestHarness.DefaultWorkspaceId,
            "twitch",
            Guid.NewGuid().ToString("N"),
            new ChatUser("twitch", "viewer-1", "alice", "Alice", PlatformUserDesignations.None),
            new ChatChannel(CommandTestHarness.DefaultWorkspaceId, "twitch", "chan-1", "streamer"),
            rawText,
            DateTimeOffset.UnixEpoch);

    /// <summary>
    /// Polls <paramref name="condition"/> briefly until <see cref="InMemoryEventBus"/> delivers the event.
    /// </summary>
    private static async Task WaitUntilAsync(Func<ValueTask<bool>> condition, CancellationToken ct)
    {
        DateTimeOffset deadline = DateTimeOffset.UtcNow.AddSeconds(5);
        while (!await condition().ConfigureAwait(false) && DateTimeOffset.UtcNow < deadline)
        {
            await Task.Delay(10, ct).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// In-memory viewer identity and profile store for eligibility evaluator tests.
    /// </summary>
    private sealed class InMemoryViewerStore : IViewerIdentityService, IViewerProfileStore
    {
        /// <summary>Stored profiles keyed by profile ID.</summary>
        private readonly Dictionary<Guid, WorkspaceViewerProfile> _profiles = [];

        /// <summary>Stored identities keyed by normalized identity key.</summary>
        private readonly Dictionary<string, WorkspaceViewerIdentity> _byIdentity = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>Adds a canonical profile and its linked identities.</summary>
        public void AddProfile(WorkspaceViewerProfile profile, IEnumerable<WorkspaceViewerIdentity> identities)
        {
            foreach (WorkspaceViewerIdentity identity in identities)
            {
                profile.Identities.Add(identity);
                this._byIdentity[BuildKey(identity.WorkspaceId, identity.PlatformId, identity.PlatformUserId)] = identity;
            }

            this._profiles[profile.Id] = profile;
        }

        /// <inheritdoc/>
        public ValueTask<Guid?> ResolveProfileIdAsync(Guid workspaceId, string platformId, string platformUserId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(
                this._byIdentity.TryGetValue(BuildKey(workspaceId, platformId, platformUserId), out WorkspaceViewerIdentity? id)
                    ? id.ViewerProfileId
                    : (Guid?)null);

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<WorkspaceViewerIdentity>> GetIdentitiesAsync(Guid workspaceId, Guid viewerProfileId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<WorkspaceViewerIdentity>>(
                this._profiles.TryGetValue(viewerProfileId, out WorkspaceViewerProfile? profile) && profile.WorkspaceId == workspaceId
                    ? [.. profile.Identities]
                    : []);

        /// <inheritdoc/>
        public ValueTask<WorkspaceViewerProfile?> GetCanonicalProfileAsync(Guid workspaceId, Guid viewerProfileId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(
                this._profiles.TryGetValue(viewerProfileId, out WorkspaceViewerProfile? profile) && profile.WorkspaceId == workspaceId
                    ? profile
                    : null);

        /// <inheritdoc/>
        public ValueTask<ViewerLoyaltyProfile?> GetProfileAsync(Guid workspaceId, string platformId, string platformUserId, CancellationToken cancellationToken = default) => !this._byIdentity.TryGetValue(BuildKey(workspaceId, platformId, platformUserId), out WorkspaceViewerIdentity? id)
                || !this._profiles.TryGetValue(id.ViewerProfileId, out WorkspaceViewerProfile? profile)
                ? ValueTask.FromResult<ViewerLoyaltyProfile?>(null)
                : ValueTask.FromResult<ViewerLoyaltyProfile?>(new ViewerLoyaltyProfile(
                profile.Id,
                profile.WorkspaceId,
                id.PlatformId,
                id.PlatformUserId,
                id.NormalizedLogin,
                id.DisplayName,
                profile.Points,
                profile.WatchTimeSeconds,
                profile.ChatXp,
                profile.UpdatedAtUtc,
                profile.HasEverFollowed,
                profile.FirstFollowedAtUtc,
                profile.LastActivityAtUtc));

        /// <summary>Builds a case-insensitive composite key.</summary>
        private static string BuildKey(Guid workspaceId, string platformId, string platformUserId) =>
            $"{workspaceId:N}|{platformId.Trim()}|{platformUserId.Trim()}";

        /// <inheritdoc/>
        public ValueTask<ViewerIdentityLinkResult> ConnectIdentityAsync(Guid workspaceId, Guid targetProfileId, string platformId, string platformUserId, string? login = null, string? displayName = null, Guid? actorUserId = null, string? actorDisplayName = null, AuditSource auditSource = AuditSource.WebUI, CancellationToken cancellationToken = default) => throw new NotImplementedException();

        /// <inheritdoc/>
        public ValueTask<ViewerIdentityUnlinkResult> DisconnectIdentityAsync(Guid workspaceId, Guid viewerProfileId, string platformId, string platformUserId, Guid? actorUserId = null, string? actorDisplayName = null, AuditSource auditSource = AuditSource.WebUI, CancellationToken cancellationToken = default) => throw new NotImplementedException();

        /// <inheritdoc/>
        public ValueTask FlushIdentityUpdatesAsync(IReadOnlyList<ViewerIdentityFlushItem> items, CancellationToken cancellationToken = default) => throw new NotImplementedException();

        /// <inheritdoc/>
        public ValueTask FlushTelemetryDeltasAsync(IReadOnlyList<ViewerTelemetryFlushItem> items, CancellationToken cancellationToken = default) => throw new NotImplementedException();

        /// <inheritdoc/>
        public ValueTask<FollowRecordResult> RecordFollowAsync(Guid workspaceId, string platformId, string platformUserId, string? login, string? displayName, DateTimeOffset followedAtUtc, CancellationToken cancellationToken = default) => throw new NotImplementedException();

        /// <inheritdoc/>
        public ValueTask<bool> HasEverFollowedAsync(Guid workspaceId, string platformId, string platformUserId, CancellationToken cancellationToken = default) => throw new NotImplementedException();

        /// <inheritdoc/>
        public ValueTask<ViewerLoyaltyProfile> SetPointsAsync(Guid workspaceId, string platformId, string platformUserId, long points, CancellationToken cancellationToken = default) => throw new NotImplementedException();

        /// <inheritdoc/>
        public ValueTask<PointTransferResult> TryTransferPointsAsync(Guid workspaceId, string platformId, string fromPlatformUserId, string toPlatformUserId, long amount, CancellationToken cancellationToken = default) => throw new NotImplementedException();

        /// <inheritdoc/>
        public ValueTask<PointTransferResult> TryTransferPointsAsync(Guid workspaceId, string fromPlatformId, string fromPlatformUserId, string toPlatformId, string toPlatformUserId, long amount, CancellationToken cancellationToken = default) => throw new NotImplementedException();

        /// <inheritdoc/>
        public ValueTask<ViewerIdentityLinkResult> ConnectIdentityAsync(Guid workspaceId, Guid targetProfileId, string platformId, string platformUserId, string? login, string? displayName, DateTimeOffset linkedAtUtc, CancellationToken cancellationToken = default) => throw new NotImplementedException();

        /// <inheritdoc/>
        public ValueTask<ViewerIdentityUnlinkResult> DisconnectIdentityAsync(Guid workspaceId, Guid viewerProfileId, string platformId, string platformUserId, DateTimeOffset unlinkedAtUtc, CancellationToken cancellationToken = default) => throw new NotImplementedException();

        /// <inheritdoc/>
        public ValueTask<InactivityDecayResult> ApplyInactivityDecayAsync(Guid workspaceId, DateTimeOffset inactiveBeforeUtc, LoyaltyDecayMode mode, decimal decayValue, long floorPoints, CancellationToken cancellationToken = default) => throw new NotImplementedException();

        /// <inheritdoc/>
        public ValueTask<ViewerProfileMergeResult> MergeProfilesAsync(Guid workspaceId, string sourcePlatformId, string sourcePlatformUserId, string targetPlatformId, string targetPlatformUserId, CancellationToken cancellationToken = default) => throw new NotImplementedException();

        /// <inheritdoc/>
        public ValueTask<ViewerDataErasureResult> DeleteViewerDataAsync(Guid workspaceId, string platformId, string platformUserId, CancellationToken cancellationToken = default) => throw new NotImplementedException();

        /// <inheritdoc/>
        public ValueTask<ViewerLoyaltyProfile?> GetProfileByLoginAsync(Guid workspaceId, string platformId, string login, CancellationToken cancellationToken = default) => throw new NotImplementedException();

        /// <inheritdoc/>
        public ValueTask<ViewerLoyaltyProfile> GetOrCreateProfileAsync(Guid workspaceId, string platformId, string platformUserId, string login, string displayName, CancellationToken cancellationToken = default) => throw new NotImplementedException();

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<ViewerLoyaltyProfile>> GetTopByPointsAsync(Guid workspaceId, int count = 10, CancellationToken cancellationToken = default) => throw new NotImplementedException();

        /// <inheritdoc/>
        public ValueTask<ViewerLoyaltyProfile> AdjustPointsAsync(Guid workspaceId, string platformId, string platformUserId, long delta, CancellationToken cancellationToken = default) => throw new NotImplementedException();

        /// <inheritdoc/>
        public ValueTask<bool> TrySpendPointsAsync(Guid workspaceId, string platformId, string platformUserId, long cost, CancellationToken cancellationToken = default) => throw new NotImplementedException();

        /// <inheritdoc/>
        public ValueTask AddWatchTimeAndXpAsync(Guid workspaceId, string platformId, string platformUserId, long watchTimeSecondsDelta, long chatXpDelta, CancellationToken cancellationToken = default) => throw new NotImplementedException();
    }

    /// <summary>
    /// In-memory <see cref="IPermissionStore"/> double returning configured role rosters and custom group memberships.
    /// </summary>
    private sealed class InMemoryPermissionStore : IPermissionStore
    {
        /// <summary>Role rosters keyed by normalized identity key.</summary>
        private readonly Dictionary<string, WorkspacePlatformRoleRoster> _rosters = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>Custom group IDs keyed by normalized identity key.</summary>
        private readonly Dictionary<string, IReadOnlyList<Guid>> _userGroups = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>Sets the role roster entry for an identity.</summary>
        public void SetRoster(Guid workspaceId, string platformId, string platformUserId, PlatformUserDesignations designations) =>
            this._rosters[BuildKey(workspaceId, platformId, platformUserId)] = new WorkspacePlatformRoleRoster
            {
                Id = Guid.CreateVersion7(),
                WorkspaceId = workspaceId,
                PlatformId = platformId,
                PlatformUserId = platformUserId,
                Designations = designations,
            };

        /// <summary>Sets custom group memberships for an identity.</summary>
        public void SetUserGroups(Guid workspaceId, string platformId, string platformUserId, IReadOnlyList<Guid> groupIds) =>
            this._userGroups[BuildKey(workspaceId, platformId, platformUserId)] = groupIds;

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<Guid>> GetUserGroupIdsAsync(Guid workspaceId, string platformId, string platformUserId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<Guid>>(
                this._userGroups.TryGetValue(BuildKey(workspaceId, platformId, platformUserId), out IReadOnlyList<Guid>? groups)
                    ? groups
                    : []);

        /// <inheritdoc/>
        public ValueTask<WorkspacePlatformRoleRoster?> GetPlatformRoleRosterAsync(Guid workspaceId, string platformId, string platformUserId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(
                this._rosters.TryGetValue(BuildKey(workspaceId, platformId, platformUserId), out WorkspacePlatformRoleRoster? roster)
                    ? roster
                    : null);

        /// <summary>Builds a case-insensitive composite key.</summary>
        private static string BuildKey(Guid workspaceId, string platformId, string platformUserId) =>
            $"{workspaceId:N}|{platformId.Trim()}|{platformUserId.Trim()}";

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<PermissionGroup>> GetGroupsAsync(Guid? workspaceId, CancellationToken cancellationToken = default) => throw new NotImplementedException();

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<PermissionGrant>> GetGrantsAsync(Guid groupId, CancellationToken cancellationToken = default) => throw new NotImplementedException();

        /// <inheritdoc/>
        public ValueTask<PermissionState> EvaluatePermissionAsync(Guid workspaceId, IReadOnlyCollection<Guid> groupIds, string permissionKey, CancellationToken cancellationToken = default) => throw new NotImplementedException();

        /// <inheritdoc/>
        public ValueTask<Workspace?> GetWorkspaceAsync(Guid workspaceId, CancellationToken cancellationToken = default) => throw new NotImplementedException();

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<PermissionGroup>> GetGlobalGroupsForWorkspaceAsync(Guid workspaceId, CancellationToken cancellationToken = default) => throw new NotImplementedException();

        /// <inheritdoc/>
        public ValueTask AssignWorkspaceToGlobalGroupAsync(Guid workspaceId, Guid globalGroupId, CancellationToken cancellationToken = default) => throw new NotImplementedException();

        /// <inheritdoc/>
        public ValueTask RemoveWorkspaceFromGlobalGroupAsync(Guid workspaceId, Guid globalGroupId, CancellationToken cancellationToken = default) => throw new NotImplementedException();

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<UserPermissionOverride>> GetUserOverridesAsync(Guid workspaceId, string platformId, string platformUserId, CancellationToken cancellationToken = default) => throw new NotImplementedException();

        /// <inheritdoc/>
        public ValueTask<PermissionGroup> UpsertGroupAsync(PermissionGroup group, CancellationToken cancellationToken = default) => throw new NotImplementedException();

        /// <inheritdoc/>
        public ValueTask DeleteGroupAsync(Guid groupId, CancellationToken cancellationToken = default) => throw new NotImplementedException();

        /// <inheritdoc/>
        public ValueTask SetGrantAsync(Guid groupId, string permissionKey, PermissionState state, CancellationToken cancellationToken = default) => throw new NotImplementedException();

        /// <inheritdoc/>
        public ValueTask SetGrantsBatchAsync(Guid groupId, IReadOnlyDictionary<string, PermissionState> grants, CancellationToken cancellationToken = default) => throw new NotImplementedException();

        /// <inheritdoc/>
        public ValueTask<PermissionGroup> SeedDefaultGlobalGroupAsync(IReadOnlyCollection<string>? enabledDangerousFeatureKeys = null, CancellationToken cancellationToken = default) => throw new NotImplementedException();

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<PermissionGroupMember>> GetGroupMembersAsync(Guid groupId, CancellationToken cancellationToken = default) => throw new NotImplementedException();

        /// <inheritdoc/>
        public ValueTask AddGroupMemberAsync(PermissionGroupMember member, CancellationToken cancellationToken = default) => throw new NotImplementedException();

        /// <inheritdoc/>
        public ValueTask RemoveGroupMemberAsync(Guid groupId, string platformId, string platformUserId, CancellationToken cancellationToken = default) => throw new NotImplementedException();

        /// <inheritdoc/>
        public ValueTask SetUserOverrideAsync(UserPermissionOverride userOverride, CancellationToken cancellationToken = default) => throw new NotImplementedException();

        /// <inheritdoc/>
        public ValueTask UpsertRoleRosterAsync(WorkspacePlatformRoleRoster entry, CancellationToken cancellationToken = default) => throw new NotImplementedException();

        /// <inheritdoc/>
        public ValueTask SeedBuiltInWorkspaceGroupsAsync(Guid workspaceId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
    }

    /// <summary>
    /// Recording <see cref="IOutboundChatDispatcher"/> test double.
    /// </summary>
    private sealed class RecordingOutboundDispatcher : IOutboundChatDispatcher
    {
        /// <summary>Gets enqueued outbound messages.</summary>
        public List<OutboundChatMessage> Messages { get; } = [];

        /// <inheritdoc/>
        public ValueTask EnqueueAsync(OutboundChatMessage message, CancellationToken cancellationToken = default)
        {
            this.Messages.Add(message);
            return ValueTask.CompletedTask;
        }
    }

    /// <summary>
    /// Stub <see cref="IWorkspaceStore"/> returning configured platforms.
    /// </summary>
    private sealed class StubWorkspaceStore(IReadOnlyList<WorkspacePlatform> platforms) : IWorkspaceStore
    {
        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<WorkspacePlatform>> GetPlatformsAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<WorkspacePlatform>>([.. platforms.Where(p => p.WorkspaceId == workspaceId)]);

        /// <inheritdoc/>
        public ValueTask<Workspace?> GetByIdAsync(Guid workspaceId, CancellationToken cancellationToken = default) => throw new NotImplementedException();

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<Workspace>> GetByOwnerAsync(Guid ownerUserId, CancellationToken cancellationToken = default) => throw new NotImplementedException();

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<Workspace>> GetAllAsync(CancellationToken cancellationToken = default) => throw new NotImplementedException();

        /// <inheritdoc/>
        public ValueTask<Workspace> CreateWorkspaceAsync(Workspace workspace, WorkspacePlatform? primaryPlatform = null, CancellationToken cancellationToken = default) => throw new NotImplementedException();

        /// <inheritdoc/>
        public ValueTask<Workspace> UpdateWorkspaceAsync(Workspace workspace, CancellationToken cancellationToken = default) => throw new NotImplementedException();

        /// <inheritdoc/>
        public ValueTask<bool> DeleteWorkspaceAsync(Guid workspaceId, CancellationToken cancellationToken = default) => throw new NotImplementedException();

        /// <inheritdoc/>
        public ValueTask<WorkspacePlatform?> GetPlatformAsync(Guid workspaceId, string platformId, CancellationToken cancellationToken = default) => throw new NotImplementedException();

        /// <inheritdoc/>
        public ValueTask<WorkspacePlatform> UpsertPlatformAsync(WorkspacePlatform platform, string? plaintextCustomClientSecret = null, CancellationToken cancellationToken = default) => throw new NotImplementedException();

        /// <inheritdoc/>
        public ValueTask<WorkspacePlatform> SetCustomOAuthAppAsync(Guid workspaceId, string platformId, string? clientId, string? clientSecret, Uri? redirectUri = null, bool clearClientSecret = false, CancellationToken cancellationToken = default) => throw new NotImplementedException();

        /// <inheritdoc/>
        public ValueTask<PlatformOAuthAppCredentials?> GetCustomOAuthAppAsync(Guid workspaceId, string platformId, CancellationToken cancellationToken = default) => throw new NotImplementedException();

        /// <inheritdoc/>
        public ValueTask<bool> RemovePlatformAsync(Guid workspaceId, string platformId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
    }

    /// <summary>
    /// Recording <see cref="IEngagementAutoCloseParticipant"/> test double.
    /// </summary>
    private sealed class RecordingParticipant(int processedCount) : IEngagementAutoCloseParticipant
    {
        /// <summary>Gets recorded invocation timestamps.</summary>
        public List<DateTimeOffset> InvokedAtUtc { get; } = [];

        /// <inheritdoc/>
        public ValueTask<int> ProcessTimersAsync(DateTimeOffset utcNow, CancellationToken cancellationToken = default)
        {
            this.InvokedAtUtc.Add(utcNow);
            return ValueTask.FromResult(processedCount);
        }
    }

    /// <summary>
    /// Failing <see cref="IEngagementAutoCloseParticipant"/> test double.
    /// </summary>
    private sealed class FailingParticipant : IEngagementAutoCloseParticipant
    {
        /// <inheritdoc/>
        public ValueTask<int> ProcessTimersAsync(DateTimeOffset utcNow, CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("Simulated participant failure.");
    }

    /// <summary>
    /// Stub built-in command handler exposing sub-command, optional, and candidate triggers.
    /// </summary>
    [Command("subalias")]
    private sealed class StubBuiltInCommand : IBuiltInCommandHandler
    {
        /// <inheritdoc/>
        public string CommandId => "bot.stub";

        /// <inheritdoc/>
        public string DefaultSubCommandTrigger => "stubsub";

        /// <inheritdoc/>
        public IReadOnlyList<string> OptionalTopLevelTriggers => ["optalias"];

        /// <inheritdoc/>
        public ValueTask ExecuteAsync(BuiltInCommandContext context, CancellationToken cancellationToken = default) =>
            ValueTask.CompletedTask;
    }

    /// <summary>
    /// Stub <see cref="ICommandRepository"/> returning configured custom commands.
    /// </summary>
    private sealed class StubCommandRepository(IReadOnlyList<CustomCommand> commands) : ICommandRepository
    {
        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<CustomCommand>> GetCommandsAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<CustomCommand>>([.. commands.Where(c => c.WorkspaceId == workspaceId)]);

        /// <inheritdoc/>
        public ValueTask<CustomCommand?> GetByTriggerAsync(Guid workspaceId, string trigger, CancellationToken cancellationToken = default) => throw new NotImplementedException();

        /// <inheritdoc/>
        public ValueTask UpsertAsync(CustomCommand command, CancellationToken cancellationToken = default) => throw new NotImplementedException();

        /// <inheritdoc/>
        public ValueTask DeleteAsync(Guid workspaceId, Guid commandId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
    }

    /// <summary>
    /// Stub <see cref="IWorkspaceScriptStore"/> returning configured scripts.
    /// </summary>
    private sealed class StubScriptStore(IReadOnlyList<WorkspaceScript> scripts) : IWorkspaceScriptStore
    {
        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<WorkspaceScript>> GetScriptsAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<WorkspaceScript>>([.. scripts.Where(s => s.WorkspaceId == workspaceId)]);

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<WorkspaceScript>> GetPermanentlyLoadedScriptsAsync(CancellationToken cancellationToken = default) => throw new NotImplementedException();

        /// <inheritdoc/>
        public ValueTask<WorkspaceScript?> GetByIdAsync(Guid workspaceId, Guid scriptId, CancellationToken cancellationToken = default) => throw new NotImplementedException();

        /// <inheritdoc/>
        public ValueTask<WorkspaceScript?> GetByPathAsync(Guid workspaceId, string path, CancellationToken cancellationToken = default) => throw new NotImplementedException();

        /// <inheritdoc/>
        public ValueTask<WorkspaceScript> UpsertAsync(WorkspaceScript script, CancellationToken cancellationToken = default) => throw new NotImplementedException();

        /// <inheritdoc/>
        public ValueTask<bool> DeleteAsync(Guid workspaceId, Guid scriptId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
    }

    /// <summary>
    /// Stub <see cref="IAdditionalCommandTriggerProvider"/> returning configured triggers.
    /// </summary>
    private sealed class StubAdditionalTriggerProvider(IReadOnlyList<AdditionalCommandTriggerEntry> entries)
        : IAdditionalCommandTriggerProvider
    {
        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<AdditionalCommandTriggerEntry>> GetTriggersAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(entries);
    }

    /// <summary>
    /// Stub <see cref="IModerationService"/> blocking <c>badword</c> messages.
    /// </summary>
    private sealed class StubModerationService : IModerationService
    {
        /// <inheritdoc/>
        public ValueTask<ModerationResult> EvaluateAndEnforceMessageAsync(
            IChatMessage message,
            string? currentGame = null,
            string? currentTitle = null,
            bool isSuspiciousUser = false,
            CancellationToken cancellationToken = default) =>
            message.RawText.Contains("badword", StringComparison.OrdinalIgnoreCase)
                ? ValueTask.FromResult(new ModerationResult { IsAllowed = false, RecommendedAction = ModerationActionType.DeleteOnly })
                : ValueTask.FromResult(new ModerationResult { IsAllowed = true });

        /// <inheritdoc/>
        public ValueTask<AlertPayloadModerationResult> EvaluateAlertPayloadAsync(Guid workspaceId, string? actorDisplayName, string? viewerMessageText, string eventCategory, string? currentGame = null, string? currentTitle = null, CancellationToken cancellationToken = default) => throw new NotImplementedException();

        /// <inheritdoc/>
        public void InvalidateWorkspaceCache(Guid workspaceId) => throw new NotImplementedException();

        /// <inheritdoc/>
        public ValueTask<int> ResetUserStrikesAsync(Guid workspaceId, string platformId, string platformUserId, ModerationFilterCategory? category = null, string? forgivenByUserId = null, CancellationToken cancellationToken = default) => throw new NotImplementedException();

        /// <inheritdoc/>
        public ValueTask<ModerationSimulationResult> SimulateAsync(Guid workspaceId, string sampleText, string? currentGame = null, string? currentTitle = null, bool isFirstMessage = false, int? accountAgeDays = null, bool isSuspiciousUser = false, CancellationToken cancellationToken = default) => throw new NotImplementedException();

        /// <inheritdoc/>
        public FilterValidationResult ValidateFilterRule(ModerationFilterRule rule) => throw new NotImplementedException();
    }

    /// <summary>
    /// Recording <see cref="IKeywordListenerService"/> test double.
    /// </summary>
    private sealed class RecordingKeywordService : IKeywordListenerService
    {
        /// <summary>Gets evaluated raw message texts.</summary>
        public List<string> EvaluatedMessages { get; } = [];

        /// <inheritdoc/>
        public ValueTask<KeywordEvaluationResult> EvaluateMessageAsync(IChatMessage message, string? currentGame = null, CancellationToken cancellationToken = default)
        {
            this.EvaluatedMessages.Add(message.RawText);
            return ValueTask.FromResult(KeywordEvaluationResult.Empty);
        }
    }

    /// <summary>
    /// Recording <see cref="IBareChatMessageInterceptor"/> test double.
    /// </summary>
    private sealed class RecordingBareChatInterceptor(
        int order,
        bool receiveCommandMessages,
        Func<IChatMessage, bool> shouldConsume,
        Action<IChatMessage> onInvoke) : IBareChatMessageInterceptor
    {
        /// <inheritdoc/>
        public int Order { get; } = order;

        /// <inheritdoc/>
        public bool ReceiveCommandMessages { get; } = receiveCommandMessages;

        /// <inheritdoc/>
        public ValueTask<bool> TryInterceptAsync(IChatMessage message, CancellationToken cancellationToken = default)
        {
            onInvoke(message);
            return ValueTask.FromResult(shouldConsume(message));
        }
    }
}
