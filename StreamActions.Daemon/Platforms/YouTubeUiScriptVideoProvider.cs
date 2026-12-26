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

using StreamActions.Scripting.Runtime;
using StreamActions.YouTube.Api.LatestVideos;
using StreamActions.YouTube.Api.Videos;
using StreamActions.YouTube.Api.Videos.Objects;
using StreamActions.YouTube.UI.Abstractions;

namespace StreamActions.Daemon.Platforms;

/// <summary>
/// Bridges <see cref="IYouTubeLatestVideosService"/> in <c>StreamActions.YouTube.UI</c> to <see cref="IYouTubeScriptVideoProvider"/> in <c>StreamActions.Scripting</c>.
/// </summary>
internal sealed class YouTubeUiScriptVideoProvider(IServiceScopeFactory scopeFactory) : IYouTubeScriptVideoProvider
{
    /// <summary>
    /// Scope factory used to resolve <see cref="IYouTubeLatestVideosService"/> instances.
    /// </summary>
    private readonly IServiceScopeFactory _scopeFactory = scopeFactory ?? throw new ArgumentNullException(nameof(scopeFactory));

    /// <inheritdoc/>
    public async ValueTask<IReadOnlyList<YouTubeScriptVideoItem>> GetLatestVideosAsync(
        Guid workspaceId,
        YouTubeScriptLatestVideosRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (workspaceId == Guid.Empty)
        {
            return [];
        }

        AsyncServiceScope scope = this._scopeFactory.CreateAsyncScope();
        await using (scope.ConfigureAwait(false))
        {
            IYouTubeLatestVideosService? latestVideosService = scope.ServiceProvider.GetService<IYouTubeLatestVideosService>();
            if (latestVideosService is null)
            {
                return [];
            }

            YouTubeVideoFilterType filterType = request.Type?.Trim().ToUpperInvariant() switch
            {
                "SHORT" or "SHORTS" => YouTubeVideoFilterType.Short,
                "VIDEO" or "VIDEOS" => YouTubeVideoFilterType.Video,
                _ => YouTubeVideoFilterType.All,
            };

            YouTubeLatestVideosResult result = await latestVideosService.GetLatestAsync(
                workspaceId,
                new YouTubeLatestVideosQuery(
                    FilterType: filterType,
                    MaxResults: Math.Clamp(request.MaxResults, 1, 50),
                    ExcludeLive: request.ExcludeLive,
                    TitleQuery: request.TitleQuery,
                    Tag: request.Tag,
                    ChannelId: request.ChannelId),
                cancellationToken).ConfigureAwait(false);

            if (result.Videos is null || result.Videos.Count == 0)
            {
                return [];
            }

            List<YouTubeScriptVideoItem> mapped = new(result.Videos.Count);
            foreach (Video video in result.Videos)
            {
                string videoId = video.Id ?? string.Empty;
                int durationSeconds = (int)Math.Max(0, video.ContentDetails?.Duration?.TotalSeconds ?? 0);
                bool isLive = video.Snippet?.LiveBroadcastContent is LiveBroadcastContentTypes.Live or LiveBroadcastContentTypes.Upcoming
                    || (video.LiveStreamingDetails is not null && !video.LiveStreamingDetails.ActualEndTime.HasValue);
                bool isShort = !isLive && durationSeconds > 0 && durationSeconds <= 180;
                string url = string.IsNullOrWhiteSpace(videoId)
                    ? string.Empty
                    : isShort
                        ? $"https://www.youtube.com/shorts/{videoId}"
                        : $"https://www.youtube.com/watch?v={videoId}";

                DateTimeOffset publishedAtUtc = video.Snippet?.PublishedAt.HasValue == true
                    ? video.Snippet.PublishedAt.Value.Kind == DateTimeKind.Local
                        ? new DateTimeOffset(video.Snippet.PublishedAt.Value.ToUniversalTime(), TimeSpan.Zero)
                        : new DateTimeOffset(DateTime.SpecifyKind(video.Snippet.PublishedAt.Value, DateTimeKind.Utc), TimeSpan.Zero)
                    : DateTimeOffset.MinValue;

                long? viewCount = video.Statistics?.ViewCount.HasValue == true
                    ? (long?)Math.Min(video.Statistics.ViewCount.Value, long.MaxValue)
                    : null;

                mapped.Add(new YouTubeScriptVideoItem(
                    VideoId: videoId,
                    Title: video.Snippet?.Title ?? string.Empty,
                    Description: video.Snippet?.Description ?? string.Empty,
                    Url: url,
                    ChannelId: video.Snippet?.ChannelId ?? string.Empty,
                    PublishedAtUtc: publishedAtUtc,
                    DurationSeconds: durationSeconds,
                    IsShort: isShort,
                    IsLive: isLive,
                    ViewCount: viewCount,
                    Tags: video.Snippet?.Tags ?? []));
            }

            return mapped;
        }
    }
}
