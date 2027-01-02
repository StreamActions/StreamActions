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
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.AspNetCore.Components.Rendering;
using Microsoft.Extensions.Caching.Hybrid;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Logging.Abstractions;
using StreamActions.Core.Auth;
using StreamActions.Core.Entities.Auth;
using StreamActions.Core.Entities.Configuration;
using StreamActions.Core.Entities.Permissions;
using StreamActions.Core.Entities.Platforms;
using StreamActions.Core.Entities.Workspaces;
using StreamActions.Core.Events;
using StreamActions.Core.Permissions;
using StreamActions.Core.Plugins;
using StreamActions.Core.Workspaces;
using StreamActions.Web.Components.Pages;
using StreamActions.Web.Components.Security;
using StreamActions.Web.Security;
using System.Diagnostics.CodeAnalysis;
using System.Security.Claims;
using Xunit;

namespace StreamActions.Web.Tests;

/// <summary>
/// Unit and bUnit tests verifying responsive CSS design-system adoption, mobile card templates,
/// QR SVG responsiveness, and dashboard <see cref="DynamicComponent"/> widgets on <see cref="Home"/>.
/// </summary>
public sealed class ResponsiveAuthAndAdminRetrofitTests
{
    #region QrCodeSvgGenerator

    /// <summary>
    /// Verifies that <see cref="QrCodeSvgGenerator.GenerateSvg"/> emits <c>class="sa-qr-svg"</c>,
    /// a valid <c>viewBox</c>, and zero inline <c>style=</c> attributes.
    /// </summary>
    [Fact]
    [Trait("Member", "QrCodeSvgGenerator")]
    public void QrCodeSvgGenerator_GenerateSvg_EmitsResponsiveClassViewBoxAndNoInlineStyle()
    {
        string svg = QrCodeSvgGenerator.GenerateSvg("otpauth://totp/StreamActions:caster?secret=JBSWY3DPEHPK3PXP&issuer=StreamActions");

        _ = svg.Should().StartWith("<svg ");
        _ = svg.Should().Contain("class=\"sa-qr-svg\"");
        _ = svg.Should().Contain("viewBox=\"0 0 ");
        _ = svg.Should().NotContain("style=");
    }

    #endregion

    #region MfaResponsiveComponents

    /// <summary>
    /// Verifies that <see cref="StepUpMfaGuard"/> renders responsive sheet classes, single-column method buttons,
    /// <c>autocomplete="one-time-code"</c>, and <c>inputmode="numeric"</c> without inline styles.
    /// </summary>
    [Fact]
    [Trait("Member", "StepUpMfaGuard")]
    public void StepUpMfaGuard_WhenVerificationRequired_RendersResponsiveSheetAndNumericOneTimeCodeInput()
    {
        PanelUser user = new() { Id = Guid.NewGuid(), DisplayName = "Caster" };

        using BunitContext context = new();
        _ = context.Services.AddSingleton<AuthenticationStateProvider>(
            new StubAuthStateProvider(AuthClaims.BuildClaimsPrincipal(user)));
        _ = context.Services.AddSingleton<IMfaPolicyService>(
            new StubMfaPolicyService(new EffectiveMfaPolicy(
                MfaMethodAvailability.Allowed,
                MfaMethodAvailability.Allowed,
                PanelLoginMfaRequirement.Optional,
                StepUpSudoPolicy.Required)));
        _ = context.Services.AddSingleton(TimeProvider.System);
        _ = context.Services.AddSingleton<AntiforgeryStateProvider>(new StubAntiforgeryStateProvider());

        IRenderedComponent<StepUpMfaGuard> component = context.Render<StepUpMfaGuard>(parameters =>
            parameters.AddChildContent("<p data-protected-child=\"true\">Protected</p>"));

        _ = component.Find(".sa-step-up-guard[data-step-up-guard='true']").Should().NotBeNull();
        _ = component.Find(".sa-step-up-sheet").Should().NotBeNull();
        _ = component.FindAll(".sa-step-up-method-btn").Should().HaveCountGreaterThanOrEqualTo(3);

        IElement totpInput = component.Find("#step-up-totp-code");
        _ = totpInput.GetAttribute("autocomplete").Should().Be("one-time-code");
        _ = totpInput.GetAttribute("inputmode").Should().Be("numeric");
        _ = component.Markup.Should().NotContain("style=");
    }

    /// <summary>
    /// Verifies that <see cref="MfaChallenge"/> renders <c>.sa-auth-card</c>, single-column method buttons,
    /// <c>autocomplete="one-time-code"</c>, and <c>inputmode="numeric"</c>.
    /// </summary>
    [Fact]
    [Trait("Member", "MfaChallenge")]
    public void MfaChallenge_WhenRendered_UsesAuthCardAndNumericOneTimeCodeInput()
    {
        PanelUser user = new() { Id = Guid.NewGuid(), DisplayName = "PendingUser" };

        using BunitContext context = new();
        _ = context.Services.AddSingleton<AuthenticationStateProvider>(
            new StubAuthStateProvider(AuthClaims.BuildClaimsPrincipal(user, mfaPending: true)));
        _ = context.Services.AddSingleton<IMfaPolicyService>(
            new StubMfaPolicyService(new EffectiveMfaPolicy(
                MfaMethodAvailability.Allowed,
                MfaMethodAvailability.Allowed,
                PanelLoginMfaRequirement.RequiredForAll,
                StepUpSudoPolicy.Required)));
        _ = context.Services.AddSingleton<AntiforgeryStateProvider>(new StubAntiforgeryStateProvider());

        IRenderedComponent<MfaChallenge> component = context.Render<MfaChallenge>();

        _ = component.Find(".sa-auth-shell .sa-auth-card").Should().NotBeNull();
        _ = component.FindAll(".sa-step-up-method-btn").Should().HaveCountGreaterThanOrEqualTo(3);

        IElement totpInput = component.Find("#mfa-totp-code");
        _ = totpInput.GetAttribute("autocomplete").Should().Be("one-time-code");
        _ = totpInput.GetAttribute("inputmode").Should().Be("numeric");
        _ = component.Markup.Should().NotContain("style=");
    }

