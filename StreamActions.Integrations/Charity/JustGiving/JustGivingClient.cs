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
using System.Security.Cryptography;
using System.Text;

namespace StreamActions.Integrations.Charity.JustGiving;

/// <summary>
/// Client for JustGiving via the Blackbaud SKY API (<c>https://api.sky.blackbaud.com/jg/...</c>),
/// supporting OAuth2 with PKCE (<c>S256</c>) and <c>svv=jg</c>, mandatory <c>Bb-Api-Subscription-Key</c> header,
/// 3-month maximum date-range validation, and <see cref="JustGivingQuotaGovernor"/> enforcement.
/// </summary>
[DocParser("JustGiving Blackbaud SKY API", 296, "https://developer.blackbaud.com/skyapi/apis/justgiving", "justgiving/JustGivingParser")]
public sealed class JustGivingClient
{
    /// <summary>
    /// Mandatory HTTP header supplying the Blackbaud SKY API subscription key on every API call.
    /// </summary>
    public const string SubscriptionKeyHeader = "Bb-Api-Subscription-Key";

    /// <summary>
    /// Maximum permitted donation query window in calendar months.
    /// </summary>
    public const int MaxDateRangeMonths = 3;

    /// <summary>
    /// Gets the canonical JustGiving OAuth2 authorization endpoint URI.
    /// </summary>
    public static Uri DefaultAuthorizeUri { get; } = new("https://app.justgiving.com/oauth/authorize");

    /// <summary>
    /// Gets the canonical Blackbaud SKY API OAuth2 token endpoint URI.
    /// </summary>
    public static Uri DefaultTokenUri { get; } = new("https://oauth2.sky.blackbaud.com/token");

    /// <summary>
    /// Gets the canonical Blackbaud SKY API JustGiving base URI.
    /// </summary>
    public static Uri DefaultApiBaseUri { get; } = new("https://api.sky.blackbaud.com/jg/");

    /// <summary>
    /// Caller-owned HTTP client used for outgoing requests.
    /// </summary>
    private readonly HttpClient _httpClient;

    /// <summary>
    /// Validated SKY API JustGiving base URI ending with <c>/jg/</c>.
    /// </summary>
    private readonly Uri _apiBaseUri;

    /// <summary>
    /// OAuth2 authorization endpoint URI.
    /// </summary>
    private readonly Uri _authorizeUri;

    /// <summary>
    /// OAuth2 token endpoint URI.
    /// </summary>
    private readonly Uri _tokenUri;

    /// <summary>
    /// Clock used to validate date-range windows against current UTC time.
    /// </summary>
    private readonly TimeProvider _timeProvider;

    /// <summary>
    /// Initializes a new instance of the <see cref="JustGivingClient"/> class.
    /// </summary>
    /// <param name="httpClient">The HTTP client instance used for outbound requests.</param>
    /// <param name="quotaGovernor">Optional quota governor; defaults to a Free-tier governor.</param>
    /// <param name="timeProvider">Optional clock instance; defaults to <see cref="TimeProvider.System"/>.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="httpClient"/> is <see langword="null"/>.</exception>
    public JustGivingClient(
        HttpClient httpClient,
        JustGivingQuotaGovernor? quotaGovernor = null,
        TimeProvider? timeProvider = null)
        : this(httpClient, DefaultApiBaseUri, DefaultAuthorizeUri, DefaultTokenUri, quotaGovernor, timeProvider, allowLoopbackForTesting: false)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="JustGivingClient"/> class with customizable endpoints for offline testing.
    /// </summary>
    /// <param name="httpClient">The HTTP client instance used for outbound requests.</param>
    /// <param name="apiBaseUri">Base URI ending with <c>/jg/</c>.</param>
    /// <param name="authorizeUri">OAuth2 authorization endpoint URI.</param>
    /// <param name="tokenUri">OAuth2 token endpoint URI.</param>
    /// <param name="quotaGovernor">Optional quota governor.</param>
    /// <param name="timeProvider">Optional clock instance.</param>
    /// <param name="allowLoopbackForTesting">When <see langword="true"/>, allows loopback test hosts while still rejecting legacy <c>api.justgiving.com</c>.</param>
    internal JustGivingClient(
        HttpClient httpClient,
        Uri? apiBaseUri,
        Uri? authorizeUri,
        Uri? tokenUri,
        JustGivingQuotaGovernor? quotaGovernor = null,
        TimeProvider? timeProvider = null,
        bool allowLoopbackForTesting = false)
    {
        ArgumentNullException.ThrowIfNull(httpClient);

        this._httpClient = httpClient;
        this._apiBaseUri = ValidateApiBaseUri(apiBaseUri ?? DefaultApiBaseUri, allowLoopbackForTesting);
        this._authorizeUri = authorizeUri ?? DefaultAuthorizeUri;
        this._tokenUri = tokenUri ?? DefaultTokenUri;
        this._timeProvider = timeProvider ?? TimeProvider.System;
        this.QuotaGovernor = quotaGovernor ?? new JustGivingQuotaGovernor(JustGivingApiTiers.Free, this._timeProvider);
    }

