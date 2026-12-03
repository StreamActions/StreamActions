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

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using StreamActions.Core.Entities.Features;
using StreamActions.Core.Entities.Permissions;
using StreamActions.Core.Permissions;
using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using System.Text.Json;

namespace StreamActions.Core.Loyalty;

/// <summary>
/// Thread-safe write-behind viewer profile service implementing identity/telemetry coalescing,
/// chat XP leveling, milestone permission group promotion, profile merging, and GDPR erasure.
/// </summary>
/// <param name="profileStore">Optional viewer profile store.</param>
/// <param name="settingsStore">Optional loyalty settings store.</param>
/// <param name="permissionStore">Optional permission store for milestone rank group grants.</param>
/// <param name="eventBus">Optional event bus.</param>
/// <param name="timeProvider">Optional time provider; defaults to <see cref="TimeProvider.System"/>.</param>
/// <param name="logger">Optional logger.</param>
[method: ActivatorUtilitiesConstructor]
public sealed partial class ViewerProfileService(
    IViewerProfileStore? profileStore = null,
    ILoyaltySettingsStore? settingsStore = null,
    IPermissionStore? permissionStore = null,
    IEventBus? eventBus = null,
    TimeProvider? timeProvider = null,
    ILogger<ViewerProfileService>? logger = null) : IViewerProfileService
{
    /// <summary>
    /// JSON serializer options for parsing <see cref="WorkspaceLoyaltySettings.RankTiersJson"/>.
    /// </summary>
    private static readonly JsonSerializerOptions _rankJsonOptions = new(JsonSerializerDefaults.Web);

    /// <summary>
    /// Optional persistence store for viewer profiles.
    /// </summary>
    private readonly IViewerProfileStore? _profileStore = profileStore;

    /// <summary>
    /// Optional persistence store for workspace loyalty settings.
    /// </summary>
    private readonly ILoyaltySettingsStore? _settingsStore = settingsStore;

    /// <summary>
    /// Optional permission store for granting milestone custom permission groups on level-up.
    /// </summary>
    private readonly IPermissionStore? _permissionStore = permissionStore;

    /// <summary>
    /// Optional event bus for publishing <see cref="ViewerLevelUpEvent"/> and <see cref="PermissionsInvalidatedEvent"/>.
    /// </summary>
    private readonly IEventBus? _eventBus = eventBus;

    /// <summary>
    /// Time provider used for cooldowns, timestamps, and active viewer windows.
    /// </summary>
    private readonly TimeProvider _timeProvider = timeProvider ?? TimeProvider.System;

    /// <summary>
    /// Logger used for diagnostic warnings.
    /// </summary>
    private readonly ILogger<ViewerProfileService> _logger = logger ?? NullLogger<ViewerProfileService>.Instance;

    /// <summary>
    /// Write-behind cache entries keyed by normalized <c>(WorkspaceId, PlatformId, PlatformUserId)</c>.
    /// </summary>
    private readonly ConcurrentDictionary<ViewerCacheKey, ViewerProfileCacheEntry> _cache = new();

    /// <summary>
    /// Per-key semaphores preventing concurrent initial database seeding for the same viewer.
    /// </summary>
    private readonly ConcurrentDictionary<ViewerCacheKey, SemaphoreSlim> _seedLocks = new();

    /// <inheritdoc/>
    public async ValueTask ObserveIdentityAsync(
        Guid workspaceId,
        string platformId,
        string platformUserId,
        string login,
        string displayName,
        CancellationToken cancellationToken = default)
    {
        ViewerCacheKey key = NormalizeKey(workspaceId, platformId, platformUserId);
        ViewerProfileCacheEntry entry = await this.GetOrSeedEntryAsync(key, cancellationToken).ConfigureAwait(false);
        _ = entry.ObserveIdentity(login, displayName, this._timeProvider.GetUtcNow());
    }

    /// <inheritdoc/>
    public async ValueTask ObserveChatMessageAsync(
        Guid workspaceId,
        string platformId,
        string platformUserId,
        string login,
        string displayName,
        CancellationToken cancellationToken = default)
    {
        ViewerCacheKey key = NormalizeKey(workspaceId, platformId, platformUserId);
        DateTimeOffset now = this._timeProvider.GetUtcNow();

        ViewerProfileCacheEntry entry = await this.GetOrSeedEntryAsync(key, cancellationToken).ConfigureAwait(false);
        _ = entry.ObserveIdentity(login, displayName, now);
        entry.RecordActivity(now);

        WorkspaceLoyaltySettings settings = this._settingsStore is null
            ? new WorkspaceLoyaltySettings { WorkspaceId = workspaceId }
            : await this._settingsStore.GetOrDefaultAsync(workspaceId, cancellationToken).ConfigureAwait(false);

        if (!settings.IsLoyaltyEnabled || !settings.IsXpEnabled || settings.XpPerChatMessage <= 0L)
        {
            return;
        }

        TimeSpan cooldown = TimeSpan.FromSeconds(Math.Max(0, settings.XpChatCooldownSeconds));
        (bool awarded, long previousTotalXp, long newTotalXp) = entry.TryAwardChatXp(now, cooldown, settings.XpPerChatMessage);
        if (!awarded)
        {
            return;
        }

        int previousLevel = this.CalculateLevel(previousTotalXp, settings.XpBaseRequirement, settings.XpGrowthFactor);
        int newLevel = this.CalculateLevel(newTotalXp, settings.XpBaseRequirement, settings.XpGrowthFactor);
        if (newLevel <= previousLevel)
        {
            return;
        }

        IReadOnlyList<LoyaltyRankTier> tiers = ParseRankTiers(settings.RankTiersJson);
        LoyaltyRankTier? activeRank = ResolveRankTierForLevel(tiers, newLevel);
        Guid? grantedGroupId = await this.GrantMilestoneGroupsAsync(
            workspaceId,
            key.PlatformId,
            key.PlatformUserId,
            entry.LastKnownLogin,
            previousLevel,
            newLevel,
            tiers,
            now,
            cancellationToken).ConfigureAwait(false);

        if (this._eventBus is not null)
        {
            string effectiveDisplayName = !string.IsNullOrWhiteSpace(entry.LastKnownDisplayName)
                ? entry.LastKnownDisplayName
                : entry.LastKnownLogin;

            await this._eventBus.PublishAsync(
                new ViewerLevelUpEvent(
                    workspaceId,
                    key.PlatformId,
                    key.PlatformUserId,
                    effectiveDisplayName,
                    previousLevel,
                    newLevel,
                    newTotalXp,
                    activeRank?.Title,
                    grantedGroupId ?? activeRank?.GrantedGroupId,
                    now),
                cancellationToken).ConfigureAwait(false);
        }
    }

    /// <inheritdoc/>
    public async ValueTask RecordWatchTimeAsync(
        Guid workspaceId,
        string platformId,
        string platformUserId,
        long watchTimeSecondsDelta,
        string? login = null,
        string? displayName = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(watchTimeSecondsDelta);

        ViewerCacheKey key = NormalizeKey(workspaceId, platformId, platformUserId);
        DateTimeOffset now = this._timeProvider.GetUtcNow();
        ViewerProfileCacheEntry entry = await this.GetOrSeedEntryAsync(key, cancellationToken).ConfigureAwait(false);

        if (!string.IsNullOrWhiteSpace(login) || !string.IsNullOrWhiteSpace(displayName))
        {
            _ = entry.ObserveIdentity(
                login ?? entry.LastKnownLogin,
                displayName ?? entry.LastKnownDisplayName,
                now);
        }

        if (watchTimeSecondsDelta > 0L)
        {
            entry.AddWatchTimeDelta(watchTimeSecondsDelta, now);
        }
        else
        {
            entry.RecordActivity(now);
        }
    }

    /// <inheritdoc/>
    public async ValueTask<FollowRecordResult> RecordFollowAsync(
        Guid workspaceId,
        string platformId,
        string platformUserId,
        string? login,
        string? displayName,
        DateTimeOffset followedAtUtc,
        CancellationToken cancellationToken = default)
    {
        ViewerCacheKey key = NormalizeKey(workspaceId, platformId, platformUserId);

        if (this._profileStore is null)
        {
            ViewerProfileCacheEntry entry = await this.GetOrSeedEntryAsync(key, cancellationToken).ConfigureAwait(false);
            bool isFirst = !entry.HasEverFollowed;
            entry.ApplyFollowState(followedAtUtc, login, displayName);
            ViewerLoyaltyProfile snapshot = entry.ToEffectiveProfile(persisted: null, this._timeProvider.GetUtcNow());
            return new FollowRecordResult(isFirst, snapshot.FirstFollowedAtUtc ?? followedAtUtc, snapshot);
        }

        FollowRecordResult result = await this._profileStore.RecordFollowAsync(
            workspaceId,
            key.PlatformId,
            key.PlatformUserId,
            login,
            displayName,
            followedAtUtc,
            cancellationToken).ConfigureAwait(false);

        if (this._cache.TryGetValue(key, out ViewerProfileCacheEntry? cached))
        {
            cached.ApplyFollowState(result.FirstFollowedAtUtc, login, displayName);
        }

        return result;
    }

    /// <inheritdoc/>
    public async ValueTask<bool> HasEverFollowedAsync(
        Guid workspaceId,
        string platformId,
        string platformUserId,
        CancellationToken cancellationToken = default)
    {
        ViewerCacheKey key = NormalizeKey(workspaceId, platformId, platformUserId);

        return (this._cache.TryGetValue(key, out ViewerProfileCacheEntry? cached) && cached.HasEverFollowed) || (this._profileStore is not null
            && await this._profileStore.HasEverFollowedAsync(
                workspaceId,
                key.PlatformId,
                key.PlatformUserId,
                cancellationToken).ConfigureAwait(false));
    }

    /// <inheritdoc/>
    public async ValueTask<ViewerLoyaltyProfile?> GetEffectiveProfileAsync(
        Guid workspaceId,
        string platformId,
        string platformUserId,
        CancellationToken cancellationToken = default)
    {
        ViewerCacheKey key = NormalizeKey(workspaceId, platformId, platformUserId);

        ViewerLoyaltyProfile? persisted = this._profileStore is null
            ? null
            : await this._profileStore.GetProfileAsync(
                workspaceId,
                key.PlatformId,
                key.PlatformUserId,
                cancellationToken).ConfigureAwait(false);

        DateTimeOffset now = this._timeProvider.GetUtcNow();
        return this._cache.TryGetValue(key, out ViewerProfileCacheEntry? cached)
            ? persisted is null && !cached.IsIdentityDirty && !cached.IsTelemetryDirty
                ? null
                : cached.ToEffectiveProfile(persisted, now)
            : persisted;
    }

    /// <inheritdoc/>
    public int CalculateLevel(long totalChatXp, double baseRequirement = 100.0, double growthFactor = 1.5)
    {
        if (totalChatXp <= 0L)
        {
            return 0;
        }

        double effectiveBase = baseRequirement > 0.0 ? baseRequirement : 100.0;
        double effectiveGrowth = growthFactor > 0.0 ? growthFactor : 1.5;

        double estimate = Math.Pow(totalChatXp / effectiveBase, 1.0 / effectiveGrowth);
        int level = estimate >= int.MaxValue ? int.MaxValue - 1 : Math.Max(0, (int)Math.Floor(estimate));

        while (level > 0 && totalChatXp < this.GetRequiredXpForLevel(level, effectiveBase, effectiveGrowth))
        {
            level--;
        }

        while (level < int.MaxValue && totalChatXp >= this.GetRequiredXpForLevel(level + 1, effectiveBase, effectiveGrowth))
        {
            level++;
        }

        return level;
    }

    /// <inheritdoc/>
    public long GetRequiredXpForLevel(int level, double baseRequirement = 100.0, double growthFactor = 1.5)
    {
        if (level <= 0)
        {
            return 0L;
        }

        double effectiveBase = baseRequirement > 0.0 ? baseRequirement : 100.0;
        double effectiveGrowth = growthFactor > 0.0 ? growthFactor : 1.5;
        double raw = effectiveBase * Math.Pow(level, effectiveGrowth);

        return double.IsInfinity(raw) || raw >= long.MaxValue
            ? long.MaxValue
            : (long)Math.Floor(raw);
    }

    /// <inheritdoc/>
    public string? GetRankTitleForLevel(int level, string? rankTiersJson)
    {
        IReadOnlyList<LoyaltyRankTier> tiers = ParseRankTiers(rankTiersJson);
        return ResolveRankTierForLevel(tiers, level)?.Title;
    }

    /// <inheritdoc/>
    public async ValueTask<ViewerProfileFlushSummary> FlushDirtyEntriesAsync(CancellationToken cancellationToken = default)
    {
        DateTimeOffset now = this._timeProvider.GetUtcNow();
        List<(ViewerProfileCacheEntry Entry, ViewerIdentityFlushItem Item)> identityBatch = [];
        List<(ViewerProfileCacheEntry Entry, ViewerTelemetryFlushItem Item)> telemetryBatch = [];

        foreach (ViewerProfileCacheEntry entry in this._cache.Values)
        {
            if (entry.TryDrainIdentity(now, out ViewerIdentityFlushItem? idItem) && idItem is not null)
            {
                identityBatch.Add((entry, idItem));
            }

            if (entry.TryDrainTelemetry(out ViewerTelemetryFlushItem? telItem) && telItem is not null)
            {
                telemetryBatch.Add((entry, telItem));
            }
        }

        int identityCount = 0;
        if (identityBatch.Count > 0 && this._profileStore is not null)
        {
            List<ViewerIdentityFlushItem> items = [.. identityBatch.Select(static x => x.Item)];
            try
            {
                await this._profileStore.FlushIdentityUpdatesAsync(items, cancellationToken).ConfigureAwait(false);
                identityCount = items.Count;
            }
            catch
            {
                foreach ((ViewerProfileCacheEntry entry, ViewerIdentityFlushItem item) in identityBatch)
                {
                    entry.RestoreIdentityFailure(item);
                }

                foreach ((ViewerProfileCacheEntry entry, ViewerTelemetryFlushItem item) in telemetryBatch)
                {
                    entry.RestoreTelemetryFailure(item);
                }

                throw;
            }
        }
        else if (identityBatch.Count > 0)
        {
            identityCount = identityBatch.Count;
        }

        int telemetryCount = 0;
        if (telemetryBatch.Count > 0 && this._profileStore is not null)
        {
            List<ViewerTelemetryFlushItem> items = [.. telemetryBatch.Select(static x => x.Item)];
            try
            {
                await this._profileStore.FlushTelemetryDeltasAsync(items, cancellationToken).ConfigureAwait(false);
                foreach ((ViewerProfileCacheEntry entry, ViewerTelemetryFlushItem item) in telemetryBatch)
                {
                    entry.AcknowledgeTelemetryFlushed(item);
                }

                telemetryCount = items.Count;
            }
            catch
            {
                foreach ((ViewerProfileCacheEntry entry, ViewerTelemetryFlushItem item) in telemetryBatch)
                {
                    entry.RestoreTelemetryFailure(item);
                }

                throw;
            }
        }
        else if (telemetryBatch.Count > 0)
        {
            foreach ((ViewerProfileCacheEntry entry, ViewerTelemetryFlushItem item) in telemetryBatch)
            {
                entry.AcknowledgeTelemetryFlushed(item);
            }

            telemetryCount = telemetryBatch.Count;
        }

        return new ViewerProfileFlushSummary(identityCount, telemetryCount);
    }

    /// <inheritdoc/>
    public async ValueTask<ViewerProfileMergeResult> MergeViewerProfilesAsync(
        Guid workspaceId,
        string sourcePlatformId,
        string sourcePlatformUserId,
        string targetPlatformId,
        string targetPlatformUserId,
        CancellationToken cancellationToken = default)
    {
        ViewerCacheKey sourceKey = NormalizeKey(workspaceId, sourcePlatformId, sourcePlatformUserId);
        ViewerCacheKey targetKey = NormalizeKey(workspaceId, targetPlatformId, targetPlatformUserId);

        if (sourceKey.Equals(targetKey))
        {
            throw new ArgumentException("Source and target viewer identities must differ.", nameof(targetPlatformUserId));
        }

        await this.FlushSpecificEntriesAsync([sourceKey, targetKey], cancellationToken).ConfigureAwait(false);

        ViewerProfileMergeResult result;
        if (this._profileStore is null)
        {
            _ = this._cache.TryRemove(sourceKey, out ViewerProfileCacheEntry? evictedSource);
            evictedSource?.ClearOnEviction();
            _ = this._cache.TryRemove(targetKey, out ViewerProfileCacheEntry? evictedTarget);
            evictedTarget?.ClearOnEviction();
            result = new ViewerProfileMergeResult(evictedSource is not null, null, 0);
        }
        else
        {
            result = await this._profileStore.MergeProfilesAsync(
                workspaceId,
                sourceKey.PlatformId,
                sourceKey.PlatformUserId,
                targetKey.PlatformId,
                targetKey.PlatformUserId,
                cancellationToken).ConfigureAwait(false);

            if (this._cache.TryRemove(sourceKey, out ViewerProfileCacheEntry? evictedSource))
            {
                evictedSource.ClearOnEviction();
            }

            if (this._cache.TryRemove(targetKey, out ViewerProfileCacheEntry? evictedTarget))
            {
                evictedTarget.ClearOnEviction();
            }
        }

        if (this._eventBus is not null)
        {
            await this._eventBus.PublishAsync(new PermissionsInvalidatedEvent(workspaceId), cancellationToken).ConfigureAwait(false);
        }

        return result;
    }

    /// <inheritdoc/>
    public async ValueTask<ViewerDataErasureResult> DeleteViewerDataAsync(
        Guid workspaceId,
        string platformId,
        string platformUserId,
        CancellationToken cancellationToken = default)
    {
        ViewerCacheKey key = NormalizeKey(workspaceId, platformId, platformUserId);

        if (this._cache.TryRemove(key, out ViewerProfileCacheEntry? evicted))
        {
            evicted.ClearOnEviction();
        }

        ViewerDataErasureResult result = this._profileStore is null
            ? new ViewerDataErasureResult(0, 0, 0, 0, 0, 0, 0, 0)
            : await this._profileStore.DeleteViewerDataAsync(
                workspaceId,
                key.PlatformId,
                key.PlatformUserId,
                cancellationToken).ConfigureAwait(false);

        if (this._eventBus is not null)
        {
            await this._eventBus.PublishAsync(new PermissionsInvalidatedEvent(workspaceId), cancellationToken).ConfigureAwait(false);
        }

        return result;
    }

    /// <inheritdoc/>
    public IReadOnlyList<ViewerLoyaltyProfile> GetActiveViewers(Guid workspaceId, TimeSpan activeWindow)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(activeWindow, TimeSpan.Zero);

        DateTimeOffset now = this._timeProvider.GetUtcNow();
        DateTimeOffset cutoff = now - activeWindow;
        List<ViewerLoyaltyProfile> active = [];

        foreach (ViewerProfileCacheEntry entry in this._cache.Values)
        {
            if (entry.WorkspaceId != workspaceId)
            {
                continue;
            }

            DateTimeOffset? lastActivity = entry.LastActivityAtUtc;
            if (lastActivity.HasValue && lastActivity.Value >= cutoff)
            {
                active.Add(entry.ToEffectiveProfile(persisted: null, now));
            }
        }

        return active;
    }

    /// <summary>
    /// Normalizes the workspace and platform identity into a deterministic cache key.
    /// </summary>
    [SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase", Justification = "StreamActions normalizes platform and user identifiers to lowercase invariant.")]
    private static ViewerCacheKey NormalizeKey(Guid workspaceId, string platformId, string platformUserId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(platformId);
        ArgumentException.ThrowIfNullOrWhiteSpace(platformUserId);

        return new ViewerCacheKey(
            workspaceId,
            platformId.Trim().ToLowerInvariant(),
            platformUserId.Trim().ToLowerInvariant());
    }

    /// <summary>
    /// Parses serialized rank tiers safely, returning an empty list on invalid or blank JSON.
    /// </summary>
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Malformed rank tier JSON must degrade gracefully without breaking chat XP processing.")]
    private static IReadOnlyList<LoyaltyRankTier> ParseRankTiers(string? rankTiersJson)
    {
        if (string.IsNullOrWhiteSpace(rankTiersJson))
        {
            return [];
        }

        try
        {
            List<LoyaltyRankTier>? parsed = JsonSerializer.Deserialize<List<LoyaltyRankTier>>(rankTiersJson, _rankJsonOptions);
            return parsed is null
                ? []
                : [.. parsed.Where(static t => !string.IsNullOrWhiteSpace(t.Title)).OrderBy(static t => t.MinLevel)];
        }
        catch (Exception)
        {
            return [];
        }
    }

    /// <summary>
    /// Resolves the highest rank tier whose <see cref="LoyaltyRankTier.MinLevel"/> is at or below <paramref name="level"/>.
    /// </summary>
    private static LoyaltyRankTier? ResolveRankTierForLevel(IReadOnlyList<LoyaltyRankTier> tiers, int level)
    {
        LoyaltyRankTier? match = null;
        foreach (LoyaltyRankTier tier in tiers)
        {
            if (tier.MinLevel <= level && (match is null || tier.MinLevel >= match.MinLevel))
            {
                match = tier;
            }
        }

        return match;
    }

    /// <summary>
    /// Retrieves an existing cache entry or seeds one from <see cref="IViewerProfileStore"/> under a per-key lock.
    /// </summary>
    private async ValueTask<ViewerProfileCacheEntry> GetOrSeedEntryAsync(
        ViewerCacheKey key,
        CancellationToken cancellationToken)
    {
        if (this._cache.TryGetValue(key, out ViewerProfileCacheEntry? existing))
        {
            return existing;
        }

        SemaphoreSlim gate = this._seedLocks.GetOrAdd(key, static _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (this._cache.TryGetValue(key, out existing))
            {
                return existing;
            }

            ViewerLoyaltyProfile? stored = this._profileStore is null
                ? null
                : await this._profileStore.GetProfileAsync(
                    key.WorkspaceId,
                    key.PlatformId,
                    key.PlatformUserId,
                    cancellationToken).ConfigureAwait(false);

            ViewerProfileCacheEntry seeded = stored is not null
                ? ViewerProfileCacheEntry.FromPersisted(stored)
                : new ViewerProfileCacheEntry(key.WorkspaceId, key.PlatformId, key.PlatformUserId);

            this._cache[key] = seeded;
            return seeded;
        }
        finally
        {
            _ = gate.Release();
        }
    }

    /// <summary>
    /// Flushes dirty identity and telemetry data for specific cache keys prior to transactional merge operations.
    /// </summary>
    private async ValueTask FlushSpecificEntriesAsync(
        IReadOnlyList<ViewerCacheKey> keys,
        CancellationToken cancellationToken)
    {
        if (this._profileStore is null)
        {
            return;
        }

        DateTimeOffset now = this._timeProvider.GetUtcNow();
        List<(ViewerProfileCacheEntry Entry, ViewerIdentityFlushItem Item)> identityBatch = [];
        List<(ViewerProfileCacheEntry Entry, ViewerTelemetryFlushItem Item)> telemetryBatch = [];

        foreach (ViewerCacheKey key in keys)
        {
            if (!this._cache.TryGetValue(key, out ViewerProfileCacheEntry? entry))
            {
                continue;
            }

            if (entry.TryDrainIdentity(now, out ViewerIdentityFlushItem? idItem) && idItem is not null)
            {
                identityBatch.Add((entry, idItem));
            }

            if (entry.TryDrainTelemetry(out ViewerTelemetryFlushItem? telItem) && telItem is not null)
            {
                telemetryBatch.Add((entry, telItem));
            }
        }

        if (identityBatch.Count > 0)
        {
            await this._profileStore.FlushIdentityUpdatesAsync(
                [.. identityBatch.Select(static x => x.Item)],
                cancellationToken).ConfigureAwait(false);
        }

        if (telemetryBatch.Count > 0)
        {
            await this._profileStore.FlushTelemetryDeltasAsync(
                [.. telemetryBatch.Select(static x => x.Item)],
                cancellationToken).ConfigureAwait(false);

            foreach ((ViewerProfileCacheEntry entry, ViewerTelemetryFlushItem item) in telemetryBatch)
            {
                entry.AcknowledgeTelemetryFlushed(item);
            }
        }
    }

    /// <summary>
    /// Grants milestone custom workspace permission groups crossed between <paramref name="previousLevel"/> and <paramref name="newLevel"/>.
    /// </summary>
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Milestone group grant failures are logged without blocking level-up events.")]
    private async ValueTask<Guid?> GrantMilestoneGroupsAsync(
        Guid workspaceId,
        string platformId,
        string platformUserId,
        string login,
        int previousLevel,
        int newLevel,
        IReadOnlyList<LoyaltyRankTier> tiers,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        if (this._permissionStore is null)
        {
            return null;
        }

        List<Guid> candidateGroupIds =
        [
            .. tiers
                .Where(t => t.MinLevel > previousLevel && t.MinLevel <= newLevel && t.GrantedGroupId.HasValue)
                .OrderBy(static t => t.MinLevel)
                .Select(static t => t.GrantedGroupId!.Value)
                .Distinct(),
        ];

        if (candidateGroupIds.Count == 0)
        {
            return null;
        }

        try
        {
            IReadOnlyList<PermissionGroup> workspaceGroups = await this._permissionStore
                .GetGroupsAsync(workspaceId, cancellationToken)
                .ConfigureAwait(false);

            HashSet<Guid> customWorkspaceGroupIds =
            [
                .. workspaceGroups
                    .Where(g => g.WorkspaceId == workspaceId && g.MappedPlatformDesignation is null)
                    .Select(static g => g.Id),
            ];

            Guid? lastGranted = null;
            foreach (Guid groupId in candidateGroupIds)
            {
                if (!customWorkspaceGroupIds.Contains(groupId))
                {
                    continue;
                }

                await this._permissionStore.AddGroupMemberAsync(
                    new PermissionGroupMember
                    {
                        Id = Guid.CreateVersion7(),
                        GroupId = groupId,
                        PlatformId = platformId,
                        PlatformUserId = platformUserId,
                        LastKnownUsername = string.IsNullOrWhiteSpace(login) ? null : login,
                        AddedAtUtc = now,
                    },
                    cancellationToken).ConfigureAwait(false);

                lastGranted = groupId;
            }

            return lastGranted;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            LogMilestoneGroupGrantFailed(this._logger, workspaceId, platformId, platformUserId, ex);
            return null;
        }
    }

    /// <summary>
    /// Logs a failure while granting a milestone permission group on viewer level-up.
    /// </summary>
    [LoggerMessage(Level = LogLevel.Warning, Message = "Failed to grant milestone permission group for workspace {WorkspaceId}, platform {PlatformId}, user {PlatformUserId}.")]
    private static partial void LogMilestoneGroupGrantFailed(ILogger logger, Guid workspaceId, string platformId, string platformUserId, Exception exception);

    /// <summary>
    /// Normalized cache key identifying a viewer within a workspace.
    /// </summary>
    /// <param name="WorkspaceId">The workspace identifier.</param>
    /// <param name="PlatformId">The normalized platform identifier.</param>
    /// <param name="PlatformUserId">The normalized platform-specific user identifier.</param>
    private readonly record struct ViewerCacheKey(
        Guid WorkspaceId,
        string PlatformId,
        string PlatformUserId);
}
