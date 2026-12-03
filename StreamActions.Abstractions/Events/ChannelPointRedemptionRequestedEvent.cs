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
/// Event published on <see cref="IEventBus"/> when a viewer redeems a channel point custom reward.
/// </summary>
/// <param name="WorkspaceId">The workspace identifier.</param>
/// <param name="PlatformId">The platform identifier.</param>
/// <param name="ChannelId">The channel identifier.</param>
/// <param name="RedemptionId">The platform redemption identifier.</param>
/// <param name="RewardId">The custom reward identifier.</param>
/// <param name="RewardTitle">The display title of the redeemed reward.</param>
/// <param name="RewardCost">The channel point cost of the redeemed reward.</param>
/// <param name="RewardPrompt">Optional prompt description configured on the reward.</param>
/// <param name="UserId">The redeeming user's platform identifier.</param>
/// <param name="UserLogin">The redeeming user's login name.</param>
/// <param name="UserDisplayName">The redeeming user's display name.</param>
/// <param name="UserInput">Optional text input submitted by the viewer.</param>
/// <param name="RedeemedAtUtc">The UTC timestamp when the redemption occurred.</param>
public sealed record ChannelPointRedemptionRequestedEvent(
    Guid WorkspaceId,
    string PlatformId,
    string ChannelId,
    string RedemptionId,
    string RewardId,
    string RewardTitle,
    long RewardCost,
    string? RewardPrompt,
    string UserId,
    string UserLogin,
    string UserDisplayName,
    string? UserInput,
    DateTimeOffset RedeemedAtUtc);
