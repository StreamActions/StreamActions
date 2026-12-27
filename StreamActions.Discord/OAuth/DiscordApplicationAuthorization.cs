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

using StreamActions.Discord.Models;
using System.Text.Json.Serialization;

namespace StreamActions.Discord.OAuth;

/// <summary>
/// Represents the current OAuth2 authorization metadata returned by <c>GET /oauth2/@me</c>.
/// </summary>
public sealed record DiscordApplicationAuthorization
{
    #region Public Properties

    /// <summary>
    /// Gets the partial OAuth2 application object.
    /// </summary>
    [JsonPropertyName("application")]
    public DiscordApplication? Application { get; init; }

    /// <summary>
    /// Gets the UTC timestamp when the current access token expires.
    /// </summary>
    [JsonPropertyName("expires")]
    public DateTimeOffset? Expires { get; init; }

    /// <summary>
    /// Gets the list of OAuth2 scopes granted to the access token.
    /// </summary>
    [JsonPropertyName("scopes")]
    public IReadOnlyList<string>? Scopes { get; init; }

    /// <summary>
    /// Gets the user who authorized the token, if the <c>identify</c> scope was granted.
    /// </summary>
    [JsonPropertyName("user")]
    public DiscordUser? User { get; init; }

    #endregion Public Properties
}
