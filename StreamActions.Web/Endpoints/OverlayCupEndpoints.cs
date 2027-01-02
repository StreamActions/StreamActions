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
using StreamActions.Core.Overlays;
using StreamActions.Web.Security;
using System.Diagnostics.CodeAnalysis;
using System.Text.Json;

namespace StreamActions.Web.Endpoints;

/// <summary>
/// Minimal API endpoints for Bits Cup token drops (<c>POST /api/v1/workspaces/{workspaceId}/overlays/cups/{cupSlugOrId}/drop</c>
/// using <see cref="VerifierTokenScopes.ApiOverlaysCupDrop"/>) and panel-authenticated cup listing and clearing.
/// </summary>
internal static class OverlayCupEndpoints
{
    /// <summary>
    /// Maps external verifier-token and panel-authenticated Bits Cup endpoints.
    /// </summary>
    /// <param name="endpoints">The endpoint route builder.</param>
    /// <returns>The configured <see cref="IEndpointRouteBuilder"/>.</returns>
    internal static IEndpointRouteBuilder MapOverlayCupEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        _ = endpoints.MapPost(
                "/api/v1/workspaces/{workspaceId:guid}/overlays/cups/{cupSlugOrId}/drop",
                HandleExternalDropAsync)
            .DisableAntiforgery()
            .RequireRateLimiting(RateLimitPolicyNames.ApiVerifier);

        _ = endpoints.MapGet(
                "/api/workspaces/{workspaceId:guid}/overlays/cups",
                HandlePanelListAsync)
            .RequireAuthorization(AuthClaims.PanelAuthenticatedPolicy);

        _ = endpoints.MapPost(
                "/api/workspaces/{workspaceId:guid}/overlays/cups/{cupSlugOrId}/clear",
                HandlePanelClearAsync)
            .RequireAuthorization(AuthClaims.PanelAuthenticatedPolicy);

