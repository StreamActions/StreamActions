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
using StreamActions.YouTube.UI.Components.Widgets;
using System.Diagnostics.CodeAnalysis;

namespace StreamActions.YouTube.UI.Plugins;

/// <summary>
/// First-party <see cref="IPlatformUiModule"/> declaring YouTube Live navigation categories and dashboard widgets.
/// </summary>
public sealed class YouTubePlatformUiModule : IPlatformUiModule
{
    /// <summary>
    /// Navigation item for the YouTube Live, quota, chapters, and latest videos management page.
    /// </summary>
    private static readonly UiNavItem _liveAndChaptersNavItem = new(
        Title: "Live & Chapters",
        Route: "/youtube/live",
        Icon: "video",
        RequiredPermission: YouTubeUiPermissions.UiYouTubeView,
        SortOrder: 10,
        TitleKey: "ui.youtube.nav.liveAndChapters");

    /// <summary>
    /// Shared navigation item for YouTube OAuth and bot account connections.
    /// </summary>
    private static readonly UiNavItem _accountsNavItem = new(
        Title: "OAuth & Bot Account",
        Route: "/workspace/platforms",
        Icon: "plug",
        RequiredPermission: BuiltInPermissionKeys.UiPanelAccess,
        SortOrder: 20,
        TitleKey: "ui.youtube.nav.accounts");

    /// <summary>
    /// Shared navigation item for YouTube commands and tags.
    /// </summary>
    private static readonly UiNavItem _commandsNavItem = new(
        Title: "YouTube Commands & Tags",
        Route: "/commands",
        Icon: "terminal",
        RequiredPermission: BuiltInPermissionKeys.UiCommandsView,
        SortOrder: 30,
        TitleKey: "ui.youtube.nav.commandsAndTags");

    /// <summary>
    /// Cached navigation categories contributed when YouTube is the primary workspace platform.
    /// </summary>
    private static readonly IReadOnlyList<UiNavCategory> _primaryNavCategories =
    [
        new UiNavCategory(
            Id: "youtube-live",
            Title: "YouTube Live",
            Icon: "youtube",
            SortOrder: 105,
            Items: [_liveAndChaptersNavItem, _accountsNavItem, _commandsNavItem],
            DefaultExpanded: true,
            CategoryNameKey: "ui.youtube.categories.live"),
    ];

    /// <summary>
    /// Cached navigation categories contributed when YouTube is a simulcast peer platform.
    /// </summary>
    private static readonly IReadOnlyList<UiNavCategory> _simulcastNavCategories =
    [
        new UiNavCategory(
            Id: "youtube-live",
            Title: "YouTube Live",
            Icon: "youtube",
            SortOrder: 105,
            Items: [_liveAndChaptersNavItem, _accountsNavItem, _commandsNavItem],
            DefaultExpanded: false,
            CategoryNameKey: "ui.youtube.categories.live"),
    ];

    /// <summary>
    /// Cached navigation categories contributed when YouTube is attached as an add-on platform.
    /// </summary>
    private static readonly IReadOnlyList<UiNavCategory> _addonNavCategories =
    [
        new UiNavCategory(
            Id: "youtube-connection",
            Title: "YouTube Connection",
            Icon: "youtube",
            SortOrder: 115,
            Items: [_accountsNavItem],
            DefaultExpanded: false,
            CategoryNameKey: "ui.youtube.categories.connection"),
    ];

    /// <summary>
    /// Cached dashboard widget descriptors exposed for primary and simulcast YouTube platforms.
    /// </summary>
    private static readonly IReadOnlyList<UiDashboardWidgetDescriptor> _dashboardWidgets =
    [
        new UiDashboardWidgetDescriptor(
            WidgetId: "youtube-status",
            Title: "YouTube Live Status",
            ComponentType: typeof(YouTubeStatusWidget),
            RequiredPermission: YouTubeUiPermissions.UiYouTubeView,
            SortOrder: 15,
            Description: "Displays YouTube Live stream status, concurrent viewers, gRPC chat state, and daily API quota gauge.",
            TitleKey: "ui.youtube.widgets.status"),
    ];

    /// <inheritdoc/>
    public string PlatformId => "youtube";

    /// <inheritdoc/>
    public string DisplayName => "YouTube Live";

    /// <inheritdoc/>
    public string? LocalizationModule => "youtube";

    /// <inheritdoc/>
    public string? DisplayNameKey => "ui.youtube.displayName";

    /// <inheritdoc/>
    public IReadOnlyList<UiNavCategory> NavCategories => _primaryNavCategories;

    /// <inheritdoc/>
    [SuppressMessage("Naming", "CA1721:Property names should not match get methods", Justification = "DashboardWidgets provides default role-independent descriptors while GetDashboardWidgets(PlatformRole) supports role-aware filtering.")]
    public IReadOnlyList<UiDashboardWidgetDescriptor> DashboardWidgets => _dashboardWidgets;

    /// <inheritdoc/>
    public IReadOnlyList<UiNavCategory> GetNavigationCategories(PlatformRole activeRole) => activeRole switch
    {
        PlatformRole.Primary => _primaryNavCategories,
        PlatformRole.SimulcastPeer => _simulcastNavCategories,
        PlatformRole.Addon => _addonNavCategories,
        _ => _primaryNavCategories,
    };

    /// <inheritdoc/>
    public IReadOnlyList<UiDashboardWidgetDescriptor> GetDashboardWidgets(PlatformRole activeRole) => activeRole switch
    {
        PlatformRole.Primary or PlatformRole.SimulcastPeer => _dashboardWidgets,
        PlatformRole.Addon => [],
        _ => [],
    };
}
