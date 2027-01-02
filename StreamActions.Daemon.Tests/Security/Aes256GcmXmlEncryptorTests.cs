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
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.DataProtection.KeyManagement;
using Microsoft.AspNetCore.DataProtection.Repositories;
using Microsoft.AspNetCore.DataProtection.XmlEncryption;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using StreamActions.Core.Configuration;
using StreamActions.Core.Security;
using StreamActions.Daemon.Security;
using System.Runtime.CompilerServices;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Security.Principal;
using System.Xml.Linq;
using Xunit;

namespace StreamActions.Daemon.Tests.Security;

/// <summary>
/// Unit and integration tests for <see cref="DataProtectionRootKeyStore"/>, <see cref="Aes256GcmXmlEncryptor"/>,
/// <see cref="Aes256GcmXmlDecryptor"/>, and <see cref="DataProtectionKeyRingConfigurator"/>.
/// </summary>
public sealed class Aes256GcmXmlEncryptorTests
{
    #region EncryptAndDecrypt

    /// <summary>
    /// Verifies that <see cref="Aes256GcmXmlEncryptor"/> and <see cref="Aes256GcmXmlDecryptor"/> round-trip XML elements
    /// while generating a fresh salt and nonce for every encryption call.
    /// </summary>
    [Fact]
    [Trait("Member", "EncryptAndDecrypt")]
    public void EncryptAndDecrypt_RoundTrip_PreservesXmlAndUsesUniqueSaltAndNonce()
    {
        string tempDir = CreateTempDirectory();
        try
        {
            string rootKeyPath = Path.Combine(tempDir, "root.key");
            using DataProtectionRootKeyStore keyStore = new(rootKeyPath);
            using ServiceProvider services = BuildDecryptorServiceProvider(keyStore);

            Aes256GcmXmlEncryptor encryptor = new(keyStore);
            Aes256GcmXmlDecryptor decryptor = new(services);

            XElement plaintext = new(
                "masterKey",
                new XAttribute("requiresEncryption", "true"),
                new XElement("value", Convert.ToBase64String(RandomNumberGenerator.GetBytes(64))));

            EncryptedXmlInfo first = encryptor.Encrypt(plaintext);
            EncryptedXmlInfo second = encryptor.Encrypt(plaintext);

            _ = first.DecryptorType.Should().Be<Aes256GcmXmlDecryptor>();
            _ = first.EncryptedElement.Name.LocalName.Should().Be("aes256GcmEncryptedKey");
            _ = first.EncryptedElement.Attribute("version")?.Value.Should().Be("1");

            _ = first.EncryptedElement.Element("salt")!.Value.Should().NotBe(second.EncryptedElement.Element("salt")!.Value);
            _ = first.EncryptedElement.Element("nonce")!.Value.Should().NotBe(second.EncryptedElement.Element("nonce")!.Value);

            XElement decryptedFirst = decryptor.Decrypt(first.EncryptedElement);
            XElement decryptedSecond = decryptor.Decrypt(second.EncryptedElement);

            _ = XNode.DeepEquals(plaintext, decryptedFirst).Should().BeTrue();
            _ = XNode.DeepEquals(plaintext, decryptedSecond).Should().BeTrue();
        }
        finally
        {
            DeleteTempDirectory(tempDir);
        }
    }

    /// <summary>
    /// Verifies that tampering with ciphertext, tag, salt, or version causes decryption to fail with a cryptographic exception.
    /// </summary>
    [Fact]
    [Trait("Member", "EncryptAndDecrypt")]
    public void Decrypt_WhenCiphertextTagSaltOrVersionTampered_ThrowsCryptographicException()
    {
        string tempDir = CreateTempDirectory();
        try
        {
            string rootKeyPath = Path.Combine(tempDir, "root.key");
            using DataProtectionRootKeyStore keyStore = new(rootKeyPath);
            using ServiceProvider services = BuildDecryptorServiceProvider(keyStore);

            Aes256GcmXmlEncryptor encryptor = new(keyStore);
            Aes256GcmXmlDecryptor decryptor = new(services);

            XElement plaintext = new("secretKey", new XElement("data", "sensitive-key-material"));
            EncryptedXmlInfo encrypted = encryptor.Encrypt(plaintext);

            // Tamper ciphertext.
            XElement tamperedCiphertext = new(encrypted.EncryptedElement);
            byte[] cipherBytes = Convert.FromBase64String(tamperedCiphertext.Element("ciphertext")!.Value);
            cipherBytes[0] ^= 0xFF;
            tamperedCiphertext.Element("ciphertext")!.Value = Convert.ToBase64String(cipherBytes);
            Action tamperCipherAct = () => _ = decryptor.Decrypt(tamperedCiphertext);
            _ = tamperCipherAct.Should().Throw<AuthenticationTagMismatchException>();

            // Tamper tag.
            XElement tamperedTag = new(encrypted.EncryptedElement);
            byte[] tagBytes = Convert.FromBase64String(tamperedTag.Element("tag")!.Value);
            tagBytes[0] ^= 0xFF;
            tamperedTag.Element("tag")!.Value = Convert.ToBase64String(tagBytes);
            Action tamperTagAct = () => _ = decryptor.Decrypt(tamperedTag);
            _ = tamperTagAct.Should().Throw<AuthenticationTagMismatchException>();

            // Tamper salt.
            XElement tamperedSalt = new(encrypted.EncryptedElement);
            byte[] saltBytes = Convert.FromBase64String(tamperedSalt.Element("salt")!.Value);
            saltBytes[0] ^= 0xFF;
            tamperedSalt.Element("salt")!.Value = Convert.ToBase64String(saltBytes);
            Action tamperSaltAct = () => _ = decryptor.Decrypt(tamperedSalt);
            _ = tamperSaltAct.Should().Throw<AuthenticationTagMismatchException>();

            // Tamper version.
            XElement tamperedVersion = new(encrypted.EncryptedElement);
            tamperedVersion.SetAttributeValue("version", "2");
            Action tamperVersionAct = () => _ = decryptor.Decrypt(tamperedVersion);
            _ = tamperVersionAct.Should().Throw<CryptographicException>();
        }
        finally
        {
            DeleteTempDirectory(tempDir);
        }
    }