        return endpoints;
    }

    /// <summary>
    /// Authenticates a scoped verifier token (<see cref="VerifierTokenScopes.ApiOverlaysCupDrop"/>),
    /// rejects arbitrary external image URLs, and drops validated tokens into the target physics cup.
    /// </summary>
    private static async Task<IResult> HandleExternalDropAsync(
        Guid workspaceId,
        string cupSlugOrId,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        VerifierTokenAuthResult auth = await VerifierTokenEndpointAuth
            .AuthenticateAsync(
                httpContext,
                workspaceId,
                VerifierTokenScopes.ApiOverlaysCupDrop,
                cancellationToken: cancellationToken)
            .ConfigureAwait(false);
        if (!auth.IsAuthenticated)
        {
            return auth.FailureResult!;
        }

        if (string.IsNullOrWhiteSpace(cupSlugOrId))
        {
            return Results.BadRequest(new CupEndpointErrorResponse(
                Error: "invalid_cup_slug",
                Message: "Cup slug or identifier is required."));
        }

        OverlayCupDropBody? body;
        try
        {
            body = await httpContext.Request
                .ReadFromJsonAsync<OverlayCupDropBody>(OverlayJson.Default, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (JsonException)
        {
            return Results.BadRequest(new CupEndpointErrorResponse(
                Error: "invalid_json",
                Message: "Request body must be valid JSON."));
        }

        if (body is null)
        {
            return Results.BadRequest(new CupEndpointErrorResponse(
                Error: "invalid_body",
                Message: "Request body is required."));
        }

        if (!string.IsNullOrWhiteSpace(body.ImageUrl))
        {
            return Results.BadRequest(new CupEndpointErrorResponse(
                Error: "external_image_url_forbidden",
                Message: "Arbitrary external image URLs are forbidden; specify a workspace mediaAssetId or registered providerIconKey."));
        }

        List<CupTokenVisual> tokens = [];
        if (body.Tokens is { Count: > 0 })
        {
            foreach (OverlayCupTokenInput item in body.Tokens)
            {
                if (!string.IsNullOrWhiteSpace(item.ImageUrl)
                    || OverlayCupIconRegistry.LooksLikeUnsafeOrExternalUrl(item.ProviderIconKey))
                {
                    return Results.BadRequest(new CupEndpointErrorResponse(
                        Error: "external_image_url_forbidden",
                        Message: "Arbitrary external image URLs are forbidden; specify a workspace mediaAssetId or registered providerIconKey."));
                }

                tokens.Add(new CupTokenVisual(
                    MediaAssetId: item.MediaAssetId,
                    ProviderIconKey: item.ProviderIconKey,
                    Label: item.Label,
                    SizePx: item.SizePx,
                    TintColor: item.TintColor));
            }
        }
        else if (body.MediaAssetId.HasValue || !string.IsNullOrWhiteSpace(body.ProviderIconKey))
        {
            if (OverlayCupIconRegistry.LooksLikeUnsafeOrExternalUrl(body.ProviderIconKey))
            {
                return Results.BadRequest(new CupEndpointErrorResponse(
                    Error: "external_image_url_forbidden",
                    Message: "Arbitrary external image URLs are forbidden; specify a workspace mediaAssetId or registered providerIconKey."));
            }

            int count = Math.Clamp(body.Count ?? 1, 1, 250);
            CupTokenVisual visual = new(
                MediaAssetId: body.MediaAssetId,
                ProviderIconKey: body.ProviderIconKey,
                Label: body.Label,
                SizePx: body.SizePx,
                TintColor: body.TintColor);
            for (int i = 0; i < count; i++)
            {
                tokens.Add(visual);
            }
        }
        else
        {
            return Results.BadRequest(new CupEndpointErrorResponse(
                Error: "tokens_required",
                Message: "At least one token with a valid mediaAssetId or registered providerIconKey is required."));
        }

        IOverlayCupService? cupService = httpContext.RequestServices.GetService<IOverlayCupService>();
        if (cupService is null)
        {
            return Results.Json(
                new CupEndpointErrorResponse(
                    Error: "service_unavailable",
                    Message: "Overlay cup service is unavailable."),
                statusCode: StatusCodes.Status503ServiceUnavailable);
        }

        CupDropResult result = await cupService
            .DropTokensAsync(
                new CupDropRequest(
                    WorkspaceId: workspaceId,
                    CupSlugOrId: cupSlugOrId,
                    Tokens: tokens.AsReadOnly(),
                    ActorDisplayName: body.ActorDisplayName,
                    Amount: body.Amount,
                    SourcePlatform: body.SourcePlatform,
                    IsTest: body.IsTest,
                    MaxTokensPerDropOverride: body.MaxTokensPerDropOverride),
                cancellationToken)
            .ConfigureAwait(false);

        return result.Accepted
            ? Results.Ok(result)
            : Results.BadRequest(new CupEndpointErrorResponse(
                Error: "cup_drop_rejected",
                Message: result.RejectionReason ?? "Cup drop was rejected."));
    }

    /// <summary>
    /// Lists all persisted overlay physics cups for <paramref name="workspaceId"/>.
    /// </summary>
    private static async Task<IResult> HandlePanelListAsync(
        Guid workspaceId,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        IResult? authFailure = await OverlayEndpoints.AuthorizeWorkspaceAsync(
            httpContext,
            workspaceId,
            [BuiltInPermissionKeys.FeatureOverlays, BuiltInPermissionKeys.UiOverlaysView],
            requiredAnyPermissions: null,
            cancellationToken).ConfigureAwait(false);
        if (authFailure is not null)
        {
            return authFailure;
        }

        IOverlayCupService? cupService = httpContext.RequestServices.GetService<IOverlayCupService>();
        if (cupService is null)
        {
            return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
        }

        IReadOnlyList<CupStateSnapshot> cups = await cupService.ListCupsAsync(workspaceId, cancellationToken).ConfigureAwait(false);
        return Results.Ok(new { cups });
    }

    /// <summary>
    /// Clears all persisted active tokens from the specified cup in <paramref name="workspaceId"/>.
    /// </summary>
    private static async Task<IResult> HandlePanelClearAsync(
        Guid workspaceId,
        string cupSlugOrId,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        IResult? authFailure = await OverlayEndpoints.AuthorizeWorkspaceAsync(
            httpContext,
            workspaceId,
            [BuiltInPermissionKeys.FeatureOverlays],
            requiredAnyPermissions: [BuiltInPermissionKeys.UiOverlaysEdit, BuiltInPermissionKeys.UiOverlaysPanic],
            cancellationToken).ConfigureAwait(false);
        if (authFailure is not null)
        {
            return authFailure;
        }

        IOverlayCupService? cupService = httpContext.RequestServices.GetService<IOverlayCupService>();
        if (cupService is null)
        {
            return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
        }

        CupStateSnapshot? cleared = await cupService.ClearCupAsync(workspaceId, cupSlugOrId, cancellationToken).ConfigureAwait(false);
        return cleared is null ? Results.NotFound() : Results.Ok(cleared);
    }

    /// <summary>
    /// JSON request body accepted by <c>POST /api/v1/workspaces/{workspaceId}/overlays/cups/{cupSlugOrId}/drop</c>.
    /// </summary>
    /// <param name="Tokens">Optional array of token visuals to drop.</param>
    /// <param name="MediaAssetId">Convenience single-token workspace Media VFS asset identifier.</param>
    /// <param name="ProviderIconKey">Convenience single-token registered provider icon key.</param>
    /// <param name="ImageUrl">Rejected if supplied; external image URLs are never permitted.</param>
    /// <param name="Count">Convenience repeat count when using top-level <paramref name="MediaAssetId"/> or <paramref name="ProviderIconKey"/>.</param>
    /// <param name="Label">Optional token display label.</param>
    /// <param name="SizePx">Optional token diameter in pixels.</param>
    /// <param name="TintColor">Optional hex tint color.</param>
    /// <param name="ActorDisplayName">Optional actor display name.</param>
    /// <param name="Amount">Optional numeric event amount.</param>
    /// <param name="SourcePlatform">Optional originating platform identifier.</param>
    /// <param name="IsTest">Whether the drop is an isolated synthetic test.</param>
    /// <param name="MaxTokensPerDropOverride">Optional token cap override.</param>
    [SuppressMessage("Design", "CA1054:URI-like parameters should not be strings", Justification = "Explicitly captures any untrusted URL string field sent by external callers so it can be rejected with 400 Bad Request.")]
    private sealed record OverlayCupDropBody(
        IReadOnlyList<OverlayCupTokenInput>? Tokens = null,
        Guid? MediaAssetId = null,
        string? ProviderIconKey = null,
        string? ImageUrl = null,
        int? Count = null,
        string? Label = null,
        int? SizePx = null,
        string? TintColor = null,
        string? ActorDisplayName = null,
        decimal? Amount = null,
        string? SourcePlatform = null,
        bool IsTest = false,
        int? MaxTokensPerDropOverride = null);

    /// <summary>
    /// Individual token entry in <see cref="OverlayCupDropBody.Tokens"/>.
    /// </summary>
    /// <param name="MediaAssetId">Optional workspace Media VFS asset identifier.</param>
    /// <param name="ProviderIconKey">Optional registered provider icon key.</param>
    /// <param name="ImageUrl">Rejected if supplied; external image URLs are never permitted.</param>
    /// <param name="Label">Optional display label.</param>
    /// <param name="SizePx">Optional diameter in pixels.</param>
    /// <param name="TintColor">Optional hex tint color.</param>
    [SuppressMessage("Design", "CA1054:URI-like parameters should not be strings", Justification = "Explicitly captures any untrusted URL string field sent by external callers so it can be rejected with 400 Bad Request.")]
    private sealed record OverlayCupTokenInput(
        Guid? MediaAssetId = null,
        string? ProviderIconKey = null,
        string? ImageUrl = null,
        string? Label = null,
        int? SizePx = null,
        string? TintColor = null);

    /// <summary>
    /// Structured JSON error payload returned by cup endpoints.
    /// </summary>
    /// <param name="Error">Machine-readable error code.</param>
    /// <param name="Message">Human-readable diagnostic message.</param>
    private sealed record CupEndpointErrorResponse(
        string Error,
        string Message);
}
