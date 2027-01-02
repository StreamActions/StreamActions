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
/// Represents a role or member permission overwrite on a Discord channel.
/// </summary>
public sealed record DiscordPermissionOverwrite
{
    #region Public Properties

    /// <summary>
    /// Gets the allowed permission bitfield.
    /// </summary>
    [JsonPropertyName("allow")]
    public DiscordPermissions? Allow { get; init; }

    /// <summary>
    /// Gets the denied permission bitfield.
    /// </summary>
    [JsonPropertyName("deny")]
    public DiscordPermissions? Deny { get; init; }

    /// <summary>
    /// Gets the role or user snowflake ID targeted by this overwrite.
    /// </summary>
    [JsonPropertyName("id")]
    public string? Id { get; init; }

    /// <summary>
    /// Gets the overwrite target type (<c>0</c> for role, <c>1</c> for member).
    /// </summary>
    [JsonPropertyName("type")]
    public int? Type { get; init; }

    #endregion Public Properties
}
