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

namespace StreamActions.Core.Raffles;

/// <summary>
/// Manages multi-instance raffles and ticket giveaways, lifecycle transitions, Lock/Unlock timer pausing,
/// weighted ticket entry calculation, point refunds on pre-draw cancellation, random draws with repeat-winner
/// cooldowns and redraw removal, and zero-write cloning.
/// </summary>
public interface IRaffleService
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
    /// Retrieves a raffle by its workspace-scoped slug.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="slug">The raffle slug.</param>
    /// <param name="includeDetails">Whether to populate <see cref="WorkspaceRaffle.Entries"/> and <see cref="WorkspaceRaffle.Winners"/>.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The matching <see cref="WorkspaceRaffle"/>, or <see langword="null"/> if not found.</returns>
    ValueTask<WorkspaceRaffle?> GetBySlugAsync(
        Guid workspaceId,
        string slug,
        bool includeDetails = true,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Retrieves the active primary raffle for <paramref name="workspaceId"/>, if one exists.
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
    /// Lists all raffles for <paramref name="workspaceId"/>.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="includeClosed">Whether to include closed raffles.</param>
    /// <param name="includeDetails">Whether to populate entries and winners.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The matching raffles.</returns>
    ValueTask<IReadOnlyList<WorkspaceRaffle>> ListByWorkspaceAsync(
        Guid workspaceId,
        bool includeClosed = true,
        bool includeDetails = true,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Creates a new raffle in the <c>Draft</c> state with unique slug generation.
    /// </summary>
    /// <param name="draft">The draft raffle configuration.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The newly created <see cref="WorkspaceRaffle"/>.</returns>
    ValueTask<WorkspaceRaffle> CreateDraftAsync(
        RaffleDraft draft,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Updates configuration on an existing non-closed raffle.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="raffleId">The raffle identifier.</param>
    /// <param name="update">The updated configuration.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The updated <see cref="WorkspaceRaffle"/>.</returns>
    ValueTask<WorkspaceRaffle> UpdateAsync(
        Guid workspaceId,
        Guid raffleId,
        RaffleDraft update,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Transitions a <c>Draft</c> or <c>Locked</c> raffle to <c>Open</c>, enforcing concurrency limits
    /// and auto-close countdown initialization/resumption.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="raffleId">The raffle identifier.</param>
    /// <param name="setAsPrimary">Optional override controlling whether this raffle becomes the active primary raffle.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The opened <see cref="WorkspaceRaffle"/>.</returns>
    ValueTask<WorkspaceRaffle> OpenAsync(
        Guid workspaceId,
        Guid raffleId,
        bool? setAsPrimary = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Transitions an <c>Open</c> raffle to <c>Locked</c> and pauses any active <c>ClosesAtUtc</c> countdown.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="raffleId">The raffle identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The locked <see cref="WorkspaceRaffle"/>.</returns>
    ValueTask<WorkspaceRaffle> LockAsync(
        Guid workspaceId,
        Guid raffleId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Transitions a <c>Locked</c> raffle back to <c>Open</c> and resumes any paused auto-close countdown.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="raffleId">The raffle identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The unlocked <see cref="WorkspaceRaffle"/>.</returns>
    ValueTask<WorkspaceRaffle> UnlockAsync(
        Guid workspaceId,
        Guid raffleId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Permanently closes an <c>Open</c> or <c>Locked</c> raffle, clearing primary status and auto-close timers.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="raffleId">The raffle identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The closed <see cref="WorkspaceRaffle"/>.</returns>
    ValueTask<WorkspaceRaffle> CloseAsync(
        Guid workspaceId,
        Guid raffleId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Cancels a non-closed raffle, clears active pool entries, and when <see cref="WorkspaceRaffle.RefundOnCancelBeforeDraw"/> is enabled
    /// with zero drawn winners, atomically refunds <see cref="WorkspaceRaffleEntry.PointsPaid"/> to every unrefunded entrant's canonical profile.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="raffleId">The raffle identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="RaffleCancelResult"/> summarizing cleared entries and refunded points.</returns>
    ValueTask<RaffleCancelResult> CancelAndClearAsync(
        Guid workspaceId,
        Guid raffleId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Atomically promotes an active (<c>Open</c> or <c>Locked</c>) raffle to primary within <paramref name="workspaceId"/>.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="raffleId">The raffle identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The promoted <see cref="WorkspaceRaffle"/>.</returns>
    ValueTask<WorkspaceRaffle> SetPrimaryAsync(
        Guid workspaceId,
        Guid raffleId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Permanently deletes <paramref name="raffleId"/> and all associated entries and winners.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="raffleId">The raffle identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns><see langword="true"/> if the raffle existed and was deleted; otherwise, <see langword="false"/>.</returns>
    ValueTask<bool> DeleteAsync(
        Guid workspaceId,
        Guid raffleId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Builds an unsaved <see cref="RaffleDraft"/> DTO cloned from an existing raffle with all settings,
    /// eligibility rules, weight rules, cooldowns, redraw, and timer config copied, entries/winners/timers cleared,
    /// and a <c>" (Copy)"</c> title / unique <c>"-copy"</c> slug, performing zero database writes.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="sourceRaffleId">The source raffle identifier to clone.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>An unsaved <see cref="RaffleDraft"/> DTO ready for review and editing.</returns>
    ValueTask<RaffleDraft> BuildCloneDraftAsync(
        Guid workspaceId,
        Guid sourceRaffleId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Enters a viewer into an open raffle, enforcing eligibility, entry limits, point cost for purchased entries,
    /// and zero-cost bonus ticket calculation using <see cref="WorkspaceRaffle.WeightStackingMode"/> clamped by <see cref="WorkspaceRaffle.MaxTotalTicketsPerViewer"/>.
    /// </summary>
    /// <param name="request">The raffle entry request.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="RaffleEnterResult"/> describing the outcome.</returns>
    ValueTask<RaffleEnterResult> EnterAsync(
        RaffleEnterRequest request,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Draws a weighted uniform random winner from eligible pool entries on an <c>Open</c> or <c>Locked</c> raffle,
    /// enforcing cross-raffle repeat-winner cooldowns, optional pool removal on redraw, Live Winner Chat Catch activation,
    /// and <see cref="IEventBus"/> event publication.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="raffleId">The raffle identifier.</param>
    /// <param name="isReroll">Whether this draw is a reroll.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="RaffleDrawResult"/> describing the outcome.</returns>
    ValueTask<RaffleDrawResult> DrawWinnerAsync(
        Guid workspaceId,
        Guid raffleId,
        bool isReroll = false,
        CancellationToken cancellationToken = default);
}

