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

namespace StreamActions.Abstractions.Messaging;

/// <summary>
/// Defines how identical outbound messages sent within the duplicate-guard window are handled.
/// </summary>
public enum DuplicateMessagePolicy
{
    /// <summary>
    /// Suppresses identical messages within the duplicate window unless the platform permits duplicates for non-moderators or the bot is a moderator or VIP.
    /// </summary>
    PlatformDefault = 0,

    /// <summary>
    /// Always suppresses identical messages sent to the same channel within the duplicate window, regardless of moderator or VIP status.
    /// </summary>
    Suppress = 1,

    /// <summary>
    /// Bypasses the duplicate-message guard and always sends the message.
    /// </summary>
    Allow = 2,
}

