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

namespace StreamActions.Core.Entities.Configuration;

/// <summary>
/// Specifies the visual severity level for an instance-wide operator broadcast banner.
/// </summary>
public enum InstanceBroadcastSeverity
{
    /// <summary>
    /// Informational announcement banner.
    /// </summary>
    Info = 0,

    /// <summary>
    /// Warning banner indicating degraded service or upcoming maintenance.
    /// </summary>
    Warning = 1,

    /// <summary>
    /// Critical alert banner requiring immediate operator attention.
    /// </summary>
    Critical = 2,
}

