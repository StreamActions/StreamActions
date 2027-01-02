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

using StreamActions.Web.E2E.Tests.Infrastructure;

namespace StreamActions.Web.E2E.Tests;

/// <summary>
/// End-to-end Playwright + Deque AxeCore accessibility test suite verifying WCAG 2.2 Level AA compliance
/// across both Light and Dark themes on mobile and desktop viewports.
/// </summary>
[Collection(E2ECollection.Name)]
public sealed class AccessibilityAxeCoreTests
{
    /// <summary>
    /// Management and automation routes audited across Light and Dark themes on mobile and desktop viewports.
    /// </summary>
    private static readonly (string Path, string ReadySelector)[] _managementAutomationRoutes =
    [
        ("/commands", "[data-commands-filter-bar='true']"),
        ("/action-blocks", "[data-action-blocks-tab='profiles']"),
        ("/scripts", "[data-create-script='true']"),
        ("/task-manager", "[data-task-manager-flows-section='true']"),
        ("/timers", "[data-create-timer='true']"),
        ("/countdown-timers", "[data-countdown-ready-guidance='true']"),
        ("/loyalty", "[data-loyalty-enabled-badge='true']"),
        ("/quotes", "[data-quotes-random='true']"),
        ("/moderation", "[data-moderation-workspace]"),
        ("/polls", "[data-polls-workspace]"),
        ("/queues", "[data-queues-workspace]"),
        ("/songs", "[data-songs-workspace]"),
        ("/giveaways", "[data-raffles-workspace]"),
        ("/betting", "[data-betting-workspace]"),
    ];

    /// <summary>
    /// Twitch plugin management routes audited across Light and Dark themes on mobile and desktop viewports.
    /// </summary>
    private static readonly (string Path, string ReadySelector)[] _twitchManagementRoutes =
    [
        ("/twitch/eventsub", "[data-twitch-eventsub-summary='true']"),
        ("/twitch/channel-points", "[data-twitch-rewards-list='true']"),
        ("/twitch/redemptions", "[data-twitch-redemptions-list='true']"),
        ("/twitch/predictions", "[data-twitch-predictions-list='true']"),
        ("/twitch/polls", "[data-twitch-polls-list='true']"),
    ];

    /// <summary>
    /// Instance settings, workspace configuration, localization, datastore, audit log, and backup routes audited across Light and Dark themes.
    /// </summary>
    private static readonly (string Path, string ReadySelector)[] _settingsAndOperationsRoutes =
    [
        ("/admin/settings", "[data-admin-allowlist-section='true']"),
        ("/workspace/settings", "[data-ws-secrets-section='true']"),
        ("/tokens", "[data-token-list-section='true']"),
        ("/localization", "[data-i18n-toolbar='true']"),
        ("/datastore", "[data-ds-files-section='true']"),
        ("/audit-log", "[data-audit-timeline-section='true']"),
        ("/workspace/backup", "[data-backup-export-section='true']"),
        ("/workspace/migration", "[data-migration-wizard='true']"),
    ];

    /// <summary>
    /// Plugin inventory, YouTube Live, and Discord plugin routes audited across Light and Dark themes on mobile and desktop viewports.
    /// </summary>
    private static readonly (string Path, string ReadySelector)[] _pluginAndPlatformRoutes =
    [
        ("/admin/plugins", "[data-workspace-plugins-section='true']"),
        ("/youtube/live", "[data-youtube-broadcast-card='true'], [data-youtube-live-not-connected='true'], [data-youtube-live-unauthorized='true'], [data-youtube-live-no-workspace='true']"),
        ("/discord/addon", "[data-discord-rolesync-card='true'], [data-discord-addon-unauthorized='true'], [data-discord-addon-no-workspace='true']"),
        ("/discord/commands", "[data-discord-commands-card='true'], [data-discord-commands-unauthorized='true'], [data-discord-commands-no-workspace='true']"),
        ("/discord/moderation", "[data-discord-moderation-card='true'], [data-discord-moderation-unauthorized='true'], [data-discord-moderation-no-workspace='true']"),
        ("/discord/server", "[data-discord-onboarding-card='true'], [data-discord-server-not-connected='true'], [data-discord-server-unauthorized='true'], [data-discord-server-no-workspace='true']"),
    ];

