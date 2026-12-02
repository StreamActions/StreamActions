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
using StreamActions.Core.Moderation;
using System.Diagnostics.CodeAnalysis;

namespace StreamActions.Database.Services;

/// <summary>
/// Entity Framework Core implementation of <see cref="IModerationStore"/>.
/// </summary>
public sealed class ModerationStore : IModerationStore
{
    /// <summary>
    /// Pooled EF Core context factory.
    /// </summary>
    private readonly IDbContextFactory<StreamActionsDbContext> _dbContextFactory;

    /// <summary>
    /// Time provider used for UTC timestamps and permit expiration checks.
    /// </summary>
    private readonly TimeProvider _timeProvider;

    /// <summary>
    /// Initializes a new instance of the <see cref="ModerationStore"/> class.
    /// </summary>
    /// <param name="dbContextFactory">EF Core context factory.</param>
    /// <param name="timeProvider">Optional time provider; defaults to <see cref="TimeProvider.System"/>.</param>
    public ModerationStore(
        IDbContextFactory<StreamActionsDbContext> dbContextFactory,
        TimeProvider? timeProvider = null)
    {
        ArgumentNullException.ThrowIfNull(dbContextFactory);

        this._dbContextFactory = dbContextFactory;
        this._timeProvider = timeProvider ?? TimeProvider.System;
    }

