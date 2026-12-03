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

using Microsoft.EntityFrameworkCore;
using StreamActions.Core.Commands;
using StreamActions.Core.Entities.Features;

namespace StreamActions.Database.Services;

/// <summary>
/// Entity Framework Core implementation of <see cref="ITimerRepository"/>.
/// </summary>
public sealed class TimerRepository : ITimerRepository
{
    /// <summary>
    /// The database context factory.
    /// </summary>
    private readonly IDbContextFactory<StreamActionsDbContext> _dbContextFactory;

    /// <summary>
    /// Initializes a new instance of the <see cref="TimerRepository"/> class.
    /// </summary>
    /// <param name="dbContextFactory">The database context factory.</param>
    public TimerRepository(IDbContextFactory<StreamActionsDbContext> dbContextFactory)
    {
        ArgumentNullException.ThrowIfNull(dbContextFactory);
        this._dbContextFactory = dbContextFactory;
    }

    /// <inheritdoc/>
    public async ValueTask<IReadOnlyList<WorkspaceTimer>> GetTimersAsync(
        Guid workspaceId,
        CancellationToken cancellationToken = default)
    {
        StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            return await db.WorkspaceTimers
                .Where(x => x.WorkspaceId == workspaceId)
                .OrderBy(static x => x.PoolName)
                .ThenBy(static x => x.Id)
                .ToArrayAsync(cancellationToken)
                .ConfigureAwait(false);
        }
    }

    /// <inheritdoc/>
    public async ValueTask<WorkspaceTimer?> GetByIdAsync(
        Guid workspaceId,
        Guid timerId,
        CancellationToken cancellationToken = default)
    {
        StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            return await db.WorkspaceTimers
                .FirstOrDefaultAsync(x => x.WorkspaceId == workspaceId && x.Id == timerId, cancellationToken)
                .ConfigureAwait(false);
        }
    }

    /// <inheritdoc/>
    public async ValueTask<WorkspaceTimer> UpsertAsync(
        WorkspaceTimer timer,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(timer);
        ArgumentException.ThrowIfNullOrWhiteSpace(timer.PoolName);

        string normalizedPool = timer.PoolName.Trim();

        StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            WorkspaceTimer? existing = null;
            if (timer.Id != Guid.Empty)
            {
                existing = await db.WorkspaceTimers
                    .AsTracking()
                    .FirstOrDefaultAsync(
                        x => x.Id == timer.Id && x.WorkspaceId == timer.WorkspaceId,
                        cancellationToken)
                    .ConfigureAwait(false);
            }

            if (existing is null)
            {
                if (timer.Id == Guid.Empty)
                {
                    timer.Id = Guid.CreateVersion7();
                }

                timer.PoolName = normalizedPool;
                _ = db.WorkspaceTimers.Add(timer);
                _ = await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
                return timer;
            }

            existing.PoolName = normalizedPool;
            existing.SelectionMode = timer.SelectionMode;
            existing.IntervalSeconds = timer.IntervalSeconds;
            existing.MinChatLinesThreshold = timer.MinChatLinesThreshold;
            existing.StreamStatusRequirement = timer.StreamStatusRequirement;
            existing.GameRestriction = timer.GameRestriction;
            existing.RoutineJson = timer.RoutineJson;
            existing.IsEnabled = timer.IsEnabled;

            _ = await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            return existing;
        }
    }

    /// <inheritdoc/>
    public async ValueTask DeleteAsync(
        Guid workspaceId,
        Guid timerId,
        CancellationToken cancellationToken = default)
    {
        StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            _ = await db.WorkspaceTimers
                .Where(x => x.WorkspaceId == workspaceId && x.Id == timerId)
                .ExecuteDeleteAsync(cancellationToken)
                .ConfigureAwait(false);
        }
    }
}
