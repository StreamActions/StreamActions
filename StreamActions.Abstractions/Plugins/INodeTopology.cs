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

namespace StreamActions.Abstractions.Plugins;

/// <summary>
/// Describes the cluster topology and shard assignment of the current StreamActions host node.
/// </summary>
public interface INodeTopology
{
    /// <summary>
    /// Gets the unique identifier of this host node instance.
    /// </summary>
    string InstanceId { get; }

    /// <summary>
    /// Gets the operational role of this node.
    /// </summary>
    NodeMode Mode { get; }

    /// <summary>
    /// Gets the zero-based shard index assigned to this node.
    /// </summary>
    int ShardId { get; }

    /// <summary>
    /// Gets the total number of shards configured across the cluster.
    /// </summary>
    int TotalShards { get; }

    /// <summary>
    /// Gets a value indicating whether this node runs platform source connections (for example, Twitch EventSub and IRC).
    /// </summary>
    bool RunsPlatformSources => this.Mode is NodeMode.AllInOne or NodeMode.Source;

    /// <summary>
    /// Gets a value indicating whether this node runs processing sinks (command execution, loyalty, moderation, and triggers).
    /// </summary>
    bool RunsProcessingSinks => this.Mode is NodeMode.AllInOne or NodeMode.Sink;

    /// <summary>
    /// Gets a value indicating whether this node serves the Blazor web frontend and HTTP/SignalR endpoints.
    /// </summary>
    bool RunsWebFrontend => this.Mode is NodeMode.AllInOne or NodeMode.Web;

    /// <summary>
    /// Gets a value indicating whether this node hosts the dedicated cluster SignalR backplane hub.
    /// </summary>
    bool HostsClusterHub => this.Mode == NodeMode.Hub;
}

