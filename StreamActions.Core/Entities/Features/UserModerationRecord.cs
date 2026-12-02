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
using StreamActions.Core.Moderation;

namespace StreamActions.Core.Entities.Features;

/// <summary>
/// Tracks per-user moderation strike counts and offense history for a specific <see cref="ModerationFilterCategory"/> within a <see cref="Workspace"/>.
/// </summary>
public sealed class UserModerationRecord
{
    /// <summary>
    /// Gets or sets the unique moderation record identifier.
    /// </summary>
    public Guid Id { get; set; }

    /// <summary>
    /// Gets or sets the parent <see cref="Workspace"/> identifier.
    /// </summary>
    public Guid WorkspaceId { get; set; }

    /// <summary>
    /// Gets or sets the normalized platform identifier (for example, <c>twitch</c>).
    /// </summary>
    public string PlatformId { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the normalized platform-specific user identifier.
    /// </summary>
    public string PlatformUserId { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the user's most recently observed username.
    /// </summary>
    public string Username { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the moderation filter category this strike record tracks.
    /// </summary>
    public ModerationFilterCategory FilterCategory { get; set; }

    /// <summary>
    /// Gets or sets the active strike count for escalating punishment evaluation.
    /// </summary>
    public int StrikeCount { get; set; }

    /// <summary>
    /// Gets or sets the UTC timestamp of the user's most recent recorded offense in this category.
    /// </summary>
    public DateTimeOffset? LastOffenseAtUtc { get; set; }

    /// <summary>
    /// Gets or sets the most recent moderation action applied to this user in this category.
    /// </summary>
    public ModerationActionType LastActionType { get; set; }

    /// <summary>
    /// Gets or sets the optional identifier of the last <see cref="ModerationFilterRule"/> that matched this user.
    /// </summary>
    public Guid? LastMatchedRuleId { get; set; }

    /// <summary>
    /// Gets or sets the UTC timestamp when this record was last updated.
    /// </summary>
    public DateTimeOffset UpdatedAtUtc { get; set; }
}
