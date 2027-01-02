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

using AngleSharp.Dom;
using Bunit;
using FluentAssertions;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Primitives;
using Microsoft.Extensions.Time.Testing;
using StreamActions.Core.Auth;
using StreamActions.Core.Entities.Features;
using StreamActions.Core.Entities.Workspaces;
using StreamActions.Core.Loyalty;
using StreamActions.Core.Workspaces;
using StreamActions.Web.Components.Layout;
using StreamActions.Web.Endpoints;
using StreamActions.Web.Portal;
using System.Collections.Concurrent;
using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using Xunit;
using XunitTestContext = Xunit.TestContext;

namespace StreamActions.Web.Tests;

/// <summary>
/// Unit, bUnit, and endpoint integration tests covering the Public Viewer Portal infrastructure.
/// </summary>
public sealed partial class ViewerPortalInfrastructureTests
{
    #region ViewerPortalRateLimiter

    [Fact]
    [Trait("Member", "TryConsume")]
    public void TryConsume_EnforcesViewerAndIpSlidingWindowsWithPruning()
    {
        FakeTimeProvider timeProvider = new(new DateTimeOffset(2026, 6, 1, 12, 0, 0, TimeSpan.Zero));
        ViewerPortalRateLimiter limiter = new(
            timeProvider,
            new ViewerPortalRateLimiterOptions
            {
                ViewerPermitLimit = 2,
                ViewerWindow = TimeSpan.FromSeconds(60),
                IpPermitLimit = 4,
                IpWindow = TimeSpan.FromSeconds(60),
                MaxTrackedKeys = 3,
            });

        Guid wsId = Guid.NewGuid();
        Guid viewerA = Guid.NewGuid();
        Guid viewerB = Guid.NewGuid();

        _ = limiter.TryConsume(wsId, viewerA, "198.51.100.1").IsAllowed.Should().BeTrue();
        _ = limiter.TryConsume(wsId, viewerA, "198.51.100.1").IsAllowed.Should().BeTrue();

        ViewerPortalRateLimitResult viewerBlocked = limiter.TryConsume(wsId, viewerA, "198.51.100.1");
        _ = viewerBlocked.IsAllowed.Should().BeFalse();
        _ = viewerBlocked.RetryAfter.Should().BeGreaterThan(TimeSpan.Zero);

        // viewerA blocked above must NOT have consumed from the shared IP bucket (still 2/4 used).
        _ = limiter.TryConsume(wsId, viewerB, "198.51.100.1").IsAllowed.Should().BeTrue();
        _ = limiter.TryConsume(wsId, viewerB, "198.51.100.1").IsAllowed.Should().BeTrue();

        // 5th request from same IP across viewers hits IP limit (4/60s).
        ViewerPortalRateLimitResult ipBlocked = limiter.TryConsume(wsId, Guid.NewGuid(), "198.51.100.1");
        _ = ipBlocked.IsAllowed.Should().BeFalse();

        // Advance past window -> permits replenish.
        timeProvider.Advance(TimeSpan.FromSeconds(61));
        _ = limiter.TryConsume(wsId, viewerA, "198.51.100.1").IsAllowed.Should().BeTrue();

        // Trigger bounded pruning beyond MaxTrackedKeys (3).
        for (int i = 0; i < 10; i++)
        {
            _ = limiter.TryConsume(wsId, Guid.NewGuid(), $"203.0.113.{i}");
        }

        _ = limiter.TrackedViewerKeyCount.Should().BeLessThanOrEqualTo(3);
        _ = limiter.TrackedIpKeyCount.Should().BeLessThanOrEqualTo(3);
    }

    #endregion

    #region ViewerSessionCookieHelper

    [Fact]
    [Trait("Member", "ReadCookie")]
    public void ViewerSessionCookieHelper_EnforcesWorkspaceIsolationExpirationAndHttpOnlyFlags()
    {
        FakeTimeProvider timeProvider = new(new DateTimeOffset(2026, 6, 1, 12, 0, 0, TimeSpan.Zero));
        IDataProtectionProvider dp = DataProtectionProvider.Create("ViewerPortalTest");
        ViewerSessionCookieHelper helper = new(dp, timeProvider);

        Guid wsA = Guid.NewGuid();
        Guid wsB = Guid.NewGuid();
        ViewerSessionCookiePayload payload = new(
            WorkspaceId: wsA,
            ViewerProfileId: Guid.NewGuid(),
            PlatformId: "twitch",
            PlatformUserId: "tw-123",
            Login: "viewer1",
            DisplayName: "ViewerOne",
            Designations: PlatformUserDesignations.Everyone,
            IssuedAtUtc: timeProvider.GetUtcNow(),
            ExpiresAtUtc: timeProvider.GetUtcNow().AddHours(1));

        DefaultHttpContext writeContext = new();
        writeContext.Request.IsHttps = true;
        helper.WriteCookie(writeContext, payload);

        string setCookie = writeContext.Response.Headers.SetCookie.ToString();
        _ = setCookie.Should().Contain($"{ViewerSessionCookieHelper.CookieName}=");
        _ = setCookie.Should().Contain("httponly");
        _ = setCookie.Should().Contain("samesite=lax");
        _ = setCookie.Should().Contain("secure");
        _ = setCookie.Should().Contain("path=/");

        string rawCookieValue = ExtractCookieValueFromSetCookie(setCookie, ViewerSessionCookieHelper.CookieName);
        DefaultHttpContext readContext = new();
        readContext.Request.Headers.Cookie = $"{ViewerSessionCookieHelper.CookieName}={rawCookieValue}";

        ViewerSessionCookiePayload? valid = helper.ReadCookie(readContext, wsA);
        _ = valid.Should().NotBeNull();
        _ = valid!.ViewerProfileId.Should().Be(payload.ViewerProfileId);

        // Cross-workspace leakage must be prevented.
        _ = helper.ReadCookie(readContext, wsB).Should().BeNull();

        // Tampered value returns null.
        _ = helper.Unprotect(rawCookieValue + "tamper", wsA).Should().BeNull();

        // Expired cookie returns null.
        timeProvider.Advance(TimeSpan.FromHours(2));
        _ = helper.ReadCookie(readContext, wsA).Should().BeNull();
    }

    #endregion

    #region ViewerPortalService

