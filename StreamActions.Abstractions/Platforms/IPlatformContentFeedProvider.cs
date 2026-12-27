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

namespace StreamActions.Abstractions.Platforms;

/// <summary>
/// Represents a recent content feed item (such as a video, Short, or clip) published on a platform channel.
/// </summary>
/// <param name="PlatformId">The source platform identifier.</param>
/// <param name="ContentId">The platform-specific content identifier.</param>
/// <param name="Title">The content title.</param>
/// <param name="Url">The public URL to the content item.</param>
/// <param name="PublishedAtUtc">Optional UTC timestamp when the item was published.</param>
/// <param name="ThumbnailUrl">Optional preview thumbnail URL.</param>
/// <param name="AuthorName">Optional channel or creator display name.</param>
/// <param name="ContentType">Optional normalized content classification (for example, <c>video</c> or <c>clip</c>).</param>
public sealed record PlatformContentFeedItem(
    string PlatformId,
    string ContentId,
    string Title,
    Uri Url,
    DateTimeOffset? PublishedAtUtc = null,
    Uri? ThumbnailUrl = null,
    string? AuthorName = null,
    string? ContentType = null);

/// <summary>
/// Provides recent published content items (videos, Shorts, or clips) for a platform workspace without coupling consumers to platform SDKs.
/// </summary>
public interface IPlatformContentFeedProvider
{
    /// <summary>
    /// Gets the normalized lowercase platform identifier handled by this provider.
    /// </summary>
    string PlatformId { get; }

    /// <summary>
    /// Retrieves up to <paramref name="maxResults"/> recent content items for the specified workspace.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="maxResults">Maximum number of items to return.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A read-only list of recent <see cref="PlatformContentFeedItem"/> entries, or an empty list when unavailable.</returns>
    ValueTask<IReadOnlyList<PlatformContentFeedItem>> GetLatestItemsAsync(
        Guid workspaceId,
        int maxResults = 5,
        CancellationToken cancellationToken = default);
}
