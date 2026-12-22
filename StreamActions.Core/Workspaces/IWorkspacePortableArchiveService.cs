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
using System.IO.Compression;
using System.Text.Json;

namespace StreamActions.Core.Workspaces;

/// <summary>
/// Exports and imports portable <c>.sabackup</c> workspace archives without leaking secrets.
/// </summary>
public interface IWorkspacePortableArchiveService
{
    /// <summary>
    /// Default compact JSON serializer options for GZip archive helpers.
    /// </summary>
    private static readonly JsonSerializerOptions _defaultGzipSerializerOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = false,
    };

    /// <summary>
    /// Exports a workspace's configuration and non-secret state into a <see cref="WorkspacePortableArchive"/>.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier to export.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The exported <see cref="WorkspacePortableArchive"/>.</returns>
    ValueTask<WorkspacePortableArchive> ExportAsync(Guid workspaceId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Exports a workspace's configuration and non-secret state into a <see cref="WorkspacePortableArchive"/> with opt-in media asset blob bundling.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier to export.</param>
    /// <param name="includeMediaAssets">Whether to embed base64-encoded media asset blobs in <see cref="WorkspacePortableArchive.MediaBlobs"/>.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The exported <see cref="WorkspacePortableArchive"/>.</returns>
    ValueTask<WorkspacePortableArchive> ExportAsync(
        Guid workspaceId,
        bool includeMediaAssets,
        CancellationToken cancellationToken = default)
        => this.ExportAsync(workspaceId, cancellationToken);

    /// <summary>
    /// Imports a <see cref="WorkspacePortableArchive"/> into the target workspace.
    /// </summary>
    /// <param name="workspaceId">The target workspace identifier.</param>
    /// <param name="archive">The archive to import.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous import operation.</returns>
    ValueTask ImportAsync(Guid workspaceId, WorkspacePortableArchive archive, CancellationToken cancellationToken = default);

    /// <summary>
    /// Exports a workspace into a GZip-compressed <c>.sabackup</c> JSON stream.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier to export.</param>
    /// <param name="destination">The writable destination stream.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous export operation.</returns>
    async ValueTask ExportGzipAsync(
        Guid workspaceId,
        Stream destination,
        CancellationToken cancellationToken = default)
        => await this.ExportGzipAsync(workspaceId, destination, includeMediaAssets: false, cancellationToken).ConfigureAwait(false);

    /// <summary>
    /// Exports a workspace into a GZip-compressed <c>.sabackup</c> JSON stream with opt-in media blob bundling.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier to export.</param>
    /// <param name="destination">The writable destination stream.</param>
    /// <param name="includeMediaAssets">Whether to embed base64-encoded media asset blobs.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous export operation.</returns>
    async ValueTask ExportGzipAsync(
        Guid workspaceId,
        Stream destination,
        bool includeMediaAssets,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(destination);

        WorkspacePortableArchive archive = await this.ExportAsync(workspaceId, includeMediaAssets, cancellationToken).ConfigureAwait(false);
        GZipStream gzipStream = new(destination, CompressionLevel.Optimal, leaveOpen: true);
        await using (gzipStream.ConfigureAwait(false))
        {
            await JsonSerializer.SerializeAsync(gzipStream, archive, _defaultGzipSerializerOptions, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Imports a workspace from a GZip-compressed <c>.sabackup</c> JSON stream.
    /// </summary>
    /// <param name="workspaceId">The target workspace identifier.</param>
    /// <param name="source">The readable GZipped archive stream.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous import operation.</returns>
    async ValueTask ImportGzipAsync(
        Guid workspaceId,
        Stream source,
        CancellationToken cancellationToken = default)
        => _ = await this.ImportGzipWithSummaryAsync(workspaceId, source, cancellationToken).ConfigureAwait(false);

    /// <summary>
    /// Imports a workspace from a GZip-compressed <c>.sabackup</c> JSON stream and returns the deserialized
    /// <see cref="WorkspacePortableArchive"/> summary (including referenced <see cref="WorkspacePortableArchive.SecretMetadata"/> names).
    /// </summary>
    /// <param name="workspaceId">The target workspace identifier.</param>
    /// <param name="source">The readable GZipped archive stream.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The imported <see cref="WorkspacePortableArchive"/> summary.</returns>
    async ValueTask<WorkspacePortableArchive> ImportGzipWithSummaryAsync(
        Guid workspaceId,
        Stream source,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(source);

        GZipStream gzipStream = new(source, CompressionMode.Decompress, leaveOpen: true);
        await using (gzipStream.ConfigureAwait(false))
        {
            WorkspacePortableArchive archive = await JsonSerializer.DeserializeAsync<WorkspacePortableArchive>(gzipStream, _defaultGzipSerializerOptions, cancellationToken).ConfigureAwait(false)
                ?? throw new InvalidDataException("The .sabackup archive payload could not be deserialized.");

            await this.ImportAsync(workspaceId, archive, cancellationToken).ConfigureAwait(false);
            return archive;
        }
    }
}
