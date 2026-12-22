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

namespace StreamActions.Web.Overlays;

/// <summary>
/// Protected payload persisted in the short-lived <c>StreamActions.OverlaySession</c> cookie.
/// </summary>
/// <param name="OverlayId">The overlay identifier the session is bound to.</param>
/// <param name="WorkspaceId">The owning workspace identifier.</param>
/// <param name="TokenId">The validated verifier token identifier.</param>
/// <param name="ExpiresAtUtc">The UTC expiration timestamp of the session cookie.</param>
public sealed record OverlaySessionCookiePayload(
    Guid OverlayId,
    Guid WorkspaceId,
    Guid TokenId,
    DateTimeOffset ExpiresAtUtc);

/// <summary>
/// Protects, unprotects, reads, and writes short-lived overlay-scoped <c>HttpOnly</c> session cookies
/// using ASP.NET Core Data Protection (<c>StreamActions.OverlaySession.v1</c>).
/// </summary>
public sealed class OverlaySessionCookieService
{
    /// <summary>
    /// Cookie name for the overlay renderer media and SignalR session.
    /// </summary>
    public const string CookieName = "StreamActions.OverlaySession";

    /// <summary>
    /// Data Protection purpose string isolating overlay session cookies from panel and portal cookies.
    /// </summary>
    public const string ProtectorPurpose = "StreamActions.OverlaySession.v1";

    /// <summary>
    /// Default short-lived lifetime (20 minutes) for exchanged overlay session cookies.
    /// </summary>
    public static readonly TimeSpan DefaultSessionLifetime = TimeSpan.FromMinutes(20);

    /// <summary>
    /// Data protector dedicated to <see cref="CookieName"/> payloads.
    /// </summary>
    private readonly IDataProtector _protector;

    /// <summary>
    /// Time provider supplying UTC timestamps for expiration enforcement.
    /// </summary>
    private readonly TimeProvider _timeProvider;

    /// <summary>
    /// Initializes a new instance of the <see cref="OverlaySessionCookieService"/> class.
    /// </summary>
    /// <param name="dataProtectionProvider">The Data Protection provider.</param>
    /// <param name="timeProvider">Optional time provider; defaults to <see cref="TimeProvider.System"/>.</param>
    [ActivatorUtilitiesConstructor]
    public OverlaySessionCookieService(
        IDataProtectionProvider dataProtectionProvider,
        TimeProvider? timeProvider = null)
    {
        ArgumentNullException.ThrowIfNull(dataProtectionProvider);

        this._protector = dataProtectionProvider.CreateProtector(ProtectorPurpose);
        this._timeProvider = timeProvider ?? TimeProvider.System;
    }

    /// <summary>
    /// Gets the configured session cookie lifetime.
    /// </summary>
    public TimeSpan SessionLifetime { get; init; } = DefaultSessionLifetime;

    /// <summary>
    /// Serializes and protects a new <see cref="OverlaySessionCookiePayload"/> for the specified overlay and token.
    /// </summary>
    /// <param name="overlayId">The bound overlay identifier.</param>
    /// <param name="workspaceId">The owning workspace identifier.</param>
    /// <param name="tokenId">The validated verifier token identifier.</param>
    /// <returns>A tuple containing the DataProtection-protected cookie value and its UTC expiration timestamp.</returns>
    public (string ProtectedValue, DateTimeOffset ExpiresAtUtc) CreateSessionCookie(
        Guid overlayId,
        Guid workspaceId,
        Guid tokenId)
    {
        if (overlayId == Guid.Empty)
        {
            throw new ArgumentException("Overlay identifier cannot be empty.", nameof(overlayId));
        }

        if (workspaceId == Guid.Empty)
        {
            throw new ArgumentException("Workspace identifier cannot be empty.", nameof(workspaceId));
        }

        if (tokenId == Guid.Empty)
        {
            throw new ArgumentException("Token identifier cannot be empty.", nameof(tokenId));
        }

        DateTimeOffset expiresAtUtc = this._timeProvider.GetUtcNow().Add(this.SessionLifetime);
        OverlaySessionCookiePayload payload = new(overlayId, workspaceId, tokenId, expiresAtUtc);
        return (this.Protect(payload), expiresAtUtc);
    }

