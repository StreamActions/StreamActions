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
using StreamActions.Discord.Exceptions;
using StreamActions.Discord.Permissions;
using System.Buffers;
using System.Collections.Specialized;
using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace StreamActions.Discord.OAuth;

/// <summary>
/// Implements Discord OAuth2 authorization URL generation (with PKCE S256 and bot invite options), code exchange, token refresh, revocation, and authorization introspection.
/// </summary>
[DocParser("Discord OAuth2", 285, "https://docs.discord.com/developers/topics/oauth2", "discord/DiscordParser")]
public sealed class DiscordOAuthClient : IDisposable
{
    #region Private Fields

    /// <summary>
    /// Allowed unreserved ASCII characters for RFC 7636 PKCE code verifiers.
    /// </summary>
    private static readonly SearchValues<char> _codeVerifierAllowedChars =
        SearchValues.Create("ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789-._~");

    /// <summary>
    /// The Discord API base URI ending with a trailing slash.
    /// </summary>
    private readonly Uri _apiBaseUri;

    /// <summary>
    /// The Discord OAuth2 authorization endpoint URI.
    /// </summary>
    private readonly Uri _authorizeEndpoint;

    /// <summary>
    /// The HTTP client used for OAuth2 token requests.
    /// </summary>
    private readonly HttpClient _httpClient;

    /// <summary>
    /// Indicates whether <see cref="_httpClient"/> was created internally and should be disposed.
    /// </summary>
    private readonly bool _ownsHttpClient;

    /// <summary>
    /// The Discord OAuth2 token revocation endpoint URI.
    /// </summary>
    private readonly Uri _revokeEndpoint;

    /// <summary>
    /// The Discord OAuth2 token exchange/refresh endpoint URI.
    /// </summary>
    private readonly Uri _tokenEndpoint;

    /// <summary>
    /// The <c>User-Agent</c> header sent on outbound OAuth2 HTTP requests.
    /// </summary>
    private readonly string _userAgent;

    #endregion Private Fields

    #region Public Constructors

    /// <summary>
    /// Initializes a new instance of the <see cref="DiscordOAuthClient"/> class.
    /// </summary>
    /// <param name="options">Optional endpoint and HTTP client configuration.</param>
    public DiscordOAuthClient(DiscordOAuthClientOptions? options = null)
    {
        DiscordOAuthClientOptions resolved = options ?? new DiscordOAuthClientOptions();
        this._authorizeEndpoint = resolved.AuthorizeEndpoint ?? new Uri(DiscordApiConstants.DefaultOAuthAuthorizeEndpoint);
        this._tokenEndpoint = resolved.TokenEndpoint ?? new Uri(DiscordApiConstants.DefaultOAuthTokenEndpoint);
        this._revokeEndpoint = resolved.RevokeEndpoint ?? new Uri(DiscordApiConstants.DefaultOAuthRevokeEndpoint);

        Uri rawApiBase = resolved.ApiBaseUri ?? new Uri(DiscordApiConstants.DefaultApiBaseAddress);
        string apiBaseString = rawApiBase.AbsoluteUri.EndsWith('/') ? rawApiBase.AbsoluteUri : $"{rawApiBase.AbsoluteUri}/";
        this._apiBaseUri = new Uri(apiBaseString, UriKind.Absolute);

        this._userAgent = string.IsNullOrWhiteSpace(resolved.UserAgent)
            ? DiscordApiConstants.DefaultUserAgent
            : resolved.UserAgent;

        if (resolved.HttpClient is not null)
        {
            this._httpClient = resolved.HttpClient;
            this._ownsHttpClient = false;
        }
        else
        {
            this._httpClient = CreatePooledHttpClient();
            this._ownsHttpClient = true;
        }
    }

    #endregion Public Constructors

    #region Public Methods

