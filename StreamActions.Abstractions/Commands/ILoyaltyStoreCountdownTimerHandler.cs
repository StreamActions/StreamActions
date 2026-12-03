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
/// Represents the outcome of attempting to extend a countdown timer from a loyalty store redemption.
/// </summary>
/// <param name="Accepted">Whether the countdown timer increase was accepted and applied.</param>
/// <param name="RejectionReason">The optional human-readable reason if the request was rejected.</param>
public sealed record CountdownTimerIncreaseResult(
    bool Accepted,
    string? RejectionReason = null);

/// <summary>
/// Handles loyalty store redemptions that increase an active overlay or stream countdown timer.
/// </summary>
public interface ILoyaltyStoreCountdownTimerHandler
{
    /// <summary>
    /// Attempts to extend the specified countdown timer by <paramref name="increaseDuration"/> on behalf of a redeeming viewer.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="timerSlug">The target countdown timer slug.</param>
    /// <param name="increaseDuration">The positive duration to add to the countdown timer.</param>
    /// <param name="platformId">The platform identifier of the redeeming viewer.</param>
    /// <param name="platformUserId">The platform user identifier of the redeeming viewer.</param>
    /// <param name="displayName">The display name of the redeeming viewer.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="CountdownTimerIncreaseResult"/> indicating whether the increase was accepted.</returns>
    ValueTask<CountdownTimerIncreaseResult> TryIncreaseTimerAsync(
        Guid workspaceId,
        string timerSlug,
        TimeSpan increaseDuration,
        string platformId,
        string platformUserId,
        string displayName,
        CancellationToken cancellationToken = default);
}
