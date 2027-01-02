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
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using StreamActions.Core;
using StreamActions.Core.Events;
using StreamActions.Twitch.EventSub.Channel.ChannelPointsCustomRewardRedemption.Objects;
using StreamActions.Twitch.EventSub.Channel.Chat.Objects;
using StreamActions.Twitch.EventSub.Channel.Moderate.Objects;
using StreamActions.Twitch.EventSub.Channel.Subscription;
using StreamActions.Twitch.EventSub.Channel.Subscription.Objects;
using StreamActions.Twitch.EventSub.Channel.SuspiciousUser.Objects;
using StreamActions.Twitch.EventSub.Common;
using StreamActions.Twitch.UI.EventSub;
using Xunit;
using TwitchChannelChatBody = StreamActions.Twitch.EventSub.Common.ChatMessage.Message;
using TwitchChannelChatMessage = StreamActions.Twitch.EventSub.Channel.Chat.Message;
using TwitchChannelUpdate = StreamActions.Twitch.EventSub.Channel.Update;
using TwitchCharityAmount = StreamActions.Twitch.EventSub.Channel.CharityCampaign.Objects.Amount;
using TwitchCharityCampaignProgress = StreamActions.Twitch.EventSub.Channel.CharityCampaign.CampaignProgress;
using TwitchCharityCampaignStart = StreamActions.Twitch.EventSub.Channel.CharityCampaign.CampaignStart;
using TwitchCharityCampaignStop = StreamActions.Twitch.EventSub.Channel.CharityCampaign.CampaignStop;
using TwitchCharityDonate = StreamActions.Twitch.EventSub.Channel.CharityCampaign.Donate;
using TwitchCheer = StreamActions.Twitch.EventSub.Channel.Cheer;
using TwitchFollow = StreamActions.Twitch.EventSub.Channel.Follow;
using TwitchModerate = StreamActions.Twitch.EventSub.Channel.Moderate.Moderate;
using TwitchRaid = StreamActions.Twitch.EventSub.Channel.Raid;
using TwitchRedemptionAdd = StreamActions.Twitch.EventSub.Channel.ChannelPointsCustomRewardRedemption.Add;
using TwitchStreamOffline = StreamActions.Twitch.EventSub.Stream.Offline;
using TwitchStreamOnline = StreamActions.Twitch.EventSub.Stream.Online;
using TwitchSubscribe = StreamActions.Twitch.EventSub.Channel.Subscribe;
using TwitchSuspiciousUserMessage = StreamActions.Twitch.EventSub.Channel.SuspiciousUser.MessageEvent;
using TwitchUnban = StreamActions.Twitch.EventSub.Channel.Unban;

namespace StreamActions.Twitch.UI.Tests.EventSub;

public sealed class TwitchEventSubNotificationDispatcherTests
{
    #region DispatchAsync

    [Fact]
    [Trait("Member", "DispatchAsync")]
    public async Task DispatchAsyncWhenChannelUnbanReceivedPublishesManualPlatformUserUnbannedEvent()
    {
        using InMemoryEventBus eventBus = new(NullLogger<InMemoryEventBus>.Instance);
        RecordingCoordinator coordinator = new();
        FakeTimeProvider timeProvider = new(new DateTimeOffset(2026, 6, 1, 15, 0, 0, TimeSpan.Zero));
        TwitchEventSubNotificationDispatcher dispatcher = new(coordinator, eventBus, timeProvider);

        TaskCompletionSource<PlatformUserUnbannedEvent> unbannedTcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
        using IDisposable sub = eventBus.Subscribe<PlatformUserUnbannedEvent>((evt, cancellationToken) =>
        {
            _ = unbannedTcs.TrySetResult(evt);
            return ValueTask.CompletedTask;
        });

        Guid workspaceId = Guid.NewGuid();
        DateTime eventTime = new(2026, 6, 1, 14, 59, 0, DateTimeKind.Utc);

        await dispatcher.DispatchAsync(
            workspaceId,
            PlatformEventOrigin.Primary,
            new EventSubEvent<TwitchUnban>
            {
                Metadata = CreateMetadata(TwitchUnban.Type, eventTime),
                Payload = new EventPayload<TwitchUnban>
                {
                    Event = new TwitchUnban
                    {
                        BroadcasterUserId = "1001",
                        BroadcasterUserLogin = "broadcaster",
                        UserId = "2002",
                        UserLogin = "forgivenuser",
                        ModeratorUserId = "9001",
                    },
                },
            },
            cancellationToken: TestContext.Current.CancellationToken);

        PlatformUserUnbannedEvent published = await unbannedTcs.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        _ = published.WorkspaceId.Should().Be(workspaceId);
        _ = published.PlatformId.Should().Be("twitch");
        _ = published.PlatformUserId.Should().Be("2002");
        _ = published.ModeratorUserId.Should().Be("9001");
        _ = published.IsManualUnbanOrUntimeout.Should().BeTrue();
        _ = published.OccurredAtUtc.Should().Be(new DateTimeOffset(eventTime, TimeSpan.Zero));
        _ = coordinator.CapturedEvents.Should().BeEmpty();
    }

    [Theory]
    [InlineData(TwitchModerate.ModerationActions.Unban)]
    [InlineData(TwitchModerate.ModerationActions.Untimeout)]
    [Trait("Member", "DispatchAsync")]
    public async Task DispatchAsyncWhenChannelModerateUnbanOrUntimeoutPublishesManualPlatformUserUnbannedEvent(
        TwitchModerate.ModerationActions action)
    {
        using InMemoryEventBus eventBus = new(NullLogger<InMemoryEventBus>.Instance);
        RecordingCoordinator coordinator = new();
        TwitchEventSubNotificationDispatcher dispatcher = new(coordinator, eventBus);

        TaskCompletionSource<PlatformUserUnbannedEvent> unbannedTcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
        using IDisposable sub = eventBus.Subscribe<PlatformUserUnbannedEvent>((evt, cancellationToken) =>
        {
            _ = unbannedTcs.TrySetResult(evt);
            return ValueTask.CompletedTask;
        });

        Guid workspaceId = Guid.NewGuid();
        TwitchModerate moderatePayload = action == TwitchModerate.ModerationActions.Unban
            ? new TwitchModerate
            {
                BroadcasterUserId = "1001",
                ModeratorUserId = "9001",
                Action = action,
                Unban = new TwitchUnban { UserId = "2002" },
            }
            : new TwitchModerate
            {
                BroadcasterUserId = "1001",
                ModeratorUserId = "9001",
                Action = action,
                Untimeout = new Untimeout { UserId = "2002" },
            };

        await dispatcher.DispatchAsync(
            workspaceId,
            PlatformEventOrigin.Primary,
            new EventSubEvent<TwitchModerate>
            {
                Metadata = CreateMetadata(TwitchModerate.Type),
                Payload = new EventPayload<TwitchModerate> { Event = moderatePayload },
            },
            cancellationToken: TestContext.Current.CancellationToken);

        PlatformUserUnbannedEvent published = await unbannedTcs.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        _ = published.WorkspaceId.Should().Be(workspaceId);
        _ = published.PlatformUserId.Should().Be("2002");
        _ = published.ModeratorUserId.Should().Be("9001");
        _ = published.IsManualUnbanOrUntimeout.Should().BeTrue();
        _ = coordinator.CapturedEvents.Should().BeEmpty();
    }

