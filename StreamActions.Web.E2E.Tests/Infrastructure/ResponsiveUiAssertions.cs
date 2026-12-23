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

using Deque.AxeCore.Commons;
using Deque.AxeCore.Playwright;
using System.Globalization;
using System.Text;

namespace StreamActions.Web.E2E.Tests.Infrastructure;

/// <summary>
/// Provides canonical responsive viewport definitions and Playwright/AxeCore UI assertions
/// for horizontal overflow, minimum touch-target dimensions, and WCAG 2.2 Level AA compliance.
/// </summary>
public static class ResponsiveUiAssertions
{
    /// <summary>
    /// Minimum touch target dimension in CSS pixels mandated by WCAG 2.2 and the StreamActions design system.
    /// </summary>
    private const float _minimumTouchTargetPx = 44.0f;

    /// <summary>
    /// Sub-pixel layout rounding tolerance in CSS pixels to absorb browser engine coordinate quantization
    /// (for example Gecko's 1/60px <c>nscoord</c> units and IEEE-754 float conversion).
    /// </summary>
    private const float _touchTargetSubpixelTolerancePx = 0.05f;

    /// <summary>
    /// WCAG 2.0, 2.1, and 2.2 Level A and Level AA rule tags passed to AxeCore.
    /// </summary>
    private static readonly string[] _wcag22AaTags =
    [
        "wcag2a",
        "wcag2aa",
        "wcag21a",
        "wcag21aa",
        "wcag22aa",
    ];

    /// <summary>
    /// Gets the canonical responsive viewport matrix spanning smartphone, tablet, laptop, and desktop breakpoints.
    /// </summary>
    public static IReadOnlyList<ViewportSize> CanonicalViewports { get; } =
    [
        new ViewportSize { Width = 360, Height = 800 },
        new ViewportSize { Width = 390, Height = 844 },
        new ViewportSize { Width = 768, Height = 1024 },
        new ViewportSize { Width = 1024, Height = 768 },
        new ViewportSize { Width = 1440, Height = 900 },
        new ViewportSize { Width = 1920, Height = 1080 },
    ];

    /// <summary>
    /// Navigates <paramref name="page"/> to <paramref name="url"/>, waits for network idle and DOM stability,
    /// and optionally waits for <paramref name="readySelector"/> to become visible.
    /// </summary>
    /// <param name="page">The Playwright page instance.</param>
    /// <param name="url">The target absolute URL.</param>
    /// <param name="readySelector">An optional CSS selector indicating interactive hydration has completed.</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous navigation and readiness wait.</returns>
    public static async Task NavigateAndWaitReadyAsync(
        IPage page,
        Uri url,
        string? readySelector = null)
    {
        ArgumentNullException.ThrowIfNull(page);
        ArgumentNullException.ThrowIfNull(url);

        List<string> networkOrConsoleErrors = [];
        page.PageError += (_, err) => networkOrConsoleErrors.Add($"PageError: {err}");
        page.Console += (_, msg) =>
        {
            if (string.Equals(msg.Type, "error", StringComparison.OrdinalIgnoreCase))
            {
                networkOrConsoleErrors.Add($"ConsoleError: {msg.Text}");
            }
        };
        page.Response += (_, resp) =>
        {
            if (resp.Status >= 400)
            {
                networkOrConsoleErrors.Add($"HTTP {resp.Status}: {resp.Url}");
            }
        };

        IResponse? response = await page.GotoAsync(url.ToString(), new PageGotoOptions
        {
            WaitUntil = WaitUntilState.NetworkIdle,
        }).ConfigureAwait(false);

        _ = response.Should().NotBeNull($"navigating to {url} should produce an HTTP response");
        _ = response.Status.Should().BeLessThan(400, $"navigating to {url} should succeed without an HTTP error");

        if (!string.IsNullOrWhiteSpace(readySelector))
        {
            try
            {
                await page.Locator(readySelector).First.WaitForAsync(new LocatorWaitForOptions
                {
                    State = WaitForSelectorState.Visible,
                }).ConfigureAwait(false);
            }
            catch (TimeoutException ex)
            {
                throw new TimeoutException(
                    $"{ex.Message} | Errors observed: {string.Join(" ; ", networkOrConsoleErrors)}",
                    ex);
            }
        }
    }

