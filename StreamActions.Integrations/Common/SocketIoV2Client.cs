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

using System.Collections.Specialized;
using System.Net.WebSockets;
using System.Text.Json;

namespace StreamActions.Integrations.Common;

/// <summary>
/// Defines the Socket.IO v2 packet type prefixes carried inside Engine.IO v3 <see cref="EngineIoPacketType.Message"/> (<c>4</c>) frames.
/// </summary>
public enum SocketIoPacketType
{
    /// <summary>
    /// Namespace connect packet (<c>40</c>).
    /// </summary>
    Connect = 0,

    /// <summary>
    /// Namespace disconnect packet (<c>41</c>).
    /// </summary>
    Disconnect = 1,

    /// <summary>
    /// Event packet (<c>42["event", payload]</c>).
    /// </summary>
    Event = 2,

    /// <summary>
    /// Acknowledgment packet (<c>43</c>).
    /// </summary>
    Ack = 3,

    /// <summary>
    /// Protocol or namespace error packet (<c>44</c>).
    /// </summary>
    Error = 4
}

/// <summary>
/// Represents a parsed Socket.IO v2 message carried inside an Engine.IO v3 message packet.
/// </summary>
public sealed record SocketIoPacket
{
    /// <summary>
    /// Gets the Socket.IO v2 packet type.
    /// </summary>
    public SocketIoPacketType Type { get; init; }

    /// <summary>
    /// Gets the optional Socket.IO namespace path (for example, <c>"/chat"</c>).
    /// </summary>
    public string? Namespace { get; init; }

    /// <summary>
    /// Gets the event name when <see cref="Type"/> is <see cref="SocketIoPacketType.Event"/>.
    /// </summary>
    public string? EventName { get; init; }

    /// <summary>
    /// Gets the cloned JSON payload element for an event when a second array argument is present.
    /// </summary>
    public JsonElement? Payload { get; init; }

    /// <summary>
    /// Gets the raw trailing text payload for non-event packets such as <see cref="SocketIoPacketType.Error"/>.
    /// </summary>
    public string? RawPayload { get; init; }
}

/// <summary>
/// Provides event data for Socket.IO v2 namespace connect and disconnect notifications.
/// </summary>
/// <param name="socketNamespace">The optional Socket.IO namespace path.</param>
public sealed class SocketIoNamespaceEventArgs(string? socketNamespace) : EventArgs
{
    /// <summary>
    /// Gets the optional Socket.IO namespace path.
    /// </summary>
    public string? Namespace { get; } = socketNamespace;
}

/// <summary>
/// Provides event data for <see cref="SocketIoV2Client.EventReceived"/>.
/// </summary>
/// <param name="packet">The parsed Socket.IO v2 event packet.</param>
public sealed class SocketIoPacketEventArgs(SocketIoPacket packet) : EventArgs
{
    /// <summary>
    /// Gets the parsed Socket.IO v2 event packet.
    /// </summary>
    public SocketIoPacket Packet { get; } = packet;
}

/// <summary>
/// Provides event data for <see cref="SocketIoV2Client.ErrorReceived"/>.
/// </summary>
/// <param name="rawPayload">The raw trailing error payload, if present.</param>
public sealed class SocketIoErrorEventArgs(string? rawPayload) : EventArgs
{
    /// <summary>
    /// Gets the raw trailing error payload, if present.
    /// </summary>
    public string? RawPayload { get; } = rawPayload;
}

/// <summary>
/// Minimal Socket.IO v2 framing and transport client layered on top of <see cref="EngineIoV3Client"/>.
/// </summary>
public sealed class SocketIoV2Client : IAsyncDisposable
{
    /// <summary>
    /// The underlying Engine.IO v3 WebSocket transport client.
    /// </summary>
    private readonly EngineIoV3Client _engineIoClient;

    /// <summary>
    /// Stored handler delegate for <see cref="EngineIoV3Client.MessageReceived"/> to enable symmetric unsubscription.
    /// </summary>
    private readonly EventHandler<EngineIoMessageEventArgs> _messageHandler;

    /// <summary>
    /// Stored handler delegate for <see cref="EngineIoV3Client.Closed"/> to enable symmetric unsubscription.
    /// </summary>
    private readonly EventHandler<EngineIoClosedEventArgs> _closedHandler;

    /// <summary>
    /// Tracks whether this client has been disposed (<c>1</c> when disposed).
    /// </summary>
    private int _disposed;

