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

namespace StreamActions.Discord.Exceptions;

/// <summary>
/// Represents a protocol, intent configuration, or transport error on a Discord Gateway WebSocket shard.
/// </summary>
public sealed class DiscordGatewayException : Exception
{
    #region Public Constructors

    /// <summary>
    /// Initializes a new instance of the <see cref="DiscordGatewayException"/> class.
    /// </summary>
    public DiscordGatewayException()
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="DiscordGatewayException"/> class with a specified error message.
    /// </summary>
    /// <param name="message">The error message.</param>
    public DiscordGatewayException(string message)
        : base(message)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="DiscordGatewayException"/> class with a specified error message and inner exception.
    /// </summary>
    /// <param name="message">The error message.</param>
    /// <param name="innerException">The inner exception.</param>
    public DiscordGatewayException(string message, Exception innerException)
        : base(message, innerException)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="DiscordGatewayException"/> class with a Gateway close code.
    /// </summary>
    /// <param name="closeCode">The WebSocket close code returned by the Gateway.</param>
    /// <param name="message">The error message.</param>
    public DiscordGatewayException(int? closeCode, string message)
        : base(message)
    {
        this.CloseCode = closeCode;
    }

    #endregion Public Constructors

    #region Public Properties

    /// <summary>
    /// Gets the Discord Gateway WebSocket close code, if applicable.
    /// </summary>
    public int? CloseCode { get; }

    #endregion Public Properties
}
