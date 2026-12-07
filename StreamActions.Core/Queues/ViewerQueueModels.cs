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
/// Defines the lifecycle states for an individual <see cref="WorkspaceViewerQueueEntry"/>.
/// </summary>
public enum ViewerQueueEntryStatus
{
    /// <summary>
    /// The entrant is actively waiting in the queue in FIFO order.
    /// </summary>
    Waiting = 0,

    /// <summary>
    /// The entrant was picked by the streamer or a moderator.
    /// </summary>
    Picked = 1,

    /// <summary>
    /// The entrant left the queue voluntarily.
    /// </summary>
    Left = 2,

    /// <summary>
    /// The entrant was individually removed by a moderator.
    /// </summary>
    Removed = 3,

    /// <summary>
    /// The entrant's waiting entry was canceled because the queue was cleared or closed.
    /// </summary>
    Canceled = 4,
}

/// <summary>
/// Represents an editable or unsaved-Draft viewer queue payload used for creation, editing, and zero-write cloning.
/// </summary>
/// <param name="WorkspaceId">The parent workspace identifier.</param>
/// <param name="Title">The human-readable queue title.</param>
/// <param name="Slug">Optional requested slug; derived from <paramref name="Title"/> when blank.</param>
/// <param name="IsPrimary">Whether the queue is marked primary.</param>
/// <param name="Status">The lifecycle status (always <see cref="EngagementInstanceStatus.Draft"/> for unsaved clone drafts).</param>
/// <param name="EligibilityRules">The parsed eligibility rules for joining this queue.</param>
/// <param name="MaxSize">Optional maximum number of waiting entrants.</param>
/// <param name="EntryCostPoints">Optional canonical loyalty point cost per entry.</param>
/// <param name="RefundOnLeave">Whether waiting entrants receive a refund when leaving voluntarily.</param>
/// <param name="RefundOnCancel">Whether waiting entrants receive a refund when cleared or closed.</param>
/// <param name="BoundGameCategory">Optional bound game or category display name.</param>
/// <param name="BoundPlatformCategoryId">Optional bound platform category identifier.</param>
/// <param name="AutoActivateOnCategoryMatch">Whether to open automatically when the stream matches the bound category.</param>
/// <param name="PromoteToPrimaryOnAutoActivate">Whether auto-activation also promotes this queue to primary.</param>
/// <param name="AutoCloseDurationSeconds">Optional auto-close countdown duration in seconds.</param>
/// <param name="WarningBeforeCloseSeconds">Optional warning lead time in seconds prior to auto-close.</param>
/// <param name="AnnounceOnAutoClose">Whether to announce automatic closure in chat.</param>
/// <param name="ClosesAtUtc">Optional UTC auto-close timestamp (<see langword="null"/> for unsaved clone drafts).</param>
/// <param name="PausedRemainingSeconds">Optional paused remaining seconds (<see langword="null"/> for unsaved clone drafts).</param>
/// <param name="CloseWarningSentAtUtc">Optional UTC close warning sent timestamp (<see langword="null"/> for unsaved clone drafts).</param>
/// <param name="Entries">Optional entries list (always empty for unsaved clone drafts).</param>
public sealed record ViewerQueueDraft(
    Guid WorkspaceId,
    string Title,
    string Slug = "",
    bool IsPrimary = false,
    EngagementInstanceStatus Status = EngagementInstanceStatus.Draft,
    EngagementEligibilityRules? EligibilityRules = null,
    int? MaxSize = null,
    long EntryCostPoints = 0,
    bool RefundOnLeave = false,
    bool RefundOnCancel = false,
    string? BoundGameCategory = null,
    string? BoundPlatformCategoryId = null,
    bool AutoActivateOnCategoryMatch = false,
    bool PromoteToPrimaryOnAutoActivate = false,
    int? AutoCloseDurationSeconds = null,
    int? WarningBeforeCloseSeconds = null,
    bool AnnounceOnAutoClose = false,
    DateTimeOffset? ClosesAtUtc = null,
    int? PausedRemainingSeconds = null,
    DateTimeOffset? CloseWarningSentAtUtc = null,
    IReadOnlyList<WorkspaceViewerQueueEntry>? Entries = null);

/// <summary>
/// Input parameters for a viewer joining a <see cref="WorkspaceViewerQueue"/>.
/// </summary>
/// <param name="WorkspaceId">The workspace identifier.</param>
/// <param name="QueueId">The target viewer queue identifier.</param>
/// <param name="PlatformId">The originating platform identifier.</param>
/// <param name="PlatformUserId">The originating platform user identifier.</param>
/// <param name="DisplayName">The viewer's display name.</param>
/// <param name="Note">Optional note or in-game tag supplied by the viewer.</param>
/// <param name="IsNonChatChannel">Whether the join originated outside chat (such as the Public Viewer Portal).</param>
/// <param name="ViewerProfileId">Optional pre-resolved canonical viewer profile identifier.</param>
/// <param name="Designations">Runtime platform designations observed for the viewer.</param>
/// <param name="SubscriptionTier">Optional runtime subscription tier observed for the viewer.</param>
/// <param name="DiscordRoleIds">Optional runtime Discord role identifiers held by the viewer.</param>
public sealed record ViewerQueueJoinRequest(
    Guid WorkspaceId,
    Guid QueueId,
    string PlatformId,
    string PlatformUserId,
    string DisplayName,
    string? Note = null,
    bool IsNonChatChannel = false,
    Guid? ViewerProfileId = null,
    PlatformUserDesignations Designations = PlatformUserDesignations.None,
    int? SubscriptionTier = null,
    IReadOnlyCollection<string>? DiscordRoleIds = null);

