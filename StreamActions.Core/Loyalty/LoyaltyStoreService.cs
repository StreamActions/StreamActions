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
using StreamActions.Core.Commands;
using StreamActions.Core.Entities.Features;
using StreamActions.Core.Events;
using StreamActions.Core.Moderation;
using StreamActions.Core.Templates;
using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace StreamActions.Core.Loyalty;

/// <summary>
/// Default implementation of <see cref="ILoyaltyStoreService"/> coordinating loyalty store CRUD,
/// concurrency-safe per-item stock and cooldown enforcement, payload execution, moderation screening,
/// automatic point refunds on cancellation or failure, and idempotent manual refunds.
/// </summary>
public sealed partial class LoyaltyStoreService : ILoyaltyStoreService, IDisposable
{
    /// <summary>
    /// Action Block trigger identifier emitted when redeeming a loyalty store item bound to a task.
    /// </summary>
    public const string LoyaltyStoreRedeemTriggerId = "core.loyalty.store.redeem";

    /// <summary>
    /// Optional loyalty store repository.
    /// </summary>
    private readonly ILoyaltyStoreRepository? _storeRepository;

    /// <summary>
    /// Optional viewer profile store for point deductions, refunds, and balance lookups.
    /// </summary>
    private readonly IViewerProfileStore? _profileStore;

    /// <summary>
    /// Optional stream status provider used for live-only item checks and current category lookups.
    /// </summary>
    private readonly IStreamStatusProvider? _streamStatusProvider;

    /// <summary>
    /// Optional stream session tracker used to resolve active stream session identifiers for stock limits.
    /// </summary>
    private readonly IStreamSessionTracker? _streamSessionTracker;

    /// <summary>
    /// Cooldown tracker enforcing global and per-user store item cooldowns.
    /// </summary>
    private readonly CommandCooldownTracker _cooldownTracker;

    /// <summary>
    /// Tag registry used when evaluating template routines.
    /// </summary>
    private readonly ITagRegistry _tagRegistry;

    /// <summary>
    /// AST cache used for pre-compiling store item template routines.
    /// </summary>
    private readonly CommandAstCache _astCache;

    /// <summary>
    /// Indicates whether this instance owns <see cref="_astCache"/> and should dispose it.
    /// </summary>
    private readonly bool _ownsAstCache;

    /// <summary>
    /// Optional Action Block flow runner.
    /// </summary>
    private readonly IActionFlowRunner? _actionFlowRunner;

    /// <summary>
    /// Optional overlay alert dispatcher for soundboard, TTS, and media alerts.
    /// </summary>
    private readonly IOverlayAlertDispatcher? _overlayAlertDispatcher;

    /// <summary>
    /// Optional moderation service screening viewer-supplied alert/TTS text.
    /// </summary>
    private readonly IModerationService? _moderationService;

    /// <summary>
    /// Optional announcement queue service holding flagged viewer inputs for moderator review.
    /// </summary>
    private readonly IAnnouncementQueueService? _announcementQueueService;

    /// <summary>
    /// Optional countdown timer handler extending active stream timers.
    /// </summary>
    private readonly ILoyaltyStoreCountdownTimerHandler? _countdownTimerHandler;

    /// <summary>
    /// Optional counter persistence store passed to template routine evaluation.
    /// </summary>
    private readonly ICounterStore? _counterStore;

    /// <summary>
    /// Optional workspace key-value store passed to template routine evaluation.
    /// </summary>
    private readonly IWorkspaceKeyValueStore? _keyValueStore;

    /// <summary>
    /// Optional loyalty rank provider passed to template routine evaluation.
    /// </summary>
    private readonly ILoyaltyRankProvider? _loyaltyRankProvider;

    /// <summary>
    /// Optional loyalty settings provider passed to template routine evaluation.
    /// </summary>
    private readonly ILoyaltySettingsProvider? _loyaltySettingsProvider;

    /// <summary>
    /// Optional localizer passed to template routine evaluation.
    /// </summary>
    private readonly IStreamActionsLocalizer? _localizer;

    /// <summary>
    /// Optional root service provider forwarded to template evaluation contexts.
    /// </summary>
    private readonly IServiceProvider? _serviceProvider;

    /// <summary>
    /// Time provider driving timestamps and cooldown calculations.
    /// </summary>
    private readonly TimeProvider _timeProvider;

    /// <summary>
    /// Logger for redemption execution diagnostics.
    /// </summary>
    private readonly ILogger<LoyaltyStoreService> _logger;

    /// <summary>
    /// Per-(workspace, item) semaphores serializing stock checks, cooldowns, deductions, and pending row creation.
    /// </summary>
    private readonly ConcurrentDictionary<string, SemaphoreSlim> _itemLocks = new(StringComparer.Ordinal);

    /// <summary>
    /// Disposal flag (<c>0</c> active, <c>1</c> disposed).
    /// </summary>
    private int _disposed;

