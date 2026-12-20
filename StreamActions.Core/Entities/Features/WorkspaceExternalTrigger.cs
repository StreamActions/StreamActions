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
using StreamActions.Core.Triggers;

namespace StreamActions.Core.Entities.Features;

/// <summary>
/// Represents a saved external HTTP API trigger definition scoped to a <see cref="Workspace"/>.
/// </summary>
public sealed class WorkspaceExternalTrigger
{
    /// <summary>
    /// Gets or sets the unique external trigger identifier.
    /// </summary>
    public Guid Id { get; set; }

    /// <summary>
    /// Gets or sets the parent <see cref="Workspace"/> identifier.
    /// </summary>
    public Guid WorkspaceId { get; set; }

    /// <summary>
    /// Gets or sets the human-readable trigger display name (max 128 characters).
    /// </summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the normalized lowercase trigger slug unique per <see cref="WorkspaceId"/> (max 128 characters).
    /// </summary>
    public string TriggerSlug { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the target action domain invoked when this trigger is fired.
    /// </summary>
    public ExternalTriggerActionType ActionType { get; set; }

    /// <summary>
    /// Gets or sets the serialized JSON configuration payload for <see cref="ActionType"/>.
    /// </summary>
    public string ConfigJson { get; set; } = "{}";

    /// <summary>
    /// Gets or sets a value indicating whether this external trigger is enabled.
    /// </summary>
    public bool IsEnabled { get; set; } = true;

    /// <summary>
    /// Gets or sets the UTC timestamp when this trigger was created.
    /// </summary>
    public DateTimeOffset CreatedAtUtc { get; set; }

    /// <summary>
    /// Gets or sets the UTC timestamp when this trigger was last updated.
    /// </summary>
    public DateTimeOffset UpdatedAtUtc { get; set; }
}
