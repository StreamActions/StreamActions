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

using Bunit;
using FluentAssertions;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using StreamActions.Core.Auth;
using StreamActions.Core.Engagement;
using StreamActions.Core.Entities.Auth;
using StreamActions.Core.Entities.Features;
using StreamActions.Core.Entities.Workspaces;
using StreamActions.Core.Events;
using StreamActions.Core.Queues;
using StreamActions.Core.Workspaces;
using StreamActions.Web.Components;
using StreamActions.Web.Components.Pages;
using StreamActions.Web.Hubs;
using StreamActions.Web.Security;
using System.Security.Claims;
using System.Text.Json;
using Xunit;
using XunitTestContext = Xunit.TestContext;

namespace StreamActions.Web.Tests;

/// <summary>
/// bUnit UI tests for <see cref="Queues"/>, <see cref="DataTableGrid{TItem}.MobileCardTemplate"/>,
/// <see cref="EngagementHub"/>, and <see cref="EngagementHubEventBridge"/>.
/// </summary>
public sealed class QueuesPageTests
{
    #region DataTableGrid

    /// <summary>
    /// Verifies that <see cref="DataTableGrid{TItem}.MobileCardTemplate"/> renders inside <c>.sa-datatable-mobile-cards</c>
    /// alongside the desktop table while preserving backward compatibility when omitted.
    /// </summary>
    [Fact]
    [Trait("Member", "DataTableGrid")]
    public void DataTableGrid_WithMobileCardTemplate_RendersCardsAlongsideTable()
    {
        using BunitContext context = new();
        IRenderedComponent<DataTableGrid<string>> grid = context.Render<DataTableGrid<string>>(parameters => parameters
            .Add(p => p.Items, ["Alpha", "Beta"])
            .Add(p => p.HeaderContent, static builder => builder.AddMarkupContent(0, "<tr><th>Item</th></tr>"))
            .Add(p => p.RowTemplate, item => builder => builder.AddMarkupContent(0, $"<tr><td>{item}</td></tr>"))
            .Add(p => p.MobileCardTemplate, item => builder => builder.AddMarkupContent(0, $"<div data-card-item='{item}'>{item}</div>")));

        _ = grid.Find("[data-datatable-mobile-cards='true']").ClassList.Should().Contain("sa-datatable-mobile-cards");
        _ = grid.FindAll("[data-datatable-mobile-card='true']").Should().HaveCount(2);
        _ = grid.Find("[data-card-item='Alpha']").TextContent.Should().Be("Alpha");
    }

    #endregion

    #region Queues

    /// <summary>
    /// Verifies that <see cref="Queues"/> gates creation and mutation controls on <c>ui.queues.manage</c>
    /// while permitting read-only access when only <c>ui.queues.view</c> is granted, and denies access when neither is granted.
    /// </summary>
    [Fact]
    [Trait("Member", "Queues")]
    public async Task Queues_PermissionGating_EnforcesViewAndManagePermissions()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;

        // 1. Neither view nor manage -> unauthorized notice.
        using (TestQueuesHarness deniedHarness = new(allowView: false, allowManage: false))
        {
            IRenderedComponent<Queues> denied = deniedHarness.Context.Render<Queues>();
            _ = denied.Find("[data-queues-unauthorized='true']").Should().NotBeNull();
            _ = denied.FindAll("[data-queue-draft-section='true']").Should().BeEmpty();
        }

        // 2. View-only -> sees queue list and entries, but mutation buttons and draft form are hidden.
        using TestQueuesHarness viewOnlyHarness = new(allowView: true, allowManage: false);
        WorkspaceViewerQueue q = await viewOnlyHarness.QueueService.CreateDraftAsync(
            new ViewerQueueDraft(viewOnlyHarness.WorkspaceId, "Read Only Queue"), ct);
        _ = await viewOnlyHarness.QueueService.OpenAsync(viewOnlyHarness.WorkspaceId, q.Id, cancellationToken: ct);

