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
using StreamActions.Common.Limiters;
using StreamActions.YouTube.Api.Common;
using StreamActions.YouTube.OAuth;
using StreamActions.YouTube.UI.Abstractions;
using StreamActions.YouTube.UI.Plugins;
using System.Collections.Concurrent;

namespace StreamActions.YouTube.UI.Services;

/// <summary>
/// Default <see cref="IYouTubeWorkspaceSessionProvider"/> resolving workspace-scoped YouTube credentials,
/// per-credential OAuth client isolation, refresh callbacks, and <see cref="IYouTubeQuotaBudgetService"/> accounting.
/// </summary>
public sealed class YouTubeWorkspaceSessionProvider : IYouTubeWorkspaceSessionProvider
{
    #region Public Constants

    /// <summary>
    /// Canonical lowercase platform identifier for YouTube.
    /// </summary>
    public const string YouTubePlatformId = "youtube";

    #endregion Public Constants

    #region Private Fields

    /// <summary>
    /// Platform session credential provider resolving OAuth tokens, client credentials, and channel metadata.
    /// </summary>
    private readonly IPlatformSessionCredentialProvider _credentialProvider;

    /// <summary>
    /// Daily YouTube API quota budget service wired into <see cref="YouTubeSession.OnQuotaConsumed"/>.
    /// </summary>
    private readonly IYouTubeQuotaBudgetService _quotaBudgetService;

    /// <summary>
    /// Time provider passed to created <see cref="YouTubeSession"/> instances.
    /// </summary>
    private readonly TimeProvider _timeProvider;

    /// <summary>
    /// Optional custom YouTube Data API v3 REST base URI override.
    /// </summary>
    private readonly Uri? _customBaseUri;

    /// <summary>
    /// Optional custom Google OAuth/OIDC base URI override.
    /// </summary>
    private readonly Uri? _customOAuthBaseUri;

    /// <summary>
    /// Optional custom YouTube Live Chat gRPC endpoint override.
    /// </summary>
    private readonly Uri? _customGrpcEndpoint;

    /// <summary>
    /// Optional custom <see cref="HttpMessageInvoker"/> override (primarily used in tests).
    /// </summary>
    private readonly HttpMessageInvoker? _customHttpClient;

    /// <summary>
    /// Shared per-credential rate limiters persisted across leased <see cref="YouTubeSession"/> instances.
    /// </summary>
    private readonly ConcurrentDictionary<(Guid? WorkspaceId, TokenRole Role), TokenBucketRateLimiter> _rateLimiters = new();

    #endregion Private Fields

    #region Public Constructors

    /// <summary>
    /// Initializes a new instance of the <see cref="YouTubeWorkspaceSessionProvider"/> class for dependency injection.
    /// </summary>
    /// <param name="credentialProvider">The platform session credential provider.</param>
    /// <param name="quotaBudgetService">The daily YouTube quota budget accounting service.</param>
    /// <param name="endpointOptions">Optional YouTube/Google endpoint overrides.</param>
    /// <param name="timeProvider">Optional <see cref="TimeProvider"/> override.</param>
    [ActivatorUtilitiesConstructor]
    public YouTubeWorkspaceSessionProvider(
        IPlatformSessionCredentialProvider credentialProvider,
        IYouTubeQuotaBudgetService quotaBudgetService,
        IOptions<YouTubeOAuthEndpointOptions>? endpointOptions = null,
        TimeProvider? timeProvider = null)
        : this(
            credentialProvider,
            quotaBudgetService,
            timeProvider,
            endpointOptions?.Value.CustomApiBaseUri,
            endpointOptions?.Value.CustomOAuthBaseUri,
            customGrpcEndpoint: null,
            customHttpClient: null)
    {
    }

    #endregion Public Constructors

    #region Internal Constructors

