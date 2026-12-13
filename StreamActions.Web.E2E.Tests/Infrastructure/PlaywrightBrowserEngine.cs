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

namespace StreamActions.Web.E2E.Tests.Infrastructure;

/// <summary>
/// Identifies the Playwright browser engine used to execute end-to-end tests.
/// </summary>
public enum PlaywrightBrowserEngine
{
    /// <summary>
    /// Chromium browser engine.
    /// </summary>
    Chromium = 0,

    /// <summary>
    /// Firefox browser engine.
    /// </summary>
    Firefox = 1,

    /// <summary>
    /// WebKit browser engine.
    /// </summary>
    WebKit = 2,
}

/// <summary>
/// Resolves, parses, and maps Playwright browser engine selections for end-to-end tests.
/// </summary>
public static class PlaywrightBrowserSelection
{
    /// <summary>
    /// Environment variable name used to override the Playwright browser engine.
    /// </summary>
    public const string BrowserEnvironmentVariableName = "PLAYWRIGHT_BROWSER";

    /// <summary>
    /// Resolves the active <see cref="PlaywrightBrowserEngine"/> from the <see cref="BrowserEnvironmentVariableName"/> environment variable.
    /// </summary>
    /// <returns>
    /// The configured <see cref="PlaywrightBrowserEngine"/>, defaulting to <see cref="PlaywrightBrowserEngine.Chromium"/> when unset or whitespace.
    /// </returns>
    /// <exception cref="ArgumentException">
    /// Thrown when <see cref="BrowserEnvironmentVariableName"/> contains an unrecognized browser name.
    /// </exception>
    public static PlaywrightBrowserEngine ResolveBrowserEngine() =>
        ParseBrowserEngine(Environment.GetEnvironmentVariable(BrowserEnvironmentVariableName));

    /// <summary>
    /// Parses a raw browser engine name into a <see cref="PlaywrightBrowserEngine"/> value.
    /// </summary>
    /// <param name="rawValue">The raw browser name string to parse, or <see langword="null"/>/whitespace to select the default.</param>
    /// <returns>
    /// The matching <see cref="PlaywrightBrowserEngine"/>, or <see cref="PlaywrightBrowserEngine.Chromium"/> when <paramref name="rawValue"/> is <see langword="null"/>, empty, or whitespace.
    /// </returns>
    /// <exception cref="ArgumentException">
    /// Thrown when <paramref name="rawValue"/> is not one of <c>chromium</c>, <c>firefox</c>, or <c>webkit</c>.
    /// </exception>
    public static PlaywrightBrowserEngine ParseBrowserEngine(string? rawValue)
    {
        if (string.IsNullOrWhiteSpace(rawValue))
        {
            return PlaywrightBrowserEngine.Chromium;
        }

        string normalized = rawValue.Trim();
        return normalized switch
        {
            _ when string.Equals(normalized, "chromium", StringComparison.OrdinalIgnoreCase) => PlaywrightBrowserEngine.Chromium,
            _ when string.Equals(normalized, "firefox", StringComparison.OrdinalIgnoreCase) => PlaywrightBrowserEngine.Firefox,
            _ when string.Equals(normalized, "webkit", StringComparison.OrdinalIgnoreCase) => PlaywrightBrowserEngine.WebKit,
            _ => throw new ArgumentException(
                $"Unsupported Playwright browser '{normalized}'. Expected one of: chromium, firefox, webkit.",
                nameof(rawValue)),
        };
    }

    /// <summary>
    /// Converts a <see cref="PlaywrightBrowserEngine"/> value to its lowercase Playwright CLI browser name.
    /// </summary>
    /// <param name="engine">The browser engine to convert.</param>
    /// <returns>The Playwright CLI browser name (<c>"chromium"</c>, <c>"firefox"</c>, or <c>"webkit"</c>).</returns>
    /// <exception cref="ArgumentOutOfRangeException">
    /// Thrown when <paramref name="engine"/> is not a defined <see cref="PlaywrightBrowserEngine"/> value.
    /// </exception>
    public static string ToCliName(PlaywrightBrowserEngine engine) => engine switch
    {
        PlaywrightBrowserEngine.Chromium => "chromium",
        PlaywrightBrowserEngine.Firefox => "firefox",
        PlaywrightBrowserEngine.WebKit => "webkit",
        _ => throw new ArgumentOutOfRangeException(nameof(engine), engine, "Unsupported Playwright browser engine."),
    };

    /// <summary>
    /// Selects the matching <see cref="IBrowserType"/> from an <see cref="IPlaywright"/> instance.
    /// </summary>
    /// <param name="playwright">The active Playwright runtime instance.</param>
    /// <param name="engine">The browser engine to select.</param>
    /// <returns>The corresponding <see cref="IBrowserType"/> from <paramref name="playwright"/>.</returns>
    /// <exception cref="ArgumentNullException">
    /// Thrown when <paramref name="playwright"/> is <see langword="null"/>.
    /// </exception>
    /// <exception cref="ArgumentOutOfRangeException">
    /// Thrown when <paramref name="engine"/> is not a defined <see cref="PlaywrightBrowserEngine"/> value.
    /// </exception>
    public static IBrowserType GetBrowserType(IPlaywright playwright, PlaywrightBrowserEngine engine)
    {
        ArgumentNullException.ThrowIfNull(playwright);

        return engine switch
        {
            PlaywrightBrowserEngine.Chromium => playwright.Chromium,
            PlaywrightBrowserEngine.Firefox => playwright.Firefox,
            PlaywrightBrowserEngine.WebKit => playwright.Webkit,
            _ => throw new ArgumentOutOfRangeException(nameof(engine), engine, "Unsupported Playwright browser engine."),
        };
    }
}
