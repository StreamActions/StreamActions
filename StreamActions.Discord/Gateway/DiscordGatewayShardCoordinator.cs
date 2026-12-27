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

using System.Net.WebSockets;

namespace StreamActions.Discord.Gateway;

/// <summary>
/// Coordinates a multi-shard Discord Gateway topology and routes guild operations using <c>(guild_id &gt;&gt; 22) % num_shards</c>.
/// </summary>
public sealed class DiscordGatewayShardCoordinator : IAsyncDisposable, IDisposable
{
    #region Private Fields

    /// <summary>
    /// Optional delay inserted between consecutive shard <c>IDENTIFY</c> startups.
    /// </summary>
    private readonly TimeSpan _identifyDelay;

    /// <summary>
    /// Ordered array of managed shards indexed by <c>0 .. NumShards - 1</c>.
    /// </summary>
    private readonly DiscordGatewayShardClient[] _shards;

    /// <summary>
    /// Time provider used for inter-shard startup pacing.
    /// </summary>
    private readonly TimeProvider _timeProvider;

    #endregion Private Fields

    #region Public Constructors

    /// <summary>
    /// Initializes a new instance of the <see cref="DiscordGatewayShardCoordinator"/> class for <c>numShards</c> shards.
    /// </summary>
    /// <param name="baseOptions">The base shard options (token, Gateway URI, intents, total <c>NumShards</c>, and callbacks).</param>
    /// <param name="identifyDelay">Optional delay between shard startups; defaults to <see cref="TimeSpan.Zero"/>.</param>
    /// <exception cref="ArgumentNullException"><paramref name="baseOptions"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><see cref="DiscordGatewayShardOptions.NumShards"/> or <paramref name="identifyDelay"/> is invalid.</exception>
    public DiscordGatewayShardCoordinator(DiscordGatewayShardOptions baseOptions, TimeSpan? identifyDelay = null)
    {
        ArgumentNullException.ThrowIfNull(baseOptions);

        int numShards = baseOptions.NumShards ?? 1;
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(numShards);

        this.NumShards = numShards;
        this._timeProvider = baseOptions.TimeProvider ?? TimeProvider.System;
        this._identifyDelay = identifyDelay ?? TimeSpan.Zero;
        ArgumentOutOfRangeException.ThrowIfLessThan(this._identifyDelay, TimeSpan.Zero);

        this._shards = new DiscordGatewayShardClient[numShards];
        for (int shardId = 0; shardId < numShards; shardId++)
        {
            DiscordGatewayShardOptions shardOptions = baseOptions with
            {
                ShardId = shardId,
                NumShards = numShards,
                OnDispatch = async (evt, ct) =>
                {
                    this.DispatchReceived?.Invoke(this, evt);
                    if (baseOptions.OnDispatch is not null)
                    {
                        await baseOptions.OnDispatch(evt, ct).ConfigureAwait(false);
                    }
                }
            };

            this._shards[shardId] = new DiscordGatewayShardClient(shardOptions);
        }
    }

    #endregion Public Constructors

    #region Public Events

    /// <summary>
    /// Raised when any managed shard dispatches a Gateway event.
    /// </summary>
    public event EventHandler<DiscordGatewayDispatchEvent>? DispatchReceived;

    #endregion Public Events

    #region Public Properties

    /// <summary>
    /// Gets the total number of shards managed by this coordinator.
    /// </summary>
    public int NumShards { get; }

    /// <summary>
    /// Gets the ordered read-only collection of managed shard clients.
    /// </summary>
    public IReadOnlyList<DiscordGatewayShardClient> Shards => this._shards;

    #endregion Public Properties

    #region Public Methods

    /// <summary>
    /// Computes the shard index for <paramref name="guildId"/> and returns the responsible <see cref="DiscordGatewayShardClient"/>.
    /// </summary>
    /// <param name="guildId">The 64-bit Discord guild snowflake.</param>
    /// <returns>The <see cref="DiscordGatewayShardClient"/> assigned to <paramref name="guildId"/>.</returns>
    public DiscordGatewayShardClient GetShardForGuild(ulong guildId)
    {
        int shardId = DiscordSnowflake.ComputeShardId(guildId, this.NumShards);
        return this._shards[shardId];
    }

