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

namespace StreamActions.Core.Moderation;

/// <summary>
/// Manages temporary moderation filter bypass permits for users within a workspace.
/// </summary>
public interface IPermitService
{
    /// <summary>
    /// Grants a temporary moderation permit allowing a user to bypass a specific filter category.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="platformId">The platform identifier.</param>
    /// <param name="platformUserId">The target user's platform-specific identifier.</param>
    /// <param name="username">Optional display or login username of the permitted user.</param>
    /// <param name="category">The moderation filter category bypassed by this permit.</param>
    /// <param name="duration">The validity duration from the current UTC time.</param>
    /// <param name="uses">The number of filter bypasses allowed before the permit is exhausted.</param>
    /// <param name="grantedByUserId">Optional identifier of the moderator or operator granting the permit.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The persisted <see cref="ModerationPermit"/>.</returns>
    ValueTask<ModerationPermit> GrantPermitAsync(
        Guid workspaceId,
        string platformId,
        string platformUserId,
        string? username,
        ModerationFilterCategory category,
        TimeSpan duration,
        int uses = 1,
        string? grantedByUserId = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Attempts to consume one use of an active, unexpired permit matching the user and filter category.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="platformId">The platform identifier.</param>
    /// <param name="platformUserId">The target user's platform-specific identifier.</param>
    /// <param name="category">The moderation filter category being bypassed.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns><see langword="true"/> if an active permit was found and consumed; otherwise, <see langword="false"/>.</returns>
    ValueTask<bool> TryConsumePermitAsync(
        Guid workspaceId,
        string platformId,
        string platformUserId,
        ModerationFilterCategory category,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Retrieves currently active (unexpired, remaining-uses &gt; 0) moderation permits for a workspace.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="platformId">Optional platform identifier filter.</param>
    /// <param name="platformUserId">Optional platform-specific user identifier filter.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A read-only list of active <see cref="ModerationPermit"/> records.</returns>
    ValueTask<IReadOnlyList<ModerationPermit>> GetActivePermitsAsync(
        Guid workspaceId,
        string? platformId = null,
        string? platformUserId = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Revokes an active moderation permit by its identifier within a workspace.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="permitId">The permit identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns><see langword="true"/> if a matching permit was revoked; otherwise, <see langword="false"/>.</returns>
    ValueTask<bool> RevokePermitAsync(
        Guid workspaceId,
        Guid permitId,
        CancellationToken cancellationToken = default);
}
