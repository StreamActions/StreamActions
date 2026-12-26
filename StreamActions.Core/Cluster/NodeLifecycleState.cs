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

namespace StreamActions.Core.Cluster;

/// <summary>
/// Thread-safe default implementation of <see cref="INodeLifecycleState"/> backed by <see cref="TimeProvider"/>.
/// </summary>
public sealed class NodeLifecycleState : INodeLifecycleState
{
    /// <summary>
    /// Synchronization lock protecting drain state transitions.
    /// </summary>
    private readonly Lock _gate = new();

    /// <summary>
    /// Time provider used to stamp when graceful draining began.
    /// </summary>
    private readonly TimeProvider _timeProvider;

    /// <summary>
    /// UTC timestamp when draining started, or <see langword="null"/> when active.
    /// </summary>
    private DateTimeOffset? _drainStartedAtUtc;

    /// <summary>
    /// Initializes a new instance of the <see cref="NodeLifecycleState"/> class.
    /// </summary>
    /// <param name="timeProvider">Optional time provider used for UTC timestamps.</param>
    public NodeLifecycleState(TimeProvider? timeProvider = null)
    {
        this._timeProvider = timeProvider ?? TimeProvider.System;
    }

    /// <inheritdoc/>
    public bool IsDraining
    {
        get
        {
            lock (this._gate)
            {
                return this._drainStartedAtUtc.HasValue;
            }
        }
    }

    /// <inheritdoc/>
    public DateTimeOffset? DrainStartedAtUtc
    {
        get
        {
            lock (this._gate)
            {
                return this._drainStartedAtUtc;
            }
        }
    }

    /// <inheritdoc/>
    public void MarkDraining()
    {
        lock (this._gate)
        {
            if (!this._drainStartedAtUtc.HasValue)
            {
                this._drainStartedAtUtc = this._timeProvider.GetUtcNow();
            }
        }
    }
}

