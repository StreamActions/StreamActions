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

using System.Security.Claims;

namespace StreamActions.Web.Search;

/// <summary>
/// Represents an aggregated global search request executed by <see cref="IGlobalSearchService"/>.
/// </summary>
/// <param name="WorkspaceId">The active workspace identifier.</param>
/// <param name="WorkspaceName">The display name of the active workspace, used in breadcrumb formatting.</param>
/// <param name="QueryText">The raw search query entered by the operator.</param>
/// <param name="User">The authenticated panel user principal used for permission filtering.</param>
/// <param name="MaxResults">The maximum number of aggregated results to return.</param>
/// <param name="CategoryFilter">Optional category or result-type filter (for example, <c>Pages</c> or <c>Commands</c>).</param>
/// <param name="IncludeRootScope">Whether root-scoped results may be included when the user is a root operator.</param>
public sealed record GlobalSearchRequest(
    Guid WorkspaceId,
    string? WorkspaceName,
    string QueryText,
    ClaimsPrincipal User,
    int MaxResults = 25,
    string? CategoryFilter = null,
    bool IncludeRootScope = false);

/// <summary>
/// Represents a permission-filtered global search result enriched with a formatted breadcrumb trail.
/// </summary>
/// <param name="Item">The underlying search hit returned by an <see cref="IWorkspaceSearchProvider"/>.</param>
/// <param name="BreadcrumbDisplay">The formatted <c>Workspace or ROOT &gt; Category &gt; Page &gt; Section</c> breadcrumb trail.</param>
/// <param name="CategoryBucket">The normalized category filter bucket for this result.</param>
public sealed record GlobalSearchResult(
    WorkspaceSearchResultItem Item,
    string BreadcrumbDisplay,
    string CategoryBucket);

/// <summary>
/// Aggregates <see cref="IWorkspaceSearchProvider"/> results, enforces permission and root-scope filtering,
/// and formats location breadcrumbs for the web panel search bar and search results page.
/// </summary>
public interface IGlobalSearchService
{
    /// <summary>
    /// Searches across all registered <see cref="IWorkspaceSearchProvider"/> implementations.
    /// </summary>
    /// <param name="request">The global search request.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A permission-filtered, relevance-ordered list of <see cref="GlobalSearchResult"/> entries.</returns>
    ValueTask<IReadOnlyList<GlobalSearchResult>> SearchAsync(
        GlobalSearchRequest request,
        CancellationToken cancellationToken = default);
}