    /// <summary>
    /// Verifies that <see cref="AccountMfa"/> renders responsive credential and session cards,
    /// wrapped Base32 secrets, numeric one-time-code confirmation input, and <c>.sa-qr-container</c> containing <c>.sa-qr-svg</c>.
    /// </summary>
    [Fact]
    [Trait("Member", "AccountMfa")]
    public void AccountMfa_WhenTotpEnrollmentBegins_RendersQrContainerWrappedSecretAndCards()
    {
        PanelUser user = new() { Id = Guid.NewGuid(), DisplayName = "Streamer" };
        Guid credId = Guid.NewGuid();
        StubMfaCredentialStore mfaStore = new(
        [
            new MfaCredentialSummary(credId, MfaMethod.Passkey, "YubiKey", DateTimeOffset.UtcNow),
        ]);

        using BunitContext context = new();
        _ = context.Services.AddSingleton<AuthenticationStateProvider>(
            new StubAuthStateProvider(AuthClaims.BuildClaimsPrincipal(
                user,
                mfaElevatedUntilUtc: DateTimeOffset.UtcNow.AddMinutes(10))));
        _ = context.Services.AddSingleton<IMfaCredentialStore>(mfaStore);
        _ = context.Services.AddSingleton<IMfaPolicyService>(
            new StubMfaPolicyService(new EffectiveMfaPolicy(
                MfaMethodAvailability.Allowed,
                MfaMethodAvailability.Allowed,
                PanelLoginMfaRequirement.Optional,
                StepUpSudoPolicy.Optional)));
        _ = context.Services.AddSingleton<IPlatformOAuthProvider>(new StubPlatformOAuthProvider("twitch"));
        _ = context.Services.AddSingleton<IPanelUserStore>(new StubPanelUserStore([user]));
        _ = context.Services.AddSingleton(TimeProvider.System);
        _ = context.JSInterop.Setup<AccountMfa.TotpEnrollBeginDto>("streamActionsWebAuthn.beginTotpEnrollment")
            .SetResult(new AccountMfa.TotpEnrollBeginDto
            {
                SecretBase32 = "JBSWY3DPEHPK3PXPJBSWY3DPEHPK3PXP",
                OtpAuthUri = "otpauth://totp/StreamActions:Streamer?secret=JBSWY3DPEHPK3PXPJBSWY3DPEHPK3PXP&issuer=StreamActions",
                IssuerName = "StreamActions",
            });

        IRenderedComponent<AccountMfa> component = context.Render<AccountMfa>();

        _ = component.Find(".sa-credential-list .sa-credential-card").Should().NotBeNull();
        _ = component.Find("[data-account-sessions-section='true'] .sa-session-card").Should().NotBeNull();

        component.Find("[data-totp-begin='true']").Click();

        IElement qrContainer = component.Find(".sa-qr-container[data-totp-qr='true']");
        _ = qrContainer.QuerySelector("svg.sa-qr-svg").Should().NotBeNull();

        IElement secretCode = component.Find("[data-totp-secret='true']");
        _ = secretCode.ClassList.Should().Contain("sa-code-wrap").And.Contain("sa-secret-code");

        IElement confirmInput = component.Find("#totp-confirm-code");
        _ = confirmInput.GetAttribute("autocomplete").Should().Be("one-time-code");
        _ = confirmInput.GetAttribute("inputmode").Should().Be("numeric");
        _ = component.Markup.Should().NotContain("style=");
    }

    #endregion

    #region AuthPagesDesignSystem

    /// <summary>
    /// Verifies that <see cref="Login"/>, <see cref="Setup"/>, and <see cref="AccessDenied"/>
    /// render <c>.sa-auth-card</c> with zero inline <c>style=</c> attributes and wrapped callback URIs.
    /// </summary>
    [Fact]
    [Trait("Member", "AuthPages")]
    public void LoginSetupAndAccessDenied_WhenRendered_UseAuthCardWithoutInlineStyles()
    {
        using BunitContext context = new();
        _ = context.Services.AddSingleton<IPlatformOAuthProvider>(new StubPlatformOAuthProvider("twitch"));
        _ = context.Services.AddSingleton<IInstanceSettingsService>(new StubInstanceSettingsService(new InstanceSettings
        {
            InstanceOAuthAppPolicy = nameof(InstanceOAuthAppPolicy.RequireStreamerOAuthApp),
            ExternalOidcLoginMode = ExternalOidcLoginMode.Disabled,
        }));
        _ = context.Services.AddSingleton<IExternalOidcProviderStore>(new StubOidcProviderStore([]));
        _ = context.Services.AddSingleton<AntiforgeryStateProvider>(new StubAntiforgeryStateProvider());
        _ = context.Services.AddSingleton<IBootstrapTokenService>(new StubBootstrapTokenService());
        _ = context.Services.AddSingleton<IPanelUserStore>(new StubPanelUserStore([]));

        IRenderedComponent<Login> login = context.Render<Login>();
        _ = login.Find(".sa-auth-shell .sa-auth-card").Should().NotBeNull();
        _ = login.Find("[data-login-callback-uri='twitch']").ClassList.Should().Contain("sa-code-wrap");
        _ = login.Markup.Should().NotContain("style=");

        IRenderedComponent<Setup> setup = context.Render<Setup>();
        _ = setup.Find(".sa-auth-shell .sa-auth-card").Should().NotBeNull();
        _ = setup.Find("[data-setup-callback-uri='twitch']").ClassList.Should().Contain("sa-code-wrap");
        _ = setup.Markup.Should().NotContain("style=");

        IRenderedComponent<AccessDenied> accessDenied = context.Render<AccessDenied>();
        _ = accessDenied.Find(".sa-auth-shell .sa-auth-card").Should().NotBeNull();
        _ = accessDenied.Markup.Should().NotContain("style=");
    }

    #endregion

    #region AdminAuthAndWorkspacePlatforms

    /// <summary>
    /// Verifies that <see cref="AdminAuth"/> renders mobile cards in <c>admin-panel-users-grid</c>
    /// with Reset MFA and Force Logout controls wired to the same actions without duplicating desktop selectors.
    /// </summary>
    [Fact]
    [Trait("Member", "AdminAuth")]
    public void AdminAuth_MobileCardTemplate_RendersAndWiresResetMfaAndForceLogoutActions()
    {
        PanelUser rootUser = new() { Id = Guid.NewGuid(), DisplayName = "RootOperator", IsRoot = true };
        PanelUser targetUser = new() { Id = Guid.NewGuid(), DisplayName = "ModeratorOne", IsGlobalAdmin = false };
        Guid targetSessionId = Guid.NewGuid();

        StubPanelSessionService sessionService = new();
        sessionService.SeedActiveSession(targetUser.Id, targetSessionId);

        StubMfaCredentialStore mfaStore = new(
        [
            new MfaCredentialSummary(Guid.NewGuid(), MfaMethod.Totp, "Authenticator", DateTimeOffset.UtcNow),
        ],
        targetUser.Id);

        using BunitContext context = new();
        _ = context.AddAuthorization().SetAuthorized("RootOperator").SetPolicies(AuthClaims.RootOrGlobalAdminPolicy);
        _ = context.Services.AddSingleton<AuthenticationStateProvider>(new StubAuthStateProvider(
            AuthClaims.BuildClaimsPrincipal(rootUser, mfaElevatedUntilUtc: DateTimeOffset.UtcNow.AddMinutes(10), sessionId: Guid.NewGuid())));
        _ = context.Services.AddSingleton<IInstanceSettingsService>(new StubInstanceSettingsService(new InstanceSettings
        {
            StepUpSudoPolicy = StepUpSudoPolicy.Optional,
        }));
        _ = context.Services.AddSingleton<IInstanceOAuthConfigService>(new StubInstanceOAuthConfigService());
        _ = context.Services.AddSingleton<IExternalOidcProviderStore>(new StubOidcProviderStore([]));
        _ = context.Services.AddSingleton<IPlatformOAuthProvider>(new StubPlatformOAuthProvider("twitch"));
        _ = context.Services.AddSingleton<IMfaPolicyService>(new StubMfaPolicyService(new EffectiveMfaPolicy(
            MfaMethodAvailability.Allowed,
            MfaMethodAvailability.Allowed,
            PanelLoginMfaRequirement.Optional,
            StepUpSudoPolicy.Optional)));
        _ = context.Services.AddSingleton<IPanelUserStore>(new StubPanelUserStore([rootUser, targetUser]));
        _ = context.Services.AddSingleton<IMfaCredentialStore>(mfaStore);
        _ = context.Services.AddSingleton<IPanelSessionService>(sessionService);
        _ = context.Services.AddSingleton(TimeProvider.System);

        IRenderedComponent<AdminAuth> component = context.Render<AdminAuth>();

        _ = component.FindAll($"[data-admin-user-row='{targetUser.Id:D}']").Should().ContainSingle();
        _ = component.FindAll($"[data-admin-reset-mfa='{targetUser.Id:D}']").Should().ContainSingle();
        _ = component.FindAll($"[data-admin-force-logout='{targetUser.Id:D}']").Should().ContainSingle();

        _ = component.Find("[data-datatable-mobile-cards='true']").Should().NotBeNull();
        _ = component.Find($"[data-mobile-admin-user-row='{targetUser.Id:D}']").Should().NotBeNull();

        component.Find($"[data-mobile-admin-force-logout='{targetUser.Id:D}']").Click();
        _ = component.Find("[data-admin-auth-status='true']").TextContent
            .Should().Be("Forced logout of all sessions for ModeratorOne.");
        _ = sessionService.IsSessionActive(targetSessionId).Should().BeFalse();

        component.Find($"[data-mobile-admin-reset-mfa='{targetUser.Id:D}']").Click();
        _ = component.Find("[data-admin-auth-status='true']").TextContent
            .Should().Be("Removed MFA credentials for ModeratorOne.");
        _ = mfaStore.ClearedUserIds.Should().Contain(targetUser.Id);
    }

