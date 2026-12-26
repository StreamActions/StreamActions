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

using StreamActions.Common.Exceptions;
using StreamActions.YouTube.OAuth;

namespace StreamActions.YouTube.Exceptions;

/// <summary>
/// The exception that is thrown when a required OAuth scope from YouTube or Google is missing.
/// </summary>
public sealed class YouTubeScopeMissingException : ScopeMissingException
{
    #region Public Constructors

    /// <summary>
    /// Initializes a new instance of the <see cref="YouTubeScopeMissingException"/> class.
    /// </summary>
    public YouTubeScopeMissingException()
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="YouTubeScopeMissingException"/> class with the missing scope name.
    /// </summary>
    /// <param name="scope">The scope that is missing from the OAuth token.</param>
    public YouTubeScopeMissingException(string? scope) : base(scope)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="YouTubeScopeMissingException"/> class with the missing <see cref="YouTubeScope"/>.
    /// </summary>
    /// <param name="scope">The scope that is missing from the OAuth token.</param>
    public YouTubeScopeMissingException(YouTubeScope? scope) : base(scope?.Name)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="YouTubeScopeMissingException"/> class with the missing scope names.
    /// </summary>
    /// <param name="scopes">The scopes that are missing from the OAuth token.</param>
    public YouTubeScopeMissingException(params string?[] scopes) : base(scopes)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="YouTubeScopeMissingException"/> class with the missing <see cref="YouTubeScope"/> values.
    /// </summary>
    /// <param name="scopes">The scopes that are missing from the OAuth token.</param>
    public YouTubeScopeMissingException(params YouTubeScope?[] scopes) : base(scopes?.Select(static scope => scope?.Name).ToArray() ?? [])
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="YouTubeScopeMissingException"/> class with the missing scope name and inner exception.
    /// </summary>
    /// <param name="scope">The scope that is missing from the OAuth token.</param>
    /// <param name="innerException">The inner exception that caused the current exception.</param>
    public YouTubeScopeMissingException(string? scope, Exception? innerException) : base(scope, innerException)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="YouTubeScopeMissingException"/> class with the missing <see cref="YouTubeScope"/> and inner exception.
    /// </summary>
    /// <param name="scope">The scope that is missing from the OAuth token.</param>
    /// <param name="innerException">The inner exception that caused the current exception.</param>
    public YouTubeScopeMissingException(YouTubeScope? scope, Exception? innerException) : base(scope?.Name, innerException)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="YouTubeScopeMissingException"/> class with the missing scope names and inner exception.
    /// </summary>
    /// <param name="scopes">The scopes that are missing from the OAuth token.</param>
    /// <param name="innerException">The inner exception that caused the current exception.</param>
    public YouTubeScopeMissingException(string?[] scopes, Exception? innerException) : base(scopes, innerException)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="YouTubeScopeMissingException"/> class with the missing <see cref="YouTubeScope"/> values and inner exception.
    /// </summary>
    /// <param name="scopes">The scopes that are missing from the OAuth token.</param>
    /// <param name="innerException">The inner exception that caused the current exception.</param>
    public YouTubeScopeMissingException(YouTubeScope?[] scopes, Exception? innerException) : base(scopes?.Select(static scope => scope?.Name).ToArray() ?? [], innerException)
    {
    }

    #endregion Public Constructors
}
