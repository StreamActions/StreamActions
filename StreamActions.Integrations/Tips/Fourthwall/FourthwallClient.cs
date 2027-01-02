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

using StreamActions.Common.Attributes;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;

namespace StreamActions.Integrations.Tips.Fourthwall;

/// <summary>
/// HTTP client for Fourthwall Open API v1.0 supporting Platform App OAuth2 token exchanges and webhook registration.
/// </summary>
[DocParser("Fourthwall Open API and Webhooks", 292, "https://docs.fourthwall.com/llms.txt", "fourthwall/FourthwallParser")]
public sealed class FourthwallClient
{
    /// <summary>
    /// Gets the default Fourthwall Open API v1.0 base URI.
    /// </summary>
    public static Uri DefaultApiBaseUri { get; } = new("https://api.fourthwall.com/open-api/v1.0/");

    /// <summary>
    /// Gets the default Fourthwall Platform App OAuth2 token endpoint URI.
    /// </summary>
    public static Uri DefaultPlatformTokenUri { get; } = new("https://api.fourthwall.com/open-api/v1.0/platform/token");

    /// <summary>
    /// Caller-owned HTTP client used for outgoing requests.
    /// </summary>
    private readonly HttpClient _httpClient;

    /// <summary>
    /// Base URI for Fourthwall Open API v1.0 endpoints.
    /// </summary>
    private readonly Uri _apiBaseUri;

    /// <summary>
    /// Platform App OAuth2 token endpoint URI.
    /// </summary>
    private readonly Uri _platformTokenUri;

    /// <summary>
    /// Initializes a new instance of the <see cref="FourthwallClient"/> class.
    /// </summary>
    /// <param name="httpClient">The HTTP client instance used for outgoing requests.</param>
    /// <param name="apiBaseUri">Optional Open API base URI. Defaults to <see cref="DefaultApiBaseUri"/>.</param>
    /// <param name="platformTokenUri">Optional Platform App token URI. Defaults to <see cref="DefaultPlatformTokenUri"/>.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="httpClient"/> is <see langword="null"/>.</exception>
    public FourthwallClient(
        HttpClient httpClient,
        Uri? apiBaseUri = null,
        Uri? platformTokenUri = null)
    {
        ArgumentNullException.ThrowIfNull(httpClient);

        this._httpClient = httpClient;
        this._apiBaseUri = EnsureTrailingSlash(apiBaseUri ?? DefaultApiBaseUri);
        this._platformTokenUri = platformTokenUri ?? DefaultPlatformTokenUri;
    }

    /// <summary>
    /// Exchanges Platform App OAuth2 credentials, authorization code, or refresh token at <c>POST /open-api/v1.0/platform/token</c>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Typical HTTP status codes include: <c>200 OK</c> on success, <c>400 Bad Request</c> for invalid grant parameters,
    /// <c>401 Unauthorized</c> for invalid client credentials, <c>429 Too Many Requests</c> when rate limited,
    /// and <c>5xx</c> for transient server failures.
    /// </para>
    /// </remarks>
    /// <param name="request">The OAuth2 token request payload.</param>
    /// <param name="cancellationToken">A token to cancel the HTTP request.</param>
    /// <returns>The parsed <see cref="FourthwallOAuthTokenResponse"/>.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="request"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">Thrown when required fields for the selected grant type are blank.</exception>
    /// <exception cref="HttpRequestException">Thrown when the endpoint returns a non-success HTTP status code.</exception>
    /// <exception cref="InvalidOperationException">Thrown when the response body cannot be deserialized.</exception>
    public async Task<FourthwallOAuthTokenResponse> ExchangePlatformTokenAsync(
        FourthwallOAuthTokenRequest request,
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

        using FormUrlEncodedContent content = new(formFields);
        using HttpResponseMessage response = await this._httpClient.PostAsync(this._platformTokenUri, content, cancellationToken).ConfigureAwait(false);
        _ = response.EnsureSuccessStatusCode();

        FourthwallOAuthTokenResponse? payload = await response.Content
            .ReadFromJsonAsync<FourthwallOAuthTokenResponse>(cancellationToken)
            .ConfigureAwait(false);

        return payload ?? throw new InvalidOperationException("Fourthwall returned an empty Platform App token response.");
    }

