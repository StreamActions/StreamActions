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

namespace StreamActions.Discord.Interactions;

/// <summary>
/// Represents an autocomplete or static choice entry for a <see cref="DiscordApplicationCommandOption"/>.
/// </summary>
public sealed record DiscordApplicationCommandOptionChoice
{
    #region Public Properties

    /// <summary>
    /// Gets the display name shown to users (1 to 100 characters).
    /// </summary>
    [JsonPropertyName("name")]
    public string? Name { get; init; }

    /// <summary>
    /// Gets localized choice display names keyed by Discord locale code.
    /// </summary>
    [JsonPropertyName("name_localizations")]
    public IReadOnlyDictionary<string, string>? NameLocalizations { get; init; }

    /// <summary>
    /// Gets the choice value submitted when selected (string, integer, or double).
    /// </summary>
    [JsonPropertyName("value")]
    public object? Value { get; init; }

    #endregion Public Properties
}
