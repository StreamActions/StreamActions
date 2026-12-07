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

namespace StreamActions.Core.Queues;

/// <summary>
/// Default implementation of <see cref="IViewerQueueService"/> coordinating queue CRUD, lifecycle state transitions,
/// Lock/Unlock countdown pauses, eligibility evaluation, point charges/refunds, FIFO picking, and <see cref="IEventBus"/> notifications.
/// </summary>
/// <remarks>
/// <para>
/// Initializes a new instance of the <see cref="ViewerQueueService"/> class.
/// </para>
/// </remarks>
/// <param name="queueStore">Optional viewer queue persistence store.</param>
/// <param name="engagementSettingsStore">Optional engagement settings store for <see cref="WorkspaceEngagementSettings.MaxActiveQueues"/>.</param>
/// <param name="eligibilityEvaluator">Optional eligibility evaluator for viewer join checks.</param>
/// <param name="profileStore">Optional viewer profile store for atomic point charges and refunds.</param>
/// <param name="identityService">Optional viewer identity service for canonical profile resolution.</param>
/// <param name="eventBus">Optional event bus for publishing <see cref="ViewerQueueUpdatedEvent"/>.</param>
/// <param name="timeProvider">Optional time provider; defaults to <see cref="TimeProvider.System"/>.</param>
[method: ActivatorUtilitiesConstructor]
public sealed class ViewerQueueService(
    IViewerQueueStore? queueStore = null,
    IEngagementSettingsStore? engagementSettingsStore = null,
    IEngagementEligibilityEvaluator? eligibilityEvaluator = null,
    IViewerProfileStore? profileStore = null,
    IViewerIdentityService? identityService = null,
    IEventBus? eventBus = null,
    TimeProvider? timeProvider = null) : IViewerQueueService
{
    /// <summary>
    /// Optional queue persistence store.
    /// </summary>
    private readonly IViewerQueueStore? _queueStore = queueStore;

    /// <summary>
    /// Optional engagement settings store.
    /// </summary>
    private readonly IEngagementSettingsStore? _engagementSettingsStore = engagementSettingsStore;

    /// <summary>
    /// Optional viewer eligibility evaluator.
    /// </summary>
    private readonly IEngagementEligibilityEvaluator? _eligibilityEvaluator = eligibilityEvaluator;

    /// <summary>
    /// Optional viewer profile store for point deductions and refunds.
    /// </summary>
    private readonly IViewerProfileStore? _profileStore = profileStore;

    /// <summary>
    /// Optional viewer identity service for canonical profile resolution.
    /// </summary>
    private readonly IViewerIdentityService? _identityService = identityService;

    /// <summary>
    /// Optional event bus for queue mutation events.
    /// </summary>
    private readonly IEventBus? _eventBus = eventBus;

    /// <summary>
    /// Time provider supplying UTC timestamps.
    /// </summary>
    private readonly TimeProvider _timeProvider = timeProvider ?? TimeProvider.System;

    /// <summary>
    /// Per-workspace semaphores serializing queue lifecycle and entry mutations.
    /// </summary>
    private readonly ConcurrentDictionary<Guid, SemaphoreSlim> _workspaceLocks = new();

    /// <inheritdoc/>
    public ValueTask<WorkspaceViewerQueue?> GetByIdAsync(
        Guid workspaceId,
        Guid queueId,
        bool includeEntries = true,
        CancellationToken cancellationToken = default) =>
        this.RequireStore().GetByIdAsync(workspaceId, queueId, includeEntries, cancellationToken);

    /// <inheritdoc/>
    public ValueTask<WorkspaceViewerQueue?> GetBySlugAsync(
        Guid workspaceId,
        string slug,
        bool includeEntries = true,
        CancellationToken cancellationToken = default)
    {
        string normalizedSlug = EngagementSlugHelper.NormalizeSlug(slug, "queue");
        return this.RequireStore().GetBySlugAsync(workspaceId, normalizedSlug, includeEntries, cancellationToken);
    }

    /// <inheritdoc/>
    public ValueTask<WorkspaceViewerQueue?> GetPrimaryActiveAsync(
        Guid workspaceId,
        bool includeEntries = true,
        CancellationToken cancellationToken = default) =>
        this.RequireStore().GetPrimaryActiveAsync(workspaceId, includeEntries, cancellationToken);

    /// <inheritdoc/>
    public ValueTask<IReadOnlyList<WorkspaceViewerQueue>> ListByWorkspaceAsync(
        Guid workspaceId,
        bool includeClosed = true,
        bool includeEntries = true,
        CancellationToken cancellationToken = default) =>
        this.RequireStore().ListByWorkspaceAsync(workspaceId, includeClosed, includeEntries, cancellationToken);

    /// <inheritdoc/>
    public async ValueTask<WorkspaceViewerQueue> CreateDraftAsync(
        ViewerQueueDraft draft,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(draft);
        ValidateDraftInputs(draft);

        IViewerQueueStore store = this.RequireStore();
        SemaphoreSlim gate = this.GetWorkspaceLock(draft.WorkspaceId);
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            IReadOnlyList<string> existingSlugs = await store
                .GetExistingSlugsAsync(draft.WorkspaceId, cancellationToken)
                .ConfigureAwait(false);

            string slugSource = string.IsNullOrWhiteSpace(draft.Slug) ? draft.Title : draft.Slug;
            string uniqueSlug = EngagementSlugHelper.BuildUniqueSlug(slugSource, existingSlugs, "queue");
            DateTimeOffset now = this._timeProvider.GetUtcNow();

            string? trimmedGame = TrimOrNull(draft.BoundGameCategory);
            WorkspaceViewerQueue entity = new()
            {
                Id = Guid.CreateVersion7(),
                WorkspaceId = draft.WorkspaceId,
                Title = draft.Title.Trim(),
                Slug = uniqueSlug,
                IsPrimary = false,
                Status = EngagementInstanceStatus.Draft,
                EligibilityRulesJson = (draft.EligibilityRules ?? new EngagementEligibilityRules()).ToJson(),
                MaxSize = draft.MaxSize,
                EntryCostPoints = draft.EntryCostPoints,
                RefundOnLeave = draft.RefundOnLeave,
                RefundOnCancel = draft.RefundOnCancel,
                BoundGameCategory = trimmedGame,
                NormalizedBoundGameCategory = NormalizeCategory(trimmedGame),
                BoundPlatformCategoryId = TrimOrNull(draft.BoundPlatformCategoryId),
                AutoActivateOnCategoryMatch = draft.AutoActivateOnCategoryMatch,
                PromoteToPrimaryOnAutoActivate = draft.PromoteToPrimaryOnAutoActivate,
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

            WorkspaceViewerQueue persisted = await store.UpsertQueueAsync(entity, cancellationToken).ConfigureAwait(false);
            await this.PublishEventAsync(persisted, "Created", now, cancellationToken).ConfigureAwait(false);
            return persisted;
        }
        finally
        {
            _ = gate.Release();
        }
    }

    /// <inheritdoc/>
    public async ValueTask<WorkspaceViewerQueue> UpdateAsync(
        Guid workspaceId,
        Guid queueId,
        ViewerQueueDraft update,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(update);
        ValidateDraftInputs(update);

        IViewerQueueStore store = this.RequireStore();
        SemaphoreSlim gate = this.GetWorkspaceLock(workspaceId);
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            WorkspaceViewerQueue existing = await RequireQueueAsync(store, workspaceId, queueId, includeEntries: false, cancellationToken).ConfigureAwait(false);
            if (existing.Status == EngagementInstanceStatus.Closed)
            {
                throw new InvalidOperationException("Cannot update a closed viewer queue.");
            }

            IReadOnlyList<string> existingSlugs = await store
                .GetExistingSlugsAsync(workspaceId, cancellationToken)
                .ConfigureAwait(false);
            List<string> otherSlugs = [.. existingSlugs.Where(s => !string.Equals(s, existing.Slug, StringComparison.OrdinalIgnoreCase))];

            string slugSource = string.IsNullOrWhiteSpace(update.Slug) ? update.Title : update.Slug;
            string uniqueSlug = EngagementSlugHelper.BuildUniqueSlug(slugSource, otherSlugs, "queue");
            DateTimeOffset now = this._timeProvider.GetUtcNow();
            string? trimmedGame = TrimOrNull(update.BoundGameCategory);

            existing.Title = update.Title.Trim();
            existing.Slug = uniqueSlug;
            existing.EligibilityRulesJson = (update.EligibilityRules ?? new EngagementEligibilityRules()).ToJson();
            existing.MaxSize = update.MaxSize;
            existing.EntryCostPoints = update.EntryCostPoints;
            existing.RefundOnLeave = update.RefundOnLeave;
            existing.RefundOnCancel = update.RefundOnCancel;
            existing.BoundGameCategory = trimmedGame;
            existing.NormalizedBoundGameCategory = NormalizeCategory(trimmedGame);
            existing.BoundPlatformCategoryId = TrimOrNull(update.BoundPlatformCategoryId);
            existing.AutoActivateOnCategoryMatch = update.AutoActivateOnCategoryMatch;
            existing.PromoteToPrimaryOnAutoActivate = update.PromoteToPrimaryOnAutoActivate;
            existing.AutoCloseDurationSeconds = update.AutoCloseDurationSeconds;
            existing.WarningBeforeCloseSeconds = update.WarningBeforeCloseSeconds;
            existing.AnnounceOnAutoClose = update.AnnounceOnAutoClose;
            existing.UpdatedAtUtc = now;

            WorkspaceViewerQueue persisted = await store.UpsertQueueAsync(existing, cancellationToken).ConfigureAwait(false);
            await this.PublishEventAsync(persisted, "Updated", now, cancellationToken).ConfigureAwait(false);
            return persisted;
        }
        finally
        {
            _ = gate.Release();
        }
    }

    /// <inheritdoc/>
    public async ValueTask<WorkspaceViewerQueue> OpenAsync(
        Guid workspaceId,
        Guid queueId,
        bool? setAsPrimary = null,
        CancellationToken cancellationToken = default)
    {
        IViewerQueueStore store = this.RequireStore();
        SemaphoreSlim gate = this.GetWorkspaceLock(workspaceId);
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            WorkspaceViewerQueue queue = await RequireQueueAsync(store, workspaceId, queueId, includeEntries: true, cancellationToken).ConfigureAwait(false);
            EngagementLifecycleHelper.EnsureCanTransition(queue.Status, EngagementInstanceStatus.Open);

            DateTimeOffset now = this._timeProvider.GetUtcNow();

            if (queue.Status == EngagementInstanceStatus.Draft)
            {
                int maxActive = await this.GetMaxActiveQueuesAsync(workspaceId, cancellationToken).ConfigureAwait(false);
                int currentActive = await store.CountActiveAsync(workspaceId, cancellationToken).ConfigureAwait(false);
                if (currentActive >= maxActive)
                {
                    throw new InvalidOperationException(
                        $"Workspace has reached the maximum of {maxActive} active viewer queues.");
                }

                if (queue.AutoCloseDurationSeconds is > 0)
                {
                    queue.ClosesAtUtc = now.AddSeconds(queue.AutoCloseDurationSeconds.Value);
                    queue.PausedRemainingSeconds = null;
                    queue.CloseWarningSentAtUtc = null;
                }
            }
            else if (queue.Status == EngagementInstanceStatus.Locked)
            {
                EngagementTimerPauseState resumed = EngagementLifecycleHelper.ResumeOnUnlock(queue.PausedRemainingSeconds, now);
                queue.ClosesAtUtc = resumed.ClosesAtUtc;
                queue.PausedRemainingSeconds = resumed.PausedRemainingSeconds;
            }

            if (setAsPrimary == true)
            {
                queue.IsPrimary = true;
            }
            else if (setAsPrimary is null)
            {
                WorkspaceViewerQueue? currentPrimary = await store.GetPrimaryActiveAsync(workspaceId, includeEntries: false, cancellationToken).ConfigureAwait(false);
                if (currentPrimary is null || currentPrimary.Id == queue.Id)
                {
                    queue.IsPrimary = true;
                }
            }

            queue.Status = EngagementInstanceStatus.Open;
            queue.UpdatedAtUtc = now;

            WorkspaceViewerQueue persisted = await store.UpsertQueueAsync(queue, cancellationToken).ConfigureAwait(false);
            await this.PublishEventAsync(persisted, "Opened", now, cancellationToken).ConfigureAwait(false);
            return persisted;
        }
        finally
        {
            _ = gate.Release();
        }
    }

    /// <inheritdoc/>
    public async ValueTask<WorkspaceViewerQueue> LockAsync(
        Guid workspaceId,
        Guid queueId,
        CancellationToken cancellationToken = default)
    {
        IViewerQueueStore store = this.RequireStore();
        SemaphoreSlim gate = this.GetWorkspaceLock(workspaceId);
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            WorkspaceViewerQueue queue = await RequireQueueAsync(store, workspaceId, queueId, includeEntries: true, cancellationToken).ConfigureAwait(false);
            EngagementLifecycleHelper.EnsureCanTransition(queue.Status, EngagementInstanceStatus.Locked);

            DateTimeOffset now = this._timeProvider.GetUtcNow();
            EngagementTimerPauseState pauseState = EngagementLifecycleHelper.PauseOnLock(queue.ClosesAtUtc, now);

            queue.Status = EngagementInstanceStatus.Locked;
            queue.ClosesAtUtc = pauseState.ClosesAtUtc;
            queue.PausedRemainingSeconds = pauseState.PausedRemainingSeconds;
            queue.UpdatedAtUtc = now;

            WorkspaceViewerQueue persisted = await store.UpsertQueueAsync(queue, cancellationToken).ConfigureAwait(false);
            await this.PublishEventAsync(persisted, "Locked", now, cancellationToken).ConfigureAwait(false);
            return persisted;
        }
        finally
        {
            _ = gate.Release();
        }
    }

    /// <inheritdoc/>
    public async ValueTask<WorkspaceViewerQueue> UnlockAsync(
        Guid workspaceId,
        Guid queueId,
        CancellationToken cancellationToken = default)
    {
        IViewerQueueStore store = this.RequireStore();
        SemaphoreSlim gate = this.GetWorkspaceLock(workspaceId);
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            WorkspaceViewerQueue queue = await RequireQueueAsync(store, workspaceId, queueId, includeEntries: true, cancellationToken).ConfigureAwait(false);
            if (queue.Status != EngagementInstanceStatus.Locked)
            {
                throw new InvalidOperationException($"Cannot unlock queue in status {queue.Status}; queue must be Locked.");
            }

            EngagementLifecycleHelper.EnsureCanTransition(queue.Status, EngagementInstanceStatus.Open);

            DateTimeOffset now = this._timeProvider.GetUtcNow();
            EngagementTimerPauseState resumeState = EngagementLifecycleHelper.ResumeOnUnlock(queue.PausedRemainingSeconds, now);

            queue.Status = EngagementInstanceStatus.Open;
            queue.ClosesAtUtc = resumeState.ClosesAtUtc;
            queue.PausedRemainingSeconds = resumeState.PausedRemainingSeconds;
            queue.UpdatedAtUtc = now;

            WorkspaceViewerQueue persisted = await store.UpsertQueueAsync(queue, cancellationToken).ConfigureAwait(false);
            await this.PublishEventAsync(persisted, "Unlocked", now, cancellationToken).ConfigureAwait(false);
            return persisted;
        }
        finally
        {
            _ = gate.Release();
        }
    }

    /// <inheritdoc/>
    public async ValueTask<WorkspaceViewerQueue> CloseAsync(
        Guid workspaceId,
        Guid queueId,
        bool? refundWaiting = null,
        CancellationToken cancellationToken = default)
    {
        IViewerQueueStore store = this.RequireStore();
        SemaphoreSlim gate = this.GetWorkspaceLock(workspaceId);
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            WorkspaceViewerQueue queue = await RequireQueueAsync(store, workspaceId, queueId, includeEntries: true, cancellationToken).ConfigureAwait(false);
            EngagementLifecycleHelper.EnsureCanTransition(queue.Status, EngagementInstanceStatus.Closed);

            DateTimeOffset now = this._timeProvider.GetUtcNow();
            bool shouldRefund = refundWaiting ?? queue.RefundOnCancel;

            _ = await this.CancelWaitingEntriesInternalAsync(
                store,
                queue,
                shouldRefund,
                now,
                cancellationToken).ConfigureAwait(false);

            queue.Status = EngagementInstanceStatus.Closed;
            queue.IsPrimary = false;
            queue.ClosesAtUtc = null;
            queue.PausedRemainingSeconds = null;
            queue.ClosedAtUtc = now;
            queue.UpdatedAtUtc = now;

            WorkspaceViewerQueue persisted = await store.UpsertQueueAsync(queue, cancellationToken).ConfigureAwait(false);
            await this.PublishEventAsync(persisted, "Closed", now, cancellationToken).ConfigureAwait(false);
            return persisted;
        }
        finally
        {
            _ = gate.Release();
        }
    }

    /// <inheritdoc/>
    public async ValueTask<WorkspaceViewerQueue> SetPrimaryAsync(
        Guid workspaceId,
        Guid queueId,
        CancellationToken cancellationToken = default)
    {
        IViewerQueueStore store = this.RequireStore();
        SemaphoreSlim gate = this.GetWorkspaceLock(workspaceId);
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            WorkspaceViewerQueue queue = await RequireQueueAsync(store, workspaceId, queueId, includeEntries: false, cancellationToken).ConfigureAwait(false);
            if (queue.Status is not (EngagementInstanceStatus.Open or EngagementInstanceStatus.Locked))
            {
                throw new InvalidOperationException("Only Open or Locked queues can be promoted to primary.");
            }

            DateTimeOffset now = this._timeProvider.GetUtcNow();
            WorkspaceViewerQueue? updated = await store.SetPrimaryAsync(workspaceId, queueId, now, cancellationToken).ConfigureAwait(false)
                ?? throw new InvalidOperationException($"Viewer queue '{queueId}' was not found.");

            await this.PublishEventAsync(updated, "PrimaryChanged", now, cancellationToken).ConfigureAwait(false);
            return updated;
        }
        finally
        {
            _ = gate.Release();
        }
    }

    /// <inheritdoc/>
    public async ValueTask<ViewerQueueDraft> BuildCloneDraftAsync(
        Guid workspaceId,
        Guid sourceQueueId,
        CancellationToken cancellationToken = default)
    {
        IViewerQueueStore store = this.RequireStore();
        WorkspaceViewerQueue source = await RequireQueueAsync(store, workspaceId, sourceQueueId, includeEntries: false, cancellationToken).ConfigureAwait(false);
        IReadOnlyList<string> existingSlugs = await store.GetExistingSlugsAsync(workspaceId, cancellationToken).ConfigureAwait(false);

        string cloneTitle = EngagementSlugHelper.BuildCloneTitle(source.Title, "Queue");
        string cloneSlug = EngagementSlugHelper.BuildCloneSlug(source.Slug, existingSlugs, "queue");
        EngagementEligibilityRules copiedRules = EngagementEligibilityRules.FromJsonOrDefault(source.EligibilityRulesJson);

        return new ViewerQueueDraft(
            WorkspaceId: workspaceId,
            Title: cloneTitle,
            Slug: cloneSlug,
            IsPrimary: false,
            Status: EngagementInstanceStatus.Draft,
            EligibilityRules: copiedRules,
            MaxSize: source.MaxSize,
            EntryCostPoints: source.EntryCostPoints,
            RefundOnLeave: source.RefundOnLeave,
            RefundOnCancel: source.RefundOnCancel,
            BoundGameCategory: source.BoundGameCategory,
            BoundPlatformCategoryId: source.BoundPlatformCategoryId,
            AutoActivateOnCategoryMatch: source.AutoActivateOnCategoryMatch,
            PromoteToPrimaryOnAutoActivate: source.PromoteToPrimaryOnAutoActivate,
            AutoCloseDurationSeconds: source.AutoCloseDurationSeconds,
            WarningBeforeCloseSeconds: source.WarningBeforeCloseSeconds,
            AnnounceOnAutoClose: source.AnnounceOnAutoClose,
            ClosesAtUtc: null,
            PausedRemainingSeconds: null,
            CloseWarningSentAtUtc: null,
            Entries: []);
    }

    /// <inheritdoc/>
    [SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase", Justification = "StreamActions normalizes platform and user identifiers to lowercase invariant.")]
    public async ValueTask<ViewerQueueJoinResult> JoinAsync(
        ViewerQueueJoinRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.PlatformId);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.PlatformUserId);

        IViewerQueueStore store = this.RequireStore();
        string normalizedPlatform = request.PlatformId.Trim().ToLowerInvariant();
        string normalizedUserId = request.PlatformUserId.Trim().ToLowerInvariant();

        SemaphoreSlim gate = this.GetWorkspaceLock(request.WorkspaceId);
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            WorkspaceViewerQueue? queue = await store
                .GetByIdAsync(request.WorkspaceId, request.QueueId, includeEntries: true, cancellationToken)
                .ConfigureAwait(false);

            if (queue is null)
            {
                return new ViewerQueueJoinResult(Succeeded: false, FailureReason: "queue_not_found");
            }

            if (queue.Status != EngagementInstanceStatus.Open)
            {
                return new ViewerQueueJoinResult(Succeeded: false, FailureReason: "queue_not_open", Queue: queue);
            }

            EngagementEligibilityRules rules = EngagementEligibilityRules.FromJsonOrDefault(queue.EligibilityRulesJson);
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
                        Rules: rules,
                        IsNonChatChannel: request.IsNonChatChannel,
                        ViewerProfileId: canonicalProfileId,
                        EntryCostPoints: queue.EntryCostPoints,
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
                    return new ViewerQueueJoinResult(
                        Succeeded: false,
                        FailureReason: eligibility.FailureReason ?? "eligibility_not_met",
                        Queue: queue);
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

            List<WorkspaceViewerQueueEntry> waitingEntries = [.. queue.Entries
                .Where(static e => e.Status == ViewerQueueEntryStatus.Waiting)
                .OrderBy(static e => e.Position)];

            bool duplicate = waitingEntries.Any(entry =>
                (canonicalProfileId.HasValue && entry.ViewerProfileId == canonicalProfileId.Value)
                || (string.Equals(entry.PlatformId, normalizedPlatform, StringComparison.OrdinalIgnoreCase)
                    && string.Equals(entry.PlatformUserId, normalizedUserId, StringComparison.OrdinalIgnoreCase)));

            if (duplicate)
            {
                return new ViewerQueueJoinResult(Succeeded: false, FailureReason: "already_in_queue", Queue: queue);
            }

            if (queue.MaxSize is > 0 && waitingEntries.Count >= queue.MaxSize.Value)
            {
                return new ViewerQueueJoinResult(Succeeded: false, FailureReason: "queue_full", Queue: queue);
            }

            long pointsPaid = 0L;
            if (queue.EntryCostPoints > 0L)
            {
                if (this._profileStore is null)
                {
                    return new ViewerQueueJoinResult(Succeeded: false, FailureReason: "loyalty_unavailable", Queue: queue);
                }

                bool spent = await this._profileStore
                    .TrySpendPointsAsync(request.WorkspaceId, normalizedPlatform, normalizedUserId, queue.EntryCostPoints, cancellationToken)
                    .ConfigureAwait(false);

                if (!spent)
                {
                    return new ViewerQueueJoinResult(Succeeded: false, FailureReason: "insufficient_points", Queue: queue);
                }

                pointsPaid = queue.EntryCostPoints;
            }

            DateTimeOffset now = this._timeProvider.GetUtcNow();
            int nextPosition = queue.Entries.Count == 0
                ? 1
                : queue.Entries.Max(static e => e.Position) + 1;

            WorkspaceViewerQueueEntry createdEntry = new()
            {
                Id = Guid.CreateVersion7(),
                WorkspaceId = request.WorkspaceId,
                QueueId = queue.Id,
                ViewerProfileId = canonicalProfileId,
                PlatformId = normalizedPlatform,
                PlatformUserId = normalizedUserId,
                DisplayName = string.IsNullOrWhiteSpace(request.DisplayName) ? normalizedUserId : request.DisplayName.Trim(),
                Note = TrimOrNull(request.Note),
                Status = ViewerQueueEntryStatus.Waiting,
                Position = nextPosition,
                PointsPaid = pointsPaid,
                PointsRefunded = false,
                JoinedAtUtc = now,
                PickedAtUtc = null,
                UpdatedAtUtc = now,
            };

            WorkspaceViewerQueueEntry persistedEntry;
            try
            {
                persistedEntry = await store.AddEntryAsync(createdEntry, cancellationToken).ConfigureAwait(false);
            }
            catch
            {
                if (pointsPaid > 0L && this._profileStore is not null)
                {
                    _ = await this._profileStore
                        .AdjustPointsAsync(request.WorkspaceId, normalizedPlatform, normalizedUserId, pointsPaid, CancellationToken.None)
                        .ConfigureAwait(false);
                }

                throw;
            }

            WorkspaceViewerQueue updatedQueue = await store
                .GetByIdAsync(request.WorkspaceId, queue.Id, includeEntries: true, cancellationToken)
                .ConfigureAwait(false) ?? queue;

            await this.PublishEventAsync(updatedQueue, "Joined", now, cancellationToken).ConfigureAwait(false);
            return new ViewerQueueJoinResult(
                Succeeded: true,
                Entry: persistedEntry,
                Queue: updatedQueue);
        }
        finally
        {
            _ = gate.Release();
        }
    }

    /// <inheritdoc/>
    [SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase", Justification = "StreamActions normalizes platform and user identifiers to lowercase invariant.")]
    public async ValueTask<ViewerQueueLeaveResult> LeaveAsync(
        Guid workspaceId,
        Guid queueId,
        string platformId,
        string platformUserId,
        Guid? viewerProfileId = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(platformId);
        ArgumentException.ThrowIfNullOrWhiteSpace(platformUserId);

        IViewerQueueStore store = this.RequireStore();
        string normalizedPlatform = platformId.Trim().ToLowerInvariant();
        string normalizedUserId = platformUserId.Trim().ToLowerInvariant();

        SemaphoreSlim gate = this.GetWorkspaceLock(workspaceId);
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            WorkspaceViewerQueue? queue = await store
                .GetByIdAsync(workspaceId, queueId, includeEntries: true, cancellationToken)
                .ConfigureAwait(false);

            if (queue is null)
            {
                return new ViewerQueueLeaveResult(Succeeded: false, FailureReason: "queue_not_found");
            }

            Guid? resolvedProfileId = viewerProfileId is Guid explicitId && explicitId != Guid.Empty
                ? explicitId
                : await this.ResolveCanonicalProfileIdAsync(workspaceId, normalizedPlatform, normalizedUserId, cancellationToken).ConfigureAwait(false);

            WorkspaceViewerQueueEntry? waitingEntry = queue.Entries
                .Where(static e => e.Status == ViewerQueueEntryStatus.Waiting)
                .OrderBy(static e => e.Position)
                .FirstOrDefault(e =>
                    (resolvedProfileId.HasValue && e.ViewerProfileId == resolvedProfileId.Value)
                    || (string.Equals(e.PlatformId, normalizedPlatform, StringComparison.OrdinalIgnoreCase)
                        && string.Equals(e.PlatformUserId, normalizedUserId, StringComparison.OrdinalIgnoreCase)));

            if (waitingEntry is null)
            {
                return new ViewerQueueLeaveResult(Succeeded: false, FailureReason: "not_in_queue");
            }

            DateTimeOffset now = this._timeProvider.GetUtcNow();
            bool refunded = false;
            long refundedAmount = 0L;

            if (queue.RefundOnLeave && waitingEntry.PointsPaid > 0L && !waitingEntry.PointsRefunded && this._profileStore is not null)
            {
                _ = await this._profileStore
                    .AdjustPointsAsync(workspaceId, waitingEntry.PlatformId, waitingEntry.PlatformUserId, waitingEntry.PointsPaid, cancellationToken)
                    .ConfigureAwait(false);
                waitingEntry.PointsRefunded = true;
                refunded = true;
                refundedAmount = waitingEntry.PointsPaid;
            }

            waitingEntry.Status = ViewerQueueEntryStatus.Left;
            waitingEntry.UpdatedAtUtc = now;

            WorkspaceViewerQueueEntry persistedEntry = await store.UpdateEntryAsync(waitingEntry, cancellationToken).ConfigureAwait(false);
            await this.PublishEventAsync(queue, "Left", now, cancellationToken).ConfigureAwait(false);

            return new ViewerQueueLeaveResult(
                Succeeded: true,
                Entry: persistedEntry,
                PointsRefunded: refunded,
                RefundedAmount: refundedAmount);
        }
        finally
        {
            _ = gate.Release();
        }
    }

    /// <inheritdoc/>
    public async ValueTask<ViewerQueuePickResult> PickNextAsync(
        Guid workspaceId,
        Guid queueId,
        int count = 1,
        CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(count, 1);

        IViewerQueueStore store = this.RequireStore();
        SemaphoreSlim gate = this.GetWorkspaceLock(workspaceId);
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            WorkspaceViewerQueue? queue = await store
                .GetByIdAsync(workspaceId, queueId, includeEntries: true, cancellationToken)
                .ConfigureAwait(false);

            if (queue is null)
            {
                return new ViewerQueuePickResult(Succeeded: false, FailureReason: "queue_not_found");
            }

            if (queue.Status is not (EngagementInstanceStatus.Open or EngagementInstanceStatus.Locked))
            {
                return new ViewerQueuePickResult(Succeeded: false, FailureReason: "queue_not_pickable", Queue: queue);
            }

            DateTimeOffset now = this._timeProvider.GetUtcNow();
            List<WorkspaceViewerQueueEntry> toPick = [.. queue.Entries
                .Where(static e => e.Status == ViewerQueueEntryStatus.Waiting)
                .OrderBy(static e => e.Position)
                .ThenBy(static e => e.JoinedAtUtc)
                .Take(count)];

            if (toPick.Count == 0)
            {
                return new ViewerQueuePickResult(Succeeded: true, PickedEntries: [], Queue: queue);
            }

            foreach (WorkspaceViewerQueueEntry entry in toPick)
            {
                entry.Status = ViewerQueueEntryStatus.Picked;
                entry.PickedAtUtc = now;
                entry.UpdatedAtUtc = now;
            }

            await store.UpdateEntriesAsync(toPick, cancellationToken).ConfigureAwait(false);
            WorkspaceViewerQueue refreshed = await store
                .GetByIdAsync(workspaceId, queue.Id, includeEntries: true, cancellationToken)
                .ConfigureAwait(false) ?? queue;

            await this.PublishEventAsync(refreshed, "Picked", now, cancellationToken).ConfigureAwait(false);
            return new ViewerQueuePickResult(Succeeded: true, PickedEntries: toPick.AsReadOnly(), Queue: refreshed);
        }
        finally
        {
            _ = gate.Release();
        }
    }

    /// <inheritdoc/>
    public async ValueTask<ViewerQueueClearResult> ClearAsync(
        Guid workspaceId,
        Guid queueId,
        bool? refundWaiting = null,
        CancellationToken cancellationToken = default)
    {
        IViewerQueueStore store = this.RequireStore();
        SemaphoreSlim gate = this.GetWorkspaceLock(workspaceId);
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            WorkspaceViewerQueue? queue = await store
                .GetByIdAsync(workspaceId, queueId, includeEntries: true, cancellationToken)
                .ConfigureAwait(false);

            if (queue is null)
            {
                return new ViewerQueueClearResult(Succeeded: false);
            }

            DateTimeOffset now = this._timeProvider.GetUtcNow();
            bool shouldRefund = refundWaiting ?? queue.RefundOnCancel;

            (int canceledCount, int refundedCount, long totalPointsRefunded) = await this.CancelWaitingEntriesInternalAsync(
                store,
                queue,
                shouldRefund,
                now,
                cancellationToken).ConfigureAwait(false);

            WorkspaceViewerQueue refreshed = await store
                .GetByIdAsync(workspaceId, queue.Id, includeEntries: true, cancellationToken)
                .ConfigureAwait(false) ?? queue;

            await this.PublishEventAsync(refreshed, "Cleared", now, cancellationToken).ConfigureAwait(false);
            return new ViewerQueueClearResult(
                Succeeded: true,
                CanceledCount: canceledCount,
                RefundedCount: refundedCount,
                TotalPointsRefunded: totalPointsRefunded,
                Queue: refreshed);
        }
        finally
        {
            _ = gate.Release();
        }
    }

    /// <summary>
    /// Cancels all <see cref="ViewerQueueEntryStatus.Waiting"/> entries on <paramref name="queue"/>,
    /// refunding points when <paramref name="shouldRefund"/> is <see langword="true"/> without touching <see cref="ViewerQueueEntryStatus.Picked"/> entries.
    /// </summary>
    /// <param name="store">The queue persistence store.</param>
    /// <param name="queue">The target queue loaded with entries.</param>
    /// <param name="shouldRefund">Whether to refund unrefunded waiting entries.</param>
    /// <param name="utcNow">The current UTC timestamp.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>Counts of canceled entries, refunded entries, and total points refunded.</returns>
    private async ValueTask<(int CanceledCount, int RefundedCount, long TotalPointsRefunded)> CancelWaitingEntriesInternalAsync(
        IViewerQueueStore store,
        WorkspaceViewerQueue queue,
        bool shouldRefund,
        DateTimeOffset utcNow,
        CancellationToken cancellationToken)
    {
        List<WorkspaceViewerQueueEntry> waiting = [.. queue.Entries
            .Where(static e => e.Status == ViewerQueueEntryStatus.Waiting)];

        if (waiting.Count == 0)
        {
            return (0, 0, 0L);
        }

        int refundedCount = 0;
        long totalPointsRefunded = 0L;

        foreach (WorkspaceViewerQueueEntry entry in waiting)
        {
            if (shouldRefund && entry.PointsPaid > 0L && !entry.PointsRefunded && this._profileStore is not null)
            {
                _ = await this._profileStore
                    .AdjustPointsAsync(queue.WorkspaceId, entry.PlatformId, entry.PlatformUserId, entry.PointsPaid, cancellationToken)
                    .ConfigureAwait(false);
                entry.PointsRefunded = true;
                refundedCount++;
                totalPointsRefunded += entry.PointsPaid;
            }

            entry.Status = ViewerQueueEntryStatus.Canceled;
            entry.UpdatedAtUtc = utcNow;
        }

        await store.UpdateEntriesAsync(waiting, cancellationToken).ConfigureAwait(false);
        return (waiting.Count, refundedCount, totalPointsRefunded);
    }

    /// <summary>
    /// Resolves the canonical viewer profile identifier for <paramref name="platformId"/> and <paramref name="platformUserId"/> when available.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="platformId">The normalized platform identifier.</param>
    /// <param name="platformUserId">The normalized platform user identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The resolved canonical profile identifier, or <see langword="null"/>.</returns>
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
    /// Resolves the configured <see cref="WorkspaceEngagementSettings.MaxActiveQueues"/> limit for <paramref name="workspaceId"/>.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The maximum concurrent active queue count.</returns>
    private async ValueTask<int> GetMaxActiveQueuesAsync(
        Guid workspaceId,
        CancellationToken cancellationToken)
    {
        if (this._engagementSettingsStore is null)
        {
            return new WorkspaceEngagementSettings { WorkspaceId = workspaceId }.MaxActiveQueues;
        }

        WorkspaceEngagementSettings settings = await this._engagementSettingsStore
            .GetOrDefaultAsync(workspaceId, cancellationToken)
            .ConfigureAwait(false);

        return settings.MaxActiveQueues;
    }

    /// <summary>
    /// Loads a queue by identifier or throws <see cref="InvalidOperationException"/> when missing.
    /// </summary>
    /// <param name="store">The queue store.</param>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="queueId">The queue identifier.</param>
    /// <param name="includeEntries">Whether to load entries.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The loaded <see cref="WorkspaceViewerQueue"/>.</returns>
    private static async ValueTask<WorkspaceViewerQueue> RequireQueueAsync(
        IViewerQueueStore store,
        Guid workspaceId,
        Guid queueId,
        bool includeEntries,
        CancellationToken cancellationToken) =>
        await store.GetByIdAsync(workspaceId, queueId, includeEntries, cancellationToken).ConfigureAwait(false)
        ?? throw new InvalidOperationException($"Viewer queue '{queueId}' was not found in workspace '{workspaceId}'.");

    /// <summary>
    /// Publishes a <see cref="ViewerQueueUpdatedEvent"/> on <see cref="IEventBus"/> when configured.
    /// </summary>
    /// <param name="queue">The affected queue.</param>
    /// <param name="eventType">The change event type label.</param>
    /// <param name="occurredAtUtc">The UTC timestamp.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous publish operation.</returns>
    private ValueTask PublishEventAsync(
        WorkspaceViewerQueue queue,
        string eventType,
        DateTimeOffset occurredAtUtc,
        CancellationToken cancellationToken) =>
        this._eventBus is null
            ? ValueTask.CompletedTask
            : this._eventBus.PublishAsync(
                new ViewerQueueUpdatedEvent(
                    queue.WorkspaceId,
                    queue.Id,
                    eventType,
                    queue.Status,
                    occurredAtUtc),
                cancellationToken);

    /// <summary>
    /// Validates incoming draft configuration values.
    /// </summary>
    /// <param name="draft">The draft payload to validate.</param>
    private static void ValidateDraftInputs(ViewerQueueDraft draft)
    {
        if (draft.WorkspaceId == Guid.Empty)
        {
            throw new ArgumentException("WorkspaceId cannot be empty.", nameof(draft));
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(draft.Title);

        if (draft.MaxSize.HasValue)
        {
            ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(draft.MaxSize.Value, 0);
        }

        ArgumentOutOfRangeException.ThrowIfNegative(draft.EntryCostPoints);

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
    /// Trims an optional string and returns <see langword="null"/> when whitespace.
    /// </summary>
    /// <param name="value">The raw string value.</param>
    /// <returns>The trimmed string, or <see langword="null"/>.</returns>
    private static string? TrimOrNull(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    /// <summary>
    /// Normalizes a game/category display name for case-insensitive matching.
    /// </summary>
    /// <param name="category">The trimmed category name.</param>
    /// <returns>The lowercase invariant category name, or <see langword="null"/>.</returns>
    [SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase", Justification = "StreamActions normalizes category match keys to lowercase invariant.")]
    private static string? NormalizeCategory(string? category) =>
        string.IsNullOrWhiteSpace(category) ? null : category.Trim().ToLowerInvariant();

    /// <summary>
    /// Gets or creates the workspace-scoped semaphore serializing queue mutations.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <returns>The <see cref="SemaphoreSlim"/> protecting <paramref name="workspaceId"/>.</returns>
    private SemaphoreSlim GetWorkspaceLock(Guid workspaceId) =>
        this._workspaceLocks.GetOrAdd(workspaceId, static _ => new SemaphoreSlim(1, 1));

    /// <summary>
    /// Returns the configured <see cref="IViewerQueueStore"/> or throws <see cref="InvalidOperationException"/> when unconfigured.
    /// </summary>
    /// <returns>The non-null <see cref="IViewerQueueStore"/>.</returns>
    private IViewerQueueStore RequireStore() =>
        this._queueStore ?? throw new InvalidOperationException("IViewerQueueStore is required for viewer queue operations.");
}
