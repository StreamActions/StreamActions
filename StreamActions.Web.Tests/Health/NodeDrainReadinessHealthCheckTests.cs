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

using FluentAssertions;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using StreamActions.Core.Cluster;
using StreamActions.Web.Health;
using Xunit;
using XunitTestContext = Xunit.TestContext;

namespace StreamActions.Web.Tests.Health;

/// <summary>
/// Unit tests for <see cref="NodeDrainReadinessHealthCheck"/>.
/// </summary>
public sealed class NodeDrainReadinessHealthCheckTests
{
    #region CheckHealthAsync
    [Fact]
    [Trait("Member", "CheckHealthAsync")]
    public async Task CheckHealthAsync_TransitionsFromHealthyToUnhealthyWhenNodeEntersDrainMode()
    {
        NodeLifecycleState lifecycleState = new();
        NodeDrainReadinessHealthCheck healthCheck = new(lifecycleState);
        HealthCheckContext context = new();

        HealthCheckResult activeResult = await healthCheck.CheckHealthAsync(
            context,
            XunitTestContext.Current.CancellationToken);
        _ = activeResult.Status.Should().Be(HealthStatus.Healthy);

        lifecycleState.MarkDraining();

        HealthCheckResult drainingResult = await healthCheck.CheckHealthAsync(
            context,
            XunitTestContext.Current.CancellationToken);
        _ = drainingResult.Status.Should().Be(HealthStatus.Unhealthy);
        _ = drainingResult.Description.Should().Be("Node is draining and not accepting new traffic.");
    }
    #endregion
}
