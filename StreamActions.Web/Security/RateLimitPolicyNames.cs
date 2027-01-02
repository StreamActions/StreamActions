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

namespace StreamActions.Web.Security;

/// <summary>
/// Centralizes named ASP.NET Core rate-limiting policy identifiers registered by <see cref="WebServiceCollectionExtensions.AddStreamActionsWeb"/>.
/// </summary>
public static class RateLimitPolicyNames
{
    /// <summary>
    /// Partitioned per-IP policy protecting initial setup and root recovery endpoints (5/min per IP with a 30/min global backstop).
    /// </summary>
    public const string SetupVerify = "setup-verify";

    /// <summary>
    /// Partitioned per-IP policy protecting interactive login initiation and passkey sign-in endpoints (30/min per IP).
    /// </summary>
    public const string AuthLogin = "auth-login";

    /// <summary>
    /// Partitioned per-<c>(UserId, IP)</c> policy protecting MFA verification and enrollment endpoints (10/min).
    /// </summary>
    public const string AuthMfa = "auth-mfa";

    /// <summary>
    /// Partitioned per-<c>(WorkspaceId, IP)</c> policy protecting verifier-token-authenticated API endpoints (60/min).
    /// </summary>
    public const string ApiVerifier = "api-verifier";

    /// <summary>
    /// Partitioned per-<c>(WorkspaceId, IP)</c> policy protecting inbound platform and integration webhook ingress (120/min).
    /// </summary>
    public const string WebhookIngress = "webhook-ingress";

    /// <summary>
    /// Partitioned per-IP policy protecting anonymous browser-source overlay routes (120/min).
    /// </summary>
    public const string PublicOverlay = "public-overlay";

    /// <summary>
    /// Partitioned per-IP policy protecting anonymous public portal and telemetry read routes (120/min).
    /// </summary>
    public const string PublicPortalRead = "public-portal-read";

    /// <summary>
    /// Partitioned per-<c>(UserId, WorkspaceId)</c> policy protecting workspace export and archive download routes (10/min).
    /// </summary>
    public const string WorkspaceExport = "workspace-export";

    /// <summary>
    /// Partitioned per-<c>(AuthKey, IP)</c> policy protecting root backup read endpoints (60/min).
    /// </summary>
    public const string ApiRootBackupsRead = "api-root-backups-read";

    /// <summary>
    /// Partitioned per-<c>(AuthKey, IP)</c> policy protecting root backup write endpoints (10/min).
    /// </summary>
    public const string ApiRootBackupsWrite = "api-root-backups-write";
}
