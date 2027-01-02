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

using Bunit;
using FluentAssertions;
using StreamActions.Discord.UI.Components.Pages;
using StreamActions.Discord.UI.Components.Widgets;
using StreamActions.Discord.UI.Tests.TestDoubles;
using System.Globalization;
using Xunit;

namespace StreamActions.Discord.UI.Tests.Components;

/// <summary>
/// bUnit component rendering and interaction tests across all Discord Blazor pages and dashboard widgets
/// under <c>de-DE</c> culture, verifying localization, permission states, and zero inline <c>style=</c> attributes.
/// </summary>
public sealed class DiscordRazorPagesBunitTests
{
    #region Helper Scope

    private static CultureInfo SwitchUiCulture(string cultureName)
    {
        CultureInfo previous = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(cultureName);
        return previous;
    }

    #endregion Helper Scope

    #region Widgets

    [Fact]
    [Trait("Member", nameof(DiscordStatusWidget))]
    public void DashboardWidgetsRenderConnectedAndZeroInlineStyles()
    {
        CultureInfo prev = SwitchUiCulture("de-DE");
        try
        {
            using DiscordBunitHarness harness = new();

            IRenderedComponent<DiscordStatusWidget> statusWidget = harness.Render<DiscordStatusWidget>();
            _ = statusWidget.Find("[data-discord-status-widget]").TextContent.Should().Contain("StreamActions Guild");
            _ = statusWidget.Find("[data-discord-widget-connected='true']").Should().NotBeNull();
            _ = statusWidget.FindAll("[style]").Should().BeEmpty();

            IRenderedComponent<DiscordAddonStatusWidget> addonWidget = harness.Render<DiscordAddonStatusWidget>();
            _ = addonWidget.Find("[data-discord-addon-widget]").Should().NotBeNull();
            _ = addonWidget.FindAll("[style]").Should().BeEmpty();
        }
        finally
        {
            CultureInfo.CurrentUICulture = prev;
        }
    }

    #endregion Widgets

    #region Pages

    [Fact]
    [Trait("Member", nameof(DiscordServer))]
    public void DiscordServerPageRendersUnauthorizedNoWorkspaceAndHandlesBindMappingAndPublish()
    {
        CultureInfo prev = SwitchUiCulture("de-DE");
        try
        {
            using DiscordBunitHarness noWsHarness = new();
            noWsHarness.WorkspaceContext.ActiveWorkspaceId = null;
            IRenderedComponent<DiscordServer> noWs = noWsHarness.Render<DiscordServer>();
            _ = noWs.Find("[data-discord-server-no-workspace]").Should().NotBeNull();
            _ = noWs.FindAll("[style]").Should().BeEmpty();

            using DiscordBunitHarness deniedHarness = new();
            deniedHarness.WorkspaceContext.DefaultAllow = false;
            IRenderedComponent<DiscordServer> denied = deniedHarness.Render<DiscordServer>();
            _ = denied.Find("[data-discord-server-unauthorized]").Should().NotBeNull();
            _ = denied.FindAll("[style]").Should().BeEmpty();

            using DiscordBunitHarness harness = new();
            IRenderedComponent<DiscordServer> page = harness.Render<DiscordServer>();
            _ = page.Find("[data-discord-onboarding-card]").Should().NotBeNull();
            _ = page.FindAll("[style]").Should().BeEmpty();

            page.Find("[data-discord-bind-guild]").Click();
            page.Find("[data-discord-server-refresh]").Click();
            page.Find("[data-discord-add-mapping]").Click();
            page.Find("[data-discord-publish-panel]").Click();

            _ = harness.Management.Actions.Should().Contain(a => a.StartsWith("BindGuild:", StringComparison.Ordinal));
            _ = harness.Management.Actions.Should().Contain("SaveRoleMappings");
            _ = harness.Management.Actions.Should().Contain(a => a.StartsWith("PublishPanel:", StringComparison.Ordinal));
        }
        finally
        {
            CultureInfo.CurrentUICulture = prev;
        }
    }

    [Fact]
    [Trait("Member", nameof(DiscordCommands))]
    public void DiscordCommandsPageRendersAndSyncsCommandsWithoutInlineStyles()
    {
        CultureInfo prev = SwitchUiCulture("de-DE");
        try
        {
            using DiscordBunitHarness harness = new();
            IRenderedComponent<DiscordCommands> page = harness.Render<DiscordCommands>();
            _ = page.Find("[data-discord-commands-card]").Should().NotBeNull();
            _ = page.FindAll("[style]").Should().BeEmpty();

            page.Find("[data-discord-cmd-sync]").Click();
            _ = harness.Management.Actions.Should().Contain(a => a.StartsWith("SyncCommands:", StringComparison.Ordinal));
        }
        finally
        {
            CultureInfo.CurrentUICulture = prev;
        }
    }

    [Fact]
    [Trait("Member", nameof(DiscordModeration))]
    public void DiscordModerationPageRendersAndSavesCommunitySettingsWithoutInlineStyles()
    {
        CultureInfo prev = SwitchUiCulture("de-DE");
        try
        {
            using DiscordBunitHarness harness = new();
            IRenderedComponent<DiscordModeration> page = harness.Render<DiscordModeration>();
            _ = page.Find("[data-discord-moderation-card]").Should().NotBeNull();
            _ = page.FindAll("[style]").Should().BeEmpty();

            page.Find("[data-discord-save-moderation]").Click();
            _ = harness.Management.Actions.Should().Contain("SaveCommunity");
        }
        finally
        {
            CultureInfo.CurrentUICulture = prev;
        }
    }

    [Fact]
    [Trait("Member", nameof(DiscordAddon))]
    public void DiscordAddonPageRendersAndSavesAddonSettingsWithoutInlineStyles()
    {
        CultureInfo prev = SwitchUiCulture("de-DE");
        try
        {
            using DiscordBunitHarness harness = new();
            IRenderedComponent<DiscordAddon> page = harness.Render<DiscordAddon>();
            _ = page.Find("[data-discord-rolesync-card]").Should().NotBeNull();
            _ = page.Find("[data-discord-live-card]").Should().NotBeNull();
            _ = page.FindAll("[style]").Should().BeEmpty();

            page.Find("[data-discord-save-addon]").Click();
            _ = harness.Management.Actions.Should().Contain("SaveAddon");
        }
        finally
        {
            CultureInfo.CurrentUICulture = prev;
        }
    }

    #endregion Pages
}
