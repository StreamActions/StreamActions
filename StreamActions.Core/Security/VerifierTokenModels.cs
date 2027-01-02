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

namespace StreamActions.Core.Security;

/// <summary>
/// Represents the outcome status when validating a workspace verifier token.
/// </summary>
public enum VerifierTokenValidationStatus
{
    /// <summary>
    /// The verifier token is present, authentic, unexpired, and authorized for the requested workspace, scope, and overlay.
    /// </summary>
    Valid = 0,

    /// <summary>
    /// The verifier token is missing, malformed, revoked, unknown, or belongs to a different workspace.
    /// </summary>
    MissingOrInvalid = 1,

    /// <summary>
    /// The verifier token matched a stored hash but has passed its expiration timestamp.
    /// </summary>
    Expired = 2,

    /// <summary>
    /// The verifier token is valid and unexpired, but lacks the required scope for the operation.
    /// </summary>
    InsufficientScope = 3,

    /// <summary>
    /// The verifier token is bound to a specific overlay identifier that does not match the requested overlay.
    /// </summary>
    OverlayMismatch = 4,
}

/// <summary>
/// Represents the effective verifier token expiration policy computed from instance-wide and workspace-level settings.
/// </summary>
/// <param name="EffectiveRequireExpiry">Whether expiration is required for tokens created or rotated in the workspace.</param>
/// <param name="EffectiveMaxLifetimeDays">The effective maximum lifetime cap in days, or <see langword="null"/> when uncapped.</param>
/// <param name="RootRequireExpiry">Whether expiration is enforced by root instance settings.</param>
/// <param name="WorkspaceRequireExpiry">Whether expiration is required by the workspace setting.</param>
/// <param name="RootMaxLifetimeDays">The maximum lifetime cap in days configured at the root instance level, if any.</param>
/// <param name="WorkspaceMaxLifetimeDays">The maximum lifetime cap in days configured at the workspace level, if any.</param>
public sealed record EffectiveVerifierTokenPolicy(
    bool EffectiveRequireExpiry,
    int? EffectiveMaxLifetimeDays,
    bool RootRequireExpiry,
    bool WorkspaceRequireExpiry,
    int? RootMaxLifetimeDays,
    int? WorkspaceMaxLifetimeDays);

/// <summary>
/// Non-secret summary metadata for a persisted workspace verifier token.
/// </summary>
/// <param name="Id">The unique verifier token identifier.</param>
/// <param name="WorkspaceId">The owning workspace identifier.</param>
/// <param name="Name">The human-readable token name.</param>
/// <param name="Scopes">The granted scope strings.</param>
/// <param name="OverlayId">The optional bound overlay identifier.</param>
/// <param name="ExpiresAtUtc">The optional UTC expiration timestamp.</param>
/// <param name="CreatedAtUtc">The UTC creation timestamp.</param>
/// <param name="LastUsedAtUtc">The optional UTC timestamp when the token was last validated.</param>
/// <param name="IsExpired">Whether the token is expired as of evaluation time.</param>
public sealed record VerifierTokenSummary(
    Guid Id,
    Guid WorkspaceId,
    string Name,
    IReadOnlyList<string> Scopes,
    Guid? OverlayId,
    DateTimeOffset? ExpiresAtUtc,
    DateTimeOffset CreatedAtUtc,
    DateTimeOffset? LastUsedAtUtc,
    bool IsExpired);

/// <summary>
/// Result of creating or rotating a workspace verifier token, containing the one-time raw secret token.
/// </summary>
/// <param name="Token">Non-secret token summary metadata.</param>
/// <param name="RawToken">The one-time raw verifier token secret. Never persisted or returned again.</param>
public sealed record VerifierTokenCreationResult(
    VerifierTokenSummary Token,
    string RawToken);

/// <summary>
/// Result of validating a candidate raw verifier token against a workspace, required scope, and optional overlay identifier.
/// </summary>
/// <param name="Status">The validation outcome status.</param>
/// <param name="Token">Non-secret token summary metadata when <paramref name="Status"/> is <see cref="VerifierTokenValidationStatus.Valid"/>.</param>
/// <param name="ErrorMessage">An optional descriptive failure reason when validation fails.</param>
public sealed record VerifierTokenValidationResult(
    VerifierTokenValidationStatus Status,
    VerifierTokenSummary? Token = null,
    string? ErrorMessage = null)
{
    /// <summary>
    /// Gets a value indicating whether validation succeeded.
    /// </summary>
    public bool IsValid => this.Status == VerifierTokenValidationStatus.Valid;
}

