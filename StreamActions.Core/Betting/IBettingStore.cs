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

namespace StreamActions.Core.Betting;

/// <summary>
/// Persistence contract for workspace multi-option betting pools, options, and wagers.
/// </summary>
public interface IBettingStore
{
    /// <summary>
    /// Retrieves a betting pool by identifier within a workspace.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="poolId">The betting pool identifier.</param>
    /// <param name="includeDetails">Whether to include options and wagers.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The detached <see cref="WorkspaceBettingPool"/>, or <see langword="null"/> if not found.</returns>
    ValueTask<WorkspaceBettingPool?> GetByIdAsync(
        Guid workspaceId,
        Guid poolId,
        bool includeDetails = true,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Retrieves a betting pool by normalized slug within a workspace.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="slug">The normalized slug.</param>
    /// <param name="includeDetails">Whether to include options and wagers.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The detached <see cref="WorkspaceBettingPool"/>, or <see langword="null"/> if not found.</returns>
    ValueTask<WorkspaceBettingPool?> GetBySlugAsync(
        Guid workspaceId,
        string slug,
        bool includeDetails = true,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Retrieves the currently active (<see cref="BettingPoolStatus.Open"/> or <see cref="BettingPoolStatus.Locked"/>) betting pool for a workspace.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="includeDetails">Whether to include options and wagers.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The active <see cref="WorkspaceBettingPool"/>, or <see langword="null"/> when none exists.</returns>
    ValueTask<WorkspaceBettingPool?> GetActivePoolAsync(
        Guid workspaceId,
        bool includeDetails = true,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Lists betting pools belonging to <paramref name="workspaceId"/>.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="includeClosed">Whether to include <see cref="BettingPoolStatus.Resolved"/> and <see cref="BettingPoolStatus.Canceled"/> pools.</param>
    /// <param name="includeDetails">Whether to include options and wagers.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>Ordered list of betting pools.</returns>
    ValueTask<IReadOnlyList<WorkspaceBettingPool>> ListPoolsAsync(
        Guid workspaceId,
        bool includeClosed = true,
        bool includeDetails = true,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Retrieves all existing normalized slugs used by betting pools in <paramref name="workspaceId"/>.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A read-only list of existing slugs.</returns>
    ValueTask<IReadOnlyList<string>> GetExistingSlugsAsync(
        Guid workspaceId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Inserts or updates a betting pool and optionally replaces its option definitions.
    /// </summary>
    /// <param name="pool">The betting pool entity to persist.</param>
    /// <param name="replaceOptions">Whether to replace persisted options with <see cref="WorkspaceBettingPool.Options"/>.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The persisted detached <see cref="WorkspaceBettingPool"/> snapshot.</returns>
    ValueTask<WorkspaceBettingPool> UpsertPoolAsync(
        WorkspaceBettingPool pool,
        bool replaceOptions = false,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Persists a newly placed viewer wager.
    /// </summary>
    /// <param name="wager">The wager to insert.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The persisted detached <see cref="WorkspaceBettingWager"/> snapshot.</returns>
    ValueTask<WorkspaceBettingWager> AddWagerAsync(
        WorkspaceBettingWager wager,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Persists updates to one or more wagers (such as payout or refund flags).
    /// </summary>
    /// <param name="wagers">The wagers to update.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous update operation.</returns>
    ValueTask UpdateWagersAsync(
        IReadOnlyList<WorkspaceBettingWager> wagers,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Retrieves open betting pools whose <see cref="WorkspaceBettingPool.LocksAtUtc"/> deadline has elapsed at or before <paramref name="utcNow"/>.
    /// </summary>
    /// <param name="utcNow">The current UTC timestamp.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A read-only list of due betting pools.</returns>
    ValueTask<IReadOnlyList<WorkspaceBettingPool>> GetOpenPoolsWithDueLocksAsync(
        DateTimeOffset utcNow,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Deletes a betting pool and its child options and wagers.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="poolId">The betting pool identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns><see langword="true"/> if deleted; otherwise, <see langword="false"/>.</returns>
    ValueTask<bool> DeletePoolAsync(
        Guid workspaceId,
        Guid poolId,
        CancellationToken cancellationToken = default);
}

