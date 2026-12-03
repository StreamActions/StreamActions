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
/// Event published on <see cref="IEventBus"/> when a viewer advances to a higher loyalty XP level.
/// </summary>
/// <param name="WorkspaceId">The workspace identifier.</param>
/// <param name="PlatformId">The normalized platform identifier.</param>
/// <param name="PlatformUserId">The normalized platform-specific user identifier.</param>
/// <param name="DisplayName">The viewer's current display name.</param>
/// <param name="PreviousLevel">The viewer's level prior to the XP award.</param>
/// <param name="NewLevel">The viewer's newly reached level.</param>
/// <param name="TotalChatXp">The viewer's effective total chat XP after the award.</param>
/// <param name="NewRankTitle">The resolved rank title at <paramref name="NewLevel"/>, if configured.</param>
/// <param name="GrantedGroupId">The milestone custom permission group identifier granted at <paramref name="NewLevel"/>, if any.</param>
/// <param name="OccurredAtUtc">The UTC timestamp when the level-up occurred.</param>
public sealed record ViewerLevelUpEvent(
    Guid WorkspaceId,
    string PlatformId,
    string PlatformUserId,
    string DisplayName,
    int PreviousLevel,
    int NewLevel,
    long TotalChatXp,
    string? NewRankTitle,
    Guid? GrantedGroupId,
    DateTimeOffset OccurredAtUtc);
