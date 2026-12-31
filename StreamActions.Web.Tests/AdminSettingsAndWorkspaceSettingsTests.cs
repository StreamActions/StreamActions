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
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Localization;
using StreamActions.Core;
using StreamActions.Core.Auth;
using StreamActions.Core.Entities.Auth;
using StreamActions.Core.Entities.Configuration;
using StreamActions.Core.Entities.Permissions;
using StreamActions.Core.Entities.Workspaces;
using StreamActions.Core.Http;
using StreamActions.Core.Permissions;
using StreamActions.Core.Security;
using StreamActions.Core.Workspaces;
using StreamActions.Web.Components.Layout;
using StreamActions.Web.Components.Pages;
using StreamActions.Web.Navigation;
using StreamActions.Web.Search;
using StreamActions.Web.Security;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Xunit;
using XunitTestContext = Xunit.TestContext;

namespace StreamActions.Web.Tests;

/// <summary>
/// Unit and bUnit tests covering <see cref="KestrelBoundPortsProvider"/>, <see cref="AdminSettings"/>,
/// <see cref="GlobalPermissions"/> Tier-1 resource quotas, <see cref="WorkspaceSettings"/> (including write-only
/// <c>$secret.NAME</c> management), <see cref="HelpDrawer"/>, <see cref="MainLayout"/> help trigger,
/// <see cref="ShellNavigationCatalog"/>, and <see cref="SettingsSearchProvider"/>.
/// </summary>
public sealed class AdminSettingsAndWorkspaceSettingsTests
{
    #region KestrelBoundPortsProvider

    /// <summary>
    /// Verifies that <see cref="KestrelBoundPortsProvider"/> extracts distinct sorted TCP ports lazily
    /// from <see cref="IServerAddressesFeature"/> and returns an empty collection when unbound or unsupported.
    /// </summary>
    [Fact]
    [Trait("Member", "KestrelBoundPortsProvider")]
    public void KestrelBoundPortsProvider_GetBoundPorts_ExtractsDistinctSortedPortsAndHandlesMissingFeatures()
    {
        using ServiceProvider noServerProvider = new ServiceCollection().BuildServiceProvider();
        KestrelBoundPortsProvider noServerPorts = new(noServerProvider);
        _ = noServerPorts.GetBoundPorts().Should().BeEmpty();

        using StubServer testServerLike = new(new FeatureCollection());
        ServiceCollection testServerServices = new();
        _ = testServerServices.AddSingleton<IServer>(testServerLike);
        using ServiceProvider testServerProvider = testServerServices.BuildServiceProvider();
        KestrelBoundPortsProvider testServerPorts = new(testServerProvider);
        _ = testServerPorts.GetBoundPorts().Should().BeEmpty();

        FeatureCollection kestrelFeatures = new();
        ServerAddressesFeature addressesFeature = new();
        addressesFeature.Addresses.Add("http://127.0.0.1:5000");
        addressesFeature.Addresses.Add("https://[::]:5001");
        addressesFeature.Addresses.Add("http://*:5000");
        addressesFeature.Addresses.Add("http://+:80");
        addressesFeature.Addresses.Add("unix:/tmp/streamactions.sock");
        kestrelFeatures.Set<IServerAddressesFeature>(addressesFeature);

        using StubServer kestrelLike = new(kestrelFeatures);
        ServiceCollection kestrelServices = new();
        _ = kestrelServices.AddSingleton<IServer>(kestrelLike);
        using ServiceProvider kestrelProvider = kestrelServices.BuildServiceProvider();
        KestrelBoundPortsProvider kestrelPorts = new(kestrelProvider);

        _ = kestrelPorts.GetBoundPorts().Should().Equal(80, 5000, 5001);
    }

    /// <summary>
    /// Verifies that <see cref="WebServiceCollectionExtensions.AddStreamActionsWeb"/> registers
    /// <see cref="KestrelBoundPortsProvider"/> as <see cref="IHostBoundPortsProvider"/>, overriding <see cref="EmptyHostBoundPortsProvider"/>.
    /// </summary>
    [Fact]
    [Trait("Member", "AddStreamActionsWeb")]
    public void WebServiceCollectionExtensions_AddStreamActionsWeb_RegistersKestrelBoundPortsProviderOverridingEmpty()
    {
        ServiceCollection services = new();
        IConfigurationRoot configuration = new ConfigurationBuilder().Build();
        _ = services.AddStreamActionsCore(configuration);
        _ = services.AddStreamActionsWeb();

        using ServiceProvider provider = services.BuildServiceProvider();
        IHostBoundPortsProvider resolved = provider.GetRequiredService<IHostBoundPortsProvider>();
        _ = resolved.Should().BeOfType<KestrelBoundPortsProvider>();
    }

    #endregion

    #region ShellNavigationAndSearchAndCss

    /// <summary>
    /// Verifies that <see cref="ShellNavigationCatalog"/>, <see cref="SettingsSearchProvider"/>,
    /// and <c>components.css</c> include all required admin/workspace settings routes, search descriptors,
    /// diff split grid classes, and help drawer styles.
    /// </summary>
    [Fact]
    [Trait("Member", "ShellNavigationCatalog")]
    public async Task ShellNavigationCatalog_AndSettingsSearchProviderAndCss_IncludeNewRoutesAndResponsiveRules()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;

        UiNavCategory adminCategory = ShellNavigationCatalog.InstanceAdminCategory;
        _ = adminCategory.Items.Should().Contain(static item =>
            item.Route == "/admin/settings" && item.Title == "Instance Settings");

        UiNavCategory workspaceCategory = ShellNavigationCatalog.CoreCategories.Should()
            .ContainSingle(static c => c.Id == "workspace")
            .Subject;
        _ = workspaceCategory.Items.Select(static i => (i.Route, i.RequiredPermission)).Should().Contain(
        [
            ("/workspace/settings", BuiltInPermissionKeys.UiSettingsManage),
            ("/localization", BuiltInPermissionKeys.UiLocalizationView),
            ("/datastore", BuiltInPermissionKeys.UiDatastoreView),
            ("/audit-log", BuiltInPermissionKeys.UiAuditLogView),
            ("/workspace/backup", BuiltInPermissionKeys.UiWorkspaceBackup),
        ]);

        SettingsSearchProvider searchProvider = new();
        Guid workspaceId = Guid.NewGuid();

        IReadOnlyList<WorkspaceSearchResultItem> wsResults = await searchProvider.SearchAsync(
            new WorkspaceSearchQuery(workspaceId, "vault", IncludeRootScope: false),
            ct);
        _ = wsResults.Should().ContainSingle(static r => r.Route == "/workspace/settings" && !r.IsRootScope);

        IReadOnlyList<WorkspaceSearchResultItem> nonRootAllowlist = await searchProvider.SearchAsync(
            new WorkspaceSearchQuery(workspaceId, "allowlist", IncludeRootScope: false),
            ct);
        _ = nonRootAllowlist.Should().BeEmpty();

        IReadOnlyList<WorkspaceSearchResultItem> rootAllowlist = await searchProvider.SearchAsync(
            new WorkspaceSearchQuery(workspaceId, "allowlist", IncludeRootScope: true),
            ct);
        _ = rootAllowlist.Should().ContainSingle(static r => r.Route == "/admin/settings" && r.IsRootScope);