    /// <summary>
    /// Initializes a new instance of the <see cref="YouTubeWorkspaceSessionProvider"/> class with optional HTTP/gRPC transport overrides.
    /// </summary>
    /// <param name="credentialProvider">The platform session credential provider.</param>
    /// <param name="quotaBudgetService">The daily YouTube quota budget accounting service.</param>
    /// <param name="timeProvider">Optional <see cref="TimeProvider"/> override.</param>
    /// <param name="customBaseUri">Optional custom YouTube Data API v3 base URI.</param>
    /// <param name="customOAuthBaseUri">Optional custom Google OAuth base URI.</param>
    /// <param name="customGrpcEndpoint">Optional custom YouTube gRPC live chat endpoint.</param>
    /// <param name="customHttpClient">Optional custom <see cref="HttpMessageInvoker"/> override.</param>
    internal YouTubeWorkspaceSessionProvider(
        IPlatformSessionCredentialProvider credentialProvider,
        IYouTubeQuotaBudgetService quotaBudgetService,
        TimeProvider? timeProvider = null,
        Uri? customBaseUri = null,
        Uri? customOAuthBaseUri = null,
        Uri? customGrpcEndpoint = null,
        HttpMessageInvoker? customHttpClient = null)
    {
        ArgumentNullException.ThrowIfNull(credentialProvider);
        ArgumentNullException.ThrowIfNull(quotaBudgetService);

        this._credentialProvider = credentialProvider;
        this._quotaBudgetService = quotaBudgetService;
        this._timeProvider = timeProvider ?? TimeProvider.System;
        this._customBaseUri = customBaseUri;
        this._customOAuthBaseUri = customOAuthBaseUri;
        this._customGrpcEndpoint = customGrpcEndpoint;
        this._customHttpClient = customHttpClient;
    }

    #endregion Internal Constructors

    #region Public Methods

    /// <inheritdoc/>
    public async ValueTask<YouTubeWorkspaceSessionLease?> GetSessionAsync(
        Guid workspaceId,
        CancellationToken cancellationToken = default)
    {
        if (workspaceId == Guid.Empty)
        {
            return null;
        }

        PlatformWorkspaceSessionCredentials? credentials = await this._credentialProvider
            .GetSessionCredentialsAsync(workspaceId, YouTubePlatformId, cancellationToken)
            .ConfigureAwait(false);
        if (credentials is null)
        {
            return null;
        }

        string channelId = ResolveChannelId(credentials);
        string channelHandle = ResolveChannelHandle(credentials);
        string? effectiveClientId = !string.IsNullOrWhiteSpace(credentials.ClientId)
            ? credentials.ClientId.Trim()
            : !string.IsNullOrWhiteSpace(credentials.Payload.ClientId)
                ? credentials.Payload.ClientId.Trim()
                : null;

        YouTubeToken youTubeToken = CreateYouTubeToken(credentials.Payload, channelId);
        TokenBucketRateLimiter sharedRateLimiter = this._rateLimiters.GetOrAdd(
            (credentials.ScopeWorkspaceId, credentials.ResolvedRole),
            _ => new TokenBucketRateLimiter(600, TimeSpan.FromMinutes(1), this._timeProvider));

        Func<YouTubeSession, CancellationToken, ValueTask<YouTubeToken?>> refreshTokenCallback = async (_, ct) =>
        {
            PlatformTokenPayload? refreshed = await this._credentialProvider
                .RefreshTokenAsync(credentials.ScopeWorkspaceId, YouTubePlatformId, credentials.ResolvedRole, ct)
                .ConfigureAwait(false);

            return refreshed is null || string.IsNullOrWhiteSpace(refreshed.AccessToken)
                ? null
                : CreateYouTubeToken(refreshed, channelId);
        };

        YouTubeSession session = new()
        {
            CancellationToken = cancellationToken,
            CustomBaseUri = this._customBaseUri,
            CustomOAuthBaseUri = this._customOAuthBaseUri,
            CustomGrpcEndpoint = this._customGrpcEndpoint,
            CustomClientId = effectiveClientId,
            CustomClientSecret = credentials.ClientSecret,
            CustomHttpClient = this._customHttpClient,
            OnQuotaConsumed = (operation, cost) => this._quotaBudgetService.RecordConsumption(effectiveClientId, operation, cost),
            RateLimiter = sharedRateLimiter,
            RefreshTokenCallback = refreshTokenCallback,
            TimeProvider = this._timeProvider,
            Token = youTubeToken,
        };

        return new YouTubeWorkspaceSessionLease(session, channelId, channelHandle, effectiveClientId, ownsSession: true);
    }

