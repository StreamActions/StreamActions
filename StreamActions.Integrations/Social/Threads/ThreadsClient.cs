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

using StreamActions.Common;
using StreamActions.Common.Attributes;
using System.Collections.Specialized;
using System.Globalization;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;

namespace StreamActions.Integrations.Social.Threads;

/// <summary>
/// Client for the Meta Threads Graph API supporting OAuth 2.0 authorization, 60-day long-lived token exchange/refresh,
/// 90-day private-profile re-authorization health tracking, 2-step container publishing with media readiness polling,
/// 500-character/UTF-8-byte text enforcement, rolling 24-hour publish and API call quotas, mutually exclusive cursors,
/// and polling for user threads, replies, conversations, and mentions.
/// </summary>
[DocParser("Meta Threads API", 299, "https://developers.facebook.com/documentation/threads/reference/publishing", "threads/ThreadsParser")]
[DocParser("Meta Threads API User Reference", 299, "https://developers.facebook.com/documentation/threads/reference/user", "threads/ThreadsParser")]
[DocParser("Meta Threads API Reply Management", 299, "https://developers.facebook.com/documentation/threads/reference/reply-management", "threads/ThreadsParser")]
[DocParser("Meta Threads API Access Tokens and Permissions", 299, "https://developers.facebook.com/documentation/threads/get-started/get-access-tokens-and-permissions", "threads/ThreadsParser")]
[DocParser("Meta Threads API Long-Lived Tokens", 299, "https://developers.facebook.com/documentation/threads/get-started/long-lived-tokens", "threads/ThreadsParser")]
[DocParser("Meta Threads API Overview", 299, "https://developers.facebook.com/documentation/threads/overview", "threads/ThreadsParser")]
public sealed class ThreadsClient
{
    /// <summary>
    /// Required default comma-separated OAuth scopes for Threads integration.
    /// </summary>
    public const string DefaultScopes = "threads_basic,threads_content_publish,threads_read_replies";

    /// <summary>
    /// Optional OAuth scope enabling <c>/mentions</c> retrieval and mention management.
    /// </summary>
    public const string OptionalMentionsScope = "threads_manage_mentions";

    /// <summary>
    /// Maximum allowed text length in extended grapheme clusters / characters.
    /// </summary>
    public const int MaxTextCharacters = 500;

    /// <summary>
    /// Maximum allowed text length in UTF-8 bytes.
    /// </summary>
    public const int MaxTextUtf8Bytes = 500;

    /// <summary>
    /// Maximum number of API-published posts allowed per rolling 24-hour window.
    /// </summary>
    public const int MaxPostsPer24Hours = 250;

    /// <summary>
    /// Minimum rolling 24-hour general API call allowance floor.
    /// </summary>
    public const int MinApiCallsPer24Hours = 48_000;

    /// <summary>
    /// Dynamic general API call multiplier applied per user impression.
    /// </summary>
    public const int ApiCallsPerImpression = 4_800;

    /// <summary>
    /// Lifetime of a long-lived Threads OAuth token (60 days).
    /// </summary>
    public static readonly TimeSpan LongLivedTokenLifetime = TimeSpan.FromDays(60);

    /// <summary>
    /// Manual re-authorization window for private Threads profiles (90 days).
    /// </summary>
    public static readonly TimeSpan PrivateProfilePermissionLifetime = TimeSpan.FromDays(90);

    /// <summary>
    /// Default lead window before token expiry when proactive refresh is flagged.
    /// </summary>
    public static readonly TimeSpan DefaultTokenRefreshLeadTime = TimeSpan.FromDays(7);

    /// <summary>
    /// Default lead window before private-profile permission expiry when manual re-auth is flagged.
    /// </summary>
    public static readonly TimeSpan DefaultPrivateReauthLeadTime = TimeSpan.FromDays(7);

    /// <summary>
    /// Rolling quota window duration (24 hours).
    /// </summary>
    private static readonly TimeSpan _quotaWindow = TimeSpan.FromHours(24);

    /// <summary>
    /// Ellipsis character appended when truncating text if budget allows.
    /// </summary>
    private const char _ellipsis = '…';

    /// <summary>
    /// UTF-8 byte length of <see cref="_ellipsis"/>.
    /// </summary>
    private const int _ellipsisUtf8Bytes = 3;

    /// <summary>
    /// Default field selection requested from <c>GET /v1.0/{user-id}/threads</c>.
    /// </summary>
    public const string DefaultThreadFields = "id,media_product_type,media_type,text,timestamp,permalink,is_quote_post,quoted_post,reposted_post";

    /// <summary>
    /// Default field selection requested from reply, conversation, and mention endpoints.
    /// </summary>
    public const string DefaultInteractionFields = "id,media_product_type,media_type,text,timestamp,permalink,username,is_quote_post,quoted_post,reposted_post";

    /// <summary>
    /// Media type value identifying a repost facade entry returned in the author's thread feed.
    /// </summary>
    public const string RepostFacadeMediaType = "REPOST_FACADE";

    /// <summary>
    /// Gets the canonical Threads Graph API base URI.
    /// </summary>
    public static Uri DefaultApiBaseUri { get; } = new("https://graph.threads.net/");

    /// <summary>
    /// Gets the canonical Threads OAuth 2.0 authorization endpoint URI.
    /// </summary>
    public static Uri DefaultAuthorizeUri { get; } = new("https://threads.net/oauth/authorize");

