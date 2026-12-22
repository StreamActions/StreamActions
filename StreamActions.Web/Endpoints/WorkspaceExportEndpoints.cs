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
using StreamActions.Core.Auth;
using StreamActions.Core.Entities.Auth;
using StreamActions.Core.Localization;
using StreamActions.Core.Workspaces;
using StreamActions.Web.Security;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Security.Claims;
using System.Text;

namespace StreamActions.Web.Endpoints;

/// <summary>
/// Maps authenticated workspace export and file-download HTTP endpoints for localization bundles,
/// datastore virtual text files, and portable <c>.sabackup</c> workspace archives.
/// </summary>
internal static class WorkspaceExportEndpoints
{
    /// <summary>
    /// Logical datastore table name storing virtual text files.
    /// </summary>
    private const string _virtualFilesTableName = "files";

    /// <summary>
    /// Logical datastore section name storing virtual text files.
    /// </summary>
    private const string _virtualFilesSectionName = "default";

    /// <summary>
    /// Maps <c>GET /workspace/localization/export</c>, <c>GET /workspace/datastore/files/{fileName}/download</c>,
    /// and <c>GET /workspace/backup/export</c>.
    /// </summary>
    /// <param name="endpoints">The endpoint route builder.</param>
    /// <returns>The configured <see cref="IEndpointRouteBuilder"/>.</returns>
    internal static IEndpointRouteBuilder MapWorkspaceExportEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        _ = endpoints.MapGet("/workspace/localization/export", HandleLocalizationExportAsync)
            .RequireAuthorization(AuthClaims.PanelAuthenticatedPolicy);

        _ = endpoints.MapGet("/workspace/datastore/files/{fileName}/download", HandleDataStoreFileDownloadAsync)
            .RequireAuthorization(AuthClaims.PanelAuthenticatedPolicy);

        _ = endpoints.MapGet("/workspace/backup/export", HandleBackupExportAsync)
            .RequireAuthorization(AuthClaims.PanelAuthenticatedPolicy);

