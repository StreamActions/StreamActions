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

namespace StreamActions.Abstractions.Plugins;

/// <summary>
/// Determines shard ownership and routing for workspaces in a multi-node StreamActions deployment.
/// </summary>
public interface IWorkspaceShardRouter
{
    /// <summary>
    /// Determines whether the specified workspace is owned by the current host node.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <returns><see langword="true"/> if this node owns <paramref name="workspaceId"/>; otherwise, <see langword="false"/>.</returns>
    bool IsWorkspaceOwnedByCurrentNode(Guid workspaceId);

    /// <summary>
    /// Computes the zero-based shard index assigned to the specified workspace.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <returns>The assigned shard index.</returns>
    int GetShardForWorkspace(Guid workspaceId);
}

