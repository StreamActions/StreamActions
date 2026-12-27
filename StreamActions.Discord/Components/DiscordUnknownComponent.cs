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

using System.Text.Json;
using System.Text.Json.Serialization;

namespace StreamActions.Discord.Components;

/// <summary>
/// Represents an unrecognized Discord message component preserved during polymorphic deserialization.
/// </summary>
public sealed record DiscordUnknownComponent : DiscordMessageComponent
{
    #region Public Properties

    /// <summary>
    /// Gets the raw component type value reported by Discord.
    /// </summary>
    [JsonPropertyName("type")]
    public override DiscordComponentTypes Type => this.RawType ?? 0;

    /// <summary>
    /// Gets the underlying component type value when deserialized from JSON.
    /// </summary>
    [JsonIgnore]
    public DiscordComponentTypes? RawType { get; init; }

    /// <summary>
    /// Gets the raw JSON payload for forward compatibility.
    /// </summary>
    [JsonIgnore]
    public JsonElement? RawJson { get; init; }

    #endregion Public Properties
}
