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
using Microsoft.Extensions.DependencyInjection;
using StreamActions.Web.Abstractions;
using StreamActions.YouTube.Api.Videos;
using StreamActions.YouTube.Api.Videos.Objects;
using StreamActions.YouTube.UI.Abstractions;
using StreamActions.YouTube.UI.Components.Pages;
using StreamActions.YouTube.UI.Components.Widgets;
using StreamActions.YouTube.UI.Plugins;
using System.Globalization;
using Xunit;

namespace StreamActions.YouTube.UI.Tests.Components;

/// <summary>
/// bUnit component tests for <see cref="YouTubeLive"/> and <see cref="YouTubeStatusWidget"/>.
/// </summary>
public sealed class YouTubeRazorPagesBunitTests
{
    #region YouTubeLive

    [Fact]
    [Trait("Member", "YouTubeLive")]
    public void YouTubeLiveRendersBroadcastQuotaChaptersLatestVideosAndMutationsWithoutInlineStyles()
    {
        using YouTubeBunitHarness unauthorized = new([]);
        IRenderedComponent<YouTubeLive> unauthorizedCut = unauthorized.Bunit.Render<YouTubeLive>();
        _ = unauthorizedCut.FindAll("[style]").Should().BeEmpty();
        _ = unauthorizedCut.Find("[data-youtube-live-unauthorized='true']").Should().NotBeNull();

        using YouTubeBunitHarness harness = new([YouTubeUiPermissions.UiYouTubeView, YouTubeUiPermissions.UiYouTubeManage]);
        harness.Service.Chapters.Add(new YouTubeChapterMarker(
            Guid.NewGuid(),
            TimeSpan.Zero,
            "00:00:00",
            "Intro",
            "stream_start",
            DateTimeOffset.UtcNow));

        CultureInfo prevCulture = CultureInfo.CurrentCulture;
        CultureInfo prevUiCulture = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo deCulture = CultureInfo.GetCultureInfo("de-DE");
            CultureInfo.CurrentCulture = deCulture;
            CultureInfo.CurrentUICulture = deCulture;

            IRenderedComponent<YouTubeLive> cut = harness.Bunit.Render<YouTubeLive>();

            _ = cut.FindAll("[style]").Should().BeEmpty();
            _ = cut.Find("[data-youtube-broadcast-badge='live']").TextContent.Trim().Should().Be("Live");
            _ = cut.Find("[data-youtube-quota-badge='true']").TextContent.Should().Contain("2500 / 10000");
            _ = cut.Find("[data-youtube-latest-video='vid-1']").TextContent.Should().Contain("Latest Build");
            _ = cut.Find("[data-youtube-latest-short='short-1']").TextContent.Should().Contain("Quick Clip");
            _ = cut.Find("[data-youtube-chapters-block='true']").TextContent.Should().Contain("00:00:00 Intro");

            IElement copyBtn = cut.Find("[data-youtube-copy-chapters='true']");
            _ = copyBtn.ClassList.Should().Contain("sa-touch-target");
            copyBtn.Click();
            _ = cut.Find("[data-youtube-live-status='true']").TextContent.Should().Contain("copied");

            cut.Find("[data-youtube-marker-input='true']").Change("Boss Fight");
            cut.Find("[data-youtube-add-marker='true']").Click();
            _ = harness.Service.Chapters.Should().Contain(static c => c.Label == "Boss Fight");
            _ = cut.Find("[data-youtube-chapters-block='true']").TextContent.Should().Contain("Boss Fight");

            cut.Find("[data-youtube-auto-append-toggle='true']").Change(true);
            _ = harness.Service.AutoAppendEnabled.Should().BeTrue();

            cut.Find("[data-youtube-refresh='true']").Click();
            _ = harness.Service.RefreshCalls.Should().Be(1);

            cut.Find("[data-youtube-clear-chapters='true']").Click();
            _ = cut.Find("[data-youtube-chapters-empty='true']").Should().NotBeNull();
        }
        finally
        {
            CultureInfo.CurrentCulture = prevCulture;
            CultureInfo.CurrentUICulture = prevUiCulture;
        }
    }

    #endregion YouTubeLive

    #region YouTubeStatusWidget

    [Fact]
    [Trait("Member", "YouTubeStatusWidget")]
    public void YouTubeStatusWidgetRendersLiveMetricsQuotaGaugeQuickLinksAndErrorStateWithoutInlineStyles()
    {
        using YouTubeBunitHarness harness = new([YouTubeUiPermissions.UiYouTubeView]);
        IRenderedComponent<YouTubeStatusWidget> cut = harness.Bunit.Render<YouTubeStatusWidget>();

        _ = cut.FindAll("[style]").Should().BeEmpty();
        _ = cut.Find("[data-youtube-status-widget='true']").TextContent.Should().Contain("@streamer");
        _ = cut.Find("[data-youtube-widget-live='true']").TextContent.Trim().Should().Be("Live");
        _ = cut.Find("[data-youtube-widget-metrics='true']").TextContent.Should().Contain("345").And.Contain("2500 / 10000");

        IElement link = cut.Find("nav a");
        _ = link.ClassList.Should().Contain("sa-touch-target");
        _ = link.GetAttribute("href").Should().Be("/youtube/live");

        using YouTubeBunitHarness errorHarness = new([YouTubeUiPermissions.UiYouTubeView]);
        errorHarness.Service.ThrowOnGetSummary = true;
        IRenderedComponent<YouTubeStatusWidget> errorCut = errorHarness.Bunit.Render<YouTubeStatusWidget>();
        _ = errorCut.FindAll("[style]").Should().BeEmpty();
        _ = errorCut.Find("[role='alert']").TextContent.Should().Contain("Simulated YouTube error");
    }

    #endregion YouTubeStatusWidget

    #region TestDoubles

    private sealed class YouTubeBunitHarness : IDisposable
    {
        public YouTubeBunitHarness(IEnumerable<string> allowedPermissions)
        {
            this.WorkspaceId = Guid.NewGuid();
            this.Service = new StubYouTubeLiveManagementService(this.WorkspaceId);
            this.WorkspaceContext = new StubPanelWorkspaceContext(this.WorkspaceId, allowedPermissions);

            this.Bunit = new BunitContext();
            _ = this.Bunit.Services.AddSingleton<IPanelWorkspaceContext>(this.WorkspaceContext);
            _ = this.Bunit.Services.AddSingleton<IYouTubeLiveManagementService>(this.Service);
        }

        public Guid WorkspaceId { get; }
        public BunitContext Bunit { get; }
        public StubYouTubeLiveManagementService Service { get; }
        public StubPanelWorkspaceContext WorkspaceContext { get; }

        public void Dispose() => this.Bunit.Dispose();
    }

    private sealed class StubPanelWorkspaceContext(Guid workspaceId, IEnumerable<string> allowedPermissions) : IPanelWorkspaceContext
    {
        private readonly HashSet<string> _allowed = new(allowedPermissions, StringComparer.OrdinalIgnoreCase);

        public Guid? ActiveWorkspaceId => workspaceId;
        public string? ActiveWorkspaceName => "YouTube Studio";
        public string? ActiveWorkspaceSlug => "youtube-studio";
        public string? PrimaryPlatformId => "youtube";

        public event EventHandler? WorkspaceChanged
        {
            add { }
            remove { }
        }

        public ValueTask InitializeAsync(CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        public ValueTask<bool> IsPermissionAllowedAsync(string permissionKey, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._allowed.Contains(permissionKey));
    }

    private sealed class StubYouTubeLiveManagementService(Guid workspaceId) : IYouTubeLiveManagementService
    {
        public bool ThrowOnGetSummary { get; set; }
        public bool AutoAppendEnabled { get; private set; }
        public int RefreshCalls { get; private set; }
        public List<YouTubeChapterMarker> Chapters { get; } = [];

        public ValueTask<YouTubeLiveWorkspaceSummary> GetSummaryAsync(Guid wsId, CancellationToken cancellationToken = default)
        {
            if (this.ThrowOnGetSummary)
            {
                return ValueTask.FromException<YouTubeLiveWorkspaceSummary>(new InvalidOperationException("Simulated YouTube error"));
            }

            string formatted = string.Join('\n', this.Chapters.Select(static c => $"{c.FormattedTimestamp} {c.Label}"));
            return ValueTask.FromResult(new YouTubeLiveWorkspaceSummary(
                IsConnected: true,
                Broadcast: new YouTubeBroadcastState(
                    WorkspaceId: workspaceId,
                    IsLive: true,
                    BroadcastId: "bc-123",
                    LiveChatId: "chat-123",
                    ChannelId: "UC-chan",
                    ChannelTitle: "@streamer",
                    Title: "Live Stream",
                    CategoryId: "20",
                    ConcurrentViewers: 345,
                    ActualStartTimeUtc: DateTimeOffset.UtcNow.AddMinutes(-20),
                    ChatConnected: true,
                    LastPolledAtUtc: DateTimeOffset.UtcNow,
                    CurrentPollInterval: TimeSpan.FromSeconds(45)),
                Quota: new YouTubeQuotaSnapshot(
                    ClientId: "yt-client-1",
                    PacificDate: new DateOnly(2026, 6, 15),
                    UnitsUsed: 2500,
                    SoftCap: 7500,
                    HardCap: 10000,
                    PercentUsed: 25.0,
                    SlowPollBackoffMultiplier: 1.0,
                    IsSoftCapReached: false,
                    IsHardCapReached: false,
                    NextResetUtc: new DateTimeOffset(2026, 6, 16, 7, 0, 0, TimeSpan.Zero)),
                Chapters: [.. this.Chapters],
                FormattedChapters: formatted,
                AutoAppendChaptersOnStreamEnd: this.AutoAppendEnabled,
                LatestVideos:
                [
                    new Video { Id = "vid-1", Snippet = new VideoSnippet { Title = "Latest Build" } },
                ],
                LatestShorts:
                [
                    new Video { Id = "short-1", Snippet = new VideoSnippet { Title = "Quick Clip" } },
                ]));
        }

        public ValueTask<YouTubeLiveWorkspaceSummary> RefreshBroadcastAsync(Guid wsId, CancellationToken cancellationToken = default)
        {
            this.RefreshCalls++;
            return this.GetSummaryAsync(wsId, cancellationToken);
        }

        public ValueTask<YouTubeChapterMarker> AddChapterMarkerAsync(Guid wsId, string label, CancellationToken cancellationToken = default)
        {
            YouTubeChapterMarker added = new(Guid.NewGuid(), TimeSpan.FromMinutes(10), "00:10:00", label, "manual", DateTimeOffset.UtcNow);
            this.Chapters.Add(added);
            return ValueTask.FromResult(added);
        }

        public ValueTask SetAutoAppendChaptersAsync(Guid wsId, bool enabled, CancellationToken cancellationToken = default)
        {
            this.AutoAppendEnabled = enabled;
            return ValueTask.CompletedTask;
        }

        public ValueTask ClearChaptersAsync(Guid wsId, CancellationToken cancellationToken = default)
        {
            this.Chapters.Clear();
            return ValueTask.CompletedTask;
        }
    }

    #endregion TestDoubles
}
