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
using StreamActions.Abstractions.Permissions;
using StreamActions.Abstractions.Platforms;
using StreamActions.Discord.Interactions;
using StreamActions.Discord.RateLimiting;
using StreamActions.Discord.Rest;
using StreamActions.Discord.UI.Abstractions;
using StreamActions.Discord.UI.Plugins;

namespace StreamActions.Discord.UI.Services;

/// <summary>
/// Default <see cref="IDiscordWorkspaceSessionProvider"/> resolving Discord bot credentials (shared root bot or
/// workspace <c>feature.custom_bot_account</c> override) and configuring isolated per-workspace REST rate-limit buckets.
/// </summary>
public sealed class DiscordWorkspaceSessionProvider : IDiscordWorkspaceSessionProvider
{
    #region Public Constants

    /// <summary>
    /// Canonical lowercase platform identifier for Discord.
    /// </summary>
    public const string DiscordPlatformId = "discord";

    /// <summary>
    /// Named HTTP client identifier used with <see cref="IHttpClientFactory"/>.
    /// </summary>
    public const string HttpClientName = "DiscordApi";

    #endregion Public Constants

    #region Private Fields

    /// <summary>
    /// Platform session credential provider resolving bot tokens and guild metadata.
    /// </summary>
    private readonly IPlatformSessionCredentialProvider _credentialProvider;

    /// <summary>
    /// Permission service resolving Tier 1 <see cref="WorkspaceResourceQuotas"/>.
    /// </summary>
    private readonly IPermissionService? _permissionService;

    /// <summary>
    /// Shared <see cref="DiscordRateLimiter"/> coordinating global bot and per-workspace REST buckets.
    /// </summary>
    private readonly DiscordRateLimiter _rateLimiter;

    /// <summary>
    /// Endpoint options supplying REST base URI overrides for tests.
    /// </summary>
    private readonly DiscordOAuthEndpointOptions _endpoints;

    /// <summary>
    /// Optional HTTP client factory for outbound Discord REST calls.
    /// </summary>
    private readonly IHttpClientFactory? _httpClientFactory;

    /// <summary>
    /// Optional explicit <see cref="HttpClient"/> used in offline tests.
    /// </summary>
    private readonly HttpClient? _explicitHttpClient;

    /// <summary>
    /// Time provider passed to rate limiters and REST clients.
    /// </summary>
    private readonly TimeProvider _timeProvider;

    #endregion Private Fields

    #region Public Constructors

    /// <summary>
    /// Initializes a new instance of the <see cref="DiscordWorkspaceSessionProvider"/> class for dependency injection.
    /// </summary>
    /// <param name="credentialProvider">The platform session credential provider.</param>
    /// <param name="rateLimiter">The shared Discord rate limiter.</param>
    /// <param name="permissionService">Optional permission service for resolving workspace REST quotas.</param>
    /// <param name="endpointOptions">Optional endpoint overrides.</param>
    /// <param name="httpClientFactory">Optional HTTP client factory.</param>
    /// <param name="timeProvider">Optional time provider.</param>
    [ActivatorUtilitiesConstructor]
    public DiscordWorkspaceSessionProvider(
        IPlatformSessionCredentialProvider credentialProvider,
        DiscordRateLimiter rateLimiter,
        IPermissionService? permissionService = null,
        IOptions<DiscordOAuthEndpointOptions>? endpointOptions = null,
        IHttpClientFactory? httpClientFactory = null,
        TimeProvider? timeProvider = null)
        : this(
            credentialProvider,
            rateLimiter,
            permissionService,
            endpointOptions?.Value ?? new DiscordOAuthEndpointOptions(),
            httpClientFactory,
            explicitHttpClient: null,
            timeProvider)
    {
    }

    #endregion Public Constructors

    #region Internal Constructors

    /// <summary>
    /// Initializes a new instance of the <see cref="DiscordWorkspaceSessionProvider"/> class with explicit test doubles.
    /// </summary>
    /// <param name="credentialProvider">The platform session credential provider.</param>
    /// <param name="rateLimiter">The shared Discord rate limiter.</param>
    /// <param name="permissionService">Optional permission service for resolving workspace REST quotas.</param>
    /// <param name="endpointOptions">Optional endpoint overrides.</param>
    /// <param name="httpClientFactory">Optional HTTP client factory.</param>
    /// <param name="explicitHttpClient">Optional explicit HTTP client override.</param>
    /// <param name="timeProvider">Optional time provider.</param>
    internal DiscordWorkspaceSessionProvider(
        IPlatformSessionCredentialProvider credentialProvider,
        DiscordRateLimiter rateLimiter,
        IPermissionService? permissionService = null,
        DiscordOAuthEndpointOptions? endpointOptions = null,
        IHttpClientFactory? httpClientFactory = null,
        HttpClient? explicitHttpClient = null,
        TimeProvider? timeProvider = null)
    {
        ArgumentNullException.ThrowIfNull(credentialProvider);
        ArgumentNullException.ThrowIfNull(rateLimiter);

        this._credentialProvider = credentialProvider;
        this._rateLimiter = rateLimiter;
        this._permissionService = permissionService;
        this._endpoints = endpointOptions ?? new DiscordOAuthEndpointOptions();
        this._httpClientFactory = httpClientFactory;
        this._explicitHttpClient = explicitHttpClient;
        this._timeProvider = timeProvider ?? TimeProvider.System;
    }

