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

using StreamActions.Abstractions.Platforms;
using StreamActions.Integrations.UI.Components.Widgets;
using StreamActions.Web.Abstractions;
using System.Diagnostics.CodeAnalysis;

namespace StreamActions.Integrations.UI.Plugins;

/// <summary>
/// First-party <see cref="IPlatformUiModule"/> declaring grouped navigation categories for
/// Tips &amp; Commerce, Charity, and Social Media, along with the integrations diagnostics dashboard widget.
/// </summary>
public sealed class IntegrationsPlatformUiModule : IPlatformUiModule
{
    /// <summary>
    /// Navigation item for tipping, membership, merch, and wishlist integrations.
    /// </summary>
    private static readonly UiNavItem _tipsNavItem = new(
        Title: "Tips & Commerce",
        Route: "/integrations/tips",
        Icon: "heart",
        RequiredPermission: IntegrationsUiPermissions.UiIntegrationsView,
        SortOrder: 10,
        TitleKey: "ui.integrations.nav.tips");

    /// <summary>
    /// Navigation item for charity fundraising campaign integrations.
    /// </summary>
    private static readonly UiNavItem _charityNavItem = new(
        Title: "Charity Campaigns",
        Route: "/integrations/charity",
        Icon: "gift",
        RequiredPermission: IntegrationsUiPermissions.UiIntegrationsView,
        SortOrder: 10,
        TitleKey: "ui.integrations.nav.charity");

    /// <summary>
    /// Navigation item for social media polling, announcements, and relay integrations.
    /// </summary>
    private static readonly UiNavItem _socialNavItem = new(
        Title: "Social Media",
        Route: "/integrations/social",
        Icon: "share-2",
        RequiredPermission: IntegrationsUiPermissions.UiIntegrationsView,
        SortOrder: 10,
        TitleKey: "ui.integrations.nav.social");

    /// <summary>
    /// Cached grouped navigation categories exposed for external integrations.
    /// </summary>
    private static readonly IReadOnlyList<UiNavCategory> _navCategories =
    [
        new UiNavCategory(
            Id: "integrations-tips",
            Title: "Tips & Commerce",
            Icon: "heart",
            SortOrder: 210,
            Items: [_tipsNavItem],
            DefaultExpanded: true,
            CategoryNameKey: "ui.integrations.categories.tips"),
        new UiNavCategory(
            Id: "integrations-charity",
            Title: "Charity",
            Icon: "gift",
            SortOrder: 220,
            Items: [_charityNavItem],
            DefaultExpanded: true,
            CategoryNameKey: "ui.integrations.categories.charity"),
        new UiNavCategory(
            Id: "integrations-social",
            Title: "Social Media",
            Icon: "share-2",
            SortOrder: 230,
            Items: [_socialNavItem],
            DefaultExpanded: true,
            CategoryNameKey: "ui.integrations.categories.social"),
    ];

    /// <summary>
    /// Cached dashboard widget descriptors contributed by the integrations UI module.
    /// </summary>
    private static readonly IReadOnlyList<UiDashboardWidgetDescriptor> _dashboardWidgets =
    [
        new UiDashboardWidgetDescriptor(
            WidgetId: "integrations-diagnostics",
            Title: "Integrations Diagnostics",
            ComponentType: typeof(IntegrationsDiagnosticsWidget),
            RequiredPermission: IntegrationsUiPermissions.UiIntegrationsView,
            SortOrder: 40,
            Description: "Displays queued webhook count, latest tip, latest charity donation, and quick links for external integrations.",
            TitleKey: "ui.integrations.widgets.diagnostics"),
    ];

    /// <inheritdoc/>
    public string PlatformId => "integrations";

    /// <inheritdoc/>
    public string DisplayName => "Integrations";

    /// <inheritdoc/>
    public string? LocalizationModule => "integrations";

    /// <inheritdoc/>
    public string? DisplayNameKey => "ui.integrations.displayName";

    /// <inheritdoc/>
    public IReadOnlyList<UiNavCategory> NavCategories => _navCategories;

    /// <inheritdoc/>
    [SuppressMessage("Naming", "CA1721:Property names should not match get methods", Justification = "DashboardWidgets provides default role-independent descriptors while GetDashboardWidgets(PlatformRole) supports role-aware filtering.")]
    public IReadOnlyList<UiDashboardWidgetDescriptor> DashboardWidgets => _dashboardWidgets;

    /// <inheritdoc/>
    public IReadOnlyList<UiNavCategory> GetNavigationCategories(PlatformRole activeRole) => _navCategories;

    /// <inheritdoc/>
    public IReadOnlyList<UiDashboardWidgetDescriptor> GetDashboardWidgets(PlatformRole activeRole) => _dashboardWidgets;
}
