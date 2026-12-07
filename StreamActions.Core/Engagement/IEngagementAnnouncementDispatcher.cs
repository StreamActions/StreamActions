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

namespace StreamActions.Core.Engagement;

/// <summary>
/// Dispatches auto-close warning and close chat announcements for engagement instances via
/// <see cref="IOutboundChatDispatcher"/>, strictly scoping to <c>AllowedPlatformIds</c> when configured.
/// </summary>
public interface IEngagementAnnouncementDispatcher
{
    /// <summary>
    /// Enqueues an auto-close warning chat announcement for an engagement instance.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="featureType">The engagement feature type.</param>
    /// <param name="title">The engagement instance title.</param>
    /// <param name="remainingTime">The remaining time before automatic closure.</param>
    /// <param name="allowedPlatformIds">Optional list of allowed platform identifiers to scope announcements; empty or <see langword="null"/> targets all active stream platforms.</param>
    /// <param name="messageOverride">Optional explicit chat message text replacing the default formatted warning.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The number of platform channels to which the warning was enqueued.</returns>
    ValueTask<int> DispatchAutoCloseWarningAsync(
        Guid workspaceId,
        EngagementFeatureType featureType,
        string title,
        TimeSpan remainingTime,
        IReadOnlyList<string>? allowedPlatformIds = null,
        string? messageOverride = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Enqueues a closure chat announcement for an engagement instance.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="featureType">The engagement feature type.</param>
    /// <param name="title">The engagement instance title.</param>
    /// <param name="allowedPlatformIds">Optional list of allowed platform identifiers to scope announcements; empty or <see langword="null"/> targets all active stream platforms.</param>
    /// <param name="messageOverride">Optional explicit chat message text replacing the default formatted close announcement.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The number of platform channels to which the announcement was enqueued.</returns>
    ValueTask<int> DispatchClosedAsync(
        Guid workspaceId,
        EngagementFeatureType featureType,
        string title,
        IReadOnlyList<string>? allowedPlatformIds = null,
        string? messageOverride = null,
        CancellationToken cancellationToken = default);
}
