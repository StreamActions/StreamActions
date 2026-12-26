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

using StreamActions.Common.Json.Serialization;
using System.Text.Json.Serialization;

namespace StreamActions.YouTube.Api.LiveChatMessages.Objects;

/// <summary>
/// Indicates the lifecycle status of a YouTube live chat poll.
/// </summary>
[JsonConverter(typeof(JsonCustomEnumConverter<LiveChatPollStatuses>))]
public enum LiveChatPollStatuses
{
    /// <summary>
    /// Unknown poll status.
    /// </summary>
    Unknown,

    /// <summary>
    /// The poll is currently open for voting.
    /// </summary>
    [JsonCustomEnum("active")]
    Active,

    /// <summary>
    /// The poll has ended and is closed to new votes.
    /// </summary>
    [JsonCustomEnum("closed")]
    Closed
}
