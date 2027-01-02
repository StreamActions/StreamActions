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

using Bunit;
using FluentAssertions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Caching.Hybrid;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using StreamActions.Core.Auth;
using StreamActions.Core.Commands;
using StreamActions.Core.Configuration;
using StreamActions.Core.Entities.Auth;
using StreamActions.Core.Entities.Configuration;
using StreamActions.Core.Entities.Features;
using StreamActions.Core.Entities.Permissions;
using StreamActions.Core.Entities.Workspaces;
using StreamActions.Core.Events;
using StreamActions.Core.Overlays;
using StreamActions.Core.Permissions;
using StreamActions.Core.Plugins;
using StreamActions.Core.Workspaces;
using StreamActions.Daemon;
using StreamActions.Web.Components;
using StreamActions.Web.Components.Layout;
using StreamActions.Web.Localization;
using StreamActions.Web.Search;
using StreamActions.Web.Security;
using System.Globalization;
using System.Net;
using System.Security.Claims;
using System.Text.RegularExpressions;
using Xunit;
using CoreLocalizationOptions = StreamActions.Core.Configuration.LocalizationOptions;
using XunitTestContext = Xunit.TestContext;

namespace StreamActions.Web.Tests;

/// <summary>
/// Integration and bUnit tests covering the responsive shell, CSS design system, i18n/RTL middleware,
/// theme/culture preference endpoints, security headers, live circuit revocation, Panic Bar,
/// Live Queue Drawer, Global Search, and Daemon localization configuration.
/// </summary>
public sealed partial class ResponsiveShellAndLocalizationTests
{
    #region StaticAssetsAndSecurityHeaders

