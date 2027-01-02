/*
 * This file is part of StreamActions.
 * Copyright © 2019-2027 StreamActions Team (streamactions.github.io)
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

namespace StreamActions.Web.Security;

/// <summary>
/// Middleware that applies Content-Security-Policy and browser hardening response headers across web panel routes.
/// </summary>
internal sealed class SecurityHeadersMiddleware
{
    /// <summary>
    /// The Content-Security-Policy applied to panel routes, blocking framing and inline scripts.
    /// </summary>
    private const string _panelCsp =
        "default-src 'self'; object-src 'none'; frame-ancestors 'none'; img-src 'self' data:; style-src 'self' 'unsafe-inline'; script-src 'self'";

    /// <summary>
    /// The Content-Security-Policy applied to <c>/ytplayer</c> routes, preserving <see cref="_panelCsp"/> while allowing privacy-enhanced YouTube embed frames.
    /// </summary>
    private const string _ytPlayerCsp =
        _panelCsp + "; frame-src https://www.youtube-nocookie.com";

    /// <summary>
    /// The Content-Security-Policy applied to <c>/overlay/</c> routes without <c>frame-ancestors 'none'</c>.
    /// </summary>
    private const string _overlayCsp =
        "default-src 'self'; object-src 'none'; img-src 'self' data:; style-src 'self' 'unsafe-inline'; script-src 'self'";

    /// <summary>
    /// The next middleware delegate in the ASP.NET Core request pipeline.
    /// </summary>
    private readonly RequestDelegate _next;

    /// <summary>
    /// Initializes a new instance of the <see cref="SecurityHeadersMiddleware"/> class.
    /// </summary>
    /// <param name="next">The next middleware delegate.</param>
    public SecurityHeadersMiddleware(RequestDelegate next)
    {
        ArgumentNullException.ThrowIfNull(next);
        this._next = next;
    }

    /// <summary>
    /// Attaches security response headers for the current HTTP request and invokes the next middleware.
    /// </summary>
    /// <param name="context">The current HTTP context.</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous middleware execution.</returns>
    public Task InvokeAsync(HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        bool isOverlayRoute = context.Request.Path.StartsWithSegments("/overlay", StringComparison.OrdinalIgnoreCase);
        bool isYtPlayerRoute = context.Request.Path.StartsWithSegments("/ytplayer", StringComparison.OrdinalIgnoreCase);

        context.Response.OnStarting(static state =>
        {
            (HttpResponse response, bool isOverlay, bool isYtPlayer) = ((HttpResponse, bool, bool))state;
            IHeaderDictionary headers = response.Headers;
            headers.XContentTypeOptions = "nosniff";
            headers["Referrer-Policy"] = "strict-origin-when-cross-origin";

            if (isOverlay)
            {
                if (string.IsNullOrWhiteSpace(headers.ContentSecurityPolicy.ToString()))
                {
                    headers.ContentSecurityPolicy = _overlayCsp;
                }
            }
            else
            {
                headers.ContentSecurityPolicy = isYtPlayer ? _ytPlayerCsp : _panelCsp;
                headers.XFrameOptions = "DENY";
            }

            return Task.CompletedTask;
        }, (context.Response, isOverlayRoute, isYtPlayerRoute));

        return this._next(context);
    }
}
