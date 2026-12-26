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
using System.Reflection;

namespace StreamActions.Daemon.Services;

/// <summary>
/// Describes a startup-loaded external plugin assembly alongside its manifest slug and root directory.
/// </summary>
/// <param name="Assembly">The loaded external plugin entry assembly.</param>
/// <param name="PluginId">The validated lowercase plugin slug identifier.</param>
/// <param name="PluginRootDirectory">The canonical external plugin installation directory.</param>
/// <param name="StartupTypeName">The optional explicit <see cref="IPluginStartup"/> type full name from <c>plugin.json</c>.</param>
internal sealed record ExternalPluginStartupEntry(
    Assembly Assembly,
    string PluginId,
    string PluginRootDirectory,
    string? StartupTypeName = null);

/// <summary>
/// Discovers concrete <see cref="IPluginStartup"/> implementations across configured plugin assemblies and invokes them uniformly.
/// </summary>
internal static class PluginStartupHost
{
    /// <summary>
    /// Discovers all concrete <see cref="IPluginStartup"/> types in <paramref name="assemblies"/> and optional
    /// <paramref name="externalPlugins"/> and invokes <see cref="IPluginStartup.ConfigureServices"/> with a populated <see cref="IPluginHostEnvironment"/>.
    /// </summary>
    /// <param name="services">The host service collection.</param>
    /// <param name="assemblies">The built-in plugin assemblies to inspect.</param>
    /// <param name="bootstrapOptions">The resolved host bootstrap options.</param>
    /// <param name="externalPlugins">Optional startup-loaded external plugin entries.</param>
    /// <returns>The instantiated <see cref="IPluginStartup"/> modules in deterministic execution order.</returns>
    public static IReadOnlyList<IPluginStartup> DiscoverAndConfigure(
        IServiceCollection services,
        IEnumerable<Assembly> assemblies,
        BootstrapOptions bootstrapOptions,
        IEnumerable<ExternalPluginStartupEntry>? externalPlugins = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(assemblies);
        ArgumentNullException.ThrowIfNull(bootstrapOptions);

        DefaultNodeTopology nodeTopology = new(bootstrapOptions.Node);
        List<Type> startupTypes = [];
        HashSet<Assembly> visitedAssemblies = [];

        foreach (Assembly assembly in assemblies)
        {
            if (assembly is null || !visitedAssemblies.Add(assembly))
            {
                continue;
            }

            foreach (Type type in assembly.GetTypes())
            {
                if (IsConcreteStartupType(type))
                {
                    startupTypes.Add(type);
                }
            }
        }

        startupTypes.Sort(static (left, right) =>
            StringComparer.Ordinal.Compare(left.FullName, right.FullName));

        List<IPluginStartup> configuredStartups = [];
        foreach (Type startupType in startupTypes)
        {
            IPluginStartup startup = (IPluginStartup)Activator.CreateInstance(startupType)!;
            string pluginId = startupType.Assembly.GetName().Name ?? startupType.Name;
            string pluginDataDirectory = Path.Combine(bootstrapOptions.Paths.DataDir, "plugins", pluginId);

            PluginHostEnvironment environment = new(
                pluginId: pluginId,
                nodeTopology: nodeTopology,
                isExternalPlugin: false,
                pluginRootDirectory: null,
                pluginDataDirectory: pluginDataDirectory);

            startup.ConfigureServices(services, environment);
            configuredStartups.Add(startup);
        }

        if (externalPlugins is not null)
        {
            List<ExternalPluginStartupEntry> sortedExternal =
            [
                .. externalPlugins
                    .Where(static e => e is not null && e.Assembly is not null && !string.IsNullOrWhiteSpace(e.PluginId))
                    .OrderBy(static e => e.PluginId, StringComparer.OrdinalIgnoreCase),
            ];

            foreach (ExternalPluginStartupEntry entry in sortedExternal)
            {
                if (!visitedAssemblies.Add(entry.Assembly))
                {
                    continue;
                }

                List<Type> entryStartupTypes = [];
                foreach (Type type in entry.Assembly.GetTypes())
                {
                    if (!IsConcreteStartupType(type))
                    {
                        continue;
                    }

                    if (!string.IsNullOrWhiteSpace(entry.StartupTypeName)
                        && !string.Equals(type.FullName, entry.StartupTypeName.Trim(), StringComparison.Ordinal))
                    {
                        continue;
                    }

                    entryStartupTypes.Add(type);
                }

                entryStartupTypes.Sort(static (left, right) =>
                    StringComparer.Ordinal.Compare(left.FullName, right.FullName));

                foreach (Type startupType in entryStartupTypes)
                {
                    IPluginStartup startup = (IPluginStartup)Activator.CreateInstance(startupType)!;
                    string pluginDataDirectory = Path.Combine(bootstrapOptions.Paths.DataDir, "plugins", entry.PluginId);

                    PluginHostEnvironment environment = new(
                        pluginId: entry.PluginId,
                        nodeTopology: nodeTopology,
                        isExternalPlugin: true,
                        pluginRootDirectory: entry.PluginRootDirectory,
                        pluginDataDirectory: pluginDataDirectory);

                    startup.ConfigureServices(services, environment);
                    configuredStartups.Add(startup);
                }
            }
        }

        return configuredStartups;
    }

    /// <summary>
    /// Determines whether <paramref name="type"/> is a concrete <see cref="IPluginStartup"/> with a public parameterless constructor.
    /// </summary>
    /// <param name="type">The candidate type.</param>
    /// <returns><see langword="true"/> if instantiable as a plugin startup; otherwise, <see langword="false"/>.</returns>
    private static bool IsConcreteStartupType(Type type) =>
        type is { IsClass: true, IsAbstract: false }
        && typeof(IPluginStartup).IsAssignableFrom(type)
        && type.GetConstructor(Type.EmptyTypes) is not null;
}
