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
/// Headless Playwright and Deque AxeCore WCAG 2.2 AA E2E tests for the external integrations pages:
/// <c>/integrations/tips</c>, <c>/integrations/charity</c>, and <c>/integrations/social</c>.
/// </summary>
[Collection(E2ECollection.Name)]
public sealed class IntegrationsPagesE2ETests
{
    /// <summary>
    /// Route metadata for external integrations management pages audited across viewports and themes.
    /// </summary>
    /// <param name="Path">Relative page route path.</param>
    /// <param name="PageSelector">Root page container selector.</param>
    /// <param name="ReadySelector">Selector indicating asynchronous initialization has rendered interactive content.</param>
    /// <param name="PrimaryTouchSelectors">Primary action control selectors verified to meet the 44x44px touch-target minimum on touch viewports.</param>
    private sealed record IntegrationRouteDescriptor(
        string Path,
        string PageSelector,
        string ReadySelector,
        string[] PrimaryTouchSelectors);

    /// <summary>
    /// External integrations routes covered by responsive viewport, touch-target, and accessibility sweeps.
    /// </summary>
    private static readonly IntegrationRouteDescriptor[] _integrationRoutes =
    [
        new(
            "/integrations/tips",
            "[data-integrations-tips-page='true']",
            "[data-integrations-dedup-card='true']",
            [
                "[data-tips-refresh='true']",
                "[data-save-dedup='true']",
                "[data-send-synthetic-event='true']",
            ]),
        new(
            "/integrations/charity",
            "[data-integrations-charity-page='true']",
            "[data-provider-card='tiltify']",
            [
                "[data-charity-refresh='true']",
                "[data-save-charity='true']",
            ]),
        new(
            "/integrations/social",
            "[data-integrations-social-page='true']",
            "[data-social-autopost-card='true']",
            [
                "[data-social-refresh='true']",
                "[data-social-preview-btn='true']",
                "[data-save-social='true']",
            ]),
    ];

    /// <summary>
    /// Path suffix of the .NET Debug browser-tools hot-reload probe that returns 404 when running outside Visual Studio hot reload.
    /// </summary>
    private const string _hotReloadSettingsPath = "/_framework/dotnet-browser-tools/hot-reload-settings.json";

    /// <summary>
    /// Path prefix for the Blazor Web runtime script where enhanced DOM patching can surface the shared-shell inline event handler CSP notice.
    /// </summary>
    private const string _blazorWebScriptPathPrefix = "/_framework/blazor.web.";

    /// <summary>
    /// Shared Kestrel server and Playwright browser fixture.
    /// </summary>
    private readonly PlaywrightWebAppFixture _fixture;

    /// <summary>
    /// Initializes a new instance of the <see cref="IntegrationsPagesE2ETests"/> class.
    /// </summary>
    /// <param name="fixture">The shared E2E fixture.</param>
    public IntegrationsPagesE2ETests(PlaywrightWebAppFixture fixture)
    {
        ArgumentNullException.ThrowIfNull(fixture);
        this._fixture = fixture;
    }

    #region ResponsiveViewportOverflow

