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

namespace StreamActions.Core.Localization;

/// <summary>
/// Represents a single localization catalog string entry alongside its <c>en-US</c> reference and effective culture value.
/// </summary>
/// <param name="Module">The catalog module name (for example, <c>core</c> or <c>twitch</c>).</param>
/// <param name="Key">The flattened dotted localization key.</param>
/// <param name="ReferenceEnUsValue">The canonical <c>en-US</c> reference string value, or empty if absent.</param>
/// <param name="EffectiveCatalogValue">The effective catalog value resolved for the requested culture across fallback layers.</param>
[SuppressMessage("Naming", "CA1716:Identifiers should not match keywords", Justification = "Property name 'Module' matches the StreamActions localization catalog terminology.")]
public sealed record LocalizationCatalogStringEntry(
    string Module,
    string Key,
    string ReferenceEnUsValue,
    string EffectiveCatalogValue);

/// <summary>
/// Enumerates loaded localization modules, flattened strings, and localized command definitions across host and plugin catalogs.
/// </summary>
public interface ILocalizationCatalogExplorer
{
    /// <summary>
    /// Lists all discovered catalog module names available for the specified <paramref name="culture"/> and its fallback chain.
    /// </summary>
    /// <param name="culture">The BCP-47 culture code.</param>
    /// <returns>An ordered read-only list of module names.</returns>
    IReadOnlyList<string> GetCatalogModules(string culture);

    /// <summary>
    /// Enumerates all flattened localization string keys across all host and discovered plugin modules for <paramref name="culture"/>.
    /// </summary>
    /// <param name="culture">The target BCP-47 culture code.</param>
    /// <returns>An ordered read-only list of <see cref="LocalizationCatalogStringEntry"/> items.</returns>
    IReadOnlyList<LocalizationCatalogStringEntry> GetCatalogStrings(string culture);

    /// <summary>
    /// Enumerates all localized command definitions resolved from loaded catalogs for <paramref name="culture"/>.
    /// </summary>
    /// <param name="culture">The target BCP-47 culture code.</param>
    /// <returns>An ordered read-only list of <see cref="LocalizedCommandDefinition"/> entries.</returns>
    IReadOnlyList<LocalizedCommandDefinition> GetCatalogCommands(string culture);
}
