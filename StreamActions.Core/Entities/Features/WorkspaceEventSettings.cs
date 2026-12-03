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
/// Stores event pipeline, announcement queue, gift-subscription debounce, and raid shoutout preferences for a <see cref="Workspace"/>.
/// </summary>
public sealed class WorkspaceEventSettings
{
    /// <summary>
    /// Gets or sets the parent <see cref="Workspace"/> identifier (primary key).
    /// </summary>
    public Guid WorkspaceId { get; set; }

    /// <summary>
    /// Gets or sets the gift subscription debounce announcement mode.
    /// </summary>
    public GiftSubAnnouncementMode GiftSubAnnouncementMode { get; set; } = GiftSubAnnouncementMode.Combined;

    /// <summary>
    /// Gets or sets the sliding debounce window duration in seconds for gift subscription aggregation.
    /// </summary>
    public int GiftSubDebounceSeconds { get; set; } = 2;

    /// <summary>
    /// Gets or sets the default chat and overlay announcement synchronization mode.
    /// </summary>
    public AnnouncementChatSyncMode DefaultChatSyncMode { get; set; } = AnnouncementChatSyncMode.Coupled;

    /// <summary>
    /// Gets or sets the stream offline retention policy applied to queued announcements.
    /// </summary>
    public StreamOfflinePolicy StreamOfflinePolicy { get; set; } = StreamOfflinePolicy.ExpireAfterPostStreamGrace;

    /// <summary>
    /// Gets or sets a value indicating whether pre-air operator review delay is enabled for configured event categories.
    /// </summary>
    public bool PreAirReviewEnabled { get; set; }

    /// <summary>
    /// Gets or sets the pre-air review delay in seconds before automatic approval.
    /// </summary>
    public int PreAirReviewDelaySeconds { get; set; }

    /// <summary>
    /// Gets or sets the serialized JSON array of event categories subject to pre-air review.
    /// </summary>
    public string PreAirReviewCategoriesJson { get; set; } = "[]";

    /// <summary>
    /// Gets or sets the maximum time-to-live in seconds for moderation-held announcements.
    /// </summary>
    public int ModerationHoldTtlSeconds { get; set; } = 1800;

    /// <summary>
    /// Gets or sets the rolling TTL in minutes for platform event replay deduplication records.
    /// </summary>
    public int EventReplayDeduplicationTtlMinutes { get; set; } = 1440;

    /// <summary>
    /// Gets or sets a value indicating whether incoming raids automatically trigger a native or chat shoutout.
    /// </summary>
    public bool AutoShoutoutOnRaidEnabled { get; set; }

    /// <summary>
    /// Gets or sets the minimum incoming raid viewer count required to trigger an automatic shoutout.
    /// </summary>
    public int AutoShoutoutMinRaidViewers { get; set; } = 1;

    /// <summary>
    /// Gets or sets an optional custom chat message template used for automatic raid shoutouts.
    /// </summary>
    public string? AutoShoutoutMessageTemplate { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether <c>@mention</c> prefixes are suppressed for lurking viewers in lurk/unlurk messages.
    /// </summary>
    public bool LurkSuppressMentions { get; set; } = true;

    /// <summary>
    /// Gets or sets a value indicating whether lurking viewers are excluded from <c>{random_chatter}</c> selection.
    /// </summary>
    public bool LurkExcludeFromRandomChatter { get; set; } = true;

    /// <summary>
    /// Gets or sets an optional custom chat message template sent when a viewer runs <c>!lurk</c>.
    /// </summary>
    public string? LurkMessageTemplate { get; set; }

    /// <summary>
    /// Gets or sets an optional custom chat message template sent when a viewer returns from lurk or runs <c>!unlurk</c>.
    /// </summary>
    public string? UnlurkMessageTemplate { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether automatic raid shoutouts also trigger a clip capture when supported by the platform.
    /// </summary>
    public bool TriggerClipOnRaidShoutout { get; set; } = true;

    /// <summary>
    /// Gets or sets the UTC timestamp when these settings were last updated.
    /// </summary>
    public DateTimeOffset UpdatedAtUtc { get; set; }
}
