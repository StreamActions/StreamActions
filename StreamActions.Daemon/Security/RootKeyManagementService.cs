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

using Microsoft.AspNetCore.DataProtection.AuthenticatedEncryption.ConfigurationModel;
using Microsoft.AspNetCore.DataProtection.KeyManagement;
using Microsoft.AspNetCore.DataProtection.XmlEncryption;
using Microsoft.Extensions.Options;
using StreamActions.Core.Entities.Configuration;
using StreamActions.Core.Security;
using StreamActions.Core.Workspaces;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Xml;
using System.Xml.Linq;

namespace StreamActions.Daemon.Security;

/// <summary>
/// Implements passphrase-encrypted <c>.sarootkey</c> backup (Windows DPAPI mode only), cross-host restore,
/// and crash-safe zero-downtime root key rotation for the active ASP.NET Core Data Protection key ring.
/// </summary>
internal sealed partial class RootKeyManagementService : IRootKeyManagementService, IDisposable
{
    /// <summary>
    /// Maximum accepted <c>.sarootkey</c> backup bundle size in bytes (64 KiB).
    /// </summary>
    public const int MaxBundleSizeBytes = 65_536;

    /// <summary>
    /// Minimum required passphrase length for <c>.sarootkey</c> backups.
    /// </summary>
    public const int MinPassphraseLength = 12;

    /// <summary>
    /// Production PBKDF2-HMAC-SHA512 iteration count for <c>.sarootkey</c> encryption.
    /// </summary>
    public const int DefaultPbkdf2Iterations = 600_000;

    /// <summary>
    /// Maximum permitted PBKDF2 iteration count accepted during restore to bound CPU work.
    /// </summary>
    private const int _maxPbkdf2Iterations = 5_000_000;

    /// <summary>
    /// Supported <c>.sarootkey</c> schema version.
    /// </summary>
    private const int _schemaVersion = 1;

    /// <summary>
    /// Expected key derivation algorithm identifier inside <c>.sarootkey</c> bundles.
    /// </summary>
    private const string _kdfAlgorithm = "PBKDF2-SHA512";

    /// <summary>
    /// Expected authenticated cipher identifier inside <c>.sarootkey</c> bundles.
    /// </summary>
    private const string _cipherAlgorithm = "AES-256-GCM";

    /// <summary>
    /// Salt length in bytes for PBKDF2 and HKDF.
    /// </summary>
    private const int _saltSizeBytes = 32;

    /// <summary>
    /// AES-GCM nonce length in bytes.
    /// </summary>
    private const int _nonceSizeBytes = 12;

    /// <summary>
    /// AES-GCM authentication tag length in bytes.
    /// </summary>
    private const int _tagSizeBytes = 16;

    /// <summary>
    /// Derived AES-256 key length in bytes.
    /// </summary>
    private const int _derivedKeySizeBytes = 32;

    /// <summary>
    /// ASP.NET Core Data Protection XML namespace for encrypted descriptor elements.
    /// </summary>
    private static readonly XNamespace _dataProtectionNamespace = "http://schemas.asp.net/2015/03/dataProtection";

