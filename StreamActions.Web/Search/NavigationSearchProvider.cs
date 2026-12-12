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

using StreamActions.Core.Entities.Workspaces;
using StreamActions.Core.Workspaces;
using StreamActions.Web.Navigation;

namespace StreamActions.Web.Search;

/// <summary>
/// Built-in <see cref="IWorkspaceSearchProvider"/> indexing core pages, dynamic <see cref="IPlatformUiModule"/> routes,
/// and root administration pages.
/// </summary>
internal sealed class NavigationSearchProvider : IWorkspaceSearchProvider
{
    /// <summary>
    /// Registered platform UI modules contributing navigation categories.
    /// </summary>
    private readonly IReadOnlyList<IPlatformUiModule> _platformModules;

    /// <summary>
    /// Optional workspace store used to determine attached platforms for the queried workspace.
    /// </summary>
    private readonly IWorkspaceStore? _workspaceStore;

    /// <summary>
    /// Initializes a new instance of the <see cref="NavigationSearchProvider"/> class.
    /// </summary>
    /// <param name="platformModules">The registered platform UI modules.</param>
    /// <param name="workspaceStore">Optional workspace store.</param>
    public NavigationSearchProvider(
        IEnumerable<IPlatformUiModule> platformModules,
        IWorkspaceStore? workspaceStore = null)
    {
        ArgumentNullException.ThrowIfNull(platformModules);
        this._platformModules = [.. platformModules];
        this._workspaceStore = workspaceStore;
    }

    /// <inheritdoc />
    public string ProviderId => "navigation";

    /// <inheritdoc />
    public async ValueTask<IReadOnlyList<WorkspaceSearchResultItem>> SearchAsync(
        WorkspaceSearchQuery query,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);

        if (string.IsNullOrWhiteSpace(query.QueryText))
        {
            return [];
        }

        string needle = query.QueryText.Trim();
        List<WorkspaceSearchResultItem> results = [];

        foreach (UiNavCategory category in ShellNavigationCatalog.CoreCategories)
        {
            AddMatchingItems(results, category, needle, isRootScope: false);
        }

        IReadOnlyList<WorkspacePlatform> platforms = this._workspaceStore is not null && query.WorkspaceId != Guid.Empty
            ? await this._workspaceStore.GetPlatformsAsync(query.WorkspaceId, cancellationToken).ConfigureAwait(false)
            : [];

        if (platforms.Count > 0)
        {
            foreach (WorkspacePlatform platform in platforms)
            {
                IPlatformUiModule? module = this._platformModules.FirstOrDefault(m =>
                    string.Equals(m.PlatformId, platform.PlatformId, StringComparison.OrdinalIgnoreCase));
                if (module is null)
                {
                    continue;
                }

                foreach (UiNavCategory category in module.GetNavigationCategories(platform.Role))
                {
                    AddMatchingItems(results, category, needle, isRootScope: false);
                }
            }
        }
        else
        {
            foreach (IPlatformUiModule module in this._platformModules)
            {
                foreach (UiNavCategory category in module.NavCategories)
                {
                    AddMatchingItems(results, category, needle, isRootScope: false);
                }
            }
        }

        if (query.IncludeRootScope)
        {
            AddMatchingItems(results, ShellNavigationCatalog.InstanceAdminCategory, needle, isRootScope: true);
        }

        return [.. results.OrderByDescending(static r => r.RelevanceScore).Take(query.MaxResults)];
    }

    /// <summary>
    /// Adds matching items from <paramref name="category"/> into <paramref name="results"/>.
    /// </summary>
    /// <param name="results">The accumulator list.</param>
    /// <param name="category">The navigation category to inspect.</param>
    /// <param name="needle">The trimmed query text.</param>
    /// <param name="isRootScope">Whether the category belongs to root administration scope.</param>
    private static void AddMatchingItems(
        List<WorkspaceSearchResultItem> results,
        UiNavCategory category,
        string needle,
        bool isRootScope)
    {
        foreach (UiNavItem item in category.Items)
        {
            double score = ScoreMatch(needle, item.Title, category.Title, item.Route);
            if (score <= 0d)
            {
                continue;
            }

            results.Add(new WorkspaceSearchResultItem(
                ProviderId: "navigation",
                Title: item.Title,
                Subtitle: $"{category.Title} ({item.Route})",
                Route: item.Route,
                Icon: item.Icon,
                Category: isRootScope ? "Root Admin" : "Pages",
                RelevanceScore: score,
                BreadcrumbSegments: [isRootScope ? "Root Admin" : "Pages", category.Title, item.Title],
                RequiredPermission: item.RequiredPermission,
                IsRootScope: isRootScope));
        }
    }

    /// <summary>
    /// Scores how closely a navigation item matches the query text.
    /// </summary>
    /// <param name="needle">The search term.</param>
    /// <param name="title">The item title.</param>
    /// <param name="category">The category title.</param>
    /// <param name="route">The route path.</param>
    /// <returns>A positive score if matched; otherwise <c>0</c>.</returns>
    private static double ScoreMatch(string needle, string title, string category, string route) => string.Equals(title, needle, StringComparison.OrdinalIgnoreCase)
            ? 10.0d
            : title.StartsWith(needle, StringComparison.OrdinalIgnoreCase)
            ? 6.0d
            : title.Contains(needle, StringComparison.OrdinalIgnoreCase)
            ? 4.0d
            : category.Contains(needle, StringComparison.OrdinalIgnoreCase)
            || route.Contains(needle, StringComparison.OrdinalIgnoreCase)
            ? 2.0d
            : 0d;
}
