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
using StreamActions.Core.Entities.Features;

namespace StreamActions.Core.Betting;

/// <summary>
/// <see cref="IEngagementAutoCloseParticipant"/> automatically locking open betting pools whose
/// <see cref="WorkspaceBettingPool.LocksAtUtc"/> deadline has elapsed.
/// </summary>
/// <remarks>
/// <para>
/// Initializes a new instance of the <see cref="BettingAutoLockParticipant"/> class.
/// </para>
/// </remarks>
/// <param name="bettingStore">Optional betting persistence store.</param>
/// <param name="bettingService">Optional betting service used to lock due pools.</param>
/// <param name="announcementDispatcher">Optional engagement announcement dispatcher.</param>
[method: ActivatorUtilitiesConstructor]
public sealed class BettingAutoLockParticipant(
    IBettingStore? bettingStore = null,
    IBettingService? bettingService = null,
    IEngagementAnnouncementDispatcher? announcementDispatcher = null) : IEngagementAutoCloseParticipant
{
    /// <summary>
    /// Optional betting persistence store.
    /// </summary>
    private readonly IBettingStore? _bettingStore = bettingStore;

    /// <summary>
    /// Optional betting service used to lock due pools.
    /// </summary>
    private readonly IBettingService? _bettingService = bettingService;

    /// <summary>
    /// Optional announcement dispatcher notifying active workspace channels when a pool locks.
    /// </summary>
    private readonly IEngagementAnnouncementDispatcher? _announcementDispatcher = announcementDispatcher;

    /// <inheritdoc/>
    public async ValueTask<int> ProcessTimersAsync(
        DateTimeOffset utcNow,
        CancellationToken cancellationToken = default)
    {
        if (this._bettingStore is null)
        {
            return 0;
        }

        IReadOnlyList<WorkspaceBettingPool> duePools = await this._bettingStore
            .GetOpenPoolsWithDueLocksAsync(utcNow, cancellationToken)
            .ConfigureAwait(false);

        int processed = 0;

        foreach (WorkspaceBettingPool pool in duePools)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (pool.Status != BettingPoolStatus.Open || !pool.LocksAtUtc.HasValue || pool.LocksAtUtc.Value > utcNow)
            {
                continue;
            }

            if (this._bettingService is not null)
            {
                _ = await this._bettingService
                    .LockPoolAsync(pool.WorkspaceId, pool.Id, cancellationToken)
                    .ConfigureAwait(false);
            }
            else
            {
                pool.Status = BettingPoolStatus.Locked;
                pool.LocksAtUtc = null;
                pool.LockedAtUtc = utcNow;
                pool.UpdatedAtUtc = utcNow;
                _ = await this._bettingStore
                    .UpsertPoolAsync(pool, replaceOptions: false, cancellationToken)
                    .ConfigureAwait(false);
            }

            if (this._announcementDispatcher is not null)
            {
                string safeTitle = string.IsNullOrWhiteSpace(pool.Title) ? "Betting Pool" : pool.Title.Trim();
                _ = await this._announcementDispatcher
                    .DispatchClosedAsync(
                        pool.WorkspaceId,
                        EngagementFeatureType.Betting,
                        safeTitle,
                        messageOverride: $"Betting pool \"{safeTitle}\" is now locked! No more bets accepted.",
                        cancellationToken: cancellationToken)
                    .ConfigureAwait(false);
            }

            processed++;
        }

        return processed;
    }
}

