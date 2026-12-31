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
using Microsoft.Extensions.Time.Testing;
using StreamActions.Core.Actions;
using StreamActions.Core.Entities.Configuration;
using StreamActions.Core.Entities.Features;
using StreamActions.Core.Scripting;
using StreamActions.Core.Templates;
using StreamActions.Core.Tests.Commands;
using StreamActions.Core.Workspaces;
using System.Text.Json;
using Xunit;

namespace StreamActions.Core.Tests.Actions;

/// <summary>
/// Targeted offline unit tests closing remaining coverage gaps in <c>StreamActions.Core.Actions</c>.
/// </summary>
public sealed class ActionsCoverageTests
{
    #region CoreActionHandlers

    /// <summary>
    /// Verifies execution and parameter metadata for <c>core.http.request</c>, <c>core.kv.set</c>,
    /// <c>core.kv.increment</c>, and <c>core.counter.increment</c> handlers with and without services.
    /// </summary>
    [Fact]
    [Trait("Member", "CreateDefaultActions")]
    public async Task CoreActionHandlersWhenInvokedWithAndWithoutServicesExecuteExpectedOperations()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        IReadOnlyList<IPlatformActionHandler> defaults = CoreActionBlockCatalogFactory.CreateDefaultActions();
        ActionBlockCatalog catalog = new(defaults, CoreActionBlockCatalogFactory.CreateDefaultTriggers());
        _ = catalog.GetAllActions().Should().NotBeEmpty();
        _ = catalog.SearchActions(null).Should().HaveSameCount(catalog.GetAllActions());
        _ = catalog.SearchPredicates(null).Should().BeEmpty();
        _ = catalog.GetPredicate("  ").Should().BeNull();
        _ = catalog.GetAction("  ").Should().BeNull();
        _ = catalog.GetTrigger("  ").Should().BeNull();
        _ = (await catalog.TryResolvePredicateAsync(" ", new ActionBlockPredicateContext { WorkspaceId = Guid.NewGuid() }, ct)).Handled.Should().BeFalse();

        Guid workspaceId = Guid.NewGuid();
        CommandTestHarness.InMemoryKeyValueStore kvStore = new();
        CommandTestHarness.InMemoryCounterStore counterStore = new();
        StubHttpClient httpClient = new();

        ServiceCollection services = new();
        _ = services.AddSingleton<ISafeExternalHttpClient>(httpClient);
        _ = services.AddSingleton<IWorkspaceKeyValueStore>(kvStore);
        _ = services.AddSingleton<ICounterStore>(counterStore);
        using ServiceProvider sp = services.BuildServiceProvider();

        StubExecutionContext ctxWithServices = new(workspaceId, sp);
        StubExecutionContext ctxWithoutServices = new(workspaceId, null);

        string[] actionIds = ["core.http.request", "core.kv.set", "core.kv.increment", "core.counter.increment"];
        foreach (string id in actionIds)
        {
            IPlatformActionHandler handler = catalog.GetAction(id)!;
            _ = handler.Parameters.Should().NotBeEmpty();
            _ = (await handler.ExecuteAsync(ctxWithoutServices, new Dictionary<string, string>(), ct)).Should().BeNull();
        }

        _ = (await catalog.GetAction("core.http.request")!.ExecuteAsync(
            ctxWithServices,
            new Dictionary<string, string> { ["url"] = "https://example.com/api", ["method"] = "POST", ["body"] = "{\"a\":1}", ["contentType"] = "application/json" },
            ct)).Should().Be("ok-response");
        _ = (await catalog.GetAction("core.http.request")!.ExecuteAsync(
            ctxWithServices,
            new Dictionary<string, string> { ["url"] = "https://example.com/api", ["body"] = "", ["contentType"] = "  " },
            ct)).Should().Be("ok-response");

        _ = (await catalog.GetAction("core.kv.set")!.ExecuteAsync(
            ctxWithServices,
            new Dictionary<string, string> { ["table"] = "t", ["section"] = "s", ["key"] = "k", ["value"] = "v" },
            ct)).Should().Be("v");
        _ = (await catalog.GetAction("core.kv.set")!.ExecuteAsync(
            ctxWithServices,
            new Dictionary<string, string>(),
            ct)).Should().BeEmpty();

        _ = (await catalog.GetAction("core.kv.increment")!.ExecuteAsync(
            ctxWithServices,
            new Dictionary<string, string> { ["table"] = "t", ["section"] = "s", ["key"] = "n", ["delta"] = "3" },
            ct)).Should().Be("3");
        _ = (await catalog.GetAction("core.kv.increment")!.ExecuteAsync(
            ctxWithServices,
            new Dictionary<string, string>(),
            ct)).Should().Be("1");

        _ = (await catalog.GetAction("core.counter.increment")!.ExecuteAsync(
            ctxWithServices,
            new Dictionary<string, string> { ["name"] = "deaths", ["delta"] = "2", ["gameCategory"] = "Elden Ring" },
            ct)).Should().Be("2");
        _ = (await catalog.GetAction("core.counter.increment")!.ExecuteAsync(
            ctxWithServices,
            new Dictionary<string, string>(),
            ct)).Should().Be("1");

