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
using StreamActions.Core.Entities.Permissions;
using StreamActions.Core.Entities.Workspaces;
using StreamActions.Core.Events;
using StreamActions.Core.Messaging;
using StreamActions.Core.Permissions;
using StreamActions.Core.Platforms;
using StreamActions.Core.Templates;
using StreamActions.Core.Tests.Commands;
using StreamActions.Core.Workspaces;
using System.Collections.Concurrent;
using System.Text.Json;
using Xunit;

namespace StreamActions.Core.Tests.Actions;

public sealed class ActionFlowEngineTests
{
    #region Serialization

    [Fact]
    [Trait("Member", "ActionBlockJson")]
    public void ActionBlockJsonWhenRoundTrippingAllPolymorphicTypesPreservesTypesAndProperties()
    {
        Guid subTaskId = Guid.CreateVersion7();
        Guid profileId = Guid.CreateVersion7();
        Guid scriptId = Guid.CreateVersion7();

        List<ActionBlock> blocks =
        [
            new SendMessageActionBlock("Hello {sender}", TargetScope: OutboundTargetScope.AllActiveStreamPlatforms) { IsEnabled = false },
            new DelayActionBlock(250, "{var delayMs}"),
            new SetVariableActionBlock("greeting", "hi {sender}")
            {
                InlineCondition = new ActionBlockConditionGroup([new("Stream.IsOnline", ActionBlockComparisonOperator.Equals, "true")]),
            },
            new IfActionBlock(
                new ActionBlockConditionGroup([new("{var greeting}", ActionBlockComparisonOperator.Contains, "hi")]),
                ThenBlocks: [new PerformTaskActionBlock(subTaskId, new Dictionary<string, string> { ["arg1"] = "val1" }, "sub")],
                ElseBlocks: [new EnableProfileActionBlock(profileId)]),
            new DisableProfileActionBlock(profileId),
            new PlatformActionBlock("core.kv.set", new Dictionary<string, string> { ["key"] = "k", ["value"] = "v" }, "outVar"),
            new RunJsActionBlock(scriptId, "onTrigger", new Dictionary<string, string> { ["x"] = "1" }, "jsOut"),
        ];

        string json = JsonSerializer.Serialize<IReadOnlyList<ActionBlock>>(blocks, ActionBlockJson.Default);
        List<ActionBlock>? roundTripped = JsonSerializer.Deserialize<List<ActionBlock>>(json, ActionBlockJson.Default);

        _ = roundTripped.Should().NotBeNull();
        _ = roundTripped!.Should().HaveCount(7);
        _ = roundTripped[0].Should().BeOfType<SendMessageActionBlock>().Which.IsEnabled.Should().BeFalse();
        _ = roundTripped[2].Should().BeOfType<SetVariableActionBlock>().Which.InlineCondition.Should().NotBeNull();
        _ = roundTripped[3].Should().BeOfType<IfActionBlock>();
        _ = ((IfActionBlock)roundTripped[3]).ThenBlocks[0].Should().BeOfType<PerformTaskActionBlock>().Which.TargetTaskId.Should().Be(subTaskId);
        _ = ((IfActionBlock)roundTripped[3]).ElseBlocks![0].Should().BeOfType<EnableProfileActionBlock>().Which.TargetProfileId.Should().Be(profileId);
        _ = roundTripped[4].Should().BeOfType<DisableProfileActionBlock>().Which.TargetProfileId.Should().Be(profileId);
        _ = roundTripped[5].Should().BeOfType<PlatformActionBlock>().Which.ActionId.Should().Be("core.kv.set");
        _ = roundTripped[6].Should().BeOfType<RunJsActionBlock>().Which.ScriptId.Should().Be(scriptId);
    }

    #endregion

    #region ExecuteAsync

    [Fact]
    [Trait("Member", "ExecuteAsync")]
    public async Task ExecuteAsyncWhenStepDisabledInlineConditionAndDryRunTracksTraceAndPropagatesVariables()
    {
        using ActionBlockTestRig rig = new();
        Guid workspaceId = CommandTestHarness.DefaultWorkspaceId;

        WorkspaceActionBlockTask draftTask = new()
        {
            Id = Guid.CreateVersion7(),
            WorkspaceId = workspaceId,
            Name = "DryRun Flow",
            InputParameters = [new("user", "User")],
            Blocks =
            [
                new SetVariableActionBlock("tier", "3"),
                new SendMessageActionBlock("Disabled step") { IsEnabled = false },
                new SendMessageActionBlock("Skipped inline")
                {
                    InlineCondition = new ActionBlockConditionGroup([new("{var tier}", ActionBlockComparisonOperator.Equals, "1")]),
                },
                new IfActionBlock(
                    new ActionBlockConditionGroup([new("{var tier}", ActionBlockComparisonOperator.GreaterThanOrEqual, "2")]),
                    ThenBlocks: [new SendMessageActionBlock("Welcome {var user} at tier {var tier}!")],
                    ElseBlocks: [new SendMessageActionBlock("Fallback")]),
            ],
        };

        ActionExecutionTrace trace = await rig.FlowRunner.ExecuteAsync(
            new ActionExecutionRequest
            {
                WorkspaceId = workspaceId,
                TaskOverride = draftTask,
                DryRun = true,
                InitialVariables = new Dictionary<string, string> { ["user"] = "bob" },
            },
            TestContext.Current.CancellationToken);

        _ = trace.Succeeded.Should().BeTrue();
        _ = trace.DryRunOutboundMessages.Should().ContainSingle().Which.Message.Should().Be("Welcome bob at tier 3!");
        _ = rig.SentOutboundMessages.Should().BeEmpty();
        _ = trace.Steps.Should().Contain(s => s.Status == ActionStepExecutionStatus.SkippedDisabled);
        _ = trace.Steps.Should().Contain(s => s.Status == ActionStepExecutionStatus.SkippedCondition);
        _ = trace.FinalVariables["tier"].Should().Be("3");
    }

