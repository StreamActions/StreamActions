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

using Microsoft.Extensions.DependencyInjection;
using StreamActions.Core.Permissions;
using System.Diagnostics.CodeAnalysis;

namespace StreamActions.Core.Commands;

/// <summary>
/// Implements the built-in <c>!bot plugin &lt;list|status|enable|disable|toggle&gt;</c> handler (<c>bot.plugin</c>)
/// for live per-workspace plugin enablement management.
/// </summary>
/// <remarks>
/// <para>
/// Initializes a new instance of the <see cref="BotPluginSubCommandHandler"/> class for dependency injection.
/// </para>
/// </remarks>
/// <param name="serviceProvider">Optional root service provider for lazy <see cref="IPluginManager"/> resolution.</param>
/// <param name="pluginStateStore">Optional per-workspace plugin enablement state store.</param>
/// <param name="scopeFactory">Optional DI scope factory for resolving scoped <see cref="IPermissionService"/>.</param>
/// <param name="localizer">Optional localizer for localized bot responses.</param>
[Command(
    "plugin",
    Aliases = ["plugins"],
    DefaultPermissionKey = BuiltInPermissionKeys.FeaturePlugins,
    Description = "Enables, disables, or inspects workspace plugins.")]
[method: ActivatorUtilitiesConstructor]
public sealed class BotPluginSubCommandHandler(
    IServiceProvider? serviceProvider = null,
    IPluginStateStore? pluginStateStore = null,
    IServiceScopeFactory? scopeFactory = null,
    IStreamActionsLocalizer? localizer = null) : IBuiltInCommandHandler
{
    /// <summary>
    /// Built-in commands plugin identifier protected from chat-initiated self-disable lock-out.
    /// </summary>
    private const string _coreCommandsPluginId = "core.commands";

    /// <summary>
    /// Canonical usage string displayed when sub-command arguments are missing or invalid.
    /// </summary>
    private const string _usageSummary = "!bot plugin <list|status|enable|disable|toggle> [pluginId]";

    /// <summary>
    /// Fallback English response when <c>responses.invalidArguments</c> is unavailable.
    /// </summary>
    private const string _fallbackInvalidArgs = "{sender}, invalid arguments. Usage: {1}";

    /// <summary>
    /// Fallback English response when <c>responses.missingPermission</c> is unavailable.
    /// </summary>
    private const string _fallbackMissingPermission = "{sender}, you do not have permission to use that command.";

    /// <summary>
    /// Fallback English response when <c>responses.commandFailed</c> is unavailable.
    /// </summary>
    private const string _fallbackCommandFailed = "{sender}, the command could not be completed: {1}";

    /// <summary>
    /// Fallback English response when <c>responses.pluginEnabled</c> is unavailable.
    /// </summary>
    private const string _fallbackPluginEnabled = "{sender}, plugin {1} has been enabled.";

    /// <summary>
    /// Fallback English response when <c>responses.pluginDisabled</c> is unavailable.
    /// </summary>
    private const string _fallbackPluginDisabled = "{sender}, plugin {1} has been disabled.";

    /// <summary>
    /// Fallback English response when <c>responses.pluginStatus</c> is unavailable.
    /// </summary>
    private const string _fallbackPluginStatus = "{sender}, plugin {1} (v{2}) is currently {3}.";

    /// <summary>
    /// Fallback English response when <c>responses.pluginList</c> is unavailable.
    /// </summary>
    private const string _fallbackPluginList = "{sender}, workspace plugins: {1}";

    /// <summary>
    /// Optional plugin manager.
    /// </summary>
    private readonly IPluginManager? _pluginManager;

    /// <summary>
    /// Optional service provider used for lazy <see cref="IPluginManager"/> resolution to avoid DI cycles with <see cref="CommandsPlugin"/>.
    /// </summary>
    private readonly IServiceProvider? _serviceProvider = serviceProvider;

    /// <summary>
    /// Optional per-workspace plugin state store.
    /// </summary>
    private readonly IPluginStateStore? _pluginStateStore = pluginStateStore;

    /// <summary>
    /// Optional DI scope factory used to resolve scoped <see cref="IPermissionService"/>.
    /// </summary>
    private readonly IServiceScopeFactory? _scopeFactory = scopeFactory;

    /// <summary>
    /// Optional explicit <see cref="IPermissionService"/> override supplied by unit tests.
    /// </summary>
    private readonly IPermissionService? _permissionService;

    /// <summary>
    /// Optional localizer for localized bot responses.
    /// </summary>
    private readonly IStreamActionsLocalizer? _localizer = localizer;

    /// <summary>
    /// Initializes a new instance of the <see cref="BotPluginSubCommandHandler"/> class with an explicit <see cref="IPluginManager"/>.
    /// </summary>
    /// <param name="pluginManager">Optional plugin manager.</param>
    /// <param name="pluginStateStore">Optional per-workspace plugin enablement state store.</param>
    /// <param name="scopeFactory">Optional DI scope factory for resolving scoped <see cref="IPermissionService"/>.</param>
    /// <param name="localizer">Optional localizer for localized bot responses.</param>
    internal BotPluginSubCommandHandler(
        IPluginManager? pluginManager,
        IPluginStateStore? pluginStateStore = null,
        IServiceScopeFactory? scopeFactory = null,
        IStreamActionsLocalizer? localizer = null)
        : this((IServiceProvider?)null, pluginStateStore, scopeFactory, localizer) =>
        this._pluginManager = pluginManager;

    /// <summary>
    /// Initializes a new instance of the <see cref="BotPluginSubCommandHandler"/> class with an explicit <see cref="IPermissionService"/> for unit testing.
    /// </summary>
    /// <param name="permissionService">The permission service instance, or <see langword="null"/>.</param>
    /// <param name="pluginManager">Optional plugin manager.</param>
    /// <param name="pluginStateStore">Optional plugin state store.</param>
    /// <param name="localizer">Optional localizer.</param>
    internal BotPluginSubCommandHandler(
        IPermissionService? permissionService,
        IPluginManager? pluginManager = null,
        IPluginStateStore? pluginStateStore = null,
        IStreamActionsLocalizer? localizer = null)
        : this(pluginManager, pluginStateStore, scopeFactory: null, localizer) =>
        this._permissionService = permissionService;

    /// <inheritdoc/>
    public string CommandId => "bot.plugin";

    /// <inheritdoc/>
    public string DefaultSubCommandTrigger => "plugin";

    /// <inheritdoc/>
    public IReadOnlyList<string> OptionalTopLevelTriggers => [];

    /// <inheritdoc/>
    public bool AllowCustomOverride => false;

    /// <inheritdoc/>
    public string? RequiredPermissionKey => BuiltInPermissionKeys.FeaturePlugins;

    /// <inheritdoc/>
    [SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase", Justification = "StreamActions normalizes sub-command tokens to lowercase invariant.")]
    public async ValueTask ExecuteAsync(BuiltInCommandContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        cancellationToken.ThrowIfCancellationRequested();

        IStreamActionsLocalizer? effectiveLocalizer = this._localizer ?? context.Localizer;

        if (!await this.EnsurePermissionAsync(context, effectiveLocalizer, BuiltInPermissionKeys.FeaturePlugins, cancellationToken).ConfigureAwait(false))
        {
            return;
        }

        if (context.Arguments.Count == 0 || string.IsNullOrWhiteSpace(context.Arguments[0]))
        {
            await SendResponseAsync(context, effectiveLocalizer, "invalidArguments", _fallbackInvalidArgs, [_usageSummary], cancellationToken)
                .ConfigureAwait(false);
            return;
        }

        string action = context.Arguments[0].Trim().ToLowerInvariant();
        switch (action)
        {
            case "list":
                await this.HandleListAsync(context, effectiveLocalizer, cancellationToken).ConfigureAwait(false);
                break;

            case "status":
                await this.HandleStatusAsync(context, effectiveLocalizer, cancellationToken).ConfigureAwait(false);
                break;

            case "enable":
                await this.HandleSetEnabledAsync(context, effectiveLocalizer, targetState: true, isToggle: false, cancellationToken)
                    .ConfigureAwait(false);
                break;

            case "disable":
                await this.HandleSetEnabledAsync(context, effectiveLocalizer, targetState: false, isToggle: false, cancellationToken)
                    .ConfigureAwait(false);
                break;

            case "toggle":
                await this.HandleSetEnabledAsync(context, effectiveLocalizer, targetState: false, isToggle: true, cancellationToken)
                    .ConfigureAwait(false);
                break;

            default:
                await SendResponseAsync(context, effectiveLocalizer, "invalidArguments", _fallbackInvalidArgs, [_usageSummary], cancellationToken)
                    .ConfigureAwait(false);
                break;
        }
    }

    /// <summary>
    /// Handles <c>!bot plugin list</c>.
    /// </summary>
    /// <param name="context">The command execution context.</param>
    /// <param name="localizer">The effective localizer.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous operation.</returns>
    private async ValueTask HandleListAsync(
        BuiltInCommandContext context,
        IStreamActionsLocalizer? localizer,
        CancellationToken cancellationToken)
    {
        IPluginManager? pluginManager = this.ResolvePluginManager(context);
        if (pluginManager is null || pluginManager.Plugins.Count == 0)
        {
            await SendResponseAsync(context, localizer, "pluginList", _fallbackPluginList, ["none"], cancellationToken)
                .ConfigureAwait(false);
            return;
        }

        Dictionary<string, bool> workspaceStates = new(StringComparer.OrdinalIgnoreCase);
        if (this._pluginStateStore is not null)
        {
            IReadOnlyList<PluginWorkspaceState> stored = await this._pluginStateStore
                .GetStatesForWorkspaceAsync(context.Invocation.WorkspaceId, cancellationToken)
                .ConfigureAwait(false);
            foreach (PluginWorkspaceState entry in stored)
            {
                workspaceStates[entry.PluginId] = entry.IsEnabled;
            }
        }

        List<string> formattedEntries = [];
        foreach (IPlugin plugin in pluginManager.Plugins.OrderBy(static p => p.Id, StringComparer.OrdinalIgnoreCase))
        {
            bool isEnabled = !workspaceStates.TryGetValue(plugin.Id, out bool storedEnabled) || storedEnabled;
            formattedEntries.Add($"{plugin.Id} ({(isEnabled ? "enabled" : "disabled")})");
        }

        string summary = formattedEntries.Count > 0 ? string.Join(", ", formattedEntries) : "none";
        await SendResponseAsync(context, localizer, "pluginList", _fallbackPluginList, [summary], cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>
    /// Handles <c>!bot plugin status &lt;pluginId&gt;</c>.
    /// </summary>
    /// <param name="context">The command execution context.</param>
    /// <param name="localizer">The effective localizer.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous operation.</returns>
    private async ValueTask HandleStatusAsync(
        BuiltInCommandContext context,
        IStreamActionsLocalizer? localizer,
        CancellationToken cancellationToken)
    {
        if (context.Arguments.Count < 2 || string.IsNullOrWhiteSpace(context.Arguments[1]))
        {
            await SendResponseAsync(context, localizer, "invalidArguments", _fallbackInvalidArgs, ["!bot plugin status <pluginId>"], cancellationToken)
                .ConfigureAwait(false);
            return;
        }

        string requestedId = context.Arguments[1].Trim();
        IPlugin? plugin = this.ResolvePluginManager(context)?.GetPlugin(requestedId);
        if (plugin is null)
        {
            await SendResponseAsync(context, localizer, "commandFailed", _fallbackCommandFailed, [$"Plugin '{requestedId}' was not found."], cancellationToken)
                .ConfigureAwait(false);
            return;
        }

        if (!await this.EnsurePermissionAsync(context, localizer, PluginPermissionKeys.ForPlugin(plugin.Id), cancellationToken).ConfigureAwait(false))
        {
            return;
        }

        bool isEnabled = this._pluginStateStore is null
            || await this._pluginStateStore
                .IsEnabledForWorkspaceAsync(context.Invocation.WorkspaceId, plugin.Id, defaultEnabled: true, cancellationToken)
                .ConfigureAwait(false);

        await SendResponseAsync(
            context,
            localizer,
            "pluginStatus",
            _fallbackPluginStatus,
            [plugin.Id, plugin.Version.ToString(), isEnabled ? "enabled" : "disabled"],
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Handles <c>!bot plugin enable|disable|toggle &lt;pluginId&gt;</c>.
    /// </summary>
    /// <param name="context">The command execution context.</param>
    /// <param name="localizer">The effective localizer.</param>
    /// <param name="targetState">Desired state when <paramref name="isToggle"/> is <see langword="false"/>.</param>
    /// <param name="isToggle"><see langword="true"/> to invert the current state; otherwise, <see langword="false"/>.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous operation.</returns>
    private async ValueTask HandleSetEnabledAsync(
        BuiltInCommandContext context,
        IStreamActionsLocalizer? localizer,
        bool targetState,
        bool isToggle,
        CancellationToken cancellationToken)
    {
        if (context.Arguments.Count < 2 || string.IsNullOrWhiteSpace(context.Arguments[1]))
        {
            string usage = isToggle
                ? "!bot plugin toggle <pluginId>"
                : targetState
                    ? "!bot plugin enable <pluginId>"
                    : "!bot plugin disable <pluginId>";
            await SendResponseAsync(context, localizer, "invalidArguments", _fallbackInvalidArgs, [usage], cancellationToken)
                .ConfigureAwait(false);
            return;
        }

        if (this._pluginStateStore is null)
        {
            await SendResponseAsync(context, localizer, "commandFailed", _fallbackCommandFailed, ["Plugin state store is not configured."], cancellationToken)
                .ConfigureAwait(false);
            return;
        }

        string requestedId = context.Arguments[1].Trim();
        IPlugin? plugin = this.ResolvePluginManager(context)?.GetPlugin(requestedId);
        if (plugin is null)
        {
            await SendResponseAsync(context, localizer, "commandFailed", _fallbackCommandFailed, [$"Plugin '{requestedId}' was not found."], cancellationToken)
                .ConfigureAwait(false);
            return;
        }

        if (!await this.EnsurePermissionAsync(context, localizer, PluginPermissionKeys.ForPlugin(plugin.Id), cancellationToken).ConfigureAwait(false))
        {
            return;
        }

        bool nextState = targetState;
        if (isToggle)
        {
            bool currentEnabled = await this._pluginStateStore
                .IsEnabledForWorkspaceAsync(context.Invocation.WorkspaceId, plugin.Id, defaultEnabled: true, cancellationToken)
                .ConfigureAwait(false);
            nextState = !currentEnabled;
        }

        if (!nextState && string.Equals(plugin.Id, _coreCommandsPluginId, StringComparison.OrdinalIgnoreCase))
        {
            await SendResponseAsync(
                context,
                localizer,
                "commandFailed",
                _fallbackCommandFailed,
                [$"Plugin '{_coreCommandsPluginId}' cannot be disabled via chat."],
                cancellationToken).ConfigureAwait(false);
            return;
        }

        await this._pluginStateStore
            .SetEnabledAsync(context.Invocation.WorkspaceId, plugin.Id, nextState, cancellationToken)
            .ConfigureAwait(false);

        if (nextState)
        {
            await SendResponseAsync(context, localizer, "pluginEnabled", _fallbackPluginEnabled, [plugin.Id], cancellationToken)
                .ConfigureAwait(false);
        }
        else
        {
            await SendResponseAsync(context, localizer, "pluginDisabled", _fallbackPluginDisabled, [plugin.Id], cancellationToken)
                .ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Evaluates <paramref name="permissionKey"/> against <see cref="IPermissionService"/> when available, sending a localized rejection if denied.
    /// </summary>
    /// <param name="context">The command execution context.</param>
    /// <param name="localizer">The effective localizer.</param>
    /// <param name="permissionKey">The permission key to evaluate.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns><see langword="true"/> if allowed or no permission service is configured; otherwise, <see langword="false"/>.</returns>
    private async ValueTask<bool> EnsurePermissionAsync(
        BuiltInCommandContext context,
        IStreamActionsLocalizer? localizer,
        string permissionKey,
        CancellationToken cancellationToken)
    {
        PermissionEvaluationResult? result = await this
            .EvaluatePermissionAsync(context, permissionKey, cancellationToken)
            .ConfigureAwait(false);

        if (result is null || result.IsAllowed)
        {
            return true;
        }

        context.Result = CommandDispatchResult.Rejected(CommandDispatchStatus.PermissionDenied, context.MatchedTrigger, result.Reason);
        await SendResponseAsync(context, localizer, "missingPermission", _fallbackMissingPermission, [], cancellationToken)
            .ConfigureAwait(false);
        return false;
    }

    /// <summary>
    /// Evaluates <paramref name="permissionKey"/> using the configured <see cref="IPermissionService"/> or scoped DI provider.
    /// </summary>
    /// <param name="context">The command execution context.</param>
    /// <param name="permissionKey">The permission key to evaluate.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The <see cref="PermissionEvaluationResult"/>, or <see langword="null"/> when no permission service is available.</returns>
    private async ValueTask<PermissionEvaluationResult?> EvaluatePermissionAsync(
        BuiltInCommandContext context,
        string permissionKey,
        CancellationToken cancellationToken)
    {
        if (this._permissionService is not null)
        {
            return await this._permissionService
                .EvaluateAsync(context.Invocation.WorkspaceId, context.ActorIdentity, permissionKey, cancellationToken)
                .ConfigureAwait(false);
        }

        if (this._scopeFactory is not null)
        {
            AsyncServiceScope scope = this._scopeFactory.CreateAsyncScope();
            await using (scope.ConfigureAwait(false))
            {
                IPermissionService? scoped = scope.ServiceProvider.GetService<IPermissionService>();
                if (scoped is not null)
                {
                    return await scoped
                        .EvaluateAsync(context.Invocation.WorkspaceId, context.ActorIdentity, permissionKey, cancellationToken)
                        .ConfigureAwait(false);
                }
            }
        }

        return context.Services?.GetService(typeof(IPermissionService)) is IPermissionService fromContext
            ? await fromContext
                .EvaluateAsync(context.Invocation.WorkspaceId, context.ActorIdentity, permissionKey, cancellationToken)
                .ConfigureAwait(false)
            : null;
    }

    /// <summary>
    /// Resolves <see cref="IPluginManager"/> lazily from the root service provider or command context to avoid circular DI construction.
    /// </summary>
    /// <param name="context">The command execution context.</param>
    /// <returns>The resolved <see cref="IPluginManager"/>, or <see langword="null"/> if unavailable.</returns>
    private IPluginManager? ResolvePluginManager(BuiltInCommandContext context) =>
        this._pluginManager
        ?? this._serviceProvider?.GetService<IPluginManager>()
        ?? context.Services?.GetService(typeof(IPluginManager)) as IPluginManager;

    /// <summary>
    /// Formats a localized core response message and sends it via <see cref="BuiltInCommandContext.SendReplyAsync"/>.
    /// </summary>
    /// <param name="context">The command execution context.</param>
    /// <param name="localizer">Optional localizer instance.</param>
    /// <param name="key">The response key inside the <c>core</c> localization module.</param>
    /// <param name="fallbackTemplate">Fallback template when localization is unavailable.</param>
    /// <param name="positionalArgs">Positional placeholder arguments.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous send operation.</returns>
    private static async ValueTask SendResponseAsync(
        BuiltInCommandContext context,
        IStreamActionsLocalizer? localizer,
        string key,
        string fallbackTemplate,
        IReadOnlyList<string> positionalArgs,
        CancellationToken cancellationToken)
    {
        string formatted = await CommandResponseFormatter.FormatCoreResponseAsync(
            localizer,
            context.Invocation.WorkspaceId,
            key,
            fallbackTemplate,
            context.Invocation.Sender.DisplayName,
            positionalArgs,
            cancellationToken).ConfigureAwait(false);

        await context.SendReplyAsync(formatted, cancellationToken).ConfigureAwait(false);
    }
}
