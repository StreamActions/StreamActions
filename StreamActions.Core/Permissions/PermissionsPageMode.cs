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

namespace StreamActions.Core.Permissions;

/// <summary>
/// Represents the active view mode of the permissions management pages (<c>/permissions</c> and <c>/admin/global-permissions</c>).
/// </summary>
public enum PermissionsPageMode
{
    /// <summary>
    /// Displays the list of permission groups and the permission audit launcher.
    /// </summary>
    List = 0,

    /// <summary>
    /// Displays a read-only view of a single permission group's grants and members/workspaces, or an effective permission audit breakdown.
    /// </summary>
    View = 1,

    /// <summary>
    /// Displays the single-group permission editor with staged edits, bulk actions, and sticky Save/Revert controls.
    /// </summary>
    Edit = 2,
}
