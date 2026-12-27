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
using StreamActions.Discord.Permissions;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace StreamActions.Discord;

/// <summary>
/// Provides Discord API v10 endpoint constants, HTTP header names, and cached JSON serialization options.
/// </summary>
[DocParser("Discord API Reference", 282, "https://docs.discord.com/developers/reference", "discord/DiscordParser")]
public static class DiscordApiConstants
{
    #region Public Constants

    /// <summary>
    /// The default Discord REST API v10 base address.
    /// </summary>
    public const string DefaultApiBaseAddress = "https://discord.com/api/v10/";

    /// <summary>
    /// The default Discord CDN base address.
    /// </summary>
    public const string DefaultCdnBaseAddress = "https://cdn.discordapp.com/";

    /// <summary>
    /// The default Discord OAuth2 authorization endpoint.
    /// </summary>
    public const string DefaultOAuthAuthorizeEndpoint = "https://discord.com/oauth2/authorize";

    /// <summary>
    /// The default Discord OAuth2 token revocation endpoint.
    /// </summary>
    public const string DefaultOAuthRevokeEndpoint = "https://discord.com/api/oauth2/token/revoke";

    /// <summary>
    /// The default Discord OAuth2 token exchange endpoint.
    /// </summary>
    public const string DefaultOAuthTokenEndpoint = "https://discord.com/api/oauth2/token";

    /// <summary>
    /// The default <c>User-Agent</c> header sent to Discord REST endpoints.
    /// </summary>
    public const string DefaultUserAgent = "DiscordBot (https://streamactions.github.io, 1.0)";

    /// <summary>
    /// The Discord API v10 Gateway version query parameter value.
    /// </summary>
    public const int GatewayVersion = 10;

    /// <summary>
    /// The Discord HTTP header used to attach an audit log reason to administrative requests.
    /// </summary>
    public const string AuditLogReasonHeader = "X-Audit-Log-Reason";

    #endregion Public Constants

    #region Public Properties

    /// <summary>
    /// Gets the cached <see cref="JsonSerializerOptions"/> used across all Discord REST, Interaction, OAuth, and Gateway payloads.
    /// </summary>
    public static JsonSerializerOptions SerializerOptions { get; } = CreateSerializerOptions();

    #endregion Public Properties

    #region Private Methods

    /// <summary>
    /// Creates and configures the cached <see cref="JsonSerializerOptions"/> instance.
    /// </summary>
    /// <returns>The configured <see cref="JsonSerializerOptions"/> instance.</returns>
    private static JsonSerializerOptions CreateSerializerOptions() => new()
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        NumberHandling = JsonNumberHandling.AllowReadingFromString,
        PropertyNameCaseInsensitive = true,
        Converters =
        {
            new DiscordPermissionsJsonConverter(),
            new DiscordNullablePermissionsJsonConverter()
        }
    };

    #endregion Private Methods
}
