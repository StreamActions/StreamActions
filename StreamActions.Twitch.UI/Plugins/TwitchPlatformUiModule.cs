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

using StreamActions.Abstractions.Permissions;
using StreamActions.Web.Abstractions;

namespace StreamActions.Twitch.UI.Plugins;

/// <summary>
/// First-party <see cref="IPlatformUiModule"/> declaring Twitch navigation categories and dashboard widgets.
/// </summary>
public sealed class TwitchPlatformUiModule : IPlatformUiModule
{
    /// <summary>
    /// Cached navigation categories contributed by the Twitch UI module.
    /// </summary>
    private static readonly IReadOnlyList<UiNavCategory> _navCategories =
    [
        new UiNavCategory(
            Id: "twitch",
            Title: "Twitch",
            Icon: "twitch",
            SortOrder: 100,
            Items:
            [
                new UiNavItem(
                    Title: "Twitch Accounts",
                    Route: "/workspace/platforms",
                    Icon: "plug",
                    RequiredPermission: BuiltInPermissionKeys.UiPanelAccess,
                    SortOrder: 10),
                new UiNavItem(
                    Title: "Twitch Commands & Tags",
                    Route: "/commands",
                    Icon: "terminal",
                    RequiredPermission: BuiltInPermissionKeys.UiCommandsView,
                    SortOrder: 20),
            ]),
    ];

    /// <inheritdoc/>
    public string PlatformId => "twitch";

    /// <inheritdoc/>
    public string DisplayName => "Twitch";

    /// <inheritdoc/>
    public IReadOnlyList<UiNavCategory> NavCategories => _navCategories;

    /// <inheritdoc/>
    public IReadOnlyList<UiDashboardWidgetDescriptor> DashboardWidgets => [];
}
