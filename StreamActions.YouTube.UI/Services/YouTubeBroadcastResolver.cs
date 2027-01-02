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

using Microsoft.Extensions.Caching.Hybrid;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using StreamActions.Abstractions.Events;
using StreamActions.Abstractions.Plugins;
using StreamActions.Abstractions.Storage;
using StreamActions.YouTube.Api.Channels;
using StreamActions.YouTube.Api.Common;
using StreamActions.YouTube.Api.LiveBroadcasts;
using StreamActions.YouTube.Api.LiveBroadcasts.Objects;
using StreamActions.YouTube.Api.Videos;
using StreamActions.YouTube.UI.Abstractions;
using StreamActions.YouTube.UI.Platforms;
using StreamActions.YouTube.UI.Plugins;
using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;

namespace StreamActions.YouTube.UI.Services;

/// <summary>
/// Two-tier YouTube Live broadcast resolver managing offline slow polling (5–15 minutes with quota backoff),
/// active live-stream polling (30–60 seconds), <see cref="YouTubeChatPlatform"/> stream binding,
/// <see cref="IPlatformEventCoordinator"/> event emission, <see cref="IYouTubeChapterTracker"/> notifications,
/// and 50-ID batched public channel/video queries.
/// </summary>
public sealed partial class YouTubeBroadcastResolver : IYouTubeBroadcastResolver, IAsyncDisposable
{
    #region Public Constants

    /// <summary>
    /// Canonical lowercase platform identifier for YouTube.
    /// </summary>
    public const string YouTubePlatformId = "youtube";

    /// <summary>
    /// Key-value table name storing cached YouTube broadcast and channel identifiers.
    /// </summary>
    public const string BroadcastCacheTableName = "youtube_broadcasts";

    /// <summary>
    /// Key-value section name for cached workspace broadcast state.
    /// </summary>
    public const string BroadcastSectionName = "active";

    #endregion Public Constants

    #region Private Constants

    /// <summary>
    /// Maximum number of IDs per batched public YouTube Data API request.
    /// </summary>
    private const int _maxBatchSize = 50;

    #endregion Private Constants

    #region Private Fields

    /// <summary>
    /// Optional DI scope factory used to acquire scoped <see cref="IYouTubeWorkspaceSessionProvider"/> instances.
    /// </summary>
    private readonly IServiceScopeFactory? _scopeFactory;

    /// <summary>
    /// Optional direct <see cref="IYouTubeWorkspaceSessionProvider"/> override for unit testing.
    /// </summary>
    private readonly IYouTubeWorkspaceSessionProvider? _sessionProvider;

    /// <summary>
    /// Quota budget service governing backoff multipliers and hard-cap gating.
    /// </summary>
    private readonly IYouTubeQuotaBudgetService _quotaBudgetService;

    /// <summary>
    /// Chat platform adapter bound and detached as broadcasts go live or complete.
    /// </summary>
    private readonly YouTubeChatPlatform _chatPlatform;

    /// <summary>
    /// Optional chapter tracker notified on stream start, category change, and stream end.
    /// </summary>
    private readonly IYouTubeChapterTracker? _chapterTracker;

    /// <summary>
    /// Optional unified platform event coordinator receiving <c>stream.online</c>, <c>stream.offline</c>, and <c>channel.update</c>.
    /// </summary>
    private readonly IPlatformEventCoordinator? _eventCoordinator;

    /// <summary>
    /// Optional workspace key-value store caching immutable channel and active broadcast IDs.
    /// </summary>
    private readonly IWorkspaceKeyValueStore? _keyValueStore;

    /// <summary>
    /// Optional <see cref="HybridCache"/> caching channel and active broadcast metadata.
    /// </summary>
    private readonly HybridCache? _hybridCache;

    /// <summary>
    /// Optional node topology governing whether platform sources run on this node.
    /// </summary>
    private readonly INodeTopology? _nodeTopology;

    /// <summary>
    /// Optional workspace shard router governing per-workspace ownership on source shards.
    /// </summary>
    private readonly IWorkspaceShardRouter? _shardRouter;

    /// <summary>
    /// Optional dynamic partition lease coordinator raising ownership transitions for clustered source nodes.
    /// </summary>
    private readonly IPartitionLeaseCoordinator? _partitionLeaseCoordinator;

    /// <summary>
    /// Time provider governing polling cadences and event timestamps.
    /// </summary>
    private readonly TimeProvider _timeProvider;

    /// <summary>
    /// Plugin options supplying offline and live poll intervals.
    /// </summary>
    private readonly YouTubePluginOptions _options;

    /// <summary>
    /// Logger for broadcast transitions and polling diagnostics.
    /// </summary>
    private readonly ILogger<YouTubeBroadcastResolver> _logger;

    /// <summary>
    /// Desired workspace identifiers whose polling state may toggle during dynamic lease rebalancing.
    /// </summary>
    private readonly ConcurrentDictionary<Guid, byte> _desiredWorkspaces = new();

    /// <summary>
    /// Tracked workspace polling entries keyed by workspace identifier.
    /// </summary>
    private readonly ConcurrentDictionary<Guid, WorkspaceTrackingEntry> _entries = new();

    /// <summary>
    /// Cancellation source signaled during <see cref="DisposeAsync"/> to stop in-flight ownership rebalance work.
    /// </summary>
    private readonly CancellationTokenSource _disposeCts = new();

    /// <summary>
    /// Asynchronous mutex serializing dynamic lease ownership rebalance transitions.
    /// </summary>
    private readonly SemaphoreSlim _rebalanceGate = new(1, 1);

    /// <summary>
    /// Active event handler subscribed to <see cref="IPartitionLeaseCoordinator.OwnershipChanged"/>.
    /// </summary>
    private EventHandler<PartitionOwnershipChangedEventArgs>? _ownershipChangedHandler;

    /// <summary>
    /// Non-zero once <see cref="DisposeAsync"/> has begun.
    /// </summary>
    private int _disposed;

    #endregion Private Fields

    #region Public Constructors

