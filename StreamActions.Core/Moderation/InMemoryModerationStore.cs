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

using StreamActions.Core.Entities.Features;
using System.Diagnostics.CodeAnalysis;

namespace StreamActions.Core.Moderation;

/// <summary>
/// Thread-safe in-memory implementation of <see cref="IModerationStore"/> used as a default fallback and for offline unit tests.
/// </summary>
/// <remarks>
/// Initializes a new instance of the <see cref="InMemoryModerationStore"/> class.
/// </remarks>
/// <param name="timeProvider">Optional time provider; defaults to <see cref="TimeProvider.System"/>.</param>
public sealed class InMemoryModerationStore(TimeProvider? timeProvider = null) : IModerationStore
{
    /// <summary>
    /// Synchronization lock protecting all in-memory moderation collections.
    /// </summary>
    private readonly Lock _lock = new();

    /// <summary>
    /// Time provider used when callers omit an explicit timestamp.
    /// </summary>
    private readonly TimeProvider _timeProvider = timeProvider ?? TimeProvider.System;

    /// <summary>
    /// Workspace moderation settings keyed by workspace identifier.
    /// </summary>
    private readonly Dictionary<Guid, WorkspaceModerationSettings> _settings = [];

    /// <summary>
    /// Moderation filter rules keyed by rule identifier.
    /// </summary>
    private readonly Dictionary<Guid, ModerationFilterRule> _rules = [];

    /// <summary>
    /// Per-user, per-category moderation strike records keyed by record identifier.
    /// </summary>
    private readonly Dictionary<Guid, UserModerationRecord> _userRecords = [];

    /// <summary>
    /// Temporary moderation permits keyed by permit identifier.
    /// </summary>
    private readonly Dictionary<Guid, ModerationPermit> _permits = [];

    /// <summary>
    /// Blocklist subscriptions keyed by subscription identifier.
    /// </summary>
    private readonly Dictionary<Guid, BlocklistSubscription> _subscriptions = [];

    /// <inheritdoc />
    public ValueTask<WorkspaceModerationSettings?> GetSettingsAsync(Guid workspaceId, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        lock (this._lock)
        {
            return ValueTask.FromResult(
                this._settings.TryGetValue(workspaceId, out WorkspaceModerationSettings? existing)
                    ? CloneSettings(existing)
                    : null);
        }
    }

    /// <inheritdoc />
    public ValueTask<WorkspaceModerationSettings> GetOrCreateSettingsAsync(Guid workspaceId, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        lock (this._lock)
        {
            if (this._settings.TryGetValue(workspaceId, out WorkspaceModerationSettings? existing))
            {
                return ValueTask.FromResult(CloneSettings(existing));
            }

            WorkspaceModerationSettings created = new()
            {
                WorkspaceId = workspaceId,
                UpdatedAtUtc = this._timeProvider.GetUtcNow(),
            };

            this._settings[workspaceId] = created;
            return ValueTask.FromResult(CloneSettings(created));
        }
    }

    /// <inheritdoc />
    public ValueTask<WorkspaceModerationSettings> UpsertSettingsAsync(WorkspaceModerationSettings settings, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(settings);
        cancellationToken.ThrowIfCancellationRequested();

        lock (this._lock)
        {
            WorkspaceModerationSettings stored = CloneSettings(settings);
            if (stored.UpdatedAtUtc == default)
            {
                stored.UpdatedAtUtc = this._timeProvider.GetUtcNow();
            }

            this._settings[stored.WorkspaceId] = stored;
            return ValueTask.FromResult(CloneSettings(stored));
        }
    }

