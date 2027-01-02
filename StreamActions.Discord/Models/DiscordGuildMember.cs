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

using StreamActions.Discord.Permissions;
using System.Text.Json.Serialization;

namespace StreamActions.Discord.Models;

/// <summary>
/// Represents a Discord guild member object.
/// </summary>
public sealed record DiscordGuildMember
{
    #region Public Properties

    /// <summary>
    /// Gets the member's guild avatar hash.
    /// </summary>
    [JsonPropertyName("avatar")]
    public string? Avatar { get; init; }

    /// <summary>
    /// Gets the UTC timestamp until which the user is timed out in the guild.
    /// </summary>
    [JsonPropertyName("communication_disabled_until")]
    public DateTimeOffset? CommunicationDisabledUntil { get; init; }

    /// <summary>
    /// Gets a value indicating whether the user is deafened in voice channels.
    /// </summary>
    [JsonPropertyName("deaf")]
    public bool? Deaf { get; init; }

    /// <summary>
    /// Gets the member flags bitfield.
    /// </summary>
    [JsonPropertyName("flags")]
    public int? Flags { get; init; }

    /// <summary>
    /// Gets the timestamp when the user joined the guild.
    /// </summary>
    [JsonPropertyName("joined_at")]
    public DateTimeOffset? JoinedAt { get; init; }

    /// <summary>
    /// Gets a value indicating whether the user is muted in voice channels.
    /// </summary>
    [JsonPropertyName("mute")]
    public bool? Mute { get; init; }

    /// <summary>
    /// Gets this user's guild nickname.
    /// </summary>
    [JsonPropertyName("nick")]
    public string? Nick { get; init; }

    /// <summary>
    /// Gets a value indicating whether the user has not yet passed the guild's Membership Screening requirements.
    /// </summary>
    [JsonPropertyName("pending")]
    public bool? Pending { get; init; }

    /// <summary>
    /// Gets the total permissions of the member in the channel, including overwrites.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Returned in interaction payloads.
    /// </para>
    /// </remarks>
    [JsonPropertyName("permissions")]
    public DiscordPermissions? Permissions { get; init; }

    /// <summary>
    /// Gets the timestamp when the user started boosting the guild.
    /// </summary>
    [JsonPropertyName("premium_since")]
    public DateTimeOffset? PremiumSince { get; init; }

    /// <summary>
    /// Gets the list of role snowflake IDs assigned to the member.
    /// </summary>
    [JsonPropertyName("roles")]
    public IReadOnlyList<string>? Roles { get; init; }

    /// <summary>
    /// Gets the underlying Discord user object.
    /// </summary>
    [JsonPropertyName("user")]
    public DiscordUser? User { get; init; }

    #endregion Public Properties
}
