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

using System.Diagnostics.CodeAnalysis;

namespace StreamActions.Scripting.Runtime;

/// <summary>
/// Filter options passed from ClearScript JavaScript to <see cref="IYouTubeScriptVideoProvider.GetLatestVideosAsync"/>.
/// </summary>
/// <param name="Type">Content type filter (for example, <c>"all"</c>, <c>"video"</c>, or <c>"short"</c>).</param>
/// <param name="MaxResults">Maximum number of videos to return.</param>
/// <param name="ExcludeLive">Whether active live broadcasts should be excluded.</param>
/// <param name="TitleQuery">Optional case-insensitive title search substring.</param>
/// <param name="Tag">Optional tag filter.</param>
/// <param name="ChannelId">Optional YouTube channel identifier filter.</param>
public sealed record YouTubeScriptLatestVideosRequest(
    string Type = "all",
    int MaxResults = 5,
    bool ExcludeLive = true,
    string? TitleQuery = null,
    string? Tag = null,
    string? ChannelId = null);

/// <summary>
/// Read-only projection of a YouTube video exposed to workspace ClearScript scripts via <c>youtube.getLatestVideos</c>.
/// </summary>
/// <param name="VideoId">The YouTube video identifier.</param>
/// <param name="Title">The video title.</param>
/// <param name="Description">The video description.</param>
/// <param name="Url">The canonical watch or Shorts URL.</param>
/// <param name="ChannelId">The publishing YouTube channel identifier.</param>
/// <param name="PublishedAtUtc">The UTC publication timestamp.</param>
/// <param name="DurationSeconds">The video duration in seconds.</param>
/// <param name="IsShort">Whether the video is a YouTube Short.</param>
/// <param name="IsLive">Whether the video is an active live stream.</param>
/// <param name="ViewCount">Optional view count.</param>
/// <param name="Tags">Read-only list of video tags.</param>
[SuppressMessage("Design", "CA1054:URI-like parameters should not be strings", Justification = "JavaScript bridge DTO projects a plain string URL for V8 consumption.")]
[SuppressMessage("Design", "CA1056:URI-like properties should not be strings", Justification = "JavaScript bridge DTO projects a plain string URL for V8 consumption.")]
public sealed record YouTubeScriptVideoItem(
    string VideoId,
    string Title,
    string Description,
    string Url,
    string ChannelId,
    DateTimeOffset PublishedAtUtc,
    int DurationSeconds,
    bool IsShort,
    bool IsLive,
    long? ViewCount,
    IReadOnlyList<string> Tags);

/// <summary>
/// Resolves recent YouTube videos for a workspace without coupling <c>StreamActions.Scripting</c> to <c>StreamActions.YouTube</c>.
/// </summary>
public interface IYouTubeScriptVideoProvider
{
    /// <summary>
    /// Retrieves the latest YouTube videos matching <paramref name="request"/> for <paramref name="workspaceId"/>.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="request">The filter and limit options.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A read-only list of matching <see cref="YouTubeScriptVideoItem"/> entries.</returns>
    ValueTask<IReadOnlyList<YouTubeScriptVideoItem>> GetLatestVideosAsync(
        Guid workspaceId,
        YouTubeScriptLatestVideosRequest request,
        CancellationToken cancellationToken = default);
}
