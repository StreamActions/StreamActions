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
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using StreamActions.Core.Entities.Auth;
using StreamActions.Core.Entities.Features;
using StreamActions.Core.Entities.Workspaces;
using StreamActions.Core.Events;
using StreamActions.Core.Overlays;
using StreamActions.Core.Security;
using StreamActions.Core.Workspaces;
using StreamActions.Web.Components.Layout;
using StreamActions.Web.Components.Pages;
using StreamActions.Web.Navigation;
using StreamActions.Web.Overlays;
using StreamActions.Web.Search;
using StreamActions.Web.Security;
using System.Security.Claims;
using System.Text.Json;
using Xunit;
using OverlaysPage = StreamActions.Web.Components.Pages.Overlays;
using XunitTestContext = Xunit.TestContext;

namespace StreamActions.Web.Tests;

/// <summary>
/// bUnit and unit tests for <see cref="Overlays"/>, <see cref="OverlayEditor"/>,
/// upgraded <see cref="LiveQueueDrawer"/>, <see cref="OverlaysSearchProvider"/>,
/// and <see cref="ShellNavigationCatalog"/>.
/// </summary>
public sealed class OverlayStudioAndQueueUiTests
{
    #region Overlays

    /// <summary>
    /// Verifies that <see cref="Overlays"/> renders overlay cards, live <see cref="IOverlayPresenceTracker"/> updates,
    /// overlay-bound URL generation/rotation, test-alert zero-renderer warnings, Bits Cup clearing, and Create/Import modals.
    /// </summary>
    [Fact]
    [Trait("Member", "Overlays")]
    public async Task Overlays_RendersCardsLivePresenceTokenUrlsTestWarningCupsAndCreateModal()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        Guid workspaceId = Guid.CreateVersion7();
        PanelUser owner = new() { Id = Guid.CreateVersion7(), DisplayName = "StudioOwner" };
        Workspace workspace = new() { Id = workspaceId, OwnerUserId = owner.Id, Name = "StudioWS", PrimaryPlatformId = "twitch" };

        InMemoryOverlayService overlayService = new();
        OverlaySaveResult created = await overlayService.CreateAsync(new OverlayCreateRequest(
            workspaceId,
            "Main Scene",
            "main-scene",
            1920,
            1080,
            OverlayScalingMode.ProportionalFit), ct);
        WorkspaceOverlay overlay = created.Overlay!;

        InMemoryCupService cupService = new();
        cupService.Cups.Add(new CupStateSnapshot(
            Guid.CreateVersion7(),
            workspaceId,
            "main-cup",
            overlay.Id,
            null,
            100,
            50,
            CupOverflowBehavior.SpillOver,
            "pint",
            null,
            null,
            [new CupTokenState(Guid.CreateVersion7(), null, "builtin:bit", "data:image/svg+xml,bit", "100", 32, null, DateTimeOffset.UtcNow)],
            DateTimeOffset.UtcNow));

        InMemoryTokenService tokenService = new();
        using OverlayPresenceTracker presenceTracker = new();
        using InMemoryEventBus eventBus = new(NullLogger<InMemoryEventBus>.Instance);
        InMemoryAnnouncementQueueService queueService = new(eventBus: eventBus);

        using BunitContext context = new();
        _ = context.JSInterop.SetupModule("./js/overlay-studio.js")
            .Setup<bool>("copyText", _ => true)
            .SetResult(true);
        _ = context.AddAuthorization().SetAuthorized("StudioOwner").SetPolicies(AuthClaims.PanelAuthenticatedPolicy);
        _ = context.Services.AddSingleton<AuthenticationStateProvider>(new StubAuthStateProvider(AuthClaims.BuildClaimsPrincipal(owner)));
        _ = context.Services.AddSingleton<IPermissionService>(new AllowAllPermissionService());
        _ = context.Services.AddSingleton<IWorkspaceSessionContext>(new SingleWorkspaceContext(new AccessibleWorkspace(workspace, true, [])));
        _ = context.Services.AddSingleton<IWorkspaceOverlayService>(overlayService);
        _ = context.Services.AddSingleton<IOverlayPresenceTracker>(presenceTracker);
        _ = context.Services.AddSingleton<IOverlayCupService>(cupService);
        _ = context.Services.AddSingleton<IVerifierTokenService>(tokenService);
        _ = context.Services.AddSingleton<IAnnouncementQueueService>(queueService);
        _ = context.Services.AddSingleton<IEventBus>(eventBus);

        IRenderedComponent<OverlaysPage> cut = context.Render<OverlaysPage>();

        _ = cut.Find($"[data-overlay-card='{overlay.Id}']").Should().NotBeNull();
        _ = cut.Find($"[data-overlay-renderers='{overlay.Id}']").TextContent.Should().Contain("0 live renderers");

        // Register a live visible renderer and verify PresenceChanged updates the badge.
        await presenceTracker.RegisterConnectionAsync("conn-1", workspaceId, overlay.Id, isVisible: true, isProgramActive: true, isEditorPreview: false, ct);
        cut.WaitForAssertion(() =>
            cut.Find($"[data-overlay-renderers='{overlay.Id}']").TextContent.Should().Contain("1 live renderer"));

