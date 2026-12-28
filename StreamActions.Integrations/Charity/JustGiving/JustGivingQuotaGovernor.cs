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

using StreamActions.Common.Attributes;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Net.Http.Headers;

namespace StreamActions.Integrations.Charity.JustGiving;

/// <summary>
/// Enforces Blackbaud SKY API JustGiving rate limits (10 calls/sec rolling window),
/// tier daily call caps resetting at <c>00:00 UTC</c>, <c>429 Retry-After</c> backoff,
/// and clean <c>403 Forbidden</c> halting until the next <c>00:00 UTC</c> quota reset.
/// </summary>
[DocParser("JustGiving Blackbaud SKY API", 296, "https://developer.blackbaud.com/skyapi/apis/justgiving", "justgiving/JustGivingParser")]
public sealed class JustGivingQuotaGovernor
{
    /// <summary>
    /// Maximum allowed calls per rolling 1-second window.
    /// </summary>
    public const int MaxCallsPerSecond = 10;

    /// <summary>
    /// Daily call cap for the Blackbaud SKY API Free tier.
    /// </summary>
    public const int FreeTierDailyLimit = 1_000;

    /// <summary>
    /// Daily call cap for the Blackbaud SKY API Standard tier.
    /// </summary>
    public const int StandardTierDailyLimit = 25_000;

    /// <summary>
    /// Daily call cap for the Blackbaud SKY API Partner tier.
    /// </summary>
    public const int PartnerTierDailyLimit = 500_000;

    /// <summary>
    /// Rolling burst-window duration.
    /// </summary>
    private static readonly TimeSpan _burstWindow = TimeSpan.FromSeconds(1);

    /// <summary>
    /// Fallback backoff applied when a <c>429</c> response omits a valid <c>Retry-After</c> header.
    /// </summary>
    private static readonly TimeSpan _defaultRetryAfter = TimeSpan.FromSeconds(1);

    /// <summary>
    /// Clock used to evaluate UTC day rollovers, rolling 1-second windows, and <c>Retry-After</c> deadlines.
    /// </summary>
    private readonly TimeProvider _timeProvider;

    /// <summary>
    /// Synchronizes all quota state transitions.
    /// </summary>
    private readonly Lock _gate = new();

    /// <summary>
    /// UTC timestamps of calls accepted within the rolling 1-second window.
    /// </summary>
    private readonly Queue<DateTimeOffset> _recentCallTimestamps = new();

    /// <summary>
    /// UTC date representing the currently tracked daily quota bucket.
    /// </summary>
    private DateOnly _currentUtcDay;

    /// <summary>
    /// Number of calls consumed during <see cref="_currentUtcDay"/>.
    /// </summary>
    private int _dailyUsed;

    /// <summary>
    /// UTC timestamp until which requests are deferred following a <c>429 Too Many Requests</c> response.
    /// </summary>
    private DateTimeOffset? _retryAfterUntilUtc;

    /// <summary>
    /// Whether non-essential polling is halted until <c>00:00 UTC</c> following a <c>403 Forbidden</c> response.
    /// </summary>
    private bool _isQuotaExhaustedHalted;

    /// <summary>
    /// Optional reason describing the active halt state.
    /// </summary>
    private string? _haltReason;

    /// <summary>
    /// Initializes a new instance of the <see cref="JustGivingQuotaGovernor"/> class.
    /// </summary>
    /// <param name="tier">The Blackbaud SKY API subscription tier controlling the daily cap.</param>
    /// <param name="timeProvider">Optional clock instance; defaults to <see cref="TimeProvider.System"/>.</param>
    public JustGivingQuotaGovernor(JustGivingApiTiers tier = JustGivingApiTiers.Free, TimeProvider? timeProvider = null)
    {
        this.Tier = tier;
        this.DailyLimit = GetDailyLimit(tier);
        this._timeProvider = timeProvider ?? TimeProvider.System;
        this._currentUtcDay = DateOnly.FromDateTime(this._timeProvider.GetUtcNow().UtcDateTime);
    }

    /// <summary>
    /// Gets the active Blackbaud SKY API subscription tier.
    /// </summary>
    public JustGivingApiTiers Tier { get; }

    /// <summary>
    /// Gets the daily call cap for <see cref="Tier"/>.
    /// </summary>
    public int DailyLimit { get; }

    /// <summary>
    /// Returns the daily call cap associated with <paramref name="tier"/>.
    /// </summary>
    /// <param name="tier">The Blackbaud SKY API subscription tier.</param>
    /// <returns>The daily request limit.</returns>
    public static int GetDailyLimit(JustGivingApiTiers tier) => tier switch
    {
        JustGivingApiTiers.Free => FreeTierDailyLimit,
        JustGivingApiTiers.Standard => StandardTierDailyLimit,
        JustGivingApiTiers.Partner => PartnerTierDailyLimit,
        _ => FreeTierDailyLimit
    };

