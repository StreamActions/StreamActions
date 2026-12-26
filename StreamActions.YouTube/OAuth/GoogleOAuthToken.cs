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
using StreamActions.Common.Extensions;
using StreamActions.Common.Net;
using StreamActions.YouTube.Api;
using StreamActions.YouTube.Api.Common;
using System.Buffers;
using System.Collections.Specialized;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Serialization;

namespace StreamActions.YouTube.OAuth;

/// <summary>
/// Represents Google OAuth 2.0 token endpoint responses and provides authorization, code exchange, refresh, revocation, and tokeninfo operations.
/// </summary>
[DocParser("Google OAuth 2.0 Web Server Flow", 281, "https://developers.google.com/identity/protocols/oauth2/web-server", "youtube/YouTubeGenericDocumentationParser")]
public sealed record GoogleOAuthToken : JsonApiResponse
{
    #region Public Constants

    /// <summary>
    /// The default Google OAuth 2.0 authorization endpoint URI.
    /// </summary>
    public const string DefaultAuthorizationEndpoint = "https://accounts.google.com/o/oauth2/v2/auth";

    /// <summary>
    /// The default Google OAuth 2.0 token endpoint URI.
    /// </summary>
    public const string DefaultTokenEndpoint = "https://oauth2.googleapis.com/token";

    /// <summary>
    /// The default Google OAuth 2.0 token revocation endpoint URI.
    /// </summary>
    public const string DefaultRevokeEndpoint = "https://oauth2.googleapis.com/revoke";

    /// <summary>
    /// The default Google OAuth 2.0 tokeninfo endpoint URI.
    /// </summary>
    public const string DefaultTokenInfoEndpoint = "https://oauth2.googleapis.com/tokeninfo";

    #endregion Public Constants

    #region Private Fields

    /// <summary>
    /// Allowed unreserved ASCII characters for RFC 7636 PKCE code verifiers (<c>[A-Za-z0-9\-._~]</c>).
    /// </summary>
    private static readonly SearchValues<char> _codeVerifierAllowedChars =
        SearchValues.Create("ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789-._~");

    #endregion Private Fields

    #region Public Properties

    /// <summary>
    /// The OAuth 2.0 access token issued by Google.
    /// </summary>
    [JsonPropertyName("access_token")]
    public string? AccessToken { get; init; }

    /// <summary>
    /// The UTC timestamp captured when this token instance was created, used to calculate a non-sliding <see cref="Expires"/> timestamp.
    /// </summary>
    [JsonIgnore]
    public DateTime CreatedAt { get; init; } = TimeProvider.System.GetUtcNow().UtcDateTime;

    /// <summary>
    /// The human-readable error description returned by Google OAuth endpoints when a request fails.
    /// </summary>
    [JsonPropertyName("error_description")]
    public string? ErrorDescription { get; init; }

    /// <summary>
    /// The non-sliding UTC expiration timestamp computed from <see cref="CreatedAt"/> and <see cref="ExpiresIn"/>.
    /// </summary>
    [JsonIgnore]
    public DateTime Expires => this.CreatedAt.AddSeconds(this.ExpiresIn);

    /// <summary>
    /// The lifetime of <see cref="AccessToken"/> in seconds.
    /// </summary>
    [JsonPropertyName("expires_in")]
    public int ExpiresIn { get; init; }

    /// <summary>
    /// The OpenID Connect JWT ID token, when the <c>openid</c> scope was granted.
    /// </summary>
    [JsonPropertyName("id_token")]
    public string? IdToken { get; init; }

    /// <summary>
    /// The OAuth 2.0 refresh token, if issued.
    /// </summary>
    [JsonPropertyName("refresh_token")]
    public string? RefreshToken { get; init; }

    /// <summary>
    /// The remaining lifetime of <see cref="RefreshToken"/> in seconds, when returned for testing or unverified apps.
    /// </summary>
    [JsonPropertyName("refresh_token_expires_in")]
    public int? RefreshTokenExpiresIn { get; init; }

