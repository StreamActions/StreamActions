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
/// Represents a single viewer wager placed on an option in a <see cref="WorkspaceBettingPool"/>.
/// </summary>
public sealed class WorkspaceBettingWager
{
    /// <summary>
    /// Gets or sets the unique wager identifier.
    /// </summary>
    public Guid Id { get; set; }

    /// <summary>
    /// Gets or sets the owning workspace identifier.
    /// </summary>
    public Guid WorkspaceId { get; set; }

    /// <summary>
    /// Gets or sets the parent <see cref="WorkspaceBettingPool"/> identifier.
    /// </summary>
    public Guid PoolId { get; set; }

    /// <summary>
    /// Gets or sets the selected <see cref="WorkspaceBettingOption"/> identifier.
    /// </summary>
    public Guid OptionId { get; set; }

    /// <summary>
    /// Gets or sets the canonical <see cref="WorkspaceViewerProfile"/> identifier (or deterministic fallback key) ensuring one wager per viewer per pool.
    /// </summary>
    public Guid ViewerProfileId { get; set; }

    /// <summary>
    /// Gets or sets the normalized originating platform identifier.
    /// </summary>
    public string PlatformId { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the normalized platform-specific user identifier.
    /// </summary>
    public string PlatformUserId { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the viewer's display name captured when placing the wager.
    /// </summary>
    public string DisplayName { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the wagered amount in loyalty points.
    /// </summary>
    public long AmountPoints { get; set; }

    /// <summary>
    /// Gets or sets the total points paid out to this wager upon winning resolution.
    /// </summary>
    public long PayoutPoints { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether this wager's points have been refunded due to pool cancellation.
    /// </summary>
    public bool IsRefunded { get; set; }

    /// <summary>
    /// Gets or sets the UTC timestamp when the wager was placed.
    /// </summary>
    public DateTimeOffset PlacedAtUtc { get; set; }

    /// <summary>
    /// Gets or sets the UTC timestamp when the wager was last updated.
    /// </summary>
    public DateTimeOffset UpdatedAtUtc { get; set; }
}

