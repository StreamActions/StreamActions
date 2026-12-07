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

namespace StreamActions.Core.Raffles;

/// <summary>
/// Provides persistence operations for <see cref="WorkspaceRaffle"/>, <see cref="WorkspaceRaffleEntry"/>, and <see cref="WorkspaceRaffleWinner"/> records.
/// </summary>
public interface IRaffleStore
{
    /// <summary>
    /// Retrieves a raffle by identifier.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="raffleId">The raffle identifier.</param>
    /// <param name="includeDetails">Whether to populate <see cref="WorkspaceRaffle.Entries"/> and <see cref="WorkspaceRaffle.Winners"/>.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The matching <see cref="WorkspaceRaffle"/>, or <see langword="null"/> if not found.</returns>
    ValueTask<WorkspaceRaffle?> GetByIdAsync(
        Guid workspaceId,
        Guid raffleId,
        bool includeDetails = true,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Retrieves a raffle by its workspace-unique normalized slug.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="slug">The normalized raffle slug.</param>
    /// <param name="includeDetails">Whether to populate <see cref="WorkspaceRaffle.Entries"/> and <see cref="WorkspaceRaffle.Winners"/>.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The matching <see cref="WorkspaceRaffle"/>, or <see langword="null"/> if not found.</returns>
    ValueTask<WorkspaceRaffle?> GetBySlugAsync(
        Guid workspaceId,
        string slug,
        bool includeDetails = true,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Retrieves the currently active (<see cref="EngagementInstanceStatus.Open"/> or <see cref="EngagementInstanceStatus.Locked"/>)
    /// primary raffle (<see cref="WorkspaceRaffle.IsPrimary"/> = <see langword="true"/>) for <paramref name="workspaceId"/>.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="includeDetails">Whether to populate <see cref="WorkspaceRaffle.Entries"/> and <see cref="WorkspaceRaffle.Winners"/>.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The active primary raffle, or <see langword="null"/> if none is active primary.</returns>
    ValueTask<WorkspaceRaffle?> GetPrimaryActiveAsync(
        Guid workspaceId,
        bool includeDetails = true,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Lists all raffles in <paramref name="workspaceId"/>.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="includeClosed">Whether to include <see cref="EngagementInstanceStatus.Closed"/> raffles.</param>
    /// <param name="includeDetails">Whether to populate <see cref="WorkspaceRaffle.Entries"/> and <see cref="WorkspaceRaffle.Winners"/>.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>All matching workspace raffles.</returns>
    ValueTask<IReadOnlyList<WorkspaceRaffle>> ListByWorkspaceAsync(
        Guid workspaceId,
        bool includeClosed = true,
        bool includeDetails = true,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Retrieves all existing raffle slugs in <paramref name="workspaceId"/> for unique slug generation.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A read-only list of existing slugs.</returns>
    ValueTask<IReadOnlyList<string>> GetExistingSlugsAsync(
        Guid workspaceId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Counts the number of concurrently active (<see cref="EngagementInstanceStatus.Open"/> or <see cref="EngagementInstanceStatus.Locked"/>)
    /// raffles in <paramref name="workspaceId"/>.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The count of active raffles.</returns>
    ValueTask<int> CountActiveAsync(
        Guid workspaceId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Inserts or updates a <see cref="WorkspaceRaffle"/>, enforcing at most one active primary raffle per workspace.
    /// </summary>
    /// <param name="raffle">The raffle entity to persist.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The persisted <see cref="WorkspaceRaffle"/> snapshot.</returns>
    ValueTask<WorkspaceRaffle> UpsertRaffleAsync(
        WorkspaceRaffle raffle,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Atomically promotes <paramref name="raffleId"/> to <see cref="WorkspaceRaffle.IsPrimary"/> while demoting any other active primary raffle in <paramref name="workspaceId"/>.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="raffleId">The target active raffle identifier.</param>
    /// <param name="updatedAtUtc">The UTC update timestamp.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The updated primary raffle, or <see langword="null"/> if not found.</returns>
    ValueTask<WorkspaceRaffle?> SetPrimaryAsync(
        Guid workspaceId,
        Guid raffleId,
        DateTimeOffset updatedAtUtc,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Atomically inserts or updates a <see cref="WorkspaceRaffleEntry"/> keyed by <c>(RaffleId, ViewerProfileId)</c>.
    /// </summary>
    /// <param name="entry">The entry entity to insert or update.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The persisted <see cref="WorkspaceRaffleEntry"/> snapshot.</returns>
    ValueTask<WorkspaceRaffleEntry> UpsertEntryAsync(
        WorkspaceRaffleEntry entry,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Updates one or more existing <see cref="WorkspaceRaffleEntry"/> rows inside a single transaction.
    /// </summary>
    /// <param name="entries">The entries to update.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous operation.</returns>
    ValueTask UpdateEntriesAsync(
        IReadOnlyList<WorkspaceRaffleEntry> entries,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Atomically inserts a <see cref="WorkspaceRaffleWinner"/> and optionally marks the winning entry as removed from the draw pool.
    /// </summary>
    /// <param name="winner">The winner entity to insert.</param>
    /// <param name="removeEntryIdFromPool">Optional entry identifier whose <see cref="WorkspaceRaffleEntry.IsRemovedFromPool"/> should be set to <see langword="true"/>.</param>
    /// <param name="updatedAtUtc">Optional UTC timestamp applied when updating the entry.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The persisted <see cref="WorkspaceRaffleWinner"/> snapshot.</returns>
    ValueTask<WorkspaceRaffleWinner> AddWinnerAsync(
        WorkspaceRaffleWinner winner,
        Guid? removeEntryIdFromPool = null,
        DateTimeOffset? updatedAtUtc = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Lists all <see cref="WorkspaceRaffleWinner"/> records for <paramref name="workspaceId"/> ordered by <see cref="WorkspaceRaffleWinner.DrawnAtUtc"/> descending.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>All workspace winner records ordered newest-first.</returns>
    ValueTask<IReadOnlyList<WorkspaceRaffleWinner>> ListWinnersByWorkspaceAsync(
        Guid workspaceId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Retrieves active, un-expired Live Winner Chat Catch watches for <paramref name="viewerProfileId"/> in <paramref name="workspaceId"/> as of <paramref name="utcNow"/>.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="viewerProfileId">The canonical viewer profile identifier.</param>
    /// <param name="utcNow">The current UTC timestamp.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>Matching active winner records ordered newest-first.</returns>
    ValueTask<IReadOnlyList<WorkspaceRaffleWinner>> GetActiveWinnerWatchesAsync(
        Guid workspaceId,
        Guid viewerProfileId,
        DateTimeOffset utcNow,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Atomically records first-message claim metadata on <paramref name="winnerId"/> if not already claimed.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="winnerId">The winner record identifier.</param>
    /// <param name="claimedAtUtc">The UTC timestamp of the claiming chat message.</param>
    /// <param name="claimedPlatformId">The normalized platform identifier where the claim originated.</param>
    /// <param name="claimedMessage">The claiming chat message text.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A tuple indicating whether claim metadata was newly written and the resulting winner snapshot.</returns>
    ValueTask<(bool Updated, WorkspaceRaffleWinner? Winner)> RecordWinnerClaimAsync(
        Guid workspaceId,
        Guid winnerId,
        DateTimeOffset claimedAtUtc,
        string claimedPlatformId,
        string claimedMessage,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Permanently deletes a raffle, its entries, and its winners.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="raffleId">The raffle identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns><see langword="true"/> if the raffle existed and was deleted; otherwise, <see langword="false"/>.</returns>
    ValueTask<bool> DeleteRaffleAsync(
        Guid workspaceId,
        Guid raffleId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Retrieves all <see cref="EngagementInstanceStatus.Open"/> raffles with active auto-close deadlines
    /// that have either expired at <paramref name="utcNow"/> or need a close warning.
    /// </summary>
    /// <param name="utcNow">The current UTC timestamp.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>Matching open raffles with configured <see cref="WorkspaceRaffle.ClosesAtUtc"/>.</returns>
    ValueTask<IReadOnlyList<WorkspaceRaffle>> GetOpenRafflesWithDueTimersAsync(
        DateTimeOffset utcNow,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Checks whether the specified viewer currently holds an entry in any
    /// <see cref="EngagementInstanceStatus.Open"/> or <see cref="EngagementInstanceStatus.Locked"/> raffle in <paramref name="workspaceId"/>.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="viewerProfileId">The canonical viewer profile identifier, or <see cref="Guid.Empty"/> if unavailable.</param>
    /// <param name="platformId">Optional normalized platform identifier.</param>
    /// <param name="platformUserId">Optional normalized platform-specific user identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns><see langword="true"/> if an active raffle entry exists; otherwise, <see langword="false"/>.</returns>
    ValueTask<bool> HasActiveEntryAsync(
        Guid workspaceId,
        Guid viewerProfileId,
        string? platformId = null,
        string? platformUserId = null,
        CancellationToken cancellationToken = default);
}

