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

using StreamActions.Common.Attributes;
using StreamActions.Integrations.Common;
using System.Collections.Specialized;
using System.Net.WebSockets;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace StreamActions.Integrations.Tips.TipeeeStream;

/// <summary>
/// Realtime TipeeeStream Socket.IO v2 (Engine.IO v3) client that performs two-step endpoint discovery
/// and emits <c>join-room</c> on every initial connect and reconnect.
/// </summary>
[DocParser("TipeeeStream Socket.IO API", 288, "https://api.tipeeestream.com/api-doc/socketio", "tipeeestream/TipeeeStreamParser")]
public sealed class TipeeeStreamSocketClient : IAsyncDisposable
{
    /// <summary>
    /// Represents the payload sent with the Socket.IO <c>join-room</c> frame.
    /// </summary>
    private sealed record JoinRoomPayload
    {
        /// <summary>
        /// Gets the TipeeeStream room identifier (API key).
        /// </summary>
        [JsonPropertyName("room")]
        public string? Room { get; init; }

        /// <summary>
        /// Gets the optional TipeeeStream channel username.
        /// </summary>
        [JsonPropertyName("username")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? Username { get; init; }
    }

    /// <summary>
    /// REST discovery client used to resolve dynamic Socket.IO hosts and ports.
    /// </summary>
    private readonly TipeeeStreamClient _apiClient;

    /// <summary>
    /// Underlying Socket.IO v2 framing client pinned to Engine.IO v3.
    /// </summary>
    private readonly SocketIoV2Client _socketClient;

    /// <summary>
    /// Optional custom endpoint builder transforming discovered host/port metadata into a WebSocket URI.
    /// </summary>
    private readonly Func<TipeeeStreamSocketEndpoint, Uri> _endpointUriBuilder;

    /// <summary>
    /// Stored delegate for <see cref="SocketIoV2Client.EventReceived"/> enabling symmetric unsubscription.
    /// </summary>
    private readonly EventHandler<SocketIoPacketEventArgs> _eventHandler;

    /// <summary>
    /// Stored delegate for <see cref="SocketIoV2Client.ErrorReceived"/> enabling symmetric unsubscription.
    /// </summary>
    private readonly EventHandler<SocketIoErrorEventArgs> _errorHandler;

    /// <summary>
    /// Stored delegate for <see cref="SocketIoV2Client.Closed"/> enabling symmetric unsubscription.
    /// </summary>
    private readonly EventHandler<EngineIoClosedEventArgs> _closedHandler;

    /// <summary>
    /// Most recently supplied API key for <see cref="ReconnectAsync"/> calls.
    /// </summary>
    private string? _activeApiKey;

    /// <summary>
    /// Most recently supplied username for <see cref="ReconnectAsync"/> calls.
    /// </summary>
    private string? _activeUsername;

    /// <summary>
    /// Total count of <c>join-room</c> packets emitted during the lifetime of this client instance.
    /// </summary>
    private int _joinRoomEmitCount;

    /// <summary>
    /// Tracks whether this client has been disposed (<c>1</c> when disposed).
    /// </summary>
    private int _disposed;

    /// <summary>
    /// Initializes a new instance of the <see cref="TipeeeStreamSocketClient"/> class.
    /// </summary>
    /// <param name="apiClient">The REST client used to discover the dynamic Socket.IO endpoint.</param>
    /// <param name="timeProvider">Optional clock used for Engine.IO heartbeat scheduling.</param>
    /// <param name="webSocketFactory">Optional factory creating <see cref="ClientWebSocket"/> instances for offline testing.</param>
    /// <param name="endpointUriBuilder">Optional builder overriding how discovered endpoints map to WebSocket URIs.</param>
    /// <param name="maxMessageBytes">Maximum allowed inbound message size in bytes.</param>
    /// <param name="receiveBufferBytes">Chunk size rented from pooled memory per receive iteration.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="apiClient"/> is <see langword="null"/>.</exception>
    public TipeeeStreamSocketClient(
        TipeeeStreamClient apiClient,
        TimeProvider? timeProvider = null,
        Func<ClientWebSocket>? webSocketFactory = null,
        Func<TipeeeStreamSocketEndpoint, Uri>? endpointUriBuilder = null,
        int maxMessageBytes = EngineIoV3Client.DefaultMaxMessageBytes,
        int receiveBufferBytes = EngineIoV3Client.DefaultReceiveBufferBytes)
    {
        ArgumentNullException.ThrowIfNull(apiClient);

        this._apiClient = apiClient;
        bool useTls = string.Equals(apiClient.ApiBaseUri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase);
        this._endpointUriBuilder = endpointUriBuilder ?? (endpoint => endpoint.ToWebSocketUri(useTls));
        this._socketClient = new(timeProvider, webSocketFactory, maxMessageBytes, receiveBufferBytes);
        this._eventHandler = this.OnSocketEventReceived;
        this._errorHandler = this.OnSocketErrorReceived;
        this._closedHandler = this.OnSocketClosed;
        this._socketClient.EventReceived += this._eventHandler;
        this._socketClient.ErrorReceived += this._errorHandler;
        this._socketClient.Closed += this._closedHandler;
    }

