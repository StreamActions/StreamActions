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

using StreamActions.Core.Auth;
using StreamActions.Core.Entities.Auth;
using StreamActions.Core.Workspaces;
using System.Security.Claims;

namespace StreamActions.Web.Security;

/// <summary>
/// Resolves <see cref="PlatformUserIdentity"/> actors for an authenticated panel user and evaluates workspace permissions.
/// </summary>
internal static class PanelActorResolver
{
    /// <summary>
    /// Resolves all <see cref="PlatformUserIdentity"/> representations for <paramref name="principal"/> within <paramref name="activeWorkspace"/>.
    /// </summary>
    /// <param name="principal">The authenticated user's claims principal.</param>
    /// <param name="activeWorkspace">The optional active accessible workspace.</param>
    /// <param name="panelUserStore">Optional panel user store for linked login identities.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A read-only list of resolved <see cref="PlatformUserIdentity"/> actors.</returns>
    public static async ValueTask<IReadOnlyList<PlatformUserIdentity>> ResolveActorsAsync(
        ClaimsPrincipal? principal,
        AccessibleWorkspace? activeWorkspace,
        IPanelUserStore? panelUserStore,
        CancellationToken cancellationToken = default)
    {
        if (principal?.Identity?.IsAuthenticated != true)
        {
            return [];
        }

        bool isRoot = AuthClaims.HasTrueClaim(principal, AuthClaims.IsRootClaimType);
        bool isGlobalAdmin = AuthClaims.HasTrueClaim(principal, AuthClaims.IsGlobalAdminClaimType);
        Guid? panelUserId = AuthClaims.GetPanelUserId(principal);
        IReadOnlyList<string> oidcGroups = AuthClaims.GetOidcGroups(principal);
        string username = principal.Identity?.Name ?? "panel-user";

        IReadOnlyList<UserLoginIdentity> identities = panelUserStore is not null && panelUserId.HasValue
            ? await panelUserStore.GetLoginIdentitiesAsync(panelUserId.Value, cancellationToken).ConfigureAwait(false)
            : [];

        PlatformUserDesignations fallbackDesignations = activeWorkspace?.IsOwner == true
            ? PlatformUserDesignations.Broadcaster
            : PlatformUserDesignations.None;

        List<PlatformUserIdentity> actors = new(Math.Max(1, identities.Count));
        foreach (UserLoginIdentity identity in identities)
        {
            actors.Add(new PlatformUserIdentity(
                identity.ProviderId,
                identity.ProviderUserId,
                identity.ProviderUsername,
                fallbackDesignations,
                PanelUserId: panelUserId,
                IsRoot: isRoot,
                IsGlobalAdmin: isGlobalAdmin,
                OidcGroupClaims: oidcGroups));
        }

        if (actors.Count == 0)
        {
            string platformId = activeWorkspace?.Workspace.PrimaryPlatformId ?? string.Empty;
            string userId = panelUserId?.ToString("N")
                ?? principal.FindFirstValue(ClaimTypes.NameIdentifier)
                ?? username;

            actors.Add(new PlatformUserIdentity(
                platformId,
                userId,
                username,
                fallbackDesignations,
                PanelUserId: panelUserId,
                IsRoot: isRoot,
                IsGlobalAdmin: isGlobalAdmin,
                OidcGroupClaims: oidcGroups));
        }

        return actors;
    }

    /// <summary>
    /// Evaluates whether any actor in <paramref name="actors"/> is allowed <paramref name="permissionKey"/> in <paramref name="workspaceId"/>.
    /// </summary>
    /// <param name="permissionService">The permission evaluation service.</param>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="actors">The resolved actor identities.</param>
    /// <param name="permissionKey">The permission key to check.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns><see langword="true"/> if any actor is allowed; otherwise, <see langword="false"/>.</returns>
    public static async ValueTask<bool> IsAnyActorAllowedAsync(
        IPermissionService? permissionService,
        Guid workspaceId,
        IReadOnlyList<PlatformUserIdentity> actors,
        string permissionKey,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(permissionKey))
        {
            return true;
        }

        if (permissionService is null || workspaceId == Guid.Empty)
        {
            return actors.Any(static a => a.IsRoot || a.IsGlobalAdmin);
        }

        foreach (PlatformUserIdentity actor in actors)
        {
            PermissionEvaluationResult result = await permissionService
                .EvaluateAsync(workspaceId, actor, permissionKey, cancellationToken)
                .ConfigureAwait(false);
            if (result.IsAllowed)
            {
                return true;
            }
        }

        return false;
    }
}
