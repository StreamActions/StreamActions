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
using StreamActions.Core.Entities.Features;
using StreamActions.Core.Events;
using StreamActions.Core.Templates;

namespace StreamActions.Core.Commands;

/// <summary>
/// Implements the built-in <c>!lurk</c> / <c>!bot lurk</c> command (<c>bot.lurk</c>).
/// </summary>
/// <remarks>
/// <para>
/// Initializes a new instance of the <see cref="LurkCommandHandler"/> class.
/// </para>
/// </remarks>
/// <param name="sessionTracker">Optional stream session tracker for recording lurk state.</param>
/// <param name="eventSettingsStore">Optional workspace event settings store for lurk templates and mention suppression.</param>
/// <param name="localizer">Optional localizer for localized bot responses.</param>
/// <param name="tagRegistry">Optional tag registry for evaluating custom lurk message templates.</param>
[Command(
    "lurk",
    DefaultPermissionKey = BuiltInPermissionKeys.ActionRunCommand,
    AllowCustomOverride = true,
    Description = "Marks the invoking viewer as lurking in chat.")]
[method: ActivatorUtilitiesConstructor]
public sealed class LurkCommandHandler(
    IStreamSessionTracker? sessionTracker = null,
    IWorkspaceEventSettingsStore? eventSettingsStore = null,
    IStreamActionsLocalizer? localizer = null,
    ITagRegistry? tagRegistry = null) : IBuiltInCommandHandler
{
    /// <summary>
    /// Shared optional top-level trigger list exposing <c>!lurk</c> by default.
    /// </summary>
    private static readonly IReadOnlyList<string> _topLevelTriggers = ["lurk"];

    /// <summary>
    /// Optional stream session tracker.
    /// </summary>
    private readonly IStreamSessionTracker? _sessionTracker = sessionTracker;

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
    public string CommandId => "bot.lurk";

    /// <inheritdoc/>
    public string DefaultSubCommandTrigger => "lurk";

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

        tracker?.SetLurking(
            context.Invocation.WorkspaceId,
            context.Invocation.PlatformId,
            userId,
            context.Invocation.Sender.Username);

        IWorkspaceEventSettingsStore? settingsStore = this._eventSettingsStore
            ?? (context.Services?.GetService(typeof(IWorkspaceEventSettingsStore)) as IWorkspaceEventSettingsStore);
        WorkspaceEventSettings? settings = await LurkResponseHelper
            .GetSettingsAsync(settingsStore, context.Invocation.WorkspaceId, cancellationToken)
            .ConfigureAwait(false);

        ITagRegistry? effectiveTagRegistry = this._tagRegistry
            ?? (context.Services?.GetService(typeof(ITagRegistry)) as ITagRegistry);
        IStreamActionsLocalizer? effectiveLocalizer = this._localizer ?? context.Localizer;

        string message = await LurkResponseHelper.FormatLurkMessageAsync(
            context.Invocation,
            settings,
            effectiveLocalizer,
            effectiveTagRegistry,
            context.TimeProvider,
            cancellationToken).ConfigureAwait(false);

        await context.SendReplyAsync(message, cancellationToken).ConfigureAwait(false);
    }
}
