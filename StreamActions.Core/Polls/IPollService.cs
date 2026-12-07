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

namespace StreamActions.Core.Polls;

/// <summary>
/// Manages bot-managed multi-instance polls, lifecycle state transitions, custom voting command validation,
/// cross-platform voting, results visibility, and zero-write cloning.
/// </summary>
public interface IPollService
{
    /// <summary>
    /// Retrieves a poll by identifier.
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
    /// Retrieves a poll by its workspace-scoped slug.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="slug">The poll slug.</param>
    /// <param name="includeDetails">Whether to populate <see cref="WorkspacePoll.Options"/> and <see cref="WorkspacePoll.Votes"/>.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The matching <see cref="WorkspacePoll"/>, or <see langword="null"/> if not found.</returns>
    ValueTask<WorkspacePoll?> GetBySlugAsync(
        Guid workspaceId,
        string slug,
        bool includeDetails = true,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Retrieves the active primary poll for <paramref name="workspaceId"/>, if one exists.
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
    /// Lists all polls for <paramref name="workspaceId"/>.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="includeClosed">Whether to include closed polls.</param>
    /// <param name="includeDetails">Whether to populate options and votes.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The matching polls.</returns>
    ValueTask<IReadOnlyList<WorkspacePoll>> ListByWorkspaceAsync(
        Guid workspaceId,
        bool includeClosed = true,
        bool includeDetails = true,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Creates a new poll in the <c>Draft</c> state with unique slug generation and command collision validation.
    /// </summary>
    /// <param name="draft">The draft poll configuration.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The newly created <see cref="WorkspacePoll"/>.</returns>
    ValueTask<WorkspacePoll> CreateDraftAsync(
        PollDraft draft,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Updates configuration and options on an existing non-closed poll.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="pollId">The poll identifier.</param>
    /// <param name="update">The updated configuration.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The updated <see cref="WorkspacePoll"/>.</returns>
    ValueTask<WorkspacePoll> UpdateAsync(
        Guid workspaceId,
        Guid pollId,
        PollDraft update,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Transitions a <c>Draft</c> or <c>Locked</c> poll to <c>Open</c>, enforcing concurrency limits,
    /// custom command collision checks, bare-chat voting restrictions, and auto-close countdown initialization/resumption.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="pollId">The poll identifier.</param>
    /// <param name="setAsPrimary">Optional override controlling whether this poll becomes the active primary poll.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The opened <see cref="WorkspacePoll"/>.</returns>
    ValueTask<WorkspacePoll> OpenAsync(
        Guid workspaceId,
        Guid pollId,
        bool? setAsPrimary = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Transitions an <c>Open</c> poll to <c>Locked</c> and pauses any active <c>ClosesAtUtc</c> countdown.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="pollId">The poll identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The locked <see cref="WorkspacePoll"/>.</returns>
    ValueTask<WorkspacePoll> LockAsync(
        Guid workspaceId,
        Guid pollId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Transitions a <c>Locked</c> poll back to <c>Open</c> and resumes any paused auto-close countdown.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="pollId">The poll identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The unlocked <see cref="WorkspacePoll"/>.</returns>
    ValueTask<WorkspacePoll> UnlockAsync(
        Guid workspaceId,
        Guid pollId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Permanently closes an <c>Open</c> or <c>Locked</c> poll, clearing primary status and auto-close timers.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="pollId">The poll identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The closed <see cref="WorkspacePoll"/>.</returns>
    ValueTask<WorkspacePoll> CloseAsync(
        Guid workspaceId,
        Guid pollId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Atomically promotes an active (<c>Open</c> or <c>Locked</c>) poll to primary within <paramref name="workspaceId"/>.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="pollId">The poll identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The promoted <see cref="WorkspacePoll"/>.</returns>
    ValueTask<WorkspacePoll> SetPrimaryAsync(
        Guid workspaceId,
        Guid pollId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Clears all cast votes on <paramref name="pollId"/> without deleting the poll or its options.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="pollId">The poll identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The updated <see cref="WorkspacePoll"/>.</returns>
    ValueTask<WorkspacePoll> ResetVotesAsync(
        Guid workspaceId,
        Guid pollId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Permanently deletes <paramref name="pollId"/> and all associated options and votes.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="pollId">The poll identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns><see langword="true"/> if the poll existed and was deleted; otherwise, <see langword="false"/>.</returns>
    ValueTask<bool> DeleteAsync(
        Guid workspaceId,
        Guid pollId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Builds an unsaved <see cref="PollDraft"/> DTO cloned from an existing poll with options, rules, custom command,
    /// timers, and display settings copied, votes and active countdown timestamps cleared, and a <c>" (Copy)"</c> title / unique <c>"-copy"</c> slug,
    /// performing zero database writes.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="sourcePollId">The source poll identifier to clone.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>An unsaved <see cref="PollDraft"/> DTO ready for review and editing.</returns>
    ValueTask<PollDraft> BuildCloneDraftAsync(
        Guid workspaceId,
        Guid sourcePollId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Casts or updates a viewer's vote using explicit option identifiers (such as Public Viewer Portal buttons).
    /// </summary>
    /// <param name="request">The option-ID vote request.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="PollVoteResult"/> describing the outcome.</returns>
    ValueTask<PollVoteResult> CastVoteByOptionIdsAsync(
        PollVoteByOptionIdsRequest request,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Casts or updates a viewer's vote from text input (such as <c>!vote</c>, a custom voting command, or bare chat).
    /// </summary>
    /// <param name="request">The text-input vote request.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="PollVoteResult"/> describing the outcome.</returns>
    ValueTask<PollVoteResult> CastVoteFromInputAsync(
        PollVoteFromInputRequest request,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Computes per-option counts, percentages, and total votes/voters for <paramref name="pollId"/>,
    /// honoring <see cref="WorkspacePoll.ResultsVisibility"/> for viewer queries while returning full breakdowns
    /// when <paramref name="includeHiddenResults"/> is <see langword="true"/>.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="pollId">The poll identifier.</param>
    /// <param name="includeHiddenResults"><see langword="true"/> for moderators and overlays to always include tallies; <see langword="false"/> for viewer visibility enforcement.</param>
    /// <param name="viewerProfileId">Optional viewer profile identifier used when evaluating <see cref="PollResultsVisibility.AfterVoting"/>.</param>
    /// <param name="platformId">Optional viewer platform identifier used when evaluating <see cref="PollResultsVisibility.AfterVoting"/>.</param>
    /// <param name="platformUserId">Optional viewer platform user identifier used when evaluating <see cref="PollResultsVisibility.AfterVoting"/>.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The computed <see cref="PollResultsSnapshot"/>, or <see langword="null"/> if the poll was not found.</returns>
    ValueTask<PollResultsSnapshot?> GetPollResultsAsync(
        Guid workspaceId,
        Guid pollId,
        bool includeHiddenResults = false,
        Guid? viewerProfileId = null,
        string? platformId = null,
        string? platformUserId = null,
        CancellationToken cancellationToken = default);
}