    /// <summary>
    /// Initializes a new instance of the <see cref="SocketIoV2Client"/> class.
    /// </summary>
    /// <param name="timeProvider">Optional clock used for Engine.IO heartbeat scheduling.</param>
    /// <param name="webSocketFactory">Optional factory creating <see cref="ClientWebSocket"/> instances for testing.</param>
    /// <param name="maxMessageBytes">Maximum allowed inbound message size in bytes. Defaults to <see cref="EngineIoV3Client.DefaultMaxMessageBytes"/>.</param>
    /// <param name="receiveBufferBytes">Chunk size rented from pooled memory per receive iteration.</param>
    public SocketIoV2Client(
        TimeProvider? timeProvider = null,
        Func<ClientWebSocket>? webSocketFactory = null,
        int maxMessageBytes = EngineIoV3Client.DefaultMaxMessageBytes,
        int receiveBufferBytes = EngineIoV3Client.DefaultReceiveBufferBytes)
    {
        this._engineIoClient = new(timeProvider, webSocketFactory, maxMessageBytes, receiveBufferBytes);
        this._messageHandler = this.OnEngineIoMessageReceived;
        this._closedHandler = this.OnEngineIoClosed;
        this._engineIoClient.MessageReceived += this._messageHandler;
        this._engineIoClient.Closed += this._closedHandler;
    }

    /// <summary>
    /// Raised when a Socket.IO v2 connect (<c>40</c>) packet is received.
    /// </summary>
    public event EventHandler<SocketIoNamespaceEventArgs>? Connected;

    /// <summary>
    /// Raised when a Socket.IO v2 disconnect (<c>41</c>) packet is received.
    /// </summary>
    public event EventHandler<SocketIoNamespaceEventArgs>? Disconnected;

    /// <summary>
    /// Raised when a Socket.IO v2 event (<c>42["event", payload]</c>) packet is received.
    /// </summary>
    public event EventHandler<SocketIoPacketEventArgs>? EventReceived;

    /// <summary>
    /// Raised when a Socket.IO v2 error (<c>44</c>) packet is received.
    /// </summary>
    public event EventHandler<SocketIoErrorEventArgs>? ErrorReceived;

    /// <summary>
    /// Raised when the underlying Engine.IO v3 WebSocket closes.
    /// </summary>
    public event EventHandler<EngineIoClosedEventArgs>? Closed;

    /// <summary>
    /// Gets the server-assigned Engine.IO session identifier.
    /// </summary>
    public string? SessionId => this._engineIoClient.SessionId;

    /// <summary>
    /// Gets a value indicating whether the underlying WebSocket connection is open.
    /// </summary>
    public bool IsConnected => this._engineIoClient.IsConnected;

    /// <summary>
    /// Gets the negotiated heartbeat ping interval.
    /// </summary>
    public TimeSpan PingInterval => this._engineIoClient.PingInterval;

    /// <summary>
    /// Gets the negotiated heartbeat pong timeout.
    /// </summary>
    public TimeSpan PingTimeout => this._engineIoClient.PingTimeout;

    /// <summary>
    /// Gets the number of Engine.IO ping packets transmitted by the underlying client.
    /// </summary>
    public int SentPingCount => this._engineIoClient.SentPingCount;

    /// <summary>
    /// Gets the number of Engine.IO pong packets received by the underlying client.
    /// </summary>
    public int ReceivedPongCount => this._engineIoClient.ReceivedPongCount;

    /// <summary>
    /// Formats a Socket.IO v2 connect message payload (excluding the outer Engine.IO <c>4</c> prefix).
    /// </summary>
    /// <param name="socketNamespace">Optional namespace starting with <c>'/'</c>.</param>
    /// <returns>The Socket.IO v2 connect payload string.</returns>
    public static string FormatConnectMessage(string? socketNamespace = null) =>
        string.IsNullOrWhiteSpace(socketNamespace) ? "0" : $"0{socketNamespace},";

    /// <summary>
    /// Formats a Socket.IO v2 disconnect message payload (excluding the outer Engine.IO <c>4</c> prefix).
    /// </summary>
    /// <param name="socketNamespace">Optional namespace starting with <c>'/'</c>.</param>
    /// <returns>The Socket.IO v2 disconnect payload string.</returns>
    public static string FormatDisconnectMessage(string? socketNamespace = null) =>
        string.IsNullOrWhiteSpace(socketNamespace) ? "1" : $"1{socketNamespace},";

    /// <summary>
    /// Formats a Socket.IO v2 event message payload (excluding the outer Engine.IO <c>4</c> prefix).
    /// </summary>
    /// <param name="eventName">The event name.</param>
    /// <param name="payload">Optional JSON-serializable event payload.</param>
    /// <param name="socketNamespace">Optional namespace starting with <c>'/'</c>.</param>
    /// <returns>The Socket.IO v2 event message string, for example <c>2["event",{"a":1}]</c>.</returns>
    /// <exception cref="ArgumentException">Thrown when <paramref name="eventName"/> is null, empty, or whitespace.</exception>
    public static string FormatEventMessage(string eventName, object? payload = null, string? socketNamespace = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(eventName);

        object?[] envelope = payload is null ? [eventName] : [eventName, payload];
        string json = JsonSerializer.Serialize(envelope);
        return string.IsNullOrWhiteSpace(socketNamespace) ? $"2{json}" : $"2{socketNamespace},{json}";
    }

