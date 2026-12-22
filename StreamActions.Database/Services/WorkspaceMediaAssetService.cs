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

using Microsoft.EntityFrameworkCore;
using StreamActions.Core.Entities.Configuration;
using StreamActions.Core.Entities.Features;
using StreamActions.Core.Entities.Permissions;
using StreamActions.Core.Overlays;
using StreamActions.Core.Permissions;
using StreamActions.Core.Workspaces;
using System.Collections.Concurrent;
using System.Security.Cryptography;

namespace StreamActions.Database.Services;

/// <summary>
/// EF Core and <see cref="IMediaBlobStore"/>-backed implementation of <see cref="IWorkspaceMediaAssetService"/>.
/// </summary>
public sealed class WorkspaceMediaAssetService : IWorkspaceMediaAssetService, IDisposable
{
    /// <summary>
    /// Maximum prefix byte count buffered in memory for magic-byte format sniffing.
    /// </summary>
    private const int _headerInspectLimitBytes = 64 * 1024;

    /// <summary>
    /// Pooled EF Core context factory.
    /// </summary>
    private readonly IDbContextFactory<StreamActionsDbContext> _contextFactory;

    /// <summary>
    /// Content-addressed blob store.
    /// </summary>
    private readonly IMediaBlobStore _blobStore;

    /// <summary>
    /// Permission store used to resolve Tier 1 workspace media quotas.
    /// </summary>
    private readonly IPermissionStore _permissionStore;

    /// <summary>
    /// Instance settings service used to resolve global media storage ceilings.
    /// </summary>
    private readonly IInstanceSettingsService _instanceSettingsService;

    /// <summary>
    /// Overlay reference tracker checked prior to asset deletion.
    /// </summary>
    private readonly IOverlayMediaReferenceTracker _referenceTracker;

    /// <summary>
    /// Time provider for creation timestamps.
    /// </summary>
    private readonly TimeProvider _timeProvider;

    /// <summary>
    /// Per-workspace synchronization gates ensuring atomic quota checks and deduplication.
    /// </summary>
    private readonly ConcurrentDictionary<Guid, SemaphoreSlim> _workspaceGates = new();

    /// <summary>
    /// Instance-wide gate serializing global media quota accounting across workspaces.
    /// </summary>
    private readonly SemaphoreSlim _globalQuotaGate = new(1, 1);

    /// <summary>
    /// Initializes a new instance of the <see cref="WorkspaceMediaAssetService"/> class.
    /// </summary>
    /// <param name="contextFactory">The EF Core context factory.</param>
    /// <param name="blobStore">The content-addressed media blob store.</param>
    /// <param name="permissionStore">The permission store used to resolve Tier 1 resource quotas.</param>
    /// <param name="instanceSettingsService">The instance settings service.</param>
    /// <param name="referenceTracker">The overlay media reference tracker.</param>
    /// <param name="timeProvider">The time provider.</param>
    public WorkspaceMediaAssetService(
        IDbContextFactory<StreamActionsDbContext> contextFactory,
        IMediaBlobStore blobStore,
        IPermissionStore permissionStore,
        IInstanceSettingsService instanceSettingsService,
        IOverlayMediaReferenceTracker referenceTracker,
        TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(contextFactory);
        ArgumentNullException.ThrowIfNull(blobStore);
        ArgumentNullException.ThrowIfNull(permissionStore);
        ArgumentNullException.ThrowIfNull(instanceSettingsService);
        ArgumentNullException.ThrowIfNull(referenceTracker);
        ArgumentNullException.ThrowIfNull(timeProvider);

        this._contextFactory = contextFactory;
        this._blobStore = blobStore;
        this._permissionStore = permissionStore;
        this._instanceSettingsService = instanceSettingsService;
        this._referenceTracker = referenceTracker;
        this._timeProvider = timeProvider;
    }

