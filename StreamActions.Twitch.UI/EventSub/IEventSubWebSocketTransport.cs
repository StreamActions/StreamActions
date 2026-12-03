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
using System.Diagnostics.CodeAnalysis;
using System.Net.WebSockets;
using TwitchEventSubClient = StreamActions.Twitch.EventSub.EventSub;

namespace StreamActions.Twitch.UI.EventSub;

/// <summary>
/// Abstracts EventSub WebSocket connection creation so <see cref="EventSubConnectionPool"/> can be tested offline.
/// </summary>
internal interface IEventSubWebSocketTransport
{
    /// <summary>
    /// Opens a new EventSub WebSocket connection.
    /// </summary>
    /// <param name="keepaliveTimeoutSeconds">Optional requested keepalive timeout in seconds (10 to 600).</param>
    /// <param name="uri">Optional WebSocket endpoint URI (such as a reconnect URL); <see langword="null"/> uses Twitch's default endpoint.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A connected <see cref="IEventSubWebSocketConnection"/>.</returns>
    ValueTask<IEventSubWebSocketConnection> ConnectAsync(
        int? keepaliveTimeoutSeconds = null,
        Uri? uri = null,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// Default <see cref="IEventSubWebSocketTransport"/> backed by <see cref="TwitchEventSubClient"/>.
/// </summary>
/// <param name="timeProvider">The <see cref="TimeProvider"/> passed to WebSocket receive deduplication.</param>
internal sealed class DefaultEventSubWebSocketTransport(TimeProvider timeProvider) : IEventSubWebSocketTransport
{
    /// <summary>
    /// Time provider used for message replay-window checks.
    /// </summary>
    private readonly TimeProvider _timeProvider = timeProvider ?? TimeProvider.System;

    /// <inheritdoc/>
    public async ValueTask<IEventSubWebSocketConnection> ConnectAsync(
        int? keepaliveTimeoutSeconds = null,
        Uri? uri = null,
        CancellationToken cancellationToken = default)
    {
        ClientWebSocket socket = await TwitchEventSubClient
            .ConnectWebsocketAsync(keepaliveTimeoutSeconds, cancellationToken, uri)
            .ConfigureAwait(false);

        return new ClientWebSocketEventSubConnection(socket, this._timeProvider);
    }

    /// <summary>
    /// Wraps a <see cref="ClientWebSocket"/> using <see cref="TwitchEventSubClient.ReceiveWebsocketMessageAsync"/>.
    /// </summary>
    /// <param name="socket">The connected client WebSocket.</param>
    /// <param name="timeProvider">The time provider for replay checks.</param>
    private sealed class ClientWebSocketEventSubConnection(
        ClientWebSocket socket,
        TimeProvider timeProvider) : IEventSubWebSocketConnection
    {
        /// <summary>
        /// Underlying <see cref="ClientWebSocket"/> instance.
        /// </summary>
        private readonly ClientWebSocket _socket = socket;

        /// <summary>
        /// Time provider forwarded to <see cref="TwitchEventSubClient.ReceiveWebsocketMessageAsync"/>.
        /// </summary>
        private readonly TimeProvider _timeProvider = timeProvider;

        /// <inheritdoc/>
        public async ValueTask<EventSubWebsocketResult> ReceiveAsync(CancellationToken cancellationToken = default) =>
            await TwitchEventSubClient
                .ReceiveWebsocketMessageAsync(this._socket, cancellationToken, this._timeProvider)
                .ConfigureAwait(false);

        /// <inheritdoc/>
        [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Socket close failures during shard teardown or reconnect must not throw.")]
        public async ValueTask CloseAsync(
            WebSocketCloseStatus closeStatus,
            string? statusDescription,
            CancellationToken cancellationToken = default)
        {
            if (this._socket.State is WebSocketState.Open or WebSocketState.CloseReceived)
            {
                try
                {
                    await this._socket.CloseAsync(closeStatus, statusDescription, cancellationToken).ConfigureAwait(false);
                }
                catch
                {
                    // Ignore close errors during teardown or reconnect handoff.
                }
            }
        }

        /// <inheritdoc/>
        public ValueTask DisposeAsync()
        {
            this._socket.Dispose();
            return ValueTask.CompletedTask;
        }
    }
}
