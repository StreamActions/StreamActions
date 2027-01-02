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

namespace StreamActions.Abstractions.Security;

/// <summary>
/// Canonical scope constants for workspace-scoped verifier tokens used by overlays and external API integrations.
/// </summary>
public static class VerifierTokenScopes
{
    /// <summary>
    /// Grants read-only view access to browser-source overlay streams and snapshots.
    /// </summary>
    public const string OverlayView = "overlay:view";

    /// <summary>
    /// Grants read access to workspace commands over the external HTTP API.
    /// </summary>
    public const string ApiCommandsRead = "api:commands:read";

    /// <summary>
    /// Grants write access to workspace viewer queues over the external HTTP API.
    /// </summary>
    public const string ApiQueuesWrite = "api:queues:write";

    /// <summary>
    /// Grants permission to trigger workspace timers over the external HTTP API.
    /// </summary>
    public const string ApiTimersTrigger = "api:timers:trigger";

    /// <summary>
    /// Grants permission to drop cups or trigger cup overlay physics events over the external HTTP API.
    /// </summary>
    public const string ApiOverlaysCupDrop = "api:overlays:cup:drop";

    /// <summary>
    /// Grants permission to invoke custom Action Block triggers over the external HTTP API.
    /// </summary>
    public const string ApiTriggersInvoke = "api:triggers:invoke";

    /// <summary>
    /// Grants read-only access to instance-wide workspace metadata over root-scoped personal access tokens.
    /// </summary>
    public const string RootWorkspacesRead = "root:workspaces:read";

    /// <summary>
    /// Grants read-only access to instance-wide and workspace backup job metadata and downloads over root-scoped personal access tokens.
    /// </summary>
    public const string RootBackupsRead = "root:backups:read";

    /// <summary>
    /// Grants permission to trigger, manage, and delete instance-wide and workspace backups over root-scoped personal access tokens.
    /// </summary>
    public const string RootBackupsWrite = "root:backups:write";

    /// <summary>
    /// Gets all built-in workspace-scoped verifier token scope constants.
    /// </summary>
    public static IReadOnlyList<string> All { get; } =
    [
        OverlayView,
        ApiCommandsRead,
        ApiQueuesWrite,
        ApiTimersTrigger,
        ApiOverlaysCupDrop,
        ApiTriggersInvoke,
    ];

    /// <summary>
    /// Gets all built-in root-only personal access token scope constants.
    /// </summary>
    /// <remarks>
    /// <para>
    /// These scopes are intentionally excluded from <see cref="All"/> so workspace-scoped token forms never expose root privileges.
    /// </para>
    /// </remarks>
    public static IReadOnlyList<string> RootScopes { get; } =
    [
        RootWorkspacesRead,
        RootBackupsRead,
        RootBackupsWrite,
    ];

    /// <summary>
    /// Determines whether <paramref name="scope"/> matches one of the built-in workspace-scoped verifier token scopes.
    /// </summary>
    /// <param name="scope">The candidate scope string.</param>
    /// <returns><see langword="true"/> if <paramref name="scope"/> is a recognized workspace scope; otherwise, <see langword="false"/>.</returns>
    public static bool IsValid(string? scope) => ContainsExactScope(All, scope);

    /// <summary>
    /// Determines whether <paramref name="scope"/> matches one of the built-in root-only personal access token scopes.
    /// </summary>
    /// <param name="scope">The candidate scope string.</param>
    /// <returns><see langword="true"/> if <paramref name="scope"/> is a recognized root scope; otherwise, <see langword="false"/>.</returns>
    public static bool IsValidRootScope(string? scope) => ContainsExactScope(RootScopes, scope);

    /// <summary>
    /// Performs an ordinal exact-match lookup of <paramref name="scope"/> within <paramref name="allowedScopes"/>.
    /// </summary>
    /// <param name="allowedScopes">The list of permitted scope constants.</param>
    /// <param name="scope">The candidate scope string.</param>
    /// <returns><see langword="true"/> if an exact match exists; otherwise, <see langword="false"/>.</returns>
    private static bool ContainsExactScope(IReadOnlyList<string> allowedScopes, string? scope)
    {
        if (string.IsNullOrWhiteSpace(scope))
        {
            return false;
        }

        foreach (string candidate in allowedScopes)
        {
            if (string.Equals(candidate, scope, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }
}
