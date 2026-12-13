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

using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using System.Security.Cryptography;
using System.Text.Json;

namespace StreamActions.Web.Portal;

/// <summary>
/// Protects, unprotects, reads, writes, and deletes the isolated <c>StreamActions.Viewer</c> session cookie,
/// keeping viewer sessions completely separate from <c>StreamActions.Auth</c> panel sessions.
/// </summary>
public sealed class ViewerSessionCookieHelper
{
    /// <summary>
    /// Cookie name for the isolated Public Viewer Portal session.
    /// </summary>
    public const string CookieName = "StreamActions.Viewer";

    /// <summary>
    /// Data Protection purpose string isolating viewer session cookies from all other cookies.
    /// </summary>
    public const string ProtectorPurpose = "StreamActions.ViewerSession.v1";

    /// <summary>
    /// Cookie name for short-lived protected viewer OAuth/OIDC authorization flow state.
    /// </summary>
    public const string AuthFlowCookieName = "StreamActions.ViewerAuthFlow";

    /// <summary>
    /// Data Protection purpose string isolating viewer OAuth flow cookies.
    /// </summary>
    public const string AuthFlowProtectorPurpose = "StreamActions.ViewerAuthFlow.v1";

    /// <summary>
    /// Default lifetime for an authenticated viewer portal session cookie.
    /// </summary>
    public static readonly TimeSpan DefaultSessionLifetime = TimeSpan.FromDays(7);

    /// <summary>
    /// Data protector dedicated to <see cref="CookieName"/> payloads.
    /// </summary>
    private readonly IDataProtector _protector;

    /// <summary>
    /// Time provider used to validate cookie expiration timestamps.
    /// </summary>
    private readonly TimeProvider _timeProvider;

    /// <summary>
    /// Initializes a new instance of the <see cref="ViewerSessionCookieHelper"/> class.
    /// </summary>
    /// <param name="dataProtectionProvider">The Data Protection provider.</param>
    /// <param name="timeProvider">Optional time provider; defaults to <see cref="TimeProvider.System"/>.</param>
    [ActivatorUtilitiesConstructor]
    public ViewerSessionCookieHelper(
        IDataProtectionProvider dataProtectionProvider,
        TimeProvider? timeProvider = null)
    {
        ArgumentNullException.ThrowIfNull(dataProtectionProvider);

        this._protector = dataProtectionProvider.CreateProtector(ProtectorPurpose);
        this._timeProvider = timeProvider ?? TimeProvider.System;
    }

    /// <summary>
    /// Serializes and protects a <see cref="ViewerSessionCookiePayload"/> for cookie storage.
    /// </summary>
    /// <param name="payload">The viewer session payload to protect.</param>
    /// <returns>The DataProtection-protected string value.</returns>
    public string Protect(ViewerSessionCookiePayload payload)
    {
        ArgumentNullException.ThrowIfNull(payload);

        string json = JsonSerializer.Serialize(payload);
        return this._protector.Protect(json);
    }

    /// <summary>
    /// Unprotects, deserializes, and validates a <see cref="ViewerSessionCookiePayload"/>,
    /// returning <see langword="null"/> if invalid, expired, or scoped to a different workspace.
    /// </summary>
    /// <param name="protectedValue">The protected cookie string value.</param>
    /// <param name="expectedWorkspaceId">Optional workspace identifier that the payload must match.</param>
    /// <returns>The validated <see cref="ViewerSessionCookiePayload"/>, or <see langword="null"/>.</returns>
    public ViewerSessionCookiePayload? Unprotect(string? protectedValue, Guid? expectedWorkspaceId = null)
    {
        if (string.IsNullOrWhiteSpace(protectedValue))
        {
            return null;
        }

        try
        {
            string json = this._protector.Unprotect(protectedValue);
            ViewerSessionCookiePayload? payload = JsonSerializer.Deserialize<ViewerSessionCookiePayload>(json);
            return payload is null
                || payload.WorkspaceId == Guid.Empty
                || payload.ViewerProfileId == Guid.Empty
                || string.IsNullOrWhiteSpace(payload.PlatformId)
                || string.IsNullOrWhiteSpace(payload.PlatformUserId)
                || payload.ExpiresAtUtc <= this._timeProvider.GetUtcNow()
                || (expectedWorkspaceId.HasValue && payload.WorkspaceId != expectedWorkspaceId.Value)
                ? null
                : payload;
        }
        catch (CryptographicException)
        {
            return null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>
    /// Reads and validates the <c>StreamActions.Viewer</c> cookie from <paramref name="httpContext"/> for <paramref name="expectedWorkspaceId"/>.
    /// </summary>
    /// <param name="httpContext">The current HTTP context, if available.</param>
    /// <param name="expectedWorkspaceId">The workspace identifier that the viewer session must belong to.</param>
    /// <returns>The validated <see cref="ViewerSessionCookiePayload"/>, or <see langword="null"/> if absent, invalid, expired, or belonging to another workspace.</returns>
    public ViewerSessionCookiePayload? ReadCookie(HttpContext? httpContext, Guid expectedWorkspaceId) => httpContext is null || expectedWorkspaceId == Guid.Empty
            ? null
            : httpContext.Request.Cookies.TryGetValue(CookieName, out string? raw)
            ? this.Unprotect(raw, expectedWorkspaceId)
            : null;

    /// <summary>
    /// Protects <paramref name="payload"/> and appends the <c>StreamActions.Viewer</c> cookie to the HTTP response.
    /// </summary>
    /// <param name="httpContext">The current HTTP context.</param>
    /// <param name="payload">The viewer session payload to persist.</param>
    public void WriteCookie(HttpContext httpContext, ViewerSessionCookiePayload payload)
    {
        ArgumentNullException.ThrowIfNull(httpContext);
        ArgumentNullException.ThrowIfNull(payload);

        string protectedValue = this.Protect(payload);
        TimeSpan lifetime = payload.ExpiresAtUtc - this._timeProvider.GetUtcNow();
        TimeSpan maxAge = lifetime > TimeSpan.Zero ? lifetime : TimeSpan.Zero;

        httpContext.Response.Cookies.Append(
            CookieName,
            protectedValue,
            new CookieOptions
            {
                HttpOnly = true,
                SameSite = SameSiteMode.Lax,
                Secure = httpContext.Request.IsHttps,
                IsEssential = true,
                MaxAge = maxAge,
                Expires = payload.ExpiresAtUtc,
                Path = "/",
            });
    }

    /// <summary>
    /// Deletes the <c>StreamActions.Viewer</c> cookie with matching security and path attributes.
    /// </summary>
    /// <param name="httpContext">The current HTTP context.</param>
    public static void DeleteCookie(HttpContext httpContext)
    {
        ArgumentNullException.ThrowIfNull(httpContext);

        httpContext.Response.Cookies.Delete(
            CookieName,
            new CookieOptions
            {
                HttpOnly = true,
                SameSite = SameSiteMode.Lax,
                Secure = httpContext.Request.IsHttps,
                IsEssential = true,
                Path = "/",
            });
    }
}
