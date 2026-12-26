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

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using StreamActions.YouTube.UI.Abstractions;
using StreamActions.YouTube.UI.Plugins;
using System.Collections.Concurrent;

namespace StreamActions.YouTube.UI.Services;

/// <summary>
/// Tracks daily YouTube Data API v3 quota unit consumption per Google Cloud OAuth <c>ClientId</c>,
/// resetting automatically at Pacific Time midnight and computing adaptive offline polling backoff multipliers.
/// </summary>
/// <remarks>
/// Initializes a new instance of the <see cref="YouTubeQuotaBudgetService"/> class with explicit options and <see cref="TimeProvider"/>.
/// </remarks>
/// <param name="options">Optional plugin options supplying daily soft and hard caps.</param>
/// <param name="timeProvider">Optional time provider; defaults to <see cref="TimeProvider.System"/>.</param>
public sealed class YouTubeQuotaBudgetService(
    YouTubePluginOptions? options,
    TimeProvider? timeProvider = null) : IYouTubeQuotaBudgetService
{
    #region Private Constants

    /// <summary>
    /// Fallback bucket key when no <c>ClientId</c> is attached to a session.
    /// </summary>
    private const string _defaultClientBucket = "__default__";

    #endregion Private Constants

    #region Private Fields

    /// <summary>
    /// Pacific Time zone used for daily YouTube Data API quota resets.
    /// </summary>
    private static readonly TimeZoneInfo _pacificTimeZone = ResolvePacificTimeZone();

    /// <summary>
    /// Time provider governing current UTC timestamps and Pacific Time calendar boundaries.
    /// </summary>
    private readonly TimeProvider _timeProvider = timeProvider ?? TimeProvider.System;

    /// <summary>
    /// Plugin options supplying daily soft and hard quota thresholds.
    /// </summary>
    private readonly YouTubePluginOptions _options = options ?? new YouTubePluginOptions();

    /// <summary>
    /// Per-<c>ClientId</c> daily usage buckets.
    /// </summary>
    private readonly ConcurrentDictionary<string, ClientQuotaState> _buckets = new(StringComparer.Ordinal);

    #endregion Private Fields

    #region Public Constructors

    /// <summary>
    /// Initializes a new instance of the <see cref="YouTubeQuotaBudgetService"/> class for dependency injection.
    /// </summary>
    /// <param name="options">Optional plugin options supplying daily soft and hard caps.</param>
    /// <param name="timeProvider">Optional time provider; defaults to <see cref="TimeProvider.System"/>.</param>
    [ActivatorUtilitiesConstructor]
    public YouTubeQuotaBudgetService(
        IOptions<YouTubePluginOptions>? options = null,
        TimeProvider? timeProvider = null)
        : this(options?.Value, timeProvider)
    {
    }

    #endregion Public Constructors

    #region Public Methods

    /// <inheritdoc/>
    public void RecordConsumption(string? clientId, string operation, int cost)
    {
        if (cost <= 0)
        {
            return;
        }

        string normalizedClientId = NormalizeClientId(clientId);
        DateOnly pacificDate = this.GetCurrentPacificDate();
        ClientQuotaState bucket = this._buckets.GetOrAdd(normalizedClientId, _ => new ClientQuotaState(pacificDate));

        lock (bucket.SyncRoot)
        {
            if (bucket.PacificDate != pacificDate)
            {
                bucket.PacificDate = pacificDate;
                bucket.UnitsUsed = 0;
            }

            bucket.UnitsUsed += cost;
            bucket.LastOperation = string.IsNullOrWhiteSpace(operation) ? bucket.LastOperation : operation;
        }
    }

    /// <inheritdoc/>
    public YouTubeQuotaSnapshot GetSnapshot(string? clientId)
    {
        string normalizedClientId = NormalizeClientId(clientId);
        DateOnly pacificDate = this.GetCurrentPacificDate();

        int unitsUsed = 0;
        if (this._buckets.TryGetValue(normalizedClientId, out ClientQuotaState? bucket))
        {
            lock (bucket.SyncRoot)
            {
                if (bucket.PacificDate != pacificDate)
                {
                    bucket.PacificDate = pacificDate;
                    bucket.UnitsUsed = 0;
                }

                unitsUsed = bucket.UnitsUsed;
            }
        }

        return this.BuildSnapshot(normalizedClientId, pacificDate, unitsUsed);
    }

    /// <inheritdoc/>
    public double GetSlowPollBackoffMultiplier(string? clientId) =>
        this.GetSnapshot(clientId).SlowPollBackoffMultiplier;

    /// <inheritdoc/>
    public bool CanPollNonEssential(string? clientId) =>
        !this.GetSnapshot(clientId).IsHardCapReached;

    /// <inheritdoc/>
    public IReadOnlyList<YouTubeQuotaSnapshot> GetAllSnapshots()
    {
        DateOnly pacificDate = this.GetCurrentPacificDate();
        List<YouTubeQuotaSnapshot> snapshots = new(this._buckets.Count);

        foreach (KeyValuePair<string, ClientQuotaState> pair in this._buckets)
        {
            int unitsUsed;
            lock (pair.Value.SyncRoot)
            {
                if (pair.Value.PacificDate != pacificDate)
                {
                    pair.Value.PacificDate = pacificDate;
                    pair.Value.UnitsUsed = 0;
                }

                unitsUsed = pair.Value.UnitsUsed;
            }

            snapshots.Add(this.BuildSnapshot(pair.Key, pacificDate, unitsUsed));
        }

        return snapshots;
    }

    #endregion Public Methods

    #region Private Methods

    /// <summary>
    /// Normalizes a Google Cloud OAuth client ID into a non-empty bucket key.
    /// </summary>
    /// <param name="clientId">The raw client identifier.</param>
    /// <returns>The trimmed client identifier or <see cref="_defaultClientBucket"/>.</returns>
    private static string NormalizeClientId(string? clientId) =>
        string.IsNullOrWhiteSpace(clientId) ? _defaultClientBucket : clientId.Trim();

    /// <summary>
    /// Resolves the Pacific Time <see cref="TimeZoneInfo"/> across Linux, macOS, and Windows hosts.
    /// </summary>
    /// <returns>The Pacific Time <see cref="TimeZoneInfo"/>.</returns>
    private static TimeZoneInfo ResolvePacificTimeZone() =>
        TimeZoneInfo.TryFindSystemTimeZoneById("America/Los_Angeles", out TimeZoneInfo? ianaZone)
            ? ianaZone
            : TimeZoneInfo.TryFindSystemTimeZoneById("Pacific Standard Time", out TimeZoneInfo? windowsZone)
                ? windowsZone
                : TimeZoneInfo.CreateCustomTimeZone("PT", TimeSpan.FromHours(-8), "Pacific Time", "Pacific Standard Time");

    /// <summary>
    /// Computes the current calendar date in Pacific Time from <see cref="_timeProvider"/>.
    /// </summary>
    /// <returns>The current Pacific Time <see cref="DateOnly"/>.</returns>
    private DateOnly GetCurrentPacificDate()
    {
        DateTime utcNow = this._timeProvider.GetUtcNow().UtcDateTime;
        DateTime pacificNow = TimeZoneInfo.ConvertTimeFromUtc(utcNow, _pacificTimeZone);
        return DateOnly.FromDateTime(pacificNow);
    }

    /// <summary>
    /// Computes the UTC instant of the next Pacific Time midnight reset after <paramref name="pacificDate"/>.
    /// </summary>
    /// <param name="pacificDate">The current Pacific Time date.</param>
    /// <returns>The next reset timestamp in UTC.</returns>
    private static DateTimeOffset GetNextResetUtc(DateOnly pacificDate)
    {
        DateTime nextMidnightPacific = pacificDate.AddDays(1).ToDateTime(TimeOnly.MinValue, DateTimeKind.Unspecified);
        DateTime nextMidnightUtc = TimeZoneInfo.ConvertTimeToUtc(nextMidnightPacific, _pacificTimeZone);
        return new DateTimeOffset(nextMidnightUtc, TimeSpan.Zero);
    }

    /// <summary>
    /// Builds an immutable <see cref="YouTubeQuotaSnapshot"/> from current bucket metrics and configured caps.
    /// </summary>
    /// <param name="clientId">The normalized client identifier.</param>
    /// <param name="pacificDate">The current Pacific Time calendar date.</param>
    /// <param name="unitsUsed">The units consumed on <paramref name="pacificDate"/>.</param>
    /// <returns>The constructed <see cref="YouTubeQuotaSnapshot"/>.</returns>
    private YouTubeQuotaSnapshot BuildSnapshot(string clientId, DateOnly pacificDate, int unitsUsed)
    {
        int hardCap = Math.Max(1, this._options.DailyQuotaHardCap);
        int softCap = Math.Clamp(this._options.DailyQuotaSoftCap, 1, hardCap);
        double percentUsed = unitsUsed * 100.0 / hardCap;

        double multiplier = percentUsed switch
        {
            < 60.0 => 1.0,
            < 75.0 => 1.5,
            < 90.0 => 2.0,
            _ => 3.0,
        };

        return new YouTubeQuotaSnapshot(
            ClientId: clientId,
            PacificDate: pacificDate,
            UnitsUsed: unitsUsed,
            SoftCap: softCap,
            HardCap: hardCap,
            PercentUsed: Math.Round(percentUsed, 2, MidpointRounding.AwayFromZero),
            SlowPollBackoffMultiplier: multiplier,
            IsSoftCapReached: unitsUsed >= softCap,
            IsHardCapReached: unitsUsed >= hardCap,
            NextResetUtc: GetNextResetUtc(pacificDate));
    }

    #endregion Private Methods

    #region Private Nested Types

    /// <summary>
    /// Mutable per-<c>ClientId</c> daily usage counter synchronized by <see cref="SyncRoot"/>.
    /// </summary>
    /// <param name="pacificDate">The initial Pacific Time calendar date.</param>
    private sealed class ClientQuotaState(DateOnly pacificDate)
    {
        /// <summary>
        /// Gets the lock object guarding mutations to this bucket.
        /// </summary>
        public object SyncRoot { get; } = new();

        /// <summary>
        /// Gets or sets the Pacific Time calendar date for <see cref="UnitsUsed"/>.
        /// </summary>
        public DateOnly PacificDate { get; set; } = pacificDate;

        /// <summary>
        /// Gets or sets the cumulative daily quota units consumed.
        /// </summary>
        public int UnitsUsed { get; set; }

        /// <summary>
        /// Gets or sets the most recent quota-consuming operation name.
        /// </summary>
        public string? LastOperation { get; set; }
    }

    #endregion Private Nested Types
}
