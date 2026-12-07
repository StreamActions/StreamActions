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
using StreamActions.Core.Commands;
using StreamActions.Core.Engagement;
using StreamActions.Core.Entities.Features;
using StreamActions.Core.Messaging;

namespace StreamActions.Core.Polls;

/// <summary>
/// <see cref="IBareChatMessageInterceptor"/> handling standalone custom poll voting commands
/// (such as <c>!poll1 1</c>) when the trigger matches an <see cref="EngagementInstanceStatus.Open"/> poll's
/// <see cref="WorkspacePoll.CustomVotingCommand"/> in the workspace.
/// </summary>
/// <remarks>
/// <para>
/// Initializes a new instance of the <see cref="PollCustomCommandVoteInterceptor"/> class.
/// </para>
/// </remarks>
/// <param name="pollService">Optional poll service.</param>
/// <param name="outboundDispatcher">Optional outbound chat dispatcher for vote replies.</param>
/// <param name="localizer">Optional localizer for chat reply templates.</param>
[method: ActivatorUtilitiesConstructor]
public sealed class PollCustomCommandVoteInterceptor(
    IPollService? pollService = null,
    IOutboundChatDispatcher? outboundDispatcher = null,
    IStreamActionsLocalizer? localizer = null) : IBareChatMessageInterceptor
{
    /// <summary>
    /// Localization module name for poll responses.
    /// </summary>
    private const string _pollsModuleName = "polls";

    /// <summary>
    /// Optional poll service.
    /// </summary>
    private readonly IPollService? _pollService = pollService;

    /// <summary>
    /// Optional outbound chat dispatcher.
    /// </summary>
    private readonly IOutboundChatDispatcher? _outboundDispatcher = outboundDispatcher;

    /// <summary>
    /// Optional localizer.
    /// </summary>
    private readonly IStreamActionsLocalizer? _localizer = localizer;

    /// <inheritdoc/>
    public int Order => 10;

    /// <inheritdoc/>
    public bool ReceiveCommandMessages => true;

    /// <inheritdoc/>
    public async ValueTask<bool> TryInterceptAsync(
        IChatMessage message,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(message);

        if (this._pollService is null
            || !CommandMessageParser.TryParseChatCommand(message, out IChatCommand? command))
        {
            return false;
        }

        IReadOnlyList<WorkspacePoll> openPolls = await this._pollService
            .ListByWorkspaceAsync(message.WorkspaceId, includeClosed: false, includeDetails: true, cancellationToken)
            .ConfigureAwait(false);

        WorkspacePoll? matchingPoll = openPolls.FirstOrDefault(p =>
            p.Status == EngagementInstanceStatus.Open
            && !string.IsNullOrWhiteSpace(p.CustomVotingCommand)
            && string.Equals(p.CustomVotingCommand, command.Trigger, StringComparison.OrdinalIgnoreCase));

        if (matchingPoll is null)
        {
            return false;
        }

        string senderId = !string.IsNullOrWhiteSpace(message.Sender.PlatformUserId)
            ? message.Sender.PlatformUserId.Trim()
            : message.Sender.Username.Trim();

        PollVoteResult result = await this._pollService.CastVoteFromInputAsync(
            new PollVoteFromInputRequest(
                WorkspaceId: message.WorkspaceId,
                PollId: matchingPoll.Id,
                Input: command.RawArguments,
                PlatformId: message.PlatformId,
                PlatformUserId: senderId,
                DisplayName: message.Sender.DisplayName,
                IsBareChatMessage: false,
                IsNonChatChannel: false,
                Designations: message.Sender.Designations),
            cancellationToken).ConfigureAwait(false);

        await this.SendVoteReplyAsync(message, matchingPoll, result, cancellationToken).ConfigureAwait(false);
        return true;
    }

    /// <summary>
    /// Sends a localized vote confirmation or failure reply via <see cref="IOutboundChatDispatcher"/> when configured.
    /// </summary>
    private async ValueTask SendVoteReplyAsync(
        IChatMessage message,
        WorkspacePoll poll,
        PollVoteResult result,
        CancellationToken cancellationToken)
    {
        if (this._outboundDispatcher is null)
        {
            return;
        }

        string responseKey;
        string fallbackTemplate;
        IReadOnlyList<string> positionalArgs;

        if (result.Succeeded && result.SelectedOptions is { Count: > 0 })
        {
            string chosenLabels = string.Join(", ", result.SelectedOptions.Select(static o => $"#{o.OptionNumber} {o.Label}"));
            if (result.ReplacedPreviousVote)
            {
                responseKey = "voteChanged";
                fallbackTemplate = "{sender}, your vote on '{1}' was updated to: {2}.";
            }
            else
            {
                responseKey = "voteRecorded";
                fallbackTemplate = "{sender}, your vote on '{1}' was recorded: {2}.";
            }

            positionalArgs = [poll.Title, chosenLabels];
        }
        else
        {
            responseKey = "voteFailed";
            fallbackTemplate = "{sender}, could not vote on '{1}': {2}.";
            positionalArgs = [poll.Title, VoteCommandHandler.FormatVoteFailureReason(result.FailureReason)];
        }

        string? template = null;
        if (this._localizer is not null)
        {
            template = await this._localizer
                .GetResponseTemplateAsync(message.WorkspaceId, _pollsModuleName, responseKey, cancellationToken: cancellationToken)
                .ConfigureAwait(false);
        }

        string formatted = CommandResponseFormatter.FormatTemplate(
            template ?? fallbackTemplate,
            message.Sender.DisplayName,
            positionalArgs);

        OutboundChatMessage outbound = new(
            message.WorkspaceId,
            message.PlatformId,
            message.Channel.ChannelId,
            formatted,
            OutboundChatPriority.CommandReply,
            OutboundTargetScope.OriginPlatform,
            DuplicateMessagePolicy.PlatformDefault,
            ReplyToMessageId: message.MessageId);

        await this._outboundDispatcher.EnqueueAsync(outbound, cancellationToken).ConfigureAwait(false);
    }
}
