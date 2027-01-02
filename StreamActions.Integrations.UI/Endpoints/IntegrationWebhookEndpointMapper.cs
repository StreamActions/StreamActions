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

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Primitives;
using StreamActions.Abstractions.Events;
using StreamActions.Integrations.Common;
using StreamActions.Integrations.UI.Services;
using StreamActions.Web.Abstractions;

namespace StreamActions.Integrations.UI.Endpoints;

/// <summary>
/// Maps the inbound external integration webhook receiver endpoint
/// (<c>POST /webhooks/integrations/{workspaceId:guid}/{provider}</c>).
/// </summary>
public sealed partial class IntegrationWebhookEndpointMapper : IPluginWebhookEndpointMapper
{
    #region Public Constants

    /// <summary>
    /// Route pattern relative to the host-provided <c>/webhooks/integrations</c> group.
    /// </summary>
    public const string WebhookRelativeRoutePattern = "/{workspaceId:guid}/{provider}";

    /// <summary>
    /// Full route pattern accepting inbound webhook deliveries from external integration providers.
    /// </summary>
    public const string WebhookRoutePattern = "/webhooks/integrations/{workspaceId:guid}/{provider}";

    /// <summary>
    /// Name of the partitioned webhook ingress rate-limiting policy registered by the web host.
    /// </summary>
    public const string WebhookRateLimitPolicyName = "webhook-ingress";

    #endregion Public Constants

    #region Private Fields

    /// <summary>
    /// Registered webhook handlers keyed case-insensitively by canonical provider identifier.
    /// </summary>
    private readonly Dictionary<string, IIntegrationWebhookHandler> _handlers;

    /// <summary>
    /// Non-blocking bounded dispatcher accepting verified normalized platform events.
    /// </summary>
    private readonly IIntegrationWebhookDispatcher _dispatcher;

    /// <summary>
    /// Time provider recording webhook receipt timestamps.
    /// </summary>
    private readonly TimeProvider _timeProvider;

    /// <summary>
    /// Logger instance for webhook validation, overflow, and backpressure diagnostics.
    /// </summary>
    private readonly ILogger<IntegrationWebhookEndpointMapper> _logger;

    #endregion Private Fields

    #region Public Constructors

    /// <summary>
    /// Initializes a new instance of the <see cref="IntegrationWebhookEndpointMapper"/> class.
    /// </summary>
    /// <param name="handlers">All registered <see cref="IIntegrationWebhookHandler"/> implementations.</param>
    /// <param name="dispatcher">The bounded non-blocking webhook event dispatcher.</param>
    /// <param name="timeProvider">Optional time provider; defaults to <see cref="TimeProvider.System"/>.</param>
    /// <param name="logger">Optional logger instance.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="handlers"/> or <paramref name="dispatcher"/> is <see langword="null"/>.</exception>
    public IntegrationWebhookEndpointMapper(
        IEnumerable<IIntegrationWebhookHandler> handlers,
        IIntegrationWebhookDispatcher dispatcher,
        TimeProvider? timeProvider = null,
        ILogger<IntegrationWebhookEndpointMapper>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(handlers);
        ArgumentNullException.ThrowIfNull(dispatcher);

        this._handlers = new Dictionary<string, IIntegrationWebhookHandler>(StringComparer.OrdinalIgnoreCase);
        foreach (IIntegrationWebhookHandler handler in handlers)
        {
            if (handler is not null && !string.IsNullOrWhiteSpace(handler.ProviderId))
            {
                this._handlers[handler.ProviderId.Trim()] = handler;
            }
        }

        this._dispatcher = dispatcher;
        this._timeProvider = timeProvider ?? TimeProvider.System;
        this._logger = logger ?? NullLogger<IntegrationWebhookEndpointMapper>.Instance;
    }

    #endregion Public Constructors

    #region Public Properties

    /// <inheritdoc/>
    public string PluginId => "integrations";

    #endregion Public Properties

    #region Public Methods

    /// <inheritdoc/>
    public void MapWebhookEndpoints(IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        _ = endpoints
            .MapPost(WebhookRelativeRoutePattern, this.HandleWebhookAsync)
            .AllowAnonymous()
            .RequireRateLimiting(WebhookRateLimitPolicyName);
    }

    #endregion Public Methods

    #region Internal Methods

