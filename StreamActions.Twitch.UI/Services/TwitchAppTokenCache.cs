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

using StreamActions.Twitch.Api.Common;
using System.Collections.Concurrent;

namespace StreamActions.Twitch.UI.Services;

/// <summary>
/// Provides thread-safe, per-client-ID caching and single-flight refresh coordination for Twitch App Access Tokens.
/// </summary>
public sealed class TwitchAppTokenCache : IDisposable
{
    #region Private Fields

    /// <summary>
    /// Cache entries keyed by Twitch application client identifier.
    /// </summary>
    private readonly ConcurrentDictionary<string, CacheEntry> _entries = new(StringComparer.Ordinal);

    /// <summary>
    /// Disposal guard flag (<c>0</c> = active, <c>1</c> = disposed).
    /// </summary>
    private int _disposed;

    #endregion Private Fields

    #region Public Methods

    /// <summary>
    /// Attempts to return a cached, non-expired App Access Token for <paramref name="clientId"/>.
    /// </summary>
    /// <param name="clientId">The Twitch application client identifier.</param>
    /// <param name="nowUtc">The current UTC timestamp.</param>
    /// <param name="refreshSkew">The pre-expiry refresh buffer before a token is treated as stale.</param>
    /// <param name="token">Receives the cached <see cref="TwitchToken"/> when valid.</param>
    /// <returns><see langword="true"/> if a valid cached token was found; otherwise, <see langword="false"/>.</returns>
    public bool TryGetValidToken(
        string clientId,
        DateTimeOffset nowUtc,
        TimeSpan refreshSkew,
        out TwitchToken? token)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(clientId);

        if (this._entries.TryGetValue(clientId, out CacheEntry? entry))
        {
            CachedAppToken? snapshot = Volatile.Read(ref entry.Current);
            if (IsUsable(snapshot, nowUtc, refreshSkew))
            {
                token = snapshot!.Token;
                return true;
            }
        }