    /// <summary>
    /// Builds a Discord OAuth2 authorization or bot invite <see cref="Uri"/> with optional PKCE S256, bot permission bitmask, and guild pre-selection.
    /// </summary>
    /// <param name="clientId">The Discord application client ID.</param>
    /// <param name="redirectUri">The registered OAuth2 redirect URI.</param>
    /// <param name="scopes">The requested OAuth2 scopes (for example, <c>identify</c>, <c>bot</c>, <c>applications.commands</c>).</param>
    /// <param name="state">The opaque CSRF protection state parameter.</param>
    /// <param name="codeChallenge">Optional RFC 7636 S256 PKCE code challenge.</param>
    /// <param name="permissions">Optional bot invite permissions bitmask when <c>bot</c> scope is requested.</param>
    /// <param name="guildId">Optional guild snowflake ID to pre-select during bot authorization.</param>
    /// <param name="disableGuildSelect">When <see langword="true"/>, prevents the user from changing the selected guild.</param>
    /// <param name="prompt">Optional Discord prompt behavior (<c>consent</c> or <c>none</c>).</param>
    /// <param name="responseType">The OAuth2 <c>response_type</c>, defaulting to <c>code</c>.</param>
    /// <returns>The fully constructed authorization <see cref="Uri"/>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="clientId"/>, <paramref name="redirectUri"/>, or <paramref name="scopes"/> is <see langword="null"/> or empty.</exception>
    public Uri BuildAuthorizeUri(
        string clientId,
        Uri redirectUri,
        IEnumerable<string> scopes,
        string? state = null,
        string? codeChallenge = null,
        DiscordPermissions? permissions = null,
        string? guildId = null,
        bool disableGuildSelect = false,
        string? prompt = null,
        string responseType = "code")
    {
        if (string.IsNullOrWhiteSpace(clientId))
        {
            throw new ArgumentNullException(nameof(clientId));
        }

        ArgumentNullException.ThrowIfNull(redirectUri);
        ArgumentNullException.ThrowIfNull(scopes);

        string[] scopeList = [.. scopes.Where(s => !string.IsNullOrWhiteSpace(s))];
        if (scopeList.Length == 0)
        {
            throw new ArgumentNullException(nameof(scopes), "At least one OAuth2 scope must be specified.");
        }

        if (string.IsNullOrWhiteSpace(responseType))
        {
            throw new ArgumentNullException(nameof(responseType));
        }

        NameValueCollection query = new()
        {
            { "client_id", clientId },
            { "redirect_uri", redirectUri.AbsoluteUri },
            { "response_type", responseType },
            { "scope", string.Join(' ', scopeList) }
        };

        if (!string.IsNullOrWhiteSpace(state))
        {
            query.Add("state", state);
        }

        if (!string.IsNullOrWhiteSpace(codeChallenge))
        {
            query.Add("code_challenge", codeChallenge);
            query.Add("code_challenge_method", "S256");
        }

        if (permissions.HasValue)
        {
            query.Add("permissions", ((ulong)permissions.Value).ToString(CultureInfo.InvariantCulture));
        }

        if (!string.IsNullOrWhiteSpace(guildId))
        {
            _ = DiscordSnowflake.Validate(guildId, nameof(guildId));
            query.Add("guild_id", guildId);
        }

        if (disableGuildSelect)
        {
            query.Add("disable_guild_select", "true");
        }

        if (!string.IsNullOrWhiteSpace(prompt))
        {
            query.Add("prompt", prompt);
        }

        return Util.BuildUri(this._authorizeEndpoint, query);
    }

    /// <summary>
    /// Computes the RFC 7636 <c>S256</c> PKCE code challenge from a validated <paramref name="codeVerifier"/>.
    /// </summary>
    /// <param name="codeVerifier">The PKCE code verifier (43 to 128 unreserved characters).</param>
    /// <returns>The Base64Url-encoded SHA-256 code challenge without padding.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="codeVerifier"/> is <see langword="null"/> or whitespace.</exception>
    /// <exception cref="ArgumentException"><paramref name="codeVerifier"/> violates RFC 7636 length or character constraints.</exception>
    public static string ComputeCodeChallengeS256(string codeVerifier)
    {
        ValidateCodeVerifier(codeVerifier);
        byte[] hash = SHA256.HashData(Encoding.ASCII.GetBytes(codeVerifier));
        return Base64UrlEncode(hash);
    }