    /// <summary>
    /// Processes an incoming integration webhook POST request with bounded body reading and non-blocking dispatch.
    /// </summary>
    /// <param name="workspaceId">The target workspace identifier.</param>
    /// <param name="provider">The canonical provider route token.</param>
    /// <param name="httpContext">The current HTTP context.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>
    /// <c>202 Accepted</c> (or the handler's requested <see cref="IntegrationWebhookValidationResult.SuccessStatusCode"/>, such as <c>200 OK</c>)
    /// when verified and queued, <c>400 Bad Request</c> on malformed payloads,
    /// <c>401 Unauthorized</c> on invalid signatures or expired timestamps, <c>404 Not Found</c> for unknown providers,
    /// <c>413 Payload Too Large</c> on body overflow, or <c>503 Service Unavailable</c> when the bounded queue is full.
    /// </returns>
    internal async Task<IResult> HandleWebhookAsync(
        Guid workspaceId,
        string provider,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(httpContext);

        if (workspaceId == Guid.Empty)
        {
            return Results.BadRequest();
        }

        if (string.IsNullOrWhiteSpace(provider) || !this._handlers.TryGetValue(provider.Trim(), out IIntegrationWebhookHandler? handler))
        {
            return Results.NotFound();
        }

        BoundedRequestBodyResult bodyResult = await BoundedRequestBodyReader
            .ReadAsync(httpContext.Request.Body, BoundedRequestBodyReader.DefaultMaxBytes, cancellationToken)
            .ConfigureAwait(false);
        if (bodyResult.IsTooLarge)
        {
            LogPayloadTooLarge(this._logger, workspaceId, handler.ProviderId);
            return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);
        }

        Dictionary<string, string?> headers = new(StringComparer.OrdinalIgnoreCase);
        foreach (KeyValuePair<string, StringValues> header in httpContext.Request.Headers)
        {
            headers[header.Key] = header.Value.Count > 0 ? header.Value[0] : null;
        }

        IntegrationWebhookRequest request = new(
            workspaceId,
            handler.ProviderId,
            bodyResult.RawBytes,
            bodyResult.RawText,
            headers,
            httpContext.Request.ContentType,
            this._timeProvider.GetUtcNow());

        IntegrationWebhookValidationResult validation = await handler
            .ValidateAndParseAsync(request, cancellationToken)
            .ConfigureAwait(false);
        if (!validation.IsValid)
        {
            return validation.RejectionReason switch
            {
                IntegrationWebhookRejectionReason.InvalidSignature or IntegrationWebhookRejectionReason.ExpiredTimestamp =>
                    Results.StatusCode(StatusCodes.Status401Unauthorized),
                IntegrationWebhookRejectionReason.None or IntegrationWebhookRejectionReason.MalformedPayload =>
                    Results.BadRequest(),
                _ => Results.BadRequest(),
            };
        }

        foreach (NormalizedPlatformEvent platformEvent in validation.Events)
        {
            if (!this._dispatcher.TryEnqueue(platformEvent))
            {
                LogWebhookQueueFull(this._logger, workspaceId, handler.ProviderId);
                return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
            }
        }

        return validation.SuccessStatusCode is int statusCode && statusCode != StatusCodes.Status202Accepted
            ? Results.StatusCode(statusCode)
            : Results.Accepted();
    }

    #endregion Internal Methods

    #region Private Methods

    /// <summary>
    /// Logs a warning when an inbound webhook exceeds <see cref="BoundedRequestBodyReader.DefaultMaxBytes"/>.
    /// </summary>
    /// <param name="logger">The target logger.</param>
    /// <param name="workspaceId">The target workspace identifier.</param>
    /// <param name="providerId">The integration provider identifier.</param>
    [LoggerMessage(
        EventId = 1,
        Level = LogLevel.Warning,
        Message = "Rejected oversized webhook payload for workspace {WorkspaceId} ({ProviderId}).")]
    private static partial void LogPayloadTooLarge(ILogger logger, Guid workspaceId, string providerId);

    /// <summary>
    /// Logs a warning when the bounded webhook dispatch channel cannot accept additional events.
    /// </summary>
    /// <param name="logger">The target logger.</param>
    /// <param name="workspaceId">The target workspace identifier.</param>
    /// <param name="providerId">The integration provider identifier.</param>
    [LoggerMessage(
        EventId = 2,
        Level = LogLevel.Warning,
        Message = "Integration webhook dispatch queue is full or stopping for workspace {WorkspaceId} ({ProviderId}); returning 503.")]
    private static partial void LogWebhookQueueFull(ILogger logger, Guid workspaceId, string providerId);

    #endregion Private Methods
}
