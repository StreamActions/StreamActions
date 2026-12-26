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

using StreamActions.YouTube.Api.Channels;
using StreamActions.YouTube.Api.Common;
using StreamActions.YouTube.Api.PlaylistItems;
using StreamActions.YouTube.Api.Videos;
using StreamActions.YouTube.Api.Videos.Objects;

namespace StreamActions.YouTube.Api.LatestVideos;

/// <summary>
/// Retrieves a channel's latest videos or Shorts without calling the expensive <c>search.list</c> endpoint (100 units), using <c>channels.list</c> (cached), <c>playlistItems.list</c>, and batched <c>videos.list</c> calls (1 unit each).
/// </summary>
public static class YouTubeLatestVideosClient
{
    #region Private Constants

    /// <summary>
    /// Default Shorts maximum duration threshold (3 minutes).
    /// </summary>
    private static readonly TimeSpan _defaultShortMaxDuration = TimeSpan.FromMinutes(3);

    #endregion Private Constants

    #region Public Methods

    /// <summary>
    /// Retrieves the latest videos or Shorts for a YouTube channel using only <c>channels.list</c> (when <see cref="YouTubeLatestVideosOptions.UploadsPlaylistId"/> is not cached), <c>playlistItems.list</c>, and batched <c>videos.list</c>.
    /// </summary>
    /// <param name="session">The <see cref="YouTubeSession"/> authorizing the requests.</param>
    /// <param name="channelId">The YouTube channel ID.</param>
    /// <param name="options">Optional filtering, pagination, and cached uploads playlist settings.</param>
    /// <returns>A <see cref="YouTubeLatestVideosResult"/> containing matching videos and the resolved uploads playlist ID.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="session"/> is <see langword="null"/>, or <paramref name="channelId"/> is <see langword="null"/> or whitespace.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><see cref="YouTubeLatestVideosOptions.MaxResults"/> or <see cref="YouTubeLatestVideosOptions.MaxPages"/> is less than 1.</exception>
    /// <exception cref="InvalidOperationException">Required authentication credentials are missing from <paramref name="session"/>.</exception>
    /// <remarks>
    /// <para>
    /// Typical quota cost: 2 units when <see cref="YouTubeLatestVideosOptions.UploadsPlaylistId"/> is cached (<c>playlistItems.list</c> + <c>videos.list</c>), or 3 units when uncached (<c>channels.list</c> + <c>playlistItems.list</c> + <c>videos.list</c>). Never invokes <c>search.list</c>.
    /// </para>
    /// </remarks>
    public static async Task<YouTubeLatestVideosResult> GetLatestAsync(
        YouTubeSession session,
        string channelId,
        YouTubeLatestVideosOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(session);

        if (string.IsNullOrWhiteSpace(channelId))
        {
            throw new ArgumentNullException(nameof(channelId));
        }

        int maxResults = options?.MaxResults ?? 10;
        if (maxResults < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(options), maxResults, "MaxResults must be at least 1.");
        }

