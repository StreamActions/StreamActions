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
using StreamActions.Common.Attributes;
using StreamActions.Discord.Exceptions;
using StreamActions.Discord.Gateway.Events;
using System.Buffers;
using System.Collections.Specialized;
using System.Globalization;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;

namespace StreamActions.Discord.Gateway;

/// <summary>
/// Manages a single Discord Gateway v10 WebSocket shard lifecycle including <c>HELLO</c>, <c>TimeProvider</c>-driven heartbeats, zombie detection, <c>IDENTIFY</c>, <c>RESUME</c>, <c>RECONNECT</c>, and <c>ArrayPool&lt;byte&gt;</c> frame assembly.
/// </summary>
[DocParser("Discord Gateway", 283, "https://docs.discord.com/developers/events/gateway", "discord/DiscordParser")]
public sealed class DiscordGatewayShardClient : IAsyncDisposable, IDisposable
{
    #region Public Constants

    /// <summary>
    /// Default maximum assembled WebSocket payload size (4 MiB).
    /// </summary>
    public const int DefaultMaxMessageBytes = 4 * 1024 * 1024;

    /// <summary>
    /// Default rented <see cref="ArrayPool{T}"/> receive buffer chunk size (4 KiB).
    /// </summary>
    public const int DefaultReceiveBufferBytes = 4096;

    #endregion Public Constants

    #region Private Fields

    /// <summary>
    /// Indicates whether <see cref="DiscordGatewayIntents.MessageContent"/> is explicitly permitted.
    /// </summary>
    private readonly bool _allowMessageContentIntent;

    /// <summary>
    /// The initial Gateway WebSocket URI.
    /// </summary>
    private readonly Uri _gatewayUri;

    /// <summary>
    /// Multiplier applied to the first heartbeat interval.
    /// </summary>
    private readonly double _initialHeartbeatDelayFactor;

    /// <summary>
    /// Synchronization lock protecting lifecycle and session state fields.
    /// </summary>
    private readonly Lock _lock = new();

    /// <summary>
    /// Maximum allowed assembled WebSocket message size in bytes.
    /// </summary>
    private readonly int _maxMessageBytes;

    /// <summary>
    /// Optional asynchronous dispatch callback supplied via options.
    /// </summary>
    private readonly Func<DiscordGatewayDispatchEvent, CancellationToken, ValueTask>? _onDispatch;

    /// <summary>
    /// Rented <see cref="ArrayPool{T}"/> buffer chunk size in bytes.
    /// </summary>
    private readonly int _receiveBufferBytes;

    /// <summary>
    /// Delay before reconnecting after an unexpected disconnect or non-resumable session invalidation.
    /// </summary>
    private readonly TimeSpan _reconnectDelay;

    /// <summary>
    /// Serializes outbound WebSocket send frames for the active socket.
    /// </summary>
    private readonly SemaphoreSlim _sendLock = new(1, 1);

    /// <summary>
    /// Time provider used for heartbeat intervals and reconnect delays.
    /// </summary>
    private readonly TimeProvider _timeProvider;

    /// <summary>
    /// Bot authentication token used in <c>IDENTIFY</c> and <c>RESUME</c>.
    /// </summary>
    private readonly string _token;

    /// <summary>
    /// Optional custom WebSocket factory.
    /// </summary>
    private readonly Func<ClientWebSocket> _webSocketFactory;

    /// <summary>
    /// The active <see cref="ClientWebSocket"/> connection, if any.
    /// </summary>
    private ClientWebSocket? _activeSocket;

    /// <summary>
    /// Tracks whether a sent heartbeat is currently awaiting <c>HEARTBEAT_ACK</c>.
    /// </summary>
    private volatile bool _awaitingHeartbeatAck;

    /// <summary>
    /// Number of heartbeats sent by this shard.
    /// </summary>
    private long _heartbeatCount;

    /// <summary>
    /// Number of <c>IDENTIFY</c> payloads sent by this shard.
    /// </summary>
    private long _identifyCount;

    /// <summary>
    /// Last received dispatch sequence number (<c>s</c>).
    /// </summary>
    private long? _lastSequence;

    /// <summary>
    /// Number of <c>RESUME</c> payloads sent by this shard.
    /// </summary>
    private long _resumeCount;

    /// <summary>
    /// Resumable Gateway URI received from <c>READY</c>.
    /// </summary>
    private Uri? _resumeGatewayUrl;

    /// <summary>
    /// Background run task for the shard's connect/receive/reconnect loop.
    /// </summary>
    private Task? _runTask;

    /// <summary>
    /// Active Gateway session ID received from <c>READY</c>.
    /// </summary>
    private string? _sessionId;

