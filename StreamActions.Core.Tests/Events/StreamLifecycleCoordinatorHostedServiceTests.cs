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
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using StreamActions.Core.Commands;
using StreamActions.Core.Events;
using StreamActions.Core.Overlays;
using System.Collections.Concurrent;
using Xunit;

namespace StreamActions.Core.Tests.Events;

/// <summary>
/// Unit tests for <see cref="StreamLifecycleCoordinatorHostedService"/> and Core DI registration.
/// </summary>
public sealed class StreamLifecycleCoordinatorHostedServiceTests
{
    #region StartAsync

    [Fact]
    [Trait("Member", "StartAsync")]
    public async Task StartAsyncSubscribesToChannelPointRedemptionRequestedEventAndFulfillsViaUpdater()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using InMemoryEventBus eventBus = new(NullLogger<InMemoryEventBus>.Instance);
        SignalingUpdater updater = new();
        ChannelPointRedemptionLifecycleService redemptionService = new(updaters: [updater]);
        using GiftSubDebounceAggregator giftSubAggregator = new();
        InMemoryAnnouncementQueueService announcementQueue = new();
        RaidShoutoutService shoutoutService = new();

        using StreamLifecycleCoordinatorHostedService hostedService = new(
            eventBus,
            redemptionService,
            giftSubAggregator,
            announcementQueue,
            shoutoutService);

