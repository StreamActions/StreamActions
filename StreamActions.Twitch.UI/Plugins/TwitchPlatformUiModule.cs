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
using StreamActions.Twitch.UI.Components.Widgets;
using StreamActions.Web.Abstractions;
using System.Diagnostics.CodeAnalysis;

namespace StreamActions.Twitch.UI.Plugins;

/// <summary>
/// First-party <see cref="IPlatformUiModule"/> declaring Twitch navigation categories and dashboard widgets.
/// </summary>
public sealed class TwitchPlatformUiModule : IPlatformUiModule
{
    /// <summary>
    /// Navigation item for Twitch custom Channel Points rewards.
    /// </summary>
    private static readonly UiNavItem _channelPointsNavItem = new(
        Title: "Channel Points",
        Route: "/twitch/channel-points",
        Icon: "sparkles",
        RequiredPermission: TwitchUiPermissions.UiTwitchChannelPointsView,
        SortOrder: 10,
        TitleKey: "ui.twitch.nav.channelPoints");

    /// <summary>
    /// Navigation item for the live Twitch Channel Points redemption queue.
    /// </summary>
    private static readonly UiNavItem _redemptionsNavItem = new(
        Title: "Redemptions",
        Route: "/twitch/redemptions",
        Icon: "inbox",
        RequiredPermission: TwitchUiPermissions.UiTwitchRedemptionsView,
        SortOrder: 20,
        TitleKey: "ui.twitch.nav.redemptions");

    /// <summary>
    /// Navigation item for Twitch Channel Points predictions.
    /// </summary>
    private static readonly UiNavItem _predictionsNavItem = new(
        Title: "Predictions",
        Route: "/twitch/predictions",
        Icon: "scale",
        RequiredPermission: TwitchUiPermissions.UiTwitchPredictionsView,
        SortOrder: 30,
        TitleKey: "ui.twitch.nav.predictions");

    /// <summary>
    /// Navigation item for Twitch native channel polls.
    /// </summary>
    private static readonly UiNavItem _pollsNavItem = new(
        Title: "Polls",
        Route: "/twitch/polls",
        Icon: "bar-chart",
        RequiredPermission: TwitchUiPermissions.UiTwitchPollsView,
        SortOrder: 40,
        TitleKey: "ui.twitch.nav.polls");

    /// <summary>
    /// Navigation item for Twitch EventSub connection and shard diagnostics.
    /// </summary>
    private static readonly UiNavItem _eventSubNavItem = new(
        Title: "EventSub Status",
        Route: "/twitch/eventsub",
        Icon: "activity",
        RequiredPermission: TwitchUiPermissions.UiTwitchEventSubView,
        SortOrder: 10,
        TitleKey: "ui.twitch.nav.eventSub");

    /// <summary>
    /// Shared navigation item for Twitch OAuth and bot account connections.
    /// </summary>
    private static readonly UiNavItem _accountsNavItem = new(
        Title: "OAuth & Bot Account",
        Route: "/workspace/platforms",
        Icon: "plug",
        RequiredPermission: BuiltInPermissionKeys.UiPanelAccess,
        SortOrder: 20,
        TitleKey: "ui.twitch.nav.accounts");

    /// <summary>
    /// Shared navigation item for Twitch commands and tags.
    /// </summary>
    private static readonly UiNavItem _commandsNavItem = new(
        Title: "Twitch Commands & Tags",
        Route: "/commands",
        Icon: "terminal",
        RequiredPermission: BuiltInPermissionKeys.UiCommandsView,
        SortOrder: 30,
        TitleKey: "ui.twitch.nav.commandsAndTags");

    /// <summary>
    /// Cached navigation categories contributed when Twitch is the primary workspace platform.
    /// </summary>
    private static readonly IReadOnlyList<UiNavCategory> _primaryNavCategories =
    [
        new UiNavCategory(
            Id: "twitch-loyalty",
            Title: "Twitch Loyalty",
            Icon: "sparkles",
            SortOrder: 100,
            Items: [_channelPointsNavItem, _redemptionsNavItem, _predictionsNavItem, _pollsNavItem],
            DefaultExpanded: true,
            CategoryNameKey: "ui.twitch.categories.loyalty"),
        new UiNavCategory(
            Id: "twitch-connection",
            Title: "Twitch Connection",
            Icon: "twitch",
            SortOrder: 110,
            Items: [_eventSubNavItem, _accountsNavItem, _commandsNavItem],
            DefaultExpanded: true,
            CategoryNameKey: "ui.twitch.categories.connection"),
    ];

    /// <summary>
    /// Cached navigation categories contributed when Twitch is a simulcast peer platform.
    /// </summary>
    private static readonly IReadOnlyList<UiNavCategory> _simulcastNavCategories =
    [
        new UiNavCategory(
            Id: "twitch-loyalty",
            Title: "Twitch Loyalty",
            Icon: "sparkles",
            SortOrder: 100,
            Items: [_channelPointsNavItem, _redemptionsNavItem, _predictionsNavItem, _pollsNavItem],
            DefaultExpanded: false,
            CategoryNameKey: "ui.twitch.categories.loyalty"),
        new UiNavCategory(
            Id: "twitch-connection",
            Title: "Twitch Connection",
            Icon: "twitch",
            SortOrder: 110,
            Items: [_eventSubNavItem, _accountsNavItem, _commandsNavItem],
            DefaultExpanded: false,
            CategoryNameKey: "ui.twitch.categories.connection"),
    ];

    /// <summary>
    /// Cached navigation categories contributed when Twitch is attached as an add-on platform.
    /// </summary>
    private static readonly IReadOnlyList<UiNavCategory> _addonNavCategories =
    [
        new UiNavCategory(
            Id: "twitch-connection",
            Title: "Twitch Connection",
            Icon: "twitch",
            SortOrder: 110,
            Items: [_accountsNavItem],
            DefaultExpanded: false,
            CategoryNameKey: "ui.twitch.categories.connection"),
    ];

    /// <summary>
    /// Cached dashboard widget descriptors exposed for primary and simulcast Twitch platforms.
    /// </summary>
    private static readonly IReadOnlyList<UiDashboardWidgetDescriptor> _dashboardWidgets =
    [
        new UiDashboardWidgetDescriptor(
            WidgetId: "twitch-status",
            Title: "Twitch Status",
            ComponentType: typeof(TwitchStatusWidget),
            RequiredPermission: TwitchUiPermissions.UiTwitchEventSubView,
            SortOrder: 10,
            Description: "Displays Twitch connection status, active EventSub shards, and quick management links.",
            TitleKey: "ui.twitch.widgets.status"),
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
