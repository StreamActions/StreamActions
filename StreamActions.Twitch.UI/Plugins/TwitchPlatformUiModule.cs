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
using StreamActions.Abstractions.Platforms;
using StreamActions.Web.Abstractions;

namespace StreamActions.Twitch.UI.Plugins;

/// <summary>
/// First-party <see cref="IPlatformUiModule"/> declaring Twitch navigation categories and dashboard widgets.
/// </summary>
public sealed class TwitchPlatformUiModule : IPlatformUiModule
{
    /// <summary>
    /// Shared navigation item for Twitch platform account connections.
    /// </summary>
    private static readonly UiNavItem _accountsNavItem = new(
        Title: "Twitch Accounts",
        Route: "/workspace/platforms",
        Icon: "plug",
        RequiredPermission: BuiltInPermissionKeys.UiPanelAccess,
        SortOrder: 10,
        TitleKey: "ui.twitch.nav.accounts");

    /// <summary>
    /// Shared navigation item for Twitch commands and tags.
    /// </summary>
    private static readonly UiNavItem _commandsNavItem = new(
        Title: "Twitch Commands & Tags",
        Route: "/commands",
        Icon: "terminal",
        RequiredPermission: BuiltInPermissionKeys.UiCommandsView,
        SortOrder: 20,
        TitleKey: "ui.twitch.nav.commandsAndTags");

    /// <summary>
    /// Cached navigation categories contributed when Twitch is the primary workspace platform.
    /// </summary>
    private static readonly IReadOnlyList<UiNavCategory> _primaryNavCategories =
    [
        new UiNavCategory(
            Id: "twitch",
            Title: "Twitch",
            Icon: "twitch",
            SortOrder: 100,
            Items: [_accountsNavItem, _commandsNavItem],
            DefaultExpanded: true,
            CategoryNameKey: "ui.twitch.categories.twitch"),
    ];

    /// <summary>
    /// Cached navigation categories contributed when Twitch is a simulcast peer platform.
    /// </summary>
    private static readonly IReadOnlyList<UiNavCategory> _simulcastNavCategories =
    [
        new UiNavCategory(
            Id: "twitch",
            Title: "Twitch",
            Icon: "twitch",
            SortOrder: 100,
            Items: [_accountsNavItem, _commandsNavItem],
            DefaultExpanded: false,
            CategoryNameKey: "ui.twitch.categories.twitch"),
    ];

    /// <summary>
    /// Cached navigation categories contributed when Twitch is attached as an add-on platform.
    /// </summary>
    private static readonly IReadOnlyList<UiNavCategory> _addonNavCategories =
    [
        new UiNavCategory(
            Id: "twitch",
            Title: "Twitch",
            Icon: "twitch",
            SortOrder: 100,
            Items: [_accountsNavItem],
            DefaultExpanded: false,
            CategoryNameKey: "ui.twitch.categories.twitch"),
    ];

    /// <inheritdoc/>
    public string PlatformId => "twitch";

    /// <inheritdoc/>
    public string DisplayName => "Twitch";

    /// <inheritdoc/>
    public string? LocalizationModule => "twitch";

    /// <inheritdoc/>
    public string? DisplayNameKey => "ui.twitch.displayName";

    /// <inheritdoc/>
    public IReadOnlyList<UiNavCategory> NavCategories => _primaryNavCategories;

    /// <inheritdoc/>
    public IReadOnlyList<UiDashboardWidgetDescriptor> DashboardWidgets => [];

    /// <inheritdoc/>
    public IReadOnlyList<UiNavCategory> GetNavigationCategories(PlatformRole activeRole) => activeRole switch
    {
        PlatformRole.Primary => _primaryNavCategories,
        PlatformRole.SimulcastPeer => _simulcastNavCategories,
        PlatformRole.Addon => _addonNavCategories,
        _ => _primaryNavCategories,
    };
}
