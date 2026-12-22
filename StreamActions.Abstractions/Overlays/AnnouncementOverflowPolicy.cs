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
/// Defines the eviction or coalescing policy applied when a workspace announcement queue reaches capacity.
/// </summary>
public enum AnnouncementOverflowPolicy
{
    /// <summary>
    /// Drops the oldest queued item to make room for the incoming announcement.
    /// </summary>
    DropOldest = 0,

    /// <summary>
    /// Drops the lowest-priority queued item (for example, follow alerts before subscriptions, cheers, or tips) or rejects a lower-priority incoming item.
    /// </summary>
    DropLowestPriority = 1,

    /// <summary>
    /// Merges overflow follow or summary announcements into a single summary item.
    /// </summary>
    CoalesceSummary = 2,
}