        token = null;
        return false;
    }

    /// <summary>
    /// Returns a cached valid App Access Token for <paramref name="clientId"/> or executes <paramref name="acquireFactory"/> under a per-client single-flight lock.
    /// </summary>
    /// <param name="clientId">The Twitch application client identifier.</param>
    /// <param name="nowUtcProvider">Delegate returning the current UTC timestamp.</param>
    /// <param name="refreshSkew">The pre-expiry refresh buffer.</param>
    /// <param name="forceRefresh">Whether to bypass the cached token when it matches <paramref name="previousAccessToken"/>.</param>
    /// <param name="previousAccessToken">Optional previous access token that failed authorization, used to avoid duplicate refreshes by concurrent waiters.</param>
    /// <param name="acquireFactory">Factory acquiring a fresh <see cref="TwitchToken"/> and its UTC expiry timestamp.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The resolved <see cref="TwitchToken"/>, or <see langword="null"/> if acquisition failed.</returns>
    public async ValueTask<TwitchToken?> GetOrAcquireAsync(
        string clientId,
        Func<DateTimeOffset> nowUtcProvider,
        TimeSpan refreshSkew,
        bool forceRefresh,
        string? previousAccessToken,
        Func<CancellationToken, ValueTask<(TwitchToken Token, DateTimeOffset? ExpiresAtUtc)?>> acquireFactory,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(clientId);
        ArgumentNullException.ThrowIfNull(nowUtcProvider);
        ArgumentNullException.ThrowIfNull(acquireFactory);
        ObjectDisposedException.ThrowIf(Volatile.Read(ref this._disposed) != 0, this);

        CacheEntry entry = this._entries.GetOrAdd(clientId, static _ => new CacheEntry());
        if (!forceRefresh)
        {
            CachedAppToken? fastSnapshot = Volatile.Read(ref entry.Current);
            if (IsUsable(fastSnapshot, nowUtcProvider(), refreshSkew))
            {
                return fastSnapshot!.Token;
            }
        }

        await entry.Gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            DateTimeOffset nowUtc = nowUtcProvider();
            CachedAppToken? lockedSnapshot = Volatile.Read(ref entry.Current);
            if (IsUsable(lockedSnapshot, nowUtc, refreshSkew))
            {
                bool isSameRejectedToken = forceRefresh
                    && !string.IsNullOrWhiteSpace(previousAccessToken)
                    && string.Equals(lockedSnapshot!.Token.OAuth, previousAccessToken, StringComparison.Ordinal);
                if (!isSameRejectedToken)
                {
                    return lockedSnapshot!.Token;
                }
            }

            (TwitchToken Token, DateTimeOffset? ExpiresAtUtc)? acquired = await acquireFactory(cancellationToken).ConfigureAwait(false);
            if (acquired is null)
            {
                return null;
            }

            Volatile.Write(ref entry.Current, new CachedAppToken(acquired.Value.Token, acquired.Value.ExpiresAtUtc));
            return acquired.Value.Token;
        }
        finally
        {
            _ = entry.Gate.Release();
        }
    }

    /// <summary>
    /// Stores an externally supplied App Access Token snapshot for <paramref name="clientId"/> when newer or absent.
    /// </summary>
    /// <param name="clientId">The Twitch application client identifier.</param>
    /// <param name="token">The App Access Token to cache.</param>
    /// <param name="expiresAtUtc">The optional UTC expiry timestamp.</param>
    public void SetToken(string clientId, TwitchToken token, DateTimeOffset? expiresAtUtc)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(clientId);
        ArgumentNullException.ThrowIfNull(token);

        if (Volatile.Read(ref this._disposed) != 0)
        {
            return;
        }

        CacheEntry entry = this._entries.GetOrAdd(clientId, static _ => new CacheEntry());
        Volatile.Write(ref entry.Current, new CachedAppToken(token, expiresAtUtc));
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (Interlocked.Exchange(ref this._disposed, 1) != 0)
        {
            return;
        }

        foreach (KeyValuePair<string, CacheEntry> pair in this._entries)
        {
            pair.Value.Gate.Dispose();
        }

        this._entries.Clear();
    }

    #endregion Public Methods

    #region Private Methods

    /// <summary>
    /// Determines whether <paramref name="cached"/> contains a usable non-stale token at <paramref name="nowUtc"/>.
    /// </summary>
    /// <param name="cached">The cached token snapshot.</param>
    /// <param name="nowUtc">The current UTC timestamp.</param>
    /// <param name="refreshSkew">The pre-expiry refresh buffer.</param>
    /// <returns><see langword="true"/> if usable; otherwise, <see langword="false"/>.</returns>
    private static bool IsUsable(CachedAppToken? cached, DateTimeOffset nowUtc, TimeSpan refreshSkew) =>
        cached is not null
        && !string.IsNullOrWhiteSpace(cached.Token.OAuth)
        && (!cached.ExpiresAtUtc.HasValue || cached.ExpiresAtUtc.Value > nowUtc + refreshSkew);

    #endregion Private Methods

    #region Private Nested Types

    /// <summary>
    /// Immutable cached App Access Token payload and expiry metadata.
    /// </summary>
    /// <param name="Token">The cached App Access Token.</param>
    /// <param name="ExpiresAtUtc">The optional UTC expiry timestamp.</param>
    private sealed record CachedAppToken(TwitchToken Token, DateTimeOffset? ExpiresAtUtc);

    /// <summary>
    /// Holds the per-client single-flight semaphore and current cached token snapshot.
    /// </summary>
    private sealed class CacheEntry
    {
        /// <summary>
        /// Single-flight gate serializing token acquisition and refresh for a single client ID.
        /// </summary>
        public SemaphoreSlim Gate { get; } = new(1, 1);

        /// <summary>
        /// Latest cached token snapshot, updated atomically via <see cref="Volatile.Write{T}(ref T, T)"/>.
        /// </summary>
        public CachedAppToken? Current;
    }

    #endregion Private Nested Types
}
