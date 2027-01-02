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

using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Primitives;
using StreamActions.Core.Security;

namespace StreamActions.Web.Security;

/// <summary>
/// Result of authenticating an HTTP request against <see cref="IVerifierTokenService"/>.
/// </summary>
/// <param name="IsAuthenticated">Whether the request was authorized for the workspace, scope, and optional overlay.</param>
/// <param name="ValidationResult">The underlying validation result returned by <see cref="IVerifierTokenService"/>.</param>
/// <param name="FailureResult">The structured HTTP 401 or 403 <see cref="IResult"/> when <paramref name="IsAuthenticated"/> is <see langword="false"/>.</param>
public sealed record VerifierTokenAuthResult(
    bool IsAuthenticated,
    VerifierTokenValidationResult ValidationResult,
    IResult? FailureResult);

/// <summary>
/// Result of authenticating an HTTP request with a root-scoped personal access token against <see cref="IVerifierTokenService"/>.
/// </summary>
/// <param name="IsAuthenticated">Whether the request was authorized for the required root-only scope.</param>
/// <param name="ValidationResult">The underlying validation result returned by <see cref="IVerifierTokenService"/>.</param>
/// <param name="FailureResult">The structured HTTP 401, 403, or 503 <see cref="IResult"/> when <paramref name="IsAuthenticated"/> is <see langword="false"/>.</param>
public sealed record RootVerifierTokenAuthResult(
    bool IsAuthenticated,
    RootVerifierTokenValidationResult ValidationResult,
    IResult? FailureResult);

/// <summary>
/// Minimal API helper for extracting and validating scoped workspace verifier tokens from HTTP requests.
/// </summary>
public static class VerifierTokenEndpointAuth
{
    /// <summary>
    /// Secondary HTTP header name accepted when <c>Authorization: Bearer</c> is not used.
    /// </summary>
    public const string TokenHeaderName = "X-StreamActions-Token";

    /// <summary>
    /// Bearer scheme prefix used in the HTTP <c>Authorization</c> header.
    /// </summary>
    private const string _bearerPrefix = "Bearer ";

    /// <summary>
    /// Extracts a candidate raw verifier token from the <c>Authorization: Bearer &lt;token&gt;</c>
    /// or <c>X-StreamActions-Token</c> HTTP request header.
    /// </summary>
    /// <param name="request">The incoming HTTP request.</param>
    /// <returns>The trimmed token value when present and non-empty; otherwise, <see langword="null"/>.</returns>
    public static string? ExtractToken(HttpRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (request.Headers.TryGetValue("Authorization", out StringValues authValues))
        {
            foreach (string? headerValue in authValues)
            {
                if (!string.IsNullOrWhiteSpace(headerValue)
                    && headerValue.StartsWith(_bearerPrefix, StringComparison.OrdinalIgnoreCase))
                {
                    string candidate = headerValue[_bearerPrefix.Length..].Trim();
                    if (candidate.Length > 0)
                    {
                        return candidate;
                    }
                }
            }
        }

        if (request.Headers.TryGetValue(TokenHeaderName, out StringValues customValues))
        {
            foreach (string? headerValue in customValues)
            {
                if (!string.IsNullOrWhiteSpace(headerValue))
                {
                    return headerValue.Trim();
                }
            }
        }

        return null;
    }

