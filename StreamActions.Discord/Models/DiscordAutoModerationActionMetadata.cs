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

using System.Text.Json.Serialization;

namespace StreamActions.Discord.Models;

/// <summary>
/// Represents additional configuration metadata for a <see cref="DiscordAutoModerationAction"/>.
/// </summary>
public sealed record DiscordAutoModerationActionMetadata
{
    #region Public Properties

    /// <summary>
    /// Gets the channel ID to which user content should be logged.
    /// </summary>
    [JsonPropertyName("channel_id")]
    public string? ChannelId { get; init; }

    /// <summary>
    /// Gets a custom explanation message shown to members when their message is blocked.
    /// </summary>
    [JsonPropertyName("custom_message")]
    public string? CustomMessage { get; init; }

    /// <summary>
    /// Gets the timeout duration in seconds when the action times out a member.
    /// </summary>
    [JsonPropertyName("duration_seconds")]
    public int? DurationSeconds { get; init; }

    #endregion Public Properties
}
