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

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using StreamActions.Abstractions.Platforms;
using StreamActions.Discord.OAuth;
using StreamActions.Discord.Permissions;
using StreamActions.Discord.UI.Plugins;
using System.Diagnostics.CodeAnalysis;

namespace StreamActions.Discord.UI.Platforms;

/// <summary>
/// Implements <see cref="IPlatformOAuthProvider"/> for Discord OAuth2 identity linking,
/// workspace guild-picker onboarding, and bot invite URL generation.
/// </summary>
public sealed class DiscordPlatformOAuthProvider : IPlatformOAuthProvider
{
    #region Public Constants

    /// <summary>
    /// Named HTTP client identifier used with <see cref="IHttpClientFactory"/>.
    /// </summary>
    public const string HttpClientName = "DiscordOAuth";

    #endregion Public Constants

    #region Private Fields

    /// <summary>
    /// Default scopes requested for panel sign-in and viewer identity linking.
    /// </summary>
    private static readonly string[] _defaultLoginScopes = ["identify"];

    /// <summary>
    /// Default scopes requested for workspace broadcaster OAuth onboarding.
    /// </summary>
    private static readonly string[] _defaultBroadcasterScopes = ["identify", "guilds"];

    /// <summary>
    /// Default scopes requested when inviting the Discord bot to a guild.
    /// </summary>
    private static readonly string[] _defaultBotScopes = ["bot", "applications.commands"];

    /// <summary>
    /// Optional HTTP client factory for OAuth2 HTTP requests.
    /// </summary>
    private readonly IHttpClientFactory? _httpClientFactory;

    /// <summary>
    /// Optional explicit HTTP client used in offline tests.
    /// </summary>
    private readonly HttpClient? _explicitHttpClient;

    /// <summary>
    /// Configured Discord OAuth2 and REST endpoint overrides.
    /// </summary>
    private readonly DiscordOAuthEndpointOptions _endpoints;

    /// <summary>
    /// Time provider used to compute token expiration timestamps.
    /// </summary>
    private readonly TimeProvider _timeProvider;

    #endregion Private Fields

    #region Public Constructors

    /// <summary>
    /// Initializes a new instance of the <see cref="DiscordPlatformOAuthProvider"/> class for dependency injection.
    /// </summary>
    /// <param name="httpClientFactory">Optional HTTP client factory.</param>
    /// <param name="endpointOptions">Optional Discord endpoint overrides.</param>
    /// <param name="timeProvider">Optional time provider.</param>
    [ActivatorUtilitiesConstructor]
    public DiscordPlatformOAuthProvider(
        IHttpClientFactory? httpClientFactory = null,
        IOptions<DiscordOAuthEndpointOptions>? endpointOptions = null,
        TimeProvider? timeProvider = null)
    {
        this._httpClientFactory = httpClientFactory;
        this._endpoints = endpointOptions?.Value ?? new DiscordOAuthEndpointOptions();
        this._timeProvider = timeProvider ?? TimeProvider.System;
    }

    #endregion Public Constructors

    #region Internal Constructors

    /// <summary>
    /// Initializes a new instance of the <see cref="DiscordPlatformOAuthProvider"/> class with explicit test doubles.
    /// </summary>
    /// <param name="endpointOptions">Discord endpoint overrides.</param>
    /// <param name="httpClient">Optional explicit HTTP client.</param>
    /// <param name="timeProvider">Optional time provider.</param>
    internal DiscordPlatformOAuthProvider(
        DiscordOAuthEndpointOptions endpointOptions,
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
    /// Gets the default broadcaster scopes for plugin capability metadata.
    /// </summary>
    internal static IReadOnlyList<string> BroadcasterDefaultScopes => _defaultBroadcasterScopes;

    #endregion Internal Properties

    #region Public Properties

    /// <inheritdoc/>
    public string PlatformId => "discord";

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

        IReadOnlyCollection<string> effectiveScopes = scopes is { Count: > 0 } ? scopes : _defaultLoginScopes;
        using DiscordOAuthClient client = this.CreateOAuthClient(httpClient: null);

        return client.BuildAuthorizeUri(
            clientId: clientId,
            redirectUri: redirectUri,
            scopes: effectiveScopes,
            state: state,
            codeChallenge: codeChallenge,
            prompt: forceVerify ? "consent" : null);
    }

