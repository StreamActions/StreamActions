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

using StreamActions.Core.Entities.Permissions;
using StreamActions.Core.Permissions;

namespace StreamActions.Web.Search;

/// <summary>
/// Built-in <see cref="IWorkspaceSearchProvider"/> searching workspace permission groups, group members/moderators,
/// and registered permission keys.
/// </summary>
/// <remarks>
/// Initializes a new instance of the <see cref="ViewersAndPermissionsSearchProvider"/> class.
/// </remarks>
/// <param name="permissionStore">Optional permission store.</param>
/// <param name="permissionRegistry">Optional permission registry.</param>
internal sealed class ViewersAndPermissionsSearchProvider(
    IPermissionStore? permissionStore = null,
    IPermissionRegistry? permissionRegistry = null) : IWorkspaceSearchProvider
{
    /// <summary>
    /// Optional permission store for workspace groups and members.
    /// </summary>
    private readonly IPermissionStore? _permissionStore = permissionStore;

    /// <summary>
    /// Optional permission descriptor registry.
    /// </summary>
    private readonly IPermissionRegistry? _permissionRegistry = permissionRegistry;

    /// <inheritdoc />
    public string ProviderId => "viewers-permissions";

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
        List<WorkspaceSearchResultItem> matches = [];

        if (this._permissionStore is not null && query.WorkspaceId != Guid.Empty)
        {
            IReadOnlyList<PermissionGroup> groups = await this._permissionStore
                .GetGroupsAsync(query.WorkspaceId, cancellationToken)
                .ConfigureAwait(false);

            foreach (PermissionGroup group in groups)
            {
                if (group.Name.Contains(needle, StringComparison.OrdinalIgnoreCase)
                    || (!string.IsNullOrWhiteSpace(group.MappedPlatformDesignation)
                        && group.MappedPlatformDesignation.Contains(needle, StringComparison.OrdinalIgnoreCase)))
                {
                    matches.Add(new WorkspaceSearchResultItem(
                        ProviderId: this.ProviderId,
                        Title: group.Name,
                        Subtitle: "Permission Group",
                        Route: "/permissions",
                        Icon: "users",
                        Category: "Permissions",
                        RelevanceScore: 5.5d,
                        BreadcrumbSegments: ["Permissions", "Groups", group.Name],
                        RequiredPermission: BuiltInPermissionKeys.UiPermissionsManage,
                        IsRootScope: false));
                }

                IReadOnlyList<PermissionGroupMember> members = await this._permissionStore
                    .GetGroupMembersAsync(group.Id, cancellationToken)
                    .ConfigureAwait(false);

                foreach (PermissionGroupMember member in members)
                {
                    string display = string.IsNullOrWhiteSpace(member.LastKnownUsername)
                        ? member.PlatformUserId
                        : member.LastKnownUsername;

                    if (!display.Contains(needle, StringComparison.OrdinalIgnoreCase)
                        && !member.PlatformUserId.Contains(needle, StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    matches.Add(new WorkspaceSearchResultItem(
                        ProviderId: this.ProviderId,
                        Title: display,
                        Subtitle: $"{group.Name} ({member.PlatformId}:{member.PlatformUserId})",
                        Route: "/permissions",
                        Icon: "user",
                        Category: "Viewers & Moderators",
                        RelevanceScore: 6.5d,
                        BreadcrumbSegments: ["Viewers & Moderators", group.Name, display],
                        RequiredPermission: BuiltInPermissionKeys.UiPermissionsManage,
                        IsRootScope: false));
                }
            }
        }

        if (this._permissionRegistry is not null)
        {
            foreach (PermissionDescriptor descriptor in this._permissionRegistry.GetAll())
            {
                if (!descriptor.Key.Contains(needle, StringComparison.OrdinalIgnoreCase)
                    && !descriptor.DisplayName.Contains(needle, StringComparison.OrdinalIgnoreCase)
                    && !descriptor.Description.Contains(needle, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                matches.Add(new WorkspaceSearchResultItem(
                    ProviderId: this.ProviderId,
                    Title: descriptor.DisplayName,
                    Subtitle: descriptor.Key,
                    Route: "/permissions",
                    Icon: "lock",
                    Category: "Permissions",
                    RelevanceScore: descriptor.Key.Contains(needle, StringComparison.OrdinalIgnoreCase) ? 4.5d : 3.0d,
                    BreadcrumbSegments: ["Permissions", descriptor.Category, descriptor.DisplayName],
                    RequiredPermission: BuiltInPermissionKeys.UiPermissionsManage,
                    IsRootScope: false));
            }
        }

        return [.. matches.OrderByDescending(static r => r.RelevanceScore).Take(query.MaxResults)];
    }
}
