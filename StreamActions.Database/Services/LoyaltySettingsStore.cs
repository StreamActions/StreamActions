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
/// Entity Framework Core implementation of <see cref="ILoyaltySettingsStore"/>.
/// </summary>
public sealed class LoyaltySettingsStore : ILoyaltySettingsStore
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
    /// Initializes a new instance of the <see cref="LoyaltySettingsStore"/> class.
    /// </summary>
    /// <param name="dbContextFactory">The database context factory.</param>
    /// <param name="timeProvider">Optional time provider; defaults to <see cref="TimeProvider.System"/>.</param>
    public LoyaltySettingsStore(
        IDbContextFactory<StreamActionsDbContext> dbContextFactory,
        TimeProvider? timeProvider = null)
    {
        ArgumentNullException.ThrowIfNull(dbContextFactory);

        this._dbContextFactory = dbContextFactory;
        this._timeProvider = timeProvider ?? TimeProvider.System;
    }

    /// <inheritdoc/>
    public async ValueTask<WorkspaceLoyaltySettings?> GetAsync(
        Guid workspaceId,
        CancellationToken cancellationToken = default)
    {
        StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            WorkspaceLoyaltySettings? entity = await db.WorkspaceLoyaltySettings
                .FirstOrDefaultAsync(x => x.WorkspaceId == workspaceId, cancellationToken)
                .ConfigureAwait(false);

            return entity is null ? null : CloneSettings(entity);
        }
    }

    /// <inheritdoc/>
    public async ValueTask<WorkspaceLoyaltySettings> GetOrDefaultAsync(
        Guid workspaceId,
        CancellationToken cancellationToken = default)
    {
        WorkspaceLoyaltySettings? existing = await this.GetAsync(workspaceId, cancellationToken).ConfigureAwait(false);
        return existing ?? new WorkspaceLoyaltySettings
        {
            WorkspaceId = workspaceId,
            UpdatedAtUtc = this._timeProvider.GetUtcNow(),
        };
    }

    /// <inheritdoc/>
    public async ValueTask<IReadOnlyList<Guid>> GetAllEnabledWorkspaceIdsAsync(
        CancellationToken cancellationToken = default)
    {
        StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            return await db.WorkspaceLoyaltySettings
                .Where(static x => x.IsLoyaltyEnabled)
                .Select(static x => x.WorkspaceId)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);
        }
    }

    /// <inheritdoc/>
    public async ValueTask<WorkspaceLoyaltySettings> UpsertAsync(
        WorkspaceLoyaltySettings settings,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(settings);

        DateTimeOffset now = this._timeProvider.GetUtcNow();
        DateTimeOffset updatedAt = settings.UpdatedAtUtc == default ? now : settings.UpdatedAtUtc;

        StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            WorkspaceLoyaltySettings? existing = await db.WorkspaceLoyaltySettings
                .AsTracking()
                .FirstOrDefaultAsync(x => x.WorkspaceId == settings.WorkspaceId, cancellationToken)
                .ConfigureAwait(false);

            WorkspaceLoyaltySettings persisted;
            if (existing is null)
            {
                persisted = CloneSettings(settings);
                if (persisted.Id == Guid.Empty)
                {
                    persisted.Id = Guid.CreateVersion7();
                }

                persisted.UpdatedAtUtc = updatedAt;
                _ = db.WorkspaceLoyaltySettings.Add(persisted);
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
    /// Creates a detached copy of a <see cref="WorkspaceLoyaltySettings"/> entity.
    /// </summary>
    private static WorkspaceLoyaltySettings CloneSettings(WorkspaceLoyaltySettings source) => new()
    {
        Id = source.Id,
        WorkspaceId = source.WorkspaceId,
        IsLoyaltyEnabled = source.IsLoyaltyEnabled,
        CurrencySingularName = string.IsNullOrWhiteSpace(source.CurrencySingularName) ? "point" : source.CurrencySingularName.Trim(),
        CurrencyPluralName = string.IsNullOrWhiteSpace(source.CurrencyPluralName) ? "points" : source.CurrencyPluralName.Trim(),
        OnlineTickIntervalSeconds = source.OnlineTickIntervalSeconds,
        OfflineTickIntervalSeconds = source.OfflineTickIntervalSeconds,
        OnlineBasePayoutPoints = source.OnlineBasePayoutPoints,
        OfflineBasePayoutPoints = source.OfflineBasePayoutPoints,
        Tier1Multiplier = source.Tier1Multiplier,
        Tier2Multiplier = source.Tier2Multiplier,
        Tier3Multiplier = source.Tier3Multiplier,
        SubBaseAwardPoints = source.SubBaseAwardPoints,
        ResubBaseAwardPoints = source.ResubBaseAwardPoints,
        GiftSubGiverPointsPerSub = source.GiftSubGiverPointsPerSub,
        AwardGiftSubRecipientBonus = source.AwardGiftSubRecipientBonus,
        GiftSubRecipientBonusPoints = source.GiftSubRecipientBonusPoints,
        InactivityDecayEnabled = source.InactivityDecayEnabled,
        InactivityDecayDays = source.InactivityDecayDays,
        InactivityDecayMode = source.InactivityDecayMode,
        InactivityDecayValue = source.InactivityDecayValue,
        InactivityDecayFloorPoints = source.InactivityDecayFloorPoints,
        InactivityDecayIntervalHours = source.InactivityDecayIntervalHours,
        IsXpEnabled = source.IsXpEnabled,
        XpPerChatMessage = source.XpPerChatMessage,
        XpChatCooldownSeconds = source.XpChatCooldownSeconds,
        XpBaseRequirement = source.XpBaseRequirement,
        XpGrowthFactor = source.XpGrowthFactor,
        AnnounceLevelUpInChat = source.AnnounceLevelUpInChat,
        RankTiersJson = string.IsNullOrWhiteSpace(source.RankTiersJson) ? "[]" : source.RankTiersJson,
        ViewerIdentityLinkCooldownHours = source.ViewerIdentityLinkCooldownHours,
        AllowPointTransfers = source.AllowPointTransfers,
        AllowPortalPointTransfers = source.AllowPortalPointTransfers,
        MinPointTransferAmount = source.MinPointTransferAmount,
        MaxPointTransferAmount = source.MaxPointTransferAmount,
        PointTransferCooldownSeconds = source.PointTransferCooldownSeconds,
        UpdatedAtUtc = source.UpdatedAtUtc,
    };

    /// <summary>
    /// Copies mutable settings properties onto an existing tracked entity.
    /// </summary>
    private static void CopyProperties(
        WorkspaceLoyaltySettings source,
        WorkspaceLoyaltySettings target,
        DateTimeOffset updatedAt)
    {
        target.IsLoyaltyEnabled = source.IsLoyaltyEnabled;
        target.CurrencySingularName = string.IsNullOrWhiteSpace(source.CurrencySingularName) ? "point" : source.CurrencySingularName.Trim();
        target.CurrencyPluralName = string.IsNullOrWhiteSpace(source.CurrencyPluralName) ? "points" : source.CurrencyPluralName.Trim();
        target.OnlineTickIntervalSeconds = source.OnlineTickIntervalSeconds;
        target.OfflineTickIntervalSeconds = source.OfflineTickIntervalSeconds;
        target.OnlineBasePayoutPoints = source.OnlineBasePayoutPoints;
        target.OfflineBasePayoutPoints = source.OfflineBasePayoutPoints;
        target.Tier1Multiplier = source.Tier1Multiplier;
        target.Tier2Multiplier = source.Tier2Multiplier;
        target.Tier3Multiplier = source.Tier3Multiplier;
        target.SubBaseAwardPoints = source.SubBaseAwardPoints;
        target.ResubBaseAwardPoints = source.ResubBaseAwardPoints;
        target.GiftSubGiverPointsPerSub = source.GiftSubGiverPointsPerSub;
        target.AwardGiftSubRecipientBonus = source.AwardGiftSubRecipientBonus;
        target.GiftSubRecipientBonusPoints = source.GiftSubRecipientBonusPoints;
        target.InactivityDecayEnabled = source.InactivityDecayEnabled;
        target.InactivityDecayDays = source.InactivityDecayDays;
        target.InactivityDecayMode = source.InactivityDecayMode;
        target.InactivityDecayValue = source.InactivityDecayValue;
        target.InactivityDecayFloorPoints = source.InactivityDecayFloorPoints;
        target.InactivityDecayIntervalHours = source.InactivityDecayIntervalHours;
        target.IsXpEnabled = source.IsXpEnabled;
        target.XpPerChatMessage = source.XpPerChatMessage;
        target.XpChatCooldownSeconds = source.XpChatCooldownSeconds;
        target.XpBaseRequirement = source.XpBaseRequirement;
        target.XpGrowthFactor = source.XpGrowthFactor;
        target.AnnounceLevelUpInChat = source.AnnounceLevelUpInChat;
        target.RankTiersJson = string.IsNullOrWhiteSpace(source.RankTiersJson) ? "[]" : source.RankTiersJson;
        target.ViewerIdentityLinkCooldownHours = source.ViewerIdentityLinkCooldownHours;
        target.AllowPointTransfers = source.AllowPointTransfers;
        target.AllowPortalPointTransfers = source.AllowPortalPointTransfers;
        target.MinPointTransferAmount = source.MinPointTransferAmount;
        target.MaxPointTransferAmount = source.MaxPointTransferAmount;
        target.PointTransferCooldownSeconds = source.PointTransferCooldownSeconds;
        target.UpdatedAtUtc = updatedAt;
    }
}
