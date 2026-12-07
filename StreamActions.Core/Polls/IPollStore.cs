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

namespace StreamActions.Core.Polls;

/// <summary>
/// Provides persistence operations for <see cref="WorkspacePoll"/>, <see cref="WorkspacePollOption"/>, and <see cref="WorkspacePollVote"/> records.
/// </summary>
public interface IPollStore
{
    /// <summary>
    /// Retrieves a poll by its identifier.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="pollId">The poll identifier.</param>
    /// <param name="includeDetails">Whether to populate <see cref="WorkspacePoll.Options"/> and <see cref="WorkspacePoll.Votes"/>.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The matching <see cref="WorkspacePoll"/>, or <see langword="null"/> if not found.</returns>
    ValueTask<WorkspacePoll?> GetByIdAsync(
        Guid workspaceId,
        Guid pollId,
        bool includeDetails = true,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Retrieves a poll by its workspace-unique normalized slug.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="slug">The normalized poll slug.</param>
    /// <param name="includeDetails">Whether to populate <see cref="WorkspacePoll.Options"/> and <see cref="WorkspacePoll.Votes"/>.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The matching <see cref="WorkspacePoll"/>, or <see langword="null"/> if not found.</returns>
    ValueTask<WorkspacePoll?> GetBySlugAsync(
        Guid workspaceId,
        string slug,
        bool includeDetails = true,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Retrieves the currently active (<see cref="EngagementInstanceStatus.Open"/> or <see cref="EngagementInstanceStatus.Locked"/>)
    /// primary poll (<see cref="WorkspacePoll.IsPrimary"/> = <see langword="true"/>) for <paramref name="workspaceId"/>.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="includeDetails">Whether to populate <see cref="WorkspacePoll.Options"/> and <see cref="WorkspacePoll.Votes"/>.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The active primary poll, or <see langword="null"/> if none is active primary.</returns>
    ValueTask<WorkspacePoll?> GetPrimaryActiveAsync(
        Guid workspaceId,
        bool includeDetails = true,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Lists all polls in <paramref name="workspaceId"/>.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="includeClosed">Whether to include <see cref="EngagementInstanceStatus.Closed"/> polls.</param>
    /// <param name="includeDetails">Whether to populate <see cref="WorkspacePoll.Options"/> and <see cref="WorkspacePoll.Votes"/>.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>All matching workspace polls.</returns>
    ValueTask<IReadOnlyList<WorkspacePoll>> ListByWorkspaceAsync(
        Guid workspaceId,
        bool includeClosed = true,
        bool includeDetails = true,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Retrieves all existing poll slugs in <paramref name="workspaceId"/> for unique slug generation.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A read-only list of existing slugs.</returns>
    ValueTask<IReadOnlyList<string>> GetExistingSlugsAsync(
        Guid workspaceId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Counts the number of concurrently active (<see cref="EngagementInstanceStatus.Open"/> or <see cref="EngagementInstanceStatus.Locked"/>)
    /// polls in <paramref name="workspaceId"/>.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The count of active polls.</returns>
    ValueTask<int> CountActiveAsync(
        Guid workspaceId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Inserts or updates a <see cref="WorkspacePoll"/>, enforcing at most one active primary poll per workspace.
    /// </summary>
    /// <param name="poll">The poll entity to persist.</param>
    /// <param name="replaceOptions">Whether to synchronize <see cref="WorkspacePoll.Options"/> with the persisted rows.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The persisted <see cref="WorkspacePoll"/> snapshot.</returns>
    ValueTask<WorkspacePoll> UpsertPollAsync(
        WorkspacePoll poll,
        bool replaceOptions = false,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Atomically promotes <paramref name="pollId"/> to <see cref="WorkspacePoll.IsPrimary"/> while demoting any other active primary poll in <paramref name="workspaceId"/>.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="pollId">The target active poll identifier.</param>
    /// <param name="updatedAtUtc">The UTC update timestamp.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The updated primary poll, or <see langword="null"/> if not found.</returns>
    ValueTask<WorkspacePoll?> SetPrimaryAsync(
        Guid workspaceId,
        Guid pollId,
        DateTimeOffset updatedAtUtc,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Atomically replaces all votes cast by the specified viewer on <paramref name="pollId"/> with <paramref name="newVotes"/> inside a single transaction.
    /// </summary>
    /// <param name="pollId">The poll identifier.</param>
    /// <param name="viewerProfileId">The canonical or deterministic viewer profile identifier.</param>
    /// <param name="platformId">The normalized platform identifier.</param>
    /// <param name="platformUserId">The normalized platform-specific user identifier.</param>
    /// <param name="newVotes">The new vote selections to insert.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous operation.</returns>
    ValueTask ReplaceViewerVotesAsync(
        Guid pollId,
        Guid viewerProfileId,
        string platformId,
        string platformUserId,
        IReadOnlyList<WorkspacePollVote> newVotes,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Removes all votes from <paramref name="pollId"/> in <paramref name="workspaceId"/>.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="pollId">The poll identifier.</param>
    /// <param name="updatedAtUtc">The UTC update timestamp.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The updated poll snapshot, or <see langword="null"/> if not found.</returns>
    ValueTask<WorkspacePoll?> ResetVotesAsync(
        Guid workspaceId,
        Guid pollId,
        DateTimeOffset updatedAtUtc,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Permanently deletes a poll, its options, and its votes.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="pollId">The poll identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns><see langword="true"/> if the poll existed and was deleted; otherwise, <see langword="false"/>.</returns>
    ValueTask<bool> DeletePollAsync(
        Guid workspaceId,
        Guid pollId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Retrieves all <see cref="EngagementInstanceStatus.Open"/> polls with active auto-close deadlines
    /// that have either expired at <paramref name="utcNow"/> or need a close warning.
    /// </summary>
    /// <param name="utcNow">The current UTC timestamp.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>Matching open polls with configured <see cref="WorkspacePoll.ClosesAtUtc"/>.</returns>
    ValueTask<IReadOnlyList<WorkspacePoll>> GetOpenPollsWithDueTimersAsync(
        DateTimeOffset utcNow,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Checks whether the specified viewer currently holds at least one vote in any
    /// <see cref="EngagementInstanceStatus.Open"/> or <see cref="EngagementInstanceStatus.Locked"/> poll in <paramref name="workspaceId"/>.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="viewerProfileId">The canonical viewer profile identifier, or <see cref="Guid.Empty"/> if unavailable.</param>
    /// <param name="platformId">Optional normalized platform identifier.</param>
    /// <param name="platformUserId">Optional normalized platform-specific user identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns><see langword="true"/> if an active vote exists; otherwise, <see langword="false"/>.</returns>
    ValueTask<bool> HasActiveVoteAsync(
        Guid workspaceId,
        Guid viewerProfileId,
        string? platformId = null,
        string? platformUserId = null,
        CancellationToken cancellationToken = default);
}
