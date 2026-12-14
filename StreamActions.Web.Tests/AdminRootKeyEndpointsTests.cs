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

using FluentAssertions;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using StreamActions.Core.Entities.Auth;
using StreamActions.Core.Security;
using StreamActions.Web.Endpoints;
using StreamActions.Web.Security;
using System.Diagnostics.CodeAnalysis;
using System.Net;
using System.Security.Claims;
using System.Text.Json;
using Xunit;
using XunitTestContext = Xunit.TestContext;

namespace StreamActions.Web.Tests;

/// <summary>
/// Kestrel integration tests for <see cref="AdminRootKeyEndpoints"/> (<c>POST /admin/rootkey/backup</c>).
/// </summary>
public sealed class AdminRootKeyEndpointsTests
{
    #region MapAdminRootKeyEndpoints

    /// <summary>
    /// Verifies that <c>POST /admin/rootkey/backup</c> enforces Root authorization, step-up MFA elevation,
    /// antiforgery validation, DPAPI-only mode eligibility, passphrase length and confirmation matching,
    /// and returns a <c>.sarootkey</c> attachment with <c>Cache-Control: no-store, no-cache</c>.
    /// </summary>
    [Fact]
    [Trait("Member", "MapAdminRootKeyEndpoints")]
    public async Task BackupEndpoint_EnforcesRootStepUpAntiforgeryDpapiAndValidation_AndReturnsNoStoreBundle()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        FakeTimeProvider fakeTime = new(new DateTimeOffset(2026, 12, 14, 4, 0, 0, TimeSpan.Zero));
        StubRootKeyManagementService rootKeyService = new();

        WebApplicationBuilder builder = WebApplication.CreateBuilder();
        _ = builder.WebHost.UseKestrel(static options => options.Listen(IPAddress.Loopback, 0));
        _ = builder.Services.AddDataProtection();
        _ = builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
            .AddCookie(static options =>
            {
                options.Cookie.Name = AuthClaims.AuthCookieName;
                options.Events = new CookieAuthenticationEvents
                {
                    OnRedirectToLogin = static ctx =>
                    {
                        ctx.Response.StatusCode = StatusCodes.Status401Unauthorized;
                        return Task.CompletedTask;
                    },
                    OnRedirectToAccessDenied = static ctx =>
                    {
                        ctx.Response.StatusCode = StatusCodes.Status403Forbidden;
                        return Task.CompletedTask;
                    },
                };
            });
        _ = builder.Services.AddAuthorization(static options =>
            options.AddPolicy(AuthClaims.RootOnlyPolicy, static policy =>
            {
                _ = policy.RequireAuthenticatedUser();
                _ = policy.RequireAssertion(static context =>
                    !AuthClaims.HasTrueClaim(context.User, AuthClaims.MfaPendingClaimType)
                    && AuthClaims.HasTrueClaim(context.User, AuthClaims.IsRootClaimType));
            }));
        _ = builder.Services.AddAntiforgery();
        _ = builder.Services.AddSingleton<TimeProvider>(fakeTime);
        _ = builder.Services.AddSingleton<IRootKeyManagementService>(rootKeyService);

        await using WebApplication app = builder.Build();
        _ = app.UseAuthentication();
        _ = app.UseAuthorization();
        _ = app.UseAntiforgery();
        _ = app.MapAdminRootKeyEndpoints();

