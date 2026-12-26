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
using StreamActions.Core.Plugins;
using StreamActions.Daemon.Services;
using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;

namespace StreamActions.Daemon.Plugins;

/// <summary>
/// Captures all verified external plugin assemblies, manifests, static asset roots, localization catalogs,
/// runtime registry records, and cryptographic warnings discovered at host startup.
/// </summary>
/// <remarks>
/// Initializes a new instance of the <see cref="StartupPluginLoadResult"/> class.
/// </remarks>
/// <param name="startupEntries">Loaded external plugin startup entries.</param>
/// <param name="pluginAssemblies">Loaded external plugin entry assemblies.</param>
/// <param name="manifestMetadata">Parsed manifest metadata with trust flags.</param>
/// <param name="runtimeRecords">Runtime registry records for loaded and rejected external plugins.</param>
/// <param name="wwwrootAssetRoots">Mapping of loaded assembly simple names to <c>wwwroot</c> directories.</param>
/// <param name="localesDirectories">Discovered external plugin <c>locales</c> directories.</param>
/// <param name="warnings">Cryptographic or trust posture warnings emitted during loading.</param>
internal sealed class StartupPluginLoadResult(
    IReadOnlyList<ExternalPluginStartupEntry> startupEntries,
    IReadOnlyList<Assembly> pluginAssemblies,
    IReadOnlyList<PluginManifestMetadata> manifestMetadata,
    IReadOnlyList<LoadedExternalPluginRecord> runtimeRecords,
    IReadOnlyDictionary<string, string> wwwrootAssetRoots,
    IReadOnlyList<string> localesDirectories,
    IReadOnlyList<string> warnings)
{

    /// <summary>
    /// Gets an empty <see cref="StartupPluginLoadResult"/> used when external plugins are disabled or absent.
    /// </summary>
    public static StartupPluginLoadResult Empty { get; } = new(
        [],
        [],
        [],
        [],
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase),
        [],
        []);

    /// <summary>
    /// Gets the external plugin startup entries passed to <see cref="PluginStartupHost"/>.
    /// </summary>
    public IReadOnlyList<ExternalPluginStartupEntry> StartupEntries { get; } = startupEntries;

    /// <summary>
    /// Gets the loaded external plugin entry assemblies for Blazor component and embedded locale discovery.
    /// </summary>
    public IReadOnlyList<Assembly> PluginAssemblies { get; } = pluginAssemblies;

    /// <summary>
    /// Gets the parsed <see cref="PluginManifestMetadata"/> instances registered for <see cref="PluginManager"/>.
    /// </summary>
    public IReadOnlyList<PluginManifestMetadata> ManifestMetadata { get; } = manifestMetadata;

    /// <summary>
    /// Gets all evaluated external plugin runtime records (both loaded and rejected).
    /// </summary>
    public IReadOnlyList<LoadedExternalPluginRecord> RuntimeRecords { get; } = runtimeRecords;

    /// <summary>
    /// Gets the <see cref="IExternalPluginRuntimeRegistry"/> populated from <see cref="RuntimeRecords"/>.
    /// </summary>
    public IExternalPluginRuntimeRegistry RuntimeRegistry { get; } = new ExternalPluginRuntimeRegistry(runtimeRecords);

    /// <summary>
    /// Gets the mapping of loaded assembly simple names to canonical <c>wwwroot</c> directory paths.
    /// </summary>
    public IReadOnlyDictionary<string, string> WwwrootAssetRoots { get; } = wwwrootAssetRoots;

    /// <summary>
    /// Gets the canonical <c>locales</c> directory paths discovered across loaded external plugins.
    /// </summary>
    public IReadOnlyList<string> LocalesDirectories { get; } = localesDirectories;

    /// <summary>
    /// Gets advisory posture warnings emitted during startup plugin verification (such as classical fallback notices).
    /// </summary>
    public IReadOnlyList<string> Warnings { get; } = warnings;
}

