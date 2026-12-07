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

namespace StreamActions.Core.Minigames;

/// <summary>
/// Persistence contract for per-workspace <see cref="WorkspaceMinigameSettings"/>.
/// </summary>
public interface IMinigameSettingsStore
{
    /// <summary>
    /// Retrieves persisted minigame settings for <paramref name="workspaceId"/>, or <see langword="null"/> if not configured.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The detached <see cref="WorkspaceMinigameSettings"/>, or <see langword="null"/>.</returns>
    ValueTask<WorkspaceMinigameSettings?> GetAsync(
        Guid workspaceId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Retrieves persisted minigame settings for <paramref name="workspaceId"/>, or a default settings instance when none is persisted.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The persisted or default <see cref="WorkspaceMinigameSettings"/>.</returns>
    ValueTask<WorkspaceMinigameSettings> GetOrDefaultAsync(
        Guid workspaceId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Inserts or updates <see cref="WorkspaceMinigameSettings"/> for a workspace.
    /// </summary>
    /// <param name="settings">The settings entity to persist.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The persisted detached <see cref="WorkspaceMinigameSettings"/> snapshot.</returns>
    ValueTask<WorkspaceMinigameSettings> UpsertAsync(
        WorkspaceMinigameSettings settings,
        CancellationToken cancellationToken = default);
}

