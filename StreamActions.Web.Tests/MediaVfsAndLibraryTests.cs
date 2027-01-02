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

using AngleSharp.Dom;
using Bunit;
using FluentAssertions;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using StreamActions.Core.Auth;
using StreamActions.Core.Configuration;
using StreamActions.Core.Entities.Auth;
using StreamActions.Core.Entities.Configuration;
using StreamActions.Core.Entities.Features;
using StreamActions.Core.Entities.Workspaces;
using StreamActions.Core.Overlays;
using StreamActions.Core.Workspaces;
using StreamActions.Web.Components.Pages;
using StreamActions.Web.Endpoints;
using StreamActions.Web.Navigation;
using StreamActions.Web.Security;
using System.Buffers.Binary;
using System.Diagnostics.CodeAnalysis;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using Xunit;
using XunitTestContext = Xunit.TestContext;

namespace StreamActions.Web.Tests;

/// <summary>
/// HTTP endpoint and bUnit UI tests for <see cref="MediaVfsEndpoints"/>, <see cref="MediaLibrary"/>,
/// opt-in media bundling on <see cref="WorkspaceBackup"/> / <see cref="WorkspaceExportEndpoints"/>,
/// and <see cref="ShellNavigationCatalog"/>.
/// </summary>
public sealed class MediaVfsAndLibraryTests
{
    #region MapMediaVfsEndpoints