    /// <summary>
    /// Initializes a new instance of the <see cref="YouTubeBroadcastResolver"/> class for dependency injection.
    /// </summary>
    /// <param name="scopeFactory">The DI scope factory.</param>
    /// <param name="quotaBudgetService">The YouTube quota budget service.</param>
    /// <param name="chatPlatform">The YouTube chat platform adapter.</param>
    /// <param name="chapterTracker">Optional VOD chapter tracker.</param>
    /// <param name="eventCoordinator">Optional unified platform event coordinator.</param>
    /// <param name="keyValueStore">Optional workspace key-value store.</param>
    /// <param name="hybridCache">Optional <see cref="HybridCache"/>.</param>
    /// <param name="nodeTopology">Optional node topology.</param>
    /// <param name="shardRouter">Optional workspace shard router.</param>
    /// <param name="options">Optional plugin options.</param>
    /// <param name="timeProvider">Optional time provider.</param>
    /// <param name="logger">Optional logger instance.</param>
    /// <param name="partitionLeaseCoordinator">Optional partition lease coordinator for dynamic source bucket rebalancing.</param>
    [ActivatorUtilitiesConstructor]
    public YouTubeBroadcastResolver(
        IServiceScopeFactory scopeFactory,
        IYouTubeQuotaBudgetService quotaBudgetService,
        YouTubeChatPlatform chatPlatform,
        IYouTubeChapterTracker? chapterTracker = null,
        IPlatformEventCoordinator? eventCoordinator = null,
        IWorkspaceKeyValueStore? keyValueStore = null,
        HybridCache? hybridCache = null,
        INodeTopology? nodeTopology = null,
        IWorkspaceShardRouter? shardRouter = null,
        IOptions<YouTubePluginOptions>? options = null,
        TimeProvider? timeProvider = null,
        ILogger<YouTubeBroadcastResolver>? logger = null,
        IPartitionLeaseCoordinator? partitionLeaseCoordinator = null)
    {
        ArgumentNullException.ThrowIfNull(scopeFactory);
        ArgumentNullException.ThrowIfNull(quotaBudgetService);
        ArgumentNullException.ThrowIfNull(chatPlatform);

        this._scopeFactory = scopeFactory;
        this._quotaBudgetService = quotaBudgetService;
        this._chatPlatform = chatPlatform;
        this._chapterTracker = chapterTracker;
        this._eventCoordinator = eventCoordinator;
        this._keyValueStore = keyValueStore;
        this._hybridCache = hybridCache;
        this._nodeTopology = nodeTopology;
        this._shardRouter = shardRouter;
        this._partitionLeaseCoordinator = partitionLeaseCoordinator;
        this._options = options?.Value ?? new YouTubePluginOptions();
        this._timeProvider = timeProvider ?? TimeProvider.System;
        this._logger = logger ?? NullLogger<YouTubeBroadcastResolver>.Instance;
        this.SubscribeOwnershipChanged();
    }

    #endregion Public Constructors

    #region Internal Constructors

    /// <summary>
    /// Initializes a new instance of the <see cref="YouTubeBroadcastResolver"/> class with explicit test doubles.
    /// </summary>
    /// <param name="sessionProvider">The workspace session provider.</param>
    /// <param name="quotaBudgetService">The YouTube quota budget service.</param>
    /// <param name="chatPlatform">The YouTube chat platform adapter.</param>
    /// <param name="chapterTracker">Optional VOD chapter tracker.</param>
    /// <param name="eventCoordinator">Optional unified platform event coordinator.</param>
    /// <param name="keyValueStore">Optional workspace key-value store.</param>
    /// <param name="hybridCache">Optional <see cref="HybridCache"/>.</param>
    /// <param name="nodeTopology">Optional node topology.</param>
    /// <param name="shardRouter">Optional workspace shard router.</param>
    /// <param name="options">Optional plugin options.</param>
    /// <param name="timeProvider">Optional time provider.</param>
    /// <param name="logger">Optional logger instance.</param>
    /// <param name="partitionLeaseCoordinator">Optional partition lease coordinator for dynamic source bucket rebalancing.</param>
    internal YouTubeBroadcastResolver(
        IYouTubeWorkspaceSessionProvider sessionProvider,
        IYouTubeQuotaBudgetService quotaBudgetService,
        YouTubeChatPlatform chatPlatform,
        IYouTubeChapterTracker? chapterTracker = null,
        IPlatformEventCoordinator? eventCoordinator = null,
        IWorkspaceKeyValueStore? keyValueStore = null,
        HybridCache? hybridCache = null,
        INodeTopology? nodeTopology = null,
        IWorkspaceShardRouter? shardRouter = null,
        YouTubePluginOptions? options = null,
        TimeProvider? timeProvider = null,
        ILogger<YouTubeBroadcastResolver>? logger = null,
        IPartitionLeaseCoordinator? partitionLeaseCoordinator = null)
    {
        ArgumentNullException.ThrowIfNull(sessionProvider);
        ArgumentNullException.ThrowIfNull(quotaBudgetService);
        ArgumentNullException.ThrowIfNull(chatPlatform);

        this._sessionProvider = sessionProvider;
        this._quotaBudgetService = quotaBudgetService;
        this._chatPlatform = chatPlatform;
        this._chapterTracker = chapterTracker;
        this._eventCoordinator = eventCoordinator;
        this._keyValueStore = keyValueStore;
        this._hybridCache = hybridCache;
        this._nodeTopology = nodeTopology;
        this._shardRouter = shardRouter;
        this._partitionLeaseCoordinator = partitionLeaseCoordinator;
        this._options = options ?? new YouTubePluginOptions();
        this._timeProvider = timeProvider ?? TimeProvider.System;
        this._logger = logger ?? NullLogger<YouTubeBroadcastResolver>.Instance;
        this.SubscribeOwnershipChanged();
    }

    #endregion Internal Constructors

    #region Public Methods

    /// <inheritdoc/>
    public ValueTask RegisterWorkspaceAsync(Guid workspaceId, CancellationToken cancellationToken = default)
    {
        if (workspaceId == Guid.Empty || !this.IsNodeEligibleForSources())
        {
            return ValueTask.CompletedTask;
        }

        if (this.UsesDynamicLeasing)
        {
            _ = this._desiredWorkspaces.TryAdd(workspaceId, 0);
        }

        if (!this.ShouldPollWorkspace(workspaceId))
        {
            return ValueTask.CompletedTask;
        }

        _ = this._entries.GetOrAdd(workspaceId, _ => new WorkspaceTrackingEntry(
            this.CreateDefaultState(workspaceId),
            this._timeProvider.GetUtcNow()));

        return ValueTask.CompletedTask;
    }

