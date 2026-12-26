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

namespace StreamActions.YouTube.Api.Videos.Objects;

/// <summary>
/// Contains engagement and view statistics for a YouTube video.
/// </summary>
public sealed record VideoStatistics
{
    /// <summary>
    /// The number of comments posted on the video.
    /// </summary>
    [JsonPropertyName("commentCount")]
    public ulong? CommentCount { get; init; }

    /// <summary>
    /// The number of users who favorited the video (deprecated by YouTube; typically <c>0</c>).
    /// </summary>
    [JsonPropertyName("favoriteCount")]
    public ulong? FavoriteCount { get; init; }

    /// <summary>
    /// The number of users who liked the video.
    /// </summary>
    [JsonPropertyName("likeCount")]
    public ulong? LikeCount { get; init; }

    /// <summary>
    /// The number of times the video has been viewed.
    /// </summary>
    [JsonPropertyName("viewCount")]
    public ulong? ViewCount { get; init; }
}
