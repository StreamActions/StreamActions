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

namespace StreamActions.Core.Raffles;

/// <summary>
/// <see cref="IActiveEngagementContributor"/> blocking viewer identity linking or unlinking while
/// the viewer holds an entry in any <see cref="EngagementInstanceStatus.Open"/> or <see cref="EngagementInstanceStatus.Locked"/> raffle.
/// </summary>
/// <remarks>
/// <para>
/// Initializes a new instance of the <see cref="RaffleActiveEngagementContributor"/> class.
/// </para>
/// </remarks>
/// <param name="raffleStore">Optional raffle persistence store.</param>
[method: ActivatorUtilitiesConstructor]
public sealed class RaffleActiveEngagementContributor(
    IRaffleStore? raffleStore = null) : IActiveEngagementContributor
{
    /// <summary>
    /// Optional raffle persistence store.
    /// </summary>
    private readonly IRaffleStore? _raffleStore = raffleStore;

    /// <inheritdoc/>
    public async ValueTask<ActiveEngagementCheckResult> CheckActiveEngagementAsync(
        Guid workspaceId,
        Guid viewerProfileId,
        string? platformId = null,
        string? platformUserId = null,
        CancellationToken cancellationToken = default)
    {
        if (this._raffleStore is null || workspaceId == Guid.Empty)
        {
            return new ActiveEngagementCheckResult(IsBlocked: false);
        }

        bool hasActiveEntry = await this._raffleStore
            .HasActiveEntryAsync(workspaceId, viewerProfileId, platformId, platformUserId, cancellationToken)
            .ConfigureAwait(false);

        return hasActiveEntry
            ? new ActiveEngagementCheckResult(
                IsBlocked: true,
                BlockingReason: "Viewer has an active entry in an open or locked raffle.",
                BlockingFeature: "raffle")
            : new ActiveEngagementCheckResult(IsBlocked: false);
    }
}