    #endregion

    #region DataProtectionRootKeyStore

    /// <summary>
    /// Verifies that <see cref="DataProtectionRootKeyStore"/> auto-creates a 32-byte key file, reloads the same key,
    /// rejects invalid key lengths, zeroes key material on disposal, and enforces Unix <c>0600</c>/<c>0700</c> modes on non-Windows.
    /// </summary>
    [Fact]
    [Trait("Member", "DataProtectionRootKeyStore")]
    public void RootKeyStore_AutoCreatesReloadsValidatesAndAppliesUnixPermissions()
    {
        string tempDir = CreateTempDirectory();
        try
        {
            string keyDir = Path.Combine(tempDir, "secrets");
            string rootKeyPath = Path.Combine(keyDir, "dataprotection-root.key");

            byte[] createdKeyCopy = new byte[DataProtectionRootKeyStore.KeySizeBytes];
            string createdFingerprint;
            using (DataProtectionRootKeyStore firstStore = new(rootKeyPath))
            {
                _ = File.Exists(rootKeyPath).Should().BeTrue();
                firstStore.CopyKeyBytes(createdKeyCopy);
                _ = createdKeyCopy.Should().HaveCount(32);
                createdFingerprint = firstStore.GetRootKeyFingerprint();
                _ = createdFingerprint.Should().HaveLength(64);
                _ = createdFingerprint.Should().MatchRegex("^[0-9a-f]{64}$");

                if (!OperatingSystem.IsWindows())
                {
                    UnixFileMode expectedFileMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
                    UnixFileMode expectedDirMode = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;
                    _ = File.GetUnixFileMode(rootKeyPath).Should().Be(expectedFileMode);
                    _ = File.GetUnixFileMode(keyDir).Should().Be(expectedDirMode);
                }
                else
                {
                    AssertRestrictiveWindowsAcl(new FileInfo(rootKeyPath).GetAccessControl());
                    AssertRestrictiveWindowsAcl(new DirectoryInfo(keyDir).GetAccessControl());
                }
            }

            using (DataProtectionRootKeyStore reloadedStore = new(rootKeyPath))
            {
                byte[] reloadedCopy = new byte[DataProtectionRootKeyStore.KeySizeBytes];
                reloadedStore.CopyKeyBytes(reloadedCopy);
                _ = reloadedCopy.Should().Equal(createdKeyCopy);
                _ = reloadedStore.GetRootKeyFingerprint().Should().Be(createdFingerprint);
            }

            DataProtectionRootKeyStore disposedStore = new(rootKeyPath);
            disposedStore.Dispose();
            byte[] disposeTarget = new byte[DataProtectionRootKeyStore.KeySizeBytes];
            Action accessAfterDispose = () => disposedStore.CopyKeyBytes(disposeTarget);
            _ = accessAfterDispose.Should().Throw<ObjectDisposedException>();

            if (OperatingSystem.IsWindows())
            {
                string dpapiRootPath = Path.Combine(keyDir, DataProtectionKeyRingConfigurator.DefaultDpapiRootKeyFileName);
                byte[] dpapiKeyCopy = new byte[DataProtectionRootKeyStore.KeySizeBytes];
                string dpapiFingerprint;

                using (DataProtectionRootKeyStore dpapiStore = new(dpapiRootPath, isDpapiProtected: true))
                {
                    _ = dpapiStore.IsDpapiProtected.Should().BeTrue();
                    _ = File.Exists(dpapiRootPath).Should().BeTrue();
                    _ = File.ReadAllText(dpapiRootPath).Should().Contain("<dpapiRootKey version=\"1\">");
                    dpapiStore.CopyKeyBytes(dpapiKeyCopy);
                    dpapiFingerprint = dpapiStore.GetRootKeyFingerprint();
                    AssertRestrictiveWindowsAcl(new FileInfo(dpapiRootPath).GetAccessControl());
                }

                using DataProtectionRootKeyStore reloadedDpapiStore = new(dpapiRootPath, isDpapiProtected: true);
                byte[] reloadedDpapiCopy = new byte[DataProtectionRootKeyStore.KeySizeBytes];
                reloadedDpapiStore.CopyKeyBytes(reloadedDpapiCopy);
                _ = reloadedDpapiCopy.Should().Equal(dpapiKeyCopy);
                _ = reloadedDpapiStore.GetRootKeyFingerprint().Should().Be(dpapiFingerprint);
            }
            else
            {
                Action nonWindowsDpapiAct = () =>
                {
                    using DataProtectionRootKeyStore _ = new(Path.Combine(keyDir, "dpapi.xml"), isDpapiProtected: true);
                };
                _ = nonWindowsDpapiAct.Should().Throw<PlatformNotSupportedException>();
            }

            string badLengthPath = Path.Combine(tempDir, "short.key");
            File.WriteAllText(badLengthPath, Convert.ToBase64String(RandomNumberGenerator.GetBytes(16)));
            Action badLengthAct = () =>
            {
                using DataProtectionRootKeyStore _ = new(badLengthPath);
            };
            _ = badLengthAct.Should().Throw<CryptographicException>();
        }
        finally
        {
            DeleteTempDirectory(tempDir);
        }
    }

