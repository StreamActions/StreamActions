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

using StreamActions.Core.Configuration;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace StreamActions.Core.Plugins;

/// <summary>
/// Validates, hashes, safely extracts, and verifies <c>.saplugin</c> ZIP archives against
/// zip-slip traversal, symlinks, zip bombs, host-shared assembly bundling, SemVer API compatibility,
/// and NIST IR 8547 PQC-first signature policies.
/// </summary>
/// <remarks>
/// Initializes a new instance of the <see cref="PluginArchiveValidator"/> class.
/// </remarks>
/// <param name="signatureService">Optional signature verification service (defaults to a new instance).</param>
public sealed partial class PluginArchiveValidator(PluginSignatureService? signatureService = null)
{
    /// <summary>
    /// Default maximum permitted compressed <c>.saplugin</c> archive size (50 MiB).
    /// </summary>
    public const long DefaultMaxArchiveBytes = 50L * 1024L * 1024L;

    /// <summary>
    /// Default maximum permitted total uncompressed payload size across all archive entries (200 MiB).
    /// </summary>
    public const long DefaultMaxUncompressedBytes = 200L * 1024L * 1024L;

    /// <summary>
    /// Maximum number of entries permitted inside a single <c>.saplugin</c> archive.
    /// </summary>
    public const int MaxEntryCount = 4096;

    /// <summary>
    /// Maximum permitted size of <c>plugin.json</c> (1 MiB).
    /// </summary>
    public const int MaxManifestBytes = 1024 * 1024;

    /// <summary>
    /// Required manifest filename at the archive root.
    /// </summary>
    public const string PluginManifestFileName = "plugin.json";

    /// <summary>
    /// Default host plugin SDK API version used when no explicit version is supplied.
    /// </summary>
    public static readonly Version DefaultHostApiVersion = new(1, 0, 0);