    [Fact]
    [Trait("Member", "EvaluatePageAccessAsync")]
    public async Task EvaluatePageAccessAsync_EnforcesHierarchyEnabledPagesAndAvailablePlatforms()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        FakeTimeProvider timeProvider = new(new DateTimeOffset(2026, 6, 1, 12, 0, 0, TimeSpan.Zero));
        IDataProtectionProvider dp = DataProtectionProvider.Create("ViewerPortalServiceTest");
        ViewerSessionCookieHelper cookieHelper = new(dp, timeProvider);

        Workspace workspace = new()
        {
            Id = Guid.NewGuid(),
            OwnerUserId = Guid.NewGuid(),
            Name = "Creator Hub",
            Slug = "creator-hub",
            PrimaryPlatformId = "twitch",
            AllowAnonymousPublicPages = true,
            AllowViewerLogin = true,
            TimeZoneId = "America/New_York",
        };

        InMemoryWorkspaceStore workspaceStore = new([workspace]);
        StubPermissionService permissionService = new();
        permissionService.AllowKey(BuiltInPermissionKeys.FeaturePublicAnonymousAccess);
        permissionService.AllowKey(BuiltInPermissionKeys.FeaturePublicViewerLogin);
        permissionService.AllowKey(BuiltInPermissionKeys.FeaturePublicViewerActions);
        permissionService.AllowKey(BuiltInPermissionKeys.UiPublicCommandsView);
        permissionService.AllowKey(BuiltInPermissionKeys.UiPublicPollsView);
        permissionService.AllowKey(BuiltInPermissionKeys.UiPublicPollsVote);
        permissionService.AllowKey(BuiltInPermissionKeys.UiPublicProfileView);
        permissionService.AllowKey(BuiltInPermissionKeys.UiPublicProfileLink);

        StubOAuthConfigResolver oauthResolver = new();
        oauthResolver.SetPlatform("twitch", "cid-twitch");

        StubViewerIdentityService identityService = new();
        Guid profileId = Guid.NewGuid();
        identityService.SetIdentities(workspace.Id, profileId,
        [
            new WorkspaceViewerIdentity
            {
                Id = Guid.NewGuid(),
                WorkspaceId = workspace.Id,
                ViewerProfileId = profileId,
                PlatformId = "twitch",
                PlatformUserId = "tw-99",
                NormalizedLogin = "alice",
                DisplayName = "Alice",
                IsPrimary = true,
            },
        ]);

        ViewerPortalService service = new(
            workspaceStore,
            permissionService,
            cookieHelper,
            oauthResolver,
            [new StubOAuthProvider("twitch"), new StubOAuthProvider("kick")],
            identityService,
            httpContextAccessor: null,
            timeProvider: timeProvider);

        // Missing slug -> NotFound
        PortalPageContext notFound = await service.EvaluatePageAccessAsync("does-not-exist", BuiltInPermissionKeys.UiPublicPollsView, ct: ct);
        _ = notFound.AccessStatus.Should().Be(PortalAccessStatus.NotFound);

        // Anonymous visitor -> AllowedReadOnly, CanInteract = false, only configured Twitch platform shown
        PortalPageContext anonPolls = await service.EvaluatePageAccessAsync(
            "creator-hub",
            BuiltInPermissionKeys.UiPublicPollsView,
            BuiltInPermissionKeys.UiPublicPollsVote,
            ct: ct);

        _ = anonPolls.AccessStatus.Should().Be(PortalAccessStatus.AllowedReadOnly);
        _ = anonPolls.CanInteract.Should().BeFalse();
        _ = anonPolls.AllowAnonymous.Should().BeTrue();
        _ = anonPolls.AllowViewerLogin.Should().BeTrue();
        _ = anonPolls.AllowViewerActions.Should().BeTrue();
        _ = anonPolls.EnabledPages.Select(static p => p.Key).Should().BeEquivalentTo(["commands", "polls", "profile"]);
        _ = anonPolls.AvailableOAuthPlatforms.Select(static p => p.PlatformId).Should().BeEquivalentTo(["twitch"]);
        _ = anonPolls.WorkspaceTimeZone.Id.Should().NotBeNullOrWhiteSpace();

        // Signed-in viewer -> AllowedInteractive, LinkedIdentities populated
        ViewerSessionCookiePayload viewer = new(
            workspace.Id,
            profileId,
            "twitch",
            "tw-99",
            "alice",
            "Alice",
            PlatformUserDesignations.Everyone,
            timeProvider.GetUtcNow(),
            timeProvider.GetUtcNow().AddHours(1));

        PortalPageContext signedInPolls = await service.EvaluatePageAccessAsync(
            "creator-hub",
            BuiltInPermissionKeys.UiPublicPollsView,
            BuiltInPermissionKeys.UiPublicPollsVote,
            viewerOverride: viewer,
            ct: ct);

        _ = signedInPolls.AccessStatus.Should().Be(PortalAccessStatus.AllowedInteractive);
        _ = signedInPolls.CanInteract.Should().BeTrue();
        _ = signedInPolls.LinkedIdentities.Should().HaveCount(1);

        // Disable viewer actions globally -> downgrades to AllowedReadOnly
        permissionService.DenyKey(BuiltInPermissionKeys.FeaturePublicViewerActions);
        PortalPageContext actionsDisabled = await service.EvaluatePageAccessAsync(
            "creator-hub",
            BuiltInPermissionKeys.UiPublicPollsView,
            BuiltInPermissionKeys.UiPublicPollsVote,
            viewerOverride: viewer,
            ct: ct);

        _ = actionsDisabled.AccessStatus.Should().Be(PortalAccessStatus.AllowedReadOnly);
        _ = actionsDisabled.CanInteract.Should().BeFalse();

        // Disable anonymous access while login remains enabled -> RequireViewerLogin
        workspace.AllowAnonymousPublicPages = false;
        PortalPageContext requireLogin = await service.EvaluatePageAccessAsync(
            "creator-hub",
            BuiltInPermissionKeys.UiPublicPollsView,
            ct: ct);

        _ = requireLogin.AccessStatus.Should().Be(PortalAccessStatus.RequireViewerLogin);

