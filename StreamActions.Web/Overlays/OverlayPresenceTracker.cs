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

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using System.Diagnostics.CodeAnalysis;

namespace StreamActions.Web.Overlays;

/// <summary>
/// Event arguments emitted when live overlay renderer visibility counts change for a workspace or overlay.
/// </summary>
/// <remarks>
/// Initializes a new instance of the <see cref="OverlayPresenceChangedEventArgs"/> class.
/// </remarks>
/// <param name="workspaceId">The affected workspace identifier.</param>
/// <param name="overlayId">The affected overlay identifier.</param>
/// <param name="overlayVisibleCount">The updated live visible renderer count for <paramref name="overlayId"/>.</param>
/// <param name="workspaceVisibleCount">The updated total live visible renderer count across <paramref name="workspaceId"/>.</param>
public sealed class OverlayPresenceChangedEventArgs(
    Guid workspaceId,
    Guid overlayId,
    int overlayVisibleCount,
    int workspaceVisibleCount) : EventArgs
{
    /// <summary>
    /// Gets the affected workspace identifier.
    /// </summary>
    public Guid WorkspaceId { get; } = workspaceId;

    /// <summary>
    /// Gets the affected overlay identifier.
    /// </summary>
    public Guid OverlayId { get; } = overlayId;

    /// <summary>
    /// Gets the updated live visible renderer count for <see cref="OverlayId"/>.
    /// </summary>
    public int OverlayVisibleCount { get; } = overlayVisibleCount;

    /// <summary>
    /// Gets the updated total live visible renderer count across <see cref="WorkspaceId"/>.
    /// </summary>
    public int WorkspaceVisibleCount { get; } = workspaceVisibleCount;
}

/// <summary>
/// Event published on <see cref="IEventBus"/> whenever live overlay renderer visibility counts change.
/// </summary>
/// <param name="WorkspaceId">The affected workspace identifier.</param>
/// <param name="OverlayId">The affected overlay identifier.</param>
/// <param name="OverlayVisibleCount">The updated live visible renderer count for <paramref name="OverlayId"/>.</param>
/// <param name="WorkspaceVisibleCount">The updated total live visible renderer count across <paramref name="WorkspaceId"/>.</param>
/// <param name="OccurredAtUtc">The UTC timestamp when the change occurred.</param>
public sealed record OverlayPresenceChangedEvent(
    Guid WorkspaceId,
    Guid OverlayId,
    int OverlayVisibleCount,
    int WorkspaceVisibleCount,
    DateTimeOffset OccurredAtUtc);

/// <summary>
/// Tracks live browser-source overlay renderer connections and visibility telemetry,
/// excluding sandboxed editor preview connections, and coordinates <see cref="QueuePauseReason.NoVisibleRenderer"/>
/// hold transitions with a configurable debounce window.
/// </summary>
public interface IOverlayPresenceTracker
{
    /// <summary>
    /// Raised whenever live visible renderer counts change for an overlay or workspace.
    /// </summary>
    event EventHandler<OverlayPresenceChangedEventArgs>? PresenceChanged;

