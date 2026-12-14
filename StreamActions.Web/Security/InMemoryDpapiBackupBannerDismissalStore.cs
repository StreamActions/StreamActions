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

namespace StreamActions.Web.Security;

/// <summary>
/// In-memory <see cref="IDpapiBackupBannerDismissalStore"/> tracking session- and fingerprint-scoped dismissals
/// with automatic 24-hour expiration.
/// </summary>
/// <remarks>
/// Initializes a new instance of the <see cref="InMemoryDpapiBackupBannerDismissalStore"/> class.
/// </remarks>
/// <param name="timeProvider">Optional time provider (defaults to <see cref="TimeProvider.System"/>).</param>
public sealed class InMemoryDpapiBackupBannerDismissalStore(TimeProvider? timeProvider = null) : IDpapiBackupBannerDismissalStore
{
    /// <summary>
    /// Maximum duration a single dismissal remains valid within the same session.
    /// </summary>
    private static readonly TimeSpan _dismissalLifetime = TimeSpan.FromHours(24);

    /// <summary>
    /// Time provider used to evaluate 24-hour dismissal expiration deterministically.
    /// </summary>
    private readonly TimeProvider _timeProvider = timeProvider ?? TimeProvider.System;

    /// <summary>
    /// Active dismissals keyed by <c>(SessionId, RootKeyFingerprint)</c>.
    /// </summary>
    private readonly ConcurrentDictionary<(string SessionId, string RootKeyFingerprint), DateTimeOffset> _dismissals = new();

    /// <inheritdoc />
    public void Dismiss(string sessionId, string rootKeyFingerprint)
    {
        if (string.IsNullOrWhiteSpace(sessionId) || string.IsNullOrWhiteSpace(rootKeyFingerprint))
        {
            return;
        }

        DateTimeOffset now = this._timeProvider.GetUtcNow();
        this._dismissals[(sessionId.Trim(), rootKeyFingerprint.Trim())] = now;

        if (this._dismissals.Count > 1024)
        {
            this.PruneExpired(now);
        }
    }

    /// <inheritdoc />
    public bool IsDismissed(string sessionId, string rootKeyFingerprint)
    {
        if (string.IsNullOrWhiteSpace(sessionId) || string.IsNullOrWhiteSpace(rootKeyFingerprint))
        {
            return false;
        }

        (string, string) key = (sessionId.Trim(), rootKeyFingerprint.Trim());
        if (!this._dismissals.TryGetValue(key, out DateTimeOffset dismissedAtUtc))
        {
            return false;
        }

        DateTimeOffset now = this._timeProvider.GetUtcNow();
        if (now - dismissedAtUtc < _dismissalLifetime)
        {
            return true;
        }

        _ = this._dismissals.TryRemove(key, out _);
        return false;
    }

    /// <summary>
    /// Removes entries whose 24-hour dismissal window has elapsed.
    /// </summary>
    /// <param name="now">The current UTC timestamp.</param>
    private void PruneExpired(DateTimeOffset now)
    {
        foreach (KeyValuePair<(string SessionId, string RootKeyFingerprint), DateTimeOffset> entry in this._dismissals)
        {
            if (now - entry.Value >= _dismissalLifetime)
            {
                _ = this._dismissals.TryRemove(entry.Key, out _);
            }
        }
    }
}