    /// <inheritdoc/>
    public async ValueTask UnregisterWorkspaceAsync(Guid workspaceId, CancellationToken cancellationToken = default)
    {
        _ = this._desiredWorkspaces.TryRemove(workspaceId, out _);
        _ = this._entries.TryRemove(workspaceId, out _);
        await this._chatPlatform.StopListeningAsync(workspaceId, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc/>
    public async ValueTask<YouTubeBroadcastState?> RefreshWorkspaceAsync(
        Guid workspaceId,
        CancellationToken cancellationToken = default)
    {
        if (!this.ShouldPollWorkspace(workspaceId))
        {
            return null;
        }

        WorkspaceTrackingEntry entry = this._entries.GetOrAdd(workspaceId, _ => new WorkspaceTrackingEntry(
            this.CreateDefaultState(workspaceId),
            this._timeProvider.GetUtcNow()));

        await entry.Gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return await this.PollWorkspaceCoreAsync(workspaceId, entry, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _ = entry.Gate.Release();
        }
    }

    /// <inheritdoc/>
    public async ValueTask PollDueWorkspacesAsync(CancellationToken cancellationToken = default)
    {
        if (!this.IsNodeEligibleForSources())
        {
            return;
        }

        DateTimeOffset now = this._timeProvider.GetUtcNow();
        foreach (KeyValuePair<Guid, WorkspaceTrackingEntry> pair in this._entries)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (!this.ShouldPollWorkspace(pair.Key))
            {
                continue;
            }

            if (now < pair.Value.NextPollAtUtc)
            {
                continue;
            }

            await pair.Value.Gate.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                if (this.ShouldPollWorkspace(pair.Key)
                    && this._entries.TryGetValue(pair.Key, out WorkspaceTrackingEntry? current)
                    && ReferenceEquals(current, pair.Value)
                    && this._timeProvider.GetUtcNow() >= pair.Value.NextPollAtUtc)
                {
                    _ = await this.PollWorkspaceCoreAsync(pair.Key, pair.Value, cancellationToken).ConfigureAwait(false);
                }
            }
            finally
            {
                _ = pair.Value.Gate.Release();
            }
        }
    }

    /// <inheritdoc/>
    public ValueTask<YouTubeBroadcastState?> GetStateAsync(Guid workspaceId, CancellationToken cancellationToken = default) => workspaceId == Guid.Empty
            ? ValueTask.FromResult<YouTubeBroadcastState?>(null)
            : this._entries.TryGetValue(workspaceId, out WorkspaceTrackingEntry? entry)
            ? ValueTask.FromResult<YouTubeBroadcastState?>(entry.State)
            : ValueTask.FromResult<YouTubeBroadcastState?>(null);

    /// <inheritdoc/>
    public async ValueTask<IReadOnlyDictionary<string, Video>> GetPublicVideosBatchedAsync(
        YouTubeSession session,
        IEnumerable<string> videoIds,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(videoIds);

        string[] distinctIds = [.. videoIds
            .Where(static id => !string.IsNullOrWhiteSpace(id))
            .Select(static id => id.Trim())
            .Distinct(StringComparer.Ordinal)];

        Dictionary<string, Video> results = new(StringComparer.Ordinal);
        if (distinctIds.Length == 0)
        {
            return results;
        }

        for (int offset = 0; offset < distinctIds.Length; offset += _maxBatchSize)
        {
            cancellationToken.ThrowIfCancellationRequested();
            int count = Math.Min(_maxBatchSize, distinctIds.Length - offset);
            string[] batch = distinctIds[offset..(offset + count)];

            YouTubeListResponse<Video>? response = await Video
                .GetAsync(session, ids: batch, part: "snippet,contentDetails,liveStreamingDetails,statistics")
                .ConfigureAwait(false);

            if (response?.Items is null)
            {
                continue;
            }

            foreach (Video video in response.Items)
            {
                if (!string.IsNullOrWhiteSpace(video.Id))
                {
                    results[video.Id] = video;
                }
            }
        }

        return results;
    }

    /// <inheritdoc/>
    public async ValueTask<IReadOnlyDictionary<string, Channel>> GetPublicChannelsBatchedAsync(
        YouTubeSession session,
        IEnumerable<string> channelIds,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(channelIds);

        string[] distinctIds = [.. channelIds
            .Where(static id => !string.IsNullOrWhiteSpace(id))
            .Select(static id => id.Trim())
            .Distinct(StringComparer.Ordinal)];

        Dictionary<string, Channel> results = new(StringComparer.Ordinal);
        if (distinctIds.Length == 0)
        {
            return results;
        }

        for (int offset = 0; offset < distinctIds.Length; offset += _maxBatchSize)
        {
            cancellationToken.ThrowIfCancellationRequested();
            int count = Math.Min(_maxBatchSize, distinctIds.Length - offset);
            string[] batch = distinctIds[offset..(offset + count)];

            YouTubeListResponse<Channel>? response = await Channel
                .GetAsync(session, ids: batch, part: "snippet,contentDetails,statistics")
                .ConfigureAwait(false);

            if (response?.Items is null)
            {
                continue;
            }

            foreach (Channel channel in response.Items)
            {
                if (!string.IsNullOrWhiteSpace(channel.Id))
                {
                    results[channel.Id] = channel;
                }
            }
        }

        return results;
    }

