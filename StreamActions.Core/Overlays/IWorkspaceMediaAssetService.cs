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

using StreamActions.Core.Entities.Features;

namespace StreamActions.Core.Overlays;

/// <summary>
/// Outcome status codes for workspace media asset upload operations.
/// </summary>
public enum MediaUploadStatus
{
    /// <summary>
    /// The media asset was validated, persisted, and stored within quotas.
    /// </summary>
    Succeeded = 0,

    /// <summary>
    /// The supplied VFS path failed path normalization or validation.
    /// </summary>
    InvalidPath = 1,

    /// <summary>
    /// The payload failed server-side magic-byte format or MIME verification.
    /// </summary>
    InvalidFormat = 2,

    /// <summary>
    /// The file size exceeded the effective workspace <c>MaxMediaFileSizeBytes</c> quota.
    /// </summary>
    FileTooLarge = 3,

    /// <summary>
    /// Adding the file would exceed the effective workspace <c>MaxWorkspaceMediaStorageBytes</c> quota.
    /// </summary>
    WorkspaceQuotaExceeded = 4,

    /// <summary>
    /// Adding the file would exceed the instance-wide <c>MaxGlobalMediaStorageBytes</c> ceiling.
    /// </summary>
    GlobalQuotaExceeded = 5,

    /// <summary>
    /// A media asset already exists at the normalized VFS path within the workspace.
    /// </summary>
    DuplicatePath = 6,
}

/// <summary>
/// Outcome status codes for workspace media asset deletion operations.
/// </summary>
public enum MediaDeleteStatus
{
    /// <summary>
    /// The media asset metadata record was deleted.
    /// </summary>
    Deleted = 0,

    /// <summary>
    /// The specified media asset was not found in the workspace.
    /// </summary>
    NotFound = 1,

    /// <summary>
    /// One or more overlays still reference the asset and <c>force</c> was not specified.
    /// </summary>
    ReferencedByOverlays = 2,
}

/// <summary>
/// Request payload for uploading a media asset into a workspace VFS.
/// </summary>
/// <param name="WorkspaceId">The target workspace identifier.</param>
/// <param name="VfsPath">The requested virtual file system path.</param>
/// <param name="DisplayName">Optional human-readable display name.</param>
/// <param name="DeclaredMimeType">Optional client-declared MIME type checked for spoofing.</param>
/// <param name="Content">The readable media content stream.</param>
/// <param name="DeclaredLengthBytes">Optional declared stream length for early fast-fail checks.</param>
public sealed record MediaUploadRequest(
    Guid WorkspaceId,
    string VfsPath,
    string? DisplayName,
    string? DeclaredMimeType,
    Stream Content,
    long? DeclaredLengthBytes = null);

/// <summary>
/// Result of a workspace media asset upload attempt.
/// </summary>
/// <param name="Succeeded">Whether the upload succeeded.</param>
/// <param name="Status">The upload status code.</param>
/// <param name="Asset">The persisted <see cref="WorkspaceMediaAsset"/> when successful.</param>
/// <param name="FailureReason">The diagnostic failure message when unsuccessful.</param>
/// <param name="Deduplicated">Whether an existing physical blob with the same SHA-256 digest was reused.</param>
public sealed record MediaUploadResult(
    bool Succeeded,
    MediaUploadStatus Status,
    WorkspaceMediaAsset? Asset = null,
    string? FailureReason = null,
    bool Deduplicated = false);

/// <summary>
/// Result of a workspace media asset deletion attempt.
/// </summary>
/// <param name="Succeeded">Whether the asset was deleted.</param>
/// <param name="Status">The deletion status code.</param>
/// <param name="ReferencingOverlays">Overlays referencing the asset when deletion was blocked or forced.</param>
/// <param name="BlobDeleted">Whether the underlying physical blob was removed (last reference deleted).</param>
/// <param name="FailureReason">The diagnostic failure message when unsuccessful.</param>
public sealed record MediaDeleteResult(
    bool Succeeded,
    MediaDeleteStatus Status,
    IReadOnlyList<OverlayMediaReference> ReferencingOverlays,
    bool BlobDeleted = false,
    string? FailureReason = null);

