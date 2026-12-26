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

using AngleSharp.Dom;
using Bunit;
using FluentAssertions;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using StreamActions.Core.Auth;
using StreamActions.Core.Configuration;
using StreamActions.Core.Entities.Auth;
using StreamActions.Core.Entities.Configuration;
using StreamActions.Core.Entities.Workspaces;
using StreamActions.Core.Events;
using StreamActions.Core.Permissions;
using StreamActions.Core.Plugins;
using StreamActions.Core.Workspaces;
using StreamActions.Web.Components.Layout;
using StreamActions.Web.Components.Pages;
using StreamActions.Web.Components.Security;
using StreamActions.Web.Endpoints;
using StreamActions.Web.Navigation;
using StreamActions.Web.Security;
using System.Diagnostics.CodeAnalysis;
using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Json;
using Xunit;
using XunitTestContext = Xunit.TestContext;

namespace StreamActions.Web.Tests;

/// <summary>
/// Unit, bUnit, and Kestrel integration tests for <see cref="Plugins"/>, <see cref="AdminPluginEndpoints"/>,
/// <see cref="MainLayout"/> unsigned/update banners, <see cref="NavMenu"/>, and <see cref="ShellNavigationCatalog"/>.
/// </summary>
public sealed class PluginManagementTests
{
    #region MainLayout

    /// <summary>
    /// Verifies that the <see cref="MainLayout"/> unsigned plugins banner hides on <c>/admin/plugins</c> and <c>/plugins</c>,
    /// persists dismissal to <see cref="InstanceSettings.DismissedUnsignedPluginFingerprint"/> across fresh renders,
    /// and automatically reappears when the active unsigned plugin digest changes.
    /// </summary>
    [Fact]
    [Trait("Member", "MainLayout")]
    public async Task MainLayout_UnsignedPluginBanner_HidesOnPluginRoutesPersistsDismissalAndReappearsOnDigestChange()
    {
        PanelUser rootUser = new() { Id = Guid.NewGuid(), DisplayName = "RootOp", IsRoot = true, IsGlobalAdmin = true };
        StubInstanceSettingsService settingsService = new(new InstanceSettings { InstanceName = "StreamActions" });
        using InMemoryEventBus eventBus = new(NullLogger<InMemoryEventBus>.Instance);
        using ServiceProvider emptyPluginSp = new ServiceCollection().BuildServiceProvider();

        PluginManager pluginManager = CreateUnsignedPluginManager(emptyPluginSp, eventBus, "ext.unsigned", new Version(1, 0, 0));
        ExternalPluginRuntimeRegistry initialRegistry = new(
        [
            new LoadedExternalPluginRecord(
                "ext.unsigned",
                "Unsigned External",
                "1.0.0",
                AssemblyName: "ext.unsigned",
                Sha256: "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa",
                IsUnsigned: true),
        ]);

        using (BunitContext context = CreateMainLayoutContext(rootUser, settingsService, pluginManager, initialRegistry))
        {
            NavigationManager nav = context.Services.GetRequiredService<NavigationManager>();
            IRenderedComponent<MainLayout> layout = context.Render<MainLayout>();

            _ = layout.Find("[data-unsigned-plugins-banner='true']").Should().NotBeNull();

            // Navigating to /admin/plugins or /plugins hides the dismissible shell banner.
            await layout.InvokeAsync(() => nav.NavigateTo("/admin/plugins"));
            layout.WaitForAssertion(() => _ = layout.FindAll("[data-unsigned-plugins-banner='true']").Should().BeEmpty());

            await layout.InvokeAsync(() => nav.NavigateTo("/plugins"));
            layout.WaitForAssertion(() => _ = layout.FindAll("[data-unsigned-plugins-banner='true']").Should().BeEmpty());

            // Leaving the plugin page reveals it again until acknowledged.
            await layout.InvokeAsync(() => nav.NavigateTo("/commands"));
            layout.WaitForAssertion(() => _ = layout.Find("[data-unsigned-plugins-banner='true']").Should().NotBeNull());

            await layout.ClickElementAsync("[data-unsigned-plugins-dismiss='true']");
            _ = settingsService.Current.DismissedUnsignedPluginFingerprint.Should().NotBeNullOrWhiteSpace();
            _ = layout.FindAll("[data-unsigned-plugins-banner='true']").Should().BeEmpty();
        }

        // Fresh circuit with identical unsigned plugin digest keeps the banner dismissed.
        using (BunitContext restartContext = CreateMainLayoutContext(rootUser, settingsService, pluginManager, initialRegistry))
        {
            IRenderedComponent<MainLayout> restartedLayout = restartContext.Render<MainLayout>();
            _ = restartedLayout.FindAll("[data-unsigned-plugins-banner='true']").Should().BeEmpty();
        }

        // Updated unsigned plugin digest automatically invalidates the stored fingerprint and re-displays the banner.
        ExternalPluginRuntimeRegistry updatedRegistry = new(
        [
            new LoadedExternalPluginRecord(
                "ext.unsigned",
                "Unsigned External",
                "1.0.0",
                AssemblyName: "ext.unsigned",
                Sha256: "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb",
                IsUnsigned: true),
        ]);

        using BunitContext changedContext = CreateMainLayoutContext(rootUser, settingsService, pluginManager, updatedRegistry);
        IRenderedComponent<MainLayout> changedLayout = changedContext.Render<MainLayout>();
        _ = changedLayout.Find("[data-unsigned-plugins-banner='true']").Should().NotBeNull();
    }

    /// <summary>
    /// Verifies that <see cref="NavMenu"/> and <see cref="ShellNavigationCatalog"/> route plugin update badges
    /// and sidebar items to <c>/admin/plugins</c> for both Workspace Admins and Root.
    /// </summary>
    [Fact]
    [Trait("Member", "NavMenu")]
    public void NavMenu_AndShellNavigationCatalog_ExposePluginsRouteAndUpdateBadge()
    {
        UiNavCategory workspaceCategory = ShellNavigationCatalog.CoreCategories.Should()
            .ContainSingle(static c => c.Id == "workspace")
            .Subject;
        _ = workspaceCategory.Items.Should().Contain(static i =>
            i.Route == "/admin/plugins"
            && i.RequiredPermission == BuiltInPermissionKeys.FeaturePlugins
            && i.TitleKey == "ui.nav.plugins");

        _ = ShellNavigationCatalog.InstanceAdminCategory.Items.Should().Contain(static i =>
            i.Route == "/admin/plugins"
            && i.TitleKey == "ui.nav.plugins");

        PanelUser rootUser = new() { Id = Guid.NewGuid(), DisplayName = "RootOp", IsRoot = true, IsGlobalAdmin = true };
        using BunitContext context = new();
        _ = context.AddAuthorization().SetAuthorized("RootOp").SetPolicies(AuthClaims.RootOrGlobalAdminPolicy, AuthClaims.PanelAuthenticatedPolicy);
        _ = context.Services.AddSingleton<AuthenticationStateProvider>(new StubAuthStateProvider(AuthClaims.BuildClaimsPrincipal(rootUser)));
        _ = context.Services.AddSingleton<IWorkspaceSessionContext>(new EmptyWorkspaceSessionContext());
        _ = context.Services.AddSingleton<IPluginRepositoryUpdateScanner>(new StubUpdateScanner(
        [
            new AvailablePluginUpdate("sample.plugin", "1.0.0", "2.0.0"),
        ]));

        IRenderedComponent<NavMenu> navMenu = context.Render<NavMenu>();
        IElement footerLink = navMenu.Find("[data-nav-plugin-update-badge='true'] a");
        _ = footerLink.GetAttribute("href").Should().Be("/admin/plugins");
        _ = navMenu.Find("a[href='/admin/plugins'] [data-nav-badge='true']").TextContent.Should().Contain("Plugin Update Available (1)");
    }

