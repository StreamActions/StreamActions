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

using StreamActions.Discord.Models;
using System.Diagnostics.CodeAnalysis;
using System.Text.Json.Serialization;

namespace StreamActions.Discord.Interactions;

/// <summary>
/// Represents a typed parameter, subcommand, or subcommand group schema for a <see cref="DiscordApplicationCommand"/>.
/// </summary>
public sealed record DiscordApplicationCommandOption
{
    #region Public Enums

    /// <summary>
    /// Identifies the Discord Application Command option type.
    /// </summary>
    public enum DiscordApplicationCommandOptionTypes
    {
        /// <summary>
        /// A nested subcommand option.
        /// </summary>
        SubCommand = 1,

        /// <summary>
        /// A container grouping multiple <see cref="SubCommand"/> entries.
        /// </summary>
        SubCommandGroup = 2,

        /// <summary>
        /// A string parameter.
        /// </summary>
        [SuppressMessage("Naming", "CA1720:Identifier contains type name", Justification = "Matches Discord Application Command option type naming.")]
        String = 3,

        /// <summary>
        /// A 64-bit integer parameter.
        /// </summary>
        [SuppressMessage("Naming", "CA1720:Identifier contains type name", Justification = "Matches Discord Application Command option type naming.")]
        Integer = 4,

        /// <summary>
        /// A boolean parameter.
        /// </summary>
        Boolean = 5,

        /// <summary>
        /// A Discord user parameter.
        /// </summary>
        User = 6,

        /// <summary>
        /// A Discord channel parameter.
        /// </summary>
        Channel = 7,

        /// <summary>
        /// A Discord role parameter.
        /// </summary>
        Role = 8,

        /// <summary>
        /// A parameter accepting either a user or a role.
        /// </summary>
        Mentionable = 9,

        /// <summary>
        /// A double-precision floating-point parameter.
        /// </summary>
        Number = 10,

        /// <summary>
        /// A file attachment parameter.
        /// </summary>
        Attachment = 11
    }

    #endregion Public Enums

    #region Public Properties

    /// <summary>
    /// Gets a value indicating whether autocomplete interactions are enabled for this option.
    /// </summary>
    [JsonPropertyName("autocomplete")]
    public bool? Autocomplete { get; init; }

    /// <summary>
    /// Gets the allowed <see cref="DiscordChannel.DiscordChannelTypes"/> when <see cref="Type"/> is <see cref="DiscordApplicationCommandOptionTypes.Channel"/>.
    /// </summary>
    [JsonPropertyName("channel_types")]
    public IReadOnlyList<DiscordChannel.DiscordChannelTypes>? ChannelTypes { get; init; }

    /// <summary>
    /// Gets static choices available for <see cref="DiscordApplicationCommandOptionTypes.String"/>, <see cref="DiscordApplicationCommandOptionTypes.Integer"/>, or <see cref="DiscordApplicationCommandOptionTypes.Number"/> options.
    /// </summary>
    [JsonPropertyName("choices")]
    public IReadOnlyList<DiscordApplicationCommandOptionChoice>? Choices { get; init; }

    /// <summary>
    /// Gets the option description (1 to 100 characters).
    /// </summary>
    [JsonPropertyName("description")]
    public string? Description { get; init; }

    /// <summary>
    /// Gets localized option descriptions keyed by Discord locale code.
    /// </summary>
    [JsonPropertyName("description_localizations")]
    public IReadOnlyDictionary<string, string>? DescriptionLocalizations { get; init; }

    /// <summary>
    /// Gets the maximum permitted string length for <see cref="DiscordApplicationCommandOptionTypes.String"/> options.
    /// </summary>
    [JsonPropertyName("max_length")]
    public int? MaxLength { get; init; }

    /// <summary>
    /// Gets the maximum permitted numeric value for <see cref="DiscordApplicationCommandOptionTypes.Integer"/> or <see cref="DiscordApplicationCommandOptionTypes.Number"/> options.
    /// </summary>
    [JsonPropertyName("max_value")]
    public double? MaxValue { get; init; }

    /// <summary>
    /// Gets the minimum permitted string length for <see cref="DiscordApplicationCommandOptionTypes.String"/> options.
    /// </summary>
    [JsonPropertyName("min_length")]
    public int? MinLength { get; init; }

    /// <summary>
    /// Gets the minimum permitted numeric value for <see cref="DiscordApplicationCommandOptionTypes.Integer"/> or <see cref="DiscordApplicationCommandOptionTypes.Number"/> options.
    /// </summary>
    [JsonPropertyName("min_value")]
    public double? MinValue { get; init; }

    /// <summary>
    /// Gets the option name (1 to 32 lowercase characters).
    /// </summary>
    [JsonPropertyName("name")]
    public string? Name { get; init; }

    /// <summary>
    /// Gets localized option names keyed by Discord locale code.
    /// </summary>
    [JsonPropertyName("name_localizations")]
    public IReadOnlyDictionary<string, string>? NameLocalizations { get; init; }

    /// <summary>
    /// Gets nested options when <see cref="Type"/> is <see cref="DiscordApplicationCommandOptionTypes.SubCommand"/> or <see cref="DiscordApplicationCommandOptionTypes.SubCommandGroup"/>.
    /// </summary>
    [JsonPropertyName("options")]
    public IReadOnlyList<DiscordApplicationCommandOption>? Options { get; init; }

    /// <summary>
    /// Gets a value indicating whether this parameter is required.
    /// </summary>
    [JsonPropertyName("required")]
    public bool? Required { get; init; }

    /// <summary>
    /// Gets the <see cref="DiscordApplicationCommandOptionTypes"/> value for this option.
    /// </summary>
    [JsonPropertyName("type")]
    public DiscordApplicationCommandOptionTypes? Type { get; init; }

    #endregion Public Properties
}
