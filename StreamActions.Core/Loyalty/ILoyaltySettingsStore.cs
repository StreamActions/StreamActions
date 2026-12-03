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

namespace StreamActions.Core.Loyalty;

/// <summary>
/// Provides persistence operations for per-workspace <see cref="WorkspaceLoyaltySettings"/>.
/// </summary>
public interface ILoyaltySettingsStore
{
    /// <summary>
    /// Retrieves persisted loyalty settings for a workspace, if configured.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The persisted <see cref="WorkspaceLoyaltySettings"/>, or <see langword="null"/> if not configured.</returns>
    ValueTask<WorkspaceLoyaltySettings?> GetAsync(
        Guid workspaceId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Retrieves persisted loyalty settings for a workspace, or an in-memory default instance when none are persisted.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The persisted or default <see cref="WorkspaceLoyaltySettings"/>.</returns>
    ValueTask<WorkspaceLoyaltySettings> GetOrDefaultAsync(
        Guid workspaceId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Retrieves the identifiers of all workspaces that have loyalty enabled.
    /// </summary>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A read-only list of enabled workspace identifiers.</returns>
    ValueTask<IReadOnlyList<Guid>> GetAllEnabledWorkspaceIdsAsync(
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Creates or updates loyalty settings for a workspace.
    /// </summary>
    /// <param name="settings">The loyalty settings entity to persist.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The persisted <see cref="WorkspaceLoyaltySettings"/>.</returns>
    ValueTask<WorkspaceLoyaltySettings> UpsertAsync(
        WorkspaceLoyaltySettings settings,
        CancellationToken cancellationToken = default);
}
