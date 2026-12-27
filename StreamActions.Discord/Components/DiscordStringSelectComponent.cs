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

namespace StreamActions.Discord.Components;

/// <summary>
/// Represents a string select menu component inside an <see cref="DiscordActionRowComponent"/>.
/// </summary>
public sealed record DiscordStringSelectComponent : DiscordMessageComponent
{
    #region Public Properties

    /// <summary>
    /// Gets the developer-defined custom identifier for the select menu (up to 100 characters).
    /// </summary>
    [JsonPropertyName("custom_id")]
    public string? CustomId { get; init; }

    /// <summary>
    /// Gets a value indicating whether the select menu is disabled.
    /// </summary>
    [JsonPropertyName("disabled")]
    public bool? Disabled { get; init; }

    /// <summary>
    /// Gets the maximum number of items that can be chosen (1 to 25).
    /// </summary>
    [JsonPropertyName("max_values")]
    public int? MaxValues { get; init; }

    /// <summary>
    /// Gets the minimum number of items that must be chosen (0 to 25).
    /// </summary>
    [JsonPropertyName("min_values")]
    public int? MinValues { get; init; }

    /// <summary>
    /// Gets the choices available in the select menu (up to 25 options).
    /// </summary>
    [JsonPropertyName("options")]
    public IReadOnlyList<DiscordSelectOption>? Options { get; init; }

    /// <summary>
    /// Gets the placeholder text displayed when no option is selected (up to 150 characters).
    /// </summary>
    [JsonPropertyName("placeholder")]
    public string? Placeholder { get; init; }

    /// <summary>
    /// Gets the component type discriminator (<see cref="DiscordComponentTypes.StringSelect"/>).
    /// </summary>
    [JsonPropertyName("type")]
    public override DiscordComponentTypes Type => DiscordComponentTypes.StringSelect;

    #endregion Public Properties
}
