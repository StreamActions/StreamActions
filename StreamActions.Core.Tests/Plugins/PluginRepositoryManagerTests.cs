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
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using StreamActions.Core.Commands;
using StreamActions.Core.Configuration;
using StreamActions.Core.Events;
using StreamActions.Core.Http;
using StreamActions.Core.Plugins;
using StreamActions.Core.Security;
using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using Xunit;

namespace StreamActions.Core.Tests.Plugins;

/// <summary>
/// Unit and integration tests for <see cref="PluginRepositoryManager"/> and <see cref="PluginTrustedKeyMirror"/>.
/// </summary>
public sealed class PluginRepositoryManagerTests
{
    private static readonly JsonSerializerOptions _jsonOptions = new(JsonSerializerDefaults.Web);

    #region StageInstallFromRepositoryAsync

    [Fact]
    [Trait("Member", "StageInstallFromRepositoryAsync")]
    public async Task StageInstallFromRepositoryAsyncDownloadsVerifiesAndStagesCompatibleSignedPackage()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string tempRoot = CreateTempDirectory();
        try
        {
            PluginSignatureService sigService = new(new StubPqcCapabilities());
            PluginSigningKeyPair keyPair = sigService.GenerateKeyPair(PluginSignatureAlgorithms.Es256);
            PluginSigningCredential credential = new(keyPair.KeyId, keyPair.Algorithm, keyPair.PrivateKeyPem);

            byte[] archiveV12 = CreateSamplePackageBytes("com.example.demo", "Demo Plugin", "1.2.0", "1.0.0", "Demo.dll");
            string shaV12 = Convert.ToHexStringLower(SHA256.HashData(archiveV12));
            PluginSignatureEnvelope pkgSigV12 = sigService.CreateSignedEnvelope(
                "com.example.demo",
                "1.2.0",
                shaV12,
                [credential],
                catalogUrl: "http://repo.example.com/index.json");

            byte[] archiveV20Incompatible = CreateSamplePackageBytes("com.example.demo", "Demo Plugin", "2.0.0", "2.0.0", "Demo.dll");

            PluginRepositoryIndex index = new(
                SchemaVersion: 1,
                RepositoryId: "official",
                Name: "Official Feed",
                GeneratedAtUtc: DateTimeOffset.UtcNow,
                Packages:
                [
                    new PluginRepositoryPackageEntry(
                        Id: "com.example.demo",
                        Name: "Demo Plugin",
                        Description: "Demo plugin package",
                        Author: "StreamActions",
                        Versions:
                        [
                            new PluginRepositoryVersionEntry(
                                Version: "1.2.0",
                                PluginApiVersion: "1.0.0",
                                DownloadUrl: "http://repo.example.com/packages/demo-1.2.0.saplugin",
                                SignatureUrl: "http://repo.example.com/packages/demo-1.2.0.saplugin.sig",
                                Sha256: shaV12),
                            new PluginRepositoryVersionEntry(
                                Version: "2.0.0",
                                PluginApiVersion: "2.0.0",
                                DownloadUrl: "http://repo.example.com/packages/demo-2.0.0.saplugin"),
                        ]),
                ]);

            byte[] indexBytes = JsonSerializer.SerializeToUtf8Bytes(index, _jsonOptions);
            string indexSha = Convert.ToHexStringLower(SHA256.HashData(indexBytes));
            PluginSignatureEnvelope indexSig = sigService.CreateSignedEnvelope(
                "official",
                "1.0.0",
                indexSha,
                [credential],
                catalogUrl: "http://repo.example.com/index.json");
            byte[] indexSigBytes = JsonSerializer.SerializeToUtf8Bytes(indexSig, _jsonOptions);
            byte[] pkgSigBytes = JsonSerializer.SerializeToUtf8Bytes(pkgSigV12, _jsonOptions);

            EphemeralKestrelServer server = await EphemeralKestrelServer.StartAsync(app =>
            {
                _ = app.MapGet("/index.json", () => Results.Bytes(indexBytes, "application/json"));
                _ = app.MapGet("/index.json.sig", () => Results.Bytes(indexSigBytes, "application/json"));
                _ = app.MapGet("/packages/demo-1.2.0.saplugin", () => Results.Bytes(archiveV12, "application/octet-stream"));
                _ = app.MapGet("/packages/demo-1.2.0.saplugin.sig", () => Results.Bytes(pkgSigBytes, "application/json"));
                _ = app.MapGet("/packages/demo-2.0.0.saplugin", () => Results.Bytes(archiveV20Incompatible, "application/octet-stream"));
            }, ct).ConfigureAwait(true);

            await using (server.ConfigureAwait(true))
            {
                using SafeExternalHttpClient httpClient = CreateTestHttpClient(server.Port);
                (PluginRepositoryManager manager, _, PluginTrustedKeyMirror mirror) = CreateManager(
                    tempRoot,
                    httpClient,
                    sigService,
                    allowInsecureHttpForTests: true);

                await manager.AddOrUpdateTrustedKeyAsync(
                    new PluginTrustedKey(keyPair.KeyId, "official-pub", keyPair.Algorithm, keyPair.PublicKeyPem),
                    ct);
                await manager.AddOrUpdateRepositoryAsync(
                    new PluginRepositorySource("official", "Official Feed", "http://repo.example.com/index.json"),
                    ct);

                PluginArchiveVerificationResult result = await manager.StageInstallFromRepositoryAsync(
                    "official",
                    "com.example.demo",
                    version: null,
                    cancellationToken: ct);

                _ = result.IsValid.Should().BeTrue();
                _ = result.Manifest.Should().NotBeNull();
                _ = result.Manifest!.Version.Should().Be("1.2.0");
                _ = result.IsUnsigned.Should().BeFalse();
                _ = manager.HasPendingRestart.Should().BeTrue();

                string stagedDir = PluginStagingLayout.GetStagedPluginDirectory(Path.Combine(tempRoot, "plugins"), "com.example.demo");
                _ = File.Exists(Path.Combine(stagedDir, "Demo.dll")).Should().BeTrue();
                _ = File.Exists(Path.Combine(stagedDir, PluginStagingLayout.SignatureEnvelopeFileName)).Should().BeTrue();
                _ = File.Exists(Path.Combine(stagedDir, PluginStagingLayout.StagedMetadataFileName)).Should().BeTrue();
                _ = File.Exists(mirror.MirrorFilePath).Should().BeTrue();
            }
        }
        finally
        {
            DeleteDirectoryIfExists(tempRoot);
        }
    }

    [Fact]
    [Trait("Member", "StageInstallFromRepositoryAsync")]
    public async Task StageInstallFromRepositoryAsyncEnforcesHttpsByDefaultAndDisableExternalPluginsCeiling()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string tempRoot = CreateTempDirectory();
        try
        {
            using SafeExternalHttpClient httpClient = CreateTestHttpClient(kestrelPort: 1);
            PluginSignatureService sigService = new(new StubPqcCapabilities());

            (PluginRepositoryManager defaultManager, _, _) = CreateManager(tempRoot, httpClient, sigService, allowInsecureHttpForTests: false);
            Action addInsecureRepo = () => defaultManager.AddOrUpdateRepositoryAsync(
                new PluginRepositorySource("insecure", "Insecure", "http://repo.example.com/index.json"),
                ct).AsTask().GetAwaiter().GetResult();
            _ = addInsecureRepo.Should().Throw<ArgumentException>().WithMessage("*HTTPS*");

            (PluginRepositoryManager lockedManager, _, _) = CreateManager(
                tempRoot,
                httpClient,
                sigService,
                disableExternalPlugins: true,
                allowInsecureHttpForTests: true);

            PluginArchiveVerificationResult rejected = await lockedManager.StageInstallFromRepositoryAsync("official", "com.example.demo", cancellationToken: ct);
            _ = rejected.IsValid.Should().BeFalse();
            _ = rejected.FailureReason.Should().Contain("DisableExternalPlugins");
        }
        finally
        {
            DeleteDirectoryIfExists(tempRoot);
        }
    }

    #endregion

    #region StageManualUploadAsync

    [Fact]
    [Trait("Member", "StageManualUploadAsync")]
    public async Task StageManualUploadAsyncEnforcesSignaturePolicyAndDisableExternalCeiling()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string tempRoot = CreateTempDirectory();
        try
        {
            PluginSignatureService sigService = new(new StubPqcCapabilities());
            PluginSigningKeyPair keyPair = sigService.GenerateKeyPair(PluginSignatureAlgorithms.Es256);
            byte[] archiveBytes = CreateSamplePackageBytes("com.example.manual", "Manual Plugin", "1.0.0", "1.0.0", "Manual.dll");
            string sha256 = Convert.ToHexStringLower(SHA256.HashData(archiveBytes));
            PluginSignatureEnvelope envelope = sigService.CreateSignedEnvelope(
                "com.example.manual",
                "1.0.0",
                sha256,
                [new PluginSigningCredential(keyPair.KeyId, keyPair.Algorithm, keyPair.PrivateKeyPem)]);

            using SafeExternalHttpClient httpClient = CreateTestHttpClient(kestrelPort: 1);

            // Unsigned rejected when AllowUnsignedLocalPlugins is false.
            (PluginRepositoryManager strictManager, _, _) = CreateManager(tempRoot, httpClient, sigService, allowUnsignedLocalPlugins: false);
            await strictManager.AddOrUpdateTrustedKeyAsync(new PluginTrustedKey(keyPair.KeyId, "pub", keyPair.Algorithm, keyPair.PublicKeyPem), ct);

            using (MemoryStream unsignedStream = new(archiveBytes))
            {
                PluginArchiveVerificationResult unsignedRejected = await strictManager.StageManualUploadAsync(unsignedStream, signatureEnvelope: null, ct);
                _ = unsignedRejected.IsValid.Should().BeFalse();
                _ = unsignedRejected.IsUnsigned.Should().BeTrue();
            }

            // Signed upload succeeds and stages.
            using (MemoryStream signedStream = new(archiveBytes))
            {
                PluginArchiveVerificationResult signedAccepted = await strictManager.StageManualUploadAsync(signedStream, envelope, ct);
                _ = signedAccepted.IsValid.Should().BeTrue();
                _ = signedAccepted.IsUnsigned.Should().BeFalse();
                _ = strictManager.HasPendingRestart.Should().BeTrue();
            }

            // DisableExternalPlugins fails closed even for valid signed upload.
            (PluginRepositoryManager disabledManager, _, _) = CreateManager(tempRoot, httpClient, sigService, disableExternalPlugins: true);
            using MemoryStream blockedStream = new(archiveBytes);
            PluginArchiveVerificationResult blocked = await disabledManager.StageManualUploadAsync(blockedStream, envelope, ct);
            _ = blocked.IsValid.Should().BeFalse();
            _ = blocked.FailureReason.Should().Contain("DisableExternalPlugins");
        }
        finally
        {
            DeleteDirectoryIfExists(tempRoot);
        }
    }

    #endregion

    #region GetInstalledPluginsAsync

    [Fact]
    [Trait("Member", "GetInstalledPluginsAsync")]
    public async Task GetInstalledPluginsAsyncCombinesLoadedUnsignedDropInAndStagedOperations()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string tempRoot = CreateTempDirectory();
        try
        {
            string pluginsDir = Path.Combine(tempRoot, "plugins");
            string dropInDir = PluginStagingLayout.GetInstalledPluginDirectory(pluginsDir, "com.example.dropin");
            _ = Directory.CreateDirectory(dropInDir);
            PluginPackageManifest dropInManifest = new("com.example.dropin", "Drop-In Plugin", "0.5.0", "1.0.0", "DropIn.dll");
            await File.WriteAllBytesAsync(
                Path.Combine(dropInDir, "plugin.json"),
                JsonSerializer.SerializeToUtf8Bytes(dropInManifest, _jsonOptions),
                ct);

            using InMemoryEventBus eventBus = new(NullLogger<InMemoryEventBus>.Instance);
            await using ServiceProvider services = new ServiceCollection().BuildServiceProvider();
            CommandsPlugin commandsPlugin = new();
            PluginManager pluginManager = new([commandsPlugin], services, eventBus, NullLoggerFactory.Instance);
            using SafeExternalHttpClient httpClient = CreateTestHttpClient(kestrelPort: 1);
            PluginSignatureService sigService = new(new StubPqcCapabilities());

            // When AllowUnsignedLocalPlugins is false, unsigned drop-in is excluded.
            (PluginRepositoryManager strictManager, _, _) = CreateManager(
                tempRoot,
                httpClient,
                sigService,
                allowUnsignedLocalPlugins: false,
                pluginManager: pluginManager);
            IReadOnlyList<InstalledPluginInfo> strictList = await strictManager.GetInstalledPluginsAsync(ct);
            _ = strictList.Should().ContainSingle(static p => p.Id == "core.commands" && p.IsBuiltIn);
            _ = strictList.Should().NotContain(static p => p.Id == "com.example.dropin");

            // When AllowUnsignedLocalPlugins is true, unsigned drop-in and staged update/install appear accurately.
            (PluginRepositoryManager devManager, _, _) = CreateManager(
                tempRoot,
                httpClient,
                sigService,
                allowUnsignedLocalPlugins: true,
                pluginManager: pluginManager);

            byte[] stagedUpdateBytes = CreateSamplePackageBytes("com.example.dropin", "Drop-In Plugin", "0.6.0", "1.0.0", "DropIn.dll");
            using (MemoryStream ms = new(stagedUpdateBytes))
            {
                PluginArchiveVerificationResult staged = await devManager.StageManualUploadAsync(ms, signatureEnvelope: null, ct);
                _ = staged.IsValid.Should().BeTrue();
            }

            IReadOnlyList<InstalledPluginInfo> devList = await devManager.GetInstalledPluginsAsync(ct);
            InstalledPluginInfo dropInInfo = devList.Should().ContainSingle(static p => p.Id == "com.example.dropin").Which;
            _ = dropInInfo.IsBuiltIn.Should().BeFalse();
            _ = dropInInfo.IsUnsigned.Should().BeTrue();
            _ = dropInInfo.PendingOperation.Should().Be(StagedPluginOperation.Update);
            _ = dropInInfo.PendingVersion.Should().Be("0.6.0");
        }
        finally
        {
            DeleteDirectoryIfExists(tempRoot);
        }
    }

    #endregion

    #region StageUninstallAsync

    [Fact]
    [Trait("Member", "StageUninstallAsync")]
    public async Task StageUninstallAsyncStagesExternalRemovalAndRejectsFirstPartyAndDisabledPolicy()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string tempRoot = CreateTempDirectory();
        try
        {
            string pluginsDir = Path.Combine(tempRoot, "plugins");
            _ = Directory.CreateDirectory(PluginStagingLayout.GetInstalledPluginDirectory(pluginsDir, "com.example.ext"));

            using InMemoryEventBus eventBus = new(NullLogger<InMemoryEventBus>.Instance);
            await using ServiceProvider services = new ServiceCollection().BuildServiceProvider();
            PluginManager pluginManager = new([new CommandsPlugin()], services, eventBus, NullLoggerFactory.Instance);
            using SafeExternalHttpClient httpClient = CreateTestHttpClient(kestrelPort: 1);
            PluginSignatureService sigService = new(new StubPqcCapabilities());

            (PluginRepositoryManager disabledManager, _, _) = CreateManager(
                tempRoot,
                httpClient,
                sigService,
                disableExternalPlugins: true,
                pluginManager: pluginManager);
            _ = (await disabledManager.StageUninstallAsync("com.example.ext", ct)).Should().BeFalse();

            (PluginRepositoryManager manager, _, _) = CreateManager(
                tempRoot,
                httpClient,
                sigService,
                disableExternalPlugins: false,
                pluginManager: pluginManager);

            _ = (await manager.StageUninstallAsync("core.commands", ct)).Should().BeFalse();
            _ = (await manager.StageUninstallAsync("com.example.ext", ct)).Should().BeTrue();
            _ = manager.HasPendingRestart.Should().BeTrue();
            _ = File.Exists(PluginStagingLayout.GetUninstallMarkerPath(pluginsDir, "com.example.ext")).Should().BeTrue();
        }
        finally
        {
            DeleteDirectoryIfExists(tempRoot);
        }
    }

    #endregion

    #region TrustedKeyMirror

    [Fact]
    [Trait("Member", "TrustedKeyMirror")]
    public async Task TrustedKeyMutationsSyncPublicOnlyMirrorAndRejectPrivateKeys()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string tempRoot = CreateTempDirectory();
        try
        {
            PluginSignatureService sigService = new(new StubPqcCapabilities());
            PluginSigningKeyPair keyPair = sigService.GenerateKeyPair(PluginSignatureAlgorithms.Es256);
            using SafeExternalHttpClient httpClient = CreateTestHttpClient(kestrelPort: 1);

            (PluginRepositoryManager manager, _, PluginTrustedKeyMirror mirror) = CreateManager(tempRoot, httpClient, sigService);

            Func<Task> addPrivateKey = async () => await manager.AddOrUpdateTrustedKeyAsync(
                new PluginTrustedKey(keyPair.KeyId, "bad-pub", keyPair.Algorithm, keyPair.PrivateKeyPem),
                ct).ConfigureAwait(false);
            _ = await addPrivateKey.Should().ThrowAsync<ArgumentException>().WithMessage("*public*");

            await manager.AddOrUpdateTrustedKeyAsync(
                new PluginTrustedKey(keyPair.KeyId, "good-pub", keyPair.Algorithm, keyPair.PublicKeyPem),
                ct);

            string mirrorJson = await File.ReadAllTextAsync(mirror.MirrorFilePath, ct);
            _ = mirrorJson.Should().NotContain("PRIVATE KEY");
            _ = (await mirror.ReadKeysAsync(ct)).Should().ContainSingle(k => k.KeyId == keyPair.KeyId && !k.IsRevoked);

            _ = (await manager.RevokeTrustedKeyAsync(keyPair.KeyId, ct)).Should().BeTrue();
            _ = (await mirror.ReadKeysAsync(ct)).Should().ContainSingle(k => k.KeyId == keyPair.KeyId && k.IsRevoked);

            _ = (await manager.RemoveTrustedKeyAsync(keyPair.KeyId, ct)).Should().BeTrue();
            _ = (await mirror.ReadKeysAsync(ct)).Should().BeEmpty();
        }
        finally
        {
            DeleteDirectoryIfExists(tempRoot);
        }
    }

    #endregion

    private static (PluginRepositoryManager Manager, InMemoryPluginRepositoryStore Store, PluginTrustedKeyMirror Mirror) CreateManager(
        string rootDir,
        ISafeExternalHttpClient httpClient,
        PluginSignatureService sigService,
        bool disableExternalPlugins = false,
        bool allowUnsignedLocalPlugins = false,
        bool allowInsecureHttpForTests = false,
        IPluginManager? pluginManager = null)
    {
        IOptions<BootstrapOptions> bootstrap = Options.Create(new BootstrapOptions
        {
            Paths = new PathBootstrapOptions
            {
                ConfigDir = Path.Combine(rootDir, "config"),
                PluginsDir = Path.Combine(rootDir, "plugins"),
            },
            Security = new SecurityBootstrapOptions
            {
                DisableExternalPlugins = disableExternalPlugins,
                AllowUnsignedLocalPlugins = allowUnsignedLocalPlugins,
                PluginSignaturePolicy = PluginSignaturePolicy.PreferPqcWithFallback,
            },
        });

        InMemoryPluginRepositoryStore store = new();
        PluginTrustedKeyMirror mirror = new(bootstrap);
        PluginArchiveValidator validator = new(sigService);
        PluginRepositoryManager manager = new(
            store,
            httpClient,
            sigService,
            validator,
            bootstrap,
            mirror,
            NullLogger<PluginRepositoryManager>.Instance,
            pluginManager,
            TimeProvider.System,
            hostApiVersion: new Version(1, 0, 0),
            hostVersion: new Version(1, 0, 0),
            allowInsecureHttpForTests: allowInsecureHttpForTests);

        return (manager, store, mirror);
    }

    private static SafeExternalHttpClient CreateTestHttpClient(int kestrelPort) =>
        new(
            new SecretRedactor(),
            TimeProvider.System,
            NullLogger<SafeExternalHttpClient>.Instance,
            secretVault: null,
            resolveHostAddressesAsync: (_, _) => ValueTask.FromResult(new[] { IPAddress.Parse("93.184.216.34") }),
            rewriteTestEndPoint: _ => new IPEndPoint(IPAddress.Loopback, kestrelPort));

    private static byte[] CreateSamplePackageBytes(
        string pluginId,
        string name,
        string version,
        string pluginApiVersion,
        string entryAssembly)
    {
        PluginPackageManifest manifest = new(pluginId, name, version, pluginApiVersion, entryAssembly);
        byte[] manifestBytes = JsonSerializer.SerializeToUtf8Bytes(manifest, _jsonOptions);

        using MemoryStream ms = new();
        using (ZipArchive zip = new(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            ZipArchiveEntry manifestEntry = zip.CreateEntry("plugin.json");
            using (Stream s = manifestEntry.Open())
            {
                s.Write(manifestBytes, 0, manifestBytes.Length);
            }

            ZipArchiveEntry dllEntry = zip.CreateEntry(entryAssembly);
            using (Stream s = dllEntry.Open())
            {
                byte[] peStub = [0x4D, 0x5A, 0x90, 0x00];
                s.Write(peStub, 0, peStub.Length);
            }
        }

        return ms.ToArray();
    }

    private static string CreateTempDirectory()
    {
        string path = Path.Combine(Path.GetTempPath(), $"sa-repo-mgr-test-{Guid.NewGuid():N}");
        _ = Directory.CreateDirectory(path);
        return path;
    }

    private static void DeleteDirectoryIfExists(string path)
    {
        if (Directory.Exists(path))
        {
            Directory.Delete(path, recursive: true);
        }
    }

    private sealed class StubPqcCapabilities : IPqcRuntimeCapabilities
    {
        public bool MlKemSupported => false;

        public bool MlDsaSupported => false;

        public bool CompositeMlDsaSupported => false;

        public bool SlhDsaSupported => false;
    }

    private sealed class EphemeralKestrelServer : IAsyncDisposable
    {
        private readonly WebApplication _app;

        private EphemeralKestrelServer(WebApplication app, int port)
        {
            this._app = app;
            this.Port = port;
        }

        public int Port { get; }

        public static async Task<EphemeralKestrelServer> StartAsync(
            Action<WebApplication> configureRoutes,
            CancellationToken cancellationToken)
        {
            WebApplicationBuilder builder = WebApplication.CreateBuilder();
            _ = builder.WebHost.UseUrls("http://127.0.0.1:0");
            WebApplication app = builder.Build();
            configureRoutes(app);

            await app.StartAsync(cancellationToken).ConfigureAwait(false);
            IServerAddressesFeature addresses = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!;
            Uri boundUri = new(addresses.Addresses.Single(), UriKind.Absolute);
            return new(app, boundUri.Port);
        }

        public async ValueTask DisposeAsync()
        {
            await this._app.StopAsync().ConfigureAwait(false);
            await this._app.DisposeAsync().ConfigureAwait(false);
        }
    }
}
