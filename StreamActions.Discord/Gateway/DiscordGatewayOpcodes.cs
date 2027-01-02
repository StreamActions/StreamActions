/*
 * This file is part of StreamActions.
 * Copyright © 2019-2027 StreamActions Team (streamactions.github.io)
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

namespace StreamActions.Discord.Gateway;

/// <summary>
/// Identifies Discord Gateway WebSocket opcodes.
/// </summary>
public enum DiscordGatewayOpcodes
{
    /// <summary>
    /// An event was dispatched (Receive).
    /// </summary>
    Dispatch = 0,

    /// <summary>
    /// Fired periodically by the client to keep the connection alive (Send/Receive).
    /// </summary>
    Heartbeat = 1,

    /// <summary>
    /// Starts a new session during the initial handshake (Send).
    /// </summary>
    Identify = 2,

    /// <summary>
    /// Updates the client's presence (Send).
    /// </summary>
    PresenceUpdate = 3,

    /// <summary>
    /// Joins, leaves, or moves between voice channels (Send).
    /// </summary>
    VoiceStateUpdate = 4,

    /// <summary>
    /// Resumes a previous session that was disconnected (Send).
    /// </summary>
    Resume = 6,

    /// <summary>
    /// Instructs the client to reconnect and resume immediately (Receive).
    /// </summary>
    Reconnect = 7,

    /// <summary>
    /// Requests information about offline guild members (Send).
    /// </summary>
    RequestGuildMembers = 8,

    /// <summary>
    /// Indicates the session has been invalidated; client should reconnect and identify or resume (Receive).
    /// </summary>
    InvalidSession = 9,

    /// <summary>
    /// Sent immediately after connecting, containing the heartbeat interval (Receive).
    /// </summary>
    Hello = 10,

    /// <summary>
    /// Sent in response to receiving a heartbeat to acknowledge it was received (Receive).
    /// </summary>
    HeartbeatAck = 11
}
