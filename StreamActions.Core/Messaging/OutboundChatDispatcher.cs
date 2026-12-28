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
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using StreamActions.Core.Entities.Workspaces;
using StreamActions.Core.Platforms;
using StreamActions.Core.Workspaces;
using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using System.Threading.Channels;

namespace StreamActions.Core.Messaging;

/// <summary>
/// Four-lane priority bounded outbound chat dispatcher with per-channel token-bucket pacing, word-boundary chunking, 30-second deduplication, and simulcast routing.
/// </summary>
public sealed partial class OutboundChatDispatcher : BackgroundService, IOutboundChatDispatcher, IOutboundChatInterceptionEvaluator
{
    /// <summary>
    /// Maximum cached deduplication entries before opportunistic pruning runs.
    /// </summary>
    private const int _dedupPruneThreshold = 1024;

    /// <summary>
    /// IRC CTCP ACTION envelope prefix used by <c>/me</c> chat messages.
    /// </summary>
    private const string _ircActionPrefix = "\u0001ACTION ";

    /// <summary>
    /// IRC CTCP ACTION envelope suffix.
    /// </summary>
    private const string _ircActionSuffix = "\u0001";

    /// <summary>
    /// Bounded channel for <see cref="OutboundChatPriority.ModerationImmediate"/> messages.
    /// </summary>
    private readonly Channel<OutboundChatMessage> _moderationChannel;

    /// <summary>
    /// Bounded channel for <see cref="OutboundChatPriority.CommandReply"/> messages.
    /// </summary>
    private readonly Channel<OutboundChatMessage> _commandReplyChannel;

    /// <summary>
    /// Bounded channel for <see cref="OutboundChatPriority.EventAnnouncement"/> messages.
    /// </summary>
    private readonly Channel<OutboundChatMessage> _eventAnnouncementChannel;

    /// <summary>
    /// Bounded channel for <see cref="OutboundChatPriority.Timer"/> messages.
    /// </summary>
    private readonly Channel<OutboundChatMessage> _timerChannel;

    /// <summary>
    /// Registered chat platform adapters keyed by normalized platform identifier.
    /// </summary>
    private readonly Dictionary<string, IChatPlatform> _platforms;

    /// <summary>
    /// Registered outbound chat interceptors grouped by normalized platform identifier and sorted by ascending <see cref="IOutboundChatInterceptor.Order"/>.
    /// </summary>
    private readonly Dictionary<string, IOutboundChatInterceptor[]> _interceptorsByPlatform;

    /// <summary>
    /// Optional service scope factory for creating per-evaluation scopes passed to interceptors.
    /// </summary>
    private readonly IServiceScopeFactory? _scopeFactory;

    /// <summary>
    /// Provider used to query live stream platform identifiers for simulcast routing.
    /// </summary>
    private readonly IStreamStatusProvider _streamStatusProvider;

    /// <summary>
    /// Optional workspace store used to resolve primary and simulcast peer platform attachments.
    /// </summary>
    private readonly IWorkspaceStore? _workspaceStore;

    /// <summary>
    /// Time provider driving token bucket refill timing and duplicate-window checks.
    /// </summary>
    private readonly TimeProvider _timeProvider;

    /// <summary>
    /// Logger used for dispatcher diagnostics.
    /// </summary>
    private readonly ILogger<OutboundChatDispatcher> _logger;

    /// <summary>
    /// Effective dispatcher configuration options.
    /// </summary>
    private readonly OutboundChatDispatcherOptions _options;

    /// <summary>
    /// Optional active node topology controlling whether outbound messages are forwarded or dispatched locally.
    /// </summary>
    private readonly INodeTopology? _nodeTopology;

    /// <summary>
    /// Optional workspace shard router used on source nodes to filter incoming cluster outbound dispatch events.
    /// </summary>
    private readonly IWorkspaceShardRouter? _shardRouter;

    /// <summary>
    /// Optional event bus used to publish or subscribe to <see cref="ClusterOutboundChatDispatchEvent"/> messages.
    /// </summary>
    private readonly IEventBus? _eventBus;

    /// <summary>
    /// Subscription token for <see cref="ClusterOutboundChatDispatchEvent"/> when running in <see cref="NodeMode.Source"/> mode.
    /// </summary>
    private IDisposable? _clusterDispatchSubscription;

    /// <summary>
    /// Per-(platform, channel) token bucket rate limiters.
    /// </summary>
    private readonly ConcurrentDictionary<ChannelKey, ChannelTokenBucket> _rateLimiters = new();

    /// <summary>
    /// Tracks the last sent UTC timestamp per (platform, channel, message chunk) for duplicate-message suppression.
    /// </summary>
    private readonly ConcurrentDictionary<DuplicateMessageKey, DateTimeOffset> _recentMessages = new();

    /// <summary>
    /// Lock synchronizing duplicate-window checks and updates.
    /// </summary>
    private readonly Lock _dedupLock = new();

    /// <summary>
    /// Total count of messages dropped due to saturation in <see cref="OutboundChatPriority.EventAnnouncement"/> or <see cref="OutboundChatPriority.Timer"/> lanes.
    /// </summary>
    private long _droppedMessageCount;

    /// <summary>
    /// Disposal state flag (<c>0</c> when active, <c>1</c> when disposed).
    /// </summary>
    private int _disposed;