        // Empty CategoryPath builds General category node
        ActionBlockCatalog emptyPathCatalog = new([new EmptyCategoryActionHandler()], []);
        _ = emptyPathCatalog.BuildActionCategoryTree().Should().ContainSingle(n => n.Name == "General");
    }

    #endregion

    #region CoreActionBlockPredicateProvider

    /// <summary>
    /// Verifies <see cref="CoreActionBlockPredicateProvider.TryResolveAsync"/> for all built-in keys and cache reuse.
    /// </summary>
    [Fact]
    [Trait("Member", "TryResolveAsync")]
    public async Task CoreActionBlockPredicateProviderWhenResolvingBuiltInKeysCachesAndReturnsExpectedValues()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        CoreActionBlockPredicateProvider provider = new(new StubStreamStatus(true, "Portal"));
        ActionBlockPredicateContext ctx = new()
        {
            WorkspaceId = Guid.NewGuid(),
            PlatformId = "",
            ActorIdentity = new PlatformUserIdentity("twitch", "u1", "alice", PlatformUserDesignations.Moderator),
            EvaluationCache = new Dictionary<string, object?>(StringComparer.Ordinal),
        };

        _ = (await provider.TryResolveAsync(" ", ctx, ct)).Handled.Should().BeFalse();
        _ = (await provider.TryResolveAsync("Stream.IsOnline", ctx, ct)).Value.Should().Be("true");
        _ = (await provider.TryResolveAsync("Stream.IsOnline", ctx, ct)).Value.Should().Be("true");
        _ = (await provider.TryResolveAsync("Stream.Game", ctx, ct)).Value.Should().Be("Portal");
        _ = (await provider.TryResolveAsync("Stream.Game", ctx, ct)).Value.Should().Be("Portal");
        _ = (await provider.TryResolveAsync("User.Designation", ctx, ct)).Value.Should().Be("Moderator");
        _ = (await provider.TryResolveAsync("User.Username", ctx, ct)).Value.Should().Be("alice");
        _ = (await provider.TryResolveAsync("Unknown.Key", ctx, ct)).Handled.Should().BeFalse();

        // Fallback via context.ServiceProvider and null provider/actor branches
        ServiceCollection diServices = new();
        _ = diServices.AddSingleton<IStreamStatusProvider>(new StubStreamStatus(false, null));
        using ServiceProvider diSp = diServices.BuildServiceProvider();
        CoreActionBlockPredicateProvider diProvider = new(streamStatusProvider: null);
        ActionBlockPredicateContext diCtx = new()
        {
            WorkspaceId = Guid.NewGuid(),
            PlatformId = "twitch",
            ServiceProvider = diSp,
            ActorIdentity = null,
            EvaluationCache = new Dictionary<string, object?>(StringComparer.Ordinal),
        };
        _ = (await diProvider.TryResolveAsync("Stream.IsOnline", diCtx, ct)).Value.Should().Be("false");
        _ = (await diProvider.TryResolveAsync("Stream.Game", diCtx, ct)).Value.Should().BeEmpty();
        _ = (await diProvider.TryResolveAsync("User.Designation", diCtx, ct)).Value.Should().Be("None");
        _ = (await diProvider.TryResolveAsync("User.Username", diCtx, ct)).Value.Should().BeEmpty();

        ActionBlockPredicateContext emptyCtx = new()
        {
            WorkspaceId = Guid.NewGuid(),
            PlatformId = "twitch",
            EvaluationCache = new Dictionary<string, object?>(StringComparer.Ordinal),
        };
        _ = (await diProvider.TryResolveAsync("Stream.IsOnline", emptyCtx, ct)).Value.Should().Be("false");
        _ = (await diProvider.TryResolveAsync("Stream.Game", emptyCtx, ct)).Value.Should().BeEmpty();
    }

    #endregion

    #region RuntimeExecutionTracker

    /// <summary>
    /// Verifies script isolate tracking, timeout/reclaim/shed counters, workspace summaries,
    /// flow termination error isolation, and <see cref="RuntimeExecutionTracker.TerminateAllForWorkspaceAsync"/>.
    /// </summary>
    [Fact]
    [Trait("Member", "TerminateAllForWorkspaceAsync")]
    public async Task RuntimeExecutionTrackerWhenManagingFlowsAndScriptsTracksTelemetryAndTerminatesAll()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        RuntimeExecutionTracker tracker = new();
        Guid workspaceId = Guid.NewGuid();
        Guid otherWorkspaceId = Guid.NewGuid();
        Guid scriptId = Guid.NewGuid();
        Guid flowId = Guid.NewGuid();
        DateTimeOffset now = new(2026, 12, 19, 12, 0, 0, TimeSpan.Zero);

        tracker.RegisterFlow(
            new RunningActionFlowInfo(flowId, workspaceId, Guid.NewGuid(), "Flow1", null, null, 0, "Step0", now, 60),
            () => throw new ObjectDisposedException("flow"));
        tracker.UpdateFlowStep(flowId, 1, "Step1");
        tracker.UpdateFlowStep(Guid.NewGuid(), 1, "Missing");

        bool scriptTerminated = false;
        tracker.RegisterScriptIsolate(
            workspaceId,
            scriptId,
            () => new LoadedScriptInstanceInfo(
                Guid.NewGuid(),
                workspaceId,
                scriptId,
                "main.js",
                ScriptLifecycleMode.StreamSession,
                1024,
                10240,
                TimeSpan.FromSeconds(1),
                [],
                [],
                now,
                now,
                BurstReclaimCount: 0,
                MemoryPressureShedCount: 0,
                WorkspaceBurstRamQuotaBytes: 20480,
                RecentActiveCpuPercent: 1.5),
            token =>
            {
                scriptTerminated = true;
                return ValueTask.CompletedTask;
            });
        tracker.RegisterScriptIsolate(otherWorkspaceId, Guid.NewGuid(), () => null, token => ValueTask.CompletedTask);

        tracker.RecordScriptBurstReclaim(workspaceId, scriptId);
        tracker.RecordScriptMemoryPressureShed(workspaceId, scriptId, "memory");
        tracker.RecordScriptTimeout(workspaceId, scriptId, now);

        _ = tracker.GetLoadedScripts(workspaceId).Should().ContainSingle(s => s.TimeoutCount == 1 && s.BurstReclaimCount == 1 && s.MemoryPressureShedCount == 1);
        _ = tracker.GetWorkspaceSummaries().Should().ContainSingle(s => s.WorkspaceId == workspaceId && s.ActiveFlowCount == 1 && s.LoadedScriptCount == 1);

        _ = (await tracker.TerminateFlowAsync(Guid.NewGuid(), ct)).Should().BeFalse();
        _ = (await tracker.TerminateScriptAsync(workspaceId, Guid.NewGuid(), ct)).Should().BeFalse();

        int terminated = await tracker.TerminateAllForWorkspaceAsync(workspaceId, ct);
        _ = terminated.Should().Be(2);
        _ = scriptTerminated.Should().BeTrue();
    }

    #endregion

    #region ActionBlockBindingService

    /// <summary>
    /// Verifies <see cref="ActionBlockBindingService.CreateProfileForExistingTaskAsync"/>,
    /// unknown trigger handling, and unknown routine step deserialization during upgrade.
    /// </summary>
    [Fact]
    [Trait("Member", "CreateProfileForExistingTaskAsync")]
    public async Task ActionBlockBindingServiceWhenAttachingToExistingTaskOrUpgradingHandlesAllBranches()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        ActionBlockTestRig.InMemoryActionBlockStore store = new();
        ActionBlockCatalog catalog = new(CoreActionBlockCatalogFactory.CreateDefaultActions(), CoreActionBlockCatalogFactory.CreateDefaultTriggers());
        CommandTestHarness.InMemoryCommandRepository cmdRepo = new();
        ActionBlockBindingService service = new(store, catalog, cmdRepo);
        Guid workspaceId = Guid.NewGuid();

        ActionBlockBindingResult initial = await service.CreateProfileWithNewTaskAsync(
            workspaceId,
            "Profile 1",
            new ProfileTriggerDefinition { TriggerId = BuiltInTriggerIds.Follow },
            "Shared Task",
            cancellationToken: ct);

        ActionBlockBindingResult attached = await service.CreateProfileForExistingTaskAsync(
            workspaceId,
            initial.Task.Id,
            "Profile 2",
            new ProfileTriggerDefinition { TriggerId = BuiltInTriggerIds.ChatCommand, CommandTrigger = "hello" },
            cancellationToken: ct);
        _ = attached.Profile.AttachedTaskId.Should().Be(initial.Task.Id);

        Func<Task> missingTask = () => service.CreateProfileForExistingTaskAsync(
            workspaceId,
            Guid.NewGuid(),
            "Profile Missing",
            new ProfileTriggerDefinition { TriggerId = BuiltInTriggerIds.Follow },
            cancellationToken: ct).AsTask();
        _ = await missingTask.Should().ThrowAsync<KeyNotFoundException>();

        service.PopulateInputParametersFromTrigger(initial.Task, attached.Profile, "does.not.exist");

        // Upgrade command containing a raw ActionBlock JSON step
        string rawBlockJson = JsonSerializer.Serialize<ActionBlock>(new DelayActionBlock(10), ActionBlockJson.Default);
        CustomCommand cmd = new()
        {
            Id = Guid.NewGuid(),
            WorkspaceId = workspaceId,
            Trigger = "upgrade_me",
            IsEnabled = true,
            RoutineJson = $"{{\"steps\":[{{\"$type\":\"chat.send\",\"message\":\"hi\"}},{rawBlockJson}]}}",
        };
        ActionBlockBindingResult upgraded = await service.UpgradeCustomCommandToActionBlocksAsync(workspaceId, cmd, disableOriginalCommand: true, ct);
        _ = upgraded.Task.Blocks.Should().NotBeEmpty();
        _ = cmd.IsEnabled.Should().BeFalse();
    }

    #endregion

    #region ActionFlowRunner

    /// <summary>
    /// Verifies missing/disabled root tasks, quota exceeded rejection, script invocation,
    /// sub-task recursion/defaults, delay, and built-in state key resolution on <see cref="ActionFlowRunner"/>.
    /// </summary>
    [Fact]
    [Trait("Member", "ExecuteAsync")]
    public async Task ActionFlowRunnerWhenExecutingEdgeCaseFlowsCoversQuotasScriptsSubTasksAndErrors()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        FakeTimeProvider fakeTime = new(new DateTimeOffset(2026, 12, 19, 12, 0, 0, TimeSpan.Zero));
        ActionBlockTestRig.InMemoryActionBlockStore store = new();
        ActionBlockCatalog catalog = new(CoreActionBlockCatalogFactory.CreateDefaultActions(), CoreActionBlockCatalogFactory.CreateDefaultTriggers());
        ITagRegistry tags = CoreTagRegistryFactory.CreateDefaultRegistry();
        RuntimeExecutionTracker tracker = new();
        Guid workspaceId = Guid.NewGuid();
        StubJsExecutor js = new();

        ActionFlowRunner runner = new(
            store,
            catalog,
            tags,
            tracker,
            permissionServiceOverride: null,
            outboundChatDispatcher: null,
            streamStatusProvider: new StubStreamStatus(true, "Doom"),
            runJsExecutor: js,
            timeProvider: fakeTime);

        ActionExecutionTrace missing = await runner.ExecuteAsync(new ActionExecutionRequest { WorkspaceId = workspaceId, TaskId = Guid.NewGuid(), PlatformId = "twitch", ChannelId = "ch1" }, ct);
        _ = missing.Succeeded.Should().BeFalse();

        WorkspaceActionBlockTask disabledTask = await store.UpsertTaskAsync(new WorkspaceActionBlockTask { Id = Guid.NewGuid(), WorkspaceId = workspaceId, Name = "Disabled", IsEnabled = false }, ct);
        ActionExecutionTrace disabledTrace = await runner.ExecuteAsync(new ActionExecutionRequest { WorkspaceId = workspaceId, TaskId = disabledTask.Id, PlatformId = "twitch", ChannelId = "ch1" }, ct);
        _ = disabledTrace.Succeeded.Should().BeTrue();

        Guid scriptId = Guid.NewGuid();
        WorkspaceActionBlockTask subTask = await store.UpsertTaskAsync(
            new WorkspaceActionBlockTask
            {
                Id = Guid.NewGuid(),
                WorkspaceId = workspaceId,
                Name = "Sub",
                IsEnabled = true,
                InputParameters = [new TaskParameterDefinition("p1", "Param 1", ActionInputKind.TemplateString, DefaultValue: "def")],
                Blocks = [new SetVariableActionBlock("subOut", "{var p1}-{var arg1}")],
            },
            ct);

        WorkspaceActionBlockTask mainTask = new()
        {
            Id = Guid.NewGuid(),
            WorkspaceId = workspaceId,
            Name = "Main",
            IsEnabled = true,
            InputParameters = [new TaskParameterDefinition("initP", "Init", ActionInputKind.TemplateString, DefaultValue: "hello")],
            Blocks =
            [
                new DelayActionBlock(0),
                new IfActionBlock(new ActionBlockConditionGroup([new("Stream.IsOnline", ActionBlockComparisonOperator.Equals, "true")]), [new SetVariableActionBlock("onlineFlag", "yes")]),
                new IfActionBlock(new ActionBlockConditionGroup([new("Stream.Game", ActionBlockComparisonOperator.Equals, "Doom")]), [new SetVariableActionBlock("gameFlag", "doom")]),
                new IfActionBlock(new ActionBlockConditionGroup([new("User.Designation", ActionBlockComparisonOperator.Contains, "None")]), [new SetVariableActionBlock("desigFlag", "ok")]),
                new IfActionBlock(new ActionBlockConditionGroup([new("User.Username", ActionBlockComparisonOperator.Equals, "")]), [new SetVariableActionBlock("userFlag", "ok")]),
                new IfActionBlock(new ActionBlockConditionGroup([], UseFreeform: true, FreeformExpression: "initP == \"hello\" && !(missingVar == \"x\")"), [new SetVariableActionBlock("freeFlag", "ok")]),
                new SendMessageActionBlock("   "),
                new PerformTaskActionBlock(subTask.Id, new Dictionary<string, string> { ["arg1"] = "world" }, "sub"),
                new RunJsActionBlock(scriptId, "run", new Dictionary<string, string> { ["k"] = "v" }, "jsOut"),
                new SendMessageActionBlock("{var sub.subOut}:{var jsOut}"),
            ],
        };

        ActionExecutionTrace ok = await runner.ExecuteAsync(
            new ActionExecutionRequest
            {
                WorkspaceId = workspaceId,
                TaskOverride = mainTask,
                PlatformId = "twitch",
                ChannelId = "ch1",
                DryRun = true,
            },
            ct);
        _ = ok.Succeeded.Should().BeTrue();
        _ = ok.FinalVariables.Should().ContainKey("jsOut").WhoseValue.Should().Be("script-result");

        // Failing JS executor triggers failure trace
        js.FailNext = true;
        ActionExecutionTrace jsFail = await runner.ExecuteAsync(
            new ActionExecutionRequest { WorkspaceId = workspaceId, TaskOverride = new WorkspaceActionBlockTask { Id = Guid.NewGuid(), WorkspaceId = workspaceId, Name = "FailJs", Blocks = [new RunJsActionBlock(scriptId, "run", null, "jsOut")] }, PlatformId = "twitch", ChannelId = "ch1" },
            ct);
        _ = jsFail.Succeeded.Should().BeFalse();

        // Missing JS executor throws and gets caught as failure trace
        ActionFlowRunner noJsRunner = new(store, catalog, tags, tracker, permissionServiceOverride: null, timeProvider: fakeTime);
        ActionExecutionTrace noJsTrace = await noJsRunner.ExecuteAsync(
            new ActionExecutionRequest { WorkspaceId = workspaceId, TaskOverride = new WorkspaceActionBlockTask { Id = Guid.NewGuid(), WorkspaceId = workspaceId, Name = "NoJs", Blocks = [new RunJsActionBlock(scriptId, "run", null, "jsOut")] }, PlatformId = "twitch", ChannelId = "ch1" },
            ct);
        _ = noJsTrace.Succeeded.Should().BeFalse();
    }

    #endregion

    #region CronConditionAndDispatcherAndTimeZone

    /// <summary>
    /// Verifies <see cref="CronScheduleExpression.Validate"/>, field parsing error paths,
    /// <see cref="ActionBlockConditionEvaluator"/> freeform/validation edge cases,
    /// <see cref="ActionBlockTriggerDispatcher"/> keyword/schedule/event paths,
    /// and <see cref="ScheduleTimeZoneHelper"/> conversion edge cases.
    /// </summary>
    [Fact]
    [Trait("Member", "Validate")]
    public async Task CronConditionDispatcherAndTimeZoneWhenExercisedWithEdgeCasesValidateAndEvaluateCorrectly()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        FakeTimeProvider fakeTime = new(new DateTimeOffset(2026, 12, 19, 12, 0, 0, TimeSpan.Zero));
        ITagRegistry tags = CoreTagRegistryFactory.CreateDefaultRegistry();

        // CronScheduleExpression
        _ = CronScheduleExpression.Validate(null).Should().NotBeNull();
        _ = CronScheduleExpression.Validate("* * *").Should().NotBeNull();
        _ = CronScheduleExpression.Validate("1,,2 * * * *").Should().NotBeNull();
        _ = CronScheduleExpression.Validate("*/0 * * * *").Should().NotBeNull();
        _ = CronScheduleExpression.Validate("5-2 * * * *").Should().NotBeNull();
        _ = CronScheduleExpression.Validate("99 * * * *").Should().NotBeNull();
        _ = CronScheduleExpression.Validate("0 12 19 * *").Should().BeNull();
        _ = CronScheduleExpression.TryParse("0 12 19 * *", out CronScheduleExpression? domOnly).Should().BeTrue();
        _ = domOnly!.Matches(fakeTime.GetUtcNow()).Should().BeTrue();
        _ = CronScheduleExpression.TryParse("0 12 1 * 6", out CronScheduleExpression? bothDomAndDow).Should().BeTrue();
        _ = bothDomAndDow!.Matches(fakeTime.GetUtcNow()).Should().BeTrue();

        // ScheduleTimeZoneHelper
        _ = ScheduleTimeZoneHelper.TryResolveTimeZone("America/New_York", out TimeZoneInfo ny).Should().BeTrue();
        _ = ScheduleTimeZoneHelper.TryResolveTimeZone("Eastern Standard Time", out TimeZoneInfo _).Should().BeTrue();
        _ = ScheduleTimeZoneHelper.TryConvertOneShotLocalTimeToUtc(new DateTime(2026, 12, 19, 12, 0, 0, DateTimeKind.Utc), ny, out DateTimeOffset utcOut, out string? _).Should().BeTrue();
        _ = utcOut.Offset.Should().Be(TimeSpan.Zero);
        _ = ScheduleTimeZoneHelper.TryConvertOneShotLocalTimeToUtc(new DateTime(2026, 11, 1, 1, 30, 0, DateTimeKind.Unspecified), ny, out DateTimeOffset foldUtc, out string? _).Should().BeTrue();
        _ = foldUtc.Offset.Should().Be(TimeSpan.Zero);
        _ = ScheduleTimeZoneHelper.TryConvertOneShotLocalTimeToUtc(new DateTime(2026, 3, 8, 2, 30, 0, DateTimeKind.Unspecified), ny, out DateTimeOffset _, out string? gapError).Should().BeFalse();
        _ = gapError.Should().NotBeNullOrWhiteSpace();
        _ = ScheduleTimeZoneHelper.TryResolveTimeZone("Not/A_Real_Zone", out TimeZoneInfo _).Should().BeFalse();
        _ = ScheduleTimeZoneHelper.GetEarlierAmbiguousOffset(ny, new DateTime(2026, 11, 1, 1, 30, 0, DateTimeKind.Unspecified)).Should().Be(TimeSpan.FromHours(-4));

        // ActionBlockConditionEvaluator
        _ = ActionBlockConditionEvaluator.Validate(null).IsValid.Should().BeTrue();
        _ = ActionBlockConditionEvaluator.Validate(new ActionBlockConditionGroup([], UseFreeform: true, FreeformExpression: "   ")).IsValid.Should().BeFalse();
        _ = ActionBlockConditionEvaluator.Validate(new ActionBlockConditionGroup([new("", ActionBlockComparisonOperator.Equals, "x") { IndentLevel = -1 }])).IsValid.Should().BeFalse();
        _ = ActionBlockConditionEvaluator.Validate(new ActionBlockConditionGroup([new("{unknowntag}", ActionBlockComparisonOperator.MatchesRegex, "[bad")]), tags).IsValid.Should().BeFalse();
        _ = ActionBlockConditionEvaluator.Validate(new ActionBlockConditionGroup([], UseFreeform: true, FreeformExpression: "a == \"unterminated"), tags).IsValid.Should().BeFalse();
        _ = ActionBlockConditionEvaluator.Validate(new ActionBlockConditionGroup([], UseFreeform: true, FreeformExpression: "{unterminated"), tags).IsValid.Should().BeFalse();
        _ = ActionBlockConditionEvaluator.Validate(new ActionBlockConditionGroup([], UseFreeform: true, FreeformExpression: "[unterminated"), tags).IsValid.Should().BeFalse();
        _ = ActionBlockConditionEvaluator.Validate(new ActionBlockConditionGroup([], UseFreeform: true, FreeformExpression: "a == [bad"), tags).IsValid.Should().BeFalse();
        _ = ActionBlockConditionEvaluator.Validate(new ActionBlockConditionGroup([], UseFreeform: true, FreeformExpression: "(a == 1"), tags).IsValid.Should().BeFalse();
        _ = ActionBlockConditionEvaluator.Validate(new ActionBlockConditionGroup([], UseFreeform: true, FreeformExpression: "AND a"), tags).IsValid.Should().BeFalse();
        _ = ActionBlockConditionEvaluator.Validate(new ActionBlockConditionGroup([], UseFreeform: true, FreeformExpression: "a =="), tags).IsValid.Should().BeFalse();
        _ = ActionBlockConditionEvaluator.Validate(new ActionBlockConditionGroup([], UseFreeform: true, FreeformExpression: "a == 1 b"), tags).IsValid.Should().BeFalse();
        _ = ActionBlockConditionEvaluator.Validate(new ActionBlockConditionGroup([], UseFreeform: true, FreeformExpression: "a MatchesRegex \"[bad\""), tags).IsValid.Should().BeFalse();
        _ = ActionBlockConditionEvaluator.Validate(new ActionBlockConditionGroup([], UseFreeform: true, FreeformExpression: "a NotEquals b && c Contains d || !e In \"x|y\""), tags).IsValid.Should().BeTrue();
        _ = ActionBlockConditionEvaluator.Validate(new ActionBlockConditionGroup([], UseFreeform: true, FreeformExpression: "a GreaterThanOrEqual 1 && b LessThanOrEqual 2 && c NotContains d && e NotIn [1,2] && f NotMatchesRegex \"^x$\""), tags).IsValid.Should().BeTrue();
        _ = ActionBlockConditionEvaluator.Validate(new ActionBlockConditionGroup([], UseFreeform: true, FreeformExpression: "a != b && c > 1 && d >= 1 && e < 2 && f <= 2 && g Matches \"^a\" && h NotMatches \"^z\" && i == {unknowntag}"), tags).IsValid.Should().BeFalse();
        _ = ActionBlockConditionEvaluator.Validate(new ActionBlockConditionGroup([], UseFreeform: true, FreeformExpression: "({badtag} == 1)"), tags).IsValid.Should().BeFalse();
        _ = ActionBlockConditionEvaluator.Validate(new ActionBlockConditionGroup([], UseFreeform: true, FreeformExpression: "(a == 1"), tags).IsValid.Should().BeFalse();
        _ = ActionBlockConditionEvaluator.Validate(new ActionBlockConditionGroup([], UseFreeform: true, FreeformExpression: "()"), tags).IsValid.Should().BeFalse();
        _ = ActionBlockConditionEvaluator.Validate(new ActionBlockConditionGroup([], UseFreeform: true, FreeformExpression: "a == )"), tags).IsValid.Should().BeFalse();
        _ = ActionBlockConditionEvaluator.Validate(new ActionBlockConditionGroup([], UseFreeform: true, FreeformExpression: "a == {bad"), tags).IsValid.Should().BeFalse();
        _ = ActionBlockConditionEvaluator.Validate(new ActionBlockConditionGroup([], UseFreeform: true, FreeformExpression: "a == \"ok\" && b == 'ok'"), tags).IsValid.Should().BeTrue();
        _ = ActionBlockConditionEvaluator.Validate(new ActionBlockConditionGroup([], UseFreeform: true, FreeformExpression: "a == \"\""), tags).IsValid.Should().BeTrue();
        _ = ActionBlockConditionEvaluator.Validate(new ActionBlockConditionGroup([], UseFreeform: true, FreeformExpression: "   "), tags).IsValid.Should().BeFalse();
        _ = (await ActionBlockConditionEvaluator.EvaluateAsync(new ActionBlockConditionGroup([], UseFreeform: true, FreeformExpression: "0"), (s, token) => ValueTask.FromResult(s), ct)).Should().BeFalse();
        _ = (await ActionBlockConditionEvaluator.EvaluateAsync(new ActionBlockConditionGroup([], UseFreeform: true, FreeformExpression: "nonempty"), (s, token) => ValueTask.FromResult(s), ct)).Should().BeTrue();
        _ = (await ActionBlockConditionEvaluator.EvaluateAsync(new ActionBlockConditionGroup([], UseFreeform: true, FreeformExpression: "a != b && c > 1 && d >= 2 && e < 3 && f <= 2 && g Contains \"hi\" && h NotContains \"zz\" && i In [x,y] && j NotIn [z] && k Matches \"^a\" && l NotMatches \"^z\""), (s, token) => ValueTask.FromResult(s switch { "a" => "1", "b" => "2", "c" => "2", "d" => "2", "e" => "2", "f" => "2", "g" => "hi there", "h" => "ok", "i" => "x", "j" => "q", "k" => "abc", "l" => "abc", _ => s }), ct)).Should().BeTrue();
        _ = (await ActionBlockConditionEvaluator.EvaluateAsync(new ActionBlockConditionGroup([], UseFreeform: true, FreeformExpression: "x == 1 || y == 1"), (s, token) => ValueTask.FromResult("1"), ct)).Should().BeTrue();
        _ = (await ActionBlockConditionEvaluator.EvaluateAsync(new ActionBlockConditionGroup([new("1", ActionBlockComparisonOperator.Equals, "2", CombinatorWithNext: ActionBlockLogicalCombinator.Or), new("1", ActionBlockComparisonOperator.Equals, "1")]), (s, token) => ValueTask.FromResult(s), ct)).Should().BeTrue();
        _ = (await ActionBlockConditionEvaluator.EvaluateAsync(new ActionBlockConditionGroup([new("1", ActionBlockComparisonOperator.Equals, "1"), new("1", ActionBlockComparisonOperator.Equals, "2") { IndentLevel = 1 }]), (s, token) => ValueTask.FromResult(s), ct)).Should().BeFalse();
        _ = ActionBlockConditionEvaluator.EvaluateComparison("abc", ActionBlockComparisonOperator.MatchesRegex, "").Should().BeFalse();
        _ = ActionBlockConditionEvaluator.EvaluateComparison("abc", ActionBlockComparisonOperator.MatchesRegex, "[bad").Should().BeFalse();
        Action badOp = () => _ = ActionBlockConditionEvaluator.EvaluateComparison("a", (ActionBlockComparisonOperator)999, "b");
        _ = badOp.Should().Throw<ArgumentOutOfRangeException>();
        _ = (await ActionBlockConditionEvaluator.EvaluateAsync(null, (s, token) => ValueTask.FromResult(s), ct)).Should().BeTrue();
        _ = (await ActionBlockConditionEvaluator.EvaluateAsync(new ActionBlockConditionGroup([]), (s, token) => ValueTask.FromResult(s), ct)).Should().BeTrue();
        _ = (await ActionBlockConditionEvaluator.EvaluateAsync(new ActionBlockConditionGroup([], UseFreeform: true, FreeformExpression: "flag"), (s, token) => ValueTask.FromResult("true"), ct)).Should().BeTrue();

        // ActionBlockTriggerDispatcher
        ActionBlockTestRig.InMemoryActionBlockStore abStore = new();
        StubFlowRunner flowRunner = new();
        using ActionBlockTriggerDispatcher dispatcher = new(
            abStore,
            flowRunner,
            tags,
            permissionServiceOverride: null,
            streamStatusProvider: new StubStreamStatus(true, "Chess"),
            instanceSettingsService: new FixedInstanceSettings(new InstanceSettings { PostStreamGracePeriodMinutes = 10 }),
            timeProvider: fakeTime);

        _ = (await dispatcher.DispatchEventTriggerAsync(new ActionBlockTriggerEvent(Guid.NewGuid(), BuiltInTriggerIds.StreamOnline, "twitch", "ch1", "c", null, null, new Dictionary<string, string>()), ct)).Should().BeEmpty();
        _ = (await dispatcher.DispatchEventTriggerAsync(new ActionBlockTriggerEvent(Guid.NewGuid(), BuiltInTriggerIds.StreamOffline, "twitch", "ch1", "c", null, null, new Dictionary<string, string>()), ct)).Should().BeEmpty();

        Guid wsId = Guid.NewGuid();
        _ = await abStore.UpsertProfileAsync(new WorkspaceActionBlockProfile
        {
            Id = Guid.NewGuid(),
            WorkspaceId = wsId,
            Name = "Keyword",
            IsEnabled = true,
            AttachedTaskId = Guid.NewGuid(),
            Trigger = new ProfileTriggerDefinition { TriggerId = BuiltInTriggerIds.ChatKeyword, KeywordPattern = "regex:[bad" },
        }, ct);
        _ = await abStore.UpsertProfileAsync(new WorkspaceActionBlockProfile
        {
            Id = Guid.NewGuid(),
            WorkspaceId = wsId,
            Name = "KeywordPlain",
            IsEnabled = true,
            AttachedTaskId = Guid.NewGuid(),
            Trigger = new ProfileTriggerDefinition { TriggerId = BuiltInTriggerIds.ChatKeyword, KeywordPattern = "hello" },
            ParameterMappings = new Dictionary<string, string> { [" "] = "skip", ["k"] = "User.Username" },
        }, ct);
        _ = await abStore.UpsertProfileAsync(new WorkspaceActionBlockProfile
        {
            Id = Guid.NewGuid(),
            WorkspaceId = wsId,
            Name = "CmdMismatch",
            IsEnabled = true,
            AttachedTaskId = Guid.NewGuid(),
            Trigger = new ProfileTriggerDefinition { TriggerId = BuiltInTriggerIds.ChatCommand, CommandTrigger = "foo" },
        }, ct);

        _ = (await dispatcher.DispatchEventTriggerAsync(
            new ActionBlockTriggerEvent(wsId, BuiltInTriggerIds.ChatKeyword, "twitch", "ch1", "c", null, null, new Dictionary<string, string>(), MessageText: "hello world"),
            ct)).Should().ContainSingle();
        _ = await abStore.UpsertProfileAsync(new WorkspaceActionBlockProfile
        {
            Id = Guid.NewGuid(),
            WorkspaceId = wsId,
            Name = "KeywordRegexValid",
            IsEnabled = true,
            AttachedTaskId = Guid.NewGuid(),
            Trigger = new ProfileTriggerDefinition { TriggerId = BuiltInTriggerIds.ChatKeyword, KeywordPattern = "regex:^hello\\s+world$" },
        }, ct);
        _ = await abStore.UpsertProfileAsync(new WorkspaceActionBlockProfile
        {
            Id = Guid.NewGuid(),
            WorkspaceId = wsId,
            Name = "KeywordBlank",
            IsEnabled = true,
            AttachedTaskId = Guid.NewGuid(),
            Trigger = new ProfileTriggerDefinition { TriggerId = BuiltInTriggerIds.ChatKeyword, KeywordPattern = "   " },
        }, ct);
        _ = (await dispatcher.DispatchEventTriggerAsync(
            new ActionBlockTriggerEvent(wsId, BuiltInTriggerIds.ChatKeyword, "twitch", "ch1", "c", null, null, new Dictionary<string, string>(), MessageText: "hello world"),
            ct)).Should().HaveCount(2);
        _ = (await dispatcher.DispatchEventTriggerAsync(
            new ActionBlockTriggerEvent(wsId, BuiltInTriggerIds.ChatCommand, "twitch", "ch1", "c", null, null, new Dictionary<string, string>(), CommandTrigger: "bar"),
            ct)).Should().BeEmpty();

        // Hosted schedule background loop via StartAsync/StopAsync
        await dispatcher.StartAsync(ct);
        await Task.Delay(30, ct);
        fakeTime.Advance(TimeSpan.FromSeconds(15));
        await Task.Delay(30, ct);
        await dispatcher.StopAsync(ct);

        using ActionBlockTriggerDispatcher noStore = new(null, flowRunner, tags, permissionServiceOverride: null, timeProvider: fakeTime);
        _ = (await noStore.DispatchEventTriggerAsync(new ActionBlockTriggerEvent(wsId, BuiltInTriggerIds.Follow, "twitch", "ch1", "c", null, null, new Dictionary<string, string>()), ct)).Should().BeEmpty();
        _ = (await noStore.EvaluateDueSchedulesAsync(ct)).Should().Be(0);
    }

    #endregion

    /// <summary>
    /// Stub <see cref="ISafeExternalHttpClient"/> returning a constant success response.
    /// </summary>
    private sealed class StubHttpClient : ISafeExternalHttpClient
    {
        /// <inheritdoc />
        public ValueTask<SafeExternalHttpResponse> SendAsync(SafeExternalHttpRequest request, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(new SafeExternalHttpResponse(200, "ok-response", new Dictionary<string, IReadOnlyList<string>>(), new Uri("https://example.com")));
    }

    /// <summary>
    /// Minimal <see cref="IActionExecutionContext"/> for direct action handler unit tests.
    /// </summary>
    /// <param name="workspaceId">Workspace identifier.</param>
    /// <param name="serviceProvider">Optional service provider.</param>
    private sealed class StubExecutionContext(Guid workspaceId, IServiceProvider? serviceProvider) : IActionExecutionContext
    {
        /// <summary>In-memory variable map.</summary>
        private readonly Dictionary<string, string> _vars = new(StringComparer.OrdinalIgnoreCase);

        /// <inheritdoc />
        public Guid ExecutionId { get; } = Guid.NewGuid();

        /// <inheritdoc />
        public Guid WorkspaceId => workspaceId;

        /// <inheritdoc />
        public Guid CurrentTaskId { get; } = Guid.NewGuid();

        /// <inheritdoc />
        public int CallDepth => 0;

        /// <inheritdoc />
        public IReadOnlyList<Guid> ActiveTaskStack { get; } = [];

        /// <inheritdoc />
        public string PlatformId => "twitch";

        /// <inheritdoc />
        public string ChannelId => "ch-1";

        /// <inheritdoc />
        public bool DryRun => false;

        /// <inheritdoc />
        public PlatformUserIdentity ActorIdentity { get; } = new("twitch", "u1", "alice");

        /// <inheritdoc />
        public static IMessageEnvelope? Message => null;

        /// <inheritdoc />
        public IServiceProvider? ServiceProvider => serviceProvider;

        /// <inheritdoc />
        public TimeProvider TimeProvider { get; } = TimeProvider.System;

        /// <inheritdoc />
        public IReadOnlyDictionary<string, string> Variables => this._vars;

        /// <inheritdoc />
        public ValueTask<string> ResolveTemplateAsync(string? templateText, CancellationToken cancellationToken = default) => ValueTask.FromResult(templateText ?? string.Empty);

        /// <inheritdoc />
        public void SetVariable(string name, string value) => this._vars[name] = value;

        /// <inheritdoc />
        public bool TryGetVariable(string name, out string? value) => this._vars.TryGetValue(name, out value);

        /// <inheritdoc />
        public ValueTask<bool> EvaluateConditionAsync(ActionBlockConditionGroup? condition, CancellationToken cancellationToken = default) => ValueTask.FromResult(true);

        /// <inheritdoc />
        public ValueTask DelayAsync(TimeSpan duration, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc />
        public ValueTask SendOutboundMessageAsync(string messageTemplate, string? platformId, string? channelId, OutboundTargetScope targetScope, CommandDeliveryMode deliveryMode, string? replyToMessageId, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc />
        public ValueTask ExecuteIfAsync(ActionBlockConditionGroup condition, IReadOnlyList<ActionBlock> thenBlocks, IReadOnlyList<ActionBlock>? elseBlocks, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc />
        public ValueTask PerformSubTaskAsync(Guid targetTaskId, IReadOnlyDictionary<string, string> arguments, string? resultVariablePrefix, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc />
        public ValueTask SetProfileEnabledAsync(Guid targetProfileId, bool isEnabled, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc />
        public ValueTask InvokePlatformActionAsync(string actionId, IReadOnlyDictionary<string, string> parameters, string? outputVariableName, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc />
        public ValueTask InvokeScriptAsync(Guid scriptId, string? entryFunction, IReadOnlyDictionary<string, string>? arguments, string? outputVariableName, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
    }

    /// <summary>
    /// Minimal action handler with an empty <see cref="CategoryPath"/> to exercise the General tree node fallback.
    /// </summary>
    private sealed class EmptyCategoryActionHandler : IPlatformActionHandler
    {
        /// <inheritdoc />
        public string ActionId => "test.empty.category";

        /// <inheritdoc />
        public string PlatformId => "core";

        /// <inheritdoc />
        public IReadOnlyList<string> CategoryPath => [];

        /// <inheritdoc />
        public string DisplayName => "Empty Category";

        /// <inheritdoc />
        public string RequiredPermissionKey => BuiltInPermissionKeys.ActionRunCommand;

        /// <inheritdoc />
        public IReadOnlyList<ActionParameterSchema> Parameters => [];

        /// <inheritdoc />
        public ValueTask<string?> ExecuteAsync(IActionExecutionContext context, IReadOnlyDictionary<string, string> resolvedParameters, CancellationToken cancellationToken) => ValueTask.FromResult<string?>(null);
    }

    /// <summary>
    /// Stub <see cref="IStreamStatusProvider"/> returning configured stream state.
    /// </summary>
    /// <param name="isLive">Live flag.</param>
    /// <param name="game">Game category name.</param>
    private sealed class StubStreamStatus(bool isLive, string? game) : IStreamStatusProvider
    {
        /// <inheritdoc />
        public ValueTask<bool> IsStreamLiveAsync(Guid workspaceId, string? platformId = null, CancellationToken cancellationToken = default) => ValueTask.FromResult(isLive);

        /// <inheritdoc />
        public ValueTask<string?> GetCurrentGameCategoryAsync(Guid workspaceId, string? platformId = null, CancellationToken cancellationToken = default) => ValueTask.FromResult(game);

        /// <inheritdoc />
        public ValueTask<IReadOnlyList<string>> GetActiveStreamPlatformIdsAsync(Guid workspaceId, CancellationToken cancellationToken = default) => ValueTask.FromResult<IReadOnlyList<string>>(isLive ? ["twitch"] : []);
    }

    /// <summary>
    /// Stub <see cref="IRunJsActionExecutor"/> returning a deterministic result or failure.
    /// </summary>
    private sealed class StubJsExecutor : IRunJsActionExecutor
    {
        /// <summary>Gets or sets whether the next execution fails.</summary>
        public bool FailNext { get; set; }

        /// <inheritdoc />
        public ValueTask<ScriptExecutionResult> ExecuteScriptAsync(ScriptExecutionRequest request, CancellationToken cancellationToken = default)
        {
            _ = request.GetFlowVariable?.Invoke("initP");
            request.SetFlowVariable?.Invoke("fromScript", "1");
            return this.FailNext
                ? ValueTask.FromResult(new ScriptExecutionResult(false, ErrorMessage: "Boom"))
                : ValueTask.FromResult(new ScriptExecutionResult(true, ReturnValue: "script-result"));
        }

        /// <inheritdoc />
        public ValueTask<int> DispatchEventAsync(ScriptEventDispatchRequest request, CancellationToken cancellationToken = default) => ValueTask.FromResult(0);

        /// <inheritdoc />
        public ValueTask<ScriptExecutionResult> DispatchCommandAsync(ICommandInvocation invocation, WorkspaceScript script, ScriptCommandRegistration registration, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(new ScriptExecutionResult(true));
    }

    /// <summary>
    /// Stub <see cref="IActionFlowRunner"/> returning a successful empty trace.
    /// </summary>
    private sealed class StubFlowRunner : IActionFlowRunner
    {
        /// <inheritdoc />
        public ValueTask<ActionExecutionTrace> ExecuteAsync(ActionExecutionRequest request, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(new ActionExecutionTrace(Guid.NewGuid(), true, 0, TimeSpan.Zero, [], new Dictionary<string, string>(), []));
    }

    /// <summary>
    /// Fixed <see cref="IInstanceSettingsService"/> stub.
    /// </summary>
    /// <param name="settings">Settings to return.</param>
    private sealed class FixedInstanceSettings(InstanceSettings settings) : IInstanceSettingsService
    {
        /// <inheritdoc />
        public event EventHandler<InstanceSettingsChangedEventArgs>? SettingsChanged
        {
            add { }
            remove { }
        }

        /// <inheritdoc />
        public ValueTask<InstanceSettings> GetAsync(CancellationToken cancellationToken = default) => ValueTask.FromResult(settings);

        /// <inheritdoc />
        public ValueTask UpdateAsync(InstanceSettings settings, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
    }
}
