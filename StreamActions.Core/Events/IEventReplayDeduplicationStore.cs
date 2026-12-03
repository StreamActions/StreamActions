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

namespace StreamActions.Core.Events;

/// <summary>
/// Persists processed platform event message identifiers for replay deduplication across restarts.
/// </summary>
public interface IEventReplayDeduplicationStore
{
    /// <summary>
    /// Attempts to record a processed platform event message identifier for deduplication.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="platformId">The normalized platform identifier.</param>
    /// <param name="messageId">The platform-supplied message identifier.</param>
    /// <param name="eventType">The normalized event type.</param>
    /// <param name="processedAtUtc">The UTC timestamp when processing occurred.</param>
    /// <param name="expiresAtUtc">The UTC timestamp when the deduplication entry expires.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns><see langword="true"/> if the event was newly recorded (not a replay); <see langword="false"/> if a non-expired record already exists.</returns>
    ValueTask<bool> TryRecordAsync(
        Guid workspaceId,
        string platformId,
        string messageId,
        string eventType,
        DateTimeOffset processedAtUtc,
        DateTimeOffset expiresAtUtc,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Deletes expired event replay deduplication records at or before <paramref name="utcNow"/>.
    /// </summary>
    /// <param name="utcNow">The current UTC timestamp.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The number of expired records purged.</returns>
    ValueTask<int> PurgeExpiredAsync(DateTimeOffset utcNow, CancellationToken cancellationToken = default);
}