    /// <inheritdoc/>
    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref this._disposed, 1) != 0)
        {
            return;
        }

        this.UnsubscribeOwnershipChanged();
        await this._disposeCts.CancelAsync().ConfigureAwait(false);
        await this._rebalanceGate.WaitAsync().ConfigureAwait(false);
        try
        {
            _ = this._rebalanceGate.Release();
        }
        finally
        {
            this._rebalanceGate.Dispose();
            this._disposeCts.Dispose();
        }
    }

    #endregion Public Methods

    #region Private Methods

    /// <summary>
    /// Gets a value indicating whether dynamic lease rebalancing applies to this node.
    /// </summary>
    private bool UsesDynamicLeasing =>
        this._partitionLeaseCoordinator is { AssignmentMode: ShardAssignmentMode.DynamicLease }
        && (this._nodeTopology is null || this._nodeTopology.Mode == NodeMode.Source);

    /// <summary>
    /// Subscribes to <see cref="IPartitionLeaseCoordinator.OwnershipChanged"/> when this node runs platform sources.
    /// </summary>
    private void SubscribeOwnershipChanged()
    {
        if (this._partitionLeaseCoordinator is null || !this.IsNodeEligibleForSources())
        {
            return;
        }

        EventHandler<PartitionOwnershipChangedEventArgs> handler = this.OnLeaseOwnershipChanged;
        this._ownershipChangedHandler = handler;
        this._partitionLeaseCoordinator.OwnershipChanged += handler;
    }

    /// <summary>
    /// Unsubscribes any active <see cref="IPartitionLeaseCoordinator.OwnershipChanged"/> handler.
    /// </summary>
    private void UnsubscribeOwnershipChanged()
    {
        EventHandler<PartitionOwnershipChangedEventArgs>? handler = Interlocked.Exchange(ref this._ownershipChangedHandler, null);
        if (handler is not null && this._partitionLeaseCoordinator is not null)
        {
            this._partitionLeaseCoordinator.OwnershipChanged -= handler;
        }
    }

    /// <summary>
    /// Handles <see cref="IPartitionLeaseCoordinator.OwnershipChanged"/> transitions for the <c>source</c> role.
    /// </summary>
    /// <param name="sender">The event source.</param>
    /// <param name="args">The partition ownership transition details.</param>
    private void OnLeaseOwnershipChanged(object? sender, PartitionOwnershipChangedEventArgs args)
    {
        if (Volatile.Read(ref this._disposed) != 0
            || !this.UsesDynamicLeasing
            || !string.Equals(args.Role, "source", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        _ = this.RebalanceOwnershipAsync(args);
    }

    /// <summary>
    /// Serializes dynamic lease ownership transitions for registered workspaces on this source node.
    /// </summary>
    /// <param name="args">The partition ownership transition details.</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous rebalance pass.</returns>
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Background rebalance transitions must not fault lease coordinator threads.")]
    private async Task RebalanceOwnershipAsync(PartitionOwnershipChangedEventArgs args)
    {
        if (Volatile.Read(ref this._disposed) != 0)
        {
            return;
        }

        CancellationToken token;
        bool gateAcquired = false;
        try
        {
            token = this._disposeCts.Token;
            await this._rebalanceGate.WaitAsync(token).ConfigureAwait(false);
            gateAcquired = true;

            if (Volatile.Read(ref this._disposed) != 0)
            {
                return;
            }

            HashSet<int> releasedBuckets = [.. args.ReleasedBuckets];
            HashSet<int> acquiredBuckets = [.. args.AcquiredBuckets];
            Guid[] desiredWorkspaces = [.. this._desiredWorkspaces.Keys];

            foreach (Guid workspaceId in desiredWorkspaces)
            {
                token.ThrowIfCancellationRequested();

                int? bucketId = this._shardRouter?.GetShardForWorkspace(workspaceId);
                bool isReleased = bucketId.HasValue && releasedBuckets.Contains(bucketId.Value);
                bool isAcquired = bucketId.HasValue && acquiredBuckets.Contains(bucketId.Value);
                bool isOwned = this.ShouldPollWorkspace(workspaceId);

                if (isReleased || !isOwned)
                {
                    if (this._entries.TryRemove(workspaceId, out _))
                    {
                        await this._chatPlatform.StopListeningAsync(workspaceId, token).ConfigureAwait(false);
                    }
                }
                else if (isAcquired || !this._entries.ContainsKey(workspaceId))
                {
                    _ = this._entries.GetOrAdd(workspaceId, _ => new WorkspaceTrackingEntry(
                        this.CreateDefaultState(workspaceId),
                        this._timeProvider.GetUtcNow()));
                }
            }
        }
        catch (OperationCanceledException) when (Volatile.Read(ref this._disposed) != 0)
        {
            // Normal shutdown.
        }
        catch (ObjectDisposedException)
        {
            // Normal shutdown.
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            LogRebalanceFailed(this._logger, ex);
        }
        finally
        {
            if (gateAcquired)
            {
                try
                {
                    _ = this._rebalanceGate.Release();
                }
                catch (ObjectDisposedException)
                {
                    // Normal shutdown.
                }
            }
        }
    }

    /// <summary>
    /// Evaluates whether the current node runs platform sources.
    /// </summary>
    private bool IsNodeEligibleForSources() =>
        this._nodeTopology is null || this._nodeTopology.RunsPlatformSources;

    /// <summary>
    /// Evaluates whether the current node should poll <paramref name="workspaceId"/> under cluster sharding rules.
    /// </summary>
    private bool ShouldPollWorkspace(Guid workspaceId) =>
        workspaceId != Guid.Empty
        && (this._nodeTopology is null
            || (this._nodeTopology.RunsPlatformSources
                && (this._nodeTopology.Mode != NodeMode.Source
                    || this._shardRouter is null
                    || this._shardRouter.IsWorkspaceOwnedByCurrentNode(workspaceId))));

    /// <summary>
    /// Executes a single two-tier poll cycle for <paramref name="workspaceId"/>.
    /// </summary>
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Polling exceptions must update state and schedule backoff instead of crashing the background polling service.")]
    private async ValueTask<YouTubeBroadcastState> PollWorkspaceCoreAsync(
        Guid workspaceId,
        WorkspaceTrackingEntry entry,
        CancellationToken cancellationToken)
    {
        DateTimeOffset now = this._timeProvider.GetUtcNow();
        YouTubeBroadcastState previous = entry.State;

        AcquiredSession acquired = await this.AcquireSessionAsync(workspaceId, cancellationToken).ConfigureAwait(false);
        await using (acquired.ConfigureAwait(false))
        {
            if (acquired.Lease is not { } lease)
            {
                TimeSpan offlineCadence = this.ComputeOfflineCadence(clientId: null);
                entry.NextPollAtUtc = now + offlineCadence;
                entry.State = previous with
                {
                    LastPolledAtUtc = now,
                    CurrentPollInterval = offlineCadence,
                    ChatConnected = this._chatPlatform.IsListening(workspaceId),
                };
                return entry.State;
            }

            string? clientId = lease.ClientId;
            if (!previous.IsLive && !this._quotaBudgetService.CanPollNonEssential(clientId))
            {
                TimeSpan throttledCadence = this.ComputeOfflineCadence(clientId);
                entry.NextPollAtUtc = now + throttledCadence;
                entry.State = previous with
                {
                    ChannelId = string.IsNullOrWhiteSpace(lease.ChannelId) ? previous.ChannelId : lease.ChannelId,
                    ChannelTitle = string.IsNullOrWhiteSpace(lease.ChannelHandle) ? previous.ChannelTitle : lease.ChannelHandle,
                    LastPolledAtUtc = now,
                    CurrentPollInterval = throttledCadence,
                    LastError = "Daily YouTube API quota hard cap reached; non-essential offline polling paused.",
                };
                return entry.State;
            }

            try
            {
                string? channelId = !string.IsNullOrWhiteSpace(lease.ChannelId) ? lease.ChannelId : previous.ChannelId;
                string channelHandle = !string.IsNullOrWhiteSpace(lease.ChannelHandle)
                    ? lease.ChannelHandle
                    : previous.ChannelTitle ?? channelId ?? string.Empty;

                // Resolve and cache immutable channelId + uploadsPlaylistId once if missing.
                if (string.IsNullOrWhiteSpace(channelId))
                {
                    YouTubeListResponse<Channel>? channelRes = await Channel
                        .GetAsync(lease.YouTubeSession, mine: true, part: "snippet,contentDetails")
                        .ConfigureAwait(false);

                    Channel? ownChannel = channelRes?.Items is { Count: > 0 } chItems ? chItems[0] : null;
                    if (ownChannel is not null)
                    {
                        channelId = ownChannel.Id;
                        channelHandle = ownChannel.Snippet?.CustomUrl ?? ownChannel.Snippet?.Title ?? channelHandle;
                        await this.CacheChannelMetadataAsync(workspaceId, channelId, ownChannel.ContentDetails?.RelatedPlaylists?.Uploads, cancellationToken).ConfigureAwait(false);
                    }
                }

                LiveBroadcast? broadcast;
                if (previous.IsLive && !string.IsNullOrWhiteSpace(previous.BroadcastId))
                {
                    YouTubeListResponse<LiveBroadcast>? byIdRes = await LiveBroadcast
                        .GetAsync(lease.YouTubeSession, ids: [previous.BroadcastId], part: "snippet,contentDetails,status")
                        .ConfigureAwait(false);
                    broadcast = byIdRes?.Items is { Count: > 0 } bItems ? bItems[0] : null;
                }
                else
                {
                    YouTubeListResponse<LiveBroadcast>? activeRes = await LiveBroadcast
                        .GetAsync(lease.YouTubeSession, broadcastStatus: "active", part: "snippet,contentDetails,status")
                        .ConfigureAwait(false);
                    broadcast = activeRes?.Items is { Count: > 0 } activeItems
                        ? activeItems.FirstOrDefault(static b =>
                            b.BroadcastStatus?.LifeCycleStatus == LiveBroadcastStatusTypes.Live)
                            ?? activeItems[0]
                        : null;
                }

                bool isBroadcastLive = broadcast is not null
                    && broadcast.BroadcastStatus?.LifeCycleStatus == LiveBroadcastStatusTypes.Live
                    && !broadcast.Snippet?.ActualEndTime.HasValue == true;

                if (isBroadcastLive && broadcast is not null)
                {
                    string broadcastId = broadcast.Id ?? previous.BroadcastId ?? string.Empty;
                    string? liveChatId = broadcast.Snippet?.LiveChatId;
                    string? title = broadcast.Snippet?.Title;
                    string? categoryId = previous.CategoryId;
                    ulong? concurrentViewers = previous.ConcurrentViewers;
                    DateTimeOffset actualStart = ResolveTimestamp(broadcast.Snippet?.ActualStartTime, now);

                    if (!string.IsNullOrWhiteSpace(broadcastId) && this._quotaBudgetService.CanPollNonEssential(clientId))
                    {
                        YouTubeListResponse<Video>? videoRes = await Video
                            .GetAsync(lease.YouTubeSession, ids: [broadcastId], part: "snippet,liveStreamingDetails")
                            .ConfigureAwait(false);
                        Video? liveVideo = videoRes?.Items is { Count: > 0 } vItems ? vItems[0] : null;
                        if (liveVideo is not null)
                        {
                            concurrentViewers = liveVideo.LiveStreamingDetails?.ConcurrentViewers;
                            categoryId = liveVideo.Snippet?.CategoryId ?? categoryId;
                            liveChatId ??= liveVideo.LiveStreamingDetails?.ActiveLiveChatId;
                            title ??= liveVideo.Snippet?.Title;
                        }
                    }

                    if (!this.IsActiveEntry(workspaceId, entry))
                    {
                        return entry.State;
                    }

                    bool wentOnline = !previous.IsLive || !string.Equals(previous.BroadcastId, broadcastId, StringComparison.Ordinal);

                    if (!string.IsNullOrWhiteSpace(liveChatId))
                    {
                        await this._chatPlatform.StartListeningAsync(
                            workspaceId,
                            liveChatId,
                            channelId ?? string.Empty,
                            channelHandle,
                            categoryId,
                            title,
                            cancellationToken).ConfigureAwait(false);
                    }

                    await this.CacheActiveBroadcastAsync(workspaceId, broadcastId, liveChatId, cancellationToken).ConfigureAwait(false);

                    if (wentOnline)
                    {
                        await this.PublishStreamOnlineAsync(
                            workspaceId,
                            channelId ?? broadcastId,
                            channelHandle,
                            broadcastId,
                            title,
                            categoryId,
                            actualStart,
                            cancellationToken).ConfigureAwait(false);

                        if (this._chapterTracker is not null)
                        {
                            await this._chapterTracker
                                .OnStreamStartedAsync(workspaceId, broadcastId, actualStart, categoryId, cancellationToken)
                                .ConfigureAwait(false);
                        }
                    }
                    else
                    {
                        bool titleChanged = !string.Equals(previous.Title, title, StringComparison.Ordinal);
                        bool categoryChanged = !string.Equals(previous.CategoryId, categoryId, StringComparison.Ordinal);

                        if (titleChanged || categoryChanged)
                        {
                            await this.PublishChannelUpdateAsync(
                                workspaceId,
                                channelId ?? broadcastId,
                                channelHandle,
                                broadcastId,
                                title,
                                categoryId,
                                now,
                                cancellationToken).ConfigureAwait(false);
                        }

                        if (categoryChanged && !string.IsNullOrWhiteSpace(categoryId) && this._chapterTracker is not null)
                        {
                            await this._chapterTracker
                                .OnCategoryChangedAsync(workspaceId, categoryId, cancellationToken)
                                .ConfigureAwait(false);
                        }
                    }

                    TimeSpan liveCadence = this._options.GetNormalizedLivePollInterval();
                    entry.NextPollAtUtc = now + liveCadence;
                    entry.State = new YouTubeBroadcastState(
                        WorkspaceId: workspaceId,
                        IsLive: true,
                        BroadcastId: broadcastId,
                        LiveChatId: liveChatId,
                        ChannelId: channelId,
                        ChannelTitle: channelHandle,
                        Title: title,
                        CategoryId: categoryId,
                        ConcurrentViewers: concurrentViewers,
                        ActualStartTimeUtc: actualStart,
                        ChatConnected: this._chatPlatform.IsListening(workspaceId),
                        LastPolledAtUtc: now,
                        CurrentPollInterval: liveCadence);

                    return entry.State;
                }

                if (!this.IsActiveEntry(workspaceId, entry))
                {
                    return entry.State;
                }

                // Transition live -> offline when broadcast completes or disappears.
                if (previous.IsLive)
                {
                    await this._chatPlatform.StopListeningAsync(workspaceId, cancellationToken).ConfigureAwait(false);
                    await this.ClearActiveBroadcastCacheAsync(workspaceId, cancellationToken).ConfigureAwait(false);

                    string endedBroadcastId = broadcast?.Id ?? previous.BroadcastId ?? string.Empty;
                    await this.PublishStreamOfflineAsync(
                        workspaceId,
                        channelId ?? endedBroadcastId,
                        channelHandle,
                        endedBroadcastId,
                        now,
                        cancellationToken).ConfigureAwait(false);

                    if (this._chapterTracker is not null)
                    {
                        _ = await this._chapterTracker
                            .OnStreamEndedAsync(workspaceId, endedBroadcastId, cancellationToken)
                            .ConfigureAwait(false);
                    }
                }

                TimeSpan nextOfflineCadence = this.ComputeOfflineCadence(clientId);
                entry.NextPollAtUtc = now + nextOfflineCadence;
                entry.State = new YouTubeBroadcastState(
                    WorkspaceId: workspaceId,
                    IsLive: false,
                    BroadcastId: null,
                    LiveChatId: null,
                    ChannelId: channelId,
                    ChannelTitle: channelHandle,
                    Title: null,
                    CategoryId: null,
                    ConcurrentViewers: null,
                    ActualStartTimeUtc: null,
                    ChatConnected: false,
                    LastPolledAtUtc: now,
                    CurrentPollInterval: nextOfflineCadence);

                return entry.State;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                LogPollFailed(this._logger, workspaceId, ex);
                TimeSpan fallbackCadence = previous.IsLive
                    ? this._options.GetNormalizedLivePollInterval()
                    : this.ComputeOfflineCadence(clientId);
                entry.NextPollAtUtc = now + fallbackCadence;
                entry.State = previous with
                {
                    LastPolledAtUtc = now,
                    CurrentPollInterval = fallbackCadence,
                    LastError = ex.Message,
                };
                return entry.State;
            }
        }
    }

    /// <summary>
    /// Computes the offline polling cadence adjusted by the <see cref="IYouTubeQuotaBudgetService"/> backoff multiplier.
    /// </summary>
    private TimeSpan ComputeOfflineCadence(string? clientId)
    {
        TimeSpan baseInterval = this._options.GetNormalizedOfflinePollInterval();
        double multiplier = this._quotaBudgetService.GetSlowPollBackoffMultiplier(clientId);
        return TimeSpan.FromTicks((long)Math.Round(baseInterval.Ticks * multiplier));
    }

    /// <summary>
    /// Publishes a <c>stream.online</c> <see cref="NormalizedPlatformEvent"/>.
    /// </summary>
    private async ValueTask PublishStreamOnlineAsync(
        Guid workspaceId,
        string channelId,
        string channelHandle,
        string broadcastId,
        string? title,
        string? categoryId,
        DateTimeOffset occurredAt,
        CancellationToken cancellationToken)
    {
        if (this._eventCoordinator is null)
        {
            return;
        }

        Dictionary<string, string> metadata = new(StringComparer.OrdinalIgnoreCase)
        {
            ["streamId"] = broadcastId,
        };
        if (!string.IsNullOrWhiteSpace(title))
        {
            metadata["title"] = title;
        }

        if (!string.IsNullOrWhiteSpace(categoryId))
        {
            metadata["categoryId"] = categoryId;
            metadata["categoryName"] = categoryId;
        }

        NormalizedPlatformEvent evt = new(
            workspaceId,
            YouTubePlatformId,
            PlatformEventOrigin.Primary,
            channelId,
            channelHandle,
            $"yt-online-{broadcastId}-{occurredAt.ToUnixTimeSeconds()}",
            "stream.online",
            OccurredAtUtc: occurredAt,
            Metadata: metadata);

        _ = await this._eventCoordinator.ProcessEventAsync(evt, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Publishes a <c>stream.offline</c> <see cref="NormalizedPlatformEvent"/>.
    /// </summary>
    private async ValueTask PublishStreamOfflineAsync(
        Guid workspaceId,
        string channelId,
        string channelHandle,
        string broadcastId,
        DateTimeOffset occurredAt,
        CancellationToken cancellationToken)
    {
        if (this._eventCoordinator is null)
        {
            return;
        }

        Dictionary<string, string> metadata = new(StringComparer.OrdinalIgnoreCase);
        if (!string.IsNullOrWhiteSpace(broadcastId))
        {
            metadata["streamId"] = broadcastId;
        }

        NormalizedPlatformEvent evt = new(
            workspaceId,
            YouTubePlatformId,
            PlatformEventOrigin.Primary,
            channelId,
            channelHandle,
            $"yt-offline-{broadcastId}-{occurredAt.ToUnixTimeSeconds()}",
            "stream.offline",
            OccurredAtUtc: occurredAt,
            Metadata: metadata);

        _ = await this._eventCoordinator.ProcessEventAsync(evt, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Publishes a <c>channel.update</c> <see cref="NormalizedPlatformEvent"/>.
    /// </summary>
    private async ValueTask PublishChannelUpdateAsync(
        Guid workspaceId,
        string channelId,
        string channelHandle,
        string broadcastId,
        string? title,
        string? categoryId,
        DateTimeOffset occurredAt,
        CancellationToken cancellationToken)
    {
        if (this._eventCoordinator is null)
        {
            return;
        }

        Dictionary<string, string> metadata = new(StringComparer.OrdinalIgnoreCase);
        if (!string.IsNullOrWhiteSpace(title))
        {
            metadata["title"] = title;
        }

        if (!string.IsNullOrWhiteSpace(categoryId))
        {
            metadata["categoryId"] = categoryId;
            metadata["categoryName"] = categoryId;
        }

        string uniqueSuffix = string.Create(CultureInfo.InvariantCulture, $"{occurredAt.UtcTicks}");
        NormalizedPlatformEvent evt = new(
            workspaceId,
            YouTubePlatformId,
            PlatformEventOrigin.Primary,
            channelId,
            channelHandle,
            $"yt-update-{broadcastId}-{uniqueSuffix}",
            "channel.update",
            OccurredAtUtc: occurredAt,
            Metadata: metadata);

        _ = await this._eventCoordinator.ProcessEventAsync(evt, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Caches immutable channel ID and uploads playlist ID into <see cref="_keyValueStore"/> and <see cref="_hybridCache"/>.
    /// </summary>
    private async ValueTask CacheChannelMetadataAsync(
        Guid workspaceId,
        string? channelId,
        string? uploadsPlaylistId,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(channelId))
        {
            return;
        }

        if (this._keyValueStore is not null)
        {
            await this._keyValueStore
                .SetAsync(workspaceId, BroadcastCacheTableName, BroadcastSectionName, "channel_id", channelId, cancellationToken)
                .ConfigureAwait(false);

            if (!string.IsNullOrWhiteSpace(uploadsPlaylistId))
            {
                await this._keyValueStore
                    .SetAsync(workspaceId, YouTubeLatestVideosService.ChannelMetadataTableName, channelId, YouTubeLatestVideosService.UploadsPlaylistVariableName, uploadsPlaylistId, cancellationToken)
                    .ConfigureAwait(false);
            }
        }

        if (this._hybridCache is not null)
        {
            await this._hybridCache.SetAsync(
                $"yt:channel_id:{workspaceId}",
                channelId,
                new HybridCacheEntryOptions { Expiration = TimeSpan.FromHours(12) },
                cancellationToken: cancellationToken).ConfigureAwait(false);

            if (!string.IsNullOrWhiteSpace(uploadsPlaylistId))
            {
                await this._hybridCache.SetAsync(
                    $"yt:uploads_playlist:{workspaceId}:{channelId}",
                    uploadsPlaylistId,
                    new HybridCacheEntryOptions { Expiration = TimeSpan.FromHours(12) },
                    cancellationToken: cancellationToken).ConfigureAwait(false);
            }
        }
    }

    /// <summary>
    /// Caches the active <c>LiveBroadcastId</c> and <c>LiveChatId</c> in <see cref="_keyValueStore"/> and <see cref="_hybridCache"/>.
    /// </summary>
    private async ValueTask CacheActiveBroadcastAsync(
        Guid workspaceId,
        string broadcastId,
        string? liveChatId,
        CancellationToken cancellationToken)
    {
        if (this._keyValueStore is not null)
        {
            await this._keyValueStore
                .SetAsync(workspaceId, BroadcastCacheTableName, BroadcastSectionName, "live_broadcast_id", broadcastId, cancellationToken)
                .ConfigureAwait(false);

            if (!string.IsNullOrWhiteSpace(liveChatId))
            {
                await this._keyValueStore
                    .SetAsync(workspaceId, BroadcastCacheTableName, BroadcastSectionName, "live_chat_id", liveChatId, cancellationToken)
                    .ConfigureAwait(false);
            }
        }

        if (this._hybridCache is not null)
        {
            await this._hybridCache.SetAsync(
                $"yt:active_broadcast:{workspaceId}",
                broadcastId,
                new HybridCacheEntryOptions { Expiration = TimeSpan.FromMinutes(15) },
                cancellationToken: cancellationToken).ConfigureAwait(false);

            if (!string.IsNullOrWhiteSpace(liveChatId))
            {
                await this._hybridCache.SetAsync(
                    $"yt:active_chat:{workspaceId}",
                    liveChatId,
                    new HybridCacheEntryOptions { Expiration = TimeSpan.FromMinutes(15) },
                    cancellationToken: cancellationToken).ConfigureAwait(false);
            }
        }
    }

    /// <summary>
    /// Clears cached active broadcast/chat identifiers when a stream ends.
    /// </summary>
    private async ValueTask ClearActiveBroadcastCacheAsync(Guid workspaceId, CancellationToken cancellationToken)
    {
        if (this._keyValueStore is not null)
        {
            _ = await this._keyValueStore
                .DeleteAsync(workspaceId, BroadcastCacheTableName, BroadcastSectionName, "live_broadcast_id", cancellationToken)
                .ConfigureAwait(false);
            _ = await this._keyValueStore
                .DeleteAsync(workspaceId, BroadcastCacheTableName, BroadcastSectionName, "live_chat_id", cancellationToken)
                .ConfigureAwait(false);
        }

        if (this._hybridCache is not null)
        {
            await this._hybridCache.RemoveAsync($"yt:active_broadcast:{workspaceId}", cancellationToken).ConfigureAwait(false);
            await this._hybridCache.RemoveAsync($"yt:active_chat:{workspaceId}", cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Creates an initial offline <see cref="YouTubeBroadcastState"/> for <paramref name="workspaceId"/>.
    /// </summary>
    private YouTubeBroadcastState CreateDefaultState(Guid workspaceId) => new(
        WorkspaceId: workspaceId,
        IsLive: false,
        BroadcastId: null,
        LiveChatId: null,
        ChannelId: null,
        ChannelTitle: null,
        Title: null,
        CategoryId: null,
        ConcurrentViewers: null,
        ActualStartTimeUtc: null,
        ChatConnected: false,
        LastPolledAtUtc: null,
        CurrentPollInterval: this._options.GetNormalizedOfflinePollInterval());

    /// <summary>
    /// Converts a nullable UTC <see cref="DateTime"/> to a UTC <see cref="DateTimeOffset"/>, falling back to <paramref name="fallback"/>.
    /// </summary>
    private static DateTimeOffset ResolveTimestamp(DateTime? timestamp, DateTimeOffset fallback) =>
        timestamp.HasValue
            ? timestamp.Value.Kind == DateTimeKind.Local
                ? new DateTimeOffset(timestamp.Value.ToUniversalTime(), TimeSpan.Zero)
                : new DateTimeOffset(DateTime.SpecifyKind(timestamp.Value, DateTimeKind.Utc), TimeSpan.Zero)
            : fallback;

    /// <summary>
    /// Acquires a <see cref="YouTubeWorkspaceSessionLease"/> from the explicit provider or DI scope factory.
    /// </summary>
    private async ValueTask<AcquiredSession> AcquireSessionAsync(
        Guid workspaceId,
        CancellationToken cancellationToken)
    {
        if (this._sessionProvider is not null)
        {
            YouTubeWorkspaceSessionLease? directLease = await this._sessionProvider
                .GetSessionAsync(workspaceId, cancellationToken)
                .ConfigureAwait(false);
            return new AcquiredSession(scope: null, directLease);
        }

        if (this._scopeFactory is null)
        {
            return default;
        }

        AsyncServiceScope scope = this._scopeFactory.CreateAsyncScope();
        try
        {
            IYouTubeWorkspaceSessionProvider? provider = scope.ServiceProvider.GetService<IYouTubeWorkspaceSessionProvider>();
            if (provider is null)
            {
                await scope.DisposeAsync().ConfigureAwait(false);
                return default;
            }

            YouTubeWorkspaceSessionLease? lease = await provider
                .GetSessionAsync(workspaceId, cancellationToken)
                .ConfigureAwait(false);

            if (lease is null)
            {
                await scope.DisposeAsync().ConfigureAwait(false);
                return default;
            }

            return new AcquiredSession(scope, lease);
        }
        catch
        {
            await scope.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    /// <summary>
    /// Determines whether <paramref name="entry"/> is still the active owned polling entry for <paramref name="workspaceId"/>.
    /// </summary>
    private bool IsActiveEntry(Guid workspaceId, WorkspaceTrackingEntry entry) =>
        this.ShouldPollWorkspace(workspaceId)
        && this._entries.TryGetValue(workspaceId, out WorkspaceTrackingEntry? current)
        && ReferenceEquals(current, entry);

    /// <summary>
    /// Logs a warning when polling a workspace broadcast fails.
    /// </summary>
    [LoggerMessage(Level = LogLevel.Warning, Message = "YouTube broadcast poll failed for workspace {WorkspaceId}.")]
    private static partial void LogPollFailed(ILogger logger, Guid workspaceId, Exception exception);

    /// <summary>
    /// Logs an unexpected failure while reconciling workspace polling entries after a dynamic lease ownership change.
    /// </summary>
    [LoggerMessage(Level = LogLevel.Warning, Message = "Failed to reconcile YouTube broadcast polling after dynamic lease ownership change.")]
    private static partial void LogRebalanceFailed(ILogger logger, Exception exception);

    #endregion Private Methods

    #region Nested Types

    /// <summary>
    /// Synchronized polling state for a single workspace.
    /// </summary>
    /// <param name="state">Initial broadcast state.</param>
    /// <param name="nextPollAtUtc">Initial scheduled poll timestamp.</param>
    private sealed class WorkspaceTrackingEntry(YouTubeBroadcastState state, DateTimeOffset nextPollAtUtc)
    {
        /// <summary>
        /// Gets the asynchronous mutex guarding state and scheduling updates.
        /// </summary>
        public SemaphoreSlim Gate { get; } = new(1, 1);

        /// <summary>
        /// Gets or sets the current broadcast state snapshot.
        /// </summary>
        public YouTubeBroadcastState State { get; set; } = state;

        /// <summary>
        /// Gets or sets the UTC timestamp when this workspace is next eligible for polling.
        /// </summary>
        public DateTimeOffset NextPollAtUtc { get; set; } = nextPollAtUtc;
    }

    /// <summary>
    /// Holds an acquired <see cref="YouTubeWorkspaceSessionLease"/> and its owning <see cref="AsyncServiceScope"/>, if created.
    /// </summary>
    private readonly struct AcquiredSession(AsyncServiceScope? scope, YouTubeWorkspaceSessionLease? lease) : IAsyncDisposable
    {
        /// <summary>
        /// Optional DI async scope owning the resolved <see cref="IYouTubeWorkspaceSessionProvider"/>.
        /// </summary>
        private readonly AsyncServiceScope? _scope = scope;

        /// <summary>
        /// Gets the acquired <see cref="YouTubeWorkspaceSessionLease"/>, if available.
        /// </summary>
        public YouTubeWorkspaceSessionLease? Lease { get; } = lease;

        /// <inheritdoc/>
        public async ValueTask DisposeAsync()
        {
            if (this.Lease is not null)
            {
                await this.Lease.DisposeAsync().ConfigureAwait(false);
            }

            if (this._scope.HasValue)
            {
                await this._scope.Value.DisposeAsync().ConfigureAwait(false);
            }
        }
    }

    #endregion Nested Types
}
