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

using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace StreamActions.Web.Health;

/// <summary>
/// Readiness health check reporting <see cref="HealthCheckResult.Unhealthy"/> once the host node enters graceful drain mode.
/// </summary>
public sealed class NodeDrainReadinessHealthCheck : IHealthCheck
{
    /// <summary>
    /// Shared node drain lifecycle state inspected for readiness.
    /// </summary>
    private readonly INodeLifecycleState _lifecycleState;

    /// <summary>
    /// Initializes a new instance of the <see cref="NodeDrainReadinessHealthCheck"/> class.
    /// </summary>
    /// <param name="lifecycleState">The shared node drain lifecycle state.</param>
    public NodeDrainReadinessHealthCheck(INodeLifecycleState lifecycleState)
    {
        ArgumentNullException.ThrowIfNull(lifecycleState);
        this._lifecycleState = lifecycleState;
    }

    /// <inheritdoc/>
    public Task<HealthCheckResult> CheckHealthAsync(
        HealthCheckContext context,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(this._lifecycleState.IsDraining
            ? HealthCheckResult.Unhealthy("Node is draining and not accepting new traffic.")
            : HealthCheckResult.Healthy("Node is active."));
}
