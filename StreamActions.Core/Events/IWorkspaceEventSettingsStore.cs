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

using StreamActions.Core.Entities.Features;

namespace StreamActions.Core.Events;

/// <summary>
/// Provides persistence operations for <see cref="WorkspaceEventSettings"/>.
/// </summary>
public interface IWorkspaceEventSettingsStore
{
    /// <summary>
    /// Retrieves the effective event pipeline settings for <paramref name="workspaceId"/>, returning default settings when none are persisted yet.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The workspace's <see cref="WorkspaceEventSettings"/>.</returns>
    ValueTask<WorkspaceEventSettings> GetAsync(Guid workspaceId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Inserts or updates the event pipeline settings for a workspace.
    /// </summary>
    /// <param name="settings">The settings entity to persist.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The persisted <see cref="WorkspaceEventSettings"/> entity.</returns>
    ValueTask<WorkspaceEventSettings> UpsertAsync(WorkspaceEventSettings settings, CancellationToken cancellationToken = default);
}
