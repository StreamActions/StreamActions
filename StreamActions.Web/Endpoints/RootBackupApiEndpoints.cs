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
using Microsoft.Extensions.Logging;
using StreamActions.Core.Entities.Workspaces;
using StreamActions.Core.Security;
using StreamActions.Core.Workspaces;
using StreamActions.Web.Security;
using System.Diagnostics.CodeAnalysis;
using System.Text.Json;

namespace StreamActions.Web.Endpoints;

/// <summary>
/// Maps root-only personal access token (<c>sa_rt_...</c>) HTTP API endpoints for automated backup scheduling,
/// monitoring, downloading, and staged-artifact cleanup. Restore endpoints are intentionally excluded.
/// </summary>
internal static partial class RootBackupApiEndpoints
{
    /// <summary>
    /// Default page size applied when callers omit <c>pageSize</c>.
    /// </summary>
    private const int _defaultPageSize = 50;

    /// <summary>
    /// Maximum allowed page size for paged root API queries.
    /// </summary>
    private const int _maxPageSize = 100;

    /// <summary>
    /// Maps <c>/api/v1/root/workspaces</c> and <c>/api/v1/root/backups/...</c> endpoints.
    /// </summary>
    /// <param name="endpoints">The endpoint route builder.</param>
    /// <returns>The configured <see cref="IEndpointRouteBuilder"/>.</returns>
    internal static IEndpointRouteBuilder MapRootBackupApiEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        _ = endpoints.MapGet("/api/v1/root/workspaces", HandleListWorkspacesAsync)
            .DisableAntiforgery()
            .RequireRateLimiting(RateLimitPolicyNames.ApiRootBackupsRead);

        _ = endpoints.MapPost("/api/v1/root/backups/global/jobs", HandleCreateGlobalBackupJobAsync)
            .DisableAntiforgery()
            .RequireRateLimiting(RateLimitPolicyNames.ApiRootBackupsWrite);

        _ = endpoints.MapPost("/api/v1/root/workspaces/{workspaceId:guid}/backups/jobs", HandleCreateWorkspaceBackupJobAsync)
            .DisableAntiforgery()
            .RequireRateLimiting(RateLimitPolicyNames.ApiRootBackupsWrite);

        _ = endpoints.MapGet("/api/v1/root/backups/jobs", HandleListBackupJobsAsync)
            .DisableAntiforgery()
            .RequireRateLimiting(RateLimitPolicyNames.ApiRootBackupsRead);

        _ = endpoints.MapGet("/api/v1/root/backups/jobs/{jobId:guid}", HandleGetBackupJobStatusAsync)
            .DisableAntiforgery()
            .RequireRateLimiting(RateLimitPolicyNames.ApiRootBackupsRead);

        _ = endpoints.MapGet("/api/v1/root/backups/jobs/{jobId:guid}/download", HandleDownloadBackupJobAsync)
            .DisableAntiforgery()
            .RequireRateLimiting(RateLimitPolicyNames.ApiRootBackupsRead);

        _ = endpoints.MapDelete("/api/v1/root/backups/jobs/{jobId:guid}", HandleDeleteBackupJobAsync)
            .DisableAntiforgery()
            .RequireRateLimiting(RateLimitPolicyNames.ApiRootBackupsWrite);