    #endregion

    #region EnsureRestrictedDirectory

    /// <summary>
    /// Verifies that <see cref="DataProtectionRootKeyStore.EnsureRestrictedDirectory(string?, bool, Action{string, UnixFileMode}?, ILogger?)"/>
    /// logs a warning and continues when setting Unix <c>0700</c> permissions on a pre-existing directory raises <see cref="UnauthorizedAccessException"/>.
    /// </summary>
    [Fact]
    [Trait("Member", "EnsureRestrictedDirectory")]
    public void EnsureRestrictedDirectory_WhenExistingUnixDirectoryThrowsUnauthorizedAccess_LogsWarningAndDoesNotThrow()
    {
        string tempDir = CreateTempDirectory();
        try
        {
            string existingDir = Path.Combine(tempDir, "bind-mount");
            _ = Directory.CreateDirectory(existingDir);

            UnauthorizedAccessException permissionError = new("Operation not permitted");
            RecordingLogger logger = new();

            Action act = () => DataProtectionRootKeyStore.EnsureRestrictedDirectory(
                existingDir,
                isWindows: false,
                setUnixFileMode: (_, _) => throw permissionError,
                logger: logger);

            _ = act.Should().NotThrow();
            RecordedLogEntry entry = logger.Entries.Should().ContainSingle().Subject;
            _ = entry.LogLevel.Should().Be(LogLevel.Warning);
            _ = entry.Message.Should().Contain(existingDir);
            _ = entry.Exception.Should().BeSameAs(permissionError);
        }
        finally
        {
            DeleteTempDirectory(tempDir);
        }
    }

    /// <summary>
    /// Verifies that <see cref="DataProtectionRootKeyStore.EnsureRestrictedDirectory(string?, bool, Action{string, UnixFileMode}?, ILogger?)"/>
    /// propagates <see cref="UnauthorizedAccessException"/> when setting Unix <c>0700</c> permissions on a newly created directory fails.
    /// </summary>
    [Fact]
    [Trait("Member", "EnsureRestrictedDirectory")]
    public void EnsureRestrictedDirectory_WhenNewUnixDirectoryThrowsUnauthorizedAccess_Throws()
    {
        string tempDir = CreateTempDirectory();
        try
        {
            string newDir = Path.Combine(tempDir, "new-secrets");
            RecordingLogger logger = new();

            Action act = () => DataProtectionRootKeyStore.EnsureRestrictedDirectory(
                newDir,
                isWindows: false,
                setUnixFileMode: (_, _) => throw new UnauthorizedAccessException("Operation not permitted"),
                logger: logger);

            _ = act.Should().Throw<UnauthorizedAccessException>();
            _ = logger.Entries.Should().BeEmpty();
        }
        finally
        {
            DeleteTempDirectory(tempDir);
        }
    }