    [Fact]
    [Trait("Member", "ExecuteAsync")]
    public async Task ExecuteAsyncWhenPerformTaskRecursesPastMaxTaskCallDepthThrowsRecursionLimitException()
    {
        using ActionBlockTestRig rig = new();
        Guid workspaceId = CommandTestHarness.DefaultWorkspaceId;
        Guid taskAId = Guid.CreateVersion7();
        Guid taskBId = Guid.CreateVersion7();

        _ = await rig.ActionBlockStore.UpsertTaskAsync(new WorkspaceActionBlockTask
        {
            Id = taskAId,
            WorkspaceId = workspaceId,
            Name = "Task A",
            Blocks = [new PerformTaskActionBlock(taskBId, new Dictionary<string, string>())],
        }, TestContext.Current.CancellationToken);

        _ = await rig.ActionBlockStore.UpsertTaskAsync(new WorkspaceActionBlockTask
        {
            Id = taskBId,
            WorkspaceId = workspaceId,
            Name = "Task B",
            Blocks = [new PerformTaskActionBlock(taskAId, new Dictionary<string, string>())],
        }, TestContext.Current.CancellationToken);

        Func<Task> act = async () => _ = await rig.FlowRunner.ExecuteAsync(
            new ActionExecutionRequest { WorkspaceId = workspaceId, TaskId = taskAId },
            TestContext.Current.CancellationToken).ConfigureAwait(true);

        _ = await act.Should().ThrowAsync<ActionFlowRecursionLimitException>();
    }

    [Fact]
    [Trait("Member", "ExecuteAsync")]
    public async Task ExecuteAsyncWhenProfileRenamedEnableAndDisableBlocksStillResolveByGuid()
    {
        using ActionBlockTestRig rig = new();
        Guid workspaceId = CommandTestHarness.DefaultWorkspaceId;
        Guid profileId = Guid.CreateVersion7();
        Guid taskId = Guid.CreateVersion7();

        WorkspaceActionBlockProfile profile = await rig.ActionBlockStore.UpsertProfileAsync(new WorkspaceActionBlockProfile
        {
            Id = profileId,
            WorkspaceId = workspaceId,
            Name = "Original Profile Name",
            IsEnabled = false,
            AttachedTaskId = taskId,
        }, TestContext.Current.CancellationToken);

        profile.Name = "Renamed Profile Name";
        _ = await rig.ActionBlockStore.UpsertProfileAsync(profile, TestContext.Current.CancellationToken);

        WorkspaceActionBlockTask controllerTask = await rig.ActionBlockStore.UpsertTaskAsync(new WorkspaceActionBlockTask
        {
            Id = taskId,
            WorkspaceId = workspaceId,
            Name = "Controller",
            Blocks = [new EnableProfileActionBlock(profileId)],
        }, TestContext.Current.CancellationToken);

        _ = await rig.FlowRunner.ExecuteAsync(
            new ActionExecutionRequest { WorkspaceId = workspaceId, TaskId = controllerTask.Id },
            TestContext.Current.CancellationToken);

        WorkspaceActionBlockProfile? afterEnable = await rig.ActionBlockStore.GetProfileByIdAsync(workspaceId, profileId, TestContext.Current.CancellationToken);
        _ = afterEnable!.IsEnabled.Should().BeTrue();

        controllerTask.Blocks = [new DisableProfileActionBlock(profileId)];
        _ = await rig.ActionBlockStore.UpsertTaskAsync(controllerTask, TestContext.Current.CancellationToken);

        _ = await rig.FlowRunner.ExecuteAsync(
            new ActionExecutionRequest { WorkspaceId = workspaceId, TaskId = controllerTask.Id },
            TestContext.Current.CancellationToken);

        WorkspaceActionBlockProfile? afterDisable = await rig.ActionBlockStore.GetProfileByIdAsync(workspaceId, profileId, TestContext.Current.CancellationToken);
        _ = afterDisable!.IsEnabled.Should().BeFalse();
    }

