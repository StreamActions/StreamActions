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

using StreamActions.Core.Events;

namespace StreamActions.Core.Timers;

/// <summary>
/// Bridges channel point custom reward redemptions into <see cref="ICountdownTimerService"/>,
/// returning <c>Handled: true, Succeeded: false</c> when a matched timer rejects or caps the increase so
/// <see cref="ChannelPointRedemptionLifecycleService"/> automatically cancels and refunds the redemption.
/// </summary>
/// <param name="countdownTimerService">The countdown timer service.</param>
public sealed class CountdownTimerChannelPointHandler(ICountdownTimerService countdownTimerService)
    : IChannelPointRedemptionHandler
{
    /// <summary>
    /// Countdown timer service evaluating channel point custom reward triggers.
    /// </summary>
    private readonly ICountdownTimerService _countdownTimerService = countdownTimerService
        ?? throw new ArgumentNullException(nameof(countdownTimerService));

    /// <inheritdoc />
    public ValueTask<ChannelPointRedemptionHandlerResult> HandleAsync(
        ChannelPointRedemptionRequestedEvent redemption,
        CancellationToken cancellationToken = default) =>
        this._countdownTimerService.HandleChannelPointRedemptionAsync(redemption, cancellationToken);
}
