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
/// Discovers concrete <see cref="IPluginStartup"/> implementations across configured plugin assemblies and invokes them uniformly.
/// </summary>
internal static class PluginStartupHost
{
    /// <summary>
    /// Discovers all concrete <see cref="IPluginStartup"/> types in <paramref name="assemblies"/> and invokes
    /// <see cref="IPluginStartup.ConfigureServices"/> with a populated <see cref="IPluginHostEnvironment"/>.
    /// </summary>
    /// <param name="services">The host service collection.</param>
    /// <param name="assemblies">The plugin assemblies to inspect.</param>
    /// <param name="bootstrapOptions">The resolved host bootstrap options.</param>
    /// <returns>The instantiated <see cref="IPluginStartup"/> modules in deterministic execution order.</returns>
    public static IReadOnlyList<IPluginStartup> DiscoverAndConfigure(
        IServiceCollection services,
        IEnumerable<Assembly> assemblies,
        BootstrapOptions bootstrapOptions)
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
                if (type is { IsClass: true, IsAbstract: false }
                    && typeof(IPluginStartup).IsAssignableFrom(type)
                    && type.GetConstructor(Type.EmptyTypes) is not null)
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

        return configuredStartups;
    }
}
