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

using StreamActions.Core.Auth;
using StreamActions.Core.Workspaces;
using StreamActions.Web.Security;

namespace StreamActions.Web.Search;

/// <summary>
/// Default <see cref="IGlobalSearchService"/> aggregating registered <see cref="IWorkspaceSearchProvider"/>
/// implementations with strict permission and root-scope filtering.
/// </summary>
internal sealed class GlobalSearchService : IGlobalSearchService
{
    /// <summary>
    /// All registered workspace search providers.
    /// </summary>
    private readonly IReadOnlyList<IWorkspaceSearchProvider> _providers;

    /// <summary>
    /// Optional workspace permission evaluation service.
    /// </summary>
    private readonly IPermissionService? _permissionService;

    /// <summary>
    /// Optional panel user store used to resolve linked platform identities.
    /// </summary>
    private readonly IPanelUserStore? _panelUserStore;

    /// <summary>
    /// Optional workspace session context used to resolve workspace ownership context.
    /// </summary>
    private readonly IWorkspaceSessionContext? _workspaceSessionContext;

    /// <summary>
    /// Initializes a new instance of the <see cref="GlobalSearchService"/> class.
    /// </summary>
    /// <param name="providers">The registered search providers.</param>
    /// <param name="permissionService">Optional permission evaluation service.</param>
    /// <param name="panelUserStore">Optional panel user store.</param>
    /// <param name="workspaceSessionContext">Optional workspace session context.</param>
    public GlobalSearchService(
        IEnumerable<IWorkspaceSearchProvider> providers,
        IPermissionService? permissionService = null,
        IPanelUserStore? panelUserStore = null,
        IWorkspaceSessionContext? workspaceSessionContext = null)
    {
        ArgumentNullException.ThrowIfNull(providers);
        this._providers = [.. providers];
        this._permissionService = permissionService;
        this._panelUserStore = panelUserStore;
        this._workspaceSessionContext = workspaceSessionContext;
    }

    /// <inheritdoc />
    public async ValueTask<IReadOnlyList<GlobalSearchResult>> SearchAsync(
        GlobalSearchRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (string.IsNullOrWhiteSpace(request.QueryText) || request.User.Identity?.IsAuthenticated != true)
        {
            return [];
        }

        bool isRoot = AuthClaims.HasTrueClaim(request.User, AuthClaims.IsRootClaimType);
        bool includeRootScope = isRoot && request.IncludeRootScope;
        int maxResults = Math.Clamp(request.MaxResults, 1, 100);
        string? normalizedFilter = NormalizeCategoryFilter(request.CategoryFilter);

        WorkspaceSearchQuery providerQuery = new(
            WorkspaceId: request.WorkspaceId,
            QueryText: request.QueryText.Trim(),
            MaxResults: maxResults,
            CategoryFilter: normalizedFilter,
            IncludeRootScope: includeRootScope);

        IReadOnlyList<PlatformUserIdentity> actors = await PanelActorResolver
            .ResolveActorsAsync(
                request.User,
                this._workspaceSessionContext?.ActiveWorkspace,
                this._panelUserStore,
                cancellationToken)
            .ConfigureAwait(false);

        List<WorkspaceSearchResultItem> rawHits = [];
        foreach (IWorkspaceSearchProvider provider in this._providers)
        {
            cancellationToken.ThrowIfCancellationRequested();
            IReadOnlyList<WorkspaceSearchResultItem> providerHits = await provider
                .SearchAsync(providerQuery, cancellationToken)
                .ConfigureAwait(false);
            if (providerHits is { Count: > 0 })
            {
                rawHits.AddRange(providerHits);
            }
        }

        Dictionary<string, bool> permissionCache = new(StringComparer.OrdinalIgnoreCase);
        List<GlobalSearchResult> filtered = [];

        foreach (WorkspaceSearchResultItem item in rawHits)
        {
            if (item is null)
            {
                continue;
            }

            // Never surface root-scoped results to non-Root users or when Root scope is disabled.
            if (item.IsRootScope && (!isRoot || !includeRootScope))
            {
                continue;
            }

            string categoryBucket = NormalizeCategoryBucket(item);
            if (normalizedFilter is not null
                && !string.Equals(categoryBucket, normalizedFilter, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (!string.IsNullOrWhiteSpace(item.RequiredPermission))
            {
                if (!permissionCache.TryGetValue(item.RequiredPermission, out bool allowed))
                {
                    allowed = await PanelActorResolver
                        .IsAnyActorAllowedAsync(
                            this._permissionService,
                            request.WorkspaceId,
                            actors,
                            item.RequiredPermission,
                            cancellationToken)
                        .ConfigureAwait(false);
                    permissionCache[item.RequiredPermission] = allowed;
                }

                if (!allowed)
                {
                    continue;
                }
            }

            string breadcrumb = FormatBreadcrumb(item, request.WorkspaceName);
            filtered.Add(new GlobalSearchResult(item, breadcrumb, categoryBucket));
        }

        return
        [
            .. filtered
                .OrderByDescending(static r => r.Item.RelevanceScore)
                .ThenBy(static r => r.Item.Title, StringComparer.OrdinalIgnoreCase)
                .Take(maxResults),
        ];
    }

    /// <summary>
    /// Formats a search item's location breadcrumb trail in <c>Workspace or ROOT &gt; Category &gt; Page &gt; Section</c> order.
    /// </summary>
    /// <param name="item">The search result item.</param>
    /// <param name="workspaceName">The active workspace name.</param>
    /// <returns>The formatted breadcrumb string.</returns>
    internal static string FormatBreadcrumb(WorkspaceSearchResultItem item, string? workspaceName)
    {
        string scopePrefix = item.IsRootScope
            ? "ROOT"
            : string.IsNullOrWhiteSpace(workspaceName) ? "Workspace" : workspaceName.Trim();

        List<string> segments = [scopePrefix];
        if (item.BreadcrumbSegments is { Count: > 0 })
        {
            foreach (string rawSegment in item.BreadcrumbSegments)
            {
                if (string.IsNullOrWhiteSpace(rawSegment))
                {
                    continue;
                }

                string trimmed = rawSegment.Trim();
                if (segments.Count == 1 && string.Equals(trimmed, scopePrefix, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                segments.Add(trimmed);
            }
        }
        else
        {
            if (!string.IsNullOrWhiteSpace(item.Category))
            {
                segments.Add(item.Category.Trim());
            }

            if (!string.IsNullOrWhiteSpace(item.Title))
            {
                segments.Add(item.Title.Trim());
            }
        }

        return string.Join(" > ", segments);
    }

    /// <summary>
    /// Normalizes a category filter string, treating blank or <c>"All"</c> as unfiltered.
    /// </summary>
    /// <param name="categoryFilter">The raw filter string.</param>
    /// <returns>The normalized category filter or <see langword="null"/>.</returns>
    private static string? NormalizeCategoryFilter(string? categoryFilter)
    {
        if (string.IsNullOrWhiteSpace(categoryFilter))
        {
            return null;
        }

        string trimmed = categoryFilter.Trim();
        return string.Equals(trimmed, "All", StringComparison.OrdinalIgnoreCase)
            ? null
            : trimmed;
    }

    /// <summary>
    /// Maps a search item's category/provider to its canonical search filter bucket.
    /// </summary>
    /// <param name="item">The search result item.</param>
    /// <returns>The canonical category bucket label.</returns>
    private static string NormalizeCategoryBucket(WorkspaceSearchResultItem item) => item.IsRootScope
            ? "Root Admin"
            : string.IsNullOrWhiteSpace(item.Category)
            ? "Pages"
            : item.Category.Trim();
}