    /// <summary>
    /// Initializes a new instance of the <see cref="LoyaltyStoreService"/> class.
    /// </summary>
    /// <param name="storeRepository">Optional loyalty store repository.</param>
    /// <param name="profileStore">Optional viewer profile store.</param>
    /// <param name="streamStatusProvider">Optional stream status provider.</param>
    /// <param name="streamSessionTracker">Optional stream session tracker.</param>
    /// <param name="cooldownTracker">Optional shared cooldown tracker.</param>
    /// <param name="tagRegistry">Optional tag registry; defaults to <see cref="CoreTagRegistryFactory.CreateDefaultRegistry"/>.</param>
    /// <param name="astCache">Optional AST cache.</param>
    /// <param name="actionFlowRunner">Optional Action Block flow runner.</param>
    /// <param name="overlayAlertDispatcher">Optional overlay alert dispatcher.</param>
    /// <param name="moderationService">Optional moderation service.</param>
    /// <param name="announcementQueueService">Optional announcement queue service.</param>
    /// <param name="countdownTimerHandler">Optional countdown timer handler.</param>
    /// <param name="counterStore">Optional counter store.</param>
    /// <param name="keyValueStore">Optional workspace key-value store.</param>
    /// <param name="loyaltyRankProvider">Optional loyalty rank provider.</param>
    /// <param name="loyaltySettingsProvider">Optional loyalty settings provider.</param>
    /// <param name="localizer">Optional localizer.</param>
    /// <param name="serviceProvider">Optional root service provider.</param>
    /// <param name="timeProvider">Optional time provider; defaults to <see cref="TimeProvider.System"/>.</param>
    /// <param name="logger">Optional logger.</param>
    [ActivatorUtilitiesConstructor]
    public LoyaltyStoreService(
        ILoyaltyStoreRepository? storeRepository = null,
        IViewerProfileStore? profileStore = null,
        IStreamStatusProvider? streamStatusProvider = null,
        IStreamSessionTracker? streamSessionTracker = null,
        CommandCooldownTracker? cooldownTracker = null,
        ITagRegistry? tagRegistry = null,
        CommandAstCache? astCache = null,
        IActionFlowRunner? actionFlowRunner = null,
        IOverlayAlertDispatcher? overlayAlertDispatcher = null,
        IModerationService? moderationService = null,
        IAnnouncementQueueService? announcementQueueService = null,
        ILoyaltyStoreCountdownTimerHandler? countdownTimerHandler = null,
        ICounterStore? counterStore = null,
        IWorkspaceKeyValueStore? keyValueStore = null,
        ILoyaltyRankProvider? loyaltyRankProvider = null,
        ILoyaltySettingsProvider? loyaltySettingsProvider = null,
        IStreamActionsLocalizer? localizer = null,
        IServiceProvider? serviceProvider = null,
        TimeProvider? timeProvider = null,
        ILogger<LoyaltyStoreService>? logger = null)
    {
        this._storeRepository = storeRepository;
        this._profileStore = profileStore;
        this._streamStatusProvider = streamStatusProvider ?? streamSessionTracker;
        this._streamSessionTracker = streamSessionTracker;
        this._timeProvider = timeProvider ?? TimeProvider.System;
        this._cooldownTracker = cooldownTracker ?? new CommandCooldownTracker(this._timeProvider);
        this._tagRegistry = tagRegistry ?? CoreTagRegistryFactory.CreateDefaultRegistry();
        if (astCache is not null)
        {
            this._astCache = astCache;
            this._ownsAstCache = false;
        }
        else
        {
            this._astCache = new CommandAstCache(this._tagRegistry);
            this._ownsAstCache = true;
        }

        this._actionFlowRunner = actionFlowRunner;
        this._overlayAlertDispatcher = overlayAlertDispatcher;
        this._moderationService = moderationService;
        this._announcementQueueService = announcementQueueService;
        this._countdownTimerHandler = countdownTimerHandler;
        this._counterStore = counterStore;
        this._keyValueStore = keyValueStore;
        this._loyaltyRankProvider = loyaltyRankProvider;
        this._loyaltySettingsProvider = loyaltySettingsProvider;
        this._localizer = localizer;
        this._serviceProvider = serviceProvider;
        this._logger = logger ?? NullLogger<LoyaltyStoreService>.Instance;
    }

    /// <inheritdoc/>
    public ValueTask<IReadOnlyList<WorkspaceLoyaltyStoreItem>> GetItemsAsync(
        Guid workspaceId,
        bool enabledOnly = false,
        CancellationToken cancellationToken = default) =>
        this.RequireStoreRepository().GetItemsAsync(workspaceId, enabledOnly, cancellationToken);

    /// <inheritdoc/>
    public ValueTask<WorkspaceLoyaltyStoreItem?> GetItemByIdAsync(
        Guid workspaceId,
        Guid itemId,
        CancellationToken cancellationToken = default) =>
        this.RequireStoreRepository().GetItemByIdAsync(workspaceId, itemId, cancellationToken);

