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
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using StreamActions.Core.Actions;
using StreamActions.Core.Counters;
using StreamActions.Core.Entities.Features;
using StreamActions.Core.Entities.Workspaces;
using StreamActions.Core.Events;
using StreamActions.Core.Moderation;
using StreamActions.Core.Overlays;
using StreamActions.Core.Permissions;
using StreamActions.Core.Templates;
using StreamActions.Core.Tests.Commands;
using StreamActions.Core.Timers;
using StreamActions.Core.Triggers;
using System.Collections.Concurrent;
using System.Text.Json;
using Xunit;

namespace StreamActions.Core.Tests.Triggers;

/// <summary>
/// Unit tests for <see cref="ExternalTriggerService"/> and <see cref="TimedAnnouncementQueueScheduler"/>.
/// </summary>
public sealed class ExternalTriggerServiceTests
{
    #region InvokeAsync

    [Fact]
    [Trait("Member", "InvokeAsync")]
    public async Task InvokeAsyncActionBlockSavedAndInlineExecutesByTaskIdTaskNameAndProfileTrigger()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using TriggerTestRig rig = new();
        Guid workspaceId = CommandTestHarness.DefaultWorkspaceId;

        WorkspaceActionBlockTask task = await rig.ActionBlockStore.UpsertTaskAsync(new WorkspaceActionBlockTask
        {
            Id = Guid.CreateVersion7(),
            WorkspaceId = workspaceId,
            Name = "Shoutout Task",
            IsEnabled = true,
            Blocks = [new SendMessageActionBlock("Triggered {var trigger_slug} -> {var customVar}")],
        }, ct);

        _ = await rig.ActionBlockStore.UpsertProfileAsync(new WorkspaceActionBlockProfile
        {
            Id = Guid.CreateVersion7(),
            WorkspaceId = workspaceId,
            Name = "External Profile",
            IsEnabled = true,
            AttachedTaskId = task.Id,
            Trigger = new ProfileTriggerDefinition { TriggerId = BuiltInTriggerIds.ExternalTriggerInvoked },
        }, ct);

        _ = await rig.TriggerStore.UpsertAsync(new WorkspaceExternalTrigger
        {
            Id = Guid.CreateVersion7(),
            WorkspaceId = workspaceId,
            Name = "Saved Task Trigger",
            TriggerSlug = "saved-task",
            ActionType = ExternalTriggerActionType.ActionBlock,
            ConfigJson = JsonSerializer.Serialize(new ExternalTriggerPayload
            {
                TaskId = task.Id,
                Variables = new Dictionary<string, string> { ["customVar"] = "default-val" },
            }),
            IsEnabled = true,
        }, ct);

        // 1. Saved trigger with request variable override.
        ExternalTriggerExecutionResult savedRes = await rig.Service.InvokeAsync(
            new ExternalTriggerInvokeRequest(
                workspaceId,
                "SAVED-TASK",
                new ExternalTriggerPayload
                {
                    Variables = new Dictionary<string, string> { ["customVar"] = "override-val" },
                }),
            ct);
        _ = savedRes.Succeeded.Should().BeTrue();

        // 2. Inline trigger by TaskName.
        ExternalTriggerExecutionResult byNameRes = await rig.Service.InvokeAsync(
            new ExternalTriggerInvokeRequest(
                workspaceId,
                "inline-by-name",
                new ExternalTriggerPayload
                {
                    ActionType = ExternalTriggerActionType.ActionBlock,
                    TaskName = "Shoutout Task",
                    Variables = new Dictionary<string, string> { ["customVar"] = "named-val" },
                }),
            ct);
        _ = byNameRes.Succeeded.Should().BeTrue();

        // 3. Inline trigger dispatching external.trigger.invoked profile.
        ExternalTriggerExecutionResult profileRes = await rig.Service.InvokeAsync(
            new ExternalTriggerInvokeRequest(
                workspaceId,
                "inline-profile",
                new ExternalTriggerPayload
                {
                    ActionType = ExternalTriggerActionType.ActionBlock,
                    Variables = new Dictionary<string, string> { ["customVar"] = "profile-val" },
                }),
            ct);
        _ = profileRes.Succeeded.Should().BeTrue();
        _ = profileRes.Data!["executedFlows"].Should().Be(1);

