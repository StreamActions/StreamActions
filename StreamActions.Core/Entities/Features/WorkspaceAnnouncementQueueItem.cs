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
/// Persists a tracked announcement queue item for a <see cref="Workspace"/>.
/// </summary>
public sealed class WorkspaceAnnouncementQueueItem
{
    /// <summary>
    /// Gets or sets the unique queue item identifier.
    /// </summary>
    public Guid Id { get; set; }

    /// <summary>
    /// Gets or sets the owning <see cref="Workspace"/> identifier.
    /// </summary>
    public Guid WorkspaceId { get; set; }

    /// <summary>
    /// Gets or sets the normalized lowercase channel scope name (default <c>"default"</c>).
    /// </summary>
    public string ChannelName { get; set; } = "default";

    /// <summary>
    /// Gets or sets the originating platform identifier.
    /// </summary>
    public string PlatformId { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the originating platform channel identifier.
    /// </summary>
    public string PlatformChannelId { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the optional serialized JSON array of target overlay identifiers.
    /// </summary>
    public string? TargetOverlayIdsJson { get; set; }

    /// <summary>
    /// Gets or sets the ordering key within the queue.
    /// </summary>
    public int SortOrder { get; set; }

    /// <summary>
    /// Gets or sets the current lifecycle status of the announcement item.
    /// </summary>
    public AnnouncementItemStatus Status { get; set; }

    /// <summary>
    /// Gets or sets the resolved chat and overlay synchronization mode.
    /// </summary>
    public AnnouncementChatSyncMode ChatSyncMode { get; set; }

    /// <summary>
    /// Gets or sets the optional named channel identifier for <see cref="AnnouncementChatSyncMode.Independent"/> chat delivery.
    /// </summary>
    public string? IndependentChatChannelId { get; set; }

    /// <summary>
    /// Gets or sets the normalized event category (for example, <c>follow</c>, <c>resub</c>, or <c>cheer</c>).
    /// </summary>
    public string EventCategory { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the optional originating plugin identifier.
    /// </summary>
    public string? SourcePluginId { get; set; }

    /// <summary>
    /// Gets or sets the optional platform user identifier of the triggering actor.
    /// </summary>
    public string? ActorUserId { get; set; }

    /// <summary>
    /// Gets or sets the optional display name of the triggering actor.
    /// </summary>
    public string? ActorDisplayName { get; set; }

    /// <summary>
    /// Gets or sets the optional viewer-supplied message text.
    /// </summary>
    public string? ViewerMessageText { get; set; }

    /// <summary>
    /// Gets or sets the optional human-readable alert summary text.
    /// </summary>
    public string? SummaryText { get; set; }

    /// <summary>
    /// Gets or sets the serialized JSON payload for overlay alert presentation.
    /// </summary>
    public string OverlayPayloadJson { get; set; } = "{}";

    /// <summary>
    /// Gets or sets the optional serialized JSON payload for outbound chat announcement delivery.
    /// </summary>
    public string? CoupledChatMessageJson { get; set; }

    /// <summary>
    /// Gets or sets the UTC timestamp when the item was enqueued.
    /// </summary>
    public DateTimeOffset EnqueuedAtUtc { get; set; }

    /// <summary>
    /// Gets or sets the UTC timestamp when a <see cref="AnnouncementItemStatus.PendingReview"/> item becomes eligible for release.
    /// </summary>
    public DateTimeOffset? ReadyAtUtc { get; set; }

    /// <summary>
    /// Gets or sets the optional UTC timestamp when the item expires under its item TTL policy.
    /// </summary>
    public DateTimeOffset? ExpiresAtUtc { get; set; }

    /// <summary>
    /// Gets or sets the optional UTC timestamp when a fail-closed moderation hold expires.
    /// </summary>
    public DateTimeOffset? HeldExpiresAtUtc { get; set; }

    /// <summary>
    /// Gets or sets the optional UTC timestamp when post-stream offline grace expires for the item.
    /// </summary>
    public DateTimeOffset? OfflineGraceExpiresAtUtc { get; set; }

    /// <summary>
    /// Gets or sets the optional UTC timestamp when the item began playback.
    /// </summary>
    public DateTimeOffset? PlayedAtUtc { get; set; }

    /// <summary>
    /// Gets or sets the optional matched moderation rule identifier or name.
    /// </summary>
    public string? ModerationMatchedRuleId { get; set; }

    /// <summary>
    /// Gets or sets the optional moderation filter category that held the item.
    /// </summary>
    public string? ModerationFilterCategory { get; set; }

    /// <summary>
    /// Gets or sets the optional human-readable reason for the moderation hold.
    /// </summary>
    public string? ModerationReason { get; set; }

    /// <summary>
    /// Gets or sets the optional normalized text fragment that matched moderation.
    /// </summary>
    public string? NormalizedMatchedText { get; set; }

    /// <summary>
    /// Gets or sets the optional redacted replacement message applied upon moderator approval.
    /// </summary>
    public string? RedactedMessageOverride { get; set; }

    /// <summary>
    /// Gets or sets the optional panel user identifier of the moderator who approved or rejected the item.
    /// </summary>
    public Guid? ModeratedByPanelUserId { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether the item persists across stream sessions.
    /// </summary>
    public bool KeepAcrossStreams { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether the item represents a presentation-only replay.
    /// </summary>
    public bool IsReplay { get; set; }

    /// <summary>
    /// Gets or sets the optional serialized JSON dictionary of structured item metadata.
    /// </summary>
    public string? MetadataJson { get; set; }
}