/// <summary>
/// Commits staged external plugin operations and verifies/loads external plugins into isolated
/// <see cref="PluginLoadContext"/> instances before the DI container is built.
/// </summary>
internal static partial class StartupPluginLoader
{
    /// <summary>
    /// Strict JSON serializer options used when reading external <c>plugin.json</c> manifests.
    /// </summary>
    private static readonly JsonSerializerOptions _manifestJsonOptions = new(JsonSerializerDefaults.Web)
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Disallow,
        AllowTrailingCommas = false,
    };

    /// <summary>
    /// Applies staged plugin uninstall markers and staged installs/updates under <c>{PluginsDir}/.staging</c>.
    /// </summary>
    /// <param name="pluginsDir">The configured external plugins root directory.</param>
    /// <param name="logger">Optional logger for commit diagnostics.</param>
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Staged commit failures for one plugin must roll back safely and not prevent host startup.")]
    public static void CommitStagedOperations(string pluginsDir, ILogger? logger = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(pluginsDir);

        string canonicalPluginsDir = Path.GetFullPath(pluginsDir.Trim())
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        if (!Directory.Exists(canonicalPluginsDir))
        {
            return;
        }

        string stagingRoot = Path.GetFullPath(PluginStagingLayout.GetStagingRootDirectory(canonicalPluginsDir));
        if (!Directory.Exists(stagingRoot))
        {
            return;
        }

        StringComparison pathComparison = GetPathComparison();

        string uninstallDir = Path.GetFullPath(PluginStagingLayout.GetUninstallDirectory(canonicalPluginsDir));
        if (Directory.Exists(uninstallDir))
        {
            foreach (string markerPath in Directory.EnumerateFiles(
                uninstallDir,
                $"*{PluginStagingLayout.UninstallMarkerExtension}")
                .OrderBy(static p => p, StringComparer.OrdinalIgnoreCase))
            {
                string fileSlug = Path.GetFileNameWithoutExtension(markerPath);
                if (!PluginArchiveValidator.IsValidPluginId(fileSlug))
                {
                    if (logger is not null)
                    {
                        LogStagedOperationSkipped(logger, fileSlug, "Uninstall marker filename is not a valid plugin slug.");
                    }

                    continue;
                }

                StagedUninstallMarker? marker = TryReadJson<StagedUninstallMarker>(markerPath, PluginStagingLayout.JsonOptions);
                if (marker is not null
                    && !string.IsNullOrWhiteSpace(marker.PluginId)
                    && !string.Equals(marker.PluginId.Trim(), fileSlug, StringComparison.Ordinal))
                {
                    if (logger is not null)
                    {
                        LogStagedOperationSkipped(logger, fileSlug, "Uninstall marker pluginId does not match marker filename.");
                    }

                    continue;
                }

                string targetDir = Path.GetFullPath(PluginStagingLayout.GetInstalledPluginDirectory(canonicalPluginsDir, fileSlug));
                if (!IsDirectChildDirectory(targetDir, canonicalPluginsDir, pathComparison))
                {
                    if (logger is not null)
                    {
                        LogStagedOperationSkipped(logger, fileSlug, "Uninstall target escapes plugins root directory.");
                    }

                    continue;
                }

                try
                {
                    if (Directory.Exists(targetDir))
                    {
                        Directory.Delete(targetDir, recursive: true);
                    }

                    File.Delete(markerPath);
                    if (logger is not null)
                    {
                        LogStagedUninstallCommitted(logger, fileSlug);
                    }
                }
                catch (Exception ex)
                {
                    if (logger is not null)
                    {
                        LogStagedOperationFailed(logger, fileSlug, ex);
                    }
                }
            }
        }

        foreach (string stagedDir in Directory.EnumerateDirectories(stagingRoot)
            .OrderBy(static p => p, StringComparer.OrdinalIgnoreCase))
        {
            string dirName = Path.GetFileName(stagedDir);
            if (string.Equals(dirName, PluginStagingLayout.UninstallDirectoryName, StringComparison.OrdinalIgnoreCase)
                || dirName.StartsWith('.'))
            {
                continue;
            }

            if (!PluginArchiveValidator.IsValidPluginId(dirName))
            {
                if (logger is not null)
                {
                    LogStagedOperationSkipped(logger, dirName, "Staged directory name is not a valid plugin slug.");
                }

                continue;
            }

            string manifestPath = Path.Combine(stagedDir, PluginArchiveValidator.PluginManifestFileName);
            PluginPackageManifest? manifest = TryReadJson<PluginPackageManifest>(manifestPath, _manifestJsonOptions);
            if (manifest is null
                || !PluginArchiveValidator.IsValidPluginId(manifest.Id)
                || !string.Equals(manifest.Id.Trim(), dirName, StringComparison.Ordinal))
            {
                if (logger is not null)
                {
                    LogStagedOperationSkipped(logger, dirName, "Staged plugin.json is missing, malformed, or does not match staged folder slug.");
                }

                continue;
            }

            string metaPath = Path.Combine(stagedDir, PluginStagingLayout.StagedMetadataFileName);
            StagedPluginMetadata? stagedMeta = TryReadJson<StagedPluginMetadata>(metaPath, PluginStagingLayout.JsonOptions);
            if (stagedMeta is not null
                && (!string.Equals(stagedMeta.PluginId?.Trim(), manifest.Id.Trim(), StringComparison.Ordinal)
                    || !string.Equals(stagedMeta.Version?.Trim(), manifest.Version.Trim(), StringComparison.Ordinal)))
            {
                if (logger is not null)
                {
                    LogStagedOperationSkipped(logger, dirName, "Staged staged-meta.json does not match staged plugin.json metadata.");
                }

                continue;
            }

            string targetDir = Path.GetFullPath(PluginStagingLayout.GetInstalledPluginDirectory(canonicalPluginsDir, dirName));
            if (!IsDirectChildDirectory(targetDir, canonicalPluginsDir, pathComparison))
            {
                if (logger is not null)
                {
                    LogStagedOperationSkipped(logger, dirName, "Staged install target escapes plugins root directory.");
                }

                continue;
            }

            string rollbackDir = Path.GetFullPath(Path.Combine(canonicalPluginsDir, $".{dirName}.rollback"));
            if (!IsDirectChildDirectory(rollbackDir, canonicalPluginsDir, pathComparison))
            {
                continue;
            }

            if (Directory.Exists(rollbackDir))
            {
                try
                {
                    Directory.Delete(rollbackDir, recursive: true);
                }
                catch (Exception ex)
                {
                    if (logger is not null)
                    {
                        LogStagedOperationFailed(logger, dirName, ex);
                    }

                    continue;
                }
            }

            bool movedExistingToRollback = false;
            try
            {
                if (Directory.Exists(targetDir))
                {
                    Directory.Move(targetDir, rollbackDir);
                    movedExistingToRollback = true;
                }

                Directory.Move(stagedDir, targetDir);

                if (movedExistingToRollback && Directory.Exists(rollbackDir))
                {
                    Directory.Delete(rollbackDir, recursive: true);
                }

                string committedId = manifest.Id.Trim();
                string committedVersion = manifest.Version.Trim();
                if (logger is not null)
                {
                    LogStagedInstallCommitted(logger, committedId, committedVersion);
                }
            }
            catch (Exception ex)
            {
                if (movedExistingToRollback && !Directory.Exists(targetDir) && Directory.Exists(rollbackDir))
                {
                    try
                    {
                        Directory.Move(rollbackDir, targetDir);
                    }
                    catch (Exception rollbackEx)
                    {
                        if (logger is not null)
                        {
                            LogStagedOperationFailed(logger, dirName, rollbackEx);
                        }
                    }
                }

                if (logger is not null)
                {
                    LogStagedOperationFailed(logger, dirName, ex);
                }
            }
        }
    }

    /// <summary>
    /// Commits staged operations, verifies external plugin packages/directories against host trust and signature
    /// policy, and loads permitted external assemblies into isolated <see cref="PluginLoadContext"/> instances.
    /// </summary>
    /// <param name="bootstrap">The resolved host bootstrap options.</param>
    /// <param name="signatureService">The plugin signature verification service.</param>
    /// <param name="archiveValidator">The plugin archive validator.</param>
    /// <param name="keyMirror">The pre-database trusted key mirror.</param>
    /// <param name="hostApiVersion">Optional host plugin SDK API version override.</param>
    /// <param name="logger">Optional logger for startup plugin verification and loading diagnostics.</param>
    /// <returns>A <see cref="StartupPluginLoadResult"/> containing all loaded assemblies, metadata, and failures.</returns>
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "One invalid or failing external plugin must be recorded with LoadError and isolated from crashing host startup.")]
    public static StartupPluginLoadResult DiscoverAndLoad(
        BootstrapOptions bootstrap,
        PluginSignatureService signatureService,
        PluginArchiveValidator archiveValidator,
        PluginTrustedKeyMirror keyMirror,
        Version? hostApiVersion = null,
        ILogger? logger = null)
    {
        ArgumentNullException.ThrowIfNull(bootstrap);
        ArgumentNullException.ThrowIfNull(signatureService);
        ArgumentNullException.ThrowIfNull(archiveValidator);
        ArgumentNullException.ThrowIfNull(keyMirror);

        if (bootstrap.Security.DisableExternalPlugins)
        {
            if (logger is not null)
            {
                LogExternalPluginsDisabled(logger);
            }

            return StartupPluginLoadResult.Empty;
        }

        string pluginsDir = bootstrap.Paths.PluginsDir;
        if (string.IsNullOrWhiteSpace(pluginsDir))
        {
            return StartupPluginLoadResult.Empty;
        }

        CommitStagedOperations(pluginsDir, logger);

        string canonicalPluginsDir = Path.GetFullPath(pluginsDir.Trim())
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        if (!Directory.Exists(canonicalPluginsDir))
        {
            return StartupPluginLoadResult.Empty;
        }

        Version effectiveHostApiVersion = hostApiVersion ?? PluginHostEnvironment.DefaultHostApiVersion;
        string hostVersionString = effectiveHostApiVersion.ToString(3);
        IReadOnlyList<PluginTrustedKey> trustedKeys = keyMirror.ReadKeys();

        List<ExternalPluginStartupEntry> startupEntries = [];
        List<Assembly> pluginAssemblies = [];
        List<PluginManifestMetadata> manifestMetadataList = [];
        List<LoadedExternalPluginRecord> runtimeRecords = [];
        Dictionary<string, string> wwwrootAssetRoots = new(StringComparer.OrdinalIgnoreCase);
        List<string> localesDirectories = [];
        List<string> warnings = [];

        if (bootstrap.Security.EffectiveAllowUnsignedLocalPlugins)
        {
            ExtractDroppedArchives(
                canonicalPluginsDir,
                archiveValidator,
                trustedKeys,
                bootstrap.Security,
                effectiveHostApiVersion,
                runtimeRecords,
                logger);
        }

        StringComparison pathComparison = GetPathComparison();

        foreach (string pluginDir in Directory.EnumerateDirectories(canonicalPluginsDir)
            .OrderBy(static d => Path.GetFileName(d), StringComparer.OrdinalIgnoreCase))
        {
            string dirName = Path.GetFileName(pluginDir);
            if (string.Equals(dirName, PluginStagingLayout.StagingDirectoryName, StringComparison.OrdinalIgnoreCase)
                || dirName.StartsWith('.'))
            {
                continue;
            }

            string manifestPath = Path.Combine(pluginDir, PluginArchiveValidator.PluginManifestFileName);
            if (!File.Exists(manifestPath))
            {
                continue;
            }

            string canonicalPluginDir = Path.GetFullPath(pluginDir);
            if (!IsDirectChildDirectory(canonicalPluginDir, canonicalPluginsDir, pathComparison)
                || !IsDirectoryLinkSafe(new DirectoryInfo(canonicalPluginDir), canonicalPluginsDir))
            {
                string error = $"Plugin directory '{dirName}' is an unsafe symlink or escapes plugins root.";
                RecordLoadFailure(dirName, dirName, "0.0.0", canonicalPluginDir, isUnsigned: true, error, runtimeRecords, logger);
                continue;
            }

            PluginPackageManifest? manifest = TryReadJson<PluginPackageManifest>(manifestPath, _manifestJsonOptions);
            if (manifest is null)
            {
                RecordLoadFailure(dirName, dirName, "0.0.0", canonicalPluginDir, isUnsigned: true, "Manifest plugin.json is invalid or unreadable JSON.", runtimeRecords, logger);
                continue;
            }

            string candidateId = string.IsNullOrWhiteSpace(manifest.Id) ? dirName : manifest.Id.Trim();
            string candidateName = string.IsNullOrWhiteSpace(manifest.Name) ? candidateId : manifest.Name.Trim();
            string candidateVersion = string.IsNullOrWhiteSpace(manifest.Version) ? "0.0.0" : manifest.Version.Trim();

            if (!ValidateDirectoryManifestAndFiles(
                manifest,
                canonicalPluginDir,
                effectiveHostApiVersion,
                hostVersionString,
                out Version? parsedVersion,
                out Version? parsedApiVersion,
                out Version? parsedMinHostVersion,
                out string? entryAssemblyPath,
                out string? manifestError)
                || parsedVersion is null
                || parsedApiVersion is null
                || entryAssemblyPath is null)
            {
                RecordLoadFailure(
                    candidateId,
                    candidateName,
                    candidateVersion,
                    canonicalPluginDir,
                    isUnsigned: !File.Exists(Path.Combine(canonicalPluginDir, PluginStagingLayout.SignatureEnvelopeFileName)),
                    manifestError ?? "Invalid plugin manifest or directory contents.",
                    runtimeRecords,
                    logger);
                continue;
            }

            string sigPath = Path.Combine(canonicalPluginDir, PluginStagingLayout.SignatureEnvelopeFileName);
            string metaPath = Path.Combine(canonicalPluginDir, PluginStagingLayout.StagedMetadataFileName);
            StagedPluginMetadata? stagedMeta = TryReadJson<StagedPluginMetadata>(metaPath, PluginStagingLayout.JsonOptions);

            bool hasSigFile = File.Exists(sigPath);
            bool isUnsigned;
            bool usedClassicalFallback = false;
            string? verifiedKeyId = null;
            string? verifiedAlgorithm = null;
            string? warningMessage = null;
            string? packageSha256 = null;

            if (hasSigFile)
            {
                isUnsigned = false;
                PluginSignatureEnvelope? envelope = TryReadJson<PluginSignatureEnvelope>(sigPath, PluginStagingLayout.JsonOptions);
                if (envelope is null)
                {
                    RecordLoadFailure(
                        manifest.Id,
                        manifest.Name,
                        manifest.Version,
                        canonicalPluginDir,
                        isUnsigned: false,
                        "Detached .saplugin.sig signature envelope is invalid JSON.",
                        runtimeRecords,
                        logger);
                    continue;
                }

                if (!string.Equals(envelope.PluginId?.Trim(), manifest.Id.Trim(), StringComparison.Ordinal)
                    || !string.Equals(envelope.Version?.Trim(), manifest.Version.Trim(), StringComparison.Ordinal))
                {
                    RecordLoadFailure(
                        manifest.Id,
                        manifest.Name,
                        manifest.Version,
                        canonicalPluginDir,
                        isUnsigned: false,
                        "Signature envelope pluginId or version does not match plugin.json manifest.",
                        runtimeRecords,
                        logger);
                    continue;
                }

                if (stagedMeta is not null
                    && (!string.Equals(stagedMeta.PluginId?.Trim(), manifest.Id.Trim(), StringComparison.Ordinal)
                        || !string.Equals(stagedMeta.Version?.Trim(), manifest.Version.Trim(), StringComparison.Ordinal)))
                {
                    RecordLoadFailure(
                        manifest.Id,
                        manifest.Name,
                        manifest.Version,
                        canonicalPluginDir,
                        isUnsigned: false,
                        "Staged metadata pluginId or version does not match plugin.json manifest.",
                        runtimeRecords,
                        logger);
                    continue;
                }

                if (!TryResolveSignedArchiveDigest(
                    canonicalPluginsDir,
                    canonicalPluginDir,
                    manifest.Id,
                    stagedMeta,
                    out packageSha256,
                    out string? digestError)
                    || string.IsNullOrWhiteSpace(packageSha256))
                {
                    RecordLoadFailure(
                        manifest.Id,
                        manifest.Name,
                        manifest.Version,
                        canonicalPluginDir,
                        isUnsigned: false,
                        digestError ?? "Signature envelope is missing staged-meta.json or companion .saplugin archive digest.",
                        runtimeRecords,
                        logger);
                    continue;
                }

                PluginSignatureVerificationResult sigResult = signatureService.VerifyEnvelope(
                    packageSha256,
                    envelope,
                    trustedKeys,
                    bootstrap.Security.PluginSignaturePolicy);

                if (!sigResult.IsValid)
                {
                    RecordLoadFailure(
                        manifest.Id,
                        manifest.Name,
                        manifest.Version,
                        canonicalPluginDir,
                        isUnsigned: false,
                        sigResult.FailureReason ?? "Plugin signature verification failed.",
                        runtimeRecords,
                        logger,
                        sha256: packageSha256);
                    continue;
                }

                PluginTrustDecision signedDecision = PluginTrustEvaluator.Evaluate(
                    bootstrap.Security,
                    isExternal: true,
                    isSigned: true);

                if (!signedDecision.IsAllowed)
                {
                    RecordLoadFailure(
                        manifest.Id,
                        manifest.Name,
                        manifest.Version,
                        canonicalPluginDir,
                        isUnsigned: false,
                        signedDecision.RejectionReason ?? "Signed external plugin rejected by host security policy.",
                        runtimeRecords,
                        logger,
                        sha256: packageSha256);
                    continue;
                }

                usedClassicalFallback = sigResult.UsedClassicalFallback;
                verifiedKeyId = sigResult.VerifiedKeyId;
                verifiedAlgorithm = sigResult.VerifiedAlgorithm;
                warningMessage = sigResult.WarningMessage;
            }
            else
            {
                if (stagedMeta is { IsUnsigned: false })
                {
                    RecordLoadFailure(
                        manifest.Id,
                        manifest.Name,
                        manifest.Version,
                        canonicalPluginDir,
                        isUnsigned: false,
                        "Plugin staged-meta.json indicates a signed package, but .saplugin.sig is missing.",
                        runtimeRecords,
                        logger,
                        sha256: stagedMeta.Sha256);
                    continue;
                }

                isUnsigned = true;
                PluginTrustDecision unsignedDecision = PluginTrustEvaluator.Evaluate(
                    bootstrap.Security,
                    isExternal: true,
                    isSigned: false);

                if (!unsignedDecision.IsAllowed)
                {
                    RecordLoadFailure(
                        manifest.Id,
                        manifest.Name,
                        manifest.Version,
                        canonicalPluginDir,
                        isUnsigned: true,
                        unsignedDecision.RejectionReason ?? "Unsigned external plugin rejected by host security policy.",
                        runtimeRecords,
                        logger);
                    continue;
                }

                warningMessage = "Plugin package is unsigned and allowed only because Bootstrap:Security:AllowUnsignedLocalPlugins is enabled.";
            }

            string effectiveSha256;
            try
            {
                effectiveSha256 = !string.IsNullOrWhiteSpace(packageSha256)
                    ? packageSha256
                    : ComputeFileSha256Hex(entryAssemblyPath);
            }
            catch (Exception ex)
            {
                RecordLoadFailure(
                    manifest.Id,
                    manifest.Name,
                    manifest.Version,
                    canonicalPluginDir,
                    isUnsigned,
                    $"Failed to hash plugin entry assembly: {ex.Message}",
                    runtimeRecords,
                    logger);
                continue;
            }

            Assembly loadedAssembly;
            try
            {
                PluginLoadContext loadContext = new(manifest.Id.Trim(), entryAssemblyPath);
                loadedAssembly = loadContext.LoadFromAssemblyPath(entryAssemblyPath);
            }
            catch (Exception ex)
            {
                RecordLoadFailure(
                    manifest.Id,
                    manifest.Name,
                    manifest.Version,
                    canonicalPluginDir,
                    isUnsigned,
                    $"Failed to load plugin assembly '{manifest.EntryAssembly}': {ex.Message}",
                    runtimeRecords,
                    logger,
                    sha256: effectiveSha256);
                continue;
            }

            string assemblySimpleName = loadedAssembly.GetName().Name
                ?? Path.GetFileNameWithoutExtension(entryAssemblyPath);

            string? wwwrootDir = ResolveSafeOptionalSubdirectory(canonicalPluginDir, "wwwroot", pathComparison);
            if (!string.IsNullOrWhiteSpace(wwwrootDir))
            {
                wwwrootAssetRoots[assemblySimpleName] = wwwrootDir;
            }

            string? localesDir = ResolveSafeOptionalSubdirectory(canonicalPluginDir, "locales", pathComparison);
            if (!string.IsNullOrWhiteSpace(localesDir))
            {
                localesDirectories.Add(localesDir);
            }

            if (usedClassicalFallback && !string.IsNullOrWhiteSpace(warningMessage))
            {
                string postureWarning = $"External plugin '{manifest.Id}' ({manifest.Version}): {warningMessage}";
                if (!warnings.Contains(postureWarning, StringComparer.Ordinal))
                {
                    warnings.Add(postureWarning);
                }

                if (logger is not null)
                {
                    LogClassicalFallbackWarning(logger, manifest.Id, postureWarning);
                }
            }

            string trimmedId = manifest.Id.Trim();
            string trimmedName = manifest.Name.Trim();
            string trimmedVersion = manifest.Version.Trim();
            PluginManifestMetadata metadata = new(
                Id: trimmedId,
                Name: trimmedName,
                Version: parsedVersion,
                PluginApiVersion: parsedApiVersion,
                EntryAssembly: manifest.EntryAssembly.Trim(),
                StartupType: string.IsNullOrWhiteSpace(manifest.StartupType) ? null : manifest.StartupType.Trim(),
                PublisherKeyId: verifiedKeyId ?? (string.IsNullOrWhiteSpace(manifest.PublisherKeyId) ? null : manifest.PublisherKeyId.Trim()),
                MinHostVersion: parsedMinHostVersion,
                IsUnsigned: isUnsigned);

            LoadedExternalPluginRecord record = new(
                PluginId: metadata.Id,
                Name: metadata.Name,
                Version: trimmedVersion,
                AssemblyName: assemblySimpleName,
                PluginDirectory: canonicalPluginDir,
                WwwrootDirectory: wwwrootDir,
                LocalesDirectory: localesDir,
                Sha256: effectiveSha256,
                IsUnsigned: isUnsigned,
                UsedClassicalFallback: usedClassicalFallback,
                VerifiedKeyId: metadata.PublisherKeyId,
                VerifiedAlgorithm: verifiedAlgorithm,
                WarningMessage: warningMessage);

            manifestMetadataList.Add(metadata);
            runtimeRecords.Add(record);
            pluginAssemblies.Add(loadedAssembly);
            startupEntries.Add(new ExternalPluginStartupEntry(
                loadedAssembly,
                metadata.Id,
                canonicalPluginDir,
                metadata.StartupType));

            if (logger is not null)
            {
                LogExternalPluginLoaded(logger, metadata.Id, trimmedVersion, assemblySimpleName, isUnsigned);
            }
        }

        return new StartupPluginLoadResult(
            startupEntries,
            pluginAssemblies,
            manifestMetadataList,
            runtimeRecords,
            wwwrootAssetRoots,
            localesDirectories,
            warnings);
    }

    /// <summary>
    /// Validates and extracts unsigned <c>.saplugin</c> archives dropped directly into <paramref name="canonicalPluginsDir"/>
    /// when <see cref="SecurityBootstrapOptions.EffectiveAllowUnsignedLocalPlugins"/> is active.
    /// </summary>
    /// <param name="canonicalPluginsDir">The canonical external plugins root directory.</param>
    /// <param name="archiveValidator">The plugin archive validator.</param>
    /// <param name="trustedKeys">The mirrored trusted publisher keys.</param>
    /// <param name="security">The host security bootstrap options.</param>
    /// <param name="hostApiVersion">The host plugin SDK API version.</param>
    /// <param name="runtimeRecords">The collection receiving any extraction/validation failure records.</param>
    /// <param name="logger">Optional logger.</param>
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Corrupted drop-in .saplugin archives must record LoadError and not crash startup.")]
    private static void ExtractDroppedArchives(
        string canonicalPluginsDir,
        PluginArchiveValidator archiveValidator,
        IReadOnlyList<PluginTrustedKey> trustedKeys,
        SecurityBootstrapOptions security,
        Version hostApiVersion,
        List<LoadedExternalPluginRecord> runtimeRecords,
        ILogger? logger)
    {
        foreach (string archivePath in Directory.EnumerateFiles(
            canonicalPluginsDir,
            $"*{PluginStagingLayout.PackageFileExtension}",
            SearchOption.TopDirectoryOnly)
            .OrderBy(static p => p, StringComparer.OrdinalIgnoreCase))
        {
            string fallbackId = Path.GetFileNameWithoutExtension(archivePath);
            try
            {
                PluginSignatureEnvelope? companionEnvelope = null;
                string companionSigPath = $"{archivePath}.sig";
                if (File.Exists(companionSigPath))
                {
                    companionEnvelope = TryReadJson<PluginSignatureEnvelope>(companionSigPath, PluginStagingLayout.JsonOptions);
                    if (companionEnvelope is null)
                    {
                        RecordLoadFailure(
                            fallbackId,
                            fallbackId,
                            "0.0.0",
                            canonicalPluginsDir,
                            isUnsigned: false,
                            "Companion .saplugin.sig signature envelope is invalid JSON.",
                            runtimeRecords,
                            logger);
                        continue;
                    }
                }

                PluginArchiveVerificationResult validation;
                using (FileStream readStream = new(archivePath, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    validation = archiveValidator.ValidateAndVerifyPackageAsync(
                        readStream,
                        companionEnvelope,
                        trustedKeys,
                        security,
                        hostApiVersion,
                        security.MaxPluginArchiveBytes).AsTask().GetAwaiter().GetResult();
                }

                if (!validation.IsValid || validation.Manifest is null)
                {
                    string failedId = validation.Manifest?.Id ?? fallbackId;
                    string failedName = validation.Manifest?.Name ?? failedId;
                    string failedVersion = validation.Manifest?.Version ?? "0.0.0";
                    RecordLoadFailure(
                        failedId,
                        failedName,
                        failedVersion,
                        canonicalPluginsDir,
                        isUnsigned: companionEnvelope is null,
                        validation.FailureReason ?? "Dropped .saplugin archive failed validation.",
                        runtimeRecords,
                        logger,
                        sha256: validation.Sha256);
                    continue;
                }

                string targetDir = Path.GetFullPath(PluginStagingLayout.GetInstalledPluginDirectory(canonicalPluginsDir, validation.Manifest.Id));
                if (Directory.Exists(targetDir))
                {
                    continue;
                }

                using FileStream extractStream = new(archivePath, FileMode.Open, FileAccess.Read, FileShare.Read);
                PluginArchiveVerificationResult extraction = PluginArchiveValidator.ExtractSafelyAsync(
                    extractStream,
                    targetDir,
                    security.MaxPluginArchiveBytes).AsTask().GetAwaiter().GetResult();

                if (!extraction.IsValid)
                {
                    if (Directory.Exists(targetDir))
                    {
                        Directory.Delete(targetDir, recursive: true);
                    }

                    RecordLoadFailure(
                        validation.Manifest.Id,
                        validation.Manifest.Name,
                        validation.Manifest.Version,
                        targetDir,
                        isUnsigned: companionEnvelope is null,
                        extraction.FailureReason ?? "Failed to extract dropped .saplugin archive.",
                        runtimeRecords,
                        logger,
                        sha256: validation.Sha256);
                    continue;
                }

                if (companionEnvelope is not null)
                {
                    File.Copy(companionSigPath, Path.Combine(targetDir, PluginStagingLayout.SignatureEnvelopeFileName), overwrite: true);
                    StagedPluginMetadata meta = new(
                        PluginId: validation.Manifest.Id,
                        Version: validation.Manifest.Version,
                        PluginApiVersion: validation.Manifest.PluginApiVersion,
                        Sha256: validation.Sha256 ?? string.Empty,
                        IsUnsigned: false,
                        Operation: StagedPluginOperation.Install,
                        StagedAtUtc: DateTimeOffset.UtcNow,
                        VerifiedKeyId: validation.SignatureResult?.VerifiedKeyId,
                        UsedClassicalFallback: validation.SignatureResult?.UsedClassicalFallback ?? false);
                    byte[] metaBytes = JsonSerializer.SerializeToUtf8Bytes(meta, PluginStagingLayout.JsonOptions);
                    File.WriteAllBytes(Path.Combine(targetDir, PluginStagingLayout.StagedMetadataFileName), metaBytes);
                }
            }
            catch (Exception ex)
            {
                RecordLoadFailure(
                    fallbackId,
                    fallbackId,
                    "0.0.0",
                    canonicalPluginsDir,
                    isUnsigned: true,
                    $"Failed to process dropped plugin archive '{Path.GetFileName(archivePath)}': {ex.Message}",
                    runtimeRecords,
                    logger);
            }
        }
    }

    /// <summary>
    /// Validates an extracted plugin directory's <c>plugin.json</c> manifest, entry assembly path containment,
    /// SDK API compatibility, and absence of bundled host-shared assemblies.
    /// </summary>
    /// <param name="manifest">The parsed manifest.</param>
    /// <param name="canonicalPluginDir">The canonical plugin installation directory.</param>
    /// <param name="hostApiVersion">The active host plugin SDK API version.</param>
    /// <param name="hostVersionString">The host semantic version string.</param>
    /// <param name="parsedVersion">Receives the parsed plugin version.</param>
    /// <param name="parsedApiVersion">Receives the parsed plugin SDK API version.</param>
    /// <param name="parsedMinHostVersion">Receives the optional parsed minimum host version.</param>
    /// <param name="entryAssemblyPath">Receives the validated canonical path to the entry <c>.dll</c>.</param>
    /// <param name="failureReason">Receives the diagnostic failure reason when validation fails.</param>
    /// <returns><see langword="true"/> if valid; otherwise, <see langword="false"/>.</returns>
    private static bool ValidateDirectoryManifestAndFiles(
        PluginPackageManifest manifest,
        string canonicalPluginDir,
        Version hostApiVersion,
        string hostVersionString,
        out Version? parsedVersion,
        out Version? parsedApiVersion,
        out Version? parsedMinHostVersion,
        out string? entryAssemblyPath,
        out string? failureReason)
    {
        parsedVersion = null;
        parsedApiVersion = null;
        parsedMinHostVersion = null;
        entryAssemblyPath = null;

        if (!PluginArchiveValidator.IsValidPluginId(manifest.Id))
        {
            failureReason = "Manifest id must match ^[a-z0-9][a-z0-9._-]{1,63}$.";
            return false;
        }

        if (string.IsNullOrWhiteSpace(manifest.Name))
        {
            failureReason = "Manifest name must not be empty.";
            return false;
        }

        if (!PluginArchiveValidator.TryParseSemVer(manifest.Version, out parsedVersion) || parsedVersion is null)
        {
            failureReason = $"Manifest version '{manifest.Version}' is not a valid SemVer version.";
            return false;
        }

        if (!PluginArchiveValidator.TryParseSemVer(manifest.PluginApiVersion, out parsedApiVersion) || parsedApiVersion is null)
        {
            failureReason = $"Manifest pluginApiVersion '{manifest.PluginApiVersion}' is not a valid SemVer version.";
            return false;
        }

        if (!PluginArchiveValidator.IsApiVersionCompatible(parsedApiVersion, hostApiVersion))
        {
            failureReason = $"Plugin '{manifest.Id}' targets pluginApiVersion {parsedApiVersion}, which is incompatible with host API version {hostApiVersion}.";
            return false;
        }

        if (!string.IsNullOrWhiteSpace(manifest.MinHostVersion))
        {
            if (!PluginArchiveValidator.TryParseSemVer(manifest.MinHostVersion, out parsedMinHostVersion) || parsedMinHostVersion is null)
            {
                failureReason = $"Manifest minHostVersion '{manifest.MinHostVersion}' is not a valid SemVer version.";
                return false;
            }

            if (PluginArchiveValidator.CompareSemVer(manifest.MinHostVersion.Trim(), hostVersionString) > 0)
            {
                failureReason = $"Plugin '{manifest.Id}' requires minimum host version {manifest.MinHostVersion}.";
                return false;
            }
        }

        if (string.IsNullOrWhiteSpace(manifest.EntryAssembly))
        {
            failureReason = "Manifest entryAssembly must not be empty.";
            return false;
        }

        string entryRelative = manifest.EntryAssembly.Trim();
        if (entryRelative.Contains('\\', StringComparison.Ordinal)
            || entryRelative.StartsWith('/')
            || entryRelative.Contains(':', StringComparison.Ordinal)
            || !entryRelative.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
        {
            failureReason = $"Manifest entryAssembly '{manifest.EntryAssembly}' must be a safe relative .dll path.";
            return false;
        }

        string[] segments = entryRelative.Split('/');
        foreach (string segment in segments)
        {
            if (string.IsNullOrEmpty(segment)
                || string.Equals(segment, "..", StringComparison.Ordinal)
                || string.Equals(segment, ".", StringComparison.Ordinal))
            {
                failureReason = $"Manifest entryAssembly '{manifest.EntryAssembly}' contains invalid path segments.";
                return false;
            }
        }

        string entryFileName = Path.GetFileName(entryRelative);
        if (PluginArchiveValidator.IsBlockedHostAssembly(entryFileName))
        {
            failureReason = $"Manifest entryAssembly '{entryFileName}' cannot reference a host-shared assembly.";
            return false;
        }

        StringComparison pathComparison = GetPathComparison();
        string rootWithSep = canonicalPluginDir.EndsWith(Path.DirectorySeparatorChar)
            ? canonicalPluginDir
            : canonicalPluginDir + Path.DirectorySeparatorChar;
        string candidateEntryPath = Path.GetFullPath(Path.Combine([canonicalPluginDir, .. segments]));
        if (!candidateEntryPath.StartsWith(rootWithSep, pathComparison))
        {
            failureReason = $"Manifest entryAssembly '{manifest.EntryAssembly}' escapes the plugin root directory.";
            return false;
        }

        if (!File.Exists(candidateEntryPath))
        {
            failureReason = $"Manifest entryAssembly '{entryRelative}' was not found inside plugin directory.";
            return false;
        }

        FileInfo entryFileInfo = new(candidateEntryPath);
        if ((entryFileInfo.Attributes & FileAttributes.ReparsePoint) != 0 || entryFileInfo.LinkTarget is not null)
        {
            FileSystemInfo? resolved = entryFileInfo.ResolveLinkTarget(returnFinalTarget: true);
            if (resolved is null
                || !Path.GetFullPath(resolved.FullName).StartsWith(rootWithSep, pathComparison))
            {
                failureReason = $"Manifest entryAssembly '{entryRelative}' symlink escapes the plugin root directory.";
                return false;
            }
        }

        foreach (string dllFile in Directory.EnumerateFiles(canonicalPluginDir, "*.dll", SearchOption.AllDirectories))
        {
            string dllFileName = Path.GetFileName(dllFile);
            if (PluginArchiveValidator.IsBlockedHostAssembly(dllFileName))
            {
                failureReason = $"Plugin directory bundles host-shared assembly '{dllFileName}', which is forbidden.";
                return false;
            }
        }

        entryAssemblyPath = candidateEntryPath;
        failureReason = null;
        return true;
    }

    /// <summary>
    /// Resolves the SHA-256 package digest for a signed plugin directory from a companion <c>.saplugin</c> archive
    /// or <c>staged-meta.json</c>.
    /// </summary>
    /// <param name="canonicalPluginsDir">The canonical external plugins root directory.</param>
    /// <param name="canonicalPluginDir">The canonical plugin installation directory.</param>
    /// <param name="pluginId">The plugin slug identifier.</param>
    /// <param name="stagedMeta">The optional parsed <c>staged-meta.json</c>.</param>
    /// <param name="sha256">Receives the resolved lowercase 64-character SHA-256 hex digest.</param>
    /// <param name="failureReason">Receives the diagnostic error when unavailable or mismatched.</param>
    /// <returns><see langword="true"/> if a digest was resolved; otherwise, <see langword="false"/>.</returns>
    private static bool TryResolveSignedArchiveDigest(
        string canonicalPluginsDir,
        string canonicalPluginDir,
        string pluginId,
        StagedPluginMetadata? stagedMeta,
        out string? sha256,
        out string? failureReason)
    {
        sha256 = null;
        failureReason = null;

        string? companionPackage = null;
        string inDirPackage = Path.Combine(canonicalPluginDir, $"{pluginId}{PluginStagingLayout.PackageFileExtension}");
        string siblingPackage = Path.Combine(canonicalPluginsDir, $"{pluginId}{PluginStagingLayout.PackageFileExtension}");
        if (File.Exists(inDirPackage))
        {
            companionPackage = inDirPackage;
        }
        else if (File.Exists(siblingPackage))
        {
            companionPackage = siblingPackage;
        }

        if (companionPackage is not null)
        {
            string computed = ComputeFileSha256Hex(companionPackage);
            if (stagedMeta is not null
                && !string.IsNullOrWhiteSpace(stagedMeta.Sha256)
                && !string.Equals(computed, stagedMeta.Sha256.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                failureReason = "Companion .saplugin archive digest does not match staged-meta.json.";
                return false;
            }

            sha256 = computed;
            return true;
        }

        if (stagedMeta is not null && !string.IsNullOrWhiteSpace(stagedMeta.Sha256))
        {
            sha256 = stagedMeta.Sha256.Trim();
            return true;
        }

        failureReason = "Signature envelope is present without staged-meta.json or a companion .saplugin archive digest.";
        return false;
    }

    /// <summary>
    /// Resolves an optional subdirectory (such as <c>wwwroot</c> or <c>locales</c>) inside <paramref name="canonicalPluginDir"/>
    /// while verifying canonical path containment and symlink safety.
    /// </summary>
    /// <param name="canonicalPluginDir">The canonical plugin installation directory.</param>
    /// <param name="subdirectoryName">The subdirectory name.</param>
    /// <param name="pathComparison">The platform path string comparison.</param>
    /// <returns>The canonical subdirectory path if present and safe; otherwise, <see langword="null"/>.</returns>
    private static string? ResolveSafeOptionalSubdirectory(
        string canonicalPluginDir,
        string subdirectoryName,
        StringComparison pathComparison)
    {
        string candidate = Path.GetFullPath(Path.Combine(canonicalPluginDir, subdirectoryName));
        if (!Directory.Exists(candidate))
        {
            return null;
        }

        string rootWithSep = canonicalPluginDir.EndsWith(Path.DirectorySeparatorChar)
            ? canonicalPluginDir
            : canonicalPluginDir + Path.DirectorySeparatorChar;

        if (!candidate.StartsWith(rootWithSep, pathComparison))
        {
            return null;
        }

        DirectoryInfo dirInfo = new(candidate);
        return !IsDirectoryLinkSafe(dirInfo, canonicalPluginDir) ? null : candidate;
    }

    /// <summary>
    /// Computes the lowercase hexadecimal SHA-256 digest of a file on disk.
    /// </summary>
    /// <param name="filePath">The file path to hash.</param>
    /// <returns>The 64-character lowercase hexadecimal SHA-256 digest.</returns>
    private static string ComputeFileSha256Hex(string filePath)
    {
        using FileStream stream = new(filePath, FileMode.Open, FileAccess.Read, FileShare.Read);
        byte[] hash = SHA256.HashData(stream);
        return Convert.ToHexStringLower(hash);
    }

    /// <summary>
    /// Appends a failed <see cref="LoadedExternalPluginRecord"/> and logs the rejection warning.
    /// </summary>
    /// <param name="pluginId">The plugin identifier.</param>
    /// <param name="name">The plugin display name.</param>
    /// <param name="version">The plugin version string.</param>
    /// <param name="pluginDir">The plugin directory path.</param>
    /// <param name="isUnsigned">Whether the plugin lacked a signature.</param>
    /// <param name="error">The diagnostic load error message.</param>
    /// <param name="runtimeRecords">The target runtime records list.</param>
    /// <param name="logger">Optional logger.</param>
    /// <param name="sha256">Optional computed SHA-256 digest.</param>
    private static void RecordLoadFailure(
        string pluginId,
        string name,
        string version,
        string pluginDir,
        bool isUnsigned,
        string error,
        List<LoadedExternalPluginRecord> runtimeRecords,
        ILogger? logger,
        string? sha256 = null)
    {
        runtimeRecords.Add(new LoadedExternalPluginRecord(
            PluginId: pluginId,
            Name: name,
            Version: version,
            AssemblyName: null,
            PluginDirectory: pluginDir,
            Sha256: sha256,
            IsUnsigned: isUnsigned,
            LoadError: error));

        if (logger is not null)
        {
            LogExternalPluginRejected(logger, pluginId, error);
        }
    }

    /// <summary>
    /// Attempts to read and deserialize a JSON file, returning <see langword="null"/> if absent or invalid.
    /// </summary>
    /// <typeparam name="T">The target JSON contract type.</typeparam>
    /// <param name="path">The file path.</param>
    /// <param name="options">The JSON serializer options.</param>
    /// <returns>The deserialized value, or <see langword="null"/>.</returns>
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Malformed JSON metadata files must fail closed and return null.")]
    private static T? TryReadJson<T>(string path, JsonSerializerOptions options)
    {
        if (!File.Exists(path))
        {
            return default;
        }

        try
        {
            byte[] bytes = File.ReadAllBytes(path);
            return JsonSerializer.Deserialize<T>(bytes, options);
        }
        catch (Exception)
        {
            return default;
        }
    }

    /// <summary>
    /// Checks whether <paramref name="candidatePath"/> is an immediate child directory of <paramref name="canonicalRoot"/>.
    /// </summary>
    /// <param name="candidatePath">The canonical candidate directory path.</param>
    /// <param name="canonicalRoot">The canonical root directory path without trailing separator.</param>
    /// <param name="pathComparison">The platform path string comparison.</param>
    /// <returns><see langword="true"/> if directly inside <paramref name="canonicalRoot"/>; otherwise, <see langword="false"/>.</returns>
    private static bool IsDirectChildDirectory(string candidatePath, string canonicalRoot, StringComparison pathComparison)
    {
        string normalizedCandidate = candidatePath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        string? parent = Path.GetDirectoryName(normalizedCandidate);
        return parent is not null && string.Equals(parent, canonicalRoot, pathComparison);
    }

    /// <summary>
    /// Verifies that a directory is not a symlink or reparse point escaping <paramref name="boundaryRoot"/>.
    /// </summary>
    /// <param name="directory">The directory to inspect.</param>
    /// <param name="boundaryRoot">The canonical boundary root path.</param>
    /// <returns><see langword="true"/> if safe; otherwise, <see langword="false"/>.</returns>
    private static bool IsDirectoryLinkSafe(DirectoryInfo directory, string boundaryRoot)
    {
        if ((directory.Attributes & FileAttributes.ReparsePoint) == 0 && directory.LinkTarget is null)
        {
            return true;
        }

        FileSystemInfo? target = directory.ResolveLinkTarget(returnFinalTarget: true);
        if (target is null)
        {
            return false;
        }

        string resolvedFullPath = Path.GetFullPath(target.FullName)
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        string normalizedRoot = boundaryRoot.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        return resolvedFullPath.StartsWith(normalizedRoot + Path.DirectorySeparatorChar, GetPathComparison());
    }

    /// <summary>
    /// Returns the filesystem-appropriate path string comparison for the current OS.
    /// </summary>
    /// <returns><see cref="StringComparison.OrdinalIgnoreCase"/> on Windows; otherwise, <see cref="StringComparison.Ordinal"/>.</returns>
    private static StringComparison GetPathComparison() =>
        OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

    /// <summary>
    /// Logs that external plugins are disabled by host security policy.
    /// </summary>
    /// <param name="logger">The logger instance.</param>
    [LoggerMessage(Level = LogLevel.Information, Message = "External plugins are disabled by host security policy (Bootstrap:Security:DisableExternalPlugins); skipping staged commit and external plugin discovery.")]
    private static partial void LogExternalPluginsDisabled(ILogger logger);

    /// <summary>
    /// Logs a committed staged plugin uninstall.
    /// </summary>
    /// <param name="logger">The logger instance.</param>
    /// <param name="pluginId">The uninstalled plugin identifier.</param>
    [LoggerMessage(Level = LogLevel.Information, Message = "Committed staged uninstall for external plugin '{PluginId}'.")]
    private static partial void LogStagedUninstallCommitted(ILogger logger, string pluginId);

    /// <summary>
    /// Logs a committed staged plugin install or update.
    /// </summary>
    /// <param name="logger">The logger instance.</param>
    /// <param name="pluginId">The installed or updated plugin identifier.</param>
    /// <param name="version">The committed semantic version.</param>
    [LoggerMessage(Level = LogLevel.Information, Message = "Committed staged package for external plugin '{PluginId}' v{Version}.")]
    private static partial void LogStagedInstallCommitted(ILogger logger, string pluginId, string version);

    /// <summary>
    /// Logs a skipped staged operation due to invalid metadata or path safety checks.
    /// </summary>
    /// <param name="logger">The logger instance.</param>
    /// <param name="pluginId">The candidate plugin identifier.</param>
    /// <param name="reason">The skip reason.</param>
    [LoggerMessage(Level = LogLevel.Warning, Message = "Skipped staged operation for '{PluginId}': {Reason}")]
    private static partial void LogStagedOperationSkipped(ILogger logger, string pluginId, string reason);

    /// <summary>
    /// Logs an unexpected filesystem failure while committing a staged operation.
    /// </summary>
    /// <param name="logger">The logger instance.</param>
    /// <param name="pluginId">The candidate plugin identifier.</param>
    /// <param name="exception">The exception thrown during commit or rollback.</param>
    [LoggerMessage(Level = LogLevel.Error, Message = "Failed to commit staged operation for '{PluginId}'.")]
    private static partial void LogStagedOperationFailed(ILogger logger, string pluginId, Exception exception);

    /// <summary>
    /// Logs a loaded external plugin assembly.
    /// </summary>
    /// <param name="logger">The logger instance.</param>
    /// <param name="pluginId">The loaded plugin identifier.</param>
    /// <param name="version">The plugin semantic version.</param>
    /// <param name="assemblyName">The loaded entry assembly simple name.</param>
    /// <param name="isUnsigned">Whether the plugin is unsigned.</param>
    [LoggerMessage(Level = LogLevel.Information, Message = "Loaded external plugin '{PluginId}' v{Version} from assembly '{AssemblyName}' (Unsigned={IsUnsigned}).")]
    private static partial void LogExternalPluginLoaded(ILogger logger, string pluginId, string version, string assemblyName, bool isUnsigned);

    /// <summary>
    /// Logs a rejected external plugin candidate.
    /// </summary>
    /// <param name="logger">The logger instance.</param>
    /// <param name="pluginId">The rejected plugin identifier.</param>
    /// <param name="reason">The rejection diagnostic.</param>
    [LoggerMessage(Level = LogLevel.Warning, Message = "Rejected external plugin '{PluginId}': {Reason}")]
    private static partial void LogExternalPluginRejected(ILogger logger, string pluginId, string reason);

    /// <summary>
    /// Logs a classical-fallback verification advisory for an external plugin.
    /// </summary>
    /// <param name="logger">The logger instance.</param>
    /// <param name="pluginId">The plugin identifier.</param>
    /// <param name="warning">The advisory warning text.</param>
    [LoggerMessage(Level = LogLevel.Warning, Message = "External plugin '{PluginId}' signature fallback warning: {Warning}")]
    private static partial void LogClassicalFallbackWarning(ILogger logger, string pluginId, string warning);
}
