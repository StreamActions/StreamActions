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

using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using StreamActions.Core.Configuration;
using StreamActions.Core.Entities.Configuration;
using StreamActions.Core.Entities.Features;
using StreamActions.Core.Entities.Permissions;
using StreamActions.Core.Events;
using StreamActions.Core.Overlays;
using StreamActions.Core.Workspaces;
using StreamActions.Database.Services;
using System.Buffers.Binary;
using System.IO.Compression;
using Xunit;

namespace StreamActions.Database.Tests;

/// <summary>
/// Integration tests for <see cref="WorkspaceMediaAssetService"/> and opt-in media asset bundling in <see cref="WorkspacePortableArchiveService"/>.
/// </summary>
public sealed class WorkspaceMediaAssetServiceTests
{
    #region UploadAsync

    /// <summary>
    /// Verifies that valid uploads persist metadata, sniff dimensions, and enforce file-size, workspace, and global storage quotas atomically.
    /// </summary>
    [Fact]
    [Trait("Member", "UploadAsync")]
    public async Task UploadAsync_EnforcesFileWorkspaceAndGlobalQuotas_AndDeduplicatesBlobs()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string tempRoot = CreateTempDirectory();
        try
        {
            using TestSqliteContextFactory factory = new();
            (_, Guid ws1) = await factory.SeedWorkspaceAsync(ct);
            (_, Guid ws2) = await factory.SeedWorkspaceAsync(ct);
            using InMemoryEventBus eventBus = new(NullLogger<InMemoryEventBus>.Instance);
            FakeTimeProvider timeProvider = new(new DateTimeOffset(2026, 6, 1, 12, 0, 0, TimeSpan.Zero));
            PermissionStore permissionStore = new(factory, timeProvider, eventBus);
            InstanceSettingsService settingsService = new(factory, timeProvider, eventBus);
            LocalFileSystemMediaBlobStore blobStore = CreateBlobStore(tempRoot);
            StubOverlayReferenceTracker tracker = new();

            // Configure tight quotas: max file = 128 B, max workspace = 200 B, max global = 250 B.
            PermissionGroup quotaGroup = await permissionStore.UpsertGroupAsync(new PermissionGroup
            {
                Id = Guid.CreateVersion7(),
                Name = "Tight Media Plan",
                MaxMediaFileSizeBytes = 128,
                MaxWorkspaceMediaStorageBytes = 200,
            }, ct);
            await permissionStore.AssignWorkspaceToGlobalGroupAsync(ws1, quotaGroup.Id, ct);
            await permissionStore.AssignWorkspaceToGlobalGroupAsync(ws2, quotaGroup.Id, ct);

            InstanceSettings settings = await settingsService.GetAsync(ct);
            settings.MaxGlobalMediaStorageBytes = 250;
            await settingsService.UpdateAsync(settings, ct);

            using WorkspaceMediaAssetService service = new(factory, blobStore, permissionStore, settingsService, tracker, timeProvider);

            byte[] oversized = CreatePngPayload(150, 100, 100);
            MediaUploadResult tooLargeResult = await service.UploadAsync(
                new MediaUploadRequest(ws1, "oversized.png", null, "image/png", new MemoryStream(oversized)),
                ct);
            _ = tooLargeResult.Succeeded.Should().BeFalse();
            _ = tooLargeResult.Status.Should().Be(MediaUploadStatus.FileTooLarge);

            // Upload 110-byte PNG into ws1.
            byte[] assetA = CreatePngPayload(110, 320, 180);
            MediaUploadResult first = await service.UploadAsync(
                new MediaUploadRequest(ws1, "/alerts/first.png", "First Alert", "image/png", new MemoryStream(assetA)),
                ct);
            _ = first.Succeeded.Should().BeTrue();
            _ = first.Deduplicated.Should().BeFalse();
            _ = first.Asset!.VfsPath.Should().Be("alerts/first.png");
            _ = first.Asset.Width.Should().Be(320);
            _ = first.Asset.Height.Should().Be(180);

            // Duplicate content under a second VFS path in ws1 reuses blob and adds 0 physical bytes.
            MediaUploadResult dedup = await service.UploadAsync(
                new MediaUploadRequest(ws1, "alerts/second.png", "Second Alert", "image/png", new MemoryStream(assetA)),
                ct);
            _ = dedup.Succeeded.Should().BeTrue();
            _ = dedup.Deduplicated.Should().BeTrue();
            _ = dedup.Asset!.Sha256.Should().Be(first.Asset.Sha256);

            WorkspaceMediaStorageSummary ws1Summary = await service.GetStorageSummaryAsync(ws1, ct);
            _ = ws1Summary.UsedBytes.Should().Be(110);
            _ = ws1Summary.AssetCount.Should().Be(2);

            // Uploading another 110-byte distinct PNG into ws1 exceeds 200-byte workspace quota.
            byte[] assetB = CreatePngPayload(110, 640, 360);
            MediaUploadResult wsQuotaExceeded = await service.UploadAsync(
                new MediaUploadRequest(ws1, "alerts/third.png", null, "image/png", new MemoryStream(assetB)),
                ct);
            _ = wsQuotaExceeded.Succeeded.Should().BeFalse();
            _ = wsQuotaExceeded.Status.Should().Be(MediaUploadStatus.WorkspaceQuotaExceeded);

            // ws2 can upload 80 bytes (global total = 190 <= 250).
            byte[] ws2Asset1 = CreatePngPayload(80, 64, 64);
            MediaUploadResult ws2First = await service.UploadAsync(
                new MediaUploadRequest(ws2, "ws2/one.png", null, "image/png", new MemoryStream(ws2Asset1)),
                ct);
            _ = ws2First.Succeeded.Should().BeTrue();

            // ws2 uploading another 80 bytes fits ws2 quota (160 <= 200) but exceeds global 250-byte ceiling (190 + 80 = 270).
            byte[] ws2Asset2 = CreatePngPayload(80, 96, 96);
            MediaUploadResult globalQuotaExceeded = await service.UploadAsync(
                new MediaUploadRequest(ws2, "ws2/two.png", null, "image/png", new MemoryStream(ws2Asset2)),
                ct);
            _ = globalQuotaExceeded.Succeeded.Should().BeFalse();
            _ = globalQuotaExceeded.Status.Should().Be(MediaUploadStatus.GlobalQuotaExceeded);

            // Deleting the first deduplicated record preserves the shared physical blob.
            MediaDeleteResult deleteFirst = await service.DeleteAsync(ws1, first.Asset.Id, force: false, ct);
            _ = deleteFirst.Succeeded.Should().BeTrue();
            _ = deleteFirst.BlobDeleted.Should().BeFalse();
            _ = (await blobStore.ExistsAsync(ws1, first.Asset.Sha256, ct)).Should().BeTrue();

            // Deleting the second record removes the physical blob when reference count reaches 0.
            MediaDeleteResult deleteSecond = await service.DeleteAsync(ws1, dedup.Asset.Id, force: false, ct);
            _ = deleteSecond.Succeeded.Should().BeTrue();
            _ = deleteSecond.BlobDeleted.Should().BeTrue();
            _ = (await blobStore.ExistsAsync(ws1, first.Asset.Sha256, ct)).Should().BeFalse();
        }
        finally
        {
            CleanupTempDirectory(tempRoot);
        }
    }

    /// <summary>
    /// Verifies that concurrent uploads are serialized per workspace so quota cannot be oversubscribed.
    /// </summary>
    [Fact]
    [Trait("Member", "UploadAsync")]
    public async Task UploadAsync_WhenConcurrentUploadsRaceNearQuota_AllowsOnlyOne()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string tempRoot = CreateTempDirectory();
        try
        {
            using TestSqliteContextFactory factory = new();
            (_, Guid wsId) = await factory.SeedWorkspaceAsync(ct);
            using InMemoryEventBus eventBus = new(NullLogger<InMemoryEventBus>.Instance);
            PermissionStore permissionStore = new(factory, TimeProvider.System, eventBus);
            InstanceSettingsService settingsService = new(factory, TimeProvider.System, eventBus);
            LocalFileSystemMediaBlobStore blobStore = CreateBlobStore(tempRoot);

            PermissionGroup quotaGroup = await permissionStore.UpsertGroupAsync(new PermissionGroup
            {
                Id = Guid.CreateVersion7(),
                Name = "Concurrent Quota Plan",
                MaxMediaFileSizeBytes = 200,
                MaxWorkspaceMediaStorageBytes = 150,
            }, ct);
            await permissionStore.AssignWorkspaceToGlobalGroupAsync(wsId, quotaGroup.Id, ct);

            using WorkspaceMediaAssetService service = new(
                factory,
                blobStore,
                permissionStore,
                settingsService,
                new StubOverlayReferenceTracker(),
                TimeProvider.System);

            byte[] file1 = CreatePngPayload(100, 10, 10);
            byte[] file2 = CreatePngPayload(100, 20, 20);

            Task<MediaUploadResult> upload1 = service.UploadAsync(
                new MediaUploadRequest(wsId, "race/one.png", null, "image/png", new MemoryStream(file1)),
                ct).AsTask();
            Task<MediaUploadResult> upload2 = service.UploadAsync(
                new MediaUploadRequest(wsId, "race/two.png", null, "image/png", new MemoryStream(file2)),
                ct).AsTask();

            MediaUploadResult[] results = await Task.WhenAll(upload1, upload2);
            _ = results.Count(static r => r.Succeeded).Should().Be(1);
            _ = results.Count(static r => r.Status == MediaUploadStatus.WorkspaceQuotaExceeded).Should().Be(1);
        }
        finally
        {
            CleanupTempDirectory(tempRoot);
        }
    }

    #endregion

    #region DeleteAsync

    /// <summary>
    /// Verifies that deleting a referenced media asset returns referencing overlays unless <c>force</c> is true.
    /// </summary>
    [Fact]
    [Trait("Member", "DeleteAsync")]
    public async Task DeleteAsync_WhenAssetIsReferenced_RequiresForceFlag()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string tempRoot = CreateTempDirectory();
        try
        {
            using TestSqliteContextFactory factory = new();
            (_, Guid wsId) = await factory.SeedWorkspaceAsync(ct);
            using InMemoryEventBus eventBus = new(NullLogger<InMemoryEventBus>.Instance);
            PermissionStore permissionStore = new(factory, TimeProvider.System, eventBus);
            InstanceSettingsService settingsService = new(factory, TimeProvider.System, eventBus);
            LocalFileSystemMediaBlobStore blobStore = CreateBlobStore(tempRoot);
            StubOverlayReferenceTracker tracker = new();

            using WorkspaceMediaAssetService service = new(factory, blobStore, permissionStore, settingsService, tracker, TimeProvider.System);

            byte[] png = CreatePngPayload(96, 200, 200);
            MediaUploadResult upload = await service.UploadAsync(
                new MediaUploadRequest(wsId, "alerts/sub.png", "Sub Alert", "image/png", new MemoryStream(png)),
                ct);
            _ = upload.Succeeded.Should().BeTrue();
            Guid assetId = upload.Asset!.Id;

            Guid overlayId = Guid.CreateVersion7();
            tracker.References[assetId] = [new OverlayMediaReference(overlayId, "Main Stream Overlay")];

            MediaDeleteResult blocked = await service.DeleteAsync(wsId, assetId, force: false, ct);
            _ = blocked.Succeeded.Should().BeFalse();
            _ = blocked.Status.Should().Be(MediaDeleteStatus.ReferencedByOverlays);
            _ = blocked.ReferencingOverlays.Should().ContainSingle().Which.OverlayName.Should().Be("Main Stream Overlay");
            _ = (await service.GetByIdAsync(wsId, assetId, ct)).Should().NotBeNull();

            MediaDeleteResult forced = await service.DeleteAsync(wsId, assetId, force: true, ct);
            _ = forced.Succeeded.Should().BeTrue();
            _ = forced.Status.Should().Be(MediaDeleteStatus.Deleted);
            _ = forced.BlobDeleted.Should().BeTrue();
            _ = (await service.GetByIdAsync(wsId, assetId, ct)).Should().BeNull();
        }
        finally
        {
            CleanupTempDirectory(tempRoot);
        }
    }

    #endregion

    #region ExportAsync

    /// <summary>
    /// Verifies opt-in <c>.sabackup</c> media asset export/import with SHA-256 verification and exclusion when disabled.
    /// </summary>
    [Fact]
    [Trait("Member", "ExportAsync")]
    public async Task PortableArchive_OptInMediaBundling_RoundTripsAndVerifiesSha256()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string tempRoot = CreateTempDirectory();
        try
        {
            using TestSqliteContextFactory factory = new();
            (_, Guid sourceWsId) = await factory.SeedWorkspaceAsync(ct);
            (_, Guid targetWsId) = await factory.SeedWorkspaceAsync(ct);
            using InMemoryEventBus eventBus = new(NullLogger<InMemoryEventBus>.Instance);
            PermissionStore permissionStore = new(factory, TimeProvider.System, eventBus);
            InstanceSettingsService settingsService = new(factory, TimeProvider.System, eventBus);
            LocalFileSystemMediaBlobStore blobStore = CreateBlobStore(tempRoot);

            using WorkspaceMediaAssetService mediaService = new(
                factory,
                blobStore,
                permissionStore,
                settingsService,
                new StubOverlayReferenceTracker(),
                TimeProvider.System);

            byte[] pngBytes = CreatePngPayload(128, 256, 256);
            MediaUploadResult uploaded = await mediaService.UploadAsync(
                new MediaUploadRequest(sourceWsId, "alerts/cheer.png", "Cheer Graphic", "image/png", new MemoryStream(pngBytes)),
                ct);
            _ = uploaded.Succeeded.Should().BeTrue();

            WorkspacePortableArchiveService archiveService = new(
                factory,
                TimeProvider.System,
                blobStore,
                permissionStore,
                settingsService);

            // Default export omits blobs while preserving metadata.
            using MemoryStream metadataOnlyZip = new();
            await archiveService.ExportWorkspaceZipAsync(sourceWsId, metadataOnlyZip, new WorkspaceBackupOptions { IncludeMediaAssets = false }, ct);
            metadataOnlyZip.Position = 0;
            using (ZipArchive metadataZip = new(metadataOnlyZip, ZipArchiveMode.Read, leaveOpen: true))
            {
                _ = metadataZip.Entries.Should().ContainSingle(static e => e.FullName == WorkspacePortableArchiveService.WorkspaceManifestEntryName);
                _ = metadataZip.Entries.Should().NotContain(static e => e.FullName.StartsWith("blobs/", StringComparison.Ordinal));
            }

            // Opt-in export streams raw blobs into blobs/<sha256> and restores into target workspace.
            using MemoryStream zipStream = new();
            await archiveService.ExportWorkspaceZipAsync(sourceWsId, zipStream, new WorkspaceBackupOptions { IncludeMediaAssets = true }, ct);
            zipStream.Position = 0;
            using (ZipArchive exportedZip = new(zipStream, ZipArchiveMode.Read, leaveOpen: true))
            {
                _ = exportedZip.GetEntry($"blobs/{uploaded.Asset!.Sha256}").Should().NotBeNull();
            }

            zipStream.Position = 0;
            WorkspaceArchiveImportSummary imported = await archiveService.ImportWorkspaceZipAsync(targetWsId, zipStream, cancellationToken: ct);
            _ = imported.RestoredMediaBlobCount.Should().Be(1);

            WorkspaceMediaAsset? restoredAsset = await mediaService.GetByPathAsync(targetWsId, "alerts/cheer.png", ct);
            _ = restoredAsset.Should().NotBeNull();
            _ = restoredAsset!.Sha256.Should().Be(uploaded.Asset.Sha256);
            _ = (await blobStore.ExistsAsync(targetWsId, restoredAsset.Sha256, ct)).Should().BeTrue();

            // Tampered blob inside ZIP fails SHA-256 verification on import.
            WorkspacePortableArchive manifest = await archiveService.ExportAsync(sourceWsId, new WorkspaceBackupOptions { IncludeMediaAssets = true }, ct);
            byte[] corruptedBytes = CreatePngPayload(128, 999, 999);
            using MemoryStream tamperedZip = new();
            using (ZipArchive zip = new(tamperedZip, ZipArchiveMode.Create, leaveOpen: true))
            {
                ZipArchiveEntry manifestEntry = zip.CreateEntry(WorkspacePortableArchiveService.WorkspaceManifestEntryName);
                Stream ms = await manifestEntry.OpenAsync(ct).ConfigureAwait(true);
                await using (ms.ConfigureAwait(false))
                {
                    await System.Text.Json.JsonSerializer.SerializeAsync(ms, manifest, System.Text.Json.JsonSerializerOptions.Web, ct);
                }

                ZipArchiveEntry blobEntry = zip.CreateEntry($"blobs/{uploaded.Asset.Sha256}");
                Stream bs = await blobEntry.OpenAsync(ct).ConfigureAwait(true);
                await using (bs.ConfigureAwait(false))
                {
                    await bs.WriteAsync(corruptedBytes, ct);
                }
            }

            tamperedZip.Position = 0;
            (_, Guid thirdWsId) = await factory.SeedWorkspaceAsync(ct);
            Func<Task> tamperedImport = async () => _ = await archiveService.ImportWorkspaceZipAsync(thirdWsId, tamperedZip, cancellationToken: ct).ConfigureAwait(true);
            _ = await tamperedImport.Should().ThrowAsync<InvalidDataException>();
        }
        finally
        {
            CleanupTempDirectory(tempRoot);
        }
    }

    #endregion

    /// <summary>
    /// Creates a <see cref="LocalFileSystemMediaBlobStore"/> rooted in a temporary folder.
    /// </summary>
    /// <param name="tempRoot">The temporary data directory.</param>
    /// <returns>The configured blob store.</returns>
    private static LocalFileSystemMediaBlobStore CreateBlobStore(string tempRoot) =>
        new(Options.Create(new BootstrapOptions
        {
            Paths = new PathBootstrapOptions { DataDir = tempRoot },
        }));

    /// <summary>
    /// Builds a PNG byte payload of the exact requested length with distinct IHDR dimensions.
    /// </summary>
    /// <param name="totalLength">Total byte length (>= 32).</param>
    /// <param name="width">Image width in IHDR.</param>
    /// <param name="height">Image height in IHDR.</param>
    /// <returns>The PNG byte array.</returns>
    private static byte[] CreatePngPayload(int totalLength, uint width, uint height)
    {
        byte[] bytes = new byte[totalLength];
        byte[] sig = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];
        sig.CopyTo(bytes, 0);
        BinaryPrimitives.WriteUInt32BigEndian(bytes.AsSpan(8, 4), 13);
        "IHDR"u8.CopyTo(bytes.AsSpan(12, 4));
        BinaryPrimitives.WriteUInt32BigEndian(bytes.AsSpan(16, 4), width);
        BinaryPrimitives.WriteUInt32BigEndian(bytes.AsSpan(20, 4), height);
        return bytes;
    }

    /// <summary>
    /// Allocates a unique temporary directory path.
    /// </summary>
    /// <returns>The directory path.</returns>
    private static string CreateTempDirectory() =>
        Path.Combine(Path.GetTempPath(), $"sa-media-tests-{Guid.NewGuid():N}");

    /// <summary>
    /// Deletes a temporary test directory recursively.
    /// </summary>
    /// <param name="path">The temporary directory path.</param>
    private static void CleanupTempDirectory(string path)
    {
        if (Directory.Exists(path))
        {
            Directory.Delete(path, recursive: true);
        }
    }

    /// <summary>
    /// Configurable stub <see cref="IOverlayMediaReferenceTracker"/> for deletion tests.
    /// </summary>
    private sealed class StubOverlayReferenceTracker : IOverlayMediaReferenceTracker
    {
        /// <summary>
        /// Gets the configured references keyed by media asset identifier.
        /// </summary>
        public Dictionary<Guid, IReadOnlyList<OverlayMediaReference>> References { get; } = [];

        /// <inheritdoc />
        public ValueTask<IReadOnlyList<OverlayMediaReference>> GetReferencingOverlaysAsync(
            Guid workspaceId,
            Guid mediaAssetId,
            CancellationToken cancellationToken = default)
            => ValueTask.FromResult<IReadOnlyList<OverlayMediaReference>>(
                this.References.TryGetValue(mediaAssetId, out IReadOnlyList<OverlayMediaReference>? refs) ? refs : []);
    }
}