    /// <summary>
    /// The scopes granted by the user.
    /// </summary>
    [JsonPropertyName("scope")]
    [JsonConverter(typeof(YouTubeScopeListJsonConverter))]
    public IReadOnlyList<YouTubeScope>? Scopes { get; init; }

    /// <summary>
    /// The token type returned by Google (typically <c>Bearer</c>).
    /// </summary>
    [JsonPropertyName("token_type")]
    public string? TokenType { get; init; }

    #endregion Public Properties

    #region Public Methods

    /// <summary>
    /// Generates a cryptographically random RFC 7636 PKCE code verifier.
    /// </summary>
    /// <returns>A 43-character base64url-encoded random code verifier conforming to RFC 7636.</returns>
    public static string GenerateCodeVerifier() =>
        Convert.ToBase64String(RandomNumberGenerator.GetBytes(32))
            .TrimEnd('=')
            .Replace('+', '-')
            .Replace('/', '_');

    /// <summary>
    /// Computes an RFC 7636 PKCE <c>S256</c> code challenge from <paramref name="codeVerifier"/>.
    /// </summary>
    /// <param name="codeVerifier">The RFC 7636 PKCE code verifier (43 to 128 characters).</param>
    /// <returns>The base64url-encoded SHA-256 digest of <paramref name="codeVerifier"/>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="codeVerifier"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="codeVerifier"/> fails RFC 7636 length or character validation.</exception>
    public static string ComputeCodeChallenge(string codeVerifier)
    {
        ValidateCodeVerifier(codeVerifier, nameof(codeVerifier));
        byte[] hash = SHA256.HashData(Encoding.ASCII.GetBytes(codeVerifier));
        return Convert.ToBase64String(hash)
            .TrimEnd('=')
            .Replace('+', '-')
            .Replace('/', '_');
    }

    /// <summary>
    /// Builds a Google OAuth 2.0 authorization code grant URI with PKCE, offline access, and prompt support.
    /// </summary>
    /// <param name="clientId">The Google OAuth 2.0 client ID.</param>
    /// <param name="redirectUri">The registered redirect URI.</param>
    /// <param name="scopes">The scopes to request.</param>
    /// <param name="state">The opaque CSRF protection state value.</param>
    /// <param name="offlineAccess"><see langword="true"/> to request <c>access_type=offline</c> for a refresh token; <see langword="false"/> for <c>access_type=online</c>.</param>
    /// <param name="prompt">Optional <c>prompt</c> parameter (for example, <c>consent</c> or <c>select_account</c>).</param>
    /// <param name="codeChallenge">Optional RFC 7636 PKCE code challenge.</param>
    /// <param name="codeChallengeMethod">Optional PKCE code challenge method (defaults to <c>S256</c> when <paramref name="codeChallenge"/> is provided).</param>
    /// <param name="loginHint">Optional email address or user sub hint for Google sign-in.</param>
    /// <param name="includeGrantedScopes"><see langword="true"/> to append <c>include_granted_scopes=true</c> for incremental authorization.</param>
    /// <param name="authorizeEndpoint">Optional authorization endpoint URI override.</param>
    /// <param name="session">Optional <see cref="YouTubeSession"/> used to resolve <see cref="YouTubeSession.CustomOAuthBaseUri"/> when <paramref name="authorizeEndpoint"/> is <see langword="null"/>.</param>
    /// <returns>The constructed authorization <see cref="Uri"/>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="clientId"/> or <paramref name="state"/> is <see langword="null"/> or whitespace, or <paramref name="redirectUri"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="codeChallengeMethod"/> is unsupported or specified without <paramref name="codeChallenge"/>.</exception>
    public static Uri BuildAuthorizationUri(
        string clientId,
        Uri redirectUri,
        IEnumerable<YouTubeScope>? scopes,
        string state,
        bool offlineAccess = true,
        string? prompt = null,
        string? codeChallenge = null,
        string? codeChallengeMethod = null,
        string? loginHint = null,
        bool includeGrantedScopes = false,
        string? authorizeEndpoint = null,
        YouTubeSession? session = null) =>
        BuildAuthorizationUri(
            clientId,
            redirectUri,
            scopes?.Select(static s => s.Name).Where(static n => !string.IsNullOrWhiteSpace(n))!,
            state,
            offlineAccess,
            prompt,
            codeChallenge,
            codeChallengeMethod,
            loginHint,
            includeGrantedScopes,
            authorizeEndpoint,
            session);

