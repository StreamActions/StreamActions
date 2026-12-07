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
using StreamActions.Core.Engagement;
using StreamActions.Core.Entities.Features;
using StreamActions.Core.Messaging;

namespace StreamActions.Core.Polls;

/// <summary>
/// <see cref="IBareChatMessageInterceptor"/> accepting exact trimmed unprefixed chat votes
/// (never starting with <c>!</c>) when the active <see cref="WorkspacePoll.IsPrimary"/> single-choice
/// (<see cref="WorkspacePoll.MaxChoices"/> == 1) poll has <see cref="WorkspacePoll.RequireCommandToVote"/> set to <see langword="false"/>.
/// </summary>
/// <remarks>
/// <para>
/// Initializes a new instance of the <see cref="PollBareChatVoteInterceptor"/> class.
/// </para>
/// </remarks>
/// <param name="pollService">Optional poll service.</param>
[method: ActivatorUtilitiesConstructor]
public sealed class PollBareChatVoteInterceptor(
    IPollService? pollService = null) : IBareChatMessageInterceptor
{
    /// <summary>
    /// Optional poll service.
    /// </summary>
    private readonly IPollService? _pollService = pollService;

    /// <inheritdoc/>
    public int Order => 20;

    /// <inheritdoc/>
    public bool ReceiveCommandMessages => false;

    /// <inheritdoc/>
    public async ValueTask<bool> TryInterceptAsync(
        IChatMessage message,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(message);

        if (this._pollService is null || string.IsNullOrWhiteSpace(message.RawText))
        {
            return false;
        }

        string trimmed = message.RawText.Trim();
        if (trimmed.StartsWith('!'))
        {
            return false;
        }

        WorkspacePoll? primary = await this._pollService
            .GetPrimaryActiveAsync(message.WorkspaceId, includeDetails: true, cancellationToken)
            .ConfigureAwait(false);

        if (primary is null
            || primary.Status != EngagementInstanceStatus.Open
            || !primary.IsPrimary
            || primary.RequireCommandToVote
            || primary.MaxChoices != 1)
        {
            return false;
        }

        (List<WorkspacePollOption> matchedOptions, string? failureReason) =
            PollService.ResolveOptionsFromInput(primary, trimmed, isBareChatMessage: true);

        if (failureReason is not null || matchedOptions.Count == 0)
        {
            return false;
        }

        string senderId = !string.IsNullOrWhiteSpace(message.Sender.PlatformUserId)
            ? message.Sender.PlatformUserId.Trim()
            : message.Sender.Username.Trim();

        _ = await this._pollService.CastVoteFromInputAsync(
            new PollVoteFromInputRequest(
                WorkspaceId: message.WorkspaceId,
                PollId: primary.Id,
                Input: trimmed,
                PlatformId: message.PlatformId,
                PlatformUserId: senderId,
                DisplayName: message.Sender.DisplayName,
                IsBareChatMessage: true,
                IsNonChatChannel: false,
                Designations: message.Sender.Designations),
            cancellationToken).ConfigureAwait(false);

        return true;
    }
}
