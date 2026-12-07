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
/// Represents per-<see cref="Workspace"/> concurrency limits and settings for interactive engagement features
/// (queues, polls, and raffles).
/// </summary>
public sealed class WorkspaceEngagementSettings
{
    /// <summary>
    /// Gets or sets the unique engagement settings record identifier.
    /// </summary>
    public Guid Id { get; set; }

    /// <summary>
    /// Gets or sets the parent <see cref="Workspace"/> identifier.
    /// </summary>
    public Guid WorkspaceId { get; set; }

    /// <summary>
    /// Gets or sets the maximum number of concurrently active (<c>Open</c> or <c>Locked</c>) queues allowed in the workspace.
    /// </summary>
    public int MaxActiveQueues { get; set; } = 5;

    /// <summary>
    /// Gets or sets the maximum number of concurrently active (<c>Open</c> or <c>Locked</c>) polls allowed in the workspace.
    /// </summary>
    public int MaxActivePolls { get; set; } = 5;

    /// <summary>
    /// Gets or sets the maximum number of concurrently active (<c>Open</c> or <c>Locked</c>) raffles allowed in the workspace.
    /// </summary>
    public int MaxActiveRaffles { get; set; } = 5;

    /// <summary>
    /// Gets or sets the next monotonically increasing quote number to assign in the workspace.
    /// </summary>
    public int NextQuoteNumber { get; set; } = 1;

    /// <summary>
    /// Gets or sets the UTC timestamp when the settings were last updated.
    /// </summary>
    public DateTimeOffset UpdatedAtUtc { get; set; }
}
