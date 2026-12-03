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
/// Provides persistence operations for <see cref="WorkspaceKeyword"/> entities within a workspace.
/// </summary>
public interface IKeywordRepository
{
    /// <summary>
    /// Retrieves all chat keyword triggers configured for a workspace.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A read-only list of <see cref="WorkspaceKeyword"/> entities.</returns>
    ValueTask<IReadOnlyList<WorkspaceKeyword>> GetKeywordsAsync(Guid workspaceId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Retrieves a single chat keyword trigger by identifier within a workspace.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="keywordId">The keyword identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The matching <see cref="WorkspaceKeyword"/>, or <see langword="null"/> if not found.</returns>
    ValueTask<WorkspaceKeyword?> GetByIdAsync(Guid workspaceId, Guid keywordId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Inserts or updates a chat keyword trigger.
    /// </summary>
    /// <param name="keyword">The keyword entity to persist.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The persisted <see cref="WorkspaceKeyword"/> entity.</returns>
    ValueTask<WorkspaceKeyword> UpsertAsync(WorkspaceKeyword keyword, CancellationToken cancellationToken = default);

    /// <summary>
    /// Deletes a chat keyword trigger from a workspace.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="keywordId">The keyword identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous delete operation.</returns>
    ValueTask DeleteAsync(Guid workspaceId, Guid keywordId, CancellationToken cancellationToken = default);
}
