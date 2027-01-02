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
using StreamActions.Core.Entities.Features;
using StreamActions.Core.Entities.Permissions;
using StreamActions.Core.Migration.Readers;
using StreamActions.Core.Overlays;
using StreamActions.Core.Workspaces;
using System.Diagnostics.CodeAnalysis;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace StreamActions.Database.Services;

public sealed partial class WorkspacePortableArchiveService
{
    /// <summary>
    /// Maximum decompressed bytes permitted for a single manifest JSON entry (64 MiB).
    /// </summary>
    public const long MaxManifestDecompressedBytes = 64L * 1024L * 1024L;

    /// <summary>
    /// Maximum permitted decompressed-to-compressed ratio once an entry exceeds <see cref="CompressionRatioFloorBytes"/>.
    /// </summary>
    public const double MaxCompressionRatio = 100.0d;

    /// <summary>
    /// Minimum decompressed size threshold before enforcing <see cref="MaxCompressionRatio"/> (1 MiB).
    /// </summary>
    public const long CompressionRatioFloorBytes = 1L * 1024L * 1024L;

    /// <summary>
    /// Maximum total ZIP entries permitted in a single-workspace <c>.sabackup</c> container.
    /// </summary>
    public const int MaxWorkspaceZipEntries = 4096;

    /// <summary>
    /// Maximum total ZIP entries permitted in a global instance (and bundled workspaces) <c>.sabackup</c> container.
    /// </summary>
    public const int MaxGlobalZipEntries = 16384;

    /// <summary>
    /// Canonical ZIP entry path for a single-workspace manifest.
    /// </summary>
    public const string WorkspaceManifestEntryName = "manifest.json";

    /// <summary>
    /// Canonical ZIP entry path for a global instance manifest.
    /// </summary>
    public const string GlobalManifestEntryName = "global-manifest.json";

    /// <summary>
    /// POSIX file-type bitmask in the upper 16 bits of ZIP external attributes.
    /// </summary>
    private const uint _posixFileTypeMask = 0xF000;

    /// <summary>
    /// POSIX symbolic link file-type indicator.
    /// </summary>
    private const uint _posixSymlinkType = 0xA000;

    /// <summary>
    /// Validates that <paramref name="source"/> starts with the PK ZIP local header/archive signature (<c>0x50 0x4B</c>)
    /// and returns a seekable stream positioned at byte 0 (creating a temp file only if <paramref name="source"/> is non-seekable).
    /// </summary>
    /// <param name="source">The incoming archive stream.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A seekable stream lease paired with an optional temp file path to delete on disposal.</returns>
    private static async ValueTask<SeekableStreamLease> EnsureSeekableZipStreamAsync(
        Stream source,
        CancellationToken cancellationToken)
    {
        if (source.CanSeek)
        {
            long origin = source.Position;
            if (source.Length - origin < 2)
            {
                throw new InvalidDataException("The .sabackup archive is not a valid ZIP container.");
            }

            byte[] signature = new byte[2];
            int read = await source.ReadAsync(signature, cancellationToken).ConfigureAwait(false);
            source.Position = origin;
            return read < 2 || signature[0] != 0x50 || signature[1] != 0x4B
                ? throw new InvalidDataException("The .sabackup archive must be a valid ZIP container (PK signature missing).")
                : new SeekableStreamLease(source, ownsStream: false, tempFilePath: null);
        }

        string tempPath = Path.Combine(Path.GetTempPath(), $"sa-import-{Guid.NewGuid():N}.zip.tmp");
        try
        {
            FileStream tempWrite = new(
                tempPath,
                FileMode.CreateNew,
                FileAccess.Write,
                FileShare.None,
                bufferSize: 64 * 1024,
                useAsync: true);

            await using (tempWrite.ConfigureAwait(false))
            {
                byte[] header = new byte[2];
                int read = await source.ReadAsync(header, cancellationToken).ConfigureAwait(false);
                if (read < 2 || header[0] != 0x50 || header[1] != 0x4B)
                {
                    throw new InvalidDataException("The .sabackup archive must be a valid ZIP container (PK signature missing).");
                }

                await tempWrite.WriteAsync(header, cancellationToken).ConfigureAwait(false);
                await source.CopyToAsync(tempWrite, 64 * 1024, cancellationToken).ConfigureAwait(false);
                await tempWrite.FlushAsync(cancellationToken).ConfigureAwait(false);
            }

            return new SeekableStreamLease(tempPath);
        }
        catch
        {
            TryDeleteTempFile(tempPath);
            throw;
        }
    }

