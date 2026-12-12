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
using Microsoft.Extensions.Caching.Hybrid;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using StreamActions.Core.Auth;
using StreamActions.Core.Entities.Auth;
using StreamActions.Core.Entities.Configuration;
using StreamActions.Core.Entities.Permissions;
using StreamActions.Core.Entities.Workspaces;
using StreamActions.Core.Events;
using StreamActions.Core.Permissions;
using StreamActions.Core.Workspaces;
using StreamActions.Web.Components.Pages;
using StreamActions.Web.Security;
using System.Security.Claims;
using Xunit;

namespace StreamActions.Web.Tests;

/// <summary>
/// bUnit tests verifying the responsive CSS design system retrofit and mobile card templates
/// across <see cref="Permissions"/> and <see cref="GlobalPermissions"/>.
/// </summary>
public sealed class ResponsivePermissionsRetrofitTests
{
    #region Permissions

    /// <summary>
    /// Verifies that <see cref="Permissions"/> renders responsive mobile cards, design-system classes,
    /// zero inline styles, and functional mobile controls across List, View, Edit, and User Audit modes.
    /// </summary>
    [Fact]
    [Trait("Member", "Permissions")]
    public async Task Permissions_ResponsiveRetrofit_RendersMobileCardsZeroInlineStylesAndSavesMobileSelectEdits()
    {
        Guid wsId = Guid.NewGuid();
        Guid modsGroupId = Guid.NewGuid();
        Guid vipsGroupId = Guid.NewGuid();
        Workspace ws = new() { Id = wsId, OwnerUserId = Guid.NewGuid(), Name = "Responsive Channel", PrimaryPlatformId = "twitch" };

        RetrofitPermissionStore permStore = new(ws);
        permStore.WorkspaceGroups.Add(new PermissionGroup
        {
            Id = modsGroupId,
            WorkspaceId = wsId,
            Name = "Moderators",
            MappedPlatformDesignation = "moderator",
        });
        permStore.WorkspaceGroups.Add(new PermissionGroup
        {
            Id = vipsGroupId,
            WorkspaceId = wsId,
            Name = "Custom VIPs",
        });
        permStore.GroupMembers.Add(new PermissionGroupMember
        {
            Id = Guid.NewGuid(),
            GroupId = vipsGroupId,
            PlatformId = "twitch",
            PlatformUserId = "101",
            LastKnownUsername = "vip_one",
        });
        permStore.Grants.Add(new PermissionGrant
        {
            Id = Guid.NewGuid(),
            GroupId = modsGroupId,
            PermissionKey = BuiltInPermissionKeys.ModerationTimeout,
            State = PermissionState.Allow,
        });

        using RetrofitHarness harness = new(permStore, ws, isRoot: false);
        IRenderedComponent<Permissions> component = harness.Context.Render<Permissions>();

        // List mode: zero inline styles, mobile card container present, single desktop + single mobile group selectors.
        component.WaitForAssertion(() =>
        {
            _ = component.FindAll("[style]").Should().BeEmpty();
            _ = component.FindAll("[data-datatable-grid='workspace-groups-grid'] .sa-datatable-mobile-cards").Should().ContainSingle();
            _ = component.FindAll($"[data-group-view='{vipsGroupId}']").Should().ContainSingle();
            _ = component.FindAll($"[data-mobile-group-view='{vipsGroupId}']").Should().ContainSingle();
            _ = component.FindAll($"[data-mobile-group-edit='{vipsGroupId}']").Should().ContainSingle();
            _ = component.FindAll($"[data-mobile-group-delete='{vipsGroupId}']").Should().ContainSingle();
            _ = component.FindAll($"[data-mobile-group-delete='{modsGroupId}']").Should().BeEmpty();
        }, BunitInteractionExtensions.DefaultWaitTimeout);

        // Transition to View mode using the mobile View button -> both view grids render mobile cards with zero inline styles.
        await component.ClickElementAsync($"[data-mobile-group-view='{vipsGroupId}']");
        component.WaitForAssertion(() =>
        {
            _ = component.Find("[data-permissions-mode='View']").Should().NotBeNull();
            _ = component.FindAll("[style]").Should().BeEmpty();
            _ = component.FindAll("[data-datatable-grid='view-group-permissions-grid'] .sa-datatable-mobile-cards").Should().ContainSingle();
            _ = component.FindAll("[data-datatable-grid='view-group-members-grid'] .sa-datatable-mobile-cards").Should().ContainSingle();
            _ = component.FindAll("[data-mobile-remove-member='twitch:101']").Should().ContainSingle();
        }, BunitInteractionExtensions.DefaultWaitTimeout);

        // Transition to Edit mode -> bulk toolbars, sticky save bar without inline style, and mobile permission select.
        await component.ClickElementAsync("[data-enter-edit-mode='true']");
        component.WaitForAssertion(() =>
        {
            _ = component.Find("[data-permissions-mode='Edit']").Should().NotBeNull();
            _ = component.FindAll("[style]").Should().BeEmpty();
            _ = component.FindAll(".sa-bulk-page-toolbar").Should().ContainSingle();
            _ = component.FindAll(".sa-bulk-categories-toolbar").Should().ContainSingle();
            _ = component.FindAll(".sa-bulk-category-group").Should().NotBeEmpty();

            IElement stickyBar = component.Find("[data-sticky-save-bar='true']");
            _ = stickyBar.HasAttribute("style").Should().BeFalse();
            _ = component.Find("[data-save-permissions='true']").HasAttribute("disabled").Should().BeTrue();
            _ = component.FindAll("[data-datatable-grid='edit-group-permissions-grid'] .sa-datatable-mobile-cards").Should().ContainSingle();
        }, BunitInteractionExtensions.DefaultWaitTimeout);

        // Change permission using mobile select -> marks dirty, enables sticky save bar, and persists via batch save.
        await component.InvokeAsync(() => component.Find("#permissions-search").InputAsync(new ChangeEventArgs { Value = BuiltInPermissionKeys.FeatureSoundboard }));
        component.WaitForAssertion(() =>
            _ = component.FindAll($"select[data-permission-select='{BuiltInPermissionKeys.FeatureSoundboard}']").Should().ContainSingle(),
            BunitInteractionExtensions.DefaultWaitTimeout);
        await component.ChangeElementAsync($"select[data-mobile-permission-select='{BuiltInPermissionKeys.FeatureSoundboard}']", nameof(PermissionState.Allow));

        component.WaitForAssertion(() =>
        {
            _ = component.Find("[data-unsaved-changes-count]").GetAttribute("data-unsaved-changes-count").Should().Be("1");
            _ = component.Find("[data-save-permissions='true']").HasAttribute("disabled").Should().BeFalse();
            _ = component.Find($"[data-mobile-permission-row='{BuiltInPermissionKeys.FeatureSoundboard}']").GetAttribute("data-mobile-permission-modified")
                .Should().Be("true");
        }, BunitInteractionExtensions.DefaultWaitTimeout);

        await component.ClickElementAsync("[data-save-permissions='true']");
        _ = permStore.SetGrantsBatchCalls.Should().ContainSingle();
        _ = permStore.SetGrantsBatchCalls[0].GroupId.Should().Be(vipsGroupId);
        _ = permStore.SetGrantsBatchCalls[0].Grants[BuiltInPermissionKeys.FeatureSoundboard].Should().Be(PermissionState.Allow);

        // Return to List mode and launch User Audit -> stacked .sa-audit-explain-card mobile cards with expandable breakdown.
        await component.ClickElementAsync("[data-back-to-groups='true']");
        await component.InvokeAsync(() => component.Find("#permissions-search").InputAsync(new ChangeEventArgs { Value = string.Empty }));
        await component.ChangeElementAsync("[data-audit-platform-id='true']", "twitch");
        await component.ChangeElementAsync("[data-audit-user-id='true']", "101");
        await component.ChangeElementAsync("[data-audit-username='true']", "vip_one");
        await component.ChangeElementAsync("[data-audit-designation='Moderator']", true);
        await component.ClickElementAsync("[data-launch-user-audit='true']");

        component.WaitForAssertion(() =>
        {
            _ = component.Find("[data-permissions-mode='View']").Should().NotBeNull();
            _ = component.FindAll("[style]").Should().BeEmpty();
            _ = component.FindAll("[data-datatable-grid='user-audit-grid'] .sa-datatable-mobile-cards").Should().ContainSingle();
            _ = component.FindAll("[data-datatable-grid='user-audit-grid'] .sa-audit-explain-card").Should().NotBeEmpty();
        }, BunitInteractionExtensions.DefaultWaitTimeout);

        await component.InvokeAsync(() => component.Find("#permissions-search").InputAsync(new ChangeEventArgs { Value = BuiltInPermissionKeys.ModerationTimeout }));
        component.WaitForAssertion(() =>
        {
            _ = component.FindAll($"details[data-audit-breakdown='{BuiltInPermissionKeys.ModerationTimeout}']").Should().ContainSingle();
            _ = component.Find($"details[data-mobile-audit-breakdown='{BuiltInPermissionKeys.ModerationTimeout}']").TextContent
                .Should().Contain("Moderators");
        }, BunitInteractionExtensions.DefaultWaitTimeout);
    }

