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

namespace StreamActions.Abstractions.Plugins;

/// <summary>
/// Tracks whether the current host node is gracefully draining prior to shutdown.
/// </summary>
public interface INodeLifecycleState
{
    /// <summary>
    /// Gets a value indicating whether this node has entered graceful drain mode.
    /// </summary>
    bool IsDraining { get; }

    /// <summary>
    /// Gets the UTC timestamp when graceful drain mode began, or <see langword="null"/> if the node is active.
    /// </summary>
    DateTimeOffset? DrainStartedAtUtc { get; }

    /// <summary>
    /// Transitions this node into graceful drain mode in an idempotent, thread-safe manner.
    /// </summary>
    void MarkDraining();
}

