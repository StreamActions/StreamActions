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

namespace StreamActions.Abstractions.Permissions;

/// <summary>
/// Represents a tri-state permission grant rule.
/// </summary>
public enum PermissionState
{
    /// <summary>
    /// Inherits the permission evaluation from parent or default rules.
    /// </summary>
    Inherit = 0,

    /// <summary>
    /// Explicitly grants the permission.
    /// </summary>
    Allow = 1,

    /// <summary>
    /// Explicitly denies the permission, overriding any <see cref="Allow"/> rules.
    /// </summary>
    Deny = 2,
}