        return endpoints;
    }

    /// <summary>
    /// Handles <c>GET /workspace/localization/export?culture=...&amp;format=json|zip|tgz</c>.
    /// </summary>
    /// <param name="httpContext">The current HTTP context.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The exported localization file attachment or an error result.</returns>
    [SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase", Justification = "Export format query values are normalized to lowercase invariant.")]
    private static async Task<IResult> HandleLocalizationExportAsync(
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        WorkspaceAuthorizationOutcome auth = await AuthorizeWorkspaceRequestAsync(
            httpContext,
            BuiltInPermissionKeys.UiLocalizationView,
            cancellationToken).ConfigureAwait(false);
        if (auth.FailureResult is not null)
        {
            return auth.FailureResult;
        }

        IWorkspaceLocalizationArchiveService? archiveService = httpContext.RequestServices.GetService<IWorkspaceLocalizationArchiveService>();
        if (archiveService is null)
        {
            return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
        }

        AccessibleWorkspace workspace = auth.Workspace!;
        string? rawCulture = httpContext.Request.Query["culture"].FirstOrDefault();
        string culture = string.IsNullOrWhiteSpace(rawCulture)
            ? (string.IsNullOrWhiteSpace(workspace.Workspace.BotCulture) ? "en-US" : workspace.Workspace.BotCulture.Trim())
            : rawCulture.Trim();

        if (!TryValidateCulture(culture, out string normalizedCulture))
        {
            return Results.BadRequest("Invalid culture parameter.");
        }

        string format = (httpContext.Request.Query["format"].FirstOrDefault() ?? "json")
            .Trim()
            .ToLowerInvariant();

        string safeCulture = SanitizeFileNameSegment(normalizedCulture, "en-US");
        Guid workspaceId = workspace.Workspace.Id;

        try
        {
            switch (format)
            {
                case "json":
                    {
                        byte[] payload = await archiveService
                            .ExportFlatJsonAsync(workspaceId, normalizedCulture, cancellationToken)
                            .ConfigureAwait(false);
                        return Results.File(payload, "application/json; charset=utf-8", $"{safeCulture}.i18n.json");
                    }

                case "zip":
                    {
                        byte[] payload = await archiveService
                            .ExportArchiveAsync(workspaceId, normalizedCulture, LocalizationArchiveFormat.Zip, cancellationToken)
                            .ConfigureAwait(false);
                        return Results.File(payload, "application/zip", $"localization-{safeCulture}.zip");
                    }

                case "tgz":
                case "tar.gz":
                    {
                        byte[] payload = await archiveService
                            .ExportArchiveAsync(workspaceId, normalizedCulture, LocalizationArchiveFormat.TarGz, cancellationToken)
                            .ConfigureAwait(false);
                        return Results.File(payload, "application/gzip", $"localization-{safeCulture}.tar.gz");
                    }

                default:
                    return Results.BadRequest("Unsupported export format. Expected json, zip, or tgz.");
            }
        }
        catch (ArgumentException ex)
        {
            return Results.BadRequest(ex.Message);
        }
    }

    /// <summary>
    /// Handles <c>GET /workspace/datastore/files/{fileName}/download</c>.
    /// </summary>
    /// <param name="fileName">The requested virtual file name.</param>
    /// <param name="httpContext">The current HTTP context.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The virtual text file as a UTF-8 attachment or an error result.</returns>
    private static async Task<IResult> HandleDataStoreFileDownloadAsync(
        string fileName,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        WorkspaceAuthorizationOutcome auth = await AuthorizeWorkspaceRequestAsync(
            httpContext,
            BuiltInPermissionKeys.UiDatastoreView,
            cancellationToken).ConfigureAwait(false);
        if (auth.FailureResult is not null)
        {
            return auth.FailureResult;
        }

        if (!IsSafeFileName(fileName))
        {
            return Results.BadRequest("Invalid file name.");
        }

        IWorkspaceKeyValueStore? keyValueStore = httpContext.RequestServices.GetService<IWorkspaceKeyValueStore>();
        if (keyValueStore is null)
        {
            return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
        }

        string trimmedFileName = fileName.Trim();
        string? content = await keyValueStore
            .GetStringAsync(
                auth.Workspace!.Workspace.Id,
                _virtualFilesTableName,
                _virtualFilesSectionName,
                trimmedFileName,
                defaultValue: null,
                cancellationToken)
            .ConfigureAwait(false);

        if (content is null)
        {
            return Results.NotFound();
        }

        byte[] payload = Encoding.UTF8.GetBytes(content);
        return Results.File(payload, "text/plain; charset=utf-8", trimmedFileName);
    }

    /// <summary>
    /// Handles <c>GET /workspace/backup/export</c>, streaming a GZipped <c>.sabackup</c> workspace archive.
    /// </summary>
    /// <param name="httpContext">The current HTTP context.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The <c>.sabackup</c> GZip archive attachment or an error result.</returns>
    [SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope", Justification = "The returned FileStreamResult takes ownership of the MemoryStream and disposes it when streaming completes.")]
    private static async Task<IResult> HandleBackupExportAsync(
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        WorkspaceAuthorizationOutcome auth = await AuthorizeWorkspaceRequestAsync(
            httpContext,
            BuiltInPermissionKeys.UiWorkspaceBackup,
            cancellationToken).ConfigureAwait(false);
        if (auth.FailureResult is not null)
        {
            return auth.FailureResult;
        }

        IWorkspacePortableArchiveService? portableArchiveService = httpContext.RequestServices.GetService<IWorkspacePortableArchiveService>();
        if (portableArchiveService is null)
        {
            return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
        }

        AccessibleWorkspace workspace = auth.Workspace!;
        bool includeMediaAssets = bool.TryParse(httpContext.Request.Query["includeMediaAssets"].FirstOrDefault(), out bool parsedIncludeMedia)
            && parsedIncludeMedia;
        string safeSlug = SanitizeFileNameSegment(workspace.Workspace.Slug, "workspace");
        TimeProvider timeProvider = httpContext.RequestServices.GetService<TimeProvider>() ?? TimeProvider.System;
        string timestamp = timeProvider.GetUtcNow().UtcDateTime.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
        string fileName = $"{safeSlug}-{timestamp}.sabackup";

        MemoryStream buffer = new();
        try
        {
            await portableArchiveService
                .ExportGzipAsync(workspace.Workspace.Id, buffer, includeMediaAssets, cancellationToken)
                .ConfigureAwait(false);
            buffer.Position = 0;
            return Results.File(buffer, "application/gzip", fileName);
        }
        catch
        {
            await buffer.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    /// <summary>
    /// Resolves the active accessible workspace for <paramref name="httpContext"/> and verifies
    /// <paramref name="requiredPermission"/> via <see cref="PanelActorResolver"/>.
    /// </summary>
    /// <param name="httpContext">The current HTTP context.</param>
    /// <param name="requiredPermission">The required workspace permission key.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The resolved workspace or a failure <see cref="IResult"/>.</returns>
    private static async ValueTask<WorkspaceAuthorizationOutcome> AuthorizeWorkspaceRequestAsync(
        HttpContext httpContext,
        string requiredPermission,
        CancellationToken cancellationToken)
    {
        ClaimsPrincipal principal = httpContext.User;
        if (principal.Identity?.IsAuthenticated != true
            || AuthClaims.HasTrueClaim(principal, AuthClaims.MfaPendingClaimType))
        {
            return new WorkspaceAuthorizationOutcome(null, Results.Challenge());
        }

        Guid? requestedWorkspaceId = null;
        string? rawWorkspaceId = httpContext.Request.Query["workspaceId"].FirstOrDefault();
        if (!string.IsNullOrWhiteSpace(rawWorkspaceId))
        {
            if (!Guid.TryParse(rawWorkspaceId.Trim(), out Guid parsedWorkspaceId) || parsedWorkspaceId == Guid.Empty)
            {
                return new WorkspaceAuthorizationOutcome(null, Results.BadRequest("Invalid workspaceId parameter."));
            }

            requestedWorkspaceId = parsedWorkspaceId;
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
                return new WorkspaceAuthorizationOutcome(null, Results.Challenge());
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

            if (requestedWorkspaceId.HasValue)
            {
                AccessibleWorkspace? requestedMatch = accessible.FirstOrDefault(w =>
                    w.Workspace.Id == requestedWorkspaceId.Value && w.AuthStatus == WorkspaceSessionAuthStatus.Ready);
                if (requestedMatch is null)
                {
                    return new WorkspaceAuthorizationOutcome(null, Results.Forbid());
                }

                activeWorkspace = requestedMatch;
            }
            else
            {
                activeWorkspace = SelectPreferredWorkspace(httpContext, principal, accessible);
            }
        }
        else
        {
            IWorkspaceSessionContext? sessionContext = httpContext.RequestServices.GetService<IWorkspaceSessionContext>();
            if (sessionContext?.ActiveWorkspace is not null)
            {
                if (requestedWorkspaceId.HasValue && sessionContext.ActiveWorkspace.Workspace.Id != requestedWorkspaceId.Value)
                {
                    return new WorkspaceAuthorizationOutcome(null, Results.Forbid());
                }

                activeWorkspace = sessionContext.ActiveWorkspace;
            }
        }

        if (activeWorkspace is null)
        {
            return new WorkspaceAuthorizationOutcome(null, Results.NotFound("No accessible workspace is currently selected."));
        }

        IPermissionService? permissionService = httpContext.RequestServices.GetService<IPermissionService>();
        IReadOnlyList<PlatformUserIdentity> actors = await PanelActorResolver
            .ResolveActorsAsync(principal, activeWorkspace, panelUserStore, cancellationToken)
            .ConfigureAwait(false);

        bool isAllowed = await PanelActorResolver
            .IsAnyActorAllowedAsync(permissionService, activeWorkspace.Workspace.Id, actors, requiredPermission, cancellationToken)
            .ConfigureAwait(false);

        return isAllowed
            ? new WorkspaceAuthorizationOutcome(activeWorkspace, null)
            : new WorkspaceAuthorizationOutcome(null, Results.Forbid());
    }

    /// <summary>
    /// Selects the preferred ready workspace using the <c>StreamActions.Workspace</c> cookie,
    /// login platform claim, or first ready workspace.
    /// </summary>
    /// <param name="httpContext">The current HTTP context.</param>
    /// <param name="principal">The authenticated user principal.</param>
    /// <param name="accessible">The accessible workspaces list.</param>
    /// <returns>The selected <see cref="AccessibleWorkspace"/>, or <see langword="null"/> if none is ready.</returns>
    private static AccessibleWorkspace? SelectPreferredWorkspace(
        HttpContext httpContext,
        ClaimsPrincipal principal,
        IReadOnlyList<AccessibleWorkspace> accessible)
    {
        if (accessible.Count == 0)
        {
            return null;
        }

        if (httpContext.Request.Cookies.TryGetValue(AuthClaims.WorkspaceCookieName, out string? rawCookieId)
            && Guid.TryParse(rawCookieId, out Guid cookieWorkspaceId))
        {
            AccessibleWorkspace? fromCookie = accessible.FirstOrDefault(w =>
                w.Workspace.Id == cookieWorkspaceId && w.AuthStatus == WorkspaceSessionAuthStatus.Ready);
            if (fromCookie is not null)
            {
                return fromCookie;
            }
        }

        string? authProvider = principal.FindFirstValue(AuthClaims.AuthProviderClaimType);
        if (!string.IsNullOrWhiteSpace(authProvider))
        {
            AccessibleWorkspace? ownedForPlatform = accessible.FirstOrDefault(w =>
                w.AuthStatus == WorkspaceSessionAuthStatus.Ready
                && w.IsOwner
                && string.Equals(w.Workspace.PrimaryPlatformId, authProvider.Trim(), StringComparison.OrdinalIgnoreCase));
            if (ownedForPlatform is not null)
            {
                return ownedForPlatform;
            }
        }

        return accessible.FirstOrDefault(static w => w.AuthStatus == WorkspaceSessionAuthStatus.Ready);
    }

    /// <summary>
    /// Validates a BCP-47 culture string without allowing path traversal or invalid culture identifiers.
    /// </summary>
    /// <param name="culture">The raw culture string.</param>
    /// <param name="normalizedCulture">When valid, receives the normalized culture name.</param>
    /// <returns><see langword="true"/> if valid; otherwise, <see langword="false"/>.</returns>
    private static bool TryValidateCulture(string culture, out string normalizedCulture)
    {
        normalizedCulture = string.Empty;
        if (string.IsNullOrWhiteSpace(culture)
            || culture.Contains('/', StringComparison.Ordinal)
            || culture.Contains('\\', StringComparison.Ordinal)
            || culture.Contains("..", StringComparison.Ordinal)
            || culture.Contains('\0', StringComparison.Ordinal))
        {
            return false;
        }

        try
        {
            CultureInfo info = CultureInfo.GetCultureInfo(culture.Trim());
            if (string.IsNullOrWhiteSpace(info.Name))
            {
                return false;
            }

            normalizedCulture = info.Name;
            return true;
        }
        catch (CultureNotFoundException)
        {
            return false;
        }
    }

    /// <summary>
    /// Validates that a virtual file name is a safe single path segment free of traversal sequences.
    /// </summary>
    /// <param name="fileName">The candidate file name.</param>
    /// <returns><see langword="true"/> if safe; otherwise, <see langword="false"/>.</returns>
    private static bool IsSafeFileName(string? fileName)
    {
        if (string.IsNullOrWhiteSpace(fileName))
        {
            return false;
        }

        string trimmed = fileName.Trim();
        if (trimmed is "." or ".."
            || trimmed.Contains('/', StringComparison.Ordinal)
            || trimmed.Contains('\\', StringComparison.Ordinal)
            || trimmed.Contains("..", StringComparison.Ordinal)
            || trimmed.Contains(':', StringComparison.Ordinal)
            || trimmed.Contains('\0', StringComparison.Ordinal)
            || Path.IsPathRooted(trimmed))
        {
            return false;
        }

        char[] invalidChars = Path.GetInvalidFileNameChars();
        return trimmed.IndexOfAny(invalidChars) < 0;
    }

    /// <summary>
    /// Sanitizes an identifier into a safe ASCII filename segment containing only letters, digits, hyphens, and underscores.
    /// </summary>
    /// <param name="value">The input string.</param>
    /// <param name="fallback">The fallback segment if no safe characters remain.</param>
    /// <returns>The sanitized filename segment.</returns>
    private static string SanitizeFileNameSegment(string? value, string fallback)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return fallback;
        }

        StringBuilder builder = new(value.Length);
        foreach (char ch in value.Trim())
        {
            if (char.IsAsciiLetterOrDigit(ch) || ch is '-' or '_')
            {
                _ = builder.Append(ch);
            }
        }

        return builder.Length > 0 ? builder.ToString() : fallback;
    }

    /// <summary>
    /// Encapsulates the outcome of workspace and permission resolution for an export endpoint request.
    /// </summary>
    /// <param name="Workspace">The authorized active workspace, if successful.</param>
    /// <param name="FailureResult">The HTTP failure result to return if unauthorized or missing.</param>
    private sealed record WorkspaceAuthorizationOutcome(
        AccessibleWorkspace? Workspace,
        IResult? FailureResult);
}
