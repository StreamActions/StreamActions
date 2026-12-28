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
using System.Text;
using System.Text.Json;

namespace StreamActions.Integrations.Tips.Patreon;

/// <summary>
/// HTTP client for Patreon OAuth2 authorization/token exchanges, campaign webhook registration, and member reconciliation.
/// </summary>
[DocParser("Patreon API and Webhooks", 290, "https://docs.patreon.com/", "patreon/PatreonParser")]
public sealed class PatreonClient
{
    /// <summary>
    /// Gets the default Patreon OAuth2 authorization endpoint URI.
    /// </summary>
    public static Uri DefaultAuthorizeUri { get; } = new("https://www.patreon.com/oauth2/authorize");

    /// <summary>
    /// Gets the default Patreon OAuth2 token endpoint URI.
    /// </summary>
    public static Uri DefaultTokenUri { get; } = new("https://www.patreon.com/api/oauth2/token");

    /// <summary>
    /// Gets the default Patreon API v2 base URI.
    /// </summary>
    public static Uri DefaultApiBaseUri { get; } = new("https://www.patreon.com/api/oauth2/v2/");

    /// <summary>
    /// Caller-owned HTTP client used for outgoing requests.
    /// </summary>
    private readonly HttpClient _httpClient;

    /// <summary>
    /// Base URI for Patreon API v2 REST endpoints.
    /// </summary>
    private readonly Uri _apiBaseUri;

    /// <summary>
    /// Patreon OAuth2 authorization endpoint URI.
    /// </summary>
    private readonly Uri _authorizeUri;

    /// <summary>
    /// Patreon OAuth2 token endpoint URI.
    /// </summary>
    private readonly Uri _tokenUri;

    /// <summary>
    /// Initializes a new instance of the <see cref="PatreonClient"/> class.
    /// </summary>
    /// <param name="httpClient">The HTTP client instance used for outgoing requests.</param>
    /// <param name="apiBaseUri">Optional API v2 base URI. Defaults to <see cref="DefaultApiBaseUri"/>.</param>
    /// <param name="authorizeUri">Optional OAuth2 authorization URI. Defaults to <see cref="DefaultAuthorizeUri"/>.</param>
    /// <param name="tokenUri">Optional OAuth2 token URI. Defaults to <see cref="DefaultTokenUri"/>.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="httpClient"/> is <see langword="null"/>.</exception>
    public PatreonClient(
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
    /// Builds a Patreon OAuth2 authorization URL using <see cref="PatreonScopes.Default"/> when no scopes are specified.
    /// </summary>
    /// <param name="request">The OAuth2 authorization request parameters.</param>
    /// <returns>The composed authorization <see cref="Uri"/>.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="request"/> or <see cref="PatreonOAuthAuthorizeRequest.RedirectUri"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">Thrown when <see cref="PatreonOAuthAuthorizeRequest.ClientId"/> is null, empty, or whitespace.</exception>
    public Uri BuildAuthorizationUrl(PatreonOAuthAuthorizeRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.ClientId);
        ArgumentNullException.ThrowIfNull(request.RedirectUri);

        IEnumerable<string> effectiveScopes = request.Scopes is { Count: > 0 }
            ? request.Scopes
            : PatreonScopes.Default;
        string scopeValue = string.Join(' ', effectiveScopes.Where(static s => !string.IsNullOrWhiteSpace(s)).Select(static s => s.Trim()));
        if (string.IsNullOrWhiteSpace(scopeValue))
        {
            scopeValue = string.Join(' ', PatreonScopes.Default);
        }

        NameValueCollection queryParameters = new()
        {
            ["response_type"] = string.IsNullOrWhiteSpace(request.ResponseType) ? "code" : request.ResponseType.Trim(),
            ["client_id"] = request.ClientId.Trim(),
            ["redirect_uri"] = request.RedirectUri.ToString(),
            ["scope"] = scopeValue
        };

        if (!string.IsNullOrWhiteSpace(request.State))
        {
            queryParameters["state"] = request.State.Trim();
        }

        return Util.BuildUri(this._authorizeUri, queryParameters);
    }