    /// <inheritdoc />
    public ValueTask<IReadOnlyList<ModerationFilterRule>> GetFilterRulesAsync(Guid workspaceId, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        lock (this._lock)
        {
            List<ModerationFilterRule> results =
            [
                .. this._rules.Values
                    .Where(r => r.WorkspaceId == workspaceId)
                    .OrderBy(static r => r.Priority)
                    .ThenBy(static r => r.CreatedAtUtc)
                    .ThenBy(static r => r.Id)
                    .Select(CloneRule),
            ];

            return ValueTask.FromResult<IReadOnlyList<ModerationFilterRule>>(results);
        }
    }

    /// <inheritdoc />
    public ValueTask<ModerationFilterRule?> GetFilterRuleByIdAsync(Guid workspaceId, Guid ruleId, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        lock (this._lock)
        {
            return this._rules.TryGetValue(ruleId, out ModerationFilterRule? rule) && rule.WorkspaceId == workspaceId
                ? ValueTask.FromResult<ModerationFilterRule?>(CloneRule(rule))
                : ValueTask.FromResult<ModerationFilterRule?>(null);
        }
    }

    /// <inheritdoc />
    public ValueTask<ModerationFilterRule> UpsertFilterRuleAsync(ModerationFilterRule rule, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(rule);
        cancellationToken.ThrowIfCancellationRequested();

        lock (this._lock)
        {
            DateTimeOffset now = this._timeProvider.GetUtcNow();
            ModerationFilterRule stored = CloneRule(rule);
            if (stored.Id == Guid.Empty)
            {
                stored.Id = Guid.NewGuid();
            }

            if (stored.CreatedAtUtc == default)
            {
                stored.CreatedAtUtc = this._rules.TryGetValue(stored.Id, out ModerationFilterRule? existing)
                    ? existing.CreatedAtUtc
                    : now;
            }

            if (stored.UpdatedAtUtc == default)
            {
                stored.UpdatedAtUtc = now;
            }

            this._rules[stored.Id] = stored;
            return ValueTask.FromResult(CloneRule(stored));
        }
    }

    /// <inheritdoc />
    public ValueTask<bool> DeleteFilterRuleAsync(Guid workspaceId, Guid ruleId, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        lock (this._lock)
        {
            if (this._rules.TryGetValue(ruleId, out ModerationFilterRule? rule) && rule.WorkspaceId == workspaceId)
            {
                _ = this._rules.Remove(ruleId);
                return ValueTask.FromResult(true);
            }

            return ValueTask.FromResult(false);
        }
    }

    /// <inheritdoc />
    public ValueTask<UserModerationRecord?> GetUserRecordAsync(
        Guid workspaceId,
        string platformId,
        string platformUserId,
        ModerationFilterCategory filterCategory,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(platformId);
        ArgumentException.ThrowIfNullOrWhiteSpace(platformUserId);
        cancellationToken.ThrowIfCancellationRequested();

        string normalizedPlatformId = NormalizeIdentifier(platformId);
        string normalizedUserId = NormalizeIdentifier(platformUserId);

        lock (this._lock)
        {
            UserModerationRecord? match = this._userRecords.Values.FirstOrDefault(r =>
                r.WorkspaceId == workspaceId
                && string.Equals(r.PlatformId, normalizedPlatformId, StringComparison.Ordinal)
                && string.Equals(r.PlatformUserId, normalizedUserId, StringComparison.Ordinal)
                && r.FilterCategory == filterCategory);

            return ValueTask.FromResult(match is null ? null : CloneUserRecord(match));
        }
    }

    /// <inheritdoc />
    public ValueTask<IReadOnlyList<UserModerationRecord>> GetUserRecordsAsync(
        Guid workspaceId,
        string? platformId = null,
        string? platformUserId = null,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        string? normalizedPlatformId = string.IsNullOrWhiteSpace(platformId) ? null : NormalizeIdentifier(platformId);
        string? normalizedUserId = string.IsNullOrWhiteSpace(platformUserId) ? null : NormalizeIdentifier(platformUserId);

        lock (this._lock)
        {
            List<UserModerationRecord> results =
            [
                .. this._userRecords.Values
                    .Where(r =>
                        r.WorkspaceId == workspaceId
                        && (normalizedPlatformId is null || string.Equals(r.PlatformId, normalizedPlatformId, StringComparison.Ordinal))
                        && (normalizedUserId is null || string.Equals(r.PlatformUserId, normalizedUserId, StringComparison.Ordinal)))
                    .OrderByDescending(static r => r.UpdatedAtUtc)
                    .ThenBy(static r => r.Id)
                    .Select(CloneUserRecord),
            ];

            return ValueTask.FromResult<IReadOnlyList<UserModerationRecord>>(results);
        }
    }

