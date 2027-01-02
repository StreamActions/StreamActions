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
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Microsoft.JSInterop;
using StreamActions.Core.Actions;
using StreamActions.Core.Auth;
using StreamActions.Core.Configuration;
using StreamActions.Core.Counters;
using StreamActions.Core.Entities.Auth;
using StreamActions.Core.Entities.Configuration;
using StreamActions.Core.Entities.Features;
using StreamActions.Core.Entities.Workspaces;
using StreamActions.Core.Events;
using StreamActions.Core.Moderation;
using StreamActions.Core.Overlays;
using StreamActions.Core.Plugins;
using StreamActions.Core.Polls;
using StreamActions.Core.Queues;
using StreamActions.Core.Raffles;
using StreamActions.Core.Scripting;
using StreamActions.Core.Security;
using StreamActions.Core.SongRequests;
using StreamActions.Core.Templates;
using StreamActions.Core.Timers;
using StreamActions.Core.Workspaces;
using StreamActions.Web.Components.Layout;
using StreamActions.Web.Components.Pages;
using StreamActions.Web.Overlays;
using StreamActions.Web.Security;
using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Security.Claims;
using System.Text.Json;
using Xunit;
using OverlaysPage = StreamActions.Web.Components.Pages.Overlays;
using XunitTestContext = Xunit.TestContext;

namespace StreamActions.Web.Tests;

/// <summary>
/// Comprehensive bUnit interaction and edge-case tests covering <see cref="OverlayEditor"/>,
/// <see cref="Moderation"/>, <see cref="ActionBlocksEditor"/>, <see cref="Plugins"/>,
/// <see cref="DataStoreEditor"/>, <see cref="OverlaysPage"/>, <see cref="MediaLibrary"/>,
/// and <see cref="Songs"/>.
/// </summary>
public sealed class WebPagesBUnitCoverageTests
{
    #region OverlayEditor

    /// <summary>
    /// Verifies that <see cref="OverlayEditor"/> renders the expected banners when no workspace is selected,
    /// when view permission is denied, and when the requested overlay does not exist.
    /// </summary>
    [Fact]
    [Trait("Member", "OverlayEditor")]
    public void OverlayEditor_WhenNoWorkspaceUnauthorizedOrNotFound_RendersExpectedBanners()
    {
        Guid missingOverlayId = Guid.CreateVersion7();
        PanelUser user = CreatePanelUser("StudioViewer");
        AccessibleWorkspace workspace = CreateAccessibleWorkspace(user.Id, "StudioEmpty");

        using (BunitContext noWsCtx = new())
        {
            _ = noWsCtx.AddAuthorization().SetAuthorized("StudioViewer").SetPolicies(AuthClaims.PanelAuthenticatedPolicy);
            _ = noWsCtx.Services.AddSingleton<IWorkspaceSessionContext>(new MutableWorkspaceSessionContext(null));
            IRenderedComponent<OverlayEditor> cut = noWsCtx.Render<OverlayEditor>(p => p.Add(c => c.OverlayId, missingOverlayId));
            _ = cut.Find("[data-editor-no-workspace='true']").Should().NotBeNull();
        }

        using (BunitContext deniedCtx = new())
        {
            _ = deniedCtx.AddAuthorization().SetAuthorized("StudioViewer").SetPolicies(AuthClaims.PanelAuthenticatedPolicy);
            _ = deniedCtx.Services.AddSingleton<AuthenticationStateProvider>(new StubAuthStateProvider(AuthClaims.BuildClaimsPrincipal(user)));
            _ = deniedCtx.Services.AddSingleton<IWorkspaceSessionContext>(new MutableWorkspaceSessionContext(workspace));
            _ = deniedCtx.Services.AddSingleton<IPermissionService>(new AllowListPermissionService([]));
            IRenderedComponent<OverlayEditor> cut = deniedCtx.Render<OverlayEditor>(p => p.Add(c => c.OverlayId, missingOverlayId));
            _ = cut.Find("[data-editor-unauthorized='true']").Should().NotBeNull();
        }

        using BunitContext notFoundCtx = new();
        _ = notFoundCtx.AddAuthorization().SetAuthorized("StudioViewer").SetPolicies(AuthClaims.PanelAuthenticatedPolicy);
        _ = notFoundCtx.Services.AddSingleton<AuthenticationStateProvider>(new StubAuthStateProvider(AuthClaims.BuildClaimsPrincipal(user)));
        _ = notFoundCtx.Services.AddSingleton<IWorkspaceSessionContext>(new MutableWorkspaceSessionContext(workspace));
        _ = notFoundCtx.Services.AddSingleton<IPermissionService>(new AllowListPermissionService([BuiltInPermissionKeys.FeatureOverlays, BuiltInPermissionKeys.UiOverlaysView]));
        _ = notFoundCtx.Services.AddSingleton<IWorkspaceOverlayService>(new StubOverlayService());
        IRenderedComponent<OverlayEditor> notFoundCut = notFoundCtx.Render<OverlayEditor>(p => p.Add(c => c.OverlayId, missingOverlayId));
        _ = notFoundCut.Find("[data-editor-not-found='true']").Should().NotBeNull();
    }

    /// <summary>
    /// Verifies that <see cref="OverlayEditor"/> handles layer groups, all component config pickers,
    /// layout/animation fields, template formatting buttons, variations, CSS diagnostics, JS callbacks,
    /// undo/redo, preview/live test alerts, token URLs, revert, duplicate, export, PUT outcomes, and quick actions.
    /// </summary>
    [Fact]
    [Trait("Member", "OverlayEditor")]
    public async Task OverlayEditor_WhenLayersComponentsPropertiesAndActionsUsed_UpdatesStateAndHandlesCallbacks()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        PanelUser owner = CreatePanelUser("EditorLead");
        AccessibleWorkspace accessible = CreateAccessibleWorkspace(owner.Id, "StudioFull");
        Guid wsId = accessible.Workspace.Id;

        Guid layerId = Guid.CreateVersion7();
        Guid alertCompId = Guid.CreateVersion7();
        OverlayDefinitionDocument initialDoc = new()
        {
            Layers =
            [
                new OverlayLayerGroup { Id = layerId, Name = "Main Layer", ZIndex = 10, IsVisible = true, IsLocked = false, IsExpanded = true },
            ],
            Components =
            [
                new OverlayComponentDefinition
                {
                    Id = alertCompId,
                    ComponentType = "alert_box",
                    Name = "Primary Alert",
                    LayerGroupId = layerId,
                    X = 100,
                    Y = 80,
                    Width = 480,
                    Height = 200,
                    Opacity = 0.9,
                    ZIndex = 1,
                    IsVisible = true,
                    IsLocked = false,
                    ConfigJson = "{}",
                    TextTemplate = "{bold}{display_name}{/bold}",
                    TextLayout = new OverlayTextLayout(),
                },
            ],
        };

        StubOverlayService overlayService = new();
        OverlaySaveResult created = await overlayService.CreateAsync(
            new OverlayCreateRequest(wsId, "Main Canvas", "main-canvas", 1920, 1080, OverlayScalingMode.ProportionalFit, initialDoc, ".x{color:red;}"),
            ct);
        WorkspaceOverlay overlay = created.Overlay!;

        StubMediaAssetService mediaService = new();
        Guid imageAssetId = Guid.CreateVersion7();
        Guid audioAssetId = Guid.CreateVersion7();
        mediaService.Assets.Add(CreateMediaAsset(imageAssetId, wsId, "bg/ref.png", "Ref BG", "image/png", 2048));
        mediaService.Assets.Add(CreateMediaAsset(audioAssetId, wsId, "sfx/ding.mp3", "Ding SFX", "audio/mpeg", 4096));

        StubCountdownTimerService timerService = new(wsId);
        StubCounterService counterService = new(wsId);
        StubPollService pollService = new(wsId);
        StubViewerQueueService viewerQueueService = new(wsId);
        StubRaffleService raffleService = new(wsId);
        StubCupService cupService = new();
        cupService.Cups.Add(new CupStateSnapshot(Guid.CreateVersion7(), wsId, "bits-jar", overlay.Id, null, 50, 20, CupOverflowBehavior.SpillOver, "jar", null, null, [], DateTimeOffset.UtcNow));
        StubTokenService tokenService = new() { RequireExpiry = true, MaxLifetimeDays = 7 };
        StubQueueService queueService = new(wsId);
        queueService.Items.Add(CreateQueueItem(wsId, "main", "u1", "ViewerOne", AnnouncementItemStatus.Queued));
        using OverlayPresenceTracker presenceTracker = new();
        using InMemoryEventBus eventBus = new(NullLogger<InMemoryEventBus>.Instance);
        MutableWorkspaceSessionContext wsSession = new(accessible);

        using BunitContext ctx = new();
        _ = ctx.JSInterop.Setup<string?>("streamActionsShell.activateFocusTrap", _ => true).SetResult("ft-ed");
        _ = ctx.JSInterop.SetupVoid("streamActionsShell.deactivateFocusTrap", _ => true).SetVoidResult();
        BunitJSModuleInterop studioJs = ctx.JSInterop.SetupModule("./js/overlay-studio.js");
        _ = studioJs.Setup<string?>("initCanvas", _ => true).SetResult("ctrl-1");
        _ = studioJs.SetupVoid("updateCanvasOptions", _ => true).SetVoidResult();
        _ = studioJs.SetupVoid("disposeCanvas", _ => true).SetVoidResult();
        _ = studioJs.SetupVoid("downloadJson", _ => true).SetVoidResult();
        _ = studioJs.Setup<bool>("copyText", _ => true).SetResult(true);
        _ = studioJs.Setup<OverlayEditor.OverlayPutFetchResult>("saveOverlayPut", _ => true)
            .SetResult(new OverlayEditor.OverlayPutFetchResult(true, 200, "not-json"));
        _ = studioJs.Setup<OverlayEditor.OverlayPutFetchResult>("sendTestAlertPost", _ => true)
            .SetResult(new OverlayEditor.OverlayPutFetchResult(true, 200, "{\"warning\":\"0 renderers online\"}"));

        _ = ctx.AddAuthorization().SetAuthorized("EditorLead").SetPolicies(AuthClaims.PanelAuthenticatedPolicy);
        _ = ctx.Services.AddSingleton<AuthenticationStateProvider>(new StubAuthStateProvider(AuthClaims.BuildClaimsPrincipal(owner)));
        _ = ctx.Services.AddSingleton<IPermissionService>(new AllowAllPermissionService());
        _ = ctx.Services.AddSingleton<IWorkspaceSessionContext>(wsSession);
        _ = ctx.Services.AddSingleton<IInstanceSettingsService>(new StubInstanceSettingsService(new InstanceSettings { InstanceName = "TestStudio" }));
        _ = ctx.Services.AddSingleton<IWorkspaceOverlayService>(overlayService);
        _ = ctx.Services.AddSingleton<IOverlayComponentCatalog>(new OverlayComponentCatalog([new BuiltInOverlayComponentProvider()]));
        _ = ctx.Services.AddSingleton<IWorkspaceMediaAssetService>(mediaService);
        _ = ctx.Services.AddSingleton<ICountdownTimerService>(timerService);
        _ = ctx.Services.AddSingleton<ICounterService>(counterService);
        _ = ctx.Services.AddSingleton<IPollService>(pollService);
        _ = ctx.Services.AddSingleton<IViewerQueueService>(viewerQueueService);
        _ = ctx.Services.AddSingleton<IRaffleService>(raffleService);
        _ = ctx.Services.AddSingleton<IOverlayCupService>(cupService);
        _ = ctx.Services.AddSingleton<IVerifierTokenService>(tokenService);
        _ = ctx.Services.AddSingleton<IAnnouncementQueueService>(queueService);
        _ = ctx.Services.AddSingleton<IOverlayPresenceTracker>(presenceTracker);
        _ = ctx.Services.AddSingleton<IEventBus>(eventBus);

        IRenderedComponent<OverlayEditor> cut = ctx.Render<OverlayEditor>(p => p
            .Add(c => c.OverlayId, overlay.Id)
            .Add(c => c.ViewportWidthPx, 1280));

        // Toolbar controls & high-res advisory.
        await cut.ChangeElementAsync("[data-editor-name-input='true']", "Updated Canvas");
        await cut.ChangeElementAsync("[data-editor-width-input='true']", "3840");
        await cut.ChangeElementAsync("[data-editor-height-input='true']", "2160");
        await cut.ChangeElementAsync("[data-editor-scaling-select='true']", nameof(OverlayScalingMode.Native1To1));
        _ = cut.Find("[data-editor-perf-warning='high-res']").Should().NotBeNull();
        await cut.ChangeElementAsync("[data-editor-zoom-select='true']", "1");
        await cut.ChangeElementAsync("#editor-overlay-name", "Updated Canvas 2");
        await cut.ClickElementAsync("[data-editor-toggle-layers='true']");
        await cut.ClickElementAsync("[data-editor-toggle-layers='true']");
        await cut.ClickElementAsync("[data-editor-toggle-props='true']");
        await cut.ClickElementAsync("[data-editor-toggle-props='true']");
        await cut.ChangeElementAsync("input[type='checkbox']", false);
        await cut.ChangeElementAsync("[data-editor-reference-bg='true']", imageAssetId.ToString("D"));

        // Layer group toggle/lock/visibility/expand/add/delete.
        await cut.ClickElementAsync("[data-editor-layer-visible='" + layerId + "']");
        await cut.ClickElementAsync("[data-editor-layer-lock='" + layerId + "']");
        await cut.ClickElementAsync($"[data-editor-layer-group='{layerId}'] button[aria-label='Toggle layer group']");
        await cut.ClickElementAsync($"[data-editor-layer-group='{layerId}'] button[aria-label='Toggle layer group']");
        await cut.ClickElementAsync("[data-editor-add-layer='true']");
        await cut.ClickElementAsync($"[data-editor-layer-group='{layerId}'] button[title='Delete layer group']");

        // Selected component properties, layout, WYSIWYG formatting, variations, CSS.
        await cut.ClickElementAsync($"[data-editor-layer-item='{alertCompId}']");
        await cut.ClickElementAsync($"[data-editor-comp-visible='{alertCompId}']");
        await cut.ClickElementAsync($"[data-editor-comp-visible='{alertCompId}']");
        await cut.ClickElementAsync($"[data-editor-comp-lock='{alertCompId}']");
        await cut.ClickElementAsync($"[data-editor-comp-lock='{alertCompId}']");
        await cut.ChangeElementAsync("#prop-comp-name", "Renamed Alert");
        await cut.ChangeElementAsync("#prop-x", "120");
        await cut.ChangeElementAsync("#prop-y", "90");
        await cut.ChangeElementAsync("#prop-w", "500");
        await cut.ChangeElementAsync("#prop-h", "240");
        await cut.ChangeElementAsync("#prop-rot", "15");
        await cut.ChangeElementAsync("#prop-op", "0.75");
        await cut.InvokeAsync(() => cut.FindAll("button").First(static b => b.TextContent.Trim() == "Z+").ClickAsync());
        await cut.InvokeAsync(() => cut.FindAll("button").First(static b => b.TextContent.Trim() == "Z-").ClickAsync());
        await cut.ChangeElementAsync("#cfg-alert-media", imageAssetId.ToString("D"));
        await cut.ChangeElementAsync("#cfg-alert-audio", audioAssetId.ToString("D"));
        await cut.ChangeElementAsync("#layout-pos", nameof(OverlayTextPosition.Below));
        await cut.ChangeElementAsync("#layout-fit", nameof(OverlayMediaFitMode.Cover));
        await cut.ChangeElementAsync("#layout-ox", "10");
        await cut.ChangeElementAsync("#layout-oy", "20");
        await cut.ChangeElementAsync("#layout-delay", "150");
        await cut.ChangeElementAsync("#layout-hold", "4000");
        await cut.ChangeElementAsync("#layout-entry", "slide");
        await cut.ChangeElementAsync("#layout-exit", "zoom");
        await cut.ChangeElementAsync("#layout-vol", "0.6");
        await cut.ClickElementAsync("[data-editor-fmt='bold']");
        await cut.ClickElementAsync("[data-editor-fmt='italic']");
        await cut.ClickElementAsync("[data-editor-fmt='underline']");
        await cut.ClickElementAsync("[data-editor-fmt='color']");
        await cut.ClickElementAsync("[data-editor-fmt='size']");
        await cut.ClickElementAsync("[data-editor-fmt='font']");
        await cut.ClickElementAsync("[data-editor-fmt='anim']");
        await cut.ClickElementAsync("[data-editor-fmt='br']");
        await cut.ClickElementAsync("[data-editor-var-chip='display_name']");
        await cut.InvokeAsync(() => cut.Find("[data-editor-wysiwyg-input='true']").Input("{display_name} cheered!"));

        // Variations add/edit/remove.
        await cut.ClickElementAsync("[data-editor-add-variation='true']");
        await cut.InvokeAsync(() => cut.Find("[data-editor-variation-id]").QuerySelectorAll("input")[0].ChangeAsync(new ChangeEventArgs { Value = "Big Cheer" }));
        await cut.InvokeAsync(() => cut.Find("[data-editor-variation-id]").QuerySelectorAll("input")[1].ChangeAsync(new ChangeEventArgs { Value = "cheer" }));
        await cut.InvokeAsync(() => cut.Find("[data-editor-variation-id]").QuerySelector("select")!.ChangeAsync(new ChangeEventArgs { Value = nameof(OverlayVariationConditionMode.Exact) }));
        await cut.InvokeAsync(() => cut.Find("[data-editor-variation-id]").QuerySelectorAll("input")[2].ChangeAsync(new ChangeEventArgs { Value = "500" }));
        await cut.InvokeAsync(() => cut.Find("[data-editor-variation-id]").QuerySelector("button")!.ClickAsync());

        // Component CSS diagnostics.
        await cut.InvokeAsync(() => cut.Find("[data-editor-component-css='true']").Input("@import url('https://bad.example/x.css');"));
        _ = cut.Find("[data-editor-css-diagnostics='true']").TextContent.Should().Contain("Blocked");

        // Add component variants to cover every component-config branch and multi-video warning.
        string[] componentTypes =
        [
            "countdown_timer",
            "animated_counter",
            "image_gif",
            "audio_soundboard",
            "poll_prediction",
            "viewer_queue",
            "raffle_giveaway",
            "now_playing",
            "flying_emotes",
            "bits_cup",
            "text_label",
            "looping_video",
            "looping_video",
            "looping_video",
        ];
        foreach (string compType in componentTypes)
        {
            await cut.ClickElementAsync($"[data-editor-add-component='{compType}']");
            if (compType == "countdown_timer")
            {
                await cut.ChangeElementAsync("[data-editor-picker-timer='true']", timerService.TimerId.ToString("D"));
                await cut.ChangeElementAsync("#cfg-timer-fmt", "mm:ss");
            }
            else if (compType == "animated_counter")
            {
                await cut.ChangeElementAsync("[data-editor-picker-counter='true']", "deaths");
                await cut.ChangeElementAsync("#cfg-counter-prefix", "Deaths: ");
                await cut.ChangeElementAsync("#cfg-counter-suffix", "x");
            }
            else if (compType == "image_gif")
            {
                await cut.ChangeElementAsync("[data-editor-picker-media='true']", imageAssetId.ToString("D"));
            }
            else if (compType == "audio_soundboard")
            {
                await cut.ChangeElementAsync("#cfg-sb-audio", audioAssetId.ToString("D"));
                await cut.ChangeElementAsync("#cfg-sb-hook", "airhorn");
            }
            else if (compType == "poll_prediction")
            {
                await cut.ChangeElementAsync("[data-editor-picker-poll='true']", pollService.PollId.ToString("D"));
                await cut.ChangeElementAsync("#cfg-poll-chart", "PieChart");
            }
            else if (compType == "viewer_queue")
            {
                await cut.ChangeElementAsync("#cfg-vq-bind", viewerQueueService.QueueId.ToString("D"));
            }
            else if (compType == "raffle_giveaway")
            {
                await cut.ChangeElementAsync("#cfg-raffle-bind", raffleService.RaffleId.ToString("D"));
            }
            else if (compType == "flying_emotes")
            {
                await cut.ChangeElementAsync("#cfg-fe-size", "64");
                await cut.ChangeElementAsync("#cfg-fe-max", "25");
                await cut.ChangeElementAsync("#cfg-fe-classes", "{}");
                await cut.ChangeElementAsync("[data-editor-fe-provider='twitch']", false);
                await cut.ChangeElementAsync("[data-editor-fe-provider='twitch']", true);
            }
            else if (compType == "bits_cup")
            {
                await cut.ChangeElementAsync("#cfg-cup-preset", "glass");
                await cut.ChangeElementAsync("#cfg-cup-overflow", "AutoDrainOldest");
                await cut.ChangeElementAsync("#cfg-cup-bg", imageAssetId.ToString("D"));
                await cut.ChangeElementAsync("#cfg-cup-fg", imageAssetId.ToString("D"));
            }
            else if (compType == "text_label")
            {
                await cut.ChangeElementAsync("#cfg-raw-json", "{\"align\":\"center\"}");
            }
        }

