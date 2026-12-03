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
/// Updates the fulfillment status of a platform channel point custom reward redemption.
/// </summary>
public interface IChannelPointRedemptionUpdater
{
    /// <summary>
    /// Gets the platform identifier handled by this updater (for example, <c>twitch</c>).
    /// </summary>
    string PlatformId { get; }

    /// <summary>
    /// Updates a custom reward redemption to fulfilled or canceled (refunded) on the origin platform.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="channelId">The broadcaster channel identifier.</param>
    /// <param name="rewardId">The custom reward identifier.</param>
    /// <param name="redemptionId">The redemption identifier.</param>
    /// <param name="fulfill"><see langword="true"/> to mark the redemption fulfilled; <see langword="false"/> to cancel and refund points.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns><see langword="true"/> if the platform accepted the status update; otherwise, <see langword="false"/>.</returns>
    ValueTask<bool> UpdateRedemptionStatusAsync(
        Guid workspaceId,
        string channelId,
        Guid rewardId,
        Guid redemptionId,
        bool fulfill,
        CancellationToken cancellationToken = default);
}
