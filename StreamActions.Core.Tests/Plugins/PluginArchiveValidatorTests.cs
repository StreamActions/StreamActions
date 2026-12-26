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
using StreamActions.Core.Configuration;
using StreamActions.Core.Plugins;
using StreamActions.Core.Security;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Xunit;

namespace StreamActions.Core.Tests.Plugins;

public sealed class PluginArchiveValidatorTests
{
    private static readonly JsonSerializerOptions _jsonOptions = new(JsonSerializerDefaults.Web);

    #region IsApiVersionCompatible

    [Theory]
    [Trait("Member", "IsApiVersionCompatible")]
    [InlineData("1.0.0", "1.0.0", true)]
    [InlineData("1.0.0", "1.2.0", true)]
    [InlineData("1.2.0", "1.2.0", true)]
    [InlineData("1.3.0", "1.2.0", false)]
    [InlineData("2.0.0", "1.2.0", false)]
    [InlineData("0.9.0", "1.0.0", false)]
    public void IsApiVersionCompatibleEnforcesMajorMatchAndMinorCeiling(
        string pluginApi,
        string hostApi,
        bool expectedCompatible)
    {
        Version pluginVersion = Version.Parse(pluginApi);
        Version hostVersion = Version.Parse(hostApi);

        bool actual = PluginArchiveValidator.IsApiVersionCompatible(pluginVersion, hostVersion);

        _ = actual.Should().Be(expectedCompatible);
    }

    #endregion IsApiVersionCompatible

    #region ExtractSafelyAsync

    [Theory]
    [Trait("Member", "ExtractSafelyAsync")]
    [InlineData("../evil.dll")]
    [InlineData("sub/../../evil.dll")]
    [InlineData("/rooted/evil.dll")]
    [InlineData(@"sub\evil.dll")]
    [InlineData("C:evil.dll")]
    public async Task ExtractSafelyAsyncRejectsZipSlipAndTraversalPaths(string maliciousEntryPath)
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using MemoryStream archiveStream = CreateZipWithEntries(
            ("plugin.json", CreateValidManifestJson(), 0),
            ("MyPlugin.dll", [0x4D, 0x5A], 0),
            (maliciousEntryPath, [0x01, 0x02], 0));

