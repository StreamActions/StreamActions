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

namespace StreamActions.Web.Navigation;

/// <summary>
/// Provides the canonical built-in web panel navigation categories shared by the sidebar menu and navigation search.
/// </summary>
internal static class ShellNavigationCatalog
{
    /// <summary>
    /// Gets the built-in workspace and account navigation categories.
    /// </summary>
    public static IReadOnlyList<UiNavCategory> CoreCategories { get; } = [
        new UiNavCategory(
            Id: "dashboard",
            Title: "Dashboard",
            Icon: "home",
            SortOrder: 10,
            Items:
            [
                new UiNavItem("Home", "/", Icon: "home", SortOrder: 10, TitleKey: "ui.nav.dashboard"),
                new UiNavItem("Search", "/search", Icon: "search", RequiredPermission: BuiltInPermissionKeys.UiPanelAccess, SortOrder: 20, TitleKey: "ui.search.title"),
            ],
            DefaultExpanded: true,
            CategoryNameKey: "ui.nav.dashboard"),
        new UiNavCategory(
            Id: "automation",
            Title: "Automation",
            Icon: "zap",
            SortOrder: 15,
            Items:
            [
                new UiNavItem("Commands", "/commands", Icon: "terminal", RequiredPermission: BuiltInPermissionKeys.UiCommandsView, SortOrder: 10, TitleKey: "ui.nav.commands"),
                new UiNavItem("Action Blocks", "/action-blocks", Icon: "workflow", RequiredPermission: BuiltInPermissionKeys.UiActionBlocksView, SortOrder: 20, TitleKey: "ui.nav.actionBlocks"),
                new UiNavItem("Scripts", "/scripts", Icon: "code", RequiredPermission: BuiltInPermissionKeys.UiScriptsView, SortOrder: 30, TitleKey: "ui.nav.scripts"),
                new UiNavItem("Task Manager", "/task-manager", Icon: "activity", RequiredPermission: BuiltInPermissionKeys.UiTaskManagerView, SortOrder: 40, TitleKey: "ui.nav.taskManager"),
                new UiNavItem("Timers", "/timers", Icon: "clock", RequiredPermission: BuiltInPermissionKeys.UiTimersView, SortOrder: 50, TitleKey: "ui.nav.timers"),
                new UiNavItem("Countdown Timers", "/countdown-timers", Icon: "hourglass", RequiredPermission: BuiltInPermissionKeys.UiCountdownTimersView, SortOrder: 60, TitleKey: "ui.nav.countdownTimers"),
            ],
            DefaultExpanded: true,
            CategoryNameKey: "ui.nav.automation"),
        new UiNavCategory(
            Id: "engagement",
            Title: "Engagement",
            Icon: "sparkles",
            SortOrder: 20,
            Items:
            [
                new UiNavItem("Moderation", "/moderation", Icon: "shield", RequiredPermission: BuiltInPermissionKeys.UiModerationManage, SortOrder: 10, TitleKey: "ui.nav.moderation"),
                new UiNavItem("Queues", "/queues", Icon: "list", SortOrder: 20, TitleKey: "ui.nav.queues"),
                new UiNavItem("Polls", "/polls", Icon: "bar-chart", SortOrder: 30, TitleKey: "ui.nav.polls"),
                new UiNavItem("Giveaways", "/giveaways", Icon: "gift", SortOrder: 40, TitleKey: "ui.nav.raffles"),
                new UiNavItem("Betting", "/betting", Icon: "coins", SortOrder: 50, TitleKey: "ui.nav.betting"),
                new UiNavItem("Songs", "/songs", Icon: "music", SortOrder: 60, TitleKey: "ui.nav.songRequests"),
                new UiNavItem("YT Player", "/ytplayer", Icon: "play", SortOrder: 70),
                new UiNavItem("Loyalty", "/loyalty", Icon: "award", RequiredPermission: BuiltInPermissionKeys.UiLoyaltyView, SortOrder: 80, TitleKey: "ui.nav.loyalty"),
                new UiNavItem("Quotes", "/quotes", Icon: "quote", RequiredPermission: BuiltInPermissionKeys.UiQuotesView, SortOrder: 90, TitleKey: "ui.nav.quotes"),
            ],
            DefaultExpanded: true,
            CategoryNameKey: "ui.nav.engagement"),
        new UiNavCategory(
            Id: "overlays",
            Title: "Overlays & Alerts",
            Icon: "layers",
            SortOrder: 25,
            Items:
            [
                new UiNavItem("Overlays", "/overlays", Icon: "layers", RequiredPermission: BuiltInPermissionKeys.UiOverlaysView, SortOrder: 10, TitleKey: "ui.nav.overlays"),
                new UiNavItem("Media Library", "/overlays/media", Icon: "image", RequiredPermission: BuiltInPermissionKeys.UiOverlaysMediaManage, SortOrder: 20, TitleKey: "ui.nav.mediaLibrary"),
            ],
            DefaultExpanded: true,
            CategoryNameKey: "ui.nav.overlays"),
        new UiNavCategory(
            Id: "workspace",
            Title: "Workspace",
            Icon: "sliders",
            SortOrder: 30,
            Items:
            [
                new UiNavItem("Platforms", "/workspace/platforms", Icon: "plug", RequiredPermission: BuiltInPermissionKeys.UiPanelAccess, SortOrder: 10, TitleKey: "ui.nav.platforms"),
                new UiNavItem("Permissions", "/permissions", Icon: "lock", RequiredPermission: BuiltInPermissionKeys.UiPermissionsManage, SortOrder: 20, TitleKey: "ui.nav.permissions"),
                new UiNavItem("Workspace Settings", "/workspace/settings", Icon: "sliders", RequiredPermission: BuiltInPermissionKeys.UiSettingsManage, SortOrder: 30, TitleKey: "ui.nav.workspaceSettings"),
                new UiNavItem("Localization", "/localization", Icon: "globe", RequiredPermission: BuiltInPermissionKeys.UiLocalizationView, SortOrder: 40, TitleKey: "ui.nav.localization"),
                new UiNavItem("DataStore & Files", "/datastore", Icon: "database", RequiredPermission: BuiltInPermissionKeys.UiDatastoreView, SortOrder: 50, TitleKey: "ui.nav.datastore"),
                new UiNavItem("Audit Log", "/audit-log", Icon: "file-text", RequiredPermission: BuiltInPermissionKeys.UiAuditLogView, SortOrder: 60, TitleKey: "ui.nav.auditLog"),
                new UiNavItem("Backup & Export", "/workspace/backup", Icon: "archive", RequiredPermission: BuiltInPermissionKeys.UiWorkspaceBackup, SortOrder: 70, TitleKey: "ui.nav.workspaceBackup"),
                new UiNavItem("Bot Migration", "/workspace/migration", Icon: "upload", RequiredPermission: BuiltInPermissionKeys.UiWorkspaceMigration, SortOrder: 75, TitleKey: "ui.nav.workspaceMigration"),
                new UiNavItem("Verifier Tokens", "/tokens", Icon: "key", RequiredPermission: BuiltInPermissionKeys.UiTokensManage, SortOrder: 80, TitleKey: "ui.nav.verifierTokens"),
                new UiNavItem("Plugins", "/admin/plugins", Icon: "package", RequiredPermission: BuiltInPermissionKeys.FeaturePlugins, SortOrder: 90, TitleKey: "ui.nav.plugins"),
            ],
            DefaultExpanded: true,
            CategoryNameKey: "ui.nav.workspace"),
        new UiNavCategory(
            Id: "account",
            Title: "Account",
            Icon: "user",
            SortOrder: 40,
            Items:
            [
                new UiNavItem("Security & MFA", "/account/mfa", Icon: "key", SortOrder: 10, TitleKey: "ui.shell.accountSettings"),
                new UiNavItem("About", "/about", Icon: "info", SortOrder: 90, TitleKey: "ui.nav.about"),
            ],
            DefaultExpanded: false,
            CategoryNameKey: "ui.shell.accountSettings"),
    ];

    /// <summary>
    /// Gets the built-in instance administration navigation category.
    /// </summary>
    public static UiNavCategory InstanceAdminCategory { get; } = new(
        Id: "instance-admin",
        Title: "Instance Admin",
        Icon: "settings",
        SortOrder: 900,
        Items:
        [
            new UiNavItem("Global Permissions", "/admin/global-permissions", Icon: "shield-check", SortOrder: 10, TitleKey: "ui.nav.globalPermissions"),
            new UiNavItem("Auth Settings", "/admin/auth", Icon: "key", SortOrder: 20, TitleKey: "ui.nav.authSettings"),
            new UiNavItem("Instance Settings", "/admin/settings", Icon: "sliders", SortOrder: 30, TitleKey: "ui.nav.instanceSettings"),
            new UiNavItem("Plugins", "/admin/plugins", Icon: "package", SortOrder: 40, TitleKey: "ui.nav.plugins"),
        ],
        DefaultExpanded: false,
        CategoryNameKey: "ui.nav.instanceAdmin");
}
