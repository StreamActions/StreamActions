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

using Microsoft.Extensions.DependencyInjection;
using System.Collections.Concurrent;

namespace StreamActions.Web.Portal;

/// <summary>
/// Configuration options for <see cref="ViewerPortalRateLimiter"/>.
/// </summary>
public sealed record ViewerPortalRateLimiterOptions
{
    /// <summary>
    /// Gets the maximum number of interactive requests permitted per <c>(workspaceId, viewerProfileId)</c> inside <see cref="ViewerWindow"/>.
    /// </summary>
    public int ViewerPermitLimit { get; init; } = 20;

    /// <summary>
    /// Gets the sliding window duration applied per <c>(workspaceId, viewerProfileId)</c>.
    /// </summary>
    public TimeSpan ViewerWindow { get; init; } = TimeSpan.FromSeconds(60);

    /// <summary>
    /// Gets the maximum number of requests permitted per client IP address inside <see cref="IpWindow"/>.
    /// </summary>
    public int IpPermitLimit { get; init; } = 60;

    /// <summary>
    /// Gets the sliding window duration applied per client IP address.
    /// </summary>
    public TimeSpan IpWindow { get; init; } = TimeSpan.FromSeconds(60);

    /// <summary>
    /// Gets the maximum number of tracked keys retained per bucket dictionary before stale-key pruning and eviction occur.
    /// </summary>
    public int MaxTrackedKeys { get; init; } = 10_000;
}

/// <summary>
/// Thread-safe sliding-window rate limiter keyed by both <c>(Guid workspaceId, Guid? viewerProfileId)</c> and <c>string clientIp</c>
/// with bounded stale-key pruning.
/// </summary>
public sealed class ViewerPortalRateLimiter : IViewerPortalRateLimiter
{
    /// <summary>
    /// Normalized fallback IP key used when no remote IP address is available.
    /// </summary>
    private const string _unknownIpKey = "unknown";

    /// <summary>
    /// Minimum cooldown between full dictionary stale-entry prune sweeps.
    /// </summary>
    private static readonly long _pruneCooldownTicks = TimeSpan.FromSeconds(5).Ticks;

    /// <summary>
    /// Retry-after delay returned when the bucket dictionary remains at capacity after pruning.
    /// </summary>
    private static readonly TimeSpan _capacityRetryAfter = TimeSpan.FromSeconds(5);

    /// <summary>
    /// Time provider supplying UTC timestamps for sliding-window evaluation.
    /// </summary>
    private readonly TimeProvider _timeProvider;

    /// <summary>
    /// Effective rate-limiter configuration.
    /// </summary>
    private readonly ViewerPortalRateLimiterOptions _options;

    /// <summary>
    /// Sliding-window buckets keyed by <c>(workspaceId, viewerProfileId)</c>.
    /// </summary>
    private readonly ConcurrentDictionary<(Guid WorkspaceId, Guid ViewerProfileId), SlidingWindowBucket> _viewerBuckets = new();

    /// <summary>
    /// Sliding-window buckets keyed by normalized client IP address.
    /// </summary>
    private readonly ConcurrentDictionary<string, SlidingWindowBucket> _ipBuckets = new(StringComparer.Ordinal);

    /// <summary>
    /// Monotonic request counter used to trigger periodic stale-key sweeps.
    /// </summary>
    private long _consumeCount;

    /// <summary>
    /// UTC timestamp in ticks of the most recent prune sweep.
    /// </summary>
    private long _lastPruneUtcTicks;

    /// <summary>
    /// Initializes a new instance of the <see cref="ViewerPortalRateLimiter"/> class.
    /// </summary>
    /// <param name="timeProvider">Optional time provider; defaults to <see cref="TimeProvider.System"/>.</param>
    /// <param name="options">Optional rate-limiter options; defaults to 20/60s per viewer and 60/60s per IP.</param>
    [ActivatorUtilitiesConstructor]
    public ViewerPortalRateLimiter(
        TimeProvider? timeProvider = null,
        ViewerPortalRateLimiterOptions? options = null)
    {
        this._timeProvider = timeProvider ?? TimeProvider.System;
        this._options = options ?? new ViewerPortalRateLimiterOptions();

        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(this._options.ViewerPermitLimit);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(this._options.IpPermitLimit);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(this._options.MaxTrackedKeys);

        if (this._options.ViewerWindow <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(options), this._options.ViewerWindow, "ViewerWindow must be positive.");
        }