    [Fact]
    [Trait("Member", "DispatchAsync")]
    public async Task DispatchAsyncWhenChannelModerateBanReceivedDoesNotThrowOrPublishUnban()
    {
        using InMemoryEventBus eventBus = new(NullLogger<InMemoryEventBus>.Instance);
        RecordingCoordinator coordinator = new();
        FakeTimeProvider timeProvider = new(new DateTimeOffset(2026, 6, 1, 15, 0, 0, TimeSpan.Zero));
        TwitchEventSubNotificationDispatcher dispatcher = new(coordinator, eventBus, timeProvider);
        int unbanCount = 0;

        using IDisposable sub = eventBus.Subscribe<PlatformUserUnbannedEvent>((evt, cancellationToken) =>
        {
            _ = Interlocked.Increment(ref unbanCount);
            return ValueTask.CompletedTask;
        });

        await dispatcher.DispatchAsync(
            Guid.NewGuid(),
            PlatformEventOrigin.Primary,
            new EventSubEvent<TwitchModerate>
            {
                Metadata = CreateMetadata(TwitchModerate.Type),
                Payload = new EventPayload<TwitchModerate>
                {
                    Event = new TwitchModerate
                    {
                        BroadcasterUserId = "1001",
                        ModeratorUserId = "9001",
                        Action = TwitchModerate.ModerationActions.Ban,
                    },
                },
            },
            cancellationToken: TestContext.Current.CancellationToken);

        _ = unbanCount.Should().Be(0);
        _ = coordinator.CapturedEvents.Should().BeEmpty();
    }

    [Fact]
    [Trait("Member", "DispatchAsync")]
    public async Task DispatchAsyncWhenTimestampIsUnspecifiedKindTreatsTimestampAsUtcWithoutThrowing()
    {
        RecordingCoordinator coordinator = new();
        FakeTimeProvider timeProvider = new(new DateTimeOffset(2026, 6, 1, 15, 0, 0, TimeSpan.Zero));
        TwitchEventSubNotificationDispatcher dispatcher = new(coordinator, timeProvider: timeProvider);
        DateTime unspecifiedFollowedAt = new(2026, 6, 1, 13, 30, 0, DateTimeKind.Unspecified);

        await dispatcher.DispatchAsync(
            Guid.NewGuid(),
            PlatformEventOrigin.Primary,
            new EventSubEvent<TwitchFollow>
            {
                Metadata = CreateMetadata(TwitchFollow.Type),
                Payload = new EventPayload<TwitchFollow>
                {
                    Event = new TwitchFollow
                    {
                        BroadcasterUserId = "1001",
                        BroadcasterUserLogin = "host",
                        UserId = "3003",
                        UserLogin = "newfollower",
                        UserName = "NewFollower",
                        FollowedAt = unspecifiedFollowedAt,
                    },
                },
            },
            cancellationToken: TestContext.Current.CancellationToken);

        NormalizedPlatformEvent evt = coordinator.CapturedEvents.Should().ContainSingle().Subject;
        _ = evt.OccurredAtUtc.Should().Be(new DateTimeOffset(2026, 6, 1, 13, 30, 0, TimeSpan.Zero));
    }

    [Fact]
    [Trait("Member", "DispatchAsync")]
    public async Task DispatchAsyncWhenChannelFollowReceivedNormalizesFollowEvent()
    {
        RecordingCoordinator coordinator = new();
        TwitchEventSubNotificationDispatcher dispatcher = new(coordinator);
        Guid workspaceId = Guid.NewGuid();
        Guid messageId = Guid.NewGuid();
        DateTime followedAt = new(2026, 6, 1, 13, 30, 0, DateTimeKind.Utc);

        await dispatcher.DispatchAsync(
            workspaceId,
            PlatformEventOrigin.SimulcastPeer,
            new EventSubEvent<TwitchFollow>
            {
                Metadata = CreateMetadata(TwitchFollow.Type, messageId: messageId),
                Payload = new EventPayload<TwitchFollow>
                {
                    Event = new TwitchFollow
                    {
                        BroadcasterUserId = "1001",
                        BroadcasterUserLogin = "host",
                        UserId = "3003",
                        UserLogin = "newfollower",
                        UserName = "NewFollower",
                        FollowedAt = followedAt,
                    },
                },
            },
            cancellationToken: TestContext.Current.CancellationToken);

        NormalizedPlatformEvent evt = coordinator.CapturedEvents.Should().ContainSingle().Subject;
        _ = evt.WorkspaceId.Should().Be(workspaceId);
        _ = evt.PlatformId.Should().Be("twitch");
        _ = evt.PlatformOrigin.Should().Be(PlatformEventOrigin.SimulcastPeer);
        _ = evt.ChannelId.Should().Be("1001");
        _ = evt.ChannelLogin.Should().Be("host");
        _ = evt.MessageId.Should().Be(messageId.ToString("D"));
        _ = evt.EventType.Should().Be("follow");
        _ = evt.ActorUserId.Should().Be("3003");
        _ = evt.ActorLogin.Should().Be("newfollower");
        _ = evt.ActorDisplayName.Should().Be("NewFollower");
        _ = evt.OccurredAtUtc.Should().Be(new DateTimeOffset(followedAt, TimeSpan.Zero));
    }

    [Theory]
    [InlineData(false, "subscribe", TwitchSubscribe.SubscriptionTiers.Tier1, "1000")]
    [InlineData(true, "gift_sub", TwitchSubscribe.SubscriptionTiers.Tier3, "3000")]
    [Trait("Member", "DispatchAsync")]
    public async Task DispatchAsyncWhenChannelSubscribeReceivedMapsSubscribeOrGiftSubWithExpectedMetadata(
        bool isGift,
        string expectedEventType,
        TwitchSubscribe.SubscriptionTiers tier,
        string expectedTier)
    {
        RecordingCoordinator coordinator = new();
        TwitchEventSubNotificationDispatcher dispatcher = new(coordinator);

        await dispatcher.DispatchAsync(
            Guid.NewGuid(),
            PlatformEventOrigin.Primary,
            new EventSubEvent<TwitchSubscribe>
            {
                Metadata = CreateMetadata(TwitchSubscribe.Type),
                Payload = new EventPayload<TwitchSubscribe>
                {
                    Event = new TwitchSubscribe
                    {
                        BroadcasterUserId = "1001",
                        BroadcasterUserLogin = "host",
                        UserId = "4004",
                        UserLogin = "subuser",
                        UserName = "SubUser",
                        Tier = tier,
                        IsGift = isGift,
                    },
                },
            },
            cancellationToken: TestContext.Current.CancellationToken);

        NormalizedPlatformEvent evt = coordinator.CapturedEvents.Should().ContainSingle().Subject;
        _ = evt.EventType.Should().Be(expectedEventType);
        _ = evt.Metadata!["tier"].Should().Be(expectedTier);
        _ = evt.Metadata["isGift"].Should().Be(isGift ? "true" : "false");

        if (isGift)
        {
            _ = evt.TargetUserId.Should().Be("4004");
            _ = evt.TargetLogin.Should().Be("subuser");
            _ = evt.TargetDisplayName.Should().Be("SubUser");
            _ = evt.Metadata["recipientUserId"].Should().Be("4004");
            _ = evt.Metadata["recipientLogin"].Should().Be("subuser");
            _ = evt.Metadata["recipientDisplayName"].Should().Be("SubUser");
        }
        else
        {
            _ = evt.ActorUserId.Should().Be("4004");
            _ = evt.ActorLogin.Should().Be("subuser");
            _ = evt.ActorDisplayName.Should().Be("SubUser");
        }
    }

