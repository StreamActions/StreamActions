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

namespace StreamActions.Abstractions.Messaging;

/// <summary>
/// Schedules delayed command invocations for <c>{delaycommand}</c>.
/// </summary>
public interface IDelayedCommandScheduler
{
    /// <summary>
    /// Schedules <paramref name="invocation"/> to execute after <paramref name="delay"/>.
    /// </summary>
    /// <param name="invocation">The child command invocation carrying chain-depth and visited-trigger metadata.</param>
    /// <param name="delay">The delay duration before execution.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous scheduling operation.</returns>
    ValueTask ScheduleCommandAsync(
        ICommandInvocation invocation,
        TimeSpan delay,
        CancellationToken cancellationToken = default);
}

