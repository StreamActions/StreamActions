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

namespace StreamActions.Core.Triggers;

/// <summary>
/// Identifies the target feature domain invoked by a <see cref="Entities.Features.WorkspaceExternalTrigger"/> or inline external trigger request.
/// </summary>
public enum ExternalTriggerActionType
{
    /// <summary>
    /// Executes an Action Block task or dispatches the <c>external.trigger.invoked</c> Action Block profile trigger.
    /// </summary>
    ActionBlock = 0,

    /// <summary>
    /// Mutates a named workspace counter (<c>increment</c>, <c>decrement</c>, <c>set</c>, or <c>reset</c>).
    /// </summary>
    Counter = 1,

    /// <summary>
    /// Controls a workspace countdown timer (<c>start</c>, <c>pause</c>, <c>reset</c>, <c>add</c>, or <c>subtract</c>).
    /// </summary>
    CountdownTimer = 2,

    /// <summary>
    /// Controls emergency chat lockdown mode (<c>enable</c>, <c>disable</c>, or <c>toggle</c>).
    /// </summary>
    Lockdown = 3,

    /// <summary>
    /// Controls the workspace overlay alert announcement queue (<c>skip</c>, <c>mute</c>, <c>pause</c>, <c>resume</c>, <c>toggle_pause</c>, <c>play_next</c>, or <c>clear_queue</c>).
    /// </summary>
    AlertQueue = 4,
}
