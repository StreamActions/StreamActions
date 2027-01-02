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
using System.Text.Json;
using System.Text.Json.Serialization;

namespace StreamActions.Discord.Gateway;

/// <summary>
/// Represents the envelope for all Discord Gateway WebSocket JSON frames.
/// </summary>
[DocParser("Discord Opcodes and Status Codes", 283, "https://docs.discord.com/developers/topics/opcodes-and-status-codes", "discord/DiscordParser")]
public sealed record DiscordGatewayPayload
{
    #region Public Properties

    /// <summary>
    /// Gets the payload data element (<c>d</c>).
    /// </summary>
    [JsonPropertyName("d")]
    public JsonElement? Data { get; init; }

    /// <summary>
    /// Gets the dispatch event name (<c>t</c>), populated only when <see cref="Opcode"/> is <see cref="DiscordGatewayOpcodes.Dispatch"/>.
    /// </summary>
    [JsonPropertyName("t")]
    public string? EventName { get; init; }

    /// <summary>
    /// Gets the <see cref="DiscordGatewayOpcodes"/> opcode (<c>op</c>).
    /// </summary>
    [JsonPropertyName("op")]
    public DiscordGatewayOpcodes? Opcode { get; init; }

    /// <summary>
    /// Gets the sequence number (<c>s</c>) used for heartbeats and resuming sessions, populated only for <see cref="DiscordGatewayOpcodes.Dispatch"/>.
    /// </summary>
    [JsonPropertyName("s")]
    public long? Sequence { get; init; }

    #endregion Public Properties
}
