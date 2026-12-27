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
using StreamActions.Discord.Permissions;
using System.Diagnostics.CodeAnalysis;
using System.Text;
using System.Text.Json.Serialization;

namespace StreamActions.Discord.Interactions;

/// <summary>
/// Represents an incoming Discord interaction payload received via <c>INTERACTION_CREATE</c>.
/// </summary>
public sealed record DiscordInteraction
{
    #region Public Enums

    /// <summary>
    /// Identifies the Discord interaction type.
    /// </summary>
    public enum DiscordInteractionTypes
    {
        /// <summary>
        /// Gateway/HTTP verification ping.
        /// </summary>
        Ping = 1,

        /// <summary>
        /// Slash or context menu application command invocation.
        /// </summary>
        ApplicationCommand = 2,

        /// <summary>
        /// Button or select menu component interaction.
        /// </summary>
        MessageComponent = 3,

        /// <summary>
        /// Autocomplete suggestion request for an application command option.
        /// </summary>
        ApplicationCommandAutocomplete = 4,

        /// <summary>
        /// Modal dialog submission.
        /// </summary>
        ModalSubmit = 5
    }

    #endregion Public Enums

    #region Public Properties

    /// <summary>
    /// Gets the total permissions the bot has within the interaction channel.
    /// </summary>
    [JsonPropertyName("app_permissions")]
    public DiscordPermissions? AppPermissions { get; init; }

    /// <summary>
    /// Gets the application snowflake ID this interaction is for.
    /// </summary>
    [JsonPropertyName("application_id")]
    public string? ApplicationId { get; init; }

    /// <summary>
    /// Gets the channel where the interaction originated.
    /// </summary>
    [JsonPropertyName("channel")]
    public DiscordChannel? Channel { get; init; }

    /// <summary>
    /// Gets the channel snowflake ID where the interaction originated.
    /// </summary>
    [JsonPropertyName("channel_id")]
    public string? ChannelId { get; init; }

    /// <summary>
    /// Gets the interaction command or component payload data.
    /// </summary>
    [JsonPropertyName("data")]
    public DiscordInteractionData? Data { get; init; }

    /// <summary>
    /// Gets the guild's preferred locale.
    /// </summary>
    [JsonPropertyName("guild_locale")]
    public string? GuildLocale { get; init; }

    /// <summary>
    /// Gets the guild snowflake ID where the interaction originated.
    /// </summary>
    [JsonPropertyName("guild_id")]
    public string? GuildId { get; init; }

    /// <summary>
    /// Gets the interaction snowflake ID.
    /// </summary>
    [JsonPropertyName("id")]
    public string? Id { get; init; }

    /// <summary>
    /// Gets the invoking user's selected locale.
    /// </summary>
    [JsonPropertyName("locale")]
    public string? Locale { get; init; }

    /// <summary>
    /// Gets the guild member object for the invoking user when invoked in a guild.
    /// </summary>
    [JsonPropertyName("member")]
    public DiscordGuildMember? Member { get; init; }

    /// <summary>
    /// Gets the source message for <see cref="DiscordInteractionTypes.MessageComponent"/> interactions.
    /// </summary>
    [JsonPropertyName("message")]
    public DiscordMessage? Message { get; init; }

    /// <summary>
    /// Gets the continuation token used for responding to the interaction within 15 minutes.
    /// </summary>
    [JsonPropertyName("token")]
    public string? Token { get; init; }

    /// <summary>
    /// Gets the <see cref="DiscordInteractionTypes"/> discriminator.
    /// </summary>
    [JsonPropertyName("type")]
    public DiscordInteractionTypes? Type { get; init; }

    /// <summary>
    /// Gets the user object for the invoking user when invoked in a DM.
    /// </summary>
    [JsonPropertyName("user")]
    public DiscordUser? User { get; init; }

    /// <summary>
    /// Gets the read-only interaction format version (<c>1</c>).
    /// </summary>
    [JsonPropertyName("version")]
    public int? Version { get; init; }

    #endregion Public Properties

    #region Private Methods

    /// <summary>
    /// Formats record members into <paramref name="builder"/>, redacting the continuation token.
    /// </summary>
    /// <param name="builder">The <see cref="StringBuilder"/> to append to.</param>
    /// <returns><see langword="true"/>.</returns>
    [SuppressMessage("CodeQuality", "IDE0051:Remove unused private members", Justification = "Called by compiler-generated record ToString().")]
    private bool PrintMembers(StringBuilder builder)
    {
        _ = builder.Append(nameof(this.Id)).Append(" = ").Append(this.Id);
        _ = builder.Append(", ").Append(nameof(this.ApplicationId)).Append(" = ").Append(this.ApplicationId);
        _ = builder.Append(", ").Append(nameof(this.Type)).Append(" = ").Append(this.Type);
        _ = builder.Append(", ").Append(nameof(this.GuildId)).Append(" = ").Append(this.GuildId);
        _ = builder.Append(", ").Append(nameof(this.ChannelId)).Append(" = ").Append(this.ChannelId);
        _ = builder.Append(", ").Append(nameof(this.Token)).Append(" = ").Append(string.IsNullOrEmpty(this.Token) ? "[EMPTY]" : "[REDACTED]");
        return true;
    }

    #endregion Private Methods
}
