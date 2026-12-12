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
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Net.Http.Headers;
using StreamActions.Core.Auth;
using StreamActions.Core.Entities.Auth;
using StreamActions.Core.Entities.Configuration;
using StreamActions.Core.Entities.Workspaces;
using StreamActions.Core.Workspaces;
using StreamActions.Web.Security;
using System.Globalization;

namespace StreamActions.Web.Localization;

/// <summary>
/// Middleware and helper methods for resolving <see cref="CultureInfo.CurrentCulture"/> and
/// <see cref="CultureInfo.CurrentUICulture"/> per request across admin/panel and public portal routes.
/// </summary>
internal sealed class UiCultureResolutionMiddleware
{
    /// <summary>
    /// Cookie name storing the user's explicit UI culture override.
    /// </summary>
    public const string CultureCookieName = "StreamActions.Culture";

    /// <summary>
    /// Default fallback BCP-47 culture code.
    /// </summary>
    public const string FallbackCulture = "en-US";

    /// <summary>
    /// The next middleware delegate in the pipeline.
    /// </summary>
    private readonly RequestDelegate _next;

    /// <summary>
    /// Initializes a new instance of the <see cref="UiCultureResolutionMiddleware"/> class.
    /// </summary>
    /// <param name="next">The next middleware delegate.</param>
    public UiCultureResolutionMiddleware(RequestDelegate next)
    {
        ArgumentNullException.ThrowIfNull(next);
        this._next = next;
    }

    /// <summary>
    /// Resolves and applies <see cref="CultureInfo.CurrentCulture"/> and <see cref="CultureInfo.CurrentUICulture"/>
    /// for the duration of the HTTP request.
    /// </summary>
    /// <param name="context">The current HTTP context.</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous middleware execution.</returns>
    public async Task InvokeAsync(HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        CultureInfo resolved = await ResolveCultureAsync(context).ConfigureAwait(false);
        CultureInfo previousCulture = CultureInfo.CurrentCulture;
        CultureInfo previousUiCulture = CultureInfo.CurrentUICulture;

        CultureInfo.CurrentCulture = resolved;
        CultureInfo.CurrentUICulture = resolved;
        try
        {
            await this._next(context).ConfigureAwait(false);
        }
        finally
        {
            CultureInfo.CurrentCulture = previousCulture;
            CultureInfo.CurrentUICulture = previousUiCulture;
        }
    }

    /// <summary>
    /// Validates a candidate BCP-47 culture code and returns its <see cref="CultureInfo"/> when valid and non-invariant.
    /// </summary>
    /// <param name="candidate">The candidate culture tag.</param>
    /// <param name="culture">When successful, the resolved <see cref="CultureInfo"/>.</param>
    /// <returns><see langword="true"/> if <paramref name="candidate"/> is a valid specific or neutral culture tag; otherwise, <see langword="false"/>.</returns>
    internal static bool TryParseValidCulture(string? candidate, out CultureInfo culture)
    {
        culture = CultureInfo.InvariantCulture;
        if (string.IsNullOrWhiteSpace(candidate))
        {
            return false;
        }

        string trimmed = candidate.Trim();
        if (trimmed.Length > 32 || trimmed.Contains('*', StringComparison.Ordinal))
        {
            return false;
        }

        try
        {
            CultureInfo parsed = CultureInfo.GetCultureInfo(trimmed);
            if (string.IsNullOrEmpty(parsed.Name))
            {
                return false;
            }

            culture = parsed;
            return true;
        }
        catch (CultureNotFoundException)
        {
            return false;
        }
    }