    [Fact]
    [Trait("Member", "DispatchAsync")]
    public async Task DispatchAsyncWhenChannelSubscriptionGiftReceivedNormalizesGiftSubEvent()
    {
        RecordingCoordinator coordinator = new();
        TwitchEventSubNotificationDispatcher dispatcher = new(coordinator);

        await dispatcher.DispatchAsync(
            Guid.NewGuid(),
            PlatformEventOrigin.Primary,
            new EventSubEvent<Gift>
            {
                Metadata = CreateMetadata(Gift.Type),
                Payload = new EventPayload<Gift>
                {
                    Event = new Gift
                    {
                        BroadcasterUserId = "1001",
                        BroadcasterUserLogin = "host",
                        UserId = "5005",
                        UserLogin = "gifter",
                        UserName = "Gifter",
                        Total = 5,
                        Tier = TwitchSubscribe.SubscriptionTiers.Tier2,
                        CumulativeTotal = 25,
                        IsAnonymous = false,
                    },
                },
            },
            cancellationToken: TestContext.Current.CancellationToken);

        NormalizedPlatformEvent evt = coordinator.CapturedEvents.Should().ContainSingle().Subject;
        _ = evt.EventType.Should().Be("gift_sub");
        _ = evt.ActorUserId.Should().Be("5005");
        _ = evt.Metadata!["total"].Should().Be("5");
        _ = evt.Metadata["tier"].Should().Be("2000");
        _ = evt.Metadata["cumulativeTotal"].Should().Be("25");
        _ = evt.Metadata["isAnonymous"].Should().Be("false");
    }

    [Fact]
    [Trait("Member", "DispatchAsync")]
    public async Task DispatchAsyncWhenChannelSubscriptionMessageReceivedNormalizesResubEvent()
    {
        RecordingCoordinator coordinator = new();
        TwitchEventSubNotificationDispatcher dispatcher = new(coordinator);

        await dispatcher.DispatchAsync(
            Guid.NewGuid(),
            PlatformEventOrigin.Primary,
            new EventSubEvent<Message>
            {
                Metadata = CreateMetadata(Message.Type),
                Payload = new EventPayload<Message>
                {
                    Event = new Message
                    {
                        BroadcasterUserId = "1001",
                        BroadcasterUserLogin = "host",
                        UserId = "6006",
                        UserLogin = "resubber",
                        UserName = "Resubber",
                        Tier = TwitchSubscribe.SubscriptionTiers.Tier1,
                        MessageObject = new SubscriptionMessage { Text = "Happy anniversary!" },
                        CumulativeMonths = 12,
                        StreakMonths = 6,
                        DurationMonths = 1,
                    },
                },
            },
            cancellationToken: TestContext.Current.CancellationToken);

        NormalizedPlatformEvent evt = coordinator.CapturedEvents.Should().ContainSingle().Subject;
        _ = evt.EventType.Should().Be("resub");
        _ = evt.ViewerMessageText.Should().Be("Happy anniversary!");
        _ = evt.Metadata!["tier"].Should().Be("1000");
        _ = evt.Metadata["cumulativeMonths"].Should().Be("12");
        _ = evt.Metadata["streakMonths"].Should().Be("6");
        _ = evt.Metadata["durationMonths"].Should().Be("1");
    }

    [Fact]
    [Trait("Member", "DispatchAsync")]
    public async Task DispatchAsyncWhenChannelCheerReceivedNormalizesCheerEvent()
    {
        RecordingCoordinator coordinator = new();
        TwitchEventSubNotificationDispatcher dispatcher = new(coordinator);

        await dispatcher.DispatchAsync(
            Guid.NewGuid(),
            PlatformEventOrigin.Primary,
            new EventSubEvent<TwitchCheer>
            {
                Metadata = CreateMetadata(TwitchCheer.Type),
                Payload = new EventPayload<TwitchCheer>
                {
                    Event = new TwitchCheer
                    {
                        BroadcasterUserId = "1001",
                        BroadcasterUserLogin = "host",
                        UserId = "7007",
                        UserLogin = "cheerer",
                        UserName = "Cheerer",
                        Message = "cheer500 hype!",
                        Bits = 500,
                        IsAnonymous = false,
                    },
                },
            },
            cancellationToken: TestContext.Current.CancellationToken);

        NormalizedPlatformEvent evt = coordinator.CapturedEvents.Should().ContainSingle().Subject;
        _ = evt.EventType.Should().Be("cheer");
        _ = evt.ViewerMessageText.Should().Be("cheer500 hype!");
        _ = evt.Metadata!["bits"].Should().Be("500");
        _ = evt.Metadata["isAnonymous"].Should().Be("false");
    }

    [Fact]
    [Trait("Member", "DispatchAsync")]
    public async Task DispatchAsyncWhenChannelRaidReceivedNormalizesRaidEvent()
    {
        RecordingCoordinator coordinator = new();
        TwitchEventSubNotificationDispatcher dispatcher = new(coordinator);

        await dispatcher.DispatchAsync(
            Guid.NewGuid(),
            PlatformEventOrigin.Primary,
            new EventSubEvent<TwitchRaid>
            {
                Metadata = CreateMetadata(TwitchRaid.Type),
                Payload = new EventPayload<TwitchRaid>
                {
                    Event = new TwitchRaid
                    {
                        FromBroadcasterUserId = "8001",
                        FromBroadcasterUserLogin = "raider",
                        FromBroadcasterUserName = "Raider",
                        ToBroadcasterUserId = "1001",
                        ToBroadcasterUserLogin = "host",
                        ToBroadcasterUserName = "Host",
                        Viewers = 42,
                    },
                },
            },
            cancellationToken: TestContext.Current.CancellationToken);

        NormalizedPlatformEvent evt = coordinator.CapturedEvents.Should().ContainSingle().Subject;
        _ = evt.EventType.Should().Be("raid");
        _ = evt.ChannelId.Should().Be("1001");
        _ = evt.ActorUserId.Should().Be("8001");
        _ = evt.ActorLogin.Should().Be("raider");
        _ = evt.ActorDisplayName.Should().Be("Raider");
        _ = evt.TargetUserId.Should().Be("1001");
        _ = evt.TargetLogin.Should().Be("host");
        _ = evt.TargetDisplayName.Should().Be("Host");
        _ = evt.Metadata!["viewers"].Should().Be("42");
    }

