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
using StreamActions.Core.Actions;
using StreamActions.Core.Auth;
using StreamActions.Core.Commands;
using StreamActions.Core.Engagement;
using StreamActions.Core.Entities.Features;
using StreamActions.Core.Entities.Permissions;
using StreamActions.Core.Entities.Platforms;
using StreamActions.Core.Entities.Workspaces;
using StreamActions.Core.Events;
using StreamActions.Core.Loyalty;
using StreamActions.Core.Messaging;
using StreamActions.Core.Moderation;
using StreamActions.Core.Permissions;
using StreamActions.Core.Platforms;
using StreamActions.Core.Polls;
using StreamActions.Core.Queues;
using StreamActions.Core.Raffles;
using StreamActions.Core.Templates;
using StreamActions.Core.Tests.Actions;
using StreamActions.Core.Tests.Commands;
using StreamActions.Core.Timers;
using StreamActions.Core.Workspaces;
using System.Collections.Concurrent;
using Xunit;

namespace StreamActions.Core.Tests.Platforms;

/// <summary>
/// Unit tests for <see cref="PlatformCapabilities.Streaming"/>, non-streaming primary workspace execution,
/// strict preservation of dangerous global feature gates, Discord resource quotas, and Plugin SDK bridges.
/// </summary>
public sealed class NonStreamingAndBridgeTests
{
    #region StreamingCapabilityAndStatusGates

    /// <summary>
    /// Verifies that <see cref="PlatformCapabilities.Streaming"/> occupies bit 7 (<c>128</c>).
    /// </summary>
    [Fact]
    [Trait("Member", "Streaming")]
    public void PlatformCapabilitiesStreamingHasExpectedBitFlagValue()
    {
        _ = ((int)PlatformCapabilities.Streaming).Should().Be(128);
        _ = PlatformCapabilities.Streaming.Should().NotHaveFlag(PlatformCapabilities.Chat);
    }

    /// <summary>
    /// Verifies that non-streaming primary workspaces satisfy <see cref="StreamStatusRequirement.OnlineOnly"/>
    /// in <see cref="CommandDispatcher"/>, while streaming primary workspaces still reject when offline.
    /// </summary>
    [Fact]
    [Trait("Member", "DispatchAsync")]
    public async Task CommandDispatcherAllowsOnlineOnlyCommandsOnNonStreamingPrimaryWorkspaceWhenOffline()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;

        // 1. Non-streaming primary workspace ("discord" without PlatformCapabilities.Streaming) -> OnlineOnly runs while offline.
        await using (CommandTestHarness.DispatcherTestRig nonStreamingRig = CommandTestHarness.CreateRig())
        {
            nonStreamingRig.WorkspaceStore.Workspaces[CommandTestHarness.DefaultWorkspaceId].PrimaryPlatformId = "discord";
            nonStreamingRig.WorkspaceStore.Platforms.Clear();
            nonStreamingRig.WorkspaceStore.Platforms[(CommandTestHarness.DefaultWorkspaceId, "discord")] = new WorkspacePlatform
            {
                Id = Guid.CreateVersion7(),
                WorkspaceId = CommandTestHarness.DefaultWorkspaceId,
                PlatformId = "discord",
                Role = PlatformRole.Primary,
                PlatformChannelId = "guild-1",
            };

            using CommandDispatcher dispatcher = new(
                nonStreamingRig.BuiltInRegistry,
                nonStreamingRig.AstCache,
                nonStreamingRig.CooldownTracker,
                nonStreamingRig.TagRegistry,
                nonStreamingRig.PermissionService,
                nonStreamingRig.TimeProvider,
                NullLogger<CommandDispatcher>.Instance,
                nonStreamingRig.CommandRepository,
                nonStreamingRig.CounterStore,
                nonStreamingRig.LoyaltyStore,
                nonStreamingRig.WorkspaceStore,
                nonStreamingRig.KeyValueStore,
                nonStreamingRig.StreamStatusProvider,
                nonStreamingRig.OutboundDispatcher,
                nonStreamingRig.Localizer,
                platforms: [new StubChatPlatform("discord", PlatformCapabilities.Chat)]);

            await nonStreamingRig.CommandRepository.UpsertAsync(
                new CustomCommand
                {
                    Id = Guid.CreateVersion7(),
                    WorkspaceId = CommandTestHarness.DefaultWorkspaceId,
                    Trigger = "ping",
                    RoutineJson = CommandRoutine.FromPlainText("Discord pong!").ToJson(),
                    IsEnabled = true,
                    StreamStatusRequirement = StreamStatusRequirement.OnlineOnly,
                },
                ct);

            CommandDispatchResult result = await dispatcher.DispatchAsync(
                CommandTestHarness.CreateChatCommand("ping", platformId: "discord", channelId: "guild-1"),
                ct);

            _ = result.Status.Should().Be(CommandDispatchStatus.Executed);
            _ = nonStreamingRig.OutboundDispatcher.Messages.Should().ContainSingle(static m => m.Message == "Discord pong!");
        }

        // 2. Streaming primary workspace ("twitch" with PlatformCapabilities.Streaming) -> OnlineOnly still rejected offline.
        await using CommandTestHarness.DispatcherTestRig streamingRig = CommandTestHarness.CreateRig();
        using CommandDispatcher streamingDispatcher = new(
            streamingRig.BuiltInRegistry,
            streamingRig.AstCache,
            streamingRig.CooldownTracker,
            streamingRig.TagRegistry,
            streamingRig.PermissionService,
            streamingRig.TimeProvider,
            NullLogger<CommandDispatcher>.Instance,
            streamingRig.CommandRepository,
            streamingRig.CounterStore,
            streamingRig.LoyaltyStore,
            streamingRig.WorkspaceStore,
            streamingRig.KeyValueStore,
            streamingRig.StreamStatusProvider,
            streamingRig.OutboundDispatcher,
            streamingRig.Localizer,
            platforms: [new StubChatPlatform("twitch", PlatformCapabilities.Chat | PlatformCapabilities.Streaming)]);

        await streamingRig.CommandRepository.UpsertAsync(
            new CustomCommand
            {
                Id = Guid.CreateVersion7(),
                WorkspaceId = CommandTestHarness.DefaultWorkspaceId,
                Trigger = "liveonly",
                RoutineJson = CommandRoutine.FromPlainText("Live only!").ToJson(),
                IsEnabled = true,
                StreamStatusRequirement = StreamStatusRequirement.OnlineOnly,
            },
            ct);

        CommandDispatchResult offlineResult = await streamingDispatcher.DispatchAsync(
            CommandTestHarness.CreateChatCommand("liveonly", platformId: "twitch"),
            ct);

