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

using StreamActions.Discord.Permissions;
using System.Text.Json.Serialization;

namespace StreamActions.Discord.Models;

/// <summary>
/// Represents a Discord guild role object.
/// </summary>
public sealed record DiscordRole
{
    #region Public Properties

    /// <summary>
    /// Gets the integer representation of the role's hexadecimal color code.
    /// </summary>
    [JsonPropertyName("color")]
    public int? Color { get; init; }

    /// <summary>
    /// Gets the role flags bitfield.
    /// </summary>
    [JsonPropertyName("flags")]
    public int? Flags { get; init; }

    /// <summary>
    /// Gets a value indicating whether this role is pinned in the user listing.
    /// </summary>
    [JsonPropertyName("hoist")]
    public bool? Hoist { get; init; }

    /// <summary>
    /// Gets the role icon hash.
    /// </summary>
    [JsonPropertyName("icon")]
    public string? Icon { get; init; }

    /// <summary>
    /// Gets the role snowflake ID.
    /// </summary>
    [JsonPropertyName("id")]
    public string? Id { get; init; }

    /// <summary>
    /// Gets a value indicating whether this role is managed by an integration.
    /// </summary>
    [JsonPropertyName("managed")]
    public bool? Managed { get; init; }

    /// <summary>
    /// Gets a value indicating whether this role is mentionable.
    /// </summary>
    [JsonPropertyName("mentionable")]
    public bool? Mentionable { get; init; }

    /// <summary>
    /// Gets the role name.
    /// </summary>
    [JsonPropertyName("name")]
    public string? Name { get; init; }

    /// <summary>
    /// Gets the permissions bitfield assigned to this role.
    /// </summary>
    [JsonPropertyName("permissions")]
    public DiscordPermissions? Permissions { get; init; }

    /// <summary>
    /// Gets the position of this role in the guild hierarchy.
    /// </summary>
    [JsonPropertyName("position")]
    public int? Position { get; init; }

    /// <summary>
    /// Gets the role's Unicode emoji.
    /// </summary>
    [JsonPropertyName("unicode_emoji")]
    public string? UnicodeEmoji { get; init; }

    #endregion Public Properties
}