    /// <summary>
    /// Attempts to reserve a single API call against the 10 calls/sec window, daily tier cap,
    /// active <c>429 Retry-After</c> backoff, and <c>403</c> quota halt state.
    /// </summary>
    /// <param name="blockReason">When denied, contains a descriptive non-sensitive reason.</param>
    /// <param name="retryAfter">When denied, contains the wait duration before the next eligible attempt.</param>
    /// <returns><see langword="true"/> when the request is permitted; otherwise <see langword="false"/>.</returns>
    [SuppressMessage("Design", "CA1021:Avoid out parameters", Justification = "TryAcquire follows the standard Try-pattern while returning block reason and retry delay.")]
    public bool TryAcquire(out string? blockReason, out TimeSpan? retryAfter)
    {
        lock (this._gate)
        {
            DateTimeOffset now = this._timeProvider.GetUtcNow();
            this.RolloverIfNewUtcDay(now);
            this.PruneBurstWindow(now);

            DateTimeOffset nextResetUtc = ComputeNextDailyResetUtc(now);
            if (this._isQuotaExhaustedHalted)
            {
                blockReason = this._haltReason ?? "JustGiving quota exhausted (403 Forbidden); polling halted until 00:00 UTC.";
                retryAfter = nextResetUtc - now;
                return false;
            }

            if (this._retryAfterUntilUtc.HasValue && now < this._retryAfterUntilUtc.Value)
            {
                blockReason = "JustGiving rate limit active (429 Retry-After).";
                retryAfter = this._retryAfterUntilUtc.Value - now;
                return false;
            }

            if (this._dailyUsed >= this.DailyLimit)
            {
                blockReason = $"JustGiving daily quota limit of {this.DailyLimit} calls reached; resets at 00:00 UTC.";
                retryAfter = nextResetUtc - now;
                return false;
            }

            if (this._recentCallTimestamps.Count >= MaxCallsPerSecond)
            {
                DateTimeOffset oldest = this._recentCallTimestamps.Peek();
                TimeSpan wait = oldest + _burstWindow - now;
                blockReason = $"JustGiving per-second limit of {MaxCallsPerSecond} calls/sec reached.";
                retryAfter = wait > TimeSpan.Zero ? wait : TimeSpan.FromMilliseconds(1);
                return false;
            }

            this._recentCallTimestamps.Enqueue(now);
            this._dailyUsed++;
            blockReason = null;
            retryAfter = null;
            return true;
        }
    }

    /// <summary>
    /// Records a <c>429 Too Many Requests</c> response and applies its <c>Retry-After</c> header backoff.
    /// </summary>
    /// <param name="headers">Optional HTTP response headers from the <c>429</c> response.</param>
    public void RecordRateLimited(HttpResponseHeaders? headers)
    {
        string? rawRetryAfter = null;
        if (headers?.RetryAfter is not null)
        {
            if (headers.RetryAfter.Delta.HasValue)
            {
                this.RecordRateLimitedDelay(headers.RetryAfter.Delta.Value);
                return;
            }

            if (headers.RetryAfter.Date.HasValue)
            {
                this.RecordRateLimitedUntil(headers.RetryAfter.Date.Value);
                return;
            }
        }

        if (headers is not null && headers.TryGetValues("Retry-After", out IEnumerable<string>? values))
        {
            rawRetryAfter = values.FirstOrDefault();
        }

        this.RecordRateLimited(rawRetryAfter);
    }

    /// <summary>
    /// Records a <c>429 Too Many Requests</c> response using a raw <c>Retry-After</c> header value
    /// (delta seconds or HTTP-date).
    /// </summary>
    /// <param name="retryAfterHeaderValue">The raw <c>Retry-After</c> header string, if supplied.</param>
    public void RecordRateLimited(string? retryAfterHeaderValue)
    {
        DateTimeOffset now = this._timeProvider.GetUtcNow();
        if (!string.IsNullOrWhiteSpace(retryAfterHeaderValue))
        {
            string trimmed = retryAfterHeaderValue.Trim();
            if (double.TryParse(trimmed, NumberStyles.Float, CultureInfo.InvariantCulture, out double seconds) && seconds >= 0)
            {
                this.RecordRateLimitedUntil(now + TimeSpan.FromSeconds(seconds));
                return;
            }

            if (DateTimeOffset.TryParse(
                trimmed,
                CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
                out DateTimeOffset date))
            {
                this.RecordRateLimitedUntil(date > now ? date : now + _defaultRetryAfter);
                return;
            }
        }

        this.RecordRateLimitedDelay(_defaultRetryAfter);
    }