    /// <summary>
    /// Exchanges a Patreon OAuth2 authorization code for access and refresh tokens.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Calls <c>POST /api/oauth2/token</c>. Typical HTTP status codes include: <c>200 OK</c> on success,
    /// <c>400 Bad Request</c> for invalid authorization codes or redirect URIs, <c>401 Unauthorized</c> for invalid client credentials,
    /// <c>429 Too Many Requests</c> when rate limited, and <c>5xx</c> for transient server failures.
    /// </para>
    /// </remarks>
    /// <param name="request">The token request parameters.</param>
    /// <param name="cancellationToken">A token to cancel the HTTP request.</param>
    /// <returns>The parsed <see cref="PatreonOAuthTokenResponse"/>.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="request"/> or <see cref="PatreonOAuthTokenRequest.RedirectUri"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">Thrown when required credentials or code fields are blank.</exception>
    /// <exception cref="HttpRequestException">Thrown when the endpoint returns a non-success HTTP status code.</exception>
    /// <exception cref="InvalidOperationException">Thrown when the response body cannot be deserialized.</exception>
    public async Task<PatreonOAuthTokenResponse> ExchangeAuthorizationCodeAsync(
        PatreonOAuthTokenRequest request,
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
            ["code"] = request.Code.Trim(),
            ["client_id"] = request.ClientId.Trim(),
            ["client_secret"] = request.ClientSecret.Trim(),
            ["redirect_uri"] = request.RedirectUri.ToString()
        };

