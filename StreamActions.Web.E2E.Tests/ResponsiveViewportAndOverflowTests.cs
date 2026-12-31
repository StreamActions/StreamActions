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
/// End-to-end Playwright browser tests validating responsive viewport layout, zero horizontal overflow,
/// navigation drawer focus trapping, DataTableGrid mobile card fallbacks, touch-target sizes, SmallScreenGuard,
/// and RTL Arabic rendering.
/// </summary>
[Collection(E2ECollection.Name)]
public sealed class ResponsiveViewportAndOverflowTests
{
    /// <summary>
    /// Touch-emulated smartphone and portrait-tablet canonical viewports resized within a single shared context.
    /// </summary>
    private static readonly ViewportSize[] _touchViewports =
    [
        new ViewportSize { Width = 360, Height = 800 },
        new ViewportSize { Width = 390, Height = 844 },
        new ViewportSize { Width = 768, Height = 1024 },
    ];

    /// <summary>
    /// Non-touch landscape-tablet, laptop, and widescreen desktop canonical viewports resized within a single shared context.
    /// </summary>
    private static readonly ViewportSize[] _desktopViewports =
    [
        new ViewportSize { Width = 1024, Height = 768 },
        new ViewportSize { Width = 1440, Height = 900 },
        new ViewportSize { Width = 1920, Height = 1080 },
    ];

    /// <summary>
    /// Plugin management, YouTube Live, and Discord plugin routes audited across all canonical viewports.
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
    /// Management and automation routes audited across responsive viewports.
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
    /// Twitch plugin management routes audited across responsive viewports.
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
    /// Instance settings, workspace configuration, localization, datastore, audit log, and backup routes audited across responsive viewports.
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
    /// Anonymous Public Viewer Portal routes audited across responsive viewports.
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
    /// Signed-in Public Viewer Portal routes audited across responsive viewports.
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
    /// Initializes a new instance of the <see cref="ResponsiveViewportAndOverflowTests"/> class.
    /// </summary>
    /// <param name="fixture">The shared E2E fixture.</param>
    public ResponsiveViewportAndOverflowTests(PlaywrightWebAppFixture fixture)
    {
        ArgumentNullException.ThrowIfNull(fixture);
        this._fixture = fixture;
    }

    #region ResponsiveViewportOverflow

    /// <summary>
    /// Verifies that every core public and authenticated route renders with zero horizontal overflow across all six canonical viewports.
    /// </summary>
    /// <param name="hasTouch">Whether to sweep the touch viewports (<c>360x800</c>, <c>390x844</c>, <c>768x1024</c>) or desktop viewports (<c>1024x768</c>, <c>1440x900</c>, <c>1920x1080</c>).</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous browser sweep.</returns>
    [Theory]
    [Trait("Category", "E2E")]
    [Trait("Member", "MainLayout")]
    [InlineData(true)]
    [InlineData(false)]
    public async Task PagesAcrossCanonicalViewportsHaveZeroHorizontalOverflow(bool hasTouch)
    {
        (string Path, string ReadySelector)[] anonymousRoutes =
        [
            ("/login", ".sa-auth-card h1"),
            ("/access-denied", "h1"),
            ("/setup", "[data-setup-mode]"),
        ];

        (string Path, string ReadySelector)[] authenticatedRoutes =
        [
            ("/", "#home-heading"),
            ("/permissions", "[data-permissions-mode='List']"),
            ("/admin/global-permissions", "[data-permissions-mode='List']"),
            ("/admin/auth", "[data-admin-users-mfa='true']"),
            ("/workspace/platforms", "[data-workspace-mfa-policy='true']"),
            ("/account/mfa", "#enrolled-mfa-heading"),
            ("/search", "[data-search-page='true']"),
        ];

        ViewportSize[] viewports = hasTouch ? _touchViewports : _desktopViewports;

        IBrowserContext anonymousContext = await this._fixture.CreateContextAsync(
            viewports[0].Width,
            viewports[0].Height,
            hasTouch: hasTouch,
            authenticated: false);
        await using (anonymousContext.ConfigureAwait(false))
        {
            await this.AssertRoutesAcrossViewportsAsync(anonymousContext, anonymousRoutes, viewports);
        }

        IBrowserContext authenticatedContext = await this._fixture.CreateContextAsync(
            viewports[0].Width,
            viewports[0].Height,
            hasTouch: hasTouch,
            authenticated: true);
        await using (authenticatedContext.ConfigureAwait(false))
        {
            await this.AssertRoutesAcrossViewportsAsync(authenticatedContext, authenticatedRoutes, viewports);
        }
    }

    /// <summary>
    /// Verifies that all management and automation routes render with zero horizontal overflow across all six canonical viewports.
    /// </summary>
    /// <param name="hasTouch">Whether to sweep the touch viewports or the desktop viewports.</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous browser sweep.</returns>
    [Theory]
    [Trait("Category", "E2E")]
    [Trait("Member", "ManagementAutomationRoutes")]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ManagementAndAutomationPagesAcrossResponsiveViewportsHaveZeroHorizontalOverflow(bool hasTouch)
    {
        ViewportSize[] viewports = hasTouch ? _touchViewports : _desktopViewports;
        IBrowserContext context = await this._fixture.CreateContextAsync(
            viewports[0].Width,
            viewports[0].Height,
            hasTouch: hasTouch,
            authenticated: true);
        await using (context.ConfigureAwait(false))
        {
            await this.AssertRoutesAcrossViewportsAsync(context, _managementAutomationRoutes, viewports);
        }
    }

    /// <summary>
    /// Verifies that all instance/workspace settings, localization, datastore, audit log, and backup routes render with zero horizontal overflow across all six canonical viewports.
    /// </summary>
    /// <param name="hasTouch">Whether to sweep the touch viewports or the desktop viewports.</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous browser sweep.</returns>
    [Theory]
    [Trait("Category", "E2E")]
    [Trait("Member", "SettingsAndOperationsRoutes")]
    [InlineData(true)]
    [InlineData(false)]
    public async Task SettingsAndOperationsPagesAcrossResponsiveViewportsHaveZeroHorizontalOverflow(bool hasTouch)
    {
        ViewportSize[] viewports = hasTouch ? _touchViewports : _desktopViewports;
        IBrowserContext context = await this._fixture.CreateContextAsync(
            viewports[0].Width,
            viewports[0].Height,
            hasTouch: hasTouch,
            authenticated: true);
        await using (context.ConfigureAwait(false))
        {
            await this.AssertRoutesAcrossViewportsAsync(context, _settingsAndOperationsRoutes, viewports);
        }
    }

    /// <summary>
    /// Verifies that all Twitch plugin management routes render with zero horizontal overflow across all six canonical viewports.
    /// </summary>
    /// <param name="hasTouch">Whether to sweep the touch viewports or the desktop viewports.</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous browser sweep.</returns>
    [Theory]
    [Trait("Category", "E2E")]
    [Trait("Member", "TwitchManagementRoutes")]
    [InlineData(true)]
    [InlineData(false)]
    public async Task TwitchPagesAcrossResponsiveViewportsHaveZeroHorizontalOverflow(bool hasTouch)
    {
        ViewportSize[] viewports = hasTouch ? _touchViewports : _desktopViewports;
        IBrowserContext context = await this._fixture.CreateContextAsync(
            viewports[0].Width,
            viewports[0].Height,
            hasTouch: hasTouch,
            authenticated: true);
        await using (context.ConfigureAwait(false))
        {
            await this.AssertRoutesAcrossViewportsAsync(context, _twitchManagementRoutes, viewports);
        }
    }

    /// <summary>
    /// Verifies that plugin inventory, YouTube Live, and Discord plugin routes render cleanly with zero horizontal overflow across all six canonical viewports.
    /// </summary>
    /// <param name="hasTouch">Whether to sweep the touch viewports or the desktop viewports.</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous browser sweep.</returns>
    [Theory]
    [Trait("Category", "E2E")]
    [Trait("Member", "PluginAndPlatformRoutes")]
    [InlineData(true)]
    [InlineData(false)]
    public async Task PluginAndPlatformPagesAcrossCanonicalViewportsHaveZeroHorizontalOverflow(bool hasTouch)
    {
        ViewportSize[] viewports = hasTouch ? _touchViewports : _desktopViewports;
        IBrowserContext context = await this._fixture.CreateContextAsync(
            viewports[0].Width,
            viewports[0].Height,
            hasTouch: hasTouch,
            authenticated: true);
        await using (context.ConfigureAwait(false))
        {
            await this.AssertRoutesAcrossViewportsAsync(context, _pluginAndPlatformRoutes, viewports);
        }
    }

