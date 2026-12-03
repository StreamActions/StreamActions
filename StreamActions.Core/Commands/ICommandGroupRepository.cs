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

namespace StreamActions.Core.Commands;

/// <summary>
/// Provides persistence operations for <see cref="WorkspaceCommandGroup"/> entities within a workspace.
/// </summary>
public interface ICommandGroupRepository
{
    /// <summary>
    /// Retrieves all command groups configured for a workspace ordered by <see cref="WorkspaceCommandGroup.SortOrder"/> and name.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A read-only list of <see cref="WorkspaceCommandGroup"/> entities.</returns>
    ValueTask<IReadOnlyList<WorkspaceCommandGroup>> GetGroupsAsync(Guid workspaceId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Retrieves a single command group by identifier within a workspace.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="groupId">The command group identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The matching <see cref="WorkspaceCommandGroup"/>, or <see langword="null"/> if not found.</returns>
    ValueTask<WorkspaceCommandGroup?> GetByIdAsync(Guid workspaceId, Guid groupId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Inserts or updates a command group.
    /// </summary>
    /// <param name="group">The command group entity to persist.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The persisted <see cref="WorkspaceCommandGroup"/> entity.</returns>
    ValueTask<WorkspaceCommandGroup> UpsertAsync(WorkspaceCommandGroup group, CancellationToken cancellationToken = default);

    /// <summary>
    /// Deletes a command group from a workspace, ungrouping any attached commands.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="groupId">The command group identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous delete operation.</returns>
    ValueTask DeleteAsync(Guid workspaceId, Guid groupId, CancellationToken cancellationToken = default);
}
