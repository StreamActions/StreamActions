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

namespace StreamActions.Core.Commands;

/// <summary>
/// Implements the built-in <c>!bot groupcmd &lt;group&gt;</c> / <c>!groupcmd &lt;group&gt;</c> handler (<c>bot.groupcmd</c>).
/// </summary>
/// <remarks>
/// <para>
/// Initializes a new instance of the <see cref="GroupCmdCommandHandler"/> class.
/// </para>
/// </remarks>
/// <param name="commandGroupRepository">Optional command group repository.</param>
/// <param name="commandRepository">Optional custom command repository.</param>
/// <param name="streamStatusProvider">Optional stream status provider for game restriction checks.</param>
/// <param name="localizer">Optional localizer for localized bot responses.</param>
[Command(
    "groupcmd",
    DefaultPermissionKey = BuiltInPermissionKeys.ActionRunCommand,
    AllowCustomOverride = true,
    Description = "Lists enabled custom commands belonging to a command group.")]
[method: ActivatorUtilitiesConstructor]
public sealed class GroupCmdCommandHandler(
    ICommandGroupRepository? commandGroupRepository = null,
    ICommandRepository? commandRepository = null,
    IStreamStatusProvider? streamStatusProvider = null,
    IStreamActionsLocalizer? localizer = null) : IBuiltInCommandHandler
{
    /// <summary>
    /// Shared optional top-level trigger list exposing <c>!groupcmd</c> by default.
    /// </summary>
    private static readonly IReadOnlyList<string> _topLevelTriggers = ["groupcmd"];

    /// <summary>
    /// Fallback English usage message when no group name argument is provided.
    /// </summary>
    private const string _fallbackUsage = "{sender}, usage: !bot groupcmd <group>";

    /// <summary>
    /// Fallback English notice when the requested command group does not exist.
    /// </summary>
    private const string _fallbackGroupNotFound = "{sender}, command group '{1}' was not found.";

    /// <summary>
    /// Fallback English notice when command repositories are unavailable.
    /// </summary>
    private const string _fallbackUnavailable = "{sender}, command group listings are currently unavailable.";

    /// <summary>
    /// Optional command group repository.
    /// </summary>
    private readonly ICommandGroupRepository? _commandGroupRepository = commandGroupRepository;

    /// <summary>
    /// Optional custom command repository.
    /// </summary>
    private readonly ICommandRepository? _commandRepository = commandRepository;

    /// <summary>
    /// Optional stream status provider.
    /// </summary>
    private readonly IStreamStatusProvider? _streamStatusProvider = streamStatusProvider;

    /// <summary>
    /// Optional localizer.
    /// </summary>
    private readonly IStreamActionsLocalizer? _localizer = localizer;

    /// <inheritdoc/>
    public string CommandId => "bot.groupcmd";

    /// <inheritdoc/>
    public string DefaultSubCommandTrigger => "groupcmd";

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

        IStreamActionsLocalizer? effectiveLocalizer = this._localizer ?? context.Localizer;

        if (context.Arguments.Count == 0 && string.IsNullOrWhiteSpace(context.RawArguments))
        {
            string usage = await CommandResponseFormatter.FormatCoreResponseAsync(
                effectiveLocalizer,
                context.Invocation.WorkspaceId,
                "usageGroupCmd",
                _fallbackUsage,
                context.Invocation.Sender.DisplayName,
                [],
                cancellationToken).ConfigureAwait(false);
            await context.SendReplyAsync(usage, cancellationToken).ConfigureAwait(false);
            return;
        }

        string requestedGroupName = context.Arguments.Count == 1
            ? context.Arguments[0].Trim()
            : context.RawArguments.Trim();

        if (string.IsNullOrWhiteSpace(requestedGroupName))
        {
            string usage = await CommandResponseFormatter.FormatCoreResponseAsync(
                effectiveLocalizer,
                context.Invocation.WorkspaceId,
                "usageGroupCmd",
                _fallbackUsage,
                context.Invocation.Sender.DisplayName,
                [],
                cancellationToken).ConfigureAwait(false);
            await context.SendReplyAsync(usage, cancellationToken).ConfigureAwait(false);
            return;
        }

        if (this._commandGroupRepository is null || this._commandRepository is null)
        {
            string unavailable = CommandResponseFormatter.FormatTemplate(
                _fallbackUnavailable,
                context.Invocation.Sender.DisplayName,
                []);
            await context.SendReplyAsync(unavailable, cancellationToken).ConfigureAwait(false);
            return;
        }

        IReadOnlyList<WorkspaceCommandGroup> groups = await this._commandGroupRepository
            .GetGroupsAsync(context.Invocation.WorkspaceId, cancellationToken)
            .ConfigureAwait(false);

        WorkspaceCommandGroup? matchedGroup = null;
        foreach (WorkspaceCommandGroup candidate in groups)
        {
            if (string.Equals(candidate.Name.Trim(), requestedGroupName, StringComparison.OrdinalIgnoreCase))
            {
                matchedGroup = candidate;
                break;
            }
        }

        if (matchedGroup is null)
        {
            string notFound = await CommandResponseFormatter.FormatCoreResponseAsync(
                effectiveLocalizer,
                context.Invocation.WorkspaceId,
                "commandGroupNotFound",
                _fallbackGroupNotFound,
                context.Invocation.Sender.DisplayName,
                [requestedGroupName],
                cancellationToken).ConfigureAwait(false);
            await context.SendReplyAsync(notFound, cancellationToken).ConfigureAwait(false);
            return;
        }

        IReadOnlyList<CustomCommand> commands = await this._commandRepository
            .GetCommandsAsync(context.Invocation.WorkspaceId, cancellationToken)
            .ConfigureAwait(false);

        List<string> memberTriggers = [];
        foreach (CustomCommand cmd in commands)
        {
            if (cmd.IsEnabled && cmd.CommandGroupId == matchedGroup.Id)
            {
                string normalized = BuiltInCommandRegistry.NormalizeTrigger(cmd.Trigger);
                if (!string.IsNullOrEmpty(normalized))
                {
                    memberTriggers.Add($"!{normalized}");
                }
            }
        }

        memberTriggers.Sort(StringComparer.OrdinalIgnoreCase);

        string statusNote = await this.BuildGroupStatusNoteAsync(
            context.Invocation.WorkspaceId,
            context.Invocation.PlatformId,
            matchedGroup,
            cancellationToken).ConfigureAwait(false);

        string response = memberTriggers.Count == 0
            ? $"{context.Invocation.Sender.DisplayName}, command group '{matchedGroup.Name}'{statusNote} has no enabled commands."
            : $"{context.Invocation.Sender.DisplayName}, commands in '{matchedGroup.Name}'{statusNote}: {string.Join(", ", memberTriggers)}";

        await context.SendReplyAsync(response, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Builds an optional status suffix noting when a command group is disabled or inactive for the current game/category.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="platformId">The originating platform identifier.</param>
    /// <param name="group">The matched command group.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A parenthetical status suffix, or <see cref="string.Empty"/> when active.</returns>
    private async ValueTask<string> BuildGroupStatusNoteAsync(
        Guid workspaceId,
        string platformId,
        WorkspaceCommandGroup group,
        CancellationToken cancellationToken)
    {
        if (!group.IsEnabled)
        {
            return " (disabled)";
        }

        if (string.IsNullOrWhiteSpace(group.GameRestriction))
        {
            return string.Empty;
        }

        string? currentGame = null;
        if (this._streamStatusProvider is not null)
        {
            currentGame = await this._streamStatusProvider
                .GetCurrentGameCategoryAsync(workspaceId, platformId, cancellationToken)
                .ConfigureAwait(false)
                ?? await this._streamStatusProvider
                    .GetCurrentGameCategoryAsync(workspaceId, platformId: null, cancellationToken)
                    .ConfigureAwait(false);
        }

        if (!string.IsNullOrWhiteSpace(currentGame)
            && string.Equals(currentGame.Trim(), group.GameRestriction.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            return string.Empty;
        }

        return $" (inactive for current game; requires '{group.GameRestriction.Trim()}')";
    }
}
