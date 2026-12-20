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

namespace StreamActions.Core.Obs;

/// <summary>
/// Represents the lifecycle state of a workspace OBS WebSocket v5 connection.
/// </summary>
public enum ObsConnectionState
{
    /// <summary>
    /// No active connection and no reconnect attempt scheduled.
    /// </summary>
    Disconnected = 0,

    /// <summary>
    /// Currently establishing the WebSocket transport and obs-websocket v5 handshake.
    /// </summary>
    Connecting = 1,

    /// <summary>
    /// Identified and ready to send requests and receive events.
    /// </summary>
    Connected = 2,

    /// <summary>
    /// Waiting for reconnect backoff before re-establishing the connection.
    /// </summary>
    Reconnecting = 3,

    /// <summary>
    /// Connection failed without auto-reconnect or failed authentication.
    /// </summary>
    Failed = 4,
}

/// <summary>
/// Snapshot of the current OBS WebSocket v5 connection status for a workspace.
/// </summary>
/// <param name="WorkspaceId">The workspace identifier.</param>
/// <param name="State">The current connection state.</param>
/// <param name="Host">The configured OBS WebSocket host.</param>
/// <param name="Port">The configured OBS WebSocket port.</param>
/// <param name="UseTls">Whether <c>wss://</c> TLS transport is enabled.</param>
/// <param name="CurrentSceneName">The last observed OBS program scene name, if known.</param>
/// <param name="LastError">The most recent connection or protocol error message, if any.</param>
/// <param name="ConnectedAtUtc">The UTC timestamp when the current session was identified, if connected.</param>
/// <param name="UpdatedAtUtc">The UTC timestamp when this status snapshot was recorded.</param>
public sealed record ObsConnectionStatus(
    Guid WorkspaceId,
    ObsConnectionState State,
    string Host,
    int Port,
    bool UseTls,
    string? CurrentSceneName = null,
    string? LastError = null,
    DateTimeOffset? ConnectedAtUtc = null,
    DateTimeOffset UpdatedAtUtc = default);

/// <summary>
/// Exception thrown when OBS Studio returns a failed <c>RequestResponse</c> (<c>Op 7</c>).
/// </summary>
public sealed class ObsWebSocketRequestException : InvalidOperationException
{
    /// <summary>
    /// Initializes a new instance of the <see cref="ObsWebSocketRequestException"/> class.
    /// </summary>
    public ObsWebSocketRequestException()
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="ObsWebSocketRequestException"/> class with a message.
    /// </summary>
    /// <param name="message">The error message.</param>
    public ObsWebSocketRequestException(string message)
        : base(message)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="ObsWebSocketRequestException"/> class with a message and inner exception.
    /// </summary>
    /// <param name="message">The error message.</param>
    /// <param name="innerException">The inner exception.</param>
    public ObsWebSocketRequestException(string message, Exception innerException)
        : base(message, innerException)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="ObsWebSocketRequestException"/> class from an obs-websocket v5 status payload.
    /// </summary>
    /// <param name="requestType">The OBS request type that failed.</param>
    /// <param name="statusCode">The obs-websocket status code.</param>
    /// <param name="comment">Optional diagnostic comment from OBS.</param>
    public ObsWebSocketRequestException(string requestType, int statusCode, string? comment)
        : base(string.IsNullOrWhiteSpace(comment)
            ? $"OBS WebSocket request '{requestType}' failed with status code {statusCode}."
            : $"OBS WebSocket request '{requestType}' failed with status code {statusCode}: {comment}")
    {
        this.RequestType = requestType;
        this.StatusCode = statusCode;
        this.Comment = comment;
    }

    /// <summary>
    /// Gets the OBS request type that failed, if known.
    /// </summary>
    public string? RequestType { get; }

    /// <summary>
    /// Gets the obs-websocket v5 request status code.
    /// </summary>
    public int StatusCode { get; }

    /// <summary>
    /// Gets the optional OBS diagnostic comment.
    /// </summary>
    public string? Comment { get; }
}
