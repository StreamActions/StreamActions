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
using StreamActions.Core.Engagement;
using StreamActions.Core.Entities.Features;

namespace StreamActions.Database.Services;

/// <summary>
/// Entity Framework Core implementation of <see cref="IEngagementSettingsStore"/>.
/// </summary>
public sealed class EngagementSettingsStore : IEngagementSettingsStore
{
    /// <summary>
    /// The database context factory.
    /// </summary>
    private readonly IDbContextFactory<StreamActionsDbContext> _dbContextFactory;

    /// <summary>
    /// The time provider used for UTC timestamps.
    /// </summary>
    private readonly TimeProvider _timeProvider;

    /// <summary>
    /// Initializes a new instance of the <see cref="EngagementSettingsStore"/> class.
    /// </summary>
    /// <param name="dbContextFactory">The database context factory.</param>
    /// <param name="timeProvider">Optional time provider; defaults to <see cref="TimeProvider.System"/>.</param>
    public EngagementSettingsStore(
        IDbContextFactory<StreamActionsDbContext> dbContextFactory,
        TimeProvider? timeProvider = null)
    {
        ArgumentNullException.ThrowIfNull(dbContextFactory);

        this._dbContextFactory = dbContextFactory;
        this._timeProvider = timeProvider ?? TimeProvider.System;
    }

    /// <inheritdoc/>
    public async ValueTask<WorkspaceEngagementSettings?> GetAsync(
        Guid workspaceId,
        CancellationToken cancellationToken = default)
    {
        StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            WorkspaceEngagementSettings? entity = await db.WorkspaceEngagementSettings
                .FirstOrDefaultAsync(x => x.WorkspaceId == workspaceId, cancellationToken)
                .ConfigureAwait(false);

            return entity is null ? null : CloneSettings(entity);
        }
    }

    /// <inheritdoc/>
    public async ValueTask<WorkspaceEngagementSettings> GetOrDefaultAsync(
        Guid workspaceId,
        CancellationToken cancellationToken = default)
    {
        WorkspaceEngagementSettings? existing = await this.GetAsync(workspaceId, cancellationToken).ConfigureAwait(false);
        return existing ?? new WorkspaceEngagementSettings
        {
            WorkspaceId = workspaceId,
            UpdatedAtUtc = this._timeProvider.GetUtcNow(),
        };
    }

    /// <inheritdoc/>
    public async ValueTask<WorkspaceEngagementSettings> UpsertAsync(
        WorkspaceEngagementSettings settings,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentOutOfRangeException.ThrowIfNegative(settings.MaxActiveQueues);
        ArgumentOutOfRangeException.ThrowIfNegative(settings.MaxActivePolls);
        ArgumentOutOfRangeException.ThrowIfNegative(settings.MaxActiveRaffles);
        ArgumentOutOfRangeException.ThrowIfLessThan(settings.NextQuoteNumber, 1);

        DateTimeOffset now = this._timeProvider.GetUtcNow();
        DateTimeOffset updatedAt = settings.UpdatedAtUtc == default ? now : settings.UpdatedAtUtc;

        StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            WorkspaceEngagementSettings? existing = await db.WorkspaceEngagementSettings
                .AsTracking()
                .FirstOrDefaultAsync(x => x.WorkspaceId == settings.WorkspaceId, cancellationToken)
                .ConfigureAwait(false);

            WorkspaceEngagementSettings persisted;
            if (existing is null)
            {
                persisted = CloneSettings(settings);
                if (persisted.Id == Guid.Empty)
                {
                    persisted.Id = Guid.CreateVersion7();
                }

                persisted.UpdatedAtUtc = updatedAt;
                _ = db.WorkspaceEngagementSettings.Add(persisted);
            }
            else
            {
                CopyProperties(settings, existing, updatedAt);
                persisted = existing;
            }

            _ = await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            return CloneSettings(persisted);
        }
    }

    /// <summary>
    /// Creates a detached copy of a <see cref="WorkspaceEngagementSettings"/> entity.
    /// </summary>
    /// <param name="source">The source settings entity.</param>
    /// <returns>A detached clone.</returns>
    private static WorkspaceEngagementSettings CloneSettings(WorkspaceEngagementSettings source) => new()
    {
        Id = source.Id,
        WorkspaceId = source.WorkspaceId,
        MaxActiveQueues = source.MaxActiveQueues,
        MaxActivePolls = source.MaxActivePolls,
        MaxActiveRaffles = source.MaxActiveRaffles,
        NextQuoteNumber = source.NextQuoteNumber,
        UpdatedAtUtc = source.UpdatedAtUtc,
    };

    /// <summary>
    /// Copies mutable engagement settings properties onto an existing tracked entity.
    /// </summary>
    /// <param name="source">The incoming settings values.</param>
    /// <param name="target">The tracked target entity.</param>
    /// <param name="updatedAt">The UTC timestamp to record.</param>
    private static void CopyProperties(
        WorkspaceEngagementSettings source,
        WorkspaceEngagementSettings target,
        DateTimeOffset updatedAt)
    {
        target.MaxActiveQueues = source.MaxActiveQueues;
        target.MaxActivePolls = source.MaxActivePolls;
        target.MaxActiveRaffles = source.MaxActiveRaffles;
        target.NextQuoteNumber = source.NextQuoteNumber;
        target.UpdatedAtUtc = updatedAt;
    }
}
