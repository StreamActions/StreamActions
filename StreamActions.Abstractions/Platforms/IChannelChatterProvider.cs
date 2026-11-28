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

namespace StreamActions.Abstractions.Platforms;

/// <summary>
/// Provides the list of active chatters currently present in a workspace channel.
/// </summary>
public interface IChannelChatterProvider
{
    /// <summary>
    /// Retrieves active chatter names or logins for the specified workspace and platform.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="platformId">The platform identifier.</param>
    /// <param name="excludeLurking">Whether viewers marked as lurking should be excluded.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A read-only list of active chatter display names or logins.</returns>
    ValueTask<IReadOnlyList<string>> GetActiveChattersAsync(
        Guid workspaceId,
        string platformId,
        bool excludeLurking = true,
        CancellationToken cancellationToken = default);
}

