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

namespace StreamActions.Abstractions.Overlays;

/// <summary>
/// Content-addressed blob store for workspace overlay media assets keyed by workspace identifier and lowercase SHA-256 hex digest.
/// </summary>
public interface IMediaBlobStore
{
    /// <summary>
    /// Writes a media blob for <paramref name="workspaceId"/> under <paramref name="sha256"/> if no blob already exists for that digest.
    /// </summary>
    /// <param name="workspaceId">The owning workspace identifier.</param>
    /// <param name="sha256">The lowercase 64-character hexadecimal SHA-256 digest.</param>
    /// <param name="content">The readable media stream to persist.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous write operation.</returns>
    ValueTask WriteIfMissingAsync(
        Guid workspaceId,
        string sha256,
        Stream content,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Opens a read-only stream for an existing content-addressed media blob, or returns <see langword="null"/> when absent.
    /// </summary>
    /// <param name="workspaceId">The owning workspace identifier.</param>
    /// <param name="sha256">The lowercase 64-character hexadecimal SHA-256 digest.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A readable <see cref="Stream"/> when found; otherwise <see langword="null"/>.</returns>
    ValueTask<Stream?> OpenReadAsync(
        Guid workspaceId,
        string sha256,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Checks whether a content-addressed media blob exists for <paramref name="workspaceId"/> and <paramref name="sha256"/>.
    /// </summary>
    /// <param name="workspaceId">The owning workspace identifier.</param>
    /// <param name="sha256">The lowercase 64-character hexadecimal SHA-256 digest.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns><see langword="true"/> when the blob exists; otherwise <see langword="false"/>.</returns>
    ValueTask<bool> ExistsAsync(
        Guid workspaceId,
        string sha256,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Deletes the physical blob for <paramref name="workspaceId"/> and <paramref name="sha256"/> when no longer referenced.
    /// </summary>
    /// <param name="workspaceId">The owning workspace identifier.</param>
    /// <param name="sha256">The lowercase 64-character hexadecimal SHA-256 digest.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns><see langword="true"/> if a blob was deleted; otherwise <see langword="false"/>.</returns>
    ValueTask<bool> DeleteIfUnusedAsync(
        Guid workspaceId,
        string sha256,
        CancellationToken cancellationToken = default);
}
