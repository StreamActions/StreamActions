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

namespace StreamActions.Core.Entities.Features;

/// <summary>
/// Represents a canonical viewer's ticket entry in a <see cref="WorkspaceRaffle"/>.
/// </summary>
public sealed class WorkspaceRaffleEntry
{
    /// <summary>
    /// Gets or sets the unique entry identifier.
    /// </summary>
    public Guid Id { get; set; }

    /// <summary>
    /// Gets or sets the parent workspace identifier.
    /// </summary>
    public Guid WorkspaceId { get; set; }

    /// <summary>
    /// Gets or sets the parent <see cref="WorkspaceRaffle"/> identifier.
    /// </summary>
    public Guid RaffleId { get; set; }

    /// <summary>
    /// Gets or sets the canonical <see cref="WorkspaceViewerProfile"/> identifier (or deterministic fallback ID for unpersisted viewers).
    /// </summary>
    public Guid ViewerProfileId { get; set; }

    /// <summary>
    /// Gets or sets the normalized platform identifier from which the viewer entered.
    /// </summary>
    public string PlatformId { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the normalized platform-specific user identifier from which the viewer entered.
    /// </summary>
    public string PlatformUserId { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the viewer's display name at the time of entry.
    /// </summary>
    public string DisplayName { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the number of entries purchased by the viewer.
    /// </summary>
    public int PurchasedEntries { get; set; }

    /// <summary>
    /// Gets or sets the zero-cost bonus tickets granted via weight rules.
    /// </summary>
    public int BonusEntries { get; set; }

    /// <summary>
    /// Gets or sets the effective total tickets in the draw pool for this viewer.
    /// </summary>
    public int EffectiveTickets { get; set; }

    /// <summary>
    /// Gets or sets the total canonical loyalty points paid for <see cref="PurchasedEntries"/>.
    /// </summary>
    public long PointsPaid { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether <see cref="PointsPaid"/> has been refunded upon cancellation.
    /// </summary>
    public bool PointsRefunded { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether this entry has been removed from the active draw pool (for example, after winning with <see cref="WorkspaceRaffle.RemoveWinnerOnRedraw"/> enabled or upon cancellation).
    /// </summary>
    public bool IsRemovedFromPool { get; set; }

    /// <summary>
    /// Gets or sets the UTC timestamp when the viewer first entered this raffle.
    /// </summary>
    public DateTimeOffset EnteredAtUtc { get; set; }

    /// <summary>
    /// Gets or sets the UTC timestamp when this entry was last updated.
    /// </summary>
    public DateTimeOffset UpdatedAtUtc { get; set; }
}

