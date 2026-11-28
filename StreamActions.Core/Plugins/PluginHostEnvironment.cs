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

namespace StreamActions.Core.Plugins;

/// <summary>
/// Default <see cref="IPluginHostEnvironment"/> describing host directories, plugin provenance, and cluster topology.
/// </summary>
public sealed class PluginHostEnvironment : IPluginHostEnvironment
{
    /// <summary>
    /// Default host plugin SDK API version exposed to plugins when not explicitly overridden.
    /// </summary>
    public static readonly Version DefaultHostApiVersion = new(1, 0, 0);

    /// <summary>
    /// Initializes a new instance of the <see cref="PluginHostEnvironment"/> class.
    /// </summary>
    /// <param name="pluginId">The unique plugin identifier.</param>
    /// <param name="nodeTopology">The active node topology metadata.</param>
    /// <param name="isExternalPlugin">Whether the plugin was loaded as an external assembly.</param>
    /// <param name="pluginRootDirectory">The optional plugin root directory for external plugins.</param>
    /// <param name="pluginDataDirectory">The optional writable data directory assigned to the plugin.</param>
    /// <param name="hostApiVersion">The optional host plugin SDK API version.</param>
    public PluginHostEnvironment(
        string pluginId,
        INodeTopology nodeTopology,
        bool isExternalPlugin = false,
        string? pluginRootDirectory = null,
        string? pluginDataDirectory = null,
        Version? hostApiVersion = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(pluginId);
        ArgumentNullException.ThrowIfNull(nodeTopology);

        this.PluginId = pluginId.Trim();
        this.NodeTopology = nodeTopology;
        this.IsExternalPlugin = isExternalPlugin;
        this.PluginRootDirectory = string.IsNullOrWhiteSpace(pluginRootDirectory) ? null : pluginRootDirectory.Trim();
        this.PluginDataDirectory = string.IsNullOrWhiteSpace(pluginDataDirectory) ? null : pluginDataDirectory.Trim();
        this.HostApiVersion = hostApiVersion ?? DefaultHostApiVersion;
    }

    /// <inheritdoc/>
    public string PluginId { get; }

    /// <inheritdoc/>
    public string? PluginRootDirectory { get; }

    /// <inheritdoc/>
    public string? PluginDataDirectory { get; }

    /// <inheritdoc/>
    public bool IsExternalPlugin { get; }

    /// <inheritdoc/>
    public Version HostApiVersion { get; }

    /// <inheritdoc/>
    public INodeTopology NodeTopology { get; }
}