        _ = rig.OutboundMessages.Select(static m => m.Message).Should().Equal(
            "Triggered saved-task -> override-val",
            "Triggered inline-by-name -> named-val",
            "Triggered inline-profile -> profile-val");
    }

    [Fact]
    [Trait("Member", "InvokeAsync")]
    public async Task InvokeAsyncCounterAndCountdownTimerAndLockdownExecutesAllOperations()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using TriggerTestRig rig = new();
        Guid workspaceId = CommandTestHarness.DefaultWorkspaceId;

        WorkspaceCountdownTimer timer = await rig.TimerService.CreateTimerAsync(
            new CreateCountdownTimerRequest(workspaceId, "Main Timer", "main-timer", InitialDurationSeconds: 600),
            ct);

        // Counter: increment, decrement, set, reset.
        ExternalTriggerExecutionResult inc = await rig.Service.InvokeAsync(
            new ExternalTriggerInvokeRequest(workspaceId, "c-inc", new ExternalTriggerPayload
            {
                ActionType = ExternalTriggerActionType.Counter,
                Action = "increment",
                CounterName = "deaths",
                Delta = 3,
            }),
            ct);
        _ = inc.Succeeded.Should().BeTrue();
        _ = inc.Data!["currentValue"].Should().Be(3L);

        ExternalTriggerExecutionResult dec = await rig.Service.InvokeAsync(
            new ExternalTriggerInvokeRequest(workspaceId, "c-dec", new ExternalTriggerPayload
            {
                ActionType = ExternalTriggerActionType.Counter,
                Action = "decrement",
                CounterName = "deaths",
                Delta = 1,
            }),
            ct);
        _ = dec.Succeeded.Should().BeTrue();
        _ = dec.Data!["currentValue"].Should().Be(2L);

        ExternalTriggerExecutionResult set = await rig.Service.InvokeAsync(
            new ExternalTriggerInvokeRequest(workspaceId, "c-set", new ExternalTriggerPayload
            {
                ActionType = ExternalTriggerActionType.Counter,
                Action = "set",
                CounterName = "deaths",
                Value = 42,
            }),
            ct);
        _ = set.Succeeded.Should().BeTrue();
        _ = set.Data!["currentValue"].Should().Be(42L);

        ExternalTriggerExecutionResult reset = await rig.Service.InvokeAsync(
            new ExternalTriggerInvokeRequest(workspaceId, "c-reset", new ExternalTriggerPayload
            {
                ActionType = ExternalTriggerActionType.Counter,
                Action = "reset",
                CounterName = "deaths",
            }),
            ct);
        _ = reset.Succeeded.Should().BeTrue();
        _ = reset.Data!["currentValue"].Should().Be(0L);

        // CountdownTimer: start, add (duration), subtract (seconds), pause, reset.
        _ = (await rig.Service.InvokeAsync(new ExternalTriggerInvokeRequest(workspaceId, "t-start", new ExternalTriggerPayload
        {
            ActionType = ExternalTriggerActionType.CountdownTimer,
            Action = "start",
            TimerSlug = "main-timer",
        }), ct)).Succeeded.Should().BeTrue();

        ExternalTriggerExecutionResult addRes = await rig.Service.InvokeAsync(new ExternalTriggerInvokeRequest(workspaceId, "t-add", new ExternalTriggerPayload
        {
            ActionType = ExternalTriggerActionType.CountdownTimer,
            Action = "add",
            TimerSlug = "main-timer",
            Duration = "2m30s",
        }), ct);
        _ = addRes.Succeeded.Should().BeTrue();
        _ = addRes.Data!["appliedDeltaSeconds"].Should().Be(150L);
        _ = addRes.Data["remainingSeconds"].Should().Be(750L);

        ExternalTriggerExecutionResult subRes = await rig.Service.InvokeAsync(new ExternalTriggerInvokeRequest(workspaceId, "t-sub", new ExternalTriggerPayload
        {
            ActionType = ExternalTriggerActionType.CountdownTimer,
            Action = "subtract",
            TimerId = timer.Id,
            Seconds = 50,
        }), ct);
        _ = subRes.Succeeded.Should().BeTrue();
        _ = subRes.Data!["appliedDeltaSeconds"].Should().Be(-50L);
        _ = subRes.Data["remainingSeconds"].Should().Be(700L);

        _ = (await rig.Service.InvokeAsync(new ExternalTriggerInvokeRequest(workspaceId, "t-pause", new ExternalTriggerPayload
        {
            ActionType = ExternalTriggerActionType.CountdownTimer,
            Action = "pause",
            TimerSlug = "main-timer",
        }), ct)).Data!["runStatus"].Should().Be(nameof(CountdownTimerRunStatus.Paused));

        _ = (await rig.Service.InvokeAsync(new ExternalTriggerInvokeRequest(workspaceId, "t-reset", new ExternalTriggerPayload
        {
            ActionType = ExternalTriggerActionType.CountdownTimer,
            Action = "reset",
            TimerSlug = "main-timer",
        }), ct)).Data!["remainingSeconds"].Should().Be(600L);

        // Lockdown: enable, disable, toggle.
        _ = (await rig.Service.InvokeAsync(new ExternalTriggerInvokeRequest(workspaceId, "ld-on", new ExternalTriggerPayload
        {
            ActionType = ExternalTriggerActionType.Lockdown,
            Action = "enable",
            Reason = "Raid defense",
        }), ct)).Data!["isActive"].Should().Be(true);

        _ = (await rig.Service.InvokeAsync(new ExternalTriggerInvokeRequest(workspaceId, "ld-off", new ExternalTriggerPayload
        {
            ActionType = ExternalTriggerActionType.Lockdown,
            Action = "disable",
        }), ct)).Data!["isActive"].Should().Be(false);

        _ = (await rig.Service.InvokeAsync(new ExternalTriggerInvokeRequest(workspaceId, "ld-toggle-on", new ExternalTriggerPayload
        {
            ActionType = ExternalTriggerActionType.Lockdown,
            Action = "toggle",
        }), ct)).Data!["isActive"].Should().Be(true);

        _ = (await rig.Service.InvokeAsync(new ExternalTriggerInvokeRequest(workspaceId, "ld-toggle-off", new ExternalTriggerPayload
        {
            ActionType = ExternalTriggerActionType.Lockdown,
            Action = "toggle",
        }), ct)).Data!["isActive"].Should().Be(false);
    }

    [Fact]
    [Trait("Member", "InvokeAsync")]
    public async Task InvokeAsyncAlertQueueAllSevenActionsWithChannelScopeAndFakeTimeProviderAutoResumeWorksDeterministically()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using TriggerTestRig rig = new();
        Guid workspaceId = CommandTestHarness.DefaultWorkspaceId;

        // 1. Pause with channel + duration -> sets AnnouncementHoldScope.Channel and auto-resumes via FakeTimeProvider.
        ExternalTriggerExecutionResult pauseChannel = await rig.Service.InvokeAsync(
            new ExternalTriggerInvokeRequest(workspaceId, "q-pause-chan", new ExternalTriggerPayload
            {
                ActionType = ExternalTriggerActionType.AlertQueue,
                Action = "pause",
                Channel = "channel_alpha",
                Duration = "2m",
            }),
            ct);
        _ = pauseChannel.Succeeded.Should().BeTrue();
        _ = pauseChannel.Data!["scope"].Should().Be(nameof(AnnouncementHoldScope.Channel));

        _ = (await rig.QueueService.GetActiveHoldReasonsAsync(workspaceId, AnnouncementHoldScope.Channel, "channel_alpha", ct))
            .Should().HaveFlag(QueuePauseReason.Manual);
        _ = (await rig.QueueService.GetActiveHoldReasonsAsync(workspaceId, AnnouncementHoldScope.Channel, "channel_beta", ct))
            .Should().Be(QueuePauseReason.None);

        rig.FakeTime.Advance(TimeSpan.FromMinutes(2));
        _ = (await rig.QueueService.GetActiveHoldReasonsAsync(workspaceId, AnnouncementHoldScope.Channel, "channel_alpha", ct))
            .Should().Be(QueuePauseReason.None);

        // 2. Toggle pause global -> pause then resume.
        ExternalTriggerExecutionResult toggleOn = await rig.Service.InvokeAsync(
            new ExternalTriggerInvokeRequest(workspaceId, "q-toggle", new ExternalTriggerPayload
            {
                ActionType = ExternalTriggerActionType.AlertQueue,
                Action = "toggle_pause",
            }),
            ct);
        _ = toggleOn.Data!["paused"].Should().Be(true);
        _ = (await rig.QueueService.GetActiveHoldReasonsAsync(workspaceId, AnnouncementHoldScope.All, cancellationToken: ct))
            .Should().HaveFlag(QueuePauseReason.Manual);

        // Enqueue 3 items while paused so we can test play_next, skip, and clear_queue.
        AnnouncementEnqueueResult item1 = await rig.QueueService.EnqueueAsync(new AnnouncementEnqueueRequest(
            workspaceId, "twitch", "c1", "follow", ChannelName: "channel_alpha", OverlayMessage: "Alert 1", OverlayDurationSeconds: 30), ct);
        AnnouncementEnqueueResult item2 = await rig.QueueService.EnqueueAsync(new AnnouncementEnqueueRequest(
            workspaceId, "twitch", "c1", "follow", ChannelName: "channel_alpha", OverlayMessage: "Alert 2", OverlayDurationSeconds: 30), ct);
        _ = await rig.QueueService.EnqueueAsync(new AnnouncementEnqueueRequest(
            workspaceId, "twitch", "c1", "follow", ChannelName: "channel_alpha", OverlayMessage: "Alert 3", OverlayDurationSeconds: 30), ct);

        // 3. play_next dispatches queued item ahead of hold.
        ExternalTriggerExecutionResult playNext = await rig.Service.InvokeAsync(
            new ExternalTriggerInvokeRequest(workspaceId, "q-play-next", new ExternalTriggerPayload
            {
                ActionType = ExternalTriggerActionType.AlertQueue,
                Action = "play_next",
                ItemId = item1.ItemId,
            }),
            ct);
        _ = playNext.Succeeded.Should().BeTrue();
        _ = playNext.Data!["played"].Should().Be(true);

        // 4. skip skips currently active announcement.
        ExternalTriggerExecutionResult skipRes = await rig.Service.InvokeAsync(
            new ExternalTriggerInvokeRequest(workspaceId, "q-skip", new ExternalTriggerPayload
            {
                ActionType = ExternalTriggerActionType.AlertQueue,
                Action = "skip",
            }),
            ct);
        _ = skipRes.Succeeded.Should().BeTrue();
        _ = skipRes.Data!["skipped"].Should().Be(true);

        // 5. clear_queue drops remaining queued items (item2 and item3).
        ExternalTriggerExecutionResult clearRes = await rig.Service.InvokeAsync(
            new ExternalTriggerInvokeRequest(workspaceId, "q-clear", new ExternalTriggerPayload
            {
                ActionType = ExternalTriggerActionType.AlertQueue,
                Action = "clear_queue",
            }),
            ct);
        _ = clearRes.Succeeded.Should().BeTrue();
        _ = clearRes.Data!["clearedCount"].Should().Be(2);
        _ = item2.Status.Should().Be(AnnouncementItemStatus.Queued);

        // 6. resume clears global hold.
        ExternalTriggerExecutionResult resumeRes = await rig.Service.InvokeAsync(
            new ExternalTriggerInvokeRequest(workspaceId, "q-resume", new ExternalTriggerPayload
            {
                ActionType = ExternalTriggerActionType.AlertQueue,
                Action = "resume",
            }),
            ct);
        _ = resumeRes.Data!["paused"].Should().Be(false);
        _ = (await rig.QueueService.GetActiveHoldReasonsAsync(workspaceId, AnnouncementHoldScope.All, cancellationToken: ct))
            .Should().Be(QueuePauseReason.None);

        // 7. mute with duration -> auto-unmutes when FakeTimeProvider advances.
        ExternalTriggerExecutionResult muteRes = await rig.Service.InvokeAsync(
            new ExternalTriggerInvokeRequest(workspaceId, "q-mute", new ExternalTriggerPayload
            {
                ActionType = ExternalTriggerActionType.AlertQueue,
                Action = "mute",
                Duration = "90s",
            }),
            ct);
        _ = muteRes.Succeeded.Should().BeTrue();
        _ = (await rig.QueueService.IsTtsMutedAsync(workspaceId, ct)).Should().BeTrue();

        rig.FakeTime.Advance(TimeSpan.FromSeconds(90));
        _ = (await rig.QueueService.IsTtsMutedAsync(workspaceId, ct)).Should().BeFalse();
    }

    #endregion

    #region TestInfrastructure

    private sealed class TriggerTestRig : IDisposable
    {
        private readonly ServiceProvider _serviceProvider;
        private readonly InMemoryEventBus _eventBus;
        private readonly ActionBlockTriggerDispatcher _triggerDispatcher;

        public FakeTimeProvider FakeTime { get; } = new(new DateTimeOffset(2026, 12, 20, 12, 0, 0, TimeSpan.Zero));
        public InMemoryExternalTriggerStore TriggerStore { get; } = new();
        public InMemoryActionBlockStore ActionBlockStore { get; } = new();
        public InMemoryAnnouncementQueueService QueueService { get; }
        public TimedAnnouncementQueueScheduler QueueScheduler { get; }
        public CountdownTimerService TimerService { get; }
        public ExternalTriggerService Service { get; }
        public List<OutboundChatMessage> OutboundMessages => this._outboundDispatcher.Messages;

        private readonly CommandTestHarness.RecordingOutboundChatDispatcher _outboundDispatcher = new();

        public TriggerTestRig()
        {
            ServiceCollection services = new();
            _ = services.AddHybridCache();
            this._serviceProvider = services.BuildServiceProvider();
            HybridCache cache = this._serviceProvider.GetRequiredService<HybridCache>();
            this._eventBus = new InMemoryEventBus(NullLogger<InMemoryEventBus>.Instance);

            Workspace workspace = new()
            {
                Id = CommandTestHarness.DefaultWorkspaceId,
                OwnerUserId = Guid.NewGuid(),
                Name = "Trigger Test Workspace",
                PrimaryPlatformId = "twitch",
            };
            CommandTestHarness.InMemoryPermissionStore permStore = new();
            permStore.Workspaces[workspace.Id] = workspace;
            PermissionService permissionService = new(permStore, new PermissionRegistry(), cache, this._eventBus);
            TagRegistry tagRegistry = new(CoreTagRegistryFactory.CreateDefaultHandlers());
            ActionBlockCatalog catalog = new(
                CoreActionBlockCatalogFactory.CreateDefaultActions(),
                CoreActionBlockCatalogFactory.CreateDefaultTriggers(),
                [new CoreActionBlockPredicateProvider()]);
            RuntimeExecutionTracker tracker = new();

            ActionFlowRunner flowRunner = new(
                this.ActionBlockStore,
                catalog,
                tagRegistry,
                tracker,
                permissionService,
                this._outboundDispatcher,
                scopeFactory: this._serviceProvider.GetRequiredService<IServiceScopeFactory>(),
                timeProvider: this.FakeTime);

            this._triggerDispatcher = new(
                this.ActionBlockStore,
                flowRunner,
                tagRegistry,
                permissionService,
                scopeFactory: this._serviceProvider.GetRequiredService<IServiceScopeFactory>(),
                timeProvider: this.FakeTime,
                catalog: catalog);

            InMemoryCounterStore counterStore = new();
            CounterService counterService = new(counterStore);
            this.TimerService = new CountdownTimerService(timeProvider: this.FakeTime);
            InMemoryModerationStore moderationStore = new();
            LockdownService lockdownService = new(moderationStore, eventBus: this._eventBus, timeProvider: this.FakeTime);

            this.QueueService = new InMemoryAnnouncementQueueService(timeProvider: this.FakeTime, eventBus: this._eventBus);
            this.QueueScheduler = new TimedAnnouncementQueueScheduler(this.QueueService, this.FakeTime);

            this.Service = new ExternalTriggerService(
                this.TriggerStore,
                flowRunner,
                this._triggerDispatcher,
                this.ActionBlockStore,
                counterService,
                this.TimerService,
                lockdownService,
                this.QueueService,
                this.QueueScheduler);
        }

        public void Dispose()
        {
            this._triggerDispatcher.Dispose();
            this.QueueScheduler.Dispose();
            this.TimerService.Dispose();
            this._eventBus.Dispose();
            this._serviceProvider.Dispose();
        }
    }

    private sealed class InMemoryExternalTriggerStore : IExternalTriggerStore
    {
        private readonly ConcurrentDictionary<Guid, WorkspaceExternalTrigger> _triggers = new();

        public ValueTask<WorkspaceExternalTrigger?> GetByIdAsync(Guid workspaceId, Guid triggerId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._triggers.TryGetValue(triggerId, out WorkspaceExternalTrigger? t) && t.WorkspaceId == workspaceId ? t : null);

        public ValueTask<WorkspaceExternalTrigger?> GetBySlugAsync(Guid workspaceId, string triggerSlug, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._triggers.Values.FirstOrDefault(t =>
                t.WorkspaceId == workspaceId
                && string.Equals(t.TriggerSlug, triggerSlug.Trim(), StringComparison.OrdinalIgnoreCase)));

        public ValueTask<IReadOnlyList<WorkspaceExternalTrigger>> ListByWorkspaceAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<WorkspaceExternalTrigger>>([.. this._triggers.Values.Where(t => t.WorkspaceId == workspaceId)]);

        public ValueTask<WorkspaceExternalTrigger> UpsertAsync(WorkspaceExternalTrigger trigger, CancellationToken cancellationToken = default)
        {
            this._triggers[trigger.Id] = trigger;
            return ValueTask.FromResult(trigger);
        }

        public ValueTask<bool> DeleteAsync(Guid workspaceId, Guid triggerId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._triggers.TryRemove(triggerId, out _));
    }

    private sealed class InMemoryActionBlockStore : IActionBlockStore
    {
        private readonly ConcurrentDictionary<Guid, WorkspaceActionBlockTask> _tasks = new();
        private readonly ConcurrentDictionary<Guid, WorkspaceActionBlockProfile> _profiles = new();

        public ValueTask<IReadOnlyList<WorkspaceActionBlockTask>> GetTasksAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<WorkspaceActionBlockTask>>([.. this._tasks.Values.Where(t => t.WorkspaceId == workspaceId)]);

        public ValueTask<WorkspaceActionBlockTask?> GetTaskByIdAsync(Guid workspaceId, Guid taskId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._tasks.TryGetValue(taskId, out WorkspaceActionBlockTask? t) && t.WorkspaceId == workspaceId ? t : null);

        public ValueTask<WorkspaceActionBlockTask> UpsertTaskAsync(WorkspaceActionBlockTask task, CancellationToken cancellationToken = default)
        {
            this._tasks[task.Id] = task;
            return ValueTask.FromResult(task);
        }

        public ValueTask<bool> DeleteTaskAsync(Guid workspaceId, Guid taskId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._tasks.TryRemove(taskId, out _));

        public ValueTask<IReadOnlyList<WorkspaceActionBlockProfile>> GetProfilesAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<WorkspaceActionBlockProfile>>([.. this._profiles.Values.Where(p => p.WorkspaceId == workspaceId)]);

        public ValueTask<IReadOnlyList<WorkspaceActionBlockProfile>> GetAllProfilesAsync(CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<WorkspaceActionBlockProfile>>([.. this._profiles.Values]);

        public ValueTask<WorkspaceActionBlockProfile?> GetProfileByIdAsync(Guid workspaceId, Guid profileId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._profiles.TryGetValue(profileId, out WorkspaceActionBlockProfile? p) && p.WorkspaceId == workspaceId ? p : null);

        public ValueTask<WorkspaceActionBlockProfile> UpsertProfileAsync(WorkspaceActionBlockProfile profile, CancellationToken cancellationToken = default)
        {
            this._profiles[profile.Id] = profile;
            return ValueTask.FromResult(profile);
        }

        public ValueTask<bool> DeleteProfileAsync(Guid workspaceId, Guid profileId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._profiles.TryRemove(profileId, out _));
        public ValueTask<WorkspaceActionBlockTask?> GetTaskByNameAsync(Guid workspaceId, string name, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public ValueTask<WorkspaceActionBlockProfile?> GetProfileByNameAsync(Guid workspaceId, string name, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public ValueTask<bool> SetProfileEnabledAsync(Guid workspaceId, Guid profileId, bool isEnabled, CancellationToken cancellationToken = default) => throw new NotImplementedException();
    }

    private sealed class InMemoryCounterStore : ICounterStore
    {
        private readonly ConcurrentDictionary<(Guid WorkspaceId, string Name, CounterScopeMode Scope, string Game), WorkspaceCounterInfo> _counters = new();

        public ValueTask<WorkspaceCounterInfo?> GetAsync(Guid workspaceId, string counterName, CounterScopeMode scopeMode = CounterScopeMode.Global, string gameCategory = "", CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._counters.TryGetValue((workspaceId, counterName.ToUpperInvariant(), scopeMode, gameCategory.ToUpperInvariant()), out WorkspaceCounterInfo? c) ? c : null);

        public ValueTask<IReadOnlyList<WorkspaceCounterInfo>> GetAllAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<WorkspaceCounterInfo>>([.. this._counters.Values.Where(c => c.WorkspaceId == workspaceId)]);

        public ValueTask<WorkspaceCounterInfo> AdjustAsync(Guid workspaceId, string counterName, long delta, CounterScopeMode scopeMode = CounterScopeMode.Global, string gameCategory = "", CancellationToken cancellationToken = default)
        {
            (Guid, string, CounterScopeMode, string) key = (workspaceId, counterName.ToUpperInvariant(), scopeMode, gameCategory.ToUpperInvariant());
            WorkspaceCounterInfo updated = this._counters.AddOrUpdate(
                key,
                _ => new WorkspaceCounterInfo(Guid.CreateVersion7(), workspaceId, counterName, scopeMode, gameCategory, delta, DateTimeOffset.UtcNow),
                (_, existing) => existing with { CurrentValue = existing.CurrentValue + delta, UpdatedAtUtc = DateTimeOffset.UtcNow });
            return ValueTask.FromResult(updated);
        }

        public ValueTask<WorkspaceCounterInfo> SetAsync(Guid workspaceId, string counterName, long value, CounterScopeMode scopeMode = CounterScopeMode.Global, string gameCategory = "", CancellationToken cancellationToken = default)
        {
            (Guid, string, CounterScopeMode, string) key = (workspaceId, counterName.ToUpperInvariant(), scopeMode, gameCategory.ToUpperInvariant());
            WorkspaceCounterInfo updated = this._counters.AddOrUpdate(
                key,
                _ => new WorkspaceCounterInfo(Guid.CreateVersion7(), workspaceId, counterName, scopeMode, gameCategory, value, DateTimeOffset.UtcNow),
                (_, existing) => existing with { CurrentValue = value, UpdatedAtUtc = DateTimeOffset.UtcNow });
            return ValueTask.FromResult(updated);
        }

        public ValueTask<bool> DeleteAsync(Guid workspaceId, string counterName, CounterScopeMode scopeMode = CounterScopeMode.Global, string gameCategory = "", CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._counters.TryRemove((workspaceId, counterName.ToUpperInvariant(), scopeMode, gameCategory.ToUpperInvariant()), out _));
    }

    #endregion
}
