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
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using StreamActions.Core.Configuration;
using StreamActions.Core.Http;
using StreamActions.Core.Plugins;
using StreamActions.Core.Security;
using StreamActions.Daemon.Plugins;
using StreamActions.Daemon.Services;
using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using Xunit;

namespace StreamActions.Daemon.Tests.Plugins;

public sealed class StartupPluginLoaderTests
{
    private static readonly JsonSerializerOptions _jsonOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
    };

    #region CommitStagedOperations
    [Fact]
    [Trait("Member", "CommitStagedOperations")]
    public async Task CommitStagedOperations_ProcessesStagedInstallUpdateAndUninstallAtomically()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string tempRoot = CreateTempDirectory();
        try
        {
            string pluginsDir = Path.Combine(tempRoot, "plugins");
            _ = Directory.CreateDirectory(pluginsDir);

            // 1. Staged install: com.example.new
            string stagedNewDir = PluginStagingLayout.GetStagedPluginDirectory(pluginsDir, "com.example.new");
            _ = Directory.CreateDirectory(stagedNewDir);
            await WriteManifestAsync(stagedNewDir, new("com.example.new", "New Plugin", "1.0.0", "1.0.0", "NewPlugin.dll"), ct);
            await File.WriteAllTextAsync(Path.Combine(stagedNewDir, "NewPlugin.dll"), "new-v1", ct);

            // 2. Staged update: com.example.update (replacing existing v1.0.0 with v2.0.0)
            string existingUpdateDir = PluginStagingLayout.GetInstalledPluginDirectory(pluginsDir, "com.example.update");
            _ = Directory.CreateDirectory(existingUpdateDir);
            await WriteManifestAsync(existingUpdateDir, new("com.example.update", "Update Plugin", "1.0.0", "1.0.0", "UpdatePlugin.dll"), ct);
            await File.WriteAllTextAsync(Path.Combine(existingUpdateDir, "old.txt"), "stale", ct);

            string stagedUpdateDir = PluginStagingLayout.GetStagedPluginDirectory(pluginsDir, "com.example.update");
            _ = Directory.CreateDirectory(stagedUpdateDir);
            await WriteManifestAsync(stagedUpdateDir, new("com.example.update", "Update Plugin", "2.0.0", "1.0.0", "UpdatePlugin.dll"), ct);
            await File.WriteAllTextAsync(Path.Combine(stagedUpdateDir, "new.txt"), "fresh", ct);

            // 3. Staged uninstall: com.example.remove
            string existingRemoveDir = PluginStagingLayout.GetInstalledPluginDirectory(pluginsDir, "com.example.remove");
            _ = Directory.CreateDirectory(existingRemoveDir);
            await File.WriteAllTextAsync(Path.Combine(existingRemoveDir, "plugin.json"), "{}", ct);

            string uninstallDir = PluginStagingLayout.GetUninstallDirectory(pluginsDir);
            _ = Directory.CreateDirectory(uninstallDir);
            string markerPath = PluginStagingLayout.GetUninstallMarkerPath(pluginsDir, "com.example.remove");
            await File.WriteAllBytesAsync(
                markerPath,
                JsonSerializer.SerializeToUtf8Bytes(new StagedUninstallMarker("com.example.remove", DateTimeOffset.UtcNow), PluginStagingLayout.JsonOptions),
                ct);

            StartupPluginLoader.CommitStagedOperations(pluginsDir, NullLogger.Instance);

            string installedNewDir = PluginStagingLayout.GetInstalledPluginDirectory(pluginsDir, "com.example.new");
            _ = Directory.Exists(installedNewDir).Should().BeTrue();
            _ = Directory.Exists(stagedNewDir).Should().BeFalse();
            _ = File.Exists(Path.Combine(installedNewDir, "NewPlugin.dll")).Should().BeTrue();

            string installedUpdateDir = PluginStagingLayout.GetInstalledPluginDirectory(pluginsDir, "com.example.update");
            _ = Directory.Exists(installedUpdateDir).Should().BeTrue();
            _ = Directory.Exists(stagedUpdateDir).Should().BeFalse();
            _ = File.Exists(Path.Combine(installedUpdateDir, "new.txt")).Should().BeTrue();
            _ = File.Exists(Path.Combine(installedUpdateDir, "old.txt")).Should().BeFalse();
            _ = Directory.Exists(Path.Combine(pluginsDir, ".com.example.update.rollback")).Should().BeFalse();

            _ = Directory.Exists(existingRemoveDir).Should().BeFalse();
            _ = File.Exists(markerPath).Should().BeFalse();
        }
        finally
        {
            DeleteDirectoryIfExists(tempRoot);
        }
    }
    #endregion

    #region DiscoverAndLoad
    [Fact]
    [Trait("Member", "DiscoverAndLoad")]
    public async Task DiscoverAndLoad_WhenDisableExternalPluginsIsTrue_LoadsZeroExternalPlugins()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string tempRoot = CreateTempDirectory();
        try
        {
            string pluginsDir = Path.Combine(tempRoot, "plugins");
            string pluginDir = PluginStagingLayout.GetInstalledPluginDirectory(pluginsDir, "com.example.disabled");
            _ = Directory.CreateDirectory(pluginDir);

            string assemblyPath = Path.Combine(pluginDir, "DisabledPlugin.dll");
            TestPluginAssemblyEmitter.EmitPluginStartupAssembly(assemblyPath, "DisabledPlugin");
            await WriteManifestAsync(pluginDir, new("com.example.disabled", "Disabled Plugin", "1.0.0", "1.0.0", "DisabledPlugin.dll"), ct);

            BootstrapOptions bootstrap = CreateBootstrap(tempRoot, disableExternalPlugins: true, allowUnsignedLocalPlugins: true);
            PluginSignatureService sigService = new(new StubPqcCapabilities());
            PluginArchiveValidator validator = new(sigService);
            using PluginTrustedKeyMirror mirror = new(Options.Create(bootstrap));

            StartupPluginLoadResult result = StartupPluginLoader.DiscoverAndLoad(
                bootstrap,
                sigService,
                validator,
                mirror,
                logger: NullLogger.Instance);

            _ = result.PluginAssemblies.Should().BeEmpty();
            _ = result.StartupEntries.Should().BeEmpty();
            _ = result.RuntimeRecords.Should().BeEmpty();
        }
        finally
        {
            DeleteDirectoryIfExists(tempRoot);
        }
    }

    [Fact]
    [Trait("Member", "DiscoverAndLoad")]
    public async Task DiscoverAndLoad_WhenUnsignedDropInEvaluated_RespectsAllowUnsignedLocalPluginsAndDetectsAssets()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string tempRoot = CreateTempDirectory();
        try
        {
            string pluginsDir = Path.Combine(tempRoot, "plugins");
            string pluginDir = PluginStagingLayout.GetInstalledPluginDirectory(pluginsDir, "com.example.unsigned");
            _ = Directory.CreateDirectory(pluginDir);
            _ = Directory.CreateDirectory(Path.Combine(pluginDir, "wwwroot"));
            _ = Directory.CreateDirectory(Path.Combine(pluginDir, "locales"));
            await File.WriteAllTextAsync(Path.Combine(pluginDir, "wwwroot", "plugin.css"), "body{}", ct);
            await File.WriteAllTextAsync(Path.Combine(pluginDir, "locales", "en-US.json"), "{}", ct);

            string assemblyPath = Path.Combine(pluginDir, "UnsignedPluginAssembly.dll");
            TestPluginAssemblyEmitter.EmitPluginStartupAssembly(assemblyPath, "UnsignedPluginAssembly");
            string expectedSha256 = Convert.ToHexStringLower(SHA256.HashData(await File.ReadAllBytesAsync(assemblyPath, ct)));

            await WriteManifestAsync(pluginDir, new("com.example.unsigned", "Unsigned Plugin", "1.2.3", "1.0.0", "UnsignedPluginAssembly.dll"), ct);

            PluginSignatureService sigService = new(new StubPqcCapabilities());
            PluginArchiveValidator validator = new(sigService);

            // Reject when AllowUnsignedLocalPlugins = false
            BootstrapOptions strictBootstrap = CreateBootstrap(tempRoot, disableExternalPlugins: false, allowUnsignedLocalPlugins: false);
            using PluginTrustedKeyMirror strictMirror = new(Options.Create(strictBootstrap));
            StartupPluginLoadResult rejectedResult = StartupPluginLoader.DiscoverAndLoad(
                strictBootstrap,
                sigService,
                validator,
                strictMirror,
                logger: NullLogger.Instance);

            _ = rejectedResult.PluginAssemblies.Should().BeEmpty();
            LoadedExternalPluginRecord rejectedRecord = rejectedResult.RuntimeRecords.Should().ContainSingle().Which;
            _ = rejectedRecord.PluginId.Should().Be("com.example.unsigned");
            _ = rejectedRecord.IsLoaded.Should().BeFalse();
            _ = rejectedRecord.LoadError.Should().Contain("AllowUnsignedLocalPlugins");

            // Also drop a .saplugin archive directly in PluginsDir and enable AllowUnsignedLocalPlugins = true
            byte[] droppedDllBytes = await File.ReadAllBytesAsync(assemblyPath, ct);
            byte[] droppedArchiveBytes = TestPluginAssemblyEmitter.CreatePackageArchiveBytes(
                new PluginPackageManifest("com.example.dropped", "Dropped Archive", "0.9.0", "1.0.0", "DroppedArchive.dll"),
                droppedDllBytes);
            await File.WriteAllBytesAsync(Path.Combine(pluginsDir, "com.example.dropped.saplugin"), droppedArchiveBytes, ct);

            BootstrapOptions devBootstrap = CreateBootstrap(tempRoot, disableExternalPlugins: false, allowUnsignedLocalPlugins: true);
            using PluginTrustedKeyMirror devMirror = new(Options.Create(devBootstrap));
            StartupPluginLoadResult loadedResult = StartupPluginLoader.DiscoverAndLoad(
                devBootstrap,
                sigService,
                validator,
                devMirror,
                logger: NullLogger.Instance);

            _ = loadedResult.PluginAssemblies.Should().HaveCount(2);
            LoadedExternalPluginRecord unsignedRecord = loadedResult.RuntimeRecords.Should().ContainSingle(static r => r.PluginId == "com.example.unsigned").Which;
            _ = unsignedRecord.IsLoaded.Should().BeTrue();
            _ = unsignedRecord.IsUnsigned.Should().BeTrue();
            _ = unsignedRecord.Sha256.Should().Be(expectedSha256);
            _ = unsignedRecord.AssemblyName.Should().Be("UnsignedPluginAssembly");
            _ = unsignedRecord.WwwrootDirectory.Should().Be(Path.Combine(pluginDir, "wwwroot"));
            _ = unsignedRecord.LocalesDirectory.Should().Be(Path.Combine(pluginDir, "locales"));

            _ = loadedResult.WwwrootAssetRoots.Should().ContainKey("UnsignedPluginAssembly");
            _ = loadedResult.LocalesDirectories.Should().Contain(Path.Combine(pluginDir, "locales"));
            _ = loadedResult.ManifestMetadata.Should().ContainSingle(static m => m.Id == "com.example.unsigned" && m.IsUnsigned);

            LoadedExternalPluginRecord droppedRecord = loadedResult.RuntimeRecords.Should().ContainSingle(static r => r.PluginId == "com.example.dropped").Which;
            _ = droppedRecord.IsLoaded.Should().BeTrue();
            _ = droppedRecord.IsUnsigned.Should().BeTrue();

            // Verify PluginRepositoryManager enriches GetInstalledPluginsAsync with runtime registry metadata.
            using SafeExternalHttpClient httpClient = new(
                new SecretRedactor(),
                TimeProvider.System,
                NullLogger<SafeExternalHttpClient>.Instance);
            PluginRepositoryManager repoManager = new(
                new InMemoryPluginRepositoryStore(),
                httpClient,
                sigService,
                validator,
                Options.Create(devBootstrap),
                devMirror,
                NullLogger<PluginRepositoryManager>.Instance,
                runtimeRegistry: loadedResult.RuntimeRegistry);

            IReadOnlyList<InstalledPluginInfo> installed = await repoManager.GetInstalledPluginsAsync(ct);
            InstalledPluginInfo unsignedInfo = installed.Should().ContainSingle(static p => p.Id == "com.example.unsigned").Which;
            _ = unsignedInfo.IsLoaded.Should().BeTrue();
            _ = unsignedInfo.IsUnsigned.Should().BeTrue();
            _ = unsignedInfo.Sha256.Should().Be(expectedSha256);
            _ = unsignedInfo.LoadError.Should().BeNull();
        }
        finally
        {
            DeleteDirectoryIfExists(tempRoot);
        }
    }

    [Fact]
    [Trait("Member", "DiscoverAndLoad")]
    public async Task DiscoverAndLoad_SignedPackages_EnforceTrustMirrorRevocationTamperingFallbackAndApiVersion()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string tempRoot = CreateTempDirectory();
        try
        {
            PluginSignatureService sigService = new(new StubPqcCapabilities());
            PluginSigningKeyPair keyPair = sigService.GenerateKeyPair(PluginSignatureAlgorithms.Es256);
            PluginSigningCredential credential = new(keyPair.KeyId, keyPair.Algorithm, keyPair.PrivateKeyPem);
            PluginArchiveValidator validator = new(sigService);

            string tempBuildDir = Path.Combine(tempRoot, "build");
            string validDllPath = Path.Combine(tempBuildDir, "SignedDemo.dll");
            TestPluginAssemblyEmitter.EmitPluginStartupAssembly(validDllPath, "SignedDemo");
            byte[] validDllBytes = await File.ReadAllBytesAsync(validDllPath, ct);

            // 1. Valid signed plugin (classical fallback since StubPqcCapabilities has no PQC)
            BootstrapOptions bootstrap = CreateBootstrap(tempRoot, disableExternalPlugins: false, allowUnsignedLocalPlugins: false);
            using PluginTrustedKeyMirror mirror = new(Options.Create(bootstrap));
            await mirror.SyncAsync(
                [new PluginTrustedKey(keyPair.KeyId, "pub-1", keyPair.Algorithm, keyPair.PublicKeyPem)],
                ct);

            string pluginDir = PluginStagingLayout.GetInstalledPluginDirectory(bootstrap.Paths.PluginsDir, "com.example.signed");
            _ = Directory.CreateDirectory(pluginDir);
            PluginPackageManifest signedManifest = new("com.example.signed", "Signed Demo", "1.0.0", "1.0.0", "SignedDemo.dll");
            byte[] archiveBytes = TestPluginAssemblyEmitter.CreatePackageArchiveBytes(signedManifest, validDllBytes);
            string archiveSha256 = Convert.ToHexStringLower(SHA256.HashData(archiveBytes));

            PluginSignatureEnvelope envelope = sigService.CreateSignedEnvelope("com.example.signed", "1.0.0", archiveSha256, [credential]);
            await WriteManifestAsync(pluginDir, signedManifest, ct);
            await File.WriteAllBytesAsync(Path.Combine(pluginDir, "SignedDemo.dll"), validDllBytes, ct);
            await File.WriteAllBytesAsync(
                Path.Combine(pluginDir, PluginStagingLayout.SignatureEnvelopeFileName),
                JsonSerializer.SerializeToUtf8Bytes(envelope, PluginStagingLayout.JsonOptions),
                ct);
            await File.WriteAllBytesAsync(
                Path.Combine(pluginDir, PluginStagingLayout.StagedMetadataFileName),
                JsonSerializer.SerializeToUtf8Bytes(
                    new StagedPluginMetadata("com.example.signed", "1.0.0", "1.0.0", archiveSha256, IsUnsigned: false, StagedPluginOperation.Install, DateTimeOffset.UtcNow, VerifiedKeyId: keyPair.KeyId, UsedClassicalFallback: true),
                    PluginStagingLayout.JsonOptions),
                ct);

            StartupPluginLoadResult signedLoaded = StartupPluginLoader.DiscoverAndLoad(
                bootstrap,
                sigService,
                validator,
                mirror,
                logger: NullLogger.Instance);

            _ = signedLoaded.PluginAssemblies.Should().ContainSingle();
            LoadedExternalPluginRecord loadedRecord = signedLoaded.RuntimeRecords.Should().ContainSingle().Which;
            _ = loadedRecord.IsLoaded.Should().BeTrue();
            _ = loadedRecord.IsUnsigned.Should().BeFalse();
            _ = loadedRecord.UsedClassicalFallback.Should().BeTrue();
            _ = loadedRecord.VerifiedKeyId.Should().Be(keyPair.KeyId);
            _ = loadedRecord.VerifiedAlgorithm.Should().Be(PluginSignatureAlgorithms.Es256);
            _ = loadedRecord.Sha256.Should().Be(archiveSha256);
            _ = signedLoaded.Warnings.Should().ContainSingle().Which.Should().Contain("classical");

            // 2. RequirePqc rejects classical-only signed package
            BootstrapOptions pqcOnlyBootstrap = CreateBootstrap(
                tempRoot,
                disableExternalPlugins: false,
                allowUnsignedLocalPlugins: false,
                signaturePolicy: PluginSignaturePolicy.RequirePqc);
            StartupPluginLoadResult pqcRejected = StartupPluginLoader.DiscoverAndLoad(
                pqcOnlyBootstrap,
                sigService,
                validator,
                mirror,
                logger: NullLogger.Instance);

            _ = pqcRejected.PluginAssemblies.Should().BeEmpty();
            _ = pqcRejected.RuntimeRecords.Should().ContainSingle().Which.LoadError.Should().Contain("RequirePqc");

            // 3. Revoked key fails closed
            await mirror.SyncAsync(
                [new PluginTrustedKey(keyPair.KeyId, "pub-1", keyPair.Algorithm, keyPair.PublicKeyPem, IsRevoked: true)],
                ct);
            StartupPluginLoadResult revokedResult = StartupPluginLoader.DiscoverAndLoad(
                bootstrap,
                sigService,
                validator,
                mirror,
                logger: NullLogger.Instance);

            _ = revokedResult.PluginAssemblies.Should().BeEmpty();
            _ = revokedResult.RuntimeRecords.Should().ContainSingle().Which.LoadError.Should().Contain("revoked");

            // 4. Tampered signature envelope fails closed
            await mirror.SyncAsync(
                [new PluginTrustedKey(keyPair.KeyId, "pub-1", keyPair.Algorithm, keyPair.PublicKeyPem, IsRevoked: false)],
                ct);
            PluginSignatureEnvelope tamperedEnvelope = envelope with
            {
                Sha256 = new string('0', 64),
            };
            await File.WriteAllBytesAsync(
                Path.Combine(pluginDir, PluginStagingLayout.SignatureEnvelopeFileName),
                JsonSerializer.SerializeToUtf8Bytes(tamperedEnvelope, PluginStagingLayout.JsonOptions),
                ct);

            StartupPluginLoadResult tamperedResult = StartupPluginLoader.DiscoverAndLoad(
                bootstrap,
                sigService,
                validator,
                mirror,
                logger: NullLogger.Instance);

            _ = tamperedResult.PluginAssemblies.Should().BeEmpty();
            _ = tamperedResult.RuntimeRecords.Should().ContainSingle().Which.LoadError.Should().Contain("digest");

            // 5. Incompatible pluginApiVersion is rejected before loading
            string incompatDir = PluginStagingLayout.GetInstalledPluginDirectory(bootstrap.Paths.PluginsDir, "com.example.incompat");
            _ = Directory.CreateDirectory(incompatDir);
            await File.WriteAllBytesAsync(Path.Combine(incompatDir, "SignedDemo.dll"), validDllBytes, ct);
            await WriteManifestAsync(incompatDir, new("com.example.incompat", "Incompat Plugin", "1.0.0", "2.0.0", "SignedDemo.dll"), ct);

            BootstrapOptions devBootstrap = CreateBootstrap(tempRoot, disableExternalPlugins: false, allowUnsignedLocalPlugins: true);
            StartupPluginLoadResult incompatResult = StartupPluginLoader.DiscoverAndLoad(
                devBootstrap,
                sigService,
                validator,
                mirror,
                hostApiVersion: new Version(1, 0, 0),
                logger: NullLogger.Instance);

            LoadedExternalPluginRecord incompatRecord = incompatResult.RuntimeRecords.Should().ContainSingle(static r => r.PluginId == "com.example.incompat").Which;
            _ = incompatRecord.IsLoaded.Should().BeFalse();
            _ = incompatRecord.LoadError.Should().Contain("incompatible");
        }
        finally
        {
            DeleteDirectoryIfExists(tempRoot);
        }
    }

    [Fact]
    [Trait("Member", "DiscoverAndLoad")]
    public async Task DiscoverAndLoad_DaemonHostIntegration_WiresRegistryStaticAssetsLocalesAndRestartCoordinator()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string tempRoot = CreateTempDirectory();
        try
        {
            string pluginsDir = Path.Combine(tempRoot, "plugins");
            string pluginId = "com.example.hostwired";
            string assemblyName = "HostWiredPlugin";
            string pluginDir = PluginStagingLayout.GetInstalledPluginDirectory(pluginsDir, pluginId);
            _ = Directory.CreateDirectory(Path.Combine(pluginDir, "wwwroot"));
            _ = Directory.CreateDirectory(Path.Combine(pluginDir, "locales"));
            await File.WriteAllTextAsync(Path.Combine(pluginDir, "wwwroot", "hello.txt"), "external-asset-ok", ct);
            await File.WriteAllTextAsync(Path.Combine(pluginDir, "locales", "en-US.json"), "{}", ct);

            string assemblyPath = Path.Combine(pluginDir, $"{assemblyName}.dll");
            TestPluginAssemblyEmitter.EmitPluginStartupAssembly(assemblyPath, assemblyName);
            await WriteManifestAsync(pluginDir, new(pluginId, "Host Wired Plugin", "1.0.0", "1.0.0", $"{assemblyName}.dll"), ct);

            using ExternalPluginWebApplicationFactory factory = new(tempRoot);
            using HttpClient client = factory.CreateClient();

            HttpResponseMessage assetResponse = await client.GetAsync(new Uri($"/_content/{assemblyName}/hello.txt", UriKind.Relative), ct);
            _ = assetResponse.StatusCode.Should().Be(HttpStatusCode.OK);
            _ = (await assetResponse.Content.ReadAsStringAsync(ct)).Should().Be("external-asset-ok");

            IExternalPluginRuntimeRegistry registry = factory.Services.GetRequiredService<IExternalPluginRuntimeRegistry>();
            LoadedExternalPluginRecord? record = registry.GetRecord(pluginId);
            _ = record.Should().NotBeNull();
            _ = record!.IsLoaded.Should().BeTrue();
            _ = record.IsUnsigned.Should().BeTrue();
            _ = record.AssemblyName.Should().Be(assemblyName);

            IOptions<LocalizationOptions> locOptions = factory.Services.GetRequiredService<IOptions<LocalizationOptions>>();
            _ = locOptions.Value.AdditionalLocalesDirectories.Should().Contain(Path.Combine(pluginDir, "locales"));

            IHostRestartCoordinator restartCoordinator = factory.Services.GetRequiredService<IHostRestartCoordinator>();
            _ = restartCoordinator.Should().BeOfType<HostApplicationRestartCoordinator>();
        }
        finally
        {
            DeleteDirectoryIfExists(tempRoot);
        }
    }
    #endregion

    private static BootstrapOptions CreateBootstrap(
        string rootDir,
        bool disableExternalPlugins,
        bool allowUnsignedLocalPlugins,
        PluginSignaturePolicy signaturePolicy = PluginSignaturePolicy.PreferPqcWithFallback) =>
        new()
        {
            Paths = new PathBootstrapOptions
            {
                ConfigDir = Path.Combine(rootDir, "config"),
                DataDir = Path.Combine(rootDir, "data"),
                LogDir = Path.Combine(rootDir, "logs"),
                PluginsDir = Path.Combine(rootDir, "plugins"),
                BackupDir = Path.Combine(rootDir, "backups"),
            },
            Security = new SecurityBootstrapOptions
            {
                DisableExternalPlugins = disableExternalPlugins,
                AllowUnsignedLocalPlugins = allowUnsignedLocalPlugins,
                PluginSignaturePolicy = signaturePolicy,
            },
        };

    private static Task WriteManifestAsync(
        string pluginDir,
        PluginPackageManifest manifest,
        CancellationToken cancellationToken) =>
        File.WriteAllBytesAsync(
            Path.Combine(pluginDir, PluginArchiveValidator.PluginManifestFileName),
            JsonSerializer.SerializeToUtf8Bytes(manifest, _jsonOptions),
            cancellationToken);

    private static string CreateTempDirectory()
    {
        string path = Path.Combine(Path.GetTempPath(), $"sa-spl-test-{Guid.NewGuid():N}");
        _ = Directory.CreateDirectory(path);
        return path;
    }

    private static void DeleteDirectoryIfExists(string path)
    {
        if (Directory.Exists(path))
        {
            try
            {
                Directory.Delete(path, recursive: true);
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }
    }

    private sealed class StubPqcCapabilities : IPqcRuntimeCapabilities
    {
        public bool MlKemSupported => false;

        public bool MlDsaSupported => false;

        public bool CompositeMlDsaSupported => false;

        public bool SlhDsaSupported => false;
    }

    private sealed class ExternalPluginWebApplicationFactory(string rootDir) : WebApplicationFactory<Program>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            _ = builder.UseEnvironment("Testing");
            _ = builder.UseSetting("NoWeb", "false");
            _ = builder.UseSetting("Bootstrap:Paths:ConfigDir", Path.Combine(rootDir, "config"));
            _ = builder.UseSetting("Bootstrap:Paths:DataDir", Path.Combine(rootDir, "data"));
            _ = builder.UseSetting("Bootstrap:Paths:LogDir", Path.Combine(rootDir, "logs"));
            _ = builder.UseSetting("Bootstrap:Paths:PluginsDir", Path.Combine(rootDir, "plugins"));
            _ = builder.UseSetting("Bootstrap:Paths:BackupDir", Path.Combine(rootDir, "backups"));
            _ = builder.UseSetting("Bootstrap:Security:AllowUnsignedLocalPlugins", "true");
            _ = builder.UseSetting("Bootstrap:Node:InstanceId", $"ext-host-test-{Guid.NewGuid():N}");
            _ = builder.UseSetting("Bootstrap:Sentry:Enabled", "false");
        }
    }
}