    #endregion

    #region GlobalPermissions

    /// <summary>
    /// Verifies that <see cref="GlobalPermissions"/> renders responsive mobile cards, design-system classes,
    /// zero inline styles, and functional mobile controls across List, View, Edit, and Workspace Audit modes.
    /// </summary>
    [Fact]
    [Trait("Member", "GlobalPermissions")]
    public async Task GlobalPermissions_ResponsiveRetrofit_RendersMobileCardsZeroInlineStylesAndSavesMobileSelectEdits()
    {
        Guid wsId = Guid.NewGuid();
        Guid defaultPlanId = Guid.NewGuid();
        Guid proPlanId = Guid.NewGuid();
        Workspace ws = new() { Id = wsId, OwnerUserId = Guid.NewGuid(), Name = "Responsive Partner", PrimaryPlatformId = "twitch" };

        RetrofitWorkspaceStore workspaceStore = new();
        workspaceStore.Workspaces[wsId] = ws;

        RetrofitPermissionStore permStore = new(ws);
        permStore.GlobalGroups[defaultPlanId] = new PermissionGroup
        {
            Id = defaultPlanId,
            WorkspaceId = null,
            Name = PermissionCategories.DefaultWorkspacePlanGroupName,
        };
        permStore.GlobalGroups[proPlanId] = new PermissionGroup
        {
            Id = proPlanId,
            WorkspaceId = null,
            Name = "Pro Tier",
        };
        permStore.WorkspaceGlobalAssignments.Add(new WorkspaceGlobalGroupAssignment
        {
            Id = Guid.NewGuid(),
            WorkspaceId = wsId,
            GlobalGroupId = proPlanId,
        });
        permStore.Grants.Add(new PermissionGrant
        {
            Id = Guid.NewGuid(),
            GroupId = proPlanId,
            PermissionKey = BuiltInPermissionKeys.FeatureCustomCommands,
            State = PermissionState.Deny,
        });

        using RetrofitHarness harness = new(permStore, ws, isRoot: true, workspaceStore: workspaceStore);
        IRenderedComponent<GlobalPermissions> component = harness.Context.Render<GlobalPermissions>();

        // List mode: zero inline styles, mobile cards present, desktop + mobile selectors separated.
        component.WaitForAssertion(() =>
        {
            _ = component.FindAll("[style]").Should().BeEmpty();
            _ = component.FindAll("[data-datatable-grid='global-groups-grid'] .sa-datatable-mobile-cards").Should().ContainSingle();
            _ = component.FindAll($"[data-group-view='{proPlanId}']").Should().ContainSingle();
            _ = component.FindAll($"[data-mobile-group-view='{proPlanId}']").Should().ContainSingle();
            _ = component.FindAll($"[data-mobile-group-edit='{proPlanId}']").Should().ContainSingle();
            _ = component.FindAll($"[data-mobile-group-delete='{proPlanId}']").Should().ContainSingle();
            _ = component.FindAll($"[data-mobile-group-delete='{defaultPlanId}']").Should().BeEmpty();
        }, BunitInteractionExtensions.DefaultWaitTimeout);

        // View mode via mobile button -> renders both permissions and workspaces mobile cards, including globally-gated indicator.
        await component.ClickElementAsync($"[data-mobile-group-view='{proPlanId}']");
        component.WaitForAssertion(() =>
        {
            _ = component.Find("[data-permissions-mode='View']").Should().NotBeNull();
            _ = component.FindAll("[style]").Should().BeEmpty();
            _ = component.FindAll("[data-datatable-grid='view-global-group-permissions-grid'] .sa-datatable-mobile-cards").Should().ContainSingle();
            _ = component.FindAll("[data-datatable-grid='view-global-group-permissions-grid'] .globally-gated-feature").Should().NotBeEmpty();
            _ = component.FindAll("[data-datatable-grid='view-global-group-workspaces-grid'] .sa-datatable-mobile-cards").Should().ContainSingle();
            _ = component.FindAll($"[data-mobile-remove-workspace-assignment='{wsId}']").Should().ContainSingle();
        }, BunitInteractionExtensions.DefaultWaitTimeout);

        // Edit mode -> sticky save bar has no inline style, mobile select stages and saves changes.
        await component.ClickElementAsync("[data-enter-edit-mode='true']");
        component.WaitForAssertion(() =>
        {
            _ = component.Find("[data-permissions-mode='Edit']").Should().NotBeNull();
            _ = component.FindAll("[style]").Should().BeEmpty();
            _ = component.Find("[data-sticky-save-bar='true']").HasAttribute("style").Should().BeFalse();
            _ = component.FindAll("[data-datatable-grid='edit-global-group-permissions-grid'] .sa-datatable-mobile-cards").Should().ContainSingle();
        }, BunitInteractionExtensions.DefaultWaitTimeout);

        await component.InvokeAsync(() => component.Find("#global-permissions-search").InputAsync(new ChangeEventArgs { Value = BuiltInPermissionKeys.FeatureCustomOAuthApp }));
        component.WaitForAssertion(() =>
            _ = component.FindAll($"select[data-permission-select='{BuiltInPermissionKeys.FeatureCustomOAuthApp}']").Should().ContainSingle(),
            BunitInteractionExtensions.DefaultWaitTimeout);
        await component.ChangeElementAsync($"select[data-mobile-permission-select='{BuiltInPermissionKeys.FeatureCustomOAuthApp}']", nameof(PermissionState.Allow));

        component.WaitForAssertion(() =>
        {
            _ = component.Find("[data-unsaved-changes-count]").GetAttribute("data-unsaved-changes-count").Should().Be("1");
            _ = component.Find("[data-save-permissions='true']").HasAttribute("disabled").Should().BeFalse();
        }, BunitInteractionExtensions.DefaultWaitTimeout);

        await component.ClickElementAsync("[data-save-permissions='true']");
        _ = permStore.SetGrantsBatchCalls.Should().ContainSingle();
        _ = permStore.SetGrantsBatchCalls[0].GroupId.Should().Be(proPlanId);
        _ = permStore.SetGrantsBatchCalls[0].Grants[BuiltInPermissionKeys.FeatureCustomOAuthApp].Should().Be(PermissionState.Allow);

        // Return to List mode and launch Workspace Audit -> stacked .sa-audit-explain-card mobile cards with expandable breakdown.
        await component.ClickElementAsync("[data-back-to-groups='true']");
        await component.InvokeAsync(() => component.Find("#global-permissions-search").InputAsync(new ChangeEventArgs { Value = string.Empty }));
        await component.ClickElementAsync("[data-launch-workspace-audit='true']");

        component.WaitForAssertion(() =>
        {
            _ = component.Find("[data-permissions-mode='View']").Should().NotBeNull();
            _ = component.FindAll("[style]").Should().BeEmpty();
            _ = component.FindAll("[data-datatable-grid='workspace-audit-grid'] .sa-datatable-mobile-cards").Should().ContainSingle();
            _ = component.FindAll("[data-datatable-grid='workspace-audit-grid'] .sa-audit-explain-card").Should().NotBeEmpty();
        }, BunitInteractionExtensions.DefaultWaitTimeout);

        await component.InvokeAsync(() => component.Find("#global-permissions-search").InputAsync(new ChangeEventArgs { Value = BuiltInPermissionKeys.FeatureCustomCommands }));
        component.WaitForAssertion(() =>
        {
            _ = component.FindAll($"details[data-audit-breakdown='{BuiltInPermissionKeys.FeatureCustomCommands}']").Should().ContainSingle();
            _ = component.Find($"details[data-mobile-audit-breakdown='{BuiltInPermissionKeys.FeatureCustomCommands}']").TextContent
                .Should().Contain("Pro Tier");
        }, BunitInteractionExtensions.DefaultWaitTimeout);
    }

