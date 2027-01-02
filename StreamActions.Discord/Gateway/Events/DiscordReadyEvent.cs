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
/// Represents the Gateway <c>READY</c> dispatch event sent after a successful <c>IDENTIFY</c>.
/// </summary>
public sealed record DiscordReadyEvent
{
    #region Public Properties

    /// <summary>
    /// Gets partial application information (<c>id</c> and <c>flags</c>).
    /// </summary>
    [JsonPropertyName("application")]
    public DiscordApplication? Application { get; init; }

    /// <summary>
    /// Gets the unavailable guild stubs the bot is a member of.
    /// </summary>
    [JsonPropertyName("guilds")]
    public IReadOnlyList<DiscordGuild>? Guilds { get; init; }

    /// <summary>
    /// Gets the WebSocket URL to use when resuming this session.
    /// </summary>
    [JsonPropertyName("resume_gateway_url")]
    public Uri? ResumeGatewayUrl { get; init; }

    /// <summary>
    /// Gets the session identifier required for <c>RESUME</c>.
    /// </summary>
    [JsonPropertyName("session_id")]
    public string? SessionId { get; init; }

    /// <summary>
    /// Gets the <c>[shard_id, num_shards]</c> pair assigned to this session.
    /// </summary>
    [JsonPropertyName("shard")]
    public IReadOnlyList<int>? Shard { get; init; }

    /// <summary>
    /// Gets the authenticated bot user.
    /// </summary>
    [JsonPropertyName("user")]
    public DiscordUser? User { get; init; }

    /// <summary>
    /// Gets the Gateway API version.
    /// </summary>
    [JsonPropertyName("v")]
    public int? Version { get; init; }

    #endregion Public Properties
}
