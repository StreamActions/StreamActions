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
/// Represents the combined outcome of running an inbound chat message through automated moderation, session tracking, keyword matching, and command dispatching.
/// </summary>
/// <param name="Moderation">The moderation evaluation result.</param>
/// <param name="CommandDispatch">The command dispatch result when the message was allowed and parsed as a command; otherwise, <see langword="null"/>.</param>
/// <param name="KeywordEvaluation">The keyword evaluation result when the message was allowed and not parsed as a command; otherwise, <see langword="null"/>.</param>
/// <param name="TriggeredFirstChatOfStream"><see langword="true"/> when this message triggered a viewer's first-chat-of-stream walk-on for the active live session.</param>
/// <param name="AutoEndedLurk"><see langword="true"/> when this message automatically ended an active lurk state for the sender.</param>
/// <param name="ConsumedByInterceptor"><see langword="true"/> when an <see cref="IBareChatMessageInterceptor"/> consumed the message.</param>
public sealed record ChatMessagePipelineResult(
    ModerationResult Moderation,
    CommandDispatchResult? CommandDispatch = null,
    KeywordEvaluationResult? KeywordEvaluation = null,
    bool TriggeredFirstChatOfStream = false,
    bool AutoEndedLurk = false,
    bool ConsumedByInterceptor = false);

/// <summary>
/// Unified inbound chat message ingress pipeline ensuring moderation runs prior to session tracking, keyword matching, and command parsing/execution.
/// </summary>
public interface IChatMessagePipeline
{
    /// <summary>
    /// Evaluates <paramref name="message"/> through <see cref="IModerationService"/> and, if allowed, records timer activity,
    /// updates stream walk-on/lurk session state, evaluates keywords, or parses and dispatches any chat command.
    /// </summary>
    /// <param name="message">The inbound chat message.</param>
    /// <param name="currentGame">Optional active stream game or category.</param>
    /// <param name="currentTitle">Optional active stream title.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ChatMessagePipelineResult"/> containing the moderation, command dispatch, keyword, walk-on, and auto-unlurk outcomes.</returns>
    ValueTask<ChatMessagePipelineResult> ProcessChatMessageAsync(
        IChatMessage message,
        string? currentGame = null,
        string? currentTitle = null,
        CancellationToken cancellationToken = default);
}
