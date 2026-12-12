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

using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using StreamActions.Core.Auth;
using StreamActions.Core.Entities.Auth;
using StreamActions.Core.Entities.Configuration;
using StreamActions.Web.Localization;
using StreamActions.Web.Security;
using StreamActions.Web.Services;
using System.Globalization;

namespace StreamActions.Web.Endpoints;

/// <summary>
/// Maps HTTP endpoints for switching UI culture (<c>/culture/set</c>) and theme (<c>/theme/set</c>) preferences
/// with strict local-URL redirect validation.
/// </summary>
internal static class UiPreferenceEndpoints
{
    /// <summary>
    /// Lifetime for non-sensitive UI preference cookies.
    /// </summary>
    private static readonly TimeSpan _preferenceCookieLifetime = TimeSpan.FromDays(365);

    /// <summary>
    /// Maps <c>GET/POST /culture/set</c> and <c>POST /theme/set</c>.
    /// </summary>
    /// <param name="endpoints">The endpoint route builder.</param>
    /// <returns>The configured <see cref="IEndpointRouteBuilder"/>.</returns>
    internal static IEndpointRouteBuilder MapUiPreferenceEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        _ = endpoints.MapGet("/culture/set", HandleCultureSetGetAsync);
        _ = endpoints.MapPost("/culture/set", HandleCultureSetPostAsync);
        _ = endpoints.MapPost("/theme/set", HandleThemeSetPostAsync);

