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

using AngleSharp.Dom;
using Bunit;
using FluentAssertions;
using StreamActions.Core.Polls;
using StreamActions.Web.Components.Shared;
using StreamActions.Web.Navigation;
using System.Globalization;
using Xunit;

namespace StreamActions.Web.Tests;

/// <summary>
/// bUnit and unit tests for <see cref="PollChart"/>, <see cref="ShellNavigationCatalog"/>,
/// and responsive management CSS classes in <c>components.css</c>.
/// </summary>
public sealed class PollChartAndNavigationCatalogTests
{
    #region PollChart

    /// <summary>
    /// Verifies that <see cref="PollChart"/> renders a responsive horizontal bar chart
    /// with accessible labels, vote counts, percentages, and zero inline <c>style=</c> attributes.
    /// </summary>
    [Fact]
    [Trait("Member", "PollChart")]
    public void PollChart_BarChart_RendersBarsMetricsAndZeroInlineStyles()
    {
        using BunitContext context = new();

        IRenderedComponent<PollChart> chart = context.Render<PollChart>(parameters => parameters
            .Add(p => p.Title, "Favorite Mode")
            .Add(p => p.DisplayType, PollDisplayType.BarChart)
            .Add(p => p.Options,
            [
                new("Co-op", 3),
                new("Versus", 1, "--sa-accent"),
            ]));

        _ = chart.Markup.Should().NotContain("style=");
        _ = chart.Find("[data-poll-chart-title='true']").TextContent.Should().Be("Favorite Mode");
        _ = chart.Find("[data-poll-chart-type='bar']").Should().NotBeNull();

        IReadOnlyList<IElement> items = chart.FindAll("[data-poll-chart-item]");
        _ = items.Should().HaveCount(2);
        _ = items[0].TextContent.Should().Contain("Co-op").And.Contain("3 (75%)");
        _ = items[1].TextContent.Should().Contain("Versus").And.Contain("1 (25%)");

        IReadOnlyList<IElement> barSvgs = chart.FindAll("svg.sa-poll-chart-bar-svg");
        _ = barSvgs.Should().HaveCount(2);
        _ = barSvgs[0].GetAttribute("role").Should().Be("img");
        _ = barSvgs[0].GetAttribute("aria-label").Should().Contain("Co-op");
    }

    /// <summary>
    /// Verifies that <see cref="PollChart"/> in <see cref="PollDisplayType.PieChart"/> mode
    /// handles zero votes, a single 100% option, and multi-option slices cleanly.
    /// </summary>
    [Fact]
    [Trait("Member", "PollChart")]
    public void PollChart_PieChart_HandlesZeroSingleAndMultiOptionSlices()
    {
        using BunitContext context = new();

        // 1. Zero votes.
        IRenderedComponent<PollChart> zeroVotes = context.Render<PollChart>(parameters => parameters
            .Add(p => p.DisplayType, PollDisplayType.PieChart)
            .Add(p => p.Options, [new("A", 0), new("B", 0)]));

        _ = zeroVotes.Find("[data-poll-chart-empty-circle='true']").Should().NotBeNull();
        _ = zeroVotes.FindAll("[data-poll-chart-legend-item]").Should().HaveCount(2);
        _ = zeroVotes.Markup.Should().NotContain("style=");

        // 2. Single 100% option uses <circle> rather than degenerate 360-degree arc path.
        IRenderedComponent<PollChart> singleOption = context.Render<PollChart>(parameters => parameters
            .Add(p => p.DisplayType, PollDisplayType.PieChart)
            .Add(p => p.Options, [new("Only", 5), new("None", 0)]));

        IElement singleCircle = singleOption.Find("circle[data-poll-chart-slice='0']");
        _ = singleCircle.Should().NotBeNull();
        _ = singleOption.FindAll("path.sa-poll-chart-slice-path").Should().BeEmpty();

        // 3. Multi-option renders <path> wedges and accessible legend.
        IRenderedComponent<PollChart> multi = context.Render<PollChart>(parameters => parameters
            .Add(p => p.Title, "Next Game")
            .Add(p => p.DisplayType, PollDisplayType.PieChart)
            .Add(p => p.Options, [new("RPG", 2), new("Platformer", 3), new("Puzzle", 5)]));

        _ = multi.Find("svg.sa-poll-chart-svg").GetAttribute("role").Should().Be("img");
        _ = multi.FindAll("path.sa-poll-chart-slice-path").Should().HaveCount(3);
        _ = multi.FindAll("[data-poll-chart-legend-item]").Should().HaveCount(3);
        _ = multi.Markup.Should().NotContain("style=");
    }

    /// <summary>
    /// Verifies that <see cref="PollChart"/> in <see cref="PollDisplayType.DonutChart"/> mode
    /// renders the center total when vote counts are visible and handles single vs multi-option slices.
    /// </summary>
    [Fact]
    [Trait("Member", "PollChart")]
    public void PollChart_DonutChart_RendersCenterTotalAndSlicesCleanly()
    {
        using BunitContext context = new();

        IRenderedComponent<PollChart> singleDonut = context.Render<PollChart>(parameters => parameters
            .Add(p => p.DisplayType, PollDisplayType.DonutChart)
            .Add(p => p.Options, [new("Solo", 1)]));

        _ = singleDonut.Find("circle[data-poll-chart-slice='0']").Should().NotBeNull();
        _ = singleDonut.Find("[data-poll-chart-total='true']").TextContent.Should().Be("1");

        IRenderedComponent<PollChart> multiDonut = context.Render<PollChart>(parameters => parameters
            .Add(p => p.DisplayType, PollDisplayType.DonutChart)
            .Add(p => p.Options, [new("Yes", 4), new("No", 6)]));

        _ = multiDonut.FindAll("path.sa-poll-chart-slice-path").Should().HaveCount(2);
        _ = multiDonut.Find("[data-poll-chart-total='true']").TextContent.Should().Be("10");
        _ = multiDonut.Markup.Should().NotContain("style=");
    }

