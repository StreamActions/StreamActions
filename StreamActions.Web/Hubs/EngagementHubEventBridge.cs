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
using StreamActions.Core.Betting;
using StreamActions.Core.Polls;
using StreamActions.Core.Queues;
using StreamActions.Core.Raffles;
using StreamActions.Core.SongRequests;
using System.Text.Json;

namespace StreamActions.Web.Hubs;

/// <summary>
/// Hosted service forwarding <see cref="ViewerQueueUpdatedEvent"/> notifications from <see cref="IEventBus"/>
/// to connected SignalR clients in the target workspace group on <see cref="EngagementHub"/>.
/// </summary>
internal sealed class EngagementHubEventBridge : IHostedService, IDisposable
{
    /// <summary>
    /// Cached JSON serializer options configured with camelCase property naming.
    /// </summary>
    private static readonly JsonSerializerOptions _jsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    /// <summary>
    /// The event bus supplying engagement update events.
    /// </summary>
    private readonly IEventBus _eventBus;

    /// <summary>
    /// The SignalR hub context for <see cref="EngagementHub"/>.
    /// </summary>
    private readonly IHubContext<EngagementHub, IEngagementClient> _hubContext;

    /// <summary>
    /// Active subscription handle for <see cref="ViewerQueueUpdatedEvent"/>, or <see langword="null"/> when stopped.
    /// </summary>
    private IDisposable? _queueSubscription;

    /// <summary>
    /// Active subscription handle for <see cref="PollUpdatedEvent"/>, or <see langword="null"/> when stopped.
    /// </summary>
    private IDisposable? _pollSubscription;

    /// <summary>
    /// Active subscription handle for <see cref="SongQueueUpdatedEvent"/>, or <see langword="null"/> when stopped.
    /// </summary>
    private IDisposable? _songQueueSubscription;

    /// <summary>
    /// Active subscription handle for <see cref="RaffleUpdatedEvent"/>, or <see langword="null"/> when stopped.
    /// </summary>
    private IDisposable? _raffleSubscription;

    /// <summary>
    /// Active subscription handle for <see cref="RaffleWinnerChatMessageEvent"/>, or <see langword="null"/> when stopped.
    /// </summary>
    private IDisposable? _raffleWinnerChatSubscription;

    /// <summary>
    /// Active subscription handle for <see cref="BettingPoolUpdatedEvent"/>, or <see langword="null"/> when stopped.
    /// </summary>
    private IDisposable? _bettingPoolSubscription;

    /// <summary>
    /// Initializes a new instance of the <see cref="EngagementHubEventBridge"/> class.
    /// </summary>
    /// <param name="eventBus">The event bus to subscribe to.</param>
    /// <param name="hubContext">The SignalR hub context for <see cref="EngagementHub"/>.</param>
    public EngagementHubEventBridge(
        IEventBus eventBus,
        IHubContext<EngagementHub, IEngagementClient> hubContext)
    {
        ArgumentNullException.ThrowIfNull(eventBus);
        ArgumentNullException.ThrowIfNull(hubContext);

        this._eventBus = eventBus;
        this._hubContext = hubContext;
    }

    /// <inheritdoc/>
    public Task StartAsync(CancellationToken cancellationToken)
    {
        this._queueSubscription = this._eventBus.Subscribe<ViewerQueueUpdatedEvent>(this.HandleViewerQueueUpdatedAsync);
        this._pollSubscription = this._eventBus.Subscribe<PollUpdatedEvent>(this.HandlePollUpdatedAsync);
        this._songQueueSubscription = this._eventBus.Subscribe<SongQueueUpdatedEvent>(this.HandleSongQueueUpdatedAsync);
        this._raffleSubscription = this._eventBus.Subscribe<RaffleUpdatedEvent>(this.HandleRaffleUpdatedAsync);
        this._raffleWinnerChatSubscription = this._eventBus.Subscribe<RaffleWinnerChatMessageEvent>(this.HandleRaffleWinnerChatMessageAsync);
        this._bettingPoolSubscription = this._eventBus.Subscribe<BettingPoolUpdatedEvent>(this.HandleBettingPoolUpdatedAsync);
        return Task.CompletedTask;
    }

    /// <inheritdoc/>
    public Task StopAsync(CancellationToken cancellationToken)
    {
        this._queueSubscription?.Dispose();
        this._queueSubscription = null;
        this._pollSubscription?.Dispose();
        this._pollSubscription = null;
        this._songQueueSubscription?.Dispose();
        this._songQueueSubscription = null;
        this._raffleSubscription?.Dispose();
        this._raffleSubscription = null;
        this._raffleWinnerChatSubscription?.Dispose();
        this._raffleWinnerChatSubscription = null;
        this._bettingPoolSubscription?.Dispose();
        this._bettingPoolSubscription = null;
        return Task.CompletedTask;
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        this._queueSubscription?.Dispose();
        this._queueSubscription = null;
        this._pollSubscription?.Dispose();
        this._pollSubscription = null;
        this._songQueueSubscription?.Dispose();
        this._songQueueSubscription = null;
        this._raffleSubscription?.Dispose();
        this._raffleSubscription = null;
        this._raffleWinnerChatSubscription?.Dispose();
        this._raffleWinnerChatSubscription = null;
        this._bettingPoolSubscription?.Dispose();
        this._bettingPoolSubscription = null;
    }

