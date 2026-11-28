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
using StreamActions.Abstractions.Platforms;
using StreamActions.Common.Limiters;
using StreamActions.Twitch.Api.Common;
using StreamActions.Twitch.OAuth;
using StreamActions.Twitch.UI.Abstractions;
using System.Collections.Concurrent;
using System.Collections.ObjectModel;

namespace StreamActions.Twitch.UI.Services;

/// <summary>
/// Default <see cref="ITwitchWorkspaceSessionProvider"/> resolving stored Twitch credentials, workspace channel metadata, and OAuth client configuration via <see cref="IPlatformSessionCredentialProvider"/>.
/// </summary>
public sealed class TwitchWorkspaceSessionProvider : ITwitchWorkspaceSessionProvider
{
    #region Public Constants

    /// <summary>
    /// Canonical lowercase platform identifier for Twitch.
    /// </summary>
    public const string TwitchPlatformId = "twitch";

    #endregion Public Constants

    #region Private Fields

    /// <summary>
    /// The platform session credential provider used to resolve Twitch credentials, channel metadata, and token refreshes.
    /// </summary>
    private readonly IPlatformSessionCredentialProvider _credentialProvider;

    /// <summary>
    /// The time provider passed to created <see cref="TwitchSession"/> instances.
    /// </summary>
    private readonly TimeProvider _timeProvider;

    /// <summary>
    /// Optional custom Helix API base URI override (primarily used in offline Kestrel tests).
    /// </summary>
    private readonly Uri? _customBaseUri;

    /// <summary>
    /// Optional custom <see cref="HttpMessageInvoker"/> override (primarily used in tests).
    /// </summary>
    private readonly HttpMessageInvoker? _customHttpClient;

    /// <summary>
    /// Shared per-credential rate limiters persisted across leased <see cref="TwitchSession"/> instances.
    /// </summary>
    private readonly ConcurrentDictionary<(Guid? WorkspaceId, TokenRole Role), TokenBucketRateLimiter> _rateLimiters = new();

    #endregion Private Fields

    #region Public Constructors

    /// <summary>
    /// Initializes a new instance of the <see cref="TwitchWorkspaceSessionProvider"/> class.
    /// </summary>
    /// <param name="credentialProvider">The platform session credential provider.</param>
    /// <param name="timeProvider">Optional <see cref="TimeProvider"/> override.</param>
    [ActivatorUtilitiesConstructor]
    public TwitchWorkspaceSessionProvider(
        IPlatformSessionCredentialProvider credentialProvider,
        TimeProvider? timeProvider = null)
        : this(credentialProvider, timeProvider, customBaseUri: null, customHttpClient: null)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="TwitchWorkspaceSessionProvider"/> class with optional HTTP transport overrides.
    /// </summary>
    /// <param name="credentialProvider">The platform session credential provider.</param>
    /// <param name="timeProvider">Optional <see cref="TimeProvider"/> override.</param>
    /// <param name="customBaseUri">Optional custom Twitch Helix base URI (must end with a trailing slash).</param>
    /// <param name="customHttpClient">Optional custom <see cref="HttpMessageInvoker"/> override.</param>
    public TwitchWorkspaceSessionProvider(
        IPlatformSessionCredentialProvider credentialProvider,
        TimeProvider? timeProvider,
        Uri? customBaseUri,
        HttpMessageInvoker? customHttpClient = null)
    {
        ArgumentNullException.ThrowIfNull(credentialProvider);

        this._credentialProvider = credentialProvider;
        this._timeProvider = timeProvider ?? TimeProvider.System;
        this._customBaseUri = customBaseUri;
        this._customHttpClient = customHttpClient;
    }

    #endregion Public Constructors

    #region Public Methods

