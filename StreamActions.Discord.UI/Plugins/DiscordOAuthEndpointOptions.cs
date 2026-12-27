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

namespace StreamActions.Discord.UI.Plugins;

/// <summary>
/// Configurable Discord OAuth2, REST API, and Gateway endpoint overrides, supporting offline test servers.
/// </summary>
public sealed class DiscordOAuthEndpointOptions
{
    /// <summary>
    /// Gets or sets the Discord REST API v10 base URI.
    /// </summary>
    public Uri ApiBaseUri { get; set; } = new(DiscordApiConstants.DefaultApiBaseAddress);

    /// <summary>
    /// Gets or sets the Discord OAuth2 authorization endpoint URI.
    /// </summary>
    public Uri AuthorizeEndpoint { get; set; } = new(DiscordApiConstants.DefaultOAuthAuthorizeEndpoint);

    /// <summary>
    /// Gets or sets the Discord OAuth2 token exchange/refresh endpoint URI.
    /// </summary>
    public Uri TokenEndpoint { get; set; } = new(DiscordApiConstants.DefaultOAuthTokenEndpoint);

    /// <summary>
    /// Gets or sets the Discord OAuth2 token revocation endpoint URI.
    /// </summary>
    public Uri RevokeEndpoint { get; set; } = new(DiscordApiConstants.DefaultOAuthRevokeEndpoint);

    /// <summary>
    /// Gets or sets an optional custom WebSocket Gateway URI override.
    /// </summary>
    public Uri? GatewayUri { get; set; }
}
