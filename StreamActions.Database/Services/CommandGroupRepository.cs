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
/// Entity Framework Core implementation of <see cref="ICommandGroupRepository"/>.
/// </summary>
public sealed class CommandGroupRepository : ICommandGroupRepository
{
    /// <summary>
    /// The database context factory.
    /// </summary>
    private readonly IDbContextFactory<StreamActionsDbContext> _dbContextFactory;

    /// <summary>
    /// Time provider used for creation and update timestamps.
    /// </summary>
    private readonly TimeProvider _timeProvider;

    /// <summary>
    /// Optional event bus used to publish <see cref="CommandsInvalidatedEvent"/> notifications.
    /// </summary>
    private readonly IEventBus? _eventBus;

    /// <summary>
    /// Initializes a new instance of the <see cref="CommandGroupRepository"/> class.
    /// </summary>
    /// <param name="dbContextFactory">The database context factory.</param>
    /// <param name="timeProvider">Optional time provider; defaults to <see cref="TimeProvider.System"/>.</param>
    /// <param name="eventBus">Optional event bus for cache invalidation notifications.</param>
    public CommandGroupRepository(
        IDbContextFactory<StreamActionsDbContext> dbContextFactory,
        TimeProvider? timeProvider = null,
        IEventBus? eventBus = null)
    {
        ArgumentNullException.ThrowIfNull(dbContextFactory);
        this._dbContextFactory = dbContextFactory;
        this._timeProvider = timeProvider ?? TimeProvider.System;
        this._eventBus = eventBus;
    }

    /// <inheritdoc/>
    public async ValueTask<IReadOnlyList<WorkspaceCommandGroup>> GetGroupsAsync(
        Guid workspaceId,
        CancellationToken cancellationToken = default)
    {
        StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            return await db.WorkspaceCommandGroups
                .Where(x => x.WorkspaceId == workspaceId)
                .OrderBy(static x => x.SortOrder)
                .ThenBy(static x => x.Name)
                .ThenBy(static x => x.Id)
                .ToArrayAsync(cancellationToken)
                .ConfigureAwait(false);
        }
    }

    /// <inheritdoc/>
    public async ValueTask<WorkspaceCommandGroup?> GetByIdAsync(
        Guid workspaceId,
        Guid groupId,
        CancellationToken cancellationToken = default)
    {
        StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            return await db.WorkspaceCommandGroups
                .FirstOrDefaultAsync(x => x.WorkspaceId == workspaceId && x.Id == groupId, cancellationToken)
                .ConfigureAwait(false);
        }
    }

    /// <inheritdoc/>
    public async ValueTask<WorkspaceCommandGroup> UpsertAsync(
        WorkspaceCommandGroup group,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(group);
        ArgumentException.ThrowIfNullOrWhiteSpace(group.Name);

        DateTimeOffset now = this._timeProvider.GetUtcNow();
        string normalizedName = group.Name.Trim();

        StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            WorkspaceCommandGroup? existing = null;
            if (group.Id != Guid.Empty)
            {
                existing = await db.WorkspaceCommandGroups
                    .AsTracking()
                    .FirstOrDefaultAsync(
                        x => x.Id == group.Id && x.WorkspaceId == group.WorkspaceId,
                        cancellationToken)
                    .ConfigureAwait(false);
            }

            existing ??= await db.WorkspaceCommandGroups
                .AsTracking()
                .FirstOrDefaultAsync(
                    x => x.WorkspaceId == group.WorkspaceId && x.Name == normalizedName,
                    cancellationToken)
                .ConfigureAwait(false);

            if (existing is null)
            {
                if (group.Id == Guid.Empty)
                {
                    group.Id = Guid.CreateVersion7();
                }

                group.Name = normalizedName;
                group.CreatedAtUtc = group.CreatedAtUtc == default ? now : group.CreatedAtUtc;
                group.UpdatedAtUtc = now;

                _ = db.WorkspaceCommandGroups.Add(group);
                _ = await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
                if (this._eventBus is not null)
                {
                    await this._eventBus.PublishAsync(new CommandsInvalidatedEvent(group.WorkspaceId), cancellationToken).ConfigureAwait(false);
                }

                return group;
            }

            existing.Name = normalizedName;
            existing.Description = group.Description;
            existing.DefaultPermissionKey = group.DefaultPermissionKey;
            existing.DefaultGlobalCooldownSeconds = group.DefaultGlobalCooldownSeconds;
            existing.DefaultUserCooldownSeconds = group.DefaultUserCooldownSeconds;
            existing.DefaultCostPoints = group.DefaultCostPoints;
            existing.GameRestriction = group.GameRestriction;
            existing.SortOrder = group.SortOrder;
            existing.IsEnabled = group.IsEnabled;
            existing.UpdatedAtUtc = now;

            _ = await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            if (this._eventBus is not null)
            {
                await this._eventBus.PublishAsync(new CommandsInvalidatedEvent(existing.WorkspaceId), cancellationToken).ConfigureAwait(false);
            }

            return existing;
        }
    }

    /// <inheritdoc/>
    public async ValueTask DeleteAsync(
        Guid workspaceId,
        Guid groupId,
        CancellationToken cancellationToken = default)
    {
        StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            _ = await db.CustomCommands
                .Where(x => x.WorkspaceId == workspaceId && x.CommandGroupId == groupId)
                .ExecuteUpdateAsync(
                    static setters => setters.SetProperty(static c => c.CommandGroupId, static _ => null),
                    cancellationToken)
                .ConfigureAwait(false);

            _ = await db.WorkspaceCommandGroups
                .Where(x => x.WorkspaceId == workspaceId && x.Id == groupId)
                .ExecuteDeleteAsync(cancellationToken)
                .ConfigureAwait(false);

            if (this._eventBus is not null)
            {
                await this._eventBus.PublishAsync(new CommandsInvalidatedEvent(workspaceId), cancellationToken).ConfigureAwait(false);
            }
        }
    }
}
