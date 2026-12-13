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

using StreamActions.Core.Entities.Features;

namespace StreamActions.Core.SongRequests;

/// <summary>
/// Coordinates Song Requests &amp; Media Queue operations, YouTube metadata guardrails, VIP/Subscriber priority,
/// loyalty point spending/refunds, <c>!wrongsong</c>, <c>!voteskip</c>, backup playlist fallback, blocklists, and live events.
/// </summary>
public interface ISongRequestService
{
    /// <summary>
    /// Validates guardrails, blocklists, queue limits, priority, and loyalty cost, then enqueues a requested song.
    /// </summary>
    /// <param name="request">The song request submission details.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="SongRequestResult"/> describing the outcome.</returns>
    ValueTask<SongRequestResult> RequestSongAsync(
        SongRequestSubmission request,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Removes the canonical viewer's most recent unplayed (<see cref="SongQueueItemStatus.Queued"/>) song request
    /// and refunds points when <see cref="WorkspaceSongRequestSettings.RefundOnWrongSong"/> is enabled.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="platformId">The invoking platform identifier.</param>
    /// <param name="platformUserId">The invoking platform-specific user identifier.</param>
    /// <param name="viewerProfileId">Optional pre-resolved canonical viewer profile identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="WrongSongResult"/> describing the removed item and any refunded points.</returns>
    ValueTask<WrongSongResult> RemoveLastViewerRequestAsync(
        Guid workspaceId,
        string platformId,
        string platformUserId,
        Guid? viewerProfileId = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Records a deduplicated skip vote from a canonical viewer against the currently playing song,
    /// automatically skipping and advancing once the configured <see cref="WorkspaceSongRequestSettings.VoteSkipThreshold"/> is reached.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="platformId">The invoking platform identifier.</param>
    /// <param name="platformUserId">The invoking platform-specific user identifier.</param>
    /// <param name="viewerProfileId">Optional pre-resolved canonical viewer profile identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="VoteSkipResult"/> describing the vote tally and whether the song was skipped.</returns>
    ValueTask<VoteSkipResult> VoteSkipAsync(
        Guid workspaceId,
        string platformId,
        string platformUserId,
        Guid? viewerProfileId = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Marks any currently playing song as <see cref="SongQueueItemStatus.Played"/> and advances to the next highest-priority
    /// queued song (<c>PriorityTier DESC, Position ASC</c>), or falls back to the workspace backup playlist when enabled.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The newly playing <see cref="WorkspaceSongQueueItem"/>, or <see langword="null"/> when idle.</returns>
    ValueTask<WorkspaceSongQueueItem?> AdvanceAsync(
        Guid workspaceId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Marks any currently playing song as <see cref="SongQueueItemStatus.Skipped"/> and advances to the next queued or backup song.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The newly playing <see cref="WorkspaceSongQueueItem"/>, or <see langword="null"/> when idle.</returns>
    ValueTask<WorkspaceSongQueueItem?> SkipCurrentAsync(
        Guid workspaceId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Retrieves the currently playing (<see cref="SongQueueItemStatus.Playing"/>) item for <paramref name="workspaceId"/>, if any.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The currently playing item, or <see langword="null"/>.</returns>
    ValueTask<WorkspaceSongQueueItem?> GetCurrentSongAsync(
        Guid workspaceId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Retrieves the current playing song and ordered upcoming queued songs for <paramref name="workspaceId"/>.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="SongQueueSnapshot"/>.</returns>
    ValueTask<SongQueueSnapshot> GetQueueAsync(
        Guid workspaceId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Retrieves recently completed (<see cref="SongQueueItemStatus.Played"/> or <see cref="SongQueueItemStatus.Skipped"/>)
    /// song queue items for <paramref name="workspaceId"/> ordered by most recent timestamp descending.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="limit">Maximum number of history items to return (clamped to <c>1..100</c>).</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>Recently played or skipped items ordered newest first.</returns>
    ValueTask<IReadOnlyList<WorkspaceSongQueueItem>> GetRecentHistoryAsync(
        Guid workspaceId,
        int limit = 25,
        CancellationToken cancellationToken = default) =>
        ValueTask.FromResult<IReadOnlyList<WorkspaceSongQueueItem>>([]);

    /// <summary>
    /// Promotes a queued song's priority tier ahead of other waiting songs.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="itemId">The queue item identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The updated <see cref="WorkspaceSongQueueItem"/>, or <see langword="null"/> if not found or not queued.</returns>
    ValueTask<WorkspaceSongQueueItem?> PromoteItemAsync(
        Guid workspaceId,
        Guid itemId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Removes a queued song (or skips if currently playing).
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="itemId">The queue item identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns><see langword="true"/> if removed or skipped; otherwise, <see langword="false"/>.</returns>
    ValueTask<bool> RemoveItemAsync(
        Guid workspaceId,
        Guid itemId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Adds a YouTube video ID or URL to the workspace song blocklist.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="videoInput">The 11-character video ID or YouTube URL.</param>
    /// <param name="reason">Optional moderator reason.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The persisted <see cref="WorkspaceSongBlocklistEntry"/>.</returns>
    ValueTask<WorkspaceSongBlocklistEntry> BlockVideoAsync(
        Guid workspaceId,
        string videoInput,
        string? reason = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Adds a YouTube channel ID to the workspace song blocklist.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="channelId">The YouTube channel identifier.</param>
    /// <param name="reason">Optional moderator reason.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The persisted <see cref="WorkspaceSongBlocklistEntry"/>.</returns>
    ValueTask<WorkspaceSongBlocklistEntry> BlockChannelAsync(
        Guid workspaceId,
        string channelId,
        string? reason = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Adds a track to the workspace backup playlist.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="trackInput">The YouTube URL, video ID, or search query.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The persisted <see cref="WorkspaceSongBackupItem"/>.</returns>
    ValueTask<WorkspaceSongBackupItem> AddBackupItemAsync(
        Guid workspaceId,
        string trackInput,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Removes a track from the workspace backup playlist.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="backupItemId">The backup item identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns><see langword="true"/> if removed; otherwise, <see langword="false"/>.</returns>
    ValueTask<bool> RemoveBackupItemAsync(
        Guid workspaceId,
        Guid backupItemId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Lists all tracks in the workspace backup playlist ordered by <c>SortOrder ASC</c>.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>Ordered backup playlist items.</returns>
    ValueTask<IReadOnlyList<WorkspaceSongBackupItem>> ListBackupItemsAsync(
        Guid workspaceId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Lists all blocklist entries for <paramref name="workspaceId"/>.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>Blocklist entries.</returns>
    ValueTask<IReadOnlyList<WorkspaceSongBlocklistEntry>> ListBlocklistAsync(
        Guid workspaceId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Removes a blocklist entry by identifier.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="entryId">The blocklist entry identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns><see langword="true"/> if removed; otherwise, <see langword="false"/>.</returns>
    ValueTask<bool> RemoveBlocklistEntryAsync(
        Guid workspaceId,
        Guid entryId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Retrieves effective Song Request settings for <paramref name="workspaceId"/>.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The workspace settings.</returns>
    ValueTask<WorkspaceSongRequestSettings> GetSettingsAsync(
        Guid workspaceId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Persists updated Song Request settings for a workspace and notifies listeners.
    /// </summary>
    /// <param name="settings">The updated settings entity.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The persisted settings.</returns>
    ValueTask<WorkspaceSongRequestSettings> UpdateSettingsAsync(
        WorkspaceSongRequestSettings settings,
        CancellationToken cancellationToken = default);
}
