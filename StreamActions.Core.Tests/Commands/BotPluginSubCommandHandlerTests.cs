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
using StreamActions.Core.Commands;
using StreamActions.Core.Events;
using StreamActions.Core.Permissions;
using StreamActions.Core.Plugins;
using Xunit;

namespace StreamActions.Core.Tests.Commands;

/// <summary>
/// Unit tests for <see cref="BotPluginSubCommandHandler"/> and <see cref="CommandsPlugin"/> registration.
/// </summary>
public sealed class BotPluginSubCommandHandlerTests
{
    #region CommandsPlugin

    [Fact]
    [Trait("Member", "CommandsPlugin")]
    public async Task CommandsPluginRegistersBotPluginSubCommandHandler()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        BotPluginSubCommandHandler pluginHandler = new(permissionService: null);
        CommandsPlugin plugin = new(pluginHandler: pluginHandler);
        BuiltInCommandRegistry registry = new();

        ServiceCollection services = new();
        _ = services.AddSingleton<IBuiltInCommandRegistry>(registry);
        ServiceProvider provider = services.BuildServiceProvider();
        await using (provider.ConfigureAwait(false))
        using (InMemoryEventBus eventBus = new(NullLogger<InMemoryEventBus>.Instance))
        {
            PluginManager pluginManager = new([plugin], provider, eventBus, NullLoggerFactory.Instance);
            await pluginManager.InitializeAllAsync(ct);

            BuiltInCommandRegistration? registration = registry.ResolveByCommandId("bot.plugin");
            _ = registration.Should().NotBeNull();
            _ = registration!.RequiredPermissionKey.Should().Be(BuiltInPermissionKeys.FeaturePlugins);

            await pluginManager.ShutdownAllAsync(ct);
        }
    }

    #endregion

    #region ExecuteAsync

    [Fact]
    [Trait("Member", "ExecuteAsync")]
    public async Task ExecuteAsyncToggleEnableDisableStatusAndListPersistPerWorkspaceState()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using InMemoryEventBus eventBus = new(NullLogger<InMemoryEventBus>.Instance);
        await using ServiceProvider services = new ServiceCollection().BuildServiceProvider();
        CommandsPlugin commandsPlugin = new();
        StubPlugin quotesPlugin = new("core.quotes", "Quotes", new Version(1, 0, 0));
        PluginManager pluginManager = new([commandsPlugin, quotesPlugin], services, eventBus, NullLoggerFactory.Instance);
        InMemoryPluginStateStore stateStore = new();
        StubPermissionService permissions = new([
            BuiltInPermissionKeys.FeaturePlugins,
            PluginPermissionKeys.ForPlugin("core.quotes"),
        ]);

        BotPluginSubCommandHandler handler = new(permissions, pluginManager, stateStore);

        BuiltInCommandContext listCtx = CreateContext(["list"], "list");
        await handler.ExecuteAsync(listCtx, ct);
        _ = listCtx.SentResponses.Should().ContainSingle(m => m.Contains("core.quotes (enabled)", StringComparison.OrdinalIgnoreCase));

        BuiltInCommandContext disableCtx = CreateContext(["disable", "core.quotes"], "disable core.quotes");
        await handler.ExecuteAsync(disableCtx, ct);
        _ = disableCtx.SentResponses.Should().ContainSingle(m => m.Contains("disabled", StringComparison.OrdinalIgnoreCase));
        _ = (await stateStore.IsEnabledForWorkspaceAsync(CommandTestHarness.DefaultWorkspaceId, "core.quotes", defaultEnabled: true, ct)).Should().BeFalse();

        BuiltInCommandContext statusCtx = CreateContext(["status", "core.quotes"], "status core.quotes");
        await handler.ExecuteAsync(statusCtx, ct);
        _ = statusCtx.SentResponses.Should().ContainSingle(m => m.Contains("core.quotes (v1.0.0) is currently disabled", StringComparison.OrdinalIgnoreCase));

        BuiltInCommandContext toggleCtx = CreateContext(["toggle", "core.quotes"], "toggle core.quotes");
        await handler.ExecuteAsync(toggleCtx, ct);
        _ = toggleCtx.SentResponses.Should().ContainSingle(m => m.Contains("enabled", StringComparison.OrdinalIgnoreCase));
        _ = (await stateStore.IsEnabledForWorkspaceAsync(CommandTestHarness.DefaultWorkspaceId, "core.quotes", defaultEnabled: false, ct)).Should().BeTrue();

        BuiltInCommandContext enableCtx = CreateContext(["enable", "core.quotes"], "enable core.quotes");
        await handler.ExecuteAsync(enableCtx, ct);
        _ = enableCtx.SentResponses.Should().ContainSingle(m => m.Contains("plugin core.quotes has been enabled", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    [Trait("Member", "ExecuteAsync")]
    public async Task ExecuteAsyncEnforcesPerPluginPermissionAndProtectsCoreCommands()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using InMemoryEventBus eventBus = new(NullLogger<InMemoryEventBus>.Instance);
        await using ServiceProvider services = new ServiceCollection().BuildServiceProvider();
        CommandsPlugin commandsPlugin = new();
        StubPlugin samplePlugin = new("core.quotes", "Quotes", new Version(1, 0, 0));
        PluginManager pluginManager = new([commandsPlugin, samplePlugin], services, eventBus, NullLoggerFactory.Instance);
        InMemoryPluginStateStore stateStore = new();

        // Grant feature.plugins and core.commands, but NOT feature.plugins.core.quotes.
        StubPermissionService partialPermissions = new([
            BuiltInPermissionKeys.FeaturePlugins,
            PluginPermissionKeys.ForPlugin("core.commands"),
        ]);

        BotPluginSubCommandHandler handler = new(partialPermissions, pluginManager, stateStore);

        BuiltInCommandContext deniedCtx = CreateContext(["toggle", "core.quotes"], "toggle core.quotes");
        await handler.ExecuteAsync(deniedCtx, ct);
        _ = deniedCtx.Result.Should().NotBeNull();
        _ = deniedCtx.Result!.Status.Should().Be(CommandDispatchStatus.PermissionDenied);
        _ = (await stateStore.GetStateAsync(CommandTestHarness.DefaultWorkspaceId, "core.quotes", ct)).Should().BeNull();

        // Unknown plugin rejected cleanly.
        BuiltInCommandContext unknownCtx = CreateContext(["enable", "unknown.plugin"], "enable unknown.plugin");
        await handler.ExecuteAsync(unknownCtx, ct);
        _ = unknownCtx.SentResponses.Should().ContainSingle(m => m.Contains("was not found", StringComparison.OrdinalIgnoreCase));

        // Disabling or toggling core.commands rejected cleanly to avoid chat lock-out.
        BuiltInCommandContext lockoutDisableCtx = CreateContext(["disable", "core.commands"], "disable core.commands");
        await handler.ExecuteAsync(lockoutDisableCtx, ct);
        _ = lockoutDisableCtx.SentResponses.Should().ContainSingle(m => m.Contains("cannot be disabled", StringComparison.OrdinalIgnoreCase));

        BuiltInCommandContext lockoutToggleCtx = CreateContext(["toggle", "core.commands"], "toggle core.commands");
        await handler.ExecuteAsync(lockoutToggleCtx, ct);
        _ = lockoutToggleCtx.SentResponses.Should().ContainSingle(m => m.Contains("cannot be disabled", StringComparison.OrdinalIgnoreCase));
        _ = (await stateStore.GetStateAsync(CommandTestHarness.DefaultWorkspaceId, "core.commands", ct)).Should().BeNull();
    }

    #endregion

    private static BuiltInCommandContext CreateContext(IReadOnlyList<string> arguments, string rawArguments)
    {
        ChatCommand invocation = CommandTestHarness.CreateChatCommand(
            "bot",
            ["plugin", .. arguments],
            $"plugin {rawArguments}",
            designations: PlatformUserDesignations.Moderator);

        return new BuiltInCommandContext(
            invocation,
            "bot.plugin",
            "plugin",
            isSubCommandInvocation: true,
            arguments,
            rawArguments);
    }

    private sealed class StubPlugin(string id, string name, Version version) : IPlugin
    {
        public string Id { get; } = id;

        public string Name { get; } = name;

        public Version Version { get; } = version;

        public ValueTask InitializeAsync(IPluginContext context, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        public ValueTask ShutdownAsync(CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
    }

    private sealed class StubPermissionService(IEnumerable<string> allowedKeys) : IPermissionService
    {
        private readonly HashSet<string> _allowed = new(allowedKeys, StringComparer.OrdinalIgnoreCase);

        public ValueTask<PermissionEvaluationResult> EvaluateAsync(
            Guid workspaceId,
            PlatformUserIdentity actor,
            string permissionKey,
            CancellationToken cancellationToken = default) =>
            this._allowed.Contains(permissionKey)
                ? ValueTask.FromResult(new PermissionEvaluationResult(true, PermissionState.Allow, "Allowed in stub."))
                : ValueTask.FromResult(new PermissionEvaluationResult(false, PermissionState.Deny, $"Denied '{permissionKey}' in stub."));

        public ValueTask<bool> IsAllowedAsync(Guid workspaceId, PlatformUserIdentity actor, string permissionKey, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._allowed.Contains(permissionKey));

        public ValueTask InvalidateWorkspaceAsync(Guid workspaceId, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        public ValueTask InvalidateGlobalAsync(CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        public ValueTask<PermissionAuditBreakdown> ExplainWorkspacePermissionAsync(Guid workspaceId, string permissionKey, bool viewerIsRootOrGlobalAdmin = true, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public ValueTask<IReadOnlyList<PermissionAuditBreakdown>> ExplainWorkspacePermissionsAsync(Guid workspaceId, bool viewerIsRootOrGlobalAdmin = true, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public ValueTask<PermissionAuditBreakdown> ExplainUserPermissionAsync(Guid workspaceId, PlatformUserIdentity actor, string permissionKey, bool viewerIsRootOrGlobalAdmin = false, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public ValueTask<IReadOnlyList<PermissionAuditBreakdown>> ExplainUserPermissionsAsync(Guid workspaceId, PlatformUserIdentity actor, bool viewerIsRootOrGlobalAdmin = false, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public ValueTask<WorkspaceResourceQuotas> GetEffectiveResourceQuotasAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(WorkspaceResourceQuotas.DefaultBaseline);
    }
}
