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
    /// Gets all built-in verifier token scope constants.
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
    /// Determines whether <paramref name="scope"/> matches one of the built-in verifier token scopes.
    /// </summary>
    /// <param name="scope">The candidate scope string.</param>
    /// <returns><see langword="true"/> if <paramref name="scope"/> is a recognized built-in scope; otherwise, <see langword="false"/>.</returns>
    public static bool IsValid(string? scope)
    {
        if (string.IsNullOrWhiteSpace(scope))
        {
            return false;
        }

        foreach (string candidate in All)
        {
            if (string.Equals(candidate, scope, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }
}
