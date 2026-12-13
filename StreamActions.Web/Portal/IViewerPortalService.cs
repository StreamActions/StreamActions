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

using Microsoft.AspNetCore.Http;
using StreamActions.Core.Entities.Features;

namespace StreamActions.Web.Portal;

/// <summary>
/// Evaluates Public Viewer Portal access hierarchy, simulcast platform eligibility, and workspace-scoped viewer sessions.
/// </summary>
public interface IViewerPortalService
{
    /// <summary>
    /// Evaluates the complete access hierarchy for a Public Viewer Portal page within the workspace identified by <paramref name="workspaceSlug"/>.
    /// </summary>
    /// <param name="workspaceSlug">The workspace URL slug.</param>
    /// <param name="pageViewPermissionKey">The <see cref="BuiltInPermissionKeys"/> view permission key for the requested page, or empty for shell-level evaluation.</param>
    /// <param name="interactivePermissionKey">Optional <see cref="BuiltInPermissionKeys"/> interactive permission key for viewer mutations on the page.</param>
    /// <param name="viewerOverride">Optional viewer session payload overriding the HTTP cookie (for unit testing or circuit state).</param>
    /// <param name="ct">A token to monitor for cancellation requests.</param>
    /// <returns>The resolved <see cref="PortalPageContext"/>.</returns>
    ValueTask<PortalPageContext> EvaluatePageAccessAsync(
        string workspaceSlug,
        string pageViewPermissionKey,
        string? interactivePermissionKey = null,
        ViewerSessionCookiePayload? viewerOverride = null,
        CancellationToken ct = default);

    /// <summary>
    /// Evaluates whether a viewer's linked platform identities satisfy simulcast platform restrictions encoded in <paramref name="eligibilityRulesJson"/>.
    /// </summary>
    /// <param name="eligibilityRulesJson">Serialized <see cref="Core.Engagement.EngagementEligibilityRules"/> JSON, or <see langword="null"/>.</param>
    /// <param name="linkedIdentities">The viewer's linked platform identities for the active workspace.</param>
    /// <param name="workspaceSlug">The workspace URL slug used to build the profile linking prompt path.</param>
    /// <returns>The evaluated <see cref="SimulcastPlatformEligibility"/>.</returns>
    SimulcastPlatformEligibility EvaluateSimulcastEligibility(
        string? eligibilityRulesJson,
        IReadOnlyList<WorkspaceViewerIdentity> linkedIdentities,
        string workspaceSlug);

    /// <summary>
    /// Reads and validates the active <c>StreamActions.Viewer</c> session cookie scoped strictly to <paramref name="workspaceId"/>.
    /// </summary>
    /// <param name="httpContext">The current HTTP context, if available.</param>
    /// <param name="workspaceId">The expected workspace identifier.</param>
    /// <returns>The validated <see cref="ViewerSessionCookiePayload"/>, or <see langword="null"/> if absent, expired, invalid, or scoped to another workspace.</returns>
    ViewerSessionCookiePayload? GetCurrentViewer(HttpContext? httpContext, Guid workspaceId);
}
