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
/// Represents the Gateway <c>GUILD_CREATE</c> dispatch event payload.
/// </summary>
public sealed record DiscordGuildCreateEvent
{
    #region Public Properties

    /// <summary>
    /// Gets channels in the guild.
    /// </summary>
    [JsonPropertyName("channels")]
    public IReadOnlyList<DiscordChannel>? Channels { get; init; }

    /// <summary>
    /// Gets custom guild emojis.
    /// </summary>
    [JsonPropertyName("emojis")]
    public IReadOnlyList<DiscordEmoji>? Emojis { get; init; }

    /// <summary>
    /// Gets the guild snowflake ID.
    /// </summary>
    [JsonPropertyName("id")]
    public string? Id { get; init; }

    /// <summary>
    /// Gets the timestamp when the current bot user joined the guild.
    /// </summary>
    [JsonPropertyName("joined_at")]
    public DateTimeOffset? JoinedAt { get; init; }

    /// <summary>
    /// Gets a value indicating whether this guild exceeds Discord's large guild threshold.
    /// </summary>
    [JsonPropertyName("large")]
    public bool? Large { get; init; }

    /// <summary>
    /// Gets the total member count of the guild.
    /// </summary>
    [JsonPropertyName("member_count")]
    public int? MemberCount { get; init; }

    /// <summary>
    /// Gets members included in the initial guild payload.
    /// </summary>
    [JsonPropertyName("members")]
    public IReadOnlyList<DiscordGuildMember>? Members { get; init; }

    /// <summary>
    /// Gets the guild name.
    /// </summary>
    [JsonPropertyName("name")]
    public string? Name { get; init; }

    /// <summary>
    /// Gets the guild owner's user snowflake ID.
    /// </summary>
    [JsonPropertyName("owner_id")]
    public string? OwnerId { get; init; }

    /// <summary>
    /// Gets roles defined in the guild.
    /// </summary>
    [JsonPropertyName("roles")]
    public IReadOnlyList<DiscordRole>? Roles { get; init; }

    /// <summary>
    /// Gets active threads in the guild.
    /// </summary>
    [JsonPropertyName("threads")]
    public IReadOnlyList<DiscordChannel>? Threads { get; init; }

    /// <summary>
    /// Gets a value indicating whether this guild is unavailable due to an outage.
    /// </summary>
    [JsonPropertyName("unavailable")]
    public bool? Unavailable { get; init; }

    /// <summary>
    /// Gets active voice states in the guild.
    /// </summary>
    [JsonPropertyName("voice_states")]
    public IReadOnlyList<DiscordVoiceState>? VoiceStates { get; init; }

    #endregion Public Properties
}
