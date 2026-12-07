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
using StreamActions.Core.Entities.Workspaces;

namespace StreamActions.Core.Entities.Features;

/// <summary>
/// Represents a multi-option loyalty points betting pool within a <see cref="Workspace"/>.
/// </summary>
public sealed class WorkspaceBettingPool
{
    /// <summary>
    /// Gets or sets the unique betting pool identifier.
    /// </summary>
    public Guid Id { get; set; }

    /// <summary>
    /// Gets or sets the parent <see cref="Workspace"/> identifier.
    /// </summary>
    public Guid WorkspaceId { get; set; }

    /// <summary>
    /// Gets or sets the betting pool title or question.
    /// </summary>
    public string Title { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the workspace-unique normalized slug identifying this betting pool.
    /// </summary>
    public string Slug { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the current lifecycle status of the betting pool.
    /// </summary>
    public BettingPoolStatus Status { get; set; } = BettingPoolStatus.Open;

    /// <summary>
    /// Gets or sets the payout calculation mode for resolving winning wagers.
    /// </summary>
    public BettingPayoutMode PayoutMode { get; set; } = BettingPayoutMode.Parimutuel;

    /// <summary>
    /// Gets or sets the minimum allowed wager in loyalty points.
    /// </summary>
    public long MinBetPoints { get; set; } = 10;

    /// <summary>
    /// Gets or sets the maximum allowed wager in loyalty points (<c>0</c> means unlimited).
    /// </summary>
    public long MaxBetPoints { get; set; }

    /// <summary>
    /// Gets or sets the optional auto-lock timer duration in seconds configured when opened.
    /// </summary>
    public int? LockDurationSeconds { get; set; }

    /// <summary>
    /// Gets or sets the UTC timestamp at which an open pool automatically locks, or <see langword="null"/> when unconfigured or locked.
    /// </summary>
    public DateTimeOffset? LocksAtUtc { get; set; }

    /// <summary>
    /// Gets or sets the identifier of the winning <see cref="WorkspaceBettingOption"/> once resolved.
    /// </summary>
    public Guid? WinningOptionId { get; set; }

    /// <summary>
    /// Gets or sets the UTC timestamp when the betting pool was created.
    /// </summary>
    public DateTimeOffset CreatedAtUtc { get; set; }

    /// <summary>
    /// Gets or sets the UTC timestamp when the betting pool was last updated.
    /// </summary>
    public DateTimeOffset UpdatedAtUtc { get; set; }

    /// <summary>
    /// Gets or sets the UTC timestamp when the betting pool was locked, if locked.
    /// </summary>
    public DateTimeOffset? LockedAtUtc { get; set; }

    /// <summary>
    /// Gets or sets the UTC timestamp when the betting pool was resolved or canceled, if applicable.
    /// </summary>
    public DateTimeOffset? ResolvedAtUtc { get; set; }

    /// <summary>
    /// Gets the betting options belonging to this pool.
    /// </summary>
    public ICollection<WorkspaceBettingOption> Options { get; } = [];

    /// <summary>
    /// Gets the viewer wagers placed in this pool.
    /// </summary>
    public ICollection<WorkspaceBettingWager> Wagers { get; } = [];
}

