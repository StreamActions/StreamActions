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

namespace StreamActions.Integrations.Social.Threads;

/// <summary>
/// <see cref="ISocialPlatform"/> implementation for Meta Threads supporting posts (skipping <c>REPOST_FACADE</c>),
/// mentions, 2-step text/link publishing, token health evaluation (60-day refresh and 90-day private-profile re-auth),
/// and explicitly reporting <see cref="SupportsRepostRewards"/> as <see langword="false"/>.
/// </summary>
[DocParser("Meta Threads API", 299, "https://developers.facebook.com/docs/threads/", "threads/ThreadsParser")]
public sealed class ThreadsSocialPlatform : ISocialPlatform
{
    /// <summary>
    /// Supported polling feed categories for Threads (reposts are not supported for rewards).
    /// </summary>
    private static readonly IReadOnlySet<SocialPollType> _supportedPollTypes =
        new HashSet<SocialPollType>
        {
            SocialPollType.Posts,
            SocialPollType.Mentions
        };

    /// <summary>
    /// Underlying Threads Graph API client.
    /// </summary>
    private readonly ThreadsClient _client;

    /// <summary>
    /// Platform configuration options supplied by the host.
    /// </summary>
    private readonly ThreadsPlatformOptions _options;

    /// <summary>
    /// Initializes a new instance of the <see cref="ThreadsSocialPlatform"/> class.
    /// </summary>
    /// <param name="client">The <see cref="ThreadsClient"/> used for API requests.</param>
    /// <param name="options">Account, token expiration, and quota configuration options.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="client"/> or <paramref name="options"/> is <see langword="null"/>.</exception>
    public ThreadsSocialPlatform(ThreadsClient client, ThreadsPlatformOptions options)
    {
        ArgumentNullException.ThrowIfNull(client);
        ArgumentNullException.ThrowIfNull(options);

        this._client = client;
        this._options = options;
        if (options.UserImpressions is > 0)
        {
            this._client.UpdateUserImpressions(options.UserImpressions.Value);
        }
    }

    /// <inheritdoc />
    public string Id => IntegrationProviderIds.Threads;

    /// <inheritdoc />
    public string DisplayName => "Threads";

    /// <inheritdoc />
    public bool IsConfigured =>
        !string.IsNullOrWhiteSpace(this._options.AccessToken)
        && !string.IsNullOrWhiteSpace(this._options.UserId);

    /// <inheritdoc />
    public string? AccountName => string.IsNullOrWhiteSpace(this._options.Username) ? null : this._options.Username.Trim().TrimStart('@');

    /// <inheritdoc />
    public Uri? ProfileUrl =>
        string.IsNullOrWhiteSpace(this._options.Username)
            ? null
            : new Uri($"https://www.threads.net/@{Uri.EscapeDataString(this._options.Username.Trim().TrimStart('@'))}");

    /// <inheritdoc />
    public IReadOnlySet<SocialPollType> SupportedPollTypes => _supportedPollTypes;

    /// <inheritdoc />
    public bool SupportsRepostRewards => false;

    /// <summary>
    /// Evaluates the configured token's 60-day refresh status and 90-day private-profile manual re-authorization status.
    /// </summary>
    /// <returns>A <see cref="ThreadsTokenHealthSnapshot"/> describing current token health.</returns>
    public ThreadsTokenHealthSnapshot GetTokenHealthSnapshot() =>
        this._client.EvaluateTokenHealth(
            this._options.TokenExpiresAtUtc,
            this._options.PermissionGrantExpiresAtUtc,
            this._options.IsPrivateProfile == true);

    /// <summary>
    /// Returns the current rolling 24-hour publishing and general API call quota snapshot.
    /// </summary>
    /// <returns>The active <see cref="ThreadsQuotaSnapshot"/>.</returns>
    public ThreadsQuotaSnapshot GetQuotaSnapshot() => this._client.GetQuotaSnapshot();

