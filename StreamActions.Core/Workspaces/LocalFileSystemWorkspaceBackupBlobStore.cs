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

using Microsoft.Extensions.Options;
using StreamActions.Core.Configuration;
using StreamActions.Core.Entities.Workspaces;
using StreamActions.Core.Storage;
using System.Diagnostics.CodeAnalysis;

namespace StreamActions.Core.Workspaces;

/// <summary>
/// Local filesystem implementation of <see cref="IWorkspaceBackupBlobStore"/> rooted at <see cref="PathBootstrapOptions.BackupDir"/>.
/// </summary>
public sealed class LocalFileSystemWorkspaceBackupBlobStore : IWorkspaceBackupBlobStore
{

    /// <summary>
    /// Initializes a new instance of the <see cref="LocalFileSystemWorkspaceBackupBlobStore"/> class.
    /// </summary>
    /// <param name="bootstrapOptions">Host bootstrap options specifying <see cref="PathBootstrapOptions.BackupDir"/>.</param>
    public LocalFileSystemWorkspaceBackupBlobStore(IOptions<BootstrapOptions> bootstrapOptions)
    {
        ArgumentNullException.ThrowIfNull(bootstrapOptions);

        string backupDir = string.IsNullOrWhiteSpace(bootstrapOptions.Value.Paths.BackupDir)
            ? "backups"
            : bootstrapOptions.Value.Paths.BackupDir.Trim();
        this.BackupRootDirectory = Path.GetFullPath(backupDir);
    }

    /// <summary>
    /// Gets the absolute backup root directory path.
    /// </summary>
    internal string BackupRootDirectory { get; }

    /// <inheritdoc />
    public ValueTask<string> SaveFromFileAsync(
        BackupArchiveScope scope,
        Guid? workspaceId,
        Guid backupId,
        string sourceTempFilePath,
        string sha256Hex,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceTempFilePath);

        if (!S3SigV4ClientHelper.IsValidLowercaseSha256Hex(sha256Hex))
        {
            throw new ArgumentException("SHA-256 digest must be exactly 64 lowercase hexadecimal characters.", nameof(sha256Hex));
        }

        string sourceFullPath = Path.GetFullPath(sourceTempFilePath);
        if (!File.Exists(sourceFullPath))
        {
            throw new FileNotFoundException("Temporary backup archive file was not found.", sourceFullPath);
        }

        (string targetPath, string blobKey) = this.ResolveArchivePath(scope, workspaceId, backupId);
        string parentDirectory = Path.GetDirectoryName(targetPath)!;
        _ = Directory.CreateDirectory(parentDirectory);