        _ = cut.Find("[data-editor-perf-warning='multi-video']").Should().NotBeNull();

        // JSInvokable callbacks, undo/redo, and delete component.
        await cut.InvokeAsync(() => cut.Instance.CommitComponentGeometryAsync(alertCompId.ToString("D"), 10, 20, 300, 150));
        await cut.InvokeAsync(() => cut.Instance.TriggerUndoAsync());
        await cut.InvokeAsync(() => cut.Instance.TriggerRedoAsync());
        await cut.ClickElementAsync("[data-editor-undo='true']");
        await cut.ClickElementAsync("[data-editor-redo='true']");
        await cut.ClickElementAsync("[data-editor-delete-component='true']");

        // Preview toggle, live test alert warning/ok/error, Copy URL/Rotate Token/Dismiss, Export, Revert, Duplicate.
        await cut.ClickElementAsync("[data-editor-toggle-preview='true']");
        _ = cut.Find("[data-editor-preview-iframe='true']").Should().NotBeNull();
        await cut.ClickElementAsync("[data-editor-toggle-preview='true']");

        await cut.ClickElementAsync("[data-editor-test-live='true']");
        _ = cut.Find("[data-editor-warning='true']").TextContent.Should().Contain("0 renderers");

        _ = studioJs.Setup<OverlayEditor.OverlayPutFetchResult>("sendTestAlertPost", _ => true)
            .SetResult(new OverlayEditor.OverlayPutFetchResult(true, 200, "{}"));
        await cut.ClickElementAsync("[data-editor-test-live='true']");
        _ = cut.Find("[data-editor-status='true']").TextContent.Should().Contain("Dispatched synthetic");

        _ = studioJs.Setup<OverlayEditor.OverlayPutFetchResult>("sendTestAlertPost", _ => true)
            .SetResult(new OverlayEditor.OverlayPutFetchResult(false, 500, "err"));
        await cut.ClickElementAsync("[data-editor-test-live='true']");
        _ = cut.Find("[data-editor-error='true']").TextContent.Should().Contain("500");

        await cut.ClickElementAsync("[data-editor-copy-url='true']");
        _ = cut.Find("[data-editor-generated-url='true']").TextContent.Should().Contain("#token=");
        await cut.ClickElementAsync("[data-editor-rotate-token='true']");
        await cut.ClickElementAsync("[data-editor-url-banner='true'] button");

        await cut.ClickElementAsync("[data-editor-save='true']");
        _ = cut.Find("[data-editor-revision]").TextContent.Should().Be("Rev 2");

        _ = studioJs.Setup<OverlayEditor.OverlayPutFetchResult>("saveOverlayPut", _ => true)
            .SetResult(new OverlayEditor.OverlayPutFetchResult(false, 409, "{}"));
        await cut.ClickElementAsync("[data-editor-save='true']");
        _ = cut.Find("[data-editor-error='true']").TextContent.Should().Contain("409");

        _ = studioJs.Setup<OverlayEditor.OverlayPutFetchResult>("saveOverlayPut", _ => true)
            .SetResult(new OverlayEditor.OverlayPutFetchResult(false, 503, "{}"));
        await cut.ClickElementAsync("[data-editor-save='true']");
        _ = cut.Find("[data-editor-error='true']").TextContent.Should().Contain("503");

        _ = studioJs.Setup<OverlayEditor.OverlayPutFetchResult>("saveOverlayPut", _ => true)
            .SetException(new JSException("boom"));
        await cut.ClickElementAsync("[data-editor-save='true']");
        _ = cut.Find("[data-editor-error='true']").TextContent.Should().Contain("boom");

        await cut.ClickElementAsync("[data-editor-export='true']");
        await cut.ClickElementAsync("[data-editor-revert='true']");
        await cut.ClickElementAsync("[data-editor-duplicate='true']");

        // Live presence + queue event + workspace change callbacks.
        await presenceTracker.RegisterConnectionAsync("conn-ed", wsId, overlay.Id, isVisible: true, isProgramActive: true, isEditorPreview: false, ct);
        await eventBus.PublishAsync(new AnnouncementQueueUpdatedEvent(wsId, DateTimeOffset.UtcNow), ct);
        wsSession.RaiseChanged();
        cut.WaitForAssertion(() => _ = cut.Find("[data-editor-renderers]").TextContent.Should().Contain("1 live"), BunitInteractionExtensions.DefaultWaitTimeout);

