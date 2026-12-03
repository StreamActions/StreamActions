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
using StreamActions.Core.Loyalty;

namespace StreamActions.Core.Entities.Features;

/// <summary>
/// Represents a loyalty points store or soundboard item within a <see cref="Workspace"/>.
/// </summary>
public sealed class WorkspaceLoyaltyStoreItem
{
    /// <summary>
    /// Gets or sets the unique store item identifier.
    /// </summary>
    public Guid Id { get; set; }

    /// <summary>
    /// Gets or sets the parent <see cref="Workspace"/> identifier.
    /// </summary>
    public Guid WorkspaceId { get; set; }

    /// <summary>
    /// Gets or sets the unique item slug within the workspace.
    /// </summary>
    public string Slug { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the display title of the store item.
    /// </summary>
    public string Title { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the optional description of the store item.
    /// </summary>
    public string Description { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the execution behavior type of the store item.
    /// </summary>
    public LoyaltyStoreItemType ItemType { get; set; } = LoyaltyStoreItemType.CustomRoutine;

    /// <summary>
    /// Gets or sets the loyalty points cost to redeem this item.
    /// </summary>
    public long CostPoints { get; set; }

    /// <summary>
    /// Gets or sets the global cooldown in seconds between redemptions.
    /// </summary>
    public int GlobalCooldownSeconds { get; set; }

    /// <summary>
    /// Gets or sets the per-user cooldown in seconds between redemptions.
    /// </summary>
    public int UserCooldownSeconds { get; set; }

    /// <summary>
    /// Gets or sets the optional maximum redemptions allowed per stream.
    /// </summary>
    public int? MaxRedemptionsPerStream { get; set; }

    /// <summary>
    /// Gets or sets the serialized JSON action routine executed upon redemption.
    /// </summary>
    public string RoutineJson { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the optional Action Block task identifier invoked for <see cref="LoyaltyStoreItemType.ActionBlockTask"/> items.
    /// </summary>
    public Guid? ActionTaskId { get; set; }

    /// <summary>
    /// Gets or sets the optional sound asset key played for <see cref="LoyaltyStoreItemType.SoundboardAlert"/> items.
    /// </summary>
    public string? SoundAssetKey { get; set; }

    /// <summary>
    /// Gets or sets the optional overlay alert template text displayed for <see cref="LoyaltyStoreItemType.SoundboardAlert"/> items.
    /// </summary>
    public string? AlertTemplateText { get; set; }

    /// <summary>
    /// Gets or sets the optional countdown timer slug extended for <see cref="LoyaltyStoreItemType.CountdownTimerIncrease"/> items.
    /// </summary>
    public string? CountdownTimerSlug { get; set; }

    /// <summary>
    /// Gets or sets the optional duration in seconds added to the countdown timer for <see cref="LoyaltyStoreItemType.CountdownTimerIncrease"/> items.
    /// </summary>
    public int? CountdownTimerIncreaseSeconds { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether the stream must be live to redeem this item.
    /// </summary>
    public bool RequireStreamLive { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether the store item is enabled.
    /// </summary>
    public bool IsEnabled { get; set; }

    /// <summary>
    /// Gets or sets the UTC timestamp when the store item was created.
    /// </summary>
    public DateTimeOffset CreatedAtUtc { get; set; }

    /// <summary>
    /// Gets or sets the UTC timestamp when the store item was last updated.
    /// </summary>
    public DateTimeOffset UpdatedAtUtc { get; set; }
}
