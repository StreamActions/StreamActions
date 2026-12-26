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

namespace StreamActions.YouTube.UI.Abstractions;

/// <summary>
/// Represents a point-in-time YouTube Data API v3 daily quota usage snapshot for a single Google Cloud OAuth <c>ClientId</c>.
/// </summary>
/// <param name="ClientId">The Google Cloud OAuth client identifier (or normalized default bucket).</param>
/// <param name="PacificDate">The current Pacific Time calendar date governing the quota window.</param>
/// <param name="UnitsUsed">The cumulative quota units consumed during <paramref name="PacificDate"/>.</param>
/// <param name="SoftCap">The configurable soft quota threshold.</param>
/// <param name="HardCap">The configurable hard quota ceiling.</param>
/// <param name="PercentUsed">The percentage of <paramref name="HardCap"/> consumed (<c>0</c> to <c>100+</c>).</param>
/// <param name="SlowPollBackoffMultiplier">The automatic offline slow-poll interval multiplier (<c>1</c>, <c>1.5</c>, <c>2</c>, or <c>3</c>).</param>
/// <param name="IsSoftCapReached">Whether <paramref name="UnitsUsed"/> has reached or exceeded <paramref name="SoftCap"/>.</param>
/// <param name="IsHardCapReached">Whether <paramref name="UnitsUsed"/> has reached or exceeded <paramref name="HardCap"/>.</param>
/// <param name="NextResetUtc">The UTC timestamp of the next Pacific Time midnight quota reset.</param>
public sealed record YouTubeQuotaSnapshot(
    string ClientId,
    DateOnly PacificDate,
    int UnitsUsed,
    int SoftCap,
    int HardCap,
    double PercentUsed,
    double SlowPollBackoffMultiplier,
    bool IsSoftCapReached,
    bool IsHardCapReached,
    DateTimeOffset NextResetUtc);

/// <summary>
/// Tracks daily YouTube Data API v3 quota units per Google Cloud OAuth <c>ClientId</c> aligned to Pacific Time midnight resets.
/// </summary>
public interface IYouTubeQuotaBudgetService
{
    /// <summary>
    /// Records consumed YouTube Data API v3 quota units for <paramref name="clientId"/>.
    /// </summary>
    /// <param name="clientId">The Google Cloud OAuth client identifier, or <see langword="null"/> for the default bucket.</param>
    /// <param name="operation">The YouTube API operation name (for example, <c>videos.list</c>).</param>
    /// <param name="cost">The positive quota unit cost.</param>
    void RecordConsumption(string? clientId, string operation, int cost);

    /// <summary>
    /// Retrieves the current daily quota usage snapshot for <paramref name="clientId"/>, rolling over at Pacific Time midnight.
    /// </summary>
    /// <param name="clientId">The Google Cloud OAuth client identifier, or <see langword="null"/> for the default bucket.</param>
    /// <returns>A <see cref="YouTubeQuotaSnapshot"/> describing current consumption and backoff.</returns>
    YouTubeQuotaSnapshot GetSnapshot(string? clientId);

    /// <summary>
    /// Computes the offline slow-poll interval multiplier for <paramref name="clientId"/> based on current quota consumption.
    /// </summary>
    /// <param name="clientId">The Google Cloud OAuth client identifier.</param>
    /// <returns>The poll interval multiplier (<c>1.0</c>, <c>1.5</c>, <c>2.0</c>, or <c>3.0</c>).</returns>
    double GetSlowPollBackoffMultiplier(string? clientId);

    /// <summary>
    /// Determines whether non-essential background polling is permitted for <paramref name="clientId"/> under the configured hard cap.
    /// </summary>
    /// <param name="clientId">The Google Cloud OAuth client identifier.</param>
    /// <returns><see langword="true"/> if daily consumption is below the hard cap; otherwise, <see langword="false"/>.</returns>
    bool CanPollNonEssential(string? clientId);

    /// <summary>
    /// Returns current daily quota snapshots for all tracked client identifiers.
    /// </summary>
    /// <returns>A read-only list of <see cref="YouTubeQuotaSnapshot"/> entries.</returns>
    IReadOnlyList<YouTubeQuotaSnapshot> GetAllSnapshots();
}
