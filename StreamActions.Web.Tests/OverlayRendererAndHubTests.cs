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

using FluentAssertions;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using StreamActions.Core.Auth;
using StreamActions.Core.Configuration;
using StreamActions.Core.Counters;
using StreamActions.Core.Engagement;
using StreamActions.Core.Entities.Auth;
using StreamActions.Core.Entities.Configuration;
using StreamActions.Core.Entities.Features;
using StreamActions.Core.Entities.Workspaces;
using StreamActions.Core.Events;
using StreamActions.Core.Overlays;
using StreamActions.Core.Polls;
using StreamActions.Core.Queues;
using StreamActions.Core.Raffles;
using StreamActions.Core.Security;
using StreamActions.Core.SongRequests;
using StreamActions.Core.Timers;
using StreamActions.Core.Workspaces;
using StreamActions.Database;
using StreamActions.Database.Services;
using StreamActions.Web.Endpoints;
using StreamActions.Web.Hubs;
using StreamActions.Web.Overlays;
using StreamActions.Web.Security;
using System.Buffers.Binary;
using System.Diagnostics.CodeAnalysis;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Threading.RateLimiting;
using System.Text.Encodings.Web;
using System.Text.Json;
using Xunit;
using XunitTestContext = Xunit.TestContext;

namespace StreamActions.Web.Tests;

/// <summary>
/// Comprehensive tests for <see cref="OverlayCspBuilder"/>, <see cref="SecurityHeadersMiddleware"/>,
/// <see cref="OverlaySessionCookieService"/>, <see cref="OverlayPresenceTracker"/>,
/// <see cref="OverlayHub"/>, <see cref="OverlayAlertDispatcher"/>, <see cref="OverlayHubEventBridge"/>,
/// and <see cref="OverlayEndpoints"/>.
/// </summary>
public sealed class OverlayRendererAndHubTests
{
    #region OverlayCspBuilder

    /// <summary>
    /// Verifies that <see cref="OverlayCspBuilder"/> locks down the baseline CSP to <c>'self'</c>
    /// and enables Twitch clips, external fonts, and emote CDNs strictly when configured and permitted.
    /// </summary>
    [Fact]
    [Trait("Member", "OverlayCspBuilder")]
    public void OverlayCspBuilder_BuildsDynamicPerOverlayCspScopedToEnabledComponentsAndPermissions()
    {
        OverlayCspBuilder builder = new();

        WorkspaceOverlay emptyOverlay = new()
        {
            Id = Guid.CreateVersion7(),
            WorkspaceId = Guid.CreateVersion7(),
            Name = "Baseline",
            Slug = "baseline",
            DefinitionJson = OverlayJson.SerializeDefinition(new OverlayDefinitionDocument()),
        };

        string baselineCsp = builder.Build(emptyOverlay, externalFontsGranted: false);
        _ = baselineCsp.Should().Be(
            "default-src 'self'; object-src 'none'; script-src 'self'; style-src 'self'; img-src 'self' data:; media-src 'self'; font-src 'self'; connect-src 'self' ws: wss:; frame-src 'none'");

        // External fonts URL present, but permission NOT granted -> font origins remain excluded.
        WorkspaceOverlay fontWithoutGrant = new()
        {
            Id = Guid.CreateVersion7(),
            WorkspaceId = emptyOverlay.WorkspaceId,
            Name = "FontsDenied",
            Slug = "fonts-denied",
            DefinitionJson = OverlayJson.SerializeDefinition(new OverlayDefinitionDocument()),
            ExternalFontUrlsJson = "[\"https://fonts.googleapis.com/css2?family=Inter\"]",
        };

        string deniedFontCsp = builder.Build(fontWithoutGrant, externalFontsGranted: false);
        _ = deniedFontCsp.Should().NotContain("fonts.googleapis.com");
        _ = deniedFontCsp.Should().NotContain("fonts.gstatic.com");

        // External fonts granted + referenced -> adds googleapis to style-src and gstatic to font-src.
        string allowedFontCsp = builder.Build(fontWithoutGrant, externalFontsGranted: true);
        _ = allowedFontCsp.Should().Contain("style-src 'self' https://fonts.googleapis.com");
        _ = allowedFontCsp.Should().Contain("font-src 'self' https://fonts.gstatic.com");

        // External fonts granted, but NOT referenced -> remains locked to 'self'.
        string unusedFontCsp = builder.Build(emptyOverlay, externalFontsGranted: true);
        _ = unusedFontCsp.Should().Be(baselineCsp);

        // Raid clip player + flying_emotes (Twitch + BTTV only, no FFZ) -> adds clips.twitch.tv, jtvnw, betterttv, NOT frankerfacez.
        WorkspaceOverlay scopedOverlay = new()
        {
            Id = Guid.CreateVersion7(),
            WorkspaceId = emptyOverlay.WorkspaceId,
            Name = "Scoped",
            Slug = "scoped",
            DefinitionJson = OverlayJson.SerializeDefinition(new OverlayDefinitionDocument
            {
                Components =
                [
                    new OverlayComponentDefinition
                    {
                        Id = Guid.CreateVersion7(),
                        ComponentType = "raid_clip_player",
                    },
                    new OverlayComponentDefinition
                    {
                        Id = Guid.CreateVersion7(),
                        ComponentType = "flying_emotes",
                        ConfigJson = "{\"allowedProviders\":[\"twitch\",\"bttv\"]}",
                    },
                ],
            }),
        };

        string scopedCsp = builder.Build(scopedOverlay, externalFontsGranted: false);
        _ = scopedCsp.Should().Contain("frame-src https://clips.twitch.tv");
        _ = scopedCsp.Should().Contain("img-src 'self' data: https://static-cdn.jtvnw.net https://cdn.betterttv.net");
        _ = scopedCsp.Should().NotContain("cdn.frankerfacez.com");
        _ = scopedCsp.Should().NotContain("cdn.7tv.app");

        // bits_cup enables Twitch static CDN; flying_emotes with FFZ enables FrankerFaceZ only.
        WorkspaceOverlay cupAndFfz = new()
        {
            Id = Guid.CreateVersion7(),
            WorkspaceId = emptyOverlay.WorkspaceId,
            Name = "CupAndFfz",
            Slug = "cup-ffz",
            DefinitionJson = OverlayJson.SerializeDefinition(new OverlayDefinitionDocument
            {
                Components =
                [
                    new OverlayComponentDefinition
                    {
                        Id = Guid.CreateVersion7(),
                        ComponentType = "bits_cup",
                    },
                    new OverlayComponentDefinition
                    {
                        Id = Guid.CreateVersion7(),
                        ComponentType = "flying_emotes",
                        ConfigJson = "{\"allowedProviders\":[\"ffz\"]}",
                    },
                ],
            }),
        };

        string cupCsp = builder.Build(cupAndFfz, externalFontsGranted: false);
        _ = cupCsp.Should().Contain("frame-src 'none'");
        _ = cupCsp.Should().Contain("img-src 'self' data: https://static-cdn.jtvnw.net https://cdn.frankerfacez.com");
        _ = cupCsp.Should().NotContain("cdn.betterttv.net");
        _ = cupCsp.Should().NotContain("cdn.7tv.app");

        // flying_emotes with "7tv" enabled emits https://cdn.7tv.app in img-src.
        WorkspaceOverlay sevenTvOverlay = new()
        {
            Id = Guid.CreateVersion7(),
            WorkspaceId = emptyOverlay.WorkspaceId,
            Name = "SevenTvOnly",
            Slug = "seventv-only",
            DefinitionJson = OverlayJson.SerializeDefinition(new OverlayDefinitionDocument
            {
                Components =
                [
                    new OverlayComponentDefinition
                    {
                        Id = Guid.CreateVersion7(),
                        ComponentType = "flying_emotes",
                        ConfigJson = "{\"allowedProviders\":[\"twitch\",\"7tv\"]}",
                    },
                ],
            }),
        };

        string sevenTvCsp = builder.Build(sevenTvOverlay, externalFontsGranted: false);
        _ = sevenTvCsp.Should().Contain("img-src 'self' data: https://static-cdn.jtvnw.net https://cdn.7tv.app");
        _ = sevenTvCsp.Should().NotContain("cdn.frankerfacez.com");
        _ = sevenTvCsp.Should().NotContain("cdn.betterttv.net");

        // Boolean flag sevenTvEnabled also permits https://cdn.7tv.app.
        WorkspaceOverlay sevenTvFlagOverlay = new()
        {
            Id = Guid.CreateVersion7(),
            WorkspaceId = emptyOverlay.WorkspaceId,
            Name = "SevenTvFlag",
            Slug = "seventv-flag",
            DefinitionJson = OverlayJson.SerializeDefinition(new OverlayDefinitionDocument
            {
                Components =
                [
                    new OverlayComponentDefinition
                    {
                        Id = Guid.CreateVersion7(),
                        ComponentType = "flying_emotes",
                        ConfigJson = "{\"sevenTvEnabled\":true}",
                    },
                ],
            }),
        };

        string sevenTvFlagCsp = builder.Build(sevenTvFlagOverlay, externalFontsGranted: false);
        _ = sevenTvFlagCsp.Should().Contain("img-src 'self' data: https://cdn.7tv.app");
    }

    #endregion

    #region MapOverlayEndpoints

