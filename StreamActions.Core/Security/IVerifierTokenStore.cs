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

using StreamActions.Core.Entities.Workspaces;

namespace StreamActions.Core.Security;

/// <summary>
/// Persistence contract for <see cref="WorkspaceVerifierToken"/> records.
/// </summary>
public interface IVerifierTokenStore
{
    /// <summary>
    /// Persists a new <see cref="WorkspaceVerifierToken"/> record.
    /// </summary>
    /// <param name="token">The verifier token entity to create.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The persisted <see cref="WorkspaceVerifierToken"/> entity.</returns>
    ValueTask<WorkspaceVerifierToken> CreateAsync(WorkspaceVerifierToken token, CancellationToken cancellationToken = default);

    /// <summary>
    /// Retrieves a verifier token by workspace and token identifier.
    /// </summary>
    /// <param name="workspaceId">The owning workspace identifier.</param>
    /// <param name="tokenId">The verifier token identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The matching <see cref="WorkspaceVerifierToken"/>, or <see langword="null"/> if not found.</returns>
    ValueTask<WorkspaceVerifierToken?> GetByIdAsync(Guid workspaceId, Guid tokenId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Retrieves a verifier token by its lowercase hex-encoded SHA-256 hash.
    /// </summary>
    /// <param name="tokenHashSha256">The lowercase 64-character SHA-256 hex digest.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The matching <see cref="WorkspaceVerifierToken"/>, or <see langword="null"/> if not found.</returns>
    ValueTask<WorkspaceVerifierToken?> GetByHashAsync(string tokenHashSha256, CancellationToken cancellationToken = default);

    /// <summary>
    /// Lists all verifier tokens belonging to <paramref name="workspaceId"/> ordered by creation time descending.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A read-only list of <see cref="WorkspaceVerifierToken"/> records.</returns>
    ValueTask<IReadOnlyList<WorkspaceVerifierToken>> ListByWorkspaceAsync(Guid workspaceId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Updates <see cref="WorkspaceVerifierToken.LastUsedAtUtc"/> for a successfully validated token.
    /// </summary>
    /// <param name="tokenId">The verifier token identifier.</param>
    /// <param name="lastUsedAtUtc">The UTC timestamp when the token was used.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous update operation.</returns>
    ValueTask TouchLastUsedAsync(Guid tokenId, DateTimeOffset lastUsedAtUtc, CancellationToken cancellationToken = default);

    /// <summary>
    /// Revokes and removes a verifier token belonging to <paramref name="workspaceId"/>.
    /// </summary>
    /// <param name="workspaceId">The owning workspace identifier.</param>
    /// <param name="tokenId">The verifier token identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns><see langword="true"/> if the token existed and was revoked; otherwise, <see langword="false"/>.</returns>
    ValueTask<bool> RevokeAsync(Guid workspaceId, Guid tokenId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Replaces the stored SHA-256 hash and expiration timestamp for an existing workspace verifier token and resets <see cref="WorkspaceVerifierToken.LastUsedAtUtc"/>.
    /// </summary>
    /// <param name="workspaceId">The owning workspace identifier.</param>
    /// <param name="tokenId">The verifier token identifier.</param>
    /// <param name="newTokenHashSha256">The new lowercase 64-character SHA-256 hex digest.</param>
    /// <param name="newExpiresAtUtc">The updated optional UTC expiration timestamp.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The updated <see cref="WorkspaceVerifierToken"/>, or <see langword="null"/> if not found.</returns>
    ValueTask<WorkspaceVerifierToken?> RotateAsync(
        Guid workspaceId,
        Guid tokenId,
        string newTokenHashSha256,
        DateTimeOffset? newExpiresAtUtc,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Retrieves a root-scoped personal access token by token identifier.
    /// </summary>
    /// <param name="tokenId">The root token identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The matching root <see cref="WorkspaceVerifierToken"/>, or <see langword="null"/> if not found.</returns>
    ValueTask<WorkspaceVerifierToken?> GetRootByIdAsync(Guid tokenId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Lists all root-scoped personal access tokens ordered by creation time descending.
    /// </summary>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A read-only list of root <see cref="WorkspaceVerifierToken"/> records.</returns>
    ValueTask<IReadOnlyList<WorkspaceVerifierToken>> ListRootTokensAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Revokes and removes a root-scoped personal access token.
    /// </summary>
    /// <param name="tokenId">The root token identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns><see langword="true"/> if the root token existed and was revoked; otherwise, <see langword="false"/>.</returns>
    ValueTask<bool> RevokeRootAsync(Guid tokenId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Replaces the stored SHA-256 hash and expiration timestamp for an existing root-scoped personal access token and resets <see cref="WorkspaceVerifierToken.LastUsedAtUtc"/>.
    /// </summary>
    /// <param name="tokenId">The root token identifier.</param>
    /// <param name="newTokenHashSha256">The new lowercase 64-character SHA-256 hex digest.</param>
    /// <param name="newExpiresAtUtc">The updated optional UTC expiration timestamp.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The updated root <see cref="WorkspaceVerifierToken"/>, or <see langword="null"/> if not found.</returns>
    ValueTask<WorkspaceVerifierToken?> RotateRootAsync(
        Guid tokenId,
        string newTokenHashSha256,
        DateTimeOffset? newExpiresAtUtc,
        CancellationToken cancellationToken = default);
}
