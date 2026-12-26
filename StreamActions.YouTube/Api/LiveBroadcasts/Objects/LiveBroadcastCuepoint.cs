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

using StreamActions.YouTube.Api.Common;
using System.Text.Json.Serialization;

namespace StreamActions.YouTube.Api.LiveBroadcasts.Objects;

/// <summary>
/// Represents the response returned by <c>liveBroadcasts.cuepoint</c>.
/// </summary>
public sealed record LiveBroadcastCuepoint : YouTubeApiResponse
{
    /// <summary>
    /// The cuepoint type inserted into the stream (typically <c>cueTypeAd</c>).
    /// </summary>
    [JsonPropertyName("cueType")]
    public string? CueType { get; init; }

    /// <summary>
    /// The duration of the cuepoint in seconds.
    /// </summary>
    [JsonPropertyName("durationSecs")]
    public long? DurationSeconds { get; init; }

    /// <summary>
    /// The parsed <see cref="TimeSpan"/> corresponding to <see cref="DurationSeconds"/>.
    /// </summary>
    [JsonIgnore]
    public TimeSpan? Duration => this.DurationSeconds.HasValue ? TimeSpan.FromSeconds(this.DurationSeconds.Value) : null;

    /// <summary>
    /// The ETag of the cuepoint response.
    /// </summary>
    [JsonPropertyName("etag")]
    public string? ETag { get; init; }

    /// <summary>
    /// The unique cuepoint identifier.
    /// </summary>
    [JsonPropertyName("id")]
    public string? Id { get; init; }

    /// <summary>
    /// The stream offset time in milliseconds at which the cuepoint was inserted.
    /// </summary>
    [JsonPropertyName("insertionOffsetTimeMs")]
    public long? InsertionOffsetTimeMs { get; init; }

    /// <summary>
    /// The wall-clock UTC time in milliseconds at which the cuepoint was inserted.
    /// </summary>
    [JsonPropertyName("walltimeMs")]
    public long? WalltimeMs { get; init; }
}
