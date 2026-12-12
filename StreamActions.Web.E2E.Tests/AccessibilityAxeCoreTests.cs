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

    #endregion
}
