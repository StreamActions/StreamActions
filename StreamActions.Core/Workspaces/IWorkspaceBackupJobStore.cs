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

using StreamActions.Core.Entities.Workspaces;

namespace StreamActions.Core.Workspaces;

/// <summary>
/// Describes the outcome of attempting to enqueue a new <see cref="WorkspaceBackupJob"/> transactionally.
/// </summary>
public enum BackupJobCreateOutcome
{
    /// <summary>
    /// A new queued backup job was created and persisted.
    /// </summary>
    Created = 0,

    /// <summary>
    /// Another backup job for the same scope and workspace is already queued or running.
    /// </summary>
    AlreadyInFlight = 1,

    /// <summary>
    /// The workspace backup cooldown period has not yet elapsed.
    /// </summary>
    CooldownActive = 2,

    /// <summary>
    /// The workspace already has the maximum permitted number of ready backup archives.
    /// </summary>
    MaxReadyBackupsReached = 3,

    /// <summary>
    /// The workspace has reached or exceeded its ready backup storage quota.
    /// </summary>
    WorkspaceStorageQuotaExceeded = 4,

    /// <summary>
    /// The instance has reached or exceeded its global ready backup storage quota.
    /// </summary>
    GlobalStorageQuotaExceeded = 5,

    /// <summary>
    /// The global backup queue is at capacity.
    /// </summary>
    GlobalQueueFull = 6,
}

/// <summary>
/// Quota and concurrency constraints enforced atomically when queueing a <see cref="WorkspaceBackupJob"/>.
/// </summary>
/// <param name="CooldownMinutes">Minimum cooldown in minutes between completed workspace backups; non-positive disables the cooldown check.</param>
/// <param name="MaxReadyBackupsPerWorkspace">Maximum ready archives retained per workspace; non-positive disables the count check.</param>
/// <param name="MaxWorkspaceStorageBytes">Maximum ready archive storage bytes per workspace; non-positive disables the workspace byte cap.</param>
/// <param name="MaxGlobalStorageBytes">Maximum ready archive storage bytes across the entire instance; non-positive disables the global byte cap.</param>
/// <param name="MaxQueuedGlobalJobs">Maximum queued backup jobs allowed across the entire instance; non-positive disables the queue cap.</param>
public sealed record BackupJobQuotaConstraints(
    int CooldownMinutes,
    int MaxReadyBackupsPerWorkspace,
    long MaxWorkspaceStorageBytes,
    long MaxGlobalStorageBytes,
    int MaxQueuedGlobalJobs = 16);

/// <summary>
/// Result returned from <see cref="IWorkspaceBackupJobStore.TryCreateQueuedJobAsync"/>.
/// </summary>
/// <param name="Outcome">The creation outcome.</param>
/// <param name="Job">The persisted job when <paramref name="Outcome"/> is <see cref="BackupJobCreateOutcome.Created"/>.</param>
/// <param name="RetryAfterUtc">The optional UTC timestamp when a cooldown restriction lifts.</param>
/// <param name="ErrorMessage">An optional descriptive rejection message when creation was rejected.</param>
public sealed record BackupJobCreateResult(
    BackupJobCreateOutcome Outcome,
    WorkspaceBackupJob? Job = null,
    DateTimeOffset? RetryAfterUtc = null,
    string? ErrorMessage = null)
{
    /// <summary>
    /// Gets a value indicating whether the job was created and queued successfully.
    /// </summary>
    public bool IsCreated => this.Outcome == BackupJobCreateOutcome.Created;
}

/// <summary>
/// Aggregate storage and lifecycle counts for backup archive jobs.
/// </summary>
/// <param name="ReadyJobCount">Total number of ready backup jobs across the entire instance.</param>
/// <param name="InFlightJobCount">Total number of queued or running backup jobs across the entire instance.</param>
/// <param name="ReadyStorageBytes">Total stored bytes across all ready backup jobs on the instance.</param>
/// <param name="WorkspaceReadyJobCount">Number of ready backup jobs for the requested workspace, or <c>0</c> when no workspace was specified.</param>
/// <param name="WorkspaceReadyStorageBytes">Total stored bytes across ready backup jobs for the requested workspace, or <c>0</c> when no workspace was specified.</param>
public sealed record BackupJobStorageSummary(
    int ReadyJobCount,
    int InFlightJobCount,
    long ReadyStorageBytes,
    int WorkspaceReadyJobCount,
    long WorkspaceReadyStorageBytes);

