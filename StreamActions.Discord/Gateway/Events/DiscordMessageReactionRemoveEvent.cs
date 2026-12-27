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
using System.Text.Json.Serialization;

namespace StreamActions.Discord.Gateway.Events;

/// <summary>
/// Represents the Gateway <c>MESSAGE_REACTION_REMOVE</c> dispatch event payload.
/// </summary>
public sealed record DiscordMessageReactionRemoveEvent
{
    #region Public Properties

    /// <summary>
    /// Gets the channel snowflake ID containing the message.
    /// </summary>
    [JsonPropertyName("channel_id")]
    public string? ChannelId { get; init; }

    /// <summary>
    /// Gets the emoji that was removed.
    /// </summary>
    [JsonPropertyName("emoji")]
    public DiscordEmoji? Emoji { get; init; }

    /// <summary>
    /// Gets the guild snowflake ID, if in a guild.
    /// </summary>
    [JsonPropertyName("guild_id")]
    public string? GuildId { get; init; }

    /// <summary>
    /// Gets the message snowflake ID.
    /// </summary>
    [JsonPropertyName("message_id")]
    public string? MessageId { get; init; }

    /// <summary>
    /// Gets the user snowflake ID of the member whose reaction was removed.
    /// </summary>
    [JsonPropertyName("user_id")]
    public string? UserId { get; init; }

    #endregion Public Properties
}
