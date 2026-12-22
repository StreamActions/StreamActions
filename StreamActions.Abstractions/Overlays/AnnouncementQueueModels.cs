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

namespace StreamActions.Abstractions.Overlays;

/// <summary>
/// Represents a request to enqueue an overlay alert and optional chat announcement for a workspace.
/// </summary>
/// <param name="WorkspaceId">The target workspace identifier.</param>
/// <param name="PlatformId">The originating platform identifier.</param>
/// <param name="ChannelId">The originating channel identifier.</param>
/// <param name="EventCategory">The normalized event category (for example, <c>follow</c>, <c>resub</c>, or <c>cheer</c>).</param>
/// <param name="ChannelName">Optional originating channel login or display name used for channel-scoped holds.</param>
/// <param name="ActorUserId">Optional platform user identifier of the triggering actor.</param>
/// <param name="ActorDisplayName">Optional display name of the triggering actor.</param>
/// <param name="ViewerMessageText">Optional viewer-supplied message text associated with the announcement.</param>
/// <param name="OverlayMessage">Optional text rendered on the overlay alert.</param>
/// <param name="OverlayFile">Optional media file key rendered on the overlay alert.</param>
/// <param name="OverlayDurationSeconds">The overlay display duration in seconds.</param>
/// <param name="OverlayVolume">The overlay playback volume multiplier.</param>
/// <param name="OverlayCss">Optional sanitized CSS applied to the overlay alert.</param>
/// <param name="ChatMessageText">Optional chat announcement text synchronized according to <see cref="ChatSyncMode"/>.</param>
/// <param name="ChatSyncMode">Optional override controlling chat and overlay synchronization; defaults to the workspace policy when <see langword="null"/>.</param>
/// <param name="IndependentChatChannelId">Optional named channel identifier targeted when <see cref="ChatSyncMode"/> is <see cref="AnnouncementChatSyncMode.Independent"/>.</param>
/// <param name="IsModerationHeld">Whether the payload failed moderation screening and must enter fail-closed <see cref="AnnouncementItemStatus.HeldForModeration"/>.</param>
/// <param name="ModerationHoldReason">Optional human-readable reason for the moderation hold.</param>
/// <param name="MatchedModerationRule">Optional name of the moderation rule that matched the payload.</param>
/// <param name="KeepAcrossStreams">Whether a clean announcement may be preserved across stream sessions; ignored when <paramref name="IsModerationHeld"/> is <see langword="true"/>.</param>
/// <param name="OccurredAtUtc">Optional UTC timestamp when the source event occurred.</param>
/// <param name="Metadata">Optional structured metadata attached to the announcement.</param>
/// <param name="SourcePluginId">Optional plugin identifier that originated the announcement.</param>
/// <param name="TargetOverlayIds">Optional list of target overlay identifiers when scoped to specific overlays.</param>
/// <param name="ModerationFilterCategory">Optional moderation filter category name when held by moderation.</param>
/// <param name="NormalizedMatchedText">Optional normalized text fragment that triggered moderation.</param>
/// <param name="IsTest">Whether the announcement is a test alert that bypasses persistence.</param>
/// <param name="BypassManualPauseOnTest">Whether a test alert bypasses active <see cref="QueuePauseReason.Manual"/> holds.</param>
public sealed record AnnouncementEnqueueRequest(
    Guid WorkspaceId,
    string PlatformId,
    string ChannelId,
    string EventCategory,
    string? ChannelName = null,
    string? ActorUserId = null,
    string? ActorDisplayName = null,
    string? ViewerMessageText = null,
    string? OverlayMessage = null,
    string? OverlayFile = null,
    double OverlayDurationSeconds = 5d,
    double OverlayVolume = 1d,
    string? OverlayCss = null,
    string? ChatMessageText = null,
    AnnouncementChatSyncMode? ChatSyncMode = null,
    string? IndependentChatChannelId = null,
    bool IsModerationHeld = false,
    string? ModerationHoldReason = null,
    string? MatchedModerationRule = null,
    bool KeepAcrossStreams = false,
    DateTimeOffset? OccurredAtUtc = null,
    IReadOnlyDictionary<string, string>? Metadata = null,
    string? SourcePluginId = null,
    IReadOnlyList<Guid>? TargetOverlayIds = null,
    string? ModerationFilterCategory = null,
    string? NormalizedMatchedText = null,
    bool IsTest = false,
    bool BypassManualPauseOnTest = false);