        _ = offlineResult.Status.Should().Be(CommandDispatchStatus.StreamStatusMismatch);
    }

    /// <summary>
    /// Verifies that <see cref="KeywordListenerService"/> executes <see cref="StreamStatusRequirement.OnlineOnly"/> keywords
    /// on non-streaming primary workspaces while still skipping them offline on streaming workspaces.
    /// </summary>
    [Fact]
    [Trait("Member", "EvaluateMessageAsync")]
    public async Task KeywordListenerServiceAllowsOnlineOnlyOnNonStreamingPrimaryAndEnforcesOfflineOnStreaming()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Guid workspaceId = CommandTestHarness.DefaultWorkspaceId;

        await using CommandTestHarness.DispatcherTestRig nonStreamingRig = CommandTestHarness.CreateRig();
        nonStreamingRig.WorkspaceStore.Workspaces[workspaceId].PrimaryPlatformId = "discord";
        nonStreamingRig.WorkspaceStore.Platforms.Clear();
        nonStreamingRig.WorkspaceStore.Platforms[(workspaceId, "discord")] = new WorkspacePlatform
        {
            Id = Guid.CreateVersion7(),
            WorkspaceId = workspaceId,
            PlatformId = "discord",
            Role = PlatformRole.Primary,
            PlatformChannelId = "chan-discord",
        };

        InMemoryKeywordRepo keywordRepo = new();
        _ = await keywordRepo.UpsertAsync(
            new WorkspaceKeyword
            {
                WorkspaceId = workspaceId,
                Name = "HelpKeyword",
                Pattern = @"\bhelp\b",
                IsRegex = true,
                StreamStatusRequirement = StreamStatusRequirement.OnlineOnly,
                RoutineJson = new CommandRoutine([new ChatSendActionStep("Help is on the way!")]).ToJson(),
                IsEnabled = true,
            },
            ct);

        using KeywordListenerService nonStreamingListener = new(
            cooldownTracker: nonStreamingRig.CooldownTracker,
            tagRegistry: nonStreamingRig.TagRegistry,
            permissionService: nonStreamingRig.PermissionService,
            keywordRepository: keywordRepo,
            streamStatusProvider: nonStreamingRig.StreamStatusProvider,
            outboundDispatcher: nonStreamingRig.OutboundDispatcher,
            counterStore: nonStreamingRig.CounterStore,
            loyaltyStore: nonStreamingRig.LoyaltyStore,
            keyValueStore: nonStreamingRig.KeyValueStore,
            timeProvider: nonStreamingRig.TimeProvider,
            logger: NullLogger<KeywordListenerService>.Instance,
            workspaceStore: nonStreamingRig.WorkspaceStore,
            platforms: [new StubChatPlatform("discord", PlatformCapabilities.Chat)]);

        KeywordEvaluationResult nonStreamingResult = await nonStreamingListener.EvaluateMessageAsync(
            new ChatMessage(
                workspaceId,
                "discord",
                "m-1",
                new ChatUser("discord", "u-1", "alice", "Alice", PlatformUserDesignations.None),
                new ChatChannel(workspaceId, "discord", "chan-discord", "#general"),
                "need help please",
                nonStreamingRig.TimeProvider.GetUtcNow()),
            cancellationToken: ct);

        _ = nonStreamingResult.MatchedCount.Should().Be(1);
        _ = nonStreamingResult.ExecutedCount.Should().Be(1);
        _ = nonStreamingRig.OutboundDispatcher.Messages.Should().ContainSingle(static m => m.Message == "Help is on the way!");

        // Now verify streaming workspace still skips OnlineOnly when offline.
        using KeywordListenerService streamingListener = new(
            cooldownTracker: new CommandCooldownTracker(nonStreamingRig.TimeProvider),
            tagRegistry: nonStreamingRig.TagRegistry,
            permissionService: nonStreamingRig.PermissionService,
            keywordRepository: keywordRepo,
            streamStatusProvider: nonStreamingRig.StreamStatusProvider,
            outboundDispatcher: nonStreamingRig.OutboundDispatcher,
            counterStore: nonStreamingRig.CounterStore,
            loyaltyStore: nonStreamingRig.LoyaltyStore,
            keyValueStore: nonStreamingRig.KeyValueStore,
            timeProvider: nonStreamingRig.TimeProvider,
            logger: NullLogger<KeywordListenerService>.Instance,
            workspaceStore: nonStreamingRig.WorkspaceStore,
            platforms: [new StubChatPlatform("discord", PlatformCapabilities.Chat | PlatformCapabilities.Streaming)]);

        KeywordEvaluationResult streamingResult = await streamingListener.EvaluateMessageAsync(
            new ChatMessage(
                workspaceId,
                "discord",
                "m-2",
                new ChatUser("discord", "u-1", "alice", "Alice", PlatformUserDesignations.None),
                new ChatChannel(workspaceId, "discord", "chan-discord", "#general"),
                "need help please",
                nonStreamingRig.TimeProvider.GetUtcNow()),
            cancellationToken: ct);

        _ = streamingResult.MatchedCount.Should().Be(1);
        _ = streamingResult.ExecutedCount.Should().Be(0);
    }

    /// <summary>
    /// Verifies that <see cref="SmartTimerService"/> evaluates <see cref="StreamStatusRequirement.OnlineOnly"/> timers
    /// on non-streaming primary workspaces while preserving strict <c>OnlineOnly</c> gating on streaming workspaces.
    /// </summary>
    [Fact]
    [Trait("Member", "EvaluateWorkspaceTimersAsync")]
    public async Task SmartTimerServiceFiresOnlineOnlyTimersOnNonStreamingPrimaryWorkspace()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        FakeTimeProvider fakeTime = new(new DateTimeOffset(2026, 6, 1, 12, 0, 0, TimeSpan.Zero));
        Guid workspaceId = Guid.CreateVersion7();

        CommandTestHarness.InMemoryWorkspaceStore workspaceStore = new();
        workspaceStore.Workspaces[workspaceId] = new Workspace
        {
            Id = workspaceId,
            OwnerUserId = CommandTestHarness.DefaultOwnerUserId,
            Name = "Discord Primary",
            Slug = "discord-primary",
            PrimaryPlatformId = "discord",
        };
        workspaceStore.Platforms[(workspaceId, "discord")] = new WorkspacePlatform
        {
            Id = Guid.CreateVersion7(),
            WorkspaceId = workspaceId,
            PlatformId = "discord",
            Role = PlatformRole.Primary,
            PlatformChannelId = "chan-999",
        };

        InMemoryTimerRepo timerRepo = new();
        _ = await timerRepo.UpsertAsync(
            new WorkspaceTimer
            {
                Id = Guid.CreateVersion7(),
                WorkspaceId = workspaceId,
                PoolName = "reminders",
                IntervalSeconds = 60,
                MinChatLinesThreshold = 0,
                StreamStatusRequirement = StreamStatusRequirement.OnlineOnly,
                RoutineJson = "{\"steps\":[{\"$type\":\"chat.send\",\"message\":\"Scheduled reminder\"}]}",
                IsEnabled = true,
            },
            ct);

        using StreamSessionTracker tracker = new(fakeTime);
        CommandTestHarness.RecordingOutboundChatDispatcher outbound = new();
        TagRegistry tagRegistry = CoreTagRegistryFactory.CreateDefaultRegistry();

        SmartTimerService nonStreamingTimers = new(
            tagRegistry: tagRegistry,
            timerRepository: timerRepo,
            workspaceStore: workspaceStore,
            streamStatusProvider: tracker,
            outboundDispatcher: outbound,
            timeProvider: fakeTime,
            logger: NullLogger<SmartTimerService>.Instance,
            platforms: [new StubChatPlatform("discord", PlatformCapabilities.Chat)]);

        fakeTime.Advance(TimeSpan.FromSeconds(61));
        _ = await nonStreamingTimers.EvaluateWorkspaceTimersAsync(workspaceId, ct);
        _ = outbound.Messages.Should().ContainSingle();
        _ = outbound.Messages[0].PlatformId.Should().Be("discord");
        _ = outbound.Messages[0].Message.Should().Be("Scheduled reminder");

        // Verify streaming platform still suppresses OnlineOnly timer while offline.
        outbound.Messages.Clear();
        fakeTime.Advance(TimeSpan.FromMinutes(5));
        SmartTimerService streamingTimers = new(
            tagRegistry: tagRegistry,
            timerRepository: timerRepo,
            workspaceStore: workspaceStore,
            streamStatusProvider: tracker,
            outboundDispatcher: outbound,
            timeProvider: fakeTime,
            logger: NullLogger<SmartTimerService>.Instance,
            platforms: [new StubChatPlatform("discord", PlatformCapabilities.Chat | PlatformCapabilities.Streaming)]);

        _ = await streamingTimers.EvaluateWorkspaceTimersAsync(workspaceId, ct);
        _ = outbound.Messages.Should().BeEmpty();
    }

    /// <summary>
    /// Verifies that <see cref="OutboundChatDispatcher"/> routes <see cref="OutboundTargetScope.AllActiveStreamPlatforms"/>
    /// to a non-streaming primary platform (excluding <see cref="PlatformRole.Addon"/>), and keeps skipping Addon platforms
    /// when a live streaming primary platform is attached.
    /// </summary>
    [Fact]
    [Trait("Member", "EnqueueAsync")]
    public async Task OutboundChatDispatcherRoutesAllActiveStreamPlatformsToNonStreamingPrimaryAndSkipsAddons()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        FakeTimeProvider fakeTime = new(new DateTimeOffset(2026, 6, 1, 12, 0, 0, TimeSpan.Zero));

        // 1. Standalone Discord primary + unconfigured addon -> routes to Discord primary without dropping.
        Guid nonStreamingWs = Guid.CreateVersion7();
        CommandTestHarness.InMemoryWorkspaceStore store = new();
        store.Workspaces[nonStreamingWs] = new Workspace
        {
            Id = nonStreamingWs,
            OwnerUserId = CommandTestHarness.DefaultOwnerUserId,
            Name = "Discord Guild",
            Slug = "discord-guild",
            PrimaryPlatformId = "discord",
        };
        store.Platforms[(nonStreamingWs, "discord")] = new WorkspacePlatform
        {
            Id = Guid.CreateVersion7(),
            WorkspaceId = nonStreamingWs,
            PlatformId = "discord",
            Role = PlatformRole.Primary,
            PlatformChannelId = "discord-chan-1",
        };

        StubChatPlatform discordPlatform = new("discord", PlatformCapabilities.Chat);
        StubChatPlatform twitchPlatform = new("twitch", PlatformCapabilities.Chat | PlatformCapabilities.Streaming);
        DefaultStreamStatusProvider statusProvider = new();

        using OutboundChatDispatcher dispatcher = new(
            [discordPlatform, twitchPlatform],
            statusProvider,
            fakeTime,
            NullLogger<OutboundChatDispatcher>.Instance,
            workspaceStore: store);

        TaskCompletionSource firstDelivered = discordPlatform.ExpectMessages(1);
        await dispatcher.EnqueueAsync(
            new OutboundChatMessage(
                nonStreamingWs,
                string.Empty,
                string.Empty,
                "Hello standalone community!",
                TargetScope: OutboundTargetScope.AllActiveStreamPlatforms),
            ct);

        // 2. Streaming workspace (Twitch live Primary + Discord Addon) -> AllActiveStreamPlatforms sends ONLY to Twitch, SpecificPlatform still reaches Discord.
        Guid streamingWs = Guid.CreateVersion7();
        store.Workspaces[streamingWs] = new Workspace
        {
            Id = streamingWs,
            OwnerUserId = CommandTestHarness.DefaultOwnerUserId,
            Name = "Streaming Workspace",
            Slug = "streaming-ws",
            PrimaryPlatformId = "twitch",
        };
        store.Platforms[(streamingWs, "twitch")] = new WorkspacePlatform
        {
            Id = Guid.CreateVersion7(),
            WorkspaceId = streamingWs,
            PlatformId = "twitch",
            Role = PlatformRole.Primary,
            PlatformChannelId = "twitch-chan-1",
        };
        store.Platforms[(streamingWs, "discord")] = new WorkspacePlatform
        {
            Id = Guid.CreateVersion7(),
            WorkspaceId = streamingWs,
            PlatformId = "discord",
            Role = PlatformRole.Addon,
            PlatformChannelId = "discord-addon-chan",
        };
        statusProvider.SetPlatformStatus(streamingWs, "twitch", isLive: true);

        TaskCompletionSource twitchDelivered = twitchPlatform.ExpectMessages(1);
        TaskCompletionSource addonSpecificDelivered = discordPlatform.ExpectMessages(2);

        await dispatcher.EnqueueAsync(
            new OutboundChatMessage(
                streamingWs,
                "twitch",
                "twitch-chan-1",
                "Live stream announcement",
                TargetScope: OutboundTargetScope.AllActiveStreamPlatforms),
            ct);
        await dispatcher.EnqueueAsync(
            new OutboundChatMessage(
                streamingWs,
                "discord",
                "discord-addon-chan",
                "Direct addon message",
                TargetScope: OutboundTargetScope.SpecificPlatform),
            ct);

        await dispatcher.StartAsync(ct);
        try
        {
            await firstDelivered.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);
            await twitchDelivered.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);
            await addonSpecificDelivered.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);

            _ = twitchPlatform.SentMessages.Should().ContainSingle(static m => m.Message == "Live stream announcement");
            _ = discordPlatform.SentMessages.Select(static m => m.Message).Should().Equal(
                "Hello standalone community!",
                "Direct addon message");
            _ = discordPlatform.SentMessages.Should().NotContain(static m => m.Message == "Live stream announcement");
        }
        finally
        {
            await dispatcher.StopAsync(ct);
        }
    }

    #endregion StreamingCapabilityAndStatusGates

    #region StrictDangerousFeatureGatePreservation

    /// <summary>
    /// Verifies that non-streaming primary workspaces STILL strictly require
    /// <see cref="BuiltInPermissionKeys.FeatureActionBlocksOfflineSchedule"/> for off-stream Timer/Cron profiles.
    /// </summary>
    [Fact]
    [Trait("Member", "EvaluateDueSchedulesAsync")]
    public async Task ActionBlockTriggerDispatcherStrictlyEnforcesOfflineScheduleFlagOnNonStreamingPrimaryWorkspace()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        FakeTimeProvider fakeTime = new(new DateTimeOffset(2026, 6, 1, 12, 5, 0, TimeSpan.Zero));
        using ActionBlockTestRig rig = new(fakeTime);
        Guid workspaceId = CommandTestHarness.DefaultWorkspaceId;

        rig.PermissionStore.Workspaces[workspaceId] = new Workspace
        {
            Id = workspaceId,
            OwnerUserId = CommandTestHarness.DefaultOwnerUserId,
            Name = "Discord Standalone",
            Slug = "discord-standalone",
            PrimaryPlatformId = "discord",
        };
        await rig.PermissionService.InvalidateWorkspaceAsync(workspaceId, ct);

        ActionBlockBindingResult bound = await rig.BindingService.CreateProfileWithNewTaskAsync(
            workspaceId,
            "Offstream Discord Timer",
            new ProfileTriggerDefinition
            {
                TriggerId = BuiltInTriggerIds.TimerOrCron,
                PlatformId = "discord",
                ScheduleMode = ProfileTriggerScheduleMode.Interval,
                IntervalSeconds = 60,
            },
            "Offstream Task",
            cancellationToken: ct);

        bound.Task.Blocks = [new SendMessageActionBlock("Scheduled ping!")];
        _ = await rig.ActionBlockStore.UpsertTaskAsync(bound.Task, ct);

        // Without FeatureActionBlocksOfflineSchedule -> blocked (0 fired).
        int firedWithoutFlag = await rig.TriggerDispatcher.EvaluateDueSchedulesAsync(ct);
        _ = firedWithoutFlag.Should().Be(0);
        _ = rig.SentOutboundMessages.Should().BeEmpty();

        // Grant FeatureActionBlocksOfflineSchedule explicitly -> allowed and fires cleanly.
        await rig.AddGlobalGroupForWorkspaceAsync(
            workspaceId,
            new PermissionGroup { Id = Guid.CreateVersion7(), Name = "Offstream Plan" },
            new PermissionGrant
            {
                Id = Guid.CreateVersion7(),
                PermissionKey = BuiltInPermissionKeys.FeatureActionBlocksOfflineSchedule,
                State = PermissionState.Allow,
            });

        int firedWithFlag = await rig.TriggerDispatcher.EvaluateDueSchedulesAsync(ct);
        _ = firedWithFlag.Should().Be(1);
        _ = rig.SentOutboundMessages.Should().ContainSingle(static m => m.Message == "Scheduled ping!");
    }

    /// <summary>
    /// Verifies that <see cref="BuiltInPermissionKeys.FeaturePlatformDiscordStandalone"/> and
    /// <see cref="BuiltInPermissionKeys.FeatureDiscordMessageCache"/> are implicit-deny dangerous global features.
    /// </summary>
    [Fact]
    [Trait("Member", "IsAllowedAsync")]
    public async Task DiscordDangerousFeatureFlagsAreImplicitDenyUnlessExplicitlyGranted()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using CommandTestHarness.DispatcherTestRig rig = CommandTestHarness.CreateRig(seedDefaultPermissions: false);
        Guid workspaceId = CommandTestHarness.DefaultWorkspaceId;
        PlatformUserIdentity actor = new("discord", "owner-1", "owner", PlatformUserDesignations.Broadcaster);

        _ = (await rig.PermissionService.IsAllowedAsync(workspaceId, actor, BuiltInPermissionKeys.FeaturePlatformDiscordStandalone, ct))
            .Should().BeFalse();
        _ = (await rig.PermissionService.IsAllowedAsync(workspaceId, actor, BuiltInPermissionKeys.FeatureDiscordMessageCache, ct))
            .Should().BeFalse();

        Guid groupId = Guid.CreateVersion7();
        _ = await rig.PermissionStore.UpsertGroupAsync(new PermissionGroup { Id = groupId, Name = "Discord Admin Plan" }, ct);
        rig.PermissionStore.WorkspaceGlobalAssignments.Add(new WorkspaceGlobalGroupAssignment
        {
            WorkspaceId = workspaceId,
            GlobalGroupId = groupId,
        });
        await rig.PermissionStore.SetGrantAsync(groupId, BuiltInPermissionKeys.FeaturePlatformDiscordStandalone, PermissionState.Allow, ct);
        await rig.PermissionStore.SetGrantAsync(groupId, BuiltInPermissionKeys.FeatureDiscordMessageCache, PermissionState.Allow, ct);
        await rig.PermissionService.InvalidateWorkspaceAsync(workspaceId, ct);

        _ = (await rig.PermissionService.IsAllowedAsync(workspaceId, actor, BuiltInPermissionKeys.FeaturePlatformDiscordStandalone, ct))
            .Should().BeTrue();
        _ = (await rig.PermissionService.IsAllowedAsync(workspaceId, actor, BuiltInPermissionKeys.FeatureDiscordMessageCache, ct))
            .Should().BeTrue();
    }

    #endregion StrictDangerousFeatureGatePreservation

    #region ResourceQuotasAndPluginSdkBridges

    /// <summary>
    /// Verifies Discord resource quota defaults and MAX resolution across assigned global groups.
    /// </summary>
    [Fact]
    [Trait("Member", "ResolveEffective")]
    public void WorkspaceResourceQuotasExposeDiscordDefaultsAndResolveMaximumOverrides()
    {
        WorkspaceResourceQuotas defaults = WorkspaceResourceQuotas.DefaultBaseline;
        _ = defaults.EffectiveMaxDiscordRestRequestsPerMinute.Should().Be(120);
        _ = defaults.EffectiveMaxDiscordCachedMessages.Should().Be(1000);
        _ = defaults.EffectiveDiscordMessageCacheTtlSeconds.Should().Be(3600);

        WorkspaceResourceQuotas resolved = WorkspaceResourceQuotas.ResolveEffective([
            new WorkspaceResourceQuotas(MaxDiscordRestRequestsPerMinute: 240, MaxDiscordCachedMessages: null, DiscordMessageCacheTtlSeconds: 1800),
            new WorkspaceResourceQuotas(MaxDiscordRestRequestsPerMinute: 180, MaxDiscordCachedMessages: 5000, DiscordMessageCacheTtlSeconds: 7200),
        ]);

        _ = resolved.EffectiveMaxDiscordRestRequestsPerMinute.Should().Be(240);
        _ = resolved.EffectiveMaxDiscordCachedMessages.Should().Be(5000);
        _ = resolved.EffectiveDiscordMessageCacheTtlSeconds.Should().Be(7200);
    }

    /// <summary>
    /// Verifies <see cref="IWorkspacePlatformRegistry"/>, <see cref="IPlatformRoleRosterSync"/>,
    /// <see cref="IPlatformEngagementBridge"/>, and <see cref="IPlatformModerationEvaluator"/> end-to-end behavior.
    /// </summary>
    [Fact]
    [Trait("Member", "GetAttachmentsForPlatformAsync")]
    public async Task PluginSdkBridgesDelegateCleanlyWithoutCoreOrDatabaseCoupling()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        FakeTimeProvider fakeTime = new(new DateTimeOffset(2026, 6, 1, 14, 0, 0, TimeSpan.Zero));
        Guid workspaceId = Guid.CreateVersion7();

        // 1. IWorkspacePlatformRegistry
        CommandTestHarness.InMemoryWorkspaceStore workspaceStore = new();
        workspaceStore.Workspaces[workspaceId] = new Workspace
        {
            Id = workspaceId,
            OwnerUserId = CommandTestHarness.DefaultOwnerUserId,
            Name = "Bridge Workspace",
            Slug = "bridge-ws",
            PrimaryPlatformId = "discord",
        };
        WorkspacePlatformRegistry registry = new(workspaceStore);
        await registry.UpsertPlatformAttachmentAsync(
            workspaceId,
            "discord",
            PlatformRole.Primary,
            "guild-123",
            new Dictionary<string, string> { ["announcement_channel"] = "chan-77" },
            ct);

        IReadOnlyList<WorkspacePlatformAttachment> attachments = await registry.GetAttachmentsForPlatformAsync("DISCORD", ct);
        _ = attachments.Should().ContainSingle();
        _ = attachments[0].WorkspaceId.Should().Be(workspaceId);
        _ = attachments[0].PlatformId.Should().Be("discord");
        _ = attachments[0].Role.Should().Be(PlatformRole.Primary);
        _ = attachments[0].PlatformChannelId.Should().Be("guild-123");
        _ = attachments[0].ExtraSettings!["announcement_channel"].Should().Be("chan-77");

        WorkspacePlatformAttachment? foundByChannel = await registry.FindWorkspaceByChannelAsync("discord", "guild-123", ct);
        _ = foundByChannel.Should().NotBeNull();
        _ = foundByChannel!.WorkspaceId.Should().Be(workspaceId);

        // 2. IPlatformRoleRosterSync
        InMemoryRosterStore rosterStore = new();
        PlatformRoleRosterSync rosterSync = new(rosterStore, fakeTime);
        await rosterSync.UpsertRosterEntryAsync(
            workspaceId,
            "discord",
            "user-42",
            "Alice",
            PlatformUserDesignations.Moderator | PlatformUserDesignations.Subscriber,
            ct);

        IReadOnlyList<PlatformRoleRosterEntry> roster = await rosterSync.GetRosterAsync(workspaceId, "discord", ct);
        _ = roster.Should().ContainSingle();
        _ = roster[0].PlatformUserId.Should().Be("user-42");
        _ = roster[0].Username.Should().Be("Alice");
        _ = roster[0].Designations.Should().HaveFlag(PlatformUserDesignations.Moderator);

        // 3. IPlatformEngagementBridge
        CommandTestHarness.InMemoryCommandRepository commandRepo = new();
        await commandRepo.UpsertAsync(
            new CustomCommand
            {
                Id = Guid.CreateVersion7(),
                WorkspaceId = workspaceId,
                Trigger = "slashonly",
                RoutineJson = CommandRoutine.FromPlainText("Hi").ToJson(),
                ExposeAsDiscordSlashCommand = true,
                IsEnabled = true,
            },
            ct);
        await commandRepo.UpsertAsync(
            new CustomCommand
            {
                Id = Guid.CreateVersion7(),
                WorkspaceId = workspaceId,
                Trigger = "chatonly",
                RoutineJson = CommandRoutine.FromPlainText("No slash").ToJson(),
                ExposeAsDiscordSlashCommand = false,
                IsEnabled = true,
            },
            ct);

        Guid profileId = Guid.CreateVersion7();
        PlatformEngagementBridge bridge = new(
            new StubViewerIdentityService(profileId),
            commandRepo,
            new StubViewerQueueService(),
            new StubRaffleService(),
            new StubPollService(),
            new StubLoyaltyStoreService());

        Guid? resolvedProfile = await bridge.ResolveViewerProfileIdAsync(workspaceId, "discord", "u-1", ct);
        _ = resolvedProfile.Should().Be(profileId);

        IReadOnlyList<PlatformSlashCommandDescriptor> slashCommands = await bridge.GetDiscordSlashCommandsAsync(workspaceId, ct);
        _ = slashCommands.Should().ContainSingle().Which.Trigger.Should().Be("slashonly");

        _ = (await bridge.JoinQueueAsync(workspaceId, "discord", "u-1", "Alice", cancellationToken: ct)).Succeeded.Should().BeTrue();
        _ = (await bridge.LeaveQueueAsync(workspaceId, "discord", "u-1", cancellationToken: ct)).Succeeded.Should().BeTrue();
        _ = (await bridge.EnterRaffleAsync(workspaceId, "discord", "u-1", "Alice", requestedEntries: 2, cancellationToken: ct)).Succeeded.Should().BeTrue();
        _ = (await bridge.CastPollVoteAsync(workspaceId, "discord", "u-1", "Alice", input: "1", cancellationToken: ct)).Succeeded.Should().BeTrue();
        _ = (await bridge.RedeemLoyaltyStoreItemAsync(workspaceId, "discord", "u-1", "alice", "Alice", "vip-badge", cancellationToken: ct)).Succeeded.Should().BeTrue();

        // 4. IPlatformModerationEvaluator
        PlatformModerationEvaluator modEvaluator = new(new StubModerationService(), fakeTime);
        (bool cleanFlagged, string? cleanReason) = await modEvaluator.EvaluateMessageAsync(
            workspaceId,
            "discord",
            "chan-1",
            "u-1",
            "alice",
            "hello world",
            cancellationToken: ct);
        _ = cleanFlagged.Should().BeFalse();
        _ = cleanReason.Should().BeNull();

        (bool badFlagged, string? badReason) = await modEvaluator.EvaluateMessageAsync(
            workspaceId,
            "discord",
            "chan-1",
            "u-1",
            "alice",
            "BLOCK_ME bad link",
            cancellationToken: ct);
        _ = badFlagged.Should().BeTrue();
        _ = badReason.Should().Be("Blocked word matched");
    }

    /// <summary>
    /// Verifies that <see cref="PlatformSessionCredentialProvider"/> resolves Discord <see cref="TokenRole.BotChat"/> credentials
    /// from either the shared instance root bot token (<c>workspaceId: null</c>) or workspace custom bot override,
    /// without ever requiring or falling back to a <see cref="TokenRole.Broadcaster"/> OAuth token.
    /// </summary>
    [Fact]
    [Trait("Member", "GetSessionCredentialsAsync")]
    public async Task PlatformSessionCredentialProviderResolvesDiscordRootAndCustomBotTokensWithoutBroadcasterOAuth()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Guid workspaceId = Guid.CreateVersion7();

        CommandTestHarness.InMemoryWorkspaceStore workspaceStore = new();
        workspaceStore.Workspaces[workspaceId] = new Workspace
        {
            Id = workspaceId,
            OwnerUserId = CommandTestHarness.DefaultOwnerUserId,
            Name = "Discord Guild",
            Slug = "discord-guild",
            PrimaryPlatformId = "discord",
        };
        workspaceStore.Platforms[(workspaceId, "discord")] = new WorkspacePlatform
        {
            Id = Guid.CreateVersion7(),
            WorkspaceId = workspaceId,
            PlatformId = "discord",
            Role = PlatformRole.Primary,
            PlatformChannelId = "guild-555",
        };

        InMemoryCredentialStore credentialStore = new();
        StubOAuthConfigResolver oauthResolver = new();
        PlatformTokenPayload rootBotPayload = new("root-bot-token", null, null, ["bot"], "Bot", "discord-app-1");
        PlatformTokenPayload broadcasterPayload = new("broadcaster-oauth-token", null, null, ["identify"], "Bearer", "discord-app-1");
        _ = await credentialStore.SaveTokenAsync(null, "discord", TokenRole.BotChat, rootBotPayload, CredentialStatus.Active, ct);
        _ = await credentialStore.SaveTokenAsync(workspaceId, "discord", TokenRole.Broadcaster, broadcasterPayload, CredentialStatus.Active, ct);

        StubBotCredentialResolver botResolver = new(
            new BotCredentialResolutionResult(
                BotCredentialResolutionStatus.Resolved,
                BotCredentialSource.InstanceDefaultBot,
                rootBotPayload,
                CredentialWorkspaceId: null,
                CredentialTokenRole: TokenRole.BotChat));

        PlatformSessionCredentialProvider provider = new(
            credentialStore,
            oauthResolver,
            workspaceStore,
            tokenLifecycleService: null,
            botCredentialResolver: botResolver);

        PlatformWorkspaceSessionCredentials? rootResult = await provider.GetSessionCredentialsAsync(workspaceId, "discord", ct);
        _ = rootResult.Should().NotBeNull();
        _ = rootResult.ScopeWorkspaceId.Should().BeNull();
        _ = rootResult.ResolvedRole.Should().Be(TokenRole.BotChat);
        _ = rootResult.Payload.AccessToken.Should().Be("root-bot-token");
        _ = rootResult.BroadcasterId.Should().Be("guild-555");
        _ = oauthResolver.LastFlow.Should().Be("instance-bot");

        // Workspace custom bot override resolves workspace BotChat credential instead.
        PlatformTokenPayload customBotPayload = new("custom-bot-token", null, null, ["bot"], "Bot", "custom-app-2");
        botResolver.NextResult = new BotCredentialResolutionResult(
            BotCredentialResolutionStatus.Resolved,
            BotCredentialSource.WorkspaceCustomBot,
            customBotPayload,
            CredentialWorkspaceId: workspaceId,
            CredentialTokenRole: TokenRole.BotChat);

        PlatformWorkspaceSessionCredentials? customResult = await provider.GetSessionCredentialsAsync(workspaceId, "discord", ct);
        _ = customResult.Should().NotBeNull();
        _ = customResult.ScopeWorkspaceId.Should().Be(workspaceId);
        _ = customResult.ResolvedRole.Should().Be(TokenRole.BotChat);
        _ = customResult.Payload.AccessToken.Should().Be("custom-bot-token");
        _ = oauthResolver.LastFlow.Should().Be("bot");

        // Broadcaster-only token on Discord (with no BotChat token) never falls back to Broadcaster OAuth.
        PlatformSessionCredentialProvider directStoreProvider = new(credentialStore, oauthResolver, workspaceStore);
        _ = await credentialStore.DeleteTokenAsync(null, "discord", TokenRole.BotChat, ct);

        PlatformWorkspaceSessionCredentials? noBotResult = await directStoreProvider.GetSessionCredentialsAsync(workspaceId, "discord", ct);
        _ = noBotResult.Should().BeNull();
    }

    #endregion ResourceQuotasAndPluginSdkBridges

    #region Test Doubles

    /// <summary>
    /// Minimal <see cref="IChatPlatform"/> test double with configurable <see cref="PlatformCapabilities"/>.
    /// </summary>
    private sealed class StubChatPlatform(string platformId, PlatformCapabilities capabilities) : IChatPlatform
    {
        /// <summary>
        /// Lock guarding waiters and message delivery signals.
        /// </summary>
        private readonly Lock _lock = new();

        /// <summary>
        /// Pending waiters triggered when message count reaches a threshold.
        /// </summary>
        private readonly List<(int Count, TaskCompletionSource Signal)> _waiters = [];

        /// <summary>
        /// Recorded outbound messages.
        /// </summary>
        private readonly ConcurrentQueue<(Guid WorkspaceId, string ChannelId, string Message)> _sentMessages = new();

        /// <inheritdoc/>
        public string PlatformId { get; } = platformId;

        /// <inheritdoc/>
        public string DisplayName => this.PlatformId;

        /// <inheritdoc/>
        public PlatformCapabilities Capabilities { get; } = capabilities;

        /// <inheritdoc/>
        public int MaxMessageLength => 500;

        /// <inheritdoc/>
        public bool SupportsDuplicateMessagesAsNonModerator => true;

        /// <summary>
        /// Gets the recorded messages sent to this platform.
        /// </summary>
        public IReadOnlyList<(Guid WorkspaceId, string ChannelId, string Message)> SentMessages => [.. this._sentMessages];

        /// <summary>
        /// Returns a <see cref="TaskCompletionSource"/> completed once <paramref name="count"/> messages are sent.
        /// </summary>
        /// <param name="count">The target sent message count.</param>
        /// <returns>A completion source.</returns>
        public TaskCompletionSource ExpectMessages(int count)
        {
            TaskCompletionSource tcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
            lock (this._lock)
            {
                if (this._sentMessages.Count >= count)
                {
                    _ = tcs.TrySetResult();
                }
                else
                {
                    this._waiters.Add((count, tcs));
                }
            }

            return tcs;
        }

        /// <inheritdoc/>
        public ValueTask ConnectWorkspaceAsync(Guid workspaceId, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc/>
        public ValueTask DisconnectWorkspaceAsync(Guid workspaceId, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc/>
        public ValueTask SendMessageAsync(Guid workspaceId, string channelId, string message, string? replyToMessageId = null, CancellationToken cancellationToken = default)
        {
            this._sentMessages.Enqueue((workspaceId, channelId, message));
            lock (this._lock)
            {
                for (int i = this._waiters.Count - 1; i >= 0; i--)
                {
                    if (this._sentMessages.Count >= this._waiters[i].Count)
                    {
                        _ = this._waiters[i].Signal.TrySetResult();
                        this._waiters.RemoveAt(i);
                    }
                }
            }

            return ValueTask.CompletedTask;
        }
    }

    /// <summary>
    /// Minimal in-memory <see cref="IKeywordRepository"/> test double.
    /// </summary>
    private sealed class InMemoryKeywordRepo : IKeywordRepository
    {
        /// <summary>
        /// Backing store for registered keywords.
        /// </summary>
        private readonly Dictionary<Guid, WorkspaceKeyword> _keywords = [];

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<WorkspaceKeyword>> GetKeywordsAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<WorkspaceKeyword>>([.. this._keywords.Values.Where(k => k.WorkspaceId == workspaceId)]);

        /// <inheritdoc/>
        public ValueTask<WorkspaceKeyword?> GetByIdAsync(Guid workspaceId, Guid keywordId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._keywords.TryGetValue(keywordId, out WorkspaceKeyword? kw) && kw.WorkspaceId == workspaceId ? kw : null);

        /// <inheritdoc/>
        public ValueTask<WorkspaceKeyword> UpsertAsync(WorkspaceKeyword keyword, CancellationToken cancellationToken = default)
        {
            if (keyword.Id == Guid.Empty)
            {
                keyword.Id = Guid.CreateVersion7();
            }

            this._keywords[keyword.Id] = keyword;
            return ValueTask.FromResult(keyword);
        }

        /// <inheritdoc/>
        public ValueTask DeleteAsync(Guid workspaceId, Guid keywordId, CancellationToken cancellationToken = default)
        {
            if (this._keywords.TryGetValue(keywordId, out WorkspaceKeyword? existing) && existing.WorkspaceId == workspaceId)
            {
                _ = this._keywords.Remove(keywordId);
            }

            return ValueTask.CompletedTask;
        }
    }

    /// <summary>
    /// Minimal in-memory <see cref="ITimerRepository"/> test double.
    /// </summary>
    private sealed class InMemoryTimerRepo : ITimerRepository
    {
        /// <summary>
        /// Backing store for registered timers.
        /// </summary>
        private readonly Dictionary<Guid, WorkspaceTimer> _timers = [];

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<WorkspaceTimer>> GetTimersAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<WorkspaceTimer>>([.. this._timers.Values.Where(t => t.WorkspaceId == workspaceId)]);

        /// <inheritdoc/>
        public ValueTask<WorkspaceTimer?> GetByIdAsync(Guid workspaceId, Guid timerId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._timers.TryGetValue(timerId, out WorkspaceTimer? t) && t.WorkspaceId == workspaceId ? t : null);

        /// <inheritdoc/>
        public ValueTask<WorkspaceTimer?> GetByCommandTriggerAsync(Guid workspaceId, string trigger, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<WorkspaceTimer?>(null);

        /// <inheritdoc/>
        public ValueTask<WorkspaceTimer> UpsertAsync(WorkspaceTimer timer, CancellationToken cancellationToken = default)
        {
            if (timer.Id == Guid.Empty)
            {
                timer.Id = Guid.CreateVersion7();
            }

            this._timers[timer.Id] = timer;
            return ValueTask.FromResult(timer);
        }

        /// <inheritdoc/>
        public ValueTask DeleteAsync(Guid workspaceId, Guid timerId, CancellationToken cancellationToken = default)
        {
            _ = this._timers.Remove(timerId);
            return ValueTask.CompletedTask;
        }
    }

    /// <summary>
    /// In-memory <see cref="IPermissionStore"/> recording platform role roster entries.
    /// </summary>
    private sealed class InMemoryRosterStore : IPermissionStore
    {
        /// <summary>
        /// Backing list for platform role roster entries.
        /// </summary>
        private readonly List<WorkspacePlatformRoleRoster> _rosters = [];

        /// <inheritdoc/>
        public ValueTask UpsertRoleRosterAsync(WorkspacePlatformRoleRoster entry, CancellationToken cancellationToken = default)
        {
            _ = this._rosters.RemoveAll(r =>
                r.WorkspaceId == entry.WorkspaceId
                && string.Equals(r.PlatformId, entry.PlatformId, StringComparison.OrdinalIgnoreCase)
                && string.Equals(r.PlatformUserId, entry.PlatformUserId, StringComparison.OrdinalIgnoreCase));
            this._rosters.Add(entry);
            return ValueTask.CompletedTask;
        }

        /// <inheritdoc/>
        public ValueTask<WorkspacePlatformRoleRoster?> GetPlatformRoleRosterAsync(Guid workspaceId, string platformId, string platformUserId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._rosters.FirstOrDefault(r =>
                r.WorkspaceId == workspaceId
                && string.Equals(r.PlatformId, platformId, StringComparison.OrdinalIgnoreCase)
                && string.Equals(r.PlatformUserId, platformUserId, StringComparison.OrdinalIgnoreCase)));

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<WorkspacePlatformRoleRoster>> GetPlatformRoleRosterByPlatformAsync(Guid workspaceId, string platformId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<WorkspacePlatformRoleRoster>>([.. this._rosters.Where(r =>
                r.WorkspaceId == workspaceId
                && string.Equals(r.PlatformId, platformId, StringComparison.OrdinalIgnoreCase))]);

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
        public ValueTask<PermissionGroup> UpsertGroupAsync(PermissionGroup group, CancellationToken cancellationToken = default) => ValueTask.FromResult(group);
        /// <inheritdoc/>
        public ValueTask DeleteGroupAsync(Guid groupId, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
        /// <inheritdoc/>
        public ValueTask SetGrantAsync(Guid groupId, string permissionKey, PermissionState state, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
        /// <inheritdoc/>
        public ValueTask SetGrantsBatchAsync(Guid groupId, IReadOnlyDictionary<string, PermissionState> grants, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
        /// <inheritdoc/>
        public ValueTask<PermissionGroup> SeedDefaultGlobalGroupAsync(IReadOnlyCollection<string>? enabledDangerousFeatureKeys = null, CancellationToken cancellationToken = default) => ValueTask.FromResult(new PermissionGroup());
        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<PermissionGroupMember>> GetGroupMembersAsync(Guid groupId, CancellationToken cancellationToken = default) => ValueTask.FromResult<IReadOnlyList<PermissionGroupMember>>([]);
        /// <inheritdoc/>
        public ValueTask AddGroupMemberAsync(PermissionGroupMember member, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
        /// <inheritdoc/>
        public ValueTask RemoveGroupMemberAsync(Guid groupId, string platformId, string platformUserId, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
        /// <inheritdoc/>
        public ValueTask SetUserOverrideAsync(UserPermissionOverride userOverride, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
        /// <inheritdoc/>
        public ValueTask SeedBuiltInWorkspaceGroupsAsync(Guid workspaceId, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
    }

    /// <summary>
    /// Stub <see cref="IViewerIdentityService"/> returning a fixed profile identifier.
    /// </summary>
    private sealed class StubViewerIdentityService(Guid profileId) : IViewerIdentityService
    {
        /// <inheritdoc/>
        public ValueTask<Guid?> ResolveProfileIdAsync(Guid workspaceId, string platformId, string platformUserId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<Guid?>(profileId);

        /// <inheritdoc/>
        public ValueTask<ViewerIdentityLinkResult> ConnectIdentityAsync(Guid workspaceId, Guid targetProfileId, string platformId, string platformUserId, string? login = null, string? displayName = null, Guid? actorUserId = null, string? actorDisplayName = null, AuditSource auditSource = AuditSource.WebUI, CancellationToken cancellationToken = default) =>
            throw new NotImplementedException();

        /// <inheritdoc/>
        public ValueTask<ViewerIdentityUnlinkResult> DisconnectIdentityAsync(Guid workspaceId, Guid viewerProfileId, string platformId, string platformUserId, Guid? actorUserId = null, string? actorDisplayName = null, AuditSource auditSource = AuditSource.WebUI, CancellationToken cancellationToken = default) =>
            throw new NotImplementedException();

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<WorkspaceViewerIdentity>> GetIdentitiesAsync(Guid workspaceId, Guid viewerProfileId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<WorkspaceViewerIdentity>>([]);
    }

    /// <summary>
    /// Stub <see cref="IViewerQueueService"/> supporting primary active join and leave flows.
    /// </summary>
    private sealed class StubViewerQueueService : IViewerQueueService
    {
        /// <summary>
        /// Active primary queue returned by <see cref="GetPrimaryActiveAsync"/>.
        /// </summary>
        private readonly WorkspaceViewerQueue _queue = new() { Id = Guid.CreateVersion7(), Title = "Main Queue", Status = EngagementInstanceStatus.Open };

        /// <inheritdoc/>
        public ValueTask<WorkspaceViewerQueue?> GetPrimaryActiveAsync(Guid workspaceId, bool includeEntries = true, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<WorkspaceViewerQueue?>(this._queue);

        /// <inheritdoc/>
        public ValueTask<ViewerQueueJoinResult> JoinAsync(ViewerQueueJoinRequest request, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(new ViewerQueueJoinResult(true, null, null, this._queue));

        /// <inheritdoc/>
        public ValueTask<ViewerQueueLeaveResult> LeaveAsync(Guid workspaceId, Guid queueId, string platformId, string platformUserId, Guid? viewerProfileId = null, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(new ViewerQueueLeaveResult(true, null, null, false, 0));

        /// <inheritdoc/>
        public ValueTask<WorkspaceViewerQueue?> GetByIdAsync(Guid workspaceId, Guid queueId, bool includeEntries = true, CancellationToken cancellationToken = default) => ValueTask.FromResult<WorkspaceViewerQueue?>(null);
        /// <inheritdoc/>
        public ValueTask<WorkspaceViewerQueue?> GetBySlugAsync(Guid workspaceId, string slug, bool includeEntries = true, CancellationToken cancellationToken = default) => ValueTask.FromResult<WorkspaceViewerQueue?>(null);
        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<WorkspaceViewerQueue>> ListByWorkspaceAsync(Guid workspaceId, bool includeClosed = true, bool includeEntries = true, CancellationToken cancellationToken = default) => ValueTask.FromResult<IReadOnlyList<WorkspaceViewerQueue>>([]);
        /// <inheritdoc/>
        public ValueTask<WorkspaceViewerQueue> CreateDraftAsync(ViewerQueueDraft draft, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        /// <inheritdoc/>
        public ValueTask<WorkspaceViewerQueue> UpdateAsync(Guid workspaceId, Guid queueId, ViewerQueueDraft update, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        /// <inheritdoc/>
        public ValueTask<WorkspaceViewerQueue> OpenAsync(Guid workspaceId, Guid queueId, bool? setAsPrimary = null, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        /// <inheritdoc/>
        public ValueTask<WorkspaceViewerQueue> LockAsync(Guid workspaceId, Guid queueId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        /// <inheritdoc/>
        public ValueTask<WorkspaceViewerQueue> UnlockAsync(Guid workspaceId, Guid queueId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        /// <inheritdoc/>
        public ValueTask<WorkspaceViewerQueue> CloseAsync(Guid workspaceId, Guid queueId, bool? refundWaiting = null, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        /// <inheritdoc/>
        public ValueTask<WorkspaceViewerQueue> SetPrimaryAsync(Guid workspaceId, Guid queueId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        /// <inheritdoc/>
        public ValueTask<ViewerQueueDraft> BuildCloneDraftAsync(Guid workspaceId, Guid sourceQueueId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        /// <inheritdoc/>
        public ValueTask<ViewerQueuePickResult> PickNextAsync(Guid workspaceId, Guid queueId, int count = 1, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        /// <inheritdoc/>
        public ValueTask<ViewerQueueClearResult> ClearAsync(Guid workspaceId, Guid queueId, bool? refundWaiting = null, CancellationToken cancellationToken = default) => throw new NotImplementedException();
    }

    /// <summary>
    /// Stub <see cref="IRaffleService"/> supporting primary active raffle entry.
    /// </summary>
    private sealed class StubRaffleService : IRaffleService
    {
        /// <summary>
        /// Active primary raffle returned by <see cref="GetPrimaryActiveAsync"/>.
        /// </summary>
        private readonly WorkspaceRaffle _raffle = new() { Id = Guid.CreateVersion7(), Title = "Main Raffle", Status = EngagementInstanceStatus.Open };

        /// <inheritdoc/>
        public ValueTask<WorkspaceRaffle?> GetPrimaryActiveAsync(Guid workspaceId, bool includeDetails = true, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<WorkspaceRaffle?>(this._raffle);

        /// <inheritdoc/>
        public ValueTask<RaffleEnterResult> EnterAsync(RaffleEnterRequest request, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(new RaffleEnterResult(true, null, null, this._raffle, request.RequestedEntries));

        /// <inheritdoc/>
        public ValueTask<WorkspaceRaffle?> GetByIdAsync(Guid workspaceId, Guid raffleId, bool includeDetails = true, CancellationToken cancellationToken = default) => ValueTask.FromResult<WorkspaceRaffle?>(null);
        /// <inheritdoc/>
        public ValueTask<WorkspaceRaffle?> GetBySlugAsync(Guid workspaceId, string slug, bool includeDetails = true, CancellationToken cancellationToken = default) => ValueTask.FromResult<WorkspaceRaffle?>(null);
        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<WorkspaceRaffle>> ListByWorkspaceAsync(Guid workspaceId, bool includeClosed = true, bool includeDetails = true, CancellationToken cancellationToken = default) => ValueTask.FromResult<IReadOnlyList<WorkspaceRaffle>>([]);
        /// <inheritdoc/>
        public ValueTask<WorkspaceRaffle> CreateDraftAsync(RaffleDraft draft, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        /// <inheritdoc/>
        public ValueTask<WorkspaceRaffle> UpdateAsync(Guid workspaceId, Guid raffleId, RaffleDraft update, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        /// <inheritdoc/>
        public ValueTask<WorkspaceRaffle> OpenAsync(Guid workspaceId, Guid raffleId, bool? setAsPrimary = null, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        /// <inheritdoc/>
        public ValueTask<WorkspaceRaffle> LockAsync(Guid workspaceId, Guid raffleId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        /// <inheritdoc/>
        public ValueTask<WorkspaceRaffle> UnlockAsync(Guid workspaceId, Guid raffleId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        /// <inheritdoc/>
        public ValueTask<WorkspaceRaffle> CloseAsync(Guid workspaceId, Guid raffleId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        /// <inheritdoc/>
        public ValueTask<RaffleCancelResult> CancelAndClearAsync(Guid workspaceId, Guid raffleId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        /// <inheritdoc/>
        public ValueTask<WorkspaceRaffle> SetPrimaryAsync(Guid workspaceId, Guid raffleId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        /// <inheritdoc/>
        public ValueTask<bool> DeleteAsync(Guid workspaceId, Guid raffleId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        /// <inheritdoc/>
        public ValueTask<RaffleDraft> BuildCloneDraftAsync(Guid workspaceId, Guid sourceRaffleId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        /// <inheritdoc/>
        public ValueTask<RaffleDrawResult> DrawWinnerAsync(Guid workspaceId, Guid raffleId, bool isReroll = false, CancellationToken cancellationToken = default) => throw new NotImplementedException();
    }

    /// <summary>
    /// Stub <see cref="IPollService"/> supporting primary active poll vote casting.
    /// </summary>
    private sealed class StubPollService : IPollService
    {
        /// <summary>
        /// Active primary poll returned by <see cref="GetPrimaryActiveAsync"/>.
        /// </summary>
        private readonly WorkspacePoll _poll = new() { Id = Guid.CreateVersion7(), Title = "Main Poll", Status = EngagementInstanceStatus.Open };

        /// <inheritdoc/>
        public ValueTask<WorkspacePoll?> GetPrimaryActiveAsync(Guid workspaceId, bool includeDetails = true, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<WorkspacePoll?>(this._poll);

        /// <inheritdoc/>
        public ValueTask<PollVoteResult> CastVoteByOptionIdsAsync(PollVoteByOptionIdsRequest request, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(new PollVoteResult(true, null, this._poll, [], false));

        /// <inheritdoc/>
        public ValueTask<PollVoteResult> CastVoteFromInputAsync(PollVoteFromInputRequest request, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(new PollVoteResult(true, null, this._poll, [], false));

        /// <inheritdoc/>
        public ValueTask<WorkspacePoll?> GetByIdAsync(Guid workspaceId, Guid pollId, bool includeDetails = true, CancellationToken cancellationToken = default) => ValueTask.FromResult<WorkspacePoll?>(null);
        /// <inheritdoc/>
        public ValueTask<WorkspacePoll?> GetBySlugAsync(Guid workspaceId, string slug, bool includeDetails = true, CancellationToken cancellationToken = default) => ValueTask.FromResult<WorkspacePoll?>(null);
        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<WorkspacePoll>> ListByWorkspaceAsync(Guid workspaceId, bool includeClosed = true, bool includeDetails = true, CancellationToken cancellationToken = default) => ValueTask.FromResult<IReadOnlyList<WorkspacePoll>>([]);
        /// <inheritdoc/>
        public ValueTask<WorkspacePoll> CreateDraftAsync(PollDraft draft, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        /// <inheritdoc/>
        public ValueTask<WorkspacePoll> UpdateAsync(Guid workspaceId, Guid pollId, PollDraft update, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        /// <inheritdoc/>
        public ValueTask<WorkspacePoll> OpenAsync(Guid workspaceId, Guid pollId, bool? setAsPrimary = null, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        /// <inheritdoc/>
        public ValueTask<WorkspacePoll> LockAsync(Guid workspaceId, Guid pollId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        /// <inheritdoc/>
        public ValueTask<WorkspacePoll> UnlockAsync(Guid workspaceId, Guid pollId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        /// <inheritdoc/>
        public ValueTask<WorkspacePoll> CloseAsync(Guid workspaceId, Guid pollId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        /// <inheritdoc/>
        public ValueTask<WorkspacePoll> SetPrimaryAsync(Guid workspaceId, Guid pollId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        /// <inheritdoc/>
        public ValueTask<WorkspacePoll> ResetVotesAsync(Guid workspaceId, Guid pollId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        /// <inheritdoc/>
        public ValueTask<bool> DeleteAsync(Guid workspaceId, Guid pollId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        /// <inheritdoc/>
        public ValueTask<PollDraft> BuildCloneDraftAsync(Guid workspaceId, Guid sourcePollId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        /// <inheritdoc/>
        public ValueTask<PollResultsSnapshot?> GetPollResultsAsync(Guid workspaceId, Guid pollId, bool includeHiddenResults = false, Guid? viewerProfileId = null, string? platformId = null, string? platformUserId = null, CancellationToken cancellationToken = default) => ValueTask.FromResult<PollResultsSnapshot?>(null);
    }

    /// <summary>
    /// Stub <see cref="ILoyaltyStoreService"/> supporting store item redemption.
    /// </summary>
    private sealed class StubLoyaltyStoreService : ILoyaltyStoreService
    {
        /// <inheritdoc/>
        public ValueTask<LoyaltyRedemptionResult> RedeemAsync(LoyaltyRedemptionRequest request, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(new LoyaltyRedemptionResult(true, LoyaltyRedemptionOutcome.Fulfilled, null, null, 0, null, false, null, "Redeemed ok"));

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<WorkspaceLoyaltyStoreItem>> GetItemsAsync(Guid workspaceId, bool enabledOnly = false, CancellationToken cancellationToken = default) => ValueTask.FromResult<IReadOnlyList<WorkspaceLoyaltyStoreItem>>([]);
        /// <inheritdoc/>
        public ValueTask<WorkspaceLoyaltyStoreItem?> GetItemByIdAsync(Guid workspaceId, Guid itemId, CancellationToken cancellationToken = default) => ValueTask.FromResult<WorkspaceLoyaltyStoreItem?>(null);
        /// <inheritdoc/>
        public ValueTask<WorkspaceLoyaltyStoreItem?> GetItemBySlugAsync(Guid workspaceId, string slug, CancellationToken cancellationToken = default) => ValueTask.FromResult<WorkspaceLoyaltyStoreItem?>(null);
        /// <inheritdoc/>
        public ValueTask<WorkspaceLoyaltyStoreItem> SaveItemAsync(WorkspaceLoyaltyStoreItem item, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        /// <inheritdoc/>
        public ValueTask DeleteItemAsync(Guid workspaceId, Guid itemId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<WorkspaceLoyaltyRedemption>> GetRedemptionsAsync(Guid workspaceId, LoyaltyRedemptionStatus? status = null, int limit = 100, CancellationToken cancellationToken = default) => ValueTask.FromResult<IReadOnlyList<WorkspaceLoyaltyRedemption>>([]);
        /// <inheritdoc/>
        public ValueTask<WorkspaceLoyaltyRedemption?> GetRedemptionByIdAsync(Guid workspaceId, Guid redemptionId, CancellationToken cancellationToken = default) => ValueTask.FromResult<WorkspaceLoyaltyRedemption?>(null);
        /// <inheritdoc/>
        public ValueTask<LoyaltyRefundResult> RefundRedemptionAsync(Guid workspaceId, Guid redemptionId, Guid? moderatedByPanelUserId = null, string? reason = null, CancellationToken cancellationToken = default) => throw new NotImplementedException();
    }

    /// <summary>
    /// Stub <see cref="IModerationService"/> flagging messages containing <c>BLOCK_ME</c>.
    /// </summary>
    private sealed class StubModerationService : IModerationService
    {
        /// <inheritdoc/>
        public ValueTask<ModerationResult> EvaluateAndEnforceMessageAsync(IChatMessage message, string? currentGame = null, string? currentTitle = null, bool isSuspiciousUser = false, CancellationToken cancellationToken = default) =>
            message.RawText.Contains("BLOCK_ME", StringComparison.Ordinal)
                ? ValueTask.FromResult(new ModerationResult
                {
                    IsAllowed = false,
                    Reason = "Blocked word matched",
                    RecommendedAction = ModerationActionType.DeleteOnly,
                    FilterCategory = ModerationFilterCategory.BannedPhrases,
                    MatchedRuleName = "Rule1",
                })
                : ValueTask.FromResult(new ModerationResult { IsAllowed = true });

        /// <inheritdoc/>
        public ValueTask<ModerationSimulationResult> SimulateAsync(Guid workspaceId, string sampleText, string? currentGame = null, string? currentTitle = null, bool isFirstMessage = false, int? accountAgeDays = null, bool isSuspiciousUser = false, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        /// <inheritdoc/>
        public ValueTask<AlertPayloadModerationResult> EvaluateAlertPayloadAsync(Guid workspaceId, string? actorDisplayName, string? viewerMessageText, string eventCategory, string? currentGame = null, string? currentTitle = null, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        /// <inheritdoc/>
        public ValueTask<int> ResetUserStrikesAsync(Guid workspaceId, string platformId, string platformUserId, ModerationFilterCategory? category = null, string? forgivenByUserId = null, CancellationToken cancellationToken = default) => ValueTask.FromResult(0);
        /// <inheritdoc/>
        public FilterValidationResult ValidateFilterRule(ModerationFilterRule rule) => throw new NotImplementedException();
        /// <inheritdoc/>
        public void InvalidateWorkspaceCache(Guid workspaceId)
        {
        }
    }

    /// <summary>
    /// In-memory <see cref="IPlatformCredentialStore"/> for Discord bot resolution tests.
    /// </summary>
    private sealed class InMemoryCredentialStore : IPlatformCredentialStore
    {
        /// <summary>
        /// Backing dictionary of stored platform credentials.
        /// </summary>
        private readonly Dictionary<(Guid? WorkspaceId, string PlatformId, TokenRole Role), (CredentialStatus Status, PlatformTokenPayload Payload)> _tokens = [];

        /// <inheritdoc/>
        public ValueTask<(bool Found, CredentialStatus Status, PlatformTokenPayload? Payload)> TryGetTokenAsync(Guid? workspaceId, string platformId, TokenRole tokenRole, CancellationToken cancellationToken = default) =>
            this._tokens.TryGetValue((workspaceId, platformId, tokenRole), out (CredentialStatus Status, PlatformTokenPayload Payload) entry)
                ? ValueTask.FromResult<(bool, CredentialStatus, PlatformTokenPayload?)>((true, entry.Status, entry.Payload))
                : ValueTask.FromResult<(bool, CredentialStatus, PlatformTokenPayload?)>((false, default, null));

        /// <inheritdoc/>
        public ValueTask<PlatformCredential> SaveTokenAsync(Guid? workspaceId, string platformId, TokenRole tokenRole, PlatformTokenPayload payload, CredentialStatus status = CredentialStatus.Active, CancellationToken cancellationToken = default)
        {
            this._tokens[(workspaceId, platformId, tokenRole)] = (status, payload);
            return ValueTask.FromResult(new PlatformCredential
            {
                Id = Guid.CreateVersion7(),
                WorkspaceId = workspaceId,
                PlatformId = platformId,
                TokenRole = tokenRole,
                Status = status,
            });
        }

        /// <inheritdoc/>
        public ValueTask<bool> DeleteTokenAsync(Guid? workspaceId, string platformId, TokenRole tokenRole, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._tokens.Remove((workspaceId, platformId, tokenRole)));

        /// <inheritdoc/>
        public ValueTask<PlatformCredential?> GetCredentialRecordAsync(Guid? workspaceId, string platformId, TokenRole tokenRole, CancellationToken cancellationToken = default) => ValueTask.FromResult<PlatformCredential?>(null);
        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<PlatformCredential>> GetCredentialsForWorkspaceAsync(Guid? workspaceId, CancellationToken cancellationToken = default) => ValueTask.FromResult<IReadOnlyList<PlatformCredential>>([]);
        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<PlatformCredential>> GetAllCredentialsAsync(CancellationToken cancellationToken = default) => ValueTask.FromResult<IReadOnlyList<PlatformCredential>>([]);
        /// <inheritdoc/>
        public ValueTask<bool> UpdateStatusAsync(Guid? workspaceId, string platformId, TokenRole tokenRole, CredentialStatus status, CancellationToken cancellationToken = default) => ValueTask.FromResult(false);
    }

    /// <summary>
    /// Stub <see cref="IOAuthClientConfigResolver"/> recording the resolved OAuth flow parameter.
    /// </summary>
    private sealed class StubOAuthConfigResolver : IOAuthClientConfigResolver
    {
        /// <summary>
        /// Gets the last flow string passed to <see cref="ResolveAsync"/>.
        /// </summary>
        public string? LastFlow { get; private set; }

        /// <inheritdoc/>
        public ValueTask<ResolvedOAuthClientConfig?> ResolveAsync(string platformId, Guid? workspaceId = null, PlatformUserIdentity? actor = null, string? flow = null, CancellationToken cancellationToken = default)
        {
            this.LastFlow = flow;
            return ValueTask.FromResult<ResolvedOAuthClientConfig?>(null);
        }
    }

    /// <summary>
    /// Stub <see cref="IBotCredentialResolver"/> returning <see cref="NextResult"/>.
    /// </summary>
    private sealed class StubBotCredentialResolver(BotCredentialResolutionResult initial) : IBotCredentialResolver
    {
        /// <summary>
        /// Gets or sets the next result returned by <see cref="ResolveAsync"/>.
        /// </summary>
        public BotCredentialResolutionResult NextResult { get; set; } = initial;

        /// <inheritdoc/>
        public ValueTask<BotCredentialResolutionResult> ResolveAsync(Guid workspaceId, string platformId, PlatformUserIdentity? actor = null, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this.NextResult);
    }

    #endregion Test Doubles
}
