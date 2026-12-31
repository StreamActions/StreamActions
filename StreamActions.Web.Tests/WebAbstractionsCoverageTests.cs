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

using FluentAssertions;
using Microsoft.AspNetCore.Builder;
using Xunit;

namespace StreamActions.Web.Tests;

/// <summary>
/// Unit tests covering default interface methods and descriptor records in <c>StreamActions.Web.Abstractions</c>.
/// </summary>
public sealed class WebAbstractionsCoverageTests
{
    #region GetDashboardWidgets

    [Fact]
    [Trait("Member", "GetDashboardWidgets")]
    public void IPlatformUiModule_DefaultMembers_ReturnExpectedDefaults()
    {
        IPlatformUiModule module = new MinimalPlatformUiModule();

        _ = module.LocalizationModule.Should().BeNull();
        _ = module.DisplayNameKey.Should().BeNull();
        _ = module.ComponentAssembly.Should().BeSameAs(typeof(MinimalPlatformUiModule).Assembly);
        _ = module.DashboardWidgets.Should().BeEmpty();
        _ = module.GetDashboardWidgets(PlatformRole.Primary).Should().BeEmpty();
        _ = module.GetNavigationCategories(PlatformRole.Primary).Should().BeSameAs(module.NavCategories);

        WebApplicationBuilder builder = WebApplication.CreateBuilder();
        using WebApplication app = builder.Build();
        Action mapAct = () => module.MapEndpoints(app);
        _ = mapAct.Should().NotThrow();
    }

    #endregion

    #region UiDescriptorRecords

    [Fact]
    [Trait("Member", "Items")]
    public void UiDescriptorRecords_WhenOptionalFieldsOmitted_ApplyDefaults()
    {
        UiNavItem item = new("Status", "/status");
        _ = item.Icon.Should().BeNull();
        _ = item.RequiredPermission.Should().BeNull();
        _ = item.SortOrder.Should().Be(0);
        _ = item.BadgeText.Should().BeNull();
        _ = item.TitleKey.Should().BeNull();

        UiNavCategory nullItemsCategory = new("cat-1", "Category");
        _ = nullItemsCategory.Items.Should().BeEmpty();
        _ = nullItemsCategory.DefaultExpanded.Should().BeTrue();
        _ = nullItemsCategory.CategoryNameKey.Should().BeNull();

        UiNavCategory populatedCategory = new("cat-2", "Populated", Items: [item], DefaultExpanded: false);
        _ = populatedCategory.Items.Should().ContainSingle().Which.Should().Be(item);
        _ = populatedCategory.DefaultExpanded.Should().BeFalse();

        UiDashboardWidgetDescriptor widget = new("w-1", "Widget", typeof(object));
        _ = widget.RequiredPermission.Should().BeNull();
        _ = widget.SortOrder.Should().Be(0);
        _ = widget.Description.Should().BeNull();
        _ = widget.TitleKey.Should().BeNull();
    }

    #endregion

    /// <summary>
    /// Minimal <see cref="IPlatformUiModule"/> relying on all default interface members.
    /// </summary>
    private sealed class MinimalPlatformUiModule : IPlatformUiModule
    {
        /// <inheritdoc/>
        public string PlatformId => "minimal";

        /// <inheritdoc/>
        public string DisplayName => "Minimal";

        /// <inheritdoc/>
        public IReadOnlyList<UiNavCategory> NavCategories { get; } = [];
    }
}
