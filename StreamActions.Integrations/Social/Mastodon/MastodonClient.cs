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

using StreamActions.Common;
using StreamActions.Common.Attributes;
using System.Collections.Specialized;
using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace StreamActions.Integrations.Social.Mastodon;

/// <summary>
/// Client for Mastodon REST APIs supporting OAuth metadata discovery, dynamic app registration,
/// instance limit inspection, media uploads, idempotent status creation, visibility-safe polling,
/// reblog verification, account lookup, and rate-limit header parsing.
/// </summary>
[DocParser("Mastodon Client API Intro", 297, "https://docs.joinmastodon.org/client/intro/", "mastodon/MastodonParser")]
[DocParser("Mastodon OAuth Scopes", 297, "https://docs.joinmastodon.org/api/oauth-scopes/", "mastodon/MastodonParser")]
[DocParser("Mastodon OAuth Spec", 297, "https://docs.joinmastodon.org/spec/oauth/", "mastodon/MastodonParser")]
[DocParser("Mastodon API Methods", 297, "https://docs.joinmastodon.org/methods/statuses/", "mastodon/MastodonParser")]
[DocParser("Mastodon Apps API", 297, "https://docs.joinmastodon.org/methods/apps/", "mastodon/MastodonParser")]
[DocParser("Mastodon Instance API", 297, "https://docs.joinmastodon.org/methods/instance/", "mastodon/MastodonParser")]
[DocParser("Mastodon Media API", 297, "https://docs.joinmastodon.org/methods/media/", "mastodon/MastodonParser")]
[DocParser("Mastodon Accounts API", 297, "https://docs.joinmastodon.org/methods/accounts/", "mastodon/MastodonParser")]
[DocParser("Mastodon Notifications API", 297, "https://docs.joinmastodon.org/methods/notifications/", "mastodon/MastodonParser")]
public sealed partial class MastodonClient
{
    /// <summary>
    /// Default OAuth scopes requested during dynamic Mastodon application registration.
    /// </summary>
    public const string DefaultOAuthScopes = "write:statuses write:media read:accounts read:statuses read:notifications";

    /// <summary>
    /// Default maximum character limit assumed when <c>/api/v2/instance</c> does not specify a value.
    /// </summary>
    public const int DefaultMaxCharacters = 500;

    /// <summary>
    /// Maximum number of statuses requested per page from Mastodon timeline endpoints.
    /// </summary>
    public const int MaxStatusesPerPage = 40;

    /// <summary>
    /// Default Mastodon API rate-limit ceiling per 5-minute window.
    /// </summary>
    public const int DefaultRateLimitRequests = 300;

    /// <summary>
    /// Default Mastodon API rate-limit rolling window duration (5 minutes).
    /// </summary>
    public static readonly TimeSpan DefaultRateLimitWindow = TimeSpan.FromMinutes(5);

    /// <summary>
    /// HTTP header carrying the caller-supplied idempotency key for status creation.
    /// </summary>
    public const string IdempotencyKeyHeader = "Idempotency-Key";

    /// <summary>
    /// HTTP header carrying the total rate-limit ceiling for the current window.
    /// </summary>
    public const string RateLimitLimitHeader = "X-RateLimit-Limit";

    /// <summary>
    /// HTTP header carrying the remaining request allowance for the current window.
    /// </summary>
    public const string RateLimitRemainingHeader = "X-RateLimit-Remaining";

    /// <summary>
    /// HTTP header carrying the UTC timestamp when the rate-limit window resets.
    /// </summary>
    public const string RateLimitResetHeader = "X-RateLimit-Reset";

    /// <summary>
    /// JSON serializer options omitting null values for outgoing payloads.
    /// </summary>
    private static readonly JsonSerializerOptions _jsonOptions = new()
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    /// <summary>
    /// Caller-owned HTTP client used for outgoing requests.
    /// </summary>
    private readonly HttpClient _httpClient;

    /// <summary>
    /// Most recently parsed rate-limit snapshot observed across API calls.
    /// </summary>
    private MastodonRateLimitInfo? _lastRateLimit;

    /// <summary>
    /// Initializes a new instance of the <see cref="MastodonClient"/> class.
    /// </summary>
    /// <param name="httpClient">The HTTP client instance used for outbound requests.</param>
    /// <param name="instanceUri">The HTTPS base URI of the target Mastodon instance.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="httpClient"/> or <paramref name="instanceUri"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">Thrown when <paramref name="instanceUri"/> is not HTTPS or points to a local or private host.</exception>
    public MastodonClient(HttpClient httpClient, Uri instanceUri)
        : this(httpClient, instanceUri, allowLoopbackForTesting: false)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="MastodonClient"/> class with optional loopback support for offline tests.
    /// </summary>
    /// <param name="httpClient">The HTTP client instance used for outbound requests.</param>
    /// <param name="instanceUri">The base URI of the target Mastodon instance.</param>
    /// <param name="allowLoopbackForTesting">When <see langword="true"/>, allows loopback test servers while still validating absolute URIs.</param>
    internal MastodonClient(HttpClient httpClient, Uri instanceUri, bool allowLoopbackForTesting)
    {
        ArgumentNullException.ThrowIfNull(httpClient);

        this._httpClient = httpClient;
        this.InstanceUri = ValidateInstanceUri(instanceUri, allowLoopbackForTesting);
    }

