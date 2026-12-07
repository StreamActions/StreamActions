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

namespace StreamActions.Core.Polls;

/// <summary>
/// <see cref="IActiveEngagementContributor"/> blocking viewer identity linking or unlinking while
/// the viewer holds a vote in any <see cref="EngagementInstanceStatus.Open"/> or <see cref="EngagementInstanceStatus.Locked"/> poll.
/// </summary>
/// <remarks>
/// <para>
/// Initializes a new instance of the <see cref="PollActiveEngagementContributor"/> class.
/// </para>
/// </remarks>
/// <param name="pollStore">Optional poll persistence store.</param>
[method: ActivatorUtilitiesConstructor]
public sealed class PollActiveEngagementContributor(
    IPollStore? pollStore = null) : IActiveEngagementContributor
{
    /// <summary>
    /// Optional poll persistence store.
    /// </summary>
    private readonly IPollStore? _pollStore = pollStore;

    /// <inheritdoc/>
    public async ValueTask<ActiveEngagementCheckResult> CheckActiveEngagementAsync(
        Guid workspaceId,
        Guid viewerProfileId,
        string? platformId = null,
        string? platformUserId = null,
        CancellationToken cancellationToken = default)
    {
        if (this._pollStore is null || workspaceId == Guid.Empty)
        {
            return new ActiveEngagementCheckResult(IsBlocked: false);
        }

        bool hasActiveVote = await this._pollStore
            .HasActiveVoteAsync(workspaceId, viewerProfileId, platformId, platformUserId, cancellationToken)
            .ConfigureAwait(false);

        return hasActiveVote
            ? new ActiveEngagementCheckResult(
                IsBlocked: true,
                BlockingReason: "Viewer has an active vote in an open or locked poll.",
                BlockingFeature: "poll")
            : new ActiveEngagementCheckResult(IsBlocked: false);
    }
}
