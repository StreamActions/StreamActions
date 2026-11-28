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

using StreamActions.Abstractions.Platforms;
using StreamActions.Core.Auth;
using StreamActions.Core.Entities.Workspaces;
using StreamActions.Core.Workspaces;
using System.Collections.ObjectModel;
using System.Diagnostics.CodeAnalysis;

namespace StreamActions.Core.Platforms;

/// <summary>
/// Default <see cref="IPlatformSessionCredentialProvider"/> resolving workspace platform credentials, channel metadata, and OAuth client configuration.
/// </summary>
public sealed class PlatformSessionCredentialProvider : IPlatformSessionCredentialProvider
{
    /// <summary>
    /// Shared empty extra-settings dictionary returned when no platform extra settings exist.
    /// </summary>
    private static readonly IReadOnlyDictionary<string, string> _emptyExtraSettings =
        new ReadOnlyDictionary<string, string>(new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase));

    /// <summary>
    /// Store used to retrieve encrypted platform OAuth credentials.
    /// </summary>
    private readonly IPlatformCredentialStore _credentialStore;

    /// <summary>
    /// Resolver used to obtain OAuth application client IDs and secrets.
    /// </summary>
    private readonly IOAuthClientConfigResolver _oauthClientConfigResolver;

    /// <summary>
    /// Store used to resolve workspace platform metadata and channel identifiers.
    /// </summary>
    private readonly IWorkspaceStore _workspaceStore;

    /// <summary>
    /// Optional token lifecycle service used for proactive validation and forced token refresh.
    /// </summary>
    private readonly ITokenLifecycleService? _tokenLifecycleService;

    /// <summary>
    /// Initializes a new instance of the <see cref="PlatformSessionCredentialProvider"/> class.
    /// </summary>
    /// <param name="credentialStore">The encrypted platform credential store.</param>
    /// <param name="oauthClientConfigResolver">The OAuth application credential resolver.</param>
    /// <param name="workspaceStore">The workspace metadata store.</param>
    /// <param name="tokenLifecycleService">Optional <see cref="ITokenLifecycleService"/> used for token validation and refresh.</param>
    public PlatformSessionCredentialProvider(
        IPlatformCredentialStore credentialStore,
        IOAuthClientConfigResolver oauthClientConfigResolver,
        IWorkspaceStore workspaceStore,
        ITokenLifecycleService? tokenLifecycleService = null)
    {
        ArgumentNullException.ThrowIfNull(credentialStore);
        ArgumentNullException.ThrowIfNull(oauthClientConfigResolver);
        ArgumentNullException.ThrowIfNull(workspaceStore);

        this._credentialStore = credentialStore;
        this._oauthClientConfigResolver = oauthClientConfigResolver;
        this._workspaceStore = workspaceStore;
        this._tokenLifecycleService = tokenLifecycleService;
    }

    /// <inheritdoc />
    [SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase", Justification = "StreamActions normalizes platform identifiers to lowercase invariant.")]
    public async ValueTask<PlatformWorkspaceSessionCredentials?> GetSessionCredentialsAsync(
        Guid workspaceId,
        string platformId,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(platformId);

        if (workspaceId == Guid.Empty)
        {
            return null;
        }

        string normalizedPlatformId = platformId.Trim().ToLowerInvariant();
        (Guid? ScopeWorkspaceId, TokenRole ResolvedRole, PlatformTokenPayload Payload)? tokenEntry = await this
            .ResolveTokenPayloadAsync(workspaceId, normalizedPlatformId, cancellationToken)
            .ConfigureAwait(false);
        if (tokenEntry is null)
        {
            return null;
        }

        Guid? scopeWorkspaceId = tokenEntry.Value.ScopeWorkspaceId;
        TokenRole resolvedRole = tokenEntry.Value.ResolvedRole;
        PlatformTokenPayload payload = tokenEntry.Value.Payload;

        WorkspacePlatform? platform = await this._workspaceStore
            .GetPlatformAsync(workspaceId, normalizedPlatformId, cancellationToken)
            .ConfigureAwait(false);

        string broadcasterId = ResolveBroadcasterId(platform, resolvedRole, payload);
        string broadcasterLogin = ResolveBroadcasterLogin(platform, resolvedRole, payload);
        IReadOnlyDictionary<string, string> extraSettings = platform?.Metadata.ExtraSettings is { Count: > 0 } settings
            ? new ReadOnlyDictionary<string, string>(new Dictionary<string, string>(settings, StringComparer.OrdinalIgnoreCase))
            : _emptyExtraSettings;

        string flow = resolvedRole == TokenRole.Broadcaster ? "broadcaster" : "bot";
        ResolvedOAuthClientConfig? oauthConfig = await this._oauthClientConfigResolver
            .ResolveAsync(normalizedPlatformId, workspaceId, actor: null, flow: flow, cancellationToken: cancellationToken)
            .ConfigureAwait(false);

        string? clientId = !string.IsNullOrWhiteSpace(oauthConfig?.ClientId)
            ? oauthConfig.ClientId.Trim()
            : !string.IsNullOrWhiteSpace(payload.ClientId)
                ? payload.ClientId.Trim()
                : null;

        string? clientSecret = !string.IsNullOrWhiteSpace(oauthConfig?.ClientSecret)
            ? oauthConfig.ClientSecret
            : null;

        return new PlatformWorkspaceSessionCredentials(
            BroadcasterId: broadcasterId,
            BroadcasterLogin: broadcasterLogin,
            ExtraSettings: extraSettings,
            ScopeWorkspaceId: scopeWorkspaceId,
            ResolvedRole: resolvedRole,
            Payload: payload,
            ClientId: clientId,
            ClientSecret: clientSecret);
    }

    /// <inheritdoc />
    [SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase", Justification = "StreamActions normalizes platform identifiers to lowercase invariant.")]
    public async ValueTask<PlatformTokenPayload?> RefreshTokenAsync(
        Guid? scopeWorkspaceId,
        string platformId,
        TokenRole role,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(platformId);

        if (this._tokenLifecycleService is null)
        {
            return null;
        }

        string normalizedPlatformId = platformId.Trim().ToLowerInvariant();
        TokenLifecycleResult refreshed = await this._tokenLifecycleService
            .EnsureValidTokenAsync(scopeWorkspaceId, normalizedPlatformId, role, forceRefresh: true, cancellationToken)
            .ConfigureAwait(false);

        return !refreshed.IsUsable || refreshed.Payload is null || string.IsNullOrWhiteSpace(refreshed.Payload.AccessToken)
            ? null
            : refreshed.Payload;
    }

    /// <summary>
    /// Attempts to resolve an active token payload for the workspace and platform, preferring broadcaster credentials and falling back to bot or app credentials.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="normalizedPlatformId">The normalized lowercase platform identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The resolved scope workspace ID, <see cref="TokenRole"/>, and <see cref="PlatformTokenPayload"/>, or <see langword="null"/> if none is active.</returns>
    private async ValueTask<(Guid? ScopeWorkspaceId, TokenRole ResolvedRole, PlatformTokenPayload Payload)?> ResolveTokenPayloadAsync(
        Guid workspaceId,
        string normalizedPlatformId,
        CancellationToken cancellationToken)
    {
        (Guid? ScopeWorkspaceId, TokenRole Role)[] candidates =
        [
            (workspaceId, TokenRole.Broadcaster),
            (workspaceId, TokenRole.BotChat),
            (null, TokenRole.BotChat),
            (workspaceId, TokenRole.App),
            (null, TokenRole.App),
        ];

        foreach ((Guid? scopeWorkspaceId, TokenRole role) in candidates)
        {
            if (this._tokenLifecycleService is not null)
            {
                TokenLifecycleResult result = await this._tokenLifecycleService
                    .EnsureValidTokenAsync(scopeWorkspaceId, normalizedPlatformId, role, forceRefresh: false, cancellationToken)
                    .ConfigureAwait(false);

                if (result.IsUsable
                    && result.Payload is not null
                    && !string.IsNullOrWhiteSpace(result.Payload.AccessToken))
                {
                    return (scopeWorkspaceId, role, result.Payload);
                }
            }
            else
            {
                (bool found, CredentialStatus status, PlatformTokenPayload? payload) = await this._credentialStore
                    .TryGetTokenAsync(scopeWorkspaceId, normalizedPlatformId, role, cancellationToken)
                    .ConfigureAwait(false);

                if (found
                    && status == CredentialStatus.Active
                    && payload is not null
                    && !string.IsNullOrWhiteSpace(payload.AccessToken))
                {
                    return (scopeWorkspaceId, role, payload);
                }
            }
        }

        return null;
    }

    /// <summary>
    /// Resolves the workspace broadcaster user ID from <paramref name="platform"/> metadata or the broadcaster token payload.
    /// </summary>
    /// <param name="platform">The optional workspace platform attachment.</param>
    /// <param name="resolvedRole">The resolved token role.</param>
    /// <param name="payload">The decrypted token payload.</param>
    /// <returns>The resolved broadcaster ID, or empty string if unavailable.</returns>
    private static string ResolveBroadcasterId(
        WorkspacePlatform? platform,
        TokenRole resolvedRole,
        PlatformTokenPayload payload) => !string.IsNullOrWhiteSpace(platform?.PlatformChannelId)
            ? platform.PlatformChannelId.Trim()
            : resolvedRole == TokenRole.Broadcaster && !string.IsNullOrWhiteSpace(payload.PlatformUserId)
            ? payload.PlatformUserId.Trim()
            : string.Empty;

    /// <summary>
    /// Resolves the workspace broadcaster login name from <paramref name="platform"/> metadata or the broadcaster token payload.
    /// </summary>
    /// <param name="platform">The optional workspace platform attachment.</param>
    /// <param name="resolvedRole">The resolved token role.</param>
    /// <param name="payload">The decrypted token payload.</param>
    /// <returns>The resolved broadcaster login name, or empty string if unavailable.</returns>
    private static string ResolveBroadcasterLogin(
        WorkspacePlatform? platform,
        TokenRole resolvedRole,
        PlatformTokenPayload payload) => platform?.Metadata.ExtraSettings.TryGetValue("broadcaster_login", out string? extraLogin) == true
            && !string.IsNullOrWhiteSpace(extraLogin)
            ? extraLogin.Trim()
            : resolvedRole == TokenRole.Broadcaster && !string.IsNullOrWhiteSpace(payload.PlatformUsername)
            ? payload.PlatformUsername.Trim()
            : string.Empty;
}
