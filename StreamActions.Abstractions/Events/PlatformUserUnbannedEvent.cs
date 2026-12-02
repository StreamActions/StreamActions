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

namespace StreamActions.Abstractions.Events;

/// <summary>
/// Event published on <see cref="IEventBus"/> when a user is unbanned or has a timeout lifted on a platform.
/// </summary>
/// <param name="WorkspaceId">The workspace identifier.</param>
/// <param name="PlatformId">The platform identifier where the unban occurred.</param>
/// <param name="PlatformUserId">The unbanned user's platform-specific identifier.</param>
/// <param name="ModeratorUserId">The optional platform user identifier of the moderator who lifted the restriction.</param>
/// <param name="IsManualUnbanOrUntimeout"><see langword="true"/> if lifted manually by a moderator; <see langword="false"/> if a timeout expired automatically.</param>
/// <param name="OccurredAtUtc">The UTC timestamp when the unban occurred.</param>
public sealed record PlatformUserUnbannedEvent(
    Guid WorkspaceId,
    string PlatformId,
    string PlatformUserId,
    string? ModeratorUserId,
    bool IsManualUnbanOrUntimeout,
    DateTimeOffset OccurredAtUtc);
