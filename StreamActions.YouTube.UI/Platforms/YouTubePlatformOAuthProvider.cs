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

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using StreamActions.Abstractions.Platforms;
using StreamActions.YouTube.Api.Channels;
using StreamActions.YouTube.Api.Common;
using StreamActions.YouTube.OAuth;
using StreamActions.YouTube.UI.Plugins;

namespace StreamActions.YouTube.UI.Platforms;

/// <summary>
/// Implements <see cref="IPlatformOAuthProvider"/> for YouTube and Google OpenID Connect using <see cref="GoogleOAuthToken"/> and <see cref="GoogleUserInfo"/>.
/// </summary>
public sealed class YouTubePlatformOAuthProvider : IPlatformOAuthProvider
{
    #region Public Constants

    /// <summary>
    /// Named HTTP client identifier used with <see cref="IHttpClientFactory"/>.
    /// </summary>
    public const string HttpClientName = "YouTubeOAuth";

    #endregion Public Constants

    #region Private Fields

    /// <summary>
    /// Default OIDC scopes requested for panel sign-in and identity linking.
    /// </summary>
    private static readonly string[] _defaultLoginScopes =
    [
        YouTubeScope.OpenId.Name!,
        YouTubeScope.Profile.Name!,
        YouTubeScope.Email.Name!,
    ];

    /// <summary>
    /// Default OAuth scopes requested for YouTube broadcaster workspace authorization.
    /// </summary>
    private static readonly string[] _defaultBroadcasterScopes =
    [
        YouTubeScope.YouTube.Name!,
        YouTubeScope.YouTubeForceSsl.Name!,
        YouTubeScope.YouTubeReadonly.Name!,
    ];

    /// <summary>
    /// Default OAuth scopes requested for YouTube bot chat account authorization.
    /// </summary>
    private static readonly string[] _defaultBotScopes =
    [
        YouTubeScope.YouTubeForceSsl.Name!,
        YouTubeScope.YouTubeReadonly.Name!,
    ];

    /// <summary>
    /// Optional HTTP client factory for creating outbound HTTP clients.
    /// </summary>
    private readonly IHttpClientFactory? _httpClientFactory;

    /// <summary>
    /// Optional explicit HTTP client used in unit or integration tests.
    /// </summary>
    private readonly HttpClient? _explicitHttpClient;

    /// <summary>
    /// Configured Google OAuth/OIDC and YouTube Data API endpoint overrides.
    /// </summary>
    private readonly YouTubeOAuthEndpointOptions _endpoints;

    /// <summary>
    /// Time provider used to compute token expiration timestamps.
    /// </summary>
    private readonly TimeProvider _timeProvider;

    #endregion Private Fields

    #region Public Constructors

    /// <summary>
    /// Initializes a new instance of the <see cref="YouTubePlatformOAuthProvider"/> class for dependency injection.
    /// </summary>
    /// <param name="httpClientFactory">Optional HTTP client factory.</param>
    /// <param name="endpointOptions">Optional endpoint URL overrides.</param>
    /// <param name="timeProvider">Optional time provider.</param>
    [ActivatorUtilitiesConstructor]
    public YouTubePlatformOAuthProvider(
        IHttpClientFactory? httpClientFactory = null,
        IOptions<YouTubeOAuthEndpointOptions>? endpointOptions = null,
        TimeProvider? timeProvider = null)
    {
        this._httpClientFactory = httpClientFactory;
        this._endpoints = endpointOptions?.Value ?? new YouTubeOAuthEndpointOptions();
        this._timeProvider = timeProvider ?? TimeProvider.System;
    }

    #endregion Public Constructors

    #region Internal Constructors

