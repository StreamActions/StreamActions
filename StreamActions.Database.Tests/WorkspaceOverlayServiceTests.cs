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
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using StreamActions.Core.Configuration;
using StreamActions.Core.Entities.Features;
using StreamActions.Core.Entities.Permissions;
using StreamActions.Core.Events;
using StreamActions.Core.Overlays;
using StreamActions.Core.Permissions;
using StreamActions.Core.Workspaces;
using StreamActions.Database.Services;
using System.Buffers.Binary;
using Xunit;

namespace StreamActions.Database.Tests;

/// <summary>
/// Integration tests for <see cref="WorkspaceOverlayService"/>, <see cref="IOverlayMediaReferenceTracker"/>, and <c>.sabackup</c> overlay export/import.
/// </summary>
public sealed class WorkspaceOverlayServiceTests
{
    #region CreateAndSave

    /// <summary>
    /// Verifies CRUD operations, <c>1x1</c> Audio-Only and <c>7680x4320</c> 8K bounds, out-of-range rejection, and optimistic <c>Revision</c> concurrency.
    /// </summary>
    [Fact]
    [Trait("Member", "SaveAsync")]
    public async Task CreateAndSave_ValidatesDimensionBoundsAndEnforcesOptimisticRevisionConcurrency()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using TestSqliteContextFactory factory = new();
        (_, Guid wsId) = await factory.SeedWorkspaceAsync(ct);
        FakeTimeProvider timeProvider = new(new DateTimeOffset(2026, 12, 1, 12, 0, 0, TimeSpan.Zero));
        using TestHarness harness = CreateHarness(factory, timeProvider);

        // Out-of-range dimensions are rejected.
        OverlaySaveResult zeroWidth = await harness.OverlayService.CreateAsync(
            new OverlayCreateRequest(wsId, "Too Narrow", Width: 0, Height: 1080),
            ct);
        _ = zeroWidth.Succeeded.Should().BeFalse();
        _ = zeroWidth.Status.Should().Be(OverlaySaveStatus.InvalidDimensions);

        OverlaySaveResult tooWide = await harness.OverlayService.CreateAsync(
            new OverlayCreateRequest(wsId, "Too Wide", Width: 7681, Height: 1080),
            ct);
        _ = tooWide.Succeeded.Should().BeFalse();
        _ = tooWide.Status.Should().Be(OverlaySaveStatus.InvalidDimensions);

        OverlaySaveResult tooTall = await harness.OverlayService.CreateAsync(
            new OverlayCreateRequest(wsId, "Too Tall", Width: 1920, Height: 4321),
            ct);
        _ = tooTall.Succeeded.Should().BeFalse();
        _ = tooTall.Status.Should().Be(OverlaySaveStatus.InvalidDimensions);

        // 1x1 Audio-Only preset succeeds.
        OverlaySaveResult audioOnly = await harness.OverlayService.CreateAsync(
            new OverlayCreateRequest(
                wsId,
                "Audio Soundboard",
                Slug: "audio-only",
                Width: 1,
                Height: 1,
                ScalingMode: OverlayScalingMode.Native1To1,
                Definition: new OverlayDefinitionDocument { AudioOnlyPreset = true }),
            ct);
        _ = audioOnly.Succeeded.Should().BeTrue();
        _ = audioOnly.Overlay!.Revision.Should().Be(1);
        _ = audioOnly.Overlay.Width.Should().Be(1);
        _ = audioOnly.Overlay.Height.Should().Be(1);

        // 7680x4320 8K preset succeeds.
        Guid compId = Guid.CreateVersion7();
        OverlaySaveResult eightK = await harness.OverlayService.CreateAsync(
            new OverlayCreateRequest(
                wsId,
                "Main 8K Scene",
                Width: 7680,
                Height: 4320,
                Definition: new OverlayDefinitionDocument
                {
                    Components =
                    [
                        new OverlayComponentDefinition
                        {
                            Id = compId,
                            ComponentType = "alert_box",
                            Name = "Main Alerts",
                            TextTemplate = "{bold}{username}{/bold} {unknown_var}",
                            CustomCss = ".title { color: #ffffff; } @import url('https://evil.com/x.css');",
                        },
                    ],
                }),
            ct);