    /// <summary>
    /// Caller-owned HTTP client used for outgoing requests.
    /// </summary>
    private readonly HttpClient _httpClient;

    /// <summary>
    /// OAuth authorization endpoint URI.
    /// </summary>
    private readonly Uri _authorizeUri;

    /// <summary>
    /// Clock used for token health and rolling 24-hour quota accounting.
    /// </summary>
    private readonly TimeProvider _timeProvider;

    /// <summary>
    /// Synchronization lock guarding rolling quota queues and impressions value.
    /// </summary>
    private readonly Lock _quotaLock = new();

    /// <summary>
    /// Timestamps of published posts within the trailing 24-hour window.
    /// </summary>
    private readonly Queue<DateTimeOffset> _postTimestamps = new();

    /// <summary>
    /// Timestamps of issued API calls within the trailing 24-hour window.
    /// </summary>
    private readonly Queue<DateTimeOffset> _apiCallTimestamps = new();

    /// <summary>
    /// Latest reported user impressions value driving the dynamic API call ceiling.
    /// </summary>
    private int _userImpressions;

    /// <summary>
    /// Initializes a new instance of the <see cref="ThreadsClient"/> class.
    /// </summary>
    /// <param name="httpClient">The HTTP client instance used for outbound requests.</param>
    /// <param name="timeProvider">Optional clock provider; defaults to <see cref="TimeProvider.System"/>.</param>
    /// <param name="userImpressions">Optional initial user impressions count used for the 24-hour API call ceiling.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="httpClient"/> is <see langword="null"/>.</exception>
    public ThreadsClient(HttpClient httpClient, TimeProvider? timeProvider = null, int userImpressions = 0)
        : this(httpClient, DefaultApiBaseUri, DefaultAuthorizeUri, timeProvider, userImpressions, allowLoopbackForTesting: false)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="ThreadsClient"/> class with configurable endpoints for offline tests.
    /// </summary>
    /// <param name="httpClient">The HTTP client instance used for outbound requests.</param>
    /// <param name="apiBaseUri">Base URI for the Threads Graph API.</param>
    /// <param name="authorizeUri">OAuth 2.0 authorization endpoint URI.</param>
    /// <param name="timeProvider">Optional clock provider.</param>
    /// <param name="userImpressions">Optional initial user impressions count.</param>
    /// <param name="allowLoopbackForTesting">When <see langword="true"/>, allows loopback test servers.</param>
    internal ThreadsClient(
        HttpClient httpClient,
        Uri? apiBaseUri,
        Uri? authorizeUri,
        TimeProvider? timeProvider = null,
        int userImpressions = 0,
        bool allowLoopbackForTesting = false)
    {
        ArgumentNullException.ThrowIfNull(httpClient);

        this._httpClient = httpClient;
        this.ApiBaseUri = EnsureTrailingSlash(ValidateEndpointUri(apiBaseUri ?? DefaultApiBaseUri, allowLoopbackForTesting, nameof(apiBaseUri)));
        this._authorizeUri = authorizeUri ?? DefaultAuthorizeUri;
        this._timeProvider = timeProvider ?? TimeProvider.System;
        this._userImpressions = Math.Max(0, userImpressions);
    }

    /// <summary>
    /// Gets the validated Threads Graph API base URI ending with a trailing slash.
    /// </summary>
    public Uri ApiBaseUri { get; }

    /// <summary>
    /// Computes the rolling 24-hour general API call limit as <c>max(48,000, 4,800 * user_impressions)</c>.
    /// </summary>
    /// <param name="userImpressions">The account's impression count.</param>
    /// <returns>The effective 24-hour API call ceiling.</returns>
    public static int ComputeApiCallLimit(int userImpressions)
    {
        long scaled = (long)ApiCallsPerImpression * Math.Max(0, userImpressions);
        return scaled <= MinApiCallsPer24Hours
            ? MinApiCallsPer24Hours
            : (int)Math.Min(int.MaxValue, scaled);
    }

    /// <summary>
    /// Deterministically truncates Threads text on grapheme cluster boundaries so it satisfies both
    /// <paramref name="maxCharacters"/> and <paramref name="maxUtf8Bytes"/>.
    /// </summary>
    /// <param name="text">The input post text.</param>
    /// <param name="maxCharacters">Maximum permitted characters/graphemes (defaults to <see cref="MaxTextCharacters"/>).</param>
    /// <param name="maxUtf8Bytes">Maximum permitted UTF-8 bytes (defaults to <see cref="MaxTextUtf8Bytes"/>).</param>
    /// <returns>The original text if within limits, or a boundary-safe truncated string.</returns>
    public static string TruncateText(
        string? text,
        int maxCharacters = MaxTextCharacters,
        int maxUtf8Bytes = MaxTextUtf8Bytes)
    {
        if (string.IsNullOrEmpty(text) || maxCharacters <= 0 || maxUtf8Bytes <= 0)
        {
            return string.Empty;
        }

        StringInfo info = new(text);
        if (info.LengthInTextElements <= maxCharacters && Encoding.UTF8.GetByteCount(text) <= maxUtf8Bytes)
        {
            return text;
        }

        bool canAppendEllipsis = maxCharacters >= 1 && maxUtf8Bytes >= _ellipsisUtf8Bytes;
        int charBudget = canAppendEllipsis ? maxCharacters - 1 : maxCharacters;
        int byteBudget = canAppendEllipsis ? maxUtf8Bytes - _ellipsisUtf8Bytes : maxUtf8Bytes;

        StringBuilder builder = new(Math.Min(text.Length, byteBudget + _ellipsisUtf8Bytes));
        TextElementEnumerator enumerator = StringInfo.GetTextElementEnumerator(text);
        int count = 0;
        int bytes = 0;

        while (enumerator.MoveNext())
        {
            string element = enumerator.GetTextElement();
            int elementBytes = Encoding.UTF8.GetByteCount(element);

            if (count + 1 > charBudget || bytes + elementBytes > byteBudget)
            {
                break;
            }

            _ = builder.Append(element);
            count++;
            bytes += elementBytes;
        }

        if (canAppendEllipsis && (builder.Length > 0 || maxCharacters == 1))
        {
            _ = builder.Append(_ellipsis);
        }

        return builder.ToString();
    }

