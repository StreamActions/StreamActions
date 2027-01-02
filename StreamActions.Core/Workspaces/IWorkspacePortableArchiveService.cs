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

namespace StreamActions.Core.Workspaces;

/// <summary>
/// Exports and imports portable streaming ZIP <c>.sabackup</c> workspace and global instance archives without leaking secrets.
/// </summary>
public interface IWorkspacePortableArchiveService
{
    /// <summary>
    /// Exports a workspace's portable manifest using default options.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier to export.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The exported <see cref="WorkspacePortableArchive"/> manifest.</returns>
    ValueTask<WorkspacePortableArchive> ExportAsync(Guid workspaceId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Exports a workspace's portable manifest using the specified <paramref name="options"/>.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier to export.</param>
    /// <param name="options">Optional category inclusion flags.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The exported <see cref="WorkspacePortableArchive"/> manifest.</returns>
    ValueTask<WorkspacePortableArchive> ExportAsync(
        Guid workspaceId,
        WorkspaceBackupOptions? options,
        CancellationToken cancellationToken = default)
        => this.ExportAsync(workspaceId, cancellationToken);

    /// <summary>
    /// Imports a <see cref="WorkspacePortableArchive"/> manifest into the target workspace.
    /// </summary>
    /// <param name="workspaceId">The target workspace identifier.</param>
    /// <param name="archive">The archive manifest to import.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous import operation.</returns>
    ValueTask ImportAsync(Guid workspaceId, WorkspacePortableArchive archive, CancellationToken cancellationToken = default);

    /// <summary>
    /// Imports a <see cref="WorkspacePortableArchive"/> manifest using the requested conflict mode and returns a summary.
    /// </summary>
    /// <param name="workspaceId">The target workspace identifier.</param>
    /// <param name="archive">The archive manifest to import.</param>
    /// <param name="conflictMode">Conflict resolution policy for natural-key matches.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="WorkspaceArchiveImportSummary"/> describing counts and excluded secrets.</returns>
    async ValueTask<WorkspaceArchiveImportSummary> ImportWithSummaryAsync(
        Guid workspaceId,
        WorkspacePortableArchive archive,
        WorkspaceArchiveConflictMode conflictMode = WorkspaceArchiveConflictMode.SkipExisting,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(archive);
        await this.ImportAsync(workspaceId, archive, cancellationToken).ConfigureAwait(false);
        return new WorkspaceArchiveImportSummary
        {
            TargetWorkspaceId = workspaceId,
            SourceWorkspaceId = archive.SourceWorkspaceId,
            SourceWorkspaceName = archive.WorkspaceName,
            SourceWorkspaceSlug = archive.WorkspaceSlug,
            ExportedAtUtc = archive.ExportedAtUtc,
            ConflictMode = conflictMode,
            ExcludedSecrets = archive.ExcludedSecrets,
            SecretMetadata = archive.SecretMetadata,
        };
    }

    /// <summary>
    /// Exports a workspace as a streaming ZIP <c>.sabackup</c> container with <c>manifest.json</c> and optional <c>blobs/&lt;sha256&gt;</c> entries.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier to export.</param>
    /// <param name="destination">The writable destination stream.</param>
    /// <param name="options">Optional category and media inclusion flags.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous streaming export.</returns>
    ValueTask ExportWorkspaceZipAsync(
        Guid workspaceId,
        Stream destination,
        WorkspaceBackupOptions? options = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Imports a workspace from a streaming ZIP <c>.sabackup</c> container and returns a detailed summary.
    /// </summary>
    /// <param name="workspaceId">The target workspace identifier.</param>
    /// <param name="source">The readable ZIP archive stream.</param>
    /// <param name="conflictMode">Conflict resolution policy for natural-key matches.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="WorkspaceArchiveImportSummary"/> describing counts and excluded secrets.</returns>
    ValueTask<WorkspaceArchiveImportSummary> ImportWorkspaceZipAsync(
        Guid workspaceId,
        Stream source,
        WorkspaceArchiveConflictMode conflictMode = WorkspaceArchiveConflictMode.SkipExisting,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Exports global instance configuration (and optionally all workspaces) as a streaming ZIP <c>.sabackup</c> container.
    /// </summary>
    /// <param name="destination">The writable destination stream.</param>
    /// <param name="options">Optional global and nested workspace inclusion flags.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous streaming export.</returns>
    ValueTask ExportGlobalZipAsync(
        Stream destination,
        GlobalInstanceBackupOptions? options = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Imports a global instance (and optionally bundled workspaces) from a streaming ZIP <c>.sabackup</c> container.
    /// </summary>
    /// <param name="source">The readable global ZIP archive stream.</param>
    /// <param name="conflictMode">Conflict resolution policy for natural-key matches.</param>
    /// <param name="fallbackOwnerUserId">Optional owner panel user identifier used if a bundled workspace slug does not yet exist on the target instance.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="GlobalInstanceArchiveImportSummary"/> describing imported counts, workspace results, and excluded secrets.</returns>
    ValueTask<GlobalInstanceArchiveImportSummary> ImportGlobalZipAsync(
        Stream source,
        WorkspaceArchiveConflictMode conflictMode = WorkspaceArchiveConflictMode.SkipExisting,
        Guid? fallbackOwnerUserId = null,
        CancellationToken cancellationToken = default);
}