    /// <summary>
    /// Builds a Google OAuth 2.0 authorization code grant URI using raw scope strings.
    /// </summary>
    /// <param name="clientId">The Google OAuth 2.0 client ID.</param>
    /// <param name="redirectUri">The registered redirect URI.</param>
    /// <param name="scopes">The scope strings to request.</param>
    /// <param name="state">The opaque CSRF protection state value.</param>
    /// <param name="offlineAccess"><see langword="true"/> to request <c>access_type=offline</c>; <see langword="false"/> for <c>access_type=online</c>.</param>
    /// <param name="prompt">Optional <c>prompt</c> parameter (for example, <c>consent</c> or <c>select_account</c>).</param>
    /// <param name="codeChallenge">Optional RFC 7636 PKCE code challenge.</param>
    /// <param name="codeChallengeMethod">Optional PKCE code challenge method (defaults to <c>S256</c> when <paramref name="codeChallenge"/> is provided).</param>
    /// <param name="loginHint">Optional email address or user sub hint for Google sign-in.</param>
    /// <param name="includeGrantedScopes"><see langword="true"/> to append <c>include_granted_scopes=true</c> for incremental authorization.</param>
    /// <param name="authorizeEndpoint">Optional authorization endpoint URI override.</param>
    /// <param name="session">Optional <see cref="YouTubeSession"/> used to resolve <see cref="YouTubeSession.CustomOAuthBaseUri"/> when <paramref name="authorizeEndpoint"/> is <see langword="null"/>.</param>
    /// <returns>The constructed authorization <see cref="Uri"/>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="clientId"/> or <paramref name="state"/> is <see langword="null"/> or whitespace, or <paramref name="redirectUri"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="codeChallengeMethod"/> is unsupported or specified without <paramref name="codeChallenge"/>.</exception>
    public static Uri BuildAuthorizationUri(
        string clientId,
        Uri redirectUri,
        IEnumerable<string>? scopes,
        string state,
        bool offlineAccess = true,
        string? prompt = null,
        string? codeChallenge = null,
        string? codeChallengeMethod = null,
        string? loginHint = null,
        bool includeGrantedScopes = false,
        string? authorizeEndpoint = null,
        YouTubeSession? session = null)
    {
        if (string.IsNullOrWhiteSpace(clientId))
        {
            throw new ArgumentNullException(nameof(clientId));
        }

        ArgumentNullException.ThrowIfNull(redirectUri);

        if (string.IsNullOrWhiteSpace(state))
        {
            throw new ArgumentNullException(nameof(state));
        }

        Uri baseUri = !string.IsNullOrWhiteSpace(authorizeEndpoint)
            ? new(authorizeEndpoint)
            : YouTubeApi.ResolveOAuthUri(session, DefaultAuthorizationEndpoint, "/authorize");

        NameValueCollection queryParameters = new()
        {
            { "response_type", "code" },
            { "client_id", clientId },
            { "redirect_uri", redirectUri.ToString() },
            { "state", state },
            { "access_type", offlineAccess ? "offline" : "online" }
        };

        List<string> scopeList = [];
        if (scopes is not null)
        {
            foreach (string scope in scopes)
            {
                if (!string.IsNullOrWhiteSpace(scope))
                {
                    scopeList.Add(scope);
                }
            }
        }

        if (scopeList.Count > 0)
        {
            queryParameters.Add("scope", string.Join(' ', scopeList));
        }

        if (!string.IsNullOrWhiteSpace(prompt))
        {
            queryParameters.Add("prompt", prompt);
        }

        if (!string.IsNullOrWhiteSpace(loginHint))
        {
            queryParameters.Add("login_hint", loginHint);
        }

        if (includeGrantedScopes)
        {
            queryParameters.Add("include_granted_scopes", "true");
        }

        if (!string.IsNullOrWhiteSpace(codeChallenge))
        {
            string resolvedMethod = string.IsNullOrWhiteSpace(codeChallengeMethod) ? "S256" : codeChallengeMethod;
            if (!string.Equals(resolvedMethod, "S256", StringComparison.Ordinal) &&
                !string.Equals(resolvedMethod, "plain", StringComparison.Ordinal))
            {
                throw new ArgumentException("Only 'S256' or 'plain' code challenge methods are supported.", nameof(codeChallengeMethod));
            }

            queryParameters.Add("code_challenge", codeChallenge);
            queryParameters.Add("code_challenge_method", resolvedMethod);
        }
        else if (!string.IsNullOrWhiteSpace(codeChallengeMethod))
        {
            throw new ArgumentException("A code challenge must be provided when codeChallengeMethod is specified.", nameof(codeChallengeMethod));
        }

        return Util.BuildUri(baseUri, queryParameters);
    }