    /// <inheritdoc />
    public async Task<SocialFetchResult> FetchAsync(
        SocialPollType pollType,
        string? cursor = null,
        CancellationToken cancellationToken = default)
    {
        if (pollType == SocialPollType.Reposts)
        {
            return new SocialFetchResult
            {
                Succeeded = true,
                Items = []
            };
        }

        if (!this.IsConfigured)
        {
            return new SocialFetchResult
            {
                Succeeded = false,
                Items = [],
                ErrorMessage = "Threads platform is not configured."
            };
        }

        try
        {
            return pollType switch
            {
                SocialPollType.Posts => await this.FetchPostsAsync(cursor, cancellationToken).ConfigureAwait(false),
                SocialPollType.Mentions => await this.FetchMentionsAsync(cursor, cancellationToken).ConfigureAwait(false),
                SocialPollType.Reposts => new SocialFetchResult
                {
                    Succeeded = true,
                    Items = []
                },
                _ => new SocialFetchResult
                {
                    Succeeded = false,
                    Items = [],
                    ErrorMessage = $"Unsupported Threads poll type: {pollType}."
                }
            };
        }
        catch (HttpRequestException ex)
        {
            return new SocialFetchResult
            {
                Succeeded = false,
                Items = [],
                ErrorMessage = $"Threads request failed ({ex.StatusCode?.ToString() ?? "network error"})."
            };
        }
        catch (InvalidOperationException ex)
        {
            return new SocialFetchResult
            {
                Succeeded = false,
                Items = [],
                ErrorMessage = ex.Message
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
                ErrorMessage = "Threads platform is not configured."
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
            ThreadsPublishResponse published = await this._client.PublishTextOrMediaAsync(
                this._options.AccessToken!,
                this._options.UserId!,
                new ThreadsCreateContainerRequest
                {
                    MediaType = "TEXT",
                    Text = text,
                    LinkAttachment = linkCard?.Url
                },
                cancellationToken: cancellationToken).ConfigureAwait(false);

            return new SocialPostResult
            {
                Succeeded = true,
                PostId = published.Id
            };
        }
        catch (HttpRequestException ex)
        {
            return new SocialPostResult
            {
                Succeeded = false,
                ErrorMessage = $"Threads publish failed ({ex.StatusCode?.ToString() ?? "network error"})."
            };
        }
        catch (InvalidOperationException ex)
        {
            return new SocialPostResult
            {
                Succeeded = false,
                ErrorMessage = ex.Message
            };
        }
    }

    /// <inheritdoc />
    public Task<string?> ResolveAccountIdAsync(
        string handle,
        CancellationToken cancellationToken = default)
    {
        _ = cancellationToken;
        if (!this.IsConfigured || string.IsNullOrWhiteSpace(handle) || string.IsNullOrWhiteSpace(this._options.Username))
        {
            return Task.FromResult<string?>(null);
        }

        string normalizedInput = handle.Trim().TrimStart('@');
        string normalizedConfigured = this._options.Username.Trim().TrimStart('@');
        return Task.FromResult(
            string.Equals(normalizedInput, normalizedConfigured, StringComparison.OrdinalIgnoreCase)
                ? this._options.UserId
                : null);
    }

    /// <summary>
    /// Fetches authored posts from <c>GET /v1.0/{user-id}/threads</c>, skipping <c>REPOST_FACADE</c> entries.
    /// </summary>
    /// <param name="cursor">Optional <c>after</c> pagination cursor.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The normalized <see cref="SocialFetchResult"/>.</returns>
    private async Task<SocialFetchResult> FetchPostsAsync(string? cursor, CancellationToken cancellationToken)
    {
        ThreadsMediaListResponse response = await this._client.GetUserThreadsAsync(
            this._options.AccessToken!,
            this._options.UserId!,
            after: cursor,
            cancellationToken: cancellationToken).ConfigureAwait(false);

        List<SocialItem> items = [];
        if (response.Data is not null)
        {
            foreach (ThreadsMediaItem media in response.Data)
            {
                if (string.Equals(media.MediaType, ThreadsClient.RepostFacadeMediaType, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                SocialItemType itemType = media.IsQuotePost == true ? SocialItemType.Quote : SocialItemType.Post;
                items.Add(new SocialItem
                {
                    Id = media.Id,
                    ProviderId = IntegrationProviderIds.Threads,
                    ItemType = itemType,
                    AuthorId = this._options.UserId,
                    AuthorHandle = media.Username ?? this.AccountName,
                    Text = media.Text,
                    Url = media.Permalink,
                    PublishedAt = media.Timestamp,
                    ParentItemId = media.QuotedPost?.Id,
                    MediaUrls = media.MediaUrl is not null ? [media.MediaUrl] : null
                });
            }
        }

        return new SocialFetchResult
        {
            Succeeded = true,
            Items = items,
            NextCursor = response.Paging?.Cursors?.After
        };
    }

    /// <summary>
    /// Fetches mentions directed at the connected account via <c>GET /v1.0/{user-id}/mentions</c>.
    /// </summary>
    /// <param name="cursor">Optional <c>after</c> pagination cursor.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The normalized <see cref="SocialFetchResult"/>.</returns>
    private async Task<SocialFetchResult> FetchMentionsAsync(string? cursor, CancellationToken cancellationToken)
    {
        ThreadsMediaListResponse response = await this._client.GetUserMentionsAsync(
            this._options.AccessToken!,
            this._options.UserId!,
            after: cursor,
            cancellationToken: cancellationToken).ConfigureAwait(false);

        List<SocialItem> items = [];
        if (response.Data is not null)
        {
            foreach (ThreadsMediaItem media in response.Data)
            {
                SocialItemType itemType = media.IsQuotePost == true ? SocialItemType.Quote : SocialItemType.Mention;
                items.Add(new SocialItem
                {
                    Id = media.Id,
                    ProviderId = IntegrationProviderIds.Threads,
                    ItemType = itemType,
                    AuthorHandle = media.Username,
                    Text = media.Text,
                    Url = media.Permalink,
                    PublishedAt = media.Timestamp,
                    ParentItemId = media.QuotedPost?.Id ?? media.RepostedPost?.Id,
                    MediaUrls = media.MediaUrl is not null ? [media.MediaUrl] : null
                });
            }
        }

        return new SocialFetchResult
        {
            Succeeded = true,
            Items = items,
            NextCursor = response.Paging?.Cursors?.After
        };
    }
}
