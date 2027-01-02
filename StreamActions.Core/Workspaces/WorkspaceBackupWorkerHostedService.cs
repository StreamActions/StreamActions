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

using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using StreamActions.Core.Configuration;
using StreamActions.Core.Entities.Configuration;
using StreamActions.Core.Entities.Workspaces;
using System.Diagnostics.CodeAnalysis;
using System.Security.Cryptography;
using System.Text.Json;

namespace StreamActions.Core.Workspaces;

/// <summary>
/// Background worker executing queued workspace and global instance <c>.sabackup</c> archive jobs,
/// recovering interrupted jobs at startup, and sweeping expired backup artifacts every 15 minutes.
/// </summary>
public sealed partial class WorkspaceBackupWorkerHostedService : BackgroundService
{
    /// <summary>
    /// Periodic interval between expiration sweeps (15 minutes).
    /// </summary>
    private static readonly TimeSpan _expirationSweepInterval = TimeSpan.FromMinutes(15);

    /// <summary>
    /// Shared backup orchestration service providing the notification channel, quota helpers, and event publishing.
    /// </summary>
    private readonly WorkspaceBackupService _backupService;

    /// <summary>
    /// Backup archive blob store.
    /// </summary>
    private readonly IWorkspaceBackupBlobStore _blobStore;

    /// <summary>
    /// Optional backup job store (null in core-only hosts without persistence).
    /// </summary>
    private readonly IWorkspaceBackupJobStore? _jobStore;

    /// <summary>
    /// Optional portable archive export service (null in core-only hosts without persistence).
    /// </summary>
    private readonly IWorkspacePortableArchiveService? _archiveService;

    /// <summary>
    /// Time provider for periodic expiration sweeps and job timestamps.
    /// </summary>
    private readonly TimeProvider _timeProvider;

    /// <summary>
    /// Logger instance.
    /// </summary>
    private readonly ILogger<WorkspaceBackupWorkerHostedService> _logger;

    /// <summary>
    /// Concurrency gate coordinating active worker tasks against the dynamically configured concurrency limit.
    /// </summary>
    private readonly SemaphoreSlim _concurrencyGate = new(1, 1);

    /// <summary>
    /// Current count of actively executing backup jobs.
    /// </summary>
    private int _activeWorkers;