        // Quick actions on narrow viewport.
        IRenderedComponent<OverlayEditor> mobileCut = ctx.Render<OverlayEditor>(p => p
            .Add(c => c.OverlayId, overlay.Id)
            .Add(c => c.ViewportWidthPx, 390));
        await mobileCut.ClickElementAsync("[data-editor-quick-copy-url='true']");
        await mobileCut.ClickElementAsync("[data-editor-quick-rotate-token='true']");
        await mobileCut.ClickElementAsync("[data-editor-quick-pause='true']");
        await mobileCut.ClickElementAsync("[data-editor-quick-pause='true']");
        await mobileCut.ClickElementAsync("[data-editor-quick-skip='true']");
        await mobileCut.ClickElementAsync("[data-editor-quick-mute='true']");
        await mobileCut.ClickElementAsync("[data-editor-quick-mute='true']");
        await mobileCut.ClickElementAsync("[data-editor-quick-clear-cup='true']");
        await mobileCut.ClickElementAsync("[data-editor-quick-queue='true']");
        _ = mobileCut.Find("[data-live-queue-drawer='true']").Should().NotBeNull();
    }

    #endregion

    #region Moderation

    /// <summary>
    /// Verifies that <see cref="Moderation"/> displays a no-workspace banner when no workspace is active.
    /// </summary>
    [Fact]
    [Trait("Member", "Moderation")]
    public void Moderation_WhenNoWorkspace_ShowsNoWorkspaceNotice()
    {
        using InMemoryEventBus eventBus = new(NullLogger<InMemoryEventBus>.Instance);
        using BunitContext ctx = new();
        _ = ctx.AddAuthorization().SetAuthorized("mod").SetPolicies(AuthClaims.PanelAuthenticatedPolicy);
        InMemoryModerationStore store = new();
        PermitService permitService = new(store);
        LockdownService lockdownService = new(store, eventBus: eventBus);
        RaidBurstShieldService burstService = new(store, new InMemoryAnnouncementQueueService(), lockdownService, eventBus: eventBus);
        _ = ctx.Services.AddSingleton<IEventBus>(eventBus);
        _ = ctx.Services.AddSingleton<IModerationStore>(store);
        _ = ctx.Services.AddSingleton<IModerationService>(new ModerationService(store, permitService, new ModerationPolicyEvaluator(), new ModerationEnforcementExecutor(new StubOutboundChatDispatcher()), lockdownService: lockdownService, raidBurstShieldService: burstService, eventBus: eventBus));
        _ = ctx.Services.AddSingleton<ILockdownService>(lockdownService);
        _ = ctx.Services.AddSingleton<IRaidBurstShieldService>(burstService);
        _ = ctx.Services.AddSingleton<IPermitService>(permitService);
        _ = ctx.Services.AddSingleton<IBlocklistSubscriptionService>(new StubBlocklistSubscriptionService());
        _ = ctx.Services.AddSingleton<IPermissionService>(new AllowAllPermissionService());
        _ = ctx.Services.AddSingleton<IWorkspaceSessionContext>(new MutableWorkspaceSessionContext(null));

        IRenderedComponent<Moderation> cut = ctx.Render<Moderation>();
        _ = cut.Find("[data-moderation-no-workspace='true']").Should().NotBeNull();
    }

    /// <summary>
    /// Verifies that <see cref="Moderation"/> supports filter rule CRUD/edit/toggle/search/delete,
    /// category punishment policy static/escalating editors, permits, burst shield clearing,
    /// blocklist subscription validation/sync/toggle/delete, and live <see cref="ModerationEvent"/> updates.
    /// </summary>
    [Fact]
    [Trait("Member", "Moderation")]
    public async Task Moderation_WhenRulesPoliciesPermitsSubscriptionsAndBurstManaged_UpdatesState()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        PanelUser mod = CreatePanelUser("LeadMod");
        AccessibleWorkspace accessible = CreateAccessibleWorkspace(mod.Id, "ModWS");
        Guid wsId = accessible.Workspace.Id;

        using InMemoryEventBus eventBus = new(NullLogger<InMemoryEventBus>.Instance);
        InMemoryModerationStore store = new();
        PermitService permitService = new(store);
        LockdownService lockdownService = new(store, eventBus: eventBus);
        RaidBurstShieldService burstService = new(store, new InMemoryAnnouncementQueueService(), lockdownService, eventBus: eventBus);
        StubBlocklistSubscriptionService blocklistService = new();
        ModerationService modService = new(store, permitService, new ModerationPolicyEvaluator(), new ModerationEnforcementExecutor(new StubOutboundChatDispatcher()), lockdownService: lockdownService, raidBurstShieldService: burstService, eventBus: eventBus);
        MutableWorkspaceSessionContext wsSession = new(accessible);

        using BunitContext ctx = new();
        _ = ctx.AddAuthorization().SetAuthorized("LeadMod").SetPolicies(AuthClaims.PanelAuthenticatedPolicy);
        _ = ctx.Services.AddSingleton<AuthenticationStateProvider>(new StubAuthStateProvider(AuthClaims.BuildClaimsPrincipal(mod)));
        _ = ctx.Services.AddSingleton<IEventBus>(eventBus);
        _ = ctx.Services.AddSingleton<IModerationStore>(store);
        _ = ctx.Services.AddSingleton<IModerationService>(modService);
        _ = ctx.Services.AddSingleton<ILockdownService>(lockdownService);
        _ = ctx.Services.AddSingleton<IRaidBurstShieldService>(burstService);
        _ = ctx.Services.AddSingleton<IPermitService>(permitService);
        _ = ctx.Services.AddSingleton<IBlocklistSubscriptionService>(blocklistService);
        _ = ctx.Services.AddSingleton<IPermissionService>(new AllowAllPermissionService());
        _ = ctx.Services.AddSingleton<IWorkspaceSessionContext>(wsSession);
        _ = ctx.Services.AddSingleton<IInstanceSettingsService>(new StubInstanceSettingsService(new InstanceSettings()));

        IRenderedComponent<Moderation> cut = ctx.Render<Moderation>();

        // Lockdown with duration and timeout.
        await cut.ChangeElementAsync("[data-lockdown-duration='true']", "600");
        await cut.ChangeElementAsync("[data-lockdown-timeout='true']", "180");
        await cut.ChangeElementAsync("[data-lockdown-reason='true']", "Burst raid");
        await cut.ClickElementAsync("[data-lockdown-enable='true']");
        _ = cut.Find("[data-lockdown-status-badge='true']").TextContent.Should().Be("Active");

        // Filter rule create with full targeting fields, edit, cancel, toggle, and delete.
        await cut.ChangeElementAsync("[data-rule-name='true']", "Targeted Rule");
        await cut.ChangeElementAsync("[data-rule-pattern='true']", "spoilerword");
        await cut.ChangeElementAsync("[data-rule-required-game='true']", "RPG");
        await cut.ChangeElementAsync("[data-rule-required-title='true']", "Blind");
        await cut.ChangeElementAsync("[data-rule-exempt-game='true']", "Just Chatting");
        await cut.ChangeElementAsync("[data-rule-exempt-title='true']", "AMA");
        await cut.ChangeElementAsync("[data-rule-first-time-only='true']", true);
        await cut.ChangeElementAsync("[data-rule-min-account-age='true']", "7");
        await cut.ChangeElementAsync("[data-rule-suspicious-only='true']", true);
        await cut.ClickElementAsync("[data-save-filter-rule='true']");

        ModerationFilterRule rule = (await store.GetFilterRulesAsync(wsId, ct)).Should().ContainSingle().Subject;
        await cut.ClickElementAsync($"[data-rule-edit='{rule.Id}']");
        await cut.ClickElementAsync("[data-cancel-filter-rule='true']");
        await cut.ClickElementAsync($"[data-rule-edit='{rule.Id}']");
        await cut.ChangeElementAsync("[data-rule-name='true']", "Targeted Rule Updated");
        await cut.ClickElementAsync("[data-save-filter-rule='true']");
        await cut.ClickElementAsync($"[data-rule-toggle='{rule.Id}']");
        await cut.ClickElementAsync($"[data-rule-delete='{rule.Id}']");
        _ = (await store.GetFilterRulesAsync(wsId, ct)).Should().BeEmpty();

        // Category policy editor: Static -> Escalating -> add/remove step -> save.
        await cut.ChangeElementAsync("[data-policy-category='true']", nameof(ModerationFilterCategory.CapsOrSymbols));
        await cut.ChangeElementAsync("[data-policy-warning-mode='true']", nameof(WarningDeliveryMode.Silent));
        await cut.ChangeElementAsync("[data-policy-static-action='true']", nameof(ModerationActionType.Timeout));
        await cut.ChangeElementAsync("[data-policy-static-duration='true']", "120");
        await cut.ChangeElementAsync("[data-policy-static-template='true']", "Slow down!");
        await cut.ClickElementAsync("[data-save-category-policy='true']");

        await cut.ChangeElementAsync("[data-policy-mode='true']", nameof(PunishmentMode.Escalating));
        await cut.ClickElementAsync("[data-add-escalation-step='true']");
        await cut.ClickElementAsync("[data-add-escalation-step='true']");
        await cut.ClickElementAsync("[data-remove-escalation-step='1']");
        await cut.ClickElementAsync("[data-save-category-policy='true']");
        _ = cut.Find("[data-moderation-status='true']").TextContent.Should().Contain("Escalating");

        // Permits: validation error, valid grant, revoke.
        await cut.ChangeElementAsync("[data-permit-user-id='true']", string.Empty);
        await cut.ClickElementAsync("[data-grant-permit='true']");
        _ = cut.Find("[data-moderation-error='true']").TextContent.Should().Contain("required");

        await cut.ChangeElementAsync("[data-permit-user-id='true']", "user-42");
        await cut.ChangeElementAsync("[data-permit-username='true']", "TrustedBob");
        await cut.ChangeElementAsync("[data-permit-duration='true']", "120");
        await cut.ChangeElementAsync("[data-permit-uses='true']", "3");
        await cut.ClickElementAsync("[data-grant-permit='true']");
        ModerationPermit permit = (await permitService.GetActivePermitsAsync(wsId, cancellationToken: ct)).Should().ContainSingle().Subject;
        await cut.ClickElementAsync($"[data-revoke-permit='{permit.Id}']");
        _ = (await permitService.GetActivePermitsAsync(wsId, cancellationToken: ct)).Should().BeEmpty();

        // Blocklist subscriptions: invalid name, invalid HTTP URL, valid HTTPS add, sync 200 / 304 / failure, toggle, delete.
        await cut.ClickElementAsync("[data-add-subscription='true']");
        _ = cut.Find("[data-moderation-error='true']").TextContent.Should().Contain("name is required");

        await cut.ChangeElementAsync("[data-sub-name='true']", "Bad Url List");
        await cut.ChangeElementAsync("[data-sub-url='true']", "http://insecure.example/list.txt");
        await cut.ClickElementAsync("[data-add-subscription='true']");
        _ = cut.Find("[data-moderation-error='true']").TextContent.Should().Contain("HTTPS");

        await cut.ChangeElementAsync("[data-sub-name='true']", "Community List");
        await cut.ChangeElementAsync("[data-sub-url='true']", "https://safe.example/blocklist.txt");
        await cut.ChangeElementAsync("[data-sub-interval='true']", "30");
        await cut.ClickElementAsync("[data-add-subscription='true']");
        BlocklistSubscription sub = (await store.GetBlocklistSubscriptionsAsync(wsId, true, ct)).Should().ContainSingle().Subject;

        blocklistService.NextResult = new BlocklistSyncResult(true, 200, false, 12, null, null);
        await cut.ClickElementAsync($"[data-sync-subscription='{sub.Id}']");
        _ = cut.Find("[data-moderation-status='true']").TextContent.Should().Contain("12 entries");

        blocklistService.NextResult = new BlocklistSyncResult(true, 304, true, 12, null, null);
        await cut.ClickElementAsync($"[data-sync-subscription='{sub.Id}']");
        _ = cut.Find("[data-moderation-status='true']").TextContent.Should().Contain("304");

        blocklistService.NextResult = new BlocklistSyncResult(false, 502, false, 0, "Upstream error", null);
        await cut.ClickElementAsync($"[data-sync-subscription='{sub.Id}']");
        _ = cut.Find("[data-moderation-error='true']").TextContent.Should().Contain("Upstream error");

        await cut.ClickElementAsync($"[data-toggle-subscription='{sub.Id}']");
        await cut.ClickElementAsync($"[data-delete-subscription='{sub.Id}']");
        _ = (await store.GetBlocklistSubscriptionsAsync(wsId, true, ct)).Should().BeEmpty();

        // Publish live ModerationEvent and workspace change.
        await eventBus.PublishAsync(new ModerationEvent(wsId, "ActionTaken", "twitch", "c1", "u1", "spammer", "Links", null, "Timeout", null, "Spam", false, DateTimeOffset.UtcNow), ct);
        wsSession.RaiseChanged();
        cut.WaitForAssertion(() => _ = cut.Find("[data-moderation-workspace]").Should().NotBeNull(), BunitInteractionExtensions.DefaultWaitTimeout);
    }

    #endregion

    #region ActionBlocksEditor

    /// <summary>
    /// Verifies that <see cref="ActionBlocksEditor"/> renders no-workspace and unauthorized notices appropriately.
    /// </summary>
    [Fact]
    [Trait("Member", "ActionBlocksEditor")]
    public void ActionBlocksEditor_WhenNoWorkspaceOrUnauthorized_ShowsExpectedBanners()
    {
        PanelUser user = CreatePanelUser("NoPerm");
        AccessibleWorkspace accessible = CreateAccessibleWorkspace(user.Id, "AbEmpty");

        using (BunitContext noWsCtx = new())
        {
            _ = noWsCtx.Services.AddSingleton<IWorkspaceSessionContext>(new MutableWorkspaceSessionContext(null));
            IRenderedComponent<ActionBlocksEditor> cut = noWsCtx.Render<ActionBlocksEditor>();
            _ = cut.Find("[data-action-blocks-no-workspace='true']").Should().NotBeNull();
        }

        using BunitContext deniedCtx = new();
        _ = deniedCtx.Services.AddSingleton<AuthenticationStateProvider>(new StubAuthStateProvider(AuthClaims.BuildClaimsPrincipal(user)));
        _ = deniedCtx.Services.AddSingleton<IWorkspaceSessionContext>(new MutableWorkspaceSessionContext(accessible));
        _ = deniedCtx.Services.AddSingleton<IPermissionService>(new AllowListPermissionService([]));
        IRenderedComponent<ActionBlocksEditor> deniedCut = deniedCtx.Render<ActionBlocksEditor>();
        _ = deniedCut.Find("[data-action-blocks-unauthorized='true']").Should().NotBeNull();
    }

    /// <summary>
    /// Verifies full Profile and Task CRUD, schedule modes, trigger validation, quota errors,
    /// attaching existing and new profiles, step add/reorder/toggle/inline-condition/remove,
    /// and delete confirmations on <see cref="ActionBlocksEditor"/>.
    /// </summary>
    [Fact]
    [Trait("Member", "ActionBlocksEditor")]
    public async Task ActionBlocksEditor_WhenProfilesTasksAndStepsManaged_PersistsAndValidates()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        PanelUser owner = CreatePanelUser("AutoOwner");
        AccessibleWorkspace accessible = CreateAccessibleWorkspace(owner.Id, "AutoWS");
        Guid wsId = accessible.Workspace.Id;

        StubActionBlockStore store = new();
        StubScriptStore scriptStore = new();
        MutableWorkspaceSessionContext wsSession = new(accessible);
        ActionBlockCatalog catalog = new(
            CoreActionBlockCatalogFactory.CreateDefaultActions(),
            CoreActionBlockCatalogFactory.CreateDefaultTriggers(),
            [new CoreActionBlockPredicateProvider()]);

        using BunitContext ctx = new();
        _ = ctx.Services.AddSingleton<AuthenticationStateProvider>(new StubAuthStateProvider(AuthClaims.BuildClaimsPrincipal(owner)));
        _ = ctx.Services.AddSingleton<IWorkspaceSessionContext>(wsSession);
        _ = ctx.Services.AddSingleton<IPermissionService>(new AllowAllPermissionService());
        _ = ctx.Services.AddSingleton<IActionBlockStore>(store);
        _ = ctx.Services.AddSingleton<IWorkspaceScriptStore>(scriptStore);
        _ = ctx.Services.AddSingleton<IActionFlowRunner>(new StubActionFlowRunner());
        _ = ctx.Services.AddSingleton<ITagRegistry>(CoreTagRegistryFactory.CreateDefaultRegistry());
        _ = ctx.Services.AddSingleton<IActionBlockCatalog>(catalog);

        IRenderedComponent<ActionBlocksEditor> cut = ctx.Render<ActionBlocksEditor>();

        // Profile validation errors & OneShot / Keyword / Command / Interval triggers.
        await cut.ClickElementAsync("[data-create-profile='true']");
        await cut.ClickElementAsync("[data-save-profile='true']");
        _ = cut.Find("[data-action-blocks-error='true']").TextContent.Should().Contain("Name is required");

        await cut.ChangeElementAsync("[data-profile-name='true']", "Command Trigger Profile");
        await cut.ChangeElementAsync("[data-profile-trigger='true']", string.Empty);
        await cut.ClickElementAsync("[data-save-profile='true']");
        _ = cut.Find("[data-action-blocks-error='true']").TextContent.Should().Contain("primary trigger");

        await cut.ChangeElementAsync("[data-profile-trigger='true']", BuiltInTriggerIds.ChatKeyword);
        await cut.ChangeElementAsync("[data-profile-keyword-pattern='true']", "discord");
        await cut.ChangeElementAsync("[data-profile-trigger='true']", BuiltInTriggerIds.ChatCommand);
        await cut.ChangeElementAsync("[data-profile-command-trigger='true']", "!hi");
        await cut.ChangeElementAsync("[data-profile-trigger='true']", BuiltInTriggerIds.OneShotSchedule);
        await cut.InvokeAsync(() => cut.Find("[data-profile-oneshot-local='true']").Input("not-a-date"));
        await cut.ClickElementAsync("[data-save-profile='true']");
        _ = cut.Find("[data-action-blocks-error='true']").TextContent.Should().Contain("One-Shot");

        await cut.InvokeAsync(() => cut.Find("[data-timezone-search='true']").Input("UTC"));
        await cut.ChangeElementAsync("[data-profile-timezone='true']", "UTC");
        await cut.InvokeAsync(() => cut.Find("[data-profile-oneshot-local='true']").Input("2027-01-15T18:30"));
        await cut.ClickElementAsync("[data-save-profile='true']");

        WorkspaceActionBlockProfile profile = (await store.GetProfilesAsync(wsId, ct)).Should().ContainSingle().Subject;
        await cut.ClickElementAsync($"[data-edit-profile='{profile.Id}']");
        await cut.ChangeElementAsync("[data-profile-schedule-mode='true']", nameof(ProfileTriggerScheduleMode.Interval));
        await cut.ChangeElementAsync("[data-profile-interval-seconds='true']", "60");
        await cut.ClickElementAsync("[data-save-profile='true']");
        await cut.ClickElementAsync($"[data-toggle-profile='{profile.Id}']");
        _ = (await store.GetProfileByIdAsync(wsId, profile.Id, ct))!.IsEnabled.Should().BeFalse();

        await cut.ClickElementAsync($"[data-delete-profile='{profile.Id}']");
        await cut.ClickElementAsync("[data-cancel-delete-profile='true']");
        await cut.ClickElementAsync($"[data-delete-profile='{profile.Id}']");
        await cut.ClickElementAsync($"[data-confirm-delete-profile='{profile.Id}']");
        _ = (await store.GetProfilesAsync(wsId, ct)).Should().BeEmpty();

        // Seed one profile for task attachment tests.
        WorkspaceActionBlockProfile seedProfile = await store.UpsertProfileAsync(new WorkspaceActionBlockProfile
        {
            Id = Guid.CreateVersion7(),
            WorkspaceId = wsId,
            Name = "Raid Hook",
            IsEnabled = true,
            Trigger = new ProfileTriggerDefinition { TriggerId = BuiltInTriggerIds.ChatCommand, CommandTrigger = "!raid" },
        }, ct);

        // Switch to Tasks tab, create task, test validation errors, attach existing & new profiles.
        wsSession.RaiseChanged();
        await cut.ClickElementAsync("[data-action-blocks-tab='tasks']");
        await cut.ClickElementAsync("[data-create-task='true']");
        await cut.ClickElementAsync("[data-save-task='true']");
        _ = cut.Find("[data-action-blocks-error='true']").TextContent.Should().Contain("Task Name is required");

        await cut.ClickElementAsync("[data-attach-existing-profile='true']");
        _ = cut.Find("[data-action-blocks-error='true']").TextContent.Should().Contain("existing profile");

        await cut.ChangeElementAsync("[data-task-existing-profile-select='true']", seedProfile.Id.ToString("D"));
        await cut.ClickElementAsync("[data-attach-existing-profile='true']");
        _ = cut.Find("[data-action-blocks-status='true']").TextContent.Should().Contain("Raid Hook");

        await cut.ChangeElementAsync("[data-task-new-profile-trigger='true']", string.Empty);
        await cut.ClickElementAsync("[data-create-attach-profile='true']");
        _ = cut.Find("[data-action-blocks-error='true']").TextContent.Should().Contain("Select a trigger");

        await cut.ChangeElementAsync("[data-task-new-profile-name='true']", "Auto Follow");
        await cut.ChangeElementAsync("[data-task-new-profile-trigger='true']", BuiltInTriggerIds.ChatCommand);
        await cut.ClickElementAsync("[data-create-attach-profile='true']");
        _ = cut.Find("[data-action-blocks-status='true']").TextContent.Should().Contain("Auto Follow");

        // Add steps via Action Picker, toggle, reorder, toggle inline condition, and remove.
        await cut.ClickElementAsync("[data-add-action-toggle='true']");
        await cut.ClickElementAsync("[data-picker-add-action='builtin:chat.send']");
        await cut.ClickElementAsync("[data-add-action-toggle='true']");
        await cut.InvokeAsync(() => cut.Find("[data-action-picker-search='true']").Input("Delay"));
        await cut.ClickElementAsync("[data-picker-add-action='builtin:flow.delay']");
        await cut.ClickElementAsync("[data-add-action-toggle='true']");
        await cut.InvokeAsync(() => cut.Find("[data-action-picker-search='true']").Input("Set Variable"));
        await cut.ClickElementAsync("[data-picker-add-action='builtin:flow.set_var']");
        await cut.ClickElementAsync("[data-add-action-toggle='true']");
        await cut.InvokeAsync(() => cut.Find("[data-action-picker-search='true']").Input("If Condition"));
        await cut.ClickElementAsync("[data-picker-add-action='builtin:flow.if']");
        IReadOnlyList<IElement> stepCards = cut.FindAll("[data-step-card]");
        _ = stepCards.Should().HaveCount(4);
        string firstStepId = stepCards[0].GetAttribute("data-step-card")!;
        string secondStepId = stepCards[1].GetAttribute("data-step-card")!;

        await cut.ChangeElementAsync($"[data-step-enabled='{firstStepId}']", false);
        await cut.ClickElementAsync($"[data-step-move-down='{firstStepId}']");
        await cut.ClickElementAsync($"[data-step-move-up='{firstStepId}']");
        await cut.ClickElementAsync($"[data-step-toggle-inline-condition='{secondStepId}']");
        await cut.ClickElementAsync($"[data-step-remove='{secondStepId}']");

        // Quota exceeded handling on Save Task.
        store.ThrowQuotaOnUpsert = true;
        await cut.ClickElementAsync("[data-save-task='true']");
        _ = cut.Find("[data-action-blocks-error='true']").TextContent.Should().Contain("quota");

        store.ThrowQuotaOnUpsert = false;
        await cut.ClickElementAsync("[data-save-task='true']");
        WorkspaceActionBlockTask savedTask = (await store.GetTasksAsync(wsId, ct)).Should().ContainSingle().Subject;

        // Edit task & cancel/confirm delete.
        await cut.ClickElementAsync($"[data-edit-task='{savedTask.Id}']");
        await cut.ClickElementAsync("[data-task-back='true']");
        await cut.ClickElementAsync($"[data-delete-task='{savedTask.Id}']");
        await cut.ClickElementAsync("[data-cancel-delete-task='true']");
        await cut.ClickElementAsync($"[data-delete-task='{savedTask.Id}']");
        await cut.ClickElementAsync($"[data-confirm-delete-task='{savedTask.Id}']");
        _ = (await store.GetTasksAsync(wsId, ct)).Should().BeEmpty();
    }

    #endregion

    #region Plugins

    /// <summary>
    /// Verifies that <see cref="Plugins"/> displays no-workspace, workspace-denied, empty-list, and disabled-ceiling notices,
    /// and falls back to <see cref="IExternalPluginRuntimeRegistry"/> when no repository manager is registered.
    /// </summary>
    [Fact]
    [Trait("Member", "Plugins")]
    public void Plugins_WhenNoWorkspaceDeniedOrFallbackRegistry_RendersExpectedNotices()
    {
        PanelUser root = CreatePanelUser("RootUser", isRoot: true);
        FakeTimeProvider timeProvider = new(new DateTimeOffset(2026, 12, 26, 8, 0, 0, TimeSpan.Zero));
        AccessibleWorkspace accessible = CreateAccessibleWorkspace(root.Id, "PluginWS");

        using (BunitContext noWsCtx = new())
        {
            _ = noWsCtx.Services.AddSingleton<AuthenticationStateProvider>(new StubAuthStateProvider(AuthClaims.BuildClaimsPrincipal(CreatePanelUser("Viewer"))));
            _ = noWsCtx.Services.AddSingleton<IWorkspaceSessionContext>(new MutableWorkspaceSessionContext(null));
            IRenderedComponent<Plugins> cut = noWsCtx.Render<Plugins>();
            _ = cut.Find("[data-plugins-no-workspace='true']").Should().NotBeNull();
        }

        using (BunitContext emptyCtx = new())
        {
            _ = emptyCtx.Services.AddSingleton<AuthenticationStateProvider>(new StubAuthStateProvider(AuthClaims.BuildClaimsPrincipal(CreatePanelUser("Viewer"))));
            _ = emptyCtx.Services.AddSingleton<IWorkspaceSessionContext>(new MutableWorkspaceSessionContext(accessible));
            _ = emptyCtx.Services.AddSingleton<IPermissionService>(new AllowAllPermissionService());
            IRenderedComponent<Plugins> cut = emptyCtx.Render<Plugins>();
            _ = cut.Find("[data-plugins-workspace-empty='true']").Should().NotBeNull();
        }

        using (BunitContext deniedCtx = new())
        {
            _ = deniedCtx.Services.AddSingleton<AuthenticationStateProvider>(new StubAuthStateProvider(AuthClaims.BuildClaimsPrincipal(CreatePanelUser("NoPerm"))));
            _ = deniedCtx.Services.AddSingleton<IWorkspaceSessionContext>(new MutableWorkspaceSessionContext(accessible));
            _ = deniedCtx.Services.AddSingleton<IPermissionService>(new AllowListPermissionService([]));
            IRenderedComponent<Plugins> cut = deniedCtx.Render<Plugins>();
            _ = cut.Find("[data-plugins-workspace-denied='true']").Should().NotBeNull();
        }

        using BunitContext fallbackCtx = CreateRootPluginsContext(root, timeProvider, repoManager: null, scanner: null, restartCoordinator: null, disableExternal: true);
        _ = fallbackCtx.Services.AddSingleton<IExternalPluginRuntimeRegistry>(new ExternalPluginRuntimeRegistry(
        [
            new LoadedExternalPluginRecord("ext.fallback", "Fallback Addon", "1.0.0", "ext.fallback", Sha256: "0123456789abcdef", IsUnsigned: true),
        ]));
        IRenderedComponent<Plugins> fallbackCut = fallbackCtx.Render<Plugins>();
        _ = fallbackCut.Find("[data-plugin-disabled-ceiling='true']").Should().NotBeNull();
        _ = fallbackCut.Find("[data-installed-plugin-row='ext.fallback']").Should().NotBeNull();
    }

    /// <summary>
    /// Verifies repository CRUD/validation, scan settings validation, catalog browsing and install,
    /// uninstall staging, restart cancel/confirm, manual upload validation errors, and trusted key error paths on <see cref="Plugins"/>.
    /// </summary>
    [Fact]
    [Trait("Member", "Plugins")]
    public async Task Plugins_WhenRepositoriesCatalogUploadsAndErrorsExercised_UpdatesState()
    {
        FakeTimeProvider timeProvider = new(new DateTimeOffset(2026, 12, 26, 9, 0, 0, TimeSpan.Zero));
        PanelUser root = CreatePanelUser("RootAdmin", isRoot: true);
        PluginRepositorySource customRepo = new("community", "Community", "https://plugins.example/index.json", IsEnabled: true, IsBuiltIn: false);
        PluginRepositoryIndex catalog = new(
            1,
            "community",
            "Community",
            timeProvider.GetUtcNow(),
            [
                new PluginRepositoryPackageEntry("ext.cool", "Cool Addon", Author: "Dev", Description: "Adds coolness", Versions: [new PluginRepositoryVersionEntry("2.0.0", "1.0.0", "https://plugins.example/cool.saplugin")]),
            ]);
        StubPluginRepositoryManager repoManager = new(
            installedPlugins:
            [
                new InstalledPluginInfo("ext.old", "Old Addon", "1.0.0", "1.0.0", IsBuiltIn: false, IsEnabled: true, IsUnsigned: false, IsLoaded: true),
            ],
            repositories: [customRepo],
            catalogIndexes: [catalog]);
        StubUpdateScanner scanner = new([], [], timeProvider);
        StubHostRestartCoordinator restartCoordinator = new();

        using BunitContext ctx = CreateRootPluginsContext(root, timeProvider, repoManager, scanner, restartCoordinator, disableExternal: false);
        IRenderedComponent<Plugins> cut = ctx.Render<Plugins>();

        // Scan settings validation & save.
        await cut.ChangeElementAsync("[data-plugin-scan-interval='true']", "0");
        await cut.ClickElementAsync("[data-plugin-save-scan-settings='true']");
        _ = cut.Find("[data-plugins-error='true']").TextContent.Should().Contain("at least 1 minute");

        await cut.ChangeElementAsync("[data-plugin-autoscan-enabled='true']", false);
        await cut.ChangeElementAsync("[data-plugin-scan-interval='true']", "120");
        await cut.ClickElementAsync("[data-plugin-save-scan-settings='true']");
        _ = cut.Find("[data-plugins-status='true']").TextContent.Should().Contain("saved");

        // Repository validation, add, ArgumentException handling, toggle, remove.
        await cut.ClickElementAsync("[data-plugin-repo-add='true']");
        _ = cut.Find("[data-plugins-error='true']").TextContent.Should().Contain("required");

        repoManager.ThrowArgumentOnAddRepo = true;
        await cut.ChangeElementAsync("[data-plugin-repo-id='true']", "bad-repo");
        await cut.ChangeElementAsync("[data-plugin-repo-name='true']", "Bad");
        await cut.ChangeElementAsync("[data-plugin-repo-url='true']", "http://invalid");
        await cut.ClickElementAsync("[data-plugin-repo-add='true']");
        _ = cut.Find("[data-plugins-error='true']").TextContent.Should().Contain("HTTPS required");

        repoManager.ThrowArgumentOnAddRepo = false;
        await cut.ChangeElementAsync("[data-plugin-repo-id='true']", "extra");
        await cut.ChangeElementAsync("[data-plugin-repo-name='true']", "Extra Repo");
        await cut.ChangeElementAsync("[data-plugin-repo-url='true']", "https://extra.example/index.json");
        await cut.ClickElementAsync("[data-plugin-repo-add='true']");
        await cut.ClickElementAsync("[data-plugin-repo-toggle='extra']");
        await cut.ClickElementAsync("[data-plugin-repo-remove='extra']");

        // Browse catalog, install package, check updates (0), stage uninstall, restart cancel & confirm.
        await cut.ClickElementAsync("[data-plugin-check-updates='true']");
        _ = cut.Find("[data-plugins-status='true']").TextContent.Should().Contain("No plugin updates");
        await cut.ClickElementAsync("[data-plugin-fetch-catalog='true']");
        await cut.ClickElementAsync("[data-plugin-catalog-install='community:ext.cool']");
        await cut.ClickElementAsync("[data-plugin-uninstall='ext.old']");
        _ = cut.Find("[data-plugin-restart-banner='true']").Should().NotBeNull();
        await cut.ClickElementAsync("[data-plugin-restart-btn='true']");
        await cut.ClickElementAsync("[data-plugin-restart-cancel='true']");
        await cut.ClickElementAsync("[data-plugin-restart-btn='true']");
        await cut.ClickElementAsync("[data-plugin-restart-confirm='true']");
        _ = restartCoordinator.RequestedReasons.Should().ContainSingle();

        // Manual upload validation error paths & detached signature file selection.
        await cut.ClickElementAsync("[data-plugin-upload-submit='true']");
        _ = cut.Find("[data-plugins-error='true']").TextContent.Should().Contain(".saplugin archive");

        IRenderedComponent<InputFile> archiveInput = cut.FindComponents<InputFile>()[0];
        IRenderedComponent<InputFile> sigInput = cut.FindComponents<InputFile>()[1];
        sigInput.UploadFiles(InputFileContent.CreateFromText("{not-json", "bad.sig", contentType: "application/json"));
        archiveInput.UploadFiles(InputFileContent.CreateFromBinary([0x50, 0x4B], "demo.saplugin", contentType: "application/zip"));
        await cut.ClickElementAsync("[data-plugin-upload-submit='true']");
        _ = cut.Find("[data-plugins-error='true']").TextContent.Should().Contain("Invalid detached signature");

        await cut.ChangeElementAsync("[data-plugin-upload-sig-json='true']", "null");
        await cut.ClickElementAsync("[data-plugin-upload-submit='true']");
        _ = cut.Find("[data-plugins-error='true']").TextContent.Should().Contain("null");

        await cut.ChangeElementAsync("[data-plugin-upload-sig-json='true']", string.Empty);
        await cut.ChangeElementAsync("[data-plugin-upload-pub-pem='true']", "-----BEGIN PUBLIC KEY-----\nBAD\n-----END PUBLIC KEY-----");
        await cut.ClickElementAsync("[data-plugin-upload-submit='true']");
        _ = cut.Find("[data-plugins-error='true']").TextContent.Should().Contain("Publisher ID is required");

        await cut.ChangeElementAsync("[data-plugin-upload-publisher-id='true']", "bad-pub");
        await cut.ClickElementAsync("[data-plugin-upload-submit='true']");
        _ = cut.Find("[data-plugins-error='true']").TextContent.Should().Contain("Invalid publisher public key");

        // Trusted key missing fields & invalid PEM.
        await cut.ClickElementAsync("[data-plugin-key-add='true']");
        _ = cut.Find("[data-plugins-error='true']").TextContent.Should().Contain("Publisher ID and SPKI");

        await cut.ChangeElementAsync("[data-plugin-key-publisher-id='true']", "bad-key");
        await cut.ChangeElementAsync("[data-plugin-key-pem='true']", "invalid-pem");
        await cut.ClickElementAsync("[data-plugin-key-add='true']");
        _ = cut.Find("[data-plugins-error='true']").TextContent.Should().Contain("Could not register trusted key");
    }

    #endregion

    #region DataStoreEditor

    /// <summary>
    /// Verifies that <see cref="DataStoreEditor"/> displays no-workspace and unauthorized notices appropriately.
    /// </summary>
    [Fact]
    [Trait("Member", "DataStoreEditor")]
    public void DataStoreEditor_WhenNoWorkspaceOrUnauthorized_ShowsExpectedBanners()
    {
        PanelUser user = CreatePanelUser("DsViewer");
        AccessibleWorkspace accessible = CreateAccessibleWorkspace(user.Id, "DsWS");

        using (BunitContext noWsCtx = new())
        {
            _ = noWsCtx.Services.AddSingleton<IWorkspaceSessionContext>(new MutableWorkspaceSessionContext(null));
            IRenderedComponent<DataStoreEditor> cut = noWsCtx.Render<DataStoreEditor>();
            _ = cut.Find("[data-ds-no-workspace='true']").Should().NotBeNull();
        }

        using BunitContext deniedCtx = new();
        _ = deniedCtx.Services.AddSingleton<AuthenticationStateProvider>(new StubAuthStateProvider(AuthClaims.BuildClaimsPrincipal(user)));
        _ = deniedCtx.Services.AddSingleton<IWorkspaceSessionContext>(new MutableWorkspaceSessionContext(accessible));
        _ = deniedCtx.Services.AddSingleton<IPermissionService>(new AllowListPermissionService([]));
        IRenderedComponent<DataStoreEditor> deniedCut = deniedCtx.Render<DataStoreEditor>();
        _ = deniedCut.Find("[data-ds-unauthorized='true']").Should().NotBeNull();
    }

    /// <summary>
    /// Verifies virtual text file validation, creation, switching, multi-line save, line-by-line editing/deletion,
    /// delete cancellation, and typed Key-Value validation/save/clear/filter/delete flows on <see cref="DataStoreEditor"/>.
    /// </summary>
    [Fact]
    [Trait("Member", "DataStoreEditor")]
    public async Task DataStoreEditor_WhenVirtualFilesAndTypedKvEntriesManaged_ValidatesAndPersists()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        PanelUser owner = CreatePanelUser("DsOwner");
        AccessibleWorkspace accessible = CreateAccessibleWorkspace(owner.Id, "DsStudio");
        Guid wsId = accessible.Workspace.Id;

        StubKeyValueStore kvStore = new();
        await kvStore.SetAsync(wsId, "files", "default", "first.txt", "One\nTwo", ct);
        MutableWorkspaceSessionContext wsSession = new(accessible);

        using BunitContext ctx = new();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        _ = ctx.Services.AddSingleton<AuthenticationStateProvider>(new StubAuthStateProvider(AuthClaims.BuildClaimsPrincipal(owner)));
        _ = ctx.Services.AddSingleton<IWorkspaceSessionContext>(wsSession);
        _ = ctx.Services.AddSingleton<IPermissionService>(new AllowAllPermissionService());
        _ = ctx.Services.AddSingleton<IWorkspaceKeyValueStore>(kvStore);
        _ = ctx.Services.AddSingleton<IWorkspaceKeyValueExplorer>(kvStore);
        _ = ctx.Services.AddSingleton<IInstanceSettingsService>(new StubInstanceSettingsService(new InstanceSettings()));

        IRenderedComponent<DataStoreEditor> cut = ctx.Render<DataStoreEditor>();

        // Create file validation errors (empty, traversal, wrong extension, duplicate) & valid auto-.txt suffix.
        await cut.ClickElementAsync("[data-ds-create-file='true']");
        _ = cut.Find("[data-ds-error='true']").TextContent.Should().Contain("required");

        await cut.ChangeElementAsync("[data-ds-new-file-name='true']", "../secret.txt");
        await cut.ClickElementAsync("[data-ds-create-file='true']");
        _ = cut.Find("[data-ds-error='true']").TextContent.Should().Contain("path-traversal");

        await cut.ChangeElementAsync("[data-ds-new-file-name='true']", "bad.exe");
        await cut.ClickElementAsync("[data-ds-create-file='true']");
        _ = cut.Find("[data-ds-error='true']").TextContent.Should().Contain(".txt");

        await cut.ChangeElementAsync("[data-ds-new-file-name='true']", "first.txt");
        await cut.ClickElementAsync("[data-ds-create-file='true']");
        _ = cut.Find("[data-ds-error='true']").TextContent.Should().Contain("already exists");

        await cut.ChangeElementAsync("[data-ds-new-file-name='true']", "notes");
        await cut.ClickElementAsync("[data-ds-create-file='true']");
        _ = (await kvStore.GetStringAsync(wsId, "files", "default", "notes.txt", null, ct)).Should().BeEmpty();

        // Select first.txt, save multi-line edit, switch to line-by-line, empty line error, edit line, delete line, cancel file delete.
        await cut.ChangeElementAsync("[data-ds-file-picker='true']", "first.txt");
        await cut.ChangeElementAsync("[data-ds-file-textarea='true']", "Alpha\nBeta");
        await cut.ClickElementAsync("[data-ds-save-file-text='true']");
        await cut.ClickElementAsync("[data-ds-mode-lines='true']");
        await cut.ChangeElementAsync("[data-ds-add-line-input='true']", "   ");
        await cut.ClickElementAsync("[data-ds-add-line-btn='true']");
        _ = cut.Find("[data-ds-error='true']").TextContent.Should().Contain("new line");

        await cut.ChangeElementAsync("[data-ds-line-input='0']", "AlphaUpdated");
        await cut.ClickElementAsync("[data-ds-line-delete='1']");
        await cut.ClickElementAsync("[data-ds-mode-multiline='true']");
        await cut.ClickElementAsync("[data-ds-request-delete-file='true']");
        await cut.ClickElementAsync("[data-cancel-delete-file='true']");

        // Key-Value Explorer: missing fields, all typed validations (Bool/Long/Float/Double/String), edit/clear, table filter, copy, delete cancel/confirm.
        await cut.ClickElementAsync("[data-ds-tab='explorer']");
        await cut.ChangeElementAsync("[data-ds-kv-variable='true']", string.Empty);
        await cut.ClickElementAsync("[data-ds-kv-save='true']");
        _ = cut.Find("[data-ds-error='true']").TextContent.Should().Contain("required");

        await cut.ChangeElementAsync("[data-ds-kv-table='true']", "stats");
        await cut.ChangeElementAsync("[data-ds-kv-section='true']", "main");
        await cut.ChangeElementAsync("[data-ds-kv-variable='true']", "flag");
        await cut.ChangeElementAsync("[data-ds-kv-type='true']", "Bool");
        await cut.ChangeElementAsync("[data-ds-kv-value='true']", "1");
        await cut.ClickElementAsync("[data-ds-kv-save='true']");
        _ = (await kvStore.GetBoolAsync(wsId, "stats", "main", "flag", false, ct)).Should().BeTrue();

        await cut.ChangeElementAsync("[data-ds-kv-table='true']", "stats");
        await cut.ChangeElementAsync("[data-ds-kv-section='true']", "main");
        await cut.ChangeElementAsync("[data-ds-kv-variable='true']", "big");
        await cut.ChangeElementAsync("[data-ds-kv-type='true']", "Long");
        await cut.ChangeElementAsync("[data-ds-kv-value='true']", "nope");
        await cut.ClickElementAsync("[data-ds-kv-save='true']");
        _ = cut.Find("[data-ds-error='true']").TextContent.Should().Contain("64-bit");
        await cut.ChangeElementAsync("[data-ds-kv-value='true']", "123456789012");
        await cut.ClickElementAsync("[data-ds-kv-save='true']");

        await cut.ChangeElementAsync("[data-ds-kv-table='true']", "stats");
        await cut.ChangeElementAsync("[data-ds-kv-section='true']", "main");
        await cut.ChangeElementAsync("[data-ds-kv-variable='true']", "flt");
        await cut.ChangeElementAsync("[data-ds-kv-type='true']", "Float");
        await cut.ChangeElementAsync("[data-ds-kv-value='true']", "NaN");
        await cut.ClickElementAsync("[data-ds-kv-save='true']");
        _ = cut.Find("[data-ds-error='true']").TextContent.Should().Contain("floating-point");
        await cut.ChangeElementAsync("[data-ds-kv-value='true']", "3.5");
        await cut.ClickElementAsync("[data-ds-kv-save='true']");

        await cut.ChangeElementAsync("[data-ds-kv-table='true']", "stats");
        await cut.ChangeElementAsync("[data-ds-kv-section='true']", "main");
        await cut.ChangeElementAsync("[data-ds-kv-variable='true']", "dbl");
        await cut.ChangeElementAsync("[data-ds-kv-type='true']", "Double");
        await cut.ChangeElementAsync("[data-ds-kv-value='true']", "Infinity");
        await cut.ClickElementAsync("[data-ds-kv-save='true']");
        _ = cut.Find("[data-ds-error='true']").TextContent.Should().Contain("double-precision");
        await cut.ChangeElementAsync("[data-ds-kv-value='true']", "2.71828");
        await cut.ClickElementAsync("[data-ds-kv-save='true']");

        await cut.ChangeElementAsync("[data-ds-kv-table-filter='true']", "stats");
        await cut.ClickElementAsync("[data-ds-kv-copy='stats:main:flag']");
        await cut.ClickElementAsync("[data-ds-kv-edit='stats:main:flag']");
        await cut.ClickElementAsync("[data-ds-kv-cancel-edit='true']");
        await cut.ClickElementAsync("[data-ds-kv-delete='stats:main:flag']");
        await cut.ClickElementAsync("[data-cancel-delete-kv='true']");
        await cut.ClickElementAsync("[data-ds-kv-delete='stats:main:flag']");
        await cut.ClickElementAsync("[data-confirm-delete-kv='true']");
        _ = (await kvStore.GetStringAsync(wsId, "stats", "main", "flag", null, ct)).Should().BeNull();

        wsSession.RaiseChanged();
        cut.WaitForAssertion(() => _ = cut.Find("[data-ds-explorer-section='true']").Should().NotBeNull(), BunitInteractionExtensions.DefaultWaitTimeout);
    }

    #endregion

    #region Overlays

    /// <summary>
    /// Verifies that <see cref="OverlaysPage"/> renders no-workspace, unauthorized, and missing-service notices appropriately.
    /// </summary>
    [Fact]
    [Trait("Member", "Overlays")]
    public void Overlays_WhenNoWorkspaceUnauthorizedOrMissingService_RendersExpectedBanners()
    {
        PanelUser user = CreatePanelUser("OvViewer");
        AccessibleWorkspace accessible = CreateAccessibleWorkspace(user.Id, "OvWS");

        using (BunitContext noWsCtx = new())
        {
            _ = noWsCtx.Services.AddSingleton<IWorkspaceSessionContext>(new MutableWorkspaceSessionContext(null));
            IRenderedComponent<OverlaysPage> cut = noWsCtx.Render<OverlaysPage>();
            _ = cut.Find("[data-overlays-no-workspace='true']").Should().NotBeNull();
        }

        using (BunitContext deniedCtx = new())
        {
            _ = deniedCtx.Services.AddSingleton<AuthenticationStateProvider>(new StubAuthStateProvider(AuthClaims.BuildClaimsPrincipal(user)));
            _ = deniedCtx.Services.AddSingleton<IWorkspaceSessionContext>(new MutableWorkspaceSessionContext(accessible));
            _ = deniedCtx.Services.AddSingleton<IPermissionService>(new AllowListPermissionService([]));
            IRenderedComponent<OverlaysPage> cut = deniedCtx.Render<OverlaysPage>();
            _ = cut.Find("[data-overlays-unauthorized='true']").Should().NotBeNull();
        }

        using BunitContext noSvcCtx = new();
        _ = noSvcCtx.Services.AddSingleton<AuthenticationStateProvider>(new StubAuthStateProvider(AuthClaims.BuildClaimsPrincipal(user)));
        _ = noSvcCtx.Services.AddSingleton<IWorkspaceSessionContext>(new MutableWorkspaceSessionContext(accessible));
        _ = noSvcCtx.Services.AddSingleton<IPermissionService>(new AllowAllPermissionService());
        IRenderedComponent<OverlaysPage> noSvcCut = noSvcCtx.Render<OverlaysPage>();
        _ = noSvcCut.Find("[data-overlays-service-unavailable='true']").Should().NotBeNull();
    }

    /// <summary>
    /// Verifies create/import/duplicate/export/delete modals, preset changes, panic controls, token rotation,
    /// <see cref="LiveQueueDrawer"/> tabs and actions, and live event updates on <see cref="OverlaysPage"/>.
    /// </summary>
    [Fact]
    [Trait("Member", "Overlays")]
    public async Task Overlays_WhenModalsPanicTokensAndQueueDrawerUsed_UpdatesState()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        PanelUser owner = CreatePanelUser("OvOwner");
        AccessibleWorkspace accessible = CreateAccessibleWorkspace(owner.Id, "OvMain");
        Guid wsId = accessible.Workspace.Id;

        StubOverlayService overlayService = new();
        OverlaySaveResult created = await overlayService.CreateAsync(new OverlayCreateRequest(wsId, "Primary Overlay", "primary", 1920, 1080), ct);
        WorkspaceOverlay overlay = created.Overlay!;
        StubCupService cupService = new();
        CupStateSnapshot cup = new(Guid.CreateVersion7(), wsId, "tip-jar", overlay.Id, null, 100, 10, CupOverflowBehavior.SpillOver, "jar", null, null, [], DateTimeOffset.UtcNow);
        cupService.Cups.Add(cup);
        StubTokenService tokenService = new() { RequireExpiry = true, MaxLifetimeDays = 14 };
        StubQueueService queueService = new(wsId);
        Guid q1 = Guid.CreateVersion7();
        Guid q2 = Guid.CreateVersion7();
        Guid doneId = Guid.CreateVersion7();
        queueService.Items.AddRange(
        [
            CreateQueueItem(wsId, "main", "u1", "First", AnnouncementItemStatus.Queued, q1),
            CreateQueueItem(wsId, "vip", "u2", "Second", AnnouncementItemStatus.Queued, q2),
            CreateQueueItem(wsId, "main", "u3", "Third", AnnouncementItemStatus.Completed, doneId),
        ]);
        using OverlayPresenceTracker presenceTracker = new();
        using InMemoryEventBus eventBus = new(NullLogger<InMemoryEventBus>.Instance);
        MutableWorkspaceSessionContext wsSession = new(accessible);

        using BunitContext ctx = new();
        BunitJSModuleInterop studioJs = ctx.JSInterop.SetupModule("./js/overlay-studio.js");
        _ = studioJs.Setup<bool>("copyText", _ => true).SetResult(true);
        _ = studioJs.SetupVoid("downloadJson", _ => true).SetVoidResult();
        _ = ctx.JSInterop.Setup<string?>("streamActionsShell.activateFocusTrap", _ => true).SetResult("ft-ov");
        _ = ctx.JSInterop.SetupVoid("streamActionsShell.deactivateFocusTrap", _ => true).SetVoidResult();

        _ = ctx.AddAuthorization().SetAuthorized("OvOwner").SetPolicies(AuthClaims.PanelAuthenticatedPolicy);
        _ = ctx.Services.AddSingleton<AuthenticationStateProvider>(new StubAuthStateProvider(AuthClaims.BuildClaimsPrincipal(owner)));
        _ = ctx.Services.AddSingleton<IPermissionService>(new AllowAllPermissionService());
        _ = ctx.Services.AddSingleton<IWorkspaceSessionContext>(wsSession);
        _ = ctx.Services.AddSingleton<IInstanceSettingsService>(new StubInstanceSettingsService(new InstanceSettings()));
        _ = ctx.Services.AddSingleton<IWorkspaceOverlayService>(overlayService);
        _ = ctx.Services.AddSingleton<IOverlayPresenceTracker>(presenceTracker);
        _ = ctx.Services.AddSingleton<IOverlayCupService>(cupService);
        _ = ctx.Services.AddSingleton<IVerifierTokenService>(tokenService);
        _ = ctx.Services.AddSingleton<IAnnouncementQueueService>(queueService);
        _ = ctx.Services.AddSingleton<IEventBus>(eventBus);

        IRenderedComponent<OverlaysPage> cut = ctx.Render<OverlaysPage>();

        // Filter matching & non-matching.
        await cut.InvokeAsync(() => cut.Find("[data-overlays-filter='true']").Input("nope-missing"));
        _ = cut.Find("[data-overlays-empty='true']").Should().NotBeNull();
        await cut.InvokeAsync(() => cut.Find("[data-overlays-filter='true']").Input("primary"));
        _ = cut.Find($"[data-overlay-card='{overlay.Id}']").Should().NotBeNull();

        // Create modal: empty name validation, cycle presets, cancel, reopen, create.
        await cut.ClickElementAsync("[data-overlays-open-create='true']");
        await cut.ClickElementAsync("[data-create-overlay-submit='true']");
        _ = cut.Find("[data-overlays-error='true']").TextContent.Should().Contain("required");
        foreach (string preset in new[] { "2560x1440", "3840x2160", "1080x1920", "400x120", "1x1", "1920x1080" })
        {
            await cut.ChangeElementAsync("[data-create-overlay-preset='true']", preset);
        }

        await cut.ClickElementAsync("[data-overlay-create-modal='true'] button[aria-label='Close create overlay modal']");
        _ = cut.FindAll("[data-overlay-create-modal='true']").Should().BeEmpty();

        // Import modal: open, cancel, reopen, fail, succeed.
        await cut.ClickElementAsync("[data-overlays-open-import='true']");
        await cut.ClickElementAsync("[data-overlay-import-modal='true'] button[aria-label='Close import modal']");
        await cut.ClickElementAsync("[data-overlays-open-import='true']");
        overlayService.FailNextImport = true;
        await cut.ClickElementAsync("[data-import-overlay-submit='true']");
        _ = cut.Find("[data-overlays-error='true']").TextContent.Should().Contain("Invalid import");
        overlayService.FailNextImport = false;
        await cut.ChangeElementAsync("[data-import-overlay-slug='true']", "imported-scene");
        await cut.ChangeElementAsync("[data-import-overlay-json='true']", "{}");
        await cut.ClickElementAsync("[data-import-overlay-submit='true']");

        // Duplicate, Export, Rotate Token, Dismiss URL, Panic controls.
        await cut.ClickElementAsync($"[data-overlay-duplicate='{overlay.Id}']");
        await cut.ClickElementAsync($"[data-overlay-export='{overlay.Id}']");
        await cut.ClickElementAsync($"[data-overlay-copy-url='{overlay.Id}']");
        await cut.ClickElementAsync($"[data-overlay-rotate-token='{overlay.Id}']");
        await cut.ClickElementAsync("[data-overlay-url-banner='true'] button");
        await cut.ClickElementAsync("[data-overlays-toggle-pause='true']");
        await cut.ClickElementAsync("[data-overlays-toggle-pause='true']");
        await cut.ClickElementAsync("[data-overlays-skip='true']");
        await cut.ClickElementAsync("[data-overlays-toggle-tts='true']");
        await cut.ClickElementAsync("[data-overlays-toggle-tts='true']");

        // Delete modal cancel & confirm.
        await cut.ClickElementAsync($"[data-overlay-delete='{overlay.Id}']");
        await cut.ClickElementAsync("[data-overlay-delete-modal='true'] button[aria-label='Close delete confirmation']");
        await cut.ClickElementAsync($"[data-overlay-delete='{overlay.Id}']");
        await cut.ClickElementAsync("[data-confirm-delete-overlay='true']");

        // LiveQueueDrawer open, channel filter, tabs, actions, close.
        await cut.ClickElementAsync("[data-overlays-open-queue='true']");
        await cut.ChangeElementAsync("[data-queue-channel-filter='true']", "main");
        await cut.ChangeElementAsync("[data-queue-channel-filter='true']", string.Empty);
        await cut.ClickElementAsync("[data-queue-tab='queued']");
        await cut.ClickElementAsync($"[data-queue-move-down='{q1}']");
        await cut.ClickElementAsync($"[data-queue-move-up='{q2}']");
        await cut.ClickElementAsync($"[data-queue-play-next='{q1}']");
        await cut.ClickElementAsync($"[data-queue-remove='{q2}']");
        await cut.ClickElementAsync("[data-queue-tab='pending-review']");
        await cut.ClickElementAsync("[data-queue-tab='held-moderation']");
        await cut.ClickElementAsync("[data-queue-tab='completed']");
        await cut.ClickElementAsync($"[data-queue-replay='{doneId}']");
        await cut.ClickElementAsync("[data-queue-resume-flush='true']");
        await cut.ClickElementAsync("[data-queue-clear-all='true']");
        await cut.ClickElementAsync("[data-queue-drawer-done='true']");

        // EventBus handlers & WorkspaceChanged.
        await eventBus.PublishAsync(new AnnouncementQueueUpdatedEvent(wsId, DateTimeOffset.UtcNow), ct);
        await eventBus.PublishAsync(new OverlayCupUpdatedEvent(wsId, cup.CupId, cup.CupSlug, overlay.Id, null, cup, [], false, false, DateTimeOffset.UtcNow), ct);
        wsSession.RaiseChanged();
        cut.WaitForAssertion(() => _ = cut.Find("[data-overlays-panic-strip='true']").Should().NotBeNull(), BunitInteractionExtensions.DefaultWaitTimeout);
    }

    #endregion

    #region MediaLibrary

    /// <summary>
    /// Verifies that <see cref="MediaLibrary"/> renders no-workspace, unauthorized, and missing-service notices appropriately.
    /// </summary>
    [Fact]
    [Trait("Member", "MediaLibrary")]
    public void MediaLibrary_WhenNoWorkspaceUnauthorizedOrMissingService_RendersExpectedBanners()
    {
        PanelUser user = CreatePanelUser("MediaViewer");
        AccessibleWorkspace accessible = CreateAccessibleWorkspace(user.Id, "MediaWS");

        using (BunitContext noWsCtx = new())
        {
            _ = noWsCtx.Services.AddSingleton<IWorkspaceSessionContext>(new MutableWorkspaceSessionContext(null));
            IRenderedComponent<MediaLibrary> cut = noWsCtx.Render<MediaLibrary>();
            _ = cut.Find("[data-media-no-workspace='true']").Should().NotBeNull();
        }

        using (BunitContext deniedCtx = new())
        {
            _ = deniedCtx.Services.AddSingleton<AuthenticationStateProvider>(new StubAuthStateProvider(AuthClaims.BuildClaimsPrincipal(user)));
            _ = deniedCtx.Services.AddSingleton<IWorkspaceSessionContext>(new MutableWorkspaceSessionContext(accessible));
            _ = deniedCtx.Services.AddSingleton<IPermissionService>(new AllowListPermissionService([]));
            IRenderedComponent<MediaLibrary> cut = deniedCtx.Render<MediaLibrary>();
            _ = cut.Find("[data-media-unauthorized='true']").Should().NotBeNull();
        }

        using BunitContext noSvcCtx = new();
        _ = noSvcCtx.Services.AddSingleton<AuthenticationStateProvider>(new StubAuthStateProvider(AuthClaims.BuildClaimsPrincipal(user)));
        _ = noSvcCtx.Services.AddSingleton<IWorkspaceSessionContext>(new MutableWorkspaceSessionContext(accessible));
        _ = noSvcCtx.Services.AddSingleton<IPermissionService>(new AllowAllPermissionService());
        IRenderedComponent<MediaLibrary> noSvcCut = noSvcCtx.Render<MediaLibrary>();
        _ = noSvcCut.Find("[data-media-service-unavailable='true']").Should().NotBeNull();
    }

    /// <summary>
    /// Verifies MIME kind badges, byte formatting, search filtering, upload modal open/close/error/success,
    /// non-referenced delete, referenced cancel-force-delete, and workspace changes on <see cref="MediaLibrary"/>.
    /// </summary>
    [Fact]
    [Trait("Member", "MediaLibrary")]
    public async Task MediaLibrary_WhenFilteringUploadingAndDeletingAssets_CoversAllFlows()
    {
        PanelUser owner = CreatePanelUser("MediaOwner");
        AccessibleWorkspace accessible = CreateAccessibleWorkspace(owner.Id, "MediaLibWS");
        Guid wsId = accessible.Workspace.Id;

        StubMediaAssetService mediaService = new() { MaxFileSizeBytes = 1024 };
        Guid audioId = Guid.CreateVersion7();
        Guid videoId = Guid.CreateVersion7();
        Guid fontId = Guid.CreateVersion7();
        Guid otherId = Guid.CreateVersion7();
        mediaService.Assets.Add(CreateMediaAsset(audioId, wsId, "sfx/pop.mp3", "Pop", "audio/mpeg", 512));
        mediaService.Assets.Add(CreateMediaAsset(videoId, wsId, "vid/clip.webm", "Clip", "video/webm", 2048));
        mediaService.Assets.Add(CreateMediaAsset(fontId, wsId, "fonts/ui.woff2", "Font", "font/woff2", 2 * 1024 * 1024));
        mediaService.Assets.Add(CreateMediaAsset(otherId, wsId, "misc/blob.bin", "Blob", "application/octet-stream", 2L * 1024 * 1024 * 1024));
        mediaService.ReferencedAssets[audioId] = [new OverlayMediaReference(Guid.CreateVersion7(), "Alert Scene")];
        MutableWorkspaceSessionContext wsSession = new(accessible);

        using BunitContext ctx = new();
        _ = ctx.Services.AddSingleton<AuthenticationStateProvider>(new StubAuthStateProvider(AuthClaims.BuildClaimsPrincipal(owner)));
        _ = ctx.Services.AddSingleton<IWorkspaceSessionContext>(wsSession);
        _ = ctx.Services.AddSingleton<IPermissionService>(new AllowAllPermissionService());
        _ = ctx.Services.AddSingleton<IWorkspaceMediaAssetService>(mediaService);
        _ = ctx.Services.AddSingleton<IInstanceSettingsService>(new StubInstanceSettingsService(new InstanceSettings()));

        IRenderedComponent<MediaLibrary> cut = ctx.Render<MediaLibrary>();
        _ = cut.Markup.Should().Contain("Audio").And.Contain("Video").And.Contain("Font").And.Contain("Media");
        _ = cut.Markup.Should().Contain("GiB").And.Contain("MiB").And.Contain("KiB").And.Contain("512 B");

        // Search matching & non-matching.
        await cut.InvokeAsync(() => cut.Find("[data-media-search='true']").Input("no-such-file"));
        _ = cut.Find("[data-media-empty='true']").Should().NotBeNull();
        await cut.InvokeAsync(() => cut.Find("[data-media-search='true']").Input("pop"));
        _ = cut.Find("[data-media-asset-card='sfx/pop.mp3']").Should().NotBeNull();
        await cut.InvokeAsync(() => cut.Find("[data-media-search='true']").Input(string.Empty));

        // Upload modal close, reopen, oversized error, service failure, success.
        await cut.ClickElementAsync("[data-media-open-upload='true']");
        await cut.ClickElementAsync("[data-media-upload-modal='true'] button[aria-label='Close upload dialog']");
        await cut.ClickElementAsync("[data-media-open-upload='true']");

        IRenderedComponent<InputFile> fileInput = cut.FindComponent<InputFile>();
        fileInput.UploadFiles(InputFileContent.CreateFromBinary(new byte[2048], "huge.png", contentType: "image/png"));
        await cut.ClickElementAsync("[data-media-upload-submit='true']");
        _ = cut.Find("[data-media-upload-error='true']").TextContent.Should().Contain("per-file limit");

        mediaService.NextUploadFailure = "Unsupported format";
        fileInput.UploadFiles(InputFileContent.CreateFromBinary([1, 2, 3, 4], "bad.png", contentType: "image/png"));
        await cut.ClickElementAsync("[data-media-upload-submit='true']");
        _ = cut.Find("[data-media-upload-error='true']").TextContent.Should().Contain("Unsupported format");

        mediaService.NextUploadFailure = null;
        await cut.ChangeElementAsync("[data-media-upload-path='true']", "alerts/good.png");
        await cut.ChangeElementAsync("[data-media-upload-name='true']", "Good Graphic");
        await cut.ClickElementAsync("[data-media-upload-submit='true']");
        _ = cut.Find("[data-media-status='true']").TextContent.Should().Contain("alerts/good.png");

        // Cancel force delete on referenced asset; delete unreferenced asset; delete failure error.
        await cut.ClickElementAsync($"[data-media-delete-asset='{audioId}']");
        await cut.ClickElementAsync("[data-media-cancel-force-delete='true']");
        _ = cut.FindAll("[data-media-delete-warning-modal='true']").Should().BeEmpty();

        await cut.ClickElementAsync($"[data-media-delete-asset='{videoId}']");
        _ = cut.Find("[data-media-status='true']").TextContent.Should().Contain("Deleted");

        mediaService.NextDeleteFailure = "Delete rejected";
        await cut.ClickElementAsync($"[data-media-delete-asset='{fontId}']");
        _ = cut.Find("[data-media-error='true']").TextContent.Should().Contain("Delete rejected");

        wsSession.RaiseChanged();
        cut.WaitForAssertion(() => _ = cut.Find("[data-media-gallery-section='true']").Should().NotBeNull(), BunitInteractionExtensions.DefaultWaitTimeout);
    }

    #endregion

    #region Songs

    /// <summary>
    /// Verifies that <see cref="Songs"/> renders the no-workspace notice when no workspace is selected.
    /// </summary>
    [Fact]
    [Trait("Member", "Songs")]
    public void Songs_WhenNoWorkspace_ShowsNoWorkspaceNotice()
    {
        using InMemoryEventBus eventBus = new(NullLogger<InMemoryEventBus>.Instance);
        using BunitContext ctx = new();
        _ = ctx.AddAuthorization().SetAuthorized("mod").SetPolicies(AuthClaims.PanelAuthenticatedPolicy);
        _ = ctx.Services.AddSingleton<IEventBus>(eventBus);
        _ = ctx.Services.AddSingleton<ISongRequestService>(new StubSongRequestService());
        _ = ctx.Services.AddSingleton<IPermissionService>(new AllowAllPermissionService());
        _ = ctx.Services.AddSingleton<IWorkspaceSessionContext>(new MutableWorkspaceSessionContext(null));

        IRenderedComponent<Songs> cut = ctx.Render<Songs>();
        _ = cut.Find("[data-songs-no-workspace='true']").Should().NotBeNull();
    }

    /// <summary>
    /// Verifies add-song success/failure/exception, playback advance/skip, blocking current video/channel,
    /// backup playlist CRUD/error, blocklist unblock, settings save, and live updates on <see cref="Songs"/>.
    /// </summary>
    [Fact]
    [Trait("Member", "Songs")]
    public async Task Songs_WhenAddingPlayingBlockingBackupAndSettingsManaged_CoversAllFlows()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        PanelUser owner = CreatePanelUser("DjOwner");
        AccessibleWorkspace accessible = CreateAccessibleWorkspace(owner.Id, "SongsWS");
        Guid wsId = accessible.Workspace.Id;

        using InMemoryEventBus eventBus = new(NullLogger<InMemoryEventBus>.Instance);
        StubSongRequestService songService = new();
        songService.Queue.Add(new WorkspaceSongQueueItem
        {
            Id = Guid.CreateVersion7(),
            WorkspaceId = wsId,
            VideoId = "vidLong1234",
            Title = "Hour Mix",
            ChannelId = "ch-1",
            ChannelTitle = "MixChannel",
            DurationSeconds = 3725,
            RequesterDisplayName = "Alice",
            RequesterPlatformId = "twitch",
            Position = 1,
            Status = SongQueueItemStatus.Queued,
        });
        MutableWorkspaceSessionContext wsSession = new(accessible);

        using BunitContext ctx = new();
        _ = ctx.AddAuthorization().SetAuthorized("DjOwner").SetPolicies(AuthClaims.PanelAuthenticatedPolicy);
        _ = ctx.Services.AddSingleton<AuthenticationStateProvider>(new StubAuthStateProvider(AuthClaims.BuildClaimsPrincipal(owner)));
        _ = ctx.Services.AddSingleton<IEventBus>(eventBus);
        _ = ctx.Services.AddSingleton<ISongRequestService>(songService);
        _ = ctx.Services.AddSingleton<IPermissionService>(new AllowAllPermissionService());
        _ = ctx.Services.AddSingleton<IWorkspaceSessionContext>(wsSession);
        _ = ctx.Services.AddSingleton<IInstanceSettingsService>(new StubInstanceSettingsService(new InstanceSettings()));

        IRenderedComponent<Songs> cut = ctx.Render<Songs>();
        _ = cut.Markup.Should().Contain("1:02:05");

        // Add song failure, exception, and success.
        songService.NextRequestFailure = "Duration exceeded";
        await cut.ChangeElementAsync("[data-song-request-input='true']", "bad-vid");
        await cut.ClickElementAsync("[data-song-request-submit='true']");
        _ = cut.Find("[data-songs-error='true']").TextContent.Should().Contain("Duration exceeded");

        songService.ThrowOnRequest = true;
        await cut.ClickElementAsync("[data-song-request-submit='true']");
        _ = cut.Find("[data-songs-error='true']").TextContent.Should().Contain("Service unavailable");

        songService.ThrowOnRequest = false;
        songService.NextRequestFailure = null;
        await cut.ChangeElementAsync("[data-song-request-input='true']", "ok-vid");
        await cut.ClickElementAsync("[data-song-request-submit='true']");
        _ = cut.Find("[data-songs-status='true']").TextContent.Should().Contain("Added");

        // Advance to now playing, block current channel, then advance & block current video.
        await cut.ClickElementAsync("[data-songs-advance='true']");
        await cut.ClickElementAsync("[data-songs-block-current-channel='true']");
        await cut.ClickElementAsync("[data-songs-advance='true']");
        await cut.ClickElementAsync("[data-songs-block-current-video='true']");

        // Backup playlist error, add, remove.
        songService.ThrowOnAddBackup = true;
        await cut.ChangeElementAsync("[data-song-backup-input='true']", "bad-backup");
        await cut.ClickElementAsync("[data-song-backup-add='true']");
        _ = cut.Find("[data-songs-error='true']").TextContent.Should().Contain("Invalid backup");

        songService.ThrowOnAddBackup = false;
        await cut.ChangeElementAsync("[data-song-backup-input='true']", "good-backup");
        await cut.ClickElementAsync("[data-song-backup-add='true']");
        Guid backupId = songService.BackupItems.Should().ContainSingle().Subject.Id;
        await cut.ClickElementAsync($"[data-backup-song-remove='{backupId}']");

        // Unblock entry from blocklist.
        Guid blockId = songService.Blocklist.First().Id;
        await cut.ClickElementAsync($"[data-blocklist-remove='{blockId}']");

        // Settings save.
        await cut.ChangeElementAsync("[data-songs-setting-max-duration='true']", "420");
        await cut.ClickElementAsync("[data-songs-settings-save='true']");
        _ = cut.Find("[data-songs-status='true']").TextContent.Should().Contain("saved");

        // EventBus SettingsUpdated + WorkspaceChanged.
        await eventBus.PublishAsync(new SongQueueUpdatedEvent(wsId, "SettingsUpdated", null, 0, DateTimeOffset.UtcNow), ct);
        wsSession.RaiseChanged();
        cut.WaitForAssertion(() => _ = cut.Find("[data-songs-idle='true']").Should().NotBeNull(), BunitInteractionExtensions.DefaultWaitTimeout);
    }

    #endregion

    #region TestStubs

    /// <summary>
    /// Creates a panel user instance for testing.
    /// </summary>
    /// <param name="displayName">The display name.</param>
    /// <param name="isRoot">Whether the user has Root privileges.</param>
    /// <returns>The created <see cref="PanelUser"/>.</returns>
    private static PanelUser CreatePanelUser(string displayName, bool isRoot = false) => new()
    {
        Id = Guid.CreateVersion7(),
        DisplayName = displayName,
        IsRoot = isRoot,
        IsGlobalAdmin = isRoot,
    };

    /// <summary>
    /// Creates an accessible workspace wrapper for testing.
    /// </summary>
    /// <param name="ownerUserId">The owning user identifier.</param>
    /// <param name="name">The workspace name.</param>
    /// <returns>The created <see cref="AccessibleWorkspace"/>.</returns>
    private static AccessibleWorkspace CreateAccessibleWorkspace(Guid ownerUserId, string name) =>
        new(
            new Workspace
            {
                Id = Guid.CreateVersion7(),
                OwnerUserId = ownerUserId,
                Name = name,
                Slug = name.ToUpperInvariant(),
                PrimaryPlatformId = "twitch",
                TimeZoneId = "UTC",
            },
            IsOwner: true,
            Platforms: [],
            WorkspaceSessionAuthStatus.Ready);

    /// <summary>
    /// Creates a media asset record for testing.
    /// </summary>
    /// <param name="id">The asset identifier.</param>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="vfsPath">The VFS path.</param>
    /// <param name="displayName">The display name.</param>
    /// <param name="mimeType">The MIME type.</param>
    /// <param name="sizeBytes">The size in bytes.</param>
    /// <returns>The created <see cref="WorkspaceMediaAsset"/>.</returns>
    private static WorkspaceMediaAsset CreateMediaAsset(
        Guid id,
        Guid workspaceId,
        string vfsPath,
        string displayName,
        string mimeType,
        long sizeBytes) => new()
        {
            Id = id,
            WorkspaceId = workspaceId,
            VfsPath = vfsPath,
            DisplayName = displayName,
            MimeType = mimeType,
            SizeBytes = sizeBytes,
            Sha256 = new string('a', 64),
            CreatedAtUtc = DateTimeOffset.UtcNow,
        };

    /// <summary>
    /// Creates an announcement queue item for testing.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="channelName">The channel name.</param>
    /// <param name="userId">The viewer user identifier.</param>
    /// <param name="displayName">The viewer display name.</param>
    /// <param name="status">The item status.</param>
    /// <param name="itemId">Optional explicit item identifier.</param>
    /// <returns>The created <see cref="AnnouncementQueueItem"/>.</returns>
    private static AnnouncementQueueItem CreateQueueItem(
        Guid workspaceId,
        string channelName,
        string userId,
        string displayName,
        AnnouncementItemStatus status,
        Guid? itemId = null) =>
        new(
            itemId ?? Guid.CreateVersion7(),
            workspaceId,
            "twitch",
            "c1",
            channelName,
            "follow",
            status,
            AnnouncementChatSyncMode.Coupled,
            null,
            userId,
            displayName,
            "Hello!",
            "Alert",
            null,
            5,
            1,
            null,
            "Welcome!",
            false,
            null,
            null,
            false,
            DateTimeOffset.UtcNow);

    /// <summary>
    /// Creates an elevated Root <see cref="BunitContext"/> for testing <see cref="Plugins"/>.
    /// </summary>
    /// <param name="user">The Root panel user.</param>
    /// <param name="timeProvider">The fake time provider.</param>
    /// <param name="repoManager">Optional plugin repository manager.</param>
    /// <param name="scanner">Optional update scanner.</param>
    /// <param name="restartCoordinator">Optional restart coordinator.</param>
    /// <param name="disableExternal">Whether external plugins are disabled.</param>
    /// <returns>A configured <see cref="BunitContext"/>.</returns>
    private static BunitContext CreateRootPluginsContext(
        PanelUser user,
        FakeTimeProvider timeProvider,
        IPluginRepositoryManager? repoManager,
        IPluginRepositoryUpdateScanner? scanner,
        IHostRestartCoordinator? restartCoordinator,
        bool disableExternal)
    {
        BunitContext ctx = new();
        ClaimsPrincipal principal = AuthClaims.BuildClaimsPrincipal(user, mfaElevatedUntilUtc: timeProvider.GetUtcNow() + AuthClaims.StepUpWindow);
        _ = ctx.AddAuthorization().SetAuthorized(user.DisplayName)
            .SetPolicies(AuthClaims.PanelAuthenticatedPolicy, AuthClaims.RootOrGlobalAdminPolicy, AuthClaims.RootOnlyPolicy);
        _ = ctx.Services.AddSingleton<AuthenticationStateProvider>(new StubAuthStateProvider(principal));
        _ = ctx.Services.AddSingleton<TimeProvider>(timeProvider);
        _ = ctx.Services.AddSingleton<IMfaPolicyService>(new StubMfaPolicyService());
        _ = ctx.Services.AddSingleton<AntiforgeryStateProvider>(new StubAntiforgeryStateProvider());
        _ = ctx.Services.AddSingleton<IInstanceSettingsService>(new StubInstanceSettingsService(new InstanceSettings()));
        _ = ctx.Services.AddSingleton<IWorkspaceSessionContext>(new MutableWorkspaceSessionContext(null));
        if (repoManager is not null)
        {
            _ = ctx.Services.AddSingleton(repoManager);
        }

        if (scanner is not null)
        {
            _ = ctx.Services.AddSingleton(scanner);
        }

        if (restartCoordinator is not null)
        {
            _ = ctx.Services.AddSingleton(restartCoordinator);
        }

        _ = ctx.Services.AddSingleton(Options.Create(new BootstrapOptions
        {
            Security = new SecurityBootstrapOptions
            {
                DisableExternalPlugins = disableExternal,
                AllowUnsignedLocalPlugins = true,
                PluginSignaturePolicy = PluginSignaturePolicy.PreferPqcWithFallback,
            },
        }));
        return ctx;
    }

    /// <summary>Stub authentication state provider returning a fixed principal.</summary>
    /// <param name="principal">The principal to return.</param>
    private sealed class StubAuthStateProvider(ClaimsPrincipal principal) : AuthenticationStateProvider
    {
        /// <inheritdoc />
        public override Task<AuthenticationState> GetAuthenticationStateAsync() =>
            Task.FromResult(new AuthenticationState(principal));
    }

    /// <summary>No-op antiforgery state provider for bUnit tests.</summary>
    private sealed class StubAntiforgeryStateProvider : AntiforgeryStateProvider
    {
        /// <inheritdoc />
        public override AntiforgeryRequestToken? GetAntiforgeryToken() => new("tok", "X-CSRF");
    }

    /// <summary>Mutable workspace session context capable of raising <see cref="WorkspaceChanged"/>.</summary>
    /// <param name="active">The initial active workspace.</param>
    private sealed class MutableWorkspaceSessionContext(AccessibleWorkspace? active) : IWorkspaceSessionContext
    {

        /// <inheritdoc />
        public Guid? ActiveWorkspaceId => this.ActiveWorkspace?.Workspace.Id;

        /// <inheritdoc />
        public AccessibleWorkspace? ActiveWorkspace { get; } = active;

        /// <inheritdoc />
        public IReadOnlyList<AccessibleWorkspace> AccessibleWorkspaces => this.ActiveWorkspace is null ? [] : [this.ActiveWorkspace];

        /// <inheritdoc />
        public event EventHandler? WorkspaceChanged;

        /// <summary>Raises <see cref="WorkspaceChanged"/> for testing reload handlers.</summary>
        public void RaiseChanged() => this.WorkspaceChanged?.Invoke(this, EventArgs.Empty);

        /// <inheritdoc />
        public ValueTask InitializeAsync(CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc />
        public ValueTask<bool> SelectWorkspaceAsync(Guid workspaceId, CancellationToken cancellationToken = default) => ValueTask.FromResult(this.ActiveWorkspace is not null);

        /// <inheritdoc />
        public ValueTask RefreshAsync(CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
    }

    /// <summary>Permissive permission service allowing every key.</summary>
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
        public ValueTask<WorkspaceResourceQuotas> GetEffectiveResourceQuotasAsync(Guid workspaceId, CancellationToken cancellationToken = default) => ValueTask.FromResult(WorkspaceResourceQuotas.DefaultBaseline);
    }

    /// <summary>Allowlist-based permission service for unauthorized checks.</summary>
    /// <param name="allowed">The allowed permission keys.</param>
    private sealed class AllowListPermissionService(IEnumerable<string> allowed) : IPermissionService
    {
        /// <summary>Allowed key set.</summary>
        private readonly HashSet<string> _allowed = new(allowed, StringComparer.OrdinalIgnoreCase);

        /// <inheritdoc />
        public ValueTask<PermissionEvaluationResult> EvaluateAsync(Guid workspaceId, PlatformUserIdentity actor, string permissionKey, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._allowed.Contains(permissionKey)
                ? new PermissionEvaluationResult(true, PermissionState.Allow, "Allowed")
                : new PermissionEvaluationResult(false, PermissionState.Deny, "Denied"));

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
        public ValueTask<WorkspaceResourceQuotas> GetEffectiveResourceQuotasAsync(Guid workspaceId, CancellationToken cancellationToken = default) => ValueTask.FromResult(WorkspaceResourceQuotas.DefaultBaseline);
    }

    /// <summary>In-memory <see cref="IInstanceSettingsService"/> stub.</summary>
    /// <param name="initial">The initial settings.</param>
    private sealed class StubInstanceSettingsService(InstanceSettings initial) : IInstanceSettingsService
    {
        /// <summary>Current settings.</summary>
        private InstanceSettings _current = initial;

        /// <inheritdoc />
        public event EventHandler<InstanceSettingsChangedEventArgs>? SettingsChanged;

        /// <inheritdoc />
        public ValueTask<InstanceSettings> GetAsync(CancellationToken cancellationToken = default) => ValueTask.FromResult(this._current);

        /// <inheritdoc />
        public ValueTask UpdateAsync(InstanceSettings settings, CancellationToken cancellationToken = default)
        {
            this._current = settings;
            this.SettingsChanged?.Invoke(this, new InstanceSettingsChangedEventArgs(settings));
            return ValueTask.CompletedTask;
        }
    }

    /// <summary>Stub <see cref="IMfaPolicyService"/> allowing step-up sudo operations.</summary>
    private sealed class StubMfaPolicyService : IMfaPolicyService
    {
        /// <summary>Shared effective policy.</summary>
        private static readonly EffectiveMfaPolicy _policy = new(MfaMethodAvailability.Allowed, MfaMethodAvailability.Allowed, PanelLoginMfaRequirement.Optional, StepUpSudoPolicy.Required);

        /// <inheritdoc />
        public EffectiveMfaPolicy ComputeEffectivePolicy(InstanceSettings instanceSettings, Workspace? workspace = null) => _policy;

        /// <inheritdoc />
        public ValueTask<EffectiveMfaPolicy> GetEffectivePolicyAsync(Guid? workspaceId = null, CancellationToken cancellationToken = default) => ValueTask.FromResult(_policy);

        /// <inheritdoc />
        public ValueTask<EffectiveMfaPolicy> GetEffectivePolicyForUserAsync(PanelUser user, IReadOnlyList<UserLoginIdentity> identities, IReadOnlyCollection<string>? oidcGroupClaims = null, Guid? workspaceId = null, CancellationToken cancellationToken = default) => ValueTask.FromResult(_policy);

        /// <inheritdoc />
        public ValueTask<bool> IsLoginMfaRequiredAsync(PanelUser user, IReadOnlyList<UserLoginIdentity> identities, IReadOnlyCollection<string>? oidcGroupClaims = null, Guid? workspaceId = null, CancellationToken cancellationToken = default) => ValueTask.FromResult(false);
    }

    /// <summary>In-memory <see cref="IWorkspaceOverlayService"/> stub.</summary>
    private sealed class StubOverlayService : IWorkspaceOverlayService
    {
        /// <summary>Gets stored overlays.</summary>
        public List<WorkspaceOverlay> Overlays { get; } = [];

        /// <summary>Gets or sets whether the next import fails.</summary>
        public bool FailNextImport { get; set; }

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
        public ValueTask<OverlaySaveResult> SaveAsync(OverlaySaveRequest request, CancellationToken cancellationToken = default) => throw new NotSupportedException();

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
                Slug = $"{source.Slug}-copy-{Guid.NewGuid():N}",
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
            this.FailNextImport
                ? ValueTask.FromResult(new OverlaySaveResult(false, OverlaySaveStatus.InvalidInput, FailureReason: "Invalid import payload."))
                : this.CreateAsync(new OverlayCreateRequest(workspaceId, "Imported", slugOverride ?? "imported"), cancellationToken);
    }

    /// <summary>In-memory <see cref="IOverlayCupService"/> stub.</summary>
    private sealed class StubCupService : IOverlayCupService
    {
        /// <summary>Gets stored cups.</summary>
        public List<CupStateSnapshot> Cups { get; } = [];

        /// <inheritdoc />
        public ValueTask<CupDropResult> DropTokensAsync(CupDropRequest request, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc />
        public ValueTask<CupStateSnapshot?> GetCupStateAsync(Guid workspaceId, string cupSlugOrId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this.Cups.FirstOrDefault(c => c.WorkspaceId == workspaceId && c.CupSlug == cupSlugOrId));

        /// <inheritdoc />
        public ValueTask<IReadOnlyList<CupStateSnapshot>> ListCupsAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<CupStateSnapshot>>([.. this.Cups.Where(c => c.WorkspaceId == workspaceId)]);

        /// <inheritdoc />
        public ValueTask<CupStateSnapshot> ConfigureCupAsync(CupConfigureRequest request, CancellationToken cancellationToken = default) => throw new NotSupportedException();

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

    /// <summary>In-memory <see cref="IVerifierTokenService"/> stub.</summary>
    private sealed class StubTokenService : IVerifierTokenService
    {
        /// <summary>Stored summaries.</summary>
        private readonly List<VerifierTokenSummary> _summaries = [];

        /// <summary>Gets or sets whether policy requires expiry.</summary>
        public bool RequireExpiry { get; set; }

        /// <summary>Gets or sets max lifetime days.</summary>
        public int? MaxLifetimeDays { get; set; }

        /// <inheritdoc />
        public ValueTask<VerifierTokenCreationResult> CreateTokenAsync(CreateVerifierTokenRequest request, CancellationToken cancellationToken = default)
        {
            VerifierTokenSummary summary = new(Guid.CreateVersion7(), request.WorkspaceId, request.Name, [.. request.Scopes], request.OverlayId, request.ExpiresAtUtc, DateTimeOffset.UtcNow, null, false);
            this._summaries.Add(summary);
            return ValueTask.FromResult(new VerifierTokenCreationResult(summary, "sa_tok_created"));
        }

        /// <inheritdoc />
        public ValueTask<IReadOnlyList<VerifierTokenSummary>> ListTokensAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<VerifierTokenSummary>>([.. this._summaries.Where(s => s.WorkspaceId == workspaceId)]);

        /// <inheritdoc />
        public ValueTask<bool> RevokeTokenAsync(Guid workspaceId, Guid tokenId, CancellationToken cancellationToken = default) => ValueTask.FromResult(true);

        /// <inheritdoc />
        public ValueTask<VerifierTokenCreationResult> RotateTokenAsync(RotateVerifierTokenRequest request, CancellationToken cancellationToken = default)
        {
            VerifierTokenSummary summary = this._summaries.First(s => s.Id == request.TokenId);
            return ValueTask.FromResult(new VerifierTokenCreationResult(summary, "sa_tok_rotated"));
        }

        /// <inheritdoc />
        public ValueTask<VerifierTokenValidationResult> ValidateTokenAsync(Guid workspaceId, string? rawToken, string requiredScope, Guid? requestedOverlayId = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc />
        public ValueTask<EffectiveVerifierTokenPolicy> GetEffectivePolicyAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(new EffectiveVerifierTokenPolicy(this.RequireExpiry, this.MaxLifetimeDays, false, false, null, null));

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

    /// <summary>In-memory <see cref="IAnnouncementQueueService"/> stub.</summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    private sealed class StubQueueService(Guid workspaceId) : IAnnouncementQueueService
    {
        /// <summary>Active holds.</summary>
        private QueuePauseReason _holds = QueuePauseReason.None;

        /// <summary>Muted state.</summary>
        private bool _muted;

        /// <summary>Gets queued items.</summary>
        public List<AnnouncementQueueItem> Items { get; } = [];

        /// <inheritdoc />
        public ValueTask SetHoldReasonAsync(Guid wsId, QueuePauseReason reason, AnnouncementHoldScope scope = AnnouncementHoldScope.All, string? channelName = null, CancellationToken cancellationToken = default)
        {
            this._holds |= reason;
            return ValueTask.CompletedTask;
        }

        /// <inheritdoc />
        public ValueTask ClearHoldReasonAsync(Guid wsId, QueuePauseReason reason, AnnouncementHoldScope scope = AnnouncementHoldScope.All, string? channelName = null, CancellationToken cancellationToken = default)
        {
            this._holds &= ~reason;
            return ValueTask.CompletedTask;
        }

        /// <inheritdoc />
        public ValueTask<QueuePauseReason> GetActiveHoldReasonsAsync(Guid wsId, AnnouncementHoldScope scope = AnnouncementHoldScope.All, string? channelName = null, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._holds);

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
        public ValueTask<bool> IsTtsMutedAsync(Guid wsId, CancellationToken cancellationToken = default) => ValueTask.FromResult(this._muted);

        /// <inheritdoc />
        public ValueTask SetTtsMutedAsync(Guid wsId, bool isMuted, CancellationToken cancellationToken = default)
        {
            this._muted = isMuted;
            return ValueTask.CompletedTask;
        }

        /// <inheritdoc />
        public ValueTask<bool> SkipCurrentAsync(Guid wsId, CancellationToken cancellationToken = default) => ValueTask.FromResult(true);

        /// <inheritdoc />
        public ValueTask<int> ClearQueuedAsync(Guid wsId, CancellationToken cancellationToken = default)
        {
            int removed = this.Items.RemoveAll(static i => i.Status == AnnouncementItemStatus.Queued);
            return ValueTask.FromResult(removed);
        }

        /// <inheritdoc />
        public ValueTask<bool> ReorderItemAsync(Guid wsId, Guid itemId, int newIndex, CancellationToken cancellationToken = default) => ValueTask.FromResult(true);

        /// <inheritdoc />
        public ValueTask<bool> PlayNextNowAsync(Guid wsId, Guid itemId, CancellationToken cancellationToken = default) => ValueTask.FromResult(true);

        /// <inheritdoc />
        public ValueTask<bool> ReplayItemAsync(Guid wsId, Guid itemId, CancellationToken cancellationToken = default) => ValueTask.FromResult(true);
    }

    /// <summary>In-memory <see cref="IWorkspaceMediaAssetService"/> stub.</summary>
    private sealed class StubMediaAssetService : IWorkspaceMediaAssetService
    {
        /// <summary>Gets stored assets.</summary>
        public List<WorkspaceMediaAsset> Assets { get; } = [];

        /// <summary>Gets overlay reference map.</summary>
        public Dictionary<Guid, IReadOnlyList<OverlayMediaReference>> ReferencedAssets { get; } = [];

        /// <summary>Gets or sets max file size bytes.</summary>
        public long MaxFileSizeBytes { get; set; } = 1024 * 1024;

        /// <summary>Gets or sets failure reason for next upload.</summary>
        public string? NextUploadFailure { get; set; }

        /// <summary>Gets or sets failure reason for next delete.</summary>
        public string? NextDeleteFailure { get; set; }

        /// <inheritdoc />
        public ValueTask<IReadOnlyList<WorkspaceMediaAsset>> ListAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<WorkspaceMediaAsset>>([.. this.Assets.Where(a => a.WorkspaceId == workspaceId)]);

        /// <inheritdoc />
        public ValueTask<WorkspaceMediaAsset?> GetByIdAsync(Guid workspaceId, Guid assetId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this.Assets.FirstOrDefault(a => a.WorkspaceId == workspaceId && a.Id == assetId));

        /// <inheritdoc />
        public ValueTask<WorkspaceMediaAsset?> GetByPathAsync(Guid workspaceId, string vfsPath, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this.Assets.FirstOrDefault(a => a.WorkspaceId == workspaceId && string.Equals(a.VfsPath, vfsPath, StringComparison.OrdinalIgnoreCase)));

        /// <inheritdoc />
        public ValueTask<WorkspaceMediaStorageSummary> GetStorageSummaryAsync(Guid workspaceId, CancellationToken cancellationToken = default)
        {
            long used = this.Assets.Where(a => a.WorkspaceId == workspaceId).Sum(static a => a.SizeBytes);
            return ValueTask.FromResult(new WorkspaceMediaStorageSummary(used, 10L * 1024 * 1024 * 1024, this.MaxFileSizeBytes, used, 20L * 1024 * 1024 * 1024, this.Assets.Count));
        }

        /// <inheritdoc />
        public ValueTask<MediaUploadResult> UploadAsync(MediaUploadRequest request, CancellationToken cancellationToken = default)
        {
            if (!string.IsNullOrWhiteSpace(this.NextUploadFailure))
            {
                return ValueTask.FromResult(new MediaUploadResult(false, MediaUploadStatus.InvalidFormat, FailureReason: this.NextUploadFailure));
            }

            WorkspaceMediaAsset asset = CreateMediaAsset(Guid.CreateVersion7(), request.WorkspaceId, request.VfsPath, request.DisplayName ?? request.VfsPath, request.DeclaredMimeType ?? "image/png", request.DeclaredLengthBytes ?? 16);
            this.Assets.Add(asset);
            return ValueTask.FromResult(new MediaUploadResult(true, MediaUploadStatus.Succeeded, asset));
        }

        /// <inheritdoc />
        public ValueTask<MediaDeleteResult> DeleteAsync(Guid workspaceId, Guid assetId, bool force = false, CancellationToken cancellationToken = default)
        {
            if (!string.IsNullOrWhiteSpace(this.NextDeleteFailure))
            {
                return ValueTask.FromResult(new MediaDeleteResult(false, MediaDeleteStatus.NotFound, [], FailureReason: this.NextDeleteFailure));
            }

            if (!force && this.ReferencedAssets.TryGetValue(assetId, out IReadOnlyList<OverlayMediaReference>? refs) && refs.Count > 0)
            {
                return ValueTask.FromResult(new MediaDeleteResult(false, MediaDeleteStatus.ReferencedByOverlays, refs));
            }

            bool removed = this.Assets.RemoveAll(a => a.WorkspaceId == workspaceId && a.Id == assetId) > 0;
            return ValueTask.FromResult(new MediaDeleteResult(removed, removed ? MediaDeleteStatus.Deleted : MediaDeleteStatus.NotFound, [], BlobDeleted: removed));
        }
    }

    /// <summary>Stub <see cref="ICountdownTimerService"/> for editor picker coverage.</summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    private sealed class StubCountdownTimerService(Guid workspaceId) : ICountdownTimerService
    {
        /// <summary>Gets the seeded timer identifier.</summary>
        public Guid TimerId { get; } = Guid.CreateVersion7();

        /// <inheritdoc />
        public event EventHandler<CountdownTimerChangedEventArgs>? TimerChanged
        {
            add { }
            remove { }
        }

        /// <inheritdoc />
        public ValueTask<IReadOnlyList<CountdownTimerSnapshot>> ListTimersAsync(Guid wsId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<CountdownTimerSnapshot>>(
            [
                new CountdownTimerSnapshot(
                    new WorkspaceCountdownTimer { Id = this.TimerId, WorkspaceId = workspaceId, Name = "Subathon", TimerSlug = "subathon" },
                    600,
                    "00:10:00",
                    "00:10:00",
                    600,
                    null,
                    0),
            ]);

        /// <inheritdoc />
        public ValueTask<WorkspaceCountdownTimer> CreateTimerAsync(CreateCountdownTimerRequest request, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc />
        public ValueTask<WorkspaceCountdownTimer> UpdateTimerAsync(UpdateCountdownTimerRequest request, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc />
        public ValueTask<bool> DeleteTimerAsync(Guid wsId, Guid timerId, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc />
        public ValueTask<CountdownTimerSnapshot?> GetTimerAsync(Guid wsId, string nameOrSlug, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc />
        public ValueTask<CountdownTimerSnapshot?> GetTimerByIdAsync(Guid wsId, Guid timerId, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc />
        public ValueTask<CountdownTimerSnapshot> StartAsync(Guid wsId, Guid timerId, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc />
        public ValueTask<CountdownTimerSnapshot> PauseAsync(Guid wsId, Guid timerId, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc />
        public ValueTask<CountdownTimerSnapshot> ResetAsync(Guid wsId, Guid timerId, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc />
        public ValueTask<CountdownTimerTriggerOutcome> AdjustManualDurationAsync(Guid wsId, Guid timerId, long deltaSeconds, string? actorName = null, string? description = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc />
        public ValueTask<IReadOnlyList<CountdownTimerPlatformTriggerSummary>> GetPlatformTriggersAsync(Guid wsId, Guid timerId, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc />
        public ValueTask<CountdownTimerPlatformTriggerSummary> UpsertPlatformTriggerAsync(Guid wsId, Guid timerId, string platformId, bool isEnabled, CountdownTimerPlatformTriggerConfig config, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc />
        public ValueTask<bool> DeletePlatformTriggerAsync(Guid wsId, Guid timerId, string platformId, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc />
        public ValueTask<IReadOnlyList<WorkspaceCountdownTimerHistoryEntry>> GetTriggerHistoryAsync(Guid wsId, Guid timerId, int limit = 200, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc />
        public ValueTask<int> DeleteTriggerHistoryAsync(Guid wsId, Guid timerId, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc />
        public ValueTask<CountdownTimerTriggerOutcome> TriggerExternalAsync(ExternalCountdownTimerTriggerRequest request, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc />
        public ValueTask<CountdownTimerIncreaseResult> TryIncreaseFromLoyaltyStoreAsync(Guid wsId, string timerSlug, TimeSpan increaseDuration, string platformId, string platformUserId, string displayName, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc />
        public ValueTask<ChannelPointRedemptionHandlerResult> HandleChannelPointRedemptionAsync(ChannelPointRedemptionRequestedEvent redemption, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc />
        public ValueTask<CountdownTimerPlatformEventBatchResult> HandlePlatformEventAsync(CountdownTimerPlatformEventRequest request, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc />
        public ValueTask<int> ProcessDueTransitionsAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc />
        public string FormatDisplay(WorkspaceCountdownTimer timer, DateTimeOffset? utcNow = null) => "00:10:00";
    }

    /// <summary>Stub <see cref="ICounterService"/> for editor picker coverage.</summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    private sealed class StubCounterService(Guid workspaceId) : ICounterService
    {
        /// <inheritdoc />
        public ValueTask<IReadOnlyList<WorkspaceCounterInfo>> GetAllAsync(Guid wsId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<WorkspaceCounterInfo>>(
            [
                new WorkspaceCounterInfo(Guid.CreateVersion7(), workspaceId, "deaths", CounterScopeMode.Global, string.Empty, 42, DateTimeOffset.UtcNow),
            ]);

        /// <inheritdoc />
        public ValueTask<WorkspaceCounterInfo?> GetAsync(Guid wsId, string counterName, CounterScopeMode scopeMode = CounterScopeMode.Global, string? gameCategory = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc />
        public ValueTask<long> GetTotalAsync(Guid wsId, string counterName, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc />
        public ValueTask<WorkspaceCounterInfo> IncrementAsync(Guid wsId, string counterName, long delta = 1, CounterScopeMode scopeMode = CounterScopeMode.Global, string? gameCategory = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc />
        public ValueTask<WorkspaceCounterInfo> DecrementAsync(Guid wsId, string counterName, long delta = 1, CounterScopeMode scopeMode = CounterScopeMode.Global, string? gameCategory = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc />
        public ValueTask<WorkspaceCounterInfo> SetAsync(Guid wsId, string counterName, long value, CounterScopeMode scopeMode = CounterScopeMode.Global, string? gameCategory = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc />
        public ValueTask<WorkspaceCounterInfo> ResetAsync(Guid wsId, string counterName, CounterScopeMode scopeMode = CounterScopeMode.Global, string? gameCategory = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc />
        public ValueTask<bool> DeleteAsync(Guid wsId, string counterName, CounterScopeMode scopeMode = CounterScopeMode.Global, string? gameCategory = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc />
        public ValueTask<CounterCommandExecutionResult> ExecuteCommandBehaviorAsync(CounterCommandExecutionRequest request, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }

    /// <summary>Stub <see cref="IPollService"/> for editor picker coverage.</summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    private sealed class StubPollService(Guid workspaceId) : IPollService
    {
        /// <summary>Gets the seeded poll identifier.</summary>
        public Guid PollId { get; } = Guid.CreateVersion7();

        /// <inheritdoc />
        public ValueTask<IReadOnlyList<WorkspacePoll>> ListByWorkspaceAsync(Guid wsId, bool includeClosed = true, bool includeDetails = true, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<WorkspacePoll>>([new WorkspacePoll { Id = this.PollId, WorkspaceId = workspaceId, Title = "Next Game", Slug = "next-game" }]);

        /// <inheritdoc />
        public ValueTask<WorkspacePoll?> GetByIdAsync(Guid wsId, Guid pollId, bool includeDetails = true, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc />
        public ValueTask<WorkspacePoll?> GetBySlugAsync(Guid wsId, string slug, bool includeDetails = true, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc />
        public ValueTask<WorkspacePoll?> GetPrimaryActiveAsync(Guid wsId, bool includeDetails = true, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc />
        public ValueTask<WorkspacePoll> CreateDraftAsync(PollDraft draft, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc />
        public ValueTask<WorkspacePoll> UpdateAsync(Guid wsId, Guid pollId, PollDraft update, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc />
        public ValueTask<WorkspacePoll> OpenAsync(Guid wsId, Guid pollId, bool? setAsPrimary = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc />
        public ValueTask<WorkspacePoll> LockAsync(Guid wsId, Guid pollId, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc />
        public ValueTask<WorkspacePoll> UnlockAsync(Guid wsId, Guid pollId, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc />
        public ValueTask<WorkspacePoll> CloseAsync(Guid wsId, Guid pollId, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc />
        public ValueTask<WorkspacePoll> SetPrimaryAsync(Guid wsId, Guid pollId, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc />
        public ValueTask<WorkspacePoll> ResetVotesAsync(Guid wsId, Guid pollId, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc />
        public ValueTask<bool> DeleteAsync(Guid wsId, Guid pollId, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc />
        public ValueTask<PollDraft> BuildCloneDraftAsync(Guid wsId, Guid sourcePollId, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc />
        public ValueTask<PollVoteResult> CastVoteByOptionIdsAsync(PollVoteByOptionIdsRequest request, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc />
        public ValueTask<PollVoteResult> CastVoteFromInputAsync(PollVoteFromInputRequest request, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc />
        public ValueTask<PollResultsSnapshot?> GetPollResultsAsync(Guid wsId, Guid pollId, bool includeHiddenResults = false, Guid? viewerProfileId = null, string? platformId = null, string? platformUserId = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }

    /// <summary>Stub <see cref="IViewerQueueService"/> for editor picker coverage.</summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    private sealed class StubViewerQueueService(Guid workspaceId) : IViewerQueueService
    {
        /// <summary>Gets the seeded queue identifier.</summary>
        public Guid QueueId { get; } = Guid.CreateVersion7();

        /// <inheritdoc />
        public ValueTask<IReadOnlyList<WorkspaceViewerQueue>> ListByWorkspaceAsync(Guid wsId, bool includeClosed = true, bool includeEntries = true, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<WorkspaceViewerQueue>>([new WorkspaceViewerQueue { Id = this.QueueId, WorkspaceId = workspaceId, Title = "Viewer Games", Slug = "viewer-games" }]);

        /// <inheritdoc />
        public ValueTask<WorkspaceViewerQueue?> GetByIdAsync(Guid wsId, Guid queueId, bool includeEntries = true, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc />
        public ValueTask<WorkspaceViewerQueue?> GetBySlugAsync(Guid wsId, string slug, bool includeEntries = true, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc />
        public ValueTask<WorkspaceViewerQueue?> GetPrimaryActiveAsync(Guid wsId, bool includeEntries = true, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc />
        public ValueTask<WorkspaceViewerQueue> CreateDraftAsync(ViewerQueueDraft draft, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc />
        public ValueTask<WorkspaceViewerQueue> UpdateAsync(Guid wsId, Guid queueId, ViewerQueueDraft update, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc />
        public ValueTask<WorkspaceViewerQueue> OpenAsync(Guid wsId, Guid queueId, bool? setAsPrimary = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc />
        public ValueTask<WorkspaceViewerQueue> LockAsync(Guid wsId, Guid queueId, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc />
        public ValueTask<WorkspaceViewerQueue> UnlockAsync(Guid wsId, Guid queueId, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc />
        public ValueTask<WorkspaceViewerQueue> CloseAsync(Guid wsId, Guid queueId, bool? refundWaiting = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc />
        public ValueTask<WorkspaceViewerQueue> SetPrimaryAsync(Guid wsId, Guid queueId, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc />
        public ValueTask<ViewerQueueDraft> BuildCloneDraftAsync(Guid wsId, Guid sourceQueueId, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc />
        public ValueTask<ViewerQueueJoinResult> JoinAsync(ViewerQueueJoinRequest request, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc />
        public ValueTask<ViewerQueueLeaveResult> LeaveAsync(Guid wsId, Guid queueId, string platformId, string platformUserId, Guid? viewerProfileId = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc />
        public ValueTask<ViewerQueuePickResult> PickNextAsync(Guid wsId, Guid queueId, int count = 1, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc />
        public ValueTask<ViewerQueueClearResult> ClearAsync(Guid wsId, Guid queueId, bool? refundWaiting = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }

    /// <summary>Stub <see cref="IRaffleService"/> for editor picker coverage.</summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    private sealed class StubRaffleService(Guid workspaceId) : IRaffleService
    {
        /// <summary>Gets the seeded raffle identifier.</summary>
        public Guid RaffleId { get; } = Guid.CreateVersion7();

        /// <inheritdoc />
        public ValueTask<IReadOnlyList<WorkspaceRaffle>> ListByWorkspaceAsync(Guid wsId, bool includeClosed = true, bool includeDetails = true, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<WorkspaceRaffle>>([new WorkspaceRaffle { Id = this.RaffleId, WorkspaceId = workspaceId, Title = "Key Giveaway", Slug = "key-giveaway" }]);

        /// <inheritdoc />
        public ValueTask<WorkspaceRaffle?> GetByIdAsync(Guid wsId, Guid raffleId, bool includeDetails = true, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc />
        public ValueTask<WorkspaceRaffle?> GetBySlugAsync(Guid wsId, string slug, bool includeDetails = true, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc />
        public ValueTask<WorkspaceRaffle?> GetPrimaryActiveAsync(Guid wsId, bool includeDetails = true, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc />
        public ValueTask<WorkspaceRaffle> CreateDraftAsync(RaffleDraft draft, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc />
        public ValueTask<WorkspaceRaffle> UpdateAsync(Guid wsId, Guid raffleId, RaffleDraft update, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc />
        public ValueTask<WorkspaceRaffle> OpenAsync(Guid wsId, Guid raffleId, bool? setAsPrimary = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc />
        public ValueTask<WorkspaceRaffle> LockAsync(Guid wsId, Guid raffleId, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc />
        public ValueTask<WorkspaceRaffle> UnlockAsync(Guid wsId, Guid raffleId, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc />
        public ValueTask<WorkspaceRaffle> CloseAsync(Guid wsId, Guid raffleId, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc />
        public ValueTask<RaffleCancelResult> CancelAndClearAsync(Guid wsId, Guid raffleId, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc />
        public ValueTask<WorkspaceRaffle> SetPrimaryAsync(Guid wsId, Guid raffleId, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc />
        public ValueTask<bool> DeleteAsync(Guid wsId, Guid raffleId, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc />
        public ValueTask<RaffleDraft> BuildCloneDraftAsync(Guid wsId, Guid sourceRaffleId, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc />
        public ValueTask<RaffleEnterResult> EnterAsync(RaffleEnterRequest request, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc />
        public ValueTask<RaffleDrawResult> DrawWinnerAsync(Guid wsId, Guid raffleId, bool isReroll = false, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }

    /// <summary>Stub outbound chat dispatcher.</summary>
    private sealed class StubOutboundChatDispatcher : IOutboundChatDispatcher
    {
        /// <inheritdoc />
        public ValueTask EnqueueAsync(OutboundChatMessage message, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
    }

    /// <summary>Stub <see cref="IBlocklistSubscriptionService"/> returning configurable sync outcomes.</summary>
    private sealed class StubBlocklistSubscriptionService : IBlocklistSubscriptionService
    {
        /// <summary>Gets or sets the next sync result.</summary>
        public BlocklistSyncResult NextResult { get; set; } = new(true, 200, false, 0, null, null);

        /// <inheritdoc />
        public ValueTask<BlocklistSyncResult> SyncSubscriptionAsync(Guid subscriptionId, CancellationToken cancellationToken = default) => ValueTask.FromResult(this.NextResult);

        /// <inheritdoc />
        public ValueTask<int> SyncDueSubscriptionsAsync(CancellationToken cancellationToken = default) => ValueTask.FromResult(0);

        /// <inheritdoc />
        public ValueTask<BlocklistMatch?> FindMatchAsync(Guid workspaceId, string normalizedText, CancellationToken cancellationToken = default) => ValueTask.FromResult<BlocklistMatch?>(null);
    }

    /// <summary>In-memory <see cref="IActionBlockStore"/> stub.</summary>
    private sealed class StubActionBlockStore : IActionBlockStore
    {
        /// <summary>Stored profiles.</summary>
        private readonly List<WorkspaceActionBlockProfile> _profiles = [];

        /// <summary>Stored tasks.</summary>
        private readonly List<WorkspaceActionBlockTask> _tasks = [];

        /// <summary>Gets or sets whether saving a task throws <see cref="ActionFlowQuotaExceededException"/>.</summary>
        public bool ThrowQuotaOnUpsert { get; set; }

        /// <inheritdoc />
        public ValueTask<IReadOnlyList<WorkspaceActionBlockTask>> GetTasksAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<WorkspaceActionBlockTask>>([.. this._tasks.Where(t => t.WorkspaceId == workspaceId)]);

        /// <inheritdoc />
        public ValueTask<WorkspaceActionBlockTask?> GetTaskByIdAsync(Guid workspaceId, Guid taskId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._tasks.FirstOrDefault(t => t.WorkspaceId == workspaceId && t.Id == taskId));

        /// <inheritdoc />
        public ValueTask<WorkspaceActionBlockTask?> GetTaskByNameAsync(Guid workspaceId, string name, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._tasks.FirstOrDefault(t => t.WorkspaceId == workspaceId && string.Equals(t.Name, name, StringComparison.OrdinalIgnoreCase)));

        /// <inheritdoc />
        public ValueTask<WorkspaceActionBlockTask> UpsertTaskAsync(WorkspaceActionBlockTask task, CancellationToken cancellationToken = default)
        {
            if (this.ThrowQuotaOnUpsert)
            {
                throw new ActionFlowQuotaExceededException("Action block quota exceeded in test.");
            }

            _ = this._tasks.RemoveAll(t => t.Id == task.Id);
            this._tasks.Add(task);
            return ValueTask.FromResult(task);
        }

        /// <inheritdoc />
        public ValueTask<bool> DeleteTaskAsync(Guid workspaceId, Guid taskId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._tasks.RemoveAll(t => t.WorkspaceId == workspaceId && t.Id == taskId) > 0);

        /// <inheritdoc />
        public ValueTask<IReadOnlyList<WorkspaceActionBlockProfile>> GetProfilesAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<WorkspaceActionBlockProfile>>([.. this._profiles.Where(p => p.WorkspaceId == workspaceId)]);

        /// <inheritdoc />
        public ValueTask<IReadOnlyList<WorkspaceActionBlockProfile>> GetAllProfilesAsync(CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<WorkspaceActionBlockProfile>>([.. this._profiles]);

        /// <inheritdoc />
        public ValueTask<WorkspaceActionBlockProfile?> GetProfileByIdAsync(Guid workspaceId, Guid profileId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._profiles.FirstOrDefault(p => p.WorkspaceId == workspaceId && p.Id == profileId));

        /// <inheritdoc />
        public ValueTask<WorkspaceActionBlockProfile?> GetProfileByNameAsync(Guid workspaceId, string name, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._profiles.FirstOrDefault(p => p.WorkspaceId == workspaceId && string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase)));

        /// <inheritdoc />
        public ValueTask<WorkspaceActionBlockProfile> UpsertProfileAsync(WorkspaceActionBlockProfile profile, CancellationToken cancellationToken = default)
        {
            _ = this._profiles.RemoveAll(p => p.Id == profile.Id);
            this._profiles.Add(profile);
            return ValueTask.FromResult(profile);
        }

        /// <inheritdoc />
        public ValueTask<bool> SetProfileEnabledAsync(Guid workspaceId, Guid profileId, bool isEnabled, CancellationToken cancellationToken = default)
        {
            WorkspaceActionBlockProfile? found = this._profiles.FirstOrDefault(p => p.WorkspaceId == workspaceId && p.Id == profileId);
            if (found is null)
            {
                return ValueTask.FromResult(false);
            }

            found.IsEnabled = isEnabled;
            return ValueTask.FromResult(true);
        }

        /// <inheritdoc />
        public ValueTask<bool> DeleteProfileAsync(Guid workspaceId, Guid profileId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._profiles.RemoveAll(p => p.WorkspaceId == workspaceId && p.Id == profileId) > 0);
    }

    /// <summary>In-memory <see cref="IWorkspaceScriptStore"/> stub.</summary>
    private sealed class StubScriptStore : IWorkspaceScriptStore
    {
        /// <summary>Stored scripts.</summary>
        private readonly List<WorkspaceScript> _scripts = [];

        /// <inheritdoc />
        public ValueTask<IReadOnlyList<WorkspaceScript>> GetScriptsAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<WorkspaceScript>>([.. this._scripts.Where(s => s.WorkspaceId == workspaceId)]);

        /// <inheritdoc />
        public ValueTask<IReadOnlyList<WorkspaceScript>> GetPermanentlyLoadedScriptsAsync(CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<WorkspaceScript>>([]);

        /// <inheritdoc />
        public ValueTask<WorkspaceScript?> GetByIdAsync(Guid workspaceId, Guid scriptId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._scripts.FirstOrDefault(s => s.WorkspaceId == workspaceId && s.Id == scriptId));

        /// <inheritdoc />
        public ValueTask<WorkspaceScript?> GetByPathAsync(Guid workspaceId, string path, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._scripts.FirstOrDefault(s => s.WorkspaceId == workspaceId && string.Equals(s.Path, path, StringComparison.OrdinalIgnoreCase)));

        /// <inheritdoc />
        public ValueTask<WorkspaceScript> UpsertAsync(WorkspaceScript script, CancellationToken cancellationToken = default)
        {
            _ = this._scripts.RemoveAll(s => s.Id == script.Id);
            this._scripts.Add(script);
            return ValueTask.FromResult(script);
        }

        /// <inheritdoc />
        public ValueTask<bool> DeleteAsync(Guid workspaceId, Guid scriptId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._scripts.RemoveAll(s => s.WorkspaceId == workspaceId && s.Id == scriptId) > 0);
    }

    /// <summary>Stub <see cref="IActionFlowRunner"/> returning a simple trace.</summary>
    private sealed class StubActionFlowRunner : IActionFlowRunner
    {
        /// <inheritdoc />
        public ValueTask<ActionExecutionTrace> ExecuteAsync(ActionExecutionRequest request, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(new ActionExecutionTrace(Guid.CreateVersion7(), true, 0, TimeSpan.Zero, [], new Dictionary<string, string>(), []));
    }

    /// <summary>Stub <see cref="IPluginRepositoryUpdateScanner"/>.</summary>
    /// <param name="initialUpdates">Initial updates.</param>
    /// <param name="scanUpdates">Updates after scan.</param>
    /// <param name="timeProvider">Time provider.</param>
    private sealed class StubUpdateScanner(
        IReadOnlyList<AvailablePluginUpdate> initialUpdates,
        IReadOnlyList<AvailablePluginUpdate> scanUpdates,
        TimeProvider timeProvider) : IPluginRepositoryUpdateScanner
    {
        /// <summary>Current snapshot.</summary>
        private PluginUpdateAvailabilitySnapshot _snapshot = new(initialUpdates, LastCheckedAtUtc: null);

        /// <inheritdoc />
        public ValueTask<PluginUpdateAvailabilitySnapshot> GetLatestSnapshotAsync(CancellationToken cancellationToken = default) => ValueTask.FromResult(this._snapshot);

        /// <inheritdoc />
        public ValueTask<PluginUpdateAvailabilitySnapshot> ScanNowAsync(CancellationToken cancellationToken = default)
        {
            this._snapshot = new PluginUpdateAvailabilitySnapshot(scanUpdates, timeProvider.GetUtcNow());
            return ValueTask.FromResult(this._snapshot);
        }
    }

    /// <summary>Stub <see cref="IHostRestartCoordinator"/>.</summary>
    private sealed class StubHostRestartCoordinator : IHostRestartCoordinator
    {
        /// <summary>Gets requested reasons.</summary>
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

    /// <summary>Stub <see cref="IPluginRepositoryManager"/>.</summary>
    /// <param name="installedPlugins">Initial installed plugins.</param>
    /// <param name="repositories">Initial repositories.</param>
    /// <param name="catalogIndexes">Initial catalog indexes.</param>
    private sealed class StubPluginRepositoryManager(
        IReadOnlyList<InstalledPluginInfo>? installedPlugins = null,
        IReadOnlyList<PluginRepositorySource>? repositories = null,
        IReadOnlyList<PluginRepositoryIndex>? catalogIndexes = null) : IPluginRepositoryManager
    {
        /// <summary>Installed plugins.</summary>
        private readonly List<InstalledPluginInfo> _installed = [.. installedPlugins ?? []];

        /// <summary>Repositories.</summary>
        private readonly List<PluginRepositorySource> _repositories = [.. repositories ?? []];

        /// <summary>Trusted keys.</summary>
        private readonly List<PluginTrustedKey> _keys = [];

        /// <summary>Gets or sets whether adding a repo throws <see cref="ArgumentException"/>.</summary>
        public bool ThrowArgumentOnAddRepo { get; set; }

        /// <inheritdoc />
        public bool HasPendingRestart { get; private set; }

        /// <inheritdoc />
        public ValueTask<IReadOnlyList<PluginRepositorySource>> GetRepositoriesAsync(CancellationToken cancellationToken = default) => ValueTask.FromResult<IReadOnlyList<PluginRepositorySource>>([.. this._repositories]);

        /// <inheritdoc />
        public ValueTask AddOrUpdateRepositoryAsync(PluginRepositorySource repository, CancellationToken cancellationToken = default)
        {
            if (this.ThrowArgumentOnAddRepo)
            {
                throw new ArgumentException("HTTPS required.", nameof(repository));
            }

            _ = this._repositories.RemoveAll(r => string.Equals(r.Id, repository.Id, StringComparison.OrdinalIgnoreCase));
            this._repositories.Add(repository);
            return ValueTask.CompletedTask;
        }

        /// <inheritdoc />
        public ValueTask<bool> RemoveRepositoryAsync(string repositoryId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._repositories.RemoveAll(r => string.Equals(r.Id, repositoryId, StringComparison.OrdinalIgnoreCase)) > 0);

        /// <inheritdoc />
        public ValueTask<IReadOnlyList<PluginTrustedKey>> GetTrustedKeysAsync(CancellationToken cancellationToken = default) => ValueTask.FromResult<IReadOnlyList<PluginTrustedKey>>([.. this._keys]);

        /// <inheritdoc />
        public ValueTask AddOrUpdateTrustedKeyAsync(PluginTrustedKey key, CancellationToken cancellationToken = default)
        {
            _ = this._keys.RemoveAll(k => string.Equals(k.KeyId, key.KeyId, StringComparison.OrdinalIgnoreCase));
            this._keys.Add(key);
            return ValueTask.CompletedTask;
        }

        /// <inheritdoc />
        public ValueTask<bool> RevokeTrustedKeyAsync(string keyId, CancellationToken cancellationToken = default) => ValueTask.FromResult(false);

        /// <inheritdoc />
        public ValueTask<bool> RemoveTrustedKeyAsync(string keyId, CancellationToken cancellationToken = default) => ValueTask.FromResult(false);

        /// <inheritdoc />
        public ValueTask<IReadOnlyList<PluginRepositoryIndex>> FetchCatalogAsync(CancellationToken cancellationToken = default) => ValueTask.FromResult<IReadOnlyList<PluginRepositoryIndex>>(catalogIndexes ?? []);

        /// <inheritdoc />
        public ValueTask<PluginArchiveVerificationResult> StageInstallFromRepositoryAsync(string repositoryId, string pluginId, string? version = null, CancellationToken cancellationToken = default)
        {
            this.HasPendingRestart = true;
            return ValueTask.FromResult(new PluginArchiveVerificationResult(true, Manifest: new PluginPackageManifest(pluginId, pluginId, version ?? "1.0.0", "1.0.0", $"{pluginId}.dll")));
        }

        /// <inheritdoc />
        public ValueTask<PluginArchiveVerificationResult> StageManualUploadAsync(Stream archiveStream, PluginSignatureEnvelope? signatureEnvelope = null, CancellationToken cancellationToken = default)
        {
            this.HasPendingRestart = true;
            return ValueTask.FromResult(new PluginArchiveVerificationResult(true, Manifest: new PluginPackageManifest("u.p", "u.p", "1.0.0", "1.0.0", "u.p.dll")));
        }

        /// <inheritdoc />
        public ValueTask<bool> StageUninstallAsync(string pluginId, CancellationToken cancellationToken = default)
        {
            this.HasPendingRestart = true;
            return ValueTask.FromResult(true);
        }

        /// <inheritdoc />
        public ValueTask<IReadOnlyList<InstalledPluginInfo>> GetInstalledPluginsAsync(CancellationToken cancellationToken = default) => ValueTask.FromResult<IReadOnlyList<InstalledPluginInfo>>([.. this._installed]);
    }

    /// <summary>In-memory <see cref="IWorkspaceKeyValueStore"/> and <see cref="IWorkspaceKeyValueExplorer"/> stub.</summary>
    [SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase", Justification = "Matches lowercase key normalization in WorkspaceKeyValueStore.")]
    private sealed class StubKeyValueStore : IWorkspaceKeyValueStore, IWorkspaceKeyValueExplorer
    {
        /// <summary>Stored entries.</summary>
        private readonly ConcurrentDictionary<(Guid WorkspaceId, string Table, string Section, string Variable), string> _entries = new();

        /// <inheritdoc />
        public ValueTask<string?> GetStringAsync(Guid workspaceId, string table, string section, string variable, string? defaultValue = null, CancellationToken ct = default) =>
            ValueTask.FromResult(this._entries.TryGetValue((workspaceId, table.Trim().ToLowerInvariant(), section.Trim().ToLowerInvariant(), variable.Trim().ToLowerInvariant()), out string? val) ? val : defaultValue);

        /// <inheritdoc />
        public ValueTask<bool> GetBoolAsync(Guid workspaceId, string table, string section, string variable, bool defaultValue = false, CancellationToken ct = default) =>
            ValueTask.FromResult(this._entries.TryGetValue((workspaceId, table.Trim().ToLowerInvariant(), section.Trim().ToLowerInvariant(), variable.Trim().ToLowerInvariant()), out string? raw) && bool.TryParse(raw, out bool b) ? b : defaultValue);

        /// <inheritdoc />
        public ValueTask<int> GetIntAsync(Guid workspaceId, string table, string section, string variable, int defaultValue = 0, CancellationToken ct = default) =>
            ValueTask.FromResult(this._entries.TryGetValue((workspaceId, table.Trim().ToLowerInvariant(), section.Trim().ToLowerInvariant(), variable.Trim().ToLowerInvariant()), out string? raw) && int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out int v) ? v : defaultValue);

        /// <inheritdoc />
        public ValueTask<long> GetLongAsync(Guid workspaceId, string table, string section, string variable, long defaultValue = 0, CancellationToken ct = default) =>
            ValueTask.FromResult(this._entries.TryGetValue((workspaceId, table.Trim().ToLowerInvariant(), section.Trim().ToLowerInvariant(), variable.Trim().ToLowerInvariant()), out string? raw) && long.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out long v) ? v : defaultValue);

        /// <inheritdoc />
        public ValueTask<float> GetFloatAsync(Guid workspaceId, string table, string section, string variable, float defaultValue = 0, CancellationToken ct = default) =>
            ValueTask.FromResult(this._entries.TryGetValue((workspaceId, table.Trim().ToLowerInvariant(), section.Trim().ToLowerInvariant(), variable.Trim().ToLowerInvariant()), out string? raw) && float.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out float v) ? v : defaultValue);

        /// <inheritdoc />
        public ValueTask<double> GetDoubleAsync(Guid workspaceId, string table, string section, string variable, double defaultValue = 0, CancellationToken ct = default) =>
            ValueTask.FromResult(this._entries.TryGetValue((workspaceId, table.Trim().ToLowerInvariant(), section.Trim().ToLowerInvariant(), variable.Trim().ToLowerInvariant()), out string? raw) && double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out double v) ? v : defaultValue);

        /// <inheritdoc />
        public ValueTask SetAsync<T>(Guid workspaceId, string table, string section, string variable, T value, CancellationToken ct = default)
        {
            this._entries[(workspaceId, table.Trim().ToLowerInvariant(), section.Trim().ToLowerInvariant(), variable.Trim().ToLowerInvariant())] = Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty;
            return ValueTask.CompletedTask;
        }

        /// <inheritdoc />
        public ValueTask<long> IncrementLongAsync(Guid workspaceId, string table, string section, string variable, long delta = 1, CancellationToken ct = default) => ValueTask.FromResult(delta);

        /// <inheritdoc />
        public ValueTask<bool> DeleteAsync(Guid workspaceId, string table, string section, string variable, CancellationToken ct = default) =>
            ValueTask.FromResult(this._entries.TryRemove((workspaceId, table.Trim().ToLowerInvariant(), section.Trim().ToLowerInvariant(), variable.Trim().ToLowerInvariant()), out _));

        /// <inheritdoc />
        public ValueTask<IReadOnlyList<string>> GetKeysAsync(Guid workspaceId, string table, string section, CancellationToken ct = default) =>
            ValueTask.FromResult<IReadOnlyList<string>>([.. this._entries.Keys.Where(k => k.WorkspaceId == workspaceId && k.Table.Equals(table.Trim(), StringComparison.InvariantCultureIgnoreCase) && k.Section.Equals(section.Trim(), StringComparison.InvariantCultureIgnoreCase)).Select(static k => k.Variable)]);

        /// <inheritdoc />
        public ValueTask<IReadOnlyList<WorkspaceKeyValueItem>> ListEntriesAsync(Guid workspaceId, string? tableName = null, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<WorkspaceKeyValueItem>>([.. this._entries.Where(kv => kv.Key.WorkspaceId == workspaceId).Select(static kv => new WorkspaceKeyValueItem(kv.Key.Table, kv.Key.Section, kv.Key.Variable, kv.Value))]);
    }

    /// <summary>In-memory <see cref="ISongRequestService"/> stub.</summary>
    private sealed class StubSongRequestService : ISongRequestService
    {
        /// <summary>Gets or sets the currently playing song.</summary>
        public WorkspaceSongQueueItem? CurrentSong { get; set; }

        /// <summary>Gets queued songs.</summary>
        public List<WorkspaceSongQueueItem> Queue { get; } = [];

        /// <summary>Gets backup playlist items.</summary>
        public List<WorkspaceSongBackupItem> BackupItems { get; } = [];

        /// <summary>Gets blocklist entries.</summary>
        public List<WorkspaceSongBlocklistEntry> Blocklist { get; } = [];

        /// <summary>Gets or sets workspace settings.</summary>
        public WorkspaceSongRequestSettings Settings { get; set; } = new();

        /// <summary>Gets or sets failure reason for next song request.</summary>
        public string? NextRequestFailure { get; set; }

        /// <summary>Gets or sets whether requesting a song throws.</summary>
        public bool ThrowOnRequest { get; set; }

        /// <summary>Gets or sets whether adding a backup item throws.</summary>
        public bool ThrowOnAddBackup { get; set; }

        /// <inheritdoc />
        public ValueTask<SongRequestResult> RequestSongAsync(SongRequestSubmission request, CancellationToken cancellationToken = default)
        {
            if (this.ThrowOnRequest)
            {
                throw new InvalidOperationException("Service unavailable.");
            }

            if (!string.IsNullOrWhiteSpace(this.NextRequestFailure))
            {
                return ValueTask.FromResult(new SongRequestResult(false, FailureReason: this.NextRequestFailure));
            }

            WorkspaceSongQueueItem item = new()
            {
                Id = Guid.CreateVersion7(),
                WorkspaceId = request.WorkspaceId,
                VideoId = request.Input,
                Title = $"Song {request.Input}",
                ChannelId = "ch-ok",
                ChannelTitle = "OkChannel",
                DurationSeconds = 180,
                RequesterDisplayName = request.DisplayName,
                RequesterPlatformId = request.PlatformId,
                Position = this.Queue.Count + 1,
                Status = SongQueueItemStatus.Queued,
            };
            this.Queue.Add(item);
            return ValueTask.FromResult(new SongRequestResult(true, item, QueuePosition: item.Position));
        }

        /// <inheritdoc />
        public ValueTask<WrongSongResult> RemoveLastViewerRequestAsync(Guid workspaceId, string platformId, string platformUserId, Guid? viewerProfileId = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc />
        public ValueTask<VoteSkipResult> VoteSkipAsync(Guid workspaceId, string platformId, string platformUserId, Guid? viewerProfileId = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc />
        public ValueTask<WorkspaceSongQueueItem?> AdvanceAsync(Guid workspaceId, CancellationToken cancellationToken = default)
        {
            if (this.Queue.Count == 0)
            {
                this.CurrentSong = null;
                return ValueTask.FromResult<WorkspaceSongQueueItem?>(null);
            }

            this.CurrentSong = this.Queue[0];
            this.Queue.RemoveAt(0);
            return ValueTask.FromResult<WorkspaceSongQueueItem?>(this.CurrentSong);
        }

        /// <inheritdoc />
        public ValueTask<WorkspaceSongQueueItem?> SkipCurrentAsync(Guid workspaceId, CancellationToken cancellationToken = default) => this.AdvanceAsync(workspaceId, cancellationToken);

        /// <inheritdoc />
        public ValueTask<WorkspaceSongQueueItem?> GetCurrentSongAsync(Guid workspaceId, CancellationToken cancellationToken = default) => ValueTask.FromResult(this.CurrentSong);

        /// <inheritdoc />
        public ValueTask<SongQueueSnapshot> GetQueueAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(new SongQueueSnapshot(this.CurrentSong, [.. this.Queue]));

        /// <inheritdoc />
        public ValueTask<WorkspaceSongQueueItem?> PromoteItemAsync(Guid workspaceId, Guid itemId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this.Queue.FirstOrDefault(i => i.Id == itemId));

        /// <inheritdoc />
        public ValueTask<bool> RemoveItemAsync(Guid workspaceId, Guid itemId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this.Queue.RemoveAll(i => i.Id == itemId) > 0);

        /// <inheritdoc />
        public ValueTask<WorkspaceSongBlocklistEntry> BlockVideoAsync(Guid workspaceId, string videoInput, string? reason = null, CancellationToken cancellationToken = default)
        {
            WorkspaceSongBlocklistEntry entry = new() { Id = Guid.CreateVersion7(), WorkspaceId = workspaceId, EntryType = SongBlocklistEntryType.VideoId, TargetId = videoInput, Reason = reason };
            this.Blocklist.Add(entry);
            return ValueTask.FromResult(entry);
        }

        /// <inheritdoc />
        public ValueTask<WorkspaceSongBlocklistEntry> BlockChannelAsync(Guid workspaceId, string channelId, string? reason = null, CancellationToken cancellationToken = default)
        {
            WorkspaceSongBlocklistEntry entry = new() { Id = Guid.CreateVersion7(), WorkspaceId = workspaceId, EntryType = SongBlocklistEntryType.ChannelId, TargetId = channelId, Reason = reason };
            this.Blocklist.Add(entry);
            return ValueTask.FromResult(entry);
        }

        /// <inheritdoc />
        public ValueTask<WorkspaceSongBackupItem> AddBackupItemAsync(Guid workspaceId, string trackInput, CancellationToken cancellationToken = default)
        {
            if (this.ThrowOnAddBackup)
            {
                throw new InvalidOperationException("Invalid backup track.");
            }

            WorkspaceSongBackupItem item = new() { Id = Guid.CreateVersion7(), WorkspaceId = workspaceId, VideoId = trackInput, Title = $"Backup {trackInput}", DurationSeconds = 120, SortOrder = this.BackupItems.Count + 1 };
            this.BackupItems.Add(item);
            return ValueTask.FromResult(item);
        }

        /// <inheritdoc />
        public ValueTask<bool> RemoveBackupItemAsync(Guid workspaceId, Guid backupItemId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this.BackupItems.RemoveAll(i => i.Id == backupItemId) > 0);

        /// <inheritdoc />
        public ValueTask<IReadOnlyList<WorkspaceSongBackupItem>> ListBackupItemsAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<WorkspaceSongBackupItem>>([.. this.BackupItems]);

        /// <inheritdoc />
        public ValueTask<IReadOnlyList<WorkspaceSongBlocklistEntry>> ListBlocklistAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<WorkspaceSongBlocklistEntry>>([.. this.Blocklist]);

        /// <inheritdoc />
        public ValueTask<bool> RemoveBlocklistEntryAsync(Guid workspaceId, Guid entryId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this.Blocklist.RemoveAll(e => e.Id == entryId) > 0);

        /// <inheritdoc />
        public ValueTask<WorkspaceSongRequestSettings> GetSettingsAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this.Settings);

        /// <inheritdoc />
        public ValueTask<WorkspaceSongRequestSettings> UpdateSettingsAsync(WorkspaceSongRequestSettings settings, CancellationToken cancellationToken = default)
        {
            this.Settings = settings;
            return ValueTask.FromResult(settings);
        }
    }

    #endregion
}