    /// <summary>
    /// Asserts that <paramref name="page"/> has zero horizontal overflow (<c>document.documentElement.scrollWidth &lt;= window.innerWidth</c>).
    /// </summary>
    /// <param name="page">The Playwright page instance to measure.</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous measurement and assertion.</returns>
    public static async Task AssertNoHorizontalOverflowAsync(IPage page)
    {
        ArgumentNullException.ThrowIfNull(page);

        int[] metrics = await page.EvaluateAsync<int[]>(
            "() => [document.documentElement.scrollWidth, window.innerWidth]")
            .ConfigureAwait(false);

        int scrollWidth = metrics[0];
        int innerWidth = metrics[1];

        string overflowDetail = string.Empty;
        if (scrollWidth > innerWidth)
        {
            overflowDetail = await page.EvaluateAsync<string>(
                @"() => {
                    const vw = window.innerWidth;
                    const hits = [];
                    for (const el of document.querySelectorAll('*')) {
                        const r = el.getBoundingClientRect();
                        if (r.width === 0 && r.height === 0) continue;
                        if (r.right > vw + 0.5) {
                            const id = el.id ? '#' + el.id : '';
                            const cls = typeof el.className === 'string' && el.className.trim() ? '.' + el.className.trim().split(/\s+/).join('.') : '';
                            hits.push(`${el.tagName.toLowerCase()}${id}${cls}[l=${Math.round(r.left)},r=${Math.round(r.right)},w=${Math.round(r.width)}]`);
                        }
                    }
                    return hits.slice(0, 15).join(' | ');
                }").ConfigureAwait(false);
        }

        _ = scrollWidth.Should().BeLessThanOrEqualTo(
            innerWidth,
            $"page '{page.Url}' should not horizontally overflow (scrollWidth={scrollWidth}, innerWidth={innerWidth}; offenders: {overflowDetail})");
    }

    /// <summary>
    /// Asserts that the first visible element matched by <paramref name="locator"/> has a bounding box of at least 44x44 CSS pixels
    /// within a small sub-pixel rounding tolerance.
    /// </summary>
    /// <param name="locator">The Playwright locator identifying the interactive touch target.</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous bounding-box assertion.</returns>
    public static async Task AssertTouchTargetAtLeast44PxAsync(ILocator locator)
    {
        ArgumentNullException.ThrowIfNull(locator);

        await locator.WaitForAsync(new LocatorWaitForOptions
        {
            State = WaitForSelectorState.Visible,
        }).ConfigureAwait(false);

        LocatorBoundingBoxResult? box = await locator.BoundingBoxAsync().ConfigureAwait(false);
        _ = box.Should().NotBeNull("a visible interactive control must produce a layout bounding box");

        float minimumAllowedDimensionPx = _minimumTouchTargetPx - _touchTargetSubpixelTolerancePx;
        _ = box.Width.Should().BeGreaterThanOrEqualTo(
            minimumAllowedDimensionPx,
            $"touch target width ({box.Width}px) must be at least {_minimumTouchTargetPx}px (allowing {_touchTargetSubpixelTolerancePx}px sub-pixel rounding tolerance)");
        _ = box.Height.Should().BeGreaterThanOrEqualTo(
            minimumAllowedDimensionPx,
            $"touch target height ({box.Height}px) must be at least {_minimumTouchTargetPx}px (allowing {_touchTargetSubpixelTolerancePx}px sub-pixel rounding tolerance)");
    }

    /// <summary>
    /// Runs a Deque AxeCore WCAG 2.2 Level AA audit against <paramref name="page"/> and fails with exact violation IDs and target selectors if any violations are found.
    /// </summary>
    /// <param name="page">The Playwright page instance to audit.</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous accessibility audit.</returns>
    public static async Task AssertWcag22AaAccessibleAsync(IPage page)
    {
        ArgumentNullException.ThrowIfNull(page);

        AxeRunOptions options = new()
        {
            RunOnly = new RunOnlyOptions
            {
                Type = "tag",
                Values = [.. _wcag22AaTags],
            },
        };

        AxeResult result = await page.RunAxe(options).ConfigureAwait(false);
        if (result.Violations is { Length: > 0 })
        {
            string formattedViolations = FormatViolations(page.Url, result.Violations);
            _ = result.Violations.Should().BeEmpty(formattedViolations);
        }
    }

    /// <summary>
    /// Formats AxeCore violations into a concise diagnostic report listing rule IDs, impacts, and target selectors.
    /// </summary>
    /// <param name="url">The audited page URL.</param>
    /// <param name="violations">The AxeCore violations detected on the page.</param>
    /// <returns>A formatted diagnostic string.</returns>
    private static string FormatViolations(string url, AxeResultItem[] violations)
    {
        StringBuilder builder = new();
        _ = builder.AppendFormat(
            CultureInfo.InvariantCulture,
            "AxeCore detected {0} WCAG 2.2 AA violation(s) on '{1}': ",
            violations.Length,
            url);

        foreach (AxeResultItem violation in violations)
        {
            string targets = violation.Nodes is { Length: > 0 }
                ? string.Join(", ", violation.Nodes.Select(static node => node.Target?.ToString() ?? "<unknown>"))
                : "<none>";
            _ = builder.AppendFormat(
                CultureInfo.InvariantCulture,
                "[{0} ({1}): {2} -> targets: {3}] ",
                violation.Id,
                violation.Impact,
                violation.Description,
                targets);
        }

        return builder.ToString();
    }
}
