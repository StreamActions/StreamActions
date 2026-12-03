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

namespace StreamActions.Core.Events;

/// <summary>
/// Represents the evaluation outcome returned by an <see cref="IChannelPointRedemptionHandler"/>.
/// </summary>
/// <param name="Handled">Whether the handler matched the redemption and executed its logic.</param>
/// <param name="Succeeded">Whether the redemption should continue toward fulfillment (<see langword="true"/>) or be rejected and auto-refunded (<see langword="false"/>).</param>
/// <param name="Reason">Optional diagnostic or rejection reason (for example, countdown cap reached).</param>
public sealed record ChannelPointRedemptionHandlerResult(
    bool Handled,
    bool Succeeded,
    string? Reason = null);

/// <summary>
/// Optional extension hook evaluated during channel point redemption lifecycle processing
/// (for example, custom reward handlers or countdown-timer cap enforcement).
/// </summary>
public interface IChannelPointRedemptionHandler
{
    /// <summary>
    /// Evaluates and optionally handles a channel point custom reward redemption.
    /// </summary>
    /// <param name="redemption">The incoming channel point redemption event.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ChannelPointRedemptionHandlerResult"/> describing whether the handler matched and succeeded.</returns>
    ValueTask<ChannelPointRedemptionHandlerResult> HandleAsync(
        ChannelPointRedemptionRequestedEvent redemption,
        CancellationToken cancellationToken = default);
}
