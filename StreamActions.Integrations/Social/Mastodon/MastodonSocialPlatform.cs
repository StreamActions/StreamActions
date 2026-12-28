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
using System.Net;

namespace StreamActions.Integrations.Social.Mastodon;

/// <summary>
/// <see cref="ISocialPlatform"/> implementation for Mastodon supporting posts, mentions, quotes (with graceful degradation),
/// reposts, visibility-safe filtering, edit-retrigger suppression, and idempotent status publishing.
/// </summary>
[DocParser("Mastodon Client API Intro", 297, "https://docs.joinmastodon.org/client/intro/", "mastodon/MastodonParser")]
[DocParser("Mastodon OAuth Scopes", 297, "https://docs.joinmastodon.org/api/oauth-scopes/", "mastodon/MastodonParser")]
[DocParser("Mastodon API Methods", 297, "https://docs.joinmastodon.org/methods/", "mastodon/MastodonParser")]
public sealed class MastodonSocialPlatform : ISocialPlatform
{
    /// <summary>
    /// Supported polling feed categories for Mastodon.
    /// </summary>
    private static readonly IReadOnlySet<SocialPollType> _supportedPollTypes =
        new HashSet<SocialPollType>
        {
            SocialPollType.Posts,
            SocialPollType.Mentions,
            SocialPollType.Reposts
        };

    /// <summary>
    /// Underlying REST API client targeting the configured Mastodon instance.
    /// </summary>
    private readonly MastodonClient _client;

    /// <summary>
    /// Platform configuration options supplied by the host.
    /// </summary>
    private readonly MastodonPlatformOptions _options;

    /// <summary>
    /// Synchronization lock guarding <see cref="_seenPostIds"/>.
    /// </summary>
    private readonly Lock _seenLock = new();

    /// <summary>
    /// Tracks already-observed authored status identifiers to prevent edited posts from re-triggering.
    /// </summary>
    private readonly HashSet<string> _seenPostIds = new(StringComparer.Ordinal);

    /// <summary>
    /// Cached maximum character limit resolved from <see cref="MastodonPlatformOptions.MaxCharacters"/> or <c>/api/v2/instance</c>.
    /// </summary>
    private int _resolvedMaxCharacters;

    /// <summary>
    /// Indicates whether the target instance accepts the <c>quote</c> notification type (1 = supported, 0 = unsupported).
    /// </summary>
    private int _quoteNotificationsSupported;

    /// <summary>
    /// Initializes a new instance of the <see cref="MastodonSocialPlatform"/> class.
    /// </summary>
    /// <param name="client">The <see cref="MastodonClient"/> configured for the target instance.</param>
    /// <param name="options">Account and instance configuration options.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="client"/> or <paramref name="options"/> is <see langword="null"/>.</exception>
    public MastodonSocialPlatform(MastodonClient client, MastodonPlatformOptions options)
    {
        ArgumentNullException.ThrowIfNull(client);
        ArgumentNullException.ThrowIfNull(options);

        this._client = client;
        this._options = options;
        this._resolvedMaxCharacters = options.MaxCharacters is > 0 ? options.MaxCharacters.Value : 0;
        this._quoteNotificationsSupported = options.QuoteNotificationsSupported == false ? 0 : 1;
    }

    /// <inheritdoc />
    public string Id => IntegrationProviderIds.Mastodon;

    /// <inheritdoc />
    public string DisplayName => "Mastodon";

    /// <inheritdoc />
    public bool IsConfigured =>
        this._options.InstanceUri is not null
        && !string.IsNullOrWhiteSpace(this._options.AccessToken)
        && !string.IsNullOrWhiteSpace(this._options.AccountId);

    /// <inheritdoc />
    public string? AccountName => string.IsNullOrWhiteSpace(this._options.AccountHandle) ? null : this._options.AccountHandle.Trim();

    /// <inheritdoc />
    public Uri? ProfileUrl
    {
        get
        {
            if (string.IsNullOrWhiteSpace(this._options.AccountHandle))
            {
                return null;
            }

            string username = this._options.AccountHandle.Trim().TrimStart('@');
            int atIndex = username.IndexOf('@', StringComparison.Ordinal);
            if (atIndex > 0)
            {
                username = username[..atIndex];
            }

            return new Uri(this._client.InstanceUri, $"@{Uri.EscapeDataString(username)}");
        }
    }

    /// <inheritdoc />
    public IReadOnlySet<SocialPollType> SupportedPollTypes => _supportedPollTypes;

    /// <inheritdoc />
    public bool SupportsRepostRewards => true;