    /// <summary>
    /// Verifies that <see cref="DataProtectionRootKeyStore.EnsureRestrictedDirectory(string?, bool, Action{string, UnixFileMode}?, ILogger?)"/>
    /// still applies Unix <c>0700</c> permissions to a pre-existing directory when the caller owns it and emits no warning.
    /// </summary>
    [Fact]
    [Trait("Member", "EnsureRestrictedDirectory")]
    public void EnsureRestrictedDirectory_WhenExistingUnixDirectoryAllowsChmod_AppliesOwnerOnlyMode()
    {
        string tempDir = CreateTempDirectory();
        try
        {
            string existingDir = Path.Combine(tempDir, "owned-secrets");
            _ = Directory.CreateDirectory(existingDir);

            string? appliedPath = null;
            UnixFileMode? appliedMode = null;
            RecordingLogger logger = new();

            DataProtectionRootKeyStore.EnsureRestrictedDirectory(
                existingDir,
                isWindows: false,
                setUnixFileMode: (path, mode) =>
                {
                    appliedPath = path;
                    appliedMode = mode;
                },
                logger: logger);

            _ = appliedPath.Should().Be(existingDir);
            _ = appliedMode.Should().Be(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            _ = logger.Entries.Should().BeEmpty();
        }
        finally
        {
            DeleteTempDirectory(tempDir);
        }
    }

    #endregion

    #region AddDataProtectionIntegration

    /// <summary>
    /// Verifies end-to-end ASP.NET Core Data Protection persistence with <see cref="Aes256GcmXmlEncryptor"/>,
    /// including seamless reading of pre-existing unencrypted key files alongside newly AES-256-GCM encrypted keys.
    /// </summary>
    [Fact]
    [Trait("Member", "AddDataProtectionIntegration")]
    public void AddDataProtection_EndToEnd_ReadsPreExistingUnencryptedKeyAlongsideAes256GcmEncryptedKeys()
    {
        string tempDir = CreateTempDirectory();
        try
        {
            string keyRingDir = Path.Combine(tempDir, "keys");
            string rootKeyPath = Path.Combine(tempDir, "config", "dataprotection-root.key");
            _ = Directory.CreateDirectory(keyRingDir);

            // Phase 1: Create an unencrypted legacy key and protect a payload.
            string legacyProtected;
            ServiceCollection legacyServices = new();
            _ = legacyServices.AddDataProtection()
                .SetApplicationName("StreamActions")
                .PersistKeysToFileSystem(new DirectoryInfo(keyRingDir));

            using (ServiceProvider legacyProvider = legacyServices.BuildServiceProvider())
            {
                IDataProtector protector = legacyProvider.GetDataProtectionProvider().CreateProtector("test-purpose");
                legacyProtected = protector.Protect("legacy-unencrypted-payload");
            }

            string[] initialKeyFiles = Directory.GetFiles(keyRingDir, "key-*.xml");
            _ = initialKeyFiles.Should().ContainSingle();
            _ = File.ReadAllText(initialKeyFiles[0]).Should().NotContain("aes256GcmEncryptedKey");

            // Phase 2: Enable AES-256-GCM key-ring encryption, unprotect the legacy payload, and create a new encrypted key.
            BootstrapOptions bootstrap = new()
            {
                Paths = new PathBootstrapOptions { DataDir = tempDir, ConfigDir = Path.Combine(tempDir, "config") },
                DataProtection = new DataProtectionBootstrapOptions
                {
                    KeyRingDir = keyRingDir,
                    RootKeyPath = rootKeyPath,
                },
            };

            string gcmProtected;
            ServiceCollection encryptedServices = new();
            _ = DataProtectionKeyRingConfigurator.Configure(encryptedServices, bootstrap);

            using (ServiceProvider encryptedProvider = encryptedServices.BuildServiceProvider())
            {
                IDataProtector protector = encryptedProvider.GetDataProtectionProvider().CreateProtector("test-purpose");
                _ = protector.Unprotect(legacyProtected).Should().Be("legacy-unencrypted-payload");

                IKeyManager keyManager = encryptedProvider.GetRequiredService<IKeyManager>();
                DateTimeOffset now = DateTimeOffset.UtcNow;
                IKey newKey = keyManager.CreateNewKey(now.AddMinutes(-1), now.AddDays(90));
                _ = newKey.Should().NotBeNull();

                gcmProtected = protector.Protect("aes256-gcm-protected-payload");
            }

            string[] allKeyFiles = Directory.GetFiles(keyRingDir, "key-*.xml");
            _ = allKeyFiles.Should().HaveCount(2);
            _ = allKeyFiles.Select(File.ReadAllText).Should().Contain(static xml =>
                xml.Contains("<aes256GcmEncryptedKey", StringComparison.Ordinal)
                && !xml.Contains("<masterKey", StringComparison.Ordinal));

            // Phase 3: Cold-reload into a fresh ServiceProvider and verify both legacy and encrypted keys decrypt.
            ServiceCollection reloadedServices = new();
            _ = DataProtectionKeyRingConfigurator.Configure(reloadedServices, bootstrap);

            using ServiceProvider reloadedProvider = reloadedServices.BuildServiceProvider();
            IDataProtector reloadedProtector = reloadedProvider.GetDataProtectionProvider().CreateProtector("test-purpose");
            _ = reloadedProtector.Unprotect(legacyProtected).Should().Be("legacy-unencrypted-payload");
            _ = reloadedProtector.Unprotect(gcmProtected).Should().Be("aes256-gcm-protected-payload");
        }
        finally
        {
            DeleteTempDirectory(tempDir);
        }
    }

    /// <summary>
    /// Verifies that disposing a Data Protection <see cref="ServiceProvider"/> immediately after invalidating the key ring
    /// refreshes the key ring synchronously on the calling thread without scheduling detached background tasks that raise
    /// unobserved <see cref="ObjectDisposedException"/> faults from <see cref="DataProtectionRootKeyStore"/>.
    /// </summary>
    [Fact]
    [Trait("Member", "DataProtectionKeyRingConfigurator")]
    public async Task DataProtectionKeyRingConfigurator_WhenDisposedAfterKeyRingInvalidation_RefreshesSynchronouslyWithoutUnobservedExceptions()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string tempDir = CreateTempDirectory();
        List<Exception> unobservedExceptions = [];
        Lock unobservedLock = new();

        EventHandler<UnobservedTaskExceptionEventArgs> unobservedHandler = (sender, args) =>
        {
            string details = args.Exception.ToString();
            if (details.Contains("DataProtection", StringComparison.Ordinal))
            {
                using (unobservedLock.EnterScope())
                {
                    unobservedExceptions.Add(args.Exception);
                }

                args.SetObserved();
            }
        };

        TaskScheduler.UnobservedTaskException += unobservedHandler;
        try
        {
            string iterationDir = Path.Combine(tempDir, "sync-refresh");
            IReadOnlyList<int> refreshThreadIds = RunDisposedKeyRingInvalidationCycle(
                iterationDir,
                out int callingThreadId);
            DeleteTempDirectory(iterationDir);

            _ = refreshThreadIds.Should().NotBeEmpty();
            _ = refreshThreadIds.Should().OnlyContain(threadId => threadId == callingThreadId);

            for (int gcPass = 0; gcPass < 5; gcPass++)
            {
                await Task.Delay(25, ct);
                GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, blocking: true, compacting: true);
                GC.WaitForPendingFinalizers();
                GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, blocking: true, compacting: true);
            }