    /// <summary>
    /// Verifies that <see cref="WorkspacePlatforms"/> renders responsive platform cards, wrapped callback URIs,
    /// and <c>(blocked by root policy)</c> notices using design-system classes.
    /// </summary>
    [Fact]
    [Trait("Member", "WorkspacePlatforms")]
    public void WorkspacePlatforms_WhenBlockedByRootPolicy_RendersDesignSystemClassesWrappedCallbackAndPolicyNotices()
    {
        Guid ownerId = Guid.NewGuid();
        Guid workspaceId = Guid.NewGuid();
        PanelUser owner = new() { Id = ownerId, DisplayName = "CasterOwner" };
        Workspace workspace = new()
        {
            Id = workspaceId,
            OwnerUserId = ownerId,
            Name = "CasterChannel",
            Slug = "casterchannel",
            PrimaryPlatformId = "twitch",
        };
        WorkspacePlatform twitchPlatform = new()
        {
            Id = Guid.NewGuid(),
            WorkspaceId = workspaceId,
            PlatformId = "twitch",
            PlatformChannelId = "12345",
            Role = PlatformRole.Primary,
        };

        StubWorkspaceStore workspaceStore = new([workspace], [twitchPlatform]);
        StubPanelUserStore userStore = new([owner]);
        StubCredentialStore credStore = new();
        StubInstanceSettingsService settingsService = new(new InstanceSettings
        {
            InstanceOAuthAppPolicy = nameof(InstanceOAuthAppPolicy.InstanceOnly),
            InstanceBotAccountPolicy = nameof(InstanceBotAccountPolicy.DefaultOnly),
            ExternalOidcLoginMode = ExternalOidcLoginMode.Disabled,
            MfaPasskeyAvailability = MfaMethodAvailability.Disabled,
            MfaTotpAvailability = MfaMethodAvailability.Required,
            LoginMfaRequirement = PanelLoginMfaRequirement.RequiredForModerators,
            StepUpSudoPolicy = StepUpSudoPolicy.Required,
        });

        ServiceCollection cacheServices = new();
        _ = cacheServices.AddHybridCache();
        using ServiceProvider cacheProvider = cacheServices.BuildServiceProvider();
        HybridCache cache = cacheProvider.GetRequiredService<HybridCache>();
        using InMemoryEventBus bus = new(NullLogger<InMemoryEventBus>.Instance);
        StubPermissionStore permStore = new(workspace);
        PermissionService permService = new(permStore, new PermissionRegistry(), cache, bus);
        PluginManager pluginManager = new([], cacheProvider, bus, NullLoggerFactory.Instance);
        ScopeDriftDetector driftDetector = new(pluginManager, []);
        BotCredentialResolver botResolver = new(settingsService, workspaceStore, credStore, permService);

        using BunitContext context = new();
        _ = context.AddAuthorization().SetAuthorized("CasterOwner").SetPolicies(AuthClaims.PanelAuthenticatedPolicy);
        _ = context.Services.AddSingleton<AuthenticationStateProvider>(new StubAuthStateProvider(
            AuthClaims.BuildClaimsPrincipal(owner, mfaElevatedUntilUtc: DateTimeOffset.UtcNow.AddMinutes(10))));
        _ = context.Services.AddSingleton<IWorkspaceSessionContext>(
            new SwitchableWorkspaceSessionContext(new AccessibleWorkspace(workspace, true, [twitchPlatform])));
        _ = context.Services.AddSingleton<IWorkspaceStore>(workspaceStore);
        _ = context.Services.AddSingleton<IPlatformCredentialStore>(credStore);
        _ = context.Services.AddSingleton<IBotCredentialResolver>(botResolver);
        _ = context.Services.AddSingleton<IScopeDriftDetector>(driftDetector);
        _ = context.Services.AddSingleton<IInstanceSettingsService>(settingsService);
        _ = context.Services.AddSingleton<IPanelUserStore>(userStore);
        _ = context.Services.AddSingleton<IPermissionService>(permService);
        _ = context.Services.AddSingleton<IPlatformOAuthProvider>(new StubPlatformOAuthProvider("twitch"));
        _ = context.Services.AddSingleton<IMfaPolicyService>(new MfaPolicyService(
            settingsService,
            workspaceStore,
            permStore,
            new StubWorkspaceAccessService(new Dictionary<Guid, HashSet<Guid>> { [ownerId] = [workspaceId] }, workspaceStore)));
        _ = context.Services.AddSingleton(TimeProvider.System);

        IRenderedComponent<WorkspacePlatforms> component = context.Render<WorkspacePlatforms>();

        _ = component.Find(".sa-platform-grid .sa-platform-card[data-platform-card='twitch']").Should().NotBeNull();
        IElement callbackCode = component.Find("[data-callback-uri='twitch']");
        _ = callbackCode.ClassList.Should().Contain("sa-code-wrap");
        _ = callbackCode.TextContent.Should().Contain("/auth/twitch/callback");

        IElement blockedNotice = component.Find("[data-custom-oauth-blocked='twitch']");
        _ = blockedNotice.TextContent.Should().Contain("(blocked by root policy)");
        _ = component.FindAll(".sa-policy-notice[data-blocked-by-root-policy='true']").Should().NotBeEmpty();
        _ = component.Markup.Should().NotContain("style=");
    }

    #endregion

    #region HomeDashboardWidgets

    /// <summary>
    /// Verifies that <see cref="Home"/> renders permitted <see cref="IPlatformUiModule.GetDashboardWidgets"/>
    /// via <see cref="DynamicComponent"/> inside <c>.sa-widget-grid-container &gt; .sa-widget-grid</c>,
    /// filters out unauthorized widgets, localizes widget titles with fallback, and reacts to workspace switches.
    /// </summary>
    [Fact]
    [Trait("Member", "Home")]
    public void Home_WhenWorkspaceHasPlatformWidgets_RendersPermittedLocalizedDynamicComponentsAndReactToWorkspaceSwitch()
    {
        Guid userId = Guid.NewGuid();
        PanelUser user = new() { Id = userId, DisplayName = "Moderator" };

        Workspace wsOne = new()
        {
            Id = Guid.NewGuid(),
            OwnerUserId = userId,
            Name = "PrimaryWorkspace",
            Slug = "primary-ws",
            PrimaryPlatformId = "twitch",
        };
        WorkspacePlatform wsOnePlatform = new()
        {
            Id = Guid.NewGuid(),
            WorkspaceId = wsOne.Id,
            PlatformId = "twitch",
            PlatformChannelId = "chan-1",
            Role = PlatformRole.Primary,
        };

        Workspace wsTwo = new()
        {
            Id = Guid.NewGuid(),
            OwnerUserId = userId,
            Name = "PeerWorkspace",
            Slug = "peer-ws",
            PrimaryPlatformId = "twitch",
        };
        WorkspacePlatform wsTwoPlatform = new()
        {
            Id = Guid.NewGuid(),
            WorkspaceId = wsTwo.Id,
            PlatformId = "twitch",
            PlatformChannelId = "chan-2",
            Role = PlatformRole.SimulcastPeer,
        };

        SwitchableWorkspaceSessionContext sessionContext = new(new AccessibleWorkspace(wsOne, false, [wsOnePlatform]));
        StubStreamActionsLocalizer localizer = new(new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["sample:widget.allowed.title"] = "Localized Live Stream",
            ["sample:widget.peer.title"] = "Peer Simulcast Status",
        });

