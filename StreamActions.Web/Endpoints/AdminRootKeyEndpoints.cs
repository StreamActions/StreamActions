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
using StreamActions.Core.Security;
using StreamActions.Web.Security;
using System.Globalization;

namespace StreamActions.Web.Endpoints;

/// <summary>
/// Maps Root-only HTTP endpoints for downloading passphrase-protected <c>.sarootkey</c> Data Protection root key backups.
/// </summary>
internal static class AdminRootKeyEndpoints
{
    /// <summary>
    /// Minimum required passphrase length for <c>.sarootkey</c> backup downloads.
    /// </summary>
    private const int _minPassphraseLength = 12;

    /// <summary>
    /// Maps <c>POST /admin/rootkey/backup</c> protected by <see cref="AuthClaims.RootOnlyPolicy"/>.
    /// </summary>
    /// <param name="endpoints">The endpoint route builder.</param>
    /// <returns>The configured <see cref="IEndpointRouteBuilder"/>.</returns>
    internal static IEndpointRouteBuilder MapAdminRootKeyEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        _ = endpoints.MapPost("/admin/rootkey/backup", HandleBackupRootKeyAsync)
            .RequireAuthorization(AuthClaims.RootOnlyPolicy);

        return endpoints;
    }

    /// <summary>
    /// Handles <c>POST /admin/rootkey/backup</c>, validating antiforgery, step-up MFA elevation, DPAPI mode eligibility,
    /// and passphrase confirmation before returning the encrypted <c>.sarootkey</c> attachment.
    /// </summary>
    /// <param name="httpContext">The current HTTP context.</param>
    /// <param name="antiforgery">The antiforgery validation service.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The <c>.sarootkey</c> file download or an HTTP error status.</returns>
    private static async Task<IResult> HandleBackupRootKeyAsync(
        HttpContext httpContext,
        IAntiforgery antiforgery,
        CancellationToken cancellationToken)
    {
        try
        {
            await antiforgery.ValidateRequestAsync(httpContext).ConfigureAwait(false);
        }
        catch (AntiforgeryValidationException)
        {
            return Results.BadRequest("Invalid antiforgery token.");
        }

        TimeProvider timeProvider = httpContext.RequestServices.GetService<TimeProvider>() ?? TimeProvider.System;
        if (!AuthClaims.IsStepUpElevated(httpContext.User, timeProvider))
        {
            return Results.StatusCode(StatusCodes.Status403Forbidden);
        }

        IRootKeyManagementService? rootKeyService = httpContext.RequestServices.GetService<IRootKeyManagementService>();
        if (rootKeyService is null)
        {
            return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
        }

        if (!rootKeyService.CanBackupRootKey)
        {
            return Results.BadRequest("Root key backup (.sarootkey) is only available when Windows DPAPI root key wrapping is active.");
        }

        if (!httpContext.Request.HasFormContentType)
        {
            return Results.BadRequest("Form payload is required.");
        }

        IFormCollection form = await httpContext.Request.ReadFormAsync(cancellationToken).ConfigureAwait(false);
        string passphrase = form["passphrase"].FirstOrDefault() ?? string.Empty;
        string confirmPassphrase = form["confirmPassphrase"].FirstOrDefault() ?? string.Empty;

        if (string.IsNullOrWhiteSpace(passphrase) || passphrase.Length < _minPassphraseLength)
        {
            return Results.BadRequest($"Passphrase must be at least {_minPassphraseLength} characters.");
        }

        if (!string.Equals(passphrase, confirmPassphrase, StringComparison.Ordinal))
        {
            return Results.BadRequest("Passphrase and confirmation passphrase must match.");
        }

        RootKeyBackupResult result = await rootKeyService
            .BackupRootKeyAsync(passphrase, cancellationToken)
            .ConfigureAwait(false);

        httpContext.Response.Headers.CacheControl = "no-store, no-cache";
        httpContext.Response.Headers.Pragma = "no-cache";

        DateTimeOffset now = timeProvider.GetUtcNow();
        string fileName = string.Create(CultureInfo.InvariantCulture, $"streamactions-rootkey-{now:yyyyMMdd}.sarootkey");
        return Results.File(result.BundleBytes, "application/json", fileName);
    }
}