    /// <summary>
    /// Gets the quota governor tracking rate limits, daily caps, and <c>403</c> halt state.
    /// </summary>
    public JustGivingQuotaGovernor QuotaGovernor { get; }

    /// <summary>
    /// Generates a PKCE <c>S256</c> verifier and challenge pair.
    /// </summary>
    /// <param name="codeVerifier">Optional explicit verifier; when omitted, 32 cryptographically random bytes are generated.</param>
    /// <returns>The generated <see cref="JustGivingPkceChallenge"/>.</returns>
    public static JustGivingPkceChallenge CreatePkceChallenge(string? codeVerifier = null)
    {
        string verifier = string.IsNullOrWhiteSpace(codeVerifier)
            ? Base64UrlEncode(RandomNumberGenerator.GetBytes(32))
            : codeVerifier.Trim();
        byte[] hash = SHA256.HashData(Encoding.ASCII.GetBytes(verifier));
        return new(verifier, Base64UrlEncode(hash), "S256");
    }

    /// <summary>
    /// Validates that a donation date range is non-inverted, non-future, and does not exceed 3 calendar months.
    /// </summary>
    /// <param name="startUtc">The inclusive UTC range start.</param>
    /// <param name="endUtc">The inclusive UTC range end.</param>
    /// <param name="timeProvider">The clock used to reject future dates.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="timeProvider"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when the range is inverted, in the future, or exceeds 3 months.</exception>
    public static void ValidateDateRange(DateTimeOffset startUtc, DateTimeOffset endUtc, TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);

        DateTimeOffset utcStart = startUtc.ToUniversalTime();
        DateTimeOffset utcEnd = endUtc.ToUniversalTime();
        DateTimeOffset now = timeProvider.GetUtcNow();

        if (utcEnd < utcStart)
        {
            throw new ArgumentOutOfRangeException(nameof(endUtc), endUtc, "End date must be on or after start date.");
        }

        if (utcStart > now)
        {
            throw new ArgumentOutOfRangeException(nameof(startUtc), startUtc, "Start date must not be in the future.");
        }

        if (utcEnd > now)
        {
            throw new ArgumentOutOfRangeException(nameof(endUtc), endUtc, "End date must not be in the future.");
        }

