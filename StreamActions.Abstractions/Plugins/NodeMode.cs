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
/// Defines the operational role of a StreamActions node in a deployment.
/// </summary>
public enum NodeMode
{
    /// <summary>
    /// Single-node mode running all services in one process.
    /// </summary>
    AllInOne = 0,

    /// <summary>
    /// Source node owning platform connections and dispatching events.
    /// </summary>
    Source = 1,

    /// <summary>
    /// Sink node handling web UI or auxiliary workloads connected to a source node.
    /// </summary>
    Sink = 2,

    /// <summary>
    /// Edge node serving the load-balanced Blazor/HTTP web frontend and public APIs/SignalR hubs.
    /// </summary>
    Web = 3,

    /// <summary>
    /// Dedicated cluster SignalR backplane hub node routing events between source, sink, and web nodes.
    /// </summary>
    Hub = 4,
}

