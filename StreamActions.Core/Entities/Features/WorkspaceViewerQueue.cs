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

using StreamActions.Core.Engagement;
using StreamActions.Core.Entities.Workspaces;
using System.Diagnostics.CodeAnalysis;

namespace StreamActions.Core.Entities.Features;

/// <summary>
/// Represents a multi-instance viewer queue within a <see cref="Workspace"/>.
/// </summary>
[SuppressMessage("Naming", "CA1711:Identifiers should not have incorrect suffix", Justification = "Domain entity name required by the viewer queue data model.")]
public sealed class WorkspaceViewerQueue
{
    /// <summary>
    /// Gets or sets the unique viewer queue identifier.
    /// </summary>
    public Guid Id { get; set; }

    /// <summary>
    /// Gets or sets the parent <see cref="Workspace"/> identifier.
    /// </summary>
    public Guid WorkspaceId { get; set; }

    /// <summary>
    /// Gets or sets the human-readable title of the queue.
    /// </summary>
    public string Title { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the unique workspace-scoped normalized slug identifying this queue.
    /// </summary>
    public string Slug { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets a value indicating whether this queue is the active primary queue for bare <c>!queue</c> commands.
    /// </summary>
    public bool IsPrimary { get; set; }

    /// <summary>
    /// Gets or sets the lifecycle status of this queue instance.
    /// </summary>
    public EngagementInstanceStatus Status { get; set; } = EngagementInstanceStatus.Draft;

    /// <summary>
    /// Gets or sets the serialized <see cref="EngagementEligibilityRules"/> JSON payload.
    /// </summary>
    public string EligibilityRulesJson { get; set; } = "{}";

    /// <summary>
    /// Gets or sets the optional maximum number of concurrent waiting entrants allowed in the queue.
    /// </summary>
    public int? MaxSize { get; set; }

    /// <summary>
    /// Gets or sets the optional canonical loyalty points cost deducted when joining the queue.
    /// </summary>
    public long EntryCostPoints { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether waiting entrants are refunded <see cref="WorkspaceViewerQueueEntry.PointsPaid"/> when leaving voluntarily.
    /// </summary>
    public bool RefundOnLeave { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether waiting entrants are refunded <see cref="WorkspaceViewerQueueEntry.PointsPaid"/> when cleared or canceled.
    /// </summary>
    public bool RefundOnCancel { get; set; }

    /// <summary>
    /// Gets or sets the optional bound game or category display name for automatic activation.
    /// </summary>
    public string? BoundGameCategory { get; set; }

    /// <summary>
    /// Gets or sets the normalized lowercase invariant form of <see cref="BoundGameCategory"/>.
    /// </summary>
    public string? NormalizedBoundGameCategory { get; set; }

    /// <summary>
    /// Gets or sets the optional platform-specific category identifier for automatic activation.
    /// </summary>
    public string? BoundPlatformCategoryId { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether this <see cref="EngagementInstanceStatus.Draft"/> queue automatically opens when the stream enters a matching category.
    /// </summary>
    public bool AutoActivateOnCategoryMatch { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether auto-activating this queue also promotes it to <see cref="IsPrimary"/>.
    /// </summary>
    public bool PromoteToPrimaryOnAutoActivate { get; set; }

    /// <summary>
    /// Gets or sets the optional auto-close countdown duration in seconds applied when opened.
    /// </summary>
    public int? AutoCloseDurationSeconds { get; set; }

    /// <summary>
    /// Gets or sets the UTC deadline at which the open queue automatically closes, or <see langword="null"/> when paused or unconfigured.
    /// </summary>
    public DateTimeOffset? ClosesAtUtc { get; set; }

    /// <summary>
    /// Gets or sets the remaining countdown seconds preserved while the queue is <see cref="EngagementInstanceStatus.Locked"/>.
    /// </summary>
    public int? PausedRemainingSeconds { get; set; }

    /// <summary>
    /// Gets or sets the optional number of seconds prior to <see cref="ClosesAtUtc"/> when a close warning announcement is dispatched.
    /// </summary>
    public int? WarningBeforeCloseSeconds { get; set; }

    /// <summary>
    /// Gets or sets the UTC timestamp when the close warning announcement was sent, preventing duplicate warnings.
    /// </summary>
    public DateTimeOffset? CloseWarningSentAtUtc { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether a chat announcement is sent when this queue closes automatically.
    /// </summary>
    public bool AnnounceOnAutoClose { get; set; }

    /// <summary>
    /// Gets or sets the UTC timestamp when the queue was created.
    /// </summary>
    public DateTimeOffset CreatedAtUtc { get; set; }

    /// <summary>
    /// Gets or sets the UTC timestamp when the queue was last updated.
    /// </summary>
    public DateTimeOffset UpdatedAtUtc { get; set; }

    /// <summary>
    /// Gets or sets the UTC timestamp when the queue was closed, if closed.
    /// </summary>
    public DateTimeOffset? ClosedAtUtc { get; set; }

    /// <summary>
    /// Gets the viewer entries belonging to this queue.
    /// </summary>
    public ICollection<WorkspaceViewerQueueEntry> Entries { get; } = [];
}