    /// <summary>
    /// Verifies <c>GET /overlay/{id}</c> HTML shell (<c>&lt;html lang dir&gt;</c>, <c>rtl</c> for <c>ar-SA</c>/<c>he-IL</c>,
    /// zero <c>/_blazor</c>, dynamic CSP preserved by <see cref="SecurityHeadersMiddleware"/>),
    /// <c>POST /overlay/{id}/session</c> cookie exchange status codes, and cookie-authenticated media serving.
    /// </summary>
    [Theory]
    [Trait("Member", "MapOverlayEndpoints")]
    [InlineData("en-US", "ltr", "America/New_York")]
    [InlineData("ar-SA", "rtl", "Asia/Riyadh")]
    [InlineData("he-IL", "rtl", "Asia/Jerusalem")]
    public async Task StandaloneOverlayEndpoints_ServeLocalizedHtmlWithPreservedDynamicCspAndShortLivedCookieMedia(
        string botCulture,
        string expectedDir,
        string timeZoneId)
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        string tempRoot = Path.Combine(Path.GetTempPath(), $"sa-overlay-web-{Guid.NewGuid():N}");
        try
        {
            FakeTimeProvider fakeTime = new(DateTimeOffset.UtcNow);
            using OverlayTestRig rig = await OverlayTestRig.CreateAsync(tempRoot, fakeTime, botCulture, timeZoneId, ct);

            // Upload an image asset into workspace Media VFS.
            byte[] pngBytes = CreatePngPayload(112, 256, 256);
            MediaUploadResult upload = await rig.MediaService.UploadAsync(
                new MediaUploadRequest(rig.Workspace.Id, "alerts/cheer.png", "Cheer Image", "image/png", new MemoryStream(pngBytes)),
                ct);
            _ = upload.Succeeded.Should().BeTrue();
            Guid assetId = upload.Asset!.Id;

            // Create an overlay with raid_clip_player and Twitch-only flying_emotes.
            OverlaySaveResult created = await rig.OverlayService.CreateAsync(
                new OverlayCreateRequest(
                    rig.Workspace.Id,
                    "Live Scene",
                    Slug: "live-scene",
                    Width: 1920,
                    Height: 1080,
                    Definition: new OverlayDefinitionDocument
                    {
                        Components =
                        [
                            new OverlayComponentDefinition
                            {
                                Id = Guid.CreateVersion7(),
                                ComponentType = "raid_clip_player",
                            },
                            new OverlayComponentDefinition
                            {
                                Id = Guid.CreateVersion7(),
                                ComponentType = "flying_emotes",
                                ConfigJson = "{\"allowedProviders\":[\"twitch\"]}",
                            },
                        ],
                    },
                    CustomCss: ".sa-overlay-canvas { opacity: 0.95; }"),
                ct);
            _ = created.Succeeded.Should().BeTrue();
            Guid overlayId = created.Overlay!.Id;
            Guid otherOverlayId = Guid.CreateVersion7();

            // 1. GET /overlay/{id} renders pure HTML with <html lang dir>, dynamic CSP preserved by SecurityHeadersMiddleware, and ZERO /_blazor.
            HttpResponseMessage htmlResp = await rig.AnonymousClient.GetAsync(
                new Uri($"/overlay/{overlayId:D}", UriKind.Relative), ct);
            _ = htmlResp.StatusCode.Should().Be(HttpStatusCode.OK);
            _ = htmlResp.Headers.TryGetValues("Content-Security-Policy", out IEnumerable<string>? cspValues).Should().BeTrue();
            string actualCsp = cspValues!.Single();
            _ = actualCsp.Should().Contain("frame-src https://clips.twitch.tv");
            _ = actualCsp.Should().Contain("img-src 'self' data: https://static-cdn.jtvnw.net");
            _ = actualCsp.Should().NotContain("unsafe-inline");

            string html = await htmlResp.Content.ReadAsStringAsync(ct);
            _ = html.Should().Contain($"<html lang=\"{botCulture}\" dir=\"{expectedDir}\">");
            _ = html.Should().Contain($"<meta name=\"time-zone\" content=\"{timeZoneId}\" />");
            _ = html.Should().Contain("/js/overlay-signalr.js");
            _ = html.Should().Contain("/js/overlay-renderer.js");
            _ = html.Should().Contain("/css/overlay-fonts.css");
            _ = html.Should().Contain("/css/overlay-renderer.css");
            _ = html.Should().NotContain("_blazor");
            _ = html.Should().NotContain("blazor.web.js");

            // 2. Panel route still receives strict frame-ancestors 'none' from SecurityHeadersMiddleware.
            HttpResponseMessage panelResp = await rig.AnonymousClient.GetAsync(new Uri("/healthz-panel-probe", UriKind.Relative), ct);
            _ = panelResp.Headers.TryGetValues("Content-Security-Policy", out IEnumerable<string>? panelCsp).Should().BeTrue();
            _ = panelCsp!.Single().Should().Contain("frame-ancestors 'none'");

            // 3. GET /overlay/{id}/styles.css returns sanitized CSS with nosniff.
            HttpResponseMessage cssResp = await rig.AnonymousClient.GetAsync(
                new Uri($"/overlay/{overlayId:D}/styles.css", UriKind.Relative), ct);
            _ = cssResp.StatusCode.Should().Be(HttpStatusCode.OK);
            _ = cssResp.Content.Headers.ContentType!.MediaType.Should().Be("text/css");
            _ = cssResp.Headers.TryGetValues("X-Content-Type-Options", out IEnumerable<string>? cssNosniff).Should().BeTrue();
            _ = cssNosniff!.Should().Contain("nosniff");
            _ = (await cssResp.Content.ReadAsStringAsync(ct)).Should().Contain("opacity: 0.95");

            // 4. Token-to-cookie exchange validation matrix.
            VerifierTokenCreationResult boundToken = await rig.TokenService.CreateTokenAsync(
                new CreateVerifierTokenRequest(
                    rig.Workspace.Id,
                    "Bound Overlay",
                    [VerifierTokenScopes.OverlayView],
                    OverlayId: overlayId),
                ct);
            VerifierTokenCreationResult wsWideToken = await rig.TokenService.CreateTokenAsync(
                new CreateVerifierTokenRequest(
                    rig.Workspace.Id,
                    "Workspace Overlay",
                    [VerifierTokenScopes.OverlayView]),
                ct);
            VerifierTokenCreationResult otherOverlayToken = await rig.TokenService.CreateTokenAsync(
                new CreateVerifierTokenRequest(
                    rig.Workspace.Id,
                    "Other Overlay",
                    [VerifierTokenScopes.OverlayView],
                    OverlayId: otherOverlayId),
                ct);
            VerifierTokenCreationResult wrongScopeToken = await rig.TokenService.CreateTokenAsync(
                new CreateVerifierTokenRequest(
                    rig.Workspace.Id,
                    "Wrong Scope",
                    [VerifierTokenScopes.ApiCommandsRead]),
                ct);
            VerifierTokenCreationResult expiringToken = await rig.TokenService.CreateTokenAsync(
                new CreateVerifierTokenRequest(
                    rig.Workspace.Id,
                    "Short Token",
                    [VerifierTokenScopes.OverlayView],
                    ExpiresAtUtc: fakeTime.GetUtcNow().AddMinutes(5)),
                ct);

            // Mismatched overlay -> 403 Forbidden.
            HttpResponseMessage mismatchResp = await rig.AnonymousClient.PostAsJsonAsync(
                new Uri($"/overlay/{overlayId:D}/session", UriKind.Relative),
                new { token = otherOverlayToken.RawToken },
                ct);
            _ = mismatchResp.StatusCode.Should().Be(HttpStatusCode.Forbidden);

            // Wrong scope -> 403 Forbidden.
            HttpResponseMessage wrongScopeResp = await rig.AnonymousClient.PostAsJsonAsync(
                new Uri($"/overlay/{overlayId:D}/session", UriKind.Relative),
                new { token = wrongScopeToken.RawToken },
                ct);
            _ = wrongScopeResp.StatusCode.Should().Be(HttpStatusCode.Forbidden);

            // Query-string token is ignored -> 401 Unauthorized.
            HttpResponseMessage queryResp = await rig.AnonymousClient.PostAsync(
                new Uri($"/overlay/{overlayId:D}/session?token={Uri.EscapeDataString(boundToken.RawToken)}", UriKind.Relative),
                content: null,
                ct);
            _ = queryResp.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

            // Expired token -> 401 Unauthorized.
            fakeTime.Advance(TimeSpan.FromMinutes(6));
            HttpResponseMessage expiredResp = await rig.AnonymousClient.PostAsJsonAsync(
                new Uri($"/overlay/{overlayId:D}/session", UriKind.Relative),
                new { token = expiringToken.RawToken },
                ct);
            _ = expiredResp.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

            // Workspace-wide overlay:view token via Authorization: Bearer -> 200 OK.
            using HttpRequestMessage wsBearerReq = new(
                HttpMethod.Post,
                new Uri($"/overlay/{overlayId:D}/session", UriKind.Relative));
            wsBearerReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", wsWideToken.RawToken);
            HttpResponseMessage wsSessionResp = await rig.AnonymousClient.SendAsync(wsBearerReq, ct);
            _ = wsSessionResp.StatusCode.Should().Be(HttpStatusCode.OK);

            // Bound overlay token via JSON body -> 200 OK + HttpOnly StreamActions.OverlaySession cookie.
            using HttpClientHandler cookieHandler = new() { UseCookies = true, CheckCertificateRevocationList = true };
            using HttpClient cookieClient = new(cookieHandler) { BaseAddress = rig.BaseUri };
            HttpResponseMessage boundSessionResp = await cookieClient.PostAsJsonAsync(
                new Uri($"/overlay/{overlayId:D}/session", UriKind.Relative),
                new { token = boundToken.RawToken },
                ct);
            _ = boundSessionResp.StatusCode.Should().Be(HttpStatusCode.OK);
            _ = boundSessionResp.Headers.TryGetValues("Set-Cookie", out IEnumerable<string>? setCookies).Should().BeTrue();
            string setCookieHeader = setCookies!.Single();
            _ = setCookieHeader.Should().Contain($"{OverlaySessionCookieService.CookieName}=");
            _ = setCookieHeader.Should().ContainEquivalentOf("httponly");

            // 5. Media serving: unauthenticated -> 401; cookie-authenticated -> 200 with nosniff & ETag; wrong overlay -> 403.
            HttpResponseMessage unauthMediaResp = await rig.AnonymousClient.GetAsync(
                new Uri($"/overlay/{overlayId:D}/media/{assetId:D}", UriKind.Relative), ct);
            _ = unauthMediaResp.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

            HttpResponseMessage wrongOverlayMediaResp = await cookieClient.GetAsync(
                new Uri($"/overlay/{otherOverlayId:D}/media/{assetId:D}", UriKind.Relative), ct);
            _ = wrongOverlayMediaResp.StatusCode.Should().Be(HttpStatusCode.Forbidden);

            HttpResponseMessage mediaResp = await cookieClient.GetAsync(
                new Uri($"/overlay/{overlayId:D}/media/{assetId:D}", UriKind.Relative), ct);
            _ = mediaResp.StatusCode.Should().Be(HttpStatusCode.OK);
            _ = mediaResp.Content.Headers.ContentType!.MediaType.Should().Be("image/png");
            _ = mediaResp.Headers.TryGetValues("X-Content-Type-Options", out IEnumerable<string>? mediaNosniff).Should().BeTrue();
            _ = mediaNosniff!.Should().Contain("nosniff");
            _ = mediaResp.Headers.ETag!.Tag.Should().Be($"\"{upload.Asset.Sha256}\"");
            _ = (await mediaResp.Content.ReadAsByteArrayAsync(ct)).Should().Equal(pngBytes);

            // Advance past 20-minute cookie lifetime -> cookie expires -> 401 Unauthorized.
            fakeTime.Advance(TimeSpan.FromMinutes(21));
            HttpResponseMessage expiredCookieMediaResp = await cookieClient.GetAsync(
                new Uri($"/overlay/{overlayId:D}/media/{assetId:D}", UriKind.Relative), ct);
            _ = expiredCookieMediaResp.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

            // 6. /hubs/overlay/negotiate allows anonymous negotiation without panel cookie.
            HttpResponseMessage negotiateResp = await rig.AnonymousClient.PostAsync(
                new Uri("/hubs/overlay/negotiate?negotiateVersion=1", UriKind.Relative),
                content: null,
                ct);
            _ = negotiateResp.StatusCode.Should().Be(HttpStatusCode.OK);
        }
        finally
        {
            if (Directory.Exists(tempRoot))
            {
                Directory.Delete(tempRoot, recursive: true);
            }
        }
    }

    #endregion

    #region OverlayHub

    /// <summary>
    /// Verifies <see cref="OverlayHub.JoinOverlayAsync"/>, <see cref="OverlayHub.GetOverlaySnapshotAsync"/>
    /// (propagating workspace <c>BotCulture</c>, <c>Direction</c>, <c>TimeZoneId</c>, sanitized CSS, polls, timers,
    /// counters, queues, raffles, metadata-only now playing), editor preview exclusion, and playback completion ACK.
    /// </summary>
    [Fact]
    [Trait("Member", "OverlayHub")]
    public async Task OverlayHub_JoinSnapshotLocalizationEditorPreviewExclusionAndAcknowledgeCompletedWorkEndToEnd()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        string tempRoot = Path.Combine(Path.GetTempPath(), $"sa-overlay-hub-{Guid.NewGuid():N}");
        try
        {
            FakeTimeProvider fakeTime = new(new DateTimeOffset(2026, 12, 20, 14, 0, 0, TimeSpan.Zero));
            using OverlayTestRig rig = await OverlayTestRig.CreateAsync(tempRoot, fakeTime, "ar-SA", "Asia/Riyadh", ct);

            Guid componentId = Guid.CreateVersion7();
            OverlaySaveResult created = await rig.OverlayService.CreateAsync(
                new OverlayCreateRequest(
                    rig.Workspace.Id,
                    "Arabic Live Overlay",
                    Slug: "arabic-live",
                    Definition: new OverlayDefinitionDocument
                    {
                        Components =
                        [
                            new OverlayComponentDefinition
                            {
                                Id = componentId,
                                ComponentType = "poll_prediction",
                                CustomCss = ".sa-poll-chart-title { color: #ffffff; }",
                            },
                        ],
                    },
                    CustomCss: ".sa-overlay-canvas { font-size: 18px; }"),
                ct);
            Guid overlayId = created.Overlay!.Id;

            VerifierTokenCreationResult tokenResult = await rig.TokenService.CreateTokenAsync(
                new CreateVerifierTokenRequest(rig.Workspace.Id, "Hub Token", [VerifierTokenScopes.OverlayView], overlayId),
                ct);

            // Seed live data doubles.
            Guid pollId = Guid.CreateVersion7();
            rig.Polls.Add(new WorkspacePoll
            {
                Id = pollId,
                WorkspaceId = rig.Workspace.Id,
                Title = "Next Game?",
                Slug = "next-game",
                IsPrimary = true,
                Status = EngagementInstanceStatus.Open,
                DisplayType = PollDisplayType.DonutChart,
                ResultsVisibility = PollResultsVisibility.Live,
                ShowVoteCount = true,
                ShowVotePercent = false,
            });
            rig.Counters.Add(new WorkspaceCounterInfo(
                Guid.CreateVersion7(),
                rig.Workspace.Id,
                "deaths",
                CounterScopeMode.Global,
                string.Empty,
                7,
                fakeTime.GetUtcNow()));
            rig.Timers.Add(new CountdownTimerSnapshot(
                new WorkspaceCountdownTimer
                {
                    Id = Guid.CreateVersion7(),
                    WorkspaceId = rig.Workspace.Id,
                    Name = "Subathon",
                    TimerSlug = "subathon",
                    RunStatus = CountdownTimerRunStatus.Running,
                },
                RemainingSeconds: 3600,
                FormattedRemaining: "01:00:00",
                FormattedDisplayText: "01:00:00",
                CumulativeTotalDurationSeconds: 3600,
                RemainingCapHeadroomSeconds: null,
                BufferedTriggerCount: 0));
            rig.SongQueue = new SongQueueSnapshot(
                new WorkspaceSongQueueItem
                {
                    Id = Guid.CreateVersion7(),
                    WorkspaceId = rig.Workspace.Id,
                    VideoId = "dQw4w9WgXcQ",
                    Title = "Synthwave Horizon",
                    ChannelTitle = "RetroFM",
                    RequesterDisplayName = "MusicFan",
                    DurationSeconds = 210,
                    Status = SongQueueItemStatus.Playing,
                },
                QueuedSongs: []);

            // Enqueue an active playing announcement item to test AcknowledgeAlertCompletedAsync.
            AnnouncementEnqueueResult enqueued = await rig.QueueService.EnqueueAsync(
                new AnnouncementEnqueueRequest(
                    rig.Workspace.Id,
                    "twitch",
                    "channel-1",
                    "cheer",
                    ActorDisplayName: "CheerLeader",
                    OverlayMessage: "500 bits!"),
                ct);
            _ = enqueued.ItemId.Should().NotBeEmpty();

            TrackingGroupManager groups = new();
            using OverlayHub previewHub = rig.CreateHub("conn-preview", groups, ct);
            OverlaySnapshotDto previewSnapshot = await previewHub.JoinOverlayAsync(overlayId, tokenResult.RawToken, isEditorPreview: true);

            // Editor preview MUST be excluded from live visible renderer counts.
            _ = rig.PresenceTracker.GetVisibleRendererCount(rig.Workspace.Id, overlayId).Should().Be(0);
            _ = previewSnapshot.BotCulture.Should().Be("ar-SA");
            _ = previewSnapshot.Direction.Should().Be("rtl");
            _ = previewSnapshot.TimeZoneId.Should().Be("Asia/Riyadh");
            _ = previewSnapshot.ScopedComponentCss.Should().ContainKey(componentId);
            _ = previewSnapshot.Polls.Should().ContainSingle(p => p.PollId == pollId && p.DisplayType == PollDisplayType.DonutChart && p.ShowVoteCount && !p.ShowVotePercent);
            _ = previewSnapshot.Counters.Should().ContainSingle(c => c.CounterName == "deaths" && c.CurrentValue == 7);
            _ = previewSnapshot.CountdownTimers.Should().ContainSingle(t => t.Slug == "subathon" && t.RemainingSeconds == 3600);
            _ = previewSnapshot.NowPlaying.Should().NotBeNull();
            _ = previewSnapshot.NowPlaying!.Title.Should().Be("Synthwave Horizon");

            // Join a live renderer connection -> count becomes 1 and groups are joined.
            using OverlayHub liveHub = rig.CreateHub("conn-live", groups, ct);
            OverlaySnapshotDto liveSnapshot = await liveHub.JoinOverlayAsync(overlayId, tokenResult.RawToken, isEditorPreview: false);
            _ = liveSnapshot.Revision.Should().Be(1);
            _ = rig.PresenceTracker.GetVisibleRendererCount(rig.Workspace.Id, overlayId).Should().Be(1);
            _ = groups.AddedConnections.Should().Contain(x => x.ConnectionId == "conn-live" && x.GroupName == OverlayHub.OverlayGroupName(overlayId));
            _ = groups.AddedConnections.Should().Contain(x => x.ConnectionId == "conn-live" && x.GroupName == OverlayHub.WorkspaceGroupName(rig.Workspace.Id));

            // Acknowledge playback completion forwards to IAnnouncementQueueService.
            bool acked = await liveHub.AcknowledgeAlertCompletedAsync(overlayId, enqueued.ItemId);
            _ = acked.Should().BeTrue();
            IReadOnlyList<AnnouncementQueueItem> completed = await rig.QueueService.GetItemsAsync(rig.Workspace.Id, AnnouncementItemStatus.Completed, ct);
            _ = completed.Should().Contain(i => i.ItemId == enqueued.ItemId);
        }
        finally
        {
            if (Directory.Exists(tempRoot))
            {
                Directory.Delete(tempRoot, recursive: true);
            }
        }
    }

    #endregion

    #region OverlayPresenceTracker

    /// <summary>
    /// Verifies <see cref="OverlayPresenceTracker"/> with <see cref="FakeTimeProvider"/>:
    /// <c>1.5s</c> transition debounce before asserting <see cref="QueuePauseReason.NoVisibleRenderer"/>,
    /// immediate clear on reconnect, strict exclusion of <c>isEditorPreview: true</c>,
    /// and <see cref="IAnnouncementQueueService.HandleMidPlaybackHiddenAsync"/> invocation on hide/disconnect.
    /// </summary>
    [Fact]
    [Trait("Member", "OverlayPresenceTracker")]
    public async Task OverlayPresenceTracker_EnforcesDebounceMidPlaybackHidePolicyAndEditorPreviewExclusion()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        FakeTimeProvider fakeTime = new(new DateTimeOffset(2026, 12, 20, 16, 0, 0, TimeSpan.Zero));
        Guid workspaceId = Guid.CreateVersion7();
        Guid overlayId = Guid.CreateVersion7();

        RecordingAnnouncementQueueService queueService = new();
        using InMemoryEventBus eventBus = new(NullLogger<InMemoryEventBus>.Instance);
        using OverlayPresenceTracker tracker = new(fakeTime, queueService, eventBus);

        // Pre-set NoVisibleRenderer hold before any renderer connects.
        await queueService.SetHoldReasonAsync(workspaceId, QueuePauseReason.NoVisibleRenderer, cancellationToken: ct);

        // 1. Editor preview connection does NOT count and does NOT clear NoVisibleRenderer.
        await tracker.RegisterConnectionAsync("preview-1", workspaceId, overlayId, isVisible: true, isProgramActive: true, isEditorPreview: true, ct);
        _ = tracker.GetVisibleRendererCount(workspaceId).Should().Be(0);
        _ = (await queueService.GetActiveHoldReasonsAsync(workspaceId, cancellationToken: ct))
            .Should().HaveFlag(QueuePauseReason.NoVisibleRenderer);

        // 2. Live renderer connects (0 -> 1) -> immediately clears NoVisibleRenderer.
        await tracker.RegisterConnectionAsync("live-1", workspaceId, overlayId, isVisible: true, isProgramActive: true, isEditorPreview: false, ct);
        _ = tracker.GetVisibleRendererCount(workspaceId, overlayId).Should().Be(1);
        _ = tracker.GetWorkspaceRendererStatus(workspaceId).Should().ContainKey(overlayId).WhoseValue.Should().Be(1);
        _ = (await queueService.GetActiveHoldReasonsAsync(workspaceId, cancellationToken: ct))
            .Should().Be(QueuePauseReason.None);

        // 3. Hide renderer -> starts 1.5s debounce. Re-show before 1.5s -> cancels debounce without setting hold.
        await tracker.UpdateVisibilityAsync("live-1", overlayId, isVisible: false, isProgramActive: true, ct);
        fakeTime.Advance(TimeSpan.FromMilliseconds(1400));
        await tracker.WaitForPendingTransitionsAsync(ct);
        _ = (await queueService.GetActiveHoldReasonsAsync(workspaceId, cancellationToken: ct))
            .Should().Be(QueuePauseReason.None);
        _ = queueService.MidPlaybackHiddenCalls.Should().BeEmpty();

        await tracker.UpdateVisibilityAsync("live-1", overlayId, isVisible: true, isProgramActive: true, ct);
        fakeTime.Advance(TimeSpan.FromMilliseconds(500));
        await tracker.WaitForPendingTransitionsAsync(ct);
        _ = (await queueService.GetActiveHoldReasonsAsync(workspaceId, cancellationToken: ct))
            .Should().Be(QueuePauseReason.None);

        // 4. Disconnect live renderer -> at 1499ms still clear; at 1500ms sets NoVisibleRenderer and calls HandleMidPlaybackHiddenAsync.
        await tracker.UnregisterConnectionAsync("live-1", ct);
        fakeTime.Advance(TimeSpan.FromMilliseconds(1499));
        await tracker.WaitForPendingTransitionsAsync(ct);
        _ = (await queueService.GetActiveHoldReasonsAsync(workspaceId, cancellationToken: ct))
            .Should().Be(QueuePauseReason.None);

        fakeTime.Advance(TimeSpan.FromMilliseconds(1));
        await tracker.WaitForPendingTransitionsAsync(ct);
        _ = (await queueService.GetActiveHoldReasonsAsync(workspaceId, cancellationToken: ct))
            .Should().HaveFlag(QueuePauseReason.NoVisibleRenderer);
        _ = queueService.MidPlaybackHiddenCalls.Should().ContainSingle(c => c.WorkspaceId == workspaceId && c.OverlayId == overlayId);
    }

    #endregion

    #region OverlayRestApi

    /// <summary>
    /// Verifies Overlay REST API endpoints: CRUD, <c>PUT</c> optimistic <c>Revision</c> conflict (409) and
    /// <c>OverlayUpdated</c> SignalR broadcast, Duplicate, Export/Import, and <c>POST .../test</c>
    /// (<c>IsTest = true</c>, zero real DB counter/timer/queue mutation, zero visible renderer warning).
    /// </summary>
    [Fact]
    [Trait("Member", "OverlayRestApi")]
    public async Task OverlayRestApi_EnforcesRevisionOptimismBroadcastsUpdatesDuplicatesExportsImportsAndDispatchesIsolatedTests()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        string tempRoot = Path.Combine(Path.GetTempPath(), $"sa-overlay-rest-{Guid.NewGuid():N}");
        try
        {
            FakeTimeProvider fakeTime = new(new DateTimeOffset(2026, 12, 20, 18, 0, 0, TimeSpan.Zero));
            using OverlayTestRig rig = await OverlayTestRig.CreateAsync(tempRoot, fakeTime, "en-US", "UTC", ct);

            // Seed real DB counter & queue item to verify POST .../test never mutates DB state.
            await rig.DbContextFactory.SeedCounterAndQueueItemAsync(rig.Workspace.Id, ct);

            // 1. POST create -> 201 Created.
            HttpResponseMessage createResp = await rig.PanelClient.PostAsJsonAsync(
                new Uri($"/api/workspaces/{rig.Workspace.Id:D}/overlays", UriKind.Relative),
                new
                {
                    name = "Main Overlay",
                    width = 1920,
                    height = 1080,
                    scalingMode = "ProportionalFit",
                    definition = new OverlayDefinitionDocument
                    {
                        Components =
                        [
                            new OverlayComponentDefinition
                            {
                                Id = Guid.CreateVersion7(),
                                ComponentType = "alert_box",
                                Name = "Alerts",
                            },
                        ],
                    },
                },
                ct);
            _ = createResp.StatusCode.Should().Be(HttpStatusCode.Created);
            using JsonDocument createdDoc = JsonDocument.Parse(await createResp.Content.ReadAsStringAsync(ct));
            Guid overlayId = createdDoc.RootElement.GetProperty("id").GetGuid();
            _ = createdDoc.RootElement.GetProperty("revision").GetInt32().Should().Be(1);

            // 2. PUT with stale revision -> 409 Conflict with { currentRevision: 1 }.
            HttpResponseMessage conflictResp = await rig.PanelClient.PutAsJsonAsync(
                new Uri($"/api/workspaces/{rig.Workspace.Id:D}/overlays/{overlayId:D}", UriKind.Relative),
                new
                {
                    expectedRevision = 99,
                    name = "Main Overlay Stale",
                    width = 1920,
                    height = 1080,
                },
                ct);
            _ = conflictResp.StatusCode.Should().Be(HttpStatusCode.Conflict);
            using JsonDocument conflictDoc = JsonDocument.Parse(await conflictResp.Content.ReadAsStringAsync(ct));
            _ = conflictDoc.RootElement.GetProperty("currentRevision").GetInt32().Should().Be(1);

            // 3. PUT with expectedRevision=1 -> 200 OK, revision increments to 2, broadcasts OverlayUpdated(overlayId, 2).
            HttpResponseMessage updateResp = await rig.PanelClient.PutAsJsonAsync(
                new Uri($"/api/workspaces/{rig.Workspace.Id:D}/overlays/{overlayId:D}", UriKind.Relative),
                new
                {
                    expectedRevision = 1,
                    name = "Main Overlay v2",
                    width = 1920,
                    height = 1080,
                },
                ct);
            _ = updateResp.StatusCode.Should().Be(HttpStatusCode.OK);
            using JsonDocument updateDoc = JsonDocument.Parse(await updateResp.Content.ReadAsStringAsync(ct));
            _ = updateDoc.RootElement.GetProperty("revision").GetInt32().Should().Be(2);
            _ = rig.SpyHubClient.OverlayUpdates.Should().ContainSingle(u =>
                u.GroupName == OverlayHub.OverlayGroupName(overlayId)
                && u.OverlayId == overlayId
                && u.NewRevision == 2);

            // 4. Duplicate -> 201 Created with fresh revision 1.
            HttpResponseMessage dupResp = await rig.PanelClient.PostAsJsonAsync(
                new Uri($"/api/workspaces/{rig.Workspace.Id:D}/overlays/{overlayId:D}/duplicate", UriKind.Relative),
                new { name = "Main Overlay Copy" },
                ct);
            _ = dupResp.StatusCode.Should().Be(HttpStatusCode.Created);
            using JsonDocument dupDoc = JsonDocument.Parse(await dupResp.Content.ReadAsStringAsync(ct));
            Guid dupId = dupDoc.RootElement.GetProperty("id").GetGuid();
            _ = dupId.Should().NotBe(overlayId);
            _ = dupDoc.RootElement.GetProperty("revision").GetInt32().Should().Be(1);

            // 5. Export -> Import round-trip.
            HttpResponseMessage exportResp = await rig.PanelClient.GetAsync(
                new Uri($"/api/workspaces/{rig.Workspace.Id:D}/overlays/{overlayId:D}/export", UriKind.Relative), ct);
            _ = exportResp.StatusCode.Should().Be(HttpStatusCode.OK);
            string exportJson = await exportResp.Content.ReadAsStringAsync(ct);
            _ = exportJson.Should().Contain("Main Overlay v2");

            HttpResponseMessage importResp = await rig.PanelClient.PostAsJsonAsync(
                new Uri($"/api/workspaces/{rig.Workspace.Id:D}/overlays/import", UriKind.Relative),
                new { json = exportJson, slugOverride = "imported-main-overlay" },
                ct);
            _ = importResp.StatusCode.Should().Be(HttpStatusCode.Created);
            using JsonDocument importDoc = JsonDocument.Parse(await importResp.Content.ReadAsStringAsync(ct));
            _ = importDoc.RootElement.GetProperty("slug").GetString().Should().Be("imported-main-overlay");

            // 6. POST .../test with 0 visible renderers -> returns warning + dispatches IsTest=true + zero DB mutation.
            HttpResponseMessage testNoRendererResp = await rig.PanelClient.PostAsJsonAsync(
                new Uri($"/api/workspaces/{rig.Workspace.Id:D}/overlays/{overlayId:D}/test", UriKind.Relative),
                new { eventCategory = "cheer" },
                ct);
            _ = testNoRendererResp.StatusCode.Should().Be(HttpStatusCode.OK);
            using JsonDocument testNoRendererDoc = JsonDocument.Parse(await testNoRendererResp.Content.ReadAsStringAsync(ct));
            _ = testNoRendererDoc.RootElement.GetProperty("dispatched").GetBoolean().Should().BeTrue();
            _ = testNoRendererDoc.RootElement.GetProperty("visibleRenderers").GetInt32().Should().Be(0);
            _ = testNoRendererDoc.RootElement.GetProperty("isTest").GetBoolean().Should().BeTrue();
            _ = testNoRendererDoc.RootElement.GetProperty("warning").GetString().Should().NotBeNullOrWhiteSpace();
            _ = rig.SpyHubClient.Alerts.Should().ContainSingle(a => a.Alert.IsTest && a.GroupName == OverlayHub.OverlayGroupName(overlayId));

            // Register a live renderer -> GET list reports visibleRendererCount=1, POST .../test reports visibleRenderers=1 & null warning.
            await rig.PresenceTracker.RegisterConnectionAsync("live-rest-1", rig.Workspace.Id, overlayId, isVisible: true, isProgramActive: true, isEditorPreview: false, ct);
            HttpResponseMessage listResp = await rig.PanelClient.GetAsync(
                new Uri($"/api/workspaces/{rig.Workspace.Id:D}/overlays", UriKind.Relative), ct);
            _ = listResp.StatusCode.Should().Be(HttpStatusCode.OK);
            using JsonDocument listDoc = JsonDocument.Parse(await listResp.Content.ReadAsStringAsync(ct));
            JsonElement mainEntry = listDoc.RootElement.GetProperty("overlays").EnumerateArray()
                .First(e => e.GetProperty("id").GetGuid() == overlayId);
            _ = mainEntry.GetProperty("visibleRendererCount").GetInt32().Should().Be(1);

            HttpResponseMessage testWithRendererResp = await rig.PanelClient.PostAsJsonAsync(
                new Uri($"/api/workspaces/{rig.Workspace.Id:D}/overlays/{overlayId:D}/test", UriKind.Relative),
                new { },
                ct);
            _ = testWithRendererResp.StatusCode.Should().Be(HttpStatusCode.OK);
            using JsonDocument testWithRendererDoc = JsonDocument.Parse(await testWithRendererResp.Content.ReadAsStringAsync(ct));
            _ = testWithRendererDoc.RootElement.GetProperty("visibleRenderers").GetInt32().Should().Be(1);
            _ = testWithRendererDoc.RootElement.GetProperty("warning").ValueKind.Should().Be(JsonValueKind.Null);

            // Confirm real DB counter and queue counts were untouched by test alerts.
            StreamActionsDbContext verifyDb = rig.DbContextFactory.CreateDbContext();
            await using (verifyDb.ConfigureAwait(false))
            {
                WorkspaceCounter counter = await verifyDb.WorkspaceCounters.SingleAsync(x => x.WorkspaceId == rig.Workspace.Id, ct);
                _ = counter.CurrentValue.Should().Be(42);
                int queueCount = await verifyDb.WorkspaceAnnouncementQueueItems.CountAsync(x => x.WorkspaceId == rig.Workspace.Id, ct);
                _ = queueCount.Should().Be(1);
            }

            // 7. DELETE duplicated overlay -> 200 OK.
            HttpResponseMessage delResp = await rig.PanelClient.DeleteAsync(
                new Uri($"/api/workspaces/{rig.Workspace.Id:D}/overlays/{dupId:D}", UriKind.Relative), ct);
            _ = delResp.StatusCode.Should().Be(HttpStatusCode.OK);
        }
        finally
        {
            if (Directory.Exists(tempRoot))
            {
                Directory.Delete(tempRoot, recursive: true);
            }
        }
    }

    #endregion

    #region OverlayHubEventBridge

    [Fact]
    [Trait("Member", "HandleGoalBarUpdatedAsync")]
    public async Task OverlayHubEventBridgeForwardsOverlayGoalBarUpdatedEventToWorkspaceGroup()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using InMemoryEventBus eventBus = new(NullLogger<InMemoryEventBus>.Instance);
        SpyOverlayHubContext hubContext = new();
        TaskCompletionSource<(string GroupName, OverlayGoalBarUpdatedEvent Event)> receivedTcs =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        hubContext.GoalBarUpdatedTcs = receivedTcs;

        using OverlayHubEventBridge bridge = new(eventBus, hubContext);
        await bridge.StartAsync(ct);

        Guid workspaceId = Guid.NewGuid();
        OverlayGoalBarUpdatedEvent expected = new(
            workspaceId,
            "charity",
            250.50m,
            1000.00m,
            "USD",
            "twitch",
            IsTest: false,
            UpdatedAtUtc: new DateTimeOffset(2026, 6, 1, 12, 0, 0, TimeSpan.Zero));

        try
        {
            await eventBus.PublishAsync(expected, ct);
            (string groupName, OverlayGoalBarUpdatedEvent actual) = await receivedTcs.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);

            _ = groupName.Should().Be(OverlayHub.WorkspaceGroupName(workspaceId));
            _ = actual.Should().Be(expected);
        }
        finally
        {
            await bridge.StopAsync(ct);
        }
    }

    #endregion

    #region Test Infrastructure

    /// <summary>
    /// Creates a minimal valid PNG payload matching <see cref="MediaFormatSniffer"/> signature and dimension checks.
    /// </summary>
    private static byte[] CreatePngPayload(int totalBytes, uint width, uint height)
    {
        byte[] bytes = new byte[Math.Max(32, totalBytes)];
        byte[] sig = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];
        sig.CopyTo(bytes, 0);
        BinaryPrimitives.WriteUInt32BigEndian(bytes.AsSpan(8, 4), 13);
        "IHDR"u8.CopyTo(bytes.AsSpan(12, 4));
        BinaryPrimitives.WriteUInt32BigEndian(bytes.AsSpan(16, 4), width);
        BinaryPrimitives.WriteUInt32BigEndian(bytes.AsSpan(20, 4), height);
        return bytes;
    }

    /// <summary>
    /// Self-contained Kestrel + SQLite in-memory test harness for overlay endpoint, SignalR hub, and presence tests.
    /// </summary>
    private sealed class OverlayTestRig : IDisposable
    {
        private readonly WebApplication _app;
        private readonly HttpClientHandler _anonymousHandler;

        private OverlayTestRig(
            WebApplication app,
            Uri baseUri,
            TestSqliteContextFactory dbContextFactory,
            Workspace workspace,
            PanelUser user,
            WorkspaceOverlayService overlayService,
            VerifierTokenService tokenService,
            InMemoryMediaAssetService mediaService,
            OverlayPresenceTracker presenceTracker,
            DatabaseAnnouncementQueueService queueService,
            SpyOverlayHubContext spyHubContext,
            OverlaySessionCookieService cookieService)
        {
            this._app = app;
            this.BaseUri = baseUri;
            this.DbContextFactory = dbContextFactory;
            this.Workspace = workspace;
            this.User = user;
            this.OverlayService = overlayService;
            this.TokenService = tokenService;
            this.MediaService = mediaService;
            this.PresenceTracker = presenceTracker;
            this.QueueService = queueService;
            this.SpyHubClient = spyHubContext;
            this.CookieService = cookieService;
            this._anonymousHandler = new HttpClientHandler { UseCookies = false, CheckCertificateRevocationList = true };
            this.AnonymousClient = new HttpClient(this._anonymousHandler, disposeHandler: false)
            {
                BaseAddress = baseUri,
            };
            this.PanelClient = new HttpClient { BaseAddress = baseUri };
            this.PanelClient.DefaultRequestHeaders.Add("X-Test-UserId", user.Id.ToString("D"));
        }

        public Uri BaseUri { get; }

        public TestSqliteContextFactory DbContextFactory { get; }

        public Workspace Workspace { get; }

        public PanelUser User { get; }

        public WorkspaceOverlayService OverlayService { get; }

        public VerifierTokenService TokenService { get; }

        public InMemoryMediaAssetService MediaService { get; }

        public OverlayPresenceTracker PresenceTracker { get; }

        public DatabaseAnnouncementQueueService QueueService { get; }

        public SpyOverlayHubContext SpyHubClient { get; }

        public OverlaySessionCookieService CookieService { get; }

        public HttpClient AnonymousClient { get; }

        public HttpClient PanelClient { get; }

        public List<WorkspacePoll> Polls { get; } = [];

        public List<WorkspaceCounterInfo> Counters { get; } = [];

        public List<CountdownTimerSnapshot> Timers { get; } = [];

        public SongQueueSnapshot SongQueue { get; set; } = new(null, []);

        public static async Task<OverlayTestRig> CreateAsync(
            string tempRoot,
            FakeTimeProvider fakeTime,
            string botCulture,
            string timeZoneId,
            CancellationToken ct)
        {
            TestSqliteContextFactory dbFactory = new();
            (PanelUser user, Workspace workspace) = await dbFactory.SeedWorkspaceAsync(botCulture, timeZoneId, ct).ConfigureAwait(false);
            AccessibleWorkspace accessible = new(workspace, IsOwner: true, Platforms: [], WorkspaceSessionAuthStatus.Ready);

            MutablePermissionService permissions = new();
            permissions.Allow(BuiltInPermissionKeys.FeatureOverlays);
            permissions.Allow(BuiltInPermissionKeys.FeatureOverlaysCustomCss);
            permissions.Allow(BuiltInPermissionKeys.UiOverlaysView);
            permissions.Allow(BuiltInPermissionKeys.UiOverlaysEdit);
            permissions.Allow(BuiltInPermissionKeys.UiOverlaysCss);
            permissions.Allow(BuiltInPermissionKeys.UiOverlaysPanic);

            OverlayCssSanitizer cssSanitizer = new();
            OverlayComponentCatalog catalog = new([new BuiltInOverlayComponentProvider()]);
            WorkspaceOverlayService overlayService = new(dbFactory, cssSanitizer, catalog, fakeTime, scopeFactory: null);

            InMemoryTokenStore tokenStore = new();
            VerifierTokenService tokenService = new(
                tokenStore,
                new FixedWorkspaceStore(workspace),
                new FixedInstanceSettingsService(new InstanceSettings()),
                fakeTime);

            LocalFileSystemMediaBlobStore blobStore = new(Options.Create(new BootstrapOptions
            {
                Paths = new PathBootstrapOptions { DataDir = tempRoot },
            }));
            InMemoryMediaAssetService mediaService = new(blobStore);

            SpyOverlayHubContext spyHubContext = new();
            DatabaseAnnouncementQueueService queueService = new(dbFactory, timeProvider: fakeTime);
            OverlayPresenceTracker presenceTracker = new(fakeTime, queueService);
            OverlaySessionCookieService cookieService = new(DataProtectionProvider.Create("OverlayTests"), fakeTime);

            List<WorkspacePoll> polls = [];
            List<WorkspaceCounterInfo> counters = [];
            List<CountdownTimerSnapshot> timers = [];
            StubPollService pollService = new(polls);
            StubCounterService counterService = new(counters);
            StubCountdownTimerService timerService = new(timers);
            StubSongRequestService songService = new();

            WebApplicationBuilder builder = WebApplication.CreateBuilder();
            _ = builder.WebHost.UseUrls("http://127.0.0.1:0");
            _ = builder.Services.AddSingleton<TimeProvider>(fakeTime);
            _ = builder.Services.AddDataProtection();
            _ = builder.Services.AddAuthentication("TestScheme")
                .AddScheme<AuthenticationSchemeOptions, TestHeaderAuthHandler>("TestScheme", null);
            _ = builder.Services.AddAuthorization(static options =>
                options.AddPolicy(AuthClaims.PanelAuthenticatedPolicy, static policy =>
                    _ = policy.RequireAuthenticatedUser()));
            _ = builder.Services.AddSignalR();
            _ = builder.Services.AddSingleton<IWorkspaceStore>(new FixedWorkspaceStore(workspace));
            _ = builder.Services.AddSingleton<IWorkspaceSessionContext>(new FixedWorkspaceSessionContext(accessible));
            _ = builder.Services.AddSingleton<IPanelUserStore>(new FixedPanelUserStore(user));
            _ = builder.Services.AddSingleton<IWorkspaceAccessService>(new FixedWorkspaceAccessService(accessible));
            _ = builder.Services.AddSingleton<IPermissionService>(permissions);
            _ = builder.Services.AddSingleton<IWorkspaceOverlayService>(overlayService);
            _ = builder.Services.AddSingleton<IVerifierTokenService>(tokenService);
            _ = builder.Services.AddSingleton<IMediaBlobStore>(blobStore);
            _ = builder.Services.AddSingleton<IWorkspaceMediaAssetService>(mediaService);
            _ = builder.Services.AddSingleton<IAnnouncementQueueService>(queueService);
            _ = builder.Services.AddSingleton<IOverlayPresenceTracker>(presenceTracker);
            _ = builder.Services.AddSingleton(cookieService);
            _ = builder.Services.AddSingleton<OverlayCspBuilder>();
            _ = builder.Services.AddSingleton(cssSanitizer);
            _ = builder.Services.AddSingleton<IHubContext<OverlayHub, IOverlayClient>>(spyHubContext);
            _ = builder.Services.AddSingleton<IPollService>(pollService);
            _ = builder.Services.AddSingleton<ICounterService>(counterService);
            _ = builder.Services.AddSingleton<ICountdownTimerService>(timerService);
            _ = builder.Services.AddSingleton<ISongRequestService>(songService);
            _ = builder.Services.AddRateLimiter(static options =>
                _ = options.AddPolicy(RateLimitPolicyNames.PublicOverlay, static _ => RateLimitPartition.GetNoLimiter("test")));

            WebApplication app = builder.Build();
            _ = app.UseMiddleware<SecurityHeadersMiddleware>();
            _ = app.UseAuthentication();
            _ = app.UseRateLimiter();
            _ = app.UseAuthorization();
            _ = app.MapGet("/healthz-panel-probe", static () => Results.Ok(new { ok = true })).AllowAnonymous();
            _ = app.MapOverlayEndpoints();
            _ = app.MapHub<OverlayHub>("/hubs/overlay");

            await app.StartAsync(ct).ConfigureAwait(false);

            Uri baseUri = new(app.Services.GetRequiredService<IServer>().Features
                .Get<IServerAddressesFeature>()!
                .Addresses
                .First());

            OverlayTestRig rig = new(
                app,
                baseUri,
                dbFactory,
                workspace,
                user,
                overlayService,
                tokenService,
                mediaService,
                presenceTracker,
                queueService,
                spyHubContext,
                cookieService);

            // Share mutable collections with stubs.
            pollService.Polls = rig.Polls;
            counterService.Counters = rig.Counters;
            timerService.Timers = rig.Timers;
            songService.Rig = rig;
            return rig;
        }

        public OverlayHub CreateHub(string connectionId, TrackingGroupManager groups, CancellationToken ct) =>
            new(this._app.Services, this.PresenceTracker, this.CookieService)
            {
                Context = new StubHubCallerContext(connectionId, ct),
                Groups = groups,
            };

        public void Dispose()
        {
            this.AnonymousClient.Dispose();
            this._anonymousHandler.Dispose();
            this.PanelClient.Dispose();
            this.PresenceTracker.Dispose();
            this.QueueService.Dispose();
            this.OverlayService.Dispose();
            this._app.StopAsync().GetAwaiter().GetResult();
            this._app.DisposeAsync().AsTask().GetAwaiter().GetResult();
            this.DbContextFactory.Dispose();
        }
    }

    /// <summary>
    /// SQLite in-memory <see cref="IDbContextFactory{TContext}"/> for overlay and queue tests.
    /// </summary>
    private sealed class TestSqliteContextFactory : IDbContextFactory<StreamActionsDbContext>, IDisposable
    {
        private readonly SqliteConnection _connection;
        private readonly DbContextOptions<StreamActionsDbContext> _options;

        public TestSqliteContextFactory()
        {
            this._connection = new SqliteConnection("Data Source=:memory:");
            this._connection.Open();
            this._options = new DbContextOptionsBuilder<StreamActionsDbContext>()
                .UseSqlite(this._connection)
                .Options;

            using StreamActionsDbContext db = new(this._options);
            _ = db.Database.EnsureCreated();
        }

        public StreamActionsDbContext CreateDbContext() => new(this._options);

        public async ValueTask<(PanelUser User, Workspace Workspace)> SeedWorkspaceAsync(
            string botCulture,
            string timeZoneId,
            CancellationToken ct)
        {
            PanelUser user = new()
            {
                Id = Guid.CreateVersion7(),
                DisplayName = "OverlayOwner",
                CreatedAtUtc = DateTimeOffset.UtcNow,
            };
            Workspace workspace = new()
            {
                Id = Guid.CreateVersion7(),
                OwnerUserId = user.Id,
                Name = "Overlay Studio",
                Slug = "overlay-studio",
                PrimaryPlatformId = "twitch",
                BotCulture = botCulture,
                TimeZoneId = timeZoneId,
                CreatedAtUtc = DateTimeOffset.UtcNow,
            };

            StreamActionsDbContext db = new(this._options);
            await using (db.ConfigureAwait(false))
            {
                _ = db.PanelUsers.Add(user);
                _ = db.Workspaces.Add(workspace);
                _ = await db.SaveChangesAsync(ct).ConfigureAwait(false);
            }

            return (user, workspace);
        }

        public async ValueTask SeedCounterAndQueueItemAsync(Guid workspaceId, CancellationToken ct)
        {
            StreamActionsDbContext db = new(this._options);
            await using (db.ConfigureAwait(false))
            {
                _ = db.WorkspaceCounters.Add(new WorkspaceCounter
                {
                    Id = Guid.CreateVersion7(),
                    WorkspaceId = workspaceId,
                    CounterName = "deaths",
                    ScopeMode = CounterScopeMode.Global,
                    GameCategory = string.Empty,
                    CurrentValue = 42,
                    UpdatedAtUtc = DateTimeOffset.UtcNow,
                });
                _ = db.WorkspaceAnnouncementQueueItems.Add(new WorkspaceAnnouncementQueueItem
                {
                    Id = Guid.CreateVersion7(),
                    WorkspaceId = workspaceId,
                    ChannelName = "default",
                    PlatformId = "twitch",
                    PlatformChannelId = "ch-1",
                    EventCategory = "follow",
                    Status = AnnouncementItemStatus.Queued,
                    EnqueuedAtUtc = DateTimeOffset.UtcNow,
                });
                _ = await db.SaveChangesAsync(ct).ConfigureAwait(false);
            }
        }

        public void Dispose() => this._connection.Dispose();
    }

    /// <summary>
    /// Spy <see cref="IHubContext{OverlayHub, IOverlayClient}"/> capturing group broadcasts.
    /// </summary>
    private sealed class SpyOverlayHubContext : IHubContext<OverlayHub, IOverlayClient>
    {
        private readonly SpyHubClients _clients = new();

        public IHubClients<IOverlayClient> Clients => this._clients;

        public IGroupManager Groups { get; } = new TrackingGroupManager();

        public List<(string GroupName, Guid OverlayId, int NewRevision)> OverlayUpdates => this._clients.OverlayUpdates;

        public List<(string GroupName, OverlayAlertDispatchDto Alert)> Alerts => this._clients.Alerts;

        public TaskCompletionSource<(string GroupName, OverlayGoalBarUpdatedEvent Event)>? GoalBarUpdatedTcs
        {
            get => this._clients.GoalBarUpdatedTcs;
            set => this._clients.GoalBarUpdatedTcs = value;
        }
    }

    /// <summary>
    /// Spy <see cref="IHubClients{IOverlayClient}"/> routing group calls into recording client proxies.
    /// </summary>
    private sealed class SpyHubClients : IHubClients<IOverlayClient>
    {
        public List<(string GroupName, Guid OverlayId, int NewRevision)> OverlayUpdates { get; } = [];

        public List<(string GroupName, OverlayAlertDispatchDto Alert)> Alerts { get; } = [];

        public TaskCompletionSource<(string GroupName, OverlayGoalBarUpdatedEvent Event)>? GoalBarUpdatedTcs { get; set; }

        public IOverlayClient All => new SpyOverlayClient(this, "ALL");

        public IOverlayClient AllExcept(IReadOnlyList<string> excludedConnectionIds) => new SpyOverlayClient(this, "ALL_EXCEPT");

        public IOverlayClient Client(string connectionId) => new SpyOverlayClient(this, connectionId);

        public IOverlayClient Clients(IReadOnlyList<string> connectionIds) => new SpyOverlayClient(this, "CLIENTS");

        public IOverlayClient Group(string groupName) => new SpyOverlayClient(this, groupName);

        public IOverlayClient GroupExcept(string groupName, IReadOnlyList<string> excludedConnectionIds) => new SpyOverlayClient(this, groupName);

        public IOverlayClient Groups(IReadOnlyList<string> groupNames) => new SpyOverlayClient(this, string.Join(",", groupNames));

        public IOverlayClient User(string userId) => new SpyOverlayClient(this, userId);

        public IOverlayClient Users(IReadOnlyList<string> userIds) => new SpyOverlayClient(this, "USERS");
    }

    /// <summary>
    /// Recording <see cref="IOverlayClient"/> capturing dispatched hub callbacks.
    /// </summary>
    private sealed class SpyOverlayClient(SpyHubClients owner, string groupName) : IOverlayClient
    {
        public Task OverlayUpdated(Guid overlayId, int newRevision)
        {
            owner.OverlayUpdates.Add((groupName, overlayId, newRevision));
            return Task.CompletedTask;
        }

        public Task OnOverlayAlertAsync(OverlayAlertDispatchDto alert)
        {
            owner.Alerts.Add((groupName, alert));
            return Task.CompletedTask;
        }

        public Task OnOverlayAlertTextAsync(OverlayAlertTextDispatchDto alert) => Task.CompletedTask;

        public Task OnOverlaySoundAsync(OverlaySoundDispatchDto sound) => Task.CompletedTask;

        public Task OnOverlayControlAsync(OverlayControlEvent controlEvent) => Task.CompletedTask;

        public Task OnOverlayClipTriggerAsync(OverlayClipTriggerEvent clipTrigger) => Task.CompletedTask;

        public Task OnWorkspaceLocalizationUpdatedAsync(Guid workspaceId, string botCulture, string direction, string timeZoneId) => Task.CompletedTask;

        public Task OnCountdownTimerChangedAsync(Guid workspaceId, Guid timerId, string changeType, OverlayCountdownTimerDto? snapshot) => Task.CompletedTask;

        public Task OnCounterUpdatedAsync(CounterUpdatedEvent counterEvent) => Task.CompletedTask;

        public Task OnPollUpdatedAsync(PollUpdatedEvent pollEvent) => Task.CompletedTask;

        public Task OnViewerQueueUpdatedAsync(ViewerQueueUpdatedEvent queueEvent) => Task.CompletedTask;

        public Task OnRaffleUpdatedAsync(RaffleUpdatedEvent raffleEvent) => Task.CompletedTask;

        public Task OnSongQueueUpdatedAsync(SongQueueUpdatedEvent songEvent) => Task.CompletedTask;

        public Task OnEmoteBurstAsync(OverlayEmoteBurstEvent emoteBurst) => Task.CompletedTask;

        public Task OnCupUpdatedAsync(OverlayCupUpdatedEvent cupUpdated) => Task.CompletedTask;

        public Task OnGoalBarUpdatedAsync(OverlayGoalBarUpdatedEvent goalEvent)
        {
            _ = owner.GoalBarUpdatedTcs?.TrySetResult((groupName, goalEvent));
            return Task.CompletedTask;
        }
    }

    /// <summary>
    /// Recording <see cref="IAnnouncementQueueService"/> double for presence transition tests.
    /// </summary>
    private sealed class RecordingAnnouncementQueueService : IAnnouncementQueueService
    {
        private QueuePauseReason _activeHolds;

        public List<(Guid WorkspaceId, Guid OverlayId)> MidPlaybackHiddenCalls { get; } = [];

        public ValueTask SetHoldReasonAsync(Guid workspaceId, QueuePauseReason reason, AnnouncementHoldScope scope = AnnouncementHoldScope.All, string? channelName = null, CancellationToken cancellationToken = default)
        {
            this._activeHolds |= reason;
            return ValueTask.CompletedTask;
        }

        public ValueTask ClearHoldReasonAsync(Guid workspaceId, QueuePauseReason reason, AnnouncementHoldScope scope = AnnouncementHoldScope.All, string? channelName = null, CancellationToken cancellationToken = default)
        {
            this._activeHolds &= ~reason;
            return ValueTask.CompletedTask;
        }

        public ValueTask<QueuePauseReason> GetActiveHoldReasonsAsync(Guid workspaceId, AnnouncementHoldScope scope = AnnouncementHoldScope.All, string? channelName = null, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._activeHolds);

        public ValueTask<int> HandleMidPlaybackHiddenAsync(Guid workspaceId, Guid overlayId, CancellationToken cancellationToken = default)
        {
            this.MidPlaybackHiddenCalls.Add((workspaceId, overlayId));
            return ValueTask.FromResult(1);
        }

        public ValueTask<AnnouncementEnqueueResult> EnqueueAsync(AnnouncementEnqueueRequest request, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public ValueTask<IReadOnlyList<AnnouncementQueueItem>> GetItemsAsync(Guid workspaceId, AnnouncementItemStatus? status = null, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<AnnouncementQueueItem>>([]);

        public ValueTask ConfigureWorkspacePolicyAsync(AnnouncementQueuePolicy policy, CancellationToken cancellationToken = default) =>
            ValueTask.CompletedTask;

        public ValueTask<AnnouncementQueuePolicy> GetWorkspacePolicyAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(new AnnouncementQueuePolicy(workspaceId, AutoHoldWhenNoVisibleRenderer: true));

        public ValueTask NotifyStreamOnlineAsync(Guid workspaceId, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        public ValueTask NotifyStreamOfflineAsync(Guid workspaceId, int postStreamGracePeriodMinutes = 30, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        public ValueTask<int> ProcessDueItemsAsync(Guid? workspaceId = null, CancellationToken cancellationToken = default) => ValueTask.FromResult(0);

        public ValueTask<bool> ApproveItemAsync(Guid workspaceId, Guid itemId, bool stripViewerMessage = false, CancellationToken cancellationToken = default) => ValueTask.FromResult(false);

        public ValueTask<bool> RejectItemAsync(Guid workspaceId, Guid itemId, CancellationToken cancellationToken = default) => ValueTask.FromResult(false);

        public ValueTask<bool> IsTtsMutedAsync(Guid workspaceId, CancellationToken cancellationToken = default) => ValueTask.FromResult(false);

        public ValueTask SetTtsMutedAsync(Guid workspaceId, bool isMuted, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        public ValueTask<bool> SkipCurrentAsync(Guid workspaceId, CancellationToken cancellationToken = default) => ValueTask.FromResult(false);

        public ValueTask<int> ClearQueuedAsync(Guid workspaceId, CancellationToken cancellationToken = default) => ValueTask.FromResult(0);

        public ValueTask<bool> ReorderItemAsync(Guid workspaceId, Guid itemId, int newIndex, CancellationToken cancellationToken = default) => ValueTask.FromResult(false);

        public ValueTask<bool> PlayNextNowAsync(Guid workspaceId, Guid itemId, CancellationToken cancellationToken = default) => ValueTask.FromResult(false);

        public ValueTask<bool> ReplayItemAsync(Guid workspaceId, Guid itemId, CancellationToken cancellationToken = default) => ValueTask.FromResult(false);
    }

    private sealed class InMemoryTokenStore : IVerifierTokenStore
    {
        private readonly List<WorkspaceVerifierToken> _tokens = [];

        public ValueTask<WorkspaceVerifierToken> CreateAsync(WorkspaceVerifierToken token, CancellationToken cancellationToken = default)
        {
            this._tokens.Add(token);
            return ValueTask.FromResult(token);
        }

        public ValueTask<IReadOnlyList<WorkspaceVerifierToken>> ListByWorkspaceAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<WorkspaceVerifierToken>>([.. this._tokens.Where(t => t.WorkspaceId == workspaceId)]);

        public ValueTask<WorkspaceVerifierToken?> GetByIdAsync(Guid workspaceId, Guid tokenId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._tokens.FirstOrDefault(t => t.WorkspaceId == workspaceId && t.Id == tokenId));

        public ValueTask<WorkspaceVerifierToken?> GetByHashAsync(string tokenHashSha256, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._tokens.FirstOrDefault(t => string.Equals(t.TokenHashSha256, tokenHashSha256, StringComparison.Ordinal)));

        public ValueTask<bool> RevokeAsync(Guid workspaceId, Guid tokenId, CancellationToken cancellationToken = default)
        {
            int removed = this._tokens.RemoveAll(t => t.WorkspaceId == workspaceId && t.Id == tokenId);
            return ValueTask.FromResult(removed > 0);
        }

        public ValueTask<WorkspaceVerifierToken?> RotateAsync(Guid workspaceId, Guid tokenId, string newHashSha256, DateTimeOffset? newExpiresAtUtc, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<WorkspaceVerifierToken?>(null);

        public ValueTask TouchLastUsedAsync(Guid tokenId, DateTimeOffset usedAtUtc, CancellationToken cancellationToken = default) =>
            ValueTask.CompletedTask;

        public ValueTask<WorkspaceVerifierToken?> GetRootByIdAsync(Guid tokenId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<WorkspaceVerifierToken?>(null);

        public ValueTask<IReadOnlyList<WorkspaceVerifierToken>> ListRootTokensAsync(CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<WorkspaceVerifierToken>>([]);

        public ValueTask<bool> RevokeRootAsync(Guid tokenId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(false);

        public ValueTask<WorkspaceVerifierToken?> RotateRootAsync(Guid tokenId, string newHashSha256, DateTimeOffset? newExpiresAtUtc, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<WorkspaceVerifierToken?>(null);
    }

    private sealed class InMemoryMediaAssetService(IMediaBlobStore blobStore) : IWorkspaceMediaAssetService
    {
        private readonly List<WorkspaceMediaAsset> _assets = [];

        public ValueTask<IReadOnlyList<WorkspaceMediaAsset>> ListAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<WorkspaceMediaAsset>>([.. this._assets.Where(a => a.WorkspaceId == workspaceId)]);

        public ValueTask<WorkspaceMediaAsset?> GetByIdAsync(Guid workspaceId, Guid assetId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._assets.FirstOrDefault(a => a.WorkspaceId == workspaceId && a.Id == assetId));

        public ValueTask<WorkspaceMediaAsset?> GetByPathAsync(Guid workspaceId, string vfsPath, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<WorkspaceMediaAsset?>(null);

        public ValueTask<WorkspaceMediaStorageSummary> GetStorageSummaryAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(new WorkspaceMediaStorageSummary(0, 1024 * 1024, 512 * 1024, 0, 1024 * 1024, this._assets.Count));

        public async ValueTask<MediaUploadResult> UploadAsync(MediaUploadRequest request, CancellationToken cancellationToken = default)
        {
            using MemoryStream ms = new();
            await request.Content.CopyToAsync(ms, cancellationToken).ConfigureAwait(false);
            byte[] bytes = ms.ToArray();
            MediaSniffResult sniff = MediaFormatSniffer.Sniff(bytes, request.DeclaredMimeType);
            string sha256 = Convert.ToHexStringLower(SHA256.HashData(bytes));
            ms.Position = 0;
            await blobStore.WriteIfMissingAsync(request.WorkspaceId, sha256, ms, cancellationToken).ConfigureAwait(false);

            WorkspaceMediaAsset asset = new()
            {
                Id = Guid.CreateVersion7(),
                WorkspaceId = request.WorkspaceId,
                VfsPath = request.VfsPath,
                DisplayName = request.DisplayName ?? request.VfsPath,
                MimeType = sniff.MimeType!,
                SizeBytes = bytes.LongLength,
                Sha256 = sha256,
                Width = sniff.Width,
                Height = sniff.Height,
                CreatedAtUtc = DateTimeOffset.UtcNow,
            };
            this._assets.Add(asset);
            return new MediaUploadResult(true, MediaUploadStatus.Succeeded, asset);
        }

        public ValueTask<MediaDeleteResult> DeleteAsync(Guid workspaceId, Guid assetId, bool force = false, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(new MediaDeleteResult(false, MediaDeleteStatus.NotFound, []));
    }

    private sealed class FixedWorkspaceStore(Workspace workspace) : IWorkspaceStore
    {
        public ValueTask<Workspace?> GetByIdAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<Workspace?>(workspaceId == workspace.Id ? workspace : null);

        public ValueTask<IReadOnlyList<Workspace>> GetByOwnerAsync(Guid ownerUserId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<Workspace>>([workspace]);

        public ValueTask<IReadOnlyList<Workspace>> GetAllAsync(CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<Workspace>>([workspace]);

        public ValueTask<Workspace> CreateWorkspaceAsync(Workspace created, WorkspacePlatform? primaryPlatform = null, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(created);

        public ValueTask<Workspace> UpdateWorkspaceAsync(Workspace updated, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(updated);

        public ValueTask<bool> DeleteWorkspaceAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(false);

        public ValueTask<IReadOnlyList<WorkspacePlatform>> GetPlatformsAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<WorkspacePlatform>>([]);

        public ValueTask<WorkspacePlatform?> GetPlatformAsync(Guid workspaceId, string platformId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<WorkspacePlatform?>(null);

        public ValueTask<WorkspacePlatform> UpsertPlatformAsync(WorkspacePlatform platform, string? plaintextClientSecret = null, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(platform);

        public ValueTask<WorkspacePlatform> SetCustomOAuthAppAsync(
            Guid workspaceId,
            string platformId,
            string? clientId,
            string? clientSecret,
            Uri? redirectUri = null,
            bool clearClientSecret = false,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public ValueTask<PlatformOAuthAppCredentials?> GetCustomOAuthAppAsync(
            Guid workspaceId,
            string platformId,
            CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<PlatformOAuthAppCredentials?>(null);

        public ValueTask<bool> RemovePlatformAsync(Guid workspaceId, string platformId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(false);
    }

    private sealed class FixedInstanceSettingsService(InstanceSettings settings) : IInstanceSettingsService
    {
        public event EventHandler<InstanceSettingsChangedEventArgs>? SettingsChanged
        {
            add { }
            remove { }
        }

        public ValueTask<InstanceSettings> GetAsync(CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(settings);

        public ValueTask UpdateAsync(InstanceSettings updated, CancellationToken cancellationToken = default) =>
            ValueTask.CompletedTask;
    }

    [SuppressMessage("Performance", "CA1812:Avoid uninstantiated internal classes", Justification = "Instantiated via ASP.NET Core authentication scheme registration.")]
    private sealed class TestHeaderAuthHandler(
        IOptionsMonitor<AuthenticationSchemeOptions> options,
        ILoggerFactory logger,
        UrlEncoder encoder)
        : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            string? userId = this.Request.Headers["X-Test-UserId"].FirstOrDefault();
            if (string.IsNullOrWhiteSpace(userId))
            {
                return Task.FromResult(AuthenticateResult.NoResult());
            }

            ClaimsIdentity identity = new(
                [
                    new Claim(ClaimTypes.NameIdentifier, userId),
                    new Claim(ClaimTypes.Name, "TestUser"),
                ],
                "TestScheme");
            return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), "TestScheme")));
        }
    }

    private sealed class FixedWorkspaceSessionContext(AccessibleWorkspace accessible) : IWorkspaceSessionContext
    {
        public Guid? ActiveWorkspaceId => accessible.Workspace.Id;

        public AccessibleWorkspace? ActiveWorkspace => accessible;

        public IReadOnlyList<AccessibleWorkspace> AccessibleWorkspaces => [accessible];

        public event EventHandler? WorkspaceChanged
        {
            add { }
            remove { }
        }

        public ValueTask InitializeAsync(CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        public ValueTask<bool> SelectWorkspaceAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(accessible.Workspace.Id == workspaceId);

        public ValueTask RefreshAsync(CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
    }

    private sealed class FixedPanelUserStore(PanelUser user) : IPanelUserStore
    {
        public ValueTask<bool> HasAnyUsersAsync(CancellationToken cancellationToken = default) => ValueTask.FromResult(true);

        public ValueTask<bool> HasRootUserAsync(CancellationToken cancellationToken = default) => ValueTask.FromResult(user.IsRoot);

        public ValueTask<PanelUser?> GetByIdAsync(Guid panelUserId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<PanelUser?>(panelUserId == user.Id ? user : null);

        public ValueTask<PanelUser?> GetByLoginIdentityAsync(string providerId, string providerUserId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<PanelUser?>(null);

        public ValueTask<IReadOnlyList<UserLoginIdentity>> GetLoginIdentitiesAsync(Guid panelUserId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<UserLoginIdentity>>([]);

        public ValueTask<PanelUser> CreateUserAsync(PanelUser created, UserLoginIdentity? initialIdentity = null, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(created);

        public ValueTask<PanelUser> UpdateUserAsync(PanelUser updated, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(updated);

        public ValueTask<UserLoginIdentity> LinkLoginIdentityAsync(UserLoginIdentity identity, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(identity);

        public ValueTask<bool> UnlinkLoginIdentityAsync(Guid panelUserId, string providerId, string providerUserId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(false);

        public ValueTask<IReadOnlyList<PanelUser>> GetAllUsersAsync(CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<PanelUser>>([user]);

        public ValueTask<AccountLockoutState> RecordFailedAuthAttemptAsync(Guid userId, DateTimeOffset nowUtc, AccountLockoutPolicy policy, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(new AccountLockoutState(false, 0, null, 0));

        public ValueTask<bool> ClearLockoutAsync(Guid userId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(false);
    }

    private sealed class FixedWorkspaceAccessService(AccessibleWorkspace accessible) : IWorkspaceAccessService
    {
        public ValueTask<bool> CanAccessWorkspaceAsync(Guid workspaceId, PanelUser user, IReadOnlyList<UserLoginIdentity> identities, IReadOnlyCollection<string>? oidcGroupClaims = null, string? authProvider = null, bool isMfaVerified = false, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(accessible.Workspace.Id == workspaceId);

        public ValueTask<IReadOnlyList<AccessibleWorkspace>> GetAccessibleWorkspacesAsync(PanelUser user, IReadOnlyList<UserLoginIdentity> identities, IReadOnlyCollection<string>? oidcGroupClaims = null, string? currentAuthProvider = null, bool isMfaVerified = false, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<AccessibleWorkspace>>([accessible]);

        public ValueTask<bool> HasPermissionInWorkspaceAsync(Guid workspaceId, PanelUser user, IReadOnlyList<UserLoginIdentity> identities, string permissionKey, IReadOnlyCollection<string>? oidcGroupClaims = null, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(accessible.Workspace.Id == workspaceId);
    }

    private sealed class MutablePermissionService : IPermissionService
    {
        private readonly HashSet<string> _allowed = new(StringComparer.OrdinalIgnoreCase);

        public void Allow(string permissionKey) => _ = this._allowed.Add(permissionKey);

        public ValueTask<PermissionEvaluationResult> EvaluateAsync(Guid workspaceId, PlatformUserIdentity actor, string permissionKey, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._allowed.Contains(permissionKey)
                ? new PermissionEvaluationResult(true, PermissionState.Allow, "Allowed")
                : new PermissionEvaluationResult(false, PermissionState.Inherit, "Denied"));

        public ValueTask<bool> IsAllowedAsync(Guid workspaceId, PlatformUserIdentity actor, string permissionKey, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._allowed.Contains(permissionKey));

        public ValueTask<WorkspaceResourceQuotas> GetEffectiveResourceQuotasAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(WorkspaceResourceQuotas.DefaultBaseline);

        public ValueTask<PermissionAuditBreakdown> ExplainWorkspacePermissionAsync(Guid workspaceId, string permissionKey, bool viewerIsRootOrGlobalAdmin = false, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public ValueTask<IReadOnlyList<PermissionAuditBreakdown>> ExplainWorkspacePermissionsAsync(Guid workspaceId, bool viewerIsRootOrGlobalAdmin = false, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<PermissionAuditBreakdown>>([]);

        public ValueTask<PermissionAuditBreakdown> ExplainUserPermissionAsync(Guid workspaceId, PlatformUserIdentity actor, string permissionKey, bool viewerIsRootOrGlobalAdmin = false, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public ValueTask<IReadOnlyList<PermissionAuditBreakdown>> ExplainUserPermissionsAsync(Guid workspaceId, PlatformUserIdentity actor, bool viewerIsRootOrGlobalAdmin = false, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<PermissionAuditBreakdown>>([]);

        public ValueTask InvalidateWorkspaceAsync(Guid workspaceId, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        public ValueTask InvalidateGlobalAsync(CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
    }

    private sealed class StubPollService(List<WorkspacePoll> initialPolls) : IPollService
    {
        public List<WorkspacePoll> Polls { get; set; } = initialPolls;

        public ValueTask<WorkspacePoll?> GetByIdAsync(Guid workspaceId, Guid pollId, bool includeDetails = true, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this.Polls.FirstOrDefault(p => p.WorkspaceId == workspaceId && p.Id == pollId));

        public ValueTask<WorkspacePoll?> GetBySlugAsync(Guid workspaceId, string slug, bool includeDetails = true, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<WorkspacePoll?>(null);

        public ValueTask<WorkspacePoll?> GetPrimaryActiveAsync(Guid workspaceId, bool includeDetails = true, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this.Polls.FirstOrDefault(p => p.WorkspaceId == workspaceId && p.IsPrimary));

        public ValueTask<IReadOnlyList<WorkspacePoll>> ListByWorkspaceAsync(Guid workspaceId, bool includeClosed = true, bool includeDetails = true, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<WorkspacePoll>>([.. this.Polls.Where(p => p.WorkspaceId == workspaceId)]);

        public ValueTask<WorkspacePoll> CreateDraftAsync(PollDraft draft, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public ValueTask<WorkspacePoll> UpdateAsync(Guid workspaceId, Guid pollId, PollDraft update, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public ValueTask<WorkspacePoll> OpenAsync(Guid workspaceId, Guid pollId, bool? setAsPrimary = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public ValueTask<WorkspacePoll> LockAsync(Guid workspaceId, Guid pollId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public ValueTask<WorkspacePoll> UnlockAsync(Guid workspaceId, Guid pollId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public ValueTask<WorkspacePoll> CloseAsync(Guid workspaceId, Guid pollId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public ValueTask<WorkspacePoll> SetPrimaryAsync(Guid workspaceId, Guid pollId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public ValueTask<WorkspacePoll> ResetVotesAsync(Guid workspaceId, Guid pollId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public ValueTask<bool> DeleteAsync(Guid workspaceId, Guid pollId, CancellationToken cancellationToken = default) => ValueTask.FromResult(false);
        public ValueTask<PollDraft> BuildCloneDraftAsync(Guid workspaceId, Guid sourcePollId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public ValueTask<PollVoteResult> CastVoteByOptionIdsAsync(PollVoteByOptionIdsRequest request, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public ValueTask<PollVoteResult> CastVoteFromInputAsync(PollVoteFromInputRequest request, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public ValueTask<PollResultsSnapshot?> GetPollResultsAsync(Guid workspaceId, Guid pollId, bool includeHiddenResults = false, Guid? viewerProfileId = null, string? platformId = null, string? platformUserId = null, CancellationToken cancellationToken = default) => ValueTask.FromResult<PollResultsSnapshot?>(null);
    }

    private sealed class StubCounterService(List<WorkspaceCounterInfo> initialCounters) : ICounterService
    {
        public List<WorkspaceCounterInfo> Counters { get; set; } = initialCounters;

        public ValueTask<WorkspaceCounterInfo?> GetAsync(Guid workspaceId, string counterName, CounterScopeMode scopeMode = CounterScopeMode.Global, string? gameCategory = null, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<WorkspaceCounterInfo?>(null);

        public ValueTask<IReadOnlyList<WorkspaceCounterInfo>> GetAllAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<WorkspaceCounterInfo>>([.. this.Counters.Where(c => c.WorkspaceId == workspaceId)]);

        public ValueTask<long> GetTotalAsync(Guid workspaceId, string counterName, CancellationToken cancellationToken = default) => ValueTask.FromResult(0L);
        public ValueTask<WorkspaceCounterInfo> IncrementAsync(Guid workspaceId, string counterName, long delta = 1, CounterScopeMode scopeMode = CounterScopeMode.Global, string? gameCategory = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public ValueTask<WorkspaceCounterInfo> DecrementAsync(Guid workspaceId, string counterName, long delta = 1, CounterScopeMode scopeMode = CounterScopeMode.Global, string? gameCategory = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public ValueTask<WorkspaceCounterInfo> SetAsync(Guid workspaceId, string counterName, long value, CounterScopeMode scopeMode = CounterScopeMode.Global, string? gameCategory = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public ValueTask<WorkspaceCounterInfo> ResetAsync(Guid workspaceId, string counterName, CounterScopeMode scopeMode = CounterScopeMode.Global, string? gameCategory = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public ValueTask<bool> DeleteAsync(Guid workspaceId, string counterName, CounterScopeMode scopeMode = CounterScopeMode.Global, string? gameCategory = null, CancellationToken cancellationToken = default) => ValueTask.FromResult(false);
        public ValueTask<CounterCommandExecutionResult> ExecuteCommandBehaviorAsync(CounterCommandExecutionRequest request, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }

    private sealed class StubCountdownTimerService(List<CountdownTimerSnapshot> initialTimers) : ICountdownTimerService
    {
        public List<CountdownTimerSnapshot> Timers { get; set; } = initialTimers;

        public event EventHandler<CountdownTimerChangedEventArgs>? TimerChanged
        {
            add { }
            remove { }
        }

        public ValueTask<IReadOnlyList<CountdownTimerSnapshot>> ListTimersAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<CountdownTimerSnapshot>>([.. this.Timers.Where(t => t.Timer.WorkspaceId == workspaceId)]);

        public ValueTask<WorkspaceCountdownTimer> CreateTimerAsync(CreateCountdownTimerRequest request, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public ValueTask<WorkspaceCountdownTimer> UpdateTimerAsync(UpdateCountdownTimerRequest request, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public ValueTask<bool> DeleteTimerAsync(Guid workspaceId, Guid timerId, CancellationToken cancellationToken = default) => ValueTask.FromResult(false);
        public ValueTask<CountdownTimerSnapshot?> GetTimerAsync(Guid workspaceId, string nameOrSlug, CancellationToken cancellationToken = default) => ValueTask.FromResult<CountdownTimerSnapshot?>(null);
        public ValueTask<CountdownTimerSnapshot?> GetTimerByIdAsync(Guid workspaceId, Guid timerId, CancellationToken cancellationToken = default) => ValueTask.FromResult<CountdownTimerSnapshot?>(null);
        public ValueTask<CountdownTimerSnapshot> StartAsync(Guid workspaceId, Guid timerId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public ValueTask<CountdownTimerSnapshot> PauseAsync(Guid workspaceId, Guid timerId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public ValueTask<CountdownTimerSnapshot> ResetAsync(Guid workspaceId, Guid timerId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public ValueTask<CountdownTimerTriggerOutcome> AdjustManualDurationAsync(Guid workspaceId, Guid timerId, long deltaSeconds, string? actorName = null, string? description = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public ValueTask<IReadOnlyList<CountdownTimerPlatformTriggerSummary>> GetPlatformTriggersAsync(Guid workspaceId, Guid timerId, CancellationToken cancellationToken = default) => ValueTask.FromResult<IReadOnlyList<CountdownTimerPlatformTriggerSummary>>([]);
        public ValueTask<CountdownTimerPlatformTriggerSummary> UpsertPlatformTriggerAsync(Guid workspaceId, Guid timerId, string platformId, bool isEnabled, CountdownTimerPlatformTriggerConfig config, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public ValueTask<bool> DeletePlatformTriggerAsync(Guid workspaceId, Guid timerId, string platformId, CancellationToken cancellationToken = default) => ValueTask.FromResult(false);
        public ValueTask<IReadOnlyList<WorkspaceCountdownTimerHistoryEntry>> GetTriggerHistoryAsync(Guid workspaceId, Guid timerId, int limit = 200, CancellationToken cancellationToken = default) => ValueTask.FromResult<IReadOnlyList<WorkspaceCountdownTimerHistoryEntry>>([]);
        public ValueTask<int> DeleteTriggerHistoryAsync(Guid workspaceId, Guid timerId, CancellationToken cancellationToken = default) => ValueTask.FromResult(0);
        public ValueTask<CountdownTimerTriggerOutcome> TriggerExternalAsync(ExternalCountdownTimerTriggerRequest request, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public ValueTask<CountdownTimerIncreaseResult> TryIncreaseFromLoyaltyStoreAsync(Guid workspaceId, string timerSlug, TimeSpan increaseDuration, string platformId, string platformUserId, string displayName, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public ValueTask<ChannelPointRedemptionHandlerResult> HandleChannelPointRedemptionAsync(ChannelPointRedemptionRequestedEvent redemption, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public ValueTask<CountdownTimerPlatformEventBatchResult> HandlePlatformEventAsync(CountdownTimerPlatformEventRequest request, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public ValueTask<int> ProcessDueTransitionsAsync(CancellationToken cancellationToken = default) => ValueTask.FromResult(0);
        public string FormatDisplay(WorkspaceCountdownTimer timer, DateTimeOffset? utcNow = null) => string.Empty;
    }

    private sealed class StubSongRequestService : ISongRequestService
    {
        public OverlayTestRig? Rig { get; set; }

        public ValueTask<SongQueueSnapshot> GetQueueAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this.Rig?.SongQueue ?? new SongQueueSnapshot(null, []));

        public ValueTask<SongRequestResult> RequestSongAsync(SongRequestSubmission request, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public ValueTask<WrongSongResult> RemoveLastViewerRequestAsync(Guid workspaceId, string platformId, string platformUserId, Guid? viewerProfileId = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public ValueTask<VoteSkipResult> VoteSkipAsync(Guid workspaceId, string platformId, string platformUserId, Guid? viewerProfileId = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public ValueTask<WorkspaceSongQueueItem?> AdvanceAsync(Guid workspaceId, CancellationToken cancellationToken = default) => ValueTask.FromResult<WorkspaceSongQueueItem?>(null);
        public ValueTask<WorkspaceSongQueueItem?> SkipCurrentAsync(Guid workspaceId, CancellationToken cancellationToken = default) => ValueTask.FromResult<WorkspaceSongQueueItem?>(null);
        public ValueTask<WorkspaceSongQueueItem?> GetCurrentSongAsync(Guid workspaceId, CancellationToken cancellationToken = default) => ValueTask.FromResult<WorkspaceSongQueueItem?>(null);
        public ValueTask<WorkspaceSongQueueItem?> PromoteItemAsync(Guid workspaceId, Guid itemId, CancellationToken cancellationToken = default) => ValueTask.FromResult<WorkspaceSongQueueItem?>(null);
        public ValueTask<bool> RemoveItemAsync(Guid workspaceId, Guid itemId, CancellationToken cancellationToken = default) => ValueTask.FromResult(false);
        public ValueTask<WorkspaceSongBlocklistEntry> BlockVideoAsync(Guid workspaceId, string videoInput, string? reason = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public ValueTask<WorkspaceSongBlocklistEntry> BlockChannelAsync(Guid workspaceId, string channelId, string? reason = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public ValueTask<WorkspaceSongBackupItem> AddBackupItemAsync(Guid workspaceId, string trackInput, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public ValueTask<bool> RemoveBackupItemAsync(Guid workspaceId, Guid backupItemId, CancellationToken cancellationToken = default) => ValueTask.FromResult(false);
        public ValueTask<IReadOnlyList<WorkspaceSongBackupItem>> ListBackupItemsAsync(Guid workspaceId, CancellationToken cancellationToken = default) => ValueTask.FromResult<IReadOnlyList<WorkspaceSongBackupItem>>([]);
        public ValueTask<IReadOnlyList<WorkspaceSongBlocklistEntry>> ListBlocklistAsync(Guid workspaceId, CancellationToken cancellationToken = default) => ValueTask.FromResult<IReadOnlyList<WorkspaceSongBlocklistEntry>>([]);
        public ValueTask<bool> RemoveBlocklistEntryAsync(Guid workspaceId, Guid entryId, CancellationToken cancellationToken = default) => ValueTask.FromResult(false);
        public ValueTask<WorkspaceSongRequestSettings> GetSettingsAsync(Guid workspaceId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public ValueTask<WorkspaceSongRequestSettings> UpdateSettingsAsync(WorkspaceSongRequestSettings settings, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }

    private sealed class TrackingGroupManager : IGroupManager
    {
        public List<(string ConnectionId, string GroupName)> AddedConnections { get; } = [];

        public List<(string ConnectionId, string GroupName)> RemovedConnections { get; } = [];

        public Task AddToGroupAsync(string connectionId, string groupName, CancellationToken cancellationToken = default)
        {
            this.AddedConnections.Add((connectionId, groupName));
            return Task.CompletedTask;
        }

        public Task RemoveFromGroupAsync(string connectionId, string groupName, CancellationToken cancellationToken = default)
        {
            this.RemovedConnections.Add((connectionId, groupName));
            return Task.CompletedTask;
        }
    }

    private sealed class StubHubCallerContext(string connectionId, CancellationToken ct) : HubCallerContext
    {
        private readonly Dictionary<object, object?> _items = [];
        private readonly IFeatureCollection _features = new FeatureCollection();

        public override string ConnectionId => connectionId;
        public override string? UserIdentifier => null;
        public override ClaimsPrincipal? User => null;
        public override IDictionary<object, object?> Items => this._items;
        public override IFeatureCollection Features => this._features;
        public override CancellationToken ConnectionAborted => ct;
        public override void Abort() { }
    }

    #endregion
}