/// <summary>
/// Represents a tracked item within a workspace announcement queue.
/// </summary>
/// <param name="ItemId">The unique queue item identifier.</param>
/// <param name="WorkspaceId">The owning workspace identifier.</param>
/// <param name="PlatformId">The originating platform identifier.</param>
/// <param name="ChannelId">The originating channel identifier.</param>
/// <param name="ChannelName">Optional channel name used for channel-scoped hold matching.</param>
/// <param name="EventCategory">The normalized event category.</param>
/// <param name="Status">The current lifecycle status of the item.</param>
/// <param name="ChatSyncMode">The resolved chat/overlay synchronization mode.</param>
/// <param name="IndependentChatChannelId">Optional named channel identifier for <see cref="AnnouncementChatSyncMode.Independent"/> chat delivery.</param>
/// <param name="ActorUserId">Optional platform user identifier of the triggering actor.</param>
/// <param name="ActorDisplayName">Optional display name of the triggering actor.</param>
/// <param name="ViewerMessageText">Optional viewer-supplied message text.</param>
/// <param name="OverlayMessage">Optional overlay alert text.</param>
/// <param name="OverlayFile">Optional overlay media file key.</param>
/// <param name="OverlayDurationSeconds">The overlay display duration in seconds.</param>
/// <param name="OverlayVolume">The overlay playback volume multiplier.</param>
/// <param name="OverlayCss">Optional sanitized CSS styling.</param>
/// <param name="ChatMessageText">Optional outbound chat announcement text.</param>
/// <param name="IsModerationHeld">Whether the item entered the queue due to moderation screening failure.</param>
/// <param name="ModerationHoldReason">Optional moderation failure reason.</param>
/// <param name="MatchedModerationRule">Optional matched moderation rule name.</param>
/// <param name="KeepAcrossStreams">Whether the item may persist across stream sessions (always <see langword="false"/> for moderation-held items).</param>
/// <param name="EnqueuedAtUtc">The UTC timestamp when the item was enqueued.</param>
/// <param name="ReviewExpiresAtUtc">The UTC timestamp when pre-air review auto-approves, if in <see cref="AnnouncementItemStatus.PendingReview"/>.</param>
/// <param name="ModerationExpiresAtUtc">The UTC timestamp when a moderation hold expires, if in <see cref="AnnouncementItemStatus.HeldForModeration"/>.</param>
/// <param name="OfflineGraceExpiresAtUtc">The UTC timestamp when post-stream offline grace expires for the item, if offline.</param>
/// <param name="DispatchedAtUtc">The UTC timestamp when the item was dispatched, if completed.</param>
/// <param name="Metadata">Optional structured metadata attached to the item.</param>
/// <param name="SourcePluginId">Optional plugin identifier that originated the announcement.</param>
/// <param name="TargetOverlayIds">Optional list of target overlay identifiers when scoped to specific overlays.</param>
/// <param name="ModerationFilterCategory">Optional moderation filter category name that triggered a moderation hold.</param>
/// <param name="NormalizedMatchedText">Optional normalized text fragment that matched moderation.</param>
/// <param name="RedactedMessageOverride">Optional redacted replacement text applied by a moderator on approval.</param>
/// <param name="ModeratedByPanelUserId">Optional panel user identifier of the moderator who approved or rejected the item.</param>
/// <param name="ExpiresAtUtc">Optional UTC timestamp when the item expires under its item TTL policy.</param>
/// <param name="IsReplay">Whether this item represents a presentation-only replay of a completed announcement.</param>
/// <param name="SortOrder">Zero-based or monotonic sort ordering position within the queue.</param>
public sealed record AnnouncementQueueItem(
    Guid ItemId,
    Guid WorkspaceId,
    string PlatformId,
    string ChannelId,
    string? ChannelName,
    string EventCategory,
    AnnouncementItemStatus Status,
    AnnouncementChatSyncMode ChatSyncMode,
    string? IndependentChatChannelId,
    string? ActorUserId,
    string? ActorDisplayName,
    string? ViewerMessageText,
    string? OverlayMessage,
    string? OverlayFile,
    double OverlayDurationSeconds,
    double OverlayVolume,
    string? OverlayCss,
    string? ChatMessageText,
    bool IsModerationHeld,
    string? ModerationHoldReason,
    string? MatchedModerationRule,
    bool KeepAcrossStreams,
    DateTimeOffset EnqueuedAtUtc,
    DateTimeOffset? ReviewExpiresAtUtc = null,
    DateTimeOffset? ModerationExpiresAtUtc = null,
    DateTimeOffset? OfflineGraceExpiresAtUtc = null,
    DateTimeOffset? DispatchedAtUtc = null,
    IReadOnlyDictionary<string, string>? Metadata = null,
    string? SourcePluginId = null,
    IReadOnlyList<Guid>? TargetOverlayIds = null,
    string? ModerationFilterCategory = null,
    string? NormalizedMatchedText = null,
    string? RedactedMessageOverride = null,
    Guid? ModeratedByPanelUserId = null,
    DateTimeOffset? ExpiresAtUtc = null,
    bool IsReplay = false,
    int SortOrder = 0);

