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
using StreamActions.Core.Minigames;

namespace StreamActions.Database.Services;

/// <summary>
/// Entity Framework Core implementation of <see cref="IMinigameSettingsStore"/>.
/// </summary>
public sealed class MinigameSettingsStore : IMinigameSettingsStore
{
    /// <summary>
    /// The database context factory.
    /// </summary>
    private readonly IDbContextFactory<StreamActionsDbContext> _dbContextFactory;

    /// <summary>
    /// Time provider supplying UTC timestamps.
    /// </summary>
    private readonly TimeProvider _timeProvider;

    /// <summary>
    /// Initializes a new instance of the <see cref="MinigameSettingsStore"/> class.
    /// </summary>
    /// <param name="dbContextFactory">The database context factory.</param>
    /// <param name="timeProvider">Optional time provider; defaults to <see cref="TimeProvider.System"/>.</param>
    public MinigameSettingsStore(
        IDbContextFactory<StreamActionsDbContext> dbContextFactory,
        TimeProvider? timeProvider = null)
    {
        ArgumentNullException.ThrowIfNull(dbContextFactory);

        this._dbContextFactory = dbContextFactory;
        this._timeProvider = timeProvider ?? TimeProvider.System;
    }

    /// <inheritdoc/>
    public async ValueTask<WorkspaceMinigameSettings?> GetAsync(
        Guid workspaceId,
        CancellationToken cancellationToken = default)
    {
        StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            WorkspaceMinigameSettings? entity = await db.WorkspaceMinigameSettings
                .FirstOrDefaultAsync(x => x.WorkspaceId == workspaceId, cancellationToken)
                .ConfigureAwait(false);

            return entity is null ? null : CloneSettings(entity);
        }
    }

    /// <inheritdoc/>
    public async ValueTask<WorkspaceMinigameSettings> GetOrDefaultAsync(
        Guid workspaceId,
        CancellationToken cancellationToken = default)
    {
        WorkspaceMinigameSettings? existing = await this.GetAsync(workspaceId, cancellationToken).ConfigureAwait(false);
        return existing ?? new WorkspaceMinigameSettings
        {
            WorkspaceId = workspaceId,
            UpdatedAtUtc = this._timeProvider.GetUtcNow(),
        };
    }

    /// <inheritdoc/>
    public async ValueTask<WorkspaceMinigameSettings> UpsertAsync(
        WorkspaceMinigameSettings settings,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentOutOfRangeException.ThrowIfNegative(settings.RollCooldownSeconds);
        ArgumentOutOfRangeException.ThrowIfNegative(settings.RollCostPoints);
        ArgumentOutOfRangeException.ThrowIfLessThan(settings.RollMaxSides, 2);
        ArgumentOutOfRangeException.ThrowIfNegative(settings.RollDoublesBonusPoints);
        ArgumentOutOfRangeException.ThrowIfNegative(settings.SlotCooldownSeconds);
        ArgumentOutOfRangeException.ThrowIfNegative(settings.SlotCostPoints);
        ArgumentOutOfRangeException.ThrowIfNegative(settings.SlotJackpotMultiplier);
        ArgumentOutOfRangeException.ThrowIfNegative(settings.SlotPairMultiplier);
        ArgumentOutOfRangeException.ThrowIfNegative(settings.RouletteCooldownSeconds);
        ArgumentOutOfRangeException.ThrowIfLessThan(settings.RouletteChambers, 2);
        ArgumentOutOfRangeException.ThrowIfNegative(settings.RouletteSurvivalRewardPoints);
        ArgumentOutOfRangeException.ThrowIfNegative(settings.EightBallCooldownSeconds);
        ArgumentOutOfRangeException.ThrowIfLessThan(settings.AdventureJoinWindowSeconds, 1);
        ArgumentOutOfRangeException.ThrowIfNegative(settings.AdventureCooldownSeconds);
        ArgumentOutOfRangeException.ThrowIfNegative(settings.AdventureMinBetPoints);
        ArgumentOutOfRangeException.ThrowIfNegative(settings.AdventureMaxBetPoints);
        ArgumentOutOfRangeException.ThrowIfLessThan(settings.AdventureWinChancePercent, 0);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(settings.AdventureWinChancePercent, 100);
        ArgumentOutOfRangeException.ThrowIfNegative(settings.AdventurePayoutMultiplier);

        DateTimeOffset now = this._timeProvider.GetUtcNow();
        DateTimeOffset updatedAt = settings.UpdatedAtUtc == default ? now : settings.UpdatedAtUtc;

        StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            WorkspaceMinigameSettings? existing = await db.WorkspaceMinigameSettings
                .AsTracking()
                .FirstOrDefaultAsync(x => x.WorkspaceId == settings.WorkspaceId, cancellationToken)
                .ConfigureAwait(false);

            WorkspaceMinigameSettings persisted;
            if (existing is null)
            {
                persisted = CloneSettings(settings);
                if (persisted.Id == Guid.Empty)
                {
                    persisted.Id = Guid.CreateVersion7();
                }

                persisted.UpdatedAtUtc = updatedAt;
                _ = db.WorkspaceMinigameSettings.Add(persisted);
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
    /// Copies mutable settings properties from <paramref name="source"/> to <paramref name="target"/>.
    /// </summary>
    private static void CopyProperties(
        WorkspaceMinigameSettings source,
        WorkspaceMinigameSettings target,
        DateTimeOffset updatedAtUtc)
    {
        target.IsEnabled = source.IsEnabled;
        target.RollCooldownSeconds = source.RollCooldownSeconds;
        target.RollCostPoints = source.RollCostPoints;
        target.RollMaxSides = source.RollMaxSides;
        target.RollDoublesBonusPoints = source.RollDoublesBonusPoints;
        target.SlotCooldownSeconds = source.SlotCooldownSeconds;
        target.SlotCostPoints = source.SlotCostPoints;
        target.SlotJackpotMultiplier = source.SlotJackpotMultiplier;
        target.SlotPairMultiplier = source.SlotPairMultiplier;
        target.RouletteCooldownSeconds = source.RouletteCooldownSeconds;
        target.RouletteChambers = source.RouletteChambers;
        target.RouletteSurvivalRewardPoints = source.RouletteSurvivalRewardPoints;
        target.EightBallCooldownSeconds = source.EightBallCooldownSeconds;
        target.AdventureJoinWindowSeconds = source.AdventureJoinWindowSeconds;
        target.AdventureCooldownSeconds = source.AdventureCooldownSeconds;
        target.AdventureMinBetPoints = source.AdventureMinBetPoints;
        target.AdventureMaxBetPoints = source.AdventureMaxBetPoints;
        target.AdventureWinChancePercent = source.AdventureWinChancePercent;
        target.AdventurePayoutMultiplier = source.AdventurePayoutMultiplier;
        target.UpdatedAtUtc = updatedAtUtc;
    }

    /// <summary>
    /// Creates a detached copy of <paramref name="source"/>.
    /// </summary>
    private static WorkspaceMinigameSettings CloneSettings(WorkspaceMinigameSettings source) => new()
    {
        Id = source.Id,
        WorkspaceId = source.WorkspaceId,
        IsEnabled = source.IsEnabled,
        RollCooldownSeconds = source.RollCooldownSeconds,
        RollCostPoints = source.RollCostPoints,
        RollMaxSides = source.RollMaxSides,
        RollDoublesBonusPoints = source.RollDoublesBonusPoints,
        SlotCooldownSeconds = source.SlotCooldownSeconds,
        SlotCostPoints = source.SlotCostPoints,
        SlotJackpotMultiplier = source.SlotJackpotMultiplier,
        SlotPairMultiplier = source.SlotPairMultiplier,
        RouletteCooldownSeconds = source.RouletteCooldownSeconds,
        RouletteChambers = source.RouletteChambers,
        RouletteSurvivalRewardPoints = source.RouletteSurvivalRewardPoints,
        EightBallCooldownSeconds = source.EightBallCooldownSeconds,
        AdventureJoinWindowSeconds = source.AdventureJoinWindowSeconds,
        AdventureCooldownSeconds = source.AdventureCooldownSeconds,
        AdventureMinBetPoints = source.AdventureMinBetPoints,
        AdventureMaxBetPoints = source.AdventureMaxBetPoints,
        AdventureWinChancePercent = source.AdventureWinChancePercent,
        AdventurePayoutMultiplier = source.AdventurePayoutMultiplier,
        UpdatedAtUtc = source.UpdatedAtUtc,
    };
}

