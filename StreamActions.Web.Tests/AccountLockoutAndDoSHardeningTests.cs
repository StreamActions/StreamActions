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

using Bunit;
using FluentAssertions;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using StreamActions.Core;
using StreamActions.Core.Auth;
using StreamActions.Core.Entities.Auth;
using StreamActions.Core.Entities.Configuration;
using StreamActions.Core.Entities.Features;
using StreamActions.Core.Entities.Workspaces;
using StreamActions.Core.Overlays;
using StreamActions.Core.Workspaces;
using StreamActions.Database;
using StreamActions.Web.Components.Pages;
using StreamActions.Web.Endpoints;
using StreamActions.Web.Portal;
using StreamActions.Web.Security;
using System.Diagnostics.CodeAnalysis;
using System.Net;
using System.Security.Claims;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using Xunit;
using XunitTestContext = Xunit.TestContext;

namespace StreamActions.Web.Tests;

/// <summary>
/// Integration and bUnit tests covering passwordless account lockout, root recovery bypass,
/// partitioned rate limiting, bounded body/multipart limits, and prune throttling.
/// </summary>
public sealed class AccountLockoutAndDoSHardeningTests
{
    #region MfaLockoutAndRateLimiting

    /// <summary>
    /// Verifies that the <c>auth-mfa</c> rate limiter rejects burst requests with <c>429</c> before reaching <see cref="MfaEndpoints"/>,
    /// leaving the persisted lockout counter untouched.
    /// </summary>
    /// <returns>A task representing the asynchronous test execution.</returns>
    [Fact]
    [Trait("Member", "MapMfaEndpoints")]
    public async Task MfaEndpoints_WhenRateLimitExceeded_Returns429WithoutIncrementingLockoutCounter()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        FakeTimeProvider fakeTime = new(new DateTimeOffset(2026, 9, 1, 12, 0, 0, TimeSpan.Zero));
        TestAppHost host = await TestAppHost.CreateAsync(fakeTime, ct).ConfigureAwait(true);
        await using (host.ConfigureAwait(true))
        {
            IInstanceSettingsService settingsService = host.Services.GetRequiredService<IInstanceSettingsService>();
            InstanceSettings settings = await settingsService.GetAsync(ct).ConfigureAwait(true);
            settings.AccountLockoutThreshold = 15;
            await settingsService.UpdateAsync(settings, ct).ConfigureAwait(true);

            IPanelUserStore userStore = host.Services.GetRequiredService<IPanelUserStore>();
            ITotpService totpService = host.Services.GetRequiredService<ITotpService>();
            IMfaCredentialStore mfaStore = host.Services.GetRequiredService<IMfaCredentialStore>();

            PanelUser user = await userStore.CreateUserAsync(new PanelUser { DisplayName = "MfaBurstUser" }, cancellationToken: ct).ConfigureAwait(true);
            string totpSecret = totpService.GenerateSecretBase32();
            _ = await mfaStore.SaveTotpAsync(user.Id, new TotpSecretPayload(totpSecret, user.DisplayName, fakeTime.GetUtcNow()), [], ct).ConfigureAwait(true);

            using HttpClient client = host.App.GetTestClient();

            for (int i = 0; i < 10; i++)
            {
                using HttpRequestMessage badReq = CreateJsonRequest(HttpMethod.Post, "/auth/mfa/totp/verify", "{\"code\":\"000000\"}", user);
                using HttpResponseMessage resp = await client.SendAsync(badReq, ct).ConfigureAwait(true);
                _ = resp.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
            }

            using HttpRequestMessage throttledReq = CreateJsonRequest(HttpMethod.Post, "/auth/mfa/totp/verify", "{\"code\":\"000000\"}", user);
            using HttpResponseMessage throttledResp = await client.SendAsync(throttledReq, ct).ConfigureAwait(true);
            _ = throttledResp.StatusCode.Should().Be(HttpStatusCode.TooManyRequests);
            _ = throttledResp.Headers.RetryAfter.Should().NotBeNull();

            PanelUser persisted = (await userStore.GetByIdAsync(user.Id, ct).ConfigureAwait(true))!;
            _ = persisted.FailedAuthAttemptCount.Should().Be(10);
            _ = persisted.LockedOutUntilUtc.Should().BeNull();
        }
    }

    /// <summary>
    /// Verifies exponential lockout backoff (<c>60s -&gt; 120s</c>), 24-hour decay,
    /// non-extending <c>423 Locked</c> responses, active session preservation, and reset on success.
    /// </summary>
    /// <returns>A task representing the asynchronous test execution.</returns>
    [Fact]
    [Trait("Member", "MapMfaEndpoints")]
    public async Task MfaEndpoints_EnforcesExponentialBackoff423NoExtendDecayAndPreservesActiveSessions()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        DateTimeOffset start = new(2026, 9, 1, 12, 0, 0, TimeSpan.Zero);
        FakeTimeProvider fakeTime = new(start);
        TestAppHost host = await TestAppHost.CreateAsync(fakeTime, ct).ConfigureAwait(true);
        await using (host.ConfigureAwait(true))
        {
            IInstanceSettingsService settingsService = host.Services.GetRequiredService<IInstanceSettingsService>();
            InstanceSettings settings = await settingsService.GetAsync(ct).ConfigureAwait(true);
            settings.AccountLockoutThreshold = 3;
            settings.AccountLockoutBaseSeconds = 60;
            settings.AccountLockoutMaxSeconds = 3600;
            settings.AccountLockoutFailureWindowMinutes = 1440;
            await settingsService.UpdateAsync(settings, ct).ConfigureAwait(true);

            IPanelUserStore userStore = host.Services.GetRequiredService<IPanelUserStore>();
            IPanelSessionService sessionService = host.Services.GetRequiredService<IPanelSessionService>();
            ITotpService totpService = host.Services.GetRequiredService<ITotpService>();
            IMfaCredentialStore mfaStore = host.Services.GetRequiredService<IMfaCredentialStore>();

            PanelUser user = await userStore.CreateUserAsync(new PanelUser { DisplayName = "LockoutUser" }, cancellationToken: ct).ConfigureAwait(true);
            string totpSecret = totpService.GenerateSecretBase32();
            _ = await mfaStore.SaveTotpAsync(user.Id, new TotpSecretPayload(totpSecret, user.DisplayName, start), [], ct).ConfigureAwait(true);
            PanelUserSession activeSession = await sessionService.CreateSessionAsync(user.Id, "twitch", null, null, ct).ConfigureAwait(true);

            using HttpClient client = host.App.GetTestClient();

            for (int i = 0; i < 2; i++)
            {
                using HttpRequestMessage req = CreateJsonRequest(HttpMethod.Post, "/auth/mfa/totp/verify", "{\"code\":\"000000\"}", user);
                using HttpResponseMessage resp = await client.SendAsync(req, ct).ConfigureAwait(true);
                _ = resp.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
            }

            using HttpRequestMessage req60 = CreateJsonRequest(HttpMethod.Post, "/auth/mfa/totp/verify", "{\"code\":\"000000\"}", user);
            using HttpResponseMessage locked60 = await client.SendAsync(req60, ct).ConfigureAwait(true);
            _ = locked60.StatusCode.Should().Be(HttpStatusCode.Locked);
            _ = locked60.Headers.RetryAfter!.Delta.Should().Be(TimeSpan.FromSeconds(60));
            DateTimeOffset firstLockExpiry = (await userStore.GetByIdAsync(user.Id, ct).ConfigureAwait(true))!.LockedOutUntilUtc!.Value;

            fakeTime.Advance(TimeSpan.FromSeconds(20));
            using HttpRequestMessage retryReq = CreateJsonRequest(HttpMethod.Post, "/auth/mfa/totp/verify", "{\"code\":\"000000\"}", user);
            using HttpResponseMessage stillLocked = await client.SendAsync(retryReq, ct).ConfigureAwait(true);
            _ = stillLocked.StatusCode.Should().Be(HttpStatusCode.Locked);
            DateTimeOffset expiryAfterRetry = (await userStore.GetByIdAsync(user.Id, ct).ConfigureAwait(true))!.LockedOutUntilUtc!.Value;
            _ = expiryAfterRetry.Should().Be(firstLockExpiry);

            bool sessionStillValid = await sessionService.IsSessionValidAsync(activeSession.Id, user.Id, ct).ConfigureAwait(true);
            _ = sessionStillValid.Should().BeTrue();

            fakeTime.Advance(TimeSpan.FromSeconds(61));
            using HttpRequestMessage req120 = CreateJsonRequest(HttpMethod.Post, "/auth/mfa/totp/verify", "{\"code\":\"000000\"}", user);
            using HttpResponseMessage locked120 = await client.SendAsync(req120, ct).ConfigureAwait(true);
            _ = locked120.StatusCode.Should().Be(HttpStatusCode.Locked);
            using JsonDocument doc120 = JsonDocument.Parse(await locked120.Content.ReadAsStringAsync(ct).ConfigureAwait(true));
            _ = doc120.RootElement.GetProperty("error").GetString().Should().Be("account_locked");
            _ = doc120.RootElement.GetProperty("retryAfterSeconds").GetInt32().Should().Be(120);

            fakeTime.Advance(TimeSpan.FromHours(25));
            string validCode = totpService.ComputeCode(totpSecret, fakeTime.GetUtcNow());
            using HttpRequestMessage okReq = CreateJsonRequest(HttpMethod.Post, "/auth/mfa/totp/verify", $"{{\"code\":\"{validCode}\"}}", user);
            using HttpResponseMessage okResp = await client.SendAsync(okReq, ct).ConfigureAwait(true);
            _ = okResp.StatusCode.Should().Be(HttpStatusCode.OK);
            PanelUser resetUser = (await userStore.GetByIdAsync(user.Id, ct).ConfigureAwait(true))!;
            _ = resetUser.FailedAuthAttemptCount.Should().Be(0);
            _ = resetUser.LockedOutUntilUtc.Should().BeNull();
        }
    }

    /// <summary>
    /// Verifies that MFA and login passkey endpoints reject JSON bodies larger than 64 KiB with <c>413 Payload Too Large</c>.
    /// </summary>
    /// <returns>A task representing the asynchronous test execution.</returns>
    [Fact]
    [Trait("Member", "MapMfaEndpoints")]
    public async Task PasskeyEndpoints_WhenJsonBodyExceeds64KiB_Returns413PayloadTooLarge()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        FakeTimeProvider fakeTime = new(new DateTimeOffset(2026, 9, 1, 12, 0, 0, TimeSpan.Zero));
        TestAppHost host = await TestAppHost.CreateAsync(fakeTime, ct).ConfigureAwait(true);
        await using (host.ConfigureAwait(true))
        {
            IPanelUserStore userStore = host.Services.GetRequiredService<IPanelUserStore>();
            PanelUser user = await userStore.CreateUserAsync(new PanelUser { DisplayName = "OversizedPasskeyUser" }, cancellationToken: ct).ConfigureAwait(true);

            using HttpClient client = host.App.GetTestClient();
            string oversized = $"{{\"credentialJson\":\"{new string('a', 66 * 1024)}\"}}";

            using HttpRequestMessage mfaReq = CreateJsonRequest(HttpMethod.Post, "/auth/mfa/passkey/verify", oversized, user);
            using HttpResponseMessage mfaResp = await client.SendAsync(mfaReq, ct).ConfigureAwait(true);
            _ = mfaResp.StatusCode.Should().Be(HttpStatusCode.RequestEntityTooLarge);

            using HttpRequestMessage loginReq = new(HttpMethod.Post, "/auth/passkey/login")
            {
                Content = new StringContent(oversized, Encoding.UTF8, "application/json"),
            };
            using HttpResponseMessage loginResp = await client.SendAsync(loginReq, ct).ConfigureAwait(true);
            _ = loginResp.StatusCode.Should().Be(HttpStatusCode.RequestEntityTooLarge);
        }
    }

    /// <summary>
    /// Verifies that Root recovery via valid <c>SetupTicket</c> bypasses the lockout gate and lifts Root lockout even when <c>resetRootMfa</c> is <see langword="false"/>.
    /// </summary>
    /// <returns>A task representing the asynchronous test execution.</returns>
    [Fact]
    [Trait("Member", "MapAuthEndpoints")]
    public async Task SetupRecovery_WhenRootLockedAndResetMfaFalse_BypassesAndLiftsRootLockout()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        DateTimeOffset now = new(2026, 9, 1, 12, 0, 0, TimeSpan.Zero);
        FakeTimeProvider fakeTime = new(now);
        TestAppHost host = await TestAppHost.CreateAsync(
            fakeTime,
            ct,
            extraServices: static services =>
                _ = services.AddSingleton<IPlatformOAuthProvider>(new StubOAuthCallbackProvider("twitch", "root-123", "root_twitch", "RootUser"))).ConfigureAwait(true);
        await using (host.ConfigureAwait(true))
        {
            IPanelUserStore userStore = host.Services.GetRequiredService<IPanelUserStore>();
            ITotpService totpService = host.Services.GetRequiredService<ITotpService>();
            IMfaCredentialStore mfaStore = host.Services.GetRequiredService<IMfaCredentialStore>();
            IInstanceOAuthConfigService oauthConfig = host.Services.GetRequiredService<IInstanceOAuthConfigService>();

            PanelUser root = await userStore.CreateUserAsync(
                new PanelUser
                {
                    DisplayName = "RootUser",
                    IsRoot = true,
                    IsGlobalAdmin = true,
                    FailedAuthAttemptCount = 7,
                    LastFailedAuthAtUtc = now,
                    LockedOutUntilUtc = now.AddMinutes(30),
                },
                new UserLoginIdentity
                {
                    ProviderId = "twitch",
                    ProviderUserId = "root-123",
                    ProviderUsername = "root_twitch",
                },
                ct).ConfigureAwait(true);
            string secret = totpService.GenerateSecretBase32();
            _ = await mfaStore.SaveTotpAsync(root.Id, new TotpSecretPayload(secret, root.DisplayName, now), [], ct).ConfigureAwait(true);
            await oauthConfig.SetAsync("twitch", new PlatformOAuthAppCredentials("cid", "csec"), ct).ConfigureAwait(true);

            IDataProtectionProvider dp = host.Services.GetRequiredService<IDataProtectionProvider>();
            string setupTicket = ProtectPayload(
                dp,
                SetupEndpoints.SetupTicketProtectorPurpose,
                SetupEndpoints.SetupTicketLifetime,
                new SetupTicketPayload
                {
                    Nonce = "nonce-1",
                    IssuedAtUtc = now,
                    ExpiresAtUtc = now.AddMinutes(10),
                    IsRootRecovery = true,
                    PlatformId = "twitch",
                    ResetRootMfa = false,
                });
            string authFlow = ProtectPayload(
                dp,
                AuthClaims.AuthFlowProtectorPurpose,
                AuthEndpoints.AuthFlowLifetime,
                new AuthFlowCookiePayload
                {
                    State = "state-1",
                    Flow = "setup",
                    PlatformId = "twitch",
                    CodeVerifier = "verifier-1",
                    ExpiresAtUtc = now.AddMinutes(10),
                });

            using HttpClient client = host.App.GetTestClient();
            using HttpRequestMessage callbackReq = new(HttpMethod.Get, "/auth/twitch/callback?code=ok&state=state-1");
            callbackReq.Headers.Add("Cookie", $"{SetupEndpoints.SetupTicketCookieName}={setupTicket}; {AuthClaims.AuthFlowCookieName}={authFlow}");

            using HttpResponseMessage callbackResp = await client.SendAsync(callbackReq, ct).ConfigureAwait(true);
            _ = callbackResp.StatusCode.Should().Be(HttpStatusCode.Redirect);
            _ = callbackResp.Headers.Location!.ToString().Should().Be("/auth/mfa");

            PanelUser afterRecovery = (await userStore.GetByIdAsync(root.Id, ct).ConfigureAwait(true))!;
            _ = afterRecovery.FailedAuthAttemptCount.Should().Be(0);
            _ = afterRecovery.LockedOutUntilUtc.Should().BeNull();
            _ = (await mfaStore.HasAnyCredentialsAsync(root.Id, ct).ConfigureAwait(true)).Should().BeTrue();
        }
    }

    #endregion

    #region RateLimitersAndBodyCaps

    /// <summary>
    /// Verifies that IP-partitioned rate limiters isolate distinct client IPs and that <c>setup-verify</c> enforces its 30/min global backstop.
    /// </summary>
    /// <returns>A task representing the asynchronous test execution.</returns>
    [Fact]
    [Trait("Member", "AddStreamActionsWeb")]
    public async Task PartitionedRateLimiters_IsolateClientIpsAndEnforceSetupGlobalBackstop()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        FakeTimeProvider fakeTime = new(new DateTimeOffset(2026, 9, 1, 12, 0, 0, TimeSpan.Zero));
        TestAppHost host = await TestAppHost.CreateAsync(fakeTime, ct).ConfigureAwait(true);
        await using (host.ConfigureAwait(true))
        {
            using HttpClient client = host.App.GetTestClient();

            for (int i = 0; i < 5; i++)
            {
                using HttpRequestMessage reqA = new(HttpMethod.Post, "/setup/request-token");
                reqA.Headers.Add("X-Test-Ip", "198.51.100.10");
                _ = (await client.SendAsync(reqA, ct).ConfigureAwait(true)).StatusCode.Should().Be(HttpStatusCode.OK);
            }

            using HttpRequestMessage blockedA = new(HttpMethod.Post, "/setup/request-token");
            blockedA.Headers.Add("X-Test-Ip", "198.51.100.10");
            _ = (await client.SendAsync(blockedA, ct).ConfigureAwait(true)).StatusCode.Should().Be(HttpStatusCode.TooManyRequests);

            using HttpRequestMessage reqB = new(HttpMethod.Post, "/setup/request-token");
            reqB.Headers.Add("X-Test-Ip", "198.51.100.20");
            _ = (await client.SendAsync(reqB, ct).ConfigureAwait(true)).StatusCode.Should().Be(HttpStatusCode.OK);

            for (int ipIdx = 1; ipIdx <= 6; ipIdx++)
            {
                for (int j = 0; j < 4; j++)
                {
                    using HttpRequestMessage req = new(HttpMethod.Post, "/setup/request-token");
                    req.Headers.Add("X-Test-Ip", $"203.0.113.{ipIdx}");
                    _ = (await client.SendAsync(req, ct).ConfigureAwait(true)).StatusCode.Should().Be(HttpStatusCode.OK);
                }
            }

            using HttpRequestMessage overGlobal = new(HttpMethod.Post, "/setup/request-token");
            overGlobal.Headers.Add("X-Test-Ip", "203.0.113.99");
            _ = (await client.SendAsync(overGlobal, ct).ConfigureAwait(true)).StatusCode.Should().Be(HttpStatusCode.TooManyRequests);
        }
    }

    /// <summary>
    /// Verifies that <see cref="ViewerPortalRateLimiter"/> throttles stale-entry pruning behind a 5-second cooldown and rejects unknown keys when at capacity.
    /// </summary>
    [Fact]
    [Trait("Member", "TryConsume")]
    public void ViewerPortalRateLimiter_WhenAtCapacity_RejectsExcessUnknownKeysWithinCooldown()
    {
        FakeTimeProvider fakeTime = new(new DateTimeOffset(2026, 9, 1, 12, 0, 0, TimeSpan.Zero));
        ViewerPortalRateLimiter limiter = new(
            fakeTime,
            new ViewerPortalRateLimiterOptions
            {
                ViewerPermitLimit = 10,
                IpPermitLimit = 10,
                ViewerWindow = TimeSpan.FromSeconds(60),
                IpWindow = TimeSpan.FromSeconds(60),
                MaxTrackedKeys = 5,
            });

        Guid wsId = Guid.NewGuid();
        for (int i = 0; i < 5; i++)
        {
            _ = limiter.TryConsume(wsId, viewerProfileId: null, $"198.51.100.{i}").IsAllowed.Should().BeTrue();
        }

        ViewerPortalRateLimitResult rejected = limiter.TryConsume(wsId, viewerProfileId: null, "198.51.100.99");
        _ = rejected.IsAllowed.Should().BeFalse();
        _ = rejected.RetryAfter.Should().Be(TimeSpan.FromSeconds(5));
        _ = limiter.TrackedIpKeyCount.Should().Be(5);

        _ = limiter.TryConsume(wsId, viewerProfileId: null, "198.51.100.0").IsAllowed.Should().BeTrue();

        fakeTime.Advance(TimeSpan.FromSeconds(65));
        _ = limiter.TryConsume(wsId, viewerProfileId: null, "198.51.100.99").IsAllowed.Should().BeTrue();
    }

    /// <summary>
    /// Verifies that <see cref="MediaVfsEndpoints"/> enforces bounded body size (<c>MaxFileSizeBytes + 256 KiB</c>) and a 16-section multipart limit,
    /// and that <see cref="OverlayEndpoints"/> caps import JSON payloads at 4 MiB.
    /// </summary>
    /// <returns>A task representing the asynchronous test execution.</returns>
    [Fact]
    [Trait("Member", "MapMediaVfsEndpoints")]
    public async Task MediaVfsAndOverlayImport_EnforceBoundedBodyAndMultipartSectionLimits()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        FakeTimeProvider fakeTime = new(new DateTimeOffset(2026, 9, 1, 12, 0, 0, TimeSpan.Zero));
        TestAppHost host = await TestAppHost.CreateAsync(
            fakeTime,
            ct,
            extraServices: static services =>
                _ = services.Replace(ServiceDescriptor.Singleton<IWorkspaceMediaAssetService>(new SmallQuotaMediaAssetService(maxFileSizeBytes: 1024)))).ConfigureAwait(true);
        await using (host.ConfigureAwait(true))
        {
            IPanelUserStore userStore = host.Services.GetRequiredService<IPanelUserStore>();
            IWorkspaceStore workspaceStore = host.Services.GetRequiredService<IWorkspaceStore>();
            PanelUser root = await userStore.CreateUserAsync(
                new PanelUser { DisplayName = "MediaRoot", IsRoot = true, IsGlobalAdmin = true },
                cancellationToken: ct).ConfigureAwait(true);
            Workspace ws = await workspaceStore.CreateWorkspaceAsync(
                new Workspace { OwnerUserId = root.Id, Name = "MediaWs", Slug = "media-ws", PrimaryPlatformId = "twitch" },
                cancellationToken: ct).ConfigureAwait(true);

            using HttpClient client = host.App.GetTestClient();

            byte[] oversized = new byte[1024 + (256 * 1024) + 128];
            using HttpRequestMessage bigUpload = new(HttpMethod.Post, $"/api/workspaces/{ws.Id:D}/vfs/media")
            {
                Content = new ByteArrayContent(oversized),
            };
            bigUpload.Content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("multipart/form-data")
            {
                Parameters = { new System.Net.Http.Headers.NameValueHeaderValue("boundary", "b1") },
            };
            AddTestAuthHeaders(bigUpload, root);
            using HttpResponseMessage bigResp = await client.SendAsync(bigUpload, ct).ConfigureAwait(true);
            _ = bigResp.StatusCode.Should().Be(HttpStatusCode.RequestEntityTooLarge);

            StringBuilder multipart = new();
            for (int i = 0; i < 17; i++)
            {
                _ = multipart.Append("--b2\r\nContent-Disposition: form-data; name=\"extra")
                    .Append(i)
                    .Append("\"\r\n\r\nvalue\r\n");
            }

            _ = multipart.Append("--b2--\r\n");
            using HttpRequestMessage manySections = new(HttpMethod.Post, $"/api/workspaces/{ws.Id:D}/vfs/media")
            {
                Content = new StringContent(multipart.ToString(), Encoding.UTF8, "multipart/form-data"),
            };
            manySections.Content.Headers.ContentType!.Parameters.Add(new System.Net.Http.Headers.NameValueHeaderValue("boundary", "b2"));
            AddTestAuthHeaders(manySections, root);
            using HttpResponseMessage sectionsResp = await client.SendAsync(manySections, ct).ConfigureAwait(true);
            _ = sectionsResp.StatusCode.Should().Be(HttpStatusCode.BadRequest);
            _ = (await sectionsResp.Content.ReadAsStringAsync(ct).ConfigureAwait(true)).Should().Contain("16 sections");

            string hugeImport = $"{{\"json\":\"{new string('x', (4 * 1024 * 1024) + 100)}\"}}";
            using HttpRequestMessage importReq = CreateJsonRequest(HttpMethod.Post, $"/api/workspaces/{ws.Id:D}/overlays/import", hugeImport, root);
            using HttpResponseMessage importResp = await client.SendAsync(importReq, ct).ConfigureAwait(true);
            _ = importResp.StatusCode.Should().Be(HttpStatusCode.RequestEntityTooLarge);
        }
    }

    #endregion

    #region UiComponents

    /// <summary>
    /// Verifies that <see cref="AdminAuth"/> displays lockout badges, enforces no-self-lift and Root protection,
    /// lifts lockouts without wiping MFA credentials, and persists the 4 lockout policy inputs.
    /// </summary>
    /// <returns>A task representing the asynchronous test execution.</returns>
    [Fact]
    [Trait("Member", "AdminAuth")]
    public async Task AdminAuth_RendersLockoutBadgesGuardsLiftButtonAndSavesLockoutPolicies()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        DateTimeOffset now = new(2026, 9, 1, 12, 0, 0, TimeSpan.Zero);
        FakeTimeProvider fakeTime = new(now);
        TestAppHost host = await TestAppHost.CreateAsync(fakeTime, ct).ConfigureAwait(true);
        await using (host.ConfigureAwait(true))
        {
            IPanelUserStore userStore = host.Services.GetRequiredService<IPanelUserStore>();
            IMfaCredentialStore mfaStore = host.Services.GetRequiredService<IMfaCredentialStore>();
            ITotpService totpService = host.Services.GetRequiredService<ITotpService>();
            IInstanceSettingsService settingsService = host.Services.GetRequiredService<IInstanceSettingsService>();

            PanelUser root = await userStore.CreateUserAsync(
                new PanelUser
                {
                    DisplayName = "RootOp",
                    IsRoot = true,
                    IsGlobalAdmin = true,
                    FailedAuthAttemptCount = 5,
                    LockedOutUntilUtc = now.AddSeconds(90),
                },
                cancellationToken: ct).ConfigureAwait(true);
            PanelUser admin = await userStore.CreateUserAsync(
                new PanelUser
                {
                    DisplayName = "GlobalAdminOp",
                    IsRoot = false,
                    IsGlobalAdmin = true,
                    FailedAuthAttemptCount = 5,
                    LockedOutUntilUtc = now.AddSeconds(120),
                },
                cancellationToken: ct).ConfigureAwait(true);
            PanelUser member = await userStore.CreateUserAsync(
                new PanelUser
                {
                    DisplayName = "MemberOp",
                    IsRoot = false,
                    IsGlobalAdmin = false,
                    FailedAuthAttemptCount = 5,
                    LockedOutUntilUtc = now.AddSeconds(60),
                },
                cancellationToken: ct).ConfigureAwait(true);
            _ = await mfaStore.SaveTotpAsync(member.Id, new TotpSecretPayload(totpService.GenerateSecretBase32(), member.DisplayName, now), [], ct).ConfigureAwait(true);

            using AsyncServiceScope scope = host.Services.CreateAsyncScope();
            using BunitContext bunit = new();
            _ = bunit.AddAuthorization().SetAuthorized("GlobalAdminOp").SetPolicies(AuthClaims.RootOrGlobalAdminPolicy);
            _ = bunit.Services.AddSingleton<AuthenticationStateProvider>(new FixedAuthStateProvider(
                AuthClaims.BuildClaimsPrincipal(admin, mfaElevatedUntilUtc: now.AddMinutes(10))));
            _ = bunit.Services.AddSingleton(settingsService);
            _ = bunit.Services.AddSingleton(host.Services.GetRequiredService<IInstanceOAuthConfigService>());
            _ = bunit.Services.AddSingleton(host.Services.GetRequiredService<IExternalOidcProviderStore>());
            _ = bunit.Services.AddSingleton<IPlatformOAuthProvider>(new StubOAuthCallbackProvider("twitch", "x", "x", "x"));
            _ = bunit.Services.AddSingleton(scope.ServiceProvider.GetRequiredService<IMfaPolicyService>());
            _ = bunit.Services.AddSingleton(userStore);
            _ = bunit.Services.AddSingleton(mfaStore);
            _ = bunit.Services.AddSingleton(scope.ServiceProvider.GetRequiredService<IAccountLockoutService>());
            _ = bunit.Services.AddSingleton<TimeProvider>(fakeTime);

            IRenderedComponent<AdminAuth> component = bunit.Render<AdminAuth>();
            _ = component.Markup.Should().Contain($"data-admin-lockout-status=\"{member.Id:D}\"");
            _ = component.Markup.Should().Contain($"data-admin-lift-lockout=\"{member.Id:D}\"");
            _ = component.Markup.Should().NotContain($"data-admin-lift-lockout=\"{root.Id:D}\"");
            _ = component.Markup.Should().NotContain($"data-admin-lift-lockout=\"{admin.Id:D}\"");

            await component.Find($"[data-admin-lift-lockout='{member.Id:D}']").ClickAsync().ConfigureAwait(true);
            component.WaitForAssertion(() => _ = component.Markup.Should().Contain("Lifted account lockout for MemberOp"));

            PanelUser refreshedMember = (await userStore.GetByIdAsync(member.Id, ct).ConfigureAwait(true))!;
            _ = refreshedMember.FailedAuthAttemptCount.Should().Be(0);
            _ = refreshedMember.LockedOutUntilUtc.Should().BeNull();
            _ = (await mfaStore.HasAnyCredentialsAsync(member.Id, ct).ConfigureAwait(true)).Should().BeTrue();

            await component.Find("#account-lockout-threshold").ChangeAsync(new ChangeEventArgs { Value = "4" }).ConfigureAwait(true);
            await component.Find("#account-lockout-base-seconds").ChangeAsync(new ChangeEventArgs { Value = "90" }).ConfigureAwait(true);
            await component.Find("#account-lockout-max-seconds").ChangeAsync(new ChangeEventArgs { Value = "1800" }).ConfigureAwait(true);
            await component.Find("#account-lockout-failure-window-minutes").ChangeAsync(new ChangeEventArgs { Value = "720" }).ConfigureAwait(true);
            await component.FindAll("button").First(static b => b.TextContent.Contains("Save Policies", StringComparison.Ordinal)).ClickAsync().ConfigureAwait(true);

            component.WaitForAssertion(() => _ = component.Markup.Should().Contain("Authentication policies updated."));
            InstanceSettings saved = await settingsService.GetAsync(ct).ConfigureAwait(true);
            _ = saved.AccountLockoutThreshold.Should().Be(4);
            _ = saved.AccountLockoutBaseSeconds.Should().Be(90);
            _ = saved.AccountLockoutMaxSeconds.Should().Be(1800);
            _ = saved.AccountLockoutFailureWindowMinutes.Should().Be(720);
        }
    }

    /// <summary>
    /// Verifies that <see cref="Login"/> renders a helpful <c>account_locked</c> message and that <see cref="Setup"/> clarifies Root lockout lifting.
    /// </summary>
    /// <returns>A task representing the asynchronous test execution.</returns>
    [Fact]
    [Trait("Member", "Login")]
    public async Task LoginAndSetup_RenderLockoutAndRootRecoveryGuidance()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        FakeTimeProvider fakeTime = new(new DateTimeOffset(2026, 9, 1, 12, 0, 0, TimeSpan.Zero));
        TestAppHost host = await TestAppHost.CreateAsync(fakeTime, ct).ConfigureAwait(true);
        await using (host.ConfigureAwait(true))
        {
            IPanelUserStore userStore = host.Services.GetRequiredService<IPanelUserStore>();
            _ = await userStore.CreateUserAsync(new PanelUser { DisplayName = "Root", IsRoot = true, IsGlobalAdmin = true }, cancellationToken: ct).ConfigureAwait(true);

            using BunitContext loginCtx = new();
            _ = loginCtx.Services.AddSingleton<IPlatformOAuthProvider>(new StubOAuthCallbackProvider("twitch", "x", "x", "x"));
            _ = loginCtx.Services.AddSingleton(host.Services.GetRequiredService<IInstanceSettingsService>());
            _ = loginCtx.Services.AddSingleton(host.Services.GetRequiredService<IExternalOidcProviderStore>());
            loginCtx.Services.GetRequiredService<NavigationManager>().NavigateTo("http://localhost/login?error=account_locked&retryAfter=120");
            IRenderedComponent<Login> loginComp = loginCtx.Render<Login>();
            _ = loginComp.Markup.Should().Contain("temporarily locked").And.Contain("120 second(s)").And.Contain("/setup-recovery");

            using BunitContext setupCtx = new();
            _ = setupCtx.Services.AddSingleton<IBootstrapTokenService>(new StubBootstrapTokenService());
            _ = setupCtx.Services.AddSingleton(userStore);
            _ = setupCtx.Services.AddSingleton(host.Services.GetRequiredService<IInstanceSettingsService>());
            _ = setupCtx.Services.AddSingleton(host.Services.GetRequiredService<IInstanceOAuthConfigService>());
            _ = setupCtx.Services.AddSingleton<IPlatformOAuthProvider>(new StubOAuthCallbackProvider("twitch", "x", "x", "x"));
            IRenderedComponent<Setup> setupComp = setupCtx.Render<Setup>();
            _ = setupComp.Markup.Should().Contain("automatically lifts any Root account lockout");
        }
    }

    #endregion

    #region Helpers

    /// <summary>
    /// Creates an authenticated JSON HTTP request using test header authentication.
    /// </summary>
    private static HttpRequestMessage CreateJsonRequest(HttpMethod method, string path, string json, PanelUser user)
    {
        HttpRequestMessage request = new(method, path)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json"),
        };
        AddTestAuthHeaders(request, user);
        return request;
    }

    /// <summary>
    /// Attaches test identity headers read by <see cref="HeaderTestAuthHandler"/>.
    /// </summary>
    private static void AddTestAuthHeaders(HttpRequestMessage request, PanelUser user)
    {
        request.Headers.Add("X-Test-UserId", user.Id.ToString("D"));
        request.Headers.Add("X-Test-UserName", user.DisplayName);
        request.Headers.Add("X-Test-IsRoot", user.IsRoot ? "true" : "false");
        request.Headers.Add("X-Test-IsGlobalAdmin", user.IsGlobalAdmin ? "true" : "false");
    }

    /// <summary>
    /// Serializes and time-limits a cookie payload via <see cref="IDataProtectionProvider"/>.
    /// </summary>
    private static string ProtectPayload<T>(IDataProtectionProvider dp, string purpose, TimeSpan lifetime, T payload)
    {
        ITimeLimitedDataProtector protector = dp.CreateProtector(purpose).ToTimeLimitedDataProtector();
        return protector.Protect(JsonSerializer.Serialize(payload), lifetime);
    }

    /// <summary>
    /// Hosts real StreamActions Core, Database (SQLite), and Web services on an ephemeral <see cref="TestServer"/>.
    /// </summary>
    private sealed class TestAppHost : IAsyncDisposable
    {
        /// <summary>
        /// Temporary SQLite database file path.
        /// </summary>
        private readonly string _dbPath;

        /// <summary>
        /// Initializes a new instance of the <see cref="TestAppHost"/> class.
        /// </summary>
        /// <param name="app">The started web application.</param>
        /// <param name="dbPath">The temporary SQLite database path.</param>
        private TestAppHost(WebApplication app, string dbPath)
        {
            this.App = app;
            this._dbPath = dbPath;
        }

        /// <summary>
        /// Gets the running <see cref="WebApplication"/>.
        /// </summary>
        public WebApplication App { get; }

        /// <summary>
        /// Gets the root service provider.
        /// </summary>
        public IServiceProvider Services => this.App.Services;

        /// <summary>
        /// Builds and starts a <see cref="TestAppHost"/> using a fresh isolated SQLite file.
        /// </summary>
        public static async Task<TestAppHost> CreateAsync(
            FakeTimeProvider fakeTime,
            CancellationToken ct,
            Action<IServiceCollection>? extraServices = null)
        {
            string dbPath = Path.Combine(Path.GetTempPath(), $"sa-lockout-{Guid.NewGuid():N}.db");
            SqliteConnectionStringBuilder csb = new() { DataSource = dbPath, Pooling = false };

            Dictionary<string, string?> configValues = new()
            {
                ["Bootstrap:Database:Provider"] = "Sqlite",
                ["Bootstrap:Database:ConnectionString"] = csb.ConnectionString,
            };
            IConfigurationRoot config = new ConfigurationBuilder()
                .AddInMemoryCollection(configValues)
                .Build();

            WebApplicationBuilder builder = WebApplication.CreateBuilder();
            _ = builder.WebHost.UseTestServer();
            _ = builder.Services.AddSingleton<TimeProvider>(fakeTime);
            _ = builder.Services.AddDataProtection().SetApplicationName($"sa-lockout-{Guid.NewGuid():N}");
            _ = builder.Services.AddStreamActionsCore(config);
            _ = builder.Services.AddStreamActionsDatabase(config);
            _ = builder.Services.AddStreamActionsWeb();
            _ = builder.Services.AddSingleton<IBootstrapTokenService>(new StubBootstrapTokenService());
            _ = builder.Services.AddAuthentication("TestHeader")
                .AddScheme<AuthenticationSchemeOptions, HeaderTestAuthHandler>("TestHeader", null);
            _ = builder.Services.Configure<AuthenticationOptions>(static o =>
            {
                o.DefaultAuthenticateScheme = "TestHeader";
                o.DefaultChallengeScheme = "TestHeader";
                o.DefaultScheme = "TestHeader";
            });
            _ = builder.Services.RemoveAll<IHostedService>();
            extraServices?.Invoke(builder.Services);

            WebApplication app = builder.Build();
            IDbContextFactory<StreamActionsDbContext> contextFactory = app.Services.GetRequiredService<IDbContextFactory<StreamActionsDbContext>>();
            StreamActionsDbContext initDb = await contextFactory.CreateDbContextAsync(ct).ConfigureAwait(false);
            await using (initDb.ConfigureAwait(false))
            {
                _ = await initDb.Database.EnsureCreatedAsync(ct).ConfigureAwait(false);
            }

            _ = app.Use(static async (ctx, next) =>
            {
                if (ctx.Request.Headers.TryGetValue("X-Test-Ip", out Microsoft.Extensions.Primitives.StringValues ipHeader)
                    && IPAddress.TryParse(ipHeader.FirstOrDefault(), out IPAddress? parsedIp))
                {
                    ctx.Connection.RemoteIpAddress = parsedIp;
                }

                await next().ConfigureAwait(false);
            });
            _ = app.UseAuthentication();
            _ = app.UseRateLimiter();
            _ = app.UseAuthorization();
            _ = app.MapSetupEndpoints();
            _ = app.MapAuthEndpoints();
            _ = app.MapMfaEndpoints();
            _ = app.MapMediaVfsEndpoints();
            _ = app.MapOverlayEndpoints();
            await app.StartAsync(ct).ConfigureAwait(false);
            return new TestAppHost(app, dbPath);
        }

        /// <inheritdoc/>
        public async ValueTask DisposeAsync()
        {
            await this.App.StopAsync().ConfigureAwait(false);
            await this.App.DisposeAsync().ConfigureAwait(false);
            TryDelete(this._dbPath);
            TryDelete($"{this._dbPath}-wal");
            TryDelete($"{this._dbPath}-shm");
        }

        /// <summary>
        /// Deletes a temporary file if it exists.
        /// </summary>
        private static void TryDelete(string path)
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
    }

    /// <summary>
    /// Authentication handler creating a <see cref="ClaimsPrincipal"/> from test request headers.
    /// </summary>
    [SuppressMessage("Performance", "CA1812:Avoid uninstantiated internal classes", Justification = "Instantiated by ASP.NET Core authentication middleware via DI.")]
    private sealed class HeaderTestAuthHandler(
        IOptionsMonitor<AuthenticationSchemeOptions> options,
        ILoggerFactory logger,
        UrlEncoder encoder)
        : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        /// <inheritdoc/>
        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            if (!this.Request.Headers.TryGetValue("X-Test-UserId", out Microsoft.Extensions.Primitives.StringValues rawId)
                || !Guid.TryParse(rawId.FirstOrDefault(), out Guid userId))
            {
                return Task.FromResult(AuthenticateResult.NoResult());
            }

            PanelUser user = new()
            {
                Id = userId,
                DisplayName = this.Request.Headers["X-Test-UserName"].FirstOrDefault() ?? "TestUser",
                IsRoot = string.Equals(this.Request.Headers["X-Test-IsRoot"].FirstOrDefault(), "true", StringComparison.OrdinalIgnoreCase),
                IsGlobalAdmin = string.Equals(this.Request.Headers["X-Test-IsGlobalAdmin"].FirstOrDefault(), "true", StringComparison.OrdinalIgnoreCase),
            };
            ClaimsPrincipal principal = AuthClaims.BuildClaimsPrincipal(user, authProvider: "twitch");
            return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(principal, this.Scheme.Name)));
        }
    }

    /// <summary>
    /// Fixed <see cref="AuthenticationStateProvider"/> for bUnit component tests.
    /// </summary>
    private sealed class FixedAuthStateProvider(ClaimsPrincipal principal) : AuthenticationStateProvider
    {
        /// <inheritdoc/>
        public override Task<AuthenticationState> GetAuthenticationStateAsync() =>
            Task.FromResult(new AuthenticationState(principal));
    }

    /// <summary>
    /// Minimal <see cref="IBootstrapTokenService"/> stub.
    /// </summary>
    private sealed class StubBootstrapTokenService : IBootstrapTokenService
    {
        /// <inheritdoc/>
        public BootstrapTokenRequestResult RequestOrReuseActiveToken() => new(true, "stub-token", null);

        /// <inheritdoc/>
        public string GetOrCreateToken() => "stub-token";

        /// <inheritdoc/>
        public bool ValidateToken(string candidate) => false;

        /// <inheritdoc/>
        public void Invalidate()
        {
        }
    }

    /// <summary>
    /// Minimal <see cref="IPlatformOAuthProvider"/> stub returning a deterministic user identity on callback exchange.
    /// </summary>
    private sealed class StubOAuthCallbackProvider(string platformId, string userId, string username, string displayName) : IPlatformOAuthProvider
    {
        /// <inheritdoc/>
        public string PlatformId => platformId;

        /// <inheritdoc/>
        public IReadOnlyList<string> DefaultLoginScopes => [];

        /// <inheritdoc/>
        public IReadOnlyList<string> DefaultBroadcasterScopes => [];

        /// <inheritdoc/>
        public IReadOnlyList<string> DefaultBotScopes => [];

        /// <inheritdoc/>
        public Uri BuildAuthorizationUri(string clientId, Uri redirectUri, IReadOnlyCollection<string>? scopes, string state, bool forceVerify = false, string? nonce = null, string? codeChallenge = null, string? codeChallengeMethod = null) =>
            new("https://example.test/authorize");

        /// <inheritdoc/>
        public ValueTask<PlatformOAuthTokenResult> ExchangeCodeAsync(string clientId, string? clientSecret, string code, Uri redirectUri, string? expectedNonce = null, string? codeVerifier = null, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(new PlatformOAuthTokenResult("at", "rt", DateTimeOffset.UtcNow.AddHours(1), [], "bearer", userId, username, displayName));

        /// <inheritdoc/>
        public ValueTask<PlatformOAuthTokenResult> RefreshTokenAsync(string clientId, string? clientSecret, string refreshToken, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<PlatformTokenValidationResult> ValidateTokenAsync(string accessToken, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask RevokeTokenAsync(string clientId, string token, CancellationToken cancellationToken = default) =>
            ValueTask.CompletedTask;
    }

    /// <summary>
    /// Stub <see cref="IWorkspaceMediaAssetService"/> enforcing a small configured maximum file size quota.
    /// </summary>
    private sealed class SmallQuotaMediaAssetService(long maxFileSizeBytes) : IWorkspaceMediaAssetService
    {
        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<WorkspaceMediaAsset>> ListAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<WorkspaceMediaAsset>>([]);

        /// <inheritdoc/>
        public ValueTask<WorkspaceMediaAsset?> GetByIdAsync(Guid workspaceId, Guid assetId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<WorkspaceMediaAsset?>(null);

        /// <inheritdoc/>
        public ValueTask<WorkspaceMediaAsset?> GetByPathAsync(Guid workspaceId, string vfsPath, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<WorkspaceMediaAsset?>(null);

        /// <inheritdoc/>
        public ValueTask<WorkspaceMediaStorageSummary> GetStorageSummaryAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(new WorkspaceMediaStorageSummary(0, 1024 * 1024, maxFileSizeBytes, 0, 1024 * 1024, 0));

        /// <inheritdoc/>
        public ValueTask<MediaUploadResult> UploadAsync(MediaUploadRequest request, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(new MediaUploadResult(false, MediaUploadStatus.FileTooLarge, FailureReason: "Too large."));

        /// <inheritdoc/>
        public ValueTask<MediaDeleteResult> DeleteAsync(Guid workspaceId, Guid assetId, bool force = false, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(new MediaDeleteResult(false, MediaDeleteStatus.NotFound, []));
    }

    #endregion
}
