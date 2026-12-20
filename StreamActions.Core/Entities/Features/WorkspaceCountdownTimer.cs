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

using StreamActions.Core.Entities.Workspaces;
using StreamActions.Core.Timers;

namespace StreamActions.Core.Entities.Features;

/// <summary>
/// Represents a named multi-instance stream countdown timer belonging to a <see cref="Workspace"/>.
/// </summary>
public sealed class WorkspaceCountdownTimer
{
    /// <summary>
    /// Gets or sets the unique countdown timer identifier.
    /// </summary>
    public Guid Id { get; set; }

    /// <summary>
    /// Gets or sets the parent <see cref="Workspace"/> identifier.
    /// </summary>
    public Guid WorkspaceId { get; set; }

    /// <summary>
    /// Gets or sets the human-readable countdown timer name (max 128 characters).
    /// </summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the normalized lowercase timer slug unique per <see cref="WorkspaceId"/> (max 128 characters).
    /// </summary>
    public string TimerSlug { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the initial base duration in seconds used when creating or resetting the timer.
    /// </summary>
    public long InitialDurationSeconds { get; set; }

    /// <summary>
    /// Gets or sets the optional maximum cumulative duration cap in seconds across initial duration plus net increases.
    /// </summary>
    public long? MaxTotalDurationSeconds { get; set; }

    /// <summary>
    /// Gets or sets the display template string supporting <c>{timeleft}</c> and <c>{countdown}</c> tokens (max 512 characters).
    /// </summary>
    public string DisplayTemplate { get; set; } = "{timeleft}";

    /// <summary>
    /// Gets or sets the zero-crossing behavior mode.
    /// </summary>
    public CountdownTimerZeroMode ZeroMode { get; set; }

    /// <summary>
    /// Gets or sets the custom display text rendered when <see cref="ZeroMode"/> is <see cref="CountdownTimerZeroMode.CustomTextOnZero"/> (max 512 characters).
    /// </summary>
    public string? ZeroCustomText { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether incoming triggers are accepted while the timer is paused.
    /// </summary>
    public bool AllowIncreaseWhilePaused { get; set; }

    /// <summary>
    /// Gets or sets the fallback duration in seconds applied by external trigger API requests when no explicit increase is supplied.
    /// </summary>
    public long DefaultExternalAppIncreaseSeconds { get; set; } = 60;

    /// <summary>
    /// Gets or sets the current playback run status.
    /// </summary>
    public CountdownTimerRunStatus RunStatus { get; set; }

    /// <summary>
    /// Gets or sets the current stream session smart-detection state.
    /// </summary>
    public CountdownTimerSessionState SessionState { get; set; }

    /// <summary>
    /// Gets or sets the remaining duration in seconds at <see cref="StateAnchoredAtUtc"/>.
    /// </summary>
    public long RemainingSecondsAtAnchor { get; set; }

    /// <summary>
    /// Gets or sets the cumulative net increase in seconds applied during the current timer run for cap enforcement.
    /// </summary>
    public long CumulativeNetIncreaseSeconds { get; set; }

    /// <summary>
    /// Gets or sets the UTC timestamp at which <see cref="RemainingSecondsAtAnchor"/> was last anchored.
    /// </summary>
    public DateTimeOffset? StateAnchoredAtUtc { get; set; }

    /// <summary>
    /// Gets or sets the UTC timestamp when the current stream session started for smart pre-stream buffering.
    /// </summary>
    public DateTimeOffset? StreamSessionStartedAtUtc { get; set; }

    /// <summary>
    /// Gets or sets the UTC timestamp when the timer entered the post-stream offline grace window.
    /// </summary>
    public DateTimeOffset? OfflineGraceStartedAtUtc { get; set; }

    /// <summary>
    /// Gets or sets the UTC timestamp when the timer was created.
    /// </summary>
    public DateTimeOffset CreatedAtUtc { get; set; }

    /// <summary>
    /// Gets or sets the UTC timestamp when the timer was last updated.
    /// </summary>
    public DateTimeOffset UpdatedAtUtc { get; set; }

    /// <summary>
    /// Gets the configured per-platform trigger rules for this countdown timer.
    /// </summary>
    public ICollection<WorkspaceCountdownTimerPlatformTrigger> PlatformTriggers { get; } = [];

    /// <summary>
    /// Gets the recorded trigger history log entries for this countdown timer.
    /// </summary>
    public ICollection<WorkspaceCountdownTimerHistoryEntry> HistoryEntries { get; } = [];
}