        await presenceTracker.UnregisterConnectionAsync("conn-1", ct);
        cut.WaitForAssertion(() =>
            cut.Find($"[data-overlay-renderers='{overlay.Id}']").TextContent.Should().Contain("0 live renderers"));

        // Send test alert with 0 visible renderers -> shows warning banner.
        await cut.Find($"[data-overlay-send-test='{overlay.Id}']").ClickAsync();
        _ = cut.Find("[data-overlays-warning='true']").TextContent.Should().Contain("0 live visible renderers");

        // Copy URL & Rotate Token -> creates overlay-bound token and reveals #token= URL.
        await cut.Find($"[data-overlay-copy-url='{overlay.Id}']").ClickAsync();
        _ = cut.Find($"[data-overlay-generated-url='{overlay.Id}']").TextContent.Should().Contain($"/overlay/{overlay.Id:D}#token=");
        _ = tokenService.CreatedRequests.Should().ContainSingle(r => r.OverlayId == overlay.Id && r.Scopes.Contains(VerifierTokenScopes.OverlayView));

        // Clear Bits Cup.
        await cut.Find("[data-overlay-clear-cup='main-cup']").ClickAsync();
        _ = cut.Find("[data-overlay-cup-count='main-cup']").TextContent.Should().Contain("0 / 100");

