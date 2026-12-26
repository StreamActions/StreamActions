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

namespace StreamActions.YouTube.UI.Plugins;

/// <summary>
/// Configures two-tier YouTube Live broadcast polling intervals, daily quota budget ceilings, and caching durations.
/// </summary>
public sealed class YouTubePluginOptions
{
    #region Public Constants

    /// <summary>
    /// Minimum permitted offline slow-poll cadence (5 minutes).
    /// </summary>
    public static readonly TimeSpan MinOfflinePollInterval = TimeSpan.FromMinutes(5);

    /// <summary>
    /// Maximum permitted offline slow-poll cadence (15 minutes).
    /// </summary>
    public static readonly TimeSpan MaxOfflinePollInterval = TimeSpan.FromMinutes(15);

    /// <summary>
    /// Default offline slow-poll cadence (5 minutes).
    /// </summary>
    public static readonly TimeSpan DefaultOfflinePollInterval = TimeSpan.FromMinutes(5);

    /// <summary>
    /// Minimum permitted active live-stream poll cadence (30 seconds).
    /// </summary>
    public static readonly TimeSpan MinLivePollInterval = TimeSpan.FromSeconds(30);

    /// <summary>
    /// Maximum permitted active live-stream poll cadence (60 seconds).
    /// </summary>
    public static readonly TimeSpan MaxLivePollInterval = TimeSpan.FromSeconds(60);

    /// <summary>
    /// Default active live-stream poll cadence (45 seconds).
    /// </summary>
    public static readonly TimeSpan DefaultLivePollInterval = TimeSpan.FromSeconds(45);

    /// <summary>
    /// Default daily soft quota threshold (7,500 units).
    /// </summary>
    public const int DefaultDailyQuotaSoftCap = 7_500;

    /// <summary>
    /// Default daily hard quota limit (10,000 units).
    /// </summary>
    public const int DefaultDailyQuotaHardCap = 10_000;

    #endregion Public Constants

    #region Public Properties

    /// <summary>
    /// Gets or sets the offline/idle broadcast polling cadence (clamped to 5–15 minutes). Defaults to 5 minutes.
    /// </summary>
    public TimeSpan OfflinePollInterval { get; set; } = DefaultOfflinePollInterval;

    /// <summary>
    /// Gets or sets the active live broadcast polling cadence (clamped to 30–60 seconds). Defaults to 45 seconds.
    /// </summary>
    public TimeSpan LivePollInterval { get; set; } = DefaultLivePollInterval;

    /// <summary>
    /// Gets or sets the daily YouTube Data API v3 soft quota threshold per <c>ClientId</c>. Defaults to <c>7,500</c>.
    /// </summary>
    public int DailyQuotaSoftCap { get; set; } = DefaultDailyQuotaSoftCap;

    /// <summary>
    /// Gets or sets the daily YouTube Data API v3 hard quota cap per <c>ClientId</c>. Defaults to <c>10,000</c>.
    /// </summary>
    public int DailyQuotaHardCap { get; set; } = DefaultDailyQuotaHardCap;

    /// <summary>
    /// Gets or sets the <c>HybridCache</c> TTL for latest videos and Shorts queries. Defaults to 10 minutes.
    /// </summary>
    public TimeSpan LatestVideosCacheTtl { get; set; } = TimeSpan.FromMinutes(10);

    /// <summary>
    /// Gets or sets the fallback chapter label inserted at <c>00:00:00</c> when a marker is created without an existing baseline.
    /// </summary>
    public string DefaultChapterIntroLabel { get; set; } = "Intro";

    /// <summary>
    /// Gets or sets whether the hosted broadcast polling loop runs automatically in the background.
    /// </summary>
    public bool EnableBackgroundPolling { get; set; } = true;

    /// <summary>
    /// Gets or sets the background polling timer tick interval.
    /// </summary>
    public TimeSpan PollingTickInterval { get; set; } = TimeSpan.FromSeconds(15);

    /// <summary>
    /// Gets or sets an optional YouTube Data API v3 key used as a fallback for read-only public video lookups.
    /// </summary>
    public string? PublicApiKey { get; set; }

    #endregion Public Properties

    #region Internal Methods

    /// <summary>
    /// Returns <see cref="OfflinePollInterval"/> clamped to <c>[5m, 15m]</c>.
    /// </summary>
    /// <returns>The normalized offline poll interval.</returns>
    internal TimeSpan GetNormalizedOfflinePollInterval() =>
        this.OfflinePollInterval < MinOfflinePollInterval
            ? MinOfflinePollInterval
            : this.OfflinePollInterval > MaxOfflinePollInterval
                ? MaxOfflinePollInterval
                : this.OfflinePollInterval;

    /// <summary>
    /// Returns <see cref="LivePollInterval"/> clamped to <c>[30s, 60s]</c>.
    /// </summary>
    /// <returns>The normalized active live poll interval.</returns>
    internal TimeSpan GetNormalizedLivePollInterval() =>
        this.LivePollInterval < MinLivePollInterval
            ? MinLivePollInterval
            : this.LivePollInterval > MaxLivePollInterval
                ? MaxLivePollInterval
                : this.LivePollInterval;

    #endregion Internal Methods
}
