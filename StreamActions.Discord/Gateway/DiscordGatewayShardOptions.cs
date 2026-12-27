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

using System.Diagnostics.CodeAnalysis;
using System.Net.WebSockets;
using System.Text;

namespace StreamActions.Discord.Gateway;

/// <summary>
/// Configures Gateway connection, sharding, intent policy, WebSocket frame caps, and timing for <see cref="DiscordGatewayShardClient"/>.
/// </summary>
public sealed record DiscordGatewayShardOptions
{
    #region Public Properties

    /// <summary>
    /// Gets a value indicating whether the privileged <see cref="DiscordGatewayIntents.MessageContent"/> intent is explicitly opted in.
    /// </summary>
    public bool? AllowMessageContentIntent { get; init; }

    /// <summary>
    /// Gets the WebSocket Gateway URI (for example, <c>wss://gateway.discord.gg/</c>).
    /// </summary>
    public Uri? GatewayUri { get; init; }

    /// <summary>
    /// Gets the multiplier applied to the initial heartbeat interval (<c>0.0</c> to <c>1.0</c>). Defaults to <c>1.0</c>.
    /// </summary>
    public double? InitialHeartbeatDelayFactor { get; init; }

    /// <summary>
    /// Gets the <see cref="DiscordGatewayIntents"/> subscribed to on <c>IDENTIFY</c>.
    /// </summary>
    public DiscordGatewayIntents? Intents { get; init; }

    /// <summary>
    /// Gets the maximum assembled WebSocket message payload size in bytes. Defaults to <c>4194304</c> (4 MiB).
    /// </summary>
    public int? MaxMessageBytes { get; init; }

    /// <summary>
    /// Gets the total shard count (<c>num_shards</c>) in the bot topology. Defaults to <c>1</c>.
    /// </summary>
    public int? NumShards { get; init; }

    /// <summary>
    /// Gets an optional asynchronous callback invoked for each dispatched Gateway event.
    /// </summary>
    public Func<DiscordGatewayDispatchEvent, CancellationToken, ValueTask>? OnDispatch { get; init; }

    /// <summary>
    /// Gets the size in bytes of each rented <see cref="System.Buffers.ArrayPool{T}"/> WebSocket receive buffer chunk. Defaults to <c>4096</c>.
    /// </summary>
    public int? ReceiveBufferBytes { get; init; }

    /// <summary>
    /// Gets the delay before reconnecting after a disconnect or non-resumable <c>INVALID_SESSION</c>. Defaults to <c>500</c> ms.
    /// </summary>
    public TimeSpan? ReconnectDelay { get; init; }

    /// <summary>
    /// Gets the zero-based shard index (<c>shard_id</c>). Defaults to <c>0</c>.
    /// </summary>
    public int? ShardId { get; init; }

    /// <summary>
    /// Gets the <see cref="System.TimeProvider"/> used for heartbeats and reconnect delays. Defaults to <see cref="System.TimeProvider.System"/>.
    /// </summary>
    public TimeProvider? TimeProvider { get; init; }

    /// <summary>
    /// Gets the bot token used for <c>IDENTIFY</c> and <c>RESUME</c>.
    /// </summary>
    public string? Token { get; init; }

    /// <summary>
    /// Gets an optional factory for creating <see cref="ClientWebSocket"/> instances.
    /// </summary>
    public Func<ClientWebSocket>? WebSocketFactory { get; init; }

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
        _ = builder.Append(nameof(this.GatewayUri)).Append(" = ").Append(this.GatewayUri);
        _ = builder.Append(", ").Append(nameof(this.ShardId)).Append(" = ").Append(this.ShardId);
        _ = builder.Append(", ").Append(nameof(this.NumShards)).Append(" = ").Append(this.NumShards);
        _ = builder.Append(", ").Append(nameof(this.Intents)).Append(" = ").Append(this.Intents);
        _ = builder.Append(", ").Append(nameof(this.Token)).Append(" = ").Append(string.IsNullOrEmpty(this.Token) ? "[EMPTY]" : "[REDACTED]");
        return true;
    }

    #endregion Private Methods
}
