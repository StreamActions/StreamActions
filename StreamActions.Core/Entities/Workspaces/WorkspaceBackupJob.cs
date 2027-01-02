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

namespace StreamActions.Core.Entities.Workspaces;

/// <summary>
/// Distinguishes single-workspace backup archives from global instance backup archives.
/// </summary>
public enum BackupArchiveScope
{
    /// <summary>
    /// Backup archive scoped to a single <see cref="Workspace"/>.
    /// </summary>
    Workspace = 0,

    /// <summary>
    /// Backup archive covering global instance data across workspaces.
    /// </summary>
    GlobalInstance = 1,
}

/// <summary>
/// Tracks the execution and retention lifecycle state of a <see cref="WorkspaceBackupJob"/>.
/// </summary>
public enum WorkspaceBackupJobStatus
{
    /// <summary>
    /// The backup job has been accepted and is waiting for a background worker.
    /// </summary>
    Queued = 0,

    /// <summary>
    /// The backup job is actively exporting and packaging archive contents.
    /// </summary>
    Running = 1,

    /// <summary>
    /// The backup archive completed successfully and is available for download until expiration.
    /// </summary>
    Ready = 2,

    /// <summary>
    /// The backup job terminated with an error or timed out.
    /// </summary>
    Failed = 3,

    /// <summary>
    /// The backup archive passed its retention window and its stored artifact has expired.
    /// </summary>
    Expired = 4,

    /// <summary>
    /// The backup archive was explicitly deleted by an operator or automated cleanup.
    /// </summary>
    Deleted = 5,
}

/// <summary>
/// Represents a persisted asynchronous workspace or global instance backup job and its archive artifact metadata.
/// </summary>
public sealed class WorkspaceBackupJob
{
    /// <summary>
    /// Gets or sets the unique backup job identifier.
    /// </summary>
    public Guid Id { get; set; }

    /// <summary>
    /// Gets or sets the scope of the backup archive (<see cref="BackupArchiveScope.Workspace"/> or <see cref="BackupArchiveScope.GlobalInstance"/>).
    /// </summary>
    public BackupArchiveScope Scope { get; set; } = BackupArchiveScope.Workspace;

    /// <summary>
    /// Gets or sets the owning <see cref="Workspace"/> identifier for workspace backups, or <see langword="null"/> for global instance backups.
    /// </summary>
    public Guid? WorkspaceId { get; set; }

    /// <summary>
    /// Gets or sets the optional panel user identifier of the operator who initiated the job.
    /// </summary>
    public Guid? InitiatedByUserId { get; set; }

    /// <summary>
    /// Gets or sets the optional snapshot display name of the operator who initiated the job.
    /// </summary>
    public string? InitiatedByDisplayName { get; set; }

    /// <summary>
    /// Gets or sets the current lifecycle status of the backup job.
    /// </summary>
    public WorkspaceBackupJobStatus Status { get; set; } = WorkspaceBackupJobStatus.Queued;

    /// <summary>
    /// Gets or sets the completion progress percentage from <c>0</c> to <c>100</c>.
    /// </summary>
    public int ProgressPercent { get; set; }

    /// <summary>
    /// Gets or sets the optional machine-readable localization key describing the current execution stage.
    /// </summary>
    public string? StageKey { get; set; }

    /// <summary>
    /// Gets or sets the serialized JSON options specifying what content was requested in the archive.
    /// </summary>
    public string OptionsJson { get; set; } = "{}";

    /// <summary>
    /// Gets or sets the optional user-facing download file name for the generated archive.
    /// </summary>
    public string? FileName { get; set; }

    /// <summary>
    /// Gets or sets the optional storage blob key referencing the persisted archive artifact.
    /// </summary>
    public string? BlobKey { get; set; }

    /// <summary>
    /// Gets or sets the optional byte size of the generated archive artifact.
    /// </summary>
    public long? SizeBytes { get; set; }

    /// <summary>
    /// Gets or sets the optional lowercase hex-encoded SHA-256 checksum of the generated archive artifact.
    /// </summary>
    public string? Sha256 { get; set; }

    /// <summary>
    /// Gets or sets the optional error summary recorded when the job fails.
    /// </summary>
    public string? ErrorMessage { get; set; }

    /// <summary>
    /// Gets or sets the UTC timestamp when the backup job was queued.
    /// </summary>
    public DateTimeOffset CreatedAtUtc { get; set; }

    /// <summary>
    /// Gets or sets the optional UTC timestamp when job execution began.
    /// </summary>
    public DateTimeOffset? StartedAtUtc { get; set; }

    /// <summary>
    /// Gets or sets the optional UTC timestamp when the job reached a terminal execution outcome.
    /// </summary>
    public DateTimeOffset? CompletedAtUtc { get; set; }

    /// <summary>
    /// Gets or sets the optional UTC timestamp when a ready archive expires.
    /// </summary>
    public DateTimeOffset? ExpiresAtUtc { get; set; }

    /// <summary>
    /// Gets or sets the optional UTC timestamp when the archive artifact was deleted.
    /// </summary>
    public DateTimeOffset? DeletedAtUtc { get; set; }
}
