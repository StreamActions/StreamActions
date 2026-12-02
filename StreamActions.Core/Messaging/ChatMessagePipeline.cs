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

using StreamActions.Core.Commands;
using StreamActions.Core.Moderation;

namespace StreamActions.Core.Messaging;

/// <summary>
/// Processes inbound chat messages through <see cref="IModerationService"/> before parsing or dispatching chat commands.
/// </summary>
public sealed class ChatMessagePipeline : IChatMessagePipeline
{
    /// <summary>
    /// Automated chat moderation service evaluated first for every inbound message.
    /// </summary>
    private readonly IModerationService _moderationService;

    /// <summary>
    /// Optional command dispatcher invoked only when moderation allows the message and a command is parsed.
    /// </summary>
    private readonly ICommandDispatcher? _commandDispatcher;

    /// <summary>
    /// Initializes a new instance of the <see cref="ChatMessagePipeline"/> class.
    /// </summary>
    /// <param name="moderationService">The moderation service.</param>
    /// <param name="commandDispatcher">Optional command dispatcher.</param>
    public ChatMessagePipeline(
        IModerationService moderationService,
        ICommandDispatcher? commandDispatcher = null)
    {
        ArgumentNullException.ThrowIfNull(moderationService);
        this._moderationService = moderationService;
        this._commandDispatcher = commandDispatcher;
    }

    /// <inheritdoc />
    public async ValueTask<ChatMessagePipelineResult> ProcessChatMessageAsync(
        IChatMessage message,
        string? currentGame = null,
        string? currentTitle = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(message);

        ModerationResult moderation = await this._moderationService
            .EvaluateAndEnforceMessageAsync(
                message,
                currentGame,
                currentTitle,
                isSuspiciousUser: false,
                cancellationToken)
            .ConfigureAwait(false);

        if (!moderation.IsAllowed)
        {
            return new ChatMessagePipelineResult(moderation, CommandDispatch: null);
        }

        if (this._commandDispatcher is not null
            && CommandMessageParser.TryParseChatCommand(message, out IChatCommand? command))
        {
            CommandDispatchResult dispatchResult = await this._commandDispatcher
                .DispatchAsync(command, cancellationToken)
                .ConfigureAwait(false);

            return new ChatMessagePipelineResult(moderation, dispatchResult);
        }

        return new ChatMessagePipelineResult(moderation, CommandDispatch: null);
    }
}
