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

using System.Diagnostics.CodeAnalysis;

namespace StreamActions.Abstractions.Overlays;

/// <summary>
/// Composable bitmask flags representing active reasons why an announcement queue is held.
/// </summary>
[Flags]
[SuppressMessage("Naming", "CA1714:Flags enums should have plural names", Justification = "Composable bitmask representing one or more active queue pause reasons.")]
public enum QueuePauseReason
{
    /// <summary>
    /// No hold reason is active.
    /// </summary>
    None = 0,

    /// <summary>
    /// Held manually by an operator or command.
    /// </summary>
    Manual = 1 << 0,

    /// <summary>
    /// Held because no visible overlay renderer is currently connected.
    /// </summary>
    NoVisibleRenderer = 1 << 1,

    /// <summary>
    /// Held automatically by a burst-protection shield.
    /// </summary>
    BurstShield = 1 << 2,

    /// <summary>
    /// Held by an automated scene or stream-state rule.
    /// </summary>
    SceneRule = 1 << 3,
}