    /// <summary>
    /// Exchanges an authorization code for an OAuth2 access token and refresh token.
    /// </summary>
    /// <param name="clientId">The Discord application client ID.</param>
    /// <param name="clientSecret">The Discord application client secret.</param>
    /// <param name="code">The authorization code received from Discord's redirect callback.</param>
    /// <param name="redirectUri">The exact redirect URI used during authorization.</param>
    /// <param name="codeVerifier">Optional RFC 7636 PKCE code verifier matching the challenge sent in <see cref="BuildAuthorizeUri"/>.</param>
    /// <param name="cancellationToken">A cancellation token to cancel the operation.</param>
    /// <returns>The <see cref="DiscordOAuthTokenResponse"/>.</returns>
    /// <remarks>
    /// <para>
    /// HTTP status codes: <c>200 OK</c>, <c>400 Bad Request</c>, <c>401 Unauthorized</c>, <c>429 Too Many Requests</c>.
    /// </para>
    /// </remarks>
    public async Task<DiscordOAuthTokenResponse> ExchangeCodeAsync(
        string clientId,
        string clientSecret,
        string code,
        Uri redirectUri,
        string? codeVerifier = null,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(clientId))
        {
            throw new ArgumentNullException(nameof(clientId));
        }

        if (string.IsNullOrWhiteSpace(clientSecret))
        {
            throw new ArgumentNullException(nameof(clientSecret));
        }

        if (string.IsNullOrWhiteSpace(code))
        {
            throw new ArgumentNullException(nameof(code));
        }

        ArgumentNullException.ThrowIfNull(redirectUri);

        Dictionary<string, string> form = new(StringComparer.Ordinal)
        {
            ["client_id"] = clientId,
            ["client_secret"] = clientSecret,
            ["grant_type"] = "authorization_code",
            ["code"] = code,
            ["redirect_uri"] = redirectUri.AbsoluteUri
        };

        if (!string.IsNullOrWhiteSpace(codeVerifier))
        {
            ValidateCodeVerifier(codeVerifier);
            form["code_verifier"] = codeVerifier;
        }

        return await this.PostTokenFormAsync(this._tokenEndpoint, form, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Generates a cryptographically random RFC 7636 PKCE code verifier.
    /// </summary>
    /// <param name="byteLength">Number of random bytes before Base64Url encoding (32 to 96 bytes, yielding 43 to 128 characters).</param>
    /// <returns>A Base64Url-encoded PKCE code verifier.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="byteLength"/> is outside <c>[32, 96]</c>.</exception>
    public static string GenerateCodeVerifier(int byteLength = 32)
    {
        if (byteLength is < 32 or > 96)
        {
            throw new ArgumentOutOfRangeException(nameof(byteLength), byteLength, "Code verifier byte length must be between 32 and 96.");
        }

        byte[] randomBytes = RandomNumberGenerator.GetBytes(byteLength);
        return Base64UrlEncode(randomBytes);
    }

    /// <summary>
    /// Retrieves current authorization details (application, scopes, expiration, and user) for an OAuth2 bearer token.
    /// </summary>
    /// <param name="bearerAccessToken">The OAuth2 bearer access token.</param>
    /// <param name="cancellationToken">A cancellation token to cancel the operation.</param>
    /// <returns>The <see cref="DiscordApplicationAuthorization"/> details.</returns>
    /// <remarks>
    /// <para>
    /// HTTP status codes: <c>200 OK</c>, <c>401 Unauthorized</c>, <c>429 Too Many Requests</c>.
    /// </para>
    /// </remarks>
    public async Task<DiscordApplicationAuthorization> GetCurrentAuthorizationAsync(
        string bearerAccessToken,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(bearerAccessToken))
        {
            throw new ArgumentNullException(nameof(bearerAccessToken));
        }

        Uri requestUri = new(this._apiBaseUri, "oauth2/@me");
        using HttpRequestMessage request = new(HttpMethod.Get, requestUri);
        request.Headers.TryAddWithoutValidation("User-Agent", this._userAgent);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearerAccessToken);

