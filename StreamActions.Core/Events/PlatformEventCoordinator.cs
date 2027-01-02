/*
 * This file is part of StreamActions.
 * Copyright © 2019-2027 StreamActions Team (streamactions.github.io)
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
using StreamActions.Core.Actions;
using StreamActions.Core.Entities.Configuration;
using StreamActions.Core.Entities.Features;
using StreamActions.Core.Loyalty;
using StreamActions.Core.Moderation;
using StreamActions.Core.Timers;
using StreamActions.Core.Workspaces;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;

namespace StreamActions.Core.Events;

/// <summary>
/// Unified coordinator processing normalized inbound platform events through replay deduplication,
/// ledger-immediate hooks, mandatory alert moderation screening, actor permission blocking, gift-sub debouncing,
/// Action Block trigger dispatch, and announcement queue handoff.
/// </summary>
public sealed class PlatformEventCoordinator : IPlatformEventCoordinator
{
    /// <summary>
    /// Default post-stream grace period in minutes when instance settings are unavailable.
    /// </summary>
    private const int _defaultPostStreamGraceMinutes = 30;

    /// <summary>
    /// Default event replay deduplication TTL in minutes when workspace settings are unavailable.
    /// </summary>
    private const int _defaultReplayTtlMinutes = 1440;

    /// <summary>
    /// Event categories requiring mandatory viewer-input moderation screening with zero role bypasses.
    /// </summary>
    private static readonly HashSet<string> _alertCategories = new(StringComparer.OrdinalIgnoreCase)
    {
        "follow",
        "subscribe",
        "resub",
        "gift_sub",
        "cheer",
        "tip",
        "membership",
        "charity",
        "merch",
        "wishlist",
        "raid",
        "redemption",
        "walk_on",
    };

    /// <summary>
    /// Two-tier replay deduplication service.
    /// </summary>
    private readonly IEventReplayDeduplicationService _replayDeduplicationService;

    /// <summary>
    /// Announcement queue service managing holds, moderation holds, pre-air review, and coupled/independent dispatch.
    /// </summary>
    private readonly IAnnouncementQueueService _announcementQueueService;

    /// <summary>
    /// Gift subscription 4-mode sliding-window debounce aggregator.
    /// </summary>
    private readonly IGiftSubDebounceAggregator _giftSubAggregator;

    /// <summary>
    /// Optional moderation service screening alert payloads.
    /// </summary>
    private readonly IModerationService? _moderationService;

    /// <summary>
    /// Optional raid and follow burst shield service.
    /// </summary>
    private readonly IRaidBurstShieldService? _burstShieldService;

    /// <summary>
    /// Optional Action Block trigger dispatcher.
    /// </summary>
    private readonly IActionBlockTriggerDispatcher? _triggerDispatcher;

    /// <summary>
    /// Optional event bus for ledger-immediate domain events.
    /// </summary>
    private readonly IEventBus? _eventBus;

    /// <summary>
    /// Optional workspace event settings store.
    /// </summary>
    private readonly IWorkspaceEventSettingsStore? _eventSettingsStore;

    /// <summary>
    /// Optional instance settings service for post-stream grace period configuration.
    /// </summary>
    private readonly IInstanceSettingsService? _instanceSettingsService;

    /// <summary>
    /// Optional DI scope factory for resolving scoped <see cref="IPermissionService"/> instances.
    /// </summary>
    private readonly IServiceScopeFactory? _scopeFactory;

    /// <summary>
    /// Optional direct <see cref="IPermissionService"/> override for unit testing.
    /// </summary>
    private readonly IPermissionService? _permissionServiceOverride;

    /// <summary>
    /// Time provider used for fallback event timestamps.
    /// </summary>
    private readonly TimeProvider _timeProvider;

    /// <summary>
    /// Optional stream session tracker updated on stream online, offline, and channel update events.
    /// </summary>
    private readonly IStreamSessionTracker? _streamSessionTracker;

    /// <summary>
    /// Optional raid shoutout coordinator triggered on clean incoming raid events.
    /// </summary>
    private readonly IRaidShoutoutService? _raidShoutoutService;

    /// <summary>
    /// Optional viewer profile service updated immediately on actor identity and follow events.
    /// </summary>
    private readonly IViewerProfileService? _viewerProfileService;

    /// <summary>
    /// Optional loyalty points service awarding immediate subscription and gift-sub bonuses.
    /// </summary>
    private readonly ILoyaltyPointsService? _loyaltyPointsService;

    /// <summary>
    /// Optional countdown timer service evaluated immediately on normalized platform events.
    /// </summary>
    private readonly ICountdownTimerService? _countdownTimerService;

    /// <summary>
    /// Initializes a new instance of the <see cref="PlatformEventCoordinator"/> class for dependency injection.
    /// </summary>
    /// <param name="replayDeduplicationService">The replay deduplication service.</param>
    /// <param name="announcementQueueService">The announcement queue service.</param>
    /// <param name="giftSubAggregator">The gift subscription debounce aggregator.</param>
    /// <param name="moderationService">Optional moderation service for alert payload screening.</param>
    /// <param name="burstShieldService">Optional raid/follow burst shield service.</param>
    /// <param name="triggerDispatcher">Optional Action Block trigger dispatcher.</param>
    /// <param name="eventBus">Optional in-memory event bus.</param>
    /// <param name="eventSettingsStore">Optional workspace event settings store.</param>
    /// <param name="instanceSettingsService">Optional instance settings service.</param>
    /// <param name="scopeFactory">Optional DI scope factory for resolving scoped <see cref="IPermissionService"/>.</param>
    /// <param name="timeProvider">Optional time provider; defaults to <see cref="TimeProvider.System"/>.</param>
    /// <param name="streamSessionTracker">Optional stream session tracker.</param>
    /// <param name="raidShoutoutService">Optional raid shoutout service.</param>
    /// <param name="viewerProfileService">Optional viewer profile service.</param>
    /// <param name="loyaltyPointsService">Optional loyalty points service.</param>
    /// <param name="countdownTimerService">Optional countdown timer service.</param>
    [ActivatorUtilitiesConstructor]
    public PlatformEventCoordinator(
        IEventReplayDeduplicationService replayDeduplicationService,
        IAnnouncementQueueService announcementQueueService,
        IGiftSubDebounceAggregator giftSubAggregator,
        IModerationService? moderationService = null,
        IRaidBurstShieldService? burstShieldService = null,
        IActionBlockTriggerDispatcher? triggerDispatcher = null,
        IEventBus? eventBus = null,
        IWorkspaceEventSettingsStore? eventSettingsStore = null,
        IInstanceSettingsService? instanceSettingsService = null,
        IServiceScopeFactory? scopeFactory = null,
        TimeProvider? timeProvider = null,
        IStreamSessionTracker? streamSessionTracker = null,
        IRaidShoutoutService? raidShoutoutService = null,
        IViewerProfileService? viewerProfileService = null,
        ILoyaltyPointsService? loyaltyPointsService = null,
        ICountdownTimerService? countdownTimerService = null)
        : this(
            replayDeduplicationService,
            announcementQueueService,
            giftSubAggregator,
            moderationService,
            burstShieldService,
            triggerDispatcher,
            eventBus,
            eventSettingsStore,
            instanceSettingsService,
            permissionService: null,
            scopeFactory,
            timeProvider,
            streamSessionTracker,
            raidShoutoutService,
            viewerProfileService,
            loyaltyPointsService,
            countdownTimerService)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="PlatformEventCoordinator"/> class with an explicit <see cref="IPermissionService"/> override for testing.
    /// </summary>
    /// <param name="replayDeduplicationService">The replay deduplication service.</param>
    /// <param name="announcementQueueService">The announcement queue service.</param>
    /// <param name="giftSubAggregator">The gift subscription debounce aggregator.</param>
    /// <param name="moderationService">Optional moderation service for alert payload screening.</param>
    /// <param name="burstShieldService">Optional raid/follow burst shield service.</param>
    /// <param name="triggerDispatcher">Optional Action Block trigger dispatcher.</param>
    /// <param name="eventBus">Optional in-memory event bus.</param>
    /// <param name="eventSettingsStore">Optional workspace event settings store.</param>
    /// <param name="instanceSettingsService">Optional instance settings service.</param>
    /// <param name="permissionService">Optional direct <see cref="IPermissionService"/> override.</param>
    /// <param name="scopeFactory">Optional DI scope factory for resolving scoped <see cref="IPermissionService"/>.</param>
    /// <param name="timeProvider">Optional time provider; defaults to <see cref="TimeProvider.System"/>.</param>
    /// <param name="streamSessionTracker">Optional stream session tracker.</param>
    /// <param name="raidShoutoutService">Optional raid shoutout service.</param>
    /// <param name="viewerProfileService">Optional viewer profile service.</param>
    /// <param name="loyaltyPointsService">Optional loyalty points service.</param>
    /// <param name="countdownTimerService">Optional countdown timer service.</param>
    internal PlatformEventCoordinator(
        IEventReplayDeduplicationService replayDeduplicationService,
        IAnnouncementQueueService announcementQueueService,
        IGiftSubDebounceAggregator giftSubAggregator,
        IModerationService? moderationService,
        IRaidBurstShieldService? burstShieldService,
        IActionBlockTriggerDispatcher? triggerDispatcher,
        IEventBus? eventBus,
        IWorkspaceEventSettingsStore? eventSettingsStore,
        IInstanceSettingsService? instanceSettingsService,
        IPermissionService? permissionService,
        IServiceScopeFactory? scopeFactory = null,
        TimeProvider? timeProvider = null,
        IStreamSessionTracker? streamSessionTracker = null,
        IRaidShoutoutService? raidShoutoutService = null,
        IViewerProfileService? viewerProfileService = null,
        ILoyaltyPointsService? loyaltyPointsService = null,
        ICountdownTimerService? countdownTimerService = null)
    {
        ArgumentNullException.ThrowIfNull(replayDeduplicationService);
        ArgumentNullException.ThrowIfNull(announcementQueueService);
        ArgumentNullException.ThrowIfNull(giftSubAggregator);

        this._replayDeduplicationService = replayDeduplicationService;
        this._announcementQueueService = announcementQueueService;
        this._giftSubAggregator = giftSubAggregator;
        this._moderationService = moderationService;
        this._burstShieldService = burstShieldService;
        this._triggerDispatcher = triggerDispatcher;
        this._eventBus = eventBus;
        this._eventSettingsStore = eventSettingsStore;
        this._instanceSettingsService = instanceSettingsService;
        this._scopeFactory = scopeFactory;
        this._permissionServiceOverride = permissionService;
        this._timeProvider = timeProvider ?? TimeProvider.System;
        this._streamSessionTracker = streamSessionTracker;
        this._raidShoutoutService = raidShoutoutService;
        this._viewerProfileService = viewerProfileService;
        this._loyaltyPointsService = loyaltyPointsService;
        this._countdownTimerService = countdownTimerService;
    }

    /// <inheritdoc />
    public async ValueTask<PlatformEventProcessingResult> ProcessEventAsync(
        NormalizedPlatformEvent platformEvent,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(platformEvent);
        ArgumentException.ThrowIfNullOrWhiteSpace(platformEvent.PlatformId);
        ArgumentException.ThrowIfNullOrWhiteSpace(platformEvent.ChannelId);
        ArgumentException.ThrowIfNullOrWhiteSpace(platformEvent.EventType);
        cancellationToken.ThrowIfCancellationRequested();

        WorkspaceEventSettings? settings = this._eventSettingsStore is not null
            ? await this._eventSettingsStore.GetAsync(platformEvent.WorkspaceId, cancellationToken).ConfigureAwait(false)
            : null;

        int replayTtlMinutes = settings is not null && settings.EventReplayDeduplicationTtlMinutes > 0
            ? settings.EventReplayDeduplicationTtlMinutes
            : _defaultReplayTtlMinutes;

        bool isTest = string.Equals(GetMetadata(platformEvent.Metadata, "isTest"), "true", StringComparison.OrdinalIgnoreCase);

        // Step 1: Replay deduplication by MessageId (drop replay immediately; skip persistence for synthetic test events).
        if (!isTest)
        {
            ReplayDeduplicationResult dedupResult = await this._replayDeduplicationService.EvaluateAndRecordAsync(
                platformEvent.WorkspaceId,
                platformEvent.PlatformId,
                platformEvent.MessageId,
                platformEvent.EventType,
                TimeSpan.FromMinutes(replayTtlMinutes),
                cancellationToken).ConfigureAwait(false);

            if (dedupResult.IsDuplicate)
            {
                return new PlatformEventProcessingResult(
                    Accepted: false,
                    IsDuplicateReplay: true,
                    WasDropped: true,
                    Reason: "Duplicate event replay.");
            }
        }

        DateTimeOffset now = this._timeProvider.GetUtcNow();
        DateTimeOffset occurredAt = platformEvent.OccurredAtUtc == default ? now : platformEvent.OccurredAtUtc;
        (string category, string? triggerId) = NormalizeEventCategory(platformEvent.EventType);

        // Step 2: Ledger-immediate hooks.
        if (this._eventBus is not null)
        {
            await this._eventBus.PublishAsync(platformEvent, cancellationToken).ConfigureAwait(false);
        }

        if (this._viewerProfileService is not null
            && !string.IsNullOrWhiteSpace(platformEvent.ActorUserId)
            && (!string.IsNullOrWhiteSpace(platformEvent.ActorLogin) || !string.IsNullOrWhiteSpace(platformEvent.ActorDisplayName)))
        {
            await this._viewerProfileService
                .ObserveIdentityAsync(
                    platformEvent.WorkspaceId,
                    platformEvent.PlatformId,
                    platformEvent.ActorUserId,
                    platformEvent.ActorLogin ?? string.Empty,
                    platformEvent.ActorDisplayName ?? platformEvent.ActorLogin ?? string.Empty,
                    cancellationToken)
                .ConfigureAwait(false);
        }

        if (string.Equals(category, "follow", StringComparison.OrdinalIgnoreCase))
        {
            string followerId = !string.IsNullOrWhiteSpace(platformEvent.ActorUserId)
                ? platformEvent.ActorUserId
                : platformEvent.ActorLogin ?? string.Empty;
            string? followerName = platformEvent.ActorDisplayName ?? platformEvent.ActorLogin;
            bool? alreadyFollowedPreviously = null;

            if (this._viewerProfileService is not null && !string.IsNullOrWhiteSpace(platformEvent.ActorUserId))
            {
                FollowRecordResult followResult = await this._viewerProfileService
                    .RecordFollowAsync(
                        platformEvent.WorkspaceId,
                        platformEvent.PlatformId,
                        platformEvent.ActorUserId,
                        platformEvent.ActorLogin,
                        platformEvent.ActorDisplayName,
                        occurredAt,
                        cancellationToken)
                    .ConfigureAwait(false);
                alreadyFollowedPreviously = !followResult.IsFirstEverFollow;
            }

            if (!isTest && this._countdownTimerService is not null)
            {
                _ = await this._countdownTimerService.HandlePlatformEventAsync(
                    new CountdownTimerPlatformEventRequest(
                        WorkspaceId: platformEvent.WorkspaceId,
                        PlatformId: platformEvent.PlatformId,
                        EventType: "follow",
                        ActorUserId: followerId,
                        ActorDisplayName: followerName,
                        AlreadyFollowedPreviously: alreadyFollowedPreviously,
                        OccurredAtUtc: occurredAt),
                    cancellationToken).ConfigureAwait(false);
            }

            if (this._burstShieldService is not null)
            {
                _ = await this._burstShieldService.RecordFollowAsync(
                    platformEvent.WorkspaceId,
                    platformEvent.PlatformId,
                    platformEvent.ChannelId,
                    followerId,
                    followerName,
                    occurredAt,
                    cancellationToken).ConfigureAwait(false);
            }

            if (this._eventBus is not null)
            {
                await this._eventBus.PublishAsync(
                    new PlatformFollowReceivedEvent(
                        platformEvent.WorkspaceId,
                        platformEvent.PlatformId,
                        platformEvent.ChannelId,
                        followerId,
                        followerName,
                        occurredAt),
                    cancellationToken).ConfigureAwait(false);
            }
        }
        else if (string.Equals(category, "stream.online", StringComparison.OrdinalIgnoreCase)
            || string.Equals(category, "stream.offline", StringComparison.OrdinalIgnoreCase))
        {
            bool isOnline = string.Equals(category, "stream.online", StringComparison.OrdinalIgnoreCase);
            string? streamId = GetMetadata(platformEvent.Metadata, "streamId");
            string? title = GetMetadata(platformEvent.Metadata, "title");
            string? categoryId = GetMetadata(platformEvent.Metadata, "categoryId");
            string? categoryName = GetMetadata(platformEvent.Metadata, "categoryName")
                ?? GetMetadata(platformEvent.Metadata, "gameCategory");

            if (isOnline)
            {
                this._streamSessionTracker?.OnStreamOnline(
                    platformEvent.WorkspaceId,
                    platformEvent.PlatformId,
                    streamId,
                    categoryName,
                    title);

                await this._announcementQueueService.NotifyStreamOnlineAsync(
                    platformEvent.WorkspaceId,
                    cancellationToken).ConfigureAwait(false);
            }
            else
            {
                this._streamSessionTracker?.OnStreamOffline(
                    platformEvent.WorkspaceId,
                    platformEvent.PlatformId);

                int graceMinutes = await this.ResolvePostStreamGracePeriodMinutesAsync(cancellationToken).ConfigureAwait(false);
                await this._announcementQueueService.NotifyStreamOfflineAsync(
                    platformEvent.WorkspaceId,
                    graceMinutes,
                    cancellationToken).ConfigureAwait(false);
            }

            if (!isTest && this._countdownTimerService is not null)
            {
                _ = await this._countdownTimerService.HandlePlatformEventAsync(
                    new CountdownTimerPlatformEventRequest(
                        WorkspaceId: platformEvent.WorkspaceId,
                        PlatformId: platformEvent.PlatformId,
                        EventType: isOnline ? "stream.online" : "stream.offline",
                        OccurredAtUtc: occurredAt),
                    cancellationToken).ConfigureAwait(false);
            }

            if (this._eventBus is not null)
            {
                await this._eventBus.PublishAsync(
                    new StreamLifecycleChangedEvent(
                        platformEvent.WorkspaceId,
                        platformEvent.PlatformId,
                        platformEvent.PlatformOrigin,
                        platformEvent.ChannelId,
                        isOnline,
                        streamId,
                        title,
                        categoryId,
                        categoryName,
                        occurredAt),
                    cancellationToken).ConfigureAwait(false);
            }

            if (this._triggerDispatcher is not null && triggerId is not null)
            {
                _ = await this._triggerDispatcher.DispatchEventTriggerAsync(
                    BuildTriggerEvent(platformEvent, category, triggerId),
                    cancellationToken).ConfigureAwait(false);
            }

            return new PlatformEventProcessingResult(Accepted: true);
        }
        else if (string.Equals(category, "channel.update", StringComparison.OrdinalIgnoreCase))
        {
            string? categoryName = GetMetadata(platformEvent.Metadata, "categoryName")
                ?? GetMetadata(platformEvent.Metadata, "gameCategory");
            string? title = GetMetadata(platformEvent.Metadata, "title");

            this._streamSessionTracker?.OnChannelUpdate(
                platformEvent.WorkspaceId,
                platformEvent.PlatformId,
                categoryName,
                title);
        }
        else if (string.Equals(category, "subscribe", StringComparison.OrdinalIgnoreCase)
            || string.Equals(category, "resub", StringComparison.OrdinalIgnoreCase))
        {
            string? rawTier = GetMetadata(platformEvent.Metadata, "tier")
                ?? GetMetadata(platformEvent.Metadata, "sub_tier");

            if (this._loyaltyPointsService is not null && !string.IsNullOrWhiteSpace(platformEvent.ActorUserId))
            {
                SubscriptionTier tier = this._loyaltyPointsService.ParseSubscriptionTier(rawTier);
                bool isResub = string.Equals(category, "resub", StringComparison.OrdinalIgnoreCase);

                _ = await this._loyaltyPointsService
                    .AwardSubscriptionBonusAsync(
                        platformEvent.WorkspaceId,
                        platformEvent.PlatformId,
                        platformEvent.ActorUserId,
                        tier,
                        isResub,
                        cancellationToken)
                    .ConfigureAwait(false);
            }

            if (!isTest && this._countdownTimerService is not null)
            {
                string? recipientUserId = !string.IsNullOrWhiteSpace(platformEvent.TargetUserId)
                    ? platformEvent.TargetUserId
                    : platformEvent.ActorUserId;
                _ = await this._countdownTimerService.HandlePlatformEventAsync(
                    new CountdownTimerPlatformEventRequest(
                        WorkspaceId: platformEvent.WorkspaceId,
                        PlatformId: platformEvent.PlatformId,
                        EventType: category,
                        ActorUserId: platformEvent.ActorUserId,
                        ActorDisplayName: platformEvent.ActorDisplayName ?? platformEvent.ActorLogin,
                        TargetUserId: recipientUserId,
                        TargetDisplayName: platformEvent.TargetDisplayName ?? platformEvent.TargetLogin,
                        Tier: rawTier,
                        OccurredAtUtc: occurredAt),
                    cancellationToken).ConfigureAwait(false);
            }
        }
        else if (string.Equals(category, "gift_sub", StringComparison.OrdinalIgnoreCase))
        {
            string? rawTier = GetMetadata(platformEvent.Metadata, "tier")
                ?? GetMetadata(platformEvent.Metadata, "sub_tier");

            int giftCount = 1;
            string? rawGiftCount = GetMetadata(platformEvent.Metadata, "total")
                ?? GetMetadata(platformEvent.Metadata, "gift_count")
                ?? GetMetadata(platformEvent.Metadata, "giftCount")
                ?? GetMetadata(platformEvent.Metadata, "count");
            if (!string.IsNullOrWhiteSpace(rawGiftCount)
                && int.TryParse(rawGiftCount.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsedCount)
                && parsedCount > 0)
            {
                giftCount = parsedCount;
            }

            if (this._loyaltyPointsService is not null && !string.IsNullOrWhiteSpace(platformEvent.ActorUserId))
            {
                SubscriptionTier tier = this._loyaltyPointsService.ParseSubscriptionTier(rawTier);
                IReadOnlyList<string>? recipients = !string.IsNullOrWhiteSpace(platformEvent.TargetUserId)
                    ? [platformEvent.TargetUserId]
                    : null;

                _ = await this._loyaltyPointsService
                    .AwardGiftSubBonusAsync(
                        platformEvent.WorkspaceId,
                        platformEvent.PlatformId,
                        platformEvent.ActorUserId,
                        giftCount,
                        tier,
                        recipients,
                        cancellationToken)
                    .ConfigureAwait(false);
            }

            if (!isTest && this._countdownTimerService is not null)
            {
                _ = await this._countdownTimerService.HandlePlatformEventAsync(
                    new CountdownTimerPlatformEventRequest(
                        WorkspaceId: platformEvent.WorkspaceId,
                        PlatformId: platformEvent.PlatformId,
                        EventType: "gift_sub",
                        ActorUserId: platformEvent.ActorUserId,
                        ActorDisplayName: platformEvent.ActorDisplayName ?? platformEvent.ActorLogin,
                        TargetUserId: platformEvent.TargetUserId,
                        TargetDisplayName: platformEvent.TargetDisplayName ?? platformEvent.TargetLogin,
                        Tier: rawTier,
                        GiftCount: giftCount,
                        OccurredAtUtc: occurredAt),
                    cancellationToken).ConfigureAwait(false);
            }
        }
        else if (string.Equals(category, "cheer", StringComparison.OrdinalIgnoreCase)
            || string.Equals(category, "tip", StringComparison.OrdinalIgnoreCase)
            || string.Equals(category, "charity", StringComparison.OrdinalIgnoreCase)
            || string.Equals(category, "wishlist", StringComparison.OrdinalIgnoreCase))
        {
            if (!isTest)
            {
                await this.TryForwardMonetaryEventToCountdownTimerAsync(
                    platformEvent,
                    category,
                    triggerId,
                    occurredAt,
                    cancellationToken).ConfigureAwait(false);
            }
        }
        else if (string.Equals(category, "redemption", StringComparison.OrdinalIgnoreCase) && this._eventBus is not null)
        {
            await this._eventBus.PublishAsync(
                BuildRedemptionRequestedEvent(platformEvent, occurredAt),
                cancellationToken).ConfigureAwait(false);
        }

        // Step 3: Mandatory viewer-input alert screening with zero role bypasses.
        if (_alertCategories.Contains(category) && this._moderationService is not null)
        {
            string? actorName = platformEvent.ActorDisplayName ?? platformEvent.ActorLogin;
            string? currentGame = GetMetadata(platformEvent.Metadata, "gameCategory")
                ?? GetMetadata(platformEvent.Metadata, "categoryName");
            string? currentTitle = GetMetadata(platformEvent.Metadata, "title");

            AlertPayloadModerationResult modResult = await this._moderationService.EvaluateAlertPayloadAsync(
                platformEvent.WorkspaceId,
                actorName,
                platformEvent.ViewerMessageText,
                category,
                currentGame,
                currentTitle,
                cancellationToken).ConfigureAwait(false);

            if (!modResult.IsAllowed)
            {
                AnnouncementEnqueueRequest heldRequest = BuildAlertAnnouncementRequest(
                    platformEvent,
                    category,
                    settings?.DefaultChatSyncMode,
                    isModerationHeld: true,
                    moderationHoldReason: modResult.Reason,
                    matchedModerationRule: modResult.MatchedRuleName,
                    isTest: isTest);

                AnnouncementEnqueueResult heldEnqueueResult = await this._announcementQueueService
                    .EnqueueAsync(heldRequest, cancellationToken)
                    .ConfigureAwait(false);

                return new PlatformEventProcessingResult(
                    Accepted: false,
                    WasHeldForModeration: !heldEnqueueResult.WasDropped,
                    WasDropped: heldEnqueueResult.WasDropped,
                    AnnouncementItemId: heldEnqueueResult.ItemId,
                    AnnouncementStatus: heldEnqueueResult.Status,
                    Reason: modResult.Reason);
            }
        }

        // Step 4: Centralized actor block pre-check (Explicit Deny on ActionRunCommand).
        if (!string.IsNullOrWhiteSpace(platformEvent.ActorUserId))
        {
            PermissionEvaluationResult? permissionResult = await this.EvaluateActorRunCommandPermissionAsync(
                platformEvent,
                cancellationToken).ConfigureAwait(false);

            if (permissionResult is not null && permissionResult.EffectiveState == PermissionState.Deny)
            {
                return new PlatformEventProcessingResult(
                    Accepted: false,
                    WasBlockedByPermission: true,
                    Reason: permissionResult.Reason);
            }
        }

        // Step 5: Gift sub 4-mode debounce aggregation, ActionBlock trigger dispatch, and announcement queue handoff.
        if (string.Equals(category, "gift_sub", StringComparison.OrdinalIgnoreCase))
        {
            GiftSubAnnouncementMode mode = settings?.GiftSubAnnouncementMode ?? GiftSubAnnouncementMode.Combined;
            TimeSpan debounceWindow = TimeSpan.FromSeconds(Math.Max(1, settings?.GiftSubDebounceSeconds ?? 2));
            AnnouncementEnqueueResult? immediateEnqueueResult = null;

            GiftSubSubmissionResult submissionResult = await this._giftSubAggregator.SubmitAsync(
                platformEvent,
                mode,
                debounceWindow,
                ledgerCallback: async (evt, ct) =>
                {
                    if (this._triggerDispatcher is not null && triggerId is not null)
                    {
                        _ = await this._triggerDispatcher.DispatchEventTriggerAsync(
                            BuildTriggerEvent(evt, category, triggerId),
                            ct).ConfigureAwait(false);
                    }
                },
                announcementCallback: async (payload, ct) =>
                {
                    AnnouncementEnqueueRequest giftRequest = BuildGiftSubAnnouncementRequest(
                        payload,
                        platformEvent,
                        settings?.DefaultChatSyncMode,
                        isTest: isTest);
                    immediateEnqueueResult = await this._announcementQueueService
                        .EnqueueAsync(giftRequest, ct)
                        .ConfigureAwait(false);
                },
                cancellationToken: cancellationToken).ConfigureAwait(false);

            return new PlatformEventProcessingResult(
                Accepted: true,
                WasDropped: immediateEnqueueResult?.WasDropped ?? false,
                WasDebounced: submissionResult.BufferedForDebounce,
                AnnouncementItemId: immediateEnqueueResult?.ItemId,
                AnnouncementStatus: immediateEnqueueResult?.Status,
                Reason: immediateEnqueueResult?.DropReason);
        }

        if (this._triggerDispatcher is not null && triggerId is not null)
        {
            _ = await this._triggerDispatcher.DispatchEventTriggerAsync(
                BuildTriggerEvent(platformEvent, category, triggerId),
                cancellationToken).ConfigureAwait(false);
        }

        if (string.Equals(category, "raid", StringComparison.OrdinalIgnoreCase)
            && this._raidShoutoutService is not null
            && settings is not null
            && settings.AutoShoutoutOnRaidEnabled)
        {
            int raidViewers = ExtractRaidViewerCount(platformEvent.Metadata);
            if (raidViewers >= settings.AutoShoutoutMinRaidViewers)
            {
                string raiderLogin = !string.IsNullOrWhiteSpace(platformEvent.ActorLogin)
                    ? platformEvent.ActorLogin
                    : platformEvent.ActorDisplayName ?? platformEvent.ActorUserId ?? string.Empty;
                string raiderDisplayName = !string.IsNullOrWhiteSpace(platformEvent.ActorDisplayName)
                    ? platformEvent.ActorDisplayName
                    : raiderLogin;

                _ = await this._raidShoutoutService.ExecuteRaidAutoShoutoutAsync(
                    new RaidAutoShoutoutRequest(
                        platformEvent.WorkspaceId,
                        platformEvent.PlatformId,
                        platformEvent.ChannelId,
                        platformEvent.ChannelLogin,
                        platformEvent.ActorUserId ?? string.Empty,
                        raiderLogin,
                        raiderDisplayName,
                        raidViewers),
                    cancellationToken).ConfigureAwait(false);
            }
        }

        if (_alertCategories.Contains(category))
        {
            await this.TryPublishGoalBarUpdatedAsync(platformEvent, category, isTest, occurredAt, cancellationToken).ConfigureAwait(false);

            AnnouncementEnqueueRequest alertRequest = BuildAlertAnnouncementRequest(
                platformEvent,
                category,
                settings?.DefaultChatSyncMode,
                isModerationHeld: false,
                moderationHoldReason: null,
                matchedModerationRule: null,
                isTest: isTest);

            AnnouncementEnqueueResult enqueueResult = await this._announcementQueueService
                .EnqueueAsync(alertRequest, cancellationToken)
                .ConfigureAwait(false);

            return new PlatformEventProcessingResult(
                Accepted: !enqueueResult.WasDropped,
                WasDropped: enqueueResult.WasDropped,
                AnnouncementItemId: enqueueResult.ItemId,
                AnnouncementStatus: enqueueResult.Status,
                Reason: enqueueResult.DropReason);
        }

        return new PlatformEventProcessingResult(Accepted: true);
    }

    /// <summary>
    /// Forwards non-test <c>cheer</c>, <c>tip</c>, <c>charity</c> donation, and <c>wishlist</c> events to <see cref="ICountdownTimerService"/>.
    /// </summary>
    /// <param name="platformEvent">The normalized platform event.</param>
    /// <param name="category">The normalized event category.</param>
    /// <param name="triggerId">The resolved trigger identifier.</param>
    /// <param name="occurredAt">The resolved event timestamp.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous forwarding operation.</returns>
    private async ValueTask TryForwardMonetaryEventToCountdownTimerAsync(
        NormalizedPlatformEvent platformEvent,
        string category,
        string? triggerId,
        DateTimeOffset occurredAt,
        CancellationToken cancellationToken)
    {
        if (this._countdownTimerService is null)
        {
            return;
        }

        string? rawAmount;
        string? currency = null;
        string? subEventType = null;
        string timerEventType;

        if (string.Equals(category, "cheer", StringComparison.OrdinalIgnoreCase))
        {
            rawAmount = GetMetadata(platformEvent.Metadata, "bits")
                ?? GetMetadata(platformEvent.Metadata, "amount");
            timerEventType = "cheer";
        }
        else if (string.Equals(category, "tip", StringComparison.OrdinalIgnoreCase))
        {
            rawAmount = GetMetadata(platformEvent.Metadata, "amount")
                ?? GetMetadata(platformEvent.Metadata, "rawAmount");
            currency = GetMetadata(platformEvent.Metadata, "currency") ?? "USD";
            subEventType = GetMetadata(platformEvent.Metadata, "tipKind")
                ?? GetMetadata(platformEvent.Metadata, "subType");
            timerEventType = "tip";
        }
        else if (string.Equals(category, "charity", StringComparison.OrdinalIgnoreCase)
            && string.Equals(triggerId, BuiltInTriggerIds.CharityDonation, StringComparison.Ordinal))
        {
            rawAmount = GetMetadata(platformEvent.Metadata, "amount")
                ?? GetMetadata(platformEvent.Metadata, "rawAmount");
            currency = GetMetadata(platformEvent.Metadata, "currency") ?? "USD";
            timerEventType = "charity";
        }
        else if (string.Equals(category, "wishlist", StringComparison.OrdinalIgnoreCase))
        {
            rawAmount = GetMetadata(platformEvent.Metadata, "amount")
                ?? GetMetadata(platformEvent.Metadata, "rawAmount");
            currency = GetMetadata(platformEvent.Metadata, "currency") ?? "USD";
            timerEventType = string.Equals(triggerId, BuiltInTriggerIds.WishlistContribution, StringComparison.Ordinal)
                ? "wishlist_contribution"
                : "wishlist";
        }
        else
        {
            return;
        }

        decimal? parsedAmount = TryParseInvariantDecimal(rawAmount);
        if (!parsedAmount.HasValue)
        {
            return;
        }

        _ = await this._countdownTimerService.HandlePlatformEventAsync(
            new CountdownTimerPlatformEventRequest(
                WorkspaceId: platformEvent.WorkspaceId,
                PlatformId: platformEvent.PlatformId,
                EventType: timerEventType,
                SubEventType: subEventType,
                ActorUserId: platformEvent.ActorUserId,
                ActorDisplayName: platformEvent.ActorDisplayName ?? platformEvent.ActorLogin,
                Amount: parsedAmount.Value,
                Currency: currency,
                OccurredAtUtc: occurredAt),
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Resolves the instance-wide post-stream grace period in minutes, falling back to 30 when unavailable.
    /// </summary>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The grace period duration in minutes.</returns>
    private async ValueTask<int> ResolvePostStreamGracePeriodMinutesAsync(CancellationToken cancellationToken)
    {
        if (this._instanceSettingsService is null)
        {
            return _defaultPostStreamGraceMinutes;
        }

        InstanceSettings? instanceSettings = await this._instanceSettingsService.GetAsync(cancellationToken).ConfigureAwait(false);
        return instanceSettings?.PostStreamGracePeriodMinutes ?? _defaultPostStreamGraceMinutes;
    }

    /// <summary>
    /// Evaluates <see cref="BuiltInPermissionKeys.ActionRunCommand"/> for an identified event actor.
    /// </summary>
    /// <param name="platformEvent">The inbound event containing the actor identity.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The <see cref="PermissionEvaluationResult"/>, or <see langword="null"/> if no permission service is registered.</returns>
    private async ValueTask<PermissionEvaluationResult?> EvaluateActorRunCommandPermissionAsync(
        NormalizedPlatformEvent platformEvent,
        CancellationToken cancellationToken)
    {
        PlatformUserIdentity actorIdentity = BuildActorIdentity(platformEvent);

        if (this._permissionServiceOverride is not null)
        {
            return await this._permissionServiceOverride
                .EvaluateAsync(platformEvent.WorkspaceId, actorIdentity, BuiltInPermissionKeys.ActionRunCommand, cancellationToken)
                .ConfigureAwait(false);
        }

        if (this._scopeFactory is null)
        {
            return null;
        }

        AsyncServiceScope scope = this._scopeFactory.CreateAsyncScope();
        await using (scope.ConfigureAwait(false))
        {
            IPermissionService? permissionService = scope.ServiceProvider.GetService<IPermissionService>();
            return permissionService is null
                ? null
                : await permissionService
                .EvaluateAsync(platformEvent.WorkspaceId, actorIdentity, BuiltInPermissionKeys.ActionRunCommand, cancellationToken)
                .ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Builds a <see cref="PlatformUserIdentity"/> from a normalized platform event.
    /// </summary>
    /// <param name="platformEvent">The normalized platform event.</param>
    /// <returns>The constructed <see cref="PlatformUserIdentity"/>.</returns>
    private static PlatformUserIdentity BuildActorIdentity(NormalizedPlatformEvent platformEvent)
    {
        PlatformUserDesignations designations = PlatformUserDesignations.None;
        string? rawDesignations = GetMetadata(platformEvent.Metadata, "actorDesignations");
        if (!string.IsNullOrWhiteSpace(rawDesignations)
            && Enum.TryParse(rawDesignations, ignoreCase: true, out PlatformUserDesignations parsed))
        {
            designations = parsed;
        }

        string username = !string.IsNullOrWhiteSpace(platformEvent.ActorLogin)
            ? platformEvent.ActorLogin
            : platformEvent.ActorDisplayName ?? platformEvent.ActorUserId ?? string.Empty;

        return new PlatformUserIdentity(
            platformEvent.PlatformId,
            platformEvent.ActorUserId ?? string.Empty,
            username,
            designations);
    }

    /// <summary>
    /// Maps an arbitrary platform event type string to a canonical event category and optional <see cref="BuiltInTriggerIds"/> constant.
    /// </summary>
    /// <param name="eventType">The raw event type string.</param>
    /// <returns>A tuple of normalized category and matching trigger identifier.</returns>
    [SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase", Justification = "StreamActions normalizes event categories to lowercase invariant.")]
    private static (string Category, string? TriggerId) NormalizeEventCategory(string eventType)
    {
        string normalized = eventType.Trim().ToLowerInvariant();
        return normalized switch
        {
            "follow" or "core.stream.follow" or "channel.follow" => ("follow", BuiltInTriggerIds.Follow),
            "subscribe" or "subscription" or "core.stream.subscription" or "channel.subscribe" => ("subscribe", BuiltInTriggerIds.Subscription),
            "resub" or "resubscription" or "channel.subscription.message" => ("resub", BuiltInTriggerIds.Subscription),
            "gift_sub" or "giftsub" or "core.stream.gift_sub" or "channel.subscription.gift" => ("gift_sub", BuiltInTriggerIds.GiftSub),
            "cheer" or "bits" or "core.stream.cheer" or "channel.cheer" => ("cheer", BuiltInTriggerIds.Cheer),
            "tip" or "donation" or "core.stream.tip" => ("tip", BuiltInTriggerIds.Tip),
            "raid" or "core.stream.raid" or "channel.raid" => ("raid", BuiltInTriggerIds.Raid),
            "redemption" or "channel_point_redemption" or "core.stream.redemption" or "channel.channel_points_custom_reward_redemption.add" => ("redemption", BuiltInTriggerIds.ChannelPointRedemption),
            "walk_on" or "walkon" => ("walk_on", null),
            "stream.online" or "core.stream.online" => ("stream.online", BuiltInTriggerIds.StreamOnline),
            "stream.offline" or "core.stream.offline" => ("stream.offline", BuiltInTriggerIds.StreamOffline),
            "channel.update" or "channelupdate" or "core.stream.channel_update" => ("channel.update", BuiltInTriggerIds.ChannelUpdate),
            "charity" or "charity_donation" or "charity.donate" or "channel.charity_campaign.donate" or "core.stream.charity_donation" => ("charity", BuiltInTriggerIds.CharityDonation),
            "charity_milestone" or "charity.milestone" or "charity.progress" or "channel.charity_campaign.progress" or "core.stream.charity_milestone" => ("charity", BuiltInTriggerIds.CharityMilestone),
            "charity_poll_update" or "charity.poll" or "core.stream.charity_poll_update" => ("charity", BuiltInTriggerIds.CharityPollUpdate),
            "charity_reward_claimed" or "charity.reward" or "core.stream.charity_reward_claimed" => ("charity", BuiltInTriggerIds.CharityRewardClaimed),
            "merch" or "merch_order" or "core.stream.merch_order" => ("merch", BuiltInTriggerIds.MerchOrder),
            "wishlist" or "wishlist_gift" or "core.stream.wishlist_gift" => ("wishlist", BuiltInTriggerIds.WishlistGift),
            "wishlist_contribution" or "core.stream.wishlist_contribution" => ("wishlist", BuiltInTriggerIds.WishlistContribution),
            "membership" or "external_membership" => ("membership", BuiltInTriggerIds.Subscription),
            "social_post" or "social.post" or "core.social.post" => ("social", BuiltInTriggerIds.SocialPost),
            "social_mention" or "social.mention" or "core.social.mention" => ("social", BuiltInTriggerIds.SocialMention),
            "social_repost" or "social.repost" or "core.social.repost" => ("social", BuiltInTriggerIds.SocialRepost),
            _ => (normalized, null),
        };
    }

    /// <summary>
    /// Builds an <see cref="ActionBlockTriggerEvent"/> populated with standard trigger output variables.
    /// </summary>
    /// <param name="platformEvent">The normalized platform event.</param>
    /// <param name="category">The normalized event category.</param>
    /// <param name="triggerId">The target trigger identifier.</param>
    /// <returns>An <see cref="ActionBlockTriggerEvent"/> ready for dispatch.</returns>
    private static ActionBlockTriggerEvent BuildTriggerEvent(
        NormalizedPlatformEvent platformEvent,
        string category,
        string triggerId)
    {
        Dictionary<string, string> payload = new(StringComparer.OrdinalIgnoreCase);

        if (platformEvent.Metadata is not null)
        {
            foreach (KeyValuePair<string, string> kvp in platformEvent.Metadata)
            {
                payload[kvp.Key] = kvp.Value;
            }
        }

        string actorLogin = platformEvent.ActorLogin ?? platformEvent.ActorDisplayName ?? string.Empty;
        string actorDisplay = platformEvent.ActorDisplayName ?? platformEvent.ActorLogin ?? string.Empty;
        string recipientLogin = platformEvent.TargetLogin ?? platformEvent.TargetDisplayName ?? string.Empty;

        payload["platformId"] = platformEvent.PlatformId;

        switch (category)
        {
            case "follow":
                payload["followerLogin"] = actorLogin;
                payload["followerDisplayName"] = actorDisplay;
                break;

            case "subscribe":
            case "resub":
            case "membership":
                payload["subscriberLogin"] = actorLogin;
                payload["subscriberDisplayName"] = actorDisplay;
                _ = payload.TryAdd("tier", "1");
                _ = payload.TryAdd("cumulativeMonths", "1");
                _ = payload.TryAdd("streakMonths", "1");
                _ = payload.TryAdd("isGift", "false");
                if (platformEvent.ViewerMessageText is not null)
                {
                    payload["message"] = platformEvent.ViewerMessageText;
                }

                break;

            case "gift_sub":
                payload["gifterLogin"] = actorLogin;
                payload["gifterDisplayName"] = actorDisplay;
                payload["recipientLogin"] = recipientLogin;
                _ = payload.TryAdd("tier", "1");
                _ = payload.TryAdd("giftCount", "1");
                break;

            case "cheer":
                payload["cheererLogin"] = actorLogin;
                payload["cheererDisplayName"] = actorDisplay;
                _ = payload.TryAdd("bits", "0");
                if (platformEvent.ViewerMessageText is not null)
                {
                    payload["message"] = platformEvent.ViewerMessageText;
                }

                break;

            case "tip":
                payload["donorName"] = actorDisplay;
                _ = payload.TryAdd("amount", "0");
                _ = payload.TryAdd("currency", "USD");
                if (platformEvent.ViewerMessageText is not null)
                {
                    payload["message"] = platformEvent.ViewerMessageText;
                }

                break;

            case "raid":
                payload["raiderLogin"] = actorLogin;
                payload["raiderDisplayName"] = actorDisplay;
                _ = payload.TryAdd("viewerCount", "0");
                break;

            case "redemption":
                payload["redeemerLogin"] = actorLogin;
                payload["redeemerDisplayName"] = actorDisplay;
                _ = payload.TryAdd("rewardId", string.Empty);
                _ = payload.TryAdd("rewardTitle", string.Empty);
                if (platformEvent.ViewerMessageText is not null)
                {
                    payload["userInput"] = platformEvent.ViewerMessageText;
                }

                break;

            case "charity":
                if (!string.IsNullOrWhiteSpace(actorDisplay))
                {
                    _ = payload.TryAdd("donorName", actorDisplay);
                }

                if (platformEvent.ViewerMessageText is not null)
                {
                    payload["message"] = platformEvent.ViewerMessageText;
                }

                break;

            case "merch":
                if (!string.IsNullOrWhiteSpace(actorDisplay))
                {
                    _ = payload.TryAdd("donorName", actorDisplay);
                }

                if (platformEvent.ViewerMessageText is not null)
                {
                    payload["message"] = platformEvent.ViewerMessageText;
                }

                break;

            case "wishlist":
                if (!string.IsNullOrWhiteSpace(actorDisplay))
                {
                    _ = payload.TryAdd("donorName", actorDisplay);
                }

                if (platformEvent.ViewerMessageText is not null)
                {
                    payload["message"] = platformEvent.ViewerMessageText;
                }

                break;

            case "social":
                _ = payload.TryAdd("platform", platformEvent.PlatformId);
                if (!string.IsNullOrWhiteSpace(actorDisplay))
                {
                    _ = payload.TryAdd("authorName", actorDisplay);
                }

                if (platformEvent.ViewerMessageText is not null)
                {
                    payload["text"] = platformEvent.ViewerMessageText;
                }

                break;

            default:
                break;
        }

        PlatformUserIdentity? actorIdentity = !string.IsNullOrWhiteSpace(platformEvent.ActorUserId)
            ? BuildActorIdentity(platformEvent)
            : null;

        return new ActionBlockTriggerEvent(
            platformEvent.WorkspaceId,
            triggerId,
            platformEvent.PlatformId,
            platformEvent.ChannelId,
            platformEvent.ChannelLogin,
            actorIdentity,
            Message: null,
            payload);
    }

    /// <summary>
    /// Builds a <see cref="ChannelPointRedemptionRequestedEvent"/> from a normalized redemption event.
    /// </summary>
    /// <param name="platformEvent">The normalized platform event.</param>
    /// <param name="occurredAt">The resolved event timestamp.</param>
    /// <returns>A <see cref="ChannelPointRedemptionRequestedEvent"/>.</returns>
    private static ChannelPointRedemptionRequestedEvent BuildRedemptionRequestedEvent(
        NormalizedPlatformEvent platformEvent,
        DateTimeOffset occurredAt)
    {
        long cost = 0;
        string? rawCost = GetMetadata(platformEvent.Metadata, "rewardCost");
        if (!string.IsNullOrWhiteSpace(rawCost))
        {
            _ = long.TryParse(rawCost, NumberStyles.Integer, CultureInfo.InvariantCulture, out cost);
        }

        return new ChannelPointRedemptionRequestedEvent(
            platformEvent.WorkspaceId,
            platformEvent.PlatformId,
            platformEvent.ChannelId,
            GetMetadata(platformEvent.Metadata, "redemptionId") ?? platformEvent.MessageId,
            GetMetadata(platformEvent.Metadata, "rewardId") ?? string.Empty,
            GetMetadata(platformEvent.Metadata, "rewardTitle") ?? "Reward",
            cost,
            GetMetadata(platformEvent.Metadata, "rewardPrompt"),
            platformEvent.ActorUserId ?? string.Empty,
            platformEvent.ActorLogin ?? string.Empty,
            platformEvent.ActorDisplayName ?? platformEvent.ActorLogin ?? string.Empty,
            platformEvent.ViewerMessageText,
            occurredAt);
    }

    /// <summary>
    /// Builds an <see cref="AnnouncementEnqueueRequest"/> from a normalized alert event.
    /// </summary>
    /// <param name="platformEvent">The source platform event.</param>
    /// <param name="category">The normalized event category.</param>
    /// <param name="defaultChatSyncMode">Optional default chat sync mode from workspace settings.</param>
    /// <param name="isModerationHeld">Whether the payload failed moderation screening.</param>
    /// <param name="moderationHoldReason">Optional moderation hold reason.</param>
    /// <param name="matchedModerationRule">Optional matched moderation rule name.</param>
    /// <param name="isTest">Whether the event is a synthetic test event that must bypass queue persistence.</param>
    /// <returns>An <see cref="AnnouncementEnqueueRequest"/>.</returns>
    private static AnnouncementEnqueueRequest BuildAlertAnnouncementRequest(
        NormalizedPlatformEvent platformEvent,
        string category,
        AnnouncementChatSyncMode? defaultChatSyncMode,
        bool isModerationHeld,
        string? moderationHoldReason,
        string? matchedModerationRule,
        bool isTest)
    {
        AnnouncementChatSyncMode? syncMode = ParseChatSyncMode(GetMetadata(platformEvent.Metadata, "chatSyncMode"))
            ?? defaultChatSyncMode;
        string? independentChannel = GetMetadata(platformEvent.Metadata, "independentChatChannelId");
        string? overlayFile = GetMetadata(platformEvent.Metadata, "overlayFile");
        string defaultText = FormatDefaultAlertMessage(platformEvent, category);
        string? overlayMessage = GetMetadata(platformEvent.Metadata, "overlayMessage") ?? defaultText;
        string? chatMessage = GetMetadata(platformEvent.Metadata, "chatMessage") ?? defaultText;
        bool keepAcrossStreams = !isModerationHeld
            && !isTest
            && string.Equals(GetMetadata(platformEvent.Metadata, "keepAcrossStreams"), "true", StringComparison.OrdinalIgnoreCase);

        return new AnnouncementEnqueueRequest(
            platformEvent.WorkspaceId,
            platformEvent.PlatformId,
            platformEvent.ChannelId,
            category,
            ChannelName: platformEvent.ChannelLogin,
            ActorUserId: platformEvent.ActorUserId,
            ActorDisplayName: platformEvent.ActorDisplayName ?? platformEvent.ActorLogin,
            ViewerMessageText: platformEvent.ViewerMessageText,
            OverlayMessage: overlayMessage,
            OverlayFile: overlayFile,
            ChatMessageText: chatMessage,
            ChatSyncMode: syncMode,
            IndependentChatChannelId: independentChannel,
            IsModerationHeld: isModerationHeld,
            ModerationHoldReason: moderationHoldReason,
            MatchedModerationRule: matchedModerationRule,
            KeepAcrossStreams: keepAcrossStreams,
            OccurredAtUtc: platformEvent.OccurredAtUtc,
            Metadata: platformEvent.Metadata,
            IsTest: isTest);
    }

    /// <summary>
    /// Builds an <see cref="AnnouncementEnqueueRequest"/> from a debounced <see cref="GiftSubAnnouncementPayload"/>.
    /// </summary>
    /// <param name="payload">The emitted gift subscription announcement payload.</param>
    /// <param name="sourceEvent">The representative normalized platform event.</param>
    /// <param name="defaultChatSyncMode">Optional default chat sync mode from workspace settings.</param>
    /// <param name="isTest">Whether the event is a synthetic test event that must bypass queue persistence.</param>
    /// <returns>An <see cref="AnnouncementEnqueueRequest"/>.</returns>
    private static AnnouncementEnqueueRequest BuildGiftSubAnnouncementRequest(
        GiftSubAnnouncementPayload payload,
        NormalizedPlatformEvent sourceEvent,
        AnnouncementChatSyncMode? defaultChatSyncMode,
        bool isTest)
    {
        AnnouncementChatSyncMode? syncMode = ParseChatSyncMode(GetMetadata(payload.Metadata, "chatSyncMode"))
            ?? defaultChatSyncMode;
        string? independentChannel = GetMetadata(payload.Metadata, "independentChatChannelId");
        string? overlayFile = GetMetadata(payload.Metadata, "overlayFile");

        return new AnnouncementEnqueueRequest(
            payload.WorkspaceId,
            payload.PlatformId,
            payload.ChannelId,
            "gift_sub",
            ChannelName: payload.ChannelLogin,
            ActorUserId: payload.GifterUserId,
            ActorDisplayName: payload.GifterDisplayName,
            ViewerMessageText: sourceEvent.ViewerMessageText,
            OverlayMessage: payload.AnnouncementMessage,
            OverlayFile: overlayFile,
            ChatMessageText: payload.AnnouncementMessage,
            ChatSyncMode: syncMode,
            IndependentChatChannelId: independentChannel,
            IsModerationHeld: false,
            KeepAcrossStreams: false,
            OccurredAtUtc: payload.OccurredAtUtc,
            Metadata: payload.Metadata,
            IsTest: isTest);
    }

    /// <summary>
    /// Publishes an <see cref="OverlayGoalBarUpdatedEvent"/> onto <see cref="IEventBus"/> for clean
    /// <c>tip</c>, <c>charity</c>, and <c>membership</c> events carrying a numeric progress or amount value.
    /// </summary>
    /// <param name="platformEvent">The normalized platform event.</param>
    /// <param name="category">The normalized event category.</param>
    /// <param name="isTest">Whether the event originated from a synthetic test dispatch.</param>
    /// <param name="occurredAt">The resolved event timestamp.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous publish.</returns>
    private async ValueTask TryPublishGoalBarUpdatedAsync(
        NormalizedPlatformEvent platformEvent,
        string category,
        bool isTest,
        DateTimeOffset occurredAt,
        CancellationToken cancellationToken)
    {
        if (this._eventBus is null)
        {
            return;
        }

        string? goalType = category switch
        {
            "tip" => "tips",
            "charity" => "charity",
            "membership" => "memberships",
            _ => null,
        };

        if (goalType is null)
        {
            return;
        }

        decimal? currentValue = TryParseInvariantDecimal(GetMetadata(platformEvent.Metadata, "currentAmount"))
            ?? TryParseInvariantDecimal(GetMetadata(platformEvent.Metadata, "amount"))
            ?? TryParseInvariantDecimal(GetMetadata(platformEvent.Metadata, "rawAmount"));

        if (!currentValue.HasValue)
        {
            return;
        }

        decimal? targetValue = TryParseInvariantDecimal(GetMetadata(platformEvent.Metadata, "targetAmount"))
            ?? TryParseInvariantDecimal(GetMetadata(platformEvent.Metadata, "goalAmount"));
        string? currency = GetMetadata(platformEvent.Metadata, "currency");
        string? sourceProvider = GetMetadata(platformEvent.Metadata, "provider") ?? platformEvent.PlatformId;

        await this._eventBus.PublishAsync(
            new OverlayGoalBarUpdatedEvent(
                platformEvent.WorkspaceId,
                goalType,
                currentValue.Value,
                targetValue,
                currency,
                sourceProvider,
                isTest,
                occurredAt),
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Formats a default alert announcement message for a normalized event when no explicit override was provided.
    /// </summary>
    /// <param name="platformEvent">The normalized event.</param>
    /// <param name="category">The normalized event category.</param>
    /// <returns>A formatted alert summary message.</returns>
    private static string FormatDefaultAlertMessage(NormalizedPlatformEvent platformEvent, string category)
    {
        string actor = platformEvent.ActorDisplayName ?? platformEvent.ActorLogin ?? "Someone";
        string suffix = string.IsNullOrWhiteSpace(platformEvent.ViewerMessageText)
            ? string.Empty
            : $": {platformEvent.ViewerMessageText}";

        return category switch
        {
            "follow" => $"{actor} just followed!",
            "subscribe" => $"{actor} just subscribed!{suffix}",
            "resub" => $"{actor} resubscribed!{suffix}",
            "cheer" => $"{actor} cheered!{suffix}",
            "tip" => $"{actor} sent a tip!{suffix}",
            "membership" => $"{actor} joined as a member!{suffix}",
            "charity" => $"{actor} supported the charity campaign!{suffix}",
            "merch" => $"{actor} placed a merch order!{suffix}",
            "wishlist" => $"{actor} sent a wishlist gift!{suffix}",
            "raid" => $"{actor} is raiding!{suffix}",
            "redemption" => $"{actor} redeemed a reward!{suffix}",
            "walk_on" => $"{actor} arrived!{suffix}",
            _ => $"{actor} triggered {category}!{suffix}",
        };
    }

    /// <summary>
    /// Parses an optional <see cref="AnnouncementChatSyncMode"/> from string metadata.
    /// </summary>
    /// <param name="rawMode">The raw mode string.</param>
    /// <returns>The parsed <see cref="AnnouncementChatSyncMode"/>, or <see langword="null"/> if absent or invalid.</returns>
    private static AnnouncementChatSyncMode? ParseChatSyncMode(string? rawMode) =>
        !string.IsNullOrWhiteSpace(rawMode) && Enum.TryParse(rawMode, ignoreCase: true, out AnnouncementChatSyncMode parsed)
            ? parsed
            : null;

    /// <summary>
    /// Extracts the incoming raid viewer count from event metadata, defaulting to <c>0</c>.
    /// </summary>
    /// <param name="metadata">Optional event metadata.</param>
    /// <returns>The parsed non-negative raid viewer count.</returns>
    private static int ExtractRaidViewerCount(IReadOnlyDictionary<string, string>? metadata)
    {
        string? raw = GetMetadata(metadata, "viewerCount") ?? GetMetadata(metadata, "viewers");
        return !string.IsNullOrWhiteSpace(raw)
            && int.TryParse(raw.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed)
            && parsed >= 0
            ? parsed
            : 0;
    }

    /// <summary>
    /// Parses a decimal value using <see cref="CultureInfo.InvariantCulture"/>.
    /// </summary>
    /// <param name="rawValue">The raw numeric string.</param>
    /// <returns>The parsed decimal when valid; otherwise, <see langword="null"/>.</returns>
    private static decimal? TryParseInvariantDecimal(string? rawValue) =>
        !string.IsNullOrWhiteSpace(rawValue)
        && decimal.TryParse(rawValue.Trim(), NumberStyles.Number, CultureInfo.InvariantCulture, out decimal parsed)
            ? parsed
            : null;

    /// <summary>
    /// Retrieves a metadata value by key if present.
    /// </summary>
    /// <param name="metadata">The metadata dictionary.</param>
    /// <param name="key">The metadata key.</param>
    /// <returns>The value if present; otherwise, <see langword="null"/>.</returns>
    private static string? GetMetadata(IReadOnlyDictionary<string, string>? metadata, string key) =>
        metadata is not null && metadata.TryGetValue(key, out string? value) ? value : null;
}