    /// <summary>
    /// Anonymous Public Viewer Portal routes audited across Light and Dark themes on mobile and desktop viewports.
    /// </summary>
    private static readonly (string Suffix, string ReadySelector)[] _publicPortalAnonymousRoutes =
    [
        ("commands", "[data-portal-commands-page='true']"),
        ("polls", "[data-portal-polls-page='true']"),
        ("quotes", "[data-portal-quotes-page='true']"),
        ("leaderboards", "[data-portal-leaderboards-page='true']"),
        ("queue", "[data-portal-queue-page='true']"),
        ("giveaway", "[data-portal-giveaway-page='true']"),
        ("songs", "[data-portal-songs-page='true']"),
        ("store", "[data-portal-store-page='true']"),
    ];

    /// <summary>
    /// Signed-in Public Viewer Portal routes audited across Light and Dark themes on mobile and desktop viewports.
    /// </summary>
    private static readonly (string Suffix, string ReadySelector)[] _publicPortalSignedInRoutes =
    [
        ("profile", "[data-portal-profile-balance-section='true']"),
        ("polls", "[data-portal-polls-page='true']"),
        ("leaderboards", "[data-portal-viewer-summary='true']"),
    ];

    /// <summary>
    /// Shared Kestrel server and Chromium browser fixture.
    /// </summary>
    private readonly PlaywrightWebAppFixture _fixture;

    /// <summary>
    /// Initializes a new instance of the <see cref="AccessibilityAxeCoreTests"/> class.
    /// </summary>
    /// <param name="fixture">The shared E2E fixture.</param>
    public AccessibilityAxeCoreTests(PlaywrightWebAppFixture fixture)
    {
        ArgumentNullException.ThrowIfNull(fixture);
        this._fixture = fixture;
    }

    #region Wcag22AaAxeCoreAudits

    /// <summary>
    /// Supplies the matrix of routes, themes (<c>light</c> and <c>dark</c>), and viewports (<c>390x844</c> and <c>1440x900</c>) for WCAG 2.2 AA AxeCore audits.
    /// </summary>
    /// <returns>Test cases for every route, theme, and viewport combination.</returns>
    public static TheoryData<string, bool, string?, string, int, int> GetAccessibilityAuditMatrix()
    {
        TheoryData<string, bool, string?, string, int, int> data = [];
        (string Path, bool Authenticated, string? ReadySelector)[] routes =
        [
            ("/login", false, "h1"),
            ("/access-denied", false, "h1"),
            ("/", true, "#home-heading"),
            ("/permissions", true, "[data-permissions-mode='List']"),
            ("/admin/global-permissions", true, "[data-permissions-mode='List']"),
            ("/admin/auth", true, "[data-admin-users-mfa='true']"),
            ("/workspace/platforms", true, "[data-workspace-mfa-policy='true']"),
            ("/account/mfa", true, "#enrolled-mfa-heading"),
            ("/search", true, "[data-search-page='true']"),
        ];

        string[] themes = ["light", "dark"];
        (int Width, int Height)[] viewports =
        [
            (390, 844),
            (1440, 900),
        ];

        foreach ((string path, bool authenticated, string? readySelector) in routes)
        {
            foreach (string theme in themes)
            {
                foreach ((int width, int height) in viewports)
                {
                    data.Add(path, authenticated, readySelector, theme, width, height);
                }
            }
        }

        return data;
    }

