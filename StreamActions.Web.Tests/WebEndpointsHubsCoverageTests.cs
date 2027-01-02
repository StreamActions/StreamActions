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

using FluentAssertions;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Connections.Client;
using Microsoft.AspNetCore.Http.Connections.Features;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Primitives;
using Microsoft.Extensions.Time.Testing;
using StreamActions.Core.Auth;
using StreamActions.Core.Engagement;
using StreamActions.Core.Entities.Auth;
using StreamActions.Core.Entities.Configuration;
using StreamActions.Core.Entities.Features;
using StreamActions.Core.Entities.Platforms;
using StreamActions.Core.Entities.Workspaces;
using StreamActions.Core.Events;
using StreamActions.Core.Overlays;
using StreamActions.Core.Plugins;
using StreamActions.Core.Polls;
using StreamActions.Core.Queues;
using StreamActions.Core.Raffles;
using StreamActions.Core.Security;
using StreamActions.Core.SongRequests;
using StreamActions.Core.Timers;
using StreamActions.Core.Triggers;
using StreamActions.Core.Workspaces;
using StreamActions.Web.Cluster;
using StreamActions.Web.Endpoints;
using StreamActions.Web.Hubs;
using StreamActions.Web.Overlays;
using StreamActions.Web.Portal;
using StreamActions.Web.Security;
using StreamActions.Web.Services;
using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Threading.RateLimiting;
using Xunit;
using XunitTestContext = Xunit.TestContext;

namespace StreamActions.Web.Tests;

/// <summary>
/// Deterministic offline unit and loopback Kestrel integration tests covering
/// <see cref="OverlayAlertDispatcher"/>, <see cref="OverlayHub"/>,
/// <see cref="UiPreferenceEndpoints"/>, <see cref="OverlayCupEndpoints"/>,
/// <see cref="OverlayEndpoints"/>, <see cref="AuthEndpoints"/>, <see cref="MfaEndpoints"/>,
/// <see cref="RevalidatingPanelAuthenticationStateProvider"/>, <see cref="PanelUserIdentityStore"/>,
/// overlay DTO records, and portal/cluster default helpers.
/// </summary>
public sealed class WebEndpointsHubsCoverageTests
{
    /// <summary>
    /// Shared test workspace permission list enabling overlay read, edit, CSS, and panic actions.
    /// </summary>
    private static readonly string[] _allOverlayPermissions =
    [
        BuiltInPermissionKeys.FeatureOverlays,
        BuiltInPermissionKeys.FeatureOverlaysCustomCss,
        BuiltInPermissionKeys.FeatureOverlaysExternalFonts,
        BuiltInPermissionKeys.UiOverlaysView,
        BuiltInPermissionKeys.UiOverlaysEdit,
        BuiltInPermissionKeys.UiOverlaysCss,
        BuiltInPermissionKeys.UiOverlaysPanic,
    ];

    /// <summary>
    /// Shared test fixed timestamp for deterministic assertions.
    /// </summary>
    private static readonly DateTimeOffset _fixedNow = new(2026, 6, 15, 12, 0, 0, TimeSpan.Zero);

    #region OverlayAlertDispatcher

    /// <summary>
    /// Verifies that <see cref="OverlayAlertDispatcher"/> rejects a <see langword="null"/> hub context.
    /// </summary>
    [Fact]
    [Trait("Member", "OverlayAlertDispatcher")]
    public void OverlayAlertDispatcher_WhenHubContextIsNull_ThrowsArgumentNullException()
    {
        Action act = () => _ = new OverlayAlertDispatcher(hubContext: null!);
        _ = act.Should().Throw<ArgumentNullException>().WithParameterName("hubContext");
    }

    /// <summary>
    /// Verifies alert, text-alert, and sound dispatches validate inputs, clamp values,
    /// sanitize inline CSS, and publish cluster events with origin attribution.
    /// </summary>
    [Fact]
    [Trait("Member", "DispatchAlertAsync")]
    public async Task DispatchAlertAsync_WhenInvokedAcrossBranches_ValidatesSanitizesAndPublishes()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        Guid workspaceId = Guid.CreateVersion7();
        RecordingOverlayHubContext hubContext = new();
        RecordingEventBus eventBus = new();
        StubNodeTopology topology = new("web-node-1", NodeMode.Web, 0, 2);

        OverlayAlertDispatcher dispatcher = new(hubContext, new OverlayCssSanitizer(), eventBus, topology);

        Func<Task> emptyWs = async () => await dispatcher.DispatchAlertAsync(Guid.Empty, "file.png", cancellationToken: ct).ConfigureAwait(false);
        _ = await emptyWs.Should().ThrowAsync<ArgumentException>().WithParameterName("workspaceId");

        using CancellationTokenSource canceled = new();
        await canceled.CancelAsync();
        Func<Task> canceledAct = async () => await dispatcher.DispatchAlertAsync(workspaceId, "file.png", cancellationToken: canceled.Token).ConfigureAwait(false);
        _ = await canceledAct.Should().ThrowAsync<OperationCanceledException>();

        await dispatcher.DispatchAlertAsync(
            workspaceId,
            "cheer.webm",
            durationSeconds: -2d,
            volume: 5d,
            css: ".alert { color: red; }",
            message: "Big cheer!",
            cancellationToken: ct);

        await dispatcher.DispatchAlertAsync(
            workspaceId,
            "empty-css.webm",
            durationSeconds: 3d,
            volume: -1d,
            css: "@import url('https://evil.example/x.css');",
            message: null,
            cancellationToken: ct);

        await dispatcher.DispatchAlertAsync(workspaceId, "no-css.webm", cancellationToken: ct);

        _ = hubContext.Alerts.Should().HaveCount(3);
        _ = hubContext.Alerts[0].GroupName.Should().Be(OverlayHub.WorkspaceGroupName(workspaceId));
        _ = hubContext.Alerts[0].Payload.DurationSeconds.Should().Be(0.1d);
        _ = hubContext.Alerts[0].Payload.Volume.Should().Be(1d);
        _ = hubContext.Alerts[0].Payload.Css.Should().NotBeNullOrWhiteSpace();
        _ = hubContext.Alerts[1].Payload.Volume.Should().Be(0d);
        _ = hubContext.Alerts[1].Payload.Css.Should().BeNull();
        _ = hubContext.Alerts[2].Payload.Css.Should().BeNull();

        _ = eventBus.PublishedEvents.Should().HaveCount(3);
        ClusterOverlayAlertDispatchEvent firstEvent = eventBus.PublishedEvents[0].Should().BeOfType<ClusterOverlayAlertDispatchEvent>().Subject;
        _ = firstEvent.Kind.Should().Be("alert");
        _ = firstEvent.OriginInstanceId.Should().Be("web-node-1");

        OverlayAlertDispatcher localOnly = new(hubContext);
        await localOnly.DispatchAlertAsync(workspaceId, "local.webm", cancellationToken: ct);
        _ = hubContext.Alerts.Should().HaveCount(4);
        _ = eventBus.PublishedEvents.Should().HaveCount(3);