    /// <summary>
    /// Authenticates the current <see cref="HttpContext"/> using the registered <see cref="IVerifierTokenService"/>.
    /// </summary>
    /// <param name="httpContext">The current HTTP context.</param>
    /// <param name="workspaceId">The target workspace identifier.</param>
    /// <param name="requiredScope">The scope required by the endpoint.</param>
    /// <param name="requestedOverlayId">The optional overlay identifier targeted by the request.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="VerifierTokenAuthResult"/> containing either the validated token summary or a structured HTTP failure <see cref="IResult"/>.</returns>
    public static ValueTask<VerifierTokenAuthResult> AuthenticateAsync(
        HttpContext httpContext,
        Guid workspaceId,
        string requiredScope,
        Guid? requestedOverlayId = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(httpContext);
        ArgumentException.ThrowIfNullOrWhiteSpace(requiredScope);

        IVerifierTokenService? tokenService = httpContext.RequestServices.GetService<IVerifierTokenService>();
        if (tokenService is null)
        {
            VerifierTokenValidationResult unavailable = new(
                VerifierTokenValidationStatus.MissingOrInvalid,
                ErrorMessage: "Verifier token service is unavailable.");
            IResult unavailableResult = Results.Json(
                new VerifierTokenAuthErrorResponse(
                    Error: "service_unavailable",
                    Code: "verifier_token_service_unavailable",
                    Message: unavailable.ErrorMessage!),
                statusCode: StatusCodes.Status503ServiceUnavailable);
            return ValueTask.FromResult(new VerifierTokenAuthResult(false, unavailable, unavailableResult));
        }

        return AuthenticateAsync(
            httpContext.Request,
            tokenService,
            workspaceId,
            requiredScope,
            requestedOverlayId,
            cancellationToken);
    }

    /// <summary>
    /// Authenticates an <see cref="HttpRequest"/> against <paramref name="tokenService"/> for a workspace, scope, and optional overlay identifier.
    /// </summary>
    /// <param name="request">The incoming HTTP request.</param>
    /// <param name="tokenService">The verifier token validation service.</param>
    /// <param name="workspaceId">The target workspace identifier.</param>
    /// <param name="requiredScope">The scope required by the endpoint.</param>
    /// <param name="requestedOverlayId">The optional overlay identifier targeted by the request.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="VerifierTokenAuthResult"/> containing either the validated token summary or a structured HTTP 401/403 <see cref="IResult"/>.</returns>
    public static async ValueTask<VerifierTokenAuthResult> AuthenticateAsync(
        HttpRequest request,
        IVerifierTokenService tokenService,
        Guid workspaceId,
        string requiredScope,
        Guid? requestedOverlayId = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(tokenService);
        ArgumentException.ThrowIfNullOrWhiteSpace(requiredScope);

        string? rawToken = ExtractToken(request);
        VerifierTokenValidationResult validation = await tokenService
            .ValidateTokenAsync(workspaceId, rawToken, requiredScope, requestedOverlayId, cancellationToken)
            .ConfigureAwait(false);

        if (validation.IsValid)
        {
            return new VerifierTokenAuthResult(true, validation, null);
        }

        IResult failureResult = ToFailureResult(validation, requiredScope);
        return new VerifierTokenAuthResult(false, validation, failureResult);
    }

    /// <summary>
    /// Authenticates an HTTP request using a root-scoped personal access token (<c>sa_rt_...</c>)
    /// from <c>Authorization: Bearer</c> or <see cref="TokenHeaderName"/>.
    /// </summary>
    /// <param name="httpContext">The current HTTP context.</param>
    /// <param name="tokenService">The verifier token service, or <see langword="null"/> when unavailable.</param>
    /// <param name="requiredScope">The required root-only scope constant.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="RootVerifierTokenAuthResult"/> containing either the validated root token summary or a structured HTTP 401, 403, or 503 <see cref="IResult"/>.</returns>
    public static async ValueTask<RootVerifierTokenAuthResult> AuthenticateRootAsync(
        HttpContext httpContext,
        IVerifierTokenService? tokenService,
        string requiredScope,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(httpContext);
        ArgumentException.ThrowIfNullOrWhiteSpace(requiredScope);

        if (tokenService is null)
        {
            RootVerifierTokenValidationResult unavailable = new(
                VerifierTokenValidationStatus.MissingOrInvalid,
                ErrorMessage: "Verifier token service is unavailable.");
            IResult unavailableResult = Results.Json(
                new VerifierTokenAuthErrorResponse(
                    Error: "service_unavailable",
                    Code: "verifier_token_service_unavailable",
                    Message: unavailable.ErrorMessage!),
                statusCode: StatusCodes.Status503ServiceUnavailable);
            return new RootVerifierTokenAuthResult(false, unavailable, unavailableResult);
        }

        string? rawToken = ExtractToken(httpContext.Request);
        RootVerifierTokenValidationResult validation = await tokenService
            .ValidateRootTokenAsync(rawToken, requiredScope, cancellationToken)
            .ConfigureAwait(false);

        if (validation.IsValid)
        {
            return new RootVerifierTokenAuthResult(true, validation, null);
        }

        IResult failureResult = BuildFailureResult(validation.Status, validation.ErrorMessage, requiredScope, "Root API token");
        return new RootVerifierTokenAuthResult(false, validation, failureResult);
    }

