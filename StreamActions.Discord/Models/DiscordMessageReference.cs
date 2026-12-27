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

using System.Text.Json.Serialization;

namespace StreamActions.Discord.Models;

/// <summary>
/// Represents crossposted, reply, or forward reference data on a Discord message.
/// </summary>
public sealed record DiscordMessageReference
{
    #region Public Properties

    /// <summary>
    /// Gets the snowflake ID of the originating message's channel.
    /// </summary>
    [JsonPropertyName("channel_id")]
    public string? ChannelId { get; init; }

    /// <summary>
    /// Gets a value indicating whether to error if the referenced message does not exist instead of sending as a normal message.
    /// </summary>
    [JsonPropertyName("fail_if_not_exists")]
    public bool? FailIfNotExists { get; init; }

    /// <summary>
    /// Gets the snowflake ID of the originating message's guild.
    /// </summary>
    [JsonPropertyName("guild_id")]
    public string? GuildId { get; init; }

    /// <summary>
    /// Gets the snowflake ID of the originating message.
    /// </summary>
    [JsonPropertyName("message_id")]
    public string? MessageId { get; init; }

    /// <summary>
    /// Gets the reference type (<c>0</c> for default reply, <c>1</c> for forward).
    /// </summary>
    [JsonPropertyName("type")]
    public int? Type { get; init; }

    #endregion Public Properties
}
