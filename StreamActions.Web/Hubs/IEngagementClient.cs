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

namespace StreamActions.Web.Hubs;

/// <summary>
/// Defines client-side SignalR callbacks for live workspace engagement updates (queues, polls, and raffles).
/// </summary>
public interface IEngagementClient
{
    /// <summary>
    /// Notifies connected clients of a viewer queue update event.
    /// </summary>
    /// <param name="eventJson">The serialized viewer queue update payload.</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation.</returns>
    Task OnViewerQueueUpdatedAsync(string eventJson);

    /// <summary>
    /// Notifies connected clients of a poll update event.
    /// </summary>
    /// <param name="eventJson">The serialized poll update payload.</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation.</returns>
    Task OnPollUpdatedAsync(string eventJson);

    /// <summary>
    /// Notifies connected clients of a song request queue update event.
    /// </summary>
    /// <param name="eventJson">The serialized song queue update payload.</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation.</returns>
    Task OnSongQueueUpdatedAsync(string eventJson);

    /// <summary>
    /// Notifies connected clients of a raffle or ticket giveaway update event.
    /// </summary>
    /// <param name="eventJson">The serialized raffle update payload.</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation.</returns>
    Task OnRaffleUpdatedAsync(string eventJson);

    /// <summary>
    /// Notifies connected clients of a Live Winner Chat Catch message observed during a winner's claim window.
    /// </summary>
    /// <param name="eventJson">The serialized winner chat message payload.</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation.</returns>
    Task OnRaffleWinnerChatMessageAsync(string eventJson);

    /// <summary>
    /// Notifies connected clients of a betting pool update event.
    /// </summary>
    /// <param name="eventJson">The serialized betting pool update payload.</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation.</returns>
    Task OnBettingPoolUpdatedAsync(string eventJson);
}
