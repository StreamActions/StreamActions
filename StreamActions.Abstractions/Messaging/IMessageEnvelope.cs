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
/// Represents the common envelope metadata shared by all inbound chat messages, whispers, and command invocations.
/// </summary>
public interface IMessageEnvelope
{
    /// <summary>
    /// Gets the workspace identifier associated with the message.
    /// </summary>
    Guid WorkspaceId { get; }

    /// <summary>
    /// Gets the platform identifier where the message originated.
    /// </summary>
    string PlatformId { get; }

    /// <summary>
    /// Gets the platform-specific unique message identifier.
    /// </summary>
    string MessageId { get; }

    /// <summary>
    /// Gets the chat user who sent the message.
    /// </summary>
    IChatUser Sender { get; }

    /// <summary>
    /// Gets the raw unparsed message text.
    /// </summary>
    string RawText { get; }

    /// <summary>
    /// Gets the UTC timestamp when the message was received.
    /// </summary>
    DateTimeOffset ReceivedAtUtc { get; }
}

