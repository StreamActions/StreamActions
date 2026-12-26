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

using System.Text.Json.Serialization;

namespace StreamActions.YouTube.Api.Channels.Objects;

/// <summary>
/// Contains aggregate statistics for a YouTube channel.
/// </summary>
public sealed record ChannelStatistics
{
    /// <summary>
    /// Whether the channel's subscriber count is publicly hidden.
    /// </summary>
    [JsonPropertyName("hiddenSubscriberCount")]
    public bool? HiddenSubscriberCount { get; init; }

    /// <summary>
    /// The rounded number of subscribers that the channel has.
    /// </summary>
    [JsonPropertyName("subscriberCount")]
    public ulong? SubscriberCount { get; init; }

    /// <summary>
    /// The number of public videos uploaded to the channel.
    /// </summary>
    [JsonPropertyName("videoCount")]
    public ulong? VideoCount { get; init; }

    /// <summary>
    /// The total number of times the channel has been viewed.
    /// </summary>
    [JsonPropertyName("viewCount")]
    public ulong? ViewCount { get; init; }
}
