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
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.DependencyInjection;
using StreamActions.Core.Auth;
using StreamActions.Core.Entities.Auth;
using StreamActions.Core.Entities.Features;
using StreamActions.Core.Entities.Workspaces;
using StreamActions.Core.Overlays;
using StreamActions.Core.Security;
using StreamActions.Core.Workspaces;
using StreamActions.Web.Hubs;
using StreamActions.Web.Overlays;
using StreamActions.Web.Security;
using System.Diagnostics.CodeAnalysis;
using System.Net;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace StreamActions.Web.Endpoints;

/// <summary>
/// Minimal API endpoints for the standalone browser-source overlay renderer (<c>/overlay/{overlayId}</c>),
/// short-lived media session cookie exchange, hardened media asset delivery, dynamic CSS serving,
/// and panel-authenticated overlay CRUD, duplication, import/export, and synthetic live test dispatch.
/// </summary>
internal static class OverlayEndpoints
{
    /// <summary>
    /// Maximum accepted byte length for overlay import JSON request bodies (4 MiB).
    /// </summary>
    private const int _maxImportJsonBytes = 4 * 1024 * 1024;

    /// <summary>
    /// Synthetic viewer names used when generating randomized test alerts.
    /// </summary>
    private static readonly string[] _testActorNames =
    [
        "StreamSupporter",
        "PixelPatron",
        "ArcadeViewer",
        "NightOwlFan",
        "CozyChatter",
    ];

    /// <summary>
    /// Synthetic event categories used when generating randomized test alerts.
    /// </summary>
    private static readonly string[] _testCategories =
    [
        "follow",
        "subscribe",
        "cheer",
        "raid",
    ];

    /// <summary>
    /// Maps standalone overlay renderer routes and panel-authenticated overlay management REST endpoints.
    /// </summary>
    /// <param name="endpoints">The endpoint route builder.</param>
    /// <returns>The configured <see cref="IEndpointRouteBuilder"/>.</returns>
    internal static IEndpointRouteBuilder MapOverlayEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        _ = endpoints.MapGet("/overlay/{overlayId:guid}", HandleRenderPageAsync)
            .AllowAnonymous()
            .RequireRateLimiting(RateLimitPolicyNames.PublicOverlay);

        _ = endpoints.MapPost("/overlay/{overlayId:guid}/session", HandleExchangeSessionAsync)
            .AllowAnonymous()
            .DisableAntiforgery()
            .RequireRateLimiting(RateLimitPolicyNames.PublicOverlay);

        _ = endpoints.MapGet("/overlay/{overlayId:guid}/media/{assetId:guid}", HandleGetOverlayMediaAsync)
            .AllowAnonymous()
            .RequireRateLimiting(RateLimitPolicyNames.PublicOverlay);

        _ = endpoints.MapGet("/overlay/{overlayId:guid}/styles.css", HandleGetOverlayStylesAsync)
            .AllowAnonymous()
            .RequireRateLimiting(RateLimitPolicyNames.PublicOverlay);

        _ = endpoints.MapGet("/api/workspaces/{workspaceId:guid}/overlays", HandleListAsync)
            .RequireAuthorization(AuthClaims.PanelAuthenticatedPolicy);

        _ = endpoints.MapPost("/api/workspaces/{workspaceId:guid}/overlays", HandleCreateAsync)
            .RequireAuthorization(AuthClaims.PanelAuthenticatedPolicy);

        _ = endpoints.MapGet("/api/workspaces/{workspaceId:guid}/overlays/{overlayId:guid}", HandleGetAsync)
            .RequireAuthorization(AuthClaims.PanelAuthenticatedPolicy);

        _ = endpoints.MapPut("/api/workspaces/{workspaceId:guid}/overlays/{overlayId:guid}", HandleUpdateAsync)
            .RequireAuthorization(AuthClaims.PanelAuthenticatedPolicy);

        _ = endpoints.MapDelete("/api/workspaces/{workspaceId:guid}/overlays/{overlayId:guid}", HandleDeleteAsync)
            .RequireAuthorization(AuthClaims.PanelAuthenticatedPolicy);

        _ = endpoints.MapPost("/api/workspaces/{workspaceId:guid}/overlays/{overlayId:guid}/duplicate", HandleDuplicateAsync)
            .RequireAuthorization(AuthClaims.PanelAuthenticatedPolicy);

        _ = endpoints.MapGet("/api/workspaces/{workspaceId:guid}/overlays/{overlayId:guid}/export", HandleExportAsync)
            .RequireAuthorization(AuthClaims.PanelAuthenticatedPolicy);

        _ = endpoints.MapPost("/api/workspaces/{workspaceId:guid}/overlays/import", HandleImportAsync)
            .RequireAuthorization(AuthClaims.PanelAuthenticatedPolicy);

        _ = endpoints.MapPost("/api/workspaces/{workspaceId:guid}/overlays/{overlayId:guid}/test", HandleTestAlertAsync)
            .RequireAuthorization(AuthClaims.PanelAuthenticatedPolicy);