    /// <summary>
    /// Formats a complete Engine.IO v3 + Socket.IO v2 event frame starting with <c>"42"</c>.
    /// </summary>
    /// <param name="eventName">The event name.</param>
    /// <param name="payload">Optional JSON-serializable event payload.</param>
    /// <param name="socketNamespace">Optional namespace starting with <c>'/'</c>.</param>
    /// <returns>The complete WebSocket text frame.</returns>
    public static string FormatEventFrame(string eventName, object? payload = null, string? socketNamespace = null) =>
        EngineIoV3Client.FormatPacket(EngineIoPacketType.Message, FormatEventMessage(eventName, payload, socketNamespace));

    /// <summary>
    /// Attempts to parse a Socket.IO v2 payload extracted from an Engine.IO v3 message packet.
    /// </summary>
    /// <param name="engineIoMessagePayload">The payload following the Engine.IO <c>'4'</c> prefix.</param>
    /// <param name="packet">When this method returns <see langword="true"/>, contains the parsed Socket.IO packet.</param>
    /// <returns><see langword="true"/> when parsing succeeded; otherwise <see langword="false"/>.</returns>
    public static bool TryParseMessage(string? engineIoMessagePayload, out SocketIoPacket? packet)
    {
        packet = null;
        if (string.IsNullOrEmpty(engineIoMessagePayload))
        {
            return false;
        }

        SocketIoPacketType type;
        switch (engineIoMessagePayload[0])
        {
            case '0':
                type = SocketIoPacketType.Connect;
                break;
            case '1':
                type = SocketIoPacketType.Disconnect;
                break;
            case '2':
                type = SocketIoPacketType.Event;
                break;
            case '3':
                type = SocketIoPacketType.Ack;
                break;
            case '4':
                type = SocketIoPacketType.Error;
                break;
            default:
                return false;
        }

        ReadOnlySpan<char> remainder = engineIoMessagePayload.AsSpan(1);
        string? socketNamespace = null;

        if (!remainder.IsEmpty && remainder[0] == '/')
        {
            int commaIndex = remainder.IndexOf(',');
            if (commaIndex >= 0)
            {
                socketNamespace = remainder[..commaIndex].ToString();
                remainder = remainder[(commaIndex + 1)..];
            }
            else
            {
                socketNamespace = remainder.ToString();
                remainder = [];
            }
        }

        if (type != SocketIoPacketType.Event)
        {
            packet = new()
            {
                Type = type,
                Namespace = socketNamespace,
                RawPayload = remainder.IsEmpty ? null : remainder.ToString()
            };

            return true;
        }

        return TryParseEventPacket(socketNamespace, remainder, out packet);
    }

