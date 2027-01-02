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
using Microsoft.Extensions.Time.Testing;
using StreamActions.Core.Plugins;
using StreamActions.Core.Security;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Xunit;

namespace StreamActions.PluginCli.Tests;

/// <summary>
/// Collection definition disabling parallelization for tests that redirect process standard streams.
/// </summary>
[CollectionDefinition("ConsoleRedirect", DisableParallelization = true)]
public sealed class ConsoleRedirectDefinition
{
}

/// <summary>
/// Tests for <see cref="Program.Main"/> with redirected standard I/O streams.
/// </summary>
[Collection("ConsoleRedirect")]
public sealed class ProgramTests
{
    #region Main

    [Theory]
    [Trait("Member", "Main")]
    [InlineData("--version", 0, "streamactions-plugin")]
    [InlineData("--help", 0, "Usage:")]
    [InlineData("unknown-cmd", 1, "Unknown command")]
    public async Task MainWhenInvokedWithStandardFlagsReturnsExpectedExitCode(string arg, int expectedExitCode, string expectedFragment)
    {
        TextWriter originalOut = Console.Out;
        TextWriter originalErr = Console.Error;
        using StringWriter capturedOut = new();
        using StringWriter capturedErr = new();
        Console.SetOut(capturedOut);
        Console.SetError(capturedErr);
        try
        {
            int exitCode = await Program.Main([arg]);

            _ = exitCode.Should().Be(expectedExitCode);
            string combined = capturedOut.ToString() + capturedErr.ToString();
            _ = combined.Should().Contain(expectedFragment);
        }
        finally
        {
            Console.SetOut(originalOut);
            Console.SetError(originalErr);
        }
    }

    #endregion Main
}

/// <summary>
/// Comprehensive offline unit tests for option parsing, validation, error paths, and edge cases across all
/// <see cref="PluginCliApplication"/> commands.
/// </summary>
public sealed class PluginCliCommandTests
{
    #region PluginCliApplication

    [Fact]
    [Trait("Member", "RunAsync")]
    public async Task RunAsyncWhenArgumentsAreNullThrowsArgumentNullException()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using StringWriter stdout = new();
        using StringWriter stderr = new();

        Func<Task> nullArgs = async () => _ = await PluginCliApplication.RunAsync(null!, stdout, stderr, cancellationToken: ct).ConfigureAwait(false);
        Func<Task> nullOut = async () => _ = await PluginCliApplication.RunAsync([], null!, stderr, cancellationToken: ct).ConfigureAwait(false);
        Func<Task> nullErr = async () => _ = await PluginCliApplication.RunAsync([], stdout, null!, cancellationToken: ct).ConfigureAwait(false);