        OverlayAlertDispatcher fallbackOrigin = new(hubContext, eventBus: eventBus, nodeTopology: null);
        await fallbackOrigin.DispatchAlertAsync(workspaceId, "fallback.webm", cancellationToken: ct);
        ClusterOverlayAlertDispatchEvent fallbackEvent = eventBus.PublishedEvents[3].Should().BeOfType<ClusterOverlayAlertDispatchEvent>().Subject;
        _ = fallbackEvent.OriginInstanceId.Should().Be(Environment.MachineName);
    }

    /// <summary>
    /// Verifies <see cref="OverlayAlertDispatcher.DispatchAlertTextAsync"/> validation, sanitization, and event bus branches.
    /// </summary>
    [Fact]
    [Trait("Member", "DispatchAlertTextAsync")]
    public async Task DispatchAlertTextAsync_WhenInvokedAcrossBranches_ValidatesSanitizesAndPublishes()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        Guid workspaceId = Guid.CreateVersion7();
        RecordingOverlayHubContext hubContext = new();
        RecordingEventBus eventBus = new();
        StubNodeTopology topology = new("web-node-2", NodeMode.Web, 1, 2);

        OverlayAlertDispatcher dispatcher = new(hubContext, eventBus: eventBus, nodeTopology: topology);

        Func<Task> emptyWs = async () => await dispatcher.DispatchAlertTextAsync(Guid.Empty, "Hello", cancellationToken: ct).ConfigureAwait(false);
        _ = await emptyWs.Should().ThrowAsync<ArgumentException>().WithParameterName("workspaceId");

        Func<Task> blankMsg = async () => await dispatcher.DispatchAlertTextAsync(workspaceId, "   ", cancellationToken: ct).ConfigureAwait(false);
        _ = await blankMsg.Should().ThrowAsync<ArgumentException>().WithParameterName("message");

        using CancellationTokenSource canceled = new();
        await canceled.CancelAsync();
        Func<Task> canceledAct = async () => await dispatcher.DispatchAlertTextAsync(workspaceId, "Hi", cancellationToken: canceled.Token).ConfigureAwait(false);
        _ = await canceledAct.Should().ThrowAsync<OperationCanceledException>();

        await dispatcher.DispatchAlertTextAsync(workspaceId, "Welcome!", durationSeconds: 0d, css: "div { color: blue; }", cancellationToken: ct);
        await dispatcher.DispatchAlertTextAsync(workspaceId, "Sanitized", durationSeconds: 4d, css: "@import url('https://bad.example/a.css');", cancellationToken: ct);
        await dispatcher.DispatchAlertTextAsync(workspaceId, "Plain", cancellationToken: ct);

        _ = hubContext.TextAlerts.Should().HaveCount(3);
        _ = hubContext.TextAlerts[0].Payload.DurationSeconds.Should().Be(0.1d);
        _ = hubContext.TextAlerts[0].Payload.Css.Should().NotBeNullOrWhiteSpace();
        _ = hubContext.TextAlerts[1].Payload.Css.Should().BeNull();
        _ = hubContext.TextAlerts[2].Payload.Css.Should().BeNull();
        _ = eventBus.PublishedEvents.Should().HaveCount(3);
        _ = eventBus.PublishedEvents[0].Should().BeOfType<ClusterOverlayAlertDispatchEvent>().Which.Kind.Should().Be("alert_text");

        OverlayAlertDispatcher noBus = new(hubContext);
        await noBus.DispatchAlertTextAsync(workspaceId, "LocalOnly", cancellationToken: ct);
        _ = hubContext.TextAlerts.Should().HaveCount(4);
        _ = eventBus.PublishedEvents.Should().HaveCount(3);

        OverlayAlertDispatcher noTopology = new(hubContext, eventBus: eventBus);
        await noTopology.DispatchAlertTextAsync(workspaceId, "DefaultOrigin", cancellationToken: ct);
        _ = eventBus.PublishedEvents[3].Should().BeOfType<ClusterOverlayAlertDispatchEvent>().Which.OriginInstanceId.Should().Be(Environment.MachineName);
    }

    /// <summary>
    /// Verifies <see cref="OverlayAlertDispatcher.DispatchSoundAsync"/> validation, volume clamping, and event bus branches.
    /// </summary>
    [Fact]
    [Trait("Member", "DispatchSoundAsync")]
    public async Task DispatchSoundAsync_WhenInvokedAcrossBranches_ValidatesClampsAndPublishes()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        Guid workspaceId = Guid.CreateVersion7();
        RecordingOverlayHubContext hubContext = new();
        RecordingEventBus eventBus = new();
        StubNodeTopology topology = new("web-node-3", NodeMode.Web, 0, 1);

        OverlayAlertDispatcher dispatcher = new(hubContext, eventBus: eventBus, nodeTopology: topology);

        Func<Task> emptyWs = async () => await dispatcher.DispatchSoundAsync(Guid.Empty, "airhorn", cancellationToken: ct).ConfigureAwait(false);
        _ = await emptyWs.Should().ThrowAsync<ArgumentException>().WithParameterName("workspaceId");

        Func<Task> blankHook = async () => await dispatcher.DispatchSoundAsync(workspaceId, "  ", cancellationToken: ct).ConfigureAwait(false);
        _ = await blankHook.Should().ThrowAsync<ArgumentException>().WithParameterName("hook");

        using CancellationTokenSource canceled = new();
        await canceled.CancelAsync();
        Func<Task> canceledAct = async () => await dispatcher.DispatchSoundAsync(workspaceId, "ding", cancellationToken: canceled.Token).ConfigureAwait(false);
        _ = await canceledAct.Should().ThrowAsync<OperationCanceledException>();

        await dispatcher.DispatchSoundAsync(workspaceId, "loud", volume: 2.5d, cancellationToken: ct);
        await dispatcher.DispatchSoundAsync(workspaceId, "quiet", volume: -0.5d, cancellationToken: ct);

        _ = hubContext.Sounds.Should().HaveCount(2);
        _ = hubContext.Sounds[0].Payload.Volume.Should().Be(1d);
        _ = hubContext.Sounds[1].Payload.Volume.Should().Be(0d);
        _ = eventBus.PublishedEvents.Should().HaveCount(2);
        _ = eventBus.PublishedEvents[0].Should().BeOfType<ClusterOverlayAlertDispatchEvent>().Which.Kind.Should().Be("sound");

        OverlayAlertDispatcher noBus = new(hubContext);
        await noBus.DispatchSoundAsync(workspaceId, "local-hook", cancellationToken: ct);
        _ = hubContext.Sounds.Should().HaveCount(3);
        _ = eventBus.PublishedEvents.Should().HaveCount(2);

        OverlayAlertDispatcher noTopology = new(hubContext, eventBus: eventBus);
        await noTopology.DispatchSoundAsync(workspaceId, "default-origin", cancellationToken: ct);
        _ = eventBus.PublishedEvents[2].Should().BeOfType<ClusterOverlayAlertDispatchEvent>().Which.OriginInstanceId.Should().Be(Environment.MachineName);
    }

    #endregion

    #region OverlayHub

    /// <summary>
    /// Verifies <see cref="OverlayHub"/> constructor guards, authorization branches, snapshot hydration,
    /// visibility reporting, alert completion acknowledgement, and disconnect cleanup.
    /// </summary>
    [Fact]
    [Trait("Member", "JoinOverlayAsync")]
    public async Task OverlayHub_WhenCalledAcrossAuthPresenceAndErrorBranches_EnforcesSecurityAndCleansUp()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        FakeTimeProvider fakeTime = new(_fixedNow);
        IDataProtectionProvider dp = DataProtectionProvider.Create("sa-web-cov-hub");
        OverlaySessionCookieService cookieService = new(dp, fakeTime);
        RecordingPresenceTracker tracker = new();

        Action nullSp = () => _ = new OverlayHub(null!, tracker, cookieService);
        Action nullTracker = () => _ = new OverlayHub(new ServiceCollection().BuildServiceProvider(), null!, cookieService);
        Action nullCookie = () => _ = new OverlayHub(new ServiceCollection().BuildServiceProvider(), tracker, null!);
        _ = nullSp.Should().Throw<ArgumentNullException>().WithParameterName("serviceProvider");
        _ = nullTracker.Should().Throw<ArgumentNullException>().WithParameterName("presenceTracker");
        _ = nullCookie.Should().Throw<ArgumentNullException>().WithParameterName("sessionCookieService");

        Guid workspaceId = Guid.CreateVersion7();
        Guid otherWorkspaceId = Guid.CreateVersion7();
        Guid overlayId = Guid.CreateVersion7();
        Guid tokenId = Guid.CreateVersion7();

        Workspace workspace = new()
        {
            Id = workspaceId,
            OwnerUserId = Guid.CreateVersion7(),
            Name = "Hub WS",
            Slug = "hub-ws",
            PrimaryPlatformId = "twitch",
        };
        WorkspaceOverlay overlay = new()
        {
            Id = overlayId,
            WorkspaceId = workspaceId,
            Name = "Main Overlay",
            Slug = "main",
            DefinitionJson = OverlayJson.SerializeDefinition(new OverlayDefinitionDocument()),
            Revision = 1,
        };

        StubWorkspaceOverlayService overlayService = new([overlay]);
        StubWorkspaceStore workspaceStore = new([workspace]);
        StubVerifierTokenService tokenService = new();
        StubAnnouncementQueueService queueService = new();

        ServiceCollection services = new();
        _ = services.AddSingleton<IWorkspaceOverlayService>(overlayService);
        _ = services.AddSingleton<IWorkspaceStore>(workspaceStore);
        _ = services.AddSingleton<IVerifierTokenService>(tokenService);
        _ = services.AddSingleton<IAnnouncementQueueService>(queueService);
        await using ServiceProvider sp = services.BuildServiceProvider();

        ServiceCollection noTokenServices = new();
        _ = noTokenServices.AddSingleton<IWorkspaceOverlayService>(overlayService);
        _ = noTokenServices.AddSingleton<IWorkspaceStore>(workspaceStore);
        await using ServiceProvider spNoToken = noTokenServices.BuildServiceProvider();

        using OverlayHub noTokenHub = CreateOverlayHub(spNoToken, tracker, cookieService, "conn-no-token", ct);
        Func<Task> emptyOverlay = async () => await noTokenHub.JoinOverlayAsync(Guid.Empty).ConfigureAwait(false);
        _ = await emptyOverlay.Should().ThrowAsync<HubException>().WithMessage("*Invalid overlay*");

        Func<Task> missingOverlay = async () => await noTokenHub.JoinOverlayAsync(Guid.CreateVersion7()).ConfigureAwait(false);
        _ = await missingOverlay.Should().ThrowAsync<HubException>().WithMessage("*not found*");

        Func<Task> missingTokenService = async () => await noTokenHub.JoinOverlayAsync(overlayId, "raw-tok").ConfigureAwait(false);
        _ = await missingTokenService.Should().ThrowAsync<HubException>().WithMessage("*unavailable*");

        Func<Task> noCreds = async () => await noTokenHub.JoinOverlayAsync(overlayId).ConfigureAwait(false);
        _ = await noCreds.Should().ThrowAsync<HubException>().WithMessage("*required*");

        using OverlayHub tokenHub = CreateOverlayHub(sp, tracker, cookieService, "conn-token", ct);
        tokenService.NextResult = new VerifierTokenValidationResult(VerifierTokenValidationStatus.MissingOrInvalid, ErrorMessage: "Custom fail");
        Func<Task> invalidCustom = async () => await tokenHub.JoinOverlayAsync(overlayId, "bad-1").ConfigureAwait(false);
        _ = await invalidCustom.Should().ThrowAsync<HubException>().WithMessage("Custom fail");

        tokenService.NextResult = new VerifierTokenValidationResult(VerifierTokenValidationStatus.MissingOrInvalid, ErrorMessage: null);
        Func<Task> invalidDefault = async () => await tokenHub.JoinOverlayAsync(overlayId, "bad-2").ConfigureAwait(false);
        _ = await invalidDefault.Should().ThrowAsync<HubException>().WithMessage("*Invalid or unauthorized*");

        // Cookie with mismatched workspace fails JoinOverlayAsync and GetOverlaySnapshotAsync.
        (string wrongWsCookie, _) = cookieService.CreateSessionCookie(overlayId, otherWorkspaceId, tokenId);
        DefaultHttpContext wrongWsHttp = new();
        wrongWsHttp.Request.Headers.Cookie = $"{OverlaySessionCookieService.CookieName}={wrongWsCookie}";
        using OverlayHub wrongWsHub = CreateOverlayHub(sp, tracker, cookieService, "conn-wrong-ws", ct, wrongWsHttp);
        Func<Task> wrongWsJoin = async () => await wrongWsHub.JoinOverlayAsync(overlayId).ConfigureAwait(false);
        _ = await wrongWsJoin.Should().ThrowAsync<HubException>().WithMessage("*required*");
        Func<Task> wrongWsSnap = async () => await wrongWsHub.GetOverlaySnapshotAsync(overlayId).ConfigureAwait(false);
        _ = await wrongWsSnap.Should().ThrowAsync<HubException>().WithMessage("*not authenticated*");

        // Valid cookie authorizes both JoinOverlayAsync and GetOverlaySnapshotAsync directly.
        (string validCookie, _) = cookieService.CreateSessionCookie(overlayId, workspaceId, tokenId);
        DefaultHttpContext validHttp = new();
        validHttp.Request.Headers.Cookie = $"{OverlaySessionCookieService.CookieName}={validCookie}";
        using OverlayHub cookieHub = CreateOverlayHub(sp, tracker, cookieService, "conn-cookie", ct, validHttp);

        OverlaySnapshotDto directSnap = await cookieHub.GetOverlaySnapshotAsync(overlayId);
        _ = directSnap.OverlayId.Should().Be(overlayId);

        OverlaySnapshotDto joinedSnap = await cookieHub.JoinOverlayAsync(overlayId);
        _ = joinedSnap.WorkspaceId.Should().Be(workspaceId);

        OverlaySnapshotDto alreadyJoinedSnap = await cookieHub.GetOverlaySnapshotAsync(overlayId);
        _ = alreadyJoinedSnap.OverlayId.Should().Be(overlayId);

        Func<Task> snapEmpty = async () => await cookieHub.GetOverlaySnapshotAsync(Guid.Empty).ConfigureAwait(false);
        _ = await snapEmpty.Should().ThrowAsync<HubException>().WithMessage("*Invalid overlay*");
        Func<Task> snapMissing = async () => await cookieHub.GetOverlaySnapshotAsync(Guid.CreateVersion7()).ConfigureAwait(false);
        _ = await snapMissing.Should().ThrowAsync<HubException>().WithMessage("*not found*");

        // Visibility and ack guards on unjoined connection.
        Func<Task> visUnjoined = async () => await tokenHub.ReportVisibilityAsync(overlayId, isVisible: true, isProgramActive: true).ConfigureAwait(false);
        _ = await visUnjoined.Should().ThrowAsync<HubException>();
        Func<Task> ackUnjoined = async () => await tokenHub.AcknowledgeAlertCompletedAsync(overlayId, Guid.CreateVersion7()).ConfigureAwait(false);
        _ = await ackUnjoined.Should().ThrowAsync<HubException>();

        // Joined connection missing workspace item still fails closed.
        using OverlayHub partialItemsHub = CreateOverlayHub(sp, tracker, cookieService, "conn-partial", ct);
        partialItemsHub.Context.Items["StreamActions.OverlayHub.OverlayId"] = overlayId;
        Func<Task> ackMissingWs = async () => await partialItemsHub.AcknowledgeAlertCompletedAsync(overlayId, Guid.CreateVersion7()).ConfigureAwait(false);
        _ = await ackMissingWs.Should().ThrowAsync<HubException>();

        // Empty itemId returns false; non-empty delegates to queue service.
        await cookieHub.ReportVisibilityAsync(overlayId, isVisible: false, isProgramActive: false);
        _ = tracker.VisibilityUpdates.Should().ContainSingle();
        _ = (await cookieHub.AcknowledgeAlertCompletedAsync(overlayId, Guid.Empty)).Should().BeFalse();

        queueService.AcknowledgeResult = true;
        _ = (await cookieHub.AcknowledgeAlertCompletedAsync(overlayId, Guid.CreateVersion7())).Should().BeTrue();

        // Missing queue service returns false cleanly.
        using OverlayHub noQueueHub = CreateOverlayHub(spNoToken, tracker, cookieService, "conn-no-queue", ct, validHttp);
        _ = await noQueueHub.JoinOverlayAsync(overlayId);
        _ = (await noQueueHub.AcknowledgeAlertCompletedAsync(overlayId, Guid.CreateVersion7())).Should().BeFalse();

        // Disconnect unregisters connection.
        await cookieHub.OnDisconnectedAsync(exception: new InvalidOperationException("closed"));
        _ = tracker.UnregisteredConnections.Should().Contain("conn-cookie");
    }

    #endregion

    #region OverlayPresenceAndClusterDefaults

    /// <summary>
    /// Verifies default interface implementations on <see cref="IOverlayPresenceTracker.GetTotalVisibleRendererCount"/>
    /// and <see cref="IClusterHubConnectionConfigurator.ConfigureForPeerHub"/>.
    /// </summary>
    [Fact]
    [Trait("Member", "GetTotalVisibleRendererCount")]
    public void InterfaceDefaults_WhenInvokedThroughInterface_ReturnZeroAndDelegateConfigure()
    {
        IOverlayPresenceTracker tracker = new MinimalPresenceTracker();
        _ = tracker.GetTotalVisibleRendererCount().Should().Be(0);

        RecordingConnectionConfigurator configurator = new();
        IClusterHubConnectionConfigurator iface = configurator;
        HttpConnectionOptions options = new();
        iface.ConfigureForPeerHub(new Uri("https://peer.local/hubs/cluster"), options);
        _ = configurator.LastOptions.Should().BeSameAs(options);
    }

    #endregion

    #region OverlayDtoModelsAndFormatting

    /// <summary>
    /// Verifies all overlay DTO records preserve their property values across instantiation and equality checks.
    /// </summary>
    [Fact]
    [Trait("Member", "OverlayDtoModels")]
    public void OverlayDtoModels_WhenConstructed_ExposeAllProjectedProperties()
    {
        Guid wsId = Guid.CreateVersion7();
        Guid overlayId = Guid.CreateVersion7();
        Guid compId = Guid.CreateVersion7();
        Guid id = Guid.CreateVersion7();

        OverlayCountdownTimerDto timer = new(id, "Subathon", "subathon", CountdownTimerRunStatus.Running, 120, "00:02:00", "2m left", _fixedNow.AddMinutes(2));
        OverlayCounterDto counter = new(id, "deaths", CounterScopeMode.PerGame, "Elden Ring", 7);
        OverlayPollOptionDto pollOption = new(id, 1, "Yes", 12, 75.0d);
        OverlayPollSnapshotDto poll = new(id, "Play Next?", "play-next", true, EngagementInstanceStatus.Open, PollDisplayType.DonutChart, PollResultsVisibility.Live, true, true, true, 16, _fixedNow.AddMinutes(5), null, [pollOption]);
        OverlayViewerQueueEntryDto queueEntry = new(1, "ViewerOne");
        OverlayViewerQueueSnapshotDto queue = new(id, "Main Queue", "main-queue", true, EngagementInstanceStatus.Open, 1, [queueEntry]);
        OverlayRaffleSnapshotDto raffle = new(id, "Giveaway", "giveaway", true, EngagementInstanceStatus.Open, "!join", 42, "Winner");
        OverlayNowPlayingDto nowPlaying = new(id, "Track", "Artist", "DJ", 185, 3);
        OverlayAlertDispatchDto alert = new(id, wsId, "alert.webm", 5d, 0.8d, ".a{}", "Hi", "cheer", "Fan", 100m, true);
        OverlayAlertTextDispatchDto textAlert = new(id, wsId, "Banner", 4d, ".b{}", true);
        OverlaySoundDispatchDto sound = new(id, wsId, "horn", 0.5d, true);

        Dictionary<Guid, string> scopedCss = new() { [compId] = ".x{}" };
        OverlaySnapshotDto snapshot = new(
            overlayId,
            wsId,
            "Studio",
            "studio",
            1920,
            1080,
            OverlayScalingMode.ProportionalFit,
            3,
            "en-US",
            "ltr",
            "UTC",
            ".canvas{}",
            scopedCss,
            ["https://fonts.googleapis.com/css2?family=Inter"],
            new OverlayDefinitionDocument(),
            [timer],
            [counter],
            [poll],
            [queue],
            [raffle],
            nowPlaying,
            []);

        _ = snapshot.Should().BeEquivalentTo(new
        {
            OverlayId = overlayId,
            WorkspaceId = wsId,
            Name = "Studio",
            Slug = "studio",
            Width = 1920,
            Height = 1080,
            ScalingMode = OverlayScalingMode.ProportionalFit,
            Revision = 3,
            BotCulture = "en-US",
            Direction = "ltr",
            TimeZoneId = "UTC",
            SanitizedCanvasCss = ".canvas{}",
            NowPlaying = nowPlaying,
        });
        _ = alert.IsTest.Should().BeTrue();
        _ = alert.Amount.Should().Be(100m);
        _ = alert.EventCategory.Should().Be("cheer");
        _ = alert.ActorDisplayName.Should().Be("Fan");
        _ = textAlert.Message.Should().Be("Banner");
        _ = sound.Hook.Should().Be("horn");
        _ = queue.Entries.Should().ContainSingle().Which.DisplayName.Should().Be("ViewerOne");
        _ = raffle.LatestWinnerDisplayName.Should().Be("Winner");
        _ = poll.Options.Should().ContainSingle().Which.VotePercent.Should().Be(75.0d);
        _ = timer.FormattedRemaining.Should().Be("00:02:00");
        _ = counter.GameCategory.Should().Be("Elden Ring");
    }

    /// <summary>
    /// Verifies <see cref="PortalPlatformFormatting.FormatDisplayName"/> handles known, custom, and empty platform keys.
    /// </summary>
    [Theory]
    [Trait("Member", "FormatDisplayName")]
    [InlineData(null, "")]
    [InlineData("   ", "")]
    [InlineData("twitch", "Twitch")]
    [InlineData(" TWITCH ", "Twitch")]
    [InlineData("kick", "Kick")]
    [InlineData("youtube", "YouTube")]
    [InlineData("discord", "Discord")]
    [InlineData("trovo", "Trovo")]
    [InlineData("facebook", "Facebook")]
    [InlineData("tiktok", "TikTok")]
    [InlineData("rumble live", "Rumble Live")]
    public void FormatDisplayName_WhenGivenPlatformId_ReturnsExpectedLabel(string? platformId, string expected) =>
        _ = PortalPlatformFormatting.FormatDisplayName(platformId).Should().Be(expected);

    #endregion

    #region RevalidatingPanelAuthenticationStateProvider

    /// <summary>
    /// Verifies <see cref="RevalidatingPanelAuthenticationStateProvider"/> handles null guards, unauthenticated principals,
    /// revoked sessions, missing users, missing services, and synchronous scope disposal.
    /// </summary>
    [Fact]
    [Trait("Member", "ValidateAuthenticationStateAsync")]
    public async Task RevalidatingPanelAuthenticationStateProvider_WhenValidatingStates_HandlesAllBranches()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        Action nullFactory = () => _ = new RevalidatingPanelAuthenticationStateProvider(NullLoggerFactory.Instance, null!);
        _ = nullFactory.Should().Throw<ArgumentNullException>().WithParameterName("scopeFactory");

        Guid userId = Guid.CreateVersion7();
        Guid sessionId = Guid.CreateVersion7();
        PanelUser user = new() { Id = userId, DisplayName = "Mod" };
        ClaimsPrincipal authedWithSid = AuthClaims.BuildClaimsPrincipal(user, sessionId: sessionId);
        ClaimsPrincipal anonymous = new(new ClaimsIdentity());

        // 1. Unauthenticated returns false; null state throws.
        SyncScopeFactory emptyFactory = new(new ServiceCollection().BuildServiceProvider());
        using TestRevalidatingProvider emptyProvider = new(emptyFactory);
        Func<Task> nullState = async () => await emptyProvider.ValidateAsync(null!, ct).ConfigureAwait(false);
        _ = await nullState.Should().ThrowAsync<ArgumentNullException>();
        _ = (await emptyProvider.ValidateAsync(new AuthenticationState(anonymous), ct)).Should().BeFalse();

        // 2. Authenticated with neither service registered returns true and disposes sync scope.
        _ = (await emptyProvider.ValidateAsync(new AuthenticationState(authedWithSid), ct)).Should().BeTrue();
        _ = emptyFactory.DisposedCount.Should().Be(1);

        // 3. Invalid session returns false and ForceRevalidateAsync clears state to anonymous.
        StubPanelSessionService sessionService = new() { IsValid = false };
        InMemoryPanelUserStore userStore = new([user]);
        ServiceCollection services = new();
        _ = services.AddSingleton<IPanelSessionService>(sessionService);
        _ = services.AddSingleton<IPanelUserStore>(userStore);
        await using ServiceProvider sp = services.BuildServiceProvider();

        using TestRevalidatingProvider provider = new(sp.GetRequiredService<IServiceScopeFactory>());
        provider.SetAuthenticationState(Task.FromResult(new AuthenticationState(authedWithSid)));
        await provider.ForceRevalidateAsync(ct);
        AuthenticationState afterRevoke = await provider.GetAuthenticationStateAsync();
        _ = afterRevoke.User.Identity?.IsAuthenticated.Should().BeFalse();

        // 4. Valid session but missing user returns false.
        sessionService.IsValid = true;
        userStore.Clear();
        _ = (await provider.ValidateAsync(new AuthenticationState(authedWithSid), ct)).Should().BeFalse();

        // 5. Valid session and existing user returns true and ForceRevalidateAsync keeps state.
        userStore.Add(user);
        provider.SetAuthenticationState(Task.FromResult(new AuthenticationState(authedWithSid)));
        await provider.ForceRevalidateAsync(ct);
        AuthenticationState afterValid = await provider.GetAuthenticationStateAsync();
        _ = afterValid.User.Identity?.IsAuthenticated.Should().BeTrue();
    }

    #endregion

    #region PanelUserIdentityStore

    /// <summary>
    /// Verifies all <see cref="PanelUserIdentityStore"/> user and passkey store methods, including null/invalid input guards.
    /// </summary>
    [Fact]
    [Trait("Member", "PanelUserIdentityStore")]
    public async Task PanelUserIdentityStore_WhenExercisingUserAndPasskeyOperations_ReturnsExpectedResults()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        InMemoryPanelUserStore userStore = new();
        InMemoryMfaCredentialStore mfaStore = new();

        Action nullUsers = () => _ = new PanelUserIdentityStore(null!, mfaStore);
        Action nullMfa = () => _ = new PanelUserIdentityStore(userStore, null!);
        _ = nullUsers.Should().Throw<ArgumentNullException>().WithParameterName("panelUserStore");
        _ = nullMfa.Should().Throw<ArgumentNullException>().WithParameterName("mfaCredentialStore");

        using PanelUserIdentityStore store = new(userStore, mfaStore);
        PanelUser user = new() { Id = Guid.Empty, DisplayName = "Alice" };

        IdentityResult createResult = await store.CreateAsync(user, ct);
        _ = createResult.Succeeded.Should().BeTrue();
        _ = user.Id.Should().NotBe(Guid.Empty);

        _ = (await store.GetUserIdAsync(user, ct)).Should().Be(user.Id.ToString("D"));
        _ = (await store.GetUserNameAsync(user, ct)).Should().Be("Alice");
        await store.SetUserNameAsync(user, "Bob", ct);
        _ = (await store.GetUserNameAsync(user, ct)).Should().Be("Bob");
        await store.SetUserNameAsync(user, null, ct);
        _ = (await store.GetUserNameAsync(user, ct)).Should().BeEmpty();
        await store.SetUserNameAsync(user, "Bob", ct);
        _ = (await store.GetNormalizedUserNameAsync(user, ct)).Should().Be("BOB");
        await store.SetNormalizedUserNameAsync(user, "BOB", ct);

        IdentityResult updateResult = await store.UpdateAsync(user, ct);
        _ = updateResult.Succeeded.Should().BeTrue();

        IdentityResult deleteResult = await store.DeleteAsync(user, ct);
        _ = deleteResult.Succeeded.Should().BeFalse();
        _ = deleteResult.Errors.Should().ContainSingle().Which.Code.Should().Be("NotSupported");

        _ = (await store.FindByIdAsync("not-a-guid", ct)).Should().BeNull();
        _ = (await store.FindByIdAsync(Guid.Empty.ToString("D"), ct)).Should().BeNull();
        _ = (await store.FindByIdAsync(user.Id.ToString("D"), ct)).Should().NotBeNull();

        _ = (await store.FindByNameAsync("   ", ct)).Should().BeNull();
        _ = (await store.FindByNameAsync("  bob  ", ct)).Should().NotBeNull();
        _ = (await store.FindByNameAsync("nobody", ct)).Should().BeNull();

        byte[] credId = [1, 2, 3, 4];
        UserPasskeyInfo passkey = new(credId, [5, 6], _fixedNow, 1, ["internal"], true, true, false, [7], [8])
        {
            Name = "Laptop Key",
        };

        await store.AddOrUpdatePasskeyAsync(user, passkey, ct);
        IList<UserPasskeyInfo> passkeys = await store.GetPasskeysAsync(user, ct);
        _ = passkeys.Should().ContainSingle().Which.Name.Should().Be("Laptop Key");

        _ = (await store.FindPasskeyAsync(user, [9, 9], ct)).Should().BeNull();
        _ = (await store.FindPasskeyAsync(user, credId, ct)).Should().NotBeNull();

        _ = (await store.FindByPasskeyIdAsync([9, 9], ct)).Should().BeNull();
        _ = (await store.FindByPasskeyIdAsync(credId, ct)).Should().NotBeNull();

        await store.RemovePasskeyAsync(user, credId, ct);
        _ = (await store.GetPasskeysAsync(user, ct)).Should().BeEmpty();
    }

    #endregion

    #region MapUiPreferenceEndpoints

    /// <summary>
    /// Verifies <c>GET/POST /culture/set</c> and <c>POST /theme/set</c> validate content type, antiforgery,
    /// culture/theme input, authenticated user persistence, and local-only redirects.
    /// </summary>
    [Fact]
    [Trait("Member", "MapUiPreferenceEndpoints")]
    public async Task UiPreferenceEndpoints_WhenCalledAcrossValidAndErrorPaths_EnforceGuardsAndPersistPreferences()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        Action nullMap = () => UiPreferenceEndpoints.MapUiPreferenceEndpoints(null!);
        _ = nullMap.Should().Throw<ArgumentNullException>().WithParameterName("endpoints");

        PanelUser user = new() { Id = Guid.CreateVersion7(), DisplayName = "PrefUser" };
        InMemoryPanelUserStore userStore = new([user]);
        ClaimsPrincipal? currentPrincipal = AuthClaims.BuildClaimsPrincipal(user);

        WebApplicationBuilder builder = WebApplication.CreateBuilder();
        _ = builder.WebHost.UseKestrel(static opt => opt.Listen(IPAddress.Loopback, 0));
        _ = builder.Services.AddAntiforgery();
        _ = builder.Services.AddSingleton<IPanelUserStore>(userStore);
        _ = builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme).AddCookie();
        _ = builder.Services.AddAuthorization();

        await using WebApplication app = builder.Build();
        _ = app.UseAuthentication();
        _ = app.Use(async (ctx, next) =>
        {
            if (ctx.Request.Headers.ContainsKey("X-Auth") && currentPrincipal is not null)
            {
                ctx.User = currentPrincipal;
            }
            await next().ConfigureAwait(false);
        });
        _ = app.UseAuthorization();
        _ = app.MapGet("/__af", static (HttpContext ctx, IAntiforgery af) =>
            Results.Text(af.GetAndStoreTokens(ctx).RequestToken ?? string.Empty));
        _ = app.MapUiPreferenceEndpoints();
        await app.StartAsync(ct);

        string baseUrl = GetServerUrl(app);
        CookieContainer cookies = new();
        using HttpClientHandler handler = new() { AllowAutoRedirect = false, CookieContainer = cookies, CheckCertificateRevocationList = true };
        using HttpClient client = new(handler) { BaseAddress = new Uri(baseUrl) };

        string anonAfToken = await client.GetStringAsync(new Uri("/__af", UriKind.Relative), ct);
        using HttpRequestMessage authAfReq = new(HttpMethod.Get, "/__af");
        authAfReq.Headers.Add("X-Auth", "1");
        using HttpResponseMessage authAfResp = await client.SendAsync(authAfReq, ct);
        string afToken = await authAfResp.Content.ReadAsStringAsync(ct);

        // POST /culture/set non-form -> 415.
        using HttpResponseMessage cult415 = await client.PostAsJsonAsync(new Uri("/culture/set", UriKind.Relative), new { culture = "en-US" }, ct);
        _ = cult415.StatusCode.Should().Be(HttpStatusCode.UnsupportedMediaType);

        // POST /culture/set missing antiforgery -> 400.
        using HttpResponseMessage cult400 = await PostFormAsync(client, "/culture/set", [new("culture", "en-US")], null, ct);
        _ = cult400.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // POST /culture/set valid form + query fallback + authenticated user persistence + non-local returnUrl.
        using HttpResponseMessage cultPostResp = await PostFormAsync(
            client,
            "/culture/set?culture=fr-FR&returnUrl=https://evil.example/phish",
            [new("__RequestVerificationToken", afToken)],
            "X-Auth",
            ct);
        _ = cultPostResp.StatusCode.Should().Be(HttpStatusCode.Redirect);
        _ = cultPostResp.Headers.Location!.ToString().Should().Be("/");
        _ = user.PreferredCulture.Should().Be("fr-FR");

        // GET /culture/set authenticated user updates preference and respects safe local returnUrl.
        using HttpRequestMessage cultGetReq = new(HttpMethod.Get, "/culture/set?culture=es-ES&returnUrl=/settings");
        cultGetReq.Headers.Add("X-Auth", "1");
        using HttpResponseMessage cultGetResp = await client.SendAsync(cultGetReq, ct);
        _ = cultGetResp.StatusCode.Should().Be(HttpStatusCode.Redirect);
        _ = cultGetResp.Headers.Location!.ToString().Should().Be("/settings");
        _ = user.PreferredCulture.Should().Be("es-ES");

        // POST /theme/set non-form -> 415.
        using HttpResponseMessage theme415 = await client.PostAsJsonAsync(new Uri("/theme/set", UriKind.Relative), new { theme = "dark" }, ct);
        _ = theme415.StatusCode.Should().Be(HttpStatusCode.UnsupportedMediaType);

        // POST /theme/set missing antiforgery -> 400.
        using HttpResponseMessage themeAf400 = await PostFormAsync(client, "/theme/set", [new("theme", "dark")], null, ct);
        _ = themeAf400.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // POST /theme/set invalid theme -> 400.
        using HttpResponseMessage themeBadResp = await PostFormAsync(client, "/theme/set", [new("__RequestVerificationToken", anonAfToken), new("theme", "neon-purple")], null, ct);
        _ = themeBadResp.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // POST /theme/set valid theme + query fallback + authenticated user persistence + non-local returnUrl guard.
        using HttpResponseMessage themeOkResp = await PostFormAsync(
            client,
            "/theme/set?theme=dark&returnUrl=//evil.example",
            [new("__RequestVerificationToken", afToken)],
            "X-Auth",
            ct);
        _ = themeOkResp.StatusCode.Should().Be(HttpStatusCode.Redirect);
        _ = themeOkResp.Headers.Location!.ToString().Should().Be("/");
        _ = user.PreferredTheme.Should().Be(UiThemeMode.Dark);
        _ = themeOkResp.Headers.GetValues("Set-Cookie").Should().Contain(c => c.StartsWith($"{ThemePreferenceResolver.ThemeCookieName}=dark", StringComparison.Ordinal));

        // Authenticated principal whose user record is missing in store still redirects cleanly.
        currentPrincipal = AuthClaims.BuildClaimsPrincipal(new PanelUser { Id = Guid.CreateVersion7(), DisplayName = "Ghost" });
        using HttpRequestMessage ghostAfReq = new(HttpMethod.Get, "/__af");
        ghostAfReq.Headers.Add("X-Auth", "1");
        using HttpResponseMessage ghostAfResp = await client.SendAsync(ghostAfReq, ct);
        string ghostAfToken = await ghostAfResp.Content.ReadAsStringAsync(ct);

        using HttpResponseMessage ghostThemeResp = await PostFormAsync(
            client,
            "/theme/set",
            [new("__RequestVerificationToken", ghostAfToken), new("theme", "light"), new("returnUrl", "/panel")],
            "X-Auth",
            ct);
        _ = ghostThemeResp.StatusCode.Should().Be(HttpStatusCode.Redirect);
        _ = ghostThemeResp.Headers.Location!.ToString().Should().Be("/panel");
    }

    #endregion

    #region MapOverlayCupEndpoints

    /// <summary>
    /// Verifies <see cref="OverlayCupEndpoints"/> validation errors, single-token drop path,
    /// panel list/clear authorization and 404/200 outcomes, and missing-service 503 responses.
    /// </summary>
    [Fact]
    [Trait("Member", "MapOverlayCupEndpoints")]
    public async Task OverlayCupEndpoints_WhenCalledAcrossValidationPanelAndServiceUnavailablePaths_ReturnsExpectedStatuses()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        Action nullMap = () => OverlayCupEndpoints.MapOverlayCupEndpoints(null!);
        _ = nullMap.Should().Throw<ArgumentNullException>().WithParameterName("endpoints");

        Guid workspaceId = Guid.CreateVersion7();
        Guid userId = Guid.CreateVersion7();
        PanelUser user = new() { Id = userId, DisplayName = "CupAdmin" };
        Workspace workspace = new() { Id = workspaceId, OwnerUserId = userId, Name = "Cup WS", Slug = "cup-ws", PrimaryPlatformId = "twitch" };
        AccessibleWorkspace readyWs = new(workspace, IsOwner: true, [], WorkspaceSessionAuthStatus.Ready);

        StubVerifierTokenService tokenService = new()
        {
            NextResult = new VerifierTokenValidationResult(
                VerifierTokenValidationStatus.Valid,
                new VerifierTokenSummary(Guid.CreateVersion7(), workspaceId, "drop", [VerifierTokenScopes.ApiOverlaysCupDrop], null, null, _fixedNow, null, false)),
        };
        StubOverlayCupService cupService = new(workspaceId);
        InMemoryPanelUserStore userStore = new([user]);
        StubWorkspaceAccessService accessService = new([readyWs]);
        TogglePermissionService permissionService = new(_allOverlayPermissions);

        // 1. Host WITH IOverlayCupService.
        WebApplicationBuilder builder = WebApplication.CreateBuilder();
        _ = builder.WebHost.UseKestrel(static opt => opt.Listen(IPAddress.Loopback, 0));
        _ = builder.Services.AddSingleton<IVerifierTokenService>(tokenService);
        _ = builder.Services.AddSingleton<IOverlayCupService>(cupService);
        _ = builder.Services.AddSingleton<IPanelUserStore>(userStore);
        _ = builder.Services.AddSingleton<IWorkspaceAccessService>(accessService);
        _ = builder.Services.AddSingleton<IPermissionService>(permissionService);
        ConfigureTestPolicies(builder.Services);

        await using WebApplication app = builder.Build();
        _ = app.UseAuthentication();
        _ = app.Use(async (ctx, next) =>
        {
            if (ctx.Request.Headers.TryGetValue("X-Role", out StringValues role) && role == "panel")
            {
                ctx.User = AuthClaims.BuildClaimsPrincipal(user);
            }
            await next().ConfigureAwait(false);
        });
        _ = app.UseAuthorization();
        _ = app.UseRateLimiter();
        _ = app.MapOverlayCupEndpoints();
        await app.StartAsync(ct);

        using HttpClient client = new() { BaseAddress = new Uri(GetServerUrl(app)) };
        string dropUrl = $"/api/v1/workspaces/{workspaceId:D}/overlays/cups/bits/drop";

        // Malformed JSON -> 400 invalid_json.
        using HttpRequestMessage badJson = new(HttpMethod.Post, dropUrl)
        {
            Content = new StringContent("{bad-json", Encoding.UTF8, "application/json"),
        };
        using HttpResponseMessage badJsonResp = await client.SendAsync(badJson, ct);
        _ = badJsonResp.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // Null JSON -> 400 invalid_body.
        using HttpRequestMessage nullJson = new(HttpMethod.Post, dropUrl)
        {
            Content = new StringContent("null", Encoding.UTF8, "application/json"),
        };
        using HttpResponseMessage nullJsonResp = await client.SendAsync(nullJson, ct);
        _ = nullJsonResp.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // Whitespace slug -> 400 invalid_cup_slug.
        using HttpResponseMessage emptySlug = await client.PostAsJsonAsync(
            new Uri($"/api/v1/workspaces/{workspaceId:D}/overlays/cups/%20/drop", UriKind.Relative),
            new { providerIconKey = "builtin:coin" },
            ct);
        _ = emptySlug.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // Top-level imageUrl -> 400 external_image_url_forbidden.
        using HttpResponseMessage topImageResp = await client.PostAsJsonAsync(
            new Uri(dropUrl, UriKind.Relative),
            new { imageUrl = "https://evil.example/coin.png" },
            ct);
        _ = topImageResp.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // Single-token unsafe providerIconKey -> 400 external_image_url_forbidden.
        using HttpResponseMessage badKeyResp = await client.PostAsJsonAsync(
            new Uri(dropUrl, UriKind.Relative),
            new { providerIconKey = "https://evil.example/icon.png" },
            ct);
        _ = badKeyResp.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // Neither tokens nor mediaAssetId/providerIconKey -> 400 tokens_required.
        using HttpResponseMessage emptyTokensResp = await client.PostAsJsonAsync(
            new Uri(dropUrl, UriKind.Relative),
            new { actorDisplayName = "Nobody" },
            ct);
        _ = emptyTokensResp.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // Convenience single-token path with count -> 200 OK.
        using HttpResponseMessage singleOkResp = await client.PostAsJsonAsync(
            new Uri(dropUrl, UriKind.Relative),
            new { providerIconKey = "builtin:coin", count = 3, label = "Gold", sizePx = 32, tintColor = "#ffd700" },
            ct);
        _ = singleOkResp.StatusCode.Should().Be(HttpStatusCode.OK);
        _ = cupService.LastDropRequest!.Tokens.Should().HaveCount(3);

        // Rejected drop (with reason and with null reason) -> 400 cup_drop_rejected.
        cupService.NextDropResult = new CupDropResult(false, Guid.Empty, "bits", 0, 0, false, "Cup full");
        using HttpResponseMessage rejectedResp = await client.PostAsJsonAsync(
            new Uri(dropUrl, UriKind.Relative),
            new { providerIconKey = "builtin:coin" },
            ct);
        _ = rejectedResp.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        cupService.NextDropResult = new CupDropResult(false, Guid.Empty, "bits", 0, 0, false, null);
        using HttpResponseMessage rejectedNullResp = await client.PostAsJsonAsync(
            new Uri(dropUrl, UriKind.Relative),
            new { providerIconKey = "builtin:coin" },
            ct);
        _ = rejectedNullResp.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // Panel list & clear: forbidden without permissions, 200 / 404 with permissions.
        permissionService.Clear();
        using HttpRequestMessage listForbidReq = new(HttpMethod.Get, $"/api/workspaces/{workspaceId:D}/overlays/cups");
        listForbidReq.Headers.Add("X-Role", "panel");
        using HttpResponseMessage listForbidResp = await client.SendAsync(listForbidReq, ct);
        _ = listForbidResp.StatusCode.Should().Be(HttpStatusCode.Forbidden);

        using HttpRequestMessage clearForbidReq = new(HttpMethod.Post, $"/api/workspaces/{workspaceId:D}/overlays/cups/bits/clear");
        clearForbidReq.Headers.Add("X-Role", "panel");
        using HttpResponseMessage clearForbidResp = await client.SendAsync(clearForbidReq, ct);
        _ = clearForbidResp.StatusCode.Should().Be(HttpStatusCode.Forbidden);

        permissionService.AllowAll(_allOverlayPermissions);
        using HttpRequestMessage listOkReq = new(HttpMethod.Get, $"/api/workspaces/{workspaceId:D}/overlays/cups");
        listOkReq.Headers.Add("X-Role", "panel");
        using HttpResponseMessage listOkResp = await client.SendAsync(listOkReq, ct);
        _ = listOkResp.StatusCode.Should().Be(HttpStatusCode.OK);

        using HttpRequestMessage clearOkReq = new(HttpMethod.Post, $"/api/workspaces/{workspaceId:D}/overlays/cups/bits/clear");
        clearOkReq.Headers.Add("X-Role", "panel");
        using HttpResponseMessage clearOkResp = await client.SendAsync(clearOkReq, ct);
        _ = clearOkResp.StatusCode.Should().Be(HttpStatusCode.OK);

        using HttpRequestMessage clearMissingReq = new(HttpMethod.Post, $"/api/workspaces/{workspaceId:D}/overlays/cups/unknown/clear");
        clearMissingReq.Headers.Add("X-Role", "panel");
        using HttpResponseMessage clearMissingResp = await client.SendAsync(clearMissingReq, ct);
        _ = clearMissingResp.StatusCode.Should().Be(HttpStatusCode.NotFound);

        // 2. Host WITHOUT IOverlayCupService -> 503.
        WebApplicationBuilder noSvcBuilder = WebApplication.CreateBuilder();
        _ = noSvcBuilder.WebHost.UseKestrel(static opt => opt.Listen(IPAddress.Loopback, 0));
        _ = noSvcBuilder.Services.AddSingleton<IVerifierTokenService>(tokenService);
        _ = noSvcBuilder.Services.AddSingleton<IPanelUserStore>(userStore);
        _ = noSvcBuilder.Services.AddSingleton<IWorkspaceAccessService>(accessService);
        _ = noSvcBuilder.Services.AddSingleton<IPermissionService>(permissionService);
        ConfigureTestPolicies(noSvcBuilder.Services);

        await using WebApplication noSvcApp = noSvcBuilder.Build();
        _ = noSvcApp.UseAuthentication();
        _ = noSvcApp.Use(async (ctx, next) =>
        {
            if (ctx.Request.Headers.ContainsKey("X-Role"))
            {
                ctx.User = AuthClaims.BuildClaimsPrincipal(user);
            }
            await next().ConfigureAwait(false);
        });
        _ = noSvcApp.UseAuthorization();
        _ = noSvcApp.UseRateLimiter();
        _ = noSvcApp.MapOverlayCupEndpoints();
        await noSvcApp.StartAsync(ct);

        using HttpClient noSvcClient = new() { BaseAddress = new Uri(GetServerUrl(noSvcApp)) };
        using HttpResponseMessage drop503 = await noSvcClient.PostAsJsonAsync(new Uri(dropUrl, UriKind.Relative), new { providerIconKey = "builtin:coin" }, ct);
        _ = drop503.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);

        using HttpRequestMessage list503Req = new(HttpMethod.Get, $"/api/workspaces/{workspaceId:D}/overlays/cups");
        list503Req.Headers.Add("X-Role", "panel");
        _ = (await noSvcClient.SendAsync(list503Req, ct)).StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);

        using HttpRequestMessage clear503Req = new(HttpMethod.Post, $"/api/workspaces/{workspaceId:D}/overlays/cups/bits/clear");
        clear503Req.Headers.Add("X-Role", "panel");
        _ = (await noSvcClient.SendAsync(clear503Req, ct)).StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);
    }

    #endregion

    #region MapOverlayEndpoints

    /// <summary>
    /// Verifies <see cref="OverlayEndpoints"/> error paths, media/CSS serving, ETag 304, CSS permission checks,
    /// revision conflict 409, quota/duplicate 409, import wrapper format, test alert warnings, and workspace authorization fallbacks.
    /// </summary>
    [Fact]
    [Trait("Member", "MapOverlayEndpoints")]
    public async Task OverlayEndpoints_WhenCalledAcrossAllBranches_ReturnsExpectedStatusesAndHeaders()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        Action nullMap = () => OverlayEndpoints.MapOverlayEndpoints(null!);
        _ = nullMap.Should().Throw<ArgumentNullException>().WithParameterName("endpoints");

        FakeTimeProvider fakeTime = new(_fixedNow);
        IDataProtectionProvider dp = DataProtectionProvider.Create("sa-web-cov-ov");
        OverlaySessionCookieService cookieService = new(dp, fakeTime);

        Guid userId = Guid.CreateVersion7();
        Guid workspaceId = Guid.CreateVersion7();
        Guid overlayId = Guid.CreateVersion7();
        Guid otherOverlayId = Guid.CreateVersion7();
        Guid assetId = Guid.CreateVersion7();
        Guid compId = Guid.CreateVersion7();

        PanelUser user = new() { Id = userId, DisplayName = "OverlayUser" };
        Workspace workspace = new() { Id = workspaceId, OwnerUserId = userId, Name = "OV WS", Slug = "ov-ws", PrimaryPlatformId = "twitch" };
        AccessibleWorkspace readyWs = new(workspace, IsOwner: true, [], WorkspaceSessionAuthStatus.Ready);

        WorkspaceOverlay overlay = new()
        {
            Id = overlayId,
            WorkspaceId = workspaceId,
            Name = "",
            Slug = "ov-main",
            CustomCss = ".root { color: white; }",
            ExternalFontUrlsJson = "[\"https://fonts.googleapis.com/css2?family=Inter\",\"http://insecure.example/font.css\",\"https://other.example/font.css\"]",
            DefinitionJson = OverlayJson.SerializeDefinition(new OverlayDefinitionDocument
            {
                Components =
                [
                    new OverlayComponentDefinition { Id = Guid.Empty, ComponentType = "text", CustomCss = ".skip{}" },
                    new OverlayComponentDefinition { Id = compId, ComponentType = "text", CustomCss = ".comp { color: red; }" },
                ],
            }),
            Revision = 2,
        };
        WorkspaceOverlay badJsonOverlay = new()
        {
            Id = otherOverlayId,
            WorkspaceId = workspaceId,
            Name = "BadJson",
            Slug = "bad-json",
            DefinitionJson = "{broken-json",
            Revision = 1,
        };

        StubWorkspaceOverlayService overlayService = new([overlay, badJsonOverlay]);
        StubWorkspaceStore workspaceStore = new([workspace]);
        InMemoryPanelUserStore userStore = new([user]);
        StubWorkspaceAccessService accessService = new([readyWs]);
        TogglePermissionService permissionService = new(_allOverlayPermissions);
        StubVerifierTokenService tokenService = new()
        {
            NextResult = new VerifierTokenValidationResult(VerifierTokenValidationStatus.MissingOrInvalid, ErrorMessage: "bad token"),
        };
        StubMediaAssetService mediaService = new(new WorkspaceMediaAsset
        {
            Id = assetId,
            WorkspaceId = workspaceId,
            VfsPath = "a.png",
            DisplayName = "a.png",
            MimeType = "image/png",
            SizeBytes = 4,
            Sha256 = "abcd1234",
            CreatedAtUtc = _fixedNow,
        });
        StubMediaBlobStore blobStore = new([1, 2, 3, 4]);
        RecordingPresenceTracker presence = new();
        RecordingOverlayHubContext hubContext = new();

        WebApplicationBuilder builder = WebApplication.CreateBuilder();
        _ = builder.WebHost.UseKestrel(static opt => opt.Listen(IPAddress.Loopback, 0));
        _ = builder.Services.AddSingleton<IWorkspaceOverlayService>(overlayService);
        _ = builder.Services.AddSingleton<IWorkspaceStore>(workspaceStore);
        _ = builder.Services.AddSingleton<IPanelUserStore>(userStore);
        _ = builder.Services.AddSingleton<IWorkspaceAccessService>(accessService);
        _ = builder.Services.AddSingleton<IPermissionService>(permissionService);
        _ = builder.Services.AddSingleton<IVerifierTokenService>(tokenService);
        _ = builder.Services.AddSingleton(cookieService);
        _ = builder.Services.AddSingleton<IWorkspaceMediaAssetService>(mediaService);
        _ = builder.Services.AddSingleton<IMediaBlobStore>(blobStore);
        _ = builder.Services.AddSingleton<IOverlayPresenceTracker>(presence);
        _ = builder.Services.AddSingleton<IHubContext<OverlayHub, IOverlayClient>>(hubContext);
        ConfigureTestPolicies(builder.Services);

        await using WebApplication app = builder.Build();
        _ = app.UseAuthentication();
        _ = app.Use(async (ctx, next) =>
        {
            if (ctx.Request.Headers.TryGetValue("X-User", out StringValues mode))
            {
                if (mode == "panel")
                {
                    ctx.User = AuthClaims.BuildClaimsPrincipal(user);
                }
                else if (mode == "ghost")
                {
                    ctx.User = AuthClaims.BuildClaimsPrincipal(new PanelUser { Id = Guid.CreateVersion7(), DisplayName = "Ghost" });
                }
            }
            await next().ConfigureAwait(false);
        });
        _ = app.UseAuthorization();
        _ = app.UseRateLimiter();
        _ = app.MapOverlayEndpoints();
        await app.StartAsync(ct);

        using HttpClient client = new() { BaseAddress = new Uri(GetServerUrl(app)) };

        // Render page 404 & 200 with external font filtering and empty name fallback.
        _ = (await client.GetAsync(new Uri($"/overlay/{Guid.CreateVersion7():D}", UriKind.Relative), ct)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        string html = await client.GetStringAsync(new Uri($"/overlay/{overlayId:D}", UriKind.Relative), ct);
        _ = html.Should().Contain("<title>StreamActions Overlay</title>");
        _ = html.Should().Contain("https://fonts.googleapis.com/css2?family=Inter");
        _ = html.Should().NotContain("insecure.example");
        _ = html.Should().NotContain("other.example");

        // Session exchange 404, invalid JSON token, and valid JSON-body token.
        _ = (await client.PostAsJsonAsync(new Uri($"/overlay/{Guid.CreateVersion7():D}/session", UriKind.Relative), new { token = "x" }, ct)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        _ = (await client.PostAsJsonAsync(new Uri($"/overlay/{overlayId:D}/session", UriKind.Relative), new { token = "bad" }, ct)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        tokenService.NextResult = new VerifierTokenValidationResult(
            VerifierTokenValidationStatus.Valid,
            new VerifierTokenSummary(Guid.CreateVersion7(), workspaceId, "ov", [VerifierTokenScopes.OverlayView], overlayId, null, _fixedNow, null, false));
        using HttpResponseMessage sessionOk = await client.PostAsJsonAsync(new Uri($"/overlay/{overlayId:D}/session", UriKind.Relative), new { token = "ok-tok" }, ct);
        _ = sessionOk.StatusCode.Should().Be(HttpStatusCode.OK);

        // Media serving: 401 no cookie, 403 wrong overlay, 404 missing asset, 304 ETag match, 404 missing blob, 200 stream.
        _ = (await client.GetAsync(new Uri($"/overlay/{overlayId:D}/media/{assetId:D}", UriKind.Relative), ct)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        (string ovCookie, _) = cookieService.CreateSessionCookie(overlayId, workspaceId, Guid.CreateVersion7());
        using HttpRequestMessage wrongOvMedia = new(HttpMethod.Get, $"/overlay/{otherOverlayId:D}/media/{assetId:D}");
        wrongOvMedia.Headers.Add("Cookie", $"{OverlaySessionCookieService.CookieName}={ovCookie}");
        _ = (await client.SendAsync(wrongOvMedia, ct)).StatusCode.Should().Be(HttpStatusCode.Forbidden);

        using HttpRequestMessage missingAssetReq = new(HttpMethod.Get, $"/overlay/{overlayId:D}/media/{Guid.CreateVersion7():D}");
        missingAssetReq.Headers.Add("Cookie", $"{OverlaySessionCookieService.CookieName}={ovCookie}");
        _ = (await client.SendAsync(missingAssetReq, ct)).StatusCode.Should().Be(HttpStatusCode.NotFound);

        using HttpRequestMessage etagReq = new(HttpMethod.Get, $"/overlay/{overlayId:D}/media/{assetId:D}");
        etagReq.Headers.Add("Cookie", $"{OverlaySessionCookieService.CookieName}={ovCookie}");
        _ = etagReq.Headers.TryAddWithoutValidation("If-None-Match", "\"abcd1234\"");
        _ = (await client.SendAsync(etagReq, ct)).StatusCode.Should().Be(HttpStatusCode.NotModified);

        using HttpRequestMessage starEtagReq = new(HttpMethod.Get, $"/overlay/{overlayId:D}/media/{assetId:D}");
        starEtagReq.Headers.Add("Cookie", $"{OverlaySessionCookieService.CookieName}={ovCookie}");
        _ = starEtagReq.Headers.TryAddWithoutValidation("If-None-Match", "*");
        _ = (await client.SendAsync(starEtagReq, ct)).StatusCode.Should().Be(HttpStatusCode.NotModified);

        blobStore.ReturnNull = true;
        using HttpRequestMessage noBlobReq = new(HttpMethod.Get, $"/overlay/{overlayId:D}/media/{assetId:D}");
        noBlobReq.Headers.Add("Cookie", $"{OverlaySessionCookieService.CookieName}={ovCookie}");
        _ = (await client.SendAsync(noBlobReq, ct)).StatusCode.Should().Be(HttpStatusCode.NotFound);

        blobStore.ReturnNull = false;
        using HttpRequestMessage okBlobReq = new(HttpMethod.Get, $"/overlay/{overlayId:D}/media/{assetId:D}");
        okBlobReq.Headers.Add("Cookie", $"{OverlaySessionCookieService.CookieName}={ovCookie}");
        _ = (await client.SendAsync(okBlobReq, ct)).StatusCode.Should().Be(HttpStatusCode.OK);

        // Styles endpoint: 404, 200 with canvas+component CSS, 200 with corrupt DefinitionJson.
        _ = (await client.GetAsync(new Uri($"/overlay/{Guid.CreateVersion7():D}/styles.css", UriKind.Relative), ct)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        string css = await client.GetStringAsync(new Uri($"/overlay/{overlayId:D}/styles.css", UriKind.Relative), ct);
        _ = css.Should().Contain(".root").And.Contain(".comp").And.NotContain(".skip");
        _ = (await client.GetAsync(new Uri($"/overlay/{otherOverlayId:D}/styles.css", UriKind.Relative), ct)).StatusCode.Should().Be(HttpStatusCode.OK);

        // REST API: empty workspaceId -> 400, ghost user -> Challenge(401/302), bad JSON -> 400.
        using HttpRequestMessage emptyWsReq = new(HttpMethod.Get, $"/api/workspaces/{Guid.Empty:D}/overlays");
        emptyWsReq.Headers.Add("X-User", "panel");
        _ = (await client.SendAsync(emptyWsReq, ct)).StatusCode.Should().Be(HttpStatusCode.BadRequest);

        using HttpRequestMessage ghostReq = new(HttpMethod.Get, $"/api/workspaces/{workspaceId:D}/overlays");
        ghostReq.Headers.Add("X-User", "ghost");
        HttpResponseMessage ghostResp = await client.SendAsync(ghostReq, ct);
        _ = ghostResp.StatusCode.Should().BeOneOf(HttpStatusCode.Unauthorized, HttpStatusCode.Redirect);

        // Create: invalid JSON -> 400, customCss denied without CSS perm -> 403, duplicate slug -> 409.
        using HttpRequestMessage createBadReq = new(HttpMethod.Post, $"/api/workspaces/{workspaceId:D}/overlays")
        {
            Content = new StringContent("{bad", Encoding.UTF8, "application/json"),
        };
        createBadReq.Headers.Add("X-User", "panel");
        _ = (await client.SendAsync(createBadReq, ct)).StatusCode.Should().Be(HttpStatusCode.BadRequest);

        permissionService.Clear();
        permissionService.AllowAll([BuiltInPermissionKeys.FeatureOverlays, BuiltInPermissionKeys.UiOverlaysEdit, BuiltInPermissionKeys.UiOverlaysView]);
        using HttpRequestMessage createCssForbid = new(HttpMethod.Post, $"/api/workspaces/{workspaceId:D}/overlays")
        {
            Content = JsonContent.Create(new { name = "Styled", customCss = ".a{color:red;}" }),
        };
        createCssForbid.Headers.Add("X-User", "panel");
        _ = (await client.SendAsync(createCssForbid, ct)).StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // Update: bad JSON -> 400, not found -> 404, component CSS change denied without CSS perm -> 403, conflict -> 409, success -> 200.
        using HttpRequestMessage putBadReq = new(HttpMethod.Put, $"/api/workspaces/{workspaceId:D}/overlays/{overlayId:D}")
        {
            Content = new StringContent("{bad", Encoding.UTF8, "application/json"),
        };
        putBadReq.Headers.Add("X-User", "panel");
        _ = (await client.SendAsync(putBadReq, ct)).StatusCode.Should().Be(HttpStatusCode.BadRequest);

        using HttpRequestMessage putMissingReq = new(HttpMethod.Put, $"/api/workspaces/{workspaceId:D}/overlays/{Guid.CreateVersion7():D}")
        {
            Content = JsonContent.Create(new { name = "Missing" }),
        };
        putMissingReq.Headers.Add("X-User", "panel");
        _ = (await client.SendAsync(putMissingReq, ct)).StatusCode.Should().Be(HttpStatusCode.NotFound);

        using HttpRequestMessage putCssForbid = new(HttpMethod.Put, $"/api/workspaces/{workspaceId:D}/overlays/{overlayId:D}")
        {
            Content = JsonContent.Create(new
            {
                name = "ChangedCompCss",
                customCss = overlay.CustomCss,
                definition = new OverlayDefinitionDocument
                {
                    Components = [new OverlayComponentDefinition { Id = compId, ComponentType = "text", CustomCss = ".comp { color: green; }" }],
                },
            }),
        };
        putCssForbid.Headers.Add("X-User", "panel");
        _ = (await client.SendAsync(putCssForbid, ct)).StatusCode.Should().Be(HttpStatusCode.Forbidden);

        permissionService.AllowAll(_allOverlayPermissions);
        overlayService.NextSaveResult = new OverlaySaveResult(false, OverlaySaveStatus.ConcurrencyConflict, CurrentRevision: 9, FailureReason: "stale");
        using HttpRequestMessage putConflict = new(HttpMethod.Put, $"/api/workspaces/{workspaceId:D}/overlays/{overlayId:D}")
        {
            Content = JsonContent.Create(new { name = "Stale", revision = 2, customCss = overlay.CustomCss }),
        };
        putConflict.Headers.Add("X-User", "panel");
        _ = (await client.SendAsync(putConflict, ct)).StatusCode.Should().Be(HttpStatusCode.Conflict);

        overlayService.NextSaveResult = new OverlaySaveResult(false, OverlaySaveStatus.DuplicateSlug, FailureReason: "dup");
        using HttpRequestMessage createDup = new(HttpMethod.Post, $"/api/workspaces/{workspaceId:D}/overlays")
        {
            Content = JsonContent.Create(new { name = "Dup" }),
        };
        createDup.Headers.Add("X-User", "panel");
        _ = (await client.SendAsync(createDup, ct)).StatusCode.Should().Be(HttpStatusCode.Conflict);

        overlayService.NextSaveResult = new OverlaySaveResult(false, OverlaySaveStatus.ComponentQuotaExceeded, FailureReason: "quota");
        using HttpRequestMessage createQuota = new(HttpMethod.Post, $"/api/workspaces/{workspaceId:D}/overlays")
        {
            Content = JsonContent.Create(new { name = "Quota" }),
        };
        createQuota.Headers.Add("X-User", "panel");
        _ = (await client.SendAsync(createQuota, ct)).StatusCode.Should().Be(HttpStatusCode.Conflict);

        overlayService.NextSaveResult = new OverlaySaveResult(false, OverlaySaveStatus.OverlayQuotaExceeded, FailureReason: "ovquota");
        using HttpRequestMessage createOvQuota = new(HttpMethod.Post, $"/api/workspaces/{workspaceId:D}/overlays")
        {
            Content = JsonContent.Create(new { name = "OvQuota" }),
        };
        createOvQuota.Headers.Add("X-User", "panel");
        _ = (await client.SendAsync(createOvQuota, ct)).StatusCode.Should().Be(HttpStatusCode.Conflict);

        overlayService.NextSaveResult = new OverlaySaveResult(true, OverlaySaveStatus.Succeeded, overlay, CurrentRevision: 3);
        using HttpRequestMessage putOk = new(HttpMethod.Put, $"/api/workspaces/{workspaceId:D}/overlays/{overlayId:D}")
        {
            Content = JsonContent.Create(new { name = "Updated", expectedRevision = 2, customCss = overlay.CustomCss }),
        };
        putOk.Headers.Add("X-User", "panel");
        _ = (await client.SendAsync(putOk, ct)).StatusCode.Should().Be(HttpStatusCode.OK);
        _ = hubContext.OverlayUpdates.Should().ContainSingle();

        // Get, Delete, Duplicate, Export, Import (empty, bad JSON, wrapped JSON with slugOverride).
        using HttpRequestMessage getMissing = new(HttpMethod.Get, $"/api/workspaces/{workspaceId:D}/overlays/{Guid.CreateVersion7():D}");
        getMissing.Headers.Add("X-User", "panel");
        _ = (await client.SendAsync(getMissing, ct)).StatusCode.Should().Be(HttpStatusCode.NotFound);

        using HttpRequestMessage delMissing = new(HttpMethod.Delete, $"/api/workspaces/{workspaceId:D}/overlays/{Guid.CreateVersion7():D}");
        delMissing.Headers.Add("X-User", "panel");
        _ = (await client.SendAsync(delMissing, ct)).StatusCode.Should().Be(HttpStatusCode.NotFound);

        using HttpRequestMessage exportMissing = new(HttpMethod.Get, $"/api/workspaces/{workspaceId:D}/overlays/{Guid.CreateVersion7():D}/export");
        exportMissing.Headers.Add("X-User", "panel");
        _ = (await client.SendAsync(exportMissing, ct)).StatusCode.Should().Be(HttpStatusCode.NotFound);

        using HttpRequestMessage importEmpty = new(HttpMethod.Post, $"/api/workspaces/{workspaceId:D}/overlays/import")
        {
            Content = new StringContent("   ", Encoding.UTF8, "application/json"),
        };
        importEmpty.Headers.Add("X-User", "panel");
        _ = (await client.SendAsync(importEmpty, ct)).StatusCode.Should().Be(HttpStatusCode.BadRequest);

        using HttpRequestMessage importBad = new(HttpMethod.Post, $"/api/workspaces/{workspaceId:D}/overlays/import")
        {
            Content = new StringContent("{not-json", Encoding.UTF8, "application/json"),
        };
        importBad.Headers.Add("X-User", "panel");
        _ = (await client.SendAsync(importBad, ct)).StatusCode.Should().Be(HttpStatusCode.BadRequest);

        using HttpRequestMessage importWrapped = new(HttpMethod.Post, $"/api/workspaces/{workspaceId:D}/overlays/import")
        {
            Content = JsonContent.Create(new { json = "{\"formatVersion\":1,\"name\":\"Imported\"}", slugOverride = "wrapped-slug" }),
        };
        importWrapped.Headers.Add("X-User", "panel");
        _ = (await client.SendAsync(importWrapped, ct)).StatusCode.Should().Be(HttpStatusCode.Created);
        _ = overlayService.LastImportSlugOverride.Should().Be("wrapped-slug");

        // Duplicate with custom name.
        using HttpRequestMessage dupReq = new(HttpMethod.Post, $"/api/workspaces/{workspaceId:D}/overlays/{overlayId:D}/duplicate")
        {
            Content = JsonContent.Create(new { name = "Copy One" }),
        };
        dupReq.Headers.Add("X-User", "panel");
        _ = (await client.SendAsync(dupReq, ct)).StatusCode.Should().Be(HttpStatusCode.Created);

        // Test alert: 404, 200 with warning (0 visible), 200 without warning (>0 visible).
        using HttpRequestMessage testMissing = new(HttpMethod.Post, $"/api/workspaces/{workspaceId:D}/overlays/{Guid.CreateVersion7():D}/test")
        {
            Content = new StringContent("{}", Encoding.UTF8, "application/json"),
        };
        testMissing.Headers.Add("X-User", "panel");
        _ = (await client.SendAsync(testMissing, ct)).StatusCode.Should().Be(HttpStatusCode.NotFound);

        using HttpRequestMessage testZero = new(HttpMethod.Post, $"/api/workspaces/{workspaceId:D}/overlays/{overlayId:D}/test")
        {
            Content = JsonContent.Create(new { eventCategory = "sub" }),
        };
        testZero.Headers.Add("X-User", "panel");
        using HttpResponseMessage testZeroResp = await client.SendAsync(testZero, ct);
        _ = testZeroResp.StatusCode.Should().Be(HttpStatusCode.OK);
        _ = (await testZeroResp.Content.ReadAsStringAsync(ct)).Should().Contain("No live overlay renderer");

        presence.VisibleCountToReturn = 2;
        using HttpRequestMessage testVisible = new(HttpMethod.Post, $"/api/workspaces/{workspaceId:D}/overlays/{overlayId:D}/test")
        {
            Content = new StringContent(string.Empty, Encoding.UTF8, "application/json"),
        };
        testVisible.Headers.Add("X-User", "panel");
        using HttpResponseMessage testVisibleResp = await client.SendAsync(testVisible, ct);
        _ = testVisibleResp.StatusCode.Should().Be(HttpStatusCode.OK);
        _ = (await testVisibleResp.Content.ReadAsStringAsync(ct)).Should().Contain("\"warning\":null");

        // Direct AuthorizeWorkspaceAsync fallback using IWorkspaceSessionContext (match and mismatch).
        DefaultHttpContext fallbackCtx = new()
        {
            User = AuthClaims.BuildClaimsPrincipal(user)
        };
        ServiceCollection fallbackServices = new();
        _ = fallbackServices.AddSingleton<IWorkspaceSessionContext>(new StubWorkspaceSessionContext(readyWs));
        _ = fallbackServices.AddSingleton<IPermissionService>(permissionService);
        await using ServiceProvider fallbackSp = fallbackServices.BuildServiceProvider();
        fallbackCtx.RequestServices = fallbackSp;

        IResult? matchResult = await OverlayEndpoints.AuthorizeWorkspaceAsync(
            fallbackCtx,
            workspaceId,
            [BuiltInPermissionKeys.FeatureOverlays],
            [BuiltInPermissionKeys.UiOverlaysEdit],
            ct);
        _ = matchResult.Should().BeNull();

        IResult? mismatchResult = await OverlayEndpoints.AuthorizeWorkspaceAsync(
            fallbackCtx,
            Guid.CreateVersion7(),
            [BuiltInPermissionKeys.FeatureOverlays],
            null,
            ct);
        _ = mismatchResult.Should().NotBeNull();

        permissionService.Clear();
        IResult? anyDenyResult = await OverlayEndpoints.AuthorizeWorkspaceAsync(
            fallbackCtx,
            workspaceId,
            [],
            [BuiltInPermissionKeys.UiOverlaysEdit, BuiltInPermissionKeys.UiOverlaysPanic],
            ct);
        _ = anyDenyResult.Should().NotBeNull();
    }

    #endregion

    #region MapMfaEndpoints

    /// <summary>
    /// Verifies <see cref="MfaEndpoints"/> passkey registration/verification, TOTP enroll/verify,
    /// recovery code verify, and credential deletion error/success branches.
    /// </summary>
    [Fact]
    [Trait("Member", "MapMfaEndpoints")]
    public async Task MfaEndpoints_WhenCalledAcrossValidationPolicyAndErrorPaths_ReturnsExpectedStatuses()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        Action nullMap = () => MfaEndpoints.MapMfaEndpoints(null!);
        _ = nullMap.Should().Throw<ArgumentNullException>().WithParameterName("endpoints");

        FakeTimeProvider fakeTime = new(_fixedNow);
        IDataProtectionProvider dp = DataProtectionProvider.Create("sa-web-cov-mfa");

        Guid userId = Guid.CreateVersion7();
        Guid workspaceId = Guid.CreateVersion7();
        Guid credId = Guid.CreateVersion7();
        PanelUser user = new() { Id = userId, DisplayName = "MfaUser", MfaResetByAdminNoticePending = true };
        Workspace workspace = new() { Id = workspaceId, OwnerUserId = userId, Name = "MFA WS", Slug = "mfa-ws", PrimaryPlatformId = "twitch" };
        AccessibleWorkspace readyWs = new(workspace, IsOwner: true, [], WorkspaceSessionAuthStatus.Ready);

        InMemoryPanelUserStore userStore = new([user]);
        InMemoryMfaCredentialStore mfaStore = new();
        MutableMfaPolicyService policyService = new(new EffectiveMfaPolicy(
            MfaMethodAvailability.Allowed,
            MfaMethodAvailability.Allowed,
            PanelLoginMfaRequirement.Optional,
            StepUpSudoPolicy.Optional));
        StubWorkspaceStore workspaceStore = new([workspace]);
        StubWorkspaceAccessService accessService = new([readyWs]);
        StubInstanceSettingsService settingsService = new(new InstanceSettings());
        SimpleTotpService totpService = new();
        StubPasskeyHandler passkeyHandler = new();

        ClaimsPrincipal currentPrincipal = AuthClaims.BuildClaimsPrincipal(
            user,
            mfaPending: true,
            mfaElevatedUntilUtc: _fixedNow + AuthClaims.StepUpWindow);

        WebApplicationBuilder builder = WebApplication.CreateBuilder();
        _ = builder.WebHost.UseKestrel(static opt => opt.Listen(IPAddress.Loopback, 0));
        _ = builder.Services.AddSingleton<TimeProvider>(fakeTime);
        _ = builder.Services.AddSingleton(dp);
        _ = builder.Services.AddAntiforgery();
        _ = builder.Services.AddSingleton<IPanelUserStore>(userStore);
        _ = builder.Services.AddSingleton<IMfaCredentialStore>(mfaStore);
        _ = builder.Services.AddSingleton<IMfaPolicyService>(policyService);
        _ = builder.Services.AddSingleton<IWorkspaceStore>(workspaceStore);
        _ = builder.Services.AddSingleton<IWorkspaceAccessService>(accessService);
        _ = builder.Services.AddSingleton<IInstanceSettingsService>(settingsService);
        _ = builder.Services.AddSingleton<ITotpService>(totpService);
        _ = builder.Services.AddSingleton<IPasskeyHandler<PanelUser>>(passkeyHandler);
        _ = builder.Services.AddScoped<IUserStore<PanelUser>, PanelUserIdentityStore>();
        _ = builder.Services.AddScoped<IUserPasskeyStore<PanelUser>, PanelUserIdentityStore>();
        _ = builder.Services.AddIdentityCore<PanelUser>();
        ConfigureTestPolicies(builder.Services);

        await using WebApplication app = builder.Build();
        _ = app.UseAuthentication();
        _ = app.Use(async (ctx, next) =>
        {
            if (ctx.Request.Headers.ContainsKey("X-Auth"))
            {
                ctx.User = currentPrincipal;
            }
            await next().ConfigureAwait(false);
        });
        _ = app.UseAuthorization();
        _ = app.UseRateLimiter();
        _ = app.MapGet("/__af", static (HttpContext ctx, IAntiforgery af) =>
            Results.Text(af.GetAndStoreTokens(ctx).RequestToken ?? string.Empty));
        _ = app.MapMfaEndpoints();
        await app.StartAsync(ct);

        CookieContainer cookies = new();
        using HttpClientHandler handler = new() { AllowAutoRedirect = false, CookieContainer = cookies, CheckCertificateRevocationList = true };
        using HttpClient client = new(handler) { BaseAddress = new Uri(GetServerUrl(app)) };
        client.DefaultRequestHeaders.Add("X-Auth", "1");
        string afToken = await client.GetStringAsync(new Uri("/__af", UriKind.Relative), ct);

        // Passkey create-options: 403 when disallowed, 200 when allowed.
        policyService.Policy = new EffectiveMfaPolicy(MfaMethodAvailability.Disabled, MfaMethodAvailability.Allowed, PanelLoginMfaRequirement.Optional, StepUpSudoPolicy.Optional);
        _ = (await PostRawAsync(client, "/auth/mfa/passkey/create-options", "{}", "application/json", ct)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        _ = (await PostRawAsync(client, "/auth/mfa/passkey/request-options", "{}", "application/json", ct)).StatusCode.Should().Be(HttpStatusCode.Forbidden);

        policyService.Policy = new EffectiveMfaPolicy(MfaMethodAvailability.Allowed, MfaMethodAvailability.Allowed, PanelLoginMfaRequirement.Optional, StepUpSudoPolicy.Optional);
        _ = (await PostRawAsync(client, "/auth/mfa/passkey/create-options", "{}", "application/json", ct)).StatusCode.Should().Be(HttpStatusCode.OK);

        // Passkey register: 415, 400 empty/non-object/bad JSON, 400 bad state, 400 failed attestation, 200 valid.
        using HttpResponseMessage reg415 = await PostRawAsync(client, "/auth/mfa/passkey/register", "x", "text/plain", ct);
        _ = reg415.StatusCode.Should().Be(HttpStatusCode.UnsupportedMediaType);

        using HttpResponseMessage regEmpty = await PostRawAsync(client, "/auth/mfa/passkey/register", " ", "application/json", ct);
        _ = regEmpty.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        using HttpResponseMessage regArray = await PostRawAsync(client, "/auth/mfa/passkey/register", "[]", "application/json", ct);
        _ = regArray.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        using HttpResponseMessage regBadJson = await PostRawAsync(client, "/auth/mfa/passkey/register", "{bad", "application/json", ct);
        _ = regBadJson.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        passkeyHandler.FailAttestation = true;
        using HttpResponseMessage regFailAttest = await client.PostAsJsonAsync(new Uri("/auth/mfa/passkey/register", UriKind.Relative), new { credentialJson = "{}", name = "Key 1" }, ct);
        _ = regFailAttest.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // Re-issue create options cookie, then succeed with raw JSON body.
        _ = await PostRawAsync(client, "/auth/mfa/passkey/create-options", "{}", "application/json", ct);
        passkeyHandler.FailAttestation = false;
        passkeyHandler.TargetUser = user;
        using HttpResponseMessage regOk = await client.PostAsJsonAsync(new Uri("/auth/mfa/passkey/register", UriKind.Relative), new { id = "raw-cred", name = "Main Key", workspaceId = workspaceId.ToString("D") }, ct);
        _ = regOk.StatusCode.Should().Be(HttpStatusCode.OK);
        _ = user.MfaResetByAdminNoticePending.Should().BeFalse();

        // Passkey register with bad state cookie -> 400.
        using HttpResponseMessage regNoState = await client.PostAsJsonAsync(new Uri("/auth/mfa/passkey/register", UriKind.Relative), new { credentialJson = "{}" }, ct);
        _ = regNoState.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // Passkey verify: missing state -> 400, failed assertion -> 401, success JSON -> 200.
        using HttpResponseMessage verNoState = await client.PostAsJsonAsync(new Uri("/auth/mfa/passkey/verify", UriKind.Relative), new { credentialJson = "{}" }, ct);
        _ = verNoState.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        _ = (await PostRawAsync(client, "/auth/mfa/passkey/request-options", "{}", "application/json", ct)).StatusCode.Should().Be(HttpStatusCode.OK);
        passkeyHandler.FailAssertion = true;
        _ = (await client.PostAsJsonAsync(new Uri("/auth/mfa/passkey/verify", UriKind.Relative), new { credentialJson = "{}" }, ct)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        _ = await PostRawAsync(client, "/auth/mfa/passkey/request-options", "{}", "application/json", ct);
        passkeyHandler.FailAssertion = false;
        using HttpResponseMessage verOk = await client.PostAsJsonAsync(new Uri("/auth/mfa/passkey/verify", UriKind.Relative), new { credentialJson = "{}", workspaceId = workspaceId.ToString("D"), returnUrl = "/settings" }, ct);
        _ = verOk.StatusCode.Should().Be(HttpStatusCode.OK);

        // TOTP enroll begin + confirm error paths + valid confirm.
        _ = (await PostRawAsync(client, "/auth/mfa/totp/enroll/confirm", "x", "text/plain", ct)).StatusCode.Should().Be(HttpStatusCode.UnsupportedMediaType);
        _ = (await PostRawAsync(client, "/auth/mfa/totp/enroll/confirm", "null", "application/json", ct)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        _ = (await PostRawAsync(client, "/auth/mfa/totp/enroll/confirm", "{bad", "application/json", ct)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        _ = (await client.PostAsJsonAsync(new Uri("/auth/mfa/totp/enroll/confirm", UriKind.Relative), new { code = "123456" }, ct)).StatusCode.Should().Be(HttpStatusCode.BadRequest);

        _ = (await PostRawAsync(client, "/auth/mfa/totp/enroll/begin", "{}", "application/json", ct)).StatusCode.Should().Be(HttpStatusCode.OK);
        _ = (await client.PostAsJsonAsync(new Uri("/auth/mfa/totp/enroll/confirm", UriKind.Relative), new { code = "000000" }, ct)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        using HttpResponseMessage confirmOk = await client.PostAsJsonAsync(new Uri("/auth/mfa/totp/enroll/confirm", UriKind.Relative), new { code = "123456", workspaceId = workspaceId.ToString("D") }, ct);
        _ = confirmOk.StatusCode.Should().Be(HttpStatusCode.OK);

        // TOTP verify: invalid code -> 401, valid code JSON -> 200.
        _ = (await client.PostAsJsonAsync(new Uri("/auth/mfa/totp/verify", UriKind.Relative), new { code = "999999" }, ct)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        _ = (await client.PostAsJsonAsync(new Uri("/auth/mfa/totp/verify", UriKind.Relative), new { code = "123456", returnUrl = "/dashboard" }, ct)).StatusCode.Should().Be(HttpStatusCode.OK);

        // Recovery verify: blank code -> 401, invalid -> 401, valid -> 200.
        _ = (await client.PostAsJsonAsync(new Uri("/auth/mfa/recovery/verify", UriKind.Relative), new { code = " " }, ct)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        _ = (await client.PostAsJsonAsync(new Uri("/auth/mfa/recovery/verify", UriKind.Relative), new { code = "NOPE" }, ct)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        mfaStore.ValidRecoveryCode = "REC-1";
        _ = (await client.PostAsJsonAsync(new Uri("/auth/mfa/recovery/verify", UriKind.Relative), new { code = "REC-1" }, ct)).StatusCode.Should().Be(HttpStatusCode.OK);

        // Delete credential: switch to non-pending elevated principal.
        currentPrincipal = AuthClaims.BuildClaimsPrincipal(user, mfaElevatedUntilUtc: _fixedNow + AuthClaims.StepUpWindow);
        _ = (await PostRawAsync(client, "/auth/mfa/delete", "x", "text/plain", ct)).StatusCode.Should().Be(HttpStatusCode.UnsupportedMediaType);
        _ = (await PostFormAsync(client, "/auth/mfa/delete", [new("credentialId", credId.ToString("D"))], null, ct)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        _ = (await PostRawAsync(client, "/auth/mfa/delete", "null", "application/json", ct)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        _ = (await client.PostAsJsonAsync(new Uri("/auth/mfa/delete", UriKind.Relative), new { credentialId = "not-a-guid" }, ct)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        _ = (await client.PostAsJsonAsync(new Uri("/auth/mfa/delete", UriKind.Relative), new { credentialId = Guid.CreateVersion7().ToString("D") }, ct)).StatusCode.Should().Be(HttpStatusCode.NotFound);

        mfaStore.SeedDeletableCredential(user.Id, credId);
        using HttpResponseMessage delHtmlResp = await PostFormAsync(
            client,
            "/auth/mfa/delete",
            [new("__RequestVerificationToken", afToken), new("credentialId", credId.ToString("D"))],
            null,
            ct,
            acceptHtml: true);
        _ = delHtmlResp.StatusCode.Should().Be(HttpStatusCode.Redirect);
        _ = delHtmlResp.Headers.Location!.ToString().Should().Be("/account/mfa");

        mfaStore.SeedDeletableCredential(user.Id, credId);
        using HttpResponseMessage delJsonResp = await client.PostAsJsonAsync(new Uri("/auth/mfa/delete", UriKind.Relative), new { credentialId = credId.ToString("D") }, ct);
        _ = delJsonResp.StatusCode.Should().Be(HttpStatusCode.OK);

        // Missing user in store -> 401 across endpoints.
        currentPrincipal = AuthClaims.BuildClaimsPrincipal(new PanelUser { Id = Guid.CreateVersion7(), DisplayName = "Ghost" }, mfaElevatedUntilUtc: _fixedNow + AuthClaims.StepUpWindow);
        _ = (await PostRawAsync(client, "/auth/mfa/passkey/create-options", "{}", "application/json", ct)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        _ = (await PostRawAsync(client, "/auth/mfa/passkey/request-options", "{}", "application/json", ct)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        _ = (await PostRawAsync(client, "/auth/mfa/totp/enroll/begin", "{}", "application/json", ct)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        _ = (await client.PostAsJsonAsync(new Uri("/auth/mfa/recovery/verify", UriKind.Relative), new { code = "REC-1" }, ct)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        _ = (await client.PostAsJsonAsync(new Uri("/auth/mfa/delete", UriKind.Relative), new { credentialId = credId.ToString("D") }, ct)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    #endregion

    #region MapAuthEndpoints

    /// <summary>
    /// Verifies <see cref="AuthEndpoints"/> login-hint, identifier-first DB lookup, callback errors,
    /// setup recovery, step-up, link, workspace/instance bot flows, OIDC errors, workspace switch,
    /// logout, revoke-others, and passkey-first login branches.
    /// </summary>
    [Fact]
    [Trait("Member", "MapAuthEndpoints")]
    public async Task AuthEndpoints_WhenCalledAcrossOAuthOidcPasskeyAndSessionBranches_ReturnsExpectedResponses()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        Action nullMap = () => AuthEndpoints.MapAuthEndpoints(null!);
        _ = nullMap.Should().Throw<ArgumentNullException>().WithParameterName("endpoints");

        FakeTimeProvider fakeTime = new(_fixedNow);
        IDataProtectionProvider dp = DataProtectionProvider.Create("sa-web-cov-auth");

        Guid userId = Guid.CreateVersion7();
        Guid workspaceId = Guid.CreateVersion7();
        PanelUser user = new() { Id = userId, DisplayName = "Streamer" };
        UserLoginIdentity identity = new() { PanelUserId = userId, ProviderId = "twitch", ProviderUserId = "tw-1", ProviderUsername = "streamer_handle" };
        Workspace workspace = new() { Id = workspaceId, OwnerUserId = userId, Name = "Main Studio", Slug = "main-studio", PrimaryPlatformId = "twitch" };
        WorkspacePlatform wsPlatform = new() { WorkspaceId = workspaceId, PlatformId = "twitch", Role = PlatformRole.Primary, PlatformChannelId = "ch-99", CustomClientId = "db-cid" };

        InMemoryPanelUserStore userStore = new([user], [identity]);
        StubWorkspaceStore workspaceStore = new([workspace], [wsPlatform]);
        workspaceStore.CustomApps[(workspaceId, "twitch")] = new PlatformOAuthAppCredentials("db-cid", "db-secret", new Uri("https://panel.local/auth/twitch/callback"));

        StubInstanceSettingsService settingsService = new(new InstanceSettings());
        StubOAuthConfigResolver oauthResolver = new();
        StubPlatformOAuthProvider oauthProvider = new("twitch");
        StubWorkspaceAccessService accessService = new([new AccessibleWorkspace(workspace, IsOwner: true, [], WorkspaceSessionAuthStatus.Ready)]);
        TogglePermissionService permissionService = new([BuiltInPermissionKeys.UiPanelAccess]);
        StubPlatformCredentialStore credStore = new();
        InMemoryMfaCredentialStore mfaStore = new();
        MutableMfaPolicyService mfaPolicy = new(new EffectiveMfaPolicy(MfaMethodAvailability.Allowed, MfaMethodAvailability.Allowed, PanelLoginMfaRequirement.Optional, StepUpSudoPolicy.Optional));
        StubExternalOidcProviderStore oidcStore = new();
        StubExternalOidcClient oidcClient = new();
        StubPasskeyHandler passkeyHandler = new() { TargetUser = user };

        ClaimsPrincipal? currentPrincipal = null;

        WebApplicationBuilder builder = WebApplication.CreateBuilder();
        _ = builder.WebHost.UseKestrel(static opt => opt.Listen(IPAddress.Loopback, 0));
        _ = builder.Services.AddSingleton<TimeProvider>(fakeTime);
        _ = builder.Services.AddSingleton(dp);
        _ = builder.Services.AddAntiforgery();
        _ = builder.Services.AddSingleton<IPlatformOAuthProvider>(oauthProvider);
        _ = builder.Services.AddSingleton<IInstanceSettingsService>(settingsService);
        _ = builder.Services.AddSingleton<IOAuthClientConfigResolver>(oauthResolver);
        _ = builder.Services.AddSingleton<IWorkspaceStore>(workspaceStore);
        _ = builder.Services.AddSingleton<IPanelUserStore>(userStore);
        _ = builder.Services.AddSingleton<IWorkspaceAccessService>(accessService);
        _ = builder.Services.AddSingleton<IPlatformCredentialStore>(credStore);
        _ = builder.Services.AddSingleton<IPermissionService>(permissionService);
        _ = builder.Services.AddSingleton<IMfaPolicyService>(mfaPolicy);
        _ = builder.Services.AddSingleton<IMfaCredentialStore>(mfaStore);
        _ = builder.Services.AddSingleton<IExternalOidcProviderStore>(oidcStore);
        _ = builder.Services.AddSingleton<IExternalOidcClient>(oidcClient);
        _ = builder.Services.AddSingleton<IPasskeyHandler<PanelUser>>(passkeyHandler);
        _ = builder.Services.AddScoped<IUserStore<PanelUser>, PanelUserIdentityStore>();
        _ = builder.Services.AddScoped<IUserPasskeyStore<PanelUser>, PanelUserIdentityStore>();
        _ = builder.Services.AddIdentityCore<PanelUser>();
        ConfigureTestPolicies(builder.Services);

        await using WebApplication app = builder.Build();
        _ = app.UseAuthentication();
        _ = app.Use(async (ctx, next) =>
        {
            if (ctx.Request.Headers.ContainsKey("X-Auth") && currentPrincipal is not null)
            {
                ctx.User = currentPrincipal;
            }
            await next().ConfigureAwait(false);
        });
        _ = app.UseAuthorization();
        _ = app.UseRateLimiter();
        _ = app.MapGet("/__af", static (HttpContext ctx, IAntiforgery af) =>
            Results.Text(af.GetAndStoreTokens(ctx).RequestToken ?? string.Empty));
        _ = app.MapGet("/__hint", (HttpContext ctx) =>
        {
            AuthClaims.WriteLoginHintCookie(ctx, dp, new LoginHintPayload(userId, workspaceId, "twitch", user.DisplayName));
            return Results.Ok();
        });
        _ = app.MapAuthEndpoints();
        await app.StartAsync(ct);

        CookieContainer cookies = new();
        using HttpClientHandler handler = new() { AllowAutoRedirect = false, CookieContainer = cookies, CheckCertificateRevocationList = true };
        using HttpClient client = new(handler) { BaseAddress = new Uri(GetServerUrl(app)) };
        string afToken = await client.GetStringAsync(new Uri("/__af", UriKind.Relative), ct);

        // 1. Platform login guards: unknown platform, bad workspaceId, unsupported flow, non-form POST, bad AF, oidc_required, oauth_not_configured.
        _ = (await client.GetAsync(new Uri("/auth/unknown/login", UriKind.Relative), ct)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        _ = (await client.GetAsync(new Uri("/auth/twitch/login?workspaceId=bad", UriKind.Relative), ct)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        _ = (await client.GetAsync(new Uri("/auth/twitch/login?flow=bogus", UriKind.Relative), ct)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        _ = (await client.PostAsJsonAsync(new Uri("/auth/twitch/login", UriKind.Relative), new { }, ct)).StatusCode.Should().Be(HttpStatusCode.UnsupportedMediaType);
        _ = (await PostFormAsync(client, "/auth/twitch/login", [new("flow", "login")], null, ct)).StatusCode.Should().Be(HttpStatusCode.BadRequest);

        settingsService.Settings.ExternalOidcLoginMode = ExternalOidcLoginMode.Required;
        HttpResponseMessage oidcReqResp = await client.GetAsync(new Uri("/auth/twitch/login?flow=login", UriKind.Relative), ct);
        _ = oidcReqResp.Headers.Location!.ToString().Should().Be("/login?error=oidc_required");

        settingsService.Settings.ExternalOidcLoginMode = ExternalOidcLoginMode.Allowed;
        oauthResolver.NextConfig = null;
        HttpResponseMessage noOauthResp = await client.GetAsync(new Uri("/auth/twitch/login?flow=login", UriKind.Relative), ct);
        _ = noOauthResp.Headers.Location!.ToString().Should().Be("/login?error=oauth_not_configured&platform=twitch");

        // 2. RequireStreamerOAuthApp: invalid customRedirectUri, and identifier lookup (slug, name, channelId, username).
        AuthPolicyParser.SetPlatformOAuthAppPolicy(settingsService.Settings, "twitch", InstanceOAuthAppPolicy.RequireStreamerOAuthApp);
        using HttpResponseMessage badRedirectResp = await PostFormAsync(
            client,
            "/auth/twitch/login",
            [new("__RequestVerificationToken", afToken), new("customClientId", "cid"), new("customRedirectUri", "javascript:alert(1)")],
            null,
            ct);
        _ = badRedirectResp.Headers.Location!.ToString().Should().Contain("error=invalid_redirect_uri");

        foreach (string identifier in new[] { "main-studio", "Main Studio", "ch-99", "streamer_handle" })
        {
            using HttpResponseMessage idResp = await PostFormAsync(
                client,
                "/auth/twitch/login",
                [new("__RequestVerificationToken", afToken), new("identifier", identifier)],
                null,
                ct);
            _ = idResp.StatusCode.Should().Be(HttpStatusCode.Redirect);
            _ = idResp.Headers.Location!.ToString().Should().Contain("client_id=db-cid");
        }

        // Complete callback for DB-lookup login with matching owner identity.
        using HttpResponseMessage dbStartResp = await PostFormAsync(
            client,
            "/auth/twitch/login",
            [new("__RequestVerificationToken", afToken), new("identifier", "main-studio")],
            null,
            ct);
        string dbLookupState = QueryHelpers.ParseQuery(dbStartResp.Headers.Location!.Query)["state"].ToString();
        oauthProvider.NextToken = new PlatformOAuthTokenResult("at", "rt", _fixedNow.AddHours(1), ["user:read:email"], "bearer", null, "tw-1", "streamer_handle", "Streamer");
        HttpResponseMessage dbCallbackOk = await client.GetAsync(new Uri($"/auth/twitch/callback?code=c1&state={Uri.EscapeDataString(dbLookupState)}", UriKind.Relative), ct);
        _ = dbCallbackOk.StatusCode.Should().Be(HttpStatusCode.Redirect);

        // Login hint flow.
        _ = await client.GetAsync(new Uri("/__hint", UriKind.Relative), ct);
        oauthResolver.NextConfig = new ResolvedOAuthClientConfig("twitch", "hint-cid", "hint-secret", IsWorkspaceOverride: true, WorkspaceId: workspaceId);
        using HttpResponseMessage hintLogin = await PostFormAsync(
            client,
            "/auth/twitch/login",
            [new("__RequestVerificationToken", afToken), new("useLoginHint", "true")],
            null,
            ct);
        _ = hintLogin.StatusCode.Should().Be(HttpStatusCode.Redirect);
        _ = hintLogin.Headers.Location!.ToString().Should().Contain("client_id=hint-cid");

        // Custom broadcaster scopes.
        currentPrincipal = AuthClaims.BuildClaimsPrincipal(user);
        using HttpRequestMessage authAfReq = new(HttpMethod.Get, "/__af");
        authAfReq.Headers.Add("X-Auth", "1");
        using HttpResponseMessage authAfResp = await client.SendAsync(authAfReq, ct);
        string authAfToken = await authAfResp.Content.ReadAsStringAsync(ct);

        using HttpRequestMessage bcReq = new(HttpMethod.Get, $"/auth/twitch/login?flow=broadcaster&workspaceId={workspaceId:D}&scopes=chat:read,chat:edit");
        bcReq.Headers.Add("X-Auth", "1");
        HttpResponseMessage bcResp = await client.SendAsync(bcReq, ct);
        _ = bcResp.StatusCode.Should().Be(HttpStatusCode.Redirect);
        _ = bcResp.Headers.Location!.ToString().Should().Contain("chat%3Aread");

        // Platform callback error branches.
        _ = (await client.GetAsync(new Uri("/auth/unknown/callback", UriKind.Relative), ct)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        HttpResponseMessage cbError = await client.GetAsync(new Uri("/auth/twitch/callback?error=access_denied", UriKind.Relative), ct);
        _ = cbError.Headers.Location!.ToString().Should().Be("/login?error=access_denied&platform=twitch");
        _ = (await client.GetAsync(new Uri("/auth/twitch/callback?code=x&state=y", UriKind.Relative), ct)).StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // Callback when OAuth resolves null -> oauth_not_configured.
        AuthPolicyParser.SetPlatformOAuthAppPolicy(settingsService.Settings, "twitch", InstanceOAuthAppPolicy.InstanceOnly);
        oauthResolver.NextConfig = new ResolvedOAuthClientConfig("twitch", "inst-cid", "inst-secret");
        string st2 = QueryHelpers.ParseQuery((await client.GetAsync(new Uri("/auth/twitch/login?flow=login", UriKind.Relative), ct)).Headers.Location!.Query)["state"].ToString();
        oauthResolver.NextConfig = null;
        HttpResponseMessage cbNoOauth = await client.GetAsync(new Uri($"/auth/twitch/callback?code=c2&state={Uri.EscapeDataString(st2)}", UriKind.Relative), ct);
        _ = cbNoOauth.Headers.Location!.ToString().Should().Be("/login?error=oauth_not_configured&platform=twitch");

        // Callback when identity missing -> identity_missing.
        oauthResolver.NextConfig = new ResolvedOAuthClientConfig("twitch", "inst-cid", "inst-secret");
        string st3 = QueryHelpers.ParseQuery((await client.GetAsync(new Uri("/auth/twitch/login?flow=login", UriKind.Relative), ct)).Headers.Location!.Query)["state"].ToString();
        oauthProvider.NextToken = new PlatformOAuthTokenResult("at", PlatformUserId: "");
        HttpResponseMessage cbNoId = await client.GetAsync(new Uri($"/auth/twitch/callback?code=c3&state={Uri.EscapeDataString(st3)}", UriKind.Relative), ct);
        _ = cbNoId.Headers.Location!.ToString().Should().Be("/login?error=identity_missing&platform=twitch");

        // 3. Login hint clear, logout bad AF, revoke-others HTML & JSON, workspace select branches.
        _ = (await PostFormAsync(client, "/auth/login-hint/clear", [new("a", "b")], null, ct)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        HttpResponseMessage clearHintOk = await PostFormAsync(client, "/auth/login-hint/clear", [new("__RequestVerificationToken", afToken)], null, ct);
        _ = clearHintOk.Headers.Location!.ToString().Should().Be("/login?useDifferentAccount=true");

        _ = (await PostFormAsync(client, "/auth/logout", [new("a", "b")], null, ct)).StatusCode.Should().Be(HttpStatusCode.BadRequest);

        HttpResponseMessage revokeHtmlResp = await PostFormAsync(
            client,
            "/account/sessions/revoke-others",
            [new("__RequestVerificationToken", authAfToken)],
            "X-Auth",
            ct,
            acceptHtml: true);
        _ = revokeHtmlResp.Headers.Location!.ToString().Should().Be("/account/mfa");

        using HttpRequestMessage wsBadType = new(HttpMethod.Post, "/auth/workspace/select") { Content = JsonContent.Create(new { }) };
        wsBadType.Headers.Add("X-Auth", "1");
        _ = (await client.SendAsync(wsBadType, ct)).StatusCode.Should().Be(HttpStatusCode.UnsupportedMediaType);

        _ = (await PostFormAsync(client, "/auth/workspace/select", [new("__RequestVerificationToken", authAfToken), new("workspaceId", "bad")], "X-Auth", ct)).StatusCode.Should().Be(HttpStatusCode.BadRequest);

        accessService.Workspaces = [new AccessibleWorkspace(workspace, IsOwner: true, [], WorkspaceSessionAuthStatus.RequiresOidcReauth, "corp")];
        _ = (await PostFormAsync(client, "/auth/workspace/select", [new("__RequestVerificationToken", authAfToken), new("workspaceId", workspaceId.ToString("D")), new("returnUrl", "/panel")], "X-Auth", ct)).Headers.Location!.ToString().Should().StartWith("/auth/oidc/corp/login");

        accessService.Workspaces = [new AccessibleWorkspace(workspace, IsOwner: true, [], WorkspaceSessionAuthStatus.RequiresOidcReauth)];
        _ = (await PostFormAsync(client, "/auth/workspace/select", [new("__RequestVerificationToken", authAfToken), new("workspaceId", workspaceId.ToString("D"))], "X-Auth", ct)).Headers.Location!.ToString().Should().Be("/login?error=workspace_oidc_required");

        accessService.Workspaces = [new AccessibleWorkspace(workspace, IsOwner: true, [], WorkspaceSessionAuthStatus.RequiresMfaChallenge)];
        _ = (await PostFormAsync(client, "/auth/workspace/select", [new("__RequestVerificationToken", authAfToken), new("workspaceId", workspaceId.ToString("D"))], "X-Auth", ct)).Headers.Location!.ToString().Should().StartWith("/auth/mfa");

        accessService.Workspaces = [new AccessibleWorkspace(workspace, IsOwner: true, [], WorkspaceSessionAuthStatus.Ready)];
        _ = (await PostFormAsync(client, "/auth/workspace/select", [new("__RequestVerificationToken", authAfToken), new("workspaceId", workspaceId.ToString("D")), new("returnUrl", "/home")], "X-Auth", ct)).Headers.Location!.ToString().Should().Be("/home");

        // 4. OIDC error branches (bad flow, bad ws, missing provider, callback error, secret unavailable).
        _ = (await client.GetAsync(new Uri("/auth/oidc/corp/login?flow=weird", UriKind.Relative), ct)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        _ = (await client.GetAsync(new Uri("/auth/oidc/corp/login?workspaceId=bad", UriKind.Relative), ct)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        _ = (await client.GetAsync(new Uri("/auth/oidc/missing/login", UriKind.Relative), ct)).StatusCode.Should().Be(HttpStatusCode.NotFound);

        ExternalOidcProvider oidcProvider = new() { Id = Guid.CreateVersion7(), Slug = "corp", DisplayName = "Corp", AuthorityUrl = "https://idp.local", ClientId = "c", IsEnabled = true };
        oidcStore.Provider = oidcProvider;
        oidcStore.SecretResult = (false, null, CredentialStatus.KeyRingMismatchRequiresReauth);
        string oidcState = QueryHelpers.ParseQuery((await client.GetAsync(new Uri($"/auth/oidc/corp/login?workspaceId={workspaceId:D}", UriKind.Relative), ct)).Headers.Location!.Query)["state"].ToString();
        HttpResponseMessage oidcNoSecret = await client.GetAsync(new Uri($"/auth/oidc/corp/callback?code=ok&state={Uri.EscapeDataString(oidcState)}", UriKind.Relative), ct);
        _ = oidcNoSecret.Headers.Location!.ToString().Should().Be("/login?error=oidc_secret_unavailable");

        HttpResponseMessage oidcErr = await client.GetAsync(new Uri("/auth/oidc/corp/callback?error=login_required", UriKind.Relative), ct);
        _ = oidcErr.Headers.Location!.ToString().Should().Be("/login?error=login_required");
        _ = (await client.GetAsync(new Uri("/auth/oidc/corp/callback?code=ok&state=bad", UriKind.Relative), ct)).StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // 5. Passkey-first login: oidc_required (JSON + HTML), disabled, bad JSON, failed assertion, success JSON + HTML.
        settingsService.Settings.ExternalOidcLoginMode = ExternalOidcLoginMode.Required;
        _ = (await PostRawAsync(client, "/auth/passkey/request-options", "{}", "application/json", ct)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        _ = (await PostRawAsync(client, "/auth/passkey/login", "{}", "application/json", ct, acceptHtml: true)).StatusCode.Should().Be(HttpStatusCode.Redirect);

        settingsService.Settings.ExternalOidcLoginMode = ExternalOidcLoginMode.Allowed;
        settingsService.Settings.MfaPasskeyAvailability = MfaMethodAvailability.Disabled;
        _ = (await PostRawAsync(client, "/auth/passkey/request-options", "{}", "application/json", ct)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        _ = (await PostRawAsync(client, "/auth/passkey/login", "{}", "application/json", ct)).StatusCode.Should().Be(HttpStatusCode.Forbidden);

        settingsService.Settings.MfaPasskeyAvailability = MfaMethodAvailability.Allowed;
        _ = (await PostRawAsync(client, "/auth/passkey/request-options", "{}", "application/json", ct)).StatusCode.Should().Be(HttpStatusCode.OK);
        _ = (await PostRawAsync(client, "/auth/passkey/login", "x", "text/plain", ct)).StatusCode.Should().Be(HttpStatusCode.UnsupportedMediaType);
        _ = (await PostRawAsync(client, "/auth/passkey/login", "{bad", "application/json", ct)).StatusCode.Should().Be(HttpStatusCode.BadRequest);

        _ = await PostRawAsync(client, "/auth/passkey/request-options", "{}", "application/json", ct);
        passkeyHandler.FailAssertion = true;
        _ = (await client.PostAsJsonAsync(new Uri("/auth/passkey/login", UriKind.Relative), new { credentialJson = "{}" }, ct)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        _ = await PostRawAsync(client, "/auth/passkey/request-options", "{}", "application/json", ct);
        passkeyHandler.FailAssertion = false;
        using HttpResponseMessage pkOk = await client.PostAsJsonAsync(new Uri("/auth/passkey/login", UriKind.Relative), new { credentialJson = "{}", returnUrl = "/settings" }, ct);
        _ = pkOk.StatusCode.Should().Be(HttpStatusCode.OK);

        // 6. Direct IssueLoginHintForUserAsync covering passkey/oidc and missing workspaceId fallbacks.
        DefaultHttpContext hintCtx = new();
        await AuthEndpoints.IssueLoginHintForUserAsync(hintCtx, user, [identity], "passkey", workspaceId: null, workspaceStore, dp, ct);
        _ = hintCtx.Response.Headers.SetCookie.ToString().Should().Contain($"{AuthClaims.LoginHintCookieName}=");
    }

    #endregion

    #region OverlayHubEventBridge

    /// <summary>
    /// Verifies <see cref="OverlayHubEventBridge"/> forwards all event bus payloads and countdown timer changes
    /// (update, deleted, and fault-isolation catch) to <see cref="OverlayHub"/> groups and unsubscribes idempotently.
    /// </summary>
    [Fact]
    [Trait("Member", "OverlayHubEventBridge")]
    public async Task OverlayHubEventBridge_WhenEventsAndTimerChangesFire_ForwardsAllPayloadsAndDisposesCleanly()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        FakeTimeProvider fakeTime = new(_fixedNow);
        Guid workspaceId = Guid.CreateVersion7();
        Guid overlayId = Guid.CreateVersion7();
        Guid timerId = Guid.CreateVersion7();

        using InMemoryEventBus eventBus = new(NullLogger<InMemoryEventBus>.Instance);
        RecordingOverlayHubContext hubContext = new();
        StubCountdownTimerService timerService = new(workspaceId, timerId);

        using OverlayHubEventBridge bridge = new(eventBus, hubContext, timerService, fakeTime, NullLogger<OverlayHubEventBridge>.Instance);
        await bridge.StartAsync(ct);

        TaskCompletionSource<int> timerCallsTcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
        hubContext.OnTimerChangedCallback = count =>
        {
            if (count >= 2)
            {
                _ = timerCallsTcs.TrySetResult(count);
            }
        };

        TaskCompletionSource<int> bridgeCallsTcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
        hubContext.OnBridgeCallback = count =>
        {
            if (count >= 11)
            {
                _ = bridgeCallsTcs.TrySetResult(count);
            }
        };

        CupStateSnapshot cupSnapshot = new(Guid.CreateVersion7(), workspaceId, "bits", overlayId, null, 100, 50, CupOverflowBehavior.SpillOver, "glass", null, null, [], _fixedNow);

        await eventBus.PublishAsync(new OverlayClipTriggerEvent(workspaceId, "twitch", "1", "2", "chan", "Chan", "clip1", new Uri("https://clips.twitch.tv/c1"), null, "Title", 15d, _fixedNow), ct);
        await eventBus.PublishAsync(new CounterUpdatedEvent(workspaceId, "deaths", CounterScopeMode.Global, string.Empty, 1, 2, _fixedNow), ct);
        await eventBus.PublishAsync(new PollUpdatedEvent(workspaceId, Guid.CreateVersion7(), "updated", EngagementInstanceStatus.Open, PollResultsVisibility.Live, PollDisplayType.BarChart, true, true, 0, 0, [], _fixedNow), ct);
        await eventBus.PublishAsync(new ViewerQueueUpdatedEvent(workspaceId, Guid.CreateVersion7(), "updated", EngagementInstanceStatus.Open, _fixedNow), ct);
        await eventBus.PublishAsync(new RaffleUpdatedEvent(workspaceId, Guid.CreateVersion7(), "updated", EngagementInstanceStatus.Open, true, "Raffle", "raffle", 1, 1, 0, _fixedNow), ct);
        await eventBus.PublishAsync(new SongQueueUpdatedEvent(workspaceId, "updated", null, 0, _fixedNow), ct);
        await eventBus.PublishAsync(new OverlayEmoteBurstEvent(workspaceId, overlayId, "twitch", "1", "User", [], OccurredAtUtc: _fixedNow), ct);
        await eventBus.PublishAsync(new OverlayEmoteBurstEvent(workspaceId, null, "twitch", "1", "User", [], OccurredAtUtc: _fixedNow), ct);
        await eventBus.PublishAsync(new OverlayCupUpdatedEvent(workspaceId, cupSnapshot.CupId, "bits", overlayId, null, cupSnapshot, [], false, false, _fixedNow), ct);
        await eventBus.PublishAsync(new OverlayCupUpdatedEvent(workspaceId, cupSnapshot.CupId, "bits", null, null, cupSnapshot, [], true, false, _fixedNow), ct);
        await eventBus.PublishAsync(new OverlayControlEvent(workspaceId, overlayId, "clear", null, null, null, false, _fixedNow), ct);

        timerService.RaiseChanged(workspaceId, timerId, "Updated");
        timerService.RaiseChanged(workspaceId, timerId, "Deleted");
        timerService.ThrowOnGet = true;
        timerService.RaiseChanged(workspaceId, timerId, "Updated");

        _ = await timerCallsTcs.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);
        _ = await bridgeCallsTcs.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);

        _ = hubContext.TotalBridgeCallbacks.Should().BeGreaterThanOrEqualTo(11);

        await bridge.StopAsync(ct);
        bridge.Dispose();
        bridge.Dispose();
        timerService.RaiseChanged(workspaceId, timerId, "Updated");
    }

    #endregion

    #region EngagementAndPermissionHubs

    /// <summary>
    /// Verifies <see cref="EngagementHub"/> and <see cref="PermissionHub"/> enforce workspace/user guards and support leaving groups.
    /// </summary>
    [Fact]
    [Trait("Member", "JoinWorkspaceAsync")]
    public async Task EngagementAndPermissionHubs_WhenCalledAcrossGuardAndLeaveBranches_EnforceAuthorization()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        Guid userId = Guid.CreateVersion7();
        Guid workspaceId = Guid.CreateVersion7();
        PanelUser user = new() { Id = userId, DisplayName = "HubUser" };
        Workspace workspace = new() { Id = workspaceId, OwnerUserId = userId, Name = "WS", Slug = "ws", PrimaryPlatformId = "twitch" };

        InMemoryPanelUserStore userStore = new([user]);
        StubWorkspaceAccessService accessService = new([new AccessibleWorkspace(workspace, IsOwner: true, [], WorkspaceSessionAuthStatus.Ready)]);

        using EngagementHub engagementHub = new(userStore, accessService)
        {
            Context = new StubHubCallerContext("eng-1", null, ct),
            Groups = new StubGroupManager(),
        };
        using PermissionHub permissionHub = new(userStore, accessService)
        {
            Context = new StubHubCallerContext("perm-1", null, ct),
            Groups = new StubGroupManager(),
        };

        Func<Task> engEmpty = async () => await engagementHub.JoinWorkspaceAsync(Guid.Empty).ConfigureAwait(false);
        _ = await engEmpty.Should().ThrowAsync<HubException>();
        Func<Task> engUnauth = async () => await engagementHub.JoinWorkspaceAsync(workspaceId).ConfigureAwait(false);
        _ = await engUnauth.Should().ThrowAsync<HubException>();

        Func<Task> permEmpty = async () => await permissionHub.JoinWorkspaceAsync(Guid.Empty).ConfigureAwait(false);
        _ = await permEmpty.Should().ThrowAsync<HubException>();
        Func<Task> permUnauth = async () => await permissionHub.JoinWorkspaceAsync(workspaceId).ConfigureAwait(false);
        _ = await permUnauth.Should().ThrowAsync<HubException>();

        ClaimsPrincipal authed = AuthClaims.BuildClaimsPrincipal(user, authProvider: "twitch", mfaVerified: true);
        using EngagementHub authedEng = new(userStore, accessService)
        {
            Context = new StubPrincipalHubCallerContext("eng-2", authed, ct),
            Groups = new StubGroupManager(),
        };
        using PermissionHub authedPerm = new(userStore, accessService)
        {
            Context = new StubPrincipalHubCallerContext("perm-2", authed, ct),
            Groups = new StubGroupManager(),
        };

        await authedEng.JoinWorkspaceAsync(workspaceId);
        await authedEng.LeaveWorkspaceAsync(workspaceId);
        await authedPerm.JoinWorkspaceAsync(workspaceId);
        await authedPerm.LeaveWorkspaceAsync(workspaceId);

        accessService.Workspaces = [];
        Func<Task> engDenied = async () => await authedEng.JoinWorkspaceAsync(workspaceId).ConfigureAwait(false);
        _ = await engDenied.Should().ThrowAsync<HubException>();
        Func<Task> permDenied = async () => await authedPerm.JoinWorkspaceAsync(workspaceId).ConfigureAwait(false);
        _ = await permDenied.Should().ThrowAsync<HubException>();

        userStore.Clear();
        Func<Task> engMissingUser = async () => await authedEng.JoinWorkspaceAsync(workspaceId).ConfigureAwait(false);
        _ = await engMissingUser.Should().ThrowAsync<HubException>();
    }

    #endregion

    #region InMemoryDpapiBackupBannerDismissalStore

    /// <summary>
    /// Verifies <see cref="InMemoryDpapiBackupBannerDismissalStore"/> handles blank inputs, expiry, and pruning above 1,024 entries.
    /// </summary>
    [Fact]
    [Trait("Member", "InMemoryDpapiBackupBannerDismissalStore")]
    public void InMemoryDpapiBackupBannerDismissalStore_WhenDismissedExpiredAndPruned_Enforces24HourWindow()
    {
        FakeTimeProvider fakeTime = new(_fixedNow);
        InMemoryDpapiBackupBannerDismissalStore store = new(fakeTime);

        store.Dismiss(" ", "fp");
        store.Dismiss("s1", " ");
        _ = store.IsDismissed(" ", "fp").Should().BeFalse();
        _ = store.IsDismissed("s1", " ").Should().BeFalse();
        _ = store.IsDismissed("missing", "fp").Should().BeFalse();

        store.Dismiss("s1", "fp1");
        _ = store.IsDismissed("s1", "fp1").Should().BeTrue();

        for (int i = 0; i < 1026; i++)
        {
            store.Dismiss($"old-{i}", "fp");
        }

        fakeTime.Advance(TimeSpan.FromHours(25));
        _ = store.IsDismissed("s1", "fp1").Should().BeFalse();
        store.Dismiss("fresh", "fp");
        _ = store.IsDismissed("fresh", "fp").Should().BeTrue();
    }

    #endregion

    #region AuthClaimsEdgeCases

    /// <summary>
    /// Verifies <see cref="AuthClaims"/> helpers handle missing, malformed, tampered, and expired values safely.
    /// </summary>
    [Fact]
    [Trait("Member", "AuthClaims")]
    public void AuthClaims_WhenGivenMissingMalformedOrTamperedInputs_ReturnsSafeDefaults()
    {
        IDataProtectionProvider dp = DataProtectionProvider.Create("sa-web-cov-claims");
        ClaimsPrincipal empty = new(new ClaimsIdentity());

        _ = AuthClaims.GetPanelUserId(empty).Should().BeNull();
        _ = AuthClaims.GetSessionId(empty).Should().BeNull();
        _ = AuthClaims.GetOidcGroups(empty).Should().BeEmpty();
        _ = AuthClaims.IsStepUpElevated(empty, new FakeTimeProvider(_fixedNow)).Should().BeFalse();
        _ = AuthClaims.HasTrueClaim(empty, AuthClaims.MfaVerifiedClaimType).Should().BeFalse();

        ClaimsPrincipal malformed = new(new ClaimsIdentity(
        [
            new Claim(ClaimTypes.NameIdentifier, "not-a-guid"),
            new Claim(AuthClaims.SessionIdClaimType, "not-a-guid"),
            new Claim(AuthClaims.MfaElevatedUntilClaimType, "not-a-date"),
        ],
        "Test"));
        _ = AuthClaims.GetPanelUserId(malformed).Should().BeNull();
        _ = AuthClaims.GetSessionId(malformed).Should().BeNull();
        _ = AuthClaims.IsStepUpElevated(malformed, new FakeTimeProvider(_fixedNow)).Should().BeFalse();

        ClaimsPrincipal elevated = AuthClaims.WithStepUpElevated(empty, _fixedNow.AddMinutes(15));
        _ = AuthClaims.IsStepUpElevated(elevated, new FakeTimeProvider(_fixedNow)).Should().BeTrue();
        ClaimsPrincipal completed = AuthClaims.WithMfaCompletedAndElevated(elevated, _fixedNow.AddMinutes(15));
        _ = AuthClaims.HasTrueClaim(completed, AuthClaims.MfaVerifiedClaimType).Should().BeTrue();

        DefaultHttpContext ctx = new();
        ctx.Request.Headers.Cookie = $"{AuthClaims.LoginHintCookieName}=tampered-value";
        _ = AuthClaims.TryReadLoginHint(ctx, dp).Should().BeNull();

        ITimeLimitedDataProtector protector = dp.CreateProtector(AuthClaims.LoginHintProtectorPurpose).ToTimeLimitedDataProtector();
        string badJsonCookie = protector.Protect("{bad-json", TimeSpan.FromMinutes(10));
        ctx.Request.Headers.Cookie = $"{AuthClaims.LoginHintCookieName}={badJsonCookie}";
        _ = AuthClaims.TryReadLoginHint(ctx, dp).Should().BeNull();
    }

    #endregion

    #region MapAdminPluginAndTriggerAndSetupEndpoints

    /// <summary>
    /// Verifies <see cref="AdminPluginEndpoints"/>, <see cref="ExternalTimerTriggerEndpoints"/>,
    /// <see cref="ExternalTriggerEndpoints"/>, and <see cref="SetupEndpoints"/> error, validation, and service-unavailable paths.
    /// </summary>
    [Fact]
    [Trait("Member", "MapAdminPluginEndpoints")]
    public async Task AdminPluginExternalTriggerAndSetupEndpoints_WhenCalledAcrossValidationAndErrorPaths_ReturnExpectedStatuses()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        FakeTimeProvider fakeTime = new(_fixedNow);
        IDataProtectionProvider dp = DataProtectionProvider.Create("sa-web-cov-misc-ep");
        Guid workspaceId = Guid.CreateVersion7();
        Guid timerId = Guid.CreateVersion7();
        PanelUser root = new() { Id = Guid.CreateVersion7(), DisplayName = "Root", IsRoot = true, IsGlobalAdmin = true };
        ClaimsPrincipal rootPrincipal = AuthClaims.BuildClaimsPrincipal(root, mfaElevatedUntilUtc: _fixedNow + AuthClaims.StepUpWindow);
        ClaimsPrincipal unElevatedRoot = AuthClaims.BuildClaimsPrincipal(root);

        StubVerifierTokenService tokenService = new()
        {
            NextResult = new VerifierTokenValidationResult(
                VerifierTokenValidationStatus.Valid,
                new VerifierTokenSummary(Guid.CreateVersion7(), workspaceId, "ext", [VerifierTokenScopes.ApiTimersTrigger, VerifierTokenScopes.ApiTriggersInvoke], null, null, _fixedNow, null, false)),
        };
        StubCountdownTimerService timerService = new(workspaceId, timerId);
        StubExternalTriggerService triggerService = new();
        StubBootstrapTokenService bootstrapService = new();

        WebApplicationBuilder builder = WebApplication.CreateBuilder();
        _ = builder.WebHost.UseKestrel(static opt => opt.Listen(IPAddress.Loopback, 0));
        _ = builder.Services.AddSingleton<TimeProvider>(fakeTime);
        _ = builder.Services.AddSingleton(dp);
        _ = builder.Services.AddAntiforgery();
        _ = builder.Services.AddSingleton<IVerifierTokenService>(tokenService);
        _ = builder.Services.AddSingleton<ICountdownTimerService>(timerService);
        _ = builder.Services.AddSingleton<IExternalTriggerService>(triggerService);
        _ = builder.Services.AddSingleton<IBootstrapTokenService>(bootstrapService);
        _ = builder.Services.AddSingleton<IPanelUserStore>(new InMemoryPanelUserStore([root]));
        _ = builder.Services.AddSingleton<IInstanceOAuthConfigService>(new StubInstanceOAuthConfigService());
        _ = builder.Services.AddSingleton<IHostRestartCoordinator, NullHostRestartCoordinator>();
        ConfigureTestPolicies(builder.Services);

        await using WebApplication app = builder.Build();
        _ = app.UseAuthentication();
        _ = app.Use(async (ctx, next) =>
        {
            if (ctx.Request.Headers.TryGetValue("X-Role", out StringValues role))
            {
                ctx.User = role == "unelevated" ? unElevatedRoot : rootPrincipal;
            }
            await next().ConfigureAwait(false);
        });
        _ = app.UseAuthorization();
        _ = app.UseRateLimiter();
        _ = app.MapGet("/__af", static (HttpContext ctx, IAntiforgery af) =>
            Results.Text(af.GetAndStoreTokens(ctx).RequestToken ?? string.Empty));
        _ = app.MapAdminPluginEndpoints();
        _ = app.MapExternalTimerTriggerEndpoints();
        _ = app.MapExternalTriggerEndpoints();
        _ = app.MapSetupEndpoints();
        await app.StartAsync(ct);

        CookieContainer cookies = new();
        using HttpClientHandler handler = new() { AllowAutoRedirect = false, CookieContainer = cookies, CheckCertificateRevocationList = true };
        using HttpClient client = new(handler) { BaseAddress = new Uri(GetServerUrl(app)) };

        using HttpRequestMessage afReq = new(HttpMethod.Get, "/__af");
        afReq.Headers.Add("X-Role", "root");
        using HttpResponseMessage afResp = await client.SendAsync(afReq, ct);
        string afToken = await afResp.Content.ReadAsStringAsync(ct);

        // AdminPluginEndpoints: bad AF -> 400, unelevated -> 403, invalid JSON -> 400, form/json reason -> 202, scan without scanner -> 503.
        _ = (await PostFormAsync(client, "/admin/plugins/restart", [new("reason", "bad")], "X-Role", ct)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        using HttpRequestMessage unElevReq = new(HttpMethod.Post, "/admin/plugins/restart")
        {
            Headers = { { "X-Role", "unelevated" }, { "RequestVerificationToken", afToken } },
        };
        _ = (await client.SendAsync(unElevReq, ct)).StatusCode.Should().Be(HttpStatusCode.Forbidden);

        using StringContent restartBadContent = new("{bad", Encoding.UTF8, "application/json");
        using HttpRequestMessage restartBadJson = new(HttpMethod.Post, "/admin/plugins/restart")
        {
            Content = restartBadContent,
            Headers = { { "X-Role", "root" }, { "RequestVerificationToken", afToken } },
        };
        _ = (await client.SendAsync(restartBadJson, ct)).StatusCode.Should().Be(HttpStatusCode.BadRequest);

        using JsonContent restartJsonContent = JsonContent.Create(new { reason = "Plugin upgrade" });
        using HttpRequestMessage restartJson = new(HttpMethod.Post, "/admin/plugins/restart")
        {
            Content = restartJsonContent,
            Headers = { { "X-Role", "root" }, { "RequestVerificationToken", afToken } },
        };
        _ = (await client.SendAsync(restartJson, ct)).StatusCode.Should().Be(HttpStatusCode.Accepted);

        using FormUrlEncodedContent restartFormContent = new([new("__RequestVerificationToken", afToken), new("reason", "Form upgrade")]);
        using HttpRequestMessage restartForm = new(HttpMethod.Post, "/admin/plugins/restart")
        {
            Content = restartFormContent,
            Headers = { { "X-Role", "root" } },
        };
        _ = (await client.SendAsync(restartForm, ct)).StatusCode.Should().Be(HttpStatusCode.Accepted);

        using HttpRequestMessage scanReq = new(HttpMethod.Post, "/admin/plugins/scan")
        {
            Headers = { { "X-Role", "root" }, { "RequestVerificationToken", afToken } },
        };
        _ = (await client.SendAsync(scanReq, ct)).StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);

        // ExternalTimerTriggerEndpoints: blank slug, bad JSON, invalid duration, negative seconds, missing timer -> 404/400.
        string timerBase = $"/api/v1/workspaces/{workspaceId:D}/timers";
        _ = (await PostRawAsync(client, $"{timerBase}/%20/trigger", "{}", "application/json", ct)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        _ = (await PostRawAsync(client, $"{timerBase}/sub/trigger", "{bad", "application/json", ct)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        _ = (await client.PostAsJsonAsync(new Uri($"{timerBase}/sub/trigger", UriKind.Relative), new { increaseDuration = "0s" }, ct)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        _ = (await client.PostAsJsonAsync(new Uri($"{timerBase}/sub/trigger", UriKind.Relative), new { increaseDuration = "not-a-dur" }, ct)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        _ = (await client.PostAsJsonAsync(new Uri($"{timerBase}/sub/trigger", UriKind.Relative), new { increaseSeconds = -5 }, ct)).StatusCode.Should().Be(HttpStatusCode.BadRequest);

        timerService.ReturnNull = true;
        _ = (await client.PostAsJsonAsync(new Uri($"{timerBase}/sub/trigger", UriKind.Relative), new { increaseSeconds = 30 }, ct)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        timerService.ReturnNull = false;
        _ = (await PostRawAsync(client, $"{timerBase}/sub/trigger", "{}", "application/json", ct)).StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // ExternalTriggerEndpoints: blank slug, bad JSON, NotFound, Disabled, ServiceUnavailable, ValidationError.
        string trigUrl = $"/api/v1/workspaces/{workspaceId:D}/triggers/my-trig";
        _ = (await PostRawAsync(client, $"/api/v1/workspaces/{workspaceId:D}/triggers/%20", "{}", "application/json", ct)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        _ = (await PostRawAsync(client, trigUrl, "{bad", "application/json", ct)).StatusCode.Should().Be(HttpStatusCode.BadRequest);

        foreach ((ExternalTriggerExecutionStatus status, HttpStatusCode expected) in new[]
        {
            (ExternalTriggerExecutionStatus.NotFound, HttpStatusCode.NotFound),
            (ExternalTriggerExecutionStatus.Disabled, HttpStatusCode.Conflict),
            (ExternalTriggerExecutionStatus.ServiceUnavailable, HttpStatusCode.ServiceUnavailable),
            (ExternalTriggerExecutionStatus.ValidationError, HttpStatusCode.BadRequest),
        })
        {
            triggerService.NextStatus = status;
            _ = (await PostRawAsync(client, trigUrl, "{}", "application/json", ct)).StatusCode.Should().Be(expected);
        }

        // SetupEndpoints: request-token active & cooldown, verify bad AF / form parsing / invalid JSON.
        bootstrapService.NextResult = new BootstrapTokenRequestResult(true, "tok", null);
        _ = (await PostRawAsync(client, "/setup/request-token", "{}", "application/json", ct)).StatusCode.Should().Be(HttpStatusCode.OK);
        bootstrapService.NextResult = new BootstrapTokenRequestResult(false, null, TimeSpan.FromSeconds(12));
        using HttpResponseMessage cooldownResp = await PostRawAsync(client, "/setup/request-token", "{}", "application/json", ct);
        _ = cooldownResp.StatusCode.Should().Be(HttpStatusCode.OK);
        _ = (await cooldownResp.Content.ReadAsStringAsync(ct)).Should().Contain("12");

        _ = (await PostFormAsync(client, "/setup/verify", [new("bootstrapToken", "abc")], null, ct)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        _ = (await PostRawAsync(client, "/setup/verify", "{bad", "application/json", ct)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        _ = (await PostRawAsync(client, "/setup/verify", "x", "text/plain", ct)).StatusCode.Should().Be(HttpStatusCode.UnsupportedMediaType);

        // TryReadSetupTicket invalid/expired/tampered cookies.
        DefaultHttpContext ticketCtx = new();
        ticketCtx.Request.Headers.Cookie = $"{SetupEndpoints.SetupTicketCookieName}=tampered";
        _ = SetupEndpoints.TryReadSetupTicket(ticketCtx, dp, out _).Should().BeFalse();

        ITimeLimitedDataProtector ticketProtector = dp.CreateProtector(SetupEndpoints.SetupTicketProtectorPurpose).ToTimeLimitedDataProtector();
        ticketCtx.Request.Headers.Cookie = $"{SetupEndpoints.SetupTicketCookieName}={ticketProtector.Protect("{bad", TimeSpan.FromMinutes(5))}";
        _ = SetupEndpoints.TryReadSetupTicket(ticketCtx, dp, out _).Should().BeFalse();
    }

    #endregion

    #region ExtendedEndpointsCoverage

    /// <summary>
    /// Verifies remaining <see cref="OverlayEndpoints"/> 503 missing-service branches.
    /// </summary>
    [Fact]
    [Trait("Member", "MapOverlayEndpoints")]
    public async Task OverlayEndpoints_WhenServicesMissing_ReturnsServiceUnavailableAcrossAllRoutes()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        Guid workspaceId = Guid.CreateVersion7();
        Guid overlayId = Guid.CreateVersion7();
        Guid assetId = Guid.CreateVersion7();
        PanelUser user = new() { Id = Guid.CreateVersion7(), DisplayName = "User" };
        Workspace workspace = new() { Id = workspaceId, OwnerUserId = user.Id, Name = "WS", Slug = "ws", PrimaryPlatformId = "twitch" };
        AccessibleWorkspace readyWs = new(workspace, IsOwner: true, [], WorkspaceSessionAuthStatus.Ready);

        WebApplicationBuilder builder = WebApplication.CreateBuilder();
        _ = builder.WebHost.UseKestrel(static opt => opt.Listen(IPAddress.Loopback, 0));
        _ = builder.Services.AddSingleton<IWorkspaceSessionContext>(new StubWorkspaceSessionContext(readyWs));
        _ = builder.Services.AddSingleton<IPermissionService>(new TogglePermissionService(_allOverlayPermissions));
        ConfigureTestPolicies(builder.Services);

        await using WebApplication app = builder.Build();
        _ = app.UseAuthentication();
        _ = app.Use(async (ctx, next) =>
        {
            ctx.User = AuthClaims.BuildClaimsPrincipal(user);
            await next().ConfigureAwait(false);
        });
        _ = app.UseAuthorization();
        _ = app.UseRateLimiter();
        _ = app.MapOverlayEndpoints();
        await app.StartAsync(ct);

        using HttpClient client = new() { BaseAddress = new Uri(GetServerUrl(app)) };
        string baseWs = $"/api/workspaces/{workspaceId:D}/overlays";

        _ = (await client.GetAsync(new Uri($"/overlay/{overlayId:D}/media/{assetId:D}", UriKind.Relative), ct)).StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);
        _ = (await client.GetAsync(new Uri(baseWs, UriKind.Relative), ct)).StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);
        _ = (await client.PostAsJsonAsync(new Uri(baseWs, UriKind.Relative), new { name = "A" }, ct)).StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);
        _ = (await client.GetAsync(new Uri($"{baseWs}/{overlayId:D}", UriKind.Relative), ct)).StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);
        _ = (await client.PutAsJsonAsync(new Uri($"{baseWs}/{overlayId:D}", UriKind.Relative), new { name = "A" }, ct)).StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);
        _ = (await client.DeleteAsync(new Uri($"{baseWs}/{overlayId:D}", UriKind.Relative), ct)).StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);
        _ = (await PostRawAsync(client, $"{baseWs}/{overlayId:D}/duplicate", "{}", "application/json", ct)).StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);
        _ = (await client.GetAsync(new Uri($"{baseWs}/{overlayId:D}/export", UriKind.Relative), ct)).StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);
        _ = (await PostRawAsync(client, $"{baseWs}/import", "{}", "application/json", ct)).StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);
        _ = (await PostRawAsync(client, $"{baseWs}/{overlayId:D}/test", "{}", "application/json", ct)).StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);
    }

    /// <summary>
    /// Verifies remaining <see cref="MfaEndpoints"/> form-parsing, policy-denial, and corrupted/expired state cookie branches.
    /// </summary>
    [Fact]
    [Trait("Member", "MapMfaEndpoints")]
    public async Task MfaEndpoints_WhenPoliciesDeniedOrFormsInvalid_ReturnsExpectedErrors()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        FakeTimeProvider fakeTime = new(_fixedNow);
        IDataProtectionProvider dp = DataProtectionProvider.Create("sa-web-cov-mfa-ext");
        PanelUser user = new() { Id = Guid.CreateVersion7(), DisplayName = "MfaExt" };
        InMemoryPanelUserStore userStore = new([user]);
        InMemoryMfaCredentialStore mfaStore = new();
        MutableMfaPolicyService policy = new(new EffectiveMfaPolicy(MfaMethodAvailability.Disabled, MfaMethodAvailability.Disabled, PanelLoginMfaRequirement.Optional, StepUpSudoPolicy.Optional));
        ClaimsPrincipal elevatedPending = AuthClaims.BuildClaimsPrincipal(user, mfaPending: true, mfaElevatedUntilUtc: _fixedNow + AuthClaims.StepUpWindow);

        WebApplicationBuilder builder = WebApplication.CreateBuilder();
        _ = builder.WebHost.UseKestrel(static opt => opt.Listen(IPAddress.Loopback, 0));
        _ = builder.Services.AddSingleton<TimeProvider>(fakeTime);
        _ = builder.Services.AddSingleton(dp);
        _ = builder.Services.AddAntiforgery();
        _ = builder.Services.AddSingleton<IPanelUserStore>(userStore);
        _ = builder.Services.AddSingleton<IMfaCredentialStore>(mfaStore);
        _ = builder.Services.AddSingleton<IMfaPolicyService>(policy);
        _ = builder.Services.AddSingleton<IWorkspaceStore>(new StubWorkspaceStore([]));
        _ = builder.Services.AddSingleton<IWorkspaceAccessService>(new StubWorkspaceAccessService([]));
        _ = builder.Services.AddSingleton<IInstanceSettingsService>(new StubInstanceSettingsService(new InstanceSettings()));
        _ = builder.Services.AddSingleton<ITotpService>(new SimpleTotpService());
        _ = builder.Services.AddSingleton<IPasskeyHandler<PanelUser>>(new StubPasskeyHandler { TargetUser = user });
        _ = builder.Services.AddScoped<IUserStore<PanelUser>, PanelUserIdentityStore>();
        _ = builder.Services.AddScoped<IUserPasskeyStore<PanelUser>, PanelUserIdentityStore>();
        _ = builder.Services.AddIdentityCore<PanelUser>();
        ConfigureTestPolicies(builder.Services);

        await using WebApplication app = builder.Build();
        _ = app.UseAuthentication();
        _ = app.Use(async (ctx, next) =>
        {
            ctx.User = elevatedPending;
            await next().ConfigureAwait(false);
        });
        _ = app.UseAuthorization();
        _ = app.UseRateLimiter();
        _ = app.MapGet("/__af", static (HttpContext ctx, IAntiforgery af) =>
            Results.Text(af.GetAndStoreTokens(ctx).RequestToken ?? string.Empty));
        _ = app.MapMfaEndpoints();
        await app.StartAsync(ct);

        CookieContainer cookies = new();
        using HttpClientHandler handler = new() { AllowAutoRedirect = false, CookieContainer = cookies, CheckCertificateRevocationList = true };
        using HttpClient client = new(handler) { BaseAddress = new Uri(GetServerUrl(app)) };
        string afToken = await client.GetStringAsync(new Uri("/__af", UriKind.Relative), ct);

        // Policy-disabled 403 branches.
        _ = (await client.PostAsJsonAsync(new Uri("/auth/mfa/passkey/register", UriKind.Relative), new { credentialJson = "{}" }, ct)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        _ = (await client.PostAsJsonAsync(new Uri("/auth/mfa/passkey/verify", UriKind.Relative), new { credentialJson = "{}" }, ct)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        _ = (await PostRawAsync(client, "/auth/mfa/totp/enroll/begin", "{}", "application/json", ct)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        _ = (await client.PostAsJsonAsync(new Uri("/auth/mfa/totp/enroll/confirm", UriKind.Relative), new { code = "123456" }, ct)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        _ = (await client.PostAsJsonAsync(new Uri("/auth/mfa/totp/verify", UriKind.Relative), new { code = "123456" }, ct)).StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // Form parsing: invalid AF & valid form.
        policy.Policy = new EffectiveMfaPolicy(MfaMethodAvailability.Allowed, MfaMethodAvailability.Allowed, PanelLoginMfaRequirement.Optional, StepUpSudoPolicy.Optional);
        _ = (await PostFormAsync(client, "/auth/mfa/passkey/register", [new("credentialJson", "{}")], null, ct)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        _ = (await PostFormAsync(client, "/auth/mfa/totp/verify", [new("code", "123456")], null, ct)).StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // Tampered & corrupted JSON MFA state cookies.
        using FormUrlEncodedContent tamperedContent = new([new("__RequestVerificationToken", afToken), new("credentialJson", "{}")]);
        using HttpRequestMessage tamperedReq = new(HttpMethod.Post, "/auth/mfa/passkey/verify")
        {
            Content = tamperedContent,
            Headers = { { "Cookie", $"{AuthClaims.MfaStateCookieName}=tampered" } },
        };
        _ = (await client.SendAsync(tamperedReq, ct)).StatusCode.Should().Be(HttpStatusCode.BadRequest);

        ITimeLimitedDataProtector mfaProtector = dp.CreateProtector(AuthClaims.MfaStateProtectorPurpose).ToTimeLimitedDataProtector();
        using FormUrlEncodedContent badCookieContent = new([new("__RequestVerificationToken", afToken), new("credentialJson", "{}")]);
        using HttpRequestMessage badJsonCookieReq = new(HttpMethod.Post, "/auth/mfa/passkey/verify")
        {
            Content = badCookieContent,
            Headers = { { "Cookie", $"{AuthClaims.MfaStateCookieName}={mfaProtector.Protect("{bad", TimeSpan.FromMinutes(5))}" } },
        };
        _ = (await client.SendAsync(badJsonCookieReq, ct)).StatusCode.Should().Be(HttpStatusCode.BadRequest);

        using FormUrlEncodedContent emptyCookieContent = new([new("__RequestVerificationToken", afToken), new("credentialJson", "{}")]);
        using HttpRequestMessage missingFieldsCookieReq = new(HttpMethod.Post, "/auth/mfa/passkey/verify")
        {
            Content = emptyCookieContent,
            Headers = { { "Cookie", $"{AuthClaims.MfaStateCookieName}={mfaProtector.Protect("{}", TimeSpan.FromMinutes(5))}" } },
        };
        _ = (await client.SendAsync(missingFieldsCookieReq, ct)).StatusCode.Should().Be(HttpStatusCode.BadRequest);

        elevatedPending = AuthClaims.BuildClaimsPrincipal(user, mfaElevatedUntilUtc: _fixedNow + AuthClaims.StepUpWindow);
        _ = (await PostRawAsync(client, "/auth/mfa/delete", "{bad", "application/json", ct)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    /// <summary>
    /// Verifies remaining <see cref="AuthEndpoints"/> callback flows (<c>link</c>, <c>instance-bot</c>, <c>broadcaster</c>),
    /// login-hint resolution fallbacks, DB-lookup non-owner paths, and passkey form/cookie edge cases.
    /// </summary>
    [Fact]
    [Trait("Member", "MapAuthEndpoints")]
    public async Task AuthEndpoints_WhenRunningSecondaryCallbacksAndFallbacks_HandlesAllFlows()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        FakeTimeProvider fakeTime = new(_fixedNow);
        IDataProtectionProvider dp = DataProtectionProvider.Create("sa-web-cov-auth-ext");

        Guid userId = Guid.CreateVersion7();
        Guid workspaceId = Guid.CreateVersion7();
        Guid nonOwnedWsId = Guid.CreateVersion7();
        PanelUser rootUser = new() { Id = userId, DisplayName = "RootUser", IsRoot = true, IsGlobalAdmin = true };
        PanelUser memberUser = new() { Id = Guid.CreateVersion7(), DisplayName = "Member" };
        UserLoginIdentity memberIdentity = new() { PanelUserId = memberUser.Id, ProviderId = "twitch", ProviderUserId = "mem-1", ProviderUsername = "member_login" };
        Workspace nonOwnedWs = new() { Id = nonOwnedWsId, OwnerUserId = Guid.CreateVersion7(), Name = "Team", Slug = "team", PrimaryPlatformId = "twitch", RequireExternalOidcLogin = true };
        WorkspacePlatform nonOwnedPlat = new() { WorkspaceId = nonOwnedWsId, PlatformId = "twitch", Role = PlatformRole.Primary, CustomClientId = "team-cid" };

        InMemoryPanelUserStore userStore = new([rootUser, memberUser], [memberIdentity]);
        StubWorkspaceStore workspaceStore = new([nonOwnedWs], [nonOwnedPlat]);
        workspaceStore.CustomApps[(nonOwnedWsId, "twitch")] = new PlatformOAuthAppCredentials("team-cid", "team-secret");
        StubOAuthConfigResolver resolver = new() { NextConfig = new ResolvedOAuthClientConfig("twitch", "cid", "sec") };
        StubPlatformOAuthProvider oauthProvider = new("twitch")
        {
            NextToken = new PlatformOAuthTokenResult("at", "rt", _fixedNow.AddHours(1), ["chat:read"], "bearer", null, "tw-root", "root", "Root"),
        };
        StubWorkspaceAccessService accessService = new([new AccessibleWorkspace(nonOwnedWs, IsOwner: false, [], WorkspaceSessionAuthStatus.Ready)]);
        StubInstanceSettingsService settingsService = new(new InstanceSettings());
        TogglePermissionService permissionService = new();
        StubPasskeyHandler passkeyHandler = new() { TargetUser = rootUser };
        ClaimsPrincipal currentPrincipal = AuthClaims.BuildClaimsPrincipal(rootUser, authProvider: "twitch");

        WebApplicationBuilder builder = WebApplication.CreateBuilder();
        _ = builder.WebHost.UseKestrel(static opt => opt.Listen(IPAddress.Loopback, 0));
        _ = builder.Services.AddSingleton<TimeProvider>(fakeTime);
        _ = builder.Services.AddSingleton(dp);
        _ = builder.Services.AddAntiforgery();
        _ = builder.Services.AddSingleton<IPlatformOAuthProvider>(oauthProvider);
        _ = builder.Services.AddSingleton<IInstanceSettingsService>(settingsService);
        _ = builder.Services.AddSingleton<IOAuthClientConfigResolver>(resolver);
        _ = builder.Services.AddSingleton<IWorkspaceStore>(workspaceStore);
        _ = builder.Services.AddSingleton<IPanelUserStore>(userStore);
        _ = builder.Services.AddSingleton<IWorkspaceAccessService>(accessService);
        _ = builder.Services.AddSingleton<IPlatformCredentialStore>(new StubPlatformCredentialStore());
        _ = builder.Services.AddSingleton<IPermissionService>(permissionService);
        _ = builder.Services.AddSingleton<IMfaPolicyService>(new MutableMfaPolicyService(new EffectiveMfaPolicy(MfaMethodAvailability.Allowed, MfaMethodAvailability.Allowed, PanelLoginMfaRequirement.Optional, StepUpSudoPolicy.Optional)));
        _ = builder.Services.AddSingleton<IMfaCredentialStore>(new InMemoryMfaCredentialStore());
        _ = builder.Services.AddSingleton<IExternalOidcProviderStore>(new StubExternalOidcProviderStore());
        _ = builder.Services.AddSingleton<IExternalOidcClient>(new StubExternalOidcClient());
        _ = builder.Services.AddSingleton<IPasskeyHandler<PanelUser>>(passkeyHandler);
        _ = builder.Services.AddScoped<IUserStore<PanelUser>, PanelUserIdentityStore>();
        _ = builder.Services.AddScoped<IUserPasskeyStore<PanelUser>, PanelUserIdentityStore>();
        _ = builder.Services.AddIdentityCore<PanelUser>();
        ConfigureTestPolicies(builder.Services);

        await using WebApplication app = builder.Build();
        _ = app.UseAuthentication();
        _ = app.Use(async (ctx, next) =>
        {
            if (ctx.Request.Headers.ContainsKey("X-Auth"))
            {
                ctx.User = currentPrincipal;
            }
            await next().ConfigureAwait(false);
        });
        _ = app.UseAuthorization();
        _ = app.UseRateLimiter();
        _ = app.MapGet("/__af", static (HttpContext ctx, IAntiforgery af) =>
            Results.Text(af.GetAndStoreTokens(ctx).RequestToken ?? string.Empty));
        _ = app.MapGet("/__hint-no-ws", (HttpContext ctx) =>
        {
            AuthClaims.WriteLoginHintCookie(ctx, dp, new LoginHintPayload(memberUser.Id, WorkspaceId: null, "twitch", memberUser.DisplayName));
            return Results.Ok();
        });
        _ = app.MapAuthEndpoints();
        await app.StartAsync(ct);

        CookieContainer cookies = new();
        using HttpClientHandler handler = new() { AllowAutoRedirect = false, CookieContainer = cookies, CheckCertificateRevocationList = true };
        using HttpClient client = new(handler) { BaseAddress = new Uri(GetServerUrl(app)) };
        string afToken = await client.GetStringAsync(new Uri("/__af", UriKind.Relative), ct);

        // 1. flow=link callback links identity to current user.
        string linkState = await StartFlowAndGetStateAsync(client, "/auth/twitch/login?flow=link&returnUrl=/profile", "X-Auth", ct);
        using HttpRequestMessage linkCb = new(HttpMethod.Get, $"/auth/twitch/callback?code=c1&state={Uri.EscapeDataString(linkState)}");
        linkCb.Headers.Add("X-Auth", "1");
        _ = (await client.SendAsync(linkCb, ct)).Headers.Location!.ToString().Should().Be("/profile");

        // 2. flow=instance-bot callback persists instance token and redirects to /admin/auth.
        string botState = await StartFlowAndGetStateAsync(client, "/auth/twitch/login?flow=instance-bot", "X-Auth", ct);
        using HttpRequestMessage botCb = new(HttpMethod.Get, $"/auth/twitch/callback?code=c2&state={Uri.EscapeDataString(botState)}");
        botCb.Headers.Add("X-Auth", "1");
        _ = (await client.SendAsync(botCb, ct)).Headers.Location!.ToString().Should().Be("/admin/auth");

        // 3. flow=broadcaster without workspaceId -> 400; with inaccessible workspaceId -> 403.
        string bcNoWsState = await StartFlowAndGetStateAsync(client, "/auth/twitch/login?flow=broadcaster", "X-Auth", ct);
        using HttpRequestMessage bcNoWsCb = new(HttpMethod.Get, $"/auth/twitch/callback?code=c3&state={Uri.EscapeDataString(bcNoWsState)}");
        bcNoWsCb.Headers.Add("X-Auth", "1");
        _ = (await client.SendAsync(bcNoWsCb, ct)).StatusCode.Should().Be(HttpStatusCode.BadRequest);

        string bcDenyState = await StartFlowAndGetStateAsync(client, $"/auth/twitch/login?flow=broadcaster&workspaceId={workspaceId:D}", "X-Auth", ct);
        using HttpRequestMessage bcDenyCb = new(HttpMethod.Get, $"/auth/twitch/callback?code=c4&state={Uri.EscapeDataString(bcDenyState)}");
        bcDenyCb.Headers.Add("X-Auth", "1");
        _ = (await client.SendAsync(bcDenyCb, ct)).StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // 4. Login hint without workspaceId falls back through accessible workspaces, and identifier matches accessible workspace.
        _ = await client.GetAsync(new Uri("/__hint-no-ws", UriKind.Relative), ct);
        using HttpResponseMessage hintFallback = await PostFormAsync(client, "/auth/twitch/login", [new("__RequestVerificationToken", afToken), new("useLoginHint", "true")], null, ct);
        _ = hintFallback.StatusCode.Should().Be(HttpStatusCode.Redirect);

        AuthPolicyParser.SetPlatformOAuthAppPolicy(settingsService.Settings, "twitch", InstanceOAuthAppPolicy.RequireStreamerOAuthApp);
        using HttpResponseMessage idAccessible = await PostFormAsync(client, "/auth/twitch/login", [new("__RequestVerificationToken", afToken), new("identifier", "member_login")], null, ct);
        _ = idAccessible.Headers.Location!.ToString().Should().Contain("client_id=team-cid");

        // DB-lookup callback for non-owner denied -> /access-denied; then allowed via permission -> passes.
        string dbState = QueryHelpers.ParseQuery(idAccessible.Headers.Location.Query)["state"].ToString();
        oauthProvider.NextToken = new PlatformOAuthTokenResult("at", PlatformUserId: "stranger-99", PlatformUsername: "stranger", DisplayName: "Stranger");
        _ = (await client.GetAsync(new Uri($"/auth/twitch/callback?code=c5&state={Uri.EscapeDataString(dbState)}", UriKind.Relative), ct)).Headers.Location!.ToString().Should().Be("/access-denied");

        permissionService.AllowAll([BuiltInPermissionKeys.UiPanelAccess]);
        using HttpResponseMessage idAgain = await PostFormAsync(client, "/auth/twitch/login", [new("__RequestVerificationToken", afToken), new("identifier", "team")], null, ct);
        string dbState2 = QueryHelpers.ParseQuery(idAgain.Headers.Location!.Query)["state"].ToString();
        HttpResponseMessage oidcWsCb = await client.GetAsync(new Uri($"/auth/twitch/callback?code=c6&state={Uri.EscapeDataString(dbState2)}", UriKind.Relative), ct);
        _ = oidcWsCb.Headers.Location!.ToString().Should().Be("/login?error=workspace_oidc_required");

        // 5. Passkey form parsing & tampered/empty/raw JSON branches.
        _ = (await PostFormAsync(client, "/auth/passkey/login", [new("credentialJson", "{}")], null, ct)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        _ = (await PostRawAsync(client, "/auth/passkey/login", " ", "application/json", ct)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        _ = (await PostRawAsync(client, "/auth/passkey/login", "[]", "application/json", ct)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        _ = (await PostRawAsync(client, "/auth/passkey/login", "{\"id\":\"raw\"}", "application/json", ct)).StatusCode.Should().Be(HttpStatusCode.BadRequest);

        using FormUrlEncodedContent tamperedPkContent = new([new("__RequestVerificationToken", afToken), new("credentialJson", "{}")]);
        using HttpRequestMessage tamperedPkCookie = new(HttpMethod.Post, "/auth/passkey/login")
        {
            Content = tamperedPkContent,
            Headers = { { "Cookie", $"{AuthClaims.PasskeyLoginStateCookieName}=tampered" } },
        };
        _ = (await client.SendAsync(tamperedPkCookie, ct)).StatusCode.Should().Be(HttpStatusCode.BadRequest);

        ITimeLimitedDataProtector pkProtector = dp.CreateProtector(AuthClaims.PasskeyLoginStateProtectorPurpose).ToTimeLimitedDataProtector();
        using FormUrlEncodedContent badPkContent = new([new("__RequestVerificationToken", afToken), new("credentialJson", "{}")]);
        using HttpRequestMessage badJsonPkCookie = new(HttpMethod.Post, "/auth/passkey/login")
        {
            Content = badPkContent,
            Headers = { { "Cookie", $"{AuthClaims.PasskeyLoginStateCookieName}={pkProtector.Protect("{bad", TimeSpan.FromMinutes(5))}" } },
        };
        _ = (await client.SendAsync(badJsonPkCookie, ct)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    #endregion

    #region OverlayCspBuilder

    /// <summary>
    /// Verifies <see cref="OverlayCspBuilder"/> handles malformed definitions, external font URLs,
    /// component CSS font references, <c>raid_clip_player</c>, <c>bits_cup</c>, and <c>flying_emotes</c>
    /// provider arrays and boolean flag variants.
    /// </summary>
    [Fact]
    [Trait("Member", "Build")]
    public void OverlayCspBuilder_WhenBuildingAcrossComponentAndMalformedInputs_ProducesScopedDirectives()
    {
        OverlayCspBuilder builder = new();

        _ = OverlayCspBuilder.DeserializeExternalFontUrls(null).Should().BeEmpty();
        _ = OverlayCspBuilder.DeserializeExternalFontUrls("   ").Should().BeEmpty();
        _ = OverlayCspBuilder.DeserializeExternalFontUrls("{not-json").Should().BeEmpty();
        _ = OverlayCspBuilder.DeserializeExternalFontUrls("[\"\", \"https://fonts.googleapis.com/css2?family=Inter\"]")
            .Should().ContainSingle();

        WorkspaceOverlay malformedOverlay = new()
        {
            Id = Guid.CreateVersion7(),
            WorkspaceId = Guid.CreateVersion7(),
            Name = "Malformed",
            Slug = "malformed",
            DefinitionJson = "{invalid",
            ExternalFontUrlsJson = "[]",
            CustomCss = null,
        };
        string emptyCsp = builder.Build(malformedOverlay, externalFontsGranted: false);
        _ = emptyCsp.Should().Contain("frame-src 'none'").And.Contain("style-src 'self';").And.Contain("font-src 'self';");

        WorkspaceOverlay blankDefOverlay = new()
        {
            Id = Guid.CreateVersion7(),
            WorkspaceId = Guid.CreateVersion7(),
            Name = "Blank",
            Slug = "blank",
            DefinitionJson = string.Empty,
        };
        _ = builder.Build(blankDefOverlay, externalFontsGranted: false).Should().Contain("default-src 'self'");

        OverlayDefinitionDocument doc = new()
        {
            Components =
            [
                new OverlayComponentDefinition
                {
                    Id = Guid.CreateVersion7(),
                    ComponentType = "raid_clip_player",
                    CustomCss = "@import url('https://fonts.gstatic.com/s/font.woff2');",
                },
                new OverlayComponentDefinition
                {
                    Id = Guid.CreateVersion7(),
                    ComponentType = "bits_cup",
                },
                new OverlayComponentDefinition
                {
                    Id = Guid.CreateVersion7(),
                    ComponentType = "flying_emotes",
                    ConfigJson = null!,
                },
                new OverlayComponentDefinition
                {
                    Id = Guid.CreateVersion7(),
                    ComponentType = "flying_emotes",
                    ConfigJson = "[]",
                },
                new OverlayComponentDefinition
                {
                    Id = Guid.CreateVersion7(),
                    ComponentType = "flying_emotes",
                    ConfigJson = "{broken",
                },
                new OverlayComponentDefinition
                {
                    Id = Guid.CreateVersion7(),
                    ComponentType = "flying_emotes",
                    ConfigJson = "{\"allowedProviders\":[42,\"\",\"twitch\",\"frankerfacez\",\"betterttv\",\"seventv\"]}",
                },
                new OverlayComponentDefinition
                {
                    Id = Guid.CreateVersion7(),
                    ComponentType = "flying_emotes",
                    ConfigJson = "{\"providers\":[\"ffz\",\"bttv\",\"7tv\"]}",
                },
                new OverlayComponentDefinition
                {
                    Id = Guid.CreateVersion7(),
                    ComponentType = "flying_emotes",
                    ConfigJson = "{\"twitchEnabled\":true,\"enableFfz\":true,\"bttvEnabled\":true,\"enable7tv\":true}",
                },
            ],
        };

        string csp = builder.Build(doc, externalFontsGranted: true);
        _ = csp.Should()
            .Contain("https://clips.twitch.tv")
            .And.Contain("https://fonts.googleapis.com")
            .And.Contain("https://fonts.gstatic.com")
            .And.Contain("https://static-cdn.jtvnw.net")
            .And.Contain("https://cdn.frankerfacez.com")
            .And.Contain("https://cdn.betterttv.net")
            .And.Contain("https://cdn.7tv.app");
    }

    #endregion

    #region OverlaySessionCookieService

    /// <summary>
    /// Verifies <see cref="OverlaySessionCookieService"/> rejects empty identifiers, empty values,
    /// tampered ciphertext, and malformed decrypted JSON payloads.
    /// </summary>
    [Fact]
    [Trait("Member", "CreateSessionCookie")]
    public void OverlaySessionCookieService_WhenGivenInvalidInputsOrTamperedValues_ThrowsOrReturnsNull()
    {
        FakeTimeProvider fakeTime = new(_fixedNow);
        IDataProtectionProvider dp = DataProtectionProvider.Create("sa-web-cov-cookie");
        OverlaySessionCookieService service = new(dp, fakeTime);

        Guid overlayId = Guid.CreateVersion7();
        Guid workspaceId = Guid.CreateVersion7();
        Guid tokenId = Guid.CreateVersion7();

        Action emptyOverlay = () => _ = service.CreateSessionCookie(Guid.Empty, workspaceId, tokenId);
        Action emptyWorkspace = () => _ = service.CreateSessionCookie(overlayId, Guid.Empty, tokenId);
        Action emptyToken = () => _ = service.CreateSessionCookie(overlayId, workspaceId, Guid.Empty);
        _ = emptyOverlay.Should().Throw<ArgumentException>().WithParameterName("overlayId");
        _ = emptyWorkspace.Should().Throw<ArgumentException>().WithParameterName("workspaceId");
        _ = emptyToken.Should().Throw<ArgumentException>().WithParameterName("tokenId");

        _ = service.Unprotect(null).Should().BeNull();
        _ = service.Unprotect("   ").Should().BeNull();
        _ = service.Unprotect("not-protected").Should().BeNull();

        string badJsonCookie = dp.CreateProtector(OverlaySessionCookieService.ProtectorPurpose).Protect("{bad-json");
        _ = service.Unprotect(badJsonCookie).Should().BeNull();
    }

    #endregion

    #region OverlayResolverHelper

    /// <summary>
    /// Verifies <see cref="OverlayResolverHelper"/> direction resolution, overlay lookup guards,
    /// malformed JSON fallback, pinned poll loading, vote tallying, and hidden-results projection.
    /// </summary>
    [Fact]
    [Trait("Member", "ResolveDirection")]
    public async Task OverlayResolverHelper_WhenResolvingSnapshotsAndPolls_HandlesAllEdgeBranches()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;

        _ = OverlayResolverHelper.ResolveDirection(null).Should().Be("ltr");
        _ = OverlayResolverHelper.ResolveDirection("   ").Should().Be("ltr");
        _ = OverlayResolverHelper.ResolveDirection("ar-SA").Should().Be("rtl");
        _ = OverlayResolverHelper.ResolveDirection("en-US").Should().Be("ltr");
        _ = OverlayResolverHelper.ResolveDirection("ar-INVALID_CULTURE_99").Should().Be("rtl");
        _ = OverlayResolverHelper.ResolveDirection("he-INVALID_CULTURE_99").Should().Be("rtl");
        _ = OverlayResolverHelper.ResolveDirection("fa-INVALID_CULTURE_99").Should().Be("rtl");
        _ = OverlayResolverHelper.ResolveDirection("ur-INVALID_CULTURE_99").Should().Be("rtl");
        _ = OverlayResolverHelper.ResolveDirection("zz-INVALID_CULTURE_99").Should().Be("ltr");

        Guid workspaceId = Guid.CreateVersion7();
        Guid overlayId = Guid.CreateVersion7();
        Guid pinnedPollId = Guid.CreateVersion7();
        Guid livePollId = Guid.CreateVersion7();
        Guid optionAId = Guid.CreateVersion7();
        Guid optionBId = Guid.CreateVersion7();

        await using ServiceProvider emptySp = new ServiceCollection().BuildServiceProvider();
        _ = (await OverlayResolverHelper.ResolveOverlayByIdAsync(emptySp, Guid.Empty, ct)).Should().BeNull();
        _ = (await OverlayResolverHelper.ResolveOverlayByIdAsync(emptySp, overlayId, ct)).Should().BeNull();

        WorkspacePoll livePoll = new()
        {
            Id = livePollId,
            WorkspaceId = workspaceId,
            Title = "Live Poll",
            Slug = "live-poll",
            IsPrimary = true,
            Status = EngagementInstanceStatus.Open,
            ResultsVisibility = PollResultsVisibility.Live,
            Options =
            {
                new WorkspacePollOption { Id = optionAId, WorkspaceId = workspaceId, PollId = livePollId, OptionNumber = 1, Label = "A", NormalizedLabel = "a" },
                new WorkspacePollOption { Id = optionBId, WorkspaceId = workspaceId, PollId = livePollId, OptionNumber = 2, Label = "B", NormalizedLabel = "b" },
            },
            Votes =
            {
                new WorkspacePollVote { Id = Guid.CreateVersion7(), WorkspaceId = workspaceId, PollId = livePollId, OptionId = optionAId, PlatformId = "twitch", PlatformUserId = "u1", DisplayName = "U1" },
                new WorkspacePollVote { Id = Guid.CreateVersion7(), WorkspaceId = workspaceId, PollId = livePollId, OptionId = optionAId, PlatformId = "twitch", PlatformUserId = "u2", DisplayName = "U2" },
                new WorkspacePollVote { Id = Guid.CreateVersion7(), WorkspaceId = workspaceId, PollId = livePollId, OptionId = optionBId, PlatformId = "twitch", PlatformUserId = "u3", DisplayName = "U3" },
            },
        };

        Guid hiddenOptId = Guid.CreateVersion7();
        WorkspacePoll pinnedHiddenPoll = new()
        {
            Id = pinnedPollId,
            WorkspaceId = workspaceId,
            Title = "Hidden Poll",
            Slug = "hidden-poll",
            Status = EngagementInstanceStatus.Open,
            ResultsVisibility = PollResultsVisibility.AfterClose,
            Options =
            {
                new WorkspacePollOption { Id = hiddenOptId, WorkspaceId = workspaceId, PollId = pinnedPollId, OptionNumber = 1, Label = "Secret", NormalizedLabel = "secret" },
            },
            Votes =
            {
                new WorkspacePollVote { Id = Guid.CreateVersion7(), WorkspaceId = workspaceId, PollId = pinnedPollId, OptionId = hiddenOptId, PlatformId = "twitch", PlatformUserId = "u4", DisplayName = "U4" },
            },
        };

        Workspace workspace = new()
        {
            Id = workspaceId,
            OwnerUserId = Guid.CreateVersion7(),
            Name = "Resolver WS",
            Slug = "resolver-ws",
            PrimaryPlatformId = "twitch",
            BotCulture = "ar-SA",
            TimeZoneId = "UTC",
        };

        WorkspaceOverlay emptyDefOverlay = new()
        {
            Id = overlayId,
            WorkspaceId = workspaceId,
            Name = "EmptyDef",
            Slug = "empty-def",
            DefinitionJson = string.Empty,
        };
        WorkspaceOverlay badDefOverlay = new()
        {
            Id = Guid.CreateVersion7(),
            WorkspaceId = workspaceId,
            Name = "BadDef",
            Slug = "bad-def",
            DefinitionJson = "{malformed",
        };

        OverlayDefinitionDocument richDoc = new()
        {
            Components =
            [
                new OverlayComponentDefinition { Id = Guid.Empty, ComponentType = "text", CustomCss = ".skip{color:red;}" },
                new OverlayComponentDefinition { Id = Guid.CreateVersion7(), ComponentType = "poll_prediction", ConfigJson = string.Empty },
                new OverlayComponentDefinition { Id = Guid.CreateVersion7(), ComponentType = "poll_prediction", ConfigJson = "[]" },
                new OverlayComponentDefinition { Id = Guid.CreateVersion7(), ComponentType = "poll_prediction", ConfigJson = "{bad" },
                new OverlayComponentDefinition { Id = Guid.CreateVersion7(), ComponentType = "poll_prediction", ConfigJson = $"{{\"pollId\":\"{pinnedPollId:D}\"}}" },
            ],
        };
        WorkspaceOverlay richOverlay = new()
        {
            Id = Guid.CreateVersion7(),
            WorkspaceId = workspaceId,
            Name = "Rich",
            Slug = "rich",
            DefinitionJson = OverlayJson.SerializeDefinition(richDoc),
        };

        ServiceCollection services = new();
        _ = services.AddSingleton<IWorkspaceStore>(new StubWorkspaceStore([workspace]));
        _ = services.AddSingleton<IPollService>(new StubPollService([livePoll, pinnedHiddenPoll]));
        _ = services.AddSingleton<TimeProvider>(new FakeTimeProvider(_fixedNow));
        await using ServiceProvider sp = services.BuildServiceProvider();

        OverlaySnapshotDto emptySnap = await OverlayResolverHelper.BuildSnapshotAsync(sp, emptyDefOverlay, workspace: null, ct);
        _ = emptySnap.Direction.Should().Be("rtl");

        OverlaySnapshotDto badSnap = await OverlayResolverHelper.BuildSnapshotAsync(sp, badDefOverlay, workspace, ct);
        _ = badSnap.Definition.Components.Should().BeEmpty();

        OverlaySnapshotDto richSnap = await OverlayResolverHelper.BuildSnapshotAsync(sp, richOverlay, workspace, ct);
        _ = richSnap.Polls.Should().HaveCount(2);
        OverlayPollSnapshotDto liveDto = richSnap.Polls.Should().ContainSingle(p => p.PollId == livePollId).Subject;
        _ = liveDto.TotalVotes.Should().Be(3);
        _ = liveDto.ResultsVisible.Should().BeTrue();
        _ = liveDto.Options[0].VoteCount.Should().Be(2);
        OverlayPollSnapshotDto hiddenDto = richSnap.Polls.Should().ContainSingle(p => p.PollId == pinnedPollId).Subject;
        _ = hiddenDto.ResultsVisible.Should().BeFalse();
        _ = hiddenDto.TotalVotes.Should().Be(0);
        _ = hiddenDto.Options[0].VoteCount.Should().Be(0);
    }

    #endregion

    #region OverlayClusterBridgeHostedService

    /// <summary>
    /// Verifies <see cref="OverlayClusterBridgeHostedService"/> routes remote alert, text-alert, and sound dispatches,
    /// isolates delivery exceptions, filters self-origin and unowned shard queue mutations, drains queued work,
    /// and handles <see cref="OverlayClusterBridgeHostedService.StopAsync"/> and double disposal cleanly.
    /// </summary>
    [Fact]
    [Trait("Member", "StartAsync")]
    public async Task OverlayClusterBridgeHostedService_WhenProcessingRemoteClusterEvents_DispatchesAndIsolatesErrors()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        Guid workspaceId = Guid.CreateVersion7();
        Guid unownedWorkspaceId = Guid.CreateVersion7();
        DispatchingEventBus eventBus = new();
        RecordingOverlayHubContext hubContext = new();
        StubNodeTopology sinkTopology = new("sink-node-1", NodeMode.Sink, 0, 2);
        StubShardRouter shardRouter = new(workspaceId);
        TaskCompletionSource<Guid> drainedTcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
        CallbackAnnouncementQueueService queueService = new(id =>
        {
            _ = drainedTcs.TrySetResult(id);
            return ValueTask.FromResult(1);
        });

        using OverlayClusterBridgeHostedService bridge = new(eventBus, hubContext, sinkTopology, queueService, shardRouter);
        await bridge.StartAsync(ct);

        // Ignored self-origin and empty-workspace alert dispatches.
        await eventBus.PublishAsync(new ClusterOverlayAlertDispatchEvent(Guid.Empty, "alert", "a.webm", null, null, 2d, 1d, null, "other-node"), ct);
        await eventBus.PublishAsync(new ClusterOverlayAlertDispatchEvent(workspaceId, "alert", "a.webm", null, null, 2d, 1d, null, "sink-node-1"), ct);

        // Valid alert, alert_text, and sound dispatches.
        await eventBus.PublishAsync(new ClusterOverlayAlertDispatchEvent(workspaceId, "alert", "cheer.webm", "Nice!", null, -1d, 2d, ".x { color: green; }", "other-node"), ct);
        await eventBus.PublishAsync(new ClusterOverlayAlertDispatchEvent(workspaceId, "alert_text", null, "Banner", null, 0d, 1d, ".y { color: blue; }", "other-node"), ct);
        await eventBus.PublishAsync(new ClusterOverlayAlertDispatchEvent(workspaceId, "sound", null, null, "horn", 1d, -1d, null, "other-node"), ct);
        await eventBus.PublishAsync(new ClusterOverlayAlertDispatchEvent(workspaceId, "alert_text", null, "   ", null, 1d, 1d, null, "other-node"), ct);
        await eventBus.PublishAsync(new ClusterOverlayAlertDispatchEvent(workspaceId, "sound", null, null, "   ", 1d, 1d, null, "other-node"), ct);

        _ = hubContext.Alerts.Should().ContainSingle();
        _ = hubContext.TextAlerts.Should().ContainSingle();
        _ = hubContext.Sounds.Should().ContainSingle();

        // Ignored queue events (empty workspace, self-origin, unowned shard).
        await eventBus.PublishAsync(new ClusterAnnouncementQueueChangedEvent(Guid.Empty, "ch", "enqueue", "other-node", _fixedNow), ct);
        await eventBus.PublishAsync(new ClusterAnnouncementQueueChangedEvent(workspaceId, "ch", "enqueue", "sink-node-1", _fixedNow), ct);
        await eventBus.PublishAsync(new ClusterAnnouncementQueueChangedEvent(unownedWorkspaceId, "ch", "enqueue", "other-node", _fixedNow), ct);

        // Owned shard queue event drains on background worker.
        await eventBus.PublishAsync(new ClusterAnnouncementQueueChangedEvent(workspaceId, "ch", "enqueue", "other-node", _fixedNow), ct);
        Guid drainedWorkspaceId = await drainedTcs.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);
        _ = drainedWorkspaceId.Should().Be(workspaceId);

        // Throwing queue drain is isolated without crashing the loop.
        TaskCompletionSource<Guid> errorTcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
        queueService.Callback = id =>
        {
            _ = errorTcs.TrySetResult(id);
            throw new InvalidOperationException("drain boom");
        };
        await eventBus.PublishAsync(new ClusterAnnouncementQueueChangedEvent(workspaceId, "ch", "resume", "other-node", _fixedNow), ct);
        _ = await errorTcs.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);

        await bridge.StopAsync(ct);
        bridge.Dispose();
        bridge.Dispose();

        // Throwing hub delivery is isolated and logged.
        DispatchingEventBus errBus = new();
        ThrowingOverlayHubContext throwingHub = new();
        using OverlayClusterBridgeHostedService errBridge = new(errBus, throwingHub, sinkTopology);
        await errBridge.StartAsync(ct);
        Func<Task> act = async () => await errBus.PublishAsync(
            new ClusterOverlayAlertDispatchEvent(workspaceId, "alert", "boom.webm", "Oops", null, 2d, 0.5d, null, "other-node"),
            ct).ConfigureAwait(false);
        _ = await act.Should().NotThrowAsync();
        await errBridge.StopAsync(ct);
    }

    #endregion

    #region PermissionRevocationCircuitHandler

    /// <summary>
    /// Verifies <see cref="PermissionRevocationCircuitHandler"/> subscribes on open, refreshes workspace
    /// context and forces revalidation on matching events, ignores excluded sessions and other users,
    /// and unsubscribes cleanly on close and repeated disposal.
    /// </summary>
    [Fact]
    [Trait("Member", "OnCircuitOpenedAsync")]
    public async Task PermissionRevocationCircuitHandler_WhenEventsFire_RevalidatesMatchingSessionsAndDisposesCleanly()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        Guid userId = Guid.CreateVersion7();
        Guid sessionId = Guid.CreateVersion7();
        PanelUser user = new() { Id = userId, DisplayName = "CircuitUser" };
        ClaimsPrincipal authed = AuthClaims.BuildClaimsPrincipal(user, sessionId: sessionId);

        InMemoryPanelUserStore userStore = new([user]);
        StubPanelSessionService sessionService = new() { IsValid = false };
        ServiceCollection services = new();
        _ = services.AddSingleton<IPanelSessionService>(sessionService);
        _ = services.AddSingleton<IPanelUserStore>(userStore);
        await using ServiceProvider sp = services.BuildServiceProvider();

        using RevalidatingPanelAuthenticationStateProvider authProvider = new(NullLoggerFactory.Instance, sp.GetRequiredService<IServiceScopeFactory>());
        authProvider.SetAuthenticationState(Task.FromResult(new AuthenticationState(authed)));
        DispatchingEventBus eventBus = new();

        using PermissionRevocationCircuitHandler handler = new(authProvider, eventBus);
        await handler.OnCircuitOpenedAsync(null!, ct);

        // Other user ignored.
        await eventBus.PublishAsync(new UserSessionsRevokedEvent(Guid.CreateVersion7()), ct);
        _ = (await authProvider.GetAuthenticationStateAsync()).User.Identity?.IsAuthenticated.Should().BeTrue();

        // Excluded matching session ignored.
        await eventBus.PublishAsync(new UserSessionsRevokedEvent(userId, ExcludedSessionId: sessionId), ct);
        _ = (await authProvider.GetAuthenticationStateAsync()).User.Identity?.IsAuthenticated.Should().BeTrue();

        // Matching revocation forces revalidation and clears revoked session.
        await eventBus.PublishAsync(new UserSessionsRevokedEvent(userId), ct);
        _ = (await authProvider.GetAuthenticationStateAsync()).User.Identity?.IsAuthenticated.Should().BeFalse();

        // Permissions invalidation also runs cleanly.
        await eventBus.PublishAsync(new PermissionsInvalidatedEvent(null), ct);

        await handler.OnCircuitClosedAsync(null!, ct);
        handler.Dispose();
    }

    #endregion

    #region KestrelBoundPortsProvider

    /// <summary>
    /// Verifies <see cref="KestrelBoundPortsProvider.GetBoundPorts"/> handles empty addresses,
    /// blank addresses, unix socket paths, zero-port bindings, and valid TCP ports.
    /// </summary>
    [Fact]
    [Trait("Member", "GetBoundPorts")]
    public void KestrelBoundPortsProvider_WhenGivenMixedServerAddresses_ReturnsOnlyValidSortedTcpPorts()
    {
        using StubServerWithAddresses server = new(["", "   ", "unix:/tmp/sa.sock", "http://127.0.0.1:0"]);
        ServiceCollection emptyServices = new();
        _ = emptyServices.AddSingleton<IServer>(server);
        using ServiceProvider emptySp = emptyServices.BuildServiceProvider();
        KestrelBoundPortsProvider emptyProvider = new(emptySp);
        _ = emptyProvider.GetBoundPorts().Should().BeEmpty();

        server.Addresses.Add("https://127.0.0.1:8443");
        server.Addresses.Add("http://[::1]:8080");
        _ = emptyProvider.GetBoundPorts().Should().Equal(8080, 8443);
    }

    #endregion

    #region MapWorkspaceExportEndpoints

    /// <summary>
    /// Verifies <see cref="WorkspaceExportEndpoints.MapWorkspaceExportEndpoints"/> enforces authentication,
    /// MFA-pending checks, <c>workspaceId</c> validation, cookie and platform workspace preference selection,
    /// <see cref="IWorkspaceSessionContext"/> fallback authorization, and <c>503</c> responses when optional services are absent.
    /// </summary>
    [Fact]
    [Trait("Member", "MapWorkspaceExportEndpoints")]
    public async Task WorkspaceExportEndpoints_WhenCalledAcrossAuthAndSelectionBranches_ReturnsExpectedStatuses()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        Action nullMap = () => WorkspaceExportEndpoints.MapWorkspaceExportEndpoints(null!);
        _ = nullMap.Should().Throw<ArgumentNullException>().WithParameterName("endpoints");

        PanelUser user = new() { Id = Guid.CreateVersion7(), DisplayName = "Exporter" };
        InMemoryPanelUserStore userStore = new([user]);
        Workspace wsA = new() { Id = Guid.CreateVersion7(), OwnerUserId = user.Id, Name = "WS A", Slug = "ws-a", PrimaryPlatformId = "kick" };
        Workspace wsB = new() { Id = Guid.CreateVersion7(), OwnerUserId = user.Id, Name = "WS B", Slug = "ws-b", PrimaryPlatformId = "twitch" };
        StubWorkspaceAccessService accessService = new(
        [
            new AccessibleWorkspace(wsA, IsOwner: false, [], WorkspaceSessionAuthStatus.Ready),
            new AccessibleWorkspace(wsB, IsOwner: true, [], WorkspaceSessionAuthStatus.Ready),
        ]);
        TogglePermissionService permissions = new([BuiltInPermissionKeys.UiLocalizationView, BuiltInPermissionKeys.UiDatastoreView, BuiltInPermissionKeys.UiWorkspaceBackup]);

        ClaimsPrincipal? currentPrincipal = AuthClaims.BuildClaimsPrincipal(user, authProvider: "twitch");

        WebApplicationBuilder builder = WebApplication.CreateBuilder();
        _ = builder.WebHost.UseKestrel(static opt => opt.Listen(IPAddress.Loopback, 0));
        ConfigureTestPolicies(builder.Services);
        _ = builder.Services.AddSingleton<IPanelUserStore>(userStore);
        _ = builder.Services.AddSingleton<IWorkspaceAccessService>(accessService);
        _ = builder.Services.AddSingleton<IPermissionService>(permissions);

        await using WebApplication app = builder.Build();
        _ = app.UseAuthentication();
        _ = app.Use(async (ctx, next) =>
        {
            if (ctx.Request.Headers.ContainsKey("X-Auth") && currentPrincipal is not null)
            {
                ctx.User = currentPrincipal;
            }
            await next().ConfigureAwait(false);
        });
        _ = app.UseAuthorization();
        _ = app.MapWorkspaceExportEndpoints();
        await app.StartAsync(ct);

        using HttpClientHandler handler = new() { AllowAutoRedirect = false, UseCookies = false, CheckCertificateRevocationList = true };
        using HttpClient client = new(handler) { BaseAddress = new Uri(GetServerUrl(app)) };

        // Unauthenticated -> 401.
        _ = (await client.GetAsync(new Uri("/workspace/localization/export", UriKind.Relative), ct)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        // Invalid workspaceId -> 400.
        using HttpRequestMessage badWsReq = new(HttpMethod.Get, "/workspace/localization/export?workspaceId=not-a-guid");
        badWsReq.Headers.Add("X-Auth", "1");
        _ = (await client.SendAsync(badWsReq, ct)).StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // Unknown workspaceId -> 403.
        using HttpRequestMessage unknownWsReq = new(HttpMethod.Get, $"/workspace/localization/export?workspaceId={Guid.CreateVersion7():D}");
        unknownWsReq.Headers.Add("X-Auth", "1");
        _ = (await client.SendAsync(unknownWsReq, ct)).StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // Cookie preference selects wsA; missing archive service returns 503.
        using HttpRequestMessage cookieReq = new(HttpMethod.Get, "/workspace/localization/export");
        cookieReq.Headers.Add("X-Auth", "1");
        cookieReq.Headers.Add("Cookie", $"{AuthClaims.WorkspaceCookieName}={wsA.Id:D}");
        _ = (await client.SendAsync(cookieReq, ct)).StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);

        // Owned primary platform preference selects wsB; missing datastore/backup services return 503.
        using HttpRequestMessage dsReq = new(HttpMethod.Get, "/workspace/datastore/files/notes.txt/download");
        dsReq.Headers.Add("X-Auth", "1");
        _ = (await client.SendAsync(dsReq, ct)).StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);

        using HttpRequestMessage backupReq = new(HttpMethod.Get, "/workspace/backup/jobs");
        backupReq.Headers.Add("X-Auth", "1");
        _ = (await client.SendAsync(backupReq, ct)).StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);

        // No accessible workspaces -> 404.
        List<AccessibleWorkspace> saved = accessService.Workspaces;
        accessService.Workspaces = [];
        using HttpRequestMessage noWsReq = new(HttpMethod.Get, "/workspace/localization/export");
        noWsReq.Headers.Add("X-Auth", "1");
        _ = (await client.SendAsync(noWsReq, ct)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        accessService.Workspaces = saved;

        // Missing user record in store -> 401 challenge.
        currentPrincipal = AuthClaims.BuildClaimsPrincipal(new PanelUser { Id = Guid.CreateVersion7(), DisplayName = "Ghost" });
        using HttpRequestMessage ghostReq = new(HttpMethod.Get, "/workspace/localization/export");
        ghostReq.Headers.Add("X-Auth", "1");
        _ = (await client.SendAsync(ghostReq, ct)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        // Session context fallback when user/access stores are absent.
        WebApplicationBuilder fallbackBuilder = WebApplication.CreateBuilder();
        _ = fallbackBuilder.WebHost.UseKestrel(static opt => opt.Listen(IPAddress.Loopback, 0));
        ConfigureTestPolicies(fallbackBuilder.Services);
        _ = fallbackBuilder.Services.AddSingleton<IWorkspaceSessionContext>(new StubWorkspaceSessionContext(new AccessibleWorkspace(wsA, IsOwner: true, [], WorkspaceSessionAuthStatus.Ready)));
        _ = fallbackBuilder.Services.AddSingleton<IPermissionService>(permissions);
        await using WebApplication fallbackApp = fallbackBuilder.Build();
        _ = fallbackApp.UseAuthentication();
        _ = fallbackApp.Use(async (ctx, next) =>
        {
            if (ctx.Request.Headers.ContainsKey("X-Auth"))
            {
                ctx.User = AuthClaims.BuildClaimsPrincipal(user);
            }
            await next().ConfigureAwait(false);
        });
        _ = fallbackApp.UseAuthorization();
        _ = fallbackApp.MapWorkspaceExportEndpoints();
        await fallbackApp.StartAsync(ct);

        using HttpClient fallbackClient = new(handler) { BaseAddress = new Uri(GetServerUrl(fallbackApp)) };
        using HttpRequestMessage fbMismatch = new(HttpMethod.Get, $"/workspace/localization/export?workspaceId={wsB.Id:D}");
        fbMismatch.Headers.Add("X-Auth", "1");
        _ = (await fallbackClient.SendAsync(fbMismatch, ct)).StatusCode.Should().Be(HttpStatusCode.Forbidden);

        using HttpRequestMessage fbMatch = new(HttpMethod.Get, $"/workspace/localization/export?workspaceId={wsA.Id:D}");
        fbMatch.Headers.Add("X-Auth", "1");
        _ = (await fallbackClient.SendAsync(fbMatch, ct)).StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);
    }

    #endregion

    #region TestDoubles

    /// <summary>
    /// Starts an OAuth flow and extracts the generated <c>state</c> query parameter from the redirect URI.
    /// </summary>
    /// <param name="client">The target HTTP client.</param>
    /// <param name="url">The relative flow initiation URL.</param>
    /// <param name="authHeaderName">Optional auth header name to send.</param>
    /// <param name="ct">A cancellation token.</param>
    /// <returns>The OAuth <c>state</c> query parameter value.</returns>
    private static async Task<string> StartFlowAndGetStateAsync(
        HttpClient client,
        string url,
        string? authHeaderName,
        CancellationToken ct)
    {
        using HttpRequestMessage request = new(HttpMethod.Get, url);
        if (!string.IsNullOrWhiteSpace(authHeaderName))
        {
            request.Headers.Add(authHeaderName, "1");
        }
        using HttpResponseMessage response = await client.SendAsync(request, ct).ConfigureAwait(false);
        return QueryHelpers.ParseQuery(response.Headers.Location!.Query)["state"].ToString();
    }

    /// <summary>
    /// Stub <see cref="HubCallerContext"/> exposing an authenticated <see cref="ClaimsPrincipal"/>.
    /// </summary>
    /// <param name="connectionId">The connection identifier.</param>
    /// <param name="user">The authenticated user principal.</param>
    /// <param name="ct">The abort cancellation token.</param>
    private sealed class StubPrincipalHubCallerContext(string connectionId, ClaimsPrincipal user, CancellationToken ct) : HubCallerContext
    {
        /// <summary>
        /// Per-connection items dictionary.
        /// </summary>
        private readonly Dictionary<object, object?> _items = [];

        /// <summary>
        /// Per-connection feature collection.
        /// </summary>
        private readonly FeatureCollection _features = new();

        /// <inheritdoc/>
        public override string ConnectionId => connectionId;

        /// <inheritdoc/>
        public override string? UserIdentifier => user.FindFirstValue(ClaimTypes.NameIdentifier);

        /// <inheritdoc/>
        public override ClaimsPrincipal? User => user;

        /// <inheritdoc/>
        public override IDictionary<object, object?> Items => this._items;

        /// <inheritdoc/>
        public override IFeatureCollection Features => this._features;

        /// <inheritdoc/>
        public override CancellationToken ConnectionAborted => ct;

        /// <inheritdoc/>
        public override void Abort()
        {
        }
    }

    /// <summary>
    /// Stub <see cref="ICountdownTimerService"/> supporting event raising, snapshot lookups, and fault injection.
    /// </summary>
    /// <param name="workspaceId">The default workspace identifier.</param>
    /// <param name="timerId">The default timer identifier.</param>
    private sealed class StubCountdownTimerService(Guid workspaceId, Guid timerId) : ICountdownTimerService
    {
        /// <summary>
        /// Backing snapshot entity.
        /// </summary>
        private readonly CountdownTimerSnapshot _snapshot = new(
            new WorkspaceCountdownTimer
            {
                Id = timerId,
                WorkspaceId = workspaceId,
                Name = "Subathon",
                TimerSlug = "sub",
                RunStatus = CountdownTimerRunStatus.Paused,
                DefaultExternalAppIncreaseSeconds = 0,
            },
            RemainingSeconds: 60,
            FormattedRemaining: "00:01:00",
            FormattedDisplayText: "00:01:00",
            CumulativeTotalDurationSeconds: 60,
            RemainingCapHeadroomSeconds: null,
            BufferedTriggerCount: 0);

        /// <summary>
        /// Gets or sets a value indicating whether <see cref="GetTimerAsync"/> returns <see langword="null"/>.
        /// </summary>
        public bool ReturnNull { get; set; }

        /// <summary>
        /// Gets or sets a value indicating whether <see cref="GetTimerByIdAsync"/> throws to test bridge fault isolation.
        /// </summary>
        public bool ThrowOnGet { get; set; }

        /// <inheritdoc/>
        public event EventHandler<CountdownTimerChangedEventArgs>? TimerChanged;

        /// <summary>
        /// Raises <see cref="TimerChanged"/> for the specified timer metadata.
        /// </summary>
        /// <param name="wsId">The workspace identifier.</param>
        /// <param name="tId">The timer identifier.</param>
        /// <param name="changeType">The change type label.</param>
        public void RaiseChanged(Guid wsId, Guid tId, string changeType) =>
            this.TimerChanged?.Invoke(this, new CountdownTimerChangedEventArgs(wsId, tId, changeType));

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<CountdownTimerSnapshot>> ListTimersAsync(Guid workspaceId, CancellationToken cancellationToken = default) => ValueTask.FromResult<IReadOnlyList<CountdownTimerSnapshot>>([this._snapshot]);

        /// <inheritdoc/>
        public ValueTask<WorkspaceCountdownTimer> CreateTimerAsync(CreateCountdownTimerRequest request, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<WorkspaceCountdownTimer> UpdateTimerAsync(UpdateCountdownTimerRequest request, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<bool> DeleteTimerAsync(Guid workspaceId, Guid timerId, CancellationToken cancellationToken = default) => ValueTask.FromResult(false);

        /// <inheritdoc/>
        public ValueTask<CountdownTimerSnapshot?> GetTimerAsync(Guid workspaceId, string nameOrSlug, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this.ReturnNull ? null : this._snapshot);

        /// <inheritdoc/>
        public ValueTask<CountdownTimerSnapshot?> GetTimerByIdAsync(Guid workspaceId, Guid timerId, CancellationToken cancellationToken = default) =>
            this.ThrowOnGet ? ValueTask.FromException<CountdownTimerSnapshot?>(new InvalidOperationException("boom")) : ValueTask.FromResult<CountdownTimerSnapshot?>(this._snapshot);

        /// <inheritdoc/>
        public ValueTask<CountdownTimerSnapshot> StartAsync(Guid workspaceId, Guid timerId, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<CountdownTimerSnapshot> PauseAsync(Guid workspaceId, Guid timerId, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<CountdownTimerSnapshot> ResetAsync(Guid workspaceId, Guid timerId, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<CountdownTimerTriggerOutcome> AdjustManualDurationAsync(Guid workspaceId, Guid timerId, long deltaSeconds, string? actorName = null, string? description = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<CountdownTimerPlatformTriggerSummary>> GetPlatformTriggersAsync(Guid workspaceId, Guid timerId, CancellationToken cancellationToken = default) => ValueTask.FromResult<IReadOnlyList<CountdownTimerPlatformTriggerSummary>>([]);

        /// <inheritdoc/>
        public ValueTask<CountdownTimerPlatformTriggerSummary> UpsertPlatformTriggerAsync(Guid workspaceId, Guid timerId, string platformId, bool isEnabled, CountdownTimerPlatformTriggerConfig config, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<bool> DeletePlatformTriggerAsync(Guid workspaceId, Guid timerId, string platformId, CancellationToken cancellationToken = default) => ValueTask.FromResult(false);

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<WorkspaceCountdownTimerHistoryEntry>> GetTriggerHistoryAsync(Guid workspaceId, Guid timerId, int limit = 200, CancellationToken cancellationToken = default) => ValueTask.FromResult<IReadOnlyList<WorkspaceCountdownTimerHistoryEntry>>([]);

        /// <inheritdoc/>
        public ValueTask<int> DeleteTriggerHistoryAsync(Guid workspaceId, Guid timerId, CancellationToken cancellationToken = default) => ValueTask.FromResult(0);

        /// <inheritdoc/>
        public ValueTask<CountdownTimerTriggerOutcome> TriggerExternalAsync(ExternalCountdownTimerTriggerRequest request, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(new CountdownTimerTriggerOutcome(true, request.IncreaseSeconds ?? 10, Snapshot: this._snapshot));

        /// <inheritdoc/>
        public ValueTask<CountdownTimerIncreaseResult> TryIncreaseFromLoyaltyStoreAsync(Guid workspaceId, string timerSlug, TimeSpan increaseDuration, string platformId, string platformUserId, string displayName, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<ChannelPointRedemptionHandlerResult> HandleChannelPointRedemptionAsync(ChannelPointRedemptionRequestedEvent redemption, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<CountdownTimerPlatformEventBatchResult> HandlePlatformEventAsync(CountdownTimerPlatformEventRequest request, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<int> ProcessDueTransitionsAsync(CancellationToken cancellationToken = default) => ValueTask.FromResult(0);

        /// <inheritdoc/>
        public string FormatDisplay(WorkspaceCountdownTimer timer, DateTimeOffset? utcNow = null) => "00:01:00";
    }

    /// <summary>
    /// Stub <see cref="IExternalTriggerService"/> returning configurable execution outcomes.
    /// </summary>
    private sealed class StubExternalTriggerService : IExternalTriggerService
    {
        /// <summary>
        /// Gets or sets the next status returned by <see cref="InvokeAsync"/>.
        /// </summary>
        public ExternalTriggerExecutionStatus NextStatus { get; set; } = ExternalTriggerExecutionStatus.Succeeded;

        /// <inheritdoc/>
        public ValueTask<ExternalTriggerExecutionResult> InvokeAsync(ExternalTriggerInvokeRequest request, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(new ExternalTriggerExecutionResult(this.NextStatus, request.TriggerSlug));
    }

    /// <summary>
    /// Stub <see cref="IBootstrapTokenService"/> returning configurable token request results.
    /// </summary>
    private sealed class StubBootstrapTokenService : IBootstrapTokenService
    {
        /// <summary>
        /// Gets or sets the next request result.
        /// </summary>
        public BootstrapTokenRequestResult NextResult { get; set; } = new(true, "tok", null);

        /// <inheritdoc/>
        public BootstrapTokenRequestResult RequestOrReuseActiveToken() => this.NextResult;

        /// <inheritdoc/>
        public string GetOrCreateToken() => this.NextResult.Token ?? "tok";

        /// <inheritdoc/>
        public bool ValidateToken(string candidate) => false;

        /// <inheritdoc/>
        public void Invalidate()
        {
        }
    }

    /// <summary>
    /// Stub <see cref="IInstanceOAuthConfigService"/> for setup endpoint tests.
    /// </summary>
    private sealed class StubInstanceOAuthConfigService : IInstanceOAuthConfigService
    {
        /// <inheritdoc/>
        public ValueTask<IReadOnlyDictionary<string, PlatformOAuthAppCredentials>> GetAllAsync(CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyDictionary<string, PlatformOAuthAppCredentials>>(new Dictionary<string, PlatformOAuthAppCredentials>());

        /// <inheritdoc/>
        public ValueTask<PlatformOAuthAppCredentials?> GetAsync(string platformId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<PlatformOAuthAppCredentials?>(null);

        /// <inheritdoc/>
        public ValueTask SetAsync(string platformId, PlatformOAuthAppCredentials credentials, CancellationToken cancellationToken = default) =>
            ValueTask.CompletedTask;

        /// <inheritdoc/>
        public ValueTask<bool> RemoveAsync(string platformId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(false);
    }

    /// <summary>
    /// Creates an <see cref="OverlayHub"/> configured with a stub caller context and tracking group manager.
    /// </summary>
    /// <param name="sp">The service provider injected into the hub.</param>
    /// <param name="tracker">The presence tracker double.</param>
    /// <param name="cookieService">The overlay session cookie service.</param>
    /// <param name="connectionId">The SignalR connection identifier.</param>
    /// <param name="ct">The connection cancellation token.</param>
    /// <param name="httpContext">Optional backing <see cref="HttpContext"/>.</param>
    /// <returns>The configured <see cref="OverlayHub"/>.</returns>
    private static OverlayHub CreateOverlayHub(
        IServiceProvider sp,
        IOverlayPresenceTracker tracker,
        OverlaySessionCookieService cookieService,
        string connectionId,
        CancellationToken ct,
        HttpContext? httpContext = null)
    {
        OverlayHub hub = new(sp, tracker, cookieService)
        {
            Context = new StubHubCallerContext(connectionId, httpContext, ct),
            Groups = new StubGroupManager(),
        };
        return hub;
    }

    /// <summary>
    /// Gets the bound loopback address of a started minimal Kestrel <see cref="WebApplication"/>.
    /// </summary>
    /// <param name="app">The started web application.</param>
    /// <returns>The bound base URL string.</returns>
    private static string GetServerUrl(WebApplication app) =>
        app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();

    /// <summary>
    /// Posts a raw string payload while disposing the request content cleanly.
    /// </summary>
    /// <param name="client">The target HTTP client.</param>
    /// <param name="relativeUrl">The relative request URI.</param>
    /// <param name="body">The raw request body text.</param>
    /// <param name="mediaType">The MIME content type.</param>
    /// <param name="ct">A cancellation token.</param>
    /// <param name="acceptHtml">Whether to set <c>Accept: text/html</c>.</param>
    /// <returns>The HTTP response message.</returns>
    private static async Task<HttpResponseMessage> PostRawAsync(
        HttpClient client,
        string relativeUrl,
        string body,
        string mediaType,
        CancellationToken ct,
        bool acceptHtml = false)
    {
        using StringContent content = new(body, Encoding.UTF8, mediaType);
        using HttpRequestMessage request = new(HttpMethod.Post, relativeUrl) { Content = content };
        if (acceptHtml)
        {
            request.Headers.Add("Accept", "text/html");
        }
        return await client.SendAsync(request, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// Posts a URL-encoded form payload while disposing the request content cleanly.
    /// </summary>
    /// <param name="client">The target HTTP client.</param>
    /// <param name="relativeUrl">The relative request URI.</param>
    /// <param name="fields">The form fields to encode.</param>
    /// <param name="authHeaderName">Optional header name set to <c>"1"</c> for simulated authentication.</param>
    /// <param name="ct">A cancellation token.</param>
    /// <param name="acceptHtml">Whether to set <c>Accept: text/html</c>.</param>
    /// <returns>The HTTP response message.</returns>
    private static async Task<HttpResponseMessage> PostFormAsync(
        HttpClient client,
        string relativeUrl,
        IReadOnlyList<KeyValuePair<string, string>> fields,
        string? authHeaderName,
        CancellationToken ct,
        bool acceptHtml = false)
    {
        using FormUrlEncodedContent content = new(fields);
        using HttpRequestMessage request = new(HttpMethod.Post, relativeUrl) { Content = content };
        if (!string.IsNullOrWhiteSpace(authHeaderName))
        {
            request.Headers.Add(authHeaderName, "1");
        }
        if (acceptHtml)
        {
            request.Headers.Add("Accept", "text/html");
        }
        return await client.SendAsync(request, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// Registers StreamActions authorization policies on a test host service collection.
    /// </summary>
    /// <param name="services">The target service collection.</param>
    private static void ConfigureTestPolicies(IServiceCollection services)
    {
        _ = services.AddRateLimiter(static options =>
        {
            _ = options.AddPolicy(RateLimitPolicyNames.SetupVerify, static _ => RateLimitPartition.GetNoLimiter("test"));
            _ = options.AddPolicy(RateLimitPolicyNames.AuthLogin, static _ => RateLimitPartition.GetNoLimiter("test"));
            _ = options.AddPolicy(RateLimitPolicyNames.AuthMfa, static _ => RateLimitPartition.GetNoLimiter("test"));
            _ = options.AddPolicy(RateLimitPolicyNames.ApiVerifier, static _ => RateLimitPartition.GetNoLimiter("test"));
            _ = options.AddPolicy(RateLimitPolicyNames.PublicOverlay, static _ => RateLimitPartition.GetNoLimiter("test"));
            _ = options.AddPolicy(RateLimitPolicyNames.PublicPortalRead, static _ => RateLimitPartition.GetNoLimiter("test"));
        });
        _ = services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
            .AddCookie(static options =>
            {
                options.Events.OnRedirectToLogin = static ctx =>
                {
                    ctx.Response.StatusCode = StatusCodes.Status401Unauthorized;
                    return Task.CompletedTask;
                };
                options.Events.OnRedirectToAccessDenied = static ctx =>
                {
                    ctx.Response.StatusCode = StatusCodes.Status403Forbidden;
                    return Task.CompletedTask;
                };
            });
        _ = services.AddAuthorization(static options =>
        {
            options.AddPolicy(AuthClaims.MfaPendingPolicy, static p => _ = p.RequireAuthenticatedUser());
            options.AddPolicy(AuthClaims.PanelAuthenticatedPolicy, static p =>
            {
                _ = p.RequireAuthenticatedUser();
                _ = p.RequireAssertion(static c => !AuthClaims.HasTrueClaim(c.User, AuthClaims.MfaPendingClaimType));
            });
            options.AddPolicy(AuthClaims.RootOrGlobalAdminPolicy, static p =>
            {
                _ = p.RequireAuthenticatedUser();
                _ = p.RequireAssertion(static c =>
                    !AuthClaims.HasTrueClaim(c.User, AuthClaims.MfaPendingClaimType)
                    && (AuthClaims.HasTrueClaim(c.User, AuthClaims.IsRootClaimType) || AuthClaims.HasTrueClaim(c.User, AuthClaims.IsGlobalAdminClaimType)));
            });
            options.AddPolicy(AuthClaims.RootOnlyPolicy, static p =>
            {
                _ = p.RequireAuthenticatedUser();
                _ = p.RequireAssertion(static c =>
                    !AuthClaims.HasTrueClaim(c.User, AuthClaims.MfaPendingClaimType)
                    && AuthClaims.HasTrueClaim(c.User, AuthClaims.IsRootClaimType));
            });
        });
    }

    /// <summary>
    /// Exposes <see cref="RevalidatingPanelAuthenticationStateProvider"/> validation for direct unit testing.
    /// </summary>
    /// <param name="scopeFactory">The scope factory to inject.</param>
    private sealed class TestRevalidatingProvider(IServiceScopeFactory scopeFactory) : IDisposable
    {
        /// <summary>
        /// Underlying authentication state provider under test.
        /// </summary>
        private readonly RevalidatingPanelAuthenticationStateProvider _inner = new(NullLoggerFactory.Instance, scopeFactory);

        /// <summary>
        /// Exposes <c>SetAuthenticationState</c>.
        /// </summary>
        /// <param name="stateTask">The state task to set.</param>
        public void SetAuthenticationState(Task<AuthenticationState> stateTask) => this._inner.SetAuthenticationState(stateTask);

        /// <summary>
        /// Exposes <c>GetAuthenticationStateAsync</c>.
        /// </summary>
        /// <returns>The current <see cref="AuthenticationState"/>.</returns>
        public Task<AuthenticationState> GetAuthenticationStateAsync() => this._inner.GetAuthenticationStateAsync();

        /// <summary>
        /// Exposes <c>ForceRevalidateAsync</c>.
        /// </summary>
        /// <param name="ct">A cancellation token.</param>
        /// <returns>A task representing the revalidation operation.</returns>
        public Task ForceRevalidateAsync(CancellationToken ct) => this._inner.ForceRevalidateAsync(ct);

        /// <summary>
        /// Invokes protected <c>ValidateAuthenticationStateAsync</c> via reflection.
        /// </summary>
        /// <param name="state">The state to validate.</param>
        /// <param name="ct">A cancellation token.</param>
        /// <returns><see langword="true"/> if valid; otherwise <see langword="false"/>.</returns>
        public Task<bool> ValidateAsync(AuthenticationState state, CancellationToken ct)
        {
            System.Reflection.MethodInfo method = typeof(RevalidatingPanelAuthenticationStateProvider)
                .GetMethod("ValidateAuthenticationStateAsync", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
            return (Task<bool>)method.Invoke(this._inner, [state, ct])!;
        }

        /// <summary>
        /// Disposes the underlying provider.
        /// </summary>
        public void Dispose() => ((IDisposable)this._inner).Dispose();
    }

    /// <summary>
    /// Synchronous-only <see cref="IServiceScopeFactory"/> exercising the non-<see cref="IAsyncDisposable"/> disposal path.
    /// </summary>
    /// <param name="serviceProvider">The backing service provider.</param>
    private sealed class SyncScopeFactory(IServiceProvider serviceProvider) : IServiceScopeFactory
    {
        /// <summary>
        /// Gets the number of disposed scopes.
        /// </summary>
        public int DisposedCount { get; private set; }

        /// <inheritdoc/>
        public IServiceScope CreateScope() => new SyncScope(this, serviceProvider);

        /// <summary>
        /// Synchronous-only <see cref="IServiceScope"/>.
        /// </summary>
        /// <param name="owner">The owning factory.</param>
        /// <param name="sp">The service provider.</param>
        private sealed class SyncScope(SyncScopeFactory owner, IServiceProvider sp) : IServiceScope
        {
            /// <inheritdoc/>
            public IServiceProvider ServiceProvider => sp;

            /// <inheritdoc/>
            public void Dispose() => owner.DisposedCount++;
        }
    }

    /// <summary>
    /// Minimal <see cref="IOverlayPresenceTracker"/> relying on the default <c>GetTotalVisibleRendererCount</c> implementation.
    /// </summary>
    private sealed class MinimalPresenceTracker : IOverlayPresenceTracker
    {
        /// <inheritdoc/>
        public event EventHandler<OverlayPresenceChangedEventArgs>? PresenceChanged
        {
            add { }
            remove { }
        }

        /// <inheritdoc/>
        public ValueTask RegisterConnectionAsync(string connectionId, Guid workspaceId, Guid overlayId, bool isVisible = true, bool isProgramActive = true, bool isEditorPreview = false, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc/>
        public ValueTask UpdateVisibilityAsync(string connectionId, Guid overlayId, bool isVisible, bool isProgramActive, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc/>
        public ValueTask UnregisterConnectionAsync(string connectionId, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc/>
        public int GetVisibleRendererCount(Guid workspaceId, Guid? overlayId = null) => 0;

        /// <inheritdoc/>
        public IReadOnlyDictionary<Guid, int> GetWorkspaceRendererStatus(Guid workspaceId) => new Dictionary<Guid, int>();
    }

    /// <summary>
    /// Recording <see cref="IClusterHubConnectionConfigurator"/> verifying default <c>ConfigureForPeerHub</c> delegation.
    /// </summary>
    private sealed class RecordingConnectionConfigurator : IClusterHubConnectionConfigurator
    {
        /// <summary>
        /// Gets the last <see cref="HttpConnectionOptions"/> passed to <see cref="Configure"/>.
        /// </summary>
        public HttpConnectionOptions? LastOptions { get; private set; }

        /// <inheritdoc/>
        public void Configure(HttpConnectionOptions options) => this.LastOptions = options;
    }

    /// <summary>
    /// Stub <see cref="INodeTopology"/> for alert dispatcher attribution tests.
    /// </summary>
    /// <param name="instanceId">The node instance identifier.</param>
    /// <param name="mode">The node mode.</param>
    /// <param name="shardId">The shard identifier.</param>
    /// <param name="totalShards">The total shard count.</param>
    private sealed class StubNodeTopology(string instanceId, NodeMode mode, int shardId, int totalShards) : INodeTopology
    {
        /// <inheritdoc/>
        public string InstanceId => instanceId;

        /// <inheritdoc/>
        public NodeMode Mode => mode;

        /// <inheritdoc/>
        public int ShardId => shardId;

        /// <inheritdoc/>
        public int TotalShards => totalShards;
    }

    /// <summary>
    /// Recording <see cref="IEventBus"/> capturing published events.
    /// </summary>
    private sealed class RecordingEventBus : IEventBus
    {
        /// <summary>
        /// Gets all published events.
        /// </summary>
        public List<object> PublishedEvents { get; } = [];

        /// <inheritdoc/>
        public ValueTask PublishAsync<TEvent>(TEvent eventData, CancellationToken cancellationToken = default)
            where TEvent : class
        {
            this.PublishedEvents.Add(eventData);
            return ValueTask.CompletedTask;
        }

        /// <inheritdoc/>
        public IDisposable Subscribe<TEvent>(Func<TEvent, CancellationToken, ValueTask> handler)
            where TEvent : class => DummyDisposable.Instance;

        /// <summary>
        /// No-op subscription token.
        /// </summary>
        private sealed class DummyDisposable : IDisposable
        {
            /// <summary>
            /// Shared singleton instance.
            /// </summary>
            public static readonly DummyDisposable Instance = new();

            /// <inheritdoc/>
            public void Dispose()
            {
            }
        }
    }

    /// <summary>
    /// Recording <see cref="IHubContext{OverlayHub, IOverlayClient}"/> for overlay dispatch tests.
    /// </summary>
    private sealed class RecordingOverlayHubContext : IHubContext<OverlayHub, IOverlayClient>
    {
        /// <summary>
        /// Backing recording clients instance.
        /// </summary>
        private readonly RecordingHubClients _clients = new();

        /// <inheritdoc/>
        public IHubClients<IOverlayClient> Clients => this._clients;

        /// <inheritdoc/>
        public IGroupManager Groups { get; } = new StubGroupManager();

        /// <summary>
        /// Gets recorded alert dispatches.
        /// </summary>
        public List<(string GroupName, OverlayAlertDispatchDto Payload)> Alerts => this._clients.Alerts;

        /// <summary>
        /// Gets recorded text alert dispatches.
        /// </summary>
        public List<(string GroupName, OverlayAlertTextDispatchDto Payload)> TextAlerts => this._clients.TextAlerts;

        /// <summary>
        /// Gets recorded sound dispatches.
        /// </summary>
        public List<(string GroupName, OverlaySoundDispatchDto Payload)> Sounds => this._clients.Sounds;

        /// <summary>
        /// Gets recorded overlay update notifications.
        /// </summary>
        public List<(string GroupName, Guid OverlayId, int Revision)> OverlayUpdates => this._clients.OverlayUpdates;

        /// <summary>
        /// Gets or sets an optional callback invoked with the total timer-changed dispatch count.
        /// </summary>
        public Action<int>? OnTimerChangedCallback
        {
            get => this._clients.OnTimerChangedCallback;
            set => this._clients.OnTimerChangedCallback = value;
        }

        /// <summary>
        /// Gets or sets an optional callback invoked with the cumulative bridge dispatch count.
        /// </summary>
        public Action<int>? OnBridgeCallback
        {
            get => this._clients.OnBridgeCallback;
            set => this._clients.OnBridgeCallback = value;
        }

        /// <summary>
        /// Gets the total number of bridge callbacks received by recording clients.
        /// </summary>
        public int TotalBridgeCallbacks => this._clients.TotalBridgeCallbacks;
    }

    /// <summary>
    /// Recording <see cref="IHubClients{IOverlayClient}"/>.
    /// </summary>
    private sealed class RecordingHubClients : IHubClients<IOverlayClient>
    {
        /// <summary>
        /// Tracks received bridge callback count atomically.
        /// </summary>
        private int _totalBridgeCallbacks;

        /// <summary>
        /// Tracks received timer callback count atomically.
        /// </summary>
        private int _timerCallbacks;

        /// <summary>
        /// Gets or sets an optional callback invoked with the cumulative timer-changed count.
        /// </summary>
        public Action<int>? OnTimerChangedCallback { get; set; }

        /// <summary>
        /// Gets or sets an optional callback invoked with the cumulative bridge callback count.
        /// </summary>
        public Action<int>? OnBridgeCallback { get; set; }

        /// <summary>
        /// Gets the total number of bridge callbacks received.
        /// </summary>
        public int TotalBridgeCallbacks => Volatile.Read(ref this._totalBridgeCallbacks);

        /// <summary>
        /// Increments the total recorded bridge callback count and notifies <see cref="OnBridgeCallback"/>.
        /// </summary>
        public void RecordBridgeCallback()
        {
            int count = Interlocked.Increment(ref this._totalBridgeCallbacks);
            this.OnBridgeCallback?.Invoke(count);
        }

        /// <summary>
        /// Records a countdown timer callback and notifies <see cref="OnTimerChangedCallback"/>.
        /// </summary>
        public void RecordTimerCallback()
        {
            int count = Interlocked.Increment(ref this._timerCallbacks);
            this.OnTimerChangedCallback?.Invoke(count);
        }
        /// <summary>
        /// Gets recorded alert dispatches.
        /// </summary>
        public List<(string GroupName, OverlayAlertDispatchDto Payload)> Alerts { get; } = [];

        /// <summary>
        /// Gets recorded text alert dispatches.
        /// </summary>
        public List<(string GroupName, OverlayAlertTextDispatchDto Payload)> TextAlerts { get; } = [];

        /// <summary>
        /// Gets recorded sound dispatches.
        /// </summary>
        public List<(string GroupName, OverlaySoundDispatchDto Payload)> Sounds { get; } = [];

        /// <summary>
        /// Gets recorded overlay update notifications.
        /// </summary>
        public List<(string GroupName, Guid OverlayId, int Revision)> OverlayUpdates { get; } = [];

        /// <inheritdoc/>
        public IOverlayClient All => new RecordingOverlayClient(this, "ALL");

        /// <inheritdoc/>
        public IOverlayClient AllExcept(IReadOnlyList<string> excludedConnectionIds) => new RecordingOverlayClient(this, "ALL_EXCEPT");

        /// <inheritdoc/>
        public IOverlayClient Client(string connectionId) => new RecordingOverlayClient(this, connectionId);

        /// <inheritdoc/>
        public IOverlayClient Clients(IReadOnlyList<string> connectionIds) => new RecordingOverlayClient(this, "CLIENTS");

        /// <inheritdoc/>
        public IOverlayClient Group(string groupName) => new RecordingOverlayClient(this, groupName);

        /// <inheritdoc/>
        public IOverlayClient GroupExcept(string groupName, IReadOnlyList<string> excludedConnectionIds) => new RecordingOverlayClient(this, groupName);

        /// <inheritdoc/>
        public IOverlayClient Groups(IReadOnlyList<string> groupNames) => new RecordingOverlayClient(this, string.Join(",", groupNames));

        /// <inheritdoc/>
        public IOverlayClient User(string userId) => new RecordingOverlayClient(this, userId);

        /// <inheritdoc/>
        public IOverlayClient Users(IReadOnlyList<string> userIds) => new RecordingOverlayClient(this, "USERS");
    }

    /// <summary>
    /// Recording <see cref="IOverlayClient"/> implementation.
    /// </summary>
    /// <param name="owner">The owning clients collection.</param>
    /// <param name="groupName">The target group or connection name.</param>
    private sealed class RecordingOverlayClient(RecordingHubClients owner, string groupName) : IOverlayClient
    {
        /// <inheritdoc/>
        public Task OverlayUpdated(Guid overlayId, int newRevision)
        {
            owner.OverlayUpdates.Add((groupName, overlayId, newRevision));
            return Task.CompletedTask;
        }

        /// <inheritdoc/>
        public Task OnOverlayAlertAsync(OverlayAlertDispatchDto alert)
        {
            owner.Alerts.Add((groupName, alert));
            return Task.CompletedTask;
        }

        /// <inheritdoc/>
        public Task OnOverlayAlertTextAsync(OverlayAlertTextDispatchDto alert)
        {
            owner.TextAlerts.Add((groupName, alert));
            return Task.CompletedTask;
        }

        /// <inheritdoc/>
        public Task OnOverlaySoundAsync(OverlaySoundDispatchDto sound)
        {
            owner.Sounds.Add((groupName, sound));
            return Task.CompletedTask;
        }

        /// <inheritdoc/>
        public Task OnOverlayControlAsync(OverlayControlEvent controlEvent)
        {
            owner.RecordBridgeCallback();
            return Task.CompletedTask;
        }

        /// <inheritdoc/>
        public Task OnOverlayClipTriggerAsync(OverlayClipTriggerEvent clipTrigger)
        {
            owner.RecordBridgeCallback();
            return Task.CompletedTask;
        }

        /// <inheritdoc/>
        public Task OnWorkspaceLocalizationUpdatedAsync(Guid workspaceId, string botCulture, string direction, string timeZoneId) => Task.CompletedTask;

        /// <inheritdoc/>
        public Task OnCountdownTimerChangedAsync(Guid workspaceId, Guid timerId, string changeType, OverlayCountdownTimerDto? snapshot)
        {
            owner.RecordBridgeCallback();
            owner.RecordTimerCallback();
            return Task.CompletedTask;
        }

        /// <inheritdoc/>
        public Task OnCounterUpdatedAsync(CounterUpdatedEvent counterEvent)
        {
            owner.RecordBridgeCallback();
            return Task.CompletedTask;
        }

        /// <inheritdoc/>
        public Task OnPollUpdatedAsync(PollUpdatedEvent pollEvent)
        {
            owner.RecordBridgeCallback();
            return Task.CompletedTask;
        }

        /// <inheritdoc/>
        public Task OnViewerQueueUpdatedAsync(ViewerQueueUpdatedEvent queueEvent)
        {
            owner.RecordBridgeCallback();
            return Task.CompletedTask;
        }

        /// <inheritdoc/>
        public Task OnRaffleUpdatedAsync(RaffleUpdatedEvent raffleEvent)
        {
            owner.RecordBridgeCallback();
            return Task.CompletedTask;
        }

        /// <inheritdoc/>
        public Task OnSongQueueUpdatedAsync(SongQueueUpdatedEvent songEvent)
        {
            owner.RecordBridgeCallback();
            return Task.CompletedTask;
        }

        /// <inheritdoc/>
        public Task OnEmoteBurstAsync(OverlayEmoteBurstEvent emoteBurst)
        {
            owner.RecordBridgeCallback();
            return Task.CompletedTask;
        }

        /// <inheritdoc/>
        public Task OnCupUpdatedAsync(OverlayCupUpdatedEvent cupUpdated)
        {
            owner.RecordBridgeCallback();
            return Task.CompletedTask;
        }

        /// <inheritdoc/>
        public Task OnGoalBarUpdatedAsync(OverlayGoalBarUpdatedEvent goalEvent) => Task.CompletedTask;
    }

    /// <summary>
    /// Stub <see cref="IGroupManager"/>.
    /// </summary>
    private sealed class StubGroupManager : IGroupManager
    {
        /// <inheritdoc/>
        public Task AddToGroupAsync(string connectionId, string groupName, CancellationToken cancellationToken = default) => Task.CompletedTask;

        /// <inheritdoc/>
        public Task RemoveFromGroupAsync(string connectionId, string groupName, CancellationToken cancellationToken = default) => Task.CompletedTask;
    }

    /// <summary>
    /// Stub <see cref="HubCallerContext"/> optionally exposing an <see cref="HttpContext"/> feature.
    /// </summary>
    /// <param name="connectionId">The connection identifier.</param>
    /// <param name="httpContext">Optional HTTP context.</param>
    /// <param name="ct">The abort cancellation token.</param>
    private sealed class StubHubCallerContext(string connectionId, HttpContext? httpContext, CancellationToken ct) : HubCallerContext
    {
        /// <summary>
        /// Per-connection items dictionary.
        /// </summary>
        private readonly Dictionary<object, object?> _items = [];

        /// <summary>
        /// Per-connection feature collection.
        /// </summary>
        private readonly IFeatureCollection _features = CreateFeatures(httpContext);

        /// <inheritdoc/>
        public override string ConnectionId => connectionId;

        /// <inheritdoc/>
        public override string? UserIdentifier => null;

        /// <inheritdoc/>
        public override ClaimsPrincipal? User => null;

        /// <inheritdoc/>
        public override IDictionary<object, object?> Items => this._items;

        /// <inheritdoc/>
        public override IFeatureCollection Features => this._features;

        /// <inheritdoc/>
        public override CancellationToken ConnectionAborted => ct;

        /// <inheritdoc/>
        public override void Abort()
        {
        }

        /// <summary>
        /// Creates a feature collection containing <see cref="IHttpContextFeature"/> when <paramref name="context"/> is provided.
        /// </summary>
        /// <param name="context">Optional HTTP context.</param>
        /// <returns>The initialized feature collection.</returns>
        private static FeatureCollection CreateFeatures(HttpContext? context)
        {
            FeatureCollection features = new();
            if (context is not null)
            {
                features.Set<IHttpContextFeature>(new SimpleHttpContextFeature(context));
            }
            return features;
        }

        /// <summary>
        /// Minimal <see cref="IHttpContextFeature"/> wrapper.
        /// </summary>
        /// <param name="context">The HTTP context to expose.</param>
        private sealed class SimpleHttpContextFeature(HttpContext context) : IHttpContextFeature
        {
            /// <inheritdoc/>
            public HttpContext? HttpContext { get; set; } = context;
        }
    }

    /// <summary>
    /// Recording <see cref="IOverlayPresenceTracker"/>.
    /// </summary>
    private sealed class RecordingPresenceTracker : IOverlayPresenceTracker
    {
        /// <summary>
        /// Gets or sets the visible renderer count returned by <see cref="GetVisibleRendererCount"/>.
        /// </summary>
        public int VisibleCountToReturn { get; set; }

        /// <summary>
        /// Gets recorded visibility updates.
        /// </summary>
        public List<(string ConnectionId, Guid OverlayId, bool IsVisible, bool IsProgramActive)> VisibilityUpdates { get; } = [];

        /// <summary>
        /// Gets unregistered connection identifiers.
        /// </summary>
        public List<string> UnregisteredConnections { get; } = [];

        /// <inheritdoc/>
        public event EventHandler<OverlayPresenceChangedEventArgs>? PresenceChanged
        {
            add { }
            remove { }
        }

        /// <inheritdoc/>
        public ValueTask RegisterConnectionAsync(string connectionId, Guid workspaceId, Guid overlayId, bool isVisible = true, bool isProgramActive = true, bool isEditorPreview = false, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc/>
        public ValueTask UpdateVisibilityAsync(string connectionId, Guid overlayId, bool isVisible, bool isProgramActive, CancellationToken cancellationToken = default)
        {
            this.VisibilityUpdates.Add((connectionId, overlayId, isVisible, isProgramActive));
            return ValueTask.CompletedTask;
        }

        /// <inheritdoc/>
        public ValueTask UnregisterConnectionAsync(string connectionId, CancellationToken cancellationToken = default)
        {
            this.UnregisteredConnections.Add(connectionId);
            return ValueTask.CompletedTask;
        }

        /// <inheritdoc/>
        public int GetVisibleRendererCount(Guid workspaceId, Guid? overlayId = null) => this.VisibleCountToReturn;

        /// <inheritdoc/>
        public IReadOnlyDictionary<Guid, int> GetWorkspaceRendererStatus(Guid workspaceId) => new Dictionary<Guid, int>();
    }

    /// <summary>
    /// Stub <see cref="IAnnouncementQueueService"/> supporting playback completion acknowledgement.
    /// </summary>
    private sealed class StubAnnouncementQueueService : IAnnouncementQueueService
    {
        /// <summary>
        /// Gets or sets the result returned by <see cref="AcknowledgePlaybackCompletedAsync"/>.
        /// </summary>
        public bool AcknowledgeResult { get; set; }

        /// <inheritdoc/>
        public ValueTask<bool> AcknowledgePlaybackCompletedAsync(Guid workspaceId, Guid itemId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this.AcknowledgeResult);

        /// <inheritdoc/>
        public ValueTask<AnnouncementEnqueueResult> EnqueueAsync(AnnouncementEnqueueRequest request, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<AnnouncementQueueItem>> GetItemsAsync(Guid workspaceId, AnnouncementItemStatus? status = null, CancellationToken cancellationToken = default) => ValueTask.FromResult<IReadOnlyList<AnnouncementQueueItem>>([]);

        /// <inheritdoc/>
        public ValueTask SetHoldReasonAsync(Guid workspaceId, QueuePauseReason reason, AnnouncementHoldScope scope = AnnouncementHoldScope.All, string? channelName = null, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc/>
        public ValueTask ClearHoldReasonAsync(Guid workspaceId, QueuePauseReason reason, AnnouncementHoldScope scope = AnnouncementHoldScope.All, string? channelName = null, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc/>
        public ValueTask<QueuePauseReason> GetActiveHoldReasonsAsync(Guid workspaceId, AnnouncementHoldScope scope = AnnouncementHoldScope.All, string? channelName = null, CancellationToken cancellationToken = default) => ValueTask.FromResult(QueuePauseReason.None);

        /// <inheritdoc/>
        public ValueTask ConfigureWorkspacePolicyAsync(AnnouncementQueuePolicy policy, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc/>
        public ValueTask<AnnouncementQueuePolicy> GetWorkspacePolicyAsync(Guid workspaceId, CancellationToken cancellationToken = default) => ValueTask.FromResult(new AnnouncementQueuePolicy(workspaceId));

        /// <inheritdoc/>
        public ValueTask NotifyStreamOnlineAsync(Guid workspaceId, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc/>
        public ValueTask NotifyStreamOfflineAsync(Guid workspaceId, int postStreamGracePeriodMinutes = 30, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc/>
        public ValueTask<int> ProcessDueItemsAsync(Guid? workspaceId = null, CancellationToken cancellationToken = default) => ValueTask.FromResult(0);

        /// <inheritdoc/>
        public ValueTask<bool> ApproveItemAsync(Guid workspaceId, Guid itemId, bool stripViewerMessage = false, CancellationToken cancellationToken = default) => ValueTask.FromResult(false);

        /// <inheritdoc/>
        public ValueTask<bool> RejectItemAsync(Guid workspaceId, Guid itemId, CancellationToken cancellationToken = default) => ValueTask.FromResult(false);

        /// <inheritdoc/>
        public ValueTask<bool> IsTtsMutedAsync(Guid workspaceId, CancellationToken cancellationToken = default) => ValueTask.FromResult(false);

        /// <inheritdoc/>
        public ValueTask SetTtsMutedAsync(Guid workspaceId, bool isMuted, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc/>
        public ValueTask<bool> SkipCurrentAsync(Guid workspaceId, CancellationToken cancellationToken = default) => ValueTask.FromResult(false);

        /// <inheritdoc/>
        public ValueTask<int> ClearQueuedAsync(Guid workspaceId, CancellationToken cancellationToken = default) => ValueTask.FromResult(0);

        /// <inheritdoc/>
        public ValueTask<bool> ReorderItemAsync(Guid workspaceId, Guid itemId, int newIndex, CancellationToken cancellationToken = default) => ValueTask.FromResult(false);

        /// <inheritdoc/>
        public ValueTask<bool> PlayNextNowAsync(Guid workspaceId, Guid itemId, CancellationToken cancellationToken = default) => ValueTask.FromResult(false);

        /// <inheritdoc/>
        public ValueTask<bool> ReplayItemAsync(Guid workspaceId, Guid itemId, CancellationToken cancellationToken = default) => ValueTask.FromResult(false);
    }

    /// <summary>
    /// Stub <see cref="IVerifierTokenService"/> returning a configurable validation result.
    /// </summary>
    private sealed class StubVerifierTokenService : IVerifierTokenService
    {
        /// <summary>
        /// Gets or sets the next result returned by <see cref="ValidateTokenAsync"/>.
        /// </summary>
        public VerifierTokenValidationResult NextResult { get; set; } = new(VerifierTokenValidationStatus.MissingOrInvalid);

        /// <inheritdoc/>
        public ValueTask<VerifierTokenCreationResult> CreateTokenAsync(CreateVerifierTokenRequest request, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<VerifierTokenSummary>> ListTokensAsync(Guid workspaceId, CancellationToken cancellationToken = default) => ValueTask.FromResult<IReadOnlyList<VerifierTokenSummary>>([]);

        /// <inheritdoc/>
        public ValueTask<bool> RevokeTokenAsync(Guid workspaceId, Guid tokenId, CancellationToken cancellationToken = default) => ValueTask.FromResult(false);

        /// <inheritdoc/>
        public ValueTask<VerifierTokenCreationResult> RotateTokenAsync(RotateVerifierTokenRequest request, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<VerifierTokenValidationResult> ValidateTokenAsync(Guid workspaceId, string? rawToken, string requiredScope, Guid? requestedOverlayId = null, CancellationToken cancellationToken = default) => ValueTask.FromResult(this.NextResult);

        /// <inheritdoc/>
        public ValueTask<EffectiveVerifierTokenPolicy> GetEffectivePolicyAsync(Guid workspaceId, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<RootVerifierTokenCreationResult> CreateRootTokenAsync(CreateRootVerifierTokenRequest request, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<RootVerifierTokenSummary>> ListRootTokensAsync(CancellationToken cancellationToken = default) => ValueTask.FromResult<IReadOnlyList<RootVerifierTokenSummary>>([]);

        /// <inheritdoc/>
        public ValueTask<bool> RevokeRootTokenAsync(Guid tokenId, CancellationToken cancellationToken = default) => ValueTask.FromResult(false);

        /// <inheritdoc/>
        public ValueTask<RootVerifierTokenCreationResult> RotateRootTokenAsync(RotateRootVerifierTokenRequest request, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<RootVerifierTokenValidationResult> ValidateRootTokenAsync(string? rawToken, string requiredScope, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }

    /// <summary>
    /// Stub <see cref="IPanelSessionService"/> returning a configurable validity result.
    /// </summary>
    private sealed class StubPanelSessionService : IPanelSessionService
    {
        /// <summary>
        /// Gets or sets a value indicating whether sessions are reported valid.
        /// </summary>
        public bool IsValid { get; set; } = true;

        /// <inheritdoc/>
        public ValueTask<PanelUserSession> CreateSessionAsync(Guid panelUserId, string providerId, string? remoteIpAddress = null, string? userAgent = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<PanelUserSession?> GetSessionAsync(Guid sessionId, CancellationToken cancellationToken = default) => ValueTask.FromResult<PanelUserSession?>(null);

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<PanelUserSession>> GetActiveSessionsForUserAsync(Guid panelUserId, CancellationToken cancellationToken = default) => ValueTask.FromResult<IReadOnlyList<PanelUserSession>>([]);

        /// <inheritdoc/>
        public ValueTask<bool> IsSessionValidAsync(Guid sessionId, Guid? expectedPanelUserId = null, CancellationToken cancellationToken = default) => ValueTask.FromResult(this.IsValid);

        /// <inheritdoc/>
        public ValueTask<bool> RevokeSessionAsync(Guid sessionId, CancellationToken cancellationToken = default) => ValueTask.FromResult(true);

        /// <inheritdoc/>
        public ValueTask<int> RevokeOtherSessionsAsync(Guid currentUserId, Guid currentSessionId, CancellationToken cancellationToken = default) => ValueTask.FromResult(0);

        /// <inheritdoc/>
        public ValueTask<int> RevokeAllSessionsForUserAsync(Guid targetUserId, CancellationToken cancellationToken = default) => ValueTask.FromResult(0);
    }

    /// <summary>
    /// In-memory <see cref="IPanelUserStore"/> for deterministic tests.
    /// </summary>
    private sealed class InMemoryPanelUserStore : IPanelUserStore
    {
        /// <summary>
        /// Stored users.
        /// </summary>
        private readonly List<PanelUser> _users = [];

        /// <summary>
        /// Stored login identities.
        /// </summary>
        private readonly List<UserLoginIdentity> _identities = [];

        /// <summary>
        /// Initializes a new instance of the <see cref="InMemoryPanelUserStore"/> class.
        /// </summary>
        /// <param name="users">Optional initial users.</param>
        /// <param name="identities">Optional initial login identities.</param>
        public InMemoryPanelUserStore(IEnumerable<PanelUser>? users = null, IEnumerable<UserLoginIdentity>? identities = null)
        {
            if (users is not null)
            {
                this._users.AddRange(users);
            }
            if (identities is not null)
            {
                this._identities.AddRange(identities);
            }
        }

        /// <summary>
        /// Adds a user to the store.
        /// </summary>
        /// <param name="user">The user to add.</param>
        public void Add(PanelUser user) => this._users.Add(user);

        /// <summary>
        /// Removes all users from the store.
        /// </summary>
        public void Clear() => this._users.Clear();

        /// <inheritdoc/>
        public ValueTask<bool> HasAnyUsersAsync(CancellationToken cancellationToken = default) => ValueTask.FromResult(this._users.Count > 0);

        /// <inheritdoc/>
        public ValueTask<bool> HasRootUserAsync(CancellationToken cancellationToken = default) => ValueTask.FromResult(this._users.Any(static u => u.IsRoot));

        /// <inheritdoc/>
        public ValueTask<PanelUser?> GetByIdAsync(Guid panelUserId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._users.FirstOrDefault(u => u.Id == panelUserId));

        /// <inheritdoc/>
        public ValueTask<PanelUser?> GetByLoginIdentityAsync(string providerId, string providerUserId, CancellationToken cancellationToken = default)
        {
            UserLoginIdentity? id = this._identities.FirstOrDefault(i =>
                string.Equals(i.ProviderId, providerId, StringComparison.OrdinalIgnoreCase)
                && string.Equals(i.ProviderUserId, providerUserId, StringComparison.OrdinalIgnoreCase));
            return ValueTask.FromResult(id is null ? null : this._users.FirstOrDefault(u => u.Id == id.PanelUserId));
        }

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<UserLoginIdentity>> GetLoginIdentitiesAsync(Guid panelUserId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<UserLoginIdentity>>([.. this._identities.Where(i => i.PanelUserId == panelUserId)]);

        /// <inheritdoc/>
        public ValueTask<PanelUser> CreateUserAsync(PanelUser created, UserLoginIdentity? initialIdentity = null, CancellationToken cancellationToken = default)
        {
            if (created.Id == Guid.Empty)
            {
                created.Id = Guid.CreateVersion7();
            }
            created.CreatedAtUtc = _fixedNow;
            this._users.Add(created);
            if (initialIdentity is not null)
            {
                initialIdentity.PanelUserId = created.Id;
                this._identities.Add(initialIdentity);
            }
            return ValueTask.FromResult(created);
        }

        /// <inheritdoc/>
        public ValueTask<PanelUser> UpdateUserAsync(PanelUser updated, CancellationToken cancellationToken = default)
        {
            _ = this._users.RemoveAll(u => u.Id == updated.Id);
            this._users.Add(updated);
            return ValueTask.FromResult(updated);
        }

        /// <inheritdoc/>
        public ValueTask<UserLoginIdentity> LinkLoginIdentityAsync(UserLoginIdentity identity, CancellationToken cancellationToken = default)
        {
            _ = this._identities.RemoveAll(i =>
                string.Equals(i.ProviderId, identity.ProviderId, StringComparison.OrdinalIgnoreCase)
                && string.Equals(i.ProviderUserId, identity.ProviderUserId, StringComparison.OrdinalIgnoreCase));
            this._identities.Add(identity);
            return ValueTask.FromResult(identity);
        }

        /// <inheritdoc/>
        public ValueTask<bool> UnlinkLoginIdentityAsync(Guid panelUserId, string providerId, string providerUserId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._identities.RemoveAll(i =>
                i.PanelUserId == panelUserId
                && string.Equals(i.ProviderId, providerId, StringComparison.OrdinalIgnoreCase)
                && string.Equals(i.ProviderUserId, providerUserId, StringComparison.OrdinalIgnoreCase)) > 0);

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<PanelUser>> GetAllUsersAsync(CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<PanelUser>>([.. this._users]);

        /// <inheritdoc/>
        public ValueTask<AccountLockoutState> RecordFailedAuthAttemptAsync(Guid userId, DateTimeOffset nowUtc, AccountLockoutPolicy policy, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(new AccountLockoutState(false, 0, null, 0));

        /// <inheritdoc/>
        public ValueTask<bool> ClearLockoutAsync(Guid userId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(false);
    }

    /// <summary>
    /// In-memory <see cref="IMfaCredentialStore"/> supporting passkeys, TOTP, recovery codes, and deletion.
    /// </summary>
    private sealed class InMemoryMfaCredentialStore : IMfaCredentialStore
    {
        /// <summary>
        /// Stored passkeys.
        /// </summary>
        private readonly List<(Guid UserId, PasskeyCredentialPayload Payload)> _passkeys = [];

        /// <summary>
        /// Stored TOTP secrets keyed by user identifier.
        /// </summary>
        private readonly Dictionary<Guid, TotpSecretPayload> _totp = [];

        /// <summary>
        /// Stored deletable credential identifiers.
        /// </summary>
        private readonly HashSet<(Guid UserId, Guid CredId)> _credentials = [];

        /// <summary>
        /// Gets or sets the recovery code accepted by <see cref="VerifyAndConsumeRecoveryCodeAsync"/>.
        /// </summary>
        public string? ValidRecoveryCode { get; set; }

        /// <summary>
        /// Seeds a deletable credential row identifier.
        /// </summary>
        /// <param name="userId">The owning user identifier.</param>
        /// <param name="credentialId">The credential identifier.</param>
        public void SeedDeletableCredential(Guid userId, Guid credentialId) => _ = this._credentials.Add((userId, credentialId));

        /// <inheritdoc/>
        public ValueTask<bool> HasAnyCredentialsAsync(Guid panelUserId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._totp.ContainsKey(panelUserId) || this._passkeys.Any(p => p.UserId == panelUserId));

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<MfaCredentialSummary>> GetSummariesAsync(Guid panelUserId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<MfaCredentialSummary>>([]);

        /// <inheritdoc/>
        public ValueTask<Guid> SaveTotpAsync(Guid panelUserId, TotpSecretPayload payload, IReadOnlyList<string> recoveryCodeHashes, CancellationToken cancellationToken = default)
        {
            this._totp[panelUserId] = payload;
            return ValueTask.FromResult(Guid.CreateVersion7());
        }

        /// <inheritdoc/>
        public ValueTask<TotpSecretPayload?> GetTotpAsync(Guid panelUserId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._totp.GetValueOrDefault(panelUserId));

        /// <inheritdoc/>
        public ValueTask<bool> VerifyAndConsumeRecoveryCodeAsync(Guid panelUserId, string code, CancellationToken cancellationToken = default)
        {
            if (string.Equals(code, this.ValidRecoveryCode, StringComparison.Ordinal))
            {
                this.ValidRecoveryCode = null;
                return ValueTask.FromResult(true);
            }
            return ValueTask.FromResult(false);
        }

        /// <inheritdoc/>
        public ValueTask<int> GetRemainingRecoveryCodesCountAsync(Guid panelUserId, CancellationToken cancellationToken = default) => ValueTask.FromResult(0);

        /// <inheritdoc/>
        public ValueTask UpsertPasskeyAsync(Guid panelUserId, PasskeyCredentialPayload passkey, CancellationToken cancellationToken = default)
        {
            _ = this._passkeys.RemoveAll(p => p.UserId == panelUserId && p.Payload.CredentialId.SequenceEqual(passkey.CredentialId));
            this._passkeys.Add((panelUserId, passkey));
            return ValueTask.CompletedTask;
        }

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<PasskeyCredentialPayload>> GetPasskeysAsync(Guid panelUserId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<PasskeyCredentialPayload>>([.. this._passkeys.Where(p => p.UserId == panelUserId).Select(static p => p.Payload)]);

        /// <inheritdoc/>
        public ValueTask<PasskeyCredentialPayload?> FindPasskeyAsync(Guid panelUserId, byte[] credentialId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<PasskeyCredentialPayload?>(this._passkeys.FirstOrDefault(p => p.UserId == panelUserId && p.Payload.CredentialId.SequenceEqual(credentialId)).Payload);

        /// <inheritdoc/>
        public ValueTask<(Guid PanelUserId, PasskeyCredentialPayload Passkey)?> FindPasskeyByCredentialIdAsync(byte[] credentialId, CancellationToken cancellationToken = default)
        {
            (Guid UserId, PasskeyCredentialPayload Payload) = this._passkeys.FirstOrDefault(p => p.Payload.CredentialId.SequenceEqual(credentialId));
            return ValueTask.FromResult<(Guid, PasskeyCredentialPayload)?>(Payload is null ? null : (UserId, Payload));
        }

        /// <inheritdoc/>
        public ValueTask<bool> RemovePasskeyAsync(Guid panelUserId, byte[] credentialId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._passkeys.RemoveAll(p => p.UserId == panelUserId && p.Payload.CredentialId.SequenceEqual(credentialId)) > 0);

        /// <inheritdoc/>
        public ValueTask<bool> DeleteCredentialAsync(Guid panelUserId, Guid credentialId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._credentials.Remove((panelUserId, credentialId)));

        /// <inheritdoc/>
        public ValueTask<int> ClearAllForUserAsync(Guid panelUserId, CancellationToken cancellationToken = default)
        {
            int count = (this._totp.Remove(panelUserId) ? 1 : 0) + this._passkeys.RemoveAll(p => p.UserId == panelUserId);
            return ValueTask.FromResult(count);
        }
    }

    /// <summary>
    /// Stub <see cref="IWorkspaceStore"/> supporting custom OAuth app lookups and platform metadata.
    /// </summary>
    /// <param name="workspaces">Initial workspaces.</param>
    /// <param name="platforms">Optional initial workspace platforms.</param>
    private sealed class StubWorkspaceStore(List<Workspace> workspaces, List<WorkspacePlatform>? platforms = null) : IWorkspaceStore
    {
        /// <summary>
        /// Custom OAuth apps keyed by workspace and platform identifier.
        /// </summary>
        public Dictionary<(Guid WorkspaceId, string PlatformId), PlatformOAuthAppCredentials> CustomApps { get; } = [];

        /// <summary>
        /// Backing platform entries.
        /// </summary>
        private readonly List<WorkspacePlatform> _platforms = platforms ?? [];

        /// <inheritdoc/>
        public ValueTask<Workspace?> GetByIdAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(workspaces.FirstOrDefault(w => w.Id == workspaceId));

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<Workspace>> GetByOwnerAsync(Guid ownerUserId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<Workspace>>([.. workspaces.Where(w => w.OwnerUserId == ownerUserId)]);

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<Workspace>> GetAllAsync(CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<Workspace>>([.. workspaces]);

        /// <inheritdoc/>
        public ValueTask<Workspace> CreateWorkspaceAsync(Workspace created, WorkspacePlatform? primaryPlatform = null, CancellationToken cancellationToken = default)
        {
            workspaces.Add(created);
            if (primaryPlatform is not null)
            {
                this._platforms.Add(primaryPlatform);
            }
            return ValueTask.FromResult(created);
        }

        /// <inheritdoc/>
        public ValueTask<Workspace> UpdateWorkspaceAsync(Workspace updated, CancellationToken cancellationToken = default) => ValueTask.FromResult(updated);

        /// <inheritdoc/>
        public ValueTask<bool> DeleteWorkspaceAsync(Guid workspaceId, CancellationToken cancellationToken = default) => ValueTask.FromResult(false);

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<WorkspacePlatform>> GetPlatformsAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<WorkspacePlatform>>([.. this._platforms.Where(p => p.WorkspaceId == workspaceId)]);

        /// <inheritdoc/>
        public ValueTask<WorkspacePlatform?> GetPlatformAsync(Guid workspaceId, string platformId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._platforms.FirstOrDefault(p => p.WorkspaceId == workspaceId && string.Equals(p.PlatformId, platformId, StringComparison.OrdinalIgnoreCase)));

        /// <inheritdoc/>
        public ValueTask<WorkspacePlatform> UpsertPlatformAsync(WorkspacePlatform platform, string? plaintextClientSecret = null, CancellationToken cancellationToken = default) => ValueTask.FromResult(platform);

        /// <inheritdoc/>
        public ValueTask<WorkspacePlatform> SetCustomOAuthAppAsync(Guid workspaceId, string platformId, string? clientId, string? clientSecret, Uri? redirectUri = null, bool clearClientSecret = false, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(new WorkspacePlatform { WorkspaceId = workspaceId, PlatformId = platformId, CustomClientId = clientId });

        /// <inheritdoc/>
        public ValueTask<PlatformOAuthAppCredentials?> GetCustomOAuthAppAsync(Guid workspaceId, string platformId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this.CustomApps.GetValueOrDefault((workspaceId, platformId)));

        /// <inheritdoc/>
        public ValueTask<bool> RemovePlatformAsync(Guid workspaceId, string platformId, CancellationToken cancellationToken = default) => ValueTask.FromResult(false);
    }

    /// <summary>
    /// Stub <see cref="IWorkspaceAccessService"/> with mutable accessible workspace list.
    /// </summary>
    /// <param name="initial">Initial accessible workspaces.</param>
    private sealed class StubWorkspaceAccessService(List<AccessibleWorkspace> initial) : IWorkspaceAccessService
    {
        /// <summary>
        /// Gets or sets the accessible workspaces returned by queries.
        /// </summary>
        public List<AccessibleWorkspace> Workspaces { get; set; } = initial;

        /// <inheritdoc/>
        public ValueTask<bool> CanAccessWorkspaceAsync(Guid workspaceId, PanelUser user, IReadOnlyList<UserLoginIdentity> identities, IReadOnlyCollection<string>? oidcGroupClaims = null, string? authProvider = null, bool isMfaVerified = false, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this.Workspaces.Any(w => w.Workspace.Id == workspaceId));

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<AccessibleWorkspace>> GetAccessibleWorkspacesAsync(PanelUser user, IReadOnlyList<UserLoginIdentity> identities, IReadOnlyCollection<string>? oidcGroupClaims = null, string? currentAuthProvider = null, bool isMfaVerified = false, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<AccessibleWorkspace>>([.. this.Workspaces]);

        /// <inheritdoc/>
        public ValueTask<bool> HasPermissionInWorkspaceAsync(Guid workspaceId, PanelUser user, IReadOnlyList<UserLoginIdentity> identities, string permissionKey, IReadOnlyCollection<string>? oidcGroupClaims = null, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this.Workspaces.Any(w => w.Workspace.Id == workspaceId));
    }

    /// <summary>
    /// Stub <see cref="IWorkspaceSessionContext"/> for fallback workspace authorization tests.
    /// </summary>
    /// <param name="active">The active accessible workspace.</param>
    private sealed class StubWorkspaceSessionContext(AccessibleWorkspace active) : IWorkspaceSessionContext
    {
        /// <inheritdoc/>
        public Guid? ActiveWorkspaceId => active.Workspace.Id;

        /// <inheritdoc/>
        public AccessibleWorkspace? ActiveWorkspace => active;

        /// <inheritdoc/>
        public IReadOnlyList<AccessibleWorkspace> AccessibleWorkspaces => [active];

        /// <inheritdoc/>
        public event EventHandler? WorkspaceChanged
        {
            add { }
            remove { }
        }

        /// <inheritdoc/>
        public ValueTask InitializeAsync(CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc/>
        public ValueTask<bool> SelectWorkspaceAsync(Guid workspaceId, CancellationToken cancellationToken = default) => ValueTask.FromResult(workspaceId == active.Workspace.Id);

        /// <inheritdoc/>
        public ValueTask RefreshAsync(CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
    }

    /// <summary>
    /// Mutable <see cref="IPermissionService"/> backed by an allow set.
    /// </summary>
    private sealed class TogglePermissionService : IPermissionService
    {
        /// <summary>
        /// Currently allowed permission keys.
        /// </summary>
        private readonly HashSet<string> _allowed = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// Initializes a new instance of the <see cref="TogglePermissionService"/> class.
        /// </summary>
        /// <param name="initialAllowed">Optional initially allowed keys.</param>
        public TogglePermissionService(IEnumerable<string>? initialAllowed = null)
        {
            if (initialAllowed is not null)
            {
                this.AllowAll(initialAllowed);
            }
        }

        /// <summary>
        /// Clears all allowed permissions.
        /// </summary>
        public void Clear() => this._allowed.Clear();

        /// <summary>
        /// Allows all provided permission keys.
        /// </summary>
        /// <param name="keys">The permission keys to allow.</param>
        public void AllowAll(IEnumerable<string> keys)
        {
            foreach (string key in keys)
            {
                _ = this._allowed.Add(key);
            }
        }

        /// <inheritdoc/>
        public ValueTask<PermissionEvaluationResult> EvaluateAsync(Guid workspaceId, PlatformUserIdentity actor, string permissionKey, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._allowed.Contains(permissionKey)
                ? new PermissionEvaluationResult(true, PermissionState.Allow, "Allowed")
                : new PermissionEvaluationResult(false, PermissionState.Inherit, "Denied"));

        /// <inheritdoc/>
        public ValueTask<bool> IsAllowedAsync(Guid workspaceId, PlatformUserIdentity actor, string permissionKey, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._allowed.Contains(permissionKey));

        /// <inheritdoc/>
        public ValueTask<WorkspaceResourceQuotas> GetEffectiveResourceQuotasAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(WorkspaceResourceQuotas.DefaultBaseline);

        /// <inheritdoc/>
        public ValueTask<PermissionAuditBreakdown> ExplainWorkspacePermissionAsync(Guid workspaceId, string permissionKey, bool viewerIsRootOrGlobalAdmin = false, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<PermissionAuditBreakdown>> ExplainWorkspacePermissionsAsync(Guid workspaceId, bool viewerIsRootOrGlobalAdmin = false, CancellationToken cancellationToken = default) => ValueTask.FromResult<IReadOnlyList<PermissionAuditBreakdown>>([]);

        /// <inheritdoc/>
        public ValueTask<PermissionAuditBreakdown> ExplainUserPermissionAsync(Guid workspaceId, PlatformUserIdentity actor, string permissionKey, bool viewerIsRootOrGlobalAdmin = false, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<PermissionAuditBreakdown>> ExplainUserPermissionsAsync(Guid workspaceId, PlatformUserIdentity actor, bool viewerIsRootOrGlobalAdmin = false, CancellationToken cancellationToken = default) => ValueTask.FromResult<IReadOnlyList<PermissionAuditBreakdown>>([]);

        /// <inheritdoc/>
        public ValueTask InvalidateWorkspaceAsync(Guid workspaceId, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc/>
        public ValueTask InvalidateGlobalAsync(CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
    }

    /// <summary>
    /// Stub <see cref="IWorkspaceOverlayService"/> returning configurable save outcomes.
    /// </summary>
    /// <param name="overlays">Seeded overlays.</param>
    private sealed class StubWorkspaceOverlayService(List<WorkspaceOverlay> overlays) : IWorkspaceOverlayService
    {
        /// <summary>
        /// Gets or sets the next result returned by create, save, duplicate, or import calls.
        /// </summary>
        public OverlaySaveResult? NextSaveResult { get; set; }

        /// <summary>
        /// Gets the last slug override passed to <see cref="ImportJsonAsync"/>.
        /// </summary>
        public string? LastImportSlugOverride { get; private set; }

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<WorkspaceOverlay>> ListAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<WorkspaceOverlay>>([.. overlays.Where(o => o.WorkspaceId == workspaceId)]);

        /// <inheritdoc/>
        public ValueTask<WorkspaceOverlay?> GetByIdAsync(Guid workspaceId, Guid overlayId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(overlays.FirstOrDefault(o => (workspaceId == Guid.Empty || o.WorkspaceId == workspaceId) && o.Id == overlayId));

        /// <inheritdoc/>
        public ValueTask<WorkspaceOverlay?> GetBySlugAsync(Guid workspaceId, string slug, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(overlays.FirstOrDefault(o => o.WorkspaceId == workspaceId && string.Equals(o.Slug, slug, StringComparison.OrdinalIgnoreCase)));

        /// <inheritdoc/>
        public ValueTask<OverlaySaveResult> CreateAsync(OverlayCreateRequest request, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this.NextSaveResult ?? new OverlaySaveResult(true, OverlaySaveStatus.Succeeded, overlays[0], 1));

        /// <inheritdoc/>
        public ValueTask<OverlaySaveResult> SaveAsync(OverlaySaveRequest request, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this.NextSaveResult ?? new OverlaySaveResult(true, OverlaySaveStatus.Succeeded, overlays[0], 2));

        /// <inheritdoc/>
        public ValueTask<bool> DeleteAsync(Guid workspaceId, Guid overlayId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(overlays.RemoveAll(o => o.WorkspaceId == workspaceId && o.Id == overlayId) > 0);

        /// <inheritdoc/>
        public ValueTask<OverlaySaveResult> DuplicateAsync(Guid workspaceId, Guid overlayId, string? newName = null, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this.NextSaveResult ?? new OverlaySaveResult(true, OverlaySaveStatus.Succeeded, overlays[0], 1));

        /// <inheritdoc/>
        public ValueTask<string> ExportJsonAsync(Guid workspaceId, Guid overlayId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult("{\"formatVersion\":1,\"name\":\"Export\"}");

        /// <inheritdoc/>
        public ValueTask<OverlaySaveResult> ImportJsonAsync(Guid workspaceId, string json, string? slugOverride = null, CancellationToken cancellationToken = default)
        {
            this.LastImportSlugOverride = slugOverride;
            return ValueTask.FromResult(this.NextSaveResult ?? new OverlaySaveResult(true, OverlaySaveStatus.Succeeded, overlays[0], 1));
        }
    }

    /// <summary>
    /// Stub <see cref="IOverlayCupService"/> capturing drops and returning configurable outcomes.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    private sealed class StubOverlayCupService(Guid workspaceId) : IOverlayCupService
    {
        /// <summary>
        /// Gets or sets the next drop result.
        /// </summary>
        public CupDropResult? NextDropResult { get; set; }

        /// <summary>
        /// Gets the last captured drop request.
        /// </summary>
        public CupDropRequest? LastDropRequest { get; private set; }

        /// <inheritdoc/>
        public ValueTask<CupDropResult> DropTokensAsync(CupDropRequest request, CancellationToken cancellationToken = default)
        {
            this.LastDropRequest = request;
            return ValueTask.FromResult(this.NextDropResult ?? new CupDropResult(true, Guid.CreateVersion7(), request.CupSlugOrId, request.Tokens.Count, request.Tokens.Count, request.IsTest));
        }

        /// <inheritdoc/>
        public ValueTask<CupStateSnapshot?> GetCupStateAsync(Guid workspaceId, string cupSlugOrId, CancellationToken cancellationToken = default) => ValueTask.FromResult<CupStateSnapshot?>(null);

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<CupStateSnapshot>> ListCupsAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<CupStateSnapshot>>([new CupStateSnapshot(Guid.CreateVersion7(), workspaceId, "bits", null, null, 100, 50, CupOverflowBehavior.SpillOver, "glass", null, null, [], _fixedNow)]);

        /// <inheritdoc/>
        public ValueTask<CupStateSnapshot> ConfigureCupAsync(CupConfigureRequest request, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<CupStateSnapshot?> ClearCupAsync(Guid workspaceId, string cupSlugOrId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<CupStateSnapshot?>(string.Equals(cupSlugOrId, "bits", StringComparison.OrdinalIgnoreCase)
                ? new CupStateSnapshot(Guid.CreateVersion7(), workspaceId, "bits", null, null, 100, 50, CupOverflowBehavior.SpillOver, "glass", null, null, [], _fixedNow)
                : null);

        /// <summary>
        /// Gets the owning workspace identifier configured for this stub.
        /// </summary>
        public Guid WorkspaceId => workspaceId;
    }

    /// <summary>
    /// Stub <see cref="IWorkspaceMediaAssetService"/> returning a single known asset.
    /// </summary>
    /// <param name="asset">The known media asset.</param>
    private sealed class StubMediaAssetService(WorkspaceMediaAsset asset) : IWorkspaceMediaAssetService
    {
        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<WorkspaceMediaAsset>> ListAsync(Guid workspaceId, CancellationToken cancellationToken = default) => ValueTask.FromResult<IReadOnlyList<WorkspaceMediaAsset>>([asset]);

        /// <inheritdoc/>
        public ValueTask<WorkspaceMediaAsset?> GetByIdAsync(Guid workspaceId, Guid assetId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<WorkspaceMediaAsset?>(asset.WorkspaceId == workspaceId && asset.Id == assetId ? asset : null);

        /// <inheritdoc/>
        public ValueTask<WorkspaceMediaAsset?> GetByPathAsync(Guid workspaceId, string vfsPath, CancellationToken cancellationToken = default) => ValueTask.FromResult<WorkspaceMediaAsset?>(null);

        /// <inheritdoc/>
        public ValueTask<WorkspaceMediaStorageSummary> GetStorageSummaryAsync(Guid workspaceId, CancellationToken cancellationToken = default) => ValueTask.FromResult(new WorkspaceMediaStorageSummary(4, 1024, 512, 0, 1024, 1));

        /// <inheritdoc/>
        public ValueTask<MediaUploadResult> UploadAsync(MediaUploadRequest request, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<MediaDeleteResult> DeleteAsync(Guid workspaceId, Guid assetId, bool force = false, CancellationToken cancellationToken = default) => ValueTask.FromResult(new MediaDeleteResult(false, MediaDeleteStatus.NotFound, []));
    }

    /// <summary>
    /// Stub <see cref="IMediaBlobStore"/> returning a fresh stream or <see langword="null"/>.
    /// </summary>
    /// <param name="data">The blob byte payload.</param>
    private sealed class StubMediaBlobStore(byte[] data) : IMediaBlobStore
    {
        /// <summary>
        /// Gets or sets a value indicating whether <see cref="OpenReadAsync"/> returns <see langword="null"/>.
        /// </summary>
        public bool ReturnNull { get; set; }

        /// <inheritdoc/>
        public ValueTask WriteIfMissingAsync(Guid workspaceId, string sha256, Stream content, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc/>
        public ValueTask<Stream?> OpenReadAsync(Guid workspaceId, string sha256, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<Stream?>(this.ReturnNull ? null : new MemoryStream(data, writable: false));

        /// <inheritdoc/>
        public ValueTask<bool> ExistsAsync(Guid workspaceId, string sha256, CancellationToken cancellationToken = default) => ValueTask.FromResult(!this.ReturnNull);

        /// <inheritdoc/>
        public ValueTask<bool> DeleteIfUnusedAsync(Guid workspaceId, string sha256, CancellationToken cancellationToken = default) => ValueTask.FromResult(false);
    }

    /// <summary>
    /// Mutable <see cref="IMfaPolicyService"/> for MFA endpoint tests.
    /// </summary>
    /// <param name="initialPolicy">The initial effective MFA policy.</param>
    private sealed class MutableMfaPolicyService(EffectiveMfaPolicy initialPolicy) : IMfaPolicyService
    {
        /// <summary>
        /// Gets or sets the effective policy returned by all queries.
        /// </summary>
        public EffectiveMfaPolicy Policy { get; set; } = initialPolicy;

        /// <inheritdoc/>
        public EffectiveMfaPolicy ComputeEffectivePolicy(InstanceSettings instanceSettings, Workspace? workspace = null) => this.Policy;

        /// <inheritdoc/>
        public ValueTask<EffectiveMfaPolicy> GetEffectivePolicyAsync(Guid? workspaceId = null, CancellationToken cancellationToken = default) => ValueTask.FromResult(this.Policy);

        /// <inheritdoc/>
        public ValueTask<EffectiveMfaPolicy> GetEffectivePolicyForUserAsync(PanelUser user, IReadOnlyList<UserLoginIdentity> identities, IReadOnlyCollection<string>? oidcGroupClaims = null, Guid? workspaceId = null, CancellationToken cancellationToken = default) => ValueTask.FromResult(this.Policy);

        /// <inheritdoc/>
        public ValueTask<bool> IsLoginMfaRequiredAsync(PanelUser user, IReadOnlyList<UserLoginIdentity> identities, IReadOnlyCollection<string>? oidcGroupClaims = null, Guid? workspaceId = null, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this.Policy.LoginMfaRequirement != PanelLoginMfaRequirement.Optional);
    }

    /// <summary>
    /// Stub <see cref="IInstanceSettingsService"/> wrapping a mutable settings object.
    /// </summary>
    /// <param name="settings">The mutable settings instance.</param>
    private sealed class StubInstanceSettingsService(InstanceSettings settings) : IInstanceSettingsService
    {
        /// <summary>
        /// Gets the mutable instance settings.
        /// </summary>
        public InstanceSettings Settings => settings;

        /// <inheritdoc/>
        public event EventHandler<InstanceSettingsChangedEventArgs>? SettingsChanged
        {
            add { }
            remove { }
        }

        /// <inheritdoc/>
        public ValueTask<InstanceSettings> GetAsync(CancellationToken cancellationToken = default) => ValueTask.FromResult(settings);

        /// <inheritdoc/>
        public ValueTask UpdateAsync(InstanceSettings updated, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
    }

    /// <summary>
    /// Deterministic <see cref="ITotpService"/> accepting <c>"123456"</c>.
    /// </summary>
    private sealed class SimpleTotpService : ITotpService
    {
        /// <inheritdoc/>
        public string GenerateSecretBase32(int numBytes = 20) => "JBSWY3DPEHPK3PXP";

        /// <inheritdoc/>
        public Uri BuildOtpAuthUri(string issuer, string accountName, string secretBase32) => new($"otpauth://totp/{Uri.EscapeDataString(issuer)}:{Uri.EscapeDataString(accountName)}?secret={secretBase32}&issuer={Uri.EscapeDataString(issuer)}");

        /// <inheritdoc/>
        public string ComputeCode(string secretBase32, DateTimeOffset timestamp) => "123456";

        /// <inheritdoc/>
        public bool VerifyCode(string secretBase32, string code, int allowedStepDrift = 1) => string.Equals(code, "123456", StringComparison.Ordinal);

        /// <inheritdoc/>
        public IReadOnlyList<string> GenerateRecoveryCodes(int count = 10) => [.. Enumerable.Range(1, count).Select(static i => $"RC-{i:D4}")];

        /// <inheritdoc/>
        public string HashRecoveryCode(string code) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(code)));

        /// <inheritdoc/>
        public bool VerifyRecoveryCode(string code, string expectedHashHex) => string.Equals(this.HashRecoveryCode(code), expectedHashHex, StringComparison.Ordinal);
    }

    /// <summary>
    /// Configurable <see cref="IPasskeyHandler{PanelUser}"/> for deterministic WebAuthn endpoint tests.
    /// </summary>
    private sealed class StubPasskeyHandler : IPasskeyHandler<PanelUser>
    {
        /// <summary>
        /// Gets or sets a value indicating whether attestation should fail.
        /// </summary>
        public bool FailAttestation { get; set; }

        /// <summary>
        /// Gets or sets a value indicating whether assertion should fail.
        /// </summary>
        public bool FailAssertion { get; set; }

        /// <summary>
        /// Gets or sets the user returned by successful assertions.
        /// </summary>
        public PanelUser? TargetUser { get; set; }

        /// <inheritdoc/>
        public Task<PasskeyCreationOptionsResult> MakeCreationOptionsAsync(PasskeyUserEntity user, HttpContext httpContext) =>
            Task.FromResult(new PasskeyCreationOptionsResult
            {
                CreationOptionsJson = "{\"challenge\":\"c\"}",
                AttestationState = "attest-state",
            });

        /// <inheritdoc/>
        public Task<PasskeyRequestOptionsResult> MakeRequestOptionsAsync(PanelUser? user, HttpContext httpContext) =>
            Task.FromResult(new PasskeyRequestOptionsResult
            {
                RequestOptionsJson = "{\"challenge\":\"r\"}",
                AssertionState = "assert-state",
            });

        /// <inheritdoc/>
        public Task<PasskeyAttestationResult> PerformAttestationAsync(PasskeyAttestationContext context)
        {
            if (this.FailAttestation)
            {
                return Task.FromResult(PasskeyAttestationResult.Fail(new PasskeyException("Attestation failed.")));
            }
            UserPasskeyInfo passkey = new([1, 2, 3], [4, 5], _fixedNow, 1, ["internal"], true, true, false, [6], [7]);
            PasskeyUserEntity entity = new()
            {
                Id = (this.TargetUser?.Id ?? Guid.CreateVersion7()).ToString("D"),
                Name = this.TargetUser?.DisplayName ?? "test",
                DisplayName = this.TargetUser?.DisplayName ?? "test",
            };
            return Task.FromResult(PasskeyAttestationResult.Success(passkey, entity));
        }

        /// <inheritdoc/>
        public Task<PasskeyAssertionResult<PanelUser>> PerformAssertionAsync(PasskeyAssertionContext context)
        {
            if (this.FailAssertion || this.TargetUser is null)
            {
                return Task.FromResult(PasskeyAssertionResult.Fail<PanelUser>(new PasskeyException("Assertion failed.")));
            }
            UserPasskeyInfo passkey = new([1, 2, 3], [4, 5], _fixedNow, 2, ["internal"], true, true, false, [6], [7]);
            return Task.FromResult(PasskeyAssertionResult.Success(passkey, this.TargetUser));
        }
    }

    /// <summary>
    /// Stub <see cref="IOAuthClientConfigResolver"/> returning a configurable configuration.
    /// </summary>
    private sealed class StubOAuthConfigResolver : IOAuthClientConfigResolver
    {
        /// <summary>
        /// Gets or sets the next resolved config.
        /// </summary>
        public ResolvedOAuthClientConfig? NextConfig { get; set; }

        /// <inheritdoc/>
        public ValueTask<ResolvedOAuthClientConfig?> ResolveAsync(string platformId, Guid? workspaceId = null, PlatformUserIdentity? actor = null, string? flow = null, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this.NextConfig);
    }

    /// <summary>
    /// Stub <see cref="IPlatformOAuthProvider"/> building loopback-safe authorization URIs.
    /// </summary>
    /// <param name="platformId">The platform identifier.</param>
    private sealed class StubPlatformOAuthProvider(string platformId) : IPlatformOAuthProvider
    {
        /// <summary>
        /// Gets or sets the next token result returned by <see cref="ExchangeCodeAsync"/>.
        /// </summary>
        public PlatformOAuthTokenResult NextToken { get; set; } = new("access-token", "refresh-token", _fixedNow.AddHours(1), ["user:read:email"], "bearer", null, "tw-1", "streamer", "Streamer");

        /// <inheritdoc/>
        public string PlatformId => platformId;

        /// <inheritdoc/>
        public IReadOnlyList<string> DefaultLoginScopes => ["openid", "user:read:email"];

        /// <inheritdoc/>
        public IReadOnlyList<string> DefaultBroadcasterScopes => ["channel:read:redemptions"];

        /// <inheritdoc/>
        public IReadOnlyList<string> DefaultBotScopes => ["chat:read", "chat:edit"];

        /// <inheritdoc/>
        public Uri BuildAuthorizationUri(string clientId, Uri redirectUri, IReadOnlyCollection<string>? scopes, string state, bool forceVerify = false, string? nonce = null, string? codeChallenge = null, string? codeChallengeMethod = null)
        {
            string scopeStr = scopes is null ? string.Empty : string.Join(' ', scopes);
            return new Uri($"https://oauth.local/authorize?client_id={Uri.EscapeDataString(clientId)}&state={Uri.EscapeDataString(state)}&scope={Uri.EscapeDataString(scopeStr)}");
        }

        /// <inheritdoc/>
        public ValueTask<PlatformOAuthTokenResult> ExchangeCodeAsync(string clientId, string? clientSecret, string code, Uri redirectUri, string? expectedNonce = null, string? codeVerifier = null, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this.NextToken);

        /// <inheritdoc/>
        public ValueTask<PlatformOAuthTokenResult> RefreshTokenAsync(string clientId, string? clientSecret, string refreshToken, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this.NextToken);

        /// <inheritdoc/>
        public ValueTask<PlatformTokenValidationResult> ValidateTokenAsync(string accessToken, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask RevokeTokenAsync(string clientId, string token, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
    }

    /// <summary>
    /// Stub <see cref="IPlatformCredentialStore"/>.
    /// </summary>
    private sealed class StubPlatformCredentialStore : IPlatformCredentialStore
    {
        /// <inheritdoc/>
        public ValueTask<PlatformCredential?> GetCredentialRecordAsync(Guid? workspaceId, string platformId, TokenRole tokenRole, CancellationToken cancellationToken = default) => ValueTask.FromResult<PlatformCredential?>(null);

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<PlatformCredential>> GetCredentialsForWorkspaceAsync(Guid? workspaceId, CancellationToken cancellationToken = default) => ValueTask.FromResult<IReadOnlyList<PlatformCredential>>([]);

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<PlatformCredential>> GetAllCredentialsAsync(CancellationToken cancellationToken = default) => ValueTask.FromResult<IReadOnlyList<PlatformCredential>>([]);

        /// <inheritdoc/>
        public ValueTask<(bool Found, CredentialStatus Status, PlatformTokenPayload? Payload)> TryGetTokenAsync(Guid? workspaceId, string platformId, TokenRole tokenRole, CancellationToken cancellationToken = default) => ValueTask.FromResult<(bool, CredentialStatus, PlatformTokenPayload?)>((false, CredentialStatus.Active, null));

        /// <inheritdoc/>
        public ValueTask<PlatformCredential> SaveTokenAsync(Guid? workspaceId, string platformId, TokenRole tokenRole, PlatformTokenPayload payload, CredentialStatus status = CredentialStatus.Active, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(new PlatformCredential { WorkspaceId = workspaceId, PlatformId = platformId, TokenRole = tokenRole, Status = status });

        /// <inheritdoc/>
        public ValueTask<bool> UpdateStatusAsync(Guid? workspaceId, string platformId, TokenRole tokenRole, CredentialStatus status, CancellationToken cancellationToken = default) => ValueTask.FromResult(false);

        /// <inheritdoc/>
        public ValueTask<bool> DeleteTokenAsync(Guid? workspaceId, string platformId, TokenRole tokenRole, CancellationToken cancellationToken = default) => ValueTask.FromResult(false);
    }

    /// <summary>
    /// Stub <see cref="IExternalOidcProviderStore"/>.
    /// </summary>
    private sealed class StubExternalOidcProviderStore : IExternalOidcProviderStore
    {
        /// <summary>
        /// Gets or sets the provider returned for matching slugs.
        /// </summary>
        public ExternalOidcProvider? Provider { get; set; }

        /// <summary>
        /// Gets or sets the secret retrieval result.
        /// </summary>
        public (bool Success, string? ClientSecret, CredentialStatus Status) SecretResult { get; set; } = (true, "secret", CredentialStatus.Active);

        /// <inheritdoc/>
        public ValueTask<ExternalOidcProvider?> GetByIdAsync(Guid providerId, CancellationToken cancellationToken = default) => ValueTask.FromResult(this.Provider);

        /// <inheritdoc/>
        public ValueTask<ExternalOidcProvider?> GetBySlugAsync(Guid? workspaceId, string slug, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this.Provider is not null && string.Equals(this.Provider.Slug, slug, StringComparison.OrdinalIgnoreCase) ? this.Provider : null);

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<ExternalOidcProvider>> GetProvidersAsync(Guid? workspaceId, bool enabledOnly = false, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<ExternalOidcProvider>>(this.Provider is null ? [] : [this.Provider]);

        /// <inheritdoc/>
        public ValueTask<ExternalOidcProvider> UpsertAsync(ExternalOidcProvider provider, string? plaintextClientSecret = null, CancellationToken cancellationToken = default) => ValueTask.FromResult(provider);

        /// <inheritdoc/>
        public ValueTask<(bool Success, string? ClientSecret, CredentialStatus Status)> TryGetClientSecretAsync(Guid providerId, CancellationToken cancellationToken = default) => ValueTask.FromResult(this.SecretResult);

        /// <inheritdoc/>
        public ValueTask<bool> DeleteAsync(Guid providerId, CancellationToken cancellationToken = default) => ValueTask.FromResult(false);
    }

    /// <summary>
    /// Stub <see cref="IExternalOidcClient"/> returning deterministic authorization requests.
    /// </summary>
    private sealed class StubExternalOidcClient : IExternalOidcClient
    {
        /// <inheritdoc/>
        public ValueTask<ExternalOidcAuthorizationRequest> BuildAuthorizationRequestAsync(ExternalOidcProvider provider, Uri redirectUri, string? state = null, string? nonce = null, string? prompt = null, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(new ExternalOidcAuthorizationRequest(
                new Uri($"https://idp.local/authorize?state={Uri.EscapeDataString(state ?? "oidc-state")}"),
                state ?? "oidc-state",
                nonce ?? "oidc-nonce",
                "verifier-123",
                redirectUri));

        /// <inheritdoc/>
        public ValueTask<ExternalOidcAuthenticationResult> ExchangeCodeAsync(ExternalOidcProvider provider, string clientSecret, string code, Uri redirectUri, string codeVerifier, string expectedNonce, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(new ExternalOidcAuthenticationResult("sub-1", "oidc_user", "OIDC User", "u@example.com", ["mods"]));
    }

    /// <summary>
    /// In-process synchronous <see cref="IEventBus"/> that immediately invokes registered subscribers.
    /// </summary>
    private sealed class DispatchingEventBus : IEventBus
    {
        /// <summary>
        /// Registered handlers keyed by event CLR type.
        /// </summary>
        private readonly Dictionary<Type, List<Func<object, CancellationToken, ValueTask>>> _handlers = [];

        /// <inheritdoc/>
        public async ValueTask PublishAsync<TEvent>(TEvent eventData, CancellationToken cancellationToken = default)
            where TEvent : class
        {
            if (!this._handlers.TryGetValue(typeof(TEvent), out List<Func<object, CancellationToken, ValueTask>>? list))
            {
                return;
            }

            Func<object, CancellationToken, ValueTask>[] snapshot = [.. list];
            foreach (Func<object, CancellationToken, ValueTask> handler in snapshot)
            {
                await handler(eventData, cancellationToken).ConfigureAwait(false);
            }
        }

        /// <inheritdoc/>
        public IDisposable Subscribe<TEvent>(Func<TEvent, CancellationToken, ValueTask> handler)
            where TEvent : class
        {
            if (!this._handlers.TryGetValue(typeof(TEvent), out List<Func<object, CancellationToken, ValueTask>>? list))
            {
                list = [];
                this._handlers[typeof(TEvent)] = list;
            }

            Func<object, CancellationToken, ValueTask> wrapped = (evt, ct) => handler((TEvent)evt, ct);
            list.Add(wrapped);
            return new SubscriptionHandle(list, wrapped);
        }

        /// <summary>
        /// Removes a subscribed handler upon disposal.
        /// </summary>
        /// <param name="list">The owning handler list.</param>
        /// <param name="handler">The wrapped handler delegate.</param>
        private sealed class SubscriptionHandle(List<Func<object, CancellationToken, ValueTask>> list, Func<object, CancellationToken, ValueTask> handler) : IDisposable
        {
            /// <inheritdoc/>
            public void Dispose() => _ = list.Remove(handler);
        }
    }

    /// <summary>
    /// Stub <see cref="IWorkspaceShardRouter"/> owning a single workspace identifier.
    /// </summary>
    /// <param name="ownedWorkspaceId">The workspace owned by the current node.</param>
    private sealed class StubShardRouter(Guid ownedWorkspaceId) : IWorkspaceShardRouter
    {
        /// <inheritdoc/>
        public bool IsWorkspaceOwnedByCurrentNode(Guid workspaceId) => workspaceId == ownedWorkspaceId;

        /// <inheritdoc/>
        public int GetShardForWorkspace(Guid workspaceId) => workspaceId == ownedWorkspaceId ? 0 : 1;
    }

    /// <summary>
    /// <see cref="IAnnouncementQueueService"/> stub delegating <see cref="ProcessDueItemsAsync"/> to a callback.
    /// </summary>
    /// <param name="initialCallback">Callback invoked when due items are processed.</param>
    private sealed class CallbackAnnouncementQueueService(Func<Guid, ValueTask<int>> initialCallback) : IAnnouncementQueueService
    {
        /// <summary>
        /// Gets or sets the callback invoked by <see cref="ProcessDueItemsAsync"/>.
        /// </summary>
        public Func<Guid, ValueTask<int>> Callback { get; set; } = initialCallback;

        /// <inheritdoc/>
        public ValueTask<int> ProcessDueItemsAsync(Guid? workspaceId = null, CancellationToken cancellationToken = default) =>
            this.Callback(workspaceId ?? Guid.Empty);

        /// <inheritdoc/>
        public ValueTask<AnnouncementEnqueueResult> EnqueueAsync(AnnouncementEnqueueRequest request, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<AnnouncementQueueItem>> GetItemsAsync(Guid workspaceId, AnnouncementItemStatus? status = null, CancellationToken cancellationToken = default) => ValueTask.FromResult<IReadOnlyList<AnnouncementQueueItem>>([]);

        /// <inheritdoc/>
        public ValueTask SetHoldReasonAsync(Guid workspaceId, QueuePauseReason reason, AnnouncementHoldScope scope = AnnouncementHoldScope.All, string? channelName = null, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc/>
        public ValueTask ClearHoldReasonAsync(Guid workspaceId, QueuePauseReason reason, AnnouncementHoldScope scope = AnnouncementHoldScope.All, string? channelName = null, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc/>
        public ValueTask<QueuePauseReason> GetActiveHoldReasonsAsync(Guid workspaceId, AnnouncementHoldScope scope = AnnouncementHoldScope.All, string? channelName = null, CancellationToken cancellationToken = default) => ValueTask.FromResult(QueuePauseReason.None);

        /// <inheritdoc/>
        public ValueTask ConfigureWorkspacePolicyAsync(AnnouncementQueuePolicy policy, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc/>
        public ValueTask<AnnouncementQueuePolicy> GetWorkspacePolicyAsync(Guid workspaceId, CancellationToken cancellationToken = default) => ValueTask.FromResult(new AnnouncementQueuePolicy(workspaceId));

        /// <inheritdoc/>
        public ValueTask NotifyStreamOnlineAsync(Guid workspaceId, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc/>
        public ValueTask NotifyStreamOfflineAsync(Guid workspaceId, int postStreamGracePeriodMinutes = 30, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc/>
        public ValueTask<bool> ApproveItemAsync(Guid workspaceId, Guid itemId, bool stripViewerMessage = false, CancellationToken cancellationToken = default) => ValueTask.FromResult(false);

        /// <inheritdoc/>
        public ValueTask<bool> RejectItemAsync(Guid workspaceId, Guid itemId, CancellationToken cancellationToken = default) => ValueTask.FromResult(false);

        /// <inheritdoc/>
        public ValueTask<bool> AcknowledgePlaybackCompletedAsync(Guid workspaceId, Guid itemId, CancellationToken cancellationToken = default) => ValueTask.FromResult(false);

        /// <inheritdoc/>
        public ValueTask<bool> IsTtsMutedAsync(Guid workspaceId, CancellationToken cancellationToken = default) => ValueTask.FromResult(false);

        /// <inheritdoc/>
        public ValueTask SetTtsMutedAsync(Guid workspaceId, bool isMuted, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc/>
        public ValueTask<bool> SkipCurrentAsync(Guid workspaceId, CancellationToken cancellationToken = default) => ValueTask.FromResult(false);

        /// <inheritdoc/>
        public ValueTask<int> ClearQueuedAsync(Guid workspaceId, CancellationToken cancellationToken = default) => ValueTask.FromResult(0);

        /// <inheritdoc/>
        public ValueTask<bool> ReorderItemAsync(Guid workspaceId, Guid itemId, int newIndex, CancellationToken cancellationToken = default) => ValueTask.FromResult(false);

        /// <inheritdoc/>
        public ValueTask<bool> PlayNextNowAsync(Guid workspaceId, Guid itemId, CancellationToken cancellationToken = default) => ValueTask.FromResult(false);

        /// <inheritdoc/>
        public ValueTask<bool> ReplayItemAsync(Guid workspaceId, Guid itemId, CancellationToken cancellationToken = default) => ValueTask.FromResult(false);
    }

    /// <summary>
    /// Throwing <see cref="IHubContext{OverlayHub, IOverlayClient}"/> verifying remote alert dispatch error isolation.
    /// </summary>
    private sealed class ThrowingOverlayHubContext : IHubContext<OverlayHub, IOverlayClient>
    {
        /// <inheritdoc/>
        public IHubClients<IOverlayClient> Clients => throw new InvalidOperationException("hub boom");

        /// <inheritdoc/>
        public IGroupManager Groups => new StubGroupManager();
    }

    /// <summary>
    /// Minimal <see cref="IPollService"/> stub supporting active listing and pinned lookup by identifier.
    /// </summary>
    /// <param name="polls">Seeded poll records.</param>
    private sealed class StubPollService(List<WorkspacePoll> polls) : IPollService
    {
        /// <inheritdoc/>
        public ValueTask<WorkspacePoll?> GetByIdAsync(Guid workspaceId, Guid pollId, bool includeDetails = true, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(polls.FirstOrDefault(p => p.WorkspaceId == workspaceId && p.Id == pollId));

        /// <inheritdoc/>
        public ValueTask<WorkspacePoll?> GetBySlugAsync(Guid workspaceId, string slug, bool includeDetails = true, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<WorkspacePoll?>(null);

        /// <inheritdoc/>
        public ValueTask<WorkspacePoll?> GetPrimaryActiveAsync(Guid workspaceId, bool includeDetails = true, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(polls.FirstOrDefault(p => p.WorkspaceId == workspaceId && p.IsPrimary));

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<WorkspacePoll>> ListByWorkspaceAsync(Guid workspaceId, bool includeClosed = true, bool includeDetails = true, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<WorkspacePoll>>([.. polls.Where(p => p.WorkspaceId == workspaceId && (includeClosed || p.IsPrimary))]);

        /// <inheritdoc/>
        public ValueTask<WorkspacePoll> CreateDraftAsync(PollDraft draft, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<WorkspacePoll> UpdateAsync(Guid workspaceId, Guid pollId, PollDraft update, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<WorkspacePoll> OpenAsync(Guid workspaceId, Guid pollId, bool? setAsPrimary = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<WorkspacePoll> LockAsync(Guid workspaceId, Guid pollId, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<WorkspacePoll> UnlockAsync(Guid workspaceId, Guid pollId, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<WorkspacePoll> CloseAsync(Guid workspaceId, Guid pollId, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<WorkspacePoll> SetPrimaryAsync(Guid workspaceId, Guid pollId, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<WorkspacePoll> ResetVotesAsync(Guid workspaceId, Guid pollId, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<bool> DeleteAsync(Guid workspaceId, Guid pollId, CancellationToken cancellationToken = default) => ValueTask.FromResult(false);

        /// <inheritdoc/>
        public ValueTask<PollDraft> BuildCloneDraftAsync(Guid workspaceId, Guid sourcePollId, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<PollVoteResult> CastVoteByOptionIdsAsync(PollVoteByOptionIdsRequest request, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<PollVoteResult> CastVoteFromInputAsync(PollVoteFromInputRequest request, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<PollResultsSnapshot?> GetPollResultsAsync(Guid workspaceId, Guid pollId, bool includeHiddenResults = false, Guid? viewerProfileId = null, string? platformId = null, string? platformUserId = null, CancellationToken cancellationToken = default) => ValueTask.FromResult<PollResultsSnapshot?>(null);
    }

    /// <summary>
    /// Stub <see cref="IServer"/> exposing mutable <see cref="IServerAddressesFeature.Addresses"/>.
    /// </summary>
    private sealed class StubServerWithAddresses : IServer
    {
        /// <summary>
        /// Backing server addresses feature.
        /// </summary>
        private readonly ServerAddressesFeature _addressesFeature = new();

        /// <summary>
        /// Initializes a new instance of the <see cref="StubServerWithAddresses"/> class.
        /// </summary>
        /// <param name="initialAddresses">Initial binding addresses.</param>
        public StubServerWithAddresses(IEnumerable<string> initialAddresses)
        {
            foreach (string address in initialAddresses)
            {
                this._addressesFeature.Addresses.Add(address);
            }

            this.Features = new FeatureCollection();
            this.Features.Set<IServerAddressesFeature>(this._addressesFeature);
        }

        /// <summary>
        /// Gets the mutable binding address collection.
        /// </summary>
        public ICollection<string> Addresses => this._addressesFeature.Addresses;

        /// <inheritdoc/>
        public IFeatureCollection Features { get; }

        /// <inheritdoc/>
        public Task StartAsync<TContext>(IHttpApplication<TContext> application, CancellationToken cancellationToken)
            where TContext : notnull => Task.CompletedTask;

        /// <inheritdoc/>
        public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        /// <inheritdoc/>
        public void Dispose()
        {
        }
    }

    #endregion
}
