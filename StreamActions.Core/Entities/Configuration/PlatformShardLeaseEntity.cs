/*
 * This file is part of StreamActions.
 * Copyright © 2019-2027 StreamActions Team (streamactions.github.io)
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

namespace StreamActions.Core.Entities.Configuration;

/// <summary>
/// Represents a persisted lease record for a single platform-managed shard slot.
/// </summary>
public sealed class PlatformShardLeaseEntity
{
    /// <summary>
    /// Gets or sets the normalized lowercase platform identifier owning this shard slot.
    /// </summary>
    public string PlatformId { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the coordination scope key partitioning shard slots for <see cref="PlatformId"/>.
    /// </summary>
    public string ScopeKey { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the optional external coordinator or conduit identifier associated with this shard scope.
    /// </summary>
    public string? ExternalCoordinatorId { get; set; }

    /// <summary>
    /// Gets or sets the zero-based shard index within the scope.
    /// </summary>
    public int ShardIndex { get; set; }

    /// <summary>
    /// Gets or sets the instance identifier currently owning this shard lease, or <see langword="null"/> if unowned.
    /// </summary>
    public string? OwnerInstanceId { get; set; }

    /// <summary>
    /// Gets or sets the monotonically increasing compare-and-swap fencing token for this shard slot.
    /// </summary>
    public long FencingToken { get; set; }

    /// <summary>
    /// Gets or sets the transport mechanism used by this shard slot.
    /// </summary>
    public PlatformShardTransportKind TransportKind { get; set; }

    /// <summary>
    /// Gets or sets the optional provider-reported status string for this shard.
    /// </summary>
    public string? ShardStatus { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether the current owner has marked this shard for graceful handoff.
    /// </summary>
    public bool IsHandingOff { get; set; }

    /// <summary>
    /// Gets or sets the optional preferred next owner instance identifier during graceful handoff.
    /// </summary>
    public string? PendingOwnerInstanceId { get; set; }

    /// <summary>
    /// Gets or sets the UTC timestamp when the current lease was acquired.
    /// </summary>
    public DateTimeOffset LeaseAcquiredAtUtc { get; set; }

    /// <summary>
    /// Gets or sets the UTC timestamp when the current lease expires unless renewed.
    /// </summary>
    public DateTimeOffset LeaseExpiresAtUtc { get; set; }

    /// <summary>
    /// Gets or sets the UTC timestamp when this shard lease record was last updated.
    /// </summary>
    public DateTimeOffset UpdatedAtUtc { get; set; }
}