    /// <summary>
    /// Shared JSON serializer options for parsing <c>plugin.json</c> manifests.
    /// </summary>
    private static readonly JsonSerializerOptions _manifestJsonOptions = new(JsonSerializerDefaults.Web)
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Disallow,
        AllowTrailingCommas = false,
    };

    /// <summary>
    /// Unix file type mask in ZIP external attributes.
    /// </summary>
    private const uint _unixFileTypeMask = 0xF000u;

    /// <summary>
    /// Unix symlink file type bit pattern (<c>S_IFLNK</c>) in ZIP external attributes.
    /// </summary>
    private const uint _unixSymlinkType = 0xA000u;

    /// <summary>
    /// Signature verification service used during package validation.
    /// </summary>
    private readonly PluginSignatureService _signatureService = signatureService ?? new PluginSignatureService();

    /// <summary>
    /// Determines whether <paramref name="pluginId"/> is a valid lowercase plugin slug identifier (<c>^[a-z0-9][a-z0-9._-]{1,63}$</c>).
    /// </summary>
    /// <param name="pluginId">The candidate plugin identifier.</param>
    /// <returns><see langword="true"/> if valid; otherwise, <see langword="false"/>.</returns>
    public static bool IsValidPluginId(string? pluginId) =>
        !string.IsNullOrWhiteSpace(pluginId) && PluginIdRegex().IsMatch(pluginId.Trim());

    /// <summary>
    /// Compares two valid SemVer 2.0.0 strings according to SemVer precedence rules (including pre-release identifiers).
    /// </summary>
    /// <param name="left">The left semantic version string.</param>
    /// <param name="right">The right semantic version string.</param>
    /// <returns>A negative integer if <paramref name="left"/> &lt; <paramref name="right"/>, 0 if equal, or positive if &gt;.</returns>
    public static int CompareSemVer(string left, string right)
    {
        if (!TryParseSemVerComponents(left, out int leftMajor, out int leftMinor, out int leftPatch, out string? leftPreRelease))
        {
            throw new ArgumentException($"Invalid SemVer version '{left}'.", nameof(left));
        }

        if (!TryParseSemVerComponents(right, out int rightMajor, out int rightMinor, out int rightPatch, out string? rightPreRelease))
        {
            throw new ArgumentException($"Invalid SemVer version '{right}'.", nameof(right));
        }

        int cmp = leftMajor.CompareTo(rightMajor);
        if (cmp != 0)
        {
            return cmp;
        }

        cmp = leftMinor.CompareTo(rightMinor);
        if (cmp != 0)
        {
            return cmp;
        }

        cmp = leftPatch.CompareTo(rightPatch);
        if (cmp != 0)
        {
            return cmp;
        }

        if (string.IsNullOrEmpty(leftPreRelease) && string.IsNullOrEmpty(rightPreRelease))
        {
            return 0;
        }

        if (string.IsNullOrEmpty(leftPreRelease))
        {
            return 1;
        }

        if (string.IsNullOrEmpty(rightPreRelease))
        {
            return -1;
        }

        string[] leftParts = leftPreRelease.Split('.');
        string[] rightParts = rightPreRelease.Split('.');
        int minLen = Math.Min(leftParts.Length, rightParts.Length);
        for (int i = 0; i < minLen; i++)
        {
            bool leftIsNum = long.TryParse(leftParts[i], System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out long leftNum);
            bool rightIsNum = long.TryParse(rightParts[i], System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out long rightNum);

            if (leftIsNum && rightIsNum)
            {
                int numCmp = leftNum.CompareTo(rightNum);
                if (numCmp != 0)
                {
                    return numCmp;
                }
            }
            else if (leftIsNum != rightIsNum)
            {
                return leftIsNum ? -1 : 1;
            }
            else
            {
                int strCmp = string.CompareOrdinal(leftParts[i], rightParts[i]);
                if (strCmp != 0)
                {
                    return strCmp;
                }
            }
        }

        return leftParts.Length.CompareTo(rightParts.Length);
    }

    /// <summary>
    /// Parses a SemVer 2.0.0 string into major, minor, patch, and optional pre-release components.
    /// </summary>
    /// <param name="value">The SemVer string.</param>
    /// <param name="major">Receives the major version.</param>
    /// <param name="minor">Receives the minor version.</param>
    /// <param name="patch">Receives the patch version.</param>
    /// <param name="preRelease">Receives the optional pre-release label.</param>
    /// <returns><see langword="true"/> if valid SemVer; otherwise, <see langword="false"/>.</returns>
    private static bool TryParseSemVerComponents(
        string? value,
        out int major,
        out int minor,
        out int patch,
        out string? preRelease)
    {
        major = 0;
        minor = 0;
        patch = 0;
        preRelease = null;

        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }

        Match match = SemVerRegex().Match(value.Trim());
        if (!match.Success)
        {
            return false;
        }

        if (!int.TryParse(match.Groups[1].Value, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out major)
            || !int.TryParse(match.Groups[2].Value, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out minor)
            || !int.TryParse(match.Groups[3].Value, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out patch))
        {
            return false;
        }

        preRelease = match.Groups[4].Success ? match.Groups[4].Value : null;
        return true;
    }

    /// <summary>
    /// Determines whether a plugin's targeted <paramref name="pluginApiVersion"/> is compatible with <paramref name="hostApiVersion"/>.
    /// </summary>
    /// <param name="pluginApiVersion">The plugin SDK API version declared in <c>plugin.json</c>.</param>
    /// <param name="hostApiVersion">The running host SDK API version.</param>
    /// <returns><see langword="true"/> when <c>pluginApiVersion.Major == hostApiVersion.Major</c> and <c>pluginApiVersion.Minor &lt;= hostApiVersion.Minor</c>; otherwise, <see langword="false"/>.</returns>
    public static bool IsApiVersionCompatible(Version pluginApiVersion, Version hostApiVersion)
    {
        ArgumentNullException.ThrowIfNull(pluginApiVersion);
        ArgumentNullException.ThrowIfNull(hostApiVersion);

        return (pluginApiVersion.Major == hostApiVersion.Major)
            && (pluginApiVersion.Minor <= hostApiVersion.Minor);
    }

    /// <summary>
    /// Validates and extracts a <c>.saplugin</c> archive stream safely into <paramref name="destinationDirectory"/>.
    /// </summary>
    /// <param name="archiveStream">The readable <c>.saplugin</c> ZIP archive stream.</param>
    /// <param name="destinationDirectory">The target extraction directory.</param>
    /// <param name="maxArchiveBytes">The maximum permitted compressed archive size in bytes.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="PluginArchiveVerificationResult"/> describing extraction success or failure.</returns>
    public static async ValueTask<PluginArchiveVerificationResult> ExtractSafelyAsync(
        Stream archiveStream,
        string destinationDirectory,
        long maxArchiveBytes = DefaultMaxArchiveBytes,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(archiveStream);
        ArgumentException.ThrowIfNullOrWhiteSpace(destinationDirectory);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(maxArchiveBytes, 0L);

        (bool readSucceeded, MemoryStream? bufferedArchive, string? sha256Hex, string? readFailure) =
            await BufferAndHashArchiveAsync(archiveStream, maxArchiveBytes, cancellationToken).ConfigureAwait(false);

        if (!readSucceeded || bufferedArchive is null || sha256Hex is null)
        {
            return new PluginArchiveVerificationResult(
                IsValid: false,
                FailureReason: readFailure ?? "Failed to read plugin archive stream.");
        }

        await using (bufferedArchive.ConfigureAwait(false))
        {
            string fullDestinationRoot = Path.GetFullPath(destinationDirectory);
            string rootWithSeparator = fullDestinationRoot.EndsWith(Path.DirectorySeparatorChar)
                ? fullDestinationRoot
                : fullDestinationRoot + Path.DirectorySeparatorChar;

            (bool validArchive, PluginPackageManifest? manifest, _, string? validationFailure) =
                await ValidateArchiveInternalAsync(
                    bufferedArchive,
                    fullDestinationRoot,
                    rootWithSeparator,
                    DefaultMaxUncompressedBytes,
                    cancellationToken).ConfigureAwait(false);

            if (!validArchive || manifest is null)
            {
                return new PluginArchiveVerificationResult(
                    IsValid: false,
                    Manifest: manifest,
                    Sha256: sha256Hex,
                    FailureReason: validationFailure);
            }

            bufferedArchive.Position = 0;
            using ZipArchive archive = new(bufferedArchive, ZipArchiveMode.Read, leaveOpen: true);

            _ = Directory.CreateDirectory(fullDestinationRoot);
            List<string> createdFiles = [];
            long totalExtractedBytes = 0;
            byte[] copyBuffer = new byte[81920];

            try
            {
                foreach (ZipArchiveEntry entry in archive.Entries)
                {
                    cancellationToken.ThrowIfCancellationRequested();

                    if (!TryResolveSafeRelativePath(entry.FullName, fullDestinationRoot, rootWithSeparator, out bool isDirectory, out string? targetPath, out string? pathError))
                    {
                        CleanupExtractedFiles(createdFiles);
                        return new PluginArchiveVerificationResult(
                            IsValid: false,
                            Manifest: manifest,
                            Sha256: sha256Hex,
                            FailureReason: pathError);
                    }

                    if (isDirectory)
                    {
                        _ = Directory.CreateDirectory(targetPath!);
                        continue;
                    }

                    string? parentDir = Path.GetDirectoryName(targetPath);
                    if (!string.IsNullOrEmpty(parentDir))
                    {
                        _ = Directory.CreateDirectory(parentDir);
                    }

                    Stream entryStream = await entry.OpenAsync(cancellationToken).ConfigureAwait(false);
                    await using (entryStream.ConfigureAwait(false))
                    {
                        FileStream outputStream = new(targetPath!, FileMode.Create, FileAccess.Write, FileShare.None, 81920, useAsync: true);
                        await using (outputStream.ConfigureAwait(false))
                        {
                            createdFiles.Add(targetPath!);

                            while (true)
                            {
                                int bytesRead = await entryStream.ReadAsync(copyBuffer, cancellationToken).ConfigureAwait(false);
                                if (bytesRead == 0)
                                {
                                    break;
                                }

                                totalExtractedBytes += bytesRead;
                                if (totalExtractedBytes > DefaultMaxUncompressedBytes)
                                {
                                    await outputStream.DisposeAsync().ConfigureAwait(false);
                                    CleanupExtractedFiles(createdFiles);
                                    return new PluginArchiveVerificationResult(
                                        IsValid: false,
                                        Manifest: manifest,
                                        Sha256: sha256Hex,
                                        FailureReason: $"Archive uncompressed payload exceeded maximum limit of {DefaultMaxUncompressedBytes} bytes.");
                                }

                                await outputStream.WriteAsync(copyBuffer.AsMemory(0, bytesRead), cancellationToken).ConfigureAwait(false);
                            }
                        }
                    }
                }
            }
            catch (Exception ex) when (ex is InvalidDataException or IOException)
            {
                CleanupExtractedFiles(createdFiles);
                return new PluginArchiveVerificationResult(
                    IsValid: false,
                    Manifest: manifest,
                    Sha256: sha256Hex,
                    FailureReason: $"Failed to extract plugin archive cleanly: {ex.Message}");
            }

            return new PluginArchiveVerificationResult(
                IsValid: true,
                Manifest: manifest,
                Sha256: sha256Hex,
                IsUnsigned: true);
        }
    }

    /// <summary>
    /// Validates a <c>.saplugin</c> archive stream, checks host API compatibility, and verifies its signature envelope under host policy.
    /// </summary>
    /// <param name="archiveStream">The readable <c>.saplugin</c> archive stream.</param>
    /// <param name="signatureEnvelope">The optional detached signature envelope.</param>
    /// <param name="trustedKeys">The configured trusted publisher keys.</param>
    /// <param name="securityOptions">Optional host security bootstrap options.</param>
    /// <param name="hostApiVersion">Optional host plugin API version (defaults to <see cref="DefaultHostApiVersion"/>).</param>
    /// <param name="maxArchiveBytes">Optional archive size ceiling override (defaults to <see cref="SecurityBootstrapOptions.MaxPluginArchiveBytes"/>).</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="PluginArchiveVerificationResult"/> detailing archive, manifest, and signature verification status.</returns>
    public async ValueTask<PluginArchiveVerificationResult> ValidateAndVerifyPackageAsync(
        Stream archiveStream,
        PluginSignatureEnvelope? signatureEnvelope = null,
        IReadOnlyCollection<PluginTrustedKey>? trustedKeys = null,
        SecurityBootstrapOptions? securityOptions = null,
        Version? hostApiVersion = null,
        long? maxArchiveBytes = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(archiveStream);

        SecurityBootstrapOptions effectiveSecurity = securityOptions ?? new SecurityBootstrapOptions();
        long effectiveMaxArchiveBytes = maxArchiveBytes ?? effectiveSecurity.MaxPluginArchiveBytes;
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(effectiveMaxArchiveBytes, 0L);

        Version effectiveHostApiVersion = hostApiVersion ?? DefaultHostApiVersion;

        (bool readSucceeded, MemoryStream? bufferedArchive, string? sha256Hex, string? readFailure) =
            await BufferAndHashArchiveAsync(archiveStream, effectiveMaxArchiveBytes, cancellationToken).ConfigureAwait(false);

        if (!readSucceeded || bufferedArchive is null || sha256Hex is null)
        {
            return new PluginArchiveVerificationResult(
                IsValid: false,
                FailureReason: readFailure ?? "Failed to read plugin archive stream.");
        }

        await using (bufferedArchive.ConfigureAwait(false))
        {
            string virtualRoot = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "sa-plugin-validate"));
            string virtualRootWithSep = virtualRoot.EndsWith(Path.DirectorySeparatorChar)
                ? virtualRoot
                : virtualRoot + Path.DirectorySeparatorChar;

            (bool validArchive, PluginPackageManifest? manifest, Version? parsedApiVersion, string? validationFailure) =
                await ValidateArchiveInternalAsync(
                    bufferedArchive,
                    virtualRoot,
                    virtualRootWithSep,
                    DefaultMaxUncompressedBytes,
                    cancellationToken).ConfigureAwait(false);

            if (!validArchive || manifest is null || parsedApiVersion is null)
            {
                return new PluginArchiveVerificationResult(
                    IsValid: false,
                    Manifest: manifest,
                    Sha256: sha256Hex,
                    FailureReason: validationFailure);
            }

            if (!IsApiVersionCompatible(parsedApiVersion, effectiveHostApiVersion))
            {
                return new PluginArchiveVerificationResult(
                    IsValid: false,
                    Manifest: manifest,
                    Sha256: sha256Hex,
                    FailureReason: $"Plugin '{manifest.Id}' targets pluginApiVersion {parsedApiVersion}, which is incompatible with host API version {effectiveHostApiVersion}.");
            }

            if (signatureEnvelope is null)
            {
                PluginTrustDecision unsignedDecision = PluginTrustEvaluator.Evaluate(
                    effectiveSecurity,
                    isExternal: true,
                    isSigned: false);

                return !unsignedDecision.IsAllowed
                    ? new PluginArchiveVerificationResult(
                        IsValid: false,
                        Manifest: manifest,
                        Sha256: sha256Hex,
                        IsUnsigned: true,
                        FailureReason: unsignedDecision.RejectionReason)
                    : new PluginArchiveVerificationResult(
                        IsValid: true,
                        Manifest: manifest,
                        Sha256: sha256Hex,
                        IsUnsigned: true,
                        WarningMessage: "Plugin package is unsigned and allowed only because Bootstrap:Security:AllowUnsignedLocalPlugins is enabled.");
            }

            if (!string.Equals(signatureEnvelope.PluginId?.Trim(), manifest.Id, StringComparison.Ordinal)
                || !string.Equals(signatureEnvelope.Version?.Trim(), manifest.Version, StringComparison.Ordinal))
            {
                return new PluginArchiveVerificationResult(
                    IsValid: false,
                    Manifest: manifest,
                    Sha256: sha256Hex,
                    IsUnsigned: false,
                    FailureReason: "Signature envelope pluginId or version does not match plugin.json manifest metadata.");
            }

            PluginSignatureVerificationResult sigResult = this._signatureService.VerifyEnvelope(
                sha256Hex,
                signatureEnvelope,
                trustedKeys ?? [],
                effectiveSecurity.PluginSignaturePolicy);

            if (!sigResult.IsValid)
            {
                return new PluginArchiveVerificationResult(
                    IsValid: false,
                    Manifest: manifest,
                    Sha256: sha256Hex,
                    IsUnsigned: false,
                    SignatureResult: sigResult,
                    FailureReason: sigResult.FailureReason);
            }

            PluginTrustDecision signedDecision = PluginTrustEvaluator.Evaluate(
                effectiveSecurity,
                isExternal: true,
                isSigned: true);

            return !signedDecision.IsAllowed
                ? new PluginArchiveVerificationResult(
                    IsValid: false,
                    Manifest: manifest,
                    Sha256: sha256Hex,
                    IsUnsigned: false,
                    SignatureResult: sigResult,
                    FailureReason: signedDecision.RejectionReason)
                : new PluginArchiveVerificationResult(
                    IsValid: true,
                    Manifest: manifest,
                    Sha256: sha256Hex,
                    IsUnsigned: false,
                    SignatureResult: sigResult,
                    WarningMessage: sigResult.WarningMessage);
        }
    }

    /// <summary>
    /// Validates a semantic version string and extracts its <c>Major.Minor.Patch</c> numeric <see cref="Version"/>.
    /// </summary>
    /// <param name="value">The SemVer string.</param>
    /// <param name="version">Receives the parsed <see cref="Version"/> on success.</param>
    /// <returns><see langword="true"/> if valid SemVer; otherwise, <see langword="false"/>.</returns>
    public static bool TryParseSemVer(string? value, out Version? version)
    {
        version = null;
        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }

        Match match = SemVerRegex().Match(value.Trim());
        if (!match.Success)
        {
            return false;
        }

        if (!int.TryParse(match.Groups[1].Value, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out int major)
            || !int.TryParse(match.Groups[2].Value, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out int minor)
            || !int.TryParse(match.Groups[3].Value, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out int patch))
        {
            return false;
        }

        version = new Version(major, minor, patch);
        return true;
    }

    /// <summary>
    /// Determines whether an archive entry filename represents a host-shared assembly that plugins must not bundle.
    /// </summary>
    /// <param name="fileName">The archive entry file name.</param>
    /// <returns><see langword="true"/> if the assembly is host-shared and forbidden; otherwise, <see langword="false"/>.</returns>
    public static bool IsBlockedHostAssembly(string? fileName) => !string.IsNullOrWhiteSpace(fileName) && fileName.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) && (string.Equals(fileName, "StreamActions.Abstractions.dll", StringComparison.OrdinalIgnoreCase)
            || string.Equals(fileName, "StreamActions.Web.Abstractions.dll", StringComparison.OrdinalIgnoreCase)
            || string.Equals(fileName, "StreamActions.Common.dll", StringComparison.OrdinalIgnoreCase)
            || fileName.StartsWith("Microsoft.Extensions.", StringComparison.OrdinalIgnoreCase)
            || fileName.StartsWith("Microsoft.AspNetCore.", StringComparison.OrdinalIgnoreCase)
            || fileName.StartsWith("System.", StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Reads <paramref name="archiveStream"/> into a seekable <see cref="MemoryStream"/> up to <paramref name="maxArchiveBytes"/>
    /// while computing a single-pass streaming SHA-256 digest.
    /// </summary>
    /// <param name="archiveStream">The source archive stream.</param>
    /// <param name="maxArchiveBytes">The maximum compressed archive size in bytes.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The buffered stream and lowercase SHA-256 hex digest, or a failure message.</returns>
    private static async ValueTask<(bool Succeeded, MemoryStream? BufferedStream, string? Sha256Hex, string? FailureReason)> BufferAndHashArchiveAsync(
        Stream archiveStream,
        long maxArchiveBytes,
        CancellationToken cancellationToken)
    {
        if (archiveStream.CanSeek && (archiveStream.Length > maxArchiveBytes))
        {
            return (false, null, null, $"Plugin archive size {archiveStream.Length} bytes exceeds the maximum allowed limit of {maxArchiveBytes} bytes.");
        }

        MemoryStream buffered = new();
        try
        {
            using IncrementalHash sha256 = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            byte[] buffer = new byte[81920];
            long totalRead = 0;

            while (true)
            {
                int read = await archiveStream.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
                if (read == 0)
                {
                    break;
                }

                totalRead += read;
                if (totalRead > maxArchiveBytes)
                {
                    await buffered.DisposeAsync().ConfigureAwait(false);
                    return (false, null, null, $"Plugin archive exceeded the maximum allowed limit of {maxArchiveBytes} bytes.");
                }

                sha256.AppendData(buffer, 0, read);
                await buffered.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
            }

            if (totalRead == 0)
            {
                await buffered.DisposeAsync().ConfigureAwait(false);
                return (false, null, null, "Plugin archive stream is empty.");
            }

            byte[] hash = sha256.GetHashAndReset();
            buffered.Position = 0;
            return (true, buffered, Convert.ToHexStringLower(hash), null);
        }
        catch
        {
            await buffered.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    /// <summary>
    /// Validates ZIP structure, entry paths, symlinks, uncompressed sizes, blocked assemblies, and <c>plugin.json</c> manifest.
    /// </summary>
    /// <param name="bufferedArchive">The seekable buffered archive stream.</param>
    /// <param name="destinationRootFullPath">The normalized destination root path.</param>
    /// <param name="destinationRootWithSeparator">The destination root path guaranteed to end with a directory separator.</param>
    /// <param name="maxUncompressedBytes">The total uncompressed byte limit.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>Validation status, parsed manifest, parsed API version, and failure reason if invalid.</returns>
    private static async ValueTask<(bool IsValid, PluginPackageManifest? Manifest, Version? ApiVersion, string? FailureReason)> ValidateArchiveInternalAsync(
        MemoryStream bufferedArchive,
        string destinationRootFullPath,
        string destinationRootWithSeparator,
        long maxUncompressedBytes,
        CancellationToken cancellationToken)
    {
        try
        {
            using ZipArchive archive = new(bufferedArchive, ZipArchiveMode.Read, leaveOpen: true);
            if (archive.Entries.Count == 0)
            {
                return (false, null, null, "Plugin archive contains no entries.");
            }

            if (archive.Entries.Count > MaxEntryCount)
            {
                return (false, null, null, $"Plugin archive entry count {archive.Entries.Count} exceeds maximum limit of {MaxEntryCount}.");
            }

            long declaredUncompressedTotal = 0;
            long actualUncompressedTotal = 0;
            ZipArchiveEntry? manifestEntry = null;
            HashSet<string> normalizedArchiveFiles = new(StringComparer.OrdinalIgnoreCase);
            byte[] drainBuffer = new byte[81920];

            foreach (ZipArchiveEntry entry in archive.Entries)
            {
                cancellationToken.ThrowIfCancellationRequested();

                if (IsUnixSymlink(entry))
                {
                    return (false, null, null, $"Plugin archive entry '{entry.FullName}' is a Unix symbolic link, which is forbidden.");
                }

                if (!TryResolveSafeRelativePath(entry.FullName, destinationRootFullPath, destinationRootWithSeparator, out bool isDirectory, out _, out string? pathFailure))
                {
                    return (false, null, null, pathFailure);
                }

                if (entry.Length < 0)
                {
                    return (false, null, null, $"Plugin archive entry '{entry.FullName}' has an invalid negative length.");
                }

                declaredUncompressedTotal += entry.Length;
                if (declaredUncompressedTotal > maxUncompressedBytes)
                {
                    return (false, null, null, $"Plugin archive uncompressed size exceeds the maximum limit of {maxUncompressedBytes} bytes.");
                }

                if (isDirectory)
                {
                    continue;
                }

                string normalizedRelative = entry.FullName.TrimEnd('/');
                string fileName = Path.GetFileName(normalizedRelative);
                if (IsBlockedHostAssembly(fileName))
                {
                    return (false, null, null, $"Plugin archive bundles host-shared assembly '{fileName}', which is forbidden.");
                }

                _ = normalizedArchiveFiles.Add(normalizedRelative);

                if (string.Equals(normalizedRelative, PluginManifestFileName, StringComparison.OrdinalIgnoreCase))
                {
                    if (manifestEntry is not null)
                    {
                        return (false, null, null, "Plugin archive contains duplicate plugin.json manifest entries.");
                    }

                    manifestEntry = entry;
                }

                try
                {
                    Stream entryStream = await entry.OpenAsync(cancellationToken).ConfigureAwait(false);
                    await using (entryStream.ConfigureAwait(false))
                    {
                        while (true)
                        {
                            int read = await entryStream.ReadAsync(drainBuffer, cancellationToken).ConfigureAwait(false);
                            if (read == 0)
                            {
                                break;
                            }

                            actualUncompressedTotal += read;
                            if (actualUncompressedTotal > maxUncompressedBytes)
                            {
                                return (false, null, null, $"Plugin archive decompressed payload exceeded the maximum limit of {maxUncompressedBytes} bytes.");
                            }
                        }
                    }
                }
                catch (InvalidDataException)
                {
                    return (false, null, null, $"Plugin archive entry '{entry.FullName}' contains corrupted compressed data.");
                }
            }

            if (manifestEntry is null)
            {
                return (false, null, null, "Plugin archive is missing required root plugin.json manifest.");
            }

            if (manifestEntry.Length > MaxManifestBytes)
            {
                return (false, null, null, $"Manifest plugin.json exceeds maximum permitted size of {MaxManifestBytes} bytes.");
            }

            PluginPackageManifest? manifest;
            try
            {
                Stream manifestStream = await manifestEntry.OpenAsync(cancellationToken).ConfigureAwait(false);
                await using (manifestStream.ConfigureAwait(false))
                {
                    using MemoryStream manifestMemory = new();
                    byte[] buffer = new byte[8192];
                    int manifestBytes = 0;

                    while (true)
                    {
                        int read = await manifestStream.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
                        if (read == 0)
                        {
                            break;
                        }

                        manifestBytes += read;
                        if (manifestBytes > MaxManifestBytes)
                        {
                            return (false, null, null, $"Manifest plugin.json exceeds maximum permitted size of {MaxManifestBytes} bytes.");
                        }

                        await manifestMemory.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
                    }

                    manifestMemory.Position = 0;
                    manifest = await JsonSerializer.DeserializeAsync<PluginPackageManifest>(
                        manifestMemory,
                        _manifestJsonOptions,
                        cancellationToken).ConfigureAwait(false);
                }
            }
            catch (JsonException ex)
            {
                return (false, null, null, $"Manifest plugin.json is invalid JSON: {ex.Message}");
            }

            if (manifest is null)
            {
                return (false, null, null, "Manifest plugin.json deserialized to null.");
            }

            return !ValidateManifestFields(manifest, normalizedArchiveFiles, out Version? apiVersion, out string? manifestFailure)
                ? (false, manifest, null, manifestFailure)
                : (true, manifest, apiVersion, null);
        }
        catch (InvalidDataException)
        {
            return (false, null, null, "Plugin package is not a valid ZIP archive.");
        }
    }

    /// <summary>
    /// Validates parsed <see cref="PluginPackageManifest"/> fields and verifies the entry assembly exists in the archive.
    /// </summary>
    /// <param name="manifest">The parsed manifest.</param>
    /// <param name="archiveFiles">The normalized set of archive file paths.</param>
    /// <param name="apiVersion">Receives the parsed <see cref="PluginPackageManifest.PluginApiVersion"/>.</param>
    /// <param name="failureReason">Receives the failure reason if invalid.</param>
    /// <returns><see langword="true"/> if valid; otherwise, <see langword="false"/>.</returns>
    private static bool ValidateManifestFields(
        PluginPackageManifest manifest,
        HashSet<string> archiveFiles,
        out Version? apiVersion,
        out string? failureReason)
    {
        apiVersion = null;

        if (string.IsNullOrWhiteSpace(manifest.Id) || !PluginIdRegex().IsMatch(manifest.Id))
        {
            failureReason = "Manifest id must match ^[a-z0-9][a-z0-9._-]{1,63}$.";
            return false;
        }

        if (string.IsNullOrWhiteSpace(manifest.Name))
        {
            failureReason = "Manifest name must not be empty.";
            return false;
        }

        if (!TryParseSemVer(manifest.Version, out _))
        {
            failureReason = $"Manifest version '{manifest.Version}' is not a valid SemVer version.";
            return false;
        }

        if (!TryParseSemVer(manifest.PluginApiVersion, out apiVersion) || apiVersion is null)
        {
            failureReason = $"Manifest pluginApiVersion '{manifest.PluginApiVersion}' is not a valid SemVer version.";
            return false;
        }

        if (!string.IsNullOrWhiteSpace(manifest.MinHostVersion) && !TryParseSemVer(manifest.MinHostVersion, out _))
        {
            failureReason = $"Manifest minHostVersion '{manifest.MinHostVersion}' is not a valid SemVer version.";
            return false;
        }

        if (string.IsNullOrWhiteSpace(manifest.EntryAssembly))
        {
            failureReason = "Manifest entryAssembly must not be empty.";
            return false;
        }

        string entryAssembly = manifest.EntryAssembly.Trim();
        if (entryAssembly.Contains('\\', StringComparison.Ordinal)
            || entryAssembly.StartsWith('/')
            || entryAssembly.Contains(':', StringComparison.Ordinal)
            || !entryAssembly.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
        {
            failureReason = $"Manifest entryAssembly '{manifest.EntryAssembly}' must be a safe relative .dll path.";
            return false;
        }

        string[] entrySegments = entryAssembly.Split('/');
        foreach (string segment in entrySegments)
        {
            if (string.IsNullOrEmpty(segment) || string.Equals(segment, "..", StringComparison.Ordinal) || string.Equals(segment, ".", StringComparison.Ordinal))
            {
                failureReason = $"Manifest entryAssembly '{manifest.EntryAssembly}' contains invalid path segments.";
                return false;
            }
        }

        string entryFileName = Path.GetFileName(entryAssembly);
        if (IsBlockedHostAssembly(entryFileName))
        {
            failureReason = $"Manifest entryAssembly '{entryFileName}' cannot reference a host-shared assembly.";
            return false;
        }

        if (!archiveFiles.Contains(entryAssembly))
        {
            failureReason = $"Manifest entryAssembly '{entryAssembly}' was not found inside the plugin archive.";
            return false;
        }

        failureReason = null;
        return true;
    }

    /// <summary>
    /// Checks whether a ZIP entry carries Unix symbolic link permissions (<c>0xA000</c> in upper 16 bits of <see cref="ZipArchiveEntry.ExternalAttributes"/>).
    /// </summary>
    /// <param name="entry">The ZIP archive entry.</param>
    /// <returns><see langword="true"/> if the entry is a Unix symlink; otherwise, <see langword="false"/>.</returns>
    private static bool IsUnixSymlink(ZipArchiveEntry entry)
    {
        uint unixMode = ((uint)entry.ExternalAttributes >> 16) & _unixFileTypeMask;
        return unixMode == _unixSymlinkType;
    }

    /// <summary>
    /// Validates a ZIP entry path against zip-slip traversal, drive letters, backslashes, control characters, and destination root escape.
    /// </summary>
    /// <param name="entryFullName">The raw ZIP entry full name.</param>
    /// <param name="destinationRootFullPath">The full destination directory path.</param>
    /// <param name="destinationRootWithSeparator">The full destination directory path ending with a separator.</param>
    /// <param name="isDirectory">Receives whether the entry represents a directory.</param>
    /// <param name="resolvedTargetPath">Receives the validated destination full path.</param>
    /// <param name="failureReason">Receives the rejection reason when invalid.</param>
    /// <returns><see langword="true"/> if the path is safe; otherwise, <see langword="false"/>.</returns>
    private static bool TryResolveSafeRelativePath(
        string entryFullName,
        string destinationRootFullPath,
        string destinationRootWithSeparator,
        out bool isDirectory,
        out string? resolvedTargetPath,
        out string? failureReason)
    {
        isDirectory = false;
        resolvedTargetPath = null;

        if (string.IsNullOrEmpty(entryFullName))
        {
            failureReason = "Archive contains an entry with an empty path.";
            return false;
        }

        foreach (char c in entryFullName)
        {
            if (char.IsControl(c))
            {
                failureReason = "Archive entry path contains forbidden control characters.";
                return false;
            }
        }

        if (entryFullName.Contains('\\', StringComparison.Ordinal))
        {
            failureReason = $"Archive entry '{entryFullName}' contains forbidden backslash characters.";
            return false;
        }

        if (entryFullName.StartsWith('/'))
        {
            failureReason = $"Archive entry '{entryFullName}' uses a rooted path, which is forbidden.";
            return false;
        }

        if (((entryFullName.Length >= 2) && char.IsAsciiLetter(entryFullName[0]) && (entryFullName[1] == ':'))
            || entryFullName.Contains(':', StringComparison.Ordinal))
        {
            failureReason = $"Archive entry '{entryFullName}' contains a forbidden drive prefix or colon.";
            return false;
        }

        isDirectory = entryFullName.EndsWith('/');
        string trimmed = isDirectory ? entryFullName.TrimEnd('/') : entryFullName;
        if (string.IsNullOrEmpty(trimmed))
        {
            if (isDirectory)
            {
                resolvedTargetPath = destinationRootFullPath;
                failureReason = null;
                return true;
            }

            failureReason = "Archive contains an invalid empty entry path.";
            return false;
        }

        string[] segments = trimmed.Split('/');
        foreach (string segment in segments)
        {
            if (string.IsNullOrEmpty(segment)
                || string.Equals(segment, "..", StringComparison.Ordinal)
                || string.Equals(segment, ".", StringComparison.Ordinal))
            {
                failureReason = $"Archive entry '{entryFullName}' contains forbidden traversal or empty path segments.";
                return false;
            }
        }

        string nativeRelative = Path.Combine(segments);
        string fullCandidate = Path.GetFullPath(Path.Combine(destinationRootFullPath, nativeRelative));
        StringComparison pathComparison = OperatingSystem.IsWindows()
            ? StringComparison.OrdinalIgnoreCase
            : StringComparison.Ordinal;

        if (!fullCandidate.StartsWith(destinationRootWithSeparator, pathComparison))
        {
            failureReason = $"Archive entry '{entryFullName}' escapes the destination root directory.";
            return false;
        }

        resolvedTargetPath = fullCandidate;
        failureReason = null;
        return true;
    }

    /// <summary>
    /// Best-effort deletion of partially extracted files after a failed extraction.
    /// </summary>
    /// <param name="files">The list of file paths created before failure.</param>
    private static void CleanupExtractedFiles(List<string> files)
    {
        foreach (string file in files)
        {
            try
            {
                if (File.Exists(file))
                {
                    File.Delete(file);
                }
            }
            catch (IOException)
            {
                // Best-effort cleanup during failure rollback.
            }
            catch (UnauthorizedAccessException)
            {
                // Best-effort cleanup during failure rollback.
            }
        }
    }

    /// <summary>
    /// Matches valid lowercase plugin slug identifiers (<c>^[a-z0-9][a-z0-9._-]{1,63}$</c>).
    /// </summary>
    /// <returns>The compiled plugin identifier regular expression.</returns>
    [GeneratedRegex("^[a-z0-9][a-z0-9._-]{1,63}$", RegexOptions.CultureInvariant)]
    private static partial Regex PluginIdRegex();

    /// <summary>
    /// Matches SemVer 2.0.0 version strings.
    /// </summary>
    /// <returns>The compiled SemVer regular expression.</returns>
    [GeneratedRegex(@"^(0|[1-9]\d*)\.(0|[1-9]\d*)\.(0|[1-9]\d*)(?:-((?:0|[1-9]\d*|\d*[a-zA-Z-][0-9a-zA-Z-]*)(?:\.(?:0|[1-9]\d*|\d*[a-zA-Z-][0-9a-zA-Z-]*))*))?(?:\+([0-9a-zA-Z-]+(?:\.[0-9a-zA-Z-]+)*))?$", RegexOptions.CultureInvariant)]
    private static partial Regex SemVerRegex();
}