    /// <summary>
    /// Cancellation source used to stop the shard cleanly.
    /// </summary>
    private CancellationTokenSource? _stopCts;

    /// <summary>
    /// Count of zombie disconnections triggered when <c>HEARTBEAT_ACK</c> was missed.
    /// </summary>
    private long _zombieDisconnectCount;

    #endregion Private Fields

    #region Public Constructors

    /// <summary>
    /// Initializes a new instance of the <see cref="DiscordGatewayShardClient"/> class.
    /// </summary>
    /// <param name="options">The shard configuration options.</param>
    /// <exception cref="ArgumentNullException"><paramref name="options"/>, <see cref="DiscordGatewayShardOptions.Token"/>, or <see cref="DiscordGatewayShardOptions.GatewayUri"/> is <see langword="null"/> or invalid.</exception>
    /// <exception cref="ArgumentOutOfRangeException">Shard identifiers, buffer sizes, or delay factors are out of valid bounds.</exception>
    /// <exception cref="DiscordGatewayException">Requested Gateway intents violate policy.</exception>
    public DiscordGatewayShardClient(DiscordGatewayShardOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        if (string.IsNullOrWhiteSpace(options.Token))
        {
            throw new ArgumentNullException(nameof(options), "Gateway bot token cannot be null or whitespace.");
        }

        ArgumentNullException.ThrowIfNull(options.GatewayUri);

        this.ShardId = options.ShardId ?? 0;
        this.NumShards = options.NumShards ?? 1;
        ArgumentOutOfRangeException.ThrowIfNegative(this.ShardId);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(this.NumShards);
        if (this.ShardId >= this.NumShards)
        {
            throw new ArgumentOutOfRangeException(nameof(options), this.ShardId, $"ShardId ({this.ShardId}) must be less than NumShards ({this.NumShards}).");
        }

        this._allowMessageContentIntent = options.AllowMessageContentIntent ?? false;
        this.Intents = DiscordGatewayIntentValidator.Validate(
            options.Intents ?? DiscordGatewayIntents.Guilds,
            this._allowMessageContentIntent);

        this._token = options.Token;
        this._gatewayUri = EnsureGatewayQueryParameters(options.GatewayUri);
        this._timeProvider = options.TimeProvider ?? TimeProvider.System;
        this._maxMessageBytes = options.MaxMessageBytes ?? DefaultMaxMessageBytes;
        this._receiveBufferBytes = options.ReceiveBufferBytes ?? DefaultReceiveBufferBytes;
        this._reconnectDelay = options.ReconnectDelay ?? TimeSpan.FromMilliseconds(500);
        this._initialHeartbeatDelayFactor = options.InitialHeartbeatDelayFactor ?? 1.0;
        this._onDispatch = options.OnDispatch;
        this._webSocketFactory = options.WebSocketFactory ?? (() => new ClientWebSocket());

        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(this._maxMessageBytes);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(this._receiveBufferBytes);
        ArgumentOutOfRangeException.ThrowIfLessThan(this._reconnectDelay, TimeSpan.Zero);
        if (this._initialHeartbeatDelayFactor is <= 0.0 or > 1.0)
        {
            throw new ArgumentOutOfRangeException(nameof(options), this._initialHeartbeatDelayFactor, "InitialHeartbeatDelayFactor must be in (0.0, 1.0].");
        }
    }

    #endregion Public Constructors

    #region Public Events

    /// <summary>
    /// Raised synchronously when a <c>DISPATCH</c> (<c>op: 0</c>) Gateway event is received.
    /// </summary>
    public event EventHandler<DiscordGatewayDispatchEvent>? DispatchReceived;

    /// <summary>
    /// Raised when the shard stops due to a fatal Gateway error or non-resumable close code.
    /// </summary>
    public event EventHandler<DiscordGatewayException>? Faulted;

    #endregion Public Events

    #region Public Properties

    /// <summary>
    /// Gets the fatal exception that terminated the shard loop, if any.
    /// </summary>
    public DiscordGatewayException? FatalException
    {
        get
        {
            lock (this._lock)
            {
                return field;
            }
        }

        private set
        {
            lock (this._lock)
            {
                field = value;
            }
        }
    }

    /// <summary>
    /// Gets the total number of <c>HEARTBEAT</c> frames transmitted by this shard.
    /// </summary>
    public long HeartbeatCount => Interlocked.Read(ref this._heartbeatCount);

    /// <summary>
    /// Gets the total number of <c>IDENTIFY</c> payloads sent by this shard.
    /// </summary>
    public long IdentifyCount => Interlocked.Read(ref this._identifyCount);

