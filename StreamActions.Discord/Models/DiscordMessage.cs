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
using StreamActions.Discord.Components;
using System.Text.Json.Serialization;

namespace StreamActions.Discord.Models;

/// <summary>
/// Represents a message sent in a Discord channel or thread.
/// </summary>
[DocParser("Discord Message Resource", 282, "https://docs.discord.com/developers/resources/message", "discord/DiscordParser")]
public sealed record DiscordMessage
{
    #region Public Properties

    /// <summary>
    /// Gets any attached files on the message.
    /// </summary>
    [JsonPropertyName("attachments")]
    public IReadOnlyList<DiscordAttachment>? Attachments { get; init; }

    /// <summary>
    /// Gets the author of this message.
    /// </summary>
    [JsonPropertyName("author")]
    public DiscordUser? Author { get; init; }

    /// <summary>
    /// Gets the ID of the channel the message was sent in.
    /// </summary>
    [JsonPropertyName("channel_id")]
    public string? ChannelId { get; init; }

    /// <summary>
    /// Gets the interactive components attached to the message.
    /// </summary>
    [JsonPropertyName("components")]
    public IReadOnlyList<DiscordMessageComponent>? Components { get; init; }

    /// <summary>
    /// Gets the text contents of the message.
    /// </summary>
    [JsonPropertyName("content")]
    public string? Content { get; init; }

    /// <summary>
    /// Gets the timestamp when this message was last edited.
    /// </summary>
    [JsonPropertyName("edited_timestamp")]
    public DateTimeOffset? EditedTimestamp { get; init; }

    /// <summary>
    /// Gets any embedded rich content in the message.
    /// </summary>
    [JsonPropertyName("embeds")]
    public IReadOnlyList<DiscordEmbed>? Embeds { get; init; }

    /// <summary>
    /// Gets the <see cref="DiscordMessageFlags"/> bitfield on the message.
    /// </summary>
    [JsonPropertyName("flags")]
    public DiscordMessageFlags? Flags { get; init; }

    /// <summary>
    /// Gets the guild snowflake ID, when received via Gateway guild message events.
    /// </summary>
    [JsonPropertyName("guild_id")]
    public string? GuildId { get; init; }

    /// <summary>
    /// Gets the message snowflake ID.
    /// </summary>
    [JsonPropertyName("id")]
    public string? Id { get; init; }

    /// <summary>
    /// Gets member properties for the author, when received via Gateway guild message events.
    /// </summary>
    [JsonPropertyName("member")]
    public DiscordGuildMember? Member { get; init; }

    /// <summary>
    /// Gets a value indicating whether this message mentions everyone.
    /// </summary>
    [JsonPropertyName("mention_everyone")]
    public bool? MentionEveryone { get; init; }

    /// <summary>
    /// Gets role IDs specifically mentioned in this message.
    /// </summary>
    [JsonPropertyName("mention_roles")]
    public IReadOnlyList<string>? MentionRoles { get; init; }

    /// <summary>
    /// Gets users specifically mentioned in the message.
    /// </summary>
    [JsonPropertyName("mentions")]
    public IReadOnlyList<DiscordUser>? Mentions { get; init; }

    /// <summary>
    /// Gets crossposted or reply reference data associated with the message.
    /// </summary>
    [JsonPropertyName("message_reference")]
    public DiscordMessageReference? MessageReference { get; init; }

    /// <summary>
    /// Gets the optional nonce used for validating a message was sent.
    /// </summary>
    [JsonPropertyName("nonce")]
    public string? Nonce { get; init; }

    /// <summary>
    /// Gets a value indicating whether this message is pinned.
    /// </summary>
    [JsonPropertyName("pinned")]
    public bool? Pinned { get; init; }

    /// <summary>
    /// Gets reactions present on the message.
    /// </summary>
    [JsonPropertyName("reactions")]
    public IReadOnlyList<DiscordReaction>? Reactions { get; init; }

    /// <summary>
    /// Gets the thread that was started from this message, if any.
    /// </summary>
    [JsonPropertyName("thread")]
    public DiscordChannel? Thread { get; init; }

    /// <summary>
    /// Gets the timestamp when this message was sent.
    /// </summary>
    [JsonPropertyName("timestamp")]
    public DateTimeOffset? Timestamp { get; init; }

    /// <summary>
    /// Gets a value indicating whether this was a TTS message.
    /// </summary>
    [JsonPropertyName("tts")]
    public bool? Tts { get; init; }

    /// <summary>
    /// Gets the Discord message type code.
    /// </summary>
    [JsonPropertyName("type")]
    public int? Type { get; init; }

    /// <summary>
    /// Gets the webhook ID if the message was generated by a webhook.
    /// </summary>
    [JsonPropertyName("webhook_id")]
    public string? WebhookId { get; init; }

    #endregion Public Properties
}
