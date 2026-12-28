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

namespace StreamActions.Integrations.Tips.Streamlabs;

/// <summary>
/// Realtime Streamlabs Socket.IO v2 (Engine.IO v3) client that strictly discriminates standard donations,
/// Streamlabs Charity donations, and relayed third-party platform events.
/// </summary>
[DocParser("Streamlabs Socket API", 286, "https://dev.streamlabs.com/docs/socket-api.md", "streamlabs/StreamlabsParser")]
public sealed class StreamlabsSocketClient : IAsyncDisposable
{
    /// <summary>
    /// Gets the default Streamlabs Socket.IO WebSocket endpoint URI.
    /// </summary>
    public static Uri DefaultSocketUri { get; } = new("wss://sockets.streamlabs.com/");

    /// <summary>
    /// The underlying Socket.IO v2 framing client pinned to Engine.IO v3.
    /// </summary>
    private readonly SocketIoV2Client _socketClient;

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
    /// Tracks whether this client has been disposed (<c>1</c> when disposed).
    /// </summary>
    private int _disposed;

    /// <summary>
    /// Initializes a new instance of the <see cref="StreamlabsSocketClient"/> class.
    /// </summary>
    /// <param name="socketUri">Optional Socket.IO endpoint URI. Defaults to <see cref="DefaultSocketUri"/>.</param>
    /// <param name="timeProvider">Optional clock used for Engine.IO heartbeat scheduling.</param>
    /// <param name="webSocketFactory">Optional factory creating <see cref="ClientWebSocket"/> instances for offline testing.</param>
    /// <param name="maxMessageBytes">Maximum allowed inbound message size in bytes.</param>
    /// <param name="receiveBufferBytes">Chunk size rented from pooled memory per receive iteration.</param>
    public StreamlabsSocketClient(
        Uri? socketUri = null,
        TimeProvider? timeProvider = null,
        Func<ClientWebSocket>? webSocketFactory = null,
        int maxMessageBytes = EngineIoV3Client.DefaultMaxMessageBytes,
        int receiveBufferBytes = EngineIoV3Client.DefaultReceiveBufferBytes)
    {
        this.SocketUri = socketUri ?? DefaultSocketUri;
        this._socketClient = new(timeProvider, webSocketFactory, maxMessageBytes, receiveBufferBytes);
        this._eventHandler = this.OnSocketEventReceived;
        this._errorHandler = this.OnSocketErrorReceived;
        this._closedHandler = this.OnSocketClosed;
        this._socketClient.EventReceived += this._eventHandler;
        this._socketClient.ErrorReceived += this._errorHandler;
        this._socketClient.Closed += this._closedHandler;
    }

    /// <summary>
    /// Raised when a Streamlabs tip/donation event (<c>for</c> null or <c>"streamlabs"</c>, <c>type == "donation"</c>) is received.
    /// </summary>
    public event EventHandler<StreamlabsDonationEventArgs>? DonationReceived;

    /// <summary>
    /// Raised when a Streamlabs Charity donation event (<c>for == "streamlabscharity"</c>, <c>type == "streamlabscharitydonation"</c>) is received.
    /// </summary>
    public event EventHandler<StreamlabsCharityDonationEventArgs>? CharityDonationReceived;

    /// <summary>
    /// Raised for any other <c>(for, type)</c> event relayed over the Streamlabs socket.
    /// </summary>
    public event EventHandler<StreamlabsRelayedEventArgs>? RelayedEventReceived;

    /// <summary>
    /// Raised when the underlying Socket.IO client emits a protocol error packet.
    /// </summary>
    public event EventHandler<SocketIoErrorEventArgs>? ErrorReceived;

    /// <summary>
    /// Raised when the underlying WebSocket transport closes.
    /// </summary>
    public event EventHandler<EngineIoClosedEventArgs>? Closed;

    /// <summary>
    /// Gets the configured base Socket.IO endpoint URI.
    /// </summary>
    public Uri SocketUri { get; }

    /// <summary>
    /// Gets a value indicating whether the underlying WebSocket is currently open.
    /// </summary>
    public bool IsConnected => this._socketClient.IsConnected;

    /// <summary>
    /// Gets the server-assigned Engine.IO v3 session identifier.
    /// </summary>
    public string? SessionId => this._socketClient.SessionId;

