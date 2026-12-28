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
using System.Net.Http.Headers;
using System.Net.Http.Json;

namespace StreamActions.Integrations.Charity.Tiltify;

/// <summary>
/// HTTP client for Tiltify API v5 OAuth2 authorization, token exchange, campaign facts, polls, rewards, milestones, and donations.
/// </summary>
[DocParser("Tiltify API v5 Reference", 294, "https://v5api.tiltify.com/api/public/openapi", "tiltify/TiltifyParser")]
[DocParser("Tiltify API v5 Private Reference", 294, "https://v5api.tiltify.com/api/private/openapi", "tiltify/TiltifyParser")]
[DocParser("Tiltify API v5 Docs", 294, "https://developers.tiltify.com/docs/api/authorization/oauth", "tiltify/TiltifyParser")]
[DocParser("Tiltify API v5 Scopes", 294, "https://developers.tiltify.com/docs/api/authorization/scopes", "tiltify/TiltifyParser")]
public sealed class TiltifyClient
{
    /// <summary>
    /// Gets the default Tiltify v5 OAuth2 authorization endpoint URI.
    /// </summary>
    public static Uri DefaultAuthorizeUri { get; } = new("https://v5api.tiltify.com/oauth/authorize");

    /// <summary>
    /// Gets the default Tiltify v5 OAuth2 token endpoint URI.
    /// </summary>
    public static Uri DefaultTokenUri { get; } = new("https://v5api.tiltify.com/oauth/token");

    /// <summary>
    /// Gets the default Tiltify v5 API base URI.
    /// </summary>
    public static Uri DefaultApiBaseUri { get; } = new("https://v5api.tiltify.com/");

    /// <summary>
    /// Caller-owned HTTP client used for outgoing requests.
    /// </summary>
    private readonly HttpClient _httpClient;

    /// <summary>
    /// Base URI for Tiltify v5 REST API requests.
    /// </summary>
    private readonly Uri _apiBaseUri;

    /// <summary>
    /// Authorization URI for building OAuth2 consent links.
    /// </summary>
    private readonly Uri _authorizeUri;

    /// <summary>
    /// Token URI used for OAuth2 exchanges and refreshes.
    /// </summary>
    private readonly Uri _tokenUri;

    /// <summary>
    /// Initializes a new instance of the <see cref="TiltifyClient"/> class.
    /// </summary>
    /// <param name="httpClient">The HTTP client instance used for outbound requests.</param>
    /// <param name="apiBaseUri">Optional API base URI. Defaults to <see cref="DefaultApiBaseUri"/>.</param>
    /// <param name="authorizeUri">Optional OAuth2 authorize URI. Defaults to <see cref="DefaultAuthorizeUri"/>.</param>
    /// <param name="tokenUri">Optional OAuth2 token URI. Defaults to <see cref="DefaultTokenUri"/>.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="httpClient"/> is <see langword="null"/>.</exception>
    public TiltifyClient(
        HttpClient httpClient,
        Uri? apiBaseUri = null,
        Uri? authorizeUri = null,
        Uri? tokenUri = null)
    {
        ArgumentNullException.ThrowIfNull(httpClient);

        this._httpClient = httpClient;
        this._apiBaseUri = EnsureTrailingSlash(apiBaseUri ?? DefaultApiBaseUri);
        this._authorizeUri = authorizeUri ?? DefaultAuthorizeUri;
        this._tokenUri = tokenUri ?? DefaultTokenUri;
    }

    /// <summary>
    /// Builds a Tiltify v5 OAuth2 authorization code URI.
    /// </summary>
    /// <param name="request">The authorization request parameters.</param>
    /// <returns>The constructed OAuth2 authorization <see cref="Uri"/>.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="request"/> or <see cref="TiltifyOAuthAuthorizeRequest.RedirectUri"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">Thrown when <see cref="TiltifyOAuthAuthorizeRequest.ClientId"/> is blank.</exception>
    public Uri BuildAuthorizeUri(TiltifyOAuthAuthorizeRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.ClientId);
        ArgumentNullException.ThrowIfNull(request.RedirectUri);

