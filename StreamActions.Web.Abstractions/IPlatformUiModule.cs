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

using Microsoft.AspNetCore.Routing;
using StreamActions.Abstractions.Platforms;
using System.Diagnostics.CodeAnalysis;
using System.Reflection;

namespace StreamActions.Web.Abstractions;

/// <summary>
/// Describes a navigation item contributed to the web UI by a platform or plugin module.
/// </summary>
/// <param name="Title">The display title of the navigation item.</param>
/// <param name="Route">The relative route path for the navigation item.</param>
/// <param name="Icon">An optional icon identifier.</param>
/// <param name="RequiredPermission">An optional permission key required to view this item.</param>
/// <param name="SortOrder">The relative sort order within its navigation category.</param>
/// <param name="BadgeText">Optional short badge label displayed next to the navigation item.</param>
/// <param name="TitleKey">Optional localization key within <see cref="IPlatformUiModule.LocalizationModule"/> for the navigation item title.</param>
public sealed record UiNavItem(
    string Title,
    string Route,
    string? Icon = null,
    string? RequiredPermission = null,
    int SortOrder = 0,
    string? BadgeText = null,
    string? TitleKey = null);

/// <summary>
/// Describes a grouped navigation category contributed to the web UI sidebar by a platform or plugin module.
/// </summary>
/// <param name="Id">The unique category identifier.</param>
/// <param name="Title">The display title of the navigation category.</param>
/// <param name="Icon">An optional icon identifier.</param>
/// <param name="SortOrder">The relative sort order among sidebar navigation categories.</param>
/// <param name="Items">The navigation items contained in this category.</param>
/// <param name="DefaultExpanded">Whether the navigation category starts expanded in the sidebar.</param>
/// <param name="CategoryNameKey">Optional localization key within <see cref="IPlatformUiModule.LocalizationModule"/> for the category display name.</param>
public sealed record UiNavCategory(
    string Id,
    string Title,
    string? Icon = null,
    int SortOrder = 0,
    IReadOnlyList<UiNavItem>? Items = null,
    bool DefaultExpanded = true,
    string? CategoryNameKey = null)
{
    /// <summary>
    /// Gets the navigation items contained in this category.
    /// </summary>
    public IReadOnlyList<UiNavItem> Items { get; init; } = Items ?? [];
}

/// <summary>
/// Describes a Blazor dashboard widget component contributed by a platform or plugin module.
/// </summary>
/// <param name="WidgetId">The unique widget identifier.</param>
/// <param name="Title">The human-readable widget title.</param>
/// <param name="ComponentType">The Blazor component <see cref="Type"/> rendered on the workspace dashboard.</param>
/// <param name="RequiredPermission">An optional permission key required to display this widget.</param>
/// <param name="SortOrder">The relative sort order on the dashboard.</param>
/// <param name="Description">Optional concise description of the widget.</param>
/// <param name="TitleKey">Optional localization key within <see cref="IPlatformUiModule.LocalizationModule"/> for the widget title.</param>
public sealed record UiDashboardWidgetDescriptor(
    string WidgetId,
    string Title,
    Type ComponentType,
    string? RequiredPermission = null,
    int SortOrder = 0,
    string? Description = null,
    string? TitleKey = null);

/// <summary>
/// Defines web UI navigation categories and dashboard widgets contributed by a platform or plugin integration.
/// </summary>
public interface IPlatformUiModule
{
    /// <summary>
    /// Gets the platform identifier associated with this UI module.
    /// </summary>
    string PlatformId { get; }

    /// <summary>
    /// Gets the human-readable display name for the platform UI section.
    /// </summary>
    string DisplayName { get; }

    /// <summary>
    /// Gets the optional localization catalog module name for this UI module.
    /// </summary>
    string? LocalizationModule => null;

    /// <summary>
    /// Gets the optional localization key within <see cref="LocalizationModule"/> for the module display name.
    /// </summary>
    string? DisplayNameKey => null;

    /// <summary>
    /// Gets the assembly containing Blazor routable components and static assets contributed by this module.
    /// </summary>
    Assembly ComponentAssembly => this.GetType().Assembly;

    /// <summary>
    /// Gets the navigation categories contributed by this platform module.
    /// </summary>
    IReadOnlyList<UiNavCategory> NavCategories { get; }

    /// <summary>
    /// Gets the dashboard widgets contributed by this platform module.
    /// </summary>
    [SuppressMessage("Naming", "CA1721:Property names should not match get methods", Justification = "DashboardWidgets provides default role-independent descriptors while GetDashboardWidgets(PlatformRole) supports role-aware filtering.")]
    IReadOnlyList<UiDashboardWidgetDescriptor> DashboardWidgets => [];

    /// <summary>
    /// Returns navigation categories tailored for the specified <paramref name="activeRole"/> within a workspace.
    /// </summary>
    /// <param name="activeRole">The active platform role in the workspace.</param>
    /// <returns>The navigation categories to display for <paramref name="activeRole"/>.</returns>
    IReadOnlyList<UiNavCategory> GetNavigationCategories(PlatformRole activeRole) => this.NavCategories;

    /// <summary>
    /// Returns dashboard widgets tailored for the specified <paramref name="activeRole"/> within a workspace.
    /// </summary>
    /// <param name="activeRole">The active platform role in the workspace.</param>
    /// <returns>The dashboard widgets to display for <paramref name="activeRole"/>.</returns>
    IReadOnlyList<UiDashboardWidgetDescriptor> GetDashboardWidgets(PlatformRole activeRole) => this.DashboardWidgets;

    /// <summary>
    /// Maps custom HTTP or SignalR endpoints contributed by this UI module into the ASP.NET Core routing pipeline.
    /// </summary>
    /// <param name="endpoints">The ASP.NET Core endpoint route builder.</param>
    void MapEndpoints(IEndpointRouteBuilder endpoints)
    {
    }
}
