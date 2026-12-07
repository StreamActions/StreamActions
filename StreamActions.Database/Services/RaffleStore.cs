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
using StreamActions.Core.Raffles;
using System.Diagnostics.CodeAnalysis;

namespace StreamActions.Database.Services;

/// <summary>
/// Entity Framework Core implementation of <see cref="IRaffleStore"/>.
/// </summary>
public sealed class RaffleStore : IRaffleStore
{
    /// <summary>
    /// The database context factory.
    /// </summary>
    private readonly IDbContextFactory<StreamActionsDbContext> _dbContextFactory;

    /// <summary>
    /// Initializes a new instance of the <see cref="RaffleStore"/> class.
    /// </summary>
    /// <param name="dbContextFactory">The database context factory.</param>
    public RaffleStore(IDbContextFactory<StreamActionsDbContext> dbContextFactory)
    {
        ArgumentNullException.ThrowIfNull(dbContextFactory);

        this._dbContextFactory = dbContextFactory;
    }

    /// <inheritdoc/>
    public async ValueTask<WorkspaceRaffle?> GetByIdAsync(
        Guid workspaceId,
        Guid raffleId,
        bool includeDetails = true,
        CancellationToken cancellationToken = default)
    {
        StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            IQueryable<WorkspaceRaffle> query = ApplyDetailsInclude(db.WorkspaceRaffles, includeDetails);

            WorkspaceRaffle? entity = await query
                .FirstOrDefaultAsync(x => (x.WorkspaceId == workspaceId) && (x.Id == raffleId), cancellationToken)
                .ConfigureAwait(false);

            return entity is null ? null : CloneRaffle(entity, includeDetails);
        }
    }

    /// <inheritdoc/>
    public async ValueTask<WorkspaceRaffle?> GetBySlugAsync(
        Guid workspaceId,
        string slug,
        bool includeDetails = true,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(slug);

        string normalizedSlug = EngagementSlugHelper.NormalizeSlug(slug, "raffle");

        StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            IQueryable<WorkspaceRaffle> query = ApplyDetailsInclude(db.WorkspaceRaffles, includeDetails);

            WorkspaceRaffle? entity = await query
                .FirstOrDefaultAsync(x => (x.WorkspaceId == workspaceId) && (x.Slug == normalizedSlug), cancellationToken)
                .ConfigureAwait(false);

            return entity is null ? null : CloneRaffle(entity, includeDetails);
        }
    }

    /// <inheritdoc/>
    public async ValueTask<WorkspaceRaffle?> GetPrimaryActiveAsync(
        Guid workspaceId,
        bool includeDetails = true,
        CancellationToken cancellationToken = default)
    {
        StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            IQueryable<WorkspaceRaffle> query = ApplyDetailsInclude(db.WorkspaceRaffles, includeDetails);

            WorkspaceRaffle? entity = await query
                .FirstOrDefaultAsync(
                    x => (x.WorkspaceId == workspaceId)
                        && x.IsPrimary
                        && ((x.Status == EngagementInstanceStatus.Open) || (x.Status == EngagementInstanceStatus.Locked)),
                    cancellationToken)
                .ConfigureAwait(false);

            return entity is null ? null : CloneRaffle(entity, includeDetails);
        }
    }

    /// <inheritdoc/>
    public async ValueTask<IReadOnlyList<WorkspaceRaffle>> ListByWorkspaceAsync(
        Guid workspaceId,
        bool includeClosed = true,
        bool includeDetails = true,
        CancellationToken cancellationToken = default)
    {
        StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            IQueryable<WorkspaceRaffle> query = db.WorkspaceRaffles
                .Where(x => x.WorkspaceId == workspaceId);

            if (!includeClosed)
            {
                query = query.Where(static x => x.Status != EngagementInstanceStatus.Closed);
            }

            query = ApplyDetailsInclude(query, includeDetails);

            List<WorkspaceRaffle> entities = await query
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);

            // Order DateTimeOffset in memory so SQLite queries stay portable.
            return [.. entities
                .OrderByDescending(static x => x.IsPrimary)
                .ThenBy(static x => x.Status)
                .ThenByDescending(static x => x.CreatedAtUtc)
                .Select(x => CloneRaffle(x, includeDetails))];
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
            return await db.WorkspaceRaffles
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
            return await db.WorkspaceRaffles
                .CountAsync(
                    x => (x.WorkspaceId == workspaceId)
                        && ((x.Status == EngagementInstanceStatus.Open) || (x.Status == EngagementInstanceStatus.Locked)),
                    cancellationToken)
                .ConfigureAwait(false);
        }
    }

    /// <inheritdoc/>
    public async ValueTask<WorkspaceRaffle> UpsertRaffleAsync(
        WorkspaceRaffle raffle,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(raffle);

        StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            IDbContextTransaction transaction = await db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
            await using (transaction.ConfigureAwait(false))
            {
                bool isActivePrimary = raffle.IsPrimary
                    && (raffle.Status is EngagementInstanceStatus.Open or EngagementInstanceStatus.Locked);

                if (isActivePrimary)
                {
                    List<WorkspaceRaffle> otherPrimaries = await db.WorkspaceRaffles
                        .AsTracking()
                        .Where(x => (x.WorkspaceId == raffle.WorkspaceId)
                            && (x.Id != raffle.Id)
                            && x.IsPrimary
                            && ((x.Status == EngagementInstanceStatus.Open) || (x.Status == EngagementInstanceStatus.Locked)))
                        .ToListAsync(cancellationToken)
                        .ConfigureAwait(false);

                    foreach (WorkspaceRaffle other in otherPrimaries)
                    {
                        other.IsPrimary = false;
                        other.UpdatedAtUtc = raffle.UpdatedAtUtc;
                    }
                }

                WorkspaceRaffle? existing = await ApplyDetailsInclude(db.WorkspaceRaffles.AsTracking(), includeDetails: true)
                    .FirstOrDefaultAsync(x => (x.WorkspaceId == raffle.WorkspaceId) && (x.Id == raffle.Id), cancellationToken)
                    .ConfigureAwait(false);

                WorkspaceRaffle persisted;
                if (existing is null)
                {
                    persisted = CloneRaffle(raffle, includeDetails: false);
                    if (persisted.Id == Guid.Empty)
                    {
                        persisted.Id = Guid.CreateVersion7();
                    }

                    _ = db.WorkspaceRaffles.Add(persisted);
                }
                else
                {
                    CopyRaffleProperties(raffle, existing);
                    persisted = existing;
                }

                _ = await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
                await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
                return CloneRaffle(persisted, includeDetails: true);
            }
        }
    }

    /// <inheritdoc/>
    public async ValueTask<WorkspaceRaffle?> SetPrimaryAsync(
        Guid workspaceId,
        Guid raffleId,
        DateTimeOffset updatedAtUtc,
        CancellationToken cancellationToken = default)
    {
        StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            IDbContextTransaction transaction = await db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
            await using (transaction.ConfigureAwait(false))
            {
                WorkspaceRaffle? target = await ApplyDetailsInclude(db.WorkspaceRaffles.AsTracking(), includeDetails: true)
                    .FirstOrDefaultAsync(x => (x.WorkspaceId == workspaceId) && (x.Id == raffleId), cancellationToken)
                    .ConfigureAwait(false);

                if (target is null)
                {
                    return null;
                }

                List<WorkspaceRaffle> otherPrimaries = await db.WorkspaceRaffles
                    .AsTracking()
                    .Where(x => (x.WorkspaceId == workspaceId)
                        && (x.Id != raffleId)
                        && x.IsPrimary
                        && ((x.Status == EngagementInstanceStatus.Open) || (x.Status == EngagementInstanceStatus.Locked)))
                    .ToListAsync(cancellationToken)
                    .ConfigureAwait(false);

                foreach (WorkspaceRaffle other in otherPrimaries)
                {
                    other.IsPrimary = false;
                    other.UpdatedAtUtc = updatedAtUtc;
                }

                target.IsPrimary = true;
                target.UpdatedAtUtc = updatedAtUtc;

                _ = await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
                await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
                return CloneRaffle(target, includeDetails: true);
            }
        }
    }

    /// <inheritdoc/>
    public async ValueTask<WorkspaceRaffleEntry> UpsertEntryAsync(
        WorkspaceRaffleEntry entry,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(entry);

        StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            IDbContextTransaction transaction = await db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
            await using (transaction.ConfigureAwait(false))
            {
                WorkspaceRaffleEntry? existing = await db.WorkspaceRaffleEntries
                    .AsTracking()
                    .FirstOrDefaultAsync(
                        x => (x.RaffleId == entry.RaffleId) && (x.ViewerProfileId == entry.ViewerProfileId),
                        cancellationToken)
                    .ConfigureAwait(false);

                WorkspaceRaffleEntry persisted;
                if (existing is null)
                {
                    persisted = CloneEntry(entry);
                    if (persisted.Id == Guid.Empty)
                    {
                        persisted.Id = Guid.CreateVersion7();
                    }

                    _ = db.WorkspaceRaffleEntries.Add(persisted);
                }
                else
                {
                    existing.PlatformId = entry.PlatformId;
                    existing.PlatformUserId = entry.PlatformUserId;
                    existing.DisplayName = entry.DisplayName;
                    existing.PurchasedEntries = entry.PurchasedEntries;
                    existing.BonusEntries = entry.BonusEntries;
                    existing.EffectiveTickets = entry.EffectiveTickets;
                    existing.PointsPaid = entry.PointsPaid;
                    existing.PointsRefunded = entry.PointsRefunded;
                    existing.IsRemovedFromPool = entry.IsRemovedFromPool;
                    existing.UpdatedAtUtc = entry.UpdatedAtUtc;
                    persisted = existing;
                }

                _ = await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
                await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
                return CloneEntry(persisted);
            }
        }
    }

    /// <inheritdoc/>
    public async ValueTask UpdateEntriesAsync(
        IReadOnlyList<WorkspaceRaffleEntry> entries,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(entries);
        if (entries.Count == 0)
        {
            return;
        }

        StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            IDbContextTransaction transaction = await db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
            await using (transaction.ConfigureAwait(false))
            {
                List<Guid> ids = [.. entries.Select(static e => e.Id)];
                Dictionary<Guid, WorkspaceRaffleEntry> trackedById = await db.WorkspaceRaffleEntries
                    .AsTracking()
                    .Where(e => ids.Contains(e.Id))
                    .ToDictionaryAsync(static e => e.Id, cancellationToken)
                    .ConfigureAwait(false);

                foreach (WorkspaceRaffleEntry source in entries)
                {
                    if (trackedById.TryGetValue(source.Id, out WorkspaceRaffleEntry? tracked))
                    {
                        tracked.PurchasedEntries = source.PurchasedEntries;
                        tracked.BonusEntries = source.BonusEntries;
                        tracked.EffectiveTickets = source.EffectiveTickets;
                        tracked.PointsPaid = source.PointsPaid;
                        tracked.PointsRefunded = source.PointsRefunded;
                        tracked.IsRemovedFromPool = source.IsRemovedFromPool;
                        tracked.UpdatedAtUtc = source.UpdatedAtUtc;
                    }
                }

                _ = await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
                await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            }
        }
    }

    /// <inheritdoc/>
    public async ValueTask<WorkspaceRaffleWinner> AddWinnerAsync(
        WorkspaceRaffleWinner winner,
        Guid? removeEntryIdFromPool = null,
        DateTimeOffset? updatedAtUtc = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(winner);

        StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            IDbContextTransaction transaction = await db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
            await using (transaction.ConfigureAwait(false))
            {
                WorkspaceRaffleWinner persisted = CloneWinner(winner);
                if (persisted.Id == Guid.Empty)
                {
                    persisted.Id = Guid.CreateVersion7();
                }

                _ = db.WorkspaceRaffleWinners.Add(persisted);

                if (removeEntryIdFromPool.HasValue && removeEntryIdFromPool.Value != Guid.Empty)
                {
                    WorkspaceRaffleEntry? entry = await db.WorkspaceRaffleEntries
                        .AsTracking()
                        .FirstOrDefaultAsync(x => x.Id == removeEntryIdFromPool.Value, cancellationToken)
                        .ConfigureAwait(false);

                    if (entry is not null)
                    {
                        entry.IsRemovedFromPool = true;
                        entry.UpdatedAtUtc = updatedAtUtc ?? winner.DrawnAtUtc;
                    }
                }

                _ = await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
                await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
                return CloneWinner(persisted);
            }
        }
    }

    /// <inheritdoc/>
    public async ValueTask<IReadOnlyList<WorkspaceRaffleWinner>> ListWinnersByWorkspaceAsync(
        Guid workspaceId,
        CancellationToken cancellationToken = default)
    {
        StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            List<WorkspaceRaffleWinner> winners = await db.WorkspaceRaffleWinners
                .Where(x => x.WorkspaceId == workspaceId)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);

            // Order DateTimeOffset in memory for SQLite compatibility.
            return [.. winners
                .OrderByDescending(static x => x.DrawnAtUtc)
                .ThenByDescending(static x => x.DrawSequence)
                .Select(CloneWinner)];
        }
    }

    /// <inheritdoc/>
    public async ValueTask<IReadOnlyList<WorkspaceRaffleWinner>> GetActiveWinnerWatchesAsync(
        Guid workspaceId,
        Guid viewerProfileId,
        DateTimeOffset utcNow,
        CancellationToken cancellationToken = default)
    {
        if (workspaceId == Guid.Empty || viewerProfileId == Guid.Empty)
        {
            return [];
        }

        StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            // Filter non-null in SQL and compare DateTimeOffset deadlines in memory for SQLite compatibility.
            List<WorkspaceRaffleWinner> candidates = await db.WorkspaceRaffleWinners
                .Where(x => (x.WorkspaceId == workspaceId)
                    && (x.ViewerProfileId == viewerProfileId)
                    && (x.ClaimDeadlineUtc != null))
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);

            return [.. candidates
                .Where(x => x.ClaimDeadlineUtc!.Value > utcNow)
                .OrderByDescending(static x => x.DrawnAtUtc)
                .Select(CloneWinner)];
        }
    }

    /// <inheritdoc/>
    public async ValueTask<(bool Updated, WorkspaceRaffleWinner? Winner)> RecordWinnerClaimAsync(
        Guid workspaceId,
        Guid winnerId,
        DateTimeOffset claimedAtUtc,
        string claimedPlatformId,
        string claimedMessage,
        CancellationToken cancellationToken = default)
    {
        StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            IDbContextTransaction transaction = await db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
            await using (transaction.ConfigureAwait(false))
            {
                WorkspaceRaffleWinner? winner = await db.WorkspaceRaffleWinners
                    .AsTracking()
                    .FirstOrDefaultAsync(x => (x.WorkspaceId == workspaceId) && (x.Id == winnerId), cancellationToken)
                    .ConfigureAwait(false);

                if (winner is null)
                {
                    return (false, null);
                }

                if (winner.ClaimedAtUtc.HasValue)
                {
                    return (false, CloneWinner(winner));
                }

                winner.ClaimedAtUtc = claimedAtUtc;
                winner.ClaimedPlatformId = claimedPlatformId;
                winner.ClaimedMessage = claimedMessage;

                _ = await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
                await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
                return (true, CloneWinner(winner));
            }
        }
    }

    /// <inheritdoc/>
    public async ValueTask<bool> DeleteRaffleAsync(
        Guid workspaceId,
        Guid raffleId,
        CancellationToken cancellationToken = default)
    {
        StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            IDbContextTransaction transaction = await db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
            await using (transaction.ConfigureAwait(false))
            {
                WorkspaceRaffle? target = await ApplyDetailsInclude(db.WorkspaceRaffles.AsTracking(), includeDetails: true)
                    .FirstOrDefaultAsync(x => (x.WorkspaceId == workspaceId) && (x.Id == raffleId), cancellationToken)
                    .ConfigureAwait(false);

                if (target is null)
                {
                    return false;
                }

                _ = db.WorkspaceRaffles.Remove(target);
                _ = await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
                await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
                return true;
            }
        }
    }

    /// <inheritdoc/>
    public async ValueTask<IReadOnlyList<WorkspaceRaffle>> GetOpenRafflesWithDueTimersAsync(
        DateTimeOffset utcNow,
        CancellationToken cancellationToken = default)
    {
        StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            // Filter non-null in SQL and compare DateTimeOffset deadlines in memory for SQLite compatibility.
            List<WorkspaceRaffle> openWithDeadline = await ApplyDetailsInclude(
                    db.WorkspaceRaffles.Where(static x => (x.Status == EngagementInstanceStatus.Open) && (x.ClosesAtUtc != null)),
                    includeDetails: true)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);

            List<WorkspaceRaffle> due = [];
            foreach (WorkspaceRaffle raffle in openWithDeadline)
            {
                DateTimeOffset closesAt = raffle.ClosesAtUtc!.Value;
                bool isExpired = closesAt <= utcNow;
                bool warningDue = raffle.WarningBeforeCloseSeconds is > 0
                    && !raffle.CloseWarningSentAtUtc.HasValue
                    && (closesAt - utcNow) > TimeSpan.Zero
                    && (closesAt - utcNow) <= TimeSpan.FromSeconds(raffle.WarningBeforeCloseSeconds.Value);

                if (isExpired || warningDue)
                {
                    due.Add(CloneRaffle(raffle, includeDetails: true));
                }
            }

            return due;
        }
    }

    /// <inheritdoc/>
    [SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase", Justification = "StreamActions normalizes platform and user identifiers to lowercase invariant.")]
    public async ValueTask<bool> HasActiveEntryAsync(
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
                from entry in db.WorkspaceRaffleEntries
                join raffle in db.WorkspaceRaffles on entry.RaffleId equals raffle.Id
                where (entry.WorkspaceId == workspaceId)
                    && ((raffle.Status == EngagementInstanceStatus.Open) || (raffle.Status == EngagementInstanceStatus.Locked))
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
    /// Applies split-query includes for <see cref="WorkspaceRaffle.Entries"/> and <see cref="WorkspaceRaffle.Winners"/> when requested.
    /// </summary>
    private static IQueryable<WorkspaceRaffle> ApplyDetailsInclude(
        IQueryable<WorkspaceRaffle> query,
        bool includeDetails) =>
        includeDetails
            ? query.Include(static x => x.Entries).Include(static x => x.Winners).AsSplitQuery()
            : query;

    /// <summary>
    /// Creates a detached clone of <paramref name="source"/>.
    /// </summary>
    private static WorkspaceRaffle CloneRaffle(WorkspaceRaffle source, bool includeDetails)
    {
        WorkspaceRaffle clone = new()
        {
            Id = source.Id,
            WorkspaceId = source.WorkspaceId,
            Title = source.Title,
            Slug = source.Slug,
            IsPrimary = source.IsPrimary,
            Status = source.Status,
            Keyword = source.Keyword,
            EligibilityRulesJson = source.EligibilityRulesJson,
            EntryCostPoints = source.EntryCostPoints,
            MaxEntriesPerViewer = source.MaxEntriesPerViewer,
            MaxTotalTicketsPerViewer = source.MaxTotalTicketsPerViewer,
            RefundOnCancelBeforeDraw = source.RefundOnCancelBeforeDraw,
            WeightStackingMode = source.WeightStackingMode,
            WeightRulesJson = source.WeightRulesJson,
            RemoveWinnerOnRedraw = source.RemoveWinnerOnRedraw,
            RepeatWinnerCooldownHours = source.RepeatWinnerCooldownHours,
            RepeatWinnerCooldownRaffles = source.RepeatWinnerCooldownRaffles,
            AllowRepeatWinnersOverride = source.AllowRepeatWinnersOverride,
            WinnerClaimTimeoutSeconds = source.WinnerClaimTimeoutSeconds,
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

        if (includeDetails)
        {
            foreach (WorkspaceRaffleEntry entry in source.Entries.OrderBy(static e => e.EnteredAtUtc))
            {
                clone.Entries.Add(CloneEntry(entry));
            }

            foreach (WorkspaceRaffleWinner winner in source.Winners.OrderBy(static w => w.DrawSequence))
            {
                clone.Winners.Add(CloneWinner(winner));
            }
        }

        return clone;
    }

    /// <summary>
    /// Creates a detached clone of <paramref name="source"/>.
    /// </summary>
    private static WorkspaceRaffleEntry CloneEntry(WorkspaceRaffleEntry source) => new()
    {
        Id = source.Id,
        WorkspaceId = source.WorkspaceId,
        RaffleId = source.RaffleId,
        ViewerProfileId = source.ViewerProfileId,
        PlatformId = source.PlatformId,
        PlatformUserId = source.PlatformUserId,
        DisplayName = source.DisplayName,
        PurchasedEntries = source.PurchasedEntries,
        BonusEntries = source.BonusEntries,
        EffectiveTickets = source.EffectiveTickets,
        PointsPaid = source.PointsPaid,
        PointsRefunded = source.PointsRefunded,
        IsRemovedFromPool = source.IsRemovedFromPool,
        EnteredAtUtc = source.EnteredAtUtc,
        UpdatedAtUtc = source.UpdatedAtUtc,
    };

    /// <summary>
    /// Creates a detached clone of <paramref name="source"/>.
    /// </summary>
    private static WorkspaceRaffleWinner CloneWinner(WorkspaceRaffleWinner source) => new()
    {
        Id = source.Id,
        WorkspaceId = source.WorkspaceId,
        RaffleId = source.RaffleId,
        ViewerProfileId = source.ViewerProfileId,
        PlatformId = source.PlatformId,
        PlatformUserId = source.PlatformUserId,
        DisplayName = source.DisplayName,
        DrawSequence = source.DrawSequence,
        IsReroll = source.IsReroll,
        ClaimDeadlineUtc = source.ClaimDeadlineUtc,
        ClaimedAtUtc = source.ClaimedAtUtc,
        ClaimedPlatformId = source.ClaimedPlatformId,
        ClaimedMessage = source.ClaimedMessage,
        DrawnAtUtc = source.DrawnAtUtc,
    };

    /// <summary>
    /// Copies mutable scalar raffle properties from <paramref name="source"/> onto <paramref name="target"/>.
    /// </summary>
    private static void CopyRaffleProperties(WorkspaceRaffle source, WorkspaceRaffle target)
    {
        target.Title = source.Title;
        target.Slug = source.Slug;
        target.IsPrimary = source.IsPrimary;
        target.Status = source.Status;
        target.Keyword = source.Keyword;
        target.EligibilityRulesJson = source.EligibilityRulesJson;
        target.EntryCostPoints = source.EntryCostPoints;
        target.MaxEntriesPerViewer = source.MaxEntriesPerViewer;
        target.MaxTotalTicketsPerViewer = source.MaxTotalTicketsPerViewer;
        target.RefundOnCancelBeforeDraw = source.RefundOnCancelBeforeDraw;
        target.WeightStackingMode = source.WeightStackingMode;
        target.WeightRulesJson = source.WeightRulesJson;
        target.RemoveWinnerOnRedraw = source.RemoveWinnerOnRedraw;
        target.RepeatWinnerCooldownHours = source.RepeatWinnerCooldownHours;
        target.RepeatWinnerCooldownRaffles = source.RepeatWinnerCooldownRaffles;
        target.AllowRepeatWinnersOverride = source.AllowRepeatWinnersOverride;
        target.WinnerClaimTimeoutSeconds = source.WinnerClaimTimeoutSeconds;
        target.AutoCloseDurationSeconds = source.AutoCloseDurationSeconds;
        target.ClosesAtUtc = source.ClosesAtUtc;
        target.PausedRemainingSeconds = source.PausedRemainingSeconds;
        target.WarningBeforeCloseSeconds = source.WarningBeforeCloseSeconds;
        target.CloseWarningSentAtUtc = source.CloseWarningSentAtUtc;
        target.AnnounceOnAutoClose = source.AnnounceOnAutoClose;
        target.UpdatedAtUtc = source.UpdatedAtUtc;
        target.ClosedAtUtc = source.ClosedAtUtc;
    }
}