        _ = eightK.Succeeded.Should().BeTrue();
        _ = eightK.Overlay!.Slug.Should().Be("main-8k-scene");
        _ = eightK.Overlay.Revision.Should().Be(1);
        _ = eightK.CssDiagnostics.Should().Contain(d => d.Contains("@import", StringComparison.OrdinalIgnoreCase));
        _ = eightK.TemplateDiagnostics.Should().Contain(d => d.Code == TemplateDiagnosticCode.UnknownTag);

        // Save increments revision; stale ExpectedRevision triggers ConcurrencyConflict.
        OverlaySaveResult saveRev2 = await harness.OverlayService.SaveAsync(
            new OverlaySaveRequest(
                wsId,
                eightK.Overlay.Id,
                ExpectedRevision: 1,
                Name: "Main 8K Updated",
                Width: 3840,
                Height: 2160),
            ct);
        _ = saveRev2.Succeeded.Should().BeTrue();
        _ = saveRev2.CurrentRevision.Should().Be(2);
        _ = saveRev2.Overlay!.Revision.Should().Be(2);

        OverlaySaveResult staleSave = await harness.OverlayService.SaveAsync(
            new OverlaySaveRequest(
                wsId,
                eightK.Overlay.Id,
                ExpectedRevision: 1,
                Name: "Stale Write",
                Width: 1920,
                Height: 1080),
            ct);
        _ = staleSave.Succeeded.Should().BeFalse();
        _ = staleSave.Status.Should().Be(OverlaySaveStatus.ConcurrencyConflict);
        _ = staleSave.CurrentRevision.Should().Be(2);

        // Lookup & List & Delete.
        WorkspaceOverlay? bySlug = await harness.OverlayService.GetBySlugAsync(wsId, "main-8k-scene", ct);
        _ = bySlug.Should().NotBeNull();
        _ = bySlug!.Name.Should().Be("Main 8K Updated");
        _ = (await harness.OverlayService.ListAsync(wsId, ct)).Should().HaveCount(2);

