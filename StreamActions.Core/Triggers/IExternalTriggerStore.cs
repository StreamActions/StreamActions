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

namespace StreamActions.Core.Triggers;

/// <summary>
/// Persists workspace-scoped <see cref="WorkspaceExternalTrigger"/> definitions.
/// </summary>
public interface IExternalTriggerStore
{
    /// <summary>
    /// Retrieves a saved external trigger by <paramref name="triggerId"/> within <paramref name="workspaceId"/>.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="triggerId">The external trigger identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The matching <see cref="WorkspaceExternalTrigger"/>, or <see langword="null"/> if not found.</returns>
    ValueTask<WorkspaceExternalTrigger?> GetByIdAsync(
        Guid workspaceId,
        Guid triggerId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Retrieves a saved external trigger by normalized <paramref name="triggerSlug"/> within <paramref name="workspaceId"/>.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="triggerSlug">The external trigger slug.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The matching <see cref="WorkspaceExternalTrigger"/>, or <see langword="null"/> if not found.</returns>
    ValueTask<WorkspaceExternalTrigger?> GetBySlugAsync(
        Guid workspaceId,
        string triggerSlug,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Lists all external triggers configured for <paramref name="workspaceId"/>.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A read-only list of <see cref="WorkspaceExternalTrigger"/> records.</returns>
    ValueTask<IReadOnlyList<WorkspaceExternalTrigger>> ListByWorkspaceAsync(
        Guid workspaceId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Creates or updates an external trigger definition.
    /// </summary>
    /// <param name="trigger">The external trigger entity to persist.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The persisted <see cref="WorkspaceExternalTrigger"/> entity.</returns>
    ValueTask<WorkspaceExternalTrigger> UpsertAsync(
        WorkspaceExternalTrigger trigger,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Deletes an external trigger definition by <paramref name="triggerId"/> within <paramref name="workspaceId"/>.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="triggerId">The external trigger identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns><see langword="true"/> if the trigger existed and was deleted; otherwise, <see langword="false"/>.</returns>
    ValueTask<bool> DeleteAsync(
        Guid workspaceId,
        Guid triggerId,
        CancellationToken cancellationToken = default);
}
