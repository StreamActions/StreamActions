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
/// Represents an exhausted or rejected rate limit wait in <see cref="RateLimiting.DiscordRateLimiter"/>.
/// </summary>
public sealed class DiscordRateLimitException : Exception
{
    #region Public Constructors

    /// <summary>
    /// Initializes a new instance of the <see cref="DiscordRateLimitException"/> class.
    /// </summary>
    public DiscordRateLimitException()
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="DiscordRateLimitException"/> class with a specified error message.
    /// </summary>
    /// <param name="message">The error message.</param>
    public DiscordRateLimitException(string message)
        : base(message)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="DiscordRateLimitException"/> class with a specified error message and inner exception.
    /// </summary>
    /// <param name="message">The error message.</param>
    /// <param name="innerException">The inner exception.</param>
    public DiscordRateLimitException(string message, Exception innerException)
        : base(message, innerException)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="DiscordRateLimitException"/> class with retry timing metadata.
    /// </summary>
    /// <param name="message">The error message.</param>
    /// <param name="retryAfter">The retry delay reported by Discord or the workspace limiter.</param>
    /// <param name="isGlobal">Whether the rate limit was global.</param>
    public DiscordRateLimitException(string message, TimeSpan? retryAfter, bool isGlobal)
        : base(message)
    {
        this.RetryAfter = retryAfter;
        this.IsGlobal = isGlobal;
    }

    #endregion Public Constructors

    #region Public Properties

    /// <summary>
    /// Gets a value indicating whether the rate limit was a global bot rate limit.
    /// </summary>
    public bool IsGlobal { get; }

    /// <summary>
    /// Gets the duration to wait before retrying, if known.
    /// </summary>
    public TimeSpan? RetryAfter { get; }

    #endregion Public Properties
}
