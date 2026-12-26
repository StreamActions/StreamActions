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

namespace StreamActions.Abstractions.Plugins;

/// <summary>
/// Represents the JSON-serializable <c>plugin.json</c> manifest packaged inside a <c>.saplugin</c> archive.
/// </summary>
/// <param name="Id">The unique lowercase plugin slug identifier.</param>
/// <param name="Name">The human-readable display name of the plugin.</param>
/// <param name="Version">The semantic version string of the plugin package.</param>
/// <param name="PluginApiVersion">The targeted StreamActions plugin SDK semantic version string.</param>
/// <param name="EntryAssembly">The relative path to the plugin entry <c>.dll</c> within the package.</param>
/// <param name="StartupType">The optional fully qualified <see cref="IPluginStartup"/> type name.</param>
/// <param name="PublisherKeyId">The optional primary signing key identifier associated with the publisher.</param>
/// <param name="MinHostVersion">The optional minimum StreamActions host semantic version required by the plugin.</param>
/// <param name="Description">An optional summary of the plugin's capabilities.</param>
/// <param name="Author">The optional plugin author or publisher display name.</param>
/// <param name="HomepageUrl">The optional URL of the plugin's homepage.</param>
/// <param name="RepositoryUrl">The optional URL of the plugin's source repository.</param>
/// <param name="License">The optional SPDX license identifier or license name.</param>
[SuppressMessage("Design", "CA1054:URI-like parameters should not be strings", Justification = "Manifest URLs are deserialized as raw nullable strings prior to validation.")]
[SuppressMessage("Design", "CA1056:URI-like properties should not be strings", Justification = "Manifest URLs are deserialized as raw nullable strings prior to validation.")]
public sealed record PluginPackageManifest(
    string Id,
    string Name,
    string Version,
    string PluginApiVersion,
    string EntryAssembly,
    string? StartupType = null,
    string? PublisherKeyId = null,
    string? MinHostVersion = null,
    string? Description = null,
    string? Author = null,
    string? HomepageUrl = null,
    string? RepositoryUrl = null,
    string? License = null);