    /// <inheritdoc />
    public async ValueTask<IReadOnlyList<WorkspaceMediaAsset>> ListAsync(
        Guid workspaceId,
        CancellationToken cancellationToken = default)
    {
        StreamActionsDbContext db = await this._contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            return await db.WorkspaceMediaAssets
                .Where(x => x.WorkspaceId == workspaceId)
                .OrderBy(static x => x.VfsPath)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public async ValueTask<WorkspaceMediaAsset?> GetByIdAsync(
        Guid workspaceId,
        Guid assetId,
        CancellationToken cancellationToken = default)
    {
        StreamActionsDbContext db = await this._contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            return await db.WorkspaceMediaAssets
                .FirstOrDefaultAsync(x => x.WorkspaceId == workspaceId && x.Id == assetId, cancellationToken)
                .ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public async ValueTask<WorkspaceMediaAsset?> GetByPathAsync(
        Guid workspaceId,
        string vfsPath,
        CancellationToken cancellationToken = default)
    {
        MediaVfsPathValidationResult pathResult = MediaVfsPathNormalizer.ValidateAndNormalize(vfsPath);
        if (!pathResult.IsValid)
        {
            return null;
        }

        StreamActionsDbContext db = await this._contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            return await db.WorkspaceMediaAssets
                .FirstOrDefaultAsync(x => x.WorkspaceId == workspaceId && x.VfsPath == pathResult.NormalizedPath, cancellationToken)
                .ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public async ValueTask<WorkspaceMediaStorageSummary> GetStorageSummaryAsync(
        Guid workspaceId,
        CancellationToken cancellationToken = default)
    {
        WorkspaceResourceQuotas quotas = await this.ResolveWorkspaceQuotasAsync(workspaceId, cancellationToken).ConfigureAwait(false);
        long globalQuotaBytes = await this.ResolveGlobalMediaQuotaBytesAsync(cancellationToken).ConfigureAwait(false);

        StreamActionsDbContext db = await this._contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            List<AssetStorageRow> rows = await db.WorkspaceMediaAssets
                .Select(static x => new AssetStorageRow(x.WorkspaceId, x.Sha256, x.SizeBytes))
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);

            long workspaceUsedBytes = ComputePhysicalUsedBytes(rows.Where(x => x.WorkspaceId == workspaceId));
            long globalUsedBytes = ComputePhysicalUsedBytes(rows);
            int workspaceAssetCount = rows.Count(x => x.WorkspaceId == workspaceId);

            return new WorkspaceMediaStorageSummary(
                UsedBytes: workspaceUsedBytes,
                WorkspaceQuotaBytes: quotas.EffectiveMaxWorkspaceMediaStorageBytes,
                MaxFileSizeBytes: quotas.EffectiveMaxMediaFileSizeBytes,
                GlobalUsedBytes: globalUsedBytes,
                GlobalQuotaBytes: globalQuotaBytes,
                AssetCount: workspaceAssetCount);
        }
    }

    /// <inheritdoc />
    public async ValueTask<MediaUploadResult> UploadAsync(
        MediaUploadRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(request.Content);

        if (request.WorkspaceId == Guid.Empty)
        {
            return new MediaUploadResult(false, MediaUploadStatus.InvalidPath, FailureReason: "Workspace identifier cannot be empty.");
        }

        MediaVfsPathValidationResult pathResult = MediaVfsPathNormalizer.ValidateAndNormalize(request.VfsPath);
        if (!pathResult.IsValid)
        {
            return new MediaUploadResult(false, MediaUploadStatus.InvalidPath, FailureReason: pathResult.ErrorReason);
        }

        WorkspaceResourceQuotas quotas = await this.ResolveWorkspaceQuotasAsync(request.WorkspaceId, cancellationToken).ConfigureAwait(false);
        long maxFileSizeBytes = quotas.EffectiveMaxMediaFileSizeBytes;

        if (request.DeclaredLengthBytes.HasValue && request.DeclaredLengthBytes.Value > maxFileSizeBytes)
        {
            return new MediaUploadResult(
                false,
                MediaUploadStatus.FileTooLarge,
                FailureReason: $"File size ({request.DeclaredLengthBytes.Value} bytes) exceeds the per-file limit ({maxFileSizeBytes} bytes).");
        }

        string tempFilePath = Path.Combine(Path.GetTempPath(), $"sa-media-upload-{Guid.NewGuid():N}.tmp");
        try
        {
            byte[] headerBuffer = new byte[_headerInspectLimitBytes];
            int headerLength = 0;
            long totalBytes = 0;
            string sha256Hex;

            using (IncrementalHash sha256 = IncrementalHash.CreateHash(HashAlgorithmName.SHA256))
            {
                FileStream tempStream = new(
                    tempFilePath,
                    FileMode.CreateNew,
                    FileAccess.Write,
                    FileShare.None,
                    bufferSize: 64 * 1024,
                    useAsync: true);

                await using (tempStream.ConfigureAwait(false))
                {
                    byte[] readBuffer = new byte[64 * 1024];
                    while (true)
                    {
                        int bytesRead = await request.Content.ReadAsync(readBuffer, cancellationToken).ConfigureAwait(false);
                        if (bytesRead == 0)
                        {
                            break;
                        }

                        totalBytes += bytesRead;
                        if (totalBytes > maxFileSizeBytes)
                        {
                            return new MediaUploadResult(
                                false,
                                MediaUploadStatus.FileTooLarge,
                                FailureReason: $"Uploaded file exceeds the per-file limit of {maxFileSizeBytes} bytes.");
                        }

                        if (headerLength < _headerInspectLimitBytes)
                        {
                            int copyCount = Math.Min(bytesRead, _headerInspectLimitBytes - headerLength);
                            Buffer.BlockCopy(readBuffer, 0, headerBuffer, headerLength, copyCount);
                            headerLength += copyCount;
                        }

                        sha256.AppendData(readBuffer, 0, bytesRead);
                        await tempStream.WriteAsync(readBuffer.AsMemory(0, bytesRead), cancellationToken).ConfigureAwait(false);
                    }

                    await tempStream.FlushAsync(cancellationToken).ConfigureAwait(false);
                }

                if (totalBytes == 0)
                {
                    return new MediaUploadResult(false, MediaUploadStatus.InvalidFormat, FailureReason: "Media payload cannot be empty.");
                }

                sha256Hex = Convert.ToHexStringLower(sha256.GetHashAndReset());
            }

            MediaSniffResult sniffResult = MediaFormatSniffer.Sniff(
                headerBuffer.AsSpan(0, headerLength),
                request.DeclaredMimeType);

            if (!sniffResult.IsValid || string.IsNullOrEmpty(sniffResult.MimeType))
            {
                return new MediaUploadResult(false, MediaUploadStatus.InvalidFormat, FailureReason: sniffResult.FailureReason);
            }

            string displayName = string.IsNullOrWhiteSpace(request.DisplayName)
                ? Path.GetFileName(pathResult.NormalizedPath)
                : request.DisplayName.Trim();
            if (displayName.Length > 256)
            {
                displayName = displayName[..256];
            }

            SemaphoreSlim workspaceGate = this._workspaceGates.GetOrAdd(request.WorkspaceId, static _ => new SemaphoreSlim(1, 1));
            await workspaceGate.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                long globalQuotaBytes = await this.ResolveGlobalMediaQuotaBytesAsync(cancellationToken).ConfigureAwait(false);

                await this._globalQuotaGate.WaitAsync(cancellationToken).ConfigureAwait(false);
                try
                {
                    StreamActionsDbContext db = await this._contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
                    await using (db.ConfigureAwait(false))
                    {
                        bool pathExists = await db.WorkspaceMediaAssets
                            .AnyAsync(x => x.WorkspaceId == request.WorkspaceId && x.VfsPath == pathResult.NormalizedPath, cancellationToken)
                            .ConfigureAwait(false);

                        if (pathExists)
                        {
                            return new MediaUploadResult(
                                false,
                                MediaUploadStatus.DuplicatePath,
                                FailureReason: $"A media asset already exists at '{pathResult.NormalizedPath}'.");
                        }

                        List<AssetStorageRow> rows = await db.WorkspaceMediaAssets
                            .Select(static x => new AssetStorageRow(x.WorkspaceId, x.Sha256, x.SizeBytes))
                            .ToListAsync(cancellationToken)
                            .ConfigureAwait(false);

                        bool blobAlreadyReferencedInWorkspace = rows.Any(x =>
                            x.WorkspaceId == request.WorkspaceId && string.Equals(x.Sha256, sha256Hex, StringComparison.Ordinal));

                        long additionalBytes = blobAlreadyReferencedInWorkspace ? 0L : totalBytes;
                        long workspaceUsedBytes = ComputePhysicalUsedBytes(rows.Where(x => x.WorkspaceId == request.WorkspaceId));
                        if (workspaceUsedBytes + additionalBytes > quotas.EffectiveMaxWorkspaceMediaStorageBytes)
                        {
                            return new MediaUploadResult(
                                false,
                                MediaUploadStatus.WorkspaceQuotaExceeded,
                                FailureReason: $"Workspace media storage quota ({quotas.EffectiveMaxWorkspaceMediaStorageBytes} bytes) would be exceeded.");
                        }

                        long globalUsedBytes = ComputePhysicalUsedBytes(rows);
                        if (globalUsedBytes + additionalBytes > globalQuotaBytes)
                        {
                            return new MediaUploadResult(
                                false,
                                MediaUploadStatus.GlobalQuotaExceeded,
                                FailureReason: $"Global instance media storage ceiling ({globalQuotaBytes} bytes) would be exceeded.");
                        }

                        if (!blobAlreadyReferencedInWorkspace)
                        {
                            FileStream blobReadStream = new(
                                tempFilePath,
                                FileMode.Open,
                                FileAccess.Read,
                                FileShare.Read,
                                bufferSize: 64 * 1024,
                                useAsync: true);
                            await using (blobReadStream.ConfigureAwait(false))
                            {
                                await this._blobStore
                                    .WriteIfMissingAsync(request.WorkspaceId, sha256Hex, blobReadStream, cancellationToken)
                                    .ConfigureAwait(false);
                            }
                        }

                        WorkspaceMediaAsset entity = new()
                        {
                            Id = Guid.CreateVersion7(),
                            WorkspaceId = request.WorkspaceId,
                            VfsPath = pathResult.NormalizedPath,
                            DisplayName = displayName,
                            MimeType = sniffResult.MimeType,
                            SizeBytes = totalBytes,
                            Sha256 = sha256Hex,
                            Width = sniffResult.Width,
                            Height = sniffResult.Height,
                            DurationMs = null,
                            CreatedAtUtc = this._timeProvider.GetUtcNow(),
                        };

                        _ = db.WorkspaceMediaAssets.Add(entity);
                        _ = await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

                        return new MediaUploadResult(
                            Succeeded: true,
                            Status: MediaUploadStatus.Succeeded,
                            Asset: entity,
                            Deduplicated: blobAlreadyReferencedInWorkspace);
                    }
                }
                finally
                {
                    _ = this._globalQuotaGate.Release();
                }
            }
            finally
            {
                _ = workspaceGate.Release();
            }
        }
        finally
        {
            TryDeleteTempFile(tempFilePath);
        }
    }