    /// <summary>
    /// Updates the impression count used to compute the dynamic 24-hour API call ceiling.
    /// </summary>
    /// <param name="userImpressions">The updated impression count (clamped to non-negative values).</param>
    public void UpdateUserImpressions(int userImpressions)
    {
        lock (this._quotaLock)
        {
            this._userImpressions = Math.Max(0, userImpressions);
        }
    }

    /// <summary>
    /// Returns a rolling 24-hour snapshot of post publishing and general API call quotas.
    /// </summary>
    /// <returns>The current <see cref="ThreadsQuotaSnapshot"/>.</returns>
    public ThreadsQuotaSnapshot GetQuotaSnapshot()
    {
        DateTimeOffset now = this._timeProvider.GetUtcNow();
        lock (this._quotaLock)
        {
            this.PruneExpiredEntries(now);
            int callLimit = ComputeApiCallLimit(this._userImpressions);
            int postsUsed = this._postTimestamps.Count;
            int callsUsed = this._apiCallTimestamps.Count;
            return new ThreadsQuotaSnapshot(
                PostsUsedLast24h: postsUsed,
                PostsLimitPer24h: MaxPostsPer24Hours,
                ApiCallsUsedLast24h: callsUsed,
                ApiCallsLimitPer24h: callLimit,
                UserImpressions: this._userImpressions,
                CanPublishPost: postsUsed < MaxPostsPer24Hours,
                CanMakeApiCall: callsUsed < callLimit);
        }
    }

    /// <summary>
    /// Evaluates 60-day long-lived token refresh needs and 90-day private-profile manual re-authorization status.
    /// </summary>
    /// <param name="tokenExpiresAtUtc">UTC timestamp when the current long-lived token expires.</param>
    /// <param name="permissionGrantExpiresAtUtc">UTC timestamp when the private-profile permission grant expires.</param>
    /// <param name="isPrivateProfile">Whether the connected account is a private profile.</param>
    /// <param name="tokenRefreshLeadTime">Optional lead time before token expiry (defaults to 7 days).</param>
    /// <param name="privateReauthLeadTime">Optional lead time before 90-day grant expiry (defaults to 7 days).</param>
    /// <returns>The evaluated <see cref="ThreadsTokenHealthSnapshot"/>.</returns>
    public ThreadsTokenHealthSnapshot EvaluateTokenHealth(
        DateTimeOffset? tokenExpiresAtUtc,
        DateTimeOffset? permissionGrantExpiresAtUtc,
        bool isPrivateProfile,
        TimeSpan? tokenRefreshLeadTime = null,
        TimeSpan? privateReauthLeadTime = null)
    {
        DateTimeOffset now = this._timeProvider.GetUtcNow();
        TimeSpan refreshLead = tokenRefreshLeadTime ?? DefaultTokenRefreshLeadTime;
        TimeSpan reauthLead = privateReauthLeadTime ?? DefaultPrivateReauthLeadTime;

        bool needsTokenRefresh = tokenExpiresAtUtc.HasValue && tokenExpiresAtUtc.Value <= now + refreshLead;
        bool needsManualReauth = isPrivateProfile
            && permissionGrantExpiresAtUtc.HasValue
            && permissionGrantExpiresAtUtc.Value <= now + reauthLead;

        return new ThreadsTokenHealthSnapshot(
            TokenExpiresAtUtc: tokenExpiresAtUtc,
            PermissionGrantExpiresAtUtc: permissionGrantExpiresAtUtc,
            IsPrivateProfile: isPrivateProfile,
            NeedsTokenRefresh: needsTokenRefresh,
            NeedsManualPrivateProfileReauth: needsManualReauth);
    }

    /// <summary>
    /// Builds the Meta Threads OAuth 2.0 authorization URI.
    /// </summary>
    /// <param name="clientId">The Threads app identifier.</param>
    /// <param name="redirectUri">The registered OAuth callback URI.</param>
    /// <param name="state">Optional CSRF state parameter.</param>
    /// <param name="includeMentionsScope">When <see langword="true"/>, appends <see cref="OptionalMentionsScope"/>.</param>
    /// <returns>The constructed authorization <see cref="Uri"/>.</returns>
    public Uri BuildAuthorizeUri(
        string clientId,
        Uri redirectUri,
        string? state = null,
        bool includeMentionsScope = false)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(clientId);
        ArgumentNullException.ThrowIfNull(redirectUri);

        string scope = includeMentionsScope ? $"{DefaultScopes},{OptionalMentionsScope}" : DefaultScopes;
        NameValueCollection query = new()
        {
            ["client_id"] = clientId.Trim(),
            ["redirect_uri"] = redirectUri.ToString(),
            ["scope"] = scope,
            ["response_type"] = "code"
        };

