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

namespace StreamActions.Core.Entities.Features;

/// <summary>
/// Represents an immutable trigger history log entry recorded for a <see cref="WorkspaceCountdownTimer"/>.
/// </summary>
public sealed class WorkspaceCountdownTimerHistoryEntry
{
    /// <summary>
    /// Gets or sets the unique history entry identifier.
    /// </summary>
    public Guid Id { get; set; }

    /// <summary>
    /// Gets or sets the owning workspace identifier.
    /// </summary>
    public Guid WorkspaceId { get; set; }

    /// <summary>
    /// Gets or sets the parent <see cref="WorkspaceCountdownTimer"/> identifier.
    /// </summary>
    public Guid TimerId { get; set; }

    /// <summary>
    /// Gets or sets the UTC timestamp when the trigger occurred.
    /// </summary>
    public DateTimeOffset TimestampUtc { get; set; }

    /// <summary>
    /// Gets or sets the trigger origin category or platform identifier (max 64 characters).
    /// </summary>
    public string Origin { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the optional external application name for API-triggered adjustments (max 128 characters).
    /// </summary>
    public string? ExternalAppName { get; set; }

    /// <summary>
    /// Gets or sets the optional viewer display name associated with the trigger (max 128 characters).
    /// </summary>
    public string? ViewerName { get; set; }

    /// <summary>
    /// Gets or sets the normalized trigger event type (max 64 characters).
    /// </summary>
    public string EventType { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the human-readable description of the trigger event (max 512 characters).
    /// </summary>
    public string EventDescription { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the optional raw monetary or unit amount associated with the event.
    /// </summary>
    public decimal? RawAmount { get; set; }

    /// <summary>
    /// Gets or sets the optional ISO currency code for <see cref="RawAmount"/> (max 16 characters).
    /// </summary>
    public string? RawCurrency { get; set; }

    /// <summary>
    /// Gets or sets the duration delta in seconds applied (or buffered) by this event.
    /// </summary>
    public long AppliedDeltaSeconds { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether the event was buffered during the pre-stream window.
    /// </summary>
    public bool WasBuffered { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether the applied delta was clamped by the cumulative cap.
    /// </summary>
    public bool WasClamped { get; set; }
}
