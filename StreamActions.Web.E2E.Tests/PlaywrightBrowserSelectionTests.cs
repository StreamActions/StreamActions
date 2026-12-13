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
/// Unit tests for <see cref="PlaywrightBrowserSelection"/>.
/// </summary>
public sealed class PlaywrightBrowserSelectionTests
{
    #region ParseBrowserEngine

    /// <summary>
    /// Verifies that <see cref="PlaywrightBrowserSelection.ParseBrowserEngine"/> defaults to Chromium when given null, empty, or whitespace input.
    /// </summary>
    /// <param name="rawValue">The raw environment variable value under test.</param>
    [Theory]
    [Trait("Member", "ParseBrowserEngine")]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void ParseBrowserEngineWhenNullOrWhitespaceReturnsChromium(string? rawValue)
    {
        PlaywrightBrowserEngine result = PlaywrightBrowserSelection.ParseBrowserEngine(rawValue);

        _ = result.Should().Be(PlaywrightBrowserEngine.Chromium);
    }

    /// <summary>
    /// Verifies that <see cref="PlaywrightBrowserSelection.ParseBrowserEngine"/> trims and parses supported browser names case-insensitively.
    /// </summary>
    /// <param name="rawValue">The raw browser name under test.</param>
    /// <param name="expected">The expected parsed <see cref="PlaywrightBrowserEngine"/>.</param>
    [Theory]
    [Trait("Member", "ParseBrowserEngine")]
    [InlineData("chromium", PlaywrightBrowserEngine.Chromium)]
    [InlineData("CHROMIUM", PlaywrightBrowserEngine.Chromium)]
    [InlineData("  chromium  ", PlaywrightBrowserEngine.Chromium)]
    [InlineData("firefox", PlaywrightBrowserEngine.Firefox)]
    [InlineData("Firefox", PlaywrightBrowserEngine.Firefox)]
    [InlineData(" webkit ", PlaywrightBrowserEngine.WebKit)]
    [InlineData("WebKit", PlaywrightBrowserEngine.WebKit)]
    public void ParseBrowserEngineWhenValidNameReturnsExpectedEngine(string rawValue, PlaywrightBrowserEngine expected)
    {
        PlaywrightBrowserEngine result = PlaywrightBrowserSelection.ParseBrowserEngine(rawValue);

        _ = result.Should().Be(expected);
    }

    /// <summary>
    /// Verifies that <see cref="PlaywrightBrowserSelection.ParseBrowserEngine"/> throws an <see cref="ArgumentException"/> listing valid values when given an unrecognized browser name.
    /// </summary>
    /// <param name="rawValue">The unrecognized browser name under test.</param>
    [Theory]
    [Trait("Member", "ParseBrowserEngine")]
    [InlineData("edge")]
    [InlineData("safari")]
    [InlineData("chrome")]
    public void ParseBrowserEngineWhenUnrecognizedNameThrowsArgumentException(string rawValue)
    {
        Action action = () => PlaywrightBrowserSelection.ParseBrowserEngine(rawValue);

        _ = action.Should().Throw<ArgumentException>()
            .WithParameterName(nameof(rawValue))
            .WithMessage("*chromium*firefox*webkit*");
    }

    #endregion

    #region ToCliName

    /// <summary>
    /// Verifies that <see cref="PlaywrightBrowserSelection.ToCliName"/> maps each defined engine to its Playwright CLI name.
    /// </summary>
    /// <param name="engine">The browser engine under test.</param>
    /// <param name="expectedCliName">The expected Playwright CLI browser name.</param>
    [Theory]
    [Trait("Member", "ToCliName")]
    [InlineData(PlaywrightBrowserEngine.Chromium, "chromium")]
    [InlineData(PlaywrightBrowserEngine.Firefox, "firefox")]
    [InlineData(PlaywrightBrowserEngine.WebKit, "webkit")]
    public void ToCliNameWhenDefinedEngineReturnsExpectedCliName(PlaywrightBrowserEngine engine, string expectedCliName)
    {
        string result = PlaywrightBrowserSelection.ToCliName(engine);

        _ = result.Should().Be(expectedCliName);
    }

    /// <summary>
    /// Verifies that <see cref="PlaywrightBrowserSelection.ToCliName"/> throws an <see cref="ArgumentOutOfRangeException"/> for an undefined enum value.
    /// </summary>
    [Fact]
    [Trait("Member", "ToCliName")]
    public void ToCliNameWhenUndefinedEngineThrowsArgumentOutOfRangeException()
    {
        Action action = () => PlaywrightBrowserSelection.ToCliName((PlaywrightBrowserEngine)999);

        _ = action.Should().Throw<ArgumentOutOfRangeException>()
            .WithParameterName("engine");
    }

    #endregion

    #region GetBrowserType

    /// <summary>
    /// Verifies that <see cref="PlaywrightBrowserSelection.GetBrowserType"/> throws an <see cref="ArgumentNullException"/> when <c>playwright</c> is <see langword="null"/>.
    /// </summary>
    [Fact]
    [Trait("Member", "GetBrowserType")]
    public void GetBrowserTypeWhenPlaywrightIsNullThrowsArgumentNullException()
    {
        Action action = () => PlaywrightBrowserSelection.GetBrowserType(null!, PlaywrightBrowserEngine.Chromium);

        _ = action.Should().Throw<ArgumentNullException>()
            .WithParameterName("playwright");
    }

