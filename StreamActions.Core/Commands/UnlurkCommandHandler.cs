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
using StreamActions.Core.Actions;
using StreamActions.Core.Entities.Features;
using StreamActions.Core.Events;
using StreamActions.Core.Templates;

namespace StreamActions.Core.Commands;

/// <summary>
/// Implements the built-in <c>!unlurk</c> / <c>!bot unlurk</c> command (<c>bot.unlurk</c>).
/// </summary>
/// <remarks>
/// <para>
/// Initializes a new instance of the <see cref="UnlurkCommandHandler"/> class.
/// </para>
/// </remarks>
/// <param name="sessionTracker">Optional stream session tracker for ending lurk state.</param>
/// <param name="triggerDispatcher">Optional Action Block trigger dispatcher for emitting <see cref="BuiltInTriggerIds.ViewerReturnFromLurk"/>.</param>
/// <param name="eventSettingsStore">Optional workspace event settings store for unlurk templates and mention suppression.</param>
/// <param name="localizer">Optional localizer for localized bot responses.</param>
/// <param name="tagRegistry">Optional tag registry for evaluating custom unlurk message templates.</param>
[Command(
    "unlurk",
    DefaultPermissionKey = BuiltInPermissionKeys.ActionRunCommand,
    AllowCustomOverride = true,
    Description = "Ends the invoking viewer's lurk and welcomes them back to chat.")]
[method: ActivatorUtilitiesConstructor]
public sealed class UnlurkCommandHandler(
    IStreamSessionTracker? sessionTracker = null,
    IActionBlockTriggerDispatcher? triggerDispatcher = null,
    IWorkspaceEventSettingsStore? eventSettingsStore = null,
    IStreamActionsLocalizer? localizer = null,
    ITagRegistry? tagRegistry = null) : IBuiltInCommandHandler
{
    /// <summary>
    /// Shared optional top-level trigger list exposing <c>!unlurk</c> by default.
    /// </summary>
    private static readonly IReadOnlyList<string> _topLevelTriggers = ["unlurk"];

    /// <summary>
    /// Fallback English response when a viewer invokes <c>!unlurk</c> while not lurking.
    /// </summary>
    private const string _fallbackNotLurking = "{sender}, you are not currently lurking.";

    /// <summary>
    /// Optional stream session tracker.
    /// </summary>
    private readonly IStreamSessionTracker? _sessionTracker = sessionTracker;

    /// <summary>
    /// Optional Action Block trigger dispatcher.
    /// </summary>
    private readonly IActionBlockTriggerDispatcher? _triggerDispatcher = triggerDispatcher;

    /// <summary>
    /// Optional workspace event settings store.
    /// </summary>
    private readonly IWorkspaceEventSettingsStore? _eventSettingsStore = eventSettingsStore;

    /// <summary>
    /// Optional localizer.
    /// </summary>
    private readonly IStreamActionsLocalizer? _localizer = localizer;

    /// <summary>
    /// Optional tag registry.
    /// </summary>
    private readonly ITagRegistry? _tagRegistry = tagRegistry;

    /// <inheritdoc/>
    public string CommandId => "bot.unlurk";

    /// <inheritdoc/>
    public string DefaultSubCommandTrigger => "unlurk";

    /// <inheritdoc/>
    public IReadOnlyList<string> OptionalTopLevelTriggers => _topLevelTriggers;

    /// <inheritdoc/>
    public bool AllowCustomOverride => true;

    /// <inheritdoc/>
    public string? RequiredPermissionKey => BuiltInPermissionKeys.ActionRunCommand;

    /// <inheritdoc/>
    public async ValueTask ExecuteAsync(BuiltInCommandContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        cancellationToken.ThrowIfCancellationRequested();

        IStreamSessionTracker? tracker = this._sessionTracker
            ?? (context.Services?.GetService(typeof(IStreamSessionTracker)) as IStreamSessionTracker);

        string userId = !string.IsNullOrWhiteSpace(context.Invocation.Sender.PlatformUserId)
            ? context.Invocation.Sender.PlatformUserId
            : context.Invocation.Sender.Username;

        IStreamActionsLocalizer? effectiveLocalizer = this._localizer ?? context.Localizer;

        if (tracker is null || !tracker.TryEndLurk(context.Invocation.WorkspaceId, context.Invocation.PlatformId, userId, out TimeSpan lurkDuration))
        {
            string notLurking = await CommandResponseFormatter.FormatCoreResponseAsync(
                effectiveLocalizer,
                context.Invocation.WorkspaceId,
                "notLurking",
                _fallbackNotLurking,
                context.Invocation.Sender.DisplayName,
                [],
                cancellationToken).ConfigureAwait(false);
            await context.SendReplyAsync(notLurking, cancellationToken).ConfigureAwait(false);
            return;
        }

        IActionBlockTriggerDispatcher? effectiveTriggerDispatcher = this._triggerDispatcher
            ?? (context.Services?.GetService(typeof(IActionBlockTriggerDispatcher)) as IActionBlockTriggerDispatcher);
        await LurkResponseHelper.DispatchReturnFromLurkTriggerAsync(
            effectiveTriggerDispatcher,
            context.Invocation,
            lurkDuration,
            cancellationToken).ConfigureAwait(false);

        IWorkspaceEventSettingsStore? settingsStore = this._eventSettingsStore
            ?? (context.Services?.GetService(typeof(IWorkspaceEventSettingsStore)) as IWorkspaceEventSettingsStore);
        WorkspaceEventSettings? settings = await LurkResponseHelper
            .GetSettingsAsync(settingsStore, context.Invocation.WorkspaceId, cancellationToken)
            .ConfigureAwait(false);

        ITagRegistry? effectiveTagRegistry = this._tagRegistry
            ?? (context.Services?.GetService(typeof(ITagRegistry)) as ITagRegistry);

        string welcomeBack = await LurkResponseHelper.FormatUnlurkMessageAsync(
            context.Invocation,
            lurkDuration,
            settings,
            effectiveLocalizer,
            effectiveTagRegistry,
            context.TimeProvider,
            cancellationToken).ConfigureAwait(false);

        await context.SendReplyAsync(welcomeBack, cancellationToken).ConfigureAwait(false);
    }
}
