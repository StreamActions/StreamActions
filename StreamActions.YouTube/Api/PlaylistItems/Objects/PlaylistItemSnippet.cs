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

namespace StreamActions.YouTube.Api.PlaylistItems.Objects;

/// <summary>
/// Contains basic metadata for a YouTube playlist item.
/// </summary>
public sealed record PlaylistItemSnippet
{
    /// <summary>
    /// The ID of the channel that added the item to the playlist.
    /// </summary>
    [JsonPropertyName("channelId")]
    public string? ChannelId { get; init; }

    /// <summary>
    /// The title of the channel that added the item to the playlist.
    /// </summary>
    [JsonPropertyName("channelTitle")]
    public string? ChannelTitle { get; init; }

    /// <summary>
    /// The item's description.
    /// </summary>
    [JsonPropertyName("description")]
    public string? Description { get; init; }

    /// <summary>
    /// The ID of the playlist containing this item.
    /// </summary>
    [JsonPropertyName("playlistId")]
    public string? PlaylistId { get; init; }

    /// <summary>
    /// The zero-based position of the item within the playlist.
    /// </summary>
    [JsonPropertyName("position")]
    public int? Position { get; init; }

    /// <summary>
    /// The UTC date and time when the item was added to the playlist.
    /// </summary>
    [JsonPropertyName("publishedAt")]
    public DateTime? PublishedAt { get; init; }

    /// <summary>
    /// Details identifying the underlying YouTube resource referenced by the playlist item.
    /// </summary>
    [JsonPropertyName("resourceId")]
    public PlaylistItemResourceId? ResourceId { get; init; }

    /// <summary>
    /// A map of thumbnail images for the playlist item.
    /// </summary>
    [JsonPropertyName("thumbnails")]
    public YouTubeThumbnails? Thumbnails { get; init; }

    /// <summary>
    /// The playlist item's title.
    /// </summary>
    [JsonPropertyName("title")]
    public string? Title { get; init; }

    /// <summary>
    /// The ID of the channel that uploaded the referenced video.
    /// </summary>
    [JsonPropertyName("videoOwnerChannelId")]
    public string? VideoOwnerChannelId { get; init; }

    /// <summary>
    /// The title of the channel that uploaded the referenced video.
    /// </summary>
    [JsonPropertyName("videoOwnerChannelTitle")]
    public string? VideoOwnerChannelTitle { get; init; }
}