    [Fact]
    [Trait("Member", "DispatchAsync")]
    public async Task DispatchAsyncWhenStreamOnlineAndOfflineReceivedNormalizesLifecycleEvents()
    {
        RecordingCoordinator coordinator = new();
        TwitchEventSubNotificationDispatcher dispatcher = new(coordinator);
        Guid workspaceId = Guid.NewGuid();
        DateTime startedAt = new(2026, 6, 1, 18, 0, 0, DateTimeKind.Utc);

        await dispatcher.DispatchAsync(
            workspaceId,
            PlatformEventOrigin.Primary,
            new EventSubEvent<TwitchStreamOnline>
            {
                Metadata = CreateMetadata(TwitchStreamOnline.Type),
                Payload = new EventPayload<TwitchStreamOnline>
                {
                    Event = new TwitchStreamOnline
                    {
                        Id = "stream-99",
                        BroadcasterUserId = "1001",
                        BroadcasterUserLogin = "host",
                        TypeOfStream = TwitchStreamOnline.StreamType.Live,
                        StartedAt = startedAt,
                    },
                },
            },
            cancellationToken: TestContext.Current.CancellationToken);

        await dispatcher.DispatchAsync(
            workspaceId,
            PlatformEventOrigin.Primary,
            new EventSubEvent<TwitchStreamOffline>
            {
                Metadata = CreateMetadata(TwitchStreamOffline.Type),
                Payload = new EventPayload<TwitchStreamOffline>
                {
                    Event = new TwitchStreamOffline
                    {
                        Id = "stream-99",
                        BroadcasterUserId = "1001",
                        BroadcasterUserLogin = "host",
                    },
                },
            },
            cancellationToken: TestContext.Current.CancellationToken);

        _ = coordinator.CapturedEvents.Should().HaveCount(2);
        NormalizedPlatformEvent online = coordinator.CapturedEvents[0];
        _ = online.EventType.Should().Be("stream.online");
        _ = online.OccurredAtUtc.Should().Be(new DateTimeOffset(startedAt, TimeSpan.Zero));
        _ = online.Metadata!["streamId"].Should().Be("stream-99");
        _ = online.Metadata["streamType"].Should().Be("live");

        NormalizedPlatformEvent offline = coordinator.CapturedEvents[1];
        _ = offline.EventType.Should().Be("stream.offline");
        _ = offline.Metadata!["streamId"].Should().Be("stream-99");
    }

    [Fact]
    [Trait("Member", "DispatchAsync")]
    public async Task DispatchAsyncWhenChannelUpdateAndRedemptionReceivedNormalizesMetadataAndViewerInput()
    {
        RecordingCoordinator coordinator = new();
        TwitchEventSubNotificationDispatcher dispatcher = new(coordinator);
        Guid workspaceId = Guid.NewGuid();
        Guid rewardId = Guid.NewGuid();
        Guid redemptionId = Guid.NewGuid();

        await dispatcher.DispatchAsync(
            workspaceId,
            PlatformEventOrigin.Primary,
            new EventSubEvent<TwitchChannelUpdate>
            {
                Metadata = CreateMetadata(TwitchChannelUpdate.Type),
                Payload = new EventPayload<TwitchChannelUpdate>
                {
                    Event = new TwitchChannelUpdate
                    {
                        BroadcasterUserId = "1001",
                        BroadcasterUserLogin = "host",
                        Title = "Chill Stream",
                        CategoryId = "509658",
                        CategoryName = "Just Chatting",
                        Language = "en",
                    },
                },
            },
            cancellationToken: TestContext.Current.CancellationToken);

        await dispatcher.DispatchAsync(
            workspaceId,
            PlatformEventOrigin.Primary,
            new EventSubEvent<TwitchRedemptionAdd>
            {
                Metadata = CreateMetadata(TwitchRedemptionAdd.Type),
                Payload = new EventPayload<TwitchRedemptionAdd>
                {
                    Event = new TwitchRedemptionAdd
                    {
                        Id = redemptionId,
                        BroadcasterUserId = "1001",
                        BroadcasterUserLogin = "host",
                        UserId = "777",
                        UserLogin = "redeemer",
                        UserName = "Redeemer",
                        UserInput = "Play my song!",
                        Reward = new Reward
                        {
                            Id = rewardId,
                            Title = "Song Request",
                            Cost = 250,
                            Prompt = "Enter song title",
                        },
                    },
                },
            },
            cancellationToken: TestContext.Current.CancellationToken);

        _ = coordinator.CapturedEvents.Should().HaveCount(2);

        NormalizedPlatformEvent update = coordinator.CapturedEvents[0];
        _ = update.EventType.Should().Be("channel.update");
        _ = update.Metadata!["title"].Should().Be("Chill Stream");
        _ = update.Metadata["categoryId"].Should().Be("509658");
        _ = update.Metadata["categoryName"].Should().Be("Just Chatting");
        _ = update.Metadata["language"].Should().Be("en");

        NormalizedPlatformEvent redemption = coordinator.CapturedEvents[1];
        _ = redemption.EventType.Should().Be("redemption");
        _ = redemption.ViewerMessageText.Should().Be("Play my song!");
        _ = redemption.Metadata!["redemptionId"].Should().Be(redemptionId.ToString("D"));
        _ = redemption.Metadata["rewardId"].Should().Be(rewardId.ToString("D"));
        _ = redemption.Metadata["rewardTitle"].Should().Be("Song Request");
        _ = redemption.Metadata["rewardCost"].Should().Be("250");
        _ = redemption.Metadata["rewardPrompt"].Should().Be("Enter song title");
    }

