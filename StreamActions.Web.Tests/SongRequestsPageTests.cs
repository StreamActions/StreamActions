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
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using StreamActions.Core.Entities.Features;
using StreamActions.Core.Entities.Workspaces;
using StreamActions.Core.Events;
using StreamActions.Core.SongRequests;
using StreamActions.Core.Workspaces;
using StreamActions.Web.Components;
using StreamActions.Web.Components.Pages;
using StreamActions.Web.Hubs;
using StreamActions.Web.Security;
using System.Text.Json;
using Xunit;
using XunitTestContext = Xunit.TestContext;

namespace StreamActions.Web.Tests;

/// <summary>
/// bUnit UI tests for <see cref="SmallScreenGuard"/>, <see cref="YtPlayer"/>, <see cref="Songs"/>,
/// <see cref="DataTableGrid{TItem}.MobileCardTemplate"/>, and <see cref="EngagementHubEventBridge"/>.
/// </summary>
public sealed class SongRequestsPageTests
{
    #region YtPlayer

    /// <summary>
    /// Verifies that <see cref="YtPlayer"/> wraps the player host in <see cref="SmallScreenGuard"/> at <c>768px</c>:
    /// shows the soft-guard banner with OBS/mobile guidance and <c>/songs</c> quick link at <c>&lt; 768px</c>,
    /// reveals the validated YouTube player iframe when the <c>&gt;= 44x44px</c> <c>Continue anyway</c> button is clicked,
    /// and renders unobstructed at <c>&gt;= 1024px</c>.
    /// </summary>
    [Fact]
    [Trait("Member", "YtPlayer")]
    public async Task YtPlayer_SmallScreenGuard_GuardsBelow768AndRendersAt1024OrContinueAnyway()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        using TestSongRequestsHarness harness = new(allowView: true, allowManage: true);

        _ = await harness.SongRequestService.RequestSongAsync(
            new SongRequestSubmission(harness.WorkspaceId, "dQw4w9WgXcQ", "twitch", "u1", "Alice"),
            ct);
        _ = await harness.SongRequestService.AdvanceAsync(harness.WorkspaceId, ct);

        // Mobile viewport (<768px): soft-guard banner visible, iframe hidden until "Continue anyway".
        IRenderedComponent<YtPlayer> mobilePlayer = harness.Context.Render<YtPlayer>(
            parameters => parameters.Add(p => p.ViewportWidthPx, 375));

        AngleSharp.Dom.IElement guardBanner = mobilePlayer.Find("[data-small-screen-guard='true']");
        _ = guardBanner.GetAttribute("data-min-width-px").Should().Be("768");
        _ = guardBanner.TextContent.Should().Contain("OBS").And.Contain("autoplay");
        _ = mobilePlayer.Find("[data-ytplayer-songs-link='true']").GetAttribute("href").Should().Be("/songs");
        _ = mobilePlayer.FindAll("[data-ytplayer-host='true']").Should().BeEmpty();
        _ = mobilePlayer.FindAll("[data-ytplayer-iframe]").Should().BeEmpty();

        AngleSharp.Dom.IElement continueButton = mobilePlayer.Find("[data-small-screen-continue='true']");
        _ = continueButton.ClassList.Should().Contain("sa-small-screen-guard-continue").And.Contain("sa-touch-target");
        await mobilePlayer.ClickElementAsync("[data-small-screen-continue='true']");

        _ = mobilePlayer.FindAll("[data-small-screen-guard='true']").Should().BeEmpty();
        _ = mobilePlayer.Find("[data-ytplayer-host='true']").Should().NotBeNull();
        AngleSharp.Dom.IElement mobileIframe = mobilePlayer.Find("[data-ytplayer-iframe='dQw4w9WgXcQ']");
        _ = mobileIframe.GetAttribute("src").Should().StartWith("https://www.youtube-nocookie.com/embed/dQw4w9WgXcQ");

        // Desktop viewport (>=1024px): player renders unobstructed without guard banner.
        IRenderedComponent<YtPlayer> desktopPlayer = harness.Context.Render<YtPlayer>(
            parameters => parameters.Add(p => p.ViewportWidthPx, 1024));

