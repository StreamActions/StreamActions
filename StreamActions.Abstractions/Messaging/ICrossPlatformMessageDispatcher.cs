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

namespace StreamActions.Abstractions.Messaging;

/// <summary>
/// Dispatches immediate cross-platform messages and delayed chat messages for template tags.
/// </summary>
public interface ICrossPlatformMessageDispatcher
{
    /// <summary>
    /// Sends an immediate chat message to a target platform and optional channel.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="targetPlatformId">The destination platform identifier (for example, <c>twitch</c> or <c>discord</c>).</param>
    /// <param name="targetChannel">The destination channel name or identifier, or <see langword="null"/> for the default channel.</param>
    /// <param name="message">The message text to send.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous send operation.</returns>
    ValueTask SendCrossPlatformMessageAsync(
        Guid workspaceId,
        string targetPlatformId,
        string? targetChannel,
        string message,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Schedules a chat message for delayed delivery.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="platformId">The destination platform identifier.</param>
    /// <param name="channelName">The destination channel name or identifier.</param>
    /// <param name="delay">The delay duration before delivery.</param>
    /// <param name="message">The message text to send.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous schedule operation.</returns>
    ValueTask ScheduleMessageAsync(
        Guid workspaceId,
        string platformId,
        string channelName,
        TimeSpan delay,
        string message,
        CancellationToken cancellationToken = default);
}