    /// <summary>
    /// Registers a webhook endpoint via <c>POST /open-api/v1.0/webhooks</c> using Open API Basic authentication.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Typical HTTP status codes include: <c>200 OK</c> or <c>201 Created</c> on success, <c>400 Bad Request</c> for invalid URL or event types,
    /// <c>401 Unauthorized</c> for invalid Basic credentials, <c>429 Too Many Requests</c> when rate limited,
    /// and <c>5xx</c> for transient server failures.
    /// </para>
    /// <para>
    /// Fourthwall does not return the webhook HMAC signing secret from this endpoint; the signing secret must be copied
    /// from the Fourthwall dashboard into workspace secret storage.
    /// </para>
    /// </remarks>
    /// <param name="username">The Fourthwall Open API Basic Auth username.</param>
    /// <param name="password">The Fourthwall Open API Basic Auth password.</param>
    /// <param name="request">The webhook registration request.</param>
    /// <param name="cancellationToken">A token to cancel the HTTP request.</param>
    /// <returns>The created <see cref="FourthwallWebhookRegistrationResponse"/>.</returns>
    /// <exception cref="ArgumentException">Thrown when <paramref name="username"/> or <paramref name="password"/> is blank.</exception>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="request"/>, <see cref="FourthwallWebhookRegistrationRequest.Url"/>, or <see cref="FourthwallWebhookRegistrationRequest.AllowedTypes"/> is missing or empty.</exception>
    /// <exception cref="HttpRequestException">Thrown when the endpoint returns a non-success HTTP status code.</exception>
    /// <exception cref="InvalidOperationException">Thrown when the response body cannot be deserialized.</exception>
    public Task<FourthwallWebhookRegistrationResponse> RegisterWebhookWithBasicAuthAsync(
        string username,
        string password,
        FourthwallWebhookRegistrationRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(username);
        ArgumentException.ThrowIfNullOrWhiteSpace(password);

        string encodedCredentials = Convert.ToBase64String(Encoding.UTF8.GetBytes($"{username.Trim()}:{password.Trim()}"));
        return this.RegisterWebhookAsync(new AuthenticationHeaderValue("Basic", encodedCredentials), request, cancellationToken);
    }

    /// <summary>
    /// Registers a webhook endpoint via <c>POST /open-api/v1.0/webhooks</c> using a Platform App Bearer access token.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Typical HTTP status codes include: <c>200 OK</c> or <c>201 Created</c> on success, <c>400 Bad Request</c> for invalid URL or event types,
    /// <c>401 Unauthorized</c> for invalid Bearer tokens, <c>429 Too Many Requests</c> when rate limited,
    /// and <c>5xx</c> for transient server failures.
    /// </para>
    /// <para>
    /// Fourthwall does not return the webhook HMAC signing secret from this endpoint; the signing secret must be copied
    /// from the Fourthwall dashboard into workspace secret storage.
    /// </para>
    /// </remarks>
    /// <param name="accessToken">The Platform App Bearer access token.</param>
    /// <param name="request">The webhook registration request.</param>
    /// <param name="cancellationToken">A token to cancel the HTTP request.</param>
    /// <returns>The created <see cref="FourthwallWebhookRegistrationResponse"/>.</returns>
    /// <exception cref="ArgumentException">Thrown when <paramref name="accessToken"/> is blank.</exception>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="request"/>, <see cref="FourthwallWebhookRegistrationRequest.Url"/>, or <see cref="FourthwallWebhookRegistrationRequest.AllowedTypes"/> is missing or empty.</exception>
    /// <exception cref="HttpRequestException">Thrown when the endpoint returns a non-success HTTP status code.</exception>
    /// <exception cref="InvalidOperationException">Thrown when the response body cannot be deserialized.</exception>
    public Task<FourthwallWebhookRegistrationResponse> RegisterWebhookWithBearerTokenAsync(
        string accessToken,
        FourthwallWebhookRegistrationRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(accessToken);
        return this.RegisterWebhookAsync(new AuthenticationHeaderValue("Bearer", accessToken.Trim()), request, cancellationToken);
    }

    /// <summary>
    /// Sends the webhook registration POST request with the supplied authorization header.
    /// </summary>
    /// <param name="authorizationHeader">The Basic or Bearer authorization header.</param>
    /// <param name="request">The webhook registration payload.</param>
    /// <param name="cancellationToken">A token to cancel the HTTP request.</param>
    /// <returns>The parsed <see cref="FourthwallWebhookRegistrationResponse"/>.</returns>
    private async Task<FourthwallWebhookRegistrationResponse> RegisterWebhookAsync(
        AuthenticationHeaderValue authorizationHeader,
        FourthwallWebhookRegistrationRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(request.Url);

        string[] allowedTypes = request.AllowedTypes is null
            ? []
            : [.. request.AllowedTypes.Where(static t => !string.IsNullOrWhiteSpace(t)).Select(static t => t.Trim())];
        if (allowedTypes.Length == 0)
        {
            throw new ArgumentNullException(nameof(request), "At least one Fourthwall webhook event type is required.");
        }

        FourthwallWebhookRegistrationRequest normalizedRequest = new()
        {
            Url = request.Url,
            AllowedTypes = allowedTypes
        };

        Uri requestUri = new(this._apiBaseUri, "webhooks");
        using HttpRequestMessage message = new(HttpMethod.Post, requestUri)
        {
            Content = new StringContent(JsonSerializer.Serialize(normalizedRequest), Encoding.UTF8, "application/json")
        };
        message.Headers.Authorization = authorizationHeader;

        using HttpResponseMessage response = await this._httpClient.SendAsync(message, cancellationToken).ConfigureAwait(false);
        _ = response.EnsureSuccessStatusCode();

        FourthwallWebhookRegistrationResponse? payload = await response.Content
            .ReadFromJsonAsync<FourthwallWebhookRegistrationResponse>(cancellationToken)
            .ConfigureAwait(false);

        return payload ?? throw new InvalidOperationException("Fourthwall returned an empty webhook registration response.");
    }

    /// <summary>
    /// Ensures a base URI ends with a trailing slash so relative path resolution preserves version segments.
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