    /// <inheritdoc/>
    [SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase", Justification = "Store item slugs are normalized to lowercase invariant.")]
    public ValueTask<WorkspaceLoyaltyStoreItem?> GetItemBySlugAsync(
        Guid workspaceId,
        string slug,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(slug);
        string normalizedSlug = slug.Trim().ToLowerInvariant();
        return this.RequireStoreRepository().GetItemBySlugAsync(workspaceId, normalizedSlug, cancellationToken);
    }

    /// <inheritdoc/>
    [SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase", Justification = "Store item slugs are normalized to lowercase invariant.")]
    public ValueTask<WorkspaceLoyaltyStoreItem> SaveItemAsync(
        WorkspaceLoyaltyStoreItem item,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(item);
        ArgumentException.ThrowIfNullOrWhiteSpace(item.Slug);
        ArgumentException.ThrowIfNullOrWhiteSpace(item.Title);
        ArgumentOutOfRangeException.ThrowIfNegative(item.CostPoints);
        ArgumentOutOfRangeException.ThrowIfNegative(item.GlobalCooldownSeconds);
        ArgumentOutOfRangeException.ThrowIfNegative(item.UserCooldownSeconds);
        if (item.MaxRedemptionsPerStream is int maxPerStream)
        {
            ArgumentOutOfRangeException.ThrowIfNegative(maxPerStream);
        }

        WorkspaceLoyaltyStoreItem normalized = new()
        {
            Id = item.Id,
            WorkspaceId = item.WorkspaceId,
            Slug = item.Slug.Trim().ToLowerInvariant(),
            Title = item.Title.Trim(),
            Description = item.Description ?? string.Empty,
            ItemType = item.ItemType,
            CostPoints = item.CostPoints,
            GlobalCooldownSeconds = item.GlobalCooldownSeconds,
            UserCooldownSeconds = item.UserCooldownSeconds,
            MaxRedemptionsPerStream = item.MaxRedemptionsPerStream,
            RoutineJson = item.RoutineJson ?? string.Empty,
            ActionTaskId = item.ActionTaskId,
            SoundAssetKey = string.IsNullOrWhiteSpace(item.SoundAssetKey) ? null : item.SoundAssetKey.Trim(),
            AlertTemplateText = item.AlertTemplateText,
            CountdownTimerSlug = string.IsNullOrWhiteSpace(item.CountdownTimerSlug) ? null : item.CountdownTimerSlug.Trim(),
            CountdownTimerIncreaseSeconds = item.CountdownTimerIncreaseSeconds,
            RequireStreamLive = item.RequireStreamLive,
            IsEnabled = item.IsEnabled,
            CreatedAtUtc = item.CreatedAtUtc,
            UpdatedAtUtc = item.UpdatedAtUtc,
        };

        return this.RequireStoreRepository().UpsertItemAsync(normalized, cancellationToken);
    }

    /// <inheritdoc/>
    public ValueTask DeleteItemAsync(
        Guid workspaceId,
        Guid itemId,
        CancellationToken cancellationToken = default) =>
        this.RequireStoreRepository().DeleteItemAsync(workspaceId, itemId, cancellationToken);

    /// <inheritdoc/>
    public ValueTask<IReadOnlyList<WorkspaceLoyaltyRedemption>> GetRedemptionsAsync(
        Guid workspaceId,
        LoyaltyRedemptionStatus? status = null,
        int limit = 100,
        CancellationToken cancellationToken = default) =>
        this.RequireStoreRepository().GetRedemptionsAsync(workspaceId, status, limit, cancellationToken);

    /// <inheritdoc/>
    public ValueTask<WorkspaceLoyaltyRedemption?> GetRedemptionByIdAsync(
        Guid workspaceId,
        Guid redemptionId,
        CancellationToken cancellationToken = default) =>
        this.RequireStoreRepository().GetRedemptionByIdAsync(workspaceId, redemptionId, cancellationToken);

    /// <inheritdoc/>
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Any unexpected failure during store redemption execution must trigger automatic point refund and cooldown restore.")]
    [SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase", Justification = "Slugs, platform identifiers, and user identifiers are normalized to lowercase invariant.")]
    public async ValueTask<LoyaltyRedemptionResult> RedeemAsync(
        LoyaltyRedemptionRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.PlatformId);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.PlatformUserId);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.ItemSlug);
        cancellationToken.ThrowIfCancellationRequested();

        ILoyaltyStoreRepository repository = this.RequireStoreRepository();
        IViewerProfileStore profileStore = this.RequireProfileStore();

        string normalizedSlug = request.ItemSlug.Trim().ToLowerInvariant();
        string normalizedPlatformId = request.PlatformId.Trim().ToLowerInvariant();
        string normalizedUserId = request.PlatformUserId.Trim().ToLowerInvariant();
        string login = string.IsNullOrWhiteSpace(request.RedeemerLogin)
            ? normalizedUserId
            : request.RedeemerLogin.Trim().ToLowerInvariant();
        string displayName = string.IsNullOrWhiteSpace(request.RedeemerDisplayName)
            ? login
            : request.RedeemerDisplayName.Trim();
        string? userInput = string.IsNullOrWhiteSpace(request.UserInput)
            ? null
            : request.UserInput.Trim();

        WorkspaceLoyaltyStoreItem? item = await repository
            .GetItemBySlugAsync(request.WorkspaceId, normalizedSlug, cancellationToken)
            .ConfigureAwait(false);

        if (item is null)
        {
            return new LoyaltyRedemptionResult(
                Succeeded: false,
                Outcome: LoyaltyRedemptionOutcome.ItemNotFound,
                FailureReason: $"Store item '{normalizedSlug}' was not found.");
        }

        if (!item.IsEnabled)
        {
            return new LoyaltyRedemptionResult(
                Succeeded: false,
                Outcome: LoyaltyRedemptionOutcome.ItemDisabled,
                Item: item,
                FailureReason: $"Store item '{item.Slug}' is currently disabled.");
        }

        if (item.RequireStreamLive && this._streamStatusProvider is not null)
        {
            bool isLive = await this._streamStatusProvider
                .IsStreamLiveAsync(request.WorkspaceId, normalizedPlatformId, cancellationToken)
                .ConfigureAwait(false);

            if (!isLive)
            {
                return new LoyaltyRedemptionResult(
                    Succeeded: false,
                    Outcome: LoyaltyRedemptionOutcome.StreamOffline,
                    Item: item,
                    FailureReason: $"Store item '{item.Slug}' can only be redeemed while the stream is live.");
            }
        }

        string lockKey = $"{request.WorkspaceId:N}:{item.Id:N}";
        SemaphoreSlim itemLock = this._itemLocks.GetOrAdd(lockKey, static _ => new SemaphoreSlim(1, 1));
        CooldownSnapshot? cooldownSnapshot = null;
        WorkspaceLoyaltyRedemption? pendingRedemption = null;
        bool pointsSpent = false;

        await itemLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            Guid? streamSessionId = this.ResolveCurrentStreamSessionId(request.WorkspaceId, normalizedPlatformId);

            if (item.MaxRedemptionsPerStream is int maxPerStream)
            {
                int currentCount = await repository
                    .CountStreamRedemptionsAsync(request.WorkspaceId, item.Id, streamSessionId, cancellationToken)
                    .ConfigureAwait(false);

                if (currentCount >= maxPerStream)
                {
                    return new LoyaltyRedemptionResult(
                        Succeeded: false,
                        Outcome: LoyaltyRedemptionOutcome.OutOfStock,
                        Item: item,
                        FailureReason: $"Store item '{item.Slug}' has reached its maximum redemptions for this stream.");
                }
            }

            string bucketKey = $"loyalty_store:{item.Id:N}";
            if (item.GlobalCooldownSeconds > 0 || item.UserCooldownSeconds > 0)
            {
                CooldownCheckResult cooldownCheck = this._cooldownTracker.CheckCooldown(
                    request.WorkspaceId,
                    bucketKey,
                    normalizedPlatformId,
                    normalizedUserId,
                    item.GlobalCooldownSeconds,
                    item.UserCooldownSeconds);

                if (!cooldownCheck.IsAllowed)
                {
                    LoyaltyRedemptionOutcome outcome = cooldownCheck.IsGlobalCooldown
                        ? LoyaltyRedemptionOutcome.GlobalCooldownActive
                        : LoyaltyRedemptionOutcome.UserCooldownActive;

                    return new LoyaltyRedemptionResult(
                        Succeeded: false,
                        Outcome: outcome,
                        Item: item,
                        RetryAfter: cooldownCheck.Remaining,
                        FailureReason: $"Cooldown active ({Math.Ceiling(cooldownCheck.Remaining.TotalSeconds)}s remaining).");
                }

                cooldownSnapshot = this._cooldownTracker.RecordExecution(
                    request.WorkspaceId,
                    bucketKey,
                    normalizedPlatformId,
                    normalizedUserId,
                    item.GlobalCooldownSeconds,
                    item.UserCooldownSeconds);
            }

            if (item.CostPoints > 0)
            {
                pointsSpent = await profileStore
                    .TrySpendPointsAsync(request.WorkspaceId, normalizedPlatformId, normalizedUserId, item.CostPoints, cancellationToken)
                    .ConfigureAwait(false);

                if (!pointsSpent)
                {
                    this.RestoreCooldownIfNeeded(cooldownSnapshot);
                    long? currentBalance = await GetSafeBalanceAsync(
                        profileStore,
                        request.WorkspaceId,
                        normalizedPlatformId,
                        normalizedUserId,
                        cancellationToken).ConfigureAwait(false);

                    return new LoyaltyRedemptionResult(
                        Succeeded: false,
                        Outcome: LoyaltyRedemptionOutcome.InsufficientPoints,
                        Item: item,
                        RemainingBalance: currentBalance,
                        FailureReason: $"Insufficient loyalty points ({item.CostPoints.ToString(CultureInfo.InvariantCulture)} required).");
                }
            }

            WorkspaceLoyaltyRedemption redemptionToCreate = new()
            {
                Id = Guid.CreateVersion7(),
                WorkspaceId = request.WorkspaceId,
                StoreItemId = item.Id,
                ItemSlug = item.Slug,
                ItemTitle = item.Title,
                PlatformId = normalizedPlatformId,
                PlatformUserId = normalizedUserId,
                RedeemerLogin = login,
                RedeemerDisplayName = displayName,
                CostPoints = item.CostPoints,
                UserInput = userInput,
                StreamSessionId = streamSessionId,
                Status = LoyaltyRedemptionStatus.Pending,
                RedeemedAtUtc = this._timeProvider.GetUtcNow(),
            };

            pendingRedemption = await repository
                .CreateRedemptionAsync(redemptionToCreate, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            _ = await this.RollbackPrePersistedSpendAsync(
                profileStore,
                request.WorkspaceId,
                normalizedPlatformId,
                normalizedUserId,
                item.CostPoints,
                pointsSpent,
                cooldownSnapshot).ConfigureAwait(false);
            throw;
        }
        catch (Exception ex)
        {
            LogRedemptionFailed(this._logger, request.WorkspaceId, item.Slug, ex);
            bool refunded = await this.RollbackPrePersistedSpendAsync(
                profileStore,
                request.WorkspaceId,
                normalizedPlatformId,
                normalizedUserId,
                item.CostPoints,
                pointsSpent,
                cooldownSnapshot).ConfigureAwait(false);

            long? balanceAfter = await GetSafeBalanceAsync(
                profileStore,
                request.WorkspaceId,
                normalizedPlatformId,
                normalizedUserId,
                CancellationToken.None).ConfigureAwait(false);

            return new LoyaltyRedemptionResult(
                Succeeded: false,
                Outcome: LoyaltyRedemptionOutcome.ExecutionFailed,
                Item: item,
                PointsSpent: item.CostPoints,
                RemainingBalance: balanceAfter,
                PointsRefunded: refunded,
                FailureReason: ex.Message);
        }
        finally
        {
            _ = itemLock.Release();
        }

        string? renderedReply = null;

        try
        {
            // 1. Countdown Timer Increase
            if (item.ItemType == LoyaltyStoreItemType.CountdownTimerIncrease
                || !string.IsNullOrWhiteSpace(item.CountdownTimerSlug))
            {
                if (string.IsNullOrWhiteSpace(item.CountdownTimerSlug)
                    || item.CountdownTimerIncreaseSeconds is not int increaseSeconds
                    || increaseSeconds <= 0)
                {
                    return await this.FailAndRollbackAsync(
                        repository,
                        profileStore,
                        item,
                        pendingRedemption,
                        cooldownSnapshot,
                        LoyaltyRedemptionOutcome.CountdownTimerRejected,
                        "Countdown timer slug or positive duration is missing.").ConfigureAwait(false);
                }

                if (this._countdownTimerHandler is null)
                {
                    return await this.FailAndRollbackAsync(
                        repository,
                        profileStore,
                        item,
                        pendingRedemption,
                        cooldownSnapshot,
                        LoyaltyRedemptionOutcome.CountdownTimerRejected,
                        "No countdown timer handler is registered.").ConfigureAwait(false);
                }

                CountdownTimerIncreaseResult timerResult = await this._countdownTimerHandler
                    .TryIncreaseTimerAsync(
                        request.WorkspaceId,
                        item.CountdownTimerSlug.Trim(),
                        TimeSpan.FromSeconds(increaseSeconds),
                        normalizedPlatformId,
                        normalizedUserId,
                        displayName,
                        cancellationToken)
                    .ConfigureAwait(false);

                if (!timerResult.Accepted)
                {
                    return await this.FailAndRollbackAsync(
                        repository,
                        profileStore,
                        item,
                        pendingRedemption,
                        cooldownSnapshot,
                        LoyaltyRedemptionOutcome.CountdownTimerRejected,
                        timerResult.RejectionReason ?? "Countdown timer increase was rejected.").ConfigureAwait(false);
                }
            }

            // 2. Template Routine
            if (!string.IsNullOrWhiteSpace(item.RoutineJson)
                && !string.Equals(item.RoutineJson.Trim(), "{}", StringComparison.Ordinal))
            {
                CustomCommand syntheticCommand = new()
                {
                    Id = item.Id,
                    WorkspaceId = request.WorkspaceId,
                    Trigger = $"loyalty_store:{item.Slug}",
                    RoutineJson = item.RoutineJson,
                };

                CompiledCommandRoutine compiledRoutine = this._astCache.GetOrCompileRoutine(syntheticCommand);
                if (compiledRoutine.Steps.Count > 0)
                {
                    (bool templateSucceeded, string? templateOutput, string? cancelReason) = await this
                        .EvaluateTemplateRoutineAsync(
                            request,
                            item,
                            normalizedPlatformId,
                            normalizedUserId,
                            login,
                            displayName,
                            userInput,
                            compiledRoutine,
                            cancellationToken)
                        .ConfigureAwait(false);

                    if (!templateSucceeded)
                    {
                        return await this.FailAndRollbackAsync(
                            repository,
                            profileStore,
                            item,
                            pendingRedemption,
                            cooldownSnapshot,
                            LoyaltyRedemptionOutcome.TemplateCanceled,
                            cancelReason ?? "Template routine evaluation was canceled.").ConfigureAwait(false);
                    }

                    renderedReply = templateOutput;
                }
            }

            // 3. Action Block Task
            if (item.ItemType == LoyaltyStoreItemType.ActionBlockTask || item.ActionTaskId.HasValue)
            {
                if (!item.ActionTaskId.HasValue || item.ActionTaskId.Value == Guid.Empty || this._actionFlowRunner is null)
                {
                    return await this.FailAndRollbackAsync(
                        repository,
                        profileStore,
                        item,
                        pendingRedemption,
                        cooldownSnapshot,
                        LoyaltyRedemptionOutcome.ActionFlowFailed,
                        "Action Block runner or task identifier is unavailable.").ConfigureAwait(false);
                }

                ActionExecutionTrace trace = await this.ExecuteActionFlowAsync(
                    request,
                    item,
                    pendingRedemption.Id,
                    normalizedPlatformId,
                    normalizedUserId,
                    login,
                    displayName,
                    userInput,
                    cancellationToken).ConfigureAwait(false);

                if (!trace.Succeeded)
                {
                    return await this.FailAndRollbackAsync(
                        repository,
                        profileStore,
                        item,
                        pendingRedemption,
                        cooldownSnapshot,
                        LoyaltyRedemptionOutcome.ActionFlowFailed,
                        trace.FailureReason ?? "Action Block task execution failed.").ConfigureAwait(false);
                }
            }

            // 4. Soundboard / TTS / Media Alert
            bool isAlertItem = item.ItemType is LoyaltyStoreItemType.SoundboardAlert
                or LoyaltyStoreItemType.TtsMessage
                or LoyaltyStoreItemType.MediaAlert
                || !string.IsNullOrWhiteSpace(item.SoundAssetKey)
                || !string.IsNullOrWhiteSpace(item.AlertTemplateText);

            if (isAlertItem)
            {
                string eventCategory = ResolveAlertEventCategory(item.ItemType);
                string? alertText = ResolveAlertText(item, displayName, userInput);

                if (!string.IsNullOrWhiteSpace(userInput) && this._moderationService is not null)
                {
                    string? currentGame = this._streamStatusProvider is not null
                        ? await this._streamStatusProvider
                            .GetCurrentGameCategoryAsync(request.WorkspaceId, normalizedPlatformId, cancellationToken)
                            .ConfigureAwait(false)
                        : null;

                    AlertPayloadModerationResult verdict = await this._moderationService
                        .EvaluateAlertPayloadAsync(
                            request.WorkspaceId,
                            displayName,
                            userInput,
                            eventCategory,
                            currentGame,
                            currentTitle: null,
                            cancellationToken)
                        .ConfigureAwait(false);

                    if (!verdict.IsAllowed)
                    {
                        if (this._announcementQueueService is not null)
                        {
                            AnnouncementEnqueueRequest holdRequest = new(
                                WorkspaceId: request.WorkspaceId,
                                PlatformId: normalizedPlatformId,
                                ChannelId: string.IsNullOrWhiteSpace(request.ChannelId) ? "loyalty_store" : request.ChannelId.Trim(),
                                EventCategory: eventCategory,
                                ChannelName: request.ChannelName,
                                ActorUserId: normalizedUserId,
                                ActorDisplayName: displayName,
                                ViewerMessageText: userInput,
                                OverlayMessage: alertText,
                                OverlayFile: item.SoundAssetKey,
                                IsModerationHeld: true,
                                ModerationHoldReason: verdict.Reason,
                                MatchedModerationRule: verdict.MatchedRuleName,
                                OccurredAtUtc: pendingRedemption.RedeemedAtUtc,
                                Metadata: new Dictionary<string, string>
                                {
                                    ["redemptionId"] = pendingRedemption.Id.ToString("D"),
                                    ["itemId"] = item.Id.ToString("D"),
                                    ["itemSlug"] = item.Slug,
                                });

                            AnnouncementEnqueueResult enqueueResult = await this._announcementQueueService
                                .EnqueueAsync(holdRequest, cancellationToken)
                                .ConfigureAwait(false);

                            if (!enqueueResult.WasDropped)
                            {
                                long? remainingWhileHeld = await GetSafeBalanceAsync(
                                    profileStore,
                                    request.WorkspaceId,
                                    normalizedPlatformId,
                                    normalizedUserId,
                                    cancellationToken).ConfigureAwait(false);

                                return new LoyaltyRedemptionResult(
                                    Succeeded: true,
                                    Outcome: LoyaltyRedemptionOutcome.PendingModeration,
                                    Item: item,
                                    Redemption: pendingRedemption,
                                    PointsSpent: item.CostPoints,
                                    RemainingBalance: remainingWhileHeld,
                                    PointsRefunded: false,
                                    RenderedReply: renderedReply,
                                    FailureReason: verdict.Reason);
                            }
                        }

                        return await this.FailAndRollbackAsync(
                            repository,
                            profileStore,
                            item,
                            pendingRedemption,
                            cooldownSnapshot,
                            LoyaltyRedemptionOutcome.ModerationBlocked,
                            verdict.Reason ?? "Alert input was blocked by moderation.").ConfigureAwait(false);
                    }
                }

                if (!string.IsNullOrWhiteSpace(item.SoundAssetKey) && this._overlayAlertDispatcher is not null)
                {
                    await this._overlayAlertDispatcher
                        .DispatchSoundAsync(request.WorkspaceId, item.SoundAssetKey.Trim(), cancellationToken: cancellationToken)
                        .ConfigureAwait(false);
                }

                if (!string.IsNullOrWhiteSpace(alertText) && this._overlayAlertDispatcher is not null)
                {
                    await this._overlayAlertDispatcher
                        .DispatchAlertTextAsync(request.WorkspaceId, alertText, cancellationToken: cancellationToken)
                        .ConfigureAwait(false);
                }
            }

            _ = await repository
                .TryTransitionRedemptionStatusAsync(
                    request.WorkspaceId,
                    pendingRedemption.Id,
                    LoyaltyRedemptionStatus.Pending,
                    LoyaltyRedemptionStatus.Fulfilled,
                    cancellationToken: cancellationToken)
                .ConfigureAwait(false);

            WorkspaceLoyaltyRedemption fulfilledRedemption = await repository
                .GetRedemptionByIdAsync(request.WorkspaceId, pendingRedemption.Id, cancellationToken)
                .ConfigureAwait(false)
                ?? pendingRedemption;

            long? remainingBalance = await GetSafeBalanceAsync(
                profileStore,
                request.WorkspaceId,
                normalizedPlatformId,
                normalizedUserId,
                cancellationToken).ConfigureAwait(false);

            return new LoyaltyRedemptionResult(
                Succeeded: true,
                Outcome: LoyaltyRedemptionOutcome.Fulfilled,
                Item: item,
                Redemption: fulfilledRedemption,
                PointsSpent: item.CostPoints,
                RemainingBalance: remainingBalance,
                PointsRefunded: false,
                RenderedReply: renderedReply);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            _ = await this.RollbackPendingRowAsync(
                repository,
                profileStore,
                pendingRedemption,
                cooldownSnapshot,
                "Redemption canceled.").ConfigureAwait(false);
            throw;
        }
        catch (Exception ex)
        {
            LogRedemptionFailed(this._logger, request.WorkspaceId, item.Slug, ex);
            return await this.FailAndRollbackAsync(
                repository,
                profileStore,
                item,
                pendingRedemption,
                cooldownSnapshot,
                LoyaltyRedemptionOutcome.ExecutionFailed,
                ex.Message,
                renderedReply).ConfigureAwait(false);
        }
    }

