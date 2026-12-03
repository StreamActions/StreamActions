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

using StreamActions.Core.Entities.Auth;
using StreamActions.Core.Entities.Workspaces;
using StreamActions.Core.Loyalty;

namespace StreamActions.Core.Entities.Features;

/// <summary>
/// Represents an individual viewer redemption of a <see cref="WorkspaceLoyaltyStoreItem"/> within a <see cref="Workspace"/>.
/// </summary>
public sealed class WorkspaceLoyaltyRedemption
{
    /// <summary>
    /// Gets or sets the unique redemption identifier.
    /// </summary>
    public Guid Id { get; set; }

    /// <summary>
    /// Gets or sets the parent <see cref="Workspace"/> identifier.
    /// </summary>
    public Guid WorkspaceId { get; set; }

    /// <summary>
    /// Gets or sets the redeemed <see cref="WorkspaceLoyaltyStoreItem"/> identifier.
    /// </summary>
    public Guid StoreItemId { get; set; }

    /// <summary>
    /// Gets or sets the snapshot of the store item slug at redemption time.
    /// </summary>
    public string ItemSlug { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the snapshot of the store item title at redemption time.
    /// </summary>
    public string ItemTitle { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the normalized platform identifier of the redeeming viewer.
    /// </summary>
    public string PlatformId { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the normalized platform user identifier of the redeeming viewer.
    /// </summary>
    public string PlatformUserId { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the redeeming viewer's login handle at redemption time.
    /// </summary>
    public string RedeemerLogin { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the redeeming viewer's display name at redemption time.
    /// </summary>
    public string RedeemerDisplayName { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the points deducted for this redemption.
    /// </summary>
    public long CostPoints { get; set; }

    /// <summary>
    /// Gets or sets the optional user-supplied redemption input text.
    /// </summary>
    public string? UserInput { get; set; }

    /// <summary>
    /// Gets or sets the optional stream session identifier during which the redemption occurred.
    /// </summary>
    public Guid? StreamSessionId { get; set; }

    /// <summary>
    /// Gets or sets the current lifecycle status of the redemption.
    /// </summary>
    public LoyaltyRedemptionStatus Status { get; set; }

    /// <summary>
    /// Gets or sets the optional cancellation or refund reason.
    /// </summary>
    public string? CancellationReason { get; set; }

    /// <summary>
    /// Gets or sets the optional <see cref="PanelUser"/> identifier of the moderator who resolved the redemption.
    /// </summary>
    public Guid? ModeratedByPanelUserId { get; set; }

    /// <summary>
    /// Gets or sets the UTC timestamp when the redemption was created.
    /// </summary>
    public DateTimeOffset RedeemedAtUtc { get; set; }

    /// <summary>
    /// Gets or sets the UTC timestamp when the redemption was fulfilled, cancelled, or refunded.
    /// </summary>
    public DateTimeOffset? ResolvedAtUtc { get; set; }
}
