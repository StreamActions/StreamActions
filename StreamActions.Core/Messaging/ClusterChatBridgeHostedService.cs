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

using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using System.Diagnostics.CodeAnalysis;
using System.Threading.Channels;

namespace StreamActions.Core.Messaging;

/// <summary>
/// Hosted service on processing sink nodes that subscribes to <see cref="ClusterInboundChatMessageEvent"/>
/// notifications from source nodes, verifies shard ownership, reconstructs <see cref="ChatMessage"/> instances,
/// and executes <see cref="IChatMessagePipeline.ProcessChatMessageAsync"/>.
/// </summary>
public sealed partial class ClusterChatBridgeHostedService : IHostedService, IDisposable
{
    /// <summary>
    /// Bounded capacity for the decoupled inbound chat processing queue.
    /// </summary>
    private const int _inboundQueueCapacity = 1024;

    /// <summary>
    /// Event bus delivering inbound chat envelopes from source nodes.
    /// </summary>
    private readonly IEventBus _eventBus;

    /// <summary>
    /// Local chat message pipeline executing moderation, commands, keywords, and triggers.
    /// </summary>
    private readonly IChatMessagePipeline _chatMessagePipeline;

    /// <summary>
    /// Active node topology governing sink role and self-origin filtering.
    /// </summary>
    private readonly INodeTopology _nodeTopology;

    /// <summary>
    /// Deterministic workspace shard router used for defense-in-depth shard ownership validation.
    /// </summary>
    private readonly IWorkspaceShardRouter _shardRouter;

    /// <summary>
    /// Logger for cluster chat bridge diagnostics.
    /// </summary>
    private readonly ILogger<ClusterChatBridgeHostedService> _logger;

    /// <summary>
    /// Active subscription token for <see cref="ClusterInboundChatMessageEvent"/>.
    /// </summary>
    [SuppressMessage("Usage", "CA2213:Disposable fields should be disposed", Justification = "Disposed atomically via Interlocked.Exchange in StopAsync and Dispose.")]
    private IDisposable? _subscription;

    /// <summary>
    /// Bounded channel decoupling <see cref="IEventBus"/> delivery from asynchronous chat pipeline execution.
    /// </summary>
    private Channel<ClusterInboundChatMessageEvent>? _inboundChannel;

    /// <summary>
    /// Cancellation source governing the background inbound chat worker loop.
    /// </summary>
    [SuppressMessage("Usage", "CA2213:Disposable fields should be disposed", Justification = "Disposed atomically via Interlocked.Exchange in StopAsync and Dispose.")]
    private CancellationTokenSource? _workerCts;

    /// <summary>
    /// Running background task draining <see cref="_inboundChannel"/> into <see cref="_chatMessagePipeline"/>.
    /// </summary>
    private Task? _workerTask;

    /// <summary>
    /// Tracks whether this instance has been disposed.
    /// </summary>
    private int _disposed;

    /// <summary>
    /// Initializes a new instance of the <see cref="ClusterChatBridgeHostedService"/> class.
    /// </summary>
    /// <param name="eventBus">The event bus delivering cluster inbound chat events.</param>
    /// <param name="chatMessagePipeline">The local chat message pipeline.</param>
    /// <param name="nodeTopology">The active node topology.</param>
    /// <param name="shardRouter">The workspace shard router.</param>
    /// <param name="logger">Optional logger instance.</param>
    public ClusterChatBridgeHostedService(
        IEventBus eventBus,
        IChatMessagePipeline chatMessagePipeline,
        INodeTopology nodeTopology,
        IWorkspaceShardRouter shardRouter,
        ILogger<ClusterChatBridgeHostedService>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(eventBus);
        ArgumentNullException.ThrowIfNull(chatMessagePipeline);
        ArgumentNullException.ThrowIfNull(nodeTopology);
        ArgumentNullException.ThrowIfNull(shardRouter);

        this._eventBus = eventBus;
        this._chatMessagePipeline = chatMessagePipeline;
        this._nodeTopology = nodeTopology;
        this._shardRouter = shardRouter;
        this._logger = logger ?? NullLogger<ClusterChatBridgeHostedService>.Instance;
    }