    /// <summary>
    /// Gets the latest rate-limit snapshot observed by the underlying <see cref="MastodonClient"/>.
    /// </summary>
    public MastodonRateLimitInfo? LastRateLimit => this._client.LastRateLimit;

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
                ErrorMessage = "Mastodon platform is not configured."
            };
        }

        try
        {
            return pollType switch
            {
                SocialPollType.Posts => await this.FetchPostsAsync(cursor, cancellationToken).ConfigureAwait(false),
                SocialPollType.Mentions => await this.FetchMentionsAsync(cursor, cancellationToken).ConfigureAwait(false),
                SocialPollType.Reposts => await this.FetchRepostsAsync(cursor, cancellationToken).ConfigureAwait(false),
                _ => new SocialFetchResult
                {
                    Succeeded = false,
                    Items = [],
                    ErrorMessage = $"Unsupported Mastodon poll type: {pollType}."
                }
            };
        }
        catch (HttpRequestException ex)
        {
            return new SocialFetchResult
            {
                Succeeded = false,
                Items = [],
                ErrorMessage = $"Mastodon request failed ({ex.StatusCode?.ToString() ?? "network error"})."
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
                ErrorMessage = "Mastodon platform is not configured."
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
            int maxCharacters = await this.ResolveMaxCharactersAsync(cancellationToken).ConfigureAwait(false);
            string composed = ComposePostText(text, linkCard);
            MastodonApiResponse<MastodonStatus> response = await this._client.CreateStatusAsync(
                this._options.AccessToken!,
                new MastodonCreateStatusRequest
                {
                    Status = composed,
                    Visibility = string.IsNullOrWhiteSpace(this._options.DefaultVisibility) ? "public" : this._options.DefaultVisibility.Trim()
                },
                maxCharacters,
                cancellationToken).ConfigureAwait(false);

            return new SocialPostResult
            {
                Succeeded = true,
                PostId = response.Data.Id,
                PostUrl = response.Data.Url ?? response.Data.Uri
            };
        }
        catch (HttpRequestException ex)
        {
            return new SocialPostResult
            {
                Succeeded = false,
                ErrorMessage = $"Mastodon publish failed ({ex.StatusCode?.ToString() ?? "network error"})."
            };
        }
    }

    /// <inheritdoc />
    public async Task<string?> ResolveAccountIdAsync(
        string handle,
        CancellationToken cancellationToken = default)
    {
        if (!this.IsConfigured || string.IsNullOrWhiteSpace(handle))
        {
            return null;
        }

        try
        {
            MastodonApiResponse<MastodonAccount?> response = await this._client
                .LookupAccountAsync(this._options.AccessToken!, handle, cancellationToken)
                .ConfigureAwait(false);

            return response.Data?.Id;
        }
        catch (HttpRequestException)
        {
            return null;
        }
    }

    /// <summary>
    /// Fetches authored original statuses, strictly rejecting private/direct visibility and edited re-triggers.
    /// </summary>
    /// <param name="cursor">Optional <c>min_id</c> cursor.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The normalized <see cref="SocialFetchResult"/>.</returns>
    private async Task<SocialFetchResult> FetchPostsAsync(string? cursor, CancellationToken cancellationToken)
    {
        MastodonApiResponse<IReadOnlyList<MastodonStatus>> response = await this._client.GetAccountStatusesAsync(
            this._options.AccessToken!,
            this._options.AccountId!,
            minId: cursor,
            limit: 20,
            cancellationToken: cancellationToken).ConfigureAwait(false);

        List<SocialItem> items = [];
        string? nextCursor = cursor;

        foreach (MastodonStatus status in response.Data)
        {
            if (!string.IsNullOrWhiteSpace(status.Id))
            {
                nextCursor = PickHigherCursor(nextCursor, status.Id);
            }

            if (status.Reblog is not null || !string.IsNullOrWhiteSpace(status.InReplyToId))
            {
                continue;
            }

            if (!MastodonClient.IsPublicOrUnlisted(status.Visibility))
            {
                continue;
            }

            if (!string.IsNullOrWhiteSpace(status.Id))
            {
                bool skipEdited;
                lock (this._seenLock)
                {
                    bool alreadySeen = this._seenPostIds.Contains(status.Id);
                    skipEdited = alreadySeen && status.EditedAt is not null;
                    _ = this._seenPostIds.Add(status.Id);
                }

                if (skipEdited)
                {
                    continue;
                }
            }

            items.Add(MapStatusToSocialItem(status, SocialItemType.Post));
        }

        return new SocialFetchResult
        {
            Succeeded = true,
            Items = items,
            NextCursor = nextCursor
        };
    }

    /// <summary>
    /// Fetches mention and quote notifications, gracefully falling back to <c>mention</c> only
    /// if an older Mastodon instance rejects <c>quote</c> with <c>400</c> or <c>422</c>.
    /// </summary>
    /// <param name="cursor">Optional <c>min_id</c> cursor.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The normalized <see cref="SocialFetchResult"/>.</returns>
    private async Task<SocialFetchResult> FetchMentionsAsync(string? cursor, CancellationToken cancellationToken)
    {
        bool tryQuote = Volatile.Read(ref this._quoteNotificationsSupported) == 1;
        MastodonApiResponse<IReadOnlyList<MastodonNotification>> response;

        if (tryQuote)
        {
            try
            {
                response = await this._client.GetNotificationsAsync(
                    this._options.AccessToken!,
                    ["mention", "quote"],
                    minId: cursor,
                    limit: 20,
                    cancellationToken: cancellationToken).ConfigureAwait(false);
            }
            catch (HttpRequestException ex) when (ex.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.UnprocessableEntity)
            {
                Volatile.Write(ref this._quoteNotificationsSupported, 0);
                response = await this._client.GetNotificationsAsync(
                    this._options.AccessToken!,
                    ["mention"],
                    minId: cursor,
                    limit: 20,
                    cancellationToken: cancellationToken).ConfigureAwait(false);
            }
        }
        else
        {
            response = await this._client.GetNotificationsAsync(
                this._options.AccessToken!,
                ["mention"],
                minId: cursor,
                limit: 20,
                cancellationToken: cancellationToken).ConfigureAwait(false);
        }

        return MapNotifications(response.Data, cursor);
    }

    /// <summary>
    /// Fetches reblog notifications while filtering out non-public statuses.
    /// </summary>
    /// <param name="cursor">Optional <c>min_id</c> cursor.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The normalized <see cref="SocialFetchResult"/>.</returns>
    private async Task<SocialFetchResult> FetchRepostsAsync(string? cursor, CancellationToken cancellationToken)
    {
        MastodonApiResponse<IReadOnlyList<MastodonNotification>> response = await this._client.GetNotificationsAsync(
            this._options.AccessToken!,
            ["reblog"],
            minId: cursor,
            limit: 20,
            cancellationToken: cancellationToken).ConfigureAwait(false);

        return MapNotifications(response.Data, cursor);
    }

    /// <summary>
    /// Maps Mastodon notifications to <see cref="SocialItem"/> objects, rejecting any notification whose status is not public or unlisted.
    /// </summary>
    /// <param name="notifications">The raw notification records returned by Mastodon.</param>
    /// <param name="existingCursor">The previous cursor value.</param>
    /// <returns>A normalized <see cref="SocialFetchResult"/>.</returns>
    private static SocialFetchResult MapNotifications(IReadOnlyList<MastodonNotification> notifications, string? existingCursor)
    {
        List<SocialItem> items = [];
        string? nextCursor = existingCursor;

        foreach (MastodonNotification notification in notifications)
        {
            if (!string.IsNullOrWhiteSpace(notification.Id))
            {
                nextCursor = PickHigherCursor(nextCursor, notification.Id);
            }

            if (notification.Status is null || !MastodonClient.IsPublicOrUnlisted(notification.Status.Visibility))
            {
                continue;
            }

            SocialItemType itemType = notification.Type?.ToUpperInvariant() switch
            {
                "REBLOG" => SocialItemType.Repost,
                "QUOTE" => SocialItemType.Quote,
                _ => SocialItemType.Mention
            };

            MastodonAccount? actor = notification.Account ?? notification.Status.Account;
            List<Uri> mediaUrls = ExtractMediaUrls(notification.Status);

            items.Add(new SocialItem
            {
                Id = notification.Id ?? notification.Status.Id,
                ProviderId = IntegrationProviderIds.Mastodon,
                ItemType = itemType,
                AuthorId = actor?.Id,
                AuthorHandle = actor?.Acct ?? actor?.Username,
                AuthorDisplayName = actor?.DisplayName,
                Text = MastodonClient.StripHtml(notification.Status.Content),
                Url = notification.Status.Url ?? notification.Status.Uri,
                PublishedAt = notification.CreatedAt ?? notification.Status.CreatedAt,
                ParentItemId = itemType == SocialItemType.Repost ? notification.Status.Id : notification.Status.InReplyToId,
                MediaUrls = mediaUrls.Count > 0 ? mediaUrls : null
            });
        }

        return new SocialFetchResult
        {
            Succeeded = true,
            Items = items,
            NextCursor = nextCursor
        };
    }

    /// <summary>
    /// Maps a Mastodon status record into a normalized <see cref="SocialItem"/>.
    /// </summary>
    /// <param name="status">The status record.</param>
    /// <param name="itemType">The normalized social item classification.</param>
    /// <returns>The mapped <see cref="SocialItem"/>.</returns>
    private static SocialItem MapStatusToSocialItem(MastodonStatus status, SocialItemType itemType)
    {
        List<Uri> mediaUrls = ExtractMediaUrls(status);
        return new SocialItem
        {
            Id = status.Id,
            ProviderId = IntegrationProviderIds.Mastodon,
            ItemType = itemType,
            AuthorId = status.Account?.Id,
            AuthorHandle = status.Account?.Acct ?? status.Account?.Username,
            AuthorDisplayName = status.Account?.DisplayName,
            Text = MastodonClient.StripHtml(status.Content),
            Url = status.Url ?? status.Uri,
            PublishedAt = status.CreatedAt,
            ParentItemId = status.InReplyToId,
            MediaUrls = mediaUrls.Count > 0 ? mediaUrls : null
        };
    }

    /// <summary>
    /// Extracts valid media URIs from a status record.
    /// </summary>
    /// <param name="status">The status record to inspect.</param>
    /// <returns>A list of non-null media URIs.</returns>
    private static List<Uri> ExtractMediaUrls(MastodonStatus status)
    {
        List<Uri> urls = [];
        if (status.MediaAttachments is null)
        {
            return urls;
        }

        foreach (MastodonMediaAttachment attachment in status.MediaAttachments)
        {
            if (attachment.Url is not null)
            {
                urls.Add(attachment.Url);
            }
            else if (attachment.PreviewUrl is not null)
            {
                urls.Add(attachment.PreviewUrl);
            }
        }

        return urls;
    }

    /// <summary>
    /// Resolves and caches the instance maximum character limit, falling back to <see cref="MastodonClient.DefaultMaxCharacters"/>.
    /// </summary>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The resolved maximum character count.</returns>
    private async Task<int> ResolveMaxCharactersAsync(CancellationToken cancellationToken)
    {
        int cached = Volatile.Read(ref this._resolvedMaxCharacters);
        if (cached > 0)
        {
            return cached;
        }

        try
        {
            MastodonApiResponse<MastodonInstanceInfo> info = await this._client.GetInstanceInfoAsync(cancellationToken).ConfigureAwait(false);
            int? max = info.Data.Configuration?.Statuses?.MaxCharacters;
            int resolved = max is > 0 ? max.Value : MastodonClient.DefaultMaxCharacters;
            Volatile.Write(ref this._resolvedMaxCharacters, resolved);
            return resolved;
        }
        catch (HttpRequestException)
        {
            return MastodonClient.DefaultMaxCharacters;
        }
    }

    /// <summary>
    /// Composes outgoing status text by appending the optional link card URL when not already present.
    /// </summary>
    /// <param name="text">The primary post text.</param>
    /// <param name="linkCard">Optional link preview metadata.</param>
    /// <returns>The composed status body string.</returns>
    private static string ComposePostText(string text, SocialLinkCard? linkCard)
    {
        string trimmed = text?.Trim() ?? string.Empty;
        if (linkCard?.Url is null)
        {
            return trimmed;
        }

        string urlText = linkCard.Url.ToString();
        return trimmed.Contains(urlText, StringComparison.OrdinalIgnoreCase)
            ? trimmed
            : string.IsNullOrEmpty(trimmed) ? urlText : $"{trimmed} {urlText}";
    }

    /// <summary>
    /// Selects the higher Mastodon snowflake-style ID cursor using numeric comparison when possible.
    /// </summary>
    /// <param name="current">The current cursor value.</param>
    /// <param name="candidate">The candidate ID value.</param>
    /// <returns>The newer cursor identifier.</returns>
    private static string PickHigherCursor(string? current, string candidate) =>
        string.IsNullOrWhiteSpace(current)
            ? candidate
            : ulong.TryParse(current, NumberStyles.Integer, CultureInfo.InvariantCulture, out ulong currentNum)
            && ulong.TryParse(candidate, NumberStyles.Integer, CultureInfo.InvariantCulture, out ulong candidateNum)
            ? candidateNum > currentNum ? candidate : current
            : string.CompareOrdinal(candidate, current) > 0 ? candidate : current;
}