        _ = (await harness.OverlayService.DeleteAsync(wsId, audioOnly.Overlay.Id, ct)).Should().BeTrue();
        _ = (await harness.OverlayService.ListAsync(wsId, ct)).Should().HaveCount(1);
    }

    #endregion

    #region Quotas

    /// <summary>
    /// Verifies that <c>MaxOverlaysPerWorkspace</c> and <c>MaxComponentsPerOverlay</c> quotas resolved via <see cref="IPermissionService"/> are enforced.
    /// </summary>
    [Fact]
    [Trait("Member", "CreateAsync")]
    public async Task CreateAndSave_EnforcesMaxOverlaysAndMaxComponentsQuotas()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using TestSqliteContextFactory factory = new();
        (_, Guid wsId) = await factory.SeedWorkspaceAsync(ct);
        FakeTimeProvider timeProvider = new(new DateTimeOffset(2026, 12, 1, 12, 0, 0, TimeSpan.Zero));
        using TestHarness harness = CreateHarness(factory, timeProvider);

        PermissionGroup tightGroup = await harness.PermissionStore.UpsertGroupAsync(new PermissionGroup
        {
            Id = Guid.CreateVersion7(),
            Name = "Tight Overlay Plan",
            MaxOverlaysPerWorkspace = 1,
            MaxComponentsPerOverlay = 2,
        }, ct);
        await harness.PermissionStore.AssignWorkspaceToGlobalGroupAsync(wsId, tightGroup.Id, ct);

        OverlaySaveResult tooManyComponents = await harness.OverlayService.CreateAsync(
            new OverlayCreateRequest(
                wsId,
                "Crowded Overlay",
                Definition: new OverlayDefinitionDocument
                {
                    Components =
                    [
                        new OverlayComponentDefinition { Id = Guid.CreateVersion7(), ComponentType = "text_label", Name = "1" },
                        new OverlayComponentDefinition { Id = Guid.CreateVersion7(), ComponentType = "text_label", Name = "2" },
                        new OverlayComponentDefinition { Id = Guid.CreateVersion7(), ComponentType = "text_label", Name = "3" },
                    ],
                }),
            ct);
        _ = tooManyComponents.Succeeded.Should().BeFalse();
        _ = tooManyComponents.Status.Should().Be(OverlaySaveStatus.ComponentQuotaExceeded);

        OverlaySaveResult first = await harness.OverlayService.CreateAsync(new OverlayCreateRequest(wsId, "Primary Overlay"), ct);
        _ = first.Succeeded.Should().BeTrue();

        OverlaySaveResult second = await harness.OverlayService.CreateAsync(new OverlayCreateRequest(wsId, "Second Overlay"), ct);
        _ = second.Succeeded.Should().BeFalse();
        _ = second.Status.Should().Be(OverlaySaveStatus.OverlayQuotaExceeded);

        OverlaySaveResult duplicateBlocked = await harness.OverlayService.DuplicateAsync(wsId, first.Overlay!.Id, cancellationToken: ct);
        _ = duplicateBlocked.Succeeded.Should().BeFalse();
        _ = duplicateBlocked.Status.Should().Be(OverlaySaveStatus.OverlayQuotaExceeded);
    }

    #endregion

    #region DuplicateAndJsonExportImport

    /// <summary>
    /// Verifies <see cref="WorkspaceOverlayService.DuplicateAsync"/>, <see cref="WorkspaceOverlayService.ExportJsonAsync"/>, and <see cref="WorkspaceOverlayService.ImportJsonAsync"/>.
    /// </summary>
    [Fact]
    [Trait("Member", "DuplicateAsync")]
    public async Task DuplicateAndExportImportJson_RoundTripsOverlayWithUniqueSlugsAndFreshRevisions()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using TestSqliteContextFactory factory = new();
        (_, Guid ws1) = await factory.SeedWorkspaceAsync(ct);
        (_, Guid ws2) = await factory.SeedWorkspaceAsync(ct);
        FakeTimeProvider timeProvider = new(new DateTimeOffset(2026, 12, 1, 12, 0, 0, TimeSpan.Zero));
        using TestHarness harness = CreateHarness(factory, timeProvider);

        Guid compId = Guid.CreateVersion7();
        OverlaySaveResult created = await harness.OverlayService.CreateAsync(
            new OverlayCreateRequest(
                ws1,
                "Stream HUD",
                Slug: "stream-hud",
                Width: 1920,
                Height: 1080,
                Definition: new OverlayDefinitionDocument
                {
                    Components =
                    [
                        new OverlayComponentDefinition
                        {
                            Id = compId,
                            ComponentType = "chat_box",
                            Name = "Chat",
                            CustomCss = ".msg { color: #ffffff; }",
                        },
                    ],
                }),
            ct);
        _ = created.Succeeded.Should().BeTrue();

        OverlaySaveResult dup = await harness.OverlayService.DuplicateAsync(ws1, created.Overlay!.Id, cancellationToken: ct);
        _ = dup.Succeeded.Should().BeTrue();
        _ = dup.Overlay!.Id.Should().NotBe(created.Overlay.Id);
        _ = dup.Overlay.Slug.Should().Be("stream-hud-copy");
        _ = dup.Overlay.Revision.Should().Be(1);

        OverlayDefinitionDocument dupDoc = OverlayJson.DeserializeDefinition(dup.Overlay.DefinitionJson);
        _ = dupDoc.Components.Should().ContainSingle();
        _ = dupDoc.Components[0].Id.Should().NotBe(compId);
        _ = dupDoc.Components[0].CustomCss.Should().Contain(dupDoc.Components[0].Id.ToString("D"));

        string exportedJson = await harness.OverlayService.ExportJsonAsync(ws1, created.Overlay.Id, ct);
        OverlaySaveResult imported = await harness.OverlayService.ImportJsonAsync(ws2, exportedJson, cancellationToken: ct);
        _ = imported.Succeeded.Should().BeTrue();
        _ = imported.Overlay!.WorkspaceId.Should().Be(ws2);
        _ = imported.Overlay.Slug.Should().Be("stream-hud");
        _ = imported.Overlay.Revision.Should().Be(1);
    }

    #endregion

    #region OverlayMediaReferenceTracker

    /// <summary>
    /// Verifies that live <see cref="WorkspaceOverlayService"/> reference tracking blocks unforced Media VFS asset deletion with exact overlay names and permits deletion when forced or unreferenced.
    /// </summary>
    [Fact]
    [Trait("Member", "GetReferencingOverlaysAsync")]
    public async Task MediaAssetDelete_WhenReferencedByOverlayConfigVariationOrEditorRef_BlocksUnforcedDelete()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string tempRoot = CreateTempDirectory();
        try
        {
            using TestSqliteContextFactory factory = new();
            (_, Guid wsId) = await factory.SeedWorkspaceAsync(ct);
            FakeTimeProvider timeProvider = new(new DateTimeOffset(2026, 12, 1, 12, 0, 0, TimeSpan.Zero));
            using TestHarness harness = CreateHarness(factory, timeProvider, tempRoot);

            MediaUploadResult uploadImg = await harness.MediaService.UploadAsync(
                new MediaUploadRequest(wsId, "alerts/badge.png", "Badge", "image/png", new MemoryStream(CreatePngPayload(120, 64, 64))),
                ct);
            MediaUploadResult uploadCup = await harness.MediaService.UploadAsync(
                new MediaUploadRequest(wsId, "cup/fg.png", "Cup FG", "image/png", new MemoryStream(CreatePngPayload(130, 128, 128))),
                ct);
            _ = uploadImg.Succeeded.Should().BeTrue();
            _ = uploadCup.Succeeded.Should().BeTrue();

            Guid imgId = uploadImg.Asset!.Id;
            Guid cupId = uploadCup.Asset!.Id;

            OverlaySaveResult overlay1 = await harness.OverlayService.CreateAsync(
                new OverlayCreateRequest(
                    wsId,
                    "Alert Scene",
                    EditorReferenceAssetId: imgId,
                    Definition: new OverlayDefinitionDocument
                    {
                        Components =
                        [
                            new OverlayComponentDefinition
                            {
                                Id = Guid.CreateVersion7(),
                                ComponentType = "bits_cup",
                                Name = "Bits Cup",
                                ConfigJson = $"{{\"cupForegroundAssetId\":\"{cupId:D}\"}}",
                                Variations =
                                [
                                    new OverlayVariationRule
                                    {
                                        Id = Guid.CreateVersion7(),
                                        Name = "Big Cheer",
                                        TriggerEventType = "cheer",
                                        MediaAssetId = imgId,
                                    },
                                ],
                            },
                        ],
                    }),
                ct);
            _ = overlay1.Succeeded.Should().BeTrue();

            MediaDeleteResult blockedImg = await harness.MediaService.DeleteAsync(wsId, imgId, force: false, ct);
            _ = blockedImg.Succeeded.Should().BeFalse();
            _ = blockedImg.Status.Should().Be(MediaDeleteStatus.ReferencedByOverlays);
            _ = blockedImg.ReferencingOverlays.Should().ContainSingle(r =>
                r.OverlayId == overlay1.Overlay!.Id && r.OverlayName == "Alert Scene");

            MediaDeleteResult blockedCup = await harness.MediaService.DeleteAsync(wsId, cupId, force: false, ct);
            _ = blockedCup.Succeeded.Should().BeFalse();
            _ = blockedCup.Status.Should().Be(MediaDeleteStatus.ReferencedByOverlays);
            _ = blockedCup.ReferencingOverlays.Should().ContainSingle(r => r.OverlayName == "Alert Scene");

            MediaDeleteResult forcedCup = await harness.MediaService.DeleteAsync(wsId, cupId, force: true, ct);
            _ = forcedCup.Succeeded.Should().BeTrue();
            _ = forcedCup.Status.Should().Be(MediaDeleteStatus.Deleted);
        }
        finally
        {
            TryDeleteDirectory(tempRoot);
        }
    }

    #endregion

    #region PortableArchiveOverlays

    /// <summary>
    /// Verifies that <see cref="WorkspacePortableArchiveService"/> exports and imports overlays and remaps Media VFS asset GUIDs across workspaces.
    /// </summary>
    [Fact]
    [Trait("Member", "ExportAsync")]
    public async Task PortableArchive_ExportsAndImportsOverlays_RemappingImportedMediaAssetIds()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string tempRoot = CreateTempDirectory();
        try
        {
            using TestSqliteContextFactory factory = new();
            (_, Guid sourceWs) = await factory.SeedWorkspaceAsync(ct);
            (_, Guid targetWs) = await factory.SeedWorkspaceAsync(ct);
            FakeTimeProvider timeProvider = new(new DateTimeOffset(2026, 12, 1, 12, 0, 0, TimeSpan.Zero));
            using TestHarness harness = CreateHarness(factory, timeProvider, tempRoot);

            MediaUploadResult upload = await harness.MediaService.UploadAsync(
                new MediaUploadRequest(sourceWs, "alerts/sparkle.png", "Sparkle", "image/png", new MemoryStream(CreatePngPayload(112, 96, 96))),
                ct);
            _ = upload.Succeeded.Should().BeTrue();
            Guid sourceAssetId = upload.Asset!.Id;

            OverlaySaveResult createdOverlay = await harness.OverlayService.CreateAsync(
                new OverlayCreateRequest(
                    sourceWs,
                    "Archived Overlay",
                    Slug: "archived-overlay",
                    EditorReferenceAssetId: sourceAssetId,
                    CustomCss: $".bg {{ background-image: url(/api/workspaces/{sourceWs:D}/vfs/media/{sourceAssetId:D}/content); }}",
                    Definition: new OverlayDefinitionDocument
                    {
                        Components =
                        [
                            new OverlayComponentDefinition
                            {
                                Id = Guid.CreateVersion7(),
                                ComponentType = "alert_box",
                                Name = "Alert",
                                ConfigJson = $"{{\"defaultMediaAssetId\":\"{sourceAssetId:D}\"}}",
                                Variations =
                                [
                                    new OverlayVariationRule
                                    {
                                        Id = Guid.CreateVersion7(),
                                        Name = "Follow",
                                        TriggerEventType = "follow",
                                        MediaAssetId = sourceAssetId,
                                    },
                                ],
                            },
                        ],
                    }),
                ct);
            _ = createdOverlay.Succeeded.Should().BeTrue();

            WorkspacePortableArchiveService archiveService = new(
                factory,
                timeProvider,
                harness.BlobStore,
                harness.PermissionStore,
                harness.SettingsService);

            using MemoryStream ms = new();
            await archiveService.ExportWorkspaceZipAsync(sourceWs, ms, new WorkspaceBackupOptions { IncludeMediaAssets = true }, ct);
            ms.Position = 0;
            _ = await archiveService.ImportWorkspaceZipAsync(targetWs, ms, cancellationToken: ct);

            WorkspaceMediaAsset? targetAsset = await harness.MediaService.GetByPathAsync(targetWs, "alerts/sparkle.png", ct);
            _ = targetAsset.Should().NotBeNull();
            _ = targetAsset!.Id.Should().NotBe(sourceAssetId);

            WorkspaceOverlay? importedOverlay = await harness.OverlayService.GetBySlugAsync(targetWs, "archived-overlay", ct);
            _ = importedOverlay.Should().NotBeNull();
            _ = importedOverlay!.EditorReferenceAssetId.Should().Be(targetAsset.Id);
            _ = importedOverlay.CustomCss.Should().Contain($"/api/workspaces/{targetWs:D}/vfs/media/{targetAsset.Id:D}/content");

            OverlayDefinitionDocument importedDoc = OverlayJson.DeserializeDefinition(importedOverlay.DefinitionJson);
            _ = importedDoc.Components.Should().ContainSingle();
            _ = importedDoc.Components[0].ConfigJson.Should().Contain(targetAsset.Id.ToString("D"));
            _ = importedDoc.Components[0].Variations[0].MediaAssetId.Should().Be(targetAsset.Id);

            // Live reference tracker on target workspace must now protect the remapped target media asset.
            IReadOnlyList<OverlayMediaReference> refs = await harness.OverlayService.GetReferencingOverlaysAsync(targetWs, targetAsset.Id, ct);
            _ = refs.Should().ContainSingle(r => r.OverlayId == importedOverlay.Id && r.OverlayName == "Archived Overlay");
        }
        finally
        {
            TryDeleteDirectory(tempRoot);
        }
    }

    #endregion

    /// <summary>
    /// Creates an isolated test harness wiring <see cref="WorkspaceOverlayService"/>, <see cref="IPermissionService"/>, and optional media storage.
    /// </summary>
    private static TestHarness CreateHarness(
        TestSqliteContextFactory factory,
        FakeTimeProvider timeProvider,
        string? mediaRoot = null)
    {
        ServiceCollection services = new();
        _ = services.AddLogging();
        _ = services.AddHybridCache();
        _ = services.AddSingleton<TimeProvider>(timeProvider);
        _ = services.AddSingleton<IEventBus, InMemoryEventBus>();
        _ = services.AddSingleton<IDbContextFactory<StreamActionsDbContext>>(factory);
        _ = services.AddSingleton<IPermissionRegistry, PermissionRegistry>();
        _ = services.AddSingleton<IPermissionStore, PermissionStore>();
        _ = services.AddScoped<IPermissionService, PermissionService>();
        _ = services.AddSingleton<InstanceSettingsService>();
        _ = services.AddSingleton<IInstanceSettingsService>(static sp => sp.GetRequiredService<InstanceSettingsService>());
        _ = services.AddSingleton<OverlayCssSanitizer>();
        _ = services.AddSingleton<OverlayTemplateRenderer>();
        _ = services.AddSingleton<IOverlayComponentProvider, BuiltInOverlayComponentProvider>();
        _ = services.AddSingleton<IOverlayComponentCatalog, OverlayComponentCatalog>();
        _ = services.AddSingleton<WorkspaceOverlayService>();
        _ = services.AddSingleton<IOverlayMediaReferenceTracker>(static sp => sp.GetRequiredService<WorkspaceOverlayService>());

        if (!string.IsNullOrEmpty(mediaRoot))
        {
            IOptions<BootstrapOptions> opts = Options.Create(new BootstrapOptions
            {
                Paths = new PathBootstrapOptions { DataDir = mediaRoot },
            });
            _ = services.AddSingleton<IMediaBlobStore>(new LocalFileSystemMediaBlobStore(opts));
            _ = services.AddSingleton<WorkspaceMediaAssetService>();
        }

        ServiceProvider provider = services.BuildServiceProvider(validateScopes: true);
        return new TestHarness(provider);
    }

    /// <summary>
    /// Builds a valid minimal PNG payload with IHDR width/height metadata.
    /// </summary>
    private static byte[] CreatePngPayload(int totalBytes, int width, int height)
    {
        byte[] data = new byte[Math.Max(totalBytes, 32)];
        byte[] header = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x00, 0x00, 0x00, 0x0D, 0x49, 0x48, 0x44, 0x52];
        Buffer.BlockCopy(header, 0, data, 0, header.Length);
        BinaryPrimitives.WriteInt32BigEndian(data.AsSpan(16, 4), width);
        BinaryPrimitives.WriteInt32BigEndian(data.AsSpan(20, 4), height);
        return data;
    }

    /// <summary>
    /// Creates an isolated temporary directory path.
    /// </summary>
    private static string CreateTempDirectory()
    {
        string path = Path.Combine(Path.GetTempPath(), $"sa-overlay-test-{Guid.NewGuid():N}");
        _ = Directory.CreateDirectory(path);
        return path;
    }

    /// <summary>
    /// Best-effort cleanup of a temporary directory.
    /// </summary>
    private static void TryDeleteDirectory(string path)
    {
        try
        {
            if (Directory.Exists(path))
            {
                Directory.Delete(path, recursive: true);
            }
        }
        catch (IOException)
        {
            // Best-effort cleanup.
        }
    }

    /// <summary>
    /// Disposable service provider wrapper for overlay integration tests.
    /// </summary>
    /// <param name="provider">The built DI service provider.</param>
    private sealed class TestHarness(ServiceProvider provider) : IDisposable
    {
        /// <summary>
        /// Gets the overlay service under test.
        /// </summary>
        public WorkspaceOverlayService OverlayService => provider.GetRequiredService<WorkspaceOverlayService>();

        /// <summary>
        /// Gets the permission store.
        /// </summary>
        public PermissionStore PermissionStore => (PermissionStore)provider.GetRequiredService<IPermissionStore>();

        /// <summary>
        /// Gets the instance settings service.
        /// </summary>
        public InstanceSettingsService SettingsService => provider.GetRequiredService<InstanceSettingsService>();

        /// <summary>
        /// Gets the media blob store.
        /// </summary>
        public IMediaBlobStore BlobStore => provider.GetRequiredService<IMediaBlobStore>();

        /// <summary>
        /// Gets the media asset service.
        /// </summary>
        public WorkspaceMediaAssetService MediaService => provider.GetRequiredService<WorkspaceMediaAssetService>();

        /// <inheritdoc/>
        public void Dispose() => provider.Dispose();
    }
}
