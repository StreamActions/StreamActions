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
/// Persistence contract for workspace countdown timers, per-platform trigger rules, and trigger history logs.
/// </summary>
public interface ICountdownTimerStore
{
    /// <summary>
    /// Lists all countdown timers configured for <paramref name="workspaceId"/>.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A read-only list of <see cref="WorkspaceCountdownTimer"/> entities.</returns>
    ValueTask<IReadOnlyList<WorkspaceCountdownTimer>> ListTimersAsync(
        Guid workspaceId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Lists all countdown timers across workspaces that are running or inside a timed session window.
    /// </summary>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A read-only list of active or buffering <see cref="WorkspaceCountdownTimer"/> entities.</returns>
    ValueTask<IReadOnlyList<WorkspaceCountdownTimer>> ListDueCandidateTimersAsync(
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Retrieves a countdown timer by its unique identifier within <paramref name="workspaceId"/>.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="timerId">The timer identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The matching <see cref="WorkspaceCountdownTimer"/>, or <see langword="null"/> if not found.</returns>
    ValueTask<WorkspaceCountdownTimer?> GetTimerByIdAsync(
        Guid workspaceId,
        Guid timerId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Retrieves a countdown timer by case-insensitive slug or name within <paramref name="workspaceId"/>.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="nameOrSlug">The timer slug or display name.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The matching <see cref="WorkspaceCountdownTimer"/>, or <see langword="null"/> if not found.</returns>
    ValueTask<WorkspaceCountdownTimer?> GetTimerBySlugOrNameAsync(
        Guid workspaceId,
        string nameOrSlug,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Creates or updates a <see cref="WorkspaceCountdownTimer"/>.
    /// </summary>
    /// <param name="timer">The timer entity to persist.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The persisted <see cref="WorkspaceCountdownTimer"/>.</returns>
    ValueTask<WorkspaceCountdownTimer> UpsertTimerAsync(
        WorkspaceCountdownTimer timer,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Deletes a countdown timer and its owned platform triggers and history entries.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="timerId">The timer identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns><see langword="true"/> if a timer was deleted; otherwise, <see langword="false"/>.</returns>
    ValueTask<bool> DeleteTimerAsync(
        Guid workspaceId,
        Guid timerId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Lists all per-platform trigger rules configured for <paramref name="timerId"/>.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="timerId">The timer identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A read-only list of <see cref="WorkspaceCountdownTimerPlatformTrigger"/> entities.</returns>
    ValueTask<IReadOnlyList<WorkspaceCountdownTimerPlatformTrigger>> GetPlatformTriggersAsync(
        Guid workspaceId,
        Guid timerId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Inserts or updates a per-platform trigger rule for a countdown timer.
    /// </summary>
    /// <param name="trigger">The platform trigger rule entity.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The persisted <see cref="WorkspaceCountdownTimerPlatformTrigger"/>.</returns>
    ValueTask<WorkspaceCountdownTimerPlatformTrigger> UpsertPlatformTriggerAsync(
        WorkspaceCountdownTimerPlatformTrigger trigger,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Deletes a per-platform trigger rule for <paramref name="platformId"/> on <paramref name="timerId"/>.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="timerId">The timer identifier.</param>
    /// <param name="platformId">The normalized platform identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns><see langword="true"/> if deleted; otherwise, <see langword="false"/>.</returns>
    ValueTask<bool> DeletePlatformTriggerAsync(
        Guid workspaceId,
        Guid timerId,
        string platformId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Lists trigger history entries for <paramref name="timerId"/> ordered newest first.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="timerId">The timer identifier.</param>
    /// <param name="limit">Maximum number of entries to return.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A read-only list of <see cref="WorkspaceCountdownTimerHistoryEntry"/> records.</returns>
    ValueTask<IReadOnlyList<WorkspaceCountdownTimerHistoryEntry>> GetHistoryAsync(
        Guid workspaceId,
        Guid timerId,
        int limit = 200,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Appends a trigger history entry for a countdown timer.
    /// </summary>
    /// <param name="entry">The history entry to persist.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous write operation.</returns>
    ValueTask AddHistoryEntryAsync(
        WorkspaceCountdownTimerHistoryEntry entry,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Explicitly deletes all persisted trigger history entries for <paramref name="timerId"/>.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="timerId">The timer identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The number of deleted history entries.</returns>
    ValueTask<int> DeleteHistoryAsync(
        Guid workspaceId,
        Guid timerId,
        CancellationToken cancellationToken = default);
}
