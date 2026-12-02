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
using System.Text.Json;

namespace StreamActions.Web.Hubs;

/// <summary>
/// Hosted service that forwards <see cref="ModerationEvent"/> notifications from <see cref="IEventBus"/>
/// to connected SignalR clients in the affected workspace group on <see cref="ModerationHub"/>.
/// </summary>
internal sealed class ModerationHubEventBridge : IHostedService, IDisposable
{
    /// <summary>
    /// Cached JSON serializer options configured with camelCase property naming for moderation event payloads.
    /// </summary>
    private static readonly JsonSerializerOptions _jsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    /// <summary>
    /// The event bus used to subscribe to moderation events.
    /// </summary>
    private readonly IEventBus _eventBus;

    /// <summary>
    /// The SignalR hub context for <see cref="ModerationHub"/>.
    /// </summary>
    private readonly IHubContext<ModerationHub, IModerationClient> _hubContext;

    /// <summary>
    /// The active event bus subscription handle, or <see langword="null"/> when stopped.
    /// </summary>
    private IDisposable? _subscription;

    /// <summary>
    /// Initializes a new instance of the <see cref="ModerationHubEventBridge"/> class.
    /// </summary>
    /// <param name="eventBus">The event bus to subscribe to.</param>
    /// <param name="hubContext">The SignalR hub context for <see cref="ModerationHub"/>.</param>
    public ModerationHubEventBridge(
        IEventBus eventBus,
        IHubContext<ModerationHub, IModerationClient> hubContext)
    {
        ArgumentNullException.ThrowIfNull(eventBus);
        ArgumentNullException.ThrowIfNull(hubContext);

        this._eventBus = eventBus;
        this._hubContext = hubContext;
    }

    /// <inheritdoc/>
    public Task StartAsync(CancellationToken cancellationToken)
    {
        this._subscription = this._eventBus.Subscribe<ModerationEvent>(this.HandleModerationEventAsync);
        return Task.CompletedTask;
    }

    /// <inheritdoc/>
    public Task StopAsync(CancellationToken cancellationToken)
    {
        this._subscription?.Dispose();
        this._subscription = null;
        return Task.CompletedTask;
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        this._subscription?.Dispose();
        this._subscription = null;
    }

    /// <summary>
    /// Serializes a <see cref="ModerationEvent"/> to camelCase JSON and forwards it to the target workspace SignalR group.
    /// </summary>
    /// <param name="evt">The moderation event.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous broadcast.</returns>
    private async ValueTask HandleModerationEventAsync(
        ModerationEvent evt,
        CancellationToken cancellationToken)
    {
        string json = JsonSerializer.Serialize(evt, _jsonOptions);
        await this._hubContext.Clients
            .Group(ModerationHub.WorkspaceGroupName(evt.WorkspaceId))
            .OnModerationEventAsync(json)
            .ConfigureAwait(false);
    }
}