    /// <summary>
    /// Gets the validated <see cref="DiscordGatewayIntents"/> bitmask configured for this shard.
    /// </summary>
    public DiscordGatewayIntents Intents { get; }

    /// <summary>
    /// Gets a value indicating whether the shard WebSocket is currently open.
    /// </summary>
    public bool IsConnected
    {
        get
        {
            lock (this._lock)
            {
                return this._activeSocket?.State == WebSocketState.Open;
            }
        }
    }

    /// <summary>
    /// Gets the last sequence number (<c>s</c>) observed on a <c>DISPATCH</c> frame.
    /// </summary>
    public long? LastSequence
    {
        get
        {
            lock (this._lock)
            {
                return this._lastSequence;
            }
        }
    }

    /// <summary>
    /// Gets the total shard count (<c>num_shards</c>) configured for this bot.
    /// </summary>
    public int NumShards { get; }

    /// <summary>
    /// Gets the total number of <c>RESUME</c> payloads sent by this shard.
    /// </summary>
    public long ResumeCount => Interlocked.Read(ref this._resumeCount);

    /// <summary>
    /// Gets the <c>resume_gateway_url</c> received in the latest <c>READY</c> event, if any.
    /// </summary>
    public Uri? ResumeGatewayUrl
    {
        get
        {
            lock (this._lock)
            {
                return this._resumeGatewayUrl;
            }
        }
    }

    /// <summary>
    /// Gets the active session identifier received in the latest <c>READY</c> event, if any.
    /// </summary>
    public string? SessionId
    {
        get
        {
            lock (this._lock)
            {
                return this._sessionId;
            }
        }
    }

    /// <summary>
    /// Gets the zero-based shard index (<c>shard_id</c>) handled by this client.
    /// </summary>
    public int ShardId { get; }

    /// <summary>
    /// Gets the number of times zombie detection closed a connection after missing a <c>HEARTBEAT_ACK</c>.
    /// </summary>
    public long ZombieDisconnectCount => Interlocked.Read(ref this._zombieDisconnectCount);

    #endregion Public Properties

    #region Public Methods

    /// <summary>
    /// Connects the shard to the Gateway and starts the background event, heartbeat, and reconnect loop.
    /// </summary>
    /// <param name="cancellationToken">A cancellation token to cancel initial connection.</param>
    /// <returns>A <see cref="Task"/> that completes once the initial WebSocket connection is open.</returns>
    /// <exception cref="InvalidOperationException">The shard is already running.</exception>
    public async Task StartAsync(CancellationToken cancellationToken = default)
    {
        TaskCompletionSource initialConnectTcs = new(TaskCreationOptions.RunContinuationsAsynchronously);

        lock (this._lock)
        {
            if (this._runTask is not null && !this._runTask.IsCompleted)
            {
                throw new InvalidOperationException($"Gateway shard {this.ShardId} is already started.");
            }

            this.FatalException = null;
            this._stopCts?.Dispose();
            this._stopCts = new CancellationTokenSource();
            CancellationToken stopToken = this._stopCts.Token;
            this._runTask = Task.Run(() => this.RunLoopAsync(initialConnectTcs, stopToken), CancellationToken.None);
        }

        using CancellationTokenRegistration reg = cancellationToken.Register(
            static state => ((TaskCompletionSource)state!).TrySetCanceled(),
            initialConnectTcs);

        await initialConnectTcs.Task.ConfigureAwait(false);
    }

