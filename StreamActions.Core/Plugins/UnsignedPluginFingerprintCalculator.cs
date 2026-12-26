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

using System.Globalization;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;

namespace StreamActions.Core.Plugins;

/// <summary>
/// Identifies an active unsigned plugin for deterministic fingerprint calculation.
/// </summary>
/// <param name="PluginId">The unique plugin identifier.</param>
/// <param name="Version">The plugin version string.</param>
/// <param name="Digest">Optional cryptographic or build digest for the plugin assembly or manifest.</param>
public sealed record UnsignedPluginDescriptor(
    string PluginId,
    string Version,
    string? Digest = null);

/// <summary>
/// Computes a deterministic SHA-256 fingerprint over active unsigned plugins so banner dismissal automatically invalidates when the unsigned plugin set changes.
/// </summary>
public static class UnsignedPluginFingerprintCalculator
{
    /// <summary>
    /// Computes a deterministic lowercase SHA-256 hex digest over canonically sorted active unsigned plugins,
    /// or returns <see langword="null"/> when no unsigned plugins are active.
    /// </summary>
    /// <param name="unsignedPlugins">The collection of active unsigned plugin descriptors.</param>
    /// <returns>A 64-character lowercase SHA-256 hex digest, or <see langword="null"/> when <paramref name="unsignedPlugins"/> contains no active entries.</returns>
    public static string? Compute(IEnumerable<UnsignedPluginDescriptor> unsignedPlugins)
    {
        ArgumentNullException.ThrowIfNull(unsignedPlugins);

        List<NormalizedPluginEntry> normalized = [];
        foreach (UnsignedPluginDescriptor item in unsignedPlugins)
        {
            if (item is null || string.IsNullOrWhiteSpace(item.PluginId))
            {
                continue;
            }

            string id = item.PluginId.Trim().ToUpperInvariant();
            string version = string.IsNullOrWhiteSpace(item.Version)
                ? string.Empty
                : item.Version.Trim();
            string digest = string.IsNullOrWhiteSpace(item.Digest)
                ? string.Empty
                : item.Digest.Trim().ToUpperInvariant();

            normalized.Add(new NormalizedPluginEntry(id, version, digest));
        }

        if (normalized.Count == 0)
        {
            return null;
        }

        normalized.Sort(static (left, right) =>
        {
            int idCmp = StringComparer.Ordinal.Compare(left.PluginId, right.PluginId);
            if (idCmp != 0)
            {
                return idCmp;
            }

            int verCmp = StringComparer.Ordinal.Compare(left.Version, right.Version);
            return verCmp != 0
                ? verCmp
                : StringComparer.Ordinal.Compare(left.Digest, right.Digest);
        });

        StringBuilder builder = new(normalized.Count * 64);
        string? previousKey = null;

        foreach (NormalizedPluginEntry entry in normalized)
        {
            string line = $"{entry.PluginId.Length}:{entry.PluginId}|{entry.Version.Length}:{entry.Version}|{entry.Digest.Length}:{entry.Digest}\n";
            if (string.Equals(line, previousKey, StringComparison.Ordinal))
            {
                continue;
            }

            previousKey = line;
            _ = builder.Append(line);
        }

        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(builder.ToString()));
        return Convert.ToHexStringLower(hash);
    }

    /// <summary>
    /// Computes a deterministic lowercase SHA-256 hex digest over active unsigned plugins tracked by <paramref name="pluginManager"/>,
    /// or returns <see langword="null"/> when no unsigned plugins are active.
    /// </summary>
    /// <param name="pluginManager">The active <see cref="PluginManager"/> instance.</param>
    /// <param name="digestsByPluginId">Optional precomputed digests keyed by plugin identifier.</param>
    /// <returns>A 64-character lowercase SHA-256 hex digest, or <see langword="null"/> when no active unsigned plugins are present.</returns>
    public static string? Compute(
        PluginManager pluginManager,
        IReadOnlyDictionary<string, string>? digestsByPluginId = null)
    {
        ArgumentNullException.ThrowIfNull(pluginManager);

        List<UnsignedPluginDescriptor> descriptors = [];
        foreach (IPlugin plugin in pluginManager.Plugins)
        {
            if (!pluginManager.TrustMetadata.TryGetValue(plugin.Id, out PluginTrustDecision? decision) ||
                !decision.IsAllowed ||
                !decision.IsUnsigned)
            {
                continue;
            }

            string? digest;
            if (digestsByPluginId is not null && digestsByPluginId.TryGetValue(plugin.Id, out string? suppliedDigest))
            {
                digest = suppliedDigest;
            }
            else
            {
                Assembly assembly = plugin.GetType().Assembly;
                digest = assembly.ManifestModule.ModuleVersionId.ToString("N", CultureInfo.InvariantCulture);
            }

            descriptors.Add(new UnsignedPluginDescriptor(
                plugin.Id,
                plugin.Version.ToString(),
                digest));
        }

        return Compute(descriptors);
    }

    /// <summary>
    /// Computes a deterministic lowercase SHA-256 hex digest over active unsigned plugins tracked by <paramref name="pluginManager"/>,
    /// enriched with startup SHA-256 digests from <paramref name="runtimeRegistry"/>.
    /// </summary>
    /// <param name="pluginManager">The active <see cref="PluginManager"/> instance.</param>
    /// <param name="runtimeRegistry">The startup external plugin runtime registry supplying SHA-256 digests.</param>
    /// <returns>A 64-character lowercase SHA-256 hex digest, or <see langword="null"/> when no active unsigned plugins are present.</returns>
    public static string? Compute(
        PluginManager pluginManager,
        IExternalPluginRuntimeRegistry runtimeRegistry)
    {
        ArgumentNullException.ThrowIfNull(pluginManager);
        ArgumentNullException.ThrowIfNull(runtimeRegistry);

        return Compute(pluginManager, runtimeRegistry.GetUnsignedPluginDigests());
    }

    /// <summary>
    /// Canonicalized tuple representation used for deterministic sorting and deduplication.
    /// </summary>
    /// <param name="PluginId">The normalized plugin identifier.</param>
    /// <param name="Version">The trimmed version string.</param>
    /// <param name="Digest">The normalized digest string.</param>
    private readonly record struct NormalizedPluginEntry(string PluginId, string Version, string Digest);
}
