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

using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;

namespace StreamActions.Core.Events;

/// <summary>
/// Represents the outcome of evaluating an inbound platform event identifier against the replay deduplication cache.
/// </summary>
/// <param name="IsDuplicate"><see langword="true"/> if the event was already processed within its TTL window; otherwise, <see langword="false"/>.</param>
/// <param name="ExpiresAtUtc">The UTC timestamp when the deduplication entry expires.</param>
public sealed record ReplayDeduplicationResult(bool IsDuplicate, DateTimeOffset ExpiresAtUtc);

/// <summary>
/// Evaluates and records inbound platform event message identifiers using a bounded hot cache and optional durable persistence.
/// </summary>
public interface IEventReplayDeduplicationService
{
    /// <summary>
    /// Evaluates whether <paramref name="messageId"/> has already been processed for <paramref name="workspaceId"/> and <paramref name="platformId"/>, recording it if new.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="platformId">The platform identifier.</param>
    /// <param name="messageId">The platform-supplied unique message identifier.</param>
    /// <param name="eventType">The normalized event type.</param>
    /// <param name="ttl">Optional rolling time-to-live override; defaults to 24 hours.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ReplayDeduplicationResult"/> indicating whether the event is a replay duplicate.</returns>
    ValueTask<ReplayDeduplicationResult> EvaluateAndRecordAsync(
        Guid workspaceId,
        string platformId,
        string messageId,
        string eventType,
        TimeSpan? ttl = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Purges expired entries from both the hot in-memory cache and the backing deduplication store.
    /// </summary>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The number of expired persistent records purged.</returns>
    ValueTask<int> PurgeExpiredAsync(CancellationToken cancellationToken = default);
}

/// <summary>
/// Two-tier rolling-TTL event replay deduplication service backed by a bounded <see cref="ConcurrentDictionary{TKey, TValue}"/>
/// and optional <see cref="IEventReplayDeduplicationStore"/> persistence driven by <see cref="TimeProvider"/>.
/// </summary>
public sealed class EventReplayDeduplicationService : IEventReplayDeduplicationService
{
    /// <summary>
    /// Default rolling TTL applied when callers do not specify an override (24 hours).
    /// </summary>
    private static readonly TimeSpan _defaultTtl = TimeSpan.FromHours(24);

    /// <summary>
    /// Default maximum number of hot-tier entries retained in memory.
    /// </summary>
    private const int _defaultMaxCacheEntries = 10_000;

    /// <summary>
    /// Tier 1 bounded hot cache mapping deduplication keys to UTC expiration instants.
    /// </summary>
    private readonly ConcurrentDictionary<ReplayKey, DateTimeOffset> _hotCache = new();

    /// <summary>
    /// Optional Tier 2 durable deduplication store.
    /// </summary>
    private readonly IEventReplayDeduplicationStore? _store;

    /// <summary>
    /// Time provider driving rolling TTL calculations and expiration checks.
    /// </summary>
    private readonly TimeProvider _timeProvider;

    /// <summary>
    /// Maximum number of entries retained in <see cref="_hotCache"/>.
    /// </summary>
    private readonly int _maxCacheEntries;

    /// <summary>
    /// Default TTL used when <c>ttl</c> parameter is omitted.
    /// </summary>
    private readonly TimeSpan _configuredDefaultTtl;

    /// <summary>
    /// Initializes a new instance of the <see cref="EventReplayDeduplicationService"/> class.
    /// </summary>
    /// <param name="store">Optional Tier 2 persistent deduplication store.</param>
    /// <param name="timeProvider">Optional time provider; defaults to <see cref="TimeProvider.System"/>.</param>
    /// <param name="maxCacheEntries">Maximum number of entries retained in the hot in-memory cache.</param>
    /// <param name="defaultTtl">Optional default rolling TTL; defaults to 24 hours.</param>
    public EventReplayDeduplicationService(
        IEventReplayDeduplicationStore? store = null,
        TimeProvider? timeProvider = null,
        int maxCacheEntries = _defaultMaxCacheEntries,
        TimeSpan? defaultTtl = null)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(maxCacheEntries, 1);

        this._store = store;
        this._timeProvider = timeProvider ?? TimeProvider.System;
        this._maxCacheEntries = maxCacheEntries;
        this._configuredDefaultTtl = defaultTtl is not null && defaultTtl.Value > TimeSpan.Zero
            ? defaultTtl.Value
            : _defaultTtl;
    }

