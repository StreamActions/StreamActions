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

using StreamActions.Core.Queues;

namespace StreamActions.Core.Entities.Features;

/// <summary>
/// Represents an individual viewer entry within a <see cref="WorkspaceViewerQueue"/>.
/// </summary>
public sealed class WorkspaceViewerQueueEntry
{
    /// <summary>
    /// Gets or sets the unique queue entry identifier.
    /// </summary>
    public Guid Id { get; set; }

    /// <summary>
    /// Gets or sets the owning workspace identifier.
    /// </summary>
    public Guid WorkspaceId { get; set; }

    /// <summary>
    /// Gets or sets the parent <see cref="WorkspaceViewerQueue"/> identifier.
    /// </summary>
    public Guid QueueId { get; set; }

    /// <summary>
    /// Gets or sets the optional canonical <see cref="WorkspaceViewerProfile"/> identifier resolved for the entrant.
    /// </summary>
    public Guid? ViewerProfileId { get; set; }

    /// <summary>
    /// Gets or sets the normalized platform identifier through which the viewer joined.
    /// </summary>
    public string PlatformId { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the normalized platform-specific user identifier of the entrant.
    /// </summary>
    public string PlatformUserId { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the viewer's display name captured when joining.
    /// </summary>
    public string DisplayName { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets an optional note or in-game identifier provided by the viewer when joining.
    /// </summary>
    public string? Note { get; set; }

    /// <summary>
    /// Gets or sets the current lifecycle status of this queue entry.
    /// </summary>
    public ViewerQueueEntryStatus Status { get; set; } = ViewerQueueEntryStatus.Waiting;

    /// <summary>
    /// Gets or sets the monotonically increasing FIFO queue position assigned upon joining.
    /// </summary>
    public int Position { get; set; }

    /// <summary>
    /// Gets or sets the canonical loyalty points paid when joining the queue.
    /// </summary>
    public long PointsPaid { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether <see cref="PointsPaid"/> has already been refunded.
    /// </summary>
    public bool PointsRefunded { get; set; }

    /// <summary>
    /// Gets or sets the UTC timestamp when the viewer joined the queue.
    /// </summary>
    public DateTimeOffset JoinedAtUtc { get; set; }

    /// <summary>
    /// Gets or sets the UTC timestamp when the viewer was picked from the queue, if picked.
    /// </summary>
    public DateTimeOffset? PickedAtUtc { get; set; }

    /// <summary>
    /// Gets or sets the UTC timestamp when this entry was last updated.
    /// </summary>
    public DateTimeOffset UpdatedAtUtc { get; set; }
}
