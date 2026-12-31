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
using StreamActions.Core.Betting;
using StreamActions.Core.Engagement;
using StreamActions.Core.Entities.Features;
using System.Diagnostics.CodeAnalysis;

namespace StreamActions.Database.Services;

/// <summary>
/// Entity Framework Core implementation of <see cref="IBettingStore"/>.
/// </summary>
public sealed class BettingStore : IBettingStore
{
    /// <summary>
    /// The database context factory.
    /// </summary>
    private readonly IDbContextFactory<StreamActionsDbContext> _dbContextFactory;

    /// <summary>
    /// Initializes a new instance of the <see cref="BettingStore"/> class.
    /// </summary>
    /// <param name="dbContextFactory">The database context factory.</param>
    public BettingStore(IDbContextFactory<StreamActionsDbContext> dbContextFactory)
    {
        ArgumentNullException.ThrowIfNull(dbContextFactory);

        this._dbContextFactory = dbContextFactory;
    }

    /// <inheritdoc/>
    public async ValueTask<WorkspaceBettingPool?> GetByIdAsync(
        Guid workspaceId,
        Guid poolId,
        bool includeDetails = true,
        CancellationToken cancellationToken = default)
    {
        StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            IQueryable<WorkspaceBettingPool> query = ApplyDetailsInclude(db.WorkspaceBettingPools, includeDetails);

            WorkspaceBettingPool? entity = await query
                .FirstOrDefaultAsync(x => (x.WorkspaceId == workspaceId) && (x.Id == poolId), cancellationToken)
                .ConfigureAwait(false);

            return entity is null ? null : ClonePool(entity, includeDetails);
        }
    }

    /// <inheritdoc/>
    public async ValueTask<WorkspaceBettingPool?> GetBySlugAsync(
        Guid workspaceId,
        string slug,
        bool includeDetails = true,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(slug);

        string normalizedSlug = EngagementSlugHelper.NormalizeSlug(slug, "bet");

        StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            IQueryable<WorkspaceBettingPool> query = ApplyDetailsInclude(db.WorkspaceBettingPools, includeDetails);

            WorkspaceBettingPool? entity = await query
                .FirstOrDefaultAsync(x => (x.WorkspaceId == workspaceId) && (x.Slug == normalizedSlug), cancellationToken)
                .ConfigureAwait(false);

            return entity is null ? null : ClonePool(entity, includeDetails);
        }
    }

    /// <inheritdoc/>
    public async ValueTask<WorkspaceBettingPool?> GetActivePoolAsync(
        Guid workspaceId,
        bool includeDetails = true,
        CancellationToken cancellationToken = default)
    {
        StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            IQueryable<WorkspaceBettingPool> query = ApplyDetailsInclude(
                db.WorkspaceBettingPools.Where(x => (x.WorkspaceId == workspaceId)
                    && ((x.Status == BettingPoolStatus.Open) || (x.Status == BettingPoolStatus.Locked))),
                includeDetails);

            // Order DateTimeOffset client-side so SQLite never receives an untranslatable ORDER BY DateTimeOffset.
            List<WorkspaceBettingPool> candidates = await query
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);

            WorkspaceBettingPool? latest = candidates
                .OrderBy(static x => x.Status)
                .ThenByDescending(static x => x.CreatedAtUtc)
                .FirstOrDefault();

            return latest is null ? null : ClonePool(latest, includeDetails);
        }
    }

    /// <inheritdoc/>
    public async ValueTask<IReadOnlyList<WorkspaceBettingPool>> ListPoolsAsync(
        Guid workspaceId,
        bool includeClosed = true,
        bool includeDetails = true,
        CancellationToken cancellationToken = default)
    {
        StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            IQueryable<WorkspaceBettingPool> query = db.WorkspaceBettingPools
                .Where(x => x.WorkspaceId == workspaceId);

            if (!includeClosed)
            {
                query = query.Where(static x => (x.Status == BettingPoolStatus.Open) || (x.Status == BettingPoolStatus.Locked));
            }

            query = ApplyDetailsInclude(query, includeDetails);

            List<WorkspaceBettingPool> entities = await query
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);

            return [.. entities
                .OrderBy(static x => x.Status)
                .ThenByDescending(static x => x.CreatedAtUtc)
                .Select(x => ClonePool(x, includeDetails))];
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
            return await db.WorkspaceBettingPools
                .Where(x => x.WorkspaceId == workspaceId)
                .Select(static x => x.Slug)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);
        }
    }

    /// <inheritdoc/>
    public async ValueTask<WorkspaceBettingPool> UpsertPoolAsync(
        WorkspaceBettingPool pool,
        bool replaceOptions = false,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(pool);

        StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            IDbContextTransaction transaction = await db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
            await using (transaction.ConfigureAwait(false))
            {
                WorkspaceBettingPool? existing = await ApplyDetailsInclude(db.WorkspaceBettingPools.AsTracking(), includeDetails: true)
                    .FirstOrDefaultAsync(x => x.Id == pool.Id, cancellationToken)
                    .ConfigureAwait(false);

                WorkspaceBettingPool persisted;
                if (existing is null)
                {
                    persisted = ClonePool(pool, includeDetails: true);
                    if (persisted.Id == Guid.Empty)
                    {
                        persisted.Id = Guid.CreateVersion7();
                    }

                    foreach (WorkspaceBettingOption option in persisted.Options)
                    {
                        if (option.Id == Guid.Empty)
                        {
                            option.Id = Guid.CreateVersion7();
                        }

                        option.PoolId = persisted.Id;
                        option.WorkspaceId = persisted.WorkspaceId;
                    }

                    _ = db.WorkspaceBettingPools.Add(persisted);
                }
                else
                {
                    existing.Title = pool.Title;
                    existing.Slug = pool.Slug;
                    existing.Status = pool.Status;
                    existing.PayoutMode = pool.PayoutMode;
                    existing.MinBetPoints = pool.MinBetPoints;
                    existing.MaxBetPoints = pool.MaxBetPoints;
                    existing.LockDurationSeconds = pool.LockDurationSeconds;
                    existing.LocksAtUtc = pool.LocksAtUtc;
                    existing.WinningOptionId = pool.WinningOptionId;
                    existing.UpdatedAtUtc = pool.UpdatedAtUtc;
                    existing.LockedAtUtc = pool.LockedAtUtc;
                    existing.ResolvedAtUtc = pool.ResolvedAtUtc;

                    if (replaceOptions)
                    {
                        if (existing.Wagers.Count > 0)
                        {
                            db.WorkspaceBettingWagers.RemoveRange(existing.Wagers);
                            existing.Wagers.Clear();
                            _ = await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
                        }

                        if (existing.Options.Count > 0)
                        {
                            db.WorkspaceBettingOptions.RemoveRange(existing.Options);
                            existing.Options.Clear();
                            _ = await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
                        }

                        foreach (WorkspaceBettingOption opt in pool.Options.OrderBy(static o => o.OptionNumber))
                        {
                            WorkspaceBettingOption clonedOpt = CloneOption(opt);
                            if (clonedOpt.Id == Guid.Empty)
                            {
                                clonedOpt.Id = Guid.CreateVersion7();
                            }

                            clonedOpt.PoolId = existing.Id;
                            clonedOpt.WorkspaceId = existing.WorkspaceId;
                            _ = db.WorkspaceBettingOptions.Add(clonedOpt);
                        }
                    }

                    persisted = existing;
                }

                _ = await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
                await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
                return ClonePool(persisted, includeDetails: true);
            }
        }
    }

    /// <inheritdoc/>
    [SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase", Justification = "Platform and user identifiers are normalized to lowercase invariant.")]
    public async ValueTask<WorkspaceBettingWager> AddWagerAsync(
        WorkspaceBettingWager wager,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(wager);

        WorkspaceBettingWager clone = CloneWager(wager);
        if (clone.Id == Guid.Empty)
        {
            clone.Id = Guid.CreateVersion7();
        }

        clone.PlatformId = clone.PlatformId.Trim().ToLowerInvariant();
        clone.PlatformUserId = clone.PlatformUserId.Trim().ToLowerInvariant();

        StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            _ = db.WorkspaceBettingWagers.Add(clone);
            _ = await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            return CloneWager(clone);
        }
    }

    /// <inheritdoc/>
    public async ValueTask UpdateWagersAsync(
        IReadOnlyList<WorkspaceBettingWager> wagers,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(wagers);
        if (wagers.Count == 0)
        {
            return;
        }

        List<Guid> ids = [.. wagers.Select(static w => w.Id)];
        Dictionary<Guid, WorkspaceBettingWager> incomingById = wagers.ToDictionary(static w => w.Id);

        StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            List<WorkspaceBettingWager> tracked = await db.WorkspaceBettingWagers
                .AsTracking()
                .Where(w => ids.Contains(w.Id))
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);

            foreach (WorkspaceBettingWager entity in tracked)
            {
                if (incomingById.TryGetValue(entity.Id, out WorkspaceBettingWager? updated))
                {
                    entity.PayoutPoints = updated.PayoutPoints;
                    entity.IsRefunded = updated.IsRefunded;
                    entity.UpdatedAtUtc = updated.UpdatedAtUtc;
                }
            }

            _ = await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    /// <inheritdoc/>
    public async ValueTask<IReadOnlyList<WorkspaceBettingPool>> GetOpenPoolsWithDueLocksAsync(
        DateTimeOffset utcNow,
        CancellationToken cancellationToken = default)
    {
        StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            // Filter DateTimeOffset deadlines client-side because EF Core SQLite cannot translate DateTimeOffset comparisons.
            List<WorkspaceBettingPool> openWithDeadline = await ApplyDetailsInclude(
                    db.WorkspaceBettingPools.Where(static x => (x.Status == BettingPoolStatus.Open) && (x.LocksAtUtc != null)),
                    includeDetails: true)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);

            List<WorkspaceBettingPool> due = [];
            foreach (WorkspaceBettingPool pool in openWithDeadline)
            {
                if (pool.LocksAtUtc!.Value <= utcNow)
                {
                    due.Add(ClonePool(pool, includeDetails: true));
                }
            }

            return due;
        }
    }

    /// <inheritdoc/>
    public async ValueTask<bool> DeletePoolAsync(
        Guid workspaceId,
        Guid poolId,
        CancellationToken cancellationToken = default)
    {
        StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            IDbContextTransaction transaction = await db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
            await using (transaction.ConfigureAwait(false))
            {
                WorkspaceBettingPool? target = await ApplyDetailsInclude(db.WorkspaceBettingPools.AsTracking(), includeDetails: true)
                    .FirstOrDefaultAsync(x => (x.WorkspaceId == workspaceId) && (x.Id == poolId), cancellationToken)
                    .ConfigureAwait(false);

                if (target is null)
                {
                    return false;
                }

                // Remove wagers explicitly before options/pool so NoAction FK on OptionId never fails on SQLite or SQL Server.
                if (target.Wagers.Count > 0)
                {
                    db.WorkspaceBettingWagers.RemoveRange(target.Wagers);
                    _ = await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
                }

                _ = db.WorkspaceBettingPools.Remove(target);
                _ = await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
                await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
                return true;
            }
        }
    }

    /// <summary>
    /// Applies eager-loading includes for options and wagers when <paramref name="includeDetails"/> is <see langword="true"/>.
    /// </summary>
    private static IQueryable<WorkspaceBettingPool> ApplyDetailsInclude(
        IQueryable<WorkspaceBettingPool> query,
        bool includeDetails) =>
        includeDetails
            ? query.Include(static x => x.Options).Include(static x => x.Wagers)
            : query;

    /// <summary>
    /// Creates a detached copy of <paramref name="source"/>.
    /// </summary>
    private static WorkspaceBettingPool ClonePool(WorkspaceBettingPool source, bool includeDetails)
    {
        WorkspaceBettingPool copy = new()
        {
            Id = source.Id,
            WorkspaceId = source.WorkspaceId,
            Title = source.Title,
            Slug = source.Slug,
            Status = source.Status,
            PayoutMode = source.PayoutMode,
            MinBetPoints = source.MinBetPoints,
            MaxBetPoints = source.MaxBetPoints,
            LockDurationSeconds = source.LockDurationSeconds,
            LocksAtUtc = source.LocksAtUtc,
            WinningOptionId = source.WinningOptionId,
            CreatedAtUtc = source.CreatedAtUtc,
            UpdatedAtUtc = source.UpdatedAtUtc,
            LockedAtUtc = source.LockedAtUtc,
            ResolvedAtUtc = source.ResolvedAtUtc,
        };

        if (includeDetails)
        {
            foreach (WorkspaceBettingOption option in source.Options.OrderBy(static o => o.OptionNumber))
            {
                copy.Options.Add(CloneOption(option));
            }

            foreach (WorkspaceBettingWager wager in source.Wagers.OrderBy(static w => w.PlacedAtUtc).ThenBy(static w => w.Id))
            {
                copy.Wagers.Add(CloneWager(wager));
            }
        }

        return copy;
    }

    /// <summary>
    /// Creates a detached copy of a <see cref="WorkspaceBettingOption"/>.
    /// </summary>
    private static WorkspaceBettingOption CloneOption(WorkspaceBettingOption source) => new()
    {
        Id = source.Id,
        WorkspaceId = source.WorkspaceId,
        PoolId = source.PoolId,
        OptionNumber = source.OptionNumber,
        Label = source.Label,
        NormalizedLabel = source.NormalizedLabel,
        FixedOddsMultiplier = source.FixedOddsMultiplier,
    };

    /// <summary>
    /// Creates a detached copy of a <see cref="WorkspaceBettingWager"/>.
    /// </summary>
    private static WorkspaceBettingWager CloneWager(WorkspaceBettingWager source) => new()
    {
        Id = source.Id,
        WorkspaceId = source.WorkspaceId,
        PoolId = source.PoolId,
        OptionId = source.OptionId,
        ViewerProfileId = source.ViewerProfileId,
        PlatformId = source.PlatformId,
        PlatformUserId = source.PlatformUserId,
        DisplayName = source.DisplayName,
        AmountPoints = source.AmountPoints,
        PayoutPoints = source.PayoutPoints,
        IsRefunded = source.IsRefunded,
        PlacedAtUtc = source.PlacedAtUtc,
        UpdatedAtUtc = source.UpdatedAtUtc,
    };
}

