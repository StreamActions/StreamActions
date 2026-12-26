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

using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using StreamActions.Core.Plugins;
using StreamActions.Web.Security;
using System.Text.Json;

namespace StreamActions.Web.Endpoints;

/// <summary>
/// Maps Root-only HTTP endpoints for triggering immediate plugin repository update scans
/// and requesting graceful daemon restarts after staged plugin changes.
/// </summary>
internal static class AdminPluginEndpoints
{
    /// <summary>
    /// Default diagnostic reason recorded when an admin triggers a graceful daemon restart without specifying a custom reason.
    /// </summary>
    private const string _defaultRestartReason = "Graceful host restart requested via admin plugin endpoint.";

    /// <summary>
    /// Maps <c>POST /admin/plugins/restart</c> and <c>POST /admin/plugins/scan</c> protected by <see cref="AuthClaims.RootOnlyPolicy"/>.
    /// </summary>
    /// <param name="endpoints">The endpoint route builder.</param>
    /// <returns>The configured <see cref="IEndpointRouteBuilder"/>.</returns>
    internal static IEndpointRouteBuilder MapAdminPluginEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        _ = endpoints.MapPost("/admin/plugins/restart", HandleRestartAsync)
            .RequireAuthorization(AuthClaims.RootOnlyPolicy);

        _ = endpoints.MapPost("/admin/plugins/scan", HandleScanAsync)
            .RequireAuthorization(AuthClaims.RootOnlyPolicy);

        return endpoints;
    }

    /// <summary>
    /// Handles <c>POST /admin/plugins/restart</c>, validating antiforgery and step-up MFA elevation before requesting a graceful host restart.
    /// </summary>
    /// <param name="httpContext">The current HTTP context.</param>
    /// <param name="antiforgery">The antiforgery validation service.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns><c>202 Accepted</c> when the restart request is accepted, or an HTTP error status.</returns>
    private static async Task<IResult> HandleRestartAsync(
        HttpContext httpContext,
        IAntiforgery antiforgery,
        CancellationToken cancellationToken)
    {
        IResult? guardResult = await ValidateAntiforgeryAndStepUpAsync(httpContext, antiforgery).ConfigureAwait(false);
        if (guardResult is not null)
        {
            return guardResult;
        }

        IHostRestartCoordinator? coordinator = httpContext.RequestServices.GetService<IHostRestartCoordinator>();
        if (coordinator is null)
        {
            return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
        }

        (bool validPayload, string reason) = await TryReadRestartReasonAsync(httpContext, cancellationToken).ConfigureAwait(false);
        if (!validPayload)
        {
            return Results.BadRequest("Invalid restart request payload.");
        }

        await coordinator.RequestGracefulRestartAsync(reason, cancellationToken).ConfigureAwait(false);

        return Results.Accepted(null, new RestartRequestedResponse(true, reason));
    }

    /// <summary>
    /// Handles <c>POST /admin/plugins/scan</c>, validating antiforgery and step-up MFA elevation before running an immediate update scan.
    /// </summary>
    /// <param name="httpContext">The current HTTP context.</param>
    /// <param name="antiforgery">The antiforgery validation service.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns><c>200 OK</c> with the <see cref="PluginUpdateAvailabilitySnapshot"/> JSON payload, or an HTTP error status.</returns>
    private static async Task<IResult> HandleScanAsync(
        HttpContext httpContext,
        IAntiforgery antiforgery,
        CancellationToken cancellationToken)
    {
        IResult? guardResult = await ValidateAntiforgeryAndStepUpAsync(httpContext, antiforgery).ConfigureAwait(false);
        if (guardResult is not null)
        {
            return guardResult;
        }

        IPluginRepositoryUpdateScanner? scanner = httpContext.RequestServices.GetService<IPluginRepositoryUpdateScanner>();
        if (scanner is null)
        {
            return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
        }

        PluginUpdateAvailabilitySnapshot snapshot = await scanner
            .ScanNowAsync(cancellationToken)
            .ConfigureAwait(false);

        return Results.Ok(snapshot);
    }

    /// <summary>
    /// Validates the antiforgery token and step-up MFA elevation window for the current request.
    /// </summary>
    /// <param name="httpContext">The current HTTP context.</param>
    /// <param name="antiforgery">The antiforgery validation service.</param>
    /// <returns>An error <see cref="IResult"/> if validation fails; otherwise, <see langword="null"/>.</returns>
    private static async Task<IResult?> ValidateAntiforgeryAndStepUpAsync(
        HttpContext httpContext,
        IAntiforgery antiforgery)
    {
        try
        {
            await antiforgery.ValidateRequestAsync(httpContext).ConfigureAwait(false);
        }
        catch (AntiforgeryValidationException)
        {
            return Results.BadRequest("Invalid antiforgery token.");
        }

        TimeProvider timeProvider = httpContext.RequestServices.GetService<TimeProvider>() ?? TimeProvider.System;
        return !AuthClaims.IsStepUpElevated(httpContext.User, timeProvider)
            ? Results.StatusCode(StatusCodes.Status403Forbidden)
            : null;
    }

    /// <summary>
    /// Extracts an optional restart reason from a form or JSON request body, falling back to <see cref="_defaultRestartReason"/>.
    /// </summary>
    /// <param name="httpContext">The current HTTP context.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A tuple indicating payload validity and the resolved restart reason.</returns>
    private static async Task<(bool IsValid, string Reason)> TryReadRestartReasonAsync(
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        if (httpContext.Request.HasFormContentType)
        {
            IFormCollection form = await httpContext.Request.ReadFormAsync(cancellationToken).ConfigureAwait(false);
            string? formReason = form["reason"].FirstOrDefault();
            return (true, string.IsNullOrWhiteSpace(formReason) ? _defaultRestartReason : formReason.Trim());
        }

        if (httpContext.Request.HasJsonContentType() && (httpContext.Request.ContentLength is null || httpContext.Request.ContentLength > 0))
        {
            try
            {
                RestartRequestPayload? payload = await httpContext.Request
                    .ReadFromJsonAsync<RestartRequestPayload>(cancellationToken)
                    .ConfigureAwait(false);
                string? jsonReason = payload?.Reason;
                return (true, string.IsNullOrWhiteSpace(jsonReason) ? _defaultRestartReason : jsonReason.Trim());
            }
            catch (JsonException)
            {
                return (false, string.Empty);
            }
        }

        return (true, _defaultRestartReason);
    }

    /// <summary>
    /// Optional JSON payload for <c>POST /admin/plugins/restart</c>.
    /// </summary>
    /// <param name="Reason">Optional operator reason for requesting the restart.</param>
    private sealed record RestartRequestPayload(string? Reason);

    /// <summary>
    /// JSON response payload returned by <c>POST /admin/plugins/restart</c>.
    /// </summary>
    /// <param name="RestartRequested">Indicates whether the graceful restart request was accepted.</param>
    /// <param name="Reason">The recorded restart reason.</param>
    private sealed record RestartRequestedResponse(bool RestartRequested, string Reason);
}
