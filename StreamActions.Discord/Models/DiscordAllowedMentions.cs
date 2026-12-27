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
/// Controls which mentions are parsed and pinged when sending or editing a Discord message.
/// </summary>
public sealed record DiscordAllowedMentions
{
    #region Public Properties

    /// <summary>
    /// Gets the allowed mention types (such as <c>roles</c>, <c>users</c>, or <c>everyone</c>).
    /// </summary>
    [JsonPropertyName("parse")]
    public IReadOnlyList<string>? Parse { get; init; }

    /// <summary>
    /// Gets a value indicating whether to mention the author of the replied-to message.
    /// </summary>
    [JsonPropertyName("replied_user")]
    public bool? RepliedUser { get; init; }

    /// <summary>
    /// Gets an explicit list of role snowflake IDs to mention (up to 100).
    /// </summary>
    [JsonPropertyName("roles")]
    public IReadOnlyList<string>? Roles { get; init; }

    /// <summary>
    /// Gets an explicit list of user snowflake IDs to mention (up to 100).
    /// </summary>
    [JsonPropertyName("users")]
    public IReadOnlyList<string>? Users { get; init; }

    #endregion Public Properties
}
