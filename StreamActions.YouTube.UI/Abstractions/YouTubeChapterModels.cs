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

namespace StreamActions.YouTube.UI.Abstractions;

/// <summary>
/// Represents a single VOD chapter timestamp marker recorded during a YouTube Live broadcast.
/// </summary>
/// <param name="Id">The unique marker identifier.</param>
/// <param name="Offset">The elapsed offset from broadcast <c>actualStartTime</c>.</param>
/// <param name="FormattedTimestamp">The <c>HH:mm:ss</c> formatted offset string.</param>
/// <param name="Label">The chapter title or marker description.</param>
/// <param name="Source">The origin of the marker (for example, <c>command</c>, <c>action</c>, <c>category</c>, or <c>manual</c>).</param>
/// <param name="RecordedAtUtc">The UTC timestamp when the marker was recorded.</param>
public sealed record YouTubeChapterMarker(
    Guid Id,
    TimeSpan Offset,
    string FormattedTimestamp,
    string Label,
    string Source,
    DateTimeOffset RecordedAtUtc);

/// <summary>
/// Represents the outcome of auto-appending formatted VOD chapters to a YouTube video description at stream end.
/// </summary>
/// <param name="Attempted">Whether auto-append was attempted.</param>
/// <param name="Succeeded">Whether <c>videos.update</c> succeeded.</param>
/// <param name="VideoId">The target YouTube video identifier, if known.</param>
/// <param name="Message">Optional status or failure message.</param>
public sealed record YouTubeChapterAutoAppendResult(
    bool Attempted,
    bool Succeeded,
    string? VideoId = null,
    string? Message = null);

/// <summary>
/// Tracks elapsed VOD chapter timestamp markers for live YouTube broadcasts and optionally updates video descriptions on stream end.
/// </summary>
public interface IYouTubeChapterTracker
{
    /// <summary>
    /// Initializes or resets chapter tracking for a newly started live broadcast.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="broadcastId">The active broadcast/video identifier, if known.</param>
    /// <param name="actualStartTimeUtc">The UTC timestamp when the broadcast actually started.</param>
    /// <param name="initialCategory">Optional initial category or game label.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous initialization operation.</returns>
    ValueTask OnStreamStartedAsync(
        Guid workspaceId,
        string? broadcastId,
        DateTimeOffset actualStartTimeUtc,
        string? initialCategory = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Records a timestamped chapter marker at the current broadcast elapsed time or an explicit offset.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="label">The chapter marker description.</param>
    /// <param name="source">The marker source (<c>command</c>, <c>action</c>, <c>category</c>, or <c>manual</c>).</param>
    /// <param name="explicitOffset">Optional explicit offset overriding elapsed clock computation.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The created <see cref="YouTubeChapterMarker"/>.</returns>
    ValueTask<YouTubeChapterMarker> RecordMarkerAsync(
        Guid workspaceId,
        string label,
        string source = "manual",
        TimeSpan? explicitOffset = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Records a chapter marker when the live broadcast's game or category changes.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="categoryLabel">The new category or game label.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous update operation.</returns>
    ValueTask OnCategoryChangedAsync(
        Guid workspaceId,
        string categoryLabel,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Finalizes chapter tracking on stream end and idempotently appends formatted chapters to the video description when enabled.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="videoId">The YouTube broadcast/video identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="YouTubeChapterAutoAppendResult"/> describing the auto-append outcome.</returns>
    ValueTask<YouTubeChapterAutoAppendResult> OnStreamEndedAsync(
        Guid workspaceId,
        string? videoId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Retrieves the ordered list of recorded chapter markers for <paramref name="workspaceId"/>.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>An ordered read-only list of <see cref="YouTubeChapterMarker"/> entries.</returns>
    ValueTask<IReadOnlyList<YouTubeChapterMarker>> GetMarkersAsync(
        Guid workspaceId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Formats all recorded chapter markers into a YouTube-compatible multi-line <c>HH:mm:ss Label</c> block.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The formatted chapter block string, or empty if no markers are recorded.</returns>
    ValueTask<string> FormatChaptersBlockAsync(
        Guid workspaceId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Retrieves whether automatic chapter description appending on stream end is enabled for <paramref name="workspaceId"/>.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns><see langword="true"/> if auto-append is enabled; otherwise, <see langword="false"/>.</returns>
    ValueTask<bool> GetAutoAppendEnabledAsync(
        Guid workspaceId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Persists whether automatic chapter description appending on stream end is enabled for <paramref name="workspaceId"/>.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="enabled"><see langword="true"/> to enable auto-append; <see langword="false"/> to disable it.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous write operation.</returns>
    ValueTask SetAutoAppendEnabledAsync(
        Guid workspaceId,
        bool enabled,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Clears all recorded chapter markers for <paramref name="workspaceId"/>.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous clear operation.</returns>
    ValueTask ClearMarkersAsync(
        Guid workspaceId,
        CancellationToken cancellationToken = default);
}