    /// <summary>
    /// Initializes a new instance of the <see cref="YouTubePlatformOAuthProvider"/> class with explicit test dependencies.
    /// </summary>
    /// <param name="endpointOptions">Endpoint URL overrides.</param>
    /// <param name="httpClient">Optional explicit HTTP client.</param>
    /// <param name="timeProvider">Optional time provider.</param>
    internal YouTubePlatformOAuthProvider(
        YouTubeOAuthEndpointOptions endpointOptions,
        HttpClient? httpClient = null,
        TimeProvider? timeProvider = null)
    {
        ArgumentNullException.ThrowIfNull(endpointOptions);

        this._endpoints = endpointOptions;
        this._explicitHttpClient = httpClient;
        this._timeProvider = timeProvider ?? TimeProvider.System;
    }

    #endregion Internal Constructors

    #region Internal Properties

    /// <summary>
    /// Gets the default scopes required for YouTube broadcaster workspace authorizations.
    /// </summary>
    internal static IReadOnlyList<string> BroadcasterDefaultScopes => _defaultBroadcasterScopes;

    #endregion Internal Properties

    #region Public Properties

    /// <inheritdoc/>
    public string PlatformId => "youtube";

    /// <inheritdoc/>
    public IReadOnlyList<string> DefaultLoginScopes => _defaultLoginScopes;

    /// <inheritdoc/>
    public IReadOnlyList<string> DefaultBroadcasterScopes => _defaultBroadcasterScopes;

    /// <inheritdoc/>
    public IReadOnlyList<string> DefaultBotScopes => _defaultBotScopes;

    #endregion Public Properties

    #region Public Methods

    /// <inheritdoc/>
    public Uri BuildAuthorizationUri(
        string clientId,
        Uri redirectUri,
        IReadOnlyCollection<string>? scopes,
        string state,
        bool forceVerify = false,
        string? nonce = null,
        string? codeChallenge = null,
        string? codeChallengeMethod = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(clientId);
        ArgumentNullException.ThrowIfNull(redirectUri);
        ArgumentException.ThrowIfNullOrWhiteSpace(state);

        using YouTubeSession session = new()
        {
            CustomOAuthBaseUri = this._endpoints.CustomOAuthBaseUri,
        };

        return GoogleOAuthToken.BuildAuthorizationUri(
            clientId,
            redirectUri,
            scopes,
            state,
            offlineAccess: true,
            prompt: forceVerify ? "consent" : null,
            codeChallenge: codeChallenge,
            codeChallengeMethod: codeChallengeMethod,
            authorizeEndpoint: this._endpoints.AuthorizeEndpoint,
            session: session);
    }