    /// <inheritdoc />
    public ValueTask<UserModerationRecord> UpsertUserRecordAsync(UserModerationRecord record, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(record);
        ArgumentException.ThrowIfNullOrWhiteSpace(record.PlatformId);
        ArgumentException.ThrowIfNullOrWhiteSpace(record.PlatformUserId);
        cancellationToken.ThrowIfCancellationRequested();

        string normalizedPlatformId = NormalizeIdentifier(record.PlatformId);
        string normalizedUserId = NormalizeIdentifier(record.PlatformUserId);

        lock (this._lock)
        {
            UserModerationRecord? existingByKey = this._userRecords.Values.FirstOrDefault(r =>
                r.WorkspaceId == record.WorkspaceId
                && string.Equals(r.PlatformId, normalizedPlatformId, StringComparison.Ordinal)
                && string.Equals(r.PlatformUserId, normalizedUserId, StringComparison.Ordinal)
                && r.FilterCategory == record.FilterCategory);

            UserModerationRecord stored = CloneUserRecord(record);
            stored.PlatformId = normalizedPlatformId;
            stored.PlatformUserId = normalizedUserId;

            if (stored.Id == Guid.Empty)
            {
                stored.Id = existingByKey?.Id ?? Guid.NewGuid();
            }
            else if (existingByKey is not null && existingByKey.Id != stored.Id)
            {
                _ = this._userRecords.Remove(existingByKey.Id);
            }

            if (stored.UpdatedAtUtc == default)
            {
                stored.UpdatedAtUtc = this._timeProvider.GetUtcNow();
            }

            this._userRecords[stored.Id] = stored;
            return ValueTask.FromResult(CloneUserRecord(stored));
        }
    }

    /// <inheritdoc />
    public ValueTask<int> ResetUserStrikesAsync(
        Guid workspaceId,
        string platformId,
        string platformUserId,
        ModerationFilterCategory? filterCategory = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(platformId);
        ArgumentException.ThrowIfNullOrWhiteSpace(platformUserId);
        cancellationToken.ThrowIfCancellationRequested();

        string normalizedPlatformId = NormalizeIdentifier(platformId);
        string normalizedUserId = NormalizeIdentifier(platformUserId);
        DateTimeOffset now = this._timeProvider.GetUtcNow();

        lock (this._lock)
        {
            int count = 0;

            foreach (UserModerationRecord record in this._userRecords.Values)
            {
                if (record.WorkspaceId == workspaceId
                    && string.Equals(record.PlatformId, normalizedPlatformId, StringComparison.Ordinal)
                    && string.Equals(record.PlatformUserId, normalizedUserId, StringComparison.Ordinal)
                    && (!filterCategory.HasValue || record.FilterCategory == filterCategory.Value)
                    && record.StrikeCount > 0)
                {
                    record.StrikeCount = 0;
                    record.LastOffenseAtUtc = null;
                    record.UpdatedAtUtc = now;
                    count++;
                }
            }

            return ValueTask.FromResult(count);
        }
    }

