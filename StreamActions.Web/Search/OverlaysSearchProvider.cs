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

using StreamActions.Core.Entities.Features;
using StreamActions.Core.Overlays;
using System.Globalization;

namespace StreamActions.Web.Search;

/// <summary>
/// Built-in <see cref="IWorkspaceSearchProvider"/> indexing workspace browser-source overlays
/// and registered built-in/plugin overlay component descriptors from <see cref="IOverlayComponentCatalog"/>.
/// </summary>
/// <remarks>
/// Initializes a new instance of the <see cref="OverlaysSearchProvider"/> class.
/// </remarks>
/// <param name="overlayService">Optional workspace overlay service.</param>
/// <param name="componentCatalog">Optional overlay component catalog.</param>
internal sealed class OverlaysSearchProvider(
    IWorkspaceOverlayService? overlayService = null,
    IOverlayComponentCatalog? componentCatalog = null) : IWorkspaceSearchProvider
{
    /// <summary>
    /// Optional workspace overlay service providing persisted workspace overlays.
    /// </summary>
    private readonly IWorkspaceOverlayService? _overlayService = overlayService;

    /// <summary>
    /// Optional overlay component catalog providing built-in and plugin overlay component types.
    /// </summary>
    private readonly IOverlayComponentCatalog? _componentCatalog = componentCatalog;

    /// <inheritdoc />
    public string ProviderId => "overlays";

    /// <inheritdoc />
    public async ValueTask<IReadOnlyList<WorkspaceSearchResultItem>> SearchAsync(
        WorkspaceSearchQuery query,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);

        if (string.IsNullOrWhiteSpace(query.QueryText)
            || (this._overlayService is null && this._componentCatalog is null))
        {
            return [];
        }

        string needle = query.QueryText.Trim();
        List<WorkspaceSearchResultItem> matches = [];

        if (this._overlayService is not null && query.WorkspaceId != Guid.Empty)
        {
            IReadOnlyList<WorkspaceOverlay> overlays = await this._overlayService
                .ListAsync(query.WorkspaceId, cancellationToken)
                .ConfigureAwait(false);

            foreach (WorkspaceOverlay overlay in overlays)
            {
                string dimensions = string.Create(CultureInfo.InvariantCulture, $"{overlay.Width}x{overlay.Height}");
                bool exactMatch = string.Equals(overlay.Name, needle, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(overlay.Slug, needle, StringComparison.OrdinalIgnoreCase);
                bool nameMatches = overlay.Name.Contains(needle, StringComparison.OrdinalIgnoreCase);
                bool slugOrSizeMatches = overlay.Slug.Contains(needle, StringComparison.OrdinalIgnoreCase)
                    || dimensions.Contains(needle, StringComparison.OrdinalIgnoreCase);

                if (!nameMatches && !slugOrSizeMatches)
                {
                    continue;
                }

                double score = exactMatch ? 9.0d : nameMatches ? 6.5d : 4.0d;

                matches.Add(new WorkspaceSearchResultItem(
                    ProviderId: this.ProviderId,
                    Title: overlay.Name,
                    Subtitle: $"{dimensions} · {overlay.ScalingMode} · Rev {overlay.Revision}",
                    Route: $"/overlays/editor/{overlay.Id:D}",
                    Icon: "layers",
                    Category: "Overlays",
                    RelevanceScore: score,
                    BreadcrumbSegments: ["Overlays & Alerts", overlay.Name],
                    RequiredPermission: BuiltInPermissionKeys.UiOverlaysView,
                    IsRootScope: false));
            }
        }

        if (this._componentCatalog is not null)
        {
            foreach (OverlayComponentDescriptor component in this._componentCatalog.GetAll())
            {
                bool exactMatch = string.Equals(component.DisplayName, needle, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(component.ComponentId, needle, StringComparison.OrdinalIgnoreCase);
                bool primaryMatch = component.DisplayName.Contains(needle, StringComparison.OrdinalIgnoreCase)
                    || component.ComponentId.Contains(needle, StringComparison.OrdinalIgnoreCase);
                bool categoryMatch = !string.IsNullOrWhiteSpace(component.Category)
                    && component.Category.Contains(needle, StringComparison.OrdinalIgnoreCase);
                bool descriptionMatch = component.Description.Contains(needle, StringComparison.OrdinalIgnoreCase);

                if (!primaryMatch && !categoryMatch && !descriptionMatch)
                {
                    continue;
                }

                double score = exactMatch ? 8.0d : primaryMatch ? 5.5d : categoryMatch ? 3.5d : 2.5d;
                string categoryLabel = string.IsNullOrWhiteSpace(component.Category) ? "General" : component.Category;

                matches.Add(new WorkspaceSearchResultItem(
                    ProviderId: this.ProviderId,
                    Title: component.DisplayName,
                    Subtitle: $"{categoryLabel} ({component.ComponentId}) — {component.Description}",
                    Route: $"/overlays?component={Uri.EscapeDataString(component.ComponentId)}",
                    Icon: "layers",
                    Category: "Overlay Components",
                    RelevanceScore: score,
                    BreadcrumbSegments: ["Overlays & Alerts", "Components", component.DisplayName],
                    RequiredPermission: BuiltInPermissionKeys.UiOverlaysView,
                    IsRootScope: false));
            }
        }

        return [.. matches.OrderByDescending(static r => r.RelevanceScore).Take(query.MaxResults)];
    }
}
