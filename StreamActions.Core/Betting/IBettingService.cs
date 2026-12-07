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
/// Application service coordinating multi-option loyalty betting pools, wagers, auto-locking, payouts, and refunds.
/// </summary>
public interface IBettingService
{
    /// <summary>
    /// Creates and opens a new multi-option betting pool.
    /// </summary>
    /// <param name="request">The pool configuration and options.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The created and opened <see cref="WorkspaceBettingPool"/>.</returns>
    ValueTask<WorkspaceBettingPool> OpenPoolAsync(
        BettingPoolCreateRequest request,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Places a single viewer wager using option number or exact case-insensitive label and integer, <c>all</c>, <c>half</c>, or percentage amount syntax.
    /// </summary>
    /// <param name="request">The bet placement request.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="BettingPlaceBetResult"/> describing the outcome.</returns>
    ValueTask<BettingPlaceBetResult> PlaceBetAsync(
        BettingPlaceBetRequest request,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Locks an open betting pool so no further wagers can be placed.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="poolId">The betting pool identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The locked <see cref="WorkspaceBettingPool"/>.</returns>
    ValueTask<WorkspaceBettingPool> LockPoolAsync(
        Guid workspaceId,
        Guid poolId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Resolves a betting pool in favor of <paramref name="winningOptionId"/> and atomically credits winning wagers.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="poolId">The betting pool identifier.</param>
    /// <param name="winningOptionId">The winning option identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="BettingResolveResult"/> summarizing payouts and winner count.</returns>
    ValueTask<BettingResolveResult> ResolvePoolAsync(
        Guid workspaceId,
        Guid poolId,
        Guid winningOptionId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Resolves a betting pool by option number or exact case-insensitive option label and atomically credits winning wagers.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="poolId">The betting pool identifier.</param>
    /// <param name="winningOptionInput">The 1-based option number or option label.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="BettingResolveResult"/> summarizing payouts and winner count.</returns>
    ValueTask<BettingResolveResult> ResolvePoolByInputAsync(
        Guid workspaceId,
        Guid poolId,
        string winningOptionInput,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Cancels an unresolved betting pool, refunds all unrefunded wagers atomically, and marks the pool <see cref="BettingPoolStatus.Canceled"/>.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="poolId">The betting pool identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="BettingCancelResult"/> summarizing the refunded wagers.</returns>
    ValueTask<BettingCancelResult> CancelAndRefundPoolAsync(
        Guid workspaceId,
        Guid poolId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Builds a summary snapshot with per-option wager totals and live win-to-bet payout ratios for <paramref name="poolId"/>.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="poolId">The betting pool identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The computed <see cref="BettingPoolSummary"/>, or <see langword="null"/> if not found.</returns>
    ValueTask<BettingPoolSummary?> GetPoolSummaryAsync(
        Guid workspaceId,
        Guid poolId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Lists betting pools for <paramref name="workspaceId"/>.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="includeClosed">Whether to include resolved and canceled pools.</param>
    /// <param name="includeDetails">Whether to include options and wagers.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>Ordered list of betting pools.</returns>
    ValueTask<IReadOnlyList<WorkspaceBettingPool>> ListPoolsAsync(
        Guid workspaceId,
        bool includeClosed = true,
        bool includeDetails = true,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Retrieves the active (<see cref="BettingPoolStatus.Open"/> or <see cref="BettingPoolStatus.Locked"/>) betting pool for <paramref name="workspaceId"/>.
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
    /// Retrieves a betting pool by normalized slug within <paramref name="workspaceId"/>.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="slug">The pool slug.</param>
    /// <param name="includeDetails">Whether to include options and wagers.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The matching <see cref="WorkspaceBettingPool"/>, or <see langword="null"/> if not found.</returns>
    ValueTask<WorkspaceBettingPool?> GetPoolBySlugAsync(
        Guid workspaceId,
        string slug,
        bool includeDetails = true,
        CancellationToken cancellationToken = default);
}

