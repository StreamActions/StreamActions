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

namespace StreamActions.YouTube.Api.PlaylistItems.Objects;

/// <summary>
/// Contains video-specific details for a YouTube playlist item.
/// </summary>
public sealed record PlaylistItemContentDetails
{
    /// <summary>
    /// Optional user-provided note on the playlist item.
    /// </summary>
    [JsonPropertyName("note")]
    public string? Note { get; init; }

    /// <summary>
    /// The unique YouTube video ID of the item.
    /// </summary>
    [JsonPropertyName("videoId")]
    public string? VideoId { get; init; }

    /// <summary>
    /// The UTC date and time when the referenced video was published.
    /// </summary>
    [JsonPropertyName("videoPublishedAt")]
    public DateTime? VideoPublishedAt { get; init; }
}