    /// <summary>
    /// Navigates each route once inside <paramref name="context"/> and resizes across <paramref name="viewports"/>
    /// to verify zero horizontal overflow efficiently.
    /// </summary>
    /// <param name="context">The browser context to reuse across routes.</param>
    /// <param name="routes">The routes and readiness selectors to verify.</param>
    /// <param name="viewports">The ordered viewport sizes to test per route.</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous viewport sweep.</returns>
    private async Task AssertRoutesAcrossViewportsAsync(
        IBrowserContext context,
        (string Path, string ReadySelector)[] routes,
        ViewportSize[] viewports)
    {
        foreach ((string path, string readySelector) in routes)
        {
            IPage page = await context.NewPageAsync().ConfigureAwait(false);
            try
            {
                await ResponsiveUiAssertions.NavigateAndWaitReadyAsync(
                    page,
                    this._fixture.BuildUri(path),
                    readySelector).ConfigureAwait(false);

                for (int index = 0; index < viewports.Length; index++)
                {
                    ViewportSize viewport = viewports[index];
                    if (index > 0)
                    {
                        await page.SetViewportSizeAsync(viewport.Width, viewport.Height).ConfigureAwait(false);
                        await ResponsiveUiAssertions.WaitForLayoutSettledAsync(page).ConfigureAwait(false);
                    }

                    await ResponsiveUiAssertions.AssertNoHorizontalOverflowAsync(page).ConfigureAwait(false);
                }
            }
            finally
            {
                await page.CloseAsync().ConfigureAwait(false);
            }
        }
    }

    #endregion

    #region NavMenu

    /// <summary>
    /// Verifies that the off-canvas navigation drawer opens, traps focus, and dismisses on Escape at mobile and tablet breakpoints.
    /// </summary>
    /// <param name="width">The viewport width in CSS pixels.</param>
    /// <param name="height">The viewport height in CSS pixels.</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous browser test.</returns>
    [Theory]
    [Trait("Category", "E2E")]
    [Trait("Member", "NavMenu")]
    [InlineData(390, 844)]
    [InlineData(768, 1024)]
    public async Task NavMenuOnMobileAndTabletOpensDrawerTrapsFocusAndDismissesOnEscape(int width, int height)
    {
        IBrowserContext context = await this._fixture.CreateContextAsync(
            width,
            height,
            hasTouch: true,
            authenticated: true);
        await using (context.ConfigureAwait(false))
        {
            IPage page = await context.NewPageAsync();

            await ResponsiveUiAssertions.NavigateAndWaitReadyAsync(
                page,
                this._fixture.BuildUri("/permissions"),
                "[data-permissions-mode='List']");

            ILocator toggleButton = page.Locator("[data-mobile-nav-toggle='true']");
            await toggleButton.WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Visible });
            await toggleButton.ClickAsync();

