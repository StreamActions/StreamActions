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
using StreamActions.Core.Entities.Features;
using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;

namespace StreamActions.Core.Loyalty;

/// <summary>
/// Default implementation of <see cref="ILoyaltyPointsService"/> managing loyalty point balances,
/// tiered payouts, watch-time ticks, subscription/gift bonuses, atomic transfers, and inactivity decay.
/// </summary>
/// <remarks>
/// <para>
/// Initializes a new instance of the <see cref="LoyaltyPointsService"/> class.
/// </para>
/// </remarks>
/// <param name="profileStore">Optional viewer profile store.</param>
/// <param name="settingsStore">Optional loyalty settings store.</param>
/// <param name="viewerProfileService">Optional viewer profile service.</param>
/// <param name="timeProvider">Optional time provider; defaults to <see cref="TimeProvider.System"/>.</param>
[method: ActivatorUtilitiesConstructor]
public sealed class LoyaltyPointsService(
    IViewerProfileStore? profileStore = null,
    ILoyaltySettingsStore? settingsStore = null,
    IViewerProfileService? viewerProfileService = null,
    TimeProvider? timeProvider = null) : ILoyaltyPointsService
{
    /// <summary>
    /// Default lookback window for <see cref="GiveAllActiveAsync"/> when none is specified.
    /// </summary>
    private static readonly TimeSpan _defaultActiveWindow = TimeSpan.FromMinutes(15);

    /// <summary>
    /// Optional persistence store for viewer loyalty profiles.
    /// </summary>
    private readonly IViewerProfileStore? _profileStore = profileStore;

    /// <summary>
    /// Optional persistence store for workspace loyalty settings.
    /// </summary>
    private readonly ILoyaltySettingsStore? _settingsStore = settingsStore;

    /// <summary>
    /// Optional viewer profile service providing watch-time coalescing and active viewer snapshots.
    /// </summary>
    private readonly IViewerProfileService? _viewerProfileService = viewerProfileService;

    /// <summary>
    /// Time provider used for inactivity decay cutoff calculations.
    /// </summary>
    private readonly TimeProvider _timeProvider = timeProvider ?? TimeProvider.System;

    /// <summary>
    /// Per-viewer semaphores serializing <see cref="TakePointsAsync"/> clamp-at-zero checks.
    /// </summary>
    private readonly ConcurrentDictionary<ViewerIdentityKey, SemaphoreSlim> _takeLocks = new();

    /// <summary>
    /// Per-sender semaphores serializing point transfer cooldown checks and executions.
    /// </summary>
    private readonly ConcurrentDictionary<string, SemaphoreSlim> _transferCooldownLocks = new(StringComparer.Ordinal);

    /// <summary>
    /// Last successful point transfer timestamps keyed by canonical profile or normalized sender key.
    /// </summary>
    private readonly ConcurrentDictionary<string, DateTimeOffset> _lastTransferAtUtc = new(StringComparer.Ordinal);

    /// <inheritdoc/>
    public async ValueTask<long> GetBalanceAsync(
        Guid workspaceId,
        string platformId,
        string platformUserId,
        CancellationToken cancellationToken = default)
    {
        (string normalizedPlatform, string normalizedUserId) = NormalizeIdentity(platformId, platformUserId);
        if (this._profileStore is null)
        {
            return 0L;
        }

        ViewerLoyaltyProfile? profile = await this._profileStore
            .GetProfileAsync(workspaceId, normalizedPlatform, normalizedUserId, cancellationToken)
            .ConfigureAwait(false);

        return profile?.Points ?? 0L;
    }

    /// <inheritdoc/>
    public async ValueTask<ViewerLoyaltyProfile> AddPointsAsync(
        Guid workspaceId,
        string platformId,
        string platformUserId,
        long amount,
        CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(amount);
        (string normalizedPlatform, string normalizedUserId) = NormalizeIdentity(platformId, platformUserId);

        IViewerProfileStore store = this.RequireProfileStore();
        return await store
            .AdjustPointsAsync(workspaceId, normalizedPlatform, normalizedUserId, amount, cancellationToken)
            .ConfigureAwait(false);
    }

    /// <inheritdoc/>
    public async ValueTask<ViewerLoyaltyProfile> TakePointsAsync(
        Guid workspaceId,
        string platformId,
        string platformUserId,
        long amount,
        CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(amount);
        (string normalizedPlatform, string normalizedUserId) = NormalizeIdentity(platformId, platformUserId);

        IViewerProfileStore store = this.RequireProfileStore();
        ViewerIdentityKey lockKey = new(workspaceId, normalizedPlatform, normalizedUserId);
        SemaphoreSlim gate = this._takeLocks.GetOrAdd(lockKey, static _ => new SemaphoreSlim(1, 1));

        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            ViewerLoyaltyProfile? existing = await store
                .GetProfileAsync(workspaceId, normalizedPlatform, normalizedUserId, cancellationToken)
                .ConfigureAwait(false);

            if (existing is null)
            {
                return await store
                    .SetPointsAsync(workspaceId, normalizedPlatform, normalizedUserId, 0L, cancellationToken)
                    .ConfigureAwait(false);
            }

            if (amount == 0L)
            {
                return existing;
            }

            if (existing.Points <= amount)
            {
                return await store
                    .SetPointsAsync(workspaceId, normalizedPlatform, normalizedUserId, 0L, cancellationToken)
                    .ConfigureAwait(false);
            }

            bool spent = await store
                .TrySpendPointsAsync(workspaceId, normalizedPlatform, normalizedUserId, amount, cancellationToken)
                .ConfigureAwait(false);

            if (!spent)
            {
                return await store
                    .SetPointsAsync(workspaceId, normalizedPlatform, normalizedUserId, 0L, cancellationToken)
                    .ConfigureAwait(false);
            }

            ViewerLoyaltyProfile? updated = await store
                .GetProfileAsync(workspaceId, normalizedPlatform, normalizedUserId, cancellationToken)
                .ConfigureAwait(false);

            return updated ?? (existing with { Points = Math.Max(0L, existing.Points - amount) });
        }
        finally
        {
            _ = gate.Release();
        }
    }

    /// <inheritdoc/>
    public async ValueTask<ViewerLoyaltyProfile> SetPointsAsync(
        Guid workspaceId,
        string platformId,
        string platformUserId,
        long points,
        CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(points);
        (string normalizedPlatform, string normalizedUserId) = NormalizeIdentity(platformId, platformUserId);

        IViewerProfileStore store = this.RequireProfileStore();
        return await store
            .SetPointsAsync(workspaceId, normalizedPlatform, normalizedUserId, points, cancellationToken)
            .ConfigureAwait(false);
    }

    /// <inheritdoc/>
    public async ValueTask<int> GiveAllActiveAsync(
        Guid workspaceId,
        long amount,
        TimeSpan? activeWindow = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(amount);

        TimeSpan effectiveWindow = activeWindow ?? _defaultActiveWindow;
        ArgumentOutOfRangeException.ThrowIfLessThan(effectiveWindow, TimeSpan.Zero);

        if (amount == 0L || this._viewerProfileService is null || this._profileStore is null)
        {
            return 0;
        }

        IReadOnlyList<ViewerLoyaltyProfile> activeViewers = this._viewerProfileService.GetActiveViewers(workspaceId, effectiveWindow);
        if (activeViewers.Count == 0)
        {
            return 0;
        }

        HashSet<(string PlatformId, string PlatformUserId)> seen = [];
        int awardedCount = 0;

        foreach (ViewerLoyaltyProfile viewer in activeViewers)
        {
            if (string.IsNullOrWhiteSpace(viewer.PlatformId) || string.IsNullOrWhiteSpace(viewer.PlatformUserId))
            {
                continue;
            }

            (string normalizedPlatform, string normalizedUserId) = NormalizeIdentity(viewer.PlatformId, viewer.PlatformUserId);
            if (!seen.Add((normalizedPlatform, normalizedUserId)))
            {
                continue;
            }

            _ = await this._profileStore
                .AdjustPointsAsync(workspaceId, normalizedPlatform, normalizedUserId, amount, cancellationToken)
                .ConfigureAwait(false);
            awardedCount++;
        }

        return awardedCount;
    }

    /// <inheritdoc/>
    public ValueTask<PointTransferResult> TransferPointsAsync(
        Guid workspaceId,
        string platformId,
        string fromPlatformUserId,
        string toPlatformUserId,
        long amount,
        CancellationToken cancellationToken = default) =>
        this.TransferPointsAsync(
            workspaceId,
            platformId,
            fromPlatformUserId,
            platformId,
            toPlatformUserId,
            amount,
            isPortalTransfer: false,
            cancellationToken);

    /// <inheritdoc/>
    public ValueTask<PointTransferResult> TransferPointsAsync(
        Guid workspaceId,
        string platformId,
        string fromPlatformUserId,
        string toPlatformUserId,
        long amount,
        bool isPortalTransfer,
        CancellationToken cancellationToken = default) =>
        this.TransferPointsAsync(
            workspaceId,
            platformId,
            fromPlatformUserId,
            platformId,
            toPlatformUserId,
            amount,
            isPortalTransfer,
            cancellationToken);

    /// <inheritdoc/>
    public async ValueTask<PointTransferResult> TransferPointsAsync(
        Guid workspaceId,
        string fromPlatformId,
        string fromPlatformUserId,
        string toPlatformId,
        string toPlatformUserId,
        long amount,
        bool isPortalTransfer = false,
        CancellationToken cancellationToken = default)
    {
        (string normalizedFromPlatform, string normalizedFromUser) = NormalizeIdentity(fromPlatformId, fromPlatformUserId);
        (string normalizedToPlatform, string normalizedToUser) = NormalizeIdentity(toPlatformId, toPlatformUserId);

        if (this._profileStore is null)
        {
            return new PointTransferResult(false, "No viewer profile store is configured.");
        }

        WorkspaceLoyaltySettings settings = await this.GetSettingsOrDefaultAsync(workspaceId, cancellationToken).ConfigureAwait(false);
        if (!settings.AllowPointTransfers)
        {
            return new PointTransferResult(false, "Point transfers are disabled for this workspace.");
        }

        if (isPortalTransfer && !settings.AllowPortalPointTransfers)
        {
            return new PointTransferResult(false, "Portal point transfers are disabled for this workspace.");
        }

        if (amount <= 0L)
        {
            return new PointTransferResult(false, "Transfer amount must be positive.");
        }

        if (settings.MinPointTransferAmount > 0L && amount < settings.MinPointTransferAmount)
        {
            return new PointTransferResult(false, $"Transfer amount must be at least {settings.MinPointTransferAmount}.");
        }

        if (settings.MaxPointTransferAmount > 0L && amount > settings.MaxPointTransferAmount)
        {
            return new PointTransferResult(false, $"Transfer amount cannot exceed {settings.MaxPointTransferAmount}.");
        }

        if (string.Equals(normalizedFromPlatform, normalizedToPlatform, StringComparison.Ordinal)
            && string.Equals(normalizedFromUser, normalizedToUser, StringComparison.Ordinal))
        {
            return new PointTransferResult(false, "Cannot transfer points to the same viewer.");
        }

        Guid? fromProfileId = await this._profileStore
            .ResolveProfileIdAsync(workspaceId, normalizedFromPlatform, normalizedFromUser, cancellationToken)
            .ConfigureAwait(false);
        Guid? toProfileId = await this._profileStore
            .ResolveProfileIdAsync(workspaceId, normalizedToPlatform, normalizedToUser, cancellationToken)
            .ConfigureAwait(false);

        if (fromProfileId.HasValue && toProfileId.HasValue && fromProfileId.Value == toProfileId.Value)
        {
            return new PointTransferResult(false, "Cannot transfer points between your own linked identities.");
        }

        string cooldownKey = fromProfileId.HasValue
            ? $"{workspaceId:N}:profile:{fromProfileId.Value:N}"
            : $"{workspaceId:N}:identity:{normalizedFromPlatform}:{normalizedFromUser}";

        SemaphoreSlim gate = this._transferCooldownLocks.GetOrAdd(cooldownKey, static _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            DateTimeOffset now = this._timeProvider.GetUtcNow();
            if (settings.PointTransferCooldownSeconds > 0
                && this._lastTransferAtUtc.TryGetValue(cooldownKey, out DateTimeOffset lastTransferAt))
            {
                TimeSpan cooldown = TimeSpan.FromSeconds(settings.PointTransferCooldownSeconds);
                TimeSpan elapsed = now - lastTransferAt;
                if (elapsed < cooldown)
                {
                    int remainingSeconds = Math.Max(1, (int)Math.Ceiling((cooldown - elapsed).TotalSeconds));
                    return new PointTransferResult(false, $"Point transfer cooldown is active. Try again in {remainingSeconds}s.");
                }
            }

            PointTransferResult result = string.Equals(normalizedFromPlatform, normalizedToPlatform, StringComparison.Ordinal)
                ? await this._profileStore
                    .TryTransferPointsAsync(workspaceId, normalizedFromPlatform, normalizedFromUser, normalizedToUser, amount, cancellationToken)
                    .ConfigureAwait(false)
                : await this._profileStore
                    .TryTransferPointsAsync(workspaceId, normalizedFromPlatform, normalizedFromUser, normalizedToPlatform, normalizedToUser, amount, cancellationToken)
                    .ConfigureAwait(false);

            if (result.Succeeded && settings.PointTransferCooldownSeconds > 0)
            {
                string effectiveKey = result.FromProfile is not null
                    ? $"{workspaceId:N}:profile:{result.FromProfile.Id:N}"
                    : cooldownKey;
                this._lastTransferAtUtc[effectiveKey] = now;
                this._lastTransferAtUtc[cooldownKey] = now;
            }

            return result;
        }
        finally
        {
            _ = gate.Release();
        }
    }

    /// <inheritdoc/>
    public async ValueTask<IReadOnlyList<ViewerLoyaltyProfile>> GetLeaderboardAsync(
        Guid workspaceId,
        int count = 10,
        CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(count);

        return count == 0 || this._profileStore is null
            ? []
            : await this._profileStore
                .GetTopByPointsAsync(workspaceId, count, cancellationToken)
                .ConfigureAwait(false);
    }

    /// <inheritdoc/>
    public decimal CalculateTierMultiplier(SubscriptionTier tier, WorkspaceLoyaltySettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);

        decimal multiplier = tier switch
        {
            SubscriptionTier.None => 1m,
            SubscriptionTier.Tier1 => settings.Tier1Multiplier,
            SubscriptionTier.Tier2 => settings.Tier2Multiplier,
            SubscriptionTier.Tier3 => settings.Tier3Multiplier,
            _ => 1m,
        };

        return Math.Max(0m, multiplier);
    }

    /// <inheritdoc/>
    [SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase", Justification = "StreamActions normalizes subscription tier tokens to lowercase invariant.")]
    public SubscriptionTier ParseSubscriptionTier(string? rawTier)
    {
        if (string.IsNullOrWhiteSpace(rawTier))
        {
            return SubscriptionTier.None;
        }

        string normalized = rawTier.Trim().ToLowerInvariant();
        return normalized switch
        {
            "1000" or "1" or "tier1" or "tier 1" => SubscriptionTier.Tier1,
            "2000" or "2" or "tier2" or "tier 2" => SubscriptionTier.Tier2,
            "3000" or "3" or "tier3" or "tier 3" => SubscriptionTier.Tier3,
            _ => SubscriptionTier.None,
        };
    }

    /// <inheritdoc/>
    public async ValueTask<WatchTimeTickResult> AwardWatchTimeTickAsync(
        Guid workspaceId,
        IReadOnlyList<ActiveViewerWatchInfo> viewers,
        bool isStreamOnline,
        long elapsedSeconds,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(viewers);
        ArgumentOutOfRangeException.ThrowIfNegative(elapsedSeconds);

        WorkspaceLoyaltySettings settings = await this.GetSettingsOrDefaultAsync(workspaceId, cancellationToken).ConfigureAwait(false);

        if (this._viewerProfileService is not null)
        {
            foreach (ActiveViewerWatchInfo viewer in viewers)
            {
                await this._viewerProfileService
                    .RecordWatchTimeAsync(
                        workspaceId,
                        viewer.PlatformId,
                        viewer.PlatformUserId,
                        elapsedSeconds,
                        viewer.Login,
                        viewer.DisplayName,
                        cancellationToken)
                    .ConfigureAwait(false);
            }
        }

        if (!settings.IsLoyaltyEnabled)
        {
            return new WatchTimeTickResult(viewers.Count, 0L, 0L, WasLoyaltyEnabled: false);
        }

        long basePayout = Math.Max(0L, isStreamOnline ? settings.OnlineBasePayoutPoints : settings.OfflineBasePayoutPoints);
        if (basePayout == 0L || this._profileStore is null)
        {
            return new WatchTimeTickResult(viewers.Count, 0L, basePayout, WasLoyaltyEnabled: true);
        }

        long totalAwarded = 0L;
        foreach (ActiveViewerWatchInfo viewer in viewers)
        {
            (string normalizedPlatform, string normalizedUserId) = NormalizeIdentity(viewer.PlatformId, viewer.PlatformUserId);
            decimal multiplier = this.CalculateTierMultiplier(viewer.SubscriptionTier, settings);
            long points = (long)Math.Floor(basePayout * multiplier);
            if (points <= 0L)
            {
                continue;
            }

            _ = await this._profileStore
                .AdjustPointsAsync(workspaceId, normalizedPlatform, normalizedUserId, points, cancellationToken)
                .ConfigureAwait(false);
            totalAwarded += points;
        }

        return new WatchTimeTickResult(viewers.Count, totalAwarded, basePayout, WasLoyaltyEnabled: true);
    }

    /// <inheritdoc/>
    public async ValueTask<PointsAwardResult> AwardSubscriptionBonusAsync(
        Guid workspaceId,
        string platformId,
        string platformUserId,
        SubscriptionTier tier,
        bool isResub,
        CancellationToken cancellationToken = default)
    {
        (string normalizedPlatform, string normalizedUserId) = NormalizeIdentity(platformId, platformUserId);
        WorkspaceLoyaltySettings settings = await this.GetSettingsOrDefaultAsync(workspaceId, cancellationToken).ConfigureAwait(false);

        if (!settings.IsLoyaltyEnabled)
        {
            return new PointsAwardResult(Awarded: false, PointsAwarded: 0L);
        }

        long basePoints = isResub ? settings.ResubBaseAwardPoints : settings.SubBaseAwardPoints;
        if (basePoints <= 0L)
        {
            return new PointsAwardResult(Awarded: false, PointsAwarded: 0L);
        }

        decimal multiplier = this.CalculateTierMultiplier(tier, settings);
        long points = (long)Math.Floor(basePoints * multiplier);
        if (points <= 0L || this._profileStore is null)
        {
            return new PointsAwardResult(Awarded: false, PointsAwarded: 0L);
        }

        ViewerLoyaltyProfile updated = await this._profileStore
            .AdjustPointsAsync(workspaceId, normalizedPlatform, normalizedUserId, points, cancellationToken)
            .ConfigureAwait(false);

        return new PointsAwardResult(Awarded: true, PointsAwarded: points, Profile: updated);
    }

    /// <inheritdoc/>
    public async ValueTask<PointsAwardResult> AwardGiftSubBonusAsync(
        Guid workspaceId,
        string platformId,
        string giverPlatformUserId,
        int giftCount,
        SubscriptionTier tier,
        IReadOnlyList<string>? recipientPlatformUserIds = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(giftCount);
        (string normalizedPlatform, string normalizedGiver) = NormalizeIdentity(platformId, giverPlatformUserId);

        if (giftCount == 0)
        {
            return new PointsAwardResult(Awarded: false, PointsAwarded: 0L);
        }

        WorkspaceLoyaltySettings settings = await this.GetSettingsOrDefaultAsync(workspaceId, cancellationToken).ConfigureAwait(false);
        if (!settings.IsLoyaltyEnabled)
        {
            return new PointsAwardResult(Awarded: false, PointsAwarded: 0L);
        }

        decimal multiplier = this.CalculateTierMultiplier(tier, settings);
        long giverPoints = settings.GiftSubGiverPointsPerSub > 0L
            ? (long)Math.Floor(settings.GiftSubGiverPointsPerSub * giftCount * multiplier)
            : 0L;

        ViewerLoyaltyProfile? giverProfile = null;
        if (giverPoints > 0L && this._profileStore is not null)
        {
            giverProfile = await this._profileStore
                .AdjustPointsAsync(workspaceId, normalizedPlatform, normalizedGiver, giverPoints, cancellationToken)
                .ConfigureAwait(false);
        }

        int recipientCount = 0;
        long recipientBonusTotal = 0L;

        if (settings.AwardGiftSubRecipientBonus
            && settings.GiftSubRecipientBonusPoints > 0L
            && recipientPlatformUserIds is { Count: > 0 }
            && this._profileStore is not null)
        {
            HashSet<string> distinctRecipients = new(StringComparer.Ordinal);
            foreach (string rawRecipient in recipientPlatformUserIds)
            {
                if (string.IsNullOrWhiteSpace(rawRecipient))
                {
                    continue;
                }

                (_, string normalizedRecipient) = NormalizeIdentity(platformId, rawRecipient);
                if (!distinctRecipients.Add(normalizedRecipient))
                {
                    continue;
                }

                _ = await this._profileStore
                    .AdjustPointsAsync(workspaceId, normalizedPlatform, normalizedRecipient, settings.GiftSubRecipientBonusPoints, cancellationToken)
                    .ConfigureAwait(false);

                recipientCount++;
                recipientBonusTotal += settings.GiftSubRecipientBonusPoints;
            }
        }

        bool anyAwarded = giverPoints > 0L || recipientBonusTotal > 0L;
        return new PointsAwardResult(
            Awarded: anyAwarded,
            PointsAwarded: giverPoints,
            Profile: giverProfile,
            RecipientCount: recipientCount,
            RecipientBonusPointsAwarded: recipientBonusTotal);
    }

    /// <inheritdoc/>
    public async ValueTask<InactivityDecayResult> ApplyInactivityDecayAsync(
        Guid workspaceId,
        CancellationToken cancellationToken = default)
    {
        WorkspaceLoyaltySettings settings = await this.GetSettingsOrDefaultAsync(workspaceId, cancellationToken).ConfigureAwait(false);
        if (!settings.IsLoyaltyEnabled
            || !settings.InactivityDecayEnabled
            || settings.InactivityDecayDays <= 0
            || this._profileStore is null)
        {
            return new InactivityDecayResult(0, 0L);
        }

        DateTimeOffset inactiveBeforeUtc = this._timeProvider.GetUtcNow().AddDays(-settings.InactivityDecayDays);
        return await this._profileStore
            .ApplyInactivityDecayAsync(
                workspaceId,
                inactiveBeforeUtc,
                settings.InactivityDecayMode,
                settings.InactivityDecayValue,
                settings.InactivityDecayFloorPoints,
                cancellationToken)
            .ConfigureAwait(false);
    }

    /// <inheritdoc/>
    public async ValueTask<InactivityDecayResult> ApplyInactivityDecayAllWorkspacesAsync(
        CancellationToken cancellationToken = default)
    {
        if (this._settingsStore is null || this._profileStore is null)
        {
            return new InactivityDecayResult(0, 0L);
        }

        IReadOnlyList<Guid> enabledWorkspaces = await this._settingsStore
            .GetAllEnabledWorkspaceIdsAsync(cancellationToken)
            .ConfigureAwait(false);

        int totalAffected = 0;
        long totalDecayed = 0L;

        foreach (Guid workspaceId in enabledWorkspaces)
        {
            InactivityDecayResult result = await this.ApplyInactivityDecayAsync(workspaceId, cancellationToken).ConfigureAwait(false);
            totalAffected += result.AffectedProfilesCount;
            totalDecayed += result.TotalPointsDecayed;
        }

        return new InactivityDecayResult(totalAffected, totalDecayed);
    }

    /// <summary>
    /// Retrieves workspace loyalty settings or an in-memory default when no settings store is configured.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The resolved <see cref="WorkspaceLoyaltySettings"/>.</returns>
    private async ValueTask<WorkspaceLoyaltySettings> GetSettingsOrDefaultAsync(
        Guid workspaceId,
        CancellationToken cancellationToken) =>
        this._settingsStore is null
            ? new WorkspaceLoyaltySettings { WorkspaceId = workspaceId }
            : await this._settingsStore.GetOrDefaultAsync(workspaceId, cancellationToken).ConfigureAwait(false);

    /// <summary>
    /// Returns the configured <see cref="IViewerProfileStore"/> or throws <see cref="InvalidOperationException"/> when unavailable.
    /// </summary>
    /// <returns>The configured <see cref="IViewerProfileStore"/>.</returns>
    private IViewerProfileStore RequireProfileStore() =>
        this._profileStore ?? throw new InvalidOperationException("A viewer profile store is required for loyalty point mutations.");

    /// <summary>
    /// Validates and normalizes platform and platform user identifiers to trimmed lowercase invariant strings.
    /// </summary>
    /// <param name="platformId">The raw platform identifier.</param>
    /// <param name="platformUserId">The raw platform user identifier.</param>
    /// <returns>Normalized <c>(PlatformId, PlatformUserId)</c> strings.</returns>
    [SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase", Justification = "StreamActions normalizes platform and user identifiers to lowercase invariant.")]
    private static (string PlatformId, string PlatformUserId) NormalizeIdentity(string platformId, string platformUserId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(platformId);
        ArgumentException.ThrowIfNullOrWhiteSpace(platformUserId);

        return (platformId.Trim().ToLowerInvariant(), platformUserId.Trim().ToLowerInvariant());
    }

    /// <summary>
    /// Normalized key identifying a viewer within a workspace for lock serialization.
    /// </summary>
    /// <param name="WorkspaceId">The workspace identifier.</param>
    /// <param name="PlatformId">The normalized platform identifier.</param>
    /// <param name="PlatformUserId">The normalized platform user identifier.</param>
    private readonly record struct ViewerIdentityKey(
        Guid WorkspaceId,
        string PlatformId,
        string PlatformUserId);
}
