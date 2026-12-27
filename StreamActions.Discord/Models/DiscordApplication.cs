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

using System.Text.Json.Serialization;

namespace StreamActions.Discord.Models;

/// <summary>
/// Represents summary metadata for a Discord OAuth2 application.
/// </summary>
public sealed record DiscordApplication
{
    #region Public Properties

    /// <summary>
    /// Gets a value indicating whether the bot can be invited by anyone.
    /// </summary>
    [JsonPropertyName("bot_public")]
    public bool? BotPublic { get; init; }

    /// <summary>
    /// Gets a value indicating whether the bot requires an OAuth2 code grant.
    /// </summary>
    [JsonPropertyName("bot_require_code_grant")]
    public bool? BotRequireCodeGrant { get; init; }

    /// <summary>
    /// Gets the description of the application.
    /// </summary>
    [JsonPropertyName("description")]
    public string? Description { get; init; }

    /// <summary>
    /// Gets the public flags of the application.
    /// </summary>
    [JsonPropertyName("flags")]
    public int? Flags { get; init; }

    /// <summary>
    /// Gets the icon hash of the application.
    /// </summary>
    [JsonPropertyName("icon")]
    public string? Icon { get; init; }

    /// <summary>
    /// Gets the application snowflake ID.
    /// </summary>
    [JsonPropertyName("id")]
    public string? Id { get; init; }

    /// <summary>
    /// Gets the name of the application.
    /// </summary>
    [JsonPropertyName("name")]
    public string? Name { get; init; }

    /// <summary>
    /// Gets the hex-encoded key for interaction signature verification.
    /// </summary>
    [JsonPropertyName("verify_key")]
    public string? VerifyKey { get; init; }

    #endregion Public Properties
}