    [Fact]
    [Trait("Member", "DispatchAsync")]
    public async Task DispatchAsyncWhenChannelChatMessageReceivedRoutesNormalizedMessageToIngress()
    {
        RecordingChatIngress ingress = new();
        FakeTimeProvider timeProvider = new(new DateTimeOffset(2026, 6, 1, 15, 0, 0, TimeSpan.Zero));
        TwitchEventSubNotificationDispatcher dispatcher = new(timeProvider: timeProvider, chatIngress: ingress);

        Guid workspaceId = Guid.NewGuid();
        Guid chatMessageId = Guid.NewGuid();
        Guid rewardId = Guid.NewGuid();
        Guid sourceMessageId = Guid.NewGuid();
        DateTime occurredAt = new(2026, 6, 1, 14, 58, 0, DateTimeKind.Utc);

        await dispatcher.DispatchAsync(
            workspaceId,
            PlatformEventOrigin.Primary,
            new EventSubEvent<TwitchChannelChatMessage>
            {
                Metadata = CreateMetadata(TwitchChannelChatMessage.Type, occurredAt),
                Payload = new EventPayload<TwitchChannelChatMessage>
                {
                    Event = new TwitchChannelChatMessage
                    {
                        BroadcasterUserId = "1001",
                        BroadcasterUserLogin = "broadcaster",
                        BroadcasterUserName = "Broadcaster",
                        ChatterUserId = "2002",
                        ChatterUserLogin = "chatter",
                        ChatterUserName = "Chatter",
                        MessageId = chatMessageId,
                        ChatMessage = new TwitchChannelChatBody { Text = "Hello Twitch!" },
                        TypeOfMessage = TwitchChannelChatMessage.MessageType.ChannelPointsHighlighted,
                        Color = "#9146FF",
                        Cheer = new TwitchCheer { Bits = 250 },
                        ChannelPointsCustomRewardId = rewardId,
                        ChannelPointsAnimationId = "simmer",
                        Reply = new Reply
                        {
                            ParentMessageId = " parent-msg-1 ",
                            ParentUserId = "3003",
                            ParentUserLogin = "parentuser",
                            ThreadMessageId = "thread-msg-1",
                        },
                        SourceBroadcasterUserId = "4004",
                        SourceBroadcasterUserLogin = "sourcebroadcaster",
                        SourceMessageId = sourceMessageId,
                        IsSourceOnly = true,
                        Badges =
                        [
                            new Badge { SetId = "VIP", Id = "1" },
                            new Badge { SetId = "Founder", Id = "0" },
                        ],
                    },
                },
            },
            cancellationToken: TestContext.Current.CancellationToken);

        IChatMessage captured = ingress.CapturedMessages.Should().ContainSingle().Subject;
        _ = captured.WorkspaceId.Should().Be(workspaceId);
        _ = captured.PlatformId.Should().Be("twitch");
        _ = captured.MessageId.Should().Be(chatMessageId.ToString("D"));
        _ = captured.RawText.Should().Be("Hello Twitch!");
        _ = captured.IsAction.Should().BeFalse();
        _ = captured.ReplyToMessageId.Should().Be("parent-msg-1");
        _ = captured.ReceivedAtUtc.Should().Be(new DateTimeOffset(occurredAt, TimeSpan.Zero));
        _ = captured.Channel.Should().BeEquivalentTo(new ChatChannel(workspaceId, "twitch", "1001", "broadcaster"));
        _ = captured.Sender.Should().BeEquivalentTo(new ChatUser(
            "twitch",
            "2002",
            "chatter",
            "Chatter",
            PlatformUserDesignations.Vip | PlatformUserDesignations.Subscriber));
        _ = captured.Metadata.Should().Contain("color", "#9146FF");
        _ = captured.Metadata.Should().Contain("messageType", "channel_points_highlighted");
        _ = captured.Metadata.Should().Contain("cheerBits", "250");
        _ = captured.Metadata.Should().Contain("customRewardId", rewardId.ToString("D"));
        _ = captured.Metadata.Should().Contain("animationId", "simmer");
        _ = captured.Metadata.Should().Contain("replyParentUserId", "3003");
        _ = captured.Metadata.Should().Contain("replyParentUserLogin", "parentuser");
        _ = captured.Metadata.Should().Contain("replyThreadMessageId", "thread-msg-1");
        _ = captured.Metadata.Should().Contain("sourceBroadcasterUserId", "4004");
        _ = captured.Metadata.Should().Contain("sourceBroadcasterUserLogin", "sourcebroadcaster");
        _ = captured.Metadata.Should().Contain("sourceMessageId", sourceMessageId.ToString("D"));
        _ = captured.Metadata.Should().Contain("isSourceOnly", "true");
    }

    [Theory]
    [InlineData("BROADCASTER", PlatformUserDesignations.Broadcaster)]
    [InlineData("moderator", PlatformUserDesignations.Moderator)]
    [InlineData("Lead_Moderator", PlatformUserDesignations.Moderator)]
    [InlineData("vip", PlatformUserDesignations.Vip)]
    [InlineData("subscriber", PlatformUserDesignations.Subscriber)]
    [InlineData("FOUNDER", PlatformUserDesignations.Subscriber)]
    [Trait("Member", "DispatchAsync")]
    public async Task DispatchAsyncWhenChannelChatMessageHasBadgesMapsDesignationsCaseInsensitively(
        string badgeSetId,
        PlatformUserDesignations expectedDesignation)
    {
        RecordingChatIngress ingress = new();
        TwitchEventSubNotificationDispatcher dispatcher = new(chatIngress: ingress);

        await dispatcher.DispatchAsync(
            Guid.NewGuid(),
            PlatformEventOrigin.Primary,
            new EventSubEvent<TwitchChannelChatMessage>
            {
                Metadata = CreateMetadata(TwitchChannelChatMessage.Type),
                Payload = new EventPayload<TwitchChannelChatMessage>
                {
                    Event = new TwitchChannelChatMessage
                    {
                        BroadcasterUserId = "1001",
                        BroadcasterUserLogin = "broadcaster",
                        ChatterUserId = "2002",
                        ChatterUserLogin = "viewer",
                        ChatterUserName = "Viewer",
                        ChatMessage = new TwitchChannelChatBody { Text = "Badge check" },
                        Badges = [new Badge { SetId = badgeSetId, Id = "1" }],
                    },
                },
            },
            cancellationToken: TestContext.Current.CancellationToken);

        IChatMessage captured = ingress.CapturedMessages.Should().ContainSingle().Subject;
        _ = captured.Sender.Designations.Should().Be(expectedDesignation);
    }

    [Fact]
    [Trait("Member", "DispatchAsync")]
    public async Task DispatchAsyncWhenChatterMatchesBroadcasterWithoutBadgeAssignsBroadcasterAndAppliesFallbacks()
    {
        RecordingChatIngress ingress = new();
        TwitchEventSubNotificationDispatcher dispatcher = new(chatIngress: ingress);
        Guid workspaceId = Guid.NewGuid();
        Guid eventMetadataMessageId = Guid.NewGuid();

        await dispatcher.DispatchAsync(
            workspaceId,
            PlatformEventOrigin.Primary,
            new EventSubEvent<TwitchChannelChatMessage>
            {
                Metadata = CreateMetadata(TwitchChannelChatMessage.Type, messageId: eventMetadataMessageId),
                Payload = new EventPayload<TwitchChannelChatMessage>
                {
                    Event = new TwitchChannelChatMessage
                    {
                        ChatterUserId = "1001",
                        ChatterUserName = "HostDisplay",
                        ChatMessage = new TwitchChannelChatBody { Text = "\u0001ACTION waves hello\u0001" },
                        Color = "   ",
                    },
                },
            },
            channelId: "1001",
            channelLogin: "hostlogin",
            cancellationToken: TestContext.Current.CancellationToken);

        IChatMessage captured = ingress.CapturedMessages.Should().ContainSingle().Subject;
        _ = captured.MessageId.Should().Be(eventMetadataMessageId.ToString("D"));
        _ = captured.RawText.Should().Be("waves hello");
        _ = captured.IsAction.Should().BeTrue();
        _ = captured.Channel.Should().BeEquivalentTo(new ChatChannel(workspaceId, "twitch", "1001", "hostlogin"));
        _ = captured.Sender.Should().BeEquivalentTo(new ChatUser(
            "twitch",
            "1001",
            "HostDisplay",
            "HostDisplay",
            PlatformUserDesignations.Broadcaster));
        _ = captured.Metadata.Should().BeEmpty();
    }

