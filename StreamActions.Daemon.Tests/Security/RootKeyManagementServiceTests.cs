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
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.DataProtection.KeyManagement;
using Microsoft.AspNetCore.DataProtection.XmlEncryption;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using StreamActions.Core;
using StreamActions.Core.Configuration;
using StreamActions.Core.Entities.Configuration;
using StreamActions.Core.Security;
using StreamActions.Core.Workspaces;
using StreamActions.Daemon.Security;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json.Nodes;
using System.Xml.Linq;
using Xunit;

namespace StreamActions.Daemon.Tests.Security;

/// <summary>
/// Unit and integration tests for <see cref="RootKeyManagementService"/> covering DPAPI-only <c>.sarootkey</c> backup,
/// cross-mode/cross-OS restore, explicit zero-downtime root key rotation, in-flight decrypt fallback, and validation.
/// </summary>
public sealed class RootKeyManagementServiceTests
{
    #region BackupAndRestore

    /// <summary>
    /// Verifies that portable AES-256-GCM root key mode disallows <c>.sarootkey</c> backup while still allowing restore and rotation,
    /// and that legacy X.509 certificate mode disallows all root key management operations.
    /// </summary>
    [Fact]
    [Trait("Member", "BackupRootKeyAsync")]
    public async Task BackupRootKeyAsync_WhenPortableOrLegacyCert_EnforcesDpapiOnlyRule()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string tempDir = CreateTempDirectory();
        try
        {
            using TestHost portableHost = CreateHost(
                Path.Combine(tempDir, "portable"),
                useWindowsDpapi: false,
                pbkdf2Iterations: 10_000);

            _ = portableHost.ManagementService.CanBackupRootKey.Should().BeFalse();
            _ = portableHost.ManagementService.CanRestoreRootKey.Should().BeTrue();
            _ = portableHost.ManagementService.CanRotateRootKey.Should().BeTrue();

            Func<Task> portableBackup = () => portableHost.ManagementService.BackupRootKeyAsync("strong-passphrase-1234", ct);
            _ = await portableBackup.Should().ThrowAsync<InvalidOperationException>();

            // Legacy X.509 mode disallows backup, restore, and rotate.
            string pfxPath = Path.Combine(tempDir, "legacy.pfx");
            using (RSA rsa = RSA.Create(2048))
            {
                CertificateRequest req = new("CN=StreamActionsLegacy", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
                using X509Certificate2 cert = req.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(30));
                await File.WriteAllBytesAsync(pfxPath, cert.Export(X509ContentType.Pfx, "legacy-pass"), ct);
            }

            BootstrapOptions legacyBootstrap = new()
            {
                Paths = new PathBootstrapOptions
                {
                    DataDir = Path.Combine(tempDir, "legacy", "data"),
                    ConfigDir = Path.Combine(tempDir, "legacy", "config"),
                },
                DataProtection = new DataProtectionBootstrapOptions
                {
                    CertificatePath = pfxPath,
                    CertificatePassword = "legacy-pass",
                },
            };

            ServiceCollection legacyServices = new();
            _ = legacyServices.AddLogging();
            _ = legacyServices.AddStreamActionsCore(new Microsoft.Extensions.Configuration.ConfigurationBuilder().Build());
            _ = DataProtectionKeyRingConfigurator.Configure(legacyServices, legacyBootstrap);
            _ = legacyServices.AddSingleton<IRootKeyManagementService, RootKeyManagementService>();
            using ServiceProvider legacyProvider = legacyServices.BuildServiceProvider();
            IRootKeyManagementService legacyService = legacyProvider.GetRequiredService<IRootKeyManagementService>();

            _ = legacyService.CanBackupRootKey.Should().BeFalse();
            _ = legacyService.CanRestoreRootKey.Should().BeFalse();
            _ = legacyService.CanRotateRootKey.Should().BeFalse();

            Func<Task> legacyBackup = () => legacyService.BackupRootKeyAsync("strong-passphrase-1234", ct);
            _ = await legacyBackup.Should().ThrowAsync<InvalidOperationException>();

            Func<Task> legacyRotate = () => legacyService.RotateRootKeyAsync(ct);
            _ = await legacyRotate.Should().ThrowAsync<InvalidOperationException>();
        }
        finally
        {
            DeleteTempDirectory(tempDir);
        }
    }

    /// <summary>
    /// Verifies on Windows DPAPI mode that backing up a <c>.sarootkey</c> bundle records
    /// <see cref="InstanceSettings.DpapiRootKeyBackupFingerprint"/> and restores seamlessly onto a separate
    /// portable AES-256-GCM host where existing and newly rotated payloads decrypt without data loss.
    /// </summary>
    [Fact]
    [Trait("Member", "RestoreRootKeyAsync")]
    public async Task BackupAndRestore_OnWindowsDpapi_RestoresOntoSeparatePortableHostAndDecryptsExistingSecrets()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        CancellationToken ct = TestContext.Current.CancellationToken;
        string tempDir = CreateTempDirectory();
        try
        {
            string dpapiRoot = Path.Combine(tempDir, "windows-dpapi-host");
            using TestHost dpapiHost = CreateHost(dpapiRoot, useWindowsDpapi: true, pbkdf2Iterations: 10_000);

            _ = dpapiHost.ManagementService.CanBackupRootKey.Should().BeTrue();
            _ = dpapiHost.ManagementService.CanRestoreRootKey.Should().BeTrue();
            _ = dpapiHost.ManagementService.CanRotateRootKey.Should().BeTrue();

            IDataProtector dpapiProtector = dpapiHost.Provider.GetDataProtectionProvider().CreateProtector("StreamActions.Vault");
            string protectedSecret = dpapiProtector.Protect("oauth-refresh-token-value");
            string originalFingerprint = dpapiHost.CryptoPostureService.GetPosture().RootKeyFingerprint!;
            _ = originalFingerprint.Should().HaveLength(64);

            RootKeyBackupResult backup = await dpapiHost.ManagementService.BackupRootKeyAsync("correct-horse-battery-staple", ct);
            _ = backup.RootKeyFingerprint.Should().Be(originalFingerprint);
            _ = backup.BundleBytes.Length.Should().BeLessThanOrEqualTo(RootKeyManagementService.MaxBundleSizeBytes);
            _ = dpapiHost.SettingsService.Current.DpapiRootKeyBackupFingerprint.Should().Be(originalFingerprint);

            // Simulate cross-OS / cross-host migration: copy only keys/key-*.xml to a brand-new portable host.
            string portableRoot = Path.Combine(tempDir, "linux-portable-host");
            string portableKeysDir = Path.Combine(portableRoot, "data", "keys");
            _ = Directory.CreateDirectory(portableKeysDir);
            foreach (string keyFile in Directory.GetFiles(dpapiHost.KeyRingDir, "key-*.xml"))
            {
                File.Copy(keyFile, Path.Combine(portableKeysDir, Path.GetFileName(keyFile)), overwrite: true);
            }

            using (TestHost portableHostBeforeRestore = CreateHost(portableRoot, useWindowsDpapi: false, pbkdf2Iterations: 10_000))
            {
                RootKeyRestoreResult restoreResult = await portableHostBeforeRestore.ManagementService
                    .RestoreRootKeyAsync(backup.BundleBytes, "correct-horse-battery-staple", ct);

                _ = restoreResult.RequiresRestart.Should().BeTrue();
                _ = restoreResult.RootKeyFingerprint.Should().Be(originalFingerprint);
                _ = portableHostBeforeRestore.CryptoPostureService.GetPosture().RootKeyFingerprint.Should().Be(originalFingerprint);
            }

            // Fresh host restart using restored portable root key + copied key-*.xml decrypts pre-migration secret immediately.
            using TestHost restartedPortableHost = CreateHost(portableRoot, useWindowsDpapi: false, pbkdf2Iterations: 10_000);
            IDataProtector portableProtector = restartedPortableHost.Provider.GetDataProtectionProvider().CreateProtector("StreamActions.Vault");
            _ = portableProtector.Unprotect(protectedSecret).Should().Be("oauth-refresh-token-value");

            // Future rotation on the restored portable host also preserves pre-migration secret decryption.
            RootKeyRotationResult rotation = await restartedPortableHost.ManagementService.RotateRootKeyAsync(ct);
            _ = rotation.PreviousFingerprint.Should().Be(originalFingerprint);
            _ = rotation.NewFingerprint.Should().NotBe(originalFingerprint);
            _ = rotation.ReEncryptedKeyCount.Should().BeGreaterThan(0);
            _ = portableProtector.Unprotect(protectedSecret).Should().Be("oauth-refresh-token-value");
        }
        finally
        {
            DeleteTempDirectory(tempDir);
        }
    }

    /// <summary>
    /// Verifies that the production constructor defaults to 600,000 PBKDF2-HMAC-SHA512 iterations
    /// and rejects bundles whose iteration count is below the production floor or malformed/tampered/oversized.
    /// </summary>
    [Fact]
    [Trait("Member", "RestoreRootKeyAsync")]
    public async Task BackupAndRestore_ValidatesPassphraseIterationsTamperingAndSizeLimits()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        CancellationToken ct = TestContext.Current.CancellationToken;
        string tempDir = CreateTempDirectory();
        try
        {
            using TestHost dpapiHost = CreateHost(
                Path.Combine(tempDir, "prod-iter"),
                useWindowsDpapi: true,
                pbkdf2Iterations: null);

            // Weak passphrase (< 12 chars) rejected.
            Func<Task> weakAct = () => dpapiHost.ManagementService.BackupRootKeyAsync("short-pass", ct);
            _ = await weakAct.Should().ThrowAsync<ArgumentException>();

            // Production default is 600,000 PBKDF2 iterations.
            RootKeyBackupResult prodBackup = await dpapiHost.ManagementService.BackupRootKeyAsync("production-passphrase-1234", ct);
            JsonNode? envelope = JsonNode.Parse(prodBackup.BundleBytes);
            _ = envelope!["iterations"]!.GetValue<int>().Should().Be(600_000);
            _ = envelope["kdf"]!.GetValue<string>().Should().Be("PBKDF2-SHA512");
            _ = envelope["cipher"]!.GetValue<string>().Should().Be("AES-256-GCM");

            // Wrong passphrase fails with CryptographicException.
            Func<Task> wrongPassAct = () => dpapiHost.ManagementService.RestoreRootKeyAsync(
                prodBackup.BundleBytes,
                "wrong-passphrase-1234",
                ct);
            _ = await wrongPassAct.Should().ThrowAsync<CryptographicException>();

            // Tampered ciphertext fails authentication tag verification.
            JsonNode tampered = JsonNode.Parse(prodBackup.BundleBytes)!;
            byte[] cipherBytes = Convert.FromBase64String(tampered["ciphertextBase64"]!.GetValue<string>());
            cipherBytes[0] ^= 0xFF;
            tampered["ciphertextBase64"] = Convert.ToBase64String(cipherBytes);
            byte[] tamperedBytes = Encoding.UTF8.GetBytes(tampered.ToJsonString());
            Func<Task> tamperAct = () => dpapiHost.ManagementService.RestoreRootKeyAsync(
                tamperedBytes,
                "production-passphrase-1234",
                ct);
            _ = await tamperAct.Should().ThrowAsync<CryptographicException>();

            // Downgraded iterations (< 600,000 on production instance) rejected.
            JsonNode downgraded = JsonNode.Parse(prodBackup.BundleBytes)!;
            downgraded["iterations"] = 10_000;
            byte[] downgradedBytes = Encoding.UTF8.GetBytes(downgraded.ToJsonString());
            Func<Task> downgradeAct = () => dpapiHost.ManagementService.RestoreRootKeyAsync(
                downgradedBytes,
                "production-passphrase-1234",
                ct);
            _ = await downgradeAct.Should().ThrowAsync<InvalidDataException>();

            // Oversized (> 64 KiB) bundle rejected.
            byte[] oversized = new byte[RootKeyManagementService.MaxBundleSizeBytes + 1];
            Func<Task> oversizedAct = () => dpapiHost.ManagementService.RestoreRootKeyAsync(
                oversized,
                "production-passphrase-1234",
                ct);
            _ = await oversizedAct.Should().ThrowAsync<InvalidDataException>();
        }
        finally
        {
            DeleteTempDirectory(tempDir);
        }
    }

    #endregion

    #region RotateRootKeyAsync

    /// <summary>
    /// Verifies explicit crash-safe, zero-downtime root key rotation in portable mode (and Windows DPAPI mode when on Windows):
    /// updates the live fingerprint, resets <see cref="InstanceSettings.DpapiRootKeyBackupFingerprint"/>,
    /// re-encrypts persisted <c>key-*.xml</c> files so the retired root key can no longer decrypt them,
    /// and preserves seamless decryption of pre-rotation ciphertexts on both the live host and a cold-restarted host.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    [Trait("Member", "RotateRootKeyAsync")]
    public async Task RotateRootKeyAsync_ReEncryptsKeyRingUpdatesFingerprintResetsBackupStatusAndDecryptsPreRotationSecrets(
        bool useWindowsDpapi)
    {
        if (useWindowsDpapi && !OperatingSystem.IsWindows())
        {
            return;
        }

        CancellationToken ct = TestContext.Current.CancellationToken;
        string tempDir = CreateTempDirectory();
        try
        {
            string hostRoot = Path.Combine(tempDir, useWindowsDpapi ? "dpapi-rotate" : "portable-rotate");
            using TestHost liveHost = CreateHost(hostRoot, useWindowsDpapi, pbkdf2Iterations: 10_000);

            IDataProtector liveProtector = liveHost.Provider.GetDataProtectionProvider().CreateProtector("StreamActions.RotateTest");
            string preRotationCiphertext = liveProtector.Protect("pre-rotation-secret");

            string oldFingerprint = liveHost.CryptoPostureService.GetPosture().RootKeyFingerprint!;
            byte[] oldRootKeyBytes = new byte[DataProtectionRootKeyStore.KeySizeBytes];
            liveHost.KeyStore.CopyKeyBytes(oldRootKeyBytes);

            if (useWindowsDpapi)
            {
                _ = await liveHost.ManagementService.BackupRootKeyAsync("rotate-test-passphrase-1", ct);
                _ = liveHost.SettingsService.Current.DpapiRootKeyBackupFingerprint.Should().Be(oldFingerprint);
            }
            else
            {
                liveHost.SettingsService.Current.DpapiRootKeyBackupFingerprint = oldFingerprint;
            }

            RootKeyRotationResult result = await liveHost.ManagementService.RotateRootKeyAsync(ct);

            _ = result.PreviousFingerprint.Should().Be(oldFingerprint);
            _ = result.NewFingerprint.Should().NotBe(oldFingerprint);
            _ = result.NewFingerprint.Should().HaveLength(64);
            _ = result.ReEncryptedKeyCount.Should().BeGreaterThan(0);

            // Live CryptoPostureService reflects new fingerprint immediately, and DPAPI backup status resets to null.
            _ = liveHost.CryptoPostureService.GetPosture().RootKeyFingerprint.Should().Be(result.NewFingerprint);
            _ = liveHost.SettingsService.Current.DpapiRootKeyBackupFingerprint.Should().BeNull();
            _ = File.Exists($"{liveHost.KeyStore.RootKeyPath}.previous").Should().BeFalse();
            _ = File.Exists($"{liveHost.KeyStore.RootKeyPath}.rotating").Should().BeFalse();

            // Live host continues decrypting pre-rotation ciphertext and encrypting new ciphertexts with zero downtime.
            _ = liveProtector.Unprotect(preRotationCiphertext).Should().Be("pre-rotation-secret");
            string postRotationCiphertext = liveProtector.Protect("post-rotation-secret");
            _ = liveProtector.Unprotect(postRotationCiphertext).Should().Be("post-rotation-secret");

            // Persisted key-*.xml on disk cannot be decrypted by the retired old root key.
            string oldKeyPath = Path.Combine(tempDir, "old-root.key");
            await File.WriteAllTextAsync(oldKeyPath, Convert.ToBase64String(oldRootKeyBytes), ct);
            using (DataProtectionRootKeyStore oldKeyStore = new(oldKeyPath))
            {
                ServiceCollection oldDecryptServices = new();
                _ = oldDecryptServices.AddSingleton(oldKeyStore);
                using ServiceProvider oldDecryptProvider = oldDecryptServices.BuildServiceProvider();
                Aes256GcmXmlDecryptor oldDecryptor = new(oldDecryptProvider);

                string[] keyFiles = Directory.GetFiles(liveHost.KeyRingDir, "key-*.xml");
                _ = keyFiles.Should().NotBeEmpty();
                XDocument keyDoc = XDocument.Load(keyFiles[0]);
                XElement encryptedElement = keyDoc.Descendants("aes256GcmEncryptedKey").First();

                Action oldKeyDecryptAct = () => _ = oldDecryptor.Decrypt(encryptedElement);
                _ = oldKeyDecryptAct.Should().Throw<AuthenticationTagMismatchException>();
            }

            // Brand-new host cold-booted with the rotated root key + KeyRingDir decrypts both secrets seamlessly.
            using TestHost restartedHost = CreateHost(hostRoot, useWindowsDpapi, pbkdf2Iterations: 10_000);
            _ = restartedHost.CryptoPostureService.GetPosture().RootKeyFingerprint.Should().Be(result.NewFingerprint);
            IDataProtector restartedProtector = restartedHost.Provider.GetDataProtectionProvider().CreateProtector("StreamActions.RotateTest");
            _ = restartedProtector.Unprotect(preRotationCiphertext).Should().Be("pre-rotation-secret");
            _ = restartedProtector.Unprotect(postRotationCiphertext).Should().Be("post-rotation-secret");
        }
        finally
        {
            DeleteTempDirectory(tempDir);
        }
    }

    /// <summary>
    /// Verifies that <see cref="Aes256GcmXmlDecryptor"/> transparently falls back to the transient previous root key
    /// during an active rotation window and stops doing so after <see cref="DataProtectionRootKeyStore.CompleteRotationCleanup"/>.
    /// </summary>
    [Fact]
    [Trait("Member", "RotateRootKeyAsync")]
    public void Aes256GcmXmlDecryptor_DuringRotationWindow_FallsBackToPreviousKeyUntilCleanup()
    {
        string tempDir = CreateTempDirectory();
        try
        {
            string rootKeyPath = Path.Combine(tempDir, "root.key");
            using DataProtectionRootKeyStore keyStore = new(rootKeyPath);
            ServiceCollection services = new();
            _ = services.AddSingleton(keyStore);
            using ServiceProvider sp = services.BuildServiceProvider();

            Aes256GcmXmlEncryptor encryptor = new(keyStore);
            Aes256GcmXmlDecryptor decryptor = new(sp);

            XElement plaintext = new("masterKey", new XElement("value", "before-rotation"));
            EncryptedXmlInfo encryptedWithOldKey = encryptor.Encrypt(plaintext);

            byte[] nextKey = RandomNumberGenerator.GetBytes(DataProtectionRootKeyStore.KeySizeBytes);
            _ = keyStore.ReplaceKey(nextKey, retainPreviousForInFlightDecrypt: true);

            // In-flight decrypt of XML encrypted with old key succeeds during rotation window.
            XElement decryptedDuringWindow = decryptor.Decrypt(encryptedWithOldKey.EncryptedElement);
            _ = XNode.DeepEquals(plaintext, decryptedDuringWindow).Should().BeTrue();

            // After cleanup, old key is zeroed and old XML no longer decrypts under the rotated root key.
            keyStore.CompleteRotationCleanup();
            Action afterCleanupAct = () => _ = decryptor.Decrypt(encryptedWithOldKey.EncryptedElement);
            _ = afterCleanupAct.Should().Throw<AuthenticationTagMismatchException>();
        }
        finally
        {
            DeleteTempDirectory(tempDir);
        }
    }

    #endregion

    /// <summary>
    /// Creates an isolated test host wired with Data Protection, <see cref="CryptoPostureService"/>,
    /// <see cref="StubInstanceSettingsService"/>, and <see cref="RootKeyManagementService"/>.
    /// </summary>
    private static TestHost CreateHost(string hostRootDir, bool useWindowsDpapi, int? pbkdf2Iterations)
    {
        string dataDir = Path.Combine(hostRootDir, "data");
        string configDir = Path.Combine(hostRootDir, "config");
        string keyRingDir = Path.Combine(dataDir, "keys");
        _ = Directory.CreateDirectory(dataDir);
        _ = Directory.CreateDirectory(configDir);
        _ = Directory.CreateDirectory(keyRingDir);

        BootstrapOptions bootstrap = new()
        {
            Paths = new PathBootstrapOptions { DataDir = dataDir, ConfigDir = configDir },
            DataProtection = new DataProtectionBootstrapOptions
            {
                KeyRingDir = keyRingDir,
                UseWindowsDpapi = useWindowsDpapi,
            },
        };

        StubInstanceSettingsService settingsService = new();
        FakeTimeProvider timeProvider = new(new DateTimeOffset(2026, 12, 14, 0, 0, 0, TimeSpan.Zero));
        ServiceCollection services = new();
        _ = services.AddLogging();
        _ = services.AddStreamActionsCore(new Microsoft.Extensions.Configuration.ConfigurationBuilder().Build());
        _ = services.AddSingleton<TimeProvider>(timeProvider);
        _ = services.AddSingleton<IInstanceSettingsService>(settingsService);
        _ = DataProtectionKeyRingConfigurator.Configure(services, bootstrap);

        _ = pbkdf2Iterations.HasValue
            ? services.AddSingleton<IRootKeyManagementService>(sp => new RootKeyManagementService(
                sp.GetRequiredService<CryptoPostureOptions>(),
                sp.GetRequiredService<IKeyManager>(),
                sp.GetRequiredService<IOptions<KeyManagementOptions>>(),
                sp.GetRequiredService<DataProtectionKeyRingLocation>(),
                sp.GetRequiredService<TimeProvider>(),
                NullLogger<RootKeyManagementService>.Instance,
                sp.GetService<DataProtectionRootKeyStore>(),
                sp.GetService<IInstanceSettingsService>(),
                pbkdf2Iterations.Value))
            : services.AddSingleton<IRootKeyManagementService, RootKeyManagementService>();

        ServiceProvider provider = services.BuildServiceProvider();
        return new TestHost(
            provider,
            keyRingDir,
            settingsService,
            provider.GetRequiredService<DataProtectionRootKeyStore>(),
            provider.GetRequiredService<ICryptoPostureService>(),
            provider.GetRequiredService<IRootKeyManagementService>());
    }

    /// <summary>
    /// Creates an isolated temporary directory for test artifacts.
    /// </summary>
    private static string CreateTempDirectory()
    {
        string path = Path.Combine(Path.GetTempPath(), $"sa-rk-test-{Guid.NewGuid():N}");
        _ = Directory.CreateDirectory(path);
        return path;
    }

    /// <summary>
    /// Deletes a temporary directory when present.
    /// </summary>
    private static void DeleteTempDirectory(string path)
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

    /// <summary>
    /// Disposable container holding a constructed test host service provider and resolved security services.
    /// </summary>
    private sealed record TestHost(
        ServiceProvider Provider,
        string KeyRingDir,
        StubInstanceSettingsService SettingsService,
        DataProtectionRootKeyStore KeyStore,
        ICryptoPostureService CryptoPostureService,
        IRootKeyManagementService ManagementService) : IDisposable
    {
        /// <inheritdoc />
        public void Dispose() => this.Provider.Dispose();
    }

    /// <summary>
    /// In-memory <see cref="IInstanceSettingsService"/> stub for verifying DPAPI backup fingerprint updates and rotation resets.
    /// </summary>
    private sealed class StubInstanceSettingsService : IInstanceSettingsService
    {
        /// <summary>
        /// Gets the current settings snapshot.
        /// </summary>
        public InstanceSettings Current { get; } = new();

        /// <inheritdoc />
        public event EventHandler<InstanceSettingsChangedEventArgs>? SettingsChanged;

        /// <inheritdoc />
        public ValueTask<InstanceSettings> GetAsync(CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this.Current);

        /// <inheritdoc />
        public ValueTask UpdateAsync(InstanceSettings settings, CancellationToken cancellationToken = default)
        {
            this.Current.DpapiRootKeyBackupFingerprint = settings.DpapiRootKeyBackupFingerprint;
            this.SettingsChanged?.Invoke(this, new InstanceSettingsChangedEventArgs(this.Current));
            return ValueTask.CompletedTask;
        }
    }
}
