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

using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Sentry.Protocol;
using StreamActions.Core.Configuration;
using StreamActions.Core.Plugins;
using StreamActions.Core.Security;
using StreamActions.Daemon.Cli;
using StreamActions.Daemon.Platforms;
using StreamActions.Daemon.Plugins;
using StreamActions.Daemon.Security;
using StreamActions.Daemon.Services;
using StreamActions.Daemon.Telemetry;
using StreamActions.Daemon.Tests.Plugins;
using StreamActions.Scripting.Runtime;
using StreamActions.Twitch.Api.Common;
using StreamActions.Twitch.UI.Abstractions;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using Xunit;

namespace StreamActions.Daemon.Tests;

/// <summary>
/// Unit tests covering Twitch session lease bridging, external plugin loader validation,
/// Sentry bootstrap filtering, local IPC helpers, CLI configuration wiring, root key Base64 decoding,
/// and plugin assembly probing in <c>StreamActions.Daemon</c>.
/// </summary>
public sealed class DaemonCoverageTests
{
    /// <summary>
    /// Shared JSON serializer options for test manifest generation.
    /// </summary>
    private static readonly JsonSerializerOptions _manifestJsonOptions = new(JsonSerializerDefaults.Web);

    #region TwitchUiSessionLeaseProvider

    /// <summary>
    /// Verifies constructor guards, missing-provider/null-lease scope cleanup, exception propagation with cleanup,
    /// and idempotent sync/async lease disposal on <see cref="TwitchUiSessionLeaseProvider"/>.
    /// </summary>
    [Fact]
    [Trait("Member", "AcquireSessionAsync")]
    public async Task TwitchUiSessionLeaseProvider_AcquireAndDispose_CoversAllOutcomesAndDisposesScopes()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;

        Action nullCtor = () => _ = new TwitchUiSessionLeaseProvider(null!);
        _ = nullCtor.Should().Throw<ArgumentNullException>().WithParameterName("scopeFactory");

        Guid workspaceId = Guid.CreateVersion7();

        // Missing ITwitchWorkspaceSessionProvider returns null and disposes scope.
        int missingProviderDisposed = 0;
        using (ServiceProvider sp = new ServiceCollection().BuildServiceProvider())
        {
            TrackingScopeFactory factory = new(sp.GetRequiredService<IServiceScopeFactory>(), () => Interlocked.Increment(ref missingProviderDisposed));
            TwitchUiSessionLeaseProvider provider = new(factory);
            _ = (await provider.AcquireSessionAsync(workspaceId, ct)).Should().BeNull();
            _ = missingProviderDisposed.Should().Be(1);
        }

        // Provider returning null lease disposes scope.
        int nullLeaseDisposed = 0;
        using (ServiceProvider sp = new ServiceCollection()
            .AddScoped<ITwitchWorkspaceSessionProvider>(_ => new StubTwitchWorkspaceProvider(null))
            .BuildServiceProvider())
        {
            TrackingScopeFactory factory = new(sp.GetRequiredService<IServiceScopeFactory>(), () => Interlocked.Increment(ref nullLeaseDisposed));
            TwitchUiSessionLeaseProvider provider = new(factory);
            _ = (await provider.AcquireSessionAsync(workspaceId, ct)).Should().BeNull();
            _ = nullLeaseDisposed.Should().Be(1);
        }

        // Provider throwing disposes scope and rethrows.
        int throwDisposed = 0;
        using (ServiceProvider sp = new ServiceCollection()
            .AddScoped<ITwitchWorkspaceSessionProvider>(_ => new ThrowingTwitchWorkspaceProvider())
            .BuildServiceProvider())
        {
            TrackingScopeFactory factory = new(sp.GetRequiredService<IServiceScopeFactory>(), () => Interlocked.Increment(ref throwDisposed));
            TwitchUiSessionLeaseProvider provider = new(factory);
            Func<Task> act = async () => _ = await provider.AcquireSessionAsync(workspaceId, ct).ConfigureAwait(false);
            _ = await act.Should().ThrowAsync<InvalidOperationException>().WithMessage("session-boom");
            _ = throwDisposed.Should().Be(1);
        }

        // Valid lease exposes Session and handles idempotent Dispose().
        int syncDisposed = 0;
        using (TwitchSession session = new())
        using (ServiceProvider sp = new ServiceCollection()
            .AddScoped<ITwitchWorkspaceSessionProvider>(_ => new StubTwitchWorkspaceProvider(new TwitchWorkspaceSessionLease(session, "b1", "broadcaster", ownsSession: false)))
            .BuildServiceProvider())
        {
            TrackingScopeFactory factory = new(sp.GetRequiredService<IServiceScopeFactory>(), () => Interlocked.Increment(ref syncDisposed));
            TwitchUiSessionLeaseProvider provider = new(factory);
            ITwitchSessionLease? lease = await provider.AcquireSessionAsync(workspaceId, ct);
            _ = lease.Should().NotBeNull();
            _ = lease!.Session.Should().BeSameAs(session);
            lease.Dispose();
            lease.Dispose();
            _ = syncDisposed.Should().Be(1);
        }

