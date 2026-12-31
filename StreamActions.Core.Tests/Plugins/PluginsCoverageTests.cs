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
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using StreamActions.Core.Configuration;
using StreamActions.Core.Entities.Configuration;
using StreamActions.Core.Events;
using StreamActions.Core.Plugins;
using StreamActions.Core.Security;
using StreamActions.Core.Workspaces;
using System.IO.Compression;
using System.Reflection;
using System.Reflection.Emit;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Xunit;

namespace StreamActions.Core.Tests.Plugins;

/// <summary>
/// Unit tests closing remaining coverage gaps across <c>StreamActions.Core.Plugins</c>.
/// </summary>
public sealed class PluginsCoverageTests
{
    /// <summary>
    /// Shared JSON serializer options matching plugin staging metadata format.
    /// </summary>
    private static readonly JsonSerializerOptions _jsonOptions = new(JsonSerializerDefaults.Web);

    #region ExternalPluginRuntimeRegistry

    /// <summary>
    /// Verifies empty construction, record filtering, lookup methods, digest extraction, and asset root extraction.
    /// </summary>
    [Fact]
    [Trait("Member", "ExternalPluginRuntimeRegistry")]
    public void ExternalPluginRuntimeRegistryWhenPopulatedWithMixedRecordsFiltersAndReturnsExpectedLookups()
    {
        ExternalPluginRuntimeRegistry empty = new();
        _ = empty.Records.Should().BeEmpty();

        LoadedExternalPluginRecord validUnsigned = new(
            PluginId: "com.example.unsigned",
            Name: "Unsigned",
            Version: "1.0.0",
            AssemblyName: "Unsigned.Plugin",
            PluginDirectory: "/plugins/unsigned",
            WwwrootDirectory: "/plugins/unsigned/wwwroot",
            LocalesDirectory: "/plugins/unsigned/locales",
            Sha256: "abc123",
            IsUnsigned: true,
            UsedClassicalFallback: true,
            VerifiedKeyId: "key-1",
            VerifiedAlgorithm: PluginSignatureAlgorithms.Es256,
            WarningMessage: "warn");

        LoadedExternalPluginRecord failedLoad = new(
            PluginId: "com.example.failed",
            Name: "Failed",
            Version: "1.0.0",
            AssemblyName: "Failed.Plugin",
            WwwrootDirectory: "/plugins/failed/wwwroot",
            Sha256: "def456",
            IsUnsigned: true,
            LoadError: "boom");

        LoadedExternalPluginRecord noAssembly = new(
            PluginId: "com.example.noasm",
            Name: "NoAsm",
            Version: "1.0.0",
            AssemblyName: " ",
            Sha256: "ghi789",
            IsUnsigned: true);

        LoadedExternalPluginRecord signedLoaded = new(
            PluginId: "com.example.signed",
            Name: "Signed",
            Version: "2.0.0",
            AssemblyName: "Signed.Plugin",
            WwwrootDirectory: " ",
            Sha256: "jkl012",
            IsUnsigned: false);

        LoadedExternalPluginRecord[] input =
        [
            null!,
            new("   ", "Blank", "1.0.0"),
            validUnsigned,
            failedLoad,
            noAssembly,
            signedLoaded,
        ];

        ExternalPluginRuntimeRegistry registry = new(input);

        _ = registry.Records.Should().HaveCount(4);
        _ = validUnsigned.IsLoaded.Should().BeTrue();
        _ = failedLoad.IsLoaded.Should().BeFalse();
        _ = noAssembly.IsLoaded.Should().BeFalse();

        _ = registry.GetRecord("com.example.unsigned").Should().Be(validUnsigned);
        _ = registry.GetRecord("com.example.missing").Should().BeNull();
        Action getBlank = () => registry.GetRecord(" ");
        _ = getBlank.Should().Throw<ArgumentException>();

        _ = registry.TryGetRecord(" ", out LoadedExternalPluginRecord? blankRecord).Should().BeFalse();
        _ = blankRecord.Should().BeNull();
        _ = registry.TryGetRecord(" COM.EXAMPLE.SIGNED ", out LoadedExternalPluginRecord? found).Should().BeTrue();
        _ = found.Should().Be(signedLoaded);

        _ = registry.GetUnsignedPluginDigests().Should().Equal(new Dictionary<string, string>
        {
            ["com.example.unsigned"] = "abc123",
        });

        _ = registry.GetWwwrootAssetRoots().Should().Equal(new Dictionary<string, string>
        {
            ["Unsigned.Plugin"] = "/plugins/unsigned/wwwroot",
        });
    }

    #endregion

    #region NullHostRestartCoordinator

    /// <summary>
    /// Verifies <see cref="NullHostRestartCoordinator"/> returns expected defaults and validates arguments.
    /// </summary>
    [Fact]
    [Trait("Member", "RequestGracefulRestartAsync")]
    public async Task NullHostRestartCoordinatorWhenInvokedValidatesAndCompletes()
    {
        NullHostRestartCoordinator coordinator = new();
        _ = coordinator.IsRestartRequested.Should().BeFalse();

        await coordinator.RequestGracefulRestartAsync("plugin update", TestContext.Current.CancellationToken);

        Func<Task> blankAction = () => coordinator.RequestGracefulRestartAsync(" ").AsTask();
        _ = await blankAction.Should().ThrowAsync<ArgumentException>();

        using CancellationTokenSource cts = new();
        await cts.CancelAsync();
        Func<Task> canceledAction = () => coordinator.RequestGracefulRestartAsync("plugin update", cts.Token).AsTask();
        _ = await canceledAction.Should().ThrowAsync<OperationCanceledException>();
    }

    #endregion

    #region NullPluginRepositoryUpdateScanner

    /// <summary>
    /// Verifies <see cref="NullPluginRepositoryUpdateScanner"/> returns an empty snapshot and honors cancellation.
    /// </summary>
    [Fact]
    [Trait("Member", "GetLatestSnapshotAsync")]
    public async Task NullPluginRepositoryUpdateScannerWhenCalledReturnsEmptySnapshotAndHonorsCancellation()
    {
        NullPluginRepositoryUpdateScanner scanner = new();
        PluginUpdateAvailabilitySnapshot snapshot = await scanner.GetLatestSnapshotAsync(TestContext.Current.CancellationToken);
        _ = snapshot.AvailableUpdates.Should().BeEmpty();
        _ = snapshot.LastCheckedAtUtc.Should().BeNull();

        using CancellationTokenSource cts = new();
        await cts.CancelAsync();
        Func<Task> canceled = () => scanner.GetLatestSnapshotAsync(cts.Token).AsTask();
        _ = await canceled.Should().ThrowAsync<OperationCanceledException>();
    }

    #endregion

    #region DefaultNodeTopology

    /// <summary>
    /// Verifies <see cref="DefaultNodeTopology.RunsWebFrontend"/> and <see cref="DefaultNodeTopology.HostsClusterHub"/> across modes.
    /// </summary>
    /// <param name="mode">The node mode under test.</param>
    /// <param name="hostWeb">Configured web frontend flag.</param>
    /// <param name="hostHub">Configured cluster hub flag.</param>
    /// <param name="totalShards">Configured shard count.</param>
    /// <param name="expectedWeb">Expected web frontend evaluation.</param>
    /// <param name="expectedHub">Expected cluster hub evaluation.</param>
    [Theory]
    [Trait("Member", "RunsWebFrontend")]
    [InlineData(NodeMode.AllInOne, false, false, 1, true, false)]
    [InlineData(NodeMode.Web, false, false, 1, true, false)]
    [InlineData(NodeMode.Hub, true, false, 1, true, true)]
    [InlineData(NodeMode.Hub, false, false, 1, false, true)]
    [InlineData(NodeMode.Source, true, false, 1, true, false)]
    [InlineData(NodeMode.Source, true, false, 2, false, false)]
    [InlineData(NodeMode.Sink, true, true, 1, true, true)]
    [InlineData(NodeMode.Sink, true, false, 3, false, false)]
    [InlineData((NodeMode)99, true, false, 1, false, false)]
    public void DefaultNodeTopologyWhenConfiguredForModeEvaluatesRoleFlags(
        NodeMode mode,
        bool hostWeb,
        bool hostHub,
        int totalShards,
        bool expectedWeb,
        bool expectedHub)
    {
        DefaultNodeTopology topology = new(Options.Create(new BootstrapOptions
        {
            Node = new NodeBootstrapOptions
            {
                Mode = mode,
                HostWebFrontend = hostWeb,
                HostClusterHub = hostHub,
                TotalShards = totalShards,
                ShardId = 0,
                InstanceId = " ",
            },
        }));

        _ = topology.RunsWebFrontend.Should().Be(expectedWeb);
        _ = topology.HostsClusterHub.Should().Be(expectedHub);
        _ = topology.InstanceId.Should().Be(Environment.MachineName);
    }

    #endregion

    #region DefaultWorkspaceShardRouter

    /// <summary>
    /// Verifies static and dynamic lease shard routing paths across node modes and shard counts.
    /// </summary>
    [Fact]
    [Trait("Member", "IsWorkspaceOwnedByCurrentNode")]
    public void DefaultWorkspaceShardRouterWhenDynamicLeaseConfiguredRoutesSourceAndSinkByLease()
    {
        Guid workspaceId = Guid.Parse("aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee");
        _ = DefaultWorkspaceShardRouter.ComputeShardForWorkspace(workspaceId, 1).Should().Be(0);
        _ = DefaultWorkspaceShardRouter.ComputeShardForWorkspace(workspaceId, 0).Should().Be(0);

        StubLeaseCoordinator sourceLeases = new(ShardAssignmentMode.DynamicLease, 8, ownedRole: "source");
        DefaultNodeTopology sourceTopology = new(new NodeBootstrapOptions { Mode = NodeMode.Source, TotalShards = 1, ShardId = 0 });
        DefaultWorkspaceShardRouter sourceRouter = new(sourceTopology, sourceLeases);

        int expectedBucket = DefaultWorkspaceShardRouter.ComputeShardForWorkspace(workspaceId, 8);
        _ = sourceLeases.OwnedBuckets.Add(expectedBucket);
        _ = sourceRouter.GetShardForWorkspace(workspaceId).Should().Be(expectedBucket);
        _ = sourceRouter.IsWorkspaceOwnedByCurrentNode(workspaceId).Should().BeTrue();

        DefaultNodeTopology sinkTopology = new(new NodeBootstrapOptions { Mode = NodeMode.Sink, TotalShards = 1, ShardId = 0 });
        DefaultWorkspaceShardRouter sinkRouter = new(sinkTopology, sourceLeases);
        _ = sinkRouter.IsWorkspaceOwnedByCurrentNode(workspaceId).Should().BeFalse();

        DefaultNodeTopology allInOneTopology = new(new NodeBootstrapOptions { Mode = NodeMode.AllInOne, TotalShards = 2, ShardId = 0 });
        DefaultWorkspaceShardRouter allInOneRouter = new(allInOneTopology, sourceLeases);
        _ = allInOneRouter.GetShardForWorkspace(workspaceId).Should().Be(DefaultWorkspaceShardRouter.ComputeShardForWorkspace(workspaceId, 2));

        StubLeaseCoordinator staticLeases = new(ShardAssignmentMode.Static, 8, ownedRole: "source");
        DefaultWorkspaceShardRouter staticSourceRouter = new(sourceTopology, staticLeases);
        _ = staticSourceRouter.GetShardForWorkspace(workspaceId).Should().Be(0);
    }

    #endregion

    #region PluginHostEnvironment

    /// <summary>
    /// Verifies <see cref="PluginHostEnvironment"/> trims directories and applies defaults.
    /// </summary>
    [Fact]
    [Trait("Member", "PluginHostEnvironment")]
    public void PluginHostEnvironmentWhenOptionalPathsProvidedTrimsOrNormalizesToNull()
    {
        DefaultNodeTopology topology = new(new NodeBootstrapOptions());
        PluginHostEnvironment envDefaults = new(" demo ", topology, pluginRootDirectory: " ", pluginDataDirectory: " ");
        _ = envDefaults.PluginId.Should().Be("demo");
        _ = envDefaults.PluginRootDirectory.Should().BeNull();
        _ = envDefaults.PluginDataDirectory.Should().BeNull();
        _ = envDefaults.HostApiVersion.Should().Be(PluginHostEnvironment.DefaultHostApiVersion);

        Version customVersion = new(1, 2, 3);
        PluginHostEnvironment envExplicit = new("demo", topology, isExternalPlugin: true, pluginRootDirectory: " /root ", pluginDataDirectory: " /data ", hostApiVersion: customVersion);
        _ = envExplicit.PluginRootDirectory.Should().Be("/root");
        _ = envExplicit.PluginDataDirectory.Should().Be("/data");
        _ = envExplicit.HostApiVersion.Should().Be(customVersion);
    }

    #endregion

    #region PluginTrustEvaluator

    /// <summary>
    /// Verifies the manifest overload of <see cref="PluginTrustEvaluator.Evaluate(SecurityBootstrapOptions, PluginManifestMetadata, bool)"/>.
    /// </summary>
    [Fact]
    [Trait("Member", "Evaluate")]
    public void PluginTrustEvaluatorWhenManifestProvidedDelegatesUnsignedFlag()
    {
        SecurityBootstrapOptions security = new() { AllowUnsignedLocalPlugins = false };
        PluginManifestMetadata unsignedManifest = new("com.example.u", "U", new Version(1, 0, 0), new Version(1, 0, 0), "U.dll", IsUnsigned: true);
        PluginManifestMetadata signedManifest = new("com.example.s", "S", new Version(1, 0, 0), new Version(1, 0, 0), "S.dll", IsUnsigned: false);

        _ = PluginTrustEvaluator.Evaluate(security, unsignedManifest).IsAllowed.Should().BeFalse();
        _ = PluginTrustEvaluator.Evaluate(security, signedManifest).IsAllowed.Should().BeTrue();
        _ = PluginTrustEvaluator.Evaluate(security, unsignedManifest, isExternal: false).IsAllowed.Should().BeTrue();
    }

