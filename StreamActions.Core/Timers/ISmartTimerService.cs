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

namespace StreamActions.Core.Timers;

/// <summary>
/// Evaluates scheduled <see cref="WorkspaceTimer"/> pools gated by elapsed interval, minimum chat line activity, stream status, and game restrictions.
/// </summary>
public interface ISmartTimerService
{
    /// <summary>
    /// Records an inbound allowed chat message for <paramref name="workspaceId"/> toward timer pool minimum chat line thresholds.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    void RecordChatLine(Guid workspaceId);

    /// <summary>
    /// Evaluates all known workspaces and fires at most one due timer per eligible pool.
    /// </summary>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The total number of timer entries fired across all workspaces.</returns>
    ValueTask<int> EvaluateDueTimersAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Evaluates all timer pools for a specific workspace and fires any due timers.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The number of timer entries fired for <paramref name="workspaceId"/>.</returns>
    ValueTask<int> EvaluateWorkspaceTimersAsync(Guid workspaceId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Marks <paramref name="timerId"/> as having been sent manually via its bound <c>!command</c> trigger,
    /// advancing pool rotation state when applicable without resetting the pool interval or minimum chat line thresholds.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="timerId">The timer identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous update operation.</returns>
    ValueTask MarkTimerSentFromCommandAsync(Guid workspaceId, Guid timerId, CancellationToken cancellationToken = default);
}
