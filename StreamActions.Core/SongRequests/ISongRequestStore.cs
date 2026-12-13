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
/// Provides persistence operations for Song Requests settings, queue items, backup playlist tracks, and blocklist entries.
/// </summary>
public interface ISongRequestStore
{
    /// <summary>
    /// Retrieves persisted <see cref="WorkspaceSongRequestSettings"/> for <paramref name="workspaceId"/>, or <see langword="null"/> when unset.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The detached settings entity, or <see langword="null"/>.</returns>
    ValueTask<WorkspaceSongRequestSettings?> GetSettingsAsync(
        Guid workspaceId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Retrieves persisted <see cref="WorkspaceSongRequestSettings"/> for <paramref name="workspaceId"/>,
    /// returning default settings when none are persisted.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The effective settings entity.</returns>
    ValueTask<WorkspaceSongRequestSettings> GetSettingsOrDefaultAsync(
        Guid workspaceId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Inserts or updates <see cref="WorkspaceSongRequestSettings"/> for a workspace.
    /// </summary>
    /// <param name="settings">The settings entity to persist.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The persisted settings snapshot.</returns>
    ValueTask<WorkspaceSongRequestSettings> UpsertSettingsAsync(
        WorkspaceSongRequestSettings settings,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Retrieves a queue item by identifier within <paramref name="workspaceId"/>.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="itemId">The queue item identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The matching <see cref="WorkspaceSongQueueItem"/>, or <see langword="null"/>.</returns>
    ValueTask<WorkspaceSongQueueItem?> GetQueueItemByIdAsync(
        Guid workspaceId,
        Guid itemId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Retrieves the currently playing (<see cref="SongQueueItemStatus.Playing"/>) item for <paramref name="workspaceId"/>, if any.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The currently playing item, or <see langword="null"/>.</returns>
    ValueTask<WorkspaceSongQueueItem?> GetCurrentPlayingAsync(
        Guid workspaceId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Lists queued (<see cref="SongQueueItemStatus.Queued"/>) items for <paramref name="workspaceId"/>
    /// ordered by <c>PriorityTier DESC, Position ASC</c>.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>Ordered queued items.</returns>
    ValueTask<IReadOnlyList<WorkspaceSongQueueItem>> ListQueuedItemsAsync(
        Guid workspaceId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Lists recently completed (<see cref="SongQueueItemStatus.Played"/> or <see cref="SongQueueItemStatus.Skipped"/>)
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
    /// Counts currently queued (<see cref="SongQueueItemStatus.Queued"/>) items in <paramref name="workspaceId"/>.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The count of queued items.</returns>
    ValueTask<int> CountQueuedAsync(
        Guid workspaceId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Counts currently queued (<see cref="SongQueueItemStatus.Queued"/>) items submitted by the specified viewer.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="viewerProfileId">Optional canonical viewer profile identifier.</param>
    /// <param name="platformId">Normalized platform identifier.</param>
    /// <param name="platformUserId">Normalized platform-specific user identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The count of queued items belonging to the viewer.</returns>
    ValueTask<int> CountQueuedByViewerAsync(
        Guid workspaceId,
        Guid? viewerProfileId,
        string platformId,
        string platformUserId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Retrieves the viewer's most recent unplayed (<see cref="SongQueueItemStatus.Queued"/>) item.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="viewerProfileId">Optional canonical viewer profile identifier.</param>
    /// <param name="platformId">Normalized platform identifier.</param>
    /// <param name="platformUserId">Normalized platform-specific user identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The viewer's most recent queued item, or <see langword="null"/>.</returns>
    ValueTask<WorkspaceSongQueueItem?> GetLastQueuedByViewerAsync(
        Guid workspaceId,
        Guid? viewerProfileId,
        string platformId,
        string platformUserId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Computes the next monotonically increasing FIFO queue position for <paramref name="workspaceId"/>.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The next 1-based queue position.</returns>
    ValueTask<int> GetNextQueuePositionAsync(
        Guid workspaceId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Persists a new <see cref="WorkspaceSongQueueItem"/>.
    /// </summary>
    /// <param name="item">The queue item to insert.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The persisted queue item snapshot.</returns>
    ValueTask<WorkspaceSongQueueItem> AddQueueItemAsync(
        WorkspaceSongQueueItem item,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Persists changes to an existing <see cref="WorkspaceSongQueueItem"/>.
    /// </summary>
    /// <param name="item">The updated queue item.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The persisted queue item snapshot.</returns>
    ValueTask<WorkspaceSongQueueItem> UpdateQueueItemAsync(
        WorkspaceSongQueueItem item,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Lists all backup playlist items for <paramref name="workspaceId"/> ordered by <c>SortOrder ASC, AddedAtUtc ASC</c>.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>Ordered backup playlist items.</returns>
    ValueTask<IReadOnlyList<WorkspaceSongBackupItem>> ListBackupItemsAsync(
        Guid workspaceId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Adds or updates a backup playlist item by <c>(WorkspaceId, VideoId)</c>.
    /// </summary>
    /// <param name="item">The backup item to persist.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The persisted backup item snapshot.</returns>
    ValueTask<WorkspaceSongBackupItem> UpsertBackupItemAsync(
        WorkspaceSongBackupItem item,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Removes a backup playlist item by identifier.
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
    /// Lists all song blocklist entries for <paramref name="workspaceId"/>.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The workspace blocklist entries.</returns>
    ValueTask<IReadOnlyList<WorkspaceSongBlocklistEntry>> ListBlocklistAsync(
        Guid workspaceId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Checks whether a video or channel is blocked in <paramref name="workspaceId"/>.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="videoId">The validated YouTube video identifier.</param>
    /// <param name="channelId">The optional YouTube channel identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The matching <see cref="SongBlocklistEntryType"/> if blocked; otherwise, <see langword="null"/>.</returns>
    ValueTask<SongBlocklistEntryType?> GetMatchingBlockTypeAsync(
        Guid workspaceId,
        string videoId,
        string? channelId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Adds or updates a blocklist entry by <c>(WorkspaceId, EntryType, TargetId)</c>.
    /// </summary>
    /// <param name="entry">The blocklist entry to persist.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The persisted blocklist entry snapshot.</returns>
    ValueTask<WorkspaceSongBlocklistEntry> UpsertBlocklistEntryAsync(
        WorkspaceSongBlocklistEntry entry,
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
}
