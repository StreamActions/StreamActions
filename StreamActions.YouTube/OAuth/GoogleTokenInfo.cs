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

using StreamActions.Common.Net;
using System.Text.Json.Serialization;

namespace StreamActions.YouTube.OAuth;

/// <summary>
/// Represents the response returned by Google's OAuth 2.0 <c>tokeninfo</c> endpoint.
/// </summary>
public sealed record GoogleTokenInfo : JsonApiResponse
{
    /// <summary>
    /// The access type granted to the token (<c>online</c> or <c>offline</c>).
    /// </summary>
    [JsonPropertyName("access_type")]
    public string? AccessType { get; init; }

    /// <summary>
    /// The OAuth 2.0 client ID audience of the token.
    /// </summary>
    [JsonPropertyName("aud")]
    public string? Audience { get; init; }

    /// <summary>
    /// The authorized party client ID.
    /// </summary>
    [JsonPropertyName("azp")]
    public string? AuthorizedParty { get; init; }

    /// <summary>
    /// The user's email address, when the <c>email</c> scope was granted.
    /// </summary>
    [JsonPropertyName("email")]
    public string? Email { get; init; }

    /// <summary>
    /// Whether the user's email address has been verified by Google.
    /// </summary>
    [JsonPropertyName("email_verified")]
    [JsonConverter(typeof(JsonStringOrBooleanConverter))]
    public bool? EmailVerified { get; init; }

    /// <summary>
    /// The error description returned by Google when the token is invalid.
    /// </summary>
    [JsonPropertyName("error_description")]
    public string? ErrorDescription { get; init; }

    /// <summary>
    /// The UTC expiration timestamp derived from <see cref="ExpiresUnix"/>.
    /// </summary>
    [JsonIgnore]
    public DateTime? Expires => this.ExpiresUnix.HasValue ? DateTime.UnixEpoch.AddSeconds(this.ExpiresUnix.Value) : null;

    /// <summary>
    /// The remaining token lifetime in seconds.
    /// </summary>
    [JsonPropertyName("expires_in")]
    public int? ExpiresIn { get; init; }

    /// <summary>
    /// The Unix epoch timestamp at which the token expires.
    /// </summary>
    [JsonPropertyName("exp")]
    public long? ExpiresUnix { get; init; }

    /// <summary>
    /// The scopes granted to the inspected access token.
    /// </summary>
    [JsonPropertyName("scope")]
    [JsonConverter(typeof(YouTubeScopeListJsonConverter))]
    public IReadOnlyList<YouTubeScope>? Scopes { get; init; }

    /// <summary>
    /// The Google account subject identifier.
    /// </summary>
    [JsonPropertyName("sub")]
    public string? Subject { get; init; }
}
