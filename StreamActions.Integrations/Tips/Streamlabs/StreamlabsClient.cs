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
using System.Text.Json;

namespace StreamActions.Integrations.Tips.Streamlabs;

/// <summary>
/// HTTP client for Streamlabs OAuth2 authorization/token exchanges, socket token lookup, and donation history reconciliation.
/// </summary>
[DocParser("Streamlabs API", 286, "https://dev.streamlabs.com/reference/donations.md", "streamlabs/StreamlabsParser")]
[DocParser("Streamlabs API OAuth Authorize", 286, "https://dev.streamlabs.com/reference/authorize.md", "streamlabs/StreamlabsParser")]
[DocParser("Streamlabs API OAuth 2.0", 286, "https://dev.streamlabs.com/docs/oauth-2.md", "streamlabs/StreamlabsParser")]
[DocParser("Streamlabs API Socket Token", 286, "https://dev.streamlabs.com/reference/sockettoken.md", "streamlabs/StreamlabsParser")]
public sealed class StreamlabsClient
{
    /// <summary>
    /// Gets the default Streamlabs OAuth2 authorization endpoint URI.
    /// </summary>
    public static Uri DefaultAuthorizeUri { get; } = new("https://streamlabs.com/api/v2.0/authorize");

    /// <summary>
    /// Gets the default Streamlabs OAuth2 token endpoint URI.
    /// </summary>
    public static Uri DefaultTokenUri { get; } = new("https://streamlabs.com/api/v2.0/token");

    /// <summary>
    /// Gets the default Streamlabs API v2.0 base URI.
    /// </summary>
    public static Uri DefaultApiBaseUri { get; } = new("https://streamlabs.com/api/v2.0/");

    /// <summary>
    /// Gets the default Streamlabs API v1.0 base URI.
    /// </summary>
    public static Uri DefaultV1ApiBaseUri { get; } = new("https://streamlabs.com/api/v1.0/");

    /// <summary>
    /// Default scopes requested when no explicit scopes are supplied.
    /// </summary>
    private static readonly string[] _defaultScopes =
    [
        StreamlabsScopes.DonationsRead,
        StreamlabsScopes.SocketToken
    ];

    /// <summary>
    /// Caller-owned HTTP client used for outgoing REST requests.
    /// </summary>
    private readonly HttpClient _httpClient;

    /// <summary>
    /// Base URI for REST endpoints (supports v1.0, v2.0, or loopback test servers).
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
    /// Initializes a new instance of the <see cref="StreamlabsClient"/> class.
    /// </summary>
    /// <param name="httpClient">The HTTP client instance used for outgoing requests.</param>
    /// <param name="apiBaseUri">Optional base API URI (for example, v1.0 or v2.0). Defaults to <see cref="DefaultApiBaseUri"/>.</param>
    /// <param name="authorizeUri">Optional OAuth2 authorization URI. Defaults to <see cref="DefaultAuthorizeUri"/>.</param>
    /// <param name="tokenUri">Optional OAuth2 token URI. Defaults to <see cref="DefaultTokenUri"/>.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="httpClient"/> is <see langword="null"/>.</exception>
    public StreamlabsClient(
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
    /// Builds a Streamlabs OAuth2 authorization URL using <see cref="StreamlabsScopes.DonationsRead"/> and <see cref="StreamlabsScopes.SocketToken"/> by default.
    /// </summary>
    /// <param name="request">The OAuth2 authorization request parameters.</param>
    /// <returns>The composed authorization <see cref="Uri"/>.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="request"/> or <see cref="StreamlabsOAuthAuthorizeRequest.RedirectUri"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">Thrown when <see cref="StreamlabsOAuthAuthorizeRequest.ClientId"/> is null, empty, or whitespace.</exception>
    public Uri BuildAuthorizationUrl(StreamlabsOAuthAuthorizeRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.ClientId);
        ArgumentNullException.ThrowIfNull(request.RedirectUri);

        IEnumerable<string> effectiveScopes = request.Scopes is { Count: > 0 }
            ? request.Scopes
            : _defaultScopes;
        string scopeValue = string.Join(' ', effectiveScopes.Where(static s => !string.IsNullOrWhiteSpace(s)).Select(static s => s.Trim()));
        if (string.IsNullOrWhiteSpace(scopeValue))
        {
            scopeValue = string.Join(' ', _defaultScopes);
        }

        NameValueCollection queryParameters = new()
        {
            ["client_id"] = request.ClientId.Trim(),
            ["redirect_uri"] = request.RedirectUri.ToString(),
            ["response_type"] = string.IsNullOrWhiteSpace(request.ResponseType) ? "code" : request.ResponseType.Trim(),
            ["scope"] = scopeValue
        };

        if (!string.IsNullOrWhiteSpace(request.State))
        {
            queryParameters["state"] = request.State.Trim();
        }

        return Util.BuildUri(this._authorizeUri, queryParameters);
    }