    /// <summary>
    /// Records a <c>403 Forbidden</c> quota response and cleanly halts non-essential polling until <c>00:00 UTC</c>.
    /// </summary>
    /// <param name="detail">Optional non-sensitive diagnostic detail.</param>
    public void RecordQuotaForbidden(string? detail = null)
    {
        lock (this._gate)
        {
            DateTimeOffset now = this._timeProvider.GetUtcNow();
            this.RolloverIfNewUtcDay(now);
            this._isQuotaExhaustedHalted = true;
            this._haltReason = string.IsNullOrWhiteSpace(detail)
                ? "JustGiving API returned 403 Forbidden; non-essential polling halted until 00:00 UTC reset."
                : detail.Trim();
        }
    }

    /// <summary>
    /// Returns a point-in-time diagnostic snapshot including the countdown to the next <c>00:00 UTC</c> quota reset.
    /// </summary>
    /// <returns>The current <see cref="JustGivingQuotaSnapshot"/>.</returns>
    public JustGivingQuotaSnapshot GetSnapshot()
    {
        lock (this._gate)
        {
            DateTimeOffset now = this._timeProvider.GetUtcNow();
            this.RolloverIfNewUtcDay(now);
            this.PruneBurstWindow(now);

            DateTimeOffset nextResetUtc = ComputeNextDailyResetUtc(now);
            TimeSpan countdown = nextResetUtc - now;
            if (countdown < TimeSpan.Zero)
            {
                countdown = TimeSpan.Zero;
            }

            DateTimeOffset? activeRetryAfter = this._retryAfterUntilUtc.HasValue && this._retryAfterUntilUtc.Value > now
                ? this._retryAfterUntilUtc.Value
                : null;

            return new(
                Tier: this.Tier,
                DailyLimit: this.DailyLimit,
                DailyUsed: this._dailyUsed,
                DailyRemaining: Math.Max(0, this.DailyLimit - this._dailyUsed),
                NextDailyResetUtc: nextResetUtc,
                TimeUntilDailyReset: countdown,
                CallsInLastSecond: this._recentCallTimestamps.Count,
                MaxCallsPerSecond: MaxCallsPerSecond,
                RetryAfterUntilUtc: activeRetryAfter,
                IsQuotaExhaustedHalted: this._isQuotaExhaustedHalted,
                HaltReason: this._haltReason);
        }
    }

    /// <summary>
    /// Computes the next <c>00:00:00Z</c> boundary strictly after <paramref name="utcNow"/>.
    /// </summary>
    /// <param name="utcNow">The current UTC timestamp.</param>
    /// <returns>The next UTC midnight <see cref="DateTimeOffset"/>.</returns>
    private static DateTimeOffset ComputeNextDailyResetUtc(DateTimeOffset utcNow)
    {
        DateTime nextDate = utcNow.UtcDateTime.Date.AddDays(1);
        return new DateTimeOffset(nextDate, TimeSpan.Zero);
    }

    /// <summary>
    /// Records a relative <c>Retry-After</c> backoff delay.
    /// </summary>
    /// <param name="delay">The backoff duration.</param>
    private void RecordRateLimitedDelay(TimeSpan delay)
    {
        TimeSpan clamped = delay > TimeSpan.Zero ? delay : _defaultRetryAfter;
        this.RecordRateLimitedUntil(this._timeProvider.GetUtcNow() + clamped);
    }

    /// <summary>
    /// Advances <see cref="_retryAfterUntilUtc"/> monotonically to <paramref name="untilUtc"/>.
    /// </summary>
    /// <param name="untilUtc">The UTC deadline until which calls are paused.</param>
    private void RecordRateLimitedUntil(DateTimeOffset untilUtc)
    {
        lock (this._gate)
        {
            if (!this._retryAfterUntilUtc.HasValue || untilUtc > this._retryAfterUntilUtc.Value)
            {
                this._retryAfterUntilUtc = untilUtc;
            }
        }
    }

    /// <summary>
    /// Resets daily counters and any active <c>403</c> quota halt when UTC midnight rolls over.
    /// </summary>
    /// <param name="now">The current UTC timestamp.</param>
    private void RolloverIfNewUtcDay(DateTimeOffset now)
    {
        DateOnly today = DateOnly.FromDateTime(now.UtcDateTime);
        if (today != this._currentUtcDay)
        {
            this._currentUtcDay = today;
            this._dailyUsed = 0;
            this._isQuotaExhaustedHalted = false;
            this._haltReason = null;
        }
    }

    /// <summary>
    /// Evicts call timestamps older than the rolling 1-second burst window.
    /// </summary>
    /// <param name="now">The current UTC timestamp.</param>
    private void PruneBurstWindow(DateTimeOffset now)
    {
        while (this._recentCallTimestamps.Count > 0 && now - this._recentCallTimestamps.Peek() >= _burstWindow)
        {
            _ = this._recentCallTimestamps.Dequeue();
        }
    }
}
