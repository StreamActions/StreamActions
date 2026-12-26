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

using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using StreamActions.Core.Configuration;
using StreamActions.Core.Events;
using StreamActions.Core.Messaging;
using StreamActions.Core.Moderation;
using StreamActions.Core.Plugins;
using System.Collections.Concurrent;
using Xunit;

namespace StreamActions.Core.Tests.Messaging;

/// <summary>
/// Unit and regression tests for <see cref="ClusterChatBridgeHostedService"/> verifying
/// non-blocking event bus ingestion and shard-filtered background chat pipeline processing.
/// </summary>
public sealed class ClusterChatBridgeHostedServiceTests
{
    #region StartAsync

    /// <summary>
    /// Verifies that a slow or blocked <see cref="IChatMessagePipeline.ProcessChatMessageAsync"/>
    /// call inside <see cref="ClusterChatBridgeHostedService"/> never head-of-line blocks sibling
    /// <see cref="IEventBus"/> subscribers on the <see cref="ClusterInboundChatMessageEvent"/> topic.
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous test.</returns>
    [Fact]
    [Trait("Member", "StartAsync")]
    public async Task StartAsyncWhenChatPipelineBlocksDoesNotHeadOfLineBlockOtherEventBusSubscribers()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using InMemoryEventBus bus = new(NullLogger<InMemoryEventBus>.Instance);
        DefaultNodeTopology topology = new(new NodeBootstrapOptions
        {
            InstanceId = "sink-0",
            Mode = NodeMode.Sink,
            ShardId = 0,
            TotalShards = 1,
        });
        DefaultWorkspaceShardRouter shardRouter = new(topology);

        TaskCompletionSource pipelineEntered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource pipelineRelease = new(TaskCreationOptions.RunContinuationsAsynchronously);
        BlockingChatMessagePipeline pipeline = new(pipelineEntered, pipelineRelease);

        using ClusterChatBridgeHostedService bridge = new(
            bus,
            pipeline,
            topology,
            shardRouter,
            NullLogger<ClusterChatBridgeHostedService>.Instance);

        await bridge.StartAsync(ct);

        // Register multiple sibling subscribers so at least one deterministically follows the bridge
        // regardless of ConcurrentDictionary<Guid, ...> hash bucket iteration order.
        const int siblingCount = 16;
        List<IDisposable> subscriptions = new(siblingCount);
        TaskCompletionSource[] siblingSignals = new TaskCompletionSource[siblingCount];
        for (int i = 0; i < siblingCount; i++)
        {
            TaskCompletionSource signal = new(TaskCreationOptions.RunContinuationsAsynchronously);
            siblingSignals[i] = signal;
            subscriptions.Add(bus.Subscribe<ClusterInboundChatMessageEvent>((evt, token) =>
            {
                _ = signal.TrySetResult();
                return ValueTask.CompletedTask;
            }));
        }