    /// <summary>
    /// Verifies streaming multipart upload, format/quota status codes, hardened content headers (<c>nosniff</c>, <c>ETag</c>, <c>Cache-Control</c>),
    /// and reference-checked deletion on <see cref="MediaVfsEndpoints"/>.
    /// </summary>
    [Fact]
    [Trait("Member", "MapMediaVfsEndpoints")]
    public async Task MediaVfsEndpoints_EnforcesPermissionsQuotasHardenedHeadersAndForceDelete()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        string tempRoot = Path.Combine(Path.GetTempPath(), $"sa-web-media-{Guid.NewGuid():N}");
        try
        {
            Guid wsId = Guid.CreateVersion7();
            PanelUser user = new() { Id = Guid.CreateVersion7(), DisplayName = "MediaAdmin" };
            Workspace workspace = new()
            {
                Id = wsId,
                Name = "OverlayStudio",
                Slug = "overlay-studio",
                PrimaryPlatformId = "twitch",
            };
            AccessibleWorkspace accessible = new(workspace, IsOwner: false, Platforms: [], WorkspaceSessionAuthStatus.Ready);

            LocalFileSystemMediaBlobStore blobStore = new(Options.Create(new BootstrapOptions
            {
                Paths = new PathBootstrapOptions { DataDir = tempRoot },
            }));
            InMemoryMediaAssetService mediaService = new(blobStore)
            {
                MaxFileSizeBytes = 128,
                WorkspaceQuotaBytes = 200,
                GlobalQuotaBytes = 1024,
            };
            MutablePermissionService permissions = new();

            WebApplicationBuilder builder = WebApplication.CreateBuilder();
            _ = builder.WebHost.UseUrls("http://127.0.0.1:0");
            _ = builder.Services.AddAuthentication("TestScheme")
                .AddScheme<AuthenticationSchemeOptions, TestHeaderAuthHandler>("TestScheme", null);
            _ = builder.Services.AddAuthorization(static options =>
                options.AddPolicy(AuthClaims.PanelAuthenticatedPolicy, static policy =>
                    _ = policy.RequireAuthenticatedUser()));
            _ = builder.Services.AddSingleton<IWorkspaceSessionContext>(new FixedWorkspaceSessionContext(accessible));
            _ = builder.Services.AddSingleton<IPanelUserStore>(new FixedPanelUserStore(user));
            _ = builder.Services.AddSingleton<IWorkspaceAccessService>(new FixedWorkspaceAccessService(accessible));
            _ = builder.Services.AddSingleton<IPermissionService>(permissions);
            _ = builder.Services.AddSingleton<IMediaBlobStore>(blobStore);
            _ = builder.Services.AddSingleton<IWorkspaceMediaAssetService>(mediaService);

            WebApplication app = builder.Build();
            _ = app.UseAuthentication();
            _ = app.UseAuthorization();
            _ = app.MapMediaVfsEndpoints();

            await app.StartAsync(ct);
            try
            {
                Uri baseUri = new(app.Services.GetRequiredService<IServer>().Features
                    .Get<IServerAddressesFeature>()!
                    .Addresses
                    .First());

                using HttpClient client = new() { BaseAddress = baseUri };
                client.DefaultRequestHeaders.Add("X-Test-UserId", user.Id.ToString("D"));

                byte[] validPng = CreatePngPayload(110, 320, 180);

                // 1. Denied without feature.overlays + feature.overlays.media_upload + ui.overlays.media.manage.
                permissions.Allow(BuiltInPermissionKeys.FeatureOverlays);
                permissions.Allow(BuiltInPermissionKeys.UiOverlaysMediaManage);
                HttpResponseMessage missingUploadFeatureResp = await PostMultipartMediaAsync(client, wsId, "alerts/a.png", "image/png", validPng, ct);
                _ = missingUploadFeatureResp.StatusCode.Should().Be(HttpStatusCode.Forbidden);

                // Grant feature.overlays.media_upload -> 201 Created.
                permissions.Allow(BuiltInPermissionKeys.FeatureOverlaysMediaUpload);
                HttpResponseMessage createdResp = await PostMultipartMediaAsync(client, wsId, "alerts/a.png", "image/png", validPng, ct);
                _ = createdResp.StatusCode.Should().Be(HttpStatusCode.Created);

                using JsonDocument createdJson = JsonDocument.Parse(await createdResp.Content.ReadAsStringAsync(ct));
                Guid assetId = createdJson.RootElement.GetProperty("id").GetGuid();
                string sha256 = createdJson.RootElement.GetProperty("sha256").GetString()!;

                // 2. Reject raw SVG -> 400 Bad Request.
                byte[] svgPayload = Encoding.UTF8.GetBytes("<svg xmlns=\"http://www.w3.org/2000/svg\"></svg>");
                HttpResponseMessage svgResp = await PostMultipartMediaAsync(client, wsId, "alerts/evil.svg", "image/svg+xml", svgPayload, ct);
                _ = svgResp.StatusCode.Should().Be(HttpStatusCode.BadRequest);

                // 3. Reject oversized payload -> 413 Payload Too Large.
                byte[] oversizedPng = CreatePngPayload(160, 100, 100);
                HttpResponseMessage tooLargeResp = await PostMultipartMediaAsync(client, wsId, "alerts/big.png", "image/png", oversizedPng, ct);
                _ = tooLargeResp.StatusCode.Should().Be(HttpStatusCode.RequestEntityTooLarge);

                // 4. Reject workspace quota exceeded -> 409 Conflict.
                byte[] secondPng = CreatePngPayload(110, 640, 360);
                HttpResponseMessage quotaResp = await PostMultipartMediaAsync(client, wsId, "alerts/b.png", "image/png", secondPng, ct);
                _ = quotaResp.StatusCode.Should().Be(HttpStatusCode.Conflict);

                // 5. GET list returns 1 asset.
                HttpResponseMessage listResp = await client.GetAsync(new Uri($"/api/workspaces/{wsId:D}/vfs/media", UriKind.Relative), ct);
                _ = listResp.StatusCode.Should().Be(HttpStatusCode.OK);
                using JsonDocument listJson = JsonDocument.Parse(await listResp.Content.ReadAsStringAsync(ct));
                _ = listJson.RootElement.GetProperty("assets").GetArrayLength().Should().Be(1);

                // 6. GET content returns X-Content-Type-Options: nosniff, ETag, Cache-Control, and 304 on If-None-Match.
                HttpResponseMessage contentResp = await client.GetAsync(
                    new Uri($"/api/workspaces/{wsId:D}/vfs/media/{assetId:D}/content", UriKind.Relative), ct);
                _ = contentResp.StatusCode.Should().Be(HttpStatusCode.OK);
                _ = contentResp.Content.Headers.ContentType!.MediaType.Should().Be("image/png");
                _ = contentResp.Headers.TryGetValues("X-Content-Type-Options", out IEnumerable<string>? nosniffValues).Should().BeTrue();
                _ = nosniffValues!.Should().Contain("nosniff");
                _ = contentResp.Headers.ETag!.Tag.Should().Be($"\"{sha256}\"");
                _ = contentResp.Headers.CacheControl!.Private.Should().BeTrue();
                _ = contentResp.Headers.CacheControl.MaxAge.Should().Be(TimeSpan.FromSeconds(31536000));
                _ = (await contentResp.Content.ReadAsByteArrayAsync(ct)).Should().Equal(validPng);

                using HttpRequestMessage etagReq = new(
                    HttpMethod.Get,
                    new Uri($"/api/workspaces/{wsId:D}/vfs/media/{assetId:D}/content", UriKind.Relative));
                etagReq.Headers.IfNoneMatch.Add(new EntityTagHeaderValue($"\"{sha256}\""));
                HttpResponseMessage notModifiedResp = await client.SendAsync(etagReq, ct);
                _ = notModifiedResp.StatusCode.Should().Be(HttpStatusCode.NotModified);

                // 7. DELETE blocked with 409 when referenced; succeeds with ?force=true.
                mediaService.OverlayReferences[assetId] = [new OverlayMediaReference(Guid.CreateVersion7(), "Main Alert Overlay")];
                HttpResponseMessage blockedDelete = await client.DeleteAsync(
                    new Uri($"/api/workspaces/{wsId:D}/vfs/media/{assetId:D}", UriKind.Relative), ct);
                _ = blockedDelete.StatusCode.Should().Be(HttpStatusCode.Conflict);
                using JsonDocument conflictJson = JsonDocument.Parse(await blockedDelete.Content.ReadAsStringAsync(ct));
                _ = conflictJson.RootElement.GetProperty("referencingOverlays").GetArrayLength().Should().Be(1);

                HttpResponseMessage forcedDelete = await client.DeleteAsync(
                    new Uri($"/api/workspaces/{wsId:D}/vfs/media/{assetId:D}?force=true", UriKind.Relative), ct);
                _ = forcedDelete.StatusCode.Should().Be(HttpStatusCode.OK);
            }
            finally
            {
                await app.StopAsync(ct);
                await app.DisposeAsync();
            }
        }
        finally
        {
            if (Directory.Exists(tempRoot))
            {
                Directory.Delete(tempRoot, recursive: true);
            }
        }
    }

    #endregion

    #region MapWorkspaceExportEndpoints

    /// <summary>
    /// Verifies that <c>POST /workspace/backup/jobs</c> forwards the opt-in <c>includeMediaAssets</c> option.
    /// </summary>
    [Fact]
    [Trait("Member", "MapWorkspaceExportEndpoints")]
    public async Task WorkspaceBackupExportEndpoint_ForwardsOptInIncludeMediaAssetsParameter()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        Guid wsId = Guid.CreateVersion7();
        PanelUser user = new() { Id = Guid.CreateVersion7(), DisplayName = "BackupOwner" };
        Workspace workspace = new()
        {
            Id = wsId,
            Name = "BackupStudio",
            Slug = "backup-studio",
            PrimaryPlatformId = "twitch",
        };
        AccessibleWorkspace accessible = new(workspace, IsOwner: true, Platforms: [], WorkspaceSessionAuthStatus.Ready);
        CapturingWorkspaceBackupService backupService = new();
        MutablePermissionService permissions = new();
        permissions.Allow(BuiltInPermissionKeys.UiWorkspaceBackup);

        WebApplicationBuilder builder = WebApplication.CreateBuilder();
        _ = builder.WebHost.UseUrls("http://127.0.0.1:0");
        _ = builder.Services.AddAuthentication("TestScheme")
            .AddScheme<AuthenticationSchemeOptions, TestHeaderAuthHandler>("TestScheme", null);
        _ = builder.Services.AddAuthorization(static options =>
            options.AddPolicy(AuthClaims.PanelAuthenticatedPolicy, static policy =>
                _ = policy.RequireAuthenticatedUser()));
        _ = builder.Services.AddAntiforgery();
        _ = builder.Services.AddSingleton<IWorkspaceSessionContext>(new FixedWorkspaceSessionContext(accessible));
        _ = builder.Services.AddSingleton<IPanelUserStore>(new FixedPanelUserStore(user));
        _ = builder.Services.AddSingleton<IWorkspaceAccessService>(new FixedWorkspaceAccessService(accessible));
        _ = builder.Services.AddSingleton<IPermissionService>(permissions);
        _ = builder.Services.AddSingleton<IWorkspaceBackupService>(backupService);

        WebApplication app = builder.Build();
        _ = app.UseAuthentication();
        _ = app.UseAuthorization();
        _ = app.UseAntiforgery();
        _ = app.MapGet("/__af", (IAntiforgery antiforgery, HttpContext ctx) =>
        {
            AntiforgeryTokenSet tokens = antiforgery.GetAndStoreTokens(ctx);
            return Results.Ok(new { token = tokens.RequestToken });
        });
        _ = app.MapWorkspaceExportEndpoints();

        await app.StartAsync(ct);
        try
        {
            Uri baseUri = new(app.Services.GetRequiredService<IServer>().Features
                .Get<IServerAddressesFeature>()!
                .Addresses
                .First());

            CookieContainer cookies = new();
            using HttpClientHandler handler = new() { CookieContainer = cookies, CheckCertificateRevocationList = true };
            using HttpClient client = new(handler) { BaseAddress = baseUri };
            client.DefaultRequestHeaders.Add("X-Test-UserId", user.Id.ToString("D"));

            using JsonDocument afDoc = JsonDocument.Parse(
                await client.GetStringAsync(new Uri("/__af", UriKind.Relative), ct));
            string afToken = afDoc.RootElement.GetProperty("token").GetString()!;

            using HttpRequestMessage defaultReq = new(HttpMethod.Post, "/workspace/backup/jobs");
            defaultReq.Headers.Add("RequestVerificationToken", afToken);
            defaultReq.Content = new StringContent("{}", Encoding.UTF8, "application/json");
            HttpResponseMessage defaultResp = await client.SendAsync(defaultReq, ct);
            _ = defaultResp.StatusCode.Should().Be(HttpStatusCode.Accepted);

            using HttpRequestMessage optInReq = new(HttpMethod.Post, "/workspace/backup/jobs");
            optInReq.Headers.Add("RequestVerificationToken", afToken);
            optInReq.Content = new StringContent("{\"includeMediaAssets\":true}", Encoding.UTF8, "application/json");
            HttpResponseMessage optInResp = await client.SendAsync(optInReq, ct);
            _ = optInResp.StatusCode.Should().Be(HttpStatusCode.Accepted);

            _ = backupService.RequestedIncludeMediaFlags.Should().Equal(false, true);
        }
        finally
        {
            await app.StopAsync(ct);
            await app.DisposeAsync();
        }
    }

    #endregion

    #region MediaLibrary

    /// <summary>
    /// Verifies that <see cref="MediaLibrary"/> renders the gallery and quota bar, and shows the stacked reference deletion modal on referenced assets.
    /// </summary>
    [Fact]
    [Trait("Member", "MediaLibrary")]
    public async Task MediaLibrary_RendersGalleryAndStackedReferenceWarningModal()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        string tempRoot = Path.Combine(Path.GetTempPath(), $"sa-bunit-media-{Guid.NewGuid():N}");
        try
        {
            Guid wsId = Guid.CreateVersion7();
            Workspace workspace = new()
            {
                Id = wsId,
                Name = "MediaUiStudio",
                Slug = "media-ui-studio",
                PrimaryPlatformId = "twitch",
            };
            AccessibleWorkspace accessible = new(workspace, IsOwner: true, Platforms: [], WorkspaceSessionAuthStatus.Ready);
            LocalFileSystemMediaBlobStore blobStore = new(Options.Create(new BootstrapOptions
            {
                Paths = new PathBootstrapOptions { DataDir = tempRoot },
            }));
            InMemoryMediaAssetService mediaService = new(blobStore);
            byte[] png = CreatePngPayload(96, 128, 72);
            MediaUploadResult uploaded = await mediaService.UploadAsync(
                new MediaUploadRequest(wsId, "alerts/badge.png", "Badge Graphic", "image/png", new MemoryStream(png)),
                ct);
            Guid assetId = uploaded.Asset!.Id;
            mediaService.OverlayReferences[assetId] = [new OverlayMediaReference(Guid.CreateVersion7(), "Main Stream Overlay")];

            MutablePermissionService permissions = new();
            permissions.Allow(BuiltInPermissionKeys.FeatureOverlays);
            permissions.Allow(BuiltInPermissionKeys.FeatureOverlaysMediaUpload);
            permissions.Allow(BuiltInPermissionKeys.UiOverlaysMediaManage);

            using BunitContext ctx = new();
            _ = ctx.Services.AddSingleton<IWorkspaceSessionContext>(new FixedWorkspaceSessionContext(accessible));
            _ = ctx.Services.AddSingleton<IPermissionService>(permissions);
            _ = ctx.Services.AddSingleton<IWorkspaceMediaAssetService>(mediaService);
            _ = ctx.Services.AddSingleton<AuthenticationStateProvider>(new FixedAuthStateProvider("Owner"));

            IRenderedComponent<MediaLibrary> cut = ctx.Render<MediaLibrary>();

            cut.WaitForAssertion(() =>
            {
                _ = cut.Find("[data-media-quota-card='true']").Should().NotBeNull();
                _ = cut.Find("[data-media-asset-card='alerts/badge.png']").Should().NotBeNull();
                _ = cut.Find("[data-media-open-upload='true']").Should().NotBeNull();
            });

            // Open upload sheet.
            await cut.Find("[data-media-open-upload='true']").ClickAsync();
            _ = cut.Find("[data-media-upload-modal='true']").Should().NotBeNull();

            // Click delete -> opens stacked reference warning modal.
            await cut.Find($"[data-media-delete-asset='{assetId}']").ClickAsync();
            cut.WaitForAssertion(() =>
            {
                IElement modal = cut.Find("[data-media-delete-warning-modal='true']");
                _ = modal.TextContent.Should().Contain("Main Stream Overlay");
            });

            // Click Confirm Force Delete -> deletes asset and clears modal.
            await cut.Find("[data-media-confirm-force-delete='true']").ClickAsync();
            cut.WaitForAssertion(() =>
            {
                _ = cut.FindAll("[data-media-delete-warning-modal='true']").Should().BeEmpty();
                _ = cut.Find("[data-media-empty='true']").Should().NotBeNull();
            });
        }
        finally
        {
            if (Directory.Exists(tempRoot))
            {
                Directory.Delete(tempRoot, recursive: true);
            }
        }
    }

    /// <summary>
    /// Verifies that <see cref="WorkspaceBackup"/> defaults opt-in media bundling to unchecked and forwards it when creating a backup job.
    /// </summary>
    [Fact]
    [Trait("Member", "WorkspaceBackup")]
    public async Task WorkspaceBackup_MediaCheckbox_DefaultsUncheckedAndUpdatesDownloadHref()
    {
        Guid wsId = Guid.CreateVersion7();
        Workspace workspace = new()
        {
            Id = wsId,
            Name = "BackupUiStudio",
            Slug = "backup-ui-studio",
            PrimaryPlatformId = "twitch",
        };
        AccessibleWorkspace accessible = new(workspace, IsOwner: true, Platforms: [], WorkspaceSessionAuthStatus.Ready);
        CapturingWorkspaceBackupService backupService = new();

        using BunitContext ctx = new();
        _ = ctx.Services.AddSingleton<IWorkspaceSessionContext>(new FixedWorkspaceSessionContext(accessible));
        _ = ctx.Services.AddSingleton<AuthenticationStateProvider>(new FixedAuthStateProvider("Owner"));
        _ = ctx.Services.AddSingleton<IWorkspaceBackupService>(backupService);
        _ = ctx.Services.AddSingleton<TimeProvider>(TimeProvider.System);
        _ = ctx.Services.AddSingleton<IMfaPolicyService>(new OptionalMfaPolicyService());

        IRenderedComponent<WorkspaceBackup> cut = ctx.Render<WorkspaceBackup>();

        cut.WaitForAssertion(() =>
        {
            IElement checkbox = cut.Find("[data-backup-include-media='true']");
            _ = checkbox.HasAttribute("checked").Should().BeFalse();
        });

        await cut.Find("[data-backup-include-media='true']").ChangeAsync(true);
        await cut.Find("[data-backup-create-button='true']").ClickAsync();

        _ = backupService.RequestedIncludeMediaFlags.Should().Equal(true);
    }

    /// <summary>
    /// Verifies that <see cref="ShellNavigationCatalog"/> exposes the Overlays category with the Media Library route.
    /// </summary>
    [Fact]
    [Trait("Member", "ShellNavigationCatalog")]
    public void ShellNavigationCatalog_IncludesOverlaysMediaLibraryRoute()
    {
        UiNavCategory overlays = ShellNavigationCatalog.CoreCategories.Should()
            .ContainSingle(static c => c.Id == "overlays")
            .Which;

        _ = overlays.Items.Should().Contain(static i =>
            i.Route == "/overlays/media"
            && i.RequiredPermission == BuiltInPermissionKeys.UiOverlaysMediaManage);
    }

    #endregion

    /// <summary>
    /// Sends a streaming multipart upload request to <c>/api/workspaces/{wsId}/vfs/media</c>.
    /// </summary>
    private static async Task<HttpResponseMessage> PostMultipartMediaAsync(
        HttpClient client,
        Guid workspaceId,
        string vfsPath,
        string declaredMime,
        byte[] contentBytes,
        CancellationToken ct)
    {
        using MultipartFormDataContent form = new();
        using StringContent pathContent = new(vfsPath);
        form.Add(pathContent, "vfsPath");
        using ByteArrayContent fileContent = new(contentBytes);
        fileContent.Headers.ContentType = new MediaTypeHeaderValue(declaredMime);
        form.Add(fileContent, "file", Path.GetFileName(vfsPath));

        return await client.PostAsync(new Uri($"/api/workspaces/{workspaceId:D}/vfs/media", UriKind.Relative), form, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// Builds a PNG byte payload of the requested length.
    /// </summary>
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
    /// In-memory <see cref="IWorkspaceMediaAssetService"/> backed by <see cref="IMediaBlobStore"/> for endpoint and bUnit tests.
    /// </summary>
    private sealed class InMemoryMediaAssetService(IMediaBlobStore blobStore) : IWorkspaceMediaAssetService
    {
        /// <summary>
        /// Stored media asset entities.
        /// </summary>
        private readonly List<WorkspaceMediaAsset> _assets = [];

        /// <summary>
        /// Gets or sets the configured single-file limit in bytes.
        /// </summary>
        public long MaxFileSizeBytes { get; set; } = WorkspaceResourceQuotas.DefaultMaxMediaFileSizeBytes;

        /// <summary>
        /// Gets or sets the configured workspace storage quota in bytes.
        /// </summary>
        public long WorkspaceQuotaBytes { get; set; } = WorkspaceResourceQuotas.DefaultMaxWorkspaceMediaStorageBytes;

        /// <summary>
        /// Gets or sets the configured global storage quota in bytes.
        /// </summary>
        public long GlobalQuotaBytes { get; set; } = 5L * 1024L * 1024L * 1024L;

        /// <summary>
        /// Gets overlay references keyed by media asset identifier.
        /// </summary>
        public Dictionary<Guid, IReadOnlyList<OverlayMediaReference>> OverlayReferences { get; } = [];

        /// <inheritdoc />
        public ValueTask<IReadOnlyList<WorkspaceMediaAsset>> ListAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<WorkspaceMediaAsset>>([.. this._assets.Where(a => a.WorkspaceId == workspaceId).OrderBy(static a => a.VfsPath)]);

        /// <inheritdoc />
        public ValueTask<WorkspaceMediaAsset?> GetByIdAsync(Guid workspaceId, Guid assetId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._assets.FirstOrDefault(a => a.WorkspaceId == workspaceId && a.Id == assetId));

        /// <inheritdoc />
        public ValueTask<WorkspaceMediaAsset?> GetByPathAsync(Guid workspaceId, string vfsPath, CancellationToken cancellationToken = default)
        {
            MediaVfsPathValidationResult path = MediaVfsPathNormalizer.ValidateAndNormalize(vfsPath);
            return ValueTask.FromResult(path.IsValid
                ? this._assets.FirstOrDefault(a => a.WorkspaceId == workspaceId && a.VfsPath == path.NormalizedPath)
                : null);
        }

        /// <inheritdoc />
        public ValueTask<WorkspaceMediaStorageSummary> GetStorageSummaryAsync(Guid workspaceId, CancellationToken cancellationToken = default)
        {
            long wsUsed = this._assets.Where(a => a.WorkspaceId == workspaceId).DistinctBy(static a => a.Sha256).Sum(static a => a.SizeBytes);
            long globalUsed = this._assets.DistinctBy(static a => (a.WorkspaceId, a.Sha256)).Sum(static a => a.SizeBytes);
            int count = this._assets.Count(a => a.WorkspaceId == workspaceId);
            return ValueTask.FromResult(new WorkspaceMediaStorageSummary(
                wsUsed,
                this.WorkspaceQuotaBytes,
                this.MaxFileSizeBytes,
                globalUsed,
                this.GlobalQuotaBytes,
                count));
        }

        /// <inheritdoc />
        public async ValueTask<MediaUploadResult> UploadAsync(MediaUploadRequest request, CancellationToken cancellationToken = default)
        {
            MediaVfsPathValidationResult pathResult = MediaVfsPathNormalizer.ValidateAndNormalize(request.VfsPath);
            if (!pathResult.IsValid)
            {
                return new MediaUploadResult(false, MediaUploadStatus.InvalidPath, FailureReason: pathResult.ErrorReason);
            }

            using MemoryStream ms = new();
            await request.Content.CopyToAsync(ms, cancellationToken).ConfigureAwait(false);
            byte[] bytes = ms.ToArray();

            if (bytes.LongLength > this.MaxFileSizeBytes)
            {
                return new MediaUploadResult(false, MediaUploadStatus.FileTooLarge, FailureReason: "Exceeds max file size.");
            }

            MediaSniffResult sniff = MediaFormatSniffer.Sniff(bytes, request.DeclaredMimeType);
            if (!sniff.IsValid || string.IsNullOrEmpty(sniff.MimeType))
            {
                return new MediaUploadResult(false, MediaUploadStatus.InvalidFormat, FailureReason: sniff.FailureReason);
            }

            if (this._assets.Any(a => a.WorkspaceId == request.WorkspaceId && a.VfsPath == pathResult.NormalizedPath))
            {
                return new MediaUploadResult(false, MediaUploadStatus.DuplicatePath, FailureReason: "Duplicate path.");
            }

            string sha256 = Convert.ToHexStringLower(SHA256.HashData(bytes));
            bool dedup = this._assets.Any(a => a.WorkspaceId == request.WorkspaceId && a.Sha256 == sha256);
            long delta = dedup ? 0L : bytes.LongLength;

            WorkspaceMediaStorageSummary summary = await this.GetStorageSummaryAsync(request.WorkspaceId, cancellationToken).ConfigureAwait(false);
            if (summary.UsedBytes + delta > this.WorkspaceQuotaBytes)
            {
                return new MediaUploadResult(false, MediaUploadStatus.WorkspaceQuotaExceeded, FailureReason: "Workspace quota exceeded.");
            }

            if (summary.GlobalUsedBytes + delta > this.GlobalQuotaBytes)
            {
                return new MediaUploadResult(false, MediaUploadStatus.GlobalQuotaExceeded, FailureReason: "Global quota exceeded.");
            }

            if (!dedup)
            {
                ms.Position = 0;
                await blobStore.WriteIfMissingAsync(request.WorkspaceId, sha256, ms, cancellationToken).ConfigureAwait(false);
            }

            WorkspaceMediaAsset entity = new()
            {
                Id = Guid.CreateVersion7(),
                WorkspaceId = request.WorkspaceId,
                VfsPath = pathResult.NormalizedPath,
                DisplayName = string.IsNullOrWhiteSpace(request.DisplayName) ? Path.GetFileName(pathResult.NormalizedPath) : request.DisplayName.Trim(),
                MimeType = sniff.MimeType,
                SizeBytes = bytes.LongLength,
                Sha256 = sha256,
                Width = sniff.Width,
                Height = sniff.Height,
                CreatedAtUtc = DateTimeOffset.UtcNow,
            };
            this._assets.Add(entity);
            return new MediaUploadResult(true, MediaUploadStatus.Succeeded, entity, Deduplicated: dedup);
        }

        /// <inheritdoc />
        public async ValueTask<MediaDeleteResult> DeleteAsync(Guid workspaceId, Guid assetId, bool force = false, CancellationToken cancellationToken = default)
        {
            WorkspaceMediaAsset? asset = this._assets.FirstOrDefault(a => a.WorkspaceId == workspaceId && a.Id == assetId);
            if (asset is null)
            {
                return new MediaDeleteResult(false, MediaDeleteStatus.NotFound, []);
            }

            IReadOnlyList<OverlayMediaReference> refs = this.OverlayReferences.TryGetValue(assetId, out IReadOnlyList<OverlayMediaReference>? found)
                ? found
                : [];
            if (refs.Count > 0 && !force)
            {
                return new MediaDeleteResult(false, MediaDeleteStatus.ReferencedByOverlays, refs, FailureReason: "Referenced by overlays.");
            }

            _ = this._assets.Remove(asset);
            bool stillUsed = this._assets.Any(a => a.WorkspaceId == workspaceId && a.Sha256 == asset.Sha256);
            bool blobDeleted = !stillUsed && await blobStore.DeleteIfUnusedAsync(workspaceId, asset.Sha256, cancellationToken).ConfigureAwait(false);
            return new MediaDeleteResult(true, MediaDeleteStatus.Deleted, refs, blobDeleted);
        }
    }

    /// <summary>
    /// Authentication handler reading <c>X-Test-UserId</c> header for endpoint integration tests.
    /// </summary>
    [SuppressMessage("Performance", "CA1812:Avoid uninstantiated internal classes", Justification = "Instantiated via ASP.NET Core authentication scheme registration.")]
    private sealed class TestHeaderAuthHandler(
        IOptionsMonitor<AuthenticationSchemeOptions> options,
        ILoggerFactory logger,
        UrlEncoder encoder)
        : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        /// <inheritdoc />
        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            string? userId = this.Request.Headers["X-Test-UserId"].FirstOrDefault();
            if (string.IsNullOrWhiteSpace(userId))
            {
                return Task.FromResult(AuthenticateResult.NoResult());
            }

            ClaimsIdentity identity = new(
                [
                    new Claim(ClaimTypes.NameIdentifier, userId),
                    new Claim(ClaimTypes.Name, "TestUser"),
                ],
                "TestScheme");
            return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), "TestScheme")));
        }
    }

    /// <summary>
    /// Fixed workspace session context for tests.
    /// </summary>
    private sealed class FixedWorkspaceSessionContext(AccessibleWorkspace accessible) : IWorkspaceSessionContext
    {
        /// <inheritdoc />
        public Guid? ActiveWorkspaceId => accessible.Workspace.Id;

        /// <inheritdoc />
        public AccessibleWorkspace? ActiveWorkspace => accessible;

        /// <inheritdoc />
        public IReadOnlyList<AccessibleWorkspace> AccessibleWorkspaces => [accessible];

        /// <inheritdoc />
        public event EventHandler? WorkspaceChanged
        {
            add { }
            remove { }
        }

        /// <inheritdoc />
        public ValueTask InitializeAsync(CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc />
        public ValueTask<bool> SelectWorkspaceAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(accessible.Workspace.Id == workspaceId);

        /// <inheritdoc />
        public ValueTask RefreshAsync(CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
    }

    /// <summary>
    /// Fixed panel user store for tests.
    /// </summary>
    private sealed class FixedPanelUserStore(PanelUser user) : IPanelUserStore
    {
        /// <inheritdoc />
        public ValueTask<bool> HasAnyUsersAsync(CancellationToken cancellationToken = default) => ValueTask.FromResult(true);

        /// <inheritdoc />
        public ValueTask<bool> HasRootUserAsync(CancellationToken cancellationToken = default) => ValueTask.FromResult(user.IsRoot);

        /// <inheritdoc />
        public ValueTask<PanelUser?> GetByIdAsync(Guid panelUserId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<PanelUser?>(panelUserId == user.Id ? user : null);

        /// <inheritdoc />
        public ValueTask<PanelUser?> GetByLoginIdentityAsync(string providerId, string providerUserId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<PanelUser?>(null);

        /// <inheritdoc />
        public ValueTask<IReadOnlyList<UserLoginIdentity>> GetLoginIdentitiesAsync(Guid panelUserId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<UserLoginIdentity>>([]);

        /// <inheritdoc />
        public ValueTask<PanelUser> CreateUserAsync(PanelUser created, UserLoginIdentity? initialIdentity = null, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(created);

        /// <inheritdoc />
        public ValueTask<PanelUser> UpdateUserAsync(PanelUser updated, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(updated);

        /// <inheritdoc />
        public ValueTask<UserLoginIdentity> LinkLoginIdentityAsync(UserLoginIdentity identity, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(identity);

        /// <inheritdoc />
        public ValueTask<bool> UnlinkLoginIdentityAsync(Guid panelUserId, string providerId, string providerUserId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(false);

        /// <inheritdoc />
        public ValueTask<IReadOnlyList<PanelUser>> GetAllUsersAsync(CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<PanelUser>>([user]);

        /// <inheritdoc />
        public ValueTask<AccountLockoutState> RecordFailedAuthAttemptAsync(Guid userId, DateTimeOffset nowUtc, AccountLockoutPolicy policy, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(new AccountLockoutState(false, 0, null, 0));

        /// <inheritdoc />
        public ValueTask<bool> ClearLockoutAsync(Guid userId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(false);
    }

    /// <summary>
    /// Fixed workspace access service for tests.
    /// </summary>
    private sealed class FixedWorkspaceAccessService(AccessibleWorkspace accessible) : IWorkspaceAccessService
    {
        /// <inheritdoc />
        public ValueTask<bool> CanAccessWorkspaceAsync(
            Guid workspaceId,
            PanelUser user,
            IReadOnlyList<UserLoginIdentity> identities,
            IReadOnlyCollection<string>? oidcGroupClaims = null,
            string? authProvider = null,
            bool isMfaVerified = false,
            CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(accessible.Workspace.Id == workspaceId);

        /// <inheritdoc />
        public ValueTask<IReadOnlyList<AccessibleWorkspace>> GetAccessibleWorkspacesAsync(
            PanelUser user,
            IReadOnlyList<UserLoginIdentity> identities,
            IReadOnlyCollection<string>? oidcGroupClaims = null,
            string? currentAuthProvider = null,
            bool isMfaVerified = false,
            CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<AccessibleWorkspace>>([accessible]);

        /// <inheritdoc />
        public ValueTask<bool> HasPermissionInWorkspaceAsync(
            Guid workspaceId,
            PanelUser user,
            IReadOnlyList<UserLoginIdentity> identities,
            string permissionKey,
            IReadOnlyCollection<string>? oidcGroupClaims = null,
            CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(accessible.Workspace.Id == workspaceId);
    }

    /// <summary>
    /// Toggleable <see cref="IPermissionService"/> for permission tests.
    /// </summary>
    private sealed class MutablePermissionService : IPermissionService
    {
        /// <summary>
        /// Granted permission keys.
        /// </summary>
        private readonly HashSet<string> _allowed = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// Grants <paramref name="permissionKey"/>.
        /// </summary>
        public void Allow(string permissionKey) => _ = this._allowed.Add(permissionKey);

        /// <inheritdoc />
        public ValueTask<PermissionEvaluationResult> EvaluateAsync(
            Guid workspaceId,
            PlatformUserIdentity actor,
            string permissionKey,
            CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._allowed.Contains(permissionKey)
                ? new PermissionEvaluationResult(true, PermissionState.Allow, "Allowed")
                : new PermissionEvaluationResult(false, PermissionState.Inherit, "Denied"));

        /// <inheritdoc />
        public ValueTask<bool> IsAllowedAsync(
            Guid workspaceId,
            PlatformUserIdentity actor,
            string permissionKey,
            CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._allowed.Contains(permissionKey));

        /// <inheritdoc />
        public ValueTask<WorkspaceResourceQuotas> GetEffectiveResourceQuotasAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(WorkspaceResourceQuotas.DefaultBaseline);

        /// <inheritdoc />
        public ValueTask<PermissionAuditBreakdown> ExplainWorkspacePermissionAsync(Guid workspaceId, string permissionKey, bool viewerIsRootOrGlobalAdmin = false, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        /// <inheritdoc />
        public ValueTask<IReadOnlyList<PermissionAuditBreakdown>> ExplainWorkspacePermissionsAsync(Guid workspaceId, bool viewerIsRootOrGlobalAdmin = false, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<PermissionAuditBreakdown>>([]);

        /// <inheritdoc />
        public ValueTask<PermissionAuditBreakdown> ExplainUserPermissionAsync(Guid workspaceId, PlatformUserIdentity actor, string permissionKey, bool viewerIsRootOrGlobalAdmin = false, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        /// <inheritdoc />
        public ValueTask<IReadOnlyList<PermissionAuditBreakdown>> ExplainUserPermissionsAsync(Guid workspaceId, PlatformUserIdentity actor, bool viewerIsRootOrGlobalAdmin = false, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        /// <inheritdoc />
        public ValueTask InvalidateWorkspaceAsync(Guid workspaceId, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc />
        public ValueTask InvalidateGlobalAsync(CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
    }

    /// <summary>
    /// Capturing <see cref="IWorkspaceBackupService"/> tracking opt-in media bundling flags for managed backup jobs.
    /// </summary>
    private sealed class CapturingWorkspaceBackupService : IWorkspaceBackupService
    {
        /// <summary>
        /// Gets the captured <c>IncludeMediaAssets</c> flags.
        /// </summary>
        public List<bool> RequestedIncludeMediaFlags { get; } = [];

        /// <inheritdoc />
        public ValueTask<WorkspaceBackupRequestResult> RequestWorkspaceBackupAsync(
            Guid workspaceId,
            WorkspaceBackupOptions? options = null,
            Guid? initiatedByUserId = null,
            string? initiatedByDisplayName = null,
            bool bypassCooldown = false,
            bool isPersonalAccessToken = false,
            CancellationToken cancellationToken = default)
        {
            this.RequestedIncludeMediaFlags.Add(options?.IncludeMediaAssets ?? false);
            return ValueTask.FromResult(new WorkspaceBackupRequestResult(
                BackupJobCreateOutcome.Created,
                Job: new WorkspaceBackupJob
                {
                    Id = Guid.CreateVersion7(),
                    Scope = BackupArchiveScope.Workspace,
                    WorkspaceId = workspaceId,
                    Status = WorkspaceBackupJobStatus.Queued,
                    CreatedAtUtc = DateTimeOffset.UtcNow,
                }));
        }

        /// <inheritdoc />
        public ValueTask<WorkspaceBackupRequestResult> RequestGlobalBackupAsync(
            GlobalInstanceBackupOptions? options = null,
            Guid? initiatedByUserId = null,
            string? initiatedByDisplayName = null,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        /// <inheritdoc />
        public ValueTask<WorkspaceBackupJob?> GetJobAsync(Guid jobId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<WorkspaceBackupJob?>(null);

        /// <inheritdoc />
        public ValueTask<IReadOnlyList<WorkspaceBackupJob>> ListWorkspaceJobsAsync(Guid workspaceId, int limit = 50, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<WorkspaceBackupJob>>([]);

        /// <inheritdoc />
        public ValueTask<BackupJobPagedResult> ListAllJobsAsync(BackupJobQueryFilter filter, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(new BackupJobPagedResult([], 0));

        /// <inheritdoc />
        public ValueTask<BackupDownloadHandle?> OpenDownloadStreamAsync(Guid jobId, Guid? expectedWorkspaceId = null, Guid? actorUserId = null, string? actorDisplayName = null, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<BackupDownloadHandle?>(null);

        /// <inheritdoc />
        public ValueTask<bool> DeleteBackupAsync(Guid jobId, Guid? expectedWorkspaceId = null, Guid? actorUserId = null, string? actorDisplayName = null, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(false);

        /// <inheritdoc />
        public ValueTask<BackupStorageReport> GetStorageSummaryAsync(Guid? workspaceId = null, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(new BackupStorageReport(new BackupJobStorageSummary(0, 0, 0, 0, 0), null, 512L * 1024 * 1024, 4L * 1024 * 1024 * 1024, 3, 10, 24));

        /// <inheritdoc />
        public ValueTask RecordRestoreAuditAsync(BackupArchiveScope scope, Guid? workspaceId, Guid? actorUserId = null, string? actorDisplayName = null, string? sourceSummary = null, CancellationToken cancellationToken = default) =>
            ValueTask.CompletedTask;
    }

    /// <summary>
    /// Minimal <see cref="IMfaPolicyService"/> treating step-up MFA as optional in bUnit tests.
    /// </summary>
    private sealed class OptionalMfaPolicyService : IMfaPolicyService
    {
        /// <inheritdoc />
        public EffectiveMfaPolicy ComputeEffectivePolicy(InstanceSettings instanceSettings, Workspace? workspace = null) =>
            new(MfaMethodAvailability.Allowed, MfaMethodAvailability.Allowed, PanelLoginMfaRequirement.Optional, StepUpSudoPolicy.Optional);

        /// <inheritdoc />
        public ValueTask<EffectiveMfaPolicy> GetEffectivePolicyAsync(Guid? workspaceId = null, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(new EffectiveMfaPolicy(MfaMethodAvailability.Allowed, MfaMethodAvailability.Allowed, PanelLoginMfaRequirement.Optional, StepUpSudoPolicy.Optional));

        /// <inheritdoc />
        public ValueTask<EffectiveMfaPolicy> GetEffectivePolicyForUserAsync(PanelUser user, IReadOnlyList<UserLoginIdentity> identities, IReadOnlyCollection<string>? oidcGroupClaims = null, Guid? workspaceId = null, CancellationToken cancellationToken = default) =>
            this.GetEffectivePolicyAsync(workspaceId, cancellationToken);

        /// <inheritdoc />
        public ValueTask<bool> IsLoginMfaRequiredAsync(PanelUser user, IReadOnlyList<UserLoginIdentity> identities, IReadOnlyCollection<string>? oidcGroupClaims = null, Guid? workspaceId = null, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(false);
    }

    /// <summary>
    /// Fixed <see cref="AuthenticationStateProvider"/> for bUnit component tests.
    /// </summary>
    private sealed class FixedAuthStateProvider(string username) : AuthenticationStateProvider
    {
        /// <inheritdoc />
        public override Task<AuthenticationState> GetAuthenticationStateAsync()
        {
            ClaimsIdentity identity = new([new Claim(ClaimTypes.Name, username)], "TestAuth");
            return Task.FromResult(new AuthenticationState(new ClaimsPrincipal(identity)));
        }
    }
}
