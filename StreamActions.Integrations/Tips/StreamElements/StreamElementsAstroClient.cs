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

using StreamActions.Common;
using StreamActions.Common.Attributes;
using System.Buffers;
using System.Collections.Specialized;
using System.Net;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;

namespace StreamActions.Integrations.Tips.StreamElements;

/// <summary>
/// Pure <see cref="ClientWebSocket"/> client for the StreamElements Astro WebSocket protocol (<c>wss://astro.streamelements.com/</c>).
/// </summary>
[DocParser("StreamElements Astro WebSocket API", 287, "https://docs.streamelements.com/websockets", "streamelements/StreamElementsParser")]
[DocParser("StreamElements Astro Channel Activities Topic", 287, "https://docs.streamelements.com/websockets/topics/channel-activities", "streamelements/StreamElementsParser")]
public sealed class StreamElementsAstroClient : IAsyncDisposable
{
    /// <summary>
    /// Gets the default StreamElements Astro WebSocket endpoint URI.
    /// </summary>
    public static Uri DefaultAstroUri { get; } = new("wss://astro.streamelements.com/");

    /// <summary>
    /// Canonical Astro topic carrying tips, merchandise orders, charity donations, and relayed alerts.
    /// </summary>
    public const string ChannelActivitiesTopic = "channel.activities";

    /// <summary>
    /// Maximum allowed inbound WebSocket frame size in bytes (256 KiB).
    /// </summary>
    public const int DefaultMaxMessageBytes = 256 * 1024;

    /// <summary>
    /// Receive chunk size rented from <see cref="ArrayPool{T}.Shared"/> per iteration (16 KiB).
    /// </summary>
    public const int DefaultReceiveBufferBytes = 16 * 1024;

    /// <summary>
    /// Default initial reconnect backoff delay when no <c>Retry-After</c> header is supplied.
    /// </summary>
    private static readonly TimeSpan _defaultBaseRetryDelay = TimeSpan.FromSeconds(1);

    /// <summary>
    /// Default upper bound for reconnect or rate-limit backoff delays.
    /// </summary>
    private static readonly TimeSpan _defaultMaxRetryDelay = TimeSpan.FromSeconds(60);

    /// <summary>
    /// Shared JSON serializer options configured for Astro protocol framing.
    /// </summary>
    private static readonly JsonSerializerOptions _jsonOptions = new(JsonSerializerDefaults.Web);

    /// <summary>
    /// Clock used to evaluate <c>Retry-After</c> HTTP-date headers.
    /// </summary>
    private readonly TimeProvider _timeProvider;

    /// <summary>
    /// Factory used to construct <see cref="ClientWebSocket"/> instances for production or offline Kestrel tests.
    /// </summary>
    private readonly Func<ClientWebSocket> _webSocketFactory;

    /// <summary>
    /// Maximum allowed inbound message size in bytes.
    /// </summary>
    private readonly int _maxMessageBytes;

    /// <summary>
    /// Chunk size rented from <see cref="ArrayPool{T}.Shared"/> per receive iteration.
    /// </summary>
    private readonly int _receiveBufferBytes;

    /// <summary>
    /// Serializes outbound WebSocket send frames.
    /// </summary>
    private readonly SemaphoreSlim _sendLock = new(1, 1);

    /// <summary>
    /// Guards transitions of active connection fields (<see cref="_socket"/>, <see cref="_sessionCts"/>, and <see cref="_receiveTask"/>).
    /// </summary>
    private readonly Lock _stateLock = new();

    /// <summary>
    /// The active WebSocket connection, if open.
    /// </summary>
    private ClientWebSocket? _socket;

    /// <summary>
    /// The cancellation source scoped to the active session.
    /// </summary>
    private CancellationTokenSource? _sessionCts;

    /// <summary>
    /// The background receive loop task for the active session.
    /// </summary>
    private Task? _receiveTask;