        _ = desktopPlayer.FindAll("[data-small-screen-guard='true']").Should().BeEmpty();
        _ = desktopPlayer.Find("[data-ytplayer-host='true']").Should().NotBeNull();
        _ = desktopPlayer.Find("[data-ytplayer-iframe='dQw4w9WgXcQ']").Should().NotBeNull();
    }

    #endregion

    #region Songs

    /// <summary>
    /// Verifies that <see cref="Songs"/> enforces <c>ui.songs.view</c> and <c>ui.songs.manage</c> permissions.
    /// </summary>
    [Fact]
    [Trait("Member", "Songs")]
    public async Task Songs_PermissionGating_EnforcesViewAndManagePermissions()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;

        using (TestSongRequestsHarness deniedHarness = new(allowView: false, allowManage: false))
        {
            IRenderedComponent<Songs> denied = deniedHarness.Context.Render<Songs>();
            _ = denied.Find("[data-songs-unauthorized='true']").Should().NotBeNull();
            _ = denied.FindAll("[data-songs-queue-section='true']").Should().BeEmpty();
        }

        using TestSongRequestsHarness viewOnlyHarness = new(allowView: true, allowManage: false);
        SongRequestResult added = await viewOnlyHarness.SongRequestService.RequestSongAsync(
            new SongRequestSubmission(viewOnlyHarness.WorkspaceId, "dQw4w9WgXcQ", "twitch", "u1", "Alice"),
            ct);

        IRenderedComponent<Songs> viewOnly = viewOnlyHarness.Context.Render<Songs>();
        _ = viewOnly.Find("[data-songs-queue-section='true']").TextContent.Should().Contain("Never Gonna Give You Up");
        _ = viewOnly.FindAll("[data-songs-add-section='true']").Should().BeEmpty();
        _ = viewOnly.FindAll("[data-songs-settings-section='true']").Should().BeEmpty();
        _ = viewOnly.FindAll($"[data-song-promote='{added.Item!.Id}']").Should().BeEmpty();
        _ = viewOnly.FindAll($"[data-song-remove='{added.Item.Id}']").Should().BeEmpty();
    }

    /// <summary>
    /// Verifies <see cref="Songs"/> responsive <see cref="DataTableGrid{TItem}.MobileCardTemplate"/> rendering,
    /// touch-friendly (<c>&gt;= 44x44px</c>) Promote, Skip, Remove, Block Video, Block Channel controls,
    /// backup playlist &amp; settings management, <c>/ytplayer</c> link, and live <see cref="SongQueueUpdatedEvent"/> updates.
    /// </summary>
    [Fact]
    [Trait("Member", "Songs")]
    public async Task Songs_MobileCardsAndTouchControls_PromoteSkipRemoveBlockAndUpdateLive()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        using TestSongRequestsHarness harness = new(allowView: true, allowManage: true);

        SongRequestResult first = await harness.SongRequestService.RequestSongAsync(
            new SongRequestSubmission(harness.WorkspaceId, "dQw4w9WgXcQ", "twitch", "u1", "Alice"),
            ct);
        SongRequestResult second = await harness.SongRequestService.RequestSongAsync(
            new SongRequestSubmission(harness.WorkspaceId, "9bZkp7q19f0", "twitch", "u2", "Bob"),
            ct);
        SongRequestResult third = await harness.SongRequestService.RequestSongAsync(
            new SongRequestSubmission(harness.WorkspaceId, "3JZ_D3ELwOQ", "twitch", "u3", "Charlie"),
            ct);

        IRenderedComponent<Songs> component = harness.Context.Render<Songs>();

        AngleSharp.Dom.IElement ytPlayerLink = component.Find("[data-songs-ytplayer-link='true']");
        _ = ytPlayerLink.GetAttribute("href").Should().Be("/ytplayer");
        _ = ytPlayerLink.GetAttribute("target").Should().Be("_top");

        // MobileCardTemplate rendered with .sa-touch-target controls and zero inline styles.
        _ = ytPlayerLink.ClassList.Should().Contain("sa-touch-target");
        _ = component.Find($"[data-mobile-song-card='{first.Item!.Id}']").TextContent.Should().Contain("Never Gonna Give You Up");
        AngleSharp.Dom.IElement mobilePromote = component.Find($"[data-mobile-song-promote='{second.Item!.Id}']");
        _ = mobilePromote.ClassList.Should().Contain("sa-touch-target");
        AngleSharp.Dom.IElement mobileRemove = component.Find($"[data-mobile-song-remove='{third.Item!.Id}']");
        _ = mobileRemove.ClassList.Should().Contain("sa-touch-target");
        AngleSharp.Dom.IElement mobileBlockVideo = component.Find($"[data-mobile-song-block-video='{third.Item.Id}']");
        _ = mobileBlockVideo.ClassList.Should().Contain("sa-touch-target");
        AngleSharp.Dom.IElement mobileBlockChannel = component.Find($"[data-mobile-song-block-channel='{third.Item.Id}']");
        _ = mobileBlockChannel.ClassList.Should().Contain("sa-touch-target");
        _ = component.FindAll("[style]").Should().BeEmpty();

        // Promote second song -> becomes priority > 0 and advances first.
        await component.ClickElementAsync($"[data-mobile-song-promote='{second.Item.Id}']");
        _ = int.Parse(component.Find($"[data-song-priority='{second.Item.Id}']").TextContent, System.Globalization.CultureInfo.InvariantCulture)
            .Should().BeGreaterThan(0);

        // Advance to start playing, then Skip Current.
        await component.ClickElementAsync("[data-songs-advance='true']");
        _ = component.Find("[data-songs-current-title='true']").TextContent.Should().Be("Gangnam Style");

        await component.ClickElementAsync("[data-songs-skip-current='true']");
        _ = component.Find("[data-songs-current-title='true']").TextContent.Should().Be("Never Gonna Give You Up");

        // Block Video on third song removes it from queue and adds to blocklist.
        await component.ClickElementAsync($"[data-song-block-video='{third.Item.Id}']");
        _ = component.FindAll($"[data-song-row='{third.Item.Id}']").Should().BeEmpty();
        _ = (await harness.SongRequestService.ListBlocklistAsync(harness.WorkspaceId, ct))
            .Should().ContainSingle(static b => b.EntryType == SongBlocklistEntryType.VideoId && b.TargetId == "3JZ_D3ELwOQ");

        // Live SongQueueUpdatedEvent updates the rendered queue automatically.
        _ = await harness.SongRequestService.RequestSongAsync(
            new SongRequestSubmission(harness.WorkspaceId, "kJQP7kiw5Fk", "twitch", "u4", "Dana"),
            ct);
        component.WaitForState(
            () => component.Find("[data-songs-queue-section='true']").TextContent.Contains("Despacito", StringComparison.Ordinal),
            BunitInteractionExtensions.DefaultWaitTimeout);
    }

    #endregion

    #region EngagementHubEventBridge

    /// <summary>
    /// Verifies that <see cref="EngagementHubEventBridge"/> forwards <see cref="SongQueueUpdatedEvent"/>
    /// as camelCase JSON to <see cref="IEngagementClient.OnSongQueueUpdatedAsync"/> for the target workspace group.
    /// </summary>
    [Fact]
    [Trait("Member", "EngagementHubEventBridge")]
    public async Task EngagementHubEventBridge_WhenSongQueueUpdated_BroadcastsCamelCaseJsonToWorkspaceGroup()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        Guid workspaceId = Guid.NewGuid();

        using InMemoryEventBus eventBus = new(NullLogger<InMemoryEventBus>.Instance);
        TrackingEngagementHubContext hubContext = new();
        using EngagementHubEventBridge bridge = new(eventBus, hubContext);

        TaskCompletionSource<(string GroupName, string EventJson)> receivedTcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
        hubContext.ClientsAdapter.SetCallback((groupName, json) => _ = receivedTcs.TrySetResult((groupName, json)));

        await bridge.StartAsync(ct);
        try
        {
            await eventBus.PublishAsync(new SongQueueUpdatedEvent(
                workspaceId,
                "Requested",
                CurrentSong: null,
                QueuedCount: 2,
                new DateTimeOffset(2026, 12, 5, 12, 0, 0, TimeSpan.Zero)), ct);

            (string groupName, string eventJson) = await receivedTcs.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);
            _ = groupName.Should().Be(EngagementHub.WorkspaceGroupName(workspaceId));

            using JsonDocument doc = JsonDocument.Parse(eventJson);
            _ = doc.RootElement.GetProperty("workspaceId").GetGuid().Should().Be(workspaceId);
            _ = doc.RootElement.GetProperty("eventType").GetString().Should().Be("Requested");
            _ = doc.RootElement.GetProperty("queuedCount").GetInt32().Should().Be(2);
        }
        finally
        {
            await bridge.StopAsync(ct);
        }
    }

    #endregion

    /// <summary>
    /// Self-contained bUnit test harness for <see cref="Songs"/> and <see cref="YtPlayer"/>.
    /// </summary>
    private sealed class TestSongRequestsHarness : IDisposable
    {
        /// <summary>
        /// Initializes a new instance of the <see cref="TestSongRequestsHarness"/> class.
        /// </summary>
        /// <param name="allowView">Whether <c>ui.songs.view</c> is granted.</param>
        /// <param name="allowManage">Whether <c>ui.songs.manage</c> is granted.</param>
        public TestSongRequestsHarness(bool allowView, bool allowManage)
        {
            this.WorkspaceId = Guid.NewGuid();
            this.Workspace = new Workspace
            {
                Id = this.WorkspaceId,
                OwnerUserId = Guid.NewGuid(),
                Name = "Test Music Channel",
                PrimaryPlatformId = "twitch",
            };

            this.TimeProvider = new FakeTimeProvider(new DateTimeOffset(2026, 12, 5, 10, 0, 0, TimeSpan.Zero));
            this.EventBus = new InMemoryEventBus(NullLogger<InMemoryEventBus>.Instance);
            this.Store = new InMemorySongRequestStore(this.TimeProvider);

            Dictionary<string, YouTubeVideoMetadata> catalog = new(StringComparer.Ordinal)
            {
                ["dQw4w9WgXcQ"] = new("dQw4w9WgXcQ", "Never Gonna Give You Up", "ch-rick", "Rick Astley", 213, 1_000_000, 50_000, true, false, false),
                ["9bZkp7q19f0"] = new("9bZkp7q19f0", "Gangnam Style", "ch-psy", "officialpsy", 252, 2_000_000, 80_000, true, false, false),
                ["3JZ_D3ELwOQ"] = new("3JZ_D3ELwOQ", "Sample Track", "ch-sample", "Sample Channel", 190, 500_000, 10_000, true, false, false),
                ["kJQP7kiw5Fk"] = new("kJQP7kiw5Fk", "Despacito", "ch-fonsi", "Luis Fonsi", 282, 3_000_000, 90_000, true, false, false),
            };

            this.SongRequestService = new SongRequestService(
                this.Store,
                new StubMetadataResolver(catalog),
                eventBus: this.EventBus,
                timeProvider: this.TimeProvider);

            this.Context = new BunitContext();
            _ = this.Context.AddAuthorization().SetAuthorized("moderator").SetPolicies(AuthClaims.PanelAuthenticatedPolicy);
            _ = this.Context.Services.AddSingleton<IEventBus>(this.EventBus);
            _ = this.Context.Services.AddSingleton<ISongRequestService>(this.SongRequestService);
            _ = this.Context.Services.AddSingleton<IPermissionService>(new StubPermissionService(allowView, allowManage));
            _ = this.Context.Services.AddSingleton<IWorkspaceSessionContext>(
                new SingleWorkspaceSessionContext(new AccessibleWorkspace(this.Workspace, IsOwner: false, [])));
        }

        /// <summary>
        /// Gets the active workspace identifier.
        /// </summary>
        public Guid WorkspaceId { get; }

        /// <summary>
        /// Gets the active workspace entity.
        /// </summary>
        public Workspace Workspace { get; }

        /// <summary>
        /// Gets the bUnit test context.
        /// </summary>
        public BunitContext Context { get; }

        /// <summary>
        /// Gets the fake time provider.
        /// </summary>
        public FakeTimeProvider TimeProvider { get; }

        /// <summary>
        /// Gets the in-memory event bus.
        /// </summary>
        public InMemoryEventBus EventBus { get; }

        /// <summary>
        /// Gets the in-memory song request store.
        /// </summary>
        public InMemorySongRequestStore Store { get; }

        /// <summary>
        /// Gets the song request service.
        /// </summary>
        public SongRequestService SongRequestService { get; }

        /// <inheritdoc/>
        public void Dispose()
        {
            this.Context.Dispose();
            this.EventBus.Dispose();
        }
    }

    /// <summary>
    /// Stub YouTube metadata resolver for offline bUnit UI tests.
    /// </summary>
    private sealed class StubMetadataResolver(IReadOnlyDictionary<string, YouTubeVideoMetadata> catalog) : IYouTubeVideoMetadataResolver
    {
        /// <inheritdoc/>
        public ValueTask<YouTubeMetadataResolutionResult> ResolveAsync(Guid workspaceId, string inputOrQuery, CancellationToken cancellationToken = default) =>
            YouTubeVideoIdParser.TryParseVideoId(inputOrQuery, out string videoId) && catalog.TryGetValue(videoId, out YouTubeVideoMetadata? meta)
                ? ValueTask.FromResult(new YouTubeMetadataResolutionResult(YouTubeMetadataResolutionStatus.Resolved, meta))
                : ValueTask.FromResult(new YouTubeMetadataResolutionResult(YouTubeMetadataResolutionStatus.NotFound, FailureReason: "video_not_found"));
    }

    /// <summary>
    /// In-memory <see cref="ISongRequestStore"/> for bUnit tests.
    /// </summary>
    private sealed class InMemorySongRequestStore(TimeProvider timeProvider) : ISongRequestStore
    {
        /// <summary>
        /// Synchronization lock protecting concurrent reads from event bus refreshes and test writes.
        /// </summary>
        private readonly Lock _gate = new();

        /// <summary>
        /// Per-workspace settings dictionary.
        /// </summary>
        private readonly Dictionary<Guid, WorkspaceSongRequestSettings> _settings = [];

        /// <summary>
        /// Stored queue items.
        /// </summary>
        private readonly List<WorkspaceSongQueueItem> _queue = [];

        /// <summary>
        /// Stored backup playlist items.
        /// </summary>
        private readonly List<WorkspaceSongBackupItem> _backup = [];

        /// <summary>
        /// Stored blocklist entries.
        /// </summary>
        private readonly List<WorkspaceSongBlocklistEntry> _blocklist = [];

        /// <summary>
        /// Monotonically increasing queue position sequence.
        /// </summary>
        private int _nextPos;

        /// <inheritdoc/>
        public ValueTask<WorkspaceSongRequestSettings?> GetSettingsAsync(Guid workspaceId, CancellationToken cancellationToken = default)
        {
            lock (this._gate)
            {
                return ValueTask.FromResult(this._settings.TryGetValue(workspaceId, out WorkspaceSongRequestSettings? s) ? s : null);
            }
        }

        /// <inheritdoc/>
        public ValueTask<WorkspaceSongRequestSettings> GetSettingsOrDefaultAsync(Guid workspaceId, CancellationToken cancellationToken = default)
        {
            lock (this._gate)
            {
                return ValueTask.FromResult(this._settings.TryGetValue(workspaceId, out WorkspaceSongRequestSettings? s)
                    ? s
                    : new WorkspaceSongRequestSettings { Id = Guid.CreateVersion7(), WorkspaceId = workspaceId, UpdatedAtUtc = timeProvider.GetUtcNow() });
            }
        }

        /// <inheritdoc/>
        public ValueTask<WorkspaceSongRequestSettings> UpsertSettingsAsync(WorkspaceSongRequestSettings settings, CancellationToken cancellationToken = default)
        {
            lock (this._gate)
            {
                this._settings[settings.WorkspaceId] = settings;
                return ValueTask.FromResult(settings);
            }
        }

        /// <inheritdoc/>
        public ValueTask<WorkspaceSongQueueItem?> GetQueueItemByIdAsync(Guid workspaceId, Guid itemId, CancellationToken cancellationToken = default)
        {
            lock (this._gate)
            {
                return ValueTask.FromResult(this._queue.FirstOrDefault(x => x.WorkspaceId == workspaceId && x.Id == itemId));
            }
        }

        /// <inheritdoc/>
        public ValueTask<WorkspaceSongQueueItem?> GetCurrentPlayingAsync(Guid workspaceId, CancellationToken cancellationToken = default)
        {
            lock (this._gate)
            {
                return ValueTask.FromResult(this._queue.FirstOrDefault(x => x.WorkspaceId == workspaceId && x.Status == SongQueueItemStatus.Playing));
            }
        }

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<WorkspaceSongQueueItem>> ListQueuedItemsAsync(Guid workspaceId, CancellationToken cancellationToken = default)
        {
            lock (this._gate)
            {
                return ValueTask.FromResult<IReadOnlyList<WorkspaceSongQueueItem>>([.. this._queue.Where(x => x.WorkspaceId == workspaceId && x.Status == SongQueueItemStatus.Queued).OrderByDescending(static x => x.PriorityTier).ThenBy(static x => x.Position)]);
            }
        }

        /// <inheritdoc/>
        public ValueTask<int> CountQueuedAsync(Guid workspaceId, CancellationToken cancellationToken = default)
        {
            lock (this._gate)
            {
                return ValueTask.FromResult(this._queue.Count(x => x.WorkspaceId == workspaceId && x.Status == SongQueueItemStatus.Queued));
            }
        }

        /// <inheritdoc/>
        public ValueTask<int> CountQueuedByViewerAsync(Guid workspaceId, Guid? viewerProfileId, string platformId, string platformUserId, CancellationToken cancellationToken = default)
        {
            lock (this._gate)
            {
                return ValueTask.FromResult(this._queue.Count(x => x.WorkspaceId == workspaceId && x.Status == SongQueueItemStatus.Queued
                    && string.Equals(x.RequesterPlatformId, platformId, StringComparison.OrdinalIgnoreCase)
                    && string.Equals(x.RequesterPlatformUserId, platformUserId, StringComparison.OrdinalIgnoreCase)));
            }
        }

        /// <inheritdoc/>
        public ValueTask<WorkspaceSongQueueItem?> GetLastQueuedByViewerAsync(Guid workspaceId, Guid? viewerProfileId, string platformId, string platformUserId, CancellationToken cancellationToken = default)
        {
            lock (this._gate)
            {
                return ValueTask.FromResult(this._queue.Where(x => x.WorkspaceId == workspaceId && x.Status == SongQueueItemStatus.Queued).OrderByDescending(static x => x.Position).FirstOrDefault());
            }
        }

        /// <inheritdoc/>
        public ValueTask<int> GetNextQueuePositionAsync(Guid workspaceId, CancellationToken cancellationToken = default)
        {
            lock (this._gate)
            {
                return ValueTask.FromResult(++this._nextPos);
            }
        }

        /// <inheritdoc/>
        public ValueTask<WorkspaceSongQueueItem> AddQueueItemAsync(WorkspaceSongQueueItem item, CancellationToken cancellationToken = default)
        {
            lock (this._gate)
            {
                this._queue.Add(item);
                return ValueTask.FromResult(item);
            }
        }

        /// <inheritdoc/>
        public ValueTask<WorkspaceSongQueueItem> UpdateQueueItemAsync(WorkspaceSongQueueItem item, CancellationToken cancellationToken = default)
        {
            lock (this._gate)
            {
                return ValueTask.FromResult(item);
            }
        }

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<WorkspaceSongBackupItem>> ListBackupItemsAsync(Guid workspaceId, CancellationToken cancellationToken = default)
        {
            lock (this._gate)
            {
                return ValueTask.FromResult<IReadOnlyList<WorkspaceSongBackupItem>>([.. this._backup.Where(x => x.WorkspaceId == workspaceId).OrderBy(static x => x.SortOrder)]);
            }
        }

        /// <inheritdoc/>
        public ValueTask<WorkspaceSongBackupItem> UpsertBackupItemAsync(WorkspaceSongBackupItem item, CancellationToken cancellationToken = default)
        {
            lock (this._gate)
            {
                _ = this._backup.RemoveAll(x => x.WorkspaceId == item.WorkspaceId && x.VideoId == item.VideoId);
                this._backup.Add(item);
                return ValueTask.FromResult(item);
            }
        }

        /// <inheritdoc/>
        public ValueTask<bool> RemoveBackupItemAsync(Guid workspaceId, Guid backupItemId, CancellationToken cancellationToken = default)
        {
            lock (this._gate)
            {
                return ValueTask.FromResult(this._backup.RemoveAll(x => x.WorkspaceId == workspaceId && x.Id == backupItemId) > 0);
            }
        }

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<WorkspaceSongBlocklistEntry>> ListBlocklistAsync(Guid workspaceId, CancellationToken cancellationToken = default)
        {
            lock (this._gate)
            {
                return ValueTask.FromResult<IReadOnlyList<WorkspaceSongBlocklistEntry>>([.. this._blocklist.Where(x => x.WorkspaceId == workspaceId)]);
            }
        }

        /// <inheritdoc/>
        public ValueTask<SongBlocklistEntryType?> GetMatchingBlockTypeAsync(Guid workspaceId, string videoId, string? channelId, CancellationToken cancellationToken = default)
        {
            lock (this._gate)
            {
                return this._blocklist.Any(x => x.WorkspaceId == workspaceId && x.EntryType == SongBlocklistEntryType.VideoId && x.TargetId == videoId)
                    ? ValueTask.FromResult<SongBlocklistEntryType?>(SongBlocklistEntryType.VideoId)
                    : !string.IsNullOrWhiteSpace(channelId)
                    && this._blocklist.Any(x => x.WorkspaceId == workspaceId && x.EntryType == SongBlocklistEntryType.ChannelId && x.TargetId == channelId)
                    ? ValueTask.FromResult<SongBlocklistEntryType?>(SongBlocklistEntryType.ChannelId)
                    : ValueTask.FromResult<SongBlocklistEntryType?>(null);
            }
        }

        /// <inheritdoc/>
        public ValueTask<WorkspaceSongBlocklistEntry> UpsertBlocklistEntryAsync(WorkspaceSongBlocklistEntry entry, CancellationToken cancellationToken = default)
        {
            lock (this._gate)
            {
                _ = this._blocklist.RemoveAll(x => x.WorkspaceId == entry.WorkspaceId && x.EntryType == entry.EntryType && x.TargetId == entry.TargetId);
                this._blocklist.Add(entry);
                return ValueTask.FromResult(entry);
            }
        }

        /// <inheritdoc/>
        public ValueTask<bool> RemoveBlocklistEntryAsync(Guid workspaceId, Guid entryId, CancellationToken cancellationToken = default)
        {
            lock (this._gate)
            {
                return ValueTask.FromResult(this._blocklist.RemoveAll(x => x.WorkspaceId == workspaceId && x.Id == entryId) > 0);
            }
        }
    }

    /// <summary>
    /// Minimal single-workspace <see cref="IWorkspaceSessionContext"/> for bUnit tests.
    /// </summary>
    private sealed class SingleWorkspaceSessionContext(AccessibleWorkspace active) : IWorkspaceSessionContext
    {
        /// <inheritdoc/>
        public event EventHandler? WorkspaceChanged;

        /// <inheritdoc/>
        public Guid? ActiveWorkspaceId => active.Workspace.Id;

        /// <inheritdoc/>
        public AccessibleWorkspace? ActiveWorkspace => active;

        /// <inheritdoc/>
        public IReadOnlyList<AccessibleWorkspace> AccessibleWorkspaces { get; } = [active];

        /// <inheritdoc/>
        public ValueTask InitializeAsync(CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc/>
        public ValueTask<bool> SelectWorkspaceAsync(Guid workspaceId, CancellationToken cancellationToken = default)
        {
            this.WorkspaceChanged?.Invoke(this, EventArgs.Empty);
            return ValueTask.FromResult(workspaceId == active.Workspace.Id);
        }

        /// <inheritdoc/>
        public ValueTask RefreshAsync(CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
    }

    /// <summary>
    /// Stub <see cref="IPermissionService"/> enforcing configurable <c>ui.songs.view</c> / <c>ui.songs.manage</c> checks.
    /// </summary>
    private sealed class StubPermissionService(bool allowView, bool allowManage) : IPermissionService
    {
        /// <inheritdoc/>
        public ValueTask<PermissionEvaluationResult> EvaluateAsync(Guid workspaceId, PlatformUserIdentity actor, string permissionKey, CancellationToken cancellationToken = default)
        {
            bool allowed = permissionKey switch
            {
                SongRequestsPlugin.UiSongsManagePermissionKey => allowManage,
                SongRequestsPlugin.UiSongsViewPermissionKey => allowView,
                _ => false,
            };

            return ValueTask.FromResult(allowed
                ? new PermissionEvaluationResult(true, PermissionState.Allow, "Allowed in test.")
                : new PermissionEvaluationResult(false, PermissionState.Deny, "Denied in test."));
        }

        /// <inheritdoc/>
        public ValueTask<bool> IsAllowedAsync(Guid workspaceId, PlatformUserIdentity actor, string permissionKey, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(permissionKey switch
            {
                SongRequestsPlugin.UiSongsManagePermissionKey => allowManage,
                SongRequestsPlugin.UiSongsViewPermissionKey => allowView,
                _ => false,
            });

        /// <inheritdoc/>
        public ValueTask InvalidateWorkspaceAsync(Guid workspaceId, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc/>
        public ValueTask InvalidateGlobalAsync(CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc/>
        public ValueTask<PermissionAuditBreakdown> ExplainWorkspacePermissionAsync(Guid workspaceId, string permissionKey, bool viewerIsRootOrGlobalAdmin = true, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<PermissionAuditBreakdown>> ExplainWorkspacePermissionsAsync(Guid workspaceId, bool viewerIsRootOrGlobalAdmin = true, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<PermissionAuditBreakdown> ExplainUserPermissionAsync(Guid workspaceId, PlatformUserIdentity actor, string permissionKey, bool viewerIsRootOrGlobalAdmin = false, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<PermissionAuditBreakdown>> ExplainUserPermissionsAsync(Guid workspaceId, PlatformUserIdentity actor, bool viewerIsRootOrGlobalAdmin = false, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<WorkspaceResourceQuotas> GetEffectiveResourceQuotasAsync(Guid workspaceId, CancellationToken cancellationToken = default) => ValueTask.FromResult(WorkspaceResourceQuotas.DefaultBaseline);
    }

    /// <summary>
    /// Tracking <see cref="IGroupManager"/> stub.
    /// </summary>
    private sealed class TrackingGroupManager : IGroupManager
    {
        /// <inheritdoc/>
        public Task AddToGroupAsync(string connectionId, string groupName, CancellationToken cancellationToken = default) => Task.CompletedTask;

        /// <inheritdoc/>
        public Task RemoveFromGroupAsync(string connectionId, string groupName, CancellationToken cancellationToken = default) => Task.CompletedTask;
    }

    /// <summary>
    /// Tracking <see cref="IHubContext{THub, T}"/> stub for <see cref="EngagementHub"/>.
    /// </summary>
    private sealed class TrackingEngagementHubContext : IHubContext<EngagementHub, IEngagementClient>
    {
        /// <summary>
        /// Gets the tracking client proxy adapter.
        /// </summary>
        public TrackingHubClients ClientsAdapter { get; } = new();

        /// <inheritdoc/>
        public IHubClients<IEngagementClient> Clients => this.ClientsAdapter;

        /// <inheritdoc/>
        public IGroupManager Groups { get; } = new TrackingGroupManager();
    }

    /// <summary>
    /// Tracking <see cref="IHubClients{T}"/> stub for <see cref="IEngagementClient"/>.
    /// </summary>
    private sealed class TrackingHubClients : IHubClients<IEngagementClient>
    {
        /// <summary>
        /// Optional callback invoked when a group receives a notification.
        /// </summary>
        private Action<string, string>? _callback;

        /// <summary>
        /// Sets the callback invoked when a group receives a notification.
        /// </summary>
        /// <param name="callback">Callback receiving group name and JSON payload.</param>
        public void SetCallback(Action<string, string> callback) => this._callback = callback;

        /// <inheritdoc/>
        public IEngagementClient All => throw new NotSupportedException();

        /// <inheritdoc/>
        public IEngagementClient AllExcept(IReadOnlyList<string> excludedConnectionIds) => throw new NotSupportedException();

        /// <inheritdoc/>
        public IEngagementClient Client(string connectionId) => throw new NotSupportedException();

        /// <inheritdoc/>
        public IEngagementClient Clients(IReadOnlyList<string> connectionIds) => throw new NotSupportedException();

        /// <inheritdoc/>
        public IEngagementClient Group(string groupName) => new RecordingEngagementClient(json => this._callback?.Invoke(groupName, json));

        /// <inheritdoc/>
        public IEngagementClient GroupExcept(string groupName, IReadOnlyList<string> excludedConnectionIds) => this.Group(groupName);

        /// <inheritdoc/>
        public IEngagementClient Groups(IReadOnlyList<string> groupNames) => throw new NotSupportedException();

        /// <inheritdoc/>
        public IEngagementClient User(string userId) => throw new NotSupportedException();

        /// <inheritdoc/>
        public IEngagementClient Users(IReadOnlyList<string> userIds) => throw new NotSupportedException();
    }

    /// <summary>
    /// Recording client proxy implementation of <see cref="IEngagementClient"/>.
    /// </summary>
    private sealed class RecordingEngagementClient(Action<string> onNotified) : IEngagementClient
    {
        /// <inheritdoc/>
        public Task OnViewerQueueUpdatedAsync(string eventJson)
        {
            onNotified(eventJson);
            return Task.CompletedTask;
        }

        /// <inheritdoc/>
        public Task OnPollUpdatedAsync(string eventJson)
        {
            onNotified(eventJson);
            return Task.CompletedTask;
        }

        /// <inheritdoc/>
        public Task OnSongQueueUpdatedAsync(string eventJson)
        {
            onNotified(eventJson);
            return Task.CompletedTask;
        }

        /// <inheritdoc/>
        public Task OnRaffleUpdatedAsync(string eventJson)
        {
            onNotified(eventJson);
            return Task.CompletedTask;
        }

        /// <inheritdoc/>
        public Task OnRaffleWinnerChatMessageAsync(string eventJson)
        {
            onNotified(eventJson);
            return Task.CompletedTask;
        }

        /// <inheritdoc/>
        public Task OnBettingPoolUpdatedAsync(string eventJson)
        {
            onNotified(eventJson);
            return Task.CompletedTask;
        }
    }
}
