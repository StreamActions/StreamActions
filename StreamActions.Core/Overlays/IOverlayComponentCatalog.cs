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

namespace StreamActions.Core.Overlays;

/// <summary>
/// Aggregates all registered <see cref="IOverlayComponentProvider"/> implementations into a unified overlay component catalog.
/// </summary>
public interface IOverlayComponentCatalog
{
    /// <summary>
    /// Returns every overlay component descriptor registered in the catalog.
    /// </summary>
    /// <returns>A read-only list of <see cref="OverlayComponentDescriptor"/> entries.</returns>
    IReadOnlyList<OverlayComponentDescriptor> GetAll();

    /// <summary>
    /// Finds a component descriptor by its unique <paramref name="componentId"/>.
    /// </summary>
    /// <param name="componentId">The component type identifier (case-insensitive).</param>
    /// <returns>The matching <see cref="OverlayComponentDescriptor"/>, or <see langword="null"/> if unregistered.</returns>
    OverlayComponentDescriptor? GetById(string componentId);

    /// <summary>
    /// Returns all registered components belonging to <paramref name="category"/>.
    /// </summary>
    /// <param name="category">The category display name (case-insensitive).</param>
    /// <returns>A read-only list of matching <see cref="OverlayComponentDescriptor"/> entries.</returns>
    IReadOnlyList<OverlayComponentDescriptor> GetByCategory(string category);
}

/// <summary>
/// Default <see cref="IOverlayComponentCatalog"/> aggregating all injected <see cref="IOverlayComponentProvider"/> instances.
/// </summary>
public sealed class OverlayComponentCatalog : IOverlayComponentCatalog
{
    /// <summary>
    /// Ordered list of all distinct component descriptors.
    /// </summary>
    private readonly IReadOnlyList<OverlayComponentDescriptor> _all;

    /// <summary>
    /// Lookup index keyed by case-insensitive component identifier.
    /// </summary>
    private readonly Dictionary<string, OverlayComponentDescriptor> _byId;

    /// <summary>
    /// Initializes a new instance of the <see cref="OverlayComponentCatalog"/> class.
    /// </summary>
    /// <param name="providers">The registered component providers.</param>
    public OverlayComponentCatalog(IEnumerable<IOverlayComponentProvider> providers)
    {
        ArgumentNullException.ThrowIfNull(providers);

        List<OverlayComponentDescriptor> list = [];
        Dictionary<string, OverlayComponentDescriptor> byId = new(StringComparer.OrdinalIgnoreCase);

        foreach (IOverlayComponentProvider provider in providers)
        {
            if (provider is null)
            {
                continue;
            }

            foreach (OverlayComponentDescriptor descriptor in provider.GetOverlayComponents())
            {
                if (descriptor is null || string.IsNullOrWhiteSpace(descriptor.ComponentId))
                {
                    continue;
                }

                if (byId.TryAdd(descriptor.ComponentId, descriptor))
                {
                    list.Add(descriptor);
                }
            }
        }

        this._all = list.AsReadOnly();
        this._byId = byId;
    }

    /// <inheritdoc/>
    public IReadOnlyList<OverlayComponentDescriptor> GetAll() => this._all;

    /// <inheritdoc/>
    public OverlayComponentDescriptor? GetById(string componentId) =>
        string.IsNullOrWhiteSpace(componentId)
            ? null
            : this._byId.GetValueOrDefault(componentId.Trim());

    /// <inheritdoc/>
    public IReadOnlyList<OverlayComponentDescriptor> GetByCategory(string category) =>
        string.IsNullOrWhiteSpace(category)
            ? []
            : [.. this._all.Where(d => string.Equals(d.Category, category.Trim(), StringComparison.OrdinalIgnoreCase))];
}
