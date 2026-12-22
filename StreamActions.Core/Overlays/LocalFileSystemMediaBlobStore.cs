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
using System.Diagnostics.CodeAnalysis;

namespace StreamActions.Core.Overlays;

/// <summary>
/// Local filesystem implementation of <see cref="IMediaBlobStore"/> persisting content-addressed blobs under <c>{DataDir}/media/{workspaceId:N}/{sha256}</c>.
/// </summary>
public sealed class LocalFileSystemMediaBlobStore : IMediaBlobStore
{
    /// <summary>
    /// Root directory containing per-workspace content-addressed media folders.
    /// </summary>
    private readonly string _mediaRootDirectory;

    /// <summary>
    /// Initializes a new instance of the <see cref="LocalFileSystemMediaBlobStore"/> class.
    /// </summary>
    /// <param name="bootstrapOptions">The bootstrap options specifying <see cref="PathBootstrapOptions.DataDir"/>.</param>
    public LocalFileSystemMediaBlobStore(IOptions<BootstrapOptions> bootstrapOptions)
    {
        ArgumentNullException.ThrowIfNull(bootstrapOptions);

        string dataDir = string.IsNullOrWhiteSpace(bootstrapOptions.Value.Paths.DataDir)
            ? "data"
            : bootstrapOptions.Value.Paths.DataDir.Trim();
        this._mediaRootDirectory = Path.GetFullPath(Path.Combine(dataDir, "media"));
    }

    /// <inheritdoc />
    public async ValueTask WriteIfMissingAsync(
        Guid workspaceId,
        string sha256,
        Stream content,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(content);
        string targetPath = this.ResolveBlobPath(workspaceId, sha256);

        if (File.Exists(targetPath))
        {
            return;
        }

        string workspaceDirectory = Path.GetDirectoryName(targetPath)!;
        _ = Directory.CreateDirectory(workspaceDirectory);

        string tempPath = Path.Combine(workspaceDirectory, $"{sha256}.{Guid.NewGuid():N}.tmp");
        try
        {
            FileStream writeStream = new(
                tempPath,
                FileMode.CreateNew,
                FileAccess.Write,
                FileShare.None,
                bufferSize: 64 * 1024,
                useAsync: true);

            await using (writeStream.ConfigureAwait(false))
            {
                await content.CopyToAsync(writeStream, 64 * 1024, cancellationToken).ConfigureAwait(false);
                await writeStream.FlushAsync(cancellationToken).ConfigureAwait(false);
            }

            try
            {
                File.Move(tempPath, targetPath, overwrite: false);
            }
            catch (IOException) when (File.Exists(targetPath))
            {
                // Concurrent upload already wrote the identical content-addressed blob.
            }
        }
        finally
        {
            if (File.Exists(tempPath))
            {
                try
                {
                    File.Delete(tempPath);
                }
                catch (IOException)
                {
                    // Best-effort temp file cleanup.
                }
            }
        }
    }

    /// <inheritdoc />
    [SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope", Justification = "Ownership of the opened read stream transfers to the caller.")]
    public ValueTask<Stream?> OpenReadAsync(
        Guid workspaceId,
        string sha256,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        string targetPath = this.ResolveBlobPath(workspaceId, sha256);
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
    public ValueTask<bool> ExistsAsync(
        Guid workspaceId,
        string sha256,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        string targetPath = this.ResolveBlobPath(workspaceId, sha256);
        return ValueTask.FromResult(File.Exists(targetPath));
    }

    /// <inheritdoc />
    public ValueTask<bool> DeleteIfUnusedAsync(
        Guid workspaceId,
        string sha256,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        string targetPath = this.ResolveBlobPath(workspaceId, sha256);
        if (!File.Exists(targetPath))
        {
            return ValueTask.FromResult(false);
        }

        File.Delete(targetPath);
        return ValueTask.FromResult(true);
    }

    /// <summary>
    /// Validates the workspace identifier and SHA-256 digest and resolves a confined filesystem path.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="sha256">The 64-character lowercase hexadecimal SHA-256 digest.</param>
    /// <returns>The confined absolute blob path.</returns>
    /// <exception cref="ArgumentException">Thrown when <paramref name="workspaceId"/> is empty or <paramref name="sha256"/> is invalid.</exception>
    internal string ResolveBlobPath(Guid workspaceId, string sha256)
    {
        if (workspaceId == Guid.Empty)
        {
            throw new ArgumentException("Workspace identifier cannot be empty.", nameof(workspaceId));
        }

        if (!IsValidLowercaseSha256Hex(sha256))
        {
            throw new ArgumentException("SHA-256 digest must be exactly 64 lowercase hexadecimal characters.", nameof(sha256));
        }

        string workspaceFolder = Path.Combine(this._mediaRootDirectory, workspaceId.ToString("N"));
        string fullPath = Path.GetFullPath(Path.Combine(workspaceFolder, sha256));
        string expectedPrefix = workspaceFolder + Path.DirectorySeparatorChar;
        return !fullPath.StartsWith(expectedPrefix, StringComparison.OrdinalIgnoreCase)
            ? throw new ArgumentException("Resolved media blob path escaped workspace directory.", nameof(sha256))
            : fullPath;
    }

    /// <summary>
    /// Validates that <paramref name="sha256"/> consists of exactly 64 lowercase ASCII hexadecimal digits.
    /// </summary>
    /// <param name="sha256">The candidate digest string.</param>
    /// <returns><see langword="true"/> when valid; otherwise <see langword="false"/>.</returns>
    private static bool IsValidLowercaseSha256Hex(string? sha256)
    {
        if (string.IsNullOrEmpty(sha256) || sha256.Length != 64)
        {
            return false;
        }

        foreach (char ch in sha256)
        {
            if (ch is not ((>= '0' and <= '9') or (>= 'a' and <= 'f')))
            {
                return false;
            }
        }

        return true;
    }
}
