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
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Net.Http.Headers;
using StreamActions.Core.Auth;
using StreamActions.Core.Entities.Auth;
using StreamActions.Core.Entities.Features;
using StreamActions.Core.Overlays;
using StreamActions.Core.Workspaces;
using StreamActions.Web.Security;
using System.Diagnostics.CodeAnalysis;
using System.Security.Claims;
using System.Text;

namespace StreamActions.Web.Endpoints;

/// <summary>
/// Minimal API endpoints for workspace media VFS streaming upload, listing, hardened serving, and reference-checked deletion.
/// </summary>
internal static class MediaVfsEndpoints
{
    /// <summary>
    /// Maximum length in bytes accepted for a multipart text metadata field (e.g. <c>vfsPath</c> or <c>displayName</c>).
    /// </summary>
    private const int _maxFormFieldBytes = 4096;

    /// <summary>
    /// Additional multipart framing overhead in bytes permitted beyond the workspace maximum media file size.
    /// </summary>
    private const long _multipartOverheadBytes = 256L * 1024L;

    /// <summary>
    /// Maximum number of multipart sections processed in a single upload request.
    /// </summary>
    private const int _maxMultipartSections = 16;

    /// <summary>
    /// Maps <c>/api/workspaces/{workspaceId:guid}/vfs/media</c> endpoints.
    /// </summary>
    /// <param name="endpoints">The endpoint route builder.</param>
    /// <returns>The configured <see cref="IEndpointRouteBuilder"/>.</returns>
    internal static IEndpointRouteBuilder MapMediaVfsEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        _ = endpoints.MapPost("/api/workspaces/{workspaceId:guid}/vfs/media", HandleUploadAsync)
            .RequireAuthorization(AuthClaims.PanelAuthenticatedPolicy);

        _ = endpoints.MapGet("/api/workspaces/{workspaceId:guid}/vfs/media", HandleListAsync)
            .RequireAuthorization(AuthClaims.PanelAuthenticatedPolicy);

        _ = endpoints.MapGet("/api/workspaces/{workspaceId:guid}/vfs/media/{assetId:guid}/content", HandleGetContentAsync)
            .RequireAuthorization(AuthClaims.PanelAuthenticatedPolicy);

        _ = endpoints.MapDelete("/api/workspaces/{workspaceId:guid}/vfs/media/{assetId:guid}", HandleDeleteAsync)
            .RequireAuthorization(AuthClaims.PanelAuthenticatedPolicy);