        using BunitContext context = new();
        _ = context.Services.AddSingleton<IInstanceSettingsService>(new StubInstanceSettingsService(new InstanceSettings
        {
            InstanceName = "CreatorHub",
        }));
        _ = context.Services.AddSingleton<AuthenticationStateProvider>(new StubAuthStateProvider(
            AuthClaims.BuildClaimsPrincipal(user)));
        _ = context.Services.AddSingleton<IWorkspaceSessionContext>(sessionContext);
        _ = context.Services.AddSingleton<IPermissionService>(new SelectivePermissionService([BuiltInPermissionKeys.UiPanelAccess]));
        _ = context.Services.AddSingleton<IStreamActionsLocalizer>(localizer);
        _ = context.Services.AddSingleton<IPlatformUiModule>(new WidgetPlatformUiModule());

        IRenderedComponent<Home> component = context.Render<Home>();

        _ = component.Find("h1").TextContent.Should().Be("CreatorHub");
        IElement widgetGrid = component.Find(".sa-widget-grid-container > .sa-widget-grid");
        _ = widgetGrid.Should().NotBeNull();

        IElement allowedWidget = component.Find("[data-dashboard-widget='widget-allowed']");
        _ = allowedWidget.QuerySelector(".sa-widget-card-title")!.TextContent.Should().Be("Localized Live Stream");
        _ = allowedWidget.QuerySelector("[data-sample-widget='primary']")!.TextContent.Should().Be("Sample Widget Body");

        IElement fallbackWidget = component.Find("[data-dashboard-widget='widget-fallback']");
        _ = fallbackWidget.QuerySelector(".sa-widget-card-title")!.TextContent.Should().Be("Literal Fallback Title");

        _ = component.FindAll("[data-dashboard-widget='widget-denied']").Should().BeEmpty();
        _ = component.FindAll("[data-dashboard-widget='widget-peer']").Should().BeEmpty();

        sessionContext.SwitchTo(new AccessibleWorkspace(wsTwo, false, [wsTwoPlatform]));