    [Fact]
    [Trait("Member", "MapStreamActionsWeb")]
    public async Task WebAssetsAndSecurityHeaders_ServesDesignSystemCssAndJsAndSetsPanelHeadersSkippingOverlay()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        using TempShellDirs dirs = new();
        using ShellWebApplicationFactory factory = new(dirs);
        using HttpClient client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
            HandleCookies = false,
        });

        HttpResponseMessage tokensResp = await client.GetAsync(new Uri("/css/tokens.css", UriKind.Relative), ct);
        _ = tokensResp.StatusCode.Should().Be(HttpStatusCode.OK);
        string tokensCss = await tokensResp.Content.ReadAsStringAsync(ct);
        _ = tokensCss.Should().Contain("color-scheme: light dark;")
            .And.Contain("[data-theme=\"dark\"]")
            .And.Contain("[data-theme=\"light\"]")
            .And.Contain("--sa-bg-canvas:");

        HttpResponseMessage layoutResp = await client.GetAsync(new Uri("/css/layout.css", UriKind.Relative), ct);
        _ = layoutResp.StatusCode.Should().Be(HttpStatusCode.OK);
        string layoutCss = await layoutResp.Content.ReadAsStringAsync(ct);
        _ = layoutCss.Should().Contain("100dvh")
            .And.Contain("env(safe-area-inset-")
            .And.Contain("margin-inline:")
            .And.Contain("padding-inline:")
            .And.Contain("@container");

        HttpResponseMessage componentsResp = await client.GetAsync(new Uri("/css/components.css", UriKind.Relative), ct);
        _ = componentsResp.StatusCode.Should().Be(HttpStatusCode.OK);
        string componentsCss = await componentsResp.Content.ReadAsStringAsync(ct);
        _ = componentsCss.Should().Contain("@media (pointer: coarse)")
            .And.Contain(":focus-visible")
            .And.Contain(".sa-datatable-scroll-infinite")
            .And.Contain(".sa-col-hide-sm")
            .And.Contain(".sa-col-hide-md")
            .And.Contain(".sa-datatable-mobile-cards");

        HttpResponseMessage shellJsResp = await client.GetAsync(new Uri("/js/shell.js", UriKind.Relative), ct);
        _ = shellJsResp.StatusCode.Should().Be(HttpStatusCode.OK);

        const string expectedPanelCsp =
            "default-src 'self'; object-src 'none'; frame-ancestors 'none'; img-src 'self' data:; style-src 'self' 'unsafe-inline'; script-src 'self'";
        const string expectedYtPlayerCsp =
            expectedPanelCsp + "; frame-src https://www.youtube-nocookie.com";

        HttpResponseMessage homeResp = await client.GetAsync(new Uri("/login", UriKind.Relative), ct);
        _ = homeResp.StatusCode.Should().Be(HttpStatusCode.OK);
        _ = homeResp.Headers.TryGetValues("Content-Security-Policy", out IEnumerable<string>? cspValues).Should().BeTrue();
        _ = cspValues.Should().ContainSingle().Which.Should().Be(expectedPanelCsp);
        _ = homeResp.Headers.TryGetValues("X-Frame-Options", out IEnumerable<string>? xfoValues).Should().BeTrue();
        _ = xfoValues.Should().Contain("DENY");
        _ = homeResp.Headers.TryGetValues("X-Content-Type-Options", out IEnumerable<string>? nosniffValues).Should().BeTrue();
        _ = nosniffValues.Should().Contain("nosniff");
        _ = homeResp.Headers.TryGetValues("Referrer-Policy", out IEnumerable<string>? referrerValues).Should().BeTrue();
        _ = referrerValues.Should().Contain("strict-origin-when-cross-origin");

        HttpResponseMessage ytPlayerResp = await client.GetAsync(new Uri("/ytplayer", UriKind.Relative), ct);
        _ = ytPlayerResp.Headers.TryGetValues("Content-Security-Policy", out IEnumerable<string>? ytPlayerCsp).Should().BeTrue();
        _ = ytPlayerCsp.Should().ContainSingle().Which.Should().Be(expectedYtPlayerCsp);
        _ = ytPlayerResp.Headers.TryGetValues("X-Frame-Options", out IEnumerable<string>? ytPlayerXfo).Should().BeTrue();
        _ = ytPlayerXfo.Should().Contain("DENY");
        _ = ytPlayerResp.Headers.TryGetValues("X-Content-Type-Options", out IEnumerable<string>? ytPlayerNosniff).Should().BeTrue();
        _ = ytPlayerNosniff.Should().Contain("nosniff");
        _ = ytPlayerResp.Headers.TryGetValues("Referrer-Policy", out IEnumerable<string>? ytPlayerReferrer).Should().BeTrue();
        _ = ytPlayerReferrer.Should().Contain("strict-origin-when-cross-origin");

        HttpResponseMessage ytPlayerPrefixResp = await client.GetAsync(new Uri("/ytplayer-other", UriKind.Relative), ct);
        _ = ytPlayerPrefixResp.Headers.TryGetValues("Content-Security-Policy", out IEnumerable<string>? ytPlayerPrefixCsp).Should().BeTrue();
        _ = ytPlayerPrefixCsp.Should().ContainSingle().Which.Should().Be(expectedPanelCsp);
        _ = ytPlayerPrefixResp.Headers.TryGetValues("X-Frame-Options", out IEnumerable<string>? ytPlayerPrefixXfo).Should().BeTrue();
        _ = ytPlayerPrefixXfo.Should().Contain("DENY");

        HttpResponseMessage overlayResp = await client.GetAsync(new Uri("/overlay/test-widget", UriKind.Relative), ct);
        _ = overlayResp.StatusCode.Should().Be(HttpStatusCode.OK);
        _ = overlayResp.Headers.Contains("X-Frame-Options").Should().BeFalse();
        _ = overlayResp.Headers.TryGetValues("Content-Security-Policy", out IEnumerable<string>? overlayCsp).Should().BeTrue();
        _ = overlayCsp.Should().ContainSingle().Which.Should().NotContain("frame-ancestors 'none'").And.NotContain("frame-src");
    }

    /// <summary>
    /// Verifies that <see cref="SecurityHeadersMiddleware"/> emits route-scoped Content-Security-Policy headers
    /// across panel routes, case-insensitive and sub-path <c>/ytplayer</c> routes, non-matching <c>/ytplayer-other</c>,
    /// and <c>/overlay/</c> routes without overwriting pre-existing overlay CSP values.
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous test.</returns>
    [Fact]
    [Trait("Member", "SecurityHeadersMiddleware")]
    public async Task SecurityHeadersMiddleware_AppliesRouteScopedCspAndHardeningHeaders()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        const string expectedPanelCsp =
            "default-src 'self'; object-src 'none'; frame-ancestors 'none'; img-src 'self' data:; style-src 'self' 'unsafe-inline'; script-src 'self'";
        const string expectedYtPlayerCsp =
            expectedPanelCsp + "; frame-src https://www.youtube-nocookie.com";
        const string expectedOverlayCsp =
            "default-src 'self'; object-src 'none'; img-src 'self' data:; style-src 'self' 'unsafe-inline'; script-src 'self'";
        const string customOverlayCsp =
            "default-src 'self'; frame-src https://clips.twitch.tv";

        WebApplicationBuilder builder = WebApplication.CreateBuilder();
        _ = builder.WebHost.UseUrls("http://127.0.0.1:0");
        await using WebApplication app = builder.Build();
        _ = app.UseMiddleware<SecurityHeadersMiddleware>();
        _ = app.MapGet("/overlay/custom", static (HttpContext context) =>
        {
            context.Response.Headers.ContentSecurityPolicy = customOverlayCsp;
            return Results.Ok("custom");
        });
        _ = app.MapFallback(static () => Results.Ok("ok"));

        await app.StartAsync(ct);
        try
        {
            Uri baseUri = new(app.Services.GetRequiredService<IServer>().Features
                .Get<IServerAddressesFeature>()!
                .Addresses
                .First());
            using HttpClient client = new() { BaseAddress = baseUri };

            string[] ytPlayerPaths = ["/ytplayer", "/YTPLAYER", "/ytplayer/", "/ytplayer/embed"];
            foreach (string path in ytPlayerPaths)
            {
                HttpResponseMessage response = await client.GetAsync(new Uri(path, UriKind.Relative), ct);
                _ = response.StatusCode.Should().Be(HttpStatusCode.OK);
                _ = response.Headers.GetValues("Content-Security-Policy").Should().ContainSingle().Which.Should().Be(expectedYtPlayerCsp);
                _ = response.Headers.GetValues("X-Frame-Options").Should().ContainSingle().Which.Should().Be("DENY");
                _ = response.Headers.GetValues("X-Content-Type-Options").Should().ContainSingle().Which.Should().Be("nosniff");
                _ = response.Headers.GetValues("Referrer-Policy").Should().ContainSingle().Which.Should().Be("strict-origin-when-cross-origin");
            }

            string[] panelPaths = ["/login", "/ytplayer-other"];
            foreach (string path in panelPaths)
            {
                HttpResponseMessage response = await client.GetAsync(new Uri(path, UriKind.Relative), ct);
                _ = response.StatusCode.Should().Be(HttpStatusCode.OK);
                _ = response.Headers.GetValues("Content-Security-Policy").Should().ContainSingle().Which.Should().Be(expectedPanelCsp);
                _ = response.Headers.GetValues("X-Frame-Options").Should().ContainSingle().Which.Should().Be("DENY");
                _ = response.Headers.GetValues("X-Content-Type-Options").Should().ContainSingle().Which.Should().Be("nosniff");
                _ = response.Headers.GetValues("Referrer-Policy").Should().ContainSingle().Which.Should().Be("strict-origin-when-cross-origin");
            }

            HttpResponseMessage overlayResponse = await client.GetAsync(new Uri("/overlay/test-widget", UriKind.Relative), ct);
            _ = overlayResponse.StatusCode.Should().Be(HttpStatusCode.OK);
            _ = overlayResponse.Headers.GetValues("Content-Security-Policy").Should().ContainSingle().Which.Should().Be(expectedOverlayCsp);
            _ = overlayResponse.Headers.Contains("X-Frame-Options").Should().BeFalse();
            _ = overlayResponse.Headers.GetValues("X-Content-Type-Options").Should().ContainSingle().Which.Should().Be("nosniff");
            _ = overlayResponse.Headers.GetValues("Referrer-Policy").Should().ContainSingle().Which.Should().Be("strict-origin-when-cross-origin");

            HttpResponseMessage customOverlayResponse = await client.GetAsync(new Uri("/overlay/custom", UriKind.Relative), ct);
            _ = customOverlayResponse.StatusCode.Should().Be(HttpStatusCode.OK);
            _ = customOverlayResponse.Headers.GetValues("Content-Security-Policy").Should().ContainSingle().Which.Should().Be(customOverlayCsp);
            _ = customOverlayResponse.Headers.Contains("X-Frame-Options").Should().BeFalse();
        }
        finally
        {
            await app.StopAsync(ct);
        }
    }

    #endregion

    #region CultureAndThemeEndpointsAndMiddleware

    [Fact]
    [Trait("Member", "UiCultureResolutionMiddleware")]
    public async Task CultureAndThemeMiddlewareAndEndpoints_RespectPrecedenceValidateReturnUrlsAndRenderRtlHtml()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        using TempShellDirs dirs = new();
        using ShellWebApplicationFactory factory = new(dirs);
        using HttpClient client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
            HandleCookies = true,
        });

        // 1. RTL culture via GET /culture/set rejects external returnUrl and sets cookie -> Arabic renders dir="rtl".
        HttpResponseMessage setCultureResp = await client.GetAsync(
            new Uri("/culture/set?culture=ar-SA&returnUrl=https://evil.example/phish", UriKind.Relative),
            ct);
        _ = setCultureResp.StatusCode.Should().Be(HttpStatusCode.Redirect);
        _ = setCultureResp.Headers.Location!.ToString().Should().Be("/");

        HttpResponseMessage rtlPageResp = await client.GetAsync(new Uri("/login", UriKind.Relative), ct);
        _ = rtlPageResp.StatusCode.Should().Be(HttpStatusCode.OK);
        string rtlHtml = await rtlPageResp.Content.ReadAsStringAsync(ct);
        _ = rtlHtml.Should().Contain("lang=\"ar-SA\"").And.Contain("dir=\"rtl\"");

        // 2. Protocol-relative //evil.example returnUrl also falls back to "/".
        HttpResponseMessage protoRelResp = await client.GetAsync(
            new Uri("/culture/set?culture=en-US&returnUrl=//evil.example/hijack", UriKind.Relative),
            ct);
        _ = protoRelResp.StatusCode.Should().Be(HttpStatusCode.Redirect);
        _ = protoRelResp.Headers.Location!.ToString().Should().Be("/");

        // 3. Invalid culture returns 400 BadRequest.
        HttpResponseMessage invalidCultureResp = await client.GetAsync(
            new Uri("/culture/set?culture=invalid$$culture&returnUrl=/login", UriKind.Relative),
            ct);
        _ = invalidCultureResp.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // 4. POST /theme/set with antiforgery persists theme cookie and renders data-theme="dark".
        HttpResponseMessage loginGet = await client.GetAsync(new Uri("/login", UriKind.Relative), ct);
        string loginHtml = await loginGet.Content.ReadAsStringAsync(ct);
        string antiforgery = ExtractAntiforgeryToken(loginHtml);

        using FormUrlEncodedContent themeForm = new(
        [
            new KeyValuePair<string, string>("__RequestVerificationToken", antiforgery),
            new KeyValuePair<string, string>("theme", "dark"),
            new KeyValuePair<string, string>("returnUrl", "//evil.example"),
        ]);
        HttpResponseMessage themePost = await client.PostAsync(new Uri("/theme/set", UriKind.Relative), themeForm, ct);
        _ = themePost.StatusCode.Should().Be(HttpStatusCode.Redirect);
        _ = themePost.Headers.Location!.ToString().Should().Be("/");

        HttpResponseMessage darkHtmlResp = await client.GetAsync(new Uri("/login", UriKind.Relative), ct);
        string darkHtml = await darkHtmlResp.Content.ReadAsStringAsync(ct);
        _ = darkHtml.Should().Contain("data-theme=\"dark\"");
    }

    [Fact]
    [Trait("Member", "UiCultureResolutionMiddleware")]
    public async Task UiCultureResolutionMiddleware_FollowsExactAdminAndPublicPortalPrecedence()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        Guid userId = Guid.NewGuid();
        PanelUser user = new()
        {
            Id = userId,
            DisplayName = "LocaleUser",
            PreferredCulture = "fr-FR",
        };
        Workspace ws = new()
        {
            Id = Guid.NewGuid(),
            OwnerUserId = userId,
            Name = "PortalChannel",
            Slug = "portal-chan",
            PrimaryPlatformId = "twitch",
            BotCulture = "es-ES",
        };

        StubPanelUserStore userStore = new([user]);
        StubWorkspaceStore workspaceStore = new([ws]);
        StubInstanceSettingsService settingsService = new(new InstanceSettings { DefaultUiCulture = "de-DE" });

        ServiceCollection services = new();
        _ = services.AddSingleton<IPanelUserStore>(userStore);
        _ = services.AddSingleton<IWorkspaceStore>(workspaceStore);
        _ = services.AddSingleton<IInstanceSettingsService>(settingsService);
        await using ServiceProvider sp = services.BuildServiceProvider();

        string? observedCulture = null;
        UiCultureResolutionMiddleware middleware = new(ctx =>
        {
            observedCulture = CultureInfo.CurrentUICulture.Name;
            return Task.CompletedTask;
        });

        // Public portal (/c/portal-chan/commands): Accept-Language beats BotCulture; BotCulture beats DefaultUiCulture.
        DefaultHttpContext portalNoAccept = new() { RequestServices = sp };
        portalNoAccept.Request.Path = "/c/portal-chan/commands";
        await middleware.InvokeAsync(portalNoAccept);
        _ = observedCulture.Should().Be("es-ES");

        DefaultHttpContext portalWithAccept = new() { RequestServices = sp };
        portalWithAccept.Request.Path = "/c/portal-chan/commands";
        portalWithAccept.Request.Headers.AcceptLanguage = "ja-JP,en;q=0.8";
        await middleware.InvokeAsync(portalWithAccept);
        _ = observedCulture.Should().Be("ja-JP");

        // Admin route: PanelUser.PreferredCulture beats Accept-Language; cookie beats PreferredCulture.
        DefaultHttpContext adminWithUser = new() { RequestServices = sp };
        adminWithUser.Request.Path = "/permissions";
        adminWithUser.User = AuthClaims.BuildClaimsPrincipal(user);
        adminWithUser.Request.Headers.AcceptLanguage = "ja-JP";
        await middleware.InvokeAsync(adminWithUser);
        _ = observedCulture.Should().Be("fr-FR");

        DefaultHttpContext adminWithCookie = new() { RequestServices = sp };
        adminWithCookie.Request.Path = "/permissions";
        adminWithCookie.User = AuthClaims.BuildClaimsPrincipal(user);
        adminWithCookie.Request.Headers.Cookie = $"{UiCultureResolutionMiddleware.CultureCookieName}=he-IL";
        await middleware.InvokeAsync(adminWithCookie);
        _ = observedCulture.Should().Be("he-IL");
    }

    #endregion

    #region LiveCircuitRevocation

    [Fact]
    [Trait("Member", "PermissionRevocationCircuitHandler")]
    public async Task RevalidatingProviderAndCircuitHandler_RevokesAuthenticationStateAndRefreshesWorkspaceOnEvents()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        Guid userId = Guid.NewGuid();
        Guid sessionId = Guid.NewGuid();
        Guid workspaceId = Guid.NewGuid();
        PanelUser user = new() { Id = userId, DisplayName = "Moderator" };

        using InMemoryEventBus eventBus = new(NullLogger<InMemoryEventBus>.Instance);
        StubPanelSessionService sessionService = new(sessionId);
        StubPanelUserStore userStore = new([user]);
        TrackingWorkspaceSessionContext workspaceSession = new(workspaceId);

        ServiceCollection services = new();
        _ = services.AddSingleton<IPanelSessionService>(sessionService);
        _ = services.AddSingleton<IPanelUserStore>(userStore);
        await using ServiceProvider sp = services.BuildServiceProvider();

        using RevalidatingPanelAuthenticationStateProvider provider = new(
            NullLoggerFactory.Instance,
            sp.GetRequiredService<IServiceScopeFactory>());

        ClaimsPrincipal principal = AuthClaims.BuildClaimsPrincipal(user, sessionId: sessionId);
        provider.SetAuthenticationState(Task.FromResult(new AuthenticationState(principal)));

        using PermissionRevocationCircuitHandler handler = new(provider, eventBus, workspaceSession);
        await handler.OnCircuitOpenedAsync(null!, ct);

        // 1. PermissionsInvalidatedEvent triggers workspace session refresh (signaled asynchronously on InMemoryEventBus).
        await eventBus.PublishAsync(new PermissionsInvalidatedEvent(workspaceId), ct);
        await workspaceSession.WaitForRefreshAsync(ct);
        _ = workspaceSession.RefreshCount.Should().BeGreaterThanOrEqualTo(1);

        AuthenticationState beforeRevoke = await provider.GetAuthenticationStateAsync();
        _ = beforeRevoke.User.Identity?.IsAuthenticated.Should().BeTrue();

        // 2. Revoking the session and publishing UserSessionsRevokedEvent immediately drops circuit auth state.
        // Ignore stale authenticated notifications from Step 1's PermissionsInvalidatedEvent revalidation.
        TaskCompletionSource authChangedTcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
        void OnAuthChanged(Task<AuthenticationState> authTask) =>
            _ = authTask.ContinueWith(
                completedTask =>
                {
                    if (completedTask.IsCanceled)
                    {
                        _ = authChangedTcs.TrySetCanceled();
                    }
                    else if (completedTask.IsFaulted && completedTask.Exception is not null)
                    {
                        _ = authChangedTcs.TrySetException(completedTask.Exception.InnerExceptions);
                    }
                    else if (completedTask.IsCompletedSuccessfully && completedTask.Result.User.Identity?.IsAuthenticated != true)
                    {
                        _ = authChangedTcs.TrySetResult();
                    }
                },
                CancellationToken.None,
                TaskContinuationOptions.ExecuteSynchronously,
                TaskScheduler.Default);
        provider.AuthenticationStateChanged += OnAuthChanged;
        try
        {
            sessionService.Revoke(sessionId);
            await eventBus.PublishAsync(new UserSessionsRevokedEvent(userId, ExcludedSessionId: null), ct);
            await authChangedTcs.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);
        }
        finally
        {
            provider.AuthenticationStateChanged -= OnAuthChanged;
        }

        AuthenticationState afterRevoke = await provider.GetAuthenticationStateAsync();
        _ = afterRevoke.User.Identity?.IsAuthenticated.Should().BeFalse();
    }

    #endregion

    #region NavMenuPanicBarLiveQueueAndMainLayout

    [Fact]
    [Trait("Member", "NavMenu")]
    public async Task NavMenu_FiltersByPermissionLocalizesIncludesDynamicPlatformModulesAndShowsUpdateBadge()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        Guid workspaceId = Guid.NewGuid();
        PanelUser workspaceMember = new() { Id = Guid.NewGuid(), DisplayName = "ModUser", IsRoot = false, IsGlobalAdmin = false };
        PanelUser rootUser = new() { Id = Guid.NewGuid(), DisplayName = "RootOp", IsRoot = true, IsGlobalAdmin = true };
        Workspace ws = new() { Id = workspaceId, OwnerUserId = rootUser.Id, Name = "MainStream", PrimaryPlatformId = "twitch" };
        WorkspacePlatform twitchPlatform = new() { Id = Guid.NewGuid(), WorkspaceId = workspaceId, PlatformId = "twitch", Role = PlatformRole.Primary };

        ServiceCollection cacheServices = new();
        _ = cacheServices.AddHybridCache();
        using ServiceProvider cacheSp = cacheServices.BuildServiceProvider();
        using InMemoryEventBus eventBus = new(NullLogger<InMemoryEventBus>.Instance);
        PermissionRegistry registry = new();
        InMemoryTestPermissionStore permStore = new(ws);
        Guid modsGroupId = Guid.NewGuid();
        permStore.WorkspaceGroups.Add(new PermissionGroup { Id = modsGroupId, WorkspaceId = workspaceId, Name = "Moderators" });
        await permStore.SetGrantAsync(modsGroupId, BuiltInPermissionKeys.UiPanelAccess, PermissionState.Allow, ct);
        await permStore.SetGrantAsync(modsGroupId, BuiltInPermissionKeys.UiModerationManage, PermissionState.Deny, ct);

        PermissionService permService = new(permStore, registry, cacheSp.GetRequiredService<HybridCache>(), eventBus);

        using BunitContext memberContext = new();
        _ = memberContext.AddAuthorization().SetAuthorized("ModUser").SetPolicies(AuthClaims.PanelAuthenticatedPolicy);
        _ = memberContext.Services.AddSingleton<AuthenticationStateProvider>(new StubAuthStateProvider(AuthClaims.BuildClaimsPrincipal(workspaceMember)));
        _ = memberContext.Services.AddSingleton<IPermissionService>(permService);
        _ = memberContext.Services.AddSingleton<IWorkspaceSessionContext>(new SingleWorkspaceSessionContext(new AccessibleWorkspace(ws, false, [twitchPlatform])));
        _ = memberContext.Services.AddSingleton<IPlatformUiModule>(new SamplePlatformUiModule());
        _ = memberContext.Services.AddSingleton<IPluginRepositoryUpdateScanner>(new StubPluginUpdateScanner(
        [
            new AvailablePluginUpdate("sample.plugin", "1.0.0", "1.1.0"),
        ]));
        _ = memberContext.Services.AddSingleton<IStreamActionsLocalizer>(new StubStreamActionsLocalizer(
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["sample:ui.sample.nav.overview"] = "Localized Sample Overview",
            }));

        IRenderedComponent<NavMenu> memberNav = memberContext.Render<NavMenu>();

        _ = memberNav.Markup.Should().Contain("Localized Sample Overview");
        _ = memberNav.Markup.Should().NotContain("/moderation");
        _ = memberNav.FindAll("[data-nav-plugin-update-badge='true']").Should().BeEmpty();

        using BunitContext rootContext = new();
        _ = rootContext.AddAuthorization().SetAuthorized("RootOp").SetPolicies(AuthClaims.RootOrGlobalAdminPolicy, AuthClaims.PanelAuthenticatedPolicy);
        _ = rootContext.Services.AddSingleton<AuthenticationStateProvider>(new StubAuthStateProvider(AuthClaims.BuildClaimsPrincipal(rootUser)));
        _ = rootContext.Services.AddSingleton<IPermissionService>(permService);
        _ = rootContext.Services.AddSingleton<IWorkspaceSessionContext>(new SingleWorkspaceSessionContext(new AccessibleWorkspace(ws, true, [twitchPlatform])));
        _ = rootContext.Services.AddSingleton<IPlatformUiModule>(new SamplePlatformUiModule());
        _ = rootContext.Services.AddSingleton<IPluginRepositoryUpdateScanner>(new StubPluginUpdateScanner(
        [
            new AvailablePluginUpdate("sample.plugin", "1.0.0", "1.1.0"),
        ]));

        IRenderedComponent<NavMenu> rootNav = rootContext.Render<NavMenu>();
        _ = rootNav.Find("[data-nav-plugin-update-badge='true']").TextContent.Should().Contain("Plugin Update Available (1)");
        _ = rootNav.Find("a[href='/ytplayer']").GetAttribute("target").Should().Be("_top");
        _ = rootNav.Find("a[href='/songs']").GetAttribute("target").Should().BeNull();
    }

    [Fact]
    [Trait("Member", "PanicBar")]
    public async Task PanicBarAndLiveQueueDrawer_SupportPauseReasonsQueueCountsModerationAndManagementActions()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        Guid workspaceId = Guid.NewGuid();
        PanelUser owner = new() { Id = Guid.NewGuid(), DisplayName = "Broadcaster" };
        Workspace ws = new() { Id = workspaceId, OwnerUserId = owner.Id, Name = "LiveChannel", PrimaryPlatformId = "twitch" };

        using InMemoryEventBus eventBus = new(NullLogger<InMemoryEventBus>.Instance);
        InMemoryAnnouncementQueueService queueService = new(eventBus: eventBus);

        // Seed held moderation, pending review, and queued items + active BurstShield hold.
        await queueService.SetHoldReasonAsync(workspaceId, QueuePauseReason.BurstShield, cancellationToken: ct);
        await queueService.SetHoldReasonAsync(workspaceId, QueuePauseReason.NoVisibleRenderer, cancellationToken: ct);
        AnnouncementEnqueueResult heldRes = await queueService.EnqueueAsync(new AnnouncementEnqueueRequest(
            workspaceId, "twitch", "chan1", "cheer", ActorDisplayName: "BadViewer", ViewerMessageText: "bad text", OverlayMessage: "Cheer!", IsModerationHeld: true, ModerationHoldReason: "Blocked term"), ct);
        await queueService.ConfigureWorkspacePolicyAsync(new AnnouncementQueuePolicy(
            workspaceId, PreAirReviewEnabled: true, PreAirReviewDelaySeconds: 60, PreAirReviewCategories: ["resub"]), ct);
        AnnouncementEnqueueResult reviewRes = await queueService.EnqueueAsync(new AnnouncementEnqueueRequest(
            workspaceId, "twitch", "chan1", "resub", ActorDisplayName: "SubViewer", ViewerMessageText: "hi stream", OverlayMessage: "Resub!"), ct);
        AnnouncementEnqueueResult queuedRes1 = await queueService.EnqueueAsync(new AnnouncementEnqueueRequest(
            workspaceId, "twitch", "chan1", "follow", ActorDisplayName: "Follower1", OverlayMessage: "Follow 1!"), ct);
        AnnouncementEnqueueResult queuedRes2 = await queueService.EnqueueAsync(new AnnouncementEnqueueRequest(
            workspaceId, "twitch", "chan1", "follow", ActorDisplayName: "Follower2", OverlayMessage: "Follow 2!"), ct);

        using BunitContext context = new();
        _ = context.JSInterop.Setup<string?>("streamActionsShell.activateFocusTrap", _ => true).SetResult("ft-1");
        _ = context.JSInterop.SetupVoid("streamActionsShell.deactivateFocusTrap", _ => true).SetVoidResult();
        _ = context.AddAuthorization().SetAuthorized("Broadcaster").SetPolicies(AuthClaims.PanelAuthenticatedPolicy);
        _ = context.Services.AddSingleton<AuthenticationStateProvider>(new StubAuthStateProvider(AuthClaims.BuildClaimsPrincipal(owner)));
        _ = context.Services.AddSingleton<IAnnouncementQueueService>(queueService);
        _ = context.Services.AddSingleton<IEventBus>(eventBus);
        _ = context.Services.AddSingleton<IPermissionService>(new AllowAllPermissionService());
        _ = context.Services.AddSingleton<IWorkspaceSessionContext>(new SingleWorkspaceSessionContext(new AccessibleWorkspace(ws, true, [])));

        bool openDrawerInvoked = false;
        IRenderedComponent<PanicBar> panicBar = context.Render<PanicBar>(parameters => parameters
            .Add(p => p.OnOpenQueueDrawer, () => openDrawerInvoked = true));

        _ = panicBar.Find("[data-panic-paused-summary='true']").TextContent.Should().Contain("Paused · 2 queued");
        _ = panicBar.Find("[data-panic-reason='OverlayHidden']").TextContent.Should().Be("Overlay Hidden");
        _ = panicBar.Find("[data-panic-reason='BurstShield']").TextContent.Should().Be("Burst Shield");
        _ = panicBar.Find("[data-panic-pending-review='1']").Should().NotBeNull();
        _ = panicBar.Find("[data-panic-held-moderation='1']").Should().NotBeNull();

        await panicBar.ClickElementAsync("[data-panic-toggle-pause='true']");
        _ = panicBar.Find("[data-panic-reason='Manual']").TextContent.Should().Be("Manual");

        await panicBar.ClickElementAsync("[data-panic-toggle-tts='true']");
        _ = (await queueService.IsTtsMutedAsync(workspaceId, ct)).Should().BeTrue();

        await panicBar.ClickElementAsync("[data-open-queue-drawer='true']");
        _ = openDrawerInvoked.Should().BeTrue();

        // Render LiveQueueDrawer and exercise Moderate & Manage controls.
        IRenderedComponent<LiveQueueDrawer> drawer = context.Render<LiveQueueDrawer>(parameters => parameters
            .Add(p => p.IsOpen, true));

        _ = drawer.Find("[data-queue-section='held-moderation']").Should().NotBeNull();
        _ = drawer.Find("[data-queue-section='pending-review']").Should().NotBeNull();
        _ = drawer.Find("[data-queue-section='queued']").Should().NotBeNull();

        await drawer.ClickElementAsync($"[data-queue-approve-clean='{heldRes.ItemId}']");
        await drawer.ClickElementAsync($"[data-queue-move-down='{queuedRes1.ItemId}']");
        await drawer.ClickElementAsync($"[data-queue-play-next='{queuedRes2.ItemId}']");
        await drawer.ClickElementAsync("[data-queue-clear-all='true']");

        IReadOnlyList<AnnouncementQueueItem> remainingQueued = await queueService.GetItemsAsync(workspaceId, AnnouncementItemStatus.Queued, ct);
        _ = remainingQueued.Should().BeEmpty();
        _ = (await queueService.GetItemsAsync(workspaceId, AnnouncementItemStatus.PendingReview, ct)).Should().ContainSingle(i => i.ItemId == reviewRes.ItemId);
    }

    [Fact]
    [Trait("Member", "MainLayout")]
    public async Task MainLayout_DisplaysLiveBroadcastAndPersistentlyDismissibleUnsignedPluginBanner()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        PanelUser rootUser = new() { Id = Guid.NewGuid(), DisplayName = "RootUser", IsRoot = true, IsGlobalAdmin = true };
        InstanceSettings settings = new()
        {
            InstanceName = "StreamActions",
            BroadcastMessage = "Scheduled maintenance at 02:00 UTC",
            BroadcastSeverity = InstanceBroadcastSeverity.Warning,
        };
        StubInstanceSettingsService settingsService = new(settings);

        using InMemoryEventBus eventBus = new(NullLogger<InMemoryEventBus>.Instance);
        using ServiceProvider emptyPluginSp = new ServiceCollection().BuildServiceProvider();
        PluginManager pluginManager = new(
            [new FakeExternalPlugin("ext.unsigned", new Version(1, 0, 0))],
            emptyPluginSp,
            eventBus,
            NullLoggerFactory.Instance,
            Options.Create(new BootstrapOptions
            {
                Security = new SecurityBootstrapOptions
                {
                    AllowUnsignedLocalPlugins = true,
                },
            }),
            [new PluginManifestMetadata("ext.unsigned", "Unsigned External", new Version(1, 0, 0), new Version(1, 0, 0), "ext.unsigned.dll", IsUnsigned: true)]);

        using BunitContext context = new();
        _ = context.AddAuthorization().SetAuthorized("RootUser").SetPolicies(AuthClaims.RootOrGlobalAdminPolicy, AuthClaims.PanelAuthenticatedPolicy);
        _ = context.Services.AddSingleton<AuthenticationStateProvider>(new StubAuthStateProvider(AuthClaims.BuildClaimsPrincipal(rootUser)));
        _ = context.Services.AddSingleton<IInstanceSettingsService>(settingsService);
        _ = context.Services.AddSingleton<IWorkspaceSessionContext>(new StubWorkspaceSessionContext());
        _ = context.Services.AddSingleton<AntiforgeryStateProvider>(new StubAntiforgeryStateProvider());
        _ = context.Services.AddSingleton<IEventBus>(eventBus);
        _ = context.Services.AddSingleton<IPluginManager>(pluginManager);
        _ = context.Services.AddSingleton(Options.Create(new BootstrapOptions
        {
            Security = new SecurityBootstrapOptions
            {
                AllowUnsignedLocalPlugins = true,
            },
        }));

        IRenderedComponent<MainLayout> layout = context.Render<MainLayout>();

        _ = layout.Find("[data-broadcast-banner='true']").TextContent.Should().Contain("Scheduled maintenance at 02:00 UTC");
        _ = layout.Find("[data-unsigned-plugins-banner='true']").Should().NotBeNull();

        await layout.ClickElementAsync("[data-unsigned-plugins-dismiss='true']");
        _ = settingsService.Current.DismissedUnsignedPluginFingerprint.Should().NotBeNullOrWhiteSpace();
        _ = layout.FindAll("[data-unsigned-plugins-banner='true']").Should().BeEmpty();

        // Real-time InstanceBroadcastUpdatedEvent updates banner text immediately.
        await eventBus.PublishAsync(new InstanceBroadcastUpdatedEvent(
            "Critical hotfix deployed",
            InstanceBroadcastSeverity.Critical,
            null,
            DateTimeOffset.UtcNow), ct);

        layout.WaitForAssertion(() =>
            _ = layout.Find("[data-broadcast-banner='true']").TextContent.Should().Contain("Critical hotfix deployed"));
    }

    #endregion

    #region GlobalSearchAndSmallScreenGuardAndDaemon

    [Fact]
    [Trait("Member", "GlobalSearchService")]
    public async Task GlobalSearchService_AggregatesProvidersEnforcesPermissionsHidesRootFromNonRootAndFormatsBreadcrumbs()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        Guid workspaceId = Guid.NewGuid();
        PanelUser standardUser = new() { Id = Guid.NewGuid(), DisplayName = "Editor", IsRoot = false };
        PanelUser rootUser = new() { Id = Guid.NewGuid(), DisplayName = "Root", IsRoot = true };

        IWorkspaceSearchProvider[] providers =
        [
            new NavigationSearchProvider([new SamplePlatformUiModule()]),
            new SettingsSearchProvider(),
            new CommandsSearchProvider(new StubCommandRepository(workspaceId, [new CustomCommand { Id = Guid.NewGuid(), WorkspaceId = workspaceId, Trigger = "!discord", IsEnabled = true }])),
            new ViewersAndPermissionsSearchProvider(null, new PermissionRegistry()),
            new DataStoreSearchProvider(new StubKeyValueStore(["theme_color"])),
        ];

        SelectivePermissionService permService = new(allowedKeys:
        [
            BuiltInPermissionKeys.UiCommandsView,
            BuiltInPermissionKeys.UiPanelAccess,
        ]);

        GlobalSearchService searchService = new(providers, permService);

        // Non-root user: gets allowed !discord command with workspace breadcrumb, never sees Root Admin results or unauthorized DataStore.
        IReadOnlyList<GlobalSearchResult> nonRootHits = await searchService.SearchAsync(new GlobalSearchRequest(
            workspaceId,
            "AlphaStream",
            "discord",
            AuthClaims.BuildClaimsPrincipal(standardUser),
            IncludeRootScope: true), ct);

        _ = nonRootHits.Should().Contain(static r => r.Item.Title == "!discord" && r.BreadcrumbDisplay == "AlphaStream > Commands > Custom Commands > !discord");
        _ = nonRootHits.Should().NotContain(static r => r.Item.IsRootScope);

        IReadOnlyList<GlobalSearchResult> blockedDataStoreHits = await searchService.SearchAsync(new GlobalSearchRequest(
            workspaceId,
            "AlphaStream",
            "theme_color",
            AuthClaims.BuildClaimsPrincipal(standardUser)), ct);
        _ = blockedDataStoreHits.Should().BeEmpty();

        // Root user with IncludeRootScope: receives ROOT > ... breadcrumbs for Root Admin settings.
        IReadOnlyList<GlobalSearchResult> rootHits = await searchService.SearchAsync(new GlobalSearchRequest(
            workspaceId,
            "AlphaStream",
            "oidc",
            AuthClaims.BuildClaimsPrincipal(rootUser),
            IncludeRootScope: true), ct);

        _ = rootHits.Should().Contain(static r => r.Item.IsRootScope && r.BreadcrumbDisplay.StartsWith("ROOT > ", StringComparison.Ordinal));
    }

    [Fact]
    [Trait("Member", "SmallScreenGuard")]
    public async Task SmallScreenGuard_RendersWithoutInlineStylesAndDisposesViewportWatcher()
    {
        using BunitContext context = new();
        _ = context.JSInterop.Setup<SmallScreenGuard.ViewportWatcherRegistration>("streamActionsShell.registerViewportWatcher", _ => true)
            .SetResult(new SmallScreenGuard.ViewportWatcherRegistration("vw-1", 480));
        _ = context.JSInterop.SetupVoid("streamActionsShell.unregisterViewportWatcher", "vw-1")
            .SetVoidResult();

        IRenderedComponent<SmallScreenGuard> guard = context.Render<SmallScreenGuard>(parameters => parameters
            .Add(p => p.MinWidthPx, 768)
            .Add(p => p.Description, "Best on desktop.")
            .AddChildContent("<div data-guarded='true'>Body</div>"));

        guard.WaitForAssertion(() =>
            _ = guard.FindAll("[data-small-screen-guard='true']").Should().ContainSingle());

        _ = guard.Markup.Should().NotContain("style=");

        await guard.Instance.DisposeAsync();
        _ = context.JSInterop.VerifyInvoke("streamActionsShell.unregisterViewportWatcher");
    }

    [Fact]
    [Trait("Member", "Program")]
    public void DaemonHost_ConfiguresLocalizationOptionsWithPluginsDirAndWebPluginAssemblies()
    {
        using TempShellDirs dirs = new();
        using ShellWebApplicationFactory factory = new(dirs);

        IOptions<CoreLocalizationOptions> locOptions = factory.Services.GetRequiredService<IOptions<CoreLocalizationOptions>>();
        _ = locOptions.Value.AdditionalLocalesDirectories.Should().Contain(dirs.PluginsDir);
        _ = locOptions.Value.PluginLocaleAssemblies.Should().Contain(typeof(StreamActions.Twitch.UI.Plugins.TwitchPluginStartup).Assembly);
    }

    #endregion

    private static string ExtractAntiforgeryToken(string html)
    {
        Match match = AntiforgeryRegex().Match(html);
        _ = match.Success.Should().BeTrue();
        return match.Groups["token"].Value;
    }

    [GeneratedRegex("name=\"__RequestVerificationToken\"[^>]*value=\"(?<token>[^\"]+)\"", RegexOptions.IgnoreCase)]
    private static partial Regex AntiforgeryRegex();

    private sealed class ShellWebApplicationFactory(TempShellDirs dirs) : WebApplicationFactory<Program>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            _ = builder.UseEnvironment("Testing");
            _ = builder.UseStaticWebAssets();
            _ = builder.UseSetting("NoWeb", "false");
            _ = builder.UseSetting("Bootstrap:Paths:ConfigDir", dirs.ConfigDir);
            _ = builder.UseSetting("Bootstrap:Paths:DataDir", dirs.DataDir);
            _ = builder.UseSetting("Bootstrap:Paths:LogDir", dirs.LogDir);
            _ = builder.UseSetting("Bootstrap:Paths:PluginsDir", dirs.PluginsDir);
            _ = builder.UseSetting("Bootstrap:Paths:BackupDir", dirs.BackupDir);
            _ = builder.UseSetting("Bootstrap:Node:InstanceId", $"shell-test-{Guid.NewGuid():N}");
            _ = builder.UseSetting("Bootstrap:Sentry:Enabled", "false");
            _ = builder.ConfigureServices(static services =>
                _ = services.AddSingleton<IPluginEndpointMapper>(new OverlayTestEndpointMapper()));
        }
    }

    private sealed class OverlayTestEndpointMapper : IPluginEndpointMapper
    {
        public void MapEndpoints(IEndpointRouteBuilder endpoints) =>
            _ = endpoints.MapGet("/overlay/test-widget", static () => Results.Text("overlay-ok"));
    }

    private sealed class TempShellDirs : IDisposable
    {
        public TempShellDirs()
        {
            this.Root = Path.Combine(Path.GetTempPath(), $"sa-shell-test-{Guid.NewGuid():N}");
            this.ConfigDir = Path.Combine(this.Root, "config");
            this.DataDir = Path.Combine(this.Root, "data");
            this.LogDir = Path.Combine(this.Root, "logs");
            this.PluginsDir = Path.Combine(this.Root, "plugins");
            this.BackupDir = Path.Combine(this.Root, "backups");
        }

        public string Root { get; }
        public string ConfigDir { get; }
        public string DataDir { get; }
        public string LogDir { get; }
        public string PluginsDir { get; }
        public string BackupDir { get; }

        public void Dispose()
        {
            if (Directory.Exists(this.Root))
            {
                try
                {
                    Directory.Delete(this.Root, recursive: true);
                }
                catch (IOException)
                {
                }
                catch (UnauthorizedAccessException)
                {
                }
            }
        }
    }

    private sealed class StubAuthStateProvider(ClaimsPrincipal principal) : AuthenticationStateProvider
    {
        public override Task<AuthenticationState> GetAuthenticationStateAsync() =>
            Task.FromResult(new AuthenticationState(principal));
    }

    private sealed class StubAntiforgeryStateProvider : AntiforgeryStateProvider
    {
        public override AntiforgeryRequestToken? GetAntiforgeryToken() =>
            new("stub-token", "__RequestVerificationToken");
    }

    private sealed class StubPanelSessionService(Guid initialActiveSessionId) : IPanelSessionService
    {
        private readonly HashSet<Guid> _active = [initialActiveSessionId];
        public void Revoke(Guid sessionId) => this._active.Remove(sessionId);
        public ValueTask<PanelUserSession> CreateSessionAsync(Guid panelUserId, string providerId, string? remoteIpAddress = null, string? userAgent = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public ValueTask<PanelUserSession?> GetSessionAsync(Guid sessionId, CancellationToken cancellationToken = default) => ValueTask.FromResult<PanelUserSession?>(null);
        public ValueTask<IReadOnlyList<PanelUserSession>> GetActiveSessionsForUserAsync(Guid panelUserId, CancellationToken cancellationToken = default) => ValueTask.FromResult<IReadOnlyList<PanelUserSession>>([]);
        public ValueTask<bool> IsSessionValidAsync(Guid sessionId, Guid? expectedPanelUserId = null, CancellationToken cancellationToken = default) => ValueTask.FromResult(this._active.Contains(sessionId));
        public ValueTask<bool> RevokeSessionAsync(Guid sessionId, CancellationToken cancellationToken = default) => ValueTask.FromResult(this._active.Remove(sessionId));
        public ValueTask<int> RevokeOtherSessionsAsync(Guid currentUserId, Guid currentSessionId, CancellationToken cancellationToken = default) => ValueTask.FromResult(0);
        public ValueTask<int> RevokeAllSessionsForUserAsync(Guid targetUserId, CancellationToken cancellationToken = default) => ValueTask.FromResult(0);
    }

    private sealed class StubPanelUserStore(IReadOnlyList<PanelUser> users) : IPanelUserStore
    {
        public ValueTask<bool> HasAnyUsersAsync(CancellationToken cancellationToken = default) => ValueTask.FromResult(users.Count > 0);
        public ValueTask<bool> HasRootUserAsync(CancellationToken cancellationToken = default) => ValueTask.FromResult(users.Any(static u => u.IsRoot));
        public ValueTask<PanelUser?> GetByIdAsync(Guid userId, CancellationToken cancellationToken = default) => ValueTask.FromResult(users.FirstOrDefault(u => u.Id == userId));
        public ValueTask<PanelUser?> GetByLoginIdentityAsync(string providerId, string providerUserId, CancellationToken cancellationToken = default) => ValueTask.FromResult<PanelUser?>(null);
        public ValueTask<IReadOnlyList<PanelUser>> GetAllUsersAsync(CancellationToken cancellationToken = default) => ValueTask.FromResult(users);
        public ValueTask<IReadOnlyList<UserLoginIdentity>> GetLoginIdentitiesAsync(Guid panelUserId, CancellationToken cancellationToken = default) => ValueTask.FromResult<IReadOnlyList<UserLoginIdentity>>([]);
        public ValueTask<PanelUser> CreateUserAsync(PanelUser user, UserLoginIdentity? initialIdentity = null, CancellationToken cancellationToken = default) => ValueTask.FromResult(user);
        public ValueTask<PanelUser> UpdateUserAsync(PanelUser user, CancellationToken cancellationToken = default) => ValueTask.FromResult(user);
        public ValueTask<UserLoginIdentity> LinkLoginIdentityAsync(UserLoginIdentity identity, CancellationToken cancellationToken = default) => ValueTask.FromResult(identity);
        public ValueTask<bool> UnlinkLoginIdentityAsync(Guid panelUserId, string providerId, string providerUserId, CancellationToken cancellationToken = default) => ValueTask.FromResult(false);
        public ValueTask<AccountLockoutState> RecordFailedAuthAttemptAsync(Guid userId, DateTimeOffset nowUtc, AccountLockoutPolicy policy, CancellationToken cancellationToken = default) => ValueTask.FromResult(new AccountLockoutState(false, 0, null, 0));
        public ValueTask<bool> ClearLockoutAsync(Guid userId, CancellationToken cancellationToken = default) => ValueTask.FromResult(false);
    }

    private sealed class StubWorkspaceStore(IReadOnlyList<Workspace> workspaces) : IWorkspaceStore
    {
        public ValueTask<Workspace?> GetByIdAsync(Guid workspaceId, CancellationToken cancellationToken = default) => ValueTask.FromResult(workspaces.FirstOrDefault(w => w.Id == workspaceId));
        public ValueTask<IReadOnlyList<Workspace>> GetByOwnerAsync(Guid ownerUserId, CancellationToken cancellationToken = default) => ValueTask.FromResult<IReadOnlyList<Workspace>>([.. workspaces.Where(w => w.OwnerUserId == ownerUserId)]);
        public ValueTask<IReadOnlyList<Workspace>> GetAllAsync(CancellationToken cancellationToken = default) => ValueTask.FromResult(workspaces);
        public ValueTask<Workspace> CreateWorkspaceAsync(Workspace workspace, WorkspacePlatform? primaryPlatform = null, CancellationToken cancellationToken = default) => ValueTask.FromResult(workspace);
        public ValueTask<Workspace> UpdateWorkspaceAsync(Workspace workspace, CancellationToken cancellationToken = default) => ValueTask.FromResult(workspace);
        public ValueTask<bool> DeleteWorkspaceAsync(Guid workspaceId, CancellationToken cancellationToken = default) => ValueTask.FromResult(false);
        public ValueTask<IReadOnlyList<WorkspacePlatform>> GetPlatformsAsync(Guid workspaceId, CancellationToken cancellationToken = default) => ValueTask.FromResult<IReadOnlyList<WorkspacePlatform>>([]);
        public ValueTask<WorkspacePlatform?> GetPlatformAsync(Guid workspaceId, string platformId, CancellationToken cancellationToken = default) => ValueTask.FromResult<WorkspacePlatform?>(null);
        public ValueTask<WorkspacePlatform> UpsertPlatformAsync(WorkspacePlatform platform, string? plaintextCustomClientSecret = null, CancellationToken cancellationToken = default) => ValueTask.FromResult(platform);
        public ValueTask<WorkspacePlatform> SetCustomOAuthAppAsync(Guid workspaceId, string platformId, string? clientId, string? clientSecret, Uri? redirectUri = null, bool clearClientSecret = false, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public ValueTask<PlatformOAuthAppCredentials?> GetCustomOAuthAppAsync(Guid workspaceId, string platformId, CancellationToken cancellationToken = default) => ValueTask.FromResult<PlatformOAuthAppCredentials?>(null);
        public ValueTask<bool> RemovePlatformAsync(Guid workspaceId, string platformId, CancellationToken cancellationToken = default) => ValueTask.FromResult(false);
    }

    private sealed class StubInstanceSettingsService(InstanceSettings initial) : IInstanceSettingsService
    {
        public InstanceSettings Current { get; private set; } = initial;
        public event EventHandler<InstanceSettingsChangedEventArgs>? SettingsChanged;
        public ValueTask<InstanceSettings> GetAsync(CancellationToken cancellationToken = default) => ValueTask.FromResult(this.Current);
        public ValueTask UpdateAsync(InstanceSettings settings, CancellationToken cancellationToken = default)
        {
            this.Current = settings;
            this.SettingsChanged?.Invoke(this, new InstanceSettingsChangedEventArgs(settings));
            return ValueTask.CompletedTask;
        }
    }

    private sealed class StubWorkspaceSessionContext : IWorkspaceSessionContext
    {
        public Guid? ActiveWorkspaceId => null;
        public AccessibleWorkspace? ActiveWorkspace => null;
        public IReadOnlyList<AccessibleWorkspace> AccessibleWorkspaces => [];
        public event EventHandler? WorkspaceChanged
        {
            add { }
            remove { }
        }
        public ValueTask InitializeAsync(CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
        public ValueTask<bool> SelectWorkspaceAsync(Guid workspaceId, CancellationToken cancellationToken = default) => ValueTask.FromResult(false);
        public ValueTask RefreshAsync(CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
    }

    private sealed class TrackingWorkspaceSessionContext(Guid workspaceId) : IWorkspaceSessionContext
    {
        private readonly TaskCompletionSource _refreshTcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public int RefreshCount { get; private set; }
        public Guid? ActiveWorkspaceId => workspaceId;
        public AccessibleWorkspace? ActiveWorkspace => null;
        public IReadOnlyList<AccessibleWorkspace> AccessibleWorkspaces => [];
        public event EventHandler? WorkspaceChanged
        {
            add { }
            remove { }
        }
        public Task WaitForRefreshAsync(CancellationToken ct) => this._refreshTcs.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);
        public ValueTask InitializeAsync(CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
        public ValueTask<bool> SelectWorkspaceAsync(Guid id, CancellationToken cancellationToken = default) => ValueTask.FromResult(true);
        public ValueTask RefreshAsync(CancellationToken cancellationToken = default)
        {
            this.RefreshCount++;
            _ = this._refreshTcs.TrySetResult();
            return ValueTask.CompletedTask;
        }
    }

    private sealed class SingleWorkspaceSessionContext(AccessibleWorkspace workspace) : IWorkspaceSessionContext
    {
        public Guid? ActiveWorkspaceId => workspace.Workspace.Id;
        public AccessibleWorkspace? ActiveWorkspace => workspace;
        public IReadOnlyList<AccessibleWorkspace> AccessibleWorkspaces => [workspace];
        public event EventHandler? WorkspaceChanged
        {
            add { }
            remove { }
        }
        public ValueTask InitializeAsync(CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
        public ValueTask<bool> SelectWorkspaceAsync(Guid workspaceId, CancellationToken cancellationToken = default) => ValueTask.FromResult(true);
        public ValueTask RefreshAsync(CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
    }

    private sealed class SamplePlatformUiModule : IPlatformUiModule
    {
        public string PlatformId => "twitch";
        public string DisplayName => "SampleTwitch";
        public string? LocalizationModule => "sample";
        public IReadOnlyList<UiNavCategory> NavCategories =>
        [
            new UiNavCategory(
                "sample-cat",
                "Sample Category",
                Items: [new UiNavItem("Sample Overview", "/sample/overview", RequiredPermission: BuiltInPermissionKeys.UiPanelAccess, TitleKey: "ui.sample.nav.overview")]),
        ];
    }

    private sealed class StubPluginUpdateScanner(IReadOnlyList<AvailablePluginUpdate> updates) : IPluginRepositoryUpdateScanner
    {
        public ValueTask<PluginUpdateAvailabilitySnapshot> GetLatestSnapshotAsync(CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(new PluginUpdateAvailabilitySnapshot(updates, DateTimeOffset.UtcNow));
    }

    private sealed class StubStreamActionsLocalizer(IReadOnlyDictionary<string, string> strings) : IStreamActionsLocalizer
    {
        public LocalizedString this[string name] => strings.TryGetValue(name, out string? v) ? new(name, v, false) : new(name, name, true);
        public LocalizedString this[string name, params object[] arguments] => this[name];
        public IEnumerable<LocalizedString> GetAllStrings(bool includeParentCultures) => [];
        public ValueTask<string?> GetStringAsync(Guid workspaceId, string module, string key, string? cultureOverride = null, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(strings.GetValueOrDefault($"{module}:{key}"));
        public ValueTask<string> GetUiStringAsync(Guid? workspaceId, string module, string key, string? cultureOverride = null, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(strings.TryGetValue($"{module}:{key}", out string? v) ? v : key);
        public ValueTask<string?> GetResponseTemplateAsync(Guid workspaceId, string module, string key, string? cultureOverride = null, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<string?>(null);
        public ValueTask<IReadOnlyList<LocalizedCommandDefinition>> GetCommandDefinitionsAsync(Guid workspaceId, string? cultureOverride = null, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<LocalizedCommandDefinition>>([]);
        public ValueTask<string?> ResolveCommandIdAsync(Guid workspaceId, string trigger, string? cultureOverride = null, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<string?>(null);
        public ValueTask SetWorkspaceOverrideAsync(Guid workspaceId, string module, string key, string value, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
        public ValueTask<bool> RemoveWorkspaceOverrideAsync(Guid workspaceId, string module, string key, CancellationToken cancellationToken = default) => ValueTask.FromResult(false);
        public ValueTask SetWorkspaceCommandTriggersAsync(Guid workspaceId, string commandId, IReadOnlyCollection<string> triggers, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
        public ValueTask InvalidateWorkspaceCacheAsync(Guid workspaceId, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
        public ValueTask<IReadOnlyList<string>> GetAvailableCulturesAsync(CancellationToken cancellationToken = default) => ValueTask.FromResult<IReadOnlyList<string>>(["en-US", "ar-SA"]);
        public void ReloadCatalogs() { }
    }

    private sealed class AllowAllPermissionService : IPermissionService
    {
        public ValueTask<PermissionEvaluationResult> EvaluateAsync(Guid workspaceId, PlatformUserIdentity actor, string permissionKey, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(new PermissionEvaluationResult(true, PermissionState.Allow, "AllowAll"));
        public ValueTask<bool> IsAllowedAsync(Guid workspaceId, PlatformUserIdentity actor, string permissionKey, CancellationToken cancellationToken = default) => ValueTask.FromResult(true);
        public ValueTask InvalidateWorkspaceAsync(Guid workspaceId, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
        public ValueTask InvalidateGlobalAsync(CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
        public ValueTask<PermissionAuditBreakdown> ExplainWorkspacePermissionAsync(Guid workspaceId, string permissionKey, bool viewerIsRootOrGlobalAdmin = true, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public ValueTask<IReadOnlyList<PermissionAuditBreakdown>> ExplainWorkspacePermissionsAsync(Guid workspaceId, bool viewerIsRootOrGlobalAdmin = true, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public ValueTask<PermissionAuditBreakdown> ExplainUserPermissionAsync(Guid workspaceId, PlatformUserIdentity actor, string permissionKey, bool viewerIsRootOrGlobalAdmin = false, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public ValueTask<IReadOnlyList<PermissionAuditBreakdown>> ExplainUserPermissionsAsync(Guid workspaceId, PlatformUserIdentity actor, bool viewerIsRootOrGlobalAdmin = false, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public ValueTask<WorkspaceResourceQuotas> GetEffectiveResourceQuotasAsync(Guid workspaceId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }

    private sealed class SelectivePermissionService(IReadOnlyCollection<string> allowedKeys) : IPermissionService
    {
        private readonly HashSet<string> _allowed = new(allowedKeys, StringComparer.OrdinalIgnoreCase);
        public ValueTask<PermissionEvaluationResult> EvaluateAsync(Guid workspaceId, PlatformUserIdentity actor, string permissionKey, CancellationToken cancellationToken = default)
        {
            bool allowed = this._allowed.Contains(permissionKey);
            return ValueTask.FromResult(new PermissionEvaluationResult(allowed, allowed ? PermissionState.Allow : PermissionState.Deny, "Selective"));
        }
        public ValueTask<bool> IsAllowedAsync(Guid workspaceId, PlatformUserIdentity actor, string permissionKey, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._allowed.Contains(permissionKey));
        public ValueTask InvalidateWorkspaceAsync(Guid workspaceId, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
        public ValueTask InvalidateGlobalAsync(CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
        public ValueTask<PermissionAuditBreakdown> ExplainWorkspacePermissionAsync(Guid workspaceId, string permissionKey, bool viewerIsRootOrGlobalAdmin = true, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public ValueTask<IReadOnlyList<PermissionAuditBreakdown>> ExplainWorkspacePermissionsAsync(Guid workspaceId, bool viewerIsRootOrGlobalAdmin = true, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public ValueTask<PermissionAuditBreakdown> ExplainUserPermissionAsync(Guid workspaceId, PlatformUserIdentity actor, string permissionKey, bool viewerIsRootOrGlobalAdmin = false, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public ValueTask<IReadOnlyList<PermissionAuditBreakdown>> ExplainUserPermissionsAsync(Guid workspaceId, PlatformUserIdentity actor, bool viewerIsRootOrGlobalAdmin = false, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public ValueTask<WorkspaceResourceQuotas> GetEffectiveResourceQuotasAsync(Guid workspaceId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }

    private sealed class StubCommandRepository(Guid workspaceId, IReadOnlyList<CustomCommand> commands) : ICommandRepository
    {
        public ValueTask<IReadOnlyList<CustomCommand>> GetCommandsAsync(Guid id, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<CustomCommand>>(id == workspaceId ? commands : []);
        public ValueTask<CustomCommand?> GetByTriggerAsync(Guid id, string trigger, CancellationToken cancellationToken = default) => ValueTask.FromResult<CustomCommand?>(null);
        public ValueTask UpsertAsync(CustomCommand command, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
        public ValueTask DeleteAsync(Guid id, Guid commandId, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
    }

    private sealed class StubKeyValueStore(IReadOnlyList<string> keys) : IWorkspaceKeyValueStore
    {
        public ValueTask<string?> GetStringAsync(Guid workspaceId, string table, string section, string variable, string? defaultValue = null, CancellationToken ct = default) => ValueTask.FromResult(defaultValue);
        public ValueTask<bool> GetBoolAsync(Guid workspaceId, string table, string section, string variable, bool defaultValue = false, CancellationToken ct = default) => ValueTask.FromResult(defaultValue);
        public ValueTask<int> GetIntAsync(Guid workspaceId, string table, string section, string variable, int defaultValue = 0, CancellationToken ct = default) => ValueTask.FromResult(defaultValue);
        public ValueTask<long> GetLongAsync(Guid workspaceId, string table, string section, string variable, long defaultValue = 0, CancellationToken ct = default) => ValueTask.FromResult(defaultValue);
        public ValueTask<float> GetFloatAsync(Guid workspaceId, string table, string section, string variable, float defaultValue = 0, CancellationToken ct = default) => ValueTask.FromResult(defaultValue);
        public ValueTask<double> GetDoubleAsync(Guid workspaceId, string table, string section, string variable, double defaultValue = 0, CancellationToken ct = default) => ValueTask.FromResult(defaultValue);
        public ValueTask SetAsync<T>(Guid workspaceId, string table, string section, string variable, T value, CancellationToken ct = default) => ValueTask.CompletedTask;
        public ValueTask<long> IncrementLongAsync(Guid workspaceId, string table, string section, string variable, long delta = 1, CancellationToken ct = default) => ValueTask.FromResult(delta);
        public ValueTask<bool> DeleteAsync(Guid workspaceId, string table, string section, string variable, CancellationToken ct = default) => ValueTask.FromResult(false);
        public ValueTask<IReadOnlyList<string>> GetKeysAsync(Guid workspaceId, string table, string section, CancellationToken ct = default) => ValueTask.FromResult(keys);
    }

    private sealed class FakeExternalPlugin(string id, Version version) : IPlugin
    {
        public string Id => id;
        public string Name => id;
        public Version Version => version;
        public ValueTask InitializeAsync(IPluginContext context, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
        public ValueTask ShutdownAsync(CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
    }

    private sealed class InMemoryTestPermissionStore(Workspace ws) : IPermissionStore
    {
        public List<PermissionGroup> WorkspaceGroups { get; } = [];
        public List<PermissionGrant> Grants { get; } = [];
        public ValueTask<IReadOnlyList<PermissionGroup>> GetGroupsAsync(Guid? workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<PermissionGroup>>(workspaceId == ws.Id ? this.WorkspaceGroups : []);
        public ValueTask<IReadOnlyList<PermissionGrant>> GetGrantsAsync(Guid groupId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<PermissionGrant>>([.. this.Grants.Where(g => g.GroupId == groupId)]);
        public ValueTask<PermissionState> EvaluatePermissionAsync(Guid workspaceId, IReadOnlyCollection<Guid> groupIds, string permissionKey, CancellationToken cancellationToken = default) => ValueTask.FromResult(PermissionState.Inherit);
        public ValueTask<Workspace?> GetWorkspaceAsync(Guid workspaceId, CancellationToken cancellationToken = default) => ValueTask.FromResult<Workspace?>(workspaceId == ws.Id ? ws : null);
        public ValueTask<IReadOnlyList<PermissionGroup>> GetGlobalGroupsForWorkspaceAsync(Guid workspaceId, CancellationToken cancellationToken = default) => ValueTask.FromResult<IReadOnlyList<PermissionGroup>>([]);
        public ValueTask AssignWorkspaceToGlobalGroupAsync(Guid workspaceId, Guid globalGroupId, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
        public ValueTask RemoveWorkspaceFromGlobalGroupAsync(Guid workspaceId, Guid globalGroupId, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
        public ValueTask<IReadOnlyList<Guid>> GetUserGroupIdsAsync(Guid workspaceId, string platformId, string platformUserId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<Guid>>([.. this.WorkspaceGroups.Select(static g => g.Id)]);
        public ValueTask<IReadOnlyList<UserPermissionOverride>> GetUserOverridesAsync(Guid workspaceId, string platformId, string platformUserId, CancellationToken cancellationToken = default) => ValueTask.FromResult<IReadOnlyList<UserPermissionOverride>>([]);
        public ValueTask<WorkspacePlatformRoleRoster?> GetPlatformRoleRosterAsync(Guid workspaceId, string platformId, string platformUserId, CancellationToken cancellationToken = default) => ValueTask.FromResult<WorkspacePlatformRoleRoster?>(null);
        public ValueTask<PermissionGroup> UpsertGroupAsync(PermissionGroup group, CancellationToken cancellationToken = default) => ValueTask.FromResult(group);
        public ValueTask DeleteGroupAsync(Guid groupId, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
        public ValueTask SetGrantAsync(Guid groupId, string permissionKey, PermissionState state, CancellationToken cancellationToken = default)
        {
            this.Grants.Add(new PermissionGrant { Id = Guid.NewGuid(), GroupId = groupId, PermissionKey = permissionKey, State = state });
            return ValueTask.CompletedTask;
        }
        public ValueTask SetGrantsBatchAsync(Guid groupId, IReadOnlyDictionary<string, PermissionState> grants, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
        public ValueTask<PermissionGroup> SeedDefaultGlobalGroupAsync(IReadOnlyCollection<string>? enabledDangerousFeatureKeys = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public ValueTask<IReadOnlyList<PermissionGroupMember>> GetGroupMembersAsync(Guid groupId, CancellationToken cancellationToken = default) => ValueTask.FromResult<IReadOnlyList<PermissionGroupMember>>([]);
        public ValueTask AddGroupMemberAsync(PermissionGroupMember member, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
        public ValueTask RemoveGroupMemberAsync(Guid groupId, string platformId, string platformUserId, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
        public ValueTask SetUserOverrideAsync(UserPermissionOverride userOverride, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
        public ValueTask UpsertRoleRosterAsync(WorkspacePlatformRoleRoster entry, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
        public ValueTask SeedBuiltInWorkspaceGroupsAsync(Guid workspaceId, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
    }
}
