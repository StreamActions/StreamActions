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

namespace StreamActions.Discord.OAuth;

/// <summary>
/// Configures OAuth2 endpoint URIs and HTTP transport for <see cref="DiscordOAuthClient"/>.
/// </summary>
public sealed record DiscordOAuthClientOptions
{
    #region Public Properties

    /// <summary>
    /// Gets the base Discord REST API URI used for <c>GET /oauth2/@me</c>. Defaults to <see cref="DiscordApiConstants.DefaultApiBaseAddress"/>.
    /// </summary>
    public Uri? ApiBaseUri { get; init; }

    /// <summary>
    /// Gets the OAuth2 authorization endpoint URI. Defaults to <see cref="DiscordApiConstants.DefaultOAuthAuthorizeEndpoint"/>.
    /// </summary>
    public Uri? AuthorizeEndpoint { get; init; }

    /// <summary>
    /// Gets an optional caller-managed <see cref="HttpClient"/>.
    /// </summary>
    public HttpClient? HttpClient { get; init; }

    /// <summary>
    /// Gets the OAuth2 token revocation endpoint URI. Defaults to <see cref="DiscordApiConstants.DefaultOAuthRevokeEndpoint"/>.
    /// </summary>
    public Uri? RevokeEndpoint { get; init; }

    /// <summary>
    /// Gets the OAuth2 token exchange/refresh endpoint URI. Defaults to <see cref="DiscordApiConstants.DefaultOAuthTokenEndpoint"/>.
    /// </summary>
    public Uri? TokenEndpoint { get; init; }

    /// <summary>
    /// Gets an optional custom <c>User-Agent</c> header value. Defaults to <see cref="DiscordApiConstants.DefaultUserAgent"/>.
    /// </summary>
    public string? UserAgent { get; init; }

    #endregion Public Properties
}