    /// <summary>
    /// Registers a newly joined overlay SignalR connection.
    /// </summary>
    /// <param name="connectionId">The SignalR connection identifier.</param>
    /// <param name="workspaceId">The owning workspace identifier.</param>
    /// <param name="overlayId">The overlay identifier.</param>
    /// <param name="isVisible">Initial document/source visibility flag.</param>
    /// <param name="isProgramActive">Initial OBS program-active flag.</param>
    /// <param name="isEditorPreview">Whether the connection is a sandboxed panel editor preview.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous registration.</returns>
    ValueTask RegisterConnectionAsync(
        string connectionId,
        Guid workspaceId,
        Guid overlayId,
        bool isVisible = true,
        bool isProgramActive = true,
        bool isEditorPreview = false,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Updates visibility telemetry for an already registered connection.
    /// </summary>
    /// <param name="connectionId">The SignalR connection identifier.</param>
    /// <param name="overlayId">The overlay identifier.</param>
    /// <param name="isVisible">Whether the overlay source or page is visible.</param>
    /// <param name="isProgramActive">Whether the OBS source is active on program output.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous update.</returns>
    ValueTask UpdateVisibilityAsync(
        string connectionId,
        Guid overlayId,
        bool isVisible,
        bool isProgramActive,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Unregisters a disconnected SignalR connection.
    /// </summary>
    /// <param name="connectionId">The SignalR connection identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous unregistration.</returns>
    ValueTask UnregisterConnectionAsync(
        string connectionId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Gets the current count of live, non-editor-preview visible renderers for <paramref name="workspaceId"/>
    /// (optionally scoped to <paramref name="overlayId"/>).
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="overlayId">Optional overlay identifier filter.</param>
    /// <returns>The count of live visible connections.</returns>
    int GetVisibleRendererCount(Guid workspaceId, Guid? overlayId = null);

    /// <summary>
    /// Gets a per-overlay map of live visible renderer counts within <paramref name="workspaceId"/>.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <returns>A read-only dictionary mapping overlay identifiers to visible renderer counts.</returns>
    IReadOnlyDictionary<Guid, int> GetWorkspaceRendererStatus(Guid workspaceId);

    /// <summary>
    /// Gets the total count of live, non-editor-preview visible renderers tracked across all workspaces.
    /// </summary>
    /// <returns>The total count of live visible connections.</returns>
    int GetTotalVisibleRendererCount() => 0;
}

/// <summary>
/// Thread-safe singleton implementation of <see cref="IOverlayPresenceTracker"/> using <see cref="TimeProvider"/>
/// for deterministic <c>1-2s</c> transition debouncing before asserting <see cref="QueuePauseReason.NoVisibleRenderer"/>.
/// </summary>
public sealed partial class OverlayPresenceTracker : IOverlayPresenceTracker, IDisposable
{
    /// <summary>
    /// Default transition debounce delay (<c>1500ms</c>) before asserting <see cref="QueuePauseReason.NoVisibleRenderer"/>.
    /// </summary>
    public static readonly TimeSpan DefaultTransitionDebounce = TimeSpan.FromMilliseconds(1500);

    /// <summary>
    /// Minimum allowed transition debounce delay (<c>1000ms</c>).
    /// </summary>
    public static readonly TimeSpan MinTransitionDebounce = TimeSpan.FromSeconds(1);

    /// <summary>
    /// Maximum allowed transition debounce delay (<c>2000ms</c>).
    /// </summary>
    public static readonly TimeSpan MaxTransitionDebounce = TimeSpan.FromSeconds(2);

    /// <summary>
    /// Synchronization lock protecting tracked connections and pending debounce timers.
    /// </summary>
    private readonly Lock _lock = new();

    /// <summary>
    /// Active connections keyed by SignalR connection identifier.
    /// </summary>
    private readonly Dictionary<string, TrackedConnection> _connections = new(StringComparer.Ordinal);

    /// <summary>
    /// Active zero-visibility debounce timers keyed by workspace identifier.
    /// </summary>
    private readonly Dictionary<Guid, PendingDebounceEntry> _debounceTimers = [];

    /// <summary>
    /// In-flight asynchronous debounce transition tasks tracked for deterministic test synchronization and clean disposal.
    /// </summary>
    private readonly List<Task> _pendingTimerTasks = [];

    /// <summary>
    /// Time provider creating debounce timers.
    /// </summary>
    private readonly TimeProvider _timeProvider;

    /// <summary>
    /// Optional announcement queue service notified on visibility transitions.
    /// </summary>
    private readonly IAnnouncementQueueService? _announcementQueueService;

    /// <summary>
    /// Optional event bus publishing <see cref="OverlayPresenceChangedEvent"/> notifications.
    /// </summary>
    private readonly IEventBus? _eventBus;

    /// <summary>
    /// Logger for presence tracking and queue hold transition diagnostics.
    /// </summary>
    private readonly ILogger<OverlayPresenceTracker> _logger;

    /// <summary>
    /// Optional active node topology for cross-node presence synchronization.
    /// </summary>
    private readonly INodeTopology? _nodeTopology;

    /// <summary>
    /// Active subscription for remote <see cref="ClusterOverlayVisibilityReportEvent"/> updates.
    /// </summary>
    private readonly IDisposable? _remoteVisibilitySubscription;

    /// <summary>
    /// Tracks whether this instance has been disposed.
    /// </summary>
    private int _disposed;

    /// <summary>
    /// Initializes a new instance of the <see cref="OverlayPresenceTracker"/> class.
    /// </summary>
    /// <param name="timeProvider">Optional time provider; defaults to <see cref="TimeProvider.System"/>.</param>
    /// <param name="announcementQueueService">Optional announcement queue service.</param>
    /// <param name="eventBus">Optional in-process event bus.</param>
    /// <param name="logger">Optional logger instance.</param>
    /// <param name="transitionDebounce">Optional debounce delay clamped to <c>1-2s</c> (defaults to <c>1500ms</c>).</param>
    /// <param name="nodeTopology">Optional node topology enabling cluster visibility synchronization.</param>
    [ActivatorUtilitiesConstructor]
    public OverlayPresenceTracker(
        TimeProvider? timeProvider = null,
        IAnnouncementQueueService? announcementQueueService = null,
        IEventBus? eventBus = null,
        ILogger<OverlayPresenceTracker>? logger = null,
        TimeSpan? transitionDebounce = null,
        INodeTopology? nodeTopology = null)
    {
        this._timeProvider = timeProvider ?? TimeProvider.System;
        this._announcementQueueService = announcementQueueService;
        this._eventBus = eventBus;
        this._logger = logger ?? NullLogger<OverlayPresenceTracker>.Instance;
        this._nodeTopology = nodeTopology;

        TimeSpan requested = transitionDebounce ?? DefaultTransitionDebounce;
        this.TransitionDebounce = requested < MinTransitionDebounce
            ? MinTransitionDebounce
            : requested > MaxTransitionDebounce
                ? MaxTransitionDebounce
                : requested;

        if (this._eventBus is not null && this._nodeTopology is not null)
        {
            this._remoteVisibilitySubscription = this._eventBus.Subscribe<ClusterOverlayVisibilityReportEvent>(
                this.OnRemoteVisibilityReportAsync);
        }
    }

    /// <inheritdoc/>
    public event EventHandler<OverlayPresenceChangedEventArgs>? PresenceChanged;

    /// <summary>
    /// Gets the effective transition debounce duration.
    /// </summary>
    public TimeSpan TransitionDebounce { get; }

    /// <inheritdoc/>
    public async ValueTask RegisterConnectionAsync(
        string connectionId,
        Guid workspaceId,
        Guid overlayId,
        bool isVisible = true,
        bool isProgramActive = true,
        bool isEditorPreview = false,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref this._disposed) != 0, this);
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionId);
        if (workspaceId == Guid.Empty)
        {
            throw new ArgumentException("Workspace identifier cannot be empty.", nameof(workspaceId));
        }

        if (overlayId == Guid.Empty)
        {
            throw new ArgumentException("Overlay identifier cannot be empty.", nameof(overlayId));
        }

        cancellationToken.ThrowIfCancellationRequested();

        int previousWorkspaceVisible;
        int newWorkspaceVisible;
        int newOverlayVisible;
        ITimer? cancelledTimer = null;

        lock (this._lock)
        {
            previousWorkspaceVisible = this.CountVisibleLocked(workspaceId, overlayId: null);
            this._connections[connectionId] = new TrackedConnection(
                connectionId,
                workspaceId,
                overlayId,
                isVisible,
                isProgramActive,
                isEditorPreview);

            newWorkspaceVisible = this.CountVisibleLocked(workspaceId, overlayId: null);
            newOverlayVisible = this.CountVisibleLocked(workspaceId, overlayId);

            if (newWorkspaceVisible > 0 && this._debounceTimers.Remove(workspaceId, out PendingDebounceEntry? entry))
            {
                cancelledTimer = entry.Timer;
            }
        }

        if (cancelledTimer is not null)
        {
            await cancelledTimer.DisposeAsync().ConfigureAwait(false);
        }

        if (previousWorkspaceVisible == 0 && newWorkspaceVisible > 0)
        {
            await this.ClearNoVisibleRendererHoldAsync(workspaceId, cancellationToken).ConfigureAwait(false);
        }

        if (!isEditorPreview)
        {
            await this.NotifyPresenceChangedAsync(workspaceId, overlayId, newOverlayVisible, newWorkspaceVisible, cancellationToken)
                .ConfigureAwait(false);
            await this.PublishRemoteVisibilityReportAsync(
                    workspaceId,
                    overlayId,
                    connectionId,
                    isConnected: true,
                    isVisible,
                    isProgramActive,
                    cancellationToken)
                .ConfigureAwait(false);
        }
    }

