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
/// Defines which attached workspace platforms receive an outbound message.
/// </summary>
public enum OutboundTargetScope
{
    /// <summary>
    /// Routes the message only to the platform and channel where the invocation originated.
    /// </summary>
    OriginPlatform = 0,

    /// <summary>
    /// Routes the message only to the workspace's primary platform channel.
    /// </summary>
    PrimaryPlatformOnly = 1,

    /// <summary>
    /// Routes the message to all currently live streaming platforms (primary and simulcast peers) attached to the workspace.
    /// </summary>
    AllActiveStreamPlatforms = 2,

    /// <summary>
    /// Routes the message only to the explicitly targeted <see cref="OutboundChatMessage.PlatformId"/> (and optional <see cref="OutboundChatMessage.ChannelId"/>).
    /// </summary>
    SpecificPlatform = 3,
}

