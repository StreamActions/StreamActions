/*
 * This file is part of StreamActions.
 * Copyright © 2019-2027 StreamActions Team (streamactions.github.io)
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
using StreamActions.Core.Counters;
using StreamActions.Core.Entities.Features;
using StreamActions.Core.Moderation;
using StreamActions.Core.Overlays;
using StreamActions.Core.Timers;
using StreamActions.Core.Triggers;
using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using System.Text.Json;
using Xunit;

namespace StreamActions.Core.Tests.Triggers;

/// <summary>
/// Additional unit tests covering validation, unavailable dependencies, payload merging,
/// queue scheduler edge cases, and timer error handling in <c>StreamActions.Core.Triggers</c>.
/// </summary>
[SuppressMessage("Naming", "CA1707:Identifiers should not contain underscores", Justification = "xUnit test method naming convention.")]
public sealed class TriggersCoverageTests
{
    #region InvokeAsync

    /// <summary>
    /// Verifies <see cref="ExternalTriggerService.InvokeAsync"/> validation errors for blank slug,
    /// disabled saved trigger, malformed config JSON, missing action type, invalid enum, and payload merging.
    /// </summary>
    [Fact]
    [Trait("Member", "InvokeAsync")]
    public async Task InvokeAsync_ValidationAndSavedTriggerBranches_ReturnExpectedErrors()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Guid workspaceId = Guid.CreateVersion7();
        InMemoryExternalTriggerStore triggerStore = new();
        ExternalTriggerService service = new(triggerStore);

        _ = (await service.InvokeAsync(new ExternalTriggerInvokeRequest(workspaceId, "  "), ct))
            .ErrorCode.Should().Be("invalid_trigger_slug");

        _ = (await service.InvokeAsync(new ExternalTriggerInvokeRequest(workspaceId, "missing"), ct))
            .ErrorCode.Should().Be("trigger_not_found");

        _ = await triggerStore.UpsertAsync(new WorkspaceExternalTrigger
        {
            Id = Guid.CreateVersion7(),
            WorkspaceId = workspaceId,
            Name = "Disabled",
            TriggerSlug = "disabled-trig",
            ActionType = ExternalTriggerActionType.Counter,
            IsEnabled = false,
        }, ct);
        _ = (await service.InvokeAsync(new ExternalTriggerInvokeRequest(workspaceId, "disabled-trig"), ct))
            .ErrorCode.Should().Be("trigger_disabled");

        _ = await triggerStore.UpsertAsync(new WorkspaceExternalTrigger
        {
            Id = Guid.CreateVersion7(),
            WorkspaceId = workspaceId,
            Name = "BadJson",
            TriggerSlug = "bad-json",
            ActionType = ExternalTriggerActionType.Counter,
            ConfigJson = "{invalid-json",
            IsEnabled = true,
        }, ct);
        _ = (await service.InvokeAsync(new ExternalTriggerInvokeRequest(workspaceId, "bad-json"), ct))
            .ErrorCode.Should().Be("invalid_trigger_config");

        _ = await triggerStore.UpsertAsync(new WorkspaceExternalTrigger
        {
            Id = Guid.CreateVersion7(),
            WorkspaceId = workspaceId,
            Name = "SavedNoReq",
            TriggerSlug = "saved-only",
            ActionType = ExternalTriggerActionType.Counter,
            ConfigJson = JsonSerializer.Serialize(new ExternalTriggerPayload { Action = "reset", CounterName = "deaths" }),
            IsEnabled = true,
        }, ct);
        _ = (await service.InvokeAsync(new ExternalTriggerInvokeRequest(workspaceId, "saved-only", Payload: null), ct))
            .ErrorCode.Should().Be("service_unavailable");

        _ = (await service.InvokeAsync(new ExternalTriggerInvokeRequest(workspaceId, "bad-enum", new ExternalTriggerPayload { ActionType = (ExternalTriggerActionType)99 }), ct))
            .ErrorCode.Should().Be("invalid_action_type");

        // All services unavailable.
        ExternalTriggerService bare = new();
        _ = (await bare.InvokeAsync(new ExternalTriggerInvokeRequest(workspaceId, "ab", new ExternalTriggerPayload { ActionType = ExternalTriggerActionType.ActionBlock, TaskName = "T" }), ct))
            .ErrorCode.Should().Be("service_unavailable");
        _ = (await bare.InvokeAsync(new ExternalTriggerInvokeRequest(workspaceId, "ab", new ExternalTriggerPayload { ActionType = ExternalTriggerActionType.ActionBlock, TaskId = Guid.CreateVersion7() }), ct))
            .ErrorCode.Should().Be("service_unavailable");
        _ = (await bare.InvokeAsync(new ExternalTriggerInvokeRequest(workspaceId, "ab", new ExternalTriggerPayload { ActionType = ExternalTriggerActionType.ActionBlock }), ct))
            .ErrorCode.Should().Be("service_unavailable");
        _ = (await bare.InvokeAsync(new ExternalTriggerInvokeRequest(workspaceId, "ct", new ExternalTriggerPayload { ActionType = ExternalTriggerActionType.CountdownTimer, Action = "start", TimerSlug = "t" }), ct))
            .ErrorCode.Should().Be("service_unavailable");
        _ = (await bare.InvokeAsync(new ExternalTriggerInvokeRequest(workspaceId, "ld", new ExternalTriggerPayload { ActionType = ExternalTriggerActionType.Lockdown, Action = "enable" }), ct))
            .ErrorCode.Should().Be("service_unavailable");
        _ = (await bare.InvokeAsync(new ExternalTriggerInvokeRequest(workspaceId, "aq", new ExternalTriggerPayload { ActionType = ExternalTriggerActionType.AlertQueue, Action = "skip" }), ct))
            .ErrorCode.Should().Be("service_unavailable");
    }

    /// <summary>
    /// Verifies <see cref="ExternalTriggerService.InvokeAsync"/> validation and failure branches for
    /// Action Blocks, Counters, Countdown Timers, and Lockdown.
    /// </summary>
    [Fact]
    [Trait("Member", "InvokeAsync")]
    public async Task InvokeAsync_ActionBlockCounterTimerAndLockdownValidation_ReturnExpectedErrors()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Guid workspaceId = Guid.CreateVersion7();
        FakeTimeProvider fakeTime = new(new DateTimeOffset(2026, 12, 20, 12, 0, 0, TimeSpan.Zero));
        InMemoryActionBlockStore actionStore = new();
        StubFlowRunner failingRunner = new(succeeded: false);
        CounterService counterService = new(new InMemoryCounterStore());
        using CountdownTimerService timerService = new(timeProvider: fakeTime);
        LockdownService lockdownService = new(new InMemoryModerationStore(), timeProvider: fakeTime);

        ExternalTriggerService service = new(
            triggerStore: null,
            flowRunner: failingRunner,
            triggerDispatcher: null,
            actionBlockStore: actionStore,
            counterService: counterService,
            countdownTimerService: timerService,
            lockdownService: lockdownService);

        _ = (await service.InvokeAsync(new ExternalTriggerInvokeRequest(workspaceId, "ab-missing", new ExternalTriggerPayload { ActionType = ExternalTriggerActionType.ActionBlock, TaskName = "Missing" }), ct))
            .ErrorCode.Should().Be("task_not_found");
        _ = (await service.InvokeAsync(new ExternalTriggerInvokeRequest(workspaceId, "ab-fail", new ExternalTriggerPayload
        {
            ActionType = ExternalTriggerActionType.ActionBlock,
            TaskId = Guid.CreateVersion7(),
            PlatformId = "twitch",
            ChannelId = "c1",
            Channel = "chan",
            Variables = new Dictionary<string, string> { [" "] = "skip", ["k"] = "v" },
        }), ct)).ErrorCode.Should().Be("action_flow_failed");

        // Counter validation errors.
        _ = (await service.InvokeAsync(new ExternalTriggerInvokeRequest(workspaceId, "c", new ExternalTriggerPayload { ActionType = ExternalTriggerActionType.Counter, Action = "increment" }), ct))
            .ErrorCode.Should().Be("invalid_counter_name");
        _ = (await service.InvokeAsync(new ExternalTriggerInvokeRequest(workspaceId, "c", new ExternalTriggerPayload { ActionType = ExternalTriggerActionType.Counter, CounterName = "d", Action = "bogus" }), ct))
            .ErrorCode.Should().Be("invalid_action");
        _ = (await service.InvokeAsync(new ExternalTriggerInvokeRequest(workspaceId, "c", new ExternalTriggerPayload { ActionType = ExternalTriggerActionType.Counter, CounterName = "d", Action = "increment", Delta = -1 }), ct))
            .ErrorCode.Should().Be("invalid_delta");
        _ = (await service.InvokeAsync(new ExternalTriggerInvokeRequest(workspaceId, "c", new ExternalTriggerPayload { ActionType = ExternalTriggerActionType.Counter, CounterName = "d", Action = "decrement", Delta = -1 }), ct))
            .ErrorCode.Should().Be("invalid_delta");
        _ = (await service.InvokeAsync(new ExternalTriggerInvokeRequest(workspaceId, "c", new ExternalTriggerPayload { ActionType = ExternalTriggerActionType.Counter, CounterName = "d", Action = "set" }), ct))
            .ErrorCode.Should().Be("invalid_value");

        // CountdownTimer validation errors.
        _ = (await service.InvokeAsync(new ExternalTriggerInvokeRequest(workspaceId, "t", new ExternalTriggerPayload { ActionType = ExternalTriggerActionType.CountdownTimer, Action = "bogus" }), ct))
            .ErrorCode.Should().Be("invalid_action");
        _ = (await service.InvokeAsync(new ExternalTriggerInvokeRequest(workspaceId, "t", new ExternalTriggerPayload { ActionType = ExternalTriggerActionType.CountdownTimer, Action = "start" }), ct))
            .ErrorCode.Should().Be("invalid_timer_target");
        _ = (await service.InvokeAsync(new ExternalTriggerInvokeRequest(workspaceId, "t", new ExternalTriggerPayload { ActionType = ExternalTriggerActionType.CountdownTimer, Action = "start", TimerSlug = "nope" }), ct))
            .ErrorCode.Should().Be("timer_not_found");

        _ = await timerService.CreateTimerAsync(new CreateCountdownTimerRequest(workspaceId, "Main", "main", InitialDurationSeconds: 100), ct);
        _ = (await service.InvokeAsync(new ExternalTriggerInvokeRequest(workspaceId, "t", new ExternalTriggerPayload { ActionType = ExternalTriggerActionType.CountdownTimer, Action = "add", TimerSlug = "main" }), ct))
            .ErrorCode.Should().Be("invalid_duration");
        _ = (await service.InvokeAsync(new ExternalTriggerInvokeRequest(workspaceId, "t", new ExternalTriggerPayload { ActionType = ExternalTriggerActionType.CountdownTimer, Action = "add", TimerSlug = "main", Seconds = 0 }), ct))
            .ErrorCode.Should().Be("invalid_duration");
        _ = (await service.InvokeAsync(new ExternalTriggerInvokeRequest(workspaceId, "t", new ExternalTriggerPayload { ActionType = ExternalTriggerActionType.CountdownTimer, Action = "add", TimerSlug = "main", Duration = "0s" }), ct))
            .ErrorCode.Should().Be("invalid_duration");
        _ = (await service.InvokeAsync(new ExternalTriggerInvokeRequest(workspaceId, "t", new ExternalTriggerPayload { ActionType = ExternalTriggerActionType.CountdownTimer, Action = "add", TimerSlug = "main", Duration = "bad" }), ct))
            .ErrorCode.Should().Be("invalid_duration");

        // Lockdown validation errors.
        _ = (await service.InvokeAsync(new ExternalTriggerInvokeRequest(workspaceId, "l", new ExternalTriggerPayload { ActionType = ExternalTriggerActionType.Lockdown, Action = "bogus" }), ct))
            .ErrorCode.Should().Be("invalid_action");
        _ = (await service.InvokeAsync(new ExternalTriggerInvokeRequest(workspaceId, "l", new ExternalTriggerPayload { ActionType = ExternalTriggerActionType.Lockdown, Action = "enable", Duration = "0s" }), ct))
            .ErrorCode.Should().Be("invalid_duration");
        _ = (await service.InvokeAsync(new ExternalTriggerInvokeRequest(workspaceId, "l", new ExternalTriggerPayload { ActionType = ExternalTriggerActionType.Lockdown, Action = "enable", Duration = "bad" }), ct))
            .ErrorCode.Should().Be("invalid_duration");
    }

    /// <summary>
    /// Verifies <see cref="ExternalTriggerService.InvokeAsync"/> Alert Queue validation errors,
    /// pause-reason parsing, scheduler-less fallback paths, and <c>play_next</c> fallback to pending review items.
    /// </summary>
    [Fact]
    [Trait("Member", "InvokeAsync")]
    public async Task InvokeAsync_AlertQueueWithoutSchedulerAndValidationBranches_WorkCorrectly()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Guid workspaceId = Guid.CreateVersion7();
        FakeTimeProvider fakeTime = new(new DateTimeOffset(2026, 12, 20, 12, 0, 0, TimeSpan.Zero));
        InMemoryAnnouncementQueueService queueService = new(timeProvider: fakeTime);
        ExternalTriggerService service = new(announcementQueueService: queueService, queueScheduler: null);

        _ = (await service.InvokeAsync(new ExternalTriggerInvokeRequest(workspaceId, "q", new ExternalTriggerPayload { ActionType = ExternalTriggerActionType.AlertQueue, Action = "bogus" }), ct))
            .ErrorCode.Should().Be("invalid_action");
        _ = (await service.InvokeAsync(new ExternalTriggerInvokeRequest(workspaceId, "q", new ExternalTriggerPayload { ActionType = ExternalTriggerActionType.AlertQueue, Action = "pause", Duration = "0s" }), ct))
            .ErrorCode.Should().Be("invalid_duration");
        _ = (await service.InvokeAsync(new ExternalTriggerInvokeRequest(workspaceId, "q", new ExternalTriggerPayload { ActionType = ExternalTriggerActionType.AlertQueue, Action = "pause", PauseReason = QueuePauseReason.None }), ct))
            .ErrorCode.Should().Be("invalid_pause_reason");
        _ = (await service.InvokeAsync(new ExternalTriggerInvokeRequest(workspaceId, "q", new ExternalTriggerPayload { ActionType = ExternalTriggerActionType.AlertQueue, Action = "pause", PauseReason = (QueuePauseReason)999 }), ct))
            .ErrorCode.Should().Be("invalid_pause_reason");
        _ = (await service.InvokeAsync(new ExternalTriggerInvokeRequest(workspaceId, "q", new ExternalTriggerPayload { ActionType = ExternalTriggerActionType.AlertQueue, Action = "pause", Reason = "NotAReason" }), ct))
            .ErrorCode.Should().Be("invalid_pause_reason");
        _ = (await service.InvokeAsync(new ExternalTriggerInvokeRequest(workspaceId, "q", new ExternalTriggerPayload { ActionType = ExternalTriggerActionType.AlertQueue, Action = "pause", Reason = "None" }), ct))
            .ErrorCode.Should().Be("invalid_pause_reason");

        _ = (await service.InvokeAsync(new ExternalTriggerInvokeRequest(workspaceId, "q", new ExternalTriggerPayload { ActionType = ExternalTriggerActionType.AlertQueue, Action = "skip" }), ct))
            .Data!["skipped"].Should().Be(false);
        _ = (await service.InvokeAsync(new ExternalTriggerInvokeRequest(workspaceId, "q", new ExternalTriggerPayload { ActionType = ExternalTriggerActionType.AlertQueue, Action = "mute", Muted = true }), ct))
            .Data!["ttsMuted"].Should().Be(true);
        _ = (await service.InvokeAsync(new ExternalTriggerInvokeRequest(workspaceId, "q", new ExternalTriggerPayload { ActionType = ExternalTriggerActionType.AlertQueue, Action = "mute", Muted = false }), ct))
            .Data!["ttsMuted"].Should().Be(false);
        _ = (await service.InvokeAsync(new ExternalTriggerInvokeRequest(workspaceId, "q", new ExternalTriggerPayload { ActionType = ExternalTriggerActionType.AlertQueue, Action = "pause", PauseReason = QueuePauseReason.SceneRule }), ct))
            .Data!["paused"].Should().Be(true);
        _ = (await service.InvokeAsync(new ExternalTriggerInvokeRequest(workspaceId, "q", new ExternalTriggerPayload { ActionType = ExternalTriggerActionType.AlertQueue, Action = "resume", Reason = "SceneRule" }), ct))
            .Data!["paused"].Should().Be(false);
        _ = (await service.InvokeAsync(new ExternalTriggerInvokeRequest(workspaceId, "q", new ExternalTriggerPayload { ActionType = ExternalTriggerActionType.AlertQueue, Action = "toggle_pause" }), ct))
            .Data!["paused"].Should().Be(true);
        _ = (await service.InvokeAsync(new ExternalTriggerInvokeRequest(workspaceId, "q", new ExternalTriggerPayload { ActionType = ExternalTriggerActionType.AlertQueue, Action = "toggle_pause" }), ct))
            .Data!["paused"].Should().Be(false);

        // play_next with empty queue and pending review fallback.
        _ = (await service.InvokeAsync(new ExternalTriggerInvokeRequest(workspaceId, "q", new ExternalTriggerPayload { ActionType = ExternalTriggerActionType.AlertQueue, Action = "play_next" }), ct))
            .Data!["played"].Should().Be(false);

        await queueService.ConfigureWorkspacePolicyAsync(new AnnouncementQueuePolicy(
            workspaceId,
            PreAirReviewEnabled: true,
            PreAirReviewDelaySeconds: 60,
            PreAirReviewCategories: ["tts"]), ct);
        AnnouncementEnqueueResult pending = await queueService.EnqueueAsync(new AnnouncementEnqueueRequest(
            workspaceId, "twitch", "c1", "tts", OverlayMessage: "Review me"), ct);
        ExternalTriggerExecutionResult playPending = await service.InvokeAsync(new ExternalTriggerInvokeRequest(workspaceId, "q", new ExternalTriggerPayload
        {
            ActionType = ExternalTriggerActionType.AlertQueue,
            Action = "play_next",
        }), ct);
        _ = playPending.Data!["itemId"].Should().Be(pending.ItemId);
    }

    #endregion

    #region TimedAnnouncementQueueScheduler

    /// <summary>
    /// Verifies <see cref="TimedAnnouncementQueueScheduler"/> cancels superseded timers, toggles active holds,
    /// handles failing queue callbacks without crashing, and supports idempotent disposal.
    /// </summary>
    [Fact]
    [Trait("Member", "TogglePauseQueueAsync")]
    public async Task TimedAnnouncementQueueScheduler_CoversToggleCancelDisposeAndCallbackErrors()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Guid workspaceId = Guid.CreateVersion7();
        FakeTimeProvider fakeTime = new(new DateTimeOffset(2026, 12, 20, 12, 0, 0, TimeSpan.Zero));
        ThrowingQueueService queueService = new();

        TimedAnnouncementQueueScheduler scheduler = new(queueService, fakeTime, NullLogger<TimedAnnouncementQueueScheduler>.Instance);
        await scheduler.PauseQueueAsync(workspaceId, QueuePauseReason.Manual, AnnouncementHoldScope.All, duration: TimeSpan.FromSeconds(30), cancellationToken: ct);
        await scheduler.PauseQueueAsync(workspaceId, QueuePauseReason.Manual, AnnouncementHoldScope.All, duration: TimeSpan.FromSeconds(60), cancellationToken: ct);
        _ = (await scheduler.TogglePauseQueueAsync(workspaceId, QueuePauseReason.Manual, AnnouncementHoldScope.All, cancellationToken: ct)).Should().BeFalse();

        await scheduler.SetTtsMutedAsync(workspaceId, isMuted: true, TimeSpan.FromSeconds(30), ct);
        await scheduler.SetTtsMutedAsync(workspaceId, isMuted: true, TimeSpan.FromSeconds(60), ct);
        queueService.ThrowOnMutation = true;
        fakeTime.Advance(TimeSpan.FromSeconds(60));
        await Task.Delay(25, ct);

        queueService.ThrowOnMutation = false;
        await scheduler.PauseQueueAsync(workspaceId, QueuePauseReason.Manual, AnnouncementHoldScope.All, duration: TimeSpan.FromSeconds(20), cancellationToken: ct);
        queueService.ThrowOnMutation = true;
        fakeTime.Advance(TimeSpan.FromSeconds(20));
        await Task.Delay(25, ct);

        queueService.ThrowOnMutation = false;
        await scheduler.PauseQueueAsync(workspaceId, QueuePauseReason.Manual, AnnouncementHoldScope.Channel, "chan", TimeSpan.FromSeconds(120), ct);
        await scheduler.SetTtsMutedAsync(workspaceId, isMuted: true, TimeSpan.FromSeconds(120), ct);
        scheduler.Dispose();
        scheduler.Dispose();
    }

    #endregion

    /// <summary>
    /// Stub <see cref="IActionFlowRunner"/> returning a fixed success/failure trace.
    /// </summary>
    private sealed class StubFlowRunner(bool succeeded) : IActionFlowRunner
    {
        /// <inheritdoc/>
        public ValueTask<ActionExecutionTrace> ExecuteAsync(ActionExecutionRequest request, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(new ActionExecutionTrace(
                ExecutionId: Guid.CreateVersion7(),
                Succeeded: succeeded,
                TotalExecutedSteps: 0,
                TotalDuration: TimeSpan.Zero,
                Steps: [],
                FinalVariables: new Dictionary<string, string>(),
                DryRunOutboundMessages: [],
                FailureReason: succeeded ? null : "failed"));
    }

    /// <summary>
    /// In-memory <see cref="IExternalTriggerStore"/>.
    /// </summary>
    private sealed class InMemoryExternalTriggerStore : IExternalTriggerStore
    {
        /// <summary>
        /// Triggers keyed by ID.
        /// </summary>
        private readonly ConcurrentDictionary<Guid, WorkspaceExternalTrigger> _items = new();

        /// <inheritdoc/>
        public ValueTask<WorkspaceExternalTrigger?> GetByIdAsync(Guid workspaceId, Guid triggerId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._items.TryGetValue(triggerId, out WorkspaceExternalTrigger? t) && t.WorkspaceId == workspaceId ? t : null);
        /// <inheritdoc/>
        public ValueTask<WorkspaceExternalTrigger?> GetBySlugAsync(Guid workspaceId, string triggerSlug, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._items.Values.FirstOrDefault(t => t.WorkspaceId == workspaceId && string.Equals(t.TriggerSlug, triggerSlug, StringComparison.OrdinalIgnoreCase)));
        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<WorkspaceExternalTrigger>> ListByWorkspaceAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<WorkspaceExternalTrigger>>([.. this._items.Values.Where(t => t.WorkspaceId == workspaceId)]);
        /// <inheritdoc/>
        public ValueTask<WorkspaceExternalTrigger> UpsertAsync(WorkspaceExternalTrigger trigger, CancellationToken cancellationToken = default)
        {
            this._items[trigger.Id] = trigger;
            return ValueTask.FromResult(trigger);
        }
        /// <inheritdoc/>
        public ValueTask<bool> DeleteAsync(Guid workspaceId, Guid triggerId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._items.TryRemove(triggerId, out _));
    }

    /// <summary>
    /// Minimal empty <see cref="IActionBlockStore"/>.
    /// </summary>
    private sealed class InMemoryActionBlockStore : IActionBlockStore
    {
        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<WorkspaceActionBlockTask>> GetTasksAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<WorkspaceActionBlockTask>>([]);
        /// <inheritdoc/>
        public ValueTask<WorkspaceActionBlockTask?> GetTaskByIdAsync(Guid workspaceId, Guid taskId, CancellationToken cancellationToken = default) => ValueTask.FromResult<WorkspaceActionBlockTask?>(null);
        /// <inheritdoc/>
        public ValueTask<WorkspaceActionBlockTask?> GetTaskByNameAsync(Guid workspaceId, string name, CancellationToken cancellationToken = default) => ValueTask.FromResult<WorkspaceActionBlockTask?>(null);
        /// <inheritdoc/>
        public ValueTask<WorkspaceActionBlockTask> UpsertTaskAsync(WorkspaceActionBlockTask task, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        /// <inheritdoc/>
        public ValueTask<bool> DeleteTaskAsync(Guid workspaceId, Guid taskId, CancellationToken cancellationToken = default) => ValueTask.FromResult(false);
        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<WorkspaceActionBlockProfile>> GetProfilesAsync(Guid workspaceId, CancellationToken cancellationToken = default) => ValueTask.FromResult<IReadOnlyList<WorkspaceActionBlockProfile>>([]);
        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<WorkspaceActionBlockProfile>> GetAllProfilesAsync(CancellationToken cancellationToken = default) => ValueTask.FromResult<IReadOnlyList<WorkspaceActionBlockProfile>>([]);
        /// <inheritdoc/>
        public ValueTask<WorkspaceActionBlockProfile?> GetProfileByIdAsync(Guid workspaceId, Guid profileId, CancellationToken cancellationToken = default) => ValueTask.FromResult<WorkspaceActionBlockProfile?>(null);
        /// <inheritdoc/>
        public ValueTask<WorkspaceActionBlockProfile?> GetProfileByNameAsync(Guid workspaceId, string name, CancellationToken cancellationToken = default) => ValueTask.FromResult<WorkspaceActionBlockProfile?>(null);
        /// <inheritdoc/>
        public ValueTask<WorkspaceActionBlockProfile> UpsertProfileAsync(WorkspaceActionBlockProfile profile, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        /// <inheritdoc/>
        public ValueTask<bool> DeleteProfileAsync(Guid workspaceId, Guid profileId, CancellationToken cancellationToken = default) => ValueTask.FromResult(false);
        /// <inheritdoc/>
        public ValueTask<bool> SetProfileEnabledAsync(Guid workspaceId, Guid profileId, bool isEnabled, CancellationToken cancellationToken = default) => ValueTask.FromResult(false);
    }

    /// <summary>
    /// Minimal <see cref="ICounterStore"/>.
    /// </summary>
    private sealed class InMemoryCounterStore : ICounterStore
    {
        /// <inheritdoc/>
        public ValueTask<WorkspaceCounterInfo?> GetAsync(Guid workspaceId, string counterName, CounterScopeMode scopeMode = CounterScopeMode.Global, string gameCategory = "", CancellationToken cancellationToken = default) => ValueTask.FromResult<WorkspaceCounterInfo?>(null);
        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<WorkspaceCounterInfo>> GetAllAsync(Guid workspaceId, CancellationToken cancellationToken = default) => ValueTask.FromResult<IReadOnlyList<WorkspaceCounterInfo>>([]);
        /// <inheritdoc/>
        public ValueTask<WorkspaceCounterInfo> AdjustAsync(Guid workspaceId, string counterName, long delta, CounterScopeMode scopeMode = CounterScopeMode.Global, string gameCategory = "", CancellationToken cancellationToken = default) => throw new NotSupportedException();
        /// <inheritdoc/>
        public ValueTask<WorkspaceCounterInfo> SetAsync(Guid workspaceId, string counterName, long value, CounterScopeMode scopeMode = CounterScopeMode.Global, string gameCategory = "", CancellationToken cancellationToken = default) => throw new NotSupportedException();
        /// <inheritdoc/>
        public ValueTask<bool> DeleteAsync(Guid workspaceId, string counterName, CounterScopeMode scopeMode = CounterScopeMode.Global, string gameCategory = "", CancellationToken cancellationToken = default) => ValueTask.FromResult(false);
    }

    /// <summary>
    /// Queue service allowing tests to throw during scheduled callback execution.
    /// </summary>
    private sealed class ThrowingQueueService : IAnnouncementQueueService
    {
        /// <summary>
        /// Active hold reason flags.
        /// </summary>
        private QueuePauseReason _holds = QueuePauseReason.None;

        /// <summary>
        /// Gets or sets a value indicating whether hold/mute mutations throw.
        /// </summary>
        public bool ThrowOnMutation { get; set; }

        /// <inheritdoc/>
        public ValueTask SetHoldReasonAsync(Guid workspaceId, QueuePauseReason reason, AnnouncementHoldScope scope = AnnouncementHoldScope.All, string? channelName = null, CancellationToken cancellationToken = default)
        {
            if (this.ThrowOnMutation)
            {
                throw new InvalidOperationException("Simulated hold error.");
            }

            this._holds |= reason;
            return ValueTask.CompletedTask;
        }

        /// <inheritdoc/>
        public ValueTask ClearHoldReasonAsync(Guid workspaceId, QueuePauseReason reason, AnnouncementHoldScope scope = AnnouncementHoldScope.All, string? channelName = null, CancellationToken cancellationToken = default)
        {
            if (this.ThrowOnMutation)
            {
                throw new InvalidOperationException("Simulated clear error.");
            }

            this._holds &= ~reason;
            return ValueTask.CompletedTask;
        }

        /// <inheritdoc/>
        public ValueTask<QueuePauseReason> GetActiveHoldReasonsAsync(Guid workspaceId, AnnouncementHoldScope scope = AnnouncementHoldScope.All, string? channelName = null, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._holds);

        /// <inheritdoc/>
        public ValueTask SetTtsMutedAsync(Guid workspaceId, bool isMuted, CancellationToken cancellationToken = default) =>
            this.ThrowOnMutation ? ValueTask.FromException(new InvalidOperationException("Simulated mute error.")) : ValueTask.CompletedTask;

        /// <inheritdoc/>
        public ValueTask<bool> IsTtsMutedAsync(Guid workspaceId, CancellationToken cancellationToken = default) => ValueTask.FromResult(false);
        /// <inheritdoc/>
        public ValueTask<AnnouncementEnqueueResult> EnqueueAsync(AnnouncementEnqueueRequest request, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<AnnouncementQueueItem>> GetItemsAsync(Guid workspaceId, AnnouncementItemStatus? status = null, CancellationToken cancellationToken = default) => ValueTask.FromResult<IReadOnlyList<AnnouncementQueueItem>>([]);

        /// <inheritdoc/>
        public ValueTask ConfigureWorkspacePolicyAsync(AnnouncementQueuePolicy policy, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc/>
        public ValueTask<AnnouncementQueuePolicy> GetWorkspacePolicyAsync(Guid workspaceId, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask NotifyStreamOnlineAsync(Guid workspaceId, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc/>
        public ValueTask NotifyStreamOfflineAsync(Guid workspaceId, int postStreamGracePeriodMinutes = 30, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc/>
        public ValueTask<int> ProcessDueItemsAsync(Guid? workspaceId = null, CancellationToken cancellationToken = default) => ValueTask.FromResult(0);

        /// <inheritdoc/>
        public ValueTask<bool> ApproveItemAsync(Guid workspaceId, Guid itemId, bool stripViewerMessage = false, CancellationToken cancellationToken = default) => ValueTask.FromResult(false);

        /// <inheritdoc/>
        public ValueTask<bool> RejectItemAsync(Guid workspaceId, Guid itemId, CancellationToken cancellationToken = default) => ValueTask.FromResult(false);

        /// <inheritdoc/>
        public ValueTask<bool> PlayNextNowAsync(Guid workspaceId, Guid itemId, CancellationToken cancellationToken = default) => ValueTask.FromResult(false);

        /// <inheritdoc/>
        public ValueTask<bool> SkipCurrentAsync(Guid workspaceId, CancellationToken cancellationToken = default) => ValueTask.FromResult(false);

        /// <inheritdoc/>
        public ValueTask<int> ClearQueuedAsync(Guid workspaceId, CancellationToken cancellationToken = default) => ValueTask.FromResult(0);

        /// <inheritdoc/>
        public ValueTask<bool> ReorderItemAsync(Guid workspaceId, Guid itemId, int newIndex, CancellationToken cancellationToken = default) => ValueTask.FromResult(false);

        /// <inheritdoc/>
        public ValueTask<bool> ReplayItemAsync(Guid workspaceId, Guid itemId, CancellationToken cancellationToken = default) => ValueTask.FromResult(false);
    }
}
