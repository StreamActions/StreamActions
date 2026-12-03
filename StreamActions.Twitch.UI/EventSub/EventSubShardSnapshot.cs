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
/// Point-in-time diagnostic snapshot of an active EventSub WebSocket shard inside <see cref="EventSubConnectionPool"/>.
/// </summary>
/// <param name="SessionId">The active Twitch EventSub WebSocket session identifier.</param>
/// <param name="SubscriptionCount">The number of active subscriptions bound to this shard.</param>
/// <param name="TotalCost">The cumulative Twitch subscription cost currently assigned to this shard.</param>
/// <param name="KeepaliveTimeoutSeconds">The negotiated keepalive timeout in seconds.</param>
/// <param name="IsConnected">Whether the shard connection is currently active.</param>
/// <param name="ReconnectCount">The number of seamless <c>session_reconnect</c> handoffs completed by this shard.</param>
public sealed record EventSubShardSnapshot(
    string SessionId,
    int SubscriptionCount,
    int TotalCost,
    int KeepaliveTimeoutSeconds,
    bool IsConnected,
    int ReconnectCount);
