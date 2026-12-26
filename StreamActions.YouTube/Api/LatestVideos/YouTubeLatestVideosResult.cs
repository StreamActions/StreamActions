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

using StreamActions.YouTube.Api.Videos;

namespace StreamActions.YouTube.Api.LatestVideos;

/// <summary>
/// Represents the result of a quota-efficient <see cref="YouTubeLatestVideosClient.GetLatestAsync"/> query.
/// </summary>
public sealed record YouTubeLatestVideosResult
{
    /// <summary>
    /// The resolved uploads playlist ID for the channel, suitable for caching across subsequent queries.
    /// </summary>
    public string? UploadsPlaylistId { get; init; }

    /// <summary>
    /// The matching latest videos ordered from newest to oldest as returned by the uploads playlist.
    /// </summary>
    public IReadOnlyList<Video>? Videos { get; init; }
}
