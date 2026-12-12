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

using Microsoft.AspNetCore.Http;
using StreamActions.Core.Auth;
using StreamActions.Core.Entities.Auth;
using StreamActions.Core.Entities.Configuration;
using StreamActions.Core.Workspaces;
using StreamActions.Web.Security;
using System.Security.Claims;

namespace StreamActions.Web.Services;

/// <summary>
/// Resolves the effective <see cref="UiThemeMode"/> and HTML <c>data-theme</c> attribute value
/// from cookies, authenticated user preferences, and instance defaults.
/// </summary>
internal static class ThemePreferenceResolver
{
    /// <summary>
    /// Cookie name storing the user's explicit UI color theme preference.
    /// </summary>
    public const string ThemeCookieName = "StreamActions.Theme";

    /// <summary>
    /// Resolves the active <see cref="UiThemeMode"/> using the precedence:
    /// <c>StreamActions.Theme</c> cookie -&gt; <see cref="PanelUser.PreferredTheme"/> -&gt; <see cref="InstanceSettings.DefaultTheme"/> -&gt; <see cref="UiThemeMode.SystemDefault"/>.
    /// </summary>
    /// <param name="httpContext">Optional current HTTP context.</param>
    /// <param name="principal">Optional authenticated claims principal.</param>
    /// <param name="panelUserStore">Optional panel user store.</param>
    /// <param name="instanceSettingsService">Optional instance settings service.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The resolved <see cref="UiThemeMode"/>.</returns>
    public static async ValueTask<UiThemeMode> ResolveThemeAsync(
        HttpContext? httpContext,
        ClaimsPrincipal? principal,
        IPanelUserStore? panelUserStore,
        IInstanceSettingsService? instanceSettingsService,
        CancellationToken cancellationToken = default)
    {
        if (httpContext is not null
            && httpContext.Request.Cookies.TryGetValue(ThemeCookieName, out string? cookieTheme)
            && TryParseTheme(cookieTheme, out UiThemeMode fromCookie))
        {
            return fromCookie;
        }

        ClaimsPrincipal? effectivePrincipal = principal ?? httpContext?.User;
        if (effectivePrincipal?.Identity?.IsAuthenticated == true
            && panelUserStore is not null
            && AuthClaims.GetPanelUserId(effectivePrincipal) is Guid userId)
        {
            PanelUser? user = await panelUserStore.GetByIdAsync(userId, cancellationToken).ConfigureAwait(false);
            if (user?.PreferredTheme is UiThemeMode userTheme)
            {
                return userTheme;
            }
        }

        if (instanceSettingsService is not null)
        {
            InstanceSettings settings = await instanceSettingsService.GetAsync(cancellationToken).ConfigureAwait(false);
            return settings.DefaultTheme;
        }

        return UiThemeMode.SystemDefault;
    }

    /// <summary>
    /// Attempts to parse a string representation (<c>system</c>, <c>dark</c>, <c>light</c>, or enum name) into <see cref="UiThemeMode"/>.
    /// </summary>
    /// <param name="rawTheme">The raw theme value.</param>
    /// <param name="themeMode">When successful, the parsed <see cref="UiThemeMode"/>.</param>
    /// <returns><see langword="true"/> if parsed successfully; otherwise, <see langword="false"/>.</returns>
    public static bool TryParseTheme(string? rawTheme, out UiThemeMode themeMode)
    {
        themeMode = UiThemeMode.SystemDefault;
        if (string.IsNullOrWhiteSpace(rawTheme))
        {
            return false;
        }

        string trimmed = rawTheme.Trim();
        if (string.Equals(trimmed, "system", StringComparison.OrdinalIgnoreCase)
            || string.Equals(trimmed, nameof(UiThemeMode.SystemDefault), StringComparison.OrdinalIgnoreCase))
        {
            themeMode = UiThemeMode.SystemDefault;
            return true;
        }

        if (string.Equals(trimmed, "dark", StringComparison.OrdinalIgnoreCase))
        {
            themeMode = UiThemeMode.Dark;
            return true;
        }

        if (string.Equals(trimmed, "light", StringComparison.OrdinalIgnoreCase))
        {
            themeMode = UiThemeMode.Light;
            return true;
        }

        return false;
    }

    /// <summary>
    /// Converts a <see cref="UiThemeMode"/> into its HTML <c>data-theme</c> attribute string (<c>system</c>, <c>dark</c>, or <c>light</c>).
    /// </summary>
    /// <param name="mode">The theme mode.</param>
    /// <returns>The normalized theme token string.</returns>
    public static string ToAttributeValue(UiThemeMode mode) => mode switch
    {
        UiThemeMode.Dark => "dark",
        UiThemeMode.Light => "light",
        UiThemeMode.SystemDefault => "system",
        _ => "system",
    };
}
