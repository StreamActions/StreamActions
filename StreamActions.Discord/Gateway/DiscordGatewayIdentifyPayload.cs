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

using System.Diagnostics.CodeAnalysis;
using System.Text;
using System.Text.Json.Serialization;

namespace StreamActions.Discord.Gateway;

/// <summary>
/// Represents the <c>IDENTIFY</c> (opcode 2) payload sent to establish a Gateway shard session.
/// </summary>
public sealed record DiscordGatewayIdentifyPayload
{
    #region Public Properties

    /// <summary>
    /// Gets the bitwise <see cref="DiscordGatewayIntents"/> requested for this shard.
    /// </summary>
    [JsonPropertyName("intents")]
    public int? Intents { get; init; }

    /// <summary>
    /// Gets the optional threshold between 50 and 250 where the Gateway stops sending offline members in <c>GUILD_CREATE</c>.
    /// </summary>
    [JsonPropertyName("large_threshold")]
    public int? LargeThreshold { get; init; }

    /// <summary>
    /// Gets the client connection properties.
    /// </summary>
    [JsonPropertyName("properties")]
    public DiscordGatewayConnectionProperties? Properties { get; init; }

    /// <summary>
    /// Gets the two-element <c>[shard_id, num_shards]</c> tuple.
    /// </summary>
    [JsonPropertyName("shard")]
    public IReadOnlyList<int>? Shard { get; init; }

    /// <summary>
    /// Gets the bot authentication token.
    /// </summary>
    [JsonPropertyName("token")]
    public string? Token { get; init; }

    #endregion Public Properties

    #region Private Methods

    /// <summary>
    /// Formats record members into <paramref name="builder"/>, redacting the bot token.
    /// </summary>
    /// <param name="builder">The <see cref="StringBuilder"/> to append to.</param>
    /// <returns><see langword="true"/>.</returns>
    [SuppressMessage("CodeQuality", "IDE0051:Remove unused private members", Justification = "Called by compiler-generated record ToString().")]
    private bool PrintMembers(StringBuilder builder)
    {
        _ = builder.Append(nameof(this.Intents)).Append(" = ").Append(this.Intents);
        _ = builder.Append(", ").Append(nameof(this.Shard)).Append(" = ").Append(this.Shard is null ? "null" : $"[{string.Join(',', this.Shard)}]");
        _ = builder.Append(", ").Append(nameof(this.Token)).Append(" = ").Append(string.IsNullOrEmpty(this.Token) ? "[EMPTY]" : "[REDACTED]");
        return true;
    }

    #endregion Private Methods
}