    /// <inheritdoc/>
    public Task StartAsync(CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref this._disposed) != 0, this);
        cancellationToken.ThrowIfCancellationRequested();

        if (this._nodeTopology.RunsProcessingSinks && this._subscription is null)
        {
            Channel<ClusterInboundChatMessageEvent> channel = Channel.CreateBounded<ClusterInboundChatMessageEvent>(
                new BoundedChannelOptions(_inboundQueueCapacity)
                {
                    FullMode = BoundedChannelFullMode.Wait,
                    SingleReader = true,
                    SingleWriter = false,
                    AllowSynchronousContinuations = false,
                });
            CancellationTokenSource workerCts = new();

            this._inboundChannel = channel;
            this._workerCts = workerCts;
            this._workerTask = Task.Run(
                () => this.ProcessInboundQueueAsync(channel.Reader, workerCts.Token),
                CancellationToken.None);
            this._subscription = this._eventBus.Subscribe<ClusterInboundChatMessageEvent>(this.OnInboundChatMessageAsync);
        }

        return Task.CompletedTask;
    }

    /// <inheritdoc/>
    public async Task StopAsync(CancellationToken cancellationToken)
    {
        Interlocked.Exchange(ref this._subscription, null)?.Dispose();
        _ = Interlocked.Exchange(ref this._inboundChannel, null)?.Writer.TryComplete();

        CancellationTokenSource? workerCts = Interlocked.Exchange(ref this._workerCts, null);
        Task? workerTask = Interlocked.Exchange(ref this._workerTask, null);

        if (workerCts is not null)
        {
            try
            {
                await workerCts.CancelAsync().ConfigureAwait(false);
                if (workerTask is not null)
                {
                    try
                    {
                        await workerTask.WaitAsync(cancellationToken).ConfigureAwait(false);
                    }
                    catch (OperationCanceledException)
                    {
                        // Expected during graceful host shutdown.
                    }
                }
            }
            finally
            {
                workerCts.Dispose();
            }
        }
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        if (Interlocked.Exchange(ref this._disposed, 1) != 0)
        {
            return;
        }

        Interlocked.Exchange(ref this._subscription, null)?.Dispose();
        _ = Interlocked.Exchange(ref this._inboundChannel, null)?.Writer.TryComplete();
        _ = Interlocked.Exchange(ref this._workerTask, null);

        CancellationTokenSource? cts = Interlocked.Exchange(ref this._workerCts, null);
        if (cts is not null)
        {
            try
            {
                cts.Cancel();
            }
            catch (ObjectDisposedException)
            {
                // Already stopped and disposed by StopAsync.
            }
            finally
            {
                cts.Dispose();
            }
        }
    }

    /// <summary>
    /// Validates shard ownership and enqueues a forwarded <see cref="ClusterInboundChatMessageEvent"/> onto
    /// the background processing queue without blocking the <see cref="IEventBus"/> dispatch loop.
    /// </summary>
    /// <param name="evt">The forwarded cluster inbound chat message event.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> completing once the event is queued.</returns>
    private ValueTask OnInboundChatMessageAsync(
        ClusterInboundChatMessageEvent evt,
        CancellationToken cancellationToken)
    {
        if (Volatile.Read(ref this._disposed) != 0
            || evt is null
            || string.Equals(evt.OriginInstanceId, this._nodeTopology.InstanceId, StringComparison.Ordinal)
            || !this._shardRouter.IsWorkspaceOwnedByCurrentNode(evt.WorkspaceId))
        {
            return ValueTask.CompletedTask;
        }

        Channel<ClusterInboundChatMessageEvent>? channel = Volatile.Read(ref this._inboundChannel);
        return channel is null || channel.Writer.TryWrite(evt)
            ? ValueTask.CompletedTask
            : WriteQueuedEventAsync(channel.Writer, evt, cancellationToken);
    }

    /// <summary>
    /// Writes <paramref name="evt"/> to <paramref name="writer"/> asynchronously when the bounded queue is full,
    /// ignoring <see cref="ChannelClosedException"/> during host shutdown.
    /// </summary>
    /// <param name="writer">The target channel writer.</param>
    /// <param name="evt">The event to enqueue.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous write.</returns>
    private static async ValueTask WriteQueuedEventAsync(
        ChannelWriter<ClusterInboundChatMessageEvent> writer,
        ClusterInboundChatMessageEvent evt,
        CancellationToken cancellationToken)
    {
        try
        {
            await writer.WriteAsync(evt, cancellationToken).ConfigureAwait(false);
        }
        catch (ChannelClosedException)
        {
            // Normal shutdown while draining.
        }
    }

    /// <summary>
    /// Continuously reads queued <see cref="ClusterInboundChatMessageEvent"/> payloads and executes
    /// <see cref="IChatMessagePipeline.ProcessChatMessageAsync"/> on the owning sink node.
    /// </summary>
    /// <param name="reader">The inbound channel reader.</param>
    /// <param name="stoppingToken">A token canceled when the hosted service stops.</param>
    /// <returns>A <see cref="Task"/> representing the background processing loop.</returns>
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Remote chat bridge failures must be isolated and logged without terminating the background worker loop.")]
    private async Task ProcessInboundQueueAsync(
        ChannelReader<ClusterInboundChatMessageEvent> reader,
        CancellationToken stoppingToken)
    {
        try
        {
            await foreach (ClusterInboundChatMessageEvent evt in reader.ReadAllAsync(stoppingToken).ConfigureAwait(false))
            {
                if (Volatile.Read(ref this._disposed) != 0)
                {
                    break;
                }

                PlatformUserDesignations designations = ParseSenderRoles(evt.SenderRoles);
                ChatUser sender = new(
                    evt.PlatformId,
                    evt.SenderUserId,
                    evt.SenderUsername,
                    evt.SenderDisplayName,
                    designations);
                ChatChannel channel = new(
                    evt.WorkspaceId,
                    evt.PlatformId,
                    evt.ChannelId,
                    evt.ChannelName);
                ChatMessage message = new(
                    evt.WorkspaceId,
                    evt.PlatformId,
                    evt.MessageId,
                    sender,
                    channel,
                    evt.RawText,
                    evt.ReceivedAtUtc,
                    evt.ReplyToMessageId,
                    evt.IsAction,
                    evt.Metadata)
                {
                    IsFirstMessage = evt.IsFirstMessage,
                };

                try
                {
                    _ = await this._chatMessagePipeline
                        .ProcessChatMessageAsync(message, cancellationToken: stoppingToken)
                        .ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    break;
                }
                catch (Exception ex)
                {
                    LogInboundChatProcessingFailed(this._logger, evt.WorkspaceId, evt.MessageId, evt.OriginInstanceId, ex);
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Expected during graceful host shutdown.
        }
    }

    /// <summary>
    /// Parses serialized role strings back into <see cref="PlatformUserDesignations"/> flags.
    /// </summary>
    /// <param name="senderRoles">The serialized role names.</param>
    /// <returns>The combined <see cref="PlatformUserDesignations"/> bitmask.</returns>
    private static PlatformUserDesignations ParseSenderRoles(IReadOnlyList<string>? senderRoles)
    {
        if (senderRoles is null || senderRoles.Count == 0)
        {
            return PlatformUserDesignations.None;
        }

        PlatformUserDesignations result = PlatformUserDesignations.None;
        foreach (string role in senderRoles)
        {
            if (Enum.TryParse(role, ignoreCase: true, out PlatformUserDesignations parsed))
            {
                result |= parsed;
            }
        }

        return result;
    }

    /// <summary>
    /// Logs an unexpected failure while processing a cluster-forwarded chat message on a sink node.
    /// </summary>
    /// <param name="logger">The logger instance.</param>
    /// <param name="workspaceId">The target workspace identifier.</param>
    /// <param name="messageId">The chat message identifier.</param>
    /// <param name="originInstanceId">The originating source node instance identifier.</param>
    /// <param name="exception">The exception encountered during processing.</param>
    [LoggerMessage(Level = LogLevel.Warning, Message = "Failed to process cluster-forwarded chat message {MessageId} for workspace {WorkspaceId} from {OriginInstanceId}.")]
    private static partial void LogInboundChatProcessingFailed(
        ILogger logger,
        Guid workspaceId,
        string messageId,
        string originInstanceId,
        Exception exception);
}