    [Fact]
    [Trait("Member", "DispatchAsync")]
    public async Task DispatchAsyncWhenChatterUserIdMissingUsesUnknownFallbackWithoutBroadcasterMatch()
    {
        RecordingChatIngress ingress = new();
        TwitchEventSubNotificationDispatcher dispatcher = new(chatIngress: ingress);

        await dispatcher.DispatchAsync(
            Guid.NewGuid(),
            PlatformEventOrigin.Primary,
            new EventSubEvent<TwitchChannelChatMessage>
            {
                Metadata = CreateMetadata(TwitchChannelChatMessage.Type),
                Payload = new EventPayload<TwitchChannelChatMessage>
                {
                    Event = new TwitchChannelChatMessage
                    {
                        BroadcasterUserId = "unknown",
                        ChatMessage = new TwitchChannelChatBody { Text = "Fallback check" },
                    },
                },
            },
            cancellationToken: TestContext.Current.CancellationToken);

        IChatMessage captured = ingress.CapturedMessages.Should().ContainSingle().Subject;
        _ = captured.Sender.PlatformUserId.Should().Be("unknown");
        _ = captured.Sender.Username.Should().Be("unknown");
        _ = captured.Sender.DisplayName.Should().Be("unknown");
        _ = captured.Sender.Designations.Should().Be(PlatformUserDesignations.None);
        _ = captured.Channel.ChannelName.Should().Be("unknown");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("\u0001ACTION \u0001")]
    [InlineData("\u0001ACTION    \u0001")]
    [Trait("Member", "DispatchAsync")]
    public async Task DispatchAsyncWhenChannelChatMessageTextIsNullWhitespaceOrEmptyActionIgnoresMessage(string? text)
    {
        RecordingChatIngress ingress = new();
        TwitchEventSubNotificationDispatcher dispatcher = new(chatIngress: ingress);

        await dispatcher.DispatchAsync(
            Guid.NewGuid(),
            PlatformEventOrigin.Primary,
            new EventSubEvent<TwitchChannelChatMessage>
            {
                Metadata = CreateMetadata(TwitchChannelChatMessage.Type),
                Payload = new EventPayload<TwitchChannelChatMessage>
                {
                    Event = new TwitchChannelChatMessage
                    {
                        BroadcasterUserId = "1001",
                        ChatterUserId = "2002",
                        ChatMessage = text is null ? null : new TwitchChannelChatBody { Text = text },
                    },
                },
            },
            cancellationToken: TestContext.Current.CancellationToken);

        _ = ingress.CapturedMessages.Should().BeEmpty();
    }

    [Fact]
    [Trait("Member", "DispatchAsync")]
    public async Task DispatchAsyncWhenChatIngressMissingLogsWarningAndCompletesCleanly()
    {
        RecordingLogger<TwitchEventSubNotificationDispatcher> logger = new();
        TwitchEventSubNotificationDispatcher dispatcher = new(logger: logger);

        await dispatcher.DispatchAsync(
            Guid.NewGuid(),
            PlatformEventOrigin.Primary,
            new EventSubEvent<TwitchChannelChatMessage>
            {
                Metadata = CreateMetadata(TwitchChannelChatMessage.Type),
                Payload = new EventPayload<TwitchChannelChatMessage>
                {
                    Event = new TwitchChannelChatMessage
                    {
                        BroadcasterUserId = "1001",
                        ChatterUserId = "2002",
                        ChatMessage = new TwitchChannelChatBody { Text = "Hello" },
                    },
                },
            },
            cancellationToken: TestContext.Current.CancellationToken);

        _ = logger.LoggedLevels.Should().Contain(LogLevel.Warning);
    }

