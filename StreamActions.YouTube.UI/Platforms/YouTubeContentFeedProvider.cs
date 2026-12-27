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

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using StreamActions.Abstractions.Platforms;
using StreamActions.Common.Exceptions;
using StreamActions.YouTube.Api.LatestVideos;
using StreamActions.YouTube.Api.Videos;
using StreamActions.YouTube.Exceptions;
using StreamActions.YouTube.UI.Abstractions;
using System.Diagnostics.CodeAnalysis;

namespace StreamActions.YouTube.UI.Platforms;

/// <summary>
/// <see cref="IPlatformContentFeedProvider"/> implementation exposing recent YouTube uploads and Shorts via <see cref="IYouTubeLatestVideosService"/>.
/// </summary>
public sealed partial class YouTubeContentFeedProvider : IPlatformContentFeedProvider
{
    /// <summary>
    /// Canonical lowercase platform identifier for YouTube.
    /// </summary>
    private const string _youTubePlatformId = "youtube";

    /// <summary>
    /// Service retrieving quota-efficient latest videos and Shorts.
    /// </summary>
    private readonly IYouTubeLatestVideosService _latestVideosService;

    /// <summary>
    /// Logger for diagnostic content feed errors.
    /// </summary>
    private readonly ILogger<YouTubeContentFeedProvider> _logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="YouTubeContentFeedProvider"/> class.
    /// </summary>
    /// <param name="latestVideosService">The YouTube latest videos service.</param>
    /// <param name="logger">Optional logger instance.</param>
    public YouTubeContentFeedProvider(
        IYouTubeLatestVideosService latestVideosService,
        ILogger<YouTubeContentFeedProvider>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(latestVideosService);

        this._latestVideosService = latestVideosService;
        this._logger = logger ?? NullLogger<YouTubeContentFeedProvider>.Instance;
    }

    /// <inheritdoc/>
    public string PlatformId => _youTubePlatformId;

    /// <inheritdoc/>
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Unconfigured or failing YouTube feed lookups degrade gracefully to an empty feed.")]
    public async ValueTask<IReadOnlyList<PlatformContentFeedItem>> GetLatestItemsAsync(
        Guid workspaceId,
        int maxResults = 5,
        CancellationToken cancellationToken = default)
    {
        if (workspaceId == Guid.Empty || maxResults <= 0)
        {
            return [];
        }

        try
        {
            int fetchCount = Math.Clamp(maxResults, 1, 50);
            YouTubeLatestVideosResult result = await this._latestVideosService
                .GetLatestAsync(
                    workspaceId,
                    new YouTubeLatestVideosQuery(
                        FilterType: YouTubeVideoFilterType.All,
                        MaxResults: fetchCount,
                        ExcludeLive: true),
                    cancellationToken)
                .ConfigureAwait(false);

            if (result.Videos is not { Count: > 0 })
            {
                return [];
            }

            List<PlatformContentFeedItem> items = new(Math.Min(fetchCount, result.Videos.Count));
            foreach (Video video in result.Videos)
            {
                if (string.IsNullOrWhiteSpace(video.Id))
                {
                    continue;
                }

                string videoId = video.Id.Trim();
                Uri url = new($"https://www.youtube.com/watch?v={Uri.EscapeDataString(videoId)}", UriKind.Absolute);
                DateTimeOffset? publishedAt = video.Snippet?.PublishedAt is DateTime dt
                    ? ToUtcDateTimeOffset(dt)
                    : null;
                Uri? thumbnailUrl = video.Snippet?.Thumbnails?.High?.Url
                    ?? video.Snippet?.Thumbnails?.Medium?.Url
                    ?? video.Snippet?.Thumbnails?.Default?.Url;

                items.Add(new PlatformContentFeedItem(
                    _youTubePlatformId,
                    videoId,
                    video.Snippet?.Title?.Trim() ?? string.Empty,
                    url,
                    publishedAt,
                    thumbnailUrl,
                    string.IsNullOrWhiteSpace(video.Snippet?.ChannelTitle) ? null : video.Snippet.ChannelTitle.Trim(),
                    ContentType: "video"));

                if (items.Count >= fetchCount)
                {
                    break;
                }
            }

            return items;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (ex is HttpRequestException or InvalidOperationException or YouTubeScopeMissingException or TokenTypeException)
        {
            LogFeedLookupFailed(this._logger, workspaceId, ex);
            return [];
        }
    }

    /// <summary>
    /// Converts a <see cref="DateTime"/> to a UTC <see cref="DateTimeOffset"/> independent of the local timezone.
    /// </summary>
    /// <param name="dt">The input <see cref="DateTime"/> value.</param>
    /// <returns>The corresponding UTC <see cref="DateTimeOffset"/>.</returns>
    private static DateTimeOffset ToUtcDateTimeOffset(DateTime dt) =>
        dt.Kind == DateTimeKind.Utc
            ? new DateTimeOffset(dt, TimeSpan.Zero)
            : dt.Kind == DateTimeKind.Local
                ? new DateTimeOffset(dt.ToUniversalTime(), TimeSpan.Zero)
                : new DateTimeOffset(DateTime.SpecifyKind(dt, DateTimeKind.Utc), TimeSpan.Zero);

    /// <summary>
    /// Logs a warning when retrieving latest YouTube videos fails.
    /// </summary>
    /// <param name="logger">The logger instance.</param>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="exception">The exception encountered.</param>
    [LoggerMessage(Level = LogLevel.Warning, Message = "Failed to fetch YouTube content feed for workspace {WorkspaceId}.")]
    private static partial void LogFeedLookupFailed(ILogger logger, Guid workspaceId, Exception exception);
}
