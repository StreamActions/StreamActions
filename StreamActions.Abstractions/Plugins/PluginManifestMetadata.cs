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
/// Represents parsed metadata from a StreamActions plugin manifest.
/// </summary>
/// <param name="Id">The unique plugin identifier.</param>
/// <param name="Name">The human-readable plugin name.</param>
/// <param name="Version">The semantic version of the plugin.</param>
/// <param name="PluginApiVersion">The plugin SDK API version targeted by the plugin.</param>
/// <param name="EntryAssembly">The relative path or file name of the plugin entry assembly.</param>
/// <param name="StartupType">The optional fully qualified <see cref="IPluginStartup"/> type name.</param>
/// <param name="PublisherKeyId">The optional signing key identifier for verified plugins.</param>
/// <param name="MinHostVersion">The optional minimum StreamActions host version required by the plugin.</param>
/// <param name="IsUnsigned">A value indicating whether the plugin package is unsigned.</param>
public sealed record PluginManifestMetadata(
    string Id,
    string Name,
    Version Version,
    Version PluginApiVersion,
    string EntryAssembly,
    string? StartupType = null,
    string? PublisherKeyId = null,
    Version? MinHostVersion = null,
    bool IsUnsigned = false);