    #endregion

    /// <summary>
    /// Self-contained bUnit test harness for <see cref="Permissions"/> and <see cref="GlobalPermissions"/>.
    /// </summary>
    private sealed class RetrofitHarness : IDisposable
    {
        /// <summary>
        /// Service provider backing the in-memory <see cref="HybridCache"/> instance.
        /// </summary>
        private readonly ServiceProvider _cacheProvider;

        /// <summary>
        /// Initializes a new instance of the <see cref="RetrofitHarness"/> class.
        /// </summary>
        /// <param name="permStore">The permission store backing the component under test.</param>
        /// <param name="workspace">The active workspace.</param>
        /// <param name="isRoot">Whether the authenticated viewer is a Root/Global administrator.</param>
        /// <param name="workspaceStore">Optional workspace store override.</param>
        public RetrofitHarness(
            RetrofitPermissionStore permStore,
            Workspace workspace,
            bool isRoot,
            RetrofitWorkspaceStore? workspaceStore = null)
        {
            ServiceCollection cacheServices = new();
            _ = cacheServices.AddHybridCache();
            this._cacheProvider = cacheServices.BuildServiceProvider();
            HybridCache cache = this._cacheProvider.GetRequiredService<HybridCache>();

            this.EventBus = new InMemoryEventBus(NullLogger<InMemoryEventBus>.Instance);
            this.Registry = new PermissionRegistry();
            this.PermissionService = new PermissionService(permStore, this.Registry, cache, this.EventBus);
            this.Context = new BunitContext();

            PanelUser user = new()
            {
                Id = workspace.OwnerUserId,
                DisplayName = isRoot ? "root_admin" : "streamer_owner",
                IsRoot = isRoot,
                IsGlobalAdmin = isRoot,
            };

            string policy = isRoot ? AuthClaims.RootOrGlobalAdminPolicy : AuthClaims.PanelAuthenticatedPolicy;
            _ = this.Context.AddAuthorization().SetAuthorized(user.DisplayName).SetPolicies(policy, AuthClaims.PanelAuthenticatedPolicy);

            ClaimsPrincipal principal = AuthClaims.BuildClaimsPrincipal(
                user,
                mfaElevatedUntilUtc: DateTimeOffset.UtcNow.AddMinutes(15));
            _ = this.Context.Services.AddSingleton<AuthenticationStateProvider>(new StubAuthStateProvider(principal));
            _ = this.Context.Services.AddSingleton<IWorkspaceSessionContext>(
                new SingleWorkspaceSessionContext(new AccessibleWorkspace(workspace, true, [])));
            _ = this.Context.Services.AddSingleton<IPermissionStore>(permStore);
            _ = this.Context.Services.AddSingleton<IPermissionService>(this.PermissionService);
            _ = this.Context.Services.AddSingleton<IPermissionRegistry>(this.Registry);
            _ = this.Context.Services.AddSingleton<IEventBus>(this.EventBus);

            RetrofitWorkspaceStore wsStore = workspaceStore ?? new RetrofitWorkspaceStore();
            wsStore.Workspaces[workspace.Id] = workspace;
            _ = this.Context.Services.AddSingleton<IWorkspaceStore>(wsStore);
            _ = this.Context.Services.AddSingleton<IMfaPolicyService>(new MfaPolicyService(
                new OptionalInstanceSettingsService(),
                wsStore,
                permStore,
                new AllowAllWorkspaceAccessService()));
            _ = this.Context.Services.AddSingleton(TimeProvider.System);
        }