        string tempDir = CreateTempDir();
        try
        {
            PluginArchiveVerificationResult result = await PluginArchiveValidator.ExtractSafelyAsync(
                archiveStream,
                tempDir,
                PluginArchiveValidator.DefaultMaxArchiveBytes,
                ct);

            _ = result.IsValid.Should().BeFalse();
            _ = result.FailureReason.Should().NotBeNullOrWhiteSpace();
            _ = Directory.Exists(tempDir).Should().BeTrue();
            _ = Directory.GetFileSystemEntries(tempDir).Should().BeEmpty();
        }
        finally
        {
            DeleteDirectoryIfExists(tempDir);
        }
    }

    [Fact]
    [Trait("Member", "ExtractSafelyAsync")]
    public async Task ExtractSafelyAsyncRejectsUnixSymlinkEntries()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        const int unixSymlinkAttributes = unchecked((int)(0xA1FFu << 16));

        using MemoryStream archiveStream = CreateZipWithEntries(
            ("plugin.json", CreateValidManifestJson(), 0),
            ("MyPlugin.dll", [0x4D, 0x5A], 0),
            ("symlink-entry", Encoding.UTF8.GetBytes("/etc/passwd"), unixSymlinkAttributes));

        string tempDir = CreateTempDir();
        try
        {
            PluginArchiveVerificationResult result = await PluginArchiveValidator.ExtractSafelyAsync(
                archiveStream,
                tempDir,
                PluginArchiveValidator.DefaultMaxArchiveBytes,
                ct);

            _ = result.IsValid.Should().BeFalse();
            _ = result.FailureReason.Should().Contain("symbolic link");
        }
        finally
        {
            DeleteDirectoryIfExists(tempDir);
        }
    }

    [Fact]
    [Trait("Member", "ExtractSafelyAsync")]
    public async Task ExtractSafelyAsyncRejectsArchivesExceedingMaxArchiveBytes()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using MemoryStream archiveStream = CreateValidSamplePackage();

        string tempDir = CreateTempDir();
        try
        {
            PluginArchiveVerificationResult result = await PluginArchiveValidator.ExtractSafelyAsync(
                archiveStream,
                tempDir,
                maxArchiveBytes: 64,
                ct);

            _ = result.IsValid.Should().BeFalse();
            _ = result.FailureReason.Should().Contain("exceed");
        }
        finally
        {
            DeleteDirectoryIfExists(tempDir);
        }
    }

    [Theory]
    [Trait("Member", "ExtractSafelyAsync")]
    [InlineData("StreamActions.Abstractions.dll")]
    [InlineData("StreamActions.Web.Abstractions.dll")]
    [InlineData("StreamActions.Common.dll")]
    [InlineData("Microsoft.Extensions.Logging.Abstractions.dll")]
    [InlineData("Microsoft.AspNetCore.Http.dll")]
    [InlineData("System.Text.Json.dll")]
    public async Task ExtractSafelyAsyncRejectsHostSharedAssemblies(string blockedAssemblyName)
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using MemoryStream archiveStream = CreateZipWithEntries(
            ("plugin.json", CreateValidManifestJson(), 0),
            ("MyPlugin.dll", [0x4D, 0x5A], 0),
            ($"lib/{blockedAssemblyName}", [0x4D, 0x5A], 0));

        string tempDir = CreateTempDir();
        try
        {
            PluginArchiveVerificationResult result = await PluginArchiveValidator.ExtractSafelyAsync(
                archiveStream,
                tempDir,
                PluginArchiveValidator.DefaultMaxArchiveBytes,
                ct);

            _ = result.IsValid.Should().BeFalse();
            _ = result.FailureReason.Should().Contain("host-shared assembly");
        }
        finally
        {
            DeleteDirectoryIfExists(tempDir);
        }
    }

    [Fact]
    [Trait("Member", "ExtractSafelyAsync")]
    public async Task ExtractSafelyAsyncExtractsValidPackageAndComputesSha256()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using MemoryStream archiveStream = CreateValidSamplePackage();
        string expectedSha256 = Convert.ToHexStringLower(SHA256.HashData(archiveStream.ToArray()));

        string tempDir = CreateTempDir();
        try
        {
            PluginArchiveVerificationResult result = await PluginArchiveValidator.ExtractSafelyAsync(
                archiveStream,
                tempDir,
                PluginArchiveValidator.DefaultMaxArchiveBytes,
                ct);

            _ = result.IsValid.Should().BeTrue();
            _ = result.Sha256.Should().Be(expectedSha256);
            _ = result.Manifest.Should().NotBeNull();
            _ = result.Manifest!.Id.Should().Be("com.example.sample");
            _ = File.Exists(Path.Combine(tempDir, "plugin.json")).Should().BeTrue();
            _ = File.Exists(Path.Combine(tempDir, "MyPlugin.dll")).Should().BeTrue();
        }
        finally
        {
            DeleteDirectoryIfExists(tempDir);
        }
    }

    #endregion ExtractSafelyAsync

    #region ValidateAndVerifyPackageAsync

    [Fact]
    [Trait("Member", "ValidateAndVerifyPackageAsync")]
    public async Task ValidateAndVerifyPackageAsyncVerifiesSignedArchiveAndEnforcesPolicy()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using MemoryStream archiveStream = CreateValidSamplePackage();
        string archiveSha256 = Convert.ToHexStringLower(SHA256.HashData(archiveStream.ToArray()));

        PluginSignatureService sigService = new(new StubPqcCapabilities());
        PluginSigningKeyPair keyPair = sigService.GenerateKeyPair(PluginSignatureAlgorithms.Es384);
        PluginTrustedKey trustedKey = new(keyPair.KeyId, "publisher.example", PluginSignatureAlgorithms.Es384, keyPair.PublicKeyPem);

        PluginSignatureEnvelope envelope = sigService.CreateSignedEnvelope(
            "com.example.sample",
            "1.0.0",
            archiveSha256,
            [new PluginSigningCredential(keyPair.KeyId, PluginSignatureAlgorithms.Es384, keyPair.PrivateKeyPem)]);

        PluginArchiveValidator validator = new(sigService);
        SecurityBootstrapOptions securityOptions = new()
        {
            PluginSignaturePolicy = PluginSignaturePolicy.PreferPqcWithFallback,
        };

        PluginArchiveVerificationResult signedResult = await validator.ValidateAndVerifyPackageAsync(
            archiveStream,
            envelope,
            [trustedKey],
            securityOptions,
            hostApiVersion: new Version(1, 0, 0),
            cancellationToken: ct);

        _ = signedResult.IsValid.Should().BeTrue();
        _ = signedResult.IsUnsigned.Should().BeFalse();
        _ = signedResult.Sha256.Should().Be(archiveSha256);
        _ = signedResult.SignatureResult.Should().NotBeNull();
        _ = signedResult.SignatureResult!.UsedClassicalFallback.Should().BeTrue();

        // Unsigned archive fails when AllowUnsignedLocalPlugins is false.
        archiveStream.Position = 0;
        PluginArchiveVerificationResult unsignedRejected = await validator.ValidateAndVerifyPackageAsync(
            archiveStream,
            signatureEnvelope: null,
            trustedKeys: [trustedKey],
            securityOptions: securityOptions,
            cancellationToken: ct);

        _ = unsignedRejected.IsValid.Should().BeFalse();
        _ = unsignedRejected.IsUnsigned.Should().BeTrue();

        // Incompatible host API version fails.
        archiveStream.Position = 0;
        PluginArchiveVerificationResult incompatibleApi = await validator.ValidateAndVerifyPackageAsync(
            archiveStream,
            envelope,
            [trustedKey],
            securityOptions,
            hostApiVersion: new Version(2, 0, 0),
            cancellationToken: ct);

        _ = incompatibleApi.IsValid.Should().BeFalse();
        _ = incompatibleApi.FailureReason.Should().Contain("incompatible");
    }

    #endregion ValidateAndVerifyPackageAsync

    /// <summary>
    /// Creates a valid sample <c>.saplugin</c> ZIP stream.
    /// </summary>
    /// <returns>A seekable <see cref="MemoryStream"/> containing a valid plugin package.</returns>
    private static MemoryStream CreateValidSamplePackage() =>
        CreateZipWithEntries(
            ("plugin.json", CreateValidManifestJson(), 0),
            ("MyPlugin.dll", [0x4D, 0x5A, 0x90, 0x00], 0));

    /// <summary>
    /// Serializes a valid <c>plugin.json</c> manifest payload.
    /// </summary>
    /// <returns>UTF-8 JSON bytes.</returns>
    private static byte[] CreateValidManifestJson()
    {
        PluginPackageManifest manifest = new(
            Id: "com.example.sample",
            Name: "Sample Plugin",
            Version: "1.0.0",
            PluginApiVersion: "1.0.0",
            EntryAssembly: "MyPlugin.dll",
            Description: "Sample plugin for validation tests.",
            Author: "Example Publisher",
            License: "MIT");

        return JsonSerializer.SerializeToUtf8Bytes(manifest, _jsonOptions);
    }

    /// <summary>
    /// Builds an in-memory ZIP archive from raw entry names, byte payloads, and optional external attributes.
    /// </summary>
    /// <param name="entries">Entry tuples to write.</param>
    /// <returns>A seekable <see cref="MemoryStream"/> positioned at 0.</returns>
    private static MemoryStream CreateZipWithEntries(params (string FullName, byte[] Content, int ExternalAttributes)[] entries)
    {
        MemoryStream stream = new();
        using (ZipArchive archive = new(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach ((string fullName, byte[] content, int externalAttributes) in entries)
            {
                ZipArchiveEntry entry = archive.CreateEntry(fullName);
                if (externalAttributes != 0)
                {
                    entry.ExternalAttributes = externalAttributes;
                }

                using Stream entryStream = entry.Open();
                entryStream.Write(content, 0, content.Length);
            }
        }

        stream.Position = 0;
        return stream;
    }

    /// <summary>
    /// Creates an isolated temporary directory for extraction tests.
    /// </summary>
    /// <returns>The created directory path.</returns>
    private static string CreateTempDir()
    {
        string path = Path.Combine(Path.GetTempPath(), $"sa-plugin-test-{Guid.NewGuid():N}");
        _ = Directory.CreateDirectory(path);
        return path;
    }

    /// <summary>
    /// Best-effort deletion of a temporary test directory.
    /// </summary>
    /// <param name="path">The directory path.</param>
    private static void DeleteDirectoryIfExists(string path)
    {
        if (Directory.Exists(path))
        {
            Directory.Delete(path, recursive: true);
        }
    }

    /// <summary>
    /// Deterministic non-PQC capability stub for cross-OS archive verification tests.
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
}