    [Fact]
    [Trait("Member", "ExecuteAsync")]
    public async Task ExecuteAsyncWhenDelayExceedsMaxRuntimeQuotaCancelsDeterministicallyWithFakeTimeProvider()
    {
        FakeTimeProvider fakeTime = new(new DateTimeOffset(2026, 6, 1, 12, 0, 0, TimeSpan.Zero));
        using ActionBlockTestRig rig = new(fakeTime);
        Guid workspaceId = CommandTestHarness.DefaultWorkspaceId;

        // Assign two Tier 1 global groups: baseline (15s) and pro (20s) -> MAX resolution gives 20s.
        await rig.AddGlobalGroupForWorkspaceAsync(workspaceId, new PermissionGroup
        {
            Id = Guid.CreateVersion7(),
            Name = "Plan A",
            MaxActionBlockFlowRuntimeSeconds = 10,
            MaxActionBlocksPerFlow = 25,
        });
        await rig.AddGlobalGroupForWorkspaceAsync(workspaceId, new PermissionGroup
        {
            Id = Guid.CreateVersion7(),
            Name = "Plan B",
            MaxActionBlockFlowRuntimeSeconds = 20,
            MaxActionBlocksPerFlow = 50,
        });

        WorkspaceResourceQuotas effectiveQuotas = await rig.PermissionService
            .GetEffectiveResourceQuotasAsync(workspaceId, TestContext.Current.CancellationToken);
        _ = effectiveQuotas.EffectiveMaxActionBlockFlowRuntimeSeconds.Should().Be(20);
        _ = effectiveQuotas.EffectiveMaxActionBlocksPerFlow.Should().Be(50);

        WorkspaceActionBlockTask longSleepTask = await rig.ActionBlockStore.UpsertTaskAsync(new WorkspaceActionBlockTask
        {
            Id = Guid.CreateVersion7(),
            WorkspaceId = workspaceId,
            Name = "Sleep Task",
            Blocks = [new DelayActionBlock(30_000)],
        }, TestContext.Current.CancellationToken);

        Task<ActionExecutionTrace> running = rig.FlowRunner.ExecuteAsync(
            new ActionExecutionRequest { WorkspaceId = workspaceId, TaskId = longSleepTask.Id },
            TestContext.Current.CancellationToken).AsTask();

        // Wait until tracker registers the running flow before advancing FakeTimeProvider.
        Guid registeredId = await WaitForRunningFlowAsync(
            rig.ExecutionTracker,
            workspaceId,
            TestContext.Current.CancellationToken).ConfigureAwait(true);
        _ = registeredId.Should().NotBe(Guid.Empty);

        fakeTime.Advance(TimeSpan.FromSeconds(21));
        ActionExecutionTrace trace = await running.ConfigureAwait(true);

        _ = trace.Succeeded.Should().BeFalse();
        _ = trace.FailureReason.Should().Contain("MaxActionBlockFlowRuntimeSeconds (20s)");
    }

    [Fact]
    [Trait("Member", "TerminateFlowAsync")]
    public async Task TerminateFlowAsyncWhenFlowIsRunningCancelsActiveFlowImmediately()
    {
        FakeTimeProvider fakeTime = new(new DateTimeOffset(2026, 6, 1, 12, 0, 0, TimeSpan.Zero));
        using ActionBlockTestRig rig = new(fakeTime);
        Guid workspaceId = CommandTestHarness.DefaultWorkspaceId;

        WorkspaceActionBlockTask task = await rig.ActionBlockStore.UpsertTaskAsync(new WorkspaceActionBlockTask
        {
            Id = Guid.CreateVersion7(),
            WorkspaceId = workspaceId,
            Name = "Cancellable Flow",
            Blocks = [new DelayActionBlock(10_000)],
        }, TestContext.Current.CancellationToken);

        Task<ActionExecutionTrace> running = rig.FlowRunner.ExecuteAsync(
            new ActionExecutionRequest { WorkspaceId = workspaceId, TaskId = task.Id },
            TestContext.Current.CancellationToken).AsTask();

        Guid executionId = await WaitForRunningFlowAsync(
            rig.ExecutionTracker,
            workspaceId,
            TestContext.Current.CancellationToken).ConfigureAwait(true);

        _ = executionId.Should().NotBe(Guid.Empty);
        bool terminated = await rig.ExecutionTracker.TerminateFlowAsync(executionId, TestContext.Current.CancellationToken);
        _ = terminated.Should().BeTrue();

        ActionExecutionTrace trace = await running.ConfigureAwait(true);
        _ = trace.Succeeded.Should().BeFalse();
        _ = trace.FailureReason.Should().Contain("Task Manager");
    }

    #endregion

    #region WorkspaceResourceQuotas

    [Fact]
    [Trait("Member", "ResolveEffective")]
    public async Task ResolveEffectiveResolvesMaxClearScriptBurstRamBytesIndependentlyAndFallsBackToDefault()
    {
        WorkspaceResourceQuotas defaultsOnly = WorkspaceResourceQuotas.ResolveEffective([new WorkspaceResourceQuotas()]);
        _ = defaultsOnly.EffectiveMaxClearScriptBurstRamBytes.Should().Be(WorkspaceResourceQuotas.DefaultMaxClearScriptBurstRamBytes);

        WorkspaceResourceQuotas legacyThreeArg = new(MaxClearScriptTotalRamBytes: 4L * 1024L * 1024L, MaxActionBlocksPerFlow: 10, MaxActionBlockFlowRuntimeSeconds: 5);
        _ = legacyThreeArg.EffectiveMaxClearScriptBurstRamBytes.Should().Be(WorkspaceResourceQuotas.DefaultMaxClearScriptBurstRamBytes);

        FakeTimeProvider fakeTime = new(new DateTimeOffset(2026, 6, 1, 12, 0, 0, TimeSpan.Zero));
        using ActionBlockTestRig rig = new(fakeTime);
        Guid workspaceId = CommandTestHarness.DefaultWorkspaceId;

        await rig.AddGlobalGroupForWorkspaceAsync(workspaceId, new PermissionGroup
        {
            Id = Guid.CreateVersion7(),
            Name = "Burst Plan Low",
            MaxClearScriptTotalRamBytes = 32L * 1024L * 1024L,
            MaxClearScriptBurstRamBytes = 4L * 1024L * 1024L,
        });
        await rig.AddGlobalGroupForWorkspaceAsync(workspaceId, new PermissionGroup
        {
            Id = Guid.CreateVersion7(),
            Name = "Burst Plan High",
            MaxClearScriptTotalRamBytes = 16L * 1024L * 1024L,
            MaxClearScriptBurstRamBytes = 12L * 1024L * 1024L,
        });

        WorkspaceResourceQuotas effective = await rig.PermissionService
            .GetEffectiveResourceQuotasAsync(workspaceId, TestContext.Current.CancellationToken);

        _ = effective.EffectiveMaxClearScriptTotalRamBytes.Should().Be(32L * 1024L * 1024L);
        _ = effective.EffectiveMaxClearScriptBurstRamBytes.Should().Be(12L * 1024L * 1024L);
    }