        return endpoints;
    }

    /// <summary>
    /// Handles <c>GET /culture/set</c> preference updates and redirects to a validated local URL.
    /// </summary>
    /// <param name="httpContext">The current HTTP context.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A redirect to the validated local return URL or a validation error.</returns>
    private static Task<IResult> HandleCultureSetGetAsync(
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        string? culture = httpContext.Request.Query["culture"].FirstOrDefault();
        string? returnUrl = httpContext.Request.Query["returnUrl"].FirstOrDefault();
        return ApplyCultureAndRedirectAsync(httpContext, culture, returnUrl, cancellationToken);
    }

    /// <summary>
    /// Handles <c>POST /culture/set</c> preference updates with antiforgery validation and redirects to a validated local URL.
    /// </summary>
    /// <param name="httpContext">The current HTTP context.</param>
    /// <param name="antiforgery">The antiforgery validation service.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A redirect to the validated local return URL or a validation error.</returns>
    private static async Task<IResult> HandleCultureSetPostAsync(
        HttpContext httpContext,
        IAntiforgery antiforgery,
        CancellationToken cancellationToken)
    {
        if (!httpContext.Request.HasFormContentType)
        {
            return Results.StatusCode(StatusCodes.Status415UnsupportedMediaType);
        }

        try
        {
            await antiforgery.ValidateRequestAsync(httpContext).ConfigureAwait(false);
        }
        catch (AntiforgeryValidationException)
        {
            return Results.BadRequest();
        }

        IFormCollection form = await httpContext.Request.ReadFormAsync(cancellationToken).ConfigureAwait(false);
        string? culture = form["culture"].FirstOrDefault() ?? httpContext.Request.Query["culture"].FirstOrDefault();
        string? returnUrl = form["returnUrl"].FirstOrDefault() ?? httpContext.Request.Query["returnUrl"].FirstOrDefault();

        return await ApplyCultureAndRedirectAsync(httpContext, culture, returnUrl, cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>
    /// Handles <c>POST /theme/set</c> preference updates with antiforgery validation and redirects to a validated local URL.
    /// </summary>
    /// <param name="httpContext">The current HTTP context.</param>
    /// <param name="antiforgery">The antiforgery validation service.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A redirect to the validated local return URL or a validation error.</returns>
    private static async Task<IResult> HandleThemeSetPostAsync(
        HttpContext httpContext,
        IAntiforgery antiforgery,
        CancellationToken cancellationToken)
    {
        if (!httpContext.Request.HasFormContentType)
        {
            return Results.StatusCode(StatusCodes.Status415UnsupportedMediaType);
        }

        try
        {
            await antiforgery.ValidateRequestAsync(httpContext).ConfigureAwait(false);
        }
        catch (AntiforgeryValidationException)
        {
            return Results.BadRequest();
        }

        IFormCollection form = await httpContext.Request.ReadFormAsync(cancellationToken).ConfigureAwait(false);
        string? rawTheme = form["theme"].FirstOrDefault() ?? httpContext.Request.Query["theme"].FirstOrDefault();
        string? returnUrl = form["returnUrl"].FirstOrDefault() ?? httpContext.Request.Query["returnUrl"].FirstOrDefault();

        if (!ThemePreferenceResolver.TryParseTheme(rawTheme, out UiThemeMode themeMode))
        {
            return Results.BadRequest("Invalid theme selection.");
        }

        if (httpContext.User.Identity?.IsAuthenticated == true
            && AuthClaims.GetPanelUserId(httpContext.User) is Guid userId)
        {
            IPanelUserStore? userStore = httpContext.RequestServices.GetService<IPanelUserStore>();
            if (userStore is not null)
            {
                PanelUser? user = await userStore.GetByIdAsync(userId, cancellationToken).ConfigureAwait(false);
                if (user is not null)
                {
                    user.PreferredTheme = themeMode;
                    _ = await userStore.UpdateUserAsync(user, cancellationToken).ConfigureAwait(false);
                }
            }
        }

        httpContext.Response.Cookies.Append(
            ThemePreferenceResolver.ThemeCookieName,
            ThemePreferenceResolver.ToAttributeValue(themeMode),
            BuildPreferenceCookieOptions(httpContext));

        string safeReturnUrl = AuthClaims.SafeReturnUrlOrDefault(returnUrl, "/");
        return Results.Redirect(safeReturnUrl);
    }

    /// <summary>
    /// Validates <paramref name="culture"/>, persists <see cref="PanelUser.PreferredCulture"/> when authenticated,
    /// writes the <c>StreamActions.Culture</c> cookie, and redirects to a safe local URL.
    /// </summary>
    /// <param name="httpContext">The current HTTP context.</param>
    /// <param name="culture">The requested BCP-47 culture code.</param>
    /// <param name="returnUrl">The requested post-change redirect path.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A redirect to the validated local return URL or a validation error.</returns>
    private static async Task<IResult> ApplyCultureAndRedirectAsync(
        HttpContext httpContext,
        string? culture,
        string? returnUrl,
        CancellationToken cancellationToken)
    {
        if (!UiCultureResolutionMiddleware.TryParseValidCulture(culture, out CultureInfo resolvedCulture))
        {
            return Results.BadRequest("Invalid culture selection.");
        }

        if (httpContext.User.Identity?.IsAuthenticated == true
            && AuthClaims.GetPanelUserId(httpContext.User) is Guid userId)
        {
            IPanelUserStore? userStore = httpContext.RequestServices.GetService<IPanelUserStore>();
            if (userStore is not null)
            {
                PanelUser? user = await userStore.GetByIdAsync(userId, cancellationToken).ConfigureAwait(false);
                if (user is not null)
                {
                    user.PreferredCulture = resolvedCulture.Name;
                    _ = await userStore.UpdateUserAsync(user, cancellationToken).ConfigureAwait(false);
                }
            }
        }

        httpContext.Response.Cookies.Append(
            UiCultureResolutionMiddleware.CultureCookieName,
            resolvedCulture.Name,
            BuildPreferenceCookieOptions(httpContext));

        string safeReturnUrl = AuthClaims.SafeReturnUrlOrDefault(returnUrl, "/");
        return Results.Redirect(safeReturnUrl);
    }

    /// <summary>
    /// Constructs standardized <see cref="CookieOptions"/> for non-sensitive UI preference cookies.
    /// </summary>
    /// <param name="httpContext">The current HTTP context.</param>
    /// <returns>The configured <see cref="CookieOptions"/>.</returns>
    private static CookieOptions BuildPreferenceCookieOptions(HttpContext httpContext) => new()
    {
        HttpOnly = false,
        SameSite = SameSiteMode.Lax,
        Secure = httpContext.Request.IsHttps,
        IsEssential = true,
        MaxAge = _preferenceCookieLifetime,
        Path = "/",
    };
}