    /// <summary>
    /// Audits each route with Deque AxeCore against WCAG 2.2 Level AA rules in both Light and Dark themes on phone and desktop viewports.
    /// </summary>
    /// <param name="path">The target route path.</param>
    /// <param name="authenticated">Whether the browser context is authenticated.</param>
    /// <param name="readySelector">Optional readiness selector to wait for before scanning.</param>
    /// <param name="theme">The UI theme cookie value (<c>"light"</c> or <c>"dark"</c>).</param>
    /// <param name="width">The viewport width in CSS pixels.</param>
    /// <param name="height">The viewport height in CSS pixels.</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous accessibility scan.</returns>
    [Theory]
    [Trait("Category", "E2E")]
    [Trait("Member", "ThemePreferenceResolver")]
    [MemberData(nameof(GetAccessibilityAuditMatrix))]
    public async Task PagesInLightAndDarkThemesPassWcag22AaAxeCoreAudit(
        string path,
        bool authenticated,
        string? readySelector,
        string theme,
        int width,
        int height)
    {
        IBrowserContext context = await this._fixture.CreateContextAsync(
            width,
            height,
            theme: theme,
            authenticated: authenticated);
        await using (context.ConfigureAwait(false))
        {
            IPage page = await context.NewPageAsync();

            await ResponsiveUiAssertions.NavigateAndWaitReadyAsync(
                page,
                this._fixture.BuildUri(path),
                readySelector);

            string? appliedTheme = await page.Locator("html").GetAttributeAsync("data-theme");
            _ = appliedTheme.Should().Be(theme);

            await ResponsiveUiAssertions.AssertWcag22AaAccessibleAsync(page);
        }
    }

    /// <summary>
    /// Audits all management and automation routes with Deque AxeCore against WCAG 2.2 Level AA rules in both Light and Dark themes on phone and desktop viewports.
    /// </summary>
    /// <param name="theme">The UI theme cookie value (<c>"light"</c> or <c>"dark"</c>).</param>
    /// <param name="width">The viewport width in CSS pixels.</param>
    /// <param name="height">The viewport height in CSS pixels.</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous accessibility sweep.</returns>
    [Theory]
    [Trait("Category", "E2E")]
    [Trait("Member", "ManagementAutomationRoutes")]
    [InlineData("light", 390, 844)]
    [InlineData("light", 1440, 900)]
    [InlineData("dark", 390, 844)]
    [InlineData("dark", 1440, 900)]
    public async Task ManagementAndAutomationPagesInLightAndDarkThemesPassWcag22AaAxeCoreAudit(
        string theme,
        int width,
        int height)
    {
        IBrowserContext context = await this._fixture.CreateContextAsync(
            width,
            height,
            theme: theme,
            authenticated: true);
        await using (context.ConfigureAwait(false))
        {
            foreach ((string path, string readySelector) in _managementAutomationRoutes)
            {
                IPage page = await context.NewPageAsync();
                try
                {
                    await ResponsiveUiAssertions.NavigateAndWaitReadyAsync(
                        page,
                        this._fixture.BuildUri(path),
                        readySelector);

                    string? appliedTheme = await page.Locator("html").GetAttributeAsync("data-theme");
                    _ = appliedTheme.Should().Be(theme);

                    await ResponsiveUiAssertions.AssertWcag22AaAccessibleAsync(page);
                }
                finally
                {
                    await page.CloseAsync();
                }
            }
        }
    }

    /// <summary>
    /// Audits all Twitch plugin management routes with Deque AxeCore against WCAG 2.2 Level AA rules in both Light and Dark themes on phone and desktop viewports.
    /// </summary>
    /// <param name="theme">The UI theme cookie value (<c>"light"</c> or <c>"dark"</c>).</param>
    /// <param name="width">The viewport width in CSS pixels.</param>
    /// <param name="height">The viewport height in CSS pixels.</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous accessibility sweep.</returns>
    [Theory]
    [Trait("Category", "E2E")]
    [Trait("Member", "TwitchManagementRoutes")]
    [InlineData("light", 390, 844)]
    [InlineData("light", 1440, 900)]
    [InlineData("dark", 390, 844)]
    [InlineData("dark", 1440, 900)]
    public async Task TwitchPagesInLightAndDarkThemesPassWcag22AaAxeCoreAudit(
        string theme,
        int width,
        int height)
    {
        IBrowserContext context = await this._fixture.CreateContextAsync(
            width,
            height,
            theme: theme,
            authenticated: true);
        await using (context.ConfigureAwait(false))
        {
            foreach ((string path, string readySelector) in _twitchManagementRoutes)
            {
                IPage page = await context.NewPageAsync();
                try
                {
                    await ResponsiveUiAssertions.NavigateAndWaitReadyAsync(
                        page,
                        this._fixture.BuildUri(path),
                        readySelector);

                    string? appliedTheme = await page.Locator("html").GetAttributeAsync("data-theme");
                    _ = appliedTheme.Should().Be(theme);

                    await ResponsiveUiAssertions.AssertWcag22AaAccessibleAsync(page);
                }
                finally
                {
                    await page.CloseAsync();
                }
            }
        }
    }

