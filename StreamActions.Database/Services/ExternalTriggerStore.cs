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
using StreamActions.Core.Entities.Features;
using StreamActions.Core.Triggers;

namespace StreamActions.Database.Services;

/// <summary>
/// Entity Framework Core implementation of <see cref="IExternalTriggerStore"/>.
/// </summary>
public sealed class ExternalTriggerStore : IExternalTriggerStore
{
    /// <summary>
    /// The database context factory.
    /// </summary>
    private readonly IDbContextFactory<StreamActionsDbContext> _dbContextFactory;

    /// <summary>
    /// The time provider used for creation and update timestamps.
    /// </summary>
    private readonly TimeProvider _timeProvider;

    /// <summary>
    /// Initializes a new instance of the <see cref="ExternalTriggerStore"/> class.
    /// </summary>
    /// <param name="dbContextFactory">The database context factory.</param>
    /// <param name="timeProvider">The time provider.</param>
    public ExternalTriggerStore(
        IDbContextFactory<StreamActionsDbContext> dbContextFactory,
        TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(dbContextFactory);
        ArgumentNullException.ThrowIfNull(timeProvider);

        this._dbContextFactory = dbContextFactory;
        this._timeProvider = timeProvider;
    }

    /// <inheritdoc/>
    public async ValueTask<WorkspaceExternalTrigger?> GetByIdAsync(
        Guid workspaceId,
        Guid triggerId,
        CancellationToken cancellationToken = default)
    {
        StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            return await db.WorkspaceExternalTriggers
                .FirstOrDefaultAsync(x => x.WorkspaceId == workspaceId && x.Id == triggerId, cancellationToken)
                .ConfigureAwait(false);
        }
    }

    /// <inheritdoc/>
    public async ValueTask<WorkspaceExternalTrigger?> GetBySlugAsync(
        Guid workspaceId,
        string triggerSlug,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(triggerSlug);

        string normalizedSlug = NormalizeSlug(triggerSlug);
        StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            return await db.WorkspaceExternalTriggers
                .FirstOrDefaultAsync(x => x.WorkspaceId == workspaceId && x.TriggerSlug == normalizedSlug, cancellationToken)
                .ConfigureAwait(false);
        }
    }

    /// <inheritdoc/>
    public async ValueTask<IReadOnlyList<WorkspaceExternalTrigger>> ListByWorkspaceAsync(
        Guid workspaceId,
        CancellationToken cancellationToken = default)
    {
        StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            return await db.WorkspaceExternalTriggers
                .Where(x => x.WorkspaceId == workspaceId)
                .OrderBy(static x => x.Name)
                .ThenBy(static x => x.TriggerSlug)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);
        }
    }

    /// <inheritdoc/>
    public async ValueTask<WorkspaceExternalTrigger> UpsertAsync(
        WorkspaceExternalTrigger trigger,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(trigger);
        ArgumentException.ThrowIfNullOrWhiteSpace(trigger.Name);
        ArgumentException.ThrowIfNullOrWhiteSpace(trigger.TriggerSlug);

        string normalizedName = trigger.Name.Trim();
        string normalizedSlug = NormalizeSlug(trigger.TriggerSlug);
        string configJson = string.IsNullOrWhiteSpace(trigger.ConfigJson) ? "{}" : trigger.ConfigJson;
        DateTimeOffset now = this._timeProvider.GetUtcNow();

        StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            WorkspaceExternalTrigger? existing = null;
            if (trigger.Id != Guid.Empty)
            {
                existing = await db.WorkspaceExternalTriggers
                    .AsTracking()
                    .FirstOrDefaultAsync(x => x.WorkspaceId == trigger.WorkspaceId && x.Id == trigger.Id, cancellationToken)
                    .ConfigureAwait(false);
            }

            existing ??= await db.WorkspaceExternalTriggers
                .AsTracking()
                .FirstOrDefaultAsync(x => x.WorkspaceId == trigger.WorkspaceId && x.TriggerSlug == normalizedSlug, cancellationToken)
                .ConfigureAwait(false);

            if (existing is not null)
            {
                existing.Name = normalizedName;
                existing.TriggerSlug = normalizedSlug;
                existing.ActionType = trigger.ActionType;
                existing.ConfigJson = configJson;
                existing.IsEnabled = trigger.IsEnabled;
                existing.UpdatedAtUtc = now;

                _ = await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
                return existing;
            }

            WorkspaceExternalTrigger created = new()
            {
                Id = trigger.Id == Guid.Empty ? Guid.CreateVersion7() : trigger.Id,
                WorkspaceId = trigger.WorkspaceId,
                Name = normalizedName,
                TriggerSlug = normalizedSlug,
                ActionType = trigger.ActionType,
                ConfigJson = configJson,
                IsEnabled = trigger.IsEnabled,
                CreatedAtUtc = now,
                UpdatedAtUtc = now,
            };

            _ = db.WorkspaceExternalTriggers.Add(created);
            _ = await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            return created;
        }
    }

    /// <inheritdoc/>
    public async ValueTask<bool> DeleteAsync(
        Guid workspaceId,
        Guid triggerId,
        CancellationToken cancellationToken = default)
    {
        StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            int deleted = await db.WorkspaceExternalTriggers
                .Where(x => x.WorkspaceId == workspaceId && x.Id == triggerId)
                .ExecuteDeleteAsync(cancellationToken)
                .ConfigureAwait(false);
            return deleted > 0;
        }
    }

    /// <summary>
    /// Normalizes a trigger slug to trimmed lowercase invariant form.
    /// </summary>
    private static string NormalizeSlug(string slug) => slug.Trim().ToLowerInvariant();
}