        if (!string.IsNullOrWhiteSpace(state))
        {
            query["state"] = state.Trim();
        }

        return Util.BuildUri(this._authorizeUri, query);
    }

    /// <summary>
    /// Exchanges a short-lived authorization token for a 60-day long-lived token via <c>GET /access_token?grant_type=th_exchange_token</c>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Possible HTTP status codes include: <c>200 OK</c> on success, <c>400 Bad Request</c> for invalid credentials or tokens,
    /// <c>429 Too Many Requests</c>, and <c>5xx</c>.
    /// </para>
    /// </remarks>
    /// <param name="clientSecret">The Threads app secret.</param>
    /// <param name="shortLivedToken">The short-lived user access token to exchange.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The parsed <see cref="ThreadsTokenResponse"/>.</returns>
    public async Task<ThreadsTokenResponse> ExchangeLongLivedTokenAsync(
        string clientSecret,
        string shortLivedToken,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(clientSecret);
        ArgumentException.ThrowIfNullOrWhiteSpace(shortLivedToken);

        this.AcquireApiCallQuota();
        NameValueCollection query = new()
        {
            ["grant_type"] = "th_exchange_token",
            ["client_secret"] = clientSecret.Trim(),
            ["access_token"] = shortLivedToken.Trim()
        };

        Uri endpoint = Util.BuildUri(new Uri(this.ApiBaseUri, "access_token"), query);
        using HttpRequestMessage request = new(HttpMethod.Get, endpoint);
        using HttpResponseMessage response = await this._httpClient.SendAsync(request, cancellationToken).ConfigureAwait(false);
        _ = response.EnsureSuccessStatusCode();

        ThreadsTokenResponse? payload = await response.Content
            .ReadFromJsonAsync<ThreadsTokenResponse>(cancellationToken)
            .ConfigureAwait(false);

        return payload ?? throw new InvalidOperationException("Threads returned an empty long-lived token exchange response.");
    }

    /// <summary>
    /// Proactively refreshes a 60-day long-lived token via <c>GET /refresh_access_token?grant_type=th_refresh_token</c>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Possible HTTP status codes include: <c>200 OK</c> on success, <c>400 Bad Request</c> for expired or invalid tokens,
    /// <c>429 Too Many Requests</c>, and <c>5xx</c>.
    /// </para>
    /// </remarks>
    /// <param name="longLivedToken">The active long-lived token to refresh.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The refreshed <see cref="ThreadsTokenResponse"/>.</returns>
    public async Task<ThreadsTokenResponse> RefreshLongLivedTokenAsync(
        string longLivedToken,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(longLivedToken);

        this.AcquireApiCallQuota();
        NameValueCollection query = new()
        {
            ["grant_type"] = "th_refresh_token",
            ["access_token"] = longLivedToken.Trim()
        };

        Uri endpoint = Util.BuildUri(new Uri(this.ApiBaseUri, "refresh_access_token"), query);
        using HttpRequestMessage request = new(HttpMethod.Get, endpoint);
        using HttpResponseMessage response = await this._httpClient.SendAsync(request, cancellationToken).ConfigureAwait(false);
        _ = response.EnsureSuccessStatusCode();

        ThreadsTokenResponse? payload = await response.Content
            .ReadFromJsonAsync<ThreadsTokenResponse>(cancellationToken)
            .ConfigureAwait(false);

        return payload ?? throw new InvalidOperationException("Threads returned an empty token refresh response.");
    }

    /// <summary>
    /// Step 1 of publishing: creates a media container via <c>POST /v1.0/{user-id}/threads</c>,
    /// enforcing the 500-character / 500-UTF-8-byte text cap and checking rolling 24-hour quotas.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Possible HTTP status codes include: <c>200 OK</c> on success, <c>400 Bad Request</c> for invalid media parameters,
    /// <c>401 Unauthorized</c>, <c>429 Too Many Requests</c>, and <c>5xx</c>.
    /// </para>
    /// </remarks>
    /// <param name="accessToken">The bearer access token with <c>threads_content_publish</c> scope.</param>
    /// <param name="userId">The Threads user identifier.</param>
    /// <param name="containerRequest">The container creation parameters.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The created <see cref="ThreadsContainerResponse"/>.</returns>
    public async Task<ThreadsContainerResponse> CreateContainerAsync(
        string accessToken,
        string userId,
        ThreadsCreateContainerRequest containerRequest,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(accessToken);
        ArgumentException.ThrowIfNullOrWhiteSpace(userId);
        ArgumentNullException.ThrowIfNull(containerRequest);

        this.EnsureCanPublishPost();
        this.AcquireApiCallQuota();

        string mediaType = string.IsNullOrWhiteSpace(containerRequest.MediaType)
            ? "TEXT"
            : containerRequest.MediaType.Trim().ToUpperInvariant();

        Dictionary<string, string> form = new()
        {
            ["media_type"] = mediaType
        };

        if (!string.IsNullOrWhiteSpace(containerRequest.Text))
        {
            form["text"] = TruncateText(containerRequest.Text.Trim());
        }

        if (containerRequest.LinkAttachment is not null)
        {
            form["link_attachment"] = containerRequest.LinkAttachment.ToString();
        }

        if (!string.IsNullOrWhiteSpace(containerRequest.TopicTag))
        {
            form["topic_tag"] = containerRequest.TopicTag.Trim();
        }

        if (containerRequest.ImageUrl is not null)
        {
            form["image_url"] = containerRequest.ImageUrl.ToString();
        }

        if (containerRequest.VideoUrl is not null)
        {
            form["video_url"] = containerRequest.VideoUrl.ToString();
        }

        if (!string.IsNullOrWhiteSpace(containerRequest.AltText))
        {
            form["alt_text"] = containerRequest.AltText.Trim();
        }

        if (!string.IsNullOrWhiteSpace(containerRequest.ReplyToId))
        {
            form["reply_to_id"] = containerRequest.ReplyToId.Trim();
        }

        Uri endpoint = Util.BuildUri(new Uri(this.ApiBaseUri, $"v1.0/{Uri.EscapeDataString(userId.Trim())}/threads"));
        using HttpRequestMessage request = new(HttpMethod.Post, endpoint)
        {
            Content = new FormUrlEncodedContent(form)
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken.Trim());

        using HttpResponseMessage response = await this._httpClient.SendAsync(request, cancellationToken).ConfigureAwait(false);
        _ = response.EnsureSuccessStatusCode();

        ThreadsContainerResponse? payload = await response.Content
            .ReadFromJsonAsync<ThreadsContainerResponse>(cancellationToken)
            .ConfigureAwait(false);

        return payload ?? throw new InvalidOperationException("Threads returned an empty container creation response.");
    }

    /// <summary>
    /// Checks container processing readiness via <c>GET /v1.0/{container-id}?fields=id,status,error_message</c>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Possible HTTP status codes include: <c>200 OK</c> on success, <c>400 Bad Request</c>, <c>401 Unauthorized</c>,
    /// <c>404 Not Found</c>, <c>429 Too Many Requests</c>, and <c>5xx</c>.
    /// </para>
    /// </remarks>
    /// <param name="accessToken">The bearer access token.</param>
    /// <param name="containerId">The container identifier returned by <see cref="CreateContainerAsync"/>.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The parsed <see cref="ThreadsContainerStatusResponse"/>.</returns>
    public async Task<ThreadsContainerStatusResponse> GetContainerStatusAsync(
        string accessToken,
        string containerId,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(accessToken);
        ArgumentException.ThrowIfNullOrWhiteSpace(containerId);

        this.AcquireApiCallQuota();
        NameValueCollection query = new()
        {
            ["fields"] = "id,status,error_message"
        };

        Uri endpoint = Util.BuildUri(new Uri(this.ApiBaseUri, $"v1.0/{Uri.EscapeDataString(containerId.Trim())}"), query);
        using HttpRequestMessage request = new(HttpMethod.Get, endpoint);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken.Trim());

        using HttpResponseMessage response = await this._httpClient.SendAsync(request, cancellationToken).ConfigureAwait(false);
        _ = response.EnsureSuccessStatusCode();

        ThreadsContainerStatusResponse? payload = await response.Content
            .ReadFromJsonAsync<ThreadsContainerStatusResponse>(cancellationToken)
            .ConfigureAwait(false);

        return payload ?? throw new InvalidOperationException("Threads returned an empty container status response.");
    }

    /// <summary>
    /// Step 2 of publishing: publishes a ready container via <c>POST /v1.0/{user-id}/threads_publish</c>
    /// and records the published post against the rolling 24-hour 250-post quota.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Possible HTTP status codes include: <c>200 OK</c> on success, <c>400 Bad Request</c> if the container is not ready,
    /// <c>401 Unauthorized</c>, <c>429 Too Many Requests</c>, and <c>5xx</c>.
    /// </para>
    /// </remarks>
    /// <param name="accessToken">The bearer access token with <c>threads_content_publish</c> scope.</param>
    /// <param name="userId">The Threads user identifier.</param>
    /// <param name="creationId">The container identifier returned by <see cref="CreateContainerAsync"/>.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The parsed <see cref="ThreadsPublishResponse"/>.</returns>
    public async Task<ThreadsPublishResponse> PublishContainerAsync(
        string accessToken,
        string userId,
        string creationId,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(accessToken);
        ArgumentException.ThrowIfNullOrWhiteSpace(userId);
        ArgumentException.ThrowIfNullOrWhiteSpace(creationId);

        this.EnsureCanPublishPost();
        this.AcquireApiCallQuota();

        Uri endpoint = Util.BuildUri(new Uri(this.ApiBaseUri, $"v1.0/{Uri.EscapeDataString(userId.Trim())}/threads_publish"));
        using HttpRequestMessage request = new(HttpMethod.Post, endpoint)
        {
            Content = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["creation_id"] = creationId.Trim()
            })
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken.Trim());

        using HttpResponseMessage response = await this._httpClient.SendAsync(request, cancellationToken).ConfigureAwait(false);
        _ = response.EnsureSuccessStatusCode();

        ThreadsPublishResponse? payload = await response.Content
            .ReadFromJsonAsync<ThreadsPublishResponse>(cancellationToken)
            .ConfigureAwait(false);

        this.RecordPublishedPost();
        return payload ?? throw new InvalidOperationException("Threads returned an empty publish response.");
    }

    /// <summary>
    /// Executes the full Threads publishing flow: creates a container, polls container readiness for non-text media,
    /// and publishes the finished container.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Possible HTTP status codes include: <c>200 OK</c> on success, <c>400 Bad Request</c>, <c>401 Unauthorized</c>,
    /// <c>429 Too Many Requests</c>, and <c>5xx</c>.
    /// </para>
    /// </remarks>
    /// <param name="accessToken">The bearer access token with <c>threads_content_publish</c> scope.</param>
    /// <param name="userId">The Threads user identifier.</param>
    /// <param name="containerRequest">The container parameters.</param>
    /// <param name="maxStatusPolls">Maximum number of readiness polls performed for media containers.</param>
    /// <param name="pollDelay">Optional delay between readiness polls.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The parsed <see cref="ThreadsPublishResponse"/>.</returns>
    public async Task<ThreadsPublishResponse> PublishTextOrMediaAsync(
        string accessToken,
        string userId,
        ThreadsCreateContainerRequest containerRequest,
        int maxStatusPolls = 5,
        TimeSpan? pollDelay = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(containerRequest);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxStatusPolls);

        ThreadsContainerResponse container = await this.CreateContainerAsync(accessToken, userId, containerRequest, cancellationToken).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(container.Id))
        {
            throw new InvalidOperationException("Threads container creation did not return a container identifier.");
        }

        string mediaType = string.IsNullOrWhiteSpace(containerRequest.MediaType)
            ? "TEXT"
            : containerRequest.MediaType.Trim().ToUpperInvariant();

        if (!string.Equals(mediaType, "TEXT", StringComparison.Ordinal))
        {
            bool ready = false;
            for (int attempt = 0; attempt < maxStatusPolls; attempt++)
            {
                ThreadsContainerStatusResponse status = await this.GetContainerStatusAsync(accessToken, container.Id, cancellationToken).ConfigureAwait(false);
                if (string.Equals(status.Status, "FINISHED", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(status.Status, "PUBLISHED", StringComparison.OrdinalIgnoreCase))
                {
                    ready = true;
                    break;
                }

                if (string.Equals(status.Status, "ERROR", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(status.Status, "EXPIRED", StringComparison.OrdinalIgnoreCase))
                {
                    throw new InvalidOperationException(
                        $"Threads media container '{container.Id}' failed with status '{status.Status}': {status.ErrorMessage ?? "no error details"}");
                }

                if (attempt + 1 < maxStatusPolls && pollDelay is { } delay && delay > TimeSpan.Zero)
                {
                    await Task.Delay(delay, this._timeProvider, cancellationToken).ConfigureAwait(false);
                }
            }

            if (!ready)
            {
                throw new InvalidOperationException($"Threads media container '{container.Id}' did not reach FINISHED status within {maxStatusPolls} polls.");
            }
        }

        return await this.PublishContainerAsync(accessToken, userId, container.Id, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Fetches a user's Threads posts via <c>GET /v1.0/{user-id}/threads</c> with mutually exclusive <c>before</c>/<c>after</c> cursors.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Requests <see cref="DefaultThreadFields"/>. Possible HTTP status codes include: <c>200 OK</c>, <c>400 Bad Request</c>,
    /// <c>401 Unauthorized</c>, <c>429 Too Many Requests</c>, and <c>5xx</c>.
    /// </para>
    /// </remarks>
    /// <param name="accessToken">The bearer access token with <c>threads_basic</c> scope.</param>
    /// <param name="userId">The Threads user identifier (or <c>me</c>).</param>
    /// <param name="before">Optional cursor preceding the current page (mutually exclusive with <paramref name="after"/>).</param>
    /// <param name="after">Optional cursor following the current page (mutually exclusive with <paramref name="before"/>).</param>
    /// <param name="limit">Optional maximum item count (between <c>1</c> and <c>100</c>).</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The parsed <see cref="ThreadsMediaListResponse"/>.</returns>
    public Task<ThreadsMediaListResponse> GetUserThreadsAsync(
        string accessToken,
        string userId,
        string? before = null,
        string? after = null,
        int? limit = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(userId);
        return this.FetchMediaListAsync(
            accessToken,
            $"v1.0/{Uri.EscapeDataString(userId.Trim())}/threads",
            DefaultThreadFields,
            before,
            after,
            limit,
            reverse: null,
            cancellationToken);
    }

    /// <summary>
    /// Fetches top-level replies to a media item via <c>GET /v1.0/{media-id}/replies</c>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Possible HTTP status codes include: <c>200 OK</c>, <c>400 Bad Request</c>, <c>401 Unauthorized</c>,
    /// <c>429 Too Many Requests</c>, and <c>5xx</c>.
    /// </para>
    /// </remarks>
    /// <param name="accessToken">The bearer access token with <c>threads_read_replies</c> scope.</param>
    /// <param name="mediaId">The parent Threads media identifier.</param>
    /// <param name="before">Optional cursor preceding the current page (mutually exclusive with <paramref name="after"/>).</param>
    /// <param name="after">Optional cursor following the current page (mutually exclusive with <paramref name="before"/>).</param>
    /// <param name="reverse">Optional sort direction toggle.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The parsed <see cref="ThreadsMediaListResponse"/>.</returns>
    public Task<ThreadsMediaListResponse> GetMediaRepliesAsync(
        string accessToken,
        string mediaId,
        string? before = null,
        string? after = null,
        bool? reverse = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(mediaId);
        return this.FetchMediaListAsync(
            accessToken,
            $"v1.0/{Uri.EscapeDataString(mediaId.Trim())}/replies",
            DefaultInteractionFields,
            before,
            after,
            limit: null,
            reverse,
            cancellationToken);
    }

    /// <summary>
    /// Fetches the full conversation tree for a media item via <c>GET /v1.0/{media-id}/conversation</c>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Possible HTTP status codes include: <c>200 OK</c>, <c>400 Bad Request</c>, <c>401 Unauthorized</c>,
    /// <c>429 Too Many Requests</c>, and <c>5xx</c>.
    /// </para>
    /// </remarks>
    /// <param name="accessToken">The bearer access token with <c>threads_read_replies</c> scope.</param>
    /// <param name="mediaId">The root Threads media identifier.</param>
    /// <param name="before">Optional cursor preceding the current page (mutually exclusive with <paramref name="after"/>).</param>
    /// <param name="after">Optional cursor following the current page (mutually exclusive with <paramref name="before"/>).</param>
    /// <param name="reverse">Optional sort direction toggle.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The parsed <see cref="ThreadsMediaListResponse"/>.</returns>
    public Task<ThreadsMediaListResponse> GetMediaConversationAsync(
        string accessToken,
        string mediaId,
        string? before = null,
        string? after = null,
        bool? reverse = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(mediaId);
        return this.FetchMediaListAsync(
            accessToken,
            $"v1.0/{Uri.EscapeDataString(mediaId.Trim())}/conversation",
            DefaultInteractionFields,
            before,
            after,
            limit: null,
            reverse,
            cancellationToken);
    }

    /// <summary>
    /// Fetches mentions of the user via <c>GET /v1.0/{user-id}/mentions</c>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Requires the optional <see cref="OptionalMentionsScope"/> scope.
    /// Possible HTTP status codes include: <c>200 OK</c>, <c>400 Bad Request</c>, <c>401 Unauthorized</c>,
    /// <c>403 Forbidden</c>, <c>429 Too Many Requests</c>, and <c>5xx</c>.
    /// </para>
    /// </remarks>
    /// <param name="accessToken">The bearer access token.</param>
    /// <param name="userId">The Threads user identifier (or <c>me</c>).</param>
    /// <param name="before">Optional cursor preceding the current page (mutually exclusive with <paramref name="after"/>).</param>
    /// <param name="after">Optional cursor following the current page (mutually exclusive with <paramref name="before"/>).</param>
    /// <param name="limit">Optional maximum item count (between <c>1</c> and <c>100</c>).</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The parsed <see cref="ThreadsMediaListResponse"/>.</returns>
    public Task<ThreadsMediaListResponse> GetUserMentionsAsync(
        string accessToken,
        string userId,
        string? before = null,
        string? after = null,
        int? limit = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(userId);
        return this.FetchMediaListAsync(
            accessToken,
            $"v1.0/{Uri.EscapeDataString(userId.Trim())}/mentions",
            DefaultInteractionFields,
            before,
            after,
            limit,
            reverse: null,
            cancellationToken);
    }

    /// <summary>
    /// Fetches basic profile information via <c>GET /v1.0/{user-id}</c>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Possible HTTP status codes include: <c>200 OK</c>, <c>401 Unauthorized</c>, <c>429 Too Many Requests</c>, and <c>5xx</c>.
    /// </para>
    /// </remarks>
    /// <param name="accessToken">The bearer access token with <c>threads_basic</c> scope.</param>
    /// <param name="userId">The Threads user identifier (defaults to <c>me</c>).</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The parsed <see cref="ThreadsUserProfile"/>.</returns>
    public async Task<ThreadsUserProfile> GetUserProfileAsync(
        string accessToken,
        string userId = "me",
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(accessToken);
        ArgumentException.ThrowIfNullOrWhiteSpace(userId);

        this.AcquireApiCallQuota();
        NameValueCollection query = new()
        {
            ["fields"] = "id,username,name,threads_profile_picture_url,threads_biography"
        };

        Uri endpoint = Util.BuildUri(new Uri(this.ApiBaseUri, $"v1.0/{Uri.EscapeDataString(userId.Trim())}"), query);
        using HttpRequestMessage request = new(HttpMethod.Get, endpoint);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken.Trim());

        using HttpResponseMessage response = await this._httpClient.SendAsync(request, cancellationToken).ConfigureAwait(false);
        _ = response.EnsureSuccessStatusCode();

        ThreadsUserProfile? profile = await response.Content
            .ReadFromJsonAsync<ThreadsUserProfile>(cancellationToken)
            .ConfigureAwait(false);

        return profile ?? throw new InvalidOperationException("Threads returned an empty profile response.");
    }

    /// <summary>
    /// Shared helper issuing a paged GET request to Threads media collection endpoints while enforcing mutually exclusive cursors.
    /// </summary>
    /// <param name="accessToken">The bearer access token.</param>
    /// <param name="relativePath">The relative Graph path.</param>
    /// <param name="fields">The comma-delimited field projection.</param>
    /// <param name="before">Optional <c>before</c> cursor.</param>
    /// <param name="after">Optional <c>after</c> cursor.</param>
    /// <param name="limit">Optional page size limit.</param>
    /// <param name="reverse">Optional sort direction toggle.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The parsed <see cref="ThreadsMediaListResponse"/>.</returns>
    private async Task<ThreadsMediaListResponse> FetchMediaListAsync(
        string accessToken,
        string relativePath,
        string fields,
        string? before,
        string? after,
        int? limit,
        bool? reverse,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(accessToken);
        if (!string.IsNullOrWhiteSpace(before) && !string.IsNullOrWhiteSpace(after))
        {
            throw new ArgumentOutOfRangeException(
                nameof(after),
                after,
                "Parameters 'before' and 'after' cursors are mutually exclusive and cannot both be specified.");
        }

        if (limit is < 1 or > 100)
        {
            throw new ArgumentOutOfRangeException(nameof(limit), limit, "Limit must be between 1 and 100.");
        }

        this.AcquireApiCallQuota();
        NameValueCollection query = new()
        {
            ["fields"] = fields
        };

        if (!string.IsNullOrWhiteSpace(before))
        {
            query["before"] = before.Trim();
        }

        if (!string.IsNullOrWhiteSpace(after))
        {
            query["after"] = after.Trim();
        }

        if (limit.HasValue)
        {
            query["limit"] = limit.Value.ToString(CultureInfo.InvariantCulture);
        }

        if (reverse.HasValue)
        {
            query["reverse"] = reverse.Value ? "true" : "false";
        }

        Uri endpoint = Util.BuildUri(new Uri(this.ApiBaseUri, relativePath), query);
        using HttpRequestMessage request = new(HttpMethod.Get, endpoint);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken.Trim());

        using HttpResponseMessage response = await this._httpClient.SendAsync(request, cancellationToken).ConfigureAwait(false);
        _ = response.EnsureSuccessStatusCode();

        ThreadsMediaListResponse? payload = await response.Content
            .ReadFromJsonAsync<ThreadsMediaListResponse>(cancellationToken)
            .ConfigureAwait(false);

        return payload ?? new ThreadsMediaListResponse { Data = [] };
    }

    /// <summary>
    /// Verifies that the rolling 24-hour API call budget allows a call and records the request timestamp.
    /// </summary>
    private void AcquireApiCallQuota()
    {
        DateTimeOffset now = this._timeProvider.GetUtcNow();
        lock (this._quotaLock)
        {
            this.PruneExpiredEntries(now);
            int limit = ComputeApiCallLimit(this._userImpressions);
            if (this._apiCallTimestamps.Count >= limit)
            {
                throw new InvalidOperationException($"Threads 24-hour API call quota exhausted ({this._apiCallTimestamps.Count}/{limit}).");
            }

            this._apiCallTimestamps.Enqueue(now);
        }
    }

    /// <summary>
    /// Verifies that the rolling 24-hour publish quota of 250 posts has not been exhausted.
    /// </summary>
    private void EnsureCanPublishPost()
    {
        DateTimeOffset now = this._timeProvider.GetUtcNow();
        lock (this._quotaLock)
        {
            this.PruneExpiredEntries(now);
            if (this._postTimestamps.Count >= MaxPostsPer24Hours)
            {
                throw new InvalidOperationException($"Threads 24-hour publishing quota exhausted ({this._postTimestamps.Count}/{MaxPostsPer24Hours}).");
            }
        }
    }

    /// <summary>
    /// Records a successfully published post against the rolling 24-hour publish quota.
    /// </summary>
    private void RecordPublishedPost()
    {
        DateTimeOffset now = this._timeProvider.GetUtcNow();
        lock (this._quotaLock)
        {
            this.PruneExpiredEntries(now);
            this._postTimestamps.Enqueue(now);
        }
    }

    /// <summary>
    /// Removes timestamps older than 24 hours from both quota queues. Caller must hold <see cref="_quotaLock"/>.
    /// </summary>
    /// <param name="now">The current UTC timestamp.</param>
    private void PruneExpiredEntries(DateTimeOffset now)
    {
        DateTimeOffset cutoff = now - _quotaWindow;
        while (this._postTimestamps.Count > 0 && this._postTimestamps.Peek() <= cutoff)
        {
            _ = this._postTimestamps.Dequeue();
        }

        while (this._apiCallTimestamps.Count > 0 && this._apiCallTimestamps.Peek() <= cutoff)
        {
            _ = this._apiCallTimestamps.Dequeue();
        }
    }

    /// <summary>
    /// Validates that a Threads API endpoint URI is absolute and uses HTTPS unless loopback testing is enabled.
    /// </summary>
    /// <param name="candidate">The candidate URI.</param>
    /// <param name="allowLoopbackForTesting">Whether loopback test servers are allowed.</param>
    /// <param name="paramName">The parameter name used in validation exceptions.</param>
    /// <returns>The validated URI.</returns>
    private static Uri ValidateEndpointUri(Uri candidate, bool allowLoopbackForTesting, string paramName)
    {
        ArgumentNullException.ThrowIfNull(candidate, paramName);
        if (!candidate.IsAbsoluteUri)
        {
            throw new ArgumentException("Threads API endpoint URI must be absolute.", paramName);
        }

        if (!allowLoopbackForTesting || !candidate.IsLoopback)
        {
            if (!string.Equals(candidate.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
            {
                throw new ArgumentException("Threads API endpoint URI must use HTTPS.", paramName);
            }
        }

        return candidate;
    }

    /// <summary>
    /// Ensures a URI ends with a trailing slash.
    /// </summary>
    /// <param name="uri">The URI to normalize.</param>
    /// <returns>The normalized URI ending with <c>'/'</c>.</returns>
    private static Uri EnsureTrailingSlash(Uri uri)
    {
        string text = uri.ToString();
        return text.EndsWith('/') ? uri : new Uri(text + "/");
    }
}
