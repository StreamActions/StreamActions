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

using Microsoft.AspNetCore.DataProtection.XmlEncryption;
using Microsoft.Extensions.Logging.Abstractions;
using System.Buffers;
using System.Buffers.Text;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Xml;
using System.Xml.Linq;

namespace StreamActions.Daemon.Security;

/// <summary>
/// Loads, atomically generates, and safely rotates the 256-bit (32-byte) root key used to encrypt Data Protection key-ring XML files.
/// </summary>
internal sealed partial class DataProtectionRootKeyStore : IDisposable
{
    /// <summary>
    /// Required root key length in bytes (256 bits).
    /// </summary>
    public const int KeySizeBytes = 32;

    /// <summary>
    /// Domain separation prefix hashed before active root key bytes when computing <see cref="GetRootKeyFingerprint"/>.
    /// </summary>
    private static ReadOnlySpan<byte> FingerprintPrefix => "StreamActions.RootKeyFingerprint.v1:"u8;

    /// <summary>
    /// Synchronization primitive protecting active and transient previous root key material.
    /// </summary>
    private readonly Lock _sync = new();

    /// <summary>
    /// Logger factory forwarded to <see cref="DpapiXmlEncryptor"/> when DPAPI root key wrapping is enabled.
    /// </summary>
    private readonly ILoggerFactory _loggerFactory;

    /// <summary>
    /// Logger instance for root key directory permission diagnostics.
    /// </summary>
    private readonly ILogger<DataProtectionRootKeyStore> _logger;

    /// <summary>
    /// In-memory active 256-bit root key material.
    /// </summary>
    private readonly byte[] _keyBytes;

    /// <summary>
    /// Transient previous 256-bit root key material retained solely during an active key rotation window.
    /// </summary>
    private byte[]? _previousKeyBytes;

    /// <summary>
    /// Tracks whether this instance has been disposed and its key material zeroed.
    /// </summary>
    private bool _disposed;

    /// <summary>
    /// Initializes a new instance of the <see cref="DataProtectionRootKeyStore"/> class,
    /// loading an existing key from <paramref name="rootKeyPath"/> or atomically creating a new 256-bit key.
    /// </summary>
    /// <param name="rootKeyPath">The file path where the root key material is stored.</param>
    /// <param name="isDpapiProtected">Whether the root key file is wrapped using Windows DPAPI (<c>&lt;dpapiRootKey version="1"&gt;</c>) instead of portable Base64.</param>
    /// <param name="loggerFactory">Optional logger factory for DPAPI XML encryption diagnostics.</param>
    public DataProtectionRootKeyStore(
        string rootKeyPath,
        bool isDpapiProtected = false,
        ILoggerFactory? loggerFactory = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(rootKeyPath);

        if (isDpapiProtected && !OperatingSystem.IsWindows())
        {
            throw new PlatformNotSupportedException("Windows DPAPI root key protection is only supported on Windows.");
        }

        this.RootKeyPath = Path.GetFullPath(rootKeyPath.Trim());
        this.IsDpapiProtected = isDpapiProtected;
        this._loggerFactory = loggerFactory ?? NullLoggerFactory.Instance;
        this._logger = this._loggerFactory.CreateLogger<DataProtectionRootKeyStore>();
        this._keyBytes = LoadOrCreateKey(this.RootKeyPath, isDpapiProtected, this._loggerFactory, this._logger);
    }

    /// <summary>
    /// Gets the resolved full path of the root key file.
    /// </summary>
    public string RootKeyPath { get; }

    /// <summary>
    /// Gets a value indicating whether the persisted root key file is wrapped with Windows DPAPI.
    /// </summary>
    public bool IsDpapiProtected { get; }