    /// <summary>
    /// Verifies that <see cref="PollChart"/> hides results behind <see cref="PollChart.HiddenResultsMessage"/>
    /// when <see cref="PollChart.HideResults"/> is <see langword="true"/>, and formats SVG coordinates
    /// with <see cref="CultureInfo.InvariantCulture"/> even under comma-decimal locales.
    /// </summary>
    [Fact]
    [Trait("Member", "PollChart")]
    public void PollChart_HideResultsAndInvariantSvgFormatting_BehavesCorrectly()
    {
        using BunitContext context = new();

        IRenderedComponent<PollChart> hidden = context.Render<PollChart>(parameters => parameters
            .Add(p => p.Title, "Secret Poll")
            .Add(p => p.DisplayType, PollDisplayType.PieChart)
            .Add(p => p.HideResults, true)
            .Add(p => p.HiddenResultsMessage, "Results visible after voting.")
            .Add(p => p.Options, [new("Option A", 10), new("Option B", 20)]));

        _ = hidden.Find("[data-poll-chart-hidden='true']").TextContent.Trim().Should().Be("Results visible after voting.");
        _ = hidden.FindAll("svg").Should().BeEmpty();

        CultureInfo previousCulture = CultureInfo.CurrentCulture;
        CultureInfo previousUiCulture = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo commaCulture = CultureInfo.GetCultureInfo("de-DE");
            CultureInfo.CurrentCulture = commaCulture;
            CultureInfo.CurrentUICulture = commaCulture;

            IRenderedComponent<PollChart> pie = context.Render<PollChart>(parameters => parameters
                .Add(p => p.DisplayType, PollDisplayType.PieChart)
                .Add(p => p.ShowVoteCount, false)
                .Add(p => p.ShowVotePercent, true)
                .Add(p => p.Options, [new("Alpha", 1), new("Beta", 2)]));

            IReadOnlyList<IElement> slices = pie.FindAll("path.sa-poll-chart-slice-path");
            _ = slices.Should().HaveCount(2);
            _ = slices[0].GetAttribute("d").Should().NotContain(",");
            _ = pie.FindAll("[data-poll-chart-metrics='true']")[0].TextContent.Trim().Should().Be("33.3%");
        }
        finally
        {
            CultureInfo.CurrentCulture = previousCulture;
            CultureInfo.CurrentUICulture = previousUiCulture;
        }
    }

    #endregion

    #region ShellNavigationCatalog

    /// <summary>
    /// Verifies that <see cref="ShellNavigationCatalog"/> exposes the Automation category
    /// and updated Engagement routes with their required permissions and localization keys.
    /// </summary>
    [Fact]
    [Trait("Member", "ShellNavigationCatalog")]
    public void ShellNavigationCatalog_IncludesAutomationAndUpdatedEngagementRoutes()
    {
        UiNavCategory automation = ShellNavigationCatalog.CoreCategories.Should()
            .ContainSingle(static c => c.Id == "automation")
            .Subject;

        _ = automation.SortOrder.Should().Be(15);
        _ = automation.DefaultExpanded.Should().BeTrue();
        _ = automation.CategoryNameKey.Should().Be("ui.nav.automation");
        _ = automation.Items.Select(static i => (i.Route, i.RequiredPermission, i.TitleKey)).Should().Equal(
        [
            ("/commands", BuiltInPermissionKeys.UiCommandsView, "ui.nav.commands"),
            ("/action-blocks", BuiltInPermissionKeys.UiActionBlocksView, "ui.nav.actionBlocks"),
            ("/scripts", BuiltInPermissionKeys.UiScriptsView, "ui.nav.scripts"),
            ("/task-manager", BuiltInPermissionKeys.UiTaskManagerView, "ui.nav.taskManager"),
            ("/timers", BuiltInPermissionKeys.UiTimersView, "ui.nav.timers"),
            ("/countdown-timers", BuiltInPermissionKeys.UiCountdownTimersView, "ui.nav.countdownTimers"),
        ]);

        UiNavCategory engagement = ShellNavigationCatalog.CoreCategories.Should()
            .ContainSingle(static c => c.Id == "engagement")
            .Subject;

        _ = engagement.Items.Select(static i => i.Route).Should().ContainInOrder(
            "/moderation",
            "/queues",
            "/polls",
            "/giveaways",
            "/betting",
            "/songs",
            "/ytplayer",
            "/loyalty",
            "/quotes");
        _ = engagement.Items.Single(static i => i.Route == "/loyalty").RequiredPermission
            .Should().Be(BuiltInPermissionKeys.UiLoyaltyView);
        _ = engagement.Items.Single(static i => i.Route == "/quotes").RequiredPermission
            .Should().Be(BuiltInPermissionKeys.UiQuotesView);
    }

    #endregion
}
