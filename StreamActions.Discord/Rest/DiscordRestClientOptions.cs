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

using StreamActions.Discord.RateLimiting;
using System.Diagnostics.CodeAnalysis;
using System.Text;

namespace StreamActions.Discord.Rest;

/// <summary>
/// Configures authentication, endpoint base URI, HTTP transport, and rate limiting for <see cref="DiscordRestClient"/>.
/// </summary>
public sealed record DiscordRestClientOptions
{
    #region Public Properties

    /// <summary>
    /// Gets the authorization scheme (<see cref="DiscordAuthTypes.Bot"/> or <see cref="DiscordAuthTypes.Bearer"/>). Defaults to <see cref="DiscordAuthTypes.Bot"/>.
    /// </summary>
    public DiscordAuthTypes? AuthType { get; init; }

    /// <summary>
    /// Gets the base REST API URI. Defaults to <see cref="DiscordApiConstants.DefaultApiBaseAddress"/>.
    /// </summary>
    public Uri? BaseUri { get; init; }

    /// <summary>
    /// Gets an optional caller-managed <see cref="HttpClient"/> used instead of creating an internal pooled client.
    /// </summary>
    public HttpClient? HttpClient { get; init; }

    /// <summary>
    /// Gets an optional shared <see cref="DiscordRateLimiter"/> instance.
    /// </summary>
    public DiscordRateLimiter? RateLimiter { get; init; }

    /// <summary>
    /// Gets the <see cref="System.TimeProvider"/> used when creating a default <see cref="DiscordRateLimiter"/>.
    /// </summary>
    public TimeProvider? TimeProvider { get; init; }

    /// <summary>
    /// Gets the Discord bot or OAuth2 bearer token used to authorize requests.
    /// </summary>
    public string? Token { get; init; }

    /// <summary>
    /// Gets an optional custom <c>User-Agent</c> header value. Defaults to <see cref="DiscordApiConstants.DefaultUserAgent"/>.
    /// </summary>
    public string? UserAgent { get; init; }

    #endregion Public Properties

    #region Private Methods

    /// <summary>
    /// Formats record members into <paramref name="builder"/>, redacting the authentication token.
    /// </summary>
    /// <param name="builder">The <see cref="StringBuilder"/> to append to.</param>
    /// <returns><see langword="true"/>.</returns>
    [SuppressMessage("CodeQuality", "IDE0051:Remove unused private members", Justification = "Called by compiler-generated record ToString().")]
    private bool PrintMembers(StringBuilder builder)
    {
        _ = builder.Append(nameof(this.AuthType)).Append(" = ").Append(this.AuthType);
        _ = builder.Append(", ").Append(nameof(this.BaseUri)).Append(" = ").Append(this.BaseUri);
        _ = builder.Append(", ").Append(nameof(this.Token)).Append(" = ").Append(string.IsNullOrEmpty(this.Token) ? "[EMPTY]" : "[REDACTED]");
        _ = builder.Append(", ").Append(nameof(this.UserAgent)).Append(" = ").Append(this.UserAgent);
        return true;
    }

    #endregion Private Methods
}