    /// <summary>
    /// Audits all instance/workspace settings, localization, datastore, audit log, backup routes, and the open <c>HelpDrawer</c>
    /// with Deque AxeCore against WCAG 2.2 Level AA rules in both Light and Dark themes on phone and desktop viewports.
    /// </summary>
    /// <param name="theme">The UI theme cookie value (<c>"light"</c> or <c>"dark"</c>).</param>
    /// <param name="width">The viewport width in CSS pixels.</param>
    /// <param name="height">The viewport height in CSS pixels.</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous accessibility sweep.</returns>
    [Theory]
    [Trait("Category", "E2E")]
    [Trait("Member", "SettingsAndOperationsRoutes")]
    [InlineData("light", 390, 844)]
    [InlineData("light", 1440, 900)]
    [InlineData("dark", 390, 844)]
    [InlineData("dark", 1440, 900)]
    public async Task SettingsAndOperationsPagesInLightAndDarkThemesPassWcag22AaAxeCoreAudit(
        string theme,
        int width,
        int height)
    {
        IBrowserContext context = await this._fixture.CreateContextAsync(
            width,
            height,
            theme: theme,
            authenticated: true);
        await using (context.ConfigureAwait(false))
        {
            foreach ((string path, string readySelector) in _settingsAndOperationsRoutes)
            {
                IPage page = await context.NewPageAsync();
                try
                {
                    await ResponsiveUiAssertions.NavigateAndWaitReadyAsync(
                        page,
                        this._fixture.BuildUri(path),
                        readySelector);

                    string? appliedTheme = await page.Locator("html").GetAttributeAsync("data-theme");
                    _ = appliedTheme.Should().Be(theme);

                    await ResponsiveUiAssertions.AssertWcag22AaAccessibleAsync(page);

                    if (string.Equals(path, "/workspace/settings", StringComparison.Ordinal))
                    {
                        await page.Locator("[data-help-toggle='true']").ClickAsync();
                        await page.Locator("#sa-help-drawer[data-help-drawer='true']")
                            .WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Visible });
                        await ResponsiveUiAssertions.AssertWcag22AaAccessibleAsync(page);
                    }
                }
                finally
                {
                    await page.CloseAsync();
                }
            }
        }
    }

    /// <summary>
    /// Audits plugin inventory, YouTube Live, Discord plugin pages, and <c>/ytplayer</c> with Deque AxeCore against WCAG 2.2 Level AA rules
    /// in both Light and Dark themes on phone and desktop viewports.
    /// </summary>
    /// <param name="theme">The UI theme cookie value (<c>"light"</c> or <c>"dark"</c>).</param>
    /// <param name="width">The viewport width in CSS pixels.</param>
    /// <param name="height">The viewport height in CSS pixels.</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous accessibility sweep.</returns>
    [Theory]
    [Trait("Category", "E2E")]
    [Trait("Member", "PluginAndPlatformRoutes")]
    [InlineData("light", 390, 844)]
    [InlineData("light", 1440, 900)]
    [InlineData("dark", 390, 844)]
    [InlineData("dark", 1440, 900)]
    public async Task PluginPlatformAndYtPlayerPagesInLightAndDarkThemesPassWcag22AaAxeCoreAudit(
        string theme,
        int width,
        int height)
    {
        IBrowserContext context = await this._fixture.CreateContextAsync(
            width,
            height,
            hasTouch: width < 768,
            theme: theme,
            authenticated: true);
        await using (context.ConfigureAwait(false))
        {
            foreach ((string path, string readySelector) in _pluginAndPlatformRoutes)
            {
                IPage page = await context.NewPageAsync();
                try
                {
                    await ResponsiveUiAssertions.NavigateAndWaitReadyAsync(
                        page,
                        this._fixture.BuildUri(path),
                        readySelector);

                    string? appliedTheme = await page.Locator("html").GetAttributeAsync("data-theme");
                    _ = appliedTheme.Should().Be(theme);

                    await ResponsiveUiAssertions.AssertWcag22AaAccessibleAsync(page);
                }
                finally
                {
                    await page.CloseAsync();
                }
            }

            IPage ytPlayerPage = await context.NewPageAsync();
            try
            {
                if (width < 768)
                {
                    await ResponsiveUiAssertions.NavigateAndWaitReadyAsync(
                        ytPlayerPage,
                        this._fixture.BuildUri("/ytplayer"),
                        "[data-small-screen-guard='true']");

                    string? guardTheme = await ytPlayerPage.Locator("html").GetAttributeAsync("data-theme");
                    _ = guardTheme.Should().Be(theme);

                    await ResponsiveUiAssertions.AssertWcag22AaAccessibleAsync(ytPlayerPage);

                    await ytPlayerPage.Locator("[data-small-screen-continue='true']").ClickAsync();
                    await ytPlayerPage.Locator("[data-ytplayer-host='true']")
                        .WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Visible });
                    await ResponsiveUiAssertions.AssertWcag22AaAccessibleAsync(ytPlayerPage, includeIframes: false);
                }
                else
                {
                    await ResponsiveUiAssertions.NavigateAndWaitReadyAsync(
                        ytPlayerPage,
                        this._fixture.BuildUri("/ytplayer"),
                        "[data-ytplayer-host='true']");

                    string? appliedTheme = await ytPlayerPage.Locator("html").GetAttributeAsync("data-theme");
                    _ = appliedTheme.Should().Be(theme);

                    await ResponsiveUiAssertions.AssertWcag22AaAccessibleAsync(ytPlayerPage, includeIframes: false);
                }
            }
            finally
            {
                await ytPlayerPage.CloseAsync();
            }
        }
    }

    /// <summary>
    /// Audits RTL Arabic (<c>ar</c>) rendering on <c>/permissions</c> and <c>/c/{slug}/polls</c>
    /// with Deque AxeCore against WCAG 2.2 Level AA rules in both Light and Dark themes on phone and desktop viewports.
    /// </summary>
    /// <param name="theme">The UI theme cookie value (<c>"light"</c> or <c>"dark"</c>).</param>
    /// <param name="width">The viewport width in CSS pixels.</param>
    /// <param name="height">The viewport height in CSS pixels.</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous RTL accessibility audit.</returns>
    [Theory]
    [Trait("Category", "E2E")]
    [Trait("Member", "RtlAccessibility")]
    [InlineData("light", 390, 844)]
    [InlineData("light", 1440, 900)]
    [InlineData("dark", 390, 844)]
    [InlineData("dark", 1440, 900)]
    public async Task RtlPagesInLightAndDarkThemesPassWcag22AaAxeCoreAudit(
        string theme,
        int width,
        int height)
    {
        IBrowserContext authContext = await this._fixture.CreateContextAsync(
            width,
            height,
            hasTouch: width < 768,
            theme: theme,
            culture: "ar",
            authenticated: true);
        await using (authContext.ConfigureAwait(false))
        {
            IPage page = await authContext.NewPageAsync();
            await ResponsiveUiAssertions.NavigateAndWaitReadyAsync(
                page,
                this._fixture.BuildUri("/permissions"),
                "[data-permissions-mode='List']");

            string? appliedTheme = await page.Locator("html").GetAttributeAsync("data-theme");
            _ = appliedTheme.Should().Be(theme);

            await ResponsiveUiAssertions.AssertRtlLogicalMirroringAsync(
                page,
                expectDesktopSidebarMirroring: width >= 1024);
            await ResponsiveUiAssertions.AssertWcag22AaAccessibleAsync(page);
        }

        IBrowserContext portalContext = await this._fixture.CreateViewerContextAsync(
            width,
            height,
            hasTouch: width < 768,
            theme: theme,
            culture: "ar",
            signedInViewer: false);
        await using (portalContext.ConfigureAwait(false))
        {
            IPage page = await portalContext.NewPageAsync();
            await ResponsiveUiAssertions.NavigateAndWaitReadyAsync(
                page,
                this._fixture.BuildUri($"/c/{this._fixture.WorkspaceSlug}/polls"),
                "[data-portal-polls-page='true']");

            string? appliedTheme = await page.Locator("html").GetAttributeAsync("data-theme");
            _ = appliedTheme.Should().Be(theme);

            await ResponsiveUiAssertions.AssertRtlLogicalMirroringAsync(page);
            await ResponsiveUiAssertions.AssertWcag22AaAccessibleAsync(page);
        }
    }

    /// <summary>
    /// Audits all 9 Public Viewer Portal routes (8 anonymous routes plus signed-in profile, polls, and leaderboards)
    /// with Deque AxeCore against WCAG 2.2 Level AA rules in both Light and Dark themes on phone and desktop viewports.
    /// </summary>
    /// <param name="theme">The UI theme cookie value (<c>"light"</c> or <c>"dark"</c>).</param>
    /// <param name="width">The viewport width in CSS pixels.</param>
    /// <param name="height">The viewport height in CSS pixels.</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous accessibility sweep.</returns>
    [Theory]
    [Trait("Category", "E2E")]
    [Trait("Member", "PublicPortalLayout")]
    [InlineData("light", 390, 844)]
    [InlineData("light", 1440, 900)]
    [InlineData("dark", 390, 844)]
    [InlineData("dark", 1440, 900)]
    public async Task PublicViewerPortalPagesInLightAndDarkThemesPassWcag22AaAxeCoreAudit(
        string theme,
        int width,
        int height)
    {
        string slug = this._fixture.WorkspaceSlug;

        IBrowserContext anonymousContext = await this._fixture.CreateViewerContextAsync(
            width,
            height,
            theme: theme,
            signedInViewer: false);
        await using (anonymousContext.ConfigureAwait(false))
        {
            await this.AssertPublicPortalAxeSweepAsync(
                anonymousContext,
                slug,
                _publicPortalAnonymousRoutes,
                theme);
        }

        IBrowserContext signedInContext = await this._fixture.CreateViewerContextAsync(
            width,
            height,
            theme: theme,
            signedInViewer: true);
        await using (signedInContext.ConfigureAwait(false))
        {
            await this.AssertPublicPortalAxeSweepAsync(
                signedInContext,
                slug,
                _publicPortalSignedInRoutes,
                theme);
        }
    }

    /// <summary>
    /// Runs Deque AxeCore WCAG 2.2 Level AA scans across the specified Public Viewer Portal routes in <paramref name="context"/>.
    /// </summary>
    /// <param name="context">The browser context to scan.</param>
    /// <param name="slug">The seeded workspace URL slug.</param>
    /// <param name="routes">The ordered portal route suffixes and readiness selectors.</param>
    /// <param name="theme">The expected <c>data-theme</c> attribute value on <c>&lt;html&gt;</c>.</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous accessibility sweep.</returns>
    private async Task AssertPublicPortalAxeSweepAsync(
        IBrowserContext context,
        string slug,
        (string Suffix, string ReadySelector)[] routes,
        string theme)
    {
        foreach ((string suffix, string readySelector) in routes)
        {
            IPage page = await context.NewPageAsync().ConfigureAwait(false);
            try
            {
                string path = $"/c/{slug}/{suffix}";
                await ResponsiveUiAssertions.NavigateAndWaitReadyAsync(
                    page,
                    this._fixture.BuildUri(path),
                    readySelector).ConfigureAwait(false);

                string? appliedTheme = await page.Locator("html").GetAttributeAsync("data-theme").ConfigureAwait(false);
                _ = appliedTheme.Should().Be(theme);

                await ResponsiveUiAssertions.AssertWcag22AaAccessibleAsync(page).ConfigureAwait(false);
            }
            finally
            {
                await page.CloseAsync().ConfigureAwait(false);
            }
        }
    }

    #endregion
}
