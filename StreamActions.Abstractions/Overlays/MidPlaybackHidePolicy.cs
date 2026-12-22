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
/// Defines how a currently playing announcement is handled when the target overlay renderer hides or disconnects mid-playback.
/// </summary>
public enum MidPlaybackHidePolicy
{
    /// <summary>
    /// Returns the interrupted announcement to the head of the queue so it plays again once visible.
    /// </summary>
    RequeueAtHead = 0,

    /// <summary>
    /// Marks the interrupted announcement as completed without replaying it.
    /// </summary>
    MarkCompleted = 1,
}
