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

namespace StreamActions.Discord.Gateway;

/// <summary>
/// Identifies Discord Gateway WebSocket close event codes.
/// </summary>
public enum DiscordGatewayCloseCodes
{
    /// <summary>
    /// An unknown error occurred; client may reconnect.
    /// </summary>
    UnknownError = 4000,

    /// <summary>
    /// An invalid Gateway opcode or payload was sent.
    /// </summary>
    UnknownOpcode = 4001,

    /// <summary>
    /// An invalid payload was sent to the Gateway.
    /// </summary>
    DecodeError = 4002,

    /// <summary>
    /// A payload was sent prior to identifying.
    /// </summary>
    NotAuthenticated = 4003,

    /// <summary>
    /// The account token sent with the identify payload is incorrect (non-resumable).
    /// </summary>
    AuthenticationFailed = 4004,

    /// <summary>
    /// More than one identify payload was sent.
    /// </summary>
    AlreadyAuthenticated = 4005,

    /// <summary>
    /// The sequence sent when resuming the session was invalid.
    /// </summary>
    InvalidSeq = 4007,

    /// <summary>
    /// The client exceeded the Gateway rate limit.
    /// </summary>
    RateLimited = 4008,

    /// <summary>
    /// The session timed out; reconnect and start a new one.
    /// </summary>
    SessionTimedOut = 4009,

    /// <summary>
    /// An invalid shard was sent when identifying (non-resumable).
    /// </summary>
    InvalidShard = 4010,

    /// <summary>
    /// The session would have handled too many guilds; sharding is required (non-resumable).
    /// </summary>
    ShardingRequired = 4011,

    /// <summary>
    /// An invalid Gateway API version was requested (non-resumable).
    /// </summary>
    InvalidApiVersion = 4012,

    /// <summary>
    /// Invalid Gateway intents were requested (non-resumable).
    /// </summary>
    InvalidIntents = 4013,

    /// <summary>
    /// A disallowed privileged Gateway intent was requested (non-resumable).
    /// </summary>
    DisallowedIntents = 4014
}
