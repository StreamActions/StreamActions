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

using Microsoft.Extensions.DependencyInjection;
using StreamActions.Web.E2E.Tests.Infrastructure;
using StreamActions.Web.Overlays;

namespace StreamActions.Web.E2E.Tests;

/// <summary>
/// Headless Playwright and Deque AxeCore E2E tests for <c>/overlays</c>, <c>/overlays/editor/{id}</c>,
/// <c>/overlays/media</c>, upgraded <c>PanicBar</c> / <c>LiveQueueDrawer</c>, and the standalone <c>/overlay/{id}</c> renderer.
/// </summary>
[Collection(E2ECollection.Name)]
public sealed class OverlayStudioAndRendererE2ETests
{
    /// <summary>
    /// Shared Kestrel server and Playwright browser fixture.
    /// </summary>
    private readonly PlaywrightWebAppFixture _fixture;

    /// <summary>
    /// Initializes a new instance of the <see cref="OverlayStudioAndRendererE2ETests"/> class.
    /// </summary>
    /// <param name="fixture">The shared E2E fixture.</param>
    public OverlayStudioAndRendererE2ETests(PlaywrightWebAppFixture fixture)
    {
        ArgumentNullException.ThrowIfNull(fixture);
        this._fixture = fixture;
    }

    #region SmallScreenGuard

    /// <summary>
    /// Verifies that <c>/overlays/editor/{id}</c> shows <c>SmallScreenGuard</c> with <c>MinWidthPx=1024</c>,
    /// touch-friendly quick actions, and a working "Continue anyway" button on phone and portrait-tablet viewports.
    /// </summary>
    /// <param name="width">Viewport width in CSS pixels.</param>
    /// <param name="height">Viewport height in CSS pixels.</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous browser test.</returns>
    [Theory]
    [Trait("Category", "E2E")]
    [Trait("Member", "SmallScreenGuard")]
    [InlineData(360, 800)]
    [InlineData(390, 844)]
    [InlineData(768, 1024)]
    public async Task OverlayEditorMobileAndPortraitTabletShowsSmallScreenGuardAndSupportsContinueAnyway(int width, int height)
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
                this._fixture.BuildUri($"/overlays/editor/{this._fixture.SeededOverlay.Id:D}"),
                "[data-small-screen-guard='true']");

            string? minWidthAttr = await page.Locator("[data-small-screen-guard='true']")
                .GetAttributeAsync("data-min-width-px")