    /// <inheritdoc />
    public async ValueTask<ReplayDeduplicationResult> EvaluateAndRecordAsync(
        Guid workspaceId,
        string platformId,
        string messageId,
        string eventType,
        TimeSpan? ttl = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(platformId);
        ArgumentException.ThrowIfNullOrWhiteSpace(eventType);
        cancellationToken.ThrowIfCancellationRequested();

        DateTimeOffset now = this._timeProvider.GetUtcNow();
        TimeSpan effectiveTtl = ttl is not null && ttl.Value > TimeSpan.Zero
            ? ttl.Value
            : this._configuredDefaultTtl;
        DateTimeOffset expiresAtUtc = now + effectiveTtl;

        if (string.IsNullOrWhiteSpace(messageId))
        {
            return new ReplayDeduplicationResult(IsDuplicate: false, expiresAtUtc);
        }

        string normalizedPlatform = NormalizePlatformId(platformId);
        string normalizedMessageId = messageId.Trim();
        ReplayKey key = new(workspaceId, normalizedPlatform, normalizedMessageId);

        if (!this.TryReserveHotSlot(key, now, expiresAtUtc, out DateTimeOffset existingExpiry))
        {
            return new ReplayDeduplicationResult(IsDuplicate: true, existingExpiry);
        }

        if (this._store is not null)
        {
            try
            {
                bool inserted = await this._store.TryRecordAsync(
                    workspaceId,
                    normalizedPlatform,
                    normalizedMessageId,
                    eventType.Trim(),
                    now,
                    expiresAtUtc,
                    cancellationToken).ConfigureAwait(false);

                if (!inserted)
                {
                    return new ReplayDeduplicationResult(IsDuplicate: true, expiresAtUtc);
                }
            }
            catch
            {
                _ = this._hotCache.TryRemove(new KeyValuePair<ReplayKey, DateTimeOffset>(key, expiresAtUtc));
                throw;
            }
        }

        return new ReplayDeduplicationResult(IsDuplicate: false, expiresAtUtc);
    }

    /// <inheritdoc />
    public async ValueTask<int> PurgeExpiredAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        DateTimeOffset now = this._timeProvider.GetUtcNow();
        this.PruneExpiredHotEntries(now);

        return this._store is null ? 0 : await this._store.PurgeExpiredAsync(now, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Atomically checks and reserves a non-expired hot-tier slot for <paramref name="key"/>.
    /// </summary>
    /// <param name="key">The deduplication composite key.</param>
    /// <param name="now">The current UTC timestamp.</param>
    /// <param name="newExpiry">The new expiration UTC timestamp.</param>
    /// <param name="existingExpiry">Outputs the existing non-expired expiration when returning <see langword="false"/>.</param>
    /// <returns><see langword="true"/> if this caller reserved the slot; <see langword="false"/> if an unexpired entry already existed.</returns>
    private bool TryReserveHotSlot(
        ReplayKey key,
        DateTimeOffset now,
        DateTimeOffset newExpiry,
        out DateTimeOffset existingExpiry)
    {
        while (true)
        {
            if (this._hotCache.TryGetValue(key, out existingExpiry))
            {
                if (existingExpiry > now)
                {
                    return false;
                }

                if (this._hotCache.TryUpdate(key, newExpiry, existingExpiry))
                {
                    return true;
                }

                continue;
            }

            this.EnsureHotCacheCapacity(now);

            if (this._hotCache.TryAdd(key, newExpiry))
            {
                existingExpiry = newExpiry;
                return true;
            }
        }
    }

    /// <summary>
    /// Enforces the bounded capacity of <see cref="_hotCache"/> by pruning expired entries and, if still needed, the earliest-expiring entries.
    /// </summary>
    /// <param name="now">The current UTC timestamp.</param>
    private void EnsureHotCacheCapacity(DateTimeOffset now)
    {
        if (this._hotCache.Count < this._maxCacheEntries)
        {
            return;
        }

        this.PruneExpiredHotEntries(now);

        if (this._hotCache.Count < this._maxCacheEntries)
        {
            return;
        }

        int targetEvictions = Math.Max(1, this._maxCacheEntries / 10);
        foreach (KeyValuePair<ReplayKey, DateTimeOffset> entry in this._hotCache
            .OrderBy(static kvp => kvp.Value)
            .Take(targetEvictions))
        {
            _ = this._hotCache.TryRemove(entry);
        }
    }

    /// <summary>
    /// Removes all entries from <see cref="_hotCache"/> whose expiration timestamp is at or before <paramref name="now"/>.
    /// </summary>
    /// <param name="now">The current UTC timestamp.</param>
    private void PruneExpiredHotEntries(DateTimeOffset now)
    {
        foreach (KeyValuePair<ReplayKey, DateTimeOffset> entry in this._hotCache)
        {
            if (entry.Value <= now)
            {
                _ = this._hotCache.TryRemove(entry);
            }
        }
    }

    /// <summary>
    /// Normalizes a platform identifier for case-insensitive deduplication lookup.
    /// </summary>
    /// <param name="platformId">The raw platform identifier.</param>
    /// <returns>The trimmed, lowercased platform identifier.</returns>
    [SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase", Justification = "StreamActions normalizes platform identifiers to lowercase invariant.")]
    private static string NormalizePlatformId(string platformId) => platformId.Trim().ToLowerInvariant();

    /// <summary>
    /// Composite hot-tier cache key identifying a workspace, normalized platform, and message identifier.
    /// </summary>
    /// <param name="WorkspaceId">The workspace identifier.</param>
    /// <param name="PlatformId">The normalized platform identifier.</param>
    /// <param name="MessageId">The platform message identifier.</param>
    private readonly record struct ReplayKey(Guid WorkspaceId, string PlatformId, string MessageId);
}
