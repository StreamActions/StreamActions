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

using StreamActions.Common.Attributes;
using System.Text.Json.Serialization;

namespace StreamActions.Discord.Models;

/// <summary>
/// Represents a Discord user object.
/// </summary>
[DocParser("Discord User Resource", 282, "https://docs.discord.com/developers/resources/user", "discord/DiscordParser")]
public sealed record DiscordUser
{
    #region Public Properties

    /// <summary>
    /// Gets the user's banner color encoded as an integer representation of hexadecimal color code.
    /// </summary>
    [JsonPropertyName("accent_color")]
    public int? AccentColor { get; init; }

    /// <summary>
    /// Gets the user's avatar hash.
    /// </summary>
    [JsonPropertyName("avatar")]
    public string? Avatar { get; init; }

    /// <summary>
    /// Gets the user's banner hash.
    /// </summary>
    [JsonPropertyName("banner")]
    public string? Banner { get; init; }

    /// <summary>
    /// Gets a value indicating whether the user belongs to an OAuth2 application.
    /// </summary>
    [JsonPropertyName("bot")]
    public bool? Bot { get; init; }

    /// <summary>
    /// Gets the user's Discord-tag discriminator.
    /// </summary>
    [JsonPropertyName("discriminator")]
    public string? Discriminator { get; init; }

    /// <summary>
    /// Gets the user's email address.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Available only when authorized with the <c>email</c> OAuth2 scope.
    /// </para>
    /// </remarks>
    [JsonPropertyName("email")]
    public string? Email { get; init; }

    /// <summary>
    /// Gets the flags on a user's account.
    /// </summary>
    [JsonPropertyName("flags")]
    public int? Flags { get; init; }

    /// <summary>
    /// Gets the user's display name, if set.
    /// </summary>
    [JsonPropertyName("global_name")]
    public string? GlobalName { get; init; }

    /// <summary>
    /// Gets the user's snowflake ID.
    /// </summary>
    [JsonPropertyName("id")]
    public string? Id { get; init; }

    /// <summary>
    /// Gets the user's chosen language option.
    /// </summary>
    [JsonPropertyName("locale")]
    public string? Locale { get; init; }

    /// <summary>
    /// Gets a value indicating whether the user has two-factor authentication enabled.
    /// </summary>
    [JsonPropertyName("mfa_enabled")]
    public bool? MfaEnabled { get; init; }

    /// <summary>
    /// Gets the Nitro subscription type on a user's account.
    /// </summary>
    [JsonPropertyName("premium_type")]
    public int? PremiumType { get; init; }

    /// <summary>
    /// Gets the public flags on a user's account.
    /// </summary>
    [JsonPropertyName("public_flags")]
    public int? PublicFlags { get; init; }

    /// <summary>
    /// Gets a value indicating whether the user is an Official Discord System user.
    /// </summary>
    [JsonPropertyName("system")]
    public bool? System { get; init; }

    /// <summary>
    /// Gets the user's username, not unique across the platform if legacy discriminators apply.
    /// </summary>
    [JsonPropertyName("username")]
    public string? Username { get; init; }

    /// <summary>
    /// Gets a value indicating whether the email on this account has been verified.
    /// </summary>
    [JsonPropertyName("verified")]
    public bool? Verified { get; init; }

    #endregion Public Properties
}