    /// <summary>
    /// Initializes a new instance of the <see cref="OutboundChatDispatcher"/> class.
    /// </summary>
    /// <param name="platforms">The registered chat platform adapters.</param>
    /// <param name="streamStatusProvider">The live stream status provider.</param>
    /// <param name="timeProvider">The <see cref="TimeProvider"/> used for rate limiting and deduplication.</param>
    /// <param name="logger">The logger instance.</param>
    /// <param name="workspaceStore">Optional workspace store for resolving primary and simulcast peer channels.</param>
    /// <param name="options">Optional dispatcher configuration options.</param>
    /// <param name="interceptors">Optional outbound chat interceptors evaluated before chunking and delivery.</param>
    /// <param name="scopeFactory">Optional DI scope factory for scoped interceptor dependencies.</param>
    /// <param name="nodeTopology">Optional node topology for cluster mode routing.</param>
    /// <param name="shardRouter">Optional workspace shard router for source-shard ownership checks.</param>
    /// <param name="eventBus">Optional event bus for cluster outbound chat dispatch forwarding.</param>
    public OutboundChatDispatcher(
        IEnumerable<IChatPlatform> platforms,
        IStreamStatusProvider streamStatusProvider,
        TimeProvider timeProvider,
        ILogger<OutboundChatDispatcher> logger,
        IWorkspaceStore? workspaceStore = null,
        IOptions<OutboundChatDispatcherOptions>? options = null,
        IEnumerable<IOutboundChatInterceptor>? interceptors = null,
        IServiceScopeFactory? scopeFactory = null,
        INodeTopology? nodeTopology = null,
        IWorkspaceShardRouter? shardRouter = null,
        IEventBus? eventBus = null)
    {
        ArgumentNullException.ThrowIfNull(platforms);
        ArgumentNullException.ThrowIfNull(streamStatusProvider);
        ArgumentNullException.ThrowIfNull(timeProvider);
        ArgumentNullException.ThrowIfNull(logger);

        this._streamStatusProvider = streamStatusProvider;
        this._timeProvider = timeProvider;
        this._logger = logger;
        this._workspaceStore = workspaceStore;
        this._scopeFactory = scopeFactory;
        this._nodeTopology = nodeTopology;
        this._shardRouter = shardRouter;
        this._eventBus = eventBus;
        this._options = options?.Value ?? new OutboundChatDispatcherOptions();

        ArgumentOutOfRangeException.ThrowIfLessThan(this._options.ModerationLaneCapacity, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(this._options.CommandReplyLaneCapacity, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(this._options.EventAnnouncementLaneCapacity, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(this._options.TimerLaneCapacity, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(this._options.MaxMessageChunks, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(this._options.ModeratorOrVipMessagesPerWindow, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(this._options.RegularMessagesPerWindow, 1);

        if (this._options.RateLimitWindow <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(options), this._options.RateLimitWindow, "RateLimitWindow must be positive.");
        }

        if (this._options.DuplicateWindow < TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(options), this._options.DuplicateWindow, "DuplicateWindow cannot be negative.");
        }

        this._platforms = new Dictionary<string, IChatPlatform>(StringComparer.OrdinalIgnoreCase);
        foreach (IChatPlatform platform in platforms)
        {
            this._platforms[platform.PlatformId] = platform;
        }

        this._interceptorsByPlatform = interceptors is null
            ? new Dictionary<string, IOutboundChatInterceptor[]>(StringComparer.OrdinalIgnoreCase)
            : interceptors
                .Where(static i => i is not null && !string.IsNullOrWhiteSpace(i.PlatformId))
                .GroupBy(static i => i.PlatformId.Trim(), StringComparer.OrdinalIgnoreCase)
                .ToDictionary(
                    static g => g.Key,
                    static g => g.OrderBy(static i => i.Order).ToArray(),
                    StringComparer.OrdinalIgnoreCase);

        this._moderationChannel = Channel.CreateBounded<OutboundChatMessage>(new BoundedChannelOptions(this._options.ModerationLaneCapacity)
        {
            FullMode = BoundedChannelFullMode.Wait,
            SingleReader = true,
            SingleWriter = false,
            AllowSynchronousContinuations = false,
        });

        this._commandReplyChannel = Channel.CreateBounded<OutboundChatMessage>(new BoundedChannelOptions(this._options.CommandReplyLaneCapacity)
        {
            FullMode = BoundedChannelFullMode.Wait,
            SingleReader = true,
            SingleWriter = false,
            AllowSynchronousContinuations = false,
        });

        this._eventAnnouncementChannel = Channel.CreateBounded<OutboundChatMessage>(
            new BoundedChannelOptions(this._options.EventAnnouncementLaneCapacity)
            {
                FullMode = BoundedChannelFullMode.DropOldest,
                SingleReader = true,
                SingleWriter = false,
                AllowSynchronousContinuations = false,
            },
            dropped => this.OnChannelItemDropped(OutboundChatPriority.EventAnnouncement, dropped));

        this._timerChannel = Channel.CreateBounded<OutboundChatMessage>(
            new BoundedChannelOptions(this._options.TimerLaneCapacity)
            {
                FullMode = BoundedChannelFullMode.DropOldest,
                SingleReader = true,
                SingleWriter = false,
                AllowSynchronousContinuations = false,
            },
            dropped => this.OnChannelItemDropped(OutboundChatPriority.Timer, dropped));
    }

    /// <summary>
    /// Gets the total number of messages dropped due to channel saturation in droppable priority lanes.
    /// </summary>
    public long DroppedMessageCount => Interlocked.Read(ref this._droppedMessageCount);

    /// <inheritdoc/>
    public ValueTask EnqueueAsync(OutboundChatMessage message, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(message);
        ObjectDisposedException.ThrowIf(Volatile.Read(ref this._disposed) != 0, this);

        if (this._nodeTopology?.Mode is NodeMode.Sink or NodeMode.Web && this._eventBus is not null)
        {
            return this._eventBus.PublishAsync(
                new ClusterOutboundChatDispatchEvent(message, this._nodeTopology.InstanceId),
                cancellationToken);
        }

        Channel<OutboundChatMessage> targetChannel = this.GetChannelForPriority(message.Priority);
        return targetChannel.Writer.WriteAsync(message, cancellationToken);
    }

    /// <inheritdoc/>
    public override Task StartAsync(CancellationToken cancellationToken)
    {
        if (this._nodeTopology?.Mode == NodeMode.Source
            && this._eventBus is not null
            && this._clusterDispatchSubscription is null)
        {
            this._clusterDispatchSubscription = this._eventBus.Subscribe<ClusterOutboundChatDispatchEvent>(
                this.OnClusterOutboundChatDispatchAsync);
        }

        return base.StartAsync(cancellationToken);
    }

    /// <inheritdoc/>
    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        Interlocked.Exchange(ref this._clusterDispatchSubscription, null)?.Dispose();
        await base.StopAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc/>
    public async ValueTask<IReadOnlyList<DryRunOutboundInterceptionPreview>> EvaluateAsync(
        OutboundChatMessage message,
        bool isDryRun = true,
        IServiceProvider? services = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(message);

        if (string.IsNullOrWhiteSpace(message.Message) || message.IsWhisper)
        {
            return [];
        }

        (IReadOnlyList<RouteTarget> targets, bool isSimulcasting, bool isSinglePlatformTarget) =
            await this.ResolveTargetsAndSimulcastAsync(message, cancellationToken).ConfigureAwait(false);

        if (targets.Count == 0)
        {
            return [];
        }

        AsyncServiceScope? ownedScope = services is null && this._interceptorsByPlatform.Count > 0
            ? this._scopeFactory?.CreateAsyncScope()
            : null;

        try
        {
            IServiceProvider? effectiveServices = services ?? ownedScope?.ServiceProvider;
            List<DryRunOutboundInterceptionPreview> previews = new(targets.Count);

            foreach (RouteTarget target in targets)
            {
                DryRunOutboundInterceptionPreview preview = await this.EvaluateTargetInterceptorsAsync(
                    message,
                    target,
                    isSimulcasting,
                    isSinglePlatformTarget,
                    isDryRun,
                    effectiveServices,
                    cancellationToken).ConfigureAwait(false);

                previews.Add(preview);
            }

            return previews.AsReadOnly();
        }
        finally
        {
            if (ownedScope.HasValue)
            {
                await ownedScope.Value.DisposeAsync().ConfigureAwait(false);
            }
        }
    }

    /// <summary>
    /// Splits <paramref name="message"/> for a platform with <paramref name="maxLength"/>, preserving IRC ACTION envelopes (<c>\u0001ACTION ...\u0001</c>) across chunks.
    /// </summary>
    /// <param name="message">The outbound message text.</param>
    /// <param name="maxLength">The maximum character length per chunk.</param>
    /// <param name="maxChunks">The maximum number of chunks to produce.</param>
    /// <returns>An ordered read-only list of message chunks.</returns>
    internal static IReadOnlyList<string> SplitMessageForPlatform(string message, int maxLength, int maxChunks)
    {
        if (string.IsNullOrWhiteSpace(message))
        {
            return [];
        }

        int effectiveMaxLength = Math.Max(maxLength, 1);
        if (message.Length > effectiveMaxLength
            && message.StartsWith(_ircActionPrefix, StringComparison.Ordinal)
            && message.EndsWith(_ircActionSuffix, StringComparison.Ordinal)
            && message.Length > _ircActionPrefix.Length + _ircActionSuffix.Length)
        {
            string innerText = message[_ircActionPrefix.Length..^_ircActionSuffix.Length];
            int innerMaxLength = Math.Max(effectiveMaxLength - (_ircActionPrefix.Length + _ircActionSuffix.Length), 1);
            IReadOnlyList<string> innerChunks = SplitIntoChunks(innerText, innerMaxLength, maxChunks);
            return [.. innerChunks.Select(static c => string.Concat(_ircActionPrefix, c, _ircActionSuffix))];
        }

        return SplitIntoChunks(message, effectiveMaxLength, maxChunks);
    }

    /// <summary>
    /// Splits <paramref name="message"/> into word-boundary chunks that do not exceed <paramref name="maxLength"/> characters, capped at <paramref name="maxChunks"/>.
    /// </summary>
    /// <param name="message">The outbound message text.</param>
    /// <param name="maxLength">The maximum character length per chunk.</param>
    /// <param name="maxChunks">The maximum number of chunks to produce.</param>
    /// <returns>An ordered read-only list of message chunks.</returns>
    internal static IReadOnlyList<string> SplitIntoChunks(string message, int maxLength, int maxChunks)
    {
        if (string.IsNullOrWhiteSpace(message))
        {
            return [];
        }

        int effectiveMaxLength = Math.Max(maxLength, 1);
        int effectiveMaxChunks = Math.Max(maxChunks, 1);

        ReadOnlySpan<char> remaining = message.AsSpan().Trim();
        if (remaining.Length <= effectiveMaxLength)
        {
            return [remaining.ToString()];
        }

        List<string> chunks = new(effectiveMaxChunks);
        while (!remaining.IsEmpty && chunks.Count < effectiveMaxChunks)
        {
            if (remaining.Length <= effectiveMaxLength)
            {
                chunks.Add(remaining.ToString());
                break;
            }

            int splitIndex = -1;
            for (int i = effectiveMaxLength; i >= 1; i--)
            {
                if (char.IsWhiteSpace(remaining[i]))
                {
                    splitIndex = i;
                    break;
                }
            }

            if (splitIndex > 0)
            {
                string chunk = remaining[..splitIndex].TrimEnd().ToString();
                if (!string.IsNullOrEmpty(chunk))
                {
                    chunks.Add(chunk);
                }

                remaining = remaining[splitIndex..].TrimStart();
            }
            else
            {
                chunks.Add(remaining[..effectiveMaxLength].ToString());
                remaining = remaining[effectiveMaxLength..].TrimStart();
            }
        }

        return chunks.AsReadOnly();
    }

    /// <inheritdoc/>
    public override void Dispose()
    {
        if (Interlocked.Exchange(ref this._disposed, 1) == 0)
        {
            this._clusterDispatchSubscription?.Dispose();
            this._clusterDispatchSubscription = null;
            _ = this._moderationChannel.Writer.TryComplete();
            _ = this._commandReplyChannel.Writer.TryComplete();
            _ = this._eventAnnouncementChannel.Writer.TryComplete();
            _ = this._timerChannel.Writer.TryComplete();
        }

        base.Dispose();
    }

    /// <summary>
    /// Handles <see cref="ClusterOutboundChatDispatchEvent"/> notifications on <see cref="NodeMode.Source"/> nodes,
    /// enqueuing messages whose workspace is owned by the local source shard.
    /// </summary>
    /// <param name="evt">The cluster outbound chat dispatch event.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous enqueue operation.</returns>
    private ValueTask OnClusterOutboundChatDispatchAsync(
        ClusterOutboundChatDispatchEvent evt,
        CancellationToken cancellationToken)
    {
        if (Volatile.Read(ref this._disposed) != 0
            || evt.Message is null
            || (this._shardRouter is not null && !this._shardRouter.IsWorkspaceOwnedByCurrentNode(evt.Message.WorkspaceId)))
        {
            return ValueTask.CompletedTask;
        }

        Channel<OutboundChatMessage> targetChannel = this.GetChannelForPriority(evt.Message.Priority);
        return targetChannel.Writer.WriteAsync(evt.Message, cancellationToken);
    }

    /// <inheritdoc/>
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                if (this.TryReadHighestPriority(out OutboundChatMessage? nextMessage))
                {
                    await this.DispatchMessageAsync(nextMessage, stoppingToken).ConfigureAwait(false);
                    continue;
                }

                bool hasData = await this.WaitForAnyLaneAsync(stoppingToken).ConfigureAwait(false);
                if (!hasData)
                {
                    break;
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Expected during graceful host shutdown.
        }
    }

    /// <summary>
    /// Selects the bounded channel corresponding to <paramref name="priority"/>.
    /// </summary>
    /// <param name="priority">The outbound message priority lane.</param>
    /// <returns>The matching bounded <see cref="Channel{T}"/>.</returns>
    private Channel<OutboundChatMessage> GetChannelForPriority(OutboundChatPriority priority) =>
        priority switch
        {
            OutboundChatPriority.ModerationImmediate => this._moderationChannel,
            OutboundChatPriority.CommandReply => this._commandReplyChannel,
            OutboundChatPriority.EventAnnouncement => this._eventAnnouncementChannel,
            OutboundChatPriority.Timer => this._timerChannel,
            _ => throw new ArgumentOutOfRangeException(nameof(priority), priority, "Unknown outbound chat priority."),
        };

    /// <summary>
    /// Attempts to dequeue the next message from the four priority lanes in strict priority order.
    /// </summary>
    /// <param name="message">When this method returns <see langword="true"/>, contains the dequeued <see cref="OutboundChatMessage"/>.</param>
    /// <returns><see langword="true"/> if a message was available in any lane; otherwise, <see langword="false"/>.</returns>
    private bool TryReadHighestPriority([NotNullWhen(true)] out OutboundChatMessage? message) =>
        this._moderationChannel.Reader.TryRead(out message)
        || this._commandReplyChannel.Reader.TryRead(out message)
        || this._eventAnnouncementChannel.Reader.TryRead(out message)
        || this._timerChannel.Reader.TryRead(out message);

    /// <summary>
    /// Suspends until at least one priority lane becomes readable, canceling unused lane wait registrations immediately.
    /// </summary>
    /// <param name="stoppingToken">The host cancellation token.</param>
    /// <returns><see langword="true"/> if at least one channel may contain data; <see langword="false"/> if all lanes are completed.</returns>
    private async Task<bool> WaitForAnyLaneAsync(CancellationToken stoppingToken)
    {
        using CancellationTokenSource waitCts = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
        CancellationToken waitToken = waitCts.Token;

        Task<bool> moderationWait = this._moderationChannel.Reader.WaitToReadAsync(waitToken).AsTask();
        Task<bool> commandWait = this._commandReplyChannel.Reader.WaitToReadAsync(waitToken).AsTask();
        Task<bool> eventWait = this._eventAnnouncementChannel.Reader.WaitToReadAsync(waitToken).AsTask();
        Task<bool> timerWait = this._timerChannel.Reader.WaitToReadAsync(waitToken).AsTask();

        Task<bool> completed = await Task.WhenAny(moderationWait, commandWait, eventWait, timerWait).ConfigureAwait(false);
        await waitCts.CancelAsync().ConfigureAwait(false);

        if (await completed.ConfigureAwait(false))
        {
            return true;
        }

        // If the completing lane was closed, check whether any remaining lanes are still open.
        return !this._moderationChannel.Reader.Completion.IsCompleted
            || !this._commandReplyChannel.Reader.Completion.IsCompleted
            || !this._eventAnnouncementChannel.Reader.Completion.IsCompleted
            || !this._timerChannel.Reader.Completion.IsCompleted;
    }

    /// <summary>
    /// Resolves target routes and delivers chunks for a single dequeued outbound message.
    /// </summary>
    /// <param name="message">The dequeued outbound message.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous dispatch operation.</returns>
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Platform adapter send failures must be isolated and logged so the background dispatch loop continues serving other channels and lanes.")]
    private async Task DispatchMessageAsync(OutboundChatMessage message, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(message.Message))
        {
            return;
        }

        if (message.IsWhisper)
        {
            await this.DispatchWhisperAsync(message, cancellationToken).ConfigureAwait(false);
            return;
        }

        (IReadOnlyList<RouteTarget> targets, bool isSimulcasting, bool isSinglePlatformTarget) =
            await this.ResolveTargetsAndSimulcastAsync(message, cancellationToken).ConfigureAwait(false);

        if (targets.Count == 0)
        {
            return;
        }

        AsyncServiceScope? ownedScope = this._interceptorsByPlatform.Count > 0
            ? this._scopeFactory?.CreateAsyncScope()
            : null;

        try
        {
            IServiceProvider? effectiveServices = ownedScope?.ServiceProvider;

            foreach (RouteTarget target in targets)
            {
                if (!this._platforms.TryGetValue(target.PlatformId, out IChatPlatform? platform))
                {
                    LogUnknownPlatform(this._logger, target.PlatformId, message.WorkspaceId);
                    continue;
                }

                try
                {
                    DryRunOutboundInterceptionPreview interception = await this.EvaluateTargetInterceptorsAsync(
                        message,
                        target,
                        isSimulcasting,
                        isSinglePlatformTarget,
                        isDryRun: false,
                        effectiveServices,
                        cancellationToken).ConfigureAwait(false);

                    if (interception.Action == OutboundChatInterceptionAction.Cancel)
                    {
                        LogInterceptionCanceled(
                            this._logger,
                            target.PlatformId,
                            target.ChannelId,
                            message.WorkspaceId,
                            interception.InterceptorId ?? string.Empty,
                            interception.Summary ?? string.Empty);
                        continue;
                    }

                    if (interception.Action == OutboundChatInterceptionAction.Reject)
                    {
                        LogInterceptionRejected(
                            this._logger,
                            target.PlatformId,
                            target.ChannelId,
                            message.WorkspaceId,
                            interception.InterceptorId ?? string.Empty,
                            interception.Summary ?? string.Empty);
                        continue;
                    }

                    string effectiveMessage = interception.Action == OutboundChatInterceptionAction.Modify
                        ? interception.ResultingMessage ?? message.Message
                        : message.Message;

                    if (string.IsNullOrWhiteSpace(effectiveMessage))
                    {
                        continue;
                    }

                    bool isModOrVip = await platform
                        .IsBotModeratorOrVipAsync(message.WorkspaceId, target.ChannelId, cancellationToken)
                        .ConfigureAwait(false);

                    int maxChunks = message.MaxChunks ?? this._options.MaxMessageChunks;
                    IReadOnlyList<string> chunks = SplitMessageForPlatform(effectiveMessage, platform.MaxMessageLength, maxChunks);

                    foreach (string chunk in chunks)
                    {
                        if (this.ShouldSuppressDuplicate(
                            target.PlatformId,
                            target.ChannelId,
                            chunk,
                            message.DuplicatePolicy,
                            platform.SupportsDuplicateMessagesAsNonModerator,
                            isModOrVip))
                        {
                            LogDuplicateSuppressed(this._logger, target.PlatformId, target.ChannelId);
                            continue;
                        }

                        int rateLimit = isModOrVip
                            ? this._options.ModeratorOrVipMessagesPerWindow
                            : this._options.RegularMessagesPerWindow;

                        ChannelTokenBucket bucket = this._rateLimiters.GetOrAdd(
                            new ChannelKey(target.PlatformId, target.ChannelId),
                            _ => new ChannelTokenBucket(rateLimit, this._options.RateLimitWindow, this._timeProvider));

                        await bucket.AcquireAsync(rateLimit, cancellationToken).ConfigureAwait(false);

                        string? replyId = string.Equals(target.PlatformId, message.PlatformId, StringComparison.OrdinalIgnoreCase)
                            && string.Equals(target.ChannelId, message.ChannelId, StringComparison.OrdinalIgnoreCase)
                            ? message.ReplyToMessageId
                            : null;

                        DateTimeOffset sentAt = this._timeProvider.GetUtcNow();

                        await platform
                            .SendMessageAsync(message.WorkspaceId, target.ChannelId, chunk, replyId, cancellationToken)
                            .ConfigureAwait(false);

                        this.RecordSentMessage(target.PlatformId, target.ChannelId, chunk, sentAt);
                    }
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    LogDispatchError(this._logger, target.PlatformId, target.ChannelId, message.WorkspaceId, ex);
                }
            }
        }
        finally
        {
            if (ownedScope.HasValue)
            {
                await ownedScope.Value.DisposeAsync().ConfigureAwait(false);
            }
        }
    }

    /// <summary>
    /// Delivers a private whisper message in word-boundary chunks via the origin platform adapter.
    /// </summary>
    /// <param name="message">The outbound whisper message.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous whisper send operation.</returns>
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Platform adapter send failures must be isolated and logged so the background dispatch loop continues serving other messages.")]
    private async Task DispatchWhisperAsync(OutboundChatMessage message, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(message.TargetPlatformUserId))
        {
            return;
        }

        if (!this._platforms.TryGetValue(message.PlatformId, out IChatPlatform? platform))
        {
            LogUnknownPlatform(this._logger, message.PlatformId, message.WorkspaceId);
            return;
        }

        try
        {
            int maxChunks = message.MaxChunks ?? this._options.MaxMessageChunks;
            IReadOnlyList<string> chunks = SplitIntoChunks(message.Message, platform.MaxMessageLength, maxChunks);

            foreach (string chunk in chunks)
            {
                await platform
                    .SendWhisperAsync(message.WorkspaceId, message.TargetPlatformUserId, chunk, cancellationToken)
                    .ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            LogDispatchError(this._logger, message.PlatformId, message.TargetPlatformUserId, message.WorkspaceId, ex);
        }
    }

    /// <summary>
    /// Resolves destination <see cref="RouteTarget"/> entries together with simulcast and single-platform targeting flags.
    /// </summary>
    /// <param name="message">The outbound message.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The resolved targets, whether the workspace is simulcasting, and whether the message targets a single platform.</returns>
    private async ValueTask<(IReadOnlyList<RouteTarget> Targets, bool IsSimulcasting, bool IsSinglePlatformTarget)> ResolveTargetsAndSimulcastAsync(
        OutboundChatMessage message,
        CancellationToken cancellationToken)
    {
        IReadOnlyList<WorkspacePlatform> attachedPlatforms = this._workspaceStore is not null
            ? await this._workspaceStore.GetPlatformsAsync(message.WorkspaceId, cancellationToken).ConfigureAwait(false)
            : [];

        IReadOnlyList<string>? activePlatformIds = null;
        IReadOnlyList<RouteTarget> targets;

        switch (message.TargetScope)
        {
            case OutboundTargetScope.OriginPlatform:
                targets = string.IsNullOrWhiteSpace(message.PlatformId) || string.IsNullOrWhiteSpace(message.ChannelId)
                    ? []
                    : [new RouteTarget(message.PlatformId, message.ChannelId)];
                break;

            case OutboundTargetScope.PrimaryPlatformOnly:
                WorkspacePlatform? primary = attachedPlatforms.FirstOrDefault(static p => p.Role == PlatformRole.Primary);
                targets = primary is not null && !string.IsNullOrWhiteSpace(primary.PlatformId) && !string.IsNullOrWhiteSpace(primary.PlatformChannelId)
                    ? [new RouteTarget(primary.PlatformId, primary.PlatformChannelId)]
                    : string.IsNullOrWhiteSpace(message.PlatformId) || string.IsNullOrWhiteSpace(message.ChannelId)
                        ? []
                        : [new RouteTarget(message.PlatformId, message.ChannelId)];
                break;

            case OutboundTargetScope.SpecificPlatform:
                if (string.IsNullOrWhiteSpace(message.PlatformId))
                {
                    targets = [];
                }
                else
                {
                    WorkspacePlatform? matched = attachedPlatforms.FirstOrDefault(p =>
                        string.Equals(p.PlatformId, message.PlatformId, StringComparison.OrdinalIgnoreCase));

                    if (matched is not null)
                    {
                        string resolvedChannelId = string.IsNullOrWhiteSpace(message.ChannelId)
                            ? matched.PlatformChannelId
                            : message.ChannelId.Trim();
                        targets = string.IsNullOrWhiteSpace(resolvedChannelId)
                            ? []
                            : [new RouteTarget(matched.PlatformId, resolvedChannelId)];
                    }
                    else
                    {
                        targets = string.IsNullOrWhiteSpace(message.ChannelId)
                            ? []
                            : [new RouteTarget(message.PlatformId.Trim(), message.ChannelId.Trim())];
                    }
                }

                break;

            case OutboundTargetScope.AllActiveStreamPlatforms:
                activePlatformIds = await this._streamStatusProvider
                    .GetActiveStreamPlatformIdsAsync(message.WorkspaceId, cancellationToken)
                    .ConfigureAwait(false);

                HashSet<string> activeSet = new(activePlatformIds, StringComparer.OrdinalIgnoreCase);
                List<RouteTarget> resolvedTargets = [];
                HashSet<RouteTarget> seen = [];

                if (this._workspaceStore is not null)
                {
                    foreach (WorkspacePlatform attached in attachedPlatforms)
                    {
                        if (attached.Role is not (PlatformRole.Primary or PlatformRole.SimulcastPeer))
                        {
                            continue;
                        }

                        if (!activeSet.Contains(attached.PlatformId) || string.IsNullOrWhiteSpace(attached.PlatformChannelId))
                        {
                            continue;
                        }

                        RouteTarget target = new(attached.PlatformId, attached.PlatformChannelId);
                        if (seen.Add(target))
                        {
                            resolvedTargets.Add(target);
                        }
                    }
                }
                else if (activeSet.Contains(message.PlatformId) && !string.IsNullOrWhiteSpace(message.ChannelId))
                {
                    resolvedTargets.Add(new RouteTarget(message.PlatformId, message.ChannelId));
                }

                if (resolvedTargets.Count == 0)
                {
                    Workspace? workspace = this._workspaceStore is not null && attachedPlatforms.Count == 0
                        ? await this._workspaceStore.GetByIdAsync(message.WorkspaceId, cancellationToken).ConfigureAwait(false)
                        : null;
                    bool hasStreamingPlatform = WorkspaceStreamingCapabilityHelper.HasStreamingCapablePlatform(
                        attachedPlatforms,
                        workspace,
                        this._platforms);

                    if (!hasStreamingPlatform)
                    {
                        WorkspacePlatform? nonStreamingPrimary = attachedPlatforms.FirstOrDefault(static p =>
                            p.Role == PlatformRole.Primary && !string.IsNullOrWhiteSpace(p.PlatformChannelId));

                        if (nonStreamingPrimary is not null)
                        {
                            resolvedTargets.Add(new RouteTarget(nonStreamingPrimary.PlatformId, nonStreamingPrimary.PlatformChannelId));
                        }
                        else if (this._workspaceStore is null
                            && !string.IsNullOrWhiteSpace(message.PlatformId)
                            && !string.IsNullOrWhiteSpace(message.ChannelId))
                        {
                            resolvedTargets.Add(new RouteTarget(message.PlatformId, message.ChannelId));
                        }
                    }
                }

                targets = resolvedTargets.AsReadOnly();
                break;

            default:
                throw new ArgumentOutOfRangeException(nameof(message), message.TargetScope, "Unknown outbound target scope.");
        }

        bool hasSimulcastPeer = attachedPlatforms.Any(static p => p.Role == PlatformRole.SimulcastPeer);
        bool hasMultipleActiveStreams = false;

        if (targets.Count <= 1 && !hasSimulcastPeer)
        {
            activePlatformIds ??= await this._streamStatusProvider
                .GetActiveStreamPlatformIdsAsync(message.WorkspaceId, cancellationToken)
                .ConfigureAwait(false);

            hasMultipleActiveStreams = activePlatformIds.Distinct(StringComparer.OrdinalIgnoreCase).Count() > 1;
        }

        bool isSimulcasting = targets.Count > 1 || hasSimulcastPeer || hasMultipleActiveStreams;
        bool isSinglePlatformTarget = message.TargetScope != OutboundTargetScope.AllActiveStreamPlatforms && targets.Count == 1;

        return (targets, isSimulcasting, isSinglePlatformTarget);
    }

    /// <summary>
    /// Runs the ordered <see cref="IOutboundChatInterceptor"/> chain matching <paramref name="target"/>.
    /// </summary>
    /// <param name="message">The outbound message.</param>
    /// <param name="target">The resolved destination target.</param>
    /// <param name="isSimulcasting">Whether simulcasting is active.</param>
    /// <param name="isSinglePlatformTarget">Whether the message explicitly targets a single platform.</param>
    /// <param name="isDryRun">Whether evaluation runs in dry-run preview mode.</param>
    /// <param name="services">Optional scoped service provider.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The final <see cref="DryRunOutboundInterceptionPreview"/> for <paramref name="target"/>.</returns>
    private async ValueTask<DryRunOutboundInterceptionPreview> EvaluateTargetInterceptorsAsync(
        OutboundChatMessage message,
        RouteTarget target,
        bool isSimulcasting,
        bool isSinglePlatformTarget,
        bool isDryRun,
        IServiceProvider? services,
        CancellationToken cancellationToken)
    {
        if (!this._interceptorsByPlatform.TryGetValue(target.PlatformId, out IOutboundChatInterceptor[]? interceptors)
            || interceptors.Length == 0)
        {
            return new DryRunOutboundInterceptionPreview(
                target.PlatformId,
                target.ChannelId,
                message.Message,
                OutboundChatInterceptionAction.Allow);
        }

        string currentMessage = message.Message;
        OutboundChatInterceptionAction overallAction = OutboundChatInterceptionAction.Allow;
        string? summary = null;
        string? interceptorId = null;

        foreach (IOutboundChatInterceptor interceptor in interceptors)
        {
            OutboundChatInterceptionContext context = new(
                message.WorkspaceId,
                target.PlatformId,
                target.ChannelId,
                currentMessage,
                message,
                isSimulcasting,
                isSinglePlatformTarget,
                isDryRun,
                services);

            OutboundChatInterceptionResult result = await interceptor
                .InterceptAsync(context, cancellationToken)
                .ConfigureAwait(false);

            switch (result.Action)
            {
                case OutboundChatInterceptionAction.Allow:
                    break;

                case OutboundChatInterceptionAction.Modify:
                    currentMessage = result.ModifiedMessage ?? currentMessage;
                    overallAction = OutboundChatInterceptionAction.Modify;
                    summary = result.Summary ?? summary;
                    interceptorId = result.InterceptorId ?? interceptorId;
                    break;

                case OutboundChatInterceptionAction.Cancel:
                    return new DryRunOutboundInterceptionPreview(
                        target.PlatformId,
                        target.ChannelId,
                        message.Message,
                        OutboundChatInterceptionAction.Cancel,
                        ResultingMessage: null,
                        Summary: result.Summary ?? summary,
                        InterceptorId: result.InterceptorId ?? interceptorId);

                case OutboundChatInterceptionAction.Reject:
                    return new DryRunOutboundInterceptionPreview(
                        target.PlatformId,
                        target.ChannelId,
                        message.Message,
                        OutboundChatInterceptionAction.Reject,
                        ResultingMessage: null,
                        Summary: result.Summary ?? summary,
                        InterceptorId: result.InterceptorId ?? interceptorId);

                default:
                    throw new InvalidOperationException($"Unknown outbound chat interception action '{result.Action}'.");
            }
        }

        return new DryRunOutboundInterceptionPreview(
            target.PlatformId,
            target.ChannelId,
            message.Message,
            overallAction,
            ResultingMessage: overallAction == OutboundChatInterceptionAction.Modify ? currentMessage : null,
            Summary: summary,
            InterceptorId: interceptorId);
    }

    /// <summary>
    /// Determines whether an outbound chunk should be suppressed due to being identical to a message recently sent on the same channel.
    /// </summary>
    /// <param name="platformId">The target platform identifier.</param>
    /// <param name="channelId">The target channel identifier.</param>
    /// <param name="chunk">The outbound chunk text.</param>
    /// <param name="policy">The message's duplicate handling policy.</param>
    /// <param name="platformSupportsDuplicatesAsNonMod">Whether the target platform permits non-moderators to send duplicates.</param>
    /// <param name="isModOrVip">Whether the bot is currently a moderator or VIP in the target channel.</param>
    /// <returns><see langword="true"/> if the chunk should be suppressed; otherwise, <see langword="false"/>.</returns>
    private bool ShouldSuppressDuplicate(
        string platformId,
        string channelId,
        string chunk,
        DuplicateMessagePolicy policy,
        bool platformSupportsDuplicatesAsNonMod,
        bool isModOrVip)
    {
        if (this._options.DuplicateWindow <= TimeSpan.Zero)
        {
            return false;
        }

        if (policy == DuplicateMessagePolicy.Allow)
        {
            return false;
        }

        if (policy == DuplicateMessagePolicy.PlatformDefault && (platformSupportsDuplicatesAsNonMod || isModOrVip))
        {
            return false;
        }

        DateTimeOffset now = this._timeProvider.GetUtcNow();
        DuplicateMessageKey key = new(platformId, channelId, chunk);

        lock (this._dedupLock)
        {
            return this._recentMessages.TryGetValue(key, out DateTimeOffset lastSentAt)
                && (now - lastSentAt) < this._options.DuplicateWindow;
        }
    }

    /// <summary>
    /// Records the send timestamp of a chunk in the duplicate-guard cache and prunes expired entries when above threshold.
    /// </summary>
    /// <param name="platformId">The target platform identifier.</param>
    /// <param name="channelId">The target channel identifier.</param>
    /// <param name="chunk">The sent chunk text.</param>
    /// <param name="sentAt">The UTC timestamp captured immediately before sending the chunk.</param>
    private void RecordSentMessage(string platformId, string channelId, string chunk, DateTimeOffset sentAt)
    {
        if (this._options.DuplicateWindow <= TimeSpan.Zero)
        {
            return;
        }

        DuplicateMessageKey key = new(platformId, channelId, chunk);

        lock (this._dedupLock)
        {
            this._recentMessages[key] = sentAt;

            if (this._recentMessages.Count > _dedupPruneThreshold)
            {
                DateTimeOffset cutoff = sentAt - this._options.DuplicateWindow;
                foreach (KeyValuePair<DuplicateMessageKey, DateTimeOffset> entry in this._recentMessages)
                {
                    if (entry.Value <= cutoff)
                    {
                        _ = this._recentMessages.TryRemove(entry.Key, out _);
                    }
                }
            }
        }
    }

    /// <summary>
    /// Callback invoked by saturated droppable channels when the oldest message is discarded.
    /// </summary>
    /// <param name="priority">The priority lane that dropped the item.</param>
    /// <param name="dropped">The dropped outbound message.</param>
    private void OnChannelItemDropped(OutboundChatPriority priority, OutboundChatMessage dropped)
    {
        _ = Interlocked.Increment(ref this._droppedMessageCount);
        LogMessageDropped(this._logger, priority, dropped.PlatformId, dropped.ChannelId);
    }

    /// <summary>
    /// Logs a warning when a droppable lane drops an item due to saturation.
    /// </summary>
    /// <param name="logger">The logger instance.</param>
    /// <param name="priority">The priority lane.</param>
    /// <param name="platformId">The target platform identifier.</param>
    /// <param name="channelId">The target channel identifier.</param>
    [LoggerMessage(Level = LogLevel.Warning, Message = "Dropped oldest outbound message in priority lane {Priority} for {PlatformId}/{ChannelId} because the channel reached capacity.")]
    private static partial void LogMessageDropped(ILogger logger, OutboundChatPriority priority, string platformId, string channelId);

    /// <summary>
    /// Logs a warning when a target platform identifier has no registered <see cref="IChatPlatform"/> adapter.
    /// </summary>
    /// <param name="logger">The logger instance.</param>
    /// <param name="platformId">The missing platform identifier.</param>
    /// <param name="workspaceId">The workspace identifier.</param>
    [LoggerMessage(Level = LogLevel.Warning, Message = "No registered IChatPlatform adapter found for platform '{PlatformId}' (workspace {WorkspaceId}).")]
    private static partial void LogUnknownPlatform(ILogger logger, string platformId, Guid workspaceId);

    /// <summary>
    /// Logs a debug entry when an identical message is suppressed by the 30-second duplicate guard.
    /// </summary>
    /// <param name="logger">The logger instance.</param>
    /// <param name="platformId">The target platform identifier.</param>
    /// <param name="channelId">The target channel identifier.</param>
    [LoggerMessage(Level = LogLevel.Debug, Message = "Suppressed duplicate outbound message within dedup window for {PlatformId}/{ChannelId}.")]
    private static partial void LogDuplicateSuppressed(ILogger logger, string platformId, string channelId);

    /// <summary>
    /// Logs a debug entry when an interceptor cancels or redirects outbound chat delivery for a target.
    /// </summary>
    /// <param name="logger">The logger instance.</param>
    /// <param name="platformId">The target platform identifier.</param>
    /// <param name="channelId">The target channel identifier.</param>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="interceptorId">The interceptor identifier.</param>
    /// <param name="summary">The cancellation or redirection summary.</param>
    [LoggerMessage(Level = LogLevel.Debug, Message = "Outbound chat delivery to {PlatformId}/{ChannelId} (workspace {WorkspaceId}) canceled by interceptor '{InterceptorId}': {Summary}")]
    private static partial void LogInterceptionCanceled(ILogger logger, string platformId, string channelId, Guid workspaceId, string interceptorId, string summary);

    /// <summary>
    /// Logs a warning when an interceptor rejects an outbound chat message for a target.
    /// </summary>
    /// <param name="logger">The logger instance.</param>
    /// <param name="platformId">The target platform identifier.</param>
    /// <param name="channelId">The target channel identifier.</param>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="interceptorId">The interceptor identifier.</param>
    /// <param name="summary">The rejection reason.</param>
    [LoggerMessage(Level = LogLevel.Warning, Message = "Outbound chat delivery to {PlatformId}/{ChannelId} (workspace {WorkspaceId}) rejected by interceptor '{InterceptorId}': {Summary}")]
    private static partial void LogInterceptionRejected(ILogger logger, string platformId, string channelId, Guid workspaceId, string interceptorId, string summary);

    /// <summary>
    /// Logs an error when dispatching an outbound message to a platform fails.
    /// </summary>
    /// <param name="logger">The logger instance.</param>
    /// <param name="platformId">The target platform identifier.</param>
    /// <param name="channelId">The target channel or user identifier.</param>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="exception">The exception thrown by the platform adapter.</param>
    [LoggerMessage(Level = LogLevel.Error, Message = "Failed to dispatch outbound message to {PlatformId}/{ChannelId} for workspace {WorkspaceId}.")]
    private static partial void LogDispatchError(ILogger logger, string platformId, string channelId, Guid workspaceId, Exception exception);

    /// <summary>
    /// Represents a resolved destination platform and channel pair.
    /// </summary>
    /// <param name="PlatformId">The target platform identifier.</param>
    /// <param name="ChannelId">The target channel identifier.</param>
    private readonly record struct RouteTarget(string PlatformId, string ChannelId) : IEquatable<RouteTarget>
    {
        /// <inheritdoc/>
        public bool Equals(RouteTarget other) =>
            string.Equals(this.PlatformId, other.PlatformId, StringComparison.OrdinalIgnoreCase)
            && string.Equals(this.ChannelId, other.ChannelId, StringComparison.OrdinalIgnoreCase);

        /// <inheritdoc/>
        public override int GetHashCode() =>
            HashCode.Combine(
                StringComparer.OrdinalIgnoreCase.GetHashCode(this.PlatformId),
                StringComparer.OrdinalIgnoreCase.GetHashCode(this.ChannelId));
    }

    /// <summary>
    /// Case-insensitive key identifying a rate-limited platform channel.
    /// </summary>
    /// <param name="PlatformId">The platform identifier.</param>
    /// <param name="ChannelId">The channel identifier.</param>
    private readonly record struct ChannelKey(string PlatformId, string ChannelId) : IEquatable<ChannelKey>
    {
        /// <inheritdoc/>
        public bool Equals(ChannelKey other) =>
            string.Equals(this.PlatformId, other.PlatformId, StringComparison.OrdinalIgnoreCase)
            && string.Equals(this.ChannelId, other.ChannelId, StringComparison.OrdinalIgnoreCase);

        /// <inheritdoc/>
        public override int GetHashCode() =>
            HashCode.Combine(
                StringComparer.OrdinalIgnoreCase.GetHashCode(this.PlatformId),
                StringComparer.OrdinalIgnoreCase.GetHashCode(this.ChannelId));
    }

    /// <summary>
    /// Composite key for duplicate message detection per channel and exact message text.
    /// </summary>
    /// <param name="PlatformId">The platform identifier.</param>
    /// <param name="ChannelId">The channel identifier.</param>
    /// <param name="Message">The sent chunk text.</param>
    private readonly record struct DuplicateMessageKey(string PlatformId, string ChannelId, string Message) : IEquatable<DuplicateMessageKey>
    {
        /// <inheritdoc/>
        public bool Equals(DuplicateMessageKey other) =>
            string.Equals(this.PlatformId, other.PlatformId, StringComparison.OrdinalIgnoreCase)
            && string.Equals(this.ChannelId, other.ChannelId, StringComparison.OrdinalIgnoreCase)
            && string.Equals(this.Message, other.Message, StringComparison.Ordinal);

        /// <inheritdoc/>
        public override int GetHashCode() =>
            HashCode.Combine(
                StringComparer.OrdinalIgnoreCase.GetHashCode(this.PlatformId),
                StringComparer.OrdinalIgnoreCase.GetHashCode(this.ChannelId),
                StringComparer.Ordinal.GetHashCode(this.Message));
    }

    /// <summary>
    /// <see cref="TimeProvider"/>-driven token bucket enforcing per-channel outbound message pacing.
    /// </summary>
    private sealed class ChannelTokenBucket
    {
        /// <summary>
        /// Floating-point tolerance used when checking whether a full token is available after refill.
        /// </summary>
        private const double _tokenEpsilon = 1e-9;

        /// <summary>
        /// Synchronization lock protecting bucket state.
        /// </summary>
        private readonly Lock _lock = new();

        /// <summary>
        /// Time provider supplying monotonic timestamps and async delays.
        /// </summary>
        private readonly TimeProvider _timeProvider;

        /// <summary>
        /// Refill window length in <see cref="TimeSpan.Ticks"/>.
        /// </summary>
        private readonly long _windowTicks;

        /// <summary>
        /// Current maximum bucket capacity (for example, 100 for moderator/VIP or 20 for regular).
        /// </summary>
        private int _capacity;

        /// <summary>
        /// Current available token count.
        /// </summary>
        private double _tokens;

        /// <summary>
        /// Monotonic timestamp from <see cref="TimeProvider.GetTimestamp"/> when tokens were last refilled.
        /// </summary>
        private long _lastRefillTimestamp;

        /// <summary>
        /// Initializes a new instance of the <see cref="ChannelTokenBucket"/> class.
        /// </summary>
        /// <param name="initialCapacity">The initial token bucket capacity.</param>
        /// <param name="window">The refill window duration.</param>
        /// <param name="timeProvider">The <see cref="TimeProvider"/> instance.</param>
        public ChannelTokenBucket(int initialCapacity, TimeSpan window, TimeProvider timeProvider)
        {
            this._capacity = Math.Max(initialCapacity, 1);
            this._tokens = this._capacity;
            this._windowTicks = Math.Max(window.Ticks, 1L);
            this._timeProvider = timeProvider;
            this._lastRefillTimestamp = timeProvider.GetTimestamp();
        }

        /// <summary>
        /// Waits until a token is available under <paramref name="capacity"/> and consumes one token.
        /// </summary>
        /// <param name="capacity">The effective channel capacity for the current send (100 for mod/VIP, 20 for regular).</param>
        /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
        /// <returns>A <see cref="Task"/> that completes once a token has been acquired.</returns>
        public async Task AcquireAsync(int capacity, CancellationToken cancellationToken)
        {
            int effectiveCapacity = Math.Max(capacity, 1);

            while (true)
            {
                cancellationToken.ThrowIfCancellationRequested();

                TimeSpan waitDuration;
                lock (this._lock)
                {
                    this.RefillLocked(effectiveCapacity);

                    if (this._tokens >= (1.0 - _tokenEpsilon))
                    {
                        this._tokens = Math.Max(0.0, this._tokens - 1.0);
                        return;
                    }

                    double deficit = 1.0 - this._tokens;
                    double ticksPerToken = (double)this._windowTicks / this._capacity;
                    long waitTicks = (long)Math.Ceiling(deficit * ticksPerToken);
                    waitDuration = TimeSpan.FromTicks(Math.Max(waitTicks, 1L));
                }

                await Task.Delay(waitDuration, this._timeProvider, cancellationToken).ConfigureAwait(false);
            }
        }

        /// <summary>
        /// Refills tokens based on elapsed time since the previous refill and updates capacity if changed.
        /// </summary>
        /// <param name="capacity">The effective token capacity.</param>
        private void RefillLocked(int capacity)
        {
            long now = this._timeProvider.GetTimestamp();
            TimeSpan elapsed = this._timeProvider.GetElapsedTime(this._lastRefillTimestamp, now);

            if (capacity != this._capacity)
            {
                this._capacity = capacity;
                if (this._tokens > this._capacity)
                {
                    this._tokens = this._capacity;
                }
            }

            if (elapsed > TimeSpan.Zero)
            {
                double added = (double)elapsed.Ticks * this._capacity / this._windowTicks;
                this._tokens = Math.Min(this._capacity, this._tokens + added);
                this._lastRefillTimestamp = now;
            }
        }
    }
}
