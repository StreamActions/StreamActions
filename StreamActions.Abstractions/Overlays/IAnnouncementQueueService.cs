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
/// Manages composable hold reasons, pre-air review, fail-closed moderation holds, and lifecycle dispatch for workspace overlay and alert announcement queues.
/// </summary>
public interface IAnnouncementQueueService
{
    /// <summary>
    /// Sets one or more hold reason flags on the specified announcement queue scope.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="reason">The hold reason flag(s) to activate.</param>
    /// <param name="scope">The announcement queue scope to target.</param>
    /// <param name="channelName">Optional channel name when scoping a hold to a specific channel.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous hold update operation.</returns>
    ValueTask SetHoldReasonAsync(
        Guid workspaceId,
        QueuePauseReason reason,
        AnnouncementHoldScope scope = AnnouncementHoldScope.All,
        string? channelName = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Clears one or more hold reason flags from the specified announcement queue scope.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="reason">The hold reason flag(s) to clear.</param>
    /// <param name="scope">The announcement queue scope to target.</param>
    /// <param name="channelName">Optional channel name when scoping a hold to a specific channel.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous hold clear operation.</returns>
    ValueTask ClearHoldReasonAsync(
        Guid workspaceId,
        QueuePauseReason reason,
        AnnouncementHoldScope scope = AnnouncementHoldScope.All,
        string? channelName = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Gets the currently active hold reason flags for the specified announcement queue scope.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="scope">The announcement queue scope to inspect.</param>
    /// <param name="channelName">Optional channel name when inspecting a channel-scoped hold.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The active <see cref="QueuePauseReason"/> bitmask for the requested scope.</returns>
    ValueTask<QueuePauseReason> GetActiveHoldReasonsAsync(
        Guid workspaceId,
        AnnouncementHoldScope scope = AnnouncementHoldScope.All,
        string? channelName = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Enqueues an overlay/chat announcement item according to active holds, moderation screening state, and workspace queue policy.
    /// </summary>
    /// <param name="request">The announcement enqueue request.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>An <see cref="AnnouncementEnqueueResult"/> describing how the item was handled.</returns>
    ValueTask<AnnouncementEnqueueResult> EnqueueAsync(
        AnnouncementEnqueueRequest request,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Retrieves announcement queue items for a workspace, optionally filtered by <paramref name="status"/>.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="status">Optional status filter; <see langword="null"/> returns all tracked items for the workspace.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A read-only list of matching <see cref="AnnouncementQueueItem"/> snapshots.</returns>
    ValueTask<IReadOnlyList<AnnouncementQueueItem>> GetItemsAsync(
        Guid workspaceId,
        AnnouncementItemStatus? status = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Configures the announcement queue policy for a workspace.
    /// </summary>
    /// <param name="policy">The workspace queue policy to apply.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous configuration update.</returns>
    ValueTask ConfigureWorkspacePolicyAsync(
        AnnouncementQueuePolicy policy,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Retrieves the effective announcement queue policy for a workspace.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The effective <see cref="AnnouncementQueuePolicy"/> for the workspace.</returns>
    ValueTask<AnnouncementQueuePolicy> GetWorkspacePolicyAsync(
        Guid workspaceId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Notifies the announcement queue that the workspace stream has transitioned online, canceling any pending post-stream grace expiration.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous transition notification.</returns>
    ValueTask NotifyStreamOnlineAsync(
        Guid workspaceId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Notifies the announcement queue that the workspace stream has transitioned offline, applying the configured <see cref="StreamOfflinePolicy"/> and grace window.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="postStreamGracePeriodMinutes">The post-stream reconnect grace duration in minutes.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous transition notification.</returns>
    ValueTask NotifyStreamOfflineAsync(
        Guid workspaceId,
        int postStreamGracePeriodMinutes = 30,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Evaluates expired moderation holds, expired offline grace windows, auto-approved pre-air review items, and eligible unheld queued announcements.
    /// </summary>
    /// <param name="workspaceId">Optional workspace identifier to process; <see langword="null"/> processes all workspaces.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The number of queue items whose state advanced or expired during this pass.</returns>
    ValueTask<int> ProcessDueItemsAsync(
        Guid? workspaceId = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Explicitly approves a pending-review or moderation-held announcement item and dispatches it if no queue holds are active.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="itemId">The announcement item identifier.</param>
    /// <param name="stripViewerMessage">Whether to remove viewer-supplied message text prior to queuing or playback.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns><see langword="true"/> if the item was found in an approvable state and approved; otherwise, <see langword="false"/>.</returns>
    ValueTask<bool> ApproveItemAsync(
        Guid workspaceId,
        Guid itemId,
        bool stripViewerMessage = false,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Explicitly rejects a pending-review, moderation-held, or queued announcement item so it will not be played.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="itemId">The announcement item identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns><see langword="true"/> if the item was found in a rejectable state and rejected; otherwise, <see langword="false"/>.</returns>
    ValueTask<bool> RejectItemAsync(
        Guid workspaceId,
        Guid itemId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Gets a value indicating whether text-to-speech playback for the workspace announcement queue is currently muted.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns><see langword="true"/> if TTS playback is muted; otherwise, <see langword="false"/>.</returns>
    ValueTask<bool> IsTtsMutedAsync(
        Guid workspaceId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Mutes or unmutes text-to-speech playback for the workspace announcement queue.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="isMuted"><see langword="true"/> to mute TTS playback; <see langword="false"/> to unmute.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous mute update.</returns>
    ValueTask SetTtsMutedAsync(
        Guid workspaceId,
        bool isMuted,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Skips the currently active announcement item for the workspace, if one is playing.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns><see langword="true"/> if an active announcement was skipped; otherwise, <see langword="false"/>.</returns>
    ValueTask<bool> SkipCurrentAsync(
        Guid workspaceId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Drops all currently queued (non-held) announcement items for the workspace.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The number of queued items that were cleared.</returns>
    ValueTask<int> ClearQueuedAsync(
        Guid workspaceId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Reorders a queued announcement item to the specified zero-based position within the queued items list.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="itemId">The announcement item identifier.</param>
    /// <param name="newIndex">The zero-based target index within the queued items.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns><see langword="true"/> if the item was found in a queued state and reordered; otherwise, <see langword="false"/>.</returns>
    ValueTask<bool> ReorderItemAsync(
        Guid workspaceId,
        Guid itemId,
        int newIndex,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Immediately dispatches a queued or pending-review announcement item ahead of any active queue holds.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="itemId">The announcement item identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns><see langword="true"/> if the item was found in a playable state and dispatched; otherwise, <see langword="false"/>.</returns>
    ValueTask<bool> PlayNextNowAsync(
        Guid workspaceId,
        Guid itemId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Replays a previously completed announcement item immediately on the overlay and any coupled chat channel.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="itemId">The announcement item identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns><see langword="true"/> if the completed item was found and replayed; otherwise, <see langword="false"/>.</returns>
    ValueTask<bool> ReplayItemAsync(
        Guid workspaceId,
        Guid itemId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Explicitly approves a pending-review or moderation-held announcement item with optional message redaction and moderator audit attribution.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="itemId">The announcement item identifier.</param>
    /// <param name="stripViewerMessage">Whether to strip viewer-supplied message text prior to queuing or playback.</param>
    /// <param name="redactedMessageOverride">Optional replacement text overriding the viewer message.</param>
    /// <param name="moderatedByPanelUserId">Optional panel user identifier of the approving moderator.</param>
    /// <param name="moderatorDisplayName">Optional display name of the approving moderator for audit attribution.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns><see langword="true"/> if the item was found in an approvable state and approved; otherwise, <see langword="false"/>.</returns>
    ValueTask<bool> ApproveItemWithAuditAsync(
        Guid workspaceId,
        Guid itemId,
        bool stripViewerMessage = false,
        string? redactedMessageOverride = null,
        Guid? moderatedByPanelUserId = null,
        string? moderatorDisplayName = null,
        CancellationToken cancellationToken = default) =>
        this.ApproveItemAsync(workspaceId, itemId, stripViewerMessage, cancellationToken);

    /// <summary>
    /// Explicitly rejects a pending-review, moderation-held, or queued announcement item with moderator audit attribution.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="itemId">The announcement item identifier.</param>
    /// <param name="moderatedByPanelUserId">Optional panel user identifier of the rejecting moderator.</param>
    /// <param name="moderatorDisplayName">Optional display name of the rejecting moderator for audit attribution.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns><see langword="true"/> if the item was found in a rejectable state and rejected; otherwise, <see langword="false"/>.</returns>
    ValueTask<bool> RejectItemWithAuditAsync(
        Guid workspaceId,
        Guid itemId,
        Guid? moderatedByPanelUserId = null,
        string? moderatorDisplayName = null,
        CancellationToken cancellationToken = default) =>
        this.RejectItemAsync(workspaceId, itemId, cancellationToken);

    /// <summary>
    /// Acknowledges that playback of an active announcement item has completed on the overlay renderer.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="itemId">The announcement item identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns><see langword="true"/> if an active item transitioned to completed; otherwise, <see langword="false"/>.</returns>
    ValueTask<bool> AcknowledgePlaybackCompletedAsync(
        Guid workspaceId,
        Guid itemId,
        CancellationToken cancellationToken = default) =>
        ValueTask.FromResult(false);

    /// <summary>
    /// Applies <see cref="MidPlaybackHidePolicy"/> when the specified overlay renderer hides or disconnects mid-playback.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="overlayId">The overlay identifier that became hidden.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The number of currently playing items handled.</returns>
    ValueTask<int> HandleMidPlaybackHiddenAsync(
        Guid workspaceId,
        Guid overlayId,
        CancellationToken cancellationToken = default) =>
        ValueTask.FromResult(0);

    /// <summary>
    /// Sets or clears a timed manual pause on the workspace or channel announcement queue.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="resumeAtUtc">The UTC timestamp when the manual pause should automatically clear, or <see langword="null"/> to resume immediately.</param>
    /// <param name="channelName">Optional channel name when scoping the pause to a specific channel.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous update.</returns>
    async ValueTask SetManualPauseUntilAsync(
        Guid workspaceId,
        DateTimeOffset? resumeAtUtc,
        string? channelName = null,
        CancellationToken cancellationToken = default)
    {
        AnnouncementHoldScope scope = string.IsNullOrWhiteSpace(channelName)
            ? AnnouncementHoldScope.All
            : AnnouncementHoldScope.Channel;

        if (resumeAtUtc is not null)
        {
            await this.SetHoldReasonAsync(workspaceId, QueuePauseReason.Manual, scope, channelName, cancellationToken).ConfigureAwait(false);
        }
        else
        {
            await this.ClearHoldReasonAsync(workspaceId, QueuePauseReason.Manual, scope, channelName, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Retrieves all configured channel-scoped announcement queue policies for a workspace.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A read-only list of effective <see cref="AnnouncementQueuePolicy"/> entries for the workspace.</returns>
    async ValueTask<IReadOnlyList<AnnouncementQueuePolicy>> GetChannelPoliciesAsync(
        Guid workspaceId,
        CancellationToken cancellationToken = default) =>
        [await this.GetWorkspacePolicyAsync(workspaceId, cancellationToken).ConfigureAwait(false)];
}