        return endpoints;
    }

    /// <summary>
    /// Handles <c>GET /api/v1/root/workspaces?page=1&amp;pageSize=50&amp;search=...</c>.
    /// </summary>
    /// <param name="httpContext">The current HTTP context.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="PagedResult{T}"/> of <see cref="RootWorkspaceDto"/> records.</returns>
    private static async Task<IResult> HandleListWorkspacesAsync(
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        IVerifierTokenService? tokenService = httpContext.RequestServices.GetService<IVerifierTokenService>();
        RootVerifierTokenAuthResult auth = await VerifierTokenEndpointAuth
            .AuthenticateRootAsync(httpContext, tokenService, VerifierTokenScopes.RootWorkspacesRead, cancellationToken)
            .ConfigureAwait(false);
        if (!auth.IsAuthenticated)
        {
            return auth.FailureResult!;
        }

        if (!TryParsePaging(httpContext, out int page, out int pageSize, out IResult? pagingError))
        {
            return pagingError!;
        }

        IWorkspaceStore? workspaceStore = httpContext.RequestServices.GetService<IWorkspaceStore>();
        if (workspaceStore is null)
        {
            return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
        }

        string? search = httpContext.Request.Query["search"].FirstOrDefault();
        IReadOnlyList<Workspace> workspaces = await workspaceStore.GetAllAsync(cancellationToken).ConfigureAwait(false);
        IReadOnlyList<RootWorkspaceDto> projected =
        [
            .. workspaces
                .OrderBy(static w => w.CreatedAtUtc)
                .ThenBy(static w => w.Id)
                .Select(static w => new RootWorkspaceDto(w.Id, w.Slug, w.Name, w.PrimaryPlatformId, w.CreatedAtUtc)),
        ];

        PagedResult<RootWorkspaceDto> result = PagedResult.FromEnumerable(
            projected,
            new PagedRequest(PageNumber: page, PageSize: pageSize, SearchQuery: search),
            static (item, query) =>
                item.Slug.Contains(query, StringComparison.OrdinalIgnoreCase)
                || item.Name.Contains(query, StringComparison.OrdinalIgnoreCase)
                || item.PrimaryPlatformId.Contains(query, StringComparison.OrdinalIgnoreCase));

        RecordRootTokenAudit(httpContext, auth.ValidationResult.Token!, "workspaces.list", jobId: null);

        return Results.Ok(result);
    }

    /// <summary>
    /// Handles <c>POST /api/v1/root/backups/global/jobs</c>, triggering a global instance or bundled backup job.
    /// </summary>
    /// <param name="httpContext">The current HTTP context.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns><c>202 Accepted</c> with <c>Location</c> header and job polling/download URLs.</returns>
    private static async Task<IResult> HandleCreateGlobalBackupJobAsync(
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        IVerifierTokenService? tokenService = httpContext.RequestServices.GetService<IVerifierTokenService>();
        RootVerifierTokenAuthResult auth = await VerifierTokenEndpointAuth
            .AuthenticateRootAsync(httpContext, tokenService, VerifierTokenScopes.RootBackupsWrite, cancellationToken)
            .ConfigureAwait(false);
        if (!auth.IsAuthenticated)
        {
            return auth.FailureResult!;
        }

        IWorkspaceBackupService? backupService = httpContext.RequestServices.GetService<IWorkspaceBackupService>();
        if (backupService is null)
        {
            return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
        }

        (bool validPayload, RootGlobalBackupRequest? payload) =
            await TryReadOptionalJsonAsync<RootGlobalBackupRequest>(httpContext, cancellationToken).ConfigureAwait(false);
        if (!validPayload)
        {
            return Results.BadRequest(new { error = "Invalid global backup request payload." });
        }

        RootVerifierTokenSummary token = auth.ValidationResult.Token!;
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
                initiatedByUserId: null,
                initiatedByDisplayName: FormatActorDisplayName(token),
                cancellationToken)
            .ConfigureAwait(false);

        TimeProvider timeProvider = httpContext.RequestServices.GetService<TimeProvider>() ?? TimeProvider.System;
        if (!result.IsAccepted || result.Job is null)
        {
            return WorkspaceExportEndpoints.MapBackupRequestFailure(result, httpContext, timeProvider);
        }

        RecordRootTokenAudit(httpContext, token, "backups.global.create", result.Job.Id);

        string statusUrl = $"/api/v1/root/backups/jobs/{result.Job.Id:D}";
        string downloadUrl = $"{statusUrl}/download";
        return Results.Accepted(
            statusUrl,
            new RootBackupJobAcceptedResponse(result.Job.Id, result.Job.Status, statusUrl, downloadUrl));
    }

    /// <summary>
    /// Handles <c>POST /api/v1/root/workspaces/{workspaceId:guid}/backups/jobs</c>, triggering a single workspace backup job
    /// with cooldown bypass strictly disabled for personal access tokens.
    /// </summary>
    /// <param name="workspaceId">The target workspace identifier.</param>
    /// <param name="httpContext">The current HTTP context.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns><c>202 Accepted</c> with <c>Location</c> header and job polling/download URLs.</returns>
    private static async Task<IResult> HandleCreateWorkspaceBackupJobAsync(
        Guid workspaceId,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        IVerifierTokenService? tokenService = httpContext.RequestServices.GetService<IVerifierTokenService>();
        RootVerifierTokenAuthResult auth = await VerifierTokenEndpointAuth
            .AuthenticateRootAsync(httpContext, tokenService, VerifierTokenScopes.RootBackupsWrite, cancellationToken)
            .ConfigureAwait(false);
        if (!auth.IsAuthenticated)
        {
            return auth.FailureResult!;
        }

        if (workspaceId == Guid.Empty)
        {
            return Results.BadRequest(new { error = "Workspace identifier cannot be empty." });
        }

        IWorkspaceBackupService? backupService = httpContext.RequestServices.GetService<IWorkspaceBackupService>();
        if (backupService is null)
        {
            return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
        }

        (bool validPayload, RootWorkspaceBackupRequest? payload) =
            await TryReadOptionalJsonAsync<RootWorkspaceBackupRequest>(httpContext, cancellationToken).ConfigureAwait(false);
        if (!validPayload)
        {
            return Results.BadRequest(new { error = "Invalid workspace backup request payload." });
        }

        RootVerifierTokenSummary token = auth.ValidationResult.Token!;
        WorkspaceBackupOptions options = new()
        {
            IncludeAutomationAndScripts = payload?.IncludeAutomationAndScripts ?? true,
            IncludeOverlays = payload?.IncludeOverlays ?? true,
            IncludeEngagementAndLoyalty = payload?.IncludeEngagementAndLoyalty ?? true,
            IncludeMediaAssets = payload?.IncludeMediaAssets ?? false,
        };

        try
        {
            WorkspaceBackupRequestResult result = await backupService
                .RequestWorkspaceBackupAsync(
                    workspaceId,
                    options,
                    initiatedByUserId: null,
                    initiatedByDisplayName: FormatActorDisplayName(token),
                    bypassCooldown: false,
                    isPersonalAccessToken: true,
                    cancellationToken)
                .ConfigureAwait(false);

            TimeProvider timeProvider = httpContext.RequestServices.GetService<TimeProvider>() ?? TimeProvider.System;
            if (!result.IsAccepted || result.Job is null)
            {
                return WorkspaceExportEndpoints.MapBackupRequestFailure(result, httpContext, timeProvider);
            }

            RecordRootTokenAudit(httpContext, token, "backups.workspace.create", result.Job.Id);

            string statusUrl = $"/api/v1/root/backups/jobs/{result.Job.Id:D}";
            string downloadUrl = $"{statusUrl}/download";
            return Results.Accepted(
                statusUrl,
                new RootBackupJobAcceptedResponse(result.Job.Id, result.Job.Status, statusUrl, downloadUrl));
        }
        catch (KeyNotFoundException ex)
        {
            return Results.NotFound(new { error = ex.Message });
        }
    }

    /// <summary>
    /// Handles <c>GET /api/v1/root/backups/jobs?scope=all|global|workspace&amp;workspaceId=...&amp;status=...&amp;page=1&amp;pageSize=50</c>.
    /// </summary>
    /// <param name="httpContext">The current HTTP context.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="PagedResult{T}"/> of backup job DTOs.</returns>
    [SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase", Justification = "Scope query parameter values are normalized to lowercase invariant.")]
    private static async Task<IResult> HandleListBackupJobsAsync(
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        IVerifierTokenService? tokenService = httpContext.RequestServices.GetService<IVerifierTokenService>();
        RootVerifierTokenAuthResult auth = await VerifierTokenEndpointAuth
            .AuthenticateRootAsync(httpContext, tokenService, VerifierTokenScopes.RootBackupsRead, cancellationToken)
            .ConfigureAwait(false);
        if (!auth.IsAuthenticated)
        {
            return auth.FailureResult!;
        }

        if (!TryParsePaging(httpContext, out int page, out int pageSize, out IResult? pagingError))
        {
            return pagingError!;
        }

        string scopeParam = (httpContext.Request.Query["scope"].FirstOrDefault() ?? "all").Trim().ToLowerInvariant();
        BackupArchiveScope? scopeFilter;
        switch (scopeParam)
        {
            case "":
            case "all":
                scopeFilter = null;
                break;

            case "global":
                scopeFilter = BackupArchiveScope.GlobalInstance;
                break;

            case "workspace":
                scopeFilter = BackupArchiveScope.Workspace;
                break;

            default:
                return Results.BadRequest(new { error = "Invalid scope parameter. Expected all, global, or workspace." });
        }

        Guid? workspaceIdFilter = null;
        string? rawWorkspaceId = httpContext.Request.Query["workspaceId"].FirstOrDefault();
        if (!string.IsNullOrWhiteSpace(rawWorkspaceId))
        {
            if (!Guid.TryParse(rawWorkspaceId.Trim(), out Guid parsedWsId) || parsedWsId == Guid.Empty)
            {
                return Results.BadRequest(new { error = "Invalid workspaceId parameter." });
            }

            workspaceIdFilter = parsedWsId;
        }

        WorkspaceBackupJobStatus? statusFilter = null;
        string? rawStatus = httpContext.Request.Query["status"].FirstOrDefault();
        if (!string.IsNullOrWhiteSpace(rawStatus))
        {
            if (!Enum.TryParse(rawStatus.Trim(), ignoreCase: true, out WorkspaceBackupJobStatus parsedStatus)
                || !Enum.IsDefined(parsedStatus))
            {
                return Results.BadRequest(new { error = "Invalid status parameter." });
            }

            statusFilter = parsedStatus;
        }

        IWorkspaceBackupService? backupService = httpContext.RequestServices.GetService<IWorkspaceBackupService>();
        if (backupService is null)
        {
            return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
        }

        int skip = (page - 1) * pageSize;
        BackupJobPagedResult paged = await backupService
            .ListAllJobsAsync(
                new BackupJobQueryFilter(scopeFilter, workspaceIdFilter, statusFilter, skip, pageSize),
                cancellationToken)
            .ConfigureAwait(false);

        List<WorkspaceExportEndpoints.BackupJobDto> items =
        [
            .. paged.Items.Select(static job =>
                WorkspaceExportEndpoints.ToJobDto(
                    job,
                    job.Status == WorkspaceBackupJobStatus.Ready
                        ? $"/api/v1/root/backups/jobs/{job.Id:D}/download"
                        : null)),
        ];

        PagedResult<WorkspaceExportEndpoints.BackupJobDto> response = new(
            Items: items,
            TotalUnfilteredCount: paged.TotalCount,
            TotalFilteredCount: paged.TotalCount,
            PageNumber: page,
            PageSize: pageSize);

        RecordRootTokenAudit(httpContext, auth.ValidationResult.Token!, "backups.list", jobId: null);

        return Results.Ok(response);
    }

    /// <summary>
    /// Handles <c>GET /api/v1/root/backups/jobs/{jobId:guid}</c>, returning lightweight progress/status polling metadata
    /// and emitting a <c>Retry-After</c> header while the job is queued or running.
    /// </summary>
    /// <param name="jobId">The backup job identifier.</param>
    /// <param name="httpContext">The current HTTP context.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The job status DTO or <c>404 Not Found</c>.</returns>
    private static async Task<IResult> HandleGetBackupJobStatusAsync(
        Guid jobId,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        IVerifierTokenService? tokenService = httpContext.RequestServices.GetService<IVerifierTokenService>();
        RootVerifierTokenAuthResult auth = await VerifierTokenEndpointAuth
            .AuthenticateRootAsync(httpContext, tokenService, VerifierTokenScopes.RootBackupsRead, cancellationToken)
            .ConfigureAwait(false);
        if (!auth.IsAuthenticated)
        {
            return auth.FailureResult!;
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

        if (job.Status is WorkspaceBackupJobStatus.Queued or WorkspaceBackupJobStatus.Running)
        {
            httpContext.Response.Headers.RetryAfter = "5";
        }

        string statusUrl = $"/api/v1/root/backups/jobs/{job.Id:D}";
        string? downloadUrl = job.Status == WorkspaceBackupJobStatus.Ready ? $"{statusUrl}/download" : null;

        RecordRootTokenAudit(httpContext, auth.ValidationResult.Token!, "backups.status", job.Id);

        return Results.Ok(new RootBackupJobStatusResponse(
            JobId: job.Id,
            Scope: job.Scope,
            WorkspaceId: job.WorkspaceId,
            Status: job.Status,
            ProgressPercent: job.ProgressPercent,
            StageKey: job.StageKey,
            FileName: job.FileName,
            SizeBytes: job.SizeBytes,
            Sha256: job.Sha256,
            ExpiresAtUtc: job.ExpiresAtUtc,
            ErrorMessage: job.ErrorMessage,
            StatusUrl: statusUrl,
            DownloadUrl: downloadUrl));
    }

    /// <summary>
    /// Handles <c>GET /api/v1/root/backups/jobs/{jobId:guid}/download</c>, streaming the archive with range support
    /// and the <see cref="WorkspaceExportEndpoints.BackupSha256HeaderName"/> header.
    /// </summary>
    /// <param name="jobId">The backup job identifier.</param>
    /// <param name="httpContext">The current HTTP context.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The streamed archive file or <c>404 Not Found</c>.</returns>
    [SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope", Justification = "The returned FileStreamResult takes ownership of the download handle stream and disposes it when streaming completes.")]
    private static async Task<IResult> HandleDownloadBackupJobAsync(
        Guid jobId,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        IVerifierTokenService? tokenService = httpContext.RequestServices.GetService<IVerifierTokenService>();
        RootVerifierTokenAuthResult auth = await VerifierTokenEndpointAuth
            .AuthenticateRootAsync(httpContext, tokenService, VerifierTokenScopes.RootBackupsRead, cancellationToken)
            .ConfigureAwait(false);
        if (!auth.IsAuthenticated)
        {
            return auth.FailureResult!;
        }

        IWorkspaceBackupService? backupService = httpContext.RequestServices.GetService<IWorkspaceBackupService>();
        if (backupService is null)
        {
            return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
        }

        RootVerifierTokenSummary token = auth.ValidationResult.Token!;
        BackupDownloadHandle? handle = await backupService
            .OpenDownloadStreamAsync(
                jobId,
                expectedWorkspaceId: null,
                actorUserId: null,
                actorDisplayName: FormatActorDisplayName(token),
                cancellationToken)
            .ConfigureAwait(false);
        if (handle is null)
        {
            return Results.NotFound();
        }

        if (!string.IsNullOrWhiteSpace(handle.Job.Sha256))
        {
            httpContext.Response.Headers[WorkspaceExportEndpoints.BackupSha256HeaderName] = handle.Job.Sha256;
        }

        RecordRootTokenAudit(httpContext, token, "backups.download", jobId);

        string fileName = WorkspaceExportEndpoints.ResolveDownloadFileName(handle.Job);
        return Results.File(handle.Content, "application/octet-stream", fileName, enableRangeProcessing: true);
    }

    /// <summary>
    /// Handles <c>DELETE /api/v1/root/backups/jobs/{jobId:guid}</c>, deleting a staged backup artifact after cron download and verification.
    /// </summary>
    /// <param name="jobId">The backup job identifier.</param>
    /// <param name="httpContext">The current HTTP context.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns><c>204 No Content</c> on deletion, <c>409 Conflict</c> if in flight, or <c>404 Not Found</c>.</returns>
    private static async Task<IResult> HandleDeleteBackupJobAsync(
        Guid jobId,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        IVerifierTokenService? tokenService = httpContext.RequestServices.GetService<IVerifierTokenService>();
        RootVerifierTokenAuthResult auth = await VerifierTokenEndpointAuth
            .AuthenticateRootAsync(httpContext, tokenService, VerifierTokenScopes.RootBackupsWrite, cancellationToken)
            .ConfigureAwait(false);
        if (!auth.IsAuthenticated)
        {
            return auth.FailureResult!;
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

        if (job.Status is WorkspaceBackupJobStatus.Queued or WorkspaceBackupJobStatus.Running)
        {
            return Results.Conflict(new { error = "Cannot delete a backup job while it is queued or running." });
        }

        RootVerifierTokenSummary token = auth.ValidationResult.Token!;
        bool deleted = await backupService
            .DeleteBackupAsync(
                jobId,
                expectedWorkspaceId: null,
                actorUserId: null,
                actorDisplayName: FormatActorDisplayName(token),
                cancellationToken)
            .ConfigureAwait(false);

        if (!deleted)
        {
            return Results.NotFound();
        }

        RecordRootTokenAudit(httpContext, token, "backups.delete", jobId);

        return Results.NoContent();
    }

    /// <summary>
    /// Parses and validates <c>page</c> (&gt;= 1) and <c>pageSize</c> (<c>1..100</c>), rejecting <c>-1</c> and out-of-range values with HTTP 400.
    /// </summary>
    /// <param name="httpContext">The current HTTP context.</param>
    /// <param name="page">When valid, receives the 1-based page number.</param>
    /// <param name="pageSize">When valid, receives the bounded page size.</param>
    /// <param name="errorResult">When invalid, receives a structured HTTP 400 <see cref="IResult"/>.</param>
    /// <returns><see langword="true"/> if paging arguments are valid; otherwise, <see langword="false"/>.</returns>
    private static bool TryParsePaging(
        HttpContext httpContext,
        out int page,
        out int pageSize,
        out IResult? errorResult)
    {
        page = 1;
        pageSize = _defaultPageSize;
        errorResult = null;

        string? rawPage = httpContext.Request.Query["page"].FirstOrDefault();
        if (!string.IsNullOrWhiteSpace(rawPage)
            && (!int.TryParse(rawPage.Trim(), out int parsedPage) || parsedPage < 1))
        {
            errorResult = Results.BadRequest(new { error = "Query parameter 'page' must be an integer greater than or equal to 1." });
            return false;
        }
        else if (!string.IsNullOrWhiteSpace(rawPage))
        {
            page = int.Parse(rawPage.Trim(), System.Globalization.CultureInfo.InvariantCulture);
        }

        string? rawPageSize = httpContext.Request.Query["pageSize"].FirstOrDefault();
        if (!string.IsNullOrWhiteSpace(rawPageSize))
        {
            if (!int.TryParse(rawPageSize.Trim(), out int parsedSize) || parsedSize < 1 || parsedSize > _maxPageSize)
            {
                errorResult = Results.BadRequest(new { error = $"Query parameter 'pageSize' must be an integer between 1 and {_maxPageSize}." });
                return false;
            }

            pageSize = parsedSize;
        }

        return true;
    }

    /// <summary>
    /// Attempts to deserialize an optional JSON request body when present.
    /// </summary>
    /// <typeparam name="T">The expected JSON payload type.</typeparam>
    /// <param name="httpContext">The current HTTP context.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A tuple indicating payload validity and the parsed payload instance.</returns>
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
    /// Formats the non-secret actor display name attributed to a root API token request.
    /// </summary>
    /// <param name="token">The validated root token summary.</param>
    /// <returns>The actor attribution label.</returns>
    private static string FormatActorDisplayName(RootVerifierTokenSummary token) =>
        $"Root API Token: {token.Name}";

    /// <summary>
    /// Resolves a normalized remote client IP string for structured security logging.
    /// </summary>
    /// <param name="httpContext">The current HTTP context.</param>
    /// <returns>The remote IP string, or <c>unknown</c> when unavailable.</returns>
    private static string ResolveRemoteIp(HttpContext httpContext)
    {
        System.Net.IPAddress? remoteIp = httpContext.Connection.RemoteIpAddress;
        return remoteIp is null
            ? "unknown"
            : remoteIp.IsIPv4MappedToIPv6
            ? remoteIp.MapToIPv4().ToString()
            : remoteIp.ToString();
    }

    /// <summary>
    /// Resolves a category logger for <see cref="RootBackupApiEndpoints"/> from request services.
    /// </summary>
    /// <param name="httpContext">The current HTTP context.</param>
    /// <returns>A logger instance.</returns>
    private static ILogger GetLogger(HttpContext httpContext) =>
        httpContext.RequestServices.GetRequiredService<ILoggerFactory>()
            .CreateLogger(typeof(RootBackupApiEndpoints).FullName!);

    /// <summary>
    /// Resolves a category logger and writes a structured security audit entry only when information logging is enabled.
    /// </summary>
    /// <param name="httpContext">The current HTTP context.</param>
    /// <param name="token">The validated root API token summary.</param>
    /// <param name="action">The performed API action.</param>
    /// <param name="jobId">The related backup job identifier, if applicable.</param>
    private static void RecordRootTokenAudit(
        HttpContext httpContext,
        RootVerifierTokenSummary token,
        string action,
        Guid? jobId)
    {
        ILogger logger = GetLogger(httpContext);
        if (logger.IsEnabled(LogLevel.Information))
        {
            string remoteIp = ResolveRemoteIp(httpContext);
            LogRootTokenAction(logger, token.Id, token.Name, remoteIp, action, jobId);
        }
    }

    /// <summary>
    /// Emits a structured security audit log entry for root API token usage without ever logging raw credentials.
    /// </summary>
    /// <param name="logger">The logger instance.</param>
    /// <param name="tokenId">The token identifier.</param>
    /// <param name="tokenName">The human-readable token name.</param>
    /// <param name="remoteIpAddress">The caller IP address.</param>
    /// <param name="action">The performed API action.</param>
    /// <param name="jobId">The related backup job identifier, if applicable.</param>
    [LoggerMessage(
        Level = LogLevel.Information,
        Message = "Security audit: Root API token action={Action} tokenId={TokenId} tokenName={TokenName} remoteIp={RemoteIpAddress} jobId={JobId}.")]
    private static partial void LogRootTokenAction(
        ILogger logger,
        Guid tokenId,
        string tokenName,
        string remoteIpAddress,
        string action,
        Guid? jobId);

    /// <summary>
    /// Non-secret workspace metadata projection returned by <c>GET /api/v1/root/workspaces</c>.
    /// </summary>
    /// <param name="Id">The workspace identifier.</param>
    /// <param name="Slug">The workspace slug.</param>
    /// <param name="Name">The workspace display name.</param>
    /// <param name="PrimaryPlatformId">The primary platform identifier.</param>
    /// <param name="CreatedAtUtc">The UTC creation timestamp.</param>
    internal sealed record RootWorkspaceDto(
        Guid Id,
        string Slug,
        string Name,
        string PrimaryPlatformId,
        DateTimeOffset CreatedAtUtc);

    /// <summary>
    /// Optional JSON payload accepted by <c>POST /api/v1/root/backups/global/jobs</c>.
    /// </summary>
    /// <param name="IncludeAllWorkspaces">Whether to bundle all workspaces in the archive.</param>
    /// <param name="IncludeAutomationAndScripts">Whether to include Action Blocks, triggers, and scripts for bundled workspaces.</param>
    /// <param name="IncludeOverlays">Whether to include overlays for bundled workspaces.</param>
    /// <param name="IncludeEngagementAndLoyalty">Whether to include engagement, loyalty, and moderation records for bundled workspaces.</param>
    /// <param name="IncludeMediaAssets">Whether to bundle binary media blobs (defaults to <see langword="false"/>).</param>
    internal sealed record RootGlobalBackupRequest(
        bool? IncludeAllWorkspaces = null,
        bool? IncludeAutomationAndScripts = null,
        bool? IncludeOverlays = null,
        bool? IncludeEngagementAndLoyalty = null,
        bool? IncludeMediaAssets = null);

    /// <summary>
    /// Optional JSON payload accepted by <c>POST /api/v1/root/workspaces/{workspaceId:guid}/backups/jobs</c>.
    /// Cooldown bypass is strictly disallowed for personal access token requests.
    /// </summary>
    /// <param name="IncludeAutomationAndScripts">Whether to include Action Blocks, triggers, and scripts.</param>
    /// <param name="IncludeOverlays">Whether to include overlays.</param>
    /// <param name="IncludeEngagementAndLoyalty">Whether to include engagement, loyalty, and moderation records.</param>
    /// <param name="IncludeMediaAssets">Whether to bundle binary media blobs (defaults to <see langword="false"/>).</param>
    internal sealed record RootWorkspaceBackupRequest(
        bool? IncludeAutomationAndScripts = null,
        bool? IncludeOverlays = null,
        bool? IncludeEngagementAndLoyalty = null,
        bool? IncludeMediaAssets = null);

    /// <summary>
    /// Response payload returned with HTTP <c>202 Accepted</c> when a root backup job is queued.
    /// </summary>
    /// <param name="JobId">The queued backup job identifier.</param>
    /// <param name="Status">The initial job status.</param>
    /// <param name="StatusUrl">The status polling endpoint URL.</param>
    /// <param name="DownloadUrl">The download endpoint URL available once ready.</param>
    internal sealed record RootBackupJobAcceptedResponse(
        Guid JobId,
        WorkspaceBackupJobStatus Status,
        string StatusUrl,
        string DownloadUrl);

    /// <summary>
    /// Lightweight polling response returned by <c>GET /api/v1/root/backups/jobs/{jobId:guid}</c>.
    /// </summary>
    /// <param name="JobId">The backup job identifier.</param>
    /// <param name="Scope">The archive scope.</param>
    /// <param name="WorkspaceId">The owning workspace identifier, if workspace-scoped.</param>
    /// <param name="Status">The current lifecycle status.</param>
    /// <param name="ProgressPercent">Progress percentage (0–100).</param>
    /// <param name="StageKey">Machine-readable stage key.</param>
    /// <param name="FileName">Archive download filename when ready.</param>
    /// <param name="SizeBytes">Archive byte size when ready.</param>
    /// <param name="Sha256">Archive SHA-256 hex digest when ready.</param>
    /// <param name="ExpiresAtUtc">UTC expiration timestamp when ready.</param>
    /// <param name="ErrorMessage">Error message when failed.</param>
    /// <param name="StatusUrl">The status polling URL.</param>
    /// <param name="DownloadUrl">The download URL when ready.</param>
    internal sealed record RootBackupJobStatusResponse(
        Guid JobId,
        BackupArchiveScope Scope,
        Guid? WorkspaceId,
        WorkspaceBackupJobStatus Status,
        int ProgressPercent,
        string? StageKey,
        string? FileName,
        long? SizeBytes,
        string? Sha256,
        DateTimeOffset? ExpiresAtUtc,
        string? ErrorMessage,
        string StatusUrl,
        string? DownloadUrl);
}