        return await this.SendTokenRequestAsync(formFields, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Exchanges a Patreon OAuth2 refresh token for a fresh token pair.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Calls <c>POST /api/oauth2/token</c>. Typical HTTP status codes include: <c>200 OK</c> on success,
    /// <c>400 Bad Request</c> or <c>401 Unauthorized</c> for invalid or revoked tokens,
    /// <c>429 Too Many Requests</c> when rate limited, and <c>5xx</c> for transient server failures.
    /// </para>
    /// </remarks>
    /// <param name="request">The refresh request parameters.</param>
    /// <param name="cancellationToken">A token to cancel the HTTP request.</param>
    /// <returns>The parsed <see cref="PatreonOAuthTokenResponse"/>.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="request"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">Thrown when required credentials or refresh token fields are blank.</exception>
    /// <exception cref="HttpRequestException">Thrown when the endpoint returns a non-success HTTP status code.</exception>
    /// <exception cref="InvalidOperationException">Thrown when the response body cannot be deserialized.</exception>
    public async Task<PatreonOAuthTokenResponse> RefreshAccessTokenAsync(
        PatreonOAuthTokenRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.ClientId);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.ClientSecret);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.RefreshToken);

        Dictionary<string, string> formFields = new()
        {
            ["grant_type"] = "refresh_token",
            ["refresh_token"] = request.RefreshToken.Trim(),
            ["client_id"] = request.ClientId.Trim(),
            ["client_secret"] = request.ClientSecret.Trim()
        };

        return await this.SendTokenRequestAsync(formFields, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Registers a campaign webhook via <c>POST /api/oauth2/v2/webhooks</c>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Typical HTTP status codes include: <c>201 Created</c> or <c>200 OK</c> on success, <c>400 Bad Request</c> for invalid triggers or URIs,
    /// <c>401 Unauthorized</c> for invalid bearer tokens, <c>403 Forbidden</c> when missing the <c>w:campaigns.webhook</c> scope,
    /// <c>429 Too Many Requests</c> when rate limited, and <c>5xx</c> for transient server failures.
    /// </para>
    /// </remarks>
    /// <param name="accessToken">The Patreon bearer access token.</param>
    /// <param name="request">The webhook registration payload.</param>
    /// <param name="cancellationToken">A token to cancel the HTTP request.</param>
    /// <returns>The created <see cref="PatreonWebhookRecord"/>.</returns>
    /// <exception cref="ArgumentException">Thrown when <paramref name="accessToken"/> or <see cref="PatreonWebhookRegistrationRequest.CampaignId"/> is blank.</exception>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="request"/>, <see cref="PatreonWebhookRegistrationRequest.Uri"/>, or <see cref="PatreonWebhookRegistrationRequest.Triggers"/> is missing or empty.</exception>
    /// <exception cref="HttpRequestException">Thrown when the endpoint returns a non-success HTTP status code.</exception>
    /// <exception cref="InvalidOperationException">Thrown when the response does not contain a valid webhook resource.</exception>
    public async Task<PatreonWebhookRecord> RegisterWebhookAsync(
        string accessToken,
        PatreonWebhookRegistrationRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(accessToken);
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.CampaignId);
        ArgumentNullException.ThrowIfNull(request.Uri);

        string[] triggers = request.Triggers is null
            ? []
            : [.. request.Triggers.Where(static t => !string.IsNullOrWhiteSpace(t)).Select(static t => t.Trim())];
        if (triggers.Length == 0)
        {
            throw new ArgumentNullException(nameof(request), "At least one Patreon webhook trigger is required.");
        }

        object payload = new
        {
            data = new
            {
                type = "webhook",
                attributes = new
                {
                    triggers,
                    uri = request.Uri.ToString()
                },
                relationships = new
                {
                    campaign = new
                    {
                        data = new
                        {
                            type = "campaign",
                            id = request.CampaignId.Trim()
                        }
                    }
                }
            }
        };

        Uri requestUri = new(this._apiBaseUri, "webhooks");
        using HttpRequestMessage message = new(HttpMethod.Post, requestUri)
        {
            Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json")
        };
        message.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken.Trim());

        using HttpResponseMessage response = await this._httpClient.SendAsync(message, cancellationToken).ConfigureAwait(false);
        _ = response.EnsureSuccessStatusCode();

        using JsonDocument document = await ReadJsonDocumentAsync(response, cancellationToken).ConfigureAwait(false);
        return document.RootElement.ValueKind != JsonValueKind.Object
            || !PatreonJsonApiResolver.TryGetProperty(document.RootElement, "data", out JsonElement dataElement)
            ? throw new InvalidOperationException("Patreon returned an invalid webhook registration response.")
            : PatreonJsonApiResolver.ResolveWebhook(dataElement)
            ?? throw new InvalidOperationException("Patreon returned an empty webhook resource.");
    }

    /// <summary>
    /// Retrieves campaigns accessible to the authenticated creator via <c>GET /api/oauth2/v2/campaigns</c>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Typical HTTP status codes include: <c>200 OK</c> on success, <c>401 Unauthorized</c> when the token is invalid,
    /// <c>403 Forbidden</c> when missing the <c>campaigns</c> scope, <c>429 Too Many Requests</c> when rate limited,
    /// and <c>5xx</c> for transient server failures.
    /// </para>
    /// </remarks>
    /// <param name="accessToken">The Patreon bearer access token.</param>
    /// <param name="cancellationToken">A token to cancel the HTTP request.</param>
    /// <returns>The parsed list of <see cref="PatreonCampaign"/> records.</returns>
    /// <exception cref="ArgumentException">Thrown when <paramref name="accessToken"/> is null, empty, or whitespace.</exception>
    /// <exception cref="HttpRequestException">Thrown when the endpoint returns a non-success HTTP status code.</exception>
    public async Task<IReadOnlyList<PatreonCampaign>> GetCampaignsAsync(
        string accessToken,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(accessToken);

        NameValueCollection queryParameters = new()
        {
            ["fields[campaign]"] = "creation_name,summary,vanity,url,patron_count"
        };

        Uri requestUri = Util.BuildUri(new Uri(this._apiBaseUri, "campaigns"), queryParameters);
        using HttpRequestMessage message = new(HttpMethod.Get, requestUri);
        message.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken.Trim());

        using HttpResponseMessage response = await this._httpClient.SendAsync(message, cancellationToken).ConfigureAwait(false);
        _ = response.EnsureSuccessStatusCode();

        using JsonDocument document = await ReadJsonDocumentAsync(response, cancellationToken).ConfigureAwait(false);
        if (document.RootElement.ValueKind != JsonValueKind.Object
            || !PatreonJsonApiResolver.TryGetProperty(document.RootElement, "data", out JsonElement dataElement)
            || dataElement.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        List<PatreonCampaign> campaigns = [];
        foreach (JsonElement item in dataElement.EnumerateArray())
        {
            PatreonCampaign? campaign = PatreonJsonApiResolver.ResolveCampaign(item);
            if (campaign is not null)
            {
                campaigns.Add(campaign);
            }
        }

        return campaigns;
    }

    /// <summary>
    /// Fetches a page of campaign members via <c>GET /api/oauth2/v2/campaigns/{campaignId}/members</c>,
    /// resolving <c>included</c> user and entitled tier relationships.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Typical HTTP status codes include: <c>200 OK</c> on success, <c>401 Unauthorized</c> when the token is invalid,
    /// <c>403 Forbidden</c> when missing the <c>campaigns.members</c> scope, <c>404 Not Found</c> for an unknown campaign ID,
    /// <c>429 Too Many Requests</c> when rate limited, and <c>5xx</c> for transient server failures.
    /// </para>
    /// </remarks>
    /// <param name="accessToken">The Patreon bearer access token.</param>
    /// <param name="campaignId">The Patreon campaign identifier.</param>
    /// <param name="pageCursor">Optional cursor from a prior <see cref="PatreonMembersPage.NextCursor"/>.</param>
    /// <param name="pageSize">Optional maximum number of members to request per page.</param>
    /// <param name="cancellationToken">A token to cancel the HTTP request.</param>
    /// <returns>A <see cref="PatreonMembersPage"/> containing resolved members and pagination metadata.</returns>
    /// <exception cref="ArgumentException">Thrown when <paramref name="accessToken"/> or <paramref name="campaignId"/> is blank.</exception>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="pageSize"/> is less than or equal to zero.</exception>
    /// <exception cref="HttpRequestException">Thrown when the endpoint returns a non-success HTTP status code.</exception>
    public async Task<PatreonMembersPage> GetCampaignMembersAsync(
        string accessToken,
        string campaignId,
        string? pageCursor = null,
        int? pageSize = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(accessToken);
        ArgumentException.ThrowIfNullOrWhiteSpace(campaignId);
        if (pageSize is <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(pageSize), pageSize, "Page size must be a positive integer.");
        }

        NameValueCollection queryParameters = new()
        {
            ["include"] = "currently_entitled_tiers,user",
            ["fields[member]"] = "full_name,patron_status,lifetime_support_cents,currently_entitled_amount_cents,will_pay_amount_cents,last_charge_status,last_charge_date,pledge_relationship_start",
            ["fields[tier]"] = "title,amount_cents,description",
            ["fields[user]"] = "full_name,vanity"
        };

        if (!string.IsNullOrWhiteSpace(pageCursor))
        {
            queryParameters["page[cursor]"] = pageCursor.Trim();
        }

        if (pageSize.HasValue)
        {
            queryParameters["page[count]"] = pageSize.Value.ToString(CultureInfo.InvariantCulture);
        }

        string escapedCampaignId = Uri.EscapeDataString(campaignId.Trim());
        Uri requestUri = Util.BuildUri(new Uri(this._apiBaseUri, $"campaigns/{escapedCampaignId}/members"), queryParameters);
        using HttpRequestMessage message = new(HttpMethod.Get, requestUri);
        message.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken.Trim());

        using HttpResponseMessage response = await this._httpClient.SendAsync(message, cancellationToken).ConfigureAwait(false);
        _ = response.EnsureSuccessStatusCode();

        using JsonDocument document = await ReadJsonDocumentAsync(response, cancellationToken).ConfigureAwait(false);
        JsonElement root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object)
        {
            return new() { Members = [] };
        }

        Dictionary<string, JsonElement> includedIndex = PatreonJsonApiResolver.BuildIncludedIndex(root, out _);
        List<PatreonMember> members = [];
        if (PatreonJsonApiResolver.TryGetProperty(root, "data", out JsonElement dataElement) && dataElement.ValueKind == JsonValueKind.Array)
        {
            foreach (JsonElement item in dataElement.EnumerateArray())
            {
                PatreonMember? member = PatreonJsonApiResolver.ResolveMember(item, includedIndex);
                if (member is not null)
                {
                    members.Add(member);
                }
            }
        }

        string? nextCursor = null;
        int? total = null;
        if (PatreonJsonApiResolver.TryGetProperty(root, "meta", out JsonElement metaElement)
            && metaElement.ValueKind == JsonValueKind.Object
            && PatreonJsonApiResolver.TryGetProperty(metaElement, "pagination", out JsonElement paginationElement)
            && paginationElement.ValueKind == JsonValueKind.Object)
        {
            total = PatreonJsonApiResolver.ReadInt32(paginationElement, "total");
            if (PatreonJsonApiResolver.TryGetProperty(paginationElement, "cursors", out JsonElement cursorsElement)
                && cursorsElement.ValueKind == JsonValueKind.Object)
            {
                nextCursor = PatreonJsonApiResolver.ReadString(cursorsElement, "next");
            }
        }

        return new()
        {
            Members = members,
            NextCursor = nextCursor,
            Total = total
        };
    }

    /// <summary>
    /// Posts form-encoded OAuth2 parameters to the configured Patreon token endpoint.
    /// </summary>
    /// <param name="formFields">The form-urlencoded parameter map.</param>
    /// <param name="cancellationToken">A token to cancel the HTTP request.</param>
    /// <returns>The deserialized <see cref="PatreonOAuthTokenResponse"/>.</returns>
    private async Task<PatreonOAuthTokenResponse> SendTokenRequestAsync(
        Dictionary<string, string> formFields,
        CancellationToken cancellationToken)
    {
        using FormUrlEncodedContent content = new(formFields);
        using HttpResponseMessage response = await this._httpClient.PostAsync(this._tokenUri, content, cancellationToken).ConfigureAwait(false);
        _ = response.EnsureSuccessStatusCode();

        PatreonOAuthTokenResponse? payload = await response.Content
            .ReadFromJsonAsync<PatreonOAuthTokenResponse>(cancellationToken)
            .ConfigureAwait(false);

        return payload ?? throw new InvalidOperationException("Patreon returned an empty OAuth2 token response.");
    }

    /// <summary>
    /// Reads and parses a JSON response body into a <see cref="JsonDocument"/>.
    /// </summary>
    /// <param name="response">The HTTP response message.</param>
    /// <param name="cancellationToken">A token to cancel reading the response stream.</param>
    /// <returns>The parsed <see cref="JsonDocument"/>.</returns>
    private static async Task<JsonDocument> ReadJsonDocumentAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        Stream contentStream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        await using (contentStream.ConfigureAwait(false))
        {
            return await JsonDocument.ParseAsync(contentStream, cancellationToken: cancellationToken).ConfigureAwait(false);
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