    /// <summary>
    /// Exchanges an authorization code for a Google OAuth 2.0 access and refresh token.
    /// </summary>
    /// <param name="code">The authorization code received from the consent redirect.</param>
    /// <param name="redirectUri">The redirect URI used in the authorization request.</param>
    /// <param name="session">Optional <see cref="YouTubeSession"/> providing custom credentials, <see cref="TimeProvider"/>, or HTTP transport overrides.</param>
    /// <param name="tokenEndpoint">Optional token endpoint URI override.</param>
    /// <param name="codeVerifier">Optional RFC 7636 PKCE code verifier matching the authorization request's code challenge.</param>
    /// <returns>A <see cref="GoogleOAuthToken"/> containing the token payload or error response.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="code"/> is <see langword="null"/> or whitespace, or <paramref name="redirectUri"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="codeVerifier"/> fails RFC 7636 validation.</exception>
    /// <exception cref="InvalidOperationException">No client ID is configured, or neither <paramref name="codeVerifier"/> nor a client secret is configured.</exception>
    /// <remarks>
    /// <para>
    /// Response Codes:
    /// <list type="table">
    /// <item>
    /// <term>200 OK</term>
    /// <description>Successfully exchanged the authorization code for OAuth tokens.</description>
    /// </item>
    /// <item>
    /// <term>400 Bad Request</term>
    /// <description>The authorization code, redirect URI, PKCE verifier, or client credentials were invalid.</description>
    /// </item>
    /// </list>
    /// </para>
    /// </remarks>
    public static async Task<GoogleOAuthToken?> ExchangeCodeAsync(
        string code,
        Uri redirectUri,
        YouTubeSession? session = null,
        string? tokenEndpoint = null,
        string? codeVerifier = null)
    {
        if (string.IsNullOrWhiteSpace(code))
        {
            throw new ArgumentNullException(nameof(code));
        }

        ArgumentNullException.ThrowIfNull(redirectUri);

        if (codeVerifier is not null)
        {
            ValidateCodeVerifier(codeVerifier, nameof(codeVerifier));
        }

        string? clientId = session?.CustomClientId ?? YouTubeApi.ClientId;
        if (string.IsNullOrWhiteSpace(clientId))
        {
            throw new InvalidOperationException("A Google OAuth client ID must be configured on the session or via YouTubeApi.Init.");
        }

        string? clientSecret = YouTubeApi.ResolveClientSecret(session);
        if (codeVerifier is null && string.IsNullOrWhiteSpace(clientSecret))
        {
            throw new InvalidOperationException("A client secret is required when codeVerifier is not provided.");
        }

        Uri endpoint = !string.IsNullOrWhiteSpace(tokenEndpoint)
            ? new(tokenEndpoint)
            : YouTubeApi.ResolveOAuthUri(session, DefaultTokenEndpoint, "/token");

        Dictionary<string, string> formParameters = new()
        {
            { "grant_type", "authorization_code" },
            { "code", code },
            { "client_id", clientId },
            { "redirect_uri", redirectUri.ToString() }
        };

        if (!string.IsNullOrWhiteSpace(clientSecret))
        {
            formParameters.Add("client_secret", clientSecret);
        }

        if (codeVerifier is not null)
        {
            formParameters.Add("code_verifier", codeVerifier);
        }

        TimeProvider timeProvider = session?.TimeProvider ?? TimeProvider.System;
        CancellationToken cancellationToken = session?.CancellationToken ?? CancellationToken.None;
        using FormUrlEncodedContent content = new(formParameters);
        using YouTubeSession? requestSession = session is not null ? CreateTokenRequestSession(session) : null;
        HttpResponseMessage response = await YouTubeApi.PerformHttpRequest(HttpMethod.Post, endpoint, requestSession ?? YouTubeSession.Empty, content, dontRefresh: true).ConfigureAwait(false);
        GoogleOAuthToken? token = await response.ReadFromJsonAsync<GoogleOAuthToken>(YouTubeApi.SerializerOptions, cancellationToken).ConfigureAwait(false);
        return token is not null ? token with { CreatedAt = timeProvider.GetUtcNow().UtcDateTime } : null;
    }

