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

namespace StreamActions.Discord.Components;

/// <summary>
/// Represents a selectable option inside a <see cref="DiscordStringSelectComponent"/>.
/// </summary>
public sealed record DiscordSelectOption
{
    #region Public Properties

    /// <summary>
    /// Gets a value indicating whether this option is rendered as selected by default.
    /// </summary>
    [JsonPropertyName("default")]
    public bool? Default { get; init; }

    /// <summary>
    /// Gets an additional description of the option (up to 100 characters).
    /// </summary>
    [JsonPropertyName("description")]
    public string? Description { get; init; }

    /// <summary>
    /// Gets the partial emoji displayed alongside the option.
    /// </summary>
    [JsonPropertyName("emoji")]
    public DiscordEmoji? Emoji { get; init; }

    /// <summary>
    /// Gets the user-facing name of the option (up to 100 characters).
    /// </summary>
    [JsonPropertyName("label")]
    public string? Label { get; init; }

    /// <summary>
    /// Gets the developer-defined value returned when this option is chosen (up to 100 characters).
    /// </summary>
    [JsonPropertyName("value")]
    public string? Value { get; init; }

    #endregion Public Properties
}
