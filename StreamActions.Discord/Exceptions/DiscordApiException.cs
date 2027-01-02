/*
 * This file is part of StreamActions.
 * Copyright © 2019-2027 StreamActions Team (streamactions.github.io)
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

using System.Net;

namespace StreamActions.Discord.Exceptions;

/// <summary>
/// Represents an error returned by the Discord HTTP REST or OAuth2 API.
/// </summary>
public sealed class DiscordApiException : Exception
{
    #region Public Constructors

    /// <summary>
    /// Initializes a new instance of the <see cref="DiscordApiException"/> class.
    /// </summary>
    public DiscordApiException()
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="DiscordApiException"/> class with a specified error message.
    /// </summary>
    /// <param name="message">The error message.</param>
    public DiscordApiException(string message)
        : base(message)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="DiscordApiException"/> class with a specified error message and inner exception.
    /// </summary>
    /// <param name="message">The error message.</param>
    /// <param name="innerException">The inner exception.</param>
    public DiscordApiException(string message, Exception innerException)
        : base(message, innerException)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="DiscordApiException"/> class with Discord HTTP error details.
    /// </summary>
    /// <param name="statusCode">The HTTP status code returned by Discord.</param>
    /// <param name="discordCode">The Discord JSON error code, if present.</param>
    /// <param name="message">The error message.</param>
    /// <param name="rawResponse">The raw response payload, if available.</param>
    public DiscordApiException(HttpStatusCode statusCode, int? discordCode, string message, string? rawResponse = null)
        : base(message)
    {
        this.StatusCode = statusCode;
        this.DiscordCode = discordCode;
        this.RawResponse = rawResponse;
    }

    #endregion Public Constructors

    #region Public Properties

    /// <summary>
    /// Gets the Discord JSON error code returned in the error body, if available.
    /// </summary>
    public int? DiscordCode { get; }

    /// <summary>
    /// Gets the raw response payload returned by Discord, if captured.
    /// </summary>
    public string? RawResponse { get; }

    /// <summary>
    /// Gets the HTTP status code returned by Discord.
    /// </summary>
    public HttpStatusCode StatusCode { get; }

    #endregion Public Properties
}
