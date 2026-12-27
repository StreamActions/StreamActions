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

namespace StreamActions.Discord.Interactions;

/// <summary>
/// Represents a parameter value or nested subcommand option submitted in a <see cref="DiscordInteraction"/>.
/// </summary>
public sealed record DiscordInteractionDataOption
{
    #region Public Properties

    /// <summary>
    /// Gets a value indicating whether this option is currently focused during an autocomplete interaction.
    /// </summary>
    [JsonPropertyName("focused")]
    public bool? Focused { get; init; }

    /// <summary>
    /// Gets the parameter name.
    /// </summary>
    [JsonPropertyName("name")]
    public string? Name { get; init; }

    /// <summary>
    /// Gets nested subcommand or subcommand-group options.
    /// </summary>
    [JsonPropertyName("options")]
    public IReadOnlyList<DiscordInteractionDataOption>? Options { get; init; }

    /// <summary>
    /// Gets the option type discriminator.
    /// </summary>
    [JsonPropertyName("type")]
    public DiscordApplicationCommandOption.DiscordApplicationCommandOptionTypes? Type { get; init; }

    /// <summary>
    /// Gets the submitted option value as raw JSON.
    /// </summary>
    [JsonPropertyName("value")]
    public JsonElement? Value { get; init; }

    #endregion Public Properties
}