    #endregion

    #region Plugins

    /// <summary>
    /// Verifies that <see cref="Plugins"/> always displays per-plugin unsigned badges even after shell dismissal,
    /// renders classical fallback notices/badges, enforces <c>core.commands</c> lockout and per-plugin permissions,
    /// and updates live workspace enablement via <see cref="IPluginStateStore.SetEnabledAsync"/> without Root controls.
    /// </summary>
    [Fact]
    [Trait("Member", "Plugins")]
    public async Task Plugins_WorkspaceAdmin_RendersAlwaysVisibleBadgesClassicalFallbackAndLiveToggles()
    {
        Guid workspaceId = Guid.NewGuid();
        PanelUser workspaceAdmin = new() { Id = Guid.NewGuid(), DisplayName = "WsAdmin", IsRoot = false, IsGlobalAdmin = false };
        Workspace workspace = new() { Id = workspaceId, OwnerUserId = workspaceAdmin.Id, Name = "CreatorHub", PrimaryPlatformId = "twitch" };
        AccessibleWorkspace accessible = new(workspace, true, []);

        StubInstanceSettingsService settingsService = new(new InstanceSettings
        {
            InstanceName = "StreamActions",
            DismissedUnsignedPluginFingerprint = "already-dismissed-in-shell",
        });

        StubPluginStateStore stateStore = new();
        StubPluginRepositoryManager repoManager = new(
            installedPlugins:
            [
                new InstalledPluginInfo("core.commands", "Commands", "1.0.0", "1.0.0", IsBuiltIn: true, IsEnabled: true, IsUnsigned: false, IsLoaded: true),
                new InstalledPluginInfo("ext.unsigned", "Unsigned Addon", "1.2.0", "1.0.0", IsBuiltIn: false, IsEnabled: true, IsUnsigned: true, IsLoaded: true),
                new InstalledPluginInfo("ext.classical", "Classical Addon", "2.0.0", "1.0.0", IsBuiltIn: false, IsEnabled: true, IsUnsigned: false, PublisherKeyId: "abcd1234567890ef", IsLoaded: true, UsedClassicalFallback: true, VerifiedAlgorithm: "ES256", Sha256: "1234567890abcdef1234567890abcdef"),
                new InstalledPluginInfo("ext.denied", "Denied Addon", "1.0.0", "1.0.0", IsBuiltIn: false, IsEnabled: true, IsUnsigned: false, IsLoaded: true),
            ]);

        StubPanelWorkspaceContext panelContext = new(
            workspaceId,
            "CreatorHub",
            allowedKeys:
            [
                BuiltInPermissionKeys.FeaturePlugins,
                PluginPermissionKeys.ForPlugin("core.commands"),
                PluginPermissionKeys.ForPlugin("ext.unsigned"),
                PluginPermissionKeys.ForPlugin("ext.classical"),
            ]);

        using BunitContext context = new();
        _ = context.AddAuthorization().SetAuthorized("WsAdmin").SetPolicies(AuthClaims.PanelAuthenticatedPolicy);
        _ = context.Services.AddSingleton<AuthenticationStateProvider>(new StubAuthStateProvider(AuthClaims.BuildClaimsPrincipal(workspaceAdmin)));
        _ = context.Services.AddSingleton<IInstanceSettingsService>(settingsService);
        _ = context.Services.AddSingleton<IWorkspaceSessionContext>(new SingleWorkspaceSessionContext(accessible));
        _ = context.Services.AddSingleton<IPanelWorkspaceContext>(panelContext);
        _ = context.Services.AddSingleton<IPluginStateStore>(stateStore);
        _ = context.Services.AddSingleton<IPluginRepositoryManager>(repoManager);

        IRenderedComponent<Plugins> page = context.Render<Plugins>();

        _ = page.Markup.Should().NotContain("style=");
        _ = page.Find("[data-plugin-unsigned-badge='true']").TextContent.Should().Contain("Unsigned");
        _ = page.Find("[data-plugin-classical-fallback-notice='true']").Should().NotBeNull();
        _ = page.Find("[data-plugin-classical-fallback-badge='true']").TextContent.Should().Contain("Classical Fallback");
        _ = page.Find("[data-plugin-lockout-guard='core.commands']").Should().NotBeNull();
        _ = page.FindAll("[data-plugin-workspace-toggle='core.commands']").Should().BeEmpty();
        _ = page.Find("[data-plugin-workspace-readonly='ext.denied']").Should().NotBeNull();
        _ = page.FindAll("[data-plugin-workspace-toggle='ext.denied']").Should().BeEmpty();

        // Non-Root user never sees Root-only sections or StepUpMfaGuard.
        _ = page.FindAll("[data-step-up-guard='true']").Should().BeEmpty();
        _ = page.FindAll("[data-plugins-installed-section='true']").Should().BeEmpty();
        _ = page.FindAll("[data-plugins-trusted-keys-section='true']").Should().BeEmpty();

        await page.ChangeElementAsync("[data-plugin-workspace-toggle='ext.unsigned']", false);
        bool stored = await stateStore.IsEnabledForWorkspaceAsync(workspaceId, "ext.unsigned", cancellationToken: XunitTestContext.Current.CancellationToken);
        _ = stored.Should().BeFalse();
    }

