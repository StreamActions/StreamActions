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
/// Manages multi-instance viewer queues, lifecycle transitions, Lock/Unlock timer pauses,
/// unsaved-Draft cloning, eligibility evaluation, point charges/refunds, FIFO picking, and clearing.
/// </summary>
public interface IViewerQueueService
{
    /// <summary>
    /// Retrieves a queue by identifier.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="queueId">The queue identifier.</param>
    /// <param name="includeEntries">Whether to include entries.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The queue, or <see langword="null"/> if not found.</returns>
    ValueTask<WorkspaceViewerQueue?> GetByIdAsync(
        Guid workspaceId,
        Guid queueId,
        bool includeEntries = true,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Retrieves a queue by slug.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="slug">The normalized queue slug.</param>
    /// <param name="includeEntries">Whether to include entries.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The queue, or <see langword="null"/> if not found.</returns>
    ValueTask<WorkspaceViewerQueue?> GetBySlugAsync(
        Guid workspaceId,
        string slug,
        bool includeEntries = true,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Retrieves the active (<c>Open</c> or <c>Locked</c>) primary queue for <paramref name="workspaceId"/>.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="includeEntries">Whether to include entries.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The active primary queue, or <see langword="null"/> if none exists.</returns>
    ValueTask<WorkspaceViewerQueue?> GetPrimaryActiveAsync(
        Guid workspaceId,
        bool includeEntries = true,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Lists all viewer queues in <paramref name="workspaceId"/>.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="includeClosed">Whether to include closed queues.</param>
    /// <param name="includeEntries">Whether to include entries.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A read-only list of workspace queues.</returns>
    ValueTask<IReadOnlyList<WorkspaceViewerQueue>> ListByWorkspaceAsync(
        Guid workspaceId,
        bool includeClosed = true,
        bool includeEntries = true,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Creates and persists a new <see cref="EngagementInstanceStatus.Draft"/> viewer queue.
    /// </summary>
    /// <param name="draft">The draft specification.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The persisted <see cref="WorkspaceViewerQueue"/>.</returns>
    ValueTask<WorkspaceViewerQueue> CreateDraftAsync(
        ViewerQueueDraft draft,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Updates configuration and rules on an existing non-closed queue.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="queueId">The queue identifier.</param>
    /// <param name="update">The updated queue properties.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The updated <see cref="WorkspaceViewerQueue"/>.</returns>
    ValueTask<WorkspaceViewerQueue> UpdateAsync(
        Guid workspaceId,
        Guid queueId,
        ViewerQueueDraft update,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Opens a <see cref="EngagementInstanceStatus.Draft"/> (or unlocks a <see cref="EngagementInstanceStatus.Locked"/>) queue,
    /// enforcing <see cref="WorkspaceEngagementSettings.MaxActiveQueues"/> when transitioning from Draft.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="queueId">The queue identifier.</param>
    /// <param name="setAsPrimary">Optional primary override; when <see langword="null"/>, promotes to primary if no active primary exists.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The opened <see cref="WorkspaceViewerQueue"/>.</returns>
    ValueTask<WorkspaceViewerQueue> OpenAsync(
        Guid workspaceId,
        Guid queueId,
        bool? setAsPrimary = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Locks an <see cref="EngagementInstanceStatus.Open"/> queue and pauses any active <see cref="WorkspaceViewerQueue.ClosesAtUtc"/> countdown.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="queueId">The queue identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The locked <see cref="WorkspaceViewerQueue"/>.</returns>
    ValueTask<WorkspaceViewerQueue> LockAsync(
        Guid workspaceId,
        Guid queueId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Unlocks a <see cref="EngagementInstanceStatus.Locked"/> queue and resumes any paused auto-close countdown.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="queueId">The queue identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The reopened <see cref="WorkspaceViewerQueue"/>.</returns>
    ValueTask<WorkspaceViewerQueue> UnlockAsync(
        Guid workspaceId,
        Guid queueId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Permanently closes an <see cref="EngagementInstanceStatus.Open"/> or <see cref="EngagementInstanceStatus.Locked"/> queue,
    /// canceling remaining waiting entries and optionally refunding waiting entrants.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="queueId">The queue identifier.</param>
    /// <param name="refundWaiting">Optional refund override; defaults to <see cref="WorkspaceViewerQueue.RefundOnCancel"/>.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The closed <see cref="WorkspaceViewerQueue"/>.</returns>
    ValueTask<WorkspaceViewerQueue> CloseAsync(
        Guid workspaceId,
        Guid queueId,
        bool? refundWaiting = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Promotes an active (<c>Open</c> or <c>Locked</c>) queue to <see cref="WorkspaceViewerQueue.IsPrimary"/>.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="queueId">The queue identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The updated primary <see cref="WorkspaceViewerQueue"/>.</returns>
    ValueTask<WorkspaceViewerQueue> SetPrimaryAsync(
        Guid workspaceId,
        Guid queueId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Builds an unsaved <see cref="EngagementInstanceStatus.Draft"/> clone DTO from an existing queue
    /// with copied settings/rules/category binding, cleared entries/timers, suffixed title <c>" (Copy)"</c>,
    /// and unique slug <c>"-copy"</c>, performing zero database writes.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="sourceQueueId">The source queue identifier to clone.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>An unsaved <see cref="ViewerQueueDraft"/> ready for review/editing prior to saving.</returns>
    ValueTask<ViewerQueueDraft> BuildCloneDraftAsync(
        Guid workspaceId,
        Guid sourceQueueId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Attempts to enqueue a viewer into an <see cref="EngagementInstanceStatus.Open"/> queue after enforcing
    /// eligibility rules, canonical duplicate prevention, <see cref="WorkspaceViewerQueue.MaxSize"/>, and point deduction.
    /// </summary>
    /// <param name="request">The viewer join request.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ViewerQueueJoinResult"/> describing the outcome.</returns>
    ValueTask<ViewerQueueJoinResult> JoinAsync(
        ViewerQueueJoinRequest request,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Removes a viewer's <see cref="ViewerQueueEntryStatus.Waiting"/> entry from a queue,
    /// refunding points when <see cref="WorkspaceViewerQueue.RefundOnLeave"/> is enabled and points have not already been refunded.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="queueId">The queue identifier.</param>
    /// <param name="platformId">The viewer's platform identifier.</param>
    /// <param name="platformUserId">The viewer's platform-specific user identifier.</param>
    /// <param name="viewerProfileId">Optional canonical viewer profile identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ViewerQueueLeaveResult"/> describing the outcome.</returns>
    ValueTask<ViewerQueueLeaveResult> LeaveAsync(
        Guid workspaceId,
        Guid queueId,
        string platformId,
        string platformUserId,
        Guid? viewerProfileId = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Picks up to <paramref name="count"/> <see cref="ViewerQueueEntryStatus.Waiting"/> entrants in FIFO <see cref="WorkspaceViewerQueueEntry.Position"/> order
    /// from an <see cref="EngagementInstanceStatus.Open"/> or <see cref="EngagementInstanceStatus.Locked"/> queue.
    /// Picked entrants are never refunded.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="queueId">The queue identifier.</param>
    /// <param name="count">The maximum number of waiting entrants to pick (minimum 1).</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ViewerQueuePickResult"/> containing the picked entries.</returns>
    ValueTask<ViewerQueuePickResult> PickNextAsync(
        Guid workspaceId,
        Guid queueId,
        int count = 1,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Cancels all <see cref="ViewerQueueEntryStatus.Waiting"/> entrants in a queue, optionally refunding points
    /// while leaving already <see cref="ViewerQueueEntryStatus.Picked"/> entrants unrefunded.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="queueId">The queue identifier.</param>
    /// <param name="refundWaiting">Optional refund override; defaults to <see cref="WorkspaceViewerQueue.RefundOnCancel"/>.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ViewerQueueClearResult"/> summarizing canceled entries and refunds.</returns>
    ValueTask<ViewerQueueClearResult> ClearAsync(
        Guid workspaceId,
        Guid queueId,
        bool? refundWaiting = null,
        CancellationToken cancellationToken = default);
}