        component.WaitForAssertion(() =>
        {
            _ = component.Find("[data-dashboard-widget='widget-peer'] .sa-widget-card-title")
                .TextContent.Should().Be("Peer Simulcast Status");
            _ = component.FindAll("[data-dashboard-widget='widget-allowed']").Should().BeEmpty();
        });
    }

    #endregion

    #region TestDoubles

    /// <summary>
    /// Minimal Blazor component rendered dynamically by <see cref="WidgetPlatformUiModule"/> in tests.
    /// </summary>
    [SuppressMessage("Performance", "CA1812:Avoid uninstantiated internal classes", Justification = "Instantiated dynamically by DynamicComponent during bUnit test rendering.")]
    private sealed class SampleDashboardWidgetComponent : ComponentBase
    {
        /// <inheritdoc />
        protected override void BuildRenderTree(RenderTreeBuilder builder)
        {
            builder.OpenElement(0, "div");
            builder.AddAttribute(1, "data-sample-widget", "primary");
            builder.AddContent(2, "Sample Widget Body");
            builder.CloseElement();
        }
    }

    /// <summary>
    /// Stub <see cref="IPlatformUiModule"/> returning role-specific and permission-gated dashboard widgets.
    /// </summary>
    private sealed class WidgetPlatformUiModule : IPlatformUiModule
    {
        /// <inheritdoc />
        public string PlatformId => "twitch";

        /// <inheritdoc />
        public string DisplayName => "Twitch";

        /// <inheritdoc />
        public string? LocalizationModule => "sample";

        /// <inheritdoc />
        public IReadOnlyList<UiNavCategory> NavCategories => [];

        /// <inheritdoc />
        public IReadOnlyList<UiDashboardWidgetDescriptor> GetDashboardWidgets(PlatformRole activeRole) =>
            activeRole == PlatformRole.SimulcastPeer
                ?
                [
                    new UiDashboardWidgetDescriptor(
                        "widget-peer",
                        "Peer Fallback",
                        typeof(SampleDashboardWidgetComponent),
                        RequiredPermission: BuiltInPermissionKeys.UiPanelAccess,
                        SortOrder: 1,
                        TitleKey: "widget.peer.title"),
                ]
                :
                [
                    new UiDashboardWidgetDescriptor(
                        "widget-allowed",
                        "Allowed Fallback",
                        typeof(SampleDashboardWidgetComponent),
                        RequiredPermission: BuiltInPermissionKeys.UiPanelAccess,
                        SortOrder: 1,
                        Description: "Allowed widget",
                        TitleKey: "widget.allowed.title"),
                    new UiDashboardWidgetDescriptor(
                        "widget-fallback",
                        "Literal Fallback Title",
                        typeof(SampleDashboardWidgetComponent),
                        RequiredPermission: null,
                        SortOrder: 2,
                        TitleKey: "widget.missing.key"),
                    new UiDashboardWidgetDescriptor(
                        "widget-denied",
                        "Restricted Admin Widget",
                        typeof(SampleDashboardWidgetComponent),
                        RequiredPermission: BuiltInPermissionKeys.FeaturePlugins,
                        SortOrder: 3),
                ];
    }

    /// <summary>
    /// Stub <see cref="AuthenticationStateProvider"/> for bUnit tests.
    /// </summary>
    /// <param name="principal">The claims principal to return.</param>
    private sealed class StubAuthStateProvider(ClaimsPrincipal principal) : AuthenticationStateProvider
    {
        /// <inheritdoc />
        public override Task<AuthenticationState> GetAuthenticationStateAsync() =>
            Task.FromResult(new AuthenticationState(principal));
    }

    /// <summary>
    /// Stub <see cref="AntiforgeryStateProvider"/> for static form tests.
    /// </summary>
    private sealed class StubAntiforgeryStateProvider : AntiforgeryStateProvider
    {
        /// <inheritdoc />
        public override AntiforgeryRequestToken? GetAntiforgeryToken() =>
            new("test-antiforgery-token", "__RequestVerificationToken");
    }

    /// <summary>
    /// Stub <see cref="IInstanceSettingsService"/> for bUnit tests.
    /// </summary>
    /// <param name="initial">The initial settings.</param>
    private sealed class StubInstanceSettingsService(InstanceSettings initial) : IInstanceSettingsService
    {
        /// <summary>
        /// Gets the current settings instance.
        /// </summary>
        public InstanceSettings Current { get; private set; } = initial;

        /// <inheritdoc />
        public event EventHandler<InstanceSettingsChangedEventArgs>? SettingsChanged
        {
            add { }
            remove { }
        }

        /// <inheritdoc />
        public ValueTask<InstanceSettings> GetAsync(CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this.Current);

        /// <inheritdoc />
        public ValueTask UpdateAsync(InstanceSettings settings, CancellationToken cancellationToken = default)
        {
            this.Current = settings;
            return ValueTask.CompletedTask;
        }
    }

    /// <summary>
    /// Stub <see cref="IMfaPolicyService"/> returning a fixed policy.
    /// </summary>
    /// <param name="policy">The fixed policy.</param>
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
    /// Stub <see cref="IMfaCredentialStore"/> supporting credential listing and admin clearing.
    /// </summary>
    /// <param name="summaries">The enrolled credential summaries.</param>
    /// <param name="assignedUserId">Optional specific user ID that owns the summaries.</param>
    private sealed class StubMfaCredentialStore(
        IReadOnlyList<MfaCredentialSummary> summaries,
        Guid? assignedUserId = null) : IMfaCredentialStore
    {
        /// <summary>
        /// Gets the list of user identifiers whose MFA credentials were cleared.
        /// </summary>
        public List<Guid> ClearedUserIds { get; } = [];

        /// <inheritdoc />
        public ValueTask<bool> HasAnyCredentialsAsync(Guid panelUserId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this.MatchesUser(panelUserId) && summaries.Count > 0 && !this.ClearedUserIds.Contains(panelUserId));

        /// <inheritdoc />
        public ValueTask<IReadOnlyList<MfaCredentialSummary>> GetSummariesAsync(Guid panelUserId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<MfaCredentialSummary>>(
                this.MatchesUser(panelUserId) && !this.ClearedUserIds.Contains(panelUserId) ? summaries : []);

        /// <inheritdoc />
        public ValueTask<int> ClearAllForUserAsync(Guid panelUserId, CancellationToken cancellationToken = default)
        {
            this.ClearedUserIds.Add(panelUserId);
            return ValueTask.FromResult(this.MatchesUser(panelUserId) ? summaries.Count : 0);
        }

        /// <inheritdoc />
        public ValueTask<Guid> SaveTotpAsync(Guid panelUserId, TotpSecretPayload payload, IReadOnlyList<string> recoveryCodeHashes, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc />
        public ValueTask<TotpSecretPayload?> GetTotpAsync(Guid panelUserId, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc />
        public ValueTask<bool> VerifyAndConsumeRecoveryCodeAsync(Guid panelUserId, string code, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc />
        public ValueTask<int> GetRemainingRecoveryCodesCountAsync(Guid panelUserId, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc />
        public ValueTask UpsertPasskeyAsync(Guid panelUserId, PasskeyCredentialPayload passkey, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc />
        public ValueTask<IReadOnlyList<PasskeyCredentialPayload>> GetPasskeysAsync(Guid panelUserId, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc />
        public ValueTask<PasskeyCredentialPayload?> FindPasskeyAsync(Guid panelUserId, byte[] credentialId, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc />
        public ValueTask<(Guid PanelUserId, PasskeyCredentialPayload Passkey)?> FindPasskeyByCredentialIdAsync(byte[] credentialId, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc />
        public ValueTask<bool> RemovePasskeyAsync(Guid panelUserId, byte[] credentialId, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc />
        public ValueTask<bool> DeleteCredentialAsync(Guid panelUserId, Guid credentialId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(true);

        /// <summary>
        /// Checks whether <paramref name="panelUserId"/> matches the configured owner.
        /// </summary>
        /// <param name="panelUserId">The panel user identifier.</param>
        /// <returns><see langword="true"/> when matched; otherwise, <see langword="false"/>.</returns>
        private bool MatchesUser(Guid panelUserId) => !assignedUserId.HasValue || assignedUserId.Value == panelUserId;
    }

    /// <summary>
    /// Stub <see cref="IPanelUserStore"/> backed by an in-memory user list.
    /// </summary>
    /// <param name="users">The initial user list.</param>
    private sealed class StubPanelUserStore(List<PanelUser> users) : IPanelUserStore
    {
        /// <inheritdoc />
        public ValueTask<bool> HasAnyUsersAsync(CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(users.Count > 0);

        /// <inheritdoc />
        public ValueTask<bool> HasRootUserAsync(CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(users.Any(static u => u.IsRoot));

        /// <inheritdoc />
        public ValueTask<PanelUser?> GetByIdAsync(Guid userId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(users.FirstOrDefault(u => u.Id == userId));

        /// <inheritdoc />
        public ValueTask<PanelUser?> GetByLoginIdentityAsync(string providerId, string providerUserId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<PanelUser?>(null);

        /// <inheritdoc />
        public ValueTask<IReadOnlyList<PanelUser>> GetAllUsersAsync(CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<PanelUser>>(users);

        /// <inheritdoc />
        public ValueTask<IReadOnlyList<UserLoginIdentity>> GetLoginIdentitiesAsync(Guid panelUserId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<UserLoginIdentity>>([]);

        /// <inheritdoc />
        public ValueTask<PanelUser> CreateUserAsync(PanelUser user, UserLoginIdentity? initialIdentity = null, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(user);

        /// <inheritdoc />
        public ValueTask<PanelUser> UpdateUserAsync(PanelUser user, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(user);

        /// <inheritdoc />
        public ValueTask<UserLoginIdentity> LinkLoginIdentityAsync(UserLoginIdentity identity, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(identity);

        /// <inheritdoc />
        public ValueTask<bool> UnlinkLoginIdentityAsync(Guid panelUserId, string providerId, string providerUserId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(false);

        /// <inheritdoc />
        public ValueTask<AccountLockoutState> RecordFailedAuthAttemptAsync(Guid userId, DateTimeOffset nowUtc, AccountLockoutPolicy policy, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(new AccountLockoutState(false, 0, null, 0));

        /// <inheritdoc />
        public ValueTask<bool> ClearLockoutAsync(Guid userId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(false);
    }

    /// <summary>
    /// Stub <see cref="IPlatformOAuthProvider"/> for bUnit tests.
    /// </summary>
    /// <param name="platformId">The platform identifier.</param>
    private sealed class StubPlatformOAuthProvider(string platformId) : IPlatformOAuthProvider
    {
        /// <inheritdoc />
        public string PlatformId => platformId;

        /// <inheritdoc />
        public IReadOnlyList<string> DefaultLoginScopes => ["openid", "user:read:email"];

        /// <inheritdoc />
        public IReadOnlyList<string> DefaultBroadcasterScopes => ["chat:read", "chat:edit"];

        /// <inheritdoc />
        public IReadOnlyList<string> DefaultBotScopes => ["user:bot", "chat:read"];

        /// <inheritdoc />
        public Uri BuildAuthorizationUri(
            string clientId,
            Uri redirectUri,
            IReadOnlyCollection<string>? scopes,
            string state,
            bool forceVerify = false,
            string? nonce = null,
            string? codeChallenge = null,
            string? codeChallengeMethod = null) =>
            new("https://example.invalid/oauth/authorize");

        /// <inheritdoc />
        public ValueTask<PlatformOAuthTokenResult> ExchangeCodeAsync(
            string clientId,
            string? clientSecret,
            string code,
            Uri redirectUri,
            string? expectedNonce = null,
            string? codeVerifier = null,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        /// <inheritdoc />
        public ValueTask<PlatformOAuthTokenResult> RefreshTokenAsync(
            string clientId,
            string? clientSecret,
            string refreshToken,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        /// <inheritdoc />
        public ValueTask<PlatformTokenValidationResult> ValidateTokenAsync(string accessToken, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        /// <inheritdoc />
        public ValueTask RevokeTokenAsync(string clientId, string token, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }

    /// <summary>
    /// Stub <see cref="IExternalOidcProviderStore"/> returning a fixed provider list.
    /// </summary>
    /// <param name="providers">The configured providers.</param>
    private sealed class StubOidcProviderStore(IReadOnlyList<ExternalOidcProvider> providers) : IExternalOidcProviderStore
    {
        /// <inheritdoc />
        public ValueTask<ExternalOidcProvider?> GetByIdAsync(Guid providerId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(providers.FirstOrDefault(p => p.Id == providerId));

        /// <inheritdoc />
        public ValueTask<ExternalOidcProvider?> GetBySlugAsync(Guid? workspaceId, string slug, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(providers.FirstOrDefault(p => p.WorkspaceId == workspaceId && string.Equals(p.Slug, slug, StringComparison.OrdinalIgnoreCase)));

        /// <inheritdoc />
        public ValueTask<IReadOnlyList<ExternalOidcProvider>> GetProvidersAsync(Guid? workspaceId, bool enabledOnly = false, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<ExternalOidcProvider>>([.. providers.Where(p => p.WorkspaceId == workspaceId && (!enabledOnly || p.IsEnabled))]);

        /// <inheritdoc />
        public ValueTask<ExternalOidcProvider> UpsertAsync(ExternalOidcProvider provider, string? plaintextClientSecret = null, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(provider);

        /// <inheritdoc />
        public ValueTask<(bool Success, string? ClientSecret, CredentialStatus Status)> TryGetClientSecretAsync(Guid providerId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<(bool, string?, CredentialStatus)>((false, null, CredentialStatus.Active));

        /// <inheritdoc />
        public ValueTask<bool> DeleteAsync(Guid providerId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(false);
    }

    /// <summary>
    /// Stub <see cref="IBootstrapTokenService"/> for <see cref="Setup"/> rendering tests.
    /// </summary>
    private sealed class StubBootstrapTokenService : IBootstrapTokenService
    {
        /// <inheritdoc />
        public BootstrapTokenRequestResult RequestOrReuseActiveToken() => new(true, "bootstrap-token-sample", null);

        /// <inheritdoc />
        public string GetOrCreateToken() => "bootstrap-token-sample";

        /// <inheritdoc />
        public bool ValidateToken(string candidate) => false;

        /// <inheritdoc />
        public void Invalidate()
        {
        }
    }

    /// <summary>
    /// Stub <see cref="IInstanceOAuthConfigService"/> for <see cref="AdminAuth"/> rendering tests.
    /// </summary>
    private sealed class StubInstanceOAuthConfigService : IInstanceOAuthConfigService
    {
        /// <inheritdoc />
        public ValueTask<PlatformOAuthAppCredentials?> GetAsync(string platformId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<PlatformOAuthAppCredentials?>(null);

        /// <inheritdoc />
        public ValueTask<IReadOnlyDictionary<string, PlatformOAuthAppCredentials>> GetAllAsync(CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyDictionary<string, PlatformOAuthAppCredentials>>(new Dictionary<string, PlatformOAuthAppCredentials>(StringComparer.OrdinalIgnoreCase));

        /// <inheritdoc />
        public ValueTask SetAsync(string platformId, PlatformOAuthAppCredentials credentials, CancellationToken cancellationToken = default) =>
            ValueTask.CompletedTask;

        /// <inheritdoc />
        public ValueTask<bool> RemoveAsync(string platformId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(false);
    }

    /// <summary>
    /// Switchable <see cref="IWorkspaceSessionContext"/> emitting <see cref="WorkspaceChanged"/> when switched.
    /// </summary>
    /// <param name="initial">The initial active workspace.</param>
    private sealed class SwitchableWorkspaceSessionContext(AccessibleWorkspace initial) : IWorkspaceSessionContext
    {
        /// <inheritdoc />
        public Guid? ActiveWorkspaceId => this.ActiveWorkspace?.Workspace.Id;

        /// <inheritdoc />
        public AccessibleWorkspace? ActiveWorkspace { get; private set; } = initial;

        /// <inheritdoc />
        public IReadOnlyList<AccessibleWorkspace> AccessibleWorkspaces =>
            this.ActiveWorkspace is null ? [] : [this.ActiveWorkspace];

        /// <inheritdoc />
        public event EventHandler? WorkspaceChanged;

        /// <summary>
        /// Switches the active workspace and raises <see cref="WorkspaceChanged"/>.
        /// </summary>
        /// <param name="next">The next active workspace.</param>
        public void SwitchTo(AccessibleWorkspace next)
        {
            this.ActiveWorkspace = next;
            this.WorkspaceChanged?.Invoke(this, EventArgs.Empty);
        }

        /// <inheritdoc />
        public ValueTask InitializeAsync(CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc />
        public ValueTask<bool> SelectWorkspaceAsync(Guid workspaceId, CancellationToken cancellationToken = default) => ValueTask.FromResult(true);

        /// <inheritdoc />
        public ValueTask RefreshAsync(CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
    }

    /// <summary>
    /// Stub <see cref="IWorkspaceStore"/> for <see cref="WorkspacePlatforms"/> rendering tests.
    /// </summary>
    /// <param name="workspaces">Workspaces in store.</param>
    /// <param name="platforms">Workspace platforms in store.</param>
    private sealed class StubWorkspaceStore(List<Workspace> workspaces, List<WorkspacePlatform> platforms) : IWorkspaceStore
    {
        /// <inheritdoc />
        public ValueTask<Workspace?> GetByIdAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(workspaces.FirstOrDefault(w => w.Id == workspaceId));

        /// <inheritdoc />
        public ValueTask<IReadOnlyList<Workspace>> GetByOwnerAsync(Guid ownerUserId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<Workspace>>([.. workspaces.Where(w => w.OwnerUserId == ownerUserId)]);

        /// <inheritdoc />
        public ValueTask<IReadOnlyList<Workspace>> GetAllAsync(CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<Workspace>>(workspaces);

        /// <inheritdoc />
        public ValueTask<Workspace> CreateWorkspaceAsync(Workspace workspace, WorkspacePlatform? primaryPlatform = null, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(workspace);

        /// <inheritdoc />
        public ValueTask<Workspace> UpdateWorkspaceAsync(Workspace workspace, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(workspace);

        /// <inheritdoc />
        public ValueTask<bool> DeleteWorkspaceAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(false);

        /// <inheritdoc />
        public ValueTask<IReadOnlyList<WorkspacePlatform>> GetPlatformsAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<WorkspacePlatform>>([.. platforms.Where(p => p.WorkspaceId == workspaceId)]);

        /// <inheritdoc />
        public ValueTask<WorkspacePlatform?> GetPlatformAsync(Guid workspaceId, string platformId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(platforms.FirstOrDefault(p => p.WorkspaceId == workspaceId && string.Equals(p.PlatformId, platformId, StringComparison.OrdinalIgnoreCase)));

        /// <inheritdoc />
        public ValueTask<WorkspacePlatform> UpsertPlatformAsync(WorkspacePlatform platform, string? plaintextCustomClientSecret = null, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(platform);

        /// <inheritdoc />
        public ValueTask<WorkspacePlatform> SetCustomOAuthAppAsync(
            Guid workspaceId,
            string platformId,
            string? clientId,
            string? clientSecret,
            Uri? redirectUri = null,
            bool clearClientSecret = false,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        /// <inheritdoc />
        public ValueTask<PlatformOAuthAppCredentials?> GetCustomOAuthAppAsync(Guid workspaceId, string platformId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<PlatformOAuthAppCredentials?>(null);

        /// <inheritdoc />
        public ValueTask<bool> RemovePlatformAsync(Guid workspaceId, string platformId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(false);
    }

    /// <summary>
    /// Stub <see cref="IPlatformCredentialStore"/> for <see cref="WorkspacePlatforms"/> rendering tests.
    /// </summary>
    private sealed class StubCredentialStore : IPlatformCredentialStore
    {
        /// <inheritdoc />
        public ValueTask<PlatformCredential?> GetCredentialRecordAsync(Guid? workspaceId, string platformId, TokenRole tokenRole, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<PlatformCredential?>(null);

        /// <inheritdoc />
        public ValueTask<IReadOnlyList<PlatformCredential>> GetCredentialsForWorkspaceAsync(Guid? workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<PlatformCredential>>([]);

        /// <inheritdoc />
        public ValueTask<IReadOnlyList<PlatformCredential>> GetAllCredentialsAsync(CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<PlatformCredential>>([]);

        /// <inheritdoc />
        public ValueTask<(bool Found, CredentialStatus Status, PlatformTokenPayload? Payload)> TryGetTokenAsync(
            Guid? workspaceId,
            string platformId,
            TokenRole tokenRole,
            CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<(bool, CredentialStatus, PlatformTokenPayload?)>((false, CredentialStatus.Revoked, null));

        /// <inheritdoc />
        public ValueTask<PlatformCredential> SaveTokenAsync(
            Guid? workspaceId,
            string platformId,
            TokenRole tokenRole,
            PlatformTokenPayload payload,
            CredentialStatus status = CredentialStatus.Active,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        /// <inheritdoc />
        public ValueTask<bool> UpdateStatusAsync(Guid? workspaceId, string platformId, TokenRole tokenRole, CredentialStatus status, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(false);

        /// <inheritdoc />
        public ValueTask<bool> DeleteTokenAsync(Guid? workspaceId, string platformId, TokenRole tokenRole, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(false);
    }

    /// <summary>
    /// Stub <see cref="IPermissionStore"/> for <see cref="WorkspacePlatforms"/> rendering tests.
    /// </summary>
    /// <param name="ws">The workspace.</param>
    private sealed class StubPermissionStore(Workspace ws) : IPermissionStore
    {
        /// <inheritdoc />
        public ValueTask<IReadOnlyList<PermissionGroup>> GetGroupsAsync(Guid? workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<PermissionGroup>>([]);

        /// <inheritdoc />
        public ValueTask<IReadOnlyList<PermissionGrant>> GetGrantsAsync(Guid groupId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<PermissionGrant>>([]);

        /// <inheritdoc />
        public ValueTask<PermissionState> EvaluatePermissionAsync(Guid workspaceId, IReadOnlyCollection<Guid> groupIds, string permissionKey, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(PermissionState.Inherit);

        /// <inheritdoc />
        public ValueTask<Workspace?> GetWorkspaceAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<Workspace?>(workspaceId == ws.Id ? ws : null);

        /// <inheritdoc />
        public ValueTask<IReadOnlyList<PermissionGroup>> GetGlobalGroupsForWorkspaceAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<PermissionGroup>>([]);

        /// <inheritdoc />
        public ValueTask AssignWorkspaceToGlobalGroupAsync(Guid workspaceId, Guid globalGroupId, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc />
        public ValueTask RemoveWorkspaceFromGlobalGroupAsync(Guid workspaceId, Guid globalGroupId, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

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
        public ValueTask<PermissionGroup> UpsertGroupAsync(PermissionGroup group, CancellationToken cancellationToken = default) => ValueTask.FromResult(group);

        /// <inheritdoc />
        public ValueTask DeleteGroupAsync(Guid groupId, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc />
        public ValueTask SetGrantAsync(Guid groupId, string permissionKey, PermissionState state, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc />
        public ValueTask SetGrantsBatchAsync(Guid groupId, IReadOnlyDictionary<string, PermissionState> grants, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc />
        public ValueTask<PermissionGroup> SeedDefaultGlobalGroupAsync(IReadOnlyCollection<string>? enabledDangerousFeatureKeys = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc />
        public ValueTask<IReadOnlyList<PermissionGroupMember>> GetGroupMembersAsync(Guid groupId, CancellationToken cancellationToken = default) => ValueTask.FromResult<IReadOnlyList<PermissionGroupMember>>([]);

        /// <inheritdoc />
        public ValueTask AddGroupMemberAsync(PermissionGroupMember member, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc />
        public ValueTask RemoveGroupMemberAsync(Guid groupId, string platformId, string platformUserId, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc />
        public ValueTask SetUserOverrideAsync(UserPermissionOverride userOverride, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc />
        public ValueTask UpsertRoleRosterAsync(WorkspacePlatformRoleRoster entry, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc />
        public ValueTask SeedBuiltInWorkspaceGroupsAsync(Guid workspaceId, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
    }

    /// <summary>
    /// Stub <see cref="IWorkspaceAccessService"/> for <see cref="MfaPolicyService"/>.
    /// </summary>
    /// <param name="accessMap">Workspace access mapping.</param>
    /// <param name="workspaceStore">Workspace store.</param>
    private sealed class StubWorkspaceAccessService(
        Dictionary<Guid, HashSet<Guid>> accessMap,
        IWorkspaceStore workspaceStore) : IWorkspaceAccessService
    {
        /// <inheritdoc />
        public async ValueTask<IReadOnlyList<AccessibleWorkspace>> GetAccessibleWorkspacesAsync(
            PanelUser user,
            IReadOnlyList<UserLoginIdentity> identities,
            IReadOnlyCollection<string>? oidcGroupClaims = null,
            string? authProvider = null,
            bool isMfaVerified = false,
            CancellationToken cancellationToken = default)
        {
            if (!accessMap.TryGetValue(user.Id, out HashSet<Guid>? ids))
            {
                return [];
            }

            List<AccessibleWorkspace> list = [];
            foreach (Guid wsId in ids)
            {
                Workspace? ws = await workspaceStore.GetByIdAsync(wsId, cancellationToken).ConfigureAwait(false);
                if (ws is not null)
                {
                    IReadOnlyList<WorkspacePlatform> plats = await workspaceStore.GetPlatformsAsync(wsId, cancellationToken).ConfigureAwait(false);
                    list.Add(new AccessibleWorkspace(ws, ws.OwnerUserId == user.Id, plats));
                }
            }

            return list;
        }

        /// <inheritdoc />
        public ValueTask<bool> CanAccessWorkspaceAsync(
            Guid workspaceId,
            PanelUser user,
            IReadOnlyList<UserLoginIdentity> identities,
            IReadOnlyCollection<string>? oidcGroupClaims = null,
            string? authProvider = null,
            bool isMfaVerified = false,
            CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(accessMap.TryGetValue(user.Id, out HashSet<Guid>? ids) && ids.Contains(workspaceId));

        /// <inheritdoc />
        public ValueTask<bool> HasPermissionInWorkspaceAsync(
            Guid workspaceId,
            PanelUser user,
            IReadOnlyList<UserLoginIdentity> identities,
            string permissionKey,
            IReadOnlyCollection<string>? oidcGroupClaims = null,
            CancellationToken cancellationToken = default) =>
            this.CanAccessWorkspaceAsync(workspaceId, user, identities, oidcGroupClaims, cancellationToken: cancellationToken);
    }

    /// <summary>
    /// Stub <see cref="IStreamActionsLocalizer"/> returning configured strings or falling back to keys.
    /// </summary>
    /// <param name="strings">Keyed strings in <c>module:key</c> format.</param>
    private sealed class StubStreamActionsLocalizer(IReadOnlyDictionary<string, string> strings) : IStreamActionsLocalizer
    {
        /// <inheritdoc />
        public LocalizedString this[string name] => strings.TryGetValue(name, out string? v) ? new(name, v, false) : new(name, name, true);

        /// <inheritdoc />
        public LocalizedString this[string name, params object[] arguments] => this[name];

        /// <inheritdoc />
        public IEnumerable<LocalizedString> GetAllStrings(bool includeParentCultures) => [];

        /// <inheritdoc />
        public ValueTask<string?> GetStringAsync(Guid workspaceId, string module, string key, string? cultureOverride = null, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(strings.GetValueOrDefault($"{module}:{key}"));

        /// <inheritdoc />
        public ValueTask<string> GetUiStringAsync(Guid? workspaceId, string module, string key, string? cultureOverride = null, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(strings.TryGetValue($"{module}:{key}", out string? v) ? v : key);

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
        public ValueTask SetWorkspaceOverrideAsync(Guid workspaceId, string module, string key, string value, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc />
        public ValueTask<bool> RemoveWorkspaceOverrideAsync(Guid workspaceId, string module, string key, CancellationToken cancellationToken = default) => ValueTask.FromResult(false);

        /// <inheritdoc />
        public ValueTask SetWorkspaceCommandTriggersAsync(Guid workspaceId, string commandId, IReadOnlyCollection<string> triggers, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc />
        public ValueTask InvalidateWorkspaceCacheAsync(Guid workspaceId, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc />
        public ValueTask<IReadOnlyList<string>> GetAvailableCulturesAsync(CancellationToken cancellationToken = default) => ValueTask.FromResult<IReadOnlyList<string>>(["en-US"]);

        /// <inheritdoc />
        public void ReloadCatalogs()
        {
        }
    }

    /// <summary>
    /// Stub <see cref="IPermissionService"/> allowing only a fixed set of permission keys.
    /// </summary>
    /// <param name="allowedKeys">Allowed permission keys.</param>
    private sealed class SelectivePermissionService(IReadOnlyCollection<string> allowedKeys) : IPermissionService
    {
        /// <summary>
        /// Case-insensitive set of allowed permission keys.
        /// </summary>
        private readonly HashSet<string> _allowed = new(allowedKeys, StringComparer.OrdinalIgnoreCase);

        /// <inheritdoc />
        public ValueTask<PermissionEvaluationResult> EvaluateAsync(Guid workspaceId, PlatformUserIdentity actor, string permissionKey, CancellationToken cancellationToken = default)
        {
            bool allowed = this._allowed.Contains(permissionKey);
            return ValueTask.FromResult(new PermissionEvaluationResult(allowed, allowed ? PermissionState.Allow : PermissionState.Deny, "Selective"));
        }

        /// <inheritdoc />
        public ValueTask<bool> IsAllowedAsync(Guid workspaceId, PlatformUserIdentity actor, string permissionKey, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._allowed.Contains(permissionKey));

        /// <inheritdoc />
        public ValueTask InvalidateWorkspaceAsync(Guid workspaceId, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc />
        public ValueTask InvalidateGlobalAsync(CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc />
        public ValueTask<PermissionAuditBreakdown> ExplainWorkspacePermissionAsync(Guid workspaceId, string permissionKey, bool viewerIsRootOrGlobalAdmin = true, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc />
        public ValueTask<IReadOnlyList<PermissionAuditBreakdown>> ExplainWorkspacePermissionsAsync(Guid workspaceId, bool viewerIsRootOrGlobalAdmin = true, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc />
        public ValueTask<PermissionAuditBreakdown> ExplainUserPermissionAsync(Guid workspaceId, PlatformUserIdentity actor, string permissionKey, bool viewerIsRootOrGlobalAdmin = false, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc />
        public ValueTask<IReadOnlyList<PermissionAuditBreakdown>> ExplainUserPermissionsAsync(Guid workspaceId, PlatformUserIdentity actor, bool viewerIsRootOrGlobalAdmin = false, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc />
        public ValueTask<WorkspaceResourceQuotas> GetEffectiveResourceQuotasAsync(Guid workspaceId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }

    /// <summary>
    /// Stub <see cref="IPanelSessionService"/> tracking active and revoked sessions for <see cref="AdminAuth"/> tests.
    /// </summary>
    private sealed class StubPanelSessionService : IPanelSessionService
    {
        /// <summary>
        /// In-memory map of panel user sessions keyed by session identifier.
        /// </summary>
        private readonly Dictionary<Guid, PanelUserSession> _sessions = [];

        /// <summary>
        /// Seeds an active unrevoked session for <paramref name="panelUserId"/>.
        /// </summary>
        /// <param name="panelUserId">The panel user identifier.</param>
        /// <param name="sessionId">The session identifier.</param>
        public void SeedActiveSession(Guid panelUserId, Guid sessionId) =>
            this._sessions[sessionId] = new PanelUserSession
            {
                Id = sessionId,
                PanelUserId = panelUserId,
                ProviderId = "twitch",
                CreatedAtUtc = DateTimeOffset.UtcNow,
                LastSeenAtUtc = DateTimeOffset.UtcNow,
            };

        /// <summary>
        /// Returns whether <paramref name="sessionId"/> exists and has not been revoked.
        /// </summary>
        /// <param name="sessionId">The session identifier.</param>
        /// <returns><see langword="true"/> if active; otherwise, <see langword="false"/>.</returns>
        public bool IsSessionActive(Guid sessionId) =>
            this._sessions.TryGetValue(sessionId, out PanelUserSession? session) && session.RevokedAtUtc is null;

        /// <inheritdoc />
        public ValueTask<PanelUserSession> CreateSessionAsync(
            Guid panelUserId,
            string providerId,
            string? remoteIpAddress = null,
            string? userAgent = null,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        /// <inheritdoc />
        public ValueTask<PanelUserSession?> GetSessionAsync(Guid sessionId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._sessions.GetValueOrDefault(sessionId));

        /// <inheritdoc />
        public ValueTask<IReadOnlyList<PanelUserSession>> GetActiveSessionsForUserAsync(Guid panelUserId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<PanelUserSession>>([.. this._sessions.Values.Where(s => s.PanelUserId == panelUserId && s.RevokedAtUtc is null)]);

        /// <inheritdoc />
        public ValueTask<bool> IsSessionValidAsync(Guid sessionId, Guid? expectedPanelUserId = null, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(
                this._sessions.TryGetValue(sessionId, out PanelUserSession? session)
                && session.RevokedAtUtc is null
                && (!expectedPanelUserId.HasValue || session.PanelUserId == expectedPanelUserId.Value));

        /// <inheritdoc />
        public ValueTask<bool> RevokeSessionAsync(Guid sessionId, CancellationToken cancellationToken = default)
        {
            if (!this._sessions.TryGetValue(sessionId, out PanelUserSession? session) || session.RevokedAtUtc is not null)
            {
                return ValueTask.FromResult(false);
            }

            session.RevokedAtUtc = DateTimeOffset.UtcNow;
            return ValueTask.FromResult(true);
        }

        /// <inheritdoc />
        public ValueTask<int> RevokeOtherSessionsAsync(Guid currentUserId, Guid currentSessionId, CancellationToken cancellationToken = default)
        {
            int count = 0;
            foreach (PanelUserSession session in this._sessions.Values.Where(s => s.PanelUserId == currentUserId && s.Id != currentSessionId && s.RevokedAtUtc is null))
            {
                session.RevokedAtUtc = DateTimeOffset.UtcNow;
                count++;
            }

            return ValueTask.FromResult(count);
        }

        /// <inheritdoc />
        public ValueTask<int> RevokeAllSessionsForUserAsync(Guid targetUserId, CancellationToken cancellationToken = default)
        {
            int count = 0;
            foreach (PanelUserSession session in this._sessions.Values.Where(s => s.PanelUserId == targetUserId && s.RevokedAtUtc is null))
            {
                session.RevokedAtUtc = DateTimeOffset.UtcNow;
                count++;
            }

            return ValueTask.FromResult(count);
        }
    }

    #endregion
}
