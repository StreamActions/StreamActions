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

namespace StreamActions.YouTube.UI.Abstractions;

/// <summary>
/// Aggregated workspace summary rendered by the YouTube Live management page and dashboard status widget.
/// </summary>
/// <param name="IsConnected">Whether a YouTube broadcaster credential is connected for the workspace.</param>
/// <param name="Broadcast">The current live broadcast and polling state, if available.</param>
/// <param name="Quota">The daily YouTube Data API v3 quota snapshot for the workspace's OAuth client ID.</param>
/// <param name="Chapters">The recorded VOD chapter markers for the active or latest broadcast.</param>
/// <param name="FormattedChapters">The formatted <c>HH:mm:ss</c> chapter block ready to copy.</param>
/// <param name="AutoAppendChaptersOnStreamEnd">Whether chapters are automatically appended to the video description on stream end.</param>
/// <param name="LatestVideos">Recent long-form videos for preview.</param>
/// <param name="LatestShorts">Recent YouTube Shorts for preview.</param>
public sealed record YouTubeLiveWorkspaceSummary(
    bool IsConnected,
    YouTubeBroadcastState? Broadcast,
    YouTubeQuotaSnapshot Quota,
    IReadOnlyList<YouTubeChapterMarker> Chapters,
    string FormattedChapters,
    bool AutoAppendChaptersOnStreamEnd,
    IReadOnlyList<Video> LatestVideos,
    IReadOnlyList<Video> LatestShorts);

/// <summary>
/// Provides management operations for the YouTube Live Blazor page and dashboard widget.
/// </summary>
public interface IYouTubeLiveManagementService
{
    /// <summary>
    /// Loads the current YouTube Live status, quota, chapters, and latest videos/Shorts for <paramref name="workspaceId"/>.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="YouTubeLiveWorkspaceSummary"/> snapshot.</returns>
    ValueTask<YouTubeLiveWorkspaceSummary> GetSummaryAsync(Guid workspaceId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Triggers an immediate broadcast poll and returns the refreshed summary for <paramref name="workspaceId"/>.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The updated <see cref="YouTubeLiveWorkspaceSummary"/> snapshot.</returns>
    ValueTask<YouTubeLiveWorkspaceSummary> RefreshBroadcastAsync(Guid workspaceId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Records a manual VOD chapter marker for <paramref name="workspaceId"/>.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="label">The marker description.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The recorded <see cref="YouTubeChapterMarker"/>.</returns>
    ValueTask<YouTubeChapterMarker> AddChapterMarkerAsync(Guid workspaceId, string label, CancellationToken cancellationToken = default);

    /// <summary>
    /// Updates whether VOD chapters are automatically appended to the YouTube video description when a stream ends.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="enabled"><see langword="true"/> to enable auto-append; <see langword="false"/> to disable it.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous update operation.</returns>
    ValueTask SetAutoAppendChaptersAsync(Guid workspaceId, bool enabled, CancellationToken cancellationToken = default);

    /// <summary>
    /// Clears all recorded VOD chapter markers for <paramref name="workspaceId"/>.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous clear operation.</returns>
    ValueTask ClearChaptersAsync(Guid workspaceId, CancellationToken cancellationToken = default);
}
