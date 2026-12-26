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

namespace StreamActions.Core.Entities.Configuration;

/// <summary>
/// Represents a virtual partition bucket lease persisted in the shared cluster lease store.
/// </summary>
public sealed class ClusterPartitionLeaseEntity
{
    /// <summary>
    /// Gets or sets the cluster role owning this bucket namespace (for example, <c>source</c> or <c>sink</c>).
    /// </summary>
    public string Role { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the zero-based virtual bucket identifier.
    /// </summary>
    public int BucketId { get; set; }

    /// <summary>
    /// Gets or sets the instance identifier of the current lease owner, or <see langword="null"/> if unowned.
    /// </summary>
    public string? OwnerInstanceId { get; set; }

    /// <summary>
    /// Gets or sets the monotonically increasing compare-and-swap fencing token for this bucket.
    /// </summary>
    public long FencingToken { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether the current owner is gracefully handing off this bucket.
    /// </summary>
    public bool IsHandingOff { get; set; }

    /// <summary>
    /// Gets or sets the optional instance identifier of the preferred next owner during handoff.
    /// </summary>
    public string? PendingOwnerInstanceId { get; set; }

    /// <summary>
    /// Gets or sets the UTC timestamp when the current lease was acquired.
    /// </summary>
    public DateTimeOffset LeaseAcquiredAtUtc { get; set; }

    /// <summary>
    /// Gets or sets the UTC timestamp when the current lease expires if not renewed.
    /// </summary>
    public DateTimeOffset LeaseExpiresAtUtc { get; set; }

    /// <summary>
    /// Gets or sets the UTC timestamp when this lease record was last updated.
    /// </summary>
    public DateTimeOffset UpdatedAtUtc { get; set; }
}