    /// <summary>
    /// Verifies that <see cref="Plugins"/> enforces <see cref="StepUpMfaGuard"/> for Root package/repo/key/restart operations,
    /// triggers repository scans on Check Now, stages updates via one-click Update, reveals the Pending Restart banner,
    /// and executes confirmed graceful restarts via <see cref="IHostRestartCoordinator"/>.
    /// </summary>
    [Fact]
    [Trait("Member", "Plugins")]
    public async Task Plugins_RootManagement_EnforcesStepUpChecksUpdatesStagesAndRequestsGracefulRestart()
    {
        FakeTimeProvider fakeTime = new(new DateTimeOffset(2026, 12, 25, 4, 0, 0, TimeSpan.Zero));
        PanelUser rootUser = new() { Id = Guid.NewGuid(), DisplayName = "RootOp", IsRoot = true, IsGlobalAdmin = true };
        StubMfaPolicyService mfaPolicy = new(new EffectiveMfaPolicy(
            MfaMethodAvailability.Allowed,
            MfaMethodAvailability.Allowed,
            PanelLoginMfaRequirement.Optional,
            StepUpSudoPolicy.Required));

        StubPluginRepositoryManager repoManager = new(
            installedPlugins:
            [
                new InstalledPluginInfo("core.commands", "Commands", "1.0.0", "1.0.0", IsBuiltIn: true, IsEnabled: true, IsUnsigned: false, IsLoaded: true),
                new InstalledPluginInfo("ext.sample", "Sample Plugin", "1.0.0", "1.0.0", IsBuiltIn: false, IsEnabled: true, IsUnsigned: false, PublisherKeyId: "abcdef1234567890", IsLoaded: true, VerifiedAlgorithm: "ML-DSA-65", Sha256: "deadbeef12345678"),
                new InstalledPluginInfo("ext.broken", "Broken Plugin", "0.9.0", "1.0.0", IsBuiltIn: false, IsEnabled: false, IsUnsigned: true, IsLoaded: false, LoadError: "Signature missing"),
            ],
            repositories:
            [
                new PluginRepositorySource("official", "Official Repo", "https://plugins.streamactions.dev/index.json", IsEnabled: true, IsBuiltIn: true),
            ],
            catalogIndexes:
            [
                new PluginRepositoryIndex(
                    1,
                    "official",
                    "Official Repo",
                    fakeTime.GetUtcNow(),
                    [
                        new PluginRepositoryPackageEntry("ext.sample", "Sample Plugin", Versions: [new PluginRepositoryVersionEntry("1.1.0", "1.0.0", "https://plugins.streamactions.dev/ext.sample-1.1.0.saplugin")]),
                    ]),
            ]);

        StubUpdateScanner scanner = new(
            initialUpdates: [],
            scanUpdates: [new AvailablePluginUpdate("ext.sample", "1.0.0", "1.1.0", "https://plugins.streamactions.dev/notes")],
            timeProvider: fakeTime);
        StubHostRestartCoordinator restartCoordinator = new();

        // 1. Un-elevated Root sees StepUpMfaGuard and no Root management sections.
        using (BunitContext unElevatedContext = CreateRootPluginsContext(
            rootUser,
            elevated: false,
            fakeTime,
            mfaPolicy,
            repoManager,
            scanner,
            restartCoordinator,
            allowUnsignedLocal: true))
        {
            IRenderedComponent<Plugins> guardedPage = unElevatedContext.Render<Plugins>();
            _ = guardedPage.Find("[data-step-up-guard='true']").TextContent
                .Should().Contain("Manage external plugins, repositories, and trusted signing keys");
            _ = guardedPage.FindAll("[data-plugins-installed-section='true']").Should().BeEmpty();
            _ = guardedPage.FindAll("[data-plugins-repositories-section='true']").Should().BeEmpty();
        }

        // 2. Elevated Root sees host ceilings, installed/faulted plugins, checks updates, stages update, and confirms restart.
        using BunitContext elevatedContext = CreateRootPluginsContext(
            rootUser,
            elevated: true,
            fakeTime,
            mfaPolicy,
            repoManager,
            scanner,
            restartCoordinator,
            allowUnsignedLocal: true);

        IRenderedComponent<Plugins> rootPage = elevatedContext.Render<Plugins>();
        _ = rootPage.Markup.Should().NotContain("style=");
        _ = rootPage.Find("[data-plugin-unsigned-ceiling='true']").Should().NotBeNull();
        _ = rootPage.Find("[data-plugin-signature-policy='true']").TextContent.Should().Contain("PreferPqcWithFallback");
        _ = rootPage.Find("[data-plugin-load-error='ext.broken']").TextContent.Should().Contain("Signature missing");
        _ = rootPage.FindAll("[data-plugin-restart-banner='true']").Should().BeEmpty();

        await rootPage.ClickElementAsync("[data-plugin-check-updates='true']");
        _ = scanner.ScanNowCallCount.Should().Be(1);
        _ = rootPage.Find("[data-plugin-last-checked='true']").TextContent.Should().Contain("2026-12-25 04:00:00 UTC");
        _ = rootPage.Find("[data-plugin-update='ext.sample']").Should().NotBeNull();

        await rootPage.ClickElementAsync("[data-plugin-update='ext.sample']");
        _ = repoManager.StagedRepoRequests.Should().ContainSingle(static r =>
            r.RepositoryId == "official" && r.PluginId == "ext.sample" && r.Version == "1.1.0");
        _ = rootPage.Find("[data-plugin-restart-banner='true']").Should().NotBeNull();

        await rootPage.ClickElementAsync("[data-plugin-restart-btn='true']");
        await rootPage.ClickElementAsync("[data-plugin-restart-confirm='true']");
        _ = restartCoordinator.RequestedReasons.Should().ContainSingle();
    }