    /// <summary>
    /// Gets the validated Mastodon instance base URI ending with a trailing slash.
    /// </summary>
    public Uri InstanceUri { get; }

    /// <summary>
    /// Gets the most recent <see cref="MastodonRateLimitInfo"/> snapshot observed from server responses, if any.
    /// </summary>
    public MastodonRateLimitInfo? LastRateLimit => Volatile.Read(ref this._lastRateLimit);

    /// <summary>
    /// Validates that <paramref name="instanceUri"/> is an absolute HTTPS URI targeting a non-local public host.
    /// </summary>
    /// <param name="instanceUri">The candidate instance URI.</param>
    /// <param name="allowLoopbackForTesting">When <see langword="true"/>, allows loopback hosts for offline tests.</param>
    /// <returns>The normalized instance base URI ending with <c>'/'</c>.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="instanceUri"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">Thrown when the URI is not absolute, embeds user info, uses a non-HTTPS scheme, or targets a local or private host.</exception>
    public static Uri ValidateInstanceUri(Uri instanceUri, bool allowLoopbackForTesting = false)
    {
        ArgumentNullException.ThrowIfNull(instanceUri);

        if (!instanceUri.IsAbsoluteUri)
        {
            throw new ArgumentException("Mastodon instance URI must be absolute.", nameof(instanceUri));
        }

        if (!string.IsNullOrEmpty(instanceUri.UserInfo))
        {
            throw new ArgumentException("Mastodon instance URI must not include user information.", nameof(instanceUri));
        }

        bool isLoopbackHost = instanceUri.IsLoopback;
        if (!allowLoopbackForTesting || !isLoopbackHost)
        {
            if (!string.Equals(instanceUri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
            {
                throw new ArgumentException("Mastodon instance URI must use HTTPS.", nameof(instanceUri));
            }

            if (IsLocalOrPrivateHost(instanceUri.DnsSafeHost) || isLoopbackHost)
            {
                throw new ArgumentException("Mastodon instance URI must not target a local or private host.", nameof(instanceUri));
            }
        }

        UriBuilder builder = new(instanceUri.Scheme, instanceUri.Host, instanceUri.Port, "/");
        return builder.Uri;
    }

    /// <summary>
    /// Determines whether a Mastodon visibility string represents a publicly readable post (<c>public</c> or <c>unlisted</c>).
    /// Rejects <c>private</c>, <c>direct</c>, blank, and unrecognized values so non-public posts and DMs never leak.
    /// </summary>
    /// <param name="visibility">The visibility string returned by Mastodon.</param>
    /// <returns><see langword="true"/> when <paramref name="visibility"/> is <c>public</c> or <c>unlisted</c>; otherwise <see langword="false"/>.</returns>
    public static bool IsPublicOrUnlisted(string? visibility) =>
        string.Equals(visibility, "public", StringComparison.OrdinalIgnoreCase)
        || string.Equals(visibility, "unlisted", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Deterministically truncates status text to at most <paramref name="maxCharacters"/> extended grapheme clusters
    /// without splitting surrogate pairs or combining sequences.
    /// </summary>
    /// <param name="text">The input status text.</param>
    /// <param name="maxCharacters">The maximum allowed character count.</param>
    /// <returns>The original text if it fits, or a deterministically truncated string.</returns>
    public static string TruncateStatusText(string? text, int maxCharacters = DefaultMaxCharacters)
    {
        if (string.IsNullOrEmpty(text) || maxCharacters <= 0)
        {
            return string.Empty;
        }

        StringInfo info = new(text);
        return info.LengthInTextElements <= maxCharacters
            ? text
            : maxCharacters == 1
            ? info.SubstringByTextElements(0, 1)
            : string.Concat(info.SubstringByTextElements(0, maxCharacters - 1), "…");
    }

    /// <summary>
    /// Strips HTML markup from a Mastodon status body and decodes HTML entities into normalized plain text.
    /// </summary>
    /// <param name="html">The HTML status content returned by Mastodon.</param>
    /// <returns>The plain-text content, or <see cref="string.Empty"/> when <paramref name="html"/> is blank.</returns>
    public static string StripHtml(string? html)
    {
        if (string.IsNullOrWhiteSpace(html))
        {
            return string.Empty;
        }

        string withLineBreaks = HtmlBreakRegex().Replace(html, " ");
        string stripped = HtmlTagRegex().Replace(withLineBreaks, string.Empty);
        string decoded = WebUtility.HtmlDecode(stripped);
        return WhitespaceRegex().Replace(decoded, " ").Trim();
    }

    /// <summary>
    /// Parses Mastodon rate-limit headers from an HTTP response.
    /// </summary>
    /// <param name="headers">The HTTP response headers to inspect.</param>
    /// <returns>A <see cref="MastodonRateLimitInfo"/> snapshot containing any parsed values.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="headers"/> is <see langword="null"/>.</exception>
    public static MastodonRateLimitInfo ParseRateLimitHeaders(HttpResponseHeaders headers)
    {
        ArgumentNullException.ThrowIfNull(headers);

        int? limit = TryParseIntHeader(headers, RateLimitLimitHeader);
        int? remaining = TryParseIntHeader(headers, RateLimitRemainingHeader);
        DateTimeOffset? resetAtUtc = TryParseDateHeader(headers, RateLimitResetHeader);

        return new MastodonRateLimitInfo(limit, remaining, resetAtUtc);
    }

    /// <summary>
    /// Discovers OAuth 2.0 server metadata from <c>GET /.well-known/oauth-authorization-server</c>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Possible HTTP status codes include: <c>200 OK</c> on success, <c>404 Not Found</c> on instances without metadata discovery,
    /// <c>429 Too Many Requests</c> when rate limited, and <c>5xx</c> for transient server failures.
    /// </para>
    /// </remarks>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The parsed <see cref="MastodonOAuthMetadata"/> wrapped in <see cref="MastodonApiResponse{T}"/>.</returns>
    public async Task<MastodonApiResponse<MastodonOAuthMetadata>> DiscoverOAuthMetadataAsync(
        CancellationToken cancellationToken = default)
    {
        Uri endpoint = Util.BuildUri(new Uri(this.InstanceUri, ".well-known/oauth-authorization-server"));
        using HttpRequestMessage request = new(HttpMethod.Get, endpoint);
        using HttpResponseMessage response = await this._httpClient.SendAsync(request, cancellationToken).ConfigureAwait(false);
        MastodonRateLimitInfo rateLimit = this.CaptureRateLimit(response.Headers);
        _ = response.EnsureSuccessStatusCode();

        MastodonOAuthMetadata? payload = await response.Content
            .ReadFromJsonAsync<MastodonOAuthMetadata>(_jsonOptions, cancellationToken)
            .ConfigureAwait(false);

        return new MastodonApiResponse<MastodonOAuthMetadata>(
            payload ?? throw new InvalidOperationException("Mastodon returned empty OAuth metadata."),
            response.StatusCode,
            rateLimit);
    }

    /// <summary>
    /// Dynamically registers an OAuth application via <c>POST /api/v1/apps</c>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Defaults <see cref="MastodonAppRegistrationRequest.Scopes"/> to <see cref="DefaultOAuthScopes"/> when omitted.
    /// Possible HTTP status codes include: <c>200 OK</c> on success, <c>422 Unprocessable Entity</c> for invalid parameters,
    /// <c>429 Too Many Requests</c> when rate limited, and <c>5xx</c> for transient server failures.
    /// </para>
    /// </remarks>
    /// <param name="registrationRequest">The app registration details.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The registered <see cref="MastodonAppRegistration"/> wrapped in <see cref="MastodonApiResponse{T}"/>.</returns>
    public async Task<MastodonApiResponse<MastodonAppRegistration>> RegisterAppAsync(
        MastodonAppRegistrationRequest registrationRequest,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(registrationRequest);
        ArgumentException.ThrowIfNullOrWhiteSpace(registrationRequest.ClientName);
        ArgumentException.ThrowIfNullOrWhiteSpace(registrationRequest.RedirectUris);

        MastodonAppRegistrationRequest normalized = registrationRequest with
        {
            ClientName = registrationRequest.ClientName.Trim(),
            RedirectUris = registrationRequest.RedirectUris.Trim(),
            Scopes = string.IsNullOrWhiteSpace(registrationRequest.Scopes)
                ? DefaultOAuthScopes
                : registrationRequest.Scopes.Trim()
        };

        Uri endpoint = Util.BuildUri(new Uri(this.InstanceUri, "api/v1/apps"));
        using HttpRequestMessage request = new(HttpMethod.Post, endpoint)
        {
            Content = JsonContent.Create(normalized, options: _jsonOptions)
        };

        using HttpResponseMessage response = await this._httpClient.SendAsync(request, cancellationToken).ConfigureAwait(false);
        MastodonRateLimitInfo rateLimit = this.CaptureRateLimit(response.Headers);
        _ = response.EnsureSuccessStatusCode();

        MastodonAppRegistration? payload = await response.Content
            .ReadFromJsonAsync<MastodonAppRegistration>(_jsonOptions, cancellationToken)
            .ConfigureAwait(false);

        return new MastodonApiResponse<MastodonAppRegistration>(
            payload ?? throw new InvalidOperationException("Mastodon returned empty app registration data."),
            response.StatusCode,
            rateLimit);
    }

    /// <summary>
    /// Retrieves instance capabilities and status limits from <c>GET /api/v2/instance</c>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Possible HTTP status codes include: <c>200 OK</c> on success, <c>404 Not Found</c> on legacy instances lacking v2 metadata,
    /// <c>429 Too Many Requests</c> when rate limited, and <c>5xx</c> for transient server failures.
    /// </para>
    /// </remarks>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The parsed <see cref="MastodonInstanceInfo"/> wrapped in <see cref="MastodonApiResponse{T}"/>.</returns>
    public async Task<MastodonApiResponse<MastodonInstanceInfo>> GetInstanceInfoAsync(
        CancellationToken cancellationToken = default)
    {
        Uri endpoint = Util.BuildUri(new Uri(this.InstanceUri, "api/v2/instance"));
        using HttpRequestMessage request = new(HttpMethod.Get, endpoint);
        using HttpResponseMessage response = await this._httpClient.SendAsync(request, cancellationToken).ConfigureAwait(false);
        MastodonRateLimitInfo rateLimit = this.CaptureRateLimit(response.Headers);
        _ = response.EnsureSuccessStatusCode();

        MastodonInstanceInfo? payload = await response.Content
            .ReadFromJsonAsync<MastodonInstanceInfo>(_jsonOptions, cancellationToken)
            .ConfigureAwait(false);

        return new MastodonApiResponse<MastodonInstanceInfo>(
            payload ?? throw new InvalidOperationException("Mastodon returned empty instance metadata."),
            response.StatusCode,
            rateLimit);
    }

    /// <summary>
    /// Uploads a media file with optional alt-text description via <c>POST /api/v2/media</c>,
    /// handling both synchronous <c>200 OK</c> and asynchronous <c>202 Accepted</c> responses.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Possible HTTP status codes include: <c>200 OK</c> when processing completed immediately,
    /// <c>202 Accepted</c> when asynchronous processing is pending, <c>401 Unauthorized</c> for invalid tokens,
    /// <c>413 Payload Too Large</c> for oversized uploads, <c>422 Unprocessable Entity</c> for invalid media,
    /// <c>429 Too Many Requests</c> when rate limited, and <c>5xx</c> for transient server failures.
    /// </para>
    /// </remarks>
    /// <param name="accessToken">The OAuth bearer token with <c>write:media</c> scope.</param>
    /// <param name="content">The raw media bytes.</param>
    /// <param name="fileName">The file name reported in the multipart form upload.</param>
    /// <param name="contentType">The MIME content type of the media file.</param>
    /// <param name="description">Optional alt-text description for accessibility.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The parsed <see cref="MastodonMediaUploadResult"/>.</returns>
    public async Task<MastodonMediaUploadResult> UploadMediaAsync(
        string accessToken,
        byte[] content,
        string fileName,
        string contentType,
        string? description = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(accessToken);
        ArgumentNullException.ThrowIfNull(content);
        if (content.Length == 0)
        {
            throw new ArgumentException("Media content must not be empty.", nameof(content));
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(fileName);
        ArgumentException.ThrowIfNullOrWhiteSpace(contentType);

        Uri endpoint = Util.BuildUri(new Uri(this.InstanceUri, "api/v2/media"));
        using MultipartFormDataContent form = [];
        using ByteArrayContent fileContent = new(content);
        fileContent.Headers.ContentType = MediaTypeHeaderValue.Parse(contentType.Trim());
        form.Add(fileContent, "file", fileName.Trim());

        using StringContent? descriptionContent = string.IsNullOrWhiteSpace(description)
            ? null
            : new StringContent(description.Trim(), Encoding.UTF8);
        if (descriptionContent is not null)
        {
            form.Add(descriptionContent, "description");
        }

        using HttpRequestMessage request = new(HttpMethod.Post, endpoint)
        {
            Content = form
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken.Trim());

        using HttpResponseMessage response = await this._httpClient.SendAsync(request, cancellationToken).ConfigureAwait(false);
        MastodonRateLimitInfo rateLimit = this.CaptureRateLimit(response.Headers);
        _ = response.EnsureSuccessStatusCode();

        MastodonMediaAttachment? attachment = await response.Content
            .ReadFromJsonAsync<MastodonMediaAttachment>(_jsonOptions, cancellationToken)
            .ConfigureAwait(false);

        return new MastodonMediaUploadResult(
            attachment,
            response.StatusCode == HttpStatusCode.Accepted,
            rateLimit);
    }

    /// <summary>
    /// Publishes a new status via <c>POST /api/v1/statuses</c> with an <c>Idempotency-Key</c> header
    /// and deterministic truncation to <paramref name="maxCharacters"/>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Possible HTTP status codes include: <c>200 OK</c> on success, <c>401 Unauthorized</c> for invalid tokens,
    /// <c>422 Unprocessable Entity</c> for validation failures, <c>429 Too Many Requests</c> when rate limited,
    /// and <c>5xx</c> for transient server failures.
    /// </para>
    /// </remarks>
    /// <param name="accessToken">The OAuth bearer token with <c>write:statuses</c> scope.</param>
    /// <param name="statusRequest">The status creation parameters.</param>
    /// <param name="maxCharacters">The instance maximum character limit (defaults to <see cref="DefaultMaxCharacters"/>).</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The created <see cref="MastodonStatus"/> wrapped in <see cref="MastodonApiResponse{T}"/>.</returns>
    public async Task<MastodonApiResponse<MastodonStatus>> CreateStatusAsync(
        string accessToken,
        MastodonCreateStatusRequest statusRequest,
        int maxCharacters = DefaultMaxCharacters,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(accessToken);
        ArgumentNullException.ThrowIfNull(statusRequest);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxCharacters);

        string truncatedText = TruncateStatusText(statusRequest.Status, maxCharacters);
        bool hasMedia = statusRequest.MediaIds is { Count: > 0 };
        if (string.IsNullOrWhiteSpace(truncatedText) && !hasMedia)
        {
            throw new ArgumentException("Status text or at least one media attachment is required.", nameof(statusRequest));
        }

        string idempotencyKey = string.IsNullOrWhiteSpace(statusRequest.IdempotencyKey)
            ? Guid.NewGuid().ToString("N")
            : statusRequest.IdempotencyKey.Trim();

        MastodonCreateStatusPayload payload = new()
        {
            Status = truncatedText,
            Visibility = string.IsNullOrWhiteSpace(statusRequest.Visibility) ? "public" : statusRequest.Visibility.Trim(),
            SpoilerText = string.IsNullOrWhiteSpace(statusRequest.SpoilerText) ? null : statusRequest.SpoilerText.Trim(),
            Sensitive = statusRequest.Sensitive,
            MediaIds = hasMedia ? statusRequest.MediaIds : null,
            Language = string.IsNullOrWhiteSpace(statusRequest.Language) ? null : statusRequest.Language.Trim(),
            InReplyToId = string.IsNullOrWhiteSpace(statusRequest.InReplyToId) ? null : statusRequest.InReplyToId.Trim()
        };

        Uri endpoint = Util.BuildUri(new Uri(this.InstanceUri, "api/v1/statuses"));
        using HttpRequestMessage request = new(HttpMethod.Post, endpoint)
        {
            Content = JsonContent.Create(payload, options: _jsonOptions)
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken.Trim());
        _ = request.Headers.TryAddWithoutValidation(IdempotencyKeyHeader, idempotencyKey);

        using HttpResponseMessage response = await this._httpClient.SendAsync(request, cancellationToken).ConfigureAwait(false);
        MastodonRateLimitInfo rateLimit = this.CaptureRateLimit(response.Headers);
        _ = response.EnsureSuccessStatusCode();

        MastodonStatus? created = await response.Content
            .ReadFromJsonAsync<MastodonStatus>(_jsonOptions, cancellationToken)
            .ConfigureAwait(false);

        return new MastodonApiResponse<MastodonStatus>(
            created ?? throw new InvalidOperationException("Mastodon returned an empty status creation response."),
            response.StatusCode,
            rateLimit);
    }

    /// <summary>
    /// Fetches an account's recent original statuses via <c>GET /api/v1/accounts/{id}/statuses</c>
    /// with <c>exclude_replies=true</c> and <c>exclude_reblogs=true</c>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Possible HTTP status codes include: <c>200 OK</c> on success, <c>401 Unauthorized</c> for invalid tokens,
    /// <c>404 Not Found</c> for unknown accounts, <c>429 Too Many Requests</c> when rate limited,
    /// and <c>5xx</c> for transient server failures.
    /// </para>
    /// </remarks>
    /// <param name="accessToken">The OAuth bearer token with <c>read:statuses</c> scope.</param>
    /// <param name="accountId">The Mastodon account identifier.</param>
    /// <param name="minId">Optional lower-bound cursor returning statuses newer than this ID in ascending proximity.</param>
    /// <param name="sinceId">Optional lower-bound cursor returning the newest statuses after this ID.</param>
    /// <param name="limit">Maximum number of statuses to fetch (must be between <c>1</c> and <see cref="MaxStatusesPerPage"/>).</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The fetched list of <see cref="MastodonStatus"/> items wrapped in <see cref="MastodonApiResponse{T}"/>.</returns>
    public async Task<MastodonApiResponse<IReadOnlyList<MastodonStatus>>> GetAccountStatusesAsync(
        string accessToken,
        string accountId,
        string? minId = null,
        string? sinceId = null,
        int limit = 20,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(accessToken);
        ArgumentException.ThrowIfNullOrWhiteSpace(accountId);
        if (limit is < 1 or > MaxStatusesPerPage)
        {
            throw new ArgumentOutOfRangeException(nameof(limit), limit, $"Limit must be between 1 and {MaxStatusesPerPage}.");
        }

        NameValueCollection query = new()
        {
            ["exclude_replies"] = "true",
            ["exclude_reblogs"] = "true",
            ["limit"] = limit.ToString(CultureInfo.InvariantCulture)
        };

        if (!string.IsNullOrWhiteSpace(minId))
        {
            query["min_id"] = minId.Trim();
        }

        if (!string.IsNullOrWhiteSpace(sinceId))
        {
            query["since_id"] = sinceId.Trim();
        }

        Uri endpoint = Util.BuildUri(new Uri(this.InstanceUri, $"api/v1/accounts/{Uri.EscapeDataString(accountId.Trim())}/statuses"), query);
        using HttpRequestMessage request = new(HttpMethod.Get, endpoint);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken.Trim());

        using HttpResponseMessage response = await this._httpClient.SendAsync(request, cancellationToken).ConfigureAwait(false);
        MastodonRateLimitInfo rateLimit = this.CaptureRateLimit(response.Headers);
        _ = response.EnsureSuccessStatusCode();

        List<MastodonStatus>? statuses = await response.Content
            .ReadFromJsonAsync<List<MastodonStatus>>(_jsonOptions, cancellationToken)
            .ConfigureAwait(false);

        return new MastodonApiResponse<IReadOnlyList<MastodonStatus>>(
            statuses ?? [],
            response.StatusCode,
            rateLimit);
    }

    /// <summary>
    /// Fetches notifications from <c>GET /api/v1/notifications</c> filtered by the specified <paramref name="types"/>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Possible HTTP status codes include: <c>200 OK</c> on success, <c>400 Bad Request</c> or <c>422 Unprocessable Entity</c>
    /// when an older instance rejects unsupported types such as <c>quote</c>, <c>401 Unauthorized</c> for invalid tokens,
    /// <c>429 Too Many Requests</c> when rate limited, and <c>5xx</c> for transient server failures.
    /// </para>
    /// </remarks>
    /// <param name="accessToken">The OAuth bearer token with <c>read:notifications</c> scope.</param>
    /// <param name="types">Optional notification types sent as repeated <c>types[]</c> query parameters.</param>
    /// <param name="minId">Optional lower-bound notification cursor.</param>
    /// <param name="sinceId">Optional lower-bound notification cursor returning newest items.</param>
    /// <param name="limit">Maximum number of notifications to fetch (between <c>1</c> and <see cref="MaxStatusesPerPage"/>).</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The fetched list of <see cref="MastodonNotification"/> items wrapped in <see cref="MastodonApiResponse{T}"/>.</returns>
    public async Task<MastodonApiResponse<IReadOnlyList<MastodonNotification>>> GetNotificationsAsync(
        string accessToken,
        IEnumerable<string>? types = null,
        string? minId = null,
        string? sinceId = null,
        int limit = 20,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(accessToken);
        if (limit is < 1 or > MaxStatusesPerPage)
        {
            throw new ArgumentOutOfRangeException(nameof(limit), limit, $"Limit must be between 1 and {MaxStatusesPerPage}.");
        }

        NameValueCollection query = new()
        {
            ["limit"] = limit.ToString(CultureInfo.InvariantCulture)
        };

        if (types is not null)
        {
            foreach (string type in types)
            {
                if (!string.IsNullOrWhiteSpace(type))
                {
                    query.Add("types[]", type.Trim());
                }
            }
        }

        if (!string.IsNullOrWhiteSpace(minId))
        {
            query["min_id"] = minId.Trim();
        }

        if (!string.IsNullOrWhiteSpace(sinceId))
        {
            query["since_id"] = sinceId.Trim();
        }

        Uri endpoint = Util.BuildUri(new Uri(this.InstanceUri, "api/v1/notifications"), query);
        using HttpRequestMessage request = new(HttpMethod.Get, endpoint);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken.Trim());

        using HttpResponseMessage response = await this._httpClient.SendAsync(request, cancellationToken).ConfigureAwait(false);
        MastodonRateLimitInfo rateLimit = this.CaptureRateLimit(response.Headers);
        _ = response.EnsureSuccessStatusCode();

        List<MastodonNotification>? notifications = await response.Content
            .ReadFromJsonAsync<List<MastodonNotification>>(_jsonOptions, cancellationToken)
            .ConfigureAwait(false);

        return new MastodonApiResponse<IReadOnlyList<MastodonNotification>>(
            notifications ?? [],
            response.StatusCode,
            rateLimit);
    }

    /// <summary>
    /// Lists accounts that reblogged a status via <c>GET /api/v1/statuses/{id}/reblogged_by</c>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Possible HTTP status codes include: <c>200 OK</c> on success, <c>401 Unauthorized</c> for invalid tokens,
    /// <c>404 Not Found</c> for unknown or inaccessible statuses, <c>429 Too Many Requests</c> when rate limited,
    /// and <c>5xx</c> for transient server failures.
    /// </para>
    /// </remarks>
    /// <param name="accessToken">The OAuth bearer token with <c>read:statuses</c> scope.</param>
    /// <param name="statusId">The status identifier to inspect.</param>
    /// <param name="limit">Maximum number of accounts to return (between <c>1</c> and <c>80</c>).</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The list of accounts that reblogged the status wrapped in <see cref="MastodonApiResponse{T}"/>.</returns>
    public async Task<MastodonApiResponse<IReadOnlyList<MastodonAccount>>> GetStatusRebloggedByAsync(
        string accessToken,
        string statusId,
        int limit = 40,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(accessToken);
        ArgumentException.ThrowIfNullOrWhiteSpace(statusId);
        if (limit is < 1 or > 80)
        {
            throw new ArgumentOutOfRangeException(nameof(limit), limit, "Limit must be between 1 and 80.");
        }

        NameValueCollection query = new()
        {
            ["limit"] = limit.ToString(CultureInfo.InvariantCulture)
        };

        Uri endpoint = Util.BuildUri(new Uri(this.InstanceUri, $"api/v1/statuses/{Uri.EscapeDataString(statusId.Trim())}/reblogged_by"), query);
        using HttpRequestMessage request = new(HttpMethod.Get, endpoint);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken.Trim());

        using HttpResponseMessage response = await this._httpClient.SendAsync(request, cancellationToken).ConfigureAwait(false);
        MastodonRateLimitInfo rateLimit = this.CaptureRateLimit(response.Headers);
        _ = response.EnsureSuccessStatusCode();

        List<MastodonAccount>? accounts = await response.Content
            .ReadFromJsonAsync<List<MastodonAccount>>(_jsonOptions, cancellationToken)
            .ConfigureAwait(false);

        return new MastodonApiResponse<IReadOnlyList<MastodonAccount>>(
            accounts ?? [],
            response.StatusCode,
            rateLimit);
    }

