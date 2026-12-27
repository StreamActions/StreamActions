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
/// Represents a structured field inside a <see cref="DiscordEmbed"/>.
/// </summary>
public sealed record DiscordEmbedField
{
    #region Public Properties

    /// <summary>
    /// Gets a value indicating whether this field should display inline alongside neighboring fields.
    /// </summary>
    [JsonPropertyName("inline")]
    public bool? Inline { get; init; }

    /// <summary>
    /// Gets the name of the field (up to 256 characters).
    /// </summary>
    [JsonPropertyName("name")]
    public string? Name { get; init; }

    /// <summary>
    /// Gets the value of the field (up to 1024 characters).
    /// </summary>
    [JsonPropertyName("value")]
    public string? Value { get; init; }

    #endregion Public Properties
}
