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
using StreamActions.Core.Entities.Workspaces;
using StreamActions.Core.Events;
using StreamActions.Core.Workspaces;

namespace StreamActions.Core.Commands;

/// <summary>
/// Implements the built-in <c>!so &lt;streamer&gt;</c> / <c>!shoutout &lt;streamer&gt;</c> / <c>!bot so &lt;streamer&gt;</c> command (<c>bot.so</c>).
/// </summary>
/// <remarks>
/// <para>
/// Initializes a new instance of the <see cref="ShoutoutCommandHandler"/> class.
/// </para>
/// </remarks>
/// <param name="raidShoutoutService">Optional raid shoutout service coordinating chat, native shoutouts, and clip triggers.</param>
/// <param name="workspaceStore">Optional workspace store used as a fallback to resolve the platform channel identifier.</param>
/// <param name="localizer">Optional localizer for localized usage and error messages.</param>
[Command(
    "so",
    Aliases = ["shoutout"],
    DefaultPermissionKey = BuiltInPermissionKeys.ActionTriggerAlert,
    AllowCustomOverride = true,
    Description = "Shouts out a target broadcaster in chat, sends a native platform shoutout, and optionally triggers a clip highlight.")]
[method: ActivatorUtilitiesConstructor]
public sealed class ShoutoutCommandHandler(
    IRaidShoutoutService? raidShoutoutService = null,
    IWorkspaceStore? workspaceStore = null,
    IStreamActionsLocalizer? localizer = null) : IBuiltInCommandHandler
{
    /// <summary>
    /// Shared optional top-level trigger list exposing <c>!so</c> and <c>!shoutout</c> by default.
    /// </summary>
    private static readonly IReadOnlyList<string> _topLevelTriggers = ["so", "shoutout"];

    /// <summary>
    /// Fallback English usage notice when no target streamer argument is supplied.
    /// </summary>
    private const string _fallbackUsage = "{sender}, usage: !so <streamer>";

    /// <summary>
    /// Fallback English notice when the shoutout service is unavailable.
    /// </summary>
    private const string _fallbackUnavailable = "{sender}, shoutout functionality is currently unavailable.";

    /// <summary>
    /// Optional raid shoutout coordinator.
    /// </summary>
    private readonly IRaidShoutoutService? _raidShoutoutService = raidShoutoutService;

    /// <summary>
    /// Optional workspace store for channel ID resolution fallback.
    /// </summary>
    private readonly IWorkspaceStore? _workspaceStore = workspaceStore;

    /// <summary>
    /// Optional localizer for bot responses.
    /// </summary>
    private readonly IStreamActionsLocalizer? _localizer = localizer;

    /// <inheritdoc />
    public string CommandId => "bot.so";

    /// <inheritdoc />
    public string DefaultSubCommandTrigger => "so";

    /// <inheritdoc />
    public IReadOnlyList<string> OptionalTopLevelTriggers => _topLevelTriggers;

    /// <inheritdoc />
    public bool AllowCustomOverride => true;

    /// <inheritdoc />
    public string? RequiredPermissionKey => BuiltInPermissionKeys.ActionTriggerAlert;

    /// <inheritdoc />
    public async ValueTask ExecuteAsync(BuiltInCommandContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        cancellationToken.ThrowIfCancellationRequested();

        IStreamActionsLocalizer? effectiveLocalizer = this._localizer ?? context.Localizer;
        string? rawTarget = context.Arguments.Count > 0 ? context.Arguments[0] : null;
        string cleanTarget = string.IsNullOrWhiteSpace(rawTarget) ? string.Empty : rawTarget.Trim().TrimStart('@');

        if (string.IsNullOrWhiteSpace(cleanTarget))
        {
            string usageMessage = await CommandResponseFormatter.FormatCoreResponseAsync(
                effectiveLocalizer,
                context.Invocation.WorkspaceId,
                "shoutoutUsage",
                _fallbackUsage,
                context.Invocation.Sender.DisplayName,
                [],
                cancellationToken).ConfigureAwait(false);
            await context.SendReplyAsync(usageMessage, cancellationToken).ConfigureAwait(false);
            return;
        }

        IRaidShoutoutService? service = this._raidShoutoutService
            ?? (context.Services?.GetService(typeof(IRaidShoutoutService)) as IRaidShoutoutService);
        if (service is null)
        {
            string unavailableMessage = await CommandResponseFormatter.FormatCoreResponseAsync(
                effectiveLocalizer,
                context.Invocation.WorkspaceId,
                "shoutoutUnavailable",
                _fallbackUnavailable,
                context.Invocation.Sender.DisplayName,
                [],
                cancellationToken).ConfigureAwait(false);
            await context.SendReplyAsync(unavailableMessage, cancellationToken).ConfigureAwait(false);
            return;
        }

        IChatMessage? chatMessage = context.Invocation as IChatMessage;
        string channelId = chatMessage?.Channel.ChannelId ?? string.Empty;
        string channelName = chatMessage?.Channel.ChannelName ?? string.Empty;

        if (string.IsNullOrWhiteSpace(channelId))
        {
            IWorkspaceStore? store = this._workspaceStore
                ?? (context.Services?.GetService(typeof(IWorkspaceStore)) as IWorkspaceStore);
            if (store is not null)
            {
                WorkspacePlatform? platform = await store
                    .GetPlatformAsync(context.Invocation.WorkspaceId, context.Invocation.PlatformId, cancellationToken)
                    .ConfigureAwait(false);
                if (platform is not null)
                {
                    channelId = platform.PlatformChannelId ?? string.Empty;
                }
            }
        }

        if (string.IsNullOrWhiteSpace(channelId))
        {
            channelId = channelName;
        }

        RaidShoutoutExecutionResult result = await service.ExecuteManualShoutoutAsync(
            new ManualShoutoutRequest(
                context.Invocation.WorkspaceId,
                context.Invocation.PlatformId,
                channelId,
                channelName,
                cleanTarget,
                context.Invocation.Sender.DisplayName),
            cancellationToken).ConfigureAwait(false);

        if (!result.ChatDispatched && !string.IsNullOrWhiteSpace(result.RenderedChatMessage))
        {
            await context.SendReplyAsync(result.RenderedChatMessage, cancellationToken).ConfigureAwait(false);
        }
    }
}
