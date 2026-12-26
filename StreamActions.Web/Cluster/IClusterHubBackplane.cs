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

using StreamActions.Core.Events;

namespace StreamActions.Web.Cluster;

/// <summary>
/// Coordinates Hub-to-Hub event relay across multi-replica cluster SignalR backplane hubs.
/// </summary>
public interface IClusterHubBackplane
{
    /// <summary>
    /// Gets the number of currently connected peer cluster Hubs in the mesh.
    /// </summary>
    int ConnectedPeerHubCount { get; }

    /// <summary>
    /// Returns the normalized endpoint URLs of all currently connected peer cluster Hubs.
    /// </summary>
    /// <returns>A read-only collection of connected peer Hub URL strings.</returns>
    IReadOnlyCollection<string> GetConnectedPeerHubUrls();

    /// <summary>
    /// Relays <paramref name="envelope"/> to all connected peer cluster Hubs with loop-preventing hop increment.
    /// </summary>
    /// <param name="envelope">The cluster event envelope to relay.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> completing once peer Hub relay dispatches finish.</returns>
    ValueTask PublishToPeerHubsAsync(ClusterEventEnvelope envelope, CancellationToken cancellationToken = default);
}
