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

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Primitives;
using StreamActions.Abstractions.Events;
using StreamActions.Abstractions.Platforms;
using StreamActions.Twitch.EventSub.Common;
using StreamActions.Web.Abstractions;
using System.Text;
using TwitchEventSubClient = StreamActions.Twitch.EventSub.EventSub;

namespace StreamActions.Twitch.UI.EventSub;

/// <summary>
/// Maps the Twitch EventSub webhook receiver endpoint (<c>POST /api/webhooks/twitch/eventsub/{workspaceId:guid}</c>)
/// when webhook transport is configured.
/// </summary>
public sealed partial class TwitchEventSubWebhookEndpointMapper : IPluginEndpointMapper
{
    #region Public Constants

    /// <summary>
    /// Route pattern for incoming Twitch EventSub webhook deliveries.
    /// </summary>
    public const string WebhookRoutePattern = "/api/webhooks/twitch/eventsub/{workspaceId:guid}";

    /// <summary>
    /// Extra-settings key storing a per-workspace EventSub webhook signing secret on <see cref="PlatformWorkspaceSessionCredentials"/>.
    /// </summary>
    public const string WorkspaceWebhookSecretSettingKey = "eventsub_webhook_secret";

    /// <summary>
    /// Extra-settings key storing an optional <see cref="PlatformEventOrigin"/> override on <see cref="PlatformWorkspaceSessionCredentials"/>.
    /// </summary>
    public const string WorkspacePlatformOriginSettingKey = "platform_origin";

    #endregion Public Constants

    #region Private Constants

    /// <summary>
    /// Canonical lowercase platform identifier for Twitch.
    /// </summary>
    private const string _twitchPlatformId = "twitch";

    #endregion Private Constants

    #region Private Fields

    /// <summary>
    /// Notification dispatcher forwarding verified EventSub events into Core pipelines.
    /// </summary>
    private readonly TwitchEventSubNotificationDispatcher _dispatcher;

    /// <summary>
    /// Optional DI scope factory used to resolve scoped workspace credentials/secrets.
    /// </summary>
    private readonly IServiceScopeFactory? _scopeFactory;

    /// <summary>
    /// Webhook transport options.
    /// </summary>
    private readonly TwitchEventSubWebhookOptions _options;

    /// <summary>
    /// Time provider passed to <see cref="TwitchEventSubClient.ProcessWebhook(IReadOnlyDictionary{string, string?}, Stream, string, TimeProvider?, CancellationToken)"/>.
    /// </summary>
    private readonly TimeProvider _timeProvider;

    /// <summary>
    /// Logger instance for webhook validation and dispatch diagnostics.
    /// </summary>
    private readonly ILogger<TwitchEventSubWebhookEndpointMapper> _logger;

    #endregion Private Fields

    #region Public Constructors

    /// <summary>
    /// Initializes a new instance of the <see cref="TwitchEventSubWebhookEndpointMapper"/> class.
    /// </summary>
    /// <param name="dispatcher">The notification dispatcher.</param>
    /// <param name="scopeFactory">Optional DI scope factory for per-workspace secret lookup.</param>
    /// <param name="options">Optional webhook configuration options.</param>
    /// <param name="timeProvider">Optional time provider; defaults to <see cref="TimeProvider.System"/>.</param>
    /// <param name="logger">Optional logger instance.</param>
    [ActivatorUtilitiesConstructor]
    public TwitchEventSubWebhookEndpointMapper(
        TwitchEventSubNotificationDispatcher dispatcher,
        IServiceScopeFactory? scopeFactory = null,
        IOptions<TwitchEventSubWebhookOptions>? options = null,
        TimeProvider? timeProvider = null,
        ILogger<TwitchEventSubWebhookEndpointMapper>? logger = null)
        : this(dispatcher, scopeFactory, options?.Value, timeProvider, logger)
    {
    }

    #endregion Public Constructors

    #region Internal Constructors

    /// <summary>
    /// Initializes a new instance of the <see cref="TwitchEventSubWebhookEndpointMapper"/> class with explicit options for testing.
    /// </summary>
    /// <param name="dispatcher">The notification dispatcher.</param>
    /// <param name="scopeFactory">Optional DI scope factory for per-workspace secret lookup.</param>
    /// <param name="options">Optional webhook configuration options.</param>
    /// <param name="timeProvider">Optional time provider; defaults to <see cref="TimeProvider.System"/>.</param>
    /// <param name="logger">Optional logger instance.</param>
    internal TwitchEventSubWebhookEndpointMapper(
        TwitchEventSubNotificationDispatcher dispatcher,
        IServiceScopeFactory? scopeFactory,
        TwitchEventSubWebhookOptions? options,
        TimeProvider? timeProvider = null,
        ILogger<TwitchEventSubWebhookEndpointMapper>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(dispatcher);

        this._dispatcher = dispatcher;
        this._scopeFactory = scopeFactory;
        this._options = options ?? new TwitchEventSubWebhookOptions();
        this._timeProvider = timeProvider ?? TimeProvider.System;
        this._logger = logger ?? NullLogger<TwitchEventSubWebhookEndpointMapper>.Instance;
    }

    #endregion Internal Constructors

    #region Public Methods

    /// <inheritdoc/>
    public void MapEndpoints(IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        if (!this._options.IsConfigured)
        {
            return;
        }

        _ = endpoints
            .MapPost(WebhookRoutePattern, this.HandleWebhookAsync)
            .AllowAnonymous();
    }

    #endregion Public Methods

    #region Private Methods

