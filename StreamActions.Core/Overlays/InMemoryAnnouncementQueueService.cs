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

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using System.Diagnostics.CodeAnalysis;

namespace StreamActions.Core.Overlays;

/// <summary>
/// Thread-safe in-memory implementation of <see cref="IAnnouncementQueueService"/> managing composable <see cref="QueuePauseReason"/> holds,
/// pre-air review delays, fail-closed moderation holds, stream offline grace policies, and chat-sync dispatch.
/// </summary>
/// <remarks>
/// Initializes a new instance of the <see cref="InMemoryAnnouncementQueueService"/> class.
/// </remarks>
/// <param name="overlayDispatcher">Optional overlay alert dispatcher.</param>
/// <param name="outboundChatDispatcher">Optional outbound chat dispatcher.</param>
/// <param name="timeProvider">Optional time provider; defaults to <see cref="TimeProvider.System"/>.</param>
/// <param name="logger">Optional logger instance.</param>
/// <param name="eventBus">Optional in-process event bus used to publish <see cref="AnnouncementQueueUpdatedEvent"/> notifications.</param>
public sealed partial class InMemoryAnnouncementQueueService(
    IOverlayAlertDispatcher? overlayDispatcher = null,
    IOutboundChatDispatcher? outboundChatDispatcher = null,
    TimeProvider? timeProvider = null,
    ILogger<InMemoryAnnouncementQueueService>? logger = null,
    IEventBus? eventBus = null) : IAnnouncementQueueService
{
    /// <summary>
    /// Maximum number of terminal (completed, expired, rejected, dropped) items retained per workspace for inspection.
    /// </summary>
    private const int _maxRetainedTerminalItemsPerWorkspace = 200;

    /// <summary>
    /// Optional overlay alert dispatcher used for overlay media and text presentation.
    /// </summary>
    private readonly IOverlayAlertDispatcher? _overlayDispatcher = overlayDispatcher;

    /// <summary>
    /// Optional outbound chat dispatcher used for coupled and independent chat announcements.
    /// </summary>
    private readonly IOutboundChatDispatcher? _outboundChatDispatcher = outboundChatDispatcher;

    /// <summary>
    /// Time provider driving moderation hold TTLs, pre-air review delays, and offline grace expiration.
    /// </summary>
    private readonly TimeProvider _timeProvider = timeProvider ?? TimeProvider.System;

    /// <summary>
    /// Logger for queue lifecycle diagnostics.
    /// </summary>
    private readonly ILogger<InMemoryAnnouncementQueueService> _logger = logger ?? NullLogger<InMemoryAnnouncementQueueService>.Instance;

    /// <summary>
    /// Optional event bus used to publish announcement queue state change events.
    /// </summary>
    private readonly IEventBus? _eventBus = eventBus;

    /// <summary>
    /// Synchronization lock protecting holds, workspace policies, and queue items.
    /// </summary>
    private readonly Lock _lock = new();

    /// <summary>
    /// Active hold bitmasks keyed by workspace, scope, and normalized channel name.
    /// </summary>
    private readonly Dictionary<HoldKey, QueuePauseReason> _holds = [];

    /// <summary>
    /// Per-workspace queue state keyed by workspace identifier.
    /// </summary>
    private readonly Dictionary<Guid, WorkspaceQueueState> _workspaces = [];

    /// <inheritdoc />
    public async ValueTask SetHoldReasonAsync(
        Guid workspaceId,
        QueuePauseReason reason,
        AnnouncementHoldScope scope = AnnouncementHoldScope.All,
        string? channelName = null,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (reason == QueuePauseReason.None)
        {
            return;
        }

        HoldKey key = new(workspaceId, scope, NormalizeChannelName(channelName));
        bool changed = false;
        DateTimeOffset now = this._timeProvider.GetUtcNow();

        lock (this._lock)
        {
            QueuePauseReason current = this._holds.GetValueOrDefault(key);
            QueuePauseReason updated = current | reason;
            if (updated != current)
            {
                this._holds[key] = updated;
                changed = true;
            }
        }

        if (changed)
        {
            await this.PublishQueueUpdatedAsync(workspaceId, now, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public async ValueTask ClearHoldReasonAsync(
        Guid workspaceId,
        QueuePauseReason reason,
        AnnouncementHoldScope scope = AnnouncementHoldScope.All,
        string? channelName = null,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (reason == QueuePauseReason.None)
        {
            return;
        }

        HoldKey key = new(workspaceId, scope, NormalizeChannelName(channelName));
        List<DispatchWorkItem> toDispatch = [];
        List<OutboundChatMessage> independentChats = [];
        DateTimeOffset now = this._timeProvider.GetUtcNow();
        bool changed = false;

        lock (this._lock)
        {
            if (this._holds.TryGetValue(key, out QueuePauseReason current))
            {
                QueuePauseReason updated = current & ~reason;
                if (updated != current)
                {
                    changed = true;
                    if (updated == QueuePauseReason.None)
                    {
                        _ = this._holds.Remove(key);
                    }
                    else
                    {
                        this._holds[key] = updated;
                    }
                }
            }

            if (this._workspaces.TryGetValue(workspaceId, out WorkspaceQueueState? state))
            {
                List<Guid> transitioned = ApplyExpirationsAndAutoApprovalsLocked(state, now, independentChats);
                this.CollectEligibleQueuedItemsLocked(state, now, toDispatch, independentChats);
                if (transitioned.Count > 0 || toDispatch.Count > 0)
                {
                    changed = true;
                }
            }
        }

        await this.ExecuteDispatchesAsync(toDispatch, independentChats, cancellationToken).ConfigureAwait(false);

        if (changed)
        {
            await this.PublishQueueUpdatedAsync(workspaceId, now, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public ValueTask<QueuePauseReason> GetActiveHoldReasonsAsync(
        Guid workspaceId,
        AnnouncementHoldScope scope = AnnouncementHoldScope.All,
        string? channelName = null,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        string normalizedChannel = NormalizeChannelName(channelName);

        lock (this._lock)
        {
            QueuePauseReason active = this.GetActiveHoldReasonsLocked(workspaceId, scope, normalizedChannel);
            return ValueTask.FromResult(active);
        }
    }

    /// <inheritdoc />
    public async ValueTask<AnnouncementEnqueueResult> EnqueueAsync(
        AnnouncementEnqueueRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.PlatformId);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.ChannelId);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.EventCategory);
        cancellationToken.ThrowIfCancellationRequested();

        DateTimeOffset now = this._timeProvider.GetUtcNow();
        Guid itemId = Guid.CreateVersion7();
        List<DispatchWorkItem> toDispatch = [];
        List<OutboundChatMessage> independentChats = [];
        AnnouncementEnqueueResult result;

        lock (this._lock)
        {
            result = this.EnqueueLocked(request, itemId, now, toDispatch, independentChats);
        }

        await this.ExecuteDispatchesAsync(toDispatch, independentChats, cancellationToken).ConfigureAwait(false);
        await this.PublishQueueUpdatedAsync(request.WorkspaceId, now, cancellationToken).ConfigureAwait(false);
        return result;
    }

    /// <inheritdoc />
    public ValueTask<IReadOnlyList<AnnouncementQueueItem>> GetItemsAsync(
        Guid workspaceId,
        AnnouncementItemStatus? status = null,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        lock (this._lock)
        {
            if (!this._workspaces.TryGetValue(workspaceId, out WorkspaceQueueState? state))
            {
                return ValueTask.FromResult<IReadOnlyList<AnnouncementQueueItem>>([]);
            }

            IReadOnlyList<AnnouncementQueueItem> items = status is null
                ? [.. state.Items.Select(static x => x.ToSnapshot())]
                : [.. state.Items.Where(x => x.Status == status.Value).Select(static x => x.ToSnapshot())];

            return ValueTask.FromResult(items);
        }
    }

    /// <inheritdoc />
    public async ValueTask ConfigureWorkspacePolicyAsync(
        AnnouncementQueuePolicy policy,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(policy);
        cancellationToken.ThrowIfCancellationRequested();

        DateTimeOffset now = this._timeProvider.GetUtcNow();

        lock (this._lock)
        {
            WorkspaceQueueState state = this.GetOrCreateWorkspaceLocked(policy.WorkspaceId);
            state.Policy = policy;
        }

        await this.PublishQueueUpdatedAsync(policy.WorkspaceId, now, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public ValueTask<AnnouncementQueuePolicy> GetWorkspacePolicyAsync(
        Guid workspaceId,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        lock (this._lock)
        {
            return ValueTask.FromResult(
                this._workspaces.TryGetValue(workspaceId, out WorkspaceQueueState? state)
                    ? state.Policy
                    : new AnnouncementQueuePolicy(workspaceId));
        }
    }

    /// <inheritdoc />
    public async ValueTask NotifyStreamOnlineAsync(
        Guid workspaceId,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        DateTimeOffset now = this._timeProvider.GetUtcNow();

        lock (this._lock)
        {
            WorkspaceQueueState state = this.GetOrCreateWorkspaceLocked(workspaceId);
            state.IsOffline = false;
            state.OfflineGraceExpiresAtUtc = null;

            foreach (MutableQueueItem item in state.Items)
            {
                if (item.Status is AnnouncementItemStatus.Queued
                    or AnnouncementItemStatus.PendingReview
                    or AnnouncementItemStatus.HeldForModeration)
                {
                    item.OfflineGraceExpiresAtUtc = null;
                }
            }
        }

        await this.PublishQueueUpdatedAsync(workspaceId, now, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async ValueTask NotifyStreamOfflineAsync(
        Guid workspaceId,
        int postStreamGracePeriodMinutes = 30,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        DateTimeOffset now = this._timeProvider.GetUtcNow();
        DateTimeOffset graceEnd = now + TimeSpan.FromMinutes(Math.Max(0, postStreamGracePeriodMinutes));

        lock (this._lock)
        {
            WorkspaceQueueState state = this.GetOrCreateWorkspaceLocked(workspaceId);
            state.IsOffline = true;
            state.OfflineGraceExpiresAtUtc = graceEnd;

            foreach (MutableQueueItem item in state.Items)
            {
                if (item.Status == AnnouncementItemStatus.HeldForModeration)
                {
                    item.OfflineGraceExpiresAtUtc = graceEnd;
                    continue;
                }

                if (item.Status is not (AnnouncementItemStatus.Queued or AnnouncementItemStatus.PendingReview))
                {
                    continue;
                }

                if (state.Policy.StreamOfflinePolicy == StreamOfflinePolicy.AutoDiscardImmediately)
                {
                    item.Status = AnnouncementItemStatus.Dropped;
                }
                else if (state.Policy.StreamOfflinePolicy == StreamOfflinePolicy.ExpireAfterPostStreamGrace
                    && !item.KeepAcrossStreams)
                {
                    item.OfflineGraceExpiresAtUtc = graceEnd;
                }
            }

            PruneTerminalHistoryLocked(state);
        }

        await this.PublishQueueUpdatedAsync(workspaceId, now, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async ValueTask<int> ProcessDueItemsAsync(
        Guid? workspaceId = null,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        DateTimeOffset now = this._timeProvider.GetUtcNow();
        HashSet<Guid> processedItemIds = [];
        HashSet<Guid> updatedWorkspaces = [];
        List<DispatchWorkItem> toDispatch = [];
        List<OutboundChatMessage> independentChats = [];

        lock (this._lock)
        {
            IEnumerable<WorkspaceQueueState> targets = workspaceId is not null
                ? (this._workspaces.TryGetValue(workspaceId.Value, out WorkspaceQueueState? single) ? [single] : [])
                : [.. this._workspaces.Values];

            foreach (WorkspaceQueueState state in targets)
            {
                foreach (Guid transitionedId in ApplyExpirationsAndAutoApprovalsLocked(state, now, independentChats))
                {
                    _ = processedItemIds.Add(transitionedId);
                    _ = updatedWorkspaces.Add(state.WorkspaceId);
                }

                this.CollectEligibleQueuedItemsLocked(state, now, toDispatch, independentChats);
                foreach (DispatchWorkItem dispatched in toDispatch)
                {
                    if (dispatched.WorkspaceId == state.WorkspaceId)
                    {
                        _ = processedItemIds.Add(dispatched.ItemId);
                        _ = updatedWorkspaces.Add(state.WorkspaceId);
                    }
                }

                PruneTerminalHistoryLocked(state);
            }
        }

        await this.ExecuteDispatchesAsync(toDispatch, independentChats, cancellationToken).ConfigureAwait(false);

        foreach (Guid updatedWorkspaceId in updatedWorkspaces)
        {
            await this.PublishQueueUpdatedAsync(updatedWorkspaceId, now, cancellationToken).ConfigureAwait(false);
        }

        return processedItemIds.Count;
    }

    /// <inheritdoc />
    public async ValueTask<bool> ApproveItemAsync(
        Guid workspaceId,
        Guid itemId,
        bool stripViewerMessage = false,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        DateTimeOffset now = this._timeProvider.GetUtcNow();
        List<DispatchWorkItem> toDispatch = [];
        List<OutboundChatMessage> independentChats = [];
        bool approved = false;

        lock (this._lock)
        {
            if (!this._workspaces.TryGetValue(workspaceId, out WorkspaceQueueState? state))
            {
                return false;
            }

            MutableQueueItem? item = state.Items.FirstOrDefault(x => x.ItemId == itemId);
            if (item is null || item.Status is not (AnnouncementItemStatus.PendingReview or AnnouncementItemStatus.HeldForModeration))
            {
                return false;
            }

            if (stripViewerMessage)
            {
                StripViewerMessageText(item);
            }

            item.IsModerationHeld = false;
            item.ModerationExpiresAtUtc = null;
            item.ReviewExpiresAtUtc = null;
            item.Status = AnnouncementItemStatus.Queued;

            TryEnqueueIndependentChatLocked(item, independentChats);

            bool isFollow = string.Equals(item.EventCategory, "follow", StringComparison.OrdinalIgnoreCase);
            AnnouncementHoldScope scope = isFollow ? AnnouncementHoldScope.FollowAlerts : AnnouncementHoldScope.All;
            QueuePauseReason holds = this.GetActiveHoldReasonsLocked(
                item.WorkspaceId,
                scope,
                NormalizeChannelName(item.ChannelName ?? item.ChannelId));

            if (holds == QueuePauseReason.None)
            {
                item.Status = AnnouncementItemStatus.Completed;
                item.DispatchedAtUtc = now;
                RecordCurrentPlayingItemLocked(state, item, now);
                toDispatch.Add(CreateDispatchWorkItem(item, includeCoupledChat: item.ChatSyncMode == AnnouncementChatSyncMode.Coupled));
            }

            PruneTerminalHistoryLocked(state);
            approved = true;
        }

        await this.ExecuteDispatchesAsync(toDispatch, independentChats, cancellationToken).ConfigureAwait(false);

        if (approved)
        {
            await this.PublishQueueUpdatedAsync(workspaceId, now, cancellationToken).ConfigureAwait(false);
        }

        return approved;
    }

    /// <inheritdoc />
    public async ValueTask<bool> RejectItemAsync(
        Guid workspaceId,
        Guid itemId,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        DateTimeOffset now = this._timeProvider.GetUtcNow();
        bool rejected = false;

        lock (this._lock)
        {
            if (!this._workspaces.TryGetValue(workspaceId, out WorkspaceQueueState? state))
            {
                return false;
            }

            MutableQueueItem? item = state.Items.FirstOrDefault(x => x.ItemId == itemId);
            if (item is null || item.Status is not (AnnouncementItemStatus.PendingReview
                or AnnouncementItemStatus.HeldForModeration
                or AnnouncementItemStatus.Queued))
            {
                return false;
            }

            item.Status = AnnouncementItemStatus.Rejected;
            PruneTerminalHistoryLocked(state);
            rejected = true;
        }

        if (rejected)
        {
            await this.PublishQueueUpdatedAsync(workspaceId, now, cancellationToken).ConfigureAwait(false);
        }

        return rejected;
    }

    /// <inheritdoc />
    public ValueTask<bool> IsTtsMutedAsync(
        Guid workspaceId,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        lock (this._lock)
        {
            return ValueTask.FromResult(this._workspaces.TryGetValue(workspaceId, out WorkspaceQueueState? state) && state.IsTtsMuted);
        }
    }

    /// <inheritdoc />
    public async ValueTask SetTtsMutedAsync(
        Guid workspaceId,
        bool isMuted,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        DateTimeOffset now = this._timeProvider.GetUtcNow();
        bool changed = false;

        lock (this._lock)
        {
            WorkspaceQueueState state = this.GetOrCreateWorkspaceLocked(workspaceId);
            if (state.IsTtsMuted != isMuted)
            {
                state.IsTtsMuted = isMuted;
                changed = true;
            }
        }

        if (changed)
        {
            await this.PublishQueueUpdatedAsync(workspaceId, now, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public async ValueTask<bool> SkipCurrentAsync(
        Guid workspaceId,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        DateTimeOffset now = this._timeProvider.GetUtcNow();
        bool skipped = false;

        lock (this._lock)
        {
            if (!this._workspaces.TryGetValue(workspaceId, out WorkspaceQueueState? state))
            {
                return false;
            }

            MutableQueueItem? playingItem = state.Items.FirstOrDefault(static x => x.Status == AnnouncementItemStatus.Playing);
            if (playingItem is not null)
            {
                playingItem.Status = AnnouncementItemStatus.Completed;
                playingItem.DispatchedAtUtc ??= now;
                state.CurrentPlayingItemId = null;
                state.CurrentPlayingExpiresAtUtc = null;
                PruneTerminalHistoryLocked(state);
                skipped = true;
            }
            else if (state.CurrentPlayingItemId is not null)
            {
                bool isStillActive = state.CurrentPlayingExpiresAtUtc is null || now < state.CurrentPlayingExpiresAtUtc.Value;
                state.CurrentPlayingItemId = null;
                state.CurrentPlayingExpiresAtUtc = null;
                skipped = isStillActive;
            }
        }

        if (skipped)
        {
            await this.PublishQueueUpdatedAsync(workspaceId, now, cancellationToken).ConfigureAwait(false);
        }

        return skipped;
    }

    /// <inheritdoc />
    public async ValueTask<int> ClearQueuedAsync(
        Guid workspaceId,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        DateTimeOffset now = this._timeProvider.GetUtcNow();
        int clearedCount = 0;

        lock (this._lock)
        {
            if (!this._workspaces.TryGetValue(workspaceId, out WorkspaceQueueState? state))
            {
                return 0;
            }

            foreach (MutableQueueItem item in state.Items)
            {
                if (item.Status == AnnouncementItemStatus.Queued)
                {
                    item.Status = AnnouncementItemStatus.Dropped;
                    clearedCount++;
                }
            }

            if (clearedCount > 0)
            {
                PruneTerminalHistoryLocked(state);
            }
        }

        if (clearedCount > 0)
        {
            await this.PublishQueueUpdatedAsync(workspaceId, now, cancellationToken).ConfigureAwait(false);
        }

        return clearedCount;
    }

    /// <inheritdoc />
    public async ValueTask<bool> ReorderItemAsync(
        Guid workspaceId,
        Guid itemId,
        int newIndex,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        DateTimeOffset now = this._timeProvider.GetUtcNow();
        bool changed = false;

        lock (this._lock)
        {
            if (!this._workspaces.TryGetValue(workspaceId, out WorkspaceQueueState? state))
            {
                return false;
            }

            List<int> queuedSlots = [];
            List<MutableQueueItem> queuedItems = [];
            int currentQueuedIndex = -1;

            for (int i = 0; i < state.Items.Count; i++)
            {
                MutableQueueItem candidate = state.Items[i];
                if (candidate.Status == AnnouncementItemStatus.Queued)
                {
                    if (candidate.ItemId == itemId)
                    {
                        currentQueuedIndex = queuedItems.Count;
                    }

                    queuedSlots.Add(i);
                    queuedItems.Add(candidate);
                }
            }

            if (currentQueuedIndex < 0)
            {
                return false;
            }

            int targetIndex = Math.Clamp(newIndex, 0, queuedItems.Count - 1);
            if (targetIndex != currentQueuedIndex)
            {
                MutableQueueItem targetItem = queuedItems[currentQueuedIndex];
                queuedItems.RemoveAt(currentQueuedIndex);
                queuedItems.Insert(targetIndex, targetItem);

                for (int i = 0; i < queuedSlots.Count; i++)
                {
                    state.Items[queuedSlots[i]] = queuedItems[i];
                }

                changed = true;
            }
        }

        if (changed)
        {
            await this.PublishQueueUpdatedAsync(workspaceId, now, cancellationToken).ConfigureAwait(false);
        }

        return true;
    }

    /// <inheritdoc />
    public async ValueTask<bool> PlayNextNowAsync(
        Guid workspaceId,
        Guid itemId,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        DateTimeOffset now = this._timeProvider.GetUtcNow();
        List<DispatchWorkItem> toDispatch = [];
        List<OutboundChatMessage> independentChats = [];

        lock (this._lock)
        {
            if (!this._workspaces.TryGetValue(workspaceId, out WorkspaceQueueState? state))
            {
                return false;
            }

            MutableQueueItem? item = state.Items.FirstOrDefault(x => x.ItemId == itemId);
            if (item is null || item.Status is not (AnnouncementItemStatus.Queued or AnnouncementItemStatus.PendingReview))
            {
                return false;
            }

            item.ReviewExpiresAtUtc = null;
            item.Status = AnnouncementItemStatus.Completed;
            item.DispatchedAtUtc = now;
            RecordCurrentPlayingItemLocked(state, item, now);
            TryEnqueueIndependentChatLocked(item, independentChats);
            toDispatch.Add(CreateDispatchWorkItem(item, includeCoupledChat: item.ChatSyncMode == AnnouncementChatSyncMode.Coupled));
            PruneTerminalHistoryLocked(state);
        }

        await this.ExecuteDispatchesAsync(toDispatch, independentChats, cancellationToken).ConfigureAwait(false);
        await this.PublishQueueUpdatedAsync(workspaceId, now, cancellationToken).ConfigureAwait(false);
        return true;
    }

    /// <inheritdoc />
    public async ValueTask<bool> ReplayItemAsync(
        Guid workspaceId,
        Guid itemId,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        DateTimeOffset now = this._timeProvider.GetUtcNow();
        List<DispatchWorkItem> toDispatch = [];

        lock (this._lock)
        {
            if (!this._workspaces.TryGetValue(workspaceId, out WorkspaceQueueState? state))
            {
                return false;
            }

            MutableQueueItem? item = state.Items.FirstOrDefault(x => x.ItemId == itemId);
            if (item is null || item.Status != AnnouncementItemStatus.Completed)
            {
                return false;
            }

            item.DispatchedAtUtc = now;
            RecordCurrentPlayingItemLocked(state, item, now);
            toDispatch.Add(CreateDispatchWorkItem(item, includeCoupledChat: item.ChatSyncMode == AnnouncementChatSyncMode.Coupled));
        }

        await this.ExecuteDispatchesAsync(toDispatch, [], cancellationToken).ConfigureAwait(false);
        await this.PublishQueueUpdatedAsync(workspaceId, now, cancellationToken).ConfigureAwait(false);
        return true;
    }

    /// <summary>
    /// Evaluates and enqueues a new announcement item while holding <see cref="_lock"/>.
    /// </summary>
    /// <param name="request">The enqueue request.</param>
    /// <param name="itemId">The generated queue item identifier.</param>
    /// <param name="now">The current UTC timestamp.</param>
    /// <param name="toDispatch">Collector for overlay/coupled-chat dispatch work items.</param>
    /// <param name="independentChats">Collector for independent outbound chat announcements.</param>
    /// <returns>The resulting <see cref="AnnouncementEnqueueResult"/>.</returns>
    private AnnouncementEnqueueResult EnqueueLocked(
        AnnouncementEnqueueRequest request,
        Guid itemId,
        DateTimeOffset now,
        List<DispatchWorkItem> toDispatch,
        List<OutboundChatMessage> independentChats)
    {
        WorkspaceQueueState state = this.GetOrCreateWorkspaceLocked(request.WorkspaceId);
        _ = ApplyExpirationsAndAutoApprovalsLocked(state, now, independentChats);

        AnnouncementChatSyncMode syncMode = request.ChatSyncMode ?? state.Policy.DefaultChatSyncMode;
        bool isFollow = string.Equals(request.EventCategory, "follow", StringComparison.OrdinalIgnoreCase);
        string channelForHold = NormalizeChannelName(request.ChannelName ?? request.ChannelId);

        if (request.IsModerationHeld)
        {
            QueuePauseReason followHolds = this.GetActiveHoldReasonsLocked(
                request.WorkspaceId,
                AnnouncementHoldScope.FollowAlerts,
                channelForHold);

            if (isFollow && (followHolds & QueuePauseReason.BurstShield) != 0)
            {
                MutableQueueItem dropped = CreateMutableItem(
                    itemId,
                    request,
                    AnnouncementItemStatus.Dropped,
                    syncMode,
                    keepAcrossStreams: false,
                    enqueuedAtUtc: now);
                state.Items.Add(dropped);
                PruneTerminalHistoryLocked(state);

                return new AnnouncementEnqueueResult(
                    itemId,
                    AnnouncementItemStatus.Dropped,
                    WasDropped: true,
                    DispatchedImmediately: false,
                    DropReason: "Follow alert failed moderation while BurstShield is active.",
                    Item: dropped.ToSnapshot());
            }

            int currentHeldCount = state.Items.Count(static x => x.Status == AnnouncementItemStatus.HeldForModeration);
            if (currentHeldCount >= Math.Max(1, state.Policy.MaxModerationHeldItemsPerWorkspace))
            {
                MutableQueueItem dropped = CreateMutableItem(
                    itemId,
                    request,
                    AnnouncementItemStatus.Dropped,
                    syncMode,
                    keepAcrossStreams: false,
                    enqueuedAtUtc: now);
                state.Items.Add(dropped);
                PruneTerminalHistoryLocked(state);

                return new AnnouncementEnqueueResult(
                    itemId,
                    AnnouncementItemStatus.Dropped,
                    WasDropped: true,
                    DispatchedImmediately: false,
                    DropReason: "Moderation hold queue capacity reached.",
                    Item: dropped.ToSnapshot());
            }

            int ttlSeconds = Math.Max(1, state.Policy.ModerationHoldTtlSeconds);
            DateTimeOffset moderationExpiresAt = now + TimeSpan.FromSeconds(ttlSeconds);
            DateTimeOffset? offlineGraceExpiresAt = state.IsOffline ? state.OfflineGraceExpiresAtUtc : null;

            MutableQueueItem heldItem = CreateMutableItem(
                itemId,
                request,
                AnnouncementItemStatus.HeldForModeration,
                syncMode,
                keepAcrossStreams: false,
                enqueuedAtUtc: now);
            heldItem.ModerationExpiresAtUtc = moderationExpiresAt;
            heldItem.OfflineGraceExpiresAtUtc = offlineGraceExpiresAt;

            if (offlineGraceExpiresAt is not null && now >= offlineGraceExpiresAt.Value)
            {
                heldItem.Status = AnnouncementItemStatus.Expired;
            }

            state.Items.Add(heldItem);
            PruneTerminalHistoryLocked(state);

            return new AnnouncementEnqueueResult(
                itemId,
                heldItem.Status,
                WasDropped: false,
                DispatchedImmediately: false,
                Item: heldItem.ToSnapshot());
        }

        if (state.IsOffline && state.Policy.StreamOfflinePolicy == StreamOfflinePolicy.AutoDiscardImmediately)
        {
            MutableQueueItem discarded = CreateMutableItem(
                itemId,
                request,
                AnnouncementItemStatus.Dropped,
                syncMode,
                keepAcrossStreams: false,
                enqueuedAtUtc: now);
            state.Items.Add(discarded);
            PruneTerminalHistoryLocked(state);

            return new AnnouncementEnqueueResult(
                itemId,
                AnnouncementItemStatus.Dropped,
                WasDropped: true,
                DispatchedImmediately: false,
                DropReason: "Stream is offline with AutoDiscardImmediately policy.",
                Item: discarded.ToSnapshot());
        }

        int maxCleanItems = Math.Max(1, state.Policy.MaxQueuedItemsPerWorkspace);
        int activeCleanCount = state.Items.Count(static x => x.Status is AnnouncementItemStatus.Queued or AnnouncementItemStatus.PendingReview);
        if (activeCleanCount >= maxCleanItems)
        {
            MutableQueueItem? oldestQueued = state.Items.FirstOrDefault(static x => x.Status == AnnouncementItemStatus.Queued);
            if (oldestQueued is not null)
            {
                oldestQueued.Status = AnnouncementItemStatus.Dropped;
            }
            else
            {
                MutableQueueItem dropped = CreateMutableItem(
                    itemId,
                    request,
                    AnnouncementItemStatus.Dropped,
                    syncMode,
                    keepAcrossStreams: false,
                    enqueuedAtUtc: now);
                state.Items.Add(dropped);
                PruneTerminalHistoryLocked(state);

                return new AnnouncementEnqueueResult(
                    itemId,
                    AnnouncementItemStatus.Dropped,
                    WasDropped: true,
                    DispatchedImmediately: false,
                    DropReason: "Announcement queue capacity reached.",
                    Item: dropped.ToSnapshot());
            }
        }

        bool effectiveKeepAcrossStreams = request.KeepAcrossStreams
            || state.Policy.StreamOfflinePolicy == StreamOfflinePolicy.KeepAcrossStreams;
        DateTimeOffset? cleanOfflineGrace = !effectiveKeepAcrossStreams && state.IsOffline
            ? state.OfflineGraceExpiresAtUtc
            : null;

        bool requiresPreAirReview = state.Policy.PreAirReviewEnabled
            && state.Policy.PreAirReviewDelaySeconds > 0
            && MatchesPreAirReviewCategory(state.Policy.PreAirReviewCategories, request.EventCategory);

        if (requiresPreAirReview)
        {
            MutableQueueItem pendingItem = CreateMutableItem(
                itemId,
                request,
                AnnouncementItemStatus.PendingReview,
                syncMode,
                effectiveKeepAcrossStreams,
                now);
            pendingItem.ReviewExpiresAtUtc = now + TimeSpan.FromSeconds(state.Policy.PreAirReviewDelaySeconds);
            pendingItem.OfflineGraceExpiresAtUtc = cleanOfflineGrace;
            state.Items.Add(pendingItem);
            PruneTerminalHistoryLocked(state);

            return new AnnouncementEnqueueResult(
                itemId,
                AnnouncementItemStatus.PendingReview,
                WasDropped: false,
                DispatchedImmediately: false,
                Item: pendingItem.ToSnapshot());
        }

        MutableQueueItem queuedItem = CreateMutableItem(
            itemId,
            request,
            AnnouncementItemStatus.Queued,
            syncMode,
            effectiveKeepAcrossStreams,
            now);
        queuedItem.OfflineGraceExpiresAtUtc = cleanOfflineGrace;
        state.Items.Add(queuedItem);

        TryEnqueueIndependentChatLocked(queuedItem, independentChats);

        AnnouncementHoldScope holdScope = isFollow ? AnnouncementHoldScope.FollowAlerts : AnnouncementHoldScope.All;
        QueuePauseReason activeHolds = this.GetActiveHoldReasonsLocked(request.WorkspaceId, holdScope, channelForHold);

        bool dispatchedImmediately = false;
        if (activeHolds == QueuePauseReason.None)
        {
            queuedItem.Status = AnnouncementItemStatus.Completed;
            queuedItem.DispatchedAtUtc = now;
            RecordCurrentPlayingItemLocked(state, queuedItem, now);
            toDispatch.Add(CreateDispatchWorkItem(queuedItem, includeCoupledChat: syncMode == AnnouncementChatSyncMode.Coupled));
            dispatchedImmediately = true;
        }

        PruneTerminalHistoryLocked(state);

        return new AnnouncementEnqueueResult(
            itemId,
            queuedItem.Status,
            WasDropped: false,
            DispatchedImmediately: dispatchedImmediately,
            Item: queuedItem.ToSnapshot());
    }

    /// <summary>
    /// Records the most recently dispatched item and its estimated playback window while holding <see cref="_lock"/>.
    /// </summary>
    /// <param name="state">The workspace queue state.</param>
    /// <param name="item">The dispatched item.</param>
    /// <param name="now">The dispatch UTC timestamp.</param>
    private static void RecordCurrentPlayingItemLocked(
        WorkspaceQueueState state,
        MutableQueueItem item,
        DateTimeOffset now)
    {
        state.CurrentPlayingItemId = item.ItemId;
        state.CurrentPlayingExpiresAtUtc = now + TimeSpan.FromSeconds(Math.Max(0d, item.OverlayDurationSeconds));
    }

    /// <summary>
    /// Publishes an <see cref="AnnouncementQueueUpdatedEvent"/> when an <see cref="IEventBus"/> is configured.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="updatedAtUtc">The UTC timestamp of the mutation.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous publish operation.</returns>
    private ValueTask PublishQueueUpdatedAsync(
        Guid workspaceId,
        DateTimeOffset updatedAtUtc,
        CancellationToken cancellationToken) =>
        this._eventBus is null
            ? ValueTask.CompletedTask
            : this._eventBus.PublishAsync(new AnnouncementQueueUpdatedEvent(workspaceId, updatedAtUtc), cancellationToken);

    /// <summary>
    /// Gets or creates the mutable queue state for <paramref name="workspaceId"/> while holding <see cref="_lock"/>.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <returns>The <see cref="WorkspaceQueueState"/> instance.</returns>
    private WorkspaceQueueState GetOrCreateWorkspaceLocked(Guid workspaceId)
    {
        if (!this._workspaces.TryGetValue(workspaceId, out WorkspaceQueueState? state))
        {
            state = new WorkspaceQueueState(workspaceId, new AnnouncementQueuePolicy(workspaceId));
            this._workspaces[workspaceId] = state;
        }

        return state;
    }

    /// <summary>
    /// Resolves active hold flags for a workspace, scope, and normalized channel name while holding <see cref="_lock"/>.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="scope">The announcement hold scope.</param>
    /// <param name="normalizedChannel">The normalized channel name.</param>
    /// <returns>The combined <see cref="QueuePauseReason"/> flags.</returns>
    private QueuePauseReason GetActiveHoldReasonsLocked(
        Guid workspaceId,
        AnnouncementHoldScope scope,
        string normalizedChannel)
    {
        QueuePauseReason active = this._holds.GetValueOrDefault(new(workspaceId, AnnouncementHoldScope.All, string.Empty));

        if (normalizedChannel.Length > 0)
        {
            active |= this._holds.GetValueOrDefault(new(workspaceId, AnnouncementHoldScope.All, normalizedChannel));
            active |= this._holds.GetValueOrDefault(new(workspaceId, AnnouncementHoldScope.Channel, normalizedChannel));
        }

        if (scope != AnnouncementHoldScope.All)
        {
            active |= this._holds.GetValueOrDefault(new(workspaceId, scope, string.Empty));

            if (normalizedChannel.Length > 0)
            {
                active |= this._holds.GetValueOrDefault(new(workspaceId, scope, normalizedChannel));
            }
        }

        return active;
    }

    /// <summary>
    /// Applies moderation TTL expiration, offline grace expiration, and pre-air review auto-approval while holding <see cref="_lock"/>.
    /// </summary>
    /// <param name="state">The workspace queue state.</param>
    /// <param name="now">The current UTC timestamp.</param>
    /// <param name="independentChats">Collector for independent chat messages triggered when pre-air review items auto-approve.</param>
    /// <returns>The identifiers of items whose status transitioned during this pass.</returns>
    private static List<Guid> ApplyExpirationsAndAutoApprovalsLocked(
        WorkspaceQueueState state,
        DateTimeOffset now,
        List<OutboundChatMessage> independentChats)
    {
        List<Guid> transitioned = [];

        foreach (MutableQueueItem item in state.Items)
        {
            if (item.Status == AnnouncementItemStatus.HeldForModeration)
            {
                DateTimeOffset modExpiry = item.ModerationExpiresAtUtc ?? DateTimeOffset.MaxValue;
                DateTimeOffset graceExpiry = item.OfflineGraceExpiresAtUtc ?? DateTimeOffset.MaxValue;
                DateTimeOffset effectiveExpiry = modExpiry <= graceExpiry ? modExpiry : graceExpiry;

                if (now >= effectiveExpiry)
                {
                    item.Status = AnnouncementItemStatus.Expired;
                    transitioned.Add(item.ItemId);
                }

                continue;
            }

            if (item.Status is AnnouncementItemStatus.Queued or AnnouncementItemStatus.PendingReview)
            {
                if (!item.KeepAcrossStreams
                    && item.OfflineGraceExpiresAtUtc is not null
                    && now >= item.OfflineGraceExpiresAtUtc.Value)
                {
                    item.Status = AnnouncementItemStatus.Expired;
                    transitioned.Add(item.ItemId);
                    continue;
                }

                if (item.Status == AnnouncementItemStatus.PendingReview
                    && item.ReviewExpiresAtUtc is not null
                    && now >= item.ReviewExpiresAtUtc.Value)
                {
                    item.Status = AnnouncementItemStatus.Queued;
                    item.ReviewExpiresAtUtc = null;
                    TryEnqueueIndependentChatLocked(item, independentChats);
                    transitioned.Add(item.ItemId);
                }
            }
        }

        return transitioned;
    }

    /// <summary>
    /// Collects unheld <see cref="AnnouncementItemStatus.Queued"/> items for dispatch and marks them completed while holding <see cref="_lock"/>.
    /// </summary>
    /// <param name="state">The workspace queue state.</param>
    /// <param name="now">The current UTC timestamp.</param>
    /// <param name="toDispatch">The list populated with overlay/coupled-chat dispatch payloads.</param>
    /// <param name="independentChats">The list populated with any unsent independent chat messages.</param>
    private void CollectEligibleQueuedItemsLocked(
        WorkspaceQueueState state,
        DateTimeOffset now,
        List<DispatchWorkItem> toDispatch,
        List<OutboundChatMessage> independentChats)
    {
        foreach (MutableQueueItem item in state.Items)
        {
            if (item.Status != AnnouncementItemStatus.Queued)
            {
                continue;
            }

            TryEnqueueIndependentChatLocked(item, independentChats);

            bool isFollow = string.Equals(item.EventCategory, "follow", StringComparison.OrdinalIgnoreCase);
            AnnouncementHoldScope scope = isFollow ? AnnouncementHoldScope.FollowAlerts : AnnouncementHoldScope.All;
            QueuePauseReason holds = this.GetActiveHoldReasonsLocked(
                item.WorkspaceId,
                scope,
                NormalizeChannelName(item.ChannelName ?? item.ChannelId));

            if (holds != QueuePauseReason.None)
            {
                continue;
            }

            item.Status = AnnouncementItemStatus.Completed;
            item.DispatchedAtUtc = now;
            RecordCurrentPlayingItemLocked(state, item, now);
            toDispatch.Add(CreateDispatchWorkItem(item, includeCoupledChat: item.ChatSyncMode == AnnouncementChatSyncMode.Coupled));
        }
    }

    /// <summary>
    /// Dispatches overlay alerts and outbound chat messages outside <see cref="_lock"/>.
    /// </summary>
    /// <param name="toDispatch">The coupled/overlay items to dispatch.</param>
    /// <param name="independentChats">The independent channel chat messages to dispatch.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous dispatches.</returns>
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Dispatch failures are logged and isolated so one failing sink does not break queue progression.")]
    private async ValueTask ExecuteDispatchesAsync(
        List<DispatchWorkItem> toDispatch,
        List<OutboundChatMessage> independentChats,
        CancellationToken cancellationToken)
    {
        if (this._outboundChatDispatcher is not null)
        {
            foreach (OutboundChatMessage chatMessage in independentChats)
            {
                try
                {
                    await this._outboundChatDispatcher.EnqueueAsync(chatMessage, cancellationToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    LogDispatchError(this._logger, chatMessage.WorkspaceId, ex);
                }
            }
        }

        foreach (DispatchWorkItem workItem in toDispatch)
        {
            if (this._overlayDispatcher is not null)
            {
                try
                {
                    if (!string.IsNullOrWhiteSpace(workItem.OverlayFile))
                    {
                        await this._overlayDispatcher.DispatchAlertAsync(
                            workItem.WorkspaceId,
                            workItem.OverlayFile,
                            workItem.OverlayDurationSeconds,
                            workItem.OverlayVolume,
                            workItem.OverlayCss,
                            workItem.OverlayMessage,
                            cancellationToken).ConfigureAwait(false);
                    }
                    else if (!string.IsNullOrWhiteSpace(workItem.OverlayMessage))
                    {
                        await this._overlayDispatcher.DispatchAlertTextAsync(
                            workItem.WorkspaceId,
                            workItem.OverlayMessage,
                            workItem.OverlayDurationSeconds,
                            workItem.OverlayCss,
                            cancellationToken).ConfigureAwait(false);
                    }
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    LogDispatchError(this._logger, workItem.WorkspaceId, ex);
                }
            }

            if (workItem.CoupledChatMessage is not null && this._outboundChatDispatcher is not null)
            {
                try
                {
                    await this._outboundChatDispatcher.EnqueueAsync(workItem.CoupledChatMessage, cancellationToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    LogDispatchError(this._logger, workItem.WorkspaceId, ex);
                }
            }
        }
    }

    /// <summary>
    /// Enqueues an independent channel chat message once when <see cref="AnnouncementChatSyncMode.Independent"/> applies.
    /// </summary>
    /// <param name="item">The queue item.</param>
    /// <param name="independentChats">Collector for outbound independent chat messages.</param>
    private static void TryEnqueueIndependentChatLocked(
        MutableQueueItem item,
        List<OutboundChatMessage> independentChats)
    {
        if (item.ChatSyncMode != AnnouncementChatSyncMode.Independent
            || item.IndependentChatDispatched
            || string.IsNullOrWhiteSpace(item.ChatMessageText))
        {
            return;
        }

        string targetChannel = string.IsNullOrWhiteSpace(item.IndependentChatChannelId)
            ? item.ChannelId
            : item.IndependentChatChannelId;

        independentChats.Add(new OutboundChatMessage(
            item.WorkspaceId,
            item.PlatformId,
            targetChannel,
            item.ChatMessageText,
            OutboundChatPriority.EventAnnouncement,
            Source: OutboundChatMessageSource.EventAnnouncement));
        item.IndependentChatDispatched = true;
    }

    /// <summary>
    /// Creates an immutable dispatch work item from a queued announcement item.
    /// </summary>
    /// <param name="item">The queued announcement item.</param>
    /// <param name="includeCoupledChat">Whether to include the coupled chat message.</param>
    /// <returns>A <see cref="DispatchWorkItem"/>.</returns>
    private static DispatchWorkItem CreateDispatchWorkItem(MutableQueueItem item, bool includeCoupledChat)
    {
        OutboundChatMessage? coupledChat = includeCoupledChat && !string.IsNullOrWhiteSpace(item.ChatMessageText)
            ? new OutboundChatMessage(
                item.WorkspaceId,
                item.PlatformId,
                item.ChannelId,
                item.ChatMessageText,
                OutboundChatPriority.EventAnnouncement,
                Source: OutboundChatMessageSource.EventAnnouncement)
            : null;

        return new DispatchWorkItem(
            item.ItemId,
            item.WorkspaceId,
            item.OverlayFile,
            item.OverlayMessage,
            item.OverlayDurationSeconds,
            item.OverlayVolume,
            item.OverlayCss,
            coupledChat);
    }

    /// <summary>
    /// Creates a mutable queue item from an enqueue request.
    /// </summary>
    /// <param name="itemId">The generated item identifier.</param>
    /// <param name="request">The enqueue request.</param>
    /// <param name="status">The initial status.</param>
    /// <param name="syncMode">The resolved chat synchronization mode.</param>
    /// <param name="keepAcrossStreams">Whether the item survives across streams.</param>
    /// <param name="enqueuedAtUtc">The enqueue UTC timestamp.</param>
    /// <returns>A new <see cref="MutableQueueItem"/>.</returns>
    private static MutableQueueItem CreateMutableItem(
        Guid itemId,
        AnnouncementEnqueueRequest request,
        AnnouncementItemStatus status,
        AnnouncementChatSyncMode syncMode,
        bool keepAcrossStreams,
        DateTimeOffset enqueuedAtUtc) =>
        new()
        {
            ItemId = itemId,
            WorkspaceId = request.WorkspaceId,
            PlatformId = request.PlatformId,
            ChannelId = request.ChannelId,
            ChannelName = request.ChannelName,
            EventCategory = request.EventCategory,
            Status = status,
            ChatSyncMode = syncMode,
            IndependentChatChannelId = request.IndependentChatChannelId,
            ActorUserId = request.ActorUserId,
            ActorDisplayName = request.ActorDisplayName,
            ViewerMessageText = request.ViewerMessageText,
            OverlayMessage = request.OverlayMessage,
            OverlayFile = request.OverlayFile,
            OverlayDurationSeconds = request.OverlayDurationSeconds,
            OverlayVolume = request.OverlayVolume,
            OverlayCss = request.OverlayCss,
            ChatMessageText = request.ChatMessageText,
            IsModerationHeld = request.IsModerationHeld,
            ModerationHoldReason = request.ModerationHoldReason,
            MatchedModerationRule = request.MatchedModerationRule,
            KeepAcrossStreams = keepAcrossStreams,
            EnqueuedAtUtc = enqueuedAtUtc,
            Metadata = request.Metadata,
        };

    /// <summary>
    /// Strips viewer-supplied message text from a moderation-held or pending-review item upon explicit approval.
    /// </summary>
    /// <param name="item">The mutable queue item to sanitize.</param>
    private static void StripViewerMessageText(MutableQueueItem item)
    {
        string? rawViewerMessage = item.ViewerMessageText;
        item.ViewerMessageText = null;

        if (string.IsNullOrWhiteSpace(rawViewerMessage))
        {
            return;
        }

        item.OverlayMessage = RemoveViewerFragment(item.OverlayMessage, rawViewerMessage);
        item.ChatMessageText = RemoveViewerFragment(item.ChatMessageText, rawViewerMessage);
    }

    /// <summary>
    /// Removes a viewer message fragment from rendered overlay or chat text while preserving the base event summary.
    /// </summary>
    /// <param name="text">The rendered announcement text.</param>
    /// <param name="viewerMessage">The viewer message fragment to remove.</param>
    /// <returns>The sanitized announcement text, or <see langword="null"/> if nothing remains.</returns>
    private static string? RemoveViewerFragment(string? text, string viewerMessage)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return text;
        }

        if (string.Equals(text.Trim(), viewerMessage.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        string replaced = text.Replace(viewerMessage, string.Empty, StringComparison.OrdinalIgnoreCase)
            .Trim()
            .TrimEnd(':', '-', ' ')
            .Trim();

        return replaced.Length == 0 ? null : replaced;
    }

    /// <summary>
    /// Determines whether an event category matches the configured pre-air review categories.
    /// </summary>
    /// <param name="categories">The configured categories.</param>
    /// <param name="eventCategory">The item event category.</param>
    /// <returns><see langword="true"/> if matched; otherwise, <see langword="false"/>.</returns>
    private static bool MatchesPreAirReviewCategory(IReadOnlyList<string>? categories, string eventCategory)
    {
        if (categories is null || categories.Count == 0)
        {
            return false;
        }

        foreach (string category in categories)
        {
            if (string.Equals(category.Trim(), eventCategory.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Prunes oldest terminal queue items when retained history exceeds <see cref="_maxRetainedTerminalItemsPerWorkspace"/>.
    /// </summary>
    /// <param name="state">The workspace queue state.</param>
    private static void PruneTerminalHistoryLocked(WorkspaceQueueState state)
    {
        int terminalCount = state.Items.Count(static x => IsTerminalStatus(x.Status));
        if (terminalCount <= _maxRetainedTerminalItemsPerWorkspace)
        {
            return;
        }

        int toRemove = terminalCount - _maxRetainedTerminalItemsPerWorkspace;
        for (int i = 0; i < state.Items.Count && toRemove > 0; i++)
        {
            if (IsTerminalStatus(state.Items[i].Status))
            {
                state.Items.RemoveAt(i);
                i--;
                toRemove--;
            }
        }
    }

    /// <summary>
    /// Determines whether an <see cref="AnnouncementItemStatus"/> represents a terminal state.
    /// </summary>
    /// <param name="status">The item status.</param>
    /// <returns><see langword="true"/> if terminal; otherwise, <see langword="false"/>.</returns>
    private static bool IsTerminalStatus(AnnouncementItemStatus status) =>
        status is AnnouncementItemStatus.Completed
            or AnnouncementItemStatus.Expired
            or AnnouncementItemStatus.Rejected
            or AnnouncementItemStatus.Dropped;

    /// <summary>
    /// Normalizes a channel name for case-insensitive hold key lookup.
    /// </summary>
    /// <param name="channelName">Optional channel name.</param>
    /// <returns>The trimmed, lowercased channel name, or an empty string for workspace-wide holds.</returns>
    [SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase", Justification = "StreamActions normalizes channel names to lowercase invariant.")]
    private static string NormalizeChannelName(string? channelName) =>
        string.IsNullOrWhiteSpace(channelName)
            ? string.Empty
            : channelName.Trim().ToLowerInvariant();

    /// <summary>
    /// Logs a non-fatal dispatch error for an announcement item.
    /// </summary>
    /// <param name="logger">The logger instance.</param>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="exception">The exception thrown by the sink.</param>
    [LoggerMessage(Level = LogLevel.Error, Message = "Failed to dispatch announcement item for workspace {WorkspaceId}.")]
    private static partial void LogDispatchError(ILogger logger, Guid workspaceId, Exception exception);

    /// <summary>
    /// Composite dictionary key identifying a workspace, announcement hold scope, and normalized channel name.
    /// </summary>
    /// <param name="WorkspaceId">The workspace identifier.</param>
    /// <param name="Scope">The announcement hold scope.</param>
    /// <param name="ChannelName">The normalized channel name, or <see cref="string.Empty"/> for workspace-wide holds.</param>
    private readonly record struct HoldKey(Guid WorkspaceId, AnnouncementHoldScope Scope, string ChannelName);

    /// <summary>
    /// Captures an immutable announcement dispatch payload for execution outside <see cref="_lock"/>.
    /// </summary>
    /// <param name="ItemId">The queue item identifier.</param>
    /// <param name="WorkspaceId">The workspace identifier.</param>
    /// <param name="OverlayFile">Optional overlay media file key.</param>
    /// <param name="OverlayMessage">Optional overlay text message.</param>
    /// <param name="OverlayDurationSeconds">Display duration in seconds.</param>
    /// <param name="OverlayVolume">Playback volume multiplier.</param>
    /// <param name="OverlayCss">Optional sanitized CSS.</param>
    /// <param name="CoupledChatMessage">Optional coupled outbound chat message.</param>
    private sealed record DispatchWorkItem(
        Guid ItemId,
        Guid WorkspaceId,
        string? OverlayFile,
        string? OverlayMessage,
        double OverlayDurationSeconds,
        double OverlayVolume,
        string? OverlayCss,
        OutboundChatMessage? CoupledChatMessage);

    /// <summary>
    /// Holds per-workspace announcement policy, stream offline grace state, and queued items.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="policy">The initial queue policy.</param>
    private sealed class WorkspaceQueueState(Guid workspaceId, AnnouncementQueuePolicy policy)
    {
        /// <summary>
        /// Gets the workspace identifier.
        /// </summary>
        public Guid WorkspaceId { get; } = workspaceId;

        /// <summary>
        /// Gets or sets the workspace announcement queue policy.
        /// </summary>
        public AnnouncementQueuePolicy Policy { get; set; } = policy;

        /// <summary>
        /// Gets or sets a value indicating whether the workspace stream is currently offline.
        /// </summary>
        public bool IsOffline { get; set; }

        /// <summary>
        /// Gets or sets the UTC timestamp when the current post-stream offline grace window expires.
        /// </summary>
        public DateTimeOffset? OfflineGraceExpiresAtUtc { get; set; }

        /// <summary>
        /// Gets or sets a value indicating whether TTS playback is muted for this workspace.
        /// </summary>
        public bool IsTtsMuted { get; set; }

        /// <summary>
        /// Gets or sets the identifier of the most recently dispatched item while its playback window is active.
        /// </summary>
        public Guid? CurrentPlayingItemId { get; set; }

        /// <summary>
        /// Gets or sets the estimated UTC timestamp when the currently active item finishes playing.
        /// </summary>
        public DateTimeOffset? CurrentPlayingExpiresAtUtc { get; set; }

        /// <summary>
        /// Gets the tracked queue items in enqueue order.
        /// </summary>
        public List<MutableQueueItem> Items { get; } = [];
    }

    /// <summary>
    /// Mutable internal representation of a tracked announcement queue item.
    /// </summary>
    private sealed class MutableQueueItem
    {
        /// <summary>Gets or sets the unique item identifier.</summary>
        public Guid ItemId { get; set; }

        /// <summary>Gets or sets the workspace identifier.</summary>
        public Guid WorkspaceId { get; set; }

        /// <summary>Gets or sets the platform identifier.</summary>
        public string PlatformId { get; set; } = string.Empty;

        /// <summary>Gets or sets the channel identifier.</summary>
        public string ChannelId { get; set; } = string.Empty;

        /// <summary>Gets or sets the optional channel name.</summary>
        public string? ChannelName { get; set; }

        /// <summary>Gets or sets the event category.</summary>
        public string EventCategory { get; set; } = string.Empty;

        /// <summary>Gets or sets the lifecycle status.</summary>
        public AnnouncementItemStatus Status { get; set; }

        /// <summary>Gets or sets the chat/overlay synchronization mode.</summary>
        public AnnouncementChatSyncMode ChatSyncMode { get; set; }

        /// <summary>Gets or sets the optional independent chat channel identifier.</summary>
        public string? IndependentChatChannelId { get; set; }

        /// <summary>Gets or sets the optional actor user identifier.</summary>
        public string? ActorUserId { get; set; }

        /// <summary>Gets or sets the optional actor display name.</summary>
        public string? ActorDisplayName { get; set; }

        /// <summary>Gets or sets the optional viewer-supplied message text.</summary>
        public string? ViewerMessageText { get; set; }

        /// <summary>Gets or sets the optional overlay text.</summary>
        public string? OverlayMessage { get; set; }

        /// <summary>Gets or sets the optional overlay media file.</summary>
        public string? OverlayFile { get; set; }

        /// <summary>Gets or sets the overlay duration in seconds.</summary>
        public double OverlayDurationSeconds { get; set; }

        /// <summary>Gets or sets the overlay volume multiplier.</summary>
        public double OverlayVolume { get; set; }

        /// <summary>Gets or sets the optional overlay CSS.</summary>
        public string? OverlayCss { get; set; }

        /// <summary>Gets or sets the optional chat message text.</summary>
        public string? ChatMessageText { get; set; }

        /// <summary>Gets or sets whether the item is moderation-held.</summary>
        public bool IsModerationHeld { get; set; }

        /// <summary>Gets or sets the optional moderation hold reason.</summary>
        public string? ModerationHoldReason { get; set; }

        /// <summary>Gets or sets the optional matched moderation rule name.</summary>
        public string? MatchedModerationRule { get; set; }

        /// <summary>Gets or sets whether the item persists across streams.</summary>
        public bool KeepAcrossStreams { get; set; }

        /// <summary>Gets or sets whether an independent chat message has already been dispatched.</summary>
        public bool IndependentChatDispatched { get; set; }

        /// <summary>Gets or sets the enqueue UTC timestamp.</summary>
        public DateTimeOffset EnqueuedAtUtc { get; set; }

        /// <summary>Gets or sets the pre-air review expiry UTC timestamp.</summary>
        public DateTimeOffset? ReviewExpiresAtUtc { get; set; }

        /// <summary>Gets or sets the moderation hold expiry UTC timestamp.</summary>
        public DateTimeOffset? ModerationExpiresAtUtc { get; set; }

        /// <summary>Gets or sets the offline grace expiry UTC timestamp.</summary>
        public DateTimeOffset? OfflineGraceExpiresAtUtc { get; set; }

        /// <summary>Gets or sets the dispatch UTC timestamp.</summary>
        public DateTimeOffset? DispatchedAtUtc { get; set; }

        /// <summary>Gets or sets optional structured metadata.</summary>
        public IReadOnlyDictionary<string, string>? Metadata { get; set; }

        /// <summary>
        /// Creates an immutable <see cref="AnnouncementQueueItem"/> snapshot of this item.
        /// </summary>
        /// <returns>An <see cref="AnnouncementQueueItem"/> snapshot.</returns>
        public AnnouncementQueueItem ToSnapshot() =>
            new(
                this.ItemId,
                this.WorkspaceId,
                this.PlatformId,
                this.ChannelId,
                this.ChannelName,
                this.EventCategory,
                this.Status,
                this.ChatSyncMode,
                this.IndependentChatChannelId,
                this.ActorUserId,
                this.ActorDisplayName,
                this.ViewerMessageText,
                this.OverlayMessage,
                this.OverlayFile,
                this.OverlayDurationSeconds,
                this.OverlayVolume,
                this.OverlayCss,
                this.ChatMessageText,
                this.IsModerationHeld,
                this.ModerationHoldReason,
                this.MatchedModerationRule,
                this.KeepAcrossStreams,
                this.EnqueuedAtUtc,
                this.ReviewExpiresAtUtc,
                this.ModerationExpiresAtUtc,
                this.OfflineGraceExpiresAtUtc,
                this.DispatchedAtUtc,
                this.Metadata);
    }
}