    /// <inheritdoc />
    public async ValueTask<TwitchWorkspaceSessionLease?> GetSessionAsync(
        Guid workspaceId,
        CancellationToken cancellationToken = default)
    {
        if (workspaceId == Guid.Empty)
        {
            return null;
        }

        PlatformWorkspaceSessionCredentials? credentials = await this._credentialProvider
            .GetSessionCredentialsAsync(workspaceId, TwitchPlatformId, cancellationToken)
            .ConfigureAwait(false);
        if (credentials is null)
        {
            return null;
        }

        TwitchToken twitchToken = CreateTwitchToken(credentials.Payload, credentials.ResolvedRole);
        TokenBucketRateLimiter sharedRateLimiter = this._rateLimiters.GetOrAdd(
            (credentials.ScopeWorkspaceId, credentials.ResolvedRole),
            _ => new TokenBucketRateLimiter(800, TimeSpan.FromSeconds(60), this._timeProvider));

        Func<TwitchSession, CancellationToken, ValueTask<TwitchToken?>> refreshTokenCallback = async (_, ct) =>
        {
            PlatformTokenPayload? refreshed = await this._credentialProvider
                .RefreshTokenAsync(credentials.ScopeWorkspaceId, TwitchPlatformId, credentials.ResolvedRole, ct)
                .ConfigureAwait(false);

            return refreshed is null || string.IsNullOrWhiteSpace(refreshed.AccessToken)
                ? null
                : CreateTwitchToken(refreshed, credentials.ResolvedRole);
        };

        TwitchSession session = new()
        {
            CancellationToken = cancellationToken,
            CustomBaseUri = this._customBaseUri,
            CustomClientId = credentials.ClientId,
            CustomClientSecret = credentials.ClientSecret,
            CustomHttpClient = this._customHttpClient,
            RateLimiter = sharedRateLimiter,
            RefreshTokenCallback = refreshTokenCallback,
            TimeProvider = this._timeProvider,
            Token = twitchToken,
        };

        return new TwitchWorkspaceSessionLease(session, credentials.BroadcasterId, credentials.BroadcasterLogin, ownsSession: true);
    }

    #endregion Public Methods

    #region Private Methods

    /// <summary>
    /// Creates a <see cref="TwitchToken"/> from a stored <see cref="PlatformTokenPayload"/> and <see cref="TokenRole"/>.
    /// </summary>
    /// <param name="payload">The decrypted platform token payload.</param>
    /// <param name="resolvedRole">The resolved token role.</param>
    /// <returns>A configured <see cref="TwitchToken"/>.</returns>
    private static TwitchToken CreateTwitchToken(PlatformTokenPayload payload, TokenRole resolvedRole) => new()
    {
        OAuth = payload.AccessToken,
        Refresh = payload.RefreshToken,
        Expires = payload.ExpiresAtUtc?.UtcDateTime,
        Login = payload.PlatformUsername,
        UserId = payload.PlatformUserId,
        Scopes = MapScopes(payload.Scopes),
        Type = resolvedRole == TokenRole.App
            ? TwitchToken.TokenType.App
            : TwitchToken.TokenType.User,
    };

    /// <summary>
    /// Maps raw OAuth scope names to strongly-typed Twitch <see cref="Scope"/> instances.
    /// </summary>
    /// <param name="rawScopes">The optional list of OAuth scope strings.</param>
    /// <returns>A read-only list of resolved <see cref="Scope"/> objects, or <see langword="null"/> when <paramref name="rawScopes"/> is <see langword="null"/>.</returns>
    private static ReadOnlyCollection<Scope>? MapScopes(IReadOnlyList<string>? rawScopes)
    {
        if (rawScopes is null)
        {
            return null;
        }

        IReadOnlyDictionary<string, Scope> knownScopes = Scope.Scopes;
        List<Scope> mapped = [];
        foreach (string rawScope in rawScopes)
        {
            if (string.IsNullOrWhiteSpace(rawScope))
            {
                continue;
            }

            if (knownScopes.TryGetValue(rawScope.Trim(), out Scope? scope))
            {
                mapped.Add(scope);
            }
        }

        return mapped.AsReadOnly();
    }

    #endregion Private Methods
}
