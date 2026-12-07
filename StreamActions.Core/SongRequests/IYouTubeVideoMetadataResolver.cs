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

namespace StreamActions.Core.SongRequests;

/// <summary>
/// Resolves YouTube video metadata (duration, view/like counts, embeddability, live status, and age rating)
/// from YouTube URLs, video identifiers, or search queries.
/// </summary>
public interface IYouTubeVideoMetadataResolver
{
    /// <summary>
    /// Resolves metadata for a YouTube URL, 11-character video ID, or search query within <paramref name="workspaceId"/>.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier (used when resolving workspace-scoped API key secrets).</param>
    /// <param name="inputOrQuery">The YouTube URL, 11-character video ID, or text search query.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="YouTubeMetadataResolutionResult"/> describing the lookup outcome.</returns>
    ValueTask<YouTubeMetadataResolutionResult> ResolveAsync(
        Guid workspaceId,
        string inputOrQuery,
        CancellationToken cancellationToken = default);
}
