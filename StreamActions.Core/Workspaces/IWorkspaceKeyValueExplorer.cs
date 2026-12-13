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

namespace StreamActions.Core.Workspaces;

/// <summary>
/// Represents a single entry in the workspace key-value datastore.
/// </summary>
/// <param name="TableName">The normalized logical table name.</param>
/// <param name="Section">The normalized section name.</param>
/// <param name="Variable">The normalized variable key name.</param>
/// <param name="Value">The stored string value.</param>
public sealed record WorkspaceKeyValueItem(
    string TableName,
    string Section,
    string Variable,
    string Value);

/// <summary>
/// Provides read-only enumeration of workspace key-value datastore entries across tables and sections.
/// </summary>
public interface IWorkspaceKeyValueExplorer
{
    /// <summary>
    /// Lists all key-value entries belonging to a workspace, optionally filtered to a single logical table.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="tableName">Optional logical table name filter.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>An ordered read-only list of <see cref="WorkspaceKeyValueItem"/> records.</returns>
    ValueTask<IReadOnlyList<WorkspaceKeyValueItem>> ListEntriesAsync(
        Guid workspaceId,
        string? tableName = null,
        CancellationToken cancellationToken = default);
}
