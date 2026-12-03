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
/// Represents the lifecycle state of an item inside an announcement queue.
/// </summary>
public enum AnnouncementItemStatus
{
    /// <summary>
    /// The item is cleared for playback and waiting for active queue holds to release.
    /// </summary>
    Queued = 0,

    /// <summary>
    /// The clean item is held for optional operator pre-air review until its review delay expires.
    /// </summary>
    PendingReview = 1,

    /// <summary>
    /// The item failed moderation screening and is held fail-closed pending explicit operator approval or rejection.
    /// </summary>
    HeldForModeration = 2,

    /// <summary>
    /// The item is currently playing on the overlay.
    /// </summary>
    Playing = 3,

    /// <summary>
    /// The item was dispatched to the overlay and any coupled chat channel.
    /// </summary>
    Completed = 4,

    /// <summary>
    /// The item expired due to moderation TTL or post-stream grace period expiration.
    /// </summary>
    Expired = 5,

    /// <summary>
    /// The item was explicitly rejected by a moderator or operator.
    /// </summary>
    Rejected = 6,

    /// <summary>
    /// The item was immediately dropped (for example, during an active burst shield or offline auto-discard policy).
    /// </summary>
    Dropped = 7,
}
