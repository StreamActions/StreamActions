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

namespace StreamActions.Abstractions.Overlays;

/// <summary>
/// Defines how queued announcements behave when a workspace stream transitions offline.
/// </summary>
public enum StreamOfflinePolicy
{
    /// <summary>
    /// Expires queued and pending-review announcements once the post-stream grace period elapses without reconnection.
    /// </summary>
    ExpireAfterPostStreamGrace = 0,

    /// <summary>
    /// Preserves clean queued and pending-review announcements across stream sessions (moderation-held items still expire at grace end).
    /// </summary>
    KeepAcrossStreams = 1,

    /// <summary>
    /// Discards clean queued and pending-review announcements immediately when the stream goes offline, while allowing moderation-held items to survive reconnect grace capped by their hold TTL.
    /// </summary>
    AutoDiscardImmediately = 2,
}