        NameValueCollection queryParameters = new()
        {
            ["client_id"] = request.ClientId.Trim(),
            ["redirect_uri"] = request.RedirectUri.ToString(),
            ["response_type"] = string.IsNullOrWhiteSpace(request.ResponseType) ? "code" : request.ResponseType.Trim()
        };

        if (request.Scopes is { Count: > 0 })
        {
            string scopeValue = string.Join(' ', request.Scopes.Where(static s => !string.IsNullOrWhiteSpace(s)).Select(static s => s.Trim()));
            if (!string.IsNullOrWhiteSpace(scopeValue))
            {
                queryParameters["scope"] = scopeValue;
            }
        }

        if (!string.IsNullOrWhiteSpace(request.State))
        {
            queryParameters["state"] = request.State.Trim();
        }

        return Util.BuildUri(this._authorizeUri, queryParameters);
    }

    /// <summary>
    /// Exchanges an authorization code, client credentials, or refresh token at <c>POST /oauth/token</c>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Typical HTTP status codes include: <c>200 OK</c> on success, <c>400 Bad Request</c> for invalid grant parameters,
    /// <c>401 Unauthorized</c> for invalid client credentials, <c>429 Too Many Requests</c> when rate limited,
    /// and <c>5xx</c> for transient server failures.
    /// </para>
    /// </remarks>
    /// <param name="request">The OAuth2 token request parameters.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The parsed <see cref="TiltifyOAuthTokenResponse"/>.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="request"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">Thrown when required grant fields are blank.</exception>
    /// <exception cref="HttpRequestException">Thrown when the endpoint returns a non-success status code.</exception>
    /// <exception cref="InvalidOperationException">Thrown when the response body is empty.</exception>
    public async Task<TiltifyOAuthTokenResponse> ExchangeTokenAsync(
        TiltifyOAuthTokenRequest request,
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

        if (!string.IsNullOrWhiteSpace(request.RefreshToken))
        {
            formFields["refresh_token"] = request.RefreshToken.Trim();
        }

        if (request.RedirectUri is not null)
        {
            formFields["redirect_uri"] = request.RedirectUri.ToString();
        }

        if (!string.IsNullOrWhiteSpace(request.Scope))
        {
            formFields["scope"] = request.Scope.Trim();
        }

        using FormUrlEncodedContent content = new(formFields);
        using HttpResponseMessage response = await this._httpClient.PostAsync(this._tokenUri, content, cancellationToken).ConfigureAwait(false);
        _ = response.EnsureSuccessStatusCode();

        TiltifyOAuthTokenResponse? payload = await response.Content
            .ReadFromJsonAsync<TiltifyOAuthTokenResponse>(cancellationToken)
            .ConfigureAwait(false);

        return payload ?? throw new InvalidOperationException("Tiltify returned an empty OAuth2 token response.");
    }

    /// <summary>
    /// Retrieves campaign or event fundraising facts from <c>GET /api/public/facts/{fact_id}</c>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Typical HTTP status codes include: <c>200 OK</c> on success, <c>401 Unauthorized</c> for expired or invalid bearer tokens,
    /// <c>404 Not Found</c> when the fact identifier does not exist, <c>429 Too Many Requests</c> when rate limited,
    /// and <c>5xx</c> for transient server failures.
    /// </para>
    /// </remarks>
    /// <param name="accessToken">The bearer access token.</param>
    /// <param name="factId">The Tiltify fact identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The parsed <see cref="TiltifyCampaignFacts"/>.</returns>
    public async Task<TiltifyCampaignFacts> GetCampaignFactsAsync(
        string accessToken,
        string factId,
        CancellationToken cancellationToken = default)
    {
        Uri requestUri = BuildCampaignFactsUri(this._apiBaseUri, factId);
        string json = await this.GetJsonAsync(accessToken, requestUri, cancellationToken).ConfigureAwait(false);
        return TiltifyJsonParser.ParseCampaignFactsResponse(json);
    }

    /// <summary>
    /// Retrieves campaign polls from <c>GET /api/public/campaigns/{campaignId}/polls</c>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Typical HTTP status codes include: <c>200 OK</c> on success, <c>401 Unauthorized</c> for invalid tokens,
    /// <c>404 Not Found</c> when the campaign is missing, <c>429 Too Many Requests</c> when rate limited,
    /// and <c>5xx</c> for transient server failures.
    /// </para>
    /// </remarks>
    /// <param name="accessToken">The bearer access token.</param>
    /// <param name="campaignId">The Tiltify campaign identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The parsed list of <see cref="TiltifyPoll"/> items.</returns>
    public async Task<IReadOnlyList<TiltifyPoll>> GetPollsAsync(
        string accessToken,
        string campaignId,
        CancellationToken cancellationToken = default)
    {
        Uri requestUri = BuildCampaignSubResourceUri(this._apiBaseUri, campaignId, "polls");
        string json = await this.GetJsonAsync(accessToken, requestUri, cancellationToken).ConfigureAwait(false);
        return TiltifyJsonParser.ParsePollsResponse(json);
    }

    /// <summary>
    /// Retrieves campaign rewards from <c>GET /api/public/campaigns/{campaignId}/rewards</c>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Typical HTTP status codes include: <c>200 OK</c> on success, <c>401 Unauthorized</c> for invalid tokens,
    /// <c>404 Not Found</c> when the campaign is missing, <c>429 Too Many Requests</c> when rate limited,
    /// and <c>5xx</c> for transient server failures.
    /// </para>
    /// </remarks>
    /// <param name="accessToken">The bearer access token.</param>
    /// <param name="campaignId">The Tiltify campaign identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The parsed list of <see cref="TiltifyReward"/> items.</returns>
    public async Task<IReadOnlyList<TiltifyReward>> GetRewardsAsync(
        string accessToken,
        string campaignId,
        CancellationToken cancellationToken = default)
    {
        Uri requestUri = BuildCampaignSubResourceUri(this._apiBaseUri, campaignId, "rewards");
        string json = await this.GetJsonAsync(accessToken, requestUri, cancellationToken).ConfigureAwait(false);
        return TiltifyJsonParser.ParseRewardsResponse(json);
    }

    /// <summary>
    /// Retrieves campaign milestones from <c>GET /api/public/campaigns/{campaignId}/milestones</c>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Typical HTTP status codes include: <c>200 OK</c> on success, <c>401 Unauthorized</c> for invalid tokens,
    /// <c>404 Not Found</c> when the campaign is missing, <c>429 Too Many Requests</c> when rate limited,
    /// and <c>5xx</c> for transient server failures.
    /// </para>
    /// </remarks>
    /// <param name="accessToken">The bearer access token.</param>
    /// <param name="campaignId">The Tiltify campaign identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The parsed list of <see cref="TiltifyMilestone"/> items.</returns>
    public async Task<IReadOnlyList<TiltifyMilestone>> GetMilestonesAsync(
        string accessToken,
        string campaignId,
        CancellationToken cancellationToken = default)
    {
        Uri requestUri = BuildCampaignSubResourceUri(this._apiBaseUri, campaignId, "milestones");
        string json = await this.GetJsonAsync(accessToken, requestUri, cancellationToken).ConfigureAwait(false);
        return TiltifyJsonParser.ParseMilestonesResponse(json);
    }

    /// <summary>
    /// Retrieves campaign donations from <c>GET /api/public/campaigns/{campaignId}/donations</c>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Typical HTTP status codes include: <c>200 OK</c> on success, <c>401 Unauthorized</c> for invalid tokens,
    /// <c>404 Not Found</c> when the campaign is missing, <c>429 Too Many Requests</c> when rate limited,
    /// and <c>5xx</c> for transient server failures.
    /// </para>
    /// </remarks>
    /// <param name="accessToken">The bearer access token.</param>
    /// <param name="campaignId">The Tiltify campaign identifier.</param>
    /// <param name="limit">Optional page size limit.</param>
    /// <param name="after">Optional pagination cursor.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The parsed list of <see cref="TiltifyDonation"/> items.</returns>
    public async Task<IReadOnlyList<TiltifyDonation>> GetDonationsAsync(
        string accessToken,
        string campaignId,
        int? limit = null,
        string? after = null,
        CancellationToken cancellationToken = default)
    {
        Uri requestUri = BuildCampaignDonationsUri(this._apiBaseUri, campaignId, limit, after);
        string json = await this.GetJsonAsync(accessToken, requestUri, cancellationToken).ConfigureAwait(false);
        return TiltifyJsonParser.ParseDonationsResponse(json);
    }

    /// <summary>
    /// Builds the Tiltify v5 facts endpoint URI.
    /// </summary>
    /// <param name="apiBaseUri">The Tiltify API base URI.</param>
    /// <param name="factId">The fact identifier.</param>
    /// <returns>The constructed endpoint <see cref="Uri"/>.</returns>
    internal static Uri BuildCampaignFactsUri(Uri apiBaseUri, string factId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(factId);
        return new(EnsureTrailingSlash(apiBaseUri), $"api/public/facts/{Uri.EscapeDataString(factId.Trim())}");
    }

    /// <summary>
    /// Builds a Tiltify v5 campaign sub-resource URI (such as <c>polls</c>, <c>rewards</c>, or <c>milestones</c>).
    /// </summary>
    /// <param name="apiBaseUri">The Tiltify API base URI.</param>
    /// <param name="campaignId">The campaign identifier.</param>
    /// <param name="resource">The sub-resource path segment.</param>
    /// <returns>The constructed endpoint <see cref="Uri"/>.</returns>
    internal static Uri BuildCampaignSubResourceUri(Uri apiBaseUri, string campaignId, string resource)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(campaignId);
        ArgumentException.ThrowIfNullOrWhiteSpace(resource);
        return new(
            EnsureTrailingSlash(apiBaseUri),
            $"api/public/campaigns/{Uri.EscapeDataString(campaignId.Trim())}/{resource.Trim()}");
    }

    /// <summary>
    /// Builds the Tiltify v5 campaign donations URI with optional pagination parameters.
    /// </summary>
    /// <param name="apiBaseUri">The Tiltify API base URI.</param>
    /// <param name="campaignId">The campaign identifier.</param>
    /// <param name="limit">Optional page size limit.</param>
    /// <param name="after">Optional pagination cursor.</param>
    /// <returns>The constructed endpoint <see cref="Uri"/>.</returns>
    internal static Uri BuildCampaignDonationsUri(Uri apiBaseUri, string campaignId, int? limit, string? after)
    {
        Uri baseEndpoint = BuildCampaignSubResourceUri(apiBaseUri, campaignId, "donations");
        NameValueCollection queryParameters = [];
        if (limit.HasValue)
        {
            if (limit.Value <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(limit), limit, "Limit must be positive.");
            }

            queryParameters["limit"] = limit.Value.ToString(CultureInfo.InvariantCulture);
        }

        if (!string.IsNullOrWhiteSpace(after))
        {
            queryParameters["after"] = after.Trim();
        }

        return queryParameters.Count > 0 ? Util.BuildUri(baseEndpoint, queryParameters) : baseEndpoint;
    }

    /// <summary>
    /// Sends an authenticated GET request and returns the raw JSON body.
    /// </summary>
    /// <param name="accessToken">The bearer access token.</param>
    /// <param name="requestUri">The target URI.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The response JSON string.</returns>
    private async Task<string> GetJsonAsync(string accessToken, Uri requestUri, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(accessToken);

        using HttpRequestMessage request = new(HttpMethod.Get, requestUri);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken.Trim());
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));

        using HttpResponseMessage response = await this._httpClient.SendAsync(request, cancellationToken).ConfigureAwait(false);
        _ = response.EnsureSuccessStatusCode();
        return await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Ensures a base URI ends with a trailing slash so relative path resolution preserves path segments.
    /// </summary>
    /// <param name="uri">The URI to normalize.</param>
    /// <returns>A URI guaranteed to end with <c>'/'</c>.</returns>
    private static Uri EnsureTrailingSlash(Uri uri)
    {
        ArgumentNullException.ThrowIfNull(uri);
        string text = uri.ToString();
        return text.EndsWith('/') ? uri : new Uri(text + "/");
    }
}