    /// <summary>
    /// Handles an incoming Twitch EventSub webhook POST request for <paramref name="workspaceId"/>.
    /// </summary>
    /// <param name="workspaceId">The target workspace identifier.</param>
    /// <param name="httpContext">The current HTTP context.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>An <see cref="IResult"/> matching Twitch EventSub webhook semantics (<c>200</c>, <c>202</c>, <c>403</c>, or <c>413</c>).</returns>
    private async Task<IResult> HandleWebhookAsync(
        Guid workspaceId,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        if (workspaceId == Guid.Empty)
        {
            return Results.StatusCode(StatusCodes.Status403Forbidden);
        }

        (string? secret, PlatformEventOrigin platformOrigin, string channelId, string channelLogin) =
            await this.ResolveWorkspaceContextAsync(workspaceId, httpContext.RequestServices, cancellationToken).ConfigureAwait(false);

        if (string.IsNullOrWhiteSpace(secret))
        {
            LogMissingWebhookSecret(this._logger, workspaceId);
            return Results.StatusCode(StatusCodes.Status403Forbidden);
        }

        Dictionary<string, string?> headers = new(StringComparer.OrdinalIgnoreCase);
        foreach (KeyValuePair<string, StringValues> header in httpContext.Request.Headers)
        {
            headers[header.Key] = header.Value.Count > 0 ? header.Value[0] : null;
        }

        EventSubWebhookResult result = await TwitchEventSubClient
            .ProcessWebhook(headers, httpContext.Request.Body, secret, this._timeProvider, cancellationToken)
            .ConfigureAwait(false);

        int statusCode = result.StatusCode ?? StatusCodes.Status403Forbidden;
        if (statusCode == StatusCodes.Status200OK)
        {
            return Results.Content(
                result.Body ?? string.Empty,
                result.ContentType ?? "text/plain",
                Encoding.UTF8,
                StatusCodes.Status200OK);
        }

        if (statusCode == StatusCodes.Status202Accepted)
        {
            if (result.IsVerified == true
                && result.IsDuplicate == false
                && result.Event is { } verifiedEvent
                && verifiedEvent.Metadata?.MessageType == EventMetadata.MessageTypes.Notification)
            {
                await this._dispatcher.DispatchAsync(
                    workspaceId,
                    platformOrigin,
                    verifiedEvent,
                    channelId,
                    channelLogin,
                    cancellationToken).ConfigureAwait(false);
            }

            return Results.StatusCode(StatusCodes.Status202Accepted);
        }

        return Results.StatusCode(statusCode);
    }

    /// <summary>
    /// Resolves the signing secret and fallback channel metadata for <paramref name="workspaceId"/>.
    /// </summary>
    /// <param name="workspaceId">The target workspace identifier.</param>
    /// <param name="requestServices">The request-scoped service provider.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The resolved signing secret, origin role, channel ID, and channel login.</returns>
    private async ValueTask<(string? Secret, PlatformEventOrigin Origin, string ChannelId, string ChannelLogin)> ResolveWorkspaceContextAsync(
        Guid workspaceId,
        IServiceProvider? requestServices,
        CancellationToken cancellationToken)
    {
        string? secret = this._options.WorkspaceSecrets.TryGetValue(workspaceId, out string? overrideSecret)
            && !string.IsNullOrWhiteSpace(overrideSecret)
            ? overrideSecret
            : null;
        PlatformEventOrigin origin = PlatformEventOrigin.Primary;
        string channelId = string.Empty;
        string channelLogin = string.Empty;

        IPlatformSessionCredentialProvider? credentialProvider = requestServices?.GetService<IPlatformSessionCredentialProvider>();
        AsyncServiceScope? ownedScope = null;
        if (credentialProvider is null && this._scopeFactory is not null)
        {
            ownedScope = this._scopeFactory.CreateAsyncScope();
            credentialProvider = ownedScope.Value.ServiceProvider.GetService<IPlatformSessionCredentialProvider>();
        }

        try
        {
            if (credentialProvider is not null)
            {
                PlatformWorkspaceSessionCredentials? credentials = await credentialProvider
                    .GetSessionCredentialsAsync(workspaceId, _twitchPlatformId, cancellationToken)
                    .ConfigureAwait(false);
                if (credentials is not null)
                {
                    channelId = credentials.BroadcasterId;
                    channelLogin = credentials.BroadcasterLogin;

                    if (string.IsNullOrWhiteSpace(secret)
                        && credentials.ExtraSettings.TryGetValue(WorkspaceWebhookSecretSettingKey, out string? extraSecret)
                        && !string.IsNullOrWhiteSpace(extraSecret))
                    {
                        secret = extraSecret;
                    }

                    if (credentials.ExtraSettings.TryGetValue(WorkspacePlatformOriginSettingKey, out string? rawOrigin)
                        && Enum.TryParse(rawOrigin, ignoreCase: true, out PlatformEventOrigin parsedOrigin))
                    {
                        origin = parsedOrigin;
                    }
                }
            }
        }
        finally
        {
            if (ownedScope.HasValue)
            {
                await ownedScope.Value.DisposeAsync().ConfigureAwait(false);
            }
        }

        secret ??= this._options.Secret;
        return (secret, origin, channelId, channelLogin);
    }

    /// <summary>
    /// Logs a warning when a webhook delivery arrives for a workspace without a configured signing secret.
    /// </summary>
    /// <param name="logger">The logger instance.</param>
    /// <param name="workspaceId">The target workspace identifier.</param>
    [LoggerMessage(Level = LogLevel.Warning, Message = "Rejected Twitch EventSub webhook for workspace {WorkspaceId}: no signing secret is configured.")]
    private static partial void LogMissingWebhookSecret(ILogger logger, Guid workspaceId);

    #endregion Private Methods
}
