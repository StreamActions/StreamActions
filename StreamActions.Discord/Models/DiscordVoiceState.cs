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
/// Represents a user's voice connection state in a Discord guild.
/// </summary>
[DocParser("Discord Voice Resource", 282, "https://docs.discord.com/developers/resources/voice", "discord/DiscordParser")]
public sealed record DiscordVoiceState
{
    #region Public Properties

    /// <summary>
    /// Gets the voice channel ID this user is connected to, or <see langword="null"/> if disconnected.
    /// </summary>
    [JsonPropertyName("channel_id")]
    public string? ChannelId { get; init; }

    /// <summary>
    /// Gets a value indicating whether this user is server-deafened.
    /// </summary>
    [JsonPropertyName("deaf")]
    public bool? Deaf { get; init; }

    /// <summary>
    /// Gets the guild snowflake ID this voice state is for.
    /// </summary>
    [JsonPropertyName("guild_id")]
    public string? GuildId { get; init; }

    /// <summary>
    /// Gets the guild member this voice state is for.
    /// </summary>
    [JsonPropertyName("member")]
    public DiscordGuildMember? Member { get; init; }

    /// <summary>
    /// Gets a value indicating whether this user is server-muted.
    /// </summary>
    [JsonPropertyName("mute")]
    public bool? Mute { get; init; }

    /// <summary>
    /// Gets the timestamp at which the user requested to speak in a stage channel.
    /// </summary>
    [JsonPropertyName("request_to_speak_timestamp")]
    public DateTimeOffset? RequestToSpeakTimestamp { get; init; }

    /// <summary>
    /// Gets a value indicating whether this user is locally deafened.
    /// </summary>
    [JsonPropertyName("self_deaf")]
    public bool? SelfDeaf { get; init; }

    /// <summary>
    /// Gets a value indicating whether this user is locally muted.
    /// </summary>
    [JsonPropertyName("self_mute")]
    public bool? SelfMute { get; init; }

    /// <summary>
    /// Gets a value indicating whether this user is streaming using Go Live.
    /// </summary>
    [JsonPropertyName("self_stream")]
    public bool? SelfStream { get; init; }

    /// <summary>
    /// Gets a value indicating whether this user's camera is enabled.
    /// </summary>
    [JsonPropertyName("self_video")]
    public bool? SelfVideo { get; init; }

    /// <summary>
    /// Gets the session ID for this voice state.
    /// </summary>
    [JsonPropertyName("session_id")]
    public string? SessionId { get; init; }

    /// <summary>
    /// Gets a value indicating whether this user's permission to speak is denied.
    /// </summary>
    [JsonPropertyName("suppress")]
    public bool? Suppress { get; init; }

    /// <summary>
    /// Gets the user snowflake ID this voice state is for.
    /// </summary>
    [JsonPropertyName("user_id")]
    public string? UserId { get; init; }

    #endregion Public Properties
}