    /// <summary>
    /// Tracks whether <see cref="Closed"/> has already been raised for the active connection (<c>1</c> when raised).
    /// </summary>
    private int _closedNotified;

    /// <summary>
    /// Tracks whether this client has been disposed (<c>1</c> when disposed).
    /// </summary>
    private int _disposed;

    /// <summary>
    /// Initializes a new instance of the <see cref="StreamElementsAstroClient"/> class.
    /// </summary>
    /// <param name="endpointUri">Optional Astro WebSocket endpoint URI. Defaults to <see cref="DefaultAstroUri"/>.</param>
    /// <param name="timeProvider">Optional clock used for <c>Retry-After</c> date evaluation. Defaults to <see cref="TimeProvider.System"/>.</param>
    /// <param name="webSocketFactory">Optional factory creating <see cref="ClientWebSocket"/> instances for offline testing.</param>
    /// <param name="maxMessageBytes">Maximum allowed inbound message size in bytes. Defaults to <see cref="DefaultMaxMessageBytes"/>.</param>
    /// <param name="receiveBufferBytes">Receive chunk size rented from pooled memory. Defaults to <see cref="DefaultReceiveBufferBytes"/>.</param>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="maxMessageBytes"/> or <paramref name="receiveBufferBytes"/> is zero or negative.</exception>
    public StreamElementsAstroClient(
        Uri? endpointUri = null,
        TimeProvider? timeProvider = null,
        Func<ClientWebSocket>? webSocketFactory = null,
        int maxMessageBytes = DefaultMaxMessageBytes,
        int receiveBufferBytes = DefaultReceiveBufferBytes)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxMessageBytes);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(receiveBufferBytes);

        this.EndpointUri = endpointUri ?? DefaultAstroUri;
        this._timeProvider = timeProvider ?? TimeProvider.System;
        this._webSocketFactory = webSocketFactory ?? (static () => new ClientWebSocket());
        this._maxMessageBytes = maxMessageBytes;
        this._receiveBufferBytes = receiveBufferBytes;
    }

    /// <summary>
    /// Raised when the server sends an Astro <c>welcome</c> handshake frame.
    /// </summary>
    public event EventHandler<StreamElementsWelcomeEventArgs>? WelcomeReceived;

    /// <summary>
    /// Raised when the server responds to a <c>subscribe</c> frame with a <c>response</c> frame.
    /// </summary>
    public event EventHandler<StreamElementsSubscribeResponseEventArgs>? SubscribeResponseReceived;

    /// <summary>
    /// Raised when the server delivers an Astro <c>message</c> activity frame.
    /// </summary>
    public event EventHandler<StreamElementsActivityEventArgs>? ActivityReceived;

    /// <summary>
    /// Raised at most once per connection when the WebSocket closes or fails frame validation.
    /// </summary>
    public event EventHandler<StreamElementsClosedEventArgs>? Closed;

    /// <summary>
    /// Gets the configured base Astro WebSocket endpoint URI.
    /// </summary>
    public Uri EndpointUri { get; }

    /// <summary>
    /// Gets the server-assigned connection identifier from the latest <c>welcome</c> frame.
    /// </summary>
    public string? ConnectionId { get; private set; }

    /// <summary>
    /// Gets the retained reconnect token returned by <c>welcome</c> or <c>response</c> frames for session resumption.
    /// </summary>
    public string? ReconnectToken { get; private set; }

    /// <summary>
    /// Gets the nonce sent with the most recent <see cref="SubscribeAsync"/> call.
    /// </summary>
    public string? LastSubscribeNonce { get; private set; }

    /// <summary>
    /// Gets a value indicating whether the underlying WebSocket is currently open.
    /// </summary>
    public bool IsConnected => this._socket?.State == WebSocketState.Open;

    /// <summary>
    /// Builds the Astro WebSocket URI, appending <c>reconnect_token</c> when resuming a prior session.
    /// </summary>
    /// <param name="endpointUri">The base Astro endpoint URI.</param>
    /// <param name="reconnectToken">Optional reconnect token obtained from a previous <c>welcome</c> frame.</param>
    /// <returns>The composed WebSocket URI.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="endpointUri"/> is <see langword="null"/>.</exception>
    public static Uri BuildWebSocketUri(Uri endpointUri, string? reconnectToken = null)
    {
        ArgumentNullException.ThrowIfNull(endpointUri);

        if (string.IsNullOrWhiteSpace(reconnectToken))
        {
            return endpointUri;
        }

        NameValueCollection queryParameters = new()
        {
            ["reconnect_token"] = reconnectToken.Trim()
        };

        return Util.BuildUri(endpointUri, queryParameters);
    }

    /// <summary>
    /// Computes the backoff delay for HTTP <c>429</c> or transient failures, honoring <c>Retry-After</c> when present.
    /// </summary>
    /// <param name="response">Optional HTTP response carrying status code and <c>Retry-After</c> headers.</param>
    /// <param name="attempt">The zero-based retry attempt index.</param>
    /// <param name="timeProvider">Optional clock used for HTTP-date <c>Retry-After</c> headers. Defaults to <see cref="TimeProvider.System"/>.</param>
    /// <param name="baseDelay">Optional initial exponential backoff delay. Defaults to 1 second.</param>
    /// <param name="maxDelay">Optional maximum delay cap. Defaults to 60 seconds.</param>
    /// <returns>The bounded backoff delay to wait before retrying.</returns>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="attempt"/> or either delay is negative.</exception>
    public static TimeSpan ComputeRetryDelay(
        HttpResponseMessage? response,
        int attempt,
        TimeProvider? timeProvider = null,
        TimeSpan? baseDelay = null,
        TimeSpan? maxDelay = null)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(attempt);

        TimeSpan initial = baseDelay ?? _defaultBaseRetryDelay;
        TimeSpan cap = maxDelay ?? _defaultMaxRetryDelay;
        if (initial < TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(baseDelay), baseDelay, "Base retry delay must not be negative.");
        }

        if (cap < TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(maxDelay), maxDelay, "Maximum retry delay must not be negative.");
        }

        if (response is not null
            && (response.StatusCode == HttpStatusCode.TooManyRequests || response.StatusCode == HttpStatusCode.ServiceUnavailable)
            && response.Headers.RetryAfter is not null)
        {
            if (response.Headers.RetryAfter.Delta is TimeSpan delta && delta >= TimeSpan.Zero)
            {
                return delta > cap ? cap : delta;
            }

            if (response.Headers.RetryAfter.Date is DateTimeOffset retryDate)
            {
                TimeProvider clock = timeProvider ?? TimeProvider.System;
                TimeSpan dateDelay = retryDate - clock.GetUtcNow();
                return dateDelay < TimeSpan.Zero ? TimeSpan.Zero : dateDelay > cap ? cap : dateDelay;
            }
        }

        double exponent = Math.Min(attempt, 30);
        double scaledMilliseconds = initial.TotalMilliseconds * Math.Pow(2.0, exponent);
        return TimeSpan.FromMilliseconds(Math.Min(scaledMilliseconds, cap.TotalMilliseconds));
    }

    /// <summary>
    /// Connects to the StreamElements Astro WebSocket endpoint and starts the bounded receive loop.
    /// </summary>
    /// <param name="reconnectToken">Optional reconnect token to resume a prior session.</param>
    /// <param name="cancellationToken">A token to cancel connection setup.</param>
    /// <returns>A task representing connection completion.</returns>
    /// <exception cref="ObjectDisposedException">Thrown when this client has already been disposed.</exception>
    /// <exception cref="InvalidOperationException">Thrown when the client is already connected.</exception>
    public async Task ConnectAsync(string? reconnectToken = null, CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref this._disposed) == 1, this);
        if (this.IsConnected)
        {
            throw new InvalidOperationException("The StreamElements Astro client is already connected.");
        }

        await this.DisconnectAsync(cancellationToken).ConfigureAwait(false);

        string? effectiveToken = string.IsNullOrWhiteSpace(reconnectToken) ? null : reconnectToken.Trim();
        Uri connectUri = BuildWebSocketUri(this.EndpointUri, effectiveToken);
        ClientWebSocket socket = this._webSocketFactory();
        bool ownershipTransferred = false;

        try
        {
            await socket.ConnectAsync(connectUri, cancellationToken).ConfigureAwait(false);
            _ = Interlocked.Exchange(ref this._closedNotified, 0);

            lock (this._stateLock)
            {
                ObjectDisposedException.ThrowIf(Volatile.Read(ref this._disposed) == 1, this);
                CancellationTokenSource sessionCts = new();
                CancellationToken sessionToken = sessionCts.Token;
                this._socket = socket;
                this._sessionCts = sessionCts;
                this.StartReceiveLoop(socket, sessionToken);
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
    /// Sends an Astro <c>subscribe</c> frame authorizing delivery for the specified topic.
    /// </summary>
    /// <param name="token">The authentication token (JWT, API key, or OAuth2 access token).</param>
    /// <param name="tokenType">The authentication token type.</param>
    /// <param name="topic">The Astro topic to subscribe to. Defaults to <see cref="ChannelActivitiesTopic"/>.</param>
    /// <param name="room">Optional room or channel identifier required for certain topics.</param>
    /// <param name="nonce">Optional client correlation nonce; auto-generated when omitted.</param>
    /// <param name="cancellationToken">A token to cancel the send operation.</param>
    /// <returns>The correlation nonce transmitted in the <c>subscribe</c> frame.</returns>
    /// <exception cref="ObjectDisposedException">Thrown when this client has already been disposed.</exception>
    /// <exception cref="ArgumentException">Thrown when <paramref name="token"/> or <paramref name="topic"/> is blank.</exception>
    /// <exception cref="InvalidOperationException">Thrown when the client is not currently connected.</exception>
    public async Task<string> SubscribeAsync(
        string token,
        StreamElementsTokenType tokenType = StreamElementsTokenType.Jwt,
        string topic = ChannelActivitiesTopic,
        string? room = null,
        string? nonce = null,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref this._disposed) == 1, this);
        ArgumentException.ThrowIfNullOrWhiteSpace(token);
        ArgumentException.ThrowIfNullOrWhiteSpace(topic);

        ClientWebSocket? socket = this._socket;
        if (socket is null || socket.State != WebSocketState.Open)
        {
            throw new InvalidOperationException("The StreamElements Astro client is not connected.");
        }

        string effectiveNonce = string.IsNullOrWhiteSpace(nonce) ? Guid.NewGuid().ToString("N") : nonce.Trim();
        StreamElementsAstroSubscribeData subscribeData = new()
        {
            Topic = topic.Trim(),
            Token = token.Trim(),
            TokenType = tokenType,
            Room = string.IsNullOrWhiteSpace(room) ? null : room.Trim()
        };

        StreamElementsAstroFrame frame = new()
        {
            Type = "subscribe",
            Nonce = effectiveNonce,
            Data = JsonSerializer.SerializeToElement(subscribeData, _jsonOptions)
        };

        this.LastSubscribeNonce = effectiveNonce;
        string serialized = JsonSerializer.Serialize(frame, _jsonOptions);
        await this.SendTextAsync(socket, serialized, cancellationToken).ConfigureAwait(false);
        return effectiveNonce;
    }

    /// <summary>
    /// Computes the next retry delay using this client's configured <see cref="TimeProvider"/>.
    /// </summary>
    /// <param name="response">Optional HTTP response carrying status code and <c>Retry-After</c> headers.</param>
    /// <param name="attempt">The zero-based retry attempt index.</param>
    /// <returns>The bounded backoff delay.</returns>
    public TimeSpan GetRetryDelay(HttpResponseMessage? response, int attempt) =>
        ComputeRetryDelay(response, attempt, this._timeProvider);

    /// <summary>
    /// Gracefully closes the active WebSocket connection and waits for the receive loop to terminate.
    /// </summary>
    /// <param name="cancellationToken">A token to cancel close handshake waiting.</param>
    /// <returns>A task representing disconnect completion.</returns>
    public async Task DisconnectAsync(CancellationToken cancellationToken = default)
    {
        CancellationTokenSource? sessionCts;
        ClientWebSocket? socket;
        Task? receiveTask;

        lock (this._stateLock)
        {
            sessionCts = this._sessionCts;
            this._sessionCts = null;
            socket = this._socket;
            this._socket = null;
            receiveTask = this._receiveTask;
            this._receiveTask = null;
        }

        try
        {
            if (sessionCts is not null)
            {
                await sessionCts.CancelAsync().ConfigureAwait(false);
            }

            if (socket is not null && socket.State == WebSocketState.Open)
            {
                await TryCloseGracefullyAsync(socket, WebSocketCloseStatus.NormalClosure, "Client disconnect.", cancellationToken).ConfigureAwait(false);
            }

            if (receiveTask is not null)
            {
                try
                {
                    await receiveTask.ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                }
            }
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
        if (Interlocked.Exchange(ref this._disposed, 1) == 1)
        {
            return;
        }

        await this.DisconnectAsync(CancellationToken.None).ConfigureAwait(false);
        this._sendLock.Dispose();
    }

    /// <summary>
    /// Starts the background receive loop for an established WebSocket session.
    /// </summary>
    /// <param name="socket">The connected WebSocket whose lifetime is managed until <see cref="DisconnectAsync"/> completes.</param>
    /// <param name="sessionToken">The cancellation token scoped to the active session.</param>
    private void StartReceiveLoop(ClientWebSocket socket, CancellationToken sessionToken) =>
        this._receiveTask = Task.Run(() => this.RunReceiveLoopAsync(socket, sessionToken), CancellationToken.None);

    /// <summary>
    /// Continuously reads bounded Astro JSON frames until cancellation, close, or overflow.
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

                if (messageType != WebSocketMessageType.Text || string.IsNullOrWhiteSpace(text))
                {
                    continue;
                }

                this.ProcessInboundFrame(text);
            }
        }
        catch (InvalidDataException exception)
        {
            await TryCloseGracefullyAsync(socket, WebSocketCloseStatus.MessageTooBig, "Inbound Astro frame exceeded size limit.", CancellationToken.None).ConfigureAwait(false);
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
    /// Parses a single inbound Astro JSON frame and dispatches the corresponding typed event.
    /// </summary>
    /// <param name="rawJson">The UTF-8 decoded JSON frame text.</param>
    private void ProcessInboundFrame(string rawJson)
    {
        try
        {
            using JsonDocument document = JsonDocument.Parse(rawJson);
            JsonElement root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return;
            }

            string? frameType = ReadOptionalString(root, "type");
            if (string.IsNullOrWhiteSpace(frameType))
            {
                return;
            }

            JsonElement? dataElement = root.TryGetProperty("data", out JsonElement rawData) && rawData.ValueKind != JsonValueKind.Undefined
                ? rawData
                : null;

            switch (frameType.Trim().ToUpperInvariant())
            {
                case "WELCOME":
                    this.HandleWelcomeFrame(root, dataElement);
                    break;

                case "RESPONSE":
                    this.HandleResponseFrame(root, dataElement);
                    break;

                case "MESSAGE":
                    this.HandleMessageFrame(root, dataElement);
                    break;

                default:
                    break;
            }
        }
        catch (JsonException)
        {
        }
    }

    /// <summary>
    /// Handles an Astro <c>welcome</c> frame and retains any supplied <c>reconnect_token</c>.
    /// </summary>
    /// <param name="root">The root JSON frame element.</param>
    /// <param name="dataElement">The optional nested <c>data</c> object.</param>
    private void HandleWelcomeFrame(JsonElement root, JsonElement? dataElement)
    {
        string? connectionId = (dataElement.HasValue && dataElement.Value.ValueKind == JsonValueKind.Object
                ? ReadOptionalString(dataElement.Value, "connection_id", "connectionId")
                : null)
            ?? ReadOptionalString(root, "connection_id", "connectionId");

        string? reconnectToken = (dataElement.HasValue && dataElement.Value.ValueKind == JsonValueKind.Object
                ? ReadOptionalString(dataElement.Value, "reconnect_token", "reconnectToken")
                : null)
            ?? ReadOptionalString(root, "reconnect_token", "reconnectToken");

        if (!string.IsNullOrWhiteSpace(connectionId))
        {
            this.ConnectionId = connectionId;
        }

        if (!string.IsNullOrWhiteSpace(reconnectToken))
        {
            this.ReconnectToken = reconnectToken;
        }

        this.WelcomeReceived?.Invoke(this, new(connectionId, reconnectToken));
    }

    /// <summary>
    /// Handles an Astro <c>response</c> frame, capturing updated reconnect tokens when supplied.
    /// </summary>
    /// <param name="root">The root JSON frame element.</param>
    /// <param name="dataElement">The optional nested <c>data</c> element.</param>
    private void HandleResponseFrame(JsonElement root, JsonElement? dataElement)
    {
        string? nonce = ReadOptionalString(root, "nonce");
        string? error = ReadOptionalString(root, "error");
        if (dataElement.HasValue && dataElement.Value.ValueKind == JsonValueKind.Object)
        {
            string? reconnectToken = ReadOptionalString(dataElement.Value, "reconnect_token", "reconnectToken");
            if (!string.IsNullOrWhiteSpace(reconnectToken))
            {
                this.ReconnectToken = reconnectToken;
            }

            error ??= ReadOptionalString(dataElement.Value, "error");
        }

        bool succeeded = string.IsNullOrWhiteSpace(error);
        this.SubscribeResponseReceived?.Invoke(this, new(nonce, succeeded, error, dataElement?.GetRawText()));
    }

    /// <summary>
    /// Handles an Astro <c>message</c> frame carrying a channel activity event.
    /// </summary>
    /// <param name="root">The root JSON frame element.</param>
    /// <param name="dataElement">The optional nested <c>data</c> element.</param>
    private void HandleMessageFrame(JsonElement root, JsonElement? dataElement)
    {
        if (!dataElement.HasValue || dataElement.Value.ValueKind != JsonValueKind.Object)
        {
            return;
        }

        string? topic = ReadOptionalString(root, "topic");
        StreamElementsActivity? activity = StreamElementsActivity.FromJsonElement(topic, dataElement.Value);
        if (activity is not null)
        {
            this.ActivityReceived?.Invoke(this, new(activity));
        }
    }

    /// <summary>
    /// Receives a complete bounded WebSocket message using pooled byte chunks.
    /// </summary>
    /// <param name="socket">The active WebSocket connection.</param>
    /// <param name="cancellationToken">A token to cancel the receive operation.</param>
    /// <returns>The message type, decoded UTF-8 payload, and optional close metadata.</returns>
    /// <exception cref="InvalidDataException">Thrown when the inbound message exceeds <see cref="_maxMessageBytes"/>.</exception>
    private async Task<(WebSocketMessageType MessageType, string? Text, WebSocketCloseStatus? CloseStatus, string? CloseDescription)> ReceiveMessageAsync(
        ClientWebSocket socket,
        CancellationToken cancellationToken)
    {
        byte[] chunkBuffer = ArrayPool<byte>.Shared.Rent(this._receiveBufferBytes);
        byte[]? assembledBuffer = null;
        int totalBytes = 0;

        try
        {
            while (true)
            {
                ValueWebSocketReceiveResult result = await socket
                    .ReceiveAsync(chunkBuffer.AsMemory(0, this._receiveBufferBytes), cancellationToken)
                    .ConfigureAwait(false);

                if (result.MessageType == WebSocketMessageType.Close)
                {
                    return (WebSocketMessageType.Close, null, socket.CloseStatus, socket.CloseStatusDescription);
                }

                if (result.Count > this._maxMessageBytes - totalBytes)
                {
                    throw new InvalidDataException($"Inbound Astro WebSocket frame exceeded the {this._maxMessageBytes}-byte limit.");
                }

                if (result.EndOfMessage && totalBytes == 0)
                {
                    if (result.MessageType != WebSocketMessageType.Text)
                    {
                        return (result.MessageType, null, null, null);
                    }

                    string singleFrameText = Encoding.UTF8.GetString(chunkBuffer.AsSpan(0, result.Count));
                    return (WebSocketMessageType.Text, singleFrameText, null, null);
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
                    if (result.MessageType != WebSocketMessageType.Text)
                    {
                        return (result.MessageType, null, null, null);
                    }

                    string assembledText = Encoding.UTF8.GetString(assembledBuffer.AsSpan(0, totalBytes));
                    return (WebSocketMessageType.Text, assembledText, null, null);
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
    /// Sends a UTF-8 text frame using serialized semaphore locking.
    /// </summary>
    /// <param name="socket">The active WebSocket connection.</param>
    /// <param name="text">The JSON text payload to transmit.</param>
    /// <param name="cancellationToken">A token to cancel the send operation.</param>
    private async Task SendTextAsync(ClientWebSocket socket, string text, CancellationToken cancellationToken)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(text);
        await this._sendLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await socket
                .SendAsync(bytes.AsMemory(), WebSocketMessageType.Text, endOfMessage: true, cancellationToken)
                .ConfigureAwait(false);
        }
        finally
        {
            _ = this._sendLock.Release();
        }
    }

    /// <summary>
    /// Raises <see cref="Closed"/> at most once per active connection lifecycle.
    /// </summary>
    /// <param name="closeStatus">The WebSocket close status, if available.</param>
    /// <param name="closeDescription">The close reason description, if available.</param>
    private void RaiseClosedOnce(WebSocketCloseStatus? closeStatus, string? closeDescription)
    {
        if (Interlocked.Exchange(ref this._closedNotified, 1) == 0)
        {
            this.Closed?.Invoke(this, new(closeStatus, closeDescription));
        }
    }

    /// <summary>
    /// Attempts to complete a graceful WebSocket close handshake without throwing transport errors.
    /// </summary>
    /// <param name="socket">The socket to close.</param>
    /// <param name="status">The WebSocket close status code.</param>
    /// <param name="description">The close reason text.</param>
    /// <param name="cancellationToken">A token to cancel handshake waiting.</param>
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
            await socket.CloseAsync(status, description, cancellationToken).ConfigureAwait(false);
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
    /// Reads the first matching string property from a JSON object.
    /// </summary>
    /// <param name="element">The parent JSON object.</param>
    /// <param name="propertyNames">Ordered candidate property names.</param>
    /// <returns>The trimmed string value, or <see langword="null"/> when absent.</returns>
    private static string? ReadOptionalString(JsonElement element, params string[] propertyNames)
    {
        foreach (string name in propertyNames)
        {
            if (element.TryGetProperty(name, out JsonElement exact) && exact.ValueKind == JsonValueKind.String)
            {
                string? value = exact.GetString();
                return string.IsNullOrWhiteSpace(value) ? null : value.Trim();
            }
        }

        foreach (string name in propertyNames)
        {
            foreach (JsonProperty property in element.EnumerateObject())
            {
                if (string.Equals(property.Name, name, StringComparison.OrdinalIgnoreCase) && property.Value.ValueKind == JsonValueKind.String)
                {
                    string? value = property.Value.GetString();
                    return string.IsNullOrWhiteSpace(value) ? null : value.Trim();
                }
            }
        }

        return null;
    }
}
