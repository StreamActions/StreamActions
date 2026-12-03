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

using StreamActions.Core.Entities.Features;

namespace StreamActions.Core.Commands;

/// <summary>
/// Outcome record for a single <see cref="WorkspaceKeyword"/> evaluated against an inbound chat message.
/// </summary>
/// <param name="KeywordId">The keyword identifier.</param>
/// <param name="KeywordName">The keyword display name.</param>
/// <param name="Matched"><see langword="true"/> when the message text matched the keyword pattern.</param>
/// <param name="Executed"><see langword="true"/> when the keyword passed all gates and executed its routine.</param>
/// <param name="SkipReason">Optional reason when a matched keyword did not execute.</param>
public sealed record KeywordMatchResult(
    Guid KeywordId,
    string KeywordName,
    bool Matched,
    bool Executed,
    string? SkipReason = null);

/// <summary>
/// Aggregate outcome of evaluating all configured <see cref="WorkspaceKeyword"/> rules for a chat message.
/// </summary>
/// <param name="MatchedCount">Total number of keywords whose pattern matched the message.</param>
/// <param name="ExecutedCount">Total number of matched keywords that executed their routine.</param>
/// <param name="Matches">Detailed per-keyword match outcomes.</param>
public sealed record KeywordEvaluationResult(
    int MatchedCount,
    int ExecutedCount,
    IReadOnlyList<KeywordMatchResult> Matches)
{
    /// <summary>
    /// Gets an empty evaluation result indicating zero keyword matches.
    /// </summary>
    public static KeywordEvaluationResult Empty { get; } = new(0, 0, []);
}

/// <summary>
/// Evaluates enabled <see cref="WorkspaceKeyword"/> rules against non-command inbound chat messages.
/// </summary>
public interface IKeywordListenerService
{
    /// <summary>
    /// Evaluates enabled workspace keyword rules against <paramref name="message"/> and dispatches any triggered routines.
    /// </summary>
    /// <param name="message">The inbound non-command chat message.</param>
    /// <param name="currentGame">Optional active stream game or category.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="KeywordEvaluationResult"/> describing matched and executed keywords.</returns>
    ValueTask<KeywordEvaluationResult> EvaluateMessageAsync(
        IChatMessage message,
        string? currentGame = null,
        CancellationToken cancellationToken = default);
}