    /// <summary>
    /// Validates ZIP entry count, traversal safety, symlink absence, uniqueness, and declared compression ratio.
    /// </summary>
    /// <param name="zip">The opened read-mode ZIP archive.</param>
    /// <param name="maxEntries">Maximum permitted entry count.</param>
    /// <returns>A case-sensitive lookup map from validated entry full name to <see cref="ZipArchiveEntry"/>.</returns>
    private static Dictionary<string, ZipArchiveEntry> ValidateAndIndexZipEntries(ZipArchive zip, int maxEntries)
    {
        if (zip.Entries.Count > maxEntries)
        {
            throw new InvalidDataException($"Archive contains {zip.Entries.Count} entries, exceeding the maximum allowed limit of {maxEntries}.");
        }

        Dictionary<string, ZipArchiveEntry> index = new(StringComparer.Ordinal);
        foreach (ZipArchiveEntry entry in zip.Entries)
        {
            string fullName = entry.FullName;
            if (string.IsNullOrEmpty(fullName)
                || fullName.StartsWith('/')
                || fullName.StartsWith('\\')
                || fullName.Contains('\\', StringComparison.Ordinal)
                || fullName.Contains(':', StringComparison.Ordinal)
                || fullName.Contains('\0', StringComparison.Ordinal))
            {
                throw new InvalidDataException($"Archive contains an unsafe entry path '{fullName}'.");
            }

            if (fullName.EndsWith('/'))
            {
                continue;
            }

            string[] segments = fullName.Split('/');
            foreach (string segment in segments)
            {
                if (string.IsNullOrEmpty(segment)
                    || string.Equals(segment, ".", StringComparison.Ordinal)
                    || string.Equals(segment, "..", StringComparison.Ordinal))
                {
                    throw new InvalidDataException($"Archive entry '{fullName}' contains path traversal or empty segments.");
                }
            }

            uint posixMode = ((uint)entry.ExternalAttributes) >> 16;
            if ((posixMode & _posixFileTypeMask) == _posixSymlinkType)
            {
                throw new InvalidDataException($"Archive entry '{fullName}' is a symbolic link, which is not permitted.");
            }

            ValidateCompressionRatio(entry.FullName, entry.Length, entry.CompressedLength);

            if (!index.TryAdd(fullName, entry))
            {
                throw new InvalidDataException($"Archive contains duplicate entry '{fullName}'.");
            }
        }

        return index;
    }

    /// <summary>
    /// Deserializes a JSON manifest entry using <see cref="BoundedDecompressionStream"/> and live compression-ratio checks.
    /// </summary>
    /// <typeparam name="T">Target manifest DTO type.</typeparam>
    /// <param name="entry">The ZIP entry containing JSON.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The deserialized manifest object.</returns>
    private static async ValueTask<T> ReadManifestEntryAsync<T>(
        ZipArchiveEntry entry,
        CancellationToken cancellationToken)
    {
        Stream rawStream = await entry.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using (rawStream.ConfigureAwait(false))
        {
            BoundedDecompressionStream bounded = new(rawStream, MaxManifestDecompressedBytes, leaveOpen: true);
            await using (bounded.ConfigureAwait(false))
            {
                using MemoryStream buffer = new();
                byte[] chunk = new byte[64 * 1024];
                while (true)
                {
                    int bytesRead = await bounded.ReadAsync(chunk, cancellationToken).ConfigureAwait(false);
                    if (bytesRead == 0)
                    {
                        break;
                    }

                    ValidateCompressionRatio(entry.FullName, bounded.TotalBytesRead, entry.CompressedLength);
                    await buffer.WriteAsync(chunk.AsMemory(0, bytesRead), cancellationToken).ConfigureAwait(false);
                }

                buffer.Position = 0;
                return await JsonSerializer.DeserializeAsync<T>(buffer, _serializerOptions, cancellationToken).ConfigureAwait(false)
                    ?? throw new InvalidDataException($"Archive manifest '{entry.FullName}' could not be deserialized.");
            }
        }
    }

    /// <summary>
    /// Enforces the 100:1 compression-ratio ceiling once decompressed size exceeds 1 MiB.
    /// </summary>
    /// <param name="entryName">The ZIP entry name for error messages.</param>
    /// <param name="decompressedBytes">Observed or declared uncompressed bytes.</param>
    /// <param name="compressedBytes">Declared compressed byte size in the ZIP central directory.</param>
    private static void ValidateCompressionRatio(string entryName, long decompressedBytes, long compressedBytes)
    {
        if (decompressedBytes <= CompressionRatioFloorBytes)
        {
            return;
        }

        if (compressedBytes <= 0 || ((double)decompressedBytes / compressedBytes) > MaxCompressionRatio)
        {
            throw new InvalidDataException(
                $"Archive entry '{entryName}' exceeded the maximum compression ratio of {MaxCompressionRatio:F0}:1.");
        }
    }

