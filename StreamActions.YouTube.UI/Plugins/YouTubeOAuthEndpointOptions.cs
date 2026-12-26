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

using StreamActions.YouTube.Api;
using StreamActions.YouTube.OAuth;

namespace StreamActions.YouTube.UI.Plugins;

/// <summary>
/// Configurable Google OAuth 2.0, OIDC, and YouTube Data API v3 endpoint overrides, supporting offline test servers.
/// </summary>
public sealed class YouTubeOAuthEndpointOptions
{
    /// <summary>
    /// Gets or sets the Google OAuth 2.0 authorization endpoint URL.
    /// </summary>
    public string AuthorizeEndpoint { get; set; } = GoogleOAuthToken.DefaultAuthorizationEndpoint;

    /// <summary>
    /// Gets or sets the Google OAuth 2.0 token endpoint URL.
    /// </summary>
    public string TokenEndpoint { get; set; } = GoogleOAuthToken.DefaultTokenEndpoint;

    /// <summary>
    /// Gets or sets the Google OAuth 2.0 token revocation endpoint URL.
    /// </summary>
    public string RevokeEndpoint { get; set; } = GoogleOAuthToken.DefaultRevokeEndpoint;

    /// <summary>
    /// Gets or sets the Google OAuth 2.0 tokeninfo endpoint URL.
    /// </summary>
    public string TokenInfoEndpoint { get; set; } = GoogleOAuthToken.DefaultTokenInfoEndpoint;

    /// <summary>
    /// Gets or sets the Google OpenID Connect UserInfo endpoint URL.
    /// </summary>
    public string UserInfoEndpoint { get; set; } = GoogleUserInfo.DefaultUserInfoEndpoint;

    /// <summary>
    /// Gets or sets an optional custom base URI for YouTube Data API v3 REST calls.
    /// </summary>
    public Uri? CustomApiBaseUri { get; set; } = new(YouTubeApi.DefaultBaseAddress);

    /// <summary>
    /// Gets or sets an optional custom base URI for Google OAuth 2.0 and OIDC endpoints.
    /// </summary>
    public Uri? CustomOAuthBaseUri { get; set; }
}