        try
        {
            Guid workspaceId = Guid.NewGuid();
            ClusterInboundChatMessageEvent inbound = new(
                WorkspaceId: workspaceId,
                PlatformId: "twitch",
                MessageId: "msg-hol-1",
                SenderUserId: "user-1",
                SenderUsername: "viewer1",
                SenderDisplayName: "Viewer1",
                SenderRoles: ["Subscriber"],
                ChannelId: "ch-1",
                ChannelName: "broadcaster",
                RawText: "!ping",
                ReceivedAtUtc: DateTimeOffset.UtcNow,
                ReplyToMessageId: null,
                IsAction: false,
                IsFirstMessage: false,
                Metadata: null,
                OriginInstanceId: "source-0");

            await bus.PublishAsync(inbound, ct);

            // Every sibling subscriber must receive the event even while the chat pipeline is still blocked.
            await Task.WhenAll(siblingSignals.Select(static s => s.Task))
                .WaitAsync(TimeSpan.FromSeconds(2), ct);

            await pipelineEntered.Task.WaitAsync(TimeSpan.FromSeconds(2), ct);
            _ = pipelineRelease.TrySetResult();

            await pipeline.CompletedTask.WaitAsync(TimeSpan.FromSeconds(2), ct);
            _ = pipeline.ProcessedMessages.Should().ContainSingle(m =>
                m.WorkspaceId == workspaceId
                && m.MessageId == "msg-hol-1"
                && m.RawText == "!ping");
        }
        finally
        {
            _ = pipelineRelease.TrySetResult();
            foreach (IDisposable sub in subscriptions)
            {
                sub.Dispose();
            }

            await bridge.StopAsync(CancellationToken.None);
        }
    }

    #endregion

    #region Dispose

    /// <summary>
    /// Verifies that calling <see cref="ClusterChatBridgeHostedService.Dispose"/> before
    /// <see cref="ClusterChatBridgeHostedService.StopAsync"/> and invoking both methods repeatedly
    /// is idempotent and never throws <see cref="ObjectDisposedException"/>.
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous test.</returns>
    [Fact]
    [Trait("Member", "Dispose")]
    public async Task DisposeWhenCalledBeforeStopAsyncIsIdempotentAndNeverThrowsObjectDisposedException()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using InMemoryEventBus bus = new(NullLogger<InMemoryEventBus>.Instance);
        DefaultNodeTopology topology = new(new NodeBootstrapOptions
        {
            InstanceId = "sink-0",
            Mode = NodeMode.Sink,
            ShardId = 0,
            TotalShards = 1,
        });
        DefaultWorkspaceShardRouter shardRouter = new(topology);
        TaskCompletionSource entered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        BlockingChatMessagePipeline pipeline = new(entered, release);

        using ClusterChatBridgeHostedService bridge = new(
            bus,
            pipeline,
            topology,
            shardRouter,
            NullLogger<ClusterChatBridgeHostedService>.Instance);

        await bridge.StartAsync(ct);

        Func<Task> act = async () =>
        {
            bridge.Dispose();
            await bridge.StopAsync(ct).ConfigureAwait(false);
            bridge.Dispose();
            await bridge.StopAsync(ct).ConfigureAwait(false);
        };

        _ = await act.Should().NotThrowAsync();
    }

    /// <summary>
    /// Verifies that calling <see cref="ClusterChatBridgeHostedService.Dispose"/> concurrently with
    /// <see cref="ClusterChatBridgeHostedService.StopAsync"/> never throws <see cref="ObjectDisposedException"/>.
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous test.</returns>
    [Fact]
    [Trait("Member", "Dispose")]
    public async Task DisposeWhenCalledConcurrentlyWithStopAsyncNeverThrowsObjectDisposedException()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using InMemoryEventBus bus = new(NullLogger<InMemoryEventBus>.Instance);
        DefaultNodeTopology topology = new(new NodeBootstrapOptions
        {
            InstanceId = "sink-0",
            Mode = NodeMode.Sink,
            ShardId = 0,
            TotalShards = 1,
        });
        DefaultWorkspaceShardRouter shardRouter = new(topology);
        TaskCompletionSource entered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        BlockingChatMessagePipeline pipeline = new(entered, release);

        for (int i = 0; i < 20; i++)
        {
            using ClusterChatBridgeHostedService bridge = new(
                bus,
                pipeline,
                topology,
                shardRouter,
                NullLogger<ClusterChatBridgeHostedService>.Instance);

            await bridge.StartAsync(ct);

            Func<Task> race = async () =>
            {
                using Barrier barrier = new(2);
                Task disposeTask = Task.Run(() =>
                {
                    barrier.SignalAndWait(ct);
                    bridge.Dispose();
                }, ct);
                Task stopTask = Task.Run(async () =>
                {
                    barrier.SignalAndWait(ct);
                    await bridge.StopAsync(ct).ConfigureAwait(false);
                }, ct);

                await Task.WhenAll(disposeTask, stopTask).ConfigureAwait(false);
            };

            _ = await race.Should().NotThrowAsync();
        }
    }

    #endregion

    /// <summary>
    /// Stub <see cref="IChatMessagePipeline"/> that blocks on a gate to test event bus decoupling.
    /// </summary>
    /// <param name="entered">Signal completed when <see cref="ProcessChatMessageAsync"/> begins.</param>
    /// <param name="release">Gate awaited before <see cref="ProcessChatMessageAsync"/> finishes.</param>
    private sealed class BlockingChatMessagePipeline(
        TaskCompletionSource entered,
        TaskCompletionSource release) : IChatMessagePipeline
    {
        /// <summary>
        /// Completion source signaled after a message finishes processing.
        /// </summary>
        private readonly TaskCompletionSource _completed = new(TaskCreationOptions.RunContinuationsAsynchronously);

        /// <summary>
        /// Gets the queue of processed inbound chat messages.
        /// </summary>
        public ConcurrentQueue<IChatMessage> ProcessedMessages { get; } = new();

        /// <summary>
        /// Gets a task that completes once a message has finished processing.
        /// </summary>
        public Task CompletedTask => this._completed.Task;

        /// <inheritdoc/>
        public async ValueTask<ChatMessagePipelineResult> ProcessChatMessageAsync(
            IChatMessage message,
            string? currentGame = null,
            string? currentTitle = null,
            CancellationToken cancellationToken = default)
        {
            _ = entered.TrySetResult();
            await release.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
            this.ProcessedMessages.Enqueue(message);
            _ = this._completed.TrySetResult();
            return new ChatMessagePipelineResult(
                new ModerationResult { IsAllowed = true, RecommendedAction = ModerationActionType.None },
                CommandDispatch: null);
        }
    }
}