    /// <summary>
    /// Resolves the effective request <see cref="CultureInfo"/> using the route-specific fallback precedence.
    /// </summary>
    /// <param name="context">The current HTTP context.</param>
    /// <returns>The resolved <see cref="CultureInfo"/>.</returns>
    private static async ValueTask<CultureInfo> ResolveCultureAsync(HttpContext context)
    {
        // 1. StreamActions.Culture cookie (applies first to both Admin/Panel and Public Portal routes).
        if (context.Request.Cookies.TryGetValue(CultureCookieName, out string? cookieCulture)
            && TryParseValidCulture(cookieCulture, out CultureInfo fromCookie))
        {
            return fromCookie;
        }

        string? publicSlug = TryExtractPublicPortalSlug(context.Request.Path);
        if (publicSlug is not null)
        {
            // Public Portal precedence: cookie -> Accept-Language -> workspace BotCulture -> InstanceSettings.DefaultUiCulture -> "en-US".
            if (TryResolveFromAcceptLanguage(context.Request, out CultureInfo fromAcceptLanguage))
            {
                return fromAcceptLanguage;
            }

            IWorkspaceStore? workspaceStore = context.RequestServices.GetService<IWorkspaceStore>();
            if (workspaceStore is not null)
            {
                IReadOnlyList<Workspace> workspaces = await workspaceStore
                    .GetAllAsync(context.RequestAborted)
                    .ConfigureAwait(false);
                Workspace? match = workspaces.FirstOrDefault(w =>
                    string.Equals(w.Slug, publicSlug, StringComparison.OrdinalIgnoreCase));
                if (match is not null && TryParseValidCulture(match.BotCulture, out CultureInfo fromBotCulture))
                {
                    return fromBotCulture;
                }
            }
        }
        else
        {
            // Admin/Panel precedence: cookie -> PanelUser.PreferredCulture -> Accept-Language -> InstanceSettings.DefaultUiCulture -> "en-US".
            if (context.User.Identity?.IsAuthenticated == true
                && AuthClaims.GetPanelUserId(context.User) is Guid userId)
            {
                IPanelUserStore? userStore = context.RequestServices.GetService<IPanelUserStore>();
                if (userStore is not null)
                {
                    PanelUser? user = await userStore
                        .GetByIdAsync(userId, context.RequestAborted)
                        .ConfigureAwait(false);
                    if (user is not null && TryParseValidCulture(user.PreferredCulture, out CultureInfo fromUser))
                    {
                        return fromUser;
                    }
                }
            }

            if (TryResolveFromAcceptLanguage(context.Request, out CultureInfo fromAcceptLanguage))
            {
                return fromAcceptLanguage;
            }
        }

        IInstanceSettingsService? settingsService = context.RequestServices.GetService<IInstanceSettingsService>();
        if (settingsService is not null)
        {
            InstanceSettings settings = await settingsService
                .GetAsync(context.RequestAborted)
                .ConfigureAwait(false);
            if (TryParseValidCulture(settings.DefaultUiCulture, out CultureInfo fromInstance))
            {
                return fromInstance;
            }
        }

        return CultureInfo.GetCultureInfo(FallbackCulture);
    }

    /// <summary>
    /// Extracts the public workspace portal slug from paths matching <c>/c/{slug}/...</c>.
    /// </summary>
    /// <param name="path">The request path.</param>
    /// <returns>The portal slug if matched; otherwise, <see langword="null"/>.</returns>
    private static string? TryExtractPublicPortalSlug(PathString path)
    {
        if (!path.HasValue || path.Value is not string value)
        {
            return null;
        }

        if (!value.StartsWith("/c/", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        ReadOnlySpan<char> remainder = value.AsSpan(3);
        int slashIndex = remainder.IndexOf('/');
        ReadOnlySpan<char> slug = slashIndex >= 0 ? remainder[..slashIndex] : remainder;
        return slug.IsWhiteSpace() ? null : slug.ToString();
    }

    /// <summary>
    /// Parses the HTTP <c>Accept-Language</c> header ordered by quality value and returns the first valid culture.
    /// </summary>
    /// <param name="request">The HTTP request.</param>
    /// <param name="culture">When successful, the matched <see cref="CultureInfo"/>.</param>
    /// <returns><see langword="true"/> if a valid culture was resolved; otherwise, <see langword="false"/>.</returns>
    private static bool TryResolveFromAcceptLanguage(HttpRequest request, out CultureInfo culture)
    {
        culture = CultureInfo.InvariantCulture;
        IList<StringWithQualityHeaderValue> languages = request.GetTypedHeaders().AcceptLanguage;
        if (languages.Count == 0)
        {
            return false;
        }

        foreach (StringWithQualityHeaderValue entry in languages.OrderByDescending(static l => l.Quality ?? 1.0))
        {
            if (entry.Quality == 0)
            {
                continue;
            }

            string? value = entry.Value.Value;
            if (TryParseValidCulture(value, out culture))
            {
                return true;
            }
        }

        return false;
    }
}
