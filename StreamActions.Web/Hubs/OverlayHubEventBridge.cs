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

using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using StreamActions.Core.Polls;
using StreamActions.Core.Queues;
using StreamActions.Core.Raffles;
using StreamActions.Core.SongRequests;
using StreamActions.Core.Timers;
using StreamActions.Web.Overlays;
using System.Diagnostics.CodeAnalysis;

namespace StreamActions.Web.Hubs;

/// <summary>
/// Hosted service bridging <see cref="OverlayControlEvent"/>, <see cref="OverlayClipTriggerEvent"/>,
/// and live data updates from <see cref="IEventBus"/> and <see cref="ICountdownTimerService"/>
/// to connected SignalR renderers on <see cref="OverlayHub"/>.
/// </summary>
internal sealed partial class OverlayHubEventBridge : IHostedService, IDisposable
{
    /// <summary>
    /// Event bus supplying overlay control, clip trigger, and live engagement events.
    /// </summary>
    private readonly IEventBus _eventBus;

    /// <summary>
    /// SignalR hub context for <see cref="OverlayHub"/>.
    /// </summary>
    private readonly IHubContext<OverlayHub, IOverlayClient> _hubContext;

    /// <summary>
    /// Optional countdown timer service whose <see cref="ICountdownTimerService.TimerChanged"/> event is bridged to overlays.
    /// </summary>
    private readonly ICountdownTimerService? _countdownTimerService;

    /// <summary>
    /// Time provider supplying UTC timestamps for countdown projections.
    /// </summary>
    private readonly TimeProvider _timeProvider;

    /// <summary>
    /// Logger for bridge dispatch errors.
    /// </summary>
    private readonly ILogger<OverlayHubEventBridge> _logger;

    /// <summary>
    /// Subscription handle for <see cref="OverlayControlEvent"/>.
    /// </summary>
    private IDisposable? _controlSubscription;

    /// <summary>
    /// Subscription handle for <see cref="OverlayClipTriggerEvent"/>.
    /// </summary>
    private IDisposable? _clipSubscription;

    /// <summary>
    /// Subscription handle for <see cref="CounterUpdatedEvent"/>.
    /// </summary>
    private IDisposable? _counterSubscription;

    /// <summary>
    /// Subscription handle for <see cref="PollUpdatedEvent"/>.
    /// </summary>
    private IDisposable? _pollSubscription;

    /// <summary>
    /// Subscription handle for <see cref="ViewerQueueUpdatedEvent"/>.
    /// </summary>
    private IDisposable? _queueSubscription;

    /// <summary>
    /// Subscription handle for <see cref="RaffleUpdatedEvent"/>.
    /// </summary>
    private IDisposable? _raffleSubscription;

    /// <summary>
    /// Subscription handle for <see cref="SongQueueUpdatedEvent"/>.
    /// </summary>
    private IDisposable? _songQueueSubscription;

    /// <summary>
    /// Subscription handle for <see cref="OverlayEmoteBurstEvent"/>.
    /// </summary>
    private IDisposable? _emoteBurstSubscription;

    /// <summary>
    /// Subscription handle for <see cref="OverlayCupUpdatedEvent"/>.
    /// </summary>
    private IDisposable? _cupUpdatedSubscription;

    /// <summary>
    /// Subscription handle for <see cref="OverlayGoalBarUpdatedEvent"/>.
    /// </summary>
    private IDisposable? _goalBarUpdatedSubscription;

    /// <summary>
    /// Stored delegate reference for <see cref="ICountdownTimerService.TimerChanged"/> unsubscription.
    /// </summary>
    private EventHandler<CountdownTimerChangedEventArgs>? _timerChangedHandler;

    /// <summary>
    /// Tracks whether this instance has been disposed.
    /// </summary>
    private int _disposed;

