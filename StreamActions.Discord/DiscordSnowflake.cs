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

using System.Globalization;

namespace StreamActions.Discord;

/// <summary>
/// Provides parsing, validation, timestamp extraction, and Gateway shard calculation helpers for Discord 64-bit snowflakes.
/// </summary>
public static class DiscordSnowflake
{
    #region Public Constants

    /// <summary>
    /// The Discord epoch in Unix milliseconds (2015-01-01T00:00:00.000Z).
    /// </summary>
    public const long DiscordEpochMilliseconds = 1420070400000L;

    #endregion Public Constants

    #region Public Methods

    /// <summary>
    /// Computes the Gateway shard index for a guild using Discord's standard sharding formula: <c>(guildId &gt;&gt; 22) % numShards</c>.
    /// </summary>
    /// <param name="guildId">The 64-bit Discord guild snowflake.</param>
    /// <param name="numShards">The total number of shards, which must be greater than zero.</param>
    /// <returns>The zero-based shard index in <c>[0, <paramref name="numShards"/> - 1]</c>.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="numShards"/> is less than or equal to zero.</exception>
    public static int ComputeShardId(ulong guildId, int numShards)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(numShards);
        return (int)((guildId >> 22) % (uint)numShards);
    }

    /// <summary>
    /// Computes the Gateway shard index for a string guild snowflake using Discord's standard sharding formula.
    /// </summary>
    /// <param name="guildId">The string representation of the Discord guild snowflake.</param>
    /// <param name="numShards">The total number of shards, which must be greater than zero.</param>
    /// <returns>The zero-based shard index in <c>[0, <paramref name="numShards"/> - 1]</c>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="guildId"/> is <see langword="null"/> or whitespace.</exception>
    /// <exception cref="ArgumentException"><paramref name="guildId"/> is not a valid Discord snowflake.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="numShards"/> is less than or equal to zero.</exception>
    public static int ComputeShardId(string guildId, int numShards)
    {
        ulong parsedGuildId = Validate(guildId, nameof(guildId));
        return ComputeShardId(parsedGuildId, numShards);
    }

    /// <summary>
    /// Extracts the 12-bit sequence increment from a Discord snowflake.
    /// </summary>
    /// <param name="snowflake">The 64-bit Discord snowflake.</param>
    /// <returns>The per-millisecond increment component.</returns>
    public static ushort GetIncrement(ulong snowflake) => (ushort)(snowflake & 0xFFFL);

    /// <summary>
    /// Extracts the 5-bit internal process identifier from a Discord snowflake.
    /// </summary>
    /// <param name="snowflake">The 64-bit Discord snowflake.</param>
    /// <returns>The internal process identifier.</returns>
    public static byte GetInternalProcessId(ulong snowflake) => (byte)((snowflake & 0x1F000L) >> 12);

    /// <summary>
    /// Extracts the 5-bit internal worker identifier from a Discord snowflake.
    /// </summary>
    /// <param name="snowflake">The 64-bit Discord snowflake.</param>
    /// <returns>The internal worker identifier.</returns>
    public static byte GetInternalWorkerId(ulong snowflake) => (byte)((snowflake & 0x3E0000L) >> 17);

    /// <summary>
    /// Extracts the UTC creation timestamp encoded in a Discord snowflake.
    /// </summary>
    /// <param name="snowflake">The 64-bit Discord snowflake.</param>
    /// <returns>The UTC <see cref="DateTimeOffset"/> represented by <paramref name="snowflake"/>.</returns>
    public static DateTimeOffset GetTimestamp(ulong snowflake)
    {
        long unixMilliseconds = (long)(snowflake >> 22) + DiscordEpochMilliseconds;
        return DateTimeOffset.FromUnixTimeMilliseconds(unixMilliseconds);
    }

    /// <summary>
    /// Extracts the UTC creation timestamp encoded in a string Discord snowflake.
    /// </summary>
    /// <param name="snowflake">The string representation of the Discord snowflake.</param>
    /// <returns>The UTC <see cref="DateTimeOffset"/> represented by <paramref name="snowflake"/>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="snowflake"/> is <see langword="null"/> or whitespace.</exception>
    /// <exception cref="ArgumentException"><paramref name="snowflake"/> is not a valid Discord snowflake.</exception>
    public static DateTimeOffset GetTimestamp(string snowflake)
    {
        ulong parsed = Validate(snowflake, nameof(snowflake));
        return GetTimestamp(parsed);
    }

    /// <summary>
    /// Determines whether <paramref name="snowflake"/> is a valid non-zero unsigned 64-bit Discord snowflake string.
    /// </summary>
    /// <param name="snowflake">The string to validate.</param>
    /// <returns><see langword="true"/> if valid; otherwise, <see langword="false"/>.</returns>
    public static bool IsValid(string? snowflake) => TryParse(snowflake, out _);

    /// <summary>
    /// Attempts to parse a string into a valid non-zero 64-bit Discord snowflake.
    /// </summary>
    /// <param name="snowflake">The string representation of the snowflake.</param>
    /// <param name="id">When this method returns, contains the parsed snowflake if valid; otherwise, <c>0</c>.</param>
    /// <returns><see langword="true"/> if parsing succeeded and the snowflake is greater than zero; otherwise, <see langword="false"/>.</returns>
    public static bool TryParse(string? snowflake, out ulong id)
    {
        if (string.IsNullOrWhiteSpace(snowflake))
        {
            id = 0;
            return false;
        }

        if (ulong.TryParse(snowflake, NumberStyles.None, CultureInfo.InvariantCulture, out id) && id > 0)
        {
            return true;
        }

        id = 0;
        return false;
    }

    /// <summary>
    /// Validates and parses a Discord snowflake string.
    /// </summary>
    /// <param name="snowflake">The string representation of the snowflake.</param>
    /// <param name="paramName">Optional parameter name for exception reporting.</param>
    /// <returns>The parsed non-zero 64-bit snowflake.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="snowflake"/> is <see langword="null"/> or whitespace.</exception>
    /// <exception cref="ArgumentException"><paramref name="snowflake"/> is not a valid non-zero unsigned 64-bit integer.</exception>
    public static ulong Validate(string snowflake, string? paramName = null)
    {
        string effectiveParamName = paramName ?? nameof(snowflake);
        if (string.IsNullOrWhiteSpace(snowflake))
        {
            throw new ArgumentNullException(effectiveParamName);
        }

        if (!TryParse(snowflake, out ulong parsed))
        {
            throw new ArgumentException("Value must be a valid non-zero 64-bit Discord snowflake.", effectiveParamName);
        }

        return parsed;
    }

    #endregion Public Methods
}