    /// <summary>
    /// Raised whenever a TipeeeStream donation event arrives via Socket.IO <c>new-event</c>.
    /// </summary>
    public event EventHandler<TipeeeStreamEventArgs>? DonationReceived;

    /// <summary>
    /// Raised when the underlying Socket.IO client emits a protocol error packet.
    /// </summary>
    public event EventHandler<SocketIoErrorEventArgs>? ErrorReceived;

    /// <summary>
    /// Raised when the underlying WebSocket transport closes.
    /// </summary>
    public event EventHandler<EngineIoClosedEventArgs>? Closed;

    /// <summary>
    /// Gets the latest discovered socket endpoint, if connected at least once.
    /// </summary>
    public TipeeeStreamSocketEndpoint? DiscoveredEndpoint { get; private set; }

    /// <summary>
    /// Gets a value indicating whether the underlying WebSocket is currently open.
    /// </summary>
    public bool IsConnected => this._socketClient.IsConnected;

    /// <summary>
    /// Gets the server-assigned Engine.IO v3 session identifier.
    /// </summary>
    public string? SessionId => this._socketClient.SessionId;

    /// <summary>
    /// Gets the total number of <c>join-room</c> events emitted across initial connects and reconnects.
    /// </summary>
    public int JoinRoomEmitCount => Volatile.Read(ref this._joinRoomEmitCount);

    /// <summary>
    /// Discovers the dynamic socket endpoint, connects with <c>access_token</c>, and emits <c>join-room</c>.
    /// </summary>
    /// <param name="apiKey">The TipeeeStream API key used for both <c>access_token</c> and <c>join-room</c>.</param>
    /// <param name="username">Optional TipeeeStream channel username included in <c>join-room</c>.</param>
    /// <param name="cancellationToken">A token to cancel discovery or connection setup.</param>
    /// <returns>A task representing connection and room-join completion.</returns>
    /// <exception cref="ObjectDisposedException">Thrown when this client has already been disposed.</exception>
    /// <exception cref="ArgumentException">Thrown when <paramref name="apiKey"/> is null, empty, or whitespace.</exception>
    public async Task ConnectAsync(string apiKey, string? username = null, CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref this._disposed) == 1, this);
        ArgumentException.ThrowIfNullOrWhiteSpace(apiKey);

        string trimmedApiKey = apiKey.Trim();
        string? trimmedUsername = string.IsNullOrWhiteSpace(username) ? null : username.Trim();

        this._activeApiKey = trimmedApiKey;
        this._activeUsername = trimmedUsername;