    /// <summary>
    /// Initializes a new instance of the <see cref="OverlayHubEventBridge"/> class.
    /// </summary>
    /// <param name="eventBus">The event bus to subscribe to.</param>
    /// <param name="hubContext">The SignalR hub context for <see cref="OverlayHub"/>.</param>
    /// <param name="countdownTimerService">Optional countdown timer service.</param>
    /// <param name="timeProvider">Optional time provider.</param>
    /// <param name="logger">Optional logger instance.</param>
    public OverlayHubEventBridge(
        IEventBus eventBus,
        IHubContext<OverlayHub, IOverlayClient> hubContext,
        ICountdownTimerService? countdownTimerService = null,
        TimeProvider? timeProvider = null,
        ILogger<OverlayHubEventBridge>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(eventBus);
        ArgumentNullException.ThrowIfNull(hubContext);

        this._eventBus = eventBus;
        this._hubContext = hubContext;
        this._countdownTimerService = countdownTimerService;
        this._timeProvider = timeProvider ?? TimeProvider.System;
        this._logger = logger ?? NullLogger<OverlayHubEventBridge>.Instance;
    }

    /// <inheritdoc/>
    public Task StartAsync(CancellationToken cancellationToken)
    {
        this._controlSubscription = this._eventBus.Subscribe<OverlayControlEvent>(this.HandleControlEventAsync);
        this._clipSubscription = this._eventBus.Subscribe<OverlayClipTriggerEvent>(this.HandleClipTriggerEventAsync);
        this._counterSubscription = this._eventBus.Subscribe<CounterUpdatedEvent>(this.HandleCounterUpdatedAsync);
        this._pollSubscription = this._eventBus.Subscribe<PollUpdatedEvent>(this.HandlePollUpdatedAsync);
        this._queueSubscription = this._eventBus.Subscribe<ViewerQueueUpdatedEvent>(this.HandleViewerQueueUpdatedAsync);
        this._raffleSubscription = this._eventBus.Subscribe<RaffleUpdatedEvent>(this.HandleRaffleUpdatedAsync);
        this._songQueueSubscription = this._eventBus.Subscribe<SongQueueUpdatedEvent>(this.HandleSongQueueUpdatedAsync);
        this._emoteBurstSubscription = this._eventBus.Subscribe<OverlayEmoteBurstEvent>(this.HandleEmoteBurstAsync);
        this._cupUpdatedSubscription = this._eventBus.Subscribe<OverlayCupUpdatedEvent>(this.HandleCupUpdatedAsync);
        this._goalBarUpdatedSubscription = this._eventBus.Subscribe<OverlayGoalBarUpdatedEvent>(this.HandleGoalBarUpdatedAsync);

        if (this._countdownTimerService is not null)
        {
            this._timerChangedHandler = this.OnCountdownTimerChanged;
            this._countdownTimerService.TimerChanged += this._timerChangedHandler;
        }

        return Task.CompletedTask;
    }

    /// <inheritdoc/>
    public Task StopAsync(CancellationToken cancellationToken)
    {
        this.UnsubscribeAll();
        return Task.CompletedTask;
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        if (Interlocked.Exchange(ref this._disposed, 1) != 0)
        {
            return;
        }

        this.UnsubscribeAll();
    }

    /// <summary>
    /// Disposes all active event bus and timer service subscriptions.
    /// </summary>
    private void UnsubscribeAll()
    {
        this._controlSubscription?.Dispose();
        this._controlSubscription = null;
        this._clipSubscription?.Dispose();
        this._clipSubscription = null;
        this._counterSubscription?.Dispose();
        this._counterSubscription = null;
        this._pollSubscription?.Dispose();
        this._pollSubscription = null;
        this._queueSubscription?.Dispose();
        this._queueSubscription = null;
        this._raffleSubscription?.Dispose();
        this._raffleSubscription = null;
        this._songQueueSubscription?.Dispose();
        this._songQueueSubscription = null;
        this._emoteBurstSubscription?.Dispose();
        this._emoteBurstSubscription = null;
        this._cupUpdatedSubscription?.Dispose();
        this._cupUpdatedSubscription = null;
        this._goalBarUpdatedSubscription?.Dispose();
        this._goalBarUpdatedSubscription = null;

        if (this._countdownTimerService is not null && this._timerChangedHandler is not null)
        {
            this._countdownTimerService.TimerChanged -= this._timerChangedHandler;
            this._timerChangedHandler = null;
        }
    }