    /// <summary>
    /// Resolves a Mastodon handle via <c>GET /api/v1/accounts/lookup?acct=...</c>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Returns <see langword="null"/> when the instance responds with <c>404 Not Found</c>.
    /// Other possible HTTP status codes include: <c>200 OK</c> on success, <c>401 Unauthorized</c> for invalid tokens,
    /// <c>429 Too Many Requests</c> when rate limited, and <c>5xx</c> for transient server failures.
    /// </para>
    /// </remarks>
    /// <param name="accessToken">The OAuth bearer token with <c>read:accounts</c> scope.</param>
    /// <param name="acct">The WebFinger handle or username to look up.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The resolved <see cref="MastodonAccount"/>, or <see langword="null"/> when not found.</returns>
    public async Task<MastodonApiResponse<MastodonAccount?>> LookupAccountAsync(
        string accessToken,
        string acct,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(accessToken);
        ArgumentException.ThrowIfNullOrWhiteSpace(acct);

        NameValueCollection query = new()
        {
            ["acct"] = acct.Trim().TrimStart('@')
        };

        Uri endpoint = Util.BuildUri(new Uri(this.InstanceUri, "api/v1/accounts/lookup"), query);
        using HttpRequestMessage request = new(HttpMethod.Get, endpoint);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken.Trim());