    /// <summary>
    /// Computes the 64-character lowercase SHA-256 hex fingerprint of <paramref name="keyBytes"/>.
    /// </summary>
    /// <param name="keyBytes">The 32-byte root key material.</param>
    /// <returns>The 64-character lowercase hexadecimal SHA-256 fingerprint.</returns>
    internal static string ComputeFingerprint(ReadOnlySpan<byte> keyBytes)
    {
        if (keyBytes.Length != KeySizeBytes)
        {
            throw new ArgumentException($"Root key must be {KeySizeBytes} bytes.", nameof(keyBytes));
        }

        ReadOnlySpan<byte> prefix = FingerprintPrefix;
        Span<byte> buffer = stackalloc byte[prefix.Length + KeySizeBytes];
        Span<byte> hash = stackalloc byte[SHA256.HashSizeInBytes];

        try
        {
            prefix.CopyTo(buffer);
            keyBytes.CopyTo(buffer[prefix.Length..]);
            _ = SHA256.HashData(buffer, hash);
            return Convert.ToHexStringLower(hash);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(buffer);
        }
    }

    /// <summary>
    /// Returns the 64-character lowercase SHA-256 hex fingerprint of the active root key.
    /// </summary>
    /// <returns>The active root key fingerprint.</returns>
    public string GetRootKeyFingerprint()
    {
        using (this._sync.EnterScope())
        {
            ObjectDisposedException.ThrowIf(this._disposed, this);
            return ComputeFingerprint(this._keyBytes);
        }
    }

    /// <summary>
    /// Copies the active 256-bit root key bytes into <paramref name="destination"/> under lock.
    /// </summary>
    /// <param name="destination">A span of at least 32 bytes receiving the active root key material.</param>
    public void CopyKeyBytes(Span<byte> destination)
    {
        if (destination.Length < KeySizeBytes)
        {
            throw new ArgumentException($"Destination span must be at least {KeySizeBytes} bytes.", nameof(destination));
        }

        using (this._sync.EnterScope())
        {
            ObjectDisposedException.ThrowIf(this._disposed, this);
            this._keyBytes.CopyTo(destination);
        }
    }

    /// <summary>
    /// Attempts to copy the transient previous 256-bit root key bytes into <paramref name="destination"/> during an active rotation window.
    /// </summary>
    /// <param name="destination">A span of at least 32 bytes receiving the previous root key material when present.</param>
    /// <returns><see langword="true"/> if a transient previous key was present and copied; otherwise <see langword="false"/>.</returns>
    public bool TryCopyPreviousKeyBytes(Span<byte> destination)
    {
        if (destination.Length < KeySizeBytes)
        {
            throw new ArgumentException($"Destination span must be at least {KeySizeBytes} bytes.", nameof(destination));
        }

        using (this._sync.EnterScope())
        {
            ObjectDisposedException.ThrowIf(this._disposed, this);
            if (this._previousKeyBytes is null)
            {
                return false;
            }

            this._previousKeyBytes.CopyTo(destination);
            return true;
        }
    }

    /// <summary>
    /// Atomically persists <paramref name="newKeyBytes"/> using a <c>.rotating</c> staging file and <c>.previous</c> backup,
    /// updates the active in-memory root key, and returns the new SHA-256 fingerprint.
    /// </summary>
    /// <param name="newKeyBytes">The new 32-byte root key material.</param>
    /// <param name="retainPreviousForInFlightDecrypt">Whether to retain the prior root key in memory for concurrent decryption until <see cref="CompleteRotationCleanup"/> is called.</param>
    /// <returns>The 64-character lowercase SHA-256 fingerprint of the newly installed root key.</returns>
    public string ReplaceKey(ReadOnlySpan<byte> newKeyBytes, bool retainPreviousForInFlightDecrypt)
    {
        if (newKeyBytes.Length != KeySizeBytes)
        {
            throw new ArgumentException($"Data Protection root key must be {KeySizeBytes} bytes.", nameof(newKeyBytes));
        }

        byte[] serializedBytes = SerializeKeyBytes(newKeyBytes, this.IsDpapiProtected, this._loggerFactory);
        try
        {
            using (this._sync.EnterScope())
            {
                ObjectDisposedException.ThrowIf(this._disposed, this);

                string? parentDir = Path.GetDirectoryName(this.RootKeyPath);
                EnsureRestrictedDirectory(parentDir, this._logger);

                string rotatingPath = $"{this.RootKeyPath}.rotating";
                string previousPath = $"{this.RootKeyPath}.previous";

                WriteRestrictedBytesSync(rotatingPath, serializedBytes, overwrite: true);

                if (File.Exists(this.RootKeyPath))
                {
                    File.Copy(this.RootKeyPath, previousPath, overwrite: true);
                    ApplyRestrictedFilePermissions(previousPath);
                }

                File.Move(rotatingPath, this.RootKeyPath, overwrite: true);
                ApplyRestrictedFilePermissions(this.RootKeyPath);

                if (retainPreviousForInFlightDecrypt)
                {
                    this._previousKeyBytes ??= new byte[KeySizeBytes];
                    this._keyBytes.CopyTo(this._previousKeyBytes, 0);
                }
                else if (this._previousKeyBytes is not null)
                {
                    CryptographicOperations.ZeroMemory(this._previousKeyBytes);
                    this._previousKeyBytes = null;
                }

                newKeyBytes.CopyTo(this._keyBytes);
                return ComputeFingerprint(this._keyBytes);
            }
        }
        finally
        {
            CryptographicOperations.ZeroMemory(serializedBytes);
        }
    }

