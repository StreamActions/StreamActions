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

using StreamActions.Common.Attributes;
using StreamActions.Integrations.Common;
using System.Globalization;
using System.Text.Json;

namespace StreamActions.Integrations.Social.Bluesky;

/// <summary>
/// <see cref="ISocialPlatform"/> implementation for Bluesky / AT Protocol supporting posts, mentions/replies/quotes,
/// reposts, read-only notification polling, tombstone handling, batched subject enrichment, rich-text UTF-8 facets,
/// and link-card publishing.
/// </summary>
[DocParser("ATProto OAuth Specification", 298, "https://atproto.com/specs/oauth", "bluesky/BlueskyParser")]
[DocParser("Bluesky API Docs", 298, "https://docs.bsky.app/", "bluesky/BlueskyParser")]
public sealed class BlueskySocialPlatform : ISocialPlatform
{
    /// <summary>
    /// Supported polling feed categories for Bluesky.
    /// </summary>
    private static readonly IReadOnlySet<SocialPollType> _supportedPollTypes =
        new HashSet<SocialPollType>
        {
            SocialPollType.Posts,
            SocialPollType.Mentions,
            SocialPollType.Reposts
        };

    /// <summary>
    /// Underlying ATProto XRPC client.
    /// </summary>
    private readonly BlueskyClient _client;

    /// <summary>
    /// Platform configuration options supplied by the host.
    /// </summary>
    private readonly BlueskyPlatformOptions _options;

    /// <summary>
    /// Synchronization lock guarding deduplication sets.
    /// </summary>
    private readonly Lock _dedupeLock = new();

    /// <summary>
    /// Tracks already-seen author feed posts keyed by <c>(uri, cid)</c>.
    /// </summary>
    private readonly HashSet<(string Uri, string Cid)> _seenPosts = [];

    /// <summary>
    /// Tracks already-seen notifications keyed by <c>(uri, reason, author.did)</c>.
    /// </summary>
    private readonly HashSet<(string Uri, string Reason, string AuthorDid)> _seenNotifications = [];

    /// <summary>
    /// Initializes a new instance of the <see cref="BlueskySocialPlatform"/> class.
    /// </summary>
    /// <param name="client">The <see cref="BlueskyClient"/> targeting the user's PDS.</param>
    /// <param name="options">Account and authentication options.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="client"/> or <paramref name="options"/> is <see langword="null"/>.</exception>
    public BlueskySocialPlatform(BlueskyClient client, BlueskyPlatformOptions options)
    {
        ArgumentNullException.ThrowIfNull(client);
        ArgumentNullException.ThrowIfNull(options);

        this._client = client;
        this._options = options;
    }

    /// <inheritdoc />
    public string Id => IntegrationProviderIds.Bluesky;

    /// <inheritdoc />
    public string DisplayName => "Bluesky";

    /// <inheritdoc />
    public bool IsConfigured =>
        this._options.ServiceUri is not null
        && !string.IsNullOrWhiteSpace(this._options.AccessToken)
        && !string.IsNullOrWhiteSpace(this._options.Did);

    /// <inheritdoc />
    public string? AccountName => string.IsNullOrWhiteSpace(this._options.Handle) ? null : this._options.Handle.Trim();

    /// <inheritdoc />
    public Uri? ProfileUrl
    {
        get
        {
            string? actor = !string.IsNullOrWhiteSpace(this._options.Handle)
                ? this._options.Handle.Trim().TrimStart('@')
                : this._options.Did?.Trim();

            return string.IsNullOrWhiteSpace(actor) ? null : new Uri($"https://bsky.app/profile/{Uri.EscapeDataString(actor)}");
        }
    }

    /// <inheritdoc />
    public IReadOnlySet<SocialPollType> SupportedPollTypes => _supportedPollTypes;

    /// <inheritdoc />
    public bool SupportsRepostRewards => true;

