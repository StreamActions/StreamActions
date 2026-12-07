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

namespace StreamActions.Core.Messaging;

/// <summary>
/// Intercepts allowed inbound chat messages inside <see cref="IChatMessagePipeline"/> before
/// keyword listener evaluation (and optionally before command dispatch when <see cref="ReceiveCommandMessages"/> is <see langword="true"/>).
/// </summary>
public interface IBareChatMessageInterceptor
{
    /// <summary>
    /// Gets the execution priority order; interceptors with lower values run earlier.
    /// </summary>
    int Order => 0;

    /// <summary>
    /// Gets a value indicating whether this interceptor also receives messages parsed as chat commands.
    /// When <see langword="false"/>, only non-command messages are passed to <see cref="TryInterceptAsync"/>.
    /// </summary>
    bool ReceiveCommandMessages => false;

    /// <summary>
    /// Attempts to handle or consume an allowed inbound chat message.
    /// </summary>
    /// <param name="message">The moderated inbound chat message.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns><see langword="true"/> if the message was consumed and subsequent interceptors/keyword/command handlers should be skipped; otherwise, <see langword="false"/>.</returns>
    ValueTask<bool> TryInterceptAsync(
        IChatMessage message,
        CancellationToken cancellationToken = default);
}
