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
using System.Text.Json;

namespace StreamActions.Integrations.Tips.BuyMeACoffee;

/// <summary>
/// HTTP client for Buy Me a Coffee REST v1 endpoints supporting Bearer authentication and Laravel-style pagination.
/// </summary>
[DocParser("Buy Me a Coffee Webhooks OpenAPI", 291, "https://cdn.buymeacoffee.com/assets/integrations/bmc-webhooks-openapi.json", "buymeacoffee/BuyMeACoffeeParser")]
[DocParser("Buy Me a Coffee Developer Portal", 291, "https://developers.buymeacoffee.com/", "buymeacoffee/BuyMeACoffeeParser")]
public sealed class BuyMeACoffeeClient
{
    /// <summary>
    /// Gets the default Buy Me a Coffee REST v1 base URI.
    /// </summary>
    public static Uri DefaultApiBaseUri { get; } = new("https://developers.buymeacoffee.com/api/v1/");

    /// <summary>
    /// Caller-owned HTTP client used for outgoing requests.
    /// </summary>
    private readonly HttpClient _httpClient;

    /// <summary>
    /// Base URI for Buy Me a Coffee REST v1 endpoints.
    /// </summary>
    private readonly Uri _apiBaseUri;

    /// <summary>
    /// Initializes a new instance of the <see cref="BuyMeACoffeeClient"/> class.
    /// </summary>
    /// <param name="httpClient">The HTTP client instance used for outgoing requests.</param>
    /// <param name="apiBaseUri">Optional base URI. Defaults to <see cref="DefaultApiBaseUri"/>.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="httpClient"/> is <see langword="null"/>.</exception>
    public BuyMeACoffeeClient(HttpClient httpClient, Uri? apiBaseUri = null)
    {
        ArgumentNullException.ThrowIfNull(httpClient);

        this._httpClient = httpClient;
        this._apiBaseUri = EnsureTrailingSlash(apiBaseUri ?? DefaultApiBaseUri);
    }

    /// <summary>
    /// Retrieves a paginated list of one-time supporters from <c>GET /supporters</c>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Typical HTTP status codes include: <c>200 OK</c> on success, <c>401 Unauthorized</c> when the Bearer token is invalid,
    /// <c>429 Too Many Requests</c> when rate limited, and <c>5xx</c> for transient server failures.
    /// </para>
    /// </remarks>
    /// <param name="accessToken">The Buy Me a Coffee personal access token.</param>
    /// <param name="page">Optional 1-based page number.</param>
    /// <param name="cancellationToken">A token to cancel the HTTP request.</param>
    /// <returns>The parsed <see cref="BuyMeACoffeePagedResponse{T}"/> of supporters.</returns>
    /// <exception cref="ArgumentException">Thrown when <paramref name="accessToken"/> is null, empty, or whitespace.</exception>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="page"/> is less than or equal to zero.</exception>
    /// <exception cref="HttpRequestException">Thrown when the endpoint returns a non-success HTTP status code.</exception>
    public Task<BuyMeACoffeePagedResponse<BuyMeACoffeeSupporter>> GetSupportersAsync(
        string accessToken,
        int? page = null,
        CancellationToken cancellationToken = default) =>
        this.GetPagedAsync(accessToken, "supporters", status: null, page, BuyMeACoffeeSupporter.FromJsonElement, cancellationToken);

