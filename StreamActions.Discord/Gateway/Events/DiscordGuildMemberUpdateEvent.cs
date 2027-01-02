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

namespace StreamActions.Discord.Gateway.Events;

/// <summary>
/// Represents the Gateway <c>GUILD_MEMBER_UPDATE</c> dispatch event payload.
/// </summary>
public sealed record DiscordGuildMemberUpdateEvent
{
    #region Public Properties

    /// <summary>
    /// Gets the member's guild avatar hash.
    /// </summary>
    [JsonPropertyName("avatar")]
    public string? Avatar { get; init; }

    /// <summary>
    /// Gets the UTC timestamp until which the member is timed out.
    /// </summary>
    [JsonPropertyName("communication_disabled_until")]
    public DateTimeOffset? CommunicationDisabledUntil { get; init; }

    /// <summary>
    /// Gets a value indicating whether the member is server-deafened.
    /// </summary>
    [JsonPropertyName("deaf")]
    public bool? Deaf { get; init; }

    /// <summary>
    /// Gets the guild snowflake ID.
    /// </summary>
    [JsonPropertyName("guild_id")]
    public string? GuildId { get; init; }

    /// <summary>
    /// Gets the timestamp when the member joined the guild.
    /// </summary>
    [JsonPropertyName("joined_at")]
    public DateTimeOffset? JoinedAt { get; init; }

    /// <summary>
    /// Gets a value indicating whether the member is server-muted.
    /// </summary>
    [JsonPropertyName("mute")]
    public bool? Mute { get; init; }

    /// <summary>
    /// Gets the member's updated guild nickname.
    /// </summary>
    [JsonPropertyName("nick")]
    public string? Nick { get; init; }

    /// <summary>
    /// Gets a value indicating whether the member is pending Membership Screening.
    /// </summary>
    [JsonPropertyName("pending")]
    public bool? Pending { get; init; }

    /// <summary>
    /// Gets the timestamp when the member started boosting the guild.
    /// </summary>
    [JsonPropertyName("premium_since")]
    public DateTimeOffset? PremiumSince { get; init; }

    /// <summary>
    /// Gets the updated list of role snowflake IDs assigned to the member.
    /// </summary>
    [JsonPropertyName("roles")]
    public IReadOnlyList<string>? Roles { get; init; }

    /// <summary>
    /// Gets the updated Discord user object.
    /// </summary>
    [JsonPropertyName("user")]
    public DiscordUser? User { get; init; }

    #endregion Public Properties
}