    /// <summary>
    /// Verifies that <see cref="Plugins"/> supports adding, revoking, and removing trusted SPKI keys
    /// using <see cref="PluginSignatureService.InspectPublicKeyPem"/> and staging offline manual <c>.saplugin</c> uploads
    /// with optional <c>publisher.pub</c> registration.
    /// </summary>
    [Fact]
    [Trait("Member", "Plugins")]
    public async Task Plugins_ManualSignedUploadAndTrustedKeys_SupportKeyLifecycleAndAirGappedUpload()
    {
        FakeTimeProvider fakeTime = new(new DateTimeOffset(2026, 12, 25, 5, 0, 0, TimeSpan.Zero));
        PanelUser rootUser = new() { Id = Guid.NewGuid(), DisplayName = "RootOp", IsRoot = true, IsGlobalAdmin = true };
        StubMfaPolicyService mfaPolicy = new(new EffectiveMfaPolicy(
            MfaMethodAvailability.Allowed,
            MfaMethodAvailability.Allowed,
            PanelLoginMfaRequirement.Optional,
            StepUpSudoPolicy.Required));

        PluginSignatureService sigService = new();
        PluginSigningKeyPair keyPair = sigService.GenerateKeyPair(PluginSignatureAlgorithms.Es256);
        PluginSigningKeyPair uploadKeyPair = sigService.GenerateKeyPair(PluginSignatureAlgorithms.Es256);
        PluginSignatureEnvelope envelope = new(
            "airgapped.plugin",
            "1.0.0",
            new string('a', 64),
            fakeTime.GetUtcNow(),
            [new PluginSignatureEntry(uploadKeyPair.KeyId, uploadKeyPair.Algorithm, "c2ln")],
            SchemaVersion: PluginSignatureEnvelope.CurrentSchemaVersion);

        StubPluginRepositoryManager repoManager = new();
        StubUpdateScanner scanner = new([], [], fakeTime);
        StubHostRestartCoordinator restartCoordinator = new();

        using BunitContext context = CreateRootPluginsContext(
            rootUser,
            elevated: true,
            fakeTime,
            mfaPolicy,
            repoManager,
            scanner,
            restartCoordinator,
            allowUnsignedLocal: false);

        IRenderedComponent<Plugins> page = context.Render<Plugins>();

        // 1. Register, revoke, and remove a trusted publisher SPKI key.
        await page.ChangeElementAsync("[data-plugin-key-publisher-id='true']", "publisher-one");
        await page.ChangeElementAsync("[data-plugin-key-pem='true']", keyPair.PublicKeyPem);
        await page.ChangeElementAsync("[data-plugin-key-notes='true']", "Primary signing key");
        await page.ClickElementAsync("[data-plugin-key-add='true']");

        IReadOnlyList<PluginTrustedKey> keysAfterAdd = await repoManager.GetTrustedKeysAsync(XunitTestContext.Current.CancellationToken);
        _ = keysAfterAdd.Should().ContainSingle(k =>
            k.KeyId == keyPair.KeyId
            && k.PublisherId == "publisher-one"
            && k.Algorithm == PluginSignatureAlgorithms.Es256
            && !k.IsRevoked);

        await page.ClickElementAsync($"[data-plugin-key-revoke='{keyPair.KeyId}']");
        _ = page.Find($"[data-plugin-key-status='{keyPair.KeyId}']").TextContent.Should().Be("Revoked");

        await page.ClickElementAsync($"[data-plugin-key-remove='{keyPair.KeyId}']");
        _ = (await repoManager.GetTrustedKeysAsync(XunitTestContext.Current.CancellationToken)).Should().BeEmpty();

        // 2. Manual signed upload registering publisher.pub alongside archive + detached .sig JSON.
        IRenderedComponent<InputFile> archiveInput = page.FindComponents<InputFile>()[0];
        archiveInput.UploadFiles(InputFileContent.CreateFromBinary([0x50, 0x4B, 0x03, 0x04], "airgapped.saplugin", contentType: "application/zip"));

        string envelopeJson = JsonSerializer.Serialize(envelope, PluginStagingLayout.JsonOptions);
        await page.ChangeElementAsync("[data-plugin-upload-sig-json='true']", envelopeJson);
        await page.ChangeElementAsync("[data-plugin-upload-publisher-id='true']", "offline-pub");
        await page.ChangeElementAsync("[data-plugin-upload-pub-pem='true']", uploadKeyPair.PublicKeyPem);
        await page.ClickElementAsync("[data-plugin-upload-submit='true']");

        IReadOnlyList<PluginTrustedKey> keysAfterUpload = await repoManager.GetTrustedKeysAsync(XunitTestContext.Current.CancellationToken);
        _ = keysAfterUpload.Should().ContainSingle(k => k.KeyId == uploadKeyPair.KeyId && k.PublisherId == "offline-pub");
        _ = repoManager.ManualUploadCount.Should().Be(1);
        _ = page.Find("[data-plugin-restart-banner='true']").Should().NotBeNull();
    }

    #endregion

    #region MapAdminPluginEndpoints

    /// <summary>
    /// Verifies that <c>POST /admin/plugins/restart</c> and <c>POST /admin/plugins/scan</c> enforce RootOnlyPolicy,
    /// antiforgery validation, and Step-Up MFA elevation (<c>403</c> when un-elevated, <c>202</c>/<c>200</c> when elevated).
    /// </summary>
    [Fact]
    [Trait("Member", "MapAdminPluginEndpoints")]
    public async Task AdminPluginEndpoints_EnforceRootOnlyAntiforgeryAndStepUpMfa_AndExecuteRestartAndScan()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        FakeTimeProvider fakeTime = new(new DateTimeOffset(2026, 12, 25, 4, 30, 0, TimeSpan.Zero));
        StubHostRestartCoordinator restartCoordinator = new();
        StubUpdateScanner scanner = new(
            [],
            [new AvailablePluginUpdate("ext.demo", "1.0.0", "1.2.0")],
            fakeTime);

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
        _ = builder.Services.AddSingleton<IHostRestartCoordinator>(restartCoordinator);
        _ = builder.Services.AddSingleton<IPluginRepositoryUpdateScanner>(scanner);

        await using WebApplication app = builder.Build();
        _ = app.UseAuthentication();
        _ = app.UseAuthorization();
        _ = app.UseAntiforgery();
        _ = app.MapAdminPluginEndpoints();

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