        _ = (await nullArgs.Should().ThrowAsync<ArgumentNullException>()).WithParameterName("args");
        _ = (await nullOut.Should().ThrowAsync<ArgumentNullException>()).WithParameterName("stdout");
        _ = (await nullErr.Should().ThrowAsync<ArgumentNullException>()).WithParameterName("stderr");
    }

    [Fact]
    [Trait("Member", "RunAsync")]
    public async Task RunAsyncWhenCanceledThrowsOperationCanceledException()
    {
        using CancellationTokenSource cts = new();
        await cts.CancelAsync();
        using StringWriter stdout = new();
        using StringWriter stderr = new();

        Func<Task> act = async () => _ = await PluginCliApplication.RunAsync(["--version"], stdout, stderr, cancellationToken: cts.Token).ConfigureAwait(false);

        _ = await act.Should().ThrowAsync<OperationCanceledException>();
    }

    [Fact]
    [Trait("Member", "RunAsync")]
    public async Task RunAsyncWhenArgsEmptyWritesUsageToStderrAndReturnsOne()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using StringWriter stdout = new();
        using StringWriter stderr = new();

        int exitCode = await PluginCliApplication.RunAsync([], stdout, stderr, cancellationToken: ct);

        _ = exitCode.Should().Be(1);
        _ = stdout.ToString().Should().BeEmpty();
        _ = stderr.ToString().Should().Contain("Usage:");
    }

    [Fact]
    [Trait("Member", "RunAsync")]
    public async Task RunAsyncWhenShortVersionFlagGivenWritesVersionAndReturnsZero()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using StringWriter stdout = new();
        using StringWriter stderr = new();

        int exitCode = await PluginCliApplication.RunAsync(["-v"], stdout, stderr, cancellationToken: ct);

        _ = exitCode.Should().Be(0);
        _ = stdout.ToString().Should().Contain("streamactions-plugin");
        _ = stderr.ToString().Should().BeEmpty();
    }

    [Theory]
    [Trait("Member", "SplitOptionToken")]
    [InlineData("--strict-pqc", "--strict-pqc", null)]
    [InlineData("--alg=ES256", "--alg", "ES256")]
    [InlineData("--output=a=b", "--output", "a=b")]
    public void SplitOptionTokenReturnsExpectedNameAndInlineValue(string token, string expectedName, string? expectedValue)
    {
        (string optionName, string? inlineValue) = PluginCliApplication.SplitOptionToken(token);

        _ = optionName.Should().Be(expectedName);
        _ = inlineValue.Should().Be(expectedValue);
    }

    [Fact]
    [Trait("Member", "TryConsumeOptionValue")]
    public void TryConsumeOptionValueCoversInlineSeparateMissingAndBlankValues()
    {
        int index = 0;
        bool okInline = PluginCliApplication.TryConsumeOptionValue(["--alg=ES256"], ref index, "--alg", "ES256", out string inlineVal, out string inlineErr);
        _ = okInline.Should().BeTrue();
        _ = inlineVal.Should().Be("ES256");
        _ = inlineErr.Should().BeEmpty();

        index = 0;
        bool badInline = PluginCliApplication.TryConsumeOptionValue(["--alg=   "], ref index, "--alg", "   ", out _, out string badInlineErr);
        _ = badInline.Should().BeFalse();
        _ = badInlineErr.Should().Contain("non-empty");

        index = 0;
        bool missingNext = PluginCliApplication.TryConsumeOptionValue(["--alg"], ref index, "--alg", null, out _, out string missingErr);
        _ = missingNext.Should().BeFalse();
        _ = missingErr.Should().Contain("requires a value");

        index = 0;
        bool blankNext = PluginCliApplication.TryConsumeOptionValue(["--alg", "  "], ref index, "--alg", null, out _, out string blankErr);
        _ = blankNext.Should().BeFalse();
        _ = blankErr.Should().Contain("non-empty");

        index = 0;
        bool okNext = PluginCliApplication.TryConsumeOptionValue(["--alg", "ES384"], ref index, "--alg", null, out string nextVal, out string nextErr);
        _ = okNext.Should().BeTrue();
        _ = index.Should().Be(1);
        _ = nextVal.Should().Be("ES384");
        _ = nextErr.Should().BeEmpty();
    }

    [Theory]
    [Trait("Member", "IsValidSafeFilePrefix")]
    [InlineData("", false)]
    [InlineData("   ", false)]
    [InlineData(".", false)]
    [InlineData("..", false)]
    [InlineData("dir/name", false)]
    [InlineData("dir\\name", false)]
    [InlineData("c:name", false)]
    [InlineData("valid-prefix_1", true)]
    public void IsValidSafeFilePrefixValidatesPrefixSafety(string prefix, bool expected)
    {
        bool actual = PluginCliApplication.IsValidSafeFilePrefix(prefix);

        _ = actual.Should().Be(expected);
    }

    [Fact]
    [Trait("Member", "ResolveSigningCredentialsAsync")]
    public async Task ResolveSigningCredentialsAsyncCoversMissingInvalidDuplicateAndStrictPqcBranches()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string tempDir = CreateTempDirectory();
        try
        {
            StubPqcCapabilities nonPqc = new(mlDsaSupported: false, compositeMlDsaSupported: false);
            PluginSignatureService nonPqcService = new(nonPqc);
            using StringWriter stderr = new();

            (bool missingKeyOk, _) = await PluginCliApplication.ResolveSigningCredentialsAsync(
                [Path.Combine(tempDir, "missing.key")],
                keyDirectory: null,
                PluginCliApplication._defaultKeyName,
                strictPqc: false,
                nonPqcService,
                stderr,
                ct);
            _ = missingKeyOk.Should().BeFalse();

            (bool badPrefixOk, _) = await PluginCliApplication.ResolveSigningCredentialsAsync(
                [],
                tempDir,
                "../escape",
                strictPqc: false,
                nonPqcService,
                stderr,
                ct);
            _ = badPrefixOk.Should().BeFalse();

            (bool missingDirOk, _) = await PluginCliApplication.ResolveSigningCredentialsAsync(
                [],
                Path.Combine(tempDir, "nope"),
                "pub",
                strictPqc: false,
                nonPqcService,
                stderr,
                ct);
            _ = missingDirOk.Should().BeFalse();

            (bool emptyDirOk, _) = await PluginCliApplication.ResolveSigningCredentialsAsync(
                [],
                tempDir,
                "pub",
                strictPqc: false,
                nonPqcService,
                stderr,
                ct);
            _ = emptyDirOk.Should().BeFalse();

            string corruptKeyPath = Path.Combine(tempDir, "corrupt.key");
            await File.WriteAllTextAsync(corruptKeyPath, "-----BEGIN CERTIFICATE-----\nAAAA\n-----END CERTIFICATE-----", ct);
            (bool corruptOk, _) = await PluginCliApplication.ResolveSigningCredentialsAsync(
                [corruptKeyPath],
                keyDirectory: null,
                "pub",
                strictPqc: false,
                nonPqcService,
                stderr,
                ct);
            _ = corruptOk.Should().BeFalse();

            PluginSigningKeyPair classical = nonPqcService.GenerateKeyPair(PluginSignatureAlgorithms.Es256);
            string classicalPath = Path.Combine(tempDir, "pub.key");
            string classicalCopyPath = Path.Combine(tempDir, "pub-copy.key");
            await File.WriteAllTextAsync(classicalPath, classical.PrivateKeyPem, ct);
            await File.WriteAllTextAsync(classicalCopyPath, classical.PrivateKeyPem, ct);

            // Duplicate file paths and duplicate key material across two files deduplicate to one credential.
            (bool dedupeOk, IReadOnlyList<PluginSigningCredential> deduped) = await PluginCliApplication.ResolveSigningCredentialsAsync(
                [classicalPath, classicalPath, classicalCopyPath],
                tempDir,
                "pub",
                strictPqc: false,
                nonPqcService,
                stderr,
                ct);
            _ = dedupeOk.Should().BeTrue();
            _ = deduped.Should().ContainSingle();

            // strictPqc with only a classical key fails closed.
            (bool strictClassicalOk, _) = await PluginCliApplication.ResolveSigningCredentialsAsync(
                [classicalPath],
                keyDirectory: null,
                "pub",
                strictPqc: true,
                nonPqcService,
                stderr,
                ct);
            _ = strictClassicalOk.Should().BeFalse();
        }
        finally
        {
            DeleteDirectoryIfExists(tempDir);
        }
    }

    [Fact]
    [Trait("Member", "ResolveSigningCredentialsAsync")]
    public async Task ResolveSigningCredentialsAsyncWhenPqcKeyUnsupportedByCapabilitiesHandlesStrictAndFallback()
    {
        Assert.SkipWhen(!MLDsa.IsSupported, "Native ML-DSA (FIPS 204) is not supported on this OS runtime.");

        CancellationToken ct = TestContext.Current.CancellationToken;
        string tempDir = CreateTempDirectory();
        try
        {
            PluginSignatureService pqcService = new(new StubPqcCapabilities(mlDsaSupported: true, compositeMlDsaSupported: false));
            PluginSignatureService nonPqcService = new(new StubPqcCapabilities(mlDsaSupported: false, compositeMlDsaSupported: false));

            PluginSigningKeyPair pqcKey = pqcService.GenerateKeyPair(PluginSignatureAlgorithms.MlDsa65);
            PluginSigningKeyPair fallbackKey = pqcService.GenerateKeyPair(PluginSignatureAlgorithms.Es384);

            string pqcPath = Path.Combine(tempDir, "dual.pqc.key");
            string fallbackPath = Path.Combine(tempDir, "dual.key");
            await File.WriteAllTextAsync(pqcPath, pqcKey.PrivateKeyPem, ct);
            await File.WriteAllTextAsync(fallbackPath, fallbackKey.PrivateKeyPem, ct);

            using StringWriter stderr = new();

            (bool strictOk, _) = await PluginCliApplication.ResolveSigningCredentialsAsync(
                [pqcPath],
                keyDirectory: null,
                "dual",
                strictPqc: true,
                nonPqcService,
                stderr,
                ct);
            _ = strictOk.Should().BeFalse();

            (bool noneUsableOk, _) = await PluginCliApplication.ResolveSigningCredentialsAsync(
                [pqcPath],
                keyDirectory: null,
                "dual",
                strictPqc: false,
                nonPqcService,
                stderr,
                ct);
            _ = noneUsableOk.Should().BeFalse();

            (bool fallbackOk, IReadOnlyList<PluginSigningCredential> creds) = await PluginCliApplication.ResolveSigningCredentialsAsync(
                [],
                tempDir,
                "dual",
                strictPqc: false,
                nonPqcService,
                stderr,
                ct);
            _ = fallbackOk.Should().BeTrue();
            _ = creds.Should().ContainSingle().Which.Algorithm.Should().Be(PluginSignatureAlgorithms.Es384);
        }
        finally
        {
            DeleteDirectoryIfExists(tempDir);
        }
    }

    #endregion PluginCliApplication

    #region KeygenCommand

    [Theory]
    [Trait("Member", "KeygenCommand")]
    [InlineData("--help")]
    [InlineData("-h")]
    public async Task KeygenWhenHelpRequestedPrintsUsageAndReturnsZero(string flag)
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using StringWriter stdout = new();
        using StringWriter stderr = new();

        int exitCode = await PluginCliApplication.RunAsync(["keygen", flag], stdout, stderr, cancellationToken: ct);

        _ = exitCode.Should().Be(0);
        _ = stdout.ToString().Should().Contain("Usage: streamactions-plugin keygen");
        _ = stderr.ToString().Should().BeEmpty();
    }

    [Theory]
    [Trait("Member", "KeygenCommand")]
    [InlineData("--alg")]
    [InlineData("--alg=")]
    [InlineData("--out")]
    [InlineData("--out=")]
    [InlineData("--name")]
    [InlineData("--name=")]
    [InlineData("--strict-pqc=true")]
    [InlineData("--unknown")]
    public async Task KeygenWhenOptionInvalidReturnsOne(string badArg)
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using StringWriter stdout = new();
        using StringWriter stderr = new();

        int exitCode = await PluginCliApplication.RunAsync(["keygen", badArg], stdout, stderr, cancellationToken: ct);

        _ = exitCode.Should().Be(1);
        _ = stderr.ToString().Should().Contain("Error:");
    }

    [Fact]
    [Trait("Member", "KeygenCommand")]
    public async Task KeygenWhenNamePrefixOrAlgorithmInvalidReturnsOne()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using StringWriter stdout = new();
        using StringWriter stderr = new();

        int badName = await PluginCliApplication.RunAsync(["keygen", "--name=../bad"], stdout, stderr, cancellationToken: ct);
        int badAlg = await PluginCliApplication.RunAsync(["keygen", "--alg=RSA-1024"], stdout, stderr, cancellationToken: ct);
        int strictClassical = await PluginCliApplication.RunAsync(["keygen", "--alg=ES256", "--strict-pqc"], stdout, stderr, cancellationToken: ct);

        _ = badName.Should().Be(1);
        _ = badAlg.Should().Be(1);
        _ = strictClassical.Should().Be(1);
        _ = stderr.ToString().Should().Contain("Invalid --name").And.Contain("Unsupported --alg").And.Contain("classical");
    }

    [Theory]
    [Trait("Member", "KeygenCommand")]
    [InlineData(PluginSignatureAlgorithms.MlDsa65)]
    [InlineData(PluginSignatureAlgorithms.CompositeMlDsa65Es384)]
    public async Task KeygenWhenSinglePqcUnsupportedWithoutStrictFallsBackToEs384(string algorithm)
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string tempDir = CreateTempDirectory();
        try
        {
            using StringWriter stdout = new();
            using StringWriter stderr = new();

            int exitCode = await PluginCliApplication.RunAsync(
                ["keygen", $"--alg={algorithm}", $"--out={tempDir}", "--name=fb"],
                stdout,
                stderr,
                pqcCapabilities: new StubPqcCapabilities(mlDsaSupported: false, compositeMlDsaSupported: false),
                cancellationToken: ct);

            _ = exitCode.Should().Be(0);
            _ = stderr.ToString().Should().Contain("Warning:").And.Contain("ES384");
            _ = File.Exists(Path.Combine(tempDir, "fb.key")).Should().BeTrue();
            _ = File.Exists(Path.Combine(tempDir, "fb.pub")).Should().BeTrue();
        }
        finally
        {
            DeleteDirectoryIfExists(tempDir);
        }
    }

    #endregion KeygenCommand

    #region PackCommand

    [Theory]
    [Trait("Member", "PackCommand")]
    [InlineData("--help")]
    [InlineData("-h")]
    public async Task PackWhenHelpRequestedPrintsUsageAndReturnsZero(string flag)
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using StringWriter stdout = new();
        using StringWriter stderr = new();

        int exitCode = await PluginCliApplication.RunAsync(["pack", flag], stdout, stderr, cancellationToken: ct);

        _ = exitCode.Should().Be(0);
        _ = stdout.ToString().Should().Contain("Usage: streamactions-plugin pack");
        _ = stderr.ToString().Should().BeEmpty();
    }

    [Theory]
    [Trait("Member", "PackCommand")]
    [InlineData("--input")]
    [InlineData("--input=")]
    [InlineData("--output")]
    [InlineData("--output=")]
    [InlineData("--unknown")]
    public async Task PackWhenOptionInvalidReturnsOne(string badArg)
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using StringWriter stdout = new();
        using StringWriter stderr = new();

        int exitCode = await PluginCliApplication.RunAsync(["pack", badArg], stdout, stderr, cancellationToken: ct);

        _ = exitCode.Should().Be(1);
        _ = stderr.ToString().Should().Contain("Error:");
    }

    [Fact]
    [Trait("Member", "PackCommand")]
    public async Task PackWhenInputMissingOrManifestInvalidReturnsOne()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string tempDir = CreateTempDirectory();
        try
        {
            using StringWriter stdout = new();
            using StringWriter stderr = new();

            _ = (await PluginCliApplication.RunAsync(["pack"], stdout, stderr, cancellationToken: ct)).Should().Be(1);
            _ = (await PluginCliApplication.RunAsync(["pack", $"--input={Path.Combine(tempDir, "missing")}"], stdout, stderr, cancellationToken: ct)).Should().Be(1);

            string noManifestDir = Path.Combine(tempDir, "no-manifest");
            _ = Directory.CreateDirectory(noManifestDir);
            _ = (await PluginCliApplication.RunAsync(["pack", "--input", noManifestDir], stdout, stderr, cancellationToken: ct)).Should().Be(1);

            string badJsonDir = Path.Combine(tempDir, "bad-json");
            _ = Directory.CreateDirectory(badJsonDir);
            await File.WriteAllTextAsync(Path.Combine(badJsonDir, "plugin.json"), "{invalid", ct);
            _ = (await PluginCliApplication.RunAsync(["pack", "--input", badJsonDir], stdout, stderr, cancellationToken: ct)).Should().Be(1);

            string nullJsonDir = Path.Combine(tempDir, "null-json");
            _ = Directory.CreateDirectory(nullJsonDir);
            await File.WriteAllTextAsync(Path.Combine(nullJsonDir, "plugin.json"), "null", ct);
            _ = (await PluginCliApplication.RunAsync(["pack", "--input", nullJsonDir], stdout, stderr, cancellationToken: ct)).Should().Be(1);

            await TestInvalidManifestAsync(tempDir, "bad-id", "INVALID!", "Name", "1.0.0", "1.0.0", stdout, stderr, ct);
            await TestInvalidManifestAsync(tempDir, "bad-name", "com.example.ok", " ", "1.0.0", "1.0.0", stdout, stderr, ct);
            await TestInvalidManifestAsync(tempDir, "bad-ver", "com.example.ok", "Name", "not-semver", "1.0.0", stdout, stderr, ct);
            await TestInvalidManifestAsync(tempDir, "bad-api", "com.example.ok", "Name", "1.0.0", "bad", stdout, stderr, ct);

            string noBinDir = Path.Combine(tempDir, "no-bin");
            _ = Directory.CreateDirectory(noBinDir);
            PluginPackageManifest validManifest = new("com.example.nobin", "No Bin", "1.0.0", "1.0.0", "bin/P.dll", "P.Startup");
            await File.WriteAllBytesAsync(Path.Combine(noBinDir, "plugin.json"), JsonSerializer.SerializeToUtf8Bytes(validManifest, PluginStagingLayout.JsonOptions), ct);
            _ = (await PluginCliApplication.RunAsync(["pack", "--input", noBinDir], stdout, stderr, cancellationToken: ct)).Should().Be(1);
        }
        finally
        {
            DeleteDirectoryIfExists(tempDir);
        }
    }

    [Fact]
    [Trait("Member", "PackCommand")]
    public async Task PackWithNestedAssetsSucceedsAndRejectsBlockedAssetsInWwwrootOrLocales()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string tempDir = CreateTempDirectory();
        try
        {
            string stageDir = Path.Combine(tempDir, "stage");
            await CreatePluginStagingDirectoryAsync(stageDir, "com.example.nested", "1.0.0", "1.0.0", includeAssets: true, ct);
            string nestedBin = Path.Combine(stageDir, "bin", "sub");
            string nestedWeb = Path.Combine(stageDir, "wwwroot", "css");
            string nestedLoc = Path.Combine(stageDir, "locales", "sub");
            _ = Directory.CreateDirectory(nestedBin);
            _ = Directory.CreateDirectory(nestedWeb);
            _ = Directory.CreateDirectory(nestedLoc);
            await File.WriteAllBytesAsync(Path.Combine(nestedBin, "Extra.dll"), [0x4D, 0x5A], ct);
            await File.WriteAllTextAsync(Path.Combine(nestedWeb, "app.css"), "a {}\n", ct);
            await File.WriteAllTextAsync(Path.Combine(nestedLoc, "fr-FR.json"), "{}\n", ct);

            string outPath = Path.Combine(tempDir, "nested", "plugin.saplugin");
            using StringWriter stdout = new();
            using StringWriter stderr = new();

            int okExit = await PluginCliApplication.RunAsync(["pack", $"--input={stageDir}", $"--output={outPath}"], stdout, stderr, cancellationToken: ct);
            _ = okExit.Should().Be(0);
            _ = File.Exists(outPath).Should().BeTrue();

            string blockedWebFile = Path.Combine(nestedWeb, "StreamActions.Common.dll");
            await File.WriteAllBytesAsync(blockedWebFile, [0x4D, 0x5A], ct);
            _ = (await PluginCliApplication.RunAsync(["pack", "--input", stageDir, "--output", Path.Combine(tempDir, "w.saplugin")], stdout, stderr, cancellationToken: ct)).Should().Be(1);
            File.Delete(blockedWebFile);

            string blockedLocFile = Path.Combine(nestedLoc, "System.Text.Json.dll");
            await File.WriteAllBytesAsync(blockedLocFile, [0x4D, 0x5A], ct);
            _ = (await PluginCliApplication.RunAsync(["pack", "--input", stageDir, "--output", Path.Combine(tempDir, "l.saplugin")], stdout, stderr, cancellationToken: ct)).Should().Be(1);
        }
        finally
        {
            DeleteDirectoryIfExists(tempDir);
        }
    }

    #endregion PackCommand

    #region SignCommand

    [Theory]
    [Trait("Member", "SignCommand")]
    [InlineData("--help")]
    [InlineData("-h")]
    public async Task SignWhenHelpRequestedPrintsUsageAndReturnsZero(string flag)
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using StringWriter stdout = new();
        using StringWriter stderr = new();

        int exitCode = await PluginCliApplication.RunAsync(["sign", flag], stdout, stderr, cancellationToken: ct);

        _ = exitCode.Should().Be(0);
        _ = stdout.ToString().Should().Contain("Usage: streamactions-plugin sign");
        _ = stderr.ToString().Should().BeEmpty();
    }

    [Theory]
    [Trait("Member", "SignCommand")]
    [InlineData("--package")]
    [InlineData("--package=")]
    [InlineData("--key")]
    [InlineData("--key=")]
    [InlineData("--fallback-key")]
    [InlineData("--fallback-key=")]
    [InlineData("--key-dir")]
    [InlineData("--key-dir=")]
    [InlineData("--name")]
    [InlineData("--name=")]
    [InlineData("--output")]
    [InlineData("--output=")]
    [InlineData("--catalog-url")]
    [InlineData("--catalog-url=")]
    [InlineData("--strict-pqc=true")]
    [InlineData("--unknown")]
    public async Task SignWhenOptionInvalidReturnsOne(string badArg)
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using StringWriter stdout = new();
        using StringWriter stderr = new();

        int exitCode = await PluginCliApplication.RunAsync(["sign", badArg], stdout, stderr, cancellationToken: ct);

        _ = exitCode.Should().Be(1);
        _ = stderr.ToString().Should().Contain("Error:");
    }

    [Fact]
    [Trait("Member", "SignCommand")]
    public async Task SignCoversMissingPackageBadKeysCorruptArchivesAndExplicitCoSignOutput()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string tempDir = CreateTempDirectory();
        try
        {
            using StringWriter stdout = new();
            using StringWriter stderr = new();
            StubPqcCapabilities nonPqc = new(mlDsaSupported: false, compositeMlDsaSupported: false);
            FakeTimeProvider fakeTime = new(new DateTimeOffset(2026, 8, 1, 0, 0, 0, TimeSpan.Zero));

            _ = (await PluginCliApplication.RunAsync(["sign"], stdout, stderr, pqcCapabilities: nonPqc, cancellationToken: ct)).Should().Be(1);
            _ = (await PluginCliApplication.RunAsync(["sign", "--package", Path.Combine(tempDir, "missing.saplugin")], stdout, stderr, pqcCapabilities: nonPqc, cancellationToken: ct)).Should().Be(1);

            string keysDir = Path.Combine(tempDir, "keys");
            _ = (await PluginCliApplication.RunAsync(["keygen", "--alg", PluginSignatureAlgorithms.Es384, "--out", keysDir, "--name", "k1"], stdout, stderr, pqcCapabilities: nonPqc, cancellationToken: ct)).Should().Be(0);
            _ = (await PluginCliApplication.RunAsync(["keygen", "--alg", PluginSignatureAlgorithms.Es256, "--out", keysDir, "--name", "k2"], stdout, stderr, pqcCapabilities: nonPqc, cancellationToken: ct)).Should().Be(0);

            string stageDir = Path.Combine(tempDir, "stage");
            string packagePath = Path.Combine(tempDir, "pkg.saplugin");
            await CreatePluginStagingDirectoryAsync(stageDir, "com.example.sign", "1.0.0", "1.0.0", includeAssets: false, ct);
            _ = (await PluginCliApplication.RunAsync(["pack", "--input", stageDir, "--output", packagePath], stdout, stderr, cancellationToken: ct)).Should().Be(0);

            // Missing key error.
            _ = (await PluginCliApplication.RunAsync(["sign", "--package", packagePath], stdout, stderr, pqcCapabilities: nonPqc, cancellationToken: ct)).Should().Be(1);

            // Corrupt non-zip archive (catches InvalidDataException in TryReadDeclaredApiVersionAsync).
            string corruptZip = Path.Combine(tempDir, "corrupt.saplugin");
            await File.WriteAllBytesAsync(corruptZip, [1, 2, 3, 4], ct);
            _ = (await PluginCliApplication.RunAsync(["sign", "--package", corruptZip, "--key", Path.Combine(keysDir, "k1.key")], stdout, stderr, pqcCapabilities: nonPqc, cancellationToken: ct)).Should().Be(1);

            // Valid zip missing plugin.json.
            string noManifestZip = Path.Combine(tempDir, "no-manifest.saplugin");
            await CreateSingleEntryZipAsync(noManifestZip, "bin/Only.dll", [0x4D, 0x5A], ct);
            _ = (await PluginCliApplication.RunAsync(["sign", "--package", noManifestZip, "--key", Path.Combine(keysDir, "k1.key")], stdout, stderr, pqcCapabilities: nonPqc, cancellationToken: ct)).Should().Be(1);

            // Valid zip with invalid JSON manifest (catches JsonException in TryReadDeclaredApiVersionAsync).
            string badJsonZip = Path.Combine(tempDir, "bad-json.saplugin");
            await CreateSingleEntryZipAsync(badJsonZip, "plugin.json", "{broken"u8.ToArray(), ct);
            _ = (await PluginCliApplication.RunAsync(["sign", "--package", badJsonZip, "--key", Path.Combine(keysDir, "k1.key")], stdout, stderr, pqcCapabilities: nonPqc, cancellationToken: ct)).Should().Be(1);

            // Valid zip with non-SemVer pluginApiVersion (TryReadDeclaredApiVersionAsync returns null).
            string badApiZip = Path.Combine(tempDir, "bad-api.saplugin");
            PluginPackageManifest badApiManifest = new("com.example.badapi", "Bad Api", "1.0.0", "not-semver", "bin/P.dll", "P.Startup");
            await CreateSingleEntryZipAsync(
                badApiZip,
                "plugin.json",
                JsonSerializer.SerializeToUtf8Bytes(badApiManifest, PluginStagingLayout.JsonOptions),
                ct);
            _ = (await PluginCliApplication.RunAsync(["sign", "--package", badApiZip, "--key", Path.Combine(keysDir, "k1.key")], stdout, stderr, pqcCapabilities: nonPqc, cancellationToken: ct)).Should().Be(1);

            // Valid zip with oversized manifest (> MaxManifestBytes).
            string hugeManifestZip = Path.Combine(tempDir, "huge.saplugin");
            await CreateSingleEntryZipAsync(hugeManifestZip, "plugin.json", new byte[PluginArchiveValidator.MaxManifestBytes + 1], ct);
            _ = (await PluginCliApplication.RunAsync(["sign", "--package", hugeManifestZip, "--key", Path.Combine(keysDir, "k1.key")], stdout, stderr, pqcCapabilities: nonPqc, cancellationToken: ct)).Should().Be(1);

            // Explicit --key, --fallback-key, --key-dir, --name, --output, and --catalog-url inline options.
            string explicitOut = Path.Combine(tempDir, "nested-sig", "custom.sig");
            int okExit = await PluginCliApplication.RunAsync(
                [
                    "sign",
                    $"--package={packagePath}",
                    $"--key={Path.Combine(keysDir, "k1.key")}",
                    $"--fallback-key={Path.Combine(keysDir, "k2.key")}",
                    $"--key-dir={keysDir}",
                    "--name=k1",
                    $"--output={explicitOut}",
                    "--catalog-url=https://repo.example.com/index.json",
                ],
                stdout,
                stderr,
                pqcCapabilities: nonPqc,
                timeProvider: fakeTime,
                cancellationToken: ct);
            _ = okExit.Should().Be(0);
            _ = File.Exists(explicitOut).Should().BeTrue();
        }
        finally
        {
            DeleteDirectoryIfExists(tempDir);
        }
    }

    #endregion SignCommand

    #region VerifyCommand

    [Theory]
    [Trait("Member", "VerifyCommand")]
    [InlineData("--help")]
    [InlineData("-h")]
    public async Task VerifyWhenHelpRequestedPrintsUsageAndReturnsZero(string flag)
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using StringWriter stdout = new();
        using StringWriter stderr = new();

        int exitCode = await PluginCliApplication.RunAsync(["verify", flag], stdout, stderr, cancellationToken: ct);

        _ = exitCode.Should().Be(0);
        _ = stdout.ToString().Should().Contain("Usage: streamactions-plugin verify");
        _ = stderr.ToString().Should().BeEmpty();
    }

    [Theory]
    [Trait("Member", "VerifyCommand")]
    [InlineData("--package")]
    [InlineData("--package=")]
    [InlineData("--signature")]
    [InlineData("--signature=")]
    [InlineData("--trusted-key")]
    [InlineData("--trusted-key=")]
    [InlineData("--trusted-keys-dir")]
    [InlineData("--trusted-keys-dir=")]
    [InlineData("--trusted-keys-json")]
    [InlineData("--trusted-keys-json=")]
    [InlineData("--policy")]
    [InlineData("--policy=")]
    [InlineData("--policy=InvalidPolicy")]
    [InlineData("--host-api-version")]
    [InlineData("--host-api-version=")]
    [InlineData("--host-api-version=not-semver")]
    [InlineData("--unknown")]
    public async Task VerifyWhenOptionInvalidReturnsOne(string badArg)
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using StringWriter stdout = new();
        using StringWriter stderr = new();

        int exitCode = await PluginCliApplication.RunAsync(["verify", badArg], stdout, stderr, cancellationToken: ct);

        _ = exitCode.Should().Be(1);
        _ = stderr.ToString().Should().Contain("Error:");
    }

    [Fact]
    [Trait("Member", "VerifyCommand")]
    public async Task VerifyCoversMissingFilesCorruptJsonPrivateKeyRejectionDirectoryScanningAndFailures()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string tempDir = CreateTempDirectory();
        try
        {
            using StringWriter stdout = new();
            using StringWriter stderr = new();
            StubPqcCapabilities nonPqc = new(mlDsaSupported: false, compositeMlDsaSupported: false);

            _ = (await PluginCliApplication.RunAsync(["verify"], stdout, stderr, pqcCapabilities: nonPqc, cancellationToken: ct)).Should().Be(1);
            _ = (await PluginCliApplication.RunAsync(["verify", "--package", Path.Combine(tempDir, "missing.saplugin")], stdout, stderr, pqcCapabilities: nonPqc, cancellationToken: ct)).Should().Be(1);

            string keysDir = Path.Combine(tempDir, "keys");
            string stageDir = Path.Combine(tempDir, "stage");
            string packagePath = Path.Combine(tempDir, "verify.saplugin");
            string sigPath = $"{packagePath}.sig";

            _ = (await PluginCliApplication.RunAsync(["keygen", "--alg", PluginSignatureAlgorithms.Es256, "--out", keysDir, "--name", "vk"], stdout, stderr, pqcCapabilities: nonPqc, cancellationToken: ct)).Should().Be(0);
            await CreatePluginStagingDirectoryAsync(stageDir, "com.example.verify", "1.0.0", "1.0.0", includeAssets: false, ct);
            _ = (await PluginCliApplication.RunAsync(["pack", "--input", stageDir, "--output", packagePath], stdout, stderr, cancellationToken: ct)).Should().Be(0);

            // Missing signature envelope.
            _ = (await PluginCliApplication.RunAsync(["verify", "--package", packagePath], stdout, stderr, pqcCapabilities: nonPqc, cancellationToken: ct)).Should().Be(1);

            // Corrupt and null signature JSON.
            string corruptSig = Path.Combine(tempDir, "corrupt.sig");
            await File.WriteAllTextAsync(corruptSig, "{bad", ct);
            _ = (await PluginCliApplication.RunAsync(["verify", "--package", packagePath, "--signature", corruptSig], stdout, stderr, pqcCapabilities: nonPqc, cancellationToken: ct)).Should().Be(1);

            string nullSig = Path.Combine(tempDir, "null.sig");
            await File.WriteAllTextAsync(nullSig, "null", ct);
            _ = (await PluginCliApplication.RunAsync(["verify", "--package", packagePath, "--signature", nullSig], stdout, stderr, pqcCapabilities: nonPqc, cancellationToken: ct)).Should().Be(1);

            // Create valid detached signature.
            _ = (await PluginCliApplication.RunAsync(["sign", "--package", packagePath, "--key-dir", keysDir, "--name", "vk"], stdout, stderr, pqcCapabilities: nonPqc, cancellationToken: ct)).Should().Be(0);

            // Missing trusted key, json file, and directory.
            _ = (await PluginCliApplication.RunAsync(["verify", "--package", packagePath, "--trusted-key", Path.Combine(tempDir, "missing.pub")], stdout, stderr, pqcCapabilities: nonPqc, cancellationToken: ct)).Should().Be(1);
            _ = (await PluginCliApplication.RunAsync(["verify", "--package", packagePath, "--trusted-keys-json", Path.Combine(tempDir, "missing.json")], stdout, stderr, pqcCapabilities: nonPqc, cancellationToken: ct)).Should().Be(1);
            _ = (await PluginCliApplication.RunAsync(["verify", "--package", packagePath, "--trusted-keys-dir", Path.Combine(tempDir, "missing-dir")], stdout, stderr, pqcCapabilities: nonPqc, cancellationToken: ct)).Should().Be(1);

            // Trusted key JSON edge cases: array with blank skipped entry, corrupt JSON, scalar JSON, empty object, private key forbidden.
            PluginSigningKeyMetadata pubMeta = PluginSignatureService.InspectPublicKeyPem(
                await File.ReadAllTextAsync(Path.Combine(keysDir, "vk.pub"), ct));
            PluginTrustedKey trustedKey = new(pubMeta.KeyId, "vk", pubMeta.Algorithm, pubMeta.PublicKeyPem);

            string arrayJson = Path.Combine(tempDir, "keys-array.json");
            await File.WriteAllBytesAsync(
                arrayJson,
                JsonSerializer.SerializeToUtf8Bytes(
                    new PluginTrustedKey[]
                    {
                        new(string.Empty, "skip", pubMeta.Algorithm, pubMeta.PublicKeyPem),
                        trustedKey,
                    },
                    PluginStagingLayout.JsonOptions),
                ct);

            int arrayVerifyExit = await PluginCliApplication.RunAsync(
                [
                    "verify",
                    $"--package={packagePath}",
                    $"--signature={sigPath}",
                    $"--trusted-key={arrayJson}",
                    $"--trusted-key={arrayJson}",
                    $"--trusted-keys-json={arrayJson}",
                    "--policy=PreferPqcWithFallback",
                    "--host-api-version=1.0.0",
                ],
                stdout,
                stderr,
                pqcCapabilities: nonPqc,
                cancellationToken: ct);
            _ = arrayVerifyExit.Should().Be(0);

            string badKeysJson = Path.Combine(tempDir, "bad-keys.json");
            await File.WriteAllTextAsync(badKeysJson, "{invalid", ct);
            _ = (await PluginCliApplication.RunAsync(["verify", "--package", packagePath, "--trusted-keys-json", badKeysJson], stdout, stderr, pqcCapabilities: nonPqc, cancellationToken: ct)).Should().Be(1);

            string scalarKeysJson = Path.Combine(tempDir, "scalar.json");
            await File.WriteAllTextAsync(scalarKeysJson, "123", ct);
            _ = (await PluginCliApplication.RunAsync(["verify", "--package", packagePath, "--trusted-keys-json", scalarKeysJson], stdout, stderr, pqcCapabilities: nonPqc, cancellationToken: ct)).Should().Be(1);

            string emptyObjJson = Path.Combine(tempDir, "empty-obj.json");
            await File.WriteAllTextAsync(emptyObjJson, "{}", ct);
            _ = (await PluginCliApplication.RunAsync(["verify", "--package", packagePath, "--trusted-keys-json", emptyObjJson], stdout, stderr, pqcCapabilities: nonPqc, cancellationToken: ct)).Should().Be(1);

            string privLeakJson = Path.Combine(tempDir, "priv-leak.json");
            string privPem = await File.ReadAllTextAsync(Path.Combine(keysDir, "vk.key"), ct);
            await File.WriteAllBytesAsync(
                privLeakJson,
                JsonSerializer.SerializeToUtf8Bytes(new[] { new PluginTrustedKey("bad", "leak", pubMeta.Algorithm, privPem) }, PluginStagingLayout.JsonOptions),
                ct);
            _ = (await PluginCliApplication.RunAsync(["verify", "--package", packagePath, "--trusted-keys-json", privLeakJson], stdout, stderr, pqcCapabilities: nonPqc, cancellationToken: ct)).Should().Be(1);

            // Trusted keys directory containing .pub, .pem, .json, and ignored .txt, plus duplicate explicit key.
            string mixDir = Path.Combine(tempDir, "mix-dir");
            _ = Directory.CreateDirectory(mixDir);
            string pubInDir = Path.Combine(mixDir, "a.pub");
            File.Copy(Path.Combine(keysDir, "vk.pub"), pubInDir);
            File.Copy(Path.Combine(keysDir, "vk.pub"), Path.Combine(mixDir, "b.pem"));
            File.Copy(arrayJson, Path.Combine(mixDir, "c.json"));
            await File.WriteAllTextAsync(Path.Combine(mixDir, "ignore.txt"), "ignored", ct);

            int mixExit = await PluginCliApplication.RunAsync(
                ["verify", "--package", packagePath, "--trusted-key", pubInDir, "--trusted-keys-dir", mixDir],
                stdout,
                stderr,
                pqcCapabilities: nonPqc,
                cancellationToken: ct);
            _ = mixExit.Should().Be(0);

            // Invalid PEM block label triggers CryptographicException handling.
            string badPem = Path.Combine(tempDir, "bad.pub");
            await File.WriteAllTextAsync(badPem, "-----BEGIN CERTIFICATE-----\nAAAA\n-----END CERTIFICATE-----", ct);
            _ = (await PluginCliApplication.RunAsync(["verify", "--package", packagePath, "--trusted-key", badPem], stdout, stderr, pqcCapabilities: nonPqc, cancellationToken: ct)).Should().Be(1);

            // Corrupt package stream fails verification without SHA-256.
            string corruptPkg = Path.Combine(tempDir, "corrupt.saplugin");
            await File.WriteAllBytesAsync(corruptPkg, [1, 2, 3], ct);
            _ = (await PluginCliApplication.RunAsync(["verify", "--package", corruptPkg, "--signature", sigPath, "--trusted-key", pubInDir], stdout, stderr, pqcCapabilities: nonPqc, cancellationToken: ct)).Should().Be(1);
        }
        finally
        {
            DeleteDirectoryIfExists(tempDir);
        }
    }

    #endregion VerifyCommand

    #region RepoIndexCommand

    [Theory]
    [Trait("Member", "RepoIndexCommand")]
    [InlineData("--help")]
    [InlineData("-h")]
    public async Task RepoIndexWhenHelpRequestedPrintsUsageAndReturnsZero(string flag)
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using StringWriter stdout = new();
        using StringWriter stderr = new();

        int exitCode = await PluginCliApplication.RunAsync(["repo-index", flag], stdout, stderr, cancellationToken: ct);

        _ = exitCode.Should().Be(0);
        _ = stdout.ToString().Should().Contain("Usage: streamactions-plugin repo-index");
        _ = stderr.ToString().Should().BeEmpty();
    }

    [Theory]
    [Trait("Member", "RepoIndexCommand")]
    [InlineData("--dir")]
    [InlineData("--dir=")]
    [InlineData("--base-url")]
    [InlineData("--base-url=")]
    [InlineData("--repo-id")]
    [InlineData("--repo-id=")]
    [InlineData("--repo-name")]
    [InlineData("--repo-name=")]
    [InlineData("--key")]
    [InlineData("--key=")]
    [InlineData("--fallback-key")]
    [InlineData("--fallback-key=")]
    [InlineData("--key-dir")]
    [InlineData("--key-dir=")]
    [InlineData("--name")]
    [InlineData("--name=")]
    [InlineData("--output")]
    [InlineData("--output=")]
    [InlineData("--strict-pqc=true")]
    [InlineData("--unknown")]
    public async Task RepoIndexWhenOptionInvalidReturnsOne(string badArg)
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using StringWriter stdout = new();
        using StringWriter stderr = new();

        int exitCode = await PluginCliApplication.RunAsync(["repo-index", badArg], stdout, stderr, cancellationToken: ct);

        _ = exitCode.Should().Be(1);
        _ = stderr.ToString().Should().Contain("Error:");
    }

    [Fact]
    [Trait("Member", "RepoIndexCommand")]
    public async Task RepoIndexCoversValidationEmptyDirectoryMultiVersionSortingAndInvalidPackage()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string tempDir = CreateTempDirectory();
        try
        {
            using StringWriter stdout = new();
            using StringWriter stderr = new();
            StubPqcCapabilities nonPqc = new(mlDsaSupported: false, compositeMlDsaSupported: false);
            FakeTimeProvider fakeTime = new(new DateTimeOffset(2026, 9, 1, 0, 0, 0, TimeSpan.Zero));

            // Required option validation errors.
            _ = (await PluginCliApplication.RunAsync(["repo-index"], stdout, stderr, pqcCapabilities: nonPqc, cancellationToken: ct)).Should().Be(1);
            _ = (await PluginCliApplication.RunAsync(["repo-index", "--dir", tempDir, "--base-url", "/relative", "--repo-id", "r"], stdout, stderr, pqcCapabilities: nonPqc, cancellationToken: ct)).Should().Be(1);
            _ = (await PluginCliApplication.RunAsync(["repo-index", "--dir", tempDir, "--base-url", "ftp://example.com", "--repo-id", "r"], stdout, stderr, pqcCapabilities: nonPqc, cancellationToken: ct)).Should().Be(1);
            _ = (await PluginCliApplication.RunAsync(["repo-index", "--dir", tempDir, "--base-url", "https://example.com"], stdout, stderr, pqcCapabilities: nonPqc, cancellationToken: ct)).Should().Be(1);
            _ = (await PluginCliApplication.RunAsync(["repo-index", "--dir", Path.Combine(tempDir, "missing"), "--base-url", "https://example.com", "--repo-id", "r"], stdout, stderr, pqcCapabilities: nonPqc, cancellationToken: ct)).Should().Be(1);

            // Key resolution failure.
            _ = (await PluginCliApplication.RunAsync(["repo-index", "--dir", tempDir, "--base-url", "https://example.com", "--repo-id", "r"], stdout, stderr, pqcCapabilities: nonPqc, cancellationToken: ct)).Should().Be(1);

            string keysDir = Path.Combine(tempDir, "keys");
            _ = (await PluginCliApplication.RunAsync(["keygen", "--alg", PluginSignatureAlgorithms.Es384, "--out", keysDir, "--name", "k1"], stdout, stderr, pqcCapabilities: nonPqc, cancellationToken: ct)).Should().Be(0);
            _ = (await PluginCliApplication.RunAsync(["keygen", "--alg", PluginSignatureAlgorithms.Es256, "--out", keysDir, "--name", "k2"], stdout, stderr, pqcCapabilities: nonPqc, cancellationToken: ct)).Should().Be(0);

            // Empty releases directory defaults repo name to repo id and writes custom nested --output.
            string emptyReleases = Path.Combine(tempDir, "empty");
            _ = Directory.CreateDirectory(emptyReleases);
            string emptyIndexOut = Path.Combine(tempDir, "nested-out", "catalog.json");
            int emptyExit = await PluginCliApplication.RunAsync(
                [
                    "repo-index",
                    $"--dir={emptyReleases}",
                    "--base-url=http://repo.example.com/",
                    "--repo-id=empty-feed",
                    $"--key={Path.Combine(keysDir, "k1.key")}",
                    $"--fallback-key={Path.Combine(keysDir, "k2.key")}",
                    $"--output={emptyIndexOut}",
                ],
                stdout,
                stderr,
                pqcCapabilities: nonPqc,
                timeProvider: fakeTime,
                cancellationToken: ct);
            _ = emptyExit.Should().Be(0);
            PluginRepositoryIndex? emptyIndex = JsonSerializer.Deserialize<PluginRepositoryIndex>(
                await File.ReadAllBytesAsync(emptyIndexOut, ct),
                PluginStagingLayout.JsonOptions);
            _ = emptyIndex.Should().NotBeNull();
            _ = emptyIndex!.Name.Should().Be("empty-feed");
            _ = emptyIndex.Packages.Should().BeEmpty();

            // Multi-plugin and multi-version sorting (one unsigned without .sig, one signed).
            string releasesDir = Path.Combine(tempDir, "releases");
            _ = Directory.CreateDirectory(releasesDir);
            string stageA1 = Path.Combine(tempDir, "stage-a1");
            string stageA2 = Path.Combine(tempDir, "stage-a2");
            string stageB1 = Path.Combine(tempDir, "stage-b1");
            await CreatePluginStagingDirectoryAsync(stageA1, "com.example.alpha", "1.0.0", "1.0.0", includeAssets: false, ct);
            await CreatePluginStagingDirectoryAsync(stageA2, "com.example.alpha", "2.0.0", "1.0.0", includeAssets: false, ct);
            await CreatePluginStagingDirectoryAsync(stageB1, "com.example.beta", "0.5.0", "1.0.0", includeAssets: false, ct);

            string pkgA1 = Path.Combine(releasesDir, "com.example.alpha-1.0.0.saplugin");
            string pkgA2 = Path.Combine(releasesDir, "com.example.alpha-2.0.0.saplugin");
            string pkgB1 = Path.Combine(releasesDir, "com.example.beta-0.5.0.saplugin");
            _ = (await PluginCliApplication.RunAsync(["pack", "--input", stageA1, "--output", pkgA1], stdout, stderr, cancellationToken: ct)).Should().Be(0);
            _ = (await PluginCliApplication.RunAsync(["pack", "--input", stageA2, "--output", pkgA2], stdout, stderr, cancellationToken: ct)).Should().Be(0);
            _ = (await PluginCliApplication.RunAsync(["pack", "--input", stageB1, "--output", pkgB1], stdout, stderr, cancellationToken: ct)).Should().Be(0);
            _ = (await PluginCliApplication.RunAsync(["sign", "--package", pkgA2, "--key-dir", keysDir, "--name", "k1"], stdout, stderr, pqcCapabilities: nonPqc, timeProvider: fakeTime, cancellationToken: ct)).Should().Be(0);

            int multiExit = await PluginCliApplication.RunAsync(
                [
                    "repo-index",
                    "--dir", releasesDir,
                    "--base-url", "https://repo.example.com",
                    "--repo-id", "multi",
                    "--repo-name=Multi Feed",
                    $"--key-dir={keysDir}",
                    "--name=k1",
                ],
                stdout,
                stderr,
                pqcCapabilities: nonPqc,
                timeProvider: fakeTime,
                cancellationToken: ct);
            _ = multiExit.Should().Be(0);

            PluginRepositoryIndex? multiIndex = JsonSerializer.Deserialize<PluginRepositoryIndex>(
                await File.ReadAllBytesAsync(Path.Combine(releasesDir, "index.json"), ct),
                PluginStagingLayout.JsonOptions);
            _ = multiIndex.Should().NotBeNull();
            _ = multiIndex!.Packages.Select(static p => p.Id).Should().Equal("com.example.alpha", "com.example.beta");
            IReadOnlyList<PluginRepositoryVersionEntry> alphaVersions = multiIndex.Packages[0].Versions!;
            _ = alphaVersions.Select(static v => v.Version).Should().Equal("2.0.0", "1.0.0");
            _ = alphaVersions[0].SignatureUrl.Should().NotBeNull();
            _ = alphaVersions[1].SignatureUrl.Should().BeNull();

            // Invalid .saplugin file in releases directory causes repo-index to fail.
            await File.WriteAllBytesAsync(Path.Combine(releasesDir, "broken.saplugin"), [0x01, 0x02], ct);
            int brokenExit = await PluginCliApplication.RunAsync(
                ["repo-index", "--dir", releasesDir, "--base-url", "https://repo.example.com", "--repo-id", "multi", "--key-dir", keysDir, "--name", "k1"],
                stdout,
                stderr,
                pqcCapabilities: nonPqc,
                timeProvider: fakeTime,
                cancellationToken: ct);
            _ = brokenExit.Should().Be(1);
        }
        finally
        {
            DeleteDirectoryIfExists(tempDir);
        }
    }

    #endregion RepoIndexCommand

    /// <summary>
    /// Helper that creates a staging directory with the given manifest values and verifies <c>pack</c> returns exit code <c>1</c>.
    /// </summary>
    private static async Task TestInvalidManifestAsync(
        string rootDir,
        string folderName,
        string id,
        string name,
        string version,
        string apiVersion,
        TextWriter stdout,
        TextWriter stderr,
        CancellationToken cancellationToken)
    {
        string dir = Path.Combine(rootDir, folderName);
        _ = Directory.CreateDirectory(dir);
        PluginPackageManifest manifest = new(id, name, version, apiVersion, "bin/P.dll", "P.Startup");
        await File.WriteAllBytesAsync(
            Path.Combine(dir, "plugin.json"),
            JsonSerializer.SerializeToUtf8Bytes(manifest, PluginStagingLayout.JsonOptions),
            cancellationToken).ConfigureAwait(false);

        int exitCode = await PluginCliApplication.RunAsync(["pack", "--input", dir], stdout, stderr, cancellationToken: cancellationToken).ConfigureAwait(false);
        _ = exitCode.Should().Be(1);
    }

    /// <summary>
    /// Creates a minimal valid plugin staging directory on disk.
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
    /// Creates a ZIP file with a single entry at <paramref name="zipPath"/>.
    /// </summary>
    private static async Task CreateSingleEntryZipAsync(string zipPath, string entryName, byte[] data, CancellationToken cancellationToken)
    {
        FileStream fs = new(zipPath, FileMode.Create, FileAccess.Write, FileShare.None);
        await using (fs.ConfigureAwait(false))
        {
            using ZipArchive zip = new(fs, ZipArchiveMode.Create, leaveOpen: false);
            ZipArchiveEntry entry = zip.CreateEntry(entryName);
            Stream entryStream = await entry.OpenAsync(cancellationToken).ConfigureAwait(false);
            await using (entryStream.ConfigureAwait(false))
            {
                await entryStream.WriteAsync(data, cancellationToken).ConfigureAwait(false);
            }
        }
    }

    /// <summary>
    /// Creates an isolated temporary test directory.
    /// </summary>
    private static string CreateTempDirectory()
    {
        string path = Path.Combine(Path.GetTempPath(), $"sa-plugincli-cmdtest-{Guid.NewGuid():N}");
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
}
