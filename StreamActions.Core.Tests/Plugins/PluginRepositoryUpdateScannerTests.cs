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
using Microsoft.Extensions.Time.Testing;
using StreamActions.Core.Configuration;
using StreamActions.Core.Entities.Configuration;
using StreamActions.Core.Http;
using StreamActions.Core.Plugins;
using StreamActions.Core.Security;
using StreamActions.Core.Workspaces;
using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using Xunit;

namespace StreamActions.Core.Tests.Plugins;

/// <summary>
/// Unit and integration tests for <see cref="PluginRepositoryUpdateScanner"/>.
/// </summary>
public sealed class PluginRepositoryUpdateScannerTests
{
    private static readonly JsonSerializerOptions _jsonOptions = new(JsonSerializerDefaults.Web);

    #region ScanNowAsync

    [Fact]
    [Trait("Member", "ScanNowAsync")]
    public async Task ScanNowAsyncSupportsETag304FilteringAndDetectsCompatibleSemVerUpdates()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string tempRoot = CreateTempDirectory();
        try
        {
            string pluginsDir = Path.Combine(tempRoot, "plugins");
            string installedDir = PluginStagingLayout.GetInstalledPluginDirectory(pluginsDir, "com.example.ext");
            _ = Directory.CreateDirectory(installedDir);
            PluginPackageManifest installedManifest = new("com.example.ext", "Ext Plugin", "1.0.0", "1.0.0", "Ext.dll");
            await File.WriteAllBytesAsync(
                Path.Combine(installedDir, "plugin.json"),
                JsonSerializer.SerializeToUtf8Bytes(installedManifest, _jsonOptions),
                ct);

            PluginSignatureService sigService = new(new StubPqcCapabilities());
            PluginSigningKeyPair keyPair = sigService.GenerateKeyPair(PluginSignatureAlgorithms.Es256);
            PluginSigningCredential cred = new(keyPair.KeyId, keyPair.Algorithm, keyPair.PrivateKeyPem);

            PluginRepositoryIndex index = new(
                SchemaVersion: 1,
                RepositoryId: "official",
                Name: "Official Feed",
                GeneratedAtUtc: DateTimeOffset.UtcNow,
                Packages:
                [
                    new PluginRepositoryPackageEntry(
                        Id: "com.example.ext",
                        Name: "Ext Plugin",
                        Versions:
                        [
                            new PluginRepositoryVersionEntry("1.0.0", "1.0.0", "http://repo.example.com/ext-1.0.0.saplugin"),
                            new PluginRepositoryVersionEntry("1.2.0", "1.0.0", "http://repo.example.com/ext-1.2.0.saplugin", ReleaseNotesUrl: "https://example.com/notes/1.2.0"),
                            new PluginRepositoryVersionEntry("2.0.0", "2.0.0", "http://repo.example.com/ext-2.0.0.saplugin"),
                        ]),
                ]);

            byte[] indexBytes = JsonSerializer.SerializeToUtf8Bytes(index, _jsonOptions);
            string indexSha = Convert.ToHexStringLower(SHA256.HashData(indexBytes));
            PluginSignatureEnvelope indexSig = sigService.CreateSignedEnvelope("official", "1.0.0", indexSha, [cred]);
            byte[] indexSigBytes = JsonSerializer.SerializeToUtf8Bytes(indexSig, _jsonOptions);

            const string etagValue = "\"idx-v1\"";
            int indexDownloads = 0;
            int sigDownloads = 0;

            EphemeralKestrelServer server = await EphemeralKestrelServer.StartAsync(app =>
            {
                _ = app.MapGet("/index.json", (HttpContext ctx) =>
                {
                    ctx.Response.Headers.ETag = etagValue;
                    string? ifNoneMatch = ctx.Request.Headers.IfNoneMatch.FirstOrDefault();
                    if (string.Equals(ifNoneMatch, etagValue, StringComparison.Ordinal))
                    {
                        return Results.StatusCode(StatusCodes.Status304NotModified);
                    }

                    _ = Interlocked.Increment(ref indexDownloads);
                    return Results.Bytes(indexBytes, "application/json");
                });
                _ = app.MapGet("/index.json.sig", () =>
                {
                    _ = Interlocked.Increment(ref sigDownloads);
                    return Results.Bytes(indexSigBytes, "application/json");
                });
            }, ct).ConfigureAwait(true);

            await using (server.ConfigureAwait(true))
            {
                FakeTimeProvider timeProvider = new(new DateTimeOffset(2026, 12, 25, 4, 0, 0, TimeSpan.Zero));
                using SafeExternalHttpClient httpClient = CreateTestHttpClient(server.Port, timeProvider);
                (PluginRepositoryUpdateScanner scanner, PluginRepositoryManager manager, _, PluginTrustedKeyMirror mirror) = CreateScanner(
                    tempRoot,
                    httpClient,
                    sigService,
                    timeProvider,
                    allowUnsignedLocalPlugins: true,
                    allowInsecureHttpForTests: true);
                using PluginTrustedKeyMirror mirrorScope = mirror;
                using PluginRepositoryUpdateScanner scannerScope = scanner;

                await manager.AddOrUpdateTrustedKeyAsync(new PluginTrustedKey(keyPair.KeyId, "pub", keyPair.Algorithm, keyPair.PublicKeyPem), ct);
                await manager.AddOrUpdateRepositoryAsync(new PluginRepositorySource("official", "Official", "http://repo.example.com/index.json"), ct);

                PluginUpdateAvailabilitySnapshot first = await scanner.ScanNowAsync(ct);
                _ = first.LastCheckedAtUtc.Should().Be(timeProvider.GetUtcNow());
                _ = first.AvailableUpdates.Should().ContainSingle().Which.Should().BeEquivalentTo(new AvailablePluginUpdate(
                    "com.example.ext",
                    "1.0.0",
                    "1.2.0",
                    "https://example.com/notes/1.2.0"));
                _ = indexDownloads.Should().Be(1);
                _ = sigDownloads.Should().Be(1);

                timeProvider.Advance(TimeSpan.FromMinutes(30));
                PluginUpdateAvailabilitySnapshot second = await scanner.ScanNowAsync(ct);
                _ = second.LastCheckedAtUtc.Should().Be(timeProvider.GetUtcNow());
                _ = second.AvailableUpdates.Should().ContainSingle(static u => u.LatestVersion == "1.2.0");
                _ = indexDownloads.Should().Be(1);
                _ = sigDownloads.Should().Be(1);
            }
        }
        finally
        {
            DeleteDirectoryIfExists(tempRoot);
        }
    }

    [Fact]
    [Trait("Member", "ScanNowAsync")]
    public async Task ScanNowAsyncRejectsUntrustedIndexSignature()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string tempRoot = CreateTempDirectory();
        try
        {
            string pluginsDir = Path.Combine(tempRoot, "plugins");
            string installedDir = PluginStagingLayout.GetInstalledPluginDirectory(pluginsDir, "com.example.ext");
            _ = Directory.CreateDirectory(installedDir);
            PluginPackageManifest installedManifest = new("com.example.ext", "Ext Plugin", "1.0.0", "1.0.0", "Ext.dll");
            await File.WriteAllBytesAsync(
                Path.Combine(installedDir, "plugin.json"),
                JsonSerializer.SerializeToUtf8Bytes(installedManifest, _jsonOptions),
                ct);

            PluginSignatureService sigService = new(new StubPqcCapabilities());
            PluginSigningKeyPair untrustedKey = sigService.GenerateKeyPair(PluginSignatureAlgorithms.Es256);

            PluginRepositoryIndex index = new(
                1,
                "official",
                "Official",
                DateTimeOffset.UtcNow,
                [
                    new PluginRepositoryPackageEntry(
                        "com.example.ext",
                        "Ext Plugin",
                        Versions: [new PluginRepositoryVersionEntry("9.9.9", "1.0.0", "http://repo.example.com/ext.saplugin")]),
                ]);
            byte[] indexBytes = JsonSerializer.SerializeToUtf8Bytes(index, _jsonOptions);
            string indexSha = Convert.ToHexStringLower(SHA256.HashData(indexBytes));
            PluginSignatureEnvelope untrustedSig = sigService.CreateSignedEnvelope(
                "official",
                "1.0.0",
                indexSha,
                [new PluginSigningCredential(untrustedKey.KeyId, untrustedKey.Algorithm, untrustedKey.PrivateKeyPem)]);
            byte[] sigBytes = JsonSerializer.SerializeToUtf8Bytes(untrustedSig, _jsonOptions);

            EphemeralKestrelServer server = await EphemeralKestrelServer.StartAsync(app =>
            {
                _ = app.MapGet("/index.json", () => Results.Bytes(indexBytes, "application/json"));
                _ = app.MapGet("/index.json.sig", () => Results.Bytes(sigBytes, "application/json"));
            }, ct).ConfigureAwait(true);

            await using (server.ConfigureAwait(true))
            {
                FakeTimeProvider timeProvider = new(new DateTimeOffset(2026, 12, 25, 5, 0, 0, TimeSpan.Zero));
                using SafeExternalHttpClient httpClient = CreateTestHttpClient(server.Port, timeProvider);
                (PluginRepositoryUpdateScanner scanner, PluginRepositoryManager manager, _, PluginTrustedKeyMirror mirror) = CreateScanner(
                    tempRoot,
                    httpClient,
                    sigService,
                    timeProvider,
                    allowUnsignedLocalPlugins: true,
                    allowInsecureHttpForTests: true);
                using PluginTrustedKeyMirror mirrorScope = mirror;
                using PluginRepositoryUpdateScanner scannerScope = scanner;

                await manager.AddOrUpdateRepositoryAsync(new PluginRepositorySource("official", "Official", "http://repo.example.com/index.json"), ct);

                PluginUpdateAvailabilitySnapshot snapshot = await scanner.ScanNowAsync(ct);
                _ = snapshot.AvailableUpdates.Should().BeEmpty();
            }
        }
        finally
        {
            DeleteDirectoryIfExists(tempRoot);
        }
    }

    #endregion

    #region StartAsync

    [Fact]
    [Trait("Member", "StartAsync")]
    public async Task PeriodicTimerUsesFakeTimeProviderAndInstanceSettingsInterval()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string tempRoot = CreateTempDirectory();
        try
        {
            string pluginsDir = Path.Combine(tempRoot, "plugins");
            string installedDir = PluginStagingLayout.GetInstalledPluginDirectory(pluginsDir, "com.example.ext");
            _ = Directory.CreateDirectory(installedDir);
            PluginPackageManifest installedManifest = new("com.example.ext", "Ext Plugin", "1.0.0", "1.0.0", "Ext.dll");
            await File.WriteAllBytesAsync(
                Path.Combine(installedDir, "plugin.json"),
                JsonSerializer.SerializeToUtf8Bytes(installedManifest, _jsonOptions),
                ct);

            PluginSignatureService sigService = new(new StubPqcCapabilities());
            PluginSigningKeyPair keyPair = sigService.GenerateKeyPair(PluginSignatureAlgorithms.Es256);
            PluginRepositoryIndex index = new(
                1,
                "official",
                "Official",
                DateTimeOffset.UtcNow,
                [
                    new PluginRepositoryPackageEntry(
                        "com.example.ext",
                        "Ext Plugin",
                        Versions: [new PluginRepositoryVersionEntry("1.1.0", "1.0.0", "http://repo.example.com/ext-1.1.0.saplugin")]),
                ]);
            byte[] indexBytes = JsonSerializer.SerializeToUtf8Bytes(index, _jsonOptions);
            string indexSha = Convert.ToHexStringLower(SHA256.HashData(indexBytes));
            PluginSignatureEnvelope indexSig = sigService.CreateSignedEnvelope(
                "official",
                "1.0.0",
                indexSha,
                [new PluginSigningCredential(keyPair.KeyId, keyPair.Algorithm, keyPair.PrivateKeyPem)]);
            byte[] indexSigBytes = JsonSerializer.SerializeToUtf8Bytes(indexSig, _jsonOptions);

            EphemeralKestrelServer server = await EphemeralKestrelServer.StartAsync(app =>
            {
                _ = app.MapGet("/index.json", () => Results.Bytes(indexBytes, "application/json"));
                _ = app.MapGet("/index.json.sig", () => Results.Bytes(indexSigBytes, "application/json"));
            }, ct).ConfigureAwait(true);

            await using (server.ConfigureAwait(true))
            {
                FakeTimeProvider timeProvider = new(new DateTimeOffset(2026, 12, 25, 6, 0, 0, TimeSpan.Zero));
                StubInstanceSettingsService settingsService = new(new InstanceSettings
                {
                    PluginUpdateAutoScanEnabled = true,
                    PluginUpdateScanIntervalMinutes = 60,
                });

                using SafeExternalHttpClient httpClient = CreateTestHttpClient(server.Port, timeProvider);
                (PluginRepositoryUpdateScanner scanner, PluginRepositoryManager manager, _, PluginTrustedKeyMirror mirror) = CreateScanner(
                    tempRoot,
                    httpClient,
                    sigService,
                    timeProvider,
                    settingsService,
                    allowUnsignedLocalPlugins: true,
                    allowInsecureHttpForTests: true);
                using PluginTrustedKeyMirror mirrorScope = mirror;

                await manager.AddOrUpdateTrustedKeyAsync(new PluginTrustedKey(keyPair.KeyId, "pub", keyPair.Algorithm, keyPair.PublicKeyPem), ct);
                await manager.AddOrUpdateRepositoryAsync(new PluginRepositorySource("official", "Official", "http://repo.example.com/index.json"), ct);

                TaskCompletionSource scanCompleted = new(TaskCreationOptions.RunContinuationsAsynchronously);
                scanner.ScanCompletedForTests += () => _ = scanCompleted.TrySetResult();

                await scanner.StartAsync(ct);
                try
                {
                    timeProvider.Advance(TimeSpan.FromMinutes(60));
                    await scanCompleted.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);

                    PluginUpdateAvailabilitySnapshot snapshot = await scanner.GetLatestSnapshotAsync(ct);
                    _ = snapshot.AvailableUpdates.Should().ContainSingle(static u => u.PluginId == "com.example.ext" && u.LatestVersion == "1.1.0");
                }
                finally
                {
                    await scanner.StopAsync(ct);
                    scanner.Dispose();
                }
            }
        }
        finally
        {
            DeleteDirectoryIfExists(tempRoot);
        }
    }

    #endregion

    #region StopAsync

    [Fact]
    [Trait("Member", "StopAsync")]
    public async Task StopAsyncWhenCalledAfterDisposeOrConcurrentlyIsIdempotentAndDoesNotThrowObjectDisposedException()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string tempRoot = CreateTempDirectory();
        try
        {
            FakeTimeProvider timeProvider = new(new DateTimeOffset(2026, 12, 25, 7, 0, 0, TimeSpan.Zero));
            PluginSignatureService sigService = new(new StubPqcCapabilities());
            using SafeExternalHttpClient httpClient = CreateTestHttpClient(kestrelPort: 80, timeProvider);
            (PluginRepositoryUpdateScanner scanner, _, _, PluginTrustedKeyMirror mirror) = CreateScanner(
                tempRoot,
                httpClient,
                sigService,
                timeProvider,
                allowUnsignedLocalPlugins: true,
                allowInsecureHttpForTests: true);
            using PluginTrustedKeyMirror mirrorScope = mirror;

            await scanner.StartAsync(ct);

            // Simulate host shutdown race where DI disposes the hosted service before StopAsync runs.
            scanner.Dispose();

            Func<Task> stopAfterDispose = () => scanner.StopAsync(ct);
            _ = await stopAfterDispose.Should().NotThrowAsync();

            // Repeated Dispose calls must also remain idempotent.
            Action disposeAgain = scanner.Dispose;
            _ = disposeAgain.Should().NotThrow();
        }
        finally
        {
            DeleteDirectoryIfExists(tempRoot);
        }
    }

    #endregion

    private static (PluginRepositoryUpdateScanner Scanner, PluginRepositoryManager Manager, InMemoryPluginRepositoryStore Store, PluginTrustedKeyMirror Mirror) CreateScanner(
        string rootDir,
        ISafeExternalHttpClient httpClient,
        PluginSignatureService sigService,
        TimeProvider timeProvider,
        IInstanceSettingsService? instanceSettingsService = null,
        bool allowUnsignedLocalPlugins = false,
        bool allowInsecureHttpForTests = false)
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
                DisableExternalPlugins = false,
                AllowUnsignedLocalPlugins = allowUnsignedLocalPlugins,
                PluginSignaturePolicy = PluginSignaturePolicy.PreferPqcWithFallback,
            },
        });

        InMemoryPluginRepositoryStore store = new(timeProvider);
        PluginTrustedKeyMirror mirror = new(bootstrap, timeProvider);
        PluginArchiveValidator validator = new(sigService);
        PluginRepositoryManager manager = new(
            store,
            httpClient,
            sigService,
            validator,
            bootstrap,
            mirror,
            NullLogger<PluginRepositoryManager>.Instance,
            pluginManager: null,
            timeProvider,
            hostApiVersion: new Version(1, 0, 0),
            hostVersion: new Version(1, 0, 0),
            allowInsecureHttpForTests: allowInsecureHttpForTests);

        PluginRepositoryUpdateScanner scanner = new(
            store,
            manager,
            bootstrap,
            timeProvider,
            NullLogger<PluginRepositoryUpdateScanner>.Instance,
            instanceSettingsService,
            hostApiVersion: new Version(1, 0, 0),
            hostVersion: new Version(1, 0, 0));

        return (scanner, manager, store, mirror);
    }

    private static SafeExternalHttpClient CreateTestHttpClient(int kestrelPort, TimeProvider timeProvider) =>
        new(
            new SecretRedactor(),
            timeProvider,
            NullLogger<SafeExternalHttpClient>.Instance,
            secretVault: null,
            resolveHostAddressesAsync: (_, _) => ValueTask.FromResult(new[] { IPAddress.Parse("93.184.216.34") }),
            rewriteTestEndPoint: _ => new IPEndPoint(IPAddress.Loopback, kestrelPort));

    private static string CreateTempDirectory()
    {
        string path = Path.Combine(Path.GetTempPath(), $"sa-scanner-test-{Guid.NewGuid():N}");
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

    private sealed class StubInstanceSettingsService(InstanceSettings initial) : IInstanceSettingsService
    {
        private InstanceSettings _current = initial;

        public event EventHandler<InstanceSettingsChangedEventArgs>? SettingsChanged;

        public ValueTask<InstanceSettings> GetAsync(CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._current);

        public ValueTask UpdateAsync(InstanceSettings settings, CancellationToken cancellationToken = default)
        {
            this._current = settings;
            this.SettingsChanged?.Invoke(this, new InstanceSettingsChangedEventArgs(settings));
            return ValueTask.CompletedTask;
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
