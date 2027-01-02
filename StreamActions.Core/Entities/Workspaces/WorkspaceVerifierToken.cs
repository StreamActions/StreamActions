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

namespace StreamActions.Core.Entities.Workspaces;

/// <summary>
/// Distinguishes workspace-scoped verifier tokens from root-scoped personal access tokens.
/// </summary>
public enum VerifierTokenOwnerScope
{
    /// <summary>
    /// Scoped to a single <see cref="Workspace"/> (requires non-null <see cref="WorkspaceVerifierToken.WorkspaceId"/> and <c>sa_vt_</c> prefix).
    /// </summary>
    Workspace = 0,

    /// <summary>
    /// Scoped to root instance-level operations (requires <see langword="null"/> <see cref="WorkspaceVerifierToken.WorkspaceId"/> and <c>sa_rt_</c> prefix).
    /// </summary>
    Root = 1,
}

/// <summary>
/// Represents a hashed verifier token for browser-source overlays, workspace external integrations, or root-level instance operations.
/// </summary>
public sealed class WorkspaceVerifierToken
{
    /// <summary>
    /// Gets or sets the unique verifier token record identifier.
    /// </summary>
    public Guid Id { get; set; }

    /// <summary>
    /// Gets or sets the token ownership domain (<see cref="VerifierTokenOwnerScope.Workspace"/> or <see cref="VerifierTokenOwnerScope.Root"/>).
    /// </summary>
    public VerifierTokenOwnerScope ScopeLevel { get; set; } = VerifierTokenOwnerScope.Workspace;

    /// <summary>
    /// Gets or sets the parent <see cref="Workspace"/> identifier for workspace-scoped tokens, or <see langword="null"/> for root-scoped tokens.
    /// </summary>
    public Guid? WorkspaceId { get; set; }

    /// <summary>
    /// Gets or sets the optional panel user identifier of the operator who issued this token.
    /// </summary>
    public Guid? CreatedByUserId { get; set; }

    /// <summary>
    /// Gets or sets the human-readable token name.
    /// </summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the hex-encoded SHA-256 hash of the raw verifier token.
    /// </summary>
    public string TokenHashSha256 { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the serialized JSON array of granted scopes.
    /// </summary>
    public string ScopesJson { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the optional overlay identifier restricting this token to a single browser-source overlay.
    /// </summary>
    public Guid? OverlayId { get; set; }

    /// <summary>
    /// Gets or sets the optional UTC expiration timestamp.
    /// </summary>
    public DateTimeOffset? ExpiresAtUtc { get; set; }

    /// <summary>
    /// Gets or sets the UTC timestamp when the verifier token was created.
    /// </summary>
    public DateTimeOffset CreatedAtUtc { get; set; }

    /// <summary>
    /// Gets or sets the optional UTC timestamp when the verifier token was last validated.
    /// </summary>
    public DateTimeOffset? LastUsedAtUtc { get; set; }
}