        if (utcEnd > utcStart.AddMonths(MaxDateRangeMonths))
        {
            throw new ArgumentOutOfRangeException(
                nameof(endUtc),
                endUtc,
                $"JustGiving date range must not exceed {MaxDateRangeMonths} calendar months.");
        }
    }

    /// <summary>
    /// Builds the JustGiving Blackbaud SKY API OAuth2 authorization URI with <c>svv=jg</c>.
    /// </summary>
    /// <param name="request">The authorization request parameters.</param>
    /// <returns>The constructed authorization <see cref="Uri"/>.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="request"/> or <see cref="JustGivingOAuthAuthorizeRequest.RedirectUri"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">Thrown when <see cref="JustGivingOAuthAuthorizeRequest.ClientId"/> is blank.</exception>
    public Uri BuildAuthorizeUri(JustGivingOAuthAuthorizeRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.ClientId);
        ArgumentNullException.ThrowIfNull(request.RedirectUri);

        NameValueCollection queryParameters = new()
        {
            ["client_id"] = request.ClientId.Trim(),
            ["redirect_uri"] = request.RedirectUri.ToString(),
            ["response_type"] = "code",
            ["svv"] = "jg"
        };

        if (!string.IsNullOrWhiteSpace(request.State))
        {
            queryParameters["state"] = request.State.Trim();
        }

        if (!string.IsNullOrWhiteSpace(request.Scope))
        {
            queryParameters["scope"] = request.Scope.Trim();
        }

        if (!string.IsNullOrWhiteSpace(request.CodeChallenge))
        {
            queryParameters["code_challenge"] = request.CodeChallenge.Trim();
            queryParameters["code_challenge_method"] = string.IsNullOrWhiteSpace(request.CodeChallengeMethod)
                ? "S256"
                : request.CodeChallengeMethod.Trim();
        }

        return Util.BuildUri(this._authorizeUri, queryParameters);
    }

    /// <summary>
    /// Exchanges an authorization code (with optional PKCE verifier) or refresh token at
    /// <c>POST https://oauth2.sky.blackbaud.com/token</c>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Typical HTTP status codes include: <c>200 OK</c> on success, <c>400 Bad Request</c> for invalid grant or PKCE verifier,
    /// <c>401 Unauthorized</c> for invalid client credentials, <c>429 Too Many Requests</c> when rate limited,
    /// and <c>5xx</c> for transient server failures.
    /// </para>
    /// </remarks>
    /// <param name="request">The token request parameters.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The parsed <see cref="JustGivingOAuthTokenResponse"/>.</returns>
    public async Task<JustGivingOAuthTokenResponse> ExchangeTokenAsync(
        JustGivingOAuthTokenRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.GrantType);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.ClientId);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.ClientSecret);

        Dictionary<string, string> formFields = new()
        {
            ["grant_type"] = request.GrantType.Trim(),
            ["client_id"] = request.ClientId.Trim(),
            ["client_secret"] = request.ClientSecret.Trim()
        };

        if (!string.IsNullOrWhiteSpace(request.Code))
        {
            formFields["code"] = request.Code.Trim();
        }

        if (!string.IsNullOrWhiteSpace(request.CodeVerifier))
        {
            formFields["code_verifier"] = request.CodeVerifier.Trim();
        }

        if (!string.IsNullOrWhiteSpace(request.RefreshToken))
        {
            formFields["refresh_token"] = request.RefreshToken.Trim();
        }

        if (request.RedirectUri is not null)
        {
            formFields["redirect_uri"] = request.RedirectUri.ToString();
        }

        using FormUrlEncodedContent content = new(formFields);
        using HttpResponseMessage response = await this._httpClient.PostAsync(this._tokenUri, content, cancellationToken).ConfigureAwait(false);
        _ = response.EnsureSuccessStatusCode();

        JustGivingOAuthTokenResponse? payload = await response.Content
            .ReadFromJsonAsync<JustGivingOAuthTokenResponse>(cancellationToken)
            .ConfigureAwait(false);

        return payload ?? throw new InvalidOperationException("Blackbaud SKY API returned an empty OAuth2 token response.");
    }

    /// <summary>
    /// Retrieves fundraising page totals and milestones from <c>GET /jg/v1/fundraising/pages/{pageShortName}</c>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Possible HTTP status codes include: <c>200 OK</c>, <c>401 Unauthorized</c>, <c>403 Forbidden</c> (quota exhausted;
    /// halts non-essential polling until <c>00:00 UTC</c>), <c>404 Not Found</c>, <c>429 Too Many Requests</c> (honors
    /// <c>Retry-After</c>), and <c>5xx</c>.
    /// </para>
    /// </remarks>
    /// <param name="accessToken">The bearer access token.</param>
    /// <param name="subscriptionKey">The mandatory Blackbaud <c>Bb-Api-Subscription-Key</c>.</param>
    /// <param name="pageShortName">The JustGiving fundraising page short name.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The parsed <see cref="JustGivingFundraisingPage"/>.</returns>
    public async Task<JustGivingFundraisingPage> GetFundraisingPageAsync(
        string accessToken,
        string subscriptionKey,
        string pageShortName,
        CancellationToken cancellationToken = default)
    {
        Uri requestUri = BuildFundraisingPageUri(this._apiBaseUri, pageShortName);
        string json = await this.GetJsonAsync(accessToken, subscriptionKey, requestUri, cancellationToken).ConfigureAwait(false);
        return JustGivingJsonParser.ParseFundraisingPage(json);
    }

    /// <summary>
    /// Retrieves fundraising page donations from <c>GET /jg/v1/fundraising/pages/{pageShortName}/donations</c>
    /// after validating the 3-month non-future date window.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Possible HTTP status codes include: <c>200 OK</c>, <c>401 Unauthorized</c>, <c>403 Forbidden</c> (halts polling
    /// until <c>00:00 UTC</c>), <c>404 Not Found</c>, <c>429 Too Many Requests</c> (honors <c>Retry-After</c>), and <c>5xx</c>.
    /// </para>
    /// </remarks>
    /// <param name="accessToken">The bearer access token.</param>
    /// <param name="subscriptionKey">The mandatory Blackbaud <c>Bb-Api-Subscription-Key</c>.</param>
    /// <param name="pageShortName">The JustGiving fundraising page short name.</param>
    /// <param name="startUtc">The inclusive UTC range start.</param>
    /// <param name="endUtc">The inclusive UTC range end (at most 3 months after <paramref name="startUtc"/>, never in the future).</param>
    /// <param name="pageNum">Optional 1-based page number.</param>
    /// <param name="pageSize">Optional page size.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The parsed list of <see cref="JustGivingDonation"/> records.</returns>
    public async Task<IReadOnlyList<JustGivingDonation>> GetPageDonationsAsync(
        string accessToken,
        string subscriptionKey,
        string pageShortName,
        DateTimeOffset startUtc,
        DateTimeOffset endUtc,
        int? pageNum = null,
        int? pageSize = null,
        CancellationToken cancellationToken = default)
    {
        ValidateDateRange(startUtc, endUtc, this._timeProvider);
        Uri requestUri = BuildPageDonationsUri(this._apiBaseUri, pageShortName, startUtc, endUtc, pageNum, pageSize);
        string json = await this.GetJsonAsync(accessToken, subscriptionKey, requestUri, cancellationToken).ConfigureAwait(false);
        return JustGivingJsonParser.ParseDonations(json, pageShortName.Trim());
    }

    /// <summary>
    /// Builds the SKY API fundraising page endpoint URI under <c>/jg/</c>.
    /// </summary>
    /// <param name="apiBaseUri">The SKY API JustGiving base URI.</param>
    /// <param name="pageShortName">The fundraising page short name.</param>
    /// <returns>The constructed endpoint <see cref="Uri"/>.</returns>
    internal static Uri BuildFundraisingPageUri(Uri apiBaseUri, string pageShortName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(pageShortName);
        return new(EnsureTrailingSlash(apiBaseUri), $"v1/fundraising/pages/{Uri.EscapeDataString(pageShortName.Trim())}");
    }

    /// <summary>
    /// Builds the SKY API fundraising page donations URI with ISO-8601 date-range and paging query parameters.
    /// </summary>
    /// <param name="apiBaseUri">The SKY API JustGiving base URI.</param>
    /// <param name="pageShortName">The fundraising page short name.</param>
    /// <param name="startUtc">The inclusive UTC start timestamp.</param>
    /// <param name="endUtc">The inclusive UTC end timestamp.</param>
    /// <param name="pageNum">Optional 1-based page number.</param>
    /// <param name="pageSize">Optional page size.</param>
    /// <returns>The constructed endpoint <see cref="Uri"/>.</returns>
    internal static Uri BuildPageDonationsUri(
        Uri apiBaseUri,
        string pageShortName,
        DateTimeOffset startUtc,
        DateTimeOffset endUtc,
        int? pageNum,
        int? pageSize)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(pageShortName);

        Uri baseEndpoint = new(EnsureTrailingSlash(apiBaseUri), $"v1/fundraising/pages/{Uri.EscapeDataString(pageShortName.Trim())}/donations");
        NameValueCollection queryParameters = new()
        {
            ["startDate"] = startUtc.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture),
            ["endDate"] = endUtc.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture)
        };

        if (pageNum.HasValue)
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(pageNum.Value);
            queryParameters["pageNum"] = pageNum.Value.ToString(CultureInfo.InvariantCulture);
        }

        if (pageSize.HasValue)
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(pageSize.Value);
            queryParameters["pageSize"] = pageSize.Value.ToString(CultureInfo.InvariantCulture);
        }

        return Util.BuildUri(baseEndpoint, queryParameters);
    }

    /// <summary>
    /// Executes a quota-governed authenticated GET request with mandatory <c>Bb-Api-Subscription-Key</c>.
    /// </summary>
    /// <param name="accessToken">The bearer access token.</param>
    /// <param name="subscriptionKey">The Blackbaud subscription key.</param>
    /// <param name="requestUri">The target SKY API URI.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The raw JSON response body.</returns>
    private async Task<string> GetJsonAsync(
        string accessToken,
        string subscriptionKey,
        Uri requestUri,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(accessToken);
        ArgumentException.ThrowIfNullOrWhiteSpace(subscriptionKey);

        if (!this.QuotaGovernor.TryAcquire(out string? blockReason, out _))
        {
            throw new InvalidOperationException(blockReason ?? "JustGiving request blocked by quota governor.");
        }

        using HttpRequestMessage request = new(HttpMethod.Get, requestUri);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken.Trim());
        _ = request.Headers.TryAddWithoutValidation(SubscriptionKeyHeader, subscriptionKey.Trim());
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));

        using HttpResponseMessage response = await this._httpClient.SendAsync(request, cancellationToken).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.TooManyRequests)
        {
            this.QuotaGovernor.RecordRateLimited(response.Headers);
            _ = response.EnsureSuccessStatusCode();
        }

        if (response.StatusCode == HttpStatusCode.Forbidden)
        {
            this.QuotaGovernor.RecordQuotaForbidden();
            _ = response.EnsureSuccessStatusCode();
        }

        _ = response.EnsureSuccessStatusCode();
        return await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Validates that the API base URI targets Blackbaud SKY API <c>/jg/</c> and never the legacy <c>api.justgiving.com</c> host.
    /// </summary>
    /// <param name="candidate">The candidate base URI.</param>
    /// <param name="allowLoopbackForTesting">Whether loopback hosts are permitted during offline tests.</param>
    /// <returns>The normalized base URI ending with <c>'/'</c>.</returns>
    private static Uri ValidateApiBaseUri(Uri candidate, bool allowLoopbackForTesting)
    {
        ArgumentNullException.ThrowIfNull(candidate);
        if (!candidate.IsAbsoluteUri)
        {
            throw new ArgumentException("JustGiving SKY API base URI must be absolute.", nameof(candidate));
        }

        if (string.Equals(candidate.Host, "api.justgiving.com", StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException("Legacy api.justgiving.com routes are not supported; use https://api.sky.blackbaud.com/jg/.", nameof(candidate));
        }

        if (!allowLoopbackForTesting || !candidate.IsLoopback)
        {
            if (!string.Equals(candidate.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)
                || !string.Equals(candidate.Host, "api.sky.blackbaud.com", StringComparison.OrdinalIgnoreCase)
                || !candidate.AbsolutePath.StartsWith("/jg", StringComparison.OrdinalIgnoreCase))
            {
                throw new ArgumentException("JustGiving API requests must target https://api.sky.blackbaud.com/jg/.", nameof(candidate));
            }
        }

        return EnsureTrailingSlash(candidate);
    }

    /// <summary>
    /// Encodes bytes as unpadded Base64URL per RFC 7636.
    /// </summary>
    /// <param name="bytes">The raw bytes to encode.</param>
    /// <returns>The Base64URL string.</returns>
    private static string Base64UrlEncode(byte[] bytes) =>
        Convert.ToBase64String(bytes)
            .TrimEnd('=')
            .Replace('+', '-')
            .Replace('/', '_');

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
