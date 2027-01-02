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

using StreamActions.Common.Attributes;
using StreamActions.Discord.Permissions;
using System.Text.Json.Serialization;

namespace StreamActions.Discord.Interactions;

/// <summary>
/// Represents a registered Discord Application Command (slash command or context menu command).
/// </summary>
[DocParser("Discord Application Commands", 284, "https://docs.discord.com/developers/interactions/application-commands", "discord/DiscordParser")]
public sealed record DiscordApplicationCommand
{
    #region Public Enums

    /// <summary>
    /// Identifies the type of a Discord Application Command.
    /// </summary>
    public enum DiscordApplicationCommandTypes
    {
        /// <summary>
        /// Slash command triggered by typing <c>/</c> in chat.
        /// </summary>
        ChatInput = 1,

        /// <summary>
        /// Context menu command displayed when right-clicking a user.
        /// </summary>
        User = 2,

        /// <summary>
        /// Context menu command displayed when right-clicking a message.
        /// </summary>
        Message = 3
    }

    #endregion Public Enums

    #region Public Properties

    /// <summary>
    /// Gets the parent application snowflake ID.
    /// </summary>
    [JsonPropertyName("application_id")]
    public string? ApplicationId { get; init; }

    /// <summary>
    /// Gets the default member permissions bitmask required to invoke the command.
    /// </summary>
    [JsonPropertyName("default_member_permissions")]
    public DiscordPermissions? DefaultMemberPermissions { get; init; }

    /// <summary>
    /// Gets the command description shown in the Discord client.
    /// </summary>
    [JsonPropertyName("description")]
    public string? Description { get; init; }

    /// <summary>
    /// Gets localized command descriptions keyed by Discord locale code.
    /// </summary>
    [JsonPropertyName("description_localizations")]
    public IReadOnlyDictionary<string, string>? DescriptionLocalizations { get; init; }

    /// <summary>
    /// Gets the guild snowflake ID if this is a guild-scoped command.
    /// </summary>
    [JsonPropertyName("guild_id")]
    public string? GuildId { get; init; }

    /// <summary>
    /// Gets the command snowflake ID.
    /// </summary>
    [JsonPropertyName("id")]
    public string? Id { get; init; }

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
    /// Gets a value indicating whether this command is age-restricted.
    /// </summary>
    [JsonPropertyName("nsfw")]
    public bool? Nsfw { get; init; }

    /// <summary>
    /// Gets the parameters and subcommands defined for <see cref="DiscordApplicationCommandTypes.ChatInput"/> commands.
    /// </summary>
    [JsonPropertyName("options")]
    public IReadOnlyList<DiscordApplicationCommandOption>? Options { get; init; }

    /// <summary>
    /// Gets the <see cref="DiscordApplicationCommandTypes"/> value for this command.
    /// </summary>
    [JsonPropertyName("type")]
    public DiscordApplicationCommandTypes? Type { get; init; }

    /// <summary>
    /// Gets the autoincrementing version identifier updated on command edits.
    /// </summary>
    [JsonPropertyName("version")]
    public string? Version { get; init; }

    #endregion Public Properties
}
