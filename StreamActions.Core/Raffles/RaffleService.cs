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
using StreamActions.Core.Entities.Workspaces;
using StreamActions.Core.Loyalty;
using StreamActions.Core.Permissions;
using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using System.Security.Cryptography;
using System.Text;

namespace StreamActions.Core.Raffles;

/// <summary>
/// Default implementation of <see cref="IRaffleService"/> coordinating multi-instance raffle CRUD,
/// Lock/Unlock timer pausing, weighted ticket entry calculation, point charges and pre-draw cancellation
/// refunds, uniform random draws with repeat-winner cooldowns and redraw removal, zero-write cloning,
/// and <see cref="IEventBus"/> broadcasts.
/// </summary>
/// <remarks>
/// <para>
/// Initializes a new instance of the <see cref="RaffleService"/> class.
/// </para>
/// </remarks>
/// <param name="raffleStore">Optional raffle persistence store.</param>
/// <param name="engagementSettingsStore">Optional engagement settings store for <see cref="WorkspaceEngagementSettings.MaxActiveRaffles"/>.</param>
/// <param name="eligibilityEvaluator">Optional viewer eligibility evaluator.</param>
/// <param name="identityService">Optional viewer identity service for canonical profile and linked identity resolution.</param>
/// <param name="profileStore">Optional viewer profile store for point charges, refunds, and fallback profile resolution.</param>
/// <param name="permissionStore">Optional permission store for role roster and custom permission group weight evaluation.</param>
/// <param name="eventBus">Optional event bus for publishing raffle lifecycle and draw events.</param>
/// <param name="timeProvider">Optional time provider; defaults to <see cref="TimeProvider.System"/>.</param>
[method: ActivatorUtilitiesConstructor]
public sealed class RaffleService(
    IRaffleStore? raffleStore = null,
    IEngagementSettingsStore? engagementSettingsStore = null,
    IEngagementEligibilityEvaluator? eligibilityEvaluator = null,
    IViewerIdentityService? identityService = null,
    IViewerProfileStore? profileStore = null,
    IPermissionStore? permissionStore = null,
    IEventBus? eventBus = null,
    TimeProvider? timeProvider = null) : IRaffleService
{
    /// <summary>
    /// Maximum allowed character length for a raffle title.
    /// </summary>
    public const int MaxTitleLength = 200;

    /// <summary>
    /// Maximum allowed character length for an optional raffle keyword.
    /// </summary>
    public const int MaxKeywordLength = 64;

    /// <summary>
    /// Maximum allowed character length for a viewer display name stored on entries and winners.
    /// </summary>
    private const int _maxDisplayNameLength = 128;

    /// <summary>
    /// Optional raffle persistence store.
    /// </summary>
    private readonly IRaffleStore? _raffleStore = raffleStore;

    /// <summary>
    /// Optional engagement settings store.
    /// </summary>
    private readonly IEngagementSettingsStore? _engagementSettingsStore = engagementSettingsStore;

    /// <summary>
    /// Optional viewer eligibility evaluator.
    /// </summary>
    private readonly IEngagementEligibilityEvaluator? _eligibilityEvaluator = eligibilityEvaluator;

    /// <summary>
    /// Optional viewer identity service.
    /// </summary>
    private readonly IViewerIdentityService? _identityService = identityService;

    /// <summary>
    /// Optional viewer profile store.
    /// </summary>
    private readonly IViewerProfileStore? _profileStore = profileStore;

    /// <summary>
    /// Optional permission store.
    /// </summary>
    private readonly IPermissionStore? _permissionStore = permissionStore;

    /// <summary>
    /// Optional event bus.
    /// </summary>
    private readonly IEventBus? _eventBus = eventBus;

    /// <summary>
    /// Time provider supplying UTC timestamps.
    /// </summary>
    private readonly TimeProvider _timeProvider = timeProvider ?? TimeProvider.System;

    /// <summary>
    /// Per-workspace semaphores serializing raffle lifecycle, entry, draw, and cancel mutations.
    /// </summary>
    private readonly ConcurrentDictionary<Guid, SemaphoreSlim> _workspaceLocks = new();

    /// <inheritdoc/>
    public ValueTask<WorkspaceRaffle?> GetByIdAsync(
        Guid workspaceId,
        Guid raffleId,
        bool includeDetails = true,
        CancellationToken cancellationToken = default) =>
        this.RequireStore().GetByIdAsync(workspaceId, raffleId, includeDetails, cancellationToken);

    /// <inheritdoc/>
    public ValueTask<WorkspaceRaffle?> GetBySlugAsync(
        Guid workspaceId,
        string slug,
        bool includeDetails = true,
        CancellationToken cancellationToken = default)
    {
        string normalizedSlug = EngagementSlugHelper.NormalizeSlug(slug, "raffle");
        return this.RequireStore().GetBySlugAsync(workspaceId, normalizedSlug, includeDetails, cancellationToken);
    }

    /// <inheritdoc/>
    public ValueTask<WorkspaceRaffle?> GetPrimaryActiveAsync(
        Guid workspaceId,
        bool includeDetails = true,
        CancellationToken cancellationToken = default) =>
        this.RequireStore().GetPrimaryActiveAsync(workspaceId, includeDetails, cancellationToken);

    /// <inheritdoc/>
    public ValueTask<IReadOnlyList<WorkspaceRaffle>> ListByWorkspaceAsync(
        Guid workspaceId,
        bool includeClosed = true,
        bool includeDetails = true,
        CancellationToken cancellationToken = default) =>
        this.RequireStore().ListByWorkspaceAsync(workspaceId, includeClosed, includeDetails, cancellationToken);

    /// <inheritdoc/>
    public async ValueTask<WorkspaceRaffle> CreateDraftAsync(
        RaffleDraft draft,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(draft);
        ValidateDraftInputs(draft);

        IRaffleStore store = this.RequireStore();
        SemaphoreSlim gate = this.GetWorkspaceLock(draft.WorkspaceId);
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            IReadOnlyList<string> existingSlugs = await store
                .GetExistingSlugsAsync(draft.WorkspaceId, cancellationToken)
                .ConfigureAwait(false);

            string slugSource = string.IsNullOrWhiteSpace(draft.Slug) ? draft.Title : draft.Slug;
            string uniqueSlug = EngagementSlugHelper.BuildUniqueSlug(slugSource, existingSlugs, "raffle");
            DateTimeOffset now = this._timeProvider.GetUtcNow();

            WorkspaceRaffle entity = new()
            {
                Id = Guid.CreateVersion7(),
                WorkspaceId = draft.WorkspaceId,
                Title = TrimWithLimit(draft.Title, MaxTitleLength),
                Slug = uniqueSlug,
                IsPrimary = false,
                Status = EngagementInstanceStatus.Draft,
                Keyword = NormalizeKeyword(draft.Keyword),
                EligibilityRulesJson = (draft.EligibilityRules ?? new EngagementEligibilityRules()).ToJson(),
                EntryCostPoints = draft.EntryCostPoints,
                MaxEntriesPerViewer = draft.MaxEntriesPerViewer,
                MaxTotalTicketsPerViewer = draft.MaxTotalTicketsPerViewer,
                RefundOnCancelBeforeDraw = draft.RefundOnCancelBeforeDraw,
                WeightStackingMode = draft.WeightStackingMode,
                WeightRulesJson = RaffleWeightRule.SerializeList(draft.WeightRules),
                RemoveWinnerOnRedraw = draft.RemoveWinnerOnRedraw,
                RepeatWinnerCooldownHours = draft.RepeatWinnerCooldownHours,
                RepeatWinnerCooldownRaffles = draft.RepeatWinnerCooldownRaffles,
                AllowRepeatWinnersOverride = draft.AllowRepeatWinnersOverride,
                WinnerClaimTimeoutSeconds = draft.WinnerClaimTimeoutSeconds,
                AutoCloseDurationSeconds = draft.AutoCloseDurationSeconds,
                ClosesAtUtc = null,
                PausedRemainingSeconds = null,
                WarningBeforeCloseSeconds = draft.WarningBeforeCloseSeconds,
                CloseWarningSentAtUtc = null,
                AnnounceOnAutoClose = draft.AnnounceOnAutoClose,
                CreatedAtUtc = now,
                UpdatedAtUtc = now,
                ClosedAtUtc = null,
            };

            WorkspaceRaffle persisted = await store.UpsertRaffleAsync(entity, cancellationToken).ConfigureAwait(false);
            await this.PublishUpdatedEventAsync(persisted, "Created", now, cancellationToken).ConfigureAwait(false);
            return persisted;
        }
        finally
        {
            _ = gate.Release();
        }
    }

    /// <inheritdoc/>
    public async ValueTask<WorkspaceRaffle> UpdateAsync(
        Guid workspaceId,
        Guid raffleId,
        RaffleDraft update,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(update);
        ValidateDraftInputs(update);

        IRaffleStore store = this.RequireStore();
        SemaphoreSlim gate = this.GetWorkspaceLock(workspaceId);
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            WorkspaceRaffle existing = await RequireRaffleAsync(store, workspaceId, raffleId, includeDetails: true, cancellationToken).ConfigureAwait(false);
            if (existing.Status == EngagementInstanceStatus.Closed)
            {
                throw new InvalidOperationException("Cannot update a closed raffle.");
            }

            IReadOnlyList<string> existingSlugs = await store
                .GetExistingSlugsAsync(workspaceId, cancellationToken)
                .ConfigureAwait(false);
            List<string> otherSlugs = [.. existingSlugs.Where(s => !string.Equals(s, existing.Slug, StringComparison.OrdinalIgnoreCase))];

            string slugSource = string.IsNullOrWhiteSpace(update.Slug) ? update.Title : update.Slug;
            string uniqueSlug = EngagementSlugHelper.BuildUniqueSlug(slugSource, otherSlugs, "raffle");
            DateTimeOffset now = this._timeProvider.GetUtcNow();

            existing.Title = TrimWithLimit(update.Title, MaxTitleLength);
            existing.Slug = uniqueSlug;
            existing.Keyword = NormalizeKeyword(update.Keyword);
            existing.EligibilityRulesJson = (update.EligibilityRules ?? new EngagementEligibilityRules()).ToJson();
            existing.EntryCostPoints = update.EntryCostPoints;
            existing.MaxEntriesPerViewer = update.MaxEntriesPerViewer;
            existing.MaxTotalTicketsPerViewer = update.MaxTotalTicketsPerViewer;
            existing.RefundOnCancelBeforeDraw = update.RefundOnCancelBeforeDraw;
            existing.WeightStackingMode = update.WeightStackingMode;
            existing.WeightRulesJson = RaffleWeightRule.SerializeList(update.WeightRules);
            existing.RemoveWinnerOnRedraw = update.RemoveWinnerOnRedraw;
            existing.RepeatWinnerCooldownHours = update.RepeatWinnerCooldownHours;
            existing.RepeatWinnerCooldownRaffles = update.RepeatWinnerCooldownRaffles;
            existing.AllowRepeatWinnersOverride = update.AllowRepeatWinnersOverride;
            existing.WinnerClaimTimeoutSeconds = update.WinnerClaimTimeoutSeconds;
            existing.AutoCloseDurationSeconds = update.AutoCloseDurationSeconds;
            existing.WarningBeforeCloseSeconds = update.WarningBeforeCloseSeconds;
            existing.AnnounceOnAutoClose = update.AnnounceOnAutoClose;
            existing.UpdatedAtUtc = now;

            WorkspaceRaffle persisted = await store.UpsertRaffleAsync(existing, cancellationToken).ConfigureAwait(false);
            await this.PublishUpdatedEventAsync(persisted, "Updated", now, cancellationToken).ConfigureAwait(false);
            return persisted;
        }
        finally
        {
            _ = gate.Release();
        }
    }

    /// <inheritdoc/>
    public async ValueTask<WorkspaceRaffle> OpenAsync(
        Guid workspaceId,
        Guid raffleId,
        bool? setAsPrimary = null,
        CancellationToken cancellationToken = default)
    {
        IRaffleStore store = this.RequireStore();
        SemaphoreSlim gate = this.GetWorkspaceLock(workspaceId);
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            WorkspaceRaffle raffle = await RequireRaffleAsync(store, workspaceId, raffleId, includeDetails: true, cancellationToken).ConfigureAwait(false);
            EngagementLifecycleHelper.EnsureCanTransition(raffle.Status, EngagementInstanceStatus.Open);

            bool willBePrimary;
            if (setAsPrimary == true)
            {
                willBePrimary = true;
            }
            else if (setAsPrimary == false)
            {
                willBePrimary = false;
            }
            else
            {
                WorkspaceRaffle? currentPrimary = await store.GetPrimaryActiveAsync(workspaceId, includeDetails: false, cancellationToken).ConfigureAwait(false);
                willBePrimary = currentPrimary is null || currentPrimary.Id == raffle.Id || raffle.IsPrimary;
            }

            DateTimeOffset now = this._timeProvider.GetUtcNow();

            if (raffle.Status == EngagementInstanceStatus.Draft)
            {
                int maxActive = await this.GetMaxActiveRafflesAsync(workspaceId, cancellationToken).ConfigureAwait(false);
                int currentActive = await store.CountActiveAsync(workspaceId, cancellationToken).ConfigureAwait(false);
                if (currentActive >= maxActive)
                {
                    throw new InvalidOperationException(
                        $"Workspace has reached the maximum of {maxActive} active raffles.");
                }

                if (raffle.AutoCloseDurationSeconds is > 0)
                {
                    raffle.ClosesAtUtc = now.AddSeconds(raffle.AutoCloseDurationSeconds.Value);
                    raffle.PausedRemainingSeconds = null;
                    raffle.CloseWarningSentAtUtc = null;
                }
            }
            else if (raffle.Status == EngagementInstanceStatus.Locked)
            {
                EngagementTimerPauseState resumed = EngagementLifecycleHelper.ResumeOnUnlock(raffle.PausedRemainingSeconds, now);
                raffle.ClosesAtUtc = resumed.ClosesAtUtc;
                raffle.PausedRemainingSeconds = resumed.PausedRemainingSeconds;
            }

            raffle.IsPrimary = willBePrimary;
            raffle.Status = EngagementInstanceStatus.Open;
            raffle.UpdatedAtUtc = now;

            WorkspaceRaffle persisted = await store.UpsertRaffleAsync(raffle, cancellationToken).ConfigureAwait(false);
            await this.PublishUpdatedEventAsync(persisted, "Opened", now, cancellationToken).ConfigureAwait(false);
            return persisted;
        }
        finally
        {
            _ = gate.Release();
        }
    }

    /// <inheritdoc/>
    public async ValueTask<WorkspaceRaffle> LockAsync(
        Guid workspaceId,
        Guid raffleId,
        CancellationToken cancellationToken = default)
    {
        IRaffleStore store = this.RequireStore();
        SemaphoreSlim gate = this.GetWorkspaceLock(workspaceId);
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            WorkspaceRaffle raffle = await RequireRaffleAsync(store, workspaceId, raffleId, includeDetails: true, cancellationToken).ConfigureAwait(false);
            EngagementLifecycleHelper.EnsureCanTransition(raffle.Status, EngagementInstanceStatus.Locked);

            DateTimeOffset now = this._timeProvider.GetUtcNow();
            EngagementTimerPauseState pauseState = EngagementLifecycleHelper.PauseOnLock(raffle.ClosesAtUtc, now);

            raffle.Status = EngagementInstanceStatus.Locked;
            raffle.ClosesAtUtc = pauseState.ClosesAtUtc;
            raffle.PausedRemainingSeconds = pauseState.PausedRemainingSeconds;
            raffle.UpdatedAtUtc = now;

            WorkspaceRaffle persisted = await store.UpsertRaffleAsync(raffle, cancellationToken).ConfigureAwait(false);
            await this.PublishUpdatedEventAsync(persisted, "Locked", now, cancellationToken).ConfigureAwait(false);
            return persisted;
        }
        finally
        {
            _ = gate.Release();
        }
    }

    /// <inheritdoc/>
    public async ValueTask<WorkspaceRaffle> UnlockAsync(
        Guid workspaceId,
        Guid raffleId,
        CancellationToken cancellationToken = default)
    {
        IRaffleStore store = this.RequireStore();
        SemaphoreSlim gate = this.GetWorkspaceLock(workspaceId);
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            WorkspaceRaffle raffle = await RequireRaffleAsync(store, workspaceId, raffleId, includeDetails: true, cancellationToken).ConfigureAwait(false);
            if (raffle.Status != EngagementInstanceStatus.Locked)
            {
                throw new InvalidOperationException($"Cannot unlock raffle in status {raffle.Status}; raffle must be Locked.");
            }

            EngagementLifecycleHelper.EnsureCanTransition(raffle.Status, EngagementInstanceStatus.Open);

            DateTimeOffset now = this._timeProvider.GetUtcNow();
            EngagementTimerPauseState resumeState = EngagementLifecycleHelper.ResumeOnUnlock(raffle.PausedRemainingSeconds, now);

            raffle.Status = EngagementInstanceStatus.Open;
            raffle.ClosesAtUtc = resumeState.ClosesAtUtc;
            raffle.PausedRemainingSeconds = resumeState.PausedRemainingSeconds;
            raffle.UpdatedAtUtc = now;

            WorkspaceRaffle persisted = await store.UpsertRaffleAsync(raffle, cancellationToken).ConfigureAwait(false);
            await this.PublishUpdatedEventAsync(persisted, "Unlocked", now, cancellationToken).ConfigureAwait(false);
            return persisted;
        }
        finally
        {
            _ = gate.Release();
        }
    }

    /// <inheritdoc/>
    public async ValueTask<WorkspaceRaffle> CloseAsync(
        Guid workspaceId,
        Guid raffleId,
        CancellationToken cancellationToken = default)
    {
        IRaffleStore store = this.RequireStore();
        SemaphoreSlim gate = this.GetWorkspaceLock(workspaceId);
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            WorkspaceRaffle raffle = await RequireRaffleAsync(store, workspaceId, raffleId, includeDetails: true, cancellationToken).ConfigureAwait(false);
            EngagementLifecycleHelper.EnsureCanTransition(raffle.Status, EngagementInstanceStatus.Closed);

            DateTimeOffset now = this._timeProvider.GetUtcNow();
            raffle.Status = EngagementInstanceStatus.Closed;
            raffle.IsPrimary = false;
            raffle.ClosesAtUtc = null;
            raffle.PausedRemainingSeconds = null;
            raffle.ClosedAtUtc = now;
            raffle.UpdatedAtUtc = now;

            WorkspaceRaffle persisted = await store.UpsertRaffleAsync(raffle, cancellationToken).ConfigureAwait(false);
            await this.PublishUpdatedEventAsync(persisted, "Closed", now, cancellationToken).ConfigureAwait(false);
            return persisted;
        }
        finally
        {
            _ = gate.Release();
        }
    }

    /// <inheritdoc/>
    public async ValueTask<RaffleCancelResult> CancelAndClearAsync(
        Guid workspaceId,
        Guid raffleId,
        CancellationToken cancellationToken = default)
    {
        IRaffleStore store = this.RequireStore();
        SemaphoreSlim gate = this.GetWorkspaceLock(workspaceId);
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            WorkspaceRaffle raffle = await RequireRaffleAsync(store, workspaceId, raffleId, includeDetails: true, cancellationToken).ConfigureAwait(false);
            if (raffle.Status == EngagementInstanceStatus.Closed)
            {
                throw new InvalidOperationException("Cannot cancel an already closed raffle.");
            }

            DateTimeOffset now = this._timeProvider.GetUtcNow();
            bool shouldRefund = raffle.RefundOnCancelBeforeDraw && raffle.Winners.Count == 0;
            int refundedCount = 0;
            long totalPointsRefunded = 0L;
            List<WorkspaceRaffleEntry> entriesToUpdate = [.. raffle.Entries];

            foreach (WorkspaceRaffleEntry entry in entriesToUpdate)
            {
                if (shouldRefund && !entry.PointsRefunded && entry.PointsPaid > 0L && this._profileStore is not null)
                {
                    (string refundPlatform, string refundUserId) = await this.ResolveLoyaltyTargetIdentityAsync(
                        workspaceId,
                        entry.ViewerProfileId,
                        entry.PlatformId,
                        entry.PlatformUserId,
                        cancellationToken).ConfigureAwait(false);

                    _ = await this._profileStore
                        .AdjustPointsAsync(workspaceId, refundPlatform, refundUserId, entry.PointsPaid, cancellationToken)
                        .ConfigureAwait(false);

                    entry.PointsRefunded = true;
                    refundedCount++;
                    totalPointsRefunded += entry.PointsPaid;
                }

                entry.IsRemovedFromPool = true;
                entry.UpdatedAtUtc = now;
            }

            if (entriesToUpdate.Count > 0)
            {
                await store.UpdateEntriesAsync(entriesToUpdate, cancellationToken).ConfigureAwait(false);
            }

            raffle.Status = EngagementInstanceStatus.Closed;
            raffle.IsPrimary = false;
            raffle.ClosesAtUtc = null;
            raffle.PausedRemainingSeconds = null;
            raffle.ClosedAtUtc = now;
            raffle.UpdatedAtUtc = now;

            WorkspaceRaffle persisted = await store.UpsertRaffleAsync(raffle, cancellationToken).ConfigureAwait(false);
            await this.PublishUpdatedEventAsync(persisted, "Canceled", now, cancellationToken).ConfigureAwait(false);

            return new RaffleCancelResult(
                Raffle: persisted,
                ClearedEntryCount: entriesToUpdate.Count,
                RefundedCount: refundedCount,
                TotalPointsRefunded: totalPointsRefunded);
        }
        finally
        {
            _ = gate.Release();
        }
    }

    /// <inheritdoc/>
    public async ValueTask<WorkspaceRaffle> SetPrimaryAsync(
        Guid workspaceId,
        Guid raffleId,
        CancellationToken cancellationToken = default)
    {
        IRaffleStore store = this.RequireStore();
        SemaphoreSlim gate = this.GetWorkspaceLock(workspaceId);
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            WorkspaceRaffle raffle = await RequireRaffleAsync(store, workspaceId, raffleId, includeDetails: false, cancellationToken).ConfigureAwait(false);
            if (raffle.Status is not (EngagementInstanceStatus.Open or EngagementInstanceStatus.Locked))
            {
                throw new InvalidOperationException("Only Open or Locked raffles can be promoted to primary.");
            }

            DateTimeOffset now = this._timeProvider.GetUtcNow();
            WorkspaceRaffle updated = await store.SetPrimaryAsync(workspaceId, raffleId, now, cancellationToken).ConfigureAwait(false)
                ?? throw new InvalidOperationException($"Raffle '{raffleId}' was not found.");

            await this.PublishUpdatedEventAsync(updated, "PrimaryChanged", now, cancellationToken).ConfigureAwait(false);
            return updated;
        }
        finally
        {
            _ = gate.Release();
        }
    }

    /// <inheritdoc/>
    public async ValueTask<bool> DeleteAsync(
        Guid workspaceId,
        Guid raffleId,
        CancellationToken cancellationToken = default)
    {
        IRaffleStore store = this.RequireStore();
        SemaphoreSlim gate = this.GetWorkspaceLock(workspaceId);
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            WorkspaceRaffle? existing = await store.GetByIdAsync(workspaceId, raffleId, includeDetails: false, cancellationToken).ConfigureAwait(false);
            if (existing is null)
            {
                return false;
            }

            bool deleted = await store.DeleteRaffleAsync(workspaceId, raffleId, cancellationToken).ConfigureAwait(false);
            if (deleted)
            {
                DateTimeOffset now = this._timeProvider.GetUtcNow();
                existing.Entries.Clear();
                existing.Winners.Clear();
                await this.PublishUpdatedEventAsync(existing, "Deleted", now, cancellationToken).ConfigureAwait(false);
            }

            return deleted;
        }
        finally
        {
            _ = gate.Release();
        }
    }

    /// <inheritdoc/>
    public async ValueTask<RaffleDraft> BuildCloneDraftAsync(
        Guid workspaceId,
        Guid sourceRaffleId,
        CancellationToken cancellationToken = default)
    {
        IRaffleStore store = this.RequireStore();
        WorkspaceRaffle source = await RequireRaffleAsync(store, workspaceId, sourceRaffleId, includeDetails: false, cancellationToken).ConfigureAwait(false);
        IReadOnlyList<string> existingSlugs = await store.GetExistingSlugsAsync(workspaceId, cancellationToken).ConfigureAwait(false);

        string cloneTitle = EngagementSlugHelper.BuildCloneTitle(source.Title, "Raffle");
        string cloneSlug = EngagementSlugHelper.BuildCloneSlug(source.Slug, existingSlugs, "raffle");
        EngagementEligibilityRules copiedRules = EngagementEligibilityRules.FromJsonOrDefault(source.EligibilityRulesJson);
        IReadOnlyList<RaffleWeightRule> copiedWeightRules = RaffleWeightRule.ParseListOrEmpty(source.WeightRulesJson);

        return new RaffleDraft(
            WorkspaceId: workspaceId,
            Title: cloneTitle,
            Slug: cloneSlug,
            IsPrimary: false,
            Status: EngagementInstanceStatus.Draft,
            Keyword: source.Keyword,
            EligibilityRules: copiedRules,
            EntryCostPoints: source.EntryCostPoints,
            MaxEntriesPerViewer: source.MaxEntriesPerViewer,
            MaxTotalTicketsPerViewer: source.MaxTotalTicketsPerViewer,
            RefundOnCancelBeforeDraw: source.RefundOnCancelBeforeDraw,
            WeightStackingMode: source.WeightStackingMode,
            WeightRules: copiedWeightRules,
            RemoveWinnerOnRedraw: source.RemoveWinnerOnRedraw,
            RepeatWinnerCooldownHours: source.RepeatWinnerCooldownHours,
            RepeatWinnerCooldownRaffles: source.RepeatWinnerCooldownRaffles,
            AllowRepeatWinnersOverride: source.AllowRepeatWinnersOverride,
            WinnerClaimTimeoutSeconds: source.WinnerClaimTimeoutSeconds,
            AutoCloseDurationSeconds: source.AutoCloseDurationSeconds,
            WarningBeforeCloseSeconds: source.WarningBeforeCloseSeconds,
            AnnounceOnAutoClose: source.AnnounceOnAutoClose,
            ClosesAtUtc: null,
            PausedRemainingSeconds: null,
            CloseWarningSentAtUtc: null);
    }

    /// <inheritdoc/>
    [SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase", Justification = "StreamActions normalizes platform and user identifiers to lowercase invariant.")]
    public async ValueTask<RaffleEnterResult> EnterAsync(
        RaffleEnterRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.PlatformId);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.PlatformUserId);

        if (request.RequestedEntries < 1)
        {
            return new RaffleEnterResult(Succeeded: false, FailureReason: "invalid_entry_count");
        }

        IRaffleStore store = this.RequireStore();
        string normalizedPlatform = request.PlatformId.Trim().ToLowerInvariant();
        string normalizedUserId = request.PlatformUserId.Trim().ToLowerInvariant();

        SemaphoreSlim gate = this.GetWorkspaceLock(request.WorkspaceId);
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            WorkspaceRaffle? raffle = await store
                .GetByIdAsync(request.WorkspaceId, request.RaffleId, includeDetails: true, cancellationToken)
                .ConfigureAwait(false);

            if (raffle is null)
            {
                return new RaffleEnterResult(Succeeded: false, FailureReason: "raffle_not_found");
            }

            if (raffle.Status != EngagementInstanceStatus.Open)
            {
                return new RaffleEnterResult(Succeeded: false, FailureReason: "raffle_not_open", Raffle: raffle);
            }

            long requestedCost = raffle.EntryCostPoints > 0L
                ? checked(raffle.EntryCostPoints * request.RequestedEntries)
                : 0L;

            EngagementEligibilityRules eligibilityRules = EngagementEligibilityRules.FromJsonOrDefault(raffle.EligibilityRulesJson);
            Guid? canonicalProfileId = request.ViewerProfileId is Guid explicitId && explicitId != Guid.Empty
                ? explicitId
                : null;

            if (this._eligibilityEvaluator is not null)
            {
                EngagementEligibilityResult eligibility = await this._eligibilityEvaluator.EvaluateAsync(
                    new EngagementEligibilityRequest(
                        WorkspaceId: request.WorkspaceId,
                        PlatformId: normalizedPlatform,
                        PlatformUserId: normalizedUserId,
                        Rules: eligibilityRules,
                        IsNonChatChannel: request.IsNonChatChannel,
                        ViewerProfileId: canonicalProfileId,
                        EntryCostPoints: requestedCost > 0L ? requestedCost : null,
                        Designations: request.Designations,
                        SubscriptionTier: request.SubscriptionTier,
                        DiscordRoleIds: request.DiscordRoleIds),
                    cancellationToken).ConfigureAwait(false);

                if (eligibility.CanonicalProfileId is Guid resolvedId && resolvedId != Guid.Empty)
                {
                    canonicalProfileId = resolvedId;
                }

                if (!eligibility.IsEligible)
                {
                    return new RaffleEnterResult(
                        Succeeded: false,
                        FailureReason: eligibility.FailureReason ?? "eligibility_not_met",
                        Raffle: raffle);
                }
            }
            else if (!canonicalProfileId.HasValue)
            {
                canonicalProfileId = await this.ResolveCanonicalProfileIdAsync(
                    request.WorkspaceId,
                    normalizedPlatform,
                    normalizedUserId,
                    cancellationToken).ConfigureAwait(false);
            }

            Guid entrantProfileKey = canonicalProfileId ?? BuildDeterministicEntrantId(request.WorkspaceId, normalizedPlatform, normalizedUserId);

            WorkspaceRaffleEntry? existingEntry = raffle.Entries.FirstOrDefault(e =>
                e.ViewerProfileId == entrantProfileKey
                || (canonicalProfileId.HasValue && e.ViewerProfileId == canonicalProfileId.Value)
                || (string.Equals(e.PlatformId, normalizedPlatform, StringComparison.OrdinalIgnoreCase)
                    && string.Equals(e.PlatformUserId, normalizedUserId, StringComparison.OrdinalIgnoreCase)));

            if (existingEntry is { IsRemovedFromPool: true })
            {
                return new RaffleEnterResult(Succeeded: false, FailureReason: "already_won", Raffle: raffle);
            }

            int existingPurchased = existingEntry?.PurchasedEntries ?? 0;
            int newTotalPurchased = existingPurchased + request.RequestedEntries;
            if (newTotalPurchased > raffle.MaxEntriesPerViewer)
            {
                return new RaffleEnterResult(Succeeded: false, FailureReason: "max_entries_reached", Raffle: raffle);
            }

            string spendPlatform = normalizedPlatform;
            string spendUserId = normalizedUserId;
            if (requestedCost > 0L)
            {
                if (this._profileStore is null)
                {
                    return new RaffleEnterResult(Succeeded: false, FailureReason: "loyalty_unavailable", Raffle: raffle);
                }

                (spendPlatform, spendUserId) = await this.ResolveLoyaltyTargetIdentityAsync(
                    request.WorkspaceId,
                    canonicalProfileId ?? Guid.Empty,
                    normalizedPlatform,
                    normalizedUserId,
                    cancellationToken).ConfigureAwait(false);

                bool spent = await this._profileStore
                    .TrySpendPointsAsync(request.WorkspaceId, spendPlatform, spendUserId, requestedCost, cancellationToken)
                    .ConfigureAwait(false);

                if (!spent)
                {
                    return new RaffleEnterResult(Succeeded: false, FailureReason: "insufficient_points", Raffle: raffle);
                }
            }

            DateTimeOffset now = this._timeProvider.GetUtcNow();
            IReadOnlyList<RaffleWeightRule> weightRules = RaffleWeightRule.ParseListOrEmpty(raffle.WeightRulesJson);
            (int bonusEntries, int effectiveTickets) = await this.CalculateWeightedTicketsAsync(
                request,
                normalizedPlatform,
                normalizedUserId,
                canonicalProfileId,
                eligibilityRules,
                weightRules,
                raffle.WeightStackingMode,
                newTotalPurchased,
                raffle.MaxTotalTicketsPerViewer,
                cancellationToken).ConfigureAwait(false);

            string safeDisplayName = TrimWithLimit(
                string.IsNullOrWhiteSpace(request.DisplayName) ? normalizedUserId : request.DisplayName,
                _maxDisplayNameLength);

            WorkspaceRaffleEntry entryToPersist = new()
            {
                Id = existingEntry?.Id ?? Guid.CreateVersion7(),
                WorkspaceId = request.WorkspaceId,
                RaffleId = raffle.Id,
                ViewerProfileId = entrantProfileKey,
                PlatformId = normalizedPlatform,
                PlatformUserId = normalizedUserId,
                DisplayName = safeDisplayName,
                PurchasedEntries = newTotalPurchased,
                BonusEntries = bonusEntries,
                EffectiveTickets = effectiveTickets,
                PointsPaid = (existingEntry?.PointsPaid ?? 0L) + requestedCost,
                PointsRefunded = false,
                IsRemovedFromPool = false,
                EnteredAtUtc = existingEntry?.EnteredAtUtc ?? now,
                UpdatedAtUtc = now,
            };

            WorkspaceRaffleEntry persistedEntry;
            try
            {
                persistedEntry = await store.UpsertEntryAsync(entryToPersist, cancellationToken).ConfigureAwait(false);
            }
            catch
            {
                if (requestedCost > 0L && this._profileStore is not null)
                {
                    _ = await this._profileStore
                        .AdjustPointsAsync(request.WorkspaceId, spendPlatform, spendUserId, requestedCost, CancellationToken.None)
                        .ConfigureAwait(false);
                }

                throw;
            }

            WorkspaceRaffle updatedRaffle = await store
                .GetByIdAsync(request.WorkspaceId, raffle.Id, includeDetails: true, cancellationToken)
                .ConfigureAwait(false) ?? raffle;

            string eventType = existingEntry is null ? "Entered" : "EntriesAdded";
            await this.PublishUpdatedEventAsync(updatedRaffle, eventType, now, cancellationToken).ConfigureAwait(false);

            return new RaffleEnterResult(
                Succeeded: true,
                Entry: persistedEntry,
                Raffle: updatedRaffle,
                PointsCharged: requestedCost);
        }
        finally
        {
            _ = gate.Release();
        }
    }

    /// <inheritdoc/>
    public async ValueTask<RaffleDrawResult> DrawWinnerAsync(
        Guid workspaceId,
        Guid raffleId,
        bool isReroll = false,
        CancellationToken cancellationToken = default)
    {
        IRaffleStore store = this.RequireStore();
        SemaphoreSlim gate = this.GetWorkspaceLock(workspaceId);
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            WorkspaceRaffle? raffle = await store
                .GetByIdAsync(workspaceId, raffleId, includeDetails: true, cancellationToken)
                .ConfigureAwait(false);

            if (raffle is null)
            {
                return new RaffleDrawResult(Succeeded: false, FailureReason: "raffle_not_found");
            }

            if (raffle.Status is not (EngagementInstanceStatus.Open or EngagementInstanceStatus.Locked))
            {
                return new RaffleDrawResult(Succeeded: false, FailureReason: "raffle_not_drawable", Raffle: raffle);
            }

            DateTimeOffset now = this._timeProvider.GetUtcNow();
            HashSet<Guid> cooldownBlockedProfiles = await GetRepeatWinnerCooldownProfilesAsync(
                store,
                raffle,
                now,
                cancellationToken).ConfigureAwait(false);

            List<WorkspaceRaffleEntry> eligibleEntries = [.. raffle.Entries
                .Where(e => !e.IsRemovedFromPool
                    && e.EffectiveTickets > 0
                    && !cooldownBlockedProfiles.Contains(e.ViewerProfileId))
                .OrderBy(static e => e.EnteredAtUtc)
                .ThenBy(static e => e.Id)];

            if (eligibleEntries.Count == 0)
            {
                return new RaffleDrawResult(Succeeded: false, FailureReason: "no_eligible_entries", Raffle: raffle);
            }

            long totalTicketsLong = 0L;
            foreach (WorkspaceRaffleEntry entry in eligibleEntries)
            {
                totalTicketsLong += entry.EffectiveTickets;
            }

            if (totalTicketsLong <= 0L)
            {
                return new RaffleDrawResult(Succeeded: false, FailureReason: "no_eligible_entries", Raffle: raffle);
            }

            int totalTickets = totalTicketsLong >= int.MaxValue ? int.MaxValue : (int)totalTicketsLong;
            int winningTicketIndex = RandomNumberGenerator.GetInt32(totalTickets);

            WorkspaceRaffleEntry? winningEntry = null;
            long cumulative = 0L;
            foreach (WorkspaceRaffleEntry entry in eligibleEntries)
            {
                cumulative += entry.EffectiveTickets;
                if (winningTicketIndex < cumulative)
                {
                    winningEntry = entry;
                    break;
                }
            }

            winningEntry ??= eligibleEntries[^1];

            int nextSequence = raffle.Winners.Count == 0
                ? 1
                : raffle.Winners.Max(static w => w.DrawSequence) + 1;

            DateTimeOffset? claimDeadlineUtc = raffle.WinnerClaimTimeoutSeconds > 0
                ? now.AddSeconds(raffle.WinnerClaimTimeoutSeconds)
                : null;

            WorkspaceRaffleWinner winner = new()
            {
                Id = Guid.CreateVersion7(),
                WorkspaceId = workspaceId,
                RaffleId = raffle.Id,
                ViewerProfileId = winningEntry.ViewerProfileId,
                PlatformId = winningEntry.PlatformId,
                PlatformUserId = winningEntry.PlatformUserId,
                DisplayName = winningEntry.DisplayName,
                DrawSequence = nextSequence,
                IsReroll = isReroll,
                ClaimDeadlineUtc = claimDeadlineUtc,
                ClaimedAtUtc = null,
                ClaimedPlatformId = null,
                ClaimedMessage = null,
                DrawnAtUtc = now,
            };

            WorkspaceRaffleWinner persistedWinner = await store.AddWinnerAsync(
                winner,
                removeEntryIdFromPool: raffle.RemoveWinnerOnRedraw ? winningEntry.Id : null,
                updatedAtUtc: now,
                cancellationToken: cancellationToken).ConfigureAwait(false);

            WorkspaceRaffle updatedRaffle = await store
                .GetByIdAsync(workspaceId, raffle.Id, includeDetails: true, cancellationToken)
                .ConfigureAwait(false) ?? raffle;

            await this.PublishUpdatedEventAsync(updatedRaffle, isReroll ? "Rerolled" : "WinnerDrawn", now, cancellationToken).ConfigureAwait(false);

            if (this._eventBus is not null)
            {
                await this._eventBus.PublishAsync(
                    new RaffleWinnerDrawnEvent(
                        WorkspaceId: workspaceId,
                        RaffleId: raffle.Id,
                        WinnerId: persistedWinner.Id,
                        ViewerProfileId: persistedWinner.ViewerProfileId,
                        DisplayName: persistedWinner.DisplayName,
                        PlatformId: persistedWinner.PlatformId,
                        PlatformUserId: persistedWinner.PlatformUserId,
                        DrawSequence: persistedWinner.DrawSequence,
                        IsReroll: persistedWinner.IsReroll,
                        ClaimDeadlineUtc: persistedWinner.ClaimDeadlineUtc,
                        DrawnAtUtc: persistedWinner.DrawnAtUtc),
                    cancellationToken).ConfigureAwait(false);
            }

            return new RaffleDrawResult(
                Succeeded: true,
                Winner: persistedWinner,
                Raffle: updatedRaffle);
        }
        finally
        {
            _ = gate.Release();
        }
    }

    /// <summary>
    /// Computes zero-cost bonus tickets and total effective tickets for a viewer based on matching weight rules,
    /// <see cref="RaffleWeightStackingMode"/>, and <see cref="WorkspaceRaffle.MaxTotalTicketsPerViewer"/>.
    /// </summary>
    [SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase", Justification = "StreamActions normalizes platform and user identifiers to lowercase invariant.")]
    private async ValueTask<(int BonusEntries, int EffectiveTickets)> CalculateWeightedTicketsAsync(
        RaffleEnterRequest request,
        string normalizedPlatform,
        string normalizedUserId,
        Guid? canonicalProfileId,
        EngagementEligibilityRules eligibilityRules,
        IReadOnlyList<RaffleWeightRule> weightRules,
        RaffleWeightStackingMode stackingMode,
        int purchasedEntries,
        int? maxTotalTicketsPerViewer,
        CancellationToken cancellationToken)
    {
        if (weightRules.Count == 0)
        {
            int cappedBase = maxTotalTicketsPerViewer is > 0
                ? Math.Min(purchasedEntries, maxTotalTicketsPerViewer.Value)
                : purchasedEntries;
            return (0, cappedBase);
        }

        HashSet<string> allowedPlatforms = BuildNormalizedSet(eligibilityRules.AllowedPlatformIds);
        List<WorkspaceViewerIdentity> linkedIdentities = await this.GetLinkedIdentitiesAsync(
            request.WorkspaceId,
            canonicalProfileId,
            cancellationToken).ConfigureAwait(false);

        HashSet<string> eligiblePlatforms = new(StringComparer.OrdinalIgnoreCase);
        List<(string PlatformId, string PlatformUserId)> identitiesToInspect = [];
        HashSet<(string PlatformId, string PlatformUserId)> seenIdentities = [];

        foreach (WorkspaceViewerIdentity identity in linkedIdentities)
        {
            if (string.IsNullOrWhiteSpace(identity.PlatformId) || string.IsNullOrWhiteSpace(identity.PlatformUserId))
            {
                continue;
            }

            string p = identity.PlatformId.Trim().ToLowerInvariant();
            if (allowedPlatforms.Count > 0 && !allowedPlatforms.Contains(p))
            {
                continue;
            }

            string u = identity.PlatformUserId.Trim().ToLowerInvariant();
            _ = eligiblePlatforms.Add(p);
            if (seenIdentities.Add((p, u)))
            {
                identitiesToInspect.Add((p, u));
            }
        }

        bool includeIncomingForRuntime = !request.IsNonChatChannel || allowedPlatforms.Count == 0 || allowedPlatforms.Contains(normalizedPlatform);
        if (includeIncomingForRuntime)
        {
            _ = eligiblePlatforms.Add(normalizedPlatform);
            if (seenIdentities.Add((normalizedPlatform, normalizedUserId)))
            {
                identitiesToInspect.Add((normalizedPlatform, normalizedUserId));
            }
        }

        PlatformUserDesignations effectiveDesignations = includeIncomingForRuntime
            ? request.Designations
            : PlatformUserDesignations.None;
        int effectiveSubTier = includeIncomingForRuntime
            ? Math.Clamp(request.SubscriptionTier ?? 0, 0, 3)
            : 0;

        if (effectiveDesignations.HasFlag(PlatformUserDesignations.Subscriber) && effectiveSubTier < 1)
        {
            effectiveSubTier = 1;
        }

        HashSet<Guid> viewerCustomGroupIds = [];
        if (this._permissionStore is not null)
        {
            foreach ((string platformId, string platformUserId) in identitiesToInspect)
            {
                WorkspacePlatformRoleRoster? roster = await this._permissionStore
                    .GetPlatformRoleRosterAsync(request.WorkspaceId, platformId, platformUserId, cancellationToken)
                    .ConfigureAwait(false);

                if (roster is not null)
                {
                    effectiveDesignations |= roster.Designations;
                    if (roster.Designations.HasFlag(PlatformUserDesignations.Subscriber) && effectiveSubTier < 1)
                    {
                        effectiveSubTier = 1;
                    }
                }

                IReadOnlyList<Guid> groups = await this._permissionStore
                    .GetUserGroupIdsAsync(request.WorkspaceId, platformId, platformUserId, cancellationToken)
                    .ConfigureAwait(false);

                foreach (Guid groupId in groups)
                {
                    if (groupId != Guid.Empty)
                    {
                        _ = viewerCustomGroupIds.Add(groupId);
                    }
                }
            }
        }

        HashSet<string> viewerDiscordRoles = BuildNormalizedSet(request.DiscordRoleIds);

        List<RaffleWeightRule> matchedRules = [];
        foreach (RaffleWeightRule rule in weightRules)
        {
            if (DoesRuleMatch(rule, effectiveDesignations, effectiveSubTier, viewerDiscordRoles, viewerCustomGroupIds, eligiblePlatforms))
            {
                matchedRules.Add(rule);
            }
        }

        return ApplyWeightStacking(purchasedEntries, stackingMode, matchedRules, maxTotalTicketsPerViewer);
    }

    /// <summary>
    /// Evaluates whether a single <see cref="RaffleWeightRule"/> matches the viewer's effective designations, tier, groups, Discord roles, or platforms.
    /// </summary>
    private static bool DoesRuleMatch(
        RaffleWeightRule rule,
        PlatformUserDesignations designations,
        int effectiveSubTier,
        HashSet<string> discordRoles,
        HashSet<Guid> customGroupIds,
        HashSet<string> eligiblePlatforms) =>
        rule.Kind switch
        {
            RaffleWeightRuleKind.Follower => designations.HasFlag(PlatformUserDesignations.Follower),
            RaffleWeightRuleKind.Vip => designations.HasFlag(PlatformUserDesignations.Vip),
            RaffleWeightRuleKind.Moderator => designations.HasFlag(PlatformUserDesignations.Moderator),
            RaffleWeightRuleKind.Broadcaster => designations.HasFlag(PlatformUserDesignations.Broadcaster),
            RaffleWeightRuleKind.SubscriptionTier => effectiveSubTier >= Math.Clamp(rule.MinimumSubscriptionTier ?? 1, 1, 3),
            RaffleWeightRuleKind.DiscordRole => !string.IsNullOrWhiteSpace(rule.DiscordRoleId) && discordRoles.Contains(rule.DiscordRoleId.Trim()),
            RaffleWeightRuleKind.CustomGroup => rule.CustomGroupId is Guid gid && gid != Guid.Empty && customGroupIds.Contains(gid),
            RaffleWeightRuleKind.Platform => !string.IsNullOrWhiteSpace(rule.PlatformId) && eligiblePlatforms.Contains(rule.PlatformId.Trim()),
            _ => false,
        };

    /// <summary>
    /// Combines matching weight rules into bonus entries and total effective tickets according to <paramref name="mode"/>
    /// and clamps by <paramref name="maxTotalTicketsPerViewer"/> when configured.
    /// </summary>
    internal static (int BonusEntries, int EffectiveTickets) ApplyWeightStacking(
        int purchasedEntries,
        RaffleWeightStackingMode mode,
        IReadOnlyList<RaffleWeightRule> matchedRules,
        int? maxTotalTicketsPerViewer)
    {
        int totalBonus = 0;

        if (matchedRules.Count > 0)
        {
            if (mode == RaffleWeightStackingMode.HighestMatch)
            {
                foreach (RaffleWeightRule rule in matchedRules)
                {
                    int ruleBonus = ComputeSingleRuleBonus(purchasedEntries, rule);
                    if (ruleBonus > totalBonus)
                    {
                        totalBonus = ruleBonus;
                    }
                }
            }
            else
            {
                foreach (RaffleWeightRule rule in matchedRules)
                {
                    totalBonus += ComputeSingleRuleBonus(purchasedEntries, rule);
                }
            }
        }

        int rawTotal = purchasedEntries + totalBonus;
        int effectiveTickets = maxTotalTicketsPerViewer is > 0
            ? Math.Min(rawTotal, maxTotalTicketsPerViewer.Value)
            : rawTotal;
        int effectiveBonus = Math.Max(0, effectiveTickets - purchasedEntries);
        return (effectiveBonus, effectiveTickets);
    }

    /// <summary>
    /// Computes the bonus ticket contribution of a single <see cref="RaffleWeightRule"/> for <paramref name="purchasedEntries"/>.
    /// </summary>
    private static int ComputeSingleRuleBonus(int purchasedEntries, RaffleWeightRule rule)
    {
        int flatBonus = Math.Max(0, rule.BonusEntries);
        double extraMultiplier = rule.TicketMultiplier > 1.0 ? rule.TicketMultiplier - 1.0 : 0.0;
        int multiplierBonus = extraMultiplier > 0.0
            ? (int)Math.Round(purchasedEntries * extraMultiplier, MidpointRounding.AwayFromZero)
            : 0;
        return flatBonus + multiplierBonus;
    }

    /// <summary>
    /// Computes the set of canonical <see cref="WorkspaceViewerProfile"/> identifiers currently excluded from winning
    /// <paramref name="raffle"/> due to <see cref="WorkspaceRaffle.RepeatWinnerCooldownHours"/> or
    /// <see cref="WorkspaceRaffle.RepeatWinnerCooldownRaffles"/> unless <see cref="WorkspaceRaffle.AllowRepeatWinnersOverride"/> is enabled.
    /// </summary>
    private static async ValueTask<HashSet<Guid>> GetRepeatWinnerCooldownProfilesAsync(
        IRaffleStore store,
        WorkspaceRaffle raffle,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        HashSet<Guid> blocked = [];
        if (raffle.AllowRepeatWinnersOverride
            || (raffle.RepeatWinnerCooldownHours <= 0 && raffle.RepeatWinnerCooldownRaffles <= 0))
        {
            return blocked;
        }

        IReadOnlyList<WorkspaceRaffleWinner> allWinners = await store
            .ListWinnersByWorkspaceAsync(raffle.WorkspaceId, cancellationToken)
            .ConfigureAwait(false);

        if (allWinners.Count == 0)
        {
            return blocked;
        }

        if (raffle.RepeatWinnerCooldownHours > 0)
        {
            DateTimeOffset cutoff = now.AddHours(-raffle.RepeatWinnerCooldownHours);
            foreach (WorkspaceRaffleWinner winner in allWinners)
            {
                if (winner.RaffleId != raffle.Id && winner.DrawnAtUtc > cutoff)
                {
                    _ = blocked.Add(winner.ViewerProfileId);
                }
            }
        }

        if (raffle.RepeatWinnerCooldownRaffles > 0)
        {
            List<Guid> recentPriorRaffleIds = [.. allWinners
                .Where(w => w.RaffleId != raffle.Id)
                .GroupBy(static w => w.RaffleId)
                .Select(static g => (RaffleId: g.Key, LatestDrawUtc: g.Max(static w => w.DrawnAtUtc)))
                .OrderByDescending(static x => x.LatestDrawUtc)
                .Take(raffle.RepeatWinnerCooldownRaffles)
                .Select(static x => x.RaffleId)];

            HashSet<Guid> cooldownRaffleSet = [.. recentPriorRaffleIds];
            foreach (WorkspaceRaffleWinner winner in allWinners)
            {
                if (cooldownRaffleSet.Contains(winner.RaffleId))
                {
                    _ = blocked.Add(winner.ViewerProfileId);
                }
            }
        }

        return blocked;
    }

    /// <summary>
    /// Resolves linked <see cref="WorkspaceViewerIdentity"/> records for a canonical viewer profile when available.
    /// </summary>
    private async ValueTask<List<WorkspaceViewerIdentity>> GetLinkedIdentitiesAsync(
        Guid workspaceId,
        Guid? canonicalProfileId,
        CancellationToken cancellationToken)
    {
        if (!canonicalProfileId.HasValue || canonicalProfileId.Value == Guid.Empty)
        {
            return [];
        }

        if (this._identityService is not null)
        {
            IReadOnlyList<WorkspaceViewerIdentity> identities = await this._identityService
                .GetIdentitiesAsync(workspaceId, canonicalProfileId.Value, cancellationToken)
                .ConfigureAwait(false);
            return [.. identities];
        }

        if (this._profileStore is not null)
        {
            IReadOnlyList<WorkspaceViewerIdentity> identities = await this._profileStore
                .GetIdentitiesAsync(workspaceId, canonicalProfileId.Value, cancellationToken)
                .ConfigureAwait(false);
            return [.. identities];
        }

        return [];
    }

    /// <summary>
    /// Resolves the platform/user identity tuple to pass to <see cref="IViewerLoyaltyStore"/> for point charges or refunds,
    /// ensuring canonical linked profiles resolve properly even when entered from non-platform channels.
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
    /// Resolves the canonical viewer profile identifier for <paramref name="platformId"/> and <paramref name="platformUserId"/> when available.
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
    /// Resolves the configured <see cref="WorkspaceEngagementSettings.MaxActiveRaffles"/> limit for <paramref name="workspaceId"/>.
    /// </summary>
    private async ValueTask<int> GetMaxActiveRafflesAsync(
        Guid workspaceId,
        CancellationToken cancellationToken)
    {
        if (this._engagementSettingsStore is null)
        {
            return new WorkspaceEngagementSettings { WorkspaceId = workspaceId }.MaxActiveRaffles;
        }

        WorkspaceEngagementSettings settings = await this._engagementSettingsStore
            .GetOrDefaultAsync(workspaceId, cancellationToken)
            .ConfigureAwait(false);

        return settings.MaxActiveRaffles;
    }

    /// <summary>
    /// Publishes a <see cref="RaffleUpdatedEvent"/> on <see cref="IEventBus"/> when configured.
    /// </summary>
    private ValueTask PublishUpdatedEventAsync(
        WorkspaceRaffle raffle,
        string eventType,
        DateTimeOffset occurredAtUtc,
        CancellationToken cancellationToken)
    {
        if (this._eventBus is null)
        {
            return ValueTask.CompletedTask;
        }

        int totalTickets = raffle.Entries
            .Where(static e => !e.IsRemovedFromPool)
            .Sum(static e => e.EffectiveTickets);

        return this._eventBus.PublishAsync(
            new RaffleUpdatedEvent(
                WorkspaceId: raffle.WorkspaceId,
                RaffleId: raffle.Id,
                EventType: eventType,
                Status: raffle.Status,
                IsPrimary: raffle.IsPrimary,
                Title: raffle.Title,
                Slug: raffle.Slug,
                EntryCount: raffle.Entries.Count,
                TotalTickets: totalTickets,
                WinnerCount: raffle.Winners.Count,
                OccurredAtUtc: occurredAtUtc),
            cancellationToken);
    }

    /// <summary>
    /// Derives a deterministic non-empty per-viewer <see cref="Guid"/> when no persisted canonical viewer profile exists.
    /// </summary>
    internal static Guid BuildDeterministicEntrantId(
        Guid workspaceId,
        string normalizedPlatform,
        string normalizedUserId)
    {
        string input = $"raffle-entrant:{workspaceId:N}:{normalizedPlatform}:{normalizedUserId}";
        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(input));
        return new Guid(hash.AsSpan(0, 16));
    }

    /// <summary>
    /// Loads a raffle by identifier or throws <see cref="InvalidOperationException"/> when missing.
    /// </summary>
    private static async ValueTask<WorkspaceRaffle> RequireRaffleAsync(
        IRaffleStore store,
        Guid workspaceId,
        Guid raffleId,
        bool includeDetails,
        CancellationToken cancellationToken) =>
        await store.GetByIdAsync(workspaceId, raffleId, includeDetails, cancellationToken).ConfigureAwait(false)
        ?? throw new InvalidOperationException($"Raffle '{raffleId}' was not found in workspace '{workspaceId}'.");

    /// <summary>
    /// Validates incoming draft configuration values.
    /// </summary>
    private static void ValidateDraftInputs(RaffleDraft draft)
    {
        if (draft.WorkspaceId == Guid.Empty)
        {
            throw new ArgumentException("WorkspaceId cannot be empty.", nameof(draft));
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(draft.Title);
        ArgumentOutOfRangeException.ThrowIfNegative(draft.EntryCostPoints);
        ArgumentOutOfRangeException.ThrowIfLessThan(draft.MaxEntriesPerViewer, 1);

        if (draft.MaxTotalTicketsPerViewer.HasValue)
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(draft.MaxTotalTicketsPerViewer.Value, 1);
        }

        ArgumentOutOfRangeException.ThrowIfNegative(draft.RepeatWinnerCooldownHours);
        ArgumentOutOfRangeException.ThrowIfNegative(draft.RepeatWinnerCooldownRaffles);
        ArgumentOutOfRangeException.ThrowIfNegative(draft.WinnerClaimTimeoutSeconds);

        if (draft.AutoCloseDurationSeconds.HasValue)
        {
            ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(draft.AutoCloseDurationSeconds.Value, 0);
        }

        if (draft.WarningBeforeCloseSeconds.HasValue)
        {
            ArgumentOutOfRangeException.ThrowIfNegative(draft.WarningBeforeCloseSeconds.Value);
        }
    }

    /// <summary>
    /// Normalizes an optional chat keyword to trimmed text limited to <see cref="MaxKeywordLength"/> characters.
    /// </summary>
    private static string? NormalizeKeyword(string? rawKeyword) =>
        string.IsNullOrWhiteSpace(rawKeyword)
            ? null
            : TrimWithLimit(rawKeyword, MaxKeywordLength);

    /// <summary>
    /// Builds a case-insensitive hash set of trimmed non-empty strings from an optional collection.
    /// </summary>
    private static HashSet<string> BuildNormalizedSet(IEnumerable<string>? values)
    {
        HashSet<string> set = new(StringComparer.OrdinalIgnoreCase);
        if (values is null)
        {
            return set;
        }

        foreach (string value in values)
        {
            if (!string.IsNullOrWhiteSpace(value))
            {
                _ = set.Add(value.Trim());
            }
        }

        return set;
    }

    /// <summary>
    /// Trims a string and enforces a maximum character length.
    /// </summary>
    private static string TrimWithLimit(string value, int maxLength)
    {
        string trimmed = value.Trim();
        return trimmed.Length <= maxLength ? trimmed : trimmed[..maxLength];
    }

    /// <summary>
    /// Gets or creates the workspace-scoped semaphore serializing raffle mutations.
    /// </summary>
    private SemaphoreSlim GetWorkspaceLock(Guid workspaceId) =>
        this._workspaceLocks.GetOrAdd(workspaceId, static _ => new SemaphoreSlim(1, 1));

    /// <summary>
    /// Returns the configured <see cref="IRaffleStore"/> or throws <see cref="InvalidOperationException"/> when unconfigured.
    /// </summary>
    private IRaffleStore RequireStore() =>
        this._raffleStore ?? throw new InvalidOperationException("IRaffleStore is required for raffle operations.");
}

