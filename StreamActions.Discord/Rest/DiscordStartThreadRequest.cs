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
using System.Text.Json.Serialization;

namespace StreamActions.Discord.Rest;

/// <summary>
/// Request payload for creating a Discord thread with or without a starter message.
/// </summary>
public sealed record DiscordStartThreadRequest
{
    #region Public Properties

    /// <summary>
    /// Gets the duration in minutes after which the thread automatically archives.
    /// </summary>
    [JsonPropertyName("auto_archive_duration")]
    public int? AutoArchiveDuration { get; init; }

    /// <summary>
    /// Gets a value indicating whether non-moderators can add other non-moderators when creating a private thread.
    /// </summary>
    [JsonPropertyName("invitable")]
    public bool? Invitable { get; init; }

    /// <summary>
    /// Gets the thread name (1 to 100 characters).
    /// </summary>
    [JsonPropertyName("name")]
    public string? Name { get; init; }

    /// <summary>
    /// Gets the slowmode delay in seconds between messages per user.
    /// </summary>
    [JsonPropertyName("rate_limit_per_user")]
    public int? RateLimitPerUser { get; init; }

    /// <summary>
    /// Gets the thread channel type when starting a thread without a message.
    /// </summary>
    [JsonPropertyName("type")]
    public DiscordChannel.DiscordChannelTypes? Type { get; init; }

    #endregion Public Properties
}