    /// <summary>
    /// Writes a JSON manifest entry into <paramref name="zip"/> using optimal compression.
    /// </summary>
    /// <typeparam name="T">Manifest type.</typeparam>
    /// <param name="zip">The target write-mode ZIP archive.</param>
    /// <param name="entryName">The entry path inside the archive.</param>
    /// <param name="payload">The manifest object to serialize.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous write operation.</returns>
    private static async ValueTask WriteJsonEntryAsync<T>(
        ZipArchive zip,
        string entryName,
        T payload,
        CancellationToken cancellationToken)
    {
        ZipArchiveEntry entry = zip.CreateEntry(entryName, CompressionLevel.Optimal);
        Stream entryStream = await entry.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using (entryStream.ConfigureAwait(false))
        {
            await JsonSerializer.SerializeAsync(entryStream, payload, _serializerOptions, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Streams distinct content-addressed media asset blobs directly from <see cref="IMediaBlobStore"/> into the ZIP archive without Base64 encoding.
    /// </summary>
    /// <param name="zip">The target write-mode ZIP archive.</param>
    /// <param name="workspaceId">The source workspace identifier.</param>
    /// <param name="mediaAssets">Media asset metadata records belonging to the workspace.</param>
    /// <param name="blobPrefix">Entry path prefix (for example, <c>blobs</c> or <c>workspaces/{id:N}/blobs</c>).</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the streaming copy operation.</returns>
    private async ValueTask WriteMediaBlobsToZipAsync(
        ZipArchive zip,
        Guid workspaceId,
        IReadOnlyList<PortableMediaAssetDto> mediaAssets,
        string blobPrefix,
        CancellationToken cancellationToken)
    {
        if (this._mediaBlobStore is null || mediaAssets.Count == 0)
        {
            return;
        }

        foreach (string sha256 in mediaAssets.Select(static a => NormalizeLower(a.Sha256)).Where(static s => !string.IsNullOrEmpty(s)).Distinct(StringComparer.Ordinal))
        {
            Stream? blobStream = await this._mediaBlobStore.OpenReadAsync(workspaceId, sha256, cancellationToken).ConfigureAwait(false);
            if (blobStream is null)
            {
                continue;
            }

            await using (blobStream.ConfigureAwait(false))
            {
                ZipArchiveEntry entry = zip.CreateEntry($"{blobPrefix}/{sha256}", CompressionLevel.NoCompression);
                Stream entryStream = await entry.OpenAsync(cancellationToken).ConfigureAwait(false);
                await using (entryStream.ConfigureAwait(false))
                {
                    await blobStream.CopyToAsync(entryStream, 64 * 1024, cancellationToken).ConfigureAwait(false);
                }
            }
        }
    }

    /// <summary>
    /// Imports portable media asset metadata and optional streamed ZIP blob entries with SHA-256 verification,
    /// magic-byte sniffing, and per-file, workspace, and global quota enforcement.
    /// </summary>
    /// <param name="dbContext">The active database context.</param>
    /// <param name="workspaceId">The target workspace identifier.</param>
    /// <param name="archive">The source workspace archive manifest.</param>
    /// <param name="conflictMode">Conflict handling policy for matching VFS paths.</param>
    /// <param name="zipEntries">Optional indexed ZIP entries containing raw blobs.</param>
    /// <param name="blobPrefix">Entry path prefix for media blobs inside <paramref name="zipEntries"/>.</param>
    /// <param name="counts">Import count tracker.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A mapping from source asset IDs to target persisted asset IDs, plus count of restored blobs.</returns>
    private async ValueTask<(Dictionary<Guid, Guid> AssetIdMap, int RestoredBlobCount)> ImportMediaAssetsAsync(
        StreamActionsDbContext dbContext,
        Guid workspaceId,
        WorkspacePortableArchive archive,
        WorkspaceArchiveConflictMode conflictMode,
        IReadOnlyDictionary<string, ZipArchiveEntry>? zipEntries,
        string blobPrefix,
        ImportCountTracker counts,
        CancellationToken cancellationToken)
    {
        WorkspaceResourceQuotas quotas = WorkspaceResourceQuotas.DefaultBaseline;
        if (this._permissionStore is not null)
        {
            IReadOnlyList<PermissionGroup> globalGroups = await this._permissionStore
                .GetGlobalGroupsForWorkspaceAsync(workspaceId, cancellationToken)
                .ConfigureAwait(false);
            quotas = WorkspaceResourceQuotas.ResolveEffective(globalGroups.Select(static g => new WorkspaceResourceQuotas(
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

        long globalQuotaBytes = StreamActions.Core.Entities.Configuration.InstanceSettings.DefaultMaxGlobalMediaStorageBytes;
        StreamActions.Core.Entities.Configuration.InstanceSettings? dbSettings = await dbContext.InstanceSettings
            .OrderBy(static x => x.Id)
            .FirstOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);
        if (dbSettings?.MaxGlobalMediaStorageBytes is > 0)
        {
            globalQuotaBytes = dbSettings.MaxGlobalMediaStorageBytes.Value;
        }
        else if (dbContext.Database.CurrentTransaction is null && this._instanceSettingsService is not null)
        {
            StreamActions.Core.Entities.Configuration.InstanceSettings settings = await this._instanceSettingsService.GetAsync(cancellationToken).ConfigureAwait(false);
            if (settings.MaxGlobalMediaStorageBytes is > 0)
            {
                globalQuotaBytes = settings.MaxGlobalMediaStorageBytes.Value;
            }
        }

        List<WorkspaceMediaAsset> allExistingAssets = await dbContext.WorkspaceMediaAssets
            .AsTracking()
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        Dictionary<string, WorkspaceMediaAsset> existingByPath = allExistingAssets
            .Where(x => x.WorkspaceId == workspaceId)
            .ToDictionary(static x => x.VfsPath, StringComparer.Ordinal);
        HashSet<string> existingWorkspaceShas = new(
            allExistingAssets.Where(x => x.WorkspaceId == workspaceId).Select(static x => x.Sha256),
            StringComparer.Ordinal);

        long workspaceUsedBytes = allExistingAssets
            .Where(x => x.WorkspaceId == workspaceId)
            .DistinctBy(static x => x.Sha256, StringComparer.Ordinal)
            .Sum(static x => x.SizeBytes);

        long globalUsedBytes = allExistingAssets
            .DistinctBy(static x => (x.WorkspaceId, x.Sha256))
            .Sum(static x => x.SizeBytes);

        Dictionary<Guid, Guid> mediaAssetIdMap = [];
        int restoredBlobCount = 0;

        foreach (PortableMediaAssetDto dto in archive.MediaAssets)
        {
            MediaVfsPathValidationResult pathResult = MediaVfsPathNormalizer.ValidateAndNormalize(dto.VfsPath);
            if (!pathResult.IsValid)
            {
                throw new InvalidDataException($"Archive contains an invalid media VFS path '{dto.VfsPath}': {pathResult.ErrorReason}");
            }

            if (existingByPath.TryGetValue(pathResult.NormalizedPath, out WorkspaceMediaAsset? existingAsset))
            {
                if (dto.OriginalAssetId != Guid.Empty)
                {
                    mediaAssetIdMap[dto.OriginalAssetId] = existingAsset.Id;
                }

                if (conflictMode == WorkspaceArchiveConflictMode.SkipExisting)
                {
                    counts.Skipped("mediaAssets");
                    continue;
                }
            }

            string normalizedSha = NormalizeLower(dto.Sha256);
            long? verifiedBlobLength = null;
            string blobEntryKey = $"{blobPrefix}/{normalizedSha}";

            if (zipEntries is not null && zipEntries.TryGetValue(blobEntryKey, out ZipArchiveEntry? blobEntry))
            {
                long maxFileBytes = quotas.EffectiveMaxMediaFileSizeBytes;
                string tempBlobPath = Path.Combine(Path.GetTempPath(), $"sa-blob-{Guid.NewGuid():N}.tmp");
                try
                {
                    byte[] headerBuffer = new byte[64 * 1024];
                    int headerRead = 0;
                    long totalBytes = 0;
                    string computedSha;
                    IncrementalHash sha256Hasher = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                    try
                    {
                        Stream entryStream = await blobEntry.OpenAsync(cancellationToken).ConfigureAwait(false);
                        await using (entryStream.ConfigureAwait(false))
                        {
                            BoundedDecompressionStream bounded = new(entryStream, maxFileBytes, leaveOpen: true);
                            await using (bounded.ConfigureAwait(false))
                            {
                                FileStream tempWrite = new(
                                    tempBlobPath,
                                    FileMode.CreateNew,
                                    FileAccess.Write,
                                    FileShare.None,
                                    bufferSize: 64 * 1024,
                                    useAsync: true);

                                await using (tempWrite.ConfigureAwait(false))
                                {
                                    byte[] chunk = new byte[64 * 1024];
                                    while (true)
                                    {
                                        int bytesRead;
                                        try
                                        {
                                            bytesRead = await bounded.ReadAsync(chunk, cancellationToken).ConfigureAwait(false);
                                        }
                                        catch (InvalidDataException ex)
                                        {
                                            throw new InvalidOperationException(
                                                $"Imported media asset '{pathResult.NormalizedPath}' exceeds MaxMediaFileSizeBytes ({maxFileBytes}).",
                                                ex);
                                        }

                                        if (bytesRead == 0)
                                        {
                                            break;
                                        }

                                        totalBytes += bytesRead;
                                        ValidateCompressionRatio(blobEntry.FullName, totalBytes, blobEntry.CompressedLength);
                                        sha256Hasher.AppendData(chunk, 0, bytesRead);

                                        if (headerRead < headerBuffer.Length)
                                        {
                                            int copyCount = Math.Min(headerBuffer.Length - headerRead, bytesRead);
                                            Buffer.BlockCopy(chunk, 0, headerBuffer, headerRead, copyCount);
                                            headerRead += copyCount;
                                        }

                                        await tempWrite.WriteAsync(chunk.AsMemory(0, bytesRead), cancellationToken).ConfigureAwait(false);
                                    }

                                    await tempWrite.FlushAsync(cancellationToken).ConfigureAwait(false);
                                }
                            }
                        }

                        computedSha = Convert.ToHexStringLower(sha256Hasher.GetHashAndReset());
                    }
                    finally
                    {
                        sha256Hasher.Dispose();
                    }
                    if (!string.Equals(computedSha, normalizedSha, StringComparison.Ordinal))
                    {
                        throw new InvalidDataException(
                            $"Media blob SHA-256 verification failed for '{pathResult.NormalizedPath}'. Expected '{normalizedSha}' but computed '{computedSha}'.");
                    }

                    MediaSniffResult sniff = MediaFormatSniffer.Sniff(headerBuffer.AsSpan(0, headerRead), dto.MimeType);
                    if (!sniff.IsValid || string.IsNullOrEmpty(sniff.MimeType))
                    {
                        throw new InvalidDataException($"Media blob '{pathResult.NormalizedPath}' failed format validation: {sniff.FailureReason}");
                    }

                    bool isNewWorkspaceBlob = !existingWorkspaceShas.Contains(normalizedSha);
                    long deltaBytes = isNewWorkspaceBlob ? totalBytes : 0L;
                    if (workspaceUsedBytes + deltaBytes > quotas.EffectiveMaxWorkspaceMediaStorageBytes)
                    {
                        throw new InvalidOperationException(
                            $"Importing media asset '{pathResult.NormalizedPath}' would exceed MaxWorkspaceMediaStorageBytes ({quotas.EffectiveMaxWorkspaceMediaStorageBytes}).");
                    }

                    if (globalUsedBytes + deltaBytes > globalQuotaBytes)
                    {
                        throw new InvalidOperationException(
                            $"Importing media asset '{pathResult.NormalizedPath}' would exceed MaxGlobalMediaStorageBytes ({globalQuotaBytes}).");
                    }

                    if (this._mediaBlobStore is not null)
                    {
                        FileStream readBack = new(
                            tempBlobPath,
                            FileMode.Open,
                            FileAccess.Read,
                            FileShare.Read,
                            bufferSize: 64 * 1024,
                            useAsync: true);
                        await using (readBack.ConfigureAwait(false))
                        {
                            await this._mediaBlobStore
                                .WriteIfMissingAsync(workspaceId, normalizedSha, readBack, cancellationToken)
                                .ConfigureAwait(false);
                        }

                        restoredBlobCount++;
                    }

                    if (isNewWorkspaceBlob)
                    {
                        _ = existingWorkspaceShas.Add(normalizedSha);
                        workspaceUsedBytes += deltaBytes;
                        globalUsedBytes += deltaBytes;
                    }

                    verifiedBlobLength = totalBytes;
                }
                finally
                {
                    TryDeleteTempFile(tempBlobPath);
                }
            }

            long persistedSizeBytes = verifiedBlobLength ?? dto.SizeBytes;
            string persistedMimeType = string.IsNullOrWhiteSpace(dto.MimeType) ? "application/octet-stream" : dto.MimeType.Trim();
            string persistedDisplayName = string.IsNullOrWhiteSpace(dto.DisplayName)
                ? Path.GetFileName(pathResult.NormalizedPath)
                : dto.DisplayName.Trim();

            if (existingAsset is not null)
            {
                existingAsset.DisplayName = persistedDisplayName;
                existingAsset.MimeType = persistedMimeType;
                existingAsset.SizeBytes = persistedSizeBytes;
                existingAsset.Sha256 = normalizedSha;
                existingAsset.Width = dto.Width;
                existingAsset.Height = dto.Height;
                existingAsset.DurationMs = dto.DurationMs;
                counts.Updated("mediaAssets");
                continue;
            }

            Guid newAssetId = Guid.CreateVersion7();
            WorkspaceMediaAsset created = new()
            {
                Id = newAssetId,
                WorkspaceId = workspaceId,
                VfsPath = pathResult.NormalizedPath,
                DisplayName = persistedDisplayName,
                MimeType = persistedMimeType,
                SizeBytes = persistedSizeBytes,
                Sha256 = normalizedSha,
                Width = dto.Width,
                Height = dto.Height,
                DurationMs = dto.DurationMs,
                CreatedAtUtc = dto.CreatedAtUtc == default ? this._timeProvider.GetUtcNow() : dto.CreatedAtUtc,
            };

            existingByPath[pathResult.NormalizedPath] = created;
            if (dto.OriginalAssetId != Guid.Empty)
            {
                mediaAssetIdMap[dto.OriginalAssetId] = newAssetId;
            }

            _ = dbContext.WorkspaceMediaAssets.Add(created);
            counts.Imported("mediaAssets");
        }

        return (mediaAssetIdMap, restoredBlobCount);
    }

    /// <summary>
    /// Recursively remaps any <see cref="Guid"/> strings inside <paramref name="json"/> that match keys in <paramref name="idMap"/>.
    /// </summary>
    /// <param name="json">The JSON payload string to inspect.</param>
    /// <param name="idMap">Mapping from old identifiers to newly persisted identifiers.</param>
    /// <returns>The updated JSON string, or the original string if unchanged or unparseable.</returns>
    private static string RemapGuidsInJson(string json, Dictionary<Guid, Guid> idMap)
    {
        if (string.IsNullOrWhiteSpace(json) || idMap.Count == 0)
        {
            return json;
        }

        JsonNode? root;
        try
        {
            root = JsonNode.Parse(json);
        }
        catch (JsonException)
        {
            return json;
        }

        if (root is null)
        {
            return json;
        }

        JsonNode remapped = RemapJsonNode(root, Guid.Empty, Guid.Empty, idMap);
        return remapped.ToJsonString();
    }

    /// <summary>
    /// Remaps Media VFS asset GUIDs across component configs, variations, and scoped CSS inside an overlay definition document.
    /// </summary>
    /// <param name="definitionJson">The source serialized <see cref="OverlayDefinitionDocument"/>.</param>
    /// <param name="sourceWorkspaceId">The exported source workspace identifier.</param>
    /// <param name="targetWorkspaceId">The target workspace identifier.</param>
    /// <param name="mediaAssetIdMap">Mapping from old asset GUIDs to new asset GUIDs.</param>
    /// <returns>The remapped definition JSON string.</returns>
    private static string RemapOverlayDefinitionJson(
        string? definitionJson,
        Guid sourceWorkspaceId,
        Guid targetWorkspaceId,
        Dictionary<Guid, Guid> mediaAssetIdMap)
    {
        if (string.IsNullOrWhiteSpace(definitionJson))
        {
            return "{}";
        }

        if (mediaAssetIdMap.Count == 0 && (sourceWorkspaceId == Guid.Empty || sourceWorkspaceId == targetWorkspaceId))
        {
            return definitionJson;
        }

        OverlayDefinitionDocument doc;
        try
        {
            doc = OverlayJson.DeserializeDefinition(definitionJson);
        }
        catch (JsonException)
        {
            return definitionJson;
        }

        List<OverlayComponentDefinition> remappedComponents = new(doc.Components.Count);
        foreach (OverlayComponentDefinition comp in doc.Components)
        {
            List<OverlayVariationRule> remappedVariations = new(comp.Variations.Count);
            foreach (OverlayVariationRule variation in comp.Variations)
            {
                Guid? mediaId = variation.MediaAssetId.HasValue
                    && mediaAssetIdMap.TryGetValue(variation.MediaAssetId.Value, out Guid mappedMedia)
                        ? mappedMedia
                        : variation.MediaAssetId;

                Guid? audioId = variation.AudioAssetId.HasValue
                    && mediaAssetIdMap.TryGetValue(variation.AudioAssetId.Value, out Guid mappedAudio)
                        ? mappedAudio
                        : variation.AudioAssetId;

                remappedVariations.Add(variation with
                {
                    MediaAssetId = mediaId,
                    AudioAssetId = audioId,
                });
            }

            string remappedConfig = RemapConfigJsonAssetIds(
                comp.ConfigJson,
                sourceWorkspaceId,
                targetWorkspaceId,
                mediaAssetIdMap);

            string? remappedComponentCss = RemapMediaReferencesInText(
                comp.CustomCss,
                sourceWorkspaceId,
                targetWorkspaceId,
                mediaAssetIdMap);

            remappedComponents.Add(comp with
            {
                ConfigJson = remappedConfig,
                CustomCss = remappedComponentCss,
                Variations = remappedVariations.AsReadOnly(),
            });
        }

        return OverlayJson.SerializeDefinition(doc with
        {
            Components = remappedComponents.AsReadOnly(),
        });
    }

    /// <summary>
    /// Recursively remaps any <see cref="Guid"/> strings in <paramref name="configJson"/> matching <paramref name="mediaAssetIdMap"/>.
    /// </summary>
    /// <param name="configJson">The component config JSON.</param>
    /// <param name="sourceWorkspaceId">The exported source workspace identifier.</param>
    /// <param name="targetWorkspaceId">The target workspace identifier.</param>
    /// <param name="mediaAssetIdMap">Mapping from old asset GUIDs to new asset GUIDs.</param>
    /// <returns>The remapped config JSON string.</returns>
    private static string RemapConfigJsonAssetIds(
        string configJson,
        Guid sourceWorkspaceId,
        Guid targetWorkspaceId,
        Dictionary<Guid, Guid> mediaAssetIdMap)
    {
        if (string.IsNullOrWhiteSpace(configJson) || mediaAssetIdMap.Count == 0)
        {
            return configJson;
        }

        JsonNode? root;
        try
        {
            root = JsonNode.Parse(configJson);
        }
        catch (JsonException)
        {
            return configJson;
        }

        if (root is null)
        {
            return configJson;
        }

        JsonNode remapped = RemapJsonNode(root, sourceWorkspaceId, targetWorkspaceId, mediaAssetIdMap);
        return remapped.ToJsonString();
    }

    /// <summary>
    /// Recursively rewrites string values in a <see cref="JsonNode"/> tree when they match an exported identifier map.
    /// </summary>
    /// <param name="node">The JSON node to inspect.</param>
    /// <param name="sourceWorkspaceId">The source workspace identifier.</param>
    /// <param name="targetWorkspaceId">The target workspace identifier.</param>
    /// <param name="idMap">The GUID remap dictionary.</param>
    /// <returns>The updated <see cref="JsonNode"/>.</returns>
    private static JsonNode RemapJsonNode(
        JsonNode node,
        Guid sourceWorkspaceId,
        Guid targetWorkspaceId,
        Dictionary<Guid, Guid> idMap)
    {
        switch (node)
        {
            case JsonObject obj:
                List<string> keys = [.. obj.Select(static kvp => kvp.Key)];
                foreach (string key in keys)
                {
                    JsonNode? child = obj[key];
                    if (child is not null)
                    {
                        JsonNode remappedChild = RemapJsonNode(child, sourceWorkspaceId, targetWorkspaceId, idMap);
                        if (!ReferenceEquals(remappedChild, child))
                        {
                            obj[key] = remappedChild;
                        }
                    }
                }

                return obj;

            case JsonArray array:
                for (int i = 0; i < array.Count; i++)
                {
                    JsonNode? item = array[i];
                    if (item is not null)
                    {
                        JsonNode remappedItem = RemapJsonNode(item, sourceWorkspaceId, targetWorkspaceId, idMap);
                        if (!ReferenceEquals(remappedItem, item))
                        {
                            array[i] = remappedItem;
                        }
                    }
                }

                return array;

            case JsonValue val when val.TryGetValue(out string? str) && !string.IsNullOrEmpty(str):
                if (Guid.TryParse(str, out Guid parsed) && idMap.TryGetValue(parsed, out Guid mapped))
                {
                    return (JsonNode?)JsonValue.Create(mapped.ToString("D")) ?? node;
                }

                string? replaced = RemapMediaReferencesInText(str, sourceWorkspaceId, targetWorkspaceId, idMap);
                return !string.Equals(replaced, str, StringComparison.Ordinal)
                    ? (JsonNode?)JsonValue.Create(replaced) ?? node
                    : node;

            default:
                return node;
        }
    }

    /// <summary>
    /// Replaces workspace and entity GUID references embedded in CSS or URL text.
    /// </summary>
    /// <param name="text">The text to update.</param>
    /// <param name="sourceWorkspaceId">The source workspace identifier.</param>
    /// <param name="targetWorkspaceId">The target workspace identifier.</param>
    /// <param name="idMap">The GUID remap dictionary.</param>
    /// <returns>The updated text, or <see langword="null"/> when <paramref name="text"/> is <see langword="null"/>.</returns>
    private static string? RemapMediaReferencesInText(
        string? text,
        Guid sourceWorkspaceId,
        Guid targetWorkspaceId,
        Dictionary<Guid, Guid> idMap)
    {
        if (string.IsNullOrEmpty(text))
        {
            return text;
        }

        string updated = text;
        if (sourceWorkspaceId != Guid.Empty && sourceWorkspaceId != targetWorkspaceId)
        {
            updated = updated.Replace(
                sourceWorkspaceId.ToString("D"),
                targetWorkspaceId.ToString("D"),
                StringComparison.OrdinalIgnoreCase);
        }

        foreach (KeyValuePair<Guid, Guid> kvp in idMap)
        {
            updated = updated.Replace(
                kvp.Key.ToString("D"),
                kvp.Value.ToString("D"),
                StringComparison.OrdinalIgnoreCase);
        }

        return updated;
    }

    /// <summary>
    /// Parses a JSON array of strings safely, returning an empty array when empty or malformed.
    /// </summary>
    /// <param name="json">The raw JSON string.</param>
    /// <returns>Parsed non-empty strings.</returns>
    private static IReadOnlyList<string> ParseStringArraySafe(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return [];
        }

        try
        {
            List<string>? parsed = JsonSerializer.Deserialize<List<string>>(json, _serializerOptions);
            return parsed is null ? [] : [.. parsed.Where(static s => !string.IsNullOrWhiteSpace(s)).Select(static s => s.Trim())];
        }
        catch (JsonException)
        {
            return [];
        }
    }

    /// <summary>
    /// Parses a JSON array of GUIDs safely, returning an empty array when empty or malformed.
    /// </summary>
    /// <param name="json">The raw JSON string.</param>
    /// <returns>Parsed GUIDs.</returns>
    private static List<Guid> ParseGuidArraySafe(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return [];
        }

        try
        {
            return JsonSerializer.Deserialize<List<Guid>>(json, _serializerOptions) ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }

    /// <summary>
    /// Deletes a temporary file on a best-effort basis without failing error handling.
    /// </summary>
    /// <param name="path">Optional temporary file path.</param>
    private static void TryDeleteTempFile(string? path)
    {
        if (string.IsNullOrEmpty(path))
        {
            return;
        }

        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (IOException)
        {
            // Best-effort temp cleanup.
        }
        catch (UnauthorizedAccessException)
        {
            // Best-effort temp cleanup.
        }
    }

    /// <summary>
    /// Trims and normalizes an identifier or login string to lowercase invariant.
    /// </summary>
    /// <param name="value">The raw string.</param>
    /// <returns>The trimmed lowercase string, or empty if blank.</returns>
    [SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase", Justification = "StreamActions normalizes platform, user, and login identifiers to lowercase invariant.")]
    private static string NormalizeLower(string? value) =>
        string.IsNullOrWhiteSpace(value) ? string.Empty : value.Trim().ToLowerInvariant();

    /// <summary>
    /// Holds a seekable stream and optional backing temp file for ZIP reading.
    /// </summary>
    private sealed class SeekableStreamLease : IAsyncDisposable
    {
        /// <summary>
        /// Indicates whether disposing this lease disposes <see cref="Stream"/>.
        /// </summary>
        private readonly bool _ownsStream;

        /// <summary>
        /// Optional temporary file deleted on disposal.
        /// </summary>
        private readonly string? _tempFilePath;

        /// <summary>
        /// Initializes a new instance wrapping an existing seekable stream.
        /// </summary>
        /// <param name="stream">The seekable stream.</param>
        /// <param name="ownsStream">Whether disposing the lease disposes <paramref name="stream"/>.</param>
        /// <param name="tempFilePath">Optional temp file deleted on disposal.</param>
        public SeekableStreamLease(Stream stream, bool ownsStream, string? tempFilePath)
        {
            this.Stream = stream;
            this._ownsStream = ownsStream;
            this._tempFilePath = tempFilePath;
        }

        /// <summary>
        /// Initializes a new instance that opens a temporary archive file for asynchronous seeking and deletes it on disposal.
        /// </summary>
        /// <param name="tempFilePath">The path to the buffered temporary archive file.</param>
        public SeekableStreamLease(string tempFilePath)
        {
            this.Stream = new FileStream(
                tempFilePath,
                FileMode.Open,
                FileAccess.Read,
                FileShare.Read,
                bufferSize: 64 * 1024,
                useAsync: true);
            this._ownsStream = true;
            this._tempFilePath = tempFilePath;
        }

        /// <summary>
        /// Gets the seekable stream positioned at byte 0.
        /// </summary>
        public Stream Stream { get; }

        /// <inheritdoc />
        public async ValueTask DisposeAsync()
        {
            if (this._ownsStream)
            {
                await this.Stream.DisposeAsync().ConfigureAwait(false);
            }

            TryDeleteTempFile(this._tempFilePath);
        }
    }

    /// <summary>
    /// Accumulates inserted, updated, and skipped counts per logical entity collection during archive import.
    /// </summary>
    private sealed class ImportCountTracker
    {
        /// <summary>
        /// Inserted counts keyed by entity collection name.
        /// </summary>
        public Dictionary<string, int> ImportedCounts { get; } = new(StringComparer.Ordinal);

        /// <summary>
        /// Updated counts keyed by entity collection name.
        /// </summary>
        public Dictionary<string, int> UpdatedCounts { get; } = new(StringComparer.Ordinal);

        /// <summary>
        /// Skipped counts keyed by entity collection name.
        /// </summary>
        public Dictionary<string, int> SkippedCounts { get; } = new(StringComparer.Ordinal);

        /// <summary>
        /// Increments the inserted count for <paramref name="category"/>.
        /// </summary>
        /// <param name="category">The logical entity category key.</param>
        public void Imported(string category) => Increment(this.ImportedCounts, category);

        /// <summary>
        /// Increments the updated count for <paramref name="category"/>.
        /// </summary>
        /// <param name="category">The logical entity category key.</param>
        public void Updated(string category) => Increment(this.UpdatedCounts, category);

        /// <summary>
        /// Increments the skipped count for <paramref name="category"/>.
        /// </summary>
        /// <param name="category">The logical entity category key.</param>
        public void Skipped(string category) => Increment(this.SkippedCounts, category);

        /// <summary>
        /// Increments a key counter in <paramref name="map"/>.
        /// </summary>
        /// <param name="map">Target dictionary.</param>
        /// <param name="key">Category key.</param>
        private static void Increment(Dictionary<string, int> map, string key) =>
            map[key] = map.TryGetValue(key, out int existing) ? existing + 1 : 1;
    }
}
