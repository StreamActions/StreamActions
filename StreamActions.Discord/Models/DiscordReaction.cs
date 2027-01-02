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

using System.Text.Json.Serialization;

namespace StreamActions.Discord.Models;

/// <summary>
/// Represents reaction counts for an emoji on a Discord message.
/// </summary>
public sealed record DiscordReaction
{
    #region Public Properties

    /// <summary>
    /// Gets the total number of times this emoji has been used to react.
    /// </summary>
    [JsonPropertyName("count")]
    public int? Count { get; init; }

    /// <summary>
    /// Gets the emoji used for the reaction.
    /// </summary>
    [JsonPropertyName("emoji")]
    public DiscordEmoji? Emoji { get; init; }

    /// <summary>
    /// Gets a value indicating whether the current user reacted using this emoji.
    /// </summary>
    [JsonPropertyName("me")]
    public bool? Me { get; init; }

    #endregion Public Properties
}
