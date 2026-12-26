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

using System.Diagnostics.CodeAnalysis;

namespace StreamActions.Core.Plugins;

/// <summary>
/// Captures startup verification, digest, static asset, localization, and load-error metadata for an external plugin candidate.
/// </summary>
/// <param name="PluginId">The unique lowercase plugin slug identifier.</param>
/// <param name="Name">The human-readable plugin display name.</param>
/// <param name="Version">The semantic version string of the plugin.</param>
/// <param name="AssemblyName">The loaded entry assembly simple name, or <see langword="null"/> if loading failed.</param>
/// <param name="PluginDirectory">The external plugin installation directory path.</param>
/// <param name="WwwrootDirectory">The optional <c>wwwroot</c> directory path for plugin static assets.</param>
/// <param name="LocalesDirectory">The optional <c>locales</c> directory path for plugin localization JSON catalogs.</param>
/// <param name="Sha256">The lowercase hexadecimal SHA-256 digest of the verified package or entry assembly.</param>
/// <param name="IsUnsigned">Whether the plugin lacks a verified trusted publisher signature.</param>
/// <param name="UsedClassicalFallback">Whether signature verification succeeded using a classical fallback algorithm.</param>
/// <param name="VerifiedKeyId">The optional trusted publisher key identifier that verified the plugin.</param>
/// <param name="VerifiedAlgorithm">The optional signature algorithm that verified the plugin.</param>
/// <param name="WarningMessage">An optional advisory warning emitted during verification or loading.</param>
/// <param name="LoadError">The diagnostic error message if verification or assembly loading failed.</param>
public sealed record LoadedExternalPluginRecord(
    string PluginId,
    string Name,
    string Version,
    string? AssemblyName = null,
    string? PluginDirectory = null,
    string? WwwrootDirectory = null,
    string? LocalesDirectory = null,
    string? Sha256 = null,
    bool IsUnsigned = false,
    bool UsedClassicalFallback = false,
    string? VerifiedKeyId = null,
    string? VerifiedAlgorithm = null,
    string? WarningMessage = null,
    string? LoadError = null)
{
    /// <summary>
    /// Gets a value indicating whether the external plugin verified and loaded without error.
    /// </summary>
    public bool IsLoaded => string.IsNullOrWhiteSpace(this.LoadError) && !string.IsNullOrWhiteSpace(this.AssemblyName);
}

/// <summary>
/// Provides read-only access to startup-discovered external plugin runtime metadata, digests, and load failures.
/// </summary>
public interface IExternalPluginRuntimeRegistry
{
    /// <summary>
    /// Gets all external plugin records evaluated during host startup, sorted deterministically by plugin identifier.
    /// </summary>
    IReadOnlyList<LoadedExternalPluginRecord> Records { get; }

    /// <summary>
    /// Gets the runtime record for the specified <paramref name="pluginId"/>, or <see langword="null"/> if absent.
    /// </summary>
    /// <param name="pluginId">The plugin identifier to look up.</param>
    /// <returns>The matching <see cref="LoadedExternalPluginRecord"/>, or <see langword="null"/>.</returns>
    LoadedExternalPluginRecord? GetRecord(string pluginId);

    /// <summary>
    /// Attempts to retrieve the runtime record for the specified <paramref name="pluginId"/>.
    /// </summary>
    /// <param name="pluginId">The plugin identifier to look up.</param>
    /// <param name="record">When this method returns <see langword="true"/>, contains the matching record.</param>
    /// <returns><see langword="true"/> if found; otherwise, <see langword="false"/>.</returns>
    bool TryGetRecord(string pluginId, [NotNullWhen(true)] out LoadedExternalPluginRecord? record);

    /// <summary>
    /// Returns a mapping of loaded unsigned external plugin identifiers to their SHA-256 digests for fingerprint calculation.
    /// </summary>
    /// <returns>A read-only dictionary keyed by plugin identifier.</returns>
    IReadOnlyDictionary<string, string> GetUnsignedPluginDigests();

    /// <summary>
    /// Returns a mapping of loaded external plugin assembly names to their <c>wwwroot</c> directories for static asset serving.
    /// </summary>
    /// <returns>A read-only dictionary keyed by assembly simple name.</returns>
    IReadOnlyDictionary<string, string> GetWwwrootAssetRoots();
}

/// <summary>
/// Default immutable <see cref="IExternalPluginRuntimeRegistry"/> holding external plugin records discovered at host startup.
/// </summary>
public sealed class ExternalPluginRuntimeRegistry : IExternalPluginRuntimeRegistry
{
    /// <summary>
    /// Lookup dictionary of runtime records keyed by case-insensitive plugin identifier.
    /// </summary>
    private readonly Dictionary<string, LoadedExternalPluginRecord> _recordsById;

    /// <summary>
    /// Initializes an empty <see cref="ExternalPluginRuntimeRegistry"/>.
    /// </summary>
    public ExternalPluginRuntimeRegistry()
        : this([])
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="ExternalPluginRuntimeRegistry"/> class with the supplied records.
    /// </summary>
    /// <param name="records">The external plugin records evaluated during host startup.</param>
    public ExternalPluginRuntimeRegistry(IEnumerable<LoadedExternalPluginRecord> records)
    {
        ArgumentNullException.ThrowIfNull(records);

        this._recordsById = new Dictionary<string, LoadedExternalPluginRecord>(StringComparer.OrdinalIgnoreCase);
        foreach (LoadedExternalPluginRecord record in records)
        {
            if (record is null || string.IsNullOrWhiteSpace(record.PluginId))
            {
                continue;
            }

            this._recordsById[record.PluginId.Trim()] = record;
        }

        this.Records = [.. this._recordsById.Values.OrderBy(static r => r.PluginId, StringComparer.OrdinalIgnoreCase)];
    }

    /// <inheritdoc/>
    public IReadOnlyList<LoadedExternalPluginRecord> Records { get; }

    /// <inheritdoc/>
    public LoadedExternalPluginRecord? GetRecord(string pluginId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(pluginId);
        return this._recordsById.GetValueOrDefault(pluginId.Trim());
    }

    /// <inheritdoc/>
    public bool TryGetRecord(string pluginId, [NotNullWhen(true)] out LoadedExternalPluginRecord? record)
    {
        if (string.IsNullOrWhiteSpace(pluginId))
        {
            record = null;
            return false;
        }

        return this._recordsById.TryGetValue(pluginId.Trim(), out record);
    }

    /// <inheritdoc/>
    public IReadOnlyDictionary<string, string> GetUnsignedPluginDigests()
    {
        Dictionary<string, string> digests = new(StringComparer.OrdinalIgnoreCase);
        foreach (LoadedExternalPluginRecord record in this.Records)
        {
            if (record.IsLoaded && record.IsUnsigned && !string.IsNullOrWhiteSpace(record.Sha256))
            {
                digests[record.PluginId] = record.Sha256;
            }
        }

        return digests;
    }

    /// <inheritdoc/>
    public IReadOnlyDictionary<string, string> GetWwwrootAssetRoots()
    {
        Dictionary<string, string> roots = new(StringComparer.OrdinalIgnoreCase);
        foreach (LoadedExternalPluginRecord record in this.Records)
        {
            if (record.IsLoaded
                && !string.IsNullOrWhiteSpace(record.AssemblyName)
                && !string.IsNullOrWhiteSpace(record.WwwrootDirectory))
            {
                roots[record.AssemblyName] = record.WwwrootDirectory;
            }
        }

        return roots;
    }
}
