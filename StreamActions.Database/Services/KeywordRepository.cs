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
/// Entity Framework Core implementation of <see cref="IKeywordRepository"/>.
/// </summary>
public sealed class KeywordRepository : IKeywordRepository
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
    /// Initializes a new instance of the <see cref="KeywordRepository"/> class.
    /// </summary>
    /// <param name="dbContextFactory">The database context factory.</param>
    /// <param name="timeProvider">Optional time provider; defaults to <see cref="TimeProvider.System"/>.</param>
    /// <param name="eventBus">Optional event bus for cache invalidation notifications.</param>
    public KeywordRepository(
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
    public async ValueTask<IReadOnlyList<WorkspaceKeyword>> GetKeywordsAsync(
        Guid workspaceId,
        CancellationToken cancellationToken = default)
    {
        StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            return await db.WorkspaceKeywords
                .Where(x => x.WorkspaceId == workspaceId)
                .OrderBy(static x => x.Name)
                .ThenBy(static x => x.Id)
                .ToArrayAsync(cancellationToken)
                .ConfigureAwait(false);
        }
    }

    /// <inheritdoc/>
    public async ValueTask<WorkspaceKeyword?> GetByIdAsync(
        Guid workspaceId,
        Guid keywordId,
        CancellationToken cancellationToken = default)
    {
        StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            return await db.WorkspaceKeywords
                .FirstOrDefaultAsync(x => x.WorkspaceId == workspaceId && x.Id == keywordId, cancellationToken)
                .ConfigureAwait(false);
        }
    }

    /// <inheritdoc/>
    public async ValueTask<WorkspaceKeyword> UpsertAsync(
        WorkspaceKeyword keyword,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(keyword);
        ArgumentException.ThrowIfNullOrWhiteSpace(keyword.Name);
        ArgumentException.ThrowIfNullOrWhiteSpace(keyword.Pattern);

        DateTimeOffset now = this._timeProvider.GetUtcNow();
        string normalizedName = keyword.Name.Trim();

        StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            WorkspaceKeyword? existing = null;
            if (keyword.Id != Guid.Empty)
            {
                existing = await db.WorkspaceKeywords
                    .AsTracking()
                    .FirstOrDefaultAsync(
                        x => x.Id == keyword.Id && x.WorkspaceId == keyword.WorkspaceId,
                        cancellationToken)
                    .ConfigureAwait(false);
            }

            existing ??= await db.WorkspaceKeywords
                .AsTracking()
                .FirstOrDefaultAsync(
                    x => x.WorkspaceId == keyword.WorkspaceId && x.Name == normalizedName,
                    cancellationToken)
                .ConfigureAwait(false);

            if (existing is null)
            {
                if (keyword.Id == Guid.Empty)
                {
                    keyword.Id = Guid.CreateVersion7();
                }

                keyword.Name = normalizedName;
                keyword.CreatedAtUtc = keyword.CreatedAtUtc == default ? now : keyword.CreatedAtUtc;
                keyword.UpdatedAtUtc = now;

                _ = db.WorkspaceKeywords.Add(keyword);
                _ = await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
                if (this._eventBus is not null)
                {
                    await this._eventBus.PublishAsync(new CommandsInvalidatedEvent(keyword.WorkspaceId), cancellationToken).ConfigureAwait(false);
                }

                return keyword;
            }

            existing.Name = normalizedName;
            existing.Pattern = keyword.Pattern;
            existing.IsRegex = keyword.IsRegex;
            existing.IsCaseSensitive = keyword.IsCaseSensitive;
            existing.IgnoreUserMentions = keyword.IgnoreUserMentions;
            existing.GameRestriction = keyword.GameRestriction;
            existing.RequiredPermissionKey = keyword.RequiredPermissionKey;
            existing.GlobalCooldownSeconds = keyword.GlobalCooldownSeconds;
            existing.UserCooldownSeconds = keyword.UserCooldownSeconds;
            existing.StreamStatusRequirement = keyword.StreamStatusRequirement;
            existing.RoutineJson = keyword.RoutineJson;
            existing.IsEnabled = keyword.IsEnabled;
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
        Guid keywordId,
        CancellationToken cancellationToken = default)
    {
        StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            _ = await db.WorkspaceKeywords
                .Where(x => x.WorkspaceId == workspaceId && x.Id == keywordId)
                .ExecuteDeleteAsync(cancellationToken)
                .ConfigureAwait(false);

            if (this._eventBus is not null)
            {
                await this._eventBus.PublishAsync(new CommandsInvalidatedEvent(workspaceId), cancellationToken).ConfigureAwait(false);
            }
        }
    }
}
