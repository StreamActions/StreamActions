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

namespace StreamActions.YouTube.Api.LiveStreams.Objects;

/// <summary>
/// Contains CDN ingestion format, frame rate, and resolution settings for a YouTube live stream.
/// </summary>
public sealed record LiveStreamCdn
{
    /// <summary>
    /// The expected frame rate of the ingested stream (for example, <c>60fps</c> or <c>variable</c>).
    /// </summary>
    [JsonPropertyName("frameRate")]
    public string? FrameRate { get; init; }

    /// <summary>
    /// Ingestion endpoint URLs and stream key details.
    /// </summary>
    [JsonPropertyName("ingestionInfo")]
    public LiveStreamIngestionInfo? IngestionInfo { get; init; }

    /// <summary>
    /// The ingestion transport protocol (<c>rtmp</c>, <c>dash</c>, <c>webrtc</c>, or <c>hls</c>).
    /// </summary>
    [JsonPropertyName("ingestionType")]
    public string? IngestionType { get; init; }

    /// <summary>
    /// The expected video resolution (for example, <c>1080p</c> or <c>variable</c>).
    /// </summary>
    [JsonPropertyName("resolution")]
    public string? Resolution { get; init; }
}