    #endregion

    #region InMemoryPluginRepositoryStore

    /// <summary>
    /// Verifies repository removal, update preservation, key notes, and revocation edge cases.
    /// </summary>
    [Fact]
    [Trait("Member", "InMemoryPluginRepositoryStore")]
    public async Task InMemoryPluginRepositoryStoreWhenUpdatingAndRemovingHandlesAllBranches()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        FakeTimeProvider clock = new(new DateTimeOffset(2026, 6, 1, 0, 0, 0, TimeSpan.Zero));
        InMemoryPluginRepositoryStore store = new(clock);

        DateTimeOffset fetchedAt = clock.GetUtcNow();
        await store.AddOrUpdateRepositoryAsync(new PluginRepositorySource("RepoA", "Repo A", "https://example.com/a.json", ETag: " \"e1\" ", LastFetchedAtUtc: fetchedAt), ct);
        await store.AddOrUpdateRepositoryAsync(new PluginRepositorySource("repoa", "Repo A Updated", "https://example.com/a2.json", ETag: " "), ct);
        IReadOnlyList<PluginRepositorySource> repos = await store.GetRepositoriesAsync(ct);
        _ = repos.Should().ContainSingle().Which.Should().Match<PluginRepositorySource>(r =>
            r.ETag == "\"e1\"" && r.LastFetchedAtUtc == fetchedAt);

        await store.UpdateRepositoryFetchStateAsync("missing", "e2", fetchedAt, "err", ct);
        await store.UpdateRepositoryFetchStateAsync("repoa", " ", null, " ", ct);

        _ = (await store.RemoveRepositoryAsync("repoa", ct)).Should().BeTrue();
        _ = (await store.RemoveRepositoryAsync("repoa", ct)).Should().BeFalse();

        await store.AddOrUpdateTrustedKeyAsync(new PluginTrustedKey("k1", "pub", PluginSignatureAlgorithms.Es256, "PEM", Notes: "  note  "), ct);
        await store.AddOrUpdateTrustedKeyAsync(new PluginTrustedKey("k2", "pub", PluginSignatureAlgorithms.Es256, "PEM", AddedAtUtc: fetchedAt, Notes: " "), ct);
        IReadOnlyList<PluginTrustedKey> keys = await store.GetTrustedKeysAsync(ct);
        _ = keys.Should().Contain(k => k.KeyId == "k1" && k.Notes == "note");
        _ = keys.Should().Contain(k => k.KeyId == "k2" && k.Notes == null && k.AddedAtUtc == fetchedAt);

