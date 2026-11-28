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
/// Provides platform user metadata lookups such as account creation timestamps.
/// </summary>
public interface IPlatformUserLookup
{
    /// <summary>
    /// Retrieves the UTC creation timestamp of a platform user account.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="platformId">The platform identifier.</param>
    /// <param name="userIdOrLogin">The platform user identifier or login handle.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The account creation timestamp, or <see langword="null"/> if unavailable.</returns>
    ValueTask<DateTimeOffset?> GetAccountCreatedAtAsync(
        Guid workspaceId,
        string platformId,
        string userIdOrLogin,
        CancellationToken cancellationToken = default);
}

