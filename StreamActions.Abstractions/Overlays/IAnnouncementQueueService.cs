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
/// Manages composable hold reasons for workspace overlay and alert announcement queues.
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
}
