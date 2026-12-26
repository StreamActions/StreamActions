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
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using StreamActions.Core.Entities.Features;
using StreamActions.Core.Entities.Workspaces;
using StreamActions.Core.Moderation;
using StreamActions.Core.Workspaces;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text.Json;

namespace StreamActions.Database.Services;

/// <summary>
/// EF Core-persisted implementation of <see cref="IAnnouncementQueueService"/> managing composable holds,
/// mandatory alert moderation screening, fail-closed moderation holds, pre-air review delays, sequential playback drain,
/// overflow eviction/coalescing, and offline grace expiration.
/// </summary>
public sealed partial class DatabaseAnnouncementQueueService : IAnnouncementQueueService, IDisposable
{
    /// <summary>
    /// Default normalized channel name used when no channel scope is specified.
    /// </summary>
    private const string _defaultChannelName = "default";

    /// <summary>
    /// Synthetic channel-name prefix used to persist <see cref="AnnouncementHoldScope.FollowAlerts"/> holds.
    /// </summary>
    private const string _followScopePrefix = "__follow__:";

    /// <summary>
    /// Metadata key indicating that an item has already passed moderation screening upstream.
    /// </summary>
    private const string _moderationScreenedMetadataKey = "moderation_screened";

    /// <summary>
    /// Shared JSON serializer options for persisted payload and metadata columns.
    /// </summary>
    private static readonly JsonSerializerOptions _jsonOptions = new(JsonSerializerDefaults.Web);

    /// <summary>
    /// Database context factory for queue state and item persistence.
    /// </summary>
    private readonly IDbContextFactory<StreamActionsDbContext> _dbContextFactory;

    /// <summary>
    /// Optional overlay alert dispatcher for overlay media and text presentation.
    /// </summary>
    private readonly IOverlayAlertDispatcher? _overlayDispatcher;

    /// <summary>
    /// Optional outbound chat dispatcher for coupled, overlay-only, and independent chat messages.
    /// </summary>
    private readonly IOutboundChatDispatcher? _outboundChatDispatcher;

    /// <summary>
    /// Optional moderation service used for mandatory zero-bypass viewer-input screening.
    /// </summary>
    private readonly IModerationService? _moderationService;

    /// <summary>
    /// Optional audit log service recording moderation override approvals and rejections.
    /// </summary>
    private readonly IAuditLogService? _auditLogService;

    /// <summary>
    /// Optional DI scope factory used to resolve scoped services such as <see cref="IPermissionService"/>.
    /// </summary>
    private readonly IServiceScopeFactory? _scopeFactory;

    /// <summary>
    /// Time provider driving TTLs, review delays, timed manual pauses, and inter-alert pacing.
    /// </summary>
    private readonly TimeProvider _timeProvider;

    /// <summary>
    /// Logger for queue dispatch and persistence diagnostics.
    /// </summary>
    private readonly ILogger<DatabaseAnnouncementQueueService> _logger;

    /// <summary>
    /// Optional in-process event bus publishing <see cref="AnnouncementQueueUpdatedEvent"/>, <see cref="ClusterAnnouncementQueueChangedEvent"/>, and <see cref="ModerationEvent"/> notifications.
    /// </summary>
    private readonly IEventBus? _eventBus;

    /// <summary>
    /// Optional node topology providing the instance identifier for <see cref="ClusterAnnouncementQueueChangedEvent"/> notifications.
    /// </summary>
    private readonly INodeTopology? _nodeTopology;

    /// <summary>
    /// Async synchronization gate serializing queue state mutations and DB writes.
    /// </summary>
    private readonly SemaphoreSlim _gate = new(1, 1);

    /// <summary>
    /// Tracks whether this instance has been disposed.
    /// </summary>
    private int _disposed;

    /// <summary>
    /// Initializes a new instance of the <see cref="DatabaseAnnouncementQueueService"/> class.
    /// </summary>
    /// <param name="dbContextFactory">The EF Core database context factory.</param>
    /// <param name="overlayDispatcher">Optional overlay alert dispatcher.</param>
    /// <param name="outboundChatDispatcher">Optional outbound chat dispatcher.</param>
    /// <param name="moderationService">Optional moderation service for mandatory viewer-input screening.</param>
    /// <param name="auditLogService">Optional audit log service for moderation override auditing.</param>
    /// <param name="scopeFactory">Optional DI scope factory for resolving scoped services.</param>
    /// <param name="timeProvider">Optional time provider; defaults to <see cref="TimeProvider.System"/>.</param>
    /// <param name="logger">Optional logger instance.</param>
    /// <param name="eventBus">Optional in-process event bus.</param>
    /// <param name="nodeTopology">Optional active node topology for cross-node change origin tagging.</param>
    public DatabaseAnnouncementQueueService(
        IDbContextFactory<StreamActionsDbContext> dbContextFactory,
        IOverlayAlertDispatcher? overlayDispatcher = null,
        IOutboundChatDispatcher? outboundChatDispatcher = null,
        IModerationService? moderationService = null,
        IAuditLogService? auditLogService = null,
        IServiceScopeFactory? scopeFactory = null,
        TimeProvider? timeProvider = null,
        ILogger<DatabaseAnnouncementQueueService>? logger = null,
        IEventBus? eventBus = null,
        INodeTopology? nodeTopology = null)
    {
        ArgumentNullException.ThrowIfNull(dbContextFactory);

        this._dbContextFactory = dbContextFactory;
        this._overlayDispatcher = overlayDispatcher;
        this._outboundChatDispatcher = outboundChatDispatcher;
        this._moderationService = moderationService;
        this._auditLogService = auditLogService;
        this._scopeFactory = scopeFactory;
        this._timeProvider = timeProvider ?? TimeProvider.System;
        this._logger = logger ?? NullLogger<DatabaseAnnouncementQueueService>.Instance;
        this._eventBus = eventBus;
        this._nodeTopology = nodeTopology;
    }