    /// <inheritdoc/>
    public async ValueTask<PlatformOAuthTokenResult> ExchangeCodeAsync(
        string clientId,
        string? clientSecret,
        string code,
        Uri redirectUri,
        string? expectedNonce = null,
        string? codeVerifier = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(clientId);
        ArgumentException.ThrowIfNullOrWhiteSpace(code);
        ArgumentNullException.ThrowIfNull(redirectUri);

        string? normalizedSecret = string.IsNullOrWhiteSpace(clientSecret) ? null : clientSecret;
        string? normalizedVerifier = string.IsNullOrWhiteSpace(codeVerifier) ? null : codeVerifier;
        if (normalizedSecret is null && normalizedVerifier is null)
        {
            throw new ArgumentException("A client secret is required when no PKCE code verifier is provided.", nameof(clientSecret));
        }

        (HttpClient? httpClient, bool shouldDisposeHttp) = this.AcquireHttpClient();
        try
        {
            using YouTubeSession exchangeSession = new()
            {
                CancellationToken = cancellationToken,
                CustomBaseUri = this._endpoints.CustomApiBaseUri,
                CustomOAuthBaseUri = this._endpoints.CustomOAuthBaseUri,
                CustomClientId = clientId,
                CustomClientSecret = normalizedSecret,
                CustomHttpClient = httpClient,
                TimeProvider = this._timeProvider,
                Token = YouTubeToken.Empty,
            };

            GoogleOAuthToken? token = await GoogleOAuthToken
                .ExchangeCodeAsync(code, redirectUri, exchangeSession, this._endpoints.TokenEndpoint, normalizedVerifier)
                .ConfigureAwait(false);

            if (token is null || !token.IsSuccessStatusCode || string.IsNullOrWhiteSpace(token.AccessToken))
            {
                throw new InvalidOperationException(
                    $"YouTube authorization code exchange failed: {token?.ErrorDescription ?? token?.Message ?? token?.Status.ToString() ?? "no response"}".Trim());
            }

            IReadOnlyList<string> scopes = MapScopes(token.Scopes);
            DateTimeOffset? expiresAtUtc = token.ExpiresIn > 0
                ? this._timeProvider.GetUtcNow().AddSeconds(token.ExpiresIn)
                : null;

            string? platformUserId = null;
            string? platformUsername = null;
            string? displayName = null;
            string? email = null;

            using YouTubeSession apiSession = new()
            {
                CancellationToken = cancellationToken,
                CustomBaseUri = this._endpoints.CustomApiBaseUri,
                CustomOAuthBaseUri = this._endpoints.CustomOAuthBaseUri,
                CustomClientId = clientId,
                CustomClientSecret = normalizedSecret,
                CustomHttpClient = httpClient,
                TimeProvider = this._timeProvider,
                Token = YouTubeToken.FromApiResponse(token),
            };

            if (HasAnyOidcScope(scopes) || !string.IsNullOrWhiteSpace(token.IdToken))
            {
                GoogleUserInfo? userInfo = await GoogleUserInfo
                    .GetAsync(apiSession, this._endpoints.UserInfoEndpoint)
                    .ConfigureAwait(false);

                if (userInfo is not null && userInfo.IsSuccessStatusCode)
                {
                    platformUserId = userInfo.Subject;
                    displayName = userInfo.Name;
                    email = userInfo.Email;
                    platformUsername = userInfo.Email ?? userInfo.Name ?? userInfo.Subject;
                }
            }

            if (HasAnyYouTubeScope(scopes))
            {
                YouTubeListResponse<Channel>? channelResponse = await Channel
                    .GetAsync(apiSession, mine: true, part: "snippet")
                    .ConfigureAwait(false);

                Channel? channel = channelResponse?.Items is { Count: > 0 } items ? items[0] : null;
                if (channel is not null)
                {
                    if (!string.IsNullOrWhiteSpace(channel.Id))
                    {
                        platformUserId = channel.Id;
                    }

                    if (!string.IsNullOrWhiteSpace(channel.Snippet?.CustomUrl))
                    {
                        platformUsername = channel.Snippet.CustomUrl;
                    }
                    else if (!string.IsNullOrWhiteSpace(channel.Snippet?.Title))
                    {
                        platformUsername ??= channel.Snippet.Title;
                    }

                    if (!string.IsNullOrWhiteSpace(channel.Snippet?.Title))
                    {
                        displayName = channel.Snippet.Title;
                    }
                }
            }

            if (string.IsNullOrWhiteSpace(platformUserId))
            {
                GoogleTokenInfo? tokenInfo = await GoogleOAuthToken
                    .GetTokenInfoAsync(apiSession, this._endpoints.TokenInfoEndpoint)
                    .ConfigureAwait(false);

                if (tokenInfo is not null && tokenInfo.IsSuccessStatusCode)
                {
                    platformUserId ??= tokenInfo.Subject;
                    email ??= tokenInfo.Email;
                    platformUsername ??= tokenInfo.Email ?? tokenInfo.Subject;
                    displayName ??= tokenInfo.Email ?? tokenInfo.Subject;
                }
            }

            return new PlatformOAuthTokenResult(
                token.AccessToken,
                token.RefreshToken,
                expiresAtUtc,
                scopes,
                token.TokenType,
                token.IdToken,
                platformUserId,
                platformUsername,
                displayName,
                email);
        }
        finally
        {
            if (shouldDisposeHttp)
            {
                httpClient?.Dispose();
            }
        }
    }