    /// <summary>
    /// JSON serialization options for <c>.sarootkey</c> envelopes and inner payloads.
    /// </summary>
    private static readonly JsonSerializerOptions _jsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = false,
    };

    /// <summary>
    /// HKDF context info and AES-GCM associated authenticated data label for <c>.sarootkey</c> backups.
    /// </summary>
    private static ReadOnlySpan<byte> BackupAadAndHkdfInfo => "StreamActions.RootKeyBackup.v1"u8;

    /// <summary>
    /// Active cryptographic posture options.
    /// </summary>
    private readonly CryptoPostureOptions _postureOptions;

    /// <summary>
    /// ASP.NET Core Data Protection key manager.
    /// </summary>
    private readonly IKeyManager _keyManager;

    /// <summary>
    /// Resolved key-ring XML directory path.
    /// </summary>
    private readonly string _keyRingDirectory;

    /// <summary>
    /// Time provider used for backup and rotation timestamps.
    /// </summary>
    private readonly TimeProvider _timeProvider;

    /// <summary>
    /// Logger instance for root key management diagnostics.
    /// </summary>
    private readonly ILogger<RootKeyManagementService> _logger;

    /// <summary>
    /// Optional root key store (null when legacy X.509 or unprotected mode is active).
    /// </summary>
    private readonly DataProtectionRootKeyStore? _rootKeyStore;

    /// <summary>
    /// Optional instance settings service used to record or clear DPAPI backup fingerprints.
    /// </summary>
    private readonly IInstanceSettingsService? _instanceSettingsService;

    /// <summary>
    /// PBKDF2-HMAC-SHA512 iteration count used for backups and minimum floor for restores.
    /// </summary>
    private readonly int _pbkdf2Iterations;

    /// <summary>
    /// Serializes root key rotations to prevent concurrent key-ring rewrites.
    /// </summary>
    private readonly SemaphoreSlim _rotationLock = new(1, 1);

    /// <summary>
    /// Initializes a new instance of the <see cref="RootKeyManagementService"/> class.
    /// </summary>
    /// <param name="postureOptions">The active cryptographic posture options.</param>
    /// <param name="keyManager">The ASP.NET Core Data Protection key manager.</param>
    /// <param name="keyManagementOptions">The ASP.NET Core key management options.</param>
    /// <param name="keyRingLocation">The resolved Data Protection key-ring directory location.</param>
    /// <param name="timeProvider">The host time provider.</param>
    /// <param name="logger">The service logger.</param>
    /// <param name="rootKeyStore">Optional active Data Protection root key store.</param>
    /// <param name="instanceSettingsService">Optional instance settings service for DPAPI backup status tracking.</param>
    public RootKeyManagementService(
        CryptoPostureOptions postureOptions,
        IKeyManager keyManager,
        IOptions<KeyManagementOptions> keyManagementOptions,
        DataProtectionKeyRingLocation keyRingLocation,
        TimeProvider timeProvider,
        ILogger<RootKeyManagementService> logger,
        DataProtectionRootKeyStore? rootKeyStore = null,
        IInstanceSettingsService? instanceSettingsService = null)
        : this(
            postureOptions,
            keyManager,
            keyManagementOptions,
            keyRingLocation,
            timeProvider,
            logger,
            rootKeyStore,
            instanceSettingsService,
            DefaultPbkdf2Iterations)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="RootKeyManagementService"/> class with an explicit PBKDF2 iteration count.
    /// </summary>
    /// <param name="postureOptions">The active cryptographic posture options.</param>
    /// <param name="keyManager">The ASP.NET Core Data Protection key manager.</param>
    /// <param name="keyManagementOptions">The ASP.NET Core key management options.</param>
    /// <param name="keyRingLocation">The resolved Data Protection key-ring directory location.</param>
    /// <param name="timeProvider">The host time provider.</param>
    /// <param name="logger">The service logger.</param>
    /// <param name="rootKeyStore">Optional active Data Protection root key store.</param>
    /// <param name="instanceSettingsService">Optional instance settings service for DPAPI backup status tracking.</param>
    /// <param name="pbkdf2Iterations">The PBKDF2-HMAC-SHA512 iteration count used for backups and minimum floor during restore.</param>
    internal RootKeyManagementService(
        CryptoPostureOptions postureOptions,
        IKeyManager keyManager,
        IOptions<KeyManagementOptions> keyManagementOptions,
        DataProtectionKeyRingLocation keyRingLocation,
        TimeProvider timeProvider,
        ILogger<RootKeyManagementService> logger,
        DataProtectionRootKeyStore? rootKeyStore,
        IInstanceSettingsService? instanceSettingsService,
        int pbkdf2Iterations)
    {
        ArgumentNullException.ThrowIfNull(postureOptions);
        ArgumentNullException.ThrowIfNull(keyManager);
        ArgumentNullException.ThrowIfNull(keyManagementOptions);
        ArgumentNullException.ThrowIfNull(keyRingLocation);
        ArgumentException.ThrowIfNullOrWhiteSpace(keyRingLocation.KeyRingDirectory);
        ArgumentNullException.ThrowIfNull(timeProvider);
        ArgumentNullException.ThrowIfNull(logger);
        ArgumentOutOfRangeException.ThrowIfLessThan(pbkdf2Iterations, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(pbkdf2Iterations, _maxPbkdf2Iterations);

        this._postureOptions = postureOptions;
        this._keyManager = keyManager;
        this._keyRingDirectory = Path.GetFullPath(keyRingLocation.KeyRingDirectory.Trim());
        this._timeProvider = timeProvider;
        this._logger = logger;
        this._rootKeyStore = rootKeyStore;
        this._instanceSettingsService = instanceSettingsService;
        this._pbkdf2Iterations = pbkdf2Iterations;
    }

    /// <inheritdoc />
    public bool CanBackupRootKey =>
        this._postureOptions.KeyRingProtectionMode == DataProtectionKeyProtectionMode.WindowsDpapi
        && this._rootKeyStore is not null
        && this._rootKeyStore.IsDpapiProtected;

    /// <inheritdoc />
    public bool CanRestoreRootKey =>
        this._postureOptions.KeyRingProtectionMode is DataProtectionKeyProtectionMode.Aes256GcmRootKey
            or DataProtectionKeyProtectionMode.WindowsDpapi
        && this._rootKeyStore is not null;

    /// <inheritdoc />
    public bool CanRotateRootKey =>
        this._postureOptions.KeyRingProtectionMode is DataProtectionKeyProtectionMode.Aes256GcmRootKey
            or DataProtectionKeyProtectionMode.WindowsDpapi
        && this._rootKeyStore is not null;

    /// <inheritdoc />
    public async Task<RootKeyBackupResult> BackupRootKeyAsync(
        string passphrase,
        CancellationToken cancellationToken = default)
    {
        if (!this.CanBackupRootKey || this._rootKeyStore is null)
        {
            throw new InvalidOperationException(
                "Root key backup (.sarootkey) is only available when Windows DPAPI root key wrapping is active.");
        }

        if (string.IsNullOrWhiteSpace(passphrase) || passphrase.Length < MinPassphraseLength)
        {
            throw new ArgumentException(
                $"Passphrase must be at least {MinPassphraseLength} characters.",
                nameof(passphrase));
        }

        cancellationToken.ThrowIfCancellationRequested();

        byte[] rootKeyBytes = new byte[DataProtectionRootKeyStore.KeySizeBytes];
        byte[] passphraseBytes = Encoding.UTF8.GetBytes(passphrase);
        byte[] masterKey = new byte[_derivedKeySizeBytes];
        byte[] derivedKey = new byte[_derivedKeySizeBytes];
        byte[] plaintextBytes = [];

        try
        {
            this._rootKeyStore.CopyKeyBytes(rootKeyBytes);
            string fingerprint = this._rootKeyStore.GetRootKeyFingerprint();
            DateTimeOffset now = this._timeProvider.GetUtcNow();

            RootKeyBackupPayload innerPayload = new(
                SchemaVersion: _schemaVersion,
                ExportedAtUtc: now,
                Fingerprint: fingerprint,
                RootKeyBase64: Convert.ToBase64String(rootKeyBytes));

            plaintextBytes = JsonSerializer.SerializeToUtf8Bytes(innerPayload, _jsonOptions);
            byte[] salt = RandomNumberGenerator.GetBytes(_saltSizeBytes);
            byte[] nonce = RandomNumberGenerator.GetBytes(_nonceSizeBytes);
            byte[] ciphertext = new byte[plaintextBytes.Length];
            byte[] tag = new byte[_tagSizeBytes];

            Rfc2898DeriveBytes.Pbkdf2(
                passphraseBytes,
                salt,
                masterKey,
                this._pbkdf2Iterations,
                HashAlgorithmName.SHA512);

            HKDF.DeriveKey(
                HashAlgorithmName.SHA256,
                masterKey,
                derivedKey,
                salt,
                BackupAadAndHkdfInfo);

            using AesGcm aesGcm = new(derivedKey, _tagSizeBytes);
            aesGcm.Encrypt(nonce, plaintextBytes, ciphertext, tag, BackupAadAndHkdfInfo);

            RootKeyBackupEnvelope envelope = new(
                SchemaVersion: _schemaVersion,
                Kdf: _kdfAlgorithm,
                Iterations: this._pbkdf2Iterations,
                Cipher: _cipherAlgorithm,
                SaltBase64: Convert.ToBase64String(salt),
                NonceBase64: Convert.ToBase64String(nonce),
                TagBase64: Convert.ToBase64String(tag),
                CiphertextBase64: Convert.ToBase64String(ciphertext));

            byte[] bundleBytes = JsonSerializer.SerializeToUtf8Bytes(envelope, _jsonOptions);

            if (this._instanceSettingsService is not null)
            {
                InstanceSettings settings = await this._instanceSettingsService.GetAsync(cancellationToken).ConfigureAwait(false);
                if (!string.Equals(settings.DpapiRootKeyBackupFingerprint, fingerprint, StringComparison.Ordinal))
                {
                    settings.DpapiRootKeyBackupFingerprint = fingerprint;
                    await this._instanceSettingsService.UpdateAsync(settings, cancellationToken).ConfigureAwait(false);
                }
            }

            LogRootKeyBackedUp(this._logger, fingerprint);
            return new RootKeyBackupResult(bundleBytes, fingerprint, now);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(rootKeyBytes);
            CryptographicOperations.ZeroMemory(passphraseBytes);
            CryptographicOperations.ZeroMemory(masterKey);
            CryptographicOperations.ZeroMemory(derivedKey);
            CryptographicOperations.ZeroMemory(plaintextBytes);
        }
    }

    /// <inheritdoc />
    public Task<RootKeyRestoreResult> RestoreRootKeyAsync(
        ReadOnlyMemory<byte> bundleBytes,
        string passphrase,
        CancellationToken cancellationToken = default)
    {
        if (!this.CanRestoreRootKey || this._rootKeyStore is null)
        {
            throw new InvalidOperationException(
                "Root key restore requires an active portable or Windows DPAPI root key mode.");
        }

        if (bundleBytes.IsEmpty)
        {
            throw new InvalidDataException("Root key backup bundle cannot be empty.");
        }

        if (bundleBytes.Length > MaxBundleSizeBytes)
        {
            throw new InvalidDataException(
                $"Root key backup bundle exceeds the maximum allowed size of {MaxBundleSizeBytes} bytes.");
        }

        if (string.IsNullOrWhiteSpace(passphrase))
        {
            throw new ArgumentException("Passphrase is required to decrypt the root key backup bundle.", nameof(passphrase));
        }

        cancellationToken.ThrowIfCancellationRequested();

        RootKeyBackupEnvelope? envelope;
        try
        {
            envelope = JsonSerializer.Deserialize<RootKeyBackupEnvelope>(bundleBytes.Span, _jsonOptions);
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException("Invalid .sarootkey backup bundle JSON format.", ex);
        }

        if (envelope is null
            || envelope.SchemaVersion != _schemaVersion
            || !string.Equals(envelope.Kdf, _kdfAlgorithm, StringComparison.Ordinal)
            || !string.Equals(envelope.Cipher, _cipherAlgorithm, StringComparison.Ordinal)
            || envelope.Iterations < this._pbkdf2Iterations
            || envelope.Iterations > _maxPbkdf2Iterations)
        {
            throw new InvalidDataException("Unsupported or invalid .sarootkey backup bundle header.");
        }

        byte[] salt = DecodeRequiredBase64(envelope.SaltBase64, "saltBase64", _saltSizeBytes);
        byte[] nonce = DecodeRequiredBase64(envelope.NonceBase64, "nonceBase64", _nonceSizeBytes);
        byte[] tag = DecodeRequiredBase64(envelope.TagBase64, "tagBase64", _tagSizeBytes);
        byte[] ciphertext = DecodeRequiredBase64(envelope.CiphertextBase64, "ciphertextBase64", expectedLength: null);

        byte[] passphraseBytes = Encoding.UTF8.GetBytes(passphrase);
        byte[] masterKey = new byte[_derivedKeySizeBytes];
        byte[] derivedKey = new byte[_derivedKeySizeBytes];
        byte[] plaintextBytes = new byte[ciphertext.Length];
        byte[] restoredKeyBytes = [];

        try
        {
            Rfc2898DeriveBytes.Pbkdf2(
                passphraseBytes,
                salt,
                masterKey,
                envelope.Iterations,
                HashAlgorithmName.SHA512);

            HKDF.DeriveKey(
                HashAlgorithmName.SHA256,
                masterKey,
                derivedKey,
                salt,
                BackupAadAndHkdfInfo);

            using AesGcm aesGcm = new(derivedKey, _tagSizeBytes);
            aesGcm.Decrypt(nonce, ciphertext, tag, plaintextBytes, BackupAadAndHkdfInfo);

            RootKeyBackupPayload? payload;
            try
            {
                payload = JsonSerializer.Deserialize<RootKeyBackupPayload>(plaintextBytes, _jsonOptions);
            }
            catch (JsonException ex)
            {
                throw new InvalidDataException("Decrypted .sarootkey payload is not valid JSON.", ex);
            }

            if (payload is null
                || payload.SchemaVersion != _schemaVersion
                || string.IsNullOrWhiteSpace(payload.Fingerprint)
                || string.IsNullOrWhiteSpace(payload.RootKeyBase64))
            {
                throw new InvalidDataException("Decrypted .sarootkey payload is missing required fields.");
            }

            restoredKeyBytes = DecodeRequiredBase64(
                payload.RootKeyBase64,
                "rootKeyBase64",
                DataProtectionRootKeyStore.KeySizeBytes);

            string computedFingerprint = DataProtectionRootKeyStore.ComputeFingerprint(restoredKeyBytes);
            if (!string.Equals(computedFingerprint, payload.Fingerprint.Trim(), StringComparison.Ordinal))
            {
                throw new CryptographicException("Restored root key fingerprint verification failed.");
            }

            string installedFingerprint = this._rootKeyStore.ReplaceKey(
                restoredKeyBytes,
                retainPreviousForInFlightDecrypt: false);
            this._rootKeyStore.CompleteRotationCleanup();

            LogRootKeyRestored(this._logger, installedFingerprint);
            return Task.FromResult(new RootKeyRestoreResult(installedFingerprint, RequiresRestart: true));
        }
        finally
        {
            CryptographicOperations.ZeroMemory(passphraseBytes);
            CryptographicOperations.ZeroMemory(masterKey);
            CryptographicOperations.ZeroMemory(derivedKey);
            CryptographicOperations.ZeroMemory(plaintextBytes);
            CryptographicOperations.ZeroMemory(restoredKeyBytes);
        }
    }

    /// <inheritdoc />
    public async Task<RootKeyRotationResult> RotateRootKeyAsync(CancellationToken cancellationToken = default)
    {
        if (!this.CanRotateRootKey || this._rootKeyStore is null)
        {
            throw new InvalidOperationException(
                "Root key rotation requires an active portable or Windows DPAPI root key mode.");
        }

        await this._rotationLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            byte[] newRootKeyBytes = RandomNumberGenerator.GetBytes(DataProtectionRootKeyStore.KeySizeBytes);
            try
            {
                string previousFingerprint = this._rootKeyStore.GetRootKeyFingerprint();
                IReadOnlyCollection<IKey> allKeys = this._keyManager.GetAllKeys();
                List<(Guid KeyId, byte[] XmlBytes)> preparedKeyDocuments = new(allKeys.Count);

                foreach (IKey key in allKeys)
                {
                    if (key.Descriptor is null)
                    {
                        continue;
                    }

                    byte[] xmlBytes = BuildReEncryptedKeyXml(key, newRootKeyBytes);
                    preparedKeyDocuments.Add((key.KeyId, xmlBytes));
                }

                string newFingerprint = this._rootKeyStore.ReplaceKey(
                    newRootKeyBytes,
                    retainPreviousForInFlightDecrypt: true);

                _ = Directory.CreateDirectory(this._keyRingDirectory);
                foreach ((Guid keyId, byte[] xmlBytes) in preparedKeyDocuments)
                {
                    string targetPath = Path.Combine(this._keyRingDirectory, $"key-{keyId:D}.xml");
                    await DataProtectionRootKeyStore
                        .WriteRestrictedBytesAsync(targetPath, xmlBytes, overwrite: true, cancellationToken)
                        .ConfigureAwait(false);
                }

                this._rootKeyStore.CompleteRotationCleanup();

                if (this._instanceSettingsService is not null)
                {
                    InstanceSettings settings = await this._instanceSettingsService.GetAsync(cancellationToken).ConfigureAwait(false);
                    if (settings.DpapiRootKeyBackupFingerprint is not null)
                    {
                        settings.DpapiRootKeyBackupFingerprint = null;
                        await this._instanceSettingsService.UpdateAsync(settings, cancellationToken).ConfigureAwait(false);
                    }
                }

                DateTimeOffset now = this._timeProvider.GetUtcNow();
                LogRootKeyRotated(this._logger, previousFingerprint, newFingerprint, preparedKeyDocuments.Count);
                return new RootKeyRotationResult(previousFingerprint, newFingerprint, preparedKeyDocuments.Count, now);
            }
            finally
            {
                CryptographicOperations.ZeroMemory(newRootKeyBytes);
            }
        }
        finally
        {
            _ = this._rotationLock.Release();
        }
    }

    /// <inheritdoc />
    public void Dispose() => this._rotationLock.Dispose();

    /// <summary>
    /// Exports <paramref name="key"/>'s descriptor, encrypts all elements marked with <c>requiresEncryption="true"</c>
    /// under <paramref name="newRootKeyBytes"/>, and serializes the resulting <c>&lt;key id="..." version="1"&gt;</c> document.
    /// </summary>
    /// <param name="key">The Data Protection key to re-encrypt.</param>
    /// <param name="newRootKeyBytes">The newly generated 32-byte root key.</param>
    /// <returns>The serialized UTF-8 XML document bytes.</returns>
    private static byte[] BuildReEncryptedKeyXml(IKey key, ReadOnlySpan<byte> newRootKeyBytes)
    {
        XmlSerializedDescriptorInfo descriptorInfo = key.Descriptor.ExportToXml();
        XElement descriptorContent = new(descriptorInfo.SerializedDescriptorElement);

        XName requiresEncryptionAttr = _dataProtectionNamespace + "requiresEncryption";
        List<XElement> elementsToEncrypt =
        [
            .. descriptorContent
                .DescendantsAndSelf()
                .Where(el =>
                    string.Equals(el.Attribute(requiresEncryptionAttr)?.Value, "true", StringComparison.OrdinalIgnoreCase)
                    && !el.Ancestors().Any(ancestor =>
                        string.Equals(ancestor.Attribute(requiresEncryptionAttr)?.Value, "true", StringComparison.OrdinalIgnoreCase))),
        ];

        foreach (XElement secretElement in elementsToEncrypt)
        {
            EncryptedXmlInfo encryptedInfo = Aes256GcmXmlEncryptor.EncryptElement(secretElement, newRootKeyBytes);
            string decryptorTypeName = encryptedInfo.DecryptorType.AssemblyQualifiedName
                ?? throw new InvalidOperationException("EncryptedXmlInfo.DecryptorType is missing an AssemblyQualifiedName.");

            XElement encryptedSecretWrapper = new(
                _dataProtectionNamespace + "encryptedSecret",
                new XAttribute("decryptorType", decryptorTypeName),
                encryptedInfo.EncryptedElement);

            if (ReferenceEquals(secretElement, descriptorContent))
            {
                descriptorContent = encryptedSecretWrapper;
            }
            else
            {
                secretElement.ReplaceWith(encryptedSecretWrapper);
            }
        }

        string deserializerTypeName = descriptorInfo.DeserializerType.AssemblyQualifiedName
            ?? throw new InvalidOperationException("XmlSerializedDescriptorInfo.DeserializerType is missing an AssemblyQualifiedName.");

        XElement keyElement = new(
            "key",
            new XAttribute("id", key.KeyId.ToString("D")),
            new XAttribute("version", "1"),
            new XElement("creationDate", XmlConvert.ToString(key.CreationDate)),
            new XElement("activationDate", XmlConvert.ToString(key.ActivationDate)),
            new XElement("expirationDate", XmlConvert.ToString(key.ExpirationDate)),
            new XElement(
                "descriptor",
                new XAttribute("deserializerType", deserializerTypeName),
                descriptorContent));

        XDocument document = new(new XDeclaration("1.0", "utf-8", null), keyElement);
        using MemoryStream ms = new();
        document.Save(ms);
        return ms.ToArray();
    }

    /// <summary>
    /// Base64-decodes a required string field and optionally validates an exact byte length.
    /// </summary>
    /// <param name="encoded">The Base64-encoded string value.</param>
    /// <param name="fieldName">The field name for diagnostic error messages.</param>
    /// <param name="expectedLength">Optional required byte length.</param>
    /// <returns>The decoded byte array.</returns>
    private static byte[] DecodeRequiredBase64(string? encoded, string fieldName, int? expectedLength)
    {
        if (string.IsNullOrWhiteSpace(encoded))
        {
            throw new InvalidDataException($"Missing required '{fieldName}' field in .sarootkey bundle.");
        }

        byte[] decoded;
        try
        {
            decoded = Convert.FromBase64String(encoded.Trim());
        }
        catch (FormatException ex)
        {
            throw new InvalidDataException($"Field '{fieldName}' in .sarootkey bundle is not valid Base64.", ex);
        }

        if (expectedLength.HasValue && decoded.Length != expectedLength.Value)
        {
            CryptographicOperations.ZeroMemory(decoded);
            throw new InvalidDataException(
                $"Field '{fieldName}' in .sarootkey bundle must be {expectedLength.Value} bytes, but was {decoded.Length} bytes.");
        }

        return decoded;
    }

    /// <summary>
    /// Logs completion of a DPAPI root key <c>.sarootkey</c> backup export.
    /// </summary>
    /// <param name="logger">The logger instance.</param>
    /// <param name="fingerprint">The active root key fingerprint.</param>
    [LoggerMessage(
        Level = LogLevel.Information,
        Message = "Exported passphrase-protected .sarootkey backup for Data Protection root key (Fingerprint={Fingerprint}).")]
    private static partial void LogRootKeyBackedUp(ILogger logger, string fingerprint);

    /// <summary>
    /// Logs completion of a <c>.sarootkey</c> root key restore.
    /// </summary>
    /// <param name="logger">The logger instance.</param>
    /// <param name="fingerprint">The restored root key fingerprint.</param>
    [LoggerMessage(
        Level = LogLevel.Information,
        Message = "Restored Data Protection root key from .sarootkey backup (Fingerprint={Fingerprint}).")]
    private static partial void LogRootKeyRestored(ILogger logger, string fingerprint);

    /// <summary>
    /// Logs completion of an explicit root key rotation.
    /// </summary>
    /// <param name="logger">The logger instance.</param>
    /// <param name="previousFingerprint">The retired root key fingerprint.</param>
    /// <param name="newFingerprint">The newly active root key fingerprint.</param>
    /// <param name="reEncryptedKeyCount">The number of key-ring XML files re-encrypted.</param>
    [LoggerMessage(
        Level = LogLevel.Information,
        Message = "Rotated Data Protection root key ({PreviousFingerprint} -> {NewFingerprint}), re-encrypted {ReEncryptedKeyCount} key-ring file(s).")]
    private static partial void LogRootKeyRotated(
        ILogger logger,
        string previousFingerprint,
        string newFingerprint,
        int reEncryptedKeyCount);

    /// <summary>
    /// Outer encrypted JSON envelope stored in <c>.sarootkey</c> files.
    /// </summary>
    /// <param name="SchemaVersion">The bundle schema version.</param>
    /// <param name="Kdf">The key derivation function identifier.</param>
    /// <param name="Iterations">The PBKDF2 iteration count.</param>
    /// <param name="Cipher">The authenticated encryption cipher identifier.</param>
    /// <param name="SaltBase64">Base64-encoded 32-byte KDF salt.</param>
    /// <param name="NonceBase64">Base64-encoded 12-byte AES-GCM nonce.</param>
    /// <param name="TagBase64">Base64-encoded 16-byte AES-GCM tag.</param>
    /// <param name="CiphertextBase64">Base64-encoded AES-GCM ciphertext of <see cref="RootKeyBackupPayload"/>.</param>
    private sealed record RootKeyBackupEnvelope(
        [property: JsonPropertyName("schemaVersion")] int SchemaVersion,
        [property: JsonPropertyName("kdf")] string Kdf,
        [property: JsonPropertyName("iterations")] int Iterations,
        [property: JsonPropertyName("cipher")] string Cipher,
        [property: JsonPropertyName("saltBase64")] string SaltBase64,
        [property: JsonPropertyName("nonceBase64")] string NonceBase64,
        [property: JsonPropertyName("tagBase64")] string TagBase64,
        [property: JsonPropertyName("ciphertextBase64")] string CiphertextBase64);

    /// <summary>
    /// Inner decrypted JSON payload carried inside <see cref="RootKeyBackupEnvelope"/>.
    /// </summary>
    /// <param name="SchemaVersion">The payload schema version.</param>
    /// <param name="ExportedAtUtc">The UTC timestamp when the backup was exported.</param>
    /// <param name="Fingerprint">The SHA-256 fingerprint of the root key.</param>
    /// <param name="RootKeyBase64">Base64-encoded 32-byte Data Protection root key material.</param>
    private sealed record RootKeyBackupPayload(
        [property: JsonPropertyName("schemaVersion")] int SchemaVersion,
        [property: JsonPropertyName("exportedAtUtc")] DateTimeOffset ExportedAtUtc,
        [property: JsonPropertyName("fingerprint")] string Fingerprint,
        [property: JsonPropertyName("rootKeyBase64")] string RootKeyBase64);
}