        if (this._options.IpWindow <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(options), this._options.IpWindow, "IpWindow must be positive.");
        }
    }

    /// <inheritdoc />
    public ViewerPortalRateLimitResult TryConsume(Guid workspaceId, Guid? viewerProfileId, string? clientIp)
    {
        long nowTicks = this._timeProvider.GetUtcNow().UtcTicks;
        string normalizedIp = string.IsNullOrWhiteSpace(clientIp) ? _unknownIpKey : clientIp.Trim();
        long ipWindowTicks = this._options.IpWindow.Ticks;
        long viewerWindowTicks = this._options.ViewerWindow.Ticks;

        if (!this._ipBuckets.TryGetValue(normalizedIp, out SlidingWindowBucket? ipBucket))
        {
            if (this._ipBuckets.Count >= this._options.MaxTrackedKeys)
            {
                this.TryPruneWithCooldown(nowTicks, viewerWindowTicks, ipWindowTicks);
                if (this._ipBuckets.Count >= this._options.MaxTrackedKeys)
                {
                    return new ViewerPortalRateLimitResult(IsAllowed: false, RetryAfter: _capacityRetryAfter);
                }
            }

            ipBucket = this._ipBuckets.GetOrAdd(normalizedIp, static _ => new SlidingWindowBucket());
        }

        SlidingWindowBucket? viewerBucket = null;
        if (viewerProfileId.HasValue && viewerProfileId.Value != Guid.Empty)
        {
            (Guid WorkspaceId, Guid ViewerProfileId) viewerKey = (workspaceId, viewerProfileId.Value);
            if (!this._viewerBuckets.TryGetValue(viewerKey, out viewerBucket))
            {
                if (this._viewerBuckets.Count >= this._options.MaxTrackedKeys)
                {
                    this.TryPruneWithCooldown(nowTicks, viewerWindowTicks, ipWindowTicks);
                    if (this._viewerBuckets.Count >= this._options.MaxTrackedKeys)
                    {
                        return new ViewerPortalRateLimitResult(IsAllowed: false, RetryAfter: _capacityRetryAfter);
                    }
                }

                viewerBucket = this._viewerBuckets.GetOrAdd(viewerKey, static _ => new SlidingWindowBucket());
            }
        }

        TimeSpan? retryAfter = null;
        if (viewerBucket is not null)
        {
            lock (viewerBucket.SyncRoot)
            {
                lock (ipBucket.SyncRoot)
                {
                    TimeSpan? viewerRetry = viewerBucket.CheckAvailability(nowTicks, viewerWindowTicks, this._options.ViewerPermitLimit);
                    TimeSpan? ipRetry = ipBucket.CheckAvailability(nowTicks, ipWindowTicks, this._options.IpPermitLimit);

                    if (viewerRetry.HasValue || ipRetry.HasValue)
                    {
                        retryAfter = MaxRetryAfter(viewerRetry, ipRetry);
                    }
                    else
                    {
                        viewerBucket.Record(nowTicks);
                        ipBucket.Record(nowTicks);
                    }
                }
            }
        }
        else
        {
            lock (ipBucket.SyncRoot)
            {
                TimeSpan? ipRetry = ipBucket.CheckAvailability(nowTicks, ipWindowTicks, this._options.IpPermitLimit);
                if (ipRetry.HasValue)
                {
                    retryAfter = ipRetry;
                }
                else
                {
                    ipBucket.Record(nowTicks);
                }
            }
        }

        long count = Interlocked.Increment(ref this._consumeCount);
        if ((count & 0xFF) == 0
            || this._viewerBuckets.Count > this._options.MaxTrackedKeys
            || this._ipBuckets.Count > this._options.MaxTrackedKeys)
        {
            this.TryPruneWithCooldown(nowTicks, viewerWindowTicks, ipWindowTicks);
        }

        return retryAfter.HasValue
            ? new ViewerPortalRateLimitResult(IsAllowed: false, RetryAfter: retryAfter.Value)
            : new ViewerPortalRateLimitResult(IsAllowed: true, RetryAfter: null);
    }

    /// <summary>
    /// Attempts to run <see cref="PruneStaleEntries{TKey}"/> at most once per <see cref="_pruneCooldownTicks"/> interval.
    /// </summary>
    /// <param name="nowTicks">The current UTC timestamp in ticks.</param>
    /// <param name="viewerWindowTicks">The viewer sliding window duration in ticks.</param>
    /// <param name="ipWindowTicks">The IP sliding window duration in ticks.</param>
    private void TryPruneWithCooldown(long nowTicks, long viewerWindowTicks, long ipWindowTicks)
    {
        long lastPrune = Volatile.Read(ref this._lastPruneUtcTicks);
        if (lastPrune != 0 && nowTicks >= lastPrune && (nowTicks - lastPrune) < _pruneCooldownTicks)
        {
            return;
        }

        if (Interlocked.CompareExchange(ref this._lastPruneUtcTicks, nowTicks, lastPrune) != lastPrune)
        {
            return;
        }

        PruneStaleEntries(this._viewerBuckets, nowTicks, viewerWindowTicks, this._options.MaxTrackedKeys);
        PruneStaleEntries(this._ipBuckets, nowTicks, ipWindowTicks, this._options.MaxTrackedKeys);
    }

    /// <summary>
    /// Gets the number of currently tracked viewer buckets (exposed for diagnostics and unit testing).
    /// </summary>
    internal int TrackedViewerKeyCount => this._viewerBuckets.Count;

    /// <summary>
    /// Gets the number of currently tracked IP buckets (exposed for diagnostics and unit testing).
    /// </summary>
    internal int TrackedIpKeyCount => this._ipBuckets.Count;

    /// <summary>
    /// Returns the greater of two optional retry delays.
    /// </summary>
    /// <param name="first">The first retry delay.</param>
    /// <param name="second">The second retry delay.</param>
    /// <returns>The largest non-null <see cref="TimeSpan"/>.</returns>
    private static TimeSpan? MaxRetryAfter(TimeSpan? first, TimeSpan? second) =>
        (first, second) switch
        {
            (null, null) => null,
            (not null, null) => first,
            (null, not null) => second,
            (not null, not null) => first.Value >= second.Value ? first : second,
        };

    /// <summary>
    /// Removes expired buckets and enforces <paramref name="maxTrackedKeys"/> by evicting the oldest entries.
    /// </summary>
    /// <typeparam name="TKey">The dictionary key type.</typeparam>
    /// <param name="buckets">The bucket dictionary to prune.</param>
    /// <param name="nowTicks">The current UTC timestamp in ticks.</param>
    /// <param name="windowTicks">The sliding window duration in ticks.</param>
    /// <param name="maxTrackedKeys">The maximum number of keys retained.</param>
    private static void PruneStaleEntries<TKey>(
        ConcurrentDictionary<TKey, SlidingWindowBucket> buckets,
        long nowTicks,
        long windowTicks,
        int maxTrackedKeys)
        where TKey : notnull
    {
        long cutoffTicks = nowTicks - windowTicks;
        foreach (KeyValuePair<TKey, SlidingWindowBucket> pair in buckets)
        {
            bool isStale;
            lock (pair.Value.SyncRoot)
            {
                pair.Value.TrimExpired(cutoffTicks);
                isStale = pair.Value.IsEmpty && pair.Value.LastSeenTicks <= cutoffTicks;
            }

            if (isStale)
            {
                _ = buckets.TryRemove(pair.Key, out _);
            }
        }

        int excess = buckets.Count - maxTrackedKeys;
        if (excess <= 0)
        {
            return;
        }

        List<(TKey Key, long LastSeenTicks)> candidates = [];
        foreach (KeyValuePair<TKey, SlidingWindowBucket> pair in buckets)
        {
            lock (pair.Value.SyncRoot)
            {
                candidates.Add((pair.Key, pair.Value.LastSeenTicks));
            }
        }

        candidates.Sort(static (a, b) => a.LastSeenTicks.CompareTo(b.LastSeenTicks));
        int toRemove = Math.Min(excess, candidates.Count);
        for (int i = 0; i < toRemove; i++)
        {
            _ = buckets.TryRemove(candidates[i].Key, out _);
        }
    }

    /// <summary>
    /// Tracks request timestamps for a single sliding-window rate-limit key.
    /// </summary>
    private sealed class SlidingWindowBucket
    {
        /// <summary>
        /// Ordered queue of request timestamps in UTC ticks.
        /// </summary>
        private readonly Queue<long> _timestamps = new();

        /// <summary>
        /// Gets the synchronization object guarding this bucket.
        /// </summary>
        public Lock SyncRoot { get; } = new();

        /// <summary>
        /// Gets the most recent timestamp observed on this bucket in UTC ticks.
        /// </summary>
        public long LastSeenTicks { get; private set; }

        /// <summary>
        /// Gets a value indicating whether the bucket contains no active timestamps.
        /// </summary>
        public bool IsEmpty => this._timestamps.Count == 0;

        /// <summary>
        /// Discards timestamps strictly older than or equal to <paramref name="cutoffTicks"/>.
        /// </summary>
        /// <param name="cutoffTicks">The inclusive expiration cutoff in UTC ticks.</param>
        public void TrimExpired(long cutoffTicks)
        {
            while (this._timestamps.TryPeek(out long oldest) && oldest <= cutoffTicks)
            {
                _ = this._timestamps.Dequeue();
            }
        }

        /// <summary>
        /// Evaluates whether another request can be accepted without mutating the bucket.
        /// </summary>
        /// <param name="nowTicks">The current UTC timestamp in ticks.</param>
        /// <param name="windowTicks">The sliding window duration in ticks.</param>
        /// <param name="limit">The maximum permitted requests inside the window.</param>
        /// <returns><see langword="null"/> when allowed; otherwise, the retry-after <see cref="TimeSpan"/>.</returns>
        public TimeSpan? CheckAvailability(long nowTicks, long windowTicks, int limit)
        {
            long cutoffTicks = nowTicks - windowTicks;
            this.TrimExpired(cutoffTicks);
            this.LastSeenTicks = Math.Max(this.LastSeenTicks, nowTicks);

            if (this._timestamps.Count < limit)
            {
                return null;
            }

            long oldest = this._timestamps.Peek();
            long remainingTicks = oldest + windowTicks - nowTicks;
            return remainingTicks > 0
                ? TimeSpan.FromTicks(remainingTicks)
                : TimeSpan.FromMilliseconds(1);
        }

        /// <summary>
        /// Records a permitted request timestamp.
        /// </summary>
        /// <param name="nowTicks">The current UTC timestamp in ticks.</param>
        public void Record(long nowTicks)
        {
            this._timestamps.Enqueue(nowTicks);
            this.LastSeenTicks = Math.Max(this.LastSeenTicks, nowTicks);
        }
    }
}