    [Fact]
    [Trait("Member", "DispatchAsync")]
    public async Task DispatchAsyncWhenConstructedViaServiceProviderLazilyResolvesIngressAndForwardsSourceClusterEvent()
    {
        ServiceCollection services = new();
        IConfiguration configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Bootstrap:Node:Mode"] = nameof(NodeMode.Source),
                ["Bootstrap:Node:InstanceId"] = "twitch-source-0",
            })
            .Build();
        _ = services.AddLogging();
        _ = services.AddStreamActionsCore(configuration);
        _ = services.AddSingleton<TwitchEventSubNotificationDispatcher>();

        await using ServiceProvider provider = services.BuildServiceProvider();
        IEventBus eventBus = provider.GetRequiredService<IEventBus>();
        TwitchEventSubNotificationDispatcher dispatcher = provider.GetRequiredService<TwitchEventSubNotificationDispatcher>();

        TaskCompletionSource<ClusterInboundChatMessageEvent> clusterTcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
        using IDisposable sub = eventBus.Subscribe<ClusterInboundChatMessageEvent>((evt, cancellationToken) =>
        {
            _ = clusterTcs.TrySetResult(evt);
            return ValueTask.CompletedTask;
        });

        Guid workspaceId = Guid.NewGuid();
        Guid msgId = Guid.NewGuid();
        await dispatcher.DispatchAsync(
            workspaceId,
            PlatformEventOrigin.Primary,
            new EventSubEvent<TwitchChannelChatMessage>
            {
                Metadata = CreateMetadata(TwitchChannelChatMessage.Type),
                Payload = new EventPayload<TwitchChannelChatMessage>
                {
                    Event = new TwitchChannelChatMessage
                    {
                        BroadcasterUserId = "1001",
                        BroadcasterUserLogin = "host",
                        ChatterUserId = "2002",
                        ChatterUserLogin = "viewer",
                        ChatterUserName = "Viewer",
                        MessageId = msgId,
                        ChatMessage = new TwitchChannelChatBody { Text = "!hello" },
                        Badges = [new Badge { SetId = "moderator", Id = "1" }],
                    },
                },
            },
            cancellationToken: TestContext.Current.CancellationToken);

        ClusterInboundChatMessageEvent forwarded = await clusterTcs.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        _ = forwarded.WorkspaceId.Should().Be(workspaceId);
        _ = forwarded.PlatformId.Should().Be("twitch");
        _ = forwarded.MessageId.Should().Be(msgId.ToString("D"));
        _ = forwarded.SenderUserId.Should().Be("2002");
        _ = forwarded.SenderUsername.Should().Be("viewer");
        _ = forwarded.SenderDisplayName.Should().Be("Viewer");
        _ = forwarded.SenderRoles.Should().Contain("Moderator");
        _ = forwarded.ChannelId.Should().Be("1001");
        _ = forwarded.ChannelName.Should().Be("host");
        _ = forwarded.RawText.Should().Be("!hello");
        _ = forwarded.OriginInstanceId.Should().Be("twitch-source-0");
    }

    [Theory]
    [InlineData(TwitchSuspiciousUserMessage.LowTrustStatuses.ActiveMonitoring, "active_monitoring", TwitchSuspiciousUserMessage.BanEvasionEvaluations.Unknown, "unknown")]
    [InlineData(TwitchSuspiciousUserMessage.LowTrustStatuses.Restricted, "restricted", TwitchSuspiciousUserMessage.BanEvasionEvaluations.Possible, "possible")]
    [InlineData(TwitchSuspiciousUserMessage.LowTrustStatuses.Restricted, "restricted", TwitchSuspiciousUserMessage.BanEvasionEvaluations.Likely, "likely")]
    [Trait("Member", "DispatchAsync")]
    public async Task DispatchAsyncWhenSuspiciousUserMessageReceivedPublishesPlatformSuspiciousUserMessageEvent(
        TwitchSuspiciousUserMessage.LowTrustStatuses status,
        string expectedStatus,
        TwitchSuspiciousUserMessage.BanEvasionEvaluations evaluation,
        string expectedEvaluation)
    {
        using InMemoryEventBus eventBus = new(NullLogger<InMemoryEventBus>.Instance);
        TwitchEventSubNotificationDispatcher dispatcher = new(eventBus: eventBus);

        TaskCompletionSource<PlatformSuspiciousUserMessageEvent> tcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
        using IDisposable sub = eventBus.Subscribe<PlatformSuspiciousUserMessageEvent>((evt, cancellationToken) =>
        {
            _ = tcs.TrySetResult(evt);
            return ValueTask.CompletedTask;
        });

        Guid workspaceId = Guid.NewGuid();
        Guid msgId = Guid.NewGuid();
        DateTime occurredAt = new(2026, 6, 1, 14, 50, 0, DateTimeKind.Utc);

        await dispatcher.DispatchAsync(
            workspaceId,
            PlatformEventOrigin.Primary,
            new EventSubEvent<TwitchSuspiciousUserMessage>
            {
                Metadata = CreateMetadata(TwitchSuspiciousUserMessage.Type, occurredAt),
                Payload = new EventPayload<TwitchSuspiciousUserMessage>
                {
                    Event = new TwitchSuspiciousUserMessage
                    {
                        BroadcasterUserId = "1001",
                        UserId = "5005",
                        UserLogin = "suspect",
                        UserName = "Suspect",
                        LowTrustStatus = status,
                        BanEvasionEvaluation = evaluation,
                        Message = new SuspiciousUserMessage
                        {
                            MessageId = msgId,
                            Text = "Suspicious text",
                        },
                    },
                },
            },
            cancellationToken: TestContext.Current.CancellationToken);

        PlatformSuspiciousUserMessageEvent published = await tcs.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        _ = published.WorkspaceId.Should().Be(workspaceId);
        _ = published.PlatformId.Should().Be("twitch");
        _ = published.ChannelId.Should().Be("1001");
        _ = published.MessageId.Should().Be(msgId.ToString("D"));
        _ = published.RawText.Should().Be("Suspicious text");
        _ = published.LowTrustStatus.Should().Be(expectedStatus);
        _ = published.BanEvasionEvaluation.Should().Be(expectedEvaluation);
        _ = published.ReceivedAtUtc.Should().Be(new DateTimeOffset(occurredAt, TimeSpan.Zero));
        _ = published.Sender.Should().BeEquivalentTo(new ChatUser("twitch", "5005", "suspect", "Suspect", PlatformUserDesignations.None));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [Trait("Member", "DispatchAsync")]
    public async Task DispatchAsyncWhenSuspiciousUserMessageTextIsNullOrWhitespaceIgnoresEvent(string? text)
    {
        using InMemoryEventBus eventBus = new(NullLogger<InMemoryEventBus>.Instance);
        TwitchEventSubNotificationDispatcher dispatcher = new(eventBus: eventBus);
        int count = 0;

        using IDisposable sub = eventBus.Subscribe<PlatformSuspiciousUserMessageEvent>((evt, cancellationToken) =>
        {
            _ = Interlocked.Increment(ref count);
            return ValueTask.CompletedTask;
        });

        await dispatcher.DispatchAsync(
            Guid.NewGuid(),
            PlatformEventOrigin.Primary,
            new EventSubEvent<TwitchSuspiciousUserMessage>
            {
                Metadata = CreateMetadata(TwitchSuspiciousUserMessage.Type),
                Payload = new EventPayload<TwitchSuspiciousUserMessage>
                {
                    Event = new TwitchSuspiciousUserMessage
                    {
                        BroadcasterUserId = "1001",
                        UserId = "5005",
                        Message = text is null ? null : new SuspiciousUserMessage { Text = text },
                    },
                },
            },
            cancellationToken: TestContext.Current.CancellationToken);

        _ = count.Should().Be(0);
    }

    [Fact]
    [Trait("Member", "DispatchAsync")]
    public async Task DispatchAsyncWhenCharityCampaignDonateReceivedNormalizesMinorUnitAmountAndMetadata()
    {
        RecordingCoordinator coordinator = new();
        TwitchEventSubNotificationDispatcher dispatcher = new(coordinator);
        Guid workspaceId = Guid.NewGuid();

        await dispatcher.DispatchAsync(
            workspaceId,
            PlatformEventOrigin.Primary,
            new EventSubEvent<TwitchCharityDonate>
            {
                Metadata = CreateMetadata(TwitchCharityDonate.Type),
                Payload = new EventPayload<TwitchCharityDonate>
                {
                    Event = new TwitchCharityDonate
                    {
                        Id = "don-1",
                        CampaignId = "camp-42",
                        BroadcasterUserId = "1001",
                        BroadcasterUserLogin = "host",
                        UserId = "2002",
                        UserLogin = "generous",
                        UserName = "GenerousDonor",
                        CharityName = "StreamAid",
                        Amount = new TwitchCharityAmount { Value = 2500, DecimalPlaces = 2, Currency = "usd" },
                    },
                },
            },
            cancellationToken: TestContext.Current.CancellationToken);

        NormalizedPlatformEvent evt = coordinator.CapturedEvents.Should().ContainSingle().Subject;
        _ = evt.EventType.Should().Be("core.stream.charity_donation");
        _ = evt.ActorUserId.Should().Be("2002");
        _ = evt.ActorLogin.Should().Be("generous");
        _ = evt.ActorDisplayName.Should().Be("GenerousDonor");
        _ = evt.Metadata!["provider"].Should().Be("twitch");
        _ = evt.Metadata["campaignId"].Should().Be("camp-42");
        _ = evt.Metadata["charityName"].Should().Be("StreamAid");
        _ = evt.Metadata["donorName"].Should().Be("GenerousDonor");
        _ = evt.Metadata["amount"].Should().Be("25.00");
        _ = evt.Metadata["currency"].Should().Be("USD");
        _ = evt.Metadata["formattedAmount"].Should().Be("25.00 USD");
    }

    [Theory]
    [Trait("Member", "DispatchAsync")]
    [InlineData(1000, 0, "jpy", "1000", "JPY", "1000 JPY")]
    [InlineData(1234, 3, "bhd", "1.234", "BHD", "1.234 BHD")]
    public async Task DispatchAsyncWhenCharityDonateUsesNonTwoDecimalCurrencyConvertsAccurately(
        int minorValue,
        int decimalPlaces,
        string currency,
        string expectedAmount,
        string expectedCurrency,
        string expectedFormatted)
    {
        RecordingCoordinator coordinator = new();
        TwitchEventSubNotificationDispatcher dispatcher = new(coordinator);

        await dispatcher.DispatchAsync(
            Guid.NewGuid(),
            PlatformEventOrigin.Primary,
            new EventSubEvent<TwitchCharityDonate>
            {
                Metadata = CreateMetadata(TwitchCharityDonate.Type),
                Payload = new EventPayload<TwitchCharityDonate>
                {
                    Event = new TwitchCharityDonate
                    {
                        CampaignId = "camp-99",
                        BroadcasterUserId = "1001",
                        BroadcasterUserLogin = "host",
                        UserId = "2003",
                        UserLogin = "donor",
                        CharityName = "WorldHelp",
                        Amount = new TwitchCharityAmount { Value = minorValue, DecimalPlaces = decimalPlaces, Currency = currency },
                    },
                },
            },
            cancellationToken: TestContext.Current.CancellationToken);

        NormalizedPlatformEvent evt = coordinator.CapturedEvents.Should().ContainSingle().Subject;
        _ = evt.Metadata!["amount"].Should().Be(expectedAmount);
        _ = evt.Metadata["currency"].Should().Be(expectedCurrency);
        _ = evt.Metadata["formattedAmount"].Should().Be(expectedFormatted);
        _ = evt.Metadata["donorName"].Should().Be("donor");
    }

    [Fact]
    [Trait("Member", "DispatchAsync")]
    public async Task DispatchAsyncWhenCharityCampaignStartProgressAndStopReceivedNormalizesEventsAndGoals()
    {
        RecordingCoordinator coordinator = new();
        TwitchEventSubNotificationDispatcher dispatcher = new(coordinator);
        Guid workspaceId = Guid.NewGuid();
        DateTime startedAt = new(2026, 6, 1, 10, 0, 0, DateTimeKind.Utc);
        DateTime stoppedAt = new(2026, 6, 1, 14, 0, 0, DateTimeKind.Utc);

        await dispatcher.DispatchAsync(
            workspaceId,
            PlatformEventOrigin.Primary,
            new EventSubEvent<TwitchCharityCampaignStart>
            {
                Metadata = CreateMetadata(TwitchCharityCampaignStart.Type),
                Payload = new EventPayload<TwitchCharityCampaignStart>
                {
                    Event = new TwitchCharityCampaignStart
                    {
                        Id = "camp-77",
                        BroadcasterUserId = "1001",
                        BroadcasterUserLogin = "host",
                        CharityName = "CleanWater",
                        CurrentAmount = new TwitchCharityAmount { Value = 0, DecimalPlaces = 2, Currency = "USD" },
                        TargetAmount = new TwitchCharityAmount { Value = 100000, DecimalPlaces = 2, Currency = "USD" },
                        StartedAt = startedAt,
                    },
                },
            },
            cancellationToken: TestContext.Current.CancellationToken);

        await dispatcher.DispatchAsync(
            workspaceId,
            PlatformEventOrigin.Primary,
            new EventSubEvent<TwitchCharityCampaignProgress>
            {
                Metadata = CreateMetadata(TwitchCharityCampaignProgress.Type),
                Payload = new EventPayload<TwitchCharityCampaignProgress>
                {
                    Event = new TwitchCharityCampaignProgress
                    {
                        Id = "camp-77",
                        BroadcasterUserId = "1001",
                        BroadcasterUserLogin = "host",
                        CharityName = "CleanWater",
                        CurrentAmount = new TwitchCharityAmount { Value = 25050, DecimalPlaces = 2, Currency = "USD" },
                        TargetAmount = new TwitchCharityAmount { Value = 100000, DecimalPlaces = 2, Currency = "USD" },
                    },
                },
            },
            cancellationToken: TestContext.Current.CancellationToken);

        await dispatcher.DispatchAsync(
            workspaceId,
            PlatformEventOrigin.Primary,
            new EventSubEvent<TwitchCharityCampaignStop>
            {
                Metadata = CreateMetadata(TwitchCharityCampaignStop.Type),
                Payload = new EventPayload<TwitchCharityCampaignStop>
                {
                    Event = new TwitchCharityCampaignStop
                    {
                        Id = "camp-77",
                        BroadcasterUserId = "1001",
                        BroadcasterUserLogin = "host",
                        CharityName = "CleanWater",
                        CurrentAmount = new TwitchCharityAmount { Value = 100000, DecimalPlaces = 2, Currency = "USD" },
                        TargetAmount = new TwitchCharityAmount { Value = 100000, DecimalPlaces = 2, Currency = "USD" },
                        StoppedAt = stoppedAt,
                    },
                },
            },
            cancellationToken: TestContext.Current.CancellationToken);

        _ = coordinator.CapturedEvents.Should().HaveCount(3);

        NormalizedPlatformEvent start = coordinator.CapturedEvents[0];
        _ = start.EventType.Should().Be(TwitchCharityCampaignStart.Type);
        _ = start.OccurredAtUtc.Should().Be(new DateTimeOffset(startedAt, TimeSpan.Zero));
        _ = start.Metadata!["provider"].Should().Be("twitch");
        _ = start.Metadata["campaignId"].Should().Be("camp-77");
        _ = start.Metadata["currentAmount"].Should().Be("0.00");
        _ = start.Metadata["targetAmount"].Should().Be("1000.00");

        NormalizedPlatformEvent progress = coordinator.CapturedEvents[1];
        _ = progress.EventType.Should().Be("core.stream.charity_milestone");
        _ = progress.Metadata!["charityName"].Should().Be("CleanWater");
        _ = progress.Metadata["currentAmount"].Should().Be("250.50");
        _ = progress.Metadata["targetAmount"].Should().Be("1000.00");
        _ = progress.Metadata["formattedAmount"].Should().Be("250.50 USD");

        NormalizedPlatformEvent stop = coordinator.CapturedEvents[2];
        _ = stop.EventType.Should().Be(TwitchCharityCampaignStop.Type);
        _ = stop.OccurredAtUtc.Should().Be(new DateTimeOffset(stoppedAt, TimeSpan.Zero));
        _ = stop.Metadata!["currentAmount"].Should().Be("1000.00");
        _ = stop.Metadata["targetAmount"].Should().Be("1000.00");
    }

    [Fact]
    [Trait("Member", "DispatchAsync")]
    public async Task DispatchAsyncWhenSuspiciousUserMessageAndEventBusNullReturnsCleanly()
    {
        TwitchEventSubNotificationDispatcher dispatcher = new();

        await dispatcher.DispatchAsync(
            Guid.NewGuid(),
            PlatformEventOrigin.Primary,
            new EventSubEvent<TwitchSuspiciousUserMessage>
            {
                Metadata = CreateMetadata(TwitchSuspiciousUserMessage.Type),
                Payload = new EventPayload<TwitchSuspiciousUserMessage>
                {
                    Event = new TwitchSuspiciousUserMessage
                    {
                        BroadcasterUserId = "1001",
                        UserId = "5005",
                        Message = new SuspiciousUserMessage { Text = "Flagged message" },
                    },
                },
            },
            cancellationToken: TestContext.Current.CancellationToken);
    }

    #endregion DispatchAsync

    #region Helpers

    private static EventMetadata CreateMetadata(
        string subscriptionType,
        DateTime? timestamp = null,
        Guid? messageId = null) => new()
        {
            MessageId = messageId ?? Guid.NewGuid(),
            MessageType = EventMetadata.MessageTypes.Notification,
            MessageTimestamp = timestamp ?? new DateTime(2026, 6, 1, 12, 0, 0, DateTimeKind.Utc),
            SubscriptionType = subscriptionType,
        };

    private sealed class RecordingCoordinator : IPlatformEventCoordinator
    {
        public List<NormalizedPlatformEvent> CapturedEvents { get; } = [];

        public ValueTask<PlatformEventProcessingResult> ProcessEventAsync(
            NormalizedPlatformEvent platformEvent,
            CancellationToken cancellationToken = default)
        {
            this.CapturedEvents.Add(platformEvent);
            return ValueTask.FromResult(new PlatformEventProcessingResult(Accepted: true));
        }
    }

    private sealed class RecordingChatIngress : IInboundChatMessageIngress
    {
        public List<IChatMessage> CapturedMessages { get; } = [];

        public ValueTask ProcessInboundMessageAsync(
            IChatMessage message,
            string? currentGame = null,
            string? currentTitle = null,
            CancellationToken cancellationToken = default)
        {
            this.CapturedMessages.Add(message);
            return ValueTask.CompletedTask;
        }
    }

    private sealed class RecordingLogger<T> : ILogger<T>
    {
        public List<LogLevel> LoggedLevels { get; } = [];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter) =>
            this.LoggedLevels.Add(logLevel);
    }

    #endregion Helpers
}