/// <summary>
/// Outcome of attempting to join a viewer queue.
/// </summary>
/// <param name="Succeeded">Whether the viewer successfully joined the queue.</param>
/// <param name="FailureReason">Normalized machine-readable failure code when <paramref name="Succeeded"/> is <see langword="false"/>.</param>
/// <param name="Entry">The created <see cref="WorkspaceViewerQueueEntry"/> when succeeded.</param>
/// <param name="Queue">The target queue snapshot.</param>
public sealed record ViewerQueueJoinResult(
    bool Succeeded,
    string? FailureReason = null,
    WorkspaceViewerQueueEntry? Entry = null,
    WorkspaceViewerQueue? Queue = null);

/// <summary>
/// Outcome of a viewer leaving a viewer queue.
/// </summary>
/// <param name="Succeeded">Whether a waiting entry was found and marked <see cref="ViewerQueueEntryStatus.Left"/>.</param>
/// <param name="FailureReason">Normalized failure code when <paramref name="Succeeded"/> is <see langword="false"/>.</param>
/// <param name="Entry">The updated queue entry when succeeded.</param>
/// <param name="PointsRefunded">Whether points paid on entry were refunded upon leaving.</param>
/// <param name="RefundedAmount">The number of points refunded.</param>
public sealed record ViewerQueueLeaveResult(
    bool Succeeded,
    string? FailureReason = null,
    WorkspaceViewerQueueEntry? Entry = null,
    bool PointsRefunded = false,
    long RefundedAmount = 0);

/// <summary>
/// Outcome of picking the next <c>N</c> waiting viewers from a queue.
/// </summary>
/// <param name="Succeeded">Whether the queue was in a pickable state (<c>Open</c> or <c>Locked</c>).</param>
/// <param name="FailureReason">Normalized failure code when <paramref name="Succeeded"/> is <see langword="false"/>.</param>
/// <param name="PickedEntries">The entries transitioned to <see cref="ViewerQueueEntryStatus.Picked"/> in FIFO order.</param>
/// <param name="Queue">The updated queue snapshot.</param>
public sealed record ViewerQueuePickResult(
    bool Succeeded,
    string? FailureReason = null,
    IReadOnlyList<WorkspaceViewerQueueEntry>? PickedEntries = null,
    WorkspaceViewerQueue? Queue = null)
{
    /// <summary>
    /// Gets the non-null list of entries picked during the operation.
    /// </summary>
    public IReadOnlyList<WorkspaceViewerQueueEntry> Picked { get; } = PickedEntries ?? [];
}

/// <summary>
/// Outcome of clearing waiting entrants from a viewer queue.
/// </summary>
/// <param name="Succeeded">Whether the queue existed and was cleared.</param>
/// <param name="CanceledCount">The number of waiting entries marked <see cref="ViewerQueueEntryStatus.Canceled"/>.</param>
/// <param name="RefundedCount">The number of canceled entries that received a points refund.</param>
/// <param name="TotalPointsRefunded">The total loyalty points refunded across all canceled waiting entries.</param>
/// <param name="Queue">The updated queue snapshot.</param>
public sealed record ViewerQueueClearResult(
    bool Succeeded,
    int CanceledCount = 0,
    int RefundedCount = 0,
    long TotalPointsRefunded = 0,
    WorkspaceViewerQueue? Queue = null);

/// <summary>
/// Event published on <see cref="IEventBus"/> whenever a viewer queue or its entries change.
/// </summary>
/// <param name="WorkspaceId">The workspace identifier.</param>
/// <param name="QueueId">The affected queue identifier.</param>
/// <param name="EventType">The change classification (for example, <c>Created</c>, <c>Opened</c>, <c>Locked</c>, <c>Unlocked</c>, <c>Closed</c>, <c>Joined</c>, <c>Left</c>, <c>Picked</c>, <c>Cleared</c>, or <c>PrimaryChanged</c>).</param>
/// <param name="Status">The queue status after the change.</param>
/// <param name="OccurredAtUtc">The UTC timestamp when the change occurred.</param>
public sealed record ViewerQueueUpdatedEvent(
    Guid WorkspaceId,
    Guid QueueId,
    string EventType,
    EngagementInstanceStatus Status,
    DateTimeOffset OccurredAtUtc);
