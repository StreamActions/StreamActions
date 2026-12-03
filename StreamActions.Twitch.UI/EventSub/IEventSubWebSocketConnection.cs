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

using StreamActions.Twitch.EventSub.Common;
using System.Net.WebSockets;

namespace StreamActions.Twitch.UI.EventSub;

/// <summary>
/// Represents an active EventSub WebSocket connection used by <see cref="EventSubConnectionPool"/>.
/// </summary>
internal interface IEventSubWebSocketConnection : IAsyncDisposable
{
    /// <summary>
    /// Receives and parses the next EventSub WebSocket message from the connection.
    /// </summary>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>An <see cref="EventSubWebsocketResult"/> describing the received message, close code, or exception.</returns>
    ValueTask<EventSubWebsocketResult> ReceiveAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Closes the EventSub WebSocket connection gracefully.
    /// </summary>
    /// <param name="closeStatus">The WebSocket close status code.</param>
    /// <param name="statusDescription">Optional close status description.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous close operation.</returns>
    ValueTask CloseAsync(
        WebSocketCloseStatus closeStatus,
        string? statusDescription,
        CancellationToken cancellationToken = default);
}
