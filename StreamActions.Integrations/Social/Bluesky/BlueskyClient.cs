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
using System.Buffers.Text;
using System.Collections.Specialized;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace StreamActions.Integrations.Social.Bluesky;

/// <summary>
/// Client for Bluesky / AT Protocol supporting dual authentication (OAuth 2.1 with PAR, PKCE <c>S256</c>,
/// and ES256 DPoP nonce retry, plus App Password session fallback), blob uploads, post record publishing,
/// author feeds, read-only notification polling, batched <c>getPosts</c>, repost lists, and identity lookup.
/// </summary>
[DocParser("Bluesky API Docs", 298, "https://endpoints.bsky.app/openapi.bluesky-app.json", "bluesky/BlueskyParser")]
[DocParser("ATProto XRPC Specification", 298, "https://atproto.com/specs/xrpc", "bluesky/BlueskyParser")]
[DocParser("ATProto DID Specification", 298, "https://atproto.com/specs/did", "bluesky/BlueskyParser")]
public sealed class BlueskyClient
{
    /// <summary>
    /// Maximum allowed byte size for external thumbnail and image blob uploads (<c>1 MiB</c>).
    /// </summary>
    public const int MaxThumbnailBytes = 1_048_576;

    /// <summary>
    /// Maximum number of ATProto post URIs sent per <c>app.bsky.feed.getPosts</c> batch request.
    /// </summary>
    public const int MaxGetPostsBatchSize = 25;

    /// <summary>
    /// Default OAuth scope string for ATProto client metadata and authorization requests.
    /// </summary>
    public const string DefaultOAuthScope = "atproto transition:generic";

    /// <summary>
    /// HTTP response header carrying a server-issued DPoP nonce.
    /// </summary>
    public const string DpopNonceHeader = "DPoP-Nonce";

    /// <summary>
    /// HTTP request header carrying the compact ES256 DPoP proof JWT.
    /// </summary>
    public const string DpopHeader = "DPoP";

    /// <summary>
    /// Lexicon type discriminator for deleted or missing post tombstones.
    /// </summary>
    public const string NotFoundPostType = "app.bsky.feed.defs#notFoundPost";

    /// <summary>
    /// Lexicon type discriminator for blocked post tombstones.
    /// </summary>
    public const string BlockedPostType = "app.bsky.feed.defs#blockedPost";

    /// <summary>
    /// Gets the canonical public Bluesky PDS base URI.
    /// </summary>
    public static Uri DefaultServiceUri { get; } = new("https://bsky.social/");

    /// <summary>
    /// Gets the canonical PLC directory base URI for <c>did:plc</c> resolution.
    /// </summary>
    public static Uri DefaultPlcDirectoryUri { get; } = new("https://plc.directory/");

    /// <summary>
    /// JSON serializer options omitting null properties when serializing ATProto records.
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
    /// PLC directory base URI used to resolve <c>did:plc</c> documents.
    /// </summary>
    private readonly Uri _plcDirectoryUri;

    /// <summary>
    /// Optional DPoP proof generator used for OAuth 2.1 requests and nonce retries.
    /// </summary>
    private readonly BlueskyDpopProofGenerator? _dpopProofGenerator;

    /// <summary>
    /// When <see langword="true"/>, permits loopback hosts for offline Kestrel tests.
    /// </summary>
    private readonly bool _allowLoopbackForTesting;

    /// <summary>
    /// Initializes a new instance of the <see cref="BlueskyClient"/> class.
    /// </summary>
    /// <param name="httpClient">The HTTP client used for outbound requests.</param>
    /// <param name="serviceUri">Optional PDS base URI; defaults to <see cref="DefaultServiceUri"/>.</param>
    /// <param name="dpopProofGenerator">Optional DPoP proof generator required when issuing OAuth 2.1 DPoP requests.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="httpClient"/> is <see langword="null"/>.</exception>
    public BlueskyClient(
        HttpClient httpClient,
        Uri? serviceUri = null,
        BlueskyDpopProofGenerator? dpopProofGenerator = null)
        : this(httpClient, serviceUri, DefaultPlcDirectoryUri, dpopProofGenerator, allowLoopbackForTesting: false)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="BlueskyClient"/> class with configurable endpoints for offline tests.
    /// </summary>
    /// <param name="httpClient">The HTTP client used for outbound requests.</param>
    /// <param name="serviceUri">Optional PDS base URI.</param>
    /// <param name="plcDirectoryUri">Optional PLC directory base URI.</param>
    /// <param name="dpopProofGenerator">Optional DPoP proof generator.</param>
    /// <param name="allowLoopbackForTesting">When <see langword="true"/>, allows loopback HTTP servers during testing.</param>
    internal BlueskyClient(
        HttpClient httpClient,
        Uri? serviceUri,
        Uri? plcDirectoryUri,
        BlueskyDpopProofGenerator? dpopProofGenerator = null,
        bool allowLoopbackForTesting = false)
    {
        ArgumentNullException.ThrowIfNull(httpClient);

        this._httpClient = httpClient;
        this._allowLoopbackForTesting = allowLoopbackForTesting;
        this.ServiceUri = EnsureTrailingSlash(ValidateEndpointUri(serviceUri ?? DefaultServiceUri, allowLoopbackForTesting, nameof(serviceUri)));
        this._plcDirectoryUri = EnsureTrailingSlash(ValidateEndpointUri(plcDirectoryUri ?? DefaultPlcDirectoryUri, allowLoopbackForTesting, nameof(plcDirectoryUri)));
        this._dpopProofGenerator = dpopProofGenerator;
    }

    /// <summary>
    /// Gets the active PDS base URI ending with a trailing slash.
    /// </summary>
    public Uri ServiceUri { get; }