            ILocator sidebar = page.Locator("#sa-sidebar.sa-sidebar-open");
            await sidebar.WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Visible });

            // Wait for NavMenu.OnAfterRenderAsync JS interop (activateFocusTrap) to move focus inside #sa-sidebar.
            IJSHandle focusTrapReady = await page.WaitForFunctionAsync(
                "() => { const sidebar = document.getElementById('sa-sidebar'); return sidebar !== null && sidebar.contains(document.activeElement); }",
                null,
                new PageWaitForFunctionOptions { Timeout = 10000 });
            await using (focusTrapReady.ConfigureAwait(false))
            {
                bool focusInsideSidebar = await focusTrapReady.JsonValueAsync<bool>();
                _ = focusInsideSidebar.Should().BeTrue("opening the drawer should activate the focus trap inside #sa-sidebar");
            }

            for (int step = 0; step < 5; step++)
            {
                await page.Keyboard.PressAsync("Tab");
                bool stillInside = await page.EvaluateAsync<bool>(
                    "() => { const sidebar = document.getElementById('sa-sidebar'); return sidebar !== null && sidebar.contains(document.activeElement); }");
                _ = stillInside.Should().BeTrue("pressing Tab inside the open drawer must remain trapped inside #sa-sidebar");
            }

            await page.Keyboard.PressAsync("Escape");

            await page.Locator("#sa-sidebar.sa-sidebar-open").WaitForAsync(new LocatorWaitForOptions
            {
                State = WaitForSelectorState.Detached,
            });
        }
    }

    /// <summary>
    /// Verifies that the persistent sidebar navigation is visible and the mobile toggle button is hidden at desktop breakpoints.
    /// </summary>
    /// <param name="width">The viewport width in CSS pixels.</param>
    /// <param name="height">The viewport height in CSS pixels.</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous browser test.</returns>
    [Theory]
    [Trait("Category", "E2E")]
    [Trait("Member", "NavMenu")]
    [InlineData(1024, 768)]
    [InlineData(1440, 900)]
    public async Task NavMenuOnDesktopViewportsShowsPersistentSidebarAndHidesMobileToggle(int width, int height)
    {
        IBrowserContext context = await this._fixture.CreateContextAsync(
            width,
            height,
            authenticated: true);
        await using (context.ConfigureAwait(false))
        {
            IPage page = await context.NewPageAsync();

            await ResponsiveUiAssertions.NavigateAndWaitReadyAsync(
                page,
                this._fixture.BuildUri("/permissions"),
                "[data-permissions-mode='List']");

            ILocator sidebar = page.Locator("#sa-sidebar");
            bool sidebarVisible = await sidebar.IsVisibleAsync();
            _ = sidebarVisible.Should().BeTrue();

            LocatorBoundingBoxResult? box = await sidebar.BoundingBoxAsync();
            _ = box.Should().NotBeNull();
            _ = box.Width.Should().BeGreaterThanOrEqualTo(200.0f);

            bool mobileToggleVisible = await page.Locator("[data-mobile-nav-toggle='true']").IsVisibleAsync();
            _ = mobileToggleVisible.Should().BeFalse();
        }
    }

    #endregion

    #region DataTableGrid

    /// <summary>
    /// Verifies that <c>DataTableGrid</c> switches between desktop tables and mobile cards with &gt;=44x44px coarse-pointer touch targets.
    /// </summary>
    /// <param name="route">The target admin or permissions route.</param>
    /// <param name="readySelector">The selector confirming page hydration.</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous browser test.</returns>
    [Theory]
    [Trait("Category", "E2E")]
    [Trait("Member", "DataTableGrid")]
    [InlineData("/permissions", "[data-permissions-mode='List']")]
    [InlineData("/admin/global-permissions", "[data-permissions-mode='List']")]
    [InlineData("/admin/auth", "[data-admin-users-mfa='true']")]
    public async Task DataTableGridSwitchesBetweenMobileCardsAndDesktopTableAndEnforcesTouchTargets(
        string route,
        string readySelector)
    {
        // Smartphone viewports (390x844 and 360x800) with coarse touch pointer.
        (int Width, int Height)[] phoneViewports =
        [
            (390, 844),
            (360, 800),
        ];

        foreach ((int phoneWidth, int phoneHeight) in phoneViewports)
        {
            IBrowserContext phoneContext = await this._fixture.CreateContextAsync(
                phoneWidth,
                phoneHeight,
                hasTouch: true,
                authenticated: true);
            await using (phoneContext.ConfigureAwait(false))
            {
                IPage phonePage = await phoneContext.NewPageAsync();

                await ResponsiveUiAssertions.NavigateAndWaitReadyAsync(
                    phonePage,
                    this._fixture.BuildUri(route),
                    readySelector);

                ILocator mobileCards = phonePage.Locator(".sa-datatable-mobile-cards").First;
                await mobileCards.WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Visible });
                _ = (await mobileCards.IsVisibleAsync()).Should().BeTrue();

                bool desktopTableVisible = await phonePage.Locator(".sa-datatable-table-container").First.IsVisibleAsync();
                _ = desktopTableVisible.Should().BeFalse();

                ILocator mobileCardButton = phonePage.Locator(".sa-datatable-mobile-cards .sa-mobile-card-actions .sa-btn").First;
                await ResponsiveUiAssertions.AssertTouchTargetAtLeast44PxAsync(mobileCardButton);

                ILocator mobileNavToggle = phonePage.Locator("[data-mobile-nav-toggle='true']");
                await ResponsiveUiAssertions.AssertTouchTargetAtLeast44PxAsync(mobileNavToggle);
            }
        }

        // Desktop viewport (1440x900) displays table and hides mobile cards.
        IBrowserContext desktopContext = await this._fixture.CreateContextAsync(
            1440,
            900,
            authenticated: true);
        await using (desktopContext.ConfigureAwait(false))
        {
            IPage desktopPage = await desktopContext.NewPageAsync();

            await ResponsiveUiAssertions.NavigateAndWaitReadyAsync(
                desktopPage,
                this._fixture.BuildUri(route),
                readySelector);

            ILocator desktopTable = desktopPage.Locator(".sa-datatable-table-container").First;
            await desktopTable.WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Visible });
            _ = (await desktopTable.IsVisibleAsync()).Should().BeTrue();

            bool mobileCardsVisibleOnDesktop = await desktopPage.Locator(".sa-datatable-mobile-cards").First.IsVisibleAsync();
            _ = mobileCardsVisibleOnDesktop.Should().BeFalse();
        }
    }

    /// <summary>
    /// Verifies that management and automation pages render visible <c>.sa-datatable-mobile-cards</c> on phone viewports when seeded data is present.
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous browser verification.</returns>
    [Fact]
    [Trait("Category", "E2E")]
    [Trait("Member", "DataTableGrid")]
    public async Task ManagementAndAutomationDataTableGridsRenderMobileCardsVisiblyOnPhone()
    {
        (string Route, string ReadySelector, string? TabClickSelector)[] routes =
        [
            ("/action-blocks", "[data-action-blocks-tab='profiles']", null),
            ("/task-manager", "[data-task-manager-flows-section='true']", null),
            ("/loyalty", "[data-loyalty-enabled-badge='true']", "[data-loyalty-tab='store']"),
            ("/quotes", "[data-quotes-random='true']", null),
            ("/timers", "[data-create-timer='true']", null),
            ("/moderation", "[data-moderation-workspace]", null),
            ("/admin/settings", "[data-admin-allowlist-section='true']", null),
            ("/workspace/settings", "[data-ws-secrets-section='true']", null),
            ("/tokens", "[data-token-list-section='true']", null),
            ("/localization", "[data-i18n-toolbar='true']", null),
            ("/datastore", "[data-ds-files-section='true']", "[data-ds-tab='explorer']"),
            ("/audit-log", "[data-audit-timeline-section='true']", null),
        ];

        IBrowserContext context = await this._fixture.CreateContextAsync(
            390,
            844,
            hasTouch: true,
            authenticated: true);
        await using (context.ConfigureAwait(false))
        {
            foreach ((string route, string readySelector, string? tabClickSelector) in routes)
            {
                IPage page = await context.NewPageAsync();
                try
                {
                    await ResponsiveUiAssertions.NavigateAndWaitReadyAsync(
                        page,
                        this._fixture.BuildUri(route),
                        readySelector);

                    if (!string.IsNullOrWhiteSpace(tabClickSelector))
                    {
                        await page.Locator(tabClickSelector).ClickAsync();
                    }

                    ILocator mobileCards = page.Locator(".sa-datatable-mobile-cards").First;
                    await mobileCards.WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Visible });
                    _ = (await mobileCards.IsVisibleAsync()).Should().BeTrue($"'{route}' should show .sa-datatable-mobile-cards on 390x844");

                    bool desktopTableVisible = await page.Locator(".sa-datatable-table-container").First.IsVisibleAsync();
                    _ = desktopTableVisible.Should().BeFalse($"'{route}' should hide .sa-datatable-table-container on 390x844");

                    ILocator mobileCardButton = page.Locator(".sa-datatable-mobile-cards .sa-mobile-card-actions .sa-btn").First;
                    await ResponsiveUiAssertions.AssertTouchTargetAtLeast44PxAsync(mobileCardButton);

                    await ResponsiveUiAssertions.AssertNoHorizontalOverflowAsync(page);
                }
                finally
                {
                    await page.CloseAsync();
                }
            }
        }
    }

    /// <summary>
    /// Verifies that <c>/twitch/redemptions</c> renders visible mobile companion cards on <c>390x844</c>
    /// with at least 44x44 CSS pixel Complete and Refund touch targets and zero horizontal overflow.
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous browser verification.</returns>
    [Fact]
    [Trait("Category", "E2E")]
    [Trait("Member", "TwitchRedemptions")]
    public async Task TwitchRedemptionsOnPhoneRendersMobileCardsWith44PxCompleteAndRefundTouchTargets()
    {
        IBrowserContext context = await this._fixture.CreateContextAsync(
            390,
            844,
            hasTouch: true,
            authenticated: true);
        await using (context.ConfigureAwait(false))
        {
            IPage page = await context.NewPageAsync();

            await ResponsiveUiAssertions.NavigateAndWaitReadyAsync(
                page,
                this._fixture.BuildUri("/twitch/redemptions"),
                "[data-twitch-redemptions-list='true']");

            ILocator mobileCards = page.Locator(".sa-datatable-mobile-cards").First;
            await mobileCards.WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Visible });
            _ = (await mobileCards.IsVisibleAsync()).Should().BeTrue();

            bool desktopTableVisible = await page.Locator(".sa-datatable-table-container").First.IsVisibleAsync();
            _ = desktopTableVisible.Should().BeFalse();

            ILocator mobileCard = page.Locator("[data-twitch-redemption-card]").First;
            await mobileCard.WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Visible });

            ILocator completeButton = page.Locator("[data-mobile-twitch-redemption-complete]").First;
            ILocator refundButton = page.Locator("[data-mobile-twitch-redemption-refund]").First;
            await ResponsiveUiAssertions.AssertTouchTargetAtLeast44PxAsync(completeButton);
            await ResponsiveUiAssertions.AssertTouchTargetAtLeast44PxAsync(refundButton);

            await ResponsiveUiAssertions.AssertNoHorizontalOverflowAsync(page);
        }
    }

    /// <summary>
    /// Verifies that <c>/</c> (<c>Home.razor</c>) renders the <c>TwitchStatusWidget</c> <c>DynamicComponent</c> card
    /// inside <c>.sa-widget-grid</c> with live connected status and zero horizontal overflow.
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous browser verification.</returns>
    [Fact]
    [Trait("Category", "E2E")]
    [Trait("Member", "TwitchStatusWidget")]
    public async Task HomeDashboardRendersTwitchStatusWidgetInsideWidgetGrid()
    {
        IBrowserContext context = await this._fixture.CreateContextAsync(
            1440,
            900,
            authenticated: true);
        await using (context.ConfigureAwait(false))
        {
            IPage page = await context.NewPageAsync();

            await ResponsiveUiAssertions.NavigateAndWaitReadyAsync(
                page,
                this._fixture.BuildUri("/"),
                ".sa-widget-grid [data-twitch-status-widget='true']");

            ILocator widgetCard = page.Locator(".sa-widget-grid [data-dashboard-widget='twitch-status']");
            _ = (await widgetCard.IsVisibleAsync()).Should().BeTrue();
            _ = (await widgetCard.Locator("[data-twitch-widget-connected='true']").InnerTextAsync())
                .Trim().Should().Be("Connected");

            await ResponsiveUiAssertions.AssertNoHorizontalOverflowAsync(page);
        }
    }

    #endregion

    #region InteractiveResponsiveBehaviors

    /// <summary>
    /// Verifies that the <c>/commands</c> slide-over editor opens as a full-screen sheet on <c>390x844</c> with zero horizontal overflow.
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous browser verification.</returns>
    [Fact]
    [Trait("Category", "E2E")]
    [Trait("Member", "Commands")]
    public async Task CommandsSlideOverEditorOnMobileOpensFullScreenSheetWithZeroOverflow()
    {
        IBrowserContext context = await this._fixture.CreateContextAsync(
            390,
            844,
            hasTouch: true,
            authenticated: true);
        await using (context.ConfigureAwait(false))
        {
            IPage page = await context.NewPageAsync();

            await ResponsiveUiAssertions.NavigateAndWaitReadyAsync(
                page,
                this._fixture.BuildUri("/commands"),
                "[data-commands-filter-bar='true']");

            ILocator createButton = page.Locator("[data-create-command='true']");
            await createButton.WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Visible });
            await createButton.ClickAsync();

            ILocator drawer = page.Locator("[data-command-editor-drawer='true']");
            await drawer.WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Visible });

            LocatorBoundingBoxResult? drawerBox = await drawer.BoundingBoxAsync();
            _ = drawerBox.Should().NotBeNull();
            _ = drawerBox.Width.Should().BeApproximately(390.0f, 2.0f);
            _ = drawerBox.Height.Should().BeApproximately(844.0f, 2.0f);

            await ResponsiveUiAssertions.AssertNoHorizontalOverflowAsync(page);

            await page.Locator("[data-cmd-drawer-close='true']").ClickAsync();
            await drawer.WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Detached });
        }
    }

    /// <summary>
    /// Verifies that <c>/scripts</c> renders and operates the <c>&lt;textarea&gt;</c> code editor baseline cleanly on mobile and desktop viewports.
    /// </summary>
    /// <param name="width">The viewport width in CSS pixels.</param>
    /// <param name="height">The viewport height in CSS pixels.</param>
    /// <param name="hasTouch">Whether touch emulation is enabled.</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous browser verification.</returns>
    [Theory]
    [Trait("Category", "E2E")]
    [Trait("Member", "ScriptsEditor")]
    [InlineData(390, 844, true)]
    [InlineData(1440, 900, false)]
    public async Task ScriptsEditorOnMobileAndDesktopUsesTextareaBaselineCleanly(int width, int height, bool hasTouch)
    {
        IBrowserContext context = await this._fixture.CreateContextAsync(
            width,
            height,
            hasTouch: hasTouch,
            authenticated: true);
        await using (context.ConfigureAwait(false))
        {
            IPage page = await context.NewPageAsync();

            await ResponsiveUiAssertions.NavigateAndWaitReadyAsync(
                page,
                this._fixture.BuildUri("/scripts"),
                "[data-create-script='true']");

            await page.Locator("[data-create-script='true']").ClickAsync();

            ILocator modal = page.Locator("[data-script-editor-modal='true']");
            await modal.WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Visible });

            ILocator textarea = page.Locator("textarea.sa-code-textarea[data-script-code-editor='true']");
            await textarea.WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Visible });
            await textarea.FillAsync("$.say('responsive baseline');");

            LocatorBoundingBoxResult? box = await textarea.BoundingBoxAsync();
            _ = box.Should().NotBeNull();
            _ = box.Width.Should().BeGreaterThanOrEqualTo(200.0f);
            _ = (box.X + box.Width).Should().BeLessThanOrEqualTo(width + 1.0f);
            _ = box.Height.Should().BeGreaterThanOrEqualTo(100.0f);

            await ResponsiveUiAssertions.AssertNoHorizontalOverflowAsync(page);

            await page.Locator("[data-script-modal-close='true']").ClickAsync();
            await modal.WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Detached });
        }
    }

    /// <summary>
    /// Verifies that the context-sensitive <c>HelpDrawer</c> opens from the top-bar help button as a <c>100vw x 100dvh</c> sheet on <c>390x844</c>
    /// and a slide-over drawer on <c>1440x900</c> with zero horizontal overflow, and dismisses cleanly on <c>Escape</c>.
    /// </summary>
    /// <param name="width">The viewport width in CSS pixels.</param>
    /// <param name="height">The viewport height in CSS pixels.</param>
    /// <param name="hasTouch">Whether touch emulation is enabled.</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous browser verification.</returns>
    [Theory]
    [Trait("Category", "E2E")]
    [Trait("Member", "HelpDrawer")]
    [InlineData(390, 844, true)]
    [InlineData(1440, 900, false)]
    public async Task HelpDrawerOpensResponsiveSheetOrSlideOverWithZeroOverflowAndDismissesOnEscape(
        int width,
        int height,
        bool hasTouch)
    {
        IBrowserContext context = await this._fixture.CreateContextAsync(
            width,
            height,
            hasTouch: hasTouch,
            authenticated: true);
        await using (context.ConfigureAwait(false))
        {
            IPage page = await context.NewPageAsync();

            await ResponsiveUiAssertions.NavigateAndWaitReadyAsync(
                page,
                this._fixture.BuildUri("/workspace/settings"),
                "[data-ws-secrets-section='true']");

            ILocator helpButton = page.Locator("[data-help-toggle='true']");
            await helpButton.WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Visible });
            await helpButton.ClickAsync();

            ILocator drawer = page.Locator("#sa-help-drawer[data-help-drawer='true']");
            await drawer.WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Visible });

            LocatorBoundingBoxResult? drawerBox = await drawer.BoundingBoxAsync();
            _ = drawerBox.Should().NotBeNull();
            _ = drawerBox.Height.Should().BeApproximately(height, 2.0f);

            if (width <= 767)
            {
                _ = drawerBox.Width.Should().BeApproximately(width, 2.0f);
                _ = drawerBox.X.Should().BeApproximately(0.0f, 2.0f);
            }
            else
            {
                _ = drawerBox.Width.Should().BeInRange(320.0f, 600.0f);
                _ = (drawerBox.X + drawerBox.Width).Should().BeApproximately(width, 2.0f);
            }

            await ResponsiveUiAssertions.AssertNoHorizontalOverflowAsync(page);

            await page.Keyboard.PressAsync("Escape");
            await drawer.WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Detached });
        }
    }

    /// <summary>
    /// Verifies that <c>/workspace/settings</c> renders write-only secrets as masked bullets (<c>••••••••</c>)
    /// and never leaks the seeded plaintext secret anywhere in <c>document.documentElement.innerHTML</c>,
    /// and verifies <c>/audit-log</c> expands the Before/After JSON diff panel without horizontal overflow.
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous browser verification.</returns>
    [Fact]
    [Trait("Category", "E2E")]
    [Trait("Member", "WorkspaceSettings")]
    public async Task WorkspaceSettingsMasksSecretsWithoutPlaintextLeakAndAuditLogRendersDiffPanel()
    {
        IBrowserContext context = await this._fixture.CreateContextAsync(
            1440,
            900,
            authenticated: true);
        await using (context.ConfigureAwait(false))
        {
            IPage page = await context.NewPageAsync();

            await ResponsiveUiAssertions.NavigateAndWaitReadyAsync(
                page,
                this._fixture.BuildUri("/workspace/settings"),
                $"[data-secret-masked-value='{PlaywrightWebAppFixture.SeededSecretName}']");

            ILocator maskedCell = page.Locator($"[data-secret-masked-value='{PlaywrightWebAppFixture.SeededSecretName}']");
            string maskedText = await maskedCell.InnerTextAsync();
            _ = maskedText.Trim().Should().Be("••••••••");

            string html = await page.EvaluateAsync<string>("() => document.documentElement.innerHTML");
            _ = html.Should().NotContain(
                PlaywrightWebAppFixture.SeededSecretPlaintext,
                "write-only secrets must never leak plaintext values into DOM or Blazor circuit HTML");

            await ResponsiveUiAssertions.NavigateAndWaitReadyAsync(
                page,
                this._fixture.BuildUri("/audit-log"),
                "[data-audit-toggle-diff]");

            await page.Locator("[data-audit-toggle-diff]").First.ClickAsync();
            ILocator diffPanel = page.Locator("[data-audit-diff-panel]");
            await diffPanel.WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Visible });
            _ = (await page.Locator("[data-audit-diff-before='true']").IsVisibleAsync()).Should().BeTrue();
            _ = (await page.Locator("[data-audit-diff-after='true']").IsVisibleAsync()).Should().BeTrue();

            await ResponsiveUiAssertions.AssertNoHorizontalOverflowAsync(page);
        }
    }

    /// <summary>
    /// Verifies that <c>/polls</c> renders <c>PollChart</c> SVG graphics and its wrapping legend with zero horizontal overflow at <c>360x800</c> and <c>1440x900</c>.
    /// </summary>
    /// <param name="width">The viewport width in CSS pixels.</param>
    /// <param name="height">The viewport height in CSS pixels.</param>
    /// <param name="hasTouch">Whether touch emulation is enabled.</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous browser verification.</returns>
    [Theory]
    [Trait("Category", "E2E")]
    [Trait("Member", "PollChart")]
    [InlineData(360, 800, true)]
    [InlineData(1440, 900, false)]
    public async Task PollsOnMobileAndDesktopRendersPollChartSvgAndWrappingLegendWithZeroOverflow(int width, int height, bool hasTouch)
    {
        IBrowserContext context = await this._fixture.CreateContextAsync(
            width,
            height,
            hasTouch: hasTouch,
            authenticated: true);
        await using (context.ConfigureAwait(false))
        {
            IPage page = await context.NewPageAsync();

            await ResponsiveUiAssertions.NavigateAndWaitReadyAsync(
                page,
                this._fixture.BuildUri("/polls"),
                "[data-poll-results-chart='true']");

            ILocator resultsChartSvg = page.Locator("[data-poll-results-chart='true'] svg.sa-poll-chart-svg");
            await resultsChartSvg.WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Visible });
            _ = (await page.Locator("[data-poll-results-chart='true'] [data-poll-chart-slice]").CountAsync())
                .Should().BeGreaterThanOrEqualTo(2);

            ILocator legend = page.Locator("[data-poll-results-chart='true'] ul.sa-poll-chart-legend");
            await legend.WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Visible });

            LocatorBoundingBoxResult? svgBox = await resultsChartSvg.BoundingBoxAsync();
            LocatorBoundingBoxResult? legendBox = await legend.BoundingBoxAsync();
            _ = svgBox.Should().NotBeNull();
            _ = legendBox.Should().NotBeNull();
            _ = (svgBox.X + svgBox.Width).Should().BeLessThanOrEqualTo(width + 1.0f);
            _ = (legendBox.X + legendBox.Width).Should().BeLessThanOrEqualTo(width + 1.0f);

            string flexWrap = await legend.EvaluateAsync<string>("el => getComputedStyle(el).flexWrap");
            _ = flexWrap.Should().Be("wrap");

            await ResponsiveUiAssertions.AssertNoHorizontalOverflowAsync(page);
        }
    }

    /// <summary>
    /// Verifies that <c>/countdown-timers</c> start, pause, reset, and duration-adjustment companion controls
    /// render cleanly on smartphone viewports (<c>390x844</c> and <c>360x800</c>) with at least 44x44px touch targets
    /// and zero horizontal overflow.
    /// </summary>
    /// <param name="width">The smartphone viewport width in CSS pixels.</param>
    /// <param name="height">The smartphone viewport height in CSS pixels.</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous browser verification.</returns>
    [Theory]
    [Trait("Category", "E2E")]
    [Trait("Member", "CountdownTimers")]
    [InlineData(390, 844)]
    [InlineData(360, 800)]
    public async Task CountdownTimersOnPhoneRendersCompanionControlsWith44PxTouchTargetsAndZeroOverflow(int width, int height)
    {
        IBrowserContext context = await this._fixture.CreateContextAsync(
            width,
            height,
            hasTouch: true,
            authenticated: true);
        await using (context.ConfigureAwait(false))
        {
            IPage page = await context.NewPageAsync();

            await ResponsiveUiAssertions.NavigateAndWaitReadyAsync(
                page,
                this._fixture.BuildUri("/countdown-timers"),
                "[data-countdown-controls-card='true']");

            ILocator summaryCard = page.Locator("[data-countdown-summary-card='e2e-subathon']");
            await summaryCard.WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Visible });

            ILocator startButton = page.Locator("[data-countdown-control='start']");
            ILocator pauseButton = page.Locator("[data-countdown-control='pause']");
            ILocator resetButton = page.Locator("[data-countdown-control='reset']");
            ILocator add1MButton = page.Locator("[data-countdown-control='add-1m']");
            ILocator sub1MButton = page.Locator("[data-countdown-control='sub-1m']");
            ILocator add5MButton = page.Locator("[data-countdown-control='add-5m']");
            ILocator customIncreaseButton = page.Locator("[data-countdown-custom-increase='true']");
            ILocator customDecreaseButton = page.Locator("[data-countdown-custom-decrease='true']");

            await ResponsiveUiAssertions.AssertTouchTargetAtLeast44PxAsync(startButton);
            await ResponsiveUiAssertions.AssertTouchTargetAtLeast44PxAsync(pauseButton);
            await ResponsiveUiAssertions.AssertTouchTargetAtLeast44PxAsync(resetButton);
            await ResponsiveUiAssertions.AssertTouchTargetAtLeast44PxAsync(add1MButton);
            await ResponsiveUiAssertions.AssertTouchTargetAtLeast44PxAsync(sub1MButton);
            await ResponsiveUiAssertions.AssertTouchTargetAtLeast44PxAsync(add5MButton);
            await ResponsiveUiAssertions.AssertTouchTargetAtLeast44PxAsync(customIncreaseButton);
            await ResponsiveUiAssertions.AssertTouchTargetAtLeast44PxAsync(customDecreaseButton);

            await ResponsiveUiAssertions.AssertNoHorizontalOverflowAsync(page);

            // Exercise interactive start -> pause -> adjust -> reset lifecycle on phone viewport.
            await startButton.ClickAsync();
            IJSHandle runningBadgeHandle = await page.WaitForFunctionAsync(
                "() => { const el = document.querySelector('[data-countdown-detail-runstatus=\"true\"]'); return el !== null && el.textContent.trim() === 'Running'; }",
                null,
                new PageWaitForFunctionOptions { Timeout = 10000 });
            await runningBadgeHandle.DisposeAsync();

            await pauseButton.ClickAsync();
            IJSHandle pausedBadgeHandle = await page.WaitForFunctionAsync(
                "() => { const el = document.querySelector('[data-countdown-detail-runstatus=\"true\"]'); return el !== null && el.textContent.trim() === 'Paused'; }",
                null,
                new PageWaitForFunctionOptions { Timeout = 10000 });
            await pausedBadgeHandle.DisposeAsync();

            await add1MButton.ClickAsync();
            await resetButton.ClickAsync();
            await ResponsiveUiAssertions.AssertNoHorizontalOverflowAsync(page);
        }
    }

    #endregion

    #region SmallScreenGuard

    /// <summary>
    /// Verifies that <c>SmallScreenGuard</c> shows the soft-guard banner, &gt;=44x44px quick actions,
    /// zero horizontal overflow, and reveals the player when "Continue anyway" is clicked on phone viewports.
    /// </summary>
    /// <param name="width">The smartphone viewport width in CSS pixels.</param>
    /// <param name="height">The smartphone viewport height in CSS pixels.</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous browser test.</returns>
    [Theory]
    [Trait("Category", "E2E")]
    [Trait("Member", "SmallScreenGuard")]
    [InlineData(360, 800)]
    [InlineData(390, 844)]
    public async Task SmallScreenGuardOnMobileYtPlayerShowsBannerAndQuickActionsAndSupportsContinueAnyway(int width, int height)
    {
        IBrowserContext context = await this._fixture.CreateContextAsync(
            width,
            height,
            hasTouch: true,
            authenticated: true);
        await using (context.ConfigureAwait(false))
        {
            IPage page = await context.NewPageAsync();

            await ResponsiveUiAssertions.NavigateAndWaitReadyAsync(
                page,
                this._fixture.BuildUri("/ytplayer"),
                "[data-small-screen-guard='true']");

            string? minWidthAttr = await page.Locator("[data-small-screen-guard='true']")
                .GetAttributeAsync("data-min-width-px");
            _ = minWidthAttr.Should().Be("768");

            ILocator songsQuickLink = page.Locator("[data-small-screen-quick-actions='true'] [data-ytplayer-songs-link='true']");
            _ = (await songsQuickLink.IsVisibleAsync()).Should().BeTrue();
            await ResponsiveUiAssertions.AssertTouchTargetAtLeast44PxAsync(songsQuickLink);

            ILocator continueButton = page.Locator("[data-small-screen-continue='true']");
            await ResponsiveUiAssertions.AssertTouchTargetAtLeast44PxAsync(continueButton);
            await ResponsiveUiAssertions.AssertNoHorizontalOverflowAsync(page);

            await continueButton.ClickAsync();

            await page.Locator("[data-ytplayer-host='true']").WaitForAsync(new LocatorWaitForOptions
            {
                State = WaitForSelectorState.Visible,
            });

            _ = (await page.Locator("[data-small-screen-guard='true']").CountAsync()).Should().Be(0);
            await ResponsiveUiAssertions.AssertNoHorizontalOverflowAsync(page);
        }
    }

    /// <summary>
    /// Verifies that <c>SmallScreenGuard</c> does not obstruct <c>/ytplayer</c> at the exact <c>768x1024</c> boundary or on desktop viewports,
    /// and renders with zero horizontal overflow.
    /// </summary>
    /// <param name="width">The viewport width in CSS pixels.</param>
    /// <param name="height">The viewport height in CSS pixels.</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous browser test.</returns>
    [Theory]
    [Trait("Category", "E2E")]
    [Trait("Member", "SmallScreenGuard")]
    [InlineData(768, 1024)]
    [InlineData(1024, 768)]
    [InlineData(1440, 900)]
    public async Task SmallScreenGuardOnDesktopYtPlayerRendersUnobstructed(int width, int height)
    {
        IBrowserContext context = await this._fixture.CreateContextAsync(
            width,
            height,
            hasTouch: width < 1024,
            authenticated: true);
        await using (context.ConfigureAwait(false))
        {
            IPage page = await context.NewPageAsync();

            await ResponsiveUiAssertions.NavigateAndWaitReadyAsync(
                page,
                this._fixture.BuildUri("/ytplayer"),
                "[data-ytplayer-host='true']");

            _ = (await page.Locator("[data-small-screen-guard='true']").CountAsync()).Should().Be(0);
            await ResponsiveUiAssertions.AssertNoHorizontalOverflowAsync(page);
        }
    }

    #endregion

    #region RtlLayout

    /// <summary>
    /// Verifies that Arabic (<c>ar</c>) renders <c>&lt;html lang="ar" dir="rtl"&gt;</c>, mirrors the sidebar and drawer logically,
    /// and maintains zero horizontal overflow on <c>/permissions</c> and <c>/workspace/settings</c> at phone and desktop widths.
    /// </summary>
    /// <param name="width">The viewport width in CSS pixels.</param>
    /// <param name="height">The viewport height in CSS pixels.</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous browser test.</returns>
    [Theory]
    [Trait("Category", "E2E")]
    [Trait("Member", "UiCultureResolutionMiddleware")]
    [InlineData(390, 844)]
    [InlineData(1440, 900)]
    public async Task RtlArabicCultureOnAuthenticatedPagesRendersDirRtlWithZeroHorizontalOverflow(int width, int height)
    {
        if (width >= 1024)
        {
            IBrowserContext ltrContext = await this._fixture.CreateContextAsync(
                width,
                height,
                authenticated: true);
            await using (ltrContext.ConfigureAwait(false))
            {
                IPage ltrPage = await ltrContext.NewPageAsync();
                await ResponsiveUiAssertions.NavigateAndWaitReadyAsync(
                    ltrPage,
                    this._fixture.BuildUri("/permissions"),
                    "[data-permissions-mode='List']");

                LocatorBoundingBoxResult? ltrSidebarBox = await ltrPage.Locator("#sa-sidebar").BoundingBoxAsync();
                _ = ltrSidebarBox.Should().NotBeNull();
                float ltrMidpoint = ltrSidebarBox.X + (ltrSidebarBox.Width / 2.0f);
                _ = ltrMidpoint.Should().BeLessThan(width / 2.0f, "desktop #sa-sidebar should sit on the left half of the viewport in LTR mode");
            }
        }

        IBrowserContext context = await this._fixture.CreateContextAsync(
            width,
            height,
            hasTouch: width < 1024,
            culture: "ar",
            authenticated: true);
        await using (context.ConfigureAwait(false))
        {
            IPage page = await context.NewPageAsync();

            await ResponsiveUiAssertions.NavigateAndWaitReadyAsync(
                page,
                this._fixture.BuildUri("/permissions"),
                "[data-permissions-mode='List']");

            string? htmlLang = await page.Locator("html").GetAttributeAsync("lang");
            _ = htmlLang.Should().StartWith("ar");

            await ResponsiveUiAssertions.AssertRtlLogicalMirroringAsync(
                page,
                expectDesktopSidebarMirroring: width >= 1024);
            await ResponsiveUiAssertions.AssertNoHorizontalOverflowAsync(page);

            if (width < 1024)
            {
                ILocator toggleButton = page.Locator("[data-mobile-nav-toggle='true']");
                await toggleButton.WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Visible });
                await toggleButton.ClickAsync();

                ILocator drawer = page.Locator("#sa-sidebar.sa-sidebar-open");
                await drawer.WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Visible });
                await ResponsiveUiAssertions.WaitForLayoutSettledAsync(page);

                LocatorBoundingBoxResult? drawerBox = await drawer.BoundingBoxAsync();
                _ = drawerBox.Should().NotBeNull();
                float drawerMidpoint = drawerBox.X + (drawerBox.Width / 2.0f);
                _ = drawerMidpoint.Should().BeGreaterThan(width / 2.0f, "mobile RTL navigation drawer must dock to the right edge");
                await ResponsiveUiAssertions.AssertNoHorizontalOverflowAsync(page);

                await page.Keyboard.PressAsync("Escape");
                await drawer.WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Detached });
            }

            await ResponsiveUiAssertions.NavigateAndWaitReadyAsync(
                page,
                this._fixture.BuildUri("/workspace/settings"),
                "[data-ws-secrets-section='true']");

            await ResponsiveUiAssertions.AssertRtlLogicalMirroringAsync(
                page,
                expectDesktopSidebarMirroring: width >= 1024);
            await ResponsiveUiAssertions.AssertNoHorizontalOverflowAsync(page);
        }
    }

    #endregion

    #region PublicViewerPortal

    /// <summary>
    /// Verifies that all Public Viewer Portal routes render without desktop admin sidebar chrome and with zero horizontal overflow
    /// across anonymous and signed-in viewer contexts on all six canonical viewports.
    /// </summary>
    /// <param name="hasTouch">Whether to sweep the touch viewports or the desktop viewports.</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous browser sweep.</returns>
    [Theory]
    [Trait("Category", "E2E")]
    [Trait("Member", "PublicPortalLayout")]
    [InlineData(true)]
    [InlineData(false)]
    public async Task PublicViewerPortalRoutesAcrossResponsiveViewportsHaveZeroOverflowAndNoAdminSidebar(bool hasTouch)
    {
        string slug = this._fixture.WorkspaceSlug;
        ViewportSize[] viewports = hasTouch ? _touchViewports : _desktopViewports;

        IBrowserContext anonymousContext = await this._fixture.CreateViewerContextAsync(
            viewports[0].Width,
            viewports[0].Height,
            hasTouch: hasTouch,
            signedInViewer: false);
        await using (anonymousContext.ConfigureAwait(false))
        {
            await this.AssertPublicPortalRouteSweepAsync(
                anonymousContext,
                slug,
                _publicPortalAnonymousRoutes,
                viewports);
        }

        IBrowserContext signedInContext = await this._fixture.CreateViewerContextAsync(
            viewports[0].Width,
            viewports[0].Height,
            hasTouch: hasTouch,
            signedInViewer: true);
        await using (signedInContext.ConfigureAwait(false))
        {
            await this.AssertPublicPortalRouteSweepAsync(
                signedInContext,
                slug,
                _publicPortalSignedInRoutes,
                viewports);
        }
    }

    /// <summary>
    /// Verifies that primary Public Viewer Portal navigation, preference, and action controls satisfy the 44x44 CSS pixel
    /// touch-target minimum on smartphone viewports (<c>360x800</c> and <c>390x844</c>).
    /// </summary>
    /// <param name="width">The smartphone viewport width in CSS pixels.</param>
    /// <param name="height">The smartphone viewport height in CSS pixels.</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous browser verification.</returns>
    [Theory]
    [Trait("Category", "E2E")]
    [Trait("Member", "PublicPortalLayout")]
    [InlineData(360, 800)]
    [InlineData(390, 844)]
    public async Task PublicViewerPortalOnPhoneEnforces44PxTouchTargets(int width, int height)
    {
        string slug = this._fixture.WorkspaceSlug;

        IBrowserContext anonymousContext = await this._fixture.CreateViewerContextAsync(
            width,
            height,
            hasTouch: true,
            signedInViewer: false);
        await using (anonymousContext.ConfigureAwait(false))
        {
            IPage page = await anonymousContext.NewPageAsync();
            try
            {
                await ResponsiveUiAssertions.NavigateAndWaitReadyAsync(
                    page,
                    this._fixture.BuildUri($"/c/{slug}/commands"),
                    "[data-portal-commands-page='true']");

                await ResponsiveUiAssertions.AssertTouchTargetAtLeast44PxAsync(page.Locator("#sa-portal-theme-select"));
                await ResponsiveUiAssertions.AssertTouchTargetAtLeast44PxAsync(page.Locator("#sa-portal-culture-select"));

                ILocator navItems = page.Locator("[data-portal-nav-item]");
                int navCount = await navItems.CountAsync();
                _ = navCount.Should().BeGreaterThan(0, "portal navigation should render enabled links");
                for (int index = 0; index < navCount; index++)
                {
                    await ResponsiveUiAssertions.AssertTouchTargetAtLeast44PxAsync(navItems.Nth(index));
                }

                await AssertVisibleTouchTargetsAsync(page, "[data-portal-signin-platform]");
                await ResponsiveUiAssertions.AssertNoHorizontalOverflowAsync(page);

                await ResponsiveUiAssertions.NavigateAndWaitReadyAsync(
                    page,
                    this._fixture.BuildUri($"/c/{slug}/polls"),
                    "[data-portal-polls-page='true']");
                await AssertVisibleTouchTargetsAsync(page, "[data-portal-poll-signin]");
                await ResponsiveUiAssertions.AssertNoHorizontalOverflowAsync(page);

                await ResponsiveUiAssertions.NavigateAndWaitReadyAsync(
                    page,
                    this._fixture.BuildUri($"/c/{slug}/queue"),
                    "[data-portal-queue-page='true']");
                await AssertVisibleTouchTargetsAsync(page, "[data-portal-queue-signin]");
                await ResponsiveUiAssertions.AssertNoHorizontalOverflowAsync(page);
            }
            finally
            {
                await page.CloseAsync();
            }
        }

        IBrowserContext signedInContext = await this._fixture.CreateViewerContextAsync(
            width,
            height,
            hasTouch: true,
            signedInViewer: true);
        await using (signedInContext.ConfigureAwait(false))
        {
            IPage page = await signedInContext.NewPageAsync();
            try
            {
                await ResponsiveUiAssertions.NavigateAndWaitReadyAsync(
                    page,
                    this._fixture.BuildUri($"/c/{slug}/polls"),
                    "[data-portal-polls-page='true']");

                await ResponsiveUiAssertions.AssertTouchTargetAtLeast44PxAsync(page.Locator("[data-portal-profile-link='true']"));
                await ResponsiveUiAssertions.AssertTouchTargetAtLeast44PxAsync(page.Locator("[data-portal-signout-btn='true']"));
                await AssertVisibleTouchTargetsAsync(page, "[data-poll-vote-submit]");
                await ResponsiveUiAssertions.AssertNoHorizontalOverflowAsync(page);

                await ResponsiveUiAssertions.NavigateAndWaitReadyAsync(
                    page,
                    this._fixture.BuildUri($"/c/{slug}/queue"),
                    "[data-portal-queue-page='true']");
                await AssertVisibleTouchTargetsAsync(page, "[data-queue-join-submit], [data-queue-leave-submit]");
                await ResponsiveUiAssertions.AssertNoHorizontalOverflowAsync(page);

                await ResponsiveUiAssertions.NavigateAndWaitReadyAsync(
                    page,
                    this._fixture.BuildUri($"/c/{slug}/profile"),
                    "[data-portal-profile-balance-section='true']");
                await AssertVisibleTouchTargetsAsync(page, "[data-profile-connect], [data-profile-disconnect-mobile]");
                await ResponsiveUiAssertions.AssertNoHorizontalOverflowAsync(page);
            }
            finally
            {
                await page.CloseAsync();
            }
        }
    }

    /// <summary>
    /// Verifies that <c>/c/{slug}/polls</c> renders <c>PollChart</c> SVG graphics and a wrapping legend
    /// cleanly at <c>360x800</c> and <c>1440x900</c> with zero horizontal overflow.
    /// </summary>
    /// <param name="width">The viewport width in CSS pixels.</param>
    /// <param name="height">The viewport height in CSS pixels.</param>
    /// <param name="hasTouch">Whether touch emulation is enabled.</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous browser verification.</returns>
    [Theory]
    [Trait("Category", "E2E")]
    [Trait("Member", "PublicPolls")]
    [InlineData(360, 800, true)]
    [InlineData(1440, 900, false)]
    public async Task PublicPortalPollsOnMobileAndDesktopRendersPollChartSvgAndWrappingLegendWithZeroOverflow(
        int width,
        int height,
        bool hasTouch)
    {
        IBrowserContext context = await this._fixture.CreateViewerContextAsync(
            width,
            height,
            hasTouch: hasTouch,
            signedInViewer: false);
        await using (context.ConfigureAwait(false))
        {
            IPage page = await context.NewPageAsync();
            string path = $"/c/{this._fixture.WorkspaceSlug}/polls";

            await ResponsiveUiAssertions.NavigateAndWaitReadyAsync(
                page,
                this._fixture.BuildUri(path),
                "[data-poll-chart='true']");

            ILocator chartSvg = page.Locator("[data-poll-chart='true'] svg.sa-poll-chart-svg").First;
            await chartSvg.WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Visible });
            _ = (await page.Locator("[data-poll-chart='true'] [data-poll-chart-slice]").CountAsync())
                .Should().BeGreaterThanOrEqualTo(2);

            ILocator legend = page.Locator("[data-poll-chart='true'] ul.sa-poll-chart-legend").First;
            await legend.WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Visible });

            LocatorBoundingBoxResult? svgBox = await chartSvg.BoundingBoxAsync();
            LocatorBoundingBoxResult? legendBox = await legend.BoundingBoxAsync();
            _ = svgBox.Should().NotBeNull();
            _ = legendBox.Should().NotBeNull();
            _ = (svgBox.X + svgBox.Width).Should().BeLessThanOrEqualTo(width + 1.0f);
            _ = (legendBox.X + legendBox.Width).Should().BeLessThanOrEqualTo(width + 1.0f);

            string flexWrap = await legend.EvaluateAsync<string>("el => getComputedStyle(el).flexWrap");
            _ = flexWrap.Should().Be("wrap");

            await ResponsiveUiAssertions.AssertNoHorizontalOverflowAsync(page);
        }
    }

    /// <summary>
    /// Verifies that the portal language switcher (<c>/culture/set</c>) switches to Arabic (<c>ar</c>)
    /// and renders <c>&lt;html lang="ar" dir="rtl"&gt;</c> with zero horizontal overflow on mobile and desktop viewports.
    /// </summary>
    /// <param name="width">The viewport width in CSS pixels.</param>
    /// <param name="height">The viewport height in CSS pixels.</param>
    /// <param name="hasTouch">Whether touch emulation is enabled.</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous browser verification.</returns>
    [Theory]
    [Trait("Category", "E2E")]
    [Trait("Member", "PublicPortalLayout")]
    [InlineData(390, 844, true)]
    [InlineData(1440, 900, false)]
    public async Task PublicPortalCultureSwitcherSwitchesToArabicRtlWithZeroHorizontalOverflow(
        int width,
        int height,
        bool hasTouch)
    {
        IBrowserContext context = await this._fixture.CreateViewerContextAsync(
            width,
            height,
            hasTouch: hasTouch,
            signedInViewer: false);
        await using (context.ConfigureAwait(false))
        {
            IPage page = await context.NewPageAsync();
            string pollsPath = $"/c/{this._fixture.WorkspaceSlug}/polls";

            await ResponsiveUiAssertions.NavigateAndWaitReadyAsync(
                page,
                this._fixture.BuildUri(pollsPath),
                "[data-portal-culture-switcher='true']");

            ILocator cultureForm = page.Locator("form[data-portal-culture-switcher='true']");
            string? formAction = await cultureForm.GetAttributeAsync("action");
            _ = formAction.Should().Be("/culture/set");

            string switchPath = $"/culture/set?culture=ar&returnUrl={Uri.EscapeDataString(pollsPath)}";
            await ResponsiveUiAssertions.NavigateAndWaitReadyAsync(
                page,
                this._fixture.BuildUri(switchPath),
                "[data-portal-polls-page='true']");

            string? htmlLang = await page.Locator("html").GetAttributeAsync("lang");
            _ = htmlLang.Should().StartWith("ar");

            await ResponsiveUiAssertions.AssertRtlLogicalMirroringAsync(page);
            await ResponsiveUiAssertions.AssertNoHorizontalOverflowAsync(page);
        }
    }

    /// <summary>
    /// Checks every currently visible element matching <paramref name="selector"/> meets the 44x44 CSS pixel touch-target minimum.
    /// </summary>
    /// <param name="page">The active Playwright page.</param>
    /// <param name="selector">The CSS selector identifying optional or repeated primary controls.</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous touch-target verification.</returns>
    private static async Task AssertVisibleTouchTargetsAsync(IPage page, string selector)
    {
        ILocator controls = page.Locator(selector);
        int count = await controls.CountAsync().ConfigureAwait(false);
        for (int index = 0; index < count; index++)
        {
            ILocator item = controls.Nth(index);
            if (await item.IsVisibleAsync().ConfigureAwait(false))
            {
                await ResponsiveUiAssertions.AssertTouchTargetAtLeast44PxAsync(item).ConfigureAwait(false);
            }
        }
    }

    /// <summary>
    /// Navigates each Public Viewer Portal route inside <paramref name="context"/> and asserts zero admin sidebar chrome,
    /// active portal shell, mobile card visibility on narrow phone widths, and zero horizontal overflow across <paramref name="viewports"/>.
    /// </summary>
    /// <param name="context">The browser context to sweep.</param>
    /// <param name="slug">The seeded workspace URL slug.</param>
    /// <param name="routes">The ordered portal route suffixes and readiness selectors.</param>
    /// <param name="viewports">The ordered viewport sizes to verify per route.</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous route sweep.</returns>
    private async Task AssertPublicPortalRouteSweepAsync(
        IBrowserContext context,
        string slug,
        (string Suffix, string ReadySelector)[] routes,
        ViewportSize[] viewports)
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

                _ = (await page.Locator(".sa-sidebar-region").CountAsync().ConfigureAwait(false))
                    .Should().Be(0, $"public portal route '{path}' must not render desktop admin sidebar chrome");
                _ = (await page.Locator("[data-portal-shell='true']").CountAsync().ConfigureAwait(false))
                    .Should().Be(1, $"public portal route '{path}' must render the portal shell");

                for (int index = 0; index < viewports.Length; index++)
                {
                    ViewportSize viewport = viewports[index];
                    if (index > 0)
                    {
                        await page.SetViewportSizeAsync(viewport.Width, viewport.Height).ConfigureAwait(false);
                        await ResponsiveUiAssertions.WaitForLayoutSettledAsync(page).ConfigureAwait(false);
                    }

                    if (viewport.Width <= 390 && string.Equals(suffix, "commands", StringComparison.Ordinal))
                    {
                        ILocator mobileCards = page.Locator(".sa-datatable-mobile-cards").First;
                        await mobileCards.WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Visible }).ConfigureAwait(false);
                        _ = (await mobileCards.IsVisibleAsync().ConfigureAwait(false)).Should().BeTrue();
                    }

                    await ResponsiveUiAssertions.AssertNoHorizontalOverflowAsync(page).ConfigureAwait(false);
                }
            }
            finally
            {
                await page.CloseAsync().ConfigureAwait(false);
            }
        }
    }

    /// <summary>
    /// Verifies that <c>/workspace/migration</c> collapses the stepper and AST diff into compact/tabbed layouts
    /// below 768 px / 1024 px with zero horizontal overflow, and restores the full stepper and side-by-side
    /// 2-column AST diff at 1024 px and 1440 px using an offline pasted Nightbot JSON preview.
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous browser verification.</returns>
    [Fact]
    [Trait("Category", "E2E")]
    [Trait("Member", "MigrationWizard")]
    public async Task MigrationWizardAcrossResponsiveViewportsAdaptsStepperAndAstDiffWithoutHorizontalOverflow()
    {
        const string sampleNightbotJson = """
            {
              "commands": [
                {
                  "name": "!shoutout",
                  "message": "Check out $(touser) streaming https://example.com/very/long/path/segment/for/responsive/wrapping/verification",
                  "userLevel": "moderator",
                  "coolDown": 10
                }
              ]
            }
            """;

        IBrowserContext context = await this._fixture.CreateContextAsync(
            width: 390,
            height: 844,
            hasTouch: true,
            authenticated: true);
        await using (context.ConfigureAwait(false))
        {
            IPage page = await context.NewPageAsync();
            try
            {
                await ResponsiveUiAssertions.NavigateAndWaitReadyAsync(
                    page,
                    this._fixture.BuildUri("/workspace/migration"),
                    "[data-migration-source-section='true']");

                _ = await page.Locator("[data-migration-source-select='true']").SelectOptionAsync("Nightbot");
                await page.Locator("[data-migration-raw-payload='true']").FillAsync(sampleNightbotJson);
                await page.Locator("[data-migration-preview-btn='true']").ClickAsync();

                ILocator reviewSection = page.Locator("[data-migration-review-section='true']");
                await reviewSection.WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Visible });

                ILocator compactStepper = page.Locator("[data-migration-step-compact='true']");
                ILocator fullStepper = page.Locator(".sa-migration-stepper-full");
                ILocator diffTabs = page.Locator("[data-migration-diff-tabs='true']");
                ILocator conflictSelect = page.Locator("[data-migration-conflict-select='true']");
                ILocator originalPane = page.Locator("[data-migration-diff-pane='original']").First;
                ILocator convertedPane = page.Locator("[data-migration-diff-pane='converted']").First;

                // 390x844 phone
                _ = (await compactStepper.IsVisibleAsync()).Should().BeTrue();
                _ = (await compactStepper.InnerTextAsync()).Should().Contain("Step 2 of 4");
                _ = (await fullStepper.IsVisibleAsync()).Should().BeFalse();
                _ = (await conflictSelect.IsVisibleAsync()).Should().BeTrue();
                _ = (await diffTabs.IsVisibleAsync()).Should().BeTrue();
                _ = (await originalPane.IsVisibleAsync()).Should().BeTrue();
                _ = (await convertedPane.IsVisibleAsync()).Should().BeFalse();
                await page.Locator("[data-migration-diff-tab='converted']").ClickAsync();
                await convertedPane.WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Visible });
                await originalPane.WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Hidden });
                _ = (await convertedPane.IsVisibleAsync()).Should().BeTrue();
                _ = (await originalPane.IsVisibleAsync()).Should().BeFalse();
                await ResponsiveUiAssertions.AssertNoHorizontalOverflowAsync(page);

                // 360x800 narrow phone
                await page.SetViewportSizeAsync(360, 800);
                _ = (await compactStepper.IsVisibleAsync()).Should().BeTrue();
                _ = (await fullStepper.IsVisibleAsync()).Should().BeFalse();
                _ = (await diffTabs.IsVisibleAsync()).Should().BeTrue();
                await ResponsiveUiAssertions.AssertNoHorizontalOverflowAsync(page);

                // 1024x768 desktop boundary (side-by-side 2-column AST diff)
                await page.SetViewportSizeAsync(1024, 768);
                await fullStepper.WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Visible });
                await originalPane.WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Visible });
                _ = (await compactStepper.IsVisibleAsync()).Should().BeFalse();
                _ = (await fullStepper.IsVisibleAsync()).Should().BeTrue();
                _ = (await diffTabs.IsVisibleAsync()).Should().BeFalse();
                _ = (await originalPane.IsVisibleAsync()).Should().BeTrue();
                _ = (await convertedPane.IsVisibleAsync()).Should().BeTrue();
                LocatorBoundingBoxResult? origBox1024 = await originalPane.BoundingBoxAsync();
                LocatorBoundingBoxResult? convBox1024 = await convertedPane.BoundingBoxAsync();
                _ = origBox1024.Should().NotBeNull();
                _ = convBox1024.Should().NotBeNull();
                _ = convBox1024.X.Should().BeGreaterThan(origBox1024.X + (origBox1024.Width * 0.5f));
                _ = Math.Abs(convBox1024.Y - origBox1024.Y).Should().BeLessThan(8f);
                await ResponsiveUiAssertions.AssertNoHorizontalOverflowAsync(page);

                // 1440x900 desktop
                await page.SetViewportSizeAsync(1440, 900);
                _ = (await compactStepper.IsVisibleAsync()).Should().BeFalse();
                _ = (await fullStepper.IsVisibleAsync()).Should().BeTrue();
                _ = (await diffTabs.IsVisibleAsync()).Should().BeFalse();
                _ = (await originalPane.IsVisibleAsync()).Should().BeTrue();
                _ = (await convertedPane.IsVisibleAsync()).Should().BeTrue();
                await ResponsiveUiAssertions.AssertNoHorizontalOverflowAsync(page);
            }
            finally
            {
                await page.CloseAsync();
            }
        }
    }

    #endregion
}
