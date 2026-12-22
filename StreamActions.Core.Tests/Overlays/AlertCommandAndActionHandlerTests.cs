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
using StreamActions.Core.Commands;
using StreamActions.Core.Entities.Permissions;
using StreamActions.Core.Entities.Workspaces;
using StreamActions.Core.Events;
using StreamActions.Core.Overlays;
using StreamActions.Core.Permissions;
using StreamActions.Core.Templates;
using StreamActions.Core.Tests.Commands;
using StreamActions.Core.Triggers;
using System.Collections.Concurrent;
using Xunit;

namespace StreamActions.Core.Tests.Overlays;

/// <summary>
/// Unit tests for <see cref="AlertCommandHandler"/> (<c>!bot alert</c> / <c>!alert</c>) and all <c>overlay.*</c> Action Block handlers.
/// </summary>
public sealed class AlertCommandAndActionHandlerTests
{
    #region AlertCommandHandler

    /// <summary>
    /// Verifies <c>!bot alert pause</c> (workspace-wide, timed without channel, channel with timed duration),
    /// <c>resume</c>, <c>mute</c>, <c>skip</c>, <c>status</c>, and <c>clear</c>.
    /// </summary>
    [Fact]
    [Trait("Member", "AlertCommandHandler")]
    public async Task AlertCommandHandlerPauseResumeMuteSkipStatusAndClearWorkEndToEnd()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        DateTimeOffset t0 = new(2026, 7, 1, 12, 0, 0, TimeSpan.Zero);
        FakeTimeProvider fakeTime = new(t0);
        AlertCommandHarness harness = new(fakeTime);
        await using (harness.ConfigureAwait(false))
        {

            // 1. !bot alert pause 5m
            CommandDispatchResult pauseTimed = await harness.DispatchAsync(
                "bot",
                ["alert", "pause", "5m"],
                "alert pause 5m",
                PlatformUserDesignations.Moderator,
                ct);
            _ = pauseTimed.Executed.Should().BeTrue();
            _ = (await harness.QueueService.GetActiveHoldReasonsAsync(harness.WorkspaceId, AnnouncementHoldScope.All, cancellationToken: ct))
                .Should().HaveFlag(QueuePauseReason.Manual);

            // Auto-resumes after 5m.
            fakeTime.Advance(TimeSpan.FromMinutes(5));
            _ = await harness.QueueService.ProcessDueItemsAsync(harness.WorkspaceId, ct);
            _ = (await harness.QueueService.GetActiveHoldReasonsAsync(harness.WorkspaceId, AnnouncementHoldScope.All, cancellationToken: ct))
                .Should().Be(QueuePauseReason.None);

            // 2. !alert pause main 2m30s (top-level trigger + channel + duration)
            CommandDispatchResult pauseChan = await harness.DispatchAsync(
                "alert",
                ["pause", "main", "2m30s"],
                "main 2m30s",
                PlatformUserDesignations.Moderator,
                ct);
            _ = pauseChan.Executed.Should().BeTrue();
            _ = (await harness.QueueService.GetActiveHoldReasonsAsync(harness.WorkspaceId, AnnouncementHoldScope.Channel, "main", ct))
                .Should().HaveFlag(QueuePauseReason.Manual);

            // Enqueue items while channel 'main' is paused.
            _ = await harness.QueueService.EnqueueAsync(
                new AnnouncementEnqueueRequest(harness.WorkspaceId, "twitch", "ch1", "follow", ChannelName: "main", OverlayMessage: "Follow 1"),
                ct);
            _ = await harness.QueueService.EnqueueAsync(
                new AnnouncementEnqueueRequest(harness.WorkspaceId, "twitch", "ch1", "follow", ChannelName: "main", OverlayMessage: "Follow 2"),
                ct);

            // 3. !bot alert status main
            CommandDispatchResult statusRes = await harness.DispatchAsync(
                "bot",
                ["alert", "status", "main"],
                "alert status main",
                PlatformUserDesignations.Moderator,
                ct);
            _ = statusRes.Executed.Should().BeTrue();
            _ = harness.Outbound.Messages.Last().Message.Should().Contain("Queued=2");

            // 4. !bot alert mute (toggle on) -> !bot alert mute off
            _ = await harness.DispatchAsync("bot", ["alert", "mute"], "alert mute", PlatformUserDesignations.Moderator, ct);
            _ = (await harness.QueueService.IsTtsMutedAsync(harness.WorkspaceId, ct)).Should().BeTrue();

            _ = await harness.DispatchAsync("bot", ["alert", "mute", "off"], "alert mute off", PlatformUserDesignations.Moderator, ct);
            _ = (await harness.QueueService.IsTtsMutedAsync(harness.WorkspaceId, ct)).Should().BeFalse();

            // 5. !bot alert clear
            CommandDispatchResult clearRes = await harness.DispatchAsync(
                "bot",
                ["alert", "clear"],
                "alert clear",
                PlatformUserDesignations.Moderator,
                ct);
            _ = clearRes.Executed.Should().BeTrue();
            _ = (await harness.QueueService.GetItemsAsync(harness.WorkspaceId, AnnouncementItemStatus.Queued, ct)).Should().BeEmpty();

            // 6. !bot alert resume main
            _ = await harness.DispatchAsync("bot", ["alert", "resume", "main"], "alert resume main", PlatformUserDesignations.Moderator, ct);
            _ = (await harness.QueueService.GetActiveHoldReasonsAsync(harness.WorkspaceId, AnnouncementHoldScope.Channel, "main", ct))
                .Should().Be(QueuePauseReason.None);

            // 7. Enqueue active alert and skip it via !bot alert skip
            _ = await harness.QueueService.EnqueueAsync(
                new AnnouncementEnqueueRequest(harness.WorkspaceId, "twitch", "ch1", "cheer", OverlayMessage: "Active cheer", OverlayDurationSeconds: 10d),
                ct);
            CommandDispatchResult skipRes = await harness.DispatchAsync(
                "bot",
                ["alert", "skip"],
                "alert skip",
                PlatformUserDesignations.Moderator,
                ct);
            _ = skipRes.Executed.Should().BeTrue();
            _ = harness.Outbound.Messages.Last().Message.Should().Contain("skipped the active overlay alert");
        }
    }

    /// <summary>
    /// Verifies <c>!bot alert approve &lt;id&gt; [redact]</c> and <c>!bot alert reject &lt;id&gt;</c>
    /// with both full <see cref="Guid"/> and short-prefix matching.
    /// </summary>
    [Fact]
    [Trait("Member", "AlertCommandHandler")]
    public async Task AlertCommandHandlerApproveWithRedactAndRejectSupportFullGuidAndShortPrefix()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        FakeTimeProvider fakeTime = new(new DateTimeOffset(2026, 7, 1, 12, 0, 0, TimeSpan.Zero));
        AlertCommandHarness harness = new(fakeTime);
        await using (harness.ConfigureAwait(false))
        {

            AnnouncementEnqueueResult held1 = await harness.QueueService.EnqueueAsync(
                new AnnouncementEnqueueRequest(
                    harness.WorkspaceId,
                    "twitch",
                    "ch1",
                    "cheer",
                    ViewerMessageText: "bad text",
                    OverlayMessage: "Viewer cheered: bad text",
                    ChatMessageText: "Viewer cheered: bad text",
                    IsModerationHeld: true),
                ct);

            fakeTime.Advance(TimeSpan.FromSeconds(1));

            AnnouncementEnqueueResult held2 = await harness.QueueService.EnqueueAsync(
                new AnnouncementEnqueueRequest(
                    harness.WorkspaceId,
                    "twitch",
                    "ch1",
                    "resub",
                    ViewerMessageText: "rejected text",
                    OverlayMessage: "Viewer resubbed: rejected text",
                    IsModerationHeld: true),
                ct);

            string shortPrefix = held1.ItemId.ToString("N")[..16];
            CommandDispatchResult approveRes = await harness.DispatchAsync(
                "bot",
                ["alert", "approve", shortPrefix, "redact"],
                $"alert approve {shortPrefix} redact",
                PlatformUserDesignations.Moderator,
                ct);

            _ = approveRes.Executed.Should().BeTrue();
            _ = harness.OverlayDispatcher.DispatchedMessages.Should().ContainSingle(static m => m == "Viewer cheered");

            CommandDispatchResult rejectRes = await harness.DispatchAsync(
                "bot",
                ["alert", "reject", held2.ItemId.ToString("D")],
                $"alert reject {held2.ItemId:D}",
                PlatformUserDesignations.Moderator,
                ct);

            _ = rejectRes.Executed.Should().BeTrue();
            _ = (await harness.QueueService.GetItemsAsync(harness.WorkspaceId, AnnouncementItemStatus.Rejected, ct))
                .Should().ContainSingle(x => x.ItemId == held2.ItemId);
        }
    }

    /// <summary>
    /// Verifies that every <c>!bot alert</c> subcommand enforces its specific permission key
    /// (<c>ui.overlays.panic</c>, <c>ui.overlays.queue.manage</c>, <c>ui.overlays.view</c>, <c>ui.overlays.queue.moderate</c>).
    /// </summary>
    [Theory]
    [Trait("Member", "AlertCommandHandler")]
    [InlineData("skip", BuiltInPermissionKeys.UiOverlaysPanic)]
    [InlineData("pause", BuiltInPermissionKeys.UiOverlaysPanic)]
    [InlineData("resume", BuiltInPermissionKeys.UiOverlaysPanic)]
    [InlineData("mute", BuiltInPermissionKeys.UiOverlaysPanic)]
    [InlineData("clear", BuiltInPermissionKeys.UiOverlaysQueueManage)]
    [InlineData("status", BuiltInPermissionKeys.UiOverlaysView)]
    [InlineData("approve", BuiltInPermissionKeys.UiOverlaysQueueModerate)]
    [InlineData("reject", BuiltInPermissionKeys.UiOverlaysQueueModerate)]
    public async Task AlertCommandHandlerEnforcesPerSubcommandPermissions(string subcommand, string deniedPermissionKey)
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        FakeTimeProvider fakeTime = new(new DateTimeOffset(2026, 7, 1, 12, 0, 0, TimeSpan.Zero));
        AlertCommandHarness harness = new(fakeTime);
        await using (harness.ConfigureAwait(false))
        {

            harness.PermissionStore.Grants.Add(new PermissionGrant
            {
                Id = Guid.NewGuid(),
                GroupId = harness.ModeratorGroupId,
                PermissionKey = deniedPermissionKey,
                State = PermissionState.Deny,
            });
            await harness.PermissionService.InvalidateWorkspaceAsync(harness.WorkspaceId, ct);

            CommandDispatchResult denied = await harness.DispatchAsync(
                "bot",
                ["alert", subcommand],
                $"alert {subcommand}",
                PlatformUserDesignations.Moderator,
                ct);

            _ = denied.Executed.Should().BeFalse();
            _ = denied.Status.Should().Be(CommandDispatchStatus.PermissionDenied);
        }
    }

    #endregion

    #region OverlayActionHandlers

    /// <summary>
    /// Verifies all 7 new <c>overlay.*</c> Action Block handlers (<c>show_layer</c>, <c>hide_layer</c>,
    /// <c>toggle_component</c>, <c>trigger_custom_alert</c>, <c>skip_alert</c>, <c>clear_queue</c>, <c>play_next_queued</c>)
    /// are registered in <see cref="CoreActionBlockCatalogFactory.CreateDefaultActions"/> and execute end-to-end.
    /// </summary>
    [Fact]
    [Trait("Member", "OverlayActionHandlers")]
    public async Task OverlayActionHandlersExecuteAllSevenActionsEndToEnd()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        DateTimeOffset t0 = new(2026, 7, 1, 12, 0, 0, TimeSpan.Zero);
        FakeTimeProvider fakeTime = new(t0);
        OverlayActionHarness harness = new(fakeTime);
        await using (harness.ConfigureAwait(false))
        {

            Guid overlayId = Guid.NewGuid();
            ConcurrentQueue<OverlayControlEvent> controlEvents = new();
            TaskCompletionSource fiveControlEvents = new(TaskCreationOptions.RunContinuationsAsynchronously);
            using IDisposable sub = harness.EventBus.Subscribe<OverlayControlEvent>((evt, cancellationToken) =>
            {
                if (evt.WorkspaceId == harness.WorkspaceId)
                {
                    controlEvents.Enqueue(evt);
                    if (controlEvents.Count >= 5)
                    {
                        _ = fiveControlEvents.TrySetResult();
                    }
                }

                return ValueTask.CompletedTask;
            });

            await harness.QueueService.SetHoldReasonAsync(harness.WorkspaceId, QueuePauseReason.Manual, cancellationToken: ct);
            AnnouncementEnqueueResult queued1 = await harness.QueueService.EnqueueAsync(
                new AnnouncementEnqueueRequest(harness.WorkspaceId, "twitch", "ch1", "follow", OverlayMessage: "Queued One"),
                ct);
            _ = await harness.QueueService.EnqueueAsync(
                new AnnouncementEnqueueRequest(harness.WorkspaceId, "twitch", "ch1", "follow", OverlayMessage: "Queued Two"),
                ct);

            WorkspaceActionBlockTask task = new()
            {
                Id = Guid.NewGuid(),
                WorkspaceId = harness.WorkspaceId,
                Name = "Overlay Controls Flow",
                IsEnabled = true,
                Blocks =
                [
                    new PlatformActionBlock("overlay.show_layer", new Dictionary<string, string>
                {
                    ["overlay_id"] = overlayId.ToString("D"),
                    ["layer_id"] = "layer-1",
                }),
                new PlatformActionBlock("overlay.hide_layer", new Dictionary<string, string>
                {
                    ["overlay_id"] = overlayId.ToString("D"),
                    ["layer_id"] = "layer-2",
                }),
                new PlatformActionBlock("overlay.toggle_component", new Dictionary<string, string>
                {
                    ["overlay_id"] = overlayId.ToString("D"),
                    ["component_id"] = "comp-1",
                    ["visible"] = "false",
                }),
                new PlatformActionBlock("overlay.trigger_custom_alert", new Dictionary<string, string>
                {
                    ["message"] = "Test Custom Alert",
                    ["duration_seconds"] = "4",
                    ["volume"] = "0.75",
                    ["overlay_id"] = overlayId.ToString("D"),
                    ["is_test"] = "true",
                }),
                new PlatformActionBlock("overlay.play_next_queued", new Dictionary<string, string>()),
                new PlatformActionBlock("overlay.skip_alert", new Dictionary<string, string>
                {
                    ["overlay_id"] = overlayId.ToString("D"),
                }),
                new PlatformActionBlock("overlay.clear_queue", new Dictionary<string, string>()),
            ],
            };

            ActionExecutionTrace trace = await harness.FlowRunner.ExecuteAsync(
                new ActionExecutionRequest
                {
                    WorkspaceId = harness.WorkspaceId,
                    PlatformId = "twitch",
                    ChannelId = "ch1",
                    ChannelName = "broadcaster",
                    ActorIdentity = new PlatformUserIdentity("twitch", "broadcaster-1", "broadcaster", PlatformUserDesignations.Broadcaster),
                    TaskOverride = task,
                },
                ct);

            _ = trace.Succeeded.Should().BeTrue(trace.FailureReason);
            _ = trace.TotalExecutedSteps.Should().Be(7);

            await fiveControlEvents.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);
            OverlayControlEvent[] events = [.. controlEvents];
            _ = events.Should().Contain(e => e.ActionType == "show_layer" && e.OverlayId == overlayId && e.TargetId == "layer-1" && e.IsVisible == true);
            _ = events.Should().Contain(e => e.ActionType == "hide_layer" && e.OverlayId == overlayId && e.TargetId == "layer-2" && e.IsVisible == false);
            _ = events.Should().Contain(e => e.ActionType == "toggle_component" && e.OverlayId == overlayId && e.TargetId == "comp-1" && e.IsVisible == false);
            _ = events.Should().Contain(e => e.ActionType == "trigger_custom_alert" && e.OverlayId == overlayId && e.IsTest);
            _ = events.Should().Contain(e => e.ActionType == "skip_alert" && e.OverlayId == overlayId);

            _ = harness.OverlayDispatcher.DispatchedMessages.Should().Contain(["Test Custom Alert", "Queued One"]);
            _ = (await harness.QueueService.GetItemsAsync(harness.WorkspaceId, AnnouncementItemStatus.Queued, ct)).Should().BeEmpty();
            _ = (await harness.QueueService.GetItemsAsync(harness.WorkspaceId, AnnouncementItemStatus.Completed, ct))
                .Should().ContainSingle(x => x.ItemId == queued1.ItemId);
        }
    }

    #endregion

    private sealed class RecordingOverlayAlertDispatcher : IOverlayAlertDispatcher
    {
        public List<string> DispatchedMessages { get; } = [];

        public ValueTask DispatchAlertAsync(
            Guid workspaceId,
            string file,
            double durationSeconds = 5,
            double volume = 1,
            string? css = null,
            string? message = null,
            CancellationToken cancellationToken = default)
        {
            this.DispatchedMessages.Add(message ?? file);
            return ValueTask.CompletedTask;
        }

        public ValueTask DispatchAlertTextAsync(
            Guid workspaceId,
            string message,
            double durationSeconds = 5,
            string? css = null,
            CancellationToken cancellationToken = default)
        {
            this.DispatchedMessages.Add(message);
            return ValueTask.CompletedTask;
        }

        public ValueTask DispatchSoundAsync(
            Guid workspaceId,
            string hook,
            double volume = 1,
            CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
    }

    private sealed class AlertCommandHarness : IAsyncDisposable
    {
        private readonly ServiceProvider _services;
        private readonly InMemoryEventBus _eventBus;
        private readonly CommandAstCache _astCache;

        public Guid WorkspaceId { get; } = Guid.NewGuid();
        public Guid ModeratorGroupId { get; } = Guid.NewGuid();
        public RecordingOverlayAlertDispatcher OverlayDispatcher { get; } = new();
        public CommandTestHarness.RecordingOutboundChatDispatcher Outbound { get; } = new();
        public InMemoryAnnouncementQueueService QueueService { get; }
        public TimedAnnouncementQueueScheduler Scheduler { get; }
        public CommandTestHarness.InMemoryPermissionStore PermissionStore { get; } = new();
        public PermissionService PermissionService { get; }
        public CommandDispatcher Dispatcher { get; }

        public AlertCommandHarness(FakeTimeProvider fakeTime)
        {
            this._eventBus = new InMemoryEventBus(NullLogger<InMemoryEventBus>.Instance);
            this.PermissionStore.Workspaces[this.WorkspaceId] = new Workspace
            {
                Id = this.WorkspaceId,
                OwnerUserId = Guid.NewGuid(),
                Name = "Alert Command Test Workspace",
                PrimaryPlatformId = "twitch",
            };

            PermissionGroup modGroup = new()
            {
                Id = this.ModeratorGroupId,
                WorkspaceId = this.WorkspaceId,
                Name = "Moderators",
                MappedPlatformDesignation = "Moderator",
            };
            this.PermissionStore.WorkspaceGroups[modGroup.Id] = modGroup;
            this.PermissionStore.Grants.Add(new PermissionGrant { Id = Guid.NewGuid(), GroupId = modGroup.Id, PermissionKey = BuiltInPermissionKeys.UiOverlaysPanic, State = PermissionState.Allow });
            this.PermissionStore.Grants.Add(new PermissionGrant { Id = Guid.NewGuid(), GroupId = modGroup.Id, PermissionKey = BuiltInPermissionKeys.UiOverlaysQueueManage, State = PermissionState.Allow });
            this.PermissionStore.Grants.Add(new PermissionGrant { Id = Guid.NewGuid(), GroupId = modGroup.Id, PermissionKey = BuiltInPermissionKeys.UiOverlaysView, State = PermissionState.Allow });
            this.PermissionStore.Grants.Add(new PermissionGrant { Id = Guid.NewGuid(), GroupId = modGroup.Id, PermissionKey = BuiltInPermissionKeys.UiOverlaysQueueModerate, State = PermissionState.Allow });

            this.QueueService = new InMemoryAnnouncementQueueService(this.OverlayDispatcher, this.Outbound, fakeTime, eventBus: this._eventBus);
            this.Scheduler = new TimedAnnouncementQueueScheduler(this.QueueService, fakeTime);

            ServiceCollection sc = new();
            _ = sc.AddHybridCache();
            _ = sc.AddSingleton<IPermissionService>(sp => new PermissionService(
                this.PermissionStore,
                new PermissionRegistry(),
                sp.GetRequiredService<HybridCache>(),
                this._eventBus));
            _ = sc.AddSingleton<IAnnouncementQueueService>(this.QueueService);
            _ = sc.AddSingleton<ITimedAnnouncementQueueScheduler>(this.Scheduler);
            this._services = sc.BuildServiceProvider();

            this.PermissionService = (PermissionService)this._services.GetRequiredService<IPermissionService>();

            AlertCommandHandler handler = new(
                this.PermissionService,
                this.QueueService,
                this.Scheduler,
                localizer: null,
                fakeTime);

            BuiltInCommandRegistry registry = new([handler]);
            CommandTestHarness.InMemoryCommandRepository commandRepo = new();
            TagRegistry tagRegistry = new(CoreTagRegistryFactory.CreateDefaultHandlers());
            this._astCache = new CommandAstCache(tagRegistry);

            this.Dispatcher = new CommandDispatcher(
                registry,
                this._astCache,
                new CommandCooldownTracker(fakeTime),
                tagRegistry,
                timeProvider: fakeTime,
                scopeFactory: this._services.GetRequiredService<IServiceScopeFactory>(),
                serviceProvider: this._services,
                commandRepository: commandRepo,
                outboundDispatcher: this.Outbound);
        }

        public ValueTask<CommandDispatchResult> DispatchAsync(
            string trigger,
            IReadOnlyList<string> args,
            string rawArgs,
            PlatformUserDesignations designations,
            CancellationToken cancellationToken)
        {
            ChatCommand cmd = CommandTestHarness.CreateChatCommand(
                trigger,
                args,
                rawArgs,
                userId: "user-1",
                username: "moduser",
                designations: designations,
                workspaceId: this.WorkspaceId);
            return this.Dispatcher.DispatchAsync(cmd, cancellationToken);
        }

        public async ValueTask DisposeAsync()
        {
            this.Dispatcher.Dispose();
            this._astCache.Dispose();
            this.Scheduler.Dispose();
            this._eventBus.Dispose();
            await this._services.DisposeAsync().ConfigureAwait(false);
        }
    }

    private sealed class OverlayActionHarness : IAsyncDisposable
    {
        private readonly ServiceProvider _services;

        public Guid WorkspaceId { get; } = Guid.NewGuid();
        public Guid ModeratorGroupId { get; } = Guid.NewGuid();
        public RecordingOverlayAlertDispatcher OverlayDispatcher { get; } = new();
        public CommandTestHarness.RecordingOutboundChatDispatcher Outbound { get; } = new();
        public InMemoryEventBus EventBus { get; } = new(NullLogger<InMemoryEventBus>.Instance);
        public InMemoryAnnouncementQueueService QueueService { get; }
        public ActionFlowRunner FlowRunner { get; }

        public OverlayActionHarness(FakeTimeProvider fakeTime)
        {
            this.QueueService = new InMemoryAnnouncementQueueService(this.OverlayDispatcher, this.Outbound, fakeTime, eventBus: this.EventBus);

            ServiceCollection sc = new();
            _ = sc.AddHybridCache();
            _ = sc.AddSingleton<IAnnouncementQueueService>(this.QueueService);
            _ = sc.AddSingleton<IEventBus>(this.EventBus);
            _ = sc.AddSingleton<TimeProvider>(fakeTime);
            this._services = sc.BuildServiceProvider();

            HybridCache cache = this._services.GetRequiredService<HybridCache>();
            CommandTestHarness.InMemoryPermissionStore permStore = new();
            permStore.Workspaces[this.WorkspaceId] = new Workspace
            {
                Id = this.WorkspaceId,
                OwnerUserId = Guid.NewGuid(),
                Name = "Overlay Action Test Workspace",
                PrimaryPlatformId = "twitch",
            };
            PermissionService permissionService = new(permStore, new PermissionRegistry(), cache, this.EventBus);
            TagRegistry tagRegistry = new(CoreTagRegistryFactory.CreateDefaultHandlers());
            ActionBlockCatalog catalog = new(
                CoreActionBlockCatalogFactory.CreateDefaultActions(),
                CoreActionBlockCatalogFactory.CreateDefaultTriggers(),
                [new CoreActionBlockPredicateProvider()]);

            this.FlowRunner = new ActionFlowRunner(
                new ActionBlockStoreInMemory(),
                catalog,
                tagRegistry,
                new RuntimeExecutionTracker(),
                permissionService,
                this.Outbound,
                scopeFactory: this._services.GetRequiredService<IServiceScopeFactory>(),
                timeProvider: fakeTime);
        }

        public async ValueTask DisposeAsync()
        {
            this.EventBus.Dispose();
            await this._services.DisposeAsync().ConfigureAwait(false);
        }
    }

    private sealed class ActionBlockStoreInMemory : IActionBlockStore
    {
        public ValueTask<WorkspaceActionBlockTask?> GetTaskByIdAsync(Guid workspaceId, Guid taskId, CancellationToken cancellationToken = default) => ValueTask.FromResult<WorkspaceActionBlockTask?>(null);
        public ValueTask<WorkspaceActionBlockTask?> GetTaskByNameAsync(Guid workspaceId, string name, CancellationToken cancellationToken = default) => ValueTask.FromResult<WorkspaceActionBlockTask?>(null);
        public ValueTask<WorkspaceActionBlockTask> UpsertTaskAsync(WorkspaceActionBlockTask task, CancellationToken cancellationToken = default) => ValueTask.FromResult(task);
        public ValueTask<bool> DeleteTaskAsync(Guid workspaceId, Guid taskId, CancellationToken cancellationToken = default) => ValueTask.FromResult(false);
        public ValueTask<WorkspaceActionBlockProfile?> GetProfileByIdAsync(Guid workspaceId, Guid profileId, CancellationToken cancellationToken = default) => ValueTask.FromResult<WorkspaceActionBlockProfile?>(null);
        public ValueTask<WorkspaceActionBlockProfile?> GetProfileByNameAsync(Guid workspaceId, string name, CancellationToken cancellationToken = default) => ValueTask.FromResult<WorkspaceActionBlockProfile?>(null);
        public ValueTask<WorkspaceActionBlockProfile> UpsertProfileAsync(WorkspaceActionBlockProfile profile, CancellationToken cancellationToken = default) => ValueTask.FromResult(profile);
        public ValueTask<bool> DeleteProfileAsync(Guid workspaceId, Guid profileId, CancellationToken cancellationToken = default) => ValueTask.FromResult(false);
        public ValueTask<IReadOnlyList<WorkspaceActionBlockTask>> GetTasksAsync(Guid workspaceId, CancellationToken cancellationToken = default) => ValueTask.FromResult<IReadOnlyList<WorkspaceActionBlockTask>>([]);
        public ValueTask<IReadOnlyList<WorkspaceActionBlockProfile>> GetProfilesAsync(Guid workspaceId, CancellationToken cancellationToken = default) => ValueTask.FromResult<IReadOnlyList<WorkspaceActionBlockProfile>>([]);
        public ValueTask<IReadOnlyList<WorkspaceActionBlockProfile>> GetAllProfilesAsync(CancellationToken cancellationToken = default) => ValueTask.FromResult<IReadOnlyList<WorkspaceActionBlockProfile>>([]);
        public ValueTask<bool> SetProfileEnabledAsync(Guid workspaceId, Guid profileId, bool isEnabled, CancellationToken cancellationToken = default) => ValueTask.FromResult(false);
    }
}
