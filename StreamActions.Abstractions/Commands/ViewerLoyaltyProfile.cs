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

namespace StreamActions.Abstractions.Commands;

/// <summary>
/// Represents an immutable snapshot of a viewer's identity and loyalty profile within a workspace.
/// </summary>
/// <param name="Id">The unique viewer profile identifier.</param>
/// <param name="WorkspaceId">The parent workspace identifier.</param>
/// <param name="PlatformId">The platform identifier.</param>
/// <param name="PlatformUserId">The immutable platform-specific user identifier.</param>
/// <param name="LastKnownLogin">The viewer's last known login handle.</param>
/// <param name="LastKnownDisplayName">The viewer's last known display name.</param>
/// <param name="Points">The viewer's loyalty points balance.</param>
/// <param name="WatchTimeSeconds">The viewer's accumulated watch time in seconds.</param>
/// <param name="ChatXp">The viewer's accumulated chat XP.</param>
/// <param name="UpdatedAtUtc">The UTC timestamp when the profile was last updated.</param>
/// <param name="HasEverFollowed">Whether the viewer has ever followed the channel in this workspace.</param>
/// <param name="FirstFollowedAtUtc">The UTC timestamp of the viewer's first recorded follow, if any.</param>
/// <param name="LastActivityAtUtc">The UTC timestamp of the viewer's last observed watch or chat activity, if any.</param>
public sealed record ViewerLoyaltyProfile(
    Guid Id,
    Guid WorkspaceId,
    string PlatformId,
    string PlatformUserId,
    string LastKnownLogin,
    string LastKnownDisplayName,
    long Points,
    long WatchTimeSeconds,
    long ChatXp,
    DateTimeOffset UpdatedAtUtc,
    bool HasEverFollowed = false,
    DateTimeOffset? FirstFollowedAtUtc = null,
    DateTimeOffset? LastActivityAtUtc = null);