    /// <summary>
    /// Retrieves a paginated list of recurring memberships from <c>GET /subscriptions</c>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Typical HTTP status codes include: <c>200 OK</c> on success, <c>401 Unauthorized</c> when the Bearer token is invalid,
    /// <c>429 Too Many Requests</c> when rate limited, and <c>5xx</c> for transient server failures.
    /// </para>
    /// </remarks>
    /// <param name="accessToken">The Buy Me a Coffee personal access token.</param>
    /// <param name="status">Optional subscription status filter (for example, <c>active</c>, <c>inactive</c>, or <c>all</c>).</param>
    /// <param name="page">Optional 1-based page number.</param>
    /// <param name="cancellationToken">A token to cancel the HTTP request.</param>
    /// <returns>The parsed <see cref="BuyMeACoffeePagedResponse{T}"/> of subscriptions.</returns>
    /// <exception cref="ArgumentException">Thrown when <paramref name="accessToken"/> is null, empty, or whitespace.</exception>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="page"/> is less than or equal to zero.</exception>
    /// <exception cref="HttpRequestException">Thrown when the endpoint returns a non-success HTTP status code.</exception>
    public Task<BuyMeACoffeePagedResponse<BuyMeACoffeeSubscription>> GetSubscriptionsAsync(
        string accessToken,
        string? status = null,
        int? page = null,
        CancellationToken cancellationToken = default) =>
        this.GetPagedAsync(accessToken, "subscriptions", status, page, BuyMeACoffeeSubscription.FromJsonElement, cancellationToken);

    /// <summary>
    /// Retrieves a paginated list of extra purchases or catalog items from <c>GET /extras</c>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Typical HTTP status codes include: <c>200 OK</c> on success, <c>401 Unauthorized</c> when the Bearer token is invalid,
    /// <c>429 Too Many Requests</c> when rate limited, and <c>5xx</c> for transient server failures.
    /// </para>
    /// </remarks>
    /// <param name="accessToken">The Buy Me a Coffee personal access token.</param>
    /// <param name="page">Optional 1-based page number.</param>
    /// <param name="cancellationToken">A token to cancel the HTTP request.</param>
    /// <returns>The parsed <see cref="BuyMeACoffeePagedResponse{T}"/> of extras.</returns>
    /// <exception cref="ArgumentException">Thrown when <paramref name="accessToken"/> is null, empty, or whitespace.</exception>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="page"/> is less than or equal to zero.</exception>
    /// <exception cref="HttpRequestException">Thrown when the endpoint returns a non-success HTTP status code.</exception>
    public Task<BuyMeACoffeePagedResponse<BuyMeACoffeeExtra>> GetExtrasAsync(
        string accessToken,
        int? page = null,
        CancellationToken cancellationToken = default) =>
        this.GetPagedAsync(accessToken, "extras", status: null, page, BuyMeACoffeeExtra.FromJsonElement, cancellationToken);

    /// <summary>
    /// Sends a Bearer-authenticated GET request and parses a Laravel-style paginated JSON envelope.
    /// </summary>
    /// <typeparam name="T">The item record type.</typeparam>
    /// <param name="accessToken">The Bearer token.</param>
    /// <param name="relativePath">The relative endpoint path.</param>
    /// <param name="status">Optional status filter query parameter.</param>
    /// <param name="page">Optional 1-based page number query parameter.</param>
    /// <param name="itemParser">Delegate converting each item element into <typeparamref name="T"/>.</param>
    /// <param name="cancellationToken">A token to cancel the HTTP request.</param>
    /// <returns>The parsed paginated response.</returns>
    private async Task<BuyMeACoffeePagedResponse<T>> GetPagedAsync<T>(
        string accessToken,
        string relativePath,
        string? status,
        int? page,
        Func<JsonElement, T?> itemParser,
        CancellationToken cancellationToken) where T : class
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(accessToken);
        if (page is <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(page), page, "Page number must be a positive integer.");
        }

        NameValueCollection queryParameters = [];
        if (!string.IsNullOrWhiteSpace(status))
        {
            queryParameters["status"] = status.Trim();
        }

        if (page.HasValue)
        {
            queryParameters["page"] = page.Value.ToString(CultureInfo.InvariantCulture);
        }

        Uri requestUri = Util.BuildUri(new Uri(this._apiBaseUri, relativePath), queryParameters);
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
            return BuyMeACoffeeJsonParser.ParsePagedResponse(document.RootElement, itemParser);
        }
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
