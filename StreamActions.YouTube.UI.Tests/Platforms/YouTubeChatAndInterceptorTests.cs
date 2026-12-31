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
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using StreamActions.Abstractions.Events;
using StreamActions.Abstractions.Messaging;
using StreamActions.Abstractions.Platforms;
using StreamActions.Abstractions.Plugins;
using StreamActions.YouTube.Api.Channels;
using StreamActions.YouTube.Api.Common;
using StreamActions.YouTube.Api.LatestVideos;
using StreamActions.YouTube.Api.LiveChatMessages;
using StreamActions.YouTube.Api.LiveChatMessages.Objects;
using StreamActions.YouTube.Api.Videos;
using StreamActions.YouTube.Api.Videos.Objects;
using StreamActions.YouTube.UI.Abstractions;
using StreamActions.YouTube.UI.Actions;
using StreamActions.YouTube.UI.Platforms;
using StreamActions.YouTube.UI.Plugins;
using StreamActions.YouTube.UI.Services;
using StreamActions.YouTube.UI.Tests.TestDoubles;
using System.Net;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Xunit;
using XunitTestContext = Xunit.TestContext;

namespace StreamActions.YouTube.UI.Tests.Platforms;

/// <summary>
/// Tests for <see cref="YouTubeChatPlatform"/>, <see cref="YouTubeLiveChatEventNormalizer"/>,
/// and <see cref="YouTubeOutboundChatInterceptor"/>.
/// </summary>
public sealed class YouTubeChatAndInterceptorTests
{
    #region YouTubeLiveChatEventNormalizer

    [Fact]
    [Trait("Member", "ProcessMessageAsync")]
    public async Task NormalizerMapsTextChatRolesSuperChatSuperStickerAndMembershipEvents()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        Guid workspaceId = Guid.NewGuid();
        FakeTimeProvider timeProvider = new(new DateTimeOffset(2026, 6, 15, 20, 0, 0, TimeSpan.Zero));
        RecordingInboundChatIngress chatIngress = new();
        RecordingPlatformEventCoordinator eventCoordinator = new();
        YouTubeLiveChatEventNormalizer normalizer = new(chatIngress, eventCoordinator, timeProvider);

        // 1. textMessageEvent -> ChatMessage with Broadcaster/Mod/Subscriber/VIP roles
        await normalizer.ProcessMessageAsync(
            workspaceId,
            "UC-chan",
            "@streamer",
            new LiveChatMessage
            {
                Id = "msg-text-1",
                Snippet = new LiveChatMessageSnippet
                {
                    Type = LiveChatMessageTypes.TextMessageEvent,
                    LiveChatId = "chat-1",
                    TextMessageDetails = new LiveChatTextMessageDetails { MessageText = "Hello YouTube!" },
                },
                AuthorDetails = new LiveChatMessageAuthorDetails
                {
                    ChannelId = "UC-author-1",
                    DisplayName = "ModViewer",
                    ChannelUrl = new Uri("https://www.youtube.com/@modviewer"),
                    IsChatOwner = true,
                    IsChatModerator = true,
                    IsChatSponsor = true,
                    IsVerified = true,
                },
            },
            currentGame: "Just Chatting",
            currentTitle: "Stream Title",
            cancellationToken: ct);

        _ = chatIngress.Messages.Should().ContainSingle();
        (IChatMessage inbound, string? game, string? title) = chatIngress.Messages[0];
        _ = inbound.PlatformId.Should().Be("youtube");
        _ = inbound.RawText.Should().Be("Hello YouTube!");
        _ = inbound.Sender.Username.Should().Be("@modviewer");
        _ = inbound.Sender.Designations.Should().HaveFlag(PlatformUserDesignations.Broadcaster);
        _ = inbound.Sender.Designations.Should().HaveFlag(PlatformUserDesignations.Moderator);
        _ = inbound.Sender.Designations.Should().HaveFlag(PlatformUserDesignations.Subscriber);
        _ = inbound.Sender.Designations.Should().HaveFlag(PlatformUserDesignations.Vip);
        _ = game.Should().Be("Just Chatting");
        _ = title.Should().Be("Stream Title");

        // 2. superChatEvent -> tip
        await normalizer.ProcessMessageAsync(
            workspaceId,
            "UC-chan",
            "@streamer",
            new LiveChatMessage
            {
                Id = "msg-sc-1",
                Snippet = new LiveChatMessageSnippet
                {
                    Type = LiveChatMessageTypes.SuperChatEvent,
                    SuperChatDetails = new LiveChatSuperChatDetails
                    {
                        AmountMicros = 5_250_000,
                        Currency = "USD",
                        Tier = 3,
                        UserComment = "Keep it up!",
                    },
                },
                AuthorDetails = new LiveChatMessageAuthorDetails { ChannelId = "UC-supporter", DisplayName = "Supporter" },
            },
            cancellationToken: ct);

