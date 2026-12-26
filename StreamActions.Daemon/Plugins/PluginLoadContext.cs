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

using StreamActions.Core.Plugins;
using System.Reflection;
using System.Runtime.Loader;

namespace StreamActions.Daemon.Plugins;

/// <summary>
/// Isolated <see cref="AssemblyLoadContext"/> for an external plugin package that defers host-shared contracts
/// and framework assemblies to <see cref="AssemblyLoadContext.Default"/> while isolating plugin-private dependencies.
/// </summary>
internal sealed class PluginLoadContext : AssemblyLoadContext
{
    /// <summary>
    /// Dependency resolver backed by the external plugin's <c>.deps.json</c> and runtime directory.
    /// </summary>
    private readonly AssemblyDependencyResolver _resolver;

    /// <summary>
    /// Canonical directory containing the plugin's entry assembly.
    /// </summary>
    private readonly string _pluginAssemblyDirectory;

    /// <summary>
    /// Initializes a new instance of the <see cref="PluginLoadContext"/> class.
    /// </summary>
    /// <param name="pluginId">The unique plugin identifier used as the load context name.</param>
    /// <param name="pluginAssemblyPath">The full filesystem path to the plugin's entry assembly.</param>
    public PluginLoadContext(string pluginId, string pluginAssemblyPath)
        : base(
            name: string.IsNullOrWhiteSpace(pluginId)
                ? throw new ArgumentException("Plugin identifier must not be empty.", nameof(pluginId))
                : pluginId.Trim(),
            isCollectible: false)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(pluginAssemblyPath);

        string fullAssemblyPath = Path.GetFullPath(pluginAssemblyPath.Trim());
        this._pluginAssemblyDirectory = Path.GetDirectoryName(fullAssemblyPath)
            ?? throw new ArgumentException("Plugin assembly path must include a parent directory.", nameof(pluginAssemblyPath));
        this._resolver = new AssemblyDependencyResolver(fullAssemblyPath);
    }

    /// <inheritdoc/>
    protected override Assembly? Load(AssemblyName assemblyName)
    {
        ArgumentNullException.ThrowIfNull(assemblyName);

        string? simpleName = assemblyName.Name;
        if (string.IsNullOrWhiteSpace(simpleName) || IsHostSharedAssembly(simpleName))
        {
            return null;
        }

        string? resolvedPath = this._resolver.ResolveAssemblyToPath(assemblyName);
        if (!string.IsNullOrWhiteSpace(resolvedPath) && File.Exists(resolvedPath))
        {
            return this.LoadFromAssemblyPath(resolvedPath);
        }

        string? fallbackPath = this.ProbePluginLocalAssemblyPath(simpleName);
        return fallbackPath is not null ? this.LoadFromAssemblyPath(fallbackPath) : null;
    }

    /// <inheritdoc/>
    protected override nint LoadUnmanagedDll(string unmanagedDllName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(unmanagedDllName);

        string? libraryPath = this._resolver.ResolveUnmanagedDllToPath(unmanagedDllName);
        return !string.IsNullOrWhiteSpace(libraryPath) && File.Exists(libraryPath)
            ? this.LoadUnmanagedDllFromPath(libraryPath)
            : IntPtr.Zero;
    }

    /// <summary>
    /// Determines whether <paramref name="assemblySimpleName"/> is a host-shared contract or framework assembly
    /// that must resolve from <see cref="AssemblyLoadContext.Default"/> to preserve CLR type identity.
    /// </summary>
    /// <param name="assemblySimpleName">The assembly simple name.</param>
    /// <returns><see langword="true"/> if deferred to the default context; otherwise, <see langword="false"/>.</returns>
    internal static bool IsHostSharedAssembly(string assemblySimpleName) =>
        string.Equals(assemblySimpleName, "StreamActions.Abstractions", StringComparison.OrdinalIgnoreCase)
        || string.Equals(assemblySimpleName, "StreamActions.Web.Abstractions", StringComparison.OrdinalIgnoreCase)
        || string.Equals(assemblySimpleName, "StreamActions.Common", StringComparison.OrdinalIgnoreCase)
        || string.Equals(assemblySimpleName, "netstandard", StringComparison.OrdinalIgnoreCase)
        || string.Equals(assemblySimpleName, "mscorlib", StringComparison.OrdinalIgnoreCase)
        || string.Equals(assemblySimpleName, "System", StringComparison.OrdinalIgnoreCase)
        || assemblySimpleName.StartsWith("System.", StringComparison.OrdinalIgnoreCase)
        || assemblySimpleName.StartsWith("Microsoft.Extensions.", StringComparison.OrdinalIgnoreCase)
        || assemblySimpleName.StartsWith("Microsoft.AspNetCore.", StringComparison.OrdinalIgnoreCase)
        || string.Equals(assemblySimpleName, "Microsoft.JSInterop", StringComparison.OrdinalIgnoreCase)
        || assemblySimpleName.StartsWith("Microsoft.JSInterop.", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Probes the plugin entry directory and its <c>bin</c> subdirectory for a private dependency assembly.
    /// </summary>
    /// <param name="assemblySimpleName">The dependency assembly simple name.</param>
    /// <returns>The validated full path to the dependency assembly if found; otherwise, <see langword="null"/>.</returns>
    private string? ProbePluginLocalAssemblyPath(string assemblySimpleName)
    {
        if (assemblySimpleName.Contains("..", StringComparison.Ordinal)
            || assemblySimpleName.IndexOfAny(['/', '\\', ':']) >= 0)
        {
            return null;
        }

        string fileName = $"{assemblySimpleName}.dll";
        if (PluginArchiveValidator.IsBlockedHostAssembly(fileName))
        {
            return null;
        }

        StringComparison pathComparison = OperatingSystem.IsWindows()
            ? StringComparison.OrdinalIgnoreCase
            : StringComparison.Ordinal;
        string rootWithSep = this._pluginAssemblyDirectory.EndsWith(Path.DirectorySeparatorChar)
            ? this._pluginAssemblyDirectory
            : this._pluginAssemblyDirectory + Path.DirectorySeparatorChar;

        string[] candidates =
        [
            Path.GetFullPath(Path.Combine(this._pluginAssemblyDirectory, fileName)),
            Path.GetFullPath(Path.Combine(this._pluginAssemblyDirectory, "bin", fileName)),
        ];

        foreach (string candidate in candidates)
        {
            if (candidate.StartsWith(rootWithSep, pathComparison) && File.Exists(candidate))
            {
                return candidate;
            }
        }

        return null;
    }
}