        return endpoints;
    }

    /// <summary>
    /// Serves the standalone pure-HTML browser-source renderer shell at <c>GET /overlay/{overlayId}</c>
    /// with dynamic per-overlay CSP and workspace <c>BotCulture</c> / <c>TimeZoneId</c> localization metadata.
    /// </summary>
    /// <param name="overlayId">The overlay identifier.</param>
    /// <param name="httpContext">The current HTTP context.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The standalone HTML document or 404 Not Found.</returns>
    private static async Task<IResult> HandleRenderPageAsync(
        Guid overlayId,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        (WorkspaceOverlay Overlay, Workspace? Workspace)? resolved = await OverlayResolverHelper
            .ResolveOverlayByIdAsync(httpContext.RequestServices, overlayId, cancellationToken)
            .ConfigureAwait(false);
        if (resolved is null)
        {
            return Results.NotFound();
        }

        (WorkspaceOverlay overlay, Workspace? workspace) = resolved.Value;
        bool externalFontsGranted = await OverlayResolverHelper
            .IsExternalFontsGrantedAsync(httpContext.RequestServices, overlay.WorkspaceId, workspace, cancellationToken)
            .ConfigureAwait(false);

        OverlayCspBuilder cspBuilder = httpContext.RequestServices.GetService<OverlayCspBuilder>() ?? new OverlayCspBuilder();
        string csp = cspBuilder.Build(overlay, externalFontsGranted);
        httpContext.Response.Headers.ContentSecurityPolicy = csp;
        httpContext.Response.Headers.XContentTypeOptions = "nosniff";
        httpContext.Response.Headers.CacheControl = "no-store";

        (string botCulture, string direction, string timeZoneId) = OverlayResolverHelper.ResolveLocalization(workspace);
        string encodedTitle = WebUtility.HtmlEncode(string.IsNullOrWhiteSpace(overlay.Name) ? "StreamActions Overlay" : overlay.Name);
        string encodedCulture = WebUtility.HtmlEncode(botCulture);
        string encodedTimeZone = WebUtility.HtmlEncode(timeZoneId);

        StringBuilder fontLinks = new();
        if (externalFontsGranted)
        {
            foreach (string rawFontUrl in OverlayCspBuilder.DeserializeExternalFontUrls(overlay.ExternalFontUrlsJson))
            {
                if (Uri.TryCreate(rawFontUrl, UriKind.Absolute, out Uri? fontUri)
                    && string.Equals(fontUri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)
                    && string.Equals(fontUri.Host, "fonts.googleapis.com", StringComparison.OrdinalIgnoreCase))
                {
                    _ = fontLinks.Append("    <link rel=\"stylesheet\" href=\"")
                        .Append(WebUtility.HtmlEncode(fontUri.AbsoluteUri))
                        .AppendLine("\" />");
                }
            }
        }

        string html = $$"""
            <!DOCTYPE html>
            <html lang="{{encodedCulture}}" dir="{{direction}}">
            <head>
                <meta charset="utf-8" />
                <meta name="viewport" content="width=device-width, initial-scale=1.0" />
                <meta name="overlay-id" content="{{overlay.Id:D}}" />
                <meta name="workspace-id" content="{{overlay.WorkspaceId:D}}" />
                <meta name="bot-culture" content="{{encodedCulture}}" />
                <meta name="time-zone" content="{{encodedTimeZone}}" />
                <title>{{encodedTitle}}</title>
                <link rel="stylesheet" href="/css/overlay-fonts.css" />
                <link rel="stylesheet" href="/css/overlay-renderer.css" />
                <link rel="stylesheet" href="/overlay/{{overlay.Id:D}}/styles.css" />
            {{fontLinks}}
            </head>
            <body class="sa-overlay-body">
                <main id="overlay-root" class="sa-overlay-root" data-overlay-id="{{overlay.Id:D}}" data-workspace-id="{{overlay.WorkspaceId:D}}"></main>
                <button id="overlay-unmute-banner" class="sa-overlay-unmute-banner" type="button" hidden>Click to unmute overlay audio</button>
                <script src="/js/overlay-signalr.js"></script>
                <script src="/js/overlay-cup-physics.js"></script>
                <script src="/js/overlay-renderer.js"></script>
            </body>
            </html>
            """;

        return Results.Content(html, "text/html; charset=utf-8");
    }

    /// <summary>
    /// Exchanges a verifier token (from <c>Authorization: Bearer</c> or JSON body) for a short-lived
    /// overlay-scoped <c>HttpOnly</c> <c>StreamActions.OverlaySession</c> cookie.
    /// </summary>
    /// <param name="overlayId">The target overlay identifier.</param>
    /// <param name="httpContext">The current HTTP context.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>200 OK with cookie and expiration metadata, or 401/403/404 on failure.</returns>
    private static async Task<IResult> HandleExchangeSessionAsync(
        Guid overlayId,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        (WorkspaceOverlay Overlay, Workspace? Workspace)? resolved = await OverlayResolverHelper
            .ResolveOverlayByIdAsync(httpContext.RequestServices, overlayId, cancellationToken)
            .ConfigureAwait(false);
        if (resolved is null)
        {
            return Results.NotFound();
        }

        WorkspaceOverlay overlay = resolved.Value.Overlay;
        IVerifierTokenService? tokenService = httpContext.RequestServices.GetService<IVerifierTokenService>();
        OverlaySessionCookieService? cookieService = httpContext.RequestServices.GetService<OverlaySessionCookieService>();
        if (tokenService is null || cookieService is null)
        {
            return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
        }

        // Never read verifier tokens from query string parameters.
        string? rawToken = VerifierTokenEndpointAuth.ExtractToken(httpContext.Request);
        if (string.IsNullOrWhiteSpace(rawToken))
        {
            OverlaySessionExchangeBody? body = await TryReadJsonAsync<OverlaySessionExchangeBody>(httpContext.Request, cancellationToken)
                .ConfigureAwait(false);
            rawToken = body?.Token;
        }

        VerifierTokenValidationResult validation = await tokenService
            .ValidateTokenAsync(
                overlay.WorkspaceId,
                rawToken,
                VerifierTokenScopes.OverlayView,
                overlay.Id,
                cancellationToken)
            .ConfigureAwait(false);

        if (!validation.IsValid || validation.Token is null)
        {
            return VerifierTokenEndpointAuth.ToFailureResult(validation, VerifierTokenScopes.OverlayView);
        }

        (string protectedValue, DateTimeOffset expiresAtUtc) = cookieService.CreateSessionCookie(
            overlay.Id,
            overlay.WorkspaceId,
            validation.Token.Id);

        OverlaySessionCookieService.AppendCookie(
            httpContext.Response,
            protectedValue,
            expiresAtUtc,
            httpContext.Request.IsHttps);

        return Results.Ok(new
        {
            ok = true,
            overlayId = overlay.Id,
            expiresAtUtc,
        });
    }

    /// <summary>
    /// Serves a workspace Media VFS asset to an overlay renderer authenticated by <c>StreamActions.OverlaySession</c> cookie.
    /// </summary>
    /// <param name="overlayId">The overlay identifier.</param>
    /// <param name="assetId">The media asset identifier.</param>
    /// <param name="httpContext">The current HTTP context.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The media stream with <c>nosniff</c>, <c>ETag</c>, and immutable cache headers, or 401/403/404.</returns>
    [SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope", Justification = "Results.Stream disposes the opened blob stream when response streaming finishes.")]
    private static async Task<IResult> HandleGetOverlayMediaAsync(
        Guid overlayId,
        Guid assetId,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        OverlaySessionCookieService? cookieService = httpContext.RequestServices.GetService<OverlaySessionCookieService>();
        if (cookieService is null)
        {
            return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
        }

        OverlaySessionCookiePayload? payload = cookieService.ReadFromRequest(httpContext.Request, expectedOverlayId: null);
        if (payload is null)
        {
            return Results.Unauthorized();
        }

        if (payload.OverlayId != overlayId)
        {
            return Results.Json(
                new { error = "Overlay session cookie is bound to a different overlay." },
                statusCode: StatusCodes.Status403Forbidden);
        }

        IWorkspaceMediaAssetService? mediaService = httpContext.RequestServices.GetService<IWorkspaceMediaAssetService>();
        IMediaBlobStore? blobStore = httpContext.RequestServices.GetService<IMediaBlobStore>();
        if (mediaService is null || blobStore is null)
        {
            return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
        }

        WorkspaceMediaAsset? asset = await mediaService
            .GetByIdAsync(payload.WorkspaceId, assetId, cancellationToken)
            .ConfigureAwait(false);
        if (asset is null)
        {
            return Results.NotFound();
        }

        string etagValue = $"\"{asset.Sha256}\"";
        httpContext.Response.Headers.XContentTypeOptions = "nosniff";
        httpContext.Response.Headers.ETag = etagValue;
        httpContext.Response.Headers.CacheControl = "private, max-age=31536000, immutable";

        string? ifNoneMatch = httpContext.Request.Headers.IfNoneMatch.FirstOrDefault();
        if (!string.IsNullOrWhiteSpace(ifNoneMatch)
            && (string.Equals(ifNoneMatch.Trim(), etagValue, StringComparison.Ordinal)
                || string.Equals(ifNoneMatch.Trim(), "*", StringComparison.Ordinal)))
        {
            return Results.StatusCode(StatusCodes.Status304NotModified);
        }

        Stream? blobStream = await blobStore
            .OpenReadAsync(payload.WorkspaceId, asset.Sha256, cancellationToken)
            .ConfigureAwait(false);
        return blobStream is null ? Results.NotFound() : Results.Stream(blobStream, contentType: asset.MimeType);
    }

    /// <summary>
    /// Serves sanitized canvas and component-scoped CSS for <paramref name="overlayId"/>.
    /// </summary>
    /// <param name="overlayId">The overlay identifier.</param>
    /// <param name="httpContext">The current HTTP context.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The sanitized stylesheet text or 404 Not Found.</returns>
    private static async Task<IResult> HandleGetOverlayStylesAsync(
        Guid overlayId,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        (WorkspaceOverlay Overlay, Workspace? Workspace)? resolved = await OverlayResolverHelper
            .ResolveOverlayByIdAsync(httpContext.RequestServices, overlayId, cancellationToken)
            .ConfigureAwait(false);
        if (resolved is null)
        {
            return Results.NotFound();
        }

        (WorkspaceOverlay overlay, Workspace? workspace) = resolved.Value;
        bool externalFontsGranted = await OverlayResolverHelper
            .IsExternalFontsGrantedAsync(httpContext.RequestServices, overlay.WorkspaceId, workspace, cancellationToken)
            .ConfigureAwait(false);

        OverlayCssSanitizer sanitizer = httpContext.RequestServices.GetService<OverlayCssSanitizer>() ?? new OverlayCssSanitizer();
        StringBuilder cssBuilder = new();

        if (!string.IsNullOrWhiteSpace(overlay.CustomCss))
        {
            CssSanitizationResult canvasResult = sanitizer.SanitizeCanvasCss(overlay.CustomCss, externalFontsGranted);
            if (!string.IsNullOrWhiteSpace(canvasResult.SanitizedCss))
            {
                _ = cssBuilder.AppendLine(canvasResult.SanitizedCss);
            }
        }

        OverlayDefinitionDocument definition;
        try
        {
            definition = OverlayJson.DeserializeDefinition(overlay.DefinitionJson);
        }
        catch (JsonException)
        {
            definition = new OverlayDefinitionDocument();
        }

        foreach (OverlayComponentDefinition component in definition.Components)
        {
            if (component.Id == Guid.Empty || string.IsNullOrWhiteSpace(component.CustomCss))
            {
                continue;
            }

            CssSanitizationResult componentResult = sanitizer.SanitizeAndScopeComponentCss(
                component.Id,
                component.CustomCss,
                externalFontsGranted);
            if (!string.IsNullOrWhiteSpace(componentResult.SanitizedCss))
            {
                _ = cssBuilder.AppendLine(componentResult.SanitizedCss);
            }
        }

        httpContext.Response.Headers.XContentTypeOptions = "nosniff";
        httpContext.Response.Headers.CacheControl = "private, no-cache";
        return Results.Content(cssBuilder.ToString(), "text/css; charset=utf-8");
    }

    /// <summary>
    /// Lists all overlays for <paramref name="workspaceId"/> including live visible renderer counts.
    /// </summary>
    private static async Task<IResult> HandleListAsync(
        Guid workspaceId,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        IResult? authFailure = await AuthorizeWorkspaceAsync(
            httpContext,
            workspaceId,
            [BuiltInPermissionKeys.FeatureOverlays, BuiltInPermissionKeys.UiOverlaysView],
            requiredAnyPermissions: null,
            cancellationToken).ConfigureAwait(false);
        if (authFailure is not null)
        {
            return authFailure;
        }

        IWorkspaceOverlayService? overlayService = httpContext.RequestServices.GetService<IWorkspaceOverlayService>();
        if (overlayService is null)
        {
            return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
        }

        IOverlayPresenceTracker? presenceTracker = httpContext.RequestServices.GetService<IOverlayPresenceTracker>();
        IReadOnlyList<WorkspaceOverlay> overlays = await overlayService.ListAsync(workspaceId, cancellationToken).ConfigureAwait(false);

        return Results.Ok(new
        {
            overlays = overlays.Select(o => ToOverlayResponseDto(
                o,
                presenceTracker?.GetVisibleRendererCount(workspaceId, o.Id) ?? 0)).ToArray(),
        });
    }

    /// <summary>
    /// Creates a new overlay in <paramref name="workspaceId"/>.
    /// </summary>
    private static async Task<IResult> HandleCreateAsync(
        Guid workspaceId,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        OverlayUpsertPayload? body = await TryReadJsonAsync<OverlayUpsertPayload>(httpContext.Request, cancellationToken)
            .ConfigureAwait(false);
        if (body is null)
        {
            return Results.BadRequest(new { error = "Request body must be a valid JSON overlay payload." });
        }

        bool hasCustomCss = ContainsAnyCustomCss(body.CustomCss, body.Definition);
        List<string> requiredAll = [BuiltInPermissionKeys.FeatureOverlays, BuiltInPermissionKeys.UiOverlaysEdit];
        if (hasCustomCss)
        {
            requiredAll.Add(BuiltInPermissionKeys.UiOverlaysCss);
            requiredAll.Add(BuiltInPermissionKeys.FeatureOverlaysCustomCss);
        }

        IResult? authFailure = await AuthorizeWorkspaceAsync(
            httpContext,
            workspaceId,
            requiredAll,
            requiredAnyPermissions: null,
            cancellationToken).ConfigureAwait(false);
        if (authFailure is not null)
        {
            return authFailure;
        }

        IWorkspaceOverlayService? overlayService = httpContext.RequestServices.GetService<IWorkspaceOverlayService>();
        if (overlayService is null)
        {
            return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
        }

        bool allowExternalFonts = await OverlayResolverHelper
            .IsExternalFontsGrantedAsync(httpContext.RequestServices, workspaceId, workspace: null, cancellationToken)
            .ConfigureAwait(false);

        OverlayCreateRequest createRequest = new(
            WorkspaceId: workspaceId,
            Name: body.Name ?? string.Empty,
            Slug: body.Slug,
            Width: body.Width ?? 1920,
            Height: body.Height ?? 1080,
            ScalingMode: body.ScalingMode ?? OverlayScalingMode.ProportionalFit,
            Definition: body.Definition,
            CustomCss: body.CustomCss,
            ExternalFontUrls: body.ExternalFontUrls,
            EditorReferenceAssetId: body.EditorReferenceAssetId,
            AllowExternalFonts: allowExternalFonts);

        OverlaySaveResult result = await overlayService.CreateAsync(createRequest, cancellationToken).ConfigureAwait(false);
        return ToSaveActionResult(result, workspaceId, created: true);
    }

    /// <summary>
    /// Retrieves a single overlay by <paramref name="overlayId"/> within <paramref name="workspaceId"/>.
    /// </summary>
    private static async Task<IResult> HandleGetAsync(
        Guid workspaceId,
        Guid overlayId,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        IResult? authFailure = await AuthorizeWorkspaceAsync(
            httpContext,
            workspaceId,
            [BuiltInPermissionKeys.FeatureOverlays, BuiltInPermissionKeys.UiOverlaysView],
            requiredAnyPermissions: null,
            cancellationToken).ConfigureAwait(false);
        if (authFailure is not null)
        {
            return authFailure;
        }

        IWorkspaceOverlayService? overlayService = httpContext.RequestServices.GetService<IWorkspaceOverlayService>();
        if (overlayService is null)
        {
            return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
        }

        WorkspaceOverlay? overlay = await overlayService.GetByIdAsync(workspaceId, overlayId, cancellationToken).ConfigureAwait(false);
        if (overlay is null)
        {
            return Results.NotFound();
        }

        IOverlayPresenceTracker? presenceTracker = httpContext.RequestServices.GetService<IOverlayPresenceTracker>();
        int visibleCount = presenceTracker?.GetVisibleRendererCount(workspaceId, overlayId) ?? 0;
        return Results.Ok(ToOverlayResponseDto(overlay, visibleCount));
    }

    /// <summary>
    /// Updates an existing overlay with optimistic <c>Revision</c> concurrency and broadcasts <c>OverlayUpdated</c> over <see cref="OverlayHub"/>.
    /// </summary>
    private static async Task<IResult> HandleUpdateAsync(
        Guid workspaceId,
        Guid overlayId,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        OverlayUpsertPayload? body = await TryReadJsonAsync<OverlayUpsertPayload>(httpContext.Request, cancellationToken)
            .ConfigureAwait(false);
        if (body is null)
        {
            return Results.BadRequest(new { error = "Request body must be a valid JSON overlay payload." });
        }

        IResult? baseAuthFailure = await AuthorizeWorkspaceAsync(
            httpContext,
            workspaceId,
            [BuiltInPermissionKeys.FeatureOverlays, BuiltInPermissionKeys.UiOverlaysEdit],
            requiredAnyPermissions: null,
            cancellationToken).ConfigureAwait(false);
        if (baseAuthFailure is not null)
        {
            return baseAuthFailure;
        }

        IWorkspaceOverlayService? overlayService = httpContext.RequestServices.GetService<IWorkspaceOverlayService>();
        if (overlayService is null)
        {
            return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
        }

        WorkspaceOverlay? existing = await overlayService.GetByIdAsync(workspaceId, overlayId, cancellationToken).ConfigureAwait(false);
        if (existing is null)
        {
            return Results.NotFound();
        }

        if (HasCssModification(existing, body))
        {
            IResult? cssAuthFailure = await AuthorizeWorkspaceAsync(
                httpContext,
                workspaceId,
                [BuiltInPermissionKeys.UiOverlaysCss, BuiltInPermissionKeys.FeatureOverlaysCustomCss],
                requiredAnyPermissions: null,
                cancellationToken).ConfigureAwait(false);
            if (cssAuthFailure is not null)
            {
                return cssAuthFailure;
            }
        }

        bool allowExternalFonts = await OverlayResolverHelper
            .IsExternalFontsGrantedAsync(httpContext.RequestServices, workspaceId, workspace: null, cancellationToken)
            .ConfigureAwait(false);

        int expectedRevision = body.ExpectedRevision ?? body.Revision ?? 0;
        OverlaySaveRequest saveRequest = new(
            WorkspaceId: workspaceId,
            OverlayId: overlayId,
            ExpectedRevision: expectedRevision,
            Name: body.Name ?? string.Empty,
            Slug: body.Slug,
            Width: body.Width ?? existing.Width,
            Height: body.Height ?? existing.Height,
            ScalingMode: body.ScalingMode ?? existing.ScalingMode,
            Definition: body.Definition,
            CustomCss: body.CustomCss,
            ExternalFontUrls: body.ExternalFontUrls,
            EditorReferenceAssetId: body.EditorReferenceAssetId,
            AllowExternalFonts: allowExternalFonts);

        OverlaySaveResult result = await overlayService.SaveAsync(saveRequest, cancellationToken).ConfigureAwait(false);
        if (result.Succeeded && result.Overlay is not null)
        {
            IHubContext<OverlayHub, IOverlayClient>? hubContext = httpContext.RequestServices.GetService<IHubContext<OverlayHub, IOverlayClient>>();
            if (hubContext is not null)
            {
                await hubContext.Clients
                    .Group(OverlayHub.OverlayGroupName(overlayId))
                    .OverlayUpdated(overlayId, result.Overlay.Revision)
                    .ConfigureAwait(false);
            }
        }

        return ToSaveActionResult(result, workspaceId, created: false);
    }

    /// <summary>
    /// Deletes an overlay from <paramref name="workspaceId"/>.
    /// </summary>
    private static async Task<IResult> HandleDeleteAsync(
        Guid workspaceId,
        Guid overlayId,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        IResult? authFailure = await AuthorizeWorkspaceAsync(
            httpContext,
            workspaceId,
            [BuiltInPermissionKeys.FeatureOverlays, BuiltInPermissionKeys.UiOverlaysEdit],
            requiredAnyPermissions: null,
            cancellationToken).ConfigureAwait(false);
        if (authFailure is not null)
        {
            return authFailure;
        }

        IWorkspaceOverlayService? overlayService = httpContext.RequestServices.GetService<IWorkspaceOverlayService>();
        if (overlayService is null)
        {
            return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
        }

        bool deleted = await overlayService.DeleteAsync(workspaceId, overlayId, cancellationToken).ConfigureAwait(false);
        return deleted ? Results.Ok(new { deleted = true, overlayId }) : Results.NotFound();
    }

    /// <summary>
    /// Duplicates an existing overlay within <paramref name="workspaceId"/>.
    /// </summary>
    private static async Task<IResult> HandleDuplicateAsync(
        Guid workspaceId,
        Guid overlayId,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        IResult? authFailure = await AuthorizeWorkspaceAsync(
            httpContext,
            workspaceId,
            [BuiltInPermissionKeys.FeatureOverlays, BuiltInPermissionKeys.UiOverlaysEdit],
            requiredAnyPermissions: null,
            cancellationToken).ConfigureAwait(false);
        if (authFailure is not null)
        {
            return authFailure;
        }

        IWorkspaceOverlayService? overlayService = httpContext.RequestServices.GetService<IWorkspaceOverlayService>();
        if (overlayService is null)
        {
            return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
        }

        OverlayDuplicatePayload? body = await TryReadJsonAsync<OverlayDuplicatePayload>(httpContext.Request, cancellationToken)
            .ConfigureAwait(false);
        OverlaySaveResult result = await overlayService
            .DuplicateAsync(workspaceId, overlayId, body?.Name, cancellationToken)
            .ConfigureAwait(false);
        return ToSaveActionResult(result, workspaceId, created: true);
    }

    /// <summary>
    /// Exports an overlay to its portable <see cref="OverlayExportDocument"/> JSON representation.
    /// </summary>
    private static async Task<IResult> HandleExportAsync(
        Guid workspaceId,
        Guid overlayId,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        IResult? authFailure = await AuthorizeWorkspaceAsync(
            httpContext,
            workspaceId,
            [BuiltInPermissionKeys.FeatureOverlays, BuiltInPermissionKeys.UiOverlaysView],
            requiredAnyPermissions: null,
            cancellationToken).ConfigureAwait(false);
        if (authFailure is not null)
        {
            return authFailure;
        }

        IWorkspaceOverlayService? overlayService = httpContext.RequestServices.GetService<IWorkspaceOverlayService>();
        if (overlayService is null)
        {
            return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
        }

        WorkspaceOverlay? existing = await overlayService.GetByIdAsync(workspaceId, overlayId, cancellationToken).ConfigureAwait(false);
        if (existing is null)
        {
            return Results.NotFound();
        }

        string exportJson = await overlayService.ExportJsonAsync(workspaceId, overlayId, cancellationToken).ConfigureAwait(false);
        return Results.Content(exportJson, "application/json; charset=utf-8");
    }

    /// <summary>
    /// Imports a portable <see cref="OverlayExportDocument"/> JSON payload into <paramref name="workspaceId"/>.
    /// </summary>
    private static async Task<IResult> HandleImportAsync(
        Guid workspaceId,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        IResult? authFailure = await AuthorizeWorkspaceAsync(
            httpContext,
            workspaceId,
            [BuiltInPermissionKeys.FeatureOverlays, BuiltInPermissionKeys.UiOverlaysEdit],
            requiredAnyPermissions: null,
            cancellationToken).ConfigureAwait(false);
        if (authFailure is not null)
        {
            return authFailure;
        }

        IWorkspaceOverlayService? overlayService = httpContext.RequestServices.GetService<IWorkspaceOverlayService>();
        if (overlayService is null)
        {
            return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
        }

        (bool tooLarge, string rawBody) = await BoundedHttpBodyReader
            .ReadUtf8Async(httpContext.Request, _maxImportJsonBytes, cancellationToken)
            .ConfigureAwait(false);
        if (tooLarge)
        {
            return Results.Json(
                new { error = "Import JSON body exceeds the 4 MiB limit." },
                statusCode: StatusCodes.Status413PayloadTooLarge);
        }

        if (string.IsNullOrWhiteSpace(rawBody))
        {
            return Results.BadRequest(new { error = "Import JSON body cannot be empty." });
        }

        string effectiveJson = rawBody;
        string? slugOverride = httpContext.Request.Query["slugOverride"].FirstOrDefault();

        try
        {
            using JsonDocument doc = JsonDocument.Parse(rawBody);
            if (doc.RootElement.ValueKind == JsonValueKind.Object
                && doc.RootElement.TryGetProperty("json", out JsonElement innerJson)
                && innerJson.ValueKind == JsonValueKind.String)
            {
                effectiveJson = innerJson.GetString() ?? string.Empty;
                if (string.IsNullOrWhiteSpace(slugOverride)
                    && doc.RootElement.TryGetProperty("slugOverride", out JsonElement slugProp)
                    && slugProp.ValueKind == JsonValueKind.String)
                {
                    slugOverride = slugProp.GetString();
                }
            }
        }
        catch (JsonException)
        {
            return Results.BadRequest(new { error = "Request body is not valid JSON." });
        }

        OverlaySaveResult result = await overlayService
            .ImportJsonAsync(workspaceId, effectiveJson, slugOverride, cancellationToken)
            .ConfigureAwait(false);
        return ToSaveActionResult(result, workspaceId, created: true);
    }

    /// <summary>
    /// Dispatches a randomized synthetic test alert (<c>IsTest = true</c>, zero real state mutation) directly over <see cref="OverlayHub"/>.
    /// </summary>
    private static async Task<IResult> HandleTestAlertAsync(
        Guid workspaceId,
        Guid overlayId,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        IResult? authFailure = await AuthorizeWorkspaceAsync(
            httpContext,
            workspaceId,
            [BuiltInPermissionKeys.FeatureOverlays],
            [BuiltInPermissionKeys.UiOverlaysEdit, BuiltInPermissionKeys.UiOverlaysPanic],
            cancellationToken).ConfigureAwait(false);
        if (authFailure is not null)
        {
            return authFailure;
        }

        IWorkspaceOverlayService? overlayService = httpContext.RequestServices.GetService<IWorkspaceOverlayService>();
        if (overlayService is null)
        {
            return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
        }

        WorkspaceOverlay? overlay = await overlayService.GetByIdAsync(workspaceId, overlayId, cancellationToken).ConfigureAwait(false);
        if (overlay is null)
        {
            return Results.NotFound();
        }

        OverlayTestAlertPayload? body = await TryReadJsonAsync<OverlayTestAlertPayload>(httpContext.Request, cancellationToken)
            .ConfigureAwait(false);

        string category = string.IsNullOrWhiteSpace(body?.EventCategory)
            ? _testCategories[RandomNumberGenerator.GetInt32(_testCategories.Length)]
            : body.EventCategory.Trim();
        string actorName = _testActorNames[RandomNumberGenerator.GetInt32(_testActorNames.Length)];
        int amount = RandomNumberGenerator.GetInt32(10, 500);
        string message = $"{actorName} triggered a test {category} alert ({amount})!";

        OverlayAlertDispatchDto testAlert = new(
            AlertId: Guid.CreateVersion7(),
            WorkspaceId: workspaceId,
            File: null,
            DurationSeconds: 5d,
            Volume: 0.8d,
            Css: null,
            Message: message,
            EventCategory: category,
            ActorDisplayName: actorName,
            Amount: amount,
            IsTest: true);

        IHubContext<OverlayHub, IOverlayClient>? hubContext = httpContext.RequestServices.GetService<IHubContext<OverlayHub, IOverlayClient>>();
        if (hubContext is not null)
        {
            await hubContext.Clients
                .Group(OverlayHub.OverlayGroupName(overlayId))
                .OnOverlayAlertAsync(testAlert)
                .ConfigureAwait(false);
        }

        IOverlayPresenceTracker? presenceTracker = httpContext.RequestServices.GetService<IOverlayPresenceTracker>();
        int visibleRenderers = presenceTracker?.GetVisibleRendererCount(workspaceId, overlayId) ?? 0;
        string? warning = visibleRenderers == 0
            ? "No live overlay renderer is currently visible for this overlay."
            : null;

        return Results.Ok(new
        {
            dispatched = true,
            visibleRenderers,
            isTest = true,
            alertId = testAlert.AlertId,
            warning,
        });
    }

    /// <summary>
    /// Converts an <see cref="OverlaySaveResult"/> into the corresponding HTTP response.
    /// </summary>
    private static IResult ToSaveActionResult(OverlaySaveResult result, Guid workspaceId, bool created)
    {
        if (result.Succeeded && result.Overlay is not null)
        {
            object dto = ToOverlayResponseDto(result.Overlay, visibleRendererCount: 0, result.CssDiagnostics, result.TemplateDiagnostics);
            return created
                ? Results.Created(new Uri($"/api/workspaces/{workspaceId:D}/overlays/{result.Overlay.Id:D}", UriKind.Relative), dto)
                : Results.Ok(dto);
        }

        return result.Status switch
        {
            OverlaySaveStatus.NotFound => Results.NotFound(),
            OverlaySaveStatus.ConcurrencyConflict => Results.Conflict(new
            {
                error = result.FailureReason ?? "Overlay revision conflict.",
                status = result.Status.ToString(),
                currentRevision = result.CurrentRevision,
            }),
            OverlaySaveStatus.DuplicateSlug
            or OverlaySaveStatus.OverlayQuotaExceeded
            or OverlaySaveStatus.ComponentQuotaExceeded => Results.Conflict(new
            {
                error = result.FailureReason,
                status = result.Status.ToString(),
            }),
            OverlaySaveStatus.Succeeded => throw new NotImplementedException(),
            OverlaySaveStatus.InvalidInput => throw new NotImplementedException(),
            OverlaySaveStatus.InvalidDimensions => throw new NotImplementedException(),
            _ => Results.BadRequest(new
            {
                error = result.FailureReason,
                status = result.Status.ToString(),
            }),
        };
    }

    /// <summary>
    /// Projects a <see cref="WorkspaceOverlay"/> entity into a REST API response DTO.
    /// </summary>
    private static object ToOverlayResponseDto(
        WorkspaceOverlay overlay,
        int visibleRendererCount,
        IReadOnlyList<string>? cssDiagnostics = null,
        IReadOnlyList<TemplateDiagnostic>? templateDiagnostics = null) => new
        {
            id = overlay.Id,
            workspaceId = overlay.WorkspaceId,
            name = overlay.Name,
            slug = overlay.Slug,
            width = overlay.Width,
            height = overlay.Height,
            scalingMode = overlay.ScalingMode,
            revision = overlay.Revision,
            definition = DeserializeDefinitionSafe(overlay.DefinitionJson),
            customCss = overlay.CustomCss,
            externalFontUrls = OverlayCspBuilder.DeserializeExternalFontUrls(overlay.ExternalFontUrlsJson),
            editorReferenceAssetId = overlay.EditorReferenceAssetId,
            visibleRendererCount,
            createdAtUtc = overlay.CreatedAtUtc,
            updatedAtUtc = overlay.UpdatedAtUtc,
            cssDiagnostics,
            templateDiagnostics,
        };

    /// <summary>
    /// Safely deserializes an <see cref="OverlayDefinitionDocument"/> from JSON.
    /// </summary>
    private static OverlayDefinitionDocument DeserializeDefinitionSafe(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return new OverlayDefinitionDocument();
        }

        try
        {
            return OverlayJson.DeserializeDefinition(json);
        }
        catch (JsonException)
        {
            return new OverlayDefinitionDocument();
        }
    }

    /// <summary>
    /// Checks whether a create payload specifies non-empty canvas or component custom CSS.
    /// </summary>
    private static bool ContainsAnyCustomCss(string? canvasCss, OverlayDefinitionDocument? definition) =>
        !string.IsNullOrWhiteSpace(canvasCss)
        || (definition?.Components.Any(static c => !string.IsNullOrWhiteSpace(c.CustomCss)) ?? false);

    /// <summary>
    /// Checks whether an update payload adds or modifies canvas or component custom CSS compared to <paramref name="existing"/>.
    /// </summary>
    private static bool HasCssModification(WorkspaceOverlay existing, OverlayUpsertPayload incoming)
    {
        if (!string.Equals(existing.CustomCss ?? string.Empty, incoming.CustomCss ?? string.Empty, StringComparison.Ordinal))
        {
            return true;
        }

        if (incoming.Definition is null)
        {
            return false;
        }

        OverlayDefinitionDocument existingDoc = DeserializeDefinitionSafe(existing.DefinitionJson);
        Dictionary<Guid, string> existingComponentCss = [];
        foreach (OverlayComponentDefinition comp in existingDoc.Components)
        {
            if (!string.IsNullOrWhiteSpace(comp.CustomCss))
            {
                existingComponentCss[comp.Id] = comp.CustomCss;
            }
        }

        foreach (OverlayComponentDefinition incomingComp in incoming.Definition.Components)
        {
            string existingVal = existingComponentCss.GetValueOrDefault(incomingComp.Id) ?? string.Empty;
            string incomingVal = incomingComp.CustomCss ?? string.Empty;
            if (!string.Equals(existingVal, incomingVal, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Attempts to deserialize an optional JSON request body without throwing on empty or malformed payloads.
    /// </summary>
    private static async ValueTask<T?> TryReadJsonAsync<T>(HttpRequest request, CancellationToken cancellationToken)
        where T : class
    {
        if (request.ContentLength == 0)
        {
            return null;
        }

        try
        {
            return await JsonSerializer
                .DeserializeAsync<T>(request.Body, OverlayJson.Default, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>
    /// Verifies panel authentication, workspace membership, and required feature/UI permissions for <paramref name="workspaceId"/>.
    /// </summary>
    internal static async ValueTask<IResult?> AuthorizeWorkspaceAsync(
        HttpContext httpContext,
        Guid workspaceId,
        IReadOnlyList<string> requiredAllPermissions,
        IReadOnlyList<string>? requiredAnyPermissions,
        CancellationToken cancellationToken)
    {
        if (workspaceId == Guid.Empty)
        {
            return Results.BadRequest(new { error = "Workspace identifier cannot be empty." });
        }

        ClaimsPrincipal principal = httpContext.User;
        if (principal.Identity?.IsAuthenticated != true
            || AuthClaims.HasTrueClaim(principal, AuthClaims.MfaPendingClaimType))
        {
            return Results.Challenge();
        }

        IPanelUserStore? panelUserStore = httpContext.RequestServices.GetService<IPanelUserStore>();
        IWorkspaceAccessService? workspaceAccessService = httpContext.RequestServices.GetService<IWorkspaceAccessService>();
        Guid? panelUserId = AuthClaims.GetPanelUserId(principal);

        AccessibleWorkspace? activeWorkspace = null;

        if (panelUserStore is not null && workspaceAccessService is not null && panelUserId.HasValue)
        {
            PanelUser? user = await panelUserStore.GetByIdAsync(panelUserId.Value, cancellationToken).ConfigureAwait(false);
            if (user is null)
            {
                return Results.Challenge();
            }

            IReadOnlyList<UserLoginIdentity> identities = await panelUserStore
                .GetLoginIdentitiesAsync(user.Id, cancellationToken)
                .ConfigureAwait(false);
            IReadOnlyList<string> oidcGroups = AuthClaims.GetOidcGroups(principal);
            string? authProvider = principal.FindFirstValue(AuthClaims.AuthProviderClaimType);
            bool isMfaVerified = AuthClaims.HasTrueClaim(principal, AuthClaims.MfaVerifiedClaimType);

            IReadOnlyList<AccessibleWorkspace> accessible = await workspaceAccessService
                .GetAccessibleWorkspacesAsync(user, identities, oidcGroups, authProvider, isMfaVerified, cancellationToken)
                .ConfigureAwait(false);

            activeWorkspace = accessible.FirstOrDefault(w =>
                w.Workspace.Id == workspaceId && w.AuthStatus == WorkspaceSessionAuthStatus.Ready);
            if (activeWorkspace is null)
            {
                return Results.Forbid();
            }
        }
        else
        {
            IWorkspaceSessionContext? sessionContext = httpContext.RequestServices.GetService<IWorkspaceSessionContext>();
            if (sessionContext?.ActiveWorkspace is not null && sessionContext.ActiveWorkspace.Workspace.Id == workspaceId)
            {
                activeWorkspace = sessionContext.ActiveWorkspace;
            }
            else
            {
                return Results.Forbid();
            }
        }

        IPermissionService? permissionService = httpContext.RequestServices.GetService<IPermissionService>();
        IReadOnlyList<PlatformUserIdentity> actors = await PanelActorResolver
            .ResolveActorsAsync(principal, activeWorkspace, panelUserStore, cancellationToken)
            .ConfigureAwait(false);

        foreach (string permissionKey in requiredAllPermissions)
        {
            bool allowed = await PanelActorResolver
                .IsAnyActorAllowedAsync(permissionService, workspaceId, actors, permissionKey, cancellationToken)
                .ConfigureAwait(false);
            if (!allowed)
            {
                return Results.Forbid();
            }
        }

        if (requiredAnyPermissions is { Count: > 0 })
        {
            bool anyAllowed = false;
            foreach (string permissionKey in requiredAnyPermissions)
            {
                if (await PanelActorResolver
                    .IsAnyActorAllowedAsync(permissionService, workspaceId, actors, permissionKey, cancellationToken)
                    .ConfigureAwait(false))
                {
                    anyAllowed = true;
                    break;
                }
            }

            if (!anyAllowed)
            {
                return Results.Forbid();
            }
        }

        return null;
    }

    /// <summary>
    /// Request body accepted by <c>POST /overlay/{overlayId}/session</c>.
    /// </summary>
    /// <param name="Token">The raw verifier token.</param>
    private sealed record OverlaySessionExchangeBody(string? Token);

    /// <summary>
    /// Request body accepted by <c>POST</c> and <c>PUT</c> overlay endpoints.
    /// </summary>
    /// <param name="Name">The overlay display name.</param>
    /// <param name="Slug">Optional URL slug.</param>
    /// <param name="Width">Canvas width in pixels.</param>
    /// <param name="Height">Canvas height in pixels.</param>
    /// <param name="ScalingMode">Viewport scaling mode.</param>
    /// <param name="ExpectedRevision">Expected optimistic concurrency revision.</param>
    /// <param name="Revision">Alternative revision field alias.</param>
    /// <param name="Definition">Structured overlay canvas definition.</param>
    /// <param name="CustomCss">Optional canvas-wide custom CSS.</param>
    /// <param name="ExternalFontUrls">Optional allowlisted external font URLs.</param>
    /// <param name="EditorReferenceAssetId">Optional editor background reference asset identifier.</param>
    private sealed record OverlayUpsertPayload(
        string? Name,
        string? Slug,
        int? Width,
        int? Height,
        OverlayScalingMode? ScalingMode,
        int? ExpectedRevision,
        int? Revision,
        OverlayDefinitionDocument? Definition,
        string? CustomCss,
        IReadOnlyList<string>? ExternalFontUrls,
        Guid? EditorReferenceAssetId);

    /// <summary>
    /// Optional request body accepted by <c>POST .../duplicate</c>.
    /// </summary>
    /// <param name="Name">Optional display name for the duplicate.</param>
    private sealed record OverlayDuplicatePayload(string? Name);

    /// <summary>
    /// Optional request body accepted by <c>POST .../test</c>.
    /// </summary>
    /// <param name="EventCategory">Optional event category override for the synthetic test alert.</param>
    private sealed record OverlayTestAlertPayload(string? EventCategory);
}
