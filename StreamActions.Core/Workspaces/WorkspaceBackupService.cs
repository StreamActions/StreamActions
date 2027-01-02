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

using Microsoft.Extensions.Logging;
using StreamActions.Core.Entities.Configuration;
using StreamActions.Core.Entities.Permissions;
using StreamActions.Core.Entities.Workspaces;
using StreamActions.Core.Permissions;
using System.Diagnostics.CodeAnalysis;
using System.Text.Json;
using System.Threading.Channels;

namespace StreamActions.Core.Workspaces;

/// <summary>
/// Default implementation of <see cref="IWorkspaceBackupService"/> enforcing concurrency, cooldown, quota, queue,
/// free-disk, event publication, and audit/security logging guardrails.
/// </summary>
public sealed partial class WorkspaceBackupService : IWorkspaceBackupService
{
    /// <summary>
    /// Maximum number of ready global instance backup archives retained simultaneously.
    /// </summary>
    public const int MaxReadyGlobalBackups = 3;

    /// <summary>
    /// Compact JSON serializer options used for persisted <see cref="WorkspaceBackupJob.OptionsJson"/> payloads.
    /// </summary>
    internal static JsonSerializerOptions JsonOptions { get; } = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = false,
    };

    /// <summary>
    /// Unbounded in-process notification channel waking <see cref="WorkspaceBackupWorkerHostedService"/> when new jobs are queued.
    /// </summary>
    private readonly Channel<Guid> _jobQueue = Channel.CreateUnbounded<Guid>(new UnboundedChannelOptions
    {
        SingleReader = false,
        SingleWriter = false,
    });

    /// <summary>
    /// Backup job persistence store.
    /// </summary>
    private readonly IWorkspaceBackupJobStore? _jobStore;

    /// <summary>
    /// Backup archive blob store (local filesystem or S3-compatible).
    /// </summary>
    private readonly IWorkspaceBackupBlobStore _blobStore;

    /// <summary>
    /// Optional workspace lookup store.
    /// </summary>
    private readonly IWorkspaceStore? _workspaceStore;

    /// <summary>
    /// Optional permission store for resolving workspace Tier-1 backup quotas.
    /// </summary>
    private readonly IPermissionStore? _permissionStore;

    /// <summary>
    /// Optional instance settings service for global backup limits.
    /// </summary>
    private readonly IInstanceSettingsService? _instanceSettingsService;

    /// <summary>
    /// Optional event bus for emitting <see cref="WorkspaceBackupUpdatedEvent"/> updates.
    /// </summary>
    private readonly IEventBus? _eventBus;

    /// <summary>
    /// Optional workspace audit log service.
    /// </summary>
    private readonly IAuditLogService? _auditLogService;

    /// <summary>
    /// Time provider for deterministic timestamps and cooldown checks.
    /// </summary>
    private readonly TimeProvider _timeProvider;

    /// <summary>
    /// Logger for root global instance security audit events.
    /// </summary>
    private readonly ILogger<WorkspaceBackupService> _logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="WorkspaceBackupService"/> class.
    /// </summary>
    /// <param name="blobStore">Backup archive blob storage backend.</param>
    /// <param name="timeProvider">Time provider for timestamps.</param>
    /// <param name="logger">Logger instance for security events.</param>
    /// <param name="jobStore">Optional backup job persistence store.</param>
    /// <param name="workspaceStore">Optional workspace store for existence validation.</param>
    /// <param name="permissionStore">Optional permission store for resolving Tier-1 quotas.</param>
    /// <param name="instanceSettingsService">Optional instance settings service for global guardrails.</param>
    /// <param name="eventBus">Optional event bus for status updates.</param>
    /// <param name="auditLogService">Optional audit log service for workspace operations.</param>
    public WorkspaceBackupService(
        IWorkspaceBackupBlobStore blobStore,
        TimeProvider timeProvider,
        ILogger<WorkspaceBackupService> logger,
        IWorkspaceBackupJobStore? jobStore = null,
        IWorkspaceStore? workspaceStore = null,
        IPermissionStore? permissionStore = null,
        IInstanceSettingsService? instanceSettingsService = null,
        IEventBus? eventBus = null,
        IAuditLogService? auditLogService = null)
    {
        ArgumentNullException.ThrowIfNull(blobStore);
        ArgumentNullException.ThrowIfNull(timeProvider);
        ArgumentNullException.ThrowIfNull(logger);

        this._blobStore = blobStore;
        this._timeProvider = timeProvider;
        this._logger = logger;
        this._jobStore = jobStore;
        this._workspaceStore = workspaceStore;
        this._permissionStore = permissionStore;
        this._instanceSettingsService = instanceSettingsService;
        this._eventBus = eventBus;
        this._auditLogService = auditLogService;
    }

    /// <summary>
    /// Gets the channel reader consumed by <see cref="WorkspaceBackupWorkerHostedService"/>.
    /// </summary>
    internal ChannelReader<Guid> JobQueueReader => this._jobQueue.Reader;

    /// <inheritdoc />
    public async ValueTask<WorkspaceBackupRequestResult> RequestWorkspaceBackupAsync(
        Guid workspaceId,
        WorkspaceBackupOptions? options = null,
        Guid? initiatedByUserId = null,
        string? initiatedByDisplayName = null,
        bool bypassCooldown = false,
        bool isPersonalAccessToken = false,
        CancellationToken cancellationToken = default)
    {
        if (workspaceId == Guid.Empty)
        {
            throw new ArgumentException("Workspace identifier cannot be empty.", nameof(workspaceId));
        }

        IWorkspaceBackupJobStore jobStore = this.RequireJobStore();
        if (this._workspaceStore is not null)
        {
            _ = await this._workspaceStore.GetByIdAsync(workspaceId, cancellationToken).ConfigureAwait(false)
                ?? throw new KeyNotFoundException($"Workspace '{workspaceId}' was not found.");
        }

        BackupDiskSpaceInfo? diskSpace = await this._blobStore.GetAvailableFreeDiskBytesAsync(cancellationToken).ConfigureAwait(false);
        if (diskSpace is not null && diskSpace.IsBelowSafetyFloor)
        {
            return new WorkspaceBackupRequestResult(
                BackupJobCreateOutcome.GlobalStorageQuotaExceeded,
                ErrorMessage: $"Local backup storage free space is below the safety floor ({diskSpace.AvailableBytes} bytes free, {diskSpace.FreeRatio:P1}).",
                RejectedForDiskSpace: true);
        }

        WorkspaceResourceQuotas quotas = await this.ResolveWorkspaceQuotasAsync(workspaceId, cancellationToken).ConfigureAwait(false);
        InstanceSettings settings = await this.ResolveInstanceSettingsAsync(cancellationToken).ConfigureAwait(false);
        bool effectiveBypassCooldown = bypassCooldown && !isPersonalAccessToken;

        BackupJobQuotaConstraints constraints = new(
            CooldownMinutes: effectiveBypassCooldown ? 0 : quotas.EffectiveWorkspaceBackupCooldownMinutes,
            MaxReadyBackupsPerWorkspace: quotas.EffectiveMaxReadyBackupsPerWorkspace,
            MaxWorkspaceStorageBytes: quotas.EffectiveMaxWorkspaceBackupStorageBytes,
            MaxGlobalStorageBytes: settings.MaxGlobalBackupStorageBytes > 0
                ? settings.MaxGlobalBackupStorageBytes
                : InstanceSettings.DefaultMaxGlobalBackupStorageBytes,
            MaxQueuedGlobalJobs: Math.Clamp(settings.MaxQueuedGlobalBackups, 1, 128));

        WorkspaceBackupOptions effectiveOptions = options ?? new WorkspaceBackupOptions();
        DateTimeOffset nowUtc = this._timeProvider.GetUtcNow();
        WorkspaceBackupJob job = new()
        {
            Id = Guid.CreateVersion7(),
            Scope = BackupArchiveScope.Workspace,
            WorkspaceId = workspaceId,
            InitiatedByUserId = initiatedByUserId,
            InitiatedByDisplayName = initiatedByDisplayName,
            Status = WorkspaceBackupJobStatus.Queued,
            ProgressPercent = 0,
            StageKey = "queued",
            OptionsJson = JsonSerializer.Serialize(effectiveOptions, JsonOptions),
            CreatedAtUtc = nowUtc,
        };

        BackupJobCreateResult createResult = await jobStore
            .TryCreateQueuedJobAsync(job, constraints, nowUtc, cancellationToken)
            .ConfigureAwait(false);

        if (!createResult.IsCreated || createResult.Job is null)
        {
            return new WorkspaceBackupRequestResult(
                createResult.Outcome,
                RetryAfterUtc: createResult.RetryAfterUtc,
                ErrorMessage: createResult.ErrorMessage);
        }

        WorkspaceBackupJob persisted = createResult.Job;
        await this.RecordWorkspaceAuditAsync(
            workspaceId,
            initiatedByUserId,
            initiatedByDisplayName,
            "workspace.backup.create",
            persisted.Id.ToString("D"),
            JsonSerializer.Serialize(new
            {
                jobId = persisted.Id,
                bypassedCooldown = effectiveBypassCooldown,
                isPersonalAccessToken,
                includeMediaAssets = effectiveOptions.IncludeMediaAssets,
            }, JsonOptions),
            cancellationToken).ConfigureAwait(false);

        await this.PublishJobUpdatedAsync(persisted, nowUtc, cancellationToken).ConfigureAwait(false);
        _ = this._jobQueue.Writer.TryWrite(persisted.Id);

        return new WorkspaceBackupRequestResult(BackupJobCreateOutcome.Created, Job: persisted);
    }

    /// <inheritdoc />
    public async ValueTask<WorkspaceBackupRequestResult> RequestGlobalBackupAsync(
        GlobalInstanceBackupOptions? options = null,
        Guid? initiatedByUserId = null,
        string? initiatedByDisplayName = null,
        CancellationToken cancellationToken = default)
    {
        IWorkspaceBackupJobStore jobStore = this.RequireJobStore();

        BackupDiskSpaceInfo? diskSpace = await this._blobStore.GetAvailableFreeDiskBytesAsync(cancellationToken).ConfigureAwait(false);
        if (diskSpace is not null && diskSpace.IsBelowSafetyFloor)
        {
            return new WorkspaceBackupRequestResult(
                BackupJobCreateOutcome.GlobalStorageQuotaExceeded,
                ErrorMessage: $"Local backup storage free space is below the safety floor ({diskSpace.AvailableBytes} bytes free, {diskSpace.FreeRatio:P1}).",
                RejectedForDiskSpace: true);
        }

        BackupJobPagedResult existingReady = await jobStore.ListAllAsync(
            new BackupJobQueryFilter(
                Scope: BackupArchiveScope.GlobalInstance,
                Status: WorkspaceBackupJobStatus.Ready,
                Skip: 0,
                Take: MaxReadyGlobalBackups + 1),
            cancellationToken).ConfigureAwait(false);

        if (existingReady.TotalCount >= MaxReadyGlobalBackups)
        {
            return new WorkspaceBackupRequestResult(
                BackupJobCreateOutcome.MaxReadyBackupsReached,
                ErrorMessage: $"The maximum number of ready global instance backups ({MaxReadyGlobalBackups}) has been reached.");
        }

        InstanceSettings settings = await this.ResolveInstanceSettingsAsync(cancellationToken).ConfigureAwait(false);
        BackupJobQuotaConstraints constraints = new(
            CooldownMinutes: 0,
            MaxReadyBackupsPerWorkspace: MaxReadyGlobalBackups,
            MaxWorkspaceStorageBytes: 0,
            MaxGlobalStorageBytes: settings.MaxGlobalBackupStorageBytes > 0
                ? settings.MaxGlobalBackupStorageBytes
                : InstanceSettings.DefaultMaxGlobalBackupStorageBytes,
            MaxQueuedGlobalJobs: Math.Clamp(settings.MaxQueuedGlobalBackups, 1, 128));

        GlobalInstanceBackupOptions effectiveOptions = options ?? new GlobalInstanceBackupOptions();
        DateTimeOffset nowUtc = this._timeProvider.GetUtcNow();
        WorkspaceBackupJob job = new()
        {
            Id = Guid.CreateVersion7(),
            Scope = BackupArchiveScope.GlobalInstance,
            WorkspaceId = null,
            InitiatedByUserId = initiatedByUserId,
            InitiatedByDisplayName = initiatedByDisplayName,
            Status = WorkspaceBackupJobStatus.Queued,
            ProgressPercent = 0,
            StageKey = "queued",
            OptionsJson = JsonSerializer.Serialize(effectiveOptions, JsonOptions),
            CreatedAtUtc = nowUtc,
        };

        BackupJobCreateResult createResult = await jobStore
            .TryCreateQueuedJobAsync(job, constraints, nowUtc, cancellationToken)
            .ConfigureAwait(false);

        if (!createResult.IsCreated || createResult.Job is null)
        {
            return new WorkspaceBackupRequestResult(
                createResult.Outcome,
                RetryAfterUtc: createResult.RetryAfterUtc,
                ErrorMessage: createResult.ErrorMessage);
        }

        WorkspaceBackupJob persisted = createResult.Job;
        LogGlobalBackupSecurityAction(
            this._logger,
            "create",
            persisted.Id,
            initiatedByUserId,
            string.IsNullOrWhiteSpace(initiatedByDisplayName) ? "System" : initiatedByDisplayName.Trim(),
            effectiveOptions.IncludeAllWorkspaces);

        await this.PublishJobUpdatedAsync(persisted, nowUtc, cancellationToken).ConfigureAwait(false);
        _ = this._jobQueue.Writer.TryWrite(persisted.Id);

        return new WorkspaceBackupRequestResult(BackupJobCreateOutcome.Created, Job: persisted);
    }

    /// <inheritdoc />
    public ValueTask<WorkspaceBackupJob?> GetJobAsync(Guid jobId, CancellationToken cancellationToken = default) =>
        this.RequireJobStore().GetByIdAsync(jobId, cancellationToken);

    /// <inheritdoc />
    public ValueTask<IReadOnlyList<WorkspaceBackupJob>> ListWorkspaceJobsAsync(
        Guid workspaceId,
        int limit = 50,
        CancellationToken cancellationToken = default) =>
        this.RequireJobStore().ListByWorkspaceAsync(workspaceId, limit, cancellationToken);

    /// <inheritdoc />
    public ValueTask<BackupJobPagedResult> ListAllJobsAsync(
        BackupJobQueryFilter filter,
        CancellationToken cancellationToken = default) =>
        this.RequireJobStore().ListAllAsync(filter, cancellationToken);

    /// <inheritdoc />
    [SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope", Justification = "Ownership of the opened backup stream transfers to the returned BackupDownloadHandle.")]
    public async ValueTask<BackupDownloadHandle?> OpenDownloadStreamAsync(
        Guid jobId,
        Guid? expectedWorkspaceId = null,
        Guid? actorUserId = null,
        string? actorDisplayName = null,
        CancellationToken cancellationToken = default)
    {
        IWorkspaceBackupJobStore jobStore = this.RequireJobStore();
        WorkspaceBackupJob? job = await jobStore.GetByIdAsync(jobId, cancellationToken).ConfigureAwait(false);
        if (job is null || job.Status != WorkspaceBackupJobStatus.Ready)
        {
            return null;
        }

        if (expectedWorkspaceId.HasValue && (job.Scope != BackupArchiveScope.Workspace || job.WorkspaceId != expectedWorkspaceId.Value))
        {
            return null;
        }

        Stream? stream = await this._blobStore
            .OpenReadAsync(job.Scope, job.WorkspaceId, job.Id, cancellationToken)
            .ConfigureAwait(false);
        if (stream is null)
        {
            return null;
        }

        string fileName = string.IsNullOrWhiteSpace(job.FileName)
            ? FormatDefaultFileName(job.Scope, job.WorkspaceId, job.CompletedAtUtc ?? job.CreatedAtUtc)
            : job.FileName.Trim();

        if (job.Scope == BackupArchiveScope.Workspace && job.WorkspaceId.HasValue)
        {
            await this.RecordWorkspaceAuditAsync(
                job.WorkspaceId.Value,
                actorUserId,
                actorDisplayName,
                "workspace.backup.download",
                job.Id.ToString("D"),
                JsonSerializer.Serialize(new { jobId = job.Id, fileName, sizeBytes = job.SizeBytes }, JsonOptions),
                cancellationToken).ConfigureAwait(false);
        }
        else
        {
            LogGlobalBackupSecurityAction(
                this._logger,
                "download",
                job.Id,
                actorUserId,
                string.IsNullOrWhiteSpace(actorDisplayName) ? "System" : actorDisplayName.Trim(),
                includesWorkspaces: false);
        }

        return new BackupDownloadHandle(job, stream, fileName);
    }

    /// <inheritdoc />
    public async ValueTask<bool> DeleteBackupAsync(
        Guid jobId,
        Guid? expectedWorkspaceId = null,
        Guid? actorUserId = null,
        string? actorDisplayName = null,
        CancellationToken cancellationToken = default)
    {
        IWorkspaceBackupJobStore jobStore = this.RequireJobStore();
        WorkspaceBackupJob? job = await jobStore.GetByIdAsync(jobId, cancellationToken).ConfigureAwait(false);
        if (job is null || job.Status is WorkspaceBackupJobStatus.Queued or WorkspaceBackupJobStatus.Running)
        {
            return false;
        }

        if (expectedWorkspaceId.HasValue && (job.Scope != BackupArchiveScope.Workspace || job.WorkspaceId != expectedWorkspaceId.Value))
        {
            return false;
        }

        _ = await this._blobStore
            .DeleteAsync(job.Scope, job.WorkspaceId, job.Id, cancellationToken)
            .ConfigureAwait(false);

        DateTimeOffset nowUtc = this._timeProvider.GetUtcNow();
        bool markedDeleted = await jobStore.MarkDeletedAsync(job.Id, nowUtc, cancellationToken).ConfigureAwait(false);
        if (!markedDeleted)
        {
            return false;
        }

        if (job.Scope == BackupArchiveScope.Workspace && job.WorkspaceId.HasValue)
        {
            await this.RecordWorkspaceAuditAsync(
                job.WorkspaceId.Value,
                actorUserId,
                actorDisplayName,
                "workspace.backup.delete",
                job.Id.ToString("D"),
                JsonSerializer.Serialize(new { jobId = job.Id, fileName = job.FileName, sizeBytes = job.SizeBytes }, JsonOptions),
                cancellationToken).ConfigureAwait(false);
        }
        else
        {
            LogGlobalBackupSecurityAction(
                this._logger,
                "delete",
                job.Id,
                actorUserId,
                string.IsNullOrWhiteSpace(actorDisplayName) ? "System" : actorDisplayName.Trim(),
                includesWorkspaces: false);
        }

        job.Status = WorkspaceBackupJobStatus.Deleted;
        job.BlobKey = null;
        job.DeletedAtUtc = nowUtc;
        await this.PublishJobUpdatedAsync(job, nowUtc, cancellationToken).ConfigureAwait(false);
        return true;
    }

    /// <inheritdoc />
    public async ValueTask<BackupStorageReport> GetStorageSummaryAsync(
        Guid? workspaceId = null,
        CancellationToken cancellationToken = default)
    {
        IWorkspaceBackupJobStore jobStore = this.RequireJobStore();
        BackupJobStorageSummary summary = await jobStore.GetStorageSummaryAsync(workspaceId, cancellationToken).ConfigureAwait(false);
        BackupDiskSpaceInfo? diskSpace = await this._blobStore.GetAvailableFreeDiskBytesAsync(cancellationToken).ConfigureAwait(false);
        InstanceSettings settings = await this.ResolveInstanceSettingsAsync(cancellationToken).ConfigureAwait(false);

        WorkspaceResourceQuotas quotas = workspaceId.HasValue && workspaceId.Value != Guid.Empty
            ? await this.ResolveWorkspaceQuotasAsync(workspaceId.Value, cancellationToken).ConfigureAwait(false)
            : WorkspaceResourceQuotas.DefaultBaseline;

        return new BackupStorageReport(
            Jobs: summary,
            DiskSpace: diskSpace,
            WorkspaceQuotaBytes: quotas.EffectiveMaxWorkspaceBackupStorageBytes,
            GlobalQuotaBytes: settings.MaxGlobalBackupStorageBytes > 0
                ? settings.MaxGlobalBackupStorageBytes
                : InstanceSettings.DefaultMaxGlobalBackupStorageBytes,
            MaxReadyBackupsPerWorkspace: quotas.EffectiveMaxReadyBackupsPerWorkspace,
            CooldownMinutes: quotas.EffectiveWorkspaceBackupCooldownMinutes,
            RetentionHours: quotas.EffectiveWorkspaceBackupRetentionHours);
    }

    /// <inheritdoc />
    public async ValueTask RecordRestoreAuditAsync(
        BackupArchiveScope scope,
        Guid? workspaceId,
        Guid? actorUserId = null,
        string? actorDisplayName = null,
        string? sourceSummary = null,
        CancellationToken cancellationToken = default)
    {
        if (scope == BackupArchiveScope.Workspace && workspaceId.HasValue && workspaceId.Value != Guid.Empty)
        {
            await this.RecordWorkspaceAuditAsync(
                workspaceId.Value,
                actorUserId,
                actorDisplayName,
                "workspace.backup.restore",
                workspaceId.Value.ToString("D"),
                string.IsNullOrWhiteSpace(sourceSummary) ? null : JsonSerializer.Serialize(new { source = sourceSummary.Trim() }, JsonOptions),
                cancellationToken).ConfigureAwait(false);
            return;
        }

        LogGlobalBackupSecurityAction(
            this._logger,
            "restore",
            Guid.Empty,
            actorUserId,
            string.IsNullOrWhiteSpace(actorDisplayName) ? "System" : actorDisplayName.Trim(),
            includesWorkspaces: false);
    }

    /// <summary>
    /// Formats the canonical download filename for a completed backup archive.
    /// </summary>
    /// <param name="scope">The backup archive scope.</param>
    /// <param name="workspaceId">The workspace identifier for workspace backups.</param>
    /// <param name="timestampUtc">The completion UTC timestamp.</param>
    /// <returns>The standardized <c>.sabackup</c> filename.</returns>
    internal static string FormatDefaultFileName(BackupArchiveScope scope, Guid? workspaceId, DateTimeOffset timestampUtc)
    {
        DateTime utc = timestampUtc.UtcDateTime;
        return scope == BackupArchiveScope.GlobalInstance
            ? $"streamactions-global-{utc:yyyyMMdd-HHmmss}Z.sabackup"
            : $"streamactions-{workspaceId ?? Guid.Empty:D}-{utc:yyyyMMdd-HHmmss}Z.sabackup";
    }

    /// <summary>
    /// Resolves effective Tier-1 backup quotas for <paramref name="workspaceId"/>.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The resolved <see cref="WorkspaceResourceQuotas"/>.</returns>
    internal async ValueTask<WorkspaceResourceQuotas> ResolveWorkspaceQuotasAsync(Guid workspaceId, CancellationToken cancellationToken)
    {
        if (this._permissionStore is null)
        {
            return WorkspaceResourceQuotas.DefaultBaseline;
        }

        IReadOnlyList<PermissionGroup> globalGroups = await this._permissionStore
            .GetGlobalGroupsForWorkspaceAsync(workspaceId, cancellationToken)
            .ConfigureAwait(false);

        return WorkspaceResourceQuotas.ResolveEffective(globalGroups.Select(static g => new WorkspaceResourceQuotas(
            MaxClearScriptTotalRamBytes: g.MaxClearScriptTotalRamBytes,
            MaxActionBlocksPerFlow: g.MaxActionBlocksPerFlow,
            MaxActionBlockFlowRuntimeSeconds: g.MaxActionBlockFlowRuntimeSeconds,
            MaxClearScriptBurstRamBytes: g.MaxClearScriptBurstRamBytes,
            MaxMediaFileSizeBytes: g.MaxMediaFileSizeBytes,
            MaxWorkspaceMediaStorageBytes: g.MaxWorkspaceMediaStorageBytes,
            MaxOverlaysPerWorkspace: g.MaxOverlaysPerWorkspace,
            MaxComponentsPerOverlay: g.MaxComponentsPerOverlay,
            MaxQueuedAnnouncementsPerWorkspace: g.MaxQueuedAnnouncementsPerWorkspace,
            WorkspaceBackupCooldownMinutes: g.WorkspaceBackupCooldownMinutes,
            MaxReadyBackupsPerWorkspace: g.MaxReadyBackupsPerWorkspace,
            MaxWorkspaceBackupStorageBytes: g.MaxWorkspaceBackupStorageBytes,
            WorkspaceBackupRetentionHours: g.WorkspaceBackupRetentionHours,
            MaxKeyValueEntries: g.MaxKeyValueEntries,
            MaxKeyValueBytes: g.MaxKeyValueBytes)));
    }

    /// <summary>
    /// Resolves global instance settings or returns default settings when unavailable.
    /// </summary>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The active or default <see cref="InstanceSettings"/>.</returns>
    internal async ValueTask<InstanceSettings> ResolveInstanceSettingsAsync(CancellationToken cancellationToken) =>
        this._instanceSettingsService is null
            ? new InstanceSettings()
            : await this._instanceSettingsService.GetAsync(cancellationToken).ConfigureAwait(false);

    /// <summary>
    /// Emits a <see cref="WorkspaceBackupUpdatedEvent"/> on the configured <see cref="IEventBus"/> if available.
    /// </summary>
    /// <param name="job">The backup job snapshot.</param>
    /// <param name="updatedAtUtc">The event timestamp.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the publication operation.</returns>
    internal ValueTask PublishJobUpdatedAsync(
        WorkspaceBackupJob job,
        DateTimeOffset updatedAtUtc,
        CancellationToken cancellationToken) =>
        this._eventBus is null
            ? ValueTask.CompletedTask
            : this._eventBus.PublishAsync(
                new WorkspaceBackupUpdatedEvent(
                    job.Id,
                    job.Scope,
                    job.WorkspaceId,
                    job.Status,
                    job.ProgressPercent,
                    job.StageKey,
                    job.FileName,
                    job.SizeBytes,
                    job.ErrorMessage,
                    updatedAtUtc),
                cancellationToken);

    /// <summary>
    /// Writes a workspace-scoped backup audit log entry when <see cref="IAuditLogService"/> is registered.
    /// </summary>
    /// <param name="workspaceId">The target workspace identifier.</param>
    /// <param name="actorUserId">Optional initiating panel user identifier.</param>
    /// <param name="actorDisplayName">Optional display name snapshot.</param>
    /// <param name="actionType">The audit action type identifier.</param>
    /// <param name="entityId">Optional affected entity identifier.</param>
    /// <param name="afterJson">Optional non-secret redacted JSON payload.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the write operation.</returns>
    private ValueTask RecordWorkspaceAuditAsync(
        Guid workspaceId,
        Guid? actorUserId,
        string? actorDisplayName,
        string actionType,
        string? entityId,
        string? afterJson,
        CancellationToken cancellationToken) =>
        this._auditLogService is null
            ? ValueTask.CompletedTask
            : this._auditLogService.RecordAsync(
                new WorkspaceAuditLog
                {
                    Id = Guid.CreateVersion7(),
                    WorkspaceId = workspaceId,
                    ActorUserId = actorUserId,
                    ActorDisplayName = string.IsNullOrWhiteSpace(actorDisplayName) ? "System" : actorDisplayName.Trim(),
                    Source = AuditSource.WebUI,
                    ActionType = actionType,
                    EntityId = entityId,
                    AfterJsonRedacted = afterJson,
                    TimestampUtc = this._timeProvider.GetUtcNow(),
                },
                cancellationToken);

    /// <summary>
    /// Returns the registered <see cref="IWorkspaceBackupJobStore"/> or throws <see cref="InvalidOperationException"/> when unconfigured.
    /// </summary>
    /// <returns>The active <see cref="IWorkspaceBackupJobStore"/>.</returns>
    private IWorkspaceBackupJobStore RequireJobStore() =>
        this._jobStore ?? throw new InvalidOperationException("IWorkspaceBackupJobStore is not registered in this host.");

    /// <summary>
    /// Emits a structured security log entry for root-only global instance backup operations.
    /// </summary>
    /// <param name="logger">The logger instance.</param>
    /// <param name="action">The performed action (<c>create</c>, <c>download</c>, <c>delete</c>, or <c>restore</c>).</param>
    /// <param name="jobId">The related backup job identifier.</param>
    /// <param name="actorUserId">Optional initiating panel user identifier.</param>
    /// <param name="actorDisplayName">Display name snapshot of the actor.</param>
    /// <param name="includesWorkspaces">Whether bundled workspaces were requested (create only).</param>
    [LoggerMessage(
        Level = LogLevel.Information,
        Message = "Security audit: Global instance backup action={Action} jobId={JobId} actorUserId={ActorUserId} actor={ActorDisplayName} includesWorkspaces={IncludesWorkspaces}.")]
    private static partial void LogGlobalBackupSecurityAction(
        ILogger logger,
        string action,
        Guid jobId,
        Guid? actorUserId,
        string actorDisplayName,
        bool includesWorkspaces);
}