    /// <summary>
    /// Connects the underlying Engine.IO v3 client to the specified WebSocket endpoint.
    /// </summary>
    /// <param name="endpointUri">The base WebSocket endpoint URI.</param>
    /// <param name="extraQueryParameters">Optional additional query parameters.</param>
    /// <param name="cancellationToken">A token to cancel connection setup.</param>
    /// <returns>A task representing connection completion.</returns>
    public Task ConnectAsync(
        Uri endpointUri,
        NameValueCollection? extraQueryParameters = null,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref this._disposed) == 1, this);
        return this._engineIoClient.ConnectAsync(endpointUri, extraQueryParameters, cancellationToken);
    }

    /// <summary>
    /// Emits a Socket.IO v2 event frame (<c>42["event", payload]</c>) over the active connection.
    /// </summary>
    /// <param name="eventName">The event name.</param>
    /// <param name="payload">Optional JSON-serializable payload.</param>
    /// <param name="socketNamespace">Optional namespace starting with <c>'/'</c>.</param>
    /// <param name="cancellationToken">A token to cancel the send.</param>
    /// <returns>A task representing send completion.</returns>
    public Task EmitAsync(
        string eventName,
        object? payload = null,
        string? socketNamespace = null,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref this._disposed) == 1, this);
        return this._engineIoClient.SendMessageAsync(FormatEventMessage(eventName, payload, socketNamespace), cancellationToken);
    }

    /// <summary>
    /// Sends a Socket.IO v2 connect packet (<c>40</c>) for the root or specified namespace.
    /// </summary>
    /// <param name="socketNamespace">Optional namespace starting with <c>'/'</c>.</param>
    /// <param name="cancellationToken">A token to cancel the send.</param>
    /// <returns>A task representing send completion.</returns>
    public Task SendNamespaceConnectAsync(string? socketNamespace = null, CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref this._disposed) == 1, this);
        return this._engineIoClient.SendMessageAsync(FormatConnectMessage(socketNamespace), cancellationToken);
    }

    /// <summary>
    /// Sends a Socket.IO v2 disconnect packet (<c>41</c>) if connected and closes the Engine.IO v3 transport.
    /// </summary>
    /// <param name="cancellationToken">A token to cancel graceful disconnect.</param>
    /// <returns>A task representing disconnect completion.</returns>
    public async Task DisconnectAsync(CancellationToken cancellationToken = default)
    {
        if (this._engineIoClient.IsConnected)
        {
            try
            {
                await this._engineIoClient.SendMessageAsync(FormatDisconnectMessage(), cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
            }
            catch (WebSocketException)
            {
            }
            catch (InvalidOperationException)
            {
            }
        }

        await this._engineIoClient.DisconnectAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Unsubscribes internal handlers and disposes the underlying Engine.IO v3 transport client.
    /// </summary>
    /// <returns>A <see cref="ValueTask"/> representing asynchronous disposal.</returns>
    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref this._disposed, 1) == 1)
        {
            return;
        }

        this._engineIoClient.MessageReceived -= this._messageHandler;
        this._engineIoClient.Closed -= this._closedHandler;
        await this._engineIoClient.DisposeAsync().ConfigureAwait(false);
    }

    /// <summary>
    /// Parses the JSON array portion of a Socket.IO v2 event message.
    /// </summary>
    /// <param name="socketNamespace">The optional namespace prefix extracted earlier.</param>
    /// <param name="jsonSpan">The trailing JSON array span.</param>
    /// <param name="packet">When this method returns <see langword="true"/>, contains the parsed event packet.</param>
    /// <returns><see langword="true"/> when the JSON represents a valid <c>[eventName, payload?]</c> array; otherwise <see langword="false"/>.</returns>
    private static bool TryParseEventPacket(string? socketNamespace, ReadOnlySpan<char> jsonSpan, out SocketIoPacket? packet)
    {
        packet = null;
        if (jsonSpan.IsEmpty)
        {
            return false;
        }

        try
        {
            using JsonDocument document = JsonDocument.Parse(jsonSpan.ToString());
            JsonElement root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Array || root.GetArrayLength() == 0)
            {
                return false;
            }

            JsonElement eventNameElement = root[0];
            if (eventNameElement.ValueKind != JsonValueKind.String)
            {
                return false;
            }

            string? eventName = eventNameElement.GetString();
            if (string.IsNullOrWhiteSpace(eventName))
            {
                return false;
            }

            JsonElement? payload = root.GetArrayLength() > 1 ? root[1].Clone() : null;
            packet = new()
            {
                Type = SocketIoPacketType.Event,
                Namespace = socketNamespace,
                EventName = eventName,
                Payload = payload
            };

            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    /// <summary>
    /// Handles inbound Engine.IO v3 message payloads and dispatches matching Socket.IO v2 events.
    /// </summary>
    /// <param name="sender">The source <see cref="EngineIoV3Client"/> instance.</param>
    /// <param name="eventArgs">The received message event data.</param>
    private void OnEngineIoMessageReceived(object? sender, EngineIoMessageEventArgs eventArgs)
    {
        if (!TryParseMessage(eventArgs.Payload, out SocketIoPacket? packet) || packet is null)
        {
            return;
        }

        switch (packet.Type)
        {
            case SocketIoPacketType.Connect:
                this.Connected?.Invoke(this, new(packet.Namespace));
                break;

            case SocketIoPacketType.Disconnect:
                this.Disconnected?.Invoke(this, new(packet.Namespace));
                break;

            case SocketIoPacketType.Event:
                this.EventReceived?.Invoke(this, new(packet));
                break;

            case SocketIoPacketType.Error:
                this.ErrorReceived?.Invoke(this, new(packet.RawPayload));
                break;

            case SocketIoPacketType.Ack:
            default:
                break;
        }
    }

    /// <summary>
    /// Forwards underlying Engine.IO close notifications to <see cref="Closed"/> subscribers.
    /// </summary>
    /// <param name="sender">The source <see cref="EngineIoV3Client"/> instance.</param>
    /// <param name="eventArgs">The close notification event data.</param>
    private void OnEngineIoClosed(object? sender, EngineIoClosedEventArgs eventArgs) =>
        this.Closed?.Invoke(this, eventArgs);
}
