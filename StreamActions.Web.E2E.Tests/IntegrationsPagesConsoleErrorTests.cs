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

namespace StreamActions.Web.E2E.Tests;

/// <summary>
/// Unit tests for <see cref="IntegrationsPagesE2ETests.IsKnownSharedShellConsoleError"/>.
/// </summary>
public sealed class IntegrationsPagesConsoleErrorTests
{
    #region IsKnownSharedShellConsoleError

    /// <summary>
    /// Verifies that <see cref="IntegrationsPagesE2ETests.IsKnownSharedShellConsoleError"/> returns <see langword="true"/>
    /// for known shared-shell CSP notices across Chromium, Firefox, and WebKit as well as the optional hot-reload settings probe 404.
    /// </summary>
    /// <param name="text">The browser console error text under test.</param>
    /// <param name="location">The reported source location string under test.</param>
    /// <param name="routePath">The route path under test.</param>
    [Theory]
    [Trait("Member", "IsKnownSharedShellConsoleError")]
    [InlineData(
        "Failed to load resource: the server responded with a status of 404 (Not Found)",
        "http://127.0.0.1:50529/_framework/dotnet-browser-tools/hot-reload-settings.json",
        "/integrations/tips")]
    [InlineData(
        "Executing inline script violates the following Content Security Policy directive 'script-src 'self''.",
        "http://127.0.0.1:50529/integrations/tips:9:30",
        "/integrations/tips")]
    [InlineData(
        "Executing inline event handler violates the following Content Security Policy directive 'script-src 'self''.",
        "http://127.0.0.1:50529/integrations/tips:0:1",
        "/integrations/tips")]
    [InlineData(
        "Executing inline event handler violates the following Content Security Policy directive 'script-src 'self''.",
        "http://127.0.0.1:50529/_framework/blazor.web.69gtqladhm.js:1:35856",
        "/integrations/tips")]
    [InlineData(
        "[JavaScript Error: \"Content-Security-Policy: The page\u2019s settings blocked an inline script (script-src-elem) from being executed because it violates the following directive: \u201Cscript-src 'self'\u201D. Consider using a hash ('sha256-...') or a nonce.\" {file: \"http://127.0.0.1:50529/integrations/tips\" line: 9}]",
        "http://127.0.0.1:50529/integrations/tips:9:30",
        "/integrations/tips")]
    [InlineData(
        "[JavaScript Error: \"Content-Security-Policy: The page's settings blocked an inline script (script-src-elem) from being executed because it violates the following directive: \"script-src 'self'\". Consider using a hash ('sha256-...') or a nonce.\" {file: \"http://127.0.0.1:50529/integrations/tips\" line: 9}]",
        "http://127.0.0.1:50529/Integrations/Tips:9:30",
        "/integrations/tips")]
    [InlineData(
        "[JavaScript Error: \"Content-Security-Policy: The page\u2019s settings blocked an event handler (script-src-attr) from being executed because it violates the following directive: \u201Cscript-src 'self'\u201D. Consider using a hash ('sha256-...') together with 'unsafe-hashes'.\nSource: this.form.submit()\" {file: \"http://127.0.0.1:50529/integrations/tips\" line: 0}]",
        "http://127.0.0.1:50529/integrations/tips:0:1",
        "/integrations/tips")]
    [InlineData(
        "[JavaScript Error: \"Content-Security-Policy: The page\u2019s settings blocked an event handler (script-src-attr) from being executed because it violates the following directive: \u201Cscript-src 'self'\u201D. Consider using a hash ('sha256-...') together with 'unsafe-hashes'.\" {file: \"http://127.0.0.1:50529/_framework/blazor.web.69gtqladhm.js\" line: 1}]",
        "http://127.0.0.1:50529/_framework/blazor.web.69gtqladhm.js:1:35856",
        "/integrations/tips")]
    [InlineData(
        "Refused to execute a script because its hash, its nonce, or 'unsafe-inline' does not appear in the script-src directive of the Content Security Policy.",
        "http://127.0.0.1:65399/integrations/tips:8:29",
        "/integrations/tips")]
    [InlineData(
        "Refused to execute a script because its hash, its nonce, or 'unsafe-inline' does not appear in the script-src directive of the Content Security Policy.",
        "http://127.0.0.1:65399/_framework/blazor.web.69gtqladhm.js:1:35856",
        "/integrations/social")]
    public void IsKnownSharedShellConsoleErrorWhenKnownSharedShellNoticeReturnsTrue(string text, string location, string routePath)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(location);

        bool result = IntegrationsPagesE2ETests.IsKnownSharedShellConsoleError(text, location, routePath);

