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
using Microsoft.EntityFrameworkCore.Storage;
using StreamActions.Core.Engagement;
using StreamActions.Core.Entities.Features;
using StreamActions.Core.Queues;
using System.Diagnostics.CodeAnalysis;

namespace StreamActions.Database.Services;

/// <summary>
/// Entity Framework Core implementation of <see cref="IViewerQueueStore"/>.
/// </summary>
public sealed class ViewerQueueStore : IViewerQueueStore
{
    /// <summary>
    /// The database context factory.
    /// </summary>
    private readonly IDbContextFactory<StreamActionsDbContext> _dbContextFactory;

    /// <summary>
    /// Initializes a new instance of the <see cref="ViewerQueueStore"/> class.
    /// </summary>
    /// <param name="dbContextFactory">The database context factory.</param>
    public ViewerQueueStore(IDbContextFactory<StreamActionsDbContext> dbContextFactory)
    {
        ArgumentNullException.ThrowIfNull(dbContextFactory);

        this._dbContextFactory = dbContextFactory;
    }

    /// <inheritdoc/>
    public async ValueTask<WorkspaceViewerQueue?> GetByIdAsync(
        Guid workspaceId,
        Guid queueId,
        bool includeEntries = true,
        CancellationToken cancellationToken = default)
    {
        StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            IQueryable<WorkspaceViewerQueue> query = db.WorkspaceViewerQueues;
            if (includeEntries)
            {
                query = query.Include(static x => x.Entries);
            }

            WorkspaceViewerQueue? entity = await query
                .FirstOrDefaultAsync(x => (x.WorkspaceId == workspaceId) && (x.Id == queueId), cancellationToken)
                .ConfigureAwait(false);

            return entity is null ? null : CloneQueue(entity, includeEntries);
        }
    }

    /// <inheritdoc/>
    public async ValueTask<WorkspaceViewerQueue?> GetBySlugAsync(
        Guid workspaceId,
        string slug,
        bool includeEntries = true,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(slug);

        string normalizedSlug = EngagementSlugHelper.NormalizeSlug(slug, "queue");

        StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            IQueryable<WorkspaceViewerQueue> query = db.WorkspaceViewerQueues;
            if (includeEntries)
            {
                query = query.Include(static x => x.Entries);
            }

            WorkspaceViewerQueue? entity = await query
                .FirstOrDefaultAsync(x => (x.WorkspaceId == workspaceId) && (x.Slug == normalizedSlug), cancellationToken)
                .ConfigureAwait(false);

            return entity is null ? null : CloneQueue(entity, includeEntries);
        }
    }

    /// <inheritdoc/>
    public async ValueTask<WorkspaceViewerQueue?> GetPrimaryActiveAsync(
        Guid workspaceId,
        bool includeEntries = true,
        CancellationToken cancellationToken = default)
    {
        StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            IQueryable<WorkspaceViewerQueue> query = db.WorkspaceViewerQueues;
            if (includeEntries)
            {
                query = query.Include(static x => x.Entries);
            }

            WorkspaceViewerQueue? entity = await query
                .FirstOrDefaultAsync(
                    x => (x.WorkspaceId == workspaceId)
                        && x.IsPrimary
                        && ((x.Status == EngagementInstanceStatus.Open) || (x.Status == EngagementInstanceStatus.Locked)),
                    cancellationToken)
                .ConfigureAwait(false);

            return entity is null ? null : CloneQueue(entity, includeEntries);
        }
    }

    /// <inheritdoc/>
    public async ValueTask<IReadOnlyList<WorkspaceViewerQueue>> ListByWorkspaceAsync(
        Guid workspaceId,
        bool includeClosed = true,
        bool includeEntries = true,
        CancellationToken cancellationToken = default)
    {
        StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            IQueryable<WorkspaceViewerQueue> query = db.WorkspaceViewerQueues
                .Where(x => x.WorkspaceId == workspaceId);

            if (!includeClosed)
            {
                query = query.Where(static x => x.Status != EngagementInstanceStatus.Closed);
            }

            if (includeEntries)
            {
                query = query.Include(static x => x.Entries);
            }

            List<WorkspaceViewerQueue> entities = await query
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);

            return [.. entities
                .OrderByDescending(static x => x.IsPrimary)
                .ThenBy(static x => x.Status)
                .ThenByDescending(static x => x.CreatedAtUtc)
                .Select(x => CloneQueue(x, includeEntries))];
        }
    }

    /// <inheritdoc/>
    public async ValueTask<IReadOnlyList<string>> GetExistingSlugsAsync(
        Guid workspaceId,
        CancellationToken cancellationToken = default)
    {
        StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            return await db.WorkspaceViewerQueues
                .Where(x => x.WorkspaceId == workspaceId)
                .Select(static x => x.Slug)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);
        }
    }

    /// <inheritdoc/>
    public async ValueTask<int> CountActiveAsync(
        Guid workspaceId,
        CancellationToken cancellationToken = default)
    {
        StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            return await db.WorkspaceViewerQueues
                .CountAsync(
                    x => (x.WorkspaceId == workspaceId)
                        && ((x.Status == EngagementInstanceStatus.Open) || (x.Status == EngagementInstanceStatus.Locked)),
                    cancellationToken)
                .ConfigureAwait(false);
        }
    }

    /// <inheritdoc/>
    public async ValueTask<WorkspaceViewerQueue> UpsertQueueAsync(
        WorkspaceViewerQueue queue,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(queue);

        StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            IDbContextTransaction transaction = await db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
            await using (transaction.ConfigureAwait(false))
            {
                bool isActivePrimary = queue.IsPrimary
                    && (queue.Status is EngagementInstanceStatus.Open or EngagementInstanceStatus.Locked);

                if (isActivePrimary)
                {
                    List<WorkspaceViewerQueue> otherPrimaries = await db.WorkspaceViewerQueues
                        .AsTracking()
                        .Where(x => (x.WorkspaceId == queue.WorkspaceId)
                            && (x.Id != queue.Id)
                            && x.IsPrimary
                            && ((x.Status == EngagementInstanceStatus.Open) || (x.Status == EngagementInstanceStatus.Locked)))
                        .ToListAsync(cancellationToken)
                        .ConfigureAwait(false);

                    foreach (WorkspaceViewerQueue other in otherPrimaries)
                    {
                        other.IsPrimary = false;
                        other.UpdatedAtUtc = queue.UpdatedAtUtc;
                    }
                }

                WorkspaceViewerQueue? existing = await db.WorkspaceViewerQueues
                    .AsTracking()
                    .Include(static x => x.Entries)
                    .FirstOrDefaultAsync(x => (x.WorkspaceId == queue.WorkspaceId) && (x.Id == queue.Id), cancellationToken)
                    .ConfigureAwait(false);

                WorkspaceViewerQueue persisted;
                if (existing is null)
                {
                    persisted = CloneQueue(queue, includeEntries: false);
                    if (persisted.Id == Guid.Empty)
                    {
                        persisted.Id = Guid.CreateVersion7();
                    }

                    _ = db.WorkspaceViewerQueues.Add(persisted);
                }
                else
                {
                    CopyQueueProperties(queue, existing);
                    persisted = existing;
                }

                _ = await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
                await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
                return CloneQueue(persisted, includeEntries: true);
            }
        }
    }

    /// <inheritdoc/>
    public async ValueTask<WorkspaceViewerQueue?> SetPrimaryAsync(
        Guid workspaceId,
        Guid queueId,
        DateTimeOffset updatedAtUtc,
        CancellationToken cancellationToken = default)
    {
        StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            IDbContextTransaction transaction = await db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
            await using (transaction.ConfigureAwait(false))
            {
                WorkspaceViewerQueue? target = await db.WorkspaceViewerQueues
                    .AsTracking()
                    .Include(static x => x.Entries)
                    .FirstOrDefaultAsync(x => (x.WorkspaceId == workspaceId) && (x.Id == queueId), cancellationToken)
                    .ConfigureAwait(false);

                if (target is null)
                {
                    return null;
                }

                List<WorkspaceViewerQueue> otherPrimaries = await db.WorkspaceViewerQueues
                    .AsTracking()
                    .Where(x => (x.WorkspaceId == workspaceId)
                        && (x.Id != queueId)
                        && x.IsPrimary
                        && ((x.Status == EngagementInstanceStatus.Open) || (x.Status == EngagementInstanceStatus.Locked)))
                    .ToListAsync(cancellationToken)
                    .ConfigureAwait(false);

                foreach (WorkspaceViewerQueue other in otherPrimaries)
                {
                    other.IsPrimary = false;
                    other.UpdatedAtUtc = updatedAtUtc;
                }

                target.IsPrimary = true;
                target.UpdatedAtUtc = updatedAtUtc;

                _ = await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
                await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
                return CloneQueue(target, includeEntries: true);
            }
        }
    }

    /// <inheritdoc/>
    public async ValueTask<WorkspaceViewerQueueEntry> AddEntryAsync(
        WorkspaceViewerQueueEntry entry,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(entry);

        WorkspaceViewerQueueEntry entity = CloneEntry(entry);
        if (entity.Id == Guid.Empty)
        {
            entity.Id = Guid.CreateVersion7();
        }

        StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            _ = db.WorkspaceViewerQueueEntries.Add(entity);
            _ = await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            return CloneEntry(entity);
        }
    }

    /// <inheritdoc/>
    public async ValueTask<WorkspaceViewerQueueEntry> UpdateEntryAsync(
        WorkspaceViewerQueueEntry entry,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(entry);

        StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            WorkspaceViewerQueueEntry existing = await db.WorkspaceViewerQueueEntries
                .AsTracking()
                .FirstOrDefaultAsync(x => (x.QueueId == entry.QueueId) && (x.Id == entry.Id), cancellationToken)
                .ConfigureAwait(false)
                ?? throw new InvalidOperationException($"Queue entry '{entry.Id}' was not found.");

            CopyEntryProperties(entry, existing);
            _ = await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            return CloneEntry(existing);
        }
    }

    /// <inheritdoc/>
    public async ValueTask UpdateEntriesAsync(
        IReadOnlyList<WorkspaceViewerQueueEntry> entries,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(entries);

        if (entries.Count == 0)
        {
            return;
        }

        HashSet<Guid> ids = [.. entries.Select(static e => e.Id)];
        Dictionary<Guid, WorkspaceViewerQueueEntry> incomingById = entries.ToDictionary(static e => e.Id);

        StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            List<WorkspaceViewerQueueEntry> existingRows = await db.WorkspaceViewerQueueEntries
                .AsTracking()
                .Where(x => ids.Contains(x.Id))
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);

            foreach (WorkspaceViewerQueueEntry row in existingRows)
            {
                if (incomingById.TryGetValue(row.Id, out WorkspaceViewerQueueEntry? updated))
                {
                    CopyEntryProperties(updated, row);
                }
            }

            _ = await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    /// <inheritdoc/>
    public async ValueTask<IReadOnlyList<WorkspaceViewerQueue>> GetOpenQueuesWithDueTimersAsync(
        DateTimeOffset utcNow,
        CancellationToken cancellationToken = default)
    {
        StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            // Filter DateTimeOffset deadlines client-side because EF Core SQLite cannot translate DateTimeOffset ordering comparisons.
            List<WorkspaceViewerQueue> openWithDeadline = await db.WorkspaceViewerQueues
                .Where(static x => (x.Status == EngagementInstanceStatus.Open) && (x.ClosesAtUtc != null))
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);

            List<WorkspaceViewerQueue> due = [];
            foreach (WorkspaceViewerQueue queue in openWithDeadline)
            {
                DateTimeOffset closesAt = queue.ClosesAtUtc!.Value;
                bool isExpired = closesAt <= utcNow;
                bool warningDue = queue.WarningBeforeCloseSeconds is > 0
                    && !queue.CloseWarningSentAtUtc.HasValue
                    && (closesAt - utcNow) > TimeSpan.Zero
                    && (closesAt - utcNow) <= TimeSpan.FromSeconds(queue.WarningBeforeCloseSeconds.Value);

                if (isExpired || warningDue)
                {
                    due.Add(CloneQueue(queue, includeEntries: false));
                }
            }

            return due;
        }
    }

    /// <inheritdoc/>
    public async ValueTask<IReadOnlyList<WorkspaceViewerQueue>> GetAutoActivateCandidatesAsync(
        Guid workspaceId,
        CancellationToken cancellationToken = default)
    {
        StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            List<WorkspaceViewerQueue> candidates = await db.WorkspaceViewerQueues
                .Where(x => (x.WorkspaceId == workspaceId)
                    && (x.Status == EngagementInstanceStatus.Draft)
                    && x.AutoActivateOnCategoryMatch)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);

            return [.. candidates.Select(static x => CloneQueue(x, includeEntries: false))];
        }
    }

    /// <inheritdoc/>
    [SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase", Justification = "StreamActions normalizes platform and user identifiers to lowercase invariant.")]
    public async ValueTask<bool> HasActiveWaitingEntryAsync(
        Guid workspaceId,
        Guid viewerProfileId,
        string? platformId = null,
        string? platformUserId = null,
        CancellationToken cancellationToken = default)
    {
        bool hasProfileId = viewerProfileId != Guid.Empty;
        string normalizedPlatform = string.IsNullOrWhiteSpace(platformId)
            ? string.Empty
            : platformId.Trim().ToLowerInvariant();
        string normalizedUserId = string.IsNullOrWhiteSpace(platformUserId)
            ? string.Empty
            : platformUserId.Trim().ToLowerInvariant();
        bool hasPlatformIdentity = !string.IsNullOrEmpty(normalizedPlatform) && !string.IsNullOrEmpty(normalizedUserId);

        if (!hasProfileId && !hasPlatformIdentity)
        {
            return false;
        }

        StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            return await (
                from entry in db.WorkspaceViewerQueueEntries
                join queue in db.WorkspaceViewerQueues on entry.QueueId equals queue.Id
                where (entry.WorkspaceId == workspaceId)
                    && (entry.Status == ViewerQueueEntryStatus.Waiting)
                    && ((queue.Status == EngagementInstanceStatus.Open) || (queue.Status == EngagementInstanceStatus.Locked))
                    && ((hasProfileId && (entry.ViewerProfileId == viewerProfileId))
                        || (hasPlatformIdentity
                            && (entry.PlatformId == normalizedPlatform)
                            && (entry.PlatformUserId == normalizedUserId)))
                select entry.Id)
                .AnyAsync(cancellationToken)
                .ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Creates a detached clone of <paramref name="source"/>, ordering entries by FIFO <see cref="WorkspaceViewerQueueEntry.Position"/>.
    /// </summary>
    /// <param name="source">The source queue entity.</param>
    /// <param name="includeEntries">Whether to clone the <see cref="WorkspaceViewerQueue.Entries"/> collection.</param>
    /// <returns>A detached <see cref="WorkspaceViewerQueue"/> snapshot.</returns>
    private static WorkspaceViewerQueue CloneQueue(WorkspaceViewerQueue source, bool includeEntries)
    {
        WorkspaceViewerQueue clone = new()
        {
            Id = source.Id,
            WorkspaceId = source.WorkspaceId,
            Title = source.Title,
            Slug = source.Slug,
            IsPrimary = source.IsPrimary,
            Status = source.Status,
            EligibilityRulesJson = source.EligibilityRulesJson,
            MaxSize = source.MaxSize,
            EntryCostPoints = source.EntryCostPoints,
            RefundOnLeave = source.RefundOnLeave,
            RefundOnCancel = source.RefundOnCancel,
            BoundGameCategory = source.BoundGameCategory,
            NormalizedBoundGameCategory = source.NormalizedBoundGameCategory,
            BoundPlatformCategoryId = source.BoundPlatformCategoryId,
            AutoActivateOnCategoryMatch = source.AutoActivateOnCategoryMatch,
            PromoteToPrimaryOnAutoActivate = source.PromoteToPrimaryOnAutoActivate,
            AutoCloseDurationSeconds = source.AutoCloseDurationSeconds,
            ClosesAtUtc = source.ClosesAtUtc,
            PausedRemainingSeconds = source.PausedRemainingSeconds,
            WarningBeforeCloseSeconds = source.WarningBeforeCloseSeconds,
            CloseWarningSentAtUtc = source.CloseWarningSentAtUtc,
            AnnounceOnAutoClose = source.AnnounceOnAutoClose,
            CreatedAtUtc = source.CreatedAtUtc,
            UpdatedAtUtc = source.UpdatedAtUtc,
            ClosedAtUtc = source.ClosedAtUtc,
        };

        if (includeEntries)
        {
            foreach (WorkspaceViewerQueueEntry entry in source.Entries.OrderBy(static e => e.Position).ThenBy(static e => e.JoinedAtUtc))
            {
                clone.Entries.Add(CloneEntry(entry));
            }
        }

        return clone;
    }

    /// <summary>
    /// Creates a detached clone of <paramref name="source"/>.
    /// </summary>
    /// <param name="source">The source queue entry.</param>
    /// <returns>A detached <see cref="WorkspaceViewerQueueEntry"/> snapshot.</returns>
    private static WorkspaceViewerQueueEntry CloneEntry(WorkspaceViewerQueueEntry source) => new()
    {
        Id = source.Id,
        WorkspaceId = source.WorkspaceId,
        QueueId = source.QueueId,
        ViewerProfileId = source.ViewerProfileId,
        PlatformId = source.PlatformId,
        PlatformUserId = source.PlatformUserId,
        DisplayName = source.DisplayName,
        Note = source.Note,
        Status = source.Status,
        Position = source.Position,
        PointsPaid = source.PointsPaid,
        PointsRefunded = source.PointsRefunded,
        JoinedAtUtc = source.JoinedAtUtc,
        PickedAtUtc = source.PickedAtUtc,
        UpdatedAtUtc = source.UpdatedAtUtc,
    };

    /// <summary>
    /// Copies mutable queue scalar properties from <paramref name="source"/> onto <paramref name="target"/>.
    /// </summary>
    /// <param name="source">The source queue.</param>
    /// <param name="target">The tracked target queue entity.</param>
    private static void CopyQueueProperties(WorkspaceViewerQueue source, WorkspaceViewerQueue target)
    {
        target.Title = source.Title;
        target.Slug = source.Slug;
        target.IsPrimary = source.IsPrimary;
        target.Status = source.Status;
        target.EligibilityRulesJson = source.EligibilityRulesJson;
        target.MaxSize = source.MaxSize;
        target.EntryCostPoints = source.EntryCostPoints;
        target.RefundOnLeave = source.RefundOnLeave;
        target.RefundOnCancel = source.RefundOnCancel;
        target.BoundGameCategory = source.BoundGameCategory;
        target.NormalizedBoundGameCategory = source.NormalizedBoundGameCategory;
        target.BoundPlatformCategoryId = source.BoundPlatformCategoryId;
        target.AutoActivateOnCategoryMatch = source.AutoActivateOnCategoryMatch;
        target.PromoteToPrimaryOnAutoActivate = source.PromoteToPrimaryOnAutoActivate;
        target.AutoCloseDurationSeconds = source.AutoCloseDurationSeconds;
        target.ClosesAtUtc = source.ClosesAtUtc;
        target.PausedRemainingSeconds = source.PausedRemainingSeconds;
        target.WarningBeforeCloseSeconds = source.WarningBeforeCloseSeconds;
        target.CloseWarningSentAtUtc = source.CloseWarningSentAtUtc;
        target.AnnounceOnAutoClose = source.AnnounceOnAutoClose;
        target.UpdatedAtUtc = source.UpdatedAtUtc;
        target.ClosedAtUtc = source.ClosedAtUtc;
    }

    /// <summary>
    /// Copies mutable entry properties from <paramref name="source"/> onto <paramref name="target"/>.
    /// </summary>
    /// <param name="source">The source entry.</param>
    /// <param name="target">The tracked target entry entity.</param>
    private static void CopyEntryProperties(WorkspaceViewerQueueEntry source, WorkspaceViewerQueueEntry target)
    {
        target.ViewerProfileId = source.ViewerProfileId;
        target.DisplayName = source.DisplayName;
        target.Note = source.Note;
        target.Status = source.Status;
        target.Position = source.Position;
        target.PointsPaid = source.PointsPaid;
        target.PointsRefunded = source.PointsRefunded;
        target.PickedAtUtc = source.PickedAtUtc;
        target.UpdatedAtUtc = source.UpdatedAtUtc;
    }
}
