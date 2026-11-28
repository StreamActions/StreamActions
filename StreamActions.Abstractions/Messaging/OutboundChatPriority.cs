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
/// Defines the priority lanes used by the outbound chat dispatcher, ordered from highest to lowest priority.
/// </summary>
public enum OutboundChatPriority
{
    /// <summary>
    /// Highest-priority lane for immediate moderation actions and notices; applies backpressure without dropping messages.
    /// </summary>
    ModerationImmediate = 0,

    /// <summary>
    /// High-priority lane for interactive command replies; applies backpressure without dropping messages.
    /// </summary>
    CommandReply = 1,

    /// <summary>
    /// Normal-priority lane for stream event announcements; drops the oldest queued message when saturated.
    /// </summary>
    EventAnnouncement = 2,

    /// <summary>
    /// Lowest-priority lane for scheduled timer messages; drops the oldest queued message when saturated.
    /// </summary>
    Timer = 3,
}

