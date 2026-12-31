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
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using StreamActions.Core.Actions;
using StreamActions.Core.Commands;
using StreamActions.Core.Entities.Features;
using StreamActions.Core.Events;
using StreamActions.Core.Permissions;
using StreamActions.Core.Plugins;
using StreamActions.Core.Scripting;
using StreamActions.Core.Templates;
using StreamActions.Core.Templates.Handlers;
using StreamActions.Core.Timers;
using Xunit;

namespace StreamActions.Core.Tests.Commands;

/// <summary>
/// Unit tests closing remaining coverage gaps across <c>StreamActions.Core.Commands</c>.
/// </summary>
public sealed class CommandsCoverageTests
{
    #region ShoutoutCommandHandler

    /// <summary>
    /// Verifies usage, unavailable service, workspace store channel fallback, channel name fallback, and un-dispatched reply behavior.
    /// </summary>
    [Fact]
    [Trait("Member", "ExecuteAsync")]
    public async Task ShoutoutCommandHandlerWhenInvokedAcrossFallbackPathsSendsExpectedRepliesAndRequests()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        CommandTestHarness.DispatcherTestRig rig = CommandTestHarness.CreateRig();
        await using (rig)
        {
            List<string> replies = [];
            ShoutoutCommandHandler noServiceHandler = new();

            BuiltInCommandContext missingArgCtx = CreateBuiltInContext(
                CommandTestHarness.CreateChatCommand("so", []),
                "bot.so",
                "so",
                replies);
            await noServiceHandler.ExecuteAsync(missingArgCtx, ct);
            _ = replies.Should().ContainSingle().Which.Should().ContainEquivalentOf("usage");

            replies.Clear();
            BuiltInCommandContext unavailableCtx = CreateBuiltInContext(
                CommandTestHarness.CreateChatCommand("so", ["@bob"]),
                "bot.so",
                "so",
                replies);
            await noServiceHandler.ExecuteAsync(unavailableCtx, ct);
            _ = replies.Should().ContainSingle().Which.Should().Contain("unavailable");

            replies.Clear();
            RecordingShoutoutService shoutoutService = new(new RaidShoutoutExecutionResult(
                ChatDispatched: false,
                RenderedChatMessage: "Go follow bob!",
                NativeStatus: NativeShoutoutOutcome.Sent,
                ClipTriggered: false));
            ShoutoutCommandHandler handlerWithStore = new(shoutoutService, rig.WorkspaceStore, rig.Localizer);

            BuiltInCommandContext storeFallbackCtx = CreateBuiltInContext(
                CommandTestHarness.CreateChatCommand("so", ["@bob"], channelId: "", channelName: "streamer"),
                "bot.so",
                "so",
                replies);
            await handlerWithStore.ExecuteAsync(storeFallbackCtx, ct);
            _ = shoutoutService.LastRequest.Should().NotBeNull();
            _ = shoutoutService.LastRequest.FromBroadcasterId.Should().Be("chan-1");
            _ = shoutoutService.LastRequest.TargetLoginOrId.Should().Be("bob");
            _ = replies.Should().ContainSingle().Which.Should().Be("Go follow bob!");

            replies.Clear();
            Guid unknownWs = Guid.NewGuid();
            BuiltInCommandContext nameFallbackCtx = CreateBuiltInContext(
                CommandTestHarness.CreateChatCommand("so", ["carol"], channelId: "", channelName: "fallback-chan", workspaceId: unknownWs),
                "bot.so",
                "so",
                replies);
            await handlerWithStore.ExecuteAsync(nameFallbackCtx, ct);
            _ = shoutoutService.LastRequest.FromBroadcasterId.Should().Be("fallback-chan");
        }
    }

    #endregion

    #region LurkAndUnlurkCommandHandlers

    /// <summary>
    /// Verifies <see cref="LurkCommandHandler"/> and <see cref="UnlurkCommandHandler"/> across DI/context/whisper fallback branches.
    /// </summary>
    [Fact]
    [Trait("Member", "ExecuteAsync")]
    public async Task LurkAndUnlurkCommandHandlersWhenInvokedWithWhisperAndServicesCoversFallbackBranches()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        List<string> replies = [];
        FakeTimeProvider clock = new(new DateTimeOffset(2026, 6, 1, 12, 0, 0, TimeSpan.Zero));
        TagRegistry registry = CoreTagRegistryFactory.CreateDefaultRegistry();
        StubEventSettingsStore eventSettings = new(new WorkspaceEventSettings
        {
            LurkMessageTemplate = "Bye @{sender}! {upper lurk}",
            UnlurkMessageTemplate = "Welcome back @{sender} after {duration} ({1})! {lower back}",
            LurkSuppressMentions = true,
        });
        StubSessionTracker sessionTracker = new();

        LurkCommandHandler lurkHandler = new(sessionTracker, eventSettings, tagRegistry: registry);
        UnlurkCommandHandler unlurkHandler = new(sessionTracker, triggerDispatcher: new StubActionBlockTriggerDispatcher([]), eventSettings, tagRegistry: registry);

        WhisperCommand whisper = CommandTestHarness.CreateWhisperCommand("lurk", username: "alice_login", displayName: "Alice Display");
        BuiltInCommandContext lurkCtx = CreateBuiltInContext(whisper, "bot.lurk", "lurk", replies, timeProvider: clock);
        await lurkHandler.ExecuteAsync(lurkCtx, ct);
        _ = replies.Should().ContainSingle().Which.Should().NotContain("@");

        clock.Advance(TimeSpan.FromMinutes(15));
        replies.Clear();
        BuiltInCommandContext unlurkCtx = CreateBuiltInContext(whisper, "bot.unlurk", "unlurk", replies, timeProvider: clock);
        await unlurkHandler.ExecuteAsync(unlurkCtx, ct);
        _ = replies.Should().ContainSingle().Which.Should().NotContain("@");

        _ = LurkResponseHelper.IsLurkCommand(CommandTestHarness.CreateChatCommand("bot", ["lurk"])).Should().BeTrue();
        _ = LurkResponseHelper.IsUnlurkCommand(CommandTestHarness.CreateChatCommand("bot", ["unlurk"])).Should().BeTrue();

        ServiceCollection services = new();
        _ = services.AddSingleton<IStreamSessionTracker>(sessionTracker);
        _ = services.AddSingleton<IWorkspaceEventSettingsStore>(eventSettings);
        _ = services.AddSingleton<ITagRegistry>(registry);
        _ = services.AddSingleton<IActionBlockTriggerDispatcher>(new StubActionBlockTriggerDispatcher([]));
        using ServiceProvider sp = services.BuildServiceProvider();

        LurkCommandHandler diLurk = new();
        UnlurkCommandHandler diUnlurk = new();
        WhisperCommand blankIdWhisper = whisper with
        {
            Sender = new ChatUser("twitch", "   ", "bob_login", "Bob Display"),
        };

        replies.Clear();
        await diLurk.ExecuteAsync(CreateBuiltInContext(blankIdWhisper, "bot.lurk", "lurk", replies, timeProvider: clock, services: sp), ct);
        _ = replies.Should().ContainSingle();

        replies.Clear();
        await diUnlurk.ExecuteAsync(CreateBuiltInContext(blankIdWhisper, "bot.unlurk", "unlurk", replies, timeProvider: clock, services: sp), ct);
        _ = replies.Should().ContainSingle();

        replies.Clear();
        await diUnlurk.ExecuteAsync(CreateBuiltInContext(blankIdWhisper, "bot.unlurk", "unlurk", replies, timeProvider: clock, services: sp), ct);
        _ = replies.Should().ContainSingle().Which.Should().ContainEquivalentOf("lurk");

        using ServiceProvider emptySp = new ServiceCollection().BuildServiceProvider();
        replies.Clear();
        await diLurk.ExecuteAsync(CreateBuiltInContext(blankIdWhisper, "bot.lurk", "lurk", replies, timeProvider: clock, services: emptySp), ct);
        _ = replies.Should().ContainSingle();

        replies.Clear();
        await diUnlurk.ExecuteAsync(CreateBuiltInContext(blankIdWhisper, "bot.unlurk", "unlurk", replies, timeProvider: clock, services: emptySp), ct);
        _ = replies.Should().ContainSingle();
    }

    #endregion

    #region BotCommandSubCommandHandler

    /// <summary>
    /// Verifies validation, error, missing repository/store, toggle, count, cooldown, cost/reward, permission, and scoped invalidation paths.
    /// </summary>
    [Fact]
    [Trait("Member", "ExecuteAsync")]
    public async Task BotCommandSubCommandHandlerWhenExercisingAllSubCommandsAndErrorsHandlesEveryBranch()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        CommandTestHarness.DispatcherTestRig rig = CommandTestHarness.CreateRig();
        await using (rig)
        {
            List<string> replies = [];
            BotCommandSubCommandHandler noRepo = new();
            await noRepo.ExecuteAsync(CreateBuiltInContext(CommandTestHarness.CreateChatCommand("bot", ["add", "hi", "yo"]), "bot.command", "command", replies), ct);
            _ = replies.Should().ContainSingle().Which.Should().Contain("not configured");

            ServiceCollection sc = new();
            _ = sc.AddSingleton<IPermissionService>(rig.PermissionService);
            using ServiceProvider sp = sc.BuildServiceProvider();

            BotCommandSubCommandHandler scopedHandler = new(
                rig.CommandRepository,
                rig.PermissionStore,
                sp.GetRequiredService<IServiceScopeFactory>(),
                rig.TagRegistry,
                rig.Localizer);

            string[][] invalidCalls =
            [
                [],
                ["unknownverb"],
                ["add", "hi"],
                ["add", "!!!", "hi"],
                ["edit", "hi"],
                ["edit", "!!!", "hi"],
                ["edit", "missing", "hi"],
                ["delete"],
                ["delete", "!!!"],
                ["delete", "missing"],
                ["permission", "hi", "Moderators"],
                ["permission", "hi", "Moderators", "bogus"],
                ["permission", "missing", "Moderators", "allow"],
                ["cooldown", "hi"],
                ["cooldown", "hi", "-bogus", "10"],
                ["cooldown", "hi", "-5"],
                ["cooldown", "missing", "10"],
                ["cost", "hi"],
                ["cost", "hi", "-1"],
                ["cost", "missing", "10"],
                ["reward", "hi"],
                ["reward", "hi", "-1"],
                ["reward", "missing", "10"],
                ["count", "hi"],
                ["count", "!!!", "inc"],
                ["count", "missing", "inc"],
                ["count", "hi", "   "],
                ["toggle"],
                ["toggle", "!!!"],
                ["toggle", "missing"],
                ["toggle", "hi", "maybe"],
            ];

            foreach (string[] args in invalidCalls)
            {
                replies.Clear();
                BuiltInCommandContext ctx = CreateBuiltInContext(
                    CommandTestHarness.CreateChatCommand("command", args, rawArguments: string.Join(' ', args)),
                    "bot.command",
                    "command",
                    replies);
                await scopedHandler.ExecuteAsync(ctx, ct);
                _ = replies.Should().NotBeEmpty();
            }

            await rig.CommandRepository.UpsertAsync(new CustomCommand
            {
                Id = Guid.NewGuid(),
                WorkspaceId = CommandTestHarness.DefaultWorkspaceId,
                Trigger = "hi",
                RoutineJson = CommandRoutine.FromPlainText("hello").ToJson(),
                IsEnabled = true,
            }, ct);

            replies.Clear();
            await scopedHandler.ExecuteAsync(CreateBuiltInContext(CommandTestHarness.CreateChatCommand("command", ["add", "hi", "dup"], rawArguments: "add hi dup"), "bot.command", "command", replies), ct);
            _ = replies.Should().ContainSingle().Which.Should().Contain("already exists");

            BotCommandSubCommandHandler noPermStore = new(rig.CommandRepository, permissionStore: null, scopeFactory: null, rig.TagRegistry, rig.Localizer);
            replies.Clear();
            await noPermStore.ExecuteAsync(CreateBuiltInContext(CommandTestHarness.CreateChatCommand("command", ["permission", "hi", "Moderators", "allow"]), "bot.command", "command", replies), ct);
            _ = replies.Should().ContainSingle().Which.Should().Contain("not configured");

            string[][] validMutations =
            [
                ["permission", "hi", "NonExistentGroup", "deny"],
                ["permission", "hi", "Moderators", "allow"],
                ["permission", "hi", "Moderators", "deny"],
                ["permission", "hi", "Moderators", "inherit"],
                ["cooldown", "hi", "-global", "10"],
                ["cooldown", "hi", "-user", "5"],
                ["cost", "hi", "25"],
                ["reward", "hi", "5"],
                ["count", "hi", "none"],
                ["count", "hi", "off"],
                ["count", "hi", "inc"],
                ["count", "hi", "increment"],
                ["count", "hi", "incrementonuse"],
                ["count", "hi", "dec"],
                ["count", "hi", "decrement"],
                ["count", "hi", "decrementonuse"],
                ["count", "hi", "read"],
                ["count", "hi", "readonly"],
                ["count", "hi", "set"],
                ["count", "hi", "setfromarg1"],
                ["count", "hi", "reset"],
                ["count", "hi", "resettozero"],
                ["count", "hi", "param"],
                ["count", "hi", "parameterized"],
                ["count", "hi", "deaths"],
                ["count", "hi", "   ", "inc"],
                ["count", "hi", "inc", "deaths"],
                ["count", "hi", "deaths", "dec"],
                ["count", "hi", "foo", "bar"],
                ["toggle", "hi", "on"],
                ["toggle", "hi", "true"],
                ["toggle", "hi", "enable"],
                ["toggle", "hi", "enabled"],
                ["toggle", "hi", "off"],
                ["toggle", "hi", "false"],
                ["toggle", "hi", "disable"],
                ["toggle", "hi", "disabled"],
                ["toggle", "hi"],
                ["add", "rawfallback", "hello world"],
            ];

            foreach (string[] args in validMutations)
            {
                replies.Clear();
                BuiltInCommandContext ctx = CreateBuiltInContext(
                    CommandTestHarness.CreateChatCommand("command", args, rawArguments: string.Empty),
                    "bot.command",
                    "command",
                    replies);
                await scopedHandler.ExecuteAsync(ctx, ct);
                _ = replies.Should().NotBeEmpty();
            }

            replies.Clear();
            await scopedHandler.ExecuteAsync(CreateBuiltInContext(CommandTestHarness.CreateChatCommand("command", ["delete", "hi"]), "bot.command", "command", replies), ct);
            _ = replies.Should().ContainSingle().Which.Should().Contain("deleted");
        }
    }

    #endregion

    #region BotPluginSubCommandHandler

    /// <summary>
    /// Verifies <see cref="BotPluginSubCommandHandler"/> covers missing managers/stores, invalid arguments, scoped permissions, and denials.
    /// </summary>
    [Fact]
    [Trait("Member", "ExecuteAsync")]
    public async Task BotPluginSubCommandHandlerWhenInvokedAcrossErrorAndScopedPermissionPathsHandlesEveryBranch()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        CommandTestHarness.DispatcherTestRig rig = CommandTestHarness.CreateRig(seedDefaultPermissions: false);
        await using (rig)
        {
            List<string> replies = [];
            ServiceCollection sc = new();
            _ = sc.AddSingleton<IPermissionService>(rig.PermissionService);
            using ServiceProvider sp = sc.BuildServiceProvider();

            BotPluginSubCommandHandler deniedHandler = new(
                new StubPluginManager([]),
                new InMemoryPluginStateStore(),
                sp.GetRequiredService<IServiceScopeFactory>(),
                rig.Localizer);

            await deniedHandler.ExecuteAsync(CreateBuiltInContext(CommandTestHarness.CreateChatCommand("plugin", ["list"]), "bot.plugin", "plugin", replies), ct);
            _ = replies.Should().ContainSingle().Which.Should().Contain("permission");

            await rig.PermissionStore.SetGrantAsync(rig.GlobalGroupId, BuiltInPermissionKeys.FeaturePlugins, PermissionState.Allow, ct);
            await rig.PermissionStore.SetGrantAsync(rig.EveryoneGroupId, BuiltInPermissionKeys.FeaturePlugins, PermissionState.Allow, ct);
            await rig.PermissionService.InvalidateWorkspaceAsync(CommandTestHarness.DefaultWorkspaceId, ct);

            BotPluginSubCommandHandler emptyHandler = new(pluginManager: null, pluginStateStore: null, scopeFactory: null, rig.Localizer);
            string[][] calls =
            [
                [],
                ["bogus"],
                ["list"],
                ["status"],
                ["status", "missing"],
                ["enable"],
                ["disable"],
                ["toggle"],
                ["enable", "demo"],
            ];

            foreach (string[] args in calls)
            {
                replies.Clear();
                await emptyHandler.ExecuteAsync(CreateBuiltInContext(CommandTestHarness.CreateChatCommand("plugin", args), "bot.plugin", "plugin", replies), ct);
                _ = replies.Should().NotBeEmpty();
            }

            IPlugin demoPlugin = new StubSimplePlugin("demo.plugin", "Demo", new Version(1, 0, 0));
            IPlugin corePlugin = new StubSimplePlugin("core.commands", "Core", new Version(1, 0, 0));
            InMemoryPluginStateStore stateStore = new();
            await stateStore.SetEnabledAsync(CommandTestHarness.DefaultWorkspaceId, "demo.plugin", false, ct);

            ServiceCollection mgrServices = new();
            _ = mgrServices.AddSingleton<IPluginManager>(new StubPluginManager([demoPlugin, corePlugin]));
            using ServiceProvider mgrSp = mgrServices.BuildServiceProvider();
            BotPluginSubCommandHandler spHandler = new(mgrSp, stateStore, sp.GetRequiredService<IServiceScopeFactory>(), rig.Localizer);

            await rig.PermissionStore.SetGrantAsync(rig.GlobalGroupId, PluginPermissionKeys.ForPlugin("demo.plugin"), PermissionState.Allow, ct);
            await rig.PermissionStore.SetGrantAsync(rig.EveryoneGroupId, PluginPermissionKeys.ForPlugin("demo.plugin"), PermissionState.Allow, ct);
            await rig.PermissionStore.SetGrantAsync(rig.GlobalGroupId, PluginPermissionKeys.ForPlugin("core.commands"), PermissionState.Allow, ct);
            await rig.PermissionStore.SetGrantAsync(rig.EveryoneGroupId, PluginPermissionKeys.ForPlugin("core.commands"), PermissionState.Allow, ct);
            await rig.PermissionService.InvalidateWorkspaceAsync(CommandTestHarness.DefaultWorkspaceId, ct);

            replies.Clear();
            await spHandler.ExecuteAsync(CreateBuiltInContext(CommandTestHarness.CreateChatCommand("plugin", ["list"]), "bot.plugin", "plugin", replies), ct);
            _ = replies.Should().ContainSingle().Which.Should().Contain("demo.plugin (disabled)");

            replies.Clear();
            await spHandler.ExecuteAsync(CreateBuiltInContext(CommandTestHarness.CreateChatCommand("plugin", ["status", "missing"]), "bot.plugin", "plugin", replies), ct);
            _ = replies.Should().ContainSingle().Which.Should().Contain("not found");

            replies.Clear();
            await spHandler.ExecuteAsync(CreateBuiltInContext(CommandTestHarness.CreateChatCommand("plugin", ["enable", "missing"]), "bot.plugin", "plugin", replies), ct);
            _ = replies.Should().ContainSingle().Which.Should().Contain("not found");

            replies.Clear();
            await spHandler.ExecuteAsync(CreateBuiltInContext(CommandTestHarness.CreateChatCommand("plugin", ["disable", "core.commands"]), "bot.plugin", "plugin", replies), ct);
            _ = replies.Should().ContainSingle().Which.Should().Contain("cannot be disabled");

            replies.Clear();
            await spHandler.ExecuteAsync(CreateBuiltInContext(CommandTestHarness.CreateChatCommand("plugin", ["enable", "demo.plugin"]), "bot.plugin", "plugin", replies), ct);
            _ = replies.Should().ContainSingle().Which.Should().Contain("enabled");

            replies.Clear();
            await spHandler.ExecuteAsync(CreateBuiltInContext(CommandTestHarness.CreateChatCommand("plugin", ["toggle", "demo.plugin"]), "bot.plugin", "plugin", replies), ct);
            _ = replies.Should().ContainSingle().Which.Should().Contain("disabled");

            await rig.PermissionStore.SetGrantAsync(rig.GlobalGroupId, PluginPermissionKeys.ForPlugin("demo.plugin"), PermissionState.Deny, ct);
            await rig.PermissionStore.SetGrantAsync(rig.EveryoneGroupId, PluginPermissionKeys.ForPlugin("demo.plugin"), PermissionState.Deny, ct);
            await rig.PermissionService.InvalidateWorkspaceAsync(CommandTestHarness.DefaultWorkspaceId, ct);
            replies.Clear();
            await spHandler.ExecuteAsync(CreateBuiltInContext(CommandTestHarness.CreateChatCommand("plugin", ["status", "demo.plugin"]), "bot.plugin", "plugin", replies), ct);
            _ = replies.Should().ContainSingle().Which.Should().Contain("permission");
        }
    }

    #endregion

    #region CommandRoutine

    /// <summary>
    /// Verifies case-insensitive JSON parsing, unknown steps, non-object steps, and malformed fallback in <see cref="CommandRoutine.Parse"/>.
    /// </summary>
    [Fact]
    [Trait("Member", "Parse")]
    public void CommandRoutineWhenParsingEdgeCaseJsonHandlesCaseInsensitivityAndFallbacks()
    {
        _ = CommandRoutine.FromPlainText(" ").Steps.Should().BeEmpty();
        _ = CommandRoutine.Parse("{\"other\":1}").GetChatMessages().Should().ContainSingle().Which.Should().Be("{\"other\":1}");
        _ = CommandRoutine.Parse("{\"STEPS\":[123,{\"$TYPE\":\"chat.send\",\"MESSAGE\":\"hi\"},{\"$type\":\"chat.send\",\"message\":123},{\"$type\":\"custom.step\",\"x\":1}]}")
            .Steps.Should().HaveCountGreaterThanOrEqualTo(3);
    }

    #endregion

    #region CommandDispatcher

    /// <summary>
    /// Verifies Action Block commands, script commands, timer commands, chain guards, cooldowns, insufficient points, and disposal in <see cref="CommandDispatcher"/>.
    /// </summary>
    [Fact]
    [Trait("Member", "DispatchAsync")]
    public async Task CommandDispatcherWhenDispatchingActionBlocksScriptsTimersAndEdgeCasesHandlesAllBranches()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        CommandTestHarness.DispatcherTestRig rig = CommandTestHarness.CreateRig();
        await using (rig)
        {
            Guid wsId = CommandTestHarness.DefaultWorkspaceId;
            Guid taskId = Guid.NewGuid();
            Guid scriptId = Guid.NewGuid();
            Guid timerId = Guid.NewGuid();

            StubActionBlockStore abStore = new([
                new WorkspaceActionBlockProfile
                {
                    Id = Guid.NewGuid(),
                    WorkspaceId = wsId,
                    Name = "CmdProfile",
                    IsEnabled = true,
                    AttachedTaskId = taskId,
                    Trigger = new ProfileTriggerDefinition
                    {
                        TriggerId = BuiltInTriggerIds.ChatCommand,
                        CommandTrigger = "abcmd",
                    },
                },
            ]);
            StubActionBlockTriggerDispatcher abDispatcher = new([
                new ActionExecutionTrace(Guid.NewGuid(), true, 1, TimeSpan.Zero, [], new Dictionary<string, string>(), []),
            ]);
            StubWorkspaceScriptStore scriptStore = new([
                new WorkspaceScript
                {
                    Id = scriptId,
                    WorkspaceId = wsId,
                    Path = "disabled.js",
                    IsEnabled = false,
                    RegisteredCommands = [new ScriptCommandRegistration("offjs")],
                },
                new WorkspaceScript
                {
                    Id = Guid.NewGuid(),
                    WorkspaceId = wsId,
                    Path = "active.js",
                    IsEnabled = true,
                    RegisteredCommands = [new ScriptCommandRegistration("jscmd", GlobalCooldownSeconds: 10)],
                },
            ]);
            StubRunJsActionExecutor jsExecutor = new(new ScriptExecutionResult(true));
            StubTimerRepository timerRepo = new([
                new WorkspaceTimer
                {
                    Id = timerId,
                    WorkspaceId = wsId,
                    PoolName = "T1",
                    CommandTrigger = "tcmd",
                    IsCommandEnabled = true,
                    MarkSentOnCommandTrigger = true,
                    RoutineJson = CommandRoutine.FromPlainText("timer says hi").ToJson(),
                },
                new WorkspaceTimer
                {
                    Id = Guid.NewGuid(),
                    WorkspaceId = wsId,
                    PoolName = "TCancel",
                    CommandTrigger = "tcancel",
                    IsCommandEnabled = true,
                    RoutineJson = CommandRoutine.FromPlainText("{cancel}nope").ToJson(),
                },
            ]);
            StubSmartTimerService smartTimers = new();
            StubCommandGroupRepository groupRepo = new();

            ServiceCollection sc = new();
            _ = sc.AddSingleton<IActionBlockStore>(abStore);
            _ = sc.AddSingleton<IActionBlockTriggerDispatcher>(abDispatcher);
            _ = sc.AddSingleton<IWorkspaceScriptStore>(scriptStore);
            _ = sc.AddSingleton<IRunJsActionExecutor>(jsExecutor);
            _ = sc.AddSingleton<ICommandGroupRepository>(groupRepo);
            _ = sc.AddSingleton<IPermissionService>(rig.PermissionService);
            using ServiceProvider sp = sc.BuildServiceProvider();

            BuiltInCommandRegistry builtIn = new([new ThrowingBuiltInHandler()], rig.KeyValueStore, rig.Localizer);
            using CommandDispatcher dispatcher = new(
                builtIn,
                rig.AstCache,
                rig.CooldownTracker,
                rig.TagRegistry,
                rig.TimeProvider,
                NullLogger<CommandDispatcher>.Instance,
                sp.GetRequiredService<IServiceScopeFactory>(),
                sp,
                rig.CommandRepository,
                rig.CounterStore,
                rig.LoyaltyStore,
                rig.WorkspaceStore,
                rig.KeyValueStore,
                rig.StreamStatusProvider,
                rig.OutboundDispatcher,
                rig.Localizer,
                commandGroupRepository: groupRepo,
                eventBus: rig.EventBus,
                timerRepository: timerRepo,
                smartTimerService: smartTimers);

            _ = (await dispatcher.DispatchAsync(CommandTestHarness.CreateChatCommand("   "), ct)).Status.Should().Be(CommandDispatchStatus.NotFound);

            Dictionary<string, string> deepMeta = new() { [BotCmdTagHandler.ChainDepthMetadataKey] = "99" };
            _ = (await dispatcher.DispatchAsync(CommandTestHarness.CreateChatCommand("hi", metadata: deepMeta), ct)).Status.Should().Be(CommandDispatchStatus.Failed);

            _ = (await dispatcher.DispatchAsync(CommandTestHarness.CreateChatCommand("bot", []), ct)).Status.Should().Be(CommandDispatchStatus.NotFound);
            _ = (await dispatcher.DispatchAsync(CommandTestHarness.CreateChatCommand("bot", ["nosuchsub"]), ct)).Status.Should().Be(CommandDispatchStatus.NotFound);

            _ = (await dispatcher.DispatchAsync(CommandTestHarness.CreateChatCommand("boom"), ct)).Status.Should().Be(CommandDispatchStatus.Failed);
            _ = (await dispatcher.DispatchAsync(CommandTestHarness.CreateChatCommand("abcmd"), ct)).Executed.Should().BeTrue();
            _ = (await dispatcher.DispatchAsync(CommandTestHarness.CreateChatCommand("jscmd"), ct)).Executed.Should().BeTrue();
            _ = (await dispatcher.DispatchAsync(CommandTestHarness.CreateChatCommand("jscmd"), ct)).Status.Should().Be(CommandDispatchStatus.OnGlobalCooldown);
            _ = (await dispatcher.DispatchAsync(CommandTestHarness.CreateChatCommand("tcmd"), ct)).Executed.Should().BeTrue();
            _ = smartTimers.MarkedTimerIds.Should().Contain(timerId);
            _ = (await dispatcher.DispatchAsync(CommandTestHarness.CreateChatCommand("tcancel"), ct)).Executed.Should().BeTrue();

            await rig.CommandRepository.UpsertAsync(new CustomCommand
            {
                Id = Guid.NewGuid(),
                WorkspaceId = wsId,
                Trigger = "paid",
                CostPoints = 100,
                DeliveryMode = CommandDeliveryMode.ThreadedReply,
                RoutineJson = CommandRoutine.FromPlainText("paid!").ToJson(),
                IsEnabled = true,
            }, ct);
            _ = (await dispatcher.DispatchAsync(CommandTestHarness.CreateWhisperCommand("paid"), ct)).Status.Should().Be(CommandDispatchStatus.InsufficientPoints);
            _ = (await dispatcher.DispatchAsync(CommandTestHarness.CreateChatCommand("paid"), ct)).Status.Should().Be(CommandDispatchStatus.InsufficientPoints);

            await rig.AstCache.InvalidateAsync(null, ct);
            dispatcher.Dispose();
            dispatcher.Dispose();

            _ = CommandDispatcher.StripFirstToken(" ").Should().BeEmpty();
            _ = CommandDispatcher.StripFirstToken("\"hello \\\"world\\\"\" rest").Should().Be("rest");
            _ = CommandDispatcher.StripFirstToken("one two").Should().Be("two");
        }
    }

    #endregion

    #region GroupCmdCommandHandler

    /// <summary>
    /// Verifies blank group name, missing repositories, missing game restriction, and game match branches in <see cref="GroupCmdCommandHandler"/>.
    /// </summary>
    [Fact]
    [Trait("Member", "ExecuteAsync")]
    public async Task GroupCmdCommandHandlerWhenInvokedAcrossMissingAndRestrictedBranchesSendsExpectedReplies()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        CommandTestHarness.DispatcherTestRig rig = CommandTestHarness.CreateRig();
        await using (rig)
        {
            List<string> replies = [];
            GroupCmdCommandHandler noRepos = new();
            await noRepos.ExecuteAsync(CreateBuiltInContext(CommandTestHarness.CreateChatCommand("groupcmd", [" "]), "bot.groupcmd", "groupcmd", replies), ct);
            _ = replies.Should().ContainSingle().Which.Should().ContainEquivalentOf("usage");

            replies.Clear();
            await noRepos.ExecuteAsync(CreateBuiltInContext(CommandTestHarness.CreateChatCommand("groupcmd", ["fun"]), "bot.groupcmd", "groupcmd", replies), ct);
            _ = replies.Should().ContainSingle().Which.Should().Contain("unavailable");

            Guid groupId = Guid.NewGuid();
            StubCommandGroupRepository groupRepo = new([
                new WorkspaceCommandGroup { Id = groupId, WorkspaceId = CommandTestHarness.DefaultWorkspaceId, Name = "Fun", IsEnabled = true },
            ]);
            GroupCmdCommandHandler handler = new(groupRepo, rig.CommandRepository, rig.StreamStatusProvider, rig.Localizer);
            replies.Clear();
            await handler.ExecuteAsync(CreateBuiltInContext(CommandTestHarness.CreateChatCommand("groupcmd", ["Fun"]), "bot.groupcmd", "groupcmd", replies), ct);
            _ = replies.Should().ContainSingle().Which.Should().Contain("Fun");
        }
    }

    #endregion

    #region CooldownTrackerAndParsers

    /// <summary>
    /// Verifies cooldown restoration, whisper parser failure, argument quote escapes, and formatter edge cases.
    /// </summary>
    [Fact]
    [Trait("Member", "RestoreCooldown")]
    public void CooldownTrackerParserAndFormatterWhenExercisingEdgeCasesBehaveDeterministically()
    {
        FakeTimeProvider clock = new(new DateTimeOffset(2026, 6, 1, 12, 0, 0, TimeSpan.Zero));
        CommandCooldownTracker tracker = new(clock);
        Guid wsId = Guid.NewGuid();

        _ = tracker.RecordExecution(wsId, "b", "twitch", "u1", 30, 30);
        clock.Advance(TimeSpan.FromSeconds(5));
        CooldownSnapshot second = tracker.RecordExecution(wsId, "b", "twitch", "u1", 30, 30);
        tracker.RestoreCooldown(second);
        _ = tracker.CheckCooldown(wsId, "b", "twitch", "u1", 30, 30).Remaining.Should().BeCloseTo(TimeSpan.FromSeconds(25), TimeSpan.FromMilliseconds(10));

        _ = CommandMessageParser.TryParse("plain text", "!", out _).Should().BeFalse();
        _ = CommandMessageParser.TryParse("!hi arg", "!", out ParsedCommandMessage? parsedSingle).Should().BeTrue();
        _ = parsedSingle!.Trigger.Should().Be("hi");

        WhisperCommand whisper = CommandTestHarness.CreateWhisperCommand("notprefix");
        IWhisper rawWhisper = new WhisperMessage(
            whisper.WorkspaceId,
            whisper.PlatformId,
            whisper.MessageId,
            whisper.Sender,
            "no prefix here",
            whisper.ReceivedAtUtc);
        _ = CommandMessageParser.TryParseWhisperCommand(rawWhisper, ["!"], out _).Should().BeFalse();

        IReadOnlyList<string> args = CommandMessageParser.ParseArguments("  'it\\'s ok'  plain  ");
        _ = args.Should().Equal("it's ok", "plain");

        _ = CommandResponseFormatter.FormatTemplate(string.Empty, "Alice", []).Should().BeEmpty();
        _ = CommandResponseFormatter.FormatTemplate("hello {unknown} {1}", "Alice", []).Should().Be("hello {unknown} {1}");
    }

    #endregion

    #region KeywordListenerAndAstCacheAndRegistry

    /// <summary>
    /// Verifies keyword mention stripping, invalidation, scoped permission lookup, AST cache cluster invalidation, and registry edges.
    /// </summary>
    [Fact]
    [Trait("Member", "EvaluateMessageAsync")]
    public async Task KeywordListenerAstCacheAndRegistryWhenExercisingEdgePathsCompleteCleanly()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        CommandTestHarness.DispatcherTestRig rig = CommandTestHarness.CreateRig();
        await using (rig)
        {
            _ = KeywordListenerService.StripUserMentions(" ").Should().BeEmpty();

            RecordingClusterInvalidator clusterInvalidator = new();
            using CommandAstCache clusterCache = new(rig.TagRegistry, rig.EventBus, rig.HybridCache, clusterInvalidator);
            await clusterCache.InvalidateAsync(CommandTestHarness.DefaultWorkspaceId, ct);
            _ = clusterInvalidator.InvalidatedTags.Should().NotBeEmpty();
            clusterCache.Dispose();
            clusterCache.Dispose();

            BuiltInCommandRegistry emptyStoreRegistry = new([], keyValueStore: null, rig.Localizer);
            Func<Task> setAliasWithoutStore = () => emptyStoreRegistry.SetTopLevelAliasEnabledAsync(CommandTestHarness.DefaultWorkspaceId, "bot.hi", true, ct).AsTask();
            _ = await setAliasWithoutStore.Should().ThrowAsync<InvalidOperationException>();
            _ = (await emptyStoreRegistry.IsTopLevelAliasEnabledAsync(CommandTestHarness.DefaultWorkspaceId, " ", ct)).Should().BeFalse();

            StubKeywordRepository kwRepo = new([
                new WorkspaceKeyword
                {
                    Id = Guid.NewGuid(),
                    WorkspaceId = CommandTestHarness.DefaultWorkspaceId,
                    Name = "BadRegex",
                    Pattern = "(unclosed",
                    IsRegex = true,
                    IsEnabled = true,
                    RoutineJson = CommandRoutine.FromPlainText("never").ToJson(),
                },
                new WorkspaceKeyword
                {
                    Id = Guid.NewGuid(),
                    WorkspaceId = CommandTestHarness.DefaultWorkspaceId,
                    Name = "EmptyRoutine",
                    Pattern = "emptykw",
                    IsRegex = false,
                    IsEnabled = true,
                    RoutineJson = string.Empty,
                },
            ]);
            ServiceCollection sc = new();
            _ = sc.AddSingleton<IPermissionService>(rig.PermissionService);
            using ServiceProvider sp = sc.BuildServiceProvider();

            using KeywordListenerService listener = new(
                rig.CooldownTracker,
                rig.TagRegistry,
                kwRepo,
                rig.StreamStatusProvider,
                rig.OutboundDispatcher,
                sp.GetRequiredService<IServiceScopeFactory>(),
                sp,
                rig.EventBus,
                rig.CounterStore,
                rig.LoyaltyStore,
                rig.KeyValueStore,
                rig.Localizer,
                safeExternalHttpClient: null,
                rig.TimeProvider,
                NullLogger<KeywordListenerService>.Instance);

            ChatMessage msg = new(
                CommandTestHarness.DefaultWorkspaceId,
                "twitch",
                "m1",
                new ChatUser("twitch", "u1", "alice", "Alice"),
                new ChatChannel(CommandTestHarness.DefaultWorkspaceId, "twitch", "c1", "streamer"),
                "emptykw",
                DateTimeOffset.UtcNow);
            KeywordEvaluationResult eval = await listener.EvaluateMessageAsync(msg, currentGame: null, ct);
            _ = eval.MatchedCount.Should().Be(1);

            TaskCompletionSource invalidatedTcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
            using IDisposable sub = rig.EventBus.Subscribe<CommandsInvalidatedEvent>((_, _) =>
            {
                _ = invalidatedTcs.TrySetResult();
                return ValueTask.CompletedTask;
            });
            await rig.EventBus.PublishAsync(new CommandsInvalidatedEvent(null), ct);
            await invalidatedTcs.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);
            listener.Dispose();
            listener.Dispose();
        }
    }

    #endregion

    /// <summary>
    /// Creates a <see cref="BuiltInCommandContext"/> capturing replies in <paramref name="replies"/>.
    /// </summary>
    /// <param name="invocation">Inbound command invocation.</param>
    /// <param name="commandId">Canonical command identifier.</param>
    /// <param name="matchedTrigger">Matched trigger string.</param>
    /// <param name="replies">List receiving reply strings.</param>
    /// <param name="timeProvider">Optional time provider.</param>
    /// <param name="services">Optional service provider.</param>
    /// <returns>A populated <see cref="BuiltInCommandContext"/>.</returns>
    private static BuiltInCommandContext CreateBuiltInContext(
        ICommandInvocation invocation,
        string commandId,
        string matchedTrigger,
        List<string> replies,
        TimeProvider? timeProvider = null,
        IServiceProvider? services = null) =>
        new(
            invocation,
            commandId,
            matchedTrigger,
            isSubCommandInvocation: false,
            invocation.Arguments,
            invocation.RawArguments,
            invocation.Sender.ToIdentity(),
            new CapturingOutboundChatDispatcher(replies),
            channelIdResolver: null,
            localizer: null,
            timeProvider: timeProvider,
            services: services);

    /// <summary>
    /// Outbound chat dispatcher capturing enqueued message text.
    /// </summary>
    /// <param name="replies">Target list for message text.</param>
    private sealed class CapturingOutboundChatDispatcher(List<string> replies) : IOutboundChatDispatcher
    {
        /// <inheritdoc/>
        public ValueTask EnqueueAsync(OutboundChatMessage message, CancellationToken cancellationToken = default)
        {
            replies.Add(message.Message);
            return ValueTask.CompletedTask;
        }
    }

    /// <summary>
    /// Stub shoutout service capturing the latest manual shoutout request.
    /// </summary>
    /// <param name="result">Result to return.</param>
    private sealed class RecordingShoutoutService(RaidShoutoutExecutionResult result) : IRaidShoutoutService
    {
        /// <summary>
        /// Gets the most recent manual shoutout request.
        /// </summary>
        public ManualShoutoutRequest? LastRequest { get; private set; }

        /// <inheritdoc/>
        public ValueTask<RaidShoutoutExecutionResult> ExecuteRaidAutoShoutoutAsync(RaidAutoShoutoutRequest request, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(result);

        /// <inheritdoc/>
        public ValueTask<RaidShoutoutExecutionResult> ExecuteManualShoutoutAsync(ManualShoutoutRequest request, CancellationToken cancellationToken = default)
        {
            this.LastRequest = request;
            return ValueTask.FromResult(result);
        }

        /// <inheritdoc/>
        public ValueTask<int> ProcessQueuedShoutoutsAsync(CancellationToken cancellationToken = default) => ValueTask.FromResult(0);

        /// <inheritdoc/>
        public int GetQueuedCount(Guid workspaceId, string platformId, string fromBroadcasterId) => 0;
    }

    /// <summary>
    /// Stub <see cref="IWorkspaceEventSettingsStore"/> returning fixed settings.
    /// </summary>
    /// <param name="settings">Settings to return.</param>
    private sealed class StubEventSettingsStore(WorkspaceEventSettings settings) : IWorkspaceEventSettingsStore
    {
        /// <inheritdoc/>
        public ValueTask<WorkspaceEventSettings> GetAsync(Guid workspaceId, CancellationToken cancellationToken = default) => ValueTask.FromResult(settings);

        /// <inheritdoc/>
        public ValueTask<WorkspaceEventSettings> UpsertAsync(WorkspaceEventSettings updatedSettings, CancellationToken cancellationToken = default) => ValueTask.FromResult(updatedSettings);
    }

    /// <summary>
    /// Stub <see cref="IStreamSessionTracker"/> tracking lurk timestamps in memory.
    /// </summary>
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Style", "IDE0060:Remove unused parameter", Justification = "In-memory test double implementing IStreamSessionTracker.")]
    private sealed class StubSessionTracker : IStreamSessionTracker
    {
        /// <summary>
        /// Active lurk start times by user ID.
        /// </summary>
        private readonly Dictionary<string, DateTimeOffset> _lurks = [];

        /// <inheritdoc/>
        public ValueTask<bool> IsStreamLiveAsync(Guid workspaceId, string? platformId = null, CancellationToken cancellationToken = default) => ValueTask.FromResult(true);

        /// <inheritdoc/>
        public ValueTask<string?> GetCurrentGameCategoryAsync(Guid workspaceId, string? platformId = null, CancellationToken cancellationToken = default) => ValueTask.FromResult<string?>("Just Chatting");

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<string>> GetActiveStreamPlatformIdsAsync(Guid workspaceId, CancellationToken cancellationToken = default) => ValueTask.FromResult<IReadOnlyList<string>>(["twitch"]);

        /// <inheritdoc/>
        public static ValueTask<DateTimeOffset?> GetStreamStartedAtUtcAsync(Guid workspaceId, string? platformId = null, CancellationToken cancellationToken = default) => ValueTask.FromResult<DateTimeOffset?>(DateTimeOffset.UtcNow);

        /// <inheritdoc/>
        public static ValueTask<string?> GetLastChatterUsernameAsync(Guid workspaceId, string? platformId = null, CancellationToken cancellationToken = default) => ValueTask.FromResult<string?>(null);

        /// <inheritdoc/>
        public static ValueTask RecordChatterMessageAsync(Guid workspaceId, string platformId, string platformUserId, string username, string displayName, DateTimeOffset timestampUtc, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc/>
        public ValueTask<bool> IsViewerLurkingAsync(Guid workspaceId, string platformId, string platformUserId, CancellationToken cancellationToken = default) => ValueTask.FromResult(this._lurks.ContainsKey(platformUserId));

        /// <inheritdoc/>
        public ValueTask<DateTimeOffset?> GetLurkStartedAtUtcAsync(Guid workspaceId, string platformId, string platformUserId, CancellationToken cancellationToken = default) => ValueTask.FromResult<DateTimeOffset?>(this._lurks.TryGetValue(platformUserId, out DateTimeOffset ts) ? ts : null);

        /// <inheritdoc/>
        public ValueTask RecordViewerLurkAsync(Guid workspaceId, string platformId, string platformUserId, DateTimeOffset startedAtUtc, CancellationToken cancellationToken = default)
        {
            this._lurks[platformUserId] = startedAtUtc;
            return ValueTask.CompletedTask;
        }

        /// <inheritdoc/>
        public ValueTask<DateTimeOffset?> ClearViewerLurkAsync(Guid workspaceId, string platformId, string platformUserId, CancellationToken cancellationToken = default) => this._lurks.Remove(platformUserId, out DateTimeOffset ts)
                ? ValueTask.FromResult<DateTimeOffset?>(ts)
                : ValueTask.FromResult<DateTimeOffset?>(null);

        /// <inheritdoc/>
        public void OnStreamOnline(Guid workspaceId, string platformId, string? streamId = null, string? currentGame = null, string? currentTitle = null, string? currentCategoryId = null)
        {
        }

        /// <inheritdoc/>
        public void OnStreamOffline(Guid workspaceId, string platformId)
        {
        }

        /// <inheritdoc/>
        public void OnChannelUpdate(Guid workspaceId, string platformId, string? currentGame = null, string? currentTitle = null, string? currentCategoryId = null)
        {
        }

        /// <inheritdoc/>
        public StreamSessionState? GetSessionState(Guid workspaceId, string? platformId = null) => null;

        /// <inheritdoc/>
        public bool TryRecordFirstChatOfStream(Guid workspaceId, string platformId, string platformUserId) => false;

        /// <inheritdoc/>
        public void SetLurking(Guid workspaceId, string platformId, string platformUserId, string? username = null) =>
            this._lurks[platformUserId] = DateTimeOffset.UtcNow;

        /// <inheritdoc/>
        public bool TryEndLurk(Guid workspaceId, string platformId, string platformUserId, out TimeSpan lurkDuration)
        {
            if (this._lurks.Remove(platformUserId, out DateTimeOffset started))
            {
                lurkDuration = DateTimeOffset.UtcNow - started;
                return true;
            }

            lurkDuration = TimeSpan.Zero;
            return false;
        }

        /// <inheritdoc/>
        public bool IsLurking(Guid workspaceId, string platformId, string platformUserId) =>
            this._lurks.ContainsKey(platformUserId);

        /// <inheritdoc/>
        public bool IsLurkingByIdOrUsername(Guid workspaceId, string platformId, string userIdOrUsername) =>
            this._lurks.ContainsKey(userIdOrUsername);

        /// <inheritdoc/>
        public IReadOnlyList<string> GetLurkingUserIds(Guid workspaceId, string? platformId = null) =>
            [.. this._lurks.Keys];
    }

    /// <summary>
    /// Minimal <see cref="IPlugin"/> stub for plugin sub-command tests.
    /// </summary>
    /// <param name="id">Plugin identifier.</param>
    /// <param name="name">Plugin name.</param>
    /// <param name="version">Plugin version.</param>
    private sealed class StubSimplePlugin(string id, string name, Version version) : IPlugin
    {
        /// <inheritdoc/>
        public string Id => id;

        /// <inheritdoc/>
        public string Name => name;

        /// <inheritdoc/>
        public Version Version => version;

        /// <inheritdoc/>
        public ValueTask InitializeAsync(IPluginContext context, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc/>
        public ValueTask ShutdownAsync(CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
    }

    /// <summary>
    /// Minimal <see cref="IPluginManager"/> stub returning configured plugins.
    /// </summary>
    /// <param name="plugins">Registered plugins.</param>
    private sealed class StubPluginManager(IReadOnlyCollection<IPlugin> plugins) : IPluginManager
    {
        /// <inheritdoc/>
        public IReadOnlyCollection<IPlugin> Plugins => plugins;

        /// <inheritdoc/>
        public IPlugin? GetPlugin(string pluginId) => plugins.FirstOrDefault(p => string.Equals(p.Id, pluginId, StringComparison.OrdinalIgnoreCase));

        /// <inheritdoc/>
        public ValueTask InitializeAllAsync(CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc/>
        public ValueTask ShutdownAllAsync(CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
    }

    /// <summary>
    /// Built-in command handler that always throws to cover error isolation in <see cref="CommandDispatcher"/>.
    /// </summary>
    private sealed class ThrowingBuiltInHandler : IBuiltInCommandHandler
    {
        /// <inheritdoc/>
        public string CommandId => "test.boom";

        /// <inheritdoc/>
        public string DefaultSubCommandTrigger => "boom";

        /// <inheritdoc/>
        public IReadOnlyList<string> OptionalTopLevelTriggers => ["boom"];

        /// <inheritdoc/>
        public bool AllowCustomOverride => false;

        /// <inheritdoc/>
        public string? RequiredPermissionKey => null;

        /// <inheritdoc/>
        public ValueTask ExecuteAsync(BuiltInCommandContext context, CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("boom");
    }

    /// <summary>
    /// Stub <see cref="IActionBlockStore"/> returning fixed profiles.
    /// </summary>
    /// <param name="profiles">Configured profiles.</param>
    private sealed class StubActionBlockStore(IReadOnlyList<WorkspaceActionBlockProfile> profiles) : IActionBlockStore
    {
        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<WorkspaceActionBlockTask>> GetTasksAsync(Guid workspaceId, CancellationToken cancellationToken = default) => ValueTask.FromResult<IReadOnlyList<WorkspaceActionBlockTask>>([]);

        /// <inheritdoc/>
        public ValueTask<WorkspaceActionBlockTask?> GetTaskByIdAsync(Guid workspaceId, Guid taskId, CancellationToken cancellationToken = default) => ValueTask.FromResult<WorkspaceActionBlockTask?>(null);

        /// <inheritdoc/>
        public ValueTask<WorkspaceActionBlockTask?> GetTaskByNameAsync(Guid workspaceId, string name, CancellationToken cancellationToken = default) => ValueTask.FromResult<WorkspaceActionBlockTask?>(null);

        /// <inheritdoc/>
        public ValueTask<WorkspaceActionBlockTask> UpsertTaskAsync(WorkspaceActionBlockTask task, CancellationToken cancellationToken = default) => ValueTask.FromResult(task);

        /// <inheritdoc/>
        public ValueTask<bool> DeleteTaskAsync(Guid workspaceId, Guid taskId, CancellationToken cancellationToken = default) => ValueTask.FromResult(false);

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<WorkspaceActionBlockProfile>> GetProfilesAsync(Guid workspaceId, CancellationToken cancellationToken = default) => ValueTask.FromResult(profiles);

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<WorkspaceActionBlockProfile>> GetAllProfilesAsync(CancellationToken cancellationToken = default) => ValueTask.FromResult(profiles);

        /// <inheritdoc/>
        public ValueTask<WorkspaceActionBlockProfile?> GetProfileByIdAsync(Guid workspaceId, Guid profileId, CancellationToken cancellationToken = default) => ValueTask.FromResult(profiles.FirstOrDefault(p => p.Id == profileId));

        /// <inheritdoc/>
        public ValueTask<WorkspaceActionBlockProfile?> GetProfileByNameAsync(Guid workspaceId, string name, CancellationToken cancellationToken = default) => ValueTask.FromResult(profiles.FirstOrDefault(p => p.Name == name));

        /// <inheritdoc/>
        public ValueTask<WorkspaceActionBlockProfile> UpsertProfileAsync(WorkspaceActionBlockProfile profile, CancellationToken cancellationToken = default) => ValueTask.FromResult(profile);

        /// <inheritdoc/>
        public ValueTask<bool> SetProfileEnabledAsync(Guid workspaceId, Guid profileId, bool isEnabled, CancellationToken cancellationToken = default) => ValueTask.FromResult(true);

        /// <inheritdoc/>
        public ValueTask<bool> DeleteProfileAsync(Guid workspaceId, Guid profileId, CancellationToken cancellationToken = default) => ValueTask.FromResult(false);
    }

    /// <summary>
    /// Stub <see cref="IActionBlockTriggerDispatcher"/> returning preset execution traces.
    /// </summary>
    /// <param name="traces">Traces to return.</param>
    private sealed class StubActionBlockTriggerDispatcher(IReadOnlyList<ActionExecutionTrace> traces) : IActionBlockTriggerDispatcher
    {
        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<ActionExecutionTrace>> DispatchEventTriggerAsync(ActionBlockTriggerEvent triggerEvent, CancellationToken cancellationToken = default) => ValueTask.FromResult(traces);

        /// <inheritdoc/>
        public void RecordStreamStatusChange(Guid workspaceId, bool isLive)
        {
        }

        /// <inheritdoc/>
        public ValueTask<int> EvaluateDueSchedulesAsync(CancellationToken cancellationToken = default) => ValueTask.FromResult(0);
    }

    /// <summary>
    /// Stub <see cref="IWorkspaceScriptStore"/> returning fixed scripts.
    /// </summary>
    /// <param name="scripts">Configured scripts.</param>
    private sealed class StubWorkspaceScriptStore(IReadOnlyList<WorkspaceScript> scripts) : IWorkspaceScriptStore
    {
        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<WorkspaceScript>> GetScriptsAsync(Guid workspaceId, CancellationToken cancellationToken = default) => ValueTask.FromResult(scripts);

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<WorkspaceScript>> GetPermanentlyLoadedScriptsAsync(CancellationToken cancellationToken = default) => ValueTask.FromResult(scripts);

        /// <inheritdoc/>
        public ValueTask<WorkspaceScript?> GetByIdAsync(Guid workspaceId, Guid scriptId, CancellationToken cancellationToken = default) => ValueTask.FromResult(scripts.FirstOrDefault(s => s.Id == scriptId));

        /// <inheritdoc/>
        public ValueTask<WorkspaceScript?> GetByPathAsync(Guid workspaceId, string path, CancellationToken cancellationToken = default) => ValueTask.FromResult(scripts.FirstOrDefault(s => s.Path == path));

        /// <inheritdoc/>
        public ValueTask<WorkspaceScript> UpsertAsync(WorkspaceScript script, CancellationToken cancellationToken = default) => ValueTask.FromResult(script);

        /// <inheritdoc/>
        public ValueTask<bool> DeleteAsync(Guid workspaceId, Guid scriptId, CancellationToken cancellationToken = default) => ValueTask.FromResult(false);
    }

    /// <summary>
    /// Stub <see cref="IRunJsActionExecutor"/> returning a fixed script result.
    /// </summary>
    /// <param name="result">Result to return.</param>
    private sealed class StubRunJsActionExecutor(ScriptExecutionResult result) : IRunJsActionExecutor
    {
        /// <inheritdoc/>
        public ValueTask<ScriptExecutionResult> ExecuteScriptAsync(ScriptExecutionRequest request, CancellationToken cancellationToken = default) => ValueTask.FromResult(result);

        /// <inheritdoc/>
        public ValueTask<int> DispatchEventAsync(ScriptEventDispatchRequest request, CancellationToken cancellationToken = default) => ValueTask.FromResult(0);

        /// <inheritdoc/>
        public ValueTask<ScriptExecutionResult> DispatchCommandAsync(ICommandInvocation invocation, WorkspaceScript script, ScriptCommandRegistration registration, CancellationToken cancellationToken = default) => ValueTask.FromResult(result);
    }

    /// <summary>
    /// Stub <see cref="ITimerRepository"/> returning fixed timers.
    /// </summary>
    /// <param name="timers">Configured timers.</param>
    private sealed class StubTimerRepository(IReadOnlyList<WorkspaceTimer> timers) : ITimerRepository
    {
        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<WorkspaceTimer>> GetTimersAsync(Guid workspaceId, CancellationToken cancellationToken = default) => ValueTask.FromResult(timers);

        /// <inheritdoc/>
        public ValueTask<WorkspaceTimer?> GetByIdAsync(Guid workspaceId, Guid timerId, CancellationToken cancellationToken = default) => ValueTask.FromResult(timers.FirstOrDefault(t => t.Id == timerId));

        /// <inheritdoc/>
        public ValueTask<WorkspaceTimer?> GetByCommandTriggerAsync(Guid workspaceId, string trigger, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(timers.FirstOrDefault(t => string.Equals(t.CommandTrigger, trigger, StringComparison.OrdinalIgnoreCase)));

        /// <inheritdoc/>
        public ValueTask<WorkspaceTimer> UpsertAsync(WorkspaceTimer timer, CancellationToken cancellationToken = default) => ValueTask.FromResult(timer);

        /// <inheritdoc/>
        public ValueTask DeleteAsync(Guid workspaceId, Guid timerId, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
    }

    /// <summary>
    /// Stub <see cref="ISmartTimerService"/> recording manually triggered timer IDs.
    /// </summary>
    private sealed class StubSmartTimerService : ISmartTimerService
    {
        /// <summary>
        /// Gets timer identifiers passed to <see cref="MarkTimerSentFromCommandAsync"/>.
        /// </summary>
        public List<Guid> MarkedTimerIds { get; } = [];

        /// <inheritdoc/>
        public void RecordChatLine(Guid workspaceId)
        {
        }

        /// <inheritdoc/>
        public ValueTask<int> EvaluateDueTimersAsync(CancellationToken cancellationToken = default) => ValueTask.FromResult(0);

        /// <inheritdoc/>
        public ValueTask<int> EvaluateWorkspaceTimersAsync(Guid workspaceId, CancellationToken cancellationToken = default) => ValueTask.FromResult(0);

        /// <inheritdoc/>
        public ValueTask MarkTimerSentFromCommandAsync(Guid workspaceId, Guid timerId, CancellationToken cancellationToken = default)
        {
            this.MarkedTimerIds.Add(timerId);
            return ValueTask.CompletedTask;
        }
    }

    /// <summary>
    /// Stub <see cref="ICommandGroupRepository"/> returning fixed command groups.
    /// </summary>
    /// <param name="groups">Optional initial groups.</param>
    private sealed class StubCommandGroupRepository(IReadOnlyList<WorkspaceCommandGroup>? groups = null) : ICommandGroupRepository
    {
        /// <summary>
        /// Backing group list.
        /// </summary>
        private readonly IReadOnlyList<WorkspaceCommandGroup> _groups = groups ?? [];

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<WorkspaceCommandGroup>> GetGroupsAsync(Guid workspaceId, CancellationToken cancellationToken = default) => ValueTask.FromResult(this._groups);

        /// <inheritdoc/>
        public ValueTask<WorkspaceCommandGroup?> GetByIdAsync(Guid workspaceId, Guid groupId, CancellationToken cancellationToken = default) => ValueTask.FromResult(this._groups.FirstOrDefault(g => g.Id == groupId));

        /// <inheritdoc/>
        public ValueTask<WorkspaceCommandGroup> UpsertAsync(WorkspaceCommandGroup group, CancellationToken cancellationToken = default) => ValueTask.FromResult(group);

        /// <inheritdoc/>
        public ValueTask DeleteAsync(Guid workspaceId, Guid groupId, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
    }

    /// <summary>
    /// Stub <see cref="IKeywordRepository"/> returning fixed keywords.
    /// </summary>
    /// <param name="keywords">Configured keywords.</param>
    private sealed class StubKeywordRepository(IReadOnlyList<WorkspaceKeyword> keywords) : IKeywordRepository
    {
        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<WorkspaceKeyword>> GetKeywordsAsync(Guid workspaceId, CancellationToken cancellationToken = default) => ValueTask.FromResult(keywords);

        /// <inheritdoc/>
        public ValueTask<WorkspaceKeyword?> GetByIdAsync(Guid workspaceId, Guid keywordId, CancellationToken cancellationToken = default) => ValueTask.FromResult(keywords.FirstOrDefault(k => k.Id == keywordId));

        /// <inheritdoc/>
        public ValueTask<WorkspaceKeyword> UpsertAsync(WorkspaceKeyword keyword, CancellationToken cancellationToken = default) => ValueTask.FromResult(keyword);

        /// <inheritdoc/>
        public ValueTask DeleteAsync(Guid workspaceId, Guid keywordId, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
    }

    /// <summary>
    /// Recording <see cref="IClusterCacheInvalidator"/> capturing invalidated tags.
    /// </summary>
    private sealed class RecordingClusterInvalidator : IClusterCacheInvalidator
    {
        /// <summary>
        /// Gets invalidated tag names in order.
        /// </summary>
        public List<string> InvalidatedTags { get; } = [];

        /// <inheritdoc/>
        public ValueTask InvalidateTagAsync(string tag, CancellationToken cancellationToken = default)
        {
            this.InvalidatedTags.Add(tag);
            return ValueTask.CompletedTask;
        }

        /// <inheritdoc/>
        public ValueTask InvalidateTagsAsync(IEnumerable<string> tags, CancellationToken cancellationToken = default)
        {
            this.InvalidatedTags.AddRange(tags);
            return ValueTask.CompletedTask;
        }
    }
}