    /// <summary>
    /// Initializes a new instance of the <see cref="WorkspaceBackupWorkerHostedService"/> class.
    /// </summary>
    /// <param name="backupService">The coordinating <see cref="WorkspaceBackupService"/>.</param>
    /// <param name="blobStore">The backup archive blob storage backend.</param>
    /// <param name="bootstrapOptions">Host bootstrap options defining <see cref="PathBootstrapOptions.BackupDir"/> and storage provider.</param>
    /// <param name="timeProvider">Time provider for timestamps and periodic sweeps.</param>
    /// <param name="logger">Logger instance.</param>
    /// <param name="jobStore">Optional backup job store.</param>
    /// <param name="archiveService">Optional portable archive service.</param>
    public WorkspaceBackupWorkerHostedService(
        WorkspaceBackupService backupService,
        IWorkspaceBackupBlobStore blobStore,
        IOptions<BootstrapOptions> bootstrapOptions,
        TimeProvider timeProvider,
        ILogger<WorkspaceBackupWorkerHostedService> logger,
        IWorkspaceBackupJobStore? jobStore = null,
        IWorkspacePortableArchiveService? archiveService = null)
    {
        ArgumentNullException.ThrowIfNull(backupService);
        ArgumentNullException.ThrowIfNull(blobStore);
        ArgumentNullException.ThrowIfNull(bootstrapOptions);
        ArgumentNullException.ThrowIfNull(timeProvider);
        ArgumentNullException.ThrowIfNull(logger);

        this._backupService = backupService;
        this._blobStore = blobStore;
        this._timeProvider = timeProvider;
        this._logger = logger;
        this._jobStore = jobStore;
        this._archiveService = archiveService;

        if (bootstrapOptions.Value.MediaStorage.Provider == MediaStorageProvider.S3)
        {
            this.TempDirectory = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "streamactions-backups"));
        }
        else
        {
            string backupDir = string.IsNullOrWhiteSpace(bootstrapOptions.Value.Paths.BackupDir)
                ? "backups"
                : bootstrapOptions.Value.Paths.BackupDir.Trim();
            this.TempDirectory = Path.GetFullPath(Path.Combine(backupDir, ".tmp"));
        }
    }

    /// <summary>
    /// Gets the resolved staging temporary directory path used for in-flight backup files.
    /// </summary>
    internal string TempDirectory { get; }

    /// <inheritdoc />
    public override void Dispose()
    {
        this._concurrencyGate.Dispose();
        base.Dispose();
    }

    /// <summary>
    /// Fails interrupted queued/running jobs left over from a prior host run and deletes orphaned temporary files.
    /// </summary>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The number of interrupted jobs marked failed.</returns>
    internal async ValueTask<int> RunStartupSweepAsync(CancellationToken cancellationToken = default)
    {
        int failedCount = 0;
        if (this._jobStore is not null)
        {
            failedCount = await this._jobStore
                .FailInterruptedInFlightJobsAsync(
                    "Backup job was interrupted by host restart.",
                    this._timeProvider.GetUtcNow(),
                    cancellationToken)
                .ConfigureAwait(false);
        }

        this.CleanupOrphanedTempFiles();
        if (failedCount > 0)
        {
            LogInterruptedJobsFailed(this._logger, failedCount);
        }

        return failedCount;
    }

    /// <summary>
    /// Deletes expired ready backup archive artifacts and transitions their jobs to <see cref="WorkspaceBackupJobStatus.Expired"/>.
    /// </summary>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The number of expired jobs cleaned up.</returns>
    internal async ValueTask<int> CleanupExpiredBackupsAsync(CancellationToken cancellationToken = default)
    {
        if (this._jobStore is null)
        {
            return 0;
        }

        DateTimeOffset nowUtc = this._timeProvider.GetUtcNow();
        IReadOnlyList<WorkspaceBackupJob> expiredJobs = await this._jobStore
            .ListExpiredReadyJobsAsync(nowUtc, limit: 100, cancellationToken)
            .ConfigureAwait(false);

        int cleaned = 0;
        foreach (WorkspaceBackupJob job in expiredJobs)
        {
            _ = await this._blobStore
                .DeleteAsync(job.Scope, job.WorkspaceId, job.Id, cancellationToken)
                .ConfigureAwait(false);

            bool marked = await this._jobStore.MarkExpiredAsync(job.Id, nowUtc, cancellationToken).ConfigureAwait(false);
            if (marked)
            {
                job.Status = WorkspaceBackupJobStatus.Expired;
                job.BlobKey = null;
                job.DeletedAtUtc = nowUtc;
                await this._backupService.PublishJobUpdatedAsync(job, nowUtc, cancellationToken).ConfigureAwait(false);
                cleaned++;
            }
        }

        return cleaned;
    }

    /// <summary>
    /// Executes a single queued backup job immediately, enforcing the configured timeout, staging, hashing, upload, and status transitions.
    /// </summary>
    /// <param name="jobId">The queued backup job identifier.</param>
    /// <param name="cancellationToken">A token to monitor for host shutdown.</param>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous job execution.</returns>
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Individual backup job failures must persist Failed status and emit an event without crashing the worker loop.")]
    internal async ValueTask ProcessJobNowAsync(Guid jobId, CancellationToken cancellationToken = default)
    {
        if (this._jobStore is null || this._archiveService is null)
        {
            return;
        }

        WorkspaceBackupJob? job = await this._jobStore.GetByIdAsync(jobId, cancellationToken).ConfigureAwait(false);
        if (job is null || job.Status != WorkspaceBackupJobStatus.Queued)
        {
            return;
        }

        InstanceSettings settings = await this._backupService.ResolveInstanceSettingsAsync(cancellationToken).ConfigureAwait(false);
        int timeoutMinutes = Math.Clamp(settings.WorkspaceBackupJobTimeoutMinutes, 1, 120);
        using CancellationTokenSource jobTimeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        jobTimeoutCts.CancelAfter(TimeSpan.FromMinutes(timeoutMinutes));
        CancellationToken jobToken = jobTimeoutCts.Token;

        string tempFilePath = Path.Combine(this.TempDirectory, $"{job.Id:N}.sabackup.tmp");
        try
        {
            _ = Directory.CreateDirectory(this.TempDirectory);

            DateTimeOffset startedAtUtc = this._timeProvider.GetUtcNow();
            string exportStage = job.Scope == BackupArchiveScope.GlobalInstance ? "exporting_global" : "exporting_database";
            await this.UpdateAndPublishProgressAsync(
                job,
                WorkspaceBackupJobStatus.Running,
                progressPercent: 15,
                stageKey: exportStage,
                startedAtUtc: startedAtUtc,
                jobToken).ConfigureAwait(false);

            int retentionHours = WorkspaceResourceQuotas.DefaultWorkspaceBackupRetentionHours;
            bool packagingMedia = false;

            FileStream tempStream = new(
                tempFilePath,
                FileMode.Create,
                FileAccess.ReadWrite,
                FileShare.None,
                bufferSize: 64 * 1024,
                useAsync: true);

            await using (tempStream.ConfigureAwait(false))
            {
                if (job.Scope == BackupArchiveScope.GlobalInstance)
                {
                    GlobalInstanceBackupOptions globalOptions = DeserializeGlobalOptions(job.OptionsJson);
                    packagingMedia = globalOptions.IncludeAllWorkspaces && globalOptions.WorkspaceOptions.IncludeMediaAssets;
                    await this._archiveService
                        .ExportGlobalZipAsync(tempStream, globalOptions, jobToken)
                        .ConfigureAwait(false);
                }
                else
                {
                    Guid workspaceId = job.WorkspaceId ?? throw new InvalidOperationException("Workspace backup job is missing WorkspaceId.");
                    WorkspaceBackupOptions workspaceOptions = DeserializeWorkspaceOptions(job.OptionsJson);
                    packagingMedia = workspaceOptions.IncludeMediaAssets;
                    WorkspaceResourceQuotas quotas = await this._backupService
                        .ResolveWorkspaceQuotasAsync(workspaceId, jobToken)
                        .ConfigureAwait(false);
                    retentionHours = quotas.EffectiveWorkspaceBackupRetentionHours;

                    await this._archiveService
                        .ExportWorkspaceZipAsync(workspaceId, tempStream, workspaceOptions, jobToken)
                        .ConfigureAwait(false);
                }

                if (packagingMedia)
                {
                    await this.UpdateAndPublishProgressAsync(
                        job,
                        WorkspaceBackupJobStatus.Running,
                        progressPercent: 65,
                        stageKey: "packaging_media",
                        startedAtUtc: null,
                        jobToken).ConfigureAwait(false);
                }

                await tempStream.FlushAsync(jobToken).ConfigureAwait(false);
            }

            await this.UpdateAndPublishProgressAsync(
                job,
                WorkspaceBackupJobStatus.Running,
                progressPercent: 85,
                stageKey: "finalizing",
                startedAtUtc: null,
                jobToken).ConfigureAwait(false);

            string sha256Hex;
            long sizeBytes;
            FileStream hashStream = new(
                tempFilePath,
                FileMode.Open,
                FileAccess.Read,
                FileShare.Read,
                bufferSize: 64 * 1024,
                useAsync: true);

            await using (hashStream.ConfigureAwait(false))
            {
                sizeBytes = hashStream.Length;
                byte[] digest = await SHA256.HashDataAsync(hashStream, jobToken).ConfigureAwait(false);
                sha256Hex = Convert.ToHexStringLower(digest);
            }

            string blobKey = await this._blobStore
                .SaveFromFileAsync(job.Scope, job.WorkspaceId, job.Id, tempFilePath, sha256Hex, jobToken)
                .ConfigureAwait(false);

            DateTimeOffset completedAtUtc = this._timeProvider.GetUtcNow();
            DateTimeOffset expiresAtUtc = completedAtUtc.AddHours(retentionHours);
            string fileName = WorkspaceBackupService.FormatDefaultFileName(job.Scope, job.WorkspaceId, completedAtUtc);

            _ = await this._jobStore
                .MarkCompletedAsync(job.Id, fileName, blobKey, sizeBytes, sha256Hex, completedAtUtc, expiresAtUtc, cancellationToken)
                .ConfigureAwait(false);

            job.Status = WorkspaceBackupJobStatus.Ready;
            job.ProgressPercent = 100;
            job.StageKey = "ready";
            job.FileName = fileName;
            job.BlobKey = blobKey;
            job.SizeBytes = sizeBytes;
            job.Sha256 = sha256Hex;
            job.ErrorMessage = null;
            job.CompletedAtUtc = completedAtUtc;
            job.ExpiresAtUtc = expiresAtUtc;

            await this._backupService.PublishJobUpdatedAsync(job, completedAtUtc, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException)
        {
            await this.MarkJobFailedSafelyAsync(job, $"Backup job exceeded the {timeoutMinutes}-minute execution timeout.", cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            LogJobExecutionFailed(this._logger, job.Id, ex);
            await this.MarkJobFailedSafelyAsync(job, ex.Message, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            TryDeleteFile(tempFilePath);
        }
    }

    /// <inheritdoc />
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Startup sweep failures must be logged without preventing the background worker loops from starting.")]
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (this._jobStore is null || this._archiveService is null)
        {
            return;
        }

        try
        {
            _ = await this.RunStartupSweepAsync(stoppingToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            return;
        }
        catch (Exception ex)
        {
            LogStartupSweepFailed(this._logger, ex);
        }

        Task expirationLoop = this.RunExpirationLoopAsync(stoppingToken);
        Task jobLoop = this.RunJobDispatchLoopAsync(stoppingToken);
        await Task.WhenAll(expirationLoop, jobLoop).ConfigureAwait(false);
    }

    /// <summary>
    /// Runs the 15-minute periodic sweep removing expired ready backup artifacts.
    /// </summary>
    /// <param name="stoppingToken">Shutdown cancellation token.</param>
    /// <returns>A <see cref="Task"/> completing on shutdown.</returns>
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Background expiration loop must log transient failures and keep running.")]
    private async Task RunExpirationLoopAsync(CancellationToken stoppingToken)
    {
        using PeriodicTimer timer = new(_expirationSweepInterval, this._timeProvider);
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                if (!await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false))
                {
                    break;
                }

                _ = await this.CleanupExpiredBackupsAsync(stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                LogExpirationSweepFailed(this._logger, ex);
            }
        }
    }

    /// <summary>
    /// Reads queued job notifications and dispatches executions bounded by <see cref="InstanceSettings.MaxConcurrentGlobalBackups"/>.
    /// </summary>
    /// <param name="stoppingToken">Shutdown cancellation token.</param>
    /// <returns>A <see cref="Task"/> completing on shutdown.</returns>
    private async Task RunJobDispatchLoopAsync(CancellationToken stoppingToken)
    {
        List<Task> activeTasks = [];
        try
        {
            while (await this._backupService.JobQueueReader.WaitToReadAsync(stoppingToken).ConfigureAwait(false))
            {
                while (this._backupService.JobQueueReader.TryRead(out Guid jobId))
                {
                    InstanceSettings settings = await this._backupService.ResolveInstanceSettingsAsync(stoppingToken).ConfigureAwait(false);
                    int maxConcurrent = Math.Clamp(settings.MaxConcurrentGlobalBackups, 1, 16);

                    await this.WaitForSlotAsync(maxConcurrent, stoppingToken).ConfigureAwait(false);
                    Task workerTask = this.RunTrackedJobAsync(jobId, stoppingToken);
                    activeTasks.Add(workerTask);
                    _ = activeTasks.RemoveAll(static t => t.IsCompleted);
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Graceful host shutdown.
        }
        finally
        {
            if (activeTasks.Count > 0)
            {
                try
                {
                    await Task.WhenAll(activeTasks).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    // Expected during host shutdown.
                }
            }
        }
    }

    /// <summary>
    /// Waits briefly until the active worker count drops below <paramref name="maxConcurrent"/>.
    /// </summary>
    /// <param name="maxConcurrent">The current maximum concurrent backup job ceiling.</param>
    /// <param name="cancellationToken">Shutdown cancellation token.</param>
    /// <returns>A <see cref="Task"/> completing when a slot is available.</returns>
    private async Task WaitForSlotAsync(int maxConcurrent, CancellationToken cancellationToken)
    {
        while (true)
        {
            await this._concurrencyGate.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                if (this._activeWorkers < maxConcurrent)
                {
                    this._activeWorkers++;
                    return;
                }
            }
            finally
            {
                _ = this._concurrencyGate.Release();
            }

            await Task.Delay(TimeSpan.FromMilliseconds(50), this._timeProvider, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Executes a job while decrementing the tracked active worker count upon completion.
    /// </summary>
    /// <param name="jobId">The backup job identifier.</param>
    /// <param name="stoppingToken">Shutdown cancellation token.</param>
    /// <returns>A <see cref="Task"/> representing the job execution lifetime.</returns>
    private async Task RunTrackedJobAsync(Guid jobId, CancellationToken stoppingToken)
    {
        try
        {
            await this.ProcessJobNowAsync(jobId, stoppingToken).ConfigureAwait(false);
        }
        finally
        {
            await this._concurrencyGate.WaitAsync(CancellationToken.None).ConfigureAwait(false);
            try
            {
                this._activeWorkers = Math.Max(0, this._activeWorkers - 1);
            }
            finally
            {
                _ = this._concurrencyGate.Release();
            }
        }
    }

    /// <summary>
    /// Persists progress updates and emits a <see cref="WorkspaceBackupUpdatedEvent"/>.
    /// </summary>
    /// <param name="job">The target backup job.</param>
    /// <param name="status">The lifecycle status.</param>
    /// <param name="progressPercent">The completion percentage.</param>
    /// <param name="stageKey">The stage localization key.</param>
    /// <param name="startedAtUtc">Optional execution start timestamp.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the update operation.</returns>
    private async ValueTask UpdateAndPublishProgressAsync(
        WorkspaceBackupJob job,
        WorkspaceBackupJobStatus status,
        int progressPercent,
        string stageKey,
        DateTimeOffset? startedAtUtc,
        CancellationToken cancellationToken)
    {
        _ = await this._jobStore!
            .UpdateProgressAsync(job.Id, status, progressPercent, stageKey, startedAtUtc, cancellationToken)
            .ConfigureAwait(false);

        job.Status = status;
        job.ProgressPercent = progressPercent;
        job.StageKey = stageKey;
        if (startedAtUtc.HasValue && !job.StartedAtUtc.HasValue)
        {
            job.StartedAtUtc = startedAtUtc.Value;
        }

        await this._backupService.PublishJobUpdatedAsync(job, this._timeProvider.GetUtcNow(), cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Transitions a failed job to <see cref="WorkspaceBackupJobStatus.Failed"/> and publishes its terminal event.
    /// </summary>
    /// <param name="job">The failed job.</param>
    /// <param name="errorMessage">The error summary.</param>
    /// <param name="cancellationToken">Cancellation token used if host is still running.</param>
    /// <returns>A <see cref="ValueTask"/> representing the failure persistence operation.</returns>
    private async ValueTask MarkJobFailedSafelyAsync(
        WorkspaceBackupJob job,
        string errorMessage,
        CancellationToken cancellationToken)
    {
        DateTimeOffset nowUtc = this._timeProvider.GetUtcNow();
        string safeMessage = string.IsNullOrWhiteSpace(errorMessage) ? "Backup job failed." : errorMessage.Trim();
        _ = await this._jobStore!.MarkFailedAsync(job.Id, safeMessage, nowUtc, cancellationToken).ConfigureAwait(false);

        job.Status = WorkspaceBackupJobStatus.Failed;
        job.ErrorMessage = safeMessage;
        job.CompletedAtUtc = nowUtc;
        await this._backupService.PublishJobUpdatedAsync(job, nowUtc, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Removes orphaned <c>*.tmp</c> staging files left behind in <see cref="TempDirectory"/> after a crash.
    /// </summary>
    private void CleanupOrphanedTempFiles()
    {
        if (!Directory.Exists(this.TempDirectory))
        {
            return;
        }

        foreach (string file in Directory.EnumerateFiles(this.TempDirectory, "*.tmp", SearchOption.TopDirectoryOnly))
        {
            TryDeleteFile(file);
        }
    }

    /// <summary>
    /// Deletes a temporary file on a best-effort basis without failing cleanup paths.
    /// </summary>
    /// <param name="path">The file path to remove.</param>
    private static void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (IOException)
        {
            // Best-effort temp file cleanup.
        }
        catch (UnauthorizedAccessException)
        {
            // Best-effort temp file cleanup.
        }
    }

    /// <summary>
    /// Deserializes workspace backup options JSON, falling back to defaults if empty or malformed.
    /// </summary>
    /// <param name="optionsJson">The serialized options JSON.</param>
    /// <returns>The parsed <see cref="WorkspaceBackupOptions"/>.</returns>
    private static WorkspaceBackupOptions DeserializeWorkspaceOptions(string? optionsJson)
    {
        if (string.IsNullOrWhiteSpace(optionsJson))
        {
            return new WorkspaceBackupOptions();
        }

        try
        {
            return JsonSerializer.Deserialize<WorkspaceBackupOptions>(optionsJson, WorkspaceBackupService.JsonOptions)
                ?? new WorkspaceBackupOptions();
        }
        catch (JsonException)
        {
            return new WorkspaceBackupOptions();
        }
    }

    /// <summary>
    /// Deserializes global instance backup options JSON, falling back to defaults if empty or malformed.
    /// </summary>
    /// <param name="optionsJson">The serialized options JSON.</param>
    /// <returns>The parsed <see cref="GlobalInstanceBackupOptions"/>.</returns>
    private static GlobalInstanceBackupOptions DeserializeGlobalOptions(string? optionsJson)
    {
        if (string.IsNullOrWhiteSpace(optionsJson))
        {
            return new GlobalInstanceBackupOptions();
        }

        try
        {
            return JsonSerializer.Deserialize<GlobalInstanceBackupOptions>(optionsJson, WorkspaceBackupService.JsonOptions)
                ?? new GlobalInstanceBackupOptions();
        }
        catch (JsonException)
        {
            return new GlobalInstanceBackupOptions();
        }
    }

    /// <summary>
    /// Logs the count of interrupted backup jobs failed during startup recovery.
    /// </summary>
    /// <param name="logger">The logger instance.</param>
    /// <param name="count">The number of jobs transitioned to failed.</param>
    [LoggerMessage(Level = LogLevel.Warning, Message = "Marked {Count} interrupted backup job(s) as failed during startup sweep.")]
    private static partial void LogInterruptedJobsFailed(ILogger logger, int count);

    /// <summary>
    /// Logs an error encountered during a single backup job execution.
    /// </summary>
    /// <param name="logger">The logger instance.</param>
    /// <param name="jobId">The failed backup job identifier.</param>
    /// <param name="exception">The exception thrown.</param>
    [LoggerMessage(Level = LogLevel.Error, Message = "Backup job {JobId} failed.")]
    private static partial void LogJobExecutionFailed(ILogger logger, Guid jobId, Exception exception);

    /// <summary>
    /// Logs an error encountered during startup interrupted-job recovery.
    /// </summary>
    /// <param name="logger">The logger instance.</param>
    /// <param name="exception">The exception thrown.</param>
    [LoggerMessage(Level = LogLevel.Error, Message = "Backup worker startup sweep failed.")]
    private static partial void LogStartupSweepFailed(ILogger logger, Exception exception);

    /// <summary>
    /// Logs an error encountered during periodic expired-backup cleanup.
    /// </summary>
    /// <param name="logger">The logger instance.</param>
    /// <param name="exception">The exception thrown.</param>
    [LoggerMessage(Level = LogLevel.Error, Message = "Backup expiration sweep failed.")]
    private static partial void LogExpirationSweepFailed(ILogger logger, Exception exception);
}
