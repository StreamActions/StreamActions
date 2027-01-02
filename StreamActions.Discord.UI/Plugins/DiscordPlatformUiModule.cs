/*
 * This file is part of StreamActions.
 * Copyright © 2019-2027 StreamActions Team (streamactions.github.io)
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
using StreamActions.Discord.UI.Components.Widgets;
using StreamActions.Web.Abstractions;
using System.Diagnostics.CodeAnalysis;

namespace StreamActions.Discord.UI.Plugins;

/// <summary>
/// First-party <see cref="IPlatformUiModule"/> declaring role-aware Discord navigation categories and dashboard widgets.
/// </summary>
public sealed class DiscordPlatformUiModule : IPlatformUiModule
{
    #region Navigation Items

    /// <summary>
    /// Navigation item for Discord guild onboarding, role mapping, and role panels.
    /// </summary>
    private static readonly UiNavItem _serverNavItem = new(
        Title: "Server & Roles",
        Route: "/discord/server",
        Icon: "server",
        RequiredPermission: DiscordUiPermissions.UiDiscordView,
        SortOrder: 10,
        TitleKey: "ui.discord.nav.server");

    /// <summary>
    /// Navigation item for Discord slash commands and interactive component panels.
    /// </summary>
    private static readonly UiNavItem _commandsNavItem = new(
        Title: "Slash Commands",
        Route: "/discord/commands",
        Icon: "terminal",
        RequiredPermission: DiscordUiPermissions.UiDiscordView,
        SortOrder: 20,
        TitleKey: "ui.discord.nav.commands");

    /// <summary>
    /// Navigation item for Discord moderation, AutoMod ingestion, welcome/leave, sticky messages, and audit log.
    /// </summary>
    private static readonly UiNavItem _moderationNavItem = new(
        Title: "Moderation & Audit Log",
        Route: "/discord/moderation",
        Icon: "shield",
        RequiredPermission: DiscordUiPermissions.UiDiscordView,
        SortOrder: 30,
        TitleKey: "ui.discord.nav.moderation");

    /// <summary>
    /// Navigation item for Discord streaming add-on synchronization (role sync, live announcements, content feeds, chat relay).
    /// </summary>
    private static readonly UiNavItem _addonNavItem = new(
        Title: "Stream Addon Sync",
        Route: "/discord/addon",
        Icon: "link",
        RequiredPermission: DiscordUiPermissions.UiDiscordView,
        SortOrder: 10,
        TitleKey: "ui.discord.nav.addon");

    /// <summary>
    /// Shared navigation item for workspace platform and bot connections.
    /// </summary>
    private static readonly UiNavItem _accountsNavItem = new(
        Title: "Bot & Guild Connection",
        Route: "/workspace/platforms",
        Icon: "plug",
        RequiredPermission: BuiltInPermissionKeys.UiPanelAccess,
        SortOrder: 40,
        TitleKey: "ui.discord.nav.accounts");

    #endregion Navigation Items

    #region Navigation Categories

    /// <summary>
    /// Expanded navigation categories contributed when Discord is the primary standalone community bot workspace.
    /// </summary>
    private static readonly IReadOnlyList<UiNavCategory> _primaryNavCategories =
    [
        new UiNavCategory(
            Id: "discord-community",
            Title: "Discord Community",
            Icon: "discord",
            SortOrder: 100,
            Items: [_serverNavItem, _commandsNavItem, _moderationNavItem, _accountsNavItem],
            DefaultExpanded: true,
            CategoryNameKey: "ui.discord.categories.community"),
    ];

    /// <summary>
    /// Collapsed-by-default navigation categories contributed when Discord is attached as an add-on or simulcast peer.
    /// </summary>
    private static readonly IReadOnlyList<UiNavCategory> _addonNavCategories =
    [
        new UiNavCategory(
            Id: "discord-addon",
            Title: "Discord Integration",
            Icon: "discord",
            SortOrder: 120,
            Items: [_addonNavItem, _serverNavItem, _accountsNavItem],
            DefaultExpanded: false,
            CategoryNameKey: "ui.discord.categories.addon"),
    ];

    #endregion Navigation Categories

    #region Dashboard Widgets

    /// <summary>
    /// Dashboard widget shown when Discord is the primary standalone community bot workspace.
    /// </summary>
    private static readonly IReadOnlyList<UiDashboardWidgetDescriptor> _primaryWidgets =
    [
        new UiDashboardWidgetDescriptor(
            WidgetId: "discord-status",
            Title: "Discord Community Bot",
            ComponentType: typeof(DiscordStatusWidget),
            RequiredPermission: DiscordUiPermissions.UiDiscordView,
            SortOrder: 15,
            Description: "Displays bound Discord guild status, shard connectivity, message cache usage, and quick navigation.",
            TitleKey: "ui.discord.widgets.status"),
    ];

    /// <summary>
    /// Dashboard widget shown when Discord is attached as a streaming add-on.
    /// </summary>
    private static readonly IReadOnlyList<UiDashboardWidgetDescriptor> _addonWidgets =
    [
        new UiDashboardWidgetDescriptor(
            WidgetId: "discord-addon-status",
            Title: "Discord Addon Sync",
            ComponentType: typeof(DiscordAddonStatusWidget),
            RequiredPermission: DiscordUiPermissions.UiDiscordView,
            SortOrder: 25,
            Description: "Displays Discord add-on status across role sync, live stream announcements, content feeds, and chat relay.",
            TitleKey: "ui.discord.widgets.addonStatus"),
    ];

    #endregion Dashboard Widgets

    #region Public Properties

    /// <inheritdoc/>
    public string PlatformId => "discord";

    /// <inheritdoc/>
    public string DisplayName => "Discord";

    /// <inheritdoc/>
    public string? LocalizationModule => "discord";

    /// <inheritdoc/>
    public string? DisplayNameKey => "ui.discord.displayName";

    /// <inheritdoc/>
    public IReadOnlyList<UiNavCategory> NavCategories => _primaryNavCategories;

    /// <inheritdoc/>
    [SuppressMessage("Naming", "CA1721:Property names should not match get methods", Justification = "DashboardWidgets provides default role-independent descriptors while GetDashboardWidgets(PlatformRole) supports role-aware filtering.")]
    public IReadOnlyList<UiDashboardWidgetDescriptor> DashboardWidgets => _primaryWidgets;

    #endregion Public Properties

    #region Public Methods

    /// <inheritdoc/>
    public IReadOnlyList<UiNavCategory> GetNavigationCategories(PlatformRole activeRole) => activeRole switch
    {
        PlatformRole.Primary => _primaryNavCategories,
        PlatformRole.Addon or PlatformRole.SimulcastPeer => _addonNavCategories,
        _ => _primaryNavCategories,
    };

    /// <inheritdoc/>
    public IReadOnlyList<UiDashboardWidgetDescriptor> GetDashboardWidgets(PlatformRole activeRole) => activeRole switch
    {
        PlatformRole.Primary => _primaryWidgets,
        PlatformRole.Addon or PlatformRole.SimulcastPeer => _addonWidgets,
        _ => _addonWidgets,
    };

    #endregion Public Methods
}