        // 3. superStickerEvent -> tip
        await normalizer.ProcessMessageAsync(
            workspaceId,
            "UC-chan",
            "@streamer",
            new LiveChatMessage
            {
                Id = "msg-ss-1",
                Snippet = new LiveChatMessageSnippet
                {
                    Type = LiveChatMessageTypes.SuperStickerEvent,
                    SuperStickerDetails = new LiveChatSuperStickerDetails
                    {
                        AmountMicros = 2_000_000,
                        Currency = "EUR",
                        Tier = 2,
                        SuperStickerMetadata = new SuperStickerMetadata { StickerId = "stk-1", AltText = "GG Sticker" },
                    },
                },
                AuthorDetails = new LiveChatMessageAuthorDetails { ChannelId = "UC-sticker", DisplayName = "StickerFan" },
            },
            cancellationToken: ct);

        // 4. newSponsorEvent -> subscribe
        await normalizer.ProcessMessageAsync(
            workspaceId,
            "UC-chan",
            "@streamer",
            new LiveChatMessage
            {
                Id = "msg-sub-1",
                Snippet = new LiveChatMessageSnippet
                {
                    Type = LiveChatMessageTypes.NewSponsorEvent,
                    NewSponsorDetails = new LiveChatNewSponsorDetails { MemberLevelName = "Tier 2 VIP", IsUpgrade = true },
                },
                AuthorDetails = new LiveChatMessageAuthorDetails { ChannelId = "UC-newmem", DisplayName = "NewMember" },
            },
            cancellationToken: ct);

        // 5. memberMilestoneChatEvent -> resub
        await normalizer.ProcessMessageAsync(
            workspaceId,
            "UC-chan",
            "@streamer",
            new LiveChatMessage
            {
                Id = "msg-resub-1",
                Snippet = new LiveChatMessageSnippet
                {
                    Type = LiveChatMessageTypes.MemberMilestoneChatEvent,
                    MemberMilestoneChatDetails = new LiveChatMemberMilestoneChatDetails { MemberLevelName = "Tier 3 Legend", MemberMonth = 12, UserComment = "One year!" },
                },
                AuthorDetails = new LiveChatMessageAuthorDetails { ChannelId = "UC-resub", DisplayName = "OldMember" },
            },
            cancellationToken: ct);

        // 6. membershipGiftingEvent -> gift_sub
        await normalizer.ProcessMessageAsync(
            workspaceId,
            "UC-chan",
            "@streamer",
            new LiveChatMessage
            {
                Id = "msg-gift-1",
                Snippet = new LiveChatMessageSnippet
                {
                    Type = LiveChatMessageTypes.MembershipGiftingEvent,
                    MembershipGiftingDetails = new LiveChatMembershipGiftingDetails { GiftMembershipsCount = 5, GiftMembershipsLevelName = "Tier 1" },
                },
                AuthorDetails = new LiveChatMessageAuthorDetails { ChannelId = "UC-gifter", DisplayName = "Gifter" },
            },
            cancellationToken: ct);

        // 7. giftMembershipReceivedEvent -> gift_sub (recipient)
        await normalizer.ProcessMessageAsync(
            workspaceId,
            "UC-chan",
            "@streamer",
            new LiveChatMessage
            {
                Id = "msg-giftrec-1",
                Snippet = new LiveChatMessageSnippet
                {
                    Type = LiveChatMessageTypes.GiftMembershipReceivedEvent,
                    GiftMembershipReceivedDetails = new LiveChatGiftMembershipReceivedDetails
                    {
                        GifterChannelId = "UC-gifter",
                        MemberLevelName = "Tier 1",
                        AssociatedMembershipGiftingMessageId = "msg-gift-1",
                    },
                },
                AuthorDetails = new LiveChatMessageAuthorDetails { ChannelId = "UC-recipient", DisplayName = "LuckyViewer" },
            },
            cancellationToken: ct);

        _ = eventCoordinator.Events.Should().HaveCount(6);

        NormalizedPlatformEvent sc = eventCoordinator.Events[0];
        _ = sc.EventType.Should().Be("tip");
        _ = sc.Metadata!["amount"].Should().Be("5.25");
        _ = sc.Metadata["currency"].Should().Be("USD");
        _ = sc.Metadata["tipKind"].Should().Be("super_chat");

        NormalizedPlatformEvent ss = eventCoordinator.Events[1];
        _ = ss.EventType.Should().Be("tip");
        _ = ss.Metadata!["amount"].Should().Be("2");
        _ = ss.Metadata["tipKind"].Should().Be("super_sticker");

        NormalizedPlatformEvent sub = eventCoordinator.Events[2];
        _ = sub.EventType.Should().Be("subscribe");
        _ = sub.Metadata!["tier"].Should().Be("2000");
        _ = sub.Metadata["isUpgrade"].Should().Be("true");

        NormalizedPlatformEvent resub = eventCoordinator.Events[3];
        _ = resub.EventType.Should().Be("resub");
        _ = resub.Metadata!["tier"].Should().Be("3000");
        _ = resub.Metadata["cumulativeMonths"].Should().Be("12");

        NormalizedPlatformEvent gift = eventCoordinator.Events[4];
        _ = gift.EventType.Should().Be("gift_sub");
        _ = gift.Metadata!["total"].Should().Be("5");
        _ = gift.Metadata["gift_count"].Should().Be("5");

