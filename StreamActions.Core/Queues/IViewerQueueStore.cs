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

using StreamActions.Core.Engagement;
using StreamActions.Core.Entities.Features;

namespace StreamActions.Core.Queues;

/// <summary>
/// Provides persistence operations for <see cref="WorkspaceViewerQueue"/> and <see cref="WorkspaceViewerQueueEntry"/> records.
/// </summary>
public interface IViewerQueueStore
{
    /// <summary>
    /// Retrieves a viewer queue by its identifier.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="queueId">The viewer queue identifier.</param>
    /// <param name="includeEntries">Whether to populate <see cref="WorkspaceViewerQueue.Entries"/> ordered by <see cref="WorkspaceViewerQueueEntry.Position"/>.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The matching <see cref="WorkspaceViewerQueue"/>, or <see langword="null"/> if not found.</returns>
    ValueTask<WorkspaceViewerQueue?> GetByIdAsync(
        Guid workspaceId,
        Guid queueId,
        bool includeEntries = true,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Retrieves a viewer queue by its workspace-unique normalized slug.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="slug">The normalized queue slug.</param>
    /// <param name="includeEntries">Whether to populate <see cref="WorkspaceViewerQueue.Entries"/> ordered by <see cref="WorkspaceViewerQueueEntry.Position"/>.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The matching <see cref="WorkspaceViewerQueue"/>, or <see langword="null"/> if not found.</returns>
    ValueTask<WorkspaceViewerQueue?> GetBySlugAsync(
        Guid workspaceId,
        string slug,
        bool includeEntries = true,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Retrieves the currently active (<see cref="EngagementInstanceStatus.Open"/> or <see cref="EngagementInstanceStatus.Locked"/>)
    /// primary queue (<see cref="WorkspaceViewerQueue.IsPrimary"/> = <see langword="true"/>) for <paramref name="workspaceId"/>.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="includeEntries">Whether to populate <see cref="WorkspaceViewerQueue.Entries"/>.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The active primary queue, or <see langword="null"/> if none is active primary.</returns>
    ValueTask<WorkspaceViewerQueue?> GetPrimaryActiveAsync(
        Guid workspaceId,
        bool includeEntries = true,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Lists all viewer queues in <paramref name="workspaceId"/>.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="includeClosed">Whether to include <see cref="EngagementInstanceStatus.Closed"/> queues.</param>
    /// <param name="includeEntries">Whether to populate <see cref="WorkspaceViewerQueue.Entries"/>.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>All matching workspace viewer queues.</returns>
    ValueTask<IReadOnlyList<WorkspaceViewerQueue>> ListByWorkspaceAsync(
        Guid workspaceId,
        bool includeClosed = true,
        bool includeEntries = true,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Retrieves all existing queue slugs in <paramref name="workspaceId"/> for unique slug generation.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A read-only list of existing slugs.</returns>
    ValueTask<IReadOnlyList<string>> GetExistingSlugsAsync(
        Guid workspaceId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Counts the number of concurrently active (<see cref="EngagementInstanceStatus.Open"/> or <see cref="EngagementInstanceStatus.Locked"/>)
    /// queues in <paramref name="workspaceId"/>.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The count of active queues.</returns>
    ValueTask<int> CountActiveAsync(
        Guid workspaceId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Inserts or updates a <see cref="WorkspaceViewerQueue"/>, enforcing at most one active primary queue per workspace.
    /// </summary>
    /// <param name="queue">The queue entity to persist.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The persisted <see cref="WorkspaceViewerQueue"/> snapshot.</returns>
    ValueTask<WorkspaceViewerQueue> UpsertQueueAsync(
        WorkspaceViewerQueue queue,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Atomically promotes <paramref name="queueId"/> to <see cref="WorkspaceViewerQueue.IsPrimary"/> while demoting any other active primary queue in <paramref name="workspaceId"/>.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="queueId">The target active queue identifier.</param>
    /// <param name="updatedAtUtc">The UTC update timestamp.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The updated primary queue, or <see langword="null"/> if not found.</returns>
    ValueTask<WorkspaceViewerQueue?> SetPrimaryAsync(
        Guid workspaceId,
        Guid queueId,
        DateTimeOffset updatedAtUtc,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Persists a newly created <see cref="WorkspaceViewerQueueEntry"/>.
    /// </summary>
    /// <param name="entry">The queue entry to add.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The persisted <see cref="WorkspaceViewerQueueEntry"/>.</returns>
    ValueTask<WorkspaceViewerQueueEntry> AddEntryAsync(
        WorkspaceViewerQueueEntry entry,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Updates an existing <see cref="WorkspaceViewerQueueEntry"/>.
    /// </summary>
    /// <param name="entry">The modified queue entry.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The persisted <see cref="WorkspaceViewerQueueEntry"/>.</returns>
    ValueTask<WorkspaceViewerQueueEntry> UpdateEntryAsync(
        WorkspaceViewerQueueEntry entry,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Persists a batch of updated <see cref="WorkspaceViewerQueueEntry"/> rows in a single transaction.
    /// </summary>
    /// <param name="entries">The modified queue entries.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous operation.</returns>
    ValueTask UpdateEntriesAsync(
        IReadOnlyList<WorkspaceViewerQueueEntry> entries,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Retrieves all <see cref="EngagementInstanceStatus.Open"/> queues with active auto-close deadlines
    /// that have either expired at <paramref name="utcNow"/> or may need a close warning.
    /// </summary>
    /// <param name="utcNow">The current UTC timestamp.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>Matching open queues with configured <see cref="WorkspaceViewerQueue.ClosesAtUtc"/>.</returns>
    ValueTask<IReadOnlyList<WorkspaceViewerQueue>> GetOpenQueuesWithDueTimersAsync(
        DateTimeOffset utcNow,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Retrieves <see cref="EngagementInstanceStatus.Draft"/> queues in <paramref name="workspaceId"/>
    /// configured with <see cref="WorkspaceViewerQueue.AutoActivateOnCategoryMatch"/> enabled.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>Candidate draft queues eligible for category auto-activation.</returns>
    ValueTask<IReadOnlyList<WorkspaceViewerQueue>> GetAutoActivateCandidatesAsync(
        Guid workspaceId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Checks whether the specified viewer currently holds a <see cref="ViewerQueueEntryStatus.Waiting"/> entry
    /// in any <see cref="EngagementInstanceStatus.Open"/> or <see cref="EngagementInstanceStatus.Locked"/> queue in <paramref name="workspaceId"/>.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="viewerProfileId">The canonical viewer profile identifier, or <see cref="Guid.Empty"/> if unavailable.</param>
    /// <param name="platformId">Optional normalized platform identifier.</param>
    /// <param name="platformUserId">Optional normalized platform-specific user identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns><see langword="true"/> if an active waiting entry exists; otherwise, <see langword="false"/>.</returns>
    ValueTask<bool> HasActiveWaitingEntryAsync(
        Guid workspaceId,
        Guid viewerProfileId,
        string? platformId = null,
        string? platformUserId = null,
        CancellationToken cancellationToken = default);
}
