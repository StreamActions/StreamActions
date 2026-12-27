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

using StreamActions.Common.Attributes;
using System.Diagnostics.CodeAnalysis;
using System.Text;
using System.Text.Json.Serialization;

namespace StreamActions.Discord.Models;

/// <summary>
/// Represents a Discord guild or channel webhook object.
/// </summary>
[DocParser("Discord Webhook Resource", 282, "https://docs.discord.com/developers/resources/webhook", "discord/DiscordParser")]
public sealed record DiscordWebhook
{
    #region Public Enums

    /// <summary>
    /// Identifies the Discord webhook type.
    /// </summary>
    public enum DiscordWebhookTypes
    {
        /// <summary>
        /// An incoming webhook that can post messages to a channel using a generated token.
        /// </summary>
        Incoming = 1,

        /// <summary>
        /// A channel follower webhook that receives published crosspost messages.
        /// </summary>
        ChannelFollower = 2,

        /// <summary>
        /// An application-owned webhook used with interactions.
        /// </summary>
        Application = 3
    }

    #endregion Public Enums

    #region Public Properties

    /// <summary>
    /// Gets the application ID that created this webhook, if application-created.
    /// </summary>
    [JsonPropertyName("application_id")]
    public string? ApplicationId { get; init; }

    /// <summary>
    /// Gets the default avatar hash of the webhook.
    /// </summary>
    [JsonPropertyName("avatar")]
    public string? Avatar { get; init; }

    /// <summary>
    /// Gets the channel snowflake ID this webhook posts to.
    /// </summary>
    [JsonPropertyName("channel_id")]
    public string? ChannelId { get; init; }

    /// <summary>
    /// Gets the guild snowflake ID this webhook belongs to.
    /// </summary>
    [JsonPropertyName("guild_id")]
    public string? GuildId { get; init; }

    /// <summary>
    /// Gets the webhook snowflake ID.
    /// </summary>
    [JsonPropertyName("id")]
    public string? Id { get; init; }

    /// <summary>
    /// Gets the default name of the webhook.
    /// </summary>
    [JsonPropertyName("name")]
    public string? Name { get; init; }

    /// <summary>
    /// Gets the secure execution token for <see cref="DiscordWebhookTypes.Incoming"/> webhooks.
    /// </summary>
    [JsonPropertyName("token")]
    public string? Token { get; init; }

    /// <summary>
    /// Gets the <see cref="DiscordWebhookTypes"/> classification of this webhook.
    /// </summary>
    [JsonPropertyName("type")]
    public DiscordWebhookTypes? Type { get; init; }

    /// <summary>
    /// Gets the full webhook execution URL containing the embedded secret token, if returned.
    /// </summary>
    [JsonPropertyName("url")]
    public Uri? Url { get; init; }

    /// <summary>
    /// Gets the user who created this webhook.
    /// </summary>
    [JsonPropertyName("user")]
    public DiscordUser? User { get; init; }

    #endregion Public Properties

    #region Private Methods

    /// <summary>
    /// Formats record members into <paramref name="builder"/>, redacting sensitive webhook tokens and URLs.
    /// </summary>
    /// <param name="builder">The <see cref="StringBuilder"/> to append to.</param>
    /// <returns><see langword="true"/>.</returns>
    [SuppressMessage("CodeQuality", "IDE0051:Remove unused private members", Justification = "Called by compiler-generated record ToString().")]
    private bool PrintMembers(StringBuilder builder)
    {
        _ = builder.Append(nameof(this.Id)).Append(" = ").Append(this.Id);
        _ = builder.Append(", ").Append(nameof(this.Type)).Append(" = ").Append(this.Type);
        _ = builder.Append(", ").Append(nameof(this.GuildId)).Append(" = ").Append(this.GuildId);
        _ = builder.Append(", ").Append(nameof(this.ChannelId)).Append(" = ").Append(this.ChannelId);
        _ = builder.Append(", ").Append(nameof(this.Name)).Append(" = ").Append(this.Name);
        _ = builder.Append(", ").Append(nameof(this.ApplicationId)).Append(" = ").Append(this.ApplicationId);
        _ = builder.Append(", ").Append(nameof(this.Token)).Append(" = ").Append(string.IsNullOrEmpty(this.Token) ? "[EMPTY]" : "[REDACTED]");
        _ = builder.Append(", ").Append(nameof(this.Url)).Append(" = ").Append(this.Url is null ? "[EMPTY]" : "[REDACTED]");
        return true;
    }

    #endregion Private Methods
}
