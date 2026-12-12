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
    /// Supplies the matrix of routes, authentication requirements, optional readiness selectors, and canonical viewports for horizontal overflow verification.
    /// </summary>
    /// <returns>Test cases combining each audited route with every canonical viewport size.</returns>
    public static TheoryData<string, bool, string?, int, int> GetViewportOverflowMatrix()
    {
        TheoryData<string, bool, string?, int, int> data = [];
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

        foreach ((string path, bool authenticated, string? readySelector) in routes)
        {
            foreach (ViewportSize viewport in ResponsiveUiAssertions.CanonicalViewports)
            {
                data.Add(path, authenticated, readySelector, viewport.Width, viewport.Height);
            }
        }

        return data;
    }

    /// <summary>
    /// Verifies that every core public and authenticated route renders with zero horizontal overflow across all canonical viewports.
    /// </summary>
    /// <param name="path">The target route path.</param>
    /// <param name="authenticated">Whether the browser context is authenticated.</param>
    /// <param name="readySelector">Optional readiness selector to wait for before measuring.</param>
    /// <param name="width">The viewport width in CSS pixels.</param>
    /// <param name="height">The viewport height in CSS pixels.</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous browser assertion.</returns>
    [Theory]
    [Trait("Category", "E2E")]
    [Trait("Member", "MainLayout")]
    [MemberData(nameof(GetViewportOverflowMatrix))]
    public async Task PagesAcrossCanonicalViewportsHaveZeroHorizontalOverflow(
        string path,
        bool authenticated,
        string? readySelector,
        int width,
        int height)
    {
        IBrowserContext context = await this._fixture.CreateContextAsync(
            width,
            height,
            authenticated: authenticated);
        await using (context.ConfigureAwait(false))
        {
            IPage page = await context.NewPageAsync();

            await ResponsiveUiAssertions.NavigateAndWaitReadyAsync(
                page,
                this._fixture.BuildUri(path),
                readySelector);

            await ResponsiveUiAssertions.AssertNoHorizontalOverflowAsync(page);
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

            // Verify initial focus is placed inside #sa-sidebar and Tab cycles within #sa-sidebar.
            bool focusInsideSidebar = await page.EvaluateAsync<bool>(
                "() => { const sidebar = document.getElementById('sa-sidebar'); return sidebar !== null && sidebar.contains(document.activeElement); }");
            _ = focusInsideSidebar.Should().BeTrue("opening the drawer should activate the focus trap inside #sa-sidebar");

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

    #endregion

    #region SmallScreenGuard

    /// <summary>
    /// Verifies that <c>SmallScreenGuard</c> shows the soft-guard banner and quick actions on phone viewports
    /// and reveals the player when "Continue anyway" is clicked.
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous browser test.</returns>
    [Fact]
    [Trait("Category", "E2E")]
    [Trait("Member", "SmallScreenGuard")]
    public async Task SmallScreenGuardOnMobileYtPlayerShowsBannerAndQuickActionsAndSupportsContinueAnyway()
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
                this._fixture.BuildUri("/ytplayer"),
                "[data-small-screen-guard='true']");

            _ = (await page.Locator("[data-small-screen-quick-actions='true'] [data-ytplayer-songs-link='true']")
                .IsVisibleAsync()).Should().BeTrue();

            ILocator continueButton = page.Locator("[data-small-screen-continue='true']");
            await ResponsiveUiAssertions.AssertTouchTargetAtLeast44PxAsync(continueButton);
            await continueButton.ClickAsync();

            await page.Locator("[data-ytplayer-host='true']").WaitForAsync(new LocatorWaitForOptions
            {
                State = WaitForSelectorState.Visible,
            });

            _ = (await page.Locator("[data-small-screen-guard='true']").CountAsync()).Should().Be(0);
        }
    }

    /// <summary>
    /// Verifies that <c>SmallScreenGuard</c> does not obstruct <c>/ytplayer</c> on desktop viewports.
    /// </summary>
    /// <param name="width">The viewport width in CSS pixels.</param>
    /// <param name="height">The viewport height in CSS pixels.</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous browser test.</returns>
    [Theory]
    [Trait("Category", "E2E")]
    [Trait("Member", "SmallScreenGuard")]
    [InlineData(1024, 768)]
    [InlineData(1440, 900)]
    public async Task SmallScreenGuardOnDesktopYtPlayerRendersUnobstructed(int width, int height)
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
                this._fixture.BuildUri("/ytplayer"),
                "[data-ytplayer-host='true']");

            _ = (await page.Locator("[data-small-screen-guard='true']").CountAsync()).Should().Be(0);
        }
    }

    #endregion

    #region RtlLayout

    /// <summary>
    /// Verifies that Arabic (<c>ar</c>) renders <c>&lt;html lang="ar" dir="rtl"&gt;</c> with zero horizontal overflow at phone and desktop widths.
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
        IBrowserContext context = await this._fixture.CreateContextAsync(
            width,
            height,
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
            string? htmlDir = await page.Locator("html").GetAttributeAsync("dir");

            _ = htmlLang.Should().StartWith("ar");
            _ = htmlDir.Should().Be("rtl");

            await ResponsiveUiAssertions.AssertNoHorizontalOverflowAsync(page);
        }
    }

    #endregion
}