    /// <inheritdoc/>
    public async ValueTask<LoyaltyRefundResult> RefundRedemptionAsync(
        Guid workspaceId,
        Guid redemptionId,
        Guid? moderatedByPanelUserId = null,
        string? reason = null,
        CancellationToken cancellationToken = default)
    {
        ILoyaltyStoreRepository repository = this.RequireStoreRepository();
        IViewerProfileStore profileStore = this.RequireProfileStore();

        WorkspaceLoyaltyRedemption? redemption = await repository
            .GetRedemptionByIdAsync(workspaceId, redemptionId, cancellationToken)
            .ConfigureAwait(false);

        if (redemption is null)
        {
            return new LoyaltyRefundResult(
                Succeeded: false,
                NotFound: true,
                FailureReason: "Redemption record was not found.");
        }

        if (redemption.Status is LoyaltyRedemptionStatus.Refunded or LoyaltyRedemptionStatus.Cancelled)
        {
            return new LoyaltyRefundResult(
                Succeeded: false,
                AlreadyRefunded: true,
                Redemption: redemption,
                FailureReason: $"Redemption is already in {redemption.Status} status.");
        }

        string? normalizedReason = string.IsNullOrWhiteSpace(reason) ? null : reason.Trim();
        bool transitioned = await repository
            .TryTransitionRedemptionStatusAsync(
                workspaceId,
                redemptionId,
                redemption.Status,
                LoyaltyRedemptionStatus.Refunded,
                normalizedReason,
                moderatedByPanelUserId,
                cancellationToken)
            .ConfigureAwait(false);

        if (!transitioned)
        {
            WorkspaceLoyaltyRedemption? reloaded = await repository
                .GetRedemptionByIdAsync(workspaceId, redemptionId, cancellationToken)
                .ConfigureAwait(false);

            bool alreadyRefunded = reloaded?.Status is LoyaltyRedemptionStatus.Refunded or LoyaltyRedemptionStatus.Cancelled;
            return new LoyaltyRefundResult(
                Succeeded: false,
                AlreadyRefunded: alreadyRefunded,
                NotFound: reloaded is null,
                Redemption: reloaded,
                FailureReason: alreadyRefunded
                    ? $"Redemption is already in {reloaded!.Status} status."
                    : "Redemption status changed concurrently.");
        }

        if (redemption.CostPoints > 0)
        {
            _ = await profileStore
                .AdjustPointsAsync(
                    workspaceId,
                    redemption.PlatformId,
                    redemption.PlatformUserId,
                    redemption.CostPoints,
                    CancellationToken.None)
                .ConfigureAwait(false);
        }

        WorkspaceLoyaltyRedemption? updated = await repository
            .GetRedemptionByIdAsync(workspaceId, redemptionId, cancellationToken)
            .ConfigureAwait(false);

        return new LoyaltyRefundResult(
            Succeeded: true,
            PointsRefunded: redemption.CostPoints,
            Redemption: updated ?? redemption);
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        if (Interlocked.Exchange(ref this._disposed, 1) != 0)
        {
            return;
        }

        if (this._ownsAstCache)
        {
            this._astCache.Dispose();
        }

        foreach (SemaphoreSlim semaphore in this._itemLocks.Values)
        {
            semaphore.Dispose();
        }

        this._itemLocks.Clear();
    }