        /// <summary>
        /// Gets the bUnit test context.
        /// </summary>
        public BunitContext Context { get; }

        /// <summary>
        /// Gets the permission registry.
        /// </summary>
        public PermissionRegistry Registry { get; }

        /// <summary>
        /// Gets the permission service.
        /// </summary>
        public PermissionService PermissionService { get; }

        /// <summary>
        /// Gets the in-memory event bus.
        /// </summary>
        public InMemoryEventBus EventBus { get; }

        /// <inheritdoc/>
        public void Dispose()
        {
            this.Context.Dispose();
            this.EventBus.Dispose();
            this._cacheProvider.Dispose();
        }
    }

    /// <summary>
    /// Stub authentication state provider returning a fixed <see cref="ClaimsPrincipal"/>.
    /// </summary>
    /// <param name="principal">The claims principal to expose.</param>
    private sealed class StubAuthStateProvider(ClaimsPrincipal principal) : AuthenticationStateProvider
    {
        /// <inheritdoc/>
        public override Task<AuthenticationState> GetAuthenticationStateAsync() =>
            Task.FromResult(new AuthenticationState(principal));
    }

    /// <summary>
    /// Single-workspace <see cref="IWorkspaceSessionContext"/> stub for bUnit tests.
    /// </summary>
    /// <param name="workspace">The single accessible workspace.</param>
    private sealed class SingleWorkspaceSessionContext(AccessibleWorkspace workspace) : IWorkspaceSessionContext
    {
        /// <inheritdoc/>
        public Guid? ActiveWorkspaceId => workspace.Workspace.Id;

