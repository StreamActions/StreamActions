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
/// Persists announcement queue holds, policy configuration, and stream lifecycle state for a <see cref="Workspace"/> channel scope.
/// </summary>
public sealed class WorkspaceAnnouncementQueueState
{
    /// <summary>
    /// Gets or sets the unique queue state record identifier.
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
    /// Gets or sets the active composable <see cref="QueuePauseReason"/> bitmask for this queue state.
    /// </summary>
    public QueuePauseReason ActivePauseReasons { get; set; } = QueuePauseReason.None;

    /// <summary>
    /// Gets or sets the UTC timestamp when a timed <see cref="QueuePauseReason.Manual"/> hold automatically clears.
    /// </summary>
    public DateTimeOffset? ManualPausedUntilUtc { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether text-to-speech playback is muted.
    /// </summary>
    public bool IsTtsMuted { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether <see cref="QueuePauseReason.NoVisibleRenderer"/> is automatically managed when renderer visibility changes.
    /// </summary>
    public bool AutoHoldWhenNoVisibleRenderer { get; set; } = true;

    /// <summary>
    /// Gets or sets the policy applied when an active announcement's renderer hides mid-playback.
    /// </summary>
    public MidPlaybackHidePolicy MidPlaybackHidePolicy { get; set; } = MidPlaybackHidePolicy.RequeueAtHead;

    /// <summary>
    /// Gets or sets the minimum delay in milliseconds enforced between consecutive alert dispatches.
    /// </summary>
    public int InterAlertDelayMs { get; set; } = 500;

    /// <summary>
    /// Gets or sets the default chat and overlay announcement synchronization mode.
    /// </summary>
    public AnnouncementChatSyncMode ChatSyncMode { get; set; } = AnnouncementChatSyncMode.Coupled;

    /// <summary>
    /// Gets or sets the maximum queue depth for clean queued and pending-review items.
    /// </summary>
    public int MaxQueueDepth { get; set; } = 250;

    /// <summary>
    /// Gets or sets the eviction or coalescing policy applied when the queue reaches capacity.
    /// </summary>
    public AnnouncementOverflowPolicy OverflowPolicy { get; set; } = AnnouncementOverflowPolicy.DropOldest;

    /// <summary>
    /// Gets or sets the maximum time-to-live in seconds for queued and pending-review items.
    /// </summary>
    public int ItemTtlSeconds { get; set; } = 3600;

    /// <summary>
    /// Gets or sets the policy applied to queued announcements when the stream goes offline.
    /// </summary>
    public StreamOfflinePolicy StreamOfflinePolicy { get; set; } = StreamOfflinePolicy.ExpireAfterPostStreamGrace;

    /// <summary>
    /// Gets or sets a value indicating whether optional pre-air operator review delay is enabled.
    /// </summary>
    public bool ReviewDelayEnabled { get; set; }

    /// <summary>
    /// Gets or sets the serialized JSON array of event categories subject to pre-air review.
    /// </summary>
    public string? ReviewDelayCategoriesJson { get; set; }

    /// <summary>
    /// Gets or sets the default pre-air review delay in seconds before automatic approval.
    /// </summary>
    public int DefaultReviewDelaySeconds { get; set; }

    /// <summary>
    /// Gets or sets the serialized JSON dictionary of per-category pre-air review delay overrides in seconds.
    /// </summary>
    public string? PerCategoryReviewDelayJson { get; set; }

    /// <summary>
    /// Gets or sets the maximum time-to-live in seconds for moderation-held announcements.
    /// </summary>
    public int ModerationHoldTtlSeconds { get; set; } = 1800;

    /// <summary>
    /// Gets or sets the maximum bounded capacity for fail-closed <see cref="AnnouncementItemStatus.HeldForModeration"/> items.
    /// </summary>
    public int MaxModerationHoldDepth { get; set; } = 100;

    /// <summary>
    /// Gets or sets a value indicating whether the workspace stream is currently online.
    /// </summary>
    public bool IsStreamOnline { get; set; } = true;

    /// <summary>
    /// Gets or sets the UTC timestamp when the current post-stream offline reconnect grace window expires.
    /// </summary>
    public DateTimeOffset? PostStreamGraceExpiresAtUtc { get; set; }

    /// <summary>
    /// Gets or sets the UTC timestamp anchor of the most recent dispatch or playback completion for inter-alert pacing.
    /// </summary>
    public DateTimeOffset? LastDispatchedAtUtc { get; set; }

    /// <summary>
    /// Gets or sets the UTC timestamp when this queue state record was last updated.
    /// </summary>
    public DateTimeOffset UpdatedAtUtc { get; set; }
}