        using HttpResponseMessage response = await this._httpClient.SendAsync(request, cancellationToken).ConfigureAwait(false);
        MastodonRateLimitInfo rateLimit = this.CaptureRateLimit(response.Headers);

        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            return new MastodonApiResponse<MastodonAccount?>(null, response.StatusCode, rateLimit);
        }

        _ = response.EnsureSuccessStatusCode();

        MastodonAccount? account = await response.Content
            .ReadFromJsonAsync<MastodonAccount>(_jsonOptions, cancellationToken)
            .ConfigureAwait(false);

        return new MastodonApiResponse<MastodonAccount?>(account, response.StatusCode, rateLimit);
    }

    /// <summary>
    /// Stores and returns the parsed rate-limit snapshot from <paramref name="headers"/>.
    /// </summary>
    /// <param name="headers">The HTTP response headers.</param>
    /// <returns>The parsed <see cref="MastodonRateLimitInfo"/>.</returns>
    private MastodonRateLimitInfo CaptureRateLimit(HttpResponseHeaders headers)
    {
        MastodonRateLimitInfo info = ParseRateLimitHeaders(headers);
        Volatile.Write(ref this._lastRateLimit, info);
        return info;
    }

    /// <summary>
    /// Attempts to parse an integer header value.
    /// </summary>
    /// <param name="headers">The HTTP response headers.</param>
    /// <param name="name">The header name to read.</param>
    /// <returns>The parsed integer value, or <see langword="null"/> when absent or invalid.</returns>
    private static int? TryParseIntHeader(HttpResponseHeaders headers, string name)
    {
        if (headers.TryGetValues(name, out IEnumerable<string>? values))
        {
            string? raw = values.FirstOrDefault();
            if (int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed))
            {
                return parsed;
            }
        }

        return null;
    }

    /// <summary>
    /// Attempts to parse an ISO-8601 UTC timestamp header value.
    /// </summary>
    /// <param name="headers">The HTTP response headers.</param>
    /// <param name="name">The header name to read.</param>
    /// <returns>The parsed UTC timestamp, or <see langword="null"/> when absent or invalid.</returns>
    private static DateTimeOffset? TryParseDateHeader(HttpResponseHeaders headers, string name)
    {
        if (headers.TryGetValues(name, out IEnumerable<string>? values))
        {
            string? raw = values.FirstOrDefault();
            if (DateTimeOffset.TryParse(
                raw,
                CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
                out DateTimeOffset parsed))
            {
                return parsed;
            }
        }

        return null;
    }

    /// <summary>
    /// Determines whether a host name or IP literal refers to a local, loopback, link-local, or private network address.
    /// </summary>
    /// <param name="host">The DNS-safe host name extracted from a URI.</param>
    /// <returns><see langword="true"/> when the host is local or private; otherwise <see langword="false"/>.</returns>
    private static bool IsLocalOrPrivateHost(string host)
    {
        if (string.IsNullOrWhiteSpace(host))
        {
            return true;
        }

        string normalized = host.Trim().Trim('[', ']');
        if (string.Equals(normalized, "localhost", StringComparison.OrdinalIgnoreCase)
            || normalized.EndsWith(".localhost", StringComparison.OrdinalIgnoreCase)
            || normalized.EndsWith(".local", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (IPAddress.TryParse(normalized, out IPAddress? ip))
        {
            if (ip.IsIPv4MappedToIPv6)
            {
                ip = ip.MapToIPv4();
            }

            if (IPAddress.IsLoopback(ip) || ip.Equals(IPAddress.Any) || ip.Equals(IPAddress.IPv6Any))
            {
                return true;
            }

            byte[] bytes = ip.GetAddressBytes();
            if (ip.AddressFamily == AddressFamily.InterNetwork)
            {
                return bytes[0] == 10
                    || (bytes[0] == 172 && bytes[1] is >= 16 and <= 31)
                    || (bytes[0] == 192 && bytes[1] == 168)
                    || (bytes[0] == 169 && bytes[1] == 254);
            }

            if (ip.AddressFamily == AddressFamily.InterNetworkV6)
            {
                return (bytes[0] & 0xFE) == 0xFC
                    || (bytes[0] == 0xFE && (bytes[1] & 0xC0) == 0x80);
            }
        }

        return false;
    }

    /// <summary>
    /// Matches HTML break and paragraph tags for plain-text conversion.
    /// </summary>
    /// <returns>A compiled regular expression matching break and paragraph tags.</returns>
    [GeneratedRegex(@"<\s*(?:br\s*/?|/p)\s*>", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex HtmlBreakRegex();

    /// <summary>
    /// Matches HTML tags removed when normalizing Mastodon status bodies.
    /// </summary>
    /// <returns>A compiled regular expression matching HTML tags.</returns>
    [GeneratedRegex(@"<[^>]+>", RegexOptions.CultureInvariant)]
    private static partial Regex HtmlTagRegex();

    /// <summary>
    /// Matches runs of whitespace collapsed after stripping HTML markup.
    /// </summary>
    /// <returns>A compiled regular expression matching consecutive whitespace.</returns>
    [GeneratedRegex(@"\s+", RegexOptions.CultureInvariant)]
    private static partial Regex WhitespaceRegex();

    /// <summary>
    /// Serialized JSON payload sent to <c>POST /api/v1/statuses</c>.
    /// </summary>
    private sealed record MastodonCreateStatusPayload
    {
        /// <summary>
        /// Gets the status body text.
        /// </summary>
        [JsonPropertyName("status")]
        public string? Status { get; init; }

        /// <summary>
        /// Gets the target visibility.
        /// </summary>
        [JsonPropertyName("visibility")]
        public string? Visibility { get; init; }

        /// <summary>
        /// Gets the optional spoiler or content-warning text.
        /// </summary>
        [JsonPropertyName("spoiler_text")]
        public string? SpoilerText { get; init; }

        /// <summary>
        /// Gets a value indicating whether the status is flagged sensitive.
        /// </summary>
        [JsonPropertyName("sensitive")]
        public bool? Sensitive { get; init; }

        /// <summary>
        /// Gets optional media attachment identifiers.
        /// </summary>
        [JsonPropertyName("media_ids")]
        public IReadOnlyList<string>? MediaIds { get; init; }

        /// <summary>
        /// Gets the optional ISO-639-1 language code.
        /// </summary>
        [JsonPropertyName("language")]
        public string? Language { get; init; }

        /// <summary>
        /// Gets the optional parent status identifier.
        /// </summary>
        [JsonPropertyName("in_reply_to_id")]
        public string? InReplyToId { get; init; }
    }
}