    /// <inheritdoc />
    public ValueTask<IReadOnlyList<ModerationPermit>> GetActivePermitsAsync(
        Guid workspaceId,
        string? platformId = null,
        string? platformUserId = null,
        DateTimeOffset? utcNow = null,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        DateTimeOffset now = utcNow ?? this._timeProvider.GetUtcNow();
        string? normalizedPlatformId = string.IsNullOrWhiteSpace(platformId) ? null : NormalizeIdentifier(platformId);
        string? normalizedUserId = string.IsNullOrWhiteSpace(platformUserId) ? null : NormalizeIdentifier(platformUserId);

        lock (this._lock)
        {
            List<ModerationPermit> results =
            [
                .. this._permits.Values
                    .Where(p =>
                        p.WorkspaceId == workspaceId
                        && p.RemainingUses > 0
                        && p.ExpiresAtUtc > now
                        && (normalizedPlatformId is null || string.Equals(p.PlatformId, normalizedPlatformId, StringComparison.Ordinal))
                        && (normalizedUserId is null || string.Equals(p.PlatformUserId, normalizedUserId, StringComparison.Ordinal)))
                    .OrderBy(static p => p.ExpiresAtUtc)
                    .ThenBy(static p => p.GrantedAtUtc)
                    .Select(ClonePermit),
            ];

            return ValueTask.FromResult<IReadOnlyList<ModerationPermit>>(results);
        }
    }

    /// <inheritdoc />
    public ValueTask<ModerationPermit> UpsertPermitAsync(ModerationPermit permit, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(permit);
        ArgumentException.ThrowIfNullOrWhiteSpace(permit.PlatformId);
        ArgumentException.ThrowIfNullOrWhiteSpace(permit.PlatformUserId);
        cancellationToken.ThrowIfCancellationRequested();

        lock (this._lock)
        {
            ModerationPermit stored = ClonePermit(permit);
            stored.PlatformId = NormalizeIdentifier(stored.PlatformId);
            stored.PlatformUserId = NormalizeIdentifier(stored.PlatformUserId);

            if (stored.Id == Guid.Empty)
            {
                stored.Id = Guid.NewGuid();
            }

            if (stored.GrantedAtUtc == default)
            {
                stored.GrantedAtUtc = this._timeProvider.GetUtcNow();
            }

            this._permits[stored.Id] = stored;
            return ValueTask.FromResult(ClonePermit(stored));
        }
    }

    /// <inheritdoc />
    public ValueTask<bool> TryConsumePermitAsync(
        Guid workspaceId,
        string platformId,
        string platformUserId,
        ModerationFilterCategory filterCategory,
        DateTimeOffset? utcNow = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(platformId);
        ArgumentException.ThrowIfNullOrWhiteSpace(platformUserId);
        cancellationToken.ThrowIfCancellationRequested();

        DateTimeOffset now = utcNow ?? this._timeProvider.GetUtcNow();
        string normalizedPlatformId = NormalizeIdentifier(platformId);
        string normalizedUserId = NormalizeIdentifier(platformUserId);

        lock (this._lock)
        {
            ModerationPermit? permit = this._permits.Values
                .Where(p =>
                    p.WorkspaceId == workspaceId
                    && string.Equals(p.PlatformId, normalizedPlatformId, StringComparison.Ordinal)
                    && string.Equals(p.PlatformUserId, normalizedUserId, StringComparison.Ordinal)
                    && p.FilterCategory == filterCategory
                    && p.RemainingUses > 0
                    && p.ExpiresAtUtc > now)
                .OrderBy(static p => p.ExpiresAtUtc)
                .ThenBy(static p => p.GrantedAtUtc)
                .FirstOrDefault();

            if (permit is null)
            {
                return ValueTask.FromResult(false);
            }

            permit.RemainingUses--;
            if (permit.RemainingUses <= 0)
            {
                _ = this._permits.Remove(permit.Id);
            }

            return ValueTask.FromResult(true);
        }
    }

    /// <inheritdoc />
    public ValueTask<bool> RevokePermitAsync(Guid workspaceId, Guid permitId, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        lock (this._lock)
        {
            if (this._permits.TryGetValue(permitId, out ModerationPermit? permit) && permit.WorkspaceId == workspaceId)
            {
                _ = this._permits.Remove(permitId);
                return ValueTask.FromResult(true);
            }

            return ValueTask.FromResult(false);
        }
    }

