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

using StreamActions.Common.Attributes;
using StreamActions.Common.Extensions;
using StreamActions.Common.Net;
using StreamActions.Twitch.Api;
using StreamActions.Twitch.Api.Common;
using System.Text.Json.Serialization;

namespace StreamActions.Twitch.OAuth;

/// <summary>
/// Record containing response data for the Validate endpoint.
/// </summary>
[DocParser("Validate OAuth", 82, "https://dev.twitch.tv/docs/authentication/validate-tokens", "twitch/TwitchValidateParser")]
public sealed record Validate : JsonApiResponse
{

    /// <summary>
    /// The returned Client Id attached to the validated OAuth token.
    /// </summary>
    [JsonPropertyName("client_id")]
    public string? ClientId { get; init; }

    /// <summary>
    /// The approximate DateTime that <see cref="ExpiresIn"/> refers to.
    /// </summary>
    [field: JsonIgnore]
    [JsonIgnore]
    public DateTime Expires { get => field.AddSeconds(this.ExpiresIn); } = TimeProvider.System.GetUtcNow().UtcDateTime;

    /// <summary>
    /// The number of seconds, in server time, until the OAuth token expires.
    /// </summary>
    [JsonPropertyName("expires_in")]
    public int ExpiresIn { get; init; }

    /// <summary>
    /// The login name associated with the OAuth token.
    /// </summary>
    [JsonPropertyName("login")]
    public string? Login { get; init; }

    /// <summary>
    /// The scopes that are authorized under the OAuth token.
    /// </summary>
    [JsonPropertyName("scopes")]
    public IReadOnlyList<string>? Scopes { get; init; }

    /// <summary>
    /// The User Id associated with the OAuth token.
    /// </summary>
    [JsonPropertyName("user_id")]
    public string? UserId { get; init; }

    /// <summary>
    /// Validates the OAuth token assigned to the specified <see cref="TwitchSession"/> using the default Twitch validation endpoint.
    /// </summary>
    /// <param name="session">The <see cref="TwitchSession"/> to validate.</param>
    /// <returns>A <see cref="Validate"/> with the current token data or a Twitch error.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="session"/> is <see langword="null"/>.</exception>
    public static Task<Validate?> ValidateOAuth(TwitchSession session) => ValidateOAuth(session, false, "https://id.twitch.tv/oauth2/validate");

    /// <summary>
    /// Validates the OAuth token assigned to the specified <see cref="TwitchSession"/>.
    /// </summary>
    /// <param name="session">The <see cref="TwitchSession"/> to validate.</param>
    /// <param name="baseAddress">The uri to the Validate endpoint.</param>
    /// <returns>A <see cref="Validate"/> with the current token data or a Twitch error.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="session"/> is <see langword="null"/>.</exception>
    public static Task<Validate?> ValidateOAuth(TwitchSession session, string baseAddress) => ValidateOAuth(session, false, baseAddress);

    /// <summary>
    /// Validates the OAuth token assigned to the specified <see cref="TwitchSession"/>, optionally skipping automatic token refresh on 401 responses.
    /// </summary>
    /// <param name="session">The <see cref="TwitchSession"/> to validate.</param>
    /// <param name="dontRefresh"><see langword="true"/> to skip automatic token refresh if the server returns 401 Unauthorized; otherwise, <see langword="false"/>.</param>
    /// <param name="baseAddress">The uri to the Validate endpoint.</param>
    /// <returns>A <see cref="Validate"/> with the current token data or a Twitch error.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="session"/> is <see langword="null"/>.</exception>
    public static async Task<Validate?> ValidateOAuth(TwitchSession session, bool dontRefresh, string baseAddress = "https://id.twitch.tv/oauth2/validate")
    {
        ArgumentNullException.ThrowIfNull(session);

        HttpResponseMessage response = await TwitchApi.PerformHttpRequest(HttpMethod.Get, new(baseAddress), session, dontRefresh: dontRefresh).ConfigureAwait(false);
        return await response.ReadFromJsonAsync<Validate>(TwitchApi.SerializerOptions, session.CancellationToken).ConfigureAwait(false);
    }
}
