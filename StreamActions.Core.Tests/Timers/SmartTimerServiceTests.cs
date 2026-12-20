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
using StreamActions.Core.Commands;
using StreamActions.Core.Engagement;
using StreamActions.Core.Entities.Features;
using StreamActions.Core.Entities.Workspaces;
using StreamActions.Core.Events;
using StreamActions.Core.Templates;
using StreamActions.Core.Tests.Commands;
using StreamActions.Core.Timers;
using Xunit;

namespace StreamActions.Core.Tests.Timers;

/// <summary>
/// Unit tests for <see cref="SmartTimerService"/> and <see cref="SmartTimerHostedService"/>.
/// </summary>
public sealed class SmartTimerServiceTests
{
    #region EvaluateWorkspaceTimersAsync

    [Fact]
    [Trait("Member", "EvaluateWorkspaceTimersAsync")]
    public async Task EvaluateWorkspaceTimersAsyncRequiresBothIntervalAndMinChatLinesAndRotatesSequentially()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        FakeTimeProvider fakeTime = new(new DateTimeOffset(2026, 6, 1, 12, 0, 0, TimeSpan.Zero));
        InMemoryTimerRepository timerRepo = new();
        CommandTestHarness.InMemoryWorkspaceStore workspaceStore = new();
        using StreamSessionTracker tracker = new(fakeTime);
        CommandTestHarness.RecordingOutboundChatDispatcher outbound = new();
        TagRegistry tagRegistry = CoreTagRegistryFactory.CreateDefaultRegistry();

        Guid workspaceId = SeedWorkspace(workspaceStore, fakeTime);
        tracker.OnStreamOnline(workspaceId, "twitch", "s1", "Minecraft", "Building");

        Guid id1 = Guid.Parse("00000000-0000-0000-0000-000000000001");
        Guid id2 = Guid.Parse("00000000-0000-0000-0000-000000000002");

        _ = await timerRepo.UpsertAsync(
            new WorkspaceTimer
            {
                Id = id2,
                WorkspaceId = workspaceId,
                PoolName = "promo",
                SelectionMode = TimerSelectionMode.Sequential,
                IntervalSeconds = 60,
                MinChatLinesThreshold = 3,
                StreamStatusRequirement = StreamStatusRequirement.OnlineOnly,
                RoutineJson = "{\"steps\":[{\"$type\":\"chat.send\",\"message\":\"Second: {upper \\\"minecraft\\\"}\"}]}",
                IsEnabled = true,
            },
            ct);
        _ = await timerRepo.UpsertAsync(
            new WorkspaceTimer
            {
                Id = id1,
                WorkspaceId = workspaceId,
                PoolName = "promo",
                SelectionMode = TimerSelectionMode.Sequential,
                IntervalSeconds = 60,
                MinChatLinesThreshold = 3,
                StreamStatusRequirement = StreamStatusRequirement.OnlineOnly,
                RoutineJson = "{\"steps\":[{\"$type\":\"chat.send\",\"message\":\"First: {upper \\\"minecraft\\\"}\"}]}",
                IsEnabled = true,
            },
            ct);

        SmartTimerService service = new(
            tagRegistry,
            timerRepo,
            workspaceStore,
            tracker,
            outbound,
            fakeTime);

        // Chat lines met without interval elapsed -> does not fire.
        service.RecordChatLine(workspaceId);
        service.RecordChatLine(workspaceId);
        service.RecordChatLine(workspaceId);
        _ = (await service.EvaluateWorkspaceTimersAsync(workspaceId, ct)).Should().Be(0);

        // Interval elapsed without enough chat lines -> reset lines? No, still 3 lines, so let's verify at 30s (not enough time).
        fakeTime.Advance(TimeSpan.FromSeconds(30));
        _ = (await service.EvaluateWorkspaceTimersAsync(workspaceId, ct)).Should().Be(0);

        // Advance past 60s -> fires id1 first.
        fakeTime.Advance(TimeSpan.FromSeconds(30));
        _ = (await service.EvaluateWorkspaceTimersAsync(workspaceId, ct)).Should().Be(1);
        _ = outbound.Messages.Should().ContainSingle(static m => m.Message == "First: MINECRAFT" && m.Priority == OutboundChatPriority.Timer);

