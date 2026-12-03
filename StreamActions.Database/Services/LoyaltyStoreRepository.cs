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
using StreamActions.Core.Loyalty;

namespace StreamActions.Database.Services;

/// <summary>
/// Entity Framework Core implementation of <see cref="ILoyaltyStoreRepository"/>.
/// </summary>
public sealed class LoyaltyStoreRepository : ILoyaltyStoreRepository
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
    /// Initializes a new instance of the <see cref="LoyaltyStoreRepository"/> class.
    /// </summary>
    /// <param name="dbContextFactory">The database context factory.</param>
    /// <param name="timeProvider">Optional time provider; defaults to <see cref="TimeProvider.System"/>.</param>
    public LoyaltyStoreRepository(
        IDbContextFactory<StreamActionsDbContext> dbContextFactory,
        TimeProvider? timeProvider = null)
    {
        ArgumentNullException.ThrowIfNull(dbContextFactory);

        this._dbContextFactory = dbContextFactory;
        this._timeProvider = timeProvider ?? TimeProvider.System;
    }

    /// <inheritdoc/>
    public async ValueTask<IReadOnlyList<WorkspaceLoyaltyStoreItem>> GetItemsAsync(
        Guid workspaceId,
        bool enabledOnly = false,
        CancellationToken cancellationToken = default)
    {
        StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            IQueryable<WorkspaceLoyaltyStoreItem> query = db.WorkspaceLoyaltyStoreItems
                .Where(x => x.WorkspaceId == workspaceId);

            if (enabledOnly)
            {
                query = query.Where(static x => x.IsEnabled);
            }

            return await query
                .OrderBy(static x => x.Title)
                .ThenBy(static x => x.Slug)
                .ToArrayAsync(cancellationToken)
                .ConfigureAwait(false);
        }
    }

    /// <inheritdoc/>
    public async ValueTask<WorkspaceLoyaltyStoreItem?> GetItemByIdAsync(
        Guid workspaceId,
        Guid itemId,
        CancellationToken cancellationToken = default)
    {
        StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            return await db.WorkspaceLoyaltyStoreItems
                .FirstOrDefaultAsync(x => (x.WorkspaceId == workspaceId) && (x.Id == itemId), cancellationToken)
                .ConfigureAwait(false);
        }
    }

    /// <inheritdoc/>
    public async ValueTask<WorkspaceLoyaltyStoreItem?> GetItemBySlugAsync(
        Guid workspaceId,
        string slug,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(slug);
        string normalizedSlug = slug.Trim().ToLowerInvariant();

        StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            return await db.WorkspaceLoyaltyStoreItems
                .FirstOrDefaultAsync(
                    x => (x.WorkspaceId == workspaceId) && (x.Slug == normalizedSlug),
                    cancellationToken)
                .ConfigureAwait(false);
        }
    }

    /// <inheritdoc/>
    public async ValueTask<WorkspaceLoyaltyStoreItem> UpsertItemAsync(
        WorkspaceLoyaltyStoreItem item,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(item);
        ArgumentException.ThrowIfNullOrWhiteSpace(item.Slug);
        ArgumentException.ThrowIfNullOrWhiteSpace(item.Title);

        string normalizedSlug = item.Slug.Trim().ToLowerInvariant();
        string trimmedTitle = item.Title.Trim();
        DateTimeOffset now = this._timeProvider.GetUtcNow();

        StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            WorkspaceLoyaltyStoreItem? existing = null;
            if (item.Id != Guid.Empty)
            {
                existing = await db.WorkspaceLoyaltyStoreItems
                    .AsTracking()
                    .FirstOrDefaultAsync(
                        x => (x.Id == item.Id) && (x.WorkspaceId == item.WorkspaceId),
                        cancellationToken)
                    .ConfigureAwait(false);
            }

            existing ??= await db.WorkspaceLoyaltyStoreItems
                .AsTracking()
                .FirstOrDefaultAsync(
                    x => (x.WorkspaceId == item.WorkspaceId) && (x.Slug == normalizedSlug),
                    cancellationToken)
                .ConfigureAwait(false);

            if (existing is null)
            {
                WorkspaceLoyaltyStoreItem created = new()
                {
                    Id = item.Id == Guid.Empty ? Guid.CreateVersion7() : item.Id,
                    WorkspaceId = item.WorkspaceId,
                    Slug = normalizedSlug,
                    Title = trimmedTitle,
                    Description = item.Description ?? string.Empty,
                    ItemType = item.ItemType,
                    CostPoints = item.CostPoints,
                    GlobalCooldownSeconds = item.GlobalCooldownSeconds,
                    UserCooldownSeconds = item.UserCooldownSeconds,
                    MaxRedemptionsPerStream = item.MaxRedemptionsPerStream,
                    RoutineJson = string.IsNullOrEmpty(item.RoutineJson) ? "{}" : item.RoutineJson,
                    ActionTaskId = item.ActionTaskId,
                    SoundAssetKey = item.SoundAssetKey,
                    AlertTemplateText = item.AlertTemplateText,
                    CountdownTimerSlug = item.CountdownTimerSlug,
                    CountdownTimerIncreaseSeconds = item.CountdownTimerIncreaseSeconds,
                    RequireStreamLive = item.RequireStreamLive,
                    IsEnabled = item.IsEnabled,
                    CreatedAtUtc = item.CreatedAtUtc == default ? now : item.CreatedAtUtc,
                    UpdatedAtUtc = item.UpdatedAtUtc == default ? now : item.UpdatedAtUtc,
                };

                _ = db.WorkspaceLoyaltyStoreItems.Add(created);
                _ = await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
                return created;
            }

            existing.Slug = normalizedSlug;
            existing.Title = trimmedTitle;
            existing.Description = item.Description ?? string.Empty;
            existing.ItemType = item.ItemType;
            existing.CostPoints = item.CostPoints;
            existing.GlobalCooldownSeconds = item.GlobalCooldownSeconds;
            existing.UserCooldownSeconds = item.UserCooldownSeconds;
            existing.MaxRedemptionsPerStream = item.MaxRedemptionsPerStream;
            existing.RoutineJson = string.IsNullOrEmpty(item.RoutineJson) ? "{}" : item.RoutineJson;
            existing.ActionTaskId = item.ActionTaskId;
            existing.SoundAssetKey = item.SoundAssetKey;
            existing.AlertTemplateText = item.AlertTemplateText;
            existing.CountdownTimerSlug = item.CountdownTimerSlug;
            existing.CountdownTimerIncreaseSeconds = item.CountdownTimerIncreaseSeconds;
            existing.RequireStreamLive = item.RequireStreamLive;
            existing.IsEnabled = item.IsEnabled;
            existing.UpdatedAtUtc = now;

            _ = await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            return existing;
        }
    }

    /// <inheritdoc/>
    public async ValueTask DeleteItemAsync(
        Guid workspaceId,
        Guid itemId,
        CancellationToken cancellationToken = default)
    {
        StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            _ = await db.WorkspaceLoyaltyStoreItems
                .Where(x => (x.WorkspaceId == workspaceId) && (x.Id == itemId))
                .ExecuteDeleteAsync(cancellationToken)
                .ConfigureAwait(false);
        }
    }

    /// <inheritdoc/>
    public async ValueTask<WorkspaceLoyaltyRedemption> CreateRedemptionAsync(
        WorkspaceLoyaltyRedemption redemption,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(redemption);
        ArgumentException.ThrowIfNullOrWhiteSpace(redemption.PlatformId);
        ArgumentException.ThrowIfNullOrWhiteSpace(redemption.PlatformUserId);

        DateTimeOffset now = this._timeProvider.GetUtcNow();
        WorkspaceLoyaltyRedemption created = new()
        {
            Id = redemption.Id == Guid.Empty ? Guid.CreateVersion7() : redemption.Id,
            WorkspaceId = redemption.WorkspaceId,
            StoreItemId = redemption.StoreItemId,
            ItemSlug = (redemption.ItemSlug ?? string.Empty).Trim().ToLowerInvariant(),
            ItemTitle = (redemption.ItemTitle ?? string.Empty).Trim(),
            PlatformId = redemption.PlatformId.Trim().ToLowerInvariant(),
            PlatformUserId = redemption.PlatformUserId.Trim().ToLowerInvariant(),
            RedeemerLogin = (redemption.RedeemerLogin ?? string.Empty).Trim().ToLowerInvariant(),
            RedeemerDisplayName = (redemption.RedeemerDisplayName ?? string.Empty).Trim(),
            CostPoints = redemption.CostPoints,
            UserInput = redemption.UserInput,
            StreamSessionId = redemption.StreamSessionId,
            Status = redemption.Status,
            CancellationReason = redemption.CancellationReason,
            ModeratedByPanelUserId = redemption.ModeratedByPanelUserId,
            RedeemedAtUtc = redemption.RedeemedAtUtc == default ? now : redemption.RedeemedAtUtc,
            ResolvedAtUtc = redemption.ResolvedAtUtc,
        };

        StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            _ = db.WorkspaceLoyaltyRedemptions.Add(created);
            _ = await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            return created;
        }
    }

    /// <inheritdoc/>
    public async ValueTask<WorkspaceLoyaltyRedemption?> GetRedemptionByIdAsync(
        Guid workspaceId,
        Guid redemptionId,
        CancellationToken cancellationToken = default)
    {
        StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            return await db.WorkspaceLoyaltyRedemptions
                .FirstOrDefaultAsync(x => (x.WorkspaceId == workspaceId) && (x.Id == redemptionId), cancellationToken)
                .ConfigureAwait(false);
        }
    }

    /// <inheritdoc/>
    public async ValueTask<IReadOnlyList<WorkspaceLoyaltyRedemption>> GetRedemptionsAsync(
        Guid workspaceId,
        LoyaltyRedemptionStatus? status = null,
        int limit = 100,
        CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(limit);

        if (limit == 0)
        {
            return [];
        }

        StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            IQueryable<WorkspaceLoyaltyRedemption> query = db.WorkspaceLoyaltyRedemptions
                .Where(x => x.WorkspaceId == workspaceId);

            if (status.HasValue)
            {
                LoyaltyRedemptionStatus filterStatus = status.Value;
                query = query.Where(x => x.Status == filterStatus);
            }

            List<WorkspaceLoyaltyRedemption> results = await query
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);

            return
            [
                .. results
                    .OrderByDescending(static x => x.RedeemedAtUtc)
                    .ThenByDescending(static x => x.Id)
                    .Take(limit),
            ];
        }
    }

    /// <inheritdoc/>
    public async ValueTask<int> CountStreamRedemptionsAsync(
        Guid workspaceId,
        Guid storeItemId,
        Guid? streamSessionId,
        CancellationToken cancellationToken = default)
    {
        StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            IQueryable<WorkspaceLoyaltyRedemption> query = db.WorkspaceLoyaltyRedemptions
                .Where(x => (x.WorkspaceId == workspaceId)
                    && (x.StoreItemId == storeItemId)
                    && (x.Status != LoyaltyRedemptionStatus.Refunded));

            if (streamSessionId.HasValue)
            {
                Guid sessionId = streamSessionId.Value;
                query = query.Where(x => x.StreamSessionId == sessionId);
            }

            return await query.CountAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    /// <inheritdoc/>
    public async ValueTask<bool> TryTransitionRedemptionStatusAsync(
        Guid workspaceId,
        Guid redemptionId,
        LoyaltyRedemptionStatus expectedCurrentStatus,
        LoyaltyRedemptionStatus newStatus,
        string? cancellationReason = null,
        Guid? moderatedByPanelUserId = null,
        CancellationToken cancellationToken = default)
    {
        DateTimeOffset now = this._timeProvider.GetUtcNow();

        StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            int updated = await db.WorkspaceLoyaltyRedemptions
                .Where(x => (x.WorkspaceId == workspaceId)
                    && (x.Id == redemptionId)
                    && (x.Status == expectedCurrentStatus))
                .ExecuteUpdateAsync(
                    setters => setters
                        .SetProperty(static x => x.Status, newStatus)
                        .SetProperty(static x => x.CancellationReason, cancellationReason)
                        .SetProperty(static x => x.ModeratedByPanelUserId, moderatedByPanelUserId)
                        .SetProperty(static x => x.ResolvedAtUtc, now),
                    cancellationToken)
                .ConfigureAwait(false);

            return updated > 0;
        }
    }
}