    /// <inheritdoc />
    public ValueTask<int> PruneExpiredPermitsAsync(DateTimeOffset? utcNow = null, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        DateTimeOffset now = utcNow ?? this._timeProvider.GetUtcNow();

        lock (this._lock)
        {
            List<Guid> toRemove =
            [
                .. this._permits.Values
                    .Where(p => p.RemainingUses <= 0 || p.ExpiresAtUtc <= now)
                    .Select(static p => p.Id),
            ];

            foreach (Guid id in toRemove)
            {
                _ = this._permits.Remove(id);
            }

            return ValueTask.FromResult(toRemove.Count);
        }
    }

    /// <inheritdoc />
    public ValueTask<IReadOnlyList<BlocklistSubscription>> GetBlocklistSubscriptionsAsync(
        Guid? workspaceId,
        bool includeInstanceWide = true,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        lock (this._lock)
        {
            List<BlocklistSubscription> results =
            [
                .. this._subscriptions.Values
                    .Where(s => workspaceId is null
                        ? s.WorkspaceId is null
                        : s.WorkspaceId == workspaceId || (includeInstanceWide && s.WorkspaceId is null))
                    .OrderBy(static s => s.Name, StringComparer.OrdinalIgnoreCase)
                    .ThenBy(static s => s.Id)
                    .Select(CloneSubscription),
            ];

            return ValueTask.FromResult<IReadOnlyList<BlocklistSubscription>>(results);
        }
    }

    /// <inheritdoc />
    public ValueTask<IReadOnlyList<BlocklistSubscription>> GetAllEnabledBlocklistSubscriptionsAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        lock (this._lock)
        {
            List<BlocklistSubscription> results =
            [
                .. this._subscriptions.Values
                    .Where(static s => s.IsEnabled)
                    .OrderBy(static s => s.Name, StringComparer.OrdinalIgnoreCase)
                    .ThenBy(static s => s.Id)
                    .Select(CloneSubscription),
            ];

            return ValueTask.FromResult<IReadOnlyList<BlocklistSubscription>>(results);
        }
    }

    /// <inheritdoc />
    public ValueTask<BlocklistSubscription?> GetBlocklistSubscriptionByIdAsync(Guid subscriptionId, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        lock (this._lock)
        {
            return ValueTask.FromResult(
                this._subscriptions.TryGetValue(subscriptionId, out BlocklistSubscription? subscription)
                    ? CloneSubscription(subscription)
                    : null);
        }
    }

    /// <inheritdoc />
    public ValueTask<BlocklistSubscription> UpsertBlocklistSubscriptionAsync(BlocklistSubscription subscription, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(subscription);
        cancellationToken.ThrowIfCancellationRequested();

        lock (this._lock)
        {
            DateTimeOffset now = this._timeProvider.GetUtcNow();
            BlocklistSubscription stored = CloneSubscription(subscription);
            if (stored.Id == Guid.Empty)
            {
                stored.Id = Guid.NewGuid();
            }

            if (stored.CreatedAtUtc == default)
            {
                stored.CreatedAtUtc = this._subscriptions.TryGetValue(stored.Id, out BlocklistSubscription? existing)
                    ? existing.CreatedAtUtc
                    : now;
            }

            if (stored.UpdatedAtUtc == default)
            {
                stored.UpdatedAtUtc = now;
            }

            this._subscriptions[stored.Id] = stored;
            return ValueTask.FromResult(CloneSubscription(stored));
        }
    }

    /// <inheritdoc />
    public ValueTask<bool> DeleteBlocklistSubscriptionAsync(Guid subscriptionId, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        lock (this._lock)
        {
            return ValueTask.FromResult(this._subscriptions.Remove(subscriptionId));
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
