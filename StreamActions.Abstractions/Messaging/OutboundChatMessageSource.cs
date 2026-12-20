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
/// Identifies the subsystem that originated an <see cref="OutboundChatMessage"/>.
/// </summary>
public enum OutboundChatMessageSource
{
    /// <summary>
    /// General or unspecified outbound chat origin.
    /// </summary>
    General = 0,

    /// <summary>
    /// Originated from a chat or whisper command reply.
    /// </summary>
    CommandReply = 1,

    /// <summary>
    /// Originated from an Action Block flow (<see cref="Actions.SendMessageActionBlock"/>).
    /// </summary>
    ActionBlock = 2,

    /// <summary>
    /// Originated from a scheduled timer broadcast.
    /// </summary>
    Timer = 3,

    /// <summary>
    /// Originated from a ClearScript V8 script (<c>$.say</c> / <c>$.sendChat</c>).
    /// </summary>
    Script = 4,

    /// <summary>
    /// Originated from a platform event announcement or lifecycle notification.
    /// </summary>
    EventAnnouncement = 5,

    /// <summary>
    /// Originated from an automated moderation warning.
    /// </summary>
    ModerationWarning = 6,
}