        string cssPath = FindRepositoryFile("StreamActions.Web", "wwwroot", "css", "components.css");
        string css = await File.ReadAllTextAsync(cssPath, ct);
        _ = css.Should().Contain(".sa-diff-split")
            .And.Contain(".sa-diff-pane")
            .And.Contain(".sa-help-drawer")
            .And.Contain("@media (max-width: 1023px)")
            .And.Contain("@media (max-width: 767px)");
    }

    #endregion

    #region AdminSettings

    /// <summary>
    /// Verifies that <see cref="AdminSettings"/> persists appearance defaults, broadcast publish/clear,
    /// global ClearScript memory limits, and CRUD + exact-match validation on <see cref="ExternalHttpAllowlistEntry"/>
    /// with zero inline <c>style=</c> attributes.
    /// </summary>
    [Fact]
    [Trait("Member", "AdminSettings")]
    public async Task AdminSettings_SavesDefaultsBroadcastClearScriptCapsAndAllowlistCrud_WithValidationAndZeroInlineStyles()
    {
        Guid wsId = Guid.NewGuid();
        Workspace workspace = new()
        {
            Id = wsId,
            OwnerUserId = Guid.NewGuid(),
            Name = "CreatorHub",
            PrimaryPlatformId = "twitch",
        };
        PanelUser rootUser = new()
        {
            Id = Guid.NewGuid(),
            DisplayName = "RootOperator",
            IsRoot = true,
            IsGlobalAdmin = true,
        };

        StubInstanceSettingsService settingsService = new(new InstanceSettings
        {
            InstanceName = "StreamActions Test",
            DefaultTheme = UiThemeMode.SystemDefault,
            DefaultUiCulture = "en-US",
            MaxGlobalClearScriptRamPercent = 25,
            ClearScriptMemoryPressureHighWatermarkPercent = 85,
        });
        StubWorkspaceStore workspaceStore = new([workspace]);
        StubAllowlistService allowlistService = new();
        StubLocalizer localizer = new(["en-US", "es-ES", "ja-JP"]);

        using BunitContext context = new();
        _ = context.AddAuthorization().SetAuthorized("RootOperator").SetPolicies(AuthClaims.RootOrGlobalAdminPolicy);
        _ = context.Services.AddSingleton<AuthenticationStateProvider>(
            new StubAuthStateProvider(AuthClaims.BuildClaimsPrincipal(rootUser)));
        _ = context.Services.AddSingleton<IMfaPolicyService>(
            new StubMfaPolicyService(new EffectiveMfaPolicy(
                MfaMethodAvailability.Allowed,
                MfaMethodAvailability.Allowed,
                PanelLoginMfaRequirement.Optional,
                StepUpSudoPolicy.Optional)));
        _ = context.Services.AddSingleton<IInstanceSettingsService>(settingsService);
        _ = context.Services.AddSingleton<IWorkspaceStore>(workspaceStore);
        _ = context.Services.AddSingleton<IExternalHttpAllowlistService>(allowlistService);
        _ = context.Services.AddSingleton<IStreamActionsLocalizer>(localizer);
        _ = context.Services.AddSingleton(TimeProvider.System);

        IRenderedComponent<AdminSettings> component = context.Render<AdminSettings>();

        component.WaitForAssertion(() =>
        {
            _ = component.Find("[data-admin-appearance-section='true']").Should().NotBeNull();
            _ = component.FindAll("[style]").Should().BeEmpty();
        }, BunitInteractionExtensions.DefaultWaitTimeout);

        // 1. Appearance & Defaults.
        await component.ChangeElementAsync("[data-admin-default-theme='true']", nameof(UiThemeMode.Dark));
        await component.ChangeElementAsync("[data-admin-default-culture='true']", "ja-JP");
        await component.ClickElementAsync("[data-admin-save-appearance='true']");

        _ = settingsService.Current.DefaultTheme.Should().Be(UiThemeMode.Dark);
        _ = settingsService.Current.DefaultUiCulture.Should().Be("ja-JP");

        // 2. Broadcast publish and clear.
        await component.ChangeElementAsync("[data-admin-broadcast-message='true']", "Maintenance window starting soon.");
        await component.ChangeElementAsync("[data-admin-broadcast-severity='true']", nameof(InstanceBroadcastSeverity.Critical));
        await component.ChangeElementAsync("[data-admin-broadcast-expiry='true']", "2026-12-31T23:59");
        await component.ClickElementAsync("[data-admin-publish-broadcast='true']");

        _ = settingsService.Current.BroadcastMessage.Should().Be("Maintenance window starting soon.");
        _ = settingsService.Current.BroadcastSeverity.Should().Be(InstanceBroadcastSeverity.Critical);
        _ = settingsService.Current.BroadcastExpiresAtUtc.Should().Be(new DateTimeOffset(2026, 12, 31, 23, 59, 0, TimeSpan.Zero));

        await component.ClickElementAsync("[data-admin-clear-broadcast='true']");
        _ = settingsService.Current.BroadcastMessage.Should().BeNull();
        _ = settingsService.Current.BroadcastSeverity.Should().Be(InstanceBroadcastSeverity.Info);
        _ = settingsService.Current.BroadcastExpiresAtUtc.Should().BeNull();

        // 3. Global ClearScript memory limits.
        await component.InvokeAsync(() =>
            component.Find("[data-admin-clearscript-ram-mib='true']").InputAsync(new ChangeEventArgs { Value = "256" }));
        _ = component.Find("[data-admin-clearscript-bytes-preview='true']").TextContent
            .Should().Contain("268,435,456 bytes");

        await component.ChangeElementAsync("[data-admin-clearscript-ram-percent='true']", "40");
        await component.ChangeElementAsync("[data-admin-clearscript-pressure-percent='true']", "90");
        await component.ClickElementAsync("[data-admin-save-clearscript='true']");

        _ = settingsService.Current.MaxGlobalClearScriptRamBytes.Should().Be(256L * 1024L * 1024L);
        _ = settingsService.Current.MaxGlobalClearScriptRamPercent.Should().Be(40);
        _ = settingsService.Current.ClearScriptMemoryPressureHighWatermarkPercent.Should().Be(90);

        // 4. Allowlist validation rejects wildcards and path traversal.
        await component.ChangeElementAsync("[data-allowlist-label='true']", "Bad Wildcard Rule");
        await component.ChangeElementAsync("[data-allowlist-scheme='true']", "https");
        await component.ChangeElementAsync("[data-allowlist-authority='true']", "*.internal.local:8443");
        await component.ChangeElementAsync("[data-allowlist-path='true']", "/hooks/test");
        await component.ClickElementAsync("[data-allowlist-save='true']");

        _ = component.Find("[data-allowlist-validation-error='true']").TextContent.Should().Contain("wildcards");
        _ = allowlistService.Entries.Should().BeEmpty();

        await component.ChangeElementAsync("[data-allowlist-authority='true']", "192.168.1.50:8080");
        await component.ChangeElementAsync("[data-allowlist-path='true']", "/hooks/../secret");
        await component.ClickElementAsync("[data-allowlist-save='true']");

        _ = component.Find("[data-allowlist-validation-error='true']").TextContent.Should().Contain("traversal");
        _ = allowlistService.Entries.Should().BeEmpty();

        // 5. Allowlist valid Create, Edit, and Delete.
        await component.ChangeElementAsync("[data-allowlist-label='true']", "OBS Webhook");
        await component.ChangeElementAsync("[data-allowlist-scheme='true']", "http");
        await component.ChangeElementAsync("[data-allowlist-authority='true']", "192.168.1.50:8080");
        await component.ChangeElementAsync("[data-allowlist-path='true']", "/hooks/notify");
        await component.ChangeElementAsync($"[data-allowlist-workspace='{wsId:D}']", true);
        await component.ChangeElementAsync("[data-allowlist-allow-secrets='true']", true);
        await component.ChangeElementAsync("[data-allowlist-enabled='true']", true);
        await component.ClickElementAsync("[data-allowlist-save='true']");

        _ = allowlistService.Entries.Should().ContainSingle();
        ExternalHttpAllowlistEntry created = allowlistService.Entries.Values.Single();
        _ = created.Scheme.Should().Be("http");
        _ = created.Authority.Should().Be("192.168.1.50:8080");
        _ = created.AbsolutePath.Should().Be("/hooks/notify");
        _ = created.AllowSecrets.Should().BeTrue();
        _ = created.IsEnabled.Should().BeTrue();
        _ = ExternalHttpAllowlistValidator.ParseWorkspaceIds(created.AuthorizedWorkspaceIdsJson).Should().Contain(wsId);

        component.WaitForAssertion(() =>
        {
            IElement row = component.Find($"[data-allowlist-row='{created.Id:D}']");
            _ = row.TextContent.Should().Contain("OBS Webhook")
                .And.Contain("http://192.168.1.50:8080/hooks/notify")
                .And.Contain("CreatorHub");
            _ = component.FindAll("[style]").Should().BeEmpty();
        }, BunitInteractionExtensions.DefaultWaitTimeout);

        await component.ClickElementAsync($"[data-allowlist-edit='{created.Id:D}']");
        await component.ChangeElementAsync("[data-allowlist-label='true']", "OBS Webhook V2");
        await component.ClickElementAsync("[data-allowlist-save='true']");

        _ = allowlistService.Entries[created.Id].Label.Should().Be("OBS Webhook V2");

        await component.ClickElementAsync($"[data-allowlist-delete='{created.Id:D}']");
        _ = allowlistService.Entries.Should().BeEmpty();
    }

    /// <summary>
    /// Verifies that Root operators see the read-only NIST IR 8547 Cryptographic Posture card with PQC badges,
    /// key-ring protection mode, payload cipher, runtime/OS metadata, and active warnings, with zero inline styles.
    /// </summary>
    [Fact]
    [Trait("Member", "AdminSettings")]
    public void AdminSettings_WhenRootAndCryptoPostureRegistered_RendersPostureCardBadgesAndWarnings()
    {
        PanelUser rootUser = new()
        {
            Id = Guid.NewGuid(),
            DisplayName = "RootOperator",
            IsRoot = true,
            IsGlobalAdmin = true,
        };

        CryptoPostureReport report = new(
            MlKemSupported: true,
            MlDsaSupported: false,
            CompositeMlDsaSupported: false,
            SlhDsaSupported: false,
            KeyRingProtectionMode: DataProtectionKeyProtectionMode.LegacyX509Certificate,
            DataProtectionPayloadAlgorithm: "AES-256-CBC + HMAC-SHA256",
            RuntimeDescription: ".NET 10.0.0",
            OsDescription: "Linux 6.8",
            Warnings:
            [
                "Native OS post-quantum primitives unavailable; automatic classical fallback is active.",
                "Legacy X.509 certificate wrapping is deprecated under NIST IR 8547.",
            ]);

        using BunitContext context = new();
        _ = context.AddAuthorization().SetAuthorized("RootOperator").SetPolicies(AuthClaims.RootOrGlobalAdminPolicy);
        _ = context.Services.AddSingleton<AuthenticationStateProvider>(
            new StubAuthStateProvider(AuthClaims.BuildClaimsPrincipal(rootUser)));
        _ = context.Services.AddSingleton<IMfaPolicyService>(
            new StubMfaPolicyService(new EffectiveMfaPolicy(
                MfaMethodAvailability.Allowed,
                MfaMethodAvailability.Allowed,
                PanelLoginMfaRequirement.Optional,
                StepUpSudoPolicy.Optional)));
        _ = context.Services.AddSingleton<IInstanceSettingsService>(new StubInstanceSettingsService(new InstanceSettings()));
        _ = context.Services.AddSingleton<ICryptoPostureService>(new StubCryptoPostureService(report));
        _ = context.Services.AddSingleton(TimeProvider.System);

        IRenderedComponent<AdminSettings> component = context.Render<AdminSettings>();

        component.WaitForAssertion(() =>
        {
            IElement postureCard = component.Find("[data-admin-crypto-posture='true']");
            _ = postureCard.TextContent.Should().Contain("Cryptographic Posture (NIST IR 8547)");
            _ = component.Find("[data-crypto-badge-mlkem='true']").TextContent.Should().Contain("Supported");
            _ = component.Find("[data-crypto-badge-mldsa='true']").TextContent.Should().Contain("Classical Fallback");
            _ = component.Find("[data-crypto-badge-composite-mldsa='true']").TextContent.Should().Contain("Unavailable");
            _ = component.Find("[data-crypto-badge-slhdsa='true']").TextContent.Should().Contain("Unavailable");
            _ = component.Find("[data-crypto-keyring-mode='true']").TextContent.Should().Contain("Legacy X.509 Certificate");
            _ = component.Find("[data-crypto-payload-cipher='true']").TextContent.Should().Contain("AES-256-CBC + HMAC-SHA256");
            _ = component.Find("[data-crypto-runtime-os='true']").TextContent.Should().Contain(".NET 10.0.0").And.Contain("Linux 6.8");
            _ = component.Find("[data-crypto-posture-warnings='true']").TextContent
                .Should().Contain("classical fallback")
                .And.Contain("NIST IR 8547");
            _ = component.FindAll("[style]").Should().BeEmpty();
        }, BunitInteractionExtensions.DefaultWaitTimeout);
    }

    /// <summary>
    /// Verifies that non-Root GlobalAdmin operators do not see the Root-only Cryptographic Posture card.
    /// </summary>
    [Fact]
    [Trait("Member", "AdminSettings")]
    public void AdminSettings_WhenNonRootGlobalAdmin_HidesCryptoPostureCard()
    {
        PanelUser globalAdmin = new()
        {
            Id = Guid.NewGuid(),
            DisplayName = "GlobalAdminOperator",
            IsRoot = false,
            IsGlobalAdmin = true,
        };

        CryptoPostureReport report = new(
            MlKemSupported: true,
            MlDsaSupported: true,
            CompositeMlDsaSupported: false,
            SlhDsaSupported: false,
            KeyRingProtectionMode: DataProtectionKeyProtectionMode.Aes256GcmRootKey,
            DataProtectionPayloadAlgorithm: "AES-256-CBC + HMAC-SHA256",
            RuntimeDescription: ".NET 10.0.0",
            OsDescription: "Linux 6.8",
            Warnings: []);

        using BunitContext context = new();
        _ = context.AddAuthorization().SetAuthorized("GlobalAdminOperator").SetPolicies(AuthClaims.RootOrGlobalAdminPolicy);
        _ = context.Services.AddSingleton<AuthenticationStateProvider>(
            new StubAuthStateProvider(AuthClaims.BuildClaimsPrincipal(globalAdmin)));
        _ = context.Services.AddSingleton<IMfaPolicyService>(
            new StubMfaPolicyService(new EffectiveMfaPolicy(
                MfaMethodAvailability.Allowed,
                MfaMethodAvailability.Allowed,
                PanelLoginMfaRequirement.Optional,
                StepUpSudoPolicy.Optional)));
        _ = context.Services.AddSingleton<IInstanceSettingsService>(new StubInstanceSettingsService(new InstanceSettings()));
        _ = context.Services.AddSingleton<ICryptoPostureService>(new StubCryptoPostureService(report));
        _ = context.Services.AddSingleton(TimeProvider.System);

        IRenderedComponent<AdminSettings> component = context.Render<AdminSettings>();

        component.WaitForAssertion(() =>
        {
            _ = component.Find("[data-admin-appearance-section='true']").Should().NotBeNull();
            _ = component.FindAll("[data-admin-crypto-posture='true']").Should().BeEmpty();
        }, BunitInteractionExtensions.DefaultWaitTimeout);
    }

    /// <summary>
    /// Verifies that Root operators see the Root Key Management UI matching the active protection mode:
    /// Backup Root Key (<c>.sarootkey</c>) is rendered ONLY when <see cref="IRootKeyManagementService.CanBackupRootKey"/>
    /// is <see langword="true"/> (DPAPI mode), Restore and Rotate work with accessible feedback and live posture refresh,
    /// and non-Root GlobalAdmin operators never see Cryptographic Posture or Root Key controls.
    /// </summary>
    [Fact]
    [Trait("Member", "AdminSettings")]
    public async Task AdminSettings_WhenRootAndRootKeyManagementRegistered_EnforcesDpapiOnlyBackupAndSupportsRestoreAndRotate()
    {
        PanelUser rootUser = new()
        {
            Id = Guid.NewGuid(),
            DisplayName = "RootOperator",
            IsRoot = true,
            IsGlobalAdmin = true,
        };
        PanelUser globalAdmin = new()
        {
            Id = Guid.NewGuid(),
            DisplayName = "GlobalAdminOperator",
            IsRoot = false,
            IsGlobalAdmin = true,
        };

        string currentFingerprint = new('a', 64);
        StubRootKeyManagementService portableService = new(canBackup: false, () => currentFingerprint, v => currentFingerprint = v);
        StubCryptoPostureService portablePosture = new(() => new CryptoPostureReport(
            MlKemSupported: true,
            MlDsaSupported: true,
            CompositeMlDsaSupported: false,
            SlhDsaSupported: false,
            KeyRingProtectionMode: DataProtectionKeyProtectionMode.Aes256GcmRootKey,
            DataProtectionPayloadAlgorithm: "AES-256-CBC + HMAC-SHA256",
            RuntimeDescription: ".NET 10.0.0",
            OsDescription: "Linux 6.8",
            Warnings: [],
            RootKeyFingerprint: currentFingerprint));

        // 1. Portable mode: Backup form MUST be hidden, while Restore & Rotate render and function.
        using (BunitContext portableContext = new())
        {
            _ = portableContext.AddAuthorization().SetAuthorized("RootOperator").SetPolicies(AuthClaims.RootOrGlobalAdminPolicy);
            _ = portableContext.Services.AddSingleton<AuthenticationStateProvider>(
                new StubAuthStateProvider(AuthClaims.BuildClaimsPrincipal(rootUser)));
            _ = portableContext.Services.AddSingleton<IMfaPolicyService>(
                new StubMfaPolicyService(new EffectiveMfaPolicy(
                    MfaMethodAvailability.Allowed,
                    MfaMethodAvailability.Allowed,
                    PanelLoginMfaRequirement.Optional,
                    StepUpSudoPolicy.Optional)));
            _ = portableContext.Services.AddSingleton<IInstanceSettingsService>(new StubInstanceSettingsService(new InstanceSettings()));
            _ = portableContext.Services.AddSingleton<ICryptoPostureService>(portablePosture);
            _ = portableContext.Services.AddSingleton<IRootKeyManagementService>(portableService);
            _ = portableContext.Services.AddSingleton<AntiforgeryStateProvider>(new StubAntiforgeryStateProvider());
            _ = portableContext.Services.AddSingleton(TimeProvider.System);

            IRenderedComponent<AdminSettings> portableComponent = portableContext.Render<AdminSettings>();

            portableComponent.WaitForAssertion(() =>
            {
                _ = portableComponent.Find("[data-admin-rootkey-management='true']").Should().NotBeNull();
                _ = portableComponent.FindAll("[data-rootkey-backup-form='true']").Should().BeEmpty();
                _ = portableComponent.Find("[data-rootkey-restore-form='true']").Should().NotBeNull();
                _ = portableComponent.Find("[data-rootkey-rotate-form='true']").Should().NotBeNull();
                _ = portableComponent.Find("[data-crypto-rootkey-fingerprint='true']").TextContent.Should().Contain(currentFingerprint);
                _ = portableComponent.FindAll("[style]").Should().BeEmpty();
            }, BunitInteractionExtensions.DefaultWaitTimeout);

            byte[] sampleBundle = Encoding.UTF8.GetBytes("{\"schemaVersion\":1}");
            IRenderedComponent<InputFile> inputFile = portableComponent.FindComponent<InputFile>();
            await portableComponent.InvokeAsync(() => inputFile.UploadFiles(
                InputFileContent.CreateFromBinary(sampleBundle, "backup.sarootkey", contentType: "application/json")));

            // Wrong passphrase triggers accessible alert feedback.
            await portableComponent.ChangeElementAsync("[data-rootkey-restore-passphrase='true']", "wrong-passphrase");
            await portableComponent.ClickElementAsync("[data-rootkey-restore-submit='true']");

            portableComponent.WaitForAssertion(() =>
            {
                IElement errorBanner = portableComponent.Find("[data-rootkey-restore-error='true']");
                _ = errorBanner.GetAttribute("role").Should().Be("alert");
                _ = errorBanner.TextContent.Should().Contain("Invalid passphrase");
            }, BunitInteractionExtensions.DefaultWaitTimeout);

            // Valid passphrase restores bundle and renders accessible status banner with restart note.
            await portableComponent.ChangeElementAsync("[data-rootkey-restore-passphrase='true']", "correct-horse-1234");
            await portableComponent.ClickElementAsync("[data-rootkey-restore-submit='true']");

            portableComponent.WaitForAssertion(() =>
            {
                IElement statusBanner = portableComponent.Find("[data-rootkey-restore-status='true']");
                _ = statusBanner.GetAttribute("role").Should().Be("status");
                _ = statusBanner.TextContent.Should().Contain("Restored Data Protection root key")
                    .And.Contain("Restart the daemon");
            }, BunitInteractionExtensions.DefaultWaitTimeout);

            _ = portableService.RestoreCalls.Should().ContainSingle(static c => c.Passphrase == "correct-horse-1234");

            // Rotate root key requires confirmation checkbox, invokes RotateRootKeyAsync, and updates posture fingerprint.
            await portableComponent.ChangeElementAsync("[data-rootkey-rotate-confirm='true']", true);
            await portableComponent.ClickElementAsync("[data-rootkey-rotate-submit='true']");

            portableComponent.WaitForAssertion(() =>
            {
                IElement rotateBanner = portableComponent.Find("[data-rootkey-rotate-status='true']");
                _ = rotateBanner.GetAttribute("role").Should().Be("status");
                _ = rotateBanner.TextContent.Should().Contain("Rotated Data Protection root key")
                    .And.Contain("re-encrypted 2 key(s)");
                _ = portableComponent.Find("[data-crypto-rootkey-fingerprint='true']").TextContent.Should().Contain(new string('b', 64));
            }, BunitInteractionExtensions.DefaultWaitTimeout);
        }

        // 2. DPAPI mode: Backup form IS rendered alongside DPAPI backup badge.
        string dpapiFingerprint = new('c', 64);
        StubRootKeyManagementService dpapiService = new(canBackup: true, () => dpapiFingerprint, v => dpapiFingerprint = v);
        StubCryptoPostureService dpapiPosture = new(() => new CryptoPostureReport(
            MlKemSupported: true,
            MlDsaSupported: true,
            CompositeMlDsaSupported: false,
            SlhDsaSupported: false,
            KeyRingProtectionMode: DataProtectionKeyProtectionMode.WindowsDpapi,
            DataProtectionPayloadAlgorithm: "AES-256-CBC + HMAC-SHA256",
            RuntimeDescription: ".NET 10.0.0",
            OsDescription: "Windows 11",
            Warnings: [],
            RootKeyFingerprint: dpapiFingerprint));

        using (BunitContext dpapiContext = new())
        {
            _ = dpapiContext.AddAuthorization().SetAuthorized("RootOperator").SetPolicies(AuthClaims.RootOrGlobalAdminPolicy);
            _ = dpapiContext.Services.AddSingleton<AuthenticationStateProvider>(
                new StubAuthStateProvider(AuthClaims.BuildClaimsPrincipal(rootUser)));
            _ = dpapiContext.Services.AddSingleton<IMfaPolicyService>(
                new StubMfaPolicyService(new EffectiveMfaPolicy(
                    MfaMethodAvailability.Allowed,
                    MfaMethodAvailability.Allowed,
                    PanelLoginMfaRequirement.Optional,
                    StepUpSudoPolicy.Optional)));
            _ = dpapiContext.Services.AddSingleton<IInstanceSettingsService>(new StubInstanceSettingsService(new InstanceSettings()));
            _ = dpapiContext.Services.AddSingleton<ICryptoPostureService>(dpapiPosture);
            _ = dpapiContext.Services.AddSingleton<IRootKeyManagementService>(dpapiService);
            _ = dpapiContext.Services.AddSingleton<AntiforgeryStateProvider>(new StubAntiforgeryStateProvider());
            _ = dpapiContext.Services.AddSingleton(TimeProvider.System);

            IRenderedComponent<AdminSettings> dpapiComponent = dpapiContext.Render<AdminSettings>();
            dpapiComponent.WaitForAssertion(() =>
            {
                _ = dpapiComponent.Find("[data-rootkey-backup-form='true']").GetAttribute("action").Should().Be("/admin/rootkey/backup");
                _ = dpapiComponent.Find("[data-rootkey-backup-passphrase='true']").GetAttribute("minlength").Should().Be("12");
                _ = dpapiComponent.Find("[data-crypto-dpapi-backup-status='true']").TextContent.Should().Contain("Backup Needed");
            }, BunitInteractionExtensions.DefaultWaitTimeout);
        }

        // 3. Non-Root GlobalAdmin must not see the root key management section.
        using BunitContext adminContext = new();
        _ = adminContext.AddAuthorization().SetAuthorized("GlobalAdminOperator").SetPolicies(AuthClaims.RootOrGlobalAdminPolicy);
        _ = adminContext.Services.AddSingleton<AuthenticationStateProvider>(
            new StubAuthStateProvider(AuthClaims.BuildClaimsPrincipal(globalAdmin)));
        _ = adminContext.Services.AddSingleton<IMfaPolicyService>(
            new StubMfaPolicyService(new EffectiveMfaPolicy(
                MfaMethodAvailability.Allowed,
                MfaMethodAvailability.Allowed,
                PanelLoginMfaRequirement.Optional,
                StepUpSudoPolicy.Optional)));
        _ = adminContext.Services.AddSingleton<IInstanceSettingsService>(new StubInstanceSettingsService(new InstanceSettings()));
        _ = adminContext.Services.AddSingleton<IRootKeyManagementService>(dpapiService);
        _ = adminContext.Services.AddSingleton<AntiforgeryStateProvider>(new StubAntiforgeryStateProvider());
        _ = adminContext.Services.AddSingleton(TimeProvider.System);

        IRenderedComponent<AdminSettings> adminComponent = adminContext.Render<AdminSettings>();
        adminComponent.WaitForAssertion(() =>
        {
            _ = adminComponent.Find("[data-admin-appearance-section='true']").Should().NotBeNull();
            _ = adminComponent.FindAll("[data-admin-rootkey-management='true']").Should().BeEmpty();
        }, BunitInteractionExtensions.DefaultWaitTimeout);
    }

    /// <summary>
    /// Verifies that Root operators see and save Distributed Ingress &amp; Platform Sharding settings
    /// with HTTPS validation on <see cref="InstanceSettings.PublicWebhookBaseUrl"/> and zero inline styles,
    /// while non-Root GlobalAdmin operators do not see the section.
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous test execution.</returns>
    [Fact]
    [Trait("Member", "AdminSettings")]
    public async Task AdminSettings_DistributedShardingSection_ValidatesHttpsSavesForRootAndHidesFromNonRoot()
    {
        PanelUser rootUser = new()
        {
            Id = Guid.NewGuid(),
            DisplayName = "RootOperator",
            IsRoot = true,
            IsGlobalAdmin = true,
        };
        PanelUser globalAdmin = new()
        {
            Id = Guid.NewGuid(),
            DisplayName = "GlobalAdminOperator",
            IsRoot = false,
            IsGlobalAdmin = true,
        };

        StubInstanceSettingsService settingsService = new(new InstanceSettings
        {
            PublicWebhookBaseUrl = null,
            PlatformShardingWorkspaceThreshold = 2,
            TwitchEventSubTransportMode = "Auto",
        });

        using (BunitContext rootContext = new())
        {
            _ = rootContext.AddAuthorization().SetAuthorized("RootOperator").SetPolicies(AuthClaims.RootOrGlobalAdminPolicy);
            _ = rootContext.Services.AddSingleton<AuthenticationStateProvider>(
                new StubAuthStateProvider(AuthClaims.BuildClaimsPrincipal(rootUser)));
            _ = rootContext.Services.AddSingleton<IMfaPolicyService>(
                new StubMfaPolicyService(new EffectiveMfaPolicy(
                    MfaMethodAvailability.Allowed,
                    MfaMethodAvailability.Allowed,
                    PanelLoginMfaRequirement.Optional,
                    StepUpSudoPolicy.Optional)));
            _ = rootContext.Services.AddSingleton<IInstanceSettingsService>(settingsService);
            _ = rootContext.Services.AddSingleton(TimeProvider.System);

            IRenderedComponent<AdminSettings> component = rootContext.Render<AdminSettings>();
            component.WaitForAssertion(() =>
            {
                _ = component.Find("[data-admin-sharding-section='true']").Should().NotBeNull();
                _ = component.Find("[data-admin-sharding-proxy-preview='true']").TextContent
                    .Should().Contain("/webhooks/* -> Source")
                    .And.Contain("/* -> Web");
                _ = component.FindAll("[style]").Should().BeEmpty();
            }, BunitInteractionExtensions.DefaultWaitTimeout);

            // Reject non-HTTPS URL with accessible alert and without persisting.
            await component.ChangeElementAsync("[data-admin-webhook-base-url='true']", "http://hooks.example.com");
            await component.ClickElementAsync("[data-admin-save-sharding='true']");

            component.WaitForAssertion(() =>
            {
                IElement errorBanner = component.Find("[data-admin-sharding-validation-error='true']");
                _ = errorBanner.GetAttribute("role").Should().Be("alert");
                _ = errorBanner.TextContent.Should().Contain("https://");
            }, BunitInteractionExtensions.DefaultWaitTimeout);
            _ = settingsService.Current.PublicWebhookBaseUrl.Should().BeNull();

            // Save valid HTTPS URL, threshold, and transport override.
            await component.ChangeElementAsync("[data-admin-webhook-base-url='true']", "https://hooks.example.com/");
            await component.ChangeElementAsync("[data-admin-sharding-threshold='true']", "5");
            await component.ChangeElementAsync("[data-admin-twitch-transport='true']", "ConduitWebhook");
            await component.ClickElementAsync("[data-admin-save-sharding='true']");

            _ = settingsService.Current.PublicWebhookBaseUrl.Should().Be("https://hooks.example.com");
            _ = settingsService.Current.PlatformShardingWorkspaceThreshold.Should().Be(5);
            _ = settingsService.Current.TwitchEventSubTransportMode.Should().Be("ConduitWebhook");
            _ = component.FindAll("[data-admin-sharding-validation-error='true']").Should().BeEmpty();

            // Blank URL clears/disables webhook callbacks.
            await component.ChangeElementAsync("[data-admin-webhook-base-url='true']", "   ");
            await component.ClickElementAsync("[data-admin-save-sharding='true']");
            _ = settingsService.Current.PublicWebhookBaseUrl.Should().BeNull();
        }

        using BunitContext adminContext = new();
        _ = adminContext.AddAuthorization().SetAuthorized("GlobalAdminOperator").SetPolicies(AuthClaims.RootOrGlobalAdminPolicy);
        _ = adminContext.Services.AddSingleton<AuthenticationStateProvider>(
            new StubAuthStateProvider(AuthClaims.BuildClaimsPrincipal(globalAdmin)));
        _ = adminContext.Services.AddSingleton<IMfaPolicyService>(
            new StubMfaPolicyService(new EffectiveMfaPolicy(
                MfaMethodAvailability.Allowed,
                MfaMethodAvailability.Allowed,
                PanelLoginMfaRequirement.Optional,
                StepUpSudoPolicy.Optional)));
        _ = adminContext.Services.AddSingleton<IInstanceSettingsService>(settingsService);
        _ = adminContext.Services.AddSingleton(TimeProvider.System);

        IRenderedComponent<AdminSettings> nonRootComponent = adminContext.Render<AdminSettings>();
        nonRootComponent.WaitForAssertion(() =>
        {
            _ = nonRootComponent.Find("[data-admin-appearance-section='true']").Should().NotBeNull();
            _ = nonRootComponent.FindAll("[data-admin-sharding-section='true']").Should().BeEmpty();
        }, BunitInteractionExtensions.DefaultWaitTimeout);
    }

    #endregion

    #region GlobalPermissionsQuotas

    /// <summary>
    /// Verifies that <see cref="GlobalPermissions"/> displays Default Baseline Tier-1 quotas in View mode
    /// and stages/persists all 4 <see cref="WorkspaceResourceQuotas"/> fields via
    /// <see cref="IPermissionStore.UpsertGroupAsync"/> in Edit mode with zero inline styles.
    /// </summary>
    [Fact]
    [Trait("Member", "GlobalPermissions")]
    public async Task GlobalPermissions_Tier1ResourceQuotas_DisplaysBaselineAndPersistsAllFourQuotaFields()
    {
        Guid wsId = Guid.NewGuid();
        Guid planId = Guid.NewGuid();
        Workspace workspace = new()
        {
            Id = wsId,
            OwnerUserId = Guid.NewGuid(),
            Name = "Partner Stream",
            PrimaryPlatformId = "twitch",
        };

        StubPermissionStore permStore = new();
        permStore.GlobalGroups[planId] = new PermissionGroup
        {
            Id = planId,
            WorkspaceId = null,
            Name = "Creator Pro Plan",
        };

        using BunitContext context = new();
        _ = context.AddAuthorization().SetAuthorized("RootOperator").SetPolicies(AuthClaims.RootOrGlobalAdminPolicy);
        _ = context.Services.AddSingleton<IWorkspaceStore>(new StubWorkspaceStore([workspace]));
        _ = context.Services.AddSingleton<IPermissionStore>(permStore);
        _ = context.Services.AddSingleton<IPermissionRegistry>(new PermissionRegistry());
        _ = context.Services.AddSingleton<IPermissionService>(new StubPermissionService());
        _ = context.Services.AddSingleton<IEventBus>(new StubEventBus());

        IRenderedComponent<GlobalPermissions> component = context.Render<GlobalPermissions>();

        component.WaitForAssertion(() =>
            _ = component.FindAll($"[data-group-view='{planId}']").Should().ContainSingle(),
            BunitInteractionExtensions.DefaultWaitTimeout);

        // View mode shows Default Baseline values before customization.
        await component.ClickElementAsync($"[data-group-view='{planId}']");
        component.WaitForAssertion(() =>
        {
            _ = component.Find("[data-tier1-quotas-card='true']").Should().NotBeNull();
            _ = component.Find("[data-quota-view-base-ram='true']").TextContent.Should().Contain("Default Baseline (16 MiB)");
            _ = component.Find("[data-quota-view-burst-ram='true']").TextContent.Should().Contain("Default Baseline (8 MiB)");
            _ = component.Find("[data-quota-view-max-blocks='true']").TextContent.Should().Contain("Default Baseline (25 blocks)");
            _ = component.Find("[data-quota-view-max-runtime='true']").TextContent.Should().Contain("Default Baseline (15 s)");
            _ = component.FindAll("[style]").Should().BeEmpty();
        }, BunitInteractionExtensions.DefaultWaitTimeout);

        // Edit mode edits all 4 Tier-1 resource quota fields and saves via UpsertGroupAsync.
        await component.ClickElementAsync("[data-enter-edit-mode='true']");
        component.WaitForAssertion(() =>
            _ = component.Find("#quota-base-ram-mib").Should().NotBeNull(),
            BunitInteractionExtensions.DefaultWaitTimeout);

        await component.ChangeElementAsync("#quota-base-ram-mib", "32");
        await component.ChangeElementAsync("#quota-burst-ram-mib", "16");
        await component.ChangeElementAsync("#quota-max-blocks", "40");
        await component.ChangeElementAsync("#quota-max-runtime-sec", "30");

        component.WaitForAssertion(() =>
        {
            _ = component.Find("[data-unsaved-changes-count]").GetAttribute("data-unsaved-changes-count").Should().Be("4");
            _ = component.Find("[data-save-permissions='true']").HasAttribute("disabled").Should().BeFalse();
            _ = component.FindAll("[style]").Should().BeEmpty();
        }, BunitInteractionExtensions.DefaultWaitTimeout);

        await component.ClickElementAsync("[data-save-permissions='true']");

        PermissionGroup savedGroup = permStore.GlobalGroups[planId];
        _ = savedGroup.MaxClearScriptTotalRamBytes.Should().Be(32L * 1024L * 1024L);
        _ = savedGroup.MaxClearScriptBurstRamBytes.Should().Be(16L * 1024L * 1024L);
        _ = savedGroup.MaxActionBlocksPerFlow.Should().Be(40);
        _ = savedGroup.MaxActionBlockFlowRuntimeSeconds.Should().Be(30);
        _ = permStore.UpsertGroupCallCount.Should().Be(1);

        // Switch back to View mode and verify customized quota display.
        await component.ClickElementAsync("[data-switch-to-view-mode='true']");
        component.WaitForAssertion(() =>
        {
            _ = component.Find("[data-quota-view-base-ram='true']").TextContent.Should().Contain("32 MiB");
            _ = component.Find("[data-quota-view-burst-ram='true']").TextContent.Should().Contain("16 MiB");
            _ = component.Find("[data-quota-view-max-blocks='true']").TextContent.Should().Contain("40 blocks");
            _ = component.Find("[data-quota-view-max-runtime='true']").TextContent.Should().Contain("30 s");
        }, BunitInteractionExtensions.DefaultWaitTimeout);
    }

    #endregion

    #region WorkspaceSettings

    /// <summary>
    /// Verifies that <see cref="WorkspaceSettings"/> persists general and public portal workspace fields
    /// and manages write-only <c>$secret.NAME</c> secrets via <see cref="ISecretVault"/> without ever
    /// decrypting or exposing secret plaintext in DOM or circuit state.
    /// </summary>
    [Fact]
    [Trait("Member", "WorkspaceSettings")]
    public async Task WorkspaceSettings_SavesGeneralSettingsAndManagesWriteOnlySecrets_WithoutLeakingPlaintext()
    {
        Guid ownerId = Guid.NewGuid();
        Guid wsId = Guid.NewGuid();
        Workspace workspace = new()
        {
            Id = wsId,
            OwnerUserId = ownerId,
            Name = "Original Studio",
            Slug = "original-studio",
            PrimaryPlatformId = "twitch",
            BotCulture = "en-US",
            TimeZoneId = "UTC",
            AllowAnonymousPublicPages = true,
            AllowViewerLogin = true,
        };
        PanelUser owner = new() { Id = ownerId, DisplayName = "StreamerOwner" };
        AccessibleWorkspace accessible = new(workspace, IsOwner: true, Platforms: [], AuthStatus: WorkspaceSessionAuthStatus.Ready);

        StubWorkspaceStore workspaceStore = new([workspace]);
        StubSecretVault secretVault = new();
        secretVault.SeedSecret(
            wsId,
            "existing_token",
            "do-not-ever-leak-existing-secret",
            ["api.example.com"],
            DateTimeOffset.UtcNow.AddDays(-1));

        using BunitContext context = new();
        _ = context.AddAuthorization().SetAuthorized("StreamerOwner").SetPolicies(AuthClaims.PanelAuthenticatedPolicy);
        _ = context.Services.AddSingleton<AuthenticationStateProvider>(
            new StubAuthStateProvider(AuthClaims.BuildClaimsPrincipal(owner)));
        _ = context.Services.AddSingleton<IWorkspaceSessionContext>(new StubWorkspaceSessionContext(accessible));
        _ = context.Services.AddSingleton<IWorkspaceStore>(workspaceStore);
        _ = context.Services.AddSingleton<ISecretVault>(secretVault);
        _ = context.Services.AddSingleton<IStreamActionsLocalizer>(new StubLocalizer(["en-US", "es-ES"]));
        _ = context.Services.AddSingleton<IPermissionService>(new StubPermissionService(allowAll: true));

        IRenderedComponent<WorkspaceSettings> component = context.Render<WorkspaceSettings>();

        component.WaitForAssertion(() =>
        {
            _ = component.Find("[data-ws-general-section='true']").Should().NotBeNull();
            _ = component.Find("[data-ws-secrets-section='true']").Should().NotBeNull();
            _ = component.Find("[data-secret-masked-value='existing_token']").TextContent.Trim().Should().Be("••••••••");
            _ = component.Find("[data-secret-expired-badge='existing_token']").TextContent.Trim().Should().Be("Expired");
            _ = component.FindAll("[style]").Should().BeEmpty();
        }, BunitInteractionExtensions.DefaultWaitTimeout);

        // Must never decrypt stored secret values in the panel.
        _ = secretVault.GetSecretValueCallCount.Should().Be(0);
        _ = component.Markup.Should().NotContain("do-not-ever-leak-existing-secret");

        // 1. Update Workspace General & Public Portal settings.
        await component.ChangeElementAsync("[data-ws-settings-name='true']", "Updated Studio");
        await component.ChangeElementAsync("[data-ws-settings-bot-culture='true']", "es-ES");
        await component.ChangeElementAsync("[data-ws-settings-timezone='true']", "America/New_York");
        await component.ChangeElementAsync("[data-ws-settings-allow-anon-portal='true']", false);
        await component.ChangeElementAsync("[data-ws-settings-allow-viewer-login='true']", false);
        await component.ClickElementAsync("[data-ws-settings-save='true']");

        Workspace persistedWs = workspaceStore.Workspaces[wsId];
        _ = persistedWs.Name.Should().Be("Updated Studio");
        _ = persistedWs.BotCulture.Should().Be("es-ES");
        _ = persistedWs.TimeZoneId.Should().Be("America/New_York");
        _ = persistedWs.AllowAnonymousPublicPages.Should().BeFalse();
        _ = persistedWs.AllowViewerLogin.Should().BeFalse();

        // 2. Create a new write-only secret and ensure plaintext never appears in DOM.
        const string newPlaintext = "ultra-secret-write-only-value-987";
        await component.ChangeElementAsync("[data-secret-create-name='true']", "webhook_key");
        await component.ChangeElementAsync("[data-secret-create-value='true']", newPlaintext);
        await component.ChangeElementAsync("[data-secret-create-hosts='true']", "hooks.example.com");
        await component.ClickElementAsync("[data-secret-create-submit='true']");

        component.WaitForAssertion(() =>
        {
            _ = component.Find("[data-secret-row='webhook_key']").Should().NotBeNull();
            _ = component.Find("[data-secret-masked-value='webhook_key']").TextContent.Trim().Should().Be("••••••••");
            _ = component.FindAll("[style]").Should().BeEmpty();
        }, BunitInteractionExtensions.DefaultWaitTimeout);
        _ = secretVault.GetSecretValueCallCount.Should().Be(0);
        _ = component.Markup.Should().NotContain(newPlaintext);

        // 3. Host expansion without rotation requires broadcaster confirmation checkbox.
        await component.ClickElementAsync("[data-secret-edit='webhook_key']");
        await component.ChangeElementAsync("[data-secret-edit-hosts='true']", "*.example.com");
        await component.ClickElementAsync("[data-secret-edit-submit='true']");

        _ = component.Find("[data-ws-settings-error='true']").TextContent.Should().Contain("confirmation");

        await component.ChangeElementAsync("[data-secret-edit-confirm-expansion='true']", true);
        await component.ClickElementAsync("[data-secret-edit-submit='true']");

        _ = secretVault.LastBroadcasterConfirmed.Should().BeTrue();
        _ = component.Find("[data-secret-row='webhook_key']").TextContent.Should().Contain("*.example.com");

        // 4. Rotate secret value with new write-only plaintext.
        const string rotatedPlaintext = "rotated-secret-value-456";
        await component.ClickElementAsync("[data-secret-edit='webhook_key']");
        await component.ChangeElementAsync("[data-secret-edit-value='true']", rotatedPlaintext);
        await component.ClickElementAsync("[data-secret-edit-submit='true']");

        _ = secretVault.StoredPlaintextValues[(wsId, "webhook_key")].Should().Be(rotatedPlaintext);
        _ = component.Markup.Should().NotContain(rotatedPlaintext);

        // 5. Delete secret.
        await component.ClickElementAsync("[data-secret-delete='webhook_key']");
        _ = component.FindAll("[data-secret-row='webhook_key']").Should().BeEmpty();
    }

    #endregion

    #region HelpDrawerAndMainLayout

    /// <summary>
    /// Verifies that the <c>?</c> Help toggle in <see cref="MainLayout"/> omits <c>aria-controls</c>
    /// when collapsed, opens the context-aware <see cref="HelpDrawer"/> for the active route,
    /// updates on navigation, and dismisses cleanly on <c>Escape</c> with zero inline styles.
    /// </summary>
    [Fact]
    [Trait("Member", "HelpDrawer")]
    public async Task HelpDrawer_AndMainLayoutTrigger_OpensContextAwareHelpForRoutesAndDismissesOnEscape()
    {
        PanelUser user = new() { Id = Guid.NewGuid(), DisplayName = "Caster", IsRoot = true };

        using BunitContext context = new();
        context.JSInterop.Mode = JSRuntimeMode.Loose;
        _ = context.AddAuthorization().SetAuthorized("Caster").SetPolicies(AuthClaims.PanelAuthenticatedPolicy, AuthClaims.RootOrGlobalAdminPolicy);
        _ = context.Services.AddSingleton<AuthenticationStateProvider>(
            new StubAuthStateProvider(AuthClaims.BuildClaimsPrincipal(user)));
        _ = context.Services.AddSingleton<IInstanceSettingsService>(new StubInstanceSettingsService(new InstanceSettings()));
        _ = context.Services.AddSingleton<IWorkspaceSessionContext>(new StubWorkspaceSessionContext(null));

        NavigationManager nav = context.Services.GetRequiredService<NavigationManager>();
        nav.NavigateTo("/admin/settings");

        IRenderedComponent<MainLayout> layout = context.Render<MainLayout>();

        IElement toggle = layout.Find("[data-help-toggle='true']");
        _ = toggle.GetAttribute("aria-expanded").Should().Be("false");
        _ = toggle.HasAttribute("aria-controls").Should().BeFalse();
        _ = layout.FindAll("[data-help-drawer='true']").Should().BeEmpty();

        // Open Help drawer on /admin/settings.
        await layout.ClickElementAsync("[data-help-toggle='true']");
        layout.WaitForAssertion(() =>
        {
            IElement openedToggle = layout.Find("[data-help-toggle='true']");
            _ = openedToggle.GetAttribute("aria-expanded").Should().Be("true");
            _ = openedToggle.GetAttribute("aria-controls").Should().Be("sa-help-drawer");
            _ = layout.Find("[data-help-drawer='true']").Should().NotBeNull();
            _ = layout.Find("[data-help-topic-route='/admin/settings']").Should().NotBeNull();
            _ = layout.Find("[data-help-topic-title='true']").TextContent.Should().Contain("Instance Settings");
            _ = layout.FindAll("[style]").Should().BeEmpty();
        }, BunitInteractionExtensions.DefaultWaitTimeout);

        // Navigate to /workspace/settings -> Help drawer updates live.
        await layout.InvokeAsync(() => nav.NavigateTo("/workspace/settings"));
        layout.WaitForAssertion(() =>
        {
            _ = layout.Find("[data-help-topic-route='/workspace/settings']").Should().NotBeNull();
            _ = layout.Find("[data-help-topic-title='true']").TextContent.Should().Contain("Workspace Settings");
        }, BunitInteractionExtensions.DefaultWaitTimeout);

        // Press Escape to dismiss Help drawer cleanly.
        await layout.InvokeAsync(() =>
            layout.Find("#sa-help-drawer").KeyDownAsync(new KeyboardEventArgs { Key = "Escape" }));

        layout.WaitForAssertion(() =>
        {
            IElement closedToggle = layout.Find("[data-help-toggle='true']");
            _ = closedToggle.GetAttribute("aria-expanded").Should().Be("false");
            _ = closedToggle.HasAttribute("aria-controls").Should().BeFalse();
            _ = layout.FindAll("[data-help-drawer='true']").Should().BeEmpty();
        }, BunitInteractionExtensions.DefaultWaitTimeout);
    }

    /// <summary>
    /// Verifies that <see cref="HelpDrawer"/> resolves distinct route-specific help topics for every
    /// documented panel route and falls back to <c>general</c> for unmatched routes.
    /// </summary>
    /// <param name="route">The active route path.</param>
    /// <param name="expectedTopicKey">The expected topic route key.</param>
    [Theory]
    [InlineData("/commands", "/commands")]
    [InlineData("/action-blocks", "/action-blocks")]
    [InlineData("/scripts", "/scripts")]
    [InlineData("/permissions", "/permissions")]
    [InlineData("/admin/settings", "/admin/settings")]
    [InlineData("/workspace/settings", "/workspace/settings")]
    [InlineData("/localization", "/localization")]
    [InlineData("/datastore", "/datastore")]
    [InlineData("/audit-log", "/audit-log")]
    [InlineData("/workspace/backup", "/workspace/backup")]
    [InlineData("/unknown-page", "general")]
    [Trait("Member", "HelpDrawer")]
    public void HelpDrawer_ResolvesExpectedTopicForRoute(string route, string expectedTopicKey)
    {
        using BunitContext context = new();
        context.JSInterop.Mode = JSRuntimeMode.Loose;
        NavigationManager nav = context.Services.GetRequiredService<NavigationManager>();
        nav.NavigateTo(route);

        IRenderedComponent<HelpDrawer> drawer = context.Render<HelpDrawer>(parameters => parameters
            .Add(p => p.IsOpen, true));

        _ = drawer.Find($"[data-help-topic-route='{expectedTopicKey}']").Should().NotBeNull();
        _ = drawer.Find("[data-help-offline-badge='true']").Should().NotBeNull();
        _ = drawer.FindAll("[style]").Should().BeEmpty();
    }

    #endregion

    /// <summary>
    /// Stub <see cref="IServer"/> exposing a configurable <see cref="IFeatureCollection"/>.
    /// </summary>
    /// <param name="features">The server feature collection.</param>
    private sealed class StubServer(IFeatureCollection features) : IServer
    {
        /// <inheritdoc />
        public IFeatureCollection Features { get; } = features;

        /// <inheritdoc />
        public Task StartAsync<TContext>(IHttpApplication<TContext> application, CancellationToken cancellationToken)
            where TContext : notnull => Task.CompletedTask;

        /// <inheritdoc />
        public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        /// <inheritdoc />
        public void Dispose()
        {
        }
    }

    /// <summary>
    /// Stub <see cref="AuthenticationStateProvider"/> returning a fixed <see cref="ClaimsPrincipal"/>.
    /// </summary>
    /// <param name="principal">The claims principal.</param>
    private sealed class StubAuthStateProvider(ClaimsPrincipal principal) : AuthenticationStateProvider
    {
        /// <inheritdoc />
        public override Task<AuthenticationState> GetAuthenticationStateAsync() =>
            Task.FromResult(new AuthenticationState(principal));
    }

    /// <summary>
    /// Stub <see cref="IInstanceSettingsService"/> storing settings in memory.
    /// </summary>
    /// <param name="initial">The initial settings.</param>
    private sealed class StubInstanceSettingsService(InstanceSettings initial) : IInstanceSettingsService
    {
        /// <summary>
        /// Gets the current settings snapshot.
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
    /// Stub <see cref="IMfaPolicyService"/> returning a fixed effective policy.
    /// </summary>
    /// <param name="policy">The effective policy.</param>
    private sealed class StubMfaPolicyService(EffectiveMfaPolicy policy) : IMfaPolicyService
    {
        /// <inheritdoc />
        public EffectiveMfaPolicy ComputeEffectivePolicy(InstanceSettings instanceSettings, Workspace? workspace = null) => policy;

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
    /// In-memory stub <see cref="IWorkspaceStore"/>.
    /// </summary>
    /// <param name="initial">Initial workspaces.</param>
    private sealed class StubWorkspaceStore(IEnumerable<Workspace> initial) : IWorkspaceStore
    {
        /// <summary>
        /// Gets the stored workspaces keyed by identifier.
        /// </summary>
        public Dictionary<Guid, Workspace> Workspaces { get; } = initial.ToDictionary(static w => w.Id);

        /// <inheritdoc />
        public ValueTask<Workspace?> GetByIdAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this.Workspaces.GetValueOrDefault(workspaceId));

        /// <inheritdoc />
        public ValueTask<IReadOnlyList<Workspace>> GetByOwnerAsync(Guid ownerUserId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<Workspace>>([.. this.Workspaces.Values.Where(w => w.OwnerUserId == ownerUserId)]);

        /// <inheritdoc />
        public ValueTask<IReadOnlyList<Workspace>> GetAllAsync(CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<Workspace>>([.. this.Workspaces.Values]);

        /// <inheritdoc />
        public ValueTask<Workspace> CreateWorkspaceAsync(Workspace workspace, WorkspacePlatform? primaryPlatform = null, CancellationToken cancellationToken = default)
        {
            this.Workspaces[workspace.Id] = workspace;
            return ValueTask.FromResult(workspace);
        }

        /// <inheritdoc />
        public ValueTask<Workspace> UpdateWorkspaceAsync(Workspace workspace, CancellationToken cancellationToken = default)
        {
            this.Workspaces[workspace.Id] = workspace;
            return ValueTask.FromResult(workspace);
        }

        /// <inheritdoc />
        public ValueTask<bool> DeleteWorkspaceAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this.Workspaces.Remove(workspaceId));

        /// <inheritdoc />
        public ValueTask<IReadOnlyList<WorkspacePlatform>> GetPlatformsAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<WorkspacePlatform>>([]);

        /// <inheritdoc />
        public ValueTask<WorkspacePlatform?> GetPlatformAsync(Guid workspaceId, string platformId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<WorkspacePlatform?>(null);

        /// <inheritdoc />
        public ValueTask<WorkspacePlatform> UpsertPlatformAsync(WorkspacePlatform platform, string? plaintextCustomClientSecret = null, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(platform);

        /// <inheritdoc />
        public ValueTask<WorkspacePlatform> SetCustomOAuthAppAsync(Guid workspaceId, string platformId, string? clientId, string? clientSecret, Uri? redirectUri = null, bool clearClientSecret = false, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        /// <inheritdoc />
        public ValueTask<PlatformOAuthAppCredentials?> GetCustomOAuthAppAsync(Guid workspaceId, string platformId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<PlatformOAuthAppCredentials?>(null);

        /// <inheritdoc />
        public ValueTask<bool> RemovePlatformAsync(Guid workspaceId, string platformId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(false);
    }

    /// <summary>
    /// In-memory stub <see cref="IExternalHttpAllowlistService"/> enforcing <see cref="ExternalHttpAllowlistValidator"/>.
    /// </summary>
    private sealed class StubAllowlistService : IExternalHttpAllowlistService
    {
        /// <summary>
        /// Gets the stored allowlist entries keyed by identifier.
        /// </summary>
        public Dictionary<Guid, ExternalHttpAllowlistEntry> Entries { get; } = [];

        /// <inheritdoc />
        public ValueTask<IReadOnlyList<ExternalHttpAllowlistEntry>> GetAllAsync(CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<ExternalHttpAllowlistEntry>>([.. this.Entries.Values.OrderBy(static e => e.Label, StringComparer.OrdinalIgnoreCase)]);

        /// <inheritdoc />
        public ValueTask<ExternalHttpAllowlistEntry?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this.Entries.GetValueOrDefault(id));

        /// <inheritdoc />
        public ValueTask<ExternalHttpAllowlistEntry> UpsertAsync(ExternalHttpAllowlistEntry entry, CancellationToken cancellationToken = default)
        {
            ExternalHttpAllowlistEntry normalized = ExternalHttpAllowlistValidator.ValidateAndNormalize(entry);
            if (normalized.Id == Guid.Empty)
            {
                normalized.Id = Guid.NewGuid();
                normalized.CreatedAtUtc = DateTimeOffset.UtcNow;
            }

            normalized.UpdatedAtUtc = DateTimeOffset.UtcNow;
            this.Entries[normalized.Id] = normalized;
            return ValueTask.FromResult(normalized);
        }

        /// <inheritdoc />
        public ValueTask<bool> DeleteAsync(Guid id, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this.Entries.Remove(id));

        /// <inheritdoc />
        public ValueTask<ExternalHttpAllowlistEntry?> FindMatchingEntryAsync(Guid workspaceId, Uri targetUri, string rawTargetUri, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<ExternalHttpAllowlistEntry?>(null);
    }

    /// <summary>
    /// In-memory stub <see cref="ISecretVault"/> tracking write-only secret operations and reads.
    /// </summary>
    [SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase", Justification = "Secret names are canonicalized to lowercase.")]
    private sealed class StubSecretVault : ISecretVault
    {
        /// <summary>
        /// Metadata entries keyed by <c>(WorkspaceId, SecretName)</c>.
        /// </summary>
        private readonly Dictionary<(Guid WorkspaceId, string SecretName), WorkspaceSecretMetadata> _metadata = [];

        /// <summary>
        /// Gets the stored plaintext values keyed by <c>(WorkspaceId, SecretName)</c> for test assertions.
        /// </summary>
        public Dictionary<(Guid WorkspaceId, string SecretName), string> StoredPlaintextValues { get; } = [];

        /// <summary>
        /// Gets the number of times <see cref="GetSecretValueAsync"/> was invoked.
        /// </summary>
        public int GetSecretValueCallCount { get; private set; }

        /// <summary>
        /// Gets the last <c>broadcasterConfirmed</c> argument passed to <see cref="UpdateSecretPolicyAsync"/>.
        /// </summary>
        public bool LastBroadcasterConfirmed { get; private set; }

        /// <summary>
        /// Seeds an initial secret metadata entry for test setup.
        /// </summary>
        /// <param name="workspaceId">The workspace identifier.</param>
        /// <param name="secretName">The secret name.</param>
        /// <param name="plaintext">The secret value.</param>
        /// <param name="allowedHosts">Allowed host patterns.</param>
        /// <param name="expiresAtUtc">Optional UTC expiration timestamp.</param>
        public void SeedSecret(
            Guid workspaceId,
            string secretName,
            string plaintext,
            IReadOnlyList<string> allowedHosts,
            DateTimeOffset? expiresAtUtc)
        {
            string normalizedName = secretName.Trim().ToLowerInvariant();
            bool isExpired = expiresAtUtc.HasValue && expiresAtUtc.Value <= DateTimeOffset.UtcNow;
            this._metadata[(workspaceId, normalizedName)] = new WorkspaceSecretMetadata(
                Guid.NewGuid(),
                workspaceId,
                normalizedName,
                allowedHosts,
                isExpired ? CredentialStatus.Expired : CredentialStatus.Active,
                expiresAtUtc,
                isExpired,
                DateTimeOffset.UtcNow,
                HasSecretConfigured: true);
            this.StoredPlaintextValues[(workspaceId, normalizedName)] = plaintext;
        }

        /// <inheritdoc />
        public ValueTask<string?> GetSecretValueAsync(Guid workspaceId, string secretName, CancellationToken cancellationToken = default)
        {
            this.GetSecretValueCallCount++;
            return ValueTask.FromResult(this.StoredPlaintextValues.GetValueOrDefault((workspaceId, secretName.Trim().ToLowerInvariant())));
        }

        /// <inheritdoc />
        public ValueTask SetSecretAsync(
            Guid workspaceId,
            string secretName,
            string plaintextValue,
            IReadOnlyCollection<string> allowedHostPatterns,
            DateTimeOffset? expiresAtUtc = null,
            CancellationToken cancellationToken = default)
        {
            string normalizedName = secretName.Trim().ToLowerInvariant();
            List<string> normalizedHosts = [.. allowedHostPatterns.Select(HostPatternMatcher.NormalizeAndValidatePattern)];
            bool isExpired = expiresAtUtc.HasValue && expiresAtUtc.Value <= DateTimeOffset.UtcNow;
            this._metadata[(workspaceId, normalizedName)] = new WorkspaceSecretMetadata(
                Guid.NewGuid(),
                workspaceId,
                normalizedName,
                normalizedHosts,
                CredentialStatus.Active,
                expiresAtUtc,
                isExpired,
                DateTimeOffset.UtcNow,
                HasSecretConfigured: true);
            this.StoredPlaintextValues[(workspaceId, normalizedName)] = plaintextValue;
            return ValueTask.CompletedTask;
        }

        /// <inheritdoc />
        public ValueTask<bool> DeleteSecretAsync(Guid workspaceId, string secretName, CancellationToken cancellationToken = default)
        {
            string normalizedName = secretName.Trim().ToLowerInvariant();
            _ = this.StoredPlaintextValues.Remove((workspaceId, normalizedName));
            return ValueTask.FromResult(this._metadata.Remove((workspaceId, normalizedName)));
        }

        /// <inheritdoc />
        public ValueTask<IReadOnlyList<WorkspaceSecretMetadata>> GetSecretsMetadataAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<WorkspaceSecretMetadata>>(
                [.. this._metadata.Values.Where(m => m.WorkspaceId == workspaceId).OrderBy(static m => m.SecretName, StringComparer.Ordinal)]);

        /// <inheritdoc />
        public ValueTask UpdateSecretPolicyAsync(
            Guid workspaceId,
            string secretName,
            IReadOnlyCollection<string> allowedHostPatterns,
            DateTimeOffset? expiresAtUtc = null,
            string? newPlaintextValue = null,
            bool broadcasterConfirmed = false,
            CancellationToken cancellationToken = default)
        {
            this.LastBroadcasterConfirmed = broadcasterConfirmed;
            string normalizedName = secretName.Trim().ToLowerInvariant();
            if (!this._metadata.TryGetValue((workspaceId, normalizedName), out WorkspaceSecretMetadata? existing))
            {
                throw new KeyNotFoundException($"Secret '{normalizedName}' not found.");
            }

            List<string> normalizedHosts = [.. allowedHostPatterns.Select(HostPatternMatcher.NormalizeAndValidatePattern)];
            bool isHostExpansion = !HostPatternMatcher.ArePatternsCoveredBy(normalizedHosts, existing.AllowedHostPatterns);
            if (isHostExpansion && string.IsNullOrWhiteSpace(newPlaintextValue) && !broadcasterConfirmed)
            {
                throw new InvalidOperationException("Expanding AllowedHostPatterns requires rotating the secret value or explicit broadcaster confirmation.");
            }

            if (!string.IsNullOrWhiteSpace(newPlaintextValue))
            {
                this.StoredPlaintextValues[(workspaceId, normalizedName)] = newPlaintextValue;
            }

            bool isExpired = expiresAtUtc.HasValue && expiresAtUtc.Value <= DateTimeOffset.UtcNow;
            this._metadata[(workspaceId, normalizedName)] = existing with
            {
                AllowedHostPatterns = normalizedHosts,
                ExpiresAtUtc = expiresAtUtc,
                IsExpired = isExpired,
                Status = isExpired ? CredentialStatus.Expired : CredentialStatus.Active,
                UpdatedAtUtc = DateTimeOffset.UtcNow,
            };

            return ValueTask.CompletedTask;
        }

        /// <inheritdoc />
        public ValueTask<SecretResolutionResult> ResolveForHostAsync(Guid workspaceId, string secretName, Uri targetUri, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(new SecretResolutionResult(SecretResolutionStatus.NotFound));
    }

    /// <summary>
    /// Stub <see cref="IPermissionStore"/> tracking Tier-1 <see cref="UpsertGroupAsync"/> calls.
    /// </summary>
    private sealed class StubPermissionStore : IPermissionStore
    {
        /// <summary>
        /// Gets the stored global permission groups keyed by identifier.
        /// </summary>
        public Dictionary<Guid, PermissionGroup> GlobalGroups { get; } = [];

        /// <summary>
        /// Gets the number of <see cref="UpsertGroupAsync"/> calls.
        /// </summary>
        public int UpsertGroupCallCount { get; private set; }

        /// <inheritdoc />
        public ValueTask<IReadOnlyList<PermissionGroup>> GetGroupsAsync(Guid? workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<PermissionGroup>>(
                workspaceId is null ? [.. this.GlobalGroups.Values] : []);

        /// <inheritdoc />
        public ValueTask<PermissionGroup> UpsertGroupAsync(PermissionGroup group, CancellationToken cancellationToken = default)
        {
            this.UpsertGroupCallCount++;
            this.GlobalGroups[group.Id] = group;
            return ValueTask.FromResult(group);
        }

        /// <inheritdoc />
        public ValueTask DeleteGroupAsync(Guid groupId, CancellationToken cancellationToken = default)
        {
            _ = this.GlobalGroups.Remove(groupId);
            return ValueTask.CompletedTask;
        }

        /// <inheritdoc />
        public ValueTask<IReadOnlyList<PermissionGrant>> GetGrantsAsync(Guid groupId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<PermissionGrant>>([]);

        /// <inheritdoc />
        public ValueTask<PermissionState> EvaluatePermissionAsync(Guid workspaceId, IReadOnlyCollection<Guid> groupIds, string permissionKey, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(PermissionState.Inherit);

        /// <inheritdoc />
        public ValueTask<Workspace?> GetWorkspaceAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<Workspace?>(null);

        /// <inheritdoc />
        public ValueTask SetGrantAsync(Guid groupId, string permissionKey, PermissionState state, CancellationToken cancellationToken = default) =>
            ValueTask.CompletedTask;

        /// <inheritdoc />
        public ValueTask SetGrantsBatchAsync(Guid groupId, IReadOnlyDictionary<string, PermissionState> grants, CancellationToken cancellationToken = default) =>
            ValueTask.CompletedTask;

        /// <inheritdoc />
        public ValueTask<IReadOnlyList<PermissionGroupMember>> GetGroupMembersAsync(Guid groupId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<PermissionGroupMember>>([]);

        /// <inheritdoc />
        public ValueTask AddGroupMemberAsync(PermissionGroupMember member, CancellationToken cancellationToken = default) =>
            ValueTask.CompletedTask;

        /// <inheritdoc />
        public ValueTask RemoveGroupMemberAsync(Guid groupId, string platformId, string platformUserId, CancellationToken cancellationToken = default) =>
            ValueTask.CompletedTask;

        /// <inheritdoc />
        public ValueTask<IReadOnlyList<PermissionGroup>> GetGlobalGroupsForWorkspaceAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<PermissionGroup>>([]);

        /// <inheritdoc />
        public ValueTask AssignWorkspaceToGlobalGroupAsync(Guid workspaceId, Guid globalGroupId, CancellationToken cancellationToken = default) =>
            ValueTask.CompletedTask;

        /// <inheritdoc />
        public ValueTask RemoveWorkspaceFromGlobalGroupAsync(Guid workspaceId, Guid globalGroupId, CancellationToken cancellationToken = default) =>
            ValueTask.CompletedTask;

        /// <inheritdoc />
        public ValueTask<IReadOnlyList<Guid>> GetUserGroupIdsAsync(Guid workspaceId, string platformId, string platformUserId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<Guid>>([]);

        /// <inheritdoc />
        public ValueTask<IReadOnlyList<UserPermissionOverride>> GetUserOverridesAsync(Guid workspaceId, string platformId, string platformUserId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<UserPermissionOverride>>([]);

        /// <inheritdoc />
        public ValueTask<WorkspacePlatformRoleRoster?> GetPlatformRoleRosterAsync(Guid workspaceId, string platformId, string platformUserId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<WorkspacePlatformRoleRoster?>(null);

        /// <inheritdoc />
        public ValueTask SetUserOverrideAsync(UserPermissionOverride userOverride, CancellationToken cancellationToken = default) =>
            ValueTask.CompletedTask;

        /// <inheritdoc />
        public ValueTask UpsertRoleRosterAsync(WorkspacePlatformRoleRoster entry, CancellationToken cancellationToken = default) =>
            ValueTask.CompletedTask;

        /// <inheritdoc />
        public ValueTask SeedBuiltInWorkspaceGroupsAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.CompletedTask;

        /// <inheritdoc />
        public ValueTask<PermissionGroup> SeedDefaultGlobalGroupAsync(IReadOnlyCollection<string>? enabledDangerousFeatureKeys = null, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this.GlobalGroups.Values.First());
    }

    /// <summary>
    /// Minimal <see cref="IPermissionService"/> stub.
    /// </summary>
    /// <param name="allowAll">Whether permission evaluations return allowed.</param>
    private sealed class StubPermissionService(bool allowAll = false) : IPermissionService
    {
        /// <inheritdoc />
        public ValueTask<PermissionEvaluationResult> EvaluateAsync(Guid workspaceId, PlatformUserIdentity actor, string permissionKey, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(new PermissionEvaluationResult(
                allowAll,
                allowAll ? PermissionState.Allow : PermissionState.Deny,
                allowAll ? "Allowed" : "Denied"));

        /// <inheritdoc />
        public ValueTask<bool> IsAllowedAsync(Guid workspaceId, PlatformUserIdentity actor, string permissionKey, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(allowAll);

        /// <inheritdoc />
        public ValueTask<PermissionAuditBreakdown> ExplainWorkspacePermissionAsync(Guid workspaceId, string permissionKey, bool viewerIsRootOrGlobalAdmin = true, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(new PermissionAuditBreakdown(
                new PermissionDescriptor(permissionKey, permissionKey, "General", string.Empty, false, false),
                allowAll,
                allowAll ? PermissionState.Allow : PermissionState.Deny,
                PermissionDeterminingTier.DefaultState,
                "Default State",
                "Stub",
                PermissionState.Deny,
                "Implicit Deny (Overridable Deny)",
                []));

        /// <inheritdoc />
        public ValueTask<IReadOnlyList<PermissionAuditBreakdown>> ExplainWorkspacePermissionsAsync(Guid workspaceId, bool viewerIsRootOrGlobalAdmin = true, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<PermissionAuditBreakdown>>([]);

        /// <inheritdoc />
        public ValueTask<PermissionAuditBreakdown> ExplainUserPermissionAsync(Guid workspaceId, PlatformUserIdentity actor, string permissionKey, bool viewerIsRootOrGlobalAdmin = false, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(new PermissionAuditBreakdown(
                new PermissionDescriptor(permissionKey, permissionKey, "General", string.Empty, false, false),
                allowAll,
                allowAll ? PermissionState.Allow : PermissionState.Deny,
                PermissionDeterminingTier.DefaultState,
                "Default State",
                "Stub",
                PermissionState.Deny,
                "Implicit Deny (Overridable Deny)",
                []));

        /// <inheritdoc />
        public ValueTask<IReadOnlyList<PermissionAuditBreakdown>> ExplainUserPermissionsAsync(Guid workspaceId, PlatformUserIdentity actor, bool viewerIsRootOrGlobalAdmin = false, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<PermissionAuditBreakdown>>([]);

        /// <inheritdoc />
        public ValueTask<WorkspaceResourceQuotas> GetEffectiveResourceQuotasAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(WorkspaceResourceQuotas.DefaultBaseline);

        /// <inheritdoc />
        public ValueTask InvalidateWorkspaceAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.CompletedTask;

        /// <inheritdoc />
        public ValueTask InvalidateGlobalAsync(CancellationToken cancellationToken = default) =>
            ValueTask.CompletedTask;
    }

    /// <summary>
    /// Stub <see cref="IWorkspaceSessionContext"/> exposing a single accessible workspace.
    /// </summary>
    /// <param name="activeWorkspace">The active accessible workspace, if any.</param>
    private sealed class StubWorkspaceSessionContext(AccessibleWorkspace? activeWorkspace) : IWorkspaceSessionContext
    {
        /// <inheritdoc />
        public event EventHandler? WorkspaceChanged
        {
            add { }
            remove { }
        }

        /// <inheritdoc />
        public Guid? ActiveWorkspaceId => activeWorkspace?.Workspace.Id;

        /// <inheritdoc />
        public AccessibleWorkspace? ActiveWorkspace => activeWorkspace;

        /// <inheritdoc />
        public IReadOnlyList<AccessibleWorkspace> AccessibleWorkspaces =>
            activeWorkspace is null ? [] : [activeWorkspace];

        /// <inheritdoc />
        public ValueTask InitializeAsync(CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc />
        public ValueTask RefreshAsync(CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc />
        public ValueTask<bool> SelectWorkspaceAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(activeWorkspace?.Workspace.Id == workspaceId);
    }

    /// <summary>
    /// Stub <see cref="IStreamActionsLocalizer"/> returning a configured list of available cultures.
    /// </summary>
    /// <param name="cultures">The available BCP-47 culture codes.</param>
    private sealed class StubLocalizer(IReadOnlyList<string> cultures) : IStreamActionsLocalizer
    {
        /// <inheritdoc />
        public LocalizedString this[string name] => new(name, name, resourceNotFound: true);

        /// <inheritdoc />
        public LocalizedString this[string name, params object[] arguments] => new(name, string.Format(CultureInfo.InvariantCulture, name, arguments), resourceNotFound: true);

        /// <inheritdoc />
        public IEnumerable<LocalizedString> GetAllStrings(bool includeParentCultures) => [];

        /// <inheritdoc />
        public ValueTask<string?> GetStringAsync(Guid workspaceId, string module, string key, string? cultureOverride = null, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<string?>(null);

        /// <inheritdoc />
        public ValueTask<string> GetUiStringAsync(Guid? workspaceId, string module, string key, string? cultureOverride = null, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(key);

        /// <inheritdoc />
        public ValueTask<string?> GetResponseTemplateAsync(Guid workspaceId, string module, string key, string? cultureOverride = null, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<string?>(null);

        /// <inheritdoc />
        public ValueTask<IReadOnlyList<LocalizedCommandDefinition>> GetCommandDefinitionsAsync(Guid workspaceId, string? cultureOverride = null, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<LocalizedCommandDefinition>>([]);

        /// <inheritdoc />
        public ValueTask<string?> ResolveCommandIdAsync(Guid workspaceId, string trigger, string? cultureOverride = null, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<string?>(null);

        /// <inheritdoc />
        public ValueTask SetWorkspaceOverrideAsync(Guid workspaceId, string module, string key, string value, CancellationToken cancellationToken = default) =>
            ValueTask.CompletedTask;

        /// <inheritdoc />
        public ValueTask<bool> RemoveWorkspaceOverrideAsync(Guid workspaceId, string module, string key, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(false);

        /// <inheritdoc />
        public ValueTask SetWorkspaceCommandTriggersAsync(Guid workspaceId, string commandId, IReadOnlyCollection<string> triggers, CancellationToken cancellationToken = default) =>
            ValueTask.CompletedTask;

        /// <inheritdoc />
        public ValueTask InvalidateWorkspaceCacheAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.CompletedTask;

        /// <inheritdoc />
        public ValueTask<IReadOnlyList<string>> GetAvailableCulturesAsync(CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(cultures);

        /// <inheritdoc />
        public void ReloadCatalogs()
        {
        }
    }

    /// <summary>
    /// No-op <see cref="IEventBus"/> stub.
    /// </summary>
    private sealed class StubEventBus : IEventBus
    {
        /// <inheritdoc />
        public ValueTask PublishAsync<TEvent>(TEvent eventData, CancellationToken cancellationToken = default) where TEvent : class =>
            ValueTask.CompletedTask;

        /// <inheritdoc />
        public IDisposable Subscribe<TEvent>(Func<TEvent, CancellationToken, ValueTask> handler) where TEvent : class =>
            new NoopSubscription();

        /// <summary>
        /// No-op subscription handle.
        /// </summary>
        private sealed class NoopSubscription : IDisposable
        {
            /// <inheritdoc />
            public void Dispose()
            {
            }
        }
    }

    /// <summary>
    /// Resolves a repository-relative file path by walking upward from <see cref="AppContext.BaseDirectory"/>.
    /// </summary>
    /// <param name="segments">Relative path segments from repository root.</param>
    /// <returns>The resolved absolute file path.</returns>
    private static string FindRepositoryFile(params string[] segments)
    {
        DirectoryInfo? current = new(AppContext.BaseDirectory);
        while (current is not null)
        {
            if (File.Exists(Path.Combine(current.FullName, "StreamActions.sln")))
            {
                return Path.Combine([current.FullName, .. segments]);
            }

            current = current.Parent;
        }

        throw new DirectoryNotFoundException("Unable to locate StreamActions.sln from test base directory.");
    }

    /// <summary>
    /// Stub <see cref="ICryptoPostureService"/> returning a <see cref="CryptoPostureReport"/>.
    /// </summary>
    private sealed class StubCryptoPostureService(Func<CryptoPostureReport> factory) : ICryptoPostureService
    {
        /// <summary>
        /// Initializes a new instance returning a fixed <see cref="CryptoPostureReport"/>.
        /// </summary>
        /// <param name="report">The posture report to return.</param>
        public StubCryptoPostureService(CryptoPostureReport report)
            : this(() => report)
        {
        }

        /// <inheritdoc />
        public CryptoPostureReport GetPosture() => factory();
    }

    /// <summary>
    /// Stub <see cref="AntiforgeryStateProvider"/> for bUnit tests rendering <c>&lt;AntiforgeryToken /&gt;</c>.
    /// </summary>
    private sealed class StubAntiforgeryStateProvider : AntiforgeryStateProvider
    {
        /// <inheritdoc />
        public override AntiforgeryRequestToken? GetAntiforgeryToken() =>
            new("test-antiforgery-token", "__RequestVerificationToken");
    }

    /// <summary>
    /// Stub <see cref="IRootKeyManagementService"/> recording restore and rotation calls for bUnit assertions.
    /// </summary>
    private sealed class StubRootKeyManagementService(
        bool canBackup,
        Func<string> getFingerprint,
        Action<string> setFingerprint) : IRootKeyManagementService
    {
        /// <summary>
        /// Gets the recorded valid restore invocations.
        /// </summary>
        public List<(int ByteLength, string Passphrase)> RestoreCalls { get; } = [];

        /// <inheritdoc />
        public bool CanBackupRootKey => canBackup;

        /// <inheritdoc />
        public bool CanRestoreRootKey => true;

        /// <inheritdoc />
        public bool CanRotateRootKey => true;

        /// <inheritdoc />
        public Task<RootKeyBackupResult> BackupRootKeyAsync(string passphrase, CancellationToken cancellationToken = default) =>
            Task.FromResult(new RootKeyBackupResult([], getFingerprint(), DateTimeOffset.UtcNow));

        /// <inheritdoc />
        public Task<RootKeyRestoreResult> RestoreRootKeyAsync(
            ReadOnlyMemory<byte> bundleBytes,
            string passphrase,
            CancellationToken cancellationToken = default)
        {
            if (string.Equals(passphrase, "wrong-passphrase", StringComparison.Ordinal))
            {
                throw new CryptographicException("Invalid passphrase or corrupted root key backup.");
            }

            this.RestoreCalls.Add((bundleBytes.Length, passphrase));
            return Task.FromResult(new RootKeyRestoreResult(getFingerprint(), RequiresRestart: true));
        }

        /// <inheritdoc />
        public Task<RootKeyRotationResult> RotateRootKeyAsync(CancellationToken cancellationToken = default)
        {
            string prev = getFingerprint();
            string next = new('b', 64);
            setFingerprint(next);
            return Task.FromResult(new RootKeyRotationResult(prev, next, 2, DateTimeOffset.UtcNow));
        }
    }
}
