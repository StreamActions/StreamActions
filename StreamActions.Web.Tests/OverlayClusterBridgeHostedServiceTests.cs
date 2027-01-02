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

using FluentAssertions;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Logging.Abstractions;
using StreamActions.Core.Configuration;
using StreamActions.Core.Events;
using StreamActions.Core.Plugins;
using StreamActions.Core.Polls;
using StreamActions.Core.Queues;
using StreamActions.Core.Raffles;
using StreamActions.Core.SongRequests;
using StreamActions.Web.Hubs;
using StreamActions.Web.Overlays;
using Xunit;
using XunitTestContext = Xunit.TestContext;

namespace StreamActions.Web.Tests;

/// <summary>
/// Unit and regression tests for <see cref="OverlayClusterBridgeHostedService"/> lifecycle handling.
/// </summary>
public sealed class OverlayClusterBridgeHostedServiceTests
{
    #region Dispose

    /// <summary>
    /// Verifies that calling <see cref="OverlayClusterBridgeHostedService.Dispose"/> before
    /// <see cref="OverlayClusterBridgeHostedService.StopAsync"/> and invoking both methods repeatedly
    /// is idempotent and never throws <see cref="ObjectDisposedException"/>.
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous test.</returns>
    [Fact]
    [Trait("Member", "Dispose")]
    public async Task Dispose_WhenCalledBeforeStopAsync_IsIdempotentAndNeverThrowsObjectDisposedException()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        using InMemoryEventBus bus = new(NullLogger<InMemoryEventBus>.Instance);
        DefaultNodeTopology topology = new(new NodeBootstrapOptions
        {
            InstanceId = "sink-0",
            Mode = NodeMode.Sink,
            ShardId = 0,
            TotalShards = 1,
        });
        DefaultWorkspaceShardRouter shardRouter = new(topology);
        StubOverlayHubContext hubContext = new();
        StubAnnouncementQueueService queueService = new();

        using OverlayClusterBridgeHostedService bridge = new(
            bus,
            hubContext,
            topology,
            queueService,
            shardRouter,
            logger: NullLogger<OverlayClusterBridgeHostedService>.Instance);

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
    /// Verifies that calling <see cref="OverlayClusterBridgeHostedService.Dispose"/> concurrently with
    /// <see cref="OverlayClusterBridgeHostedService.StopAsync"/> never throws <see cref="ObjectDisposedException"/>.
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous test.</returns>
    [Fact]
    [Trait("Member", "Dispose")]
    public async Task Dispose_WhenCalledConcurrentlyWithStopAsync_NeverThrowsObjectDisposedException()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        using InMemoryEventBus bus = new(NullLogger<InMemoryEventBus>.Instance);
        DefaultNodeTopology topology = new(new NodeBootstrapOptions
        {
            InstanceId = "sink-0",
            Mode = NodeMode.Sink,
            ShardId = 0,
            TotalShards = 1,
        });
        DefaultWorkspaceShardRouter shardRouter = new(topology);
        StubOverlayHubContext hubContext = new();
        StubAnnouncementQueueService queueService = new();

