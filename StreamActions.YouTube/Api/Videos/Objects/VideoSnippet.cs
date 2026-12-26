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

namespace StreamActions.YouTube.Api.Videos.Objects;

/// <summary>
/// Contains basic descriptive metadata for a YouTube video.
/// </summary>
public sealed record VideoSnippet
{
    /// <summary>
    /// The YouTube video category ID.
    /// </summary>
    [JsonPropertyName("categoryId")]
    public string? CategoryId { get; init; }

    /// <summary>
    /// The ID of the channel that uploaded the video.
    /// </summary>
    [JsonPropertyName("channelId")]
    public string? ChannelId { get; init; }

    /// <summary>
    /// The display title of the channel that uploaded the video.
    /// </summary>
    [JsonPropertyName("channelTitle")]
    public string? ChannelTitle { get; init; }

    /// <summary>
    /// The language of the video's default audio track.
    /// </summary>
    [JsonPropertyName("defaultAudioLanguage")]
    public string? DefaultAudioLanguage { get; init; }

    /// <summary>
    /// The language of the text in the video's snippet.
    /// </summary>
    [JsonPropertyName("defaultLanguage")]
    public string? DefaultLanguage { get; init; }

    /// <summary>
    /// The video's description.
    /// </summary>
    [JsonPropertyName("description")]
    public string? Description { get; init; }

    /// <summary>
    /// Indicates whether the video is an active or upcoming live broadcast.
    /// </summary>
    [JsonPropertyName("liveBroadcastContent")]
    public LiveBroadcastContentTypes? LiveBroadcastContent { get; init; }

    /// <summary>
    /// The UTC date and time that the video was published.
    /// </summary>
    [JsonPropertyName("publishedAt")]
    public DateTime? PublishedAt { get; init; }

    /// <summary>
    /// Keyword tags associated with the video.
    /// </summary>
    [JsonPropertyName("tags")]
    public IReadOnlyList<string>? Tags { get; init; }

    /// <summary>
    /// A map of thumbnail images for the video.
    /// </summary>
    [JsonPropertyName("thumbnails")]
    public YouTubeThumbnails? Thumbnails { get; init; }

    /// <summary>
    /// The video's title.
    /// </summary>
    [JsonPropertyName("title")]
    public string? Title { get; init; }
}
