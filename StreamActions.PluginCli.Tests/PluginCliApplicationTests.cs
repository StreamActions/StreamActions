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
using StreamActions.Abstractions.Security;
using StreamActions.Core.Configuration;
using StreamActions.Core.Plugins;
using StreamActions.Core.Security;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Xunit;

namespace StreamActions.PluginCli.Tests;

/// <summary>
/// Unit and end-to-end integration tests for <see cref="PluginCliApplication"/> (<c>keygen</c>, <c>pack</c>, <c>sign</c>, <c>verify</c>, and <c>repo-index</c>).
/// </summary>
public sealed class PluginCliApplicationTests
{
    #region HelpAndVersion

    [Theory]
    [Trait("Member", "RunAsync")]
    [InlineData("--help")]
    [InlineData("-h")]
    public async Task RunAsyncWhenHelpRequestedPrintsUsageAndReturnsZero(string flag)
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using StringWriter stdout = new();
        using StringWriter stderr = new();

        int exitCode = await PluginCliApplication.RunAsync([flag], stdout, stderr, cancellationToken: ct);

        _ = exitCode.Should().Be(0);
        _ = stdout.ToString().Should().Contain("keygen").And.Contain("pack").And.Contain("sign").And.Contain("verify").And.Contain("repo-index");
        _ = stderr.ToString().Should().BeEmpty();
    }

    [Fact]
    [Trait("Member", "RunAsync")]
    public async Task RunAsyncWhenVersionRequestedPrintsVersionAndReturnsZero()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using StringWriter stdout = new();
        using StringWriter stderr = new();

        int exitCode = await PluginCliApplication.RunAsync(["--version"], stdout, stderr, cancellationToken: ct);

        _ = exitCode.Should().Be(0);
        _ = stdout.ToString().Should().Contain("streamactions-plugin");
        _ = stderr.ToString().Should().BeEmpty();
    }

    [Fact]
    [Trait("Member", "RunAsync")]
    public async Task RunAsyncWhenUnknownCommandGivenWritesErrorAndReturnsNonZero()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using StringWriter stdout = new();
        using StringWriter stderr = new();

        int exitCode = await PluginCliApplication.RunAsync(["bogus"], stdout, stderr, cancellationToken: ct);

        _ = exitCode.Should().NotBe(0);
        _ = stderr.ToString().Should().Contain("Unknown command");
    }

    #endregion HelpAndVersion

    #region Keygen

    [Fact]
    [Trait("Member", "RunAsync")]
    public async Task RunAsyncWhenKeygenDefaultOnPqcHostGeneratesMlDsa65AndEs384KeyPairs()
    {
        Assert.SkipWhen(!MLDsa.IsSupported, "Native ML-DSA (FIPS 204) is not supported on this OS runtime.");

        CancellationToken ct = TestContext.Current.CancellationToken;
        string tempDir = CreateTempDirectory();
        try
        {
            using StringWriter stdout = new();
            using StringWriter stderr = new();

            int exitCode = await PluginCliApplication.RunAsync(
                ["keygen", "--out", tempDir, "--name", "acme"],
                stdout,
                stderr,
                pqcCapabilities: new StubPqcCapabilities(mlDsaSupported: true, compositeMlDsaSupported: false),
                cancellationToken: ct);

            _ = exitCode.Should().Be(0);
            _ = stderr.ToString().Should().BeEmpty();

            string pqcKeyPath = Path.Combine(tempDir, "acme.pqc.key");
            string pqcPubPath = Path.Combine(tempDir, "acme.pqc.pub");
            string fallbackKeyPath = Path.Combine(tempDir, "acme.key");
            string fallbackPubPath = Path.Combine(tempDir, "acme.pub");

            _ = File.Exists(pqcKeyPath).Should().BeTrue();
            _ = File.Exists(pqcPubPath).Should().BeTrue();
            _ = File.Exists(fallbackKeyPath).Should().BeTrue();
            _ = File.Exists(fallbackPubPath).Should().BeTrue();

            PluginSigningKeyMetadata pqcMeta = PluginSignatureService.InspectPrivateKeyPem(await File.ReadAllTextAsync(pqcKeyPath, ct));
            PluginSigningKeyMetadata fallbackMeta = PluginSignatureService.InspectPrivateKeyPem(await File.ReadAllTextAsync(fallbackKeyPath, ct));

            _ = pqcMeta.Algorithm.Should().Be(PluginSignatureAlgorithms.MlDsa65);
            _ = fallbackMeta.Algorithm.Should().Be(PluginSignatureAlgorithms.Es384);
            _ = pqcMeta.KeyId.Should().Be(PluginSignatureService.ComputeKeyIdFromPem(await File.ReadAllTextAsync(pqcPubPath, ct)));
            _ = fallbackMeta.KeyId.Should().Be(PluginSignatureService.ComputeKeyIdFromPem(await File.ReadAllTextAsync(fallbackPubPath, ct)));

            string output = stdout.ToString();
            _ = output.Should().Contain(pqcMeta.KeyId).And.Contain(fallbackMeta.KeyId);
        }
        finally
        {
            DeleteDirectoryIfExists(tempDir);
        }
    }

    [Fact]
    [Trait("Member", "RunAsync")]
    public async Task RunAsyncWhenKeygenOnNonPqcHostWithoutStrictFlagFallsBackToEs384WithWarning()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string tempDir = CreateTempDirectory();
        try
        {
            using StringWriter stdout = new();
            using StringWriter stderr = new();

            int exitCode = await PluginCliApplication.RunAsync(
                ["keygen", "--out", tempDir, "--name", "legacy"],
                stdout,
                stderr,
                pqcCapabilities: new StubPqcCapabilities(mlDsaSupported: false, compositeMlDsaSupported: false),
                cancellationToken: ct);

            _ = exitCode.Should().Be(0);
            _ = stderr.ToString().Should().Contain("Warning").And.Contain("ES384");
            _ = File.Exists(Path.Combine(tempDir, "legacy.pqc.key")).Should().BeFalse();
            _ = File.Exists(Path.Combine(tempDir, "legacy.key")).Should().BeTrue();
            _ = File.Exists(Path.Combine(tempDir, "legacy.pub")).Should().BeTrue();

            PluginSigningKeyMetadata meta = PluginSignatureService.InspectPublicKeyPem(
                await File.ReadAllTextAsync(Path.Combine(tempDir, "legacy.pub"), ct));
            _ = meta.Algorithm.Should().Be(PluginSignatureAlgorithms.Es384);
            _ = stdout.ToString().Should().Contain(meta.KeyId);
        }
        finally
        {
            DeleteDirectoryIfExists(tempDir);
        }
    }

    [Theory]
    [Trait("Member", "RunAsync")]
    [InlineData("ML-DSA-65+fallback-ES384")]
    [InlineData(PluginSignatureAlgorithms.CompositeMlDsa65Es384)]
    [InlineData(PluginSignatureAlgorithms.MlDsa65)]
    public async Task RunAsyncWhenKeygenStrictPqcOnNonPqcHostFailsWithoutWritingFiles(string algSpec)
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string tempDir = CreateTempDirectory();
        try
        {
            using StringWriter stdout = new();
            using StringWriter stderr = new();

            int exitCode = await PluginCliApplication.RunAsync(
                ["keygen", "--alg", algSpec, "--strict-pqc", "--out", tempDir],
                stdout,
                stderr,
                pqcCapabilities: new StubPqcCapabilities(mlDsaSupported: false, compositeMlDsaSupported: false),
                cancellationToken: ct);

            _ = exitCode.Should().NotBe(0);
            _ = stderr.ToString().Should().Contain("--strict-pqc");
            _ = Directory.GetFileSystemEntries(tempDir).Should().BeEmpty();
        }
        finally
        {
            DeleteDirectoryIfExists(tempDir);
        }
    }

    [Theory]
    [Trait("Member", "RunAsync")]
    [InlineData(PluginSignatureAlgorithms.Es384)]
    [InlineData(PluginSignatureAlgorithms.Es256)]
    [InlineData(PluginSignatureAlgorithms.Ps384)]
    [InlineData(PluginSignatureAlgorithms.Ps256)]
    public async Task RunAsyncWhenKeygenClassicalAlgorithmRequestedGeneratesExpectedKeyPair(string algorithm)
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string tempDir = CreateTempDirectory();
        try
        {
            using StringWriter stdout = new();
            using StringWriter stderr = new();

            int exitCode = await PluginCliApplication.RunAsync(
                ["keygen", "--alg", algorithm, "--out", tempDir, "--name", "cls"],
                stdout,
                stderr,
                pqcCapabilities: new StubPqcCapabilities(mlDsaSupported: false, compositeMlDsaSupported: false),
                cancellationToken: ct);

            _ = exitCode.Should().Be(0);
            _ = stderr.ToString().Should().BeEmpty();

            PluginSigningKeyMetadata privMeta = PluginSignatureService.InspectPrivateKeyPem(
                await File.ReadAllTextAsync(Path.Combine(tempDir, "cls.key"), ct));
            PluginSigningKeyMetadata pubMeta = PluginSignatureService.InspectPublicKeyPem(
                await File.ReadAllTextAsync(Path.Combine(tempDir, "cls.pub"), ct));

            _ = privMeta.Algorithm.Should().Be(algorithm);
            _ = pubMeta.Algorithm.Should().Be(algorithm);
            _ = privMeta.KeyId.Should().Be(pubMeta.KeyId);
        }
        finally
        {
            DeleteDirectoryIfExists(tempDir);
        }
    }

    [Theory]
    [Trait("Member", "RunAsync")]
    [InlineData(PluginSignatureAlgorithms.MlDsa65)]
    [InlineData(PluginSignatureAlgorithms.MlDsa87)]
    public async Task RunAsyncWhenKeygenNativeMlDsaRequestedGeneratesExpectedKeyPair(string algorithm)
    {
        Assert.SkipWhen(!MLDsa.IsSupported, $"Native {algorithm} is not supported on this OS runtime.");

        CancellationToken ct = TestContext.Current.CancellationToken;
        string tempDir = CreateTempDirectory();
        try
        {
            using StringWriter stdout = new();
            using StringWriter stderr = new();

            int exitCode = await PluginCliApplication.RunAsync(
                ["keygen", "--alg", algorithm, "--strict-pqc", "--out", tempDir, "--name", "pqc"],
                stdout,
                stderr,
                cancellationToken: ct);

            _ = exitCode.Should().Be(0);
            _ = stderr.ToString().Should().BeEmpty();

            PluginSigningKeyMetadata privMeta = PluginSignatureService.InspectPrivateKeyPem(
                await File.ReadAllTextAsync(Path.Combine(tempDir, "pqc.pqc.key"), ct));
            _ = privMeta.Algorithm.Should().Be(algorithm);
        }
        finally
        {
            DeleteDirectoryIfExists(tempDir);
        }
    }

    [Theory]
    [Trait("Member", "RunAsync")]
    [InlineData(PluginSignatureAlgorithms.CompositeMlDsa65Es384)]
    [InlineData(PluginSignatureAlgorithms.CompositeMlDsa87Es384)]
    public async Task RunAsyncWhenKeygenNativeCompositeMlDsaRequestedGeneratesExpectedKeyPair(string algorithm)
    {
#pragma warning disable SYSLIB5006
        CompositeMLDsaAlgorithm compositeAlg = algorithm == PluginSignatureAlgorithms.CompositeMlDsa65Es384
            ? CompositeMLDsaAlgorithm.MLDsa65WithECDsaP384
            : CompositeMLDsaAlgorithm.MLDsa87WithECDsaP384;
        bool supported = CompositeMLDsa.IsSupported && CompositeMLDsa.IsAlgorithmSupported(compositeAlg);
#pragma warning restore SYSLIB5006
        Assert.SkipWhen(!supported, $"Native {algorithm} is not supported on this OS runtime.");

        CancellationToken ct = TestContext.Current.CancellationToken;
        string tempDir = CreateTempDirectory();
        try
        {
            using StringWriter stdout = new();
            using StringWriter stderr = new();

            int exitCode = await PluginCliApplication.RunAsync(
                ["keygen", "--alg", algorithm, "--strict-pqc", "--out", tempDir, "--name", "comp"],
                stdout,
                stderr,
                cancellationToken: ct);

            _ = exitCode.Should().Be(0);
            _ = stderr.ToString().Should().BeEmpty();

            PluginSigningKeyMetadata privMeta = PluginSignatureService.InspectPrivateKeyPem(
                await File.ReadAllTextAsync(Path.Combine(tempDir, "comp.pqc.key"), ct));
            _ = privMeta.Algorithm.Should().Be(algorithm);
        }
        finally
        {
            DeleteDirectoryIfExists(tempDir);
        }
    }

    #endregion Keygen

    #region Pack

    [Fact]
    [Trait("Member", "RunAsync")]
    public async Task RunAsyncWhenPackCalledTwiceProducesByteIdenticalDeterministicArchive()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string tempDir = CreateTempDirectory();
        try
        {
            string stageDir = Path.Combine(tempDir, "stage");
            await CreatePluginStagingDirectoryAsync(stageDir, "com.example.det", "1.2.3", "1.0.0", includeAssets: true, ct);

            string out1 = Path.Combine(tempDir, "out1", "plugin.saplugin");
            string out2 = Path.Combine(tempDir, "out2", "plugin.saplugin");

            using StringWriter stdout1 = new();
            using StringWriter stderr1 = new();
            int exit1 = await PluginCliApplication.RunAsync(["pack", "--input", stageDir, "--output", out1], stdout1, stderr1, cancellationToken: ct);

            await Task.Delay(25, ct);

            using StringWriter stdout2 = new();
            using StringWriter stderr2 = new();
            int exit2 = await PluginCliApplication.RunAsync(["pack", "--input", stageDir, "--output", out2], stdout2, stderr2, cancellationToken: ct);

            _ = exit1.Should().Be(0);
            _ = exit2.Should().Be(0);
            _ = stderr1.ToString().Should().BeEmpty();
            _ = stderr2.ToString().Should().BeEmpty();

            byte[] bytes1 = await File.ReadAllBytesAsync(out1, ct);
            byte[] bytes2 = await File.ReadAllBytesAsync(out2, ct);
            _ = bytes1.Should().Equal(bytes2);

            string expectedHash = Convert.ToHexStringLower(SHA256.HashData(bytes1));
            _ = stdout1.ToString().Should().Contain(expectedHash);

            using ZipArchive archive = await ZipFile.OpenReadAsync(out1, ct);
            List<string> entryNames = [.. archive.Entries.Select(static e => e.FullName)];
            _ = entryNames.Should().Equal(
                "bin/Example.Plugin.dll",
                "locales/en-US.json",
                "plugin.json",
                "wwwroot/style.css");

            foreach (ZipArchiveEntry entry in archive.Entries)
            {
                _ = entry.LastWriteTime.DateTime.Should().Be(new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Unspecified));
            }
        }
        finally
        {
            DeleteDirectoryIfExists(tempDir);
        }
    }

    [Theory]
    [Trait("Member", "RunAsync")]
    [InlineData("StreamActions.Abstractions.dll")]
    [InlineData("StreamActions.Web.Abstractions.dll")]
    [InlineData("StreamActions.Common.dll")]
    [InlineData("Microsoft.Extensions.Logging.Abstractions.dll")]
    [InlineData("Microsoft.AspNetCore.Components.dll")]
    [InlineData("System.Text.Json.dll")]
    public async Task RunAsyncWhenPackEncountersBlockedHostAssemblyRejectsWithExactDiagnostic(string blockedDll)
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string tempDir = CreateTempDirectory();
        try
        {
            string stageDir = Path.Combine(tempDir, "stage");
            await CreatePluginStagingDirectoryAsync(stageDir, "com.example.blocked", "1.0.0", "1.0.0", includeAssets: false, ct);
            await File.WriteAllBytesAsync(Path.Combine(stageDir, "bin", blockedDll), [0x4D, 0x5A], ct);

            string outPath = Path.Combine(tempDir, "blocked.saplugin");
            using StringWriter stdout = new();
            using StringWriter stderr = new();

            int exitCode = await PluginCliApplication.RunAsync(
                ["pack", "--input", stageDir, "--output", outPath],
                stdout,
                stderr,
                cancellationToken: ct);

            _ = exitCode.Should().NotBe(0);
            _ = stderr.ToString().Should().Contain(blockedDll);
            _ = File.Exists(outPath).Should().BeFalse();
        }
        finally
        {
            DeleteDirectoryIfExists(tempDir);
        }
    }

    #endregion Pack

    #region SignAndVerify

    [Fact]
    [Trait("Member", "RunAsync")]
    public async Task RunAsyncEndToEndKeygenPackSignVerifyWithDualPqcAndFallbackKeysSucceedsAndRejectsTampering()
    {
        Assert.SkipWhen(!MLDsa.IsSupported, "Native ML-DSA (FIPS 204) is not supported on this OS runtime.");

        CancellationToken ct = TestContext.Current.CancellationToken;
        string tempDir = CreateTempDirectory();
        try
        {
            string keysDir = Path.Combine(tempDir, "keys");
            string stageDir = Path.Combine(tempDir, "stage");
            string packagePath = Path.Combine(tempDir, "com.example.dual-1.0.0.saplugin");
            string sigPath = $"{packagePath}.sig";

            await CreatePluginStagingDirectoryAsync(stageDir, "com.example.dual", "1.0.0", "1.0.0", includeAssets: true, ct);

            using StringWriter stdout = new();
            using StringWriter stderr = new();
            FakeTimeProvider fakeTime = new(new DateTimeOffset(2026, 6, 1, 12, 0, 0, TimeSpan.Zero));

            int keygenExit = await PluginCliApplication.RunAsync(
                ["keygen", "--out", keysDir, "--name", "pub"],
                stdout,
                stderr,
                cancellationToken: ct);
            _ = keygenExit.Should().Be(0);

            int packExit = await PluginCliApplication.RunAsync(
                ["pack", "--input", stageDir, "--output", packagePath],
                stdout,
                stderr,
                cancellationToken: ct);
            _ = packExit.Should().Be(0);

            int signExit = await PluginCliApplication.RunAsync(
                ["sign", "--package", packagePath, "--key-dir", keysDir, "--name", "pub", "--strict-pqc"],
                stdout,
                stderr,
                timeProvider: fakeTime,
                cancellationToken: ct);
            _ = signExit.Should().Be(0);
            _ = File.Exists(sigPath).Should().BeTrue();

            PluginSignatureEnvelope? envelope = JsonSerializer.Deserialize<PluginSignatureEnvelope>(
                await File.ReadAllBytesAsync(sigPath, ct),
                PluginStagingLayout.JsonOptions);
            _ = envelope.Should().NotBeNull();
            _ = envelope!.SchemaVersion.Should().Be(2);
            _ = envelope.Signatures.Should().HaveCount(2);
            _ = envelope.Signatures[0].Algorithm.Should().Be(PluginSignatureAlgorithms.MlDsa65);
            _ = envelope.Signatures[1].Algorithm.Should().Be(PluginSignatureAlgorithms.Es384);

            // Verify using PQC-capable host and RequirePqc policy
            using StringWriter verifyStdout = new();
            using StringWriter verifyStderr = new();
            int verifyExit = await PluginCliApplication.RunAsync(
                [
                    "verify",
                    "--package", packagePath,
                    "--trusted-key", Path.Combine(keysDir, "pub.pqc.pub"),
                    "--trusted-key", Path.Combine(keysDir, "pub.pub"),
                    "--policy", "RequirePqc",
                ],
                verifyStdout,
                verifyStderr,
                cancellationToken: ct);

            _ = verifyExit.Should().Be(0);
            _ = verifyStderr.ToString().Should().BeEmpty();
            _ = verifyStdout.ToString().Should().Contain("Verification PASSED").And.Contain(PluginSignatureAlgorithms.MlDsa65);

            // Verify on simulated non-PQC host under PreferPqcWithFallback -> controlled ES384 fallback with warning
            using StringWriter fallbackStdout = new();
            using StringWriter fallbackStderr = new();
            int fallbackExit = await PluginCliApplication.RunAsync(
                [
                    "verify",
                    "--package", packagePath,
                    "--trusted-keys-dir", keysDir,
                    "--policy", "PreferPqcWithFallback",
                ],
                fallbackStdout,
                fallbackStderr,
                pqcCapabilities: new StubPqcCapabilities(mlDsaSupported: false, compositeMlDsaSupported: false),
                cancellationToken: ct);

            _ = fallbackExit.Should().Be(0);
            _ = fallbackStdout.ToString().Should().Contain(PluginSignatureAlgorithms.Es384).And.Contain("classical fallback");

            // Tampered signature envelope rejected
            PluginSignatureEnvelope tamperedSig = envelope with { Version = "9.9.9" };
            string tamperedSigPath = Path.Combine(tempDir, "tampered.sig");
            await File.WriteAllBytesAsync(tamperedSigPath, JsonSerializer.SerializeToUtf8Bytes(tamperedSig, PluginStagingLayout.JsonOptions), ct);

            using StringWriter tamperedSigOut = new();
            using StringWriter tamperedSigErr = new();
            int tamperedSigExit = await PluginCliApplication.RunAsync(
                ["verify", "--package", packagePath, "--signature", tamperedSigPath, "--trusted-keys-dir", keysDir],
                tamperedSigOut,
                tamperedSigErr,
                cancellationToken: ct);
            _ = tamperedSigExit.Should().NotBe(0);

            // Tampered archive rejected
            byte[] pkgBytes = await File.ReadAllBytesAsync(packagePath, ct);
            pkgBytes[^1] ^= 0xFF;
            string tamperedPkgPath = Path.Combine(tempDir, "tampered.saplugin");
            await File.WriteAllBytesAsync(tamperedPkgPath, pkgBytes, ct);

            using StringWriter tamperedPkgOut = new();
            using StringWriter tamperedPkgErr = new();
            int tamperedPkgExit = await PluginCliApplication.RunAsync(
                ["verify", "--package", tamperedPkgPath, "--signature", sigPath, "--trusted-keys-dir", keysDir],
                tamperedPkgOut,
                tamperedPkgErr,
                cancellationToken: ct);
            _ = tamperedPkgExit.Should().NotBe(0);
        }
        finally
        {
            DeleteDirectoryIfExists(tempDir);
        }
    }

    [Fact]
    [Trait("Member", "RunAsync")]
    public async Task RunAsyncWhenVerifyEncountersForgedPqcAndValidClassicalOnPqcHostEnforcesAntiDowngradeFailure()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string tempDir = CreateTempDirectory();
        try
        {
            string keysDir = Path.Combine(tempDir, "keys");
            string stageDir = Path.Combine(tempDir, "stage");
            string packagePath = Path.Combine(tempDir, "com.example.downgrade-1.0.0.saplugin");
            string sigPath = $"{packagePath}.sig";

            await CreatePluginStagingDirectoryAsync(stageDir, "com.example.downgrade", "1.0.0", "1.0.0", includeAssets: false, ct);

            using StringWriter stdout = new();
            using StringWriter stderr = new();

            _ = (await PluginCliApplication.RunAsync(
                ["keygen", "--alg", PluginSignatureAlgorithms.Es384, "--out", keysDir, "--name", "cls"],
                stdout,
                stderr,
                pqcCapabilities: new StubPqcCapabilities(mlDsaSupported: false, compositeMlDsaSupported: false),
                cancellationToken: ct)).Should().Be(0);

            _ = (await PluginCliApplication.RunAsync(
                ["pack", "--input", stageDir, "--output", packagePath],
                stdout,
                stderr,
                cancellationToken: ct)).Should().Be(0);

            _ = (await PluginCliApplication.RunAsync(
                ["sign", "--package", packagePath, "--key-dir", keysDir, "--name", "cls"],
                stdout,
                stderr,
                pqcCapabilities: new StubPqcCapabilities(mlDsaSupported: false, compositeMlDsaSupported: false),
                cancellationToken: ct)).Should().Be(0);

            PluginSignatureEnvelope classicalEnvelope = JsonSerializer.Deserialize<PluginSignatureEnvelope>(
                await File.ReadAllBytesAsync(sigPath, ct),
                PluginStagingLayout.JsonOptions)!;

            // Inject a forged ML-DSA-65 entry alongside the valid ES384 entry
            string forgedKeyId = Convert.ToHexStringLower(SHA256.HashData("untrusted-pqc-key"u8));
            PluginSignatureEnvelope hybridDowngradeEnvelope = classicalEnvelope with
            {
                Signatures =
                [
                    new PluginSignatureEntry(forgedKeyId, PluginSignatureAlgorithms.MlDsa65, Convert.ToBase64String("forged"u8)),
                    .. classicalEnvelope.Signatures,
                ],
            };
            await File.WriteAllBytesAsync(sigPath, JsonSerializer.SerializeToUtf8Bytes(hybridDowngradeEnvelope, PluginStagingLayout.JsonOptions), ct);

            // On a PQC-capable host, anti-downgrade MUST fail closed and never fall back to ES384
            using StringWriter verifyOut = new();
            using StringWriter verifyErr = new();
            int verifyExit = await PluginCliApplication.RunAsync(
                ["verify", "--package", packagePath, "--trusted-key", Path.Combine(keysDir, "cls.pub"), "--policy", "PreferPqcWithFallback"],
                verifyOut,
                verifyErr,
                pqcCapabilities: new StubPqcCapabilities(mlDsaSupported: true, compositeMlDsaSupported: true),
                cancellationToken: ct);

            _ = verifyExit.Should().NotBe(0);
            _ = verifyErr.ToString().Should().Contain("downgrade");

            // RequirePqc on classical-only envelope MUST fail
            await File.WriteAllBytesAsync(sigPath, JsonSerializer.SerializeToUtf8Bytes(classicalEnvelope, PluginStagingLayout.JsonOptions), ct);
            using StringWriter reqPqcOut = new();
            using StringWriter reqPqcErr = new();
            int reqPqcExit = await PluginCliApplication.RunAsync(
                ["verify", "--package", packagePath, "--trusted-key", Path.Combine(keysDir, "cls.pub"), "--policy", "RequirePqc"],
                reqPqcOut,
                reqPqcErr,
                pqcCapabilities: new StubPqcCapabilities(mlDsaSupported: true, compositeMlDsaSupported: true),
                cancellationToken: ct);

            _ = reqPqcExit.Should().NotBe(0);
            _ = reqPqcErr.ToString().Should().Contain("RequirePqc");
        }
        finally
        {
            DeleteDirectoryIfExists(tempDir);
        }
    }

    [Fact]
    [Trait("Member", "RunAsync")]
    public async Task RunAsyncWhenVerifyEncountersIncompatiblePluginApiVersionRejectsWithApiDiagnostic()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string tempDir = CreateTempDirectory();
        try
        {
            string keysDir = Path.Combine(tempDir, "keys");
            string stageDir = Path.Combine(tempDir, "stage");
            string packagePath = Path.Combine(tempDir, "com.example.v2-1.0.0.saplugin");

            await CreatePluginStagingDirectoryAsync(stageDir, "com.example.v2", "1.0.0", "2.0.0", includeAssets: false, ct);

            using StringWriter stdout = new();
            using StringWriter stderr = new();

            _ = (await PluginCliApplication.RunAsync(
                ["keygen", "--alg", PluginSignatureAlgorithms.Es256, "--out", keysDir, "--name", "dev"],
                stdout,
                stderr,
                cancellationToken: ct)).Should().Be(0);

            _ = (await PluginCliApplication.RunAsync(
                ["pack", "--input", stageDir, "--output", packagePath],
                stdout,
                stderr,
                cancellationToken: ct)).Should().Be(0);

            _ = (await PluginCliApplication.RunAsync(
                ["sign", "--package", packagePath, "--key-dir", keysDir, "--name", "dev"],
                stdout,
                stderr,
                cancellationToken: ct)).Should().Be(0);

            using StringWriter verifyOut = new();
            using StringWriter verifyErr = new();
            int verifyExit = await PluginCliApplication.RunAsync(
                [
                    "verify",
                    "--package", packagePath,
                    "--trusted-key", Path.Combine(keysDir, "dev.pub"),
                    "--host-api-version", "1.0.0",
                ],
                verifyOut,
                verifyErr,
                cancellationToken: ct);

            _ = verifyExit.Should().NotBe(0);
            _ = verifyErr.ToString().Should().Contain("pluginApiVersion").And.Contain("2.0.0");
        }
        finally
        {
            DeleteDirectoryIfExists(tempDir);
        }
    }

    [Fact]
    [Trait("Member", "RunAsync")]
    public async Task RunAsyncWhenVerifyUsesTrustedKeyMirrorJsonVerifiesSignedPackage()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string tempDir = CreateTempDirectory();
        try
        {
            string keysDir = Path.Combine(tempDir, "keys");
            string stageDir = Path.Combine(tempDir, "stage");
            string packagePath = Path.Combine(tempDir, "com.example.mirror-1.0.0.saplugin");
            string mirrorPath = Path.Combine(tempDir, "plugin-trusted-keys.json");

            await CreatePluginStagingDirectoryAsync(stageDir, "com.example.mirror", "1.0.0", "1.0.0", includeAssets: false, ct);

            using StringWriter stdout = new();
            using StringWriter stderr = new();

            _ = (await PluginCliApplication.RunAsync(
                ["keygen", "--alg", PluginSignatureAlgorithms.Ps384, "--out", keysDir, "--name", "pub"],
                stdout,
                stderr,
                cancellationToken: ct)).Should().Be(0);

            _ = (await PluginCliApplication.RunAsync(
                ["pack", "--input", stageDir, "--output", packagePath],
                stdout,
                stderr,
                cancellationToken: ct)).Should().Be(0);

            _ = (await PluginCliApplication.RunAsync(
                ["sign", "--package", packagePath, "--key-dir", keysDir, "--name", "pub"],
                stdout,
                stderr,
                cancellationToken: ct)).Should().Be(0);

            PluginSigningKeyMetadata pubMeta = PluginSignatureService.InspectPublicKeyPem(
                await File.ReadAllTextAsync(Path.Combine(keysDir, "pub.pub"), ct));
            TrustedKeyMirrorDocument mirrorDoc = new(
                PluginTrustedKeyMirror.CurrentSchemaVersion,
                DateTimeOffset.UtcNow,
                [new PluginTrustedKey(pubMeta.KeyId, "mirror-pub", pubMeta.Algorithm, pubMeta.PublicKeyPem)]);
            await File.WriteAllBytesAsync(mirrorPath, JsonSerializer.SerializeToUtf8Bytes(mirrorDoc, PluginStagingLayout.JsonOptions), ct);

            using StringWriter verifyOut = new();
            using StringWriter verifyErr = new();
            int verifyExit = await PluginCliApplication.RunAsync(
                ["verify", "--package", packagePath, "--trusted-keys-json", mirrorPath],
                verifyOut,
                verifyErr,
                cancellationToken: ct);

            _ = verifyExit.Should().Be(0);
            _ = verifyOut.ToString().Should().Contain(pubMeta.KeyId).And.Contain(PluginSignatureAlgorithms.Ps384);
        }
        finally
        {
            DeleteDirectoryIfExists(tempDir);
        }
    }

    #endregion SignAndVerify

    #region RepoIndex

    [Fact]
    [Trait("Member", "RunAsync")]
    public async Task RunAsyncWhenRepoIndexExecutedProducesSignedIndexConsumableByPluginRepositoryManager()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string tempDir = CreateTempDirectory();
        try
        {
            string keysDir = Path.Combine(tempDir, "keys");
            string releasesDir = Path.Combine(tempDir, "releases");
            string stageV1 = Path.Combine(tempDir, "stage-v1");
            _ = Directory.CreateDirectory(releasesDir);

            await CreatePluginStagingDirectoryAsync(stageV1, "com.example.repo", "1.1.0", "1.0.0", includeAssets: false, ct);
            string packagePath = Path.Combine(releasesDir, "com.example.repo-1.1.0.saplugin");
            string packageSigPath = $"{packagePath}.sig";

            FakeTimeProvider fakeTime = new(new DateTimeOffset(2026, 7, 15, 8, 30, 0, TimeSpan.Zero));
            StubPqcCapabilities nonPqc = new(mlDsaSupported: false, compositeMlDsaSupported: false);

            using StringWriter stdout = new();
            using StringWriter stderr = new();

            _ = (await PluginCliApplication.RunAsync(
                ["keygen", "--alg", PluginSignatureAlgorithms.Es384, "--out", keysDir, "--name", "repo"],
                stdout,
                stderr,
                pqcCapabilities: nonPqc,
                cancellationToken: ct)).Should().Be(0);

            _ = (await PluginCliApplication.RunAsync(
                ["pack", "--input", stageV1, "--output", packagePath],
                stdout,
                stderr,
                cancellationToken: ct)).Should().Be(0);

            _ = (await PluginCliApplication.RunAsync(
                ["sign", "--package", packagePath, "--key-dir", keysDir, "--name", "repo", "--catalog-url", "https://repo.example.com/index.json"],
                stdout,
                stderr,
                pqcCapabilities: nonPqc,
                timeProvider: fakeTime,
                cancellationToken: ct)).Should().Be(0);

            _ = (await PluginCliApplication.RunAsync(
                [
                    "repo-index",
                    "--dir", releasesDir,
                    "--base-url", "https://repo.example.com",
                    "--repo-id", "community",
                    "--repo-name", "Community Feed",
                    "--key-dir", keysDir,
                    "--name", "repo",
                ],
                stdout,
                stderr,
                pqcCapabilities: nonPqc,
                timeProvider: fakeTime,
                cancellationToken: ct)).Should().Be(0);

            string indexPath = Path.Combine(releasesDir, "index.json");
            string indexSigPath = Path.Combine(releasesDir, "index.json.sig");
            _ = File.Exists(indexPath).Should().BeTrue();
            _ = File.Exists(indexSigPath).Should().BeTrue();

            byte[] indexBytes = await File.ReadAllBytesAsync(indexPath, ct);
            byte[] indexSigBytes = await File.ReadAllBytesAsync(indexSigPath, ct);
            byte[] pkgBytes = await File.ReadAllBytesAsync(packagePath, ct);
            byte[] pkgSigBytes = await File.ReadAllBytesAsync(packageSigPath, ct);

            PluginSigningKeyMetadata pubMeta = PluginSignatureService.InspectPublicKeyPem(
                await File.ReadAllTextAsync(Path.Combine(keysDir, "repo.pub"), ct));
            PluginTrustedKey trustedKey = new(pubMeta.KeyId, "community-pub", pubMeta.Algorithm, pubMeta.PublicKeyPem);

            PluginSignatureService sigService = new(nonPqc);
            PluginSignatureEnvelope indexEnvelope = JsonSerializer.Deserialize<PluginSignatureEnvelope>(indexSigBytes, PluginStagingLayout.JsonOptions)!;
            string indexSha256 = Convert.ToHexStringLower(SHA256.HashData(indexBytes));
            PluginSignatureVerificationResult sigCheck = sigService.VerifyEnvelope(
                indexSha256,
                indexEnvelope,
                [trustedKey],
                PluginSignaturePolicy.PreferPqcWithFallback);
            _ = sigCheck.IsValid.Should().BeTrue();

            EphemeralKestrelServer server = await EphemeralKestrelServer.StartAsync(app =>
            {
                _ = app.MapGet("/index.json", () => Results.Bytes(indexBytes, "application/json"));
                _ = app.MapGet("/index.json.sig", () => Results.Bytes(indexSigBytes, "application/json"));
                _ = app.MapGet("/com.example.repo-1.1.0.saplugin", () => Results.Bytes(pkgBytes, "application/octet-stream"));
                _ = app.MapGet("/com.example.repo-1.1.0.saplugin.sig", () => Results.Bytes(pkgSigBytes, "application/json"));
            }, ct);

            await using (server)
            {
                using KestrelBackedSafeExternalHttpClient httpClient = new(server.Port);

                string hostRoot = Path.Combine(tempDir, "host");
                IOptions<BootstrapOptions> bootstrap = Options.Create(new BootstrapOptions
                {
                    Paths = new PathBootstrapOptions
                    {
                        ConfigDir = Path.Combine(hostRoot, "config"),
                        PluginsDir = Path.Combine(hostRoot, "plugins"),
                    },
                    Security = new SecurityBootstrapOptions
                    {
                        PluginSignaturePolicy = PluginSignaturePolicy.PreferPqcWithFallback,
                    },
                });

                InMemoryPluginRepositoryStore store = new();
                using PluginTrustedKeyMirror mirror = new(bootstrap, fakeTime);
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
                    timeProvider: fakeTime);

                await manager.AddOrUpdateTrustedKeyAsync(trustedKey, ct);
                await manager.AddOrUpdateRepositoryAsync(
                    new PluginRepositorySource("community", "Community Feed", "https://repo.example.com/index.json"),
                    ct);

                IReadOnlyList<PluginRepositoryIndex> catalog = await manager.FetchCatalogAsync(ct);
                _ = catalog.Should().ContainSingle();
                _ = catalog[0].RepositoryId.Should().Be("community");
                _ = catalog[0].Packages.Should().ContainSingle();
                _ = catalog[0].Packages[0].Id.Should().Be("com.example.repo");

                PluginArchiveVerificationResult installResult = await manager.StageInstallFromRepositoryAsync(
                    "community",
                    "com.example.repo",
                    version: null,
                    cancellationToken: ct);
                _ = installResult.IsValid.Should().BeTrue();
                _ = installResult.Manifest!.Version.Should().Be("1.1.0");
            }
        }
        finally
        {
            DeleteDirectoryIfExists(tempDir);
        }
    }

    #endregion RepoIndex

    /// <summary>
    /// Creates a minimal valid plugin staging directory on disk for <c>pack</c> tests.
    /// </summary>
    private static async Task CreatePluginStagingDirectoryAsync(
        string stageDir,
        string pluginId,
        string version,
        string pluginApiVersion,
        bool includeAssets,
        CancellationToken cancellationToken)
    {
        string binDir = Path.Combine(stageDir, "bin");
        _ = Directory.CreateDirectory(binDir);

        PluginPackageManifest manifest = new(
            Id: pluginId,
            Name: "Example Plugin",
            Version: version,
            PluginApiVersion: pluginApiVersion,
            EntryAssembly: "bin/Example.Plugin.dll",
            StartupType: "Example.Plugin.Startup",
            Description: "Sample packaged plugin",
            Author: "StreamActions Team",
            License: "AGPL-3.0-or-later");

        byte[] manifestBytes = JsonSerializer.SerializeToUtf8Bytes(manifest, PluginStagingLayout.JsonOptions);
        await File.WriteAllBytesAsync(Path.Combine(stageDir, "plugin.json"), manifestBytes, cancellationToken).ConfigureAwait(false);
        await File.WriteAllBytesAsync(Path.Combine(binDir, "Example.Plugin.dll"), [0x4D, 0x5A, 0x90, 0x00], cancellationToken).ConfigureAwait(false);

        if (includeAssets)
        {
            string wwwrootDir = Path.Combine(stageDir, "wwwroot");
            string localesDir = Path.Combine(stageDir, "locales");
            _ = Directory.CreateDirectory(wwwrootDir);
            _ = Directory.CreateDirectory(localesDir);

            await File.WriteAllTextAsync(Path.Combine(wwwrootDir, "style.css"), "body { color: #fff; }\n", Encoding.UTF8, cancellationToken).ConfigureAwait(false);
            await File.WriteAllTextAsync(Path.Combine(localesDir, "en-US.json"), "{ \"title\": \"Example\" }\n", Encoding.UTF8, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Creates an isolated temporary test directory.
    /// </summary>
    private static string CreateTempDirectory()
    {
        string path = Path.Combine(Path.GetTempPath(), $"sa-plugincli-test-{Guid.NewGuid():N}");
        _ = Directory.CreateDirectory(path);
        return path;
    }

    /// <summary>
    /// Deletes a temporary test directory if it exists.
    /// </summary>
    private static void DeleteDirectoryIfExists(string path)
    {
        if (Directory.Exists(path))
        {
            Directory.Delete(path, recursive: true);
        }
    }

    /// <summary>
    /// Deterministic <see cref="IPqcRuntimeCapabilities"/> stub for simulating PQC-capable and non-PQC hosts.
    /// </summary>
    private sealed class StubPqcCapabilities(bool mlDsaSupported, bool compositeMlDsaSupported) : IPqcRuntimeCapabilities
    {
        /// <inheritdoc/>
        public bool MlKemSupported => false;

        /// <inheritdoc/>
        public bool MlDsaSupported => mlDsaSupported;

        /// <inheritdoc/>
        public bool CompositeMlDsaSupported => compositeMlDsaSupported;

        /// <inheritdoc/>
        public bool SlhDsaSupported => false;
    }

    /// <summary>
    /// Minimal ephemeral Kestrel HTTP server used to test <see cref="PluginRepositoryManager"/> consuming CLI output.
    /// </summary>
    private sealed class EphemeralKestrelServer : IAsyncDisposable
    {
        private readonly WebApplication _app;

        private EphemeralKestrelServer(WebApplication app, int port)
        {
            this._app = app;
            this.Port = port;
        }

        /// <summary>
        /// Gets the bound ephemeral localhost port.
        /// </summary>
        public int Port { get; }

        /// <summary>
        /// Starts a minimal Kestrel HTTP server on <c>127.0.0.1:0</c>.
        /// </summary>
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

        /// <inheritdoc/>
        public async ValueTask DisposeAsync()
        {
            await this._app.StopAsync().ConfigureAwait(false);
            await this._app.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>
    /// <see cref="ISafeExternalHttpClient"/> implementation forwarding <c>https://repo.example.com</c> requests to the ephemeral Kestrel server.
    /// </summary>
    private sealed class KestrelBackedSafeExternalHttpClient(int port) : ISafeExternalHttpClient, IDisposable
    {
        private readonly HttpClient _httpClient = new();
        private readonly int _port = port;

        /// <inheritdoc/>
        public async ValueTask<SafeExternalHttpResponse> SendAsync(
            SafeExternalHttpRequest request,
            CancellationToken cancellationToken = default)
        {
            SafeExternalHttpBytesResponse bytesResponse = await this.SendBytesAsync(request, 1024 * 1024, cancellationToken).ConfigureAwait(false);
            return new SafeExternalHttpResponse(
                bytesResponse.StatusCode,
                Encoding.UTF8.GetString(bytesResponse.Content),
                bytesResponse.Headers,
                new Uri(request.Url, UriKind.Absolute));
        }

        /// <inheritdoc/>
        public async ValueTask<SafeExternalHttpBytesResponse> SendBytesAsync(
            SafeExternalHttpRequest request,
            long maxResponseBytes,
            CancellationToken cancellationToken = default)
        {
            Uri requestedUri = new(request.Url, UriKind.Absolute);
            Uri localUri = new($"http://127.0.0.1:{this._port}{requestedUri.PathAndQuery}", UriKind.Absolute);

            using HttpResponseMessage response = await this._httpClient.GetAsync(localUri, cancellationToken).ConfigureAwait(false);
            byte[] content = await response.Content.ReadAsByteArrayAsync(cancellationToken).ConfigureAwait(false);
            Dictionary<string, IReadOnlyList<string>> headers = new(StringComparer.OrdinalIgnoreCase);
            return new SafeExternalHttpBytesResponse(
                (int)response.StatusCode,
                content,
                IsNotModified: false,
                ETag: null,
                ContentType: response.Content.Headers.ContentType?.MediaType,
                Headers: headers);
        }

        /// <inheritdoc/>
        public void Dispose() => this._httpClient.Dispose();
    }
}
