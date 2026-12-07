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

using System.Security.Cryptography;

namespace StreamActions.Core.Minigames;

/// <summary>
/// Abstraction over random integer generation for chat minigames, enabling cryptographic production randomness
/// and deterministic unit testing.
/// </summary>
public interface IMinigameRandomSource
{
    /// <summary>
    /// Returns a random integer greater than or equal to <paramref name="minInclusive"/> and less than <paramref name="maxExclusive"/>.
    /// </summary>
    /// <param name="minInclusive">The inclusive lower bound.</param>
    /// <param name="maxExclusive">The exclusive upper bound.</param>
    /// <returns>A random integer in <c>[minInclusive, maxExclusive)</c>.</returns>
    int NextInt(int minInclusive, int maxExclusive);
}

/// <summary>
/// Default <see cref="IMinigameRandomSource"/> backed by <see cref="RandomNumberGenerator.GetInt32(int, int)"/>.
/// </summary>
public sealed class CryptoMinigameRandomSource : IMinigameRandomSource
{
    /// <summary>
    /// Shared singleton instance.
    /// </summary>
    public static CryptoMinigameRandomSource Instance { get; } = new();

    /// <inheritdoc/>
    public int NextInt(int minInclusive, int maxExclusive)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(minInclusive, maxExclusive);
        return RandomNumberGenerator.GetInt32(minInclusive, maxExclusive);
    }
}