        await hostedService.StartAsync(ct);
        try
        {
            await eventBus.PublishAsync(
                new ChannelPointRedemptionRequestedEvent(
                    Guid.CreateVersion7(),
                    "twitch",
                    "ch-1",
                    Guid.CreateVersion7().ToString(),
                    Guid.CreateVersion7().ToString(),
                    "Hydrate",
                    100,
                    null,
                    "u-1",
                    "alice",
                    "Alice",
                    null,
                    DateTimeOffset.UtcNow),
                ct);

            bool fulfill = await updater.FulfilledTcs.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);
            _ = fulfill.Should().BeTrue();
        }
        finally
        {
            await hostedService.StopAsync(ct);
        }
    }

    #endregion

    #region SweepOnceAsync

    [Fact]
    [Trait("Member", "SweepOnceAsync")]
    public async Task SweepOnceAsyncWithFakeTimeProviderFlushesGiftSubsProcessesDueAnnouncementsAndDrainsShoutouts()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Guid workspaceId = Guid.CreateVersion7();
        FakeTimeProvider fakeTime = new(new DateTimeOffset(2026, 6, 1, 12, 0, 0, TimeSpan.Zero));
        using InMemoryEventBus eventBus = new(NullLogger<InMemoryEventBus>.Instance);
        ChannelPointRedemptionLifecycleService redemptionService = new(timeProvider: fakeTime);
        ManualFlushGiftSubAggregator giftSubAggregator = new(fakeTime);
        RecordingOverlayDispatcher overlayDispatcher = new();
        RecordingChatDispatcher chatDispatcher = new();
        InMemoryAnnouncementQueueService announcementQueue = new(overlayDispatcher, chatDispatcher, fakeTime);
        StubShoutoutProvider shoutoutProvider = new();
        RaidShoutoutService shoutoutService = new(providers: [shoutoutProvider], timeProvider: fakeTime);

        using StreamLifecycleCoordinatorHostedService hostedService = new(
            eventBus,
            redemptionService,
            giftSubAggregator,
            announcementQueue,
            shoutoutService,
            fakeTime);

        // 1. Buffer a debounced gift sub event (2s window).
        List<GiftSubAnnouncementPayload> flushedGifts = [];
        _ = await giftSubAggregator.SubmitAsync(
            new NormalizedPlatformEvent(
                workspaceId,
                "twitch",
                PlatformEventOrigin.Primary,
                "ch-1",
                "streamer",
                "gs-1",
                "gift_sub",
                ActorUserId: "g-1",
                ActorLogin: "gifter",
                ActorDisplayName: "Gifter",
                TargetDisplayName: "ViewerA"),
            GiftSubAnnouncementMode.Combined,
            TimeSpan.FromSeconds(2),
            announcementCallback: (payload, _) =>
            {
                flushedGifts.Add(payload);
                return ValueTask.CompletedTask;
            },
            cancellationToken: ct);

        // 2. Configure 5s pre-air review and enqueue an announcement item.
        await announcementQueue.ConfigureWorkspacePolicyAsync(
            new AnnouncementQueuePolicy(
                workspaceId,
                PreAirReviewEnabled: true,
                PreAirReviewDelaySeconds: 5,
                PreAirReviewCategories: ["follow"]),
            ct);
        _ = await announcementQueue.EnqueueAsync(
            new AnnouncementEnqueueRequest(
                workspaceId,
                "twitch",
                "ch-1",
                "follow",
                ActorDisplayName: "NewFollower",
                OverlayMessage: "NewFollower followed!"),
            ct);

        // 3. Send one shoutout immediately and queue a second during the 2-minute global cooldown.
        _ = await shoutoutService.ExecuteRaidAutoShoutoutAsync(
            new RaidAutoShoutoutRequest(workspaceId, "twitch", "ch-1", "streamer", "t-1", "raider1", "Raider1"),
            ct);
        _ = await shoutoutService.ExecuteRaidAutoShoutoutAsync(
            new RaidAutoShoutoutRequest(workspaceId, "twitch", "ch-1", "streamer", "t-2", "raider2", "Raider2"),
            ct);

        // Advance 2s: gift sub flushes; pre-air review & shoutout not yet due.
        fakeTime.Advance(TimeSpan.FromSeconds(2));
        StreamLifecycleSweepResult firstSweep = await hostedService.SweepOnceAsync(ct);
        _ = firstSweep.FlushedGiftSubWindows.Should().Be(1);
        _ = firstSweep.ProcessedAnnouncementItems.Should().Be(0);
        _ = firstSweep.DrainedShoutouts.Should().Be(0);
        _ = flushedGifts.Should().ContainSingle();

        // Advance 4s (total 6s): 5s pre-air review item auto-approves and dispatches.
        fakeTime.Advance(TimeSpan.FromSeconds(4));
        StreamLifecycleSweepResult secondSweep = await hostedService.SweepOnceAsync(ct);
        _ = secondSweep.ProcessedAnnouncementItems.Should().Be(1);
        _ = overlayDispatcher.TextAlerts.Should().ContainSingle();

        // Advance 2m: queued shoutout drains.
        fakeTime.Advance(TimeSpan.FromMinutes(2));
        StreamLifecycleSweepResult thirdSweep = await hostedService.SweepOnceAsync(ct);
        _ = thirdSweep.DrainedShoutouts.Should().Be(1);
        _ = shoutoutProvider.SentShoutouts.Should().Equal(("ch-1", "t-1"), ("ch-1", "t-2"));
    }

    #endregion

    #region AddStreamActionsCore

    [Fact]
    [Trait("Member", "AddStreamActionsCore")]
    public void AddStreamActionsCoreRegistersLifecycleShoutoutAndCommandServices()
    {
        ServiceCollection services = new();
        _ = services.AddLogging();
        IConfiguration configuration = new ConfigurationBuilder().Build();
        _ = services.AddStreamActionsCore(configuration);

        using ServiceProvider provider = services.BuildServiceProvider();

        _ = provider.GetRequiredService<IChannelPointRedemptionLifecycleService>().Should().BeOfType<ChannelPointRedemptionLifecycleService>();
        _ = provider.GetRequiredService<IRaidShoutoutService>().Should().BeOfType<RaidShoutoutService>();
        _ = provider.GetServices<IBuiltInCommandHandler>().OfType<ShoutoutCommandHandler>().Should().ContainSingle();
        _ = provider.GetServices<IHostedService>().OfType<StreamLifecycleCoordinatorHostedService>().Should().ContainSingle();
    }

    #endregion

    private sealed class SignalingUpdater : IChannelPointRedemptionUpdater
    {
        public string PlatformId => "twitch";
        public TaskCompletionSource<bool> FulfilledTcs { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public ValueTask<bool> UpdateRedemptionStatusAsync(
            Guid workspaceId,
            string channelId,
            Guid rewardId,
            Guid redemptionId,
            bool fulfill,
            CancellationToken cancellationToken = default)
        {
            _ = this.FulfilledTcs.TrySetResult(fulfill);
            return ValueTask.FromResult(true);
        }
    }

    private sealed class RecordingOverlayDispatcher : IOverlayAlertDispatcher
    {
        public List<string> TextAlerts { get; } = [];

        public ValueTask DispatchAlertAsync(Guid workspaceId, string file, double durationSeconds = 5, double volume = 1, string? css = null, string? message = null, CancellationToken cancellationToken = default) =>
            ValueTask.CompletedTask;

        public ValueTask DispatchAlertTextAsync(Guid workspaceId, string message, double durationSeconds = 5, string? css = null, CancellationToken cancellationToken = default)
        {
            this.TextAlerts.Add(message);
            return ValueTask.CompletedTask;
        }

        public ValueTask DispatchSoundAsync(Guid workspaceId, string hook, double volume = 1, CancellationToken cancellationToken = default) =>
            ValueTask.CompletedTask;
    }

    private sealed class RecordingChatDispatcher : IOutboundChatDispatcher
    {
        public ConcurrentQueue<OutboundChatMessage> Messages { get; } = new();

        public ValueTask EnqueueAsync(OutboundChatMessage message, CancellationToken cancellationToken = default)
        {
            this.Messages.Enqueue(message);
            return ValueTask.CompletedTask;
        }
    }

    private sealed class StubShoutoutProvider : IRaidShoutoutPlatformProvider
    {
        public string PlatformId => "twitch";
        public List<(string FromBroadcasterId, string ToBroadcasterId)> SentShoutouts { get; } = [];

        public ValueTask<ShoutoutSendResult> SendNativeShoutoutAsync(
            Guid workspaceId,
            string fromBroadcasterId,
            string toBroadcasterId,
            CancellationToken cancellationToken = default)
        {
            this.SentShoutouts.Add((fromBroadcasterId, toBroadcasterId));
            return ValueTask.FromResult(new ShoutoutSendResult(Succeeded: true));
        }

        public ValueTask<PlatformClipInfo?> GetRandomRecentClipAsync(Guid workspaceId, string broadcasterId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<PlatformClipInfo?>(null);

        public ValueTask<PlatformChannelSummary?> GetChannelSummaryAsync(Guid workspaceId, string broadcasterLoginOrId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<PlatformChannelSummary?>(null);
    }

    private sealed class ManualFlushGiftSubAggregator(TimeProvider timeProvider) : IGiftSubDebounceAggregator
    {
        private readonly List<(DateTimeOffset ExpiresAtUtc, GiftSubAnnouncementPayload Payload, Func<GiftSubAnnouncementPayload, CancellationToken, ValueTask>? Callback)> _pending = [];

        public ValueTask<GiftSubSubmissionResult> SubmitAsync(
            NormalizedPlatformEvent giftSubEvent,
            GiftSubAnnouncementMode mode,
            TimeSpan? debounceWindow = null,
            Func<NormalizedPlatformEvent, CancellationToken, ValueTask>? ledgerCallback = null,
            Func<GiftSubAnnouncementPayload, CancellationToken, ValueTask>? announcementCallback = null,
            CancellationToken cancellationToken = default)
        {
            DateTimeOffset expiresAt = timeProvider.GetUtcNow() + (debounceWindow ?? TimeSpan.FromSeconds(2));
            GiftSubAnnouncementPayload payload = new(
                giftSubEvent.WorkspaceId,
                giftSubEvent.PlatformId,
                giftSubEvent.ChannelId,
                giftSubEvent.ChannelLogin,
                giftSubEvent.ActorUserId ?? "g-1",
                giftSubEvent.ActorDisplayName ?? "Gifter",
                "1",
                1,
                [giftSubEvent.TargetDisplayName ?? "Viewer"],
                "Gifter gifted 1 Tier 1 sub!",
                expiresAt);
            this._pending.Add((expiresAt, payload, announcementCallback));
            return ValueTask.FromResult(new GiftSubSubmissionResult(LedgerInvoked: true, BufferedForDebounce: true, AnnouncedImmediately: false));
        }

        public async ValueTask<IReadOnlyList<GiftSubAnnouncementPayload>> FlushDueWindowsAsync(
            Func<GiftSubAnnouncementPayload, CancellationToken, ValueTask>? announcementCallback = null,
            CancellationToken cancellationToken = default)
        {
            DateTimeOffset now = timeProvider.GetUtcNow();
            List<GiftSubAnnouncementPayload> flushed = [];
            for (int i = this._pending.Count - 1; i >= 0; i--)
            {
                (DateTimeOffset expiresAt, GiftSubAnnouncementPayload payload, Func<GiftSubAnnouncementPayload, CancellationToken, ValueTask>? cb) = this._pending[i];
                if (now >= expiresAt)
                {
                    this._pending.RemoveAt(i);
                    flushed.Add(payload);
                    Func<GiftSubAnnouncementPayload, CancellationToken, ValueTask>? targetCb = announcementCallback ?? cb;
                    if (targetCb is not null)
                    {
                        await targetCb(payload, cancellationToken).ConfigureAwait(false);
                    }
                }
            }

            return flushed;
        }
    }
}