        File.Move(sourceFullPath, targetPath, overwrite: true);
        return ValueTask.FromResult(blobKey);
    }

    /// <inheritdoc />
    [SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope", Justification = "Ownership of the opened read stream transfers to the caller.")]
    public ValueTask<Stream?> OpenReadAsync(
        BackupArchiveScope scope,
        Guid? workspaceId,
        Guid backupId,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        (string targetPath, _) = this.ResolveArchivePath(scope, workspaceId, backupId);
        if (!File.Exists(targetPath))
        {
            return ValueTask.FromResult<Stream?>(null);
        }

        Stream stream = new FileStream(
            targetPath,
            FileMode.Open,
            FileAccess.Read,
            FileShare.Read | FileShare.Delete,
            bufferSize: 64 * 1024,
            useAsync: true);
        return ValueTask.FromResult<Stream?>(stream);
    }

    /// <inheritdoc />
    public ValueTask<bool> DeleteAsync(
        BackupArchiveScope scope,
        Guid? workspaceId,
        Guid backupId,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        (string targetPath, _) = this.ResolveArchivePath(scope, workspaceId, backupId);
        if (!File.Exists(targetPath))
        {
            return ValueTask.FromResult(false);
        }

        File.Delete(targetPath);
        return ValueTask.FromResult(true);
    }

    /// <inheritdoc />
    public ValueTask<BackupDiskSpaceInfo?> GetAvailableFreeDiskBytesAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            string? probePath = FindExistingDirectoryOrRoot(this.BackupRootDirectory);
            if (string.IsNullOrWhiteSpace(probePath))
            {
                return ValueTask.FromResult<BackupDiskSpaceInfo?>(null);
            }

            DriveInfo drive = new(probePath);
            return !drive.IsReady
                ? ValueTask.FromResult<BackupDiskSpaceInfo?>(null)
                : ValueTask.FromResult<BackupDiskSpaceInfo?>(
                new BackupDiskSpaceInfo(drive.AvailableFreeSpace, drive.TotalSize));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return ValueTask.FromResult<BackupDiskSpaceInfo?>(null);
        }
    }

    /// <summary>
    /// Validates backup coordinates and returns the confined filesystem path and canonical logical blob key.
    /// </summary>
    /// <param name="scope">The backup archive scope.</param>
    /// <param name="workspaceId">The workspace identifier for workspace backups, or <see langword="null"/> for global backups.</param>
    /// <param name="backupId">The unique backup job identifier.</param>
    /// <returns>The confined absolute path and forward-slash logical blob key.</returns>
    internal (string FullPath, string BlobKey) ResolveArchivePath(
        BackupArchiveScope scope,
        Guid? workspaceId,
        Guid backupId)
    {
        string[] segments = BuildLogicalKeySegments(scope, workspaceId, backupId);
        string relativePath = Path.Combine(segments);
        string fullPath = Path.GetFullPath(Path.Combine(this.BackupRootDirectory, relativePath));
        string expectedPrefix = this.BackupRootDirectory.EndsWith(Path.DirectorySeparatorChar)
            ? this.BackupRootDirectory
            : this.BackupRootDirectory + Path.DirectorySeparatorChar;

        return !fullPath.StartsWith(expectedPrefix, StringComparison.OrdinalIgnoreCase)
            ? throw new ArgumentException("Resolved backup archive path escaped backup root directory.", nameof(backupId))
            : ((string FullPath, string BlobKey))(fullPath, string.Join('/', segments));
    }

    /// <summary>
    /// Validates archive coordinates and returns the relative path segments for local backup storage.
    /// </summary>
    /// <param name="scope">The backup archive scope.</param>
    /// <param name="workspaceId">The workspace identifier for workspace backups, or <see langword="null"/> for global backups.</param>
    /// <param name="backupId">The unique backup job identifier.</param>
    /// <returns>Ordered relative path segments.</returns>
    internal static string[] BuildLogicalKeySegments(
        BackupArchiveScope scope,
        Guid? workspaceId,
        Guid backupId)
    {
        if (backupId == Guid.Empty)
        {
            throw new ArgumentException("Backup identifier cannot be empty.", nameof(backupId));
        }

        string fileName = $"{backupId:N}.sabackup";
        return scope switch
        {
            BackupArchiveScope.Workspace when workspaceId.HasValue && workspaceId.Value != Guid.Empty =>
                ["workspaces", workspaceId.Value.ToString("N"), fileName],
            BackupArchiveScope.Workspace =>
                throw new ArgumentException("Workspace backup archives require a non-empty workspace identifier.", nameof(workspaceId)),
            BackupArchiveScope.GlobalInstance when !workspaceId.HasValue =>
                ["global", fileName],
            BackupArchiveScope.GlobalInstance =>
                throw new ArgumentException("Global instance backup archives must not specify a workspace identifier.", nameof(workspaceId)),
            _ => throw new ArgumentOutOfRangeException(nameof(scope), scope, "Unsupported backup archive scope."),
        };
    }

    /// <summary>
    /// Walks up from <paramref name="path"/> until an existing directory or filesystem root is found.
    /// </summary>
    /// <param name="path">The target directory path.</param>
    /// <returns>An existing directory path or root path, or <see langword="null"/> if none can be resolved.</returns>
    private static string? FindExistingDirectoryOrRoot(string path)
    {
        string? current = path;
        while (!string.IsNullOrEmpty(current))
        {
            if (Directory.Exists(current))
            {
                return current;
            }

            string? parent = Path.GetDirectoryName(current);
            if (string.Equals(parent, current, StringComparison.Ordinal))
            {
                break;
            }

            current = parent;
        }

        return Path.GetPathRoot(path);
    }
}
