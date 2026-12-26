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

namespace StreamActions.YouTube.Api.LatestVideos;

/// <summary>
/// Configures filtering, result limits, and playlist caching for <see cref="YouTubeLatestVideosClient.GetLatestAsync"/>.
/// </summary>
public sealed record YouTubeLatestVideosOptions
{
    /// <summary>
    /// Whether to exclude active or upcoming live broadcasts from the results. Defaults to <see langword="false"/> when <see langword="null"/>.
    /// </summary>
    public bool? ExcludeLive { get; init; }

    /// <summary>
    /// The video type filter (<see cref="YouTubeVideoFilterType.All"/>, <see cref="YouTubeVideoFilterType.Video"/>, or <see cref="YouTubeVideoFilterType.Short"/>). Defaults to <see cref="YouTubeVideoFilterType.All"/>.
    /// </summary>
    public YouTubeVideoFilterType? FilterType { get; init; }

    /// <summary>
    /// Maximum number of playlist pages to inspect before stopping when filtering. Defaults to <c>5</c>.
    /// </summary>
    public int? MaxPages { get; init; }

    /// <summary>
    /// Maximum number of matching videos to return. Defaults to <c>10</c>.
    /// </summary>
    public int? MaxResults { get; init; }

    /// <summary>
    /// Maximum duration treated as a YouTube Short when <see cref="FilterType"/> is <see cref="YouTubeVideoFilterType.Short"/> or <see cref="YouTubeVideoFilterType.Video"/>. Defaults to 3 minutes (<c>180</c> seconds).
    /// </summary>
    public TimeSpan? ShortMaxDuration { get; init; }

    /// <summary>
    /// Optional case-insensitive tag filter matched against <see cref="Videos.Objects.VideoSnippet.Tags"/>.
    /// </summary>
    public string? Tag { get; init; }

    /// <summary>
    /// Optional case-insensitive substring matched against <see cref="Videos.Objects.VideoSnippet.Title"/>.
    /// </summary>
    public string? TitleQuery { get; init; }

    /// <summary>
    /// Optional cached uploads playlist ID for the target channel; when provided, skips the initial <c>channels.list</c> call.
    /// </summary>
    public string? UploadsPlaylistId { get; init; }
}
