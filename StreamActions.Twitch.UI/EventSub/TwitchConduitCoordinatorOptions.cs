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

namespace StreamActions.Twitch.UI.EventSub;

/// <summary>
/// Configuration options governing Twitch EventSub Conduit scaling, timeouts, graceful drain handoff, and load weighting.
/// </summary>
public sealed class TwitchConduitCoordinatorOptions
{
    /// <summary>
    /// Gets or sets the cooldown period before shrinking a Conduit's shard count after node count drops (default 120 seconds).
    /// </summary>
    public TimeSpan ScaleDownCooldown { get; set; } = TimeSpan.FromSeconds(120);

    /// <summary>
    /// Gets or sets the timeout for assigning a freshly welcomed WebSocket session ID to a Conduit shard via Helix (Twitch requires assignment within 10 seconds).
    /// </summary>
    public TimeSpan ShardAssignTimeout { get; set; } = TimeSpan.FromSeconds(10);

    /// <summary>
    /// Gets or sets the timeout while awaiting <c>session_welcome</c> on a newly opened Conduit shard WebSocket.
    /// </summary>
    public TimeSpan WelcomeTimeout { get; set; } = TimeSpan.FromSeconds(10);

    /// <summary>
    /// Gets or sets the grace buffer added to the negotiated keepalive timeout before treating a silent Conduit shard WebSocket as dropped.
    /// </summary>
    public TimeSpan KeepaliveGracePeriod { get; set; } = TimeSpan.FromSeconds(5);

    /// <summary>
    /// Gets or sets an optional keepalive timeout in seconds (10 to 600) requested when opening Conduit shard WebSockets.
    /// </summary>
    public int? KeepaliveTimeoutSeconds { get; set; }

    /// <summary>
    /// Gets or sets the maximum time to keep active Conduit WebSockets open during graceful shutdown while waiting for a replacement node to claim the lease.
    /// </summary>
    public TimeSpan DrainTimeout { get; set; } = TimeSpan.FromSeconds(25);

    /// <summary>
    /// Gets or sets the polling interval used while waiting for replacement lease claims during graceful drain.
    /// </summary>
    public TimeSpan DrainPollInterval { get; set; } = TimeSpan.FromMilliseconds(250);

    /// <summary>
    /// Gets or sets the delay before reconnecting a dropped Conduit WebSocket shard whose lease is still owned by this node.
    /// </summary>
    public TimeSpan ReconnectBackoff { get; set; } = TimeSpan.FromSeconds(2);

    /// <summary>
    /// Gets or sets the relative load score weight assigned to each owned Conduit shard.
    /// </summary>
    public double ConduitShardLoadWeight { get; set; } = 1.0d;

    /// <summary>
    /// Gets or sets the relative load score weight assigned to each independent <see cref="EventSubConnectionPool"/> WebSocket connection.
    /// </summary>
    public double IndependentConnectionLoadWeight { get; set; } = 1.0d;
}