    /// <summary>
    /// Generates a PKCE <c>S256</c> verifier and challenge pair.
    /// </summary>
    /// <param name="codeVerifier">Optional explicit verifier; when omitted, 32 random bytes are Base64URL-encoded.</param>
    /// <returns>The generated <see cref="BlueskyPkceChallenge"/>.</returns>
    public static BlueskyPkceChallenge CreatePkceChallenge(string? codeVerifier = null)
    {
        string verifier = string.IsNullOrWhiteSpace(codeVerifier)
            ? Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(32))
            : codeVerifier.Trim();
        string challenge = Base64Url.EncodeToString(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));
        return new BlueskyPkceChallenge(verifier, challenge, "S256");
    }

    /// <summary>
    /// Builds an ATProto OAuth 2.1 <c>client-metadata.json</c> descriptor configured for DPoP-bound public clients.
    /// </summary>
    /// <param name="clientId">The HTTPS URL where the client metadata document is hosted.</param>
    /// <param name="clientName">The human-readable application name.</param>
    /// <param name="clientUri">The application homepage URI.</param>
    /// <param name="redirectUris">Permitted OAuth redirect URIs.</param>
    /// <param name="scope">Optional scope string (defaults to <see cref="DefaultOAuthScope"/>).</param>
    /// <param name="applicationType">The OAuth application type (<c>web</c> or <c>native</c>).</param>
    /// <returns>The constructed <see cref="BlueskyOAuthClientMetadata"/>.</returns>
    public static BlueskyOAuthClientMetadata BuildClientMetadata(
        Uri clientId,
        string clientName,
        Uri clientUri,
        IReadOnlyList<Uri> redirectUris,
        string? scope = null,
        string applicationType = "web")
    {
        ArgumentNullException.ThrowIfNull(clientId);
        ArgumentException.ThrowIfNullOrWhiteSpace(clientName);
        ArgumentNullException.ThrowIfNull(clientUri);
        ArgumentNullException.ThrowIfNull(redirectUris);
        return redirectUris.Count == 0
            ? throw new ArgumentException("At least one redirect URI is required.", nameof(redirectUris))
            : new BlueskyOAuthClientMetadata
            {
                ClientId = clientId,
                ClientName = clientName.Trim(),
                ClientUri = clientUri,
                RedirectUris = redirectUris,
                Scope = string.IsNullOrWhiteSpace(scope) ? DefaultOAuthScope : scope.Trim(),
                GrantTypes = ["authorization_code", "refresh_token"],
                ResponseTypes = ["code"],
                TokenEndpointAuthMethod = "none",
                ApplicationType = string.IsNullOrWhiteSpace(applicationType) ? "web" : applicationType.Trim(),
                DpopBoundAccessTokens = true
            };
    }

    /// <summary>
    /// Converts an ATProto post URI (<c>at://&lt;did&gt;/app.bsky.feed.post/&lt;rkey&gt;</c>)
    /// into its canonical <c>https://bsky.app/profile/{handleOrDid}/post/{rkey}</c> web URL.
    /// </summary>
    /// <param name="atUri">The ATProto <c>at://</c> post identifier.</param>
    /// <param name="handleOrDid">Optional preferred handle (falls back to the DID embedded in <paramref name="atUri"/>).</param>
    /// <returns>The canonical Bluesky web <see cref="Uri"/>, or <see langword="null"/> when <paramref name="atUri"/> is not a valid post URI.</returns>
    [SuppressMessage("Design", "CA1054:URI-like parameters should not be strings", Justification = "ATProto at:// identifiers embed DID colons that are incompatible with System.Uri host parsing.")]
    public static Uri? ConvertAtUriToWebUrl(string? atUri, string? handleOrDid = null)
    {
        if (string.IsNullOrWhiteSpace(atUri) || !atUri.StartsWith("at://", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        string remainder = atUri["at://".Length..];
        string[] segments = remainder.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (segments.Length != 3 || !string.Equals(segments[1], "app.bsky.feed.post", StringComparison.Ordinal))
        {
            return null;
        }

        string actor = string.IsNullOrWhiteSpace(handleOrDid) ? segments[0] : handleOrDid.Trim().TrimStart('@');
        string rkey = segments[2];
        return new Uri($"https://bsky.app/profile/{Uri.EscapeDataString(actor)}/post/{Uri.EscapeDataString(rkey)}");
    }

    /// <summary>
    /// Determines whether a <see cref="BlueskyPostView"/> represents a <c>#notFoundPost</c> or <c>#blockedPost</c> tombstone.
    /// </summary>
    /// <param name="post">The post view to inspect.</param>
    /// <returns><see langword="true"/> when the post is a tombstone or missing its URI; otherwise <see langword="false"/>.</returns>
    public static bool IsTombstonePost(BlueskyPostView? post) =>
        post is null
        || string.IsNullOrWhiteSpace(post.Uri)
        || string.Equals(post.Type, NotFoundPostType, StringComparison.Ordinal)
        || string.Equals(post.Type, BlockedPostType, StringComparison.Ordinal);

    /// <summary>
    /// Resolves a Bluesky handle to its DID via <c>GET /xrpc/com.atproto.identity.resolveHandle</c>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Returns <see langword="null"/> when the server responds with <c>400 Bad Request</c> or <c>404 Not Found</c>.
    /// Other possible HTTP status codes include: <c>200 OK</c> on success, <c>429 Too Many Requests</c>, and <c>5xx</c>.
    /// </para>
    /// </remarks>
    /// <param name="handle">The Bluesky handle (with or without leading <c>@</c>).</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The resolved DID string, or <see langword="null"/> when not found.</returns>
    public async Task<string?> ResolveHandleAsync(string handle, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(handle);

        NameValueCollection query = new()
        {
            ["handle"] = handle.Trim().TrimStart('@')
        };

        Uri endpoint = Util.BuildUri(new Uri(this.ServiceUri, "xrpc/com.atproto.identity.resolveHandle"), query);
        using HttpRequestMessage request = new(HttpMethod.Get, endpoint);
        using HttpResponseMessage response = await this._httpClient.SendAsync(request, cancellationToken).ConfigureAwait(false);

        if (response.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.BadRequest)
        {
            return null;
        }

        _ = response.EnsureSuccessStatusCode();
        BlueskyResolveHandleResponse? payload = await response.Content
            .ReadFromJsonAsync<BlueskyResolveHandleResponse>(_jsonOptions, cancellationToken)
            .ConfigureAwait(false);

        return string.IsNullOrWhiteSpace(payload?.Did) ? null : payload.Did.Trim();
    }

    /// <summary>
    /// Resolves the Personal Data Server (PDS) endpoint URI from a <c>did:plc</c> or <c>did:web</c> document.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Possible HTTP status codes include: <c>200 OK</c> on success, <c>404 Not Found</c> for unknown DIDs,
    /// <c>429 Too Many Requests</c>, and <c>5xx</c>.
    /// </para>
    /// </remarks>
    /// <param name="did">The decentralized identifier (<c>did:plc:...</c> or <c>did:web:...</c>).</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The discovered PDS service endpoint <see cref="Uri"/>.</returns>
    public async Task<Uri> ResolvePdsEndpointAsync(string did, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(did);
        string trimmed = did.Trim();

        Uri docUri;
        if (trimmed.StartsWith("did:plc:", StringComparison.OrdinalIgnoreCase))
        {
            docUri = new Uri(this._plcDirectoryUri, Uri.EscapeDataString(trimmed));
        }
        else if (trimmed.StartsWith("did:web:", StringComparison.OrdinalIgnoreCase))
        {
            string webHost = Uri.UnescapeDataString(trimmed["did:web:".Length..]);
            docUri = ValidateEndpointUri(new Uri($"https://{webHost}/.well-known/did.json"), this._allowLoopbackForTesting, nameof(did));
        }
        else
        {
            throw new NotSupportedException($"Unsupported DID method for PDS discovery: '{trimmed}'.");
        }

        using HttpRequestMessage request = new(HttpMethod.Get, docUri);
        using HttpResponseMessage response = await this._httpClient.SendAsync(request, cancellationToken).ConfigureAwait(false);
        _ = response.EnsureSuccessStatusCode();

        BlueskyDidDocument? doc = await response.Content
            .ReadFromJsonAsync<BlueskyDidDocument>(_jsonOptions, cancellationToken)
            .ConfigureAwait(false);

        BlueskyDidService? pdsService = doc?.Service?.FirstOrDefault(service =>
            string.Equals(service.Type, "AtprotoPersonalDataServer", StringComparison.Ordinal)
            || string.Equals(service.Id, "#atproto_pds", StringComparison.Ordinal));

        return pdsService?.ServiceEndpoint is null
            ? throw new InvalidOperationException($"DID document for '{trimmed}' did not declare an AtprotoPersonalDataServer endpoint.")
            : EnsureTrailingSlash(ValidateEndpointUri(pdsService.ServiceEndpoint, this._allowLoopbackForTesting, nameof(did)));
    }

    /// <summary>
    /// Fetches OAuth protected resource metadata from <c>GET /.well-known/oauth-protected-resource</c> on a PDS.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Possible HTTP status codes include: <c>200 OK</c> on success, <c>404 Not Found</c>, and <c>5xx</c>.
    /// </para>
    /// </remarks>
    /// <param name="pdsUri">The PDS base URI.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The parsed <see cref="BlueskyProtectedResourceMetadata"/>.</returns>
    public async Task<BlueskyProtectedResourceMetadata> DiscoverProtectedResourceAsync(
        Uri pdsUri,
        CancellationToken cancellationToken = default)
    {
        Uri validated = EnsureTrailingSlash(ValidateEndpointUri(pdsUri, this._allowLoopbackForTesting, nameof(pdsUri)));
        Uri endpoint = Util.BuildUri(new Uri(validated, ".well-known/oauth-protected-resource"));
        using HttpRequestMessage request = new(HttpMethod.Get, endpoint);
        using HttpResponseMessage response = await this._httpClient.SendAsync(request, cancellationToken).ConfigureAwait(false);
        _ = response.EnsureSuccessStatusCode();

        BlueskyProtectedResourceMetadata? payload = await response.Content
            .ReadFromJsonAsync<BlueskyProtectedResourceMetadata>(_jsonOptions, cancellationToken)
            .ConfigureAwait(false);

        return payload ?? throw new InvalidOperationException("ATProto PDS returned empty protected resource metadata.");
    }

    /// <summary>
    /// Fetches OAuth 2.1 authorization server metadata from <c>GET /.well-known/oauth-authorization-server</c>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Possible HTTP status codes include: <c>200 OK</c> on success, <c>404 Not Found</c>, and <c>5xx</c>.
    /// </para>
    /// </remarks>
    /// <param name="authorizationServerUri">The authorization server issuer URI.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The parsed <see cref="BlueskyAuthorizationServerMetadata"/>.</returns>
    public async Task<BlueskyAuthorizationServerMetadata> DiscoverAuthorizationServerAsync(
        Uri authorizationServerUri,
        CancellationToken cancellationToken = default)
    {
        Uri validated = EnsureTrailingSlash(ValidateEndpointUri(authorizationServerUri, this._allowLoopbackForTesting, nameof(authorizationServerUri)));
        Uri endpoint = Util.BuildUri(new Uri(validated, ".well-known/oauth-authorization-server"));
        using HttpRequestMessage request = new(HttpMethod.Get, endpoint);
        using HttpResponseMessage response = await this._httpClient.SendAsync(request, cancellationToken).ConfigureAwait(false);
        _ = response.EnsureSuccessStatusCode();

        BlueskyAuthorizationServerMetadata? payload = await response.Content
            .ReadFromJsonAsync<BlueskyAuthorizationServerMetadata>(_jsonOptions, cancellationToken)
            .ConfigureAwait(false);

        return payload ?? throw new InvalidOperationException("ATProto authorization server returned empty metadata.");
    }

    /// <summary>
    /// Submits an RFC 9126 Pushed Authorization Request (PAR) with PKCE (<c>S256</c>) and DPoP nonce retry.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Possible HTTP status codes include: <c>201 Created</c> or <c>200 OK</c> on success,
    /// <c>400 Bad Request</c> (including <c>use_dpop_nonce</c> challenge retried automatically once),
    /// <c>401 Unauthorized</c>, <c>429 Too Many Requests</c>, and <c>5xx</c>.
    /// </para>
    /// </remarks>
    /// <param name="parEndpoint">The PAR endpoint URI advertised in authorization server metadata.</param>
    /// <param name="clientId">The OAuth client metadata URL.</param>
    /// <param name="redirectUri">The registered redirect URI.</param>
    /// <param name="state">The CSRF state parameter.</param>
    /// <param name="pkce">The PKCE <c>S256</c> challenge pair.</param>
    /// <param name="scope">Optional scope string (defaults to <see cref="DefaultOAuthScope"/>).</param>
    /// <param name="loginHint">Optional user handle or DID hint.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The parsed <see cref="BlueskyParResponse"/>.</returns>
    public async Task<BlueskyParResponse> PushAuthorizationRequestAsync(
        Uri parEndpoint,
        Uri clientId,
        Uri redirectUri,
        string state,
        BlueskyPkceChallenge pkce,
        string? scope = null,
        string? loginHint = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(parEndpoint);
        ArgumentNullException.ThrowIfNull(clientId);
        ArgumentNullException.ThrowIfNull(redirectUri);
        ArgumentException.ThrowIfNullOrWhiteSpace(state);
        ArgumentNullException.ThrowIfNull(pkce);
        BlueskyDpopProofGenerator dpop = this.RequireDpopGenerator();

        using HttpResponseMessage response = await this.SendWithDpopRetryAsync(
            dpop,
            parEndpoint,
            accessToken: null,
            () =>
            {
                Dictionary<string, string> form = new()
                {
                    ["client_id"] = clientId.ToString(),
                    ["redirect_uri"] = redirectUri.ToString(),
                    ["response_type"] = "code",
                    ["scope"] = string.IsNullOrWhiteSpace(scope) ? DefaultOAuthScope : scope.Trim(),
                    ["state"] = state.Trim(),
                    ["code_challenge"] = pkce.CodeChallenge,
                    ["code_challenge_method"] = pkce.CodeChallengeMethod
                };

                if (!string.IsNullOrWhiteSpace(loginHint))
                {
                    form["login_hint"] = loginHint.Trim();
                }

                return new HttpRequestMessage(HttpMethod.Post, parEndpoint)
                {
                    Content = new FormUrlEncodedContent(form)
                };
            },
            cancellationToken).ConfigureAwait(false);

        _ = response.EnsureSuccessStatusCode();
        BlueskyParResponse? payload = await response.Content
            .ReadFromJsonAsync<BlueskyParResponse>(_jsonOptions, cancellationToken)
            .ConfigureAwait(false);

        return payload ?? throw new InvalidOperationException("ATProto PAR endpoint returned an empty response.");
    }

    /// <summary>
    /// Builds the user-facing ATProto OAuth 2.1 authorization redirect URI following a PAR submission.
    /// </summary>
    /// <param name="authorizationEndpoint">The authorization endpoint URI from server metadata.</param>
    /// <param name="clientId">The OAuth client metadata URL.</param>
    /// <param name="requestUri">The <c>request_uri</c> returned by <see cref="PushAuthorizationRequestAsync"/>.</param>
    /// <returns>The constructed authorization <see cref="Uri"/>.</returns>
    [SuppressMessage("Design", "CA1054:URI-like parameters should not be strings", Justification = "OAuth PAR request_uri values are opaque URN tokens such as urn:ietf:params:oauth:request_uri:...")]
    public static Uri BuildAuthorizeUri(Uri authorizationEndpoint, Uri clientId, string requestUri)
    {
        ArgumentNullException.ThrowIfNull(authorizationEndpoint);
        ArgumentNullException.ThrowIfNull(clientId);
        ArgumentException.ThrowIfNullOrWhiteSpace(requestUri);

        NameValueCollection query = new()
        {
            ["client_id"] = clientId.ToString(),
            ["request_uri"] = requestUri.Trim()
        };

        return Util.BuildUri(authorizationEndpoint, query);
    }

    /// <summary>
    /// Exchanges an authorization code and PKCE verifier at the token endpoint with DPoP proof and nonce retry.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Possible HTTP status codes include: <c>200 OK</c> on success,
    /// <c>400 Bad Request</c> (including <c>use_dpop_nonce</c> retried automatically once),
    /// <c>401 Unauthorized</c>, <c>429 Too Many Requests</c>, and <c>5xx</c>.
    /// </para>
    /// </remarks>
    /// <param name="tokenEndpoint">The authorization server token endpoint URI.</param>
    /// <param name="clientId">The OAuth client metadata URL.</param>
    /// <param name="redirectUri">The registered redirect URI matching the PAR request.</param>
    /// <param name="code">The authorization code returned to the redirect URI.</param>
    /// <param name="codeVerifier">The PKCE verifier paired with the PAR challenge.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The parsed <see cref="BlueskyOAuthTokenResponse"/>.</returns>
    public async Task<BlueskyOAuthTokenResponse> ExchangeAuthorizationCodeAsync(
        Uri tokenEndpoint,
        Uri clientId,
        Uri redirectUri,
        string code,
        string codeVerifier,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(tokenEndpoint);
        ArgumentNullException.ThrowIfNull(clientId);
        ArgumentNullException.ThrowIfNull(redirectUri);
        ArgumentException.ThrowIfNullOrWhiteSpace(code);
        ArgumentException.ThrowIfNullOrWhiteSpace(codeVerifier);
        BlueskyDpopProofGenerator dpop = this.RequireDpopGenerator();

        using HttpResponseMessage response = await this.SendWithDpopRetryAsync(
            dpop,
            tokenEndpoint,
            accessToken: null,
            () => new HttpRequestMessage(HttpMethod.Post, tokenEndpoint)
            {
                Content = new FormUrlEncodedContent(new Dictionary<string, string>
                {
                    ["grant_type"] = "authorization_code",
                    ["client_id"] = clientId.ToString(),
                    ["redirect_uri"] = redirectUri.ToString(),
                    ["code"] = code.Trim(),
                    ["code_verifier"] = codeVerifier.Trim()
                })
            },
            cancellationToken).ConfigureAwait(false);

        _ = response.EnsureSuccessStatusCode();
        BlueskyOAuthTokenResponse? payload = await response.Content
            .ReadFromJsonAsync<BlueskyOAuthTokenResponse>(_jsonOptions, cancellationToken)
            .ConfigureAwait(false);

        return payload ?? throw new InvalidOperationException("ATProto token endpoint returned an empty response.");
    }

    /// <summary>
    /// Refreshes a DPoP-bound OAuth 2.1 access token with automatic <c>use_dpop_nonce</c> retry.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Possible HTTP status codes include: <c>200 OK</c> on success,
    /// <c>400 Bad Request</c> (including <c>use_dpop_nonce</c> retried automatically once),
    /// <c>401 Unauthorized</c>, <c>429 Too Many Requests</c>, and <c>5xx</c>.
    /// </para>
    /// </remarks>
    /// <param name="tokenEndpoint">The authorization server token endpoint URI.</param>
    /// <param name="clientId">The OAuth client metadata URL.</param>
    /// <param name="refreshToken">The refresh token previously issued to the client.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The rotated <see cref="BlueskyOAuthTokenResponse"/>.</returns>
    public async Task<BlueskyOAuthTokenResponse> RefreshOAuthTokenAsync(
        Uri tokenEndpoint,
        Uri clientId,
        string refreshToken,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(tokenEndpoint);
        ArgumentNullException.ThrowIfNull(clientId);
        ArgumentException.ThrowIfNullOrWhiteSpace(refreshToken);
        BlueskyDpopProofGenerator dpop = this.RequireDpopGenerator();

        using HttpResponseMessage response = await this.SendWithDpopRetryAsync(
            dpop,
            tokenEndpoint,
            accessToken: null,
            () => new HttpRequestMessage(HttpMethod.Post, tokenEndpoint)
            {
                Content = new FormUrlEncodedContent(new Dictionary<string, string>
                {
                    ["grant_type"] = "refresh_token",
                    ["client_id"] = clientId.ToString(),
                    ["refresh_token"] = refreshToken.Trim()
                })
            },
            cancellationToken).ConfigureAwait(false);

        _ = response.EnsureSuccessStatusCode();
        BlueskyOAuthTokenResponse? payload = await response.Content
            .ReadFromJsonAsync<BlueskyOAuthTokenResponse>(_jsonOptions, cancellationToken)
            .ConfigureAwait(false);

        return payload ?? throw new InvalidOperationException("ATProto token refresh endpoint returned an empty response.");
    }

    /// <summary>
    /// Creates an app-password session via <c>POST /xrpc/com.atproto.server.createSession</c>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Possible HTTP status codes include: <c>200 OK</c> on success, <c>401 Unauthorized</c> for invalid credentials,
    /// <c>429 Too Many Requests</c>, and <c>5xx</c>.
    /// </para>
    /// </remarks>
    /// <param name="identifier">The account handle, DID, or email.</param>
    /// <param name="appPassword">The account app password.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The parsed <see cref="BlueskySessionResponse"/>.</returns>
    public async Task<BlueskySessionResponse> CreateSessionAsync(
        string identifier,
        string appPassword,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(identifier);
        ArgumentException.ThrowIfNullOrWhiteSpace(appPassword);

        Uri endpoint = Util.BuildUri(new Uri(this.ServiceUri, "xrpc/com.atproto.server.createSession"));
        using HttpRequestMessage request = new(HttpMethod.Post, endpoint)
        {
            Content = JsonContent.Create(new
            {
                identifier = identifier.Trim(),
                password = appPassword
            })
        };

        using HttpResponseMessage response = await this._httpClient.SendAsync(request, cancellationToken).ConfigureAwait(false);
        _ = response.EnsureSuccessStatusCode();

        BlueskySessionResponse? payload = await response.Content
            .ReadFromJsonAsync<BlueskySessionResponse>(_jsonOptions, cancellationToken)
            .ConfigureAwait(false);

        return payload ?? throw new InvalidOperationException("ATProto createSession returned an empty response.");
    }

    /// <summary>
    /// Refreshes an app-password session via <c>POST /xrpc/com.atproto.server.refreshSession</c>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Possible HTTP status codes include: <c>200 OK</c> on success, <c>400 Bad Request</c> or <c>401 Unauthorized</c>
    /// for expired refresh JWTs, <c>429 Too Many Requests</c>, and <c>5xx</c>.
    /// </para>
    /// </remarks>
    /// <param name="refreshJwt">The refresh JWT returned by <see cref="CreateSessionAsync"/>.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The refreshed <see cref="BlueskySessionResponse"/>.</returns>
    public async Task<BlueskySessionResponse> RefreshSessionAsync(
        string refreshJwt,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(refreshJwt);

        Uri endpoint = Util.BuildUri(new Uri(this.ServiceUri, "xrpc/com.atproto.server.refreshSession"));
        using HttpRequestMessage request = new(HttpMethod.Post, endpoint);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", refreshJwt.Trim());

        using HttpResponseMessage response = await this._httpClient.SendAsync(request, cancellationToken).ConfigureAwait(false);
        _ = response.EnsureSuccessStatusCode();

        BlueskySessionResponse? payload = await response.Content
            .ReadFromJsonAsync<BlueskySessionResponse>(_jsonOptions, cancellationToken)
            .ConfigureAwait(false);

        return payload ?? throw new InvalidOperationException("ATProto refreshSession returned an empty response.");
    }

    /// <summary>
    /// Uploads an image or thumbnail blob via <c>POST /xrpc/com.atproto.repo.uploadBlob</c>,
    /// enforcing the <c>1 MiB</c> (<see cref="MaxThumbnailBytes"/>) cap.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Possible HTTP status codes include: <c>200 OK</c> on success, <c>400 Bad Request</c>, <c>401 Unauthorized</c>
    /// (including <c>use_dpop_nonce</c> retried automatically once when <paramref name="useDpop"/> is <see langword="true"/>),
    /// <c>413 Payload Too Large</c>, <c>429 Too Many Requests</c>, and <c>5xx</c>.
    /// </para>
    /// </remarks>
    /// <param name="accessToken">The active bearer or DPoP-bound access token.</param>
    /// <param name="data">The raw image bytes (must be non-empty and at most <see cref="MaxThumbnailBytes"/> bytes).</param>
    /// <param name="mimeType">The MIME content type (for example, <c>image/png</c> or <c>image/jpeg</c>).</param>
    /// <param name="useDpop">Whether to authenticate with <c>Authorization: DPoP</c> and a DPoP proof header.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The uploaded <see cref="BlueskyBlobRef"/>.</returns>
    public async Task<BlueskyBlobRef> UploadBlobAsync(
        string accessToken,
        byte[] data,
        string mimeType,
        bool useDpop = false,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(accessToken);
        ArgumentNullException.ThrowIfNull(data);
        ArgumentException.ThrowIfNullOrWhiteSpace(mimeType);

        if (data.Length == 0)
        {
            throw new ArgumentException("Blob data must not be empty.", nameof(data));
        }

        if (data.Length > MaxThumbnailBytes)
        {
            throw new ArgumentOutOfRangeException(
                nameof(data),
                data.Length,
                $"Bluesky external thumbnail and blob uploads must not exceed {MaxThumbnailBytes} bytes (1 MiB).");
        }

        Uri endpoint = Util.BuildUri(new Uri(this.ServiceUri, "xrpc/com.atproto.repo.uploadBlob"));
        using HttpResponseMessage response = await this.SendAuthenticatedAsync(
            endpoint,
            accessToken,
            useDpop,
            () =>
            {
                ByteArrayContent content = new(data);
                content.Headers.ContentType = MediaTypeHeaderValue.Parse(mimeType.Trim());
                return new HttpRequestMessage(HttpMethod.Post, endpoint)
                {
                    Content = content
                };
            },
            cancellationToken).ConfigureAwait(false);

        _ = response.EnsureSuccessStatusCode();
        BlueskyUploadBlobResponse? payload = await response.Content
            .ReadFromJsonAsync<BlueskyUploadBlobResponse>(_jsonOptions, cancellationToken)
            .ConfigureAwait(false);

        return payload?.Blob ?? throw new InvalidOperationException("ATProto uploadBlob returned an empty blob reference.");
    }

    /// <summary>
    /// Publishes an <c>app.bsky.feed.post</c> record via <c>POST /xrpc/com.atproto.repo.createRecord</c>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Possible HTTP status codes include: <c>200 OK</c> on success, <c>400 Bad Request</c>, <c>401 Unauthorized</c>
    /// (including <c>use_dpop_nonce</c> retried automatically once when <paramref name="useDpop"/> is <see langword="true"/>),
    /// <c>429 Too Many Requests</c>, and <c>5xx</c>.
    /// </para>
    /// </remarks>
    /// <param name="accessToken">The active bearer or DPoP-bound access token.</param>
    /// <param name="repoDid">The author repository DID.</param>
    /// <param name="record">The post record payload.</param>
    /// <param name="useDpop">Whether to authenticate with <c>Authorization: DPoP</c> and a DPoP proof header.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The created record URI and CID.</returns>
    public async Task<BlueskyCreateRecordResponse> CreatePostRecordAsync(
        string accessToken,
        string repoDid,
        BlueskyPostRecord record,
        bool useDpop = false,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(accessToken);
        ArgumentException.ThrowIfNullOrWhiteSpace(repoDid);
        ArgumentNullException.ThrowIfNull(record);

        BlueskyPostRecord normalizedRecord = record with
        {
            Type = string.IsNullOrWhiteSpace(record.Type) ? "app.bsky.feed.post" : record.Type
        };

        Uri endpoint = Util.BuildUri(new Uri(this.ServiceUri, "xrpc/com.atproto.repo.createRecord"));
        using HttpResponseMessage response = await this.SendAuthenticatedAsync(
            endpoint,
            accessToken,
            useDpop,
            () => new HttpRequestMessage(HttpMethod.Post, endpoint)
            {
                Content = JsonContent.Create(new
                {
                    repo = repoDid.Trim(),
                    collection = "app.bsky.feed.post",
                    record = normalizedRecord
                }, options: _jsonOptions)
            },
            cancellationToken).ConfigureAwait(false);

        _ = response.EnsureSuccessStatusCode();
        BlueskyCreateRecordResponse? payload = await response.Content
            .ReadFromJsonAsync<BlueskyCreateRecordResponse>(_jsonOptions, cancellationToken)
            .ConfigureAwait(false);

        return payload ?? throw new InvalidOperationException("ATProto createRecord returned an empty response.");
    }

    /// <summary>
    /// Fetches an author's feed via <c>GET /xrpc/app.bsky.feed.getAuthorFeed</c>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Possible HTTP status codes include: <c>200 OK</c> on success, <c>400 Bad Request</c>, <c>401 Unauthorized</c>,
    /// <c>429 Too Many Requests</c>, and <c>5xx</c>.
    /// </para>
    /// </remarks>
    /// <param name="accessToken">The active bearer or DPoP-bound access token.</param>
    /// <param name="actor">The target actor DID or handle.</param>
    /// <param name="filter">The ATProto feed filter (defaults to <c>posts_no_replies</c>).</param>
    /// <param name="limit">Maximum number of entries to return (between <c>1</c> and <c>100</c>).</param>
    /// <param name="cursor">Optional pagination cursor.</param>
    /// <param name="useDpop">Whether to authenticate with <c>Authorization: DPoP</c> and a DPoP proof header.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The parsed <see cref="BlueskyAuthorFeedResponse"/>.</returns>
    public async Task<BlueskyAuthorFeedResponse> GetAuthorFeedAsync(
        string accessToken,
        string actor,
        string filter = "posts_no_replies",
        int limit = 20,
        string? cursor = null,
        bool useDpop = false,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(accessToken);
        ArgumentException.ThrowIfNullOrWhiteSpace(actor);
        if (limit is < 1 or > 100)
        {
            throw new ArgumentOutOfRangeException(nameof(limit), limit, "Limit must be between 1 and 100.");
        }

        NameValueCollection query = new()
        {
            ["actor"] = actor.Trim(),
            ["filter"] = string.IsNullOrWhiteSpace(filter) ? "posts_no_replies" : filter.Trim(),
            ["limit"] = limit.ToString(CultureInfo.InvariantCulture)
        };

        if (!string.IsNullOrWhiteSpace(cursor))
        {
            query["cursor"] = cursor.Trim();
        }

        Uri endpoint = Util.BuildUri(new Uri(this.ServiceUri, "xrpc/app.bsky.feed.getAuthorFeed"), query);
        using HttpResponseMessage response = await this.SendAuthenticatedAsync(
            endpoint,
            accessToken,
            useDpop,
            () => new HttpRequestMessage(HttpMethod.Get, endpoint),
            cancellationToken).ConfigureAwait(false);

        _ = response.EnsureSuccessStatusCode();
        BlueskyAuthorFeedResponse? payload = await response.Content
            .ReadFromJsonAsync<BlueskyAuthorFeedResponse>(_jsonOptions, cancellationToken)
            .ConfigureAwait(false);

        return payload ?? new BlueskyAuthorFeedResponse { Feed = [] };
    }

    /// <summary>
    /// Polls notifications from <c>GET /xrpc/app.bsky.notification.listNotifications</c>
    /// without ever marking notifications as read.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Possible HTTP status codes include: <c>200 OK</c> on success, <c>400 Bad Request</c>, <c>401 Unauthorized</c>,
    /// <c>429 Too Many Requests</c>, and <c>5xx</c>.
    /// </para>
    /// </remarks>
    /// <param name="accessToken">The active bearer or DPoP-bound access token.</param>
    /// <param name="reasons">Optional reason filters (for example, <c>mention</c>, <c>reply</c>, <c>quote</c>, or <c>repost</c>).</param>
    /// <param name="limit">Maximum number of notifications to fetch (between <c>1</c> and <c>100</c>).</param>
    /// <param name="cursor">Optional pagination cursor.</param>
    /// <param name="useDpop">Whether to authenticate with <c>Authorization: DPoP</c> and a DPoP proof header.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The parsed <see cref="BlueskyNotificationsResponse"/>.</returns>
    public async Task<BlueskyNotificationsResponse> ListNotificationsAsync(
        string accessToken,
        IEnumerable<string>? reasons = null,
        int limit = 50,
        string? cursor = null,
        bool useDpop = false,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(accessToken);
        if (limit is < 1 or > 100)
        {
            throw new ArgumentOutOfRangeException(nameof(limit), limit, "Limit must be between 1 and 100.");
        }

        NameValueCollection query = new()
        {
            ["limit"] = limit.ToString(CultureInfo.InvariantCulture)
        };

        if (reasons is not null)
        {
            foreach (string reason in reasons)
            {
                if (!string.IsNullOrWhiteSpace(reason))
                {
                    query.Add("reasons", reason.Trim());
                }
            }
        }

        if (!string.IsNullOrWhiteSpace(cursor))
        {
            query["cursor"] = cursor.Trim();
        }

        Uri endpoint = Util.BuildUri(new Uri(this.ServiceUri, "xrpc/app.bsky.notification.listNotifications"), query);
        using HttpResponseMessage response = await this.SendAuthenticatedAsync(
            endpoint,
            accessToken,
            useDpop,
            () => new HttpRequestMessage(HttpMethod.Get, endpoint),
            cancellationToken).ConfigureAwait(false);

        _ = response.EnsureSuccessStatusCode();
        BlueskyNotificationsResponse? payload = await response.Content
            .ReadFromJsonAsync<BlueskyNotificationsResponse>(_jsonOptions, cancellationToken)
            .ConfigureAwait(false);

        return payload ?? new BlueskyNotificationsResponse { Notifications = [] };
    }

    /// <summary>
    /// Batch-fetches hydrated post views via <c>GET /xrpc/app.bsky.feed.getPosts</c>,
    /// chunking requests to at most <see cref="MaxGetPostsBatchSize"/> (25) unique URIs per call.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Possible HTTP status codes include: <c>200 OK</c> on success, <c>400 Bad Request</c>, <c>401 Unauthorized</c>,
    /// <c>429 Too Many Requests</c>, and <c>5xx</c>.
    /// </para>
    /// </remarks>
    /// <param name="accessToken">The active bearer or DPoP-bound access token.</param>
    /// <param name="uris">The ATProto <c>at://</c> post identifiers to fetch.</param>
    /// <param name="useDpop">Whether to authenticate with <c>Authorization: DPoP</c> and a DPoP proof header.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The combined list of non-tombstone <see cref="BlueskyPostView"/> records.</returns>
    public async Task<IReadOnlyList<BlueskyPostView>> GetPostsAsync(
        string accessToken,
        IEnumerable<string> uris,
        bool useDpop = false,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(accessToken);
        ArgumentNullException.ThrowIfNull(uris);

        List<string> uniqueUris = [];
        HashSet<string> seen = new(StringComparer.Ordinal);
        foreach (string uri in uris)
        {
            if (!string.IsNullOrWhiteSpace(uri))
            {
                string trimmed = uri.Trim();
                if (seen.Add(trimmed))
                {
                    uniqueUris.Add(trimmed);
                }
            }
        }

        if (uniqueUris.Count == 0)
        {
            return [];
        }

        List<BlueskyPostView> results = [];
        foreach (string[] batch in uniqueUris.Chunk(MaxGetPostsBatchSize))
        {
            NameValueCollection query = [];
            foreach (string uri in batch)
            {
                query.Add("uris", uri);
            }

            Uri endpoint = Util.BuildUri(new Uri(this.ServiceUri, "xrpc/app.bsky.feed.getPosts"), query);
            using HttpResponseMessage response = await this.SendAuthenticatedAsync(
                endpoint,
                accessToken,
                useDpop,
                () => new HttpRequestMessage(HttpMethod.Get, endpoint),
                cancellationToken).ConfigureAwait(false);

            _ = response.EnsureSuccessStatusCode();
            BlueskyGetPostsResponse? payload = await response.Content
                .ReadFromJsonAsync<BlueskyGetPostsResponse>(_jsonOptions, cancellationToken)
                .ConfigureAwait(false);

            if (payload?.Posts is not null)
            {
                foreach (BlueskyPostView post in payload.Posts)
                {
                    if (!IsTombstonePost(post))
                    {
                        results.Add(post);
                    }
                }
            }
        }

        return results;
    }

    /// <summary>
    /// Lists actors who reposted a post via <c>GET /xrpc/app.bsky.feed.getRepostedBy</c>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Possible HTTP status codes include: <c>200 OK</c> on success, <c>400 Bad Request</c>, <c>401 Unauthorized</c>,
    /// <c>429 Too Many Requests</c>, and <c>5xx</c>.
    /// </para>
    /// </remarks>
    /// <param name="accessToken">The active bearer or DPoP-bound access token.</param>
    /// <param name="uri">The ATProto <c>at://</c> identifier of the post.</param>
    /// <param name="cid">Optional content identifier (CID) pinning a specific version.</param>
    /// <param name="limit">Maximum number of actors to return (between <c>1</c> and <c>100</c>).</param>
    /// <param name="cursor">Optional pagination cursor.</param>
    /// <param name="useDpop">Whether to authenticate with <c>Authorization: DPoP</c> and a DPoP proof header.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The parsed <see cref="BlueskyGetRepostedByResponse"/>.</returns>
    [SuppressMessage("Design", "CA1054:URI-like parameters should not be strings", Justification = "ATProto at:// identifiers embed DID colons that are incompatible with System.Uri host parsing.")]
    public async Task<BlueskyGetRepostedByResponse> GetRepostedByAsync(
        string accessToken,
        string uri,
        string? cid = null,
        int limit = 50,
        string? cursor = null,
        bool useDpop = false,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(accessToken);
        ArgumentException.ThrowIfNullOrWhiteSpace(uri);
        if (limit is < 1 or > 100)
        {
            throw new ArgumentOutOfRangeException(nameof(limit), limit, "Limit must be between 1 and 100.");
        }

        NameValueCollection query = new()
        {
            ["uri"] = uri.Trim(),
            ["limit"] = limit.ToString(CultureInfo.InvariantCulture)
        };

        if (!string.IsNullOrWhiteSpace(cid))
        {
            query["cid"] = cid.Trim();
        }

        if (!string.IsNullOrWhiteSpace(cursor))
        {
            query["cursor"] = cursor.Trim();
        }

        Uri endpoint = Util.BuildUri(new Uri(this.ServiceUri, "xrpc/app.bsky.feed.getRepostedBy"), query);
        using HttpResponseMessage response = await this.SendAuthenticatedAsync(
            endpoint,
            accessToken,
            useDpop,
            () => new HttpRequestMessage(HttpMethod.Get, endpoint),
            cancellationToken).ConfigureAwait(false);

        _ = response.EnsureSuccessStatusCode();
        BlueskyGetRepostedByResponse? payload = await response.Content
            .ReadFromJsonAsync<BlueskyGetRepostedByResponse>(_jsonOptions, cancellationToken)
            .ConfigureAwait(false);

        return payload ?? new BlueskyGetRepostedByResponse { Uri = uri, RepostedBy = [] };
    }

    /// <summary>
    /// Sends an authenticated resource request using either DPoP (with automatic nonce retry) or Bearer auth.
    /// </summary>
    /// <param name="targetUri">The request target URI.</param>
    /// <param name="accessToken">The active access token.</param>
    /// <param name="useDpop">Whether to use DPoP authentication.</param>
    /// <param name="requestFactory">Factory constructing a fresh request message per attempt.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The final <see cref="HttpResponseMessage"/> owned by the caller.</returns>
    private async Task<HttpResponseMessage> SendAuthenticatedAsync(
        Uri targetUri,
        string accessToken,
        bool useDpop,
        Func<HttpRequestMessage> requestFactory,
        CancellationToken cancellationToken)
    {
        if (useDpop)
        {
            BlueskyDpopProofGenerator dpop = this.RequireDpopGenerator();
            return await this.SendWithDpopRetryAsync(dpop, targetUri, accessToken, requestFactory, cancellationToken).ConfigureAwait(false);
        }

        using HttpRequestMessage request = requestFactory();
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken.Trim());
        return await this._httpClient.SendAsync(request, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Sends an HTTP request with a generated ES256 DPoP proof and retries once when challenged with <c>use_dpop_nonce</c>.
    /// </summary>
    /// <param name="dpop">The DPoP proof generator.</param>
    /// <param name="targetUri">The target URI.</param>
    /// <param name="accessToken">Optional access token bound via the <c>ath</c> claim and <c>Authorization: DPoP</c> header.</param>
    /// <param name="requestFactory">Factory constructing a fresh <see cref="HttpRequestMessage"/> for each attempt.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The final <see cref="HttpResponseMessage"/> owned by the caller.</returns>
    private async Task<HttpResponseMessage> SendWithDpopRetryAsync(
        BlueskyDpopProofGenerator dpop,
        Uri targetUri,
        string? accessToken,
        Func<HttpRequestMessage> requestFactory,
        CancellationToken cancellationToken)
    {
        using HttpRequestMessage firstRequest = requestFactory();
        string proof = dpop.CreateProof(firstRequest.Method.Method, targetUri, accessToken: accessToken);
        AttachDpopHeaders(firstRequest, proof, accessToken);

        HttpResponseMessage firstResponse = await this._httpClient.SendAsync(firstRequest, cancellationToken).ConfigureAwait(false);
        string? issuedNonce = ReadDpopNonce(firstResponse.Headers);
        if (!string.IsNullOrWhiteSpace(issuedNonce))
        {
            dpop.UpdateNonce(targetUri, issuedNonce);
        }

        if (firstResponse.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.Unauthorized
            && !string.IsNullOrWhiteSpace(issuedNonce)
            && await IsUseDpopNonceErrorAsync(firstResponse, cancellationToken).ConfigureAwait(false))
        {
            firstResponse.Dispose();

            using HttpRequestMessage retryRequest = requestFactory();
            string retryProof = dpop.CreateProof(retryRequest.Method.Method, targetUri, nonce: issuedNonce, accessToken: accessToken);
            AttachDpopHeaders(retryRequest, retryProof, accessToken);
            HttpResponseMessage retryResponse = await this._httpClient.SendAsync(retryRequest, cancellationToken).ConfigureAwait(false);

            string? refreshedNonce = ReadDpopNonce(retryResponse.Headers);
            if (!string.IsNullOrWhiteSpace(refreshedNonce))
            {
                dpop.UpdateNonce(targetUri, refreshedNonce);
            }

            return retryResponse;
        }

        return firstResponse;
    }

    /// <summary>
    /// Attaches the <c>DPoP</c> proof header and, when present, the <c>Authorization: DPoP</c> header.
    /// </summary>
    /// <param name="request">The outgoing request message.</param>
    /// <param name="dpopProof">The signed DPoP proof JWT.</param>
    /// <param name="accessToken">Optional access token.</param>
    private static void AttachDpopHeaders(HttpRequestMessage request, string dpopProof, string? accessToken)
    {
        _ = request.Headers.Remove(DpopHeader);
        _ = request.Headers.TryAddWithoutValidation(DpopHeader, dpopProof);
        if (!string.IsNullOrWhiteSpace(accessToken))
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("DPoP", accessToken.Trim());
        }
    }

    /// <summary>
    /// Reads the <c>DPoP-Nonce</c> response header if present.
    /// </summary>
    /// <param name="headers">The HTTP response headers.</param>
    /// <returns>The nonce string, or <see langword="null"/> when absent.</returns>
    private static string? ReadDpopNonce(HttpResponseHeaders headers) =>
        headers.TryGetValues(DpopNonceHeader, out IEnumerable<string>? values)
            ? values.FirstOrDefault(static value => !string.IsNullOrWhiteSpace(value))?.Trim()
            : null;

    /// <summary>
    /// Determines whether an HTTP 400 or 401 response signals a <c>use_dpop_nonce</c> challenge.
    /// </summary>
    /// <param name="response">The HTTP response message.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns><see langword="true"/> when <c>use_dpop_nonce</c> is indicated; otherwise <see langword="false"/>.</returns>
    private static async Task<bool> IsUseDpopNonceErrorAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        foreach (AuthenticationHeaderValue challenge in response.Headers.WwwAuthenticate)
        {
            if (challenge.Parameter is not null && challenge.Parameter.Contains("use_dpop_nonce", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        string body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(body))
        {
            return false;
        }

        try
        {
            using JsonDocument document = JsonDocument.Parse(body);
            if (document.RootElement.ValueKind == JsonValueKind.Object
                && document.RootElement.TryGetProperty("error", out JsonElement errorElement)
                && errorElement.ValueKind == JsonValueKind.String)
            {
                return string.Equals(errorElement.GetString(), "use_dpop_nonce", StringComparison.OrdinalIgnoreCase);
            }
        }
        catch (JsonException)
        {
            return false;
        }

        return false;
    }

    /// <summary>
    /// Returns the configured <see cref="BlueskyDpopProofGenerator"/> or throws if DPoP was requested without one.
    /// </summary>
    /// <returns>The non-null proof generator.</returns>
    private BlueskyDpopProofGenerator RequireDpopGenerator() =>
        this._dpopProofGenerator ?? throw new InvalidOperationException("A BlueskyDpopProofGenerator must be supplied for DPoP-authenticated OAuth 2.1 calls.");

    /// <summary>
    /// Validates that an ATProto endpoint URI is absolute and uses HTTPS unless loopback testing is enabled.
    /// </summary>
    /// <param name="candidate">The candidate endpoint URI.</param>
    /// <param name="allowLoopbackForTesting">Whether loopback hosts are permitted during testing.</param>
    /// <param name="paramName">The parameter name used in validation exceptions.</param>
    /// <returns>The validated URI.</returns>
    private static Uri ValidateEndpointUri(Uri candidate, bool allowLoopbackForTesting, string paramName)
    {
        ArgumentNullException.ThrowIfNull(candidate, paramName);
        if (!candidate.IsAbsoluteUri)
        {
            throw new ArgumentException("ATProto endpoint URI must be absolute.", paramName);
        }

        if (!allowLoopbackForTesting || !candidate.IsLoopback)
        {
            if (!string.Equals(candidate.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
            {
                throw new ArgumentException("ATProto endpoint URI must use HTTPS.", paramName);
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
