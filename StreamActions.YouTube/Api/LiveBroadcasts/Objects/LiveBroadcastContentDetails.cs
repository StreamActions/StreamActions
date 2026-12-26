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

namespace StreamActions.YouTube.Api.LiveBroadcasts.Objects;

/// <summary>
/// Contains technical streaming, DVR, latency, and bound stream configuration for a YouTube live broadcast.
/// </summary>
public sealed record LiveBroadcastContentDetails
{
    /// <summary>
    /// The ID of the <c>liveStream</c> resource bound to this broadcast.
    /// </summary>
    [JsonPropertyName("boundStreamId")]
    public string? BoundStreamId { get; init; }

    /// <summary>
    /// The UTC timestamp when the stream was last bound to this broadcast.
    /// </summary>
    [JsonPropertyName("boundStreamLastUpdateTimeMs")]
    public DateTime? BoundStreamLastUpdateTimeMs { get; init; }

    /// <summary>
    /// Whether automatic start is enabled when the bound stream starts receiving video.
    /// </summary>
    [JsonPropertyName("enableAutoStart")]
    public bool? EnableAutoStart { get; init; }

    /// <summary>
    /// Whether automatic stop is enabled when the bound stream stops sending video.
    /// </summary>
    [JsonPropertyName("enableAutoStop")]
    public bool? EnableAutoStop { get; init; }

    /// <summary>
    /// Whether YouTube DVR (seek/rewind during live playback) is enabled.
    /// </summary>
    [JsonPropertyName("enableDvr")]
    public bool? EnableDvr { get; init; }

    /// <summary>
    /// Whether embedding of the live player is allowed.
    /// </summary>
    [JsonPropertyName("enableEmbed")]
    public bool? EnableEmbed { get; init; }

    /// <summary>
    /// The latency preference (<c>normal</c>, <c>low</c>, or <c>ultraLow</c>).
    /// </summary>
    [JsonPropertyName("latencyPreference")]
    public string? LatencyPreference { get; init; }

    /// <summary>
    /// Whether the broadcast should be archived as a video after it ends.
    /// </summary>
    [JsonPropertyName("recordFromStart")]
    public bool? RecordFromStart { get; init; }
}
