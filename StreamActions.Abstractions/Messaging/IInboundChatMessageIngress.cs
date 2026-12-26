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
/// Allows platform plugins to feed inbound chat messages into the core moderation, session, keyword, and command pipeline.
/// </summary>
public interface IInboundChatMessageIngress
{
    /// <summary>
    /// Feeds an inbound chat <paramref name="message"/> into the core inbound message pipeline.
    /// </summary>
    /// <param name="message">The inbound chat message.</param>
    /// <param name="currentGame">Optional active stream game or category.</param>
    /// <param name="currentTitle">Optional active stream title.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous processing operation.</returns>
    ValueTask ProcessInboundMessageAsync(
        IChatMessage message,
        string? currentGame = null,
        string? currentTitle = null,
        CancellationToken cancellationToken = default);
}
