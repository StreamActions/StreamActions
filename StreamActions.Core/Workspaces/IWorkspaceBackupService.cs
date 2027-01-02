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

using StreamActions.Core.Entities.Workspaces;

namespace StreamActions.Core.Workspaces;

/// <summary>
/// Describes the outcome of requesting a managed workspace or global instance backup job.
/// </summary>
/// <param name="Outcome">The queue/quota decision outcome.</param>
/// <param name="Job">The queued <see cref="WorkspaceBackupJob"/> when accepted.</param>
/// <param name="RetryAfterUtc">Optional UTC timestamp when an active cooldown expires.</param>
/// <param name="ErrorMessage">Optional human-readable rejection reason.</param>
/// <param name="RejectedForDiskSpace">Whether the request was rejected because local disk space fell below the safety floor.</param>
public sealed record WorkspaceBackupRequestResult(
    BackupJobCreateOutcome Outcome,
    WorkspaceBackupJob? Job = null,
    DateTimeOffset? RetryAfterUtc = null,
    string? ErrorMessage = null,
    bool RejectedForDiskSpace = false)
{
    /// <summary>
    /// Gets a value indicating whether the backup job was accepted and enqueued.
    /// </summary>
    public bool IsAccepted => this.Outcome == BackupJobCreateOutcome.Created && !this.RejectedForDiskSpace;
}

/// <summary>
/// Reports backup storage utilization, disk headroom, and effective quotas for a workspace or the global instance.
/// </summary>
/// <param name="Jobs">Persisted job counts and staged archive byte totals.</param>
/// <param name="DiskSpace">Local disk space metrics when using local storage, or <see langword="null"/> for object storage.</param>
/// <param name="WorkspaceQuotaBytes">Effective per-workspace staged backup byte cap.</param>
/// <param name="GlobalQuotaBytes">Effective global staged backup byte cap.</param>
/// <param name="MaxReadyBackupsPerWorkspace">Effective max ready backup archive count per workspace (and for global scope).</param>
/// <param name="CooldownMinutes">Effective minimum cooldown in minutes between completed workspace backups.</param>
/// <param name="RetentionHours">Effective retention lifetime in hours before ready archives expire.</param>
public sealed record BackupStorageReport(
    BackupJobStorageSummary Jobs,
    BackupDiskSpaceInfo? DiskSpace,
    long WorkspaceQuotaBytes,
    long GlobalQuotaBytes,
    int MaxReadyBackupsPerWorkspace,
    int CooldownMinutes,
    int RetentionHours);

/// <summary>
/// Holds an opened readable download stream and metadata for a ready backup archive.
/// </summary>
/// <param name="Job">The backing ready <see cref="WorkspaceBackupJob"/>.</param>
/// <param name="Content">The readable archive stream owned by the caller.</param>
/// <param name="FileName">The sanitized user-facing download filename.</param>
public sealed record BackupDownloadHandle(
    WorkspaceBackupJob Job,
    Stream Content,
    string FileName);

