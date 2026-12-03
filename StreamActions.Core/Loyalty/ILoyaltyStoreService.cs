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

namespace StreamActions.Core.Loyalty;

/// <summary>
/// Manages loyalty store catalog items, viewer redemptions with concurrency-safe stock/cooldown/balance enforcement,
/// payload execution with automatic point refunds on failure, and idempotent moderator refunds.
/// </summary>
public interface ILoyaltyStoreService
{
    /// <summary>
    /// Retrieves loyalty store items configured for a workspace.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="enabledOnly">When <see langword="true"/>, returns only enabled store items.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A read-only list of <see cref="WorkspaceLoyaltyStoreItem"/> entries.</returns>
    ValueTask<IReadOnlyList<WorkspaceLoyaltyStoreItem>> GetItemsAsync(
        Guid workspaceId,
        bool enabledOnly = false,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Retrieves a loyalty store item by its identifier within a workspace.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="itemId">The store item identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The matching <see cref="WorkspaceLoyaltyStoreItem"/>, or <see langword="null"/> if not found.</returns>
    ValueTask<WorkspaceLoyaltyStoreItem?> GetItemByIdAsync(
        Guid workspaceId,
        Guid itemId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Retrieves a loyalty store item by its normalized slug within a workspace.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="slug">The item slug.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The matching <see cref="WorkspaceLoyaltyStoreItem"/>, or <see langword="null"/> if not found.</returns>
    ValueTask<WorkspaceLoyaltyStoreItem?> GetItemBySlugAsync(
        Guid workspaceId,
        string slug,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Validates, normalizes, and persists a loyalty store item.
    /// </summary>
    /// <param name="item">The store item to create or update.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The persisted <see cref="WorkspaceLoyaltyStoreItem"/>.</returns>
    ValueTask<WorkspaceLoyaltyStoreItem> SaveItemAsync(
        WorkspaceLoyaltyStoreItem item,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Deletes a loyalty store item from a workspace.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="itemId">The store item identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous delete operation.</returns>
    ValueTask DeleteItemAsync(
        Guid workspaceId,
        Guid itemId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Retrieves recent loyalty store redemptions for a workspace, optionally filtered by status.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="status">Optional redemption status filter.</param>
    /// <param name="limit">Maximum number of records to return.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A read-only list of matching <see cref="WorkspaceLoyaltyRedemption"/> records.</returns>
    ValueTask<IReadOnlyList<WorkspaceLoyaltyRedemption>> GetRedemptionsAsync(
        Guid workspaceId,
        LoyaltyRedemptionStatus? status = null,
        int limit = 100,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Retrieves a single loyalty store redemption record by identifier within a workspace.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="redemptionId">The redemption identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The matching <see cref="WorkspaceLoyaltyRedemption"/>, or <see langword="null"/> if not found.</returns>
    ValueTask<WorkspaceLoyaltyRedemption?> GetRedemptionByIdAsync(
        Guid workspaceId,
        Guid redemptionId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Processes a viewer loyalty store redemption end-to-end, enforcing stream-live requirements,
    /// per-stream stock limits, global/user cooldowns, point balance, payload execution, moderation screening,
    /// and automatic point/cooldown rollback on cancellation or failure.
    /// </summary>
    /// <param name="request">The redemption request.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="LoyaltyRedemptionResult"/> describing the outcome.</returns>
    ValueTask<LoyaltyRedemptionResult> RedeemAsync(
        LoyaltyRedemptionRequest request,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Atomically and idempotently refunds a loyalty store redemption back to the redeeming viewer.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="redemptionId">The redemption identifier.</param>
    /// <param name="moderatedByPanelUserId">Optional panel user identifier of the moderator issuing the refund.</param>
    /// <param name="reason">Optional refund or cancellation reason.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="LoyaltyRefundResult"/> describing whether the refund was applied.</returns>
    ValueTask<LoyaltyRefundResult> RefundRedemptionAsync(
        Guid workspaceId,
        Guid redemptionId,
        Guid? moderatedByPanelUserId = null,
        string? reason = null,
        CancellationToken cancellationToken = default);
}
