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
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.Net.Http.Headers;
using StreamActions.Core.Auth;
using StreamActions.Core.Entities.Auth;
using StreamActions.Core.Entities.Configuration;
using StreamActions.Core.Entities.Workspaces;
using StreamActions.Core.Localization;
using StreamActions.Core.Workspaces;
using StreamActions.Web.Security;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Security.Claims;
using System.Text;
using System.Text.Json;

namespace StreamActions.Web.Endpoints;

/// <summary>
/// Maps authenticated workspace export, file-download, managed backup job, and root-only global instance backup HTTP endpoints.
/// </summary>
internal static class WorkspaceExportEndpoints
{
    /// <summary>
    /// HTTP response header exposing the SHA-256 hex checksum of a downloaded <c>.sabackup</c> archive.
    /// </summary>
    public const string BackupSha256HeaderName = "X-Backup-Sha256";

    /// <summary>
    /// Logical datastore table name storing virtual text files.
    /// </summary>
    private const string _virtualFilesTableName = "files";

    /// <summary>
    /// Logical datastore section name storing virtual text files.
    /// </summary>
    private const string _virtualFilesSectionName = "default";

    /// <summary>
    /// Additional multipart framing overhead in bytes permitted beyond archive size ceilings (256 KiB).
    /// </summary>
    private const long _multipartOverheadBytes = 256L * 1024L;

    /// <summary>
    /// Maximum upload size in bytes permitted for workspace backup archive imports (300 MiB + 256 KiB).
    /// </summary>
    private const long _maxWorkspaceBackupUploadBytes = (300L * 1024L * 1024L) + _multipartOverheadBytes;

    /// <summary>
    /// Maximum upload size in bytes permitted for global instance backup archive imports (512 MiB).
    /// </summary>
    private const long _maxGlobalBackupPayloadCapBytes = 512L * 1024L * 1024L;

    /// <summary>
    /// Maximum number of multipart sections processed in a single backup import upload.
    /// </summary>
    private const int _maxMultipartSections = 8;

    /// <summary>
    /// Maximum length in bytes accepted for a multipart text metadata field.
    /// </summary>
    private const int _maxFormFieldBytes = 4096;

    /// <summary>
    /// Copy buffer size used when streaming multipart backup uploads to temporary disk storage.
    /// </summary>
    private const int _uploadCopyBufferBytes = 64 * 1024;

    /// <summary>
    /// Default page size used when listing backup jobs across scopes.
    /// </summary>
    private const int _defaultJobListLimit = 50;

    /// <summary>
    /// Maps localization export, datastore file download, managed workspace backup job,
    /// workspace backup import, and root-only global instance backup endpoints.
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

        _ = endpoints.MapPost("/workspace/backup/jobs", HandleCreateWorkspaceBackupJobAsync)
            .RequireAuthorization(AuthClaims.PanelAuthenticatedPolicy)
            .RequireRateLimiting(RateLimitPolicyNames.WorkspaceExport);

        _ = endpoints.MapGet("/workspace/backup/jobs", HandleListWorkspaceBackupJobsAsync)
            .RequireAuthorization(AuthClaims.PanelAuthenticatedPolicy)
            .RequireRateLimiting(RateLimitPolicyNames.WorkspaceExport);

        _ = endpoints.MapGet("/workspace/backup/jobs/{jobId:guid}/download", HandleDownloadBackupJobAsync)
            .RequireAuthorization(AuthClaims.PanelAuthenticatedPolicy)
            .RequireRateLimiting(RateLimitPolicyNames.WorkspaceExport);

        _ = endpoints.MapDelete("/workspace/backup/jobs/{jobId:guid}", HandleDeleteBackupJobAsync)
            .RequireAuthorization(AuthClaims.PanelAuthenticatedPolicy)
            .RequireRateLimiting(RateLimitPolicyNames.WorkspaceExport);

        _ = endpoints.MapPost("/workspace/backup/import", HandleImportWorkspaceBackupAsync)
            .RequireAuthorization(AuthClaims.PanelAuthenticatedPolicy)
            .DisableAntiforgery()
            .RequireRateLimiting(RateLimitPolicyNames.WorkspaceExport);

        _ = endpoints.MapPost("/admin/backup/global/jobs", HandleCreateGlobalBackupJobAsync)
            .RequireAuthorization(AuthClaims.RootOnlyPolicy)
            .RequireRateLimiting(RateLimitPolicyNames.WorkspaceExport);

        _ = endpoints.MapGet("/admin/backup/global/jobs", HandleListGlobalBackupJobsAsync)
            .RequireAuthorization(AuthClaims.RootOnlyPolicy)
            .RequireRateLimiting(RateLimitPolicyNames.WorkspaceExport);

        _ = endpoints.MapPost("/admin/backup/global/import", HandleImportGlobalBackupAsync)
            .RequireAuthorization(AuthClaims.RootOnlyPolicy)
            .DisableAntiforgery()
            .RequireRateLimiting(RateLimitPolicyNames.WorkspaceExport);