    /// <summary>
    /// Verifies that <c>/integrations/tips</c>, <c>/integrations/charity</c>, and <c>/integrations/social</c>
    /// have zero horizontal overflow across smartphone, tablet, laptop, and desktop viewports, and that primary
    /// interactive controls meet the 44x44px touch-target minimum on touch-enabled viewports.
    /// </summary>
    /// <param name="width">The viewport width in CSS pixels.</param>
    /// <param name="height">The viewport height in CSS pixels.</param>
    /// <param name="hasTouch">Whether touch emulation is enabled for the viewport.</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous browser sweep.</returns>
    [Theory]
    [Trait("Category", "E2E")]
    [Trait("Member", "IntegrationsResponsiveViewports")]
    [InlineData(360, 800, true)]
    [InlineData(390, 844, true)]
    [InlineData(768, 1024, true)]
    [InlineData(1024, 768, false)]
    [InlineData(1440, 900, false)]
    public async Task IntegrationsPagesAcrossResponsiveViewportsHaveZeroOverflowAndMeetTouchTargets(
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
            foreach (IntegrationRouteDescriptor route in _integrationRoutes)
            {
                IPage page = await context.NewPageAsync();
                try
                {
                    await ResponsiveUiAssertions.NavigateAndWaitReadyAsync(
                        page,
                        this._fixture.BuildUri(route.Path),
                        route.ReadySelector);

                    bool pageVisible = await page.Locator(route.PageSelector).First.IsVisibleAsync();
                    _ = pageVisible.Should().BeTrue($"route '{route.Path}' should render '{route.PageSelector}'");

                    await ResponsiveUiAssertions.AssertNoHorizontalOverflowAsync(page);

                    if (hasTouch)
                    {
                        foreach (string touchSelector in route.PrimaryTouchSelectors)
                        {
                            await ResponsiveUiAssertions.AssertTouchTargetAtLeast44PxAsync(
                                page.Locator(touchSelector).First);
                        }
                    }
                }
                finally
                {
                    await page.CloseAsync();
                }
            }
        }
    }

    #endregion

    #region Wcag22AaAxeCoreAudits

    /// <summary>
    /// Audits <c>/integrations/tips</c>, <c>/integrations/charity</c>, and <c>/integrations/social</c>
    /// with Deque AxeCore against WCAG 2.2 Level AA rules in both Light and Dark themes on mobile and desktop viewports.
    /// </summary>
    /// <param name="theme">The UI theme cookie value (<c>"light"</c> or <c>"dark"</c>).</param>
    /// <param name="width">The viewport width in CSS pixels.</param>
    /// <param name="height">The viewport height in CSS pixels.</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous accessibility audit.</returns>
    [Theory]
    [Trait("Category", "E2E")]
    [Trait("Member", "IntegrationsWcag22AaAudit")]
    [InlineData("light", 390, 844)]
    [InlineData("light", 1440, 900)]
    [InlineData("dark", 390, 844)]
    [InlineData("dark", 1440, 900)]
    public async Task IntegrationsPagesInLightAndDarkThemesPassWcag22AaAxeCoreAudit(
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
            foreach (IntegrationRouteDescriptor route in _integrationRoutes)
            {
                IPage page = await context.NewPageAsync();
                try
                {
                    await ResponsiveUiAssertions.NavigateAndWaitReadyAsync(
                        page,
                        this._fixture.BuildUri(route.Path),
                        route.ReadySelector);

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

    #endregion

    #region InteractiveSmokeTests

    /// <summary>
    /// Verifies that <c>/integrations/tips</c> renders HTTPS guidance, deduplication, and simulator sections
    /// with zero inline <c>style</c> attributes and dispatches a synthetic test event with zero console or page errors.
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous browser smoke test.</returns>
    [Fact]
    [Trait("Category", "E2E")]
    [Trait("Member", "IntegrationsTipsSmoke")]
    public async Task IntegrationsTipsRendersRequiredCardsWithoutInlineStylesAndSubmitsSyntheticEvent()
    {
        IBrowserContext context = await this._fixture.CreateContextAsync(
            1440,
            900,
            authenticated: true);
        await using (context.ConfigureAwait(false))
        {
            IPage page = await context.NewPageAsync();
            List<string> runtimeErrors = AttachErrorCollectors(page, "/integrations/tips");
            try
            {
                await ResponsiveUiAssertions.NavigateAndWaitReadyAsync(
                    page,
                    this._fixture.BuildUri("/integrations/tips"),
                    "[data-integrations-simulator-card='true']");

                string[] requiredCards =
                [
                    "[data-integrations-https-guidance='true']",
                    "[data-integrations-dedup-card='true']",
                    "[data-integrations-simulator-card='true']",
                ];

                foreach (string selector in requiredCards)
                {
                    bool cardVisible = await page.Locator(selector).First.IsVisibleAsync();
                    _ = cardVisible.Should().BeTrue($"'{selector}' should be visible on /integrations/tips");

                    int inlineStyleCount = await page.Locator($"{selector} [style]").CountAsync();
                    _ = inlineStyleCount.Should().Be(0, $"'{selector}' should not contain descendants with inline style attributes");

                    string? selfStyle = await page.Locator(selector).First.GetAttributeAsync("style");
                    _ = selfStyle.Should().BeNull($"'{selector}' should not carry an inline style attribute");
                }

                int pageInlineStyleCount = await page.Locator("[data-integrations-tips-page='true'] [style]").CountAsync();
                _ = pageInlineStyleCount.Should().Be(0, "/integrations/tips should contain zero inline style attributes");

                await page.Locator("[data-send-synthetic-event='true']").ClickAsync();
                await page.Locator("[data-sim-result='true']").WaitForAsync(new LocatorWaitForOptions
                {
                    State = WaitForSelectorState.Visible,
                });

                string resultText = (await page.Locator("[data-sim-result='true']").InnerTextAsync()).Trim();
                _ = resultText.Should().NotBeNullOrWhiteSpace("submitting a synthetic test event should display a status result");
                _ = runtimeErrors.Should().BeEmpty("loading /integrations/tips and submitting a synthetic test event should produce zero console or page errors");
            }
            finally
            {
                await page.CloseAsync();
            }
        }
    }

    /// <summary>
    /// Verifies that <c>/integrations/social</c> renders the Threads unsupported notice, auto-post, Discord routing,
    /// and repost rewards sections, and that triggering the dry-run preview updates preview card output cleanly.
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous browser smoke test.</returns>
    [Fact]
    [Trait("Category", "E2E")]
    [Trait("Member", "IntegrationsSocialSmoke")]
    public async Task IntegrationsSocialRendersRequiredSectionsAndUpdatesDryRunPreview()
    {
        IBrowserContext context = await this._fixture.CreateContextAsync(
            1440,
            900,
            authenticated: true);
        await using (context.ConfigureAwait(false))
        {
            IPage page = await context.NewPageAsync();
            List<string> runtimeErrors = AttachErrorCollectors(page, "/integrations/social");
            try
            {
                await ResponsiveUiAssertions.NavigateAndWaitReadyAsync(
                    page,
                    this._fixture.BuildUri("/integrations/social"),
                    "[data-social-repost-rewards-card='true']");

                string[] requiredSections =
                [
                    "[data-threads-repost-unsupported='true']",
                    "[data-social-autopost-card='true']",
                    "[data-social-discord-routing-card='true']",
                    "[data-social-repost-rewards-card='true']",
                ];

                foreach (string selector in requiredSections)
                {
                    bool sectionVisible = await page.Locator(selector).First.IsVisibleAsync();
                    _ = sectionVisible.Should().BeTrue($"'{selector}' should be visible on /integrations/social");
                }

                await page.Locator("[data-social-preview-btn='true']").ClickAsync();
                await page.Locator("[data-social-preview-cards='true']").WaitForAsync(new LocatorWaitForOptions
                {
                    State = WaitForSelectorState.Visible,
                });

                int previewCardCount = await page.Locator("[data-social-preview-cards='true'] [data-preview-platform]").CountAsync();
                _ = previewCardCount.Should().BeGreaterThanOrEqualTo(3, "dry-run preview should render cards for Mastodon, Bluesky, and Threads");

                string previewText = (await page.Locator("[data-social-preview-cards='true']").InnerTextAsync()).Trim();
                _ = previewText.Should().NotBeNullOrWhiteSpace("dry-run preview cards should contain rendered preview output");
                _ = runtimeErrors.Should().BeEmpty("loading /integrations/social and generating a dry-run preview should produce zero console or page errors");
            }
            finally
            {
                await page.CloseAsync();
            }
        }
    }

    #endregion

    /// <summary>
    /// Attaches console-error, uncaught page-error, and HTTP error listeners to <paramref name="page"/>,
    /// excluding known pre-existing shared-shell CSP notices from <c>App.razor</c>/<c>MainLayout.razor</c>
    /// and the optional .NET hot-reload settings probe.
    /// </summary>
    /// <param name="page">The Playwright page to monitor.</param>
    /// <param name="routePath">The route path under test (used to scope inline <c>&lt;ImportMap /&gt;</c> CSP notices to the document response).</param>
    /// <returns>A mutable list populated with any unexpected console, page, or HTTP error messages.</returns>
    private static List<string> AttachErrorCollectors(IPage page, string routePath)
    {
        List<string> errors = [];
        page.PageError += (_, error) => errors.Add($"PageError: {error}");
        page.Console += (_, message) =>
        {
            if (string.Equals(message.Type, "error", StringComparison.OrdinalIgnoreCase) &&
                !IsKnownSharedShellConsoleError(message.Text, message.Location, routePath))
            {
                errors.Add($"ConsoleError: {message.Text} ({message.Location})");
            }
        };
        page.Response += (_, response) =>
        {
            if (response.Status >= 400 &&
                !(response.Status == 404 && response.Url.Contains(_hotReloadSettingsPath, StringComparison.OrdinalIgnoreCase)))
            {
                errors.Add($"HTTP {response.Status}: {response.Url}");
            }
        };

        return errors;
    }

    /// <summary>
    /// Returns <see langword="true"/> when a browser console error matches a known pre-existing shared-shell
    /// CSP notice (<c>&lt;ImportMap /&gt;</c> or <c>MainLayout.razor</c> form <c>onchange</c>) across Chromium, Firefox, or WebKit,
    /// or the optional .NET hot-reload probe 404.
    /// </summary>
    /// <param name="text">The browser console error text.</param>
    /// <param name="location">The reported source location string.</param>
    /// <param name="routePath">The route path under test.</param>
    /// <returns><see langword="true"/> if the message is known shared-shell noise; otherwise <see langword="false"/>.</returns>
    internal static bool IsKnownSharedShellConsoleError(string text, string location, string routePath)
    {
        if (text.Contains("404 (Not Found)", StringComparison.OrdinalIgnoreCase) &&
            location.Contains(_hotReloadSettingsPath, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        bool isRouteLocation = location.Contains(routePath, StringComparison.OrdinalIgnoreCase);
        bool isSharedShellEventHandlerLocation =
            isRouteLocation ||
            location.Contains(_blazorWebScriptPathPrefix, StringComparison.OrdinalIgnoreCase);

        if (isRouteLocation &&
            text.StartsWith("Executing inline script violates the following Content Security Policy directive 'script-src 'self''.", StringComparison.Ordinal))
        {
            return true;
        }

        if (isSharedShellEventHandlerLocation &&
            text.StartsWith("Executing inline event handler violates the following Content Security Policy directive 'script-src 'self''.", StringComparison.Ordinal))
        {
            return true;
        }

        if (text.StartsWith("[JavaScript Error: \"Content-Security-Policy:", StringComparison.Ordinal) &&
            (text.Contains("\u201Cscript-src 'self'\u201D.", StringComparison.Ordinal) ||
             text.Contains("\"script-src 'self'\".", StringComparison.Ordinal)))
        {
            if (isRouteLocation &&
                text.Contains("blocked an inline script (script-src-elem) from being executed because it violates the following directive:", StringComparison.Ordinal))
            {
                return true;
            }

            if (isSharedShellEventHandlerLocation &&
                text.Contains("blocked an event handler (script-src-attr) from being executed because it violates the following directive:", StringComparison.Ordinal) &&
                (!text.Contains("\nSource:", StringComparison.Ordinal) ||
                 text.Contains("\nSource: this.form.submit()\"", StringComparison.Ordinal)))
            {
                return true;
            }
        }

        return isSharedShellEventHandlerLocation &&
            text.StartsWith("Refused to execute a script because its hash, its nonce, or 'unsafe-inline' does not appear in the script-src directive of the Content Security Policy.", StringComparison.Ordinal);
    }
}