        await this.DiscoverConnectAndJoinAsync(trimmedApiKey, trimmedUsername, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Disconnects any active socket, re-runs endpoint discovery, reconnects, and emits <c>join-room</c> again.
    /// </summary>
    /// <param name="cancellationToken">A token to cancel reconnection.</param>
    /// <returns>A task representing reconnection and room-join completion.</returns>
    /// <exception cref="ObjectDisposedException">Thrown when this client has already been disposed.</exception>
    /// <exception cref="InvalidOperationException">Thrown when <see cref="ConnectAsync"/> has not been called previously.</exception>
    public async Task ReconnectAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref this._disposed) == 1, this);

        string? apiKey = this._activeApiKey;
        if (string.IsNullOrWhiteSpace(apiKey))
        {
            throw new InvalidOperationException("ConnectAsync must be called before ReconnectAsync.");
        }

        await this._socketClient.DisconnectAsync(cancellationToken).ConfigureAwait(false);
        await this.DiscoverConnectAndJoinAsync(apiKey, this._activeUsername, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Gracefully disconnects the underlying Socket.IO v2 transport.
    /// </summary>
    /// <param name="cancellationToken">A token to cancel disconnection.</param>
    /// <returns>A task representing disconnect completion.</returns>
    public Task DisconnectAsync(CancellationToken cancellationToken = default) =>
        this._socketClient.DisconnectAsync(cancellationToken);

    /// <summary>
    /// Unsubscribes internal event handlers and disposes the underlying Socket.IO v2 client.
    /// </summary>
    /// <returns>A <see cref="ValueTask"/> representing asynchronous disposal.</returns>
    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref this._disposed, 1) == 1)
        {
            return;
        }

        this._socketClient.EventReceived -= this._eventHandler;
        this._socketClient.ErrorReceived -= this._errorHandler;
        this._socketClient.Closed -= this._closedHandler;
        await this._socketClient.DisposeAsync().ConfigureAwait(false);
    }

    /// <summary>
    /// Executes endpoint discovery, Engine.IO v3 WebSocket connection, and mandatory <c>join-room</c> emission.
    /// </summary>
    /// <param name="apiKey">The trimmed TipeeeStream API key.</param>
    /// <param name="username">The optional trimmed channel username.</param>
    /// <param name="cancellationToken">A token to cancel discovery, connection, or room join.</param>
    private async Task DiscoverConnectAndJoinAsync(string apiKey, string? username, CancellationToken cancellationToken)
    {
        TipeeeStreamSocketEndpoint endpoint = await this._apiClient.DiscoverSocketEndpointAsync(cancellationToken).ConfigureAwait(false);
        this.DiscoveredEndpoint = endpoint;

        Uri socketUri = this._endpointUriBuilder(endpoint);
        NameValueCollection queryParameters = new()
        {
            ["access_token"] = apiKey
        };

        await this._socketClient.ConnectAsync(socketUri, queryParameters, cancellationToken).ConfigureAwait(false);

        JoinRoomPayload payload = new()
        {
            Room = apiKey,
            Username = username
        };

        await this._socketClient.EmitAsync("join-room", payload, cancellationToken: cancellationToken).ConfigureAwait(false);
        _ = Interlocked.Increment(ref this._joinRoomEmitCount);
    }

    /// <summary>
    /// Processes inbound Socket.IO v2 events and emits <see cref="DonationReceived"/> for donation <c>new-event</c> frames.
    /// </summary>
    /// <param name="sender">The source <see cref="SocketIoV2Client"/>.</param>
    /// <param name="eventArgs">The received event packet arguments.</param>
    private void OnSocketEventReceived(object? sender, SocketIoPacketEventArgs eventArgs)
    {
        SocketIoPacket packet = eventArgs.Packet;
        if (!string.Equals(packet.EventName, "new-event", StringComparison.OrdinalIgnoreCase)
            || packet.Payload is not JsonElement payload
            || payload.ValueKind != JsonValueKind.Object)
        {
            return;
        }

        TipeeeStreamEvent? parsed = TipeeeStreamEvent.FromJsonElement(payload);
        if (parsed is null || !string.Equals(parsed.Type, "donation", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        this.DonationReceived?.Invoke(this, new(parsed));
    }

    /// <summary>
    /// Forwards Socket.IO protocol error notifications to <see cref="ErrorReceived"/> subscribers.
    /// </summary>
    /// <param name="sender">The source <see cref="SocketIoV2Client"/>.</param>
    /// <param name="eventArgs">The error event arguments.</param>
    private void OnSocketErrorReceived(object? sender, SocketIoErrorEventArgs eventArgs) =>
        this.ErrorReceived?.Invoke(this, eventArgs);

    /// <summary>
    /// Forwards WebSocket close notifications to <see cref="Closed"/> subscribers.
    /// </summary>
    /// <param name="sender">The source <see cref="SocketIoV2Client"/>.</param>
    /// <param name="eventArgs">The close event arguments.</param>
    private void OnSocketClosed(object? sender, EngineIoClosedEventArgs eventArgs) =>
        this.Closed?.Invoke(this, eventArgs);
}