        return endpoints;
    }

    /// <summary>
    /// Converts a <see cref="WorkspaceBackupRequestResult"/> failure outcome into a structured HTTP error result.
    /// </summary>
    /// <param name="result">The rejected backup creation result.</param>
    /// <param name="httpContext">The current HTTP context used to emit <c>Retry-After</c> when cooling down.</param>
    /// <param name="timeProvider">The time provider used to compute cooldown retry delay.</param>
    /// <returns>A structured HTTP <c>409</c>, <c>429</c>, or <c>507</c> <see cref="IResult"/>.</returns>
    internal static IResult MapBackupRequestFailure(
        WorkspaceBackupRequestResult result,
        HttpContext httpContext,
        TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(result);
        ArgumentNullException.ThrowIfNull(httpContext);
        ArgumentNullException.ThrowIfNull(timeProvider);

        if (result.RejectedForDiskSpace)
        {
            return Results.Json(
                new BackupErrorResponse(
                    Error: result.ErrorMessage ?? "Insufficient disk space for backup storage.",
                    Code: "insufficient_disk_space",
                    RetryAfterUtc: null),
                statusCode: StatusCodes.Status507InsufficientStorage);
        }

        switch (result.Outcome)
        {
            case BackupJobCreateOutcome.AlreadyInFlight:
                return Results.Conflict(new BackupErrorResponse(
                    Error: result.ErrorMessage ?? "A backup job is already queued or running for this scope.",
                    Code: "already_in_flight",
                    RetryAfterUtc: null));

            case BackupJobCreateOutcome.MaxReadyBackupsReached:
                return Results.Conflict(new BackupErrorResponse(
                    Error: result.ErrorMessage ?? "Maximum number of ready backup archives has been reached.",
                    Code: "max_ready_backups_reached",
                    RetryAfterUtc: null));

            case BackupJobCreateOutcome.CooldownActive:
                if (result.RetryAfterUtc.HasValue)
                {
                    int retryAfterSeconds = Math.Max(1, (int)Math.Ceiling((result.RetryAfterUtc.Value - timeProvider.GetUtcNow()).TotalSeconds));
                    httpContext.Response.Headers.RetryAfter = retryAfterSeconds.ToString(CultureInfo.InvariantCulture);
                }

                return Results.Json(
                    new BackupErrorResponse(
                        Error: result.ErrorMessage ?? "Backup cooldown is active. Please wait before requesting another backup.",
                        Code: "cooldown_active",
                        RetryAfterUtc: result.RetryAfterUtc),
                    statusCode: StatusCodes.Status429TooManyRequests);

            case BackupJobCreateOutcome.GlobalQueueFull:
                httpContext.Response.Headers.RetryAfter = "30";
                return Results.Json(
                    new BackupErrorResponse(
                        Error: result.ErrorMessage ?? "The global backup queue is currently full.",
                        Code: "global_queue_full",
                        RetryAfterUtc: null),
                    statusCode: StatusCodes.Status429TooManyRequests);

            case BackupJobCreateOutcome.WorkspaceStorageQuotaExceeded:
                return Results.Json(
                    new BackupErrorResponse(
                        Error: result.ErrorMessage ?? "Workspace backup storage quota exceeded.",
                        Code: "workspace_storage_quota_exceeded",
                        RetryAfterUtc: null),
                    statusCode: StatusCodes.Status507InsufficientStorage);

            case BackupJobCreateOutcome.GlobalStorageQuotaExceeded:
                return Results.Json(
                    new BackupErrorResponse(
                        Error: result.ErrorMessage ?? "Global backup storage quota exceeded.",
                        Code: "global_storage_quota_exceeded",
                        RetryAfterUtc: null),
                    statusCode: StatusCodes.Status507InsufficientStorage);

            case BackupJobCreateOutcome.Created:
            default:
                return Results.StatusCode(StatusCodes.Status500InternalServerError);
        }
    }

    /// <summary>
    /// Formats a standardized backup download filename when a job record lacks an explicit filename.
    /// </summary>
    /// <param name="job">The backup job metadata.</param>
    /// <returns>The sanitized <c>.sabackup</c> filename.</returns>
    internal static string ResolveDownloadFileName(WorkspaceBackupJob job)
    {
        if (!string.IsNullOrWhiteSpace(job.FileName))
        {
            return job.FileName.Trim();
        }

        DateTime utc = (job.CompletedAtUtc ?? job.CreatedAtUtc).UtcDateTime;
        return job.Scope == BackupArchiveScope.GlobalInstance
            ? $"streamactions-global-{utc:yyyyMMdd-HHmmss}Z.sabackup"
            : $"streamactions-{job.WorkspaceId ?? Guid.Empty:D}-{utc:yyyyMMdd-HHmmss}Z.sabackup";
    }

    /// <summary>
    /// Projects a <see cref="WorkspaceBackupJob"/> into an API response DTO without exposing internal storage keys.
    /// </summary>
    /// <param name="job">The source backup job.</param>
    /// <param name="downloadUrl">Optional download URL for ready jobs.</param>
    /// <returns>The projected <see cref="BackupJobDto"/>.</returns>
    internal static BackupJobDto ToJobDto(WorkspaceBackupJob job, string? downloadUrl = null) => new(
        Id: job.Id,
        Scope: job.Scope,
        WorkspaceId: job.WorkspaceId,
        InitiatedByDisplayName: job.InitiatedByDisplayName,
        Status: job.Status,
        ProgressPercent: job.ProgressPercent,
        StageKey: job.StageKey,
        OptionsJson: job.OptionsJson,
        FileName: job.FileName,
        SizeBytes: job.SizeBytes,
        Sha256: job.Sha256,
        ErrorMessage: job.ErrorMessage,
        CreatedAtUtc: job.CreatedAtUtc,
        StartedAtUtc: job.StartedAtUtc,
        CompletedAtUtc: job.CompletedAtUtc,
        ExpiresAtUtc: job.ExpiresAtUtc,
        DeletedAtUtc: job.DeletedAtUtc,
        DownloadUrl: downloadUrl);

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
            explicitWorkspaceId: null,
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
            explicitWorkspaceId: null,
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
    /// Handles <c>POST /workspace/backup/jobs</c>, validating antiforgery, workspace permission, optional cross-workspace
    /// step-up MFA elevation, and delegating to <see cref="IWorkspaceBackupService.RequestWorkspaceBackupAsync"/>.
    /// </summary>
    /// <param name="httpContext">The current HTTP context.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns><c>202 Accepted</c> with job metadata, or a structured error status.</returns>
    private static async Task<IResult> HandleCreateWorkspaceBackupJobAsync(
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        IResult? antiforgeryFailure = await ValidateAntiforgeryAsync(httpContext).ConfigureAwait(false);
        if (antiforgeryFailure is not null)
        {
            return antiforgeryFailure;
        }

        (bool validPayload, CreateWorkspaceBackupJobRequest? payload) =
            await TryReadOptionalJsonAsync<CreateWorkspaceBackupJobRequest>(httpContext, cancellationToken).ConfigureAwait(false);
        if (!validPayload)
        {
            return Results.BadRequest(new { error = "Invalid backup job request payload." });
        }

        WorkspaceAuthorizationOutcome auth = await AuthorizeWorkspaceRequestAsync(
            httpContext,
            BuiltInPermissionKeys.UiWorkspaceBackup,
            payload?.WorkspaceId,
            cancellationToken).ConfigureAwait(false);
        if (auth.FailureResult is not null)
        {
            return auth.FailureResult;
        }

        TimeProvider timeProvider = httpContext.RequestServices.GetService<TimeProvider>() ?? TimeProvider.System;
        bool isRootOrGlobalAdmin = IsRootOrGlobalAdmin(httpContext.User);
        if (isRootOrGlobalAdmin && auth.IsCrossWorkspaceTarget && !AuthClaims.IsStepUpElevated(httpContext.User, timeProvider))
        {
            return Results.StatusCode(StatusCodes.Status403Forbidden);
        }

        IWorkspaceBackupService? backupService = httpContext.RequestServices.GetService<IWorkspaceBackupService>();
        if (backupService is null)
        {
            return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
        }

        WorkspaceBackupOptions options = new()
        {
            IncludeAutomationAndScripts = payload?.IncludeAutomationAndScripts ?? true,
            IncludeOverlays = payload?.IncludeOverlays ?? true,
            IncludeEngagementAndLoyalty = payload?.IncludeEngagementAndLoyalty ?? true,
            IncludeMediaAssets = payload?.IncludeMediaAssets ?? false,
        };
        bool effectiveBypassCooldown = (payload?.BypassCooldown == true) && isRootOrGlobalAdmin;
        Guid? actorUserId = AuthClaims.GetPanelUserId(httpContext.User);
        string? actorDisplayName = httpContext.User.Identity?.Name;

        try
        {
            WorkspaceBackupRequestResult result = await backupService
                .RequestWorkspaceBackupAsync(
                    auth.Workspace!.Workspace.Id,
                    options,
                    actorUserId,
                    actorDisplayName,
                    effectiveBypassCooldown,
                    isPersonalAccessToken: false,
                    cancellationToken)
                .ConfigureAwait(false);

            if (!result.IsAccepted || result.Job is null)
            {
                return MapBackupRequestFailure(result, httpContext, timeProvider);
            }

            string downloadUrl = $"/workspace/backup/jobs/{result.Job.Id:D}/download";
            return Results.Accepted(
                uri: null,
                value: ToJobDto(result.Job, downloadUrl));
        }
        catch (KeyNotFoundException ex)
        {
            return Results.NotFound(new { error = ex.Message });
        }
    }

    /// <summary>
    /// Handles <c>GET /workspace/backup/jobs</c>, returning backup jobs and storage summary for either the active workspace
    /// or all workspaces when <c>?scope=all</c> is requested by a Root operator or Global Admin.
    /// </summary>
    /// <param name="httpContext">The current HTTP context.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A JSON payload containing job DTOs and storage metrics.</returns>
    private static async Task<IResult> HandleListWorkspaceBackupJobsAsync(
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        string? rawScope = httpContext.Request.Query["scope"].FirstOrDefault();
        bool listAll = string.Equals(rawScope?.Trim(), "all", StringComparison.OrdinalIgnoreCase);

        if (listAll)
        {
            ClaimsPrincipal principal = httpContext.User;
            if (principal.Identity?.IsAuthenticated != true
                || AuthClaims.HasTrueClaim(principal, AuthClaims.MfaPendingClaimType))
            {
                return Results.Challenge();
            }

            if (!IsRootOrGlobalAdmin(principal))
            {
                return Results.Forbid();
            }

            IWorkspaceBackupService? allBackupService = httpContext.RequestServices.GetService<IWorkspaceBackupService>();
            if (allBackupService is null)
            {
                return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
            }

            bool isRoot = AuthClaims.HasTrueClaim(principal, AuthClaims.IsRootClaimType);
            BackupArchiveScope? filterScope = isRoot ? null : BackupArchiveScope.Workspace;
            BackupJobPagedResult paged = await allBackupService
                .ListAllJobsAsync(new BackupJobQueryFilter(Scope: filterScope, Skip: 0, Take: _defaultJobListLimit), cancellationToken)
                .ConfigureAwait(false);
            BackupStorageReport allStorage = await allBackupService
                .GetStorageSummaryAsync(workspaceId: null, cancellationToken)
                .ConfigureAwait(false);

            List<BackupJobDto> allDtos = [.. paged.Items.Select(static job =>
                ToJobDto(job, job.Status == WorkspaceBackupJobStatus.Ready ? $"/workspace/backup/jobs/{job.Id:D}/download" : null))];
            return Results.Ok(new BackupJobListResponse(allDtos, paged.TotalCount, allStorage));
        }

        WorkspaceAuthorizationOutcome auth = await AuthorizeWorkspaceRequestAsync(
            httpContext,
            BuiltInPermissionKeys.UiWorkspaceBackup,
            explicitWorkspaceId: null,
            cancellationToken).ConfigureAwait(false);
        if (auth.FailureResult is not null)
        {
            return auth.FailureResult;
        }

        IWorkspaceBackupService? backupService = httpContext.RequestServices.GetService<IWorkspaceBackupService>();
        if (backupService is null)
        {
            return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
        }

        Guid workspaceId = auth.Workspace!.Workspace.Id;
        IReadOnlyList<WorkspaceBackupJob> jobs = await backupService
            .ListWorkspaceJobsAsync(workspaceId, _defaultJobListLimit, cancellationToken)
            .ConfigureAwait(false);
        BackupStorageReport storage = await backupService
            .GetStorageSummaryAsync(workspaceId, cancellationToken)
            .ConfigureAwait(false);

        List<BackupJobDto> dtos = [.. jobs.Select(static job =>
            ToJobDto(job, job.Status == WorkspaceBackupJobStatus.Ready ? $"/workspace/backup/jobs/{job.Id:D}/download" : null))];
        return Results.Ok(new BackupJobListResponse(dtos, dtos.Count, storage));
    }

    /// <summary>
    /// Handles <c>GET /workspace/backup/jobs/{jobId:guid}/download</c>, streaming the archive directly with
    /// HTTP range processing and the <see cref="BackupSha256HeaderName"/> integrity header.
    /// </summary>
    /// <param name="jobId">The backup job identifier.</param>
    /// <param name="httpContext">The current HTTP context.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The streamed archive file or an HTTP error result.</returns>
    [SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope", Justification = "The returned FileStreamResult takes ownership of the download handle stream and disposes it when streaming finishes.")]
    private static async Task<IResult> HandleDownloadBackupJobAsync(
        Guid jobId,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        IWorkspaceBackupService? backupService = httpContext.RequestServices.GetService<IWorkspaceBackupService>();
        if (backupService is null)
        {
            return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
        }

        WorkspaceBackupJob? job = await backupService.GetJobAsync(jobId, cancellationToken).ConfigureAwait(false);
        if (job is null)
        {
            return Results.NotFound();
        }

        TimeProvider timeProvider = httpContext.RequestServices.GetService<TimeProvider>() ?? TimeProvider.System;
        bool isRoot = AuthClaims.HasTrueClaim(httpContext.User, AuthClaims.IsRootClaimType);
        bool isRootOrGlobalAdmin = IsRootOrGlobalAdmin(httpContext.User);
        Guid? expectedWorkspaceId = null;

        if (job.Scope == BackupArchiveScope.GlobalInstance)
        {
            if (!isRoot || !AuthClaims.IsStepUpElevated(httpContext.User, timeProvider))
            {
                return Results.StatusCode(StatusCodes.Status403Forbidden);
            }
        }
        else
        {
            if (!job.WorkspaceId.HasValue || job.WorkspaceId.Value == Guid.Empty)
            {
                return Results.NotFound();
            }

            WorkspaceAuthorizationOutcome auth = await AuthorizeWorkspaceRequestAsync(
                httpContext,
                BuiltInPermissionKeys.UiWorkspaceBackup,
                job.WorkspaceId.Value,
                cancellationToken).ConfigureAwait(false);
            if (auth.FailureResult is not null)
            {
                return auth.FailureResult;
            }

            if (isRootOrGlobalAdmin && auth.IsCrossWorkspaceTarget && !AuthClaims.IsStepUpElevated(httpContext.User, timeProvider))
            {
                return Results.StatusCode(StatusCodes.Status403Forbidden);
            }

            expectedWorkspaceId = job.WorkspaceId.Value;
        }

        BackupDownloadHandle? handle = await backupService
            .OpenDownloadStreamAsync(
                jobId,
                expectedWorkspaceId,
                AuthClaims.GetPanelUserId(httpContext.User),
                httpContext.User.Identity?.Name,
                cancellationToken)
            .ConfigureAwait(false);
        if (handle is null)
        {
            return Results.NotFound();
        }

        if (!string.IsNullOrWhiteSpace(handle.Job.Sha256))
        {
            httpContext.Response.Headers[BackupSha256HeaderName] = handle.Job.Sha256;
        }

        string fileName = ResolveDownloadFileName(handle.Job);
        return Results.File(handle.Content, "application/octet-stream", fileName, enableRangeProcessing: true);
    }

    /// <summary>
    /// Handles <c>DELETE /workspace/backup/jobs/{jobId:guid}</c>, enforcing antiforgery, step-up MFA elevation,
    /// and scope-appropriate authorization before deleting the staged backup artifact.
    /// </summary>
    /// <param name="jobId">The backup job identifier.</param>
    /// <param name="httpContext">The current HTTP context.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns><c>204 No Content</c> on deletion, or an HTTP error status.</returns>
    private static async Task<IResult> HandleDeleteBackupJobAsync(
        Guid jobId,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        IResult? guardFailure = await ValidateAntiforgeryAndStepUpAsync(httpContext).ConfigureAwait(false);
        if (guardFailure is not null)
        {
            return guardFailure;
        }

        IWorkspaceBackupService? backupService = httpContext.RequestServices.GetService<IWorkspaceBackupService>();
        if (backupService is null)
        {
            return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
        }

        WorkspaceBackupJob? job = await backupService.GetJobAsync(jobId, cancellationToken).ConfigureAwait(false);
        if (job is null)
        {
            return Results.NotFound();
        }

        Guid? expectedWorkspaceId = null;
        if (job.Scope == BackupArchiveScope.GlobalInstance)
        {
            if (!AuthClaims.HasTrueClaim(httpContext.User, AuthClaims.IsRootClaimType))
            {
                return Results.StatusCode(StatusCodes.Status403Forbidden);
            }
        }
        else
        {
            if (!job.WorkspaceId.HasValue || job.WorkspaceId.Value == Guid.Empty)
            {
                return Results.NotFound();
            }

            WorkspaceAuthorizationOutcome auth = await AuthorizeWorkspaceRequestAsync(
                httpContext,
                BuiltInPermissionKeys.UiWorkspaceBackup,
                job.WorkspaceId.Value,
                cancellationToken).ConfigureAwait(false);
            if (auth.FailureResult is not null)
            {
                return auth.FailureResult;
            }

            expectedWorkspaceId = job.WorkspaceId.Value;
        }

        if (job.Status is WorkspaceBackupJobStatus.Queued or WorkspaceBackupJobStatus.Running)
        {
            return Results.Conflict(new { error = "Cannot delete a backup job while it is queued or running." });
        }

        bool deleted = await backupService
            .DeleteBackupAsync(
                jobId,
                expectedWorkspaceId,
                AuthClaims.GetPanelUserId(httpContext.User),
                httpContext.User.Identity?.Name,
                cancellationToken)
            .ConfigureAwait(false);

        return deleted ? Results.NoContent() : Results.NotFound();
    }

    /// <summary>
    /// Handles <c>POST /workspace/backup/import</c>, validating header antiforgery and step-up MFA elevation,
    /// streaming the multipart archive to a bounded temporary file (300 MiB + 256 KiB), and returning <see cref="WorkspaceArchiveImportSummary"/>.
    /// </summary>
    /// <param name="httpContext">The current HTTP context.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns><c>200 OK</c> with <see cref="WorkspaceArchiveImportSummary"/>, or an HTTP error result.</returns>
    private static async Task<IResult> HandleImportWorkspaceBackupAsync(
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        IResult? guardFailure = await ValidateStreamingAntiforgeryAndStepUpAsync(httpContext).ConfigureAwait(false);
        if (guardFailure is not null)
        {
            return guardFailure;
        }

        WorkspaceAuthorizationOutcome auth = await AuthorizeWorkspaceRequestAsync(
            httpContext,
            BuiltInPermissionKeys.UiWorkspaceBackup,
            explicitWorkspaceId: null,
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

        MultipartUploadResult upload = await StreamBackupMultipartToTempFileAsync(
            httpContext,
            _maxWorkspaceBackupUploadBytes,
            cancellationToken).ConfigureAwait(false);
        if (upload.FailureResult is not null)
        {
            return upload.FailureResult;
        }

        try
        {
            FileStream fileStream = new(
                upload.TempFilePath!,
                FileMode.Open,
                FileAccess.Read,
                FileShare.Read,
                _uploadCopyBufferBytes,
                useAsync: true);

            WorkspaceArchiveImportSummary summary;
            await using (fileStream.ConfigureAwait(false))
            {
                summary = await portableArchiveService
                    .ImportWorkspaceZipAsync(auth.Workspace!.Workspace.Id, fileStream, upload.ConflictMode, cancellationToken)
                    .ConfigureAwait(false);
            }

            IWorkspaceBackupService? backupService = httpContext.RequestServices.GetService<IWorkspaceBackupService>();
            if (backupService is not null)
            {
                await backupService.RecordRestoreAuditAsync(
                    BackupArchiveScope.Workspace,
                    auth.Workspace.Workspace.Id,
                    AuthClaims.GetPanelUserId(httpContext.User),
                    httpContext.User.Identity?.Name,
                    string.IsNullOrWhiteSpace(upload.OriginalFileName) ? "uploaded.sabackup" : upload.OriginalFileName,
                    cancellationToken).ConfigureAwait(false);
            }

            return Results.Ok(summary);
        }
        catch (Exception ex) when (ex is InvalidDataException or JsonException or IOException or ArgumentException)
        {
            return Results.BadRequest(new { error = ex.Message });
        }
        finally
        {
            TryDeleteTempFile(upload.TempFilePath);
        }
    }

    /// <summary>
    /// Handles <c>POST /admin/backup/global/jobs</c>, strictly restricted to Root operators with antiforgery and step-up MFA elevation.
    /// </summary>
    /// <param name="httpContext">The current HTTP context.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns><c>202 Accepted</c> with job metadata, or a structured error status.</returns>
    private static async Task<IResult> HandleCreateGlobalBackupJobAsync(
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        IResult? guardFailure = await ValidateAntiforgeryAndStepUpAsync(httpContext).ConfigureAwait(false);
        if (guardFailure is not null)
        {
            return guardFailure;
        }

        (bool validPayload, CreateGlobalBackupJobRequest? payload) =
            await TryReadOptionalJsonAsync<CreateGlobalBackupJobRequest>(httpContext, cancellationToken).ConfigureAwait(false);
        if (!validPayload)
        {
            return Results.BadRequest(new { error = "Invalid global backup job request payload." });
        }

        IWorkspaceBackupService? backupService = httpContext.RequestServices.GetService<IWorkspaceBackupService>();
        if (backupService is null)
        {
            return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
        }

        GlobalInstanceBackupOptions options = new()
        {
            IncludeAllWorkspaces = payload?.IncludeAllWorkspaces ?? false,
            WorkspaceOptions = new WorkspaceBackupOptions
            {
                IncludeAutomationAndScripts = payload?.IncludeAutomationAndScripts ?? true,
                IncludeOverlays = payload?.IncludeOverlays ?? true,
                IncludeEngagementAndLoyalty = payload?.IncludeEngagementAndLoyalty ?? true,
                IncludeMediaAssets = payload?.IncludeMediaAssets ?? false,
            },
        };

        WorkspaceBackupRequestResult result = await backupService
            .RequestGlobalBackupAsync(
                options,
                AuthClaims.GetPanelUserId(httpContext.User),
                httpContext.User.Identity?.Name,
                cancellationToken)
            .ConfigureAwait(false);

        TimeProvider timeProvider = httpContext.RequestServices.GetService<TimeProvider>() ?? TimeProvider.System;
        if (!result.IsAccepted || result.Job is null)
        {
            return MapBackupRequestFailure(result, httpContext, timeProvider);
        }

        string downloadUrl = $"/workspace/backup/jobs/{result.Job.Id:D}/download";
        return Results.Accepted(
            uri: null,
            value: ToJobDto(result.Job, downloadUrl));
    }

    /// <summary>
    /// Handles <c>GET /admin/backup/global/jobs</c>, listing global instance backup jobs and storage summary for elevated Root operators.
    /// </summary>
    /// <param name="httpContext">The current HTTP context.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The global instance backup job list and storage report.</returns>
    private static async Task<IResult> HandleListGlobalBackupJobsAsync(
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        TimeProvider timeProvider = httpContext.RequestServices.GetService<TimeProvider>() ?? TimeProvider.System;
        if (!AuthClaims.IsStepUpElevated(httpContext.User, timeProvider))
        {
            return Results.StatusCode(StatusCodes.Status403Forbidden);
        }

        IWorkspaceBackupService? backupService = httpContext.RequestServices.GetService<IWorkspaceBackupService>();
        if (backupService is null)
        {
            return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
        }

        BackupJobPagedResult paged = await backupService
            .ListAllJobsAsync(new BackupJobQueryFilter(Scope: BackupArchiveScope.GlobalInstance, Skip: 0, Take: _defaultJobListLimit), cancellationToken)
            .ConfigureAwait(false);
        BackupStorageReport storage = await backupService
            .GetStorageSummaryAsync(workspaceId: null, cancellationToken)
            .ConfigureAwait(false);

        List<BackupJobDto> dtos = [.. paged.Items.Select(static job =>
            ToJobDto(job, job.Status == WorkspaceBackupJobStatus.Ready ? $"/workspace/backup/jobs/{job.Id:D}/download" : null))];
        return Results.Ok(new BackupJobListResponse(dtos, paged.TotalCount, storage));
    }

    /// <summary>
    /// Handles <c>POST /admin/backup/global/import</c>, strictly restricted to Root operators with header antiforgery and step-up MFA elevation.
    /// </summary>
    /// <param name="httpContext">The current HTTP context.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns><c>200 OK</c> with <see cref="GlobalInstanceArchiveImportSummary"/>, or an HTTP error status.</returns>
    private static async Task<IResult> HandleImportGlobalBackupAsync(
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        IResult? guardFailure = await ValidateStreamingAntiforgeryAndStepUpAsync(httpContext).ConfigureAwait(false);
        if (guardFailure is not null)
        {
            return guardFailure;
        }

        IWorkspacePortableArchiveService? portableArchiveService = httpContext.RequestServices.GetService<IWorkspacePortableArchiveService>();
        if (portableArchiveService is null)
        {
            return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
        }

        long maxUploadBytes = _maxGlobalBackupPayloadCapBytes + _multipartOverheadBytes;
        IInstanceSettingsService? settingsService = httpContext.RequestServices.GetService<IInstanceSettingsService>();
        if (settingsService is not null)
        {
            InstanceSettings settings = await settingsService.GetAsync(cancellationToken).ConfigureAwait(false);
            if (settings.MaxGlobalBackupStorageBytes > 0)
            {
                long capped = Math.Min(settings.MaxGlobalBackupStorageBytes, _maxGlobalBackupPayloadCapBytes);
                maxUploadBytes = capped + _multipartOverheadBytes;
            }
        }

        MultipartUploadResult upload = await StreamBackupMultipartToTempFileAsync(
            httpContext,
            maxUploadBytes,
            cancellationToken).ConfigureAwait(false);
        if (upload.FailureResult is not null)
        {
            return upload.FailureResult;
        }

        try
        {
            Guid? actorUserId = AuthClaims.GetPanelUserId(httpContext.User);
            FileStream fileStream = new(
                upload.TempFilePath!,
                FileMode.Open,
                FileAccess.Read,
                FileShare.Read,
                _uploadCopyBufferBytes,
                useAsync: true);

            GlobalInstanceArchiveImportSummary summary;
            await using (fileStream.ConfigureAwait(false))
            {
                summary = await portableArchiveService
                    .ImportGlobalZipAsync(fileStream, upload.ConflictMode, actorUserId, cancellationToken)
                    .ConfigureAwait(false);
            }

            IWorkspaceBackupService? backupService = httpContext.RequestServices.GetService<IWorkspaceBackupService>();
            if (backupService is not null)
            {
                await backupService.RecordRestoreAuditAsync(
                    BackupArchiveScope.GlobalInstance,
                    workspaceId: null,
                    actorUserId,
                    httpContext.User.Identity?.Name,
                    string.IsNullOrWhiteSpace(upload.OriginalFileName) ? "uploaded-global.sabackup" : upload.OriginalFileName,
                    cancellationToken).ConfigureAwait(false);
            }

            return Results.Ok(summary);
        }
        catch (Exception ex) when (ex is InvalidDataException or JsonException or IOException or ArgumentException)
        {
            return Results.BadRequest(new { error = ex.Message });
        }
        finally
        {
            TryDeleteTempFile(upload.TempFilePath);
        }
    }

    /// <summary>
    /// Validates the antiforgery token for the current HTTP request.
    /// </summary>
    /// <param name="httpContext">The current HTTP context.</param>
    /// <returns>An HTTP 400 result if invalid; otherwise, <see langword="null"/>.</returns>
    private static async Task<IResult?> ValidateAntiforgeryAsync(HttpContext httpContext)
    {
        IAntiforgery antiforgery = httpContext.RequestServices.GetRequiredService<IAntiforgery>();
        try
        {
            await antiforgery.ValidateRequestAsync(httpContext).ConfigureAwait(false);
            return null;
        }
        catch (AntiforgeryValidationException)
        {
            return Results.BadRequest("Invalid antiforgery token.");
        }
    }

    /// <summary>
    /// Validates both antiforgery token and step-up MFA elevation window.
    /// </summary>
    /// <param name="httpContext">The current HTTP context.</param>
    /// <returns>An HTTP error result on failure; otherwise, <see langword="null"/>.</returns>
    private static async Task<IResult?> ValidateAntiforgeryAndStepUpAsync(HttpContext httpContext)
    {
        IResult? antiforgeryFailure = await ValidateAntiforgeryAsync(httpContext).ConfigureAwait(false);
        if (antiforgeryFailure is not null)
        {
            return antiforgeryFailure;
        }

        TimeProvider timeProvider = httpContext.RequestServices.GetService<TimeProvider>() ?? TimeProvider.System;
        return !AuthClaims.IsStepUpElevated(httpContext.User, timeProvider)
            ? Results.StatusCode(StatusCodes.Status403Forbidden)
            : null;
    }

    /// <summary>
    /// Validates header-based antiforgery before streaming multipart content so ASP.NET Core never buffers the upload body into form memory.
    /// </summary>
    /// <param name="httpContext">The current HTTP context.</param>
    /// <returns>An HTTP error result on failure; otherwise, <see langword="null"/>.</returns>
    private static async Task<IResult?> ValidateStreamingAntiforgeryAndStepUpAsync(HttpContext httpContext)
    {
        string headerName = httpContext.RequestServices.GetService<IOptions<AntiforgeryOptions>>()?.Value.HeaderName
            ?? "RequestVerificationToken";
        return string.IsNullOrWhiteSpace(headerName) || !httpContext.Request.Headers.TryGetValue(headerName, out Microsoft.Extensions.Primitives.StringValues values)
            || string.IsNullOrWhiteSpace(values.FirstOrDefault())
            ? Results.BadRequest("Missing antiforgery token header.")
            : await ValidateAntiforgeryAndStepUpAsync(httpContext).ConfigureAwait(false);
    }

    /// <summary>
    /// Streams a multipart backup upload directly into a bounded temporary file on disk without loading the archive into memory.
    /// </summary>
    /// <param name="httpContext">The current HTTP context.</param>
    /// <param name="maxRequestBodyBytes">The maximum permitted request body size in bytes.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="MultipartUploadResult"/> holding the temp file path and conflict mode, or a failure result.</returns>
    private static async Task<MultipartUploadResult> StreamBackupMultipartToTempFileAsync(
        HttpContext httpContext,
        long maxRequestBodyBytes,
        CancellationToken cancellationToken)
    {
        if (!MediaTypeHeaderValue.TryParse(httpContext.Request.ContentType, out MediaTypeHeaderValue? contentType)
            || !contentType.MediaType.Equals("multipart/form-data", StringComparison.OrdinalIgnoreCase))
        {
            return MultipartUploadResult.Fail(Results.BadRequest(new { error = "Request Content-Type must be multipart/form-data." }));
        }

        string? boundary = HeaderUtilities.RemoveQuotes(contentType.Boundary).Value;
        if (string.IsNullOrWhiteSpace(boundary))
        {
            return MultipartUploadResult.Fail(Results.BadRequest(new { error = "Missing multipart boundary." }));
        }

        if (httpContext.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } bodySizeFeature)
        {
            bodySizeFeature.MaxRequestBodySize = maxRequestBodyBytes;
        }

        if (httpContext.Request.ContentLength is long contentLength && contentLength > maxRequestBodyBytes)
        {
            return MultipartUploadResult.Fail(Results.Json(
                new { error = "Backup upload exceeds the maximum allowed archive size." },
                statusCode: StatusCodes.Status413PayloadTooLarge));
        }

        WorkspaceArchiveConflictMode conflictMode = ParseConflictMode(httpContext.Request.Query["conflictMode"].FirstOrDefault());
        MultipartReader reader = new(boundary, httpContext.Request.Body);
        string? tempFilePath = null;
        string? originalFileName = null;
        bool receivedFile = false;

        try
        {
            int sectionCount = 0;
            MultipartSection? section;
            while ((section = await reader.ReadNextSectionAsync(cancellationToken).ConfigureAwait(false)) is not null)
            {
                sectionCount++;
                if (sectionCount > _maxMultipartSections)
                {
                    TryDeleteTempFile(tempFilePath);
                    return MultipartUploadResult.Fail(Results.BadRequest(new { error = $"Multipart upload exceeds the maximum of {_maxMultipartSections} sections." }));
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
                    if (fieldName.Equals("conflictMode", StringComparison.OrdinalIgnoreCase))
                    {
                        conflictMode = ParseConflictMode(fieldValue);
                    }

                    continue;
                }

                if (receivedFile)
                {
                    continue;
                }

                receivedFile = true;
                originalFileName = HeaderUtilities.RemoveQuotes(disposition.FileNameStar.HasValue ? disposition.FileNameStar : disposition.FileName).Value;
                tempFilePath = Path.Combine(Path.GetTempPath(), $"sa-backup-import-{Guid.NewGuid():N}.tmp");

                FileStream output = new(
                    tempFilePath,
                    FileMode.CreateNew,
                    FileAccess.Write,
                    FileShare.None,
                    _uploadCopyBufferBytes,
                    useAsync: true);

                long totalBytes = 0;
                byte[] buffer = new byte[_uploadCopyBufferBytes];
                await using (output.ConfigureAwait(false))
                {
                    while (true)
                    {
                        int bytesRead = await section.Body.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
                        if (bytesRead == 0)
                        {
                            break;
                        }

                        totalBytes += bytesRead;
                        if (totalBytes > maxRequestBodyBytes)
                        {
                            await output.DisposeAsync().ConfigureAwait(false);
                            TryDeleteTempFile(tempFilePath);
                            return MultipartUploadResult.Fail(Results.Json(
                                new { error = "Backup upload exceeds the maximum allowed archive size." },
                                statusCode: StatusCodes.Status413PayloadTooLarge));
                        }

                        await output.WriteAsync(buffer.AsMemory(0, bytesRead), cancellationToken).ConfigureAwait(false);
                    }

                    await output.FlushAsync(cancellationToken).ConfigureAwait(false);
                }

                if (totalBytes == 0)
                {
                    TryDeleteTempFile(tempFilePath);
                    return MultipartUploadResult.Fail(Results.BadRequest(new { error = "Uploaded backup file is empty." }));
                }
            }
        }
        catch (BadHttpRequestException ex) when (ex.StatusCode == StatusCodes.Status413PayloadTooLarge)
        {
            TryDeleteTempFile(tempFilePath);
            return MultipartUploadResult.Fail(Results.Json(
                new { error = "Backup upload exceeds the maximum allowed archive size." },
                statusCode: StatusCodes.Status413PayloadTooLarge));
        }
        catch
        {
            TryDeleteTempFile(tempFilePath);
            throw;
        }

        return receivedFile && tempFilePath is not null
            ? new MultipartUploadResult(tempFilePath, originalFileName, conflictMode, null)
            : MultipartUploadResult.Fail(Results.BadRequest(new { error = "No backup file section was included in the multipart upload." }));
    }

    /// <summary>
    /// Parses a conflict mode string, defaulting to <see cref="WorkspaceArchiveConflictMode.SkipExisting"/>.
    /// </summary>
    /// <param name="rawValue">The raw query or form string.</param>
    /// <returns>The parsed <see cref="WorkspaceArchiveConflictMode"/>.</returns>
    private static WorkspaceArchiveConflictMode ParseConflictMode(string? rawValue) =>
        Enum.TryParse(rawValue?.Trim(), ignoreCase: true, out WorkspaceArchiveConflictMode parsed)
        && Enum.IsDefined(parsed)
            ? parsed
            : WorkspaceArchiveConflictMode.SkipExisting;

    /// <summary>
    /// Reads a small multipart form metadata field while enforcing <see cref="_maxFormFieldBytes"/>.
    /// </summary>
    /// <param name="body">The multipart section body stream.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The decoded UTF-8 field text.</returns>
    private static async Task<string> ReadSmallFormFieldAsync(Stream body, CancellationToken cancellationToken)
    {
        using MemoryStream buffer = new();
        byte[] chunk = new byte[1024];
        int total = 0;

        while (true)
        {
            int read = await body.ReadAsync(chunk, cancellationToken).ConfigureAwait(false);
            if (read == 0)
            {
                break;
            }

            total += read;
            if (total > _maxFormFieldBytes)
            {
                throw new InvalidDataException("Multipart metadata field exceeded the maximum allowed length.");
            }

            await buffer.WriteAsync(chunk.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
        }

        return Encoding.UTF8.GetString(buffer.GetBuffer(), 0, (int)buffer.Length);
    }

    /// <summary>
    /// Attempts to deserialize an optional JSON request body when present.
    /// </summary>
    /// <typeparam name="T">The expected JSON payload type.</typeparam>
    /// <param name="httpContext">The current HTTP context.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A tuple indicating payload validity and the deserialized instance (or <see langword="null"/> when empty).</returns>
    private static async Task<(bool IsValid, T? Payload)> TryReadOptionalJsonAsync<T>(
        HttpContext httpContext,
        CancellationToken cancellationToken)
        where T : class
    {
        if (!httpContext.Request.HasJsonContentType() || httpContext.Request.ContentLength is 0)
        {
            return (true, null);
        }

        try
        {
            T? payload = await httpContext.Request.ReadFromJsonAsync<T>(cancellationToken).ConfigureAwait(false);
            return (true, payload);
        }
        catch (JsonException)
        {
            return (false, null);
        }
    }

    /// <summary>
    /// Determines whether <paramref name="principal"/> holds Root or Global Admin privilege without pending MFA.
    /// </summary>
    /// <param name="principal">The user claims principal.</param>
    /// <returns><see langword="true"/> when Root or Global Admin; otherwise, <see langword="false"/>.</returns>
    private static bool IsRootOrGlobalAdmin(ClaimsPrincipal principal) =>
        principal.Identity?.IsAuthenticated == true
        && !AuthClaims.HasTrueClaim(principal, AuthClaims.MfaPendingClaimType)
        && (AuthClaims.HasTrueClaim(principal, AuthClaims.IsRootClaimType)
            || AuthClaims.HasTrueClaim(principal, AuthClaims.IsGlobalAdminClaimType));

    /// <summary>
    /// Resolves the active accessible workspace for <paramref name="httpContext"/> and verifies
    /// <paramref name="requiredPermission"/> via <see cref="PanelActorResolver"/>.
    /// </summary>
    /// <param name="httpContext">The current HTTP context.</param>
    /// <param name="requiredPermission">The required workspace permission key.</param>
    /// <param name="explicitWorkspaceId">Optional explicit workspace identifier overriding query/cookie selection.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The resolved workspace or a failure <see cref="IResult"/>.</returns>
    private static async ValueTask<WorkspaceAuthorizationOutcome> AuthorizeWorkspaceRequestAsync(
        HttpContext httpContext,
        string requiredPermission,
        Guid? explicitWorkspaceId,
        CancellationToken cancellationToken)
    {
        ClaimsPrincipal principal = httpContext.User;
        if (principal.Identity?.IsAuthenticated != true
            || AuthClaims.HasTrueClaim(principal, AuthClaims.MfaPendingClaimType))
        {
            return new WorkspaceAuthorizationOutcome(null, false, Results.Challenge());
        }

        Guid? requestedWorkspaceId = explicitWorkspaceId;
        if (!requestedWorkspaceId.HasValue)
        {
            string? rawWorkspaceId = httpContext.Request.Query["workspaceId"].FirstOrDefault();
            if (!string.IsNullOrWhiteSpace(rawWorkspaceId))
            {
                if (!Guid.TryParse(rawWorkspaceId.Trim(), out Guid parsedWorkspaceId) || parsedWorkspaceId == Guid.Empty)
                {
                    return new WorkspaceAuthorizationOutcome(null, false, Results.BadRequest("Invalid workspaceId parameter."));
                }

                requestedWorkspaceId = parsedWorkspaceId;
            }
        }
        else if (requestedWorkspaceId.Value == Guid.Empty)
        {
            return new WorkspaceAuthorizationOutcome(null, false, Results.BadRequest("Invalid workspaceId parameter."));
        }

        IPanelUserStore? panelUserStore = httpContext.RequestServices.GetService<IPanelUserStore>();
        IWorkspaceAccessService? workspaceAccessService = httpContext.RequestServices.GetService<IWorkspaceAccessService>();
        Guid? panelUserId = AuthClaims.GetPanelUserId(principal);

        AccessibleWorkspace? activeWorkspace = null;
        bool isCrossWorkspaceTarget = false;

        if (panelUserStore is not null && workspaceAccessService is not null && panelUserId.HasValue)
        {
            PanelUser? user = await panelUserStore.GetByIdAsync(panelUserId.Value, cancellationToken).ConfigureAwait(false);
            if (user is null)
            {
                return new WorkspaceAuthorizationOutcome(null, false, Results.Challenge());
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

            AccessibleWorkspace? preferredWorkspace = SelectPreferredWorkspace(httpContext, principal, accessible);

            if (requestedWorkspaceId.HasValue)
            {
                AccessibleWorkspace? requestedMatch = accessible.FirstOrDefault(w =>
                    w.Workspace.Id == requestedWorkspaceId.Value && w.AuthStatus == WorkspaceSessionAuthStatus.Ready);
                if (requestedMatch is null)
                {
                    return new WorkspaceAuthorizationOutcome(null, false, Results.Forbid());
                }

                activeWorkspace = requestedMatch;
                isCrossWorkspaceTarget = preferredWorkspace is null || preferredWorkspace.Workspace.Id != requestedMatch.Workspace.Id;
            }
            else
            {
                activeWorkspace = preferredWorkspace;
            }
        }
        else
        {
            IWorkspaceSessionContext? sessionContext = httpContext.RequestServices.GetService<IWorkspaceSessionContext>();
            if (sessionContext?.ActiveWorkspace is not null)
            {
                if (requestedWorkspaceId.HasValue && sessionContext.ActiveWorkspace.Workspace.Id != requestedWorkspaceId.Value)
                {
                    return new WorkspaceAuthorizationOutcome(null, false, Results.Forbid());
                }

                activeWorkspace = sessionContext.ActiveWorkspace;
            }
        }

        if (activeWorkspace is null)
        {
            return new WorkspaceAuthorizationOutcome(null, false, Results.NotFound("No accessible workspace is currently selected."));
        }

        IPermissionService? permissionService = httpContext.RequestServices.GetService<IPermissionService>();
        IReadOnlyList<PlatformUserIdentity> actors = await PanelActorResolver
            .ResolveActorsAsync(principal, activeWorkspace, panelUserStore, cancellationToken)
            .ConfigureAwait(false);

        bool isAllowed = await PanelActorResolver
            .IsAnyActorAllowedAsync(permissionService, activeWorkspace.Workspace.Id, actors, requiredPermission, cancellationToken)
            .ConfigureAwait(false);

        return isAllowed
            ? new WorkspaceAuthorizationOutcome(activeWorkspace, isCrossWorkspaceTarget, null)
            : new WorkspaceAuthorizationOutcome(null, false, Results.Forbid());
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
    /// Performs best-effort deletion of a temporary upload file.
    /// </summary>
    /// <param name="path">The temporary file path, if any.</param>
    private static void TryDeleteTempFile(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return;
        }

        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (IOException)
        {
            // Best-effort temp cleanup.
        }
        catch (UnauthorizedAccessException)
        {
            // Best-effort temp cleanup.
        }
    }

    /// <summary>
    /// Encapsulates the outcome of workspace and permission resolution for an export endpoint request.
    /// </summary>
    /// <param name="Workspace">The authorized active workspace, if successful.</param>
    /// <param name="IsCrossWorkspaceTarget">Whether an explicit workspace identifier differed from the operator's preferred workspace.</param>
    /// <param name="FailureResult">The HTTP failure result to return if unauthorized or missing.</param>
    private sealed record WorkspaceAuthorizationOutcome(
        AccessibleWorkspace? Workspace,
        bool IsCrossWorkspaceTarget,
        IResult? FailureResult);

    /// <summary>
    /// Encapsulates the outcome of streaming a multipart backup archive upload to a temporary file.
    /// </summary>
    /// <param name="TempFilePath">Path to the bounded temporary file on disk when upload succeeded.</param>
    /// <param name="OriginalFileName">Original client-provided filename, if any.</param>
    /// <param name="ConflictMode">Resolved import conflict resolution policy.</param>
    /// <param name="FailureResult">HTTP failure result when validation or bounds checks failed.</param>
    private sealed record MultipartUploadResult(
        string? TempFilePath,
        string? OriginalFileName,
        WorkspaceArchiveConflictMode ConflictMode,
        IResult? FailureResult)
    {
        /// <summary>
        /// Creates a failed <see cref="MultipartUploadResult"/> carrying <paramref name="failureResult"/>.
        /// </summary>
        /// <param name="failureResult">The HTTP failure result.</param>
        /// <returns>A failed upload outcome.</returns>
        public static MultipartUploadResult Fail(IResult failureResult) =>
            new(null, null, WorkspaceArchiveConflictMode.SkipExisting, failureResult);
    }

    /// <summary>
    /// Optional JSON request payload for <c>POST /workspace/backup/jobs</c>.
    /// </summary>
    /// <param name="WorkspaceId">Optional explicit workspace identifier (triggers cross-workspace step-up check for admins).</param>
    /// <param name="IncludeAutomationAndScripts">Whether to include Action Blocks, triggers, and scripts.</param>
    /// <param name="IncludeOverlays">Whether to include overlays and related metadata.</param>
    /// <param name="IncludeEngagementAndLoyalty">Whether to include engagement, loyalty, and moderation records.</param>
    /// <param name="IncludeMediaAssets">Whether to bundle uploaded binary media blobs.</param>
    /// <param name="BypassCooldown">Optional cooldown bypass request (honored only for Root and Global Admin).</param>
    internal sealed record CreateWorkspaceBackupJobRequest(
        Guid? WorkspaceId = null,
        bool? IncludeAutomationAndScripts = null,
        bool? IncludeOverlays = null,
        bool? IncludeEngagementAndLoyalty = null,
        bool? IncludeMediaAssets = null,
        bool? BypassCooldown = null);

    /// <summary>
    /// Optional JSON request payload for <c>POST /admin/backup/global/jobs</c>.
    /// </summary>
    /// <param name="IncludeAllWorkspaces">Whether to bundle all workspaces inside the global archive.</param>
    /// <param name="IncludeAutomationAndScripts">Whether to include automation and scripts for bundled workspaces.</param>
    /// <param name="IncludeOverlays">Whether to include overlays for bundled workspaces.</param>
    /// <param name="IncludeEngagementAndLoyalty">Whether to include engagement and loyalty records for bundled workspaces.</param>
    /// <param name="IncludeMediaAssets">Whether to include uploaded media assets for bundled workspaces.</param>
    /// <param name="BypassCooldown">Optional cooldown bypass hint (global backups ignore cooldowns).</param>
    internal sealed record CreateGlobalBackupJobRequest(
        bool? IncludeAllWorkspaces = null,
        bool? IncludeAutomationAndScripts = null,
        bool? IncludeOverlays = null,
        bool? IncludeEngagementAndLoyalty = null,
        bool? IncludeMediaAssets = null,
        bool? BypassCooldown = null);

    /// <summary>
    /// Structured JSON error payload returned when a backup job request is rejected.
    /// </summary>
    /// <param name="Error">Human-readable error description.</param>
    /// <param name="Code">Machine-readable rejection code.</param>
    /// <param name="RetryAfterUtc">Optional UTC timestamp when cooldown expires.</param>
    internal sealed record BackupErrorResponse(
        string Error,
        string Code,
        DateTimeOffset? RetryAfterUtc);

    /// <summary>
    /// Non-secret DTO representing a managed backup job.
    /// </summary>
    /// <param name="Id">The job identifier.</param>
    /// <param name="Scope">The archive scope.</param>
    /// <param name="WorkspaceId">The owning workspace identifier, if workspace-scoped.</param>
    /// <param name="InitiatedByDisplayName">Snapshot display name of the initiating actor.</param>
    /// <param name="Status">Current lifecycle status.</param>
    /// <param name="ProgressPercent">Progress percentage (0–100).</param>
    /// <param name="StageKey">Machine-readable stage key.</param>
    /// <param name="OptionsJson">Serialized export options JSON.</param>
    /// <param name="FileName">Archive download filename when ready.</param>
    /// <param name="SizeBytes">Archive size in bytes when ready.</param>
    /// <param name="Sha256">SHA-256 hex digest when ready.</param>
    /// <param name="ErrorMessage">Error message when failed.</param>
    /// <param name="CreatedAtUtc">UTC creation timestamp.</param>
    /// <param name="StartedAtUtc">UTC start timestamp.</param>
    /// <param name="CompletedAtUtc">UTC completion timestamp.</param>
    /// <param name="ExpiresAtUtc">UTC expiration timestamp.</param>
    /// <param name="DeletedAtUtc">UTC deletion timestamp.</param>
    /// <param name="DownloadUrl">Relative download URL when ready.</param>
    internal sealed record BackupJobDto(
        Guid Id,
        BackupArchiveScope Scope,
        Guid? WorkspaceId,
        string? InitiatedByDisplayName,
        WorkspaceBackupJobStatus Status,
        int ProgressPercent,
        string? StageKey,
        string OptionsJson,
        string? FileName,
        long? SizeBytes,
        string? Sha256,
        string? ErrorMessage,
        DateTimeOffset CreatedAtUtc,
        DateTimeOffset? StartedAtUtc,
        DateTimeOffset? CompletedAtUtc,
        DateTimeOffset? ExpiresAtUtc,
        DateTimeOffset? DeletedAtUtc,
        string? DownloadUrl);

    /// <summary>
    /// Response payload for backup job list queries including storage utilization and quota metrics.
    /// </summary>
    /// <param name="Jobs">The matching backup job DTOs.</param>
    /// <param name="TotalCount">Total number of matching backup jobs.</param>
    /// <param name="Storage">Effective storage usage and quota summary.</param>
    internal sealed record BackupJobListResponse(
        IReadOnlyList<BackupJobDto> Jobs,
        int TotalCount,
        BackupStorageReport Storage);
}