/// <summary>
/// Filter and paging criteria for listing backup jobs across scopes.
/// </summary>
/// <param name="Scope">Optional archive scope filter.</param>
/// <param name="WorkspaceId">Optional workspace identifier filter.</param>
/// <param name="Status">Optional lifecycle status filter.</param>
/// <param name="Skip">Zero-based number of records to skip.</param>
/// <param name="Take">Maximum number of records to return.</param>
public sealed record BackupJobQueryFilter(
    BackupArchiveScope? Scope = null,
    Guid? WorkspaceId = null,
    WorkspaceBackupJobStatus? Status = null,
    int Skip = 0,
    int Take = 50);

/// <summary>
/// Paged query result containing matching backup jobs and the total unfiltered matching count.
/// </summary>
/// <param name="Items">The page of <see cref="WorkspaceBackupJob"/> entities.</param>
/// <param name="TotalCount">Total number of jobs matching the filter before paging.</param>
public sealed record BackupJobPagedResult(
    IReadOnlyList<WorkspaceBackupJob> Items,
    int TotalCount);

/// <summary>
/// Provides persistence, quota-guarded enqueueing, lifecycle updates, and retention queries for <see cref="WorkspaceBackupJob"/> records.
/// </summary>
public interface IWorkspaceBackupJobStore
{
    /// <summary>
    /// Atomically validates in-flight uniqueness, cooldown, ready count, workspace bytes, global queue capacity,
    /// and global storage bytes before persisting a new queued <see cref="WorkspaceBackupJob"/>.
    /// </summary>
    /// <param name="job">The backup job to enqueue.</param>
    /// <param name="constraints">The quota and concurrency constraints to enforce.</param>
    /// <param name="nowUtc">The current UTC timestamp used for cooldown evaluation and creation stamping.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="BackupJobCreateResult"/> describing whether the job was queued or why it was rejected.</returns>
    ValueTask<BackupJobCreateResult> TryCreateQueuedJobAsync(
        WorkspaceBackupJob job,
        BackupJobQuotaConstraints constraints,
        DateTimeOffset nowUtc,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Retrieves a backup job by its unique identifier.
    /// </summary>
    /// <param name="jobId">The backup job identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The matching <see cref="WorkspaceBackupJob"/>, or <see langword="null"/> if not found.</returns>
    ValueTask<WorkspaceBackupJob?> GetByIdAsync(Guid jobId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Lists backup jobs belonging to <paramref name="workspaceId"/> ordered by creation time descending.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="limit">The maximum number of jobs to return.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A read-only list of <see cref="WorkspaceBackupJob"/> records.</returns>
    ValueTask<IReadOnlyList<WorkspaceBackupJob>> ListByWorkspaceAsync(
        Guid workspaceId,
        int limit = 50,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Queries backup jobs across scopes with optional filtering and paging.
    /// </summary>
    /// <param name="filter">The scope, workspace, status, and paging parameters.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="BackupJobPagedResult"/> containing the matching page and total count.</returns>
    ValueTask<BackupJobPagedResult> ListAllAsync(
        BackupJobQueryFilter filter,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Updates execution status, clamped progress percentage, stage key, and optional start timestamp for a backup job.
    /// </summary>
    /// <param name="jobId">The backup job identifier.</param>
    /// <param name="status">The updated lifecycle status.</param>
    /// <param name="progressPercent">Progress percentage (clamped to <c>0..100</c>).</param>
    /// <param name="stageKey">Optional machine-readable stage localization key.</param>
    /// <param name="startedAtUtc">Optional execution start timestamp to persist.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns><see langword="true"/> if the job existed and was updated; otherwise, <see langword="false"/>.</returns>
    ValueTask<bool> UpdateProgressAsync(
        Guid jobId,
        WorkspaceBackupJobStatus status,
        int progressPercent,
        string? stageKey,
        DateTimeOffset? startedAtUtc = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Transitions a backup job to <see cref="WorkspaceBackupJobStatus.Ready"/> with archive metadata and expiration timestamp.
    /// </summary>
    /// <param name="jobId">The backup job identifier.</param>
    /// <param name="fileName">The generated download file name.</param>
    /// <param name="blobKey">The storage blob key referencing the artifact.</param>
    /// <param name="sizeBytes">The archive size in bytes.</param>
    /// <param name="sha256">The lowercase 64-character SHA-256 hex digest of the archive.</param>
    /// <param name="completedAtUtc">The UTC completion timestamp.</param>
    /// <param name="expiresAtUtc">The optional UTC expiration timestamp.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns><see langword="true"/> if the job existed and was marked ready; otherwise, <see langword="false"/>.</returns>
    ValueTask<bool> MarkCompletedAsync(
        Guid jobId,
        string fileName,
        string blobKey,
        long sizeBytes,
        string sha256,
        DateTimeOffset completedAtUtc,
        DateTimeOffset? expiresAtUtc,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Transitions a backup job to <see cref="WorkspaceBackupJobStatus.Failed"/> with an error summary.
    /// </summary>
    /// <param name="jobId">The backup job identifier.</param>
    /// <param name="errorMessage">The error summary to persist.</param>
    /// <param name="completedAtUtc">The UTC failure timestamp.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns><see langword="true"/> if the job existed and was marked failed; otherwise, <see langword="false"/>.</returns>
    ValueTask<bool> MarkFailedAsync(
        Guid jobId,
        string errorMessage,
        DateTimeOffset completedAtUtc,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Transitions a backup job to <see cref="WorkspaceBackupJobStatus.Deleted"/> and records its deletion timestamp.
    /// </summary>
    /// <param name="jobId">The backup job identifier.</param>
    /// <param name="deletedAtUtc">The UTC deletion timestamp.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns><see langword="true"/> if the job existed and was marked deleted; otherwise, <see langword="false"/>.</returns>
    ValueTask<bool> MarkDeletedAsync(
        Guid jobId,
        DateTimeOffset deletedAtUtc,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Lists ready backup jobs whose expiration timestamp is at or before <paramref name="nowUtc"/>.
    /// </summary>
    /// <param name="nowUtc">The current UTC timestamp.</param>
    /// <param name="limit">The maximum number of expired jobs to return.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A read-only list of expired ready <see cref="WorkspaceBackupJob"/> records.</returns>
    ValueTask<IReadOnlyList<WorkspaceBackupJob>> ListExpiredReadyJobsAsync(
        DateTimeOffset nowUtc,
        int limit = 100,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Transitions a ready backup job to <see cref="WorkspaceBackupJobStatus.Expired"/> and clears its artifact reference.
    /// </summary>
    /// <param name="jobId">The backup job identifier.</param>
    /// <param name="expiredAtUtc">The UTC timestamp when expiration cleanup occurred.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns><see langword="true"/> if the job existed and was marked expired; otherwise, <see langword="false"/>.</returns>
    ValueTask<bool> MarkExpiredAsync(
        Guid jobId,
        DateTimeOffset expiredAtUtc,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Marks all currently queued or running backup jobs as <see cref="WorkspaceBackupJobStatus.Failed"/> after an interrupted host lifecycle.
    /// </summary>
    /// <param name="errorMessage">The error message explaining the interruption.</param>
    /// <param name="completedAtUtc">The UTC timestamp stamped on failed jobs.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The number of interrupted in-flight jobs transitioned to <see cref="WorkspaceBackupJobStatus.Failed"/>.</returns>
    ValueTask<int> FailInterruptedInFlightJobsAsync(
        string errorMessage,
        DateTimeOffset completedAtUtc,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Computes aggregate ready storage usage and lifecycle job counts globally and optionally for a specific workspace.
    /// </summary>
    /// <param name="workspaceId">Optional workspace identifier for workspace-scoped totals.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The computed <see cref="BackupJobStorageSummary"/>.</returns>
    ValueTask<BackupJobStorageSummary> GetStorageSummaryAsync(
        Guid? workspaceId = null,
        CancellationToken cancellationToken = default);
}