/// <summary>
/// Summarizes current media storage usage and effective quota limits for a workspace.
/// </summary>
/// <param name="UsedBytes">Total bytes currently attributed to the workspace.</param>
/// <param name="WorkspaceQuotaBytes">Effective per-workspace media storage limit in bytes.</param>
/// <param name="MaxFileSizeBytes">Effective single-file size limit in bytes.</param>
/// <param name="GlobalUsedBytes">Total media bytes currently stored across all workspaces.</param>
/// <param name="GlobalQuotaBytes">Effective instance-wide media storage limit in bytes.</param>
/// <param name="AssetCount">Total number of media asset records in the workspace.</param>
public sealed record WorkspaceMediaStorageSummary(
    long UsedBytes,
    long WorkspaceQuotaBytes,
    long MaxFileSizeBytes,
    long GlobalUsedBytes,
    long GlobalQuotaBytes,
    int AssetCount);

/// <summary>
/// Manages workspace media VFS assets with streaming validation, atomic quota enforcement, content-addressed deduplication, and overlay reference checks.
/// </summary>
public interface IWorkspaceMediaAssetService
{
    /// <summary>
    /// Lists all media assets stored in <paramref name="workspaceId"/> ordered by VFS path.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A read-only list of <see cref="WorkspaceMediaAsset"/> records.</returns>
    ValueTask<IReadOnlyList<WorkspaceMediaAsset>> ListAsync(
        Guid workspaceId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Retrieves a single media asset by identifier within <paramref name="workspaceId"/>.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="assetId">The media asset identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The matching <see cref="WorkspaceMediaAsset"/> when found; otherwise <see langword="null"/>.</returns>
    ValueTask<WorkspaceMediaAsset?> GetByIdAsync(
        Guid workspaceId,
        Guid assetId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Retrieves a single media asset by VFS path within <paramref name="workspaceId"/>.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="vfsPath">The VFS path to normalize and resolve.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The matching <see cref="WorkspaceMediaAsset"/> when found; otherwise <see langword="null"/>.</returns>
    ValueTask<WorkspaceMediaAsset?> GetByPathAsync(
        Guid workspaceId,
        string vfsPath,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Returns current storage usage and effective quota limits for <paramref name="workspaceId"/>.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="WorkspaceMediaStorageSummary"/> snapshot.</returns>
    ValueTask<WorkspaceMediaStorageSummary> GetStorageSummaryAsync(
        Guid workspaceId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Validates, hashes, enforces quotas atomically, and persists a new workspace media asset.
    /// </summary>
    /// <param name="request">The upload request.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="MediaUploadResult"/> describing the outcome.</returns>
    ValueTask<MediaUploadResult> UploadAsync(
        MediaUploadRequest request,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Deletes a workspace media asset, checking overlay references unless <paramref name="force"/> is <see langword="true"/>, and deletes the physical blob when unreferenced.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="assetId">The media asset identifier.</param>
    /// <param name="force">Whether to delete even when overlays reference the asset.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="MediaDeleteResult"/> describing the outcome.</returns>
    ValueTask<MediaDeleteResult> DeleteAsync(
        Guid workspaceId,
        Guid assetId,
        bool force = false,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// Default fallback <see cref="IOverlayMediaReferenceTracker"/> returning an empty list until overlay entity tracking is registered.
/// </summary>
internal sealed class NullOverlayMediaReferenceTracker : IOverlayMediaReferenceTracker
{
    /// <inheritdoc />
    public ValueTask<IReadOnlyList<OverlayMediaReference>> GetReferencingOverlaysAsync(
        Guid workspaceId,
        Guid mediaAssetId,
        CancellationToken cancellationToken = default)
        => ValueTask.FromResult<IReadOnlyList<OverlayMediaReference>>([]);
}