        // 1. Unauthenticated requests rejected (401).
        using HttpClient anonClient = CreateCookieClient(baseUrl);
        _ = (await anonClient.PostAsync(new Uri("/admin/plugins/restart", UriKind.Relative), content: null, ct))
            .StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        _ = (await anonClient.PostAsync(new Uri("/admin/plugins/scan", UriKind.Relative), content: null, ct))
            .StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        // 2. Non-Root GlobalAdmin rejected (403).
        using HttpClient adminClient = CreateCookieClient(baseUrl);
        _ = (await adminClient.GetAsync(new Uri("/test-signin?role=admin&elevated=true", UriKind.Relative), ct)).EnsureSuccessStatusCode();
        _ = (await adminClient.PostAsync(new Uri("/admin/plugins/restart", UriKind.Relative), content: null, ct))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);
        _ = (await adminClient.PostAsync(new Uri("/admin/plugins/scan", UriKind.Relative), content: null, ct))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // 3. Un-elevated Root with valid antiforgery token rejected (403).
        using HttpClient rootClient = CreateCookieClient(baseUrl);
        _ = (await rootClient.GetAsync(new Uri("/test-signin?role=root&elevated=false", UriKind.Relative), ct)).EnsureSuccessStatusCode();
        string noStepUpAf = await FetchAntiforgeryTokenAsync(rootClient, ct);
        using FormUrlEncodedContent noStepUpForm = new(new Dictionary<string, string> { ["__RequestVerificationToken"] = noStepUpAf });
        _ = (await rootClient.PostAsync(new Uri("/admin/plugins/restart", UriKind.Relative), noStepUpForm, ct))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);
        _ = (await rootClient.PostAsync(new Uri("/admin/plugins/scan", UriKind.Relative), noStepUpForm, ct))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // 4. Elevated Root without antiforgery token rejected (400).
        _ = (await rootClient.GetAsync(new Uri("/test-signin?role=root&elevated=true", UriKind.Relative), ct)).EnsureSuccessStatusCode();
        _ = (await rootClient.PostAsync(new Uri("/admin/plugins/restart", UriKind.Relative), content: null, ct))
            .StatusCode.Should().Be(HttpStatusCode.BadRequest);
        _ = (await rootClient.PostAsync(new Uri("/admin/plugins/scan", UriKind.Relative), content: null, ct))
            .StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // 5. Elevated Root with valid antiforgery token succeeds: 200 OK scan + 202 Accepted restart.
        string validAf = await FetchAntiforgeryTokenAsync(rootClient, ct);
        using FormUrlEncodedContent scanForm = new(new Dictionary<string, string> { ["__RequestVerificationToken"] = validAf });
        HttpResponseMessage scanResp = await rootClient.PostAsync(new Uri("/admin/plugins/scan", UriKind.Relative), scanForm, ct);
        _ = scanResp.StatusCode.Should().Be(HttpStatusCode.OK);
        PluginUpdateAvailabilitySnapshot? snapshot = await scanResp.Content.ReadFromJsonAsync<PluginUpdateAvailabilitySnapshot>(ct);
        _ = snapshot.Should().NotBeNull();
        _ = snapshot!.AvailableUpdates.Should().ContainSingle(static u => u.PluginId == "ext.demo" && u.LatestVersion == "1.2.0");
        _ = scanner.ScanNowCallCount.Should().Be(1);

        using FormUrlEncodedContent restartForm = new(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = validAf,
            ["reason"] = "Apply staged plugin update",
        });
        HttpResponseMessage restartResp = await rootClient.PostAsync(new Uri("/admin/plugins/restart", UriKind.Relative), restartForm, ct);
        _ = restartResp.StatusCode.Should().Be(HttpStatusCode.Accepted);
        _ = restartCoordinator.RequestedReasons.Should().ContainSingle(static r => r == "Apply staged plugin update");
    }

    #endregion

    /// <summary>
    /// Creates a <see cref="PluginManager"/> loaded with one fake unsigned external plugin for layout banner testing.
    /// </summary>
    /// <param name="services">The empty service provider.</param>
    /// <param name="eventBus">The in-process event bus.</param>
    /// <param name="pluginId">The fake plugin identifier.</param>
    /// <param name="version">The fake plugin version.</param>
    /// <returns>The constructed <see cref="PluginManager"/>.</returns>
    private static PluginManager CreateUnsignedPluginManager(
        IServiceProvider services,
        IEventBus eventBus,
        string pluginId,
        Version version) =>
        new(
            [new FakeExternalPlugin(pluginId, version)],
            services,
            eventBus,
            NullLoggerFactory.Instance,
            Options.Create(new BootstrapOptions
            {
                Security = new SecurityBootstrapOptions
                {
                    AllowUnsignedLocalPlugins = true,
                },
            }),
            [new PluginManifestMetadata(pluginId, "Unsigned External", version, new Version(1, 0, 0), $"{pluginId}.dll", IsUnsigned: true)]);

    /// <summary>
    /// Creates a configured <see cref="BunitContext"/> for testing <see cref="MainLayout"/> unsigned plugin banner behavior.
    /// </summary>
    /// <param name="user">The authenticated user.</param>
    /// <param name="settingsService">The instance settings service.</param>
    /// <param name="pluginManager">The plugin manager.</param>
    /// <param name="runtimeRegistry">The external plugin runtime registry.</param>
    /// <returns>A configured <see cref="BunitContext"/>.</returns>
    private static BunitContext CreateMainLayoutContext(
        PanelUser user,
        IInstanceSettingsService settingsService,
        IPluginManager pluginManager,
        IExternalPluginRuntimeRegistry runtimeRegistry)
    {
        BunitContext context = new();
        _ = context.AddAuthorization().SetAuthorized(user.DisplayName)
            .SetPolicies(AuthClaims.PanelAuthenticatedPolicy, AuthClaims.RootOrGlobalAdminPolicy);
        _ = context.Services.AddSingleton<AuthenticationStateProvider>(new StubAuthStateProvider(AuthClaims.BuildClaimsPrincipal(user)));
        _ = context.Services.AddSingleton(settingsService);
        _ = context.Services.AddSingleton<IWorkspaceSessionContext>(new EmptyWorkspaceSessionContext());
        _ = context.Services.AddSingleton<AntiforgeryStateProvider>(new StubAntiforgeryStateProvider());
        _ = context.Services.AddSingleton(pluginManager);
        _ = context.Services.AddSingleton(runtimeRegistry);
        _ = context.Services.AddSingleton(Options.Create(new BootstrapOptions
        {
            Security = new SecurityBootstrapOptions
            {
                AllowUnsignedLocalPlugins = true,
            },
        }));
        return context;
    }

    /// <summary>
    /// Creates a configured <see cref="BunitContext"/> for testing Root operations on <see cref="Plugins"/>.
    /// </summary>
    /// <param name="user">The Root panel user.</param>
    /// <param name="elevated">Whether step-up MFA elevation is active.</param>
    /// <param name="timeProvider">The fake time provider.</param>
    /// <param name="mfaPolicy">The MFA policy service.</param>
    /// <param name="repoManager">The plugin repository manager.</param>
    /// <param name="scanner">The plugin update scanner.</param>
    /// <param name="restartCoordinator">The host restart coordinator.</param>
    /// <param name="allowUnsignedLocal">Whether unsigned local plugins are enabled in host options.</param>
    /// <returns>A configured <see cref="BunitContext"/>.</returns>
    private static BunitContext CreateRootPluginsContext(
        PanelUser user,
        bool elevated,
        FakeTimeProvider timeProvider,
        IMfaPolicyService mfaPolicy,
        IPluginRepositoryManager repoManager,
        IPluginRepositoryUpdateScanner scanner,
        IHostRestartCoordinator restartCoordinator,
        bool allowUnsignedLocal)
    {
        BunitContext context = new();
        DateTimeOffset? elevatedUntil = elevated ? timeProvider.GetUtcNow() + AuthClaims.StepUpWindow : null;
        ClaimsPrincipal principal = AuthClaims.BuildClaimsPrincipal(user, mfaElevatedUntilUtc: elevatedUntil);

        _ = context.AddAuthorization().SetAuthorized(user.DisplayName)
            .SetPolicies(AuthClaims.PanelAuthenticatedPolicy, AuthClaims.RootOrGlobalAdminPolicy, AuthClaims.RootOnlyPolicy);
        _ = context.Services.AddSingleton<AuthenticationStateProvider>(new StubAuthStateProvider(principal));
        _ = context.Services.AddSingleton<TimeProvider>(timeProvider);
        _ = context.Services.AddSingleton(mfaPolicy);
        _ = context.Services.AddSingleton<AntiforgeryStateProvider>(new StubAntiforgeryStateProvider());
        _ = context.Services.AddSingleton<IInstanceSettingsService>(new StubInstanceSettingsService(new InstanceSettings()));
        _ = context.Services.AddSingleton<IWorkspaceSessionContext>(new EmptyWorkspaceSessionContext());
        _ = context.Services.AddSingleton(repoManager);
        _ = context.Services.AddSingleton(scanner);
        _ = context.Services.AddSingleton(restartCoordinator);
        _ = context.Services.AddSingleton(Options.Create(new BootstrapOptions
        {
            Security = new SecurityBootstrapOptions
            {
                AllowUnsignedLocalPlugins = allowUnsignedLocal,
                PluginSignaturePolicy = PluginSignaturePolicy.PreferPqcWithFallback,
            },
        }));
        return context;
    }

    /// <summary>
    /// Creates an <see cref="HttpClient"/> preserving cookies without following redirects.
    /// </summary>
    /// <param name="baseUrl">The Kestrel server base URL.</param>
    /// <returns>A configured <see cref="HttpClient"/>.</returns>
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
        return new HttpClient(handler, disposeHandler: true) { BaseAddress = new Uri(baseUrl) };
    }

    /// <summary>
    /// Fetches an antiforgery request token from <c>/test-antiforgery</c>.
    /// </summary>
    /// <param name="client">The authenticated <see cref="HttpClient"/>.</param>
    /// <param name="ct">A token to monitor for cancellation requests.</param>
    /// <returns>The antiforgery request token string.</returns>
    private static async Task<string> FetchAntiforgeryTokenAsync(HttpClient client, CancellationToken ct)
    {
        using JsonDocument? doc = await client.GetFromJsonAsync<JsonDocument>(
            new Uri("/test-antiforgery", UriKind.Relative),
            ct).ConfigureAwait(false);
        return doc!.RootElement.GetProperty("token").GetString()!;
    }

    /// <summary>
    /// Fake external plugin for testing unsigned plugin banner fingerprinting.
    /// </summary>
    /// <param name="id">The plugin identifier.</param>
    /// <param name="version">The plugin version.</param>
    private sealed class FakeExternalPlugin(string id, Version version) : IPlugin
    {
        /// <inheritdoc />
        public string Id => id;

        /// <inheritdoc />
        public string Name => id;

        /// <inheritdoc />
        public Version Version => version;

        /// <inheritdoc />
        public ValueTask InitializeAsync(IPluginContext context, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc />
        public ValueTask ShutdownAsync(CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
    }

    /// <summary>
    /// Stub <see cref="AuthenticationStateProvider"/> returning a fixed <see cref="ClaimsPrincipal"/>.
    /// </summary>
    /// <param name="principal">The claims principal to return.</param>
    private sealed class StubAuthStateProvider(ClaimsPrincipal principal) : AuthenticationStateProvider
    {
        /// <inheritdoc />
        public override Task<AuthenticationState> GetAuthenticationStateAsync() =>
            Task.FromResult(new AuthenticationState(principal));
    }

    /// <summary>
    /// Stub <see cref="AntiforgeryStateProvider"/> returning a fixed test token.
    /// </summary>
    private sealed class StubAntiforgeryStateProvider : AntiforgeryStateProvider
    {
        /// <inheritdoc />
        public override AntiforgeryRequestToken? GetAntiforgeryToken() =>
            new("stub-token", "__RequestVerificationToken");
    }

    /// <summary>
    /// Stub <see cref="IInstanceSettingsService"/> backed by an in-memory settings instance.
    /// </summary>
    /// <param name="initial">The initial settings snapshot.</param>
    private sealed class StubInstanceSettingsService(InstanceSettings initial) : IInstanceSettingsService
    {
        /// <summary>
        /// Gets the latest persisted settings snapshot.
        /// </summary>
        public InstanceSettings Current { get; private set; } = initial;

        /// <inheritdoc />
        public event EventHandler<InstanceSettingsChangedEventArgs>? SettingsChanged;

        /// <inheritdoc />
        public ValueTask<InstanceSettings> GetAsync(CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this.Current);

        /// <inheritdoc />
        public ValueTask UpdateAsync(InstanceSettings settings, CancellationToken cancellationToken = default)
        {
            this.Current = settings;
            this.SettingsChanged?.Invoke(this, new InstanceSettingsChangedEventArgs(settings));
            return ValueTask.CompletedTask;
        }
    }

    /// <summary>
    /// Stub <see cref="IWorkspaceSessionContext"/> representing an authenticated user with no active workspace.
    /// </summary>
    private sealed class EmptyWorkspaceSessionContext : IWorkspaceSessionContext
    {
        /// <inheritdoc />
        public Guid? ActiveWorkspaceId => null;

        /// <inheritdoc />
        public AccessibleWorkspace? ActiveWorkspace => null;

        /// <inheritdoc />
        public IReadOnlyList<AccessibleWorkspace> AccessibleWorkspaces => [];

        /// <inheritdoc />
        public event EventHandler? WorkspaceChanged
        {
            add { }
            remove { }
        }

        /// <inheritdoc />
        public ValueTask InitializeAsync(CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc />
        public ValueTask<bool> SelectWorkspaceAsync(Guid workspaceId, CancellationToken cancellationToken = default) => ValueTask.FromResult(false);

        /// <inheritdoc />
        public ValueTask RefreshAsync(CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
    }

    /// <summary>
    /// Stub <see cref="IWorkspaceSessionContext"/> bound to one active workspace.
    /// </summary>
    /// <param name="activeWorkspace">The active accessible workspace.</param>
    private sealed class SingleWorkspaceSessionContext(AccessibleWorkspace activeWorkspace) : IWorkspaceSessionContext
    {
        /// <inheritdoc />
        public Guid? ActiveWorkspaceId => activeWorkspace.Workspace.Id;

        /// <inheritdoc />
        public AccessibleWorkspace? ActiveWorkspace => activeWorkspace;

        /// <inheritdoc />
        public IReadOnlyList<AccessibleWorkspace> AccessibleWorkspaces => [activeWorkspace];

        /// <inheritdoc />
        public event EventHandler? WorkspaceChanged
        {
            add { }
            remove { }
        }

        /// <inheritdoc />
        public ValueTask InitializeAsync(CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc />
        public ValueTask<bool> SelectWorkspaceAsync(Guid workspaceId, CancellationToken cancellationToken = default) => ValueTask.FromResult(true);

        /// <inheritdoc />
        public ValueTask RefreshAsync(CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
    }

    /// <summary>
    /// Stub <see cref="IPanelWorkspaceContext"/> returning preconfigured permission allowances.
    /// </summary>
    /// <param name="workspaceId">The active workspace identifier.</param>
    /// <param name="workspaceName">The active workspace display name.</param>
    /// <param name="allowedKeys">The set of allowed permission keys.</param>
    private sealed class StubPanelWorkspaceContext(
        Guid workspaceId,
        string workspaceName,
        IEnumerable<string> allowedKeys) : IPanelWorkspaceContext
    {
        /// <summary>
        /// Set of allowed permission keys.
        /// </summary>
        private readonly HashSet<string> _allowedKeys = new(allowedKeys, StringComparer.OrdinalIgnoreCase);

        /// <inheritdoc />
        public Guid? ActiveWorkspaceId => workspaceId;

        /// <inheritdoc />
        public string? ActiveWorkspaceName => workspaceName;

        /// <inheritdoc />
        public string? ActiveWorkspaceSlug => "creatorhub";

        /// <inheritdoc />
        public string? PrimaryPlatformId => "twitch";

        /// <inheritdoc />
        public event EventHandler? WorkspaceChanged
        {
            add { }
            remove { }
        }

        /// <inheritdoc />
        public ValueTask InitializeAsync(CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc />
        public ValueTask<bool> IsPermissionAllowedAsync(string permissionKey, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._allowedKeys.Contains(permissionKey));
    }

    /// <summary>
    /// Stub <see cref="IPluginStateStore"/> backed by an in-memory dictionary.
    /// </summary>
    private sealed class StubPluginStateStore : IPluginStateStore
    {
        /// <summary>
        /// Stored workspace states keyed by <c>(WorkspaceId, PluginId)</c>.
        /// </summary>
        private readonly Dictionary<(Guid WorkspaceId, string PluginId), PluginWorkspaceState> _states = [];

        /// <inheritdoc />
        public ValueTask<PluginWorkspaceState?> GetStateAsync(Guid workspaceId, string pluginId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._states.GetValueOrDefault((workspaceId, pluginId)));

        /// <inheritdoc />
        public ValueTask<IReadOnlyList<PluginWorkspaceState>> GetStatesForWorkspaceAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<PluginWorkspaceState>>([.. this._states.Where(kv => kv.Key.WorkspaceId == workspaceId).Select(static kv => kv.Value)]);

        /// <inheritdoc />
        public ValueTask SetEnabledAsync(Guid workspaceId, string pluginId, bool isEnabled, CancellationToken cancellationToken = default)
        {
            this._states[(workspaceId, pluginId)] = new PluginWorkspaceState(workspaceId, pluginId, isEnabled, DateTimeOffset.UtcNow);
            return ValueTask.CompletedTask;
        }

        /// <inheritdoc />
        public ValueTask<bool> IsEnabledForWorkspaceAsync(Guid workspaceId, string pluginId, bool defaultEnabled = true, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._states.TryGetValue((workspaceId, pluginId), out PluginWorkspaceState? state) ? state.IsEnabled : defaultEnabled);
    }

    /// <summary>
    /// Stub <see cref="IMfaPolicyService"/> returning a fixed <see cref="EffectiveMfaPolicy"/>.
    /// </summary>
    /// <param name="policy">The effective MFA policy to return.</param>
    private sealed class StubMfaPolicyService(EffectiveMfaPolicy policy) : IMfaPolicyService
    {
        /// <inheritdoc />
        public EffectiveMfaPolicy ComputeEffectivePolicy(InstanceSettings instanceSettings, Workspace? workspace = null) =>
            policy;

        /// <inheritdoc />
        public ValueTask<EffectiveMfaPolicy> GetEffectivePolicyAsync(Guid? workspaceId = null, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(policy);

        /// <inheritdoc />
        public ValueTask<EffectiveMfaPolicy> GetEffectivePolicyForUserAsync(
            PanelUser user,
            IReadOnlyList<UserLoginIdentity> identities,
            IReadOnlyCollection<string>? oidcGroupClaims = null,
            Guid? workspaceId = null,
            CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(policy);

        /// <inheritdoc />
        public ValueTask<bool> IsLoginMfaRequiredAsync(
            PanelUser user,
            IReadOnlyList<UserLoginIdentity> identities,
            IReadOnlyCollection<string>? oidcGroupClaims = null,
            Guid? workspaceId = null,
            CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(false);
    }

    /// <summary>
    /// Stub <see cref="IPluginRepositoryUpdateScanner"/> tracking <see cref="ScanNowAsync"/> invocations.
    /// </summary>
    /// <param name="initialUpdates">Updates returned by <see cref="GetLatestSnapshotAsync"/> prior to scanning.</param>
    /// <param name="scanUpdates">Updates returned after <see cref="ScanNowAsync"/> is invoked.</param>
    /// <param name="timeProvider">Optional time provider for <c>LastCheckedAtUtc</c>.</param>
    private sealed class StubUpdateScanner(
        IReadOnlyList<AvailablePluginUpdate> initialUpdates,
        IReadOnlyList<AvailablePluginUpdate>? scanUpdates = null,
        TimeProvider? timeProvider = null) : IPluginRepositoryUpdateScanner
    {
        /// <summary>
        /// Current snapshot returned by <see cref="GetLatestSnapshotAsync"/>.
        /// </summary>
        private PluginUpdateAvailabilitySnapshot _snapshot = new(initialUpdates, LastCheckedAtUtc: null);

        /// <summary>
        /// Gets the number of times <see cref="ScanNowAsync"/> has been called.
        /// </summary>
        public int ScanNowCallCount { get; private set; }

        /// <inheritdoc />
        public ValueTask<PluginUpdateAvailabilitySnapshot> GetLatestSnapshotAsync(CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._snapshot);

        /// <inheritdoc />
        public ValueTask<PluginUpdateAvailabilitySnapshot> ScanNowAsync(CancellationToken cancellationToken = default)
        {
            this.ScanNowCallCount++;
            DateTimeOffset checkedAt = (timeProvider ?? TimeProvider.System).GetUtcNow();
            this._snapshot = new PluginUpdateAvailabilitySnapshot(scanUpdates ?? initialUpdates, checkedAt);
            return ValueTask.FromResult(this._snapshot);
        }
    }

    /// <summary>
    /// Stub <see cref="IHostRestartCoordinator"/> recording restart requests.
    /// </summary>
    private sealed class StubHostRestartCoordinator : IHostRestartCoordinator
    {
        /// <summary>
        /// Gets the recorded graceful restart reasons.
        /// </summary>
        public List<string> RequestedReasons { get; } = [];

        /// <inheritdoc />
        public bool IsRestartRequested => this.RequestedReasons.Count > 0;

        /// <inheritdoc />
        public ValueTask RequestGracefulRestartAsync(string reason, CancellationToken cancellationToken = default)
        {
            this.RequestedReasons.Add(reason);
            return ValueTask.CompletedTask;
        }
    }

    /// <summary>
    /// Stub <see cref="IPluginRepositoryManager"/> tracking repository, trusted key, and staging calls in memory.
    /// </summary>
    /// <param name="installedPlugins">Initial installed plugin records.</param>
    /// <param name="repositories">Initial repository sources.</param>
    /// <param name="catalogIndexes">Initial repository catalog indexes.</param>
    private sealed class StubPluginRepositoryManager(
        IReadOnlyList<InstalledPluginInfo>? installedPlugins = null,
        IReadOnlyList<PluginRepositorySource>? repositories = null,
        IReadOnlyList<PluginRepositoryIndex>? catalogIndexes = null) : IPluginRepositoryManager
    {
        /// <summary>
        /// Mutable list of installed plugin records.
        /// </summary>
        private readonly List<InstalledPluginInfo> _installed = [.. installedPlugins ?? []];

        /// <summary>
        /// Mutable list of configured repositories.
        /// </summary>
        private readonly List<PluginRepositorySource> _repositories = [.. repositories ?? []];

        /// <summary>
        /// Mutable list of trusted keys.
        /// </summary>
        private readonly List<PluginTrustedKey> _trustedKeys = [];

        /// <summary>
        /// Gets the repository install/update requests staged via <see cref="StageInstallFromRepositoryAsync"/>.
        /// </summary>
        public List<(string RepositoryId, string PluginId, string? Version)> StagedRepoRequests { get; } = [];

        /// <summary>
        /// Gets the count of manual package uploads staged via <see cref="StageManualUploadAsync"/>.
        /// </summary>
        public int ManualUploadCount { get; private set; }

        /// <inheritdoc />
        public bool HasPendingRestart { get; private set; }

        /// <inheritdoc />
        public ValueTask<IReadOnlyList<PluginRepositorySource>> GetRepositoriesAsync(CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<PluginRepositorySource>>([.. this._repositories]);

        /// <inheritdoc />
        public ValueTask AddOrUpdateRepositoryAsync(PluginRepositorySource repository, CancellationToken cancellationToken = default)
        {
            _ = this._repositories.RemoveAll(r => string.Equals(r.Id, repository.Id, StringComparison.OrdinalIgnoreCase));
            this._repositories.Add(repository);
            return ValueTask.CompletedTask;
        }

        /// <inheritdoc />
        public ValueTask<bool> RemoveRepositoryAsync(string repositoryId, CancellationToken cancellationToken = default)
        {
            int removed = this._repositories.RemoveAll(r => string.Equals(r.Id, repositoryId, StringComparison.OrdinalIgnoreCase));
            return ValueTask.FromResult(removed > 0);
        }

        /// <inheritdoc />
        public ValueTask<IReadOnlyList<PluginTrustedKey>> GetTrustedKeysAsync(CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<PluginTrustedKey>>([.. this._trustedKeys]);

        /// <inheritdoc />
        public ValueTask AddOrUpdateTrustedKeyAsync(PluginTrustedKey key, CancellationToken cancellationToken = default)
        {
            _ = this._trustedKeys.RemoveAll(k => string.Equals(k.KeyId, key.KeyId, StringComparison.OrdinalIgnoreCase));
            this._trustedKeys.Add(key);
            return ValueTask.CompletedTask;
        }

        /// <inheritdoc />
        public ValueTask<bool> RevokeTrustedKeyAsync(string keyId, CancellationToken cancellationToken = default)
        {
            int index = this._trustedKeys.FindIndex(k => string.Equals(k.KeyId, keyId, StringComparison.OrdinalIgnoreCase));
            if (index < 0)
            {
                return ValueTask.FromResult(false);
            }

            this._trustedKeys[index] = this._trustedKeys[index] with { IsRevoked = true };
            return ValueTask.FromResult(true);
        }

        /// <inheritdoc />
        public ValueTask<bool> RemoveTrustedKeyAsync(string keyId, CancellationToken cancellationToken = default)
        {
            int removed = this._trustedKeys.RemoveAll(k => string.Equals(k.KeyId, keyId, StringComparison.OrdinalIgnoreCase));
            return ValueTask.FromResult(removed > 0);
        }

        /// <inheritdoc />
        public ValueTask<IReadOnlyList<PluginRepositoryIndex>> FetchCatalogAsync(CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<PluginRepositoryIndex>>(catalogIndexes ?? []);

        /// <inheritdoc />
        public ValueTask<PluginArchiveVerificationResult> StageInstallFromRepositoryAsync(string repositoryId, string pluginId, string? version = null, CancellationToken cancellationToken = default)
        {
            this.StagedRepoRequests.Add((repositoryId, pluginId, version));
            this.HasPendingRestart = true;
            return ValueTask.FromResult(new PluginArchiveVerificationResult(
                IsValid: true,
                Manifest: new PluginPackageManifest(pluginId, pluginId, version ?? "1.0.0", "1.0.0", $"{pluginId}.dll")));
        }

        /// <inheritdoc />
        public ValueTask<PluginArchiveVerificationResult> StageManualUploadAsync(Stream archiveStream, PluginSignatureEnvelope? signatureEnvelope = null, CancellationToken cancellationToken = default)
        {
            this.ManualUploadCount++;
            this.HasPendingRestart = true;
            string pluginId = signatureEnvelope?.PluginId ?? "uploaded.plugin";
            string version = signatureEnvelope?.Version ?? "1.0.0";
            return ValueTask.FromResult(new PluginArchiveVerificationResult(
                IsValid: true,
                Manifest: new PluginPackageManifest(pluginId, pluginId, version, "1.0.0", $"{pluginId}.dll")));
        }

        /// <inheritdoc />
        public ValueTask<bool> StageUninstallAsync(string pluginId, CancellationToken cancellationToken = default)
        {
            this.HasPendingRestart = true;
            return ValueTask.FromResult(true);
        }

        /// <inheritdoc />
        public ValueTask<IReadOnlyList<InstalledPluginInfo>> GetInstalledPluginsAsync(CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<InstalledPluginInfo>>([.. this._installed]);
    }
}
