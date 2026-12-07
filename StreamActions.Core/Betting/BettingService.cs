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
using StreamActions.Core.Engagement;
using StreamActions.Core.Entities.Features;
using StreamActions.Core.Loyalty;
using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace StreamActions.Core.Betting;

/// <summary>
/// Default implementation of <see cref="IBettingService"/> coordinating multi-option betting pool lifecycle,
/// parimutuel and fixed-odds payout computation, single-wager enforcement, atomic point transactions,
/// cancellation auto-refunds, and <see cref="IEventBus"/> notifications.
/// </summary>
/// <remarks>
/// <para>
/// Initializes a new instance of the <see cref="BettingService"/> class.
/// </para>
/// </remarks>
/// <param name="bettingStore">Optional betting persistence store.</param>
/// <param name="profileStore">Optional viewer profile store for atomic point spends, balance lookups, and refunds/payouts.</param>
/// <param name="identityService">Optional viewer identity service for canonical cross-platform profile resolution.</param>
/// <param name="eventBus">Optional event bus for publishing <see cref="BettingPoolUpdatedEvent"/>.</param>
/// <param name="timeProvider">Optional time provider; defaults to <see cref="TimeProvider.System"/>.</param>
[method: ActivatorUtilitiesConstructor]
public sealed class BettingService(
    IBettingStore? bettingStore = null,
    IViewerProfileStore? profileStore = null,
    IViewerIdentityService? identityService = null,
    IEventBus? eventBus = null,
    TimeProvider? timeProvider = null) : IBettingService
{
    /// <summary>
    /// Maximum allowed character length for a betting pool title.
    /// </summary>
    public const int MaxTitleLength = 200;

    /// <summary>
    /// Maximum allowed character length for a betting option label.
    /// </summary>
    public const int MaxOptionLabelLength = 160;

    /// <summary>
    /// Maximum allowed character length for a stored bettor display name.
    /// </summary>
    private const int _maxDisplayNameLength = 128;

    /// <summary>
    /// Optional betting persistence store.
    /// </summary>
    private readonly IBettingStore? _bettingStore = bettingStore;

    /// <summary>
    /// Optional viewer profile store.
    /// </summary>
    private readonly IViewerProfileStore? _profileStore = profileStore;

    /// <summary>
    /// Optional viewer identity service.
    /// </summary>
    private readonly IViewerIdentityService? _identityService = identityService;

    /// <summary>
    /// Optional event bus.
    /// </summary>
    private readonly IEventBus? _eventBus = eventBus;

    /// <summary>
    /// Time provider supplying UTC timestamps.
    /// </summary>
    private readonly TimeProvider _timeProvider = timeProvider ?? TimeProvider.System;

    /// <summary>
    /// Per-workspace semaphores serializing betting pool and wager mutations.
    /// </summary>
    private readonly ConcurrentDictionary<Guid, SemaphoreSlim> _workspaceLocks = new();

    /// <inheritdoc/>
    [SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase", Justification = "Option labels are normalized to lowercase invariant for exact case-insensitive matching.")]
    public async ValueTask<WorkspaceBettingPool> OpenPoolAsync(
        BettingPoolCreateRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.WorkspaceId == Guid.Empty)
        {
            throw new ArgumentException("WorkspaceId cannot be empty.", nameof(request));
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(request.Title);
        ArgumentNullException.ThrowIfNull(request.Options);
        ArgumentOutOfRangeException.ThrowIfNegative(request.MinBetPoints);
        ArgumentOutOfRangeException.ThrowIfNegative(request.MaxBetPoints);

        if (request.MaxBetPoints > 0 && request.MaxBetPoints < request.MinBetPoints)
        {
            throw new ArgumentOutOfRangeException(
                nameof(request),
                request.MaxBetPoints,
                "MaxBetPoints must be 0 (unlimited) or greater than or equal to MinBetPoints.");
        }

        if (request.LockDurationSeconds.HasValue)
        {
            ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(request.LockDurationSeconds.Value, 0);
        }

        List<BettingOptionDraft> sanitizedOptions = [];
        HashSet<string> seenLabels = new(StringComparer.OrdinalIgnoreCase);
        foreach (BettingOptionDraft option in request.Options)
        {
            if (option is null || string.IsNullOrWhiteSpace(option.Label))
            {
                continue;
            }

            string trimmedLabel = TrimWithLimit(option.Label, MaxOptionLabelLength);
            if (!seenLabels.Add(trimmedLabel))
            {
                continue;
            }

            if (option.FixedOddsMultiplier <= 0m)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(request),
                    option.FixedOddsMultiplier,
                    "FixedOddsMultiplier must be greater than 0.");
            }

            sanitizedOptions.Add(new BettingOptionDraft(trimmedLabel, option.FixedOddsMultiplier));
        }

        if (sanitizedOptions.Count < 2)
        {
            throw new ArgumentException("At least two distinct non-empty options are required to open a betting pool.", nameof(request));
        }

        IBettingStore store = this.RequireStore();
        SemaphoreSlim gate = this.GetWorkspaceLock(request.WorkspaceId);
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            IReadOnlyList<string> existingSlugs = await store
                .GetExistingSlugsAsync(request.WorkspaceId, cancellationToken)
                .ConfigureAwait(false);

            string slugSource = string.IsNullOrWhiteSpace(request.Slug) ? request.Title : request.Slug;
            string uniqueSlug = EngagementSlugHelper.BuildUniqueSlug(slugSource, existingSlugs, "bet");
            DateTimeOffset now = this._timeProvider.GetUtcNow();
            Guid poolId = Guid.CreateVersion7();

            WorkspaceBettingPool pool = new()
            {
                Id = poolId,
                WorkspaceId = request.WorkspaceId,
                Title = TrimWithLimit(request.Title, MaxTitleLength),
                Slug = uniqueSlug,
                Status = BettingPoolStatus.Open,
                PayoutMode = request.PayoutMode,
                MinBetPoints = request.MinBetPoints,
                MaxBetPoints = request.MaxBetPoints,
                LockDurationSeconds = request.LockDurationSeconds,
                LocksAtUtc = request.LockDurationSeconds is > 0
                    ? now.AddSeconds(request.LockDurationSeconds.Value)
                    : null,
                WinningOptionId = null,
                CreatedAtUtc = now,
                UpdatedAtUtc = now,
                LockedAtUtc = null,
                ResolvedAtUtc = null,
            };

            for (int index = 0; index < sanitizedOptions.Count; index++)
            {
                BettingOptionDraft opt = sanitizedOptions[index];
                pool.Options.Add(new WorkspaceBettingOption
                {
                    Id = Guid.CreateVersion7(),
                    WorkspaceId = request.WorkspaceId,
                    PoolId = poolId,
                    OptionNumber = index + 1,
                    Label = opt.Label,
                    NormalizedLabel = opt.Label.ToLowerInvariant(),
                    FixedOddsMultiplier = opt.FixedOddsMultiplier,
                });
            }

            WorkspaceBettingPool persisted = await store
                .UpsertPoolAsync(pool, replaceOptions: true, cancellationToken)
                .ConfigureAwait(false);

            await this.PublishUpdatedEventAsync(persisted, "Opened", now, cancellationToken).ConfigureAwait(false);
            return persisted;
        }
        finally
        {
            _ = gate.Release();
        }
    }

    /// <inheritdoc/>
    [SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase", Justification = "Platform and user identifiers are normalized to lowercase invariant.")]
    public async ValueTask<BettingPlaceBetResult> PlaceBetAsync(
        BettingPlaceBetRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.PlatformId);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.PlatformUserId);

        if (string.IsNullOrWhiteSpace(request.OptionInput))
        {
            return new BettingPlaceBetResult(Succeeded: false, FailureReason: "invalid_option");
        }

        if (string.IsNullOrWhiteSpace(request.AmountInput))
        {
            return new BettingPlaceBetResult(Succeeded: false, FailureReason: "invalid_amount");
        }

        IBettingStore store = this.RequireStore();
        string normalizedPlatform = request.PlatformId.Trim().ToLowerInvariant();
        string normalizedUserId = request.PlatformUserId.Trim().ToLowerInvariant();

        SemaphoreSlim gate = this.GetWorkspaceLock(request.WorkspaceId);
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            WorkspaceBettingPool? pool = request.PoolId.HasValue
                ? await store.GetByIdAsync(request.WorkspaceId, request.PoolId.Value, includeDetails: true, cancellationToken).ConfigureAwait(false)
                : await store.GetActivePoolAsync(request.WorkspaceId, includeDetails: true, cancellationToken).ConfigureAwait(false);

            if (pool is null)
            {
                return new BettingPlaceBetResult(Succeeded: false, FailureReason: "pool_not_found");
            }

            if (pool.Status != BettingPoolStatus.Open)
            {
                return new BettingPlaceBetResult(Succeeded: false, FailureReason: "pool_not_open", Pool: pool);
            }

            WorkspaceBettingOption? matchedOption = MatchOption(pool.Options, request.OptionInput);
            if (matchedOption is null)
            {
                return new BettingPlaceBetResult(Succeeded: false, FailureReason: "invalid_option", Pool: pool);
            }

            Guid? canonicalProfileId = request.ViewerProfileId
                ?? await this.ResolveCanonicalProfileIdAsync(request.WorkspaceId, normalizedPlatform, normalizedUserId, cancellationToken).ConfigureAwait(false);
            Guid effectiveProfileId = canonicalProfileId
                ?? BuildDeterministicViewerId(request.WorkspaceId, normalizedPlatform, normalizedUserId);

            bool alreadyBet = pool.Wagers.Any(w =>
                w.ViewerProfileId == effectiveProfileId
                || (string.Equals(w.PlatformId, normalizedPlatform, StringComparison.OrdinalIgnoreCase)
                    && string.Equals(w.PlatformUserId, normalizedUserId, StringComparison.OrdinalIgnoreCase)));

            if (alreadyBet)
            {
                return new BettingPlaceBetResult(Succeeded: false, FailureReason: "already_bet", Pool: pool, Option: matchedOption);
            }

            (string spendPlatform, string spendUserId) = canonicalProfileId.HasValue
                ? await this.ResolveLoyaltyTargetIdentityAsync(
                    request.WorkspaceId,
                    canonicalProfileId.Value,
                    normalizedPlatform,
                    normalizedUserId,
                    cancellationToken).ConfigureAwait(false)
                : (normalizedPlatform, normalizedUserId);

            (bool parsedAmount, long amountPoints, string? parseFailure) = await this.ResolveBetAmountAsync(
                request.WorkspaceId,
                spendPlatform,
                spendUserId,
                request.AmountInput,
                cancellationToken).ConfigureAwait(false);

            if (!parsedAmount)
            {
                return new BettingPlaceBetResult(
                    Succeeded: false,
                    FailureReason: parseFailure ?? "invalid_amount",
                    Pool: pool,
                    Option: matchedOption);
            }

            if (amountPoints <= 0L)
            {
                return new BettingPlaceBetResult(
                    Succeeded: false,
                    FailureReason: "insufficient_points",
                    Pool: pool,
                    Option: matchedOption);
            }

            if (amountPoints < pool.MinBetPoints)
            {
                return new BettingPlaceBetResult(
                    Succeeded: false,
                    FailureReason: "bet_below_minimum",
                    Pool: pool,
                    Option: matchedOption);
            }

            if (pool.MaxBetPoints > 0L && amountPoints > pool.MaxBetPoints)
            {
                return new BettingPlaceBetResult(
                    Succeeded: false,
                    FailureReason: "bet_above_maximum",
                    Pool: pool,
                    Option: matchedOption);
            }

            if (this._profileStore is null)
            {
                return new BettingPlaceBetResult(
                    Succeeded: false,
                    FailureReason: "loyalty_store_unavailable",
                    Pool: pool,
                    Option: matchedOption);
            }

            bool spent = await this._profileStore
                .TrySpendPointsAsync(request.WorkspaceId, spendPlatform, spendUserId, amountPoints, cancellationToken)
                .ConfigureAwait(false);

            if (!spent)
            {
                return new BettingPlaceBetResult(
                    Succeeded: false,
                    FailureReason: "insufficient_points",
                    Pool: pool,
                    Option: matchedOption);
            }

            DateTimeOffset now = this._timeProvider.GetUtcNow();
            string safeDisplayName = TrimWithLimit(
                string.IsNullOrWhiteSpace(request.DisplayName) ? normalizedUserId : request.DisplayName,
                _maxDisplayNameLength);

            WorkspaceBettingWager wager = new()
            {
                Id = Guid.CreateVersion7(),
                WorkspaceId = request.WorkspaceId,
                PoolId = pool.Id,
                OptionId = matchedOption.Id,
                ViewerProfileId = effectiveProfileId,
                PlatformId = normalizedPlatform,
                PlatformUserId = normalizedUserId,
                DisplayName = safeDisplayName,
                AmountPoints = amountPoints,
                PayoutPoints = 0L,
                IsRefunded = false,
                PlacedAtUtc = now,
                UpdatedAtUtc = now,
            };

            WorkspaceBettingWager persistedWager;
            try
            {
                persistedWager = await store.AddWagerAsync(wager, cancellationToken).ConfigureAwait(false);
            }
            catch
            {
                _ = await this._profileStore
                    .AdjustPointsAsync(request.WorkspaceId, spendPlatform, spendUserId, amountPoints, CancellationToken.None)
                    .ConfigureAwait(false);

                throw;
            }

            WorkspaceBettingPool updatedPool = await store
                .GetByIdAsync(request.WorkspaceId, pool.Id, includeDetails: true, cancellationToken)
                .ConfigureAwait(false) ?? pool;

            await this.PublishUpdatedEventAsync(updatedPool, "BetPlaced", now, cancellationToken).ConfigureAwait(false);

            return new BettingPlaceBetResult(
                Succeeded: true,
                Pool: updatedPool,
                Option: matchedOption,
                Wager: persistedWager,
                AmountPoints: amountPoints);
        }
        finally
        {
            _ = gate.Release();
        }
    }

    /// <inheritdoc/>
    public async ValueTask<WorkspaceBettingPool> LockPoolAsync(
        Guid workspaceId,
        Guid poolId,
        CancellationToken cancellationToken = default)
    {
        IBettingStore store = this.RequireStore();
        SemaphoreSlim gate = this.GetWorkspaceLock(workspaceId);
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            WorkspaceBettingPool pool = await RequirePoolAsync(store, workspaceId, poolId, includeDetails: true, cancellationToken).ConfigureAwait(false);
            if (pool.Status != BettingPoolStatus.Open)
            {
                throw new InvalidOperationException($"Cannot lock betting pool in status {pool.Status}; pool must be Open.");
            }

            DateTimeOffset now = this._timeProvider.GetUtcNow();
            pool.Status = BettingPoolStatus.Locked;
            pool.LocksAtUtc = null;
            pool.LockedAtUtc = now;
            pool.UpdatedAtUtc = now;

            WorkspaceBettingPool persisted = await store
                .UpsertPoolAsync(pool, replaceOptions: false, cancellationToken)
                .ConfigureAwait(false);

            await this.PublishUpdatedEventAsync(persisted, "Locked", now, cancellationToken).ConfigureAwait(false);
            return persisted;
        }
        finally
        {
            _ = gate.Release();
        }
    }

    /// <inheritdoc/>
    public ValueTask<BettingResolveResult> ResolvePoolAsync(
        Guid workspaceId,
        Guid poolId,
        Guid winningOptionId,
        CancellationToken cancellationToken = default) =>
        this.ResolvePoolCoreAsync(workspaceId, poolId, winningOptionId, winningOptionInput: null, cancellationToken);

    /// <inheritdoc/>
    public ValueTask<BettingResolveResult> ResolvePoolByInputAsync(
        Guid workspaceId,
        Guid poolId,
        string winningOptionInput,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(winningOptionInput);
        return this.ResolvePoolCoreAsync(workspaceId, poolId, winningOptionId: null, winningOptionInput: winningOptionInput, cancellationToken);
    }

    /// <inheritdoc/>
    public async ValueTask<BettingCancelResult> CancelAndRefundPoolAsync(
        Guid workspaceId,
        Guid poolId,
        CancellationToken cancellationToken = default)
    {
        IBettingStore store = this.RequireStore();
        SemaphoreSlim gate = this.GetWorkspaceLock(workspaceId);
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            WorkspaceBettingPool pool = await RequirePoolAsync(store, workspaceId, poolId, includeDetails: true, cancellationToken).ConfigureAwait(false);
            if (pool.Status is BettingPoolStatus.Resolved or BettingPoolStatus.Canceled)
            {
                throw new InvalidOperationException($"Cannot cancel betting pool in status {pool.Status}.");
            }

            DateTimeOffset now = this._timeProvider.GetUtcNow();
            int refundedCount = 0;
            long totalPointsRefunded = 0L;
            List<WorkspaceBettingWager> wagersToUpdate = [.. pool.Wagers];

            foreach (WorkspaceBettingWager wager in wagersToUpdate)
            {
                if (!wager.IsRefunded && wager.AmountPoints > 0L && this._profileStore is not null)
                {
                    (string refundPlatform, string refundUserId) = await this.ResolveLoyaltyTargetIdentityAsync(
                        workspaceId,
                        wager.ViewerProfileId,
                        wager.PlatformId,
                        wager.PlatformUserId,
                        cancellationToken).ConfigureAwait(false);

                    _ = await this._profileStore
                        .AdjustPointsAsync(workspaceId, refundPlatform, refundUserId, wager.AmountPoints, cancellationToken)
                        .ConfigureAwait(false);

                    wager.IsRefunded = true;
                    wager.PayoutPoints = 0L;
                    wager.UpdatedAtUtc = now;
                    refundedCount++;
                    totalPointsRefunded += wager.AmountPoints;
                }
            }

            if (wagersToUpdate.Count > 0)
            {
                await store.UpdateWagersAsync(wagersToUpdate, cancellationToken).ConfigureAwait(false);
            }

            pool.Status = BettingPoolStatus.Canceled;
            pool.LocksAtUtc = null;
            pool.ResolvedAtUtc = now;
            pool.UpdatedAtUtc = now;

            WorkspaceBettingPool persisted = await store
                .UpsertPoolAsync(pool, replaceOptions: false, cancellationToken)
                .ConfigureAwait(false);

            await this.PublishUpdatedEventAsync(persisted, "Canceled", now, cancellationToken).ConfigureAwait(false);
            return new BettingCancelResult(persisted, refundedCount, totalPointsRefunded);
        }
        finally
        {
            _ = gate.Release();
        }
    }

    /// <inheritdoc/>
    public async ValueTask<BettingPoolSummary?> GetPoolSummaryAsync(
        Guid workspaceId,
        Guid poolId,
        CancellationToken cancellationToken = default)
    {
        WorkspaceBettingPool? pool = await this.RequireStore()
            .GetByIdAsync(workspaceId, poolId, includeDetails: true, cancellationToken)
            .ConfigureAwait(false);

        return pool is null ? null : BuildPoolSummary(pool);
    }

    /// <inheritdoc/>
    public ValueTask<IReadOnlyList<WorkspaceBettingPool>> ListPoolsAsync(
        Guid workspaceId,
        bool includeClosed = true,
        bool includeDetails = true,
        CancellationToken cancellationToken = default) =>
        this.RequireStore().ListPoolsAsync(workspaceId, includeClosed, includeDetails, cancellationToken);

    /// <inheritdoc/>
    public ValueTask<WorkspaceBettingPool?> GetActivePoolAsync(
        Guid workspaceId,
        bool includeDetails = true,
        CancellationToken cancellationToken = default) =>
        this.RequireStore().GetActivePoolAsync(workspaceId, includeDetails, cancellationToken);

    /// <inheritdoc/>
    public ValueTask<WorkspaceBettingPool?> GetPoolBySlugAsync(
        Guid workspaceId,
        string slug,
        bool includeDetails = true,
        CancellationToken cancellationToken = default)
    {
        string normalizedSlug = EngagementSlugHelper.NormalizeSlug(slug, "bet");
        return this.RequireStore().GetBySlugAsync(workspaceId, normalizedSlug, includeDetails, cancellationToken);
    }

    /// <summary>
    /// Computes a <see cref="BettingPoolSummary"/> with per-option totals, pool shares, and win-to-bet payout ratios.
    /// </summary>
    /// <param name="pool">The betting pool with loaded options and wagers.</param>
    /// <returns>The computed <see cref="BettingPoolSummary"/>.</returns>
    public static BettingPoolSummary BuildPoolSummary(WorkspaceBettingPool pool)
    {
        ArgumentNullException.ThrowIfNull(pool);

        long totalPoolPoints = pool.Wagers.Sum(static w => w.AmountPoints);
        List<BettingOptionSummary> optionSummaries = [];

        foreach (WorkspaceBettingOption option in pool.Options.OrderBy(static o => o.OptionNumber))
        {
            List<WorkspaceBettingWager> optionWagers = [.. pool.Wagers.Where(w => w.OptionId == option.Id)];
            long optionTotal = optionWagers.Sum(static w => w.AmountPoints);

            decimal ratio = pool.PayoutMode == BettingPayoutMode.FixedOdds
                ? Math.Round(option.FixedOddsMultiplier, 2, MidpointRounding.AwayFromZero)
                : optionTotal > 0L && totalPoolPoints > 0L
                    ? Math.Round((decimal)totalPoolPoints / optionTotal, 2, MidpointRounding.AwayFromZero)
                    : 0m;

            double poolShare = totalPoolPoints > 0L
                ? Math.Round((double)optionTotal / totalPoolPoints * 100.0, 2)
                : 0.0;

            optionSummaries.Add(new BettingOptionSummary(
                OptionId: option.Id,
                OptionNumber: option.OptionNumber,
                Label: option.Label,
                FixedOddsMultiplier: option.FixedOddsMultiplier,
                TotalBetPoints: optionTotal,
                WagerCount: optionWagers.Count,
                WinToBetRatio: ratio,
                PoolSharePercent: poolShare));
        }

        return new BettingPoolSummary(
            PoolId: pool.Id,
            WorkspaceId: pool.WorkspaceId,
            Title: pool.Title,
            Slug: pool.Slug,
            Status: pool.Status,
            PayoutMode: pool.PayoutMode,
            MinBetPoints: pool.MinBetPoints,
            MaxBetPoints: pool.MaxBetPoints,
            LockDurationSeconds: pool.LockDurationSeconds,
            LocksAtUtc: pool.LocksAtUtc,
            WinningOptionId: pool.WinningOptionId,
            TotalPoolPoints: totalPoolPoints,
            TotalWagers: pool.Wagers.Count,
            Options: optionSummaries,
            CreatedAtUtc: pool.CreatedAtUtc,
            UpdatedAtUtc: pool.UpdatedAtUtc,
            LockedAtUtc: pool.LockedAtUtc,
            ResolvedAtUtc: pool.ResolvedAtUtc);
    }

    /// <summary>
    /// Resolves a betting pool by either <paramref name="winningOptionId"/> or <paramref name="winningOptionInput"/>.
    /// </summary>
    private async ValueTask<BettingResolveResult> ResolvePoolCoreAsync(
        Guid workspaceId,
        Guid poolId,
        Guid? winningOptionId,
        string? winningOptionInput,
        CancellationToken cancellationToken)
    {
        IBettingStore store = this.RequireStore();
        SemaphoreSlim gate = this.GetWorkspaceLock(workspaceId);
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            WorkspaceBettingPool? pool = await store
                .GetByIdAsync(workspaceId, poolId, includeDetails: true, cancellationToken)
                .ConfigureAwait(false);

            if (pool is null)
            {
                return new BettingResolveResult(Succeeded: false, FailureReason: "pool_not_found");
            }

            if (pool.Status is not (BettingPoolStatus.Open or BettingPoolStatus.Locked))
            {
                return new BettingResolveResult(Succeeded: false, FailureReason: "pool_already_finalized", Pool: pool);
            }

            WorkspaceBettingOption? winningOption = winningOptionId.HasValue
                ? pool.Options.FirstOrDefault(o => o.Id == winningOptionId.Value)
                : !string.IsNullOrWhiteSpace(winningOptionInput)
                    ? MatchOption(pool.Options, winningOptionInput)
                    : null;

            if (winningOption is null)
            {
                return new BettingResolveResult(Succeeded: false, FailureReason: "invalid_option", Pool: pool);
            }

            DateTimeOffset now = this._timeProvider.GetUtcNow();
            long totalPoolPoints = pool.Wagers.Sum(static w => w.AmountPoints);
            List<WorkspaceBettingWager> winningWagers = [.. pool.Wagers.Where(w => w.OptionId == winningOption.Id && !w.IsRefunded)];
            long winningSideTotal = winningWagers.Sum(static w => w.AmountPoints);

            long totalPaidOut = 0L;
            int winnerCount = 0;

            foreach (WorkspaceBettingWager wager in winningWagers)
            {
                long payout = ComputeWinningPayout(
                    wager.AmountPoints,
                    pool.PayoutMode,
                    totalPoolPoints,
                    winningSideTotal,
                    winningOption.FixedOddsMultiplier);

                if (payout > 0L && this._profileStore is not null)
                {
                    (string targetPlatform, string targetUserId) = await this.ResolveLoyaltyTargetIdentityAsync(
                        workspaceId,
                        wager.ViewerProfileId,
                        wager.PlatformId,
                        wager.PlatformUserId,
                        cancellationToken).ConfigureAwait(false);

                    _ = await this._profileStore
                        .AdjustPointsAsync(workspaceId, targetPlatform, targetUserId, payout, cancellationToken)
                        .ConfigureAwait(false);
                }

                wager.PayoutPoints = payout;
                wager.UpdatedAtUtc = now;
                totalPaidOut += payout;
                if (payout > 0L)
                {
                    winnerCount++;
                }
            }

            if (winningWagers.Count > 0)
            {
                await store.UpdateWagersAsync(winningWagers, cancellationToken).ConfigureAwait(false);
            }

            pool.Status = BettingPoolStatus.Resolved;
            pool.WinningOptionId = winningOption.Id;
            pool.LocksAtUtc = null;
            pool.ResolvedAtUtc = now;
            pool.UpdatedAtUtc = now;

            WorkspaceBettingPool persisted = await store
                .UpsertPoolAsync(pool, replaceOptions: false, cancellationToken)
                .ConfigureAwait(false);

            await this.PublishUpdatedEventAsync(persisted, "Resolved", now, cancellationToken).ConfigureAwait(false);

            return new BettingResolveResult(
                Succeeded: true,
                Pool: persisted,
                WinningOption: winningOption,
                TotalPoolPoints: totalPoolPoints,
                TotalPaidOutPoints: totalPaidOut,
                WinnerCount: winnerCount);
        }
        finally
        {
            _ = gate.Release();
        }
    }

    /// <summary>
    /// Computes the payout points for an individual winning wager.
    /// </summary>
    internal static long ComputeWinningPayout(
        long wagerAmountPoints,
        BettingPayoutMode payoutMode,
        long totalPoolPoints,
        long winningSideTotal,
        decimal fixedOddsMultiplier)
    {
        if (wagerAmountPoints <= 0L)
        {
            return 0L;
        }

        if (payoutMode == BettingPayoutMode.FixedOdds)
        {
            decimal raw = Math.Floor(wagerAmountPoints * fixedOddsMultiplier);
            return raw <= 0m ? 0L : raw >= long.MaxValue ? long.MaxValue : (long)raw;
        }

        if (winningSideTotal <= 0L || totalPoolPoints <= 0L)
        {
            return 0L;
        }

        decimal proportional = Math.Floor((decimal)wagerAmountPoints * totalPoolPoints / winningSideTotal);
        return proportional <= 0m ? 0L : proportional >= long.MaxValue ? long.MaxValue : (long)proportional;
    }

    /// <summary>
    /// Matches a betting option by 1-based option number first, then exact case-insensitive label.
    /// </summary>
    internal static WorkspaceBettingOption? MatchOption(
        ICollection<WorkspaceBettingOption> options,
        string optionInput)
    {
        string trimmed = optionInput.Trim();
        if (string.IsNullOrEmpty(trimmed))
        {
            return null;
        }

        bool hasNumber = int.TryParse(trimmed, NumberStyles.Integer, CultureInfo.InvariantCulture, out int optionNumber);
        WorkspaceBettingOption? labelMatch = null;

        foreach (WorkspaceBettingOption option in options)
        {
            if (hasNumber && option.OptionNumber == optionNumber)
            {
                return option;
            }

            if (labelMatch is null && string.Equals(option.Label, trimmed, StringComparison.OrdinalIgnoreCase))
            {
                labelMatch = option;
            }
        }

        return labelMatch;
    }

    /// <summary>
    /// Parses integer, <c>all</c>, <c>half</c>, or <c>&lt;N&gt;%</c> bet expressions against the viewer's balance.
    /// </summary>
    private async ValueTask<(bool Succeeded, long AmountPoints, string? FailureReason)> ResolveBetAmountAsync(
        Guid workspaceId,
        string spendPlatform,
        string spendUserId,
        string rawAmountInput,
        CancellationToken cancellationToken)
    {
        string trimmed = rawAmountInput.Trim();

        if (long.TryParse(trimmed, NumberStyles.Integer, CultureInfo.InvariantCulture, out long exactAmount))
        {
            return exactAmount > 0L
                ? (true, exactAmount, null)
                : (false, 0L, "invalid_amount");
        }

        decimal? percentage = null;
        if (string.Equals(trimmed, "all", StringComparison.OrdinalIgnoreCase))
        {
            percentage = 100m;
        }
        else if (string.Equals(trimmed, "half", StringComparison.OrdinalIgnoreCase))
        {
            percentage = 50m;
        }
        else if (trimmed.EndsWith('%') && trimmed.Length > 1)
        {
            string numericPart = trimmed[..^1].Trim();
            if (decimal.TryParse(numericPart, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out decimal parsedPct)
                && parsedPct > 0m
                && parsedPct <= 100m)
            {
                percentage = parsedPct;
            }
        }

        if (!percentage.HasValue)
        {
            return (false, 0L, "invalid_amount");
        }

        if (this._profileStore is null)
        {
            return (false, 0L, "loyalty_store_unavailable");
        }

        ViewerLoyaltyProfile? profile = await this._profileStore
            .GetProfileAsync(workspaceId, spendPlatform, spendUserId, cancellationToken)
            .ConfigureAwait(false);

        long balance = profile?.Points ?? 0L;
        if (balance <= 0L)
        {
            return (false, 0L, "insufficient_points");
        }

        long resolvedAmount = (long)Math.Floor(balance * (percentage.Value / 100m));
        return resolvedAmount > 0L
            ? (true, resolvedAmount, null)
            : (false, 0L, "insufficient_points");
    }

    /// <summary>
    /// Resolves the canonical <see cref="WorkspaceViewerProfile"/> identifier when available.
    /// </summary>
    private async ValueTask<Guid?> ResolveCanonicalProfileIdAsync(
        Guid workspaceId,
        string platformId,
        string platformUserId,
        CancellationToken cancellationToken)
    {
        if (this._identityService is not null)
        {
            Guid? id = await this._identityService
                .ResolveProfileIdAsync(workspaceId, platformId, platformUserId, cancellationToken)
                .ConfigureAwait(false);
            if (id.HasValue)
            {
                return id;
            }
        }

        return this._profileStore is not null
            ? await this._profileStore
                .ResolveProfileIdAsync(workspaceId, platformId, platformUserId, cancellationToken)
                .ConfigureAwait(false)
            : null;
    }

    /// <summary>
    /// Resolves the primary platform/user tuple for <see cref="IViewerLoyaltyStore"/> point charges, balance reads, payouts, and refunds.
    /// </summary>
    private async ValueTask<(string PlatformId, string PlatformUserId)> ResolveLoyaltyTargetIdentityAsync(
        Guid workspaceId,
        Guid canonicalProfileId,
        string fallbackPlatformId,
        string fallbackPlatformUserId,
        CancellationToken cancellationToken)
    {
        if (canonicalProfileId == Guid.Empty || this._profileStore is null)
        {
            return (fallbackPlatformId, fallbackPlatformUserId);
        }

        IReadOnlyList<WorkspaceViewerIdentity> identities = await this._profileStore
            .GetIdentitiesAsync(workspaceId, canonicalProfileId, cancellationToken)
            .ConfigureAwait(false);

        if (identities.Count == 0)
        {
            return (fallbackPlatformId, fallbackPlatformUserId);
        }

        WorkspaceViewerIdentity? exactMatch = identities.FirstOrDefault(i =>
            string.Equals(i.PlatformId, fallbackPlatformId, StringComparison.OrdinalIgnoreCase)
            && string.Equals(i.PlatformUserId, fallbackPlatformUserId, StringComparison.OrdinalIgnoreCase));

        if (exactMatch is not null)
        {
            return (exactMatch.PlatformId, exactMatch.PlatformUserId);
        }

        WorkspaceViewerIdentity target = identities.FirstOrDefault(static i => i.IsPrimary) ?? identities[0];
        return (target.PlatformId, target.PlatformUserId);
    }

    /// <summary>
    /// Publishes a <see cref="BettingPoolUpdatedEvent"/> on <see cref="IEventBus"/> when configured.
    /// </summary>
    private ValueTask PublishUpdatedEventAsync(
        WorkspaceBettingPool pool,
        string eventType,
        DateTimeOffset occurredAtUtc,
        CancellationToken cancellationToken)
    {
        if (this._eventBus is null)
        {
            return ValueTask.CompletedTask;
        }

        BettingPoolSummary summary = BuildPoolSummary(pool);
        return this._eventBus.PublishAsync(
            new BettingPoolUpdatedEvent(
                WorkspaceId: pool.WorkspaceId,
                PoolId: pool.Id,
                EventType: eventType,
                Status: pool.Status,
                PayoutMode: pool.PayoutMode,
                Title: pool.Title,
                Slug: pool.Slug,
                TotalPoolPoints: summary.TotalPoolPoints,
                TotalWagers: summary.TotalWagers,
                WinningOptionId: pool.WinningOptionId,
                Options: summary.Options,
                OccurredAtUtc: occurredAtUtc),
            cancellationToken);
    }

    /// <summary>
    /// Derives a deterministic non-empty per-viewer <see cref="Guid"/> when no persisted canonical profile exists.
    /// </summary>
    internal static Guid BuildDeterministicViewerId(
        Guid workspaceId,
        string normalizedPlatform,
        string normalizedUserId)
    {
        string input = $"betting-viewer:{workspaceId:N}:{normalizedPlatform}:{normalizedUserId}";
        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(input));
        return new Guid(hash.AsSpan(0, 16));
    }

    /// <summary>
    /// Loads a pool by identifier or throws <see cref="InvalidOperationException"/> when missing.
    /// </summary>
    private static async ValueTask<WorkspaceBettingPool> RequirePoolAsync(
        IBettingStore store,
        Guid workspaceId,
        Guid poolId,
        bool includeDetails,
        CancellationToken cancellationToken) =>
        await store.GetByIdAsync(workspaceId, poolId, includeDetails, cancellationToken).ConfigureAwait(false)
        ?? throw new InvalidOperationException($"Betting pool '{poolId}' was not found in workspace '{workspaceId}'.");

    /// <summary>
    /// Trims a string and enforces a maximum character length.
    /// </summary>
    private static string TrimWithLimit(string value, int maxLength)
    {
        string trimmed = value.Trim();
        return trimmed.Length <= maxLength ? trimmed : trimmed[..maxLength];
    }

    /// <summary>
    /// Gets or creates the workspace-scoped semaphore serializing betting pool mutations.
    /// </summary>
    private SemaphoreSlim GetWorkspaceLock(Guid workspaceId) =>
        this._workspaceLocks.GetOrAdd(workspaceId, static _ => new SemaphoreSlim(1, 1));

    /// <summary>
    /// Returns the configured <see cref="IBettingStore"/> or throws <see cref="InvalidOperationException"/> when unconfigured.
    /// </summary>
    private IBettingStore RequireStore() =>
        this._bettingStore ?? throw new InvalidOperationException("IBettingStore is required for betting operations.");
}