    /// <inheritdoc />
    public async Task<SocialFetchResult> FetchAsync(
        SocialPollType pollType,
        string? cursor = null,
        CancellationToken cancellationToken = default)
    {
        if (!this.IsConfigured)
        {
            return new SocialFetchResult
            {
                Succeeded = false,
                Items = [],
                ErrorMessage = "Bluesky platform is not configured."
            };
        }

        try
        {
            return pollType switch
            {
                SocialPollType.Posts => await this.FetchPostsAsync(cursor, cancellationToken).ConfigureAwait(false),
                SocialPollType.Mentions => await this.FetchNotificationsAsync(
                    ["mention", "reply", "quote"],
                    cursor,
                    cancellationToken).ConfigureAwait(false),
                SocialPollType.Reposts => await this.FetchNotificationsAsync(
                    ["repost"],
                    cursor,
                    cancellationToken).ConfigureAwait(false),
                _ => new SocialFetchResult
                {
                    Succeeded = false,
                    Items = [],
                    ErrorMessage = $"Unsupported Bluesky poll type: {pollType}."
                }
            };
        }
        catch (HttpRequestException ex)
        {
            return new SocialFetchResult
            {
                Succeeded = false,
                Items = [],
                ErrorMessage = $"Bluesky request failed ({ex.StatusCode?.ToString() ?? "network error"})."
            };
        }
    }

    /// <inheritdoc />
    public async Task<SocialPostResult> CreatePostAsync(
        string text,
        SocialLinkCard? linkCard = null,
        CancellationToken cancellationToken = default)
    {
        if (!this.IsConfigured)
        {
            return new SocialPostResult
            {
                Succeeded = false,
                ErrorMessage = "Bluesky platform is not configured."
            };
        }

        if (string.IsNullOrWhiteSpace(text) && linkCard?.Url is null)
        {
            return new SocialPostResult
            {
                Succeeded = false,
                ErrorMessage = "Post text or a link card URI is required."
            };
        }

        try
        {
            string truncated = BlueskyRichTextHelper.Truncate(text?.Trim() ?? string.Empty);
            IReadOnlyList<BlueskyRichTextFacet> facets = await BlueskyRichTextHelper
                .BuildFacetsAsync(truncated, this.ResolveAccountIdAsync, cancellationToken: cancellationToken)
                .ConfigureAwait(false);

            BlueskyExternalEmbed? embed = linkCard?.Url is not null
                ? new BlueskyExternalEmbed
                {
                    Type = "app.bsky.embed.external",
                    External = new BlueskyExternalEmbedContent
                    {
                        Uri = linkCard.Url,
                        Title = linkCard.Title ?? string.Empty,
                        Description = linkCard.Description ?? string.Empty
                    }
                }
                : null;

            BlueskyPostRecord record = new()
            {
                Type = "app.bsky.feed.post",
                Text = truncated,
                CreatedAt = DateTimeOffset.UtcNow,
                Facets = facets.Count > 0 ? facets : null,
                Embed = embed,
                Langs = this._options.Langs is { Count: > 0 } ? this._options.Langs : null
            };

            BlueskyCreateRecordResponse created = await this._client.CreatePostRecordAsync(
                this._options.AccessToken!,
                this._options.Did!,
                record,
                useDpop: this._options.UseDpop == true,
                cancellationToken: cancellationToken).ConfigureAwait(false);

            return new SocialPostResult
            {
                Succeeded = true,
                PostId = created.Uri,
                PostUrl = BlueskyClient.ConvertAtUriToWebUrl(created.Uri, this._options.Handle ?? this._options.Did)
            };
        }
        catch (HttpRequestException ex)
        {
            return new SocialPostResult
            {
                Succeeded = false,
                ErrorMessage = $"Bluesky publish failed ({ex.StatusCode?.ToString() ?? "network error"})."
            };
        }
    }

    /// <inheritdoc />
    public async Task<string?> ResolveAccountIdAsync(
        string handle,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(handle))
        {
            return null;
        }

