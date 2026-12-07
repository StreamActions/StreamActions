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

using Microsoft.Extensions.DependencyInjection;
using StreamActions.Core.Engagement;

namespace StreamActions.Core.Queues;

/// <summary>
/// <see cref="IActiveEngagementContributor"/> blocking viewer identity linking or unlinking while
/// the viewer holds a <see cref="ViewerQueueEntryStatus.Waiting"/> entry in any <see cref="EngagementInstanceStatus.Open"/>
/// or <see cref="EngagementInstanceStatus.Locked"/> viewer queue.
/// </summary>
/// <remarks>
/// <para>
/// Initializes a new instance of the <see cref="ViewerQueueActiveEngagementContributor"/> class.
/// </para>
/// </remarks>
/// <param name="queueStore">Optional viewer queue store.</param>
[method: ActivatorUtilitiesConstructor]
public sealed class ViewerQueueActiveEngagementContributor(
    IViewerQueueStore? queueStore = null) : IActiveEngagementContributor
{
    /// <summary>
    /// Optional viewer queue persistence store.
    /// </summary>
    private readonly IViewerQueueStore? _queueStore = queueStore;

    /// <inheritdoc/>
    public async ValueTask<ActiveEngagementCheckResult> CheckActiveEngagementAsync(
        Guid workspaceId,
        Guid viewerProfileId,
        string? platformId = null,
        string? platformUserId = null,
        CancellationToken cancellationToken = default)
    {
        if (this._queueStore is null || workspaceId == Guid.Empty)
        {
            return new ActiveEngagementCheckResult(IsBlocked: false);
        }

        bool hasWaitingEntry = await this._queueStore
            .HasActiveWaitingEntryAsync(workspaceId, viewerProfileId, platformId, platformUserId, cancellationToken)
            .ConfigureAwait(false);

        return hasWaitingEntry
            ? new ActiveEngagementCheckResult(
                IsBlocked: true,
                BlockingReason: "Viewer is currently waiting in an active viewer queue.",
                BlockingFeature: "viewer_queue")
            : new ActiveEngagementCheckResult(IsBlocked: false);
    }
}
