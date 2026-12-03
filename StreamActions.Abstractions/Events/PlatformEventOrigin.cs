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

namespace StreamActions.Abstractions.Events;

/// <summary>
/// Identifies the origin role of an inbound platform event within a workspace.
/// </summary>
public enum PlatformEventOrigin
{
    /// <summary>
    /// Originated from the workspace's primary streaming platform channel.
    /// </summary>
    Primary = 0,

    /// <summary>
    /// Originated from a simulcast peer platform channel.
    /// </summary>
    SimulcastPeer = 1,

    /// <summary>
    /// Originated from an auxiliary addon integration (such as Discord or external donation alerts).
    /// </summary>
    Addon = 2,
}
