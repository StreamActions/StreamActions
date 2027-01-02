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

namespace StreamActions.Abstractions.Permissions;

/// <summary>
/// Represents a persisted platform role roster entry for a user within a workspace.
/// </summary>
/// <param name="WorkspaceId">The workspace identifier.</param>
/// <param name="PlatformId">The normalized lowercase platform identifier.</param>
/// <param name="PlatformUserId">The immutable platform-specific user identifier.</param>
/// <param name="Username">The user's last known username, if available.</param>
/// <param name="Designations">The persisted platform designations held by the user.</param>
/// <param name="UpdatedAtUtc">The UTC timestamp when this roster entry was last updated.</param>
public sealed record PlatformRoleRosterEntry(
    Guid WorkspaceId,
    string PlatformId,
    string PlatformUserId,
    string? Username,
    PlatformUserDesignations Designations,
    DateTimeOffset UpdatedAtUtc);

/// <summary>
/// Provides plugin-safe synchronization and retrieval of workspace platform role roster entries.
/// </summary>
public interface IPlatformRoleRosterSync
{
    /// <summary>
    /// Creates or updates a user's platform role roster entry within a workspace.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="platformId">The platform identifier.</param>
    /// <param name="platformUserId">The immutable platform-specific user identifier.</param>
    /// <param name="username">The user's current username, if known.</param>
    /// <param name="designations">The platform designations to persist for the user.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous operation.</returns>
    ValueTask UpsertRosterEntryAsync(
        Guid workspaceId,
        string platformId,
        string platformUserId,
        string? username,
        PlatformUserDesignations designations,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Retrieves all persisted role roster entries for <paramref name="platformId"/> within <paramref name="workspaceId"/>.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="platformId">The platform identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A read-only list of <see cref="PlatformRoleRosterEntry"/> records.</returns>
    ValueTask<IReadOnlyList<PlatformRoleRosterEntry>> GetRosterAsync(
        Guid workspaceId,
        string platformId,
        CancellationToken cancellationToken = default);
}
