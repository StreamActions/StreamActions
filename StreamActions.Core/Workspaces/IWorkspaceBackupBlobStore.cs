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
/// Reports available and total filesystem bytes for local backup storage capacity guardrails.
/// </summary>
/// <param name="AvailableBytes">Free bytes currently available to the host process on the target volume.</param>
/// <param name="TotalBytes">Total capacity in bytes of the target volume.</param>
public sealed record BackupDiskSpaceInfo(long AvailableBytes, long TotalBytes)
{
    /// <summary>
    /// Minimum free byte floor required before accepting local backup jobs (512 MiB).
    /// </summary>
    public const long MinFreeDiskBytes = 512L * 1024L * 1024L;

    /// <summary>
    /// Minimum free disk ratio required before accepting local backup jobs (5%).
    /// </summary>
    public const double MinFreeDiskRatio = 0.05d;

    /// <summary>
    /// Gets the free space ratio between <c>0.0</c> and <c>1.0</c>.
    /// </summary>
    public double FreeRatio => this.TotalBytes > 0 ? (double)this.AvailableBytes / this.TotalBytes : 0d;

    /// <summary>
    /// Gets a value indicating whether available space violates the minimum local backup safety floor.
    /// </summary>
    public bool IsBelowSafetyFloor => this.AvailableBytes < MinFreeDiskBytes || this.FreeRatio < MinFreeDiskRatio;
}

/// <summary>
/// Persists, retrieves, and deletes staged <c>.sabackup</c> archive artifacts on local disk or S3-compatible object storage.
/// </summary>
public interface IWorkspaceBackupBlobStore
{
    /// <summary>
    /// Saves a completed temporary <c>.sabackup</c> archive file to durable storage and returns its logical blob key.
    /// </summary>
    /// <param name="scope">The archive scope (<see cref="BackupArchiveScope.Workspace"/> or <see cref="BackupArchiveScope.GlobalInstance"/>).</param>
    /// <param name="workspaceId">The owning workspace identifier for workspace backups, or <see langword="null"/> for global backups.</param>
    /// <param name="backupId">The unique backup job identifier.</param>
    /// <param name="sourceTempFilePath">The path to the staged temporary archive file on local disk.</param>
    /// <param name="sha256Hex">The precomputed 64-character lowercase hexadecimal SHA-256 digest of the archive.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The persisted logical storage blob key.</returns>
    ValueTask<string> SaveFromFileAsync(
        BackupArchiveScope scope,
        Guid? workspaceId,
        Guid backupId,
        string sourceTempFilePath,
        string sha256Hex,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Opens a readable stream over a persisted <c>.sabackup</c> archive, returning <see langword="null"/> if absent.
    /// </summary>
    /// <param name="scope">The archive scope.</param>
    /// <param name="workspaceId">The owning workspace identifier for workspace backups, or <see langword="null"/> for global backups.</param>
    /// <param name="backupId">The unique backup job identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A readable <see cref="Stream"/> owned by the caller, or <see langword="null"/> when not found.</returns>
    ValueTask<Stream?> OpenReadAsync(
        BackupArchiveScope scope,
        Guid? workspaceId,
        Guid backupId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Deletes a persisted <c>.sabackup</c> archive if present.
    /// </summary>
    /// <param name="scope">The archive scope.</param>
    /// <param name="workspaceId">The owning workspace identifier for workspace backups, or <see langword="null"/> for global backups.</param>
    /// <param name="backupId">The unique backup job identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns><see langword="true"/> when the archive existed and was deleted; otherwise, <see langword="false"/>.</returns>
    ValueTask<bool> DeleteAsync(
        BackupArchiveScope scope,
        Guid? workspaceId,
        Guid backupId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Returns available and total free disk space for local storage, or <see langword="null"/> when backed by remote object storage.
    /// </summary>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="BackupDiskSpaceInfo"/> record for local storage, or <see langword="null"/> when unavailable or not applicable.</returns>
    ValueTask<BackupDiskSpaceInfo?> GetAvailableFreeDiskBytesAsync(CancellationToken cancellationToken = default);
}
