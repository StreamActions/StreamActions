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

namespace StreamActions.Core.Obs;

/// <summary>
/// Persists per-workspace OBS WebSocket v5 connection settings with Data Protection encrypted passwords.
/// </summary>
public interface IObsConnectionStore
{
    /// <summary>
    /// Retrieves the OBS WebSocket connection configuration for <paramref name="workspaceId"/>, if configured.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The persisted <see cref="WorkspaceObsConnection"/>, or <see langword="null"/> if not configured.</returns>
    ValueTask<WorkspaceObsConnection?> GetByWorkspaceAsync(
        Guid workspaceId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Retrieves all enabled OBS WebSocket connection configurations across workspaces.
    /// </summary>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A read-only list of enabled <see cref="WorkspaceObsConnection"/> records.</returns>
    ValueTask<IReadOnlyList<WorkspaceObsConnection>> GetAllEnabledAsync(
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Decrypts and returns the stored OBS WebSocket password for <paramref name="workspaceId"/>, if configured.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The plaintext password, or <see langword="null"/> if no password is stored or decryption failed.</returns>
    ValueTask<string?> GetDecryptedPasswordAsync(
        Guid workspaceId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Creates or updates the OBS WebSocket connection configuration for a workspace.
    /// </summary>
    /// <param name="connection">The connection settings to persist.</param>
    /// <param name="plaintextPassword">Optional new plaintext password to encrypt with Data Protection; <see langword="null"/> preserves the existing password unless <paramref name="clearPassword"/> is <see langword="true"/>.</param>
    /// <param name="clearPassword">When <see langword="true"/>, removes any stored encrypted password.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The persisted <see cref="WorkspaceObsConnection"/> record.</returns>
    ValueTask<WorkspaceObsConnection> UpsertAsync(
        WorkspaceObsConnection connection,
        string? plaintextPassword = null,
        bool clearPassword = false,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Deletes the OBS WebSocket connection configuration for <paramref name="workspaceId"/>.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns><see langword="true"/> if a record existed and was deleted; otherwise, <see langword="false"/>.</returns>
    ValueTask<bool> DeleteByWorkspaceAsync(
        Guid workspaceId,
        CancellationToken cancellationToken = default);
}
