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
using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;

namespace StreamActions.Core.Triggers;

/// <summary>
/// Schedules <see cref="TimeProvider"/>-driven automatic hold release and TTS unmute transitions on <see cref="IAnnouncementQueueService"/>.
/// </summary>
public interface ITimedAnnouncementQueueScheduler
{
    /// <summary>
    /// Activates a queue hold reason and optionally schedules automatic clearance after <paramref name="duration"/>.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="reason">The hold reason flag(s) to activate.</param>
    /// <param name="scope">The announcement hold scope.</param>
    /// <param name="channelName">Optional channel name when <paramref name="scope"/> is channel-scoped.</param>
    /// <param name="duration">Optional duration after which the hold is automatically cleared.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous operation.</returns>
    ValueTask PauseQueueAsync(
        Guid workspaceId,
        QueuePauseReason reason,
        AnnouncementHoldScope scope = AnnouncementHoldScope.All,
        string? channelName = null,
        TimeSpan? duration = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Clears a queue hold reason and cancels any pending auto-resume timer for the same key.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="reason">The hold reason flag(s) to clear.</param>
    /// <param name="scope">The announcement hold scope.</param>
    /// <param name="channelName">Optional channel name when <paramref name="scope"/> is channel-scoped.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous operation.</returns>
    ValueTask ResumeQueueAsync(
        Guid workspaceId,
        QueuePauseReason reason,
        AnnouncementHoldScope scope = AnnouncementHoldScope.All,
        string? channelName = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Toggles a queue hold reason: clears it if currently active, or activates it (with optional <paramref name="duration"/> auto-resume) if inactive.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="reason">The hold reason flag(s) to toggle.</param>
    /// <param name="scope">The announcement hold scope.</param>
    /// <param name="channelName">Optional channel name when <paramref name="scope"/> is channel-scoped.</param>
    /// <param name="duration">Optional duration when pausing.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns><see langword="true"/> if the hold is now active (paused); <see langword="false"/> if cleared (resumed).</returns>
    ValueTask<bool> TogglePauseQueueAsync(
        Guid workspaceId,
        QueuePauseReason reason,
        AnnouncementHoldScope scope = AnnouncementHoldScope.All,
        string? channelName = null,
        TimeSpan? duration = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Sets TTS mute state for a workspace and optionally schedules automatic unmuting after <paramref name="duration"/>.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="isMuted"><see langword="true"/> to mute TTS; <see langword="false"/> to unmute.</param>
    /// <param name="duration">Optional duration after which TTS is automatically unmuted when <paramref name="isMuted"/> is <see langword="true"/>.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous operation.</returns>
    ValueTask SetTtsMutedAsync(
        Guid workspaceId,
        bool isMuted,
        TimeSpan? duration = null,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// Thread-safe <see cref="TimeProvider"/>-driven implementation of <see cref="ITimedAnnouncementQueueScheduler"/>.
/// </summary>
public sealed partial class TimedAnnouncementQueueScheduler : ITimedAnnouncementQueueScheduler, IDisposable
{
    /// <summary>
    /// Underlying announcement queue service.
    /// </summary>
    private readonly IAnnouncementQueueService _queueService;

    /// <summary>
    /// Time provider creating deterministic timers for auto-resume and auto-unmute.
    /// </summary>
    private readonly TimeProvider _timeProvider;

    /// <summary>
    /// Logger for background timer callback diagnostics.
    /// </summary>
    private readonly ILogger<TimedAnnouncementQueueScheduler> _logger;

    /// <summary>
    /// Active scheduled hold-clearance timers keyed by workspace, reason, scope, and normalized channel.
    /// </summary>
    private readonly ConcurrentDictionary<ScheduledHoldKey, TimerEntry> _holdTimers = new();

    /// <summary>
    /// Active scheduled TTS unmute timers keyed by workspace identifier.
    /// </summary>
    private readonly ConcurrentDictionary<Guid, TimerEntry> _muteTimers = new();

    /// <summary>
    /// Monotonic generation counter preventing superseded timer callbacks from mutating newer state.
    /// </summary>
    private long _nextGeneration;

    /// <summary>
    /// Tracks whether this scheduler has been disposed.
    /// </summary>
    private int _disposed;

    /// <summary>
    /// Initializes a new instance of the <see cref="TimedAnnouncementQueueScheduler"/> class.
    /// </summary>
    /// <param name="queueService">The announcement queue service.</param>
    /// <param name="timeProvider">Optional time provider; defaults to <see cref="TimeProvider.System"/>.</param>
    /// <param name="logger">Optional logger instance.</param>
    public TimedAnnouncementQueueScheduler(
        IAnnouncementQueueService queueService,
        TimeProvider? timeProvider = null,
        ILogger<TimedAnnouncementQueueScheduler>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(queueService);

        this._queueService = queueService;
        this._timeProvider = timeProvider ?? TimeProvider.System;
        this._logger = logger ?? NullLogger<TimedAnnouncementQueueScheduler>.Instance;
    }

    /// <inheritdoc/>
    public async ValueTask PauseQueueAsync(
        Guid workspaceId,
        QueuePauseReason reason,
        AnnouncementHoldScope scope = AnnouncementHoldScope.All,
        string? channelName = null,
        TimeSpan? duration = null,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref this._disposed) != 0, this);

        string normalizedChannel = NormalizeChannel(channelName);
        string? effectiveChannel = normalizedChannel.Length > 0 ? normalizedChannel : null;
        ScheduledHoldKey key = new(workspaceId, reason, scope, normalizedChannel);

        this.CancelHoldTimer(key);

        await this._queueService
            .SetHoldReasonAsync(workspaceId, reason, scope, effectiveChannel, cancellationToken)
            .ConfigureAwait(false);

        if (duration is TimeSpan delay && delay > TimeSpan.Zero)
        {
            long generation = Interlocked.Increment(ref this._nextGeneration);
            ScheduledHoldTimerState state = new(this, key, effectiveChannel, generation);
            ITimer timer = this._timeProvider.CreateTimer(
                static rawState => ((ScheduledHoldTimerState)rawState!).OnElapsed(),
                state,
                delay,
                Timeout.InfiniteTimeSpan);
            this._holdTimers[key] = new TimerEntry(generation, timer);
        }
    }

    /// <inheritdoc/>
    public async ValueTask ResumeQueueAsync(
        Guid workspaceId,
        QueuePauseReason reason,
        AnnouncementHoldScope scope = AnnouncementHoldScope.All,
        string? channelName = null,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref this._disposed) != 0, this);

        string normalizedChannel = NormalizeChannel(channelName);
        string? effectiveChannel = normalizedChannel.Length > 0 ? normalizedChannel : null;
        ScheduledHoldKey key = new(workspaceId, reason, scope, normalizedChannel);

        this.CancelHoldTimer(key);

        await this._queueService
            .ClearHoldReasonAsync(workspaceId, reason, scope, effectiveChannel, cancellationToken)
            .ConfigureAwait(false);
    }

    /// <inheritdoc/>
    public async ValueTask<bool> TogglePauseQueueAsync(
        Guid workspaceId,
        QueuePauseReason reason,
        AnnouncementHoldScope scope = AnnouncementHoldScope.All,
        string? channelName = null,
        TimeSpan? duration = null,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref this._disposed) != 0, this);

