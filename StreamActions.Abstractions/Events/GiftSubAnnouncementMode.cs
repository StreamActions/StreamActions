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

namespace StreamActions.Abstractions.Events;

/// <summary>
/// Controls how gift subscription events are aggregated and announced during a debounce window.
/// </summary>
public enum GiftSubAnnouncementMode
{
    /// <summary>
    /// Announces every gifted subscription individually as it arrives.
    /// </summary>
    Individual = 0,

    /// <summary>
    /// Announces single gifted subscriptions (<c>total == 1</c>) and suppresses individual recipient announcements for mass gifts (<c>total &gt; 1</c>).
    /// </summary>
    SingleOnly = 1,

    /// <summary>
    /// Aggregates the gifter and recipients over the debounce window into a single summary announcement.
    /// </summary>
    Combined = 2,

    /// <summary>
    /// Suppresses all gift subscription announcement output while still forwarding events to action triggers and ledgers.
    /// </summary>
    Disabled = 3,
}