    #endregion

    #region RuntimeExecutionTracker

    [Fact]
    [Trait("Member", "RecordScriptBurstReclaim")]
    public void RuntimeExecutionTrackerTracksBurstReclaimsShedCountsAndGlobalSummary()
    {
        RuntimeExecutionTracker tracker = new();
        Guid workspaceId = Guid.CreateVersion7();
        Guid scriptId = Guid.CreateVersion7();
        DateTimeOffset now = new(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);

        tracker.RegisterScriptIsolate(
            workspaceId,
            scriptId,
            () => new LoadedScriptInstanceInfo(
                Guid.CreateVersion7(),
                workspaceId,
                scriptId,
                "scripts/test.js",
                Core.Scripting.ScriptLifecycleMode.EventOnDemand,
                1024L * 1024L,
                16L * 1024L * 1024L,
                TimeSpan.FromMilliseconds(50),
                [],
                [],
                now,
                now,
                WorkspaceBurstRamQuotaBytes: 8L * 1024L * 1024L),
            _ => ValueTask.CompletedTask);

        tracker.RecordScriptBurstReclaim(workspaceId, scriptId);
        tracker.RecordScriptBurstReclaim(workspaceId, scriptId);
        tracker.RecordScriptMemoryPressureShed(workspaceId, scriptId, "High watermark");

        LoadedScriptInstanceInfo scriptSnapshot = tracker.GetLoadedScripts(workspaceId).Should().ContainSingle().Subject;
        _ = scriptSnapshot.BurstReclaimCount.Should().Be(2);
        _ = scriptSnapshot.MemoryPressureShedCount.Should().Be(1);

        WorkspaceRuntimeSummary summary = tracker.GetWorkspaceSummaries().Should().ContainSingle().Subject;
        _ = summary.BurstRamQuotaBytes.Should().Be(8L * 1024L * 1024L);
        _ = summary.TotalBurstReclaimCount.Should().Be(2);
        _ = summary.TotalShedCount.Should().Be(1);

        GlobalClearScriptRuntimeSummary global = new(
            TotalUsedHeapBytes: 1024L * 1024L,
            GlobalCapBytes: 64L * 1024L * 1024L,
            ProcessMemoryLoadBytes: 500L * 1024L * 1024L,
            TotalAvailableMemoryBytes: 1024L * 1024L * 1024L,
            IsUnderMemoryPressure: true,
            TotalShedCount: 1,
            LastEvaluatedAtUtc: now);
        tracker.UpdateGlobalClearScriptSummary(global);

        _ = tracker.GetGlobalClearScriptSummary().Should().Be(global);
    }

    [Fact]
    [Trait("Member", "RecordScriptTimeout")]
    public void RuntimeExecutionTrackerAggregatesActiveCpuTimeoutsAndPreservesTotalTimeoutsAfterUnload()
    {
        RuntimeExecutionTracker tracker = new();
        Guid workspaceId = Guid.CreateVersion7();
        Guid scriptAId = Guid.CreateVersion7();
        Guid scriptBId = Guid.CreateVersion7();
        DateTimeOffset loadedAt = new(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);
        DateTimeOffset timeoutAt = loadedAt.AddSeconds(5);

        tracker.RegisterScriptIsolate(
            workspaceId,
            scriptAId,
            () => new LoadedScriptInstanceInfo(
                Guid.CreateVersion7(),
                workspaceId,
                scriptAId,
                "scripts/a.js",
                Core.Scripting.ScriptLifecycleMode.EventOnDemand,
                1024L,
                16L * 1024L * 1024L,
                TimeSpan.FromMilliseconds(200),
                [],
                [],
                loadedAt,
                timeoutAt,
                RecentActiveCpuPercent: 32.5),
            _ => ValueTask.CompletedTask);

        tracker.RegisterScriptIsolate(
            workspaceId,
            scriptBId,
            () => new LoadedScriptInstanceInfo(
                Guid.CreateVersion7(),
                workspaceId,
                scriptBId,
                "scripts/b.js",
                Core.Scripting.ScriptLifecycleMode.PermanentResident,
                2048L,
                16L * 1024L * 1024L,
                TimeSpan.FromMilliseconds(500),
                [],
                [],
                loadedAt,
                loadedAt,
                RecentActiveCpuPercent: 47.5),
            _ => ValueTask.CompletedTask);

        tracker.RecordScriptTimeout(workspaceId, scriptAId, timeoutAt);
        tracker.RecordScriptTimeout(workspaceId, scriptAId, timeoutAt.AddSeconds(2));

        IReadOnlyList<LoadedScriptInstanceInfo> loaded = tracker.GetLoadedScripts(workspaceId);
        _ = loaded.Should().HaveCount(2);

        LoadedScriptInstanceInfo snapshotA = loaded.Single(s => s.ScriptId == scriptAId);
        _ = snapshotA.RecentActiveCpuPercent.Should().Be(32.5);
        _ = snapshotA.TimeoutCount.Should().Be(2);
        _ = snapshotA.LastTimeoutAtUtc.Should().Be(timeoutAt.AddSeconds(2));

        LoadedScriptInstanceInfo snapshotB = loaded.Single(s => s.ScriptId == scriptBId);
        _ = snapshotB.RecentActiveCpuPercent.Should().Be(47.5);
        _ = snapshotB.TimeoutCount.Should().Be(0);
        _ = snapshotB.LastTimeoutAtUtc.Should().BeNull();

        WorkspaceRuntimeSummary summaryBeforeUnload = tracker.GetWorkspaceSummaries().Should().ContainSingle().Subject;
        _ = summaryBeforeUnload.AggregateActiveCpuPercent.Should().BeApproximately(80.0, 0.001);
        _ = summaryBeforeUnload.TotalTimeoutCount.Should().Be(2);

        tracker.UnregisterScriptIsolate(workspaceId, scriptAId);
        tracker.UnregisterScriptIsolate(workspaceId, scriptBId);

        _ = tracker.GetLoadedScripts(workspaceId).Should().BeEmpty();
        WorkspaceRuntimeSummary summaryAfterUnload = tracker.GetWorkspaceSummaries().Should().ContainSingle().Subject;
        _ = summaryAfterUnload.LoadedScriptCount.Should().Be(0);
        _ = summaryAfterUnload.AggregateActiveCpuPercent.Should().Be(0.0);
        _ = summaryAfterUnload.TotalTimeoutCount.Should().Be(2);
    }