        /// <inheritdoc/>
        public AccessibleWorkspace? ActiveWorkspace => workspace;

        /// <inheritdoc/>
        public IReadOnlyList<AccessibleWorkspace> AccessibleWorkspaces => [workspace];

        /// <inheritdoc/>
        public event EventHandler? WorkspaceChanged
        {
            add { }
            remove { }
        }

        /// <inheritdoc/>
        public ValueTask InitializeAsync(CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc/>
        public ValueTask<bool> SelectWorkspaceAsync(Guid workspaceId, CancellationToken cancellationToken = default) => ValueTask.FromResult(true);

        /// <inheritdoc/>
        public ValueTask RefreshAsync(CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
    }

    /// <summary>
    /// Instance settings service stub with optional step-up MFA policy.
    /// </summary>
    private sealed class OptionalInstanceSettingsService : IInstanceSettingsService
    {
        /// <inheritdoc/>
        public event EventHandler<InstanceSettingsChangedEventArgs>? SettingsChanged
        {
            add { }
            remove { }
        }

        /// <inheritdoc/>
        public ValueTask<InstanceSettings> GetAsync(CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(new InstanceSettings { StepUpSudoPolicy = StepUpSudoPolicy.Optional });

        /// <inheritdoc/>
        public ValueTask UpdateAsync(InstanceSettings updated, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
    }

    /// <summary>
    /// Workspace access service stub granting access to all workspaces.
    /// </summary>
    private sealed class AllowAllWorkspaceAccessService : IWorkspaceAccessService
    {
        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<AccessibleWorkspace>> GetAccessibleWorkspacesAsync(PanelUser user, IReadOnlyList<UserLoginIdentity> identities, IReadOnlyCollection<string>? oidcGroupClaims = null, string? authProvider = null, bool isMfaVerified = false, CancellationToken ct = default) =>
            ValueTask.FromResult<IReadOnlyList<AccessibleWorkspace>>([]);

        /// <inheritdoc/>
        public ValueTask<bool> CanAccessWorkspaceAsync(Guid workspaceId, PanelUser user, IReadOnlyList<UserLoginIdentity> identities, IReadOnlyCollection<string>? oidcGroupClaims = null, string? authProvider = null, bool isMfaVerified = false, CancellationToken ct = default) =>
            ValueTask.FromResult(true);

        /// <inheritdoc/>
        public ValueTask<bool> HasPermissionInWorkspaceAsync(Guid workspaceId, PanelUser user, IReadOnlyList<UserLoginIdentity> identities, string permissionKey, IReadOnlyCollection<string>? oidcGroupClaims = null, CancellationToken ct = default) =>
            ValueTask.FromResult(true);
    }

    /// <summary>
    /// In-memory <see cref="IWorkspaceStore"/> stub for bUnit tests.
    /// </summary>
    private sealed class RetrofitWorkspaceStore : IWorkspaceStore
    {
        /// <summary>
        /// Gets the dictionary of workspaces keyed by identifier.
        /// </summary>
        public Dictionary<Guid, Workspace> Workspaces { get; } = [];

        /// <inheritdoc/>
        public ValueTask<Workspace?> GetByIdAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this.Workspaces.GetValueOrDefault(workspaceId));

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<Workspace>> GetByOwnerAsync(Guid ownerUserId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<Workspace>>([.. this.Workspaces.Values.Where(w => w.OwnerUserId == ownerUserId)]);

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<Workspace>> GetAllAsync(CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<Workspace>>([.. this.Workspaces.Values]);

        /// <inheritdoc/>
        public ValueTask<Workspace> CreateWorkspaceAsync(Workspace workspace, WorkspacePlatform? primaryPlatform = null, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(workspace);

        /// <inheritdoc/>
        public ValueTask<Workspace> UpdateWorkspaceAsync(Workspace workspace, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(workspace);

        /// <inheritdoc/>
        public ValueTask<bool> DeleteWorkspaceAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(false);

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<WorkspacePlatform>> GetPlatformsAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<WorkspacePlatform>>([]);

        /// <inheritdoc/>
        public ValueTask<WorkspacePlatform?> GetPlatformAsync(Guid workspaceId, string platformId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<WorkspacePlatform?>(null);

        /// <inheritdoc/>
        public ValueTask<WorkspacePlatform> UpsertPlatformAsync(WorkspacePlatform platform, string? plaintextCustomClientSecret = null, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(platform);

        /// <inheritdoc/>
        public ValueTask<WorkspacePlatform> SetCustomOAuthAppAsync(Guid workspaceId, string platformId, string? clientId, string? clientSecret, Uri? redirectUri = null, bool clearClientSecret = false, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<PlatformOAuthAppCredentials?> GetCustomOAuthAppAsync(Guid workspaceId, string platformId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<PlatformOAuthAppCredentials?>(null);

        /// <inheritdoc/>
        public ValueTask<bool> RemovePlatformAsync(Guid workspaceId, string platformId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(false);
    }

    /// <summary>
    /// In-memory <see cref="IPermissionStore"/> stub tracking batch grant persistence calls.
    /// </summary>
    /// <param name="workspaces">Initial workspaces known to the store.</param>
    private sealed class RetrofitPermissionStore(params Workspace[] workspaces) : IPermissionStore
    {
        /// <summary>
        /// Gets the workspaces keyed by identifier.
        /// </summary>
        public Dictionary<Guid, Workspace> Workspaces { get; } = workspaces.ToDictionary(static w => w.Id);

        /// <summary>
        /// Gets the global permission groups keyed by identifier.
        /// </summary>
        public Dictionary<Guid, PermissionGroup> GlobalGroups { get; } = [];

        /// <summary>
        /// Gets the workspace permission groups.
        /// </summary>
        public List<PermissionGroup> WorkspaceGroups { get; } = [];

        /// <summary>
        /// Gets the group member records.
        /// </summary>
        public List<PermissionGroupMember> GroupMembers { get; } = [];

        /// <summary>
        /// Gets the workspace global group assignments.
        /// </summary>
        public List<WorkspaceGlobalGroupAssignment> WorkspaceGlobalAssignments { get; } = [];

        /// <summary>
        /// Gets the persisted permission grants.
        /// </summary>
        public List<PermissionGrant> Grants { get; } = [];

        /// <summary>
        /// Gets the recorded <see cref="SetGrantsBatchAsync"/> invocations.
        /// </summary>
        public List<(Guid GroupId, Dictionary<string, PermissionState> Grants)> SetGrantsBatchCalls { get; } = [];

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<PermissionGroup>> GetGroupsAsync(Guid? workspaceId, CancellationToken cancellationToken = default) =>
            workspaceId.HasValue
                ? ValueTask.FromResult<IReadOnlyList<PermissionGroup>>([.. this.WorkspaceGroups.Where(g => g.WorkspaceId == workspaceId.Value)])
                : ValueTask.FromResult<IReadOnlyList<PermissionGroup>>([.. this.GlobalGroups.Values]);

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<PermissionGrant>> GetGrantsAsync(Guid groupId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<PermissionGrant>>([.. this.Grants.Where(g => g.GroupId == groupId)]);

        /// <inheritdoc/>
        public ValueTask<PermissionState> EvaluatePermissionAsync(Guid workspaceId, IReadOnlyCollection<Guid> groupIds, string permissionKey, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(PermissionState.Inherit);

        /// <inheritdoc/>
        public ValueTask<Workspace?> GetWorkspaceAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this.Workspaces.GetValueOrDefault(workspaceId));

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<PermissionGroup>> GetGlobalGroupsForWorkspaceAsync(Guid workspaceId, CancellationToken cancellationToken = default)
        {
            HashSet<Guid> assigned = [.. this.WorkspaceGlobalAssignments.Where(a => a.WorkspaceId == workspaceId).Select(a => a.GlobalGroupId)];
            return ValueTask.FromResult<IReadOnlyList<PermissionGroup>>([.. this.GlobalGroups.Values.Where(g => assigned.Contains(g.Id))]);
        }

        /// <inheritdoc/>
        public ValueTask AssignWorkspaceToGlobalGroupAsync(Guid workspaceId, Guid globalGroupId, CancellationToken cancellationToken = default)
        {
            this.WorkspaceGlobalAssignments.Add(new WorkspaceGlobalGroupAssignment
            {
                Id = Guid.NewGuid(),
                WorkspaceId = workspaceId,
                GlobalGroupId = globalGroupId,
            });
            return ValueTask.CompletedTask;
        }

        /// <inheritdoc/>
        public ValueTask RemoveWorkspaceFromGlobalGroupAsync(Guid workspaceId, Guid globalGroupId, CancellationToken cancellationToken = default)
        {
            _ = this.WorkspaceGlobalAssignments.RemoveAll(a => a.WorkspaceId == workspaceId && a.GlobalGroupId == globalGroupId);
            return ValueTask.CompletedTask;
        }

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<Guid>> GetUserGroupIdsAsync(Guid workspaceId, string platformId, string platformUserId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<Guid>>([.. this.GroupMembers
                .Where(m => string.Equals(m.PlatformId, platformId, StringComparison.OrdinalIgnoreCase)
                    && string.Equals(m.PlatformUserId, platformUserId, StringComparison.OrdinalIgnoreCase))
                .Select(m => m.GroupId)]);

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<UserPermissionOverride>> GetUserOverridesAsync(Guid workspaceId, string platformId, string platformUserId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<UserPermissionOverride>>([]);

        /// <inheritdoc/>
        public ValueTask<WorkspacePlatformRoleRoster?> GetPlatformRoleRosterAsync(Guid workspaceId, string platformId, string platformUserId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<WorkspacePlatformRoleRoster?>(null);

        /// <inheritdoc/>
        public ValueTask<PermissionGroup> UpsertGroupAsync(PermissionGroup group, CancellationToken cancellationToken = default)
        {
            if (group.WorkspaceId.HasValue)
            {
                _ = this.WorkspaceGroups.RemoveAll(g => g.Id == group.Id);
                this.WorkspaceGroups.Add(group);
            }
            else
            {
                this.GlobalGroups[group.Id] = group;
            }

            return ValueTask.FromResult(group);
        }

        /// <inheritdoc/>
        public ValueTask DeleteGroupAsync(Guid groupId, CancellationToken cancellationToken = default)
        {
            _ = this.WorkspaceGroups.RemoveAll(g => g.Id == groupId);
            _ = this.GlobalGroups.Remove(groupId);
            return ValueTask.CompletedTask;
        }

        /// <inheritdoc/>
        public ValueTask SetGrantAsync(Guid groupId, string permissionKey, PermissionState state, CancellationToken cancellationToken = default)
        {
            this.ApplyGrant(groupId, permissionKey, state);
            return ValueTask.CompletedTask;
        }

        /// <inheritdoc/>
        public ValueTask SetGrantsBatchAsync(Guid groupId, IReadOnlyDictionary<string, PermissionState> grants, CancellationToken cancellationToken = default)
        {
            this.SetGrantsBatchCalls.Add((groupId, new Dictionary<string, PermissionState>(grants, StringComparer.OrdinalIgnoreCase)));
            foreach (KeyValuePair<string, PermissionState> kvp in grants)
            {
                this.ApplyGrant(groupId, kvp.Key, kvp.Value);
            }

            return ValueTask.CompletedTask;
        }

        /// <inheritdoc/>
        public ValueTask<PermissionGroup> SeedDefaultGlobalGroupAsync(IReadOnlyCollection<string>? enabledDangerousFeatureKeys = null, CancellationToken cancellationToken = default)
        {
            PermissionGroup group = new()
            {
                Id = Guid.NewGuid(),
                WorkspaceId = null,
                Name = PermissionCategories.DefaultWorkspacePlanGroupName,
            };
            this.GlobalGroups[group.Id] = group;
            return ValueTask.FromResult(group);
        }

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<PermissionGroupMember>> GetGroupMembersAsync(Guid groupId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<PermissionGroupMember>>([.. this.GroupMembers.Where(m => m.GroupId == groupId)]);

        /// <inheritdoc/>
        public ValueTask AddGroupMemberAsync(PermissionGroupMember member, CancellationToken cancellationToken = default)
        {
            this.GroupMembers.Add(member);
            return ValueTask.CompletedTask;
        }

        /// <inheritdoc/>
        public ValueTask RemoveGroupMemberAsync(Guid groupId, string platformId, string platformUserId, CancellationToken cancellationToken = default)
        {
            _ = this.GroupMembers.RemoveAll(m => m.GroupId == groupId
                && string.Equals(m.PlatformId, platformId, StringComparison.OrdinalIgnoreCase)
                && string.Equals(m.PlatformUserId, platformUserId, StringComparison.OrdinalIgnoreCase));
            return ValueTask.CompletedTask;
        }

        /// <inheritdoc/>
        public ValueTask SetUserOverrideAsync(UserPermissionOverride userOverride, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc/>
        public ValueTask UpsertRoleRosterAsync(WorkspacePlatformRoleRoster entry, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc/>
        public ValueTask SeedBuiltInWorkspaceGroupsAsync(Guid workspaceId, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <summary>
        /// Updates the in-memory grant collection for a single permission key.
        /// </summary>
        /// <param name="groupId">The target group identifier.</param>
        /// <param name="permissionKey">The permission key.</param>
        /// <param name="state">The desired permission state.</param>
        private void ApplyGrant(Guid groupId, string permissionKey, PermissionState state)
        {
            _ = this.Grants.RemoveAll(g => g.GroupId == groupId && string.Equals(g.PermissionKey, permissionKey, StringComparison.OrdinalIgnoreCase));
            if (state != PermissionState.Inherit)
            {
                this.Grants.Add(new PermissionGrant
                {
                    Id = Guid.NewGuid(),
                    GroupId = groupId,
                    PermissionKey = permissionKey,
                    State = state,
                });
            }
        }
    }
}
