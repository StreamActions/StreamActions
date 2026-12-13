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

namespace StreamActions.Web.Portal;

/// <summary>
/// Enforces sliding-window rate limits across both workspace-scoped viewer sessions and client IP addresses.
/// </summary>
public interface IViewerPortalRateLimiter
{
    /// <summary>
    /// Attempts to consume one permit against both the <c>(workspaceId, viewerProfileId)</c> bucket (when signed in)
    /// and the <paramref name="clientIp"/> bucket.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="viewerProfileId">The canonical viewer profile identifier, or <see langword="null"/> for unauthenticated requests.</param>
    /// <param name="clientIp">The client IP address string.</param>
    /// <returns>A <see cref="ViewerPortalRateLimitResult"/> indicating whether the request is permitted and any retry delay.</returns>
    ViewerPortalRateLimitResult TryConsume(Guid workspaceId, Guid? viewerProfileId, string? clientIp);
}