    #endregion Public Methods

    #region Private Methods

    /// <summary>
    /// Resolves the workspace's YouTube channel identifier from credentials metadata or token payload.
    /// </summary>
    /// <param name="credentials">The resolved workspace credentials.</param>
    /// <returns>The YouTube channel identifier, or empty string if unavailable.</returns>
    private static string ResolveChannelId(PlatformWorkspaceSessionCredentials credentials) =>
        !string.IsNullOrWhiteSpace(credentials.BroadcasterId)
            ? credentials.BroadcasterId.Trim()
            : credentials.ExtraSettings.TryGetValue("channelId", out string? extraChannelId) && !string.IsNullOrWhiteSpace(extraChannelId)
                ? extraChannelId.Trim()
                : credentials.Payload.PlatformUserId?.Trim() ?? string.Empty;

    /// <summary>
    /// Resolves the workspace's YouTube channel handle or display name from credentials metadata or token payload.
    /// </summary>
    /// <param name="credentials">The resolved workspace credentials.</param>
    /// <returns>The channel handle or login name.</returns>
    private static string ResolveChannelHandle(PlatformWorkspaceSessionCredentials credentials) =>
        !string.IsNullOrWhiteSpace(credentials.BroadcasterLogin)
            ? credentials.BroadcasterLogin.Trim()
            : credentials.Payload.PlatformUsername?.Trim() ?? string.Empty;

    /// <summary>
    /// Creates a <see cref="YouTubeToken"/> from a stored <see cref="PlatformTokenPayload"/>.
    /// </summary>
    /// <param name="payload">The decrypted platform token payload.</param>
    /// <param name="channelId">The resolved YouTube channel identifier.</param>
    /// <returns>A configured <see cref="YouTubeToken"/>.</returns>
    private static YouTubeToken CreateYouTubeToken(PlatformTokenPayload payload, string channelId) => new()
    {
        AccessToken = payload.AccessToken,
        RefreshToken = payload.RefreshToken,
        Expires = payload.ExpiresAtUtc?.UtcDateTime,
        ChannelId = string.IsNullOrWhiteSpace(channelId) ? payload.PlatformUserId : channelId,
        Scopes = MapScopes(payload.Scopes),
        TokenType = string.IsNullOrWhiteSpace(payload.TokenType) ? "Bearer" : payload.TokenType,
    };

    /// <summary>
    /// Maps raw OAuth scope names to strongly-typed <see cref="YouTubeScope"/> instances.
    /// </summary>
    /// <param name="rawScopes">The optional list of OAuth scope strings.</param>
    /// <returns>A read-only list of resolved <see cref="YouTubeScope"/> objects, or <see langword="null"/> when <paramref name="rawScopes"/> is <see langword="null"/>.</returns>
    private static List<YouTubeScope>? MapScopes(IReadOnlyList<string>? rawScopes)
    {
        if (rawScopes is null)
        {
            return null;
        }

        IReadOnlyDictionary<string, YouTubeScope> knownScopes = YouTubeScope.Scopes;
        List<YouTubeScope> mapped = [];
        foreach (string rawScope in rawScopes)
        {
            if (string.IsNullOrWhiteSpace(rawScope))
            {
                continue;
            }

            string trimmed = rawScope.Trim();
            if (knownScopes.TryGetValue(trimmed, out YouTubeScope? known))
            {
                mapped.Add(known);
            }
        }

        return mapped;
    }

    #endregion Private Methods
}
