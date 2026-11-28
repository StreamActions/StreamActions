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
/// Defines the role of an OAuth or API token stored for a platform.
/// </summary>
public enum TokenRole
{
    /// <summary>
    /// The broadcaster or channel owner token.
    /// </summary>
    Broadcaster = 0,

    /// <summary>
    /// The bot chat account token.
    /// </summary>
    BotChat = 1,

    /// <summary>
    /// An application-level client credentials token.
    /// </summary>
    App = 2,
}