    #endregion

    #region DryRunInterception

    /// <summary>
    /// Verifies that <see cref="ActionFlowRunner"/> evaluates outbound interceptors in <c>DryRun</c> mode,
    /// populates <see cref="ActionExecutionTrace.DryRunInterceptions"/>, only adds <c>Allow</c>/<c>Modify</c> outputs to <see cref="ActionExecutionTrace.DryRunOutboundMessages"/>,
    /// passes an empty <c>ChannelId</c> for cross-platform <see cref="OutboundTargetScope.SpecificPlatform"/>, and tags <see cref="OutboundChatMessageSource.ActionBlock"/>.
    /// </summary>
    [Fact]
    [Trait("Member", "DryRunInterception")]
    public async Task ExecuteAsyncDryRunWithInterceptionEvaluatorPopulatesPreviewsAndFiltersMessagesWithoutDispatch()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using ActionBlockTestRig rig = new();
        Guid workspaceId = CommandTestHarness.DefaultWorkspaceId;

        FakeTimeProvider timeProvider = new(new DateTimeOffset(2026, 12, 1, 12, 0, 0, TimeSpan.Zero));
        RecordingDryRunPlatform twitch = new("twitch");
        RecordingDryRunPlatform youtube = new("youtube");
        DefaultStreamStatusProvider statusProvider = new();
        statusProvider.SetPlatformStatus(workspaceId, "twitch", isLive: true);
        statusProvider.SetPlatformStatus(workspaceId, "youtube", isLive: true);

        rig.PermissionStore.Workspaces[workspaceId] = new Workspace
        {
            Id = workspaceId,
            OwnerUserId = CommandTestHarness.DefaultOwnerUserId,
            Name = "Simulcast Workspace",
            Slug = "sim",
            PrimaryPlatformId = "youtube",
        };

        StubDryRunWorkspaceStore workspaceStore = new(
        [
            new WorkspacePlatform { WorkspaceId = workspaceId, PlatformId = "youtube", Role = PlatformRole.Primary, PlatformChannelId = "yt-1" },
            new WorkspacePlatform { WorkspaceId = workspaceId, PlatformId = "twitch", Role = PlatformRole.SimulcastPeer, PlatformChannelId = "tw-resolved" },
        ]);

        List<OutboundChatInterceptionContext> observedContexts = [];
        DelegateChatInterceptor twitchInterceptor = new("twitch", ctx =>
        {
            observedContexts.Add(ctx);
            return !ctx.IsDryRun
                ? throw new InvalidOperationException("DryRun flag must be true.")
                : ctx.Message switch
                {
                    "/me cheers" => OutboundChatInterceptionResult.Modify("\u0001ACTION cheers\u0001", "Converted /me", "twitch.test"),
                    "/ban troll" => OutboundChatInterceptionResult.Cancel("[DryRun] Would redirect '/ban' to Twitch Helix", "twitch.test"),
                    "/raid other" => OutboundChatInterceptionResult.Reject("Rejected during simulcast", "twitch.test"),
                    _ => OutboundChatInterceptionResult.Allow(),
                };
        });

        using OutboundChatDispatcher dispatcher = new(
            [twitch, youtube],
            statusProvider,
            timeProvider,
            NullLogger<OutboundChatDispatcher>.Instance,
            workspaceStore,
            interceptors: [twitchInterceptor]);

        ActionFlowRunner runner = new(
            rig.ActionBlockStore,
            rig.Catalog,
            new TagRegistry(CoreTagRegistryFactory.CreateDefaultHandlers()),
            rig.ExecutionTracker,
            rig.PermissionService,
            dispatcher,
            statusProvider,
            timeProvider: timeProvider,
            outboundInterceptionEvaluator: dispatcher);

        PlatformUserIdentity actor = new("youtube", "yt-mod", "ModUser", PlatformUserDesignations.Moderator);
        WorkspaceActionBlockTask task = new()
        {
            Id = Guid.CreateVersion7(),
            WorkspaceId = workspaceId,
            Name = "Targeted Commands",
            Blocks =
            [
                new SendMessageActionBlock("plain msg", PlatformId: "twitch", TargetScope: OutboundTargetScope.SpecificPlatform),
                new SendMessageActionBlock("/me cheers", PlatformId: "twitch", TargetScope: OutboundTargetScope.SpecificPlatform),
                new SendMessageActionBlock("/ban troll", PlatformId: "twitch", TargetScope: OutboundTargetScope.SpecificPlatform),
                new SendMessageActionBlock("/raid other", TargetScope: OutboundTargetScope.AllActiveStreamPlatforms),
            ],
        };