    /// <summary>
    /// Evaluates a compiled template routine for a store item redemption.
    /// </summary>
    private async ValueTask<(bool Succeeded, string? RenderedReply, string? FailureReason)> EvaluateTemplateRoutineAsync(
        LoyaltyRedemptionRequest request,
        WorkspaceLoyaltyStoreItem item,
        string normalizedPlatformId,
        string normalizedUserId,
        string login,
        string displayName,
        string? userInput,
        CompiledCommandRoutine compiledRoutine,
        CancellationToken cancellationToken)
    {
        string channelId = string.IsNullOrWhiteSpace(request.ChannelId) ? "loyalty_store" : request.ChannelId.Trim();
        string channelName = string.IsNullOrWhiteSpace(request.ChannelName) ? channelId : request.ChannelName.Trim();

        ChatUser sender = new(
            normalizedPlatformId,
            normalizedUserId,
            login,
            displayName,
            request.ActorDesignations);
        ChatChannel channel = new(
            request.WorkspaceId,
            normalizedPlatformId,
            channelId,
            channelName);

        IReadOnlyList<string> args = string.IsNullOrWhiteSpace(userInput)
            ? []
            : userInput.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        string rawArgs = userInput ?? string.Empty;
        string rawText = string.IsNullOrEmpty(rawArgs) ? $"!redeem {item.Slug}" : $"!redeem {item.Slug} {rawArgs}";

        ChatCommand envelope = new(
            request.WorkspaceId,
            normalizedPlatformId,
            Guid.CreateVersion7().ToString("N"),
            sender,
            channel,
            rawText,
            this._timeProvider.GetUtcNow(),
            "!",
            "redeem",
            args,
            rawArgs);

        string? currentGame = this._streamStatusProvider is not null
            ? await this._streamStatusProvider
                .GetCurrentGameCategoryAsync(request.WorkspaceId, normalizedPlatformId, cancellationToken)
                .ConfigureAwait(false)
            : null;

        TagEvaluationDependencies dependencies = new()
        {
            ViewerLoyaltyStore = this._profileStore,
            CounterStore = this._counterStore,
            KeyValueStore = this._keyValueStore,
            StreamStatusProvider = this._streamStatusProvider,
            StreamSessionTracker = this._streamSessionTracker,
            LoyaltyRankProvider = this._loyaltyRankProvider,
            LoyaltySettingsProvider = this._loyaltySettingsProvider,
            OverlayAlertDispatcher = this._overlayAlertDispatcher,
            Localizer = this._localizer,
            TimeProvider = this._timeProvider,
        };

        Dictionary<string, string> initialVariables = new(StringComparer.OrdinalIgnoreCase)
        {
            ["itemSlug"] = item.Slug,
            ["itemTitle"] = item.Title,
            ["costPoints"] = item.CostPoints.ToString(CultureInfo.InvariantCulture),
        };

        if (userInput is not null)
        {
            initialVariables["userInput"] = userInput;
        }

        TagEvaluationContext evalContext = new(
            envelope,
            this._tagRegistry,
            channelName: channelName,
            currentGameCategory: currentGame,
            actorIdentity: ((IChatUser)sender).ToIdentity(),
            serviceProvider: this._serviceProvider,
            dependencies: dependencies,
            timeProvider: this._timeProvider,
            variables: initialVariables);

        List<string> renderedMessages = new(compiledRoutine.Steps.Count);
        foreach (CompiledRoutineStep step in compiledRoutine.Steps)
        {
            TagResult evalResult = await TemplateEvaluator
                .EvaluateAsync(step.ParseResult.Root, evalContext, cancellationToken: cancellationToken)
                .ConfigureAwait(false);

            if (evalContext.IsCanceled)
            {
                return (false, null, evalContext.CancelReason ?? "Template evaluation canceled.");
            }

            if (!evalResult.IsComplete)
            {
                return (false, null, "Template evaluation returned an incomplete result.");
            }

            if (!string.IsNullOrWhiteSpace(evalResult.Value))
            {
                renderedMessages.Add(evalResult.Value.Trim());
            }
        }

        string? rendered = renderedMessages.Count > 0 ? string.Join(" ", renderedMessages) : null;
        return (true, rendered, null);
    }

