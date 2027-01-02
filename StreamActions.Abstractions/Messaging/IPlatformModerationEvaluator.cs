/*
 * This file is part of StreamActions.
 * Copyright © 2019-2027 StreamActions Team (streamactions.github.io)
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

using StreamActions.Abstractions.Platforms;

namespace StreamActions.Abstractions.Messaging;

/// <summary>
/// Provides plugin-safe message moderation evaluation without coupling platform plugins to core moderation implementations.
/// </summary>
public interface IPlatformModerationEvaluator
{
    /// <summary>
    /// Evaluates a platform chat message against the workspace's moderation rules and enforcement policy.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="platformId">The originating platform identifier.</param>
    /// <param name="channelId">The originating channel identifier.</param>
    /// <param name="userId">The sender's platform user identifier.</param>
    /// <param name="username">The sender's username.</param>
    /// <param name="message">The raw message text to evaluate.</param>
    /// <param name="designations">The sender's current platform designations.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A tuple indicating whether the message was flagged and an optional diagnostic reason.</returns>
    ValueTask<(bool IsFlagged, string? Reason)> EvaluateMessageAsync(
        Guid workspaceId,
        string platformId,
        string channelId,
        string userId,
        string username,
        string message,
        PlatformUserDesignations designations = PlatformUserDesignations.None,
        CancellationToken cancellationToken = default);
}
