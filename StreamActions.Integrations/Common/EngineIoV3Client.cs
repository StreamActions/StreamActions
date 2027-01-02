/*
 * This file is part of StreamActions.
 * Copyright © 2019-2027 StreamActions Team (streamactions.github.io)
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

using StreamActions.Common;
using System.Buffers;
using System.Collections.Specialized;
using System.Globalization;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace StreamActions.Integrations.Common;

/// <summary>
/// Defines the Engine.IO v3 packet type prefixes transmitted on WebSocket text frames.
/// </summary>
public enum EngineIoPacketType
{
    /// <summary>
    /// Handshake open packet (<c>0</c>) carrying JSON session metadata.
    /// </summary>
    Open = 0,

    /// <summary>
    /// Connection close packet (<c>1</c>).
    /// </summary>
    Close = 1,

    /// <summary>
    /// Heartbeat ping packet (<c>2</c>).
    /// </summary>
    Ping = 2,

    /// <summary>
    /// Heartbeat pong packet (<c>3</c>).
    /// </summary>
    Pong = 3,

    /// <summary>
    /// Higher-level transport message packet (<c>4</c>), used by Socket.IO v2.
    /// </summary>
    Message = 4
}

/// <summary>
/// Represents the JSON payload of an Engine.IO v3 <see cref="EngineIoPacketType.Open"/> handshake frame.
/// </summary>
public sealed record EngineIoOpenPayload
{
    /// <summary>
    /// Gets the server-assigned session identifier.
    /// </summary>
    [JsonPropertyName("sid")]
    public string? Sid { get; init; }

    /// <summary>
    /// Gets the server-requested ping interval in milliseconds.
    /// </summary>
    [JsonPropertyName("pingInterval")]
    public int? PingInterval { get; init; }

    /// <summary>
    /// Gets the server-requested ping timeout in milliseconds.
    /// </summary>
    [JsonPropertyName("pingTimeout")]
    public int? PingTimeout { get; init; }

    /// <summary>
    /// Gets the optional transport upgrades advertised by the server.
    /// </summary>
    [JsonPropertyName("upgrades")]
    public IReadOnlyList<string>? Upgrades { get; init; }
}

/// <summary>
/// Represents a parsed Engine.IO v3 text frame.
/// </summary>
public sealed record EngineIoPacket
{
    /// <summary>
    /// Gets the Engine.IO packet type.
    /// </summary>
    public EngineIoPacketType Type { get; init; }

    /// <summary>
    /// Gets the raw packet payload following the single-digit packet type prefix.
    /// </summary>
    public string Payload { get; init; } = string.Empty;

    /// <summary>
    /// Gets the parsed handshake payload when <see cref="Type"/> is <see cref="EngineIoPacketType.Open"/>.
    /// </summary>
    public EngineIoOpenPayload? OpenPayload { get; init; }
}

/// <summary>
/// Provides event data for <see cref="EngineIoV3Client.PacketReceived"/>.
/// </summary>
/// <param name="packet">The parsed Engine.IO v3 packet.</param>
public sealed class EngineIoPacketEventArgs(EngineIoPacket packet) : EventArgs
{
    /// <summary>
    /// Gets the parsed Engine.IO v3 packet.
    /// </summary>
    public EngineIoPacket Packet { get; } = packet;
}

/// <summary>
/// Provides event data for <see cref="EngineIoV3Client.MessageReceived"/>.
/// </summary>
/// <param name="payload">The payload following the Engine.IO <c>'4'</c> message prefix.</param>
public sealed class EngineIoMessageEventArgs(string payload) : EventArgs
{
    /// <summary>
    /// Gets the message payload string.
    /// </summary>
    public string Payload { get; } = payload;
}

/// <summary>
/// Provides event data for connection close notifications.
/// </summary>
/// <param name="closeStatus">The WebSocket close status, if available.</param>
/// <param name="closeDescription">The close reason description, if available.</param>
public sealed class EngineIoClosedEventArgs(WebSocketCloseStatus? closeStatus, string? closeDescription) : EventArgs
{
    /// <summary>
    /// Gets the WebSocket close status, if available.
    /// </summary>
    public WebSocketCloseStatus? CloseStatus { get; } = closeStatus;

    /// <summary>
    /// Gets the close reason description, if available.
    /// </summary>
    public string? CloseDescription { get; } = closeDescription;
}

/// <summary>
/// Minimal pure-<see cref="ClientWebSocket"/> client implementing Engine.IO v3 (<c>EIO=3&amp;transport=websocket</c>) framing,
/// bounded pooled receives, serialized sends, and <see cref="TimeProvider"/>-driven heartbeat ping/pong handling.
/// </summary>
public sealed class EngineIoV3Client : IAsyncDisposable
{
    /// <summary>
    /// Gets the default maximum allowed inbound frame size in bytes (256 KiB).
    /// </summary>
    public const int DefaultMaxMessageBytes = 256 * 1024;

    /// <summary>
    /// Gets the default receive chunk buffer size in bytes (16 KiB).
    /// </summary>
    public const int DefaultReceiveBufferBytes = 16 * 1024;

    /// <summary>
    /// The fallback heartbeat interval when the server omits <c>pingInterval</c>.
    /// </summary>
    private static readonly TimeSpan _defaultPingInterval = TimeSpan.FromSeconds(25);

    /// <summary>
    /// The fallback heartbeat timeout when the server omits <c>pingTimeout</c>.
    /// </summary>
    private static readonly TimeSpan _defaultPingTimeout = TimeSpan.FromSeconds(5);

    /// <summary>
    /// The default initial backoff delay used by <see cref="ComputeReconnectDelay"/>.
    /// </summary>
    private static readonly TimeSpan _defaultBaseReconnectDelay = TimeSpan.FromSeconds(1);

    /// <summary>
    /// The default maximum backoff delay used by <see cref="ComputeReconnectDelay"/>.
    /// </summary>
    private static readonly TimeSpan _defaultMaxReconnectDelay = TimeSpan.FromSeconds(60);

    /// <summary>
    /// The clock used for heartbeat scheduling and timeout evaluation.
    /// </summary>
    private readonly TimeProvider _timeProvider;

    /// <summary>
    /// The factory used to create <see cref="ClientWebSocket"/> instances.
    /// </summary>
    private readonly Func<ClientWebSocket> _webSocketFactory;

    /// <summary>
    /// The maximum permitted inbound WebSocket message size in bytes.
    /// </summary>
    private readonly int _maxMessageBytes;

    /// <summary>
    /// The receive chunk size rented from <see cref="ArrayPool{T}.Shared"/> per iteration.
    /// </summary>
    private readonly int _receiveBufferBytes;

    /// <summary>
    /// Guards concurrent WebSocket sends.
    /// </summary>
    private readonly SemaphoreSlim _sendLock = new(1, 1);

    /// <summary>
    /// Synchronizes transitions of the active session fields (<see cref="_socket"/>, <see cref="_sessionCts"/>, <see cref="_receiveTask"/>, and <see cref="_heartbeatTask"/>).
    /// </summary>
    private readonly Lock _stateLock = new();

    /// <summary>
    /// The active WebSocket connection, if connected.
    /// </summary>
    private ClientWebSocket? _socket;

    /// <summary>
    /// The cancellation source scoped to the active connection session.
    /// </summary>
    private CancellationTokenSource? _sessionCts;

    /// <summary>
    /// The background receive loop task for the active session.
    /// </summary>
    private Task? _receiveTask;

    /// <summary>
    /// The background heartbeat loop task for the active session.
    /// </summary>
    private Task? _heartbeatTask;

    /// <summary>
    /// Tracks whether a client-initiated ping is awaiting a server pong (<c>1</c> when awaiting, <c>0</c> otherwise).
    /// </summary>
    private int _awaitingPong;

    /// <summary>
    /// Tracks whether <see cref="Closed"/> has already been raised for the active connection (<c>1</c> when raised).
    /// </summary>
    private int _closedNotified;

    /// <summary>
    /// The stopwatch timestamp captured via <see cref="TimeProvider.GetTimestamp"/> when the latest ping was transmitted.
    /// </summary>
    private long _lastPingSentTimestamp;

    /// <summary>
    /// Total number of ping packets sent during the lifetime of this client instance.
    /// </summary>
    private int _sentPingCount;

    /// <summary>
    /// Total number of pong packets received during the lifetime of this client instance.
    /// </summary>
    private int _receivedPongCount;

    /// <summary>
    /// Tracks whether this client has been disposed (<c>1</c> when disposed).
    /// </summary>
    private int _disposed;

    /// <summary>
    /// Initializes a new instance of the <see cref="EngineIoV3Client"/> class.
    /// </summary>
    /// <param name="timeProvider">Optional clock used for heartbeat loops. Defaults to <see cref="TimeProvider.System"/>.</param>
    /// <param name="webSocketFactory">Optional factory creating <see cref="ClientWebSocket"/> instances for testing.</param>
    /// <param name="maxMessageBytes">Maximum allowed inbound message size in bytes. Defaults to <see cref="DefaultMaxMessageBytes"/>.</param>
    /// <param name="receiveBufferBytes">Chunk size rented from <see cref="ArrayPool{T}.Shared"/>. Defaults to <see cref="DefaultReceiveBufferBytes"/>.</param>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="maxMessageBytes"/> or <paramref name="receiveBufferBytes"/> is zero or negative.</exception>
    public EngineIoV3Client(
        TimeProvider? timeProvider = null,
        Func<ClientWebSocket>? webSocketFactory = null,
        int maxMessageBytes = DefaultMaxMessageBytes,
        int receiveBufferBytes = DefaultReceiveBufferBytes)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxMessageBytes);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(receiveBufferBytes);

        this._timeProvider = timeProvider ?? TimeProvider.System;
        this._webSocketFactory = webSocketFactory ?? (static () => new ClientWebSocket());
        this._maxMessageBytes = maxMessageBytes;
        this._receiveBufferBytes = receiveBufferBytes;
    }

    /// <summary>
    /// Raised for every parsed Engine.IO v3 packet received after the initial handshake open packet.
    /// </summary>
    public event EventHandler<EngineIoPacketEventArgs>? PacketReceived;

    /// <summary>
    /// Raised whenever an Engine.IO <see cref="EngineIoPacketType.Message"/> (<c>4</c>) payload is received.
    /// </summary>
    public event EventHandler<EngineIoMessageEventArgs>? MessageReceived;

    /// <summary>
    /// Raised at most once per connection when the underlying WebSocket closes or fails frame validation.
    /// </summary>
    public event EventHandler<EngineIoClosedEventArgs>? Closed;

    /// <summary>
    /// Gets the server-assigned Engine.IO session identifier from the latest open handshake.
    /// </summary>
    public string? SessionId { get; private set; }

    /// <summary>
    /// Gets the negotiated heartbeat ping interval.
    /// </summary>
    public TimeSpan PingInterval { get; private set; } = _defaultPingInterval;

    /// <summary>
    /// Gets the negotiated heartbeat pong timeout.
    /// </summary>
    public TimeSpan PingTimeout { get; private set; } = _defaultPingTimeout;

    /// <summary>
    /// Gets a value indicating whether the underlying WebSocket is currently open.
    /// </summary>
    public bool IsConnected => this._socket?.State == WebSocketState.Open;

    /// <summary>
    /// Gets the number of Engine.IO ping packets sent by this client.
    /// </summary>
    public int SentPingCount => Volatile.Read(ref this._sentPingCount);

    /// <summary>
    /// Gets the number of Engine.IO pong packets received by this client.
    /// </summary>
    public int ReceivedPongCount => Volatile.Read(ref this._receivedPongCount);

    /// <summary>
    /// Builds an Engine.IO v3 WebSocket endpoint URI containing <c>EIO=3</c> and <c>transport=websocket</c>.
    /// </summary>
    /// <param name="endpointUri">The base WebSocket endpoint URI.</param>
    /// <param name="extraQueryParameters">Optional additional query parameters to append.</param>
    /// <returns>The fully composed WebSocket URI.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="endpointUri"/> is <see langword="null"/>.</exception>
    public static Uri BuildWebSocketUri(Uri endpointUri, NameValueCollection? extraQueryParameters = null)
    {
        ArgumentNullException.ThrowIfNull(endpointUri);

        NameValueCollection queryParameters = [];
        if (extraQueryParameters is not null)
        {
            foreach (string? key in extraQueryParameters.AllKeys)
            {
                if (key is null)
                {
                    continue;
                }

                string[]? values = extraQueryParameters.GetValues(key);
                if (values is null)
                {
                    continue;
                }

                foreach (string value in values)
                {
                    queryParameters.Add(key, value);
                }
            }
        }

        queryParameters["EIO"] = "3";
        queryParameters["transport"] = "websocket";
        return Util.BuildUri(endpointUri, queryParameters);
    }

    /// <summary>
    /// Formats an Engine.IO v3 packet string with its single-digit type prefix.
    /// </summary>
    /// <param name="type">The packet type.</param>
    /// <param name="payload">The optional text payload.</param>
    /// <returns>The encoded Engine.IO v3 packet frame.</returns>
    public static string FormatPacket(EngineIoPacketType type, string? payload = null) =>
        string.Concat(((int)type).ToString(CultureInfo.InvariantCulture), payload ?? string.Empty);

    /// <summary>
    /// Attempts to parse an Engine.IO v3 text frame into a structured <see cref="EngineIoPacket"/>.
    /// </summary>
    /// <param name="rawFrame">The raw text frame received over the WebSocket.</param>
    /// <param name="packet">When this method returns <see langword="true"/>, contains the parsed packet.</param>
    /// <returns><see langword="true"/> when parsing succeeded; otherwise <see langword="false"/>.</returns>
    public static bool TryParsePacket(string? rawFrame, out EngineIoPacket? packet)
    {
        packet = null;
        if (string.IsNullOrEmpty(rawFrame))
        {
            return false;
        }

        EngineIoPacketType type;
        switch (rawFrame[0])
        {
            case '0':
                type = EngineIoPacketType.Open;
                break;
            case '1':
                type = EngineIoPacketType.Close;
                break;
            case '2':
                type = EngineIoPacketType.Ping;
                break;
            case '3':
                type = EngineIoPacketType.Pong;
                break;
            case '4':
                type = EngineIoPacketType.Message;
                break;
            default:
                return false;
        }

        string payload = rawFrame.Length > 1 ? rawFrame[1..] : string.Empty;
        EngineIoOpenPayload? openPayload = null;

        if (type == EngineIoPacketType.Open)
        {
            try
            {
                openPayload = JsonSerializer.Deserialize<EngineIoOpenPayload>(payload);
            }
            catch (JsonException)
            {
                return false;
            }

            if (openPayload is null)
            {
                return false;
            }
        }

        packet = new()
        {
            Type = type,
            Payload = payload,
            OpenPayload = openPayload
        };

        return true;
    }

    /// <summary>
    /// Computes an exponential-backoff reconnect delay bounded by <paramref name="maxDelay"/>.
    /// </summary>
    /// <param name="attempt">The zero-based reconnect attempt number.</param>
    /// <param name="baseDelay">The initial delay for attempt 0. Defaults to 1 second.</param>
    /// <param name="maxDelay">The upper cap for the computed delay. Defaults to 60 seconds.</param>
    /// <param name="jitterRatio">An optional non-negative fractional multiplier applied before clamping (for example, <c>0.2</c> adds up to 20%).</param>
    /// <returns>The bounded reconnect delay.</returns>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="attempt"/> or <paramref name="jitterRatio"/> is negative, or when delays are negative.</exception>
    public static TimeSpan ComputeReconnectDelay(
        int attempt,
        TimeSpan? baseDelay = null,
        TimeSpan? maxDelay = null,
        double jitterRatio = 0.0)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(attempt);
        if (jitterRatio < 0.0 || double.IsNaN(jitterRatio) || double.IsInfinity(jitterRatio))
        {
            throw new ArgumentOutOfRangeException(nameof(jitterRatio), jitterRatio, "Jitter ratio must be a finite non-negative value.");
        }

        TimeSpan initial = baseDelay ?? _defaultBaseReconnectDelay;
        TimeSpan cap = maxDelay ?? _defaultMaxReconnectDelay;

        if (initial < TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(baseDelay), baseDelay, "Base reconnect delay must not be negative.");
        }

        if (cap < TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(maxDelay), maxDelay, "Maximum reconnect delay must not be negative.");
        }

        double exponent = Math.Min(attempt, 30);
        double scaledMilliseconds = initial.TotalMilliseconds * Math.Pow(2.0, exponent) * (1.0 + jitterRatio);
        double clampedMilliseconds = Math.Min(scaledMilliseconds, cap.TotalMilliseconds);
        return TimeSpan.FromMilliseconds(clampedMilliseconds);
    }

    /// <summary>
    /// Connects to an Engine.IO v3 WebSocket endpoint, completes the <see cref="EngineIoPacketType.Open"/> handshake,
    /// and starts the receive and heartbeat background loops.
    /// </summary>
    /// <param name="endpointUri">The base WebSocket endpoint URI.</param>
    /// <param name="extraQueryParameters">Optional additional query parameters.</param>
    /// <param name="cancellationToken">A token to cancel connection setup.</param>
    /// <returns>A task representing connection and handshake completion.</returns>
    /// <exception cref="ObjectDisposedException">Thrown when this client has already been disposed.</exception>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="endpointUri"/> is <see langword="null"/>.</exception>
    /// <exception cref="InvalidOperationException">Thrown when the client is already connected or the server fails the Engine.IO v3 open handshake.</exception>
    public async Task ConnectAsync(
        Uri endpointUri,
        NameValueCollection? extraQueryParameters = null,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref this._disposed) == 1, this);
        ArgumentNullException.ThrowIfNull(endpointUri);

        if (this.IsConnected)
        {
            throw new InvalidOperationException("The Engine.IO v3 client is already connected.");
        }

        await this.DisconnectAsync(cancellationToken).ConfigureAwait(false);

        Uri connectUri = BuildWebSocketUri(endpointUri, extraQueryParameters);
        ClientWebSocket socket = this._webSocketFactory();
        bool ownershipTransferred = false;

        try
        {
            await socket.ConnectAsync(connectUri, cancellationToken).ConfigureAwait(false);
            (WebSocketMessageType messageType, string? text, _, _) = await this.ReceiveMessageAsync(socket, cancellationToken).ConfigureAwait(false);

            if (messageType == WebSocketMessageType.Close)
            {
                throw new InvalidOperationException("The server closed the WebSocket before sending the Engine.IO v3 open packet.");
            }

            if (!TryParsePacket(text, out EngineIoPacket? openPacket) || openPacket?.Type != EngineIoPacketType.Open || openPacket.OpenPayload is null)
            {
                await TryCloseGracefullyAsync(socket, WebSocketCloseStatus.ProtocolError, "Expected Engine.IO v3 open packet.", CancellationToken.None).ConfigureAwait(false);
                throw new InvalidOperationException("The server did not send a valid Engine.IO v3 open handshake packet.");
            }

            this.SessionId = openPacket.OpenPayload.Sid;
            this.PingInterval = openPacket.OpenPayload.PingInterval is > 0
                ? TimeSpan.FromMilliseconds(openPacket.OpenPayload.PingInterval.Value)
                : _defaultPingInterval;
            this.PingTimeout = openPacket.OpenPayload.PingTimeout is > 0
                ? TimeSpan.FromMilliseconds(openPacket.OpenPayload.PingTimeout.Value)
                : _defaultPingTimeout;

            _ = Interlocked.Exchange(ref this._awaitingPong, 0);
            _ = Interlocked.Exchange(ref this._closedNotified, 0);

            lock (this._stateLock)
            {
                ObjectDisposedException.ThrowIf(Volatile.Read(ref this._disposed) == 1, this);
                CancellationTokenSource sessionCts = new();
                CancellationToken sessionToken = sessionCts.Token;
                this._socket = socket;
                this._sessionCts = sessionCts;
                this.StartBackgroundLoops(socket, this.PingInterval, this.PingTimeout, sessionToken);
            }

            ownershipTransferred = true;
        }
        finally
        {
            if (!ownershipTransferred)
            {
                socket.Dispose();
            }
        }
    }

    /// <summary>
    /// Sends an Engine.IO v3 packet over the active WebSocket using serialized send locking.
    /// </summary>
    /// <param name="packetType">The packet type prefix to transmit.</param>
    /// <param name="payload">Optional text payload following the prefix.</param>
    /// <param name="cancellationToken">A token to cancel the send.</param>
    /// <returns>A task representing the asynchronous send operation.</returns>
    /// <exception cref="ObjectDisposedException">Thrown when this client has already been disposed.</exception>
    /// <exception cref="InvalidOperationException">Thrown when the client is not currently connected.</exception>
    public async Task SendRawAsync(
        EngineIoPacketType packetType,
        string? payload = null,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref this._disposed) == 1, this);

        ClientWebSocket? socket = this._socket;
        if (socket is null || socket.State != WebSocketState.Open)
        {
            throw new InvalidOperationException("The Engine.IO v3 client is not connected.");
        }

        await this.SendPacketInternalAsync(socket, packetType, payload, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Sends an Engine.IO v3 <see cref="EngineIoPacketType.Message"/> (<c>4</c>) frame.
    /// </summary>
    /// <param name="messagePayload">The transport message payload to append after the <c>4</c> prefix.</param>
    /// <param name="cancellationToken">A token to cancel the send.</param>
    /// <returns>A task representing the asynchronous send operation.</returns>
    public Task SendMessageAsync(string messagePayload, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(messagePayload);
        return this.SendRawAsync(EngineIoPacketType.Message, messagePayload, cancellationToken);
    }

    /// <summary>
    /// Gracefully closes the active Engine.IO v3 connection and stops background loops.
    /// </summary>
    /// <param name="cancellationToken">A token to cancel graceful close handshake waiting.</param>
    /// <returns>A task representing disconnect completion.</returns>
    public async Task DisconnectAsync(CancellationToken cancellationToken = default)
    {
        CancellationTokenSource? sessionCts;
        ClientWebSocket? socket;
        Task? receiveTask;
        Task? heartbeatTask;

        lock (this._stateLock)
        {
            sessionCts = this._sessionCts;
            this._sessionCts = null;
            socket = this._socket;
            this._socket = null;
            receiveTask = this._receiveTask;
            this._receiveTask = null;
            heartbeatTask = this._heartbeatTask;
            this._heartbeatTask = null;
        }

        try
        {
            if (sessionCts is not null)
            {
                await sessionCts.CancelAsync().ConfigureAwait(false);
            }

            if (socket is not null && socket.State == WebSocketState.Open)
            {
                try
                {
                    await this.SendPacketInternalAsync(socket, EngineIoPacketType.Close, payload: null, cancellationToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                }
                catch (WebSocketException)
                {
                }
                catch (ObjectDisposedException)
                {
                }

                await TryCloseGracefullyAsync(socket, WebSocketCloseStatus.NormalClosure, "Client disconnect.", cancellationToken).ConfigureAwait(false);
            }

            await AwaitBackgroundTaskAsync(heartbeatTask).ConfigureAwait(false);
            await AwaitBackgroundTaskAsync(receiveTask).ConfigureAwait(false);
        }
        finally
        {
            sessionCts?.Dispose();
            socket?.Dispose();
        }
    }

    /// <summary>
    /// Disconnects the active session and releases all internal resources.
    /// </summary>
    /// <returns>A <see cref="ValueTask"/> representing asynchronous disposal.</returns>
    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref this._disposed, 1) != 0)
        {
            return;
        }

        await this.DisconnectAsync(CancellationToken.None).ConfigureAwait(false);
        this._sessionCts?.Dispose();
        this._sendLock.Dispose();
    }

    /// <summary>
    /// Starts the background receive and heartbeat tasks for an established WebSocket session.
    /// </summary>
    /// <param name="socket">The connected WebSocket whose lifetime is managed until <see cref="DisconnectAsync"/> completes.</param>
    /// <param name="pingInterval">The negotiated heartbeat interval.</param>
    /// <param name="pingTimeout">The negotiated heartbeat timeout.</param>
    /// <param name="sessionToken">The cancellation token scoped to the active session.</param>
    private void StartBackgroundLoops(
        ClientWebSocket socket,
        TimeSpan pingInterval,
        TimeSpan pingTimeout,
        CancellationToken sessionToken)
    {
        this._receiveTask = Task.Run(() => this.RunReceiveLoopAsync(socket, sessionToken), CancellationToken.None);
        this._heartbeatTask = Task.Run(() => this.RunHeartbeatLoopAsync(socket, pingInterval, pingTimeout, sessionToken), CancellationToken.None);
    }

    /// <summary>
    /// Reads inbound frames until cancellation, close, or bounded-frame overflow.
    /// </summary>
    /// <param name="socket">The active WebSocket connection.</param>
    /// <param name="cancellationToken">The session cancellation token.</param>
    /// <returns>A task representing the receive loop lifetime.</returns>
    private async Task RunReceiveLoopAsync(ClientWebSocket socket, CancellationToken cancellationToken)
    {
        try
        {
            while (!cancellationToken.IsCancellationRequested && socket.State == WebSocketState.Open)
            {
                (WebSocketMessageType messageType, string? text, WebSocketCloseStatus? closeStatus, string? closeDescription) =
                    await this.ReceiveMessageAsync(socket, cancellationToken).ConfigureAwait(false);

                if (messageType == WebSocketMessageType.Close)
                {
                    this.RaiseClosedOnce(closeStatus, closeDescription);
                    return;
                }

                if (messageType != WebSocketMessageType.Text || !TryParsePacket(text, out EngineIoPacket? packet) || packet is null)
                {
                    continue;
                }

                await this.HandlePacketAsync(socket, packet, cancellationToken).ConfigureAwait(false);
            }
        }
        catch (InvalidDataException exception)
        {
            this.RaiseClosedOnce(WebSocketCloseStatus.MessageTooBig, exception.Message);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
        catch (WebSocketException exception)
        {
            this.RaiseClosedOnce(socket.CloseStatus, exception.Message);
        }
    }

    /// <summary>
    /// Processes a single parsed inbound Engine.IO v3 packet.
    /// </summary>
    /// <param name="socket">The active WebSocket connection.</param>
    /// <param name="packet">The parsed Engine.IO packet.</param>
    /// <param name="cancellationToken">The session cancellation token.</param>
    /// <returns>A task representing packet handling completion.</returns>
    private async Task HandlePacketAsync(ClientWebSocket socket, EngineIoPacket packet, CancellationToken cancellationToken)
    {
        switch (packet.Type)
        {
            case EngineIoPacketType.Ping:
                await this.SendPacketInternalAsync(socket, EngineIoPacketType.Pong, packet.Payload, cancellationToken).ConfigureAwait(false);
                break;

            case EngineIoPacketType.Pong:
                _ = Interlocked.Exchange(ref this._awaitingPong, 0);
                _ = Interlocked.Increment(ref this._receivedPongCount);
                break;

            case EngineIoPacketType.Close:
                await TryCloseGracefullyAsync(socket, WebSocketCloseStatus.NormalClosure, "Server requested close.", CancellationToken.None).ConfigureAwait(false);
                this.RaiseClosedOnce(WebSocketCloseStatus.NormalClosure, "Server requested close.");
                return;

            case EngineIoPacketType.Message:
                this.MessageReceived?.Invoke(this, new(packet.Payload));
                break;

            case EngineIoPacketType.Open:
            default:
                break;
        }

        this.PacketReceived?.Invoke(this, new(packet));
    }

    /// <summary>
    /// Runs the <see cref="TimeProvider"/>-driven heartbeat ping loop with pong timeout detection.
    /// </summary>
    /// <param name="socket">The active WebSocket connection.</param>
    /// <param name="pingInterval">Interval between outbound ping packets.</param>
    /// <param name="pingTimeout">Maximum allowed delay before an unanswered ping closes the socket.</param>
    /// <param name="cancellationToken">The session cancellation token.</param>
    /// <returns>A task representing the heartbeat loop lifetime.</returns>
    private async Task RunHeartbeatLoopAsync(
        ClientWebSocket socket,
        TimeSpan pingInterval,
        TimeSpan pingTimeout,
        CancellationToken cancellationToken)
    {
        try
        {
            while (!cancellationToken.IsCancellationRequested && socket.State == WebSocketState.Open)
            {
                await Task.Delay(pingInterval, this._timeProvider, cancellationToken).ConfigureAwait(false);

                if (Volatile.Read(ref this._awaitingPong) == 1)
                {
                    long lastSent = Interlocked.Read(ref this._lastPingSentTimestamp);
                    if (this._timeProvider.GetElapsedTime(lastSent) >= pingTimeout)
                    {
                        await TryCloseGracefullyAsync(socket, WebSocketCloseStatus.EndpointUnavailable, "Engine.IO ping timeout.", CancellationToken.None).ConfigureAwait(false);
                        this.RaiseClosedOnce(WebSocketCloseStatus.EndpointUnavailable, "Engine.IO ping timeout.");
                        return;
                    }
                }

                _ = Interlocked.Exchange(ref this._lastPingSentTimestamp, this._timeProvider.GetTimestamp());
                _ = Interlocked.Exchange(ref this._awaitingPong, 1);
                _ = Interlocked.Increment(ref this._sentPingCount);
                await this.SendPacketInternalAsync(socket, EngineIoPacketType.Ping, payload: null, cancellationToken).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
        catch (WebSocketException)
        {
        }
        catch (ObjectDisposedException)
        {
        }
    }

    /// <summary>
    /// Receives a complete WebSocket message using pooled buffers while enforcing <see cref="_maxMessageBytes"/>.
    /// </summary>
    /// <param name="socket">The active WebSocket connection.</param>
    /// <param name="cancellationToken">A token to cancel the receive operation.</param>
    /// <returns>The message type, decoded UTF-8 text payload, and optional close metadata.</returns>
    /// <exception cref="InvalidDataException">Thrown when a frame sequence exceeds <see cref="_maxMessageBytes"/>.</exception>
    private async Task<(WebSocketMessageType MessageType, string? Text, WebSocketCloseStatus? CloseStatus, string? CloseDescription)> ReceiveMessageAsync(
        ClientWebSocket socket,
        CancellationToken cancellationToken)
    {
        byte[] chunkBuffer = ArrayPool<byte>.Shared.Rent(Math.Min(this._receiveBufferBytes, this._maxMessageBytes));
        byte[]? assembledBuffer = null;
        int totalBytes = 0;

        try
        {
            while (true)
            {
                ValueWebSocketReceiveResult result = await socket.ReceiveAsync(chunkBuffer.AsMemory(), cancellationToken).ConfigureAwait(false);

                if (result.MessageType == WebSocketMessageType.Close)
                {
                    return (WebSocketMessageType.Close, null, socket.CloseStatus, socket.CloseStatusDescription);
                }

                if (result.Count > this._maxMessageBytes - totalBytes)
                {
                    string description = $"Engine.IO frame exceeded maximum size of {this._maxMessageBytes} bytes.";
                    await TryCloseGracefullyAsync(socket, WebSocketCloseStatus.MessageTooBig, description, CancellationToken.None).ConfigureAwait(false);
                    throw new InvalidDataException(description);
                }

                if (result.EndOfMessage && totalBytes == 0)
                {
                    string singleFrameText = Encoding.UTF8.GetString(chunkBuffer.AsSpan(0, result.Count));
                    return (result.MessageType, singleFrameText, null, null);
                }

                int requiredCapacity = totalBytes + result.Count;
                if (assembledBuffer is null)
                {
                    int initialSize = Math.Min(this._maxMessageBytes, Math.Max(this._receiveBufferBytes * 2, requiredCapacity));
                    assembledBuffer = ArrayPool<byte>.Shared.Rent(initialSize);
                }
                else if (assembledBuffer.Length < requiredCapacity)
                {
                    int doubledSize = assembledBuffer.Length > this._maxMessageBytes / 2 ? this._maxMessageBytes : assembledBuffer.Length * 2;
                    int newSize = Math.Min(this._maxMessageBytes, Math.Max(doubledSize, requiredCapacity));
                    byte[] grown = ArrayPool<byte>.Shared.Rent(newSize);
                    assembledBuffer.AsSpan(0, totalBytes).CopyTo(grown);
                    ArrayPool<byte>.Shared.Return(assembledBuffer, clearArray: true);
                    assembledBuffer = grown;
                }

                chunkBuffer.AsSpan(0, result.Count).CopyTo(assembledBuffer.AsSpan(totalBytes));
                totalBytes = requiredCapacity;

                if (result.EndOfMessage)
                {
                    string assembledText = Encoding.UTF8.GetString(assembledBuffer.AsSpan(0, totalBytes));
                    return (result.MessageType, assembledText, null, null);
                }
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(chunkBuffer, clearArray: true);
            if (assembledBuffer is not null)
            {
                ArrayPool<byte>.Shared.Return(assembledBuffer, clearArray: true);
            }
        }
    }

    /// <summary>
    /// Serializes and transmits a single Engine.IO v3 packet frame under <see cref="_sendLock"/>.
    /// </summary>
    /// <param name="socket">The active WebSocket connection.</param>
    /// <param name="packetType">The packet type prefix.</param>
    /// <param name="payload">Optional text payload.</param>
    /// <param name="cancellationToken">A token to cancel the send.</param>
    /// <returns>A task representing send completion.</returns>
    private async Task SendPacketInternalAsync(
        ClientWebSocket socket,
        EngineIoPacketType packetType,
        string? payload,
        CancellationToken cancellationToken)
    {
        string frame = FormatPacket(packetType, payload);
        byte[] utf8Bytes = Encoding.UTF8.GetBytes(frame);

        await this._sendLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (socket.State == WebSocketState.Open)
            {
                await socket.SendAsync(utf8Bytes.AsMemory(), WebSocketMessageType.Text, endOfMessage: true, cancellationToken).ConfigureAwait(false);
            }
        }
        finally
        {
            _ = this._sendLock.Release();
        }
    }

    /// <summary>
    /// Invokes <see cref="Closed"/> at most once per active connection session.
    /// </summary>
    /// <param name="closeStatus">The WebSocket close status, if available.</param>
    /// <param name="closeDescription">The close reason description, if available.</param>
    private void RaiseClosedOnce(WebSocketCloseStatus? closeStatus, string? closeDescription)
    {
        if (Interlocked.Exchange(ref this._closedNotified, 1) != 0)
        {
            return;
        }

        this.Closed?.Invoke(this, new(closeStatus, closeDescription));
    }

    /// <summary>
    /// Attempts a graceful WebSocket close handshake without throwing if the socket is already closing or faulted.
    /// </summary>
    /// <param name="socket">The target WebSocket.</param>
    /// <param name="status">The close status code.</param>
    /// <param name="description">A short close reason description.</param>
    /// <param name="cancellationToken">A token to cancel waiting for the close frame.</param>
    /// <returns>A task representing the close attempt.</returns>
    private static async Task TryCloseGracefullyAsync(
        ClientWebSocket socket,
        WebSocketCloseStatus status,
        string description,
        CancellationToken cancellationToken)
    {
        if (socket.State is not (WebSocketState.Open or WebSocketState.CloseReceived))
        {
            return;
        }

        try
        {
            await socket.CloseOutputAsync(status, description, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
        }
        catch (WebSocketException)
        {
        }
        catch (ObjectDisposedException)
        {
        }
    }

    /// <summary>
    /// Awaits a background loop task while suppressing expected teardown exceptions.
    /// </summary>
    /// <param name="task">The optional task to await.</param>
    /// <returns>A task representing completion of the wait.</returns>
    private static async Task AwaitBackgroundTaskAsync(Task? task)
    {
        if (task is null)
        {
            return;
        }

        try
        {
            await task.ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
        }
        catch (WebSocketException)
        {
        }
        catch (InvalidDataException)
        {
        }
    }
}
