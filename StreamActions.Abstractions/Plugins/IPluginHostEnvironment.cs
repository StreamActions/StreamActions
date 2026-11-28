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

namespace StreamActions.Abstractions.Plugins;

/// <summary>
/// Describes the host environment, directory layout, and cluster topology provided to an initializing plugin.
/// </summary>
public interface IPluginHostEnvironment
{
    /// <summary>
    /// Gets the unique plugin identifier.
    /// </summary>
    string PluginId { get; }

    /// <summary>
    /// Gets the root directory containing the plugin assembly and assets, or <see langword="null"/> for built-in modules.
    /// </summary>
    string? PluginRootDirectory { get; }

    /// <summary>
    /// Gets the dedicated writable data directory assigned to this plugin, or <see langword="null"/> when unavailable.
    /// </summary>
    string? PluginDataDirectory { get; }

    /// <summary>
    /// Gets a value indicating whether the plugin was loaded as an external assembly rather than a built-in module.
    /// </summary>
    bool IsExternalPlugin { get; }

    /// <summary>
    /// Gets the host plugin SDK API version.
    /// </summary>
    Version HostApiVersion { get; }

    /// <summary>
    /// Gets the active node topology metadata for the host process.
    /// </summary>
    INodeTopology NodeTopology { get; }
}

