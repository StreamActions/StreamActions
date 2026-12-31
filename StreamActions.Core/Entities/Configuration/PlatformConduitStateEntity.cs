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
/// Represents persisted coordinator and scaling state for a platform-managed conduit or multi-shard subscription scope.
/// </summary>
public sealed class PlatformConduitStateEntity
{
    /// <summary>
    /// Gets or sets the normalized lowercase platform identifier owning this coordinator scope.
    /// </summary>
    public string PlatformId { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the coordination scope key partitioning coordinator state within <see cref="PlatformId"/>.
    /// </summary>
    public string ScopeKey { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the optional external platform conduit or coordinator identifier.
    /// </summary>
    public string? ConduitId { get; set; }

    /// <summary>
    /// Gets or sets the desired number of active shards for this scope.
    /// </summary>
    public int DesiredShardCount { get; set; }

    /// <summary>
    /// Gets or sets the currently active number of shards registered for this scope.
    /// </summary>
    public int ActiveShardCount { get; set; }

    /// <summary>
    /// Gets or sets the preferred event transport mechanism for shards within this scope.
    /// </summary>
    public PlatformShardTransportKind PreferredTransportKind { get; set; }

    /// <summary>
    /// Gets or sets the webhook signing secret for this scope, which is encrypted at rest by the database store.
    /// </summary>
    public string? ProtectedWebhookSecret { get; set; }

    /// <summary>
    /// Gets or sets the optional UTC timestamp indicating when this scope first became eligible to scale down.
    /// </summary>
    public DateTimeOffset? ScaleDownCandidateSinceUtc { get; set; }

    /// <summary>
    /// Gets or sets the UTC timestamp when this coordinator state record was created.
    /// </summary>
    public DateTimeOffset CreatedAtUtc { get; set; }

    /// <summary>
    /// Gets or sets the UTC timestamp when this coordinator state record was last updated.
    /// </summary>
    public DateTimeOffset UpdatedAtUtc { get; set; }
}