/// <summary>
/// Configures announcement queue pre-air review, offline retention, moderation TTL, and capacity policy for a workspace.
/// </summary>
/// <param name="WorkspaceId">The target workspace identifier.</param>
/// <param name="DefaultChatSyncMode">The default chat/overlay synchronization mode used when a request does not specify one.</param>
/// <param name="StreamOfflinePolicy">The policy applied to queued items when the stream goes offline.</param>
/// <param name="PreAirReviewEnabled">Whether clean announcements in matching categories enter <see cref="AnnouncementItemStatus.PendingReview"/> before playback.</param>
/// <param name="PreAirReviewDelaySeconds">The pre-air review delay in seconds before automatic approval.</param>
/// <param name="PreAirReviewCategories">Optional event categories subject to pre-air review (empty or null matches none unless configured).</param>
/// <param name="ModerationHoldTtlSeconds">The maximum time-to-live in seconds for <see cref="AnnouncementItemStatus.HeldForModeration"/> items.</param>
/// <param name="MaxQueuedItemsPerWorkspace">The maximum bounded capacity of clean queued and pending-review items per workspace.</param>
/// <param name="MaxModerationHeldItemsPerWorkspace">The maximum bounded capacity of fail-closed moderation-held items per workspace.</param>
/// <param name="ChannelName">The normalized channel queue name (defaults to <c>"default"</c>).</param>
/// <param name="AutoHoldWhenNoVisibleRenderer">Whether the queue automatically enters <see cref="QueuePauseReason.NoVisibleRenderer"/> when no visible overlay renderer is connected.</param>
/// <param name="MidPlaybackHidePolicy">Policy applied to an active item when its renderer hides mid-playback.</param>
/// <param name="InterAlertDelayMs">Minimum delay in milliseconds between consecutive alert dispatches.</param>
/// <param name="OverflowPolicy">Policy applied when the queue reaches capacity.</param>
/// <param name="ItemTtlSeconds">Maximum time-to-live in seconds for queued and pending-review items.</param>
/// <param name="PerCategoryReviewDelaySeconds">Optional per-category overrides for pre-air review delay in seconds.</param>
public sealed record AnnouncementQueuePolicy(
    Guid WorkspaceId,
    AnnouncementChatSyncMode DefaultChatSyncMode = AnnouncementChatSyncMode.Coupled,
    StreamOfflinePolicy StreamOfflinePolicy = StreamOfflinePolicy.ExpireAfterPostStreamGrace,
    bool PreAirReviewEnabled = false,
    int PreAirReviewDelaySeconds = 0,
    IReadOnlyList<string>? PreAirReviewCategories = null,
    int ModerationHoldTtlSeconds = 1800,
    int MaxQueuedItemsPerWorkspace = 250,
    int MaxModerationHeldItemsPerWorkspace = 100,
    string ChannelName = "default",
    bool AutoHoldWhenNoVisibleRenderer = true,
    MidPlaybackHidePolicy MidPlaybackHidePolicy = MidPlaybackHidePolicy.RequeueAtHead,
    int InterAlertDelayMs = 500,
    AnnouncementOverflowPolicy OverflowPolicy = AnnouncementOverflowPolicy.DropOldest,
    int ItemTtlSeconds = 3600,
    IReadOnlyDictionary<string, int>? PerCategoryReviewDelaySeconds = null);

/// <summary>
/// Represents the outcome of attempting to enqueue an announcement into <see cref="IAnnouncementQueueService"/>.
/// </summary>
/// <param name="ItemId">The assigned announcement item identifier.</param>
/// <param name="Status">The resulting lifecycle status of the announcement.</param>
/// <param name="WasDropped">Whether the announcement was immediately dropped rather than queued or dispatched.</param>
/// <param name="DispatchedImmediately">Whether the announcement was dispatched immediately without queuing.</param>
/// <param name="DropReason">Optional explanation when <paramref name="WasDropped"/> is <see langword="true"/>.</param>
/// <param name="Item">Optional snapshot of the resulting <see cref="AnnouncementQueueItem"/>.</param>
public sealed record AnnouncementEnqueueResult(
    Guid ItemId,
    AnnouncementItemStatus Status,
    bool WasDropped,
    bool DispatchedImmediately,
    string? DropReason = null,
    AnnouncementQueueItem? Item = null);
