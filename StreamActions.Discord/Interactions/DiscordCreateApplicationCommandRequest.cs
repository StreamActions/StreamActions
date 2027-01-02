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

namespace StreamActions.Discord.Interactions;

/// <summary>
/// Request payload for creating or bulk-overwriting guild Application Commands.
/// </summary>
public sealed record DiscordCreateApplicationCommandRequest
{
    #region Public Properties

    /// <summary>
    /// Gets the default member permissions bitmask required to invoke the command.
    /// </summary>
    [JsonPropertyName("default_member_permissions")]
    public DiscordPermissions? DefaultMemberPermissions { get; init; }

    /// <summary>
    /// Gets the command description (1 to 100 characters for chat input commands).
    /// </summary>
    [JsonPropertyName("description")]
    public string? Description { get; init; }

    /// <summary>
    /// Gets localized command descriptions keyed by Discord locale code.
    /// </summary>
    [JsonPropertyName("description_localizations")]
    public IReadOnlyDictionary<string, string>? DescriptionLocalizations { get; init; }

    /// <summary>
    /// Gets the command name (1 to 32 characters).
    /// </summary>
    [JsonPropertyName("name")]
    public string? Name { get; init; }

    /// <summary>
    /// Gets localized command names keyed by Discord locale code.
    /// </summary>
    [JsonPropertyName("name_localizations")]
    public IReadOnlyDictionary<string, string>? NameLocalizations { get; init; }

    /// <summary>
    /// Gets a value indicating whether the command is age-restricted.
    /// </summary>
    [JsonPropertyName("nsfw")]
    public bool? Nsfw { get; init; }

    /// <summary>
    /// Gets the options, subcommands, and subcommand groups for the command.
    /// </summary>
    [JsonPropertyName("options")]
    public IReadOnlyList<DiscordApplicationCommandOption>? Options { get; init; }

    /// <summary>
    /// Gets the <see cref="DiscordApplicationCommand.DiscordApplicationCommandTypes"/> value.
    /// </summary>
    [JsonPropertyName("type")]
    public DiscordApplicationCommand.DiscordApplicationCommandTypes? Type { get; init; }

    #endregion Public Properties
}
