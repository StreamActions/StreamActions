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
using Microsoft.Extensions.DependencyInjection;
using StreamActions.Core.Triggers;
using StreamActions.Web.Security;
using System.Text.Json;

namespace StreamActions.Web.Endpoints;

/// <summary>
/// Maps external verifier-token-authenticated HTTP API endpoints for invoking saved or inline workspace external triggers.
/// </summary>
internal static class ExternalTriggerEndpoints
{
    /// <summary>
    /// Maps <c>POST /api/v1/workspaces/{workspaceId:guid}/triggers/{triggerSlug}</c>.
    /// </summary>
    /// <param name="endpoints">The endpoint route builder.</param>
    /// <returns>The configured <see cref="IEndpointRouteBuilder"/>.</returns>
    internal static IEndpointRouteBuilder MapExternalTriggerEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        _ = endpoints.MapPost(
                "/api/v1/workspaces/{workspaceId:guid}/triggers/{triggerSlug}",
                HandleInvokeAsync)
            .DisableAntiforgery()
            .RequireRateLimiting(RateLimitPolicyNames.ApiVerifier);

        return endpoints;
    }

    /// <summary>
    /// Authenticates a scoped verifier token (<see cref="VerifierTokenScopes.ApiTriggersInvoke"/>),
    /// parses optional JSON overrides or inline trigger payloads, and dispatches the trigger via <see cref="IExternalTriggerService"/>.
    /// </summary>
    /// <param name="workspaceId">The target workspace identifier.</param>
    /// <param name="triggerSlug">The saved or inline trigger slug.</param>
    /// <param name="httpContext">The current HTTP context.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>An HTTP <see cref="IResult"/> describing the trigger invocation outcome.</returns>
    private static async Task<IResult> HandleInvokeAsync(
        Guid workspaceId,
        string triggerSlug,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        VerifierTokenAuthResult auth = await VerifierTokenEndpointAuth
            .AuthenticateAsync(
                httpContext,
                workspaceId,
                VerifierTokenScopes.ApiTriggersInvoke,
                cancellationToken: cancellationToken)
            .ConfigureAwait(false);
        if (!auth.IsAuthenticated)
        {
            return auth.FailureResult!;
        }

        if (string.IsNullOrWhiteSpace(triggerSlug))
        {
            return Results.BadRequest(new ExternalTriggerErrorResponse(
                Error: "invalid_trigger_slug",
                Message: "Trigger slug is required."));
        }

        ExternalTriggerPayload? payload = null;
        if (httpContext.Request.ContentLength is null or > 0)
        {
            try
            {
                payload = await httpContext.Request
                    .ReadFromJsonAsync<ExternalTriggerPayload>(cancellationToken)
                    .ConfigureAwait(false);
            }
            catch (JsonException)
            {
                return Results.BadRequest(new ExternalTriggerErrorResponse(
                    Error: "invalid_json",
                    Message: "Request body must be valid JSON or valid enum/parameter values."));
            }
        }

        IExternalTriggerService? triggerService = httpContext.RequestServices.GetService<IExternalTriggerService>();
        if (triggerService is null)
        {
            return Results.Json(
                new ExternalTriggerErrorResponse(
                    Error: "service_unavailable",
                    Message: "External trigger service is unavailable."),
                statusCode: StatusCodes.Status503ServiceUnavailable);
        }

        ExternalTriggerExecutionResult result = await triggerService
            .InvokeAsync(new ExternalTriggerInvokeRequest(workspaceId, triggerSlug.Trim(), payload), cancellationToken)
            .ConfigureAwait(false);

        return result.Status switch
        {
            ExternalTriggerExecutionStatus.Succeeded => Results.Ok(new ExternalTriggerSuccessResponse(
                Succeeded: true,
                TriggerSlug: result.TriggerSlug,
                ActionType: result.ActionType?.ToString() ?? string.Empty,
                Action: result.Action,
                Message: result.Message,
                Data: result.Data)),

            ExternalTriggerExecutionStatus.NotFound => Results.NotFound(new ExternalTriggerErrorResponse(
                Error: result.ErrorCode ?? "trigger_not_found",
                Message: result.Message ?? "External trigger was not found.")),

            ExternalTriggerExecutionStatus.Disabled => Results.Conflict(new ExternalTriggerErrorResponse(
                Error: result.ErrorCode ?? "trigger_disabled",
                Message: result.Message ?? "External trigger is disabled.")),

            ExternalTriggerExecutionStatus.ServiceUnavailable => Results.Json(
                new ExternalTriggerErrorResponse(
                    Error: result.ErrorCode ?? "service_unavailable",
                    Message: result.Message ?? "Required feature service is unavailable."),
                statusCode: StatusCodes.Status503ServiceUnavailable),

            ExternalTriggerExecutionStatus.ValidationError or _ => Results.BadRequest(new ExternalTriggerErrorResponse(
                Error: result.ErrorCode ?? "validation_error",
                Message: result.Message ?? "External trigger request is invalid.")),
        };
    }

    /// <summary>
    /// Structured error payload returned by the external trigger invocation endpoint.
    /// </summary>
    /// <param name="Error">Machine-readable error code.</param>
    /// <param name="Message">Human-readable diagnostic message.</param>
    private sealed record ExternalTriggerErrorResponse(
        string Error,
        string Message);

    /// <summary>
    /// Structured success payload returned when an external trigger executes.
    /// </summary>
    /// <param name="Succeeded">Indicates whether execution succeeded.</param>
    /// <param name="TriggerSlug">The normalized trigger slug.</param>
    /// <param name="ActionType">The executed action domain.</param>
    /// <param name="Action">The executed operation name, if applicable.</param>
    /// <param name="Message">Human-readable execution summary.</param>
    /// <param name="Data">Structured execution output properties.</param>
    private sealed record ExternalTriggerSuccessResponse(
        bool Succeeded,
        string TriggerSlug,
        string ActionType,
        string? Action,
        string? Message,
        IReadOnlyDictionary<string, object?>? Data);
}
