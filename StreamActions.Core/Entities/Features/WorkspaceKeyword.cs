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

namespace StreamActions.Core.Entities.Features;

/// <summary>
/// Represents a configured chat keyword trigger and action routine within a <see cref="Workspace"/>.
/// </summary>
public sealed class WorkspaceKeyword
{
    /// <summary>
    /// Gets or sets the unique keyword identifier.
    /// </summary>
    public Guid Id { get; set; }

    /// <summary>
    /// Gets or sets the parent <see cref="Workspace"/> identifier.
    /// </summary>
    public Guid WorkspaceId { get; set; }

    /// <summary>
    /// Gets or sets the unique keyword name within the workspace.
    /// </summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the substring or regular expression pattern matched against inbound chat messages.
    /// </summary>
    public string Pattern { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets a value indicating whether <see cref="Pattern"/> is evaluated as a regular expression.
    /// </summary>
    public bool IsRegex { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether pattern matching is case-sensitive.
    /// </summary>
    public bool IsCaseSensitive { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether <c>@username</c> mention tokens are removed before matching the pattern.
    /// </summary>
    public bool IgnoreUserMentions { get; set; } = true;

    /// <summary>
    /// Gets or sets the optional game or category restriction required for this keyword trigger to fire.
    /// </summary>
    public string? GameRestriction { get; set; }

    /// <summary>
    /// Gets or sets the optional permission key required for the chat sender to trigger this keyword.
    /// </summary>
    public string? RequiredPermissionKey { get; set; }

    /// <summary>
    /// Gets or sets the global cooldown in seconds between keyword triggers.
    /// </summary>
    public int GlobalCooldownSeconds { get; set; }

    /// <summary>
    /// Gets or sets the per-user cooldown in seconds between keyword triggers.
    /// </summary>
    public int UserCooldownSeconds { get; set; }

    /// <summary>
    /// Gets or sets the stream status requirement for keyword execution.
    /// </summary>
    public StreamStatusRequirement StreamStatusRequirement { get; set; }

    /// <summary>
    /// Gets or sets the serialized JSON action routine executed when the keyword matches.
    /// </summary>
    public string RoutineJson { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets a value indicating whether the keyword trigger is enabled.
    /// </summary>
    public bool IsEnabled { get; set; } = true;

    /// <summary>
    /// Gets or sets the UTC timestamp when the keyword was created.
    /// </summary>
    public DateTimeOffset CreatedAtUtc { get; set; }

    /// <summary>
    /// Gets or sets the UTC timestamp when the keyword was last updated.
    /// </summary>
    public DateTimeOffset UpdatedAtUtc { get; set; }
}