        IRenderedComponent<Queues> viewOnly = viewOnlyHarness.Context.Render<Queues>();
        _ = viewOnly.Find("[data-queues-list-section='true']").TextContent.Should().Contain("Read Only Queue");
        _ = viewOnly.FindAll("[data-queue-draft-section='true']").Should().BeEmpty();
        _ = viewOnly.FindAll($"[data-queue-lock='{q.Id}']").Should().BeEmpty();
        _ = viewOnly.FindAll($"[data-queue-clone='{q.Id}']").Should().BeEmpty();
    }

    /// <summary>
    /// Verifies the full <see cref="Queues"/> lifecycle in bUnit: Create Draft, Open, Lock/Unlock,
    /// Pick Next N Players, Clear, Close, touch target styles (<c>min-width: 44px; min-height: 44px;</c>),
    /// and unsaved-Draft Clone (performs zero DB writes until Save Draft is clicked).
    /// </summary>
    [Fact]
    [Trait("Member", "Queues")]
    public async Task Queues_FullLifecycleAndUnsavedDraftClone_SupportsTouchTargetsAndZeroWriteClone()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        using TestQueuesHarness harness = new(allowView: true, allowManage: true);
        IRenderedComponent<Queues> component = harness.Context.Render<Queues>();

        // Create Draft via UI form and assert touch-friendly CSS class and zero inline styles.
        AngleSharp.Dom.IElement saveButton = component.Find("[data-queue-create-save='true']");
        _ = saveButton.ClassList.Should().Contain("sa-touch-target");
        _ = component.FindAll("[style]").Should().BeEmpty();

        // Structured platform checkbox and public portal toggle stay synced with allowed-platforms text.
        await component.ChangeElementAsync("[data-queue-platform-checkbox='twitch']", true);
        _ = component.Find("[data-queue-allowed-platforms='true']").GetAttribute("value").Should().Contain("twitch").And.Contain("portal");
        await component.ChangeElementAsync("[data-queue-portal-participate='true']", false);
        _ = component.Find("[data-queue-allowed-platforms='true']").GetAttribute("value").Should().Be("twitch");
        await component.ChangeElementAsync("[data-queue-allowed-platforms='true']", string.Empty);

        await component.ChangeElementAsync("[data-queue-title='true']", "Smash Arena");
        await component.ChangeElementAsync("[data-queue-bound-game='true']", "Super Smash Bros.");
        await component.ChangeElementAsync("[data-queue-autoclose-sec='true']", "300");
        await component.ClickElementAsync("[data-queue-create-save='true']");

        IReadOnlyList<WorkspaceViewerQueue> afterCreate = await harness.QueueService.ListByWorkspaceAsync(harness.WorkspaceId, cancellationToken: ct);
        WorkspaceViewerQueue created = afterCreate.Should().ContainSingle(static q => q.Title == "Smash Arena").Subject;
        _ = created.Status.Should().Be(EngagementInstanceStatus.Draft);

        // MobileCardTemplate rendered alongside table.
        _ = component.Find($"[data-mobile-queue-card='{created.Id}']").TextContent.Should().Contain("Smash Arena");

        // Open -> Lock -> Unlock.
        await component.ClickElementAsync($"[data-queue-open='{created.Id}']");
        _ = component.Find($"[data-queue-status='{created.Id}']").TextContent.Should().Be("Open");

        // Join 3 viewers, Lock queue, then Pick Next 2 Players in FIFO order!
        _ = await harness.QueueService.JoinAsync(new ViewerQueueJoinRequest(harness.WorkspaceId, created.Id, "twitch", "u1", "Alpha"), ct);
        _ = await harness.QueueService.JoinAsync(new ViewerQueueJoinRequest(harness.WorkspaceId, created.Id, "twitch", "u2", "Beta"), ct);
        _ = await harness.QueueService.JoinAsync(new ViewerQueueJoinRequest(harness.WorkspaceId, created.Id, "twitch", "u3", "Gamma"), ct);

        component.WaitForState(() => component.FindAll("[data-queue-entry-row]").Count == 3, BunitInteractionExtensions.DefaultWaitTimeout);

        await component.ClickElementAsync($"[data-queue-lock='{created.Id}']");
        _ = component.Find($"[data-queue-status='{created.Id}']").TextContent.Should().Be("Locked");

        await component.ChangeElementAsync("[data-queue-pick-count='true']", "2");
        await component.ClickElementAsync("[data-queue-pick-selected='true']");

        WorkspaceViewerQueue? afterPick = await harness.QueueService.GetByIdAsync(harness.WorkspaceId, created.Id, cancellationToken: ct);
        _ = afterPick!.Entries.Where(static e => e.Status == ViewerQueueEntryStatus.Picked).Select(static e => e.DisplayName)
            .Should().Equal("Alpha", "Beta");
        _ = afterPick.Entries.Where(static e => e.Status == ViewerQueueEntryStatus.Waiting).Select(static e => e.DisplayName)
            .Should().Equal("Gamma");

        await component.ClickElementAsync($"[data-queue-unlock='{created.Id}']");
        _ = component.Find($"[data-queue-status='{created.Id}']").TextContent.Should().Be("Open");

        // Clone pre-populates unsaved Draft form without writing to the store!
        int writesBeforeClone = harness.QueueStore.WriteCount;
        await component.ClickElementAsync($"[data-queue-clone='{created.Id}']");

        _ = harness.QueueStore.WriteCount.Should().Be(writesBeforeClone);
        _ = component.Find("[data-queue-unsaved-clone-banner='true']").Should().NotBeNull();
        _ = component.Find("[data-queue-title='true']").GetAttribute("value").Should().Be("Smash Arena (Copy)");
        _ = component.Find("[data-queue-slug='true']").GetAttribute("value").Should().Be("smash-arena-copy");
        _ = (await harness.QueueService.ListByWorkspaceAsync(harness.WorkspaceId, cancellationToken: ct)).Should().ContainSingle();

        // Clicking Save Draft persists the cloned draft.
        await component.ClickElementAsync("[data-queue-create-save='true']");
        _ = (await harness.QueueService.ListByWorkspaceAsync(harness.WorkspaceId, cancellationToken: ct)).Should().HaveCount(2);

        // Clear and Close original queue.
        await component.ClickElementAsync($"[data-queue-clear='{created.Id}']");
        await component.ClickElementAsync($"[data-queue-close='{created.Id}']");
        _ = component.Find($"[data-queue-status='{created.Id}']").TextContent.Should().Be("Closed");
    }

    /// <summary>
    /// Regression test verifying that renderer-synchronized DOM interactions remain free of stale event handler
    /// exceptions and collection modification races while <see cref="ViewerQueueUpdatedEvent"/> notifications
    /// trigger concurrent background re-renders.
    /// </summary>
    [Fact]
    [Trait("Member", "Queues")]
    public async Task Queues_ConcurrentEventBusRerenders_DoesNotThrowUnknownEventHandlerId()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        using TestQueuesHarness harness = new(allowView: true, allowManage: true);
        WorkspaceViewerQueue queue = await harness.QueueService.CreateDraftAsync(
            new ViewerQueueDraft(harness.WorkspaceId, "Concurrent Queue"), ct);
        _ = await harness.QueueService.OpenAsync(harness.WorkspaceId, queue.Id, cancellationToken: ct);

        IRenderedComponent<Queues> component = harness.Context.Render<Queues>();
        using CancellationTokenSource stopPublishing = CancellationTokenSource.CreateLinkedTokenSource(ct);

        Task publisherTask = Task.Run(async () =>
        {
            while (!stopPublishing.IsCancellationRequested)
            {
                try
                {
                    await harness.EventBus.PublishAsync(new ViewerQueueUpdatedEvent(
                        harness.WorkspaceId,
                        queue.Id,
                        "Heartbeat",
                        EngagementInstanceStatus.Open,
                        harness.TimeProvider.GetUtcNow()), stopPublishing.Token).ConfigureAwait(false);
                    await Task.Yield();
                }
                catch (OperationCanceledException)
                {
                    break;
                }
            }
        }, ct);

        try
        {
            for (int iteration = 0; iteration < 15; iteration++)
            {
                await component.ChangeElementAsync("[data-queue-title='true']", $"Draft {iteration}");
                await component.ClickElementAsync($"[data-queue-lock='{queue.Id}']");
                await component.ClickElementAsync($"[data-queue-unlock='{queue.Id}']");
            }
        }
        finally
        {
            await stopPublishing.CancelAsync();
            await publisherTask.ConfigureAwait(true);
        }

        _ = component.Find($"[data-queue-status='{queue.Id}']").TextContent.Should().Be("Open");
    }

    #endregion

    #region EngagementHubAndBridge

    /// <summary>
    /// Verifies that <see cref="EngagementHubEventBridge"/> forwards <see cref="ViewerQueueUpdatedEvent"/>
    /// as camelCase JSON to the target workspace SignalR group and <see cref="EngagementHub.JoinWorkspaceAsync"/> enforces authorization.
    /// </summary>
    [Fact]
    [Trait("Member", "EngagementHub")]
    public async Task EngagementHubAndBridge_AuthorizedJoinAndBroadcast_WorksCorrectly()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        Guid userId = Guid.NewGuid();
        Guid workspaceId = Guid.NewGuid();
        PanelUser user = new() { Id = userId, DisplayName = "broadcaster" };

        StubPanelUserStore userStore = new();
        userStore.Users[userId] = user;
        userStore.Identities[userId] = [];
        StubWorkspaceAccessService accessService = new(new Dictionary<Guid, HashSet<Guid>> { [userId] = [workspaceId] });
        TrackingGroupManager groups = new();

        using EngagementHub hub = new(userStore, accessService)
        {
            Context = new StubHubCallerContext(AuthClaims.BuildClaimsPrincipal(user), "conn-eng-1", ct),
            Groups = groups,
        };

        await hub.JoinWorkspaceAsync(workspaceId);
        _ = groups.AddedConnections.Should().ContainSingle(x =>
            x.ConnectionId == "conn-eng-1" && x.GroupName == EngagementHub.WorkspaceGroupName(workspaceId));

        using InMemoryEventBus eventBus = new(NullLogger<InMemoryEventBus>.Instance);
        TrackingEngagementHubContext hubContext = new();
        using EngagementHubEventBridge bridge = new(eventBus, hubContext);

        TaskCompletionSource<(string GroupName, string EventJson)> receivedTcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
        hubContext.ClientsAdapter.SetCallback((groupName, json) => _ = receivedTcs.TrySetResult((groupName, json)));

        Guid queueId = Guid.NewGuid();
        await bridge.StartAsync(ct);
        try
        {
            await eventBus.PublishAsync(new ViewerQueueUpdatedEvent(
                workspaceId,
                queueId,
                "Opened",
                EngagementInstanceStatus.Open,
                new DateTimeOffset(2026, 12, 5, 12, 0, 0, TimeSpan.Zero)), ct);

            (string groupName, string eventJson) = await receivedTcs.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);
            _ = groupName.Should().Be(EngagementHub.WorkspaceGroupName(workspaceId));

            using JsonDocument doc = JsonDocument.Parse(eventJson);
            _ = doc.RootElement.GetProperty("workspaceId").GetGuid().Should().Be(workspaceId);
            _ = doc.RootElement.GetProperty("queueId").GetGuid().Should().Be(queueId);
            _ = doc.RootElement.GetProperty("eventType").GetString().Should().Be("Opened");
        }
        finally
        {
            await bridge.StopAsync(ct);
        }
    }

    #endregion

    /// <summary>
    /// Self-contained bUnit test harness for <see cref="Queues"/>.
    /// </summary>
    private sealed class TestQueuesHarness : IDisposable
    {
        /// <summary>
        /// Initializes a new instance of the <see cref="TestQueuesHarness"/> class.
        /// </summary>
        /// <param name="allowView">Whether <c>ui.queues.view</c> is allowed.</param>
        /// <param name="allowManage">Whether <c>ui.queues.manage</c> is allowed.</param>
        public TestQueuesHarness(bool allowView, bool allowManage)
        {
            this.WorkspaceId = Guid.NewGuid();
            this.Workspace = new Workspace
            {
                Id = this.WorkspaceId,
                OwnerUserId = Guid.NewGuid(),
                Name = "Test Queue Channel",
                PrimaryPlatformId = "twitch",
            };

            this.TimeProvider = new FakeTimeProvider(new DateTimeOffset(2026, 12, 5, 10, 0, 0, TimeSpan.Zero));
            this.EventBus = new InMemoryEventBus(NullLogger<InMemoryEventBus>.Instance);
            this.QueueStore = new InMemoryQueueStore();
            this.QueueService = new ViewerQueueService(this.QueueStore, eventBus: this.EventBus, timeProvider: this.TimeProvider);

            this.Context = new BunitContext();
            _ = this.Context.AddAuthorization().SetAuthorized("moderator").SetPolicies(AuthClaims.PanelAuthenticatedPolicy);
            _ = this.Context.Services.AddSingleton<IEventBus>(this.EventBus);
            _ = this.Context.Services.AddSingleton<IViewerQueueService>(this.QueueService);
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
        /// Gets the bUnit context.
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
        /// Gets the in-memory queue store.
        /// </summary>
        public InMemoryQueueStore QueueStore { get; }

        /// <summary>
        /// Gets the viewer queue service.
        /// </summary>
        public ViewerQueueService QueueService { get; }

        /// <inheritdoc/>
        public void Dispose()
        {
            this.Context.Dispose();
            this.EventBus.Dispose();
        }
    }

    /// <summary>
    /// In-memory <see cref="IViewerQueueStore"/> for bUnit tests.
    /// </summary>
    private sealed class InMemoryQueueStore : IViewerQueueStore
    {
        /// <summary>
        /// Synchronization lock protecting concurrent reads from event bus refreshes and test writes.
        /// </summary>
        private readonly Lock _gate = new();

        /// <summary>
        /// Stored queues keyed by identifier.
        /// </summary>
        private readonly Dictionary<Guid, WorkspaceViewerQueue> _queues = [];

        /// <summary>
        /// Count of mutating persistence calls.
        /// </summary>
        private int _writeCount;

        /// <summary>
        /// Gets the count of mutating persistence calls.
        /// </summary>
        public int WriteCount
        {
            get
            {
                lock (this._gate)
                {
                    return this._writeCount;
                }
            }
        }

        /// <inheritdoc/>
        public ValueTask<WorkspaceViewerQueue?> GetByIdAsync(Guid workspaceId, Guid queueId, bool includeEntries = true, CancellationToken cancellationToken = default)
        {
            lock (this._gate)
            {
                WorkspaceViewerQueue? q = this._queues.Values.FirstOrDefault(x => x.WorkspaceId == workspaceId && x.Id == queueId);
                return ValueTask.FromResult(q is null ? null : CloneQueue(q, includeEntries));
            }
        }

        /// <inheritdoc/>
        public ValueTask<WorkspaceViewerQueue?> GetBySlugAsync(Guid workspaceId, string slug, bool includeEntries = true, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<WorkspaceViewerQueue?>(null);

        /// <inheritdoc/>
        public ValueTask<WorkspaceViewerQueue?> GetPrimaryActiveAsync(Guid workspaceId, bool includeEntries = true, CancellationToken cancellationToken = default)
        {
            lock (this._gate)
            {
                WorkspaceViewerQueue? q = this._queues.Values.FirstOrDefault(x => x.WorkspaceId == workspaceId && x.IsPrimary && (x.Status is EngagementInstanceStatus.Open or EngagementInstanceStatus.Locked));
                return ValueTask.FromResult(q is null ? null : CloneQueue(q, includeEntries));
            }
        }

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<WorkspaceViewerQueue>> ListByWorkspaceAsync(Guid workspaceId, bool includeClosed = true, bool includeEntries = true, CancellationToken cancellationToken = default)
        {
            lock (this._gate)
            {
                return ValueTask.FromResult<IReadOnlyList<WorkspaceViewerQueue>>([.. this._queues.Values.Where(x => x.WorkspaceId == workspaceId).Select(x => CloneQueue(x, includeEntries))]);
            }
        }

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<string>> GetExistingSlugsAsync(Guid workspaceId, CancellationToken cancellationToken = default)
        {
            lock (this._gate)
            {
                return ValueTask.FromResult<IReadOnlyList<string>>([.. this._queues.Values.Where(x => x.WorkspaceId == workspaceId).Select(static x => x.Slug)]);
            }
        }

        /// <inheritdoc/>
        public ValueTask<int> CountActiveAsync(Guid workspaceId, CancellationToken cancellationToken = default)
        {
            lock (this._gate)
            {
                return ValueTask.FromResult(this._queues.Values.Count(x => x.WorkspaceId == workspaceId && (x.Status is EngagementInstanceStatus.Open or EngagementInstanceStatus.Locked)));
            }
        }

        /// <inheritdoc/>
        public ValueTask<WorkspaceViewerQueue> UpsertQueueAsync(WorkspaceViewerQueue queue, CancellationToken cancellationToken = default)
        {
            lock (this._gate)
            {
                this._writeCount++;
                WorkspaceViewerQueue stored = CloneQueue(queue, includeEntries: false);
                if (this._queues.TryGetValue(queue.Id, out WorkspaceViewerQueue? existing))
                {
                    foreach (WorkspaceViewerQueueEntry entry in existing.Entries)
                    {
                        stored.Entries.Add(CloneEntry(entry));
                    }
                }

                this._queues[queue.Id] = stored;
                return ValueTask.FromResult(CloneQueue(stored, includeEntries: true));
            }
        }

        /// <inheritdoc/>
        public ValueTask<WorkspaceViewerQueue?> SetPrimaryAsync(Guid workspaceId, Guid queueId, DateTimeOffset updatedAtUtc, CancellationToken cancellationToken = default)
        {
            lock (this._gate)
            {
                this._writeCount++;
                if (!this._queues.TryGetValue(queueId, out WorkspaceViewerQueue? target))
                {
                    return ValueTask.FromResult<WorkspaceViewerQueue?>(null);
                }

                foreach (WorkspaceViewerQueue other in this._queues.Values.Where(x => x.WorkspaceId == workspaceId && x.Id != queueId))
                {
                    other.IsPrimary = false;
                }

                target.IsPrimary = true;
                return ValueTask.FromResult<WorkspaceViewerQueue?>(CloneQueue(target, includeEntries: true));
            }
        }

        /// <inheritdoc/>
        public ValueTask<WorkspaceViewerQueueEntry> AddEntryAsync(WorkspaceViewerQueueEntry entry, CancellationToken cancellationToken = default)
        {
            lock (this._gate)
            {
                this._writeCount++;
                WorkspaceViewerQueue queue = this._queues[entry.QueueId];
                WorkspaceViewerQueueEntry clone = CloneEntry(entry);
                queue.Entries.Add(clone);
                return ValueTask.FromResult(CloneEntry(clone));
            }
        }

        /// <inheritdoc/>
        public ValueTask<WorkspaceViewerQueueEntry> UpdateEntryAsync(WorkspaceViewerQueueEntry entry, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(entry);

        /// <inheritdoc/>
        public ValueTask UpdateEntriesAsync(IReadOnlyList<WorkspaceViewerQueueEntry> entries, CancellationToken cancellationToken = default)
        {
            lock (this._gate)
            {
                this._writeCount++;
                foreach (WorkspaceViewerQueueEntry entry in entries)
                {
                    WorkspaceViewerQueueEntry target = this._queues[entry.QueueId].Entries.First(e => e.Id == entry.Id);
                    target.Status = entry.Status;
                    target.PickedAtUtc = entry.PickedAtUtc;
                    target.UpdatedAtUtc = entry.UpdatedAtUtc;
                }

                return ValueTask.CompletedTask;
            }
        }

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<WorkspaceViewerQueue>> GetOpenQueuesWithDueTimersAsync(DateTimeOffset utcNow, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<WorkspaceViewerQueue>>([]);

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<WorkspaceViewerQueue>> GetAutoActivateCandidatesAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<WorkspaceViewerQueue>>([]);

        /// <inheritdoc/>
        public ValueTask<bool> HasActiveWaitingEntryAsync(Guid workspaceId, Guid viewerProfileId, string? platformId = null, string? platformUserId = null, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(false);

        /// <summary>
        /// Clones a queue snapshot.
        /// </summary>
        private static WorkspaceViewerQueue CloneQueue(WorkspaceViewerQueue source, bool includeEntries)
        {
            WorkspaceViewerQueue clone = new()
            {
                Id = source.Id,
                WorkspaceId = source.WorkspaceId,
                Title = source.Title,
                Slug = source.Slug,
                IsPrimary = source.IsPrimary,
                Status = source.Status,
                EligibilityRulesJson = source.EligibilityRulesJson,
                MaxSize = source.MaxSize,
                EntryCostPoints = source.EntryCostPoints,
                RefundOnLeave = source.RefundOnLeave,
                RefundOnCancel = source.RefundOnCancel,
                BoundGameCategory = source.BoundGameCategory,
                NormalizedBoundGameCategory = source.NormalizedBoundGameCategory,
                BoundPlatformCategoryId = source.BoundPlatformCategoryId,
                AutoActivateOnCategoryMatch = source.AutoActivateOnCategoryMatch,
                PromoteToPrimaryOnAutoActivate = source.PromoteToPrimaryOnAutoActivate,
                AutoCloseDurationSeconds = source.AutoCloseDurationSeconds,
                ClosesAtUtc = source.ClosesAtUtc,
                PausedRemainingSeconds = source.PausedRemainingSeconds,
                WarningBeforeCloseSeconds = source.WarningBeforeCloseSeconds,
                CloseWarningSentAtUtc = source.CloseWarningSentAtUtc,
                AnnounceOnAutoClose = source.AnnounceOnAutoClose,
                CreatedAtUtc = source.CreatedAtUtc,
                UpdatedAtUtc = source.UpdatedAtUtc,
                ClosedAtUtc = source.ClosedAtUtc,
            };

            if (includeEntries)
            {
                foreach (WorkspaceViewerQueueEntry entry in source.Entries.OrderBy(static e => e.Position))
                {
                    clone.Entries.Add(CloneEntry(entry));
                }
            }

            return clone;
        }

        /// <summary>
        /// Clones a queue entry snapshot.
        /// </summary>
        private static WorkspaceViewerQueueEntry CloneEntry(WorkspaceViewerQueueEntry e) => new()
        {
            Id = e.Id,
            WorkspaceId = e.WorkspaceId,
            QueueId = e.QueueId,
            ViewerProfileId = e.ViewerProfileId,
            PlatformId = e.PlatformId,
            PlatformUserId = e.PlatformUserId,
            DisplayName = e.DisplayName,
            Note = e.Note,
            Status = e.Status,
            Position = e.Position,
            PointsPaid = e.PointsPaid,
            PointsRefunded = e.PointsRefunded,
            JoinedAtUtc = e.JoinedAtUtc,
            PickedAtUtc = e.PickedAtUtc,
            UpdatedAtUtc = e.UpdatedAtUtc,
        };
    }

    /// <summary>
    /// Stub workspace session context exposing a single active workspace.
    /// </summary>
    /// <param name="workspace">The active accessible workspace.</param>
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
    /// Stub permission service returning configured view/manage outcomes.
    /// </summary>
    /// <param name="allowView">Whether <c>ui.queues.view</c> is allowed.</param>
    /// <param name="allowManage">Whether <c>ui.queues.manage</c> is allowed.</param>
    private sealed class StubPermissionService(bool allowView, bool allowManage) : IPermissionService
    {
        /// <inheritdoc/>
        public ValueTask<PermissionEvaluationResult> EvaluateAsync(
            Guid workspaceId,
            PlatformUserIdentity actor,
            string permissionKey,
            CancellationToken cancellationToken = default)
        {
            bool allowed = permissionKey switch
            {
                QueuesPlugin.UiQueuesManagePermissionKey => allowManage,
                QueuesPlugin.UiQueuesViewPermissionKey => allowView,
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
                QueuesPlugin.UiQueuesManagePermissionKey => allowManage,
                QueuesPlugin.UiQueuesViewPermissionKey => allowView,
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
    /// In-memory <see cref="IPanelUserStore"/> stub for <see cref="EngagementHub"/> unit tests.
    /// </summary>
    private sealed class StubPanelUserStore : IPanelUserStore
    {
        /// <summary>
        /// Stored users keyed by identifier.
        /// </summary>
        public Dictionary<Guid, PanelUser> Users { get; } = [];

        /// <summary>
        /// Stored login identities keyed by panel user identifier.
        /// </summary>
        public Dictionary<Guid, List<UserLoginIdentity>> Identities { get; } = [];

        /// <inheritdoc/>
        public ValueTask<bool> HasAnyUsersAsync(CancellationToken cancellationToken = default) => ValueTask.FromResult(this.Users.Count > 0);

        /// <inheritdoc/>
        public ValueTask<bool> HasRootUserAsync(CancellationToken cancellationToken = default) => ValueTask.FromResult(false);

        /// <inheritdoc/>
        public ValueTask<PanelUser?> GetByIdAsync(Guid userId, CancellationToken cancellationToken = default) => ValueTask.FromResult(this.Users.GetValueOrDefault(userId));

        /// <inheritdoc/>
        public ValueTask<PanelUser?> GetByLoginIdentityAsync(string providerId, string providerUserId, CancellationToken cancellationToken = default) => ValueTask.FromResult<PanelUser?>(null);

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<PanelUser>> GetAllUsersAsync(CancellationToken cancellationToken = default) => ValueTask.FromResult<IReadOnlyList<PanelUser>>([]);

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<UserLoginIdentity>> GetLoginIdentitiesAsync(Guid panelUserId, CancellationToken cancellationToken = default) => ValueTask.FromResult<IReadOnlyList<UserLoginIdentity>>(this.Identities.GetValueOrDefault(panelUserId) ?? []);

        /// <inheritdoc/>
        public ValueTask<PanelUser> CreateUserAsync(PanelUser user, UserLoginIdentity? initialIdentity = null, CancellationToken cancellationToken = default) => ValueTask.FromResult(user);

        /// <inheritdoc/>
        public ValueTask<PanelUser> UpdateUserAsync(PanelUser user, CancellationToken cancellationToken = default) => ValueTask.FromResult(user);

        /// <inheritdoc/>
        public ValueTask<UserLoginIdentity> LinkLoginIdentityAsync(UserLoginIdentity identity, CancellationToken cancellationToken = default) => ValueTask.FromResult(identity);

        /// <inheritdoc/>
        public ValueTask<bool> UnlinkLoginIdentityAsync(Guid panelUserId, string providerId, string providerUserId, CancellationToken cancellationToken = default) => ValueTask.FromResult(false);

        /// <inheritdoc/>
        public ValueTask<AccountLockoutState> RecordFailedAuthAttemptAsync(Guid userId, DateTimeOffset nowUtc, AccountLockoutPolicy policy, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(new AccountLockoutState(false, 0, null, 0));

        /// <inheritdoc/>
        public ValueTask<bool> ClearLockoutAsync(Guid userId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(false);
    }

    /// <summary>
    /// Stub <see cref="IWorkspaceAccessService"/> checking an allowed-workspace map.
    /// </summary>
    /// <param name="allowedWorkspacesByUser">Allowed workspace IDs keyed by panel user ID.</param>
    private sealed class StubWorkspaceAccessService(Dictionary<Guid, HashSet<Guid>> allowedWorkspacesByUser) : IWorkspaceAccessService
    {
        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<AccessibleWorkspace>> GetAccessibleWorkspacesAsync(PanelUser user, IReadOnlyList<UserLoginIdentity> identities, IReadOnlyCollection<string>? oidcGroupClaims = null, string? authProvider = null, bool isMfaVerified = false, CancellationToken ct = default) => ValueTask.FromResult<IReadOnlyList<AccessibleWorkspace>>([]);

        /// <inheritdoc/>
        public ValueTask<bool> CanAccessWorkspaceAsync(Guid workspaceId, PanelUser user, IReadOnlyList<UserLoginIdentity> identities, IReadOnlyCollection<string>? oidcGroupClaims = null, string? authProvider = null, bool isMfaVerified = false, CancellationToken ct = default) => ValueTask.FromResult((allowedWorkspacesByUser.GetValueOrDefault(user.Id) ?? []).Contains(workspaceId));

        /// <inheritdoc/>
        public ValueTask<bool> HasPermissionInWorkspaceAsync(Guid workspaceId, PanelUser user, IReadOnlyList<UserLoginIdentity> identities, string permissionKey, IReadOnlyCollection<string>? oidcGroupClaims = null, CancellationToken ct = default) => this.CanAccessWorkspaceAsync(workspaceId, user, identities, oidcGroupClaims, ct: ct);
    }

    /// <summary>
    /// Tracking <see cref="IGroupManager"/> stub for SignalR group assertions.
    /// </summary>
    private sealed class TrackingGroupManager : IGroupManager
    {
        /// <summary>
        /// Gets the recorded group additions.
        /// </summary>
        public List<(string ConnectionId, string GroupName)> AddedConnections { get; } = [];

        /// <inheritdoc/>
        public Task AddToGroupAsync(string connectionId, string groupName, CancellationToken cancellationToken = default)
        {
            this.AddedConnections.Add((connectionId, groupName));
            return Task.CompletedTask;
        }

        /// <inheritdoc/>
        public Task RemoveFromGroupAsync(string connectionId, string groupName, CancellationToken cancellationToken = default) => Task.CompletedTask;
    }

    /// <summary>
    /// Stub <see cref="HubCallerContext"/> for unit-testing SignalR hubs.
    /// </summary>
    /// <param name="user">The authenticated claims principal.</param>
    /// <param name="connectionId">The SignalR connection identifier.</param>
    /// <param name="connectionAborted">The connection abort cancellation token.</param>
    private sealed class StubHubCallerContext(ClaimsPrincipal user, string connectionId, CancellationToken connectionAborted) : HubCallerContext
    {
        /// <inheritdoc/>
        public override string ConnectionId { get; } = connectionId;

        /// <inheritdoc/>
        public override string? UserIdentifier => this.User.FindFirstValue(ClaimTypes.NameIdentifier);

        /// <inheritdoc/>
        public override ClaimsPrincipal User { get; } = user;

        /// <inheritdoc/>
        public override IDictionary<object, object?> Items { get; } = new Dictionary<object, object?>();

        /// <inheritdoc/>
        public override IFeatureCollection Features => throw new NotSupportedException();

        /// <inheritdoc/>
        public override CancellationToken ConnectionAborted { get; } = connectionAborted;

        /// <inheritdoc/>
        public override void Abort() { }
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
        /// <param name="callback">The callback to invoke.</param>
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
    /// <param name="onNotified">Callback invoked with the serialized event JSON.</param>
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