        // Valid lease handles idempotent DisposeAsync().
        int asyncDisposed = 0;
        using (TwitchSession session = new())
        using (ServiceProvider sp = new ServiceCollection()
            .AddScoped<ITwitchWorkspaceSessionProvider>(_ => new StubTwitchWorkspaceProvider(new TwitchWorkspaceSessionLease(session, "b2", "broadcaster2", ownsSession: false)))
            .BuildServiceProvider())
        {
            TrackingScopeFactory factory = new(sp.GetRequiredService<IServiceScopeFactory>(), () => Interlocked.Increment(ref asyncDisposed));
            TwitchUiSessionLeaseProvider provider = new(factory);
            ITwitchSessionLease? lease = await provider.AcquireSessionAsync(workspaceId, ct);
            _ = lease.Should().NotBeNull();
            await lease!.DisposeAsync();
            await lease.DisposeAsync();
            _ = asyncDisposed.Should().Be(1);
        }
    }

    #endregion

    #region StartupPluginLoader

    /// <summary>
    /// Verifies <see cref="StartupPluginLoader"/> validation, dropped-archive handling, signed digest resolution,
    /// classical fallback warnings, and malformed metadata rejection branches.
    /// </summary>
    [Fact]
    [Trait("Member", "DiscoverAndLoad")]
    public async Task StartupPluginLoader_DroppedArchivesAndManifestValidation_CoversFailureAndFallbackPaths()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string tempRoot = CreateTempDirectory("sa-spl-cov");
        try
        {
            string pluginsDir = Path.Combine(tempRoot, "plugins");
            _ = Directory.CreateDirectory(pluginsDir);

            string sampleDllPath = Path.Combine(tempRoot, "SampleCovPlugin.dll");
            TestPluginAssemblyEmitter.EmitPluginStartupAssembly(sampleDllPath, "SampleCovPlugin");
            byte[] sampleDllBytes = await File.ReadAllBytesAsync(sampleDllPath, ct);

            // 1. Dropped archive with invalid companion .saplugin.sig JSON.
            await File.WriteAllBytesAsync(Path.Combine(pluginsDir, "bad-sig.saplugin"), [1, 2, 3], ct);
            await File.WriteAllTextAsync(Path.Combine(pluginsDir, "bad-sig.saplugin.sig"), "{not-json", ct);

            // 2. Dropped archive with corrupt ZIP payload.
            await File.WriteAllBytesAsync(Path.Combine(pluginsDir, "corrupt.saplugin"), [0xDE, 0xAD, 0xBE, 0xEF], ct);

            // 3. Dropped valid archive whose target directory already exists (skipped without error).
            string existingTarget = Path.Combine(pluginsDir, "com.example.exists");
            _ = Directory.CreateDirectory(existingTarget);
            byte[] existsArchive = TestPluginAssemblyEmitter.CreatePackageArchiveBytes(
                new PluginPackageManifest("com.example.exists", "Exists Plugin", "1.0.0", "1.0.0", "Exists.dll"),
                sampleDllBytes);
            await File.WriteAllBytesAsync(Path.Combine(pluginsDir, "com.example.exists.saplugin"), existsArchive, ct);

            // 4. Dropped signed archive with companion ECDSA .saplugin.sig (classical fallback allowed).
            PluginSignatureService sigService = new(new StubPqcCapabilities(supportsComposite: false, supportsMlDsa: false));
            PluginSigningKeyPair keyPair = sigService.GenerateKeyPair(PluginSignatureAlgorithms.Es256);
            PluginSigningCredential credential = new(keyPair.KeyId, keyPair.Algorithm, keyPair.PrivateKeyPem);
            PluginArchiveValidator archiveValidator = new(sigService);
            PluginTrustedKey trustedKey = new(keyPair.KeyId, "pub-cov-1", keyPair.Algorithm, keyPair.PublicKeyPem);

            byte[] signedArchive = TestPluginAssemblyEmitter.CreatePackageArchiveBytes(
                new PluginPackageManifest("com.example.signedcov", "Signed Cov", "1.0.0", "1.0.0", "SignedCov.dll"),
                sampleDllBytes);
            string signedSha256 = Convert.ToHexStringLower(SHA256.HashData(signedArchive));
            PluginSignatureEnvelope signedEnv = sigService.CreateSignedEnvelope("com.example.signedcov", "1.0.0", signedSha256, [credential]);

            await File.WriteAllBytesAsync(Path.Combine(pluginsDir, "com.example.signedcov.saplugin"), signedArchive, ct);
            await File.WriteAllTextAsync(
                Path.Combine(pluginsDir, "com.example.signedcov.saplugin.sig"),
                JsonSerializer.Serialize(signedEnv, PluginStagingLayout.JsonOptions),
                ct);

            // 5. Directory with unreadable/malformed plugin.json.
            string badJsonDir = Path.Combine(pluginsDir, "com.example.badjson");
            _ = Directory.CreateDirectory(badJsonDir);
            await File.WriteAllTextAsync(Path.Combine(badJsonDir, "plugin.json"), "{invalid", ct);

            // 6. Directory with invalid .saplugin.sig envelope JSON.
            string badEnvDir = Path.Combine(pluginsDir, "com.example.badenv");
            _ = Directory.CreateDirectory(badEnvDir);
            await WriteManifestAsync(badEnvDir, new("com.example.badenv", "Bad Env", "1.0.0", "1.0.0", "BadEnv.dll"), ct);
            await File.WriteAllBytesAsync(Path.Combine(badEnvDir, "BadEnv.dll"), sampleDllBytes, ct);
            await File.WriteAllTextAsync(Path.Combine(badEnvDir, PluginStagingLayout.SignatureEnvelopeFileName), "{bad", ct);

            // 7. Directory with signature envelope pluginId mismatch.
            string sigMismatchDir = Path.Combine(pluginsDir, "com.example.sigmismatch");
            _ = Directory.CreateDirectory(sigMismatchDir);
            await WriteManifestAsync(sigMismatchDir, new("com.example.sigmismatch", "Sig Mismatch", "1.0.0", "1.0.0", "SigMismatch.dll"), ct);
            await File.WriteAllBytesAsync(Path.Combine(sigMismatchDir, "SigMismatch.dll"), sampleDllBytes, ct);
            await File.WriteAllTextAsync(
                Path.Combine(sigMismatchDir, PluginStagingLayout.SignatureEnvelopeFileName),
                JsonSerializer.Serialize(signedEnv with { PluginId = "com.example.other" }, PluginStagingLayout.JsonOptions),
                ct);

            // 8. Directory with staged-meta.json mismatch.
            string metaMismatchDir = Path.Combine(pluginsDir, "com.example.metamismatch");
            _ = Directory.CreateDirectory(metaMismatchDir);
            await WriteManifestAsync(metaMismatchDir, new("com.example.metamismatch", "Meta Mismatch", "1.0.0", "1.0.0", "MetaMismatch.dll"), ct);
            await File.WriteAllBytesAsync(Path.Combine(metaMismatchDir, "MetaMismatch.dll"), sampleDllBytes, ct);
            await File.WriteAllTextAsync(
                Path.Combine(metaMismatchDir, PluginStagingLayout.SignatureEnvelopeFileName),
                JsonSerializer.Serialize(signedEnv with { PluginId = "com.example.metamismatch" }, PluginStagingLayout.JsonOptions),
                ct);
            await File.WriteAllTextAsync(
                Path.Combine(metaMismatchDir, PluginStagingLayout.StagedMetadataFileName),
                JsonSerializer.Serialize(
                    new StagedPluginMetadata("com.example.other", "9.9.9", "1.0.0", signedSha256, IsUnsigned: false, StagedPluginOperation.Install, DateTimeOffset.UtcNow),
                    PluginStagingLayout.JsonOptions),
                ct);

            // 9. Directory with signed staged-meta.json but missing .saplugin.sig.
            string missingSigDir = Path.Combine(pluginsDir, "com.example.missingsig");
            _ = Directory.CreateDirectory(missingSigDir);
            await WriteManifestAsync(missingSigDir, new("com.example.missingsig", "Missing Sig", "1.0.0", "1.0.0", "MissingSig.dll"), ct);
            await File.WriteAllBytesAsync(Path.Combine(missingSigDir, "MissingSig.dll"), sampleDllBytes, ct);
            await File.WriteAllTextAsync(
                Path.Combine(missingSigDir, PluginStagingLayout.StagedMetadataFileName),
                JsonSerializer.Serialize(
                    new StagedPluginMetadata("com.example.missingsig", "1.0.0", "1.0.0", signedSha256, IsUnsigned: false, StagedPluginOperation.Install, DateTimeOffset.UtcNow),
                    PluginStagingLayout.JsonOptions),
                ct);

            // 10. Directory with .saplugin.sig and no staged-meta or companion archive.
            string noDigestDir = Path.Combine(pluginsDir, "com.example.nodigest");
            _ = Directory.CreateDirectory(noDigestDir);
            await WriteManifestAsync(noDigestDir, new("com.example.nodigest", "No Digest", "1.0.0", "1.0.0", "NoDigest.dll"), ct);
            await File.WriteAllBytesAsync(Path.Combine(noDigestDir, "NoDigest.dll"), sampleDllBytes, ct);
            await File.WriteAllTextAsync(
                Path.Combine(noDigestDir, PluginStagingLayout.SignatureEnvelopeFileName),
                JsonSerializer.Serialize(signedEnv with { PluginId = "com.example.nodigest" }, PluginStagingLayout.JsonOptions),
                ct);

            // 11. Directory bundling a blocked host assembly.
            string bundledHostDir = Path.Combine(pluginsDir, "com.example.bundled");
            _ = Directory.CreateDirectory(bundledHostDir);
            await WriteManifestAsync(bundledHostDir, new("com.example.bundled", "Bundled", "1.0.0", "1.0.0", "Bundled.dll"), ct);
            await File.WriteAllBytesAsync(Path.Combine(bundledHostDir, "Bundled.dll"), sampleDllBytes, ct);
            await File.WriteAllTextAsync(Path.Combine(bundledHostDir, "StreamActions.Abstractions.dll"), "forbidden", ct);

            BootstrapOptions bootstrap = new()
            {
                Paths = new PathBootstrapOptions
                {
                    DataDir = Path.Combine(tempRoot, "data"),
                    ConfigDir = Path.Combine(tempRoot, "config"),
                    LogDir = Path.Combine(tempRoot, "logs"),
                    PluginsDir = pluginsDir,
                    BackupDir = Path.Combine(tempRoot, "backups"),
                },
                Security = new SecurityBootstrapOptions
                {
                    DisableExternalPlugins = false,
                    AllowUnsignedLocalPlugins = true,
                    PluginSignaturePolicy = PluginSignaturePolicy.PreferPqcWithFallback,
                },
            };
            _ = Directory.CreateDirectory(bootstrap.Paths.ConfigDir);
            using PluginTrustedKeyMirror mirror = new(Options.Create(bootstrap));
            await mirror.SyncAsync([trustedKey], ct);

            StartupPluginLoadResult result = StartupPluginLoader.DiscoverAndLoad(
                bootstrap,
                sigService,
                archiveValidator,
                mirror,
                logger: NullLogger.Instance);

            _ = result.RuntimeRecords.Should().Contain(static r => r.PluginId == "bad-sig" && !r.IsLoaded);
            _ = result.RuntimeRecords.Should().Contain(static r => r.PluginId == "corrupt" && !r.IsLoaded);
            _ = result.RuntimeRecords.Should().Contain(static r => r.PluginId == "com.example.badjson" && !r.IsLoaded);
            _ = result.RuntimeRecords.Should().Contain(static r => r.PluginId == "com.example.badenv" && !r.IsLoaded);
            _ = result.RuntimeRecords.Should().Contain(static r => r.PluginId == "com.example.sigmismatch" && !r.IsLoaded);
            _ = result.RuntimeRecords.Should().Contain(static r => r.PluginId == "com.example.metamismatch" && !r.IsLoaded);
            _ = result.RuntimeRecords.Should().Contain(static r => r.PluginId == "com.example.missingsig" && !r.IsLoaded);
            _ = result.RuntimeRecords.Should().Contain(static r => r.PluginId == "com.example.nodigest" && !r.IsLoaded);
            _ = result.RuntimeRecords.Should().Contain(static r => r.PluginId == "com.example.bundled" && !r.IsLoaded);
        }
        finally
        {
            DeleteTempDirectory(tempRoot);
        }
    }

    /// <summary>
    /// Verifies all validation branches in <c>StartupPluginLoader.ValidateDirectoryManifestAndFiles</c>
    /// and <c>StartupPluginLoader.TryResolveSignedArchiveDigest</c>.
    /// </summary>
    [Fact]
    [Trait("Member", "ValidateDirectoryManifestAndFiles")]
    public void StartupPluginLoader_ValidateManifestAndDigest_CoversRejectionAndMatchBranches()
    {
        string tempRoot = CreateTempDirectory("sa-spl-val");
        try
        {
            string pluginsDir = Path.Combine(tempRoot, "plugins");
            string pluginDir = Path.Combine(pluginsDir, "com.example.val");
            _ = Directory.CreateDirectory(pluginDir);
            string entryDll = Path.Combine(pluginDir, "Entry.dll");
            File.WriteAllText(entryDll, "dll");

            MethodInfo validate = typeof(StartupPluginLoader).GetMethod("ValidateDirectoryManifestAndFiles", BindingFlags.NonPublic | BindingFlags.Static)!;
            Version hostApi = new(1, 0, 0);

            PluginPackageManifest[] invalidManifests =
            [
                new("INVALID SLUG", "Name", "1.0.0", "1.0.0", "Entry.dll"),
                new("com.example.val", "   ", "1.0.0", "1.0.0", "Entry.dll"),
                new("com.example.val", "Name", "not-semver", "1.0.0", "Entry.dll"),
                new("com.example.val", "Name", "1.0.0", "not-semver", "Entry.dll"),
                new("com.example.val", "Name", "1.0.0", "9.0.0", "Entry.dll"),
                new("com.example.val", "Name", "1.0.0", "1.0.0", "Entry.dll", MinHostVersion: "bad-ver"),
                new("com.example.val", "Name", "1.0.0", "1.0.0", "Entry.dll", MinHostVersion: "9.9.9"),
                new("com.example.val", "Name", "1.0.0", "1.0.0", " "),
                new("com.example.val", "Name", "1.0.0", "1.0.0", "sub\\Entry.dll"),
                new("com.example.val", "Name", "1.0.0", "1.0.0", "../Entry.dll"),
                new("com.example.val", "Name", "1.0.0", "1.0.0", "StreamActions.Abstractions.dll"),
                new("com.example.val", "Name", "1.0.0", "1.0.0", "Missing.dll"),
            ];

            foreach (PluginPackageManifest manifest in invalidManifests)
            {
                object?[] args = [manifest, pluginDir, hostApi, "1.0.0", null, null, null, null, null];
                bool ok = (bool)validate.Invoke(null, args)!;
                _ = ok.Should().BeFalse($"manifest {manifest.Id}/{manifest.Name}/{manifest.Version}/{manifest.PluginApiVersion}/{manifest.MinHostVersion}/{manifest.EntryAssembly} should fail");
                _ = ((string?)args[8]).Should().NotBeNullOrWhiteSpace();
            }

            // Valid manifest passes.
            object?[] validArgs = [new PluginPackageManifest("com.example.val", "Name", "1.0.0", "1.0.0", "Entry.dll"), pluginDir, hostApi, "1.0.0", null, null, null, null, null];
            _ = ((bool)validate.Invoke(null, validArgs)!).Should().BeTrue();

            // TryResolveSignedArchiveDigest branches: neither, mismatch, match (in-dir and sibling), staged-meta only.
            MethodInfo resolveDigest = typeof(StartupPluginLoader).GetMethod("TryResolveSignedArchiveDigest", BindingFlags.NonPublic | BindingFlags.Static)!;

            object?[] noneArgs = [pluginsDir, pluginDir, "com.example.val", null, null, null];
            _ = ((bool)resolveDigest.Invoke(null, noneArgs)!).Should().BeFalse();

            StagedPluginMetadata metaOnly = new("com.example.val", "1.0.0", "1.0.0", "abcd1234", IsUnsigned: false, StagedPluginOperation.Install, DateTimeOffset.UtcNow);
            object?[] metaArgs = [pluginsDir, pluginDir, "com.example.val", metaOnly, null, null];
            _ = ((bool)resolveDigest.Invoke(null, metaArgs)!).Should().BeTrue();
            _ = ((string?)metaArgs[4]).Should().Be("abcd1234");

            string siblingPkg = Path.Combine(pluginsDir, "com.example.val.saplugin");
            File.WriteAllBytes(siblingPkg, [10, 20, 30]);
            string siblingHash = Convert.ToHexStringLower(SHA256.HashData([10, 20, 30]));

            object?[] mismatchArgs = [pluginsDir, pluginDir, "com.example.val", metaOnly, null, null];
            _ = ((bool)resolveDigest.Invoke(null, mismatchArgs)!).Should().BeFalse();

            object?[] siblingMatchArgs = [pluginsDir, pluginDir, "com.example.val", metaOnly with { Sha256 = siblingHash }, null, null];
            _ = ((bool)resolveDigest.Invoke(null, siblingMatchArgs)!).Should().BeTrue();
            _ = ((string?)siblingMatchArgs[4]).Should().Be(siblingHash);

            string inDirPkg = Path.Combine(pluginDir, "com.example.val.saplugin");
            File.WriteAllBytes(inDirPkg, [40, 50]);
            string inDirHash = Convert.ToHexStringLower(SHA256.HashData([40, 50]));
            object?[] inDirMatchArgs = [pluginsDir, pluginDir, "com.example.val", metaOnly with { Sha256 = inDirHash }, null, null];
            _ = ((bool)resolveDigest.Invoke(null, inDirMatchArgs)!).Should().BeTrue();
            _ = ((string?)inDirMatchArgs[4]).Should().Be(inDirHash);

            // IsDirectoryLinkSafe on a regular directory returns true.
            MethodInfo linkSafe = typeof(StartupPluginLoader).GetMethod("IsDirectoryLinkSafe", BindingFlags.NonPublic | BindingFlags.Static)!;
            _ = ((bool)linkSafe.Invoke(null, [new DirectoryInfo(pluginDir), pluginsDir])!).Should().BeTrue();
        }
        finally
        {
            DeleteTempDirectory(tempRoot);
        }
    }

    #endregion

    #region SentryBootstrapInitializer

    /// <summary>
    /// Verifies <see cref="SentryBootstrapInitializer"/> config file merging, opt-in behavior,
    /// event/exception/tag dropping, secret scrubbing, and breadcrumb scrubbing.
    /// </summary>
    [Fact]
    [Trait("Member", "FilterAndScrubEvent")]
    public void SentryBootstrapInitializer_ApplyBootstrapAndFilterScrub_CoversAllBranches()
    {
        string tempRoot = CreateTempDirectory("sa-sentry-cov");
        try
        {
            string configDir = Path.Combine(tempRoot, "config");
            string dataDir = Path.Combine(tempRoot, "data");
            _ = Directory.CreateDirectory(configDir);
            _ = Directory.CreateDirectory(dataDir);

            // Missing file returns null; malformed JSON returns null.
            _ = SentryBootstrapInitializer.LoadBootstrapConfig(configDir).Should().BeNull();
            File.WriteAllText(Path.Combine(configDir, SentryBootstrapInitializer.BootstrapFileName), "{bad-json");
            _ = SentryBootstrapInitializer.LoadBootstrapConfig(configDir).Should().BeNull();

            // Valid file merges empty fields without overwriting explicit values.
            File.WriteAllText(
                Path.Combine(configDir, SentryBootstrapInitializer.BootstrapFileName),
                """
                {
                  "enabled": true,
                  "dsn": "https://key@example.invalid/1",
                  "environment": "staging",
                  "tracesSampleRate": 0.25
                }
                """);

            BootstrapOptions bootstrap = new()
            {
                Paths = new PathBootstrapOptions { ConfigDir = configDir, DataDir = dataDir },
                Sentry = new SentryBootstrapOptions(),
            };
            SentryBootstrapInitializer.ApplyBootstrapFileToOptions(bootstrap, sentryOptIn: false);
            _ = bootstrap.Sentry.Enabled.Should().BeTrue();
            _ = bootstrap.Sentry.Dsn.Should().Be("https://key@example.invalid/1");
            _ = bootstrap.Sentry.Environment.Should().Be("staging");
            _ = bootstrap.Sentry.TracesSampleRate.Should().BeApproximately(0.25d, 0.0001d);

            // CLI opt-in forces enabled.
            BootstrapOptions optInBootstrap = new()
            {
                Paths = new PathBootstrapOptions { ConfigDir = Path.Combine(tempRoot, "missing"), DataDir = dataDir },
                Sentry = new SentryBootstrapOptions { Enabled = false },
            };
            SentryBootstrapInitializer.ApplyBootstrapFileToOptions(optInBootstrap, sentryOptIn: true);
            _ = optInBootstrap.Sentry.Enabled.Should().BeTrue();

            SecretRedactor redactor = new();
            redactor.RegisterSecret("super-secret-value");

            SentryOptions options = SentryBootstrapInitializer.BuildOptions(bootstrap, redactor, isUpstreamOnly: true);
            _ = options.Environment.Should().Be("staging");
            _ = options.SendDefaultPii.Should().BeFalse();

            // Disabled returns null handle.
            BootstrapOptions disabled = new()
            {
                Paths = new PathBootstrapOptions { ConfigDir = configDir, DataDir = dataDir },
                Sentry = new SentryBootstrapOptions { Enabled = false, Dsn = string.Empty },
            };
            _ = SentryBootstrapInitializer.InitializePreDatabase(disabled, redactor).Should().BeNull();

            // Filtered events: OperationCanceledException, AggregateException(TaskCanceledException), streamer_space, third_party.
            _ = SentryBootstrapInitializer.FilterAndScrubEvent(new SentryEvent(new OperationCanceledException()), redactor, isUpstreamOnly: true).Should().BeNull();
            _ = SentryBootstrapInitializer.FilterAndScrubEvent(new SentryEvent(new AggregateException(new TaskCanceledException())), redactor, isUpstreamOnly: true).Should().BeNull();

            InvalidOperationException streamerEx = new("err");
            streamerEx.Data["streamactions.streamer_space"] = true;
            _ = SentryBootstrapInitializer.FilterAndScrubEvent(new SentryEvent(streamerEx), redactor, isUpstreamOnly: true).Should().BeNull();

            InvalidOperationException thirdPartyEx = new("plugin err");
            thirdPartyEx.Data["plugin.third_party"] = true;
            _ = SentryBootstrapInitializer.FilterAndScrubEvent(new SentryEvent(thirdPartyEx), redactor, isUpstreamOnly: true).Should().BeNull();

            SentryEvent thirdPartyTagEvent = new()
            {
                Message = new SentryMessage { Message = "tok=super-secret-value", Formatted = "fmt=super-secret-value" },
            };
            thirdPartyTagEvent.SetTag("plugin.third_party", "true");
            _ = SentryBootstrapInitializer.FilterAndScrubEvent(thirdPartyTagEvent, redactor, isUpstreamOnly: true).Should().BeNull();

            SentryEvent keptThirdParty = SentryBootstrapInitializer.FilterAndScrubEvent(thirdPartyTagEvent, redactor, isUpstreamOnly: false)!;
            _ = keptThirdParty.Should().NotBeNull();
            _ = keptThirdParty.Message!.Message.Should().NotContain("super-secret-value");
            _ = keptThirdParty.Message.Formatted.Should().NotContain("super-secret-value");

            // Scrubs SentryExceptions and Extra string entries.
            SentryEvent scrubbed = new()
            {
                Message = new SentryMessage { Message = "hello super-secret-value" },
                SentryExceptions = [new SentryException { Type = "System.InvalidOperationException", Value = "bad super-secret-value" }],
            };
            scrubbed.SetExtra("token", "super-secret-value");
            scrubbed.SetExtra("count", 3);
            SentryEvent resultEvent = SentryBootstrapInitializer.FilterAndScrubEvent(scrubbed, redactor, isUpstreamOnly: true)!;
            _ = resultEvent.SentryExceptions!.First().Value.Should().NotContain("super-secret-value");
            _ = resultEvent.Extra["token"]?.ToString().Should().NotContain("super-secret-value");

            // Drops noisy exception type names on SentryExceptions.
            SentryEvent noisyTypeEvent = new()
            {
                SentryExceptions = [new SentryException { Type = "Microsoft.ClearScript.ScriptEngineException", Value = "js error" }],
            };
            _ = SentryBootstrapInitializer.FilterAndScrubEvent(noisyTypeEvent, redactor, isUpstreamOnly: true).Should().BeNull();

            // Scrubs breadcrumb message and data dictionary.
            Breadcrumb crumb = new(
                message: "auth super-secret-value",
                type: "http",
                data: new Dictionary<string, string> { ["header"] = "Bearer super-secret-value" },
                category: "net");
            Breadcrumb scrubbedCrumb = SentryBootstrapInitializer.ScrubBreadcrumb(crumb, redactor);
            _ = scrubbedCrumb.Message.Should().NotContain("super-secret-value");
            _ = scrubbedCrumb.Data!["header"].Should().NotContain("super-secret-value");
        }
        finally
        {
            DeleteTempDirectory(tempRoot);
        }
    }

    #endregion

    #region LocalIpc

    /// <summary>
    /// Verifies <see cref="LocalIpcEndpoint"/> pipe/socket path determinism and long-path fallback,
    /// plus <see cref="LocalIpcCommandClient.ExecuteAsync"/> failure reporting.
    /// </summary>
    [Fact]
    [Trait("Member", "GetUnixSocketPath")]
    public async Task LocalIpcEndpointAndClient_LongPathAndMissingServer_HandleCleanly()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string shortRoot = Path.Combine(Path.GetTempPath(), "sa-s");
        BootstrapOptions shortOpts = new()
        {
            Paths = new PathBootstrapOptions { DataDir = shortRoot },
            Node = new NodeBootstrapOptions { InstanceId = "node-1" },
        };
        string longRoot = Path.Combine(Path.GetTempPath(), new string('a', 120));
        BootstrapOptions longOpts = new()
        {
            Paths = new PathBootstrapOptions { DataDir = longRoot },
            Node = new NodeBootstrapOptions { InstanceId = "node-2" },
        };

        string pipe1 = LocalIpcEndpoint.GetNamedPipeName(shortOpts);
        _ = pipe1.Should().Be(LocalIpcEndpoint.GetNamedPipeName(shortOpts));
        _ = pipe1.Should().NotBe(LocalIpcEndpoint.GetNamedPipeName(longOpts));

        string longSock = LocalIpcEndpoint.GetUnixSocketPath(longOpts);
        _ = Path.GetFileName(longSock).Should().StartWith("sa-").And.EndWith(".sock");

        using StringWriter stdout = new();
        using StringWriter stderr = new();
        int exitCode = await LocalIpcCommandClient.ExecuteAsync(
            shortOpts,
            "status",
            stdout,
            stderr,
            timeout: TimeSpan.FromMilliseconds(150),
            cancellationToken: ct);
        _ = exitCode.Should().Be(1);
        _ = stderr.ToString().Should().Contain("Failed to execute daemon command");
    }

    #endregion

    #region DaemonBootstrapConfiguration

    /// <summary>
    /// Verifies <see cref="DaemonBootstrapConfiguration.ApplyToConfigurationBuilder"/> applies CLI overrides
    /// and validates null arguments, and verifies FHS path/env dictionaries.
    /// </summary>
    [Fact]
    [Trait("Member", "ApplyToConfigurationBuilder")]
    public void DaemonBootstrapConfiguration_ApplyAndEnvHelpers_PopulateExpectedKeys()
    {
        DaemonCliOptions cli = new()
        {
            SentryOptIn = false,
            ConfigurationOverrides = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase)
            {
                ["Bootstrap:Node:InstanceId"] = "cli-node",
            },
        };

        Action nullBuilder = () => DaemonBootstrapConfiguration.ApplyToConfigurationBuilder(null!, cli);
        Action nullCli = () => DaemonBootstrapConfiguration.ApplyToConfigurationBuilder(new ConfigurationBuilder(), null!);
        _ = nullBuilder.Should().Throw<ArgumentNullException>();
        _ = nullCli.Should().Throw<ArgumentNullException>();

        ConfigurationBuilder builder = new();
        DaemonBootstrapConfiguration.ApplyToConfigurationBuilder(builder, cli);
        IConfigurationRoot built = builder.Build();
        _ = built["Bootstrap:Node:InstanceId"].Should().Be("cli-node");

        _ = DaemonBootstrapConfiguration.GetDefaultPathConfiguration(useLinuxFhs: false).Should().BeEmpty();
        _ = DaemonBootstrapConfiguration.GetDefaultPathConfiguration(useLinuxFhs: true)
            .Should().ContainKey("Bootstrap:Paths:ConfigDir").WhoseValue.Should().Be("/etc/streamactions");

        Dictionary<string, string?> fakeEnv = new(StringComparer.Ordinal)
        {
            ["STREAMACTIONS_DISABLE_EXTERNAL_PLUGINS"] = " true ",
            ["STREAMACTIONS_ALLOW_UNSIGNED_LOCAL_PLUGINS"] = " false ",
            ["STREAMACTIONS_PLUGIN_SIGNATURE_POLICY"] = "Strict",
            ["STREAMACTIONS_NODE_MODE"] = "web",
            ["STREAMACTIONS_SHARDING_MODE"] = "static",
            ["STREAMACTIONS_MEDIA_STORAGE_PROVIDER"] = "local",
            ["STREAMACTIONS_NODE_INSTANCE_ID"] = " inst-9 ",
        };
        IReadOnlyDictionary<string, string?> sec = DaemonBootstrapConfiguration.GetSecurityEnvironmentConfiguration(k => fakeEnv.GetValueOrDefault(k));
        _ = sec.Should().Contain("Bootstrap:Security:DisableExternalPlugins", "true");
        _ = sec.Should().Contain("Bootstrap:Security:AllowUnsignedLocalPlugins", "false");
        _ = sec.Should().Contain("Bootstrap:Security:PluginSignaturePolicy", "Strict");

        IReadOnlyDictionary<string, string?> cluster = DaemonBootstrapConfiguration.GetClusterAndMediaEnvironmentConfiguration(k => fakeEnv.GetValueOrDefault(k));
        _ = cluster.Should().Contain("Bootstrap:Node:InstanceId", "inst-9");
    }

    #endregion

    #region RootKeyManagementService

    /// <summary>
    /// Verifies <c>RootKeyManagementService.DecodeRequiredBase64</c> rejects blank, malformed, and wrong-length fields.
    /// </summary>
    [Fact]
    [Trait("Member", "DecodeRequiredBase64")]
    public void RootKeyManagementService_DecodeRequiredBase64_RejectsInvalidInputsAndAcceptsValidBytes()
    {
        MethodInfo decode = typeof(RootKeyManagementService).GetMethod("DecodeRequiredBase64", BindingFlags.NonPublic | BindingFlags.Static)!;

        Action blankAct = () => _ = decode.Invoke(null, ["   ", "saltBase64", 32]);
        _ = blankAct.Should().Throw<TargetInvocationException>().WithInnerException<InvalidDataException>().WithMessage("*Missing required*");

        Action badBase64Act = () => _ = decode.Invoke(null, ["not-valid-base64!!!", "saltBase64", 32]);
        _ = badBase64Act.Should().Throw<TargetInvocationException>().WithInnerException<InvalidDataException>().WithMessage("*not valid Base64*");

        string shortB64 = Convert.ToBase64String([1, 2, 3, 4]);
        Action wrongLenAct = () => _ = decode.Invoke(null, [shortB64, "saltBase64", 32]);
        _ = wrongLenAct.Should().Throw<TargetInvocationException>().WithInnerException<InvalidDataException>().WithMessage("*must be 32 bytes*");

        byte[] ok = (byte[])decode.Invoke(null, [shortB64, "ciphertextBase64", null])!;
        _ = ok.Should().Equal([1, 2, 3, 4]);
    }

    #endregion

    #region PluginLoadContext

    /// <summary>
    /// Verifies <c>PluginLoadContext.ProbePluginLocalAssemblyPath</c> blocks path traversal and host-shared assemblies,
    /// locates assemblies in root and <c>bin</c>, and returns <see langword="null"/> when absent.
    /// </summary>
    [Fact]
    [Trait("Member", "ProbePluginLocalAssemblyPath")]
    public void PluginLoadContext_ProbePluginLocalAssemblyPath_CoversTraversalBlockedRootBinAndMissing()
    {
        string tempRoot = CreateTempDirectory("sa-plc-cov");
        try
        {
            string entryDll = Path.Combine(tempRoot, "Entry.dll");
            string rootDep = Path.Combine(tempRoot, "RootDep.dll");
            string binDir = Path.Combine(tempRoot, "bin");
            _ = Directory.CreateDirectory(binDir);
            string binDep = Path.Combine(binDir, "BinDep.dll");

            File.WriteAllText(entryDll, "entry");
            File.WriteAllText(rootDep, "root");
            File.WriteAllText(binDep, "bin");

            PluginLoadContext context = new("cov-plugin", entryDll);
            MethodInfo probe = typeof(PluginLoadContext).GetMethod("ProbePluginLocalAssemblyPath", BindingFlags.NonPublic | BindingFlags.Instance)!;

            _ = probe.Invoke(context, ["../escape"]).Should().BeNull();
            _ = probe.Invoke(context, ["sub/dep"]).Should().BeNull();
            _ = probe.Invoke(context, ["sub\\dep"]).Should().BeNull();
            _ = probe.Invoke(context, ["C:dep"]).Should().BeNull();
            _ = probe.Invoke(context, ["StreamActions.Abstractions"]).Should().BeNull();
            _ = probe.Invoke(context, ["MissingDep"]).Should().BeNull();
            _ = probe.Invoke(context, ["RootDep"]).Should().Be(Path.GetFullPath(rootDep));
            _ = probe.Invoke(context, ["BinDep"]).Should().Be(Path.GetFullPath(binDep));
        }
        finally
        {
            DeleteTempDirectory(tempRoot);
        }
    }

    #endregion

    /// <summary>
    /// Writes a JSON <c>plugin.json</c> manifest file into <paramref name="pluginDir"/>.
    /// </summary>
    /// <param name="pluginDir">Destination plugin directory.</param>
    /// <param name="manifest">Manifest record to serialize.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    private static async Task WriteManifestAsync(string pluginDir, PluginPackageManifest manifest, CancellationToken cancellationToken)
    {
        string json = JsonSerializer.Serialize(manifest, _manifestJsonOptions);
        await File.WriteAllTextAsync(Path.Combine(pluginDir, "plugin.json"), json, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Creates an isolated temporary directory for test artifacts.
    /// </summary>
    /// <param name="prefix">Directory name prefix.</param>
    /// <returns>The created directory path.</returns>
    private static string CreateTempDirectory(string prefix)
    {
        string path = Path.Combine(Path.GetTempPath(), $"{prefix}-{Guid.NewGuid():N}");
        _ = Directory.CreateDirectory(path);
        return path;
    }

    /// <summary>
    /// Deletes a temporary test directory when it exists.
    /// </summary>
    /// <param name="path">Directory path to remove.</param>
    private static void DeleteTempDirectory(string path)
    {
        try
        {
            if (Directory.Exists(path))
            {
                Directory.Delete(path, recursive: true);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Ignore loaded plugin assemblies locked on Windows during cleanup.
        }
    }

    /// <summary>
    /// Stub <see cref="IPqcRuntimeCapabilities"/> returning configurable algorithm availability.
    /// </summary>
    /// <param name="supportsComposite">Whether CompositeMLDsa is reported available.</param>
    /// <param name="supportsMlDsa">Whether standalone ML-DSA is reported available.</param>
    private sealed class StubPqcCapabilities(bool supportsComposite, bool supportsMlDsa) : IPqcRuntimeCapabilities
    {
        /// <inheritdoc/>
        public bool SupportsCompositeMlDsa => supportsComposite;

        /// <inheritdoc/>
        public bool SupportsMlDsa => supportsMlDsa;

        public bool MlKemSupported => throw new NotImplementedException();

        public bool MlDsaSupported => throw new NotImplementedException();

        public bool CompositeMlDsaSupported => throw new NotImplementedException();

        public bool SlhDsaSupported => throw new NotImplementedException();
    }

    /// <summary>
    /// Stub <see cref="ITwitchWorkspaceSessionProvider"/> returning a preconfigured lease.
    /// </summary>
    /// <param name="lease">The lease to return, or <see langword="null"/>.</param>
    private sealed class StubTwitchWorkspaceProvider(TwitchWorkspaceSessionLease? lease) : ITwitchWorkspaceSessionProvider
    {
        /// <inheritdoc/>
        public ValueTask<TwitchWorkspaceSessionLease?> GetSessionAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(lease);
    }

    /// <summary>
    /// Stub <see cref="ITwitchWorkspaceSessionProvider"/> that always throws.
    /// </summary>
    private sealed class ThrowingTwitchWorkspaceProvider : ITwitchWorkspaceSessionProvider
    {
        /// <inheritdoc/>
        public ValueTask<TwitchWorkspaceSessionLease?> GetSessionAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("session-boom");
    }

    /// <summary>
    /// Decorating <see cref="IServiceScopeFactory"/> invoking a callback when created scopes are disposed.
    /// </summary>
    /// <param name="inner">Wrapped scope factory.</param>
    /// <param name="onDisposed">Disposal notification callback.</param>
    private sealed class TrackingScopeFactory(IServiceScopeFactory inner, Action onDisposed) : IServiceScopeFactory
    {
        /// <inheritdoc/>
        public IServiceScope CreateScope() => new TrackingScope(inner.CreateScope(), onDisposed);

        /// <summary>
        /// Scope wrapper notifying <paramref name="onDisposed"/> once on sync or async disposal.
        /// </summary>
        /// <param name="innerScope">Wrapped scope.</param>
        /// <param name="onDisposed">Disposal callback.</param>
        private sealed class TrackingScope(IServiceScope innerScope, Action onDisposed) : IServiceScope, IAsyncDisposable
        {
            /// <summary>Disposal guard.</summary>
            private int _disposed;

            /// <inheritdoc/>
            public IServiceProvider ServiceProvider => innerScope.ServiceProvider;

            /// <inheritdoc/>
            public void Dispose()
            {
                if (Interlocked.Exchange(ref this._disposed, 1) == 0)
                {
                    innerScope.Dispose();
                    onDisposed();
                }
            }

            /// <inheritdoc/>
            public async ValueTask DisposeAsync()
            {
                if (Interlocked.Exchange(ref this._disposed, 1) == 0)
                {
                    if (innerScope is IAsyncDisposable asyncDisposable)
                    {
                        await asyncDisposable.DisposeAsync().ConfigureAwait(false);
                    }
                    else
                    {
                        innerScope.Dispose();
                    }

                    onDisposed();
                }
            }
        }
    }
}
