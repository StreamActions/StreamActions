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
/// Configuration options governing Twitch EventSub WebSocket sharding, limits, and timeouts in <see cref="EventSubConnectionPool"/>.
/// </summary>
public sealed class EventSubConnectionPoolOptions
{
    /// <summary>
    /// Default subscription threshold at which <see cref="EventSubConnectionPool"/> proactively opens a new WebSocket shard.
    /// </summary>
    public const int DefaultShardSplitThreshold = 90;

    /// <summary>
    /// Twitch hard maximum subscriptions permitted per EventSub WebSocket connection.
    /// </summary>
    public const int TwitchMaxSubscriptionsPerShard = 100;

    /// <summary>
    /// Twitch hard maximum EventSub WebSocket connections permitted per <c>(ClientId, UserAccessToken)</c> pair.
    /// </summary>
    public const int TwitchMaxConnectionsPerCredentialPair = 3;

    /// <summary>
    /// Gets or sets the subscription count threshold on an active shard at which a new shard is opened (default <c>90</c>).
    /// </summary>
    public int ShardSplitThreshold { get; set; } = DefaultShardSplitThreshold;

    /// <summary>
    /// Gets or sets the maximum subscriptions allowed on a single WebSocket shard (default and Twitch hard cap <c>100</c>).
    /// </summary>
    public int MaxSubscriptionsPerShard { get; set; } = TwitchMaxSubscriptionsPerShard;

    /// <summary>
    /// Gets or sets the maximum concurrent WebSocket shards per <c>(ClientId, UserAccessToken)</c> pair (default and Twitch hard cap <c>3</c>).
    /// </summary>
    public int MaxConnectionsPerCredentialPair { get; set; } = TwitchMaxConnectionsPerCredentialPair;

    /// <summary>
    /// Gets or sets an optional keepalive timeout in seconds (10 to 600) sent when opening EventSub WebSocket connections.
    /// </summary>
    public int? KeepaliveTimeoutSeconds { get; set; }

    /// <summary>
    /// Gets or sets the timeout while waiting for <c>session_welcome</c> after opening a WebSocket shard.
    /// </summary>
    public TimeSpan WelcomeTimeout { get; set; } = TimeSpan.FromSeconds(30);

    /// <summary>
    /// Gets or sets the grace buffer added to the server-reported keepalive timeout before treating a silent shard as disconnected.
    /// </summary>
    public TimeSpan KeepaliveGracePeriod { get; set; } = TimeSpan.FromSeconds(5);
}