    /// <inheritdoc/>
    public async ValueTask<PlatformOAuthTokenResult> RefreshTokenAsync(
        string clientId,
        string? clientSecret,
        string refreshToken,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(clientId);
        ArgumentException.ThrowIfNullOrWhiteSpace(refreshToken);

        (HttpClient? httpClient, bool shouldDisposeHttp) = this.AcquireHttpClient();
        try
        {
            using YouTubeSession session = new()
            {
                CancellationToken = cancellationToken,
                CustomBaseUri = this._endpoints.CustomApiBaseUri,
                CustomOAuthBaseUri = this._endpoints.CustomOAuthBaseUri,
                CustomClientId = clientId,
                CustomClientSecret = string.IsNullOrWhiteSpace(clientSecret) ? null : clientSecret,
                CustomHttpClient = httpClient,
                TimeProvider = this._timeProvider,
                Token = new YouTubeToken
                {
                    AccessToken = "refresh-placeholder",
                    RefreshToken = refreshToken,
                },
            };

            GoogleOAuthToken? refreshed = await GoogleOAuthToken
                .RefreshAsync(session, this._endpoints.TokenEndpoint)
                .ConfigureAwait(false);

            if (refreshed is null || !refreshed.IsSuccessStatusCode || string.IsNullOrWhiteSpace(refreshed.AccessToken))
            {
                throw new InvalidOperationException(
                    $"YouTube token refresh failed: {refreshed?.ErrorDescription ?? refreshed?.Message ?? refreshed?.Status.ToString() ?? "no response"}".Trim());
            }

            DateTimeOffset? expiresAtUtc = refreshed.ExpiresIn > 0
                ? this._timeProvider.GetUtcNow().AddSeconds(refreshed.ExpiresIn)
                : null;

            return new PlatformOAuthTokenResult(
                refreshed.AccessToken,
                refreshed.RefreshToken ?? refreshToken,
                expiresAtUtc,
                MapScopes(refreshed.Scopes),
                refreshed.TokenType,
                refreshed.IdToken);
        }
        finally
        {
            if (shouldDisposeHttp)
            {
                httpClient?.Dispose();
            }
        }
    }

    /// <inheritdoc/>
    public async ValueTask<PlatformTokenValidationResult> ValidateTokenAsync(
        string accessToken,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(accessToken);

        (HttpClient? httpClient, bool shouldDisposeHttp) = this.AcquireHttpClient();
        try
        {
            using YouTubeSession session = new()
            {
                CancellationToken = cancellationToken,
                CustomOAuthBaseUri = this._endpoints.CustomOAuthBaseUri,
                CustomHttpClient = httpClient,
                TimeProvider = this._timeProvider,
                Token = new YouTubeToken
                {
                    AccessToken = accessToken,
                },
            };

            GoogleTokenInfo? info = await GoogleOAuthToken
                .GetTokenInfoAsync(session, this._endpoints.TokenInfoEndpoint)
                .ConfigureAwait(false);

            if (info is null || !info.IsSuccessStatusCode)
            {
                return new PlatformTokenValidationResult(IsValid: false);
            }

            DateTimeOffset? expiresAtUtc = info.ExpiresIn is > 0
                ? this._timeProvider.GetUtcNow().AddSeconds(info.ExpiresIn.Value)
                : info.Expires.HasValue
                    ? new DateTimeOffset(DateTime.SpecifyKind(info.Expires.Value, DateTimeKind.Utc), TimeSpan.Zero)
                    : null;

            return new PlatformTokenValidationResult(
                IsValid: true,
                ClientId: info.Audience ?? info.AuthorizedParty,
                PlatformUserId: info.Subject,
                PlatformUsername: info.Email ?? info.Subject,
                Scopes: MapScopes(info.Scopes),
                ExpiresAtUtc: expiresAtUtc);
        }
        finally
        {
            if (shouldDisposeHttp)
            {
                httpClient?.Dispose();
            }
        }
    }

