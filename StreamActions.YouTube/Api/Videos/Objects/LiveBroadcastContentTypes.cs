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

namespace StreamActions.YouTube.Api.Videos.Objects;

/// <summary>
/// Indicates whether a YouTube video is currently live, an upcoming broadcast, or standard on-demand content.
/// </summary>
[JsonConverter(typeof(JsonCustomEnumConverter<LiveBroadcastContentTypes>))]
public enum LiveBroadcastContentTypes
{
    /// <summary>
    /// Unknown or unrecognized broadcast content state.
    /// </summary>
    Unknown,

    /// <summary>
    /// The video is not an active or upcoming live broadcast.
    /// </summary>
    [JsonCustomEnum("none")]
    None,

    /// <summary>
    /// The video is an active live broadcast.
    /// </summary>
    [JsonCustomEnum("live")]
    Live,

    /// <summary>
    /// The video is a scheduled upcoming live broadcast.
    /// </summary>
    [JsonCustomEnum("upcoming")]
    Upcoming
}