;
            _ = minWidthAttr.Should().Be("1024");

            ILocator quickBack = page.Locator("[data-small-screen-quick-actions='true'] [data-editor-quick-back='true']");
            ILocator quickPause = page.Locator("[data-small-screen-quick-actions='true'] [data-editor-quick-pause='true']");
            ILocator continueButton = page.Locator("[data-small-screen-continue='true']");

            await ResponsiveUiAssertions.AssertTouchTargetAtLeast44PxAsync(quickBack);
            await ResponsiveUiAssertions.AssertTouchTargetAtLeast44PxAsync(quickPause);
            await ResponsiveUiAssertions.AssertTouchTargetAtLeast44PxAsync(continueButton);
            await ResponsiveUiAssertions.AssertNoHorizontalOverflowAsync(page);

            await continueButton.ClickAsync();
            await page.Locator("[data-overlay-editor-studio='true']").WaitForAsync(new LocatorWaitForOptions
            {
                State = WaitForSelectorState.Visible,
            });

            _ = (await page.Locator("[data-small-screen-guard='true']").CountAsync()).Should().Be(0);
            await ResponsiveUiAssertions.AssertNoHorizontalOverflowAsync(page);
        }
    }

    /// <summary>
    /// Verifies that <c>/overlays/editor/{id}</c> renders unobstructed at <c>1024x768</c> and <c>1440x900</c>
    /// and mounts a strictly sandboxed preview <c>&lt;iframe sandbox="allow-scripts"&gt;</c>.
    /// </summary>
    /// <param name="width">Viewport width in CSS pixels.</param>
    /// <param name="height">Viewport height in CSS pixels.</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous browser test.</returns>
    [Theory]
    [Trait("Category", "E2E")]
    [Trait("Member", "OverlayEditor")]
    [InlineData(1024, 768)]
    [InlineData(1440, 900)]
    public async Task OverlayEditorLandscapeTabletAndDesktopRendersStudioAndSandboxedPreview(int width, int height)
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
                this._fixture.BuildUri($"/overlays/editor/{this._fixture.SeededOverlay.Id:D}"),
                "[data-overlay-editor-studio='true'][data-overlay-studio-interactive='true']");

            _ = (await page.Locator("[data-small-screen-guard='true']").CountAsync()).Should().Be(0);
            _ = (await page.Locator("[data-editor-add-component]").CountAsync()).Should().BeGreaterThanOrEqualTo(18);
            await ResponsiveUiAssertions.AssertNoHorizontalOverflowAsync(page);

            await page.Locator("[data-editor-test-preview='true']").ClickAsync();
            ILocator iframe = page.Locator("[data-editor-preview-iframe='true']");
            await iframe.WaitForAsync(new LocatorWaitForOptions
            {
                State = WaitForSelectorState.Visible,
            });

            string? sandboxAttr = await iframe.GetAttributeAsync("sandbox");
            _ = sandboxAttr.Should().Be("allow-scripts");
            _ = sandboxAttr.Should().NotContain("allow-same-origin");
        }
    }

    #endregion

    #region OverlaysAndQueueDrawer

    /// <summary>
    /// Verifies <c>/overlays</c>, the mobile/desktop Panic Bar, and the upgraded <c>LiveQueueDrawer</c>
    /// (<c>100vw x 100dvh</c> sheet on phone vs slide-over drawer on desktop, tabs, touch targets, and zero horizontal overflow).
    /// </summary>
    /// <param name="width">Viewport width in CSS pixels.</param>
    /// <param name="height">Viewport height in CSS pixels.</param>
    /// <param name="isMobileSheet">Whether the viewport uses the full-viewport <c>100vw</c> mobile sheet.</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous browser test.</returns>
    [Theory]
    [Trait("Category", "E2E")]
    [Trait("Member", "Overlays")]
    [InlineData(360, 800, true)]
    [InlineData(390, 844, true)]
    [InlineData(768, 1024, false)]
    [InlineData(1024, 768, false)]
    [InlineData(1440, 900, false)]
    [InlineData(1920, 1080, false)]
    public async Task OverlaysAndLiveQueueDrawerRespondAcrossViewportsWithZeroOverflow(int width, int height, bool isMobileSheet)
    {
        IBrowserContext context = await this._fixture.CreateContextAsync(
            width,
            height,
            hasTouch: isMobileSheet,
            authenticated: true);
        await using (context.ConfigureAwait(false))
        {
            IPage page = await context.NewPageAsync();

            await ResponsiveUiAssertions.NavigateAndWaitReadyAsync(
                page,
                this._fixture.BuildUri("/overlays"),
                "[data-overlays-panic-strip='true']");

            _ = (await page.Locator($"[data-overlay-card='{this._fixture.SeededOverlay.Id}']").IsVisibleAsync()).Should().BeTrue();
            _ = (await page.Locator($"[data-overlay-renderers='{this._fixture.SeededOverlay.Id}']").IsVisibleAsync()).Should().BeTrue();
            _ = (await page.Locator("[data-overlays-pause-reason='BurstShield']").IsVisibleAsync()).Should().BeTrue();
            _ = (await page.Locator("[data-overlays-pending-review]").IsVisibleAsync()).Should().BeTrue();
            _ = (await page.Locator("[data-overlays-held-moderation]").IsVisibleAsync()).Should().BeTrue();

            await ResponsiveUiAssertions.AssertTouchTargetAtLeast44PxAsync(page.Locator("[data-overlays-open-queue='true']"));
            await ResponsiveUiAssertions.AssertTouchTargetAtLeast44PxAsync(page.Locator("[data-overlays-toggle-pause='true']"));
            await ResponsiveUiAssertions.AssertNoHorizontalOverflowAsync(page);

            if (isMobileSheet)
            {
                ILocator mobilePanicStrip = page.Locator("[data-panic-mobile-strip='true']");
                _ = (await mobilePanicStrip.IsVisibleAsync()).Should().BeTrue();
                await ResponsiveUiAssertions.AssertTouchTargetAtLeast44PxAsync(
                    mobilePanicStrip.Locator("[data-open-queue-drawer='true']"));
            }

            // Open Live Queue Inspector and verify responsive drawer/sheet geometry, tabs, and zero overflow.
            await page.Locator("[data-overlays-open-queue='true']").ClickAsync();
            ILocator drawer = page.Locator("[data-live-queue-drawer='true']");
            await drawer.WaitForAsync(new LocatorWaitForOptions
            {
                State = WaitForSelectorState.Visible,
            });

            LocatorBoundingBoxResult? box = await drawer.BoundingBoxAsync();
            _ = box.Should().NotBeNull();
            if (isMobileSheet)
            {
                _ = box.Width.Should().BeGreaterThanOrEqualTo(width - 2);
                _ = box.Height.Should().BeGreaterThanOrEqualTo(height - 2);
            }
            else
            {
                _ = box.Width.Should().BeLessThan(width);
            }

            await ResponsiveUiAssertions.AssertTouchTargetAtLeast44PxAsync(drawer.Locator("[data-queue-tab='all']"));
            await ResponsiveUiAssertions.AssertTouchTargetAtLeast44PxAsync(drawer.Locator("[data-queue-drawer-close='true']"));
            _ = (await drawer.Locator("[data-queue-section='held-moderation']").IsVisibleAsync()).Should().BeTrue();
            _ = (await drawer.Locator("[data-queue-section='pending-review']").IsVisibleAsync()).Should().BeTrue();
            _ = (await drawer.Locator("[data-queue-section='queued']").IsVisibleAsync()).Should().BeTrue();
            await ResponsiveUiAssertions.AssertNoHorizontalOverflowAsync(page);
        }
    }

    #endregion

    #region MediaLibrary

    /// <summary>
    /// Verifies <c>/overlays/media</c> renders responsively with zero horizontal overflow at phone and desktop widths.
    /// </summary>
    /// <param name="width">Viewport width in CSS pixels.</param>
    /// <param name="height">Viewport height in CSS pixels.</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous browser test.</returns>
    [Theory]
    [Trait("Category", "E2E")]
    [Trait("Member", "MediaLibrary")]
    [InlineData(360, 800)]
    [InlineData(390, 844)]
    [InlineData(768, 1024)]
    [InlineData(1440, 900)]
    [InlineData(1920, 1080)]
    public async Task MediaLibraryRendersWithZeroHorizontalOverflow(int width, int height)
    {
        IBrowserContext context = await this._fixture.CreateContextAsync(
            width,
            height,
            hasTouch: width < 768,
            authenticated: true);
        await using (context.ConfigureAwait(false))
        {
            IPage page = await context.NewPageAsync();

            await ResponsiveUiAssertions.NavigateAndWaitReadyAsync(
                page,
                this._fixture.BuildUri("/overlays/media"),
                "[data-media-gallery-section='true']");

            await ResponsiveUiAssertions.AssertNoHorizontalOverflowAsync(page);
        }
    }

    #endregion

    #region StandaloneRenderer

    /// <summary>
    /// Verifies the standalone <c>/overlay/{overlayId}#token={secret}</c> renderer loads cleanly without <c>/_blazor</c>,
    /// sets <c>&lt;html lang dir&gt;</c>, connects over <c>/hubs/overlay</c>, renders components, and increments live presence.
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous browser test.</returns>
    [Fact]
    [Trait("Category", "E2E")]
    [Trait("Member", "OverlayRenderer")]
    public async Task StandaloneOverlayRendererLoadsWithoutBlazorConnectsSignalRAndRendersComponents()
    {
        IBrowserContext context = await this._fixture.CreateContextAsync(
            1280,
            720,
            authenticated: false);
        await using (context.ConfigureAwait(false))
        {
            IPage page = await context.NewPageAsync();
            Uri overlayUri = this._fixture.BuildUri(
                $"/overlay/{this._fixture.SeededOverlay.Id:D}#token={this._fixture.SeededOverlayViewRawToken}");

            await ResponsiveUiAssertions.NavigateAndWaitReadyAsync(
                page,
                overlayUri,
                "#overlay-canvas [data-component-id]");

            _ = (await page.Locator("script[src*='blazor']").CountAsync()).Should().Be(0);
            _ = (await page.Locator("html").GetAttributeAsync("lang")).Should().Be("en-US");
            _ = (await page.Locator("html").GetAttributeAsync("dir")).Should().Be("ltr");
            _ = (await page.Locator("#overlay-canvas [data-component-id]").CountAsync()).Should().BeGreaterThanOrEqualTo(2);

            IOverlayPresenceTracker presenceTracker = this._fixture.Services.GetRequiredService<IOverlayPresenceTracker>();
            int visibleCount = presenceTracker.GetVisibleRendererCount(
                this._fixture.SeededWorkspace.Id,
                this._fixture.SeededOverlay.Id);
            _ = visibleCount.Should().BeGreaterThanOrEqualTo(1);
            await ResponsiveUiAssertions.AssertNoHorizontalOverflowAsync(page);
        }
    }

    #endregion

    #region Accessibility

    /// <summary>
    /// Runs Deque AxeCore WCAG 2.2 AA accessibility audits on <c>/overlays</c>, <c>/overlays/media</c>, and <c>/overlays/editor/{id}</c>
    /// in both Light and Dark themes on phone and desktop viewports.
    /// </summary>
    /// <param name="theme">The UI theme cookie value (<c>"light"</c> or <c>"dark"</c>).</param>
    /// <param name="width">The viewport width in CSS pixels.</param>
    /// <param name="height">The viewport height in CSS pixels.</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous accessibility audit.</returns>
    [Theory]
    [Trait("Category", "E2E")]
    [Trait("Member", "Accessibility")]
    [InlineData("light", 390, 844)]
    [InlineData("light", 1440, 900)]
    [InlineData("dark", 390, 844)]
    [InlineData("dark", 1440, 900)]
    public async Task OverlaysPagesPassWcag22AaAccessibilityAudit(string theme, int width, int height)
    {
        (string Route, string ReadySelector)[] pages =
        [
            ("/overlays", "[data-overlays-panic-strip='true']"),
            ("/overlays/media", "[data-media-gallery-section='true']"),
        ];

        IBrowserContext context = await this._fixture.CreateContextAsync(
            width,
            height,
            hasTouch: width < 768,
            theme: theme,
            authenticated: true);
        await using (context.ConfigureAwait(false))
        {
            foreach ((string route, string readySelector) in pages)
            {
                IPage page = await context.NewPageAsync();
                try
                {
                    await ResponsiveUiAssertions.NavigateAndWaitReadyAsync(
                        page,
                        this._fixture.BuildUri(route),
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

            IPage editorPage = await context.NewPageAsync();
            try
            {
                string editorPath = $"/overlays/editor/{this._fixture.SeededOverlay.Id:D}";
                if (width < 1024)
                {
                    await ResponsiveUiAssertions.NavigateAndWaitReadyAsync(
                        editorPage,
                        this._fixture.BuildUri(editorPath),
                        "[data-small-screen-guard='true']");

                    string? guardTheme = await editorPage.Locator("html").GetAttributeAsync("data-theme");
                    _ = guardTheme.Should().Be(theme);

                    await ResponsiveUiAssertions.AssertWcag22AaAccessibleAsync(editorPage);

                    await editorPage.Locator("[data-small-screen-continue='true']").ClickAsync();
                    await editorPage.Locator("[data-overlay-editor-studio='true']")
                        .WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Visible });
                    await ResponsiveUiAssertions.AssertWcag22AaAccessibleAsync(editorPage);
                }
                else
                {
                    await ResponsiveUiAssertions.NavigateAndWaitReadyAsync(
                        editorPage,
                        this._fixture.BuildUri(editorPath),
                        "[data-overlay-editor-studio='true'][data-overlay-studio-interactive='true']");

                    string? appliedTheme = await editorPage.Locator("html").GetAttributeAsync("data-theme");
                    _ = appliedTheme.Should().Be(theme);

                    await ResponsiveUiAssertions.AssertWcag22AaAccessibleAsync(editorPage);
                }
            }
            finally
            {
                await editorPage.CloseAsync();
            }
        }
    }

    #endregion
}