        ActionExecutionTrace trace = await runner.ExecuteAsync(
            new ActionExecutionRequest
            {
                WorkspaceId = workspaceId,
                TaskOverride = task,
                PlatformId = "youtube",
                ChannelId = "yt-1",
                ActorIdentity = actor,
                DryRun = true,
            },
            ct);

        _ = trace.Succeeded.Should().BeTrue();
        _ = twitch.SentCount.Should().Be(0);
        _ = youtube.SentCount.Should().Be(0);

        // 3 SpecificPlatform steps on twitch + 1 AllActiveStreamPlatforms step (youtube=Allow, twitch=Reject) = 5 previews
        _ = trace.DryRunInterceptions.Should().NotBeNull();
        _ = trace.DryRunInterceptions.Should().HaveCount(5);
        _ = trace.DryRunInterceptions[0].Should().BeEquivalentTo(new DryRunOutboundInterceptionPreview("twitch", "tw-resolved", "plain msg", OutboundChatInterceptionAction.Allow));
        _ = trace.DryRunInterceptions[1].Should().BeEquivalentTo(new DryRunOutboundInterceptionPreview("twitch", "tw-resolved", "/me cheers", OutboundChatInterceptionAction.Modify, "\u0001ACTION cheers\u0001", "Converted /me", "twitch.test"));
        _ = trace.DryRunInterceptions[2].Should().BeEquivalentTo(new DryRunOutboundInterceptionPreview("twitch", "tw-resolved", "/ban troll", OutboundChatInterceptionAction.Cancel, null, "[DryRun] Would redirect '/ban' to Twitch Helix", "twitch.test"));
        _ = trace.DryRunInterceptions[3].Action.Should().Be(OutboundChatInterceptionAction.Allow);
        _ = trace.DryRunInterceptions[3].PlatformId.Should().Be("youtube");
        _ = trace.DryRunInterceptions[4].Action.Should().Be(OutboundChatInterceptionAction.Reject);
        _ = trace.DryRunInterceptions[4].PlatformId.Should().Be("twitch");

        // DryRunOutboundMessages only includes Allow and Modify (with modified text).
        _ = trace.DryRunOutboundMessages.Should().HaveCount(3);
        _ = trace.DryRunOutboundMessages[0].Message.Should().Be("plain msg");
        _ = trace.DryRunOutboundMessages[0].ChannelId.Should().Be("tw-resolved");
        _ = trace.DryRunOutboundMessages[0].Source.Should().Be(OutboundChatMessageSource.ActionBlock);
        _ = trace.DryRunOutboundMessages[0].TriggeringActor.Should().Be(actor);
        _ = trace.DryRunOutboundMessages[1].Message.Should().Be("\u0001ACTION cheers\u0001");
        _ = trace.DryRunOutboundMessages[2].PlatformId.Should().Be("youtube");

