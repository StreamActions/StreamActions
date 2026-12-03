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
/// Represents a logical command group organizing <see cref="CustomCommand"/> entries within a <see cref="Workspace"/>.
/// </summary>
public sealed class WorkspaceCommandGroup
{
    /// <summary>
    /// Gets or sets the unique command group identifier.
    /// </summary>
    public Guid Id { get; set; }

    /// <summary>
    /// Gets or sets the parent <see cref="Workspace"/> identifier.
    /// </summary>
    public Guid WorkspaceId { get; set; }

    /// <summary>
    /// Gets or sets the unique group name within the workspace.
    /// </summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets an optional description explaining the purpose of the command group.
    /// </summary>
    public string? Description { get; set; }

    /// <summary>
    /// Gets or sets the optional default permission key inherited by member commands whose own permission evaluates to inherit.
    /// </summary>
    public string? DefaultPermissionKey { get; set; }

    /// <summary>
    /// Gets or sets the optional default global cooldown in seconds inherited by member commands with zero global cooldown.
    /// </summary>
    public int? DefaultGlobalCooldownSeconds { get; set; }

    /// <summary>
    /// Gets or sets the optional default per-user cooldown in seconds inherited by member commands with zero user cooldown.
    /// </summary>
    public int? DefaultUserCooldownSeconds { get; set; }

    /// <summary>
    /// Gets or sets the optional default loyalty point cost inherited by member commands with zero point cost.
    /// </summary>
    public long? DefaultCostPoints { get; set; }

    /// <summary>
    /// Gets or sets the optional game or category restriction required for commands in this group to execute.
    /// </summary>
    public string? GameRestriction { get; set; }

    /// <summary>
    /// Gets or sets the display sort order within the workspace.
    /// </summary>
    public int SortOrder { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether the command group is enabled.
    /// </summary>
    public bool IsEnabled { get; set; } = true;

    /// <summary>
    /// Gets or sets the UTC timestamp when the group was created.
    /// </summary>
    public DateTimeOffset CreatedAtUtc { get; set; }

    /// <summary>
    /// Gets or sets the UTC timestamp when the group was last updated.
    /// </summary>
    public DateTimeOffset UpdatedAtUtc { get; set; }
}