    /// <summary>
    /// Connects to the Streamlabs Socket.IO v2 endpoint using Engine.IO v3 and the supplied socket token.
    /// </summary>
    /// <param name="socketToken">The Streamlabs socket authentication token.</param>
    /// <param name="cancellationToken">A token to cancel connection setup.</param>
    /// <returns>A task representing connection completion.</returns>
    /// <exception cref="ObjectDisposedException">Thrown when this client has already been disposed.</exception>
    /// <exception cref="ArgumentException">Thrown when <paramref name="socketToken"/> is null, empty, or whitespace.</exception>
    public Task ConnectAsync(string socketToken, CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref this._disposed) == 1, this);
        ArgumentException.ThrowIfNullOrWhiteSpace(socketToken);

        NameValueCollection queryParameters = new()
        {
            ["token"] = socketToken.Trim()
        };

        return this._socketClient.ConnectAsync(this.SocketUri, queryParameters, cancellationToken);
    }

    /// <summary>
    /// Gracefully disconnects the underlying Socket.IO v2 transport.
    /// </summary>
    /// <param name="cancellationToken">A token to cancel graceful disconnection.</param>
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
    /// Handles parsed Socket.IO v2 event frames and dispatches Streamlabs <c>"event"</c> envelopes strictly on <c>(for, type)</c>.
    /// </summary>
    /// <param name="sender">The source <see cref="SocketIoV2Client"/>.</param>
    /// <param name="eventArgs">The received event packet data.</param>
    private void OnSocketEventReceived(object? sender, SocketIoPacketEventArgs eventArgs)
    {
        SocketIoPacket packet = eventArgs.Packet;
        if (!string.Equals(packet.EventName, "event", StringComparison.OrdinalIgnoreCase)
            || packet.Payload is not JsonElement payload
            || payload.ValueKind != JsonValueKind.Object)
        {
            return;
        }

        string? forValue = StreamlabsJsonParser.ReadString(payload, "for")?.Trim();
        string? typeValue = StreamlabsJsonParser.ReadString(payload, "type")?.Trim();
        bool hasMessage = StreamlabsJsonParser.TryGetProperty(payload, ["message"], out JsonElement messageElement);

        if (string.Equals(forValue, "streamlabscharity", StringComparison.OrdinalIgnoreCase)
            && string.Equals(typeValue, "streamlabscharitydonation", StringComparison.OrdinalIgnoreCase))
        {
            if (hasMessage)
            {
                this.DispatchCharityDonations(messageElement);
            }

            return;
        }

        if ((string.IsNullOrWhiteSpace(forValue) || string.Equals(forValue, "streamlabs", StringComparison.OrdinalIgnoreCase))
            && string.Equals(typeValue, "donation", StringComparison.OrdinalIgnoreCase))
        {
            if (hasMessage)
            {
                this.DispatchDonations(messageElement);
            }

            return;
        }

        StreamlabsRelayedEvent relayedEvent = new()
        {
            For = string.IsNullOrWhiteSpace(forValue) ? null : forValue,
            Type = string.IsNullOrWhiteSpace(typeValue) ? null : typeValue,
            RawMessageJson = hasMessage ? messageElement.GetRawText() : null
        };

        this.RelayedEventReceived?.Invoke(this, new(relayedEvent));
    }

    /// <summary>
    /// Parses one or more standard Streamlabs donation objects and raises <see cref="DonationReceived"/> for each entry.
    /// </summary>
    /// <param name="messageElement">The JSON array or single-object <c>message</c> element.</param>
    private void DispatchDonations(JsonElement messageElement)
    {
        if (messageElement.ValueKind == JsonValueKind.Array)
        {
            foreach (JsonElement item in messageElement.EnumerateArray())
            {
                StreamlabsDonation? donation = StreamlabsDonation.FromJsonElement(item);
                if (donation is not null)
                {
                    this.DonationReceived?.Invoke(this, new(donation));
                }
            }
        }
        else if (messageElement.ValueKind == JsonValueKind.Object)
        {
            StreamlabsDonation? donation = StreamlabsDonation.FromJsonElement(messageElement);
            if (donation is not null)
            {
                this.DonationReceived?.Invoke(this, new(donation));
            }
        }
    }

    /// <summary>
    /// Parses one or more Streamlabs Charity donation objects (accepting either a single object or an array)
    /// and raises <see cref="CharityDonationReceived"/> without ever raising <see cref="DonationReceived"/>.
    /// </summary>
    /// <param name="messageElement">The JSON object or array <c>message</c> element.</param>
    private void DispatchCharityDonations(JsonElement messageElement)
    {
        if (messageElement.ValueKind == JsonValueKind.Object)
        {
            StreamlabsCharityDonation? donation = StreamlabsCharityDonation.FromJsonElement(messageElement);
            if (donation is not null)
            {
                this.CharityDonationReceived?.Invoke(this, new(donation));
            }
        }
        else if (messageElement.ValueKind == JsonValueKind.Array)
        {
            foreach (JsonElement item in messageElement.EnumerateArray())
            {
                StreamlabsCharityDonation? donation = StreamlabsCharityDonation.FromJsonElement(item);
                if (donation is not null)
                {
                    this.CharityDonationReceived?.Invoke(this, new(donation));
                }
            }
        }
    }

    /// <summary>
    /// Forwards Socket.IO error notifications to <see cref="ErrorReceived"/> subscribers.
    /// </summary>
    /// <param name="sender">The source <see cref="SocketIoV2Client"/>.</param>
    /// <param name="eventArgs">The error event arguments.</param>
    private void OnSocketErrorReceived(object? sender, SocketIoErrorEventArgs eventArgs) =>
        this.ErrorReceived?.Invoke(this, eventArgs);

    /// <summary>
    /// Forwards transport close notifications to <see cref="Closed"/> subscribers.
    /// </summary>
    /// <param name="sender">The source <see cref="SocketIoV2Client"/>.</param>
    /// <param name="eventArgs">The close event arguments.</param>
    private void OnSocketClosed(object? sender, EngineIoClosedEventArgs eventArgs) =>
        this.Closed?.Invoke(this, eventArgs);
}