        NormalizedPlatformEvent giftRec = eventCoordinator.Events[5];
        _ = giftRec.EventType.Should().Be("gift_sub");
        _ = giftRec.ActorUserId.Should().Be("UC-gifter");
        _ = giftRec.TargetUserId.Should().Be("UC-recipient");
        _ = giftRec.Metadata!["isRecipient"].Should().Be("true");
        _ = giftRec.Metadata["total"].Should().Be("1");
    }

    #endregion YouTubeLiveChatEventNormalizer

    #region YouTubeChatPlatform

    [Fact]
    [Trait("Member", "SendMessageAsync")]
    public async Task ChatPlatformCapabilitiesShardGatingStreamLoopAndRestOperationsWork()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        Guid ownedWorkspace = Guid.NewGuid();
        Guid unownedWorkspace = Guid.NewGuid();
        FakeTimeProvider timeProvider = new(new DateTimeOffset(2026, 6, 15, 20, 0, 0, TimeSpan.Zero));
        YouTubeQuotaBudgetService quotaService = new(new YouTubePluginOptions(), timeProvider);
        RecordingInboundChatIngress chatIngress = new();
        RecordingPlatformEventCoordinator eventCoordinator = new();
        YouTubeLiveChatEventNormalizer normalizer = new(chatIngress, eventCoordinator, timeProvider);

        KestrelMockServer mockServer = await KestrelMockServer.StartAsync(async (ctx, _) =>
        {
            if (ctx.Request.Path == "/liveChat/messages" && ctx.Request.Method == "DELETE")
            {
                ctx.Response.StatusCode = StatusCodes.Status204NoContent;
                return;
            }

            if (ctx.Request.Path == "/liveChat/messages" && ctx.Request.Method == "POST")
            {
                ctx.Response.StatusCode = StatusCodes.Status200OK;
                await ctx.Response.WriteAsync(JsonSerializer.Serialize(new { id = "sent-msg-1" })).ConfigureAwait(false);
                return;
            }

            if (ctx.Request.Path == "/liveChat/bans" && ctx.Request.Method == "POST")
            {
                ctx.Response.StatusCode = StatusCodes.Status200OK;
                await ctx.Response.WriteAsync(JsonSerializer.Serialize(new { id = "ban-1" })).ConfigureAwait(false);
                return;
            }

            ctx.Response.StatusCode = StatusCodes.Status404NotFound;
        }, ct);
        await using (mockServer.ConfigureAwait(true))
        {
            StubPlatformSessionCredentialProvider credentialProvider = CreateCredentialProvider(ownedWorkspace, timeProvider);
            YouTubeWorkspaceSessionProvider sessionProvider = new(credentialProvider, quotaService, timeProvider, mockServer.BaseUri);

            TaskCompletionSource<bool> messageDeliveredTcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
            YouTubeChatPlatform platform = new(
                sessionProvider,
                normalizer,
                streamFactory: (_, _, token) => YieldSingleMessageAsync(messageDeliveredTcs, token),
                nodeTopology: new TestNodeTopology(NodeMode.Source),
                shardRouter: new TestWorkspaceShardRouter(id => id == ownedWorkspace));

            _ = platform.PlatformId.Should().Be("youtube");
            _ = platform.DisplayName.Should().Be("YouTube Live");
            _ = platform.MaxMessageLength.Should().Be(200);
            _ = platform.SupportsDuplicateMessagesAsNonModerator.Should().BeFalse();
            _ = platform.SupportsNativeWarnings.Should().BeFalse();
            _ = platform.Capabilities.Should().HaveFlag(PlatformCapabilities.SlashCommands);
            _ = platform.Capabilities.Should().HaveFlag(PlatformCapabilities.Moderation);
            _ = platform.Capabilities.Should().HaveFlag(PlatformCapabilities.Streaming);

            // Shard gating skips unowned workspace.
            await platform.ConnectWorkspaceAsync(unownedWorkspace, ct);
            _ = platform.IsWorkspaceConnected(unownedWorkspace).Should().BeFalse();

            await platform.ConnectWorkspaceAsync(ownedWorkspace, ct);
            _ = platform.IsWorkspaceConnected(ownedWorkspace).Should().BeTrue();

            await platform.StartListeningAsync(ownedWorkspace, "chat-live-1", "UC-chan", "@streamer", cancellationToken: ct);
            _ = await messageDeliveredTcs.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);
            _ = platform.IsListening(ownedWorkspace).Should().BeTrue();
            _ = platform.GetActiveLiveChatId(ownedWorkspace).Should().Be("chat-live-1");

            await platform.SendMessageAsync(ownedWorkspace, "UC-chan", "Hello chat!", cancellationToken: ct);
            await platform.TimeoutUserAsync(ownedWorkspace, "UC-chan", "UC-baduser", TimeSpan.FromSeconds(120), cancellationToken: ct);
            await platform.BanUserAsync(ownedWorkspace, "UC-chan", "UC-spammer", cancellationToken: ct);
            await platform.DeleteMessageAsync(ownedWorkspace, "UC-chan", "msg-del-1", ct);

            _ = mockServer.Requests.Should().Contain(static r => r.Method == "POST" && r.Path == "/liveChat/messages" && r.Body.Contains("Hello chat!", StringComparison.Ordinal));
            _ = mockServer.Requests.Should().Contain(static r => r.Method == "POST" && r.Path == "/liveChat/bans" && r.Body.Contains("temporary", StringComparison.Ordinal));
            _ = mockServer.Requests.Should().Contain(static r => r.Method == "POST" && r.Path == "/liveChat/bans" && r.Body.Contains("permanent", StringComparison.Ordinal));
            _ = mockServer.Requests.Should().Contain(static r => r.Method == "DELETE" && r.Path == "/liveChat/messages");

            await platform.DisconnectWorkspaceAsync(ownedWorkspace, ct);
            _ = platform.IsListening(ownedWorkspace).Should().BeFalse();
            await platform.DisposeAsync();
        }
    }

    [Fact]
    [Trait("Member", "StartListeningAsync")]
    public async Task StartListeningAsyncDynamicLeaseInitiallyUnownedConnectsOnSourceAcquireAndIgnoresSinkRole()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        Guid workspaceId = Guid.NewGuid();
        FakeTimeProvider timeProvider = new(new DateTimeOffset(2026, 6, 15, 20, 0, 0, TimeSpan.Zero));
        YouTubeQuotaBudgetService quotaService = new(new YouTubePluginOptions(), timeProvider);
        StubPlatformSessionCredentialProvider credentialProvider = CreateCredentialProvider(workspaceId, timeProvider);
        YouTubeWorkspaceSessionProvider sessionProvider = new(credentialProvider, quotaService, timeProvider);
        YouTubeLiveChatEventNormalizer normalizer = new(new RecordingInboundChatIngress(), new RecordingPlatformEventCoordinator(), timeProvider);
        MutablePartitionLeaseCoordinator leaseCoordinator = new();
        BucketWorkspaceShardRouter shardRouter = new(leaseCoordinator, _ => 3);

        int streamStarts = 0;
        TaskCompletionSource<bool> startedTcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
        YouTubeChatPlatform platform = new(
            sessionProvider,
            normalizer,
            streamFactory: (_, _, token) =>
            {
                _ = Interlocked.Increment(ref streamStarts);
                return WaitUntilCancelledAsync(startedTcs, cancelledTcs: null, token);
            },
            nodeTopology: new TestNodeTopology(NodeMode.Source),
            shardRouter: shardRouter,
            partitionLeaseCoordinator: leaseCoordinator);
        await using (platform.ConfigureAwait(true))
        {
            await platform.ConnectWorkspaceAsync(workspaceId, ct);
            await platform.StartListeningAsync(workspaceId, "chat-dyn-1", "UC-chan", "@streamer", cancellationToken: ct);

            _ = platform.IsWorkspaceConnected(workspaceId).Should().BeFalse("the workspace bucket is initially unowned");
            _ = platform.IsListening(workspaceId).Should().BeFalse("the gRPC listener must not start before bucket ownership is acquired");
            _ = Volatile.Read(ref streamStarts).Should().Be(0);

            leaseCoordinator.SetOwnedBuckets("sink", [3]);
            _ = platform.IsWorkspaceConnected(workspaceId).Should().BeFalse("sink ownership changes must be ignored by source platforms");
            _ = platform.IsListening(workspaceId).Should().BeFalse("sink ownership changes must not start gRPC listeners");
            _ = Volatile.Read(ref streamStarts).Should().Be(0);

            leaseCoordinator.SetOwnedBuckets("source", [3]);
            _ = await startedTcs.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);

            _ = platform.IsWorkspaceConnected(workspaceId).Should().BeTrue();
            _ = platform.IsListening(workspaceId).Should().BeTrue();
            _ = platform.GetActiveLiveChatId(workspaceId).Should().Be("chat-dyn-1");
            _ = Volatile.Read(ref streamStarts).Should().Be(1);
        }
    }

    [Fact]
    [Trait("Member", "StopListeningAsync")]
    public async Task OwnershipChangedDynamicLeaseReleaseStopsActiveListenerAndUnregistersResolver()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        Guid workspaceId = Guid.NewGuid();
        FakeTimeProvider timeProvider = new(new DateTimeOffset(2026, 6, 15, 20, 0, 0, TimeSpan.Zero));
        YouTubeQuotaBudgetService quotaService = new(new YouTubePluginOptions(), timeProvider);
        StubPlatformSessionCredentialProvider credentialProvider = CreateCredentialProvider(workspaceId, timeProvider);
        YouTubeWorkspaceSessionProvider sessionProvider = new(credentialProvider, quotaService, timeProvider);
        YouTubeLiveChatEventNormalizer normalizer = new(new RecordingInboundChatIngress(), new RecordingPlatformEventCoordinator(), timeProvider);

        MutablePartitionLeaseCoordinator listenerCoordinator = new();
        listenerCoordinator.SetOwnedBuckets("source", [5]);
        BucketWorkspaceShardRouter listenerRouter = new(listenerCoordinator, _ => 5);
        TaskCompletionSource<bool> startedTcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource<bool> cancelledTcs = new(TaskCreationOptions.RunContinuationsAsynchronously);

        YouTubeChatPlatform listenerPlatform = new(
            sessionProvider,
            normalizer,
            streamFactory: (_, _, token) => WaitUntilCancelledAsync(startedTcs, cancelledTcs, token),
            nodeTopology: new TestNodeTopology(NodeMode.Source),
            shardRouter: listenerRouter,
            partitionLeaseCoordinator: listenerCoordinator);
        await using (listenerPlatform.ConfigureAwait(true))
        {
            await listenerPlatform.ConnectWorkspaceAsync(workspaceId, ct);
            await listenerPlatform.StartListeningAsync(workspaceId, "chat-dyn-2", "UC-chan", "@streamer", cancellationToken: ct);
            _ = await startedTcs.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);
            _ = listenerPlatform.IsListening(workspaceId).Should().BeTrue();

            listenerCoordinator.SetOwnedBuckets("source", []);
            _ = await cancelledTcs.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);

            _ = listenerPlatform.IsWorkspaceConnected(workspaceId).Should().BeFalse();
            _ = listenerPlatform.IsListening(workspaceId).Should().BeFalse();
        }

        MutablePartitionLeaseCoordinator resolverCoordinator = new();
        BucketWorkspaceShardRouter resolverRouter = new(resolverCoordinator, _ => 5);
        RecordingBroadcastResolver recordingResolver = new();
        ServiceCollection services = new();
        _ = services.AddSingleton<IYouTubeBroadcastResolver>(recordingResolver);
        ServiceProvider provider = services.BuildServiceProvider();
        await using (provider.ConfigureAwait(true))
        {
            YouTubeChatPlatform diPlatform = new(
                provider.GetRequiredService<IServiceScopeFactory>(),
                normalizer,
                nodeTopology: new TestNodeTopology(NodeMode.Source),
                shardRouter: resolverRouter,
                partitionLeaseCoordinator: resolverCoordinator);
            await using (diPlatform.ConfigureAwait(true))
            {
                await diPlatform.ConnectWorkspaceAsync(workspaceId, ct);
                _ = recordingResolver.RegisterCount.Should().Be(0);

                resolverCoordinator.SetOwnedBuckets("source", [5]);
                _ = await recordingResolver.FirstRegisterTcs.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);
                _ = diPlatform.IsWorkspaceConnected(workspaceId).Should().BeTrue();

                resolverCoordinator.SetOwnedBuckets("source", []);
                _ = await recordingResolver.UnregisterTcs.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);
                _ = diPlatform.IsWorkspaceConnected(workspaceId).Should().BeFalse();

                resolverCoordinator.SetOwnedBuckets("source", [5]);
                _ = await recordingResolver.SecondRegisterTcs.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);
                _ = diPlatform.IsWorkspaceConnected(workspaceId).Should().BeTrue();
                _ = recordingResolver.RegisterCount.Should().Be(2);
                _ = recordingResolver.UnregisterCount.Should().Be(1);
            }
        }
    }

    [Fact]
    [Trait("Member", "DisposeAsync")]
    public async Task DisposeAsyncDynamicLeaseSourceUnsubscribesFromOwnershipChangedAndSinkDoesNotSubscribe()
    {
        FakeTimeProvider timeProvider = new(new DateTimeOffset(2026, 6, 15, 20, 0, 0, TimeSpan.Zero));
        YouTubeQuotaBudgetService quotaService = new(new YouTubePluginOptions(), timeProvider);
        YouTubeWorkspaceSessionProvider sessionProvider = new(new StubPlatformSessionCredentialProvider(), quotaService, timeProvider);
        YouTubeLiveChatEventNormalizer normalizer = new(new RecordingInboundChatIngress(), new RecordingPlatformEventCoordinator(), timeProvider);
        MutablePartitionLeaseCoordinator leaseCoordinator = new();
        BucketWorkspaceShardRouter shardRouter = new(leaseCoordinator, _ => 1);

        YouTubeChatPlatform sinkPlatform = new(
            sessionProvider,
            normalizer,
            nodeTopology: new TestNodeTopology(NodeMode.Sink),
            shardRouter: shardRouter,
            partitionLeaseCoordinator: leaseCoordinator);
        await using (sinkPlatform.ConfigureAwait(true))
        {
            _ = leaseCoordinator.SubscriberCount.Should().Be(0, "nodes that do not run platform sources must not subscribe");
        }

        YouTubeChatPlatform sourcePlatform = new(
            sessionProvider,
            normalizer,
            nodeTopology: new TestNodeTopology(NodeMode.Source),
            shardRouter: shardRouter,
            partitionLeaseCoordinator: leaseCoordinator);
        _ = leaseCoordinator.SubscriberCount.Should().Be(1);

        await sourcePlatform.DisposeAsync();
        _ = leaseCoordinator.SubscriberCount.Should().Be(0);
    }

    #endregion YouTubeChatPlatform

    #region YouTubeOutboundChatInterceptor

    [Fact]
    [Trait("Member", "InterceptAsync")]
    public async Task OutboundInterceptorTransformsSlashMeAndEnforcesGatesDryRunAndLiveApiRedirects()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        Guid workspaceId = Guid.NewGuid();
        FakeTimeProvider timeProvider = new(new DateTimeOffset(2026, 6, 15, 20, 0, 0, TimeSpan.Zero));
        YouTubeQuotaBudgetService quotaService = new(new YouTubePluginOptions(), timeProvider);

        KestrelMockServer mockServer = await KestrelMockServer.StartAsync(async (ctx, _) =>
        {
            if (ctx.Request.Path == "/liveChat/bans" && ctx.Request.Method == "POST")
            {
                ctx.Response.StatusCode = StatusCodes.Status200OK;
                await ctx.Response.WriteAsync(JsonSerializer.Serialize(new { id = "ban-9" })).ConfigureAwait(false);
                return;
            }

            if ((ctx.Request.Path == "/liveChat/bans" || ctx.Request.Path == "/liveChat/messages") && ctx.Request.Method == "DELETE")
            {
                ctx.Response.StatusCode = StatusCodes.Status204NoContent;
                return;
            }

            ctx.Response.StatusCode = StatusCodes.Status404NotFound;
        }, ct);
        await using (mockServer.ConfigureAwait(true))
        {
            StubPlatformSessionCredentialProvider credentialProvider = CreateCredentialProvider(workspaceId, timeProvider);
            YouTubeWorkspaceSessionProvider sessionProvider = new(credentialProvider, quotaService, timeProvider, mockServer.BaseUri);

            PlatformUserIdentity moderator = new("youtube", "UC-mod", "@mod", PlatformUserDesignations.Moderator);
            PlatformUserIdentity viewer = new("youtube", "UC-viewer", "@viewer", PlatformUserDesignations.None);

            StubPermissionService permissionService = new((_, actor, key) =>
                (actor.Designations & PlatformUserDesignations.Moderator) != 0
                && key is YouTubeActionPermissions.ModerationTimeout
                    or YouTubeActionPermissions.ModerationBan
                    or YouTubeActionPermissions.ModerationUnban
                    or YouTubeActionPermissions.ChatDelete);

            YouTubeOutboundChatInterceptor interceptor = new(sessionProvider, permissionService);
            _ = interceptor.PlatformId.Should().Be("youtube");

            // 1. /me safe transform across ALL sources + simulcast + DryRun
            OutboundChatMessage meMsg = new(
                workspaceId,
                "youtube",
                "chat-1",
                "/me waves at YouTube chat",
                Source: OutboundChatMessageSource.CommandReply,
                TargetScope: OutboundTargetScope.AllActiveStreamPlatforms);
            OutboundChatInterceptionResult meRes = await interceptor.InterceptAsync(
                new OutboundChatInterceptionContext(workspaceId, "youtube", "chat-1", meMsg.Message, meMsg, IsSimulcasting: true, IsSinglePlatformTarget: false, IsDryRun: true),
                ct);
            _ = meRes.Action.Should().Be(OutboundChatInterceptionAction.Modify);
            _ = meRes.ModifiedMessage.Should().Be("* waves at YouTube chat");

            // 2. Privileged command rejected during simulcast without SpecificPlatform
            OutboundChatMessage timeoutSimulcast = new(
                workspaceId,
                "youtube",
                "chat-1",
                "/timeout UC-target 60",
                Source: OutboundChatMessageSource.ActionBlock,
                TargetScope: OutboundTargetScope.AllActiveStreamPlatforms,
                TriggeringActor: moderator);
            OutboundChatInterceptionResult simReject = await interceptor.InterceptAsync(
                new OutboundChatInterceptionContext(workspaceId, "youtube", "chat-1", timeoutSimulcast.Message, timeoutSimulcast, IsSimulcasting: true, IsSinglePlatformTarget: false),
                ct);
            _ = simReject.Action.Should().Be(OutboundChatInterceptionAction.Reject);

            // 3. Privileged command rejected from non-ActionBlock source
            OutboundChatMessage nonAction = timeoutSimulcast with { Source = OutboundChatMessageSource.CommandReply };
            OutboundChatInterceptionResult sourceReject = await interceptor.InterceptAsync(
                new OutboundChatInterceptionContext(workspaceId, "youtube", "chat-1", nonAction.Message, nonAction, IsSimulcasting: false, IsSinglePlatformTarget: true),
                ct);
            _ = sourceReject.Action.Should().Be(OutboundChatInterceptionAction.Reject);

            // 4. Privileged command rejected for unauthorized viewer
            OutboundChatMessage unauth = timeoutSimulcast with { TriggeringActor = viewer };
            OutboundChatInterceptionResult authReject = await interceptor.InterceptAsync(
                new OutboundChatInterceptionContext(workspaceId, "youtube", "chat-1", unauth.Message, unauth, IsSimulcasting: false, IsSinglePlatformTarget: true),
                ct);
            _ = authReject.Action.Should().Be(OutboundChatInterceptionAction.Reject);

            // 5. DryRun preview returns Cancel with zero HTTP calls
            OutboundChatInterceptionResult dryRunRes = await interceptor.InterceptAsync(
                new OutboundChatInterceptionContext(workspaceId, "youtube", "chat-1", timeoutSimulcast.Message, timeoutSimulcast, IsSimulcasting: true, IsSinglePlatformTarget: true, IsDryRun: true),
                ct);
            _ = dryRunRes.Action.Should().Be(OutboundChatInterceptionAction.Cancel);
            _ = dryRunRes.Summary.Should().Contain("[DryRun]");
            _ = mockServer.Requests.Should().BeEmpty();

            // 6. Live API redirects for /timeout, /ban, /unban, /delete
            foreach (string cmd in new[] { "/timeout UC-target 90", "/ban UC-target", "/unban ban-9", "/delete msg-77" })
            {
                OutboundChatMessage liveMsg = timeoutSimulcast with { Message = cmd, TargetScope = OutboundTargetScope.SpecificPlatform };
                OutboundChatInterceptionResult res = await interceptor.InterceptAsync(
                    new OutboundChatInterceptionContext(workspaceId, "youtube", "chat-1", cmd, liveMsg, IsSimulcasting: true, IsSinglePlatformTarget: true, IsDryRun: false),
                    ct);
                _ = res.Action.Should().Be(OutboundChatInterceptionAction.Cancel);
            }

            _ = mockServer.Requests.Should().Contain(static r => r.Method == "POST" && r.Path == "/liveChat/bans" && r.Body.Contains("temporary", StringComparison.Ordinal));
            _ = mockServer.Requests.Should().Contain(static r => r.Method == "POST" && r.Path == "/liveChat/bans" && r.Body.Contains("permanent", StringComparison.Ordinal));
            _ = mockServer.Requests.Should().Contain(static r => r.Method == "DELETE" && r.Path == "/liveChat/bans");
            _ = mockServer.Requests.Should().Contain(static r => r.Method == "DELETE" && r.Path == "/liveChat/messages");
        }
    }

    #endregion YouTubeOutboundChatInterceptor

    #region YouTubeContentFeedProvider

    /// <summary>
    /// Verifies that <see cref="YouTubeContentFeedProvider"/> maps latest YouTube videos and degrades gracefully to empty when unconfigured.
    /// </summary>
    [Fact]
    [Trait("Member", "GetLatestItemsAsync")]
    public async Task YouTubeContentFeedProviderReturnsEmptyWhenUnconfiguredAndMapsVideosWhenConfigured()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        Guid workspaceId = Guid.NewGuid();

        YouTubeContentFeedProvider unconfigured = new(new StubLatestVideosService(throwsUnconfigured: true));
        _ = unconfigured.PlatformId.Should().Be("youtube");
        IReadOnlyList<PlatformContentFeedItem> emptyItems = await unconfigured.GetLatestItemsAsync(workspaceId, maxResults: 5, ct);
        _ = emptyItems.Should().BeEmpty();

        DateTime publishedUtc = new(2026, 6, 15, 18, 0, 0, DateTimeKind.Utc);
        YouTubeLatestVideosResult result = new()
        {
            UploadsPlaylistId = "UU-uploads",
            Videos =
            [
                new Video
                {
                    Id = "vid-1",
                    Snippet = new VideoSnippet
                    {
                        Title = "New Stream Highlight",
                        ChannelTitle = "Streamer",
                        PublishedAt = publishedUtc,
                        Thumbnails = new YouTubeThumbnails
                        {
                            High = new YouTubeThumbnail { Url = new Uri("https://i.ytimg.com/vi/vid-1/hqdefault.jpg") },
                        },
                    },
                },
            ],
        };

        YouTubeContentFeedProvider configured = new(new StubLatestVideosService(result: result));
        IReadOnlyList<PlatformContentFeedItem> items = await configured.GetLatestItemsAsync(workspaceId, maxResults: 5, ct);

        _ = items.Should().ContainSingle();
        PlatformContentFeedItem item = items[0];
        _ = item.PlatformId.Should().Be("youtube");
        _ = item.ContentId.Should().Be("vid-1");
        _ = item.Title.Should().Be("New Stream Highlight");
        _ = item.Url.Should().Be(new Uri("https://www.youtube.com/watch?v=vid-1"));
        _ = item.PublishedAtUtc.Should().Be(new DateTimeOffset(publishedUtc, TimeSpan.Zero));
        _ = item.ThumbnailUrl.Should().Be(new Uri("https://i.ytimg.com/vi/vid-1/hqdefault.jpg"));
        _ = item.AuthorName.Should().Be("Streamer");
        _ = item.ContentType.Should().Be("video");
    }

    #endregion YouTubeContentFeedProvider

    #region Private Helpers

    private static StubPlatformSessionCredentialProvider CreateCredentialProvider(Guid workspaceId, FakeTimeProvider timeProvider)
    {
        StubPlatformSessionCredentialProvider provider = new();
        provider.CredentialsByWorkspace[workspaceId] = new PlatformWorkspaceSessionCredentials(
            BroadcasterId: "UC-chan",
            BroadcasterLogin: "@streamer",
            ExtraSettings: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase),
            ScopeWorkspaceId: workspaceId,
            ResolvedRole: TokenRole.Broadcaster,
            Payload: new PlatformTokenPayload(
                AccessToken: "yt-access-1",
                RefreshToken: "yt-refresh-1",
                ExpiresAtUtc: timeProvider.GetUtcNow().AddHours(1),
                Scopes: ["https://www.googleapis.com/auth/youtube", "https://www.googleapis.com/auth/youtube.force-ssl"],
                TokenType: "Bearer",
                ClientId: "yt-client-1"),
            ClientId: "yt-client-1",
            ClientSecret: "yt-secret-1");
        return provider;
    }

    private static async IAsyncEnumerable<LiveChatMessageListResponse> YieldSingleMessageAsync(
        TaskCompletionSource<bool> deliveredTcs,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        yield return new LiveChatMessageListResponse
        {
            Status = HttpStatusCode.OK,
            Items =
            [
                new LiveChatMessage
                {
                    Id = "chat-msg-1",
                    Snippet = new LiveChatMessageSnippet
                    {
                        Type = LiveChatMessageTypes.TextMessageEvent,
                        LiveChatId = "chat-live-1",
                        TextMessageDetails = new LiveChatTextMessageDetails { MessageText = "hi" },
                    },
                    AuthorDetails = new LiveChatMessageAuthorDetails { ChannelId = "UC-u1", DisplayName = "Viewer1" },
                },
            ],
        };
        _ = deliveredTcs.TrySetResult(true);

        try
        {
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // Expected on stop/disconnect.
        }
    }

    /// <summary>
    /// Fake live chat stream that signals when started and when its cancellation token is triggered.
    /// </summary>
    private static async IAsyncEnumerable<LiveChatMessageListResponse> WaitUntilCancelledAsync(
        TaskCompletionSource<bool> startedTcs,
        TaskCompletionSource<bool>? cancelledTcs,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        _ = startedTcs.TrySetResult(true);
        try
        {
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            _ = cancelledTcs?.TrySetResult(true);
        }

        yield break;
    }

    /// <summary>
    /// Recording <see cref="IYouTubeBroadcastResolver"/> stub tracking dynamic lease register and unregister calls.
    /// </summary>
    private sealed class RecordingBroadcastResolver : IYouTubeBroadcastResolver
    {
        private int _registerCount;
        private int _unregisterCount;

        /// <summary>
        /// Gets a signal completed on the first <see cref="RegisterWorkspaceAsync"/> call.
        /// </summary>
        public TaskCompletionSource<bool> FirstRegisterTcs { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        /// <summary>
        /// Gets a signal completed on the second <see cref="RegisterWorkspaceAsync"/> call.
        /// </summary>
        public TaskCompletionSource<bool> SecondRegisterTcs { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        /// <summary>
        /// Gets a signal completed on <see cref="UnregisterWorkspaceAsync"/>.
        /// </summary>
        public TaskCompletionSource<bool> UnregisterTcs { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        /// <summary>
        /// Gets the total number of registrations observed.
        /// </summary>
        public int RegisterCount => Volatile.Read(ref this._registerCount);

        /// <summary>
        /// Gets the total number of unregistrations observed.
        /// </summary>
        public int UnregisterCount => Volatile.Read(ref this._unregisterCount);

        /// <inheritdoc/>
        public ValueTask RegisterWorkspaceAsync(Guid workspaceId, CancellationToken cancellationToken = default)
        {
            int count = Interlocked.Increment(ref this._registerCount);
            if (count == 1)
            {
                _ = this.FirstRegisterTcs.TrySetResult(true);
            }
            else if (count == 2)
            {
                _ = this.SecondRegisterTcs.TrySetResult(true);
            }

            return ValueTask.CompletedTask;
        }

        /// <inheritdoc/>
        public ValueTask UnregisterWorkspaceAsync(Guid workspaceId, CancellationToken cancellationToken = default)
        {
            _ = Interlocked.Increment(ref this._unregisterCount);
            _ = this.UnregisterTcs.TrySetResult(true);
            return ValueTask.CompletedTask;
        }

        /// <inheritdoc/>
        public ValueTask<YouTubeBroadcastState?> RefreshWorkspaceAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<YouTubeBroadcastState?>(null);

        /// <inheritdoc/>
        public ValueTask PollDueWorkspacesAsync(CancellationToken cancellationToken = default) =>
            ValueTask.CompletedTask;

        /// <inheritdoc/>
        public ValueTask<YouTubeBroadcastState?> GetStateAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<YouTubeBroadcastState?>(null);

        /// <inheritdoc/>
        public ValueTask<IReadOnlyDictionary<string, Video>> GetPublicVideosBatchedAsync(YouTubeSession session, IEnumerable<string> videoIds, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyDictionary<string, Video>>(new Dictionary<string, Video>(StringComparer.Ordinal));

        /// <inheritdoc/>
        public ValueTask<IReadOnlyDictionary<string, Channel>> GetPublicChannelsBatchedAsync(YouTubeSession session, IEnumerable<string> channelIds, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyDictionary<string, Channel>>(new Dictionary<string, Channel>(StringComparer.Ordinal));
    }

    /// <summary>
    /// Stub <see cref="IYouTubeLatestVideosService"/> for content feed tests.
    /// </summary>
    private sealed class StubLatestVideosService(
        YouTubeLatestVideosResult? result = null,
        bool throwsUnconfigured = false) : IYouTubeLatestVideosService
    {
        /// <inheritdoc/>
        public ValueTask<YouTubeLatestVideosResult> GetLatestAsync(
            Guid workspaceId,
            YouTubeLatestVideosQuery? query = null,
            CancellationToken cancellationToken = default) => throwsUnconfigured
                ? throw new InvalidOperationException("Unconfigured.")
                : ValueTask.FromResult(result ?? new YouTubeLatestVideosResult { UploadsPlaylistId = "UU-empty", Videos = [] });
    }

    #endregion Private Helpers
}
