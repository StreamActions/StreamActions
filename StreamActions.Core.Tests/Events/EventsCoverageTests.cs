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
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using StreamActions.Core.Actions;
using StreamActions.Core.Entities.Features;
using StreamActions.Core.Events;
using StreamActions.Core.Platforms;
using StreamActions.Core.Templates;
using Xunit;

namespace StreamActions.Core.Tests.Events;

/// <summary>
/// Targeted offline unit tests closing remaining coverage gaps in <c>StreamActions.Core.Events</c>.
/// </summary>
public sealed class EventsCoverageTests
{
    #region GiftSubDebounceAggregator

    /// <summary>
    /// Verifies sliding window timer expiration, async callback error isolation, manual flush, disposal guard,
    /// disabled mode suppression, recipient summary truncation, and actor/metadata fallback helpers.
    /// </summary>
    [Fact]
    [Trait("Member", "FlushDueWindowsAsync")]
    public async Task GiftSubDebounceAggregatorWhenTimerExpiresFlushedOrDisabledCoversBranchesAndIsolatesErrors()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        FakeTimeProvider fakeTime = new(new DateTimeOffset(2026, 12, 19, 12, 0, 0, TimeSpan.Zero));
        Guid workspaceId = Guid.NewGuid();
        TaskCompletionSource<GiftSubAnnouncementPayload> asyncCallbackDone = new(TaskCreationOptions.RunContinuationsAsynchronously);

        using GiftSubDebounceAggregator aggregator = new(
            fakeTime,
            defaultWindow: TimeSpan.FromSeconds(5),
            defaultAnnouncementCallback: async (payload, token) =>
            {
                await Task.Yield();
                _ = asyncCallbackDone.TrySetResult(payload);
                throw new InvalidOperationException("Simulated async callback failure.");
            });

        // Exercise fallback actor/gifter/recipient/tier/count parsing and >5 recipient truncation
        for (int i = 1; i <= 7; i++)
        {
            _ = await aggregator.SubmitAsync(
                new NormalizedPlatformEvent(
                    workspaceId,
                    "twitch",
                    PlatformEventOrigin.Primary,
                    "ch-1",
                    "streamer",
                    $"gs-{i}",
                    "gift_sub",
                    ActorUserId: null,
                    ActorLogin: "gifterlogin",
                    ActorDisplayName: null,
                    TargetUserId: i == 7 ? "rcpt-7" : null,
                    TargetLogin: i == 6 ? "rcpt6" : null,
                    TargetDisplayName: i <= 5 ? $"User{i}" : null,
                    Metadata: new Dictionary<string, string>
                    {
                        ["tier"] = " ",
                        ["total"] = "7",
                    }),
                GiftSubAnnouncementMode.Combined,
                debounceWindow: TimeSpan.Zero,
                cancellationToken: ct);
        }