            List<Exception> captured;
            using (unobservedLock.EnterScope())
            {
                captured = [.. unobservedExceptions];
            }

            _ = captured.Should().BeEmpty();
        }
        finally
        {
            TaskScheduler.UnobservedTaskException -= unobservedHandler;
            DeleteTempDirectory(tempDir);
        }
    }

    /// <summary>
    /// Executes a warm-invalidate-protect-dispose cycle in a non-inlined frame so the disposed
    /// <see cref="ServiceProvider"/> and its Data Protection services are immediately eligible for garbage collection.
    /// </summary>
    /// <param name="iterationDir">The isolated directory for the test iteration.</param>
    /// <param name="callingThreadId">Receives the managed thread ID that invoked the post-invalidation protection call.</param>
    /// <returns>The managed thread IDs observed during post-invalidation repository reads.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static List<int> RunDisposedKeyRingInvalidationCycle(
        string iterationDir,
        out int callingThreadId)
    {
        string keyRingDir = Path.Combine(iterationDir, "keys");
        string configDir = Path.Combine(iterationDir, "config");
        _ = Directory.CreateDirectory(keyRingDir);
        _ = Directory.CreateDirectory(configDir);

        BootstrapOptions bootstrap = new()
        {
            Paths = new PathBootstrapOptions { DataDir = iterationDir, ConfigDir = configDir },
            DataProtection = new DataProtectionBootstrapOptions
            {
                KeyRingDir = keyRingDir,
            },
        };

        RecordingXmlRepository? recordingRepository = null;
        ServiceCollection services = new();
        _ = DataProtectionKeyRingConfigurator.Configure(services, bootstrap);
        _ = services.PostConfigure<KeyManagementOptions>(options =>
        {
            recordingRepository = new RecordingXmlRepository(options.XmlRepository!);
            options.XmlRepository = recordingRepository;
        });

        using ServiceProvider provider = services.BuildServiceProvider();
        IDataProtector protector = provider.GetDataProtectionProvider().CreateProtector("dispose-race-test");
        _ = protector.Protect("initial-payload");

        IKeyManager keyManager = provider.GetRequiredService<IKeyManager>();
        DateTimeOffset now = DateTimeOffset.UtcNow;
        _ = keyManager.CreateNewKey(now.AddMinutes(-1), now.AddDays(90));

        recordingRepository!.ClearRecordedThreadIds();
        callingThreadId = Environment.CurrentManagedThreadId;
        _ = protector.Protect("post-invalidation-payload");

        return recordingRepository.SnapshotRecordedThreadIds();
    }

    /// <summary>
    /// Wraps an <see cref="IXmlRepository"/> to record the managed thread IDs that execute <see cref="GetAllElements"/>.
    /// </summary>
    /// <param name="inner">The underlying XML key repository.</param>
    private sealed class RecordingXmlRepository(IXmlRepository inner) : IXmlRepository
    {
        /// <summary>
        /// Synchronization primitive guarding <see cref="_threadIds"/>.
        /// </summary>
        private readonly Lock _sync = new();

        /// <summary>
        /// Recorded managed thread IDs from <see cref="GetAllElements"/> invocations.
        /// </summary>
        private readonly List<int> _threadIds = [];

        /// <summary>
        /// Clears all previously recorded thread IDs.
        /// </summary>
        public void ClearRecordedThreadIds()
        {
            using (this._sync.EnterScope())
            {
                this._threadIds.Clear();
            }
        }

        /// <summary>
        /// Returns a snapshot of recorded managed thread IDs.
        /// </summary>
        /// <returns>The recorded managed thread IDs.</returns>
        public List<int> SnapshotRecordedThreadIds()
        {
            using (this._sync.EnterScope())
            {
                return [.. this._threadIds];
            }
        }

        /// <inheritdoc />
        public IReadOnlyCollection<XElement> GetAllElements()
        {
            using (this._sync.EnterScope())
            {
                this._threadIds.Add(Environment.CurrentManagedThreadId);
            }

            return inner.GetAllElements();
        }

        /// <inheritdoc />
        public void StoreElement(XElement element, string friendlyName) => inner.StoreElement(element, friendlyName);
    }

    /// <summary>
    /// Verifies that <see cref="DataProtectionKeyRingConfigurator"/> selects modes in strict priority order
    /// and records the NIST IR 8547 deprecation advisory for legacy X.509 certificate wrapping.
    /// </summary>
    [Fact]
    [Trait("Member", "DataProtectionKeyRingConfigurator")]
    public void DataProtectionKeyRingConfigurator_ConfiguresPriorityOrderAndLegacyCertificateWarning()
    {
        string tempDir = CreateTempDirectory();
        try
        {
            string pfxPath = Path.Combine(tempDir, "legacy.pfx");
            using (RSA rsa = RSA.Create(2048))
            {
                CertificateRequest certRequest = new("CN=StreamActionsTest", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
                using X509Certificate2 cert = certRequest.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(30));
                File.WriteAllBytes(pfxPath, cert.Export(X509ContentType.Pfx, "test-pfx-pass"));
            }

            BootstrapOptions certBootstrap = new()
            {
                Paths = new PathBootstrapOptions { DataDir = tempDir, ConfigDir = Path.Combine(tempDir, "config") },
                DataProtection = new DataProtectionBootstrapOptions
                {
                    KeyRingDir = Path.Combine(tempDir, "keys-cert"),
                    CertificatePath = pfxPath,
                    CertificatePassword = "test-pfx-pass",
                },
            };

            ServiceCollection certServices = new();
            CryptoPostureOptions certPosture = DataProtectionKeyRingConfigurator.Configure(certServices, certBootstrap);
            _ = certPosture.KeyRingProtectionMode.Should().Be(DataProtectionKeyProtectionMode.LegacyX509Certificate);
            _ = certPosture.RootKeyFingerprintProvider.Should().BeNull();
            _ = certPosture.AdditionalWarnings.Should().ContainSingle(static w =>
                w.Contains("NIST IR 8547", StringComparison.OrdinalIgnoreCase));

            // RootKeyPath takes precedence over CertificatePath.
            string explicitRootKeyPath = Path.Combine(tempDir, "explicit-root.key");
            BootstrapOptions rootKeyBootstrap = new()
            {
                Paths = new PathBootstrapOptions { DataDir = tempDir, ConfigDir = Path.Combine(tempDir, "config") },
                DataProtection = new DataProtectionBootstrapOptions
                {
                    KeyRingDir = Path.Combine(tempDir, "keys-root"),
                    RootKeyPath = explicitRootKeyPath,
                    CertificatePath = pfxPath,
                    CertificatePassword = "test-pfx-pass",
                },
            };

            ServiceCollection rootKeyServices = new();
            CryptoPostureOptions rootKeyPosture = DataProtectionKeyRingConfigurator.Configure(rootKeyServices, rootKeyBootstrap);
            _ = rootKeyPosture.KeyRingProtectionMode.Should().Be(DataProtectionKeyProtectionMode.Aes256GcmRootKey);
            using ServiceProvider rootKeyProvider = rootKeyServices.BuildServiceProvider();
            _ = rootKeyProvider.GetRequiredService<DataProtectionRootKeyStore>().RootKeyPath.Should().Be(Path.GetFullPath(explicitRootKeyPath));
            _ = File.Exists(explicitRootKeyPath).Should().BeTrue();

            // Default fallback on ALL OSes uses portable AES-256-GCM root key in ConfigDir.
            BootstrapOptions defaultBootstrap = new()
            {
                Paths = new PathBootstrapOptions { DataDir = tempDir, ConfigDir = Path.Combine(tempDir, "config-default") },
                DataProtection = new DataProtectionBootstrapOptions
                {
                    KeyRingDir = Path.Combine(tempDir, "keys-default"),
                },
            };

            ServiceCollection defaultServices = new();
            CryptoPostureOptions defaultPosture = DataProtectionKeyRingConfigurator.Configure(defaultServices, defaultBootstrap);
            _ = defaultPosture.KeyRingProtectionMode.Should().Be(DataProtectionKeyProtectionMode.Aes256GcmRootKey);
            using (ServiceProvider defaultProvider = defaultServices.BuildServiceProvider())
            {
                string expectedDefaultRootKey = Path.Combine(defaultBootstrap.Paths.ConfigDir, DataProtectionKeyRingConfigurator.DefaultRootKeyFileName);
                _ = defaultProvider.GetRequiredService<DataProtectionRootKeyStore>().RootKeyPath.Should().Be(Path.GetFullPath(expectedDefaultRootKey));
                _ = File.Exists(expectedDefaultRootKey).Should().BeTrue();
            }

            // Opt-in UseWindowsDpapi uses DPAPI on Windows (with migration advisory) and warns + falls back on non-Windows.
            BootstrapOptions dpapiBootstrap = new()
            {
                Paths = new PathBootstrapOptions { DataDir = tempDir, ConfigDir = Path.Combine(tempDir, "config-dpapi") },
                DataProtection = new DataProtectionBootstrapOptions
                {
                    KeyRingDir = Path.Combine(tempDir, "keys-dpapi"),
                    UseWindowsDpapi = true,
                },
            };

            ServiceCollection dpapiServices = new();
            CryptoPostureOptions dpapiPosture = DataProtectionKeyRingConfigurator.Configure(dpapiServices, dpapiBootstrap);
            if (OperatingSystem.IsWindows())
            {
                _ = dpapiPosture.KeyRingProtectionMode.Should().Be(DataProtectionKeyProtectionMode.WindowsDpapi);
                _ = dpapiPosture.AdditionalWarnings.Should().ContainSingle(static w =>
                    w.Contains("machine and user account", StringComparison.OrdinalIgnoreCase)
                    && w.Contains(".sarootkey", StringComparison.OrdinalIgnoreCase));

                using ServiceProvider dpapiProvider = dpapiServices.BuildServiceProvider();
                DataProtectionRootKeyStore dpapiStore = dpapiProvider.GetRequiredService<DataProtectionRootKeyStore>();
                _ = dpapiStore.IsDpapiProtected.Should().BeTrue();
                _ = dpapiStore.RootKeyPath.Should().Be(Path.GetFullPath(
                    Path.Combine(dpapiBootstrap.Paths.ConfigDir, DataProtectionKeyRingConfigurator.DefaultDpapiRootKeyFileName)));
                _ = dpapiPosture.RootKeyFingerprintProvider?.Invoke().Should().Be(dpapiStore.GetRootKeyFingerprint());
                AssertRestrictiveWindowsAcl(new FileInfo(dpapiStore.RootKeyPath).GetAccessControl());
            }
            else
            {
                _ = dpapiPosture.KeyRingProtectionMode.Should().Be(DataProtectionKeyProtectionMode.Aes256GcmRootKey);
                _ = dpapiPosture.AdditionalWarnings.Should().ContainSingle(static w =>
                    w.Contains("UseWindowsDpapi", StringComparison.Ordinal)
                    && w.Contains("AES-256-GCM", StringComparison.Ordinal));
            }
        }
        finally
        {
            DeleteTempDirectory(tempDir);
        }
    }

    /// <summary>
    /// Verifies on Windows that pre-existing DPAPI-protected XML keys still decrypt seamlessly
    /// after switching to the default portable <see cref="Aes256GcmXmlEncryptor"/> root key mode.
    /// </summary>
    [Fact]
    [Trait("Member", "DataProtectionKeyRingConfigurator")]
    public void DataProtectionKeyRingConfigurator_OnWindows_DecryptsPreExistingDpapiKeyAfterSwitchingToDefaultAes256GcmRootKey()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        string tempDir = CreateTempDirectory();
        try
        {
            string keyRingDir = Path.Combine(tempDir, "keys");
            string configDir = Path.Combine(tempDir, "config");
            _ = Directory.CreateDirectory(keyRingDir);

            // Phase 1: Create a legacy raw-DPAPI protected key-*.xml file.
            string legacyDpapiProtected;
            ServiceCollection legacyDpapiServices = new();
            _ = legacyDpapiServices.AddDataProtection()
                .SetApplicationName("StreamActions")
                .PersistKeysToFileSystem(new DirectoryInfo(keyRingDir))
                .ProtectKeysWithDpapi();
            using (ServiceProvider legacyProvider = legacyDpapiServices.BuildServiceProvider())
            {
                IDataProtector protector = legacyProvider.GetDataProtectionProvider().CreateProtector("dpapi-compat");
                legacyDpapiProtected = protector.Protect("windows-dpapi-legacy-secret");
            }

            _ = Directory.GetFiles(keyRingDir, "key-*.xml")
                .Select(File.ReadAllText)
                .Should().ContainSingle(static xml => xml.Contains("DpapiXmlDecryptor", StringComparison.Ordinal));

            // Phase 2: Boot in DPAPI-wrapped root key mode; legacy raw-DPAPI key still decrypts alongside root-key-encrypted keys.
            BootstrapOptions dpapiRootBootstrap = new()
            {
                Paths = new PathBootstrapOptions { DataDir = tempDir, ConfigDir = configDir },
                DataProtection = new DataProtectionBootstrapOptions
                {
                    KeyRingDir = keyRingDir,
                    UseWindowsDpapi = true,
                },
            };

            ServiceCollection dpapiRootServices = new();
            CryptoPostureOptions dpapiRootPosture = DataProtectionKeyRingConfigurator.Configure(dpapiRootServices, dpapiRootBootstrap);
            _ = dpapiRootPosture.KeyRingProtectionMode.Should().Be(DataProtectionKeyProtectionMode.WindowsDpapi);
            using (ServiceProvider dpapiRootProvider = dpapiRootServices.BuildServiceProvider())
            {
                IDataProtector dpapiRootProtector = dpapiRootProvider.GetDataProtectionProvider().CreateProtector("dpapi-compat");
                _ = dpapiRootProtector.Unprotect(legacyDpapiProtected).Should().Be("windows-dpapi-legacy-secret");
            }

            // Phase 3: Switch to default portable AES-256-GCM root key mode; legacy raw-DPAPI key still decrypts.
            BootstrapOptions defaultBootstrap = new()
            {
                Paths = new PathBootstrapOptions { DataDir = tempDir, ConfigDir = configDir },
                DataProtection = new DataProtectionBootstrapOptions
                {
                    KeyRingDir = keyRingDir,
                    UseWindowsDpapi = false,
                },
            };

            ServiceCollection defaultServices = new();
            CryptoPostureOptions defaultPosture = DataProtectionKeyRingConfigurator.Configure(defaultServices, defaultBootstrap);
            _ = defaultPosture.KeyRingProtectionMode.Should().Be(DataProtectionKeyProtectionMode.Aes256GcmRootKey);

            using ServiceProvider defaultProvider = defaultServices.BuildServiceProvider();
            IDataProtector defaultProtector = defaultProvider.GetDataProtectionProvider().CreateProtector("dpapi-compat");
            _ = defaultProtector.Unprotect(legacyDpapiProtected).Should().Be("windows-dpapi-legacy-secret");

            IKeyManager keyManager = defaultProvider.GetRequiredService<IKeyManager>();
            DateTimeOffset now = DateTimeOffset.UtcNow;
            _ = keyManager.CreateNewKey(now.AddMinutes(-1), now.AddDays(90));
            string gcmProtected = defaultProtector.Protect("aes256-gcm-new-secret");
            _ = defaultProtector.Unprotect(gcmProtected).Should().Be("aes256-gcm-new-secret");
        }
        finally
        {
            DeleteTempDirectory(tempDir);
        }
    }

    #endregion

    /// <summary>
    /// Asserts that a Windows NTFS security descriptor disables inheritance and grants access exclusively
    /// to the current user, <c>LocalSystem</c>, and <c>BuiltinAdministrators</c>.
    /// </summary>
    /// <param name="security">The NTFS file or directory security descriptor to inspect.</param>
    [SupportedOSPlatform("windows")]
    private static void AssertRestrictiveWindowsAcl(FileSystemSecurity security)
    {
        _ = security.AreAccessRulesProtected.Should().BeTrue();

        using WindowsIdentity identity = WindowsIdentity.GetCurrent();
        HashSet<SecurityIdentifier> allowedSids =
        [
            new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null),
            new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null),
        ];
        if (identity.User is not null)
        {
            _ = allowedSids.Add(identity.User);
        }

        AuthorizationRuleCollection rules = security.GetAccessRules(
            includeExplicit: true,
            includeInherited: true,
            typeof(SecurityIdentifier));

        _ = rules.Count.Should().BeGreaterThan(0);
        foreach (FileSystemAccessRule rule in rules.Cast<FileSystemAccessRule>())
        {
            _ = rule.IsInherited.Should().BeFalse();
            _ = rule.AccessControlType.Should().Be(AccessControlType.Allow);
            _ = rule.FileSystemRights.Should().Be(FileSystemRights.FullControl);
            _ = allowedSids.Should().Contain((SecurityIdentifier)rule.IdentityReference);
        }
    }

    /// <summary>
    /// Builds a minimal service provider containing <paramref name="keyStore"/> for <see cref="Aes256GcmXmlDecryptor"/> activation.
    /// </summary>
    /// <param name="keyStore">The root key store instance.</param>
    /// <returns>The constructed service provider.</returns>
    private static ServiceProvider BuildDecryptorServiceProvider(DataProtectionRootKeyStore keyStore)
    {
        ServiceCollection services = new();
        _ = services.AddSingleton(keyStore);
        return services.BuildServiceProvider();
    }

    /// <summary>
    /// Creates an isolated temporary directory for test artifacts.
    /// </summary>
    /// <returns>The created directory path.</returns>
    private static string CreateTempDirectory()
    {
        string path = Path.Combine(Path.GetTempPath(), $"sa-dp-test-{Guid.NewGuid():N}");
        _ = Directory.CreateDirectory(path);
        return path;
    }

    /// <summary>
    /// Deletes a temporary test directory when present.
    /// </summary>
    /// <param name="path">The directory path to delete.</param>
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
    /// Captures structured log entries emitted during a unit test.
    /// </summary>
    /// <param name="LogLevel">The severity level of the logged entry.</param>
    /// <param name="Message">The formatted log message.</param>
    /// <param name="Exception">The exception associated with the log entry, if any.</param>
    private sealed record RecordedLogEntry(LogLevel? LogLevel, string? Message, Exception? Exception);

    /// <summary>
    /// Minimal <see cref="ILogger"/> implementation that records entries in memory for test assertions.
    /// </summary>
    private sealed class RecordingLogger : ILogger
    {
        /// <summary>
        /// Gets the recorded log entries in emission order.
        /// </summary>
        public List<RecordedLogEntry> Entries { get; } = [];

        /// <inheritdoc />
        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        /// <inheritdoc />
        public bool IsEnabled(LogLevel logLevel) => true;

        /// <inheritdoc />
        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            ArgumentNullException.ThrowIfNull(formatter);
            this.Entries.Add(new RecordedLogEntry(logLevel, formatter(state, exception), exception));
        }
    }
}
