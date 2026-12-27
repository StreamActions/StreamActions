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

namespace StreamActions.Discord.Rest;

/// <summary>
/// Request payload for modifying channel or thread settings (<c>PATCH /channels/{channel_id}</c>).
/// </summary>
public sealed record DiscordModifyChannelRequest
{
    #region Public Properties

    /// <summary>
    /// Gets a value indicating whether a thread channel is archived.
    /// </summary>
    [JsonPropertyName("archived")]
    public bool? Archived { get; init; }

    /// <summary>
    /// Gets the thread auto-archive duration in minutes (<c>60</c>, <c>1440</c>, <c>4320</c>, or <c>10080</c>).
    /// </summary>
    [JsonPropertyName("auto_archive_duration")]
    public int? AutoArchiveDuration { get; init; }

    /// <summary>
    /// Gets the bitrate in bits for a voice channel.
    /// </summary>
    [JsonPropertyName("bitrate")]
    public int? Bitrate { get; init; }

    /// <summary>
    /// Gets a value indicating whether a thread channel is locked.
    /// </summary>
    [JsonPropertyName("locked")]
    public bool? Locked { get; init; }

    /// <summary>
    /// Gets the new channel name.
    /// </summary>
    [JsonPropertyName("name")]
    public string? Name { get; init; }

    /// <summary>
    /// Gets a value indicating whether the channel is marked NSFW.
    /// </summary>
    [JsonPropertyName("nsfw")]
    public bool? Nsfw { get; init; }

    /// <summary>
    /// Gets the parent category snowflake ID.
    /// </summary>
    [JsonPropertyName("parent_id")]
    public string? ParentId { get; init; }

    /// <summary>
    /// Gets the channel sorting position.
    /// </summary>
    [JsonPropertyName("position")]
    public int? Position { get; init; }

    /// <summary>
    /// Gets the slowmode delay in seconds between messages per user (<c>0</c> to <c>21600</c>).
    /// </summary>
    [JsonPropertyName("rate_limit_per_user")]
    public int? RateLimitPerUser { get; init; }

    /// <summary>
    /// Gets the channel topic (up to 1024 characters).
    /// </summary>
    [JsonPropertyName("topic")]
    public string? Topic { get; init; }

    /// <summary>
    /// Gets the user limit for a voice channel.
    /// </summary>
    [JsonPropertyName("user_limit")]
    public int? UserLimit { get; init; }

    #endregion Public Properties
}