        _ = (await store.RevokeTrustedKeyAsync("missing", ct)).Should().BeFalse();
        _ = (await store.RevokeTrustedKeyAsync("k1", ct)).Should().BeTrue();
    }

    #endregion

    #region InMemoryPluginStateStore

    /// <summary>
    /// Verifies <see cref="InMemoryPluginStateStore"/> rejects <see cref="Guid.Empty"/>.
    /// </summary>
    [Fact]
    [Trait("Member", "InMemoryPluginStateStore")]
    public async Task InMemoryPluginStateStoreWhenWorkspaceIdIsEmptyThrowsArgumentException()
    {
        InMemoryPluginStateStore store = new();
        Func<Task> action = () => store.GetStateAsync(Guid.Empty, "demo", TestContext.Current.CancellationToken).AsTask();
        _ = await action.Should().ThrowAsync<ArgumentException>();
    }

    #endregion

    #region PluginManager

    /// <summary>
    /// Verifies null plugin/manifest filtering and cancellation propagation in <see cref="PluginManager"/>.
    /// </summary>
    [Fact]
    [Trait("Member", "InitializeAllAsync")]
    public async Task PluginManagerWhenCanceledOrGivenNullEntriesFiltersAndPropagatesCancellation()
    {
        using ServiceProvider provider = new ServiceCollection().BuildServiceProvider();
        using InMemoryEventBus bus = new(NullLogger<InMemoryEventBus>.Instance);
        StubPlugin cancelingPlugin = new("com.example.cancel", "Cancel", new Version(1, 0, 0), _ => throw new OperationCanceledException());
        PluginManager manager = new(
            [null!, cancelingPlugin],
            provider,
            bus,
            NullLoggerFactory.Instance,
            Options.Create(new BootstrapOptions { Security = new SecurityBootstrapOptions { AllowUnsignedLocalPlugins = true } }),
            [null!, new PluginManifestMetadata(" ", "Blank", new Version(1, 0, 0), new Version(1, 0, 0), "Blank.dll"), new PluginManifestMetadata("com.example.cancel", "Cancel", new Version(1, 0, 0), new Version(1, 0, 0), "Cancel.dll", IsUnsigned: false)]);

        Func<Task> init = () => manager.InitializeAllAsync(TestContext.Current.CancellationToken).AsTask();
        _ = await init.Should().ThrowAsync<OperationCanceledException>();
    }

    #endregion

    #region UnsignedPluginFingerprintCalculator

    /// <summary>
    /// Verifies descriptor normalization, deduplication, and runtime registry overload handling.
    /// </summary>
    [Fact]
    [Trait("Member", "Compute")]
    public void UnsignedPluginFingerprintCalculatorWhenCalledWithMixedInputsNormalizesDeduplicatesAndReadsRegistry()
    {
        UnsignedPluginDescriptor[] descriptors =
        [
            null!,
            new("  ", "1.0.0", "abc"),
            new("com.example.a", " ", " "),
            new("COM.EXAMPLE.A", "", ""),
            new("com.example.b", "1.0.0", "DIG1"),
        ];

        string? hash = UnsignedPluginFingerprintCalculator.Compute(descriptors);
        _ = hash.Should().NotBeNullOrWhiteSpace().And.HaveLength(64);

        using ServiceProvider provider = new ServiceCollection().BuildServiceProvider();
        using InMemoryEventBus bus = new(NullLogger<InMemoryEventBus>.Instance);
        StubPlugin unsignedPlugin = new("com.example.u", "Unsigned", new Version(1, 0, 0));
        PluginManager manager = new(
            [unsignedPlugin],
            provider,
            bus,
            NullLoggerFactory.Instance,
            Options.Create(new BootstrapOptions { Security = new SecurityBootstrapOptions { AllowUnsignedLocalPlugins = true } }),
            [new PluginManifestMetadata("com.example.u", "Unsigned", new Version(1, 0, 0), new Version(1, 0, 0), "Unsigned.dll", IsUnsigned: true)]);

        string? moduleFallbackHash = UnsignedPluginFingerprintCalculator.Compute(manager, digestsByPluginId: null);
        _ = moduleFallbackHash.Should().NotBeNullOrWhiteSpace().And.HaveLength(64);

        ExternalPluginRuntimeRegistry registry = new([
            new LoadedExternalPluginRecord("com.example.u", "Unsigned", "1.0.0", AssemblyName: "Unsigned", Sha256: "deadbeef", IsUnsigned: true),
        ]);
        string? registryHash = UnsignedPluginFingerprintCalculator.Compute(manager, registry);
        _ = registryHash.Should().NotBeNullOrWhiteSpace().And.NotBe(moduleFallbackHash);
    }

    #endregion

    #region PluginTrustedKeyMirror

    /// <summary>
    /// Verifies synchronous and asynchronous reads, private key rejection, and entry filtering in <see cref="PluginTrustedKeyMirror"/>.
    /// </summary>
    [Fact]
    [Trait("Member", "ReadKeys")]
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Usage", "CA1849:Call async methods when in an async method", Justification = "Explicitly verifies the synchronous ReadKeys API.")]
    public async Task PluginTrustedKeyMirrorWhenReadingAndSyncingFiltersInvalidEntriesAndRejectsPrivateKeys()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string tempRoot = CreateTempDirectory();
        try
        {
            IOptions<BootstrapOptions> options = Options.Create(new BootstrapOptions
            {
                Paths = new PathBootstrapOptions { ConfigDir = tempRoot, PluginsDir = Path.Combine(tempRoot, "plugins") },
            });

            using PluginTrustedKeyMirror mirror = new(options);
            _ = mirror.ReadKeys().Should().BeEmpty();
            _ = (await mirror.ReadKeysAsync(ct)).Should().BeEmpty();

            Func<Task> privateKeySync = () => mirror.SyncAsync(
                [new PluginTrustedKey("bad", "pub", PluginSignatureAlgorithms.Es256, "-----BEGIN PRIVATE KEY-----\nAAAA\n-----END PRIVATE KEY-----")],
                ct).AsTask();
            _ = await privateKeySync.Should().ThrowAsync<InvalidOperationException>();

            await mirror.SyncAsync(
                [null!, new PluginTrustedKey("k1", "pub", PluginSignatureAlgorithms.Es256, "-----BEGIN PUBLIC KEY-----\nAAAA\n-----END PUBLIC KEY-----")],
                ct);

            _ = mirror.ReadKeys().Should().ContainSingle(k => k.KeyId == "k1");

            string rawJson = """
                {
                  "schemaVersion": 1,
                  "updatedAtUtc": "2026-06-01T00:00:00+00:00",
                  "keys": [
                    null,
                    { "keyId": "", "publisherId": "p", "algorithm": "ES256", "publicKeyPem": "PEM" },
                    { "keyId": "priv", "publisherId": "p", "algorithm": "ES256", "publicKeyPem": "-----BEGIN PRIVATE KEY-----" },
                    { "keyId": "good", "publisherId": "p", "algorithm": "ES256", "publicKeyPem": "-----BEGIN PUBLIC KEY-----" }
                  ]
                }
                """;
            await File.WriteAllTextAsync(mirror.MirrorFilePath, rawJson, ct);
            _ = mirror.ReadKeys().Should().ContainSingle(k => k.KeyId == "good");
            await File.WriteAllTextAsync(mirror.MirrorFilePath, "{\"schemaVersion\":1,\"keys\":[]}", ct);
            _ = mirror.ReadKeys().Should().BeEmpty();
        }
        finally
        {
            DeleteDirectoryIfExists(tempRoot);
        }
    }

    #endregion

    #region PluginSignatureService

    /// <summary>
    /// Verifies key inspection for classical ECDSA/RSA keys, malformed PEMs, and empty key ID inputs.
    /// </summary>
    [Fact]
    [Trait("Member", "InspectPrivateKeyPem")]
    public void PluginSignatureServiceWhenInspectingKeysHandlesClassicalFormatsAndErrors()
    {
        Action emptyKeyId = () => PluginSignatureService.ComputeKeyId([]);
        _ = emptyKeyId.Should().Throw<ArgumentException>();

        Action wrongLabel = () => PluginSignatureService.ComputeKeyIdFromPem("-----BEGIN PRIVATE KEY-----\nAQ==\n-----END PRIVATE KEY-----");
        _ = wrongLabel.Should().Throw<CryptographicException>();

        using (ECDsa ec256 = ECDsa.Create(ECCurve.NamedCurves.nistP256))
        {
            PluginSigningKeyMetadata privMeta = PluginSignatureService.InspectPrivateKeyPem(ec256.ExportPkcs8PrivateKeyPem());
            _ = privMeta.Algorithm.Should().Be(PluginSignatureAlgorithms.Es256);
            _ = PluginSignatureService.InspectPrivateKeyPem(ec256.ExportECPrivateKeyPem()).Algorithm.Should().Be(PluginSignatureAlgorithms.Es256);
            _ = PluginSignatureService.InspectPublicKeyPem(ec256.ExportSubjectPublicKeyInfoPem()).Algorithm.Should().Be(PluginSignatureAlgorithms.Es256);
        }

        using (ECDsa ec384 = ECDsa.Create(ECCurve.NamedCurves.nistP384))
        {
            _ = PluginSignatureService.InspectPrivateKeyPem(ec384.ExportPkcs8PrivateKeyPem()).Algorithm.Should().Be(PluginSignatureAlgorithms.Es384);
            _ = PluginSignatureService.InspectPublicKeyPem(ec384.ExportSubjectPublicKeyInfoPem()).Algorithm.Should().Be(PluginSignatureAlgorithms.Es384);
        }

        using (ECDsa ec521 = ECDsa.Create(ECCurve.NamedCurves.nistP521))
        {
            Action badPriv = () => PluginSignatureService.InspectPrivateKeyPem(ec521.ExportPkcs8PrivateKeyPem());
            _ = badPriv.Should().Throw<CryptographicException>();
            Action badPub = () => PluginSignatureService.InspectPublicKeyPem(ec521.ExportSubjectPublicKeyInfoPem());
            _ = badPub.Should().Throw<CryptographicException>();
        }

        using (RSA rsa2048 = RSA.Create(2048))
        {
            _ = PluginSignatureService.InspectPrivateKeyPem(rsa2048.ExportPkcs8PrivateKeyPem()).Algorithm.Should().Be(PluginSignatureAlgorithms.Ps256);
            _ = PluginSignatureService.InspectPrivateKeyPem(rsa2048.ExportRSAPrivateKeyPem()).Algorithm.Should().Be(PluginSignatureAlgorithms.Ps256);
            _ = PluginSignatureService.InspectPublicKeyPem(rsa2048.ExportSubjectPublicKeyInfoPem()).Algorithm.Should().Be(PluginSignatureAlgorithms.Ps256);
        }

        using (RSA rsa3072 = RSA.Create(3072))
        {
            _ = PluginSignatureService.InspectPrivateKeyPem(rsa3072.ExportPkcs8PrivateKeyPem()).Algorithm.Should().Be(PluginSignatureAlgorithms.Ps384);
            _ = PluginSignatureService.InspectPublicKeyPem(rsa3072.ExportSubjectPublicKeyInfoPem()).Algorithm.Should().Be(PluginSignatureAlgorithms.Ps384);
        }

        using (RSA rsa1024 = RSA.Create(1024))
        {
            Action badRsaPriv = () => PluginSignatureService.InspectPrivateKeyPem(rsa1024.ExportPkcs8PrivateKeyPem());
            _ = badRsaPriv.Should().Throw<CryptographicException>();
            Action badRsaPub = () => PluginSignatureService.InspectPublicKeyPem(rsa1024.ExportSubjectPublicKeyInfoPem());
            _ = badRsaPub.Should().Throw<CryptographicException>();
        }

        Action wrongPrivLabel = () => PluginSignatureService.InspectPrivateKeyPem("-----BEGIN CERTIFICATE-----\nAQ==\n-----END CERTIFICATE-----");
        _ = wrongPrivLabel.Should().Throw<CryptographicException>();

        Action wrongPubLabel = () => PluginSignatureService.InspectPublicKeyPem("-----BEGIN CERTIFICATE-----\nAQ==\n-----END CERTIFICATE-----");
        _ = wrongPubLabel.Should().Throw<CryptographicException>();

        Action garbagePriv = () => PluginSignatureService.InspectPrivateKeyPem("-----BEGIN PRIVATE KEY-----\nAQID\n-----END PRIVATE KEY-----");
        _ = garbagePriv.Should().Throw<Exception>().Where(static ex => ex is CryptographicException || ex is PlatformNotSupportedException);

        Action garbagePub = () => PluginSignatureService.InspectPublicKeyPem("-----BEGIN PUBLIC KEY-----\nAQID\n-----END PUBLIC KEY-----");
        _ = garbagePub.Should().Throw<Exception>().Where(static ex => ex is CryptographicException || ex is PlatformNotSupportedException);
    }

    /// <summary>
    /// Verifies ML-DSA and Composite ML-DSA key inspection when supported by the current OS runtime.
    /// </summary>
    [Fact]
    [Trait("Member", "InspectPublicKeyPem")]
    public void PluginSignatureServiceWhenPqcSupportedInspectsMlDsaAndCompositeKeys()
    {
        PluginSignatureService service = new();

        if (MLDsa.IsSupported)
        {
            PluginSigningKeyPair ml65 = service.GenerateKeyPair(PluginSignatureAlgorithms.MlDsa65);
            _ = PluginSignatureService.InspectPrivateKeyPem(ml65.PrivateKeyPem).Algorithm.Should().Be(PluginSignatureAlgorithms.MlDsa65);
            _ = PluginSignatureService.InspectPublicKeyPem(ml65.PublicKeyPem).Algorithm.Should().Be(PluginSignatureAlgorithms.MlDsa65);

            PluginSigningKeyPair ml87 = service.GenerateKeyPair(PluginSignatureAlgorithms.MlDsa87);
            _ = PluginSignatureService.InspectPrivateKeyPem(ml87.PrivateKeyPem).Algorithm.Should().Be(PluginSignatureAlgorithms.MlDsa87);
            _ = PluginSignatureService.InspectPublicKeyPem(ml87.PublicKeyPem).Algorithm.Should().Be(PluginSignatureAlgorithms.MlDsa87);
        }

#pragma warning disable SYSLIB5006
        bool compositeSupported = CompositeMLDsa.IsSupported;
#pragma warning restore SYSLIB5006
        if (compositeSupported)
        {
            PluginSigningKeyPair comp65 = service.GenerateKeyPair(PluginSignatureAlgorithms.CompositeMlDsa65Es384);
            _ = PluginSignatureService.InspectPrivateKeyPem(comp65.PrivateKeyPem).Algorithm.Should().Be(PluginSignatureAlgorithms.CompositeMlDsa65Es384);
            _ = PluginSignatureService.InspectPublicKeyPem(comp65.PublicKeyPem).Algorithm.Should().Be(PluginSignatureAlgorithms.CompositeMlDsa65Es384);

            PluginSigningKeyPair comp87 = service.GenerateKeyPair(PluginSignatureAlgorithms.CompositeMlDsa87Es384);
            _ = PluginSignatureService.InspectPrivateKeyPem(comp87.PrivateKeyPem).Algorithm.Should().Be(PluginSignatureAlgorithms.CompositeMlDsa87Es384);
            _ = PluginSignatureService.InspectPublicKeyPem(comp87.PublicKeyPem).Algorithm.Should().Be(PluginSignatureAlgorithms.CompositeMlDsa87Es384);
        }
    }

    /// <summary>
    /// Verifies signing validation errors, SHA-256 normalization, trusted key lookup, and entry failure reasons.
    /// </summary>
    [Fact]
    [Trait("Member", "VerifyEnvelope")]
    public void PluginSignatureServiceWhenCreatingAndVerifyingInvalidEnvelopesHandlesAllBranches()
    {
        PluginSignatureService service = new(new StubPqcCapabilities());
        PluginSigningKeyPair es256 = service.GenerateKeyPair(PluginSignatureAlgorithms.Es256);
        PluginSigningKeyPair es384 = service.GenerateKeyPair(PluginSignatureAlgorithms.Es384);
        PluginSigningKeyPair ps256 = service.GenerateKeyPair(PluginSignatureAlgorithms.Ps256);
        PluginSigningKeyPair ps384 = service.GenerateKeyPair(PluginSignatureAlgorithms.Ps384);
        string validSha = Convert.ToHexStringLower(SHA256.HashData("payload"u8));

        Action noCreds = () => service.CreateSignedEnvelope("p", "1.0.0", validSha, []);
        _ = noCreds.Should().Throw<ArgumentException>();
        Action badShaEmpty = () => service.CreateSignedEnvelope("p", "1.0.0", " ", [new PluginSigningCredential("k", PluginSignatureAlgorithms.Es256, es256.PrivateKeyPem)]);
        _ = badShaEmpty.Should().Throw<ArgumentException>();
        Action badShaLen = () => service.CreateSignedEnvelope("p", "1.0.0", "abcd", [new PluginSigningCredential("k", PluginSignatureAlgorithms.Es256, es256.PrivateKeyPem)]);
        _ = badShaLen.Should().Throw<ArgumentException>();
        Action badShaHex = () => service.CreateSignedEnvelope("p", "1.0.0", new string('z', 64), [new PluginSigningCredential("k", PluginSignatureAlgorithms.Es256, es256.PrivateKeyPem)]);
        _ = badShaHex.Should().Throw<ArgumentException>();
        Action nullCred = () => service.CreateSignedEnvelope("p", "1.0.0", validSha, [null!]);
        _ = nullCred.Should().Throw<ArgumentException>();
        Action blankKeyId = () => service.CreateSignedEnvelope("p", "1.0.0", validSha, [new PluginSigningCredential(" ", PluginSignatureAlgorithms.Es256, es256.PrivateKeyPem)]);
        _ = blankKeyId.Should().Throw<ArgumentException>();
        Action badAlg = () => service.CreateSignedEnvelope("p", "1.0.0", validSha, [new PluginSigningCredential("k", "BOGUS", es256.PrivateKeyPem)]);
        _ = badAlg.Should().Throw<ArgumentException>();
        Action blankPem = () => service.CreateSignedEnvelope("p", "1.0.0", validSha, [new PluginSigningCredential("k", PluginSignatureAlgorithms.Es256, " ")]);
        _ = blankPem.Should().Throw<ArgumentException>();
        Action unsupportedPqc = () => service.CreateSignedEnvelope("p", "1.0.0", validSha, [new PluginSigningCredential("k", PluginSignatureAlgorithms.MlDsa65, "pem")]);
        _ = unsupportedPqc.Should().Throw<PlatformNotSupportedException>();

        PluginSignatureEnvelope psEnv = service.CreateSignedEnvelope(
            "p",
            "1.0.0",
            validSha,
            [
                new PluginSigningCredential(es384.KeyId, es384.Algorithm, es384.PrivateKeyPem),
                new PluginSigningCredential(ps256.KeyId, ps256.Algorithm, ps256.PrivateKeyPem),
                new PluginSigningCredential(ps384.KeyId, ps384.Algorithm, ps384.PrivateKeyPem),
            ]);

        PluginTrustedKey[] keys =
        [
            null!,
            new(" ", "p", PluginSignatureAlgorithms.Es256, "pem"),
            new(es256.KeyId, "p", es256.Algorithm, es256.PublicKeyPem, IsRevoked: true),
            new(es256.KeyId, "p", es256.Algorithm, es256.PublicKeyPem, IsRevoked: false),
            new("mismatch", "p", PluginSignatureAlgorithms.Ps256, es256.PublicKeyPem),
            new("empty-pem", "p", PluginSignatureAlgorithms.Es256, " "),
            new("bad-pem", "p", PluginSignatureAlgorithms.Es256, "not-a-pem"),
            new("pqc-unavail", "p", PluginSignatureAlgorithms.MlDsa65, "not-a-pem"),
            new(es384.KeyId, "p", es384.Algorithm, es384.PublicKeyPem),
            new(ps256.KeyId, "p", ps256.Algorithm, ps256.PublicKeyPem),
            new(ps384.KeyId, "p", ps384.Algorithm, ps384.PublicKeyPem),
        ];

        _ = service.VerifyEnvelope(validSha, psEnv, keys, PluginSignaturePolicy.RequirePqc).IsValid.Should().BeFalse();
        _ = service.VerifyEnvelope(validSha, psEnv, keys, PluginSignaturePolicy.PreferPqcWithFallback).IsValid.Should().BeTrue();

        PluginSignatureEntry[] badEntries =
        [
            new(" ", PluginSignatureAlgorithms.Es256, "AAAA"),
            new("missing", PluginSignatureAlgorithms.Es256, "AAAA"),
            new(es256.KeyId, PluginSignatureAlgorithms.Es256, "AAAA"),
            new("mismatch", PluginSignatureAlgorithms.Es256, "AAAA"),
            new("empty-pem", PluginSignatureAlgorithms.Es256, "AAAA"),
            new(es384.KeyId, PluginSignatureAlgorithms.Es384, " "),
            new(es384.KeyId, PluginSignatureAlgorithms.Es384, "!!!not-base64!!!"),
            new(es384.KeyId, PluginSignatureAlgorithms.Es384, Convert.ToBase64String([1, 2, 3])),
            new("bad-pem", PluginSignatureAlgorithms.Es256, Convert.ToBase64String([1, 2, 3])),
            new("pqc-unavail", PluginSignatureAlgorithms.MlDsa65, Convert.ToBase64String([1, 2, 3])),
        ];

        PluginSignatureEnvelope badEnv = psEnv with { Signatures = badEntries };
        _ = service.VerifyEnvelope(validSha, badEnv, keys, PluginSignaturePolicy.PreferPqcWithFallback).IsValid.Should().BeFalse();

        _ = service.VerifyEnvelope(validSha, psEnv with { PluginId = " " }, keys, PluginSignaturePolicy.PreferPqcWithFallback).IsValid.Should().BeFalse();
        _ = service.VerifyEnvelope("bad", psEnv, keys, PluginSignaturePolicy.PreferPqcWithFallback).IsValid.Should().BeFalse();
        _ = service.VerifyEnvelope(validSha, psEnv with { Sha256 = "bad" }, keys, PluginSignaturePolicy.PreferPqcWithFallback).IsValid.Should().BeFalse();
        _ = service.VerifyEnvelope(validSha, psEnv with { Signatures = [] }, keys, PluginSignaturePolicy.PreferPqcWithFallback).IsValid.Should().BeFalse();
        _ = service.VerifyEnvelope(validSha, psEnv with { Signatures = [null!] }, keys, PluginSignaturePolicy.PreferPqcWithFallback).IsValid.Should().BeFalse();
        _ = service.VerifyEnvelope(validSha, psEnv with { Signatures = [new("k", PluginSignatureAlgorithms.MlDsa65, "AAAA")] }, keys, PluginSignaturePolicy.RequirePqc).IsValid.Should().BeFalse();
        _ = service.VerifyEnvelope(validSha, psEnv with { Signatures = [new("k", PluginSignatureAlgorithms.MlDsa65, "AAAA")] }, keys, PluginSignaturePolicy.PreferPqcWithFallback).IsValid.Should().BeFalse();
        _ = service.VerifyEnvelope(validSha, psEnv with { Signatures = [new("k", "UNKNOWN", "AAAA")] }, keys, PluginSignaturePolicy.PreferPqcWithFallback).IsValid.Should().BeFalse();

        Action genBlank = () => service.GenerateKeyPair(" ");
        _ = genBlank.Should().Throw<ArgumentException>();
        Action genBad = () => service.GenerateKeyPair("BOGUS");
        _ = genBad.Should().Throw<ArgumentException>();
        Action genUnsupportedPqc = () => service.GenerateKeyPair(PluginSignatureAlgorithms.MlDsa65);
        _ = genUnsupportedPqc.Should().Throw<PlatformNotSupportedException>();
        Action genUnsupportedComposite = () => service.GenerateKeyPair(PluginSignatureAlgorithms.CompositeMlDsa65Es384);
        _ = genUnsupportedComposite.Should().Throw<PlatformNotSupportedException>();
    }

    #endregion

    #region PluginArchiveValidator

    /// <summary>
    /// Verifies SemVer comparison, parsing edge cases, and plugin slug validation.
    /// </summary>
    [Fact]
    [Trait("Member", "CompareSemVer")]
    public void PluginArchiveValidatorWhenComparingAndParsingSemVerCoversAllPrecedenceRules()
    {
        _ = PluginArchiveValidator.IsValidPluginId(null).Should().BeFalse();
        _ = PluginArchiveValidator.IsValidPluginId(" ").Should().BeFalse();
        _ = PluginArchiveValidator.IsValidPluginId("com.example.ok").Should().BeTrue();

        _ = PluginArchiveValidator.TryParseSemVer(null, out _).Should().BeFalse();
        _ = PluginArchiveValidator.TryParseSemVer("not-semver", out _).Should().BeFalse();
        _ = PluginArchiveValidator.TryParseSemVer("99999999999999999999.0.0", out _).Should().BeFalse();

        Action badLeft = () => PluginArchiveValidator.CompareSemVer("bad", "1.0.0");
        _ = badLeft.Should().Throw<ArgumentException>();
        Action badRight = () => PluginArchiveValidator.CompareSemVer("1.0.0", " ");
        _ = badRight.Should().Throw<ArgumentException>();
        Action overflow = () => PluginArchiveValidator.CompareSemVer("99999999999999999999.0.0", "1.0.0");
        _ = overflow.Should().Throw<ArgumentException>();

        _ = PluginArchiveValidator.CompareSemVer("2.0.0", "1.0.0").Should().BePositive();
        _ = PluginArchiveValidator.CompareSemVer("1.2.0", "1.1.0").Should().BePositive();
        _ = PluginArchiveValidator.CompareSemVer("1.0.2", "1.0.1").Should().BePositive();
        _ = PluginArchiveValidator.CompareSemVer("1.0.0", "1.0.0").Should().Be(0);
        _ = PluginArchiveValidator.CompareSemVer("1.0.0", "1.0.0-alpha").Should().BePositive();
        _ = PluginArchiveValidator.CompareSemVer("1.0.0-alpha", "1.0.0").Should().BeNegative();
        _ = PluginArchiveValidator.CompareSemVer("1.0.0-1", "1.0.0-2").Should().BeNegative();
        _ = PluginArchiveValidator.CompareSemVer("1.0.0-1", "1.0.0-alpha").Should().BeNegative();
        _ = PluginArchiveValidator.CompareSemVer("1.0.0-alpha", "1.0.0-1").Should().BePositive();
        _ = PluginArchiveValidator.CompareSemVer("1.0.0-alpha", "1.0.0-beta").Should().BeNegative();
        _ = PluginArchiveValidator.CompareSemVer("1.0.0-alpha.1", "1.0.0-alpha").Should().BePositive();
        _ = PluginArchiveValidator.CompareSemVer("1.0.0-alpha.1", "1.0.0-alpha.1").Should().Be(0);
    }

    /// <summary>
    /// Verifies archive validation catches structural, manifest, path, and signature errors.
    /// </summary>
    [Fact]
    [Trait("Member", "ValidateAndVerifyPackageAsync")]
    public async Task PluginArchiveValidatorWhenArchiveOrManifestInvalidReturnsStructuredFailures()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        PluginSignatureService sigService = new(new StubPqcCapabilities());
        PluginArchiveValidator validator = new(sigService);
        SecurityBootstrapOptions allowUnsigned = new() { AllowUnsignedLocalPlugins = true };

        using (MemoryStream empty = new())
        {
            _ = (await validator.ValidateAndVerifyPackageAsync(empty, securityOptions: allowUnsigned, cancellationToken: ct)).IsValid.Should().BeFalse();
        }

        using (NonSeekableStream nonSeekableTooBig = new(new byte[32]))
        {
            _ = (await validator.ValidateAndVerifyPackageAsync(nonSeekableTooBig, securityOptions: allowUnsigned, maxArchiveBytes: 10, cancellationToken: ct)).IsValid.Should().BeFalse();
        }

        using (MemoryStream notZip = new([1, 2, 3, 4]))
        {
            _ = (await validator.ValidateAndVerifyPackageAsync(notZip, securityOptions: allowUnsigned, cancellationToken: ct)).IsValid.Should().BeFalse();
        }

        byte[] emptyZip = CreateZip([]);
        _ = (await ValidateBytesAsync(validator, emptyZip, allowUnsigned, ct)).IsValid.Should().BeFalse();

        byte[] missingManifest = CreateZip([("Demo.dll", [1, 2])]);
        _ = (await ValidateBytesAsync(validator, missingManifest, allowUnsigned, ct)).IsValid.Should().BeFalse();

        byte[] duplicateManifest = CreateZip([("plugin.json", "{}"u8.ToArray()), ("PLUGIN.JSON", "{}"u8.ToArray())]);
        _ = (await ValidateBytesAsync(validator, duplicateManifest, allowUnsigned, ct)).IsValid.Should().BeFalse();

        byte[] controlChar = CreateZip([("bad\tname.dll", [1])]);
        _ = (await ValidateBytesAsync(validator, controlChar, allowUnsigned, ct)).IsValid.Should().BeFalse();

        byte[] colonPath = CreateZip([("dir:stream.dll", [1])]);
        _ = (await ValidateBytesAsync(validator, colonPath, allowUnsigned, ct)).IsValid.Should().BeFalse();

        byte[] rootDirOnly = CreateZip([("/", []), ("plugin.json", ValidManifestBytes("com.example.dir")), ("Demo.dll", [1])]);
        _ = (await ValidateBytesAsync(validator, rootDirOnly, allowUnsigned, ct)).IsValid.Should().BeFalse();

        byte[] invalidJson = CreateZip([("plugin.json", "{bad"u8.ToArray())]);
        _ = (await ValidateBytesAsync(validator, invalidJson, allowUnsigned, ct)).IsValid.Should().BeFalse();

        byte[] nullJson = CreateZip([("plugin.json", "null"u8.ToArray())]);
        _ = (await ValidateBytesAsync(validator, nullJson, allowUnsigned, ct)).IsValid.Should().BeFalse();

        byte[] oversizedManifest = CreateZip([("plugin.json", new byte[PluginArchiveValidator.MaxManifestBytes + 1])]);
        _ = (await ValidateBytesAsync(validator, oversizedManifest, allowUnsigned, ct)).IsValid.Should().BeFalse();

        (string Id, string Name, string Version, string ApiVersion, string? MinHost, string Entry)[] invalidManifests =
        [
            ("BAD ID", "N", "1.0.0", "1.0.0", null, "Demo.dll"),
            ("com.example.a", " ", "1.0.0", "1.0.0", null, "Demo.dll"),
            ("com.example.a", "N", "bad", "1.0.0", null, "Demo.dll"),
            ("com.example.a", "N", "1.0.0", "bad", null, "Demo.dll"),
            ("com.example.a", "N", "1.0.0", "1.0.0", "bad", "Demo.dll"),
            ("com.example.a", "N", "1.0.0", "1.0.0", null, " "),
            ("com.example.a", "N", "1.0.0", "1.0.0", null, "sub\\Demo.dll"),
            ("com.example.a", "N", "1.0.0", "1.0.0", null, "sub/../Demo.dll"),
            ("com.example.a", "N", "1.0.0", "1.0.0", null, "StreamActions.Abstractions.dll"),
            ("com.example.a", "N", "1.0.0", "1.0.0", null, "Missing.dll"),
        ];

        foreach ((string id, string name, string ver, string apiVer, string? minHost, string entry) in invalidManifests)
        {
            byte[] json = JsonSerializer.SerializeToUtf8Bytes(new PluginPackageManifest(id, name, ver, apiVer, entry, MinHostVersion: minHost), _jsonOptions);
            byte[] zip = CreateZip([("plugin.json", json), ("Demo.dll", [1, 2])]);
            _ = (await ValidateBytesAsync(validator, zip, allowUnsigned, ct)).IsValid.Should().BeFalse();
        }

        byte[] blockedEntryZip = CreateZip([("plugin.json", JsonSerializer.SerializeToUtf8Bytes(new PluginPackageManifest("com.example.b", "B", "1.0.0", "1.0.0", "sub/StreamActions.Abstractions.dll"), _jsonOptions)), ("sub/StreamActions.Abstractions.dll", [1])]);
        _ = (await ValidateBytesAsync(validator, blockedEntryZip, allowUnsigned, ct)).IsValid.Should().BeFalse();

        byte[] tooManyEntries = CreateZip([.. Enumerable.Range(0, PluginArchiveValidator.MaxEntryCount + 1).Select(static i => ($"d{i}/", Array.Empty<byte>()))]);
        _ = (await ValidateBytesAsync(validator, tooManyEntries, allowUnsigned, ct)).IsValid.Should().BeFalse();

        byte[] validZip = CreateZip([("plugin.json", ValidManifestBytes("com.example.ok")), ("Demo.dll", [1, 2])]);
        string validSha = Convert.ToHexStringLower(SHA256.HashData(validZip));
        PluginSigningKeyPair keyPair = sigService.GenerateKeyPair(PluginSignatureAlgorithms.Es256);
        PluginSignatureEnvelope mismatchedEnv = sigService.CreateSignedEnvelope(
            "com.example.other",
            "1.0.0",
            validSha,
            [new PluginSigningCredential(keyPair.KeyId, keyPair.Algorithm, keyPair.PrivateKeyPem)]);
        _ = sigService.VerifyEnvelope(" ", mismatchedEnv, [], PluginSignaturePolicy.PreferPqcWithFallback).IsValid.Should().BeFalse();
        _ = (await validator.ValidateAndVerifyPackageAsync(new MemoryStream(validZip), mismatchedEnv, [new PluginTrustedKey(keyPair.KeyId, "pub", keyPair.Algorithm, keyPair.PublicKeyPem)], allowUnsigned, cancellationToken: ct)).IsValid.Should().BeFalse();

        PluginSignatureEnvelope validEnv = sigService.CreateSignedEnvelope(
            "com.example.ok",
            "1.0.0",
            validSha,
            [new PluginSigningCredential(keyPair.KeyId, keyPair.Algorithm, keyPair.PrivateKeyPem)]);
        _ = (await validator.ValidateAndVerifyPackageAsync(new MemoryStream(validZip), validEnv, [], allowUnsigned, cancellationToken: ct)).IsValid.Should().BeFalse();
        _ = (await validator.ValidateAndVerifyPackageAsync(
            new MemoryStream(validZip),
            validEnv,
            [new PluginTrustedKey(keyPair.KeyId, "pub", keyPair.Algorithm, keyPair.PublicKeyPem)],
            new SecurityBootstrapOptions { DisableExternalPlugins = true },
            cancellationToken: ct)).IsValid.Should().BeFalse();

        string cancelDir = CreateTempDirectory();
        try
        {
            using CancellationTokenSource canceled = new();
            await canceled.CancelAsync();
            Func<Task> canceledExtract = async () => _ = await PluginArchiveValidator.ExtractSafelyAsync(new MemoryStream(validZip), cancelDir, cancellationToken: canceled.Token).ConfigureAwait(false);
            _ = await canceledExtract.Should().ThrowAsync<OperationCanceledException>();
        }
        finally
        {
            DeleteDirectoryIfExists(cancelDir);
        }
    }

    /// <summary>
    /// Verifies extraction handles directories, bad archives, and cleans up partial files on I/O failure.
    /// </summary>
    [Fact]
    [Trait("Member", "ExtractSafelyAsync")]
    public async Task PluginArchiveValidatorWhenExtractingWithDirectoriesAndIoCollisionCleansUpPartialFiles()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        PluginArchiveValidator validator = new();
        string tempRoot = CreateTempDirectory();
        try
        {
            byte[] zipWithDir = CreateZip([
                ("assets/", []),
                ("plugin.json", ValidManifestBytes("com.example.ext")),
                ("Demo.dll", [1, 2, 3]),
            ]);

            string goodDest = Path.Combine(tempRoot, "good");
            using (MemoryStream ms = new(zipWithDir))
            {
                PluginArchiveVerificationResult ok = await PluginArchiveValidator.ExtractSafelyAsync(ms, goodDest, cancellationToken: ct);
                _ = ok.IsValid.Should().BeTrue();
                _ = Directory.Exists(Path.Combine(goodDest, "assets")).Should().BeTrue();
            }

            string collisionDest = Path.Combine(tempRoot, "collision");
            _ = Directory.CreateDirectory(collisionDest);
            string lockedFile = Path.Combine(collisionDest, "Demo.dll");
            using (FileStream fileLock = new(lockedFile, FileMode.Create, FileAccess.ReadWrite, FileShare.None))
            using (MemoryStream ms = new(zipWithDir))
            {
                PluginArchiveVerificationResult failed = await PluginArchiveValidator.ExtractSafelyAsync(ms, collisionDest, cancellationToken: ct);
                _ = failed.IsValid.Should().BeFalse();
                _ = File.Exists(Path.Combine(collisionDest, "plugin.json")).Should().BeFalse();
            }

            using (MemoryStream empty = new())
            {
                _ = (await PluginArchiveValidator.ExtractSafelyAsync(empty, Path.Combine(tempRoot, "empty"), cancellationToken: ct)).IsValid.Should().BeFalse();
            }

            using (MemoryStream bad = new([9, 8, 7]))
            {
                _ = (await PluginArchiveValidator.ExtractSafelyAsync(bad, Path.Combine(tempRoot, "bad"), cancellationToken: ct)).IsValid.Should().BeFalse();
            }

            byte[] corruptEntryZip = CreateCorruptedCompressedZip();
            _ = (await ValidateBytesAsync(validator, corruptEntryZip, new SecurityBootstrapOptions { AllowUnsignedLocalPlugins = true }, ct)).IsValid.Should().BeFalse();
        }
        finally
        {
            DeleteDirectoryIfExists(tempRoot);
        }
    }

    #endregion

    #region PluginRepositoryManager

    /// <summary>
    /// Verifies repository CRUD, catalog fetching, URL validation, and private key rejection.
    /// </summary>
    [Fact]
    [Trait("Member", "FetchCatalogAsync")]
    public async Task PluginRepositoryManagerWhenFetchingCatalogAndManagingSourcesHandlesSuccessAndFailures()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string tempRoot = CreateTempDirectory();
        try
        {
            PluginSignatureService sigService = new(new StubPqcCapabilities());
            PluginSigningKeyPair keyPair = sigService.GenerateKeyPair(PluginSignatureAlgorithms.Es256);
            PluginRepositoryIndex index = new(1, "repo-ok", "OK Repo", DateTimeOffset.UtcNow, []);
            byte[] indexBytes = JsonSerializer.SerializeToUtf8Bytes(index, _jsonOptions);
            string indexSha = Convert.ToHexStringLower(SHA256.HashData(indexBytes));
            byte[] sigBytes = JsonSerializer.SerializeToUtf8Bytes(
                sigService.CreateSignedEnvelope("repo-ok", "1.0.0", indexSha, [new PluginSigningCredential(keyPair.KeyId, keyPair.Algorithm, keyPair.PrivateKeyPem)]),
                _jsonOptions);

            StubSafeExternalHttpClient http = new(req => req.Url switch
            {
                "https://ok.example.com/index.json" => BytesOk(indexBytes, "\"etag-1\""),
                "https://ok.example.com/index.json.sig" => BytesOk(sigBytes),
                "https://http500.example.com/index.json" => BytesStatus(500),
                "https://throw-safe.example.com/index.json" => throw new SafeExternalHttpException(SafeExternalHttpFailureReason.RequestFailed, "boom"),
                "https://throw-other.example.com/index.json" => throw new InvalidOperationException("unexpected"),
                _ => BytesStatus(404),
            });

            (PluginRepositoryManager manager, InMemoryPluginRepositoryStore store, _) = CreateManager(tempRoot, http, sigService);
            await manager.AddOrUpdateTrustedKeyAsync(new PluginTrustedKey(keyPair.KeyId, "pub", keyPair.Algorithm, keyPair.PublicKeyPem), ct);
            _ = (await manager.GetTrustedKeysAsync(ct)).Should().ContainSingle();

            Func<Task> badUrl = () => manager.AddOrUpdateRepositoryAsync(new PluginRepositorySource("bad", "Bad", "http://insecure.example.com/index.json"), ct).AsTask();
            _ = await badUrl.Should().ThrowAsync<ArgumentException>();

            Func<Task> privateKey = () => manager.AddOrUpdateTrustedKeyAsync(new PluginTrustedKey("pk", "pub", PluginSignatureAlgorithms.Es256, keyPair.PrivateKeyPem), ct).AsTask();
            _ = await privateKey.Should().ThrowAsync<ArgumentException>();

            await manager.AddOrUpdateRepositoryAsync(new PluginRepositorySource("disabled", "Disabled", "https://disabled.example.com/index.json", IsEnabled: false), ct);
            await manager.AddOrUpdateRepositoryAsync(new PluginRepositorySource("ok", "OK", "https://ok.example.com/index.json"), ct);
            await manager.AddOrUpdateRepositoryAsync(new PluginRepositorySource("http500", "Err", "https://http500.example.com/index.json"), ct);
            await manager.AddOrUpdateRepositoryAsync(new PluginRepositorySource("safe", "Safe", "https://throw-safe.example.com/index.json"), ct);
            await manager.AddOrUpdateRepositoryAsync(new PluginRepositorySource("other", "Other", "https://throw-other.example.com/index.json"), ct);

            _ = (await manager.GetRepositoriesAsync(ct)).Should().HaveCount(5);
            IReadOnlyList<PluginRepositoryIndex> catalog = await manager.FetchCatalogAsync(ct);
            _ = catalog.Should().ContainSingle(c => c.RepositoryId == "repo-ok");

            _ = (await manager.RemoveRepositoryAsync("other", ct)).Should().BeTrue();
            _ = (await manager.GetRepositoriesAsync(ct)).Should().HaveCount(4);

            (PluginRepositoryManager disabledManager, _, _) = CreateManager(tempRoot, http, sigService, disableExternalPlugins: true);
            _ = (await disabledManager.FetchCatalogAsync(ct)).Should().BeEmpty();
            _ = store;
        }
        finally
        {
            DeleteDirectoryIfExists(tempRoot);
        }
    }

    /// <summary>
    /// Verifies <see cref="PluginRepositoryManager.FetchVerifiedIndexAsync"/> failure branches and 304 handling.
    /// </summary>
    [Fact]
    [Trait("Member", "FetchVerifiedIndexAsync")]
    public async Task PluginRepositoryManagerWhenIndexOrSignatureInvalidUpdatesErrorStateAndReturnsFailure()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string tempRoot = CreateTempDirectory();
        try
        {
            PluginSignatureService sigService = new(new StubPqcCapabilities());
            PluginSigningKeyPair keyPair = sigService.GenerateKeyPair(PluginSignatureAlgorithms.Es256);
            PluginTrustedKey trustedKey = new(keyPair.KeyId, "pub", keyPair.Algorithm, keyPair.PublicKeyPem);

            byte[] validSigBytes = JsonSerializer.SerializeToUtf8Bytes(
                sigService.CreateSignedEnvelope("r", "1.0.0", Convert.ToHexStringLower(SHA256.HashData("{bad"u8)), [new PluginSigningCredential(keyPair.KeyId, keyPair.Algorithm, keyPair.PrivateKeyPem)]),
                _jsonOptions);
            byte[] nullIndexSigBytes = JsonSerializer.SerializeToUtf8Bytes(
                sigService.CreateSignedEnvelope("r", "1.0.0", Convert.ToHexStringLower(SHA256.HashData("null"u8)), [new PluginSigningCredential(keyPair.KeyId, keyPair.Algorithm, keyPair.PrivateKeyPem)]),
                _jsonOptions);

            StubSafeExternalHttpClient http = new(req => req.Url switch
            {
                "https://notmod.example.com/index.json" => new SafeExternalHttpBytesResponse(304, [], true, "\"e304\"", null, new Dictionary<string, IReadOnlyList<string>>(), null),
                "https://sigthrow.example.com/index.json" => BytesOk("{}"u8.ToArray()),
                "https://sigthrow.example.com/index.json.sig" => throw new SafeExternalHttpException(SafeExternalHttpFailureReason.RequestFailed, "sig err"),
                "https://sig404.example.com/index.json" => BytesOk("{}"u8.ToArray()),
                "https://sig404.example.com/index.json.sig" => BytesStatus(404),
                "https://sigbadjson.example.com/index.json" => BytesOk("{}"u8.ToArray()),
                "https://sigbadjson.example.com/index.json.sig" => BytesOk("{bad"u8.ToArray()),
                "https://signull.example.com/index.json" => BytesOk("{}"u8.ToArray()),
                "https://signull.example.com/index.json.sig" => BytesOk("null"u8.ToArray()),
                "https://sigbad.example.com/index.json" => BytesOk("{}"u8.ToArray()),
                "https://sigbad.example.com/index.json.sig" => BytesOk(validSigBytes),
                "https://idxbadjson.example.com/index.json" => BytesOk("{bad"u8.ToArray()),
                "https://idxbadjson.example.com/index.json.sig" => BytesOk(validSigBytes),
                "https://idxnull.example.com/index.json" => BytesOk("null"u8.ToArray()),
                "https://idxnull.example.com/index.json.sig" => BytesOk(nullIndexSigBytes),
                _ => BytesStatus(400),
            });

            (PluginRepositoryManager manager, _, _) = CreateManager(tempRoot, http, sigService);

            _ = (await manager.FetchVerifiedIndexAsync(new PluginRepositorySource("u", "U", "http://bad.example.com/index.json"), [trustedKey], PluginSignaturePolicy.PreferPqcWithFallback, ct)).Success.Should().BeFalse();
            (bool notModOk, PluginRepositoryIndex? notModIdx, string? notModTag, _) = await manager.FetchVerifiedIndexAsync(new PluginRepositorySource("nm", "NM", "https://notmod.example.com/index.json"), [trustedKey], PluginSignaturePolicy.PreferPqcWithFallback, ct, "\"e304\"");
            _ = notModOk.Should().BeTrue();
            _ = notModIdx.Should().BeNull();
            _ = notModTag.Should().Be("\"e304\"");

            string[] failingUrls =
            [
                "https://sigthrow.example.com/index.json",
                "https://sig404.example.com/index.json",
                "https://sigbadjson.example.com/index.json",
                "https://signull.example.com/index.json",
                "https://sigbad.example.com/index.json",
                "https://idxbadjson.example.com/index.json",
                "https://idxnull.example.com/index.json",
            ];

            foreach (string url in failingUrls)
            {
                _ = (await manager.FetchVerifiedIndexAsync(new PluginRepositorySource("r", "R", url), [trustedKey], PluginSignaturePolicy.PreferPqcWithFallback, ct)).Success.Should().BeFalse();
            }

            _ = PluginRepositoryManager.BuildDefaultSignatureUrl("https://a.example.com/p.saplugin?token=1")
                .Should().Be("https://a.example.com/p.saplugin.sig?token=1");
        }
        finally
        {
            DeleteDirectoryIfExists(tempRoot);
        }
    }

    /// <summary>
    /// Verifies install staging validation, version selection, manual upload buffering, uninstall, and restart detection.
    /// </summary>
    [Fact]
    [Trait("Member", "StageInstallFromRepositoryAsync")]
    public async Task PluginRepositoryManagerWhenStagingInstallsAndUninstallsCoversValidationAndOverwriteBranches()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string tempRoot = CreateTempDirectory();
        try
        {
            PluginSignatureService sigService = new(new StubPqcCapabilities());
            PluginSigningKeyPair keyPair = sigService.GenerateKeyPair(PluginSignatureAlgorithms.Es256);
            PluginSigningCredential cred = new(keyPair.KeyId, keyPair.Algorithm, keyPair.PrivateKeyPem);

            byte[] validArchive = CreateSamplePackageBytes("com.example.demo", "Demo", "1.0.0", "1.0.0", "Demo.dll");
            string validSha = Convert.ToHexStringLower(SHA256.HashData(validArchive));
            byte[] validPkgSig = JsonSerializer.SerializeToUtf8Bytes(sigService.CreateSignedEnvelope("com.example.demo", "1.0.0", validSha, [cred]), _jsonOptions);
            byte[] mismatchManifestArchive = CreateSamplePackageBytes("com.example.other", "Other", "1.0.0", "1.0.0", "Demo.dll");
            string mismatchSha = Convert.ToHexStringLower(SHA256.HashData(mismatchManifestArchive));
            byte[] mismatchPkgSig = JsonSerializer.SerializeToUtf8Bytes(sigService.CreateSignedEnvelope("com.example.other", "1.0.0", mismatchSha, [cred]), _jsonOptions);

            PluginRepositoryIndex index = new(1, "repo", "Repo", DateTimeOffset.UtcNow,
            [
                new PluginRepositoryPackageEntry("com.example.empty", "Empty", Versions: []),
                new PluginRepositoryPackageEntry("com.example.incompat", "Incompat", Versions:
                [
                    new PluginRepositoryVersionEntry("bad", "1.0.0", "https://r.example.com/a.saplugin"),
                    new PluginRepositoryVersionEntry("1.0.0", "bad", "https://r.example.com/a.saplugin"),
                    new PluginRepositoryVersionEntry("1.0.1", "2.0.0", "https://r.example.com/a.saplugin"),
                    new PluginRepositoryVersionEntry("1.0.2", "1.0.0", "https://r.example.com/a.saplugin", MinHostVersion: "bad"),
                    new PluginRepositoryVersionEntry("1.0.3", "1.0.0", "https://r.example.com/a.saplugin", MinHostVersion: "9.0.0"),
                ]),
                new PluginRepositoryPackageEntry("com.example.badurls", "BadUrls", Versions:
                [
                    new PluginRepositoryVersionEntry("1.0.0", "1.0.0", "http://bad.example.com/a.saplugin"),
                    new PluginRepositoryVersionEntry("1.0.1", "1.0.0", "https://r.example.com/a.saplugin", SignatureUrl: "http://bad.example.com/a.sig"),
                ]),
                new PluginRepositoryPackageEntry("com.example.demo", "Demo", Versions:
                [
                    new PluginRepositoryVersionEntry("1.0.0", "1.0.0", "https://r.example.com/demo.saplugin", Sha256: validSha),
                    new PluginRepositoryVersionEntry("1.0.1", "1.0.0", "https://r.example.com/demo404.saplugin", SignatureUrl: "https://r.example.com/sig404.sig"),
                    new PluginRepositoryVersionEntry("1.0.2", "1.0.0", "https://r.example.com/demo404.saplugin", SignatureUrl: "https://r.example.com/sigok.sig"),
                    new PluginRepositoryVersionEntry("1.0.3", "1.0.0", "https://r.example.com/demothrow.saplugin", SignatureUrl: "https://r.example.com/sigok.sig"),
                    new PluginRepositoryVersionEntry("1.0.4", "1.0.0", "https://r.example.com/demo.saplugin", SignatureUrl: "https://r.example.com/sigbad.sig"),
                    new PluginRepositoryVersionEntry("1.0.5", "1.0.0", "https://r.example.com/demo.saplugin", SignatureUrl: "https://r.example.com/signull.sig"),
                    new PluginRepositoryVersionEntry("1.0.6", "1.0.0", "https://r.example.com/demo.saplugin", SignatureUrl: "https://r.example.com/sigok.sig", Sha256: "0000"),
                    new PluginRepositoryVersionEntry("1.0.7", "1.0.0", "https://r.example.com/mismatch.saplugin", SignatureUrl: "https://r.example.com/mismatch.sig"),
                ]),
            ]);

            byte[] indexBytes = JsonSerializer.SerializeToUtf8Bytes(index, _jsonOptions);
            byte[] indexSig = JsonSerializer.SerializeToUtf8Bytes(
                sigService.CreateSignedEnvelope("repo", "1.0.0", Convert.ToHexStringLower(SHA256.HashData(indexBytes)), [cred]),
                _jsonOptions);

            StubSafeExternalHttpClient http = new(req => req.Url switch
            {
                "https://r.example.com/index.json" => BytesOk(indexBytes),
                "https://r.example.com/index.json.sig" => BytesOk(indexSig),
                "https://r.example.com/demo.saplugin" => BytesOk(validArchive),
                "https://r.example.com/demo.saplugin.sig" => BytesOk(validPkgSig),
                "https://r.example.com/sigok.sig" => BytesOk(validPkgSig),
                "https://r.example.com/sig404.sig" => BytesStatus(404),
                "https://r.example.com/demo404.saplugin" => BytesStatus(404),
                "https://r.example.com/demothrow.saplugin" => throw new SafeExternalHttpException(SafeExternalHttpFailureReason.RequestFailed, "net"),
                "https://r.example.com/sigbad.sig" => BytesOk("{bad"u8.ToArray()),
                "https://r.example.com/signull.sig" => BytesOk("null"u8.ToArray()),
                "https://r.example.com/mismatch.saplugin" => BytesOk(mismatchManifestArchive),
                "https://r.example.com/mismatch.sig" => BytesOk(mismatchPkgSig),
                _ => BytesStatus(404),
            });

            (PluginRepositoryManager manager, _, _) = CreateManager(tempRoot, http, sigService);
            _ = manager.HasPendingRestart.Should().BeFalse();

            await manager.AddOrUpdateTrustedKeyAsync(new PluginTrustedKey(keyPair.KeyId, "pub", keyPair.Algorithm, keyPair.PublicKeyPem), ct);
            await manager.AddOrUpdateRepositoryAsync(new PluginRepositorySource("disabled", "Disabled", "https://r.example.com/index.json", IsEnabled: false), ct);
            await manager.AddOrUpdateRepositoryAsync(new PluginRepositorySource("repo", "Repo", "https://r.example.com/index.json"), ct);

            _ = (await manager.StageInstallFromRepositoryAsync(" ", "com.example.demo", cancellationToken: ct)).IsValid.Should().BeFalse();
            _ = (await manager.StageInstallFromRepositoryAsync("repo", "INVALID", cancellationToken: ct)).IsValid.Should().BeFalse();
            _ = (await manager.StageInstallFromRepositoryAsync("missing", "com.example.demo", cancellationToken: ct)).IsValid.Should().BeFalse();
            _ = (await manager.StageInstallFromRepositoryAsync("disabled", "com.example.demo", cancellationToken: ct)).IsValid.Should().BeFalse();
            _ = (await manager.StageInstallFromRepositoryAsync("repo", "com.example.missing", cancellationToken: ct)).IsValid.Should().BeFalse();
            _ = (await manager.StageInstallFromRepositoryAsync("repo", "com.example.empty", cancellationToken: ct)).IsValid.Should().BeFalse();
            _ = (await manager.StageInstallFromRepositoryAsync("repo", "com.example.incompat", cancellationToken: ct)).IsValid.Should().BeFalse();
            _ = (await manager.StageInstallFromRepositoryAsync("repo", "com.example.incompat", "9.9.9", ct)).IsValid.Should().BeFalse();
            _ = (await manager.StageInstallFromRepositoryAsync("repo", "com.example.incompat", "1.0.3", ct)).IsValid.Should().BeFalse();
            _ = (await manager.StageInstallFromRepositoryAsync("repo", "com.example.badurls", "1.0.0", ct)).IsValid.Should().BeFalse();
            _ = (await manager.StageInstallFromRepositoryAsync("repo", "com.example.badurls", "1.0.1", ct)).IsValid.Should().BeFalse();

            foreach (string ver in new[] { "1.0.1", "1.0.2", "1.0.3", "1.0.4", "1.0.5", "1.0.6", "1.0.7" })
            {
                _ = (await manager.StageInstallFromRepositoryAsync("repo", "com.example.demo", ver, ct)).IsValid.Should().BeFalse();
            }

            string pluginsDir = Path.Combine(tempRoot, "plugins");
            string uninstallDir = PluginStagingLayout.GetUninstallDirectory(pluginsDir);
            _ = Directory.CreateDirectory(uninstallDir);
            _ = manager.HasPendingRestart.Should().BeFalse();

            string markerPath = PluginStagingLayout.GetUninstallMarkerPath(pluginsDir, "com.example.demo");
            await File.WriteAllTextAsync(markerPath, "{}", ct);
            _ = manager.HasPendingRestart.Should().BeTrue();

            _ = (await manager.StageInstallFromRepositoryAsync("repo", "com.example.demo", "1.0.0", ct)).IsValid.Should().BeTrue();
            _ = File.Exists(markerPath).Should().BeFalse();

            _ = (await manager.StageInstallFromRepositoryAsync("repo", "com.example.demo", "1.0.0", ct)).IsValid.Should().BeTrue();
            _ = (await manager.StageUninstallAsync("INVALID", ct)).Should().BeFalse();
            (PluginRepositoryManager missingIndexManager, _, _) = CreateManager(tempRoot, new StubSafeExternalHttpClient(_ => BytesStatus(404)), sigService);
            _ = (await missingIndexManager.StageInstallFromRepositoryAsync("repo", "com.example.demo", "1.0.0", ct)).IsValid.Should().BeFalse();
            _ = (await manager.StageUninstallAsync("com.example.nonexistent", ct)).Should().BeFalse();
            _ = (await manager.StageUninstallAsync("com.example.demo", ct)).Should().BeTrue();

            using (NonSeekableStream bigStream = new(new byte[32]))
            {
                (PluginRepositoryManager tinyManager, _, _) = CreateManager(tempRoot, http, sigService, maxArchiveBytes: 10);
                _ = (await tinyManager.StageManualUploadAsync(bigStream, cancellationToken: ct)).IsValid.Should().BeFalse();
            }

            using (MemoryStream emptyStream = new())
            {
                _ = (await manager.StageManualUploadAsync(emptyStream, cancellationToken: ct)).IsValid.Should().BeFalse();
            }

            using (MemoryStream seekableTooBig = new(new byte[32]))
            {
                (PluginRepositoryManager tinyManager, _, _) = CreateManager(tempRoot, http, sigService, maxArchiveBytes: 10);
                _ = (await tinyManager.StageManualUploadAsync(seekableTooBig, cancellationToken: ct)).IsValid.Should().BeFalse();
            }

            (PluginRepositoryManager disabledManager, _, _) = CreateManager(tempRoot, http, sigService, disableExternalPlugins: true);
            _ = (await disabledManager.StageInstallFromRepositoryAsync("repo", "com.example.demo", "1.0.0", ct)).IsValid.Should().BeFalse();
            _ = (await disabledManager.StageUninstallAsync("com.example.demo", ct)).Should().BeFalse();
        }
        finally
        {
            DeleteDirectoryIfExists(tempRoot);
        }
    }

    /// <summary>
    /// Verifies <see cref="PluginRepositoryManager.GetInstalledPluginsAsync"/> merges disk, runtime registry, staging, and uninstall markers.
    /// </summary>
    [Fact]
    [Trait("Member", "GetInstalledPluginsAsync")]
    public async Task PluginRepositoryManagerWhenEnumeratingInstalledPluginsMergesDiskStagingAndRuntimeRegistry()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string tempRoot = CreateTempDirectory();
        try
        {
            PluginSignatureService sigService = new(new StubPqcCapabilities());
            string pluginsDir = Path.Combine(tempRoot, "plugins");
            string diskPluginDir = PluginStagingLayout.GetInstalledPluginDirectory(pluginsDir, "com.example.disk");
            _ = Directory.CreateDirectory(diskPluginDir);
            await File.WriteAllBytesAsync(Path.Combine(diskPluginDir, "plugin.json"), ValidManifestBytes("com.example.disk"), ct);
            await File.WriteAllTextAsync(Path.Combine(diskPluginDir, PluginStagingLayout.SignatureEnvelopeFileName), "{\"schemaVersion\":2,\"pluginId\":\"com.example.disk\",\"version\":\"1.0.0\",\"sha256\":\"aa\",\"signatures\":[{\"keyId\":\"k-disk\",\"algorithm\":\"ES256\",\"signatureBase64\":\"AA==\"}]}", ct);

            _ = Directory.CreateDirectory(Path.Combine(pluginsDir, ".hidden"));
            string invalidDir = Path.Combine(pluginsDir, "invalid-dir");
            _ = Directory.CreateDirectory(invalidDir);
            await File.WriteAllTextAsync(Path.Combine(invalidDir, "plugin.json"), "{bad", ct);
            await File.WriteAllTextAsync(Path.Combine(invalidDir, PluginStagingLayout.SignatureEnvelopeFileName), "{bad", ct);
            await File.WriteAllTextAsync(Path.Combine(invalidDir, PluginStagingLayout.StagedMetadataFileName), "{bad", ct);

            string unsignedNoErrorDir = PluginStagingLayout.GetInstalledPluginDirectory(pluginsDir, "com.example.unsigned-skip");
            _ = Directory.CreateDirectory(unsignedNoErrorDir);
            await File.WriteAllBytesAsync(Path.Combine(unsignedNoErrorDir, "plugin.json"), ValidManifestBytes("com.example.unsigned-skip"), ct);

            string stagedEmptyDir = PluginStagingLayout.GetStagedPluginDirectory(pluginsDir, "com.example.empty-staged");
            _ = Directory.CreateDirectory(stagedEmptyDir);

            string stagedUpdateDir = PluginStagingLayout.GetStagedPluginDirectory(pluginsDir, "com.example.disk");
            _ = Directory.CreateDirectory(stagedUpdateDir);
            await File.WriteAllBytesAsync(Path.Combine(stagedUpdateDir, "plugin.json"), ValidManifestBytes("com.example.disk"), ct);

            string stagedInstallDir = PluginStagingLayout.GetStagedPluginDirectory(pluginsDir, "com.example.new-install");
            _ = Directory.CreateDirectory(stagedInstallDir);
            await File.WriteAllBytesAsync(Path.Combine(stagedInstallDir, "plugin.json"), ValidManifestBytes("com.example.new-install"), ct);

            string uninstallDir = PluginStagingLayout.GetUninstallDirectory(pluginsDir);
            _ = Directory.CreateDirectory(uninstallDir);
            await File.WriteAllTextAsync(PluginStagingLayout.GetUninstallMarkerPath(pluginsDir, "com.example.runtime-only"), "{}", ct);

            ExternalPluginRuntimeRegistry runtimeRegistry = new([
                new LoadedExternalPluginRecord("com.example.runtime-only", "Runtime Only", "1.0.0", AssemblyName: "Runtime.Only", IsUnsigned: true, LoadError: "bad dep"),
                new LoadedExternalPluginRecord("com.example.disk", "Disk Plugin", "1.0.0", AssemblyName: "Disk.Plugin", IsUnsigned: false, VerifiedKeyId: "k-disk"),
            ]);

            using ServiceProvider provider = new ServiceCollection().BuildServiceProvider();
            using InMemoryEventBus bus = new(NullLogger<InMemoryEventBus>.Instance);
            PluginManager pluginManager = new(
                [CreateExternalDiskPluginStub()],
                provider,
                bus,
                NullLoggerFactory.Instance,
                Options.Create(new BootstrapOptions { Security = new SecurityBootstrapOptions { AllowUnsignedLocalPlugins = true } }),
                [new PluginManifestMetadata("com.example.disk", "Disk", new Version(1, 0, 0), new Version(1, 0, 0), "Disk.dll", IsUnsigned: false)]);

            StubSafeExternalHttpClient http = new(_ => BytesStatus(404));
            (PluginRepositoryManager manager, _, _) = CreateManager(
                tempRoot,
                http,
                sigService,
                pluginManager: pluginManager,
                runtimeRegistry: runtimeRegistry);

            IReadOnlyList<InstalledPluginInfo> installed = await manager.GetInstalledPluginsAsync(ct);
            _ = manager.HasPendingRestart.Should().BeTrue();
            _ = manager.IsAllowedFeedUrl(" ", out _).Should().BeFalse();
            _ = installed.Should().Contain(p => p.Id == "com.example.disk" && p.PendingOperation == StagedPluginOperation.Update);
            _ = installed.Should().Contain(p => p.Id == "com.example.runtime-only" && p.PendingOperation == StagedPluginOperation.Uninstall && p.LoadError == "bad dep");
            _ = installed.Should().Contain(p => p.Id == "com.example.new-install" && p.PendingOperation == StagedPluginOperation.Install);
            _ = installed.Should().NotContain(p => p.Id == "com.example.unsigned-skip");
            _ = installed.Should().NotContain(p => p.Id == "com.example.empty-staged");
        }
        finally
        {
            DeleteDirectoryIfExists(tempRoot);
        }
    }

    #endregion

    #region PluginRepositoryUpdateScanner

    /// <summary>
    /// Verifies periodic loop ticks, dynamic interval updates, error isolation, 304 reuse, and lifecycle restarts.
    /// </summary>
    [Fact]
    [Trait("Member", "StartAsync")]
    public async Task PluginRepositoryUpdateScannerWhenRunningPeriodicLoopAndScanningHandlesTicksAndErrors()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string tempRoot = CreateTempDirectory();
        try
        {
            PluginSignatureService sigService = new(new StubPqcCapabilities());
            PluginSigningKeyPair keyPair = sigService.GenerateKeyPair(PluginSignatureAlgorithms.Es256);
            PluginSigningCredential cred = new(keyPair.KeyId, keyPair.Algorithm, keyPair.PrivateKeyPem);

            PluginRepositoryIndex index = new(1, "repo", "Repo", DateTimeOffset.UtcNow,
            [
                new PluginRepositoryPackageEntry("com.example.ext", "Ext", Versions:
                [
                    new PluginRepositoryVersionEntry("1.2.0", "1.0.0", "https://u.example.com/ext-1.2.0.saplugin"),
                    new PluginRepositoryVersionEntry("2.0.0", "2.0.0", "https://u.example.com/ext-2.0.0.saplugin"),
                ]),
                new PluginRepositoryPackageEntry("com.example.empty", "Empty", Versions: null),
            ]);
            byte[] indexBytes = JsonSerializer.SerializeToUtf8Bytes(index, _jsonOptions);
            byte[] indexSig = JsonSerializer.SerializeToUtf8Bytes(
                sigService.CreateSignedEnvelope("repo", "1.0.0", Convert.ToHexStringLower(SHA256.HashData(indexBytes)), [cred]),
                _jsonOptions);

            int fetchCount = 0;
            StubSafeExternalHttpClient http = new(req => req.Url switch
            {
                "https://u.example.com/index.json" => Interlocked.Increment(ref fetchCount) == 1
                    ? BytesOk(indexBytes, "\"v1\"")
                    : new SafeExternalHttpBytesResponse(304, [], true, "\"v1\"", null, new Dictionary<string, IReadOnlyList<string>>(), null),
                "https://u.example.com/index.json.sig" => BytesOk(indexSig),
                "https://throw.example.com/index.json" => throw new InvalidOperationException("boom"),
                _ => BytesStatus(404),
            });

            ExternalPluginRuntimeRegistry runtimeRegistry = new([
                new LoadedExternalPluginRecord("com.example.ext", "Ext", "1.0.0", AssemblyName: "Ext.Plugin", IsUnsigned: false),
                new LoadedExternalPluginRecord("com.example.badver", "BadVer", "not-semver", AssemblyName: "Bad.Plugin", IsUnsigned: false),
                new LoadedExternalPluginRecord("com.example.empty", "Empty", "1.0.0", AssemblyName: "Empty.Plugin", IsUnsigned: false),
            ]);

            FakeTimeProvider clock = new(new DateTimeOffset(2026, 6, 1, 12, 0, 0, TimeSpan.Zero));
            (PluginRepositoryManager manager, InMemoryPluginRepositoryStore store, _) = CreateManager(tempRoot, http, sigService, runtimeRegistry: runtimeRegistry);
            await store.AddOrUpdateTrustedKeyAsync(new PluginTrustedKey(keyPair.KeyId, "pub", keyPair.Algorithm, keyPair.PublicKeyPem), ct);
            await store.AddOrUpdateRepositoryAsync(new PluginRepositorySource("disabled", "Disabled", "https://disabled.example.com/index.json", IsEnabled: false), ct);
            await store.AddOrUpdateRepositoryAsync(new PluginRepositorySource("repo", "Repo", "https://u.example.com/index.json"), ct);
            await store.AddOrUpdateRepositoryAsync(new PluginRepositorySource("throw", "Throw", "https://throw.example.com/index.json"), ct);

            StubInstanceSettingsService settingsService = new(new InstanceSettings
            {
                PluginUpdateAutoScanEnabled = true,
                PluginUpdateScanIntervalMinutes = 10,
            });

            IOptions<BootstrapOptions> bootstrap = Options.Create(new BootstrapOptions
            {
                Paths = new PathBootstrapOptions { ConfigDir = Path.Combine(tempRoot, "config"), PluginsDir = Path.Combine(tempRoot, "plugins") },
            });

            using PluginRepositoryUpdateScanner scanner = new(
                store,
                manager,
                bootstrap,
                clock,
                NullLogger<PluginRepositoryUpdateScanner>.Instance,
                settingsService);

            PluginUpdateAvailabilitySnapshot firstScan = await scanner.ScanNowAsync(ct);
            _ = firstScan.AvailableUpdates.Should().ContainSingle(u => u.PluginId == "com.example.ext" && u.LatestVersion == "1.2.0");

            PluginUpdateAvailabilitySnapshot secondScan = await scanner.ScanNowAsync(ct);
            _ = secondScan.AvailableUpdates.Should().ContainSingle(u => u.PluginId == "com.example.ext" && u.LatestVersion == "1.2.0");

            TaskCompletionSource scanTickTcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
            Action onCompleted = () => scanTickTcs.TrySetResult();
            scanner.ScanCompletedForTests += onCompleted;
            try
            {
                await scanner.StartAsync(ct);
                await scanner.StartAsync(ct);

                settingsService.Current = new InstanceSettings
                {
                    PluginUpdateAutoScanEnabled = true,
                    PluginUpdateScanIntervalMinutes = 15,
                };
                clock.Advance(TimeSpan.FromMinutes(10));
                await scanTickTcs.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);

                settingsService.Current = new InstanceSettings
                {
                    PluginUpdateAutoScanEnabled = false,
                    PluginUpdateScanIntervalMinutes = 0,
                };
                clock.Advance(TimeSpan.FromMinutes(15));

                await scanner.StopAsync(ct);
                await scanner.StopAsync(ct);
            }
            finally
            {
                scanner.ScanCompletedForTests -= onCompleted;
            }

            using PluginRepositoryUpdateScanner throwingScanner = new(
                store,
                manager,
                bootstrap,
                clock,
                NullLogger<PluginRepositoryUpdateScanner>.Instance,
                new ThrowingInstanceSettingsService());
            await throwingScanner.StartAsync(ct);
            clock.Advance(TimeSpan.FromMinutes(360));
            await throwingScanner.StopAsync(ct);

            scanner.Dispose();
            scanner.Dispose();
            Func<Task> startAfterDispose = () => scanner.StartAsync(ct);
            _ = await startAfterDispose.Should().ThrowAsync<ObjectDisposedException>();

            IOptions<BootstrapOptions> disabledOptions = Options.Create(new BootstrapOptions
            {
                Paths = new PathBootstrapOptions { ConfigDir = Path.Combine(tempRoot, "config"), PluginsDir = Path.Combine(tempRoot, "plugins") },
                Security = new SecurityBootstrapOptions { DisableExternalPlugins = true },
            });
            using PluginRepositoryUpdateScanner disabledScanner = new(
                store,
                manager,
                disabledOptions,
                clock,
                NullLogger<PluginRepositoryUpdateScanner>.Instance,
                instanceSettingsService: null);
            _ = (await disabledScanner.ScanNowAsync(ct)).AvailableUpdates.Should().BeEmpty();
        }
        finally
        {
            DeleteDirectoryIfExists(tempRoot);
        }
    }

    #endregion

    /// <summary>
    /// Creates a configured <see cref="PluginRepositoryManager"/> backed by in-memory stores.
    /// </summary>
    /// <param name="rootDir">Temporary directory root.</param>
    /// <param name="httpClient">Stub HTTP client.</param>
    /// <param name="sigService">Signature service.</param>
    /// <param name="disableExternalPlugins">Whether external plugins are disabled.</param>
    /// <param name="allowUnsignedLocalPlugins">Whether unsigned local plugins are allowed.</param>
    /// <param name="maxArchiveBytes">Maximum allowed archive byte count.</param>
    /// <param name="pluginManager">Optional plugin manager.</param>
    /// <param name="runtimeRegistry">Optional runtime registry.</param>
    /// <returns>The manager, store, and mirror instances.</returns>
    private static (PluginRepositoryManager Manager, InMemoryPluginRepositoryStore Store, PluginTrustedKeyMirror Mirror) CreateManager(
        string rootDir,
        ISafeExternalHttpClient httpClient,
        PluginSignatureService sigService,
        bool disableExternalPlugins = false,
        bool allowUnsignedLocalPlugins = false,
        long maxArchiveBytes = PluginArchiveValidator.DefaultMaxArchiveBytes,
        IPluginManager? pluginManager = null,
        IExternalPluginRuntimeRegistry? runtimeRegistry = null)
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
                MaxPluginArchiveBytes = maxArchiveBytes,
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
            allowInsecureHttpForTests: false,
            runtimeRegistry: runtimeRegistry);

        return (manager, store, mirror);
    }

    /// <summary>
    /// Validates raw ZIP bytes against <paramref name="validator"/>.
    /// </summary>
    /// <param name="validator">The validator instance.</param>
    /// <param name="bytes">Raw ZIP payload bytes.</param>
    /// <param name="security">Security policy options.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>The verification result.</returns>
    private static ValueTask<PluginArchiveVerificationResult> ValidateBytesAsync(
        PluginArchiveValidator validator,
        byte[] bytes,
        SecurityBootstrapOptions security,
        CancellationToken ct) =>
        validator.ValidateAndVerifyPackageAsync(new MemoryStream(bytes), securityOptions: security, cancellationToken: ct);

    /// <summary>
    /// Builds UTF-8 bytes for a valid <c>plugin.json</c> manifest referencing <c>Demo.dll</c>.
    /// </summary>
    /// <param name="pluginId">The plugin identifier.</param>
    /// <returns>Serialized JSON bytes.</returns>
    private static byte[] ValidManifestBytes(string pluginId) =>
        JsonSerializer.SerializeToUtf8Bytes(new PluginPackageManifest(pluginId, "Demo Plugin", "1.0.0", "1.0.0", "Demo.dll"), _jsonOptions);

    /// <summary>
    /// Creates a ZIP package containing a valid manifest and dummy <c>Demo.dll</c>.
    /// </summary>
    /// <param name="pluginId">The plugin identifier.</param>
    /// <param name="name">Display name.</param>
    /// <param name="version">Version string.</param>
    /// <param name="pluginApiVersion">API version string.</param>
    /// <param name="entryAssembly">Entry assembly path.</param>
    /// <returns>Serialized ZIP bytes.</returns>
    private static byte[] CreateSamplePackageBytes(string pluginId, string name, string version, string pluginApiVersion, string entryAssembly)
    {
        byte[] manifestBytes = JsonSerializer.SerializeToUtf8Bytes(new PluginPackageManifest(pluginId, name, version, pluginApiVersion, entryAssembly), _jsonOptions);
        return CreateZip([("plugin.json", manifestBytes), (entryAssembly, [0x4D, 0x5A, 0x90, 0x00])]);
    }

    /// <summary>
    /// Builds an in-memory ZIP archive from the given entries.
    /// </summary>
    /// <param name="entries">Entry name and content pairs.</param>
    /// <returns>Serialized ZIP bytes.</returns>
    private static byte[] CreateZip(IReadOnlyList<(string Name, byte[] Content)> entries)
    {
        using MemoryStream ms = new();
        using (ZipArchive zip = new(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach ((string name, byte[] content) in entries)
            {
                ZipArchiveEntry entry = zip.CreateEntry(name, CompressionLevel.Optimal);
                if (!name.EndsWith('/'))
                {
                    using Stream s = entry.Open();
                    s.Write(content, 0, content.Length);
                }
            }
        }

        return ms.ToArray();
    }

    /// <summary>
    /// Creates a ZIP archive whose compressed entry bytes are corrupted after creation.
    /// </summary>
    /// <returns>Corrupted ZIP bytes.</returns>
    private static byte[] CreateCorruptedCompressedZip()
    {
        byte[] payload = Encoding.UTF8.GetBytes(new string('A', 200));
        byte[] zip = CreateZip([("data.bin", payload)]);
        int localHeaderEnd = 30 + "data.bin".Length;
        zip[localHeaderEnd] ^= 0xFF;
        zip[localHeaderEnd + 1] ^= 0xAA;
        return zip;
    }

    /// <summary>
    /// Creates a successful 200 binary response.
    /// </summary>
    /// <param name="content">Response body bytes.</param>
    /// <param name="etag">Optional ETag header.</param>
    /// <returns>A binary HTTP response.</returns>
    private static SafeExternalHttpBytesResponse BytesOk(byte[] content, string? etag = null) =>
        new(200, content, false, etag, "application/octet-stream", new Dictionary<string, IReadOnlyList<string>>(), null);

    /// <summary>
    /// Creates a binary response for an error HTTP status code.
    /// </summary>
    /// <param name="statusCode">HTTP status code.</param>
    /// <returns>A binary HTTP response.</returns>
    private static SafeExternalHttpBytesResponse BytesStatus(int statusCode) =>
        new(statusCode, [], false, null, null, new Dictionary<string, IReadOnlyList<string>>(), $"HTTP {statusCode}");

    /// <summary>
    /// Creates a unique temporary directory for isolated filesystem tests.
    /// </summary>
    /// <returns>Full path to the created directory.</returns>
    private static string CreateTempDirectory()
    {
        string path = Path.Combine(Path.GetTempPath(), $"sa-plugins-cov-{Guid.NewGuid():N}");
        _ = Directory.CreateDirectory(path);
        return path;
    }

    /// <summary>
    /// Deletes a temporary directory tree if it exists.
    /// </summary>
    /// <param name="path">Directory path to delete.</param>
    private static void DeleteDirectoryIfExists(string path)
    {
        if (Directory.Exists(path))
        {
            Directory.Delete(path, recursive: true);
        }
    }

    /// <summary>
    /// Stub PQC runtime capabilities reporting no native PQC support for deterministic classical tests.
    /// </summary>
    private sealed class StubPqcCapabilities : IPqcRuntimeCapabilities
    {
        /// <inheritdoc/>
        public bool MlKemSupported => false;

        /// <inheritdoc/>
        public bool MlDsaSupported => false;

        /// <inheritdoc/>
        public bool CompositeMlDsaSupported => false;

        /// <inheritdoc/>
        public bool SlhDsaSupported => false;
    }

    /// <summary>
    /// Stub <see cref="ISafeExternalHttpClient"/> returning scripted binary responses.
    /// </summary>
    /// <param name="handler">Delegate returning responses per request.</param>
    private sealed class StubSafeExternalHttpClient(Func<SafeExternalHttpRequest, SafeExternalHttpBytesResponse> handler) : ISafeExternalHttpClient
    {
        /// <inheritdoc/>
        public ValueTask<SafeExternalHttpResponse> SendAsync(SafeExternalHttpRequest request, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<SafeExternalHttpBytesResponse> SendBytesAsync(SafeExternalHttpRequest request, long maxResponseBytes, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(handler(request));
    }

    /// <summary>
    /// Stub <see cref="IPartitionLeaseCoordinator"/> for dynamic lease shard routing tests.
    /// </summary>
    /// <param name="mode">Configured assignment mode.</param>
    /// <param name="bucketCount">Configured bucket count.</param>
    /// <param name="ownedRole">Role for which <see cref="OwnedBuckets"/> applies.</param>
    private sealed class StubLeaseCoordinator(ShardAssignmentMode mode, int bucketCount, string ownedRole) : IPartitionLeaseCoordinator
    {
        /// <summary>
        /// Gets the mutable set of owned virtual buckets.
        /// </summary>
        public HashSet<int> OwnedBuckets { get; } = [];

        /// <inheritdoc/>
        public ShardAssignmentMode AssignmentMode => mode;

        /// <inheritdoc/>
        public int VirtualBucketCount => bucketCount;

        /// <inheritdoc/>
        public event EventHandler<PartitionOwnershipChangedEventArgs>? OwnershipChanged
        {
            add { }
            remove { }
        }

        /// <inheritdoc/>
        public IReadOnlyCollection<int> GetOwnedBuckets(string role) => this.OwnedBuckets;

        /// <inheritdoc/>
        public bool IsBucketOwned(string role, int bucketId) =>
            string.Equals(role, ownedRole, StringComparison.OrdinalIgnoreCase) && this.OwnedBuckets.Contains(bucketId);

        /// <inheritdoc/>
        public long? GetFencingToken(string role, int bucketId) => null;

        /// <inheritdoc/>
        public ValueTask TriggerRebalanceAsync(CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
    }

    /// <summary>
    /// Minimal <see cref="IPlugin"/> implementation for manager and fingerprint tests.
    /// </summary>
    /// <param name="id">Plugin identifier.</param>
    /// <param name="name">Plugin display name.</param>
    /// <param name="version">Plugin version.</param>
    /// <param name="onInit">Optional initialization delegate.</param>
    private sealed class StubPlugin(string id, string name, Version version, Action<IPluginContext>? onInit = null) : IPlugin
    {
        /// <inheritdoc/>
        public string Id => id;

        /// <inheritdoc/>
        public string Name => name;

        /// <inheritdoc/>
        public Version Version => version;

        /// <inheritdoc/>
        public ValueTask InitializeAsync(IPluginContext context, CancellationToken cancellationToken = default)
        {
            onInit?.Invoke(context);
            return ValueTask.CompletedTask;
        }

        /// <inheritdoc/>
        public ValueTask ShutdownAsync(CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
    }

    /// <summary>
    /// Creates an <see cref="IPlugin"/> instance in a dynamic non-<c>StreamActions.</c> assembly to exercise external plugin discovery branches.
    /// </summary>
    /// <returns>An <see cref="IPlugin"/> instance whose assembly name does not start with <c>StreamActions.</c>.</returns>
    private static IPlugin CreateExternalDiskPluginStub()
    {
        AssemblyBuilder assemblyBuilder = AssemblyBuilder.DefineDynamicAssembly(new AssemblyName("ThirdPartyDemoPlugin"), AssemblyBuilderAccess.RunAndCollect);
        ModuleBuilder moduleBuilder = assemblyBuilder.DefineDynamicModule("ThirdPartyDemoPlugin");
        TypeBuilder typeBuilder = moduleBuilder.DefineType("ThirdPartyDiskPlugin", TypeAttributes.Public | TypeAttributes.Class | TypeAttributes.Sealed);
        typeBuilder.AddInterfaceImplementation(typeof(IPlugin));

        MethodInfo getId = typeof(IPlugin).GetMethod("get_Id") ?? throw new InvalidOperationException("Missing IPlugin.get_Id.");
        MethodInfo getName = typeof(IPlugin).GetMethod("get_Name") ?? throw new InvalidOperationException("Missing IPlugin.get_Name.");
        MethodInfo getVersion = typeof(IPlugin).GetMethod("get_Version") ?? throw new InvalidOperationException("Missing IPlugin.get_Version.");
        MethodInfo initMethod = typeof(IPlugin).GetMethod(nameof(IPlugin.InitializeAsync)) ?? throw new InvalidOperationException("Missing IPlugin.InitializeAsync.");
        MethodInfo shutdownMethod = typeof(IPlugin).GetMethod(nameof(IPlugin.ShutdownAsync)) ?? throw new InvalidOperationException("Missing IPlugin.ShutdownAsync.");
        ConstructorInfo versionCtor = typeof(Version).GetConstructor([typeof(int), typeof(int), typeof(int)]) ?? throw new InvalidOperationException("Missing Version(int, int, int).");

        DefineStringGetter(typeBuilder, "get_Id", "com.example.disk", getId);
        DefineStringGetter(typeBuilder, "get_Name", "Disk", getName);

        MethodBuilder getVersionImpl = typeBuilder.DefineMethod(
            "get_Version",
            MethodAttributes.Public | MethodAttributes.Virtual | MethodAttributes.Final | MethodAttributes.HideBySig | MethodAttributes.NewSlot,
            typeof(Version),
            Type.EmptyTypes);
        ILGenerator versionIl = getVersionImpl.GetILGenerator();
        versionIl.Emit(OpCodes.Ldc_I4_1);
        versionIl.Emit(OpCodes.Ldc_I4_0);
        versionIl.Emit(OpCodes.Ldc_I4_0);
        versionIl.Emit(OpCodes.Newobj, versionCtor);
        versionIl.Emit(OpCodes.Ret);
        typeBuilder.DefineMethodOverride(getVersionImpl, getVersion);

        DefineCompletedValueTaskMethod(typeBuilder, "InitializeAsync", [typeof(IPluginContext), typeof(CancellationToken)], initMethod);
        DefineCompletedValueTaskMethod(typeBuilder, "ShutdownAsync", [typeof(CancellationToken)], shutdownMethod);

        Type createdType = typeBuilder.CreateType() ?? throw new InvalidOperationException("Failed to create dynamic plugin type.");
        return (IPlugin)(Activator.CreateInstance(createdType) ?? throw new InvalidOperationException("Failed to instantiate dynamic plugin type."));
    }

    /// <summary>
    /// Emits a string property getter returning a constant literal on <paramref name="typeBuilder"/>.
    /// </summary>
    /// <param name="typeBuilder">The target dynamic type builder.</param>
    /// <param name="name">The getter method name.</param>
    /// <param name="value">The constant string to return.</param>
    /// <param name="interfaceMethod">The interface getter being implemented.</param>
    private static void DefineStringGetter(TypeBuilder typeBuilder, string name, string value, MethodInfo interfaceMethod)
    {
        MethodBuilder method = typeBuilder.DefineMethod(
            name,
            MethodAttributes.Public | MethodAttributes.Virtual | MethodAttributes.Final | MethodAttributes.HideBySig | MethodAttributes.NewSlot,
            typeof(string),
            Type.EmptyTypes);
        ILGenerator il = method.GetILGenerator();
        il.Emit(OpCodes.Ldstr, value);
        il.Emit(OpCodes.Ret);
        typeBuilder.DefineMethodOverride(method, interfaceMethod);
    }

    /// <summary>
    /// Emits a method returning <see cref="ValueTask.CompletedTask"/> on <paramref name="typeBuilder"/>.
    /// </summary>
    /// <param name="typeBuilder">The target dynamic type builder.</param>
    /// <param name="name">The method name.</param>
    /// <param name="parameterTypes">The parameter types.</param>
    /// <param name="interfaceMethod">The interface method being implemented.</param>
    private static void DefineCompletedValueTaskMethod(TypeBuilder typeBuilder, string name, Type[] parameterTypes, MethodInfo interfaceMethod)
    {
        MethodBuilder method = typeBuilder.DefineMethod(
            name,
            MethodAttributes.Public | MethodAttributes.Virtual | MethodAttributes.Final | MethodAttributes.HideBySig | MethodAttributes.NewSlot,
            typeof(ValueTask),
            parameterTypes);
        ILGenerator il = method.GetILGenerator();
        MethodInfo completedGetter = typeof(ValueTask).GetProperty(nameof(ValueTask.CompletedTask))?.GetGetMethod()
            ?? throw new InvalidOperationException("Missing ValueTask.CompletedTask getter.");
        il.Emit(OpCodes.Call, completedGetter);
        il.Emit(OpCodes.Ret);
        typeBuilder.DefineMethodOverride(method, interfaceMethod);
    }

    /// <summary>
    /// Non-seekable stream wrapping a byte buffer to exercise streaming size-limit enforcement.
    /// </summary>
    /// <param name="data">Backing bytes.</param>
    private sealed class NonSeekableStream(byte[] data) : Stream
    {
        /// <summary>
        /// Current read offset.
        /// </summary>
        private int _position;

        /// <inheritdoc/>
        public override bool CanRead => true;

        /// <inheritdoc/>
        public override bool CanSeek => false;

        /// <inheritdoc/>
        public override bool CanWrite => false;

        /// <inheritdoc/>
        public override long Length => throw new NotSupportedException();

        /// <inheritdoc/>
        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        /// <inheritdoc/>
        public override void Flush()
        {
        }

        /// <inheritdoc/>
        public override int Read(byte[] buffer, int offset, int count)
        {
            int remaining = data.Length - this._position;
            if (remaining <= 0)
            {
                return 0;
            }

            int copy = Math.Min(remaining, count);
            Array.Copy(data, this._position, buffer, offset, copy);
            this._position += copy;
            return copy;
        }

        /// <inheritdoc/>
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        /// <inheritdoc/>
        public override void SetLength(long value) => throw new NotSupportedException();

        /// <inheritdoc/>
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    /// <summary>
    /// Stub <see cref="IInstanceSettingsService"/> holding mutable settings for periodic scanner tests.
    /// </summary>
    /// <param name="initial">Initial settings snapshot.</param>
    private sealed class StubInstanceSettingsService(InstanceSettings initial) : IInstanceSettingsService
    {
        /// <summary>
        /// Gets or sets the current settings returned by <see cref="GetAsync"/>.
        /// </summary>
        public InstanceSettings Current { get; set; } = initial;

        /// <inheritdoc/>
        public event EventHandler<InstanceSettingsChangedEventArgs>? SettingsChanged
        {
            add { }
            remove { }
        }

        /// <inheritdoc/>
        public ValueTask<InstanceSettings> GetAsync(CancellationToken cancellationToken = default) => ValueTask.FromResult(this.Current);

        /// <inheritdoc/>
        public ValueTask UpdateAsync(InstanceSettings settings, CancellationToken cancellationToken = default)
        {
            this.Current = settings;
            return ValueTask.CompletedTask;
        }
    }

    /// <summary>
    /// Stub <see cref="IInstanceSettingsService"/> that throws to verify periodic scanner error isolation.
    /// </summary>
    private sealed class ThrowingInstanceSettingsService : IInstanceSettingsService
    {
        /// <inheritdoc/>
        public event EventHandler<InstanceSettingsChangedEventArgs>? SettingsChanged
        {
            add { }
            remove { }
        }

        /// <inheritdoc/>
        public ValueTask<InstanceSettings> GetAsync(CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("settings boom");

        /// <inheritdoc/>
        public ValueTask UpdateAsync(InstanceSettings settings, CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("settings boom");
    }
}