    /// <inheritdoc />
    public async ValueTask<MediaDeleteResult> DeleteAsync(
        Guid workspaceId,
        Guid assetId,
        bool force = false,
        CancellationToken cancellationToken = default)
    {
        SemaphoreSlim workspaceGate = this._workspaceGates.GetOrAdd(workspaceId, static _ => new SemaphoreSlim(1, 1));
        await workspaceGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            StreamActionsDbContext db = await this._contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
            await using (db.ConfigureAwait(false))
            {
                WorkspaceMediaAsset? asset = await db.WorkspaceMediaAssets
                    .AsTracking()
                    .FirstOrDefaultAsync(x => x.WorkspaceId == workspaceId && x.Id == assetId, cancellationToken)
                    .ConfigureAwait(false);

                if (asset is null)
                {
                    return new MediaDeleteResult(false, MediaDeleteStatus.NotFound, [], FailureReason: "Media asset was not found.");
                }

                IReadOnlyList<OverlayMediaReference> referencingOverlays = await this._referenceTracker
                    .GetReferencingOverlaysAsync(workspaceId, assetId, cancellationToken)
                    .ConfigureAwait(false);

                if (referencingOverlays.Count > 0 && !force)
                {
                    return new MediaDeleteResult(
                        Succeeded: false,
                        Status: MediaDeleteStatus.ReferencedByOverlays,
                        ReferencingOverlays: referencingOverlays,
                        FailureReason: $"Media asset is referenced by {referencingOverlays.Count} overlay(s).");
                }

                string sha256 = asset.Sha256;
                _ = db.WorkspaceMediaAssets.Remove(asset);
                _ = await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

                bool stillReferencedInWorkspace = await db.WorkspaceMediaAssets
                    .AnyAsync(x => x.WorkspaceId == workspaceId && x.Sha256 == sha256, cancellationToken)
                    .ConfigureAwait(false);

                bool blobDeleted = false;
                if (!stillReferencedInWorkspace)
                {
                    blobDeleted = await this._blobStore
                        .DeleteIfUnusedAsync(workspaceId, sha256, cancellationToken)
                        .ConfigureAwait(false);
                }

                return new MediaDeleteResult(
                    Succeeded: true,
                    Status: MediaDeleteStatus.Deleted,
                    ReferencingOverlays: referencingOverlays,
                    BlobDeleted: blobDeleted);
            }
        }
        finally
        {
            _ = workspaceGate.Release();
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        this._globalQuotaGate.Dispose();
        foreach (SemaphoreSlim gate in this._workspaceGates.Values)
        {
            gate.Dispose();
        }

        this._workspaceGates.Clear();
    }