    /// <summary>
    /// Maps a failed <see cref="VerifierTokenValidationResult"/> to a structured HTTP 401 or 403 <see cref="IResult"/>.
    /// </summary>
    /// <param name="validation">The failed validation result.</param>
    /// <param name="requiredScope">The required scope string for diagnostic context.</param>
    /// <returns>A structured JSON HTTP error <see cref="IResult"/>.</returns>
    public static IResult ToFailureResult(VerifierTokenValidationResult validation, string requiredScope)
    {
        ArgumentNullException.ThrowIfNull(validation);
        return BuildFailureResult(validation.Status, validation.ErrorMessage, requiredScope, "Verifier token");
    }

    /// <summary>
    /// Maps a non-valid <see cref="VerifierTokenValidationStatus"/> to a structured JSON HTTP 401 or 403 <see cref="IResult"/>.
    /// </summary>
    /// <param name="status">The validation outcome status.</param>
    /// <param name="errorMessage">Optional error message from token validation.</param>
    /// <param name="requiredScope">The required scope string for diagnostic context.</param>
    /// <param name="tokenLabel">The human-readable token kind used in fallback messages.</param>
    /// <returns>A structured JSON HTTP error <see cref="IResult"/>.</returns>
    private static IResult BuildFailureResult(
        VerifierTokenValidationStatus status,
        string? errorMessage,
        string requiredScope,
        string tokenLabel) =>
        status switch
        {
            VerifierTokenValidationStatus.Expired => Results.Json(
                new VerifierTokenAuthErrorResponse(
                    Error: "unauthorized",
                    Code: "token_expired",
                    Message: errorMessage ?? $"{tokenLabel} has expired."),
                statusCode: StatusCodes.Status401Unauthorized),

            VerifierTokenValidationStatus.InsufficientScope => Results.Json(
                new VerifierTokenAuthErrorResponse(
                    Error: "forbidden",
                    Code: "insufficient_scope",
                    Message: errorMessage ?? $"{tokenLabel} lacks required scope '{requiredScope}'."),
                statusCode: StatusCodes.Status403Forbidden),

            VerifierTokenValidationStatus.OverlayMismatch => Results.Json(
                new VerifierTokenAuthErrorResponse(
                    Error: "forbidden",
                    Code: "overlay_mismatch",
                    Message: errorMessage ?? $"{tokenLabel} is bound to a different overlay."),
                statusCode: StatusCodes.Status403Forbidden),
            VerifierTokenValidationStatus.Valid => throw new ArgumentException("Cannot create failure result for a valid validation result.", nameof(status)),
            VerifierTokenValidationStatus.MissingOrInvalid or _ => Results.Json(
                new VerifierTokenAuthErrorResponse(
                    Error: "unauthorized",
                    Code: "missing_or_invalid_token",
                    Message: errorMessage ?? $"{tokenLabel} is missing or invalid."),
                statusCode: StatusCodes.Status401Unauthorized),
        };

    /// <summary>
    /// Structured JSON error payload returned on verifier token authentication or authorization failure.
    /// </summary>
    /// <param name="Error">The HTTP error category (<c>unauthorized</c> or <c>forbidden</c>).</param>
    /// <param name="Code">A machine-readable error code.</param>
    /// <param name="Message">A human-readable failure description.</param>
    private sealed record VerifierTokenAuthErrorResponse(
        string Error,
        string Code,
        string Message);
}
