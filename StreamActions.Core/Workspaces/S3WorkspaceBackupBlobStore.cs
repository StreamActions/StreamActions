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

namespace StreamActions.Core.Workspaces;

/// <summary>
/// S3- and MinIO-compatible <see cref="IWorkspaceBackupBlobStore"/> streaming <c>.sabackup</c> archives directly from disk via AWS Signature V4.
/// </summary>
/// <remarks>
/// Initializes a new instance of the <see cref="S3WorkspaceBackupBlobStore"/> class.
/// </remarks>
/// <param name="bootstrapOptions">Host bootstrap options containing <see cref="MediaStorageBootstrapOptions"/>.</param>
/// <param name="httpClient">Optional <see cref="HttpClient"/> instance; when <see langword="null"/>, an internal client is created and owned.</param>
/// <param name="timeProvider">Optional time provider (defaults to <see cref="TimeProvider.System"/>).</param>
public sealed class S3WorkspaceBackupBlobStore(
    IOptions<BootstrapOptions> bootstrapOptions,
    HttpClient? httpClient = null,
    TimeProvider? timeProvider = null) : IWorkspaceBackupBlobStore, IDisposable
{
    /// <summary>
    /// Shared S3 Signature V4 HTTP client helper.
    /// </summary>
    private readonly S3SigV4ClientHelper _helper = new(bootstrapOptions, httpClient, timeProvider);

    /// <inheritdoc />
    public async ValueTask<string> SaveFromFileAsync(
        BackupArchiveScope scope,
        Guid? workspaceId,
        Guid backupId,
        string sourceTempFilePath,
        string sha256Hex,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceTempFilePath);

        string[] segments = BuildS3KeySegments(scope, workspaceId, backupId);
        Uri objectUri = this._helper.BuildObjectUri(segments);

        FileStream fileStream = new(
            sourceTempFilePath,
            FileMode.Open,
            FileAccess.Read,
            FileShare.Read,
            bufferSize: 64 * 1024,
            useAsync: true);

        await using (fileStream.ConfigureAwait(false))
        {
            await this._helper
                .PutFileStreamAsync(objectUri, fileStream, sha256Hex, "application/zip", cancellationToken)
                .ConfigureAwait(false);
        }

        return this._helper.FormatObjectKey(segments);
    }

    /// <inheritdoc />
    public ValueTask<Stream?> OpenReadAsync(
        BackupArchiveScope scope,
        Guid? workspaceId,
        Guid backupId,
        CancellationToken cancellationToken = default)
    {
        Uri objectUri = this._helper.BuildObjectUri(BuildS3KeySegments(scope, workspaceId, backupId));
        return this._helper.OpenReadAsync(objectUri, cancellationToken);
    }

    /// <inheritdoc />
    public ValueTask<bool> DeleteAsync(
        BackupArchiveScope scope,
        Guid? workspaceId,
        Guid backupId,
        CancellationToken cancellationToken = default)
    {
        Uri objectUri = this._helper.BuildObjectUri(BuildS3KeySegments(scope, workspaceId, backupId));
        return this._helper.DeleteAsync(objectUri, cancellationToken);
    }

    /// <inheritdoc />
    public ValueTask<BackupDiskSpaceInfo?> GetAvailableFreeDiskBytesAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return ValueTask.FromResult<BackupDiskSpaceInfo?>(null);
    }

    /// <inheritdoc />
    public void Dispose() => this._helper.Dispose();

    /// <summary>
    /// Builds the S3 key segments rooted under <c>backups/</c>.
    /// </summary>
    /// <param name="scope">The backup archive scope.</param>
    /// <param name="workspaceId">The workspace identifier for workspace backups, or <see langword="null"/> for global backups.</param>
    /// <param name="backupId">The unique backup job identifier.</param>
    /// <returns>Ordered S3 key segments below any configured prefix.</returns>
    internal static string[] BuildS3KeySegments(
        BackupArchiveScope scope,
        Guid? workspaceId,
        Guid backupId)
    {
        string[] relative = LocalFileSystemWorkspaceBackupBlobStore.BuildLogicalKeySegments(scope, workspaceId, backupId);
        return ["backups", .. relative];
    }
}