    /// <summary>
    /// Forwards an <see cref="OverlayControlEvent"/> to the targeted overlay or workspace SignalR group.
    /// </summary>
    /// <param name="evt">The overlay control event.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous broadcast.</returns>
    private async ValueTask HandleControlEventAsync(OverlayControlEvent evt, CancellationToken cancellationToken)
    {
        string groupName = evt.OverlayId.HasValue && evt.OverlayId.Value != Guid.Empty
            ? OverlayHub.OverlayGroupName(evt.OverlayId.Value)
            : OverlayHub.WorkspaceGroupName(evt.WorkspaceId);

        await this._hubContext.Clients
            .Group(groupName)
            .OnOverlayControlAsync(evt)
            .ConfigureAwait(false);
    }

    /// <summary>
    /// Forwards an <see cref="OverlayClipTriggerEvent"/> to connected renderers in the workspace group.
    /// </summary>
    /// <param name="evt">The raid/shoutout clip trigger event.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous broadcast.</returns>
    private async ValueTask HandleClipTriggerEventAsync(OverlayClipTriggerEvent evt, CancellationToken cancellationToken) =>
        await this._hubContext.Clients
            .Group(OverlayHub.WorkspaceGroupName(evt.WorkspaceId))
            .OnOverlayClipTriggerAsync(evt)
            .ConfigureAwait(false);

    /// <summary>
    /// Forwards a <see cref="CounterUpdatedEvent"/> to connected renderers in the workspace group.
    /// </summary>
    /// <param name="evt">The counter update event.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous broadcast.</returns>
    private async ValueTask HandleCounterUpdatedAsync(CounterUpdatedEvent evt, CancellationToken cancellationToken) =>
        await this._hubContext.Clients
            .Group(OverlayHub.WorkspaceGroupName(evt.WorkspaceId))
            .OnCounterUpdatedAsync(evt)
            .ConfigureAwait(false);

    /// <summary>
    /// Forwards a <see cref="PollUpdatedEvent"/> to connected renderers in the workspace group.
    /// </summary>
    /// <param name="evt">The poll update event.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous broadcast.</returns>
    private async ValueTask HandlePollUpdatedAsync(PollUpdatedEvent evt, CancellationToken cancellationToken) =>
        await this._hubContext.Clients
            .Group(OverlayHub.WorkspaceGroupName(evt.WorkspaceId))
            .OnPollUpdatedAsync(evt)
            .ConfigureAwait(false);

    /// <summary>
    /// Forwards a <see cref="ViewerQueueUpdatedEvent"/> to connected renderers in the workspace group.
    /// </summary>
    /// <param name="evt">The viewer queue update event.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous broadcast.</returns>
    private async ValueTask HandleViewerQueueUpdatedAsync(ViewerQueueUpdatedEvent evt, CancellationToken cancellationToken) =>
        await this._hubContext.Clients
            .Group(OverlayHub.WorkspaceGroupName(evt.WorkspaceId))
            .OnViewerQueueUpdatedAsync(evt)
            .ConfigureAwait(false);

    /// <summary>
    /// Forwards a <see cref="RaffleUpdatedEvent"/> to connected renderers in the workspace group.
    /// </summary>
    /// <param name="evt">The raffle update event.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous broadcast.</returns>
    private async ValueTask HandleRaffleUpdatedAsync(RaffleUpdatedEvent evt, CancellationToken cancellationToken) =>
        await this._hubContext.Clients
            .Group(OverlayHub.WorkspaceGroupName(evt.WorkspaceId))
            .OnRaffleUpdatedAsync(evt)
            .ConfigureAwait(false);

    /// <summary>
    /// Forwards a <see cref="SongQueueUpdatedEvent"/> to connected renderers in the workspace group.
    /// </summary>
    /// <param name="evt">The song queue update event.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous broadcast.</returns>
    private async ValueTask HandleSongQueueUpdatedAsync(SongQueueUpdatedEvent evt, CancellationToken cancellationToken) =>
        await this._hubContext.Clients
            .Group(OverlayHub.WorkspaceGroupName(evt.WorkspaceId))
            .OnSongQueueUpdatedAsync(evt)
            .ConfigureAwait(false);