    /// <summary>
    /// Exchanges an OAuth2 authorization code for Streamlabs access and refresh tokens.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Calls <c>POST /api/v2.0/token</c> (or the configured token endpoint). Typical HTTP status codes include:
    /// <c>200 OK</c> on success, <c>400 Bad Request</c> for invalid code or parameters, <c>401 Unauthorized</c> for invalid client credentials,
    /// <c>429 Too Many Requests</c> when rate limited, and <c>5xx</c> for transient server failures.
    /// </para>
    /// </remarks>
    /// <param name="request">The token request payload containing client credentials, redirect URI, and authorization code.</param>
    /// <param name="cancellationToken">A token to cancel the HTTP request.</param>
    /// <returns>The parsed <see cref="StreamlabsOAuthTokenResponse"/>.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="request"/> or <see cref="StreamlabsOAuthTokenRequest.RedirectUri"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">Thrown when required credentials or code fields are blank.</exception>
    /// <exception cref="HttpRequestException">Thrown when the endpoint returns a non-success HTTP status code.</exception>
    /// <exception cref="InvalidOperationException">Thrown when the response body cannot be deserialized.</exception>
    public async Task<StreamlabsOAuthTokenResponse> ExchangeAuthorizationCodeAsync(
        StreamlabsOAuthTokenRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.ClientId);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.ClientSecret);
        ArgumentNullException.ThrowIfNull(request.RedirectUri);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.Code);

        Dictionary<string, string> formFields = new()
        {
            ["grant_type"] = "authorization_code",
            ["client_id"] = request.ClientId.Trim(),
            ["client_secret"] = request.ClientSecret.Trim(),
            ["redirect_uri"] = request.RedirectUri.ToString(),
            ["code"] = request.Code.Trim()
        };

        return await this.SendTokenRequestAsync(formFields, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Exchanges a Streamlabs OAuth2 refresh token for a new access token pair.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Calls <c>POST /api/v2.0/token</c> (or the configured token endpoint). Typical HTTP status codes include:
    /// <c>200 OK</c> on success, <c>400 Bad Request</c> for invalid or revoked refresh tokens, <c>401 Unauthorized</c> for invalid client credentials,
    /// <c>429 Too Many Requests</c> when rate limited, and <c>5xx</c> for transient server failures.
    /// </para>
    /// </remarks>
    /// <param name="request">The token request payload containing client credentials, redirect URI, and refresh token.</param>
    /// <param name="cancellationToken">A token to cancel the HTTP request.</param>
    /// <returns>The parsed <see cref="StreamlabsOAuthTokenResponse"/>.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="request"/> or <see cref="StreamlabsOAuthTokenRequest.RedirectUri"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">Thrown when required credentials or refresh token fields are blank.</exception>
    /// <exception cref="HttpRequestException">Thrown when the endpoint returns a non-success HTTP status code.</exception>
    /// <exception cref="InvalidOperationException">Thrown when the response body cannot be deserialized.</exception>
    public async Task<StreamlabsOAuthTokenResponse> RefreshAccessTokenAsync(
        StreamlabsOAuthTokenRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.ClientId);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.ClientSecret);
        ArgumentNullException.ThrowIfNull(request.RedirectUri);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.RefreshToken);

        Dictionary<string, string> formFields = new()
        {
            ["grant_type"] = "refresh_token",
            ["client_id"] = request.ClientId.Trim(),
            ["client_secret"] = request.ClientSecret.Trim(),
            ["redirect_uri"] = request.RedirectUri.ToString(),
            ["refresh_token"] = request.RefreshToken.Trim()
        };

        return await this.SendTokenRequestAsync(formFields, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Retrieves the Socket.IO connection token from <c>GET socket/token</c> relative to the configured API base URI.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Typical HTTP status codes include: <c>200 OK</c> on success, <c>401 Unauthorized</c> when the access token is invalid or expired,
    /// <c>403 Forbidden</c> when the <c>socket.token</c> scope is missing, <c>429 Too Many Requests</c> when rate limited,
    /// and <c>5xx</c> for transient server failures.
    /// </para>
    /// </remarks>
    /// <param name="accessToken">The Streamlabs bearer access token.</param>
    /// <param name="cancellationToken">A token to cancel the HTTP request.</param>
    /// <returns>The parsed <see cref="StreamlabsSocketTokenResponse"/>.</returns>
    /// <exception cref="ArgumentException">Thrown when <paramref name="accessToken"/> is null, empty, or whitespace.</exception>
    /// <exception cref="HttpRequestException">Thrown when the endpoint returns a non-success HTTP status code.</exception>
    /// <exception cref="InvalidOperationException">Thrown when the response body cannot be deserialized.</exception>
    public async Task<StreamlabsSocketTokenResponse> GetSocketTokenAsync(
        string accessToken,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(accessToken);

        Uri requestUri = new(this._apiBaseUri, "socket/token");
        using HttpRequestMessage message = new(HttpMethod.Get, requestUri);
        message.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken.Trim());

        using HttpResponseMessage response = await this._httpClient.SendAsync(message, cancellationToken).ConfigureAwait(false);
        _ = response.EnsureSuccessStatusCode();

        StreamlabsSocketTokenResponse? payload = await response.Content
            .ReadFromJsonAsync<StreamlabsSocketTokenResponse>(cancellationToken)
            .ConfigureAwait(false);

        return payload ?? throw new InvalidOperationException("Streamlabs returned an empty socket token response.");
    }

    /// <summary>
    /// Fetches recent Streamlabs donations from <c>GET donations</c> for backfill or reconciliation.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Typical HTTP status codes include: <c>200 OK</c> on success, <c>400 Bad Request</c> for invalid query parameters,
    /// <c>401 Unauthorized</c> when the access token is invalid or expired, <c>403 Forbidden</c> when the <c>donations.read</c> scope is missing,
    /// <c>429 Too Many Requests</c> when rate limited, and <c>5xx</c> for transient server failures.
    /// </para>
    /// </remarks>
    /// <param name="accessToken">The Streamlabs bearer access token.</param>
    /// <param name="limit">Optional maximum number of donations to retrieve.</param>
    /// <param name="beforeId">Optional pagination cursor returning donations created before the specified ID.</param>
    /// <param name="afterId">Optional pagination cursor returning donations created after the specified ID.</param>
    /// <param name="currency">Optional ISO-4217 currency filter code.</param>
    /// <param name="verified">Optional filter restricting results to verified donations.</param>
    /// <param name="cancellationToken">A token to cancel the HTTP request.</param>
    /// <returns>The parsed list of <see cref="StreamlabsDonation"/> records.</returns>
    /// <exception cref="ArgumentException">Thrown when <paramref name="accessToken"/> is null, empty, or whitespace.</exception>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="limit"/> is less than or equal to zero.</exception>
    /// <exception cref="HttpRequestException">Thrown when the endpoint returns a non-success HTTP status code.</exception>
    public async Task<IReadOnlyList<StreamlabsDonation>> GetDonationsAsync(
        string accessToken,
        int? limit = null,
        long? beforeId = null,
        long? afterId = null,
        string? currency = null,
        bool? verified = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(accessToken);
        if (limit is <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(limit), limit, "Limit must be a positive integer.");
        }

        NameValueCollection queryParameters = [];
        if (limit.HasValue)
        {
            queryParameters["limit"] = limit.Value.ToString(CultureInfo.InvariantCulture);
        }

        if (beforeId.HasValue)
        {
            queryParameters["before"] = beforeId.Value.ToString(CultureInfo.InvariantCulture);
        }

        if (afterId.HasValue)
        {
            queryParameters["after"] = afterId.Value.ToString(CultureInfo.InvariantCulture);
        }

        if (!string.IsNullOrWhiteSpace(currency))
        {
            queryParameters["currency"] = currency.Trim().ToUpperInvariant();
        }

        if (verified.HasValue)
        {
            queryParameters["verified"] = verified.Value ? "1" : "0";
        }

        Uri requestUri = Util.BuildUri(new Uri(this._apiBaseUri, "donations"), queryParameters);
        using HttpRequestMessage message = new(HttpMethod.Get, requestUri);
        message.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken.Trim());

        using HttpResponseMessage response = await this._httpClient.SendAsync(message, cancellationToken).ConfigureAwait(false);
        _ = response.EnsureSuccessStatusCode();

        Stream contentStream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        JsonDocument document;
        await using (contentStream.ConfigureAwait(false))
        {
            document = await JsonDocument.ParseAsync(contentStream, cancellationToken: cancellationToken).ConfigureAwait(false);
        }

        using (document)
        {
            JsonElement root = document.RootElement;
            JsonElement itemsElement;
            if (root.ValueKind == JsonValueKind.Object && StreamlabsJsonParser.TryGetProperty(root, ["data"], out JsonElement dataElement))
            {
                itemsElement = dataElement;
            }
            else if (root.ValueKind == JsonValueKind.Array)
            {
                itemsElement = root;
            }
            else
            {
                return [];
            }

            if (itemsElement.ValueKind != JsonValueKind.Array)
            {
                return [];
            }

            List<StreamlabsDonation> donations = [];
            foreach (JsonElement item in itemsElement.EnumerateArray())
            {
                StreamlabsDonation? parsed = StreamlabsDonation.FromJsonElement(item);
                if (parsed is not null)
                {
                    donations.Add(parsed);
                }
            }

            return donations;
        }
    }

    /// <summary>
    /// Posts form-encoded OAuth2 parameters to the configured Streamlabs token endpoint.
    /// </summary>
    /// <param name="formFields">The form-urlencoded parameter map.</param>
    /// <param name="cancellationToken">A token to cancel the HTTP request.</param>
    /// <returns>The deserialized <see cref="StreamlabsOAuthTokenResponse"/>.</returns>
    private async Task<StreamlabsOAuthTokenResponse> SendTokenRequestAsync(
        Dictionary<string, string> formFields,
        CancellationToken cancellationToken)
    {
        using FormUrlEncodedContent content = new(formFields);
        using HttpResponseMessage response = await this._httpClient.PostAsync(this._tokenUri, content, cancellationToken).ConfigureAwait(false);
        _ = response.EnsureSuccessStatusCode();

        StreamlabsOAuthTokenResponse? payload = await response.Content
            .ReadFromJsonAsync<StreamlabsOAuthTokenResponse>(cancellationToken)
            .ConfigureAwait(false);

        return payload ?? throw new InvalidOperationException("Streamlabs returned an empty OAuth2 token response.");
    }

    /// <summary>
    /// Ensures a base URI ends with a trailing slash so relative path resolution preserves version path segments.
    /// </summary>
    /// <param name="uri">The base URI to normalize.</param>
    /// <returns>A URI guaranteed to end with <c>'/'</c>.</returns>
    private static Uri EnsureTrailingSlash(Uri uri)
    {
        ArgumentNullException.ThrowIfNull(uri);

        string text = uri.ToString();
        return text.EndsWith('/') ? uri : new Uri(text + "/");
    }
}