        // Verify cross-platform SpecificPlatform passed empty ChannelId on OriginalMessage so dispatcher resolved tw-resolved.
        _ = observedContexts[0].OriginalMessage.ChannelId.Should().BeEmpty();
        _ = observedContexts[0].OriginalMessage.Source.Should().Be(OutboundChatMessageSource.ActionBlock);
        _ = observedContexts[0].OriginalMessage.TriggeringActor.Should().Be(actor);
        _ = observedContexts[0].IsSimulcasting.Should().BeTrue();
        _ = observedContexts[0].IsSinglePlatformTarget.Should().BeTrue();
    }

    #endregion

    /// <summary>
    /// Minimal <see cref="IOutboundChatInterceptor"/> delegating to a synchronous callback.
    /// </summary>
    private sealed class DelegateChatInterceptor(
        string platformId,
        Func<OutboundChatInterceptionContext, OutboundChatInterceptionResult> handler) : IOutboundChatInterceptor
    {
        /// <inheritdoc/>
        public string PlatformId { get; } = platformId;

        /// <inheritdoc/>
        public ValueTask<OutboundChatInterceptionResult> InterceptAsync(
            OutboundChatInterceptionContext context,
            CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(handler(context));
    }

    /// <summary>
    /// Minimal <see cref="IChatPlatform"/> counting live sends for dry-run verification.
    /// </summary>
    private sealed class RecordingDryRunPlatform(string platformId) : IChatPlatform
    {
        /// <summary>Gets the number of live sends invoked.</summary>
        public int SentCount { get; private set; }

        /// <inheritdoc/>
        public string PlatformId { get; } = platformId;

        /// <inheritdoc/>
        public string DisplayName => this.PlatformId;

        /// <inheritdoc/>
        public PlatformCapabilities Capabilities => PlatformCapabilities.Chat;

        /// <inheritdoc/>
        public ValueTask ConnectWorkspaceAsync(Guid workspaceId, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc/>
        public ValueTask DisconnectWorkspaceAsync(Guid workspaceId, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc/>
        public ValueTask SendMessageAsync(Guid workspaceId, string channelId, string message, string? replyToMessageId = null, CancellationToken cancellationToken = default)
        {
            this.SentCount++;
            return ValueTask.CompletedTask;
        }
    }

    /// <summary>
    /// Minimal <see cref="IWorkspaceStore"/> returning pre-configured platform attachments.
    /// </summary>
    private sealed class StubDryRunWorkspaceStore(IReadOnlyList<WorkspacePlatform> platforms) : IWorkspaceStore
    {
        /// <inheritdoc/>
        public ValueTask<Workspace?> GetByIdAsync(Guid workspaceId, CancellationToken cancellationToken = default) => ValueTask.FromResult<Workspace?>(null);

        /// <inheritdoc/>
        public ValueTask<Workspace?> GetBySlugAsync(string slug, CancellationToken cancellationToken = default) => ValueTask.FromResult<Workspace?>(null);

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<Workspace>> GetByOwnerAsync(Guid ownerUserId, CancellationToken cancellationToken = default) => ValueTask.FromResult<IReadOnlyList<Workspace>>([]);

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<Workspace>> GetAllAsync(CancellationToken cancellationToken = default) => ValueTask.FromResult<IReadOnlyList<Workspace>>([]);

        /// <inheritdoc/>
        public ValueTask<Workspace> CreateWorkspaceAsync(Workspace workspace, WorkspacePlatform? primaryPlatform = null, CancellationToken cancellationToken = default) => ValueTask.FromResult(workspace);

        /// <inheritdoc/>
        public ValueTask<Workspace> UpdateWorkspaceAsync(Workspace workspace, CancellationToken cancellationToken = default) => ValueTask.FromResult(workspace);

        /// <inheritdoc/>
        public ValueTask<bool> DeleteWorkspaceAsync(Guid workspaceId, CancellationToken cancellationToken = default) => ValueTask.FromResult(false);

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<WorkspacePlatform>> GetPlatformsAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<WorkspacePlatform>>([.. platforms.Where(p => p.WorkspaceId == workspaceId)]);

        /// <inheritdoc/>
        public ValueTask<WorkspacePlatform?> GetPlatformAsync(Guid workspaceId, string platformId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(platforms.FirstOrDefault(p => p.WorkspaceId == workspaceId && string.Equals(p.PlatformId, platformId, StringComparison.OrdinalIgnoreCase)));

        /// <inheritdoc/>
        public ValueTask<WorkspacePlatform> UpsertPlatformAsync(WorkspacePlatform platform, string? plaintextCustomClientSecret = null, CancellationToken cancellationToken = default) => ValueTask.FromResult(platform);

        /// <inheritdoc/>
        public ValueTask<WorkspacePlatform> SetCustomOAuthAppAsync(Guid workspaceId, string platformId, string? clientId, string? clientSecret, Uri? redirectUri = null, bool clearClientSecret = false, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<PlatformOAuthAppCredentials?> GetCustomOAuthAppAsync(Guid workspaceId, string platformId, CancellationToken cancellationToken = default) => ValueTask.FromResult<PlatformOAuthAppCredentials?>(null);

        /// <inheritdoc/>
        public ValueTask<bool> RemovePlatformAsync(Guid workspaceId, string platformId, CancellationToken cancellationToken = default) => ValueTask.FromResult(false);
    }

    private static async Task<Guid> WaitForRunningFlowAsync(
        RuntimeExecutionTracker tracker,
        Guid workspaceId,
        CancellationToken cancellationToken)
    {
        for (int i = 0; i < 1000; i++)
        {
            IReadOnlyList<RunningActionFlowInfo> flows = tracker.GetRunningFlows(workspaceId);
            if (flows.Count > 0)
            {
                return flows[0].ExecutionId;
            }

            await Task.Delay(5, cancellationToken).ConfigureAwait(false);
        }

        return Guid.Empty;
    }
}

internal sealed class ActionBlockTestRig : IDisposable
{
    private readonly ServiceProvider _provider;
    private readonly InMemoryEventBus _eventBus;
    public InMemoryActionBlockStore ActionBlockStore { get; }
    public CommandTestHarness.InMemoryPermissionStore PermissionStore { get; }
    public PermissionService PermissionService { get; }
    public RuntimeExecutionTracker ExecutionTracker { get; } = new();
    public DefaultStreamStatusProvider StreamStatusProvider { get; } = new();
    public ActionBlockCatalog Catalog { get; }
    public ActionFlowRunner FlowRunner { get; }
    public ActionBlockTriggerDispatcher TriggerDispatcher { get; }
    public ActionBlockBindingService BindingService { get; }
    public ConcurrentQueue<OutboundChatMessage> SentOutboundMessages { get; } = new();
    public RecordingOutboundDispatcher OutboundDispatcher { get; }

    public ActionBlockTestRig(TimeProvider? timeProvider = null)
    {
        TimeProvider effectiveTime = timeProvider ?? TimeProvider.System;
        ServiceCollection services = new();
        _ = services.AddHybridCache();
        this._provider = services.BuildServiceProvider();
        HybridCache cache = this._provider.GetRequiredService<HybridCache>();
        this._eventBus = new InMemoryEventBus(NullLogger<InMemoryEventBus>.Instance);
        PermissionRegistry permRegistry = new();

        this.PermissionStore = new CommandTestHarness.InMemoryPermissionStore();
        this.PermissionStore.Workspaces[CommandTestHarness.DefaultWorkspaceId] = new Workspace
        {
            Id = CommandTestHarness.DefaultWorkspaceId,
            OwnerUserId = CommandTestHarness.DefaultOwnerUserId,
            Name = "Test Workspace",
            Slug = "test",
            PrimaryPlatformId = "twitch",
        };

        this.PermissionService = new PermissionService(this.PermissionStore, permRegistry, cache, this._eventBus);
        this.ActionBlockStore = new InMemoryActionBlockStore();
        TagRegistry tagRegistry = new(CoreTagRegistryFactory.CreateDefaultHandlers());
        this.OutboundDispatcher = new RecordingOutboundDispatcher(this.SentOutboundMessages);

        this.Catalog = new ActionBlockCatalog(
            CoreActionBlockCatalogFactory.CreateDefaultActions(),
            CoreActionBlockCatalogFactory.CreateDefaultTriggers());

        this.FlowRunner = new ActionFlowRunner(
            this.ActionBlockStore,
            this.Catalog,
            tagRegistry,
            this.ExecutionTracker,
            this.PermissionService,
            this.OutboundDispatcher,
            this.StreamStatusProvider,
            timeProvider: effectiveTime);

        this.TriggerDispatcher = new ActionBlockTriggerDispatcher(
            this.ActionBlockStore,
            this.FlowRunner,
            tagRegistry,
            this.PermissionService,
            this.StreamStatusProvider,
            timeProvider: effectiveTime);

        this.BindingService = new ActionBlockBindingService(this.ActionBlockStore, this.Catalog);
    }

    public ValueTask AddGlobalGroupForWorkspaceAsync(Guid workspaceId, PermissionGroup group, params PermissionGrant[] grants)
    {
        this.PermissionStore.GlobalGroups[group.Id] = group;
        this.PermissionStore.WorkspaceGlobalAssignments.Add(new WorkspaceGlobalGroupAssignment
        {
            WorkspaceId = workspaceId,
            GlobalGroupId = group.Id,
        });
        foreach (PermissionGrant grant in grants)
        {
            grant.GroupId = group.Id;
            this.PermissionStore.Grants.Add(grant);
        }

        return this.PermissionService.InvalidateWorkspaceAsync(workspaceId, TestContext.Current.CancellationToken);
    }

    public void Dispose()
    {
        this._eventBus.Dispose();
        this._provider.Dispose();
    }

    internal sealed class RecordingOutboundDispatcher(ConcurrentQueue<OutboundChatMessage> queue) : IOutboundChatDispatcher
    {
        public ValueTask EnqueueAsync(OutboundChatMessage message, CancellationToken cancellationToken = default)
        {
            queue.Enqueue(message);
            return ValueTask.CompletedTask;
        }
    }

    internal sealed class InMemoryActionBlockStore : IActionBlockStore
    {
        private readonly ConcurrentDictionary<Guid, WorkspaceActionBlockTask> _tasks = new();
        private readonly ConcurrentDictionary<Guid, WorkspaceActionBlockProfile> _profiles = new();

        public ValueTask<IReadOnlyList<WorkspaceActionBlockTask>> GetTasksAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<WorkspaceActionBlockTask>>([.. this._tasks.Values.Where(t => t.WorkspaceId == workspaceId)]);

        public ValueTask<WorkspaceActionBlockTask?> GetTaskByIdAsync(Guid workspaceId, Guid taskId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._tasks.TryGetValue(taskId, out WorkspaceActionBlockTask? t) && t.WorkspaceId == workspaceId ? t : null);

        public ValueTask<WorkspaceActionBlockTask?> GetTaskByNameAsync(Guid workspaceId, string name, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._tasks.Values.FirstOrDefault(t => t.WorkspaceId == workspaceId && string.Equals(t.Name, name, StringComparison.OrdinalIgnoreCase)));

        public ValueTask<WorkspaceActionBlockTask> UpsertTaskAsync(WorkspaceActionBlockTask task, CancellationToken cancellationToken = default)
        {
            if (task.Id == Guid.Empty)
            {
                task.Id = Guid.CreateVersion7();
            }

            this._tasks[task.Id] = task;
            return ValueTask.FromResult(task);
        }

        public ValueTask<bool> DeleteTaskAsync(Guid workspaceId, Guid taskId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._tasks.TryGetValue(taskId, out WorkspaceActionBlockTask? t) && t.WorkspaceId == workspaceId && this._tasks.TryRemove(taskId, out _));

        public ValueTask<IReadOnlyList<WorkspaceActionBlockProfile>> GetProfilesAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<WorkspaceActionBlockProfile>>([.. this._profiles.Values.Where(p => p.WorkspaceId == workspaceId)]);

        public ValueTask<IReadOnlyList<WorkspaceActionBlockProfile>> GetAllProfilesAsync(CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<WorkspaceActionBlockProfile>>([.. this._profiles.Values]);

        public ValueTask<WorkspaceActionBlockProfile?> GetProfileByIdAsync(Guid workspaceId, Guid profileId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._profiles.TryGetValue(profileId, out WorkspaceActionBlockProfile? p) && p.WorkspaceId == workspaceId ? p : null);

        public ValueTask<WorkspaceActionBlockProfile?> GetProfileByNameAsync(Guid workspaceId, string name, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._profiles.Values.FirstOrDefault(p => p.WorkspaceId == workspaceId && string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase)));

        public ValueTask<WorkspaceActionBlockProfile> UpsertProfileAsync(WorkspaceActionBlockProfile profile, CancellationToken cancellationToken = default)
        {
            if (profile.Id == Guid.Empty)
            {
                profile.Id = Guid.CreateVersion7();
            }

            this._profiles[profile.Id] = profile;
            return ValueTask.FromResult(profile);
        }

        public ValueTask<bool> SetProfileEnabledAsync(Guid workspaceId, Guid profileId, bool isEnabled, CancellationToken cancellationToken = default)
        {
            if (this._profiles.TryGetValue(profileId, out WorkspaceActionBlockProfile? profile) && profile.WorkspaceId == workspaceId)
            {
                profile.IsEnabled = isEnabled;
                return ValueTask.FromResult(true);
            }

            return ValueTask.FromResult(false);
        }

        public ValueTask<bool> DeleteProfileAsync(Guid workspaceId, Guid profileId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._profiles.TryGetValue(profileId, out WorkspaceActionBlockProfile? p) && p.WorkspaceId == workspaceId && this._profiles.TryRemove(profileId, out _));
    }
}
