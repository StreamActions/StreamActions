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

using System.Text.Json;

namespace StreamActions.Core.Plugins;

/// <summary>
/// Shared filesystem layout constants, path helpers, and JSON record contracts for staged plugin operations
/// and the pre-database trusted key mirror.
/// </summary>
public static class PluginStagingLayout
{
    /// <summary>
    /// Subdirectory under <c>PluginsDir</c> holding staged plugin installs, updates, and uninstall markers.
    /// </summary>
    public const string StagingDirectoryName = ".staging";

    /// <summary>
    /// Subdirectory under <see cref="StagingDirectoryName"/> holding pending uninstall marker files.
    /// </summary>
    public const string UninstallDirectoryName = ".uninstall";

    /// <summary>
    /// Metadata file name written inside each staged plugin directory.
    /// </summary>
    public const string StagedMetadataFileName = "staged-meta.json";

    /// <summary>
    /// Detached signature envelope file name written alongside extracted plugin files.
    /// </summary>
    public const string SignatureEnvelopeFileName = ".saplugin.sig";

    /// <summary>
    /// File extension for StreamActions plugin package archives.
    /// </summary>
    public const string PackageFileExtension = ".saplugin";

    /// <summary>
    /// File extension for detached plugin signature envelopes.
    /// </summary>
    public const string SignatureFileExtension = ".saplugin.sig";

    /// <summary>
    /// File extension for pending plugin uninstall marker files.
    /// </summary>
    public const string UninstallMarkerExtension = ".marker";

    /// <summary>
    /// File name inside <c>ConfigDir</c> mirroring active/revoked trusted public keys for pre-database startup verification.
    /// </summary>
    public const string TrustedKeysMirrorFileName = "plugin-trusted-keys.json";

    /// <summary>
    /// Shared JSON serializer options for staging metadata and trusted key mirror persistence.
    /// </summary>
    public static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
    };

    /// <summary>
    /// Resolves the root <c>.staging</c> directory inside <paramref name="pluginsDir"/>.
    /// </summary>
    /// <param name="pluginsDir">The configured external plugins root directory.</param>
    /// <returns>The full path to the staging root directory.</returns>
    public static string GetStagingRootDirectory(string pluginsDir)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(pluginsDir);
        return Path.Combine(pluginsDir, StagingDirectoryName);
    }

    /// <summary>
    /// Resolves the directory where a staged plugin install or update is extracted pending restart.
    /// </summary>
    /// <param name="pluginsDir">The configured external plugins root directory.</param>
    /// <param name="pluginId">The validated plugin slug identifier.</param>
    /// <returns>The full path to the staged plugin directory.</returns>
    public static string GetStagedPluginDirectory(string pluginsDir, string pluginId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(pluginsDir);
        ArgumentException.ThrowIfNullOrWhiteSpace(pluginId);
        return Path.Combine(pluginsDir, StagingDirectoryName, pluginId);
    }

    /// <summary>
    /// Resolves the <c>.staging/.uninstall</c> directory containing pending uninstall marker files.
    /// </summary>
    /// <param name="pluginsDir">The configured external plugins root directory.</param>
    /// <returns>The full path to the uninstall marker directory.</returns>
    public static string GetUninstallDirectory(string pluginsDir)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(pluginsDir);
        return Path.Combine(pluginsDir, StagingDirectoryName, UninstallDirectoryName);
    }

    /// <summary>
    /// Resolves the pending uninstall marker file path for <paramref name="pluginId"/>.
    /// </summary>
    /// <param name="pluginsDir">The configured external plugins root directory.</param>
    /// <param name="pluginId">The validated plugin slug identifier.</param>
    /// <returns>The full path to the <c>.marker</c> file.</returns>
    public static string GetUninstallMarkerPath(string pluginsDir, string pluginId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(pluginsDir);
        ArgumentException.ThrowIfNullOrWhiteSpace(pluginId);
        return Path.Combine(pluginsDir, StagingDirectoryName, UninstallDirectoryName, $"{pluginId}{UninstallMarkerExtension}");
    }

    /// <summary>
    /// Resolves the live external plugin installation directory for <paramref name="pluginId"/>.
    /// </summary>
    /// <param name="pluginsDir">The configured external plugins root directory.</param>
    /// <param name="pluginId">The validated plugin slug identifier.</param>
    /// <returns>The full path to the installed plugin directory.</returns>
    public static string GetInstalledPluginDirectory(string pluginsDir, string pluginId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(pluginsDir);
        ArgumentException.ThrowIfNullOrWhiteSpace(pluginId);
        return Path.Combine(pluginsDir, pluginId);
    }

    /// <summary>
    /// Resolves the public-only trusted key mirror file path inside <paramref name="configDir"/>.
    /// </summary>
    /// <param name="configDir">The configured host configuration directory.</param>
    /// <returns>The full path to <c>plugin-trusted-keys.json</c>.</returns>
    public static string GetTrustedKeysMirrorPath(string configDir)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(configDir);
        return Path.Combine(configDir, TrustedKeysMirrorFileName);
    }
}

/// <summary>
/// Metadata persisted to <c>staged-meta.json</c> for each staged plugin install or update.
/// </summary>
/// <param name="PluginId">The validated plugin slug identifier.</param>
/// <param name="Version">The semantic version of the staged package.</param>
/// <param name="PluginApiVersion">The targeted plugin SDK semantic version.</param>
/// <param name="Sha256">The 64-character lowercase SHA-256 hex digest of the verified <c>.saplugin</c> archive.</param>
/// <param name="IsUnsigned">Whether the staged package is unsigned.</param>
/// <param name="Operation">The staged operation kind (<see cref="StagedPluginOperation.Install"/> or <see cref="StagedPluginOperation.Update"/>).</param>
/// <param name="StagedAtUtc">The UTC timestamp when the package was staged.</param>
/// <param name="RepositoryId">The optional source repository identifier when installed from a repository feed.</param>
/// <param name="VerifiedKeyId">The optional trusted key identifier that verified the package signature.</param>
/// <param name="UsedClassicalFallback">Whether verification succeeded via a classical fallback signature.</param>
public sealed record StagedPluginMetadata(
    string PluginId,
    string Version,
    string PluginApiVersion,
    string Sha256,
    bool IsUnsigned,
    StagedPluginOperation Operation,
    DateTimeOffset StagedAtUtc,
    string? RepositoryId = null,
    string? VerifiedKeyId = null,
    bool UsedClassicalFallback = false);

/// <summary>
/// JSON payload persisted in <c>.staging/.uninstall/&lt;pluginId&gt;.marker</c> for pending plugin removals.
/// </summary>
/// <param name="PluginId">The validated plugin slug identifier.</param>
/// <param name="StagedAtUtc">The UTC timestamp when the removal was staged.</param>
public sealed record StagedUninstallMarker(
    string PluginId,
    DateTimeOffset StagedAtUtc);

/// <summary>
/// Public-only JSON document persisted to <c>{ConfigDir}/plugin-trusted-keys.json</c> for pre-database startup verification.
/// </summary>
/// <param name="SchemaVersion">The mirror document schema version.</param>
/// <param name="UpdatedAtUtc">The UTC timestamp when the mirror was synchronized.</param>
/// <param name="Keys">The mirrored trusted public keys (never containing private key material).</param>
public sealed record TrustedKeyMirrorDocument(
    int SchemaVersion,
    DateTimeOffset UpdatedAtUtc,
    IReadOnlyList<PluginTrustedKey> Keys);