    /// <summary>
    /// Forwards an <see cref="OverlayEmoteBurstEvent"/> to connected renderers in the target overlay or workspace group.
    /// </summary>
    /// <param name="evt">The Flying Emotes burst event.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous broadcast.</returns>
    private async ValueTask HandleEmoteBurstAsync(OverlayEmoteBurstEvent evt, CancellationToken cancellationToken)
    {
        string groupName = evt.OverlayId.HasValue && evt.OverlayId.Value != Guid.Empty
            ? OverlayHub.OverlayGroupName(evt.OverlayId.Value)
            : OverlayHub.WorkspaceGroupName(evt.WorkspaceId);

        await this._hubContext.Clients
            .Group(groupName)
            .OnEmoteBurstAsync(evt)
            .ConfigureAwait(false);
    }

    /// <summary>
    /// Forwards an <see cref="OverlayCupUpdatedEvent"/> to connected renderers in the target overlay or workspace group.
    /// </summary>
    /// <param name="evt">The overlay cup update event.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous broadcast.</returns>
    private async ValueTask HandleCupUpdatedAsync(OverlayCupUpdatedEvent evt, CancellationToken cancellationToken)
    {
        string groupName = evt.OverlayId.HasValue && evt.OverlayId.Value != Guid.Empty
            ? OverlayHub.OverlayGroupName(evt.OverlayId.Value)
            : OverlayHub.WorkspaceGroupName(evt.WorkspaceId);

        await this._hubContext.Clients
            .Group(groupName)
            .OnCupUpdatedAsync(evt)
            .ConfigureAwait(false);
    }

    /// <summary>
    /// Forwards an <see cref="OverlayGoalBarUpdatedEvent"/> to connected renderers in the workspace group.
    /// </summary>
    /// <param name="evt">The goal bar update event.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous broadcast.</returns>
    private async ValueTask HandleGoalBarUpdatedAsync(OverlayGoalBarUpdatedEvent evt, CancellationToken cancellationToken) =>
        await this._hubContext.Clients
            .Group(OverlayHub.WorkspaceGroupName(evt.WorkspaceId))
            .OnGoalBarUpdatedAsync(evt)
            .ConfigureAwait(false);

    /// <summary>
    /// Bridges <see cref="ICountdownTimerService.TimerChanged"/> events asynchronously to <see cref="OverlayHub"/>.
    /// </summary>
    /// <param name="sender">The event sender.</param>
    /// <param name="args">The countdown timer change details.</param>
    private void OnCountdownTimerChanged(object? sender, CountdownTimerChangedEventArgs args)
    {
        if (Volatile.Read(ref this._disposed) != 0)
        {
            return;
        }

        _ = this.BroadcastTimerChangedAsync(args);
    }

    /// <summary>
    /// Loads the latest timer snapshot and broadcasts it to connected renderers in the workspace group.
    /// </summary>
    /// <param name="args">The countdown timer change arguments.</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous broadcast.</returns>
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Background event forwarding isolates failures to prevent unhandled exceptions on timer callbacks.")]
    private async Task BroadcastTimerChangedAsync(CountdownTimerChangedEventArgs args)
    {
        try
        {
            OverlayCountdownTimerDto? dto = null;
            if (this._countdownTimerService is not null
                && !string.Equals(args.ChangeType, "Deleted", StringComparison.OrdinalIgnoreCase))
            {
                CountdownTimerSnapshot? snapshot = await this._countdownTimerService
                    .GetTimerByIdAsync(args.WorkspaceId, args.TimerId, CancellationToken.None)
                    .ConfigureAwait(false);
                if (snapshot is not null)
                {
                    dto = OverlayResolverHelper.ToCountdownTimerDto(snapshot, this._timeProvider.GetUtcNow());
                }
            }

            await this._hubContext.Clients
                .Group(OverlayHub.WorkspaceGroupName(args.WorkspaceId))
                .OnCountdownTimerChangedAsync(args.WorkspaceId, args.TimerId, args.ChangeType, dto)
                .ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            LogBridgeError(this._logger, args.WorkspaceId, ex);
        }
    }

    /// <summary>
    /// Logs a non-fatal event bridge dispatch error.
    /// </summary>
    /// <param name="logger">The logger instance.</param>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="exception">The captured exception.</param>
    [LoggerMessage(Level = LogLevel.Warning, Message = "Failed to bridge live overlay update for workspace {WorkspaceId}.")]
    private static partial void LogBridgeError(ILogger logger, Guid workspaceId, Exception exception);
}
