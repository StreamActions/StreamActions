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

using StreamActions.Abstractions.Platforms;

namespace StreamActions.Abstractions.Commands;

/// <summary>
/// Structured chat command metadata declared by a workspace script outside the script source code.
/// </summary>
/// <param name="Trigger">The chat command trigger (for example, <c>!heist</c> or <c>heist</c>).</param>
/// <param name="DefaultAllowedDesignations">Default platform user designations granted access on initial registration.</param>
/// <param name="GlobalCooldownSeconds">Optional global cooldown in seconds.</param>
/// <param name="UserCooldownSeconds">Optional per-user cooldown in seconds.</param>
public sealed record ScriptCommandRegistration(
    string Trigger,
    PlatformUserDesignations DefaultAllowedDesignations = PlatformUserDesignations.Everyone,
    int GlobalCooldownSeconds = 0,
    int UserCooldownSeconds = 0);