    /// <inheritdoc />
    public async ValueTask SetHoldReasonAsync(
        Guid workspaceId,
        QueuePauseReason reason,
        AnnouncementHoldScope scope = AnnouncementHoldScope.All,
        string? channelName = null,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref this._disposed) != 0, this);
        cancellationToken.ThrowIfCancellationRequested();

        if (reason == QueuePauseReason.None)
        {
            return;
        }

        DateTimeOffset now = this._timeProvider.GetUtcNow();
        string stateKey = BuildHoldStateKey(scope, channelName);
        bool changed = false;

        await this._gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
            await using (db.ConfigureAwait(false))
            {
                WorkspaceAnnouncementQueueState state = await GetOrCreateTrackedStateAsync(db, workspaceId, stateKey, now, cancellationToken).ConfigureAwait(false);
                QueuePauseReason updated = state.ActivePauseReasons | reason;
                if (updated != state.ActivePauseReasons)
                {
                    state.ActivePauseReasons = updated;
                    state.UpdatedAtUtc = now;
                    changed = true;
                    _ = await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
                }
            }
        }
        finally
        {
            _ = this._gate.Release();
        }

        if (changed)
        {
            await this.PublishQueueUpdatedAsync(workspaceId, now, cancellationToken, "pause", stateKey).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public async ValueTask ClearHoldReasonAsync(
        Guid workspaceId,
        QueuePauseReason reason,
        AnnouncementHoldScope scope = AnnouncementHoldScope.All,
        string? channelName = null,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref this._disposed) != 0, this);
        cancellationToken.ThrowIfCancellationRequested();

        if (reason == QueuePauseReason.None)
        {
            return;
        }

        DateTimeOffset now = this._timeProvider.GetUtcNow();
        string stateKey = BuildHoldStateKey(scope, channelName);
        List<DispatchWorkItem> toDispatch = [];
        List<OutboundChatMessage> immediateChats = [];
        bool changed = false;

        await this._gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
            await using (db.ConfigureAwait(false))
            {
                List<WorkspaceAnnouncementQueueState> states = await db.WorkspaceAnnouncementQueueStates
                    .AsTracking()
                    .Where(x => x.WorkspaceId == workspaceId)
                    .ToListAsync(cancellationToken)
                    .ConfigureAwait(false);

                WorkspaceAnnouncementQueueState? targetState = states.FirstOrDefault(x => string.Equals(x.ChannelName, stateKey, StringComparison.Ordinal));
                if (targetState is not null)
                {
                    QueuePauseReason updated = targetState.ActivePauseReasons & ~reason;
                    if (updated != targetState.ActivePauseReasons)
                    {
                        targetState.ActivePauseReasons = updated;
                        targetState.UpdatedAtUtc = now;
                        changed = true;
                    }

                    if ((reason & QueuePauseReason.Manual) != 0 && targetState.ManualPausedUntilUtc is not null)
                    {
                        targetState.ManualPausedUntilUtc = null;
                        targetState.UpdatedAtUtc = now;
                        changed = true;
                    }
                }

                List<WorkspaceAnnouncementQueueItem> items = await LoadTrackedItemsAsync(db, workspaceId, cancellationToken).ConfigureAwait(false);
                if (ApplyStateAndItemExpirations(states, items, now, immediateChats) > 0)
                {
                    changed = true;
                }

                if (CollectEligibleQueuedItems(states, items, now, toDispatch) > 0)
                {
                    changed = true;
                }

                if (changed)
                {
                    _ = await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
                }
            }
        }
        finally
        {
            _ = this._gate.Release();
        }

        await this.ExecuteDispatchesAsync(toDispatch, immediateChats, cancellationToken).ConfigureAwait(false);

        if (changed)
        {
            await this.PublishQueueUpdatedAsync(workspaceId, now, cancellationToken, "resume", stateKey).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public async ValueTask<QueuePauseReason> GetActiveHoldReasonsAsync(
        Guid workspaceId,
        AnnouncementHoldScope scope = AnnouncementHoldScope.All,
        string? channelName = null,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref this._disposed) != 0, this);
        cancellationToken.ThrowIfCancellationRequested();

        string normalizedChannel = NormalizeChannelName(channelName);

        await this._gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
            await using (db.ConfigureAwait(false))
            {
                List<WorkspaceAnnouncementQueueState> states = await db.WorkspaceAnnouncementQueueStates
                    .Where(x => x.WorkspaceId == workspaceId)
                    .ToListAsync(cancellationToken)
                    .ConfigureAwait(false);

                return ComputeEffectiveHolds(states, scope, normalizedChannel);
            }
        }
        finally
        {
            _ = this._gate.Release();
        }
    }

    /// <inheritdoc />
    public async ValueTask<AnnouncementEnqueueResult> EnqueueAsync(
        AnnouncementEnqueueRequest request,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref this._disposed) != 0, this);
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.PlatformId);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.ChannelId);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.EventCategory);
        cancellationToken.ThrowIfCancellationRequested();

        DateTimeOffset now = this._timeProvider.GetUtcNow();
        Guid itemId = Guid.CreateVersion7();

        bool isModerationHeld = request.IsModerationHeld;
        string? moderationHoldReason = request.ModerationHoldReason;
        string? matchedModerationRule = request.MatchedModerationRule;
        string? moderationFilterCategory = request.ModerationFilterCategory;
        string? normalizedMatchedText = request.NormalizedMatchedText;

        bool hasViewerInput = !string.IsNullOrWhiteSpace(request.ActorDisplayName)
            || !string.IsNullOrWhiteSpace(request.ViewerMessageText);
        bool alreadyScreened = request.Metadata is not null
            && request.Metadata.TryGetValue(_moderationScreenedMetadataKey, out string? screenedVal)
            && string.Equals(screenedVal, "true", StringComparison.OrdinalIgnoreCase);

        if (!isModerationHeld
            && !request.IsTest
            && hasViewerInput
            && !alreadyScreened)
        {
            IModerationService? moderationService = this._moderationService;
            AsyncServiceScope? moderationScope = null;
            if (moderationService is null && this._scopeFactory is not null)
            {
                moderationScope = this._scopeFactory.CreateAsyncScope();
                moderationService = moderationScope.Value.ServiceProvider.GetService<IModerationService>();
            }

            try
            {
                if (moderationService is not null)
                {
                    string? currentGame = GetMetadataValue(request.Metadata, "gameCategory")
                        ?? GetMetadataValue(request.Metadata, "categoryName");
                    string? currentTitle = GetMetadataValue(request.Metadata, "title");

                    AlertPayloadModerationResult modVerdict = await moderationService
                        .EvaluateAlertPayloadAsync(
                            request.WorkspaceId,
                            request.ActorDisplayName,
                            request.ViewerMessageText,
                            request.EventCategory,
                            currentGame,
                            currentTitle,
                            cancellationToken)
                        .ConfigureAwait(false);

                    if (!modVerdict.IsAllowed)
                    {
                        isModerationHeld = true;
                        moderationHoldReason = modVerdict.Reason;
                        matchedModerationRule = modVerdict.MatchedRuleName ?? modVerdict.MatchedRuleId?.ToString("D");
                        moderationFilterCategory = modVerdict.FilterCategory?.ToString();
                        normalizedMatchedText = modVerdict.NormalizedMatchedText;
                    }
                }
            }
            finally
            {
                if (moderationScope is AsyncServiceScope scopeToDispose)
                {
                    await scopeToDispose.DisposeAsync().ConfigureAwait(false);
                }
            }
        }

        int? quotaLimit = await this.ResolveQuotaMaxQueuedAsync(request.WorkspaceId, cancellationToken).ConfigureAwait(false);
        List<DispatchWorkItem> toDispatch = [];
        List<OutboundChatMessage> immediateChats = [];
        List<ModerationEvent> moderationEvents = [];
        AnnouncementEnqueueResult result;

        await this._gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
            await using (db.ConfigureAwait(false))
            {
                List<WorkspaceAnnouncementQueueState> states = await db.WorkspaceAnnouncementQueueStates
                    .AsTracking()
                    .Where(x => x.WorkspaceId == request.WorkspaceId)
                    .ToListAsync(cancellationToken)
                    .ConfigureAwait(false);

                string itemChannel = NormalizeChannelName(request.ChannelName);
                WorkspaceAnnouncementQueueState defaultState = await EnsureTrackedChannelStateAsync(
                    db,
                    states,
                    request.WorkspaceId,
                    _defaultChannelName,
                    template: null,
                    now,
                    cancellationToken).ConfigureAwait(false);

                WorkspaceAnnouncementQueueState channelState = itemChannel == _defaultChannelName
                    ? defaultState
                    : await EnsureTrackedChannelStateAsync(
                        db,
                        states,
                        request.WorkspaceId,
                        itemChannel,
                        defaultState,
                        now,
                        cancellationToken).ConfigureAwait(false);

                string holdLookupChannel = !string.IsNullOrWhiteSpace(request.ChannelName)
                    ? itemChannel
                    : NormalizeChannelName(request.ChannelId);

                if (request.IsTest)
                {
                    bool isTestFollow = string.Equals(request.EventCategory, "follow", StringComparison.OrdinalIgnoreCase);
                    AnnouncementHoldScope testScope = isTestFollow ? AnnouncementHoldScope.FollowAlerts : AnnouncementHoldScope.All;
                    QueuePauseReason testHolds = ComputeEffectiveHolds(states, testScope, holdLookupChannel);
                    if (request.BypassManualPauseOnTest)
                    {
                        testHolds &= ~QueuePauseReason.Manual;
                    }

                    AnnouncementChatSyncMode testSyncMode = request.ChatSyncMode ?? channelState.ChatSyncMode;
                    AnnouncementQueueItem testSnapshot = new(
                        itemId,
                        request.WorkspaceId,
                        request.PlatformId,
                        request.ChannelId,
                        itemChannel,
                        request.EventCategory,
                        testHolds == QueuePauseReason.None ? AnnouncementItemStatus.Completed : AnnouncementItemStatus.Dropped,
                        testSyncMode,
                        request.IndependentChatChannelId,
                        request.ActorUserId,
                        request.ActorDisplayName,
                        request.ViewerMessageText,
                        request.OverlayMessage,
                        request.OverlayFile,
                        request.OverlayDurationSeconds,
                        request.OverlayVolume,
                        request.OverlayCss,
                        request.ChatMessageText,
                        IsModerationHeld: false,
                        ModerationHoldReason: null,
                        MatchedModerationRule: null,
                        KeepAcrossStreams: false,
                        EnqueuedAtUtc: now,
                        DispatchedAtUtc: testHolds == QueuePauseReason.None ? now : null,
                        Metadata: request.Metadata,
                        SourcePluginId: request.SourcePluginId,
                        TargetOverlayIds: request.TargetOverlayIds);

                    if (testHolds == QueuePauseReason.None)
                    {
                        toDispatch.Add(new DispatchWorkItem(
                            itemId,
                            request.WorkspaceId,
                            request.OverlayFile,
                            request.OverlayMessage,
                            request.OverlayDurationSeconds,
                            request.OverlayVolume,
                            request.OverlayCss,
                            CoupledChatMessage: null));

                        result = new AnnouncementEnqueueResult(
                            itemId,
                            AnnouncementItemStatus.Completed,
                            WasDropped: false,
                            DispatchedImmediately: true,
                            Item: testSnapshot);
                    }
                    else
                    {
                        result = new AnnouncementEnqueueResult(
                            itemId,
                            AnnouncementItemStatus.Dropped,
                            WasDropped: true,
                            DispatchedImmediately: false,
                            DropReason: $"Test alert blocked by active holds ({testHolds}).",
                            Item: testSnapshot);
                    }

                    // Do not persist test items to DB.
                    goto DispatchAndReturn;
                }

                List<WorkspaceAnnouncementQueueItem> items = await LoadTrackedItemsAsync(db, request.WorkspaceId, cancellationToken).ConfigureAwait(false);
                _ = ApplyStateAndItemExpirations(states, items, now, immediateChats);

                AnnouncementChatSyncMode syncMode = request.ChatSyncMode ?? channelState.ChatSyncMode;
                bool isFollow = string.Equals(request.EventCategory, "follow", StringComparison.OrdinalIgnoreCase);
                int nextSortOrder = items.Count > 0 ? items.Max(static x => x.SortOrder) + 1 : 0;
                int effectiveMaxDepth = quotaLimit is int q
                    ? Math.Min(Math.Max(1, channelState.MaxQueueDepth), q)
                    : Math.Max(1, channelState.MaxQueueDepth);

                if (isModerationHeld)
                {
                    QueuePauseReason followHolds = ComputeEffectiveHolds(states, AnnouncementHoldScope.FollowAlerts, holdLookupChannel);
                    if (isFollow && (followHolds & QueuePauseReason.BurstShield) != 0)
                    {
                        WorkspaceAnnouncementQueueItem dropped = CreateEntity(
                            itemId,
                            request,
                            itemChannel,
                            AnnouncementItemStatus.Dropped,
                            syncMode,
                            keepAcrossStreams: false,
                            isModerationHeld: true,
                            moderationHoldReason,
                            matchedModerationRule,
                            moderationFilterCategory,
                            normalizedMatchedText,
                            now,
                            nextSortOrder);
                        _ = db.WorkspaceAnnouncementQueueItems.Add(dropped);
                        _ = await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

                        result = new AnnouncementEnqueueResult(
                            itemId,
                            AnnouncementItemStatus.Dropped,
                            WasDropped: true,
                            DispatchedImmediately: false,
                            DropReason: "Follow alert failed moderation while BurstShield is active.",
                            Item: ToSnapshot(dropped));
                        goto DispatchAndReturn;
                    }

                    int maxHeld = Math.Max(1, channelState.MaxModerationHoldDepth);
                    List<WorkspaceAnnouncementQueueItem> heldItems =
                    [
                        .. items
                            .Where(static x => x.Status == AnnouncementItemStatus.HeldForModeration)
                            .OrderBy(static x => x.EnqueuedAtUtc)
                            .ThenBy(static x => x.SortOrder),
                    ];

                    while (heldItems.Count >= maxHeld)
                    {
                        WorkspaceAnnouncementQueueItem oldestHeld = heldItems[0];
                        oldestHeld.Status = AnnouncementItemStatus.Dropped;
                        heldItems.RemoveAt(0);
                    }

                    EnforceTotalActiveQuota(items, effectiveMaxDepth);

                    int modTtlSeconds = Math.Max(1, channelState.ModerationHoldTtlSeconds);
                    DateTimeOffset heldExpiresAt = now + TimeSpan.FromSeconds(modTtlSeconds);
                    DateTimeOffset? offlineGrace = !channelState.IsStreamOnline ? channelState.PostStreamGraceExpiresAtUtc : null;

                    WorkspaceAnnouncementQueueItem heldEntity = CreateEntity(
                        itemId,
                        request,
                        itemChannel,
                        AnnouncementItemStatus.HeldForModeration,
                        syncMode,
                        keepAcrossStreams: false,
                        isModerationHeld: true,
                        moderationHoldReason,
                        matchedModerationRule,
                        moderationFilterCategory,
                        normalizedMatchedText,
                        now,
                        nextSortOrder);
                    heldEntity.HeldExpiresAtUtc = heldExpiresAt;
                    heldEntity.OfflineGraceExpiresAtUtc = offlineGrace;

                    if (offlineGrace is not null && now >= offlineGrace.Value)
                    {
                        heldEntity.Status = AnnouncementItemStatus.Expired;
                    }

                    _ = db.WorkspaceAnnouncementQueueItems.Add(heldEntity);
                    _ = await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

                    if (heldEntity.Status == AnnouncementItemStatus.HeldForModeration)
                    {
                        moderationEvents.Add(new ModerationEvent(
                            request.WorkspaceId,
                            "alert.held_for_moderation",
                            request.PlatformId,
                            request.ChannelId,
                            request.ActorUserId,
                            request.ActorDisplayName,
                            moderationFilterCategory,
                            matchedModerationRule,
                            "hold_alert",
                            WarningDeliveryMode: null,
                            moderationHoldReason,
                            PermitConsumed: false,
                            now));
                    }

                    result = new AnnouncementEnqueueResult(
                        itemId,
                        heldEntity.Status,
                        WasDropped: false,
                        DispatchedImmediately: false,
                        Item: ToSnapshot(heldEntity));
                    goto DispatchAndReturn;
                }

                if (!channelState.IsStreamOnline && channelState.StreamOfflinePolicy == StreamOfflinePolicy.AutoDiscardImmediately)
                {
                    WorkspaceAnnouncementQueueItem discarded = CreateEntity(
                        itemId,
                        request,
                        itemChannel,
                        AnnouncementItemStatus.Dropped,
                        syncMode,
                        keepAcrossStreams: false,
                        isModerationHeld: false,
                        moderationHoldReason: null,
                        matchedModerationRule: null,
                        moderationFilterCategory: null,
                        normalizedMatchedText: null,
                        now,
                        nextSortOrder);
                    _ = db.WorkspaceAnnouncementQueueItems.Add(discarded);
                    _ = await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

                    result = new AnnouncementEnqueueResult(
                        itemId,
                        AnnouncementItemStatus.Dropped,
                        WasDropped: true,
                        DispatchedImmediately: false,
                        DropReason: "Stream is offline with AutoDiscardImmediately policy.",
                        Item: ToSnapshot(discarded));
                    goto DispatchAndReturn;
                }

                int totalActiveCount = items.Count(static x => IsActiveQuotaStatus(x.Status));
                if (totalActiveCount >= effectiveMaxDepth)
                {
                    if (!TryMakeRoomForCleanItem(channelState, items, request, out WorkspaceAnnouncementQueueItem? coalescedExisting))
                    {
                        if (coalescedExisting is not null)
                        {
                            _ = await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
                            result = new AnnouncementEnqueueResult(
                                coalescedExisting.Id,
                                coalescedExisting.Status,
                                WasDropped: false,
                                DispatchedImmediately: false,
                                Item: ToSnapshot(coalescedExisting));
                            goto DispatchAndReturn;
                        }

                        WorkspaceAnnouncementQueueItem dropped = CreateEntity(
                            itemId,
                            request,
                            itemChannel,
                            AnnouncementItemStatus.Dropped,
                            syncMode,
                            keepAcrossStreams: false,
                            isModerationHeld: false,
                            moderationHoldReason: null,
                            matchedModerationRule: null,
                            moderationFilterCategory: null,
                            normalizedMatchedText: null,
                            now,
                            nextSortOrder);
                        _ = db.WorkspaceAnnouncementQueueItems.Add(dropped);
                        _ = await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

                        result = new AnnouncementEnqueueResult(
                            itemId,
                            AnnouncementItemStatus.Dropped,
                            WasDropped: true,
                            DispatchedImmediately: false,
                            DropReason: "Announcement queue capacity reached.",
                            Item: ToSnapshot(dropped));
                        goto DispatchAndReturn;
                    }
                }

                bool effectiveKeepAcrossStreams = request.KeepAcrossStreams
                    || channelState.StreamOfflinePolicy == StreamOfflinePolicy.KeepAcrossStreams;
                DateTimeOffset? cleanOfflineGrace = !effectiveKeepAcrossStreams && !channelState.IsStreamOnline
                    ? channelState.PostStreamGraceExpiresAtUtc
                    : null;
                DateTimeOffset? itemExpiresAt = channelState.ItemTtlSeconds > 0
                    ? now + TimeSpan.FromSeconds(channelState.ItemTtlSeconds)
                    : null;

                int effectiveReviewDelay = ResolveEffectiveReviewDelaySeconds(channelState, request.EventCategory);
                bool requiresReview = channelState.ReviewDelayEnabled
                    && effectiveReviewDelay > 0
                    && (MatchesReviewCategory(channelState.ReviewDelayCategoriesJson, request.EventCategory)
                        || HasPerCategoryDelayOverride(channelState.PerCategoryReviewDelayJson, request.EventCategory));

                if (requiresReview)
                {
                    WorkspaceAnnouncementQueueItem pendingEntity = CreateEntity(
                        itemId,
                        request,
                        itemChannel,
                        AnnouncementItemStatus.PendingReview,
                        syncMode,
                        effectiveKeepAcrossStreams,
                        isModerationHeld: false,
                        moderationHoldReason: null,
                        matchedModerationRule: null,
                        moderationFilterCategory: null,
                        normalizedMatchedText: null,
                        now,
                        nextSortOrder);
                    pendingEntity.ReadyAtUtc = now + TimeSpan.FromSeconds(effectiveReviewDelay);
                    pendingEntity.ExpiresAtUtc = itemExpiresAt;
                    pendingEntity.OfflineGraceExpiresAtUtc = cleanOfflineGrace;
                    _ = db.WorkspaceAnnouncementQueueItems.Add(pendingEntity);
                    _ = await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

                    result = new AnnouncementEnqueueResult(
                        itemId,
                        AnnouncementItemStatus.PendingReview,
                        WasDropped: false,
                        DispatchedImmediately: false,
                        Item: ToSnapshot(pendingEntity));
                    goto DispatchAndReturn;
                }

                WorkspaceAnnouncementQueueItem queuedEntity = CreateEntity(
                    itemId,
                    request,
                    itemChannel,
                    AnnouncementItemStatus.Queued,
                    syncMode,
                    effectiveKeepAcrossStreams,
                    isModerationHeld: false,
                    moderationHoldReason: null,
                    matchedModerationRule: null,
                    moderationFilterCategory: null,
                    normalizedMatchedText: null,
                    now,
                    nextSortOrder);
                queuedEntity.ExpiresAtUtc = itemExpiresAt;
                queuedEntity.OfflineGraceExpiresAtUtc = cleanOfflineGrace;
                _ = db.WorkspaceAnnouncementQueueItems.Add(queuedEntity);
                items.Add(queuedEntity);

                TryQueueImmediateChatMessage(queuedEntity, immediateChats);

                AnnouncementHoldScope holdScope = isFollow ? AnnouncementHoldScope.FollowAlerts : AnnouncementHoldScope.All;
                QueuePauseReason activeHolds = ComputeEffectiveHolds(states, holdScope, holdLookupChannel);
                bool dispatchedImmediately = false;

                if (activeHolds == QueuePauseReason.None && CanDispatchNext(channelState, items, itemChannel, now))
                {
                    queuedEntity.Status = AnnouncementItemStatus.Playing;
                    queuedEntity.PlayedAtUtc = now;
                    channelState.LastDispatchedAtUtc = now;
                    channelState.UpdatedAtUtc = now;
                    toDispatch.Add(CreateDispatchWorkItem(queuedEntity, includeCoupledChat: syncMode == AnnouncementChatSyncMode.Coupled));
                    dispatchedImmediately = true;
                }

                _ = await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

                result = new AnnouncementEnqueueResult(
                    itemId,
                    queuedEntity.Status,
                    WasDropped: false,
                    DispatchedImmediately: dispatchedImmediately,
                    Item: ToSnapshot(queuedEntity));
            }
        }
        finally
        {
            _ = this._gate.Release();
        }

    DispatchAndReturn:
        await this.ExecuteDispatchesAsync(toDispatch, immediateChats, cancellationToken).ConfigureAwait(false);
        await this.PublishModerationEventsAsync(moderationEvents, cancellationToken).ConfigureAwait(false);
        if (!request.IsTest)
        {
            await this.PublishQueueUpdatedAsync(request.WorkspaceId, now, cancellationToken, "enqueue", request.ChannelName).ConfigureAwait(false);
        }

        return result;
    }

    /// <inheritdoc />
    public async ValueTask<IReadOnlyList<AnnouncementQueueItem>> GetItemsAsync(
        Guid workspaceId,
        AnnouncementItemStatus? status = null,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref this._disposed) != 0, this);
        cancellationToken.ThrowIfCancellationRequested();

        await this._gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
            await using (db.ConfigureAwait(false))
            {
                IQueryable<WorkspaceAnnouncementQueueItem> query = db.WorkspaceAnnouncementQueueItems
                    .Where(x => x.WorkspaceId == workspaceId);

                if (status is not null)
                {
                    query = query.Where(x => x.Status == status.Value);
                }

                List<WorkspaceAnnouncementQueueItem> entities = await query
                    .OrderBy(static x => x.SortOrder)
                    .ToListAsync(cancellationToken)
                    .ConfigureAwait(false);

                return [.. entities.OrderBy(static x => x.SortOrder).ThenBy(static x => x.EnqueuedAtUtc).Select(ToSnapshot)];
            }
        }
        finally
        {
            _ = this._gate.Release();
        }
    }

    /// <inheritdoc />
    public async ValueTask ConfigureWorkspacePolicyAsync(
        AnnouncementQueuePolicy policy,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref this._disposed) != 0, this);
        ArgumentNullException.ThrowIfNull(policy);
        cancellationToken.ThrowIfCancellationRequested();

        DateTimeOffset now = this._timeProvider.GetUtcNow();
        string channelName = NormalizeChannelName(policy.ChannelName);

        await this._gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
            await using (db.ConfigureAwait(false))
            {
                WorkspaceAnnouncementQueueState state = await GetOrCreateTrackedStateAsync(
                    db,
                    policy.WorkspaceId,
                    channelName,
                    now,
                    cancellationToken).ConfigureAwait(false);

                state.ChatSyncMode = policy.DefaultChatSyncMode;
                state.StreamOfflinePolicy = policy.StreamOfflinePolicy;
                state.ReviewDelayEnabled = policy.PreAirReviewEnabled;
                state.DefaultReviewDelaySeconds = Math.Max(0, policy.PreAirReviewDelaySeconds);
                state.ReviewDelayCategoriesJson = policy.PreAirReviewCategories is null
                    ? null
                    : JsonSerializer.Serialize(policy.PreAirReviewCategories, _jsonOptions);
                state.PerCategoryReviewDelayJson = policy.PerCategoryReviewDelaySeconds is null
                    ? null
                    : JsonSerializer.Serialize(policy.PerCategoryReviewDelaySeconds, _jsonOptions);
                state.ModerationHoldTtlSeconds = Math.Max(1, policy.ModerationHoldTtlSeconds);
                state.MaxQueueDepth = Math.Max(1, policy.MaxQueuedItemsPerWorkspace);
                state.MaxModerationHoldDepth = Math.Max(1, policy.MaxModerationHeldItemsPerWorkspace);
                state.AutoHoldWhenNoVisibleRenderer = policy.AutoHoldWhenNoVisibleRenderer;
                state.MidPlaybackHidePolicy = policy.MidPlaybackHidePolicy;
                state.InterAlertDelayMs = Math.Max(0, policy.InterAlertDelayMs);
                state.OverflowPolicy = policy.OverflowPolicy;
                state.ItemTtlSeconds = Math.Max(0, policy.ItemTtlSeconds);
                state.UpdatedAtUtc = now;

                _ = await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            }
        }
        finally
        {
            _ = this._gate.Release();
        }

        await this.PublishQueueUpdatedAsync(policy.WorkspaceId, now, cancellationToken, "policy", policy.ChannelName).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async ValueTask<AnnouncementQueuePolicy> GetWorkspacePolicyAsync(
        Guid workspaceId,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref this._disposed) != 0, this);
        cancellationToken.ThrowIfCancellationRequested();

        await this._gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
            await using (db.ConfigureAwait(false))
            {
                WorkspaceAnnouncementQueueState? state = await db.WorkspaceAnnouncementQueueStates
                    .FirstOrDefaultAsync(x => x.WorkspaceId == workspaceId && x.ChannelName == _defaultChannelName, cancellationToken)
                    .ConfigureAwait(false);

                return state is null ? new AnnouncementQueuePolicy(workspaceId) : ToPolicy(state);
            }
        }
        finally
        {
            _ = this._gate.Release();
        }
    }

    /// <inheritdoc />
    public async ValueTask<IReadOnlyList<AnnouncementQueuePolicy>> GetChannelPoliciesAsync(
        Guid workspaceId,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref this._disposed) != 0, this);
        cancellationToken.ThrowIfCancellationRequested();

        await this._gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
            await using (db.ConfigureAwait(false))
            {
                List<WorkspaceAnnouncementQueueState> states = await db.WorkspaceAnnouncementQueueStates
                    .Where(x => x.WorkspaceId == workspaceId && !x.ChannelName.StartsWith(_followScopePrefix))
                    .OrderBy(static x => x.ChannelName)
                    .ToListAsync(cancellationToken)
                    .ConfigureAwait(false);

                return states.Count == 0
                    ? [new AnnouncementQueuePolicy(workspaceId)]
                    : [.. states.Select(ToPolicy)];
            }
        }
        finally
        {
            _ = this._gate.Release();
        }
    }

    /// <inheritdoc />
    public async ValueTask NotifyStreamOnlineAsync(
        Guid workspaceId,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref this._disposed) != 0, this);
        cancellationToken.ThrowIfCancellationRequested();

        DateTimeOffset now = this._timeProvider.GetUtcNow();

        await this._gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
            await using (db.ConfigureAwait(false))
            {
                List<WorkspaceAnnouncementQueueState> states = await db.WorkspaceAnnouncementQueueStates
                    .AsTracking()
                    .Where(x => x.WorkspaceId == workspaceId)
                    .ToListAsync(cancellationToken)
                    .ConfigureAwait(false);

                if (states.Count == 0)
                {
                    WorkspaceAnnouncementQueueState defaultState = CreateState(workspaceId, _defaultChannelName, template: null, now);
                    _ = db.WorkspaceAnnouncementQueueStates.Add(defaultState);
                    states.Add(defaultState);
                }

                foreach (WorkspaceAnnouncementQueueState state in states)
                {
                    state.IsStreamOnline = true;
                    state.PostStreamGraceExpiresAtUtc = null;
                    state.UpdatedAtUtc = now;
                }

                List<WorkspaceAnnouncementQueueItem> items = await db.WorkspaceAnnouncementQueueItems
                    .AsTracking()
                    .Where(x => x.WorkspaceId == workspaceId
                        && (x.Status == AnnouncementItemStatus.Queued
                            || x.Status == AnnouncementItemStatus.PendingReview
                            || x.Status == AnnouncementItemStatus.HeldForModeration))
                    .ToListAsync(cancellationToken)
                    .ConfigureAwait(false);

                foreach (WorkspaceAnnouncementQueueItem item in items)
                {
                    item.OfflineGraceExpiresAtUtc = null;
                }

                _ = await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            }
        }
        finally
        {
            _ = this._gate.Release();
        }

        await this.PublishQueueUpdatedAsync(workspaceId, now, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async ValueTask NotifyStreamOfflineAsync(
        Guid workspaceId,
        int postStreamGracePeriodMinutes = 30,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref this._disposed) != 0, this);
        cancellationToken.ThrowIfCancellationRequested();

        DateTimeOffset now = this._timeProvider.GetUtcNow();
        DateTimeOffset graceEnd = now + TimeSpan.FromMinutes(Math.Max(0, postStreamGracePeriodMinutes));

        await this._gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
            await using (db.ConfigureAwait(false))
            {
                List<WorkspaceAnnouncementQueueState> states = await db.WorkspaceAnnouncementQueueStates
                    .AsTracking()
                    .Where(x => x.WorkspaceId == workspaceId)
                    .ToListAsync(cancellationToken)
                    .ConfigureAwait(false);

                if (states.Count == 0)
                {
                    WorkspaceAnnouncementQueueState defaultState = CreateState(workspaceId, _defaultChannelName, template: null, now);
                    _ = db.WorkspaceAnnouncementQueueStates.Add(defaultState);
                    states.Add(defaultState);
                }

                foreach (WorkspaceAnnouncementQueueState state in states)
                {
                    state.IsStreamOnline = false;
                    state.PostStreamGraceExpiresAtUtc = graceEnd;
                    state.UpdatedAtUtc = now;
                }

                WorkspaceAnnouncementQueueState? defaultStateRow = states.FirstOrDefault(x => x.ChannelName == _defaultChannelName);

                List<WorkspaceAnnouncementQueueItem> items = await db.WorkspaceAnnouncementQueueItems
                    .AsTracking()
                    .Where(x => x.WorkspaceId == workspaceId
                        && (x.Status == AnnouncementItemStatus.Queued
                            || x.Status == AnnouncementItemStatus.PendingReview
                            || x.Status == AnnouncementItemStatus.HeldForModeration))
                    .ToListAsync(cancellationToken)
                    .ConfigureAwait(false);

                foreach (WorkspaceAnnouncementQueueItem item in items)
                {
                    if (item.Status == AnnouncementItemStatus.HeldForModeration)
                    {
                        item.OfflineGraceExpiresAtUtc = graceEnd;
                        continue;
                    }

                    WorkspaceAnnouncementQueueState? effectiveState = states.FirstOrDefault(x => x.ChannelName == item.ChannelName) ?? defaultStateRow;
                    StreamOfflinePolicy offlinePolicy = effectiveState?.StreamOfflinePolicy ?? StreamOfflinePolicy.ExpireAfterPostStreamGrace;

                    if (offlinePolicy == StreamOfflinePolicy.AutoDiscardImmediately)
                    {
                        item.Status = AnnouncementItemStatus.Dropped;
                    }
                    else if (offlinePolicy == StreamOfflinePolicy.ExpireAfterPostStreamGrace && !item.KeepAcrossStreams)
                    {
                        item.OfflineGraceExpiresAtUtc = graceEnd;
                    }
                }

                _ = await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            }
        }
        finally
        {
            _ = this._gate.Release();
        }

        await this.PublishQueueUpdatedAsync(workspaceId, now, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async ValueTask<int> ProcessDueItemsAsync(
        Guid? workspaceId = null,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref this._disposed) != 0, this);
        cancellationToken.ThrowIfCancellationRequested();

        DateTimeOffset now = this._timeProvider.GetUtcNow();
        int processedCount = 0;
        HashSet<Guid> updatedWorkspaces = [];
        List<DispatchWorkItem> toDispatch = [];
        List<OutboundChatMessage> immediateChats = [];

        await this._gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
            await using (db.ConfigureAwait(false))
            {
                IQueryable<WorkspaceAnnouncementQueueState> stateQuery = db.WorkspaceAnnouncementQueueStates.AsTracking();
                IQueryable<WorkspaceAnnouncementQueueItem> itemQuery = db.WorkspaceAnnouncementQueueItems.AsTracking();

                if (workspaceId is not null)
                {
                    stateQuery = stateQuery.Where(x => x.WorkspaceId == workspaceId.Value);
                    itemQuery = itemQuery.Where(x => x.WorkspaceId == workspaceId.Value);
                }

                List<WorkspaceAnnouncementQueueState> allStates = await stateQuery.ToListAsync(cancellationToken).ConfigureAwait(false);
                List<WorkspaceAnnouncementQueueItem> allItems = await itemQuery
                    .OrderBy(static x => x.SortOrder)
                    .ToListAsync(cancellationToken)
                    .ConfigureAwait(false);
                allItems = [.. allItems.OrderBy(static x => x.SortOrder).ThenBy(static x => x.EnqueuedAtUtc)];

                HashSet<Guid> targetWorkspaces = [.. allStates.Select(static s => s.WorkspaceId), .. allItems.Select(static i => i.WorkspaceId)];
                foreach (Guid targetWorkspaceId in targetWorkspaces)
                {
                    List<WorkspaceAnnouncementQueueState> wsStates = [.. allStates.Where(s => s.WorkspaceId == targetWorkspaceId)];
                    List<WorkspaceAnnouncementQueueItem> wsItems = [.. allItems.Where(i => i.WorkspaceId == targetWorkspaceId)];

                    int stateOrItemChanges = ApplyStateAndItemExpirations(wsStates, wsItems, now, immediateChats);
                    int dispatchedChanges = CollectEligibleQueuedItems(wsStates, wsItems, now, toDispatch);

                    if (stateOrItemChanges > 0 || dispatchedChanges > 0)
                    {
                        _ = updatedWorkspaces.Add(targetWorkspaceId);
                    }

                    processedCount += stateOrItemChanges + dispatchedChanges;
                }

                if (updatedWorkspaces.Count > 0)
                {
                    _ = await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
                }
            }
        }
        finally
        {
            _ = this._gate.Release();
        }

        await this.ExecuteDispatchesAsync(toDispatch, immediateChats, cancellationToken).ConfigureAwait(false);

        foreach (Guid updatedWorkspaceId in updatedWorkspaces)
        {
            await this.PublishQueueUpdatedAsync(updatedWorkspaceId, now, cancellationToken).ConfigureAwait(false);
        }

        return processedCount;
    }

    /// <inheritdoc />
    public ValueTask<bool> ApproveItemAsync(
        Guid workspaceId,
        Guid itemId,
        bool stripViewerMessage = false,
        CancellationToken cancellationToken = default) =>
        this.ApproveItemWithAuditAsync(
            workspaceId,
            itemId,
            stripViewerMessage,
            redactedMessageOverride: null,
            moderatedByPanelUserId: null,
            moderatorDisplayName: null,
            cancellationToken);

    /// <inheritdoc />
    public async ValueTask<bool> ApproveItemWithAuditAsync(
        Guid workspaceId,
        Guid itemId,
        bool stripViewerMessage = false,
        string? redactedMessageOverride = null,
        Guid? moderatedByPanelUserId = null,
        string? moderatorDisplayName = null,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref this._disposed) != 0, this);
        cancellationToken.ThrowIfCancellationRequested();

        DateTimeOffset now = this._timeProvider.GetUtcNow();
        List<DispatchWorkItem> toDispatch = [];
        List<OutboundChatMessage> immediateChats = [];
        WorkspaceAuditLog? auditEntry = null;
        bool approved = false;

        await this._gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
            await using (db.ConfigureAwait(false))
            {
                List<WorkspaceAnnouncementQueueItem> items = await LoadTrackedItemsAsync(db, workspaceId, cancellationToken).ConfigureAwait(false);
                WorkspaceAnnouncementQueueItem? item = items.FirstOrDefault(x => x.Id == itemId);
                if (item is null || item.Status is not (AnnouncementItemStatus.PendingReview or AnnouncementItemStatus.HeldForModeration))
                {
                    return false;
                }

                List<WorkspaceAnnouncementQueueState> states = await db.WorkspaceAnnouncementQueueStates
                    .AsTracking()
                    .Where(x => x.WorkspaceId == workspaceId)
                    .ToListAsync(cancellationToken)
                    .ConfigureAwait(false);

                string beforeJson = BuildAuditSnapshotJson(item);
                bool wasModerationHeld = item.Status == AnnouncementItemStatus.HeldForModeration;
                bool isRedacted = !string.IsNullOrWhiteSpace(redactedMessageOverride) || stripViewerMessage;
                string actionType = wasModerationHeld
                    ? (isRedacted ? "AnnouncementQueue.OverrideApproveRedacted" : "AnnouncementQueue.OverrideApprove")
                    : "AnnouncementQueue.ApproveNow";

                if (!string.IsNullOrWhiteSpace(redactedMessageOverride))
                {
                    ApplyRedactedMessageOverride(item, redactedMessageOverride.Trim());
                }
                else if (stripViewerMessage)
                {
                    StripViewerMessageFromEntity(item);
                }

                item.ModeratedByPanelUserId = moderatedByPanelUserId;
                item.HeldExpiresAtUtc = null;
                item.ReadyAtUtc = null;
                item.Status = AnnouncementItemStatus.Queued;

                TryQueueImmediateChatMessage(item, immediateChats);
                _ = ApplyStateAndItemExpirations(states, items, now, immediateChats);

                bool isFollow = string.Equals(item.EventCategory, "follow", StringComparison.OrdinalIgnoreCase);
                AnnouncementHoldScope scope = isFollow ? AnnouncementHoldScope.FollowAlerts : AnnouncementHoldScope.All;
                string holdLookupChannel = item.ChannelName != _defaultChannelName
                    ? item.ChannelName
                    : NormalizeChannelName(item.PlatformChannelId);

                QueuePauseReason holds = ComputeEffectiveHolds(states, scope, holdLookupChannel);
                WorkspaceAnnouncementQueueState? channelState = states.FirstOrDefault(x => x.ChannelName == item.ChannelName)
                    ?? states.FirstOrDefault(x => x.ChannelName == _defaultChannelName);

                if (holds == QueuePauseReason.None && CanDispatchNext(channelState, items, item.ChannelName, now))
                {
                    item.Status = AnnouncementItemStatus.Playing;
                    item.PlayedAtUtc = now;
                    if (channelState is not null)
                    {
                        channelState.LastDispatchedAtUtc = now;
                        channelState.UpdatedAtUtc = now;
                    }

                    toDispatch.Add(CreateDispatchWorkItem(item, includeCoupledChat: item.ChatSyncMode == AnnouncementChatSyncMode.Coupled));
                }

                _ = await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
                approved = true;

                string afterJson = BuildAuditSnapshotJson(item);
                auditEntry = CreateAuditEntry(
                    workspaceId,
                    item.Id,
                    actionType,
                    moderatedByPanelUserId,
                    moderatorDisplayName,
                    beforeJson,
                    afterJson,
                    now);
            }
        }
        finally
        {
            _ = this._gate.Release();
        }

        if (auditEntry is not null && this._auditLogService is not null)
        {
            await this._auditLogService.RecordAsync(auditEntry, cancellationToken).ConfigureAwait(false);
        }

        await this.ExecuteDispatchesAsync(toDispatch, immediateChats, cancellationToken).ConfigureAwait(false);

        if (approved)
        {
            await this.PublishQueueUpdatedAsync(workspaceId, now, cancellationToken, "approve").ConfigureAwait(false);
        }

        return approved;
    }

    /// <inheritdoc />
    public ValueTask<bool> RejectItemAsync(
        Guid workspaceId,
        Guid itemId,
        CancellationToken cancellationToken = default) =>
        this.RejectItemWithAuditAsync(
            workspaceId,
            itemId,
            moderatedByPanelUserId: null,
            moderatorDisplayName: null,
            cancellationToken);

    /// <inheritdoc />
    public async ValueTask<bool> RejectItemWithAuditAsync(
        Guid workspaceId,
        Guid itemId,
        Guid? moderatedByPanelUserId = null,
        string? moderatorDisplayName = null,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref this._disposed) != 0, this);
        cancellationToken.ThrowIfCancellationRequested();

        DateTimeOffset now = this._timeProvider.GetUtcNow();
        WorkspaceAuditLog? auditEntry = null;
        bool rejected = false;

        await this._gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
            await using (db.ConfigureAwait(false))
            {
                WorkspaceAnnouncementQueueItem? item = await db.WorkspaceAnnouncementQueueItems
                    .AsTracking()
                    .FirstOrDefaultAsync(x => x.WorkspaceId == workspaceId && x.Id == itemId, cancellationToken)
                    .ConfigureAwait(false);

                if (item is null || item.Status is not (AnnouncementItemStatus.PendingReview
                    or AnnouncementItemStatus.HeldForModeration
                    or AnnouncementItemStatus.Queued))
                {
                    return false;
                }

                string beforeJson = BuildAuditSnapshotJson(item);
                item.ModeratedByPanelUserId = moderatedByPanelUserId;
                item.Status = AnnouncementItemStatus.Rejected;

                _ = await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
                rejected = true;

                string afterJson = BuildAuditSnapshotJson(item);
                auditEntry = CreateAuditEntry(
                    workspaceId,
                    item.Id,
                    "AnnouncementQueue.Reject",
                    moderatedByPanelUserId,
                    moderatorDisplayName,
                    beforeJson,
                    afterJson,
                    now);
            }
        }
        finally
        {
            _ = this._gate.Release();
        }

        if (auditEntry is not null && this._auditLogService is not null)
        {
            await this._auditLogService.RecordAsync(auditEntry, cancellationToken).ConfigureAwait(false);
        }

        if (rejected)
        {
            await this.PublishQueueUpdatedAsync(workspaceId, now, cancellationToken, "reject").ConfigureAwait(false);
        }

        return rejected;
    }

    /// <inheritdoc />
    public async ValueTask<bool> IsTtsMutedAsync(
        Guid workspaceId,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref this._disposed) != 0, this);
        cancellationToken.ThrowIfCancellationRequested();

        await this._gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
            await using (db.ConfigureAwait(false))
            {
                WorkspaceAnnouncementQueueState? state = await db.WorkspaceAnnouncementQueueStates
                    .FirstOrDefaultAsync(x => x.WorkspaceId == workspaceId && x.ChannelName == _defaultChannelName, cancellationToken)
                    .ConfigureAwait(false);

                return state?.IsTtsMuted == true;
            }
        }
        finally
        {
            _ = this._gate.Release();
        }
    }

    /// <inheritdoc />
    public async ValueTask SetTtsMutedAsync(
        Guid workspaceId,
        bool isMuted,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref this._disposed) != 0, this);
        cancellationToken.ThrowIfCancellationRequested();

        DateTimeOffset now = this._timeProvider.GetUtcNow();
        bool changed = false;

        await this._gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
            await using (db.ConfigureAwait(false))
            {
                WorkspaceAnnouncementQueueState state = await GetOrCreateTrackedStateAsync(
                    db,
                    workspaceId,
                    _defaultChannelName,
                    now,
                    cancellationToken).ConfigureAwait(false);

                if (state.IsTtsMuted != isMuted)
                {
                    state.IsTtsMuted = isMuted;
                    state.UpdatedAtUtc = now;
                    changed = true;
                    _ = await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
                }
            }
        }
        finally
        {
            _ = this._gate.Release();
        }

        if (changed)
        {
            await this.PublishQueueUpdatedAsync(workspaceId, now, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public async ValueTask<bool> SkipCurrentAsync(
        Guid workspaceId,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref this._disposed) != 0, this);
        cancellationToken.ThrowIfCancellationRequested();

        DateTimeOffset now = this._timeProvider.GetUtcNow();
        List<DispatchWorkItem> toDispatch = [];
        bool skipped = false;

        await this._gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
            await using (db.ConfigureAwait(false))
            {
                List<WorkspaceAnnouncementQueueItem> items = await LoadTrackedItemsAsync(db, workspaceId, cancellationToken).ConfigureAwait(false);
                List<WorkspaceAnnouncementQueueItem> playingItems = [.. items.Where(static x => x.Status == AnnouncementItemStatus.Playing)];

                if (playingItems.Count == 0)
                {
                    return false;
                }

                List<WorkspaceAnnouncementQueueState> states = await db.WorkspaceAnnouncementQueueStates
                    .AsTracking()
                    .Where(x => x.WorkspaceId == workspaceId)
                    .ToListAsync(cancellationToken)
                    .ConfigureAwait(false);

                foreach (WorkspaceAnnouncementQueueItem playing in playingItems)
                {
                    playing.Status = AnnouncementItemStatus.Completed;
                    playing.PlayedAtUtc ??= now;

                    WorkspaceAnnouncementQueueState? channelState = states.FirstOrDefault(x => x.ChannelName == playing.ChannelName)
                        ?? states.FirstOrDefault(x => x.ChannelName == _defaultChannelName);
                    if (channelState is not null)
                    {
                        channelState.LastDispatchedAtUtc = now;
                        channelState.UpdatedAtUtc = now;
                    }
                }

                _ = CollectEligibleQueuedItems(states, items, now, toDispatch);
                _ = await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
                skipped = true;
            }
        }
        finally
        {
            _ = this._gate.Release();
        }

        await this.ExecuteDispatchesAsync(toDispatch, [], cancellationToken).ConfigureAwait(false);

        if (skipped)
        {
            await this.PublishQueueUpdatedAsync(workspaceId, now, cancellationToken, "skip").ConfigureAwait(false);
        }

        return skipped;
    }

    /// <inheritdoc />
    public async ValueTask<int> ClearQueuedAsync(
        Guid workspaceId,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref this._disposed) != 0, this);
        cancellationToken.ThrowIfCancellationRequested();

        DateTimeOffset now = this._timeProvider.GetUtcNow();
        int clearedCount = 0;

        await this._gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
            await using (db.ConfigureAwait(false))
            {
                List<WorkspaceAnnouncementQueueItem> queuedItems = await db.WorkspaceAnnouncementQueueItems
                    .AsTracking()
                    .Where(x => x.WorkspaceId == workspaceId && x.Status == AnnouncementItemStatus.Queued)
                    .ToListAsync(cancellationToken)
                    .ConfigureAwait(false);

                foreach (WorkspaceAnnouncementQueueItem item in queuedItems)
                {
                    item.Status = AnnouncementItemStatus.Dropped;
                    clearedCount++;
                }

                if (clearedCount > 0)
                {
                    _ = await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
                }
            }
        }
        finally
        {
            _ = this._gate.Release();
        }

        if (clearedCount > 0)
        {
            await this.PublishQueueUpdatedAsync(workspaceId, now, cancellationToken, "clear").ConfigureAwait(false);
        }

        return clearedCount;
    }

    /// <inheritdoc />
    public async ValueTask<bool> ReorderItemAsync(
        Guid workspaceId,
        Guid itemId,
        int newIndex,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref this._disposed) != 0, this);
        cancellationToken.ThrowIfCancellationRequested();

        DateTimeOffset now = this._timeProvider.GetUtcNow();
        bool changed = false;

        await this._gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
            await using (db.ConfigureAwait(false))
            {
                List<WorkspaceAnnouncementQueueItem> queuedItems = await db.WorkspaceAnnouncementQueueItems
                    .AsTracking()
                    .Where(x => x.WorkspaceId == workspaceId && x.Status == AnnouncementItemStatus.Queued)
                    .OrderBy(static x => x.SortOrder)
                    .ToListAsync(cancellationToken)
                    .ConfigureAwait(false);
                queuedItems = [.. queuedItems.OrderBy(static x => x.SortOrder).ThenBy(static x => x.EnqueuedAtUtc)];

                int currentIndex = queuedItems.FindIndex(x => x.Id == itemId);
                if (currentIndex < 0)
                {
                    return false;
                }

                int targetIndex = Math.Clamp(newIndex, 0, queuedItems.Count - 1);
                if (targetIndex != currentIndex)
                {
                    List<int> sortSlots = [.. queuedItems.Select(static x => x.SortOrder)];
                    WorkspaceAnnouncementQueueItem target = queuedItems[currentIndex];
                    queuedItems.RemoveAt(currentIndex);
                    queuedItems.Insert(targetIndex, target);

                    for (int i = 0; i < queuedItems.Count; i++)
                    {
                        queuedItems[i].SortOrder = i < sortSlots.Count ? sortSlots[i] : i;
                    }

                    // Ensure strictly increasing sort orders if any two slots were equal.
                    for (int i = 1; i < queuedItems.Count; i++)
                    {
                        if (queuedItems[i].SortOrder <= queuedItems[i - 1].SortOrder)
                        {
                            queuedItems[i].SortOrder = queuedItems[i - 1].SortOrder + 1;
                        }
                    }

                    _ = await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
                    changed = true;
                }
            }
        }
        finally
        {
            _ = this._gate.Release();
        }

        if (changed)
        {
            await this.PublishQueueUpdatedAsync(workspaceId, now, cancellationToken).ConfigureAwait(false);
        }

        return true;
    }

    /// <inheritdoc />
    public async ValueTask<bool> PlayNextNowAsync(
        Guid workspaceId,
        Guid itemId,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref this._disposed) != 0, this);
        cancellationToken.ThrowIfCancellationRequested();

        DateTimeOffset now = this._timeProvider.GetUtcNow();
        List<DispatchWorkItem> toDispatch = [];

        await this._gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
            await using (db.ConfigureAwait(false))
            {
                List<WorkspaceAnnouncementQueueItem> items = await LoadTrackedItemsAsync(db, workspaceId, cancellationToken).ConfigureAwait(false);
                WorkspaceAnnouncementQueueItem? item = items.FirstOrDefault(x => x.Id == itemId);
                if (item is null || item.Status is not (AnnouncementItemStatus.Queued or AnnouncementItemStatus.PendingReview))
                {
                    return false;
                }

                foreach (WorkspaceAnnouncementQueueItem active in items)
                {
                    if (active.Status == AnnouncementItemStatus.Playing && string.Equals(active.ChannelName, item.ChannelName, StringComparison.Ordinal))
                    {
                        active.Status = AnnouncementItemStatus.Completed;
                        active.PlayedAtUtc ??= now;
                    }
                }

                item.ReadyAtUtc = null;
                item.Status = AnnouncementItemStatus.Playing;
                item.PlayedAtUtc = now;

                WorkspaceAnnouncementQueueState? channelState = await db.WorkspaceAnnouncementQueueStates
                    .AsTracking()
                    .FirstOrDefaultAsync(x => x.WorkspaceId == workspaceId && x.ChannelName == item.ChannelName, cancellationToken)
                    .ConfigureAwait(false);
                if (channelState is not null)
                {
                    channelState.LastDispatchedAtUtc = now;
                    channelState.UpdatedAtUtc = now;
                }

                toDispatch.Add(CreateDispatchWorkItem(item, includeCoupledChat: item.ChatSyncMode == AnnouncementChatSyncMode.Coupled));
                _ = await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            }
        }
        finally
        {
            _ = this._gate.Release();
        }

        await this.ExecuteDispatchesAsync(toDispatch, [], cancellationToken).ConfigureAwait(false);
        await this.PublishQueueUpdatedAsync(workspaceId, now, cancellationToken).ConfigureAwait(false);
        return true;
    }

    /// <inheritdoc />
    public async ValueTask<bool> ReplayItemAsync(
        Guid workspaceId,
        Guid itemId,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref this._disposed) != 0, this);
        cancellationToken.ThrowIfCancellationRequested();

        DateTimeOffset now = this._timeProvider.GetUtcNow();
        List<DispatchWorkItem> toDispatch = [];

        await this._gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
            await using (db.ConfigureAwait(false))
            {
                List<WorkspaceAnnouncementQueueItem> items = await LoadTrackedItemsAsync(db, workspaceId, cancellationToken).ConfigureAwait(false);
                WorkspaceAnnouncementQueueItem? original = items.FirstOrDefault(x => x.Id == itemId);
                if (original is null || original.Status != AnnouncementItemStatus.Completed)
                {
                    return false;
                }

                int nextSort = items.Count > 0 ? items.Max(static x => x.SortOrder) + 1 : 0;
                WorkspaceAnnouncementQueueItem replayEntity = new()
                {
                    Id = Guid.CreateVersion7(),
                    WorkspaceId = original.WorkspaceId,
                    ChannelName = original.ChannelName,
                    PlatformId = original.PlatformId,
                    PlatformChannelId = original.PlatformChannelId,
                    TargetOverlayIdsJson = original.TargetOverlayIdsJson,
                    SortOrder = nextSort,
                    Status = AnnouncementItemStatus.Completed,
                    ChatSyncMode = original.ChatSyncMode,
                    IndependentChatChannelId = original.IndependentChatChannelId,
                    EventCategory = original.EventCategory,
                    SourcePluginId = original.SourcePluginId,
                    ActorUserId = original.ActorUserId,
                    ActorDisplayName = original.ActorDisplayName,
                    ViewerMessageText = original.ViewerMessageText,
                    SummaryText = original.SummaryText,
                    OverlayPayloadJson = original.OverlayPayloadJson,
                    CoupledChatMessageJson = original.CoupledChatMessageJson,
                    EnqueuedAtUtc = now,
                    PlayedAtUtc = now,
                    RedactedMessageOverride = original.RedactedMessageOverride,
                    KeepAcrossStreams = original.KeepAcrossStreams,
                    IsReplay = true,
                    MetadataJson = original.MetadataJson,
                };

                _ = db.WorkspaceAnnouncementQueueItems.Add(replayEntity);
                _ = await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

                toDispatch.Add(CreateDispatchWorkItem(replayEntity, includeCoupledChat: replayEntity.ChatSyncMode == AnnouncementChatSyncMode.Coupled));
            }
        }
        finally
        {
            _ = this._gate.Release();
        }

        await this.ExecuteDispatchesAsync(toDispatch, [], cancellationToken).ConfigureAwait(false);
        await this.PublishQueueUpdatedAsync(workspaceId, now, cancellationToken).ConfigureAwait(false);
        return true;
    }

    /// <inheritdoc />
    public async ValueTask<bool> AcknowledgePlaybackCompletedAsync(
        Guid workspaceId,
        Guid itemId,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref this._disposed) != 0, this);
        cancellationToken.ThrowIfCancellationRequested();

        DateTimeOffset now = this._timeProvider.GetUtcNow();
        List<DispatchWorkItem> toDispatch = [];
        bool acknowledged = false;

        await this._gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
            await using (db.ConfigureAwait(false))
            {
                List<WorkspaceAnnouncementQueueItem> items = await LoadTrackedItemsAsync(db, workspaceId, cancellationToken).ConfigureAwait(false);
                WorkspaceAnnouncementQueueItem? playing = items.FirstOrDefault(x => x.Id == itemId && x.Status == AnnouncementItemStatus.Playing);
                if (playing is null)
                {
                    return false;
                }

                List<WorkspaceAnnouncementQueueState> states = await db.WorkspaceAnnouncementQueueStates
                    .AsTracking()
                    .Where(x => x.WorkspaceId == workspaceId)
                    .ToListAsync(cancellationToken)
                    .ConfigureAwait(false);

                playing.Status = AnnouncementItemStatus.Completed;
                playing.PlayedAtUtc ??= now;

                WorkspaceAnnouncementQueueState? channelState = states.FirstOrDefault(x => x.ChannelName == playing.ChannelName)
                    ?? states.FirstOrDefault(x => x.ChannelName == _defaultChannelName);
                if (channelState is not null)
                {
                    channelState.LastDispatchedAtUtc = now;
                    channelState.UpdatedAtUtc = now;
                }

                _ = CollectEligibleQueuedItems(states, items, now, toDispatch);
                _ = await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
                acknowledged = true;
            }
        }
        finally
        {
            _ = this._gate.Release();
        }

        await this.ExecuteDispatchesAsync(toDispatch, [], cancellationToken).ConfigureAwait(false);

        if (acknowledged)
        {
            await this.PublishQueueUpdatedAsync(workspaceId, now, cancellationToken).ConfigureAwait(false);
        }

        return acknowledged;
    }

    /// <inheritdoc />
    public async ValueTask<int> HandleMidPlaybackHiddenAsync(
        Guid workspaceId,
        Guid overlayId,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref this._disposed) != 0, this);
        cancellationToken.ThrowIfCancellationRequested();

        DateTimeOffset now = this._timeProvider.GetUtcNow();
        int handled = 0;

        await this._gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
            await using (db.ConfigureAwait(false))
            {
                List<WorkspaceAnnouncementQueueItem> items = await LoadTrackedItemsAsync(db, workspaceId, cancellationToken).ConfigureAwait(false);
                List<WorkspaceAnnouncementQueueState> states = await db.WorkspaceAnnouncementQueueStates
                    .AsTracking()
                    .Where(x => x.WorkspaceId == workspaceId)
                    .ToListAsync(cancellationToken)
                    .ConfigureAwait(false);

                foreach (WorkspaceAnnouncementQueueItem playing in items.Where(static x => x.Status == AnnouncementItemStatus.Playing))
                {
                    List<Guid>? targetOverlayIds = DeserializeGuidList(playing.TargetOverlayIdsJson);
                    if (targetOverlayIds is not null && targetOverlayIds.Count > 0 && !targetOverlayIds.Contains(overlayId))
                    {
                        continue;
                    }

                    WorkspaceAnnouncementQueueState? channelState = states.FirstOrDefault(x => x.ChannelName == playing.ChannelName)
                        ?? states.FirstOrDefault(x => x.ChannelName == _defaultChannelName);
                    MidPlaybackHidePolicy hidePolicy = channelState?.MidPlaybackHidePolicy ?? MidPlaybackHidePolicy.RequeueAtHead;

                    if (hidePolicy == MidPlaybackHidePolicy.RequeueAtHead)
                    {
                        int minSortOrder = items
                            .Where(static x => x.Status == AnnouncementItemStatus.Queued)
                            .Select(static x => x.SortOrder)
                            .DefaultIfEmpty(0)
                            .Min();
                        playing.Status = AnnouncementItemStatus.Queued;
                        playing.PlayedAtUtc = null;
                        playing.SortOrder = minSortOrder - 1;
                    }
                    else
                    {
                        playing.Status = AnnouncementItemStatus.Completed;
                        playing.PlayedAtUtc ??= now;
                    }

                    handled++;
                }

                if (handled > 0)
                {
                    _ = await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
                }
            }
        }
        finally
        {
            _ = this._gate.Release();
        }

        if (handled > 0)
        {
            await this.PublishQueueUpdatedAsync(workspaceId, now, cancellationToken).ConfigureAwait(false);
        }

        return handled;
    }

    /// <inheritdoc />
    public async ValueTask SetManualPauseUntilAsync(
        Guid workspaceId,
        DateTimeOffset? resumeAtUtc,
        string? channelName = null,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref this._disposed) != 0, this);
        cancellationToken.ThrowIfCancellationRequested();

        AnnouncementHoldScope scope = string.IsNullOrWhiteSpace(channelName)
            ? AnnouncementHoldScope.All
            : AnnouncementHoldScope.Channel;

        if (resumeAtUtc is null)
        {
            await this.ClearHoldReasonAsync(workspaceId, QueuePauseReason.Manual, scope, channelName, cancellationToken).ConfigureAwait(false);
            return;
        }

        DateTimeOffset now = this._timeProvider.GetUtcNow();
        if (resumeAtUtc.Value <= now)
        {
            await this.ClearHoldReasonAsync(workspaceId, QueuePauseReason.Manual, scope, channelName, cancellationToken).ConfigureAwait(false);
            return;
        }

        string stateKey = BuildHoldStateKey(scope, channelName);
        bool changed = false;

        await this._gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            StreamActionsDbContext db = await this._dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
            await using (db.ConfigureAwait(false))
            {
                WorkspaceAnnouncementQueueState state = await GetOrCreateTrackedStateAsync(db, workspaceId, stateKey, now, cancellationToken).ConfigureAwait(false);
                QueuePauseReason updated = state.ActivePauseReasons | QueuePauseReason.Manual;
                if (updated != state.ActivePauseReasons || state.ManualPausedUntilUtc != resumeAtUtc.Value)
                {
                    state.ActivePauseReasons = updated;
                    state.ManualPausedUntilUtc = resumeAtUtc.Value;
                    state.UpdatedAtUtc = now;
                    changed = true;
                    _ = await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
                }
            }
        }
        finally
        {
            _ = this._gate.Release();
        }

        if (changed)
        {
            await this.PublishQueueUpdatedAsync(workspaceId, now, cancellationToken, "pause", stateKey).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (Interlocked.Exchange(ref this._disposed, 1) != 0)
        {
            return;
        }

        this._gate.Dispose();
    }

    /// <summary>
    /// Resolves <see cref="WorkspaceResourceQuotas.MaxQueuedAnnouncementsPerWorkspace"/> via a fresh DI scope when configured.
    /// </summary>
    private async ValueTask<int?> ResolveQuotaMaxQueuedAsync(Guid workspaceId, CancellationToken cancellationToken)
    {
        if (this._scopeFactory is null)
        {
            return null;
        }

        AsyncServiceScope scope = this._scopeFactory.CreateAsyncScope();
        await using (scope.ConfigureAwait(false))
        {
            IPermissionService? permissionService = scope.ServiceProvider.GetService<IPermissionService>();
            if (permissionService is null)
            {
                return null;
            }

            WorkspaceResourceQuotas quotas = await permissionService
                .GetEffectiveResourceQuotasAsync(workspaceId, cancellationToken)
                .ConfigureAwait(false);
            return Math.Max(1, quotas.EffectiveMaxQueuedAnnouncementsPerWorkspace);
        }
    }

    /// <summary>
    /// Dispatches overlay alerts and outbound chat messages outside <see cref="_gate"/>.
    /// </summary>
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Dispatch failures are logged and isolated so one failing sink does not break queue progression.")]
    private async ValueTask ExecuteDispatchesAsync(
        List<DispatchWorkItem> toDispatch,
        List<OutboundChatMessage> immediateChats,
        CancellationToken cancellationToken)
    {
        if (this._outboundChatDispatcher is not null)
        {
            foreach (OutboundChatMessage chatMessage in immediateChats)
            {
                try
                {
                    await this._outboundChatDispatcher.EnqueueAsync(chatMessage, cancellationToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    LogDispatchError(this._logger, chatMessage.WorkspaceId, ex);
                }
            }
        }

        foreach (DispatchWorkItem workItem in toDispatch)
        {
            if (this._overlayDispatcher is not null)
            {
                try
                {
                    if (!string.IsNullOrWhiteSpace(workItem.OverlayFile))
                    {
                        await this._overlayDispatcher.DispatchAlertAsync(
                            workItem.WorkspaceId,
                            workItem.OverlayFile,
                            workItem.OverlayDurationSeconds,
                            workItem.OverlayVolume,
                            workItem.OverlayCss,
                            workItem.OverlayMessage,
                            cancellationToken).ConfigureAwait(false);
                    }
                    else if (!string.IsNullOrWhiteSpace(workItem.OverlayMessage))
                    {
                        await this._overlayDispatcher.DispatchAlertTextAsync(
                            workItem.WorkspaceId,
                            workItem.OverlayMessage,
                            workItem.OverlayDurationSeconds,
                            workItem.OverlayCss,
                            cancellationToken).ConfigureAwait(false);
                    }
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    LogDispatchError(this._logger, workItem.WorkspaceId, ex);
                }
            }

            if (workItem.CoupledChatMessage is not null && this._outboundChatDispatcher is not null)
            {
                try
                {
                    await this._outboundChatDispatcher.EnqueueAsync(workItem.CoupledChatMessage, cancellationToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    LogDispatchError(this._logger, workItem.WorkspaceId, ex);
                }
            }
        }
    }

    /// <summary>
    /// Publishes an <see cref="AnnouncementQueueUpdatedEvent"/> and <see cref="ClusterAnnouncementQueueChangedEvent"/> when an event bus is configured.
    /// </summary>
    private async ValueTask PublishQueueUpdatedAsync(
        Guid workspaceId,
        DateTimeOffset updatedAtUtc,
        CancellationToken cancellationToken,
        string changeKind = "updated",
        string? channelName = null)
    {
        if (this._eventBus is null)
        {
            return;
        }

        await this._eventBus
            .PublishAsync(new AnnouncementQueueUpdatedEvent(workspaceId, updatedAtUtc), cancellationToken)
            .ConfigureAwait(false);

        string originInstanceId = this._nodeTopology?.InstanceId ?? Environment.MachineName;
        string effectiveChannel = string.IsNullOrWhiteSpace(channelName) ? _defaultChannelName : channelName.Trim();
        await this._eventBus
            .PublishAsync(
                new ClusterAnnouncementQueueChangedEvent(
                    workspaceId,
                    effectiveChannel,
                    changeKind,
                    originInstanceId,
                    updatedAtUtc),
                cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>
    /// Publishes any pending <see cref="ModerationEvent"/> notifications when an event bus is configured.
    /// </summary>
    private async ValueTask PublishModerationEventsAsync(
        List<ModerationEvent> moderationEvents,
        CancellationToken cancellationToken)
    {
        if (this._eventBus is null || moderationEvents.Count == 0)
        {
            return;
        }

        foreach (ModerationEvent evt in moderationEvents)
        {
            await this._eventBus.PublishAsync(evt, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Loads all tracked <see cref="WorkspaceAnnouncementQueueItem"/> rows for <paramref name="workspaceId"/> ordered by <see cref="WorkspaceAnnouncementQueueItem.SortOrder"/>.
    /// </summary>
    private static async Task<List<WorkspaceAnnouncementQueueItem>> LoadTrackedItemsAsync(
        StreamActionsDbContext db,
        Guid workspaceId,
        CancellationToken cancellationToken)
    {
        List<WorkspaceAnnouncementQueueItem> items = await db.WorkspaceAnnouncementQueueItems
            .AsTracking()
            .Where(x => x.WorkspaceId == workspaceId)
            .OrderBy(static x => x.SortOrder)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        return [.. items.OrderBy(static x => x.SortOrder).ThenBy(static x => x.EnqueuedAtUtc)];
    }

    /// <summary>
    /// Retrieves or creates a tracked <see cref="WorkspaceAnnouncementQueueState"/> row for <paramref name="channelKey"/>.
    /// </summary>
    private static async ValueTask<WorkspaceAnnouncementQueueState> GetOrCreateTrackedStateAsync(
        StreamActionsDbContext db,
        Guid workspaceId,
        string channelKey,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        WorkspaceAnnouncementQueueState? existing = await db.WorkspaceAnnouncementQueueStates
            .AsTracking()
            .FirstOrDefaultAsync(x => x.WorkspaceId == workspaceId && x.ChannelName == channelKey, cancellationToken)
            .ConfigureAwait(false);

        if (existing is not null)
        {
            return existing;
        }

        WorkspaceAnnouncementQueueState created = CreateState(workspaceId, channelKey, template: null, now);
        _ = db.WorkspaceAnnouncementQueueStates.Add(created);
        return created;
    }

    /// <summary>
    /// Ensures a tracked <see cref="WorkspaceAnnouncementQueueState"/> exists inside <paramref name="states"/>.
    /// </summary>
    private static ValueTask<WorkspaceAnnouncementQueueState> EnsureTrackedChannelStateAsync(
        StreamActionsDbContext db,
        List<WorkspaceAnnouncementQueueState> states,
        Guid workspaceId,
        string channelKey,
        WorkspaceAnnouncementQueueState? template,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        WorkspaceAnnouncementQueueState? existing = states.FirstOrDefault(x => string.Equals(x.ChannelName, channelKey, StringComparison.Ordinal));
        if (existing is not null)
        {
            return ValueTask.FromResult(existing);
        }

        WorkspaceAnnouncementQueueState created = CreateState(workspaceId, channelKey, template, now);
        _ = db.WorkspaceAnnouncementQueueStates.Add(created);
        states.Add(created);
        return ValueTask.FromResult(created);
    }

    /// <summary>
    /// Creates a new <see cref="WorkspaceAnnouncementQueueState"/> entity with defaults or copied policy settings.
    /// </summary>
    private static WorkspaceAnnouncementQueueState CreateState(
        Guid workspaceId,
        string channelKey,
        WorkspaceAnnouncementQueueState? template,
        DateTimeOffset now) =>
        new()
        {
            Id = Guid.CreateVersion7(),
            WorkspaceId = workspaceId,
            ChannelName = channelKey,
            ActivePauseReasons = QueuePauseReason.None,
            IsTtsMuted = template?.IsTtsMuted ?? false,
            AutoHoldWhenNoVisibleRenderer = template?.AutoHoldWhenNoVisibleRenderer ?? true,
            MidPlaybackHidePolicy = template?.MidPlaybackHidePolicy ?? MidPlaybackHidePolicy.RequeueAtHead,
            InterAlertDelayMs = template?.InterAlertDelayMs ?? 500,
            ChatSyncMode = template?.ChatSyncMode ?? AnnouncementChatSyncMode.Coupled,
            MaxQueueDepth = template?.MaxQueueDepth ?? 250,
            OverflowPolicy = template?.OverflowPolicy ?? AnnouncementOverflowPolicy.DropOldest,
            ItemTtlSeconds = template?.ItemTtlSeconds ?? 3600,
            StreamOfflinePolicy = template?.StreamOfflinePolicy ?? StreamOfflinePolicy.ExpireAfterPostStreamGrace,
            ReviewDelayEnabled = template?.ReviewDelayEnabled ?? false,
            ReviewDelayCategoriesJson = template?.ReviewDelayCategoriesJson,
            DefaultReviewDelaySeconds = template?.DefaultReviewDelaySeconds ?? 0,
            PerCategoryReviewDelayJson = template?.PerCategoryReviewDelayJson,
            ModerationHoldTtlSeconds = template?.ModerationHoldTtlSeconds ?? 1800,
            MaxModerationHoldDepth = template?.MaxModerationHoldDepth ?? 100,
            IsStreamOnline = template?.IsStreamOnline ?? true,
            PostStreamGraceExpiresAtUtc = template?.PostStreamGraceExpiresAtUtc,
            UpdatedAtUtc = now,
        };

    /// <summary>
    /// Evaluates timed manual pause expirations, playback duration timeouts, item TTLs, offline grace expirations, moderation hold TTLs, and pre-air review auto-approvals.
    /// </summary>
    private static int ApplyStateAndItemExpirations(
        List<WorkspaceAnnouncementQueueState> states,
        List<WorkspaceAnnouncementQueueItem> items,
        DateTimeOffset now,
        List<OutboundChatMessage> immediateChats)
    {
        int transitions = 0;

        foreach (WorkspaceAnnouncementQueueState state in states)
        {
            if ((state.ActivePauseReasons & QueuePauseReason.Manual) != 0
                && state.ManualPausedUntilUtc is not null
                && now >= state.ManualPausedUntilUtc.Value)
            {
                state.ActivePauseReasons &= ~QueuePauseReason.Manual;
                state.ManualPausedUntilUtc = null;
                state.UpdatedAtUtc = now;
                transitions++;
            }
        }

        WorkspaceAnnouncementQueueState? defaultState = states.FirstOrDefault(static x => x.ChannelName == _defaultChannelName);

        foreach (WorkspaceAnnouncementQueueItem item in items)
        {
            if (item.Status == AnnouncementItemStatus.Playing && item.PlayedAtUtc is not null)
            {
                OverlayPayloadDto payload = DeserializeOverlayPayload(item.OverlayPayloadJson);
                TimeSpan duration = TimeSpan.FromSeconds(Math.Max(0d, payload.OverlayDurationSeconds));
                DateTimeOffset expectedEnd = item.PlayedAtUtc.Value + duration;
                if (now >= expectedEnd)
                {
                    item.Status = AnnouncementItemStatus.Completed;
                    WorkspaceAnnouncementQueueState? channelState = states.FirstOrDefault(x => x.ChannelName == item.ChannelName) ?? defaultState;
                    if (channelState is not null)
                    {
                        channelState.LastDispatchedAtUtc = expectedEnd;
                        channelState.UpdatedAtUtc = now;
                    }

                    transitions++;
                }

                continue;
            }

            if (item.Status == AnnouncementItemStatus.HeldForModeration)
            {
                DateTimeOffset modExpiry = item.HeldExpiresAtUtc ?? DateTimeOffset.MaxValue;
                DateTimeOffset graceExpiry = item.OfflineGraceExpiresAtUtc ?? DateTimeOffset.MaxValue;
                DateTimeOffset effectiveExpiry = modExpiry <= graceExpiry ? modExpiry : graceExpiry;

                if (now >= effectiveExpiry)
                {
                    item.Status = AnnouncementItemStatus.Expired;
                    transitions++;
                }

                continue;
            }

            if (item.Status is AnnouncementItemStatus.Queued or AnnouncementItemStatus.PendingReview)
            {
                if (item.ExpiresAtUtc is not null && now >= item.ExpiresAtUtc.Value)
                {
                    item.Status = AnnouncementItemStatus.Expired;
                    transitions++;
                    continue;
                }

                if (!item.KeepAcrossStreams
                    && item.OfflineGraceExpiresAtUtc is not null
                    && now >= item.OfflineGraceExpiresAtUtc.Value)
                {
                    item.Status = AnnouncementItemStatus.Expired;
                    transitions++;
                    continue;
                }

                if (item.Status == AnnouncementItemStatus.PendingReview
                    && item.ReadyAtUtc is not null
                    && now >= item.ReadyAtUtc.Value)
                {
                    item.Status = AnnouncementItemStatus.Queued;
                    item.ReadyAtUtc = null;
                    TryQueueImmediateChatMessage(item, immediateChats);
                    transitions++;
                }
            }
        }

        return transitions;
    }

    /// <summary>
    /// Collects eligible queued items for sequential dispatch per channel while honoring active holds and <see cref="WorkspaceAnnouncementQueueState.InterAlertDelayMs"/>.
    /// </summary>
    private static int CollectEligibleQueuedItems(
        List<WorkspaceAnnouncementQueueState> states,
        List<WorkspaceAnnouncementQueueItem> items,
        DateTimeOffset now,
        List<DispatchWorkItem> toDispatch)
    {
        int dispatchedCount = 0;
        WorkspaceAnnouncementQueueState? defaultState = states.FirstOrDefault(static x => x.ChannelName == _defaultChannelName);

        foreach (WorkspaceAnnouncementQueueItem item in items.OrderBy(static x => x.SortOrder).ThenBy(static x => x.EnqueuedAtUtc))
        {
            if (item.Status != AnnouncementItemStatus.Queued)
            {
                continue;
            }

            bool isFollow = string.Equals(item.EventCategory, "follow", StringComparison.OrdinalIgnoreCase);
            AnnouncementHoldScope scope = isFollow ? AnnouncementHoldScope.FollowAlerts : AnnouncementHoldScope.All;
            string holdLookupChannel = item.ChannelName != _defaultChannelName
                ? item.ChannelName
                : NormalizeChannelName(item.PlatformChannelId);

            if (ComputeEffectiveHolds(states, scope, holdLookupChannel) != QueuePauseReason.None)
            {
                continue;
            }

            WorkspaceAnnouncementQueueState? channelState = states.FirstOrDefault(x => x.ChannelName == item.ChannelName) ?? defaultState;
            if (!CanDispatchNext(channelState, items, item.ChannelName, now))
            {
                continue;
            }

            item.Status = AnnouncementItemStatus.Playing;
            item.PlayedAtUtc = now;
            if (channelState is not null)
            {
                channelState.LastDispatchedAtUtc = now;
                channelState.UpdatedAtUtc = now;
            }

            toDispatch.Add(CreateDispatchWorkItem(item, includeCoupledChat: item.ChatSyncMode == AnnouncementChatSyncMode.Coupled));
            dispatchedCount++;
        }

        return dispatchedCount;
    }

    /// <summary>
    /// Determines whether another item in <paramref name="channelName"/> may begin playback at <paramref name="now"/>.
    /// </summary>
    private static bool CanDispatchNext(
        WorkspaceAnnouncementQueueState? channelState,
        List<WorkspaceAnnouncementQueueItem> items,
        string channelName,
        DateTimeOffset now)
    {
        bool anyPlayingInChannel = items.Any(x =>
            x.Status == AnnouncementItemStatus.Playing
            && string.Equals(x.ChannelName, channelName, StringComparison.Ordinal));
        if (anyPlayingInChannel)
        {
            return false;
        }

        int interAlertDelayMs = Math.Max(0, channelState?.InterAlertDelayMs ?? 500);
        return interAlertDelayMs <= 0 || channelState?.LastDispatchedAtUtc is not DateTimeOffset lastAnchor || now >= lastAnchor + TimeSpan.FromMilliseconds(interAlertDelayMs);
    }

    /// <summary>
    /// Computes the combined <see cref="QueuePauseReason"/> bitmask for a target scope and normalized channel.
    /// </summary>
    private static QueuePauseReason ComputeEffectiveHolds(
        List<WorkspaceAnnouncementQueueState> states,
        AnnouncementHoldScope scope,
        string normalizedChannel)
    {
        QueuePauseReason active = GetStateFlags(states, _defaultChannelName);

        if (!string.IsNullOrEmpty(normalizedChannel) && normalizedChannel != _defaultChannelName)
        {
            active |= GetStateFlags(states, normalizedChannel);
        }

        if (scope == AnnouncementHoldScope.FollowAlerts)
        {
            active |= GetStateFlags(states, $"{_followScopePrefix}{_defaultChannelName}");
            if (!string.IsNullOrEmpty(normalizedChannel) && normalizedChannel != _defaultChannelName)
            {
                active |= GetStateFlags(states, $"{_followScopePrefix}{normalizedChannel}");
            }
        }

        return active;
    }

    /// <summary>
    /// Extracts active hold flags from a named state row.
    /// </summary>
    private static QueuePauseReason GetStateFlags(List<WorkspaceAnnouncementQueueState> states, string channelKey)
    {
        WorkspaceAnnouncementQueueState? match = states.FirstOrDefault(x => string.Equals(x.ChannelName, channelKey, StringComparison.Ordinal));
        return match?.ActivePauseReasons ?? QueuePauseReason.None;
    }

    /// <summary>
    /// Enforces total active item quota across <c>Queued</c>, <c>PendingReview</c>, and <c>HeldForModeration</c>.
    /// </summary>
    private static void EnforceTotalActiveQuota(List<WorkspaceAnnouncementQueueItem> items, int maxActive)
    {
        int activeCount = items.Count(static x => IsActiveQuotaStatus(x.Status));
        while (activeCount >= maxActive)
        {
            WorkspaceAnnouncementQueueItem? victim = items
                .Where(static x => x.Status == AnnouncementItemStatus.Queued)
                .OrderBy(static x => x.SortOrder)
                .ThenBy(static x => x.EnqueuedAtUtc)
                .FirstOrDefault()
                ?? items
                    .Where(static x => x.Status is AnnouncementItemStatus.PendingReview or AnnouncementItemStatus.HeldForModeration)
                    .OrderBy(static x => x.EnqueuedAtUtc)
                    .ThenBy(static x => x.SortOrder)
                    .FirstOrDefault();

            if (victim is null)
            {
                break;
            }

            victim.Status = AnnouncementItemStatus.Dropped;
            activeCount--;
        }
    }

    /// <summary>
    /// Applies the configured <see cref="AnnouncementOverflowPolicy"/> to free capacity or coalesce overflow items.
    /// </summary>
    private static bool TryMakeRoomForCleanItem(
        WorkspaceAnnouncementQueueState state,
        List<WorkspaceAnnouncementQueueItem> items,
        AnnouncementEnqueueRequest request,
        out WorkspaceAnnouncementQueueItem? coalescedTarget)
    {
        coalescedTarget = null;
        AnnouncementOverflowPolicy policy = state.OverflowPolicy;

        if (policy == AnnouncementOverflowPolicy.DropLowestPriority)
        {
            int incomingRank = GetCategoryPriorityRank(request.EventCategory);
            WorkspaceAnnouncementQueueItem? lowest = items
                .Where(static x => x.Status == AnnouncementItemStatus.Queued)
                .OrderBy(static x => GetCategoryPriorityRank(x.EventCategory))
                .ThenBy(static x => x.SortOrder)
                .ThenBy(static x => x.EnqueuedAtUtc)
                .FirstOrDefault();

            if (lowest is not null && GetCategoryPriorityRank(lowest.EventCategory) <= incomingRank)
            {
                lowest.Status = AnnouncementItemStatus.Dropped;
                return true;
            }

            return false;
        }

        if (policy == AnnouncementOverflowPolicy.CoalesceSummary)
        {
            bool incomingIsFollow = string.Equals(request.EventCategory, "follow", StringComparison.OrdinalIgnoreCase);
            List<WorkspaceAnnouncementQueueItem> queuedFollows =
            [
                .. items
                    .Where(static x => x.Status == AnnouncementItemStatus.Queued
                        && string.Equals(x.EventCategory, "follow", StringComparison.OrdinalIgnoreCase))
                    .OrderBy(static x => x.SortOrder)
                    .ThenBy(static x => x.EnqueuedAtUtc),
            ];

            if (incomingIsFollow && queuedFollows.Count >= 1)
            {
                WorkspaceAnnouncementQueueItem target = queuedFollows[0];
                int updatedCount = GetCoalescedCount(target.MetadataJson) + 1;
                ApplyCoalescedSummary(target, updatedCount);
                coalescedTarget = target;
                return false;
            }

            if (queuedFollows.Count >= 2)
            {
                WorkspaceAnnouncementQueueItem target = queuedFollows[0];
                WorkspaceAnnouncementQueueItem victim = queuedFollows[1];
                int updatedCount = GetCoalescedCount(target.MetadataJson) + GetCoalescedCount(victim.MetadataJson);
                ApplyCoalescedSummary(target, updatedCount);
                victim.Status = AnnouncementItemStatus.Dropped;
                return true;
            }
        }

        WorkspaceAnnouncementQueueItem? oldestQueued = items
            .Where(static x => x.Status == AnnouncementItemStatus.Queued)
            .OrderBy(static x => x.SortOrder)
            .ThenBy(static x => x.EnqueuedAtUtc)
            .FirstOrDefault();

        if (oldestQueued is not null)
        {
            oldestQueued.Status = AnnouncementItemStatus.Dropped;
            return true;
        }

        return false;
    }

    /// <summary>
    /// Updates an existing follow item into a coalesced summary item.
    /// </summary>
    private static void ApplyCoalescedSummary(WorkspaceAnnouncementQueueItem target, int count)
    {
        string summary = $"{count} new follows";
        target.SummaryText = summary;
        target.ViewerMessageText = null;

        OverlayPayloadDto existingOverlay = DeserializeOverlayPayload(target.OverlayPayloadJson);
        target.OverlayPayloadJson = JsonSerializer.Serialize(
            existingOverlay with { OverlayMessage = summary },
            _jsonOptions);

        if (!string.IsNullOrWhiteSpace(target.CoupledChatMessageJson))
        {
            OutboundChatMessage? existingChat = DeserializeChatMessage(target.CoupledChatMessageJson);
            if (existingChat is not null)
            {
                target.CoupledChatMessageJson = JsonSerializer.Serialize(
                    existingChat with { Message = summary },
                    _jsonOptions);
            }
        }

        Dictionary<string, string> meta = DeserializeMetadata(target.MetadataJson) is { } existingMeta
            ? new Dictionary<string, string>(existingMeta, StringComparer.OrdinalIgnoreCase)
            : new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        meta["is_coalesced_summary"] = "true";
        meta["coalesced_count"] = count.ToString(CultureInfo.InvariantCulture);
        target.MetadataJson = JsonSerializer.Serialize(meta, _jsonOptions);
    }

    /// <summary>
    /// Extracts the coalesced item count from serialized metadata JSON.
    /// </summary>
    private static int GetCoalescedCount(string? metadataJson)
    {
        Dictionary<string, string>? metadata = DeserializeMetadata(metadataJson);
        return metadata is not null
            && metadata.TryGetValue("coalesced_count", out string? rawCount)
            && int.TryParse(rawCount, NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed)
            && parsed > 0
                ? parsed
                : 1;
    }

    /// <summary>
    /// Returns the overflow priority rank for an event category.
    /// </summary>
    private static int GetCategoryPriorityRank(string eventCategory) => string.Equals(eventCategory, "follow", StringComparison.OrdinalIgnoreCase)
            ? 1
            : eventCategory.Trim().ToUpperInvariant() switch
            {
                "SUB" or "SUBSCRIBE" or "RESUB" or "GIFT_SUB" or "GIFTSUB" or "CHEER" or "BITS" or "TIP" or "DONATION" or "SUPERCHAT" or "SUPER_CHAT" => 3,
                _ => 2,
            };

    /// <summary>
    /// Enqueues an immediate outbound chat message for <see cref="AnnouncementChatSyncMode.OverlayOnly"/> or <see cref="AnnouncementChatSyncMode.Independent"/>.
    /// </summary>
    private static void TryQueueImmediateChatMessage(
        WorkspaceAnnouncementQueueItem entity,
        List<OutboundChatMessage> immediateChats)
    {
        if (entity.ChatSyncMode == AnnouncementChatSyncMode.Coupled
            || string.IsNullOrWhiteSpace(entity.CoupledChatMessageJson))
        {
            return;
        }

        OutboundChatMessage? chat = DeserializeChatMessage(entity.CoupledChatMessageJson);
        if (chat is not null)
        {
            immediateChats.Add(chat);
        }
    }

    /// <summary>
    /// Creates an entity row from an enqueue request.
    /// </summary>
    private static WorkspaceAnnouncementQueueItem CreateEntity(
        Guid itemId,
        AnnouncementEnqueueRequest request,
        string normalizedChannelName,
        AnnouncementItemStatus status,
        AnnouncementChatSyncMode syncMode,
        bool keepAcrossStreams,
        bool isModerationHeld,
        string? moderationHoldReason,
        string? matchedModerationRule,
        string? moderationFilterCategory,
        string? normalizedMatchedText,
        DateTimeOffset enqueuedAtUtc,
        int sortOrder)
    {
        OverlayPayloadDto overlayPayload = new(
            request.OverlayMessage,
            request.OverlayFile,
            request.OverlayDurationSeconds,
            request.OverlayVolume,
            request.OverlayCss);

        string? chatJson = null;
        if (!string.IsNullOrWhiteSpace(request.ChatMessageText))
        {
            string targetChannel = syncMode == AnnouncementChatSyncMode.Independent
                && !string.IsNullOrWhiteSpace(request.IndependentChatChannelId)
                    ? request.IndependentChatChannelId.Trim()
                    : request.ChannelId;

            OutboundChatMessage chatMessage = new(
                request.WorkspaceId,
                request.PlatformId,
                targetChannel,
                request.ChatMessageText,
                OutboundChatPriority.EventAnnouncement,
                Source: OutboundChatMessageSource.EventAnnouncement);
            chatJson = JsonSerializer.Serialize(chatMessage, _jsonOptions);
        }

        return new WorkspaceAnnouncementQueueItem
        {
            Id = itemId,
            WorkspaceId = request.WorkspaceId,
            ChannelName = normalizedChannelName,
            PlatformId = request.PlatformId,
            PlatformChannelId = request.ChannelId,
            TargetOverlayIdsJson = request.TargetOverlayIds is null
                ? null
                : JsonSerializer.Serialize(request.TargetOverlayIds, _jsonOptions),
            SortOrder = sortOrder,
            Status = status,
            ChatSyncMode = syncMode,
            IndependentChatChannelId = request.IndependentChatChannelId,
            EventCategory = request.EventCategory,
            SourcePluginId = request.SourcePluginId,
            ActorUserId = request.ActorUserId,
            ActorDisplayName = request.ActorDisplayName,
            ViewerMessageText = request.ViewerMessageText,
            SummaryText = request.OverlayMessage ?? request.ChatMessageText,
            OverlayPayloadJson = JsonSerializer.Serialize(overlayPayload, _jsonOptions),
            CoupledChatMessageJson = chatJson,
            EnqueuedAtUtc = enqueuedAtUtc,
            ModerationMatchedRuleId = isModerationHeld ? matchedModerationRule : null,
            ModerationFilterCategory = isModerationHeld ? moderationFilterCategory : null,
            ModerationReason = isModerationHeld ? moderationHoldReason : null,
            NormalizedMatchedText = isModerationHeld ? normalizedMatchedText : null,
            KeepAcrossStreams = keepAcrossStreams,
            IsReplay = false,
            MetadataJson = request.Metadata is null
                ? null
                : JsonSerializer.Serialize(request.Metadata, _jsonOptions),
        };
    }

    /// <summary>
    /// Replaces viewer-supplied text with an explicit moderator-supplied redacted message override.
    /// </summary>
    private static void ApplyRedactedMessageOverride(WorkspaceAnnouncementQueueItem item, string redactedMessageOverride)
    {
        item.RedactedMessageOverride = redactedMessageOverride;
        item.ViewerMessageText = null;
        item.SummaryText = redactedMessageOverride;

        OverlayPayloadDto overlay = DeserializeOverlayPayload(item.OverlayPayloadJson);
        item.OverlayPayloadJson = JsonSerializer.Serialize(
            overlay with { OverlayMessage = redactedMessageOverride },
            _jsonOptions);

        if (!string.IsNullOrWhiteSpace(item.CoupledChatMessageJson))
        {
            OutboundChatMessage? chat = DeserializeChatMessage(item.CoupledChatMessageJson);
            if (chat is not null)
            {
                item.CoupledChatMessageJson = JsonSerializer.Serialize(
                    chat with { Message = redactedMessageOverride },
                    _jsonOptions);
            }
        }
    }

    /// <summary>
    /// Strips viewer-supplied message text from overlay and coupled chat payloads upon approval.
    /// </summary>
    private static void StripViewerMessageFromEntity(WorkspaceAnnouncementQueueItem item)
    {
        string? rawViewerMessage = item.ViewerMessageText;
        item.ViewerMessageText = null;

        if (string.IsNullOrWhiteSpace(rawViewerMessage))
        {
            return;
        }

        OverlayPayloadDto overlay = DeserializeOverlayPayload(item.OverlayPayloadJson);
        string? cleanedOverlay = RemoveViewerFragment(overlay.OverlayMessage, rawViewerMessage);
        item.OverlayPayloadJson = JsonSerializer.Serialize(
            overlay with { OverlayMessage = cleanedOverlay },
            _jsonOptions);
        item.SummaryText = cleanedOverlay;

        if (!string.IsNullOrWhiteSpace(item.CoupledChatMessageJson))
        {
            OutboundChatMessage? chat = DeserializeChatMessage(item.CoupledChatMessageJson);
            if (chat is not null)
            {
                string? cleanedChat = RemoveViewerFragment(chat.Message, rawViewerMessage);
                item.CoupledChatMessageJson = cleanedChat is null
                    ? null
                    : JsonSerializer.Serialize(chat with { Message = cleanedChat }, _jsonOptions);
            }
        }
    }

    /// <summary>
    /// Removes a viewer message fragment while preserving the base event summary.
    /// </summary>
    private static string? RemoveViewerFragment(string? text, string viewerMessage)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return text;
        }

        if (string.Equals(text.Trim(), viewerMessage.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        string replaced = text.Replace(viewerMessage, string.Empty, StringComparison.OrdinalIgnoreCase)
            .Trim()
            .TrimEnd(':', '-', ' ')
            .Trim();

        return replaced.Length == 0 ? null : replaced;
    }

    /// <summary>
    /// Creates an immutable dispatch payload from a persisted item.
    /// </summary>
    private static DispatchWorkItem CreateDispatchWorkItem(WorkspaceAnnouncementQueueItem item, bool includeCoupledChat)
    {
        OverlayPayloadDto overlay = DeserializeOverlayPayload(item.OverlayPayloadJson);
        OutboundChatMessage? coupledChat = includeCoupledChat && !string.IsNullOrWhiteSpace(item.CoupledChatMessageJson)
            ? DeserializeChatMessage(item.CoupledChatMessageJson)
            : null;

        return new DispatchWorkItem(
            item.Id,
            item.WorkspaceId,
            overlay.OverlayFile,
            overlay.OverlayMessage,
            overlay.OverlayDurationSeconds,
            overlay.OverlayVolume,
            overlay.OverlayCss,
            coupledChat);
    }

    /// <summary>
    /// Converts a persisted <see cref="WorkspaceAnnouncementQueueItem"/> into an immutable <see cref="AnnouncementQueueItem"/> snapshot.
    /// </summary>
    private static AnnouncementQueueItem ToSnapshot(WorkspaceAnnouncementQueueItem entity)
    {
        OverlayPayloadDto overlay = DeserializeOverlayPayload(entity.OverlayPayloadJson);
        OutboundChatMessage? chat = DeserializeChatMessage(entity.CoupledChatMessageJson);
        bool isModerationHeld = entity.Status == AnnouncementItemStatus.HeldForModeration
            || !string.IsNullOrWhiteSpace(entity.ModerationReason)
            || !string.IsNullOrWhiteSpace(entity.ModerationMatchedRuleId);

        return new AnnouncementQueueItem(
            entity.Id,
            entity.WorkspaceId,
            entity.PlatformId,
            entity.PlatformChannelId,
            entity.ChannelName,
            entity.EventCategory,
            entity.Status,
            entity.ChatSyncMode,
            entity.IndependentChatChannelId,
            entity.ActorUserId,
            entity.ActorDisplayName,
            entity.ViewerMessageText,
            overlay.OverlayMessage,
            overlay.OverlayFile,
            overlay.OverlayDurationSeconds,
            overlay.OverlayVolume,
            overlay.OverlayCss,
            chat?.Message,
            isModerationHeld,
            entity.ModerationReason,
            entity.ModerationMatchedRuleId,
            entity.KeepAcrossStreams,
            entity.EnqueuedAtUtc,
            entity.ReadyAtUtc,
            entity.HeldExpiresAtUtc,
            entity.OfflineGraceExpiresAtUtc,
            entity.PlayedAtUtc,
            DeserializeMetadata(entity.MetadataJson),
            entity.SourcePluginId,
            DeserializeGuidList(entity.TargetOverlayIdsJson),
            entity.ModerationFilterCategory,
            entity.NormalizedMatchedText,
            entity.RedactedMessageOverride,
            entity.ModeratedByPanelUserId,
            entity.ExpiresAtUtc,
            entity.IsReplay,
            entity.SortOrder);
    }

    /// <summary>
    /// Converts a persisted <see cref="WorkspaceAnnouncementQueueState"/> into an <see cref="AnnouncementQueuePolicy"/> snapshot.
    /// </summary>
    private static AnnouncementQueuePolicy ToPolicy(WorkspaceAnnouncementQueueState state) =>
        new(
            state.WorkspaceId,
            state.ChatSyncMode,
            state.StreamOfflinePolicy,
            state.ReviewDelayEnabled,
            state.DefaultReviewDelaySeconds,
            DeserializeStringList(state.ReviewDelayCategoriesJson),
            state.ModerationHoldTtlSeconds,
            state.MaxQueueDepth,
            state.MaxModerationHoldDepth,
            state.ChannelName,
            state.AutoHoldWhenNoVisibleRenderer,
            state.MidPlaybackHidePolicy,
            state.InterAlertDelayMs,
            state.OverflowPolicy,
            state.ItemTtlSeconds,
            DeserializeDelayMap(state.PerCategoryReviewDelayJson));

    /// <summary>
    /// Resolves the effective pre-air review delay in seconds, honoring per-category overrides.
    /// </summary>
    private static int ResolveEffectiveReviewDelaySeconds(WorkspaceAnnouncementQueueState state, string eventCategory)
    {
        Dictionary<string, int>? overrides = DeserializeDelayMap(state.PerCategoryReviewDelayJson);
        if (overrides is not null)
        {
            foreach (KeyValuePair<string, int> entry in overrides)
            {
                if (string.Equals(entry.Key.Trim(), eventCategory.Trim(), StringComparison.OrdinalIgnoreCase))
                {
                    return Math.Max(0, entry.Value);
                }
            }
        }

        return Math.Max(0, state.DefaultReviewDelaySeconds);
    }

    /// <summary>
    /// Determines whether an event category matches configured review categories.
    /// </summary>
    private static bool MatchesReviewCategory(string? categoriesJson, string eventCategory)
    {
        List<string>? categories = DeserializeStringList(categoriesJson);
        if (categories is null || categories.Count == 0)
        {
            return false;
        }

        foreach (string category in categories)
        {
            if (string.Equals(category.Trim(), eventCategory.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Determines whether a per-category review delay override exists for <paramref name="eventCategory"/>.
    /// </summary>
    private static bool HasPerCategoryDelayOverride(string? perCategoryJson, string eventCategory)
    {
        Dictionary<string, int>? overrides = DeserializeDelayMap(perCategoryJson);
        if (overrides is null || overrides.Count == 0)
        {
            return false;
        }

        foreach (string key in overrides.Keys)
        {
            if (string.Equals(key.Trim(), eventCategory.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Builds a redacted JSON snapshot of an announcement item for audit logging.
    /// </summary>
    private static string BuildAuditSnapshotJson(WorkspaceAnnouncementQueueItem item)
    {
        OverlayPayloadDto overlay = DeserializeOverlayPayload(item.OverlayPayloadJson);
        return JsonSerializer.Serialize(
            new
            {
                EntityType = "AnnouncementQueueItem",
                ItemId = item.Id,
                Status = item.Status.ToString(),
                item.EventCategory,
                item.ChannelName,
                item.ActorUserId,
                item.ActorDisplayName,
                item.ViewerMessageText,
                overlay.OverlayMessage,
                item.RedactedMessageOverride,
                item.ModerationMatchedRuleId,
                item.ModerationFilterCategory,
                item.ModerationReason,
                item.NormalizedMatchedText,
                item.ModeratedByPanelUserId,
            },
            _jsonOptions);
    }

    /// <summary>
    /// Creates a <see cref="WorkspaceAuditLog"/> entry for a queue moderation or approval action.
    /// </summary>
    private static WorkspaceAuditLog CreateAuditEntry(
        Guid workspaceId,
        Guid itemId,
        string actionType,
        Guid? moderatedByPanelUserId,
        string? moderatorDisplayName,
        string beforeJson,
        string afterJson,
        DateTimeOffset timestampUtc) =>
        new()
        {
            Id = Guid.CreateVersion7(),
            WorkspaceId = workspaceId,
            ActorUserId = moderatedByPanelUserId,
            ActorDisplayName = string.IsNullOrWhiteSpace(moderatorDisplayName) ? "System" : moderatorDisplayName.Trim(),
            Source = moderatedByPanelUserId is not null
                ? AuditSource.WebUI
                : (string.IsNullOrWhiteSpace(moderatorDisplayName) ? AuditSource.System : AuditSource.ChatCommand),
            ActionType = actionType,
            EntityId = itemId.ToString("D"),
            BeforeJsonRedacted = beforeJson,
            AfterJsonRedacted = afterJson,
            TimestampUtc = timestampUtc,
        };

    /// <summary>
    /// Builds the composite state row key for a hold scope and optional channel name.
    /// </summary>
    private static string BuildHoldStateKey(AnnouncementHoldScope scope, string? channelName)
    {
        string normalized = NormalizeChannelName(channelName);
        return scope == AnnouncementHoldScope.FollowAlerts
            ? $"{_followScopePrefix}{normalized}"
            : normalized;
    }

    /// <summary>
    /// Normalizes a channel name to lowercase invariant, defaulting to <c>"default"</c>.
    /// </summary>
    [SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase", Justification = "StreamActions normalizes channel names to lowercase invariant.")]
    private static string NormalizeChannelName(string? channelName) =>
        string.IsNullOrWhiteSpace(channelName)
            ? _defaultChannelName
            : channelName.Trim().ToLowerInvariant();

    /// <summary>
    /// Determines whether an item status counts toward active workspace queue capacity.
    /// </summary>
    private static bool IsActiveQuotaStatus(AnnouncementItemStatus status) =>
        status is AnnouncementItemStatus.Queued
            or AnnouncementItemStatus.PendingReview
            or AnnouncementItemStatus.HeldForModeration;

    /// <summary>
    /// Reads an optional metadata value by case-insensitive key.
    /// </summary>
    private static string? GetMetadataValue(IReadOnlyDictionary<string, string>? metadata, string key)
    {
        if (metadata is null)
        {
            return null;
        }

        if (metadata.TryGetValue(key, out string? exact))
        {
            return exact;
        }

        foreach (KeyValuePair<string, string> pair in metadata)
        {
            if (string.Equals(pair.Key, key, StringComparison.OrdinalIgnoreCase))
            {
                return pair.Value;
            }
        }

        return null;
    }

    /// <summary>
    /// Deserializes persisted overlay payload JSON.
    /// </summary>
    private static OverlayPayloadDto DeserializeOverlayPayload(string? json) => string.IsNullOrWhiteSpace(json)
            ? new OverlayPayloadDto(null, null, 5d, 1d, null)
            : JsonSerializer.Deserialize<OverlayPayloadDto>(json, _jsonOptions)
            ?? new OverlayPayloadDto(null, null, 5d, 1d, null);

    /// <summary>
    /// Deserializes persisted outbound chat message JSON.
    /// </summary>
    private static OutboundChatMessage? DeserializeChatMessage(string? json) =>
        string.IsNullOrWhiteSpace(json) ? null : JsonSerializer.Deserialize<OutboundChatMessage>(json, _jsonOptions);

    /// <summary>
    /// Deserializes optional metadata JSON.
    /// </summary>
    private static Dictionary<string, string>? DeserializeMetadata(string? json) =>
        string.IsNullOrWhiteSpace(json) ? null : JsonSerializer.Deserialize<Dictionary<string, string>>(json, _jsonOptions);

    /// <summary>
    /// Deserializes optional target overlay identifier JSON.
    /// </summary>
    private static List<Guid>? DeserializeGuidList(string? json) =>
        string.IsNullOrWhiteSpace(json) ? null : JsonSerializer.Deserialize<List<Guid>>(json, _jsonOptions);

    /// <summary>
    /// Deserializes optional string array JSON.
    /// </summary>
    private static List<string>? DeserializeStringList(string? json) =>
        string.IsNullOrWhiteSpace(json) ? null : JsonSerializer.Deserialize<List<string>>(json, _jsonOptions);

    /// <summary>
    /// Deserializes optional per-category review delay map JSON.
    /// </summary>
    private static Dictionary<string, int>? DeserializeDelayMap(string? json) =>
        string.IsNullOrWhiteSpace(json) ? null : JsonSerializer.Deserialize<Dictionary<string, int>>(json, _jsonOptions);

    /// <summary>
    /// Logs a non-fatal dispatch error for an announcement item.
    /// </summary>
    [LoggerMessage(Level = LogLevel.Error, Message = "Failed to dispatch database announcement item for workspace {WorkspaceId}.")]
    private static partial void LogDispatchError(ILogger logger, Guid workspaceId, Exception exception);

    /// <summary>
    /// Serialized overlay alert payload stored in <see cref="WorkspaceAnnouncementQueueItem.OverlayPayloadJson"/>.
    /// </summary>
    private sealed record OverlayPayloadDto(
        string? OverlayMessage,
        string? OverlayFile,
        double OverlayDurationSeconds,
        double OverlayVolume,
        string? OverlayCss);

    /// <summary>
    /// Captures an immutable announcement dispatch payload for execution outside <see cref="_gate"/>.
    /// </summary>
    private sealed record DispatchWorkItem(
        Guid ItemId,
        Guid WorkspaceId,
        string? OverlayFile,
        string? OverlayMessage,
        double OverlayDurationSeconds,
        double OverlayVolume,
        string? OverlayCss,
        OutboundChatMessage? CoupledChatMessage);
}