    /// <summary>
    /// Builds a Discord bot invite authorization <see cref="Uri"/> for guild-picker onboarding with a permissions bitmask
    /// and optional pre-selected <paramref name="guildId"/>.
    /// </summary>
    /// <param name="clientId">The Discord application client ID.</param>
    /// <param name="redirectUri">The registered OAuth2 callback redirect URI.</param>
    /// <param name="permissions">The bot permissions bitmask requested in the guild.</param>
    /// <param name="guildId">Optional guild snowflake ID to pre-select.</param>
    /// <param name="disableGuildSelect">When <see langword="true"/>, locks the guild selector to <paramref name="guildId"/>.</param>
    /// <param name="state">Optional CSRF protection state token.</param>
    /// <param name="scopes">Optional OAuth2 scopes; defaults to <see cref="DefaultBotScopes"/>.</param>
    /// <returns>The constructed bot invite authorization <see cref="Uri"/>.</returns>
    public Uri BuildBotInviteUri(
        string clientId,
        Uri redirectUri,
        DiscordPermissions permissions,
        string? guildId = null,
        bool disableGuildSelect = false,
        string? state = null,
        IReadOnlyCollection<string>? scopes = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(clientId);
        ArgumentNullException.ThrowIfNull(redirectUri);

        IReadOnlyCollection<string> effectiveScopes = scopes is { Count: > 0 } ? scopes : _defaultBotScopes;
        using DiscordOAuthClient client = this.CreateOAuthClient(httpClient: null);

        return client.BuildAuthorizeUri(
            clientId: clientId,
            redirectUri: redirectUri,
            scopes: effectiveScopes,
            state: state,
            permissions: permissions,
            guildId: guildId,
            disableGuildSelect: disableGuildSelect);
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

        if (string.IsNullOrWhiteSpace(clientSecret))
        {
            throw new ArgumentException("Discord OAuth2 code exchange requires a client secret.", nameof(clientSecret));
        }

        (HttpClient? httpClient, bool shouldDispose) = this.AcquireHttpClient();
        try
        {
            using DiscordOAuthClient client = this.CreateOAuthClient(httpClient);
            DiscordOAuthTokenResponse response = await client
                .ExchangeCodeAsync(clientId, clientSecret, code, redirectUri, codeVerifier, cancellationToken)
                .ConfigureAwait(false);

            if (string.IsNullOrWhiteSpace(response.AccessToken))
            {
                throw new InvalidOperationException(
                    $"Discord authorization code exchange failed: {response.ErrorDescription ?? response.Error ?? "empty access token"}");
            }

            DiscordApplicationAuthorization authorization = await client
                .GetCurrentAuthorizationAsync(response.AccessToken, cancellationToken)
                .ConfigureAwait(false);

            DateTimeOffset? expiresAtUtc = response.ExpiresInSeconds is > 0
                ? this._timeProvider.GetUtcNow().AddSeconds(response.ExpiresInSeconds.Value)
                : authorization.Expires;

            IReadOnlyList<string> scopes = !string.IsNullOrWhiteSpace(response.Scope)
                ? [.. response.Scope.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)]
                : authorization.Scopes ?? [];

            return new PlatformOAuthTokenResult(
                AccessToken: response.AccessToken,
                RefreshToken: response.RefreshToken,
                ExpiresAtUtc: expiresAtUtc,
                Scopes: scopes,
                TokenType: response.TokenType ?? "Bearer",
                IdToken: null,
                PlatformUserId: authorization.User?.Id,
                PlatformUsername: authorization.User?.Username,
                DisplayName: authorization.User?.GlobalName ?? authorization.User?.Username,
                Email: authorization.User?.Email);
        }
        finally
        {
            if (shouldDispose)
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

        if (string.IsNullOrWhiteSpace(clientSecret))
        {
            throw new ArgumentException("Discord OAuth2 token refresh requires a client secret.", nameof(clientSecret));
        }

        (HttpClient? httpClient, bool shouldDispose) = this.AcquireHttpClient();
        try
        {
            using DiscordOAuthClient client = this.CreateOAuthClient(httpClient);
            DiscordOAuthTokenResponse response = await client
                .RefreshTokenAsync(clientId, clientSecret, refreshToken, cancellationToken)
                .ConfigureAwait(false);

            if (string.IsNullOrWhiteSpace(response.AccessToken))
            {
                throw new InvalidOperationException(
                    $"Discord token refresh failed: {response.ErrorDescription ?? response.Error ?? "empty access token"}");
            }

            DateTimeOffset? expiresAtUtc = response.ExpiresInSeconds is > 0
                ? this._timeProvider.GetUtcNow().AddSeconds(response.ExpiresInSeconds.Value)
                : null;

            IReadOnlyList<string> scopes = !string.IsNullOrWhiteSpace(response.Scope)
                ? [.. response.Scope.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)]
                : [];

            return new PlatformOAuthTokenResult(
                AccessToken: response.AccessToken,
                RefreshToken: response.RefreshToken ?? refreshToken,
                ExpiresAtUtc: expiresAtUtc,
                Scopes: scopes,
                TokenType: response.TokenType ?? "Bearer");
        }
        finally
        {
            if (shouldDispose)
            {
                httpClient?.Dispose();
            }
        }
    }

    /// <inheritdoc/>
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Token validation translates any HTTP or serialization failure into an invalid validation result.")]
    public async ValueTask<PlatformTokenValidationResult> ValidateTokenAsync(
        string accessToken,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(accessToken);

        (HttpClient? httpClient, bool shouldDispose) = this.AcquireHttpClient();
        try
        {
            using DiscordOAuthClient client = this.CreateOAuthClient(httpClient);
            try
            {
                DiscordApplicationAuthorization authorization = await client
                    .GetCurrentAuthorizationAsync(accessToken, cancellationToken)
                    .ConfigureAwait(false);

                return new PlatformTokenValidationResult(
                    IsValid: true,
                    ClientId: authorization.Application?.Id,
                    PlatformUserId: authorization.User?.Id,
                    PlatformUsername: authorization.User?.Username,
                    Scopes: authorization.Scopes ?? [],
                    ExpiresAtUtc: authorization.Expires);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch
            {
                return new PlatformTokenValidationResult(IsValid: false);
            }
        }
        finally
        {
            if (shouldDispose)
            {
                httpClient?.Dispose();
            }
        }
    }

    /// <inheritdoc/>
    public ValueTask RevokeTokenAsync(
        string clientId,
        string token,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(clientId);
        ArgumentException.ThrowIfNullOrWhiteSpace(token);

        return this.RevokeTokenWithSecretAsync(clientId, clientSecret: null, token, cancellationToken);
    }

    /// <summary>
    /// Revokes an OAuth2 token using the application's <paramref name="clientId"/> and <paramref name="clientSecret"/>.
    /// </summary>
    /// <param name="clientId">The Discord application client ID.</param>
    /// <param name="clientSecret">The Discord application client secret.</param>
    /// <param name="token">The access or refresh token to revoke.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous operation.</returns>
    public async ValueTask RevokeTokenWithSecretAsync(
        string clientId,
        string? clientSecret,
        string token,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(clientId);
        ArgumentException.ThrowIfNullOrWhiteSpace(token);

        if (string.IsNullOrWhiteSpace(clientSecret))
        {
            return;
        }

        (HttpClient? httpClient, bool shouldDispose) = this.AcquireHttpClient();
        try
        {
            using DiscordOAuthClient client = this.CreateOAuthClient(httpClient);
            await client.RevokeTokenAsync(clientId, clientSecret, token, cancellationToken: cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            if (shouldDispose)
            {
                httpClient?.Dispose();
            }
        }
    }

    #endregion Public Methods

    #region Private Methods

    /// <summary>
    /// Creates a configured <see cref="DiscordOAuthClient"/> from configured endpoint options.
    /// </summary>
    private DiscordOAuthClient CreateOAuthClient(HttpClient? httpClient) => new(new DiscordOAuthClientOptions
    {
        ApiBaseUri = this._endpoints.ApiBaseUri,
        AuthorizeEndpoint = this._endpoints.AuthorizeEndpoint,
        TokenEndpoint = this._endpoints.TokenEndpoint,
        RevokeEndpoint = this._endpoints.RevokeEndpoint,
        HttpClient = httpClient,
    });

    /// <summary>
    /// Acquires an <see cref="HttpClient"/> from the explicit test client or <see cref="IHttpClientFactory"/>.
    /// </summary>
    private (HttpClient? Client, bool ShouldDispose) AcquireHttpClient() =>
        this._explicitHttpClient is not null
            ? (this._explicitHttpClient, false)
            : this._httpClientFactory is not null
                ? (this._httpClientFactory.CreateClient(HttpClientName), true)
                : (null, false);

    #endregion Private Methods
}
