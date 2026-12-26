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

using StreamActions.Common.Attributes;
using StreamActions.Common.Extensions;
using StreamActions.Common.Net;
using StreamActions.YouTube.Api;
using StreamActions.YouTube.Api.Common;
using StreamActions.YouTube.Exceptions;
using System.Text.Json.Serialization;

namespace StreamActions.YouTube.OAuth;

/// <summary>
/// Represents and retrieves Google OpenID Connect UserInfo claims for an authenticated user.
/// </summary>
[DocParser("Google OpenID Connect", 281, "https://developers.google.com/identity/openid-connect/openid-connect", "youtube/YouTubeGenericDocumentationParser")]
public sealed record GoogleUserInfo : JsonApiResponse
{
    #region Public Constants

    /// <summary>
    /// The default Google OpenID Connect UserInfo endpoint URI.
    /// </summary>
    public const string DefaultUserInfoEndpoint = "https://openidconnect.googleapis.com/v1/userinfo";

    #endregion Public Constants

    #region Public Properties

    /// <summary>
    /// The user's email address, if the <c>email</c> scope was granted.
    /// </summary>
    [JsonPropertyName("email")]
    public string? Email { get; init; }

    /// <summary>
    /// Whether the user's email address is verified by Google.
    /// </summary>
    [JsonPropertyName("email_verified")]
    [JsonConverter(typeof(JsonStringOrBooleanConverter))]
    public bool? EmailVerified { get; init; }

    /// <summary>
    /// The user's family (last) name, if the <c>profile</c> scope was granted.
    /// </summary>
    [JsonPropertyName("family_name")]
    public string? FamilyName { get; init; }

    /// <summary>
    /// The user's given (first) name, if the <c>profile</c> scope was granted.
    /// </summary>
    [JsonPropertyName("given_name")]
    public string? GivenName { get; init; }

    /// <summary>
    /// The user's BCP-47 locale preference.
    /// </summary>
    [JsonPropertyName("locale")]
    public string? Locale { get; init; }

    /// <summary>
    /// The user's full display name, if the <c>profile</c> scope was granted.
    /// </summary>
    [JsonPropertyName("name")]
    public string? Name { get; init; }

    /// <summary>
    /// The URI of the user's profile picture, if the <c>profile</c> scope was granted.
    /// </summary>
    [JsonPropertyName("picture")]
    public Uri? Picture { get; init; }

    /// <summary>
    /// The unique Google OpenID Connect subject identifier for the user.
    /// </summary>
    [JsonPropertyName("sub")]
    public string? Subject { get; init; }

    #endregion Public Properties

    #region Public Methods

    /// <summary>
    /// Retrieves OpenID Connect UserInfo claims for the authenticated user on <paramref name="session"/>.
    /// </summary>
    /// <param name="session">The <see cref="YouTubeSession"/> authorized with <see cref="YouTubeScope.OpenId"/>, <see cref="YouTubeScope.Profile"/>, or <see cref="YouTubeScope.Email"/>.</param>
    /// <param name="userInfoEndpoint">Optional UserInfo endpoint URI override.</param>
    /// <returns>A <see cref="GoogleUserInfo"/> containing the requested claims or error details.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="session"/> is <see langword="null"/>.</exception>
    /// <exception cref="InvalidOperationException"><see cref="YouTubeSession.Token"/> or <see cref="YouTubeToken.AccessToken"/> is missing.</exception>
    /// <exception cref="YouTubeScopeMissingException">The token has explicit scopes that omit <see cref="YouTubeScope.OpenId"/>, <see cref="YouTubeScope.Profile"/>, and <see cref="YouTubeScope.Email"/>.</exception>
    /// <remarks>
    /// <para>
    /// Response Codes:
    /// <list type="table">
    /// <item>
    /// <term>200 OK</term>
    /// <description>Successfully retrieved the Google OpenID Connect UserInfo claims.</description>
    /// </item>
    /// <item>
    /// <term>401 Unauthorized</term>
    /// <description>The access token is invalid or expired.</description>
    /// </item>
    /// </list>
    /// </para>
    /// </remarks>
    public static async Task<GoogleUserInfo?> GetAsync(YouTubeSession session, string? userInfoEndpoint = null)
    {
        ArgumentNullException.ThrowIfNull(session);
        session.RequireUserToken(YouTubeScope.OpenId, YouTubeScope.Profile, YouTubeScope.Email);

        Uri endpoint = !string.IsNullOrWhiteSpace(userInfoEndpoint)
            ? new(userInfoEndpoint)
            : YouTubeApi.ResolveOAuthUri(session, DefaultUserInfoEndpoint, "/userinfo");

        HttpResponseMessage response = await YouTubeApi.PerformHttpRequest(HttpMethod.Get, endpoint, session).ConfigureAwait(false);
        return await response.ReadFromJsonAsync<GoogleUserInfo>(YouTubeApi.SerializerOptions, session.CancellationToken).ConfigureAwait(false);
    }

    #endregion Public Methods
}
