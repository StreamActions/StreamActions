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

using StreamActions.Core.Entities.Workspaces;

namespace StreamActions.Core.Entities.Features;

/// <summary>
/// Stores OBS Studio WebSocket v5 connection settings scoped to a <see cref="Workspace"/>.
/// </summary>
public sealed class WorkspaceObsConnection
{
    /// <summary>
    /// Gets or sets the unique OBS connection configuration identifier.
    /// </summary>
    public Guid Id { get; set; }

    /// <summary>
    /// Gets or sets the parent <see cref="Workspace"/> identifier (unique per workspace).
    /// </summary>
    public Guid WorkspaceId { get; set; }

    /// <summary>
    /// Gets or sets the OBS WebSocket hostname or IP address (max 256 characters).
    /// </summary>
    public string Host { get; set; } = "127.0.0.1";

    /// <summary>
    /// Gets or sets the OBS WebSocket TCP port number.
    /// </summary>
    public int Port { get; set; } = 4455;

    /// <summary>
    /// Gets or sets a value indicating whether TLS (<c>wss://</c>) is used for the OBS WebSocket connection.
    /// </summary>
    public bool UseTls { get; set; }

    /// <summary>
    /// Gets or sets the Data Protection encrypted OBS WebSocket password, or <see langword="null"/> when authentication is disabled.
    /// </summary>
    public string? EncryptedPassword { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether this OBS WebSocket connection is enabled for automatic connection.
    /// </summary>
    public bool IsEnabled { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether the connection manager automatically reconnects with backoff after unexpected disconnects.
    /// </summary>
    public bool AutoReconnect { get; set; } = true;

    /// <summary>
    /// Gets or sets the UTC timestamp when the configuration was created.
    /// </summary>
    public DateTimeOffset CreatedAtUtc { get; set; }

    /// <summary>
    /// Gets or sets the UTC timestamp when the configuration was last updated.
    /// </summary>
    public DateTimeOffset UpdatedAtUtc { get; set; }
}
