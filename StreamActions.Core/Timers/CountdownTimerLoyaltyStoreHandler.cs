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

namespace StreamActions.Core.Timers;

/// <summary>
/// Bridges loyalty store countdown-timer redemptions into <see cref="ICountdownTimerService"/>.
/// </summary>
/// <param name="countdownTimerService">The countdown timer service.</param>
public sealed class CountdownTimerLoyaltyStoreHandler(ICountdownTimerService countdownTimerService)
    : ILoyaltyStoreCountdownTimerHandler
{
    /// <summary>
    /// Countdown timer service handling timer extensions and cap checks.
    /// </summary>
    private readonly ICountdownTimerService _countdownTimerService = countdownTimerService
        ?? throw new ArgumentNullException(nameof(countdownTimerService));

    /// <inheritdoc />
    public ValueTask<CountdownTimerIncreaseResult> TryIncreaseTimerAsync(
        Guid workspaceId,
        string timerSlug,
        TimeSpan increaseDuration,
        string platformId,
        string platformUserId,
        string displayName,
        CancellationToken cancellationToken = default) =>
        this._countdownTimerService.TryIncreaseFromLoyaltyStoreAsync(
            workspaceId,
            timerSlug,
            increaseDuration,
            platformId,
            platformUserId,
            displayName,
            cancellationToken);
}