    /// <summary>
    /// Computes the shard index for <paramref name="guildId"/> and returns the responsible <see cref="DiscordGatewayShardClient"/>.
    /// </summary>
    /// <param name="guildId">The string Discord guild snowflake.</param>
    /// <returns>The <see cref="DiscordGatewayShardClient"/> assigned to <paramref name="guildId"/>.</returns>
    public DiscordGatewayShardClient GetShardForGuild(string guildId)
    {
        int shardId = DiscordSnowflake.ComputeShardId(guildId, this.NumShards);
        return this._shards[shardId];
    }

    /// <summary>
    /// Returns the shard client for a specific zero-based <paramref name="shardId"/>.
    /// </summary>
    /// <param name="shardId">The zero-based shard index.</param>
    /// <returns>The <see cref="DiscordGatewayShardClient"/>.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="shardId"/> is out of range.</exception>
    public DiscordGatewayShardClient GetShard(int shardId)
    {
        if (shardId < 0 || shardId >= this.NumShards)
        {
            throw new ArgumentOutOfRangeException(nameof(shardId), shardId, $"ShardId must be between 0 and {this.NumShards - 1}.");
        }

        return this._shards[shardId];
    }

    /// <summary>
    /// Routes a Gateway opcode payload to the shard owning <paramref name="guildId"/>.
    /// </summary>
    /// <param name="guildId">The target guild snowflake.</param>
    /// <param name="opcode">The <see cref="DiscordGatewayOpcodes"/> value.</param>
    /// <param name="data">The payload data object.</param>
    /// <param name="cancellationToken">A cancellation token to cancel the send.</param>
    /// <returns>A <see cref="Task"/> representing the send operation.</returns>
    public Task SendToGuildShardAsync(
        ulong guildId,
        DiscordGatewayOpcodes opcode,
        object? data,
        CancellationToken cancellationToken = default) =>
        this.GetShardForGuild(guildId).SendOpcodeAsync(opcode, data, cancellationToken);

    /// <summary>
    /// Starts all shards sequentially, applying <see cref="_identifyDelay"/> between shards when configured.
    /// </summary>
    /// <param name="cancellationToken">A cancellation token to cancel startup.</param>
    /// <returns>A <see cref="Task"/> representing startup completion across all shards.</returns>
    public async Task StartAllAsync(CancellationToken cancellationToken = default)
    {
        for (int index = 0; index < this._shards.Length; index++)
        {
            if (index > 0 && this._identifyDelay > TimeSpan.Zero)
            {
                await Task.Delay(this._identifyDelay, this._timeProvider, cancellationToken).ConfigureAwait(false);
            }

            await this._shards[index].StartAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Gracefully stops all managed shards concurrently.
    /// </summary>
    /// <param name="cancellationToken">A cancellation token to cancel shutdown waiting.</param>
    /// <returns>A <see cref="Task"/> representing shutdown completion across all shards.</returns>
    public Task StopAllAsync(CancellationToken cancellationToken = default)
    {
        Task[] stopTasks = new Task[this._shards.Length];
        for (int index = 0; index < this._shards.Length; index++)
        {
            stopTasks[index] = this._shards[index].StopAsync(cancellationToken);
        }

        return Task.WhenAll(stopTasks);
    }

    /// <summary>
    /// Disposes all managed shards asynchronously.
    /// </summary>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous disposal.</returns>
    public async ValueTask DisposeAsync()
    {
        foreach (DiscordGatewayShardClient shard in this._shards)
        {
            await shard.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Disposes all managed shards synchronously.
    /// </summary>
    public void Dispose() => this.DisposeAsync().AsTask().ConfigureAwait(false).GetAwaiter().GetResult();

    #endregion Public Methods
}