        _ = result.Should().BeTrue("known shared-shell CSP notices and the optional hot-reload probe 404 should be excluded");
    }

    /// <summary>
    /// Verifies that <see cref="IntegrationsPagesE2ETests.IsKnownSharedShellConsoleError"/> returns <see langword="false"/>
    /// for unrelated CSP violations, mismatched locations, non-matching event handler sources, and general runtime errors.
    /// </summary>
    /// <param name="text">The browser console error text under test.</param>
    /// <param name="location">The reported source location string under test.</param>
    /// <param name="routePath">The route path under test.</param>
    [Theory]
    [Trait("Member", "IsKnownSharedShellConsoleError")]
    [InlineData(
        "Executing inline script violates the following Content Security Policy directive 'script-src 'self''.",
        "http://127.0.0.1:50529/js/custom.js:12:3",
        "/integrations/tips")]
    [InlineData(
        "Executing inline script violates the following Content Security Policy directive 'script-src 'self''.",
        "http://127.0.0.1:50529/_framework/blazor.web.69gtqladhm.js:1:10",
        "/integrations/tips")]
    [InlineData(
        "Executing inline event handler violates the following Content Security Policy directive 'script-src 'self''.",
        "http://127.0.0.1:50529/js/custom.js:12:3",
        "/integrations/tips")]
    [InlineData(
        "Executing inline script violates the following Content Security Policy directive 'script-src 'self' https://cdn.example.com'.",
        "http://127.0.0.1:50529/integrations/tips:9:30",
        "/integrations/tips")]
    [InlineData(
        "[JavaScript Error: \"Content-Security-Policy: The page\u2019s settings blocked an inline script (script-src-elem) from being executed because it violates the following directive: \u201Cscript-src 'self'\u201D. Consider using a hash ('sha256-...') or a nonce.\" {file: \"http://127.0.0.1:50529/integrations/social\" line: 9}]",
        "http://127.0.0.1:50529/integrations/social:9:30",
        "/integrations/tips")]
    [InlineData(
        "[JavaScript Error: \"Content-Security-Policy: The page\u2019s settings blocked an inline script (script-src-elem) from being executed because it violates the following directive: \u201Cscript-src 'self'\u201D. Consider using a hash ('sha256-...') or a nonce.\" {file: \"http://127.0.0.1:50529/_framework/blazor.web.69gtqladhm.js\" line: 1}]",
        "http://127.0.0.1:50529/_framework/blazor.web.69gtqladhm.js:1:10",
        "/integrations/tips")]
    [InlineData(
        "[JavaScript Error: \"Content-Security-Policy: The page\u2019s settings blocked an event handler (script-src-attr) from being executed because it violates the following directive: \u201Cscript-src 'self'\u201D. Consider using a hash ('sha256-...') together with 'unsafe-hashes'.\" {file: \"http://127.0.0.1:50529/js/custom.js\" line: 12}]",
        "http://127.0.0.1:50529/js/custom.js:12:3",
        "/integrations/tips")]
    [InlineData(
        "[JavaScript Error: \"Content-Security-Policy: The page\u2019s settings blocked an event handler (script-src-attr) from being executed because it violates the following directive: \u201Cscript-src 'self'\u201D. Consider using a hash ('sha256-...') together with 'unsafe-hashes'.\nSource: alert(1)\" {file: \"http://127.0.0.1:50529/integrations/tips\" line: 0}]",
        "http://127.0.0.1:50529/integrations/tips:0:1",
        "/integrations/tips")]
    [InlineData(
        "[JavaScript Error: \"Content-Security-Policy: The page\u2019s settings blocked an event handler (script-src-attr) from being executed because it violates the following directive: \u201Cscript-src 'self'\u201D. Consider using a hash ('sha256-...') together with 'unsafe-hashes'.\nSource: this.form.submit(); alert(1)\" {file: \"http://127.0.0.1:50529/integrations/tips\" line: 0}]",
        "http://127.0.0.1:50529/integrations/tips:0:1",
        "/integrations/tips")]
    [InlineData(
        "[JavaScript Error: \"Content-Security-Policy: The page\u2019s settings blocked an inline style (style-src-elem) from being executed because it violates the following directive: \u201Cstyle-src 'self'\u201D.\" {file: \"http://127.0.0.1:50529/integrations/tips\" line: 4}]",
        "http://127.0.0.1:50529/integrations/tips:4:1",
        "/integrations/tips")]
    [InlineData(
        "[JavaScript Error: \"Content-Security-Policy: The page\u2019s settings blocked an inline script (script-src-elem) from being executed because it violates the following directive: \u201Cscript-src 'self' https://cdn.example.com\u201D.\" {file: \"http://127.0.0.1:50529/integrations/tips\" line: 9}]",
        "http://127.0.0.1:50529/integrations/tips:9:30",
        "/integrations/tips")]
    [InlineData(
        "[JavaScript Error: \"TypeError: value is null\" {file: \"http://127.0.0.1:50529/integrations/tips\" line: 20}]",
        "http://127.0.0.1:50529/integrations/tips:20:5",
        "/integrations/tips")]
    [InlineData(
        "Refused to execute a script because its hash, its nonce, or 'unsafe-inline' does not appear in the script-src directive of the Content Security Policy.",
        "http://127.0.0.1:65399/js/custom.js:8:29",
        "/integrations/tips")]
    [InlineData(
        "Refused to execute a script because its hash, its nonce, or 'unsafe-inline' does not appear in the script-src directive of the Content Security Policy.",
        "http://127.0.0.1:65399/integrations/social:8:29",
        "/integrations/tips")]
    [InlineData(
        "Refused to apply a style because its hash, its nonce, or 'unsafe-inline' does not appear in the style-src directive of the Content Security Policy.",
        "http://127.0.0.1:65399/integrations/tips:8:29",
        "/integrations/tips")]
    [InlineData(
        "Uncaught TypeError: Cannot read properties of null (reading 'appendChild')",
        "http://127.0.0.1:50529/integrations/tips:14:2",
        "/integrations/tips")]
    [InlineData(
        "Failed to load resource: the server responded with a status of 404 (Not Found)",
        "http://127.0.0.1:50529/api/integrations/tips",
        "/integrations/tips")]
    [InlineData(
        "Failed to load resource: the server responded with a status of 500 (Internal Server Error)",
        "http://127.0.0.1:50529/_framework/dotnet-browser-tools/hot-reload-settings.json",
        "/integrations/tips")]
    public void IsKnownSharedShellConsoleErrorWhenUnrelatedErrorReturnsFalse(string text, string location, string routePath)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(location);

        bool result = IntegrationsPagesE2ETests.IsKnownSharedShellConsoleError(text, location, routePath);

        _ = result.Should().BeFalse("unrelated CSP violations and runtime errors must still fail the E2E tests");
    }

    #endregion
}
