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
/// Represents a platform chat channel belonging to a workspace.
/// </summary>
public interface IChatChannel
{
    /// <summary>
    /// Gets the workspace identifier that owns this channel.
    /// </summary>
    Guid WorkspaceId { get; }

    /// <summary>
    /// Gets the platform identifier (for example, <c>twitch</c> or <c>discord</c>).
    /// </summary>
    string PlatformId { get; }

    /// <summary>
    /// Gets the platform-specific channel identifier.
    /// </summary>
    string ChannelId { get; }

    /// <summary>
    /// Gets the human-readable channel name or login.
    /// </summary>
    string ChannelName { get; }
}

