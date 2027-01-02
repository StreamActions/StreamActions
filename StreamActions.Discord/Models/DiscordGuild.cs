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
using StreamActions.Discord.Permissions;
using System.Text.Json.Serialization;

namespace StreamActions.Discord.Models;

/// <summary>
/// Represents a Discord guild (server) object.
/// </summary>
[DocParser("Discord Guild Resource", 282, "https://docs.discord.com/developers/resources/guild", "discord/DiscordParser")]
public sealed record DiscordGuild
{
    #region Public Properties

    /// <summary>
    /// Gets the ID of the AFK voice channel.
    /// </summary>
    [JsonPropertyName("afk_channel_id")]
    public string? AfkChannelId { get; init; }

    /// <summary>
    /// Gets the AFK timeout in seconds.
    /// </summary>
    [JsonPropertyName("afk_timeout")]
    public int? AfkTimeout { get; init; }

    /// <summary>
    /// Gets the approximate number of members in this guild when requested with <c>with_counts=true</c>.
    /// </summary>
    [JsonPropertyName("approximate_member_count")]
    public int? ApproximateMemberCount { get; init; }

    /// <summary>
    /// Gets the approximate number of non-offline members in this guild when requested with <c>with_counts=true</c>.
    /// </summary>
    [JsonPropertyName("approximate_presence_count")]
    public int? ApproximatePresenceCount { get; init; }

    /// <summary>
    /// Gets the default message notifications level.
    /// </summary>
    [JsonPropertyName("default_message_notifications")]
    public int? DefaultMessageNotifications { get; init; }

    /// <summary>
    /// Gets the description of the guild.
    /// </summary>
    [JsonPropertyName("description")]
    public string? Description { get; init; }

    /// <summary>
    /// Gets the custom guild emojis.
    /// </summary>
    [JsonPropertyName("emojis")]
    public IReadOnlyList<DiscordEmoji>? Emojis { get; init; }

    /// <summary>
    /// Gets the explicit content filter level.
    /// </summary>
    [JsonPropertyName("explicit_content_filter")]
    public int? ExplicitContentFilter { get; init; }

    /// <summary>
    /// Gets the enabled guild feature flags.
    /// </summary>
    [JsonPropertyName("features")]
    public IReadOnlyList<string>? Features { get; init; }

    /// <summary>
    /// Gets the icon hash of the guild.
    /// </summary>
    [JsonPropertyName("icon")]
    public string? Icon { get; init; }

    /// <summary>
    /// Gets the guild snowflake ID.
    /// </summary>
    [JsonPropertyName("id")]
    public string? Id { get; init; }

    /// <summary>
    /// Gets the maximum number of members for the guild.
    /// </summary>
    [JsonPropertyName("max_members")]
    public int? MaxMembers { get; init; }

    /// <summary>
    /// Gets the total number of members in the guild when provided by Gateway <c>GUILD_CREATE</c>.
    /// </summary>
    [JsonPropertyName("member_count")]
    public int? MemberCount { get; init; }

    /// <summary>
    /// Gets the guild name.
    /// </summary>
    [JsonPropertyName("name")]
    public string? Name { get; init; }

    /// <summary>
    /// Gets a value indicating whether the current user is the owner of the guild.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Returned by <c>GET /users/@me/guilds</c>.
    /// </para>
    /// </remarks>
    [JsonPropertyName("owner")]
    public bool? Owner { get; init; }

    /// <summary>
    /// Gets the snowflake ID of the guild owner.
    /// </summary>
    [JsonPropertyName("owner_id")]
    public string? OwnerId { get; init; }

    /// <summary>
    /// Gets the total permissions for the current user in the guild.
    /// </summary>
    [JsonPropertyName("permissions")]
    public DiscordPermissions? Permissions { get; init; }

    /// <summary>
    /// Gets the roles defined in the guild.
    /// </summary>
    [JsonPropertyName("roles")]
    public IReadOnlyList<DiscordRole>? Roles { get; init; }

    /// <summary>
    /// Gets the splash hash of the guild.
    /// </summary>
    [JsonPropertyName("splash")]
    public string? Splash { get; init; }

    /// <summary>
    /// Gets the ID of the channel where guild notices are sent.
    /// </summary>
    [JsonPropertyName("system_channel_id")]
    public string? SystemChannelId { get; init; }

    /// <summary>
    /// Gets a value indicating whether this guild is unavailable due to an outage.
    /// </summary>
    [JsonPropertyName("unavailable")]
    public bool? Unavailable { get; init; }

    /// <summary>
    /// Gets the verification level required for the guild.
    /// </summary>
    [JsonPropertyName("verification_level")]
    public int? VerificationLevel { get; init; }

    #endregion Public Properties
}
