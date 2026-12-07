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

using StreamActions.Core.Entities.Workspaces;

namespace StreamActions.Core.Entities.Features;

/// <summary>
/// Persisted per-workspace configuration for chat minigames (<c>!roll</c>, <c>!slot</c>, <c>!roulette</c>, <c>!8ball</c>, and <c>!adventure</c>).
/// </summary>
public sealed class WorkspaceMinigameSettings
{
    /// <summary>
    /// Gets or sets the unique settings record identifier.
    /// </summary>
    public Guid Id { get; set; }

    /// <summary>
    /// Gets or sets the owning <see cref="Workspace"/> identifier.
    /// </summary>
    public Guid WorkspaceId { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether chat minigames are enabled for the workspace.
    /// </summary>
    public bool IsEnabled { get; set; } = true;

    /// <summary>
    /// Gets or sets the per-viewer cooldown in seconds for <c>!roll</c>.
    /// </summary>
    public int RollCooldownSeconds { get; set; } = 30;

    /// <summary>
    /// Gets or sets the loyalty points cost to play <c>!roll</c>.
    /// </summary>
    public long RollCostPoints { get; set; }

    /// <summary>
    /// Gets or sets the number of sides on each die rolled by <c>!roll</c>.
    /// </summary>
    public int RollMaxSides { get; set; } = 6;

    /// <summary>
    /// Gets or sets the bonus points awarded when <c>!roll</c> produces doubles.
    /// </summary>
    public long RollDoublesBonusPoints { get; set; } = 50;

    /// <summary>
    /// Gets or sets the per-viewer cooldown in seconds for <c>!slot</c>.
    /// </summary>
    public int SlotCooldownSeconds { get; set; } = 30;

    /// <summary>
    /// Gets or sets the loyalty points cost to spin <c>!slot</c>.
    /// </summary>
    public long SlotCostPoints { get; set; } = 10;

    /// <summary>
    /// Gets or sets the payout multiplier when <c>!slot</c> lands three matching symbols.
    /// </summary>
    public int SlotJackpotMultiplier { get; set; } = 10;

    /// <summary>
    /// Gets or sets the payout multiplier when <c>!slot</c> lands two matching symbols.
    /// </summary>
    public int SlotPairMultiplier { get; set; } = 2;

    /// <summary>
    /// Gets or sets the per-viewer cooldown in seconds for <c>!roulette</c>.
    /// </summary>
    public int RouletteCooldownSeconds { get; set; } = 60;

    /// <summary>
    /// Gets or sets the total chambers used by <c>!roulette</c> (<c>1</c> in <see cref="RouletteChambers"/> elimination chance).
    /// </summary>
    public int RouletteChambers { get; set; } = 6;

    /// <summary>
    /// Gets or sets the points awarded for surviving <c>!roulette</c>.
    /// </summary>
    public long RouletteSurvivalRewardPoints { get; set; } = 25;

    /// <summary>
    /// Gets or sets the per-viewer cooldown in seconds for <c>!8ball</c>.
    /// </summary>
    public int EightBallCooldownSeconds { get; set; } = 15;

    /// <summary>
    /// Gets or sets the join window duration in seconds for a multiplayer <c>!adventure</c> lobby.
    /// </summary>
    public int AdventureJoinWindowSeconds { get; set; } = 60;

    /// <summary>
    /// Gets or sets the workspace-wide cooldown in seconds after an <c>!adventure</c> resolves before another can start.
    /// </summary>
    public int AdventureCooldownSeconds { get; set; } = 180;

    /// <summary>
    /// Gets or sets the minimum wager in points to join <c>!adventure</c>.
    /// </summary>
    public long AdventureMinBetPoints { get; set; } = 10;

    /// <summary>
    /// Gets or sets the maximum wager in points to join <c>!adventure</c>.
    /// </summary>
    public long AdventureMaxBetPoints { get; set; } = 1000;

    /// <summary>
    /// Gets or sets the percentage chance (<c>0..100</c>) for an <c>!adventure</c> party to succeed.
    /// </summary>
    public int AdventureWinChancePercent { get; set; } = 55;

    /// <summary>
    /// Gets or sets the payout multiplier applied to winning <c>!adventure</c> wagers.
    /// </summary>
    public decimal AdventurePayoutMultiplier { get; set; } = 2.0m;

    /// <summary>
    /// Gets or sets the UTC timestamp when the settings were last updated.
    /// </summary>
    public DateTimeOffset UpdatedAtUtc { get; set; }
}

