/*
 * This file is part of StreamActions.
 * Copyright © 2019-2027 StreamActions Team (streamactions.github.io)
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

using StreamActions.Abstractions.Platforms;
using StreamActions.Integrations.Common;

namespace StreamActions.Integrations.UI.Services.Social;

/// <summary>
/// Shared base implementation exposing sanitized pending social items from <see cref="ISocialPollerService"/>
/// through <see cref="IPlatformContentFeedProvider"/> for Discord channel routing.
/// </summary>
/// <remarks>
/// <para>
/// Initializes a new instance of the <see cref="SocialContentFeedProviderBase"/> class.
/// </para>
/// </remarks>
/// <param name="platformId">The canonical lowercase social platform identifier.</param>
/// <param name="pollerService">The shared social polling service buffering sanitized pending items.</param>
public abstract class SocialContentFeedProviderBase(
    string platformId,
    ISocialPollerService pollerService) : IPlatformContentFeedProvider
{

    /// <summary>
    /// Backing social poller service.
    /// </summary>
    private readonly ISocialPollerService _pollerService = pollerService ?? throw new ArgumentNullException(nameof(pollerService));

    /// <inheritdoc/>
    public string PlatformId { get; } = SocialPlatformSettings.NormalizePlatformId(platformId);

    /// <inheritdoc/>
    public async ValueTask<IReadOnlyList<PlatformContentFeedItem>> GetLatestItemsAsync(
        Guid workspaceId,
        int maxResults = 5,
        CancellationToken cancellationToken = default)
    {
        if (workspaceId == Guid.Empty || maxResults <= 0)
        {
            return [];
        }

        IReadOnlyList<SocialPendingFeedItem> pending = await this._pollerService
            .GetPendingFeedItemsAsync(workspaceId, this.PlatformId, maxResults, cancellationToken)
            .ConfigureAwait(false);
        if (pending.Count == 0)
        {
            return [];
        }

        List<PlatformContentFeedItem> items = new(pending.Count);
        foreach (SocialPendingFeedItem entry in pending)
        {
            items.Add(new PlatformContentFeedItem(
                PlatformId: entry.PlatformId,
                ContentId: entry.ItemId,
                Title: SocialTextSanitizer.SanitizeForDiscord(entry.Title),
                Url: entry.Url,
                PublishedAtUtc: entry.PublishedAtUtc,
                ThumbnailUrl: entry.ThumbnailUrl,
                AuthorName: entry.AuthorName is null ? null : SocialTextSanitizer.SanitizeForDiscord(entry.AuthorName),
                ContentType: entry.ContentType));
        }

        return items;
    }
}

/// <summary>
/// <see cref="IPlatformContentFeedProvider"/> exposing sanitized Mastodon <c>posts</c>, <c>mentions</c>, and <c>reposts</c>.
/// </summary>
/// <remarks>
/// <para>
/// Initializes a new instance of the <see cref="MastodonContentFeedProvider"/> class.
/// </para>
/// </remarks>
/// <param name="pollerService">The shared social polling service.</param>
public sealed class MastodonContentFeedProvider(ISocialPollerService pollerService)
    : SocialContentFeedProviderBase(IntegrationProviderIds.Mastodon, pollerService);

/// <summary>
/// <see cref="IPlatformContentFeedProvider"/> exposing sanitized Bluesky <c>posts</c>, <c>mentions</c>, and <c>reposts</c>.
/// </summary>
/// <remarks>
/// <para>
/// Initializes a new instance of the <see cref="BlueskyContentFeedProvider"/> class.
/// </para>
/// </remarks>
/// <param name="pollerService">The shared social polling service.</param>
public sealed class BlueskyContentFeedProvider(ISocialPollerService pollerService)
    : SocialContentFeedProviderBase(IntegrationProviderIds.Bluesky, pollerService);

/// <summary>
/// <see cref="IPlatformContentFeedProvider"/> exposing sanitized Threads <c>posts</c> and <c>mentions</c>.
/// </summary>
/// <remarks>
/// <para>
/// Initializes a new instance of the <see cref="ThreadsContentFeedProvider"/> class.
/// </para>
/// </remarks>
/// <param name="pollerService">The shared social polling service.</param>
public sealed class ThreadsContentFeedProvider(ISocialPollerService pollerService)
    : SocialContentFeedProviderBase(IntegrationProviderIds.Threads, pollerService);