    /// <inheritdoc/>
    public async ValueTask UpdateVisibilityAsync(
        string connectionId,
        Guid overlayId,
        bool isVisible,
        bool isProgramActive,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref this._disposed) != 0, this);
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionId);
        cancellationToken.ThrowIfCancellationRequested();

        Guid workspaceId;
        int previousWorkspaceVisible;
        int newWorkspaceVisible;
        int newOverlayVisible;
        bool wasEditorPreview;
        ITimer? cancelledTimer = null;
        ITimer? replacedTimer = null;

        lock (this._lock)
        {
            if (!this._connections.TryGetValue(connectionId, out TrackedConnection? existing))
            {
                return;
            }

            if (overlayId != Guid.Empty && existing.OverlayId != overlayId)
            {
                return;
            }

            workspaceId = existing.WorkspaceId;
            wasEditorPreview = existing.IsEditorPreview;
            previousWorkspaceVisible = this.CountVisibleLocked(workspaceId, overlayId: null);

            this._connections[connectionId] = existing with
            {
                IsVisible = isVisible,
                IsProgramActive = isProgramActive,
            };

            newWorkspaceVisible = this.CountVisibleLocked(workspaceId, overlayId: null);
            newOverlayVisible = this.CountVisibleLocked(workspaceId, existing.OverlayId);
            overlayId = existing.OverlayId;

            if (newWorkspaceVisible > 0)
            {
                if (this._debounceTimers.Remove(workspaceId, out PendingDebounceEntry? existingTimer))
                {
                    cancelledTimer = existingTimer.Timer;
                }
            }
            else if (previousWorkspaceVisible > 0 && newWorkspaceVisible == 0)
            {
                replacedTimer = this.ScheduleDebounceLocked(workspaceId, existing.OverlayId);
            }
        }

        if (cancelledTimer is not null)
        {
            await cancelledTimer.DisposeAsync().ConfigureAwait(false);
        }

        if (replacedTimer is not null)
        {
            await replacedTimer.DisposeAsync().ConfigureAwait(false);
        }

        if (previousWorkspaceVisible == 0 && newWorkspaceVisible > 0)
        {
            await this.ClearNoVisibleRendererHoldAsync(workspaceId, cancellationToken).ConfigureAwait(false);
        }

        if (!wasEditorPreview)
        {
            await this.NotifyPresenceChangedAsync(workspaceId, overlayId, newOverlayVisible, newWorkspaceVisible, cancellationToken)
                .ConfigureAwait(false);
            await this.PublishRemoteVisibilityReportAsync(
                    workspaceId,
                    overlayId,
                    connectionId,
                    isConnected: true,
                    isVisible,
                    isProgramActive,
                    cancellationToken)
                .ConfigureAwait(false);
        }
    }

    /// <inheritdoc/>
    public async ValueTask UnregisterConnectionAsync(
        string connectionId,
        CancellationToken cancellationToken = default)
    {
        if (Volatile.Read(ref this._disposed) != 0 || string.IsNullOrWhiteSpace(connectionId))
        {
            return;
        }

        cancellationToken.ThrowIfCancellationRequested();

        Guid workspaceId;
        Guid overlayId;
        bool wasEditorPreview;
        int previousWorkspaceVisible;
        int newWorkspaceVisible;
        int newOverlayVisible;
        ITimer? replacedTimer = null;

        lock (this._lock)
        {
            if (!this._connections.Remove(connectionId, out TrackedConnection? removed))
            {
                return;
            }

            workspaceId = removed.WorkspaceId;
            overlayId = removed.OverlayId;
            wasEditorPreview = removed.IsEditorPreview;
            previousWorkspaceVisible = this.CountVisibleLocked(workspaceId, overlayId: null)
                + (IsLiveVisible(removed) ? 1 : 0);
            newWorkspaceVisible = this.CountVisibleLocked(workspaceId, overlayId: null);
            newOverlayVisible = this.CountVisibleLocked(workspaceId, overlayId);

            if (previousWorkspaceVisible > 0 && newWorkspaceVisible == 0)
            {
                replacedTimer = this.ScheduleDebounceLocked(workspaceId, overlayId);
            }
        }

        if (replacedTimer is not null)
        {
            await replacedTimer.DisposeAsync().ConfigureAwait(false);
        }

        if (!wasEditorPreview)
        {
            await this.NotifyPresenceChangedAsync(workspaceId, overlayId, newOverlayVisible, newWorkspaceVisible, cancellationToken)
                .ConfigureAwait(false);
            await this.PublishRemoteVisibilityReportAsync(
                    workspaceId,
                    overlayId,
                    connectionId,
                    isConnected: false,
                    isVisible: false,
                    isProgramActive: false,
                    cancellationToken)
                .ConfigureAwait(false);
        }
    }

    /// <inheritdoc/>
    public int GetVisibleRendererCount(Guid workspaceId, Guid? overlayId = null)
    {
        if (workspaceId == Guid.Empty)
        {
            return 0;
        }

        lock (this._lock)
        {
            return this.CountVisibleLocked(workspaceId, overlayId);
        }
    }

    /// <inheritdoc/>
    public IReadOnlyDictionary<Guid, int> GetWorkspaceRendererStatus(Guid workspaceId)
    {
        if (workspaceId == Guid.Empty)
        {
            return new Dictionary<Guid, int>();
        }

        lock (this._lock)
        {
            Dictionary<Guid, int> counts = [];
            foreach (TrackedConnection connection in this._connections.Values)
            {
                if (connection.WorkspaceId != workspaceId)
                {
                    continue;
                }

                _ = counts.TryGetValue(connection.OverlayId, out int current);
                counts[connection.OverlayId] = current + (IsLiveVisible(connection) ? 1 : 0);
            }

            return counts;
        }
    }

    /// <inheritdoc/>
    public int GetTotalVisibleRendererCount()
    {
        lock (this._lock)
        {
            int count = 0;
            foreach (TrackedConnection connection in this._connections.Values)
            {
                if (IsLiveVisible(connection))
                {
                    count++;
                }
            }

            return count;
        }
    }

    /// <summary>
    /// Waits for any in-flight asynchronous debounce transition callbacks to complete.
    /// </summary>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="Task"/> completing once all pending transitions finish.</returns>
    internal async Task WaitForPendingTransitionsAsync(CancellationToken cancellationToken = default)
    {
        Task[] snapshot;
        lock (this._lock)
        {
            snapshot = [.. this._pendingTimerTasks];
        }

        if (snapshot.Length > 0)
        {
            await Task.WhenAll(snapshot).WaitAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        if (Interlocked.Exchange(ref this._disposed, 1) != 0)
        {
            return;
        }

        this._remoteVisibilitySubscription?.Dispose();

        List<ITimer> timersToDispose;
        lock (this._lock)
        {
            timersToDispose = [.. this._debounceTimers.Values.Select(static e => e.Timer)];
            this._debounceTimers.Clear();
            this._connections.Clear();
        }

        foreach (ITimer timer in timersToDispose)
        {
            timer.Dispose();
        }
    }

    /// <summary>
    /// Schedules or replaces a workspace zero-visibility debounce timer under <see cref="_lock"/>.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="lastHiddenOverlayId">The overlay identifier whose visibility loss triggered the transition.</param>
    /// <returns>Any previous <see cref="ITimer"/> replaced by the new entry, to be disposed outside the lock.</returns>
    private ITimer? ScheduleDebounceLocked(Guid workspaceId, Guid lastHiddenOverlayId)
    {
        ITimer? previousTimer = null;
        if (this._debounceTimers.Remove(workspaceId, out PendingDebounceEntry? existing))
        {
            previousTimer = existing.Timer;
        }

        long generation = (existing?.Generation ?? 0) + 1;
        DebounceTimerState state = new(this, workspaceId, lastHiddenOverlayId, generation);
        ITimer timer = this._timeProvider.CreateTimer(
            static s =>
            {
                DebounceTimerState timerState = (DebounceTimerState)s!;
                timerState.Tracker.OnDebounceElapsed(timerState);
            },
            state,
            this.TransitionDebounce,
            Timeout.InfiniteTimeSpan);

        this._debounceTimers[workspaceId] = new PendingDebounceEntry(generation, timer);
        return previousTimer;
    }

    /// <summary>
    /// Handles debounce timer expiration on <see cref="_timeProvider"/> and initiates queue hold transitions if still empty.
    /// </summary>
    /// <param name="state">The timer state payload.</param>
    private void OnDebounceElapsed(DebounceTimerState state)
    {
        if (Volatile.Read(ref this._disposed) != 0)
        {
            return;
        }

        ITimer? expiredTimer = null;
        bool shouldApplyHold = false;

        lock (this._lock)
        {
            if (!this._debounceTimers.TryGetValue(state.WorkspaceId, out PendingDebounceEntry? entry)
                || entry.Generation != state.Generation)
            {
                return;
            }

            _ = this._debounceTimers.Remove(state.WorkspaceId);
            expiredTimer = entry.Timer;
            shouldApplyHold = this.CountVisibleLocked(state.WorkspaceId, overlayId: null) == 0;
        }

        expiredTimer?.Dispose();

        if (!shouldApplyHold)
        {
            return;
        }

        Task transitionTask = this.ApplyNoVisibleRendererHoldAsync(state.WorkspaceId, state.OverlayId);
        if (!transitionTask.IsCompleted)
        {
            lock (this._lock)
            {
                this._pendingTimerTasks.Add(transitionTask);
            }

            _ = transitionTask.ContinueWith(
                (t, trackerObj) =>
                {
                    OverlayPresenceTracker tracker = (OverlayPresenceTracker)trackerObj!;
                    lock (tracker._lock)
                    {
                        _ = tracker._pendingTimerTasks.Remove(t);
                    }
                },
                this,
                CancellationToken.None,
                TaskContinuationOptions.ExecuteSynchronously,
                TaskScheduler.Default);
        }
    }

    /// <summary>
    /// Sets <see cref="QueuePauseReason.NoVisibleRenderer"/> and invokes <see cref="IAnnouncementQueueService.HandleMidPlaybackHiddenAsync"/>.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="overlayId">The overlay identifier that hid or disconnected.</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous transition.</returns>
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Timer callbacks must isolate errors to avoid crashing background execution.")]
    private async Task ApplyNoVisibleRendererHoldAsync(Guid workspaceId, Guid overlayId)
    {
        if (this._announcementQueueService is null || Volatile.Read(ref this._disposed) != 0)
        {
            return;
        }

        try
        {
            AnnouncementQueuePolicy policy = await this._announcementQueueService
                .GetWorkspacePolicyAsync(workspaceId, CancellationToken.None)
                .ConfigureAwait(false);

            if (policy.AutoHoldWhenNoVisibleRenderer)
            {
                await this._announcementQueueService
                    .SetHoldReasonAsync(
                        workspaceId,
                        QueuePauseReason.NoVisibleRenderer,
                        AnnouncementHoldScope.All,
                        channelName: null,
                        CancellationToken.None)
                    .ConfigureAwait(false);
            }

            _ = await this._announcementQueueService
                .HandleMidPlaybackHiddenAsync(workspaceId, overlayId, CancellationToken.None)
                .ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            LogHoldTransitionError(this._logger, workspaceId, ex);
        }
    }

    /// <summary>
    /// Clears <see cref="QueuePauseReason.NoVisibleRenderer"/> when at least one live visible renderer becomes active.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous clear operation.</returns>
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Hold clear failures are logged without failing hub join or visibility updates.")]
    private async Task ClearNoVisibleRendererHoldAsync(Guid workspaceId, CancellationToken cancellationToken)
    {
        if (this._announcementQueueService is null)
        {
            return;
        }

        try
        {
            await this._announcementQueueService
                .ClearHoldReasonAsync(
                    workspaceId,
                    QueuePauseReason.NoVisibleRenderer,
                    AnnouncementHoldScope.All,
                    channelName: null,
                    cancellationToken)
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            LogHoldTransitionError(this._logger, workspaceId, ex);
        }
    }

    /// <summary>
    /// Raises <see cref="PresenceChanged"/> and publishes <see cref="OverlayPresenceChangedEvent"/> when an event bus is configured.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="overlayId">The overlay identifier.</param>
    /// <param name="overlayVisibleCount">Updated visible count for the overlay.</param>
    /// <param name="workspaceVisibleCount">Updated visible count for the workspace.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous notification.</returns>
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Presence notification failures are isolated so telemetry never disrupts renderer connections.")]
    private async ValueTask NotifyPresenceChangedAsync(
        Guid workspaceId,
        Guid overlayId,
        int overlayVisibleCount,
        int workspaceVisibleCount,
        CancellationToken cancellationToken)
    {
        try
        {
            this.PresenceChanged?.Invoke(
                this,
                new OverlayPresenceChangedEventArgs(workspaceId, overlayId, overlayVisibleCount, workspaceVisibleCount));
        }
        catch (Exception ex)
        {
            LogPresenceNotificationError(this._logger, workspaceId, ex);
        }

        if (this._eventBus is null)
        {
            return;
        }

        try
        {
            await this._eventBus
                .PublishAsync(
                    new OverlayPresenceChangedEvent(
                        workspaceId,
                        overlayId,
                        overlayVisibleCount,
                        workspaceVisibleCount,
                        this._timeProvider.GetUtcNow()),
                    cancellationToken)
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            LogPresenceNotificationError(this._logger, workspaceId, ex);
        }
    }

    /// <summary>
    /// Publishes a <see cref="ClusterOverlayVisibilityReportEvent"/> to synchronize overlay presence across cluster nodes.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="overlayId">The overlay identifier.</param>
    /// <param name="connectionKey">The local SignalR connection key.</param>
    /// <param name="isConnected">Whether the connection is active.</param>
    /// <param name="isVisible">Whether the overlay renderer is visible.</param>
    /// <param name="isProgramActive">Whether the OBS source is active on program output.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous publish operation.</returns>
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Cluster visibility telemetry failures must not disrupt local overlay presence tracking.")]
    private async ValueTask PublishRemoteVisibilityReportAsync(
        Guid workspaceId,
        Guid overlayId,
        string connectionKey,
        bool isConnected,
        bool isVisible,
        bool isProgramActive,
        CancellationToken cancellationToken)
    {
        if (this._eventBus is null || this._nodeTopology is null)
        {
            return;
        }

        try
        {
            await this._eventBus
                .PublishAsync(
                    new ClusterOverlayVisibilityReportEvent(
                        workspaceId,
                        overlayId,
                        connectionKey,
                        isConnected,
                        isVisible,
                        isProgramActive,
                        this._nodeTopology.InstanceId,
                        this._timeProvider.GetUtcNow()),
                    cancellationToken)
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            LogPresenceNotificationError(this._logger, workspaceId, ex);
        }
    }

    /// <summary>
    /// Applies a remote <see cref="ClusterOverlayVisibilityReportEvent"/> from a peer web node without re-broadcasting.
    /// </summary>
    /// <param name="evt">The remote visibility telemetry event.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous presence update.</returns>
    private async ValueTask OnRemoteVisibilityReportAsync(
        ClusterOverlayVisibilityReportEvent evt,
        CancellationToken cancellationToken)
    {
        if (Volatile.Read(ref this._disposed) != 0
            || evt is null
            || evt.WorkspaceId == Guid.Empty
            || evt.OverlayId == Guid.Empty
            || string.IsNullOrWhiteSpace(evt.ConnectionKey)
            || string.Equals(evt.OriginInstanceId, this._nodeTopology?.InstanceId, StringComparison.Ordinal))
        {
            return;
        }

        string remoteKey = $"remote:{evt.OriginInstanceId}:{evt.ConnectionKey}";
        int previousWorkspaceVisible;
        int newWorkspaceVisible;
        int newOverlayVisible;
        ITimer? cancelledTimer = null;
        ITimer? replacedTimer = null;

        if (!evt.IsConnected)
        {
            lock (this._lock)
            {
                if (!this._connections.Remove(remoteKey, out TrackedConnection? removed))
                {
                    return;
                }

                previousWorkspaceVisible = this.CountVisibleLocked(evt.WorkspaceId, overlayId: null)
                    + (IsLiveVisible(removed) ? 1 : 0);
                newWorkspaceVisible = this.CountVisibleLocked(evt.WorkspaceId, overlayId: null);
                newOverlayVisible = this.CountVisibleLocked(evt.WorkspaceId, evt.OverlayId);

                if (previousWorkspaceVisible > 0 && newWorkspaceVisible == 0)
                {
                    replacedTimer = this.ScheduleDebounceLocked(evt.WorkspaceId, evt.OverlayId);
                }
            }

            if (replacedTimer is not null)
            {
                await replacedTimer.DisposeAsync().ConfigureAwait(false);
            }

            await this.NotifyPresenceChangedAsync(evt.WorkspaceId, evt.OverlayId, newOverlayVisible, newWorkspaceVisible, cancellationToken)
                .ConfigureAwait(false);
            return;
        }

        lock (this._lock)
        {
            previousWorkspaceVisible = this.CountVisibleLocked(evt.WorkspaceId, overlayId: null);
            this._connections[remoteKey] = new TrackedConnection(
                remoteKey,
                evt.WorkspaceId,
                evt.OverlayId,
                evt.IsVisible,
                evt.IsProgramActive,
                IsEditorPreview: false);

            newWorkspaceVisible = this.CountVisibleLocked(evt.WorkspaceId, overlayId: null);
            newOverlayVisible = this.CountVisibleLocked(evt.WorkspaceId, evt.OverlayId);

            if (newWorkspaceVisible > 0)
            {
                if (this._debounceTimers.Remove(evt.WorkspaceId, out PendingDebounceEntry? existingTimer))
                {
                    cancelledTimer = existingTimer.Timer;
                }
            }
            else if (previousWorkspaceVisible > 0 && newWorkspaceVisible == 0)
            {
                replacedTimer = this.ScheduleDebounceLocked(evt.WorkspaceId, evt.OverlayId);
            }
        }

        if (cancelledTimer is not null)
        {
            await cancelledTimer.DisposeAsync().ConfigureAwait(false);
        }

        if (replacedTimer is not null)
        {
            await replacedTimer.DisposeAsync().ConfigureAwait(false);
        }

        if (previousWorkspaceVisible == 0 && newWorkspaceVisible > 0)
        {
            await this.ClearNoVisibleRendererHoldAsync(evt.WorkspaceId, cancellationToken).ConfigureAwait(false);
        }

        await this.NotifyPresenceChangedAsync(evt.WorkspaceId, evt.OverlayId, newOverlayVisible, newWorkspaceVisible, cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>
    /// Counts live, non-editor-preview visible connections matching <paramref name="workspaceId"/> and optional <paramref name="overlayId"/> under <see cref="_lock"/>.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="overlayId">Optional overlay identifier filter.</param>
    /// <returns>The count of live visible connections.</returns>
    private int CountVisibleLocked(Guid workspaceId, Guid? overlayId)
    {
        int count = 0;
        foreach (TrackedConnection connection in this._connections.Values)
        {
            if (connection.WorkspaceId != workspaceId)
            {
                continue;
            }

            if (overlayId.HasValue && connection.OverlayId != overlayId.Value)
            {
                continue;
            }

            if (IsLiveVisible(connection))
            {
                count++;
            }
        }

        return count;
    }

    /// <summary>
    /// Determines whether a tracked connection counts as a live visible browser-source renderer.
    /// </summary>
    /// <param name="connection">The tracked connection state.</param>
    /// <returns><see langword="true"/> when not an editor preview and both visible and program-active; otherwise <see langword="false"/>.</returns>
    private static bool IsLiveVisible(TrackedConnection connection) =>
        !connection.IsEditorPreview && connection.IsVisible && connection.IsProgramActive;

    /// <summary>
    /// Logs a hold-transition failure.
    /// </summary>
    /// <param name="logger">The logger instance.</param>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="exception">The captured exception.</param>
    [LoggerMessage(Level = LogLevel.Error, Message = "Failed to update NoVisibleRenderer hold state for workspace {WorkspaceId}.")]
    private static partial void LogHoldTransitionError(ILogger logger, Guid workspaceId, Exception exception);

    /// <summary>
    /// Logs a presence-notification failure.
    /// </summary>
    /// <param name="logger">The logger instance.</param>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="exception">The captured exception.</param>
    [LoggerMessage(Level = LogLevel.Warning, Message = "Failed to publish overlay presence change notification for workspace {WorkspaceId}.")]
    private static partial void LogPresenceNotificationError(ILogger logger, Guid workspaceId, Exception exception);

    /// <summary>
    /// Immutable snapshot of a connected overlay client's telemetry state.
    /// </summary>
    /// <param name="ConnectionId">The SignalR connection identifier.</param>
    /// <param name="WorkspaceId">The owning workspace identifier.</param>
    /// <param name="OverlayId">The overlay identifier.</param>
    /// <param name="IsVisible">Whether the browser source or tab is visible.</param>
    /// <param name="IsProgramActive">Whether the OBS source is active on program output.</param>
    /// <param name="IsEditorPreview">Whether the connection is a sandboxed panel editor preview.</param>
    private sealed record TrackedConnection(
        string ConnectionId,
        Guid WorkspaceId,
        Guid OverlayId,
        bool IsVisible,
        bool IsProgramActive,
        bool IsEditorPreview);

    /// <summary>
    /// Tracks an active debounce timer and its generation counter for stale-callback suppression.
    /// </summary>
    /// <param name="Generation">Monotonic per-workspace generation counter.</param>
    /// <param name="Timer">The <see cref="ITimer"/> instance.</param>
    private sealed record PendingDebounceEntry(long Generation, ITimer Timer);

    /// <summary>
    /// Timer callback state payload.
    /// </summary>
    /// <param name="Tracker">The owning <see cref="OverlayPresenceTracker"/> instance.</param>
    /// <param name="WorkspaceId">The workspace identifier.</param>
    /// <param name="OverlayId">The overlay identifier that became hidden.</param>
    /// <param name="Generation">The timer generation counter.</param>
    private sealed record DebounceTimerState(
        OverlayPresenceTracker Tracker,
        Guid WorkspaceId,
        Guid OverlayId,
        long Generation);
}