    /// <inheritdoc/>
    public async ValueTask RevokeTokenAsync(
        string clientId,
        string token,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(clientId);
        ArgumentException.ThrowIfNullOrWhiteSpace(token);

        (HttpClient? httpClient, bool shouldDisposeHttp) = this.AcquireHttpClient();
        try
        {
            using YouTubeSession session = new()
            {
                CancellationToken = cancellationToken,
                CustomOAuthBaseUri = this._endpoints.CustomOAuthBaseUri,
                CustomClientId = clientId,
                CustomHttpClient = httpClient,
                TimeProvider = this._timeProvider,
                Token = new YouTubeToken
                {
                    AccessToken = token,
                    RefreshToken = token,
                },
            };

            StreamActions.Common.Net.JsonApiResponse? response = await GoogleOAuthToken
                .RevokeAsync(session, this._endpoints.RevokeEndpoint)
                .ConfigureAwait(false);

            if (response is not null && !response.IsSuccessStatusCode)
            {
                throw new InvalidOperationException(
                    $"YouTube token revocation failed with status {response.Status}: {response.Message}".Trim());
            }
        }
        finally
        {
            if (shouldDisposeHttp)
            {
                httpClient?.Dispose();
            }
        }
    }

    #endregion Public Methods

    #region Private Methods

    /// <summary>
    /// Converts <see cref="YouTubeScope"/> instances to normalized scope name strings.
    /// </summary>
    /// <param name="scopes">The YouTube scope list.</param>
    /// <returns>A list of scope strings.</returns>
    private static List<string> MapScopes(IReadOnlyList<YouTubeScope>? scopes) =>
        scopes is null
            ? []
            : [.. scopes.Where(static s => !string.IsNullOrWhiteSpace(s.Name)).Select(static s => s.Name!)];

    /// <summary>
    /// Determines whether the granted scopes include OpenID Connect identity scopes.
    /// </summary>
    /// <param name="scopes">The granted scope names.</param>
    /// <returns><see langword="true"/> if an OIDC identity scope is present; otherwise, <see langword="false"/>.</returns>
    private static bool HasAnyOidcScope(IReadOnlyList<string> scopes) =>
        scopes.Count == 0
        || scopes.Any(static s =>
            string.Equals(s, YouTubeScope.OpenId.Name, StringComparison.OrdinalIgnoreCase)
            || string.Equals(s, YouTubeScope.Profile.Name, StringComparison.OrdinalIgnoreCase)
            || string.Equals(s, YouTubeScope.Email.Name, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Determines whether the granted scopes include any YouTube Data API v3 scope.
    /// </summary>
    /// <param name="scopes">The granted scope names.</param>
    /// <returns><see langword="true"/> if a YouTube Data API scope is present; otherwise, <see langword="false"/>.</returns>
    private static bool HasAnyYouTubeScope(IReadOnlyList<string> scopes) =>
        scopes.Any(static s =>
            string.Equals(s, YouTubeScope.YouTube.Name, StringComparison.OrdinalIgnoreCase)
            || string.Equals(s, YouTubeScope.YouTubeReadonly.Name, StringComparison.OrdinalIgnoreCase)
            || string.Equals(s, YouTubeScope.YouTubeForceSsl.Name, StringComparison.OrdinalIgnoreCase)
            || string.Equals(s, YouTubeScope.YouTubePartner.Name, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Acquires an <see cref="HttpClient"/> from the explicit instance or <see cref="IHttpClientFactory"/> when configured.
    /// </summary>
    /// <returns>The optional <see cref="HttpClient"/> and a flag indicating whether the caller must dispose it.</returns>
    private (HttpClient? Client, bool ShouldDispose) AcquireHttpClient() =>
        this._explicitHttpClient is not null
            ? (this._explicitHttpClient, false)
            : this._httpClientFactory is not null
                ? (this._httpClientFactory.CreateClient(HttpClientName), true)
                : (null, false);

    #endregion Private Methods
}
