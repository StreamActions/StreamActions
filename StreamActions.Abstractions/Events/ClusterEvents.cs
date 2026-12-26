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

using StreamActions.Abstractions.Messaging;

namespace StreamActions.Abstractions.Events;

/// <summary>
/// Specifies how a cluster event envelope is routed across nodes by the cluster backplane hub.
/// </summary>
public enum ClusterRoutingTarget
{
    /// <summary>
    /// Broadcasts the event to all connected nodes in the cluster.
    /// </summary>
    BroadcastAll = 0,

    /// <summary>
    /// Routes the event only to the sink shard node that owns the target workspace.
    /// </summary>
    OwningSinkShard = 1,

    /// <summary>
    /// Routes the event only to the source shard node that owns the target workspace.
    /// </summary>
    OwningSourceShard = 2,

    /// <summary>
    /// Broadcasts the event to all connected web frontend edge nodes.
    /// </summary>
    AllWebNodes = 3,
}

/// <summary>
/// Cluster event published when a <c>HybridCache</c> tag is invalidated on a node.
/// </summary>
/// <param name="Tag">The cache tag that was invalidated.</param>
/// <param name="OriginInstanceId">The unique instance identifier of the node that initiated the invalidation.</param>
/// <param name="InvalidatedAtUtc">The UTC timestamp when the invalidation occurred.</param>
public sealed record CacheTagInvalidatedEvent(
    string Tag,
    string OriginInstanceId,
    DateTimeOffset InvalidatedAtUtc);

/// <summary>
/// JSON-serializable cluster event carrying an inbound platform chat message from a source node to the owning sink shard.
/// </summary>
/// <param name="WorkspaceId">The owning workspace identifier.</param>
/// <param name="PlatformId">The originating platform identifier.</param>
/// <param name="MessageId">The platform-assigned unique message identifier.</param>
/// <param name="SenderUserId">The sender's platform user identifier.</param>
/// <param name="SenderUsername">The sender's normalized login/username.</param>
/// <param name="SenderDisplayName">The sender's display name.</param>
/// <param name="SenderRoles">The sender's platform role designations.</param>
/// <param name="ChannelId">The originating platform channel identifier.</param>
/// <param name="ChannelName">The originating platform channel name or login.</param>
/// <param name="RawText">The raw message text.</param>
/// <param name="ReceivedAtUtc">The UTC timestamp when the message was received.</param>
/// <param name="ReplyToMessageId">The optional parent message identifier when replying.</param>
/// <param name="IsAction">Whether the message was sent as an action (<c>/me</c>).</param>
/// <param name="IsFirstMessage">Whether this is the sender's first message in the channel.</param>
/// <param name="Metadata">Optional platform-specific key/value metadata.</param>
/// <param name="OriginInstanceId">The unique instance identifier of the originating source node.</param>
public sealed record ClusterInboundChatMessageEvent(
    Guid WorkspaceId,
    string PlatformId,
    string MessageId,
    string SenderUserId,
    string SenderUsername,
    string SenderDisplayName,
    IReadOnlyList<string> SenderRoles,
    string ChannelId,
    string ChannelName,
    string RawText,
    DateTimeOffset ReceivedAtUtc,
    string? ReplyToMessageId,
    bool IsAction,
    bool IsFirstMessage,
    IReadOnlyDictionary<string, string>? Metadata,
    string OriginInstanceId);

/// <summary>
/// Cluster event carrying an outbound chat message from a sink or web node to the owning source shard for platform delivery.
/// </summary>
/// <param name="Message">The outbound chat message to dispatch.</param>
/// <param name="OriginInstanceId">The unique instance identifier of the originating node.</param>
public sealed record ClusterOutboundChatDispatchEvent(
    OutboundChatMessage Message,
    string OriginInstanceId);

/// <summary>
/// Cluster event fanning out overlay alert or sound dispatches to web nodes serving browser sources.
/// </summary>
/// <param name="WorkspaceId">The target workspace identifier.</param>
/// <param name="Kind">The dispatch kind (for example, alert, alert_text, or sound).</param>
/// <param name="File">The optional media file name or URL.</param>
/// <param name="Message">The optional alert text message.</param>
/// <param name="Hook">The optional overlay hook identifier.</param>
/// <param name="DurationSeconds">The alert display duration in seconds.</param>
/// <param name="Volume">The normalized audio playback volume.</param>
/// <param name="Css">Optional inline CSS styling for the alert.</param>
/// <param name="OriginInstanceId">The unique instance identifier of the originating node.</param>
public sealed record ClusterOverlayAlertDispatchEvent(
    Guid WorkspaceId,
    string Kind,
    string? File,
    string? Message,
    string? Hook,
    double DurationSeconds,
    double Volume,
    string? Css,
    string OriginInstanceId);

/// <summary>
/// Cluster event reporting live browser-source overlay connection and visibility state from a web node.
/// </summary>
/// <param name="WorkspaceId">The workspace identifier owning the overlay.</param>
/// <param name="OverlayId">The overlay identifier.</param>
/// <param name="ConnectionKey">The overlay connection key.</param>
/// <param name="IsConnected">Whether the overlay browser source is connected.</param>
/// <param name="IsVisible">Whether the overlay is currently visible.</param>
/// <param name="IsProgramActive">Whether the overlay is active on the broadcast program scene.</param>
/// <param name="OriginInstanceId">The unique instance identifier of the reporting web node.</param>
/// <param name="ReportedAtUtc">The UTC timestamp when visibility was reported.</param>
public sealed record ClusterOverlayVisibilityReportEvent(
    Guid WorkspaceId,
    Guid OverlayId,
    string ConnectionKey,
    bool IsConnected,
    bool IsVisible,
    bool IsProgramActive,
    string OriginInstanceId,
    DateTimeOffset ReportedAtUtc);

/// <summary>
/// Cluster event notifying peer nodes that a database-backed announcement queue state or item collection changed.
/// </summary>
/// <param name="WorkspaceId">The workspace identifier.</param>
/// <param name="ChannelName">The channel or hold scope key affected by the change.</param>
/// <param name="ChangeKind">The mutation kind (for example, pause, resume, enqueue, approve, reject, skip, or clear).</param>
/// <param name="OriginInstanceId">The unique instance identifier of the mutating node.</param>
/// <param name="ChangedAtUtc">The UTC timestamp when the change occurred.</param>
public sealed record ClusterAnnouncementQueueChangedEvent(
    Guid WorkspaceId,
    string ChannelName,
    string ChangeKind,
    string OriginInstanceId,
    DateTimeOffset ChangedAtUtc);

/// <summary>
/// Cluster event notifying peer nodes that partition leases for a role were released or marked for handoff and should be rebalanced.
/// </summary>
/// <param name="Role">The cluster role whose partitions changed (for example, <c>source</c> or <c>sink</c>).</param>
/// <param name="Reason">The short rebalance reason (for example, <c>cooperative_surrender</c>, <c>source_draining</c>, or <c>sink_draining</c>).</param>
/// <param name="OriginInstanceId">The unique instance identifier of the originating node.</param>
/// <param name="TriggeredAtUtc">The UTC timestamp when the rebalance notification was emitted.</param>
public sealed record ClusterPartitionRebalanceEvent(
    string Role,
    string Reason,
    string OriginInstanceId,
    DateTimeOffset TriggeredAtUtc);
