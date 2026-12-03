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
