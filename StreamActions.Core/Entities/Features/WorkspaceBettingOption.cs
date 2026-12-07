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

using StreamActions.Core.Betting;

namespace StreamActions.Core.Entities.Features;

/// <summary>
/// Represents an individual selectable outcome option within a <see cref="WorkspaceBettingPool"/>.
/// </summary>
public sealed class WorkspaceBettingOption
{
    /// <summary>
    /// Gets or sets the unique betting option identifier.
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
    /// Gets or sets the 1-based option number used for chat selection and display ordering.
    /// </summary>
    public int OptionNumber { get; set; }

    /// <summary>
    /// Gets or sets the display label for this option.
    /// </summary>
    public string Label { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the normalized lowercase trimmed form of <see cref="Label"/> for exact case-insensitive matching.
    /// </summary>
    public string NormalizedLabel { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the fixed-odds payout multiplier applied when the parent pool uses <see cref="BettingPayoutMode.FixedOdds"/>.
    /// </summary>
    public decimal FixedOddsMultiplier { get; set; } = 2.0m;
}