        int maxPages = options?.MaxPages ?? 5;
        if (maxPages < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(options), maxPages, "MaxPages must be at least 1.");
        }

        session.RequireApiKeyOrUserToken();

        string? uploadsPlaylistId = options?.UploadsPlaylistId;
        if (string.IsNullOrWhiteSpace(uploadsPlaylistId))
        {
            YouTubeListResponse<Channel>? channelResponse = await Channel.GetAsync(
                session,
                ids: [channelId],
                part: "contentDetails").ConfigureAwait(false);

            uploadsPlaylistId = channelResponse?.Items is { Count: > 0 } channels
                ? channels[0].ContentDetails?.RelatedPlaylists?.Uploads
                : null;
            if (string.IsNullOrWhiteSpace(uploadsPlaylistId))
            {
                return new YouTubeLatestVideosResult
                {
                    UploadsPlaylistId = null,
                    Videos = []
                };
            }
        }

        YouTubeVideoFilterType filterType = options?.FilterType ?? YouTubeVideoFilterType.All;
        bool excludeLive = options?.ExcludeLive ?? false;
        string? titleQuery = options?.TitleQuery;
        string? tag = options?.Tag;
        TimeSpan shortMaxDuration = options?.ShortMaxDuration ?? _defaultShortMaxDuration;

        bool hasFilter = filterType != YouTubeVideoFilterType.All
            || excludeLive
            || !string.IsNullOrWhiteSpace(titleQuery)
            || !string.IsNullOrWhiteSpace(tag);

        int pageSize = hasFilter ? Math.Min(50, Math.Max(maxResults * 2, 25)) : Math.Min(50, maxResults);

        List<Video> collected = [];
        string? pageToken = null;

        for (int page = 0; page < maxPages && collected.Count < maxResults; page++)
        {
            session.CancellationToken.ThrowIfCancellationRequested();

            YouTubeListResponse<PlaylistItem>? playlistResponse = await PlaylistItem.GetAsync(
                session,
                playlistId: uploadsPlaylistId,
                part: "contentDetails",
                maxResults: pageSize,
                pageToken: pageToken).ConfigureAwait(false);

            if (playlistResponse?.Items is null || playlistResponse.Items.Count == 0)
            {
                break;
            }

            List<string> videoIds = [];
            foreach (PlaylistItem item in playlistResponse.Items)
            {
                string? videoId = item.ContentDetails?.VideoId ?? item.Snippet?.ResourceId?.VideoId;
                if (!string.IsNullOrWhiteSpace(videoId))
                {
                    videoIds.Add(videoId);
                }
            }

            if (videoIds.Count > 0)
            {
                YouTubeListResponse<Video>? videosResponse = await Video.GetAsync(
                    session,
                    ids: videoIds,
                    part: "snippet,contentDetails,liveStreamingDetails,statistics,status").ConfigureAwait(false);

                if (videosResponse?.Items is not null)
                {
                    foreach (Video video in videosResponse.Items)
                    {
                        if (MatchesFilter(video, filterType, excludeLive, titleQuery, tag, shortMaxDuration))
                        {
                            collected.Add(video);
                            if (collected.Count >= maxResults)
                            {
                                break;
                            }
                        }
                    }
                }
            }

            pageToken = playlistResponse.NextPageToken;
            if (string.IsNullOrWhiteSpace(pageToken))
            {
                break;
            }
        }

        return new YouTubeLatestVideosResult
        {
            UploadsPlaylistId = uploadsPlaylistId,
            Videos = collected
        };
    }

    #endregion Public Methods

    #region Private Methods

    /// <summary>
    /// Evaluates whether <paramref name="video"/> satisfies the active filter criteria.
    /// </summary>
    /// <param name="video">The candidate <see cref="Video"/>.</param>
    /// <param name="filterType">The requested video format filter.</param>
    /// <param name="excludeLive">Whether active or upcoming live broadcasts should be excluded.</param>
    /// <param name="titleQuery">Optional case-insensitive title substring.</param>
    /// <param name="tag">Optional case-insensitive tag match.</param>
    /// <param name="shortMaxDuration">Maximum duration threshold for Shorts.</param>
    /// <returns><see langword="true"/> if <paramref name="video"/> matches all criteria; otherwise, <see langword="false"/>.</returns>
    private static bool MatchesFilter(
        Video video,
        YouTubeVideoFilterType filterType,
        bool excludeLive,
        string? titleQuery,
        string? tag,
        TimeSpan shortMaxDuration)
    {
        bool isActiveOrUpcomingLive = video.Snippet?.LiveBroadcastContent is LiveBroadcastContentTypes.Live or LiveBroadcastContentTypes.Upcoming
            || (video.LiveStreamingDetails is not null && !video.LiveStreamingDetails.ActualEndTime.HasValue);

        if (excludeLive && isActiveOrUpcomingLive)
        {
            return false;
        }

        TimeSpan? duration = video.ContentDetails?.Duration;
        if (filterType == YouTubeVideoFilterType.Short)
        {
            if (isActiveOrUpcomingLive || !duration.HasValue || duration.Value <= TimeSpan.Zero || duration.Value > shortMaxDuration)
            {
                return false;
            }
        }
        else if (filterType == YouTubeVideoFilterType.Video)
        {
            if (duration.HasValue && duration.Value > TimeSpan.Zero && duration.Value <= shortMaxDuration)
            {
                return false;
            }
        }

        if (!string.IsNullOrWhiteSpace(titleQuery))
        {
            string? title = video.Snippet?.Title;
            if (string.IsNullOrWhiteSpace(title) || !title.Contains(titleQuery, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
        }

        if (!string.IsNullOrWhiteSpace(tag))
        {
            IReadOnlyList<string>? tags = video.Snippet?.Tags;
            if (tags is null || !tags.Contains(tag, StringComparer.OrdinalIgnoreCase))
            {
                return false;
            }
        }

        return true;
    }

    #endregion Private Methods
}