    #endregion Internal Constructors

    #region Public Methods

    /// <inheritdoc/>
    public async ValueTask<DiscordWorkspaceSessionLease?> GetSessionAsync(
        Guid workspaceId,
        CancellationToken cancellationToken = default)
    {
        if (workspaceId == Guid.Empty)
        {
            return null;
        }

        PlatformWorkspaceSessionCredentials? credentials = await this._credentialProvider
            .GetSessionCredentialsAsync(workspaceId, DiscordPlatformId, cancellationToken)
            .ConfigureAwait(false);

        if (credentials is null || string.IsNullOrWhiteSpace(credentials.Payload.AccessToken))
        {
            return null;
        }

        WorkspaceResourceQuotas quotas = this._permissionService is not null
            ? await this._permissionService
                .GetEffectiveResourceQuotasAsync(workspaceId, cancellationToken)
                .ConfigureAwait(false)
            : WorkspaceResourceQuotas.DefaultBaseline;

        string workspaceKey = workspaceId.ToString("D");
        this._rateLimiter.ConfigureWorkspaceLimit(
            workspaceKey,
            quotas.EffectiveMaxDiscordRestRequestsPerMinute,
            TimeSpan.FromMinutes(1));

        string guildId = ResolveGuildId(credentials);
        string? applicationId = ResolveApplicationId(credentials);
        HttpClient? httpClient = this._explicitHttpClient ?? this._httpClientFactory?.CreateClient(HttpClientName);

        DiscordRestClient restClient = new(new DiscordRestClientOptions
        {
            AuthType = DiscordAuthTypes.Bot,
            Token = credentials.Payload.AccessToken,
            BaseUri = this._endpoints.ApiBaseUri,
            HttpClient = httpClient,
            RateLimiter = this._rateLimiter,
            TimeProvider = this._timeProvider,
        });

        DiscordInteractionsClient interactionsClient = new(restClient);

        return new DiscordWorkspaceSessionLease(
            workspaceId: workspaceId,
            guildId: guildId,
            applicationId: applicationId,
            botToken: credentials.Payload.AccessToken,
            scopeWorkspaceId: credentials.ScopeWorkspaceId,
            resolvedRole: credentials.ResolvedRole,
            restClient: restClient,
            interactionsClient: interactionsClient,
            rateLimiter: this._rateLimiter,
            extraSettings: credentials.ExtraSettings,
            ownsRestClient: true);
    }

    #endregion Public Methods

    #region Private Methods

    /// <summary>
    /// Resolves the workspace's bound guild snowflake ID from credential metadata.
    /// </summary>
    /// <param name="credentials">The resolved session credentials.</param>
    /// <returns>The guild snowflake ID, or empty string if not yet bound.</returns>
    private static string ResolveGuildId(PlatformWorkspaceSessionCredentials credentials) => !string.IsNullOrWhiteSpace(credentials.BroadcasterId)
            ? credentials.BroadcasterId.Trim()
            : credentials.ExtraSettings.TryGetValue("guild_id", out string? extraGuildId)
            && !string.IsNullOrWhiteSpace(extraGuildId)
            ? extraGuildId.Trim()
            : string.Empty;

    /// <summary>
    /// Resolves the Discord application snowflake ID from client configuration, token metadata, or extra settings.
    /// </summary>
    /// <param name="credentials">The resolved session credentials.</param>
    /// <returns>The application snowflake ID, or <see langword="null"/> if unavailable.</returns>
    private static string? ResolveApplicationId(PlatformWorkspaceSessionCredentials credentials) =>
        !string.IsNullOrWhiteSpace(credentials.ClientId)
            ? credentials.ClientId.Trim()
            : !string.IsNullOrWhiteSpace(credentials.Payload.ClientId)
            ? credentials.Payload.ClientId.Trim()
            : credentials.ExtraSettings.TryGetValue("application_id", out string? extraAppId)
            && !string.IsNullOrWhiteSpace(extraAppId)
            ? extraAppId.Trim()
            : DiscordSnowflake.IsValid(credentials.Payload.PlatformUserId) ? credentials.Payload.PlatformUserId!.Trim() : null;

    #endregion Private Methods
}
