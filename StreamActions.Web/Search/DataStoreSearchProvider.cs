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

namespace StreamActions.Web.Search;

/// <summary>
/// Built-in <see cref="IWorkspaceSearchProvider"/> searching workspace datastore keys and virtual script files.
/// </summary>
/// <remarks>
/// Initializes a new instance of the <see cref="DataStoreSearchProvider"/> class.
/// </remarks>
/// <param name="keyValueStore">Optional workspace key-value datastore.</param>
internal sealed class DataStoreSearchProvider(IWorkspaceKeyValueStore? keyValueStore = null) : IWorkspaceSearchProvider
{
    /// <summary>
    /// Optional workspace key-value datastore.
    /// </summary>
    private readonly IWorkspaceKeyValueStore? _keyValueStore = keyValueStore;

    /// <inheritdoc />
    public string ProviderId => "datastore";

    /// <inheritdoc />
    public async ValueTask<IReadOnlyList<WorkspaceSearchResultItem>> SearchAsync(
        WorkspaceSearchQuery query,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);

        if (this._keyValueStore is null
            || query.WorkspaceId == Guid.Empty
            || string.IsNullOrWhiteSpace(query.QueryText))
        {
            return [];
        }

        string needle = query.QueryText.Trim();
        List<WorkspaceSearchResultItem> matches = [];

        (string Table, string Section, string Label, string Route)[] scopes =
        [
            ("default", "default", "DataStore", "/datastore"),
            ("scripts", "files", "Virtual Files", "/scripts"),
        ];

        foreach ((string table, string section, string label, string route) in scopes)
        {
            IReadOnlyList<string> keys = await this._keyValueStore
                .GetKeysAsync(query.WorkspaceId, table, section, cancellationToken)
                .ConfigureAwait(false);

            foreach (string key in keys)
            {
                if (!key.Contains(needle, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                matches.Add(new WorkspaceSearchResultItem(
                    ProviderId: this.ProviderId,
                    Title: key,
                    Subtitle: $"{label} ({table}/{section})",
                    Route: route,
                    Icon: "database",
                    Category: "Virtual Files & DataStore",
                    RelevanceScore: string.Equals(key, needle, StringComparison.OrdinalIgnoreCase) ? 8.0d : 4.5d,
                    BreadcrumbSegments: ["Virtual Files & DataStore", label, key],
                    RequiredPermission: BuiltInPermissionKeys.UiDatastoreView,
                    IsRootScope: false));
            }
        }

        return [.. matches.OrderByDescending(static r => r.RelevanceScore).Take(query.MaxResults)];
    }
}