    /// <summary>
    /// Serializes a <see cref="ViewerQueueUpdatedEvent"/> to camelCase JSON and broadcasts it to the workspace SignalR group.
    /// </summary>
    /// <param name="evt">The viewer queue update event.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous broadcast.</returns>
    private async ValueTask HandleViewerQueueUpdatedAsync(
        ViewerQueueUpdatedEvent evt,
        CancellationToken cancellationToken)
    {
        string json = JsonSerializer.Serialize(evt, _jsonOptions);
        await this._hubContext.Clients
            .Group(EngagementHub.WorkspaceGroupName(evt.WorkspaceId))
            .OnViewerQueueUpdatedAsync(json)
            .ConfigureAwait(false);
    }

    /// <summary>
    /// Serializes a <see cref="PollUpdatedEvent"/> to camelCase JSON and broadcasts it to the workspace SignalR group.
    /// </summary>
    /// <param name="evt">The poll update event.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous broadcast.</returns>
    private async ValueTask HandlePollUpdatedAsync(
        PollUpdatedEvent evt,
        CancellationToken cancellationToken)
    {
        string json = JsonSerializer.Serialize(evt, _jsonOptions);
        await this._hubContext.Clients
            .Group(EngagementHub.WorkspaceGroupName(evt.WorkspaceId))
            .OnPollUpdatedAsync(json)
            .ConfigureAwait(false);
    }

    /// <summary>
    /// Serializes a <see cref="SongQueueUpdatedEvent"/> to camelCase JSON and broadcasts it to the workspace SignalR group.
    /// </summary>
    /// <param name="evt">The song queue update event.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous broadcast.</returns>
    private async ValueTask HandleSongQueueUpdatedAsync(
        SongQueueUpdatedEvent evt,
        CancellationToken cancellationToken)
    {
        string json = JsonSerializer.Serialize(evt, _jsonOptions);
        await this._hubContext.Clients
            .Group(EngagementHub.WorkspaceGroupName(evt.WorkspaceId))
            .OnSongQueueUpdatedAsync(json)
            .ConfigureAwait(false);
    }

    /// <summary>
    /// Serializes a <see cref="RaffleUpdatedEvent"/> to camelCase JSON and broadcasts it to the workspace SignalR group.
    /// </summary>
    /// <param name="evt">The raffle update event.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous broadcast.</returns>
    private async ValueTask HandleRaffleUpdatedAsync(
        RaffleUpdatedEvent evt,
        CancellationToken cancellationToken)
    {
        string json = JsonSerializer.Serialize(evt, _jsonOptions);
        await this._hubContext.Clients
            .Group(EngagementHub.WorkspaceGroupName(evt.WorkspaceId))
            .OnRaffleUpdatedAsync(json)
            .ConfigureAwait(false);
    }

    /// <summary>
    /// Serializes a <see cref="RaffleWinnerChatMessageEvent"/> to camelCase JSON and broadcasts it to the workspace SignalR group.
    /// </summary>
    /// <param name="evt">The raffle winner chat message event.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous broadcast.</returns>
    private async ValueTask HandleRaffleWinnerChatMessageAsync(
        RaffleWinnerChatMessageEvent evt,
        CancellationToken cancellationToken)
    {
        string json = JsonSerializer.Serialize(evt, _jsonOptions);
        await this._hubContext.Clients
            .Group(EngagementHub.WorkspaceGroupName(evt.WorkspaceId))
            .OnRaffleWinnerChatMessageAsync(json)
            .ConfigureAwait(false);
    }

    /// <summary>
    /// Serializes a <see cref="BettingPoolUpdatedEvent"/> to camelCase JSON and broadcasts it to the workspace SignalR group.
    /// </summary>
    /// <param name="evt">The betting pool update event.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous broadcast.</returns>
    private async ValueTask HandleBettingPoolUpdatedAsync(
        BettingPoolUpdatedEvent evt,
        CancellationToken cancellationToken)
    {
        string json = JsonSerializer.Serialize(evt, _jsonOptions);
        await this._hubContext.Clients
            .Group(EngagementHub.WorkspaceGroupName(evt.WorkspaceId))
            .OnBettingPoolUpdatedAsync(json)
            .ConfigureAwait(false);
    }
}