        // Advance timer to trigger OnWindowTimerElapsed + AwaitCallbackSafelyAsync
        fakeTime.Advance(TimeSpan.FromSeconds(6));
        GiftSubAnnouncementPayload emitted = await asyncCallbackDone.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);
        _ = emitted.AnnouncementMessage.Should().Contain("others");

        // Submit anonymous, disabled, SingleOnly (>1), and zero-recipient windows using a manual clock (no auto-firing timer) and flush due windows directly
        ManualNoTimerClock manualClock = new(fakeTime.GetUtcNow());
        List<GiftSubAnnouncementPayload> manualPayloads = [];
        using GiftSubDebounceAggregator manualAggregator = new(manualClock, defaultWindow: TimeSpan.FromSeconds(2));
        _ = await manualAggregator.SubmitAsync(
            new NormalizedPlatformEvent(workspaceId, "twitch", PlatformEventOrigin.Primary, "ch-1", "streamer", "gs-dis", "gift_sub"),
            GiftSubAnnouncementMode.Disabled,
            debounceWindow: TimeSpan.FromSeconds(2),
            cancellationToken: ct);
        _ = await manualAggregator.SubmitAsync(
            new NormalizedPlatformEvent(
                workspaceId,
                "twitch",
                PlatformEventOrigin.Primary,
                "ch-1",
                "streamer",
                "gs-singleonly",
                "gift_sub",
                ActorUserId: "so-giver",
                Metadata: new Dictionary<string, string> { ["total"] = "3" }),
            GiftSubAnnouncementMode.SingleOnly,
            debounceWindow: TimeSpan.FromSeconds(2),
            cancellationToken: ct);
        _ = await manualAggregator.SubmitAsync(
            new NormalizedPlatformEvent(
                workspaceId,
                "twitch",
                PlatformEventOrigin.Primary,
                "ch-1",
                "streamer",
                "gs-giftcount-zero",
                "gift_sub",
                ActorUserId: "gc-giver",
                Metadata: new Dictionary<string, string> { ["giftCount"] = "0", ["total"] = "0" }),
            GiftSubAnnouncementMode.Combined,
            debounceWindow: TimeSpan.FromSeconds(2),
            cancellationToken: ct);
        _ = await manualAggregator.SubmitAsync(
            new NormalizedPlatformEvent(workspaceId, "twitch", PlatformEventOrigin.Primary, "ch-1", "streamer", "gs-empty", "gift_sub", ActorUserId: "anon-giver"),
            GiftSubAnnouncementMode.Combined,
            debounceWindow: TimeSpan.FromSeconds(2),
            cancellationToken: ct);
        _ = await manualAggregator.SubmitAsync(
            new NormalizedPlatformEvent(
                workspaceId,
                "twitch",
                PlatformEventOrigin.Primary,
                "ch-1",
                "streamer",
                "gs-empty-2",
                "gift_sub",
                ActorUserId: "anon-giver",
                Metadata: new Dictionary<string, string> { ["giftCount"] = "bad", ["total"] = "bad" }),
            GiftSubAnnouncementMode.Combined,
            debounceWindow: TimeSpan.FromSeconds(2),
            cancellationToken: ct);

        manualClock.Advance(TimeSpan.FromSeconds(3));
        IReadOnlyList<GiftSubAnnouncementPayload> flushed = await manualAggregator.FlushDueWindowsAsync(
            (p, token) =>
            {
                manualPayloads.Add(p);
                return ValueTask.CompletedTask;
            },
            ct);
        _ = flushed.Should().HaveCount(2);
        _ = manualPayloads.Should().HaveCount(2);
        manualAggregator.Dispose();
        manualAggregator.Dispose();

        aggregator.Dispose();
        aggregator.Dispose();
    }

    #endregion

    #region ClusterEventSerializer

    /// <summary>
    /// Verifies <see cref="ClusterEventSerializer.TryDeserialize"/>, <see cref="ClusterEventSerializer.PublishToEventBusAsync"/>,
    /// and unknown/null payload branches.
    /// </summary>
    [Fact]
    [Trait("Member", "TryDeserialize")]
    public async Task ClusterEventSerializerWhenEnvelopeIsInvalidOrNullOrValidReturnsExpectedResults()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using InMemoryEventBus bus = new(NullLogger<InMemoryEventBus>.Instance);

        ClusterEventEnvelope unknown = new("not.allowlisted", "{}", "node-1", ClusterRoutingTarget.BroadcastAll, null, DateTimeOffset.UtcNow);
        _ = ClusterEventSerializer.TryDeserialize(unknown, out object? _).Should().BeFalse();
        _ = (await ClusterEventSerializer.PublishToEventBusAsync(bus, unknown, ct)).Should().BeFalse();

        ClusterEventEnvelope nullPayload = new(nameof(PermissionsInvalidatedEvent), "null", "node-1", ClusterRoutingTarget.BroadcastAll, null, DateTimeOffset.UtcNow);
        _ = ClusterEventSerializer.TryDeserialize(nullPayload, out object? _).Should().BeFalse();
        _ = (await ClusterEventSerializer.PublishToEventBusAsync(bus, nullPayload, ct)).Should().BeFalse();

        Action deserializeNull = () => _ = ClusterEventSerializer.Deserialize(nullPayload);
        _ = deserializeNull.Should().Throw<ArgumentException>();

        _ = ClusterEventSerializer.IsAllowedEventType(" ").Should().BeFalse();
        Action badRoutingType = () => _ = ClusterEventSerializer.GetRoutingTarget<string>();
        _ = badRoutingType.Should().Throw<ArgumentException>();

        ClusterEventEnvelope valid = ClusterEventSerializer.Serialize(
            new PermissionsInvalidatedEvent(Guid.NewGuid()),
            "node-1",
            DateTimeOffset.UtcNow);
        _ = ClusterEventSerializer.TryDeserialize(valid, out object? parsed).Should().BeTrue();
        _ = parsed.Should().BeOfType<PermissionsInvalidatedEvent>();
    }

    #endregion

    #region StreamSessionTracker

    /// <summary>
    /// Verifies <see cref="StreamSessionTracker"/> session queries, lurking state helpers,
    /// first-chat recording, active stream platforms, and default provider fallbacks.
    /// </summary>
    [Fact]
    [Trait("Member", "GetSessionState")]
    public async Task StreamSessionTrackerWhenQueryingSessionsLurkersAndFallbackCoversAllBranches()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        FakeTimeProvider fakeTime = new(new DateTimeOffset(2026, 12, 19, 12, 0, 0, TimeSpan.Zero));
        using InMemoryEventBus bus = new(NullLogger<InMemoryEventBus>.Instance);
        DefaultStreamStatusProvider fallback = new();
        Guid workspaceId = Guid.NewGuid();
        fallback.SetPlatformStatus(workspaceId, "youtube", isLive: true, gameCategory: "Fallback Game");
        fallback.SetPlatformStatus(workspaceId, "twitch", isLive: true, gameCategory: "Fallback Game");
        using StreamSessionTracker tracker = new(fakeTime, bus, fallback);

        _ = tracker.GetSessionState(workspaceId).Should().BeNull();
        _ = tracker.GetSessionState(workspaceId, "twitch").Should().BeNull();
        _ = tracker.TryRecordFirstChatOfStream(workspaceId, " ", "u1").Should().BeFalse();
        _ = tracker.IsLurking(workspaceId, " ", "u1").Should().BeFalse();
        _ = tracker.IsLurkingByIdOrUsername(workspaceId, " ", "u1").Should().BeFalse();
        _ = tracker.IsLurkingByIdOrUsername(workspaceId, "twitch", "missing").Should().BeFalse();
        _ = tracker.TryEndLurk(workspaceId, " ", "u1", out TimeSpan _).Should().BeFalse();
        _ = tracker.GetLurkingUserIds(workspaceId).Should().BeEmpty();
        _ = tracker.GetLurkingUserIds(workspaceId, "twitch").Should().BeEmpty();

        _ = (await tracker.GetActiveStreamPlatformIdsAsync(workspaceId, ct)).Should().BeEquivalentTo(["twitch", "youtube"]);
        _ = (await tracker.IsStreamLiveAsync(workspaceId, "twitch", ct)).Should().BeTrue();
        _ = (await tracker.GetCurrentGameCategoryAsync(workspaceId, "twitch", ct)).Should().Be("Fallback Game");

        TaskCompletionSource<bool> offlineProcessed = new(TaskCreationOptions.RunContinuationsAsynchronously);
        using IDisposable obsOffline = bus.Subscribe<NormalizedPlatformEvent>((evt, token) =>
        {
            _ = offlineProcessed.TrySetResult(true);
            return ValueTask.CompletedTask;
        });

        await bus.PublishAsync(
            new NormalizedPlatformEvent(workspaceId, "twitch", PlatformEventOrigin.Primary, "ch-1", "streamer", "m-off", "stream.offline", OccurredAtUtc: fakeTime.GetUtcNow()),
            ct);
        _ = await offlineProcessed.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);

        tracker.SetLurking(workspaceId, "twitch", "u1", "Alice");
        tracker.SetLurking(workspaceId, "kick", "u2", null);
        _ = tracker.IsLurking(workspaceId, "twitch", "u1").Should().BeTrue();
        _ = tracker.IsLurkingByIdOrUsername(workspaceId, "twitch", "u1").Should().BeTrue();
        _ = tracker.IsLurkingByIdOrUsername(workspaceId, "twitch", "@alice").Should().BeTrue();
        _ = tracker.IsLurkingByIdOrUsername(workspaceId, "twitch", "nobody").Should().BeFalse();
        _ = tracker.GetLurkingUserIds(workspaceId).Should().HaveCount(2);
        _ = tracker.GetLurkingUserIds(workspaceId, "twitch").Should().Equal("u1");
        _ = tracker.TryEndLurk(workspaceId, "twitch", "u1", out TimeSpan duration).Should().BeTrue();
        _ = duration.Should().Be(TimeSpan.Zero);

        // Online session takes priority in GetSessionState(workspaceId, null)
        _ = tracker.GetSessionState(workspaceId).Should().NotBeNull();
        tracker.OnStreamOnline(workspaceId, "twitch", "s-1", "Game", "Title");
        _ = (await tracker.GetActiveStreamPlatformIdsAsync(workspaceId, ct)).Should().Equal("twitch");
        _ = tracker.GetSessionState(workspaceId)!.IsOnline.Should().BeTrue();
    }

    #endregion

    #region EventReplayDeduplicationService

    /// <summary>
    /// Verifies <see cref="EventReplayDeduplicationService.PurgeExpiredAsync"/>, blank message ID handling,
    /// store rollback on exception, and hot-cache eviction under capacity pressure.
    /// </summary>
    [Fact]
    [Trait("Member", "PurgeExpiredAsync")]
    public async Task EventReplayDeduplicationServiceWhenExpiredFullOrStoreThrowsCoversPurgeEvictionAndRollback()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        FakeTimeProvider fakeTime = new(new DateTimeOffset(2026, 12, 19, 12, 0, 0, TimeSpan.Zero));
        Guid workspaceId = Guid.NewGuid();

        ThrowingReplayStore throwingStore = new();
        EventReplayDeduplicationService service = new(throwingStore, fakeTime, maxCacheEntries: 2, defaultTtl: TimeSpan.FromSeconds(10));

        _ = (await service.EvaluateAndRecordAsync(workspaceId, "twitch", "  ", "follow", cancellationToken: ct)).IsDuplicate.Should().BeFalse();

        throwingStore.ThrowOnInsert = true;
        Func<Task> failedInsert = () => service.EvaluateAndRecordAsync(workspaceId, "twitch", "m1", "follow", cancellationToken: ct).AsTask();
        _ = await failedInsert.Should().ThrowAsync<InvalidOperationException>();

        // Hot slot was rolled back so retrying succeeds once store recovers.
        throwingStore.ThrowOnInsert = false;
        _ = (await service.EvaluateAndRecordAsync(workspaceId, "twitch", "m1", "follow", cancellationToken: ct)).IsDuplicate.Should().BeFalse();
        _ = (await service.EvaluateAndRecordAsync(workspaceId, "twitch", "m2", "follow", cancellationToken: ct)).IsDuplicate.Should().BeFalse();
        _ = (await service.EvaluateAndRecordAsync(workspaceId, "twitch", "m3", "follow", cancellationToken: ct)).IsDuplicate.Should().BeFalse();

        fakeTime.Advance(TimeSpan.FromSeconds(20));
        _ = (await service.PurgeExpiredAsync(ct)).Should().Be(1);

        EventReplayDeduplicationService noStore = new(store: null, fakeTime, maxCacheEntries: 1, defaultTtl: TimeSpan.Zero);
        _ = (await noStore.EvaluateAndRecordAsync(workspaceId, "twitch", "x1", "follow", cancellationToken: ct)).IsDuplicate.Should().BeFalse();
        fakeTime.Advance(TimeSpan.FromHours(48));
        _ = (await noStore.PurgeExpiredAsync(ct)).Should().Be(0);
    }

    #endregion

    #region ChannelPointRedemptionLifecycleService

    /// <summary>
    /// Verifies permission checks (override and scoped DI), pre-checks, cooldown restore,
    /// invalid GUID handling, and missing updater paths on <see cref="ChannelPointRedemptionLifecycleService"/>.
    /// </summary>
    [Fact]
    [Trait("Member", "ProcessRedemptionAsync")]
    public async Task ChannelPointRedemptionLifecycleServiceWhenPreChecksOrPermissionsFailCancelsAndRestoresCooldown()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        FakeTimeProvider fakeTime = new(new DateTimeOffset(2026, 12, 19, 12, 0, 0, TimeSpan.Zero));
        Guid workspaceId = Guid.NewGuid();
        RecordingUpdater updater = new("twitch");

        ServiceCollection services = new();
        _ = services.AddScoped<IPermissionService>(_ => new DenyPermissionService());
        using ServiceProvider sp = services.BuildServiceProvider();

        ChannelPointRedemptionLifecycleService scopedSvc = new(
            updaters: [updater],
            handlers: null,
            tagRegistry: CoreTagRegistryFactory.CreateDefaultRegistry(),
            streamStatusProvider: new OfflineStatusProvider(),
            scopeFactory: sp.GetRequiredService<IServiceScopeFactory>(),
            timeProvider: fakeTime);

        ChannelPointRedemptionRequestedEvent redemption = new(
            workspaceId,
            "twitch",
            "ch-1",
            Guid.NewGuid().ToString(),
            Guid.NewGuid().ToString(),
            "Reward",
            500,
            null,
            "u1",
            "",
            "Alice",
            "hello",
            fakeTime.GetUtcNow());

        ChannelPointRedemptionLifecycleResult offline = await scopedSvc.ProcessRedemptionAsync(
            redemption,
            new ChannelPointRedemptionProcessingOptions(RequireStreamLive: true),
            ct);
        _ = offline.Fulfilled.Should().BeFalse();

        ChannelPointRedemptionLifecycleResult denied = await scopedSvc.ProcessRedemptionAsync(
            redemption,
            new ChannelPointRedemptionProcessingOptions(RequiredPermissionKey: "perm.test", GlobalCooldownSeconds: 60),
            ct);
        _ = denied.Fulfilled.Should().BeFalse();

        ChannelPointRedemptionLifecycleResult customPrecheck = await scopedSvc.ProcessRedemptionAsync(
            redemption,
            new ChannelPointRedemptionProcessingOptions(PreCheckAsync: (r, token) => ValueTask.FromResult(false)),
            ct);
        _ = customPrecheck.Fulfilled.Should().BeFalse();

        // Non-GUID redemption/reward IDs return PlatformStatusUpdated = false
        ChannelPointRedemptionRequestedEvent badIds = redemption with { RewardId = "not-a-guid", RedemptionId = "bad" };
        ChannelPointRedemptionLifecycleResult badIdOutcome = await scopedSvc.ProcessRedemptionAsync(badIds, options: null, ct);
        _ = badIdOutcome.PlatformStatusUpdated.Should().BeFalse();

        // Missing updater for platform
        ChannelPointRedemptionRequestedEvent otherPlatform = redemption with { PlatformId = "kick" };
        _ = (await scopedSvc.ProcessRedemptionAsync(otherPlatform, options: null, ct)).PlatformStatusUpdated.Should().BeFalse();

        // Override permission service branch + null scopeFactory branch
        ChannelPointRedemptionLifecycleService overrideSvc = new(
            updaters: null,
            handlers: null,
            tagRegistry: null,
            cooldownTracker: null,
            actionFlowRunner: null,
            outboundChatDispatcher: null,
            streamStatusProvider: null,
            safeExternalHttpClient: null,
            keyValueStore: null,
            counterStore: null,
            loyaltyStore: null,
            overlayAlertDispatcher: null,
            eventSettingsStore: null,
            scopeFactory: null,
            permissionService: new DenyPermissionService(),
            timeProvider: fakeTime);
        _ = (await overrideSvc.ProcessRedemptionAsync(
            redemption,
            new ChannelPointRedemptionProcessingOptions(RequiredPermissionKey: "perm.test"),
            ct)).Fulfilled.Should().BeFalse();
    }

    #endregion

    #region PlatformEventCoordinator

    /// <summary>
    /// Verifies redemption event publishing, actor permission evaluation via scope factory,
    /// event category normalization, goal bar publishing, and countdown timer forwarding.
    /// </summary>
    [Fact]
    [Trait("Member", "ProcessEventAsync")]
    public async Task PlatformEventCoordinatorWhenProcessingRedemptionSocialAndMonetaryEventsCoversRemainingPaths()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        FakeTimeProvider fakeTime = new(new DateTimeOffset(2026, 12, 19, 12, 0, 0, TimeSpan.Zero));
        Guid workspaceId = Guid.NewGuid();
        using InMemoryEventBus bus = new(NullLogger<InMemoryEventBus>.Instance);

        TaskCompletionSource<ChannelPointRedemptionRequestedEvent> redemptionPublished = new(TaskCreationOptions.RunContinuationsAsynchronously);
        using IDisposable redemptionSub = bus.Subscribe<ChannelPointRedemptionRequestedEvent>((evt, token) =>
        {
            _ = redemptionPublished.TrySetResult(evt);
            return ValueTask.CompletedTask;
        });

        ServiceCollection services = new();
        _ = services.AddScoped<IPermissionService>(_ => new AllowAllEventsPermissionService());
        using ServiceProvider sp = services.BuildServiceProvider();

        RecordingTriggerDispatcher triggerDispatcher = new();
        using GiftSubDebounceAggregator aggregator = new(fakeTime);
        PlatformEventCoordinator coordinator = new(
            new EventReplayDeduplicationService(store: null, fakeTime),
            new NoOpAnnouncementQueue(),
            aggregator,
            moderationService: null,
            burstShieldService: null,
            triggerDispatcher: triggerDispatcher,
            eventBus: bus,
            eventSettingsStore: new FixedSettingsStore(new WorkspaceEventSettings { WorkspaceId = workspaceId, GiftSubAnnouncementMode = GiftSubAnnouncementMode.Individual }),
            instanceSettingsService: null,
            permissionService: null,
            scopeFactory: sp.GetRequiredService<IServiceScopeFactory>(),
            timeProvider: fakeTime);

        // Redemption publishes ChannelPointRedemptionRequestedEvent on event bus
        _ = await coordinator.ProcessEventAsync(
            new NormalizedPlatformEvent(
                workspaceId,
                "twitch",
                PlatformEventOrigin.Primary,
                "ch-1",
                "streamer",
                "red-1",
                "redemption",
                ActorUserId: "u1",
                ActorLogin: "",
                ActorDisplayName: "Alice",
                ViewerMessageText: "Hi!",
                Metadata: new Dictionary<string, string>
                {
                    ["rewardCost"] = "250",
                    ["actorDesignations"] = "Subscriber",
                    ["chatSyncMode"] = "Independent",
                }),
            ct);
        ChannelPointRedemptionRequestedEvent published = await redemptionPublished.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);
        _ = published.RewardCost.Should().Be(250);

        // Walk-on, subscribe, resub, membership, gift_sub, cheer, tip, raid, charity, merch, wishlist, social, aliases, and unknown categories
        string[] eventTypes =
        [
            "follow", "core.stream.follow", "channel.follow",
            "subscribe", "subscription", "core.stream.subscription", "channel.subscribe",
            "resub", "resubscription", "channel.subscription.message",
            "gift_sub", "giftsub", "core.stream.gift_sub", "channel.subscription.gift",
            "cheer", "bits", "core.stream.cheer", "channel.cheer",
            "tip", "donation", "core.stream.tip",
            "raid", "core.stream.raid", "channel.raid",
            "channel_point_redemption", "core.stream.redemption", "channel.channel_points_custom_reward_redemption.add",
            "walk_on", "walkon",
            "stream.online", "core.stream.online",
            "stream.offline", "core.stream.offline",
            "channel.update", "channelupdate", "core.stream.channel_update",
            "charity", "charity_donation", "charity.donate", "channel.charity_campaign.donate", "core.stream.charity_donation",
            "charity_milestone", "charity.milestone", "charity.progress", "channel.charity_campaign.progress", "core.stream.charity_milestone",
            "charity_poll_update", "charity.poll", "core.stream.charity_poll_update",
            "charity_reward_claimed", "charity.reward", "core.stream.charity_reward_claimed",
            "merch", "merch_order", "core.stream.merch_order",
            "wishlist", "wishlist_gift", "core.stream.wishlist_gift",
            "wishlist_contribution", "core.stream.wishlist_contribution",
            "membership", "external_membership",
            "social_post", "social.post", "core.social.post",
            "social_mention", "social.mention", "core.social.mention",
            "social_repost", "social.repost", "core.social.repost",
            "custom.unknown",
        ];
        for (int i = 0; i < eventTypes.Length; i++)
        {
            _ = await coordinator.ProcessEventAsync(
                new NormalizedPlatformEvent(
                    workspaceId,
                    "twitch",
                    PlatformEventOrigin.Primary,
                    "ch-1",
                    "streamer",
                    $"evt-{i}",
                    eventTypes[i],
                    ActorUserId: "u1",
                    ActorLogin: i % 3 == 0 ? null : "alice",
                    ActorDisplayName: i % 4 == 0 ? null : "Alice",
                    ViewerMessageText: i % 5 == 0 ? null : "msg",
                    Metadata: new Dictionary<string, string>
                    {
                        ["amount"] = i % 2 == 0 ? "5.5" : "bad",
                        ["currency"] = "USD",
                        ["bits"] = "100",
                        ["viewerCount"] = "25",
                        ["viewers"] = "10",
                        ["rewardId"] = "rw-1",
                        ["rewardTitle"] = "Hydrate",
                        ["rewardCost"] = i % 2 == 0 ? "100" : "invalid",
                        ["chatSyncMode"] = i % 3 == 0 ? "Mirrored" : i % 3 == 1 ? "PrimaryOnly" : "bad",
                        ["isTest"] = i % 7 == 0 ? "true" : "false",
                    }),
                ct);
        }

        _ = triggerDispatcher.DispatchedEvents.Should().NotBeEmpty();
    }

    #endregion

    #region RaidShoutoutService

    /// <summary>
    /// Verifies queued shoutout draining, rate-limit requeuing, friendly token replacement,
    /// platform URL formatting, channel summary failure handling, and clip overlay error isolation.
    /// </summary>
    [Fact]
    [Trait("Member", "ProcessQueuedShoutoutsAsync")]
    public async Task RaidShoutoutServiceWhenRateLimitedQueuedOrFailingHandlesDrainAndErrorsCleanly()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        FakeTimeProvider fakeTime = new(new DateTimeOffset(2026, 12, 19, 12, 0, 0, TimeSpan.Zero));
        Guid workspaceId = Guid.NewGuid();
        FaultyShoutoutProvider kickProvider = new("kick");
        using InMemoryEventBus bus = new(NullLogger<InMemoryEventBus>.Instance);

        RaidShoutoutService service = new(
            providers: [kickProvider],
            tagRegistry: null,
            eventSettingsStore: new FixedSettingsStore(new WorkspaceEventSettings
            {
                WorkspaceId = workspaceId,
                AutoShoutoutMessageTemplate = "Check {target_name} ({target_login}) at {url} playing {target_game} ({viewers})!",
                TriggerClipOnRaidShoutout = true,
            }),
            outboundChatDispatcher: null,
            eventBus: bus,
            overlayAlertDispatcher: new ThrowingOverlayDispatcher(),
            streamStatusProvider: null,
            timeProvider: fakeTime);

        _ = service.GetQueuedCount(workspaceId, " ", "host").Should().Be(0);
        _ = service.GetQueuedCount(workspaceId, "kick", "host").Should().Be(0);

        // Rate-limited send requeues target; clip overlay error is caught cleanly
        kickProvider.NextSendResult = new ShoutoutSendResult(false, IsRateLimited: true, RetryAfterSeconds: 0, ErrorMessage: "429");
        kickProvider.ThrowOnSummary = true;
        RaidShoutoutExecutionResult first = await service.ExecuteRaidAutoShoutoutAsync(
            new RaidAutoShoutoutRequest(workspaceId, "kick", "host", "hostchan", "target-raider", string.Empty, " @RaiderOne ", ViewerCount: 12),
            ct);
        _ = first.NativeStatus.Should().Be(NativeShoutoutOutcome.RequeuedRateLimited);
        _ = service.GetQueuedCount(workspaceId, "kick", "host").Should().Be(1);

        // Drain while rate-limited requeues at front of queue
        fakeTime.Advance(TimeSpan.FromMinutes(3));
        _ = (await service.ProcessQueuedShoutoutsAsync(ct)).Should().Be(0);
        _ = service.GetQueuedCount(workspaceId, "kick", "host").Should().Be(1);

        // Drain succeeds on retry
        kickProvider.NextSendResult = new ShoutoutSendResult(true);
        fakeTime.Advance(TimeSpan.FromMinutes(3));
        _ = (await service.ProcessQueuedShoutoutsAsync(ct)).Should().Be(1);

        // YouTube URL + empty provider target + failure result
        RaidShoutoutExecutionResult ytResult = await service.ExecuteManualShoutoutAsync(
            new ManualShoutoutRequest(workspaceId, "youtube", "host", "hostchan", "@ytcreator"),
            ct);
        _ = ytResult.NativeStatus.Should().Be(NativeShoutoutOutcome.SkippedUnavailable);
        _ = ytResult.RenderedChatMessage.Should().Contain("youtube.com/@ytcreator");

        // Advance past global cooldown so immediate send executes and hits exception path
        fakeTime.Advance(TimeSpan.FromMinutes(3));
        kickProvider.ThrowOnSend = true;
        kickProvider.ThrowOnSummary = false;
        RaidShoutoutExecutionResult thrown = await service.ExecuteManualShoutoutAsync(
            new ManualShoutoutRequest(workspaceId, "kick", "host", "hostchan", "target2"),
            ct);
        _ = thrown.NativeStatus.Should().Be(NativeShoutoutOutcome.Failed);

        // Non-rate-limited failure path during drain
        kickProvider.ThrowOnSend = false;
        kickProvider.NextSendResult = new ShoutoutSendResult(false, IsRateLimited: true, RetryAfterSeconds: 5);
        _ = await service.ExecuteManualShoutoutAsync(new ManualShoutoutRequest(workspaceId, "kick", "host", "hostchan", "target3"), ct);
        fakeTime.Advance(TimeSpan.FromSeconds(10));
        kickProvider.NextSendResult = new ShoutoutSendResult(false, IsRateLimited: false, ErrorMessage: "boom");
        _ = (await service.ProcessQueuedShoutoutsAsync(ct)).Should().Be(0);

        // Exception path during queued drain clears IsDraining
        kickProvider.NextSendResult = new ShoutoutSendResult(false, IsRateLimited: true, RetryAfterSeconds: 5);
        _ = await service.ExecuteManualShoutoutAsync(new ManualShoutoutRequest(workspaceId, "kick", "host", "hostchan", "target4"), ct);
        fakeTime.Advance(TimeSpan.FromSeconds(10));
        kickProvider.ThrowOnSend = true;
        Func<Task> drainThrows = () => service.ProcessQueuedShoutoutsAsync(ct).AsTask();
        _ = await drainThrows.Should().ThrowAsync<InvalidOperationException>();
    }

    #endregion

    #region StreamLifecycleCoordinatorHostedService

    /// <summary>
    /// Verifies periodic sweep error recovery and redemption event exception isolation.
    /// </summary>
    [Fact]
    [Trait("Member", "ExecuteAsync")]
    public async Task StreamLifecycleCoordinatorHostedServiceWhenSweepOrEventFailsRecoversAndStaysAlive()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        FakeTimeProvider fakeTime = new(new DateTimeOffset(2026, 12, 19, 12, 0, 0, TimeSpan.Zero));
        using InMemoryEventBus bus = new(NullLogger<InMemoryEventBus>.Instance);
        FaultyRedemptionLifecycle lifecycle = new();
        FaultyAggregator agg = new();
        using StreamLifecycleCoordinatorHostedService svc = new(
            bus,
            lifecycle,
            agg,
            new NoOpAnnouncementQueue(),
            new NoOpRaidShoutoutService(),
            fakeTime,
            sweepInterval: TimeSpan.FromSeconds(1));

        await svc.StartAsync(ct);
        await bus.PublishAsync(
            new ChannelPointRedemptionRequestedEvent(Guid.NewGuid(), "twitch", "c1", "r1", "rw1", "Title", 10, null, "u1", "a", "A", null, fakeTime.GetUtcNow()),
            ct);
        _ = await lifecycle.Invoked.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);

        DateTimeOffset sweepDeadline = DateTimeOffset.UtcNow.AddSeconds(5);
        while (!agg.Flushed.Task.IsCompleted && DateTimeOffset.UtcNow < sweepDeadline)
        {
            await Task.Delay(15, ct);
            fakeTime.Advance(TimeSpan.FromSeconds(1));
        }

        _ = await agg.Flushed.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);

        await svc.StopAsync(ct);
        svc.Dispose();
    }

    #endregion

    /// <summary>
    /// Stub <see cref="IStreamStatusProvider"/> always reporting offline.
    /// </summary>
    private sealed class OfflineStatusProvider : IStreamStatusProvider
    {
        /// <inheritdoc />
        public ValueTask<bool> IsStreamLiveAsync(Guid workspaceId, string? platformId = null, CancellationToken cancellationToken = default) => ValueTask.FromResult(false);

        /// <inheritdoc />
        public ValueTask<string?> GetCurrentGameCategoryAsync(Guid workspaceId, string? platformId = null, CancellationToken cancellationToken = default) => ValueTask.FromResult<string?>(null);

        /// <inheritdoc />
        public ValueTask<IReadOnlyList<string>> GetActiveStreamPlatformIdsAsync(Guid workspaceId, CancellationToken cancellationToken = default) => ValueTask.FromResult<IReadOnlyList<string>>([]);
    }

    /// <summary>
    /// Stub <see cref="IEventReplayDeduplicationStore"/> supporting fault injection.
    /// </summary>
    private sealed class ThrowingReplayStore : IEventReplayDeduplicationStore
    {
        /// <summary>Gets or sets whether inserts throw.</summary>
        public bool ThrowOnInsert { get; set; }

        /// <inheritdoc />
        public ValueTask<bool> TryRecordAsync(Guid workspaceId, string platformId, string messageId, string eventType, DateTimeOffset receivedAtUtc, DateTimeOffset expiresAtUtc, CancellationToken cancellationToken = default) =>
            this.ThrowOnInsert ? throw new InvalidOperationException("DB write error.") : ValueTask.FromResult(true);

        /// <inheritdoc />
        public ValueTask<int> PurgeExpiredAsync(DateTimeOffset asOfUtc, CancellationToken cancellationToken = default) => ValueTask.FromResult(1);
    }

    /// <summary>
    /// Stub <see cref="IPermissionService"/> denying all permission checks.
    /// </summary>
    private sealed class DenyPermissionService : IPermissionService
    {
        /// <inheritdoc />
        public ValueTask<PermissionEvaluationResult> EvaluateAsync(Guid workspaceId, PlatformUserIdentity actor, string permissionKey, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(new PermissionEvaluationResult(false, PermissionState.Deny, "No permission."));

        /// <inheritdoc />
        public ValueTask<bool> IsAllowedAsync(Guid workspaceId, PlatformUserIdentity actor, string permissionKey, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(false);

        /// <inheritdoc />
        public ValueTask InvalidateWorkspaceAsync(Guid workspaceId, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc />
        public ValueTask InvalidateGlobalAsync(CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc />
        public ValueTask<PermissionAuditBreakdown> ExplainWorkspacePermissionAsync(Guid workspaceId, string permissionKey, bool viewerIsRootOrGlobalAdmin = true, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc />
        public ValueTask<IReadOnlyList<PermissionAuditBreakdown>> ExplainWorkspacePermissionsAsync(Guid workspaceId, bool viewerIsRootOrGlobalAdmin = true, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc />
        public ValueTask<PermissionAuditBreakdown> ExplainUserPermissionAsync(Guid workspaceId, PlatformUserIdentity actor, string permissionKey, bool viewerIsRootOrGlobalAdmin = false, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc />
        public ValueTask<IReadOnlyList<PermissionAuditBreakdown>> ExplainUserPermissionsAsync(Guid workspaceId, PlatformUserIdentity actor, bool viewerIsRootOrGlobalAdmin = false, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc />
        public ValueTask<WorkspaceResourceQuotas> GetEffectiveResourceQuotasAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(WorkspaceResourceQuotas.DefaultBaseline);
    }

    /// <summary>
    /// Recording <see cref="IChannelPointRedemptionUpdater"/>.
    /// </summary>
    /// <param name="platformId">Platform identifier.</param>
    private sealed class RecordingUpdater(string platformId) : IChannelPointRedemptionUpdater
    {
        /// <inheritdoc />
        public string PlatformId => platformId;

        /// <inheritdoc />
        public ValueTask<bool> UpdateRedemptionStatusAsync(Guid workspaceId, string channelId, Guid rewardId, Guid redemptionId, bool fulfill, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(true);
    }

    /// <summary>
    /// No-op <see cref="IAnnouncementQueueService"/>.
    /// </summary>
    private sealed class NoOpAnnouncementQueue : IAnnouncementQueueService
    {
        /// <inheritdoc />
        public ValueTask SetHoldReasonAsync(Guid workspaceId, QueuePauseReason reason, AnnouncementHoldScope scope = AnnouncementHoldScope.All, string? channelName = null, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc />
        public ValueTask ClearHoldReasonAsync(Guid workspaceId, QueuePauseReason reason, AnnouncementHoldScope scope = AnnouncementHoldScope.All, string? channelName = null, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc />
        public ValueTask<QueuePauseReason> GetActiveHoldReasonsAsync(Guid workspaceId, AnnouncementHoldScope scope = AnnouncementHoldScope.All, string? channelName = null, CancellationToken cancellationToken = default) => ValueTask.FromResult(QueuePauseReason.None);

        /// <inheritdoc />
        public ValueTask<AnnouncementEnqueueResult> EnqueueAsync(AnnouncementEnqueueRequest request, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(new AnnouncementEnqueueResult(Guid.NewGuid(), AnnouncementItemStatus.Queued, WasDropped: false, DispatchedImmediately: false));

        /// <inheritdoc />
        public ValueTask<IReadOnlyList<AnnouncementQueueItem>> GetItemsAsync(Guid workspaceId, AnnouncementItemStatus? status = null, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<AnnouncementQueueItem>>([]);

        /// <inheritdoc />
        public ValueTask ConfigureWorkspacePolicyAsync(AnnouncementQueuePolicy policy, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc />
        public ValueTask<AnnouncementQueuePolicy> GetWorkspacePolicyAsync(Guid workspaceId, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc />
        public ValueTask NotifyStreamOnlineAsync(Guid workspaceId, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc />
        public ValueTask NotifyStreamOfflineAsync(Guid workspaceId, int postStreamGracePeriodMinutes = 30, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc />
        public ValueTask<int> ProcessDueItemsAsync(Guid? workspaceId = null, CancellationToken cancellationToken = default) => ValueTask.FromResult(0);

        /// <inheritdoc />
        public ValueTask<bool> ApproveItemAsync(Guid workspaceId, Guid itemId, bool stripViewerMessage = false, CancellationToken cancellationToken = default) => ValueTask.FromResult(false);

        /// <inheritdoc />
        public ValueTask<bool> RejectItemAsync(Guid workspaceId, Guid itemId, CancellationToken cancellationToken = default) => ValueTask.FromResult(false);

        /// <inheritdoc />
        public ValueTask<bool> IsTtsMutedAsync(Guid workspaceId, CancellationToken cancellationToken = default) => ValueTask.FromResult(false);

        /// <inheritdoc />
        public ValueTask SetTtsMutedAsync(Guid workspaceId, bool isMuted, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc />
        public ValueTask<bool> SkipCurrentAsync(Guid workspaceId, CancellationToken cancellationToken = default) => ValueTask.FromResult(false);

        /// <inheritdoc />
        public ValueTask<int> ClearQueuedAsync(Guid workspaceId, CancellationToken cancellationToken = default) => ValueTask.FromResult(0);

        /// <inheritdoc />
        public ValueTask<bool> ReorderItemAsync(Guid workspaceId, Guid itemId, int newIndex, CancellationToken cancellationToken = default) => ValueTask.FromResult(false);

        /// <inheritdoc />
        public ValueTask<bool> PlayNextNowAsync(Guid workspaceId, Guid itemId, CancellationToken cancellationToken = default) => ValueTask.FromResult(false);

        /// <inheritdoc />
        public ValueTask<bool> ReplayItemAsync(Guid workspaceId, Guid itemId, CancellationToken cancellationToken = default) => ValueTask.FromResult(false);
    }

    /// <summary>
    /// Fixed <see cref="IWorkspaceEventSettingsStore"/> returning a supplied settings instance.
    /// </summary>
    /// <param name="settings">Settings to return.</param>
    private sealed class FixedSettingsStore(WorkspaceEventSettings settings) : IWorkspaceEventSettingsStore
    {
        /// <inheritdoc />
        public ValueTask<WorkspaceEventSettings> GetAsync(Guid workspaceId, CancellationToken cancellationToken = default) => ValueTask.FromResult(settings);

        /// <inheritdoc />
        public ValueTask<WorkspaceEventSettings> UpsertAsync(WorkspaceEventSettings settings, CancellationToken cancellationToken = default) => ValueTask.FromResult(settings);
    }

    /// <summary>
    /// Fault-injectable <see cref="IRaidShoutoutPlatformProvider"/>.
    /// </summary>
    /// <param name="platformId">Platform identifier.</param>
    private sealed class FaultyShoutoutProvider(string platformId) : IRaidShoutoutPlatformProvider
    {
        /// <inheritdoc />
        public string PlatformId => platformId;

        /// <summary>Gets or sets the next send result.</summary>
        public ShoutoutSendResult NextSendResult { get; set; } = new(true);

        /// <summary>Gets or sets whether summary lookup throws.</summary>
        public bool ThrowOnSummary { get; set; }

        /// <summary>Gets or sets whether send throws.</summary>
        public bool ThrowOnSend { get; set; }

        /// <inheritdoc />
        public ValueTask<PlatformChannelSummary?> GetChannelSummaryAsync(Guid workspaceId, string targetLoginOrId, CancellationToken cancellationToken = default) =>
            this.ThrowOnSummary
                ? throw new InvalidOperationException("Summary failed.")
                : ValueTask.FromResult<PlatformChannelSummary?>(new PlatformChannelSummary("target-id", targetLoginOrId, targetLoginOrId, "Just Chatting", "Title"));

        /// <inheritdoc />
        public ValueTask<ShoutoutSendResult> SendNativeShoutoutAsync(Guid workspaceId, string fromBroadcasterId, string toBroadcasterId, CancellationToken cancellationToken = default) =>
            this.ThrowOnSend ? throw new InvalidOperationException("Send failed.") : ValueTask.FromResult(this.NextSendResult);

        /// <inheritdoc />
        public ValueTask<PlatformClipInfo?> GetRandomRecentClipAsync(Guid workspaceId, string targetBroadcasterId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<PlatformClipInfo?>(new PlatformClipInfo("clip-1", new Uri("https://example.com/clip"), null, "Clip", 10, DateTimeOffset.UtcNow));
    }

    /// <summary>
    /// Throwing <see cref="IOverlayAlertDispatcher"/> for testing clip overlay error isolation.
    /// </summary>
    private sealed class ThrowingOverlayDispatcher : IOverlayAlertDispatcher
    {
        /// <inheritdoc />
        public ValueTask DispatchSoundAsync(Guid workspaceId, string hook, double volume = 1, CancellationToken cancellationToken = default) => throw new InvalidOperationException("Overlay down.");

        /// <inheritdoc />
        public ValueTask DispatchAlertTextAsync(Guid workspaceId, string message, double durationSeconds = 5, string? css = null, CancellationToken cancellationToken = default) => throw new InvalidOperationException("Overlay down.");

        /// <inheritdoc />
        public ValueTask DispatchAlertAsync(Guid workspaceId, string file, double durationSeconds = 5, double volume = 1, string? css = null, string? message = null, CancellationToken cancellationToken = default) => throw new InvalidOperationException("Overlay down.");
    }

    /// <summary>
    /// Faulting <see cref="IChannelPointRedemptionLifecycleService"/> signaling invocation.
    /// </summary>
    private sealed class FaultyRedemptionLifecycle : IChannelPointRedemptionLifecycleService
    {
        /// <summary>Gets the completion signal fired when invoked.</summary>
        public TaskCompletionSource<bool> Invoked { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        /// <inheritdoc />
        public ValueTask<ChannelPointRedemptionLifecycleResult> ProcessRedemptionAsync(ChannelPointRedemptionRequestedEvent redemption, ChannelPointRedemptionProcessingOptions? options = null, CancellationToken cancellationToken = default)
        {
            _ = this.Invoked.TrySetResult(true);
            throw new InvalidOperationException("Redemption failed.");
        }
    }

    /// <summary>
    /// Faulting <see cref="IGiftSubDebounceAggregator"/> signaling flush invocation.
    /// </summary>
    private sealed class FaultyAggregator : IGiftSubDebounceAggregator
    {
        /// <summary>Gets the completion signal fired when flushed.</summary>
        public TaskCompletionSource<bool> Flushed { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        /// <inheritdoc />
        public ValueTask<GiftSubSubmissionResult> SubmitAsync(NormalizedPlatformEvent giftSubEvent, GiftSubAnnouncementMode mode, TimeSpan? debounceWindow = null, Func<NormalizedPlatformEvent, CancellationToken, ValueTask>? ledgerCallback = null, Func<GiftSubAnnouncementPayload, CancellationToken, ValueTask>? announcementCallback = null, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(new GiftSubSubmissionResult(LedgerInvoked: false, BufferedForDebounce: false, AnnouncedImmediately: false));

        /// <inheritdoc />
        public ValueTask<IReadOnlyList<GiftSubAnnouncementPayload>> FlushDueWindowsAsync(Func<GiftSubAnnouncementPayload, CancellationToken, ValueTask>? announcementCallback = null, CancellationToken cancellationToken = default)
        {
            _ = this.Flushed.TrySetResult(true);
            throw new InvalidOperationException("Sweep failed.");
        }
    }

    /// <summary>
    /// No-op <see cref="IRaidShoutoutService"/>.
    /// </summary>
    private sealed class NoOpRaidShoutoutService : IRaidShoutoutService
    {
        /// <inheritdoc />
        public ValueTask<RaidShoutoutExecutionResult> ExecuteRaidAutoShoutoutAsync(RaidAutoShoutoutRequest request, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc />
        public ValueTask<RaidShoutoutExecutionResult> ExecuteManualShoutoutAsync(ManualShoutoutRequest request, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc />
        public ValueTask<int> ProcessQueuedShoutoutsAsync(CancellationToken cancellationToken = default) => ValueTask.FromResult(0);

        /// <inheritdoc />
        public int GetQueuedCount(Guid workspaceId, string platformId, string fromBroadcasterId) => 0;
    }

    /// <summary>
    /// Recording <see cref="IActionBlockTriggerDispatcher"/> capturing dispatched trigger events.
    /// </summary>
    private sealed class RecordingTriggerDispatcher : IActionBlockTriggerDispatcher
    {
        /// <summary>Gets the recorded trigger events.</summary>
        public List<ActionBlockTriggerEvent> DispatchedEvents { get; } = [];

        /// <inheritdoc />
        public ValueTask<IReadOnlyList<ActionExecutionTrace>> DispatchEventTriggerAsync(ActionBlockTriggerEvent triggerEvent, CancellationToken cancellationToken = default)
        {
            this.DispatchedEvents.Add(triggerEvent);
            return ValueTask.FromResult<IReadOnlyList<ActionExecutionTrace>>([]);
        }

        /// <inheritdoc />
        public void RecordStreamStatusChange(Guid workspaceId, bool isLive) { }

        /// <inheritdoc />
        public ValueTask<int> EvaluateDueSchedulesAsync(CancellationToken cancellationToken = default) => ValueTask.FromResult(0);
    }

    /// <summary>
    /// Stub <see cref="IPermissionService"/> allowing every permission check.
    /// </summary>
    private sealed class AllowAllEventsPermissionService : IPermissionService
    {
        /// <inheritdoc />
        public ValueTask<PermissionEvaluationResult> EvaluateAsync(Guid workspaceId, PlatformUserIdentity actor, string permissionKey, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(new PermissionEvaluationResult(true, PermissionState.Allow, "Allowed."));

        /// <inheritdoc />
        public ValueTask<bool> IsAllowedAsync(Guid workspaceId, PlatformUserIdentity actor, string permissionKey, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(true);

        /// <inheritdoc />
        public ValueTask InvalidateWorkspaceAsync(Guid workspaceId, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc />
        public ValueTask InvalidateGlobalAsync(CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc />
        public ValueTask<PermissionAuditBreakdown> ExplainWorkspacePermissionAsync(Guid workspaceId, string permissionKey, bool viewerIsRootOrGlobalAdmin = true, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc />
        public ValueTask<IReadOnlyList<PermissionAuditBreakdown>> ExplainWorkspacePermissionsAsync(Guid workspaceId, bool viewerIsRootOrGlobalAdmin = true, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc />
        public ValueTask<PermissionAuditBreakdown> ExplainUserPermissionAsync(Guid workspaceId, PlatformUserIdentity actor, string permissionKey, bool viewerIsRootOrGlobalAdmin = false, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc />
        public ValueTask<IReadOnlyList<PermissionAuditBreakdown>> ExplainUserPermissionsAsync(Guid workspaceId, PlatformUserIdentity actor, bool viewerIsRootOrGlobalAdmin = false, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc />
        public ValueTask<WorkspaceResourceQuotas> GetEffectiveResourceQuotasAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(WorkspaceResourceQuotas.DefaultBaseline);
    }

    /// <summary>
    /// Manual <see cref="TimeProvider"/> returning non-firing timers so due windows remain available for explicit flush testing.
    /// </summary>
    /// <param name="initialUtc">Initial UTC timestamp.</param>
    private sealed class ManualNoTimerClock(DateTimeOffset initialUtc) : TimeProvider
    {
        /// <summary>Current UTC timestamp.</summary>
        private DateTimeOffset _now = initialUtc;

        /// <inheritdoc />
        public override DateTimeOffset GetUtcNow() => this._now;

        /// <summary>Advances the clock without firing registered timers.</summary>
        public void Advance(TimeSpan delta) => this._now += delta;

        /// <inheritdoc />
        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period) => new NoOpTimer();

        /// <summary>No-op <see cref="ITimer"/> implementation.</summary>
        private sealed class NoOpTimer : ITimer
        {
            /// <inheritdoc />
            public bool Change(TimeSpan dueTime, TimeSpan period) => true;

            /// <inheritdoc />
            public void Dispose() { }

            /// <inheritdoc />
            public ValueTask DisposeAsync() => ValueTask.CompletedTask;
        }
    }
}