    /// <summary>
    /// Executes an Action Block task bound to the store item.
    /// </summary>
    private async ValueTask<ActionExecutionTrace> ExecuteActionFlowAsync(
        LoyaltyRedemptionRequest request,
        WorkspaceLoyaltyStoreItem item,
        Guid redemptionId,
        string normalizedPlatformId,
        string normalizedUserId,
        string login,
        string displayName,
        string? userInput,
        CancellationToken cancellationToken)
    {
        Dictionary<string, string> variables = new(StringComparer.OrdinalIgnoreCase)
        {
            ["redemptionId"] = redemptionId.ToString("D"),
            ["itemId"] = item.Id.ToString("D"),
            ["itemSlug"] = item.Slug,
            ["itemTitle"] = item.Title,
            ["costPoints"] = item.CostPoints.ToString(CultureInfo.InvariantCulture),
            ["redeemerUserId"] = normalizedUserId,
            ["redeemerLogin"] = login,
            ["redeemerDisplayName"] = displayName,
        };

        if (userInput is not null)
        {
            variables["userInput"] = userInput;
        }

        ActionExecutionRequest actionRequest = new()
        {
            WorkspaceId = request.WorkspaceId,
            TaskId = item.ActionTaskId,
            TriggerId = LoyaltyStoreRedeemTriggerId,
            PlatformId = normalizedPlatformId,
            ChannelId = request.ChannelId ?? string.Empty,
            ChannelName = request.ChannelName ?? string.Empty,
            ActorIdentity = new PlatformUserIdentity(
                normalizedPlatformId,
                normalizedUserId,
                login,
                request.ActorDesignations),
            InitialVariables = variables,
        };

        return await this._actionFlowRunner!.ExecuteAsync(actionRequest, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Transitions a pending redemption to <see cref="LoyaltyRedemptionStatus.Refunded"/>, credits spent points,
    /// restores the cooldown snapshot, and returns a failure <see cref="LoyaltyRedemptionResult"/>.
    /// </summary>
    private async ValueTask<LoyaltyRedemptionResult> FailAndRollbackAsync(
        ILoyaltyStoreRepository repository,
        IViewerProfileStore profileStore,
        WorkspaceLoyaltyStoreItem item,
        WorkspaceLoyaltyRedemption pendingRedemption,
        CooldownSnapshot? cooldownSnapshot,
        LoyaltyRedemptionOutcome outcome,
        string reason,
        string? renderedReply = null)
    {
        bool pointsRefunded = await this.RollbackPendingRowAsync(
            repository,
            profileStore,
            pendingRedemption,
            cooldownSnapshot,
            reason).ConfigureAwait(false);

        WorkspaceLoyaltyRedemption updatedRedemption = await repository
            .GetRedemptionByIdAsync(pendingRedemption.WorkspaceId, pendingRedemption.Id, CancellationToken.None)
            .ConfigureAwait(false)
            ?? pendingRedemption;

        long? remainingBalance = await GetSafeBalanceAsync(
            profileStore,
            pendingRedemption.WorkspaceId,
            pendingRedemption.PlatformId,
            pendingRedemption.PlatformUserId,
            CancellationToken.None).ConfigureAwait(false);

        return new LoyaltyRedemptionResult(
            Succeeded: false,
            Outcome: outcome,
            Item: item,
            Redemption: updatedRedemption,
            PointsSpent: item.CostPoints,
            RemainingBalance: remainingBalance,
            PointsRefunded: pointsRefunded,
            RenderedReply: renderedReply,
            FailureReason: reason);
    }

    /// <summary>
    /// Atomically transitions a pending redemption to <see cref="LoyaltyRedemptionStatus.Refunded"/>,
    /// refunds spent points if transitioned, and restores the cooldown snapshot.
    /// </summary>
    private async ValueTask<bool> RollbackPendingRowAsync(
        ILoyaltyStoreRepository repository,
        IViewerProfileStore profileStore,
        WorkspaceLoyaltyRedemption pendingRedemption,
        CooldownSnapshot? cooldownSnapshot,
        string reason)
    {
        bool transitioned = await repository
            .TryTransitionRedemptionStatusAsync(
                pendingRedemption.WorkspaceId,
                pendingRedemption.Id,
                LoyaltyRedemptionStatus.Pending,
                LoyaltyRedemptionStatus.Refunded,
                reason,
                moderatedByPanelUserId: null,
                CancellationToken.None)
            .ConfigureAwait(false);

        bool refundedPoints = false;
        if (transitioned && pendingRedemption.CostPoints > 0)
        {
            _ = await profileStore
                .AdjustPointsAsync(
                    pendingRedemption.WorkspaceId,
                    pendingRedemption.PlatformId,
                    pendingRedemption.PlatformUserId,
                    pendingRedemption.CostPoints,
                    CancellationToken.None)
                .ConfigureAwait(false);
            refundedPoints = true;
        }

        this.RestoreCooldownIfNeeded(cooldownSnapshot);
        return refundedPoints;
    }

    /// <summary>
    /// Refunds deducted points and restores cooldown when a failure occurs before the pending redemption row is persisted.
    /// </summary>
    private async ValueTask<bool> RollbackPrePersistedSpendAsync(
        IViewerProfileStore profileStore,
        Guid workspaceId,
        string normalizedPlatformId,
        string normalizedUserId,
        long costPoints,
        bool pointsSpent,
        CooldownSnapshot? cooldownSnapshot)
    {
        bool refunded = false;
        if (pointsSpent && costPoints > 0)
        {
            _ = await profileStore
                .AdjustPointsAsync(
                    workspaceId,
                    normalizedPlatformId,
                    normalizedUserId,
                    costPoints,
                    CancellationToken.None)
                .ConfigureAwait(false);
            refunded = true;
        }

        this.RestoreCooldownIfNeeded(cooldownSnapshot);
        return refunded;
    }

    /// <summary>
    /// Resolves the active stream session GUID from <see cref="IStreamSessionTracker"/> when the stream is live.
    /// </summary>
    private Guid? ResolveCurrentStreamSessionId(Guid workspaceId, string normalizedPlatformId)
    {
        StreamSessionState? state = this._streamSessionTracker?.GetSessionState(workspaceId, normalizedPlatformId);
        if (state is null || !state.IsOnline)
        {
            return null;
        }

        if (!string.IsNullOrWhiteSpace(state.CurrentStreamId))
        {
            string trimmedStreamId = state.CurrentStreamId.Trim();
            return Guid.TryParse(trimmedStreamId, out Guid parsed) && parsed != Guid.Empty
                ? parsed
                : DeriveDeterministicGuid($"stream:{workspaceId:N}:{normalizedPlatformId}:{trimmedStreamId}");
        }

        return state.StartedAtUtc is DateTimeOffset startedAt
            ? DeriveDeterministicGuid($"stream:{workspaceId:N}:{normalizedPlatformId}:{startedAt.UtcTicks.ToString(CultureInfo.InvariantCulture)}")
            : null;
    }

    /// <summary>
    /// Derives a deterministic non-empty <see cref="Guid"/> from a UTF-8 seed string using SHA-256.
    /// </summary>
    private static Guid DeriveDeterministicGuid(string seed)
    {
        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(seed));
        return new Guid(hash.AsSpan(0, 16));
    }

    /// <summary>
    /// Restores a recorded cooldown snapshot if non-null.
    /// </summary>
    private void RestoreCooldownIfNeeded(CooldownSnapshot? snapshot)
    {
        if (snapshot is not null)
        {
            this._cooldownTracker.RestoreCooldown(snapshot);
        }
    }

    /// <summary>
    /// Resolves the alert event category string passed to moderation and announcement queue services.
    /// </summary>
    private static string ResolveAlertEventCategory(LoyaltyStoreItemType itemType) =>
        itemType switch
        {
            LoyaltyStoreItemType.TtsMessage => "tts",
            LoyaltyStoreItemType.MediaAlert => "media_alert",
            LoyaltyStoreItemType.SoundboardAlert => "soundboard_alert",
            LoyaltyStoreItemType.CustomRoutine => throw new NotImplementedException(),
            LoyaltyStoreItemType.ActionBlockTask => throw new NotImplementedException(),
            LoyaltyStoreItemType.CountdownTimerIncrease => throw new NotImplementedException(),
            _ => "loyalty_store",
        };

    /// <summary>
    /// Resolves and interpolates the overlay/TTS alert text from <see cref="WorkspaceLoyaltyStoreItem.AlertTemplateText"/> and <paramref name="userInput"/>.
    /// </summary>
    private static string? ResolveAlertText(
        WorkspaceLoyaltyStoreItem item,
        string displayName,
        string? userInput)
    {
        if (string.IsNullOrWhiteSpace(item.AlertTemplateText))
        {
            return string.IsNullOrWhiteSpace(userInput) ? null : userInput;
        }

        string template = item.AlertTemplateText;
        StringBuilder builder = new(template.Length + 32);
        int index = 0;

        while (index < template.Length)
        {
            char c = template[index];
            if (c == '{')
            {
                int closeIndex = template.IndexOf('}', index + 1);
                if (closeIndex > index + 1)
                {
                    string token = template[(index + 1)..closeIndex];
                    string? replacement = token.ToUpperInvariant() switch
                    {
                        "USER" or "SENDER" or "DISPLAYNAME" => displayName,
                        "INPUT" or "MESSAGE" or "TEXT" => userInput ?? string.Empty,
                        "ITEM" or "TITLE" => item.Title,
                        "SLUG" => item.Slug,
                        "COST" => item.CostPoints.ToString(CultureInfo.InvariantCulture),
                        _ => null,
                    };

                    if (replacement is not null)
                    {
                        _ = builder.Append(replacement);
                        index = closeIndex + 1;
                        continue;
                    }
                }
            }

            _ = builder.Append(c);
            index++;
        }

        string interpolated = builder.ToString().Trim();
        return string.IsNullOrWhiteSpace(interpolated) ? null : interpolated;
    }

    /// <summary>
    /// Reads the viewer's current points balance safely, returning <see langword="null"/> if not found.
    /// </summary>
    private static async ValueTask<long?> GetSafeBalanceAsync(
        IViewerProfileStore profileStore,
        Guid workspaceId,
        string platformId,
        string platformUserId,
        CancellationToken cancellationToken)
    {
        ViewerLoyaltyProfile? profile = await profileStore
            .GetProfileAsync(workspaceId, platformId, platformUserId, cancellationToken)
            .ConfigureAwait(false);

        return profile?.Points;
    }

    /// <summary>
    /// Ensures <see cref="_storeRepository"/> is available before executing store operations.
    /// </summary>
    private ILoyaltyStoreRepository RequireStoreRepository() =>
        this._storeRepository ?? throw new InvalidOperationException(
            $"A configured {nameof(ILoyaltyStoreRepository)} is required to execute loyalty store operations.");

    /// <summary>
    /// Ensures <see cref="_profileStore"/> is available before executing balance mutations.
    /// </summary>
    private IViewerProfileStore RequireProfileStore() =>
        this._profileStore ?? throw new InvalidOperationException(
            $"A configured {nameof(IViewerProfileStore)} is required to execute loyalty store redemptions and refunds.");

    /// <summary>
    /// Logs an unexpected failure during loyalty store redemption processing.
    /// </summary>
    [LoggerMessage(Level = LogLevel.Warning, Message = "Loyalty store redemption failed for workspace {WorkspaceId}, item '{ItemSlug}'; auto-refunding.")]
    private static partial void LogRedemptionFailed(ILogger logger, Guid workspaceId, string itemSlug, Exception exception);
}