    /// <summary>
    /// Removes transient rotation artifacts (<c>.previous</c> / <c>.rotating</c> files) and zeroes any retained previous root key in memory.
    /// </summary>
    public void CompleteRotationCleanup()
    {
        using (this._sync.EnterScope())
        {
            ObjectDisposedException.ThrowIf(this._disposed, this);

            if (this._previousKeyBytes is not null)
            {
                CryptographicOperations.ZeroMemory(this._previousKeyBytes);
                this._previousKeyBytes = null;
            }

            string previousPath = $"{this.RootKeyPath}.previous";
            if (File.Exists(previousPath))
            {
                File.Delete(previousPath);
            }

            string rotatingPath = $"{this.RootKeyPath}.rotating";
            if (File.Exists(rotatingPath))
            {
                File.Delete(rotatingPath);
            }
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        using (this._sync.EnterScope())
        {
            if (this._disposed)
            {
                return;
            }

            this._disposed = true;
            CryptographicOperations.ZeroMemory(this._keyBytes);
            if (this._previousKeyBytes is not null)
            {
                CryptographicOperations.ZeroMemory(this._previousKeyBytes);
                this._previousKeyBytes = null;
            }
        }
    }

    /// <summary>
    /// Writes <paramref name="bytes"/> atomically to <paramref name="filePath"/> with restrictive owner-only file permissions
    /// (<c>0600</c> on Unix or restrictive NTFS ACLs on Windows).
    /// </summary>
    /// <param name="filePath">The destination file path.</param>
    /// <param name="bytes">The payload bytes to write.</param>
    /// <param name="overwrite">Whether an existing destination file may be replaced.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous write operation.</returns>
    internal static async Task WriteRestrictedBytesAsync(
        string filePath,
        byte[] bytes,
        bool overwrite,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        ArgumentNullException.ThrowIfNull(bytes);

        string fullPath = Path.GetFullPath(filePath.Trim());
        string? parentDir = Path.GetDirectoryName(fullPath);
        EnsureRestrictedDirectory(parentDir);

        string tempPath = Path.Combine(
            string.IsNullOrWhiteSpace(parentDir) ? "." : parentDir,
            $".{Path.GetFileName(fullPath)}.{Guid.NewGuid():N}.tmp");

        try
        {
            FileStreamOptions streamOptions = CreateRestrictedFileStreamOptions();

            FileStream stream = new(tempPath, streamOptions);
            await using (stream.ConfigureAwait(false))
            {
                if (OperatingSystem.IsWindows())
                {
                    ApplyRestrictiveWindowsFileAcl(tempPath);
                }

                await stream.WriteAsync(bytes, cancellationToken).ConfigureAwait(false);
                await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
            }

            File.Move(tempPath, fullPath, overwrite: overwrite);
            ApplyRestrictedFilePermissions(fullPath);
        }
        finally
        {
            if (File.Exists(tempPath))
            {
                File.Delete(tempPath);
            }
        }
    }

    /// <summary>
    /// Writes <paramref name="bytes"/> synchronously to <paramref name="filePath"/> with restrictive owner-only file permissions.
    /// </summary>
    /// <param name="filePath">The destination file path.</param>
    /// <param name="bytes">The payload bytes to write.</param>
    /// <param name="overwrite">Whether an existing destination file may be replaced.</param>
    private static void WriteRestrictedBytesSync(string filePath, byte[] bytes, bool overwrite)
    {
        if (overwrite && File.Exists(filePath))
        {
            File.Delete(filePath);
        }

        FileStreamOptions streamOptions = CreateRestrictedFileStreamOptions();
        using (FileStream stream = new(filePath, streamOptions))
        {
            if (OperatingSystem.IsWindows())
            {
                ApplyRestrictiveWindowsFileAcl(filePath);
            }

            stream.Write(bytes, 0, bytes.Length);
            stream.Flush(flushToDisk: true);
        }

        ApplyRestrictedFilePermissions(filePath);
    }

    /// <summary>
    /// Creates <see cref="FileStreamOptions"/> configured for exclusive creation and Unix <c>0600</c> permissions when applicable.
    /// </summary>
    /// <returns>The configured <see cref="FileStreamOptions"/> instance.</returns>
    private static FileStreamOptions CreateRestrictedFileStreamOptions()
    {
        FileStreamOptions streamOptions = new()
        {
            Mode = FileMode.CreateNew,
            Access = FileAccess.Write,
            Share = FileShare.None,
        };

        if (!OperatingSystem.IsWindows())
        {
            streamOptions.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        }

        return streamOptions;
    }

    /// <summary>
    /// Applies restrictive file permissions (<c>0600</c> on Unix or protected NTFS ACLs on Windows) to <paramref name="filePath"/>.
    /// </summary>
    /// <param name="filePath">The file path to harden.</param>
    private static void ApplyRestrictedFilePermissions(string filePath)
    {
        if (OperatingSystem.IsWindows())
        {
            ApplyRestrictiveWindowsFileAcl(filePath);
        }
        else
        {
            File.SetUnixFileMode(filePath, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        }
    }

    /// <summary>
    /// Loads the 32-byte key at <paramref name="path"/> or atomically creates one if it does not exist.
    /// </summary>
    /// <param name="path">The resolved root key file path.</param>
    /// <param name="isDpapiProtected">Whether the file is wrapped with Windows DPAPI.</param>
    /// <param name="loggerFactory">The logger factory for DPAPI XML encryption.</param>
    /// <param name="logger">The logger instance for directory permission warnings.</param>
    /// <returns>The validated 32-byte root key buffer.</returns>
    private static byte[] LoadOrCreateKey(
        string path,
        bool isDpapiProtected,
        ILoggerFactory loggerFactory,
        ILogger logger)
    {
        if (File.Exists(path))
        {
            return ReadAndValidateKey(path, isDpapiProtected);
        }

        string? parentDir = Path.GetDirectoryName(path);
        EnsureRestrictedDirectory(parentDir, logger);

        byte[] newKey = RandomNumberGenerator.GetBytes(KeySizeBytes);
        byte[] serializedBytes = SerializeKeyBytes(newKey, isDpapiProtected, loggerFactory);
        string tempPath = Path.Combine(
            string.IsNullOrWhiteSpace(parentDir) ? "." : parentDir,
            $".{Path.GetFileName(path)}.{Guid.NewGuid():N}.tmp");

        try
        {
            FileStreamOptions streamOptions = CreateRestrictedFileStreamOptions();
            using (FileStream stream = new(tempPath, streamOptions))
            {
                if (OperatingSystem.IsWindows())
                {
                    ApplyRestrictiveWindowsFileAcl(tempPath);
                }

                stream.Write(serializedBytes, 0, serializedBytes.Length);
                stream.Flush(flushToDisk: true);
            }

            try
            {
                File.Move(tempPath, path, overwrite: false);
                ApplyRestrictedFilePermissions(path);
                return newKey;
            }
            catch (IOException) when (File.Exists(path))
            {
                CryptographicOperations.ZeroMemory(newKey);
                return ReadAndValidateKey(path, isDpapiProtected);
            }
        }
        catch
        {
            CryptographicOperations.ZeroMemory(newKey);
            throw;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(serializedBytes);
            if (File.Exists(tempPath))
            {
                File.Delete(tempPath);
            }
        }
    }

    /// <summary>
    /// Serializes a 32-byte root key into either DPAPI-wrapped XML or portable Base64 UTF-8 bytes.
    /// </summary>
    /// <param name="keyBytes">The 32-byte root key material.</param>
    /// <param name="isDpapiProtected">Whether to wrap with Windows DPAPI.</param>
    /// <param name="loggerFactory">The logger factory for DPAPI XML encryption.</param>
    /// <returns>The serialized file bytes.</returns>
    private static byte[] SerializeKeyBytes(
        ReadOnlySpan<byte> keyBytes,
        bool isDpapiProtected,
        ILoggerFactory loggerFactory)
    {
        if (isDpapiProtected)
        {
            return !OperatingSystem.IsWindows()
                ? throw new PlatformNotSupportedException("Windows DPAPI root key protection is only supported on Windows.")
                : SerializeDpapiWrappedKey(keyBytes, loggerFactory);
        }

        byte[] encodedUtf8 = new byte[Base64.GetMaxEncodedToUtf8Length(KeySizeBytes)];
        OperationStatus encodeStatus = Base64.EncodeToUtf8(keyBytes, encodedUtf8, out _, out int bytesWritten);
        if (encodeStatus != OperationStatus.Done)
        {
            CryptographicOperations.ZeroMemory(encodedUtf8);
            throw new CryptographicException("Failed to Base64-encode Data Protection root key.");
        }

        if (bytesWritten == encodedUtf8.Length)
        {
            return encodedUtf8;
        }

        byte[] trimmed = encodedUtf8[..bytesWritten];
        CryptographicOperations.ZeroMemory(encodedUtf8);
        return trimmed;
    }

    /// <summary>
    /// Wraps <paramref name="keyBytes"/> in a <c>&lt;dpapiRootKey version="1"&gt;</c> XML payload using <see cref="DpapiXmlEncryptor"/>.
    /// </summary>
    /// <param name="keyBytes">The 32-byte root key material.</param>
    /// <param name="loggerFactory">The logger factory for <see cref="DpapiXmlEncryptor"/>.</param>
    /// <returns>The UTF-8 XML bytes.</returns>
    [SupportedOSPlatform("windows")]
    private static byte[] SerializeDpapiWrappedKey(ReadOnlySpan<byte> keyBytes, ILoggerFactory loggerFactory)
    {
        string base64Key = Convert.ToBase64String(keyBytes);
        XElement plaintextElement = new("rootKey", new XElement("value", base64Key));
        DpapiXmlEncryptor encryptor = new(protectToLocalMachine: false, loggerFactory);
        EncryptedXmlInfo encryptedInfo = encryptor.Encrypt(plaintextElement);

        XElement wrapper = new(
            "dpapiRootKey",
            new XAttribute("version", "1"),
            encryptedInfo.EncryptedElement);
        XDocument document = new(new XDeclaration("1.0", "utf-8", null), wrapper);

        using MemoryStream ms = new();
        document.Save(ms);
        return ms.ToArray();
    }

    /// <summary>
    /// Reads and validates an existing root key file in either DPAPI-wrapped or portable Base64 format.
    /// </summary>
    /// <param name="path">The path to the existing root key file.</param>
    /// <param name="isDpapiProtected">Whether the file is expected to be DPAPI-wrapped XML.</param>
    /// <returns>The decoded 32-byte root key buffer.</returns>
    private static byte[] ReadAndValidateKey(string path, bool isDpapiProtected)
    {
        if (isDpapiProtected)
        {
            return !OperatingSystem.IsWindows()
                ? throw new PlatformNotSupportedException("Windows DPAPI root key protection is only supported on Windows.")
                : ReadAndValidateDpapiKey(path);
        }

        string encoded = File.ReadAllText(path).Trim();
        return string.IsNullOrWhiteSpace(encoded)
            ? throw new CryptographicException($"Data Protection root key file '{path}' is empty.")
            : DecodeAndValidateBase64Key(encoded, path);
    }

    /// <summary>
    /// Reads and unwraps a Windows DPAPI-protected <c>&lt;dpapiRootKey version="1"&gt;</c> file using <see cref="DpapiXmlDecryptor"/>.
    /// </summary>
    /// <param name="path">The DPAPI root key file path.</param>
    /// <returns>The unwrapped 32-byte root key buffer.</returns>
    [SupportedOSPlatform("windows")]
    private static byte[] ReadAndValidateDpapiKey(string path)
    {
        XDocument document;
        try
        {
            document = XDocument.Load(path);
        }
        catch (Exception ex) when (ex is XmlException or InvalidOperationException)
        {
            throw new CryptographicException($"DPAPI root key file '{path}' does not contain valid XML.", ex);
        }

        XElement? root = document.Root;
        if (root is null
            || !string.Equals(root.Name.LocalName, "dpapiRootKey", StringComparison.Ordinal)
            || !string.Equals(root.Attribute("version")?.Value, "1", StringComparison.Ordinal))
        {
            throw new CryptographicException($"DPAPI root key file '{path}' has an invalid root element or version.");
        }

        XElement? encryptedElement = root.Elements().FirstOrDefault() ?? throw new CryptographicException($"DPAPI root key file '{path}' is missing its encrypted payload element.");
        DpapiXmlDecryptor decryptor = new();
        XElement decrypted = decryptor.Decrypt(encryptedElement);
        string? base64 = decrypted.Element("value")?.Value?.Trim();
        return string.IsNullOrWhiteSpace(base64)
            ? throw new CryptographicException($"DPAPI root key file '{path}' decrypted payload is missing the key value.")
            : DecodeAndValidateBase64Key(base64, path);
    }

    /// <summary>
    /// Base64-decodes and validates a 32-byte root key string.
    /// </summary>
    /// <param name="encoded">The trimmed Base64 key string.</param>
    /// <param name="path">The source file path for error diagnostics.</param>
    /// <returns>The decoded 32-byte root key buffer.</returns>
    private static byte[] DecodeAndValidateBase64Key(string encoded, string path)
    {
        byte[] decoded;
        try
        {
            decoded = Convert.FromBase64String(encoded);
        }
        catch (FormatException ex)
        {
            throw new CryptographicException($"Data Protection root key file '{path}' does not contain valid Base64 key material.", ex);
        }

        if (decoded.Length != KeySizeBytes)
        {
            CryptographicOperations.ZeroMemory(decoded);
            throw new CryptographicException($"Data Protection root key at '{path}' must be {KeySizeBytes} bytes (256 bits), but was {decoded.Length} bytes.");
        }

        return decoded;
    }

    /// <summary>
    /// Ensures <paramref name="directoryPath"/> exists and applies restrictive owner/admin permissions.
    /// </summary>
    /// <param name="directoryPath">The directory path to create and harden.</param>
    /// <param name="logger">Optional logger notified when permissions on an existing Unix directory cannot be tightened.</param>
    private static void EnsureRestrictedDirectory(string? directoryPath, ILogger? logger = null) => EnsureRestrictedDirectory(
            directoryPath,
            OperatingSystem.IsWindows(),
            static (path, mode) =>
            {
                if (!OperatingSystem.IsWindows())
                {
                    File.SetUnixFileMode(path, mode);
                }
            },
            logger);

    /// <summary>
    /// Ensures <paramref name="directoryPath"/> exists and applies restrictive owner/admin permissions
    /// using the supplied platform selector and Unix permission setter.
    /// </summary>
    /// <param name="directoryPath">The directory path to create and harden.</param>
    /// <param name="isWindows">Whether to apply Windows NTFS ACL logic instead of Unix file mode hardening.</param>
    /// <param name="setUnixFileMode">Delegate used to apply Unix directory mode bits on non-Windows platforms.</param>
    /// <param name="logger">Optional logger notified when permissions on an existing Unix directory cannot be tightened.</param>
    /// <remarks>
    /// <para>
    /// On non-Windows hosts, pre-existing bind-mounted directories owned by another UID return <c>EPERM</c>
    /// (<see cref="UnauthorizedAccessException"/>) from <c>chmod(2)</c>. Those warnings are logged and tolerated
    /// because key files created inside the directory still receive <c>0600</c> permissions.
    /// </para>
    /// </remarks>
    internal static void EnsureRestrictedDirectory(
        string? directoryPath,
        bool isWindows,
        Action<string, UnixFileMode>? setUnixFileMode,
        ILogger? logger = null)
    {
        if (string.IsNullOrWhiteSpace(directoryPath))
        {
            return;
        }

        if (!isWindows)
        {
            ArgumentNullException.ThrowIfNull(setUnixFileMode);
        }

        bool directoryExisted = Directory.Exists(directoryPath);
        _ = Directory.CreateDirectory(directoryPath);

        if (!isWindows)
        {
            try
            {
                setUnixFileMode!(
                    directoryPath,
                    UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            }
            catch (UnauthorizedAccessException ex) when (directoryExisted)
            {
                if (logger is not null)
                {
                    LogUnixDirectoryPermissionsSkipped(logger, directoryPath, ex);
                }
            }
        }
        else if (!directoryExisted && OperatingSystem.IsWindows())
        {
            ApplyRestrictiveWindowsDirectoryAcl(directoryPath);
        }
    }

    /// <summary>
    /// Applies a protected NTFS DACL to <paramref name="filePath"/> granting <see cref="FileSystemRights.FullControl"/>
    /// solely to the current Windows user, <c>LocalSystem</c>, and <c>BuiltinAdministrators</c>.
    /// </summary>
    /// <param name="filePath">The file path whose NTFS ACL should be hardened.</param>
    [SupportedOSPlatform("windows")]
    private static void ApplyRestrictiveWindowsFileAcl(string filePath)
    {
        FileSecurity security = new();
        security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);

        foreach (SecurityIdentifier sid in GetAuthorizedWindowsSids())
        {
            security.AddAccessRule(new FileSystemAccessRule(
                sid,
                FileSystemRights.FullControl,
                AccessControlType.Allow));
        }

        new FileInfo(filePath).SetAccessControl(security);
    }

    /// <summary>
    /// Applies a protected NTFS DACL to <paramref name="directoryPath"/> granting <see cref="FileSystemRights.FullControl"/>
    /// solely to the current Windows user, <c>LocalSystem</c>, and <c>BuiltinAdministrators</c>.
    /// </summary>
    /// <param name="directoryPath">The directory path whose NTFS ACL should be hardened.</param>
    [SupportedOSPlatform("windows")]
    private static void ApplyRestrictiveWindowsDirectoryAcl(string directoryPath)
    {
        DirectorySecurity security = new();
        security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);

        foreach (SecurityIdentifier sid in GetAuthorizedWindowsSids())
        {
            security.AddAccessRule(new FileSystemAccessRule(
                sid,
                FileSystemRights.FullControl,
                InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit,
                PropagationFlags.None,
                AccessControlType.Allow));
        }

        new DirectoryInfo(directoryPath).SetAccessControl(security);
    }

    /// <summary>
    /// Returns the distinct Windows security identifiers authorized to access local Data Protection key artifacts.
    /// </summary>
    /// <returns>The deduplicated list of authorized <see cref="SecurityIdentifier"/> instances.</returns>
    [SupportedOSPlatform("windows")]
    private static List<SecurityIdentifier> GetAuthorizedWindowsSids()
    {
        List<SecurityIdentifier> sids = [];
        HashSet<SecurityIdentifier> seen = [];

        using WindowsIdentity identity = WindowsIdentity.GetCurrent();
        if (identity.User is not null && seen.Add(identity.User))
        {
            sids.Add(identity.User);
        }

        SecurityIdentifier localSystem = new(WellKnownSidType.LocalSystemSid, domainSid: null);
        if (seen.Add(localSystem))
        {
            sids.Add(localSystem);
        }

        SecurityIdentifier builtinAdmins = new(WellKnownSidType.BuiltinAdministratorsSid, domainSid: null);
        if (seen.Add(builtinAdmins))
        {
            sids.Add(builtinAdmins);
        }

        return sids;
    }

    /// <summary>
    /// Logs a warning when Unix <c>0700</c> permissions cannot be applied to a pre-existing directory.
    /// </summary>
    /// <param name="logger">The logger instance.</param>
    /// <param name="directoryPath">The existing directory whose mode bits could not be tightened.</param>
    /// <param name="exception">The <see cref="UnauthorizedAccessException"/> raised while setting permissions.</param>
    [LoggerMessage(
        Level = LogLevel.Warning,
        Message = "Could not apply 0700 permissions to existing directory '{DirectoryPath}'. Proceeding because key files are created with 0600 permissions.")]
    private static partial void LogUnixDirectoryPermissionsSkipped(
        ILogger logger,
        string directoryPath,
        Exception exception);
}