        _ = app.MapGet("/test-signin", async (HttpContext ctx, string role, bool elevated) =>
        {
            PanelUser user = new()
            {
                Id = Guid.NewGuid(),
                DisplayName = role,
                IsRoot = string.Equals(role, "root", StringComparison.OrdinalIgnoreCase),
                IsGlobalAdmin = true,
            };
            DateTimeOffset? elevatedUntil = elevated ? fakeTime.GetUtcNow() + AuthClaims.StepUpWindow : null;
            ClaimsPrincipal principal = AuthClaims.BuildClaimsPrincipal(user, mfaElevatedUntilUtc: elevatedUntil);
            await ctx.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, principal).ConfigureAwait(false);
            return Results.Ok();
        });

        _ = app.MapGet("/test-antiforgery", (HttpContext ctx, IAntiforgery af) =>
        {
            AntiforgeryTokenSet tokens = af.GetAndStoreTokens(ctx);
            return Results.Json(new { token = tokens.RequestToken });
        });

        await app.StartAsync(ct);
        string baseUrl = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();

        // 1. Unauthenticated request is rejected (401).
        using HttpClient anonClient = CreateCookieClient(baseUrl);
        using FormUrlEncodedContent validForm = new(new Dictionary<string, string>
        {
            ["passphrase"] = "correct-horse-battery-staple",
            ["confirmPassphrase"] = "correct-horse-battery-staple",
        });
        HttpResponseMessage anonResp = await anonClient.PostAsync(new Uri("/admin/rootkey/backup", UriKind.Relative), validForm, ct);
        _ = anonResp.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        // 2. Non-Root GlobalAdmin is rejected (403).
        using HttpClient adminClient = CreateCookieClient(baseUrl);
        _ = (await adminClient.GetAsync(new Uri("/test-signin?role=admin&elevated=true", UriKind.Relative), ct)).EnsureSuccessStatusCode();
        HttpResponseMessage adminResp = await adminClient.PostAsync(new Uri("/admin/rootkey/backup", UriKind.Relative), validForm, ct);
        _ = adminResp.StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // 3. Root without step-up MFA is rejected (403) even with valid antiforgery token.
        using HttpClient rootClient = CreateCookieClient(baseUrl);
        _ = (await rootClient.GetAsync(new Uri("/test-signin?role=root&elevated=false", UriKind.Relative), ct)).EnsureSuccessStatusCode();
        string tokenWithoutStepUp = await FetchAntiforgeryTokenAsync(rootClient, ct);
        using FormUrlEncodedContent formWithoutStepUp = new(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = tokenWithoutStepUp,
            ["passphrase"] = "correct-horse-battery-staple",
            ["confirmPassphrase"] = "correct-horse-battery-staple",
        });
        HttpResponseMessage noStepUpResp = await rootClient.PostAsync(new Uri("/admin/rootkey/backup", UriKind.Relative), formWithoutStepUp, ct);
        _ = noStepUpResp.StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // 4. Elevated Root without antiforgery token is rejected (400).
        _ = (await rootClient.GetAsync(new Uri("/test-signin?role=root&elevated=true", UriKind.Relative), ct)).EnsureSuccessStatusCode();
        HttpResponseMessage missingAfResp = await rootClient.PostAsync(new Uri("/admin/rootkey/backup", UriKind.Relative), validForm, ct);
        _ = missingAfResp.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // 5. Elevated Root when CanBackupRootKey is false (portable mode) is rejected (400).
        string afToken = await FetchAntiforgeryTokenAsync(rootClient, ct);
        rootKeyService.AllowBackup = false;
        using FormUrlEncodedContent portableForm = new(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = afToken,
            ["passphrase"] = "correct-horse-battery-staple",
            ["confirmPassphrase"] = "correct-horse-battery-staple",
        });
        HttpResponseMessage nonDpapiResp = await rootClient.PostAsync(new Uri("/admin/rootkey/backup", UriKind.Relative), portableForm, ct);
        _ = nonDpapiResp.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // 6. Passphrase mismatch and short passphrase are rejected (400).
        rootKeyService.AllowBackup = true;
        using FormUrlEncodedContent mismatchForm = new(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = afToken,
            ["passphrase"] = "correct-horse-battery-staple",
            ["confirmPassphrase"] = "different-passphrase-value",
        });
        HttpResponseMessage mismatchResp = await rootClient.PostAsync(new Uri("/admin/rootkey/backup", UriKind.Relative), mismatchForm, ct);
        _ = mismatchResp.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        using FormUrlEncodedContent shortForm = new(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = afToken,
            ["passphrase"] = "short",
            ["confirmPassphrase"] = "short",
        });
        HttpResponseMessage shortResp = await rootClient.PostAsync(new Uri("/admin/rootkey/backup", UriKind.Relative), shortForm, ct);
        _ = shortResp.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // 7. Valid elevated Root request in DPAPI mode returns .sarootkey attachment with Cache-Control: no-store, no-cache.
        using FormUrlEncodedContent successForm = new(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = afToken,
            ["passphrase"] = "correct-horse-battery-staple",
            ["confirmPassphrase"] = "correct-horse-battery-staple",
        });
        HttpResponseMessage okResp = await rootClient.PostAsync(new Uri("/admin/rootkey/backup", UriKind.Relative), successForm, ct);
        _ = okResp.StatusCode.Should().Be(HttpStatusCode.OK);
        _ = okResp.Headers.CacheControl!.NoStore.Should().BeTrue();
        _ = okResp.Headers.CacheControl.NoCache.Should().BeTrue();
        _ = okResp.Content.Headers.ContentDisposition!.FileName.Should().Be("streamactions-rootkey-20261214.sarootkey");
        byte[] payload = await okResp.Content.ReadAsByteArrayAsync(ct);
        _ = payload.Should().Equal("{\"schemaVersion\":1}"u8.ToArray());
        _ = rootKeyService.BackedUpPassphrases.Should().ContainSingle("correct-horse-battery-staple");
    }

    #endregion

    /// <summary>
    /// Creates an <see cref="HttpClient"/> configured with an isolated cookie container and disabled auto-redirects.
    /// </summary>
    /// <param name="baseUrl">The Kestrel server base URL.</param>
    /// <returns>The configured <see cref="HttpClient"/> instance.</returns>
    [SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope", Justification = "Ownership of HttpClientHandler is transferred to HttpClient with disposeHandler: true.")]
    private static HttpClient CreateCookieClient(string baseUrl)
    {
        HttpClientHandler handler = new()
        {
            UseCookies = true,
            CookieContainer = new CookieContainer(),
            AllowAutoRedirect = false,
            CheckCertificateRevocationList = true,
        };
        return new HttpClient(handler, disposeHandler: true)
        {
            BaseAddress = new Uri(baseUrl),
        };
    }

    /// <summary>
    /// Requests a fresh antiforgery token from <c>/test-antiforgery</c>.
    /// </summary>
    /// <param name="client">The authenticated HTTP client.</param>
    /// <param name="ct">The test cancellation token.</param>
    /// <returns>The antiforgery request token string.</returns>
    private static async Task<string> FetchAntiforgeryTokenAsync(HttpClient client, CancellationToken ct)
    {
        HttpResponseMessage response = await client.GetAsync(new Uri("/test-antiforgery", UriKind.Relative), ct).ConfigureAwait(false);
        _ = response.EnsureSuccessStatusCode();
        using JsonDocument doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false));
        return doc.RootElement.GetProperty("token").GetString()!;
    }

    /// <summary>
    /// Stub <see cref="IRootKeyManagementService"/> recording backup invocations for endpoint tests.
    /// </summary>
    private sealed class StubRootKeyManagementService : IRootKeyManagementService
    {
        /// <summary>
        /// Gets or sets whether DPAPI-mode root key backup is permitted.
        /// </summary>
        public bool AllowBackup { get; set; } = true;

        /// <summary>
        /// Gets the recorded backup passphrases.
        /// </summary>
        public List<string> BackedUpPassphrases { get; } = [];

        /// <inheritdoc />
        public bool CanBackupRootKey => this.AllowBackup;

        /// <inheritdoc />
        public bool CanRestoreRootKey => true;

        /// <inheritdoc />
        public bool CanRotateRootKey => true;

        /// <inheritdoc />
        public Task<RootKeyBackupResult> BackupRootKeyAsync(string passphrase, CancellationToken cancellationToken = default)
        {
            this.BackedUpPassphrases.Add(passphrase);
            return Task.FromResult(new RootKeyBackupResult(
                "{\"schemaVersion\":1}"u8.ToArray(),
                new string('a', 64),
                DateTimeOffset.UtcNow));
        }

        /// <inheritdoc />
        public Task<RootKeyRestoreResult> RestoreRootKeyAsync(
            ReadOnlyMemory<byte> bundleBytes,
            string passphrase,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(new RootKeyRestoreResult(new string('a', 64), RequiresRestart: true));

        /// <inheritdoc />
        public Task<RootKeyRotationResult> RotateRootKeyAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(new RootKeyRotationResult(new string('a', 64), new string('b', 64), 1, DateTimeOffset.UtcNow));
    }
}