        return endpoints;
    }

    /// <summary>
    /// Handles <c>POST /api/workspaces/{workspaceId:guid}/vfs/media</c> streaming multipart upload.
    /// </summary>
    /// <param name="workspaceId">The target workspace identifier.</param>
    /// <param name="httpContext">The current HTTP context.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>HTTP 201 Created on success or structured 400/409/413 error responses.</returns>
    private static async Task<IResult> HandleUploadAsync(
        Guid workspaceId,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        IResult? authFailure = await AuthorizeWorkspaceAsync(
            httpContext,
            workspaceId,
            [
                BuiltInPermissionKeys.FeatureOverlays,
                BuiltInPermissionKeys.FeatureOverlaysMediaUpload,
                BuiltInPermissionKeys.UiOverlaysMediaManage,
            ],
            requiredAnyPermissions: null,
            cancellationToken).ConfigureAwait(false);
        if (authFailure is not null)
        {
            return authFailure;
        }

        IWorkspaceMediaAssetService? mediaService = httpContext.RequestServices.GetService<IWorkspaceMediaAssetService>();
        if (mediaService is null)
        {
            return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
        }

        if (!MediaTypeHeaderValue.TryParse(httpContext.Request.ContentType, out MediaTypeHeaderValue? contentType)
            || !contentType.MediaType.Equals("multipart/form-data", StringComparison.OrdinalIgnoreCase))
        {
            return Results.BadRequest(new { error = "Request Content-Type must be multipart/form-data." });
        }

        string? boundary = HeaderUtilities.RemoveQuotes(contentType.Boundary).Value;
        if (string.IsNullOrWhiteSpace(boundary))
        {
            return Results.BadRequest(new { error = "Missing multipart boundary." });
        }

        WorkspaceMediaStorageSummary storageSummary = await mediaService
            .GetStorageSummaryAsync(workspaceId, cancellationToken)
            .ConfigureAwait(false);
        long effectiveMaxFileSizeBytes = storageSummary.MaxFileSizeBytes > 0
            ? storageSummary.MaxFileSizeBytes
            : WorkspaceResourceQuotas.DefaultMaxMediaFileSizeBytes;
        long maxRequestBodyBytes = effectiveMaxFileSizeBytes > long.MaxValue - _multipartOverheadBytes
            ? long.MaxValue
            : effectiveMaxFileSizeBytes + _multipartOverheadBytes;

        if (httpContext.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } bodySizeFeature)
        {
            bodySizeFeature.MaxRequestBodySize = maxRequestBodyBytes;
        }

        if (httpContext.Request.ContentLength is long contentLength && contentLength > maxRequestBodyBytes)
        {
            return Results.Json(
                new { error = "Upload payload exceeds the workspace maximum allowed media file size.", status = MediaUploadStatus.FileTooLarge.ToString() },
                statusCode: StatusCodes.Status413PayloadTooLarge);
        }

        MultipartReader reader = new(boundary, httpContext.Request.Body);
        string? vfsPath = httpContext.Request.Query["vfsPath"].FirstOrDefault();
        string? displayName = httpContext.Request.Query["displayName"].FirstOrDefault();

        try
        {
            int sectionCount = 0;
            MultipartSection? section;
            while ((section = await reader.ReadNextSectionAsync(cancellationToken).ConfigureAwait(false)) is not null)
            {
                sectionCount++;
                if (sectionCount > _maxMultipartSections)
                {
                    return Results.BadRequest(new { error = $"Multipart upload exceeds the maximum of {_maxMultipartSections} sections." });
                }

                if (!ContentDispositionHeaderValue.TryParse(section.ContentDisposition, out ContentDispositionHeaderValue? disposition))
                {
                    continue;
                }

                bool isFileSection = !string.IsNullOrEmpty(disposition.FileName.Value)
                    || !string.IsNullOrEmpty(disposition.FileNameStar.Value)
                    || HeaderUtilities.RemoveQuotes(disposition.Name).Equals("file", StringComparison.OrdinalIgnoreCase);

                if (!isFileSection)
                {
                    string fieldName = HeaderUtilities.RemoveQuotes(disposition.Name).Value ?? string.Empty;
                    string fieldValue = await ReadSmallFormFieldAsync(section.Body, cancellationToken).ConfigureAwait(false);
                    if (fieldName.Equals("vfsPath", StringComparison.OrdinalIgnoreCase)
                        || fieldName.Equals("path", StringComparison.OrdinalIgnoreCase))
                    {
                        vfsPath = fieldValue;
                    }
                    else if (fieldName.Equals("displayName", StringComparison.OrdinalIgnoreCase))
                    {
                        displayName = fieldValue;
                    }

                    continue;
                }

                string? fileName = HeaderUtilities.RemoveQuotes(disposition.FileNameStar.HasValue ? disposition.FileNameStar : disposition.FileName).Value;
                string effectiveVfsPath = string.IsNullOrWhiteSpace(vfsPath) ? (fileName ?? string.Empty) : vfsPath;
                string? effectiveDisplayName = string.IsNullOrWhiteSpace(displayName) ? fileName : displayName;

                MediaUploadRequest uploadRequest = new(
                    WorkspaceId: workspaceId,
                    VfsPath: effectiveVfsPath,
                    DisplayName: effectiveDisplayName,
                    DeclaredMimeType: section.ContentType,
                    Content: section.Body);

                MediaUploadResult uploadResult = await mediaService
                    .UploadAsync(uploadRequest, cancellationToken)
                    .ConfigureAwait(false);

                return uploadResult.Status switch
                {
                    MediaUploadStatus.Succeeded => Results.Created(
                        new Uri($"/api/workspaces/{workspaceId:D}/vfs/media/{uploadResult.Asset!.Id:D}/content", UriKind.Relative),
                        ToAssetDto(workspaceId, uploadResult.Asset, uploadResult.Deduplicated)),
                    MediaUploadStatus.InvalidPath or MediaUploadStatus.InvalidFormat => Results.BadRequest(
                        new { error = uploadResult.FailureReason, status = uploadResult.Status.ToString() }),
                    MediaUploadStatus.FileTooLarge => Results.Json(
                        new { error = uploadResult.FailureReason, status = uploadResult.Status.ToString() },
                        statusCode: StatusCodes.Status413PayloadTooLarge),
                    MediaUploadStatus.WorkspaceQuotaExceeded or MediaUploadStatus.GlobalQuotaExceeded or MediaUploadStatus.DuplicatePath => Results.Conflict(
                        new { error = uploadResult.FailureReason, status = uploadResult.Status.ToString() }),
                    _ => Results.BadRequest(new { error = uploadResult.FailureReason }),
                };
            }
        }
        catch (BadHttpRequestException ex) when (ex.StatusCode == StatusCodes.Status413PayloadTooLarge)
        {
            return Results.Json(
                new { error = "Upload payload exceeds the workspace maximum allowed media file size.", status = MediaUploadStatus.FileTooLarge.ToString() },
                statusCode: StatusCodes.Status413PayloadTooLarge);
        }

        return Results.BadRequest(new { error = "No media file section was included in the multipart upload." });
    }

    /// <summary>
    /// Handles <c>GET /api/workspaces/{workspaceId:guid}/vfs/media</c>.
    /// </summary>
    /// <param name="workspaceId">The target workspace identifier.</param>
    /// <param name="httpContext">The current HTTP context.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The list of workspace media assets and storage quota summary.</returns>
    private static async Task<IResult> HandleListAsync(
        Guid workspaceId,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        IResult? authFailure = await AuthorizeWorkspaceAsync(
            httpContext,
            workspaceId,
            [BuiltInPermissionKeys.FeatureOverlays],
            [BuiltInPermissionKeys.UiOverlaysView, BuiltInPermissionKeys.UiOverlaysMediaManage],
            cancellationToken).ConfigureAwait(false);
        if (authFailure is not null)
        {
            return authFailure;
        }

        IWorkspaceMediaAssetService? mediaService = httpContext.RequestServices.GetService<IWorkspaceMediaAssetService>();
        if (mediaService is null)
        {
            return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
        }

        IReadOnlyList<WorkspaceMediaAsset> assets = await mediaService.ListAsync(workspaceId, cancellationToken).ConfigureAwait(false);
        WorkspaceMediaStorageSummary summary = await mediaService.GetStorageSummaryAsync(workspaceId, cancellationToken).ConfigureAwait(false);

        return Results.Ok(new
        {
            assets = assets.Select(a => ToAssetDto(workspaceId, a, deduplicated: false)).ToArray(),
            summary,
        });
    }

    /// <summary>
    /// Handles <c>GET /api/workspaces/{workspaceId:guid}/vfs/media/{assetId:guid}/content</c>.
    /// </summary>
    /// <param name="workspaceId">The target workspace identifier.</param>
    /// <param name="assetId">The target media asset identifier.</param>
    /// <param name="httpContext">The current HTTP context.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The raw media stream with hardened cache and MIME sniffing headers.</returns>
    [SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope", Justification = "Results.Stream disposes the opened blob stream when streaming finishes.")]
    private static async Task<IResult> HandleGetContentAsync(
        Guid workspaceId,
        Guid assetId,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        IResult? authFailure = await AuthorizeWorkspaceAsync(
            httpContext,
            workspaceId,
            [BuiltInPermissionKeys.FeatureOverlays],
            [BuiltInPermissionKeys.UiOverlaysView, BuiltInPermissionKeys.UiOverlaysMediaManage],
            cancellationToken).ConfigureAwait(false);
        if (authFailure is not null)
        {
            return authFailure;
        }

        IWorkspaceMediaAssetService? mediaService = httpContext.RequestServices.GetService<IWorkspaceMediaAssetService>();
        IMediaBlobStore? blobStore = httpContext.RequestServices.GetService<IMediaBlobStore>();
        if (mediaService is null || blobStore is null)
        {
            return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
        }

        WorkspaceMediaAsset? asset = await mediaService.GetByIdAsync(workspaceId, assetId, cancellationToken).ConfigureAwait(false);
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

        Stream? blobStream = await blobStore.OpenReadAsync(workspaceId, asset.Sha256, cancellationToken).ConfigureAwait(false);
        return blobStream is null ? Results.NotFound() : Results.Stream(blobStream, contentType: asset.MimeType);
    }

    /// <summary>
    /// Handles <c>DELETE /api/workspaces/{workspaceId:guid}/vfs/media/{assetId:guid}</c>.
    /// </summary>
    /// <param name="workspaceId">The target workspace identifier.</param>
    /// <param name="assetId">The target media asset identifier.</param>
    /// <param name="httpContext">The current HTTP context.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>200 OK when deleted, 404 when absent, or 409 Conflict with referencing overlays when <c>force</c> is false.</returns>
    private static async Task<IResult> HandleDeleteAsync(
        Guid workspaceId,
        Guid assetId,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        IResult? authFailure = await AuthorizeWorkspaceAsync(
            httpContext,
            workspaceId,
            [BuiltInPermissionKeys.FeatureOverlays, BuiltInPermissionKeys.UiOverlaysMediaManage],
            requiredAnyPermissions: null,
            cancellationToken).ConfigureAwait(false);
        if (authFailure is not null)
        {
            return authFailure;
        }

        IWorkspaceMediaAssetService? mediaService = httpContext.RequestServices.GetService<IWorkspaceMediaAssetService>();
        if (mediaService is null)
        {
            return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
        }

        bool force = bool.TryParse(httpContext.Request.Query["force"].FirstOrDefault(), out bool parsedForce) && parsedForce;
        MediaDeleteResult result = await mediaService
            .DeleteAsync(workspaceId, assetId, force, cancellationToken)
            .ConfigureAwait(false);

        return result.Status switch
        {
            MediaDeleteStatus.NotFound => Results.NotFound(),
            MediaDeleteStatus.ReferencedByOverlays => Results.Conflict(new
            {
                error = result.FailureReason,
                referencingOverlays = result.ReferencingOverlays,
            }),
            MediaDeleteStatus.Deleted or _ => Results.Ok(new
            {
                deleted = true,
                blobDeleted = result.BlobDeleted,
                referencingOverlays = result.ReferencingOverlays,
            }),
        };
    }

    /// <summary>
    /// Verifies panel authentication, workspace membership, and required feature/UI permissions for <paramref name="workspaceId"/>.
    /// </summary>
    /// <param name="httpContext">The current HTTP context.</param>
    /// <param name="workspaceId">The workspace identifier from the route.</param>
    /// <param name="requiredAllPermissions">Permissions that must all be granted.</param>
    /// <param name="requiredAnyPermissions">Optional list where at least one permission must be granted.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns><see langword="null"/> when authorized; otherwise a failure <see cref="IResult"/>.</returns>
    private static async ValueTask<IResult?> AuthorizeWorkspaceAsync(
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
    /// Reads a bounded UTF-8 multipart form field value.
    /// </summary>
    /// <param name="body">The multipart section body stream.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The decoded form field text.</returns>
    private static async ValueTask<string> ReadSmallFormFieldAsync(Stream body, CancellationToken cancellationToken)
    {
        byte[] buffer = new byte[_maxFormFieldBytes];
        int totalRead = 0;
        while (totalRead < buffer.Length)
        {
            int bytesRead = await body.ReadAsync(buffer.AsMemory(totalRead, buffer.Length - totalRead), cancellationToken).ConfigureAwait(false);
            if (bytesRead == 0)
            {
                break;
            }

            totalRead += bytesRead;
        }

        return Encoding.UTF8.GetString(buffer, 0, totalRead).Trim();
    }

    /// <summary>
    /// Projects a <see cref="WorkspaceMediaAsset"/> into an API response object.
    /// </summary>
    /// <param name="workspaceId">The owning workspace identifier.</param>
    /// <param name="asset">The media asset entity.</param>
    /// <param name="deduplicated">Whether the upload reused an existing physical blob.</param>
    /// <returns>An anonymous response DTO.</returns>
    private static object ToAssetDto(Guid workspaceId, WorkspaceMediaAsset asset, bool deduplicated) => new
    {
        id = asset.Id,
        workspaceId = asset.WorkspaceId,
        vfsPath = asset.VfsPath,
        displayName = asset.DisplayName,
        mimeType = asset.MimeType,
        sizeBytes = asset.SizeBytes,
        sha256 = asset.Sha256,
        width = asset.Width,
        height = asset.Height,
        durationMs = asset.DurationMs,
        createdAtUtc = asset.CreatedAtUtc,
        contentUrl = $"/api/workspaces/{workspaceId:D}/vfs/media/{asset.Id:D}/content",
        deduplicated,
    };
}