/// <summary>
/// Coordinates quota-guarded asynchronous workspace and global instance backup jobs, downloads, deletion, and audit logging.
/// </summary>
public interface IWorkspaceBackupService
{
    /// <summary>
    /// Requests a new asynchronous backup job for a single workspace, enforcing all concurrency, cooldown, quota, queue, and disk guardrails.
    /// </summary>
    /// <param name="workspaceId">The target workspace identifier.</param>
    /// <param name="options">Archive category and media bundling options.</param>
    /// <param name="initiatedByUserId">Optional panel user identifier of the initiating operator.</param>
    /// <param name="initiatedByDisplayName">Optional display name snapshot of the initiating operator.</param>
    /// <param name="bypassCooldown">Whether an authorized operator requested bypassing the cooldown timer (always ignored for personal access tokens).</param>
    /// <param name="isPersonalAccessToken">Whether the request originated from a personal access token.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="WorkspaceBackupRequestResult"/> describing whether the job was queued or why it was refused.</returns>
    ValueTask<WorkspaceBackupRequestResult> RequestWorkspaceBackupAsync(
        Guid workspaceId,
        WorkspaceBackupOptions? options = null,
        Guid? initiatedByUserId = null,
        string? initiatedByDisplayName = null,
        bool bypassCooldown = false,
        bool isPersonalAccessToken = false,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Requests a new asynchronous root-only global instance backup job (optionally bundling all workspaces).
    /// </summary>
    /// <param name="options">Global and nested workspace export options.</param>
    /// <param name="initiatedByUserId">Optional panel user identifier of the initiating root operator.</param>
    /// <param name="initiatedByDisplayName">Optional display name snapshot of the initiating root operator.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="WorkspaceBackupRequestResult"/> describing whether the job was queued or why it was refused.</returns>
    ValueTask<WorkspaceBackupRequestResult> RequestGlobalBackupAsync(
        GlobalInstanceBackupOptions? options = null,
        Guid? initiatedByUserId = null,
        string? initiatedByDisplayName = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Retrieves a backup job by its identifier.
    /// </summary>
    /// <param name="jobId">The backup job identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The matching <see cref="WorkspaceBackupJob"/>, or <see langword="null"/> if not found.</returns>
    ValueTask<WorkspaceBackupJob?> GetJobAsync(Guid jobId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Lists backup jobs belonging to <paramref name="workspaceId"/> ordered newest first.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="limit">Maximum number of jobs to return.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A read-only list of <see cref="WorkspaceBackupJob"/> records.</returns>
    ValueTask<IReadOnlyList<WorkspaceBackupJob>> ListWorkspaceJobsAsync(
        Guid workspaceId,
        int limit = 50,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Lists backup jobs across scopes with filtering and paging.
    /// </summary>
    /// <param name="filter">Filter and paging parameters.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="BackupJobPagedResult"/> containing the matching page and total count.</returns>
    ValueTask<BackupJobPagedResult> ListAllJobsAsync(
        BackupJobQueryFilter filter,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Opens a ready backup archive stream for download and records the appropriate audit or security log entry.
    /// </summary>
    /// <param name="jobId">The backup job identifier.</param>
    /// <param name="expectedWorkspaceId">Optional expected owning workspace identifier to enforce isolation.</param>
    /// <param name="actorUserId">Optional initiating panel user identifier for audit logging.</param>
    /// <param name="actorDisplayName">Optional initiating actor display name for audit logging.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="BackupDownloadHandle"/> when ready and accessible; otherwise, <see langword="null"/>.</returns>
    ValueTask<BackupDownloadHandle?> OpenDownloadStreamAsync(
        Guid jobId,
        Guid? expectedWorkspaceId = null,
        Guid? actorUserId = null,
        string? actorDisplayName = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Deletes a completed, failed, or expired backup archive artifact and marks its job record deleted.
    /// </summary>
    /// <param name="jobId">The backup job identifier.</param>
    /// <param name="expectedWorkspaceId">Optional expected owning workspace identifier to enforce isolation.</param>
    /// <param name="actorUserId">Optional initiating panel user identifier for audit logging.</param>
    /// <param name="actorDisplayName">Optional initiating actor display name for audit logging.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns><see langword="true"/> if deleted; otherwise, <see langword="false"/> if not found, mismatched, or currently in flight.</returns>
    ValueTask<bool> DeleteBackupAsync(
        Guid jobId,
        Guid? expectedWorkspaceId = null,
        Guid? actorUserId = null,
        string? actorDisplayName = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Returns staged backup storage usage, local disk space metrics, and effective quotas.
    /// </summary>
    /// <param name="workspaceId">Optional workspace identifier for workspace-scoped usage and quotas.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="BackupStorageReport"/> snapshot.</returns>
    ValueTask<BackupStorageReport> GetStorageSummaryAsync(
        Guid? workspaceId = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Records an audit log entry (for workspace scope) or structured security log entry (for global scope) after a backup restore operation.
    /// </summary>
    /// <param name="scope">The restored archive scope.</param>
    /// <param name="workspaceId">The restored workspace identifier when <paramref name="scope"/> is <see cref="BackupArchiveScope.Workspace"/>.</param>
    /// <param name="actorUserId">Optional initiating panel user identifier.</param>
    /// <param name="actorDisplayName">Optional initiating actor display name.</param>
    /// <param name="sourceSummary">Optional non-secret summary describing the restored archive.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous logging operation.</returns>
    ValueTask RecordRestoreAuditAsync(
        BackupArchiveScope scope,
        Guid? workspaceId,
        Guid? actorUserId = null,
        string? actorDisplayName = null,
        string? sourceSummary = null,
        CancellationToken cancellationToken = default);
}
