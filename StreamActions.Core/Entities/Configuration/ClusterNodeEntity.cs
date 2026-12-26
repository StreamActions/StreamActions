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

using System.Diagnostics.CodeAnalysis;

namespace StreamActions.Core.Entities.Configuration;

/// <summary>
/// Represents a clustered StreamActions host node registered in the shared cluster membership table.
/// </summary>
public sealed class ClusterNodeEntity
{
    /// <summary>
    /// Gets or sets the unique instance identifier of the node.
    /// </summary>
    public string InstanceId { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the operational mode of the node.
    /// </summary>
    public NodeMode Mode { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether this node serves the Blazor web frontend.
    /// </summary>
    public bool RunsWebFrontend { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether this node hosts the cluster SignalR backplane hub.
    /// </summary>
    public bool HostsClusterHub { get; set; }

    /// <summary>
    /// Gets or sets the optional internal SignalR peer hub URL advertised by this node.
    /// </summary>
    [SuppressMessage("Design", "CA1056:URI-like properties should not be strings", Justification = "Persisted as a normalized URL string for EF Core compatibility.")]
    public string? HubPeerUrl { get; set; }

    /// <summary>
    /// Gets or sets the optional running software version string of the node.
    /// </summary>
    public string? SoftwareVersion { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether this node is gracefully draining before shutdown.
    /// </summary>
    public bool IsDraining { get; set; }

    /// <summary>
    /// Gets or sets the current normalized load score reported by the node.
    /// </summary>
    public double LoadScore { get; set; }

    /// <summary>
    /// Gets or sets the UTC timestamp when the node started.
    /// </summary>
    public DateTimeOffset StartedAtUtc { get; set; }

    /// <summary>
    /// Gets or sets the UTC timestamp of the most recent heartbeat recorded by the node.
    /// </summary>
    public DateTimeOffset LastHeartbeatUtc { get; set; }
}