        using HttpResponseMessage response = await this._httpClient.SendAsync(request, cancellationToken).ConfigureAwait(false);
        string body = response.Content is null
            ? string.Empty
            : await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);

        if (!response.IsSuccessStatusCode)
        {
            throw new DiscordApiException(
                response.StatusCode,
                null,
                $"Discord OAuth2 authorization lookup failed with HTTP {(int)response.StatusCode}.",
                body);
        }

        DiscordApplicationAuthorization? authorization = JsonSerializer.Deserialize<DiscordApplicationAuthorization>(body, DiscordApiConstants.SerializerOptions);
        return authorization ?? throw new DiscordApiException(HttpStatusCode.InternalServerError, null, "Discord returned an empty OAuth2 authorization payload.");
    }

    /// <summary>
    /// Creates a pooled <see cref="HttpClient"/> configured with a 2-minute <see cref="SocketsHttpHandler.PooledConnectionLifetime"/>.
    /// </summary>
    /// <returns>A newly created <see cref="HttpClient"/>.</returns>
    private static HttpClient CreatePooledHttpClient()
    {
        SocketsHttpHandler? handler = new()
        {
            PooledConnectionLifetime = TimeSpan.FromMinutes(2)
        };

        try
        {
            HttpClient client = new(handler, disposeHandler: true);
            handler = null;
            return client;
        }
        finally
        {
            handler?.Dispose();
        }
    }

    /// <summary>
    /// Refreshes an expired or expiring Discord OAuth2 access token using a refresh token.
    /// </summary>
    /// <param name="clientId">The Discord application client ID.</param>
    /// <param name="clientSecret">The Discord application client secret.</param>
    /// <param name="refreshToken">The OAuth2 refresh token.</param>
    /// <param name="cancellationToken">A cancellation token to cancel the operation.</param>
    /// <returns>The refreshed <see cref="DiscordOAuthTokenResponse"/>.</returns>
    /// <remarks>
    /// <para>
    /// HTTP status codes: <c>200 OK</c>, <c>400 Bad Request</c>, <c>401 Unauthorized</c>, <c>429 Too Many Requests</c>.
    /// </para>
    /// </remarks>
    public Task<DiscordOAuthTokenResponse> RefreshTokenAsync(
        string clientId,
        string clientSecret,
        string refreshToken,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(clientId))
        {
            throw new ArgumentNullException(nameof(clientId));
        }

        if (string.IsNullOrWhiteSpace(clientSecret))
        {
            throw new ArgumentNullException(nameof(clientSecret));
        }

        if (string.IsNullOrWhiteSpace(refreshToken))
        {
            throw new ArgumentNullException(nameof(refreshToken));
        }

        Dictionary<string, string> form = new(StringComparer.Ordinal)
        {
            ["client_id"] = clientId,
            ["client_secret"] = clientSecret,
            ["grant_type"] = "refresh_token",
            ["refresh_token"] = refreshToken
        };

        return this.PostTokenFormAsync(this._tokenEndpoint, form, cancellationToken);
    }

    /// <summary>
    /// Revokes an active Discord OAuth2 access token or refresh token.
    /// </summary>
    /// <param name="clientId">The Discord application client ID.</param>
    /// <param name="clientSecret">The Discord application client secret.</param>
    /// <param name="token">The access or refresh token to revoke.</param>
    /// <param name="tokenTypeHint">Optional token type hint (<c>access_token</c> or <c>refresh_token</c>).</param>
    /// <param name="cancellationToken">A cancellation token to cancel the operation.</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation.</returns>
    /// <remarks>
    /// <para>
    /// HTTP status codes: <c>200 OK</c>, <c>400 Bad Request</c>, <c>401 Unauthorized</c>, <c>429 Too Many Requests</c>.
    /// </para>
    /// </remarks>
    public async Task RevokeTokenAsync(
        string clientId,
        string clientSecret,
        string token,
        string? tokenTypeHint = null,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(clientId))
        {
            throw new ArgumentNullException(nameof(clientId));
        }

        if (string.IsNullOrWhiteSpace(clientSecret))
        {
            throw new ArgumentNullException(nameof(clientSecret));
        }

        if (string.IsNullOrWhiteSpace(token))
        {
            throw new ArgumentNullException(nameof(token));
        }

        Dictionary<string, string> form = new(StringComparer.Ordinal)
        {
            ["client_id"] = clientId,
            ["client_secret"] = clientSecret,
            ["token"] = token
        };

        if (!string.IsNullOrWhiteSpace(tokenTypeHint))
        {
            form["token_type_hint"] = tokenTypeHint;
        }

        using HttpRequestMessage request = new(HttpMethod.Post, this._revokeEndpoint);
        request.Headers.TryAddWithoutValidation("User-Agent", this._userAgent);
        request.Content = new FormUrlEncodedContent(form);

        using HttpResponseMessage response = await this._httpClient.SendAsync(request, cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            string body = response.Content is null
                ? string.Empty
                : await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);

            throw new DiscordApiException(
                response.StatusCode,
                null,
                $"Discord OAuth2 token revocation failed with HTTP {(int)response.StatusCode}.",
                body);
        }
    }

    /// <summary>
    /// Releases the internally created <see cref="HttpClient"/>, if owned by this instance.
    /// </summary>
    public void Dispose()
    {
        if (this._ownsHttpClient)
        {
            this._httpClient.Dispose();
        }
    }

    #endregion Public Methods

    #region Private Methods

    /// <summary>
    /// Encodes bytes as unpadded Base64Url per RFC 4648 section 5.
    /// </summary>
    /// <param name="bytes">The input bytes.</param>
    /// <returns>The Base64Url-encoded string.</returns>
    private static string Base64UrlEncode(byte[] bytes) =>
        Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    /// <summary>
    /// Validates an RFC 7636 PKCE code verifier.
    /// </summary>
    /// <param name="codeVerifier">The verifier string to validate.</param>
    private static void ValidateCodeVerifier(string codeVerifier)
    {
        if (string.IsNullOrWhiteSpace(codeVerifier))
        {
            throw new ArgumentNullException(nameof(codeVerifier));
        }

        if (codeVerifier.Length is < 43 or > 128)
        {
            throw new ArgumentException("PKCE code verifier length must be between 43 and 128 characters.", nameof(codeVerifier));
        }

        if (codeVerifier.AsSpan().IndexOfAnyExcept(_codeVerifierAllowedChars) >= 0)
        {
            throw new ArgumentException("PKCE code verifier contains characters outside [A-Za-z0-9-._~].", nameof(codeVerifier));
        }
    }

    /// <summary>
    /// Posts a form-urlencoded OAuth2 token request and deserializes the <see cref="DiscordOAuthTokenResponse"/>.
    /// </summary>
    /// <param name="endpoint">The OAuth2 token endpoint URI.</param>
    /// <param name="form">The form fields.</param>
    /// <param name="cancellationToken">A cancellation token to cancel the operation.</param>
    /// <returns>The deserialized <see cref="DiscordOAuthTokenResponse"/>.</returns>
    private async Task<DiscordOAuthTokenResponse> PostTokenFormAsync(
        Uri endpoint,
        Dictionary<string, string> form,
        CancellationToken cancellationToken)
    {
        using HttpRequestMessage request = new(HttpMethod.Post, endpoint);
        request.Headers.TryAddWithoutValidation("User-Agent", this._userAgent);
        request.Content = new FormUrlEncodedContent(form);

        using HttpResponseMessage response = await this._httpClient.SendAsync(request, cancellationToken).ConfigureAwait(false);
        DiscordOAuthTokenResponse? tokenResponse = await response.ReadFromJsonAsync<DiscordOAuthTokenResponse>(
            DiscordApiConstants.SerializerOptions,
            cancellationToken).ConfigureAwait(false);

        return tokenResponse ?? throw new DiscordApiException(
            response.StatusCode,
            null,
            $"Discord OAuth2 endpoint returned an empty response with HTTP {(int)response.StatusCode}.");
    }

    #endregion Private Methods
}
