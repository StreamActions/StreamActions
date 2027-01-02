/*
 * This file is part of StreamActions.
 * Copyright © 2019-2027 StreamActions Team (streamactions.github.io)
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

namespace StreamActions.Core.Security;

/// <summary>
/// Manages issuance, rotation, revocation, policy evaluation, and constant-time validation of scoped workspace verifier tokens.
/// </summary>
public interface IVerifierTokenService
{
    /// <summary>
    /// Generates and persists a new scoped verifier token under the effective instance and workspace expiry policy.
    /// </summary>
    /// <param name="request">The token creation parameters.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="VerifierTokenCreationResult"/> containing the non-secret summary and one-time raw token.</returns>
    ValueTask<VerifierTokenCreationResult> CreateTokenAsync(
        CreateVerifierTokenRequest request,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Lists non-secret summaries for all verifier tokens belonging to <paramref name="workspaceId"/>.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A read-only list of <see cref="VerifierTokenSummary"/> items.</returns>
    ValueTask<IReadOnlyList<VerifierTokenSummary>> ListTokensAsync(
        Guid workspaceId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Revokes a verifier token belonging to <paramref name="workspaceId"/>.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="tokenId">The verifier token identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns><see langword="true"/> if the token was found and revoked; otherwise, <see langword="false"/>.</returns>
    ValueTask<bool> RevokeTokenAsync(
        Guid workspaceId,
        Guid tokenId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Rotates an existing verifier token secret, invalidating the prior secret and honoring effective expiry policy.
    /// </summary>
    /// <param name="request">The token rotation parameters.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="VerifierTokenCreationResult"/> containing the updated summary and new one-time raw token.</returns>
    ValueTask<VerifierTokenCreationResult> RotateTokenAsync(
        RotateVerifierTokenRequest request,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Validates a raw verifier token for a workspace, required scope, and optional overlay identifier using fixed-time hash comparison.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="rawToken">The candidate raw token presented by the caller.</param>
    /// <param name="requiredScope">The scope required for the requested operation.</param>
    /// <param name="requestedOverlayId">The optional overlay identifier targeted by the request.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="VerifierTokenValidationResult"/> describing whether access is granted or the specific failure reason.</returns>
    ValueTask<VerifierTokenValidationResult> ValidateTokenAsync(
        Guid workspaceId,
        string? rawToken,
        string requiredScope,
        Guid? requestedOverlayId = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Computes the effective verifier token expiration policy for <paramref name="workspaceId"/> by combining root instance settings and workspace settings.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The computed <see cref="EffectiveVerifierTokenPolicy"/>.</returns>
    ValueTask<EffectiveVerifierTokenPolicy> GetEffectivePolicyAsync(
        Guid workspaceId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Generates and persists a new root-scoped personal access token under the instance expiry policy.
    /// </summary>
    /// <param name="request">The root token creation parameters.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="RootVerifierTokenCreationResult"/> containing the non-secret summary and one-time raw token.</returns>
    ValueTask<RootVerifierTokenCreationResult> CreateRootTokenAsync(
        CreateRootVerifierTokenRequest request,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Lists non-secret summaries for all root-scoped personal access tokens.
    /// </summary>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A read-only list of <see cref="RootVerifierTokenSummary"/> items.</returns>
    ValueTask<IReadOnlyList<RootVerifierTokenSummary>> ListRootTokensAsync(
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Revokes a root-scoped personal access token.
    /// </summary>
    /// <param name="tokenId">The root token identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns><see langword="true"/> if the root token was found and revoked; otherwise, <see langword="false"/>.</returns>
    ValueTask<bool> RevokeRootTokenAsync(
        Guid tokenId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Rotates an existing root-scoped personal access token secret, invalidating the prior secret and honoring instance expiry policy.
    /// </summary>
    /// <param name="request">The root token rotation parameters.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="RootVerifierTokenCreationResult"/> containing the updated summary and new one-time raw token.</returns>
    ValueTask<RootVerifierTokenCreationResult> RotateRootTokenAsync(
        RotateRootVerifierTokenRequest request,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Validates a raw root personal access token against a required root-only scope using fixed-time hash comparison.
    /// </summary>
    /// <param name="rawToken">The candidate raw token presented by the caller.</param>
    /// <param name="requiredScope">The root scope required for the requested operation.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="RootVerifierTokenValidationResult"/> describing whether access is granted or the specific failure reason.</returns>
    ValueTask<RootVerifierTokenValidationResult> ValidateRootTokenAsync(
        string? rawToken,
        string requiredScope,
        CancellationToken cancellationToken = default);
}
