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

namespace StreamActions.Core.Permissions;

/// <summary>
/// Provides normalized per-plugin permission key helpers scoped under <see cref="BuiltInPermissionKeys.FeaturePlugins"/>.
/// </summary>
public static class PluginPermissionKeys
{
    /// <summary>
    /// Builds the per-plugin permission key (<c>feature.plugins.&lt;normalizedPluginId&gt;</c>) for <paramref name="pluginId"/>.
    /// </summary>
    /// <param name="pluginId">The unique plugin identifier.</param>
    /// <returns>The normalized per-plugin feature permission key.</returns>
    [SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase", Justification = "StreamActions permission keys and plugin IDs are canonically lowercase invariant.")]
    public static string ForPlugin(string pluginId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(pluginId);

        string normalized = pluginId.Trim().ToLowerInvariant();
        return $"{BuiltInPermissionKeys.FeaturePlugins}.{normalized}";
    }
}
