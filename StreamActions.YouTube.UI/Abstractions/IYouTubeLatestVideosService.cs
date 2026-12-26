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

using StreamActions.YouTube.Api.LatestVideos;

namespace StreamActions.YouTube.UI.Abstractions;

/// <summary>
/// Filter parameters for querying a channel's latest YouTube videos or Shorts via <see cref="IYouTubeLatestVideosService"/>.
/// </summary>
/// <param name="FilterType">The content format filter (<see cref="YouTubeVideoFilterType.All"/>, <see cref="YouTubeVideoFilterType.Video"/>, or <see cref="YouTubeVideoFilterType.Short"/>).</param>
/// <param name="MaxResults">Maximum number of matching videos to return.</param>
/// <param name="ExcludeLive">Whether active or upcoming live broadcasts should be excluded.</param>
/// <param name="TitleQuery">Optional case-insensitive title substring filter.</param>
/// <param name="Tag">Optional case-insensitive tag filter.</param>
/// <param name="ChannelId">Optional explicit YouTube channel ID override.</param>
public sealed record YouTubeLatestVideosQuery(
    YouTubeVideoFilterType FilterType = YouTubeVideoFilterType.All,
    int MaxResults = 5,
    bool ExcludeLive = true,
    string? TitleQuery = null,
    string? Tag = null,
    string? ChannelId = null);

/// <summary>
/// Provides cached, quota-efficient retrieval of a YouTube channel's latest videos and Shorts without calling <c>search.list</c>.
/// </summary>
public interface IYouTubeLatestVideosService
{
    /// <summary>
    /// Retrieves the latest videos or Shorts matching <paramref name="query"/> for <paramref name="workspaceId"/>.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="query">Optional filter and result limit parameters.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="YouTubeLatestVideosResult"/> containing matching videos and resolved uploads playlist ID.</returns>
    ValueTask<YouTubeLatestVideosResult> GetLatestAsync(
        Guid workspaceId,
        YouTubeLatestVideosQuery? query = null,
        CancellationToken cancellationToken = default);
}