        // Advance another 60s with only 2 chat lines -> does not fire because MinChatLinesThreshold = 3.
        service.RecordChatLine(workspaceId);
        service.RecordChatLine(workspaceId);
        fakeTime.Advance(TimeSpan.FromSeconds(60));
        _ = (await service.EvaluateWorkspaceTimersAsync(workspaceId, ct)).Should().Be(0);

        // 3rd chat line -> fires id2 next in sequential order.
        service.RecordChatLine(workspaceId);
        _ = (await service.EvaluateWorkspaceTimersAsync(workspaceId, ct)).Should().Be(1);
        _ = outbound.Messages.Last().Message.Should().Be("Second: MINECRAFT");

        // Next cycle wraps back to id1.
        service.RecordChatLine(workspaceId);
        service.RecordChatLine(workspaceId);
        service.RecordChatLine(workspaceId);
        fakeTime.Advance(TimeSpan.FromSeconds(60));
        _ = (await service.EvaluateWorkspaceTimersAsync(workspaceId, ct)).Should().Be(1);
        _ = outbound.Messages.Last().Message.Should().Be("First: MINECRAFT");
    }

    [Fact]
    [Trait("Member", "EvaluateWorkspaceTimersAsync")]
    public async Task EvaluateWorkspaceTimersAsyncRandomShuffleDrawsEveryEligibleTimerOncePerBagCycleAndHonorsStreamGameAndSimulcast()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        FakeTimeProvider fakeTime = new(new DateTimeOffset(2026, 6, 1, 12, 0, 0, TimeSpan.Zero));
        InMemoryTimerRepository timerRepo = new();
        CommandTestHarness.InMemoryWorkspaceStore workspaceStore = new();
        using StreamSessionTracker tracker = new(fakeTime);
        CommandTestHarness.RecordingOutboundChatDispatcher outbound = new();
        TagRegistry tagRegistry = CoreTagRegistryFactory.CreateDefaultRegistry();

        Guid workspaceId = SeedWorkspace(workspaceStore, fakeTime);
        tracker.OnStreamOnline(workspaceId, "twitch", "s1", "Valorant", "Ranked");

        _ = await timerRepo.UpsertAsync(
            new WorkspaceTimer
            {
                Id = Guid.Parse("00000000-0000-0000-0000-000000000011"),
                WorkspaceId = workspaceId,
                PoolName = "tips",
                SelectionMode = TimerSelectionMode.RandomShuffle,
                IntervalSeconds = 10,
                MinChatLinesThreshold = 0,
                StreamStatusRequirement = StreamStatusRequirement.OnlineOnly,
                GameRestriction = "Valorant",
                RoutineJson = "{\"targetScope\":\"AllActiveStreamPlatforms\",\"steps\":[{\"$type\":\"chat.send\",\"message\":\"Tip A\"}]}",
                IsEnabled = true,
            },
            ct);

        _ = await timerRepo.UpsertAsync(
            new WorkspaceTimer
            {
                Id = Guid.Parse("00000000-0000-0000-0000-000000000012"),
                WorkspaceId = workspaceId,
                PoolName = "tips",
                SelectionMode = TimerSelectionMode.RandomShuffle,
                IntervalSeconds = 10,
                MinChatLinesThreshold = 0,
                StreamStatusRequirement = StreamStatusRequirement.OnlineOnly,
                GameRestriction = "Valorant",
                RoutineJson = "{\"simulcast\":true,\"steps\":[{\"$type\":\"chat.send\",\"message\":\"Tip B\"}]}",
                IsEnabled = true,
            },
            ct);

        _ = await timerRepo.UpsertAsync(
            new WorkspaceTimer
            {
                Id = Guid.Parse("00000000-0000-0000-0000-000000000013"),
                WorkspaceId = workspaceId,
                PoolName = "tips",
                SelectionMode = TimerSelectionMode.RandomShuffle,
                IntervalSeconds = 10,
                MinChatLinesThreshold = 0,
                StreamStatusRequirement = StreamStatusRequirement.OnlineOnly,
                GameRestriction = "Valorant",
                RoutineJson = "{\"steps\":[{\"$type\":\"chat.send\",\"message\":\"Tip C\"}]}",
                IsEnabled = true,
            },
            ct);

        _ = await timerRepo.UpsertAsync(
            new WorkspaceTimer
            {
                Id = Guid.Parse("00000000-0000-0000-0000-000000000014"),
                WorkspaceId = workspaceId,
                PoolName = "offline-only",
                SelectionMode = TimerSelectionMode.Sequential,
                IntervalSeconds = 10,
                MinChatLinesThreshold = 0,
                StreamStatusRequirement = StreamStatusRequirement.OfflineOnly,
                RoutineJson = "{\"steps\":[{\"$type\":\"chat.send\",\"message\":\"Offline Notice\"}]}",
                IsEnabled = true,
            },
            ct);

        _ = await timerRepo.UpsertAsync(
            new WorkspaceTimer
            {
                Id = Guid.Parse("00000000-0000-0000-0000-000000000015"),
                WorkspaceId = workspaceId,
                PoolName = "other-game",
                SelectionMode = TimerSelectionMode.Sequential,
                IntervalSeconds = 10,
                MinChatLinesThreshold = 0,
                StreamStatusRequirement = StreamStatusRequirement.Both,
                GameRestriction = "Chess",
                RoutineJson = "{\"steps\":[{\"$type\":\"chat.send\",\"message\":\"Chess Notice\"}]}",
                IsEnabled = true,
            },
            ct);

        SmartTimerService service = new(
            tagRegistry,
            timerRepo,
            workspaceStore,
            tracker,
            outbound,
            fakeTime);

        for (int i = 0; i < 3; i++)
        {
            fakeTime.Advance(TimeSpan.FromSeconds(10));
            _ = (await service.EvaluateWorkspaceTimersAsync(workspaceId, ct)).Should().Be(1);
        }

        // All 3 tips in the shuffle bag must have appeared exactly once in the first 3 fires.
        _ = outbound.Messages.Select(static m => m.Message).Should().BeEquivalentTo(["Tip A", "Tip B", "Tip C"]);
        _ = outbound.Messages.Where(static m => m.Message is "Tip A" or "Tip B").Should().AllSatisfy(
            static m => m.TargetScope.Should().Be(OutboundTargetScope.AllActiveStreamPlatforms));
        _ = outbound.Messages.Single(static m => m.Message == "Tip C").TargetScope.Should().Be(OutboundTargetScope.OriginPlatform);

        // Next 3 fires also cover all 3 tips without immediate back-to-back repeats across the bag boundary.
        string lastOfCycle1 = outbound.Messages[2].Message;
        for (int i = 0; i < 3; i++)
        {
            fakeTime.Advance(TimeSpan.FromSeconds(10));
            _ = (await service.EvaluateWorkspaceTimersAsync(workspaceId, ct)).Should().Be(1);
        }

        _ = outbound.Messages[3].Message.Should().NotBe(lastOfCycle1);
        _ = outbound.Messages.Skip(3).Take(3).Select(static m => m.Message).Should().BeEquivalentTo(["Tip A", "Tip B", "Tip C"]);

        // Switch stream offline -> offline-only pool now fires while online-only tips pool stops firing.
        tracker.OnStreamOffline(workspaceId, "twitch");
        fakeTime.Advance(TimeSpan.FromSeconds(10));
        _ = (await service.EvaluateWorkspaceTimersAsync(workspaceId, ct)).Should().Be(1);
        _ = outbound.Messages.Last().Message.Should().Be("Offline Notice");
    }

    #endregion

    #region MarkTimerSentFromCommandAsync

    [Fact]
    [Trait("Member", "MarkTimerSentFromCommandAsync")]
    public async Task MarkTimerSentFromCommandAsyncSequentialAdvancesOnlyNextCandidateAndPreservesIntervalAndChatThresholds()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        FakeTimeProvider fakeTime = new(new DateTimeOffset(2026, 6, 1, 12, 0, 0, TimeSpan.Zero));
        InMemoryTimerRepository timerRepo = new();
        CommandTestHarness.InMemoryWorkspaceStore workspaceStore = new();
        using StreamSessionTracker tracker = new(fakeTime);
        CommandTestHarness.RecordingOutboundChatDispatcher outbound = new();
        TagRegistry tagRegistry = CoreTagRegistryFactory.CreateDefaultRegistry();

        Guid workspaceId = SeedWorkspace(workspaceStore, fakeTime);
        tracker.OnStreamOnline(workspaceId, "twitch", "s1", "Minecraft", "Building");

        Guid idA = Guid.Parse("00000000-0000-0000-0000-000000000001");
        Guid idB = Guid.Parse("00000000-0000-0000-0000-000000000002");
        Guid idC = Guid.Parse("00000000-0000-0000-0000-000000000003");

        foreach ((Guid id, string msg, string trigger) in new[]
        {
            (idA, "Msg A", "msga"),
            (idB, "Msg B", "msgb"),
            (idC, "Msg C", "msgc"),
        })
        {
            _ = await timerRepo.UpsertAsync(
                new WorkspaceTimer
                {
                    Id = id,
                    WorkspaceId = workspaceId,
                    PoolName = "promo",
                    SelectionMode = TimerSelectionMode.Sequential,
                    IntervalSeconds = 60,
                    MinChatLinesThreshold = 3,
                    StreamStatusRequirement = StreamStatusRequirement.OnlineOnly,
                    RoutineJson = $"{{\"steps\":[{{\"$type\":\"chat.send\",\"message\":\"{msg}\"}}]}}",
                    IsEnabled = true,
                    CommandTrigger = trigger,
                },
                ct);
        }

        SmartTimerService service = new(tagRegistry, timerRepo, workspaceStore, tracker, outbound, fakeTime);

        // Fire A via scheduled evaluation at t=60s with 3 chat lines -> LastFiredTimerId becomes A.
        service.RecordChatLine(workspaceId);
        service.RecordChatLine(workspaceId);
        service.RecordChatLine(workspaceId);
        fakeTime.Advance(TimeSpan.FromSeconds(60));
        _ = (await service.EvaluateWorkspaceTimersAsync(workspaceId, ct)).Should().Be(1);
        _ = outbound.Messages.Last().Message.Should().Be("Msg A");

        // Advance 40s (20s remaining) and record 2 chat lines (1 remaining).
        fakeTime.Advance(TimeSpan.FromSeconds(40));
        service.RecordChatLine(workspaceId);
        service.RecordChatLine(workspaceId);

        // Viewer runs !msgc (not next in line) -> must NOT change LastFiredTimerId.
        await service.MarkTimerSentFromCommandAsync(workspaceId, idC, ct);

        // Viewer runs !msgb (next candidate after A) -> advances LastFiredTimerId to B without resetting interval/lines.
        await service.MarkTimerSentFromCommandAsync(workspaceId, idB, ct);

        // Still needs remaining 20s and 1 more chat line (proves thresholds were NOT reset!).
        _ = (await service.EvaluateWorkspaceTimersAsync(workspaceId, ct)).Should().Be(0);
        fakeTime.Advance(TimeSpan.FromSeconds(20));
        _ = (await service.EvaluateWorkspaceTimersAsync(workspaceId, ct)).Should().Be(0);
        service.RecordChatLine(workspaceId);

        // Now due -> fires C (skipping B because B was marked sent!).
        _ = (await service.EvaluateWorkspaceTimersAsync(workspaceId, ct)).Should().Be(1);
        _ = outbound.Messages.Last().Message.Should().Be("Msg C");
    }

    [Fact]
    [Trait("Member", "MarkTimerSentFromCommandAsync")]
    public async Task MarkTimerSentFromCommandAsyncRandomShuffleRemovesFromBagWithoutResettingThresholds()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        FakeTimeProvider fakeTime = new(new DateTimeOffset(2026, 6, 1, 12, 0, 0, TimeSpan.Zero));
        InMemoryTimerRepository timerRepo = new();
        CommandTestHarness.InMemoryWorkspaceStore workspaceStore = new();
        using StreamSessionTracker tracker = new(fakeTime);
        CommandTestHarness.RecordingOutboundChatDispatcher outbound = new();
        TagRegistry tagRegistry = CoreTagRegistryFactory.CreateDefaultRegistry();

        Guid workspaceId = SeedWorkspace(workspaceStore, fakeTime);
        tracker.OnStreamOnline(workspaceId, "twitch", "s1", "Valorant", "Ranked");

        Guid idA = Guid.Parse("00000000-0000-0000-0000-000000000011");
        Guid idB = Guid.Parse("00000000-0000-0000-0000-000000000012");
        Guid idC = Guid.Parse("00000000-0000-0000-0000-000000000013");

        foreach ((Guid id, string msg, string trigger) in new[]
        {
            (idA, "Tip A", "tipa"),
            (idB, "Tip B", "tipb"),
            (idC, "Tip C", "tipc"),
        })
        {
            _ = await timerRepo.UpsertAsync(
                new WorkspaceTimer
                {
                    Id = id,
                    WorkspaceId = workspaceId,
                    PoolName = "tips",
                    SelectionMode = TimerSelectionMode.RandomShuffle,
                    IntervalSeconds = 30,
                    MinChatLinesThreshold = 2,
                    StreamStatusRequirement = StreamStatusRequirement.OnlineOnly,
                    RoutineJson = $"{{\"steps\":[{{\"$type\":\"chat.send\",\"message\":\"{msg}\"}}]}}",
                    IsEnabled = true,
                    CommandTrigger = trigger,
                },
                ct);
        }

        SmartTimerService service = new(tagRegistry, timerRepo, workspaceStore, tracker, outbound, fakeTime);

        // Partially advance interval and chat lines before manual trigger.
        fakeTime.Advance(TimeSpan.FromSeconds(15));
        service.RecordChatLine(workspaceId);

        // Bag is empty -> refills/shuffles and removes Tip B so it won't double-post on the remaining 2 draws.
        await service.MarkTimerSentFromCommandAsync(workspaceId, idB, ct);

        // Thresholds were NOT reset: only 15s and 1 line more needed for next fire.
        fakeTime.Advance(TimeSpan.FromSeconds(15));
        service.RecordChatLine(workspaceId);
        _ = (await service.EvaluateWorkspaceTimersAsync(workspaceId, ct)).Should().Be(1);

        fakeTime.Advance(TimeSpan.FromSeconds(30));
        service.RecordChatLine(workspaceId);
        service.RecordChatLine(workspaceId);
        _ = (await service.EvaluateWorkspaceTimersAsync(workspaceId, ct)).Should().Be(1);

        _ = outbound.Messages.Select(static m => m.Message).Should().BeEquivalentTo(["Tip A", "Tip C"]);
    }

    #endregion

    #region TimerCustomCommandTriggerProvider

    [Fact]
    [Trait("Member", "GetTriggersAsync")]
    public async Task TimerCustomCommandTriggerProviderDetectsCollisionsAndRespectsExcludedEntity()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        InMemoryTimerRepository timerRepo = new();
        Guid workspaceId = Guid.CreateVersion7();
        Guid timerId = Guid.CreateVersion7();

        _ = await timerRepo.UpsertAsync(
            new WorkspaceTimer
            {
                Id = timerId,
                WorkspaceId = workspaceId,
                PoolName = "socials",
                IntervalSeconds = 300,
                RoutineJson = "{\"steps\":[{\"$type\":\"chat.send\",\"message\":\"Join Discord!\"}]}",
                CommandTrigger = "discord",
            },
            ct);

        TimerCustomCommandTriggerProvider provider = new(timerRepo);
        WorkspaceCommandCollisionChecker checker = new(additionalProviders: [provider]);

        CommandCollisionResult collision = await checker.CheckCollisionAsync(workspaceId, "!DISCORD", cancellationToken: ct);
        _ = collision.HasCollision.Should().BeTrue();
        _ = collision.CollisionSource.Should().Be("Timer");
        _ = collision.ConflictingIdentifier.Should().Be("socials");

        CommandCollisionResult selfAllowed = await checker.CheckCollisionAsync(workspaceId, "discord", excludeEntityId: timerId, cancellationToken: ct);
        _ = selfAllowed.HasCollision.Should().BeFalse();
    }

    #endregion

    #region TimerCommandDispatch

    [Fact]
    [Trait("Member", "DispatchAsync")]
    public async Task CommandDispatcherTimerBoundCommandEnforcesTogglePermissionsCooldownsWhispersAndPoolAdvancement()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using CommandTestHarness.DispatcherTestRig rig = CommandTestHarness.CreateRig(seedDefaultPermissions: false);
        InMemoryTimerRepository timerRepo = new();
        SmartTimerService smartTimerService = new(
            rig.TagRegistry,
            timerRepo,
            rig.WorkspaceStore,
            rig.StreamStatusProvider,
            rig.OutboundDispatcher,
            rig.TimeProvider);

        rig.StreamStatusProvider.SetPlatformStatus(CommandTestHarness.DefaultWorkspaceId, "twitch", isLive: true);

        Guid idA = Guid.Parse("00000000-0000-0000-0000-000000000101");
        Guid idB = Guid.Parse("00000000-0000-0000-0000-000000000102");

        // Timer A: scheduled dispatch DISABLED (IsEnabled=false), command ENABLED (IsCommandEnabled=true).
        _ = await timerRepo.UpsertAsync(
            new WorkspaceTimer
            {
                Id = idA,
                WorkspaceId = CommandTestHarness.DefaultWorkspaceId,
                PoolName = "info",
                SelectionMode = TimerSelectionMode.Sequential,
                IntervalSeconds = 60,
                MinChatLinesThreshold = 0,
                StreamStatusRequirement = StreamStatusRequirement.Both,
                RoutineJson = "{\"steps\":[{\"$type\":\"chat.send\",\"message\":\"Hello {sender} from timer A!\"}]}",
                IsEnabled = false,
                CommandTrigger = "timera",
                IsCommandEnabled = true,
                CommandGlobalCooldownSeconds = 10,
                CommandUserCooldownSeconds = 30,
                MarkSentOnCommandTrigger = false,
            },
            ct);

        // Timer B: enabled in pool, MarkSentOnCommandTrigger = true, gated to Moderator via command.timerb.
        _ = await timerRepo.UpsertAsync(
            new WorkspaceTimer
            {
                Id = idB,
                WorkspaceId = CommandTestHarness.DefaultWorkspaceId,
                PoolName = "info",
                SelectionMode = TimerSelectionMode.Sequential,
                IntervalSeconds = 60,
                MinChatLinesThreshold = 0,
                StreamStatusRequirement = StreamStatusRequirement.Both,
                RoutineJson = "{\"steps\":[{\"$type\":\"chat.send\",\"message\":\"Timer B for {sender}!\"}]}",
                IsEnabled = true,
                CommandTrigger = "timerb",
                IsCommandEnabled = true,
                MarkSentOnCommandTrigger = true,
            },
            ct);

        _ = await timerRepo.UpsertAsync(
            new WorkspaceTimer
            {
                Id = Guid.Parse("00000000-0000-0000-0000-000000000103"),
                WorkspaceId = CommandTestHarness.DefaultWorkspaceId,
                PoolName = "info",
                SelectionMode = TimerSelectionMode.Sequential,
                IntervalSeconds = 60,
                MinChatLinesThreshold = 0,
                StreamStatusRequirement = StreamStatusRequirement.Both,
                RoutineJson = "{\"steps\":[{\"$type\":\"chat.send\",\"message\":\"Timer C!\"}]}",
                IsEnabled = true,
                CommandTrigger = "timerc",
                IsCommandEnabled = false,
            },
            ct);

        await rig.PermissionStore.SetGrantAsync(rig.EveryoneGroupId, "command.timera", PermissionState.Allow, ct);
        await rig.PermissionStore.SetGrantAsync(rig.ModeratorGroupId, "command.timerb", PermissionState.Allow, ct);
        await rig.PermissionService.InvalidateWorkspaceAsync(CommandTestHarness.DefaultWorkspaceId, ct);

        using CommandDispatcher dispatcher = new(
            rig.BuiltInRegistry,
            rig.AstCache,
            rig.CooldownTracker,
            rig.TagRegistry,
            rig.PermissionService,
            rig.TimeProvider,
            NullLogger<CommandDispatcher>.Instance,
            rig.CommandRepository,
            rig.CounterStore,
            rig.LoyaltyStore,
            rig.WorkspaceStore,
            rig.KeyValueStore,
            rig.StreamStatusProvider,
            rig.OutboundDispatcher,
            rig.Localizer,
            timerRepository: timerRepo,
            smartTimerService: smartTimerService);

        // 1. Secondary toggle: IsEnabled=false + IsCommandEnabled=true works and evaluates {sender} with CommandReply + OriginPlatform.
        CommandDispatchResult chatResult = await dispatcher.DispatchAsync(
            CommandTestHarness.CreateChatCommand("timera", userId: "u1", username: "alice", displayName: "Alice"),
            ct);
        _ = chatResult.Executed.Should().BeTrue();
        _ = rig.OutboundDispatcher.Messages.Last().Message.Should().Be("Hello Alice from timer A!");
        _ = rig.OutboundDispatcher.Messages.Last().Priority.Should().Be(OutboundChatPriority.CommandReply);
        _ = rig.OutboundDispatcher.Messages.Last().TargetScope.Should().Be(OutboundTargetScope.OriginPlatform);
        _ = rig.OutboundDispatcher.Messages.Last().IsWhisper.Should().BeFalse();

        // 2. Global cooldown enforced across users.
        CommandDispatchResult globalCd = await dispatcher.DispatchAsync(
            CommandTestHarness.CreateChatCommand("timera", userId: "u2", username: "bob", displayName: "Bob"),
            ct);
        _ = globalCd.Status.Should().Be(CommandDispatchStatus.OnGlobalCooldown);

        // 3. After global cooldown expires, same user hits per-user cooldown via whisper.
        rig.TimeProvider.Advance(TimeSpan.FromSeconds(10));
        CommandDispatchResult userCd = await dispatcher.DispatchAsync(
            CommandTestHarness.CreateWhisperCommand("timera", userId: "u1", username: "alice", displayName: "Alice"),
            ct);
        _ = userCd.Status.Should().Be(CommandDispatchStatus.OnUserCooldown);

        // 4. Different user succeeds via whisper!
        CommandDispatchResult whisperOk = await dispatcher.DispatchAsync(
            CommandTestHarness.CreateWhisperCommand("timera", userId: "u2", username: "bob", displayName: "Bob"),
            ct);
        _ = whisperOk.Executed.Should().BeTrue();
        _ = rig.OutboundDispatcher.Messages.Last().IsWhisper.Should().BeTrue();
        _ = rig.OutboundDispatcher.Messages.Last().TargetPlatformUserId.Should().Be("u2");
        _ = rig.OutboundDispatcher.Messages.Last().Priority.Should().Be(OutboundChatPriority.CommandReply);

        // 5. Disabled timer command returns Disabled.
        CommandDispatchResult disabledResult = await dispatcher.DispatchAsync(
            CommandTestHarness.CreateChatCommand("timerc"),
            ct);
        _ = disabledResult.Status.Should().Be(CommandDispatchStatus.Disabled);

        // 6. Permission gating on command.timerb: non-mod denied, mod allowed + advances pool past B to C!
        CommandDispatchResult deniedMod = await dispatcher.DispatchAsync(
            CommandTestHarness.CreateChatCommand("timerb", userId: "u1", designations: PlatformUserDesignations.None),
            ct);
        _ = deniedMod.Status.Should().Be(CommandDispatchStatus.PermissionDenied);

        CommandDispatchResult allowedMod = await dispatcher.DispatchAsync(
            CommandTestHarness.CreateChatCommand("timerb", userId: "mod1", username: "mod", displayName: "Mod", designations: PlatformUserDesignations.Moderator),
            ct);
        _ = allowedMod.Executed.Should().BeTrue();
        _ = rig.OutboundDispatcher.Messages.Last().Message.Should().Be("Timer B for Mod!");

        rig.TimeProvider.Advance(TimeSpan.FromSeconds(60));
        _ = (await smartTimerService.EvaluateWorkspaceTimersAsync(CommandTestHarness.DefaultWorkspaceId, ct)).Should().Be(1);
        _ = rig.OutboundDispatcher.Messages.Last().Message.Should().Be("Timer C!");
    }

    #endregion

    #region ExecuteAsync

    [Fact]
    [Trait("Member", "ExecuteAsync")]
    public async Task SmartTimerHostedServiceWhenFakeTimeAdvancesTicksAndDispatchesDueTimers()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        FakeTimeProvider fakeTime = new(new DateTimeOffset(2026, 6, 1, 12, 0, 0, TimeSpan.Zero));
        InMemoryTimerRepository timerRepo = new();
        CommandTestHarness.InMemoryWorkspaceStore workspaceStore = new();
        using StreamSessionTracker tracker = new(fakeTime);
        TagRegistry tagRegistry = CoreTagRegistryFactory.CreateDefaultRegistry();

        Guid workspaceId = SeedWorkspace(workspaceStore, fakeTime);
        tracker.OnStreamOnline(workspaceId, "twitch");

        _ = await timerRepo.UpsertAsync(
            new WorkspaceTimer
            {
                Id = Guid.CreateVersion7(),
                WorkspaceId = workspaceId,
                PoolName = "hosted",
                SelectionMode = TimerSelectionMode.Sequential,
                IntervalSeconds = 15,
                MinChatLinesThreshold = 0,
                StreamStatusRequirement = StreamStatusRequirement.OnlineOnly,
                RoutineJson = "{\"steps\":[{\"$type\":\"chat.send\",\"message\":\"Hosted tick\"}]}",
                IsEnabled = true,
            },
            ct);

        TaskCompletionSource<OutboundChatMessage> deliveredTcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
        SignalingOutboundDispatcher outbound = new(deliveredTcs);

        SmartTimerService service = new(
            tagRegistry,
            timerRepo,
            workspaceStore,
            tracker,
            outbound,
            fakeTime);

        using SmartTimerHostedService hosted = new(
            service,
            fakeTime,
            NullLogger<SmartTimerHostedService>.Instance,
            TimeSpan.FromSeconds(15));

        await hosted.StartAsync(ct);
        try
        {
            DateTimeOffset deadline = DateTimeOffset.UtcNow.AddSeconds(5);
            while (!deliveredTcs.Task.IsCompleted && DateTimeOffset.UtcNow < deadline)
            {
                await Task.Delay(15, ct);
                fakeTime.Advance(TimeSpan.FromSeconds(15));
            }

            OutboundChatMessage delivered = await deliveredTcs.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);
            _ = delivered.Message.Should().Be("Hosted tick");
        }
        finally
        {
            await hosted.StopAsync(ct);
        }
    }

    #endregion

    /// <summary>
    /// Seeds a workspace with a primary Twitch platform entry in <paramref name="workspaceStore"/>.
    /// </summary>
    private static Guid SeedWorkspace(CommandTestHarness.InMemoryWorkspaceStore workspaceStore, FakeTimeProvider timeProvider)
    {
        Guid workspaceId = Guid.CreateVersion7();
        workspaceStore.Workspaces[workspaceId] = new Workspace
        {
            Id = workspaceId,
            OwnerUserId = Guid.CreateVersion7(),
            Name = "Timer Workspace",
            Slug = "timer-workspace",
            PrimaryPlatformId = "twitch",
            CreatedAtUtc = timeProvider.GetUtcNow(),
        };
        workspaceStore.Platforms[(workspaceId, "twitch")] = new WorkspacePlatform
        {
            Id = Guid.CreateVersion7(),
            WorkspaceId = workspaceId,
            PlatformId = "twitch",
            Role = PlatformRole.Primary,
            PlatformChannelId = "chan-1",
        };
        return workspaceId;
    }

    /// <summary>
    /// Outbound chat dispatcher test double signaling a <see cref="TaskCompletionSource{TResult}"/> on first enqueue.
    /// </summary>
    private sealed class SignalingOutboundDispatcher(TaskCompletionSource<OutboundChatMessage> tcs) : IOutboundChatDispatcher
    {
        /// <inheritdoc/>
        public ValueTask EnqueueAsync(OutboundChatMessage message, CancellationToken cancellationToken = default)
        {
            _ = tcs.TrySetResult(message);
            return ValueTask.CompletedTask;
        }
    }

    /// <summary>
    /// In-memory <see cref="ITimerRepository"/> test double.
    /// </summary>
    private sealed class InMemoryTimerRepository : ITimerRepository
    {
        /// <summary>
        /// Stored timers keyed by identifier.
        /// </summary>
        private readonly Dictionary<Guid, WorkspaceTimer> _timers = [];

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<WorkspaceTimer>> GetTimersAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<WorkspaceTimer>>([.. this._timers.Values.Where(t => t.WorkspaceId == workspaceId)]);

        /// <inheritdoc/>
        public ValueTask<WorkspaceTimer?> GetByIdAsync(Guid workspaceId, Guid timerId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._timers.TryGetValue(timerId, out WorkspaceTimer? timer) && timer.WorkspaceId == workspaceId
                ? timer
                : null);

        /// <inheritdoc/>
        public ValueTask<WorkspaceTimer?> GetByCommandTriggerAsync(Guid workspaceId, string trigger, CancellationToken cancellationToken = default)
        {
            string normalized = BuiltInCommandRegistry.NormalizeTrigger(trigger);
            return ValueTask.FromResult(string.IsNullOrEmpty(normalized)
                ? null
                : this._timers.Values.FirstOrDefault(t =>
                    t.WorkspaceId == workspaceId
                    && string.Equals(BuiltInCommandRegistry.NormalizeTrigger(t.CommandTrigger), normalized, StringComparison.OrdinalIgnoreCase)));
        }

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
            if (this._timers.TryGetValue(timerId, out WorkspaceTimer? existing) && existing.WorkspaceId == workspaceId)
            {
                _ = this._timers.Remove(timerId);
            }

            return ValueTask.CompletedTask;
        }
    }
}
