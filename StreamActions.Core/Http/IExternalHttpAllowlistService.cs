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

using StreamActions.Core.Entities.Configuration;
using System.Diagnostics.CodeAnalysis;

namespace StreamActions.Core.Http;

/// <summary>
/// Manages operator-configured exact private-network HTTP endpoint allowlist entries and runtime matching.
/// </summary>
public interface IExternalHttpAllowlistService
{
    /// <summary>
    /// Retrieves all configured private-endpoint allowlist entries ordered by label and authority.
    /// </summary>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A read-only list of <see cref="ExternalHttpAllowlistEntry"/> records.</returns>
    ValueTask<IReadOnlyList<ExternalHttpAllowlistEntry>> GetAllAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Retrieves a single allowlist entry by its unique identifier.
    /// </summary>
    /// <param name="id">The entry identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The matching <see cref="ExternalHttpAllowlistEntry"/>, or <see langword="null"/> if not found.</returns>
    ValueTask<ExternalHttpAllowlistEntry?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default);

    /// <summary>
    /// Validates, normalizes, and inserts or updates an allowlist entry.
    /// </summary>
    /// <param name="entry">The entry to persist.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The persisted normalized <see cref="ExternalHttpAllowlistEntry"/>.</returns>
    ValueTask<ExternalHttpAllowlistEntry> UpsertAsync(ExternalHttpAllowlistEntry entry, CancellationToken cancellationToken = default);

    /// <summary>
    /// Deletes an allowlist entry by its unique identifier.
    /// </summary>
    /// <param name="id">The entry identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns><see langword="true"/> if an entry was deleted; otherwise, <see langword="false"/>.</returns>
    ValueTask<bool> DeleteAsync(Guid id, CancellationToken cancellationToken = default);

    /// <summary>
    /// Finds an enabled allowlist entry authorized for <paramref name="workspaceId"/> that strictly matches
    /// the target URI's scheme, normalized <c>host:port</c> authority, and canonical path without path traversal.
    /// </summary>
    /// <param name="workspaceId">The requesting workspace identifier.</param>
    /// <param name="targetUri">The parsed target URI.</param>
    /// <param name="rawTargetUri">The unnormalized raw target URI string prior to <see cref="Uri"/> canonicalization.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The matching <see cref="ExternalHttpAllowlistEntry"/>, or <see langword="null"/> if none matches.</returns>
    [SuppressMessage("Design", "CA1054:URI-like parameters should not be strings", Justification = "Raw URI string inspection is required before System.Uri normalizes dot and encoded path segments.")]
    ValueTask<ExternalHttpAllowlistEntry?> FindMatchingEntryAsync(
        Guid workspaceId,
        Uri targetUri,
        string rawTargetUri,
        CancellationToken cancellationToken = default);
}