/// <summary>
/// Request parameters for creating a new workspace verifier token.
/// </summary>
/// <param name="WorkspaceId">The owning workspace identifier.</param>
/// <param name="Name">The human-readable token name.</param>
/// <param name="Scopes">The non-empty collection of valid verifier token scopes.</param>
/// <param name="OverlayId">An optional overlay identifier restricting <c>overlay:view</c> access.</param>
/// <param name="ExpiresAtUtc">An optional UTC expiration timestamp.</param>
public sealed record CreateVerifierTokenRequest(
    Guid WorkspaceId,
    string Name,
    IReadOnlyCollection<string> Scopes,
    Guid? OverlayId = null,
    DateTimeOffset? ExpiresAtUtc = null);

/// <summary>
/// Request parameters for rotating an existing workspace verifier token secret.
/// </summary>
/// <param name="WorkspaceId">The owning workspace identifier.</param>
/// <param name="TokenId">The identifier of the token to rotate.</param>
/// <param name="ExpiresAtUtc">An optional updated UTC expiration timestamp; when <see langword="null"/> and <paramref name="ClearExpiry"/> is <see langword="false"/>, preserves the existing expiration.</param>
/// <param name="ClearExpiry">Whether to clear the existing expiration timestamp when allowed by effective policy.</param>
public sealed record RotateVerifierTokenRequest(
    Guid WorkspaceId,
    Guid TokenId,
    DateTimeOffset? ExpiresAtUtc = null,
    bool ClearExpiry = false);

/// <summary>
/// Non-secret summary metadata for a persisted root-scoped personal access token.
/// </summary>
/// <param name="Id">The unique token identifier.</param>
/// <param name="Name">The human-readable token name.</param>
/// <param name="Scopes">The granted root-only scope strings.</param>
/// <param name="CreatedByUserId">The optional identifier of the root operator who issued the token.</param>
/// <param name="ExpiresAtUtc">The optional UTC expiration timestamp.</param>
/// <param name="CreatedAtUtc">The UTC creation timestamp.</param>
/// <param name="LastUsedAtUtc">The optional UTC timestamp when the token was last validated.</param>
/// <param name="IsExpired">Whether the token is expired as of evaluation time.</param>
public sealed record RootVerifierTokenSummary(
    Guid Id,
    string Name,
    IReadOnlyList<string> Scopes,
    Guid? CreatedByUserId,
    DateTimeOffset? ExpiresAtUtc,
    DateTimeOffset CreatedAtUtc,
    DateTimeOffset? LastUsedAtUtc,
    bool IsExpired);

/// <summary>
/// Result of creating or rotating a root-scoped personal access token, containing the one-time raw secret token.
/// </summary>
/// <param name="Token">Non-secret root token summary metadata.</param>
/// <param name="RawToken">The one-time raw root personal access token secret. Never persisted or returned again.</param>
public sealed record RootVerifierTokenCreationResult(
    RootVerifierTokenSummary Token,
    string RawToken);

/// <summary>
/// Result of validating a candidate raw root personal access token against a required root scope.
/// </summary>
/// <param name="Status">The validation outcome status.</param>
/// <param name="Token">Non-secret root token summary metadata when <paramref name="Status"/> is <see cref="VerifierTokenValidationStatus.Valid"/>.</param>
/// <param name="ErrorMessage">An optional descriptive failure reason when validation fails.</param>
public sealed record RootVerifierTokenValidationResult(
    VerifierTokenValidationStatus Status,
    RootVerifierTokenSummary? Token = null,
    string? ErrorMessage = null)
{
    /// <summary>
    /// Gets a value indicating whether validation succeeded.
    /// </summary>
    public bool IsValid => this.Status == VerifierTokenValidationStatus.Valid;
}

/// <summary>
/// Request parameters for creating a new root-scoped personal access token.
/// </summary>
/// <param name="Name">The human-readable token name.</param>
/// <param name="Scopes">The non-empty collection of valid root-only verifier token scopes.</param>
/// <param name="CreatedByUserId">The optional identifier of the root operator creating the token.</param>
/// <param name="ExpiresAtUtc">An optional UTC expiration timestamp.</param>
public sealed record CreateRootVerifierTokenRequest(
    string Name,
    IReadOnlyCollection<string> Scopes,
    Guid? CreatedByUserId = null,
    DateTimeOffset? ExpiresAtUtc = null);

/// <summary>
/// Request parameters for rotating an existing root-scoped personal access token secret.
/// </summary>
/// <param name="TokenId">The identifier of the root token to rotate.</param>
/// <param name="ExpiresAtUtc">An optional updated UTC expiration timestamp; when <see langword="null"/> and <paramref name="ClearExpiry"/> is <see langword="false"/>, preserves the existing expiration.</param>
/// <param name="ClearExpiry">Whether to clear the existing expiration timestamp when allowed by instance policy.</param>
public sealed record RotateRootVerifierTokenRequest(
    Guid TokenId,
    DateTimeOffset? ExpiresAtUtc = null,
    bool ClearExpiry = false);