    /// <summary>
    /// Refreshes an access token using the refresh token on <paramref name="session"/>.
    /// </summary>
    /// <param name="session">The <see cref="YouTubeSession"/> containing the refresh token.</param>
    /// <param name="tokenEndpoint">Optional token endpoint URI override.</param>
    /// <returns>A <see cref="GoogleOAuthToken"/> with the refreshed access token or error details.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="session"/> is <see langword="null"/>.</exception>
    /// <exception cref="InvalidOperationException"><see cref="YouTubeSession.Token"/> has no refresh token, or no client ID is configured.</exception>
    /// <remarks>
    /// <para>
    /// Response Codes:
    /// <list type="table">
    /// <item>
    /// <term>200 OK</term>
    /// <description>Successfully refreshed the access token.</description>
    /// </item>
    /// <item>
    /// <term>400 Bad Request</term>
    /// <description>The refresh token was invalid, expired, or revoked.</description>
    /// </item>
    /// </list>
    /// </para>
    /// </remarks>
    public static async Task<GoogleOAuthToken?> RefreshAsync(YouTubeSession session, string? tokenEndpoint = null)
    {
        ArgumentNullException.ThrowIfNull(session);

        if (string.IsNullOrWhiteSpace(session.Token?.RefreshToken))
        {
            throw new InvalidOperationException(nameof(YouTubeToken.RefreshToken) + " is not a valid refresh token.");
        }

        string? clientId = session.CustomClientId ?? YouTubeApi.ClientId;
        if (string.IsNullOrWhiteSpace(clientId))
        {
            throw new InvalidOperationException("A Google OAuth client ID must be configured on the session or via YouTubeApi.Init.");
        }

        Uri endpoint = !string.IsNullOrWhiteSpace(tokenEndpoint)
            ? new(tokenEndpoint)
            : YouTubeApi.ResolveOAuthUri(session, DefaultTokenEndpoint, "/token");

        Dictionary<string, string> formParameters = new()
        {
            { "grant_type", "refresh_token" },
            { "refresh_token", session.Token.RefreshToken },
            { "client_id", clientId }
        };

        string? clientSecret = YouTubeApi.ResolveClientSecret(session);
        if (!string.IsNullOrWhiteSpace(clientSecret))
        {
            formParameters.Add("client_secret", clientSecret);
        }

        using FormUrlEncodedContent content = new(formParameters);
        using YouTubeSession requestSession = CreateTokenRequestSession(session);
        HttpResponseMessage response = await YouTubeApi.PerformHttpRequest(HttpMethod.Post, endpoint, requestSession, content, dontRefresh: true).ConfigureAwait(false);
        GoogleOAuthToken? token = await response.ReadFromJsonAsync<GoogleOAuthToken>(YouTubeApi.SerializerOptions, session.CancellationToken).ConfigureAwait(false);
        return token is not null ? token with { CreatedAt = session.TimeProvider.GetUtcNow().UtcDateTime } : null;
    }