    /// <summary>
    /// Serializes and protects an <see cref="OverlaySessionCookiePayload"/>.
    /// </summary>
    /// <param name="payload">The payload to protect.</param>
    /// <returns>The protected cookie string value.</returns>
    public string Protect(OverlaySessionCookiePayload payload)
    {
        ArgumentNullException.ThrowIfNull(payload);

        string json = JsonSerializer.Serialize(payload);
        return this._protector.Protect(json);
    }

    /// <summary>
    /// Unprotects, deserializes, and validates an <see cref="OverlaySessionCookiePayload"/>,
    /// returning <see langword="null"/> when missing, tampered, expired, or bound to a different overlay.
    /// </summary>
    /// <param name="protectedValue">The protected cookie string value.</param>
    /// <param name="expectedOverlayId">Optional overlay identifier that the payload must match.</param>
    /// <returns>The validated <see cref="OverlaySessionCookiePayload"/>, or <see langword="null"/>.</returns>
    public OverlaySessionCookiePayload? Unprotect(string? protectedValue, Guid? expectedOverlayId = null)
    {
        if (string.IsNullOrWhiteSpace(protectedValue))
        {
            return null;
        }

        try
        {
            string json = this._protector.Unprotect(protectedValue);
            OverlaySessionCookiePayload? payload = JsonSerializer.Deserialize<OverlaySessionCookiePayload>(json);
            return payload is null
                || payload.OverlayId == Guid.Empty
                || payload.WorkspaceId == Guid.Empty
                || payload.TokenId == Guid.Empty
                || payload.ExpiresAtUtc <= this._timeProvider.GetUtcNow()
                ? null
                : expectedOverlayId.HasValue && payload.OverlayId != expectedOverlayId.Value ? null : payload;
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
    /// Reads and validates the <see cref="CookieName"/> cookie from an incoming <see cref="HttpRequest"/>.
    /// </summary>
    /// <param name="request">The incoming HTTP request.</param>
    /// <param name="expectedOverlayId">Optional overlay identifier that the cookie must match.</param>
    /// <returns>The validated <see cref="OverlaySessionCookiePayload"/>, or <see langword="null"/>.</returns>
    public OverlaySessionCookiePayload? ReadFromRequest(HttpRequest request, Guid? expectedOverlayId = null)
    {
        ArgumentNullException.ThrowIfNull(request);

        return !request.Cookies.TryGetValue(CookieName, out string? rawCookie)
            ? null
            : this.Unprotect(rawCookie, expectedOverlayId);
    }

    /// <summary>
    /// Appends the <see cref="CookieName"/> cookie to <paramref name="response"/> with <c>HttpOnly</c> and <c>SameSite=Lax</c> flags.
    /// </summary>
    /// <param name="response">The outgoing HTTP response.</param>
    /// <param name="protectedValue">The protected cookie string value.</param>
    /// <param name="expiresAtUtc">The UTC expiration timestamp.</param>
    /// <param name="isHttps">Whether the request arrived over HTTPS (sets <c>Secure</c>).</param>
    public static void AppendCookie(
        HttpResponse response,
        string protectedValue,
        DateTimeOffset expiresAtUtc,
        bool isHttps)
    {
        ArgumentNullException.ThrowIfNull(response);
        ArgumentException.ThrowIfNullOrWhiteSpace(protectedValue);

        response.Cookies.Append(
            CookieName,
            protectedValue,
            new CookieOptions
            {
                HttpOnly = true,
                SameSite = SameSiteMode.Lax,
                Secure = isHttps,
                Path = "/",
                Expires = expiresAtUtc,
                IsEssential = true,
            });
    }
}