    /// <summary>
    /// Verifies that <see cref="PlaywrightBrowserSelection.GetBrowserType"/> returns the matching <see cref="IBrowserType"/> property from <see cref="IPlaywright"/>.
    /// </summary>
    /// <param name="engine">The browser engine under test.</param>
    [Theory]
    [Trait("Member", "GetBrowserType")]
    [InlineData(PlaywrightBrowserEngine.Chromium)]
    [InlineData(PlaywrightBrowserEngine.Firefox)]
    [InlineData(PlaywrightBrowserEngine.WebKit)]
    public void GetBrowserTypeWhenDefinedEngineReturnsMatchingBrowserType(PlaywrightBrowserEngine engine)
    {
        using StubPlaywright playwright = CreateStubPlaywright(
            out IBrowserType chromium,
            out IBrowserType firefox,
            out IBrowserType webkit);

        IBrowserType result = PlaywrightBrowserSelection.GetBrowserType(playwright, engine);

        IBrowserType expected = engine switch
        {
            PlaywrightBrowserEngine.Chromium => chromium,
            PlaywrightBrowserEngine.Firefox => firefox,
            PlaywrightBrowserEngine.WebKit => webkit,
            _ => throw new ArgumentOutOfRangeException(nameof(engine)),
        };

        _ = result.Should().BeSameAs(expected);
    }

    /// <summary>
    /// Verifies that <see cref="PlaywrightBrowserSelection.GetBrowserType"/> throws an <see cref="ArgumentOutOfRangeException"/> for an undefined enum value.
    /// </summary>
    [Fact]
    [Trait("Member", "GetBrowserType")]
    public void GetBrowserTypeWhenUndefinedEngineThrowsArgumentOutOfRangeException()
    {
        using StubPlaywright playwright = CreateStubPlaywright(out _, out _, out _);

        Action action = () => PlaywrightBrowserSelection.GetBrowserType(playwright, (PlaywrightBrowserEngine)999);

        _ = action.Should().Throw<ArgumentOutOfRangeException>()
            .WithParameterName("engine");
    }

    #endregion

    /// <summary>
    /// Creates an <see cref="IPlaywright"/> stub exposing distinct <see cref="IBrowserType"/> instances for Chromium, Firefox, and WebKit.
    /// </summary>
    /// <param name="chromium">Receives the stub Chromium <see cref="IBrowserType"/> instance.</param>
    /// <param name="firefox">Receives the stub Firefox <see cref="IBrowserType"/> instance.</param>
    /// <param name="webkit">Receives the stub WebKit <see cref="IBrowserType"/> instance.</param>
    /// <returns>A <see cref="StubPlaywright"/> stub instance.</returns>
    private static StubPlaywright CreateStubPlaywright(
        out IBrowserType chromium,
        out IBrowserType firefox,
        out IBrowserType webkit)
    {
        chromium = new StubBrowserType("chromium");
        firefox = new StubBrowserType("firefox");
        webkit = new StubBrowserType("webkit");

        return new StubPlaywright(chromium, firefox, webkit);
    }

    /// <summary>
    /// Minimal <see cref="IPlaywright"/> test double exposing distinct browser type instances.
    /// </summary>
    /// <param name="chromium">The Chromium <see cref="IBrowserType"/> stub.</param>
    /// <param name="firefox">The Firefox <see cref="IBrowserType"/> stub.</param>
    /// <param name="webkit">The WebKit <see cref="IBrowserType"/> stub.</param>
    private sealed class StubPlaywright(IBrowserType chromium, IBrowserType firefox, IBrowserType webkit) : IPlaywright
    {
        /// <inheritdoc />
        public IBrowserType Chromium { get; } = chromium;

        /// <inheritdoc />
        public IBrowserType Firefox { get; } = firefox;

        /// <inheritdoc />
        public IBrowserType Webkit { get; } = webkit;

        /// <inheritdoc />
        public ISelectors Selectors => throw new NotSupportedException();

        /// <inheritdoc />
        public IAPIRequest APIRequest => throw new NotSupportedException();

        /// <inheritdoc />
        public IReadOnlyDictionary<string, BrowserNewContextOptions> Devices => throw new NotSupportedException();

        /// <inheritdoc />
        public IBrowserType this[string browserType] => throw new NotSupportedException();

        /// <inheritdoc />
        public void Dispose()
        {
        }
    }

    /// <summary>
    /// Minimal <see cref="IBrowserType"/> test double for identity comparisons.
    /// </summary>
    /// <param name="name">The browser type name.</param>
    private sealed class StubBrowserType(string name) : IBrowserType
    {
        /// <inheritdoc />
        public string Name { get; } = name;

        /// <inheritdoc />
        public string ExecutablePath => throw new NotSupportedException();

        /// <inheritdoc />
        public Task<IBrowser> LaunchAsync(BrowserTypeLaunchOptions? options = null) =>
            throw new NotSupportedException();

        /// <inheritdoc />
        public Task<IBrowserContext> LaunchPersistentContextAsync(
            string userDataDir,
            BrowserTypeLaunchPersistentContextOptions? options = null) =>
            throw new NotSupportedException();

        /// <inheritdoc />
        public Task<IBrowser> ConnectAsync(string wsEndpoint, BrowserTypeConnectOptions? options = null) =>
            throw new NotSupportedException();

        /// <inheritdoc />
        public Task<IBrowser> ConnectOverCDPAsync(
            string endpointURL,
            BrowserTypeConnectOverCDPOptions? options = null) =>
            throw new NotSupportedException();
    }
}
