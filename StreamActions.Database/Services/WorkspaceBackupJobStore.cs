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

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using StreamActions.Core.Entities.Workspaces;
using StreamActions.Core.Workspaces;

namespace StreamActions.Database.Services;

/// <summary>
/// Entity Framework Core implementation of <see cref="IWorkspaceBackupJobStore"/>.
/// </summary>
public sealed class WorkspaceBackupJobStore : IWorkspaceBackupJobStore, IDisposable
{
    /// <summary>
    /// The database context factory.
    /// </summary>
    private readonly IDbContextFactory<StreamActionsDbContext> _dbContextFactory;

    /// <summary>
    /// In-process gate preventing SQLite write lock contention during concurrent quota-guarded enqueue checks.
    /// </summary>
    private readonly SemaphoreSlim _enqueueGate = new(1, 1);

    /// <summary>
    /// Initializes a new instance of the <see cref="WorkspaceBackupJobStore"/> class.
    /// </summary>
    /// <param name="dbContextFactory">The database context factory.</param>
    public WorkspaceBackupJobStore(IDbContextFactory<StreamActionsDbContext> dbContextFactory)
    {
        ArgumentNullException.ThrowIfNull(dbContextFactory);
        this._dbContextFactory = dbContextFactory;
    }

    /// <inheritdoc/>
    public async ValueTask<BackupJobCreateResult> TryCreateQueuedJobAsync(
        WorkspaceBackupJob job,
        BackupJobQuotaConstraints constraints,
        DateTimeOffset nowUtc,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(job);
        ArgumentNullException.ThrowIfNull(constraints);

        if (job.Scope == BackupArchiveScope.Workspace && (!job.WorkspaceId.HasValue || job.WorkspaceId.Value == Guid.Empty))
        {
            throw new ArgumentException("Workspace backup jobs must specify a non-empty WorkspaceId.", nameof(job));
        }

        if (job.Scope == BackupArchiveScope.GlobalInstance && job.WorkspaceId.HasValue)
        {
            throw new ArgumentException("Global instance backup jobs must not specify a WorkspaceId.", nameof(job));
        }

        await this._enqueueGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
            await using (db.ConfigureAwait(false))
            {
                IDbContextTransaction transaction = await db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
                await using (transaction.ConfigureAwait(false))
                {
                    List<WorkspaceBackupJob> allRelevant = await db.WorkspaceBackupJobs
                        .AsNoTracking()
                        .Where(x => x.Status == WorkspaceBackupJobStatus.Queued
                            || x.Status == WorkspaceBackupJobStatus.Running
                            || x.Status == WorkspaceBackupJobStatus.Ready
                            || (job.Scope == BackupArchiveScope.Workspace && x.Scope == BackupArchiveScope.Workspace && x.WorkspaceId == job.WorkspaceId))
                        .ToListAsync(cancellationToken)
                        .ConfigureAwait(false);

                    bool hasInFlightSameScope = allRelevant.Any(x =>
                        (x.Status is WorkspaceBackupJobStatus.Queued or WorkspaceBackupJobStatus.Running)
                        && x.Scope == job.Scope
                        && x.WorkspaceId == job.WorkspaceId);

                    if (hasInFlightSameScope)
                    {
                        await transaction.RollbackAsync(cancellationToken).ConfigureAwait(false);
                        return new BackupJobCreateResult(
                            BackupJobCreateOutcome.AlreadyInFlight,
                            ErrorMessage: "A backup job for this scope is already queued or running.");
                    }

                    if (constraints.MaxQueuedGlobalJobs > 0)
                    {
                        int queuedCount = allRelevant.Count(static x => x.Status == WorkspaceBackupJobStatus.Queued);
                        if (queuedCount >= constraints.MaxQueuedGlobalJobs)
                        {
                            await transaction.RollbackAsync(cancellationToken).ConfigureAwait(false);
                            return new BackupJobCreateResult(
                                BackupJobCreateOutcome.GlobalQueueFull,
                                ErrorMessage: "The global backup queue is full.");
                        }
                    }

                    if (job.Scope == BackupArchiveScope.Workspace)
                    {
                        List<WorkspaceBackupJob> workspaceJobs =
                        [
                            .. allRelevant.Where(x => x.Scope == BackupArchiveScope.Workspace && x.WorkspaceId == job.WorkspaceId),
                        ];

                        if (constraints.CooldownMinutes > 0)
                        {
                            DateTimeOffset? lastCompletedOrArchived = workspaceJobs
                                .Where(static x => x.Status is WorkspaceBackupJobStatus.Ready
                                    or WorkspaceBackupJobStatus.Expired
                                    or WorkspaceBackupJobStatus.Deleted)
                                .Select(static x => (DateTimeOffset?)(x.CompletedAtUtc ?? x.CreatedAtUtc))
                                .OrderByDescending(static ts => ts)
                                .FirstOrDefault();

                            if (lastCompletedOrArchived.HasValue)
                            {
                                DateTimeOffset retryAfterUtc = lastCompletedOrArchived.Value.AddMinutes(constraints.CooldownMinutes);
                                if (nowUtc < retryAfterUtc)
                                {
                                    await transaction.RollbackAsync(cancellationToken).ConfigureAwait(false);
                                    return new BackupJobCreateResult(
                                        BackupJobCreateOutcome.CooldownActive,
                                        RetryAfterUtc: retryAfterUtc,
                                        ErrorMessage: "The workspace backup cooldown period has not yet elapsed.");
                                }
                            }
                        }

                        List<WorkspaceBackupJob> workspaceReady =
                        [
                            .. workspaceJobs.Where(static x => x.Status == WorkspaceBackupJobStatus.Ready),
                        ];

                        if (constraints.MaxReadyBackupsPerWorkspace > 0 && workspaceReady.Count >= constraints.MaxReadyBackupsPerWorkspace)
                        {
                            await transaction.RollbackAsync(cancellationToken).ConfigureAwait(false);
                            return new BackupJobCreateResult(
                                BackupJobCreateOutcome.MaxReadyBackupsReached,
                                ErrorMessage: "The maximum number of ready backups for this workspace has been reached.");
                        }

                        if (constraints.MaxWorkspaceStorageBytes > 0)
                        {
                            long workspaceReadyBytes = workspaceReady.Sum(static x => x.SizeBytes ?? 0L);
                            if (workspaceReadyBytes >= constraints.MaxWorkspaceStorageBytes)
                            {
                                await transaction.RollbackAsync(cancellationToken).ConfigureAwait(false);
                                return new BackupJobCreateResult(
                                    BackupJobCreateOutcome.WorkspaceStorageQuotaExceeded,
                                    ErrorMessage: "The workspace backup storage quota has been exceeded.");
                            }
                        }
                    }

                    if (constraints.MaxGlobalStorageBytes > 0)
                    {
                        long globalReadyBytes = allRelevant
                            .Where(static x => x.Status == WorkspaceBackupJobStatus.Ready)
                            .Sum(static x => x.SizeBytes ?? 0L);

                        if (globalReadyBytes >= constraints.MaxGlobalStorageBytes)
                        {
                            await transaction.RollbackAsync(cancellationToken).ConfigureAwait(false);
                            return new BackupJobCreateResult(
                                BackupJobCreateOutcome.GlobalStorageQuotaExceeded,
                                ErrorMessage: "The global backup storage quota has been exceeded.");
                        }
                    }

                    WorkspaceBackupJob persisted = new()
                    {
                        Id = job.Id == Guid.Empty ? Guid.CreateVersion7() : job.Id,
                        Scope = job.Scope,
                        WorkspaceId = job.WorkspaceId,
                        InitiatedByUserId = job.InitiatedByUserId,
                        InitiatedByDisplayName = string.IsNullOrWhiteSpace(job.InitiatedByDisplayName) ? null : job.InitiatedByDisplayName.Trim(),
                        Status = WorkspaceBackupJobStatus.Queued,
                        ProgressPercent = 0,
                        StageKey = string.IsNullOrWhiteSpace(job.StageKey) ? null : job.StageKey.Trim(),
                        OptionsJson = string.IsNullOrWhiteSpace(job.OptionsJson) ? "{}" : job.OptionsJson,
                        FileName = null,
                        BlobKey = null,
                        SizeBytes = null,
                        Sha256 = null,
                        ErrorMessage = null,
                        CreatedAtUtc = job.CreatedAtUtc == default ? nowUtc : job.CreatedAtUtc,
                        StartedAtUtc = null,
                        CompletedAtUtc = null,
                        ExpiresAtUtc = null,
                        DeletedAtUtc = null,
                    };

                    _ = db.WorkspaceBackupJobs.Add(persisted);
                    _ = await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
                    await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);

                    return new BackupJobCreateResult(BackupJobCreateOutcome.Created, Job: persisted);
                }
            }
        }
        finally
        {
            _ = this._enqueueGate.Release();
        }
    }

    /// <inheritdoc/>
    public async ValueTask<WorkspaceBackupJob?> GetByIdAsync(Guid jobId, CancellationToken cancellationToken = default)
    {
        if (jobId == Guid.Empty)
        {
            return null;
        }

        StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            return await db.WorkspaceBackupJobs
                .AsNoTracking()
                .FirstOrDefaultAsync(x => x.Id == jobId, cancellationToken)
                .ConfigureAwait(false);
        }
    }

    /// <inheritdoc/>
    public async ValueTask<IReadOnlyList<WorkspaceBackupJob>> ListByWorkspaceAsync(
        Guid workspaceId,
        int limit = 50,
        CancellationToken cancellationToken = default)
    {
        if (workspaceId == Guid.Empty)
        {
            return [];
        }

        int boundedLimit = Math.Clamp(limit, 1, 500);
        StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            List<WorkspaceBackupJob> jobs = await db.WorkspaceBackupJobs
                .AsNoTracking()
                .Where(x => x.Scope == BackupArchiveScope.Workspace && x.WorkspaceId == workspaceId)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);

            return [.. jobs
                .OrderByDescending(static x => x.CreatedAtUtc)
                .ThenByDescending(static x => x.Id)
                .Take(boundedLimit)];
        }
    }

    /// <inheritdoc/>
    public async ValueTask<BackupJobPagedResult> ListAllAsync(
        BackupJobQueryFilter filter,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(filter);

        int skip = Math.Max(0, filter.Skip);
        int take = Math.Clamp(filter.Take, 1, 500);

        StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            IQueryable<WorkspaceBackupJob> query = db.WorkspaceBackupJobs.AsNoTracking();

            if (filter.Scope.HasValue)
            {
                BackupArchiveScope scope = filter.Scope.Value;
                query = query.Where(x => x.Scope == scope);
            }

            if (filter.WorkspaceId.HasValue)
            {
                Guid workspaceId = filter.WorkspaceId.Value;
                query = query.Where(x => x.WorkspaceId == workspaceId);
            }

            if (filter.Status.HasValue)
            {
                WorkspaceBackupJobStatus status = filter.Status.Value;
                query = query.Where(x => x.Status == status);
            }

            List<WorkspaceBackupJob> matching = await query.ToListAsync(cancellationToken).ConfigureAwait(false);
            int totalCount = matching.Count;

            IReadOnlyList<WorkspaceBackupJob> items =
            [
                .. matching
                    .OrderByDescending(static x => x.CreatedAtUtc)
                    .ThenByDescending(static x => x.Id)
                    .Skip(skip)
                    .Take(take),
            ];

            return new BackupJobPagedResult(items, totalCount);
        }
    }

    /// <inheritdoc/>
    public async ValueTask<bool> UpdateProgressAsync(
        Guid jobId,
        WorkspaceBackupJobStatus status,
        int progressPercent,
        string? stageKey,
        DateTimeOffset? startedAtUtc = null,
        CancellationToken cancellationToken = default)
    {
        if (jobId == Guid.Empty)
        {
            return false;
        }

        int clampedProgress = Math.Clamp(progressPercent, 0, 100);
        string? normalizedStageKey = string.IsNullOrWhiteSpace(stageKey) ? null : stageKey.Trim();

        StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            WorkspaceBackupJob? existing = await db.WorkspaceBackupJobs
                .AsTracking()
                .FirstOrDefaultAsync(x => x.Id == jobId, cancellationToken)
                .ConfigureAwait(false);
            if (existing is null)
            {
                return false;
            }

            existing.Status = status;
            existing.ProgressPercent = clampedProgress;
            existing.StageKey = normalizedStageKey;
            if (startedAtUtc.HasValue && !existing.StartedAtUtc.HasValue)
            {
                existing.StartedAtUtc = startedAtUtc.Value;
            }

            _ = await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            return true;
        }
    }

    /// <inheritdoc/>
    public async ValueTask<bool> MarkCompletedAsync(
        Guid jobId,
        string fileName,
        string blobKey,
        long sizeBytes,
        string sha256,
        DateTimeOffset completedAtUtc,
        DateTimeOffset? expiresAtUtc,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(fileName);
        ArgumentException.ThrowIfNullOrWhiteSpace(blobKey);
        ArgumentException.ThrowIfNullOrWhiteSpace(sha256);

        if (jobId == Guid.Empty)
        {
            return false;
        }

        StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            int updated = await db.WorkspaceBackupJobs
                .Where(x => x.Id == jobId)
                .ExecuteUpdateAsync(
                    setters => setters
                        .SetProperty(static x => x.Status, WorkspaceBackupJobStatus.Ready)
                        .SetProperty(static x => x.ProgressPercent, 100)
                        .SetProperty(static x => x.FileName, fileName.Trim())
                        .SetProperty(static x => x.BlobKey, blobKey.Trim())
                        .SetProperty(static x => x.SizeBytes, Math.Max(0L, sizeBytes))
                        .SetProperty(static x => x.Sha256, sha256.Trim().ToLowerInvariant())
                        .SetProperty(static x => x.ErrorMessage, (string?)null)
                        .SetProperty(static x => x.CompletedAtUtc, completedAtUtc)
                        .SetProperty(static x => x.ExpiresAtUtc, expiresAtUtc),
                    cancellationToken)
                .ConfigureAwait(false);

            return updated > 0;
        }
    }

    /// <inheritdoc/>
    public async ValueTask<bool> MarkFailedAsync(
        Guid jobId,
        string errorMessage,
        DateTimeOffset completedAtUtc,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(errorMessage);

        if (jobId == Guid.Empty)
        {
            return false;
        }

        string trimmedError = errorMessage.Trim();
        if (trimmedError.Length > 2000)
        {
            trimmedError = trimmedError[..2000];
        }

        StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            int updated = await db.WorkspaceBackupJobs
                .Where(x => x.Id == jobId)
                .ExecuteUpdateAsync(
                    setters => setters
                        .SetProperty(static x => x.Status, WorkspaceBackupJobStatus.Failed)
                        .SetProperty(static x => x.ErrorMessage, trimmedError)
                        .SetProperty(static x => x.CompletedAtUtc, completedAtUtc),
                    cancellationToken)
                .ConfigureAwait(false);

            return updated > 0;
        }
    }

    /// <inheritdoc/>
    public async ValueTask<bool> MarkDeletedAsync(
        Guid jobId,
        DateTimeOffset deletedAtUtc,
        CancellationToken cancellationToken = default)
    {
        if (jobId == Guid.Empty)
        {
            return false;
        }

        StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            int updated = await db.WorkspaceBackupJobs
                .Where(x => x.Id == jobId)
                .ExecuteUpdateAsync(
                    setters => setters
                        .SetProperty(static x => x.Status, WorkspaceBackupJobStatus.Deleted)
                        .SetProperty(static x => x.BlobKey, (string?)null)
                        .SetProperty(static x => x.DeletedAtUtc, deletedAtUtc),
                    cancellationToken)
                .ConfigureAwait(false);

            return updated > 0;
        }
    }

    /// <inheritdoc/>
    public async ValueTask<IReadOnlyList<WorkspaceBackupJob>> ListExpiredReadyJobsAsync(
        DateTimeOffset nowUtc,
        int limit = 100,
        CancellationToken cancellationToken = default)
    {
        int boundedLimit = Math.Clamp(limit, 1, 500);
        StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            List<WorkspaceBackupJob> readyWithExpiry = await db.WorkspaceBackupJobs
                .AsNoTracking()
                .Where(x => x.Status == WorkspaceBackupJobStatus.Ready && x.ExpiresAtUtc != null)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);

            return [.. readyWithExpiry
                .Where(x => x.ExpiresAtUtc.HasValue && x.ExpiresAtUtc.Value <= nowUtc)
                .OrderBy(static x => x.ExpiresAtUtc)
                .ThenBy(static x => x.Id)
                .Take(boundedLimit)];
        }
    }

    /// <inheritdoc/>
    public async ValueTask<bool> MarkExpiredAsync(
        Guid jobId,
        DateTimeOffset expiredAtUtc,
        CancellationToken cancellationToken = default)
    {
        if (jobId == Guid.Empty)
        {
            return false;
        }

        StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            int updated = await db.WorkspaceBackupJobs
                .Where(x => x.Id == jobId && x.Status == WorkspaceBackupJobStatus.Ready)
                .ExecuteUpdateAsync(
                    setters => setters
                        .SetProperty(static x => x.Status, WorkspaceBackupJobStatus.Expired)
                        .SetProperty(static x => x.BlobKey, (string?)null)
                        .SetProperty(static x => x.DeletedAtUtc, expiredAtUtc),
                    cancellationToken)
                .ConfigureAwait(false);

            return updated > 0;
        }
    }

    /// <inheritdoc/>
    public async ValueTask<int> FailInterruptedInFlightJobsAsync(
        string errorMessage,
        DateTimeOffset completedAtUtc,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(errorMessage);

        string trimmedError = errorMessage.Trim();
        if (trimmedError.Length > 2000)
        {
            trimmedError = trimmedError[..2000];
        }

        StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            return await db.WorkspaceBackupJobs
                .Where(x => x.Status == WorkspaceBackupJobStatus.Queued || x.Status == WorkspaceBackupJobStatus.Running)
                .ExecuteUpdateAsync(
                    setters => setters
                        .SetProperty(static x => x.Status, WorkspaceBackupJobStatus.Failed)
                        .SetProperty(static x => x.ErrorMessage, trimmedError)
                        .SetProperty(static x => x.CompletedAtUtc, completedAtUtc),
                    cancellationToken)
                .ConfigureAwait(false);
        }
    }

    /// <inheritdoc/>
    public async ValueTask<BackupJobStorageSummary> GetStorageSummaryAsync(
        Guid? workspaceId = null,
        CancellationToken cancellationToken = default)
    {
        StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            var rows = await db.WorkspaceBackupJobs
                .AsNoTracking()
                .Where(x => x.Status == WorkspaceBackupJobStatus.Ready
                    || x.Status == WorkspaceBackupJobStatus.Queued
                    || x.Status == WorkspaceBackupJobStatus.Running)
                .Select(static x => new
                {
                    x.Scope,
                    x.WorkspaceId,
                    x.Status,
                    x.SizeBytes,
                })
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);

            int readyCount = 0;
            int inFlightCount = 0;
            long readyBytes = 0L;
            int workspaceReadyCount = 0;
            long workspaceReadyBytes = 0L;

            foreach (var row in rows)
            {
                if (row.Status is WorkspaceBackupJobStatus.Queued or WorkspaceBackupJobStatus.Running)
                {
                    inFlightCount++;
                    continue;
                }

                long size = row.SizeBytes ?? 0L;
                readyCount++;
                readyBytes += size;

                if (workspaceId.HasValue
                    && row.Scope == BackupArchiveScope.Workspace
                    && row.WorkspaceId == workspaceId.Value)
                {
                    workspaceReadyCount++;
                    workspaceReadyBytes += size;
                }
            }

            return new BackupJobStorageSummary(
                ReadyJobCount: readyCount,
                InFlightJobCount: inFlightCount,
                ReadyStorageBytes: readyBytes,
                WorkspaceReadyJobCount: workspaceReadyCount,
                WorkspaceReadyStorageBytes: workspaceReadyBytes);
        }
    }

    /// <inheritdoc/>
    public void Dispose() => this._enqueueGate.Dispose();
}