        try
        {
            return await this._client.ResolveHandleAsync(handle, cancellationToken).ConfigureAwait(false);
        }
        catch (HttpRequestException)
        {
            return null;
        }
    }

    /// <summary>
    /// Fetches original author posts, skipping reposts/pins and tombstones, and deduplicating by <c>(uri, cid)</c>.
    /// </summary>
    /// <param name="cursor">Optional pagination cursor.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The normalized <see cref="SocialFetchResult"/>.</returns>
    private async Task<SocialFetchResult> FetchPostsAsync(string? cursor, CancellationToken cancellationToken)
    {
        BlueskyAuthorFeedResponse feed = await this._client.GetAuthorFeedAsync(
            this._options.AccessToken!,
            this._options.Did!,
            filter: "posts_no_replies",
            limit: 20,
            cursor: cursor,
            useDpop: this._options.UseDpop == true,
            cancellationToken: cancellationToken).ConfigureAwait(false);

        List<SocialItem> items = [];
        if (feed.Feed is not null)
        {
            foreach (BlueskyFeedViewPost entry in feed.Feed)
            {
                if (entry.Reason is not null || BlueskyClient.IsTombstonePost(entry.Post))
                {
                    continue;
                }

                BlueskyPostView post = entry.Post!;
                string uri = post.Uri!;
                string cid = post.Cid ?? string.Empty;

                bool isNew;
                lock (this._dedupeLock)
                {
                    isNew = this._seenPosts.Add((uri, cid));
                }

                if (!isNew)
                {
                    continue;
                }

                (string? text, DateTimeOffset? createdAt) = ExtractRecordTextAndTimestamp(post.Record);
                items.Add(new SocialItem
                {
                    Id = uri,
                    ProviderId = IntegrationProviderIds.Bluesky,
                    ItemType = SocialItemType.Post,
                    AuthorId = post.Author?.Did,
                    AuthorHandle = post.Author?.Handle,
                    AuthorDisplayName = post.Author?.DisplayName,
                    Text = text,
                    Url = BlueskyClient.ConvertAtUriToWebUrl(uri, post.Author?.Handle ?? post.Author?.Did),
                    PublishedAt = createdAt ?? post.IndexedAt
                });
            }
        }

        return new SocialFetchResult
        {
            Succeeded = true,
            Items = items,
            NextCursor = feed.Cursor
        };
    }

    /// <summary>
    /// Polls notifications without marking them read, excluding own DID, deduplicating by
    /// <c>(uri, reason, author.did)</c>, and batch-fetching up to 25 subject posts per call.
    /// </summary>
    /// <param name="reasons">The notification reasons to request.</param>
    /// <param name="cursor">Optional pagination cursor.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The normalized <see cref="SocialFetchResult"/>.</returns>
    private async Task<SocialFetchResult> FetchNotificationsAsync(
        IReadOnlyList<string> reasons,
        string? cursor,
        CancellationToken cancellationToken)
    {
        bool useDpop = this._options.UseDpop == true;
        BlueskyNotificationsResponse response = await this._client.ListNotificationsAsync(
            this._options.AccessToken!,
            reasons,
            limit: 50,
            cursor: cursor,
            useDpop: useDpop,
            cancellationToken: cancellationToken).ConfigureAwait(false);

        List<BlueskyNotification> filtered = [];
        List<string> subjectUris = [];

        if (response.Notifications is not null)
        {
            foreach (BlueskyNotification notification in response.Notifications)
            {
                if (string.IsNullOrWhiteSpace(notification.Uri) || string.IsNullOrWhiteSpace(notification.Reason))
                {
                    continue;
                }

                string authorDid = notification.Author?.Did ?? string.Empty;
                if (string.Equals(authorDid, this._options.Did, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                bool isNew;
                lock (this._dedupeLock)
                {
                    isNew = this._seenNotifications.Add((notification.Uri, notification.Reason, authorDid));
                }

                if (!isNew)
                {
                    continue;
                }

                filtered.Add(notification);
                if (!string.IsNullOrWhiteSpace(notification.ReasonSubject)
                    && notification.ReasonSubject.StartsWith("at://", StringComparison.OrdinalIgnoreCase))
                {
                    subjectUris.Add(notification.ReasonSubject);
                }
            }
        }

        Dictionary<string, BlueskyPostView> subjectPosts = await this.TryBatchFetchPostsAsync(subjectUris, useDpop, cancellationToken).ConfigureAwait(false);
        List<SocialItem> items = [];

        foreach (BlueskyNotification notification in filtered)
        {
            SocialItemType itemType = notification.Reason!.ToUpperInvariant() switch
            {
                "REPOST" => SocialItemType.Repost,
                "REPLY" => SocialItemType.Reply,
                "QUOTE" => SocialItemType.Quote,
                _ => SocialItemType.Mention
            };

            BlueskyPostView? subjectPost = !string.IsNullOrWhiteSpace(notification.ReasonSubject)
                && subjectPosts.TryGetValue(notification.ReasonSubject, out BlueskyPostView? found)
                ? found
                : null;

            (string? text, DateTimeOffset? createdAt) = itemType == SocialItemType.Repost && subjectPost is not null
                ? ExtractRecordTextAndTimestamp(subjectPost.Record)
                : ExtractRecordTextAndTimestamp(notification.Record);

            string? urlTargetUri = itemType == SocialItemType.Repost && subjectPost?.Uri is not null
                ? subjectPost.Uri
                : notification.Uri;
            string? urlActor = itemType == SocialItemType.Repost && subjectPost?.Author is not null
                ? subjectPost.Author.Handle ?? subjectPost.Author.Did
                : notification.Author?.Handle ?? notification.Author?.Did;

            items.Add(new SocialItem
            {
                Id = itemType == SocialItemType.Repost
                    ? $"{notification.Uri}|{notification.Reason}|{notification.Author?.Did}"
                    : notification.Uri,
                ProviderId = IntegrationProviderIds.Bluesky,
                ItemType = itemType,
                AuthorId = notification.Author?.Did,
                AuthorHandle = notification.Author?.Handle,
                AuthorDisplayName = notification.Author?.DisplayName,
                Text = text,
                Url = BlueskyClient.ConvertAtUriToWebUrl(urlTargetUri, urlActor),
                PublishedAt = createdAt ?? notification.IndexedAt,
                ParentItemId = notification.ReasonSubject
            });
        }

        return new SocialFetchResult
        {
            Succeeded = true,
            Items = items,
            NextCursor = response.Cursor
        };
    }

    /// <summary>
    /// Batch-fetches referenced subject posts (chunked at 25 URIs per call) and indexes them by ATProto URI.
    /// </summary>
    /// <param name="subjectUris">The ATProto subject post URIs.</param>
    /// <param name="useDpop">Whether to use DPoP auth.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A lookup dictionary mapping URI to hydrated <see cref="BlueskyPostView"/>.</returns>
    private async Task<Dictionary<string, BlueskyPostView>> TryBatchFetchPostsAsync(
        List<string> subjectUris,
        bool useDpop,
        CancellationToken cancellationToken)
    {
        Dictionary<string, BlueskyPostView> map = new(StringComparer.Ordinal);
        if (subjectUris.Count == 0)
        {
            return map;
        }

        try
        {
            IReadOnlyList<BlueskyPostView> posts = await this._client
                .GetPostsAsync(this._options.AccessToken!, subjectUris, useDpop, cancellationToken)
                .ConfigureAwait(false);

            foreach (BlueskyPostView post in posts)
            {
                if (!string.IsNullOrWhiteSpace(post.Uri))
                {
                    map[post.Uri] = post;
                }
            }
        }
        catch (HttpRequestException)
        {
            return map;
        }

        return map;
    }

    /// <summary>
    /// Extracts <c>text</c> and <c>createdAt</c> from a raw ATProto record JSON element without failing on unknown schemas.
    /// </summary>
    /// <param name="record">The optional record JSON element.</param>
    /// <returns>A tuple containing extracted text and UTC timestamp, when present.</returns>
    private static (string? Text, DateTimeOffset? CreatedAt) ExtractRecordTextAndTimestamp(JsonElement? record)
    {
        if (record is null || record.Value.ValueKind != JsonValueKind.Object)
        {
            return (null, null);
        }

        string? text = null;
        DateTimeOffset? createdAt = null;

        if (record.Value.TryGetProperty("text", out JsonElement textElement) && textElement.ValueKind == JsonValueKind.String)
        {
            text = textElement.GetString();
        }

        if (record.Value.TryGetProperty("createdAt", out JsonElement createdElement)
            && createdElement.ValueKind == JsonValueKind.String
            && DateTimeOffset.TryParse(
                createdElement.GetString(),
                CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
                out DateTimeOffset parsed))
        {
            createdAt = parsed;
        }

        return (text, createdAt);
    }
}