    /// <summary>
    /// Revokes the OAuth access or refresh token on <paramref name="session"/>.
    /// </summary>
    /// <param name="session">The <see cref="YouTubeSession"/> whose token will be revoked.</param>
    /// <param name="revokeEndpoint">Optional revocation endpoint URI override.</param>
    /// <returns>A <see cref="JsonApiResponse"/> indicating the HTTP status of the revocation request.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="session"/> is <see langword="null"/>.</exception>
    /// <exception cref="InvalidOperationException">Neither an access token nor a refresh token is present on <paramref name="session"/>.</exception>
    /// <remarks>
    /// <para>
    /// Response Codes:
    /// <list type="table">
    /// <item>
    /// <term>200 OK</term>
    /// <description>The token was revoked successfully.</description>
    /// </item>
    /// <item>
    /// <term>400 Bad Request</term>
    /// <description>The token parameter was missing, invalid, or already revoked.</description>
    /// </item>
    /// </list>
    /// </para>
    /// </remarks>
    public static async Task<JsonApiResponse?> RevokeAsync(YouTubeSession session, string? revokeEndpoint = null)
    {
        ArgumentNullException.ThrowIfNull(session);

        string? tokenToRevoke = !string.IsNullOrWhiteSpace(session.Token?.RefreshToken)
            ? session.Token.RefreshToken
            : session.Token?.AccessToken;

        if (string.IsNullOrWhiteSpace(tokenToRevoke))
        {
            throw new InvalidOperationException("Session does not contain an access token or refresh token to revoke.");
        }

        Uri endpoint = !string.IsNullOrWhiteSpace(revokeEndpoint)
            ? new(revokeEndpoint)
            : YouTubeApi.ResolveOAuthUri(session, DefaultRevokeEndpoint, "/revoke");

        using FormUrlEncodedContent content = new(new Dictionary<string, string> { { "token", tokenToRevoke } });
        using YouTubeSession requestSession = CreateTokenRequestSession(session);
        HttpResponseMessage response = await YouTubeApi.PerformHttpRequest(HttpMethod.Post, endpoint, requestSession, content, dontRefresh: true).ConfigureAwait(false);
        return await response.ReadFromJsonAsync<JsonApiResponse>(YouTubeApi.SerializerOptions, session.CancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Retrieves token metadata and granted scopes for the access token on <paramref name="session"/> via Google's <c>tokeninfo</c> endpoint.
    /// </summary>
    /// <param name="session">The <see cref="YouTubeSession"/> containing the access token to inspect.</param>
    /// <param name="tokenInfoEndpoint">Optional <c>tokeninfo</c> endpoint URI override.</param>
    /// <returns>A <see cref="GoogleTokenInfo"/> describing the token, or an error response.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="session"/> is <see langword="null"/>.</exception>
    /// <exception cref="InvalidOperationException"><see cref="YouTubeSession.Token"/> or <see cref="YouTubeToken.AccessToken"/> is missing.</exception>
    /// <remarks>
    /// <para>
    /// Response Codes:
    /// <list type="table">
    /// <item>
    /// <term>200 OK</term>
    /// <description>The access token is valid and metadata was returned.</description>
    /// </item>
    /// <item>
    /// <term>400 Bad Request</term>
    /// <description>The access token is invalid or expired.</description>
    /// </item>
    /// </list>
    /// </para>
    /// </remarks>
    public static async Task<GoogleTokenInfo?> GetTokenInfoAsync(YouTubeSession session, string? tokenInfoEndpoint = null)
    {
        ArgumentNullException.ThrowIfNull(session);
        session.RequireUserToken();

        Uri baseEndpoint = !string.IsNullOrWhiteSpace(tokenInfoEndpoint)
            ? new(tokenInfoEndpoint)
            : YouTubeApi.ResolveOAuthUri(session, DefaultTokenInfoEndpoint, "/tokeninfo");

        NameValueCollection query = new() { { "access_token", session.Token!.AccessToken! } };
        Uri requestUri = Util.BuildUri(baseEndpoint, query);

        using YouTubeSession requestSession = CreateTokenRequestSession(session);
        HttpResponseMessage response = await YouTubeApi.PerformHttpRequest(HttpMethod.Get, requestUri, requestSession, dontRefresh: true).ConfigureAwait(false);
        return await response.ReadFromJsonAsync<GoogleTokenInfo>(YouTubeApi.SerializerOptions, session.CancellationToken).ConfigureAwait(false);
    }

    #endregion Public Methods

    #region Protected Methods

    /// <summary>
    /// Formats record members into <paramref name="builder"/>, redacting sensitive token values.
    /// </summary>
    /// <param name="builder">The <see cref="StringBuilder"/> to append to.</param>
    /// <returns><see langword="true"/>.</returns>
    protected override bool PrintMembers(StringBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        if (base.PrintMembers(builder))
        {
            _ = builder.Append(", ");
        }

        _ = builder.Append(nameof(this.AccessToken)).Append(" = ").Append(string.IsNullOrEmpty(this.AccessToken) ? "[EMPTY]" : "[REDACTED]");
        _ = builder.Append(", ").Append(nameof(this.RefreshToken)).Append(" = ").Append(string.IsNullOrEmpty(this.RefreshToken) ? "[EMPTY]" : "[REDACTED]");
        _ = builder.Append(", ").Append(nameof(this.IdToken)).Append(" = ").Append(string.IsNullOrEmpty(this.IdToken) ? "[EMPTY]" : "[REDACTED]");
        _ = builder.Append(", ").Append(nameof(this.Expires)).Append(" = ").Append(this.Expires);
        _ = builder.Append(", ").Append(nameof(this.ExpiresIn)).Append(" = ").Append(this.ExpiresIn);
        _ = builder.Append(", ").Append(nameof(this.RefreshTokenExpiresIn)).Append(" = ").Append(this.RefreshTokenExpiresIn);
        _ = builder.Append(", ").Append(nameof(this.Scopes)).Append(" = ").Append(this.Scopes);
        _ = builder.Append(", ").Append(nameof(this.TokenType)).Append(" = ").Append(this.TokenType);
        _ = builder.Append(", ").Append(nameof(this.ErrorDescription)).Append(" = ").Append(this.ErrorDescription);
        return true;
    }

    #endregion Protected Methods

    #region Internal Methods

    /// <summary>
    /// Creates an empty-token <see cref="YouTubeSession"/> preserving client credentials and transport overrides for OAuth token calls.
    /// </summary>
    /// <param name="session">The source session.</param>
    /// <returns>A new <see cref="YouTubeSession"/> with <see cref="YouTubeToken.Empty"/>.</returns>
    internal static YouTubeSession CreateTokenRequestSession(YouTubeSession session) => new()
    {
        Token = YouTubeToken.Empty,
        CancellationToken = session.CancellationToken,
        CustomBaseUri = session.CustomBaseUri,
        CustomOAuthBaseUri = session.CustomOAuthBaseUri,
        CustomClientId = session.CustomClientId,
        CustomClientSecret = session.CustomClientSecret,
        CustomHttpClient = session.CustomHttpClient,
        RateLimiter = session.RateLimiter,
        TimeProvider = session.TimeProvider
    };

    /// <summary>
    /// Validates that <paramref name="codeVerifier"/> satisfies RFC 7636 length and character restrictions.
    /// </summary>
    /// <param name="codeVerifier">The PKCE code verifier string.</param>
    /// <param name="paramName">The parameter name for exception reporting.</param>
    /// <exception cref="ArgumentNullException"><paramref name="codeVerifier"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="codeVerifier"/> is invalid per RFC 7636.</exception>
    internal static void ValidateCodeVerifier(string codeVerifier, string paramName)
    {
        ArgumentNullException.ThrowIfNull(codeVerifier, paramName);

        if (codeVerifier.Length is < 43 or > 128 || codeVerifier.AsSpan().ContainsAnyExcept(_codeVerifierAllowedChars))
        {
            throw new ArgumentException("Code verifier must be between 43 and 128 characters using only RFC 7636 unreserved characters ([A-Za-z0-9\\-._~]).", paramName);
        }
    }

    #endregion Internal Methods
}
