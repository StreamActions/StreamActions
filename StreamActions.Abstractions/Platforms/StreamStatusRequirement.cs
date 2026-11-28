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
/// Defines when a command or timer is eligible to execute based on stream status.
/// </summary>
public enum StreamStatusRequirement
{
    /// <summary>
    /// Eligible whether the stream is online or offline.
    /// </summary>
    Both = 0,

    /// <summary>
    /// Eligible only when the stream is live/online.
    /// </summary>
    OnlineOnly = 1,

    /// <summary>
    /// Eligible only when the stream is offline.
    /// </summary>
    OfflineOnly = 2,
}

