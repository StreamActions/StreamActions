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
using System.Text.Json.Serialization;

namespace StreamActions.Discord.Models;

/// <summary>
/// Represents a Discord guild or DM channel or thread object.
/// </summary>
[DocParser("Discord Channel Resource", 282, "https://docs.discord.com/developers/resources/channel", "discord/DiscordParser")]
public sealed record DiscordChannel
{
    #region Public Enums

    /// <summary>
    /// Identifies the Discord channel type.
    /// </summary>
    public enum DiscordChannelTypes
    {
        /// <summary>
        /// A text channel within a server.
        /// </summary>
        GuildText = 0,

        /// <summary>
        /// A direct message between users.
        /// </summary>
        Dm = 1,

        /// <summary>
        /// A voice channel within a server.
        /// </summary>
        GuildVoice = 2,

        /// <summary>
        /// A direct message between multiple users.
        /// </summary>
        GroupDm = 3,

        /// <summary>
        /// An organizational category containing up to 50 channels.
        /// </summary>
        GuildCategory = 4,

        /// <summary>
        /// A channel that users can follow and crosspost into their own server.
        /// </summary>
        GuildAnnouncement = 5,

        /// <summary>
        /// A temporary sub-channel within a <see cref="GuildAnnouncement"/> channel.
        /// </summary>
        AnnouncementThread = 10,

        /// <summary>
        /// A temporary sub-channel within a <see cref="GuildText"/> or <see cref="GuildForum"/> channel.
        /// </summary>
        PublicThread = 11,

        /// <summary>
        /// A temporary sub-channel within a <see cref="GuildText"/> channel viewable by invited users and moderators.
        /// </summary>
        PrivateThread = 12,

        /// <summary>
        /// A voice channel for hosting events with an audience.
        /// </summary>
        GuildStageVoice = 13,

        /// <summary>
        /// The channel in a hub containing the listed servers.
        /// </summary>
        GuildDirectory = 14,

        /// <summary>
        /// A channel that can only contain threads.
        /// </summary>
        GuildForum = 15,

        /// <summary>
        /// A channel that can only contain media threads.
        /// </summary>
        GuildMedia = 16
    }

    #endregion Public Enums

    #region Public Properties

    /// <summary>
    /// Gets the bitrate in bits of the voice channel.
    /// </summary>
    [JsonPropertyName("bitrate")]
    public int? Bitrate { get; init; }

    /// <summary>
    /// Gets the default duration in minutes before newly created threads auto-archive.
    /// </summary>
    [JsonPropertyName("default_auto_archive_duration")]
    public int? DefaultAutoArchiveDuration { get; init; }

    /// <summary>
    /// Gets the channel flags bitfield.
    /// </summary>
    [JsonPropertyName("flags")]
    public int? Flags { get; init; }

    /// <summary>
    /// Gets the guild snowflake ID, if this is a guild channel.
    /// </summary>
    [JsonPropertyName("guild_id")]
    public string? GuildId { get; init; }

    /// <summary>
    /// Gets the channel snowflake ID.
    /// </summary>
    [JsonPropertyName("id")]
    public string? Id { get; init; }

    /// <summary>
    /// Gets the ID of the last message sent in this channel.
    /// </summary>
    [JsonPropertyName("last_message_id")]
    public string? LastMessageId { get; init; }

    /// <summary>
    /// Gets an approximate count of users in a thread, capped at 50.
    /// </summary>
    [JsonPropertyName("member_count")]
    public int? MemberCount { get; init; }

    /// <summary>
    /// Gets the number of messages in a thread, not including deleted messages.
    /// </summary>
    [JsonPropertyName("message_count")]
    public int? MessageCount { get; init; }

    /// <summary>
    /// Gets the channel name.
    /// </summary>
    [JsonPropertyName("name")]
    public string? Name { get; init; }

    /// <summary>
    /// Gets a value indicating whether the channel is marked NSFW.
    /// </summary>
    [JsonPropertyName("nsfw")]
    public bool? Nsfw { get; init; }

    /// <summary>
    /// Gets the ID of the creator of a thread or group DM.
    /// </summary>
    [JsonPropertyName("owner_id")]
    public string? OwnerId { get; init; }

    /// <summary>
    /// Gets the ID of the parent category or parent text channel for a thread.
    /// </summary>
    [JsonPropertyName("parent_id")]
    public string? ParentId { get; init; }

    /// <summary>
    /// Gets explicit permission overwrites for members and roles.
    /// </summary>
    [JsonPropertyName("permission_overwrites")]
    public IReadOnlyList<DiscordPermissionOverwrite>? PermissionOverwrites { get; init; }

    /// <summary>
    /// Gets the sorting position of the channel.
    /// </summary>
    [JsonPropertyName("position")]
    public int? Position { get; init; }

    /// <summary>
    /// Gets the slowmode delay in seconds between messages per user.
    /// </summary>
    [JsonPropertyName("rate_limit_per_user")]
    public int? RateLimitPerUser { get; init; }

    /// <summary>
    /// Gets thread-specific fields when <see cref="Type"/> is a thread channel.
    /// </summary>
    [JsonPropertyName("thread_metadata")]
    public DiscordThreadMetadata? ThreadMetadata { get; init; }

    /// <summary>
    /// Gets the channel topic.
    /// </summary>
    [JsonPropertyName("topic")]
    public string? Topic { get; init; }

    /// <summary>
    /// Gets the <see cref="DiscordChannelTypes"/> value for this channel.
    /// </summary>
    [JsonPropertyName("type")]
    public DiscordChannelTypes? Type { get; init; }

    /// <summary>
    /// Gets the user limit of the voice channel.
    /// </summary>
    [JsonPropertyName("user_limit")]
    public int? UserLimit { get; init; }

    #endregion Public Properties
}