        for (int i = 0; i < 20; i++)
        {
            using OverlayClusterBridgeHostedService bridge = new(
                bus,
                hubContext,
                topology,
                queueService,
                shardRouter,
                logger: NullLogger<OverlayClusterBridgeHostedService>.Instance);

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
    /// Minimal <see cref="IHubContext{OverlayHub, IOverlayClient}"/> test double.
    /// </summary>
    private sealed class StubOverlayHubContext : IHubContext<OverlayHub, IOverlayClient>
    {
        /// <summary>
        /// Gets the hub client proxy dispatcher.
        /// </summary>
        public IHubClients<IOverlayClient> Clients { get; } = new StubHubClients();

        /// <summary>
        /// Gets the SignalR group manager.
        /// </summary>
        public IGroupManager Groups { get; } = new StubGroupManager();
    }

    /// <summary>
    /// Minimal <see cref="IHubClients{IOverlayClient}"/> test double.
    /// </summary>
    private sealed class StubHubClients : IHubClients<IOverlayClient>
    {
        /// <summary>
        /// Shared no-op <see cref="IOverlayClient"/> instance.
        /// </summary>
        private static readonly IOverlayClient _client = new StubOverlayClient();

        /// <inheritdoc/>
        public IOverlayClient All => _client;

        /// <inheritdoc/>
        public IOverlayClient AllExcept(IReadOnlyList<string> excludedConnectionIds) => _client;

        /// <inheritdoc/>
        public IOverlayClient Client(string connectionId) => _client;

        /// <inheritdoc/>
        public IOverlayClient Clients(IReadOnlyList<string> connectionIds) => _client;

        /// <inheritdoc/>
        public IOverlayClient Group(string groupName) => _client;

        /// <inheritdoc/>
        public IOverlayClient GroupExcept(string groupName, IReadOnlyList<string> excludedConnectionIds) => _client;

        /// <inheritdoc/>
        public IOverlayClient Groups(IReadOnlyList<string> groupNames) => _client;

        /// <inheritdoc/>
        public IOverlayClient User(string userId) => _client;

        /// <inheritdoc/>
        public IOverlayClient Users(IReadOnlyList<string> userIds) => _client;
    }

    /// <summary>
    /// Minimal no-op <see cref="IOverlayClient"/> test double.
    /// </summary>
    private sealed class StubOverlayClient : IOverlayClient
    {
        /// <inheritdoc/>
        public Task OverlayUpdated(Guid overlayId, int newRevision) => Task.CompletedTask;

        /// <inheritdoc/>
        public Task OnOverlayAlertAsync(OverlayAlertDispatchDto alert) => Task.CompletedTask;

        /// <inheritdoc/>
        public Task OnOverlayAlertTextAsync(OverlayAlertTextDispatchDto alert) => Task.CompletedTask;

        /// <inheritdoc/>
        public Task OnOverlaySoundAsync(OverlaySoundDispatchDto sound) => Task.CompletedTask;

        /// <inheritdoc/>
        public Task OnOverlayControlAsync(OverlayControlEvent controlEvent) => Task.CompletedTask;

        /// <inheritdoc/>
        public Task OnOverlayClipTriggerAsync(OverlayClipTriggerEvent clipTrigger) => Task.CompletedTask;

        /// <inheritdoc/>
        public Task OnWorkspaceLocalizationUpdatedAsync(Guid workspaceId, string botCulture, string direction, string timeZoneId) => Task.CompletedTask;

        /// <inheritdoc/>
        public Task OnCountdownTimerChangedAsync(Guid workspaceId, Guid timerId, string changeType, OverlayCountdownTimerDto? snapshot) => Task.CompletedTask;

        /// <inheritdoc/>
        public Task OnCounterUpdatedAsync(CounterUpdatedEvent counterEvent) => Task.CompletedTask;

        /// <inheritdoc/>
        public Task OnPollUpdatedAsync(PollUpdatedEvent pollEvent) => Task.CompletedTask;

        /// <inheritdoc/>
        public Task OnViewerQueueUpdatedAsync(ViewerQueueUpdatedEvent queueEvent) => Task.CompletedTask;

        /// <inheritdoc/>
        public Task OnRaffleUpdatedAsync(RaffleUpdatedEvent raffleEvent) => Task.CompletedTask;

        /// <inheritdoc/>
        public Task OnSongQueueUpdatedAsync(SongQueueUpdatedEvent songEvent) => Task.CompletedTask;

        /// <inheritdoc/>
        public Task OnEmoteBurstAsync(OverlayEmoteBurstEvent emoteBurst) => Task.CompletedTask;

        /// <inheritdoc/>
        public Task OnCupUpdatedAsync(OverlayCupUpdatedEvent cupUpdated) => Task.CompletedTask;

        /// <inheritdoc/>
        public Task OnGoalBarUpdatedAsync(OverlayGoalBarUpdatedEvent goalEvent) => Task.CompletedTask;
    }

    /// <summary>
    /// Minimal no-op <see cref="IGroupManager"/> test double.
    /// </summary>
    private sealed class StubGroupManager : IGroupManager
    {
        /// <inheritdoc/>
        public Task AddToGroupAsync(string connectionId, string groupName, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;

        /// <inheritdoc/>
        public Task RemoveFromGroupAsync(string connectionId, string groupName, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;
    }

    /// <summary>
    /// Minimal no-op <see cref="IAnnouncementQueueService"/> test double.
    /// </summary>
    private sealed class StubAnnouncementQueueService : IAnnouncementQueueService
    {
        /// <inheritdoc/>
        public ValueTask SetHoldReasonAsync(Guid workspaceId, QueuePauseReason reason, AnnouncementHoldScope scope = AnnouncementHoldScope.All, string? channelName = null, CancellationToken cancellationToken = default) =>
            ValueTask.CompletedTask;

        /// <inheritdoc/>
        public ValueTask ClearHoldReasonAsync(Guid workspaceId, QueuePauseReason reason, AnnouncementHoldScope scope = AnnouncementHoldScope.All, string? channelName = null, CancellationToken cancellationToken = default) =>
            ValueTask.CompletedTask;

        /// <inheritdoc/>
        public ValueTask<QueuePauseReason> GetActiveHoldReasonsAsync(Guid workspaceId, AnnouncementHoldScope scope = AnnouncementHoldScope.All, string? channelName = null, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(QueuePauseReason.None);

        /// <inheritdoc/>
        public ValueTask<int> HandleMidPlaybackHiddenAsync(Guid workspaceId, Guid overlayId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(0);

        /// <inheritdoc/>
        public ValueTask<AnnouncementEnqueueResult> EnqueueAsync(AnnouncementEnqueueRequest request, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<AnnouncementQueueItem>> GetItemsAsync(Guid workspaceId, AnnouncementItemStatus? status = null, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<AnnouncementQueueItem>>([]);

        /// <inheritdoc/>
        public ValueTask ConfigureWorkspacePolicyAsync(AnnouncementQueuePolicy policy, CancellationToken cancellationToken = default) =>
            ValueTask.CompletedTask;

        /// <inheritdoc/>
        public ValueTask<AnnouncementQueuePolicy> GetWorkspacePolicyAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(new AnnouncementQueuePolicy(workspaceId, AutoHoldWhenNoVisibleRenderer: true));

        /// <inheritdoc/>
        public ValueTask NotifyStreamOnlineAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.CompletedTask;

        /// <inheritdoc/>
        public ValueTask NotifyStreamOfflineAsync(Guid workspaceId, int postStreamGracePeriodMinutes = 30, CancellationToken cancellationToken = default) =>
            ValueTask.CompletedTask;

        /// <inheritdoc/>
        public ValueTask<int> ProcessDueItemsAsync(Guid? workspaceId = null, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(0);

        /// <inheritdoc/>
        public ValueTask<bool> ApproveItemAsync(Guid workspaceId, Guid itemId, bool stripViewerMessage = false, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(false);

        /// <inheritdoc/>
        public ValueTask<bool> RejectItemAsync(Guid workspaceId, Guid itemId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(false);

        /// <inheritdoc/>
        public ValueTask<bool> IsTtsMutedAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(false);

        /// <inheritdoc/>
        public ValueTask SetTtsMutedAsync(Guid workspaceId, bool isMuted, CancellationToken cancellationToken = default) =>
            ValueTask.CompletedTask;

        /// <inheritdoc/>
        public ValueTask<bool> SkipCurrentAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(false);

        /// <inheritdoc/>
        public ValueTask<int> ClearQueuedAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(0);

        /// <inheritdoc/>
        public ValueTask<bool> ReorderItemAsync(Guid workspaceId, Guid itemId, int newIndex, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(false);

        /// <inheritdoc/>
        public ValueTask<bool> PlayNextNowAsync(Guid workspaceId, Guid itemId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(false);

        /// <inheritdoc/>
        public ValueTask<bool> ReplayItemAsync(Guid workspaceId, Guid itemId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(false);
    }
}
