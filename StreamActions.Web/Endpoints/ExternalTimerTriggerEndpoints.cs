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
using StreamActions.Common;
using StreamActions.Core.Timers;
using StreamActions.Web.Security;
using System.Text.Json;

namespace StreamActions.Web.Endpoints;

/// <summary>
/// Maps external verifier-token-authenticated HTTP API endpoints for triggering workspace countdown timers.
/// </summary>
internal static class ExternalTimerTriggerEndpoints
{
    /// <summary>
    /// Maps <c>POST /api/v1/workspaces/{workspaceId:guid}/timers/{timerSlug}/trigger</c>.
    /// </summary>
    /// <param name="endpoints">The endpoint route builder.</param>
    /// <returns>The configured <see cref="IEndpointRouteBuilder"/>.</returns>
    internal static IEndpointRouteBuilder MapExternalTimerTriggerEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        _ = endpoints.MapPost(
                "/api/v1/workspaces/{workspaceId:guid}/timers/{timerSlug}/trigger",
                HandleTriggerAsync)
            .DisableAntiforgery()
            .RequireRateLimiting(RateLimitPolicyNames.ApiVerifier);

        return endpoints;
    }

    /// <summary>
    /// Authenticates a scoped verifier token (<see cref="VerifierTokenScopes.ApiTimersTrigger"/>),
    /// parses optional increase durations, and applies the trigger to the target workspace timer.
    /// </summary>
    /// <param name="workspaceId">The target workspace identifier.</param>
    /// <param name="timerSlug">The target countdown timer slug.</param>
    /// <param name="httpContext">The current HTTP context.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>An HTTP <see cref="IResult"/> describing the trigger outcome.</returns>
    private static async Task<IResult> HandleTriggerAsync(
        Guid workspaceId,
        string timerSlug,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        VerifierTokenAuthResult auth = await VerifierTokenEndpointAuth
            .AuthenticateAsync(
                httpContext,
                workspaceId,
                VerifierTokenScopes.ApiTimersTrigger,
                cancellationToken: cancellationToken)
            .ConfigureAwait(false);
        if (!auth.IsAuthenticated)
        {
            return auth.FailureResult!;
        }

        if (string.IsNullOrWhiteSpace(timerSlug))
        {
            return Results.BadRequest(new ExternalTimerErrorResponse(
                Error: "invalid_timer_slug",
                Message: "Timer slug is required."));
        }

        ExternalTimerTriggerBody? body = null;
        if (httpContext.Request.ContentLength is null or > 0)
        {
            try
            {
                body = await httpContext.Request
                    .ReadFromJsonAsync<ExternalTimerTriggerBody>(cancellationToken)
                    .ConfigureAwait(false);
            }
            catch (JsonException)
            {
                return Results.BadRequest(new ExternalTimerErrorResponse(
                    Error: "invalid_json",
                    Message: "Request body must be valid JSON."));
            }
        }

        long? requestedIncreaseSeconds = null;
        if (!string.IsNullOrWhiteSpace(body?.IncreaseDuration))
        {
            TimeSpan parsed;
            try
            {
                parsed = Util.DurationStringToTimeSpan(body.IncreaseDuration.Trim());
            }
            catch (ArgumentOutOfRangeException ex)
            {
                return Results.BadRequest(new ExternalTimerErrorResponse(
                    Error: "invalid_duration",
                    Message: ex.Message));
            }

            long totalSeconds = (long)Math.Floor(parsed.TotalSeconds);
            if (parsed <= TimeSpan.Zero || totalSeconds <= 0)
            {
                return Results.BadRequest(new ExternalTimerErrorResponse(
                    Error: "invalid_duration",
                    Message: "increaseDuration must evaluate to a positive number of seconds."));
            }

            requestedIncreaseSeconds = totalSeconds;
        }
        else if (body?.IncreaseSeconds is long explicitSeconds)
        {
            if (explicitSeconds <= 0)
            {
                return Results.BadRequest(new ExternalTimerErrorResponse(
                    Error: "invalid_duration",
                    Message: "increaseSeconds must be positive."));
            }

            requestedIncreaseSeconds = explicitSeconds;
        }

        ICountdownTimerService? timerService = httpContext.RequestServices.GetService<ICountdownTimerService>();
        if (timerService is null)
        {
            return Results.Json(
                new ExternalTimerErrorResponse(
                    Error: "service_unavailable",
                    Message: "Countdown timer service is unavailable."),
                statusCode: StatusCodes.Status503ServiceUnavailable);
        }

        CountdownTimerSnapshot? existing = await timerService
            .GetTimerAsync(workspaceId, timerSlug.Trim(), cancellationToken)
            .ConfigureAwait(false);
        if (existing is null)
        {
            return Results.NotFound(new ExternalTimerErrorResponse(
                Error: "timer_not_found",
                Message: $"Countdown timer '{timerSlug.Trim()}' was not found."));
        }

        if (!requestedIncreaseSeconds.HasValue && existing.Timer.DefaultExternalAppIncreaseSeconds <= 0)
        {
            return Results.BadRequest(new ExternalTimerErrorResponse(
                Error: "invalid_duration",
                Message: "No positive increase duration was provided and timer DefaultExternalAppIncreaseSeconds is not positive."));
        }

        CountdownTimerTriggerOutcome outcome = await timerService
            .TriggerExternalAsync(
                new ExternalCountdownTimerTriggerRequest(
                    WorkspaceId: workspaceId,
                    TimerSlug: timerSlug.Trim(),
                    AppName: body?.AppName,
                    ViewerName: body?.ViewerName,
                    EventDescription: body?.EventDescription,
                    IncreaseSeconds: requestedIncreaseSeconds),
                cancellationToken)
            .ConfigureAwait(false);

        return !outcome.Accepted
            ? Results.Conflict(new ExternalTimerTriggerResponse(
                Accepted: false,
                TimerSlug: outcome.Snapshot?.Timer.TimerSlug ?? existing.Timer.TimerSlug,
                AppliedDeltaSeconds: outcome.AppliedDeltaSeconds,
                WasBuffered: outcome.WasBuffered,
                WasClamped: outcome.WasClamped,
                RemainingSeconds: outcome.Snapshot?.RemainingSeconds ?? existing.RemainingSeconds,
                FormattedRemaining: outcome.Snapshot?.FormattedRemaining ?? existing.FormattedRemaining,
                FormattedDisplayText: outcome.Snapshot?.FormattedDisplayText ?? existing.FormattedDisplayText,
                Reason: outcome.Reason))
            : Results.Ok(new ExternalTimerTriggerResponse(
            Accepted: true,
            TimerSlug: outcome.Snapshot?.Timer.TimerSlug ?? existing.Timer.TimerSlug,
            AppliedDeltaSeconds: outcome.AppliedDeltaSeconds,
            WasBuffered: outcome.WasBuffered,
            WasClamped: outcome.WasClamped,
            RemainingSeconds: outcome.Snapshot?.RemainingSeconds ?? existing.RemainingSeconds,
            FormattedRemaining: outcome.Snapshot?.FormattedRemaining ?? existing.FormattedRemaining,
            FormattedDisplayText: outcome.Snapshot?.FormattedDisplayText ?? existing.FormattedDisplayText,
            Reason: outcome.Reason));
    }

    /// <summary>
    /// JSON request payload accepted by the external countdown timer trigger endpoint.
    /// </summary>
    /// <param name="AppName">Optional external application name.</param>
    /// <param name="ViewerName">Optional viewer display name.</param>
    /// <param name="EventDescription">Optional event description for trigger history.</param>
    /// <param name="IncreaseSeconds">Optional explicit increase in seconds.</param>
    /// <param name="IncreaseDuration">Optional duration string parsed via <see cref="Util.DurationStringToTimeSpan"/>.</param>
    private sealed record ExternalTimerTriggerBody(
        string? AppName = null,
        string? ViewerName = null,
        string? EventDescription = null,
        long? IncreaseSeconds = null,
        string? IncreaseDuration = null);

    /// <summary>
    /// Structured error payload returned by the external timer trigger endpoint.
    /// </summary>
    /// <param name="Error">Machine-readable error code.</param>
    /// <param name="Message">Human-readable diagnostic message.</param>
    private sealed record ExternalTimerErrorResponse(
        string Error,
        string Message);

    /// <summary>
    /// Structured response payload returned when a timer trigger is accepted or rejected by runtime state.
    /// </summary>
    /// <param name="Accepted">Whether the trigger was accepted or buffered.</param>
    /// <param name="TimerSlug">The resolved countdown timer slug.</param>
    /// <param name="AppliedDeltaSeconds">The duration in seconds applied or buffered.</param>
    /// <param name="WasBuffered">Whether the trigger was buffered in the pre-stream window.</param>
    /// <param name="WasClamped">Whether the duration was clamped by the cumulative cap.</param>
    /// <param name="RemainingSeconds">The updated remaining seconds.</param>
    /// <param name="FormattedRemaining">The formatted <c>HH:MM:SS</c> string.</param>
    /// <param name="FormattedDisplayText">The formatted display template text.</param>
    /// <param name="Reason">Optional diagnostic or rejection reason.</param>
    private sealed record ExternalTimerTriggerResponse(
        bool Accepted,
        string TimerSlug,
        long AppliedDeltaSeconds,
        bool WasBuffered,
        bool WasClamped,
        long RemainingSeconds,
        string FormattedRemaining,
        string FormattedDisplayText,
        string? Reason);
}