    /// <summary>
    /// Resolves effective Tier 1 resource quotas for <paramref name="workspaceId"/>.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The resolved <see cref="WorkspaceResourceQuotas"/>.</returns>
    private async ValueTask<WorkspaceResourceQuotas> ResolveWorkspaceQuotasAsync(
        Guid workspaceId,
        CancellationToken cancellationToken)
    {
        IReadOnlyList<PermissionGroup> globalGroups = await this._permissionStore
            .GetGlobalGroupsForWorkspaceAsync(workspaceId, cancellationToken)
            .ConfigureAwait(false);

        return WorkspaceResourceQuotas.ResolveEffective(globalGroups.Select(static g => new WorkspaceResourceQuotas(
            g.MaxClearScriptTotalRamBytes,
            g.MaxActionBlocksPerFlow,
            g.MaxActionBlockFlowRuntimeSeconds,
            g.MaxClearScriptBurstRamBytes,
            g.MaxMediaFileSizeBytes,
            g.MaxWorkspaceMediaStorageBytes,
            g.MaxOverlaysPerWorkspace,
            g.MaxComponentsPerOverlay,
            g.MaxQueuedAnnouncementsPerWorkspace)));
    }

    /// <summary>
    /// Resolves the effective global media storage ceiling from <see cref="InstanceSettings"/>.
    /// </summary>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The effective global storage ceiling in bytes.</returns>
    private async ValueTask<long> ResolveGlobalMediaQuotaBytesAsync(CancellationToken cancellationToken)
    {
        InstanceSettings settings = await this._instanceSettingsService.GetAsync(cancellationToken).ConfigureAwait(false);
        return settings.MaxGlobalMediaStorageBytes is > 0
            ? settings.MaxGlobalMediaStorageBytes.Value
            : InstanceSettings.DefaultMaxGlobalMediaStorageBytes;
    }

