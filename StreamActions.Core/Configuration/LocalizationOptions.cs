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

using System.Reflection;

namespace StreamActions.Core.Configuration;

/// <summary>
/// Configuration options for the structured JSON localization engine.
/// </summary>
public sealed class LocalizationOptions
{
    /// <summary>
    /// The configuration section name for localization options.
    /// </summary>
    public const string SectionName = "Localization";

    /// <summary>
    /// Gets or sets the root directory containing per-culture JSON localization catalogs.
    /// </summary>
    public string LocalesDirectory { get; set; } = Path.Combine(AppContext.BaseDirectory, "locales");

    /// <summary>
    /// Gets or sets the default fallback BCP-47 culture code used when no culture-specific translation exists.
    /// </summary>
    public string DefaultCulture { get; set; } = "en-US";

    /// <summary>
    /// Gets the list of additional root locale directories containing <c>{culture}/*.json</c> catalogs.
    /// </summary>
    public IList<string> AdditionalLocalesDirectories { get; } = [];

    /// <summary>
    /// Gets the list of plugin assemblies scanned for embedded <c>locales/{culture}/*.json</c> localization resources.
    /// </summary>
    public IList<Assembly> PluginLocaleAssemblies { get; } = [];
}
