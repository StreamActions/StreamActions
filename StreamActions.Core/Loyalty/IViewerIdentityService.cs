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
using StreamActions.Core.Workspaces;

namespace StreamActions.Core.Loyalty;

/// <summary>
/// Manages cross-platform viewer identity linking, disconnection, cooldown/active-engagement guards, and profile resolution.
/// </summary>
public interface IViewerIdentityService
{
    /// <summary>
    /// Links an alternate platform identity onto a canonical <see cref="WorkspaceViewerProfile"/>,
    /// enforcing link cooldowns, active-engagement guards, and orphaned standalone profile cleanup without duplicating balances.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="targetProfileId">The canonical target viewer profile identifier.</param>
    /// <param name="platformId">The platform identifier.</param>
    /// <param name="platformUserId">The immutable platform-specific user identifier.</param>
    /// <param name="login">Optional login handle.</param>
    /// <param name="displayName">Optional display name.</param>
    /// <param name="actorUserId">Optional panel user identifier of the actor performing the link.</param>
    /// <param name="actorDisplayName">Optional display name of the actor performing the link.</param>
    /// <param name="auditSource">The origin source recorded in the audit log.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ViewerIdentityLinkResult"/> describing the outcome.</returns>
    ValueTask<ViewerIdentityLinkResult> ConnectIdentityAsync(
        Guid workspaceId,
        Guid targetProfileId,
        string platformId,
        string platformUserId,
        string? login = null,
        string? displayName = null,
        Guid? actorUserId = null,
        string? actorDisplayName = null,
        AuditSource auditSource = AuditSource.WebUI,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Disconnects a linked platform identity onto a fresh zero-balance <see cref="WorkspaceViewerProfile"/>,
    /// enforcing the last-identity guard, active-engagement guard, and link cooldown while retaining all balances and history on the canonical profile.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="viewerProfileId">The canonical viewer profile identifier.</param>
    /// <param name="platformId">The platform identifier.</param>
    /// <param name="platformUserId">The immutable platform-specific user identifier.</param>
    /// <param name="actorUserId">Optional panel user identifier of the actor performing the unlink.</param>
    /// <param name="actorDisplayName">Optional display name of the actor performing the unlink.</param>
    /// <param name="auditSource">The origin source recorded in the audit log.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ViewerIdentityUnlinkResult"/> describing the outcome.</returns>
    ValueTask<ViewerIdentityUnlinkResult> DisconnectIdentityAsync(
        Guid workspaceId,
        Guid viewerProfileId,
        string platformId,
        string platformUserId,
        Guid? actorUserId = null,
        string? actorDisplayName = null,
        AuditSource auditSource = AuditSource.WebUI,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Retrieves all platform identities linked to the specified canonical <see cref="WorkspaceViewerProfile"/>.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="viewerProfileId">The canonical viewer profile identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A read-only list of linked <see cref="WorkspaceViewerIdentity"/> records.</returns>
    ValueTask<IReadOnlyList<WorkspaceViewerIdentity>> GetIdentitiesAsync(
        Guid workspaceId,
        Guid viewerProfileId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Resolves the canonical <see cref="WorkspaceViewerProfile"/> identifier for a platform identity within a workspace, if any.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="platformId">The platform identifier.</param>
    /// <param name="platformUserId">The immutable platform-specific user identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The canonical viewer profile identifier, or <see langword="null"/> if not persisted.</returns>
    ValueTask<Guid?> ResolveProfileIdAsync(
        Guid workspaceId,
        string platformId,
        string platformUserId,
        CancellationToken cancellationToken = default);
}
