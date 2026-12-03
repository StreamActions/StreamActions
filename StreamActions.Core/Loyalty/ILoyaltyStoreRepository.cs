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
/// Provides persistence operations for <see cref="WorkspaceLoyaltyStoreItem"/> catalog items and <see cref="WorkspaceLoyaltyRedemption"/> records.
/// </summary>
public interface ILoyaltyStoreRepository
{
    /// <summary>
    /// Retrieves loyalty store items configured for a workspace.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="enabledOnly">When <see langword="true"/>, returns only enabled store items.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A read-only list of <see cref="WorkspaceLoyaltyStoreItem"/> entities.</returns>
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
    /// Creates or updates a loyalty store item.
    /// </summary>
    /// <param name="item">The store item entity to persist.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The persisted <see cref="WorkspaceLoyaltyStoreItem"/>.</returns>
    ValueTask<WorkspaceLoyaltyStoreItem> UpsertItemAsync(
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
    /// Persists a new loyalty store redemption record.
    /// </summary>
    /// <param name="redemption">The redemption record to create.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The persisted <see cref="WorkspaceLoyaltyRedemption"/>.</returns>
    ValueTask<WorkspaceLoyaltyRedemption> CreateRedemptionAsync(
        WorkspaceLoyaltyRedemption redemption,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Retrieves a loyalty store redemption record by identifier within a workspace.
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
    /// Retrieves recent loyalty store redemptions for a workspace, optionally filtered by status.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="status">Optional status filter.</param>
    /// <param name="limit">Maximum number of redemptions to return.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A read-only list of matching <see cref="WorkspaceLoyaltyRedemption"/> records ordered newest first.</returns>
    ValueTask<IReadOnlyList<WorkspaceLoyaltyRedemption>> GetRedemptionsAsync(
        Guid workspaceId,
        LoyaltyRedemptionStatus? status = null,
        int limit = 100,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Counts non-refunded redemptions for a store item within a stream session (or overall when <paramref name="streamSessionId"/> is <see langword="null"/>).
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="storeItemId">The store item identifier.</param>
    /// <param name="streamSessionId">The stream session identifier, or <see langword="null"/>.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The count of active/fulfilled redemptions.</returns>
    ValueTask<int> CountStreamRedemptionsAsync(
        Guid workspaceId,
        Guid storeItemId,
        Guid? streamSessionId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Atomically transitions a redemption's status only when its current status equals <paramref name="expectedCurrentStatus"/>, ensuring refund idempotency.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="redemptionId">The redemption identifier.</param>
    /// <param name="expectedCurrentStatus">The expected current status required for transition.</param>
    /// <param name="newStatus">The target status to apply.</param>
    /// <param name="cancellationReason">Optional cancellation or refund reason.</param>
    /// <param name="moderatedByPanelUserId">Optional moderator panel user identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns><see langword="true"/> if the row matched <paramref name="expectedCurrentStatus"/> and transitioned; otherwise, <see langword="false"/>.</returns>
    ValueTask<bool> TryTransitionRedemptionStatusAsync(
        Guid workspaceId,
        Guid redemptionId,
        LoyaltyRedemptionStatus expectedCurrentStatus,
        LoyaltyRedemptionStatus newStatus,
        string? cancellationReason = null,
        Guid? moderatedByPanelUserId = null,
        CancellationToken cancellationToken = default);
}
