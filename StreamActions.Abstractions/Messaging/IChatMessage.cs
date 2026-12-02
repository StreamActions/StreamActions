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
/// Represents an inbound public or channel-scoped chat message.
/// </summary>
public interface IChatMessage : IMessageEnvelope
{
    /// <summary>
    /// Gets the channel in which the message was sent.
    /// </summary>
    IChatChannel Channel { get; }

    /// <summary>
    /// Gets the optional parent message identifier if this message is a threaded reply.
    /// </summary>
    string? ReplyToMessageId { get; }

    /// <summary>
    /// Gets a value indicating whether the message was sent as an action (for example, <c>/me</c>).
    /// </summary>
    bool IsAction { get; }

    /// <summary>
    /// Gets a value indicating whether this is the sender's first chat message in the channel.
    /// </summary>
    bool IsFirstMessage => false;

    /// <summary>
    /// Gets platform-specific read-only metadata tags attached to the message.
    /// </summary>
    IReadOnlyDictionary<string, string> Metadata { get; }
}

