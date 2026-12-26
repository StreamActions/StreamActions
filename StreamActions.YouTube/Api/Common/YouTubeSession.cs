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

using StreamActions.Common.Limiters;
using StreamActions.YouTube.Exceptions;
using StreamActions.YouTube.OAuth;

namespace StreamActions.YouTube.Api.Common;

/// <summary>
/// Contains authentication, transport, rate-limiting, and quota callback settings for a YouTube API session.
/// </summary>
public sealed record YouTubeSession : IDisposable
{
    #region Public Fields

    /// <summary>
    /// A default <see cref="YouTubeSession"/> with an empty token, for unauthenticated or OAuth exchange requests.
    /// </summary>
    public static readonly YouTubeSession Empty = new() { Token = YouTubeToken.Empty };

    #endregion Public Fields

    #region Internal Fields

    /// <summary>
    /// Synchronization primitive used by <see cref="YouTubeApi.PerformHttpRequest"/> to serialize concurrent OAuth token refreshes.
    /// </summary>
    internal SemaphoreSlim _refreshLock = new(1, 1);

    #endregion Internal Fields

    #region Public Properties

    /// <summary>
    /// Optional YouTube Data API v3 key used when no OAuth user token is present on public read endpoints.
    /// </summary>
    public string? ApiKey { get; init; }

    /// <summary>
    /// Optional <see cref="System.Threading.CancellationToken"/> applied to rate-limit waits, HTTP requests, gRPC streams, and refresh operations.
    /// </summary>
    public CancellationToken CancellationToken { get; init; }

    /// <summary>
    /// Optional custom base URI for YouTube REST API requests, overriding the default base address configured on <see cref="YouTubeApi"/>.
    /// </summary>
    public Uri? CustomBaseUri { get; init; }

    /// <summary>
    /// Optional custom Google OAuth 2.0 client ID for this session, overriding <see cref="YouTubeApi.ClientId"/>.
    /// </summary>
    public string? CustomClientId { get; init; }

    /// <summary>
    /// Optional custom Google OAuth 2.0 client secret for this session, overriding <see cref="YouTubeApi.ClientSecret"/>.
    /// </summary>
    public string? CustomClientSecret { get; init; }

    /// <summary>
    /// Optional custom gRPC endpoint URI for live chat streaming, overriding <c>https://youtube.googleapis.com:443</c>.
    /// </summary>
    public Uri? CustomGrpcEndpoint { get; init; }

    /// <summary>
    /// Optional custom <see cref="HttpMessageInvoker"/> for this session, overriding the default pooled <see cref="HttpClient"/>.
    /// </summary>
    public HttpMessageInvoker? CustomHttpClient { get; init; }

    /// <summary>
    /// Optional custom base URI for Google OAuth 2.0 and OIDC endpoints (<c>/authorize</c>, <c>/token</c>, <c>/revoke</c>, <c>/tokeninfo</c>, and <c>/userinfo</c>).
    /// </summary>
    public Uri? CustomOAuthBaseUri { get; init; }

    /// <summary>
    /// Optional callback invoked whenever an API call consumes YouTube quota units, receiving the operation name and unit cost.
    /// </summary>
    public Action<string, int>? OnQuotaConsumed { get; init; }

    /// <summary>
    /// Rate limiter for YouTube API requests on this session.
    /// </summary>
    public TokenBucketRateLimiter RateLimiter
    {
        get => field ??= new TokenBucketRateLimiter(600, TimeSpan.FromMinutes(1), this.TimeProvider);
        init;
    }

    /// <summary>
    /// Optional callback invoked when a <c>401 Unauthorized</c> response triggers a token refresh, overriding the standalone OAuth refresh flow.
    /// </summary>
    public Func<YouTubeSession, CancellationToken, ValueTask<YouTubeToken?>>? RefreshTokenCallback { get; init; }

    /// <summary>
    /// The <see cref="System.TimeProvider"/> used for token expiration checks, rate limiting, and fallback polling delays.
    /// </summary>
    public TimeProvider TimeProvider
    {
        get => field ?? TimeProvider.System;
        init;
    }

    /// <summary>
    /// The OAuth token data for this session.
    /// </summary>
    /// <exception cref="ArgumentNullException">Attempt to set to <see langword="null"/>.</exception>
    public YouTubeToken? Token
    {
        get;
        internal set => field = value ?? throw new ArgumentNullException(nameof(value));
    }

    #endregion Public Properties

    #region Public Methods

    /// <inheritdoc/>
    public void Dispose() => this._refreshLock.Dispose();

    /// <summary>
    /// Validates that either an API key or a valid OAuth user token is present on this session.
    /// </summary>
    /// <param name="scopes">Optional scopes to check when authenticating with a user token whose <see cref="YouTubeToken.Scopes"/> are populated.</param>
    /// <exception cref="InvalidOperationException">Neither <see cref="ApiKey"/> nor a valid <see cref="Token"/> with <see cref="YouTubeToken.AccessToken"/> is configured.</exception>
    /// <exception cref="YouTubeScopeMissingException">A user token is used, <see cref="YouTubeToken.Scopes"/> is non-null, and none of <paramref name="scopes"/> are present.</exception>
    public void RequireApiKeyOrUserToken(params YouTubeScope?[]? scopes)
    {
        bool hasToken = this.Token is not null && !string.IsNullOrWhiteSpace(this.Token.AccessToken);
        bool hasApiKey = !string.IsNullOrWhiteSpace(this.ApiKey);

        if (!hasToken && !hasApiKey)
        {
            throw new InvalidOperationException("Either a valid OAuth access token or an API key is required.");
        }

        if (hasToken && scopes is { Length: > 0 })
        {
            (YouTubeScope?[] Found, YouTubeScope?[] Missing) = this.Token!.CheckScopes(scopes);
            if (Found.Length == 0)
            {
                throw new YouTubeScopeMissingException(Missing);
            }
        }
    }

    /// <summary>
    /// Validates that a user OAuth token is present and contains at least one of the specified scopes.
    /// </summary>
    /// <param name="scopes">The scopes to check for.</param>
    /// <exception cref="InvalidOperationException"><see cref="Token"/> is <see langword="null"/>, or <see cref="YouTubeToken.AccessToken"/> is <see langword="null"/> or whitespace.</exception>
    /// <exception cref="YouTubeScopeMissingException"><see cref="YouTubeToken.Scopes"/> is non-null and does not contain any of <paramref name="scopes"/>.</exception>
    /// <remarks>
    /// <para>
    /// If <see cref="YouTubeToken.Scopes"/> is <see langword="null"/>, scope validation is skipped.
    /// </para>
    /// </remarks>
    public void RequireUserToken(params YouTubeScope?[]? scopes)
    {
        if (this.Token is null)
        {
            throw new InvalidOperationException(nameof(this.Token) + " is null.");
        }

        if (string.IsNullOrWhiteSpace(this.Token.AccessToken))
        {
            throw new InvalidOperationException(nameof(this.Token.AccessToken) + " is null, empty, or whitespace.");
        }

        if (scopes is { Length: > 0 })
        {
            (YouTubeScope?[] Found, YouTubeScope?[] Missing) = this.Token.CheckScopes(scopes);
            if (Found.Length == 0)
            {
                throw new YouTubeScopeMissingException(Missing);
            }
        }
    }

    #endregion Public Methods
}