    /// <inheritdoc/>
    public async ValueTask<WorkspaceModerationSettings?> GetSettingsAsync(
        Guid workspaceId,
        CancellationToken cancellationToken = default)
    {
        StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            WorkspaceModerationSettings? settings = await db.WorkspaceModerationSettings
                .FirstOrDefaultAsync(x => x.WorkspaceId == workspaceId, cancellationToken)
                .ConfigureAwait(false);

            return settings is null ? null : CloneSettings(settings);
        }
    }

    /// <inheritdoc/>
    public async ValueTask<WorkspaceModerationSettings> GetOrCreateSettingsAsync(
        Guid workspaceId,
        CancellationToken cancellationToken = default)
    {
        StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            WorkspaceModerationSettings? existing = await db.WorkspaceModerationSettings
                .FirstOrDefaultAsync(x => x.WorkspaceId == workspaceId, cancellationToken)
                .ConfigureAwait(false);

            if (existing is not null)
            {
                return CloneSettings(existing);
            }

            WorkspaceModerationSettings created = new()
            {
                WorkspaceId = workspaceId,
                UpdatedAtUtc = this._timeProvider.GetUtcNow(),
            };

            _ = db.WorkspaceModerationSettings.Add(created);
            try
            {
                _ = await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
                return CloneSettings(created);
            }
            catch (DbUpdateException)
            {
                WorkspaceModerationSettings? concurrent = await db.WorkspaceModerationSettings
                    .FirstOrDefaultAsync(x => x.WorkspaceId == workspaceId, cancellationToken)
                    .ConfigureAwait(false);

                if (concurrent is not null)
                {
                    return CloneSettings(concurrent);
                }

                throw;
            }
        }
    }

    /// <inheritdoc/>
    public async ValueTask<WorkspaceModerationSettings> UpsertSettingsAsync(
        WorkspaceModerationSettings settings,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(settings);

        DateTimeOffset now = this._timeProvider.GetUtcNow();
        DateTimeOffset updatedAt = settings.UpdatedAtUtc == default ? now : settings.UpdatedAtUtc;

        StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            WorkspaceModerationSettings? existing = await db.WorkspaceModerationSettings
                .AsTracking()
                .FirstOrDefaultAsync(x => x.WorkspaceId == settings.WorkspaceId, cancellationToken)
                .ConfigureAwait(false);

            WorkspaceModerationSettings persisted;
            if (existing is null)
            {
                persisted = CloneSettings(settings);
                persisted.UpdatedAtUtc = updatedAt;
                _ = db.WorkspaceModerationSettings.Add(persisted);
            }
            else
            {
                CopySettingsProperties(settings, existing, updatedAt);
                persisted = existing;
            }

            _ = await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            return CloneSettings(persisted);
        }
    }

    /// <inheritdoc/>
    public async ValueTask<IReadOnlyList<ModerationFilterRule>> GetFilterRulesAsync(
        Guid workspaceId,
        CancellationToken cancellationToken = default)
    {
        StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            List<ModerationFilterRule> rules = await db.ModerationFilterRules
                .Where(r => r.WorkspaceId == workspaceId)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);

            return
            [
                .. rules
                    .OrderBy(static r => r.Priority)
                    .ThenBy(static r => r.CreatedAtUtc)
                    .ThenBy(static r => r.Id)
                    .Select(CloneRule),
            ];
        }
    }

    /// <inheritdoc/>
    public async ValueTask<ModerationFilterRule?> GetFilterRuleByIdAsync(
        Guid workspaceId,
        Guid ruleId,
        CancellationToken cancellationToken = default)
    {
        StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            ModerationFilterRule? rule = await db.ModerationFilterRules
                .FirstOrDefaultAsync(r => r.WorkspaceId == workspaceId && r.Id == ruleId, cancellationToken)
                .ConfigureAwait(false);

            return rule is null ? null : CloneRule(rule);
        }
    }

    /// <inheritdoc/>
    public async ValueTask<ModerationFilterRule> UpsertFilterRuleAsync(
        ModerationFilterRule rule,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(rule);

        DateTimeOffset now = this._timeProvider.GetUtcNow();
        Guid id = rule.Id == Guid.Empty ? Guid.CreateVersion7() : rule.Id;

        StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            ModerationFilterRule? existing = rule.Id != Guid.Empty
                ? await db.ModerationFilterRules
                    .AsTracking()
                    .FirstOrDefaultAsync(r => r.Id == id && r.WorkspaceId == rule.WorkspaceId, cancellationToken)
                    .ConfigureAwait(false)
                : null;

            DateTimeOffset createdAt = rule.CreatedAtUtc == default
                ? existing?.CreatedAtUtc ?? now
                : rule.CreatedAtUtc;
            DateTimeOffset updatedAt = rule.UpdatedAtUtc == default ? now : rule.UpdatedAtUtc;

            ModerationFilterRule persisted;
            if (existing is null)
            {
                persisted = CloneRule(rule);
                persisted.Id = id;
                persisted.CreatedAtUtc = createdAt;
                persisted.UpdatedAtUtc = updatedAt;
                _ = db.ModerationFilterRules.Add(persisted);
            }
            else
            {
                CopyRuleProperties(rule, existing, createdAt, updatedAt);
                persisted = existing;
            }

            _ = await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            return CloneRule(persisted);
        }
    }

    /// <inheritdoc/>
    public async ValueTask<bool> DeleteFilterRuleAsync(
        Guid workspaceId,
        Guid ruleId,
        CancellationToken cancellationToken = default)
    {
        StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            int deleted = await db.ModerationFilterRules
                .Where(r => r.WorkspaceId == workspaceId && r.Id == ruleId)
                .ExecuteDeleteAsync(cancellationToken)
                .ConfigureAwait(false);

            return deleted > 0;
        }
    }

    /// <inheritdoc/>
    public async ValueTask<UserModerationRecord?> GetUserRecordAsync(
        Guid workspaceId,
        string platformId,
        string platformUserId,
        ModerationFilterCategory filterCategory,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(platformId);
        ArgumentException.ThrowIfNullOrWhiteSpace(platformUserId);

        string normalizedPlatformId = NormalizeIdentifier(platformId);
        string normalizedUserId = NormalizeIdentifier(platformUserId);

        StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            UserModerationRecord? record = await db.UserModerationRecords
                .FirstOrDefaultAsync(
                    r => r.WorkspaceId == workspaceId
                        && r.PlatformId == normalizedPlatformId
                        && r.PlatformUserId == normalizedUserId
                        && r.FilterCategory == filterCategory,
                    cancellationToken)
                .ConfigureAwait(false);

            return record is null ? null : CloneUserRecord(record);
        }
    }

    /// <inheritdoc/>
    public async ValueTask<IReadOnlyList<UserModerationRecord>> GetUserRecordsAsync(
        Guid workspaceId,
        string? platformId = null,
        string? platformUserId = null,
        CancellationToken cancellationToken = default)
    {
        string? normalizedPlatformId = string.IsNullOrWhiteSpace(platformId) ? null : NormalizeIdentifier(platformId);
        string? normalizedUserId = string.IsNullOrWhiteSpace(platformUserId) ? null : NormalizeIdentifier(platformUserId);

        StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            IQueryable<UserModerationRecord> query = db.UserModerationRecords
                .Where(r => r.WorkspaceId == workspaceId);

            if (normalizedPlatformId is not null)
            {
                query = query.Where(r => r.PlatformId == normalizedPlatformId);
            }

            if (normalizedUserId is not null)
            {
                query = query.Where(r => r.PlatformUserId == normalizedUserId);
            }

            List<UserModerationRecord> records = await query
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);

            return
            [
                .. records
                    .OrderByDescending(static r => r.UpdatedAtUtc)
                    .ThenBy(static r => r.Id)
                    .Select(CloneUserRecord),
            ];
        }
    }

    /// <inheritdoc/>
    public async ValueTask<UserModerationRecord> UpsertUserRecordAsync(
        UserModerationRecord record,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(record);
        ArgumentException.ThrowIfNullOrWhiteSpace(record.PlatformId);
        ArgumentException.ThrowIfNullOrWhiteSpace(record.PlatformUserId);

        string normalizedPlatformId = NormalizeIdentifier(record.PlatformId);
        string normalizedUserId = NormalizeIdentifier(record.PlatformUserId);
        DateTimeOffset updatedAt = record.UpdatedAtUtc == default ? this._timeProvider.GetUtcNow() : record.UpdatedAtUtc;

        StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            UserModerationRecord? existingByKey = await db.UserModerationRecords
                .AsTracking()
                .FirstOrDefaultAsync(
                    r => r.WorkspaceId == record.WorkspaceId
                        && r.PlatformId == normalizedPlatformId
                        && r.PlatformUserId == normalizedUserId
                        && r.FilterCategory == record.FilterCategory,
                    cancellationToken)
                .ConfigureAwait(false);

            if (existingByKey is not null && record.Id != Guid.Empty && existingByKey.Id != record.Id)
            {
                _ = db.UserModerationRecords.Remove(existingByKey);
                _ = await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
                existingByKey = null;
            }

            UserModerationRecord? target = existingByKey;
            if (target is null && record.Id != Guid.Empty)
            {
                target = await db.UserModerationRecords
                    .AsTracking()
                    .FirstOrDefaultAsync(r => r.Id == record.Id, cancellationToken)
                    .ConfigureAwait(false);
            }

            UserModerationRecord persisted;
            if (target is null)
            {
                persisted = CloneUserRecord(record);
                persisted.Id = record.Id == Guid.Empty ? Guid.CreateVersion7() : record.Id;
                persisted.PlatformId = normalizedPlatformId;
                persisted.PlatformUserId = normalizedUserId;
                persisted.UpdatedAtUtc = updatedAt;
                _ = db.UserModerationRecords.Add(persisted);
            }
            else
            {
                target.WorkspaceId = record.WorkspaceId;
                target.PlatformId = normalizedPlatformId;
                target.PlatformUserId = normalizedUserId;
                target.Username = record.Username;
                target.FilterCategory = record.FilterCategory;
                target.StrikeCount = record.StrikeCount;
                target.LastOffenseAtUtc = record.LastOffenseAtUtc;
                target.LastActionType = record.LastActionType;
                target.LastMatchedRuleId = record.LastMatchedRuleId;
                target.UpdatedAtUtc = updatedAt;
                persisted = target;
            }

            _ = await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            return CloneUserRecord(persisted);
        }
    }

    /// <inheritdoc/>
    public async ValueTask<int> ResetUserStrikesAsync(
        Guid workspaceId,
        string platformId,
        string platformUserId,
        ModerationFilterCategory? filterCategory = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(platformId);
        ArgumentException.ThrowIfNullOrWhiteSpace(platformUserId);

        string normalizedPlatformId = NormalizeIdentifier(platformId);
        string normalizedUserId = NormalizeIdentifier(platformUserId);
        DateTimeOffset now = this._timeProvider.GetUtcNow();

        StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            IQueryable<UserModerationRecord> query = db.UserModerationRecords
                .AsTracking()
                .Where(r => r.WorkspaceId == workspaceId
                    && r.PlatformId == normalizedPlatformId
                    && r.PlatformUserId == normalizedUserId
                    && r.StrikeCount > 0);

            if (filterCategory.HasValue)
            {
                ModerationFilterCategory category = filterCategory.Value;
                query = query.Where(r => r.FilterCategory == category);
            }

            List<UserModerationRecord> records = await query
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);

            if (records.Count == 0)
            {
                return 0;
            }

            foreach (UserModerationRecord record in records)
            {
                record.StrikeCount = 0;
                record.LastOffenseAtUtc = null;
                record.UpdatedAtUtc = now;
            }

            _ = await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            return records.Count;
        }
    }

    /// <inheritdoc/>
    public async ValueTask<IReadOnlyList<ModerationPermit>> GetActivePermitsAsync(
        Guid workspaceId,
        string? platformId = null,
        string? platformUserId = null,
        DateTimeOffset? utcNow = null,
        CancellationToken cancellationToken = default)
    {
        DateTimeOffset now = utcNow ?? this._timeProvider.GetUtcNow();
        string? normalizedPlatformId = string.IsNullOrWhiteSpace(platformId) ? null : NormalizeIdentifier(platformId);
        string? normalizedUserId = string.IsNullOrWhiteSpace(platformUserId) ? null : NormalizeIdentifier(platformUserId);

        StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            IQueryable<ModerationPermit> query = db.ModerationPermits
                .Where(p => p.WorkspaceId == workspaceId && p.RemainingUses > 0);

            if (normalizedPlatformId is not null)
            {
                query = query.Where(p => p.PlatformId == normalizedPlatformId);
            }

            if (normalizedUserId is not null)
            {
                query = query.Where(p => p.PlatformUserId == normalizedUserId);
            }

            List<ModerationPermit> candidates = await query
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);

            return
            [
                .. candidates
                    .Where(p => p.ExpiresAtUtc > now)
                    .OrderBy(static p => p.ExpiresAtUtc)
                    .ThenBy(static p => p.GrantedAtUtc)
                    .Select(ClonePermit),
            ];
        }
    }

    /// <inheritdoc/>
    public async ValueTask<ModerationPermit> UpsertPermitAsync(
        ModerationPermit permit,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(permit);
        ArgumentException.ThrowIfNullOrWhiteSpace(permit.PlatformId);
        ArgumentException.ThrowIfNullOrWhiteSpace(permit.PlatformUserId);

        string normalizedPlatformId = NormalizeIdentifier(permit.PlatformId);
        string normalizedUserId = NormalizeIdentifier(permit.PlatformUserId);
        Guid id = permit.Id == Guid.Empty ? Guid.CreateVersion7() : permit.Id;
        DateTimeOffset grantedAt = permit.GrantedAtUtc == default ? this._timeProvider.GetUtcNow() : permit.GrantedAtUtc;

        StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            ModerationPermit? existing = permit.Id != Guid.Empty
                ? await db.ModerationPermits
                    .AsTracking()
                    .FirstOrDefaultAsync(p => p.Id == id, cancellationToken)
                    .ConfigureAwait(false)
                : null;

            ModerationPermit persisted;
            if (existing is null)
            {
                persisted = ClonePermit(permit);
                persisted.Id = id;
                persisted.PlatformId = normalizedPlatformId;
                persisted.PlatformUserId = normalizedUserId;
                persisted.GrantedAtUtc = grantedAt;
                _ = db.ModerationPermits.Add(persisted);
            }
            else
            {
                existing.WorkspaceId = permit.WorkspaceId;
                existing.PlatformId = normalizedPlatformId;
                existing.PlatformUserId = normalizedUserId;
                existing.Username = permit.Username;
                existing.FilterCategory = permit.FilterCategory;
                existing.RemainingUses = permit.RemainingUses;
                existing.ExpiresAtUtc = permit.ExpiresAtUtc;
                existing.GrantedByUserId = permit.GrantedByUserId;
                existing.GrantedAtUtc = grantedAt;
                persisted = existing;
            }

            _ = await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            return ClonePermit(persisted);
        }
    }

    /// <inheritdoc/>
    public async ValueTask<bool> TryConsumePermitAsync(
        Guid workspaceId,
        string platformId,
        string platformUserId,
        ModerationFilterCategory filterCategory,
        DateTimeOffset? utcNow = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(platformId);
        ArgumentException.ThrowIfNullOrWhiteSpace(platformUserId);

        DateTimeOffset now = utcNow ?? this._timeProvider.GetUtcNow();
        string normalizedPlatformId = NormalizeIdentifier(platformId);
        string normalizedUserId = NormalizeIdentifier(platformUserId);

        StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            List<ModerationPermit> candidates = await db.ModerationPermits
                .AsTracking()
                .Where(p => p.WorkspaceId == workspaceId
                    && p.PlatformId == normalizedPlatformId
                    && p.PlatformUserId == normalizedUserId
                    && p.FilterCategory == filterCategory
                    && p.RemainingUses > 0)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);

            ModerationPermit? permit = candidates
                .Where(p => p.ExpiresAtUtc > now)
                .OrderBy(static p => p.ExpiresAtUtc)
                .ThenBy(static p => p.GrantedAtUtc)
                .FirstOrDefault();

            if (permit is null)
            {
                return false;
            }

            permit.RemainingUses--;
            if (permit.RemainingUses <= 0)
            {
                _ = db.ModerationPermits.Remove(permit);
            }

            _ = await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            return true;
        }
    }

    /// <inheritdoc/>
    public async ValueTask<bool> RevokePermitAsync(
        Guid workspaceId,
        Guid permitId,
        CancellationToken cancellationToken = default)
    {
        StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            int deleted = await db.ModerationPermits
                .Where(p => p.WorkspaceId == workspaceId && p.Id == permitId)
                .ExecuteDeleteAsync(cancellationToken)
                .ConfigureAwait(false);

            return deleted > 0;
        }
    }

    /// <inheritdoc/>
    public async ValueTask<int> PruneExpiredPermitsAsync(
        DateTimeOffset? utcNow = null,
        CancellationToken cancellationToken = default)
    {
        DateTimeOffset now = utcNow ?? this._timeProvider.GetUtcNow();

        StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            List<ModerationPermit> permits = await db.ModerationPermits
                .AsTracking()
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);

            List<ModerationPermit> expired =
            [
                .. permits.Where(p => p.RemainingUses <= 0 || p.ExpiresAtUtc <= now),
            ];

            if (expired.Count == 0)
            {
                return 0;
            }

            db.ModerationPermits.RemoveRange(expired);
            _ = await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            return expired.Count;
        }
    }

    /// <inheritdoc/>
    public async ValueTask<IReadOnlyList<BlocklistSubscription>> GetBlocklistSubscriptionsAsync(
        Guid? workspaceId,
        bool includeInstanceWide = true,
        CancellationToken cancellationToken = default)
    {
        StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            IQueryable<BlocklistSubscription> query = workspaceId is null
                ? db.BlocklistSubscriptions.Where(static s => s.WorkspaceId == null)
                : includeInstanceWide
                    ? db.BlocklistSubscriptions.Where(s => s.WorkspaceId == workspaceId || s.WorkspaceId == null)
                    : db.BlocklistSubscriptions.Where(s => s.WorkspaceId == workspaceId);

            List<BlocklistSubscription> subscriptions = await query
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);

            return
            [
                .. subscriptions
                    .OrderBy(static s => s.Name, StringComparer.OrdinalIgnoreCase)
                    .ThenBy(static s => s.Id)
                    .Select(CloneSubscription),
            ];
        }
    }

    /// <inheritdoc/>
    public async ValueTask<IReadOnlyList<BlocklistSubscription>> GetAllEnabledBlocklistSubscriptionsAsync(
        CancellationToken cancellationToken = default)
    {
        StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            List<BlocklistSubscription> subscriptions = await db.BlocklistSubscriptions
                .Where(static s => s.IsEnabled)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);

            return
            [
                .. subscriptions
                    .OrderBy(static s => s.Name, StringComparer.OrdinalIgnoreCase)
                    .ThenBy(static s => s.Id)
                    .Select(CloneSubscription),
            ];
        }
    }

    /// <inheritdoc/>
    public async ValueTask<BlocklistSubscription?> GetBlocklistSubscriptionByIdAsync(
        Guid subscriptionId,
        CancellationToken cancellationToken = default)
    {
        StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            BlocklistSubscription? subscription = await db.BlocklistSubscriptions
                .FirstOrDefaultAsync(s => s.Id == subscriptionId, cancellationToken)
                .ConfigureAwait(false);

            return subscription is null ? null : CloneSubscription(subscription);
        }
    }

    /// <inheritdoc/>
    public async ValueTask<BlocklistSubscription> UpsertBlocklistSubscriptionAsync(
        BlocklistSubscription subscription,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(subscription);

        DateTimeOffset now = this._timeProvider.GetUtcNow();
        Guid id = subscription.Id == Guid.Empty ? Guid.CreateVersion7() : subscription.Id;

        StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            BlocklistSubscription? existing = subscription.Id != Guid.Empty
                ? await db.BlocklistSubscriptions
                    .AsTracking()
                    .FirstOrDefaultAsync(s => s.Id == id, cancellationToken)
                    .ConfigureAwait(false)
                : null;

            DateTimeOffset createdAt = subscription.CreatedAtUtc == default
                ? existing?.CreatedAtUtc ?? now
                : subscription.CreatedAtUtc;
            DateTimeOffset updatedAt = subscription.UpdatedAtUtc == default ? now : subscription.UpdatedAtUtc;

            BlocklistSubscription persisted;
            if (existing is null)
            {
                persisted = CloneSubscription(subscription);
                persisted.Id = id;
                persisted.CreatedAtUtc = createdAt;
                persisted.UpdatedAtUtc = updatedAt;
                _ = db.BlocklistSubscriptions.Add(persisted);
            }
            else
            {
                CopySubscriptionProperties(subscription, existing, createdAt, updatedAt);
                persisted = existing;
            }

            _ = await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            return CloneSubscription(persisted);
        }
    }

    /// <inheritdoc/>
    public async ValueTask<bool> DeleteBlocklistSubscriptionAsync(
        Guid subscriptionId,
        CancellationToken cancellationToken = default)
    {
        StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            int deleted = await db.BlocklistSubscriptions
                .Where(s => s.Id == subscriptionId)
                .ExecuteDeleteAsync(cancellationToken)
                .ConfigureAwait(false);

            return deleted > 0;
        }
    }

    /// <summary>
    /// Normalizes a platform or user identifier by trimming whitespace and lowercasing with invariant culture.
    /// </summary>
    /// <param name="value">The raw identifier string.</param>
    /// <returns>The normalized identifier.</returns>
    [SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase", Justification = "StreamActions normalizes platform and user identifiers to lowercase invariant.")]
    private static string NormalizeIdentifier(string value) => value.Trim().ToLowerInvariant();

    /// <summary>
    /// Copies persisted fields from <paramref name="source"/> onto an existing tracked <see cref="WorkspaceModerationSettings"/> entity.
    /// </summary>
    /// <param name="source">The incoming settings values.</param>
    /// <param name="target">The tracked target entity.</param>
    /// <param name="updatedAt">The resolved update timestamp.</param>
    private static void CopySettingsProperties(
        WorkspaceModerationSettings source,
        WorkspaceModerationSettings target,
        DateTimeOffset updatedAt)
    {
        target.IsEnabled = source.IsEnabled;
        target.ClearStrikesOnManualUnbanOrUntimeout = source.ClearStrikesOnManualUnbanOrUntimeout;
        target.DefaultWarningDeliveryMode = source.DefaultWarningDeliveryMode;
        target.LinkFilterEnabled = source.LinkFilterEnabled;
        target.LinkFilterMode = source.LinkFilterMode;
        target.AllowedDomainsJson = source.AllowedDomainsJson;
        target.CapsFilterEnabled = source.CapsFilterEnabled;
        target.CapsMinLength = source.CapsMinLength;
        target.CapsMaxPercentage = source.CapsMaxPercentage;
        target.SymbolsFilterEnabled = source.SymbolsFilterEnabled;
        target.SymbolsMinLength = source.SymbolsMinLength;
        target.SymbolsMaxPercentage = source.SymbolsMaxPercentage;
        target.ScreenAlertPayloadsForCapsAndSymbols = source.ScreenAlertPayloadsForCapsAndSymbols;
        target.LockdownActive = source.LockdownActive;
        target.LockdownPolicy = source.LockdownPolicy;
        target.LockdownTimeoutSeconds = source.LockdownTimeoutSeconds;
        target.LockdownActivatedAtUtc = source.LockdownActivatedAtUtc;
        target.LockdownExpiresAtUtc = source.LockdownExpiresAtUtc;
        target.LockdownReason = source.LockdownReason;
        target.LockdownActivateShieldMode = source.LockdownActivateShieldMode;
        target.BurstShieldEnabled = source.BurstShieldEnabled;
        target.BurstShieldFollowThreshold = source.BurstShieldFollowThreshold;
        target.BurstShieldFollowWindowSeconds = source.BurstShieldFollowWindowSeconds;
        target.BurstShieldNewAccountChatThreshold = source.BurstShieldNewAccountChatThreshold;
        target.BurstShieldNewAccountChatWindowSeconds = source.BurstShieldNewAccountChatWindowSeconds;
        target.BurstShieldNewAccountMaxAgeDays = source.BurstShieldNewAccountMaxAgeDays;
        target.BurstShieldQuietRecoverySeconds = source.BurstShieldQuietRecoverySeconds;
        target.BurstShieldActivateShieldMode = source.BurstShieldActivateShieldMode;
        target.BurstShieldActivateLockdown = source.BurstShieldActivateLockdown;
        target.BurstShieldAutoPunishAccounts = source.BurstShieldAutoPunishAccounts;
        target.BurstShieldAutoPunishAction = source.BurstShieldAutoPunishAction;
        target.BurstShieldAutoPunishTimeoutSeconds = source.BurstShieldAutoPunishTimeoutSeconds;
        target.CategoryPoliciesJson = source.CategoryPoliciesJson;
        target.UpdatedAtUtc = updatedAt;
    }

    /// <summary>
    /// Copies persisted fields from <paramref name="source"/> onto an existing tracked <see cref="ModerationFilterRule"/> entity.
    /// </summary>
    /// <param name="source">The incoming rule values.</param>
    /// <param name="target">The tracked target entity.</param>
    /// <param name="createdAt">The resolved creation timestamp.</param>
    /// <param name="updatedAt">The resolved update timestamp.</param>
    private static void CopyRuleProperties(
        ModerationFilterRule source,
        ModerationFilterRule target,
        DateTimeOffset createdAt,
        DateTimeOffset updatedAt)
    {
        target.Name = source.Name;
        target.Category = source.Category;
        target.RuleType = source.RuleType;
        target.Pattern = source.Pattern;
        target.IsEnabled = source.IsEnabled;
        target.Priority = source.Priority;
        target.RequiredGamePattern = source.RequiredGamePattern;
        target.RequiredTitlePattern = source.RequiredTitlePattern;
        target.ExemptGamePattern = source.ExemptGamePattern;
        target.ExemptTitlePattern = source.ExemptTitlePattern;
        target.ApplyOnlyToFirstTimeChatters = source.ApplyOnlyToFirstTimeChatters;
        target.MinAccountAgeDays = source.MinAccountAgeDays;
        target.ApplyToSuspiciousUsersOnly = source.ApplyToSuspiciousUsersOnly;
        target.PunishmentPolicyOverrideJson = source.PunishmentPolicyOverrideJson;
        target.CreatedAtUtc = createdAt;
        target.UpdatedAtUtc = updatedAt;
    }

    /// <summary>
    /// Copies persisted fields from <paramref name="source"/> onto an existing tracked <see cref="BlocklistSubscription"/> entity.
    /// </summary>
    /// <param name="source">The incoming subscription values.</param>
    /// <param name="target">The tracked target entity.</param>
    /// <param name="createdAt">The resolved creation timestamp.</param>
    /// <param name="updatedAt">The resolved update timestamp.</param>
    private static void CopySubscriptionProperties(
        BlocklistSubscription source,
        BlocklistSubscription target,
        DateTimeOffset createdAt,
        DateTimeOffset updatedAt)
    {
        target.WorkspaceId = source.WorkspaceId;
        target.Name = source.Name;
        target.SourceUrl = source.SourceUrl;
        target.IsEnabled = source.IsEnabled;
        target.RefreshIntervalMinutes = source.RefreshIntervalMinutes;
        target.ETag = source.ETag;
        target.LastFetchedAtUtc = source.LastFetchedAtUtc;
        target.LastStatusCode = source.LastStatusCode;
        target.LastError = source.LastError;
        target.EntryCount = source.EntryCount;
        target.CachedEntriesJson = source.CachedEntriesJson;
        target.CreatedAtUtc = createdAt;
        target.UpdatedAtUtc = updatedAt;
    }

    /// <summary>
    /// Creates a detached shallow copy of <see cref="WorkspaceModerationSettings"/>.
    /// </summary>
    /// <param name="source">The source settings instance.</param>
    /// <returns>A cloned <see cref="WorkspaceModerationSettings"/> instance.</returns>
    private static WorkspaceModerationSettings CloneSettings(WorkspaceModerationSettings source) =>
        new()
        {
            WorkspaceId = source.WorkspaceId,
            IsEnabled = source.IsEnabled,
            ClearStrikesOnManualUnbanOrUntimeout = source.ClearStrikesOnManualUnbanOrUntimeout,
            DefaultWarningDeliveryMode = source.DefaultWarningDeliveryMode,
            LinkFilterEnabled = source.LinkFilterEnabled,
            LinkFilterMode = source.LinkFilterMode,
            AllowedDomainsJson = source.AllowedDomainsJson,
            CapsFilterEnabled = source.CapsFilterEnabled,
            CapsMinLength = source.CapsMinLength,
            CapsMaxPercentage = source.CapsMaxPercentage,
            SymbolsFilterEnabled = source.SymbolsFilterEnabled,
            SymbolsMinLength = source.SymbolsMinLength,
            SymbolsMaxPercentage = source.SymbolsMaxPercentage,
            ScreenAlertPayloadsForCapsAndSymbols = source.ScreenAlertPayloadsForCapsAndSymbols,
            LockdownActive = source.LockdownActive,
            LockdownPolicy = source.LockdownPolicy,
            LockdownTimeoutSeconds = source.LockdownTimeoutSeconds,
            LockdownActivatedAtUtc = source.LockdownActivatedAtUtc,
            LockdownExpiresAtUtc = source.LockdownExpiresAtUtc,
            LockdownReason = source.LockdownReason,
            LockdownActivateShieldMode = source.LockdownActivateShieldMode,
            BurstShieldEnabled = source.BurstShieldEnabled,
            BurstShieldFollowThreshold = source.BurstShieldFollowThreshold,
            BurstShieldFollowWindowSeconds = source.BurstShieldFollowWindowSeconds,
            BurstShieldNewAccountChatThreshold = source.BurstShieldNewAccountChatThreshold,
            BurstShieldNewAccountChatWindowSeconds = source.BurstShieldNewAccountChatWindowSeconds,
            BurstShieldNewAccountMaxAgeDays = source.BurstShieldNewAccountMaxAgeDays,
            BurstShieldQuietRecoverySeconds = source.BurstShieldQuietRecoverySeconds,
            BurstShieldActivateShieldMode = source.BurstShieldActivateShieldMode,
            BurstShieldActivateLockdown = source.BurstShieldActivateLockdown,
            BurstShieldAutoPunishAccounts = source.BurstShieldAutoPunishAccounts,
            BurstShieldAutoPunishAction = source.BurstShieldAutoPunishAction,
            BurstShieldAutoPunishTimeoutSeconds = source.BurstShieldAutoPunishTimeoutSeconds,
            CategoryPoliciesJson = source.CategoryPoliciesJson,
            UpdatedAtUtc = source.UpdatedAtUtc,
        };

    /// <summary>
    /// Creates a detached shallow copy of <see cref="ModerationFilterRule"/>.
    /// </summary>
    /// <param name="source">The source filter rule instance.</param>
    /// <returns>A cloned <see cref="ModerationFilterRule"/> instance.</returns>
    private static ModerationFilterRule CloneRule(ModerationFilterRule source) =>
        new()
        {
            Id = source.Id,
            WorkspaceId = source.WorkspaceId,
            Name = source.Name,
            Category = source.Category,
            RuleType = source.RuleType,
            Pattern = source.Pattern,
            IsEnabled = source.IsEnabled,
            Priority = source.Priority,
            RequiredGamePattern = source.RequiredGamePattern,
            RequiredTitlePattern = source.RequiredTitlePattern,
            ExemptGamePattern = source.ExemptGamePattern,
            ExemptTitlePattern = source.ExemptTitlePattern,
            ApplyOnlyToFirstTimeChatters = source.ApplyOnlyToFirstTimeChatters,
            MinAccountAgeDays = source.MinAccountAgeDays,
            ApplyToSuspiciousUsersOnly = source.ApplyToSuspiciousUsersOnly,
            PunishmentPolicyOverrideJson = source.PunishmentPolicyOverrideJson,
            CreatedAtUtc = source.CreatedAtUtc,
            UpdatedAtUtc = source.UpdatedAtUtc,
        };

    /// <summary>
    /// Creates a detached shallow copy of <see cref="UserModerationRecord"/>.
    /// </summary>
    /// <param name="source">The source user moderation record.</param>
    /// <returns>A cloned <see cref="UserModerationRecord"/> instance.</returns>
    private static UserModerationRecord CloneUserRecord(UserModerationRecord source) =>
        new()
        {
            Id = source.Id,
            WorkspaceId = source.WorkspaceId,
            PlatformId = source.PlatformId,
            PlatformUserId = source.PlatformUserId,
            Username = source.Username,
            FilterCategory = source.FilterCategory,
            StrikeCount = source.StrikeCount,
            LastOffenseAtUtc = source.LastOffenseAtUtc,
            LastActionType = source.LastActionType,
            LastMatchedRuleId = source.LastMatchedRuleId,
            UpdatedAtUtc = source.UpdatedAtUtc,
        };

    /// <summary>
    /// Creates a detached shallow copy of <see cref="ModerationPermit"/>.
    /// </summary>
    /// <param name="source">The source permit instance.</param>
    /// <returns>A cloned <see cref="ModerationPermit"/> instance.</returns>
    private static ModerationPermit ClonePermit(ModerationPermit source) =>
        new()
        {
            Id = source.Id,
            WorkspaceId = source.WorkspaceId,
            PlatformId = source.PlatformId,
            PlatformUserId = source.PlatformUserId,
            Username = source.Username,
            FilterCategory = source.FilterCategory,
            RemainingUses = source.RemainingUses,
            ExpiresAtUtc = source.ExpiresAtUtc,
            GrantedByUserId = source.GrantedByUserId,
            GrantedAtUtc = source.GrantedAtUtc,
        };

    /// <summary>
    /// Creates a detached shallow copy of <see cref="BlocklistSubscription"/>.
    /// </summary>
    /// <param name="source">The source subscription instance.</param>
    /// <returns>A cloned <see cref="BlocklistSubscription"/> instance.</returns>
    private static BlocklistSubscription CloneSubscription(BlocklistSubscription source) =>
        new()
        {
            Id = source.Id,
            WorkspaceId = source.WorkspaceId,
            Name = source.Name,
            SourceUrl = source.SourceUrl,
            IsEnabled = source.IsEnabled,
            RefreshIntervalMinutes = source.RefreshIntervalMinutes,
            ETag = source.ETag,
            LastFetchedAtUtc = source.LastFetchedAtUtc,
            LastStatusCode = source.LastStatusCode,
            LastError = source.LastError,
            EntryCount = source.EntryCount,
            CachedEntriesJson = source.CachedEntriesJson,
            CreatedAtUtc = source.CreatedAtUtc,
            UpdatedAtUtc = source.UpdatedAtUtc,
        };
}
