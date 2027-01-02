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

using System.Text.Json.Serialization;

namespace StreamActions.Discord.Gateway;

/// <summary>
/// Represents the <c>HELLO</c> (opcode 10) data payload containing the Gateway heartbeat interval.
/// </summary>
public sealed record DiscordGatewayHelloPayload
{
    #region Public Properties

    /// <summary>
    /// Gets the interval in milliseconds at which the client must send <c>HEARTBEAT</c> frames.
    /// </summary>
    [JsonPropertyName("heartbeat_interval")]
    public int? HeartbeatIntervalMilliseconds { get; init; }

    #endregion Public Properties
}