        // Disable viewer login too -> Forbidden
        workspace.AllowViewerLogin = false;
        PortalPageContext forbidden = await service.EvaluatePageAccessAsync(
            "creator-hub",
            BuiltInPermissionKeys.UiPublicPollsView,
            ct: ct);

        _ = forbidden.AccessStatus.Should().Be(PortalAccessStatus.Forbidden);
    }

    [Fact]
    [Trait("Member", "EvaluateSimulcastEligibility")]
    public void EvaluateSimulcastEligibility_FormatsBadgesAndEvaluatesLinkedIdentities()
    {
        IDataProtectionProvider dp = DataProtectionProvider.Create("SimulcastTest");
        ViewerPortalService service = new(
            new InMemoryWorkspaceStore([]),
            new StubPermissionService(),
            new ViewerSessionCookieHelper(dp),
            new StubOAuthConfigResolver(),
            []);

        WorkspaceViewerIdentity twitchIdentity = new()
        {
            Id = Guid.NewGuid(),
            WorkspaceId = Guid.NewGuid(),
            ViewerProfileId = Guid.NewGuid(),
            PlatformId = "twitch",
            PlatformUserId = "tw-1",
            NormalizedLogin = "alice",
            DisplayName = "Alice",
        };

        SimulcastPlatformEligibility unrestricted = service.EvaluateSimulcastEligibility(null, [], "demo");
        _ = unrestricted.IsEligible.Should().BeTrue();
        _ = unrestricted.HasPlatformRestriction.Should().BeFalse();
        _ = unrestricted.BadgeText.Should().BeNull();

        string twitchOnlyJson = "{\"allowedPlatformIds\":[\"twitch\"]}";
        SimulcastPlatformEligibility missingTwitch = service.EvaluateSimulcastEligibility(twitchOnlyJson, [], "demo");
        _ = missingTwitch.IsEligible.Should().BeFalse();
        _ = missingTwitch.HasPlatformRestriction.Should().BeTrue();
        _ = missingTwitch.BadgeText.Should().Be("Twitch Only");
        _ = missingTwitch.MissingPlatformPrompt.Should().Contain("/c/demo/profile");

        SimulcastPlatformEligibility hasTwitch = service.EvaluateSimulcastEligibility(twitchOnlyJson, [twitchIdentity], "demo");
        _ = hasTwitch.IsEligible.Should().BeTrue();
        _ = hasTwitch.BadgeText.Should().Be("Twitch Only");
        _ = hasTwitch.MissingPlatformPrompt.Should().BeNull();

        string multiJson = "{\"allowedPlatformIds\":[\"twitch\",\"kick\"]}";
        SimulcastPlatformEligibility multiEligible = service.EvaluateSimulcastEligibility(multiJson, [twitchIdentity], "demo");
        _ = multiEligible.IsEligible.Should().BeTrue();
        _ = multiEligible.BadgeText.Should().Be("Twitch / Kick Only");
    }

    #endregion

    #region ViewerPortalAuthEndpoints

    [Fact]
    [Trait("Member", "MapViewerPortalAuthEndpoints")]
    public async Task ViewerPortalAuthEndpoints_LoginLinkLogoutAndBurstRateLimitWorkEndToEnd()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        FakeTimeProvider timeProvider = new(new DateTimeOffset(2026, 6, 1, 12, 0, 0, TimeSpan.Zero));
        Workspace workspace = new()
        {
            Id = Guid.NewGuid(),
            OwnerUserId = Guid.NewGuid(),
            Name = "Portal Stream",
            Slug = "portal-stream",
            PrimaryPlatformId = "twitch",
            AllowAnonymousPublicPages = true,
            AllowViewerLogin = true,
        };

        InMemoryWorkspaceStore workspaceStore = new([workspace]);
        StubPermissionService permissionService = new();
        permissionService.AllowKey(BuiltInPermissionKeys.FeaturePublicViewerLogin);
        permissionService.AllowKey(BuiltInPermissionKeys.FeaturePublicViewerActions);
        permissionService.AllowKey(BuiltInPermissionKeys.UiPublicProfileLink);

        StubOAuthConfigResolver oauthResolver = new();
        oauthResolver.SetPlatform("twitch", "viewer-cid");
        oauthResolver.SetPlatform("kick", "kick-cid");

        StubOAuthProvider twitchProvider = new("twitch")
        {
            NextTokenResult = new PlatformOAuthTokenResult(
                "tw-token",
                Scopes: ["openid"],
                TokenType: "bearer",
                PlatformUserId: "tw-user-1",
                PlatformUsername: "alice_tw",
                DisplayName: "AliceTW"),
        };
        StubOAuthProvider kickProvider = new("kick")
        {
            NextTokenResult = new PlatformOAuthTokenResult(
                "kick-token",
                Scopes: ["user:read"],
                TokenType: "bearer",
                PlatformUserId: "kick-user-1",
                PlatformUsername: "alice_kick",
                DisplayName: "AliceKick"),
        };

        StubViewerProfileStore profileStore = new();
        StubViewerIdentityService identityService = new();
        ViewerPortalRateLimiter rateLimiter = new(
            timeProvider,
            new ViewerPortalRateLimiterOptions
            {
                ViewerPermitLimit = 20,
                ViewerWindow = TimeSpan.FromSeconds(60),
                IpPermitLimit = 10,
                IpWindow = TimeSpan.FromSeconds(60),
            });

        WebApplicationBuilder builder = WebApplication.CreateBuilder();
        _ = builder.WebHost.UseTestServer();
        _ = builder.Services.AddDataProtection();
        _ = builder.Services.AddAntiforgery();
        _ = builder.Services.AddSingleton<TimeProvider>(timeProvider);
        _ = builder.Services.AddSingleton<IWorkspaceStore>(workspaceStore);
        _ = builder.Services.AddSingleton<IPermissionService>(permissionService);
        _ = builder.Services.AddSingleton<IOAuthClientConfigResolver>(oauthResolver);
        _ = builder.Services.AddSingleton<IPlatformOAuthProvider>(twitchProvider);
        _ = builder.Services.AddSingleton<IPlatformOAuthProvider>(kickProvider);
        _ = builder.Services.AddSingleton<IViewerProfileStore>(profileStore);
        _ = builder.Services.AddSingleton<IViewerIdentityService>(identityService);
        _ = builder.Services.AddSingleton<IViewerPortalRateLimiter>(rateLimiter);
        _ = builder.Services.AddSingleton<ViewerSessionCookieHelper>();

        await using WebApplication app = builder.Build();
        _ = app.UseAntiforgery();
        _ = app.MapViewerPortalAuthEndpoints();
        _ = app.MapGet("/antiforgery-token", (HttpContext ctx, IAntiforgery af) =>
        {
            AntiforgeryTokenSet tokens = af.GetAndStoreTokens(ctx);
            return Results.Json(new { token = tokens.RequestToken });
        });
        await app.StartAsync(ct);

        using HttpClient client = app.GetTestClient();

        // 1. Login initiation redirects with PKCE S256 and DefaultLoginScopes, and blocks open redirects
        HttpResponseMessage loginRedirect = await client.GetAsync(
            new Uri("/c/portal-stream/auth/twitch/login?flow=login&returnUrl=https://evil.example/phish", UriKind.Relative),
            ct);

        _ = loginRedirect.StatusCode.Should().Be(HttpStatusCode.Redirect);
        Uri authUri = loginRedirect.Headers.Location!;
        Dictionary<string, StringValues> authQuery = QueryHelpers.ParseQuery(authUri.Query);
        _ = authQuery["code_challenge_method"].ToString().Should().Be("S256");
        _ = authQuery["code_challenge"].ToString().Should().NotBeNullOrWhiteSpace();
        _ = authQuery["nonce"].ToString().Should().NotBeNullOrWhiteSpace();
        _ = authQuery["scope"].ToString().Should().Be("openid");
        string state = authQuery["state"].ToString();
        _ = state.Should().NotBeNullOrWhiteSpace();

        string flowCookieHeader = ExtractCookiePair(loginRedirect, ViewerSessionCookieHelper.AuthFlowCookieName);

        // 2. Callback completes login, writes StreamActions.Viewer cookie, and falls back to /c/portal-stream
        using HttpRequestMessage callbackRequest = new(
            HttpMethod.Get,
            $"/c/portal-stream/auth/twitch/callback?code=auth-code-1&state={Uri.EscapeDataString(state)}");
        callbackRequest.Headers.Add("Cookie", flowCookieHeader);

        HttpResponseMessage callbackResponse = await client.SendAsync(callbackRequest, ct);
        _ = callbackResponse.StatusCode.Should().Be(HttpStatusCode.Redirect);
        _ = callbackResponse.Headers.Location!.ToString().Should().Be("/c/portal-stream");
        _ = twitchProvider.LastCodeVerifier.Should().NotBeNullOrWhiteSpace();

        string viewerCookieHeader = ExtractCookiePair(callbackResponse, ViewerSessionCookieHelper.CookieName);
        _ = viewerCookieHeader.Should().StartWith($"{ViewerSessionCookieHelper.CookieName}=");

        // 3. flow=link requires active viewer session; without cookie returns 401
        HttpResponseMessage unauthLink = await client.GetAsync(
            new Uri("/c/portal-stream/auth/kick/login?flow=link", UriKind.Relative),
            ct);
        _ = unauthLink.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        // 4. flow=link with viewer cookie initiates PKCE flow and links Kick identity
        using HttpRequestMessage linkLoginRequest = new(
            HttpMethod.Get,
            "/c/portal-stream/auth/kick/login?flow=link");
        linkLoginRequest.Headers.Add("Cookie", viewerCookieHeader);
        HttpResponseMessage linkLoginRedirect = await client.SendAsync(linkLoginRequest, ct);

        _ = linkLoginRedirect.StatusCode.Should().Be(HttpStatusCode.Redirect);
        Dictionary<string, StringValues> linkQuery = QueryHelpers.ParseQuery(linkLoginRedirect.Headers.Location!.Query);
        string linkState = linkQuery["state"].ToString();
        string linkFlowCookie = ExtractCookiePair(linkLoginRedirect, ViewerSessionCookieHelper.AuthFlowCookieName);

        using HttpRequestMessage linkCallbackRequest = new(
            HttpMethod.Get,
            $"/c/portal-stream/auth/kick/callback?code=kick-code&state={Uri.EscapeDataString(linkState)}");
        linkCallbackRequest.Headers.Add("Cookie", $"{viewerCookieHeader}; {linkFlowCookie}");
        HttpResponseMessage linkCallbackResponse = await client.SendAsync(linkCallbackRequest, ct);

        _ = linkCallbackResponse.StatusCode.Should().Be(HttpStatusCode.Redirect);
        _ = linkCallbackResponse.Headers.Location!.ToString().Should().Be("/c/portal-stream/profile?linkStatus=linked");
        _ = identityService.ConnectedCalls.Should().ContainSingle(c => c.PlatformId == "kick" && c.PlatformUserId == "kick-user-1");

        // 5. Logout clears StreamActions.Viewer cookie with antiforgery and validates returnUrl
        HttpResponseMessage afResp = await client.GetAsync(new Uri("/antiforgery-token", UriKind.Relative), ct);
        string afJson = await afResp.Content.ReadAsStringAsync(ct);
        using JsonDocument afDoc = JsonDocument.Parse(afJson);
        string afToken = afDoc.RootElement.GetProperty("token").GetString()!;
        string afCookie = afResp.Headers.GetValues("Set-Cookie")
            .First(static c => c.Contains("AspNetCore.Antiforgery", StringComparison.OrdinalIgnoreCase))
            .Split(';', 2)[0];

        using HttpRequestMessage logoutReq = new(HttpMethod.Post, "/c/portal-stream/auth/logout");
        logoutReq.Headers.Add("Cookie", $"{viewerCookieHeader}; {afCookie}; StreamActions.Auth=panel-token");
        logoutReq.Content = new FormUrlEncodedContent(
        [
            new KeyValuePair<string, string>("__RequestVerificationToken", afToken),
            new KeyValuePair<string, string>("returnUrl", "/c/portal-stream/polls"),
        ]);
        HttpResponseMessage logoutResp = await client.SendAsync(logoutReq, ct);

        _ = logoutResp.StatusCode.Should().Be(HttpStatusCode.Redirect);
        _ = logoutResp.Headers.Location!.ToString().Should().Be("/c/portal-stream/polls");
        IEnumerable<string> logoutSetCookies = logoutResp.Headers.GetValues("Set-Cookie");
        _ = logoutSetCookies.Should().Contain(c => c.StartsWith($"{ViewerSessionCookieHelper.CookieName}=;", StringComparison.OrdinalIgnoreCase));
        _ = logoutSetCookies.Should().NotContain(c => c.StartsWith("StreamActions.Auth=", StringComparison.OrdinalIgnoreCase));

        // 6. Burst exceeds IP limit (10/60s) -> returns 429 Too Many Requests
        HttpStatusCode lastStatus = HttpStatusCode.OK;
        for (int i = 0; i < 12; i++)
        {
            HttpResponseMessage burstResp = await client.GetAsync(
                new Uri("/c/portal-stream/auth/twitch/login?flow=login", UriKind.Relative),
                ct);
            lastStatus = burstResp.StatusCode;
            if (lastStatus == HttpStatusCode.TooManyRequests)
            {
                break;
            }
        }

        _ = lastStatus.Should().Be(HttpStatusCode.TooManyRequests);
    }

    #endregion

    #region PublicPortalLayoutAndCss

    [Fact]
    [Trait("Member", "PublicPortalLayout")]
    public void PublicPortalLayout_RendersLightweightMobileFirstShellWithoutSidebarOrInlineStyles()
    {
        using BunitContext ctx = new();
        Workspace workspace = new()
        {
            Id = Guid.NewGuid(),
            OwnerUserId = Guid.NewGuid(),
            Name = "Streamer Portal",
            Slug = "streamer",
            PrimaryPlatformId = "twitch",
            AllowAnonymousPublicPages = true,
            AllowViewerLogin = true,
        };

        StubViewerPortalService portalService = new()
        {
            NextContext = new PortalPageContext(
                Workspace: workspace,
                Viewer: null,
                LinkedIdentities: [],
                AccessStatus: PortalAccessStatus.AllowedReadOnly,
                CanInteract: false,
                AllowAnonymous: true,
                AllowViewerLogin: true,
                AllowViewerActions: true,
                EnabledPages:
                [
                    new("commands", "Commands", "/c/streamer/commands", BuiltInPermissionKeys.UiPublicCommandsView),
                    new("polls", "Polls", "/c/streamer/polls", BuiltInPermissionKeys.UiPublicPollsView),
                ],
                AvailableOAuthPlatforms: [new("twitch", "Twitch")],
                DenialReason: null,
                WorkspaceTimeZone: TimeZoneInfo.Utc),
        };

        _ = ctx.Services.AddSingleton<IViewerPortalService>(portalService);
        ctx.Services.GetRequiredService<Bunit.TestDoubles.BunitNavigationManager>().NavigateTo("http://localhost/c/streamer/polls");

        IRenderedComponent<PublicPortalLayout> cut = ctx.Render<PublicPortalLayout>(parameters =>
            parameters.Add(static p => p.Body, static builder => builder.AddMarkupContent(0, "<p>Portal body</p>")));

        string markup = cut.Markup;
        _ = markup.Should().NotContain("sa-sidebar-region");
        _ = markup.Should().NotContain("style=");
        _ = cut.Find("[data-portal-brand='true']").TextContent.Should().Contain("Streamer Portal");
        _ = cut.Find("[data-portal-slug='true']").TextContent.Should().Contain("/streamer");
        _ = cut.FindAll("[data-portal-nav-item]").Should().HaveCount(2);
        _ = cut.Find("[data-portal-theme-switcher='true']").GetAttribute("action").Should().Be("/theme/set");
        _ = cut.Find("[data-portal-culture-switcher='true']").GetAttribute("action").Should().Be("/culture/set");
        _ = cut.Find("[data-portal-signin-platform='twitch']").GetAttribute("href")
            .Should().Contain("/c/streamer/auth/twitch/login?flow=login");
    }

    /// <summary>
    /// Verifies that <see cref="PublicPortalLayout"/> renders a top-level footer landmark with source and About links
    /// and no inline styles.
    /// </summary>
    [Fact]
    [Trait("Member", "PublicPortalLayout")]
    public void PublicPortalLayout_RendersTopLevelFooterWithSourceAndAboutLinksWithoutInlineStyles()
    {
        using BunitContext ctx = new();
        Workspace workspace = new()
        {
            Id = Guid.NewGuid(),
            OwnerUserId = Guid.NewGuid(),
            Name = "Streamer Portal",
            Slug = "streamer",
            PrimaryPlatformId = "twitch",
            AllowAnonymousPublicPages = true,
            AllowViewerLogin = true,
        };

        StubViewerPortalService portalService = new()
        {
            NextContext = new PortalPageContext(
                Workspace: workspace,
                Viewer: null,
                LinkedIdentities: [],
                AccessStatus: PortalAccessStatus.AllowedReadOnly,
                CanInteract: false,
                AllowAnonymous: true,
                AllowViewerLogin: true,
                AllowViewerActions: true,
                EnabledPages: [],
                AvailableOAuthPlatforms: [],
                DenialReason: null,
                WorkspaceTimeZone: TimeZoneInfo.Utc),
        };

        _ = ctx.Services.AddSingleton<IViewerPortalService>(portalService);
        ctx.Services.GetRequiredService<Bunit.TestDoubles.BunitNavigationManager>().NavigateTo("http://localhost/c/streamer/commands");

        IRenderedComponent<PublicPortalLayout> cut = ctx.Render<PublicPortalLayout>(parameters =>
            parameters.Add(static p => p.Body, static builder => builder.AddMarkupContent(0, "<p>Portal body</p>")));

        IElement footer = cut.Find("footer");
        _ = footer.GetAttribute("aria-label").Should().Be("Site footer");

        List<string> ancestorTags = [];
        for (IElement? current = footer.ParentElement; current is not null; current = current.ParentElement)
        {
            ancestorTags.Add(current.TagName);
        }

        _ = ancestorTags.Should().NotIntersectWith(["MAIN", "ARTICLE", "SECTION", "ASIDE", "NAV"]);

        IElement aboutLink = (IElement)footer.QuerySelector("[data-footer-about-link='true']").Should().NotBeNull().And.Subject;
        _ = aboutLink.GetAttribute("href").Should().Be("/about");
        _ = aboutLink.TextContent.Trim().Should().Be("About");

        IElement sourceLink = (IElement)footer.QuerySelector("[data-source-link='true']").Should().NotBeNull().And.Subject;
        _ = sourceLink.GetAttribute("href").Should().Be("https://github.com/StreamActions/StreamActions");
        _ = sourceLink.GetAttribute("target").Should().Be("_blank");
        _ = sourceLink.GetAttribute("rel").Should().Be("noopener noreferrer");
        _ = sourceLink.TextContent.Trim().Should().Be("Source Code");

        _ = footer.QuerySelector("[data-footer-license='true']")?.TextContent.Trim().Should().Be("AGPL-3.0-or-later");
        _ = cut.Markup.Should().NotContain("style=");
    }

    [Fact]
    [Trait("Member", "PublicPortalLayout")]
    public void PublicPortalLayout_WhenViewerSignedIn_RendersProfileLinkAndSignOutForm()
    {
        using BunitContext ctx = new();
        Workspace workspace = new()
        {
            Id = Guid.NewGuid(),
            OwnerUserId = Guid.NewGuid(),
            Name = "Streamer Portal",
            Slug = "streamer",
            PrimaryPlatformId = "twitch",
            AllowAnonymousPublicPages = true,
            AllowViewerLogin = true,
        };

        ViewerSessionCookiePayload viewer = new(
            workspace.Id,
            Guid.NewGuid(),
            "twitch",
            "tw-1",
            "alice",
            "AliceViewer",
            PlatformUserDesignations.Everyone,
            DateTimeOffset.UtcNow,
            DateTimeOffset.UtcNow.AddDays(1));

        StubViewerPortalService portalService = new()
        {
            NextContext = new PortalPageContext(
                Workspace: workspace,
                Viewer: viewer,
                LinkedIdentities: [],
                AccessStatus: PortalAccessStatus.AllowedInteractive,
                CanInteract: true,
                AllowAnonymous: true,
                AllowViewerLogin: true,
                AllowViewerActions: true,
                EnabledPages: [new("profile", "Profile", "/c/streamer/profile", BuiltInPermissionKeys.UiPublicProfileView)],
                AvailableOAuthPlatforms: [new("twitch", "Twitch")],
                DenialReason: null,
                WorkspaceTimeZone: TimeZoneInfo.Utc),
        };

        _ = ctx.Services.AddSingleton<IViewerPortalService>(portalService);
        ctx.Services.GetRequiredService<Bunit.TestDoubles.BunitNavigationManager>().NavigateTo("http://localhost/c/streamer/profile");

        IRenderedComponent<PublicPortalLayout> cut = ctx.Render<PublicPortalLayout>(parameters =>
            parameters.Add(static p => p.Body, static builder => builder.AddMarkupContent(0, "<p>Profile</p>")));

        _ = cut.Find("[data-portal-profile-link='true']").TextContent.Trim().Should().Be("AliceViewer");
        _ = cut.Find("[data-portal-profile-link='true']").GetAttribute("href").Should().Be("/c/streamer/profile");
        _ = cut.Find("[data-portal-logout-form='true']").GetAttribute("action").Should().Be("/c/streamer/auth/logout");
        _ = cut.FindAll("[data-portal-signin-platform]").Should().BeEmpty();
    }

    [Fact]
    [Trait("Member", "PublicPortalLayout")]
    public void PortalCss_IncludesLogicalPropertiesDvhSafeAreaAndCoarseTouchTargets()
    {
        string repoRoot = FindRepoRoot();
        string layoutCss = File.ReadAllText(Path.Combine(repoRoot, "StreamActions.Web", "wwwroot", "css", "layout.css"));
        string componentsCss = File.ReadAllText(Path.Combine(repoRoot, "StreamActions.Web", "wwwroot", "css", "components.css"));

        _ = layoutCss.Should().Contain(".sa-portal-shell")
            .And.Contain("100dvh")
            .And.Contain("env(safe-area-inset-")
            .And.Contain("padding-inline:")
            .And.Contain("margin-inline:")
            .And.Contain("border-block-end:");

        _ = componentsCss.Should().Contain(".sa-portal-nav")
            .And.Contain(".sa-portal-nav-link")
            .And.Contain("flex-wrap: wrap")
            .And.Contain("var(--sa-touch-min)");
    }

    #endregion

    private static string ExtractCookieValueFromSetCookie(string setCookieHeader, string cookieName)
    {
        Match match = Regex.Match(setCookieHeader, $@"{Regex.Escape(cookieName)}=([^;]+)");
        _ = match.Success.Should().BeTrue();
        return match.Groups[1].Value;
    }

    private static string ExtractCookiePair(HttpResponseMessage response, string cookieName)
    {
        string raw = response.Headers.GetValues("Set-Cookie")
            .First(c => c.StartsWith($"{cookieName}=", StringComparison.OrdinalIgnoreCase));
        return raw.Split(';', 2)[0];
    }

    private static string FindRepoRoot()
    {
        DirectoryInfo? dir = new(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "StreamActions.sln")))
            {
                return dir.FullName;
            }

            dir = dir.Parent;
        }

        throw new DirectoryNotFoundException("Could not locate StreamActions.sln.");
    }

    private sealed class InMemoryWorkspaceStore(IEnumerable<Workspace> initialWorkspaces) : IWorkspaceStore
    {
        private readonly List<Workspace> _workspaces = [.. initialWorkspaces];

        public ValueTask<Workspace?> GetByIdAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._workspaces.FirstOrDefault(w => w.Id == workspaceId));

        public ValueTask<IReadOnlyList<Workspace>> GetByOwnerAsync(Guid ownerUserId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<Workspace>>([.. this._workspaces.Where(w => w.OwnerUserId == ownerUserId)]);

        public ValueTask<IReadOnlyList<Workspace>> GetAllAsync(CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<Workspace>>([.. this._workspaces]);

        public ValueTask<Workspace> CreateWorkspaceAsync(Workspace workspace, WorkspacePlatform? primaryPlatform = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public ValueTask<Workspace> UpdateWorkspaceAsync(Workspace workspace, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public ValueTask<bool> DeleteWorkspaceAsync(Guid workspaceId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public ValueTask<IReadOnlyList<WorkspacePlatform>> GetPlatformsAsync(Guid workspaceId, CancellationToken cancellationToken = default) => ValueTask.FromResult<IReadOnlyList<WorkspacePlatform>>([]);
        public ValueTask<WorkspacePlatform?> GetPlatformAsync(Guid workspaceId, string platformId, CancellationToken cancellationToken = default) => ValueTask.FromResult<WorkspacePlatform?>(null);
        public ValueTask<WorkspacePlatform> UpsertPlatformAsync(WorkspacePlatform platform, string? plaintextCustomClientSecret = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public ValueTask<WorkspacePlatform> SetCustomOAuthAppAsync(Guid workspaceId, string platformId, string? clientId, string? clientSecret, Uri? redirectUri = null, bool clearClientSecret = false, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public ValueTask<PlatformOAuthAppCredentials?> GetCustomOAuthAppAsync(Guid workspaceId, string platformId, CancellationToken cancellationToken = default) => ValueTask.FromResult<PlatformOAuthAppCredentials?>(null);
        public ValueTask<bool> RemovePlatformAsync(Guid workspaceId, string platformId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }

    private sealed class StubPermissionService : IPermissionService
    {
        private readonly HashSet<string> _allowed = new(StringComparer.OrdinalIgnoreCase);

        public void AllowKey(string key) => _ = this._allowed.Add(key);
        public void DenyKey(string key) => _ = this._allowed.Remove(key);

        public ValueTask<PermissionEvaluationResult> EvaluateAsync(Guid workspaceId, PlatformUserIdentity actor, string permissionKey, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._allowed.Contains(permissionKey)
                ? new PermissionEvaluationResult(true, PermissionState.Allow, "Allowed")
                : new PermissionEvaluationResult(false, PermissionState.Deny, "Denied"));

        public async ValueTask<bool> IsAllowedAsync(Guid workspaceId, PlatformUserIdentity actor, string permissionKey, CancellationToken cancellationToken = default) =>
            (await this.EvaluateAsync(workspaceId, actor, permissionKey, cancellationToken).ConfigureAwait(false)).IsAllowed;

        public ValueTask<WorkspaceResourceQuotas> GetEffectiveResourceQuotasAsync(Guid workspaceId, CancellationToken cancellationToken = default) => ValueTask.FromResult(new WorkspaceResourceQuotas());
        public ValueTask InvalidateWorkspaceAsync(Guid workspaceId, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
        public ValueTask InvalidateGlobalAsync(CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
        public ValueTask<PermissionAuditBreakdown> ExplainWorkspacePermissionAsync(Guid workspaceId, string permissionKey, bool viewerIsRootOrGlobalAdmin = true, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public ValueTask<IReadOnlyList<PermissionAuditBreakdown>> ExplainWorkspacePermissionsAsync(Guid workspaceId, bool viewerIsRootOrGlobalAdmin = true, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public ValueTask<PermissionAuditBreakdown> ExplainUserPermissionAsync(Guid workspaceId, PlatformUserIdentity actor, string permissionKey, bool viewerIsRootOrGlobalAdmin = false, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public ValueTask<IReadOnlyList<PermissionAuditBreakdown>> ExplainUserPermissionsAsync(Guid workspaceId, PlatformUserIdentity actor, bool viewerIsRootOrGlobalAdmin = false, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }

    private sealed class StubOAuthConfigResolver : IOAuthClientConfigResolver
    {
        private readonly Dictionary<string, string> _clients = new(StringComparer.OrdinalIgnoreCase);

        public void SetPlatform(string platformId, string clientId) => this._clients[platformId] = clientId;

        public ValueTask<ResolvedOAuthClientConfig?> ResolveAsync(string platformId, Guid? workspaceId = null, PlatformUserIdentity? actor = null, string? flow = null, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._clients.TryGetValue(platformId, out string? clientId)
                ? new ResolvedOAuthClientConfig(platformId, clientId, "secret", null, false, workspaceId)
                : null);
    }

    private sealed class StubOAuthProvider(string platformId) : IPlatformOAuthProvider
    {
        public string PlatformId { get; } = platformId;
        public IReadOnlyList<string> DefaultLoginScopes { get; } = ["openid"];
        public IReadOnlyList<string> DefaultBroadcasterScopes { get; } = ["channel:manage:polls"];
        public IReadOnlyList<string> DefaultBotScopes { get; } = ["chat:edit"];
        public string? LastCodeVerifier { get; private set; }
        public PlatformOAuthTokenResult? NextTokenResult { get; set; }

        public Uri BuildAuthorizationUri(string clientId, Uri redirectUri, IReadOnlyCollection<string>? scopes, string state, bool forceVerify = false, string? nonce = null, string? codeChallenge = null, string? codeChallengeMethod = null)
        {
            string scopeParam = scopes is null ? string.Empty : string.Join(' ', scopes);
            return new Uri($"https://auth.example/{this.PlatformId}/authorize?client_id={Uri.EscapeDataString(clientId)}&redirect_uri={Uri.EscapeDataString(redirectUri.ToString())}&state={Uri.EscapeDataString(state)}&nonce={Uri.EscapeDataString(nonce ?? string.Empty)}&code_challenge={Uri.EscapeDataString(codeChallenge ?? string.Empty)}&code_challenge_method={Uri.EscapeDataString(codeChallengeMethod ?? string.Empty)}&scope={Uri.EscapeDataString(scopeParam)}");
        }

        public ValueTask<PlatformOAuthTokenResult> ExchangeCodeAsync(string clientId, string? clientSecret, string code, Uri redirectUri, string? expectedNonce = null, string? codeVerifier = null, CancellationToken cancellationToken = default)
        {
            this.LastCodeVerifier = codeVerifier;
            return ValueTask.FromResult(this.NextTokenResult!);
        }

        public ValueTask<PlatformOAuthTokenResult> RefreshTokenAsync(string clientId, string? clientSecret, string refreshToken, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public ValueTask<PlatformTokenValidationResult> ValidateTokenAsync(string accessToken, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public ValueTask RevokeTokenAsync(string clientId, string token, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }

    private sealed class StubViewerIdentityService : IViewerIdentityService
    {
        private readonly ConcurrentDictionary<(Guid, Guid), IReadOnlyList<WorkspaceViewerIdentity>> _identities = new();

        public List<(Guid WorkspaceId, Guid TargetProfileId, string PlatformId, string PlatformUserId)> ConnectedCalls { get; } = [];

        public void SetIdentities(Guid workspaceId, Guid profileId, IReadOnlyList<WorkspaceViewerIdentity> items) =>
            this._identities[(workspaceId, profileId)] = items;

        public ValueTask<ViewerIdentityLinkResult> ConnectIdentityAsync(Guid workspaceId, Guid targetProfileId, string platformId, string platformUserId, string? login = null, string? displayName = null, Guid? actorUserId = null, string? actorDisplayName = null, AuditSource auditSource = AuditSource.WebUI, CancellationToken cancellationToken = default)
        {
            this.ConnectedCalls.Add((workspaceId, targetProfileId, platformId, platformUserId));
            return ValueTask.FromResult(new ViewerIdentityLinkResult(true, CanonicalProfileId: targetProfileId));
        }

        public ValueTask<ViewerIdentityUnlinkResult> DisconnectIdentityAsync(Guid workspaceId, Guid viewerProfileId, string platformId, string platformUserId, Guid? actorUserId = null, string? actorDisplayName = null, AuditSource auditSource = AuditSource.WebUI, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public ValueTask<IReadOnlyList<WorkspaceViewerIdentity>> GetIdentitiesAsync(Guid workspaceId, Guid viewerProfileId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._identities.TryGetValue((workspaceId, viewerProfileId), out IReadOnlyList<WorkspaceViewerIdentity>? items) ? items : []);
        public ValueTask<Guid?> ResolveProfileIdAsync(Guid workspaceId, string platformId, string platformUserId, CancellationToken cancellationToken = default) => ValueTask.FromResult<Guid?>(null);
    }

    private sealed class StubViewerProfileStore : IViewerProfileStore
    {
        public ValueTask<ViewerLoyaltyProfile> GetOrCreateProfileAsync(Guid workspaceId, string platformId, string platformUserId, string login, string displayName, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(new ViewerLoyaltyProfile(Guid.NewGuid(), workspaceId, platformId, platformUserId, login, displayName, 0, 0, 0, DateTimeOffset.UtcNow));

        public ValueTask<ViewerLoyaltyProfile?> GetProfileAsync(Guid workspaceId, string platformId, string platformUserId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public ValueTask<ViewerLoyaltyProfile?> GetProfileByLoginAsync(Guid workspaceId, string platformId, string login, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public ValueTask<IReadOnlyList<ViewerLoyaltyProfile>> GetTopByPointsAsync(Guid workspaceId, int count = 10, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public ValueTask<ViewerLoyaltyProfile> AdjustPointsAsync(Guid workspaceId, string platformId, string platformUserId, long delta, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public ValueTask<bool> TrySpendPointsAsync(Guid workspaceId, string platformId, string platformUserId, long cost, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public ValueTask AddWatchTimeAndXpAsync(Guid workspaceId, string platformId, string platformUserId, long watchTimeSecondsDelta, long chatXpDelta, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public ValueTask FlushIdentityUpdatesAsync(IReadOnlyList<ViewerIdentityFlushItem> items, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public ValueTask FlushTelemetryDeltasAsync(IReadOnlyList<ViewerTelemetryFlushItem> items, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public ValueTask<FollowRecordResult> RecordFollowAsync(Guid workspaceId, string platformId, string platformUserId, string? login, string? displayName, DateTimeOffset followedAtUtc, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public ValueTask<bool> HasEverFollowedAsync(Guid workspaceId, string platformId, string platformUserId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public ValueTask<ViewerLoyaltyProfile> SetPointsAsync(Guid workspaceId, string platformId, string platformUserId, long points, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public ValueTask<PointTransferResult> TryTransferPointsAsync(Guid workspaceId, string platformId, string fromPlatformUserId, string toPlatformUserId, long amount, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public ValueTask<PointTransferResult> TryTransferPointsAsync(Guid workspaceId, string fromPlatformId, string fromPlatformUserId, string toPlatformId, string toPlatformUserId, long amount, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public ValueTask<Guid?> ResolveProfileIdAsync(Guid workspaceId, string platformId, string platformUserId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public ValueTask<IReadOnlyList<WorkspaceViewerIdentity>> GetIdentitiesAsync(Guid workspaceId, Guid viewerProfileId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public ValueTask<WorkspaceViewerProfile?> GetCanonicalProfileAsync(Guid workspaceId, Guid viewerProfileId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public ValueTask<ViewerIdentityLinkResult> ConnectIdentityAsync(Guid workspaceId, Guid targetProfileId, string platformId, string platformUserId, string? login, string? displayName, DateTimeOffset linkedAtUtc, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public ValueTask<ViewerIdentityUnlinkResult> DisconnectIdentityAsync(Guid workspaceId, Guid viewerProfileId, string platformId, string platformUserId, DateTimeOffset unlinkedAtUtc, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public ValueTask<InactivityDecayResult> ApplyInactivityDecayAsync(Guid workspaceId, DateTimeOffset inactiveBeforeUtc, LoyaltyDecayMode mode, decimal decayValue, long floorPoints, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public ValueTask<ViewerProfileMergeResult> MergeProfilesAsync(Guid workspaceId, string sourcePlatformId, string sourcePlatformUserId, string targetPlatformId, string targetPlatformUserId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public ValueTask<ViewerDataErasureResult> DeleteViewerDataAsync(Guid workspaceId, string platformId, string platformUserId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }

    private sealed class StubViewerPortalService : IViewerPortalService
    {
        public PortalPageContext? NextContext { get; set; }

        public ValueTask<PortalPageContext> EvaluatePageAccessAsync(string workspaceSlug, string pageViewPermissionKey, string? interactivePermissionKey = null, ViewerSessionCookiePayload? viewerOverride = null, CancellationToken ct = default) =>
            ValueTask.FromResult(this.NextContext!);

        public SimulcastPlatformEligibility EvaluateSimulcastEligibility(string? eligibilityRulesJson, IReadOnlyList<WorkspaceViewerIdentity> linkedIdentities, string workspaceSlug) =>
            new(true, false, [], null, null);

        public ViewerSessionCookiePayload? GetCurrentViewer(HttpContext? httpContext, Guid workspaceId) => null;
    }
}