        string normalizedChannel = NormalizeChannel(channelName);
        string? effectiveChannel = normalizedChannel.Length > 0 ? normalizedChannel : null;

        QueuePauseReason active = await this._queueService
            .GetActiveHoldReasonsAsync(workspaceId, scope, effectiveChannel, cancellationToken)
            .ConfigureAwait(false);

        if ((active & reason) != 0)
        {
            await this.ResumeQueueAsync(workspaceId, reason, scope, effectiveChannel, cancellationToken).ConfigureAwait(false);
            return false;
        }

        await this.PauseQueueAsync(workspaceId, reason, scope, effectiveChannel, duration, cancellationToken).ConfigureAwait(false);
        return true;
    }

    /// <inheritdoc/>
    public async ValueTask SetTtsMutedAsync(
        Guid workspaceId,
        bool isMuted,
        TimeSpan? duration = null,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref this._disposed) != 0, this);

        this.CancelMuteTimer(workspaceId);

        await this._queueService
            .SetTtsMutedAsync(workspaceId, isMuted, cancellationToken)
            .ConfigureAwait(false);

        if (isMuted && duration is TimeSpan delay && delay > TimeSpan.Zero)
        {
            long generation = Interlocked.Increment(ref this._nextGeneration);
            ScheduledMuteTimerState state = new(this, workspaceId, generation);
            ITimer timer = this._timeProvider.CreateTimer(
                static rawState => ((ScheduledMuteTimerState)rawState!).OnElapsed(),
                state,
                delay,
                Timeout.InfiniteTimeSpan);
            this._muteTimers[workspaceId] = new TimerEntry(generation, timer);
        }
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        if (Interlocked.Exchange(ref this._disposed, 1) != 0)
        {
            return;
        }

        foreach (ScheduledHoldKey key in this._holdTimers.Keys)
        {
            this.CancelHoldTimer(key);
        }

        foreach (Guid key in this._muteTimers.Keys)
        {
            this.CancelMuteTimer(key);
        }
    }

    /// <summary>
    /// Logs an unexpected failure inside an automatic queue resume or unmute timer callback.
    /// </summary>
    [LoggerMessage(Level = LogLevel.Warning, Message = "Scheduled announcement queue auto-resume/unmute failed for workspace {WorkspaceId}.")]
    private static partial void LogScheduledCallbackFailure(ILogger logger, Guid workspaceId, Exception exception);

    /// <summary>
    /// Cancels and disposes an existing hold timer for <paramref name="key"/>, if present.
    /// </summary>
    private void CancelHoldTimer(ScheduledHoldKey key)
    {
        if (this._holdTimers.TryRemove(key, out TimerEntry? entry))
        {
            entry.Timer.Dispose();
        }
    }

    /// <summary>
    /// Cancels and disposes an existing TTS mute timer for <paramref name="workspaceId"/>, if present.
    /// </summary>
    private void CancelMuteTimer(Guid workspaceId)
    {
        if (this._muteTimers.TryRemove(workspaceId, out TimerEntry? entry))
        {
            entry.Timer.Dispose();
        }
    }

    /// <summary>
    /// Executes hold clearance when a hold timer elapses.
    /// </summary>
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Timer callbacks must catch and log exceptions rather than crashing background timer threads.")]
    private async Task OnHoldTimerElapsedAsync(ScheduledHoldTimerState state)
    {
        if (Volatile.Read(ref this._disposed) != 0)
        {
            return;
        }

        if (!this._holdTimers.TryGetValue(state.Key, out TimerEntry? entry) || entry.Generation != state.Generation)
        {
            return;
        }

        if (this._holdTimers.TryRemove(state.Key, out TimerEntry? removed))
        {
            removed.Timer.Dispose();
        }

        try
        {
            await this._queueService
                .ClearHoldReasonAsync(
                    state.Key.WorkspaceId,
                    state.Key.Reason,
                    state.Key.Scope,
                    state.EffectiveChannel,
                    CancellationToken.None)
                .ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            LogScheduledCallbackFailure(this._logger, state.Key.WorkspaceId, ex);
        }
    }

    /// <summary>
    /// Executes TTS unmute when a mute timer elapses.
    /// </summary>
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Timer callbacks must catch and log exceptions rather than crashing background timer threads.")]
    private async Task OnMuteTimerElapsedAsync(ScheduledMuteTimerState state)
    {
        if (Volatile.Read(ref this._disposed) != 0)
        {
            return;
        }

        if (!this._muteTimers.TryGetValue(state.WorkspaceId, out TimerEntry? entry) || entry.Generation != state.Generation)
        {
            return;
        }

        if (this._muteTimers.TryRemove(state.WorkspaceId, out TimerEntry? removed))
        {
            removed.Timer.Dispose();
        }

        try
        {
            await this._queueService
                .SetTtsMutedAsync(state.WorkspaceId, isMuted: false, CancellationToken.None)
                .ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            LogScheduledCallbackFailure(this._logger, state.WorkspaceId, ex);
        }
    }

    /// <summary>
    /// Normalizes an optional channel name for dictionary keying.
    /// </summary>
    private static string NormalizeChannel(string? channelName) =>
        string.IsNullOrWhiteSpace(channelName) ? string.Empty : channelName.Trim().ToUpperInvariant();

    /// <summary>
    /// Dictionary key uniquely identifying a scheduled hold timer.
    /// </summary>
    private readonly record struct ScheduledHoldKey(
        Guid WorkspaceId,
        QueuePauseReason Reason,
        AnnouncementHoldScope Scope,
        string NormalizedChannel);

    /// <summary>
    /// Pairs a generation token with its active <see cref="ITimer"/>.
    /// </summary>
    private sealed record TimerEntry(long Generation, ITimer Timer);

    /// <summary>
    /// Callback state for a scheduled hold auto-resume timer.
    /// </summary>
    private sealed class ScheduledHoldTimerState(
        TimedAnnouncementQueueScheduler owner,
        ScheduledHoldKey key,
        string? effectiveChannel,
        long generation)
    {
        /// <summary>Gets the target hold key.</summary>
        public ScheduledHoldKey Key { get; } = key;

        /// <summary>Gets the optional normalized channel name.</summary>
        public string? EffectiveChannel { get; } = effectiveChannel;

        /// <summary>Gets the generation token.</summary>
        public long Generation { get; } = generation;

        /// <summary>Invokes the owner hold-clearance handler.</summary>
        public void OnElapsed() => _ = owner.OnHoldTimerElapsedAsync(this);
    }

    /// <summary>
    /// Callback state for a scheduled TTS unmute timer.
    /// </summary>
    private sealed class ScheduledMuteTimerState(
        TimedAnnouncementQueueScheduler owner,
        Guid workspaceId,
        long generation)
    {
        /// <summary>Gets the target workspace identifier.</summary>
        public Guid WorkspaceId { get; } = workspaceId;

        /// <summary>Gets the generation token.</summary>
        public long Generation { get; } = generation;

        /// <summary>Invokes the owner TTS unmute handler.</summary>
        public void OnElapsed() => _ = owner.OnMuteTimerElapsedAsync(this);
    }
}
