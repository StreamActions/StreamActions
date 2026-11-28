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

namespace StreamActions.Abstractions.Platforms;

/// <summary>
/// Defines the role of a platform attached to a workspace.
/// </summary>
public enum PlatformRole
{
    /// <summary>
    /// The primary platform that anchors the workspace.
    /// </summary>
    Primary = 0,

    /// <summary>
    /// A peer platform used for simulcasting alongside the primary platform.
    /// </summary>
    SimulcastPeer = 1,

    /// <summary>
    /// An add-on platform such as Discord that augments the workspace.
    /// </summary>
    Addon = 2,
}

