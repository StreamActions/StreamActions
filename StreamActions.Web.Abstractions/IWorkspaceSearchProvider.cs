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

namespace StreamActions.Web.Abstractions;

/// <summary>
/// Represents a workspace-scoped web panel search query dispatched to <see cref="IWorkspaceSearchProvider"/> implementations.
/// </summary>
/// <param name="WorkspaceId">The active workspace identifier.</param>
/// <param name="QueryText">The raw search text entered by the operator.</param>
/// <param name="MaxResults">The maximum number of results requested from each provider.</param>
/// <param name="CategoryFilter">An optional category filter to narrow results.</param>
/// <param name="IncludeRootScope">Whether root-admin global results may also be included alongside workspace-scoped hits.</param>
public sealed record WorkspaceSearchQuery(
    Guid WorkspaceId,
    string QueryText,
    int MaxResults = 20,
    string? CategoryFilter = null,
    bool IncludeRootScope = false);

/// <summary>
/// Represents a single search hit returned by an <see cref="IWorkspaceSearchProvider"/>.
/// </summary>
/// <param name="ProviderId">The identifier of the <see cref="IWorkspaceSearchProvider"/> that produced this hit.</param>
/// <param name="Title">The primary display title for the result.</param>
/// <param name="Subtitle">Optional secondary descriptive text.</param>
/// <param name="Route">Optional relative navigation route when the result is selected.</param>
/// <param name="Icon">Optional icon identifier.</param>
/// <param name="Category">Optional result category label.</param>
/// <param name="RelevanceScore">Relative relevance score for ordering results across providers.</param>
/// <param name="BreadcrumbSegments">Optional ordered breadcrumb trail segments describing the item's location.</param>
/// <param name="RequiredPermission">Optional permission key required to access the result target.</param>
/// <param name="IsRootScope">Whether this search hit belongs to root/global administration scope rather than a single workspace.</param>
public sealed record WorkspaceSearchResultItem(
    string ProviderId,
    string Title,
    string? Subtitle = null,
    string? Route = null,
    string? Icon = null,
    string? Category = null,
    double RelevanceScore = 1.0d,
    IReadOnlyList<string>? BreadcrumbSegments = null,
    string? RequiredPermission = null,
    bool IsRootScope = false);

/// <summary>
/// Contributes searchable workspace items to the web panel command palette and search bar.
/// </summary>
public interface IWorkspaceSearchProvider
{
    /// <summary>
    /// Gets the unique identifier for this search provider.
    /// </summary>
    string ProviderId { get; }

    /// <summary>
    /// Searches workspace data matching <paramref name="query"/>.
    /// </summary>
    /// <param name="query">The search query parameters.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A read-only list of matching <see cref="WorkspaceSearchResultItem"/> entries.</returns>
    ValueTask<IReadOnlyList<WorkspaceSearchResultItem>> SearchAsync(
        WorkspaceSearchQuery query,
        CancellationToken cancellationToken = default);
}