    /// <summary>
    /// Sums distinct physical blob sizes grouped by <c>(WorkspaceId, Sha256)</c>.
    /// </summary>
    /// <param name="rows">The projected asset rows.</param>
    /// <returns>The total deduplicated byte count.</returns>
    private static long ComputePhysicalUsedBytes(IEnumerable<AssetStorageRow> rows)
    {
        HashSet<(Guid WorkspaceId, string Sha256)> seen = [];
        long total = 0;
        foreach (AssetStorageRow row in rows)
        {
            if (seen.Add((row.WorkspaceId, row.Sha256)))
            {
                total += row.SizeBytes;
            }
        }

        return total;
    }

    /// <summary>
    /// Deletes a temporary upload file on a best-effort basis.
    /// </summary>
    /// <param name="tempFilePath">The temporary file path.</param>
    private static void TryDeleteTempFile(string tempFilePath)
    {
        if (!File.Exists(tempFilePath))
        {
            return;
        }

        try
        {
            File.Delete(tempFilePath);
        }
        catch (IOException)
        {
            // Best-effort temp file cleanup.
        }
    }

    /// <summary>
    /// Lightweight projection used for deduplicated media storage accounting.
    /// </summary>
    /// <param name="WorkspaceId">The owning workspace identifier.</param>
    /// <param name="Sha256">The content-addressed SHA-256 hex digest.</param>
    /// <param name="SizeBytes">The asset size in bytes.</param>
    private readonly record struct AssetStorageRow(Guid WorkspaceId, string Sha256, long SizeBytes);
}
