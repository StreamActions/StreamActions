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
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using StreamActions.Abstractions.Events;
using StreamActions.Abstractions.Messaging;
using StreamActions.Abstractions.Platforms;
using StreamActions.Abstractions.Storage;
using StreamActions.Integrations.Common;
using StreamActions.Integrations.Social;
using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using System.Text.Json;

namespace StreamActions.Integrations.UI.Services.Social;

/// <summary>
/// Coordinates shared-timer polling across social media platforms with <c>primeOnly</c> safety,
/// persisted own-post suppression, mandatory moderation screening, ledger updates, announcement capping,
/// and sanitized Discord feed buffering.
/// </summary>
public interface ISocialPollerService
{
    /// <summary>
    /// Registers <paramref name="workspaceId"/> for periodic polling by the shared background timer.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier to track.</param>
    void TrackWorkspace(Guid workspaceId);

    /// <summary>
    /// Returns the snapshot of workspace identifiers currently tracked for background polling.
    /// </summary>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A read-only list of tracked workspace identifiers.</returns>
    ValueTask<IReadOnlyList<Guid>> GetTrackedWorkspacesAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Executes a single deterministic polling pass for <paramref name="workspaceId"/>.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier to poll.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="SocialPollCycleResult"/> summarizing polled feeds, announcements, suppressions, and rewards.</returns>
    ValueTask<SocialPollCycleResult> PollWorkspaceOnceAsync(
        Guid workspaceId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Persists a bot-created post identifier into Tier-B own-post TTL memory so polling suppresses self-announcements across restarts.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="platformId">The canonical lowercase social platform identifier.</param>
    /// <param name="postId">The platform-assigned post identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous write operation.</returns>
    ValueTask RegisterOwnPostAsync(
        Guid workspaceId,
        string platformId,
        string postId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Returns sanitized pending social items buffered for Discord content feed routing.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="platformId">The canonical lowercase social platform identifier.</param>
    /// <param name="maxResults">Maximum number of items to return.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A read-only list of <see cref="SocialPendingFeedItem"/> entries, newest first.</returns>
    ValueTask<IReadOnlyList<SocialPendingFeedItem>> GetPendingFeedItemsAsync(
        Guid workspaceId,
        string platformId,
        int maxResults = 5,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// Default implementation of <see cref="ISocialPollerService"/>.
/// </summary>
public sealed partial class SocialPollerService : ISocialPollerService, IDisposable
{
    /// <summary>
    /// Shared web-default JSON serializer options.
    /// </summary>
    private static readonly JsonSerializerOptions _jsonOptions = new(JsonSerializerDefaults.Web);

    /// <summary>
    /// Ordered list of all social poll feed categories.
    /// </summary>
    private static readonly SocialPollType[] _allPollTypes =
    [
        SocialPollType.Posts,
        SocialPollType.Mentions,
        SocialPollType.Reposts,
    ];

    /// <summary>
    /// Tier-B workspace key-value store persisting watermarks and own-post TTL memory.
    /// </summary>
    private readonly IWorkspaceKeyValueStore _keyValueStore;

    /// <summary>
    /// Workspace social configuration store.
    /// </summary>
    private readonly ISocialWorkspaceConfigStore _configStore;

    /// <summary>
    /// Workspace social platform resolver.
    /// </summary>
    private readonly ISocialWorkspacePlatformResolver _platformResolver;

    /// <summary>
    /// Workspace integration ledger service recording latest social items per activity type and platform.
    /// </summary>
    private readonly IWorkspaceIntegrationLedgerService _ledgerService;

    /// <summary>
    /// Repost loyalty reward service processing uncapped repost batches.
    /// </summary>
    private readonly ISocialRepostRewardService _repostRewardService;

    /// <summary>
    /// Optional root service provider used to lazily resolve host coordinator, moderation, and chat services.
    /// </summary>
    private readonly IServiceProvider? _serviceProvider;

    /// <summary>
    /// Optional explicit event coordinator override for unit tests.
    /// </summary>
    private readonly IPlatformEventCoordinator? _eventCoordinatorOverride;

    /// <summary>
    /// Optional explicit moderation evaluator override for unit tests.
    /// </summary>
    private readonly IPlatformModerationEvaluator? _moderationEvaluatorOverride;

    /// <summary>
    /// Optional explicit outbound chat dispatcher override for unit tests.
    /// </summary>
    private readonly IOutboundChatDispatcher? _chatDispatcherOverride;

    /// <summary>
    /// Clock used for delay checks, downtime thresholds, and own-post TTL pruning.
    /// </summary>
    private readonly TimeProvider _timeProvider;

    /// <summary>
    /// Logger instance for polling diagnostics.
    /// </summary>
    private readonly ILogger<SocialPollerService> _logger;

    /// <summary>
    /// Set of workspace identifiers polled by the shared background timer.
    /// </summary>
    private readonly ConcurrentDictionary<Guid, byte> _trackedWorkspaces = new();

    /// <summary>
    /// Per-workspace bounded queues of sanitized pending Discord feed items keyed by <c>(workspaceId, platformId)</c>.
    /// </summary>
    private readonly ConcurrentDictionary<(Guid WorkspaceId, string PlatformId), List<SocialPendingFeedItem>> _pendingFeeds = new();

    /// <summary>
    /// Lock synchronizing access to pending feed item lists.
    /// </summary>
    private readonly Lock _pendingFeedLock = new();

    /// <summary>
    /// Per-workspace semaphore preventing overlapping polling or own-post writes for the same workspace.
    /// </summary>
    private readonly ConcurrentDictionary<Guid, SemaphoreSlim> _workspaceGates = new();

    /// <summary>
    /// Initializes a new instance of the <see cref="SocialPollerService"/> class for dependency injection.
    /// </summary>
    /// <param name="keyValueStore">Workspace key-value store.</param>
    /// <param name="configStore">Workspace social configuration store.</param>
    /// <param name="platformResolver">Workspace social platform resolver.</param>
    /// <param name="ledgerService">Workspace integration ledger service.</param>
    /// <param name="repostRewardService">Social repost reward service.</param>
    /// <param name="serviceProvider">Root service provider for lazy optional host-service resolution.</param>
    /// <param name="timeProvider">Optional clock instance; defaults to <see cref="TimeProvider.System"/>.</param>
    /// <param name="logger">Optional logger instance.</param>
    [ActivatorUtilitiesConstructor]
    public SocialPollerService(
        IWorkspaceKeyValueStore keyValueStore,
        ISocialWorkspaceConfigStore configStore,
        ISocialWorkspacePlatformResolver platformResolver,
        IWorkspaceIntegrationLedgerService ledgerService,
        ISocialRepostRewardService repostRewardService,
        IServiceProvider serviceProvider,
        TimeProvider? timeProvider = null,
        ILogger<SocialPollerService>? logger = null)
        : this(
            keyValueStore,
            configStore,
            platformResolver,
            ledgerService,
            repostRewardService,
            serviceProvider,
            eventCoordinatorOverride: null,
            moderationEvaluatorOverride: null,
            chatDispatcherOverride: null,
            timeProvider,
            logger) => ArgumentNullException.ThrowIfNull(serviceProvider);

    /// <summary>
    /// Initializes a new instance of the <see cref="SocialPollerService"/> class with explicit host services for testing.
    /// </summary>
    /// <param name="keyValueStore">Workspace key-value store.</param>
    /// <param name="configStore">Workspace social configuration store.</param>
    /// <param name="platformResolver">Workspace social platform resolver.</param>
    /// <param name="ledgerService">Workspace integration ledger service.</param>
    /// <param name="repostRewardService">Social repost reward service.</param>
    /// <param name="eventCoordinator">Optional explicit platform event coordinator.</param>
    /// <param name="moderationEvaluator">Optional explicit moderation evaluator.</param>
    /// <param name="chatDispatcher">Optional explicit outbound chat dispatcher.</param>
    /// <param name="timeProvider">Optional clock instance.</param>
    /// <param name="logger">Optional logger instance.</param>
    internal SocialPollerService(
        IWorkspaceKeyValueStore keyValueStore,
        ISocialWorkspaceConfigStore configStore,
        ISocialWorkspacePlatformResolver platformResolver,
        IWorkspaceIntegrationLedgerService ledgerService,
        ISocialRepostRewardService repostRewardService,
        IPlatformEventCoordinator? eventCoordinator = null,
        IPlatformModerationEvaluator? moderationEvaluator = null,
        IOutboundChatDispatcher? chatDispatcher = null,
        TimeProvider? timeProvider = null,
        ILogger<SocialPollerService>? logger = null)
        : this(
            keyValueStore,
            configStore,
            platformResolver,
            ledgerService,
            repostRewardService,
            serviceProvider: null,
            eventCoordinator,
            moderationEvaluator,
            chatDispatcher,
            timeProvider,
            logger)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="SocialPollerService"/> class.
    /// </summary>
    /// <param name="keyValueStore">Workspace key-value store.</param>
    /// <param name="configStore">Workspace social configuration store.</param>
    /// <param name="platformResolver">Workspace social platform resolver.</param>
    /// <param name="ledgerService">Workspace integration ledger service.</param>
    /// <param name="repostRewardService">Social repost reward service.</param>
    /// <param name="serviceProvider">Optional root service provider.</param>
    /// <param name="eventCoordinatorOverride">Optional explicit platform event coordinator.</param>
    /// <param name="moderationEvaluatorOverride">Optional explicit moderation evaluator.</param>
    /// <param name="chatDispatcherOverride">Optional explicit outbound chat dispatcher.</param>
    /// <param name="timeProvider">Optional clock instance.</param>
    /// <param name="logger">Optional logger instance.</param>
    private SocialPollerService(
        IWorkspaceKeyValueStore keyValueStore,
        ISocialWorkspaceConfigStore configStore,
        ISocialWorkspacePlatformResolver platformResolver,
        IWorkspaceIntegrationLedgerService ledgerService,
        ISocialRepostRewardService repostRewardService,
        IServiceProvider? serviceProvider,
        IPlatformEventCoordinator? eventCoordinatorOverride,
        IPlatformModerationEvaluator? moderationEvaluatorOverride,
        IOutboundChatDispatcher? chatDispatcherOverride,
        TimeProvider? timeProvider,
        ILogger<SocialPollerService>? logger)
    {
        ArgumentNullException.ThrowIfNull(keyValueStore);
        ArgumentNullException.ThrowIfNull(configStore);
        ArgumentNullException.ThrowIfNull(platformResolver);
        ArgumentNullException.ThrowIfNull(ledgerService);
        ArgumentNullException.ThrowIfNull(repostRewardService);

        this._keyValueStore = keyValueStore;
        this._configStore = configStore;
        this._platformResolver = platformResolver;
        this._ledgerService = ledgerService;
        this._repostRewardService = repostRewardService;
        this._serviceProvider = serviceProvider;
        this._eventCoordinatorOverride = eventCoordinatorOverride;
        this._moderationEvaluatorOverride = moderationEvaluatorOverride;
        this._chatDispatcherOverride = chatDispatcherOverride;
        this._timeProvider = timeProvider ?? TimeProvider.System;
        this._logger = logger ?? NullLogger<SocialPollerService>.Instance;
    }

    /// <inheritdoc/>
    public void TrackWorkspace(Guid workspaceId)
    {
        if (workspaceId != Guid.Empty)
        {
            _ = this._trackedWorkspaces.TryAdd(workspaceId, 0);
        }
    }

    /// <inheritdoc/>
    public ValueTask<IReadOnlyList<Guid>> GetTrackedWorkspacesAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return ValueTask.FromResult<IReadOnlyList<Guid>>([.. this._trackedWorkspaces.Keys]);
    }

    /// <inheritdoc/>
    public async ValueTask RegisterOwnPostAsync(
        Guid workspaceId,
        string platformId,
        string postId,
        CancellationToken cancellationToken = default)
    {
        if (workspaceId == Guid.Empty || string.IsNullOrWhiteSpace(platformId) || string.IsNullOrWhiteSpace(postId))
        {
            return;
        }

        string normalizedPlatform = SocialPlatformSettings.NormalizePlatformId(platformId);
        string normalizedPostId = postId.Trim();
        this.TrackWorkspace(workspaceId);

        SemaphoreSlim gate = this.GetWorkspaceGate(workspaceId);
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            SocialWorkspaceConfig config = await this._configStore.GetConfigAsync(workspaceId, cancellationToken).ConfigureAwait(false);
            TimeSpan ttl = config.GetEffectiveOwnPostsTtl();
            DateTimeOffset now = this._timeProvider.GetUtcNow().ToUniversalTime();

            List<SocialOwnPostRecord> records = await this.LoadOwnPostsAsync(workspaceId, now, ttl, cancellationToken).ConfigureAwait(false);
            _ = records.RemoveAll(record =>
                string.Equals(record.PlatformId, normalizedPlatform, StringComparison.OrdinalIgnoreCase)
                && string.Equals(record.PostId, normalizedPostId, StringComparison.Ordinal));

            records.Add(new SocialOwnPostRecord
            {
                PlatformId = normalizedPlatform,
                PostId = normalizedPostId,
                CreatedAtUtc = now,
            });

            await this.SaveOwnPostsAsync(workspaceId, records, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _ = gate.Release();
        }
    }

    /// <inheritdoc/>
    public ValueTask<IReadOnlyList<SocialPendingFeedItem>> GetPendingFeedItemsAsync(
        Guid workspaceId,
        string platformId,
        int maxResults = 5,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (workspaceId == Guid.Empty || maxResults <= 0 || string.IsNullOrWhiteSpace(platformId))
        {
            return ValueTask.FromResult<IReadOnlyList<SocialPendingFeedItem>>([]);
        }

        string normalizedPlatform = SocialPlatformSettings.NormalizePlatformId(platformId);
        lock (this._pendingFeedLock)
        {
            if (!this._pendingFeeds.TryGetValue((workspaceId, normalizedPlatform), out List<SocialPendingFeedItem>? items)
                || items.Count == 0)
            {
                return ValueTask.FromResult<IReadOnlyList<SocialPendingFeedItem>>([]);
            }

            List<SocialPendingFeedItem> snapshot = [.. items.OrderByDescending(static item => item.PublishedAtUtc ?? DateTimeOffset.MinValue).Take(maxResults)];
            return ValueTask.FromResult<IReadOnlyList<SocialPendingFeedItem>>(snapshot);
        }
    }

    /// <inheritdoc/>
    public async ValueTask<SocialPollCycleResult> PollWorkspaceOnceAsync(
        Guid workspaceId,
        CancellationToken cancellationToken = default)
    {
        if (workspaceId == Guid.Empty)
        {
            return new SocialPollCycleResult(workspaceId, 0, 0, 0, 0, 0, 0, 0);
        }

        this.TrackWorkspace(workspaceId);

        SemaphoreSlim gate = this.GetWorkspaceGate(workspaceId);
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            SocialWorkspaceConfig config = await this._configStore.GetConfigAsync(workspaceId, cancellationToken).ConfigureAwait(false);
            DateTimeOffset now = this._timeProvider.GetUtcNow().ToUniversalTime();
            TimeSpan ownPostsTtl = config.GetEffectiveOwnPostsTtl();
            Dictionary<string, SocialPollWatermark> watermarks = await this.LoadWatermarksAsync(workspaceId, cancellationToken).ConfigureAwait(false);
            List<SocialOwnPostRecord> ownPosts = await this.LoadOwnPostsAsync(workspaceId, now, ownPostsTtl, cancellationToken).ConfigureAwait(false);
            bool watermarksChanged = false;

            int platformsPolled = 0;
            int itemsAnnounced = 0;
            int itemsSuppressedOwnPost = 0;
            int itemsSuppressedOwnAccount = 0;
            int itemsBlockedByModeration = 0;
            int primedFeeds = 0;
            int repostRewardsAwarded = 0;

            foreach (string platformId in SocialWorkspaceDefaults.SupportedPlatformIds)
            {
                SocialPlatformSettings platformSettings = config.GetPlatform(platformId);
                if (platformSettings.Enabled != true)
                {
                    continue;
                }

                ISocialPlatform? platform = await this._platformResolver
                    .ResolvePlatformAsync(workspaceId, platformId, cancellationToken)
                    .ConfigureAwait(false);
                if (platform is null || !platform.IsConfigured)
                {
                    continue;
                }

                bool polledThisPlatform = false;
                string? effectiveAccountId = platformSettings.LinkedAccountId;

                foreach (SocialPollType pollType in _allPollTypes)
                {
                    if (!platform.SupportedPollTypes.Contains(pollType))
                    {
                        continue;
                    }

                    SocialPollTypeSettings pollSettings = platformSettings.GetPollSettings(pollType);
                    bool wantsRepostRewards = pollType == SocialPollType.Reposts
                        && pollSettings.EnableRepostRewards == true
                        && platform.SupportsRepostRewards;
                    bool shouldPoll = pollSettings.EnableChatAnnouncements == true
                        || pollSettings.EnableDiscordAnnouncements == true
                        || wantsRepostRewards;
                    if (!shouldPoll)
                    {
                        continue;
                    }

                    string watermarkKey = BuildWatermarkKey(platformId, pollType);
                    _ = watermarks.TryGetValue(watermarkKey, out SocialPollWatermark? existingWatermark);
                    int delaySeconds = platformSettings.GetEffectivePollDelaySeconds(pollType);
                    bool accountChanged = HasLinkedAccountChanged(existingWatermark?.LinkedAccountId, effectiveAccountId);

                    if (!accountChanged
                        && existingWatermark?.LastPolledAtUtc is DateTimeOffset lastPollUtc
                        && (now - lastPollUtc) < TimeSpan.FromSeconds(delaySeconds))
                    {
                        continue;
                    }

                    TimeSpan downtimeThreshold = TimeSpan.FromSeconds(Math.Max(3600L, delaySeconds * 10L));
                    bool prolongedDowntime = existingWatermark?.LastPolledAtUtc is DateTimeOffset previousPollUtc
                        && (now - previousPollUtc) > downtimeThreshold;
                    bool primeOnly = existingWatermark is null || prolongedDowntime || accountChanged;

                    polledThisPlatform = true;
                    string? requestCursor = accountChanged ? null : existingWatermark?.LastCursor;
                    SocialFetchResult fetchResult = await platform
                        .FetchAsync(pollType, requestCursor, cancellationToken)
                        .ConfigureAwait(false);
                    if (!fetchResult.Succeeded)
                    {
                        LogFetchFailed(this._logger, workspaceId, platformId, pollType, fetchResult.ErrorMessage ?? "Unknown error");
                        continue;
                    }

                    List<SocialItem> orderedItems = SortOldestFirst(fetchResult.Items);
                    List<SocialItem> newItems = accountChanged
                        ? orderedItems
                        : FilterAfterWatermark(orderedItems, existingWatermark);

                    SocialItem? newestFetched = orderedItems.Count > 0 ? orderedItems[^1] : null;
                    watermarks[watermarkKey] = new SocialPollWatermark
                    {
                        LastItemId = newestFetched?.Id ?? (accountChanged ? null : existingWatermark?.LastItemId),
                        LastPublishedAtUtc = newestFetched?.PublishedAt?.ToUniversalTime() ?? (accountChanged ? null : existingWatermark?.LastPublishedAtUtc),
                        LastCursor = fetchResult.NextCursor ?? (accountChanged ? null : existingWatermark?.LastCursor),
                        LastPolledAtUtc = now,
                        LinkedAccountId = effectiveAccountId,
                    };
                    watermarksChanged = true;

                    if (primeOnly)
                    {
                        primedFeeds++;
                        continue;
                    }

                    List<SocialItem> eligibleItems = [];
                    foreach (SocialItem item in newItems)
                    {
                        if (pollType == SocialPollType.Posts
                            && !string.IsNullOrWhiteSpace(item.Id)
                            && IsOwnPost(ownPosts, platformId, item.Id))
                        {
                            itemsSuppressedOwnPost++;
                            continue;
                        }

                        if (pollType is SocialPollType.Mentions or SocialPollType.Reposts
                            && !string.IsNullOrWhiteSpace(effectiveAccountId)
                            && string.Equals(item.AuthorId, effectiveAccountId, StringComparison.OrdinalIgnoreCase))
                        {
                            itemsSuppressedOwnAccount++;
                            continue;
                        }

                        eligibleItems.Add(item);
                    }

                    if (eligibleItems.Count == 0)
                    {
                        continue;
                    }

                    if (wantsRepostRewards)
                    {
                        SocialRepostRewardOutcome rewardOutcome = await this._repostRewardService
                            .ProcessRepostsAsync(workspaceId, platformId, eligibleItems, cancellationToken)
                            .ConfigureAwait(false);
                        repostRewardsAwarded += rewardOutcome.AwardedCount;
                    }

                    string activityKey = ResolveActivityKey(pollType);
                    string contentType = ResolveContentType(pollType);
                    string eventType = ResolveEventType(pollType);
                    IPlatformEventCoordinator? coordinator = this.ResolveEventCoordinator();
                    IPlatformModerationEvaluator? moderationEvaluator = this.ResolveModerationEvaluator();
                    IOutboundChatDispatcher? chatDispatcher = this.ResolveChatDispatcher();

                    SocialItem? newestApprovedForLedger = null;
                    int announcedThisPoll = 0;

                    foreach (SocialItem item in eligibleItems)
                    {
                        bool isViewerAuthored = IsViewerAuthoredItem(item, pollType);
                        bool approved = true;

                        if (coordinator is not null)
                        {
                            NormalizedPlatformEvent normalizedEvent = BuildSocialNormalizedEvent(
                                workspaceId,
                                platformId,
                                effectiveAccountId,
                                platformSettings.LinkedAccountHandle,
                                eventType,
                                item,
                                now);
                            PlatformEventProcessingResult procResult = await coordinator
                                .ProcessEventAsync(normalizedEvent, cancellationToken)
                                .ConfigureAwait(false);

                            if (!procResult.Accepted
                                || procResult.WasHeldForModeration
                                || procResult.WasDropped
                                || procResult.WasBlockedByPermission)
                            {
                                approved = false;
                                if (procResult.WasHeldForModeration || !procResult.Accepted || procResult.WasBlockedByPermission)
                                {
                                    itemsBlockedByModeration++;
                                }
                            }
                        }

                        if (approved && isViewerAuthored && moderationEvaluator is not null)
                        {
                            (bool isFlagged, string? reason) = await moderationEvaluator
                                .EvaluateMessageAsync(
                                    workspaceId,
                                    platformId,
                                    effectiveAccountId ?? platformId,
                                    item.AuthorId ?? string.Empty,
                                    item.AuthorHandle ?? item.AuthorDisplayName ?? "viewer",
                                    item.Text ?? string.Empty,
                                    PlatformUserDesignations.None,
                                    cancellationToken)
                                .ConfigureAwait(false);
                            if (isFlagged)
                            {
                                approved = false;
                                itemsBlockedByModeration++;
                                LogItemBlockedByModeration(this._logger, workspaceId, platformId, item.Id ?? string.Empty, reason ?? "flagged");
                            }
                        }

                        if (!approved)
                        {
                            continue;
                        }

                        newestApprovedForLedger = item;

                        if (announcedThisPoll >= SocialWorkspaceDefaults.MaxAnnouncePerPoll)
                        {
                            continue;
                        }

                        bool announcedItem = false;
                        if (pollSettings.EnableChatAnnouncements == true && chatDispatcher is not null)
                        {
                            string chatMessage = FormatChatAnnouncement(platform.DisplayName, pollType, item);
                            if (!string.IsNullOrWhiteSpace(chatMessage))
                            {
                                string chatPlatform = config.DefaultChatPlatformId ?? "twitch";
                                string channelId = config.DefaultChatChannelId ?? string.Empty;
                                OutboundTargetScope targetScope = string.IsNullOrWhiteSpace(channelId)
                                    ? OutboundTargetScope.AllActiveStreamPlatforms
                                    : OutboundTargetScope.SpecificPlatform;

                                await chatDispatcher.EnqueueAsync(
                                    new OutboundChatMessage(
                                        workspaceId,
                                        chatPlatform,
                                        channelId,
                                        chatMessage,
                                        OutboundChatPriority.EventAnnouncement,
                                        targetScope,
                                        Source: OutboundChatMessageSource.EventAnnouncement),
                                    cancellationToken).ConfigureAwait(false);
                                announcedItem = true;
                            }
                        }

                        if (pollSettings.EnableDiscordAnnouncements == true)
                        {
                            this.EnqueuePendingFeedItem(workspaceId, platformId, contentType, item, now);
                            announcedItem = true;
                        }

                        if (announcedItem)
                        {
                            announcedThisPoll++;
                            itemsAnnounced++;
                        }
                    }

                    if (newestApprovedForLedger is not null)
                    {
                        await this.PersistLedgerEntryAsync(workspaceId, platformId, activityKey, newestApprovedForLedger, now, cancellationToken).ConfigureAwait(false);
                    }
                }

                if (polledThisPlatform)
                {
                    platformsPolled++;
                }
            }

            if (watermarksChanged)
            {
                await this.SaveWatermarksAsync(workspaceId, watermarks, cancellationToken).ConfigureAwait(false);
            }

            return new SocialPollCycleResult(
                workspaceId,
                platformsPolled,
                itemsAnnounced,
                itemsSuppressedOwnPost,
                itemsSuppressedOwnAccount,
                itemsBlockedByModeration,
                primedFeeds,
                repostRewardsAwarded);
        }
        finally
        {
            _ = gate.Release();
        }
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        foreach (SemaphoreSlim gate in this._workspaceGates.Values)
        {
            gate.Dispose();
        }

        this._workspaceGates.Clear();
    }

    /// <summary>
    /// Gets or creates the per-workspace async semaphore guarding polling and own-post persistence.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <returns>The workspace <see cref="SemaphoreSlim"/> instance.</returns>
    private SemaphoreSlim GetWorkspaceGate(Guid workspaceId) =>
        this._workspaceGates.GetOrAdd(workspaceId, static _ => new SemaphoreSlim(1, 1));

    /// <summary>
    /// Resolves <see cref="IPlatformEventCoordinator"/> from override or root service provider.
    /// </summary>
    /// <returns>The coordinator, or <see langword="null"/> when unavailable.</returns>
    private IPlatformEventCoordinator? ResolveEventCoordinator() =>
        this._eventCoordinatorOverride ?? this._serviceProvider?.GetService<IPlatformEventCoordinator>();

    /// <summary>
    /// Resolves <see cref="IPlatformModerationEvaluator"/> from override or root service provider.
    /// </summary>
    /// <returns>The moderation evaluator, or <see langword="null"/> when unavailable.</returns>
    private IPlatformModerationEvaluator? ResolveModerationEvaluator() =>
        this._moderationEvaluatorOverride ?? this._serviceProvider?.GetService<IPlatformModerationEvaluator>();

    /// <summary>
    /// Resolves <see cref="IOutboundChatDispatcher"/> from override or root service provider.
    /// </summary>
    /// <returns>The outbound chat dispatcher, or <see langword="null"/> when unavailable.</returns>
    private IOutboundChatDispatcher? ResolveChatDispatcher() =>
        this._chatDispatcherOverride ?? this._serviceProvider?.GetService<IOutboundChatDispatcher>();

    /// <summary>
    /// Buffers a Discord-sanitized pending feed item for <see cref="SocialContentFeedProviderBase"/> consumers.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="platformId">The canonical platform identifier.</param>
    /// <param name="contentType">The normalized activity bucket (<c>posts</c>, <c>mentions</c>, or <c>reposts</c>).</param>
    /// <param name="item">The approved social item.</param>
    /// <param name="fallbackTimestamp">Fallback timestamp when the item omits <see cref="SocialItem.PublishedAt"/>.</param>
    private void EnqueuePendingFeedItem(
        Guid workspaceId,
        string platformId,
        string contentType,
        SocialItem item,
        DateTimeOffset fallbackTimestamp)
    {
        Uri itemUrl = item.Url ?? new Uri($"https://invalid.local/{Uri.EscapeDataString(platformId)}/{Uri.EscapeDataString(item.Id ?? "item")}");
        string rawAuthor = item.AuthorDisplayName ?? item.AuthorHandle ?? platformId;
        string sanitizedTitle = SocialTextSanitizer.SanitizeForDiscord(item.Text);
        if (string.IsNullOrWhiteSpace(sanitizedTitle))
        {
            sanitizedTitle = SocialTextSanitizer.SanitizeForDiscord($"New {contentType} item from {rawAuthor}");
        }

        SocialPendingFeedItem pending = new(
            PlatformId: platformId,
            ContentType: contentType,
            ItemId: item.Id ?? $"{platformId}:{contentType}:{fallbackTimestamp.ToUnixTimeMilliseconds()}",
            Title: sanitizedTitle,
            Url: itemUrl,
            PublishedAtUtc: item.PublishedAt?.ToUniversalTime() ?? fallbackTimestamp,
            ThumbnailUrl: item.MediaUrls is { Count: > 0 } ? item.MediaUrls[0] : item.LinkCard?.ThumbnailUrl,
            AuthorName: SocialTextSanitizer.SanitizeForDiscord(rawAuthor));

        lock (this._pendingFeedLock)
        {
            List<SocialPendingFeedItem> list = this._pendingFeeds.GetOrAdd((workspaceId, platformId), static _ => []);
            list.Add(pending);
            while (list.Count > SocialWorkspaceDefaults.MaxPendingFeedItemsPerPlatform)
            {
                list.RemoveAt(0);
            }
        }
    }

    /// <summary>
    /// Persists the newest approved social item into <see cref="IWorkspaceIntegrationLedgerService"/>.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="platformId">The canonical platform identifier.</param>
    /// <param name="activityKey">The normalized activity type (<c>post</c>, <c>mention</c>, or <c>repost</c>).</param>
    /// <param name="item">The newest approved social item.</param>
    /// <param name="fallbackTimestamp">Fallback UTC timestamp.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the ledger update.</returns>
    private async ValueTask PersistLedgerEntryAsync(
        Guid workspaceId,
        string platformId,
        string activityKey,
        SocialItem item,
        DateTimeOffset fallbackTimestamp,
        CancellationToken cancellationToken)
    {
        SocialLedgerEntry entry = new()
        {
            Id = item.Id,
            AuthorName = item.AuthorHandle ?? item.AuthorDisplayName,
            AuthorDisplayName = item.AuthorDisplayName ?? item.AuthorHandle,
            Text = SocialTextSanitizer.SanitizeForChat(item.Text),
            Url = item.Url,
            PlatformId = platformId,
            CreatedAtUtc = item.PublishedAt?.ToUniversalTime() ?? fallbackTimestamp,
        };

        await this._ledgerService
            .SetLatestSocialByActivityAsync(workspaceId, activityKey, entry, cancellationToken)
            .ConfigureAwait(false);

        if (string.Equals(activityKey, "post", StringComparison.Ordinal))
        {
            await this._ledgerService
                .SetLatestSocialByPlatformAsync(workspaceId, platformId, entry, cancellationToken)
                .ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Loads persisted polling watermarks from Tier-B storage.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A dictionary of watermarks keyed by <c>&lt;platform&gt;:&lt;pollType&gt;</c>.</returns>
    private async ValueTask<Dictionary<string, SocialPollWatermark>> LoadWatermarksAsync(
        Guid workspaceId,
        CancellationToken cancellationToken)
    {
        string? raw = await this._keyValueStore
            .GetStringAsync(
                workspaceId,
                SocialWorkspaceDefaults.SettingsTableName,
                SocialWorkspaceDefaults.SocialSectionName,
                SocialWorkspaceDefaults.WatermarksVariableName,
                null,
                cancellationToken)
            .ConfigureAwait(false);

        if (string.IsNullOrWhiteSpace(raw))
        {
            return new Dictionary<string, SocialPollWatermark>(StringComparer.OrdinalIgnoreCase);
        }

        try
        {
            Dictionary<string, SocialPollWatermark>? parsed = JsonSerializer.Deserialize<Dictionary<string, SocialPollWatermark>>(raw, _jsonOptions);
            return parsed is null
                ? new Dictionary<string, SocialPollWatermark>(StringComparer.OrdinalIgnoreCase)
                : new Dictionary<string, SocialPollWatermark>(parsed, StringComparer.OrdinalIgnoreCase);
        }
        catch (JsonException)
        {
            return new Dictionary<string, SocialPollWatermark>(StringComparer.OrdinalIgnoreCase);
        }
    }

    /// <summary>
    /// Persists polling watermarks into Tier-B storage.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="watermarks">The watermark dictionary to persist.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the write operation.</returns>
    private ValueTask SaveWatermarksAsync(
        Guid workspaceId,
        Dictionary<string, SocialPollWatermark> watermarks,
        CancellationToken cancellationToken) =>
        this._keyValueStore.SetAsync(
            workspaceId,
            SocialWorkspaceDefaults.SettingsTableName,
            SocialWorkspaceDefaults.SocialSectionName,
            SocialWorkspaceDefaults.WatermarksVariableName,
            JsonSerializer.Serialize(watermarks, _jsonOptions),
            cancellationToken);

    /// <summary>
    /// Loads and prunes persisted own-post suppression records using the configured TTL (minimum 1 hour).
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="now">The current UTC timestamp.</param>
    /// <param name="ttl">The retention window.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A mutable list of active own-post records.</returns>
    private async ValueTask<List<SocialOwnPostRecord>> LoadOwnPostsAsync(
        Guid workspaceId,
        DateTimeOffset now,
        TimeSpan ttl,
        CancellationToken cancellationToken)
    {
        string? raw = await this._keyValueStore
            .GetStringAsync(
                workspaceId,
                SocialWorkspaceDefaults.SettingsTableName,
                SocialWorkspaceDefaults.SocialSectionName,
                SocialWorkspaceDefaults.OwnPostsVariableName,
                null,
                cancellationToken)
            .ConfigureAwait(false);

        if (string.IsNullOrWhiteSpace(raw))
        {
            return [];
        }

        try
        {
            List<SocialOwnPostRecord> parsed = JsonSerializer.Deserialize<List<SocialOwnPostRecord>>(raw, _jsonOptions) ?? [];
            _ = parsed.RemoveAll(record =>
                string.IsNullOrWhiteSpace(record.PostId)
                || !record.CreatedAtUtc.HasValue
                || (now - record.CreatedAtUtc.Value.ToUniversalTime()) > ttl);
            return parsed;
        }
        catch (JsonException)
        {
            return [];
        }
    }

    /// <summary>
    /// Persists active own-post suppression records to Tier-B storage.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="records">The records to persist.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the write operation.</returns>
    private ValueTask SaveOwnPostsAsync(
        Guid workspaceId,
        List<SocialOwnPostRecord> records,
        CancellationToken cancellationToken) =>
        this._keyValueStore.SetAsync(
            workspaceId,
            SocialWorkspaceDefaults.SettingsTableName,
            SocialWorkspaceDefaults.SocialSectionName,
            SocialWorkspaceDefaults.OwnPostsVariableName,
            JsonSerializer.Serialize(records, _jsonOptions),
            cancellationToken);

    /// <summary>
    /// Constructs the composite watermark dictionary key for a platform and poll type.
    /// </summary>
    /// <param name="platformId">The canonical platform identifier.</param>
    /// <param name="pollType">The poll type.</param>
    /// <returns>The composite key string.</returns>
    private static string BuildWatermarkKey(string platformId, SocialPollType pollType) =>
        $"{platformId}:{pollType}";

    /// <summary>
    /// Checks whether the configured linked account identifier changed relative to the stored watermark.
    /// </summary>
    /// <param name="previousAccountId">The account identifier recorded in the watermark.</param>
    /// <param name="currentAccountId">The currently configured account identifier.</param>
    /// <returns><see langword="true"/> when the linked account changed; otherwise, <see langword="false"/>.</returns>
    private static bool HasLinkedAccountChanged(string? previousAccountId, string? currentAccountId)
    {
        string? prev = string.IsNullOrWhiteSpace(previousAccountId) ? null : previousAccountId.Trim();
        string? curr = string.IsNullOrWhiteSpace(currentAccountId) ? null : currentAccountId.Trim();
        return (prev is not null || curr is not null)
            && !string.Equals(prev, curr, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Returns fetched items sorted oldest-first by publication timestamp and identifier.
    /// </summary>
    /// <param name="items">Optional fetched items list.</param>
    /// <returns>A sorted mutable list of items.</returns>
    private static List<SocialItem> SortOldestFirst(IReadOnlyList<SocialItem>? items) =>
        items is null || items.Count == 0
            ? []
            : [.. items.OrderBy(static item => item.PublishedAt?.ToUniversalTime() ?? DateTimeOffset.MinValue).ThenBy(static item => item.Id ?? string.Empty, StringComparer.Ordinal)];

    /// <summary>
    /// Filters an oldest-first item list down to items strictly newer than <paramref name="watermark"/>.
    /// </summary>
    /// <param name="orderedItems">Items sorted oldest-first.</param>
    /// <param name="watermark">Optional previous polling watermark.</param>
    /// <returns>A list of unseen items preserving oldest-first order.</returns>
    private static List<SocialItem> FilterAfterWatermark(List<SocialItem> orderedItems, SocialPollWatermark? watermark)
    {
        if (watermark is null || orderedItems.Count == 0)
        {
            return orderedItems;
        }

        int lastSeenIndex = -1;
        if (!string.IsNullOrWhiteSpace(watermark.LastItemId))
        {
            for (int index = 0; index < orderedItems.Count; index++)
            {
                if (string.Equals(orderedItems[index].Id, watermark.LastItemId, StringComparison.Ordinal))
                {
                    lastSeenIndex = index;
                }
            }
        }

        List<SocialItem> unseen = [];
        for (int index = lastSeenIndex + 1; index < orderedItems.Count; index++)
        {
            SocialItem candidate = orderedItems[index];
            if (watermark.LastPublishedAtUtc.HasValue
                && candidate.PublishedAt.HasValue
                && candidate.PublishedAt.Value.ToUniversalTime() < watermark.LastPublishedAtUtc.Value.ToUniversalTime())
            {
                continue;
            }

            if (watermark.LastPublishedAtUtc.HasValue
                && candidate.PublishedAt.HasValue
                && candidate.PublishedAt.Value.ToUniversalTime() == watermark.LastPublishedAtUtc.Value.ToUniversalTime()
                && !string.IsNullOrWhiteSpace(watermark.LastItemId)
                && string.Equals(candidate.Id, watermark.LastItemId, StringComparison.Ordinal))
            {
                continue;
            }

            unseen.Add(candidate);
        }

        return unseen;
    }

    /// <summary>
    /// Checks whether a fetched authored post identifier is present in persisted own-post memory.
    /// </summary>
    /// <param name="ownPosts">Active own-post records.</param>
    /// <param name="platformId">The canonical platform identifier.</param>
    /// <param name="postId">The fetched post identifier.</param>
    /// <returns><see langword="true"/> when matched; otherwise, <see langword="false"/>.</returns>
    private static bool IsOwnPost(List<SocialOwnPostRecord> ownPosts, string platformId, string postId) =>
        ownPosts.Exists(record =>
            string.Equals(record.PlatformId, platformId, StringComparison.OrdinalIgnoreCase)
            && string.Equals(record.PostId, postId, StringComparison.Ordinal));

    /// <summary>
    /// Determines whether an item was authored by an external viewer rather than the connected streamer account.
    /// </summary>
    /// <param name="item">The social item to inspect.</param>
    /// <param name="pollType">The poll type that returned the item.</param>
    /// <returns><see langword="true"/> for viewer-authored items; otherwise, <see langword="false"/>.</returns>
    private static bool IsViewerAuthoredItem(SocialItem item, SocialPollType pollType) =>
        pollType is SocialPollType.Mentions or SocialPollType.Reposts
        || item.ItemType is SocialItemType.Mention or SocialItemType.Reply or SocialItemType.Quote or SocialItemType.Repost;

    /// <summary>
    /// Maps a <see cref="SocialPollType"/> to the normalized event identifier expected by <see cref="IPlatformEventCoordinator"/>.
    /// </summary>
    /// <param name="pollType">The poll type.</param>
    /// <returns>The normalized event type string.</returns>
    private static string ResolveEventType(SocialPollType pollType) => pollType switch
    {
        SocialPollType.Mentions => "core.social.mention",
        SocialPollType.Reposts => "core.social.repost",
        SocialPollType.Posts => "core.social.post",
        _ => "core.social.post",
    };

    /// <summary>
    /// Maps a <see cref="SocialPollType"/> to the ledger activity key.
    /// </summary>
    /// <param name="pollType">The poll type.</param>
    /// <returns>The ledger activity key (<c>post</c>, <c>mention</c>, or <c>repost</c>).</returns>
    private static string ResolveActivityKey(SocialPollType pollType) => pollType switch
    {
        SocialPollType.Mentions => "mention",
        SocialPollType.Reposts => "repost",
        SocialPollType.Posts => "post",
        _ => "post",
    };

    /// <summary>
    /// Maps a <see cref="SocialPollType"/> to the Discord content feed bucket name.
    /// </summary>
    /// <param name="pollType">The poll type.</param>
    /// <returns>The content type bucket (<c>posts</c>, <c>mentions</c>, or <c>reposts</c>).</returns>
    private static string ResolveContentType(SocialPollType pollType) => pollType switch
    {
        SocialPollType.Mentions => "mentions",
        SocialPollType.Reposts => "reposts",
        SocialPollType.Posts => "posts",
        _ => "posts",
    };

    /// <summary>
    /// Constructs a <see cref="NormalizedPlatformEvent"/> for an inbound social item.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="platformId">The canonical platform identifier.</param>
    /// <param name="channelId">The connected account ID.</param>
    /// <param name="channelLogin">The connected account handle.</param>
    /// <param name="eventType">The normalized social event type.</param>
    /// <param name="item">The social item payload.</param>
    /// <param name="fallbackTimestamp">Fallback UTC timestamp.</param>
    /// <returns>The constructed <see cref="NormalizedPlatformEvent"/>.</returns>
    private static NormalizedPlatformEvent BuildSocialNormalizedEvent(
        Guid workspaceId,
        string platformId,
        string? channelId,
        string? channelLogin,
        string eventType,
        SocialItem item,
        DateTimeOffset fallbackTimestamp)
    {
        DateTimeOffset occurredAt = item.PublishedAt?.ToUniversalTime() ?? fallbackTimestamp;
        Dictionary<string, string> metadata = new(StringComparer.OrdinalIgnoreCase)
        {
            [IntegrationMetadataKeys.ProviderId] = platformId,
            [IntegrationMetadataKeys.Area] = IntegrationArea.Social.ToString(),
            [IntegrationMetadataKeys.SocialItemType] = (item.ItemType ?? SocialItemType.Post).ToString(),
            [IntegrationMetadataKeys.TimestampUtc] = occurredAt.ToString("O"),
        };

        if (!string.IsNullOrWhiteSpace(item.Id))
        {
            metadata[IntegrationMetadataKeys.ExternalEventId] = item.Id;
        }

        if (item.Url is not null)
        {
            metadata[IntegrationMetadataKeys.SocialItemUrl] = item.Url.ToString();
        }

        if (!string.IsNullOrWhiteSpace(item.Text))
        {
            metadata[IntegrationMetadataKeys.Message] = item.Text;
        }

        return new NormalizedPlatformEvent(
            WorkspaceId: workspaceId,
            PlatformId: platformId,
            PlatformOrigin: PlatformEventOrigin.Primary,
            ChannelId: channelId ?? platformId,
            ChannelLogin: channelLogin ?? platformId,
            MessageId: $"{platformId}:{eventType}:{item.Id ?? occurredAt.ToUnixTimeMilliseconds().ToString(System.Globalization.CultureInfo.InvariantCulture)}",
            EventType: eventType,
            ActorUserId: item.AuthorId,
            ActorLogin: item.AuthorHandle,
            ActorDisplayName: item.AuthorDisplayName ?? item.AuthorHandle,
            ViewerMessageText: item.Text,
            OccurredAtUtc: occurredAt,
            Metadata: metadata);
    }

    /// <summary>
    /// Formats a sanitized single-line chat announcement for an approved social item.
    /// </summary>
    /// <param name="platformDisplayName">The platform display name.</param>
    /// <param name="pollType">The poll type.</param>
    /// <param name="item">The social item payload.</param>
    /// <returns>The chat-sanitized announcement string (at most 250 characters).</returns>
    private static string FormatChatAnnouncement(string platformDisplayName, SocialPollType pollType, SocialItem item)
    {
        string author = SocialTextSanitizer.SanitizeForChat(item.AuthorDisplayName ?? item.AuthorHandle ?? platformDisplayName, 40);
        string body = SocialTextSanitizer.SanitizeForChat(item.Text);
        string action = pollType switch
        {
            SocialPollType.Mentions => $"New {platformDisplayName} mention from {author}",
            SocialPollType.Reposts => $"{author} reposted on {platformDisplayName}",
            SocialPollType.Posts => $"New {platformDisplayName} post",
            _ => $"New {platformDisplayName} post",
        };

        string composed = string.IsNullOrWhiteSpace(body)
            ? action
            : $"{action}: {body}";
        return SocialTextSanitizer.SanitizeForChat(composed);
    }

    /// <summary>
    /// Logs a warning when polling a social platform feed fails.
    /// </summary>
    /// <param name="logger">The target logger.</param>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="platformId">The platform identifier.</param>
    /// <param name="pollType">The poll type.</param>
    /// <param name="errorMessage">The diagnostic error message.</param>
    [LoggerMessage(
        EventId = 1,
        Level = LogLevel.Warning,
        Message = "Social poll failed for workspace {WorkspaceId} ({PlatformId}/{PollType}): {ErrorMessage}")]
    private static partial void LogFetchFailed(
        ILogger logger,
        Guid workspaceId,
        string platformId,
        SocialPollType pollType,
        string errorMessage);

    /// <summary>
    /// Logs an informational notice when moderation rejects an inbound viewer-authored social item.
    /// </summary>
    /// <param name="logger">The target logger.</param>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="platformId">The platform identifier.</param>
    /// <param name="itemId">The blocked item identifier.</param>
    /// <param name="reason">The moderation reason.</param>
    [LoggerMessage(
        EventId = 2,
        Level = LogLevel.Information,
        Message = "Blocked inbound social item for workspace {WorkspaceId} ({PlatformId}/{ItemId}) due to moderation: {Reason}")]
    private static partial void LogItemBlockedByModeration(
        ILogger logger,
        Guid workspaceId,
        string platformId,
        string itemId,
        string reason);
}

/// <summary>
/// Hosted background service driving the single shared 15-second <see cref="PeriodicTimer"/> tick for
/// <see cref="ISocialPollerService"/> and periodic <see cref="ISocialAutoPostService"/> checks, while
/// subscribing to stream lifecycle <see cref="NormalizedPlatformEvent"/> publications on <see cref="IEventBus"/>.
/// </summary>
/// <remarks>
/// <para>
/// Initializes a new instance of the <see cref="SocialPollerHostedService"/> class.
/// </para>
/// </remarks>
/// <param name="pollerService">The shared social poller service.</param>
/// <param name="autoPostService">The social auto-post service.</param>
/// <param name="eventBus">The in-process event bus.</param>
/// <param name="timeProvider">Optional clock instance; defaults to <see cref="TimeProvider.System"/>.</param>
/// <param name="logger">Optional logger instance.</param>
public sealed partial class SocialPollerHostedService(
    ISocialPollerService pollerService,
    ISocialAutoPostService autoPostService,
    IEventBus eventBus,
    TimeProvider? timeProvider = null,
    ILogger<SocialPollerHostedService>? logger = null) : BackgroundService
{
    /// <summary>
    /// Shared social poller service.
    /// </summary>
    private readonly ISocialPollerService _pollerService = pollerService ?? throw new ArgumentNullException(nameof(pollerService));

    /// <summary>
    /// Social auto-post service.
    /// </summary>
    private readonly ISocialAutoPostService _autoPostService = autoPostService ?? throw new ArgumentNullException(nameof(autoPostService));

    /// <summary>
    /// In-process event bus supplying stream lifecycle events.
    /// </summary>
    private readonly IEventBus _eventBus = eventBus ?? throw new ArgumentNullException(nameof(eventBus));

    /// <summary>
    /// Clock used to construct the shared 15-second <see cref="PeriodicTimer"/>.
    /// </summary>
    private readonly TimeProvider _timeProvider = timeProvider ?? TimeProvider.System;

    /// <summary>
    /// Logger instance for background tick diagnostics.
    /// </summary>
    private readonly ILogger<SocialPollerHostedService> _logger = logger ?? NullLogger<SocialPollerHostedService>.Instance;

    /// <summary>
    /// Active event bus subscription handle.
    /// </summary>
    private IDisposable? _subscription;

    /// <inheritdoc/>
    public override Task StartAsync(CancellationToken cancellationToken)
    {
        this._subscription ??= this._eventBus.Subscribe<NormalizedPlatformEvent>(this.HandlePlatformEventAsync);
        return base.StartAsync(cancellationToken);
    }

    /// <inheritdoc/>
    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        this.DisposeSubscription();
        await base.StopAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc/>
    public override void Dispose()
    {
        this.DisposeSubscription();
        base.Dispose();
    }

    /// <inheritdoc/>
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Shared background polling loop must isolate per-workspace failures so other workspaces keep running.")]
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using PeriodicTimer timer = new(SocialWorkspaceDefaults.SharedPollTickInterval, this._timeProvider);
        while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false))
        {
            IReadOnlyList<Guid> workspaces = await this._pollerService.GetTrackedWorkspacesAsync(stoppingToken).ConfigureAwait(false);
            foreach (Guid workspaceId in workspaces)
            {
                try
                {
                    _ = await this._pollerService.PollWorkspaceOnceAsync(workspaceId, stoppingToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    LogTickFailed(this._logger, workspaceId, "poll", ex);
                }

                try
                {
                    _ = await this._autoPostService.ProcessPeriodicTickAsync(workspaceId, stoppingToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    LogTickFailed(this._logger, workspaceId, "periodic_autopost", ex);
                }
            }
        }
    }

    /// <summary>
    /// Forwards stream lifecycle events to <see cref="ISocialAutoPostService"/> and tracks their workspace.
    /// </summary>
    /// <param name="platformEvent">The incoming normalized platform event.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous handler.</returns>
    private async ValueTask HandlePlatformEventAsync(NormalizedPlatformEvent platformEvent, CancellationToken cancellationToken)
    {
        if (platformEvent is null || platformEvent.WorkspaceId == Guid.Empty)
        {
            return;
        }

        this._pollerService.TrackWorkspace(platformEvent.WorkspaceId);
        await this._autoPostService.HandlePlatformEventAsync(platformEvent, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Disposes and clears the active event bus subscription.
    /// </summary>
    private void DisposeSubscription()
    {
        IDisposable? subscription = Interlocked.Exchange(ref this._subscription, null);
        subscription?.Dispose();
    }

    /// <summary>
    /// Logs a warning when a single workspace polling or periodic auto-post tick throws.
    /// </summary>
    /// <param name="logger">The target logger.</param>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="phase">The failing phase name.</param>
    /// <param name="exception">The exception thrown.</param>
    [LoggerMessage(
        EventId = 1,
        Level = LogLevel.Warning,
        Message = "Social background tick ({Phase}) failed for workspace {WorkspaceId}.")]
    private static partial void LogTickFailed(
        ILogger logger,
        Guid workspaceId,
        string phase,
        Exception exception);
}
