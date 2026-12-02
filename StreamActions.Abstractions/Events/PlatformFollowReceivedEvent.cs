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
/// Event published on <see cref="IEventBus"/> when a channel follow event is received from a platform.
/// </summary>
/// <param name="WorkspaceId">The workspace identifier.</param>
/// <param name="PlatformId">The platform identifier where the follow occurred.</param>
/// <param name="ChannelId">The followed channel's platform-specific identifier.</param>
/// <param name="PlatformUserId">The follower's platform-specific user identifier.</param>
/// <param name="Username">The follower's username or display name, if supplied by the platform.</param>
/// <param name="FollowedAtUtc">The UTC timestamp when the follow occurred.</param>
public sealed record PlatformFollowReceivedEvent(
    Guid WorkspaceId,
    string PlatformId,
    string ChannelId,
    string PlatformUserId,
    string? Username,
    DateTimeOffset FollowedAtUtc);