        // Create Overlay modal with 1x1 Audio-Only preset.
        await cut.Find("[data-overlays-open-create='true']").ClickAsync();
        await cut.Find("[data-create-overlay-name='true']").ChangeAsync("Audio Only Alerts");
        await cut.Find("[data-create-overlay-preset='true']").ChangeAsync("1x1");
        await cut.Find("[data-create-overlay-submit='true']").ClickAsync();
        _ = overlayService.Overlays.Should().Contain(o => o.Name == "Audio Only Alerts" && o.Width == 1 && o.Height == 1);
    }

    #endregion

    #region OverlayEditor

    /// <summary>
    /// Verifies <see cref="OverlayEditor"/> renders <see cref="Components.SmallScreenGuard"/> at 390px/768px with quick actions,
    /// renders unobstructed 3-pane studio at 1024px/1440px, enforces sandboxed iframe omitting <c>allow-same-origin</c>,
    /// populates the 18-component <see cref="IOverlayComponentCatalog"/> palette, validates WYSIWYG/AST templates &amp; CSS,
    /// and handles HTTP PUT optimistic concurrency (200 &amp; 409).
    /// </summary>
    [Theory]
    [Trait("Member", "OverlayEditor")]
    [InlineData(390, true)]
    [InlineData(768, true)]
    [InlineData(1024, false)]
    [InlineData(1440, false)]
    public async Task OverlayEditor_RespectsSmallScreenGuardAndRendersStudioPaletteSandboxAndPutSave(int viewportWidthPx, bool expectGuard)
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        Guid workspaceId = Guid.CreateVersion7();
        PanelUser owner = new() { Id = Guid.CreateVersion7(), DisplayName = "EditorOwner" };
        Workspace workspace = new() { Id = workspaceId, OwnerUserId = owner.Id, Name = "StudioWS", PrimaryPlatformId = "twitch" };

        InMemoryOverlayService overlayService = new();
        OverlaySaveResult created = await overlayService.CreateAsync(new OverlayCreateRequest(
            workspaceId,
            "Studio Scene",
            "studio-scene",
            1920,
            1080,
            OverlayScalingMode.ProportionalFit), ct);
        WorkspaceOverlay overlay = created.Overlay!;

        OverlayComponentCatalog catalog = new([new BuiltInOverlayComponentProvider()]);
        using OverlayPresenceTracker presenceTracker = new();
        using InMemoryEventBus eventBus = new(NullLogger<InMemoryEventBus>.Instance);
        InMemoryAnnouncementQueueService queueService = new(eventBus: eventBus);

        using BunitContext context = new();
        BunitJSModuleInterop studioJs = context.JSInterop.SetupModule("./js/overlay-studio.js");
        _ = studioJs.Setup<string?>("initCanvas", _ => true).SetResult("studio-1");
        _ = studioJs.SetupVoid("updateCanvasOptions", _ => true).SetVoidResult();
        _ = studioJs.SetupVoid("disposeCanvas", _ => true).SetVoidResult();
        _ = studioJs.Setup<OverlayEditor.OverlayPutFetchResult>("saveOverlayPut", _ => true)
            .SetResult(new OverlayEditor.OverlayPutFetchResult(true, 200, "{\"revision\":2}"));

        _ = context.AddAuthorization().SetAuthorized("EditorOwner").SetPolicies(AuthClaims.PanelAuthenticatedPolicy);
        _ = context.Services.AddSingleton<AuthenticationStateProvider>(new StubAuthStateProvider(AuthClaims.BuildClaimsPrincipal(owner)));
        _ = context.Services.AddSingleton<IPermissionService>(new AllowAllPermissionService());
        _ = context.Services.AddSingleton<IWorkspaceSessionContext>(new SingleWorkspaceContext(new AccessibleWorkspace(workspace, true, [])));
        _ = context.Services.AddSingleton<IWorkspaceOverlayService>(overlayService);
        _ = context.Services.AddSingleton<IOverlayComponentCatalog>(catalog);
        _ = context.Services.AddSingleton<IOverlayPresenceTracker>(presenceTracker);
        _ = context.Services.AddSingleton<IAnnouncementQueueService>(queueService);
        _ = context.Services.AddSingleton<IEventBus>(eventBus);

        IRenderedComponent<OverlayEditor> cut = context.Render<OverlayEditor>(parameters => parameters
            .Add(p => p.OverlayId, overlay.Id)
            .Add(p => p.ViewportWidthPx, viewportWidthPx));

        if (expectGuard)
        {
            _ = cut.Find("[data-small-screen-guard='true']").GetAttribute("data-min-width-px").Should().Be("1024");
            _ = cut.Find("[data-editor-quick-pause='true']").Should().NotBeNull();
            _ = cut.Find("[data-editor-quick-back='true']").Should().NotBeNull();
            await cut.Find("[data-small-screen-continue='true']").ClickAsync();
        }
        else
        {
            _ = cut.FindAll("[data-small-screen-guard='true']").Should().BeEmpty();
        }

        // Studio is now visible. Verify all 18 catalog components appear in the palette.
        _ = cut.Find("[data-overlay-editor-studio='true']").Should().NotBeNull();
        _ = cut.FindAll("[data-editor-add-component]").Count.Should().Be(18);

        // Add Alert Box component, verify variable chips & AST diagnostics.
        await cut.Find("[data-editor-add-component='alert_box']").ClickAsync();
        _ = cut.FindAll("[data-editor-component-id]").Should().ContainSingle();
        _ = cut.Find("[data-editor-var-chip='username']").Should().NotBeNull();

        await cut.Find("[data-editor-template-mode='ast']").ClickAsync();
        await cut.Find("[data-editor-ast-textarea='true']").InputAsync("{bold}Unclosed");
        _ = cut.Find("[data-editor-template-diagnostics='true']").TextContent.Should().Contain("UnclosedPairedTag");

        // Verify live CSS sanitizer diagnostics surface blocked constructs.
        await cut.Find("[data-editor-canvas-css='true']").InputAsync("@import url('https://evil.example/a.css');");
        _ = cut.Find("[data-editor-css-diagnostics='true']").TextContent.Should().Contain("Blocked @import");

        // Add Flying Emotes component and verify provider checkboxes including 7TV update ConfigJson.
        await cut.Find("[data-editor-add-component='flying_emotes']").ClickAsync();
        _ = cut.Find("[data-editor-fe-providers='true']").Should().NotBeNull();
        _ = cut.Find("[data-editor-fe-provider='twitch']").HasAttribute("checked").Should().BeTrue();
        _ = cut.Find("[data-editor-fe-provider='ffz']").HasAttribute("checked").Should().BeTrue();
        _ = cut.Find("[data-editor-fe-provider='bttv']").HasAttribute("checked").Should().BeTrue();
        _ = cut.Find("[data-editor-fe-provider='7tv']").HasAttribute("checked").Should().BeTrue();
        await cut.Find("[data-editor-fe-provider='7tv']").ChangeAsync(false);
        _ = cut.Find("[data-editor-fe-provider='7tv']").HasAttribute("checked").Should().BeFalse();

        // Toggle sandboxed preview iframe and strictly assert sandbox="allow-scripts" without allow-same-origin.
        await cut.Find("[data-editor-test-preview='true']").ClickAsync();
        IElement iframe = cut.Find("[data-editor-preview-iframe='true']");
        string? sandbox = iframe.GetAttribute("sandbox");
        _ = sandbox.Should().Be("allow-scripts");
        _ = sandbox.Should().NotContain("allow-same-origin");

        // Save via HTTP PUT JS interop updates Revision from 1 to 2.
        await cut.Find("[data-editor-save='true']").ClickAsync();
        _ = cut.Find("[data-editor-revision]").TextContent.Should().Be("Rev 2");

        // Simulate 409 Conflict on subsequent PUT save.
        _ = studioJs.Setup<OverlayEditor.OverlayPutFetchResult>("saveOverlayPut", _ => true)
            .SetResult(new OverlayEditor.OverlayPutFetchResult(false, 409, "{\"currentRevision\":5}"));
        await cut.Find("[data-editor-save='true']").ClickAsync();
        _ = cut.Find("[data-editor-error='true']").TextContent.Should().Contain("409");
        _ = cut.Find("[data-editor-conflict-reload='true']").TextContent.Should().Contain("5");
    }

    #endregion

    #region LiveQueueDrawer

    /// <summary>
    /// Verifies upgraded <see cref="LiveQueueDrawer"/> channel filtering, tab pills, <c>Move to Top</c>,
    /// Pre-Air Review countdown, Moderation Hold matched-rule/category/normalized-text/TTL details,
    /// and audited <c>ApproveItemWithAuditAsync</c> / <c>RejectItemWithAuditAsync</c> calls.
    /// </summary>
    [Fact]
    [Trait("Member", "LiveQueueDrawer")]
    public async Task LiveQueueDrawer_SupportsChannelFilterMoveToTopCountdownsModerationDetailsAndAudit()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        Guid workspaceId = Guid.CreateVersion7();
        PanelUser moderator = new() { Id = Guid.CreateVersion7(), DisplayName = "LeadMod" };
        Workspace workspace = new() { Id = workspaceId, OwnerUserId = moderator.Id, Name = "ModChannel", PrimaryPlatformId = "twitch" };

        AuditRecordingQueueService queueService = new(workspaceId);
        Guid q1 = Guid.CreateVersion7();
        Guid q2 = Guid.CreateVersion7();
        Guid reviewId = Guid.CreateVersion7();
        Guid heldId = Guid.CreateVersion7();
        DateTimeOffset now = DateTimeOffset.UtcNow;

        queueService.Items.AddRange(
        [
            new AnnouncementQueueItem(q1, workspaceId, "twitch", "c1", "main", "follow", AnnouncementItemStatus.Queued, AnnouncementChatSyncMode.Coupled, null, "u1", "FirstUser", null, "Follow 1", null, 5, 1, null, "Welcome FirstUser!", false, null, null, false, now.AddSeconds(-20), ExpiresAtUtc: now.AddMinutes(5)),
            new AnnouncementQueueItem(q2, workspaceId, "twitch", "c1", "vip", "cheer", AnnouncementItemStatus.Queued, AnnouncementChatSyncMode.Coupled, null, "u2", "SecondUser", null, "Cheer 2", null, 5, 1, null, null, false, null, null, false, now.AddSeconds(-10), ExpiresAtUtc: now.AddMinutes(5)),
            new AnnouncementQueueItem(reviewId, workspaceId, "twitch", "c1", "main", "resub", AnnouncementItemStatus.PendingReview, AnnouncementChatSyncMode.Coupled, null, "u3", "SubUser", "Hi stream", "Resub!", null, 5, 1, null, null, false, null, null, false, now.AddSeconds(-5), ReviewExpiresAtUtc: now.AddSeconds(45)),
            new AnnouncementQueueItem(heldId, workspaceId, "twitch", "c1", "main", "cheer", AnnouncementItemStatus.HeldForModeration, AnnouncementChatSyncMode.Coupled, null, "u4", "HeldUser", "bad phrase", "Cheer!", null, 5, 1, null, null, true, "Matched filter", "Rule-Alpha", false, now.AddSeconds(-15), ModerationExpiresAtUtc: now.AddMinutes(10), ModerationFilterCategory: "BannedPhrases", NormalizedMatchedText: "bad phrase"),
        ]);

        using BunitContext context = new();
        _ = context.JSInterop.Setup<string?>("streamActionsShell.activateFocusTrap", _ => true).SetResult("ft-q");
        _ = context.JSInterop.SetupVoid("streamActionsShell.deactivateFocusTrap", _ => true).SetVoidResult();
        _ = context.AddAuthorization().SetAuthorized("LeadMod").SetPolicies(AuthClaims.PanelAuthenticatedPolicy);
        _ = context.Services.AddSingleton<AuthenticationStateProvider>(new StubAuthStateProvider(AuthClaims.BuildClaimsPrincipal(moderator)));
        _ = context.Services.AddSingleton<IPermissionService>(new AllowAllPermissionService());
        _ = context.Services.AddSingleton<IWorkspaceSessionContext>(new SingleWorkspaceContext(new AccessibleWorkspace(workspace, true, [])));
        _ = context.Services.AddSingleton<IAnnouncementQueueService>(queueService);

        IRenderedComponent<LiveQueueDrawer> cut = context.Render<LiveQueueDrawer>(parameters => parameters
            .Add(p => p.IsOpen, true));

        // Channel filter populated from GetChannelPoliciesAsync + items.
        _ = cut.FindAll("[data-queue-channel-filter='true'] option").Select(static o => o.TextContent).Should().Contain(["All Channels", "main", "vip"]);

        // Pre-Air Review countdown and Moderation Hold details rendered.
        _ = cut.Find($"[data-queue-review-countdown='{reviewId}']").TextContent.Should().Contain("Auto-approving in");
        _ = cut.Find($"[data-queue-matched-rule='{heldId}']").TextContent.Should().Be("Rule-Alpha");
        _ = cut.Find($"[data-queue-filter-category='{heldId}']").TextContent.Should().Be("BannedPhrases");
        _ = cut.Find($"[data-queue-matched-text='{heldId}']").TextContent.Should().Be("bad phrase");
        _ = cut.Find($"[data-queue-moderation-ttl='{heldId}']").TextContent.Should().Contain("Expires in");

        // Move to Top reorders q2 to index 0.
        await cut.Find($"[data-queue-move-top='{q2}']").ClickAsync();
        _ = queueService.LastReordered.Should().Be((q2, 0));

        // Approve with redacted message override calls ApproveItemWithAuditAsync with moderator info.
        await cut.Find($"[data-queue-redacted-input='{heldId}']").InputAsync("Cleaned cheer!");
        await cut.Find($"[data-queue-override-approve='{heldId}']").ClickAsync();
        _ = queueService.LastAuditApproval.Should().Be((heldId, false, "Cleaned cheer!", (Guid?)moderator.Id, "LeadMod"));

        // Reject calls RejectItemWithAuditAsync with moderator info.
        await cut.Find($"[data-queue-reject='{reviewId}']").ClickAsync();
        _ = queueService.LastAuditRejection.Should().Be((reviewId, (Guid?)moderator.Id, "LeadMod"));
    }

    #endregion

    #region OverlaysSearchProvider

    /// <summary>
    /// Verifies <see cref="OverlaysSearchProvider"/> indexes overlays &amp; catalog components with <see cref="BuiltInPermissionKeys.UiOverlaysView"/>,
    /// is registered in <see cref="WebServiceCollectionExtensions.AddStreamActionsWeb"/>,
    /// and <see cref="ShellNavigationCatalog"/> places <c>/overlays</c> ahead of <c>/overlays/media</c>.
    /// </summary>
    [Fact]
    [Trait("Member", "OverlaysSearchProvider")]
    public async Task OverlaysSearchProvider_AndNavigationCatalog_IndexOverlaysAndComponents()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        Guid workspaceId = Guid.CreateVersion7();

        InMemoryOverlayService overlayService = new();
        OverlaySaveResult created = await overlayService.CreateAsync(new OverlayCreateRequest(
            workspaceId,
            "Stream Alerts Canvas",
            "stream-alerts",
            1920,
            1080), ct);

        OverlayComponentCatalog catalog = new([new BuiltInOverlayComponentProvider()]);
        OverlaysSearchProvider provider = new(overlayService, catalog);
        _ = provider.ProviderId.Should().Be("overlays");

        IReadOnlyList<WorkspaceSearchResultItem> overlayHits = await provider.SearchAsync(
            new WorkspaceSearchQuery(workspaceId, "Stream Alerts"),
            ct);
        _ = overlayHits.Should().ContainSingle(r =>
            r.Route == $"/overlays/editor/{created.Overlay!.Id:D}"
            && r.RequiredPermission == BuiltInPermissionKeys.UiOverlaysView);

        IReadOnlyList<WorkspaceSearchResultItem> componentHits = await provider.SearchAsync(
            new WorkspaceSearchQuery(workspaceId, "Bits Cup"),
            ct);
        _ = componentHits.Should().Contain(r =>
            r.Title == "Bits Cup"
            && r.RequiredPermission == BuiltInPermissionKeys.UiOverlaysView);

        // Verify registration in AddStreamActionsWeb.
        ServiceCollection services = new();
        _ = services.AddStreamActionsWeb();
        _ = services.Should().Contain(sd =>
            sd.ServiceType == typeof(IWorkspaceSearchProvider)
            && sd.ImplementationType == typeof(OverlaysSearchProvider));

        // Verify ShellNavigationCatalog ordering.
        UiNavCategory overlaysCategory = ShellNavigationCatalog.CoreCategories.Should()
            .ContainSingle(static c => c.Id == "overlays").Subject;
        _ = overlaysCategory.Items.Should().HaveCountGreaterThanOrEqualTo(2);
        UiNavItem overlaysItem = overlaysCategory.Items.Should().ContainSingle(static i => i.Route == "/overlays").Subject;
        UiNavItem mediaItem = overlaysCategory.Items.Should().ContainSingle(static i => i.Route == "/overlays/media").Subject;
        _ = overlaysItem.SortOrder.Should().BeLessThan(mediaItem.SortOrder);
        _ = overlaysItem.RequiredPermission.Should().Be(BuiltInPermissionKeys.UiOverlaysView);
    }

    #endregion

    /// <summary>
    /// Stub authentication state provider returning a fixed <see cref="ClaimsPrincipal"/>.
    /// </summary>
    private sealed class StubAuthStateProvider(ClaimsPrincipal principal) : AuthenticationStateProvider
    {
        /// <inheritdoc />
        public override Task<AuthenticationState> GetAuthenticationStateAsync() =>
            Task.FromResult(new AuthenticationState(principal));
    }

    /// <summary>
    /// Single-workspace session context stub.
    /// </summary>
    private sealed class SingleWorkspaceContext(AccessibleWorkspace workspace) : IWorkspaceSessionContext
    {
        /// <inheritdoc />
        public Guid? ActiveWorkspaceId => workspace.Workspace.Id;

        /// <inheritdoc />
        public AccessibleWorkspace? ActiveWorkspace => workspace;

        /// <inheritdoc />
        public IReadOnlyList<AccessibleWorkspace> AccessibleWorkspaces => [workspace];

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
    /// Permissive permission evaluator stub for bUnit tests.
    /// </summary>
    private sealed class AllowAllPermissionService : IPermissionService
    {
        /// <inheritdoc />
        public ValueTask<PermissionEvaluationResult> EvaluateAsync(Guid workspaceId, PlatformUserIdentity actor, string permissionKey, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(new PermissionEvaluationResult(true, PermissionState.Allow, "AllowAll"));

        /// <inheritdoc />
        public ValueTask<bool> IsAllowedAsync(Guid workspaceId, PlatformUserIdentity actor, string permissionKey, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(true);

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
    /// Lightweight in-memory <see cref="IWorkspaceOverlayService"/> stub for UI tests.
    /// </summary>
    private sealed class InMemoryOverlayService : IWorkspaceOverlayService
    {
        /// <summary>Gets the stored overlay records.</summary>
        public List<WorkspaceOverlay> Overlays { get; } = [];

        /// <inheritdoc />
        public ValueTask<IReadOnlyList<WorkspaceOverlay>> ListAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<WorkspaceOverlay>>([.. this.Overlays.Where(o => o.WorkspaceId == workspaceId)]);

        /// <inheritdoc />
        public ValueTask<WorkspaceOverlay?> GetByIdAsync(Guid workspaceId, Guid overlayId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this.Overlays.FirstOrDefault(o => o.WorkspaceId == workspaceId && o.Id == overlayId));

        /// <inheritdoc />
        public ValueTask<WorkspaceOverlay?> GetBySlugAsync(Guid workspaceId, string slug, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this.Overlays.FirstOrDefault(o => o.WorkspaceId == workspaceId && string.Equals(o.Slug, slug, StringComparison.OrdinalIgnoreCase)));

        /// <inheritdoc />
        public ValueTask<OverlaySaveResult> CreateAsync(OverlayCreateRequest request, CancellationToken cancellationToken = default)
        {
            WorkspaceOverlay entity = new()
            {
                Id = Guid.CreateVersion7(),
                WorkspaceId = request.WorkspaceId,
                Name = request.Name,
                Slug = request.Slug ?? request.Name.ToUpperInvariant().Replace(' ', '-'),
                Width = request.Width,
                Height = request.Height,
                ScalingMode = request.ScalingMode,
                Revision = 1,
                DefinitionJson = OverlayJson.SerializeDefinition(request.Definition ?? new OverlayDefinitionDocument()),
                CustomCss = request.CustomCss,
                EditorReferenceAssetId = request.EditorReferenceAssetId,
                CreatedAtUtc = DateTimeOffset.UtcNow,
                UpdatedAtUtc = DateTimeOffset.UtcNow,
            };
            this.Overlays.Add(entity);
            return ValueTask.FromResult(new OverlaySaveResult(true, OverlaySaveStatus.Succeeded, entity, entity.Revision));
        }

        /// <inheritdoc />
        public ValueTask<OverlaySaveResult> SaveAsync(OverlaySaveRequest request, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        /// <inheritdoc />
        public ValueTask<bool> DeleteAsync(Guid workspaceId, Guid overlayId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this.Overlays.RemoveAll(o => o.WorkspaceId == workspaceId && o.Id == overlayId) > 0);

        /// <inheritdoc />
        public ValueTask<OverlaySaveResult> DuplicateAsync(Guid workspaceId, Guid overlayId, string? newName = null, CancellationToken cancellationToken = default)
        {
            WorkspaceOverlay? source = this.Overlays.FirstOrDefault(o => o.WorkspaceId == workspaceId && o.Id == overlayId);
            if (source is null)
            {
                return ValueTask.FromResult(new OverlaySaveResult(false, OverlaySaveStatus.NotFound));
            }

            WorkspaceOverlay copy = new()
            {
                Id = Guid.CreateVersion7(),
                WorkspaceId = workspaceId,
                Name = newName ?? $"{source.Name} (Copy)",
                Slug = $"{source.Slug}-copy",
                Width = source.Width,
                Height = source.Height,
                ScalingMode = source.ScalingMode,
                Revision = 1,
                DefinitionJson = source.DefinitionJson,
            };
            this.Overlays.Add(copy);
            return ValueTask.FromResult(new OverlaySaveResult(true, OverlaySaveStatus.Succeeded, copy, copy.Revision));
        }

        /// <inheritdoc />
        public ValueTask<string> ExportJsonAsync(Guid workspaceId, Guid overlayId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(JsonSerializer.Serialize(new OverlayExportDocument { Name = "Export" }, OverlayJson.Default));

        /// <inheritdoc />
        public ValueTask<OverlaySaveResult> ImportJsonAsync(Guid workspaceId, string json, string? slugOverride = null, CancellationToken cancellationToken = default) =>
            this.CreateAsync(new OverlayCreateRequest(workspaceId, "Imported", slugOverride ?? "imported"), cancellationToken);
    }

    /// <summary>
    /// Lightweight in-memory <see cref="IOverlayCupService"/> stub.
    /// </summary>
    private sealed class InMemoryCupService : IOverlayCupService
    {
        /// <summary>Gets the stored cup snapshots.</summary>
        public List<CupStateSnapshot> Cups { get; } = [];

        /// <inheritdoc />
        public ValueTask<CupDropResult> DropTokensAsync(CupDropRequest request, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        /// <inheritdoc />
        public ValueTask<CupStateSnapshot?> GetCupStateAsync(Guid workspaceId, string cupSlugOrId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this.Cups.FirstOrDefault(c => c.WorkspaceId == workspaceId && c.CupSlug == cupSlugOrId));

        /// <inheritdoc />
        public ValueTask<IReadOnlyList<CupStateSnapshot>> ListCupsAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<CupStateSnapshot>>([.. this.Cups.Where(c => c.WorkspaceId == workspaceId)]);

        /// <inheritdoc />
        public ValueTask<CupStateSnapshot> ConfigureCupAsync(CupConfigureRequest request, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        /// <inheritdoc />
        public ValueTask<CupStateSnapshot?> ClearCupAsync(Guid workspaceId, string cupSlugOrId, CancellationToken cancellationToken = default)
        {
            int idx = this.Cups.FindIndex(c => c.WorkspaceId == workspaceId && string.Equals(c.CupSlug, cupSlugOrId, StringComparison.OrdinalIgnoreCase));
            if (idx < 0)
            {
                return ValueTask.FromResult<CupStateSnapshot?>(null);
            }

            CupStateSnapshot cleared = this.Cups[idx] with { ActiveTokens = [] };
            this.Cups[idx] = cleared;
            return ValueTask.FromResult<CupStateSnapshot?>(cleared);
        }
    }

    /// <summary>
    /// Lightweight in-memory <see cref="IVerifierTokenService"/> stub recording overlay-bound token creation.
    /// </summary>
    private sealed class InMemoryTokenService : IVerifierTokenService
    {
        /// <summary>Gets recorded token creation requests.</summary>
        public List<CreateVerifierTokenRequest> CreatedRequests { get; } = [];

        /// <summary>Internal summary list.</summary>
        private readonly List<VerifierTokenSummary> _summaries = [];

        /// <inheritdoc />
        public ValueTask<VerifierTokenCreationResult> CreateTokenAsync(CreateVerifierTokenRequest request, CancellationToken cancellationToken = default)
        {
            this.CreatedRequests.Add(request);
            VerifierTokenSummary summary = new(Guid.CreateVersion7(), request.WorkspaceId, request.Name, [.. request.Scopes], request.OverlayId, request.ExpiresAtUtc, DateTimeOffset.UtcNow, null, false);
            this._summaries.Add(summary);
            return ValueTask.FromResult(new VerifierTokenCreationResult(summary, "sa_test_overlay_secret"));
        }

        /// <inheritdoc />
        public ValueTask<IReadOnlyList<VerifierTokenSummary>> ListTokensAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<VerifierTokenSummary>>([.. this._summaries.Where(s => s.WorkspaceId == workspaceId)]);

        /// <inheritdoc />
        public ValueTask<bool> RevokeTokenAsync(Guid workspaceId, Guid tokenId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(true);

        /// <inheritdoc />
        public ValueTask<VerifierTokenCreationResult> RotateTokenAsync(RotateVerifierTokenRequest request, CancellationToken cancellationToken = default)
        {
            VerifierTokenSummary summary = this._summaries.First(s => s.Id == request.TokenId);
            return ValueTask.FromResult(new VerifierTokenCreationResult(summary, "sa_test_rotated_secret"));
        }

        /// <inheritdoc />
        public ValueTask<VerifierTokenValidationResult> ValidateTokenAsync(Guid workspaceId, string? rawToken, string requiredScope, Guid? requestedOverlayId = null, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        /// <inheritdoc />
        public ValueTask<EffectiveVerifierTokenPolicy> GetEffectivePolicyAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(new EffectiveVerifierTokenPolicy(false, null, false, false, null, null));

        /// <inheritdoc />
        public ValueTask<RootVerifierTokenCreationResult> CreateRootTokenAsync(CreateRootVerifierTokenRequest request, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        /// <inheritdoc />
        public ValueTask<IReadOnlyList<RootVerifierTokenSummary>> ListRootTokensAsync(CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<RootVerifierTokenSummary>>([]);

        /// <inheritdoc />
        public ValueTask<bool> RevokeRootTokenAsync(Guid tokenId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(false);

        /// <inheritdoc />
        public ValueTask<RootVerifierTokenCreationResult> RotateRootTokenAsync(RotateRootVerifierTokenRequest request, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        /// <inheritdoc />
        public ValueTask<RootVerifierTokenValidationResult> ValidateRootTokenAsync(string? rawToken, string requiredScope, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }

    /// <summary>
    /// Audit-recording <see cref="IAnnouncementQueueService"/> stub for verifying audited moderation and reorder calls.
    /// </summary>
    private sealed class AuditRecordingQueueService(Guid workspaceId) : IAnnouncementQueueService
    {
        /// <summary>Gets the seeded queue items.</summary>
        public List<AnnouncementQueueItem> Items { get; } = [];

        /// <summary>Gets the last reordered item and target index.</summary>
        public (Guid ItemId, int NewIndex)? LastReordered { get; private set; }

        /// <summary>Gets the last audited approval arguments.</summary>
        public (Guid ItemId, bool Strip, string? Redacted, Guid? ModId, string? ModName)? LastAuditApproval { get; private set; }

        /// <summary>Gets the last audited rejection arguments.</summary>
        public (Guid ItemId, Guid? ModId, string? ModName)? LastAuditRejection { get; private set; }

        /// <inheritdoc />
        public ValueTask SetHoldReasonAsync(Guid wsId, QueuePauseReason reason, AnnouncementHoldScope scope = AnnouncementHoldScope.All, string? channelName = null, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc />
        public ValueTask ClearHoldReasonAsync(Guid wsId, QueuePauseReason reason, AnnouncementHoldScope scope = AnnouncementHoldScope.All, string? channelName = null, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc />
        public ValueTask<QueuePauseReason> GetActiveHoldReasonsAsync(Guid wsId, AnnouncementHoldScope scope = AnnouncementHoldScope.All, string? channelName = null, CancellationToken cancellationToken = default) => ValueTask.FromResult(QueuePauseReason.BurstShield);

        /// <inheritdoc />
        public ValueTask<AnnouncementEnqueueResult> EnqueueAsync(AnnouncementEnqueueRequest request, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc />
        public ValueTask<IReadOnlyList<AnnouncementQueueItem>> GetItemsAsync(Guid wsId, AnnouncementItemStatus? status = null, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<AnnouncementQueueItem>>([.. this.Items.Where(i => i.WorkspaceId == wsId && (!status.HasValue || i.Status == status.Value))]);

        /// <inheritdoc />
        public ValueTask ConfigureWorkspacePolicyAsync(AnnouncementQueuePolicy policy, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc />
        public ValueTask<AnnouncementQueuePolicy> GetWorkspacePolicyAsync(Guid wsId, CancellationToken cancellationToken = default) => ValueTask.FromResult(new AnnouncementQueuePolicy(workspaceId, ChannelName: "main"));

        /// <inheritdoc />
        public ValueTask<IReadOnlyList<AnnouncementQueuePolicy>> GetChannelPoliciesAsync(Guid wsId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<AnnouncementQueuePolicy>>([new AnnouncementQueuePolicy(workspaceId, ChannelName: "main"), new AnnouncementQueuePolicy(workspaceId, ChannelName: "vip")]);

        /// <inheritdoc />
        public ValueTask NotifyStreamOnlineAsync(Guid wsId, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc />
        public ValueTask NotifyStreamOfflineAsync(Guid wsId, int postStreamGracePeriodMinutes = 30, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc />
        public ValueTask<int> ProcessDueItemsAsync(Guid? wsId = null, CancellationToken cancellationToken = default) => ValueTask.FromResult(0);

        /// <inheritdoc />
        public ValueTask<bool> ApproveItemAsync(Guid wsId, Guid itemId, bool stripViewerMessage = false, CancellationToken cancellationToken = default) => ValueTask.FromResult(true);

        /// <inheritdoc />
        public ValueTask<bool> RejectItemAsync(Guid wsId, Guid itemId, CancellationToken cancellationToken = default) => ValueTask.FromResult(true);

        /// <inheritdoc />
        public ValueTask<bool> IsTtsMutedAsync(Guid wsId, CancellationToken cancellationToken = default) => ValueTask.FromResult(false);

        /// <inheritdoc />
        public ValueTask SetTtsMutedAsync(Guid wsId, bool isMuted, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc />
        public ValueTask<bool> SkipCurrentAsync(Guid wsId, CancellationToken cancellationToken = default) => ValueTask.FromResult(false);

        /// <inheritdoc />
        public ValueTask<int> ClearQueuedAsync(Guid wsId, CancellationToken cancellationToken = default) => ValueTask.FromResult(0);

        /// <inheritdoc />
        public ValueTask<bool> ReorderItemAsync(Guid wsId, Guid itemId, int newIndex, CancellationToken cancellationToken = default)
        {
            this.LastReordered = (itemId, newIndex);
            return ValueTask.FromResult(true);
        }

        /// <inheritdoc />
        public ValueTask<bool> PlayNextNowAsync(Guid wsId, Guid itemId, CancellationToken cancellationToken = default) => ValueTask.FromResult(true);

        /// <inheritdoc />
        public ValueTask<bool> ReplayItemAsync(Guid wsId, Guid itemId, CancellationToken cancellationToken = default) => ValueTask.FromResult(true);

        /// <inheritdoc />
        public ValueTask<bool> ApproveItemWithAuditAsync(Guid wsId, Guid itemId, bool stripViewerMessage = false, string? redactedMessageOverride = null, Guid? moderatedByPanelUserId = null, string? moderatorDisplayName = null, CancellationToken cancellationToken = default)
        {
            this.LastAuditApproval = (itemId, stripViewerMessage, redactedMessageOverride, moderatedByPanelUserId, moderatorDisplayName);
            return ValueTask.FromResult(true);
        }

        /// <inheritdoc />
        public ValueTask<bool> RejectItemWithAuditAsync(Guid wsId, Guid itemId, Guid? moderatedByPanelUserId = null, string? moderatorDisplayName = null, CancellationToken cancellationToken = default)
        {
            this.LastAuditRejection = (itemId, moderatedByPanelUserId, moderatorDisplayName);
            return ValueTask.FromResult(true);
        }
    }
}
