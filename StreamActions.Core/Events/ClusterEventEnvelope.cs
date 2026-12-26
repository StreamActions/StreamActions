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

namespace StreamActions.Core.Events;

/// <summary>
/// Wire envelope transporting a serialized cluster-routable event across the cluster SignalR backplane.
/// </summary>
/// <param name="EventType">The allowlisted short event type name.</param>
/// <param name="PayloadJson">The JSON-serialized event payload.</param>
/// <param name="OriginInstanceId">The unique instance identifier of the node that published the event.</param>
/// <param name="Target">The cluster routing strategy for this event.</param>
/// <param name="WorkspaceId">Optional target workspace identifier used for shard-targeted routing.</param>
/// <param name="PublishedAtUtc">The UTC timestamp when the envelope was created.</param>
/// <param name="HopCount">The Hub-to-Hub relay hop count (<c>0</c> for originating envelopes; incremented on peer Hub relay to prevent loops).</param>
public sealed record ClusterEventEnvelope(
    string EventType,
    string PayloadJson,
    string OriginInstanceId,
    ClusterRoutingTarget Target,
    Guid? WorkspaceId,
    DateTimeOffset PublishedAtUtc,
    int HopCount = 0);