    /// <summary>
    /// Gracefully stops the shard, closes any open WebSocket, and waits for the background loop to exit.
    /// </summary>
    /// <param name="cancellationToken">A cancellation token to cancel waiting for shutdown.</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous shutdown.</returns>
    public async Task StopAsync(CancellationToken cancellationToken = default)
    {
        CancellationTokenSource? stopCts;
        Task? runTask;
        ClientWebSocket? activeSocket;

        lock (this._lock)
        {
            stopCts = this._stopCts;
            runTask = this._runTask;
            activeSocket = this._activeSocket;
        }

        if (stopCts is not null)
        {
            await stopCts.CancelAsync().ConfigureAwait(false);
        }

        if (activeSocket is not null && activeSocket.State is WebSocketState.Open or WebSocketState.CloseReceived)
        {
            try
            {
                await activeSocket.CloseAsync(WebSocketCloseStatus.NormalClosure, "Client stopping", cancellationToken).ConfigureAwait(false);
            }
            catch (WebSocketException)
            {
                activeSocket.Abort();
            }
            catch (OperationCanceledException)
            {
                activeSocket.Abort();
            }
        }

        if (runTask is not null)
        {
            await runTask.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Sends an arbitrary Gateway opcode payload over the active WebSocket connection.
    /// </summary>
    /// <param name="opcode">The <see cref="DiscordGatewayOpcodes"/> value.</param>
    /// <param name="data">The payload data object serialized as <c>d</c>.</param>
    /// <param name="cancellationToken">A cancellation token to cancel the send.</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous send operation.</returns>
    /// <exception cref="InvalidOperationException">The shard WebSocket is not currently open.</exception>
    public Task SendOpcodeAsync(DiscordGatewayOpcodes opcode, object? data, CancellationToken cancellationToken = default)
    {
        ClientWebSocket? socket;
        lock (this._lock)
        {
            socket = this._activeSocket;
        }

        return socket is null || socket.State != WebSocketState.Open
            ? throw new InvalidOperationException($"Gateway shard {this.ShardId} is not connected.")
            : this.SendEnvelopeAsync(socket, opcode, data, cancellationToken);
    }

    /// <summary>
    /// Stops the shard and releases all owned resources.
    /// </summary>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous disposal.</returns>
    public async ValueTask DisposeAsync()
    {
        try
        {
            await this.StopAsync(CancellationToken.None).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // Ignore shutdown cancellations during disposal.
        }

        this._stopCts?.Dispose();
        this._sendLock.Dispose();
    }

    /// <summary>
    /// Synchronously stops and disposes the shard client.
    /// </summary>
    public void Dispose() => this.DisposeAsync().AsTask().ConfigureAwait(false).GetAwaiter().GetResult();

    #endregion Public Methods

    #region Private Methods

    /// <summary>
    /// Main connection and reconnection loop for the shard.
    /// </summary>
    /// <param name="initialConnectTcs">Completion source signaled once the first connection opens or fails.</param>
    /// <param name="stopToken">Cancellation token signaled when stopping the shard.</param>
    /// <returns>A <see cref="Task"/> representing the shard lifecycle.</returns>
    private async Task RunLoopAsync(TaskCompletionSource initialConnectTcs, CancellationToken stopToken)
    {
        bool initialSignaled = false;

        while (!stopToken.IsCancellationRequested)
        {
            ClientWebSocket socket = this._webSocketFactory();
            Uri targetUri;
            lock (this._lock)
            {
                targetUri = this._resumeGatewayUrl is not null
                    ? EnsureGatewayQueryParameters(this._resumeGatewayUrl)
                    : this._gatewayUri;
                this._activeSocket = socket;
            }

            try
            {
                await socket.ConnectAsync(targetUri, stopToken).ConfigureAwait(false);
                if (!initialSignaled)
                {
                    initialSignaled = true;
                    _ = initialConnectTcs.TrySetResult();
                }

                SessionOutcome outcome = await this.RunSessionAsync(socket, stopToken).ConfigureAwait(false);
                if (outcome.IsFatal)
                {
                    if (outcome.FatalError is not null)
                    {
                        this.FatalException = outcome.FatalError;
                        this.Faulted?.Invoke(this, outcome.FatalError);
                    }

                    break;
                }

                if (outcome.ClearSession)
                {
                    this.ClearSessionState();
                }
            }
            catch (OperationCanceledException) when (stopToken.IsCancellationRequested)
            {
                if (!initialSignaled)
                {
                    _ = initialConnectTcs.TrySetCanceled(stopToken);
                }

                break;
            }
            catch (DiscordGatewayException ex) when (ex.CloseCode is (int)WebSocketCloseStatus.MessageTooBig)
            {
                if (!initialSignaled)
                {
                    initialSignaled = true;
                    _ = initialConnectTcs.TrySetException(ex);
                }

                this.FatalException = ex;
                this.Faulted?.Invoke(this, ex);
                break;
            }
            catch (Exception ex) when (!initialSignaled)
            {
                initialSignaled = true;
                _ = initialConnectTcs.TrySetException(ex);
                break;
            }
            catch (WebSocketException)
            {
                // Transient transport error after initial connection: reconnect and attempt RESUME.
            }
            finally
            {
                lock (this._lock)
                {
                    if (ReferenceEquals(this._activeSocket, socket))
                    {
                        this._activeSocket = null;
                    }
                }

                socket.Dispose();
            }

            if (stopToken.IsCancellationRequested)
            {
                break;
            }

            if (this._reconnectDelay > TimeSpan.Zero)
            {
                try
                {
                    await Task.Delay(this._reconnectDelay, this._timeProvider, stopToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (stopToken.IsCancellationRequested)
                {
                    break;
                }
            }
        }
    }

    /// <summary>
    /// Runs a single connected Gateway WebSocket session until close, reconnect, invalidation, or cancellation.
    /// </summary>
    /// <param name="socket">The open <see cref="ClientWebSocket"/>.</param>
    /// <param name="stopToken">Cancellation token signaled when stopping the shard.</param>
    /// <returns>The <see cref="SessionOutcome"/> describing whether to resume, re-identify, or fault.</returns>
    private async Task<SessionOutcome> RunSessionAsync(ClientWebSocket socket, CancellationToken stopToken)
    {
        using CancellationTokenSource sessionCts = CancellationTokenSource.CreateLinkedTokenSource(stopToken);
        Task? heartbeatTask = null;
        bool zombieDetected = false;

        try
        {
            while (!sessionCts.IsCancellationRequested && socket.State == WebSocketState.Open)
            {
                (WebSocketMessageType messageType, string? jsonText, WebSocketCloseStatus? closeStatus, string? closeDescription) =
                    await this.ReceiveMessageAsync(socket, sessionCts.Token).ConfigureAwait(false);

                if (messageType == WebSocketMessageType.Close)
                {
                    int? closeCode = closeStatus.HasValue ? (int)closeStatus.Value : null;
                    return EvaluateCloseOutcome(closeCode, closeDescription, zombieDetected);
                }

                if (string.IsNullOrWhiteSpace(jsonText))
                {
                    continue;
                }

                DiscordGatewayPayload? payload = JsonSerializer.Deserialize<DiscordGatewayPayload>(jsonText, DiscordApiConstants.SerializerOptions);
                if (payload?.Opcode is null)
                {
                    continue;
                }

                switch (payload.Opcode.Value)
                {
                    case DiscordGatewayOpcodes.Hello:
                        {
                            DiscordGatewayHelloPayload? hello = payload.Data?.Deserialize<DiscordGatewayHelloPayload>(DiscordApiConstants.SerializerOptions);
                            int intervalMs = hello?.HeartbeatIntervalMilliseconds is > 0
                                ? hello.HeartbeatIntervalMilliseconds.Value
                                : 41250;

                            this._awaitingHeartbeatAck = false;
                            heartbeatTask ??= this.RunHeartbeatLoopAsync(
                                socket,
                                intervalMs,
                                () => zombieDetected = true,
                                sessionCts.Token);

                            await this.SendIdentifyOrResumeAsync(socket, sessionCts.Token).ConfigureAwait(false);
                            break;
                        }

                    case DiscordGatewayOpcodes.Heartbeat:
                        {
                            await this.SendHeartbeatAsync(socket, sessionCts.Token).ConfigureAwait(false);
                            break;
                        }

                    case DiscordGatewayOpcodes.HeartbeatAck:
                        {
                            this._awaitingHeartbeatAck = false;
                            break;
                        }

                    case DiscordGatewayOpcodes.Dispatch:
                        {
                            await this.HandleDispatchAsync(payload, sessionCts.Token).ConfigureAwait(false);
                            break;
                        }

                    case DiscordGatewayOpcodes.Reconnect:
                        {
                            await TryCloseGracefullyAsync(socket, WebSocketCloseStatus.NormalClosure, "Gateway requested reconnect", sessionCts.Token).ConfigureAwait(false);
                            return new SessionOutcome(IsFatal: false, ClearSession: false, FatalError: null);
                        }

                    case DiscordGatewayOpcodes.InvalidSession:
                        {
                            bool resumable = payload.Data.HasValue && payload.Data.Value.ValueKind == JsonValueKind.True;
                            await TryCloseGracefullyAsync(socket, WebSocketCloseStatus.NormalClosure, "Invalid session", sessionCts.Token).ConfigureAwait(false);
                            return new SessionOutcome(IsFatal: false, ClearSession: !resumable, FatalError: null);
                        }

                    case DiscordGatewayOpcodes.Identify:
                        break;
                    case DiscordGatewayOpcodes.PresenceUpdate:
                        break;
                    case DiscordGatewayOpcodes.VoiceStateUpdate:
                        break;
                    case DiscordGatewayOpcodes.Resume:
                        break;
                    case DiscordGatewayOpcodes.RequestGuildMembers:
                        break;
                    default:
                        break;
                }
            }

            if (zombieDetected)
            {
                return new SessionOutcome(IsFatal: false, ClearSession: false, FatalError: null);
            }

            int? finalCloseCode = socket.CloseStatus.HasValue ? (int)socket.CloseStatus.Value : null;
            return EvaluateCloseOutcome(finalCloseCode, socket.CloseStatusDescription, zombieDetected);
        }
        catch (WebSocketException) when (zombieDetected)
        {
            return new SessionOutcome(IsFatal: false, ClearSession: false, FatalError: null);
        }
        catch (OperationCanceledException) when (zombieDetected && !stopToken.IsCancellationRequested)
        {
            return new SessionOutcome(IsFatal: false, ClearSession: false, FatalError: null);
        }
        finally
        {
            await sessionCts.CancelAsync().ConfigureAwait(false);
            if (heartbeatTask is not null)
            {
                try
                {
                    await heartbeatTask.ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    // Expected on session teardown.
                }
            }
        }
    }

    /// <summary>
    /// Receives a complete WebSocket text message using <see cref="ArrayPool{T}"/> buffers while enforcing <see cref="_maxMessageBytes"/>.
    /// </summary>
    /// <param name="socket">The active <see cref="ClientWebSocket"/>.</param>
    /// <param name="cancellationToken">A cancellation token for the receive operation.</param>
    /// <returns>The message type, decoded UTF-8 JSON payload, and optional close metadata.</returns>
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
                ValueWebSocketReceiveResult result = await socket.ReceiveAsync(chunkBuffer.AsMemory(), cancellationToken).ConfigureAwait(false);

                if (result.MessageType == WebSocketMessageType.Close)
                {
                    return (WebSocketMessageType.Close, null, socket.CloseStatus, socket.CloseStatusDescription);
                }

                if (result.Count > this._maxMessageBytes - totalBytes)
                {
                    await TryCloseGracefullyAsync(
                        socket,
                        WebSocketCloseStatus.MessageTooBig,
                        $"Gateway message exceeded maximum frame limit of {this._maxMessageBytes} bytes.",
                        CancellationToken.None).ConfigureAwait(false);

                    throw new DiscordGatewayException(
                        (int)WebSocketCloseStatus.MessageTooBig,
                        $"Gateway message exceeded maximum size of {this._maxMessageBytes} bytes.");
                }

                if (result.EndOfMessage && totalBytes == 0)
                {
                    string singleFrameText = Encoding.UTF8.GetString(chunkBuffer.AsSpan(0, result.Count));
                    return (result.MessageType, singleFrameText, null, null);
                }

                int requiredCapacity = totalBytes + result.Count;
                if (assembledBuffer is null)
                {
                    int initialSize = Math.Max(this._receiveBufferBytes * 2, requiredCapacity);
                    assembledBuffer = ArrayPool<byte>.Shared.Rent(initialSize);
                }
                else if (assembledBuffer.Length < requiredCapacity)
                {
                    int newSize = Math.Max(assembledBuffer.Length * 2, requiredCapacity);
                    byte[] grown = ArrayPool<byte>.Shared.Rent(newSize);
                    assembledBuffer.AsSpan(0, totalBytes).CopyTo(grown);
                    ArrayPool<byte>.Shared.Return(assembledBuffer);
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
            ArrayPool<byte>.Shared.Return(chunkBuffer);
            if (assembledBuffer is not null)
            {
                ArrayPool<byte>.Shared.Return(assembledBuffer);
            }
        }
    }

    /// <summary>
    /// Runs the <see cref="TimeProvider"/>-driven heartbeat loop with zombie <c>HEARTBEAT_ACK</c> detection.
    /// </summary>
    /// <param name="socket">The active <see cref="ClientWebSocket"/>.</param>
    /// <param name="intervalMilliseconds">The Gateway heartbeat interval in milliseconds.</param>
    /// <param name="onZombieDetected">Callback invoked when a missed <c>HEARTBEAT_ACK</c> forces socket teardown.</param>
    /// <param name="cancellationToken">Session cancellation token.</param>
    /// <returns>A <see cref="Task"/> representing the heartbeat background loop.</returns>
    private async Task RunHeartbeatLoopAsync(
        ClientWebSocket socket,
        int intervalMilliseconds,
        Action onZombieDetected,
        CancellationToken cancellationToken)
    {
        TimeSpan interval = TimeSpan.FromMilliseconds(intervalMilliseconds);
        TimeSpan firstDelay = TimeSpan.FromMilliseconds(Math.Max(1.0, intervalMilliseconds * this._initialHeartbeatDelayFactor));

        await Task.Delay(firstDelay, this._timeProvider, cancellationToken).ConfigureAwait(false);

        while (!cancellationToken.IsCancellationRequested && socket.State == WebSocketState.Open)
        {
            if (this._awaitingHeartbeatAck)
            {
                _ = Interlocked.Increment(ref this._zombieDisconnectCount);
                onZombieDetected();
                socket.Abort();
                return;
            }

            this._awaitingHeartbeatAck = true;
            await this.SendHeartbeatAsync(socket, cancellationToken).ConfigureAwait(false);
            await Task.Delay(interval, this._timeProvider, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Sends either <c>RESUME</c> (when session state exists) or <c>IDENTIFY</c> with <c>[ShardId, NumShards]</c>.
    /// </summary>
    /// <param name="socket">The open <see cref="ClientWebSocket"/>.</param>
    /// <param name="cancellationToken">Session cancellation token.</param>
    /// <returns>A <see cref="Task"/> representing the send operation.</returns>
    private async Task SendIdentifyOrResumeAsync(ClientWebSocket socket, CancellationToken cancellationToken)
    {
        string? sessionId;
        long? sequence;

        lock (this._lock)
        {
            sessionId = this._sessionId;
            sequence = this._lastSequence;
        }

        if (!string.IsNullOrWhiteSpace(sessionId) && sequence.HasValue)
        {
            DiscordGatewayResumePayload resume = new()
            {
                Token = this._token,
                SessionId = sessionId,
                Sequence = sequence.Value
            };

            _ = Interlocked.Increment(ref this._resumeCount);
            await this.SendEnvelopeAsync(socket, DiscordGatewayOpcodes.Resume, resume, cancellationToken).ConfigureAwait(false);
            return;
        }

        DiscordGatewayIdentifyPayload identify = new()
        {
            Token = this._token,
            Intents = (int)this.Intents,
            Shard = [this.ShardId, this.NumShards],
            Properties = new DiscordGatewayConnectionProperties
            {
                Os = Environment.OSVersion.Platform.ToString(),
                Browser = "StreamActions.Discord",
                Device = "StreamActions.Discord"
            }
        };

        _ = Interlocked.Increment(ref this._identifyCount);
        await this.SendEnvelopeAsync(socket, DiscordGatewayOpcodes.Identify, identify, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Sends a <c>HEARTBEAT</c> (opcode 1) frame containing the latest sequence number.
    /// </summary>
    /// <param name="socket">The open <see cref="ClientWebSocket"/>.</param>
    /// <param name="cancellationToken">Session cancellation token.</param>
    /// <returns>A <see cref="Task"/> representing the send operation.</returns>
    private Task SendHeartbeatAsync(ClientWebSocket socket, CancellationToken cancellationToken)
    {
        long? seq;
        lock (this._lock)
        {
            seq = this._lastSequence;
        }

        _ = Interlocked.Increment(ref this._heartbeatCount);
        return this.SendEnvelopeAsync(socket, DiscordGatewayOpcodes.Heartbeat, seq, cancellationToken);
    }

    /// <summary>
    /// Serializes and sends a Gateway JSON envelope with thread-safe socket locking.
    /// </summary>
    /// <param name="socket">The open <see cref="ClientWebSocket"/>.</param>
    /// <param name="opcode">The Gateway opcode.</param>
    /// <param name="data">The optional data payload.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous send.</returns>
    private async Task SendEnvelopeAsync(
        ClientWebSocket socket,
        DiscordGatewayOpcodes opcode,
        object? data,
        CancellationToken cancellationToken)
    {
        string json = JsonSerializer.Serialize(new Dictionary<string, object?>
        {
            ["op"] = (int)opcode,
            ["d"] = data
        }, _envelopeSerializerOptions);

        byte[] utf8Bytes = Encoding.UTF8.GetBytes(json);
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
    /// Updates sequence/session state and dispatches a typed <see cref="DiscordGatewayDispatchEvent"/>.
    /// </summary>
    /// <param name="payload">The received Gateway dispatch envelope.</param>
    /// <param name="cancellationToken">Session cancellation token.</param>
    /// <returns>A <see cref="ValueTask"/> representing event dispatch completion.</returns>
    private async ValueTask HandleDispatchAsync(DiscordGatewayPayload payload, CancellationToken cancellationToken)
    {
        if (payload.Sequence.HasValue)
        {
            lock (this._lock)
            {
                this._lastSequence = payload.Sequence.Value;
            }
        }

        object? parsed = DiscordGatewayEventParser.ParseDispatch(payload.EventName, payload.Data);
        if (string.Equals(payload.EventName, "READY", StringComparison.Ordinal) && parsed is DiscordReadyEvent ready)
        {
            lock (this._lock)
            {
                this._sessionId = ready.SessionId;
                this._resumeGatewayUrl = ready.ResumeGatewayUrl;
            }
        }

        DiscordGatewayDispatchEvent dispatchEvent = new()
        {
            EventName = payload.EventName,
            Sequence = payload.Sequence,
            ShardId = this.ShardId,
            RawData = payload.Data?.Clone(),
            ParsedEvent = parsed
        };

        this.DispatchReceived?.Invoke(this, dispatchEvent);
        if (this._onDispatch is not null)
        {
            await this._onDispatch(dispatchEvent, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Clears stored resume state so the next connection performs a fresh <c>IDENTIFY</c>.
    /// </summary>
    private void ClearSessionState()
    {
        lock (this._lock)
        {
            this._sessionId = null;
            this._lastSequence = null;
            this._resumeGatewayUrl = null;
        }
    }

    /// <summary>
    /// Maps a Gateway WebSocket close code to a reconnect, clear-session, or fatal outcome.
    /// </summary>
    /// <param name="closeCode">The WebSocket close code, if received.</param>
    /// <param name="closeDescription">The close reason description.</param>
    /// <param name="zombieDetected">Whether the connection was closed locally due to a missed <c>HEARTBEAT_ACK</c>.</param>
    /// <returns>The evaluated <see cref="SessionOutcome"/>.</returns>
    private static SessionOutcome EvaluateCloseOutcome(int? closeCode, string? closeDescription, bool zombieDetected)
    {
        if (zombieDetected)
        {
            return new SessionOutcome(IsFatal: false, ClearSession: false, FatalError: null);
        }

        if (closeCode is (int)DiscordGatewayCloseCodes.AuthenticationFailed
            or (int)DiscordGatewayCloseCodes.InvalidShard
            or (int)DiscordGatewayCloseCodes.ShardingRequired
            or (int)DiscordGatewayCloseCodes.InvalidApiVersion
            or (int)DiscordGatewayCloseCodes.InvalidIntents
            or (int)DiscordGatewayCloseCodes.DisallowedIntents)
        {
            DiscordGatewayException fatal = new(
                closeCode,
                $"Gateway closed with non-resumable code {closeCode}: {closeDescription ?? "No description."}");
            return new SessionOutcome(IsFatal: true, ClearSession: true, FatalError: fatal);
        }

        bool clearSession = closeCode is (int)DiscordGatewayCloseCodes.InvalidSeq
            or (int)DiscordGatewayCloseCodes.SessionTimedOut;

        return new SessionOutcome(IsFatal: false, ClearSession: clearSession, FatalError: null);
    }

    /// <summary>
    /// Attempts to send a WebSocket close handshake frame without throwing on already-faulted sockets.
    /// </summary>
    /// <param name="socket">The socket to close.</param>
    /// <param name="status">The close status.</param>
    /// <param name="description">The close reason text.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A <see cref="Task"/> representing the close attempt.</returns>
    private static async Task TryCloseGracefullyAsync(
        ClientWebSocket socket,
        WebSocketCloseStatus status,
        string description,
        CancellationToken cancellationToken)
    {
        try
        {
            if (socket.State is WebSocketState.Open or WebSocketState.CloseReceived)
            {
                await socket.CloseAsync(status, description, cancellationToken).ConfigureAwait(false);
            }
        }
        catch (WebSocketException)
        {
            socket.Abort();
        }
        catch (OperationCanceledException)
        {
            socket.Abort();
        }
    }

    /// <summary>
    /// Ensures the Gateway WebSocket URI includes <c>v=10</c> and <c>encoding=json</c> query parameters.
    /// </summary>
    /// <param name="baseGatewayUri">The base <c>ws://</c> or <c>wss://</c> URI.</param>
    /// <returns>The normalized Gateway <see cref="Uri"/>.</returns>
    private static Uri EnsureGatewayQueryParameters(Uri baseGatewayUri)
    {
        if (!string.IsNullOrEmpty(baseGatewayUri.Query))
        {
            return baseGatewayUri;
        }

        NameValueCollection query = new()
        {
            { "v", DiscordApiConstants.GatewayVersion.ToString(CultureInfo.InvariantCulture) },
            { "encoding", "json" }
        };

        return Util.BuildUri(baseGatewayUri, query);
    }

    /// <summary>
    /// Cached serializer options preserving explicit <see langword="null"/> <c>d</c> values for <c>HEARTBEAT</c> frames.
    /// </summary>
    private static readonly JsonSerializerOptions _envelopeSerializerOptions = new(DiscordApiConstants.SerializerOptions)
    {
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.Never
    };

    #endregion Private Methods

    #region Private Structs

    /// <summary>
    /// Summarizes how a terminated Gateway session should proceed.
    /// </summary>
    /// <param name="IsFatal">Whether the session encountered a non-resumable error and must stop.</param>
    /// <param name="ClearSession">Whether stored resume state must be discarded before reconnecting.</param>
    /// <param name="FatalError">The associated fatal exception when <paramref name="IsFatal"/> is <see langword="true"/>.</param>
    private readonly record struct SessionOutcome(bool IsFatal, bool ClearSession, DiscordGatewayException? FatalError);

    #endregion Private Structs
}
