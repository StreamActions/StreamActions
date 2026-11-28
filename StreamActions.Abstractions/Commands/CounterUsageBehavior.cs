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

namespace StreamActions.Abstractions.Commands;

/// <summary>
/// Defines how a bound counter behaves when a custom command is executed.
/// </summary>
public enum CounterUsageBehavior
{
    /// <summary>
    /// Does not modify or read the bound counter.
    /// </summary>
    None = 0,

    /// <summary>
    /// Increments the bound counter by one on command use.
    /// </summary>
    IncrementOnUse = 1,

    /// <summary>
    /// Decrements the bound counter by one on command use.
    /// </summary>
    DecrementOnUse = 2,

    /// <summary>
    /// Reads the current value of the bound counter without modifying it.
    /// </summary>
    ReadOnly = 3,

    /// <summary>
    /// Sets the bound counter value from the first command argument.
    /// </summary>
    SetFromArg1 = 4,

    /// <summary>
    /// Resets the bound counter value to zero.
    /// </summary>
    ResetToZero = 5,

    /// <summary>
    /// Mutates or reads the bound counter using parameterized arguments (for example, <c>+1</c>, <c>-2</c>, or <c>=10</c>).
    /// </summary>
    Parameterized = 6,
}

