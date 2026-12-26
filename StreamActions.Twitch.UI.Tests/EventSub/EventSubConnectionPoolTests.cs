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
using Microsoft.Extensions.Time.Testing;
using StreamActions.Common.Net;
using StreamActions.Core.Configuration;
using StreamActions.Core.Plugins;
using StreamActions.Twitch.Api.Common;
using StreamActions.Twitch.Api.EventSub;
using StreamActions.Twitch.Api.EventSub.Conditions;
using StreamActions.Twitch.EventSub.Channel;
using StreamActions.Twitch.EventSub.Common;
using StreamActions.Twitch.UI.EventSub;
using System.Collections.Concurrent;
using System.Net;
using System.Net.WebSockets;
using System.Threading.Channels;
using Xunit;

namespace StreamActions.Twitch.UI.Tests.EventSub;

public sealed class EventSubConnectionPoolTests
{
    #region SubscribeAsync

    [Fact]
    [Trait("Member", "SubscribeAsync")]
    public async Task SubscribeAsyncWhenFirstSubscriptionAddedOpensShardCapturesWelcomeAndTracksCountAndCost()
    {
        FakeTimeProvider timeProvider = new(new DateTimeOffset(2026, 6, 1, 12, 0, 0, TimeSpan.Zero));
        StubWebSocketTransport transport = new();
        StubSubscriptionApiClient apiClient = new();
        RecordingEventCoordinator coordinator = new();
        TwitchEventSubNotificationDispatcher dispatcher = new(coordinator, timeProvider: timeProvider);

        EventSubConnectionPool pool = new(dispatcher, transport, apiClient, timeProvider);
        await using (pool.ConfigureAwait(true))
        {
            using TwitchSession session = CreateSession("client-a", "token-a");
            Guid workspaceId = Guid.NewGuid();

            StubWebSocketConnection shard1 = transport.EnqueueNextConnection(sessionId: "ws-shard-1", keepaliveTimeoutSeconds: 30);

            EventSubSubscription sub = await pool.SubscribeAsync(
                CreateFollowRequest(workspaceId, session),
                TestContext.Current.CancellationToken);

            _ = sub.Id.Should().NotBeNull();
            _ = transport.ConnectCalls.Should().ContainSingle();
            _ = apiClient.CreatedParameters.Should().ContainSingle();
            _ = apiClient.CreatedParameters[0].Transport!.SessionId.Should().Be("ws-shard-1");

            IReadOnlyList<EventSubShardSnapshot> snapshots = pool.GetShardSnapshots(session);
            _ = snapshots.Should().ContainSingle();
            _ = snapshots[0].SessionId.Should().Be("ws-shard-1");
            _ = snapshots[0].SubscriptionCount.Should().Be(1);
            _ = snapshots[0].TotalCost.Should().Be(1);
            _ = snapshots[0].KeepaliveTimeoutSeconds.Should().Be(30);
            _ = snapshots[0].IsConnected.Should().BeTrue();
            _ = shard1.IsClosed.Should().BeFalse();
        }
    }

    [Fact]
    [Trait("Member", "SubscribeAsync")]
    public async Task SubscribeAsyncWhenShardReaches90SubscriptionsOpensSecondAndThirdShardsAutomatically()
    {
        FakeTimeProvider timeProvider = new(new DateTimeOffset(2026, 6, 1, 12, 0, 0, TimeSpan.Zero));
        StubWebSocketTransport transport = new();
        StubSubscriptionApiClient apiClient = new() { CostPerSubscription = 2 };
        TwitchEventSubNotificationDispatcher dispatcher = new(new RecordingEventCoordinator(), timeProvider: timeProvider);

        EventSubConnectionPool pool = new(dispatcher, transport, apiClient, timeProvider);
        await using (pool.ConfigureAwait(true))
        {
            using TwitchSession session = CreateSession("client-a", "token-a");
            Guid workspaceId = Guid.NewGuid();

            _ = transport.EnqueueNextConnection("ws-shard-1", 30);
            _ = transport.EnqueueNextConnection("ws-shard-2", 30);
            _ = transport.EnqueueNextConnection("ws-shard-3", 30);

            for (int i = 0; i < 181; i++)
            {
                _ = await pool.SubscribeAsync(
                    CreateFollowRequest(workspaceId, session),
                    TestContext.Current.CancellationToken);
            }

            IReadOnlyList<EventSubShardSnapshot> snapshots = pool.GetShardSnapshots(session);
            _ = snapshots.Should().HaveCount(3);
            _ = snapshots[0].SessionId.Should().Be("ws-shard-1");
            _ = snapshots[0].SubscriptionCount.Should().Be(90);
            _ = snapshots[0].TotalCost.Should().Be(180);
            _ = snapshots[1].SessionId.Should().Be("ws-shard-2");
            _ = snapshots[1].SubscriptionCount.Should().Be(90);
            _ = snapshots[1].TotalCost.Should().Be(180);
            _ = snapshots[2].SessionId.Should().Be("ws-shard-3");
            _ = snapshots[2].SubscriptionCount.Should().Be(1);
            _ = snapshots[2].TotalCost.Should().Be(2);
        }
    }

    [Fact]
    [Trait("Member", "SubscribeAsync")]
    public async Task SubscribeAsyncWhenAll3ShardsAtThresholdFillsUpTo100PerShardAndThrowsAt300Limit()
    {
        FakeTimeProvider timeProvider = new(new DateTimeOffset(2026, 6, 1, 12, 0, 0, TimeSpan.Zero));
        StubWebSocketTransport transport = new();
        StubSubscriptionApiClient apiClient = new();
        TwitchEventSubNotificationDispatcher dispatcher = new(new RecordingEventCoordinator(), timeProvider: timeProvider);

        EventSubConnectionPool pool = new(dispatcher, transport, apiClient, timeProvider);
        await using (pool.ConfigureAwait(true))
        {
            using TwitchSession session = CreateSession("client-a", "token-a");
            Guid workspaceId = Guid.NewGuid();

            _ = transport.EnqueueNextConnection("ws-shard-1", 30);
            _ = transport.EnqueueNextConnection("ws-shard-2", 30);
            _ = transport.EnqueueNextConnection("ws-shard-3", 30);

            for (int i = 0; i < 300; i++)
            {
                _ = await pool.SubscribeAsync(
                    CreateFollowRequest(workspaceId, session),
                    TestContext.Current.CancellationToken);
            }

            IReadOnlyList<EventSubShardSnapshot> snapshots = pool.GetShardSnapshots(session);
            _ = snapshots.Should().HaveCount(3);
            _ = snapshots.Should().AllSatisfy(static s => s.SubscriptionCount.Should().Be(100));

            Func<Task> overflowAction = async () => await pool
                .SubscribeAsync(CreateFollowRequest(workspaceId, session), TestContext.Current.CancellationToken)
                .ConfigureAwait(false);

            _ = await overflowAction.Should().ThrowAsync<InvalidOperationException>();
            _ = transport.ConnectCalls.Should().HaveCount(3);
        }
    }

    [Fact]
    [Trait("Member", "SubscribeAsync")]
    public async Task SubscribeAsyncWhenDifferentClientIdOrTokenUsedIsolatesShardsPerCredentialPair()
    {
        FakeTimeProvider timeProvider = new(new DateTimeOffset(2026, 6, 1, 12, 0, 0, TimeSpan.Zero));
        StubWebSocketTransport transport = new();
        StubSubscriptionApiClient apiClient = new();
        TwitchEventSubNotificationDispatcher dispatcher = new(new RecordingEventCoordinator(), timeProvider: timeProvider);

        EventSubConnectionPool pool = new(dispatcher, transport, apiClient, timeProvider);
        await using (pool.ConfigureAwait(true))
        {
            using TwitchSession sessionA = CreateSession("client-a", "token-a");
            using TwitchSession sessionB = CreateSession("client-a", "token-b");

            _ = transport.EnqueueNextConnection("ws-a", 30);
            _ = transport.EnqueueNextConnection("ws-b", 30);

            _ = await pool.SubscribeAsync(CreateFollowRequest(Guid.NewGuid(), sessionA), TestContext.Current.CancellationToken);
            _ = await pool.SubscribeAsync(CreateFollowRequest(Guid.NewGuid(), sessionB), TestContext.Current.CancellationToken);

            _ = pool.GetShardSnapshots(sessionA).Should().ContainSingle().Which.SessionId.Should().Be("ws-a");
            _ = pool.GetShardSnapshots(sessionB).Should().ContainSingle().Which.SessionId.Should().Be("ws-b");
        }
    }

    [Fact]
    [Trait("Member", "SubscribeAsync")]
    public async Task SubscribeAsyncWhenNonSourceNodeOrUnownedShardSkipsConnection()
    {
        FakeTimeProvider timeProvider = new(new DateTimeOffset(2026, 6, 1, 12, 0, 0, TimeSpan.Zero));
        StubWebSocketTransport sinkTransport = new();
        StubSubscriptionApiClient sinkApiClient = new();
        TwitchEventSubNotificationDispatcher dispatcher = new(new RecordingEventCoordinator(), timeProvider: timeProvider);

        DefaultNodeTopology sinkTopology = new(new NodeBootstrapOptions { Mode = NodeMode.Sink, InstanceId = "sink-0" });
        EventSubConnectionPool sinkPool = new(
            dispatcher,
            sinkTransport,
            sinkApiClient,
            timeProvider,
            nodeTopology: sinkTopology,
            shardRouter: new DefaultWorkspaceShardRouter(sinkTopology));
        await using (sinkPool.ConfigureAwait(true))
        {
            using TwitchSession session = CreateSession("client-a", "token-a");
            EventSubSubscription skipped = await sinkPool.SubscribeAsync(
                CreateFollowRequest(Guid.NewGuid(), session),
                TestContext.Current.CancellationToken);

            _ = skipped.Type.Should().Be("channel.follow");
            _ = sinkTransport.ConnectCalls.Should().BeEmpty();
            _ = sinkPool.GetAllShardSnapshots().Should().BeEmpty();
        }

        DefaultNodeTopology sourceShard0 = new(new NodeBootstrapOptions
        {
            Mode = NodeMode.Source,
            InstanceId = "source-0",
            ShardId = 0,
            TotalShards = 2,
        });
        DefaultWorkspaceShardRouter router = new(sourceShard0);
        Guid ownedWs = FindWorkspaceForShard(router, owned: true);
        Guid unownedWs = FindWorkspaceForShard(router, owned: false);

        StubWebSocketTransport sourceTransport = new();
        StubSubscriptionApiClient sourceApiClient = new();
        _ = sourceTransport.EnqueueNextConnection("ws-owned", 30);

        EventSubConnectionPool sourcePool = new(
            dispatcher,
            sourceTransport,
            sourceApiClient,
            timeProvider,
            nodeTopology: sourceShard0,
            shardRouter: router);
        await using (sourcePool.ConfigureAwait(true))
        {
            using TwitchSession session = CreateSession("client-a", "token-a");
            _ = await sourcePool.SubscribeAsync(
                CreateFollowRequest(unownedWs, session),
                TestContext.Current.CancellationToken);
            _ = sourceTransport.ConnectCalls.Should().BeEmpty();

            _ = await sourcePool.SubscribeAsync(
                CreateFollowRequest(ownedWs, session),
                TestContext.Current.CancellationToken);
            _ = sourceTransport.ConnectCalls.Should().ContainSingle();
            _ = sourcePool.GetWorkspaceShardSnapshots(ownedWs).Should().ContainSingle();
            _ = sourcePool.GetWorkspaceShardSnapshots(unownedWs).Should().BeEmpty();
        }
    }

    private static Guid FindWorkspaceForShard(DefaultWorkspaceShardRouter router, bool owned)
    {
        for (int i = 1; i < 10_000; i++)
        {
            Guid candidate = new(i, 0, 0, 0, 0, 0, 0, 0, 0, 0, 1);
            if (router.IsWorkspaceOwnedByCurrentNode(candidate) == owned)
            {
                return candidate;
            }
        }

        throw new InvalidOperationException("Failed to locate test workspace GUID.");
    }

    #endregion SubscribeAsync

    #region SessionReconnectAndKeepalive

    [Fact]
    [Trait("Member", "RunShardReceiveLoopAsync")]
    public async Task SessionReconnectWhenReceivedOpensReplacementSocketSwapsSeamlessAndClosesOldSocket()
    {
        FakeTimeProvider timeProvider = new(new DateTimeOffset(2026, 6, 1, 12, 0, 0, TimeSpan.Zero));
        StubWebSocketTransport transport = new();
        StubSubscriptionApiClient apiClient = new();
        RecordingEventCoordinator coordinator = new();
        TwitchEventSubNotificationDispatcher dispatcher = new(coordinator, timeProvider: timeProvider);

        EventSubConnectionPool pool = new(dispatcher, transport, apiClient, timeProvider);
        await using (pool.ConfigureAwait(true))
        {
            using TwitchSession session = CreateSession("client-a", "token-a");
            Guid workspaceId = Guid.NewGuid();

            StubWebSocketConnection oldSocket = transport.EnqueueNextConnection("ws-old", 30);
            Uri reconnectUri = new("wss://eventsub.wss.twitch.tv/ws?reconnect=abc123");
            StubWebSocketConnection newSocket = transport.EnqueueNextConnection("ws-new", 45);

            EventSubSubscription created = await pool.SubscribeAsync(
                CreateFollowRequest(workspaceId, session),
                TestContext.Current.CancellationToken);

            oldSocket.EnqueueMessage(new EventSubWebsocketResult
            {
                IsDuplicate = false,
                Event = new EventSubEvent
                {
                    Metadata = new EventMetadata
                    {
                        MessageId = Guid.NewGuid(),
                        MessageType = EventMetadata.MessageTypes.SessionReconnect,
                        MessageTimestamp = timeProvider.GetUtcNow().UtcDateTime,
                    },
                    Payload = new EventPayload
                    {
                        Session = new EventSubSession
                        {
                            Id = "ws-old",
                            Status = EventSubSession.ConnectionStatus.Reconnecting,
                            ReconnectUrl = reconnectUri,
                        },
                    },
                },
            });

            await oldSocket.ClosedTask.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

            _ = transport.ConnectCalls.Should().HaveCount(2);
            _ = transport.ConnectCalls[1].Uri.Should().Be(reconnectUri);

            IReadOnlyList<EventSubShardSnapshot> snapshots = pool.GetShardSnapshots(session);
            _ = snapshots.Should().ContainSingle();
            _ = snapshots[0].SessionId.Should().Be("ws-new");
            _ = snapshots[0].KeepaliveTimeoutSeconds.Should().Be(45);
            _ = snapshots[0].SubscriptionCount.Should().Be(1);
            _ = snapshots[0].ReconnectCount.Should().Be(1);
            _ = snapshots[0].IsConnected.Should().BeTrue();

            // Confirm notifications arriving on the replacement socket still dispatch seamlessly.
            TaskCompletionSource<NormalizedPlatformEvent> dispatchedTcs = coordinator.ExpectNextEvent();
            newSocket.EnqueueMessage(new EventSubWebsocketResult
            {
                IsDuplicate = false,
                Event = new EventSubEvent<Follow>
                {
                    Metadata = new EventMetadata
                    {
                        MessageId = Guid.NewGuid(),
                        MessageType = EventMetadata.MessageTypes.Notification,
                        MessageTimestamp = timeProvider.GetUtcNow().UtcDateTime,
                        SubscriptionType = Follow.Type,
                    },
                    Payload = new EventPayload<Follow>
                    {
                        Subscription = created,
                        Event = new Follow
                        {
                            BroadcasterUserId = "1001",
                            BroadcasterUserLogin = "broadcaster",
                            UserId = "2002",
                            UserLogin = "follower",
                            UserName = "Follower",
                        },
                    },
                },
            });

            NormalizedPlatformEvent dispatched = await dispatchedTcs.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
            _ = dispatched.WorkspaceId.Should().Be(workspaceId);
            _ = dispatched.EventType.Should().Be("follow");
            _ = dispatched.ActorUserId.Should().Be("2002");
        }
    }

    [Fact]
    [Trait("Member", "RunShardReceiveLoopAsync")]
    public async Task SessionKeepaliveWhenReceivedResetsKeepaliveWatchdogAndExpiresWhenSilent()
    {
        FakeTimeProvider timeProvider = new(new DateTimeOffset(2026, 6, 1, 12, 0, 0, TimeSpan.Zero));
        StubWebSocketTransport transport = new();
        StubSubscriptionApiClient apiClient = new();
        TwitchEventSubNotificationDispatcher dispatcher = new(new RecordingEventCoordinator(), timeProvider: timeProvider);
        EventSubConnectionPoolOptions options = new()
        {
            KeepaliveGracePeriod = TimeSpan.Zero,
        };

        EventSubConnectionPool pool = new(dispatcher, transport, apiClient, timeProvider, options);
        await using (pool.ConfigureAwait(true))
        {
            using TwitchSession session = CreateSession("client-a", "token-a");

            StubWebSocketConnection socket = transport.EnqueueNextConnection("ws-keepalive", 10);
            _ = await pool.SubscribeAsync(CreateFollowRequest(Guid.NewGuid(), session), TestContext.Current.CancellationToken);

            await socket.ReceiveStartedTask.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

            // Advance 8 seconds, then deliver keepalive; shard must remain healthy.
            timeProvider.Advance(TimeSpan.FromSeconds(8));
            socket.EnqueueMessage(new EventSubWebsocketResult
            {
                IsDuplicate = false,
                Event = new EventSubEvent
                {
                    Metadata = new EventMetadata
                    {
                        MessageId = Guid.NewGuid(),
                        MessageType = EventMetadata.MessageTypes.SessionKeepAlive,
                        MessageTimestamp = timeProvider.GetUtcNow().UtcDateTime,
                    },
                },
            });

            await socket.WaitForReceiveCountAsync(3, TestContext.Current.CancellationToken);
            _ = pool.GetShardSnapshots(session).Should().ContainSingle().Which.IsConnected.Should().BeTrue();

            // Advance past the full 10s keepalive without further traffic -> shard times out and closes.
            timeProvider.Advance(TimeSpan.FromSeconds(11));
            await socket.ClosedTask.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

            _ = pool.GetShardSnapshots(session).Should().BeEmpty();
        }
    }

    [Fact]
    [Trait("Member", "RunShardReceiveLoopAsync")]
    public async Task RevocationWhenReceivedRemovesSubscriptionAndUpdatesCountAndCost()
    {
        FakeTimeProvider timeProvider = new(new DateTimeOffset(2026, 6, 1, 12, 0, 0, TimeSpan.Zero));
        StubWebSocketTransport transport = new();
        StubSubscriptionApiClient apiClient = new() { CostPerSubscription = 3 };
        TwitchEventSubNotificationDispatcher dispatcher = new(new RecordingEventCoordinator(), timeProvider: timeProvider);

        EventSubConnectionPool pool = new(dispatcher, transport, apiClient, timeProvider);
        await using (pool.ConfigureAwait(true))
        {
            using TwitchSession session = CreateSession("client-a", "token-a");

            StubWebSocketConnection socket = transport.EnqueueNextConnection("ws-revoke", 30);
            EventSubSubscription sub = await pool.SubscribeAsync(CreateFollowRequest(Guid.NewGuid(), session), TestContext.Current.CancellationToken);

            _ = pool.GetShardSnapshots(session).Should().ContainSingle().Which.TotalCost.Should().Be(3);

            socket.EnqueueMessage(new EventSubWebsocketResult
            {
                IsDuplicate = false,
                Event = new EventSubEvent<Follow>
                {
                    Metadata = new EventMetadata
                    {
                        MessageId = Guid.NewGuid(),
                        MessageType = EventMetadata.MessageTypes.Revocation,
                        MessageTimestamp = timeProvider.GetUtcNow().UtcDateTime,
                        SubscriptionType = Follow.Type,
                    },
                    Payload = new EventPayload<Follow>
                    {
                        Subscription = sub with { Status = EventSubSubscription.SubscriptionStatus.AuthorizationRevoked },
                    },
                },
            });

            // Send a follow-up keepalive and wait until it is pulled so revocation processing has completed.
            socket.EnqueueMessage(new EventSubWebsocketResult
            {
                IsDuplicate = false,
                Event = new EventSubEvent
                {
                    Metadata = new EventMetadata
                    {
                        MessageId = Guid.NewGuid(),
                        MessageType = EventMetadata.MessageTypes.SessionKeepAlive,
                        MessageTimestamp = timeProvider.GetUtcNow().UtcDateTime,
                    },
                },
            });

            await socket.WaitForReceiveCountAsync(4, TestContext.Current.CancellationToken);

            EventSubShardSnapshot snapshot = pool.GetShardSnapshots(session).Should().ContainSingle().Subject;
            _ = snapshot.SubscriptionCount.Should().Be(0);
            _ = snapshot.TotalCost.Should().Be(0);
        }
    }

    #endregion SessionReconnectAndKeepalive

    #region UnsubscribeAndDispose

    [Fact]
    [Trait("Member", "UnsubscribeAsync")]
    public async Task UnsubscribeAsyncWhenCalledDeletesSubscriptionAndDecrementsCountAndCost()
    {
        FakeTimeProvider timeProvider = new(new DateTimeOffset(2026, 6, 1, 12, 0, 0, TimeSpan.Zero));
        StubWebSocketTransport transport = new();
        StubSubscriptionApiClient apiClient = new() { CostPerSubscription = 5 };
        TwitchEventSubNotificationDispatcher dispatcher = new(new RecordingEventCoordinator(), timeProvider: timeProvider);

        EventSubConnectionPool pool = new(dispatcher, transport, apiClient, timeProvider);
        await using (pool.ConfigureAwait(true))
        {
            using TwitchSession session = CreateSession("client-a", "token-a");
            Guid workspaceId = Guid.NewGuid();

            _ = transport.EnqueueNextConnection("ws-unsub", 30);
            EventSubSubscription sub = await pool.SubscribeAsync(CreateFollowRequest(workspaceId, session), TestContext.Current.CancellationToken);

            bool deleted = await pool.UnsubscribeAsync(workspaceId, sub.Id!.Value, session, TestContext.Current.CancellationToken);

            _ = deleted.Should().BeTrue();
            _ = apiClient.DeletedIds.Should().ContainSingle().Which.Should().Be(sub.Id.Value);

            EventSubShardSnapshot snapshot = pool.GetShardSnapshots(session).Should().ContainSingle().Subject;
            _ = snapshot.SubscriptionCount.Should().Be(0);
            _ = snapshot.TotalCost.Should().Be(0);
        }
    }

    [Fact]
    [Trait("Member", "DisconnectWorkspaceAsync")]
    public async Task DisconnectWorkspaceAsyncWhenCalledClosesExclusiveWorkspaceShardsCleanly()
    {
        FakeTimeProvider timeProvider = new(new DateTimeOffset(2026, 6, 1, 12, 0, 0, TimeSpan.Zero));
        StubWebSocketTransport transport = new();
        StubSubscriptionApiClient apiClient = new();
        TwitchEventSubNotificationDispatcher dispatcher = new(new RecordingEventCoordinator(), timeProvider: timeProvider);

        EventSubConnectionPool pool = new(dispatcher, transport, apiClient, timeProvider);
        await using (pool.ConfigureAwait(true))
        {
            using TwitchSession session = CreateSession("client-a", "token-a");
            Guid workspaceId = Guid.NewGuid();

            StubWebSocketConnection socket = transport.EnqueueNextConnection("ws-disc", 30);
            _ = await pool.SubscribeAsync(CreateFollowRequest(workspaceId, session), TestContext.Current.CancellationToken);

            await pool.DisconnectWorkspaceAsync(workspaceId, TestContext.Current.CancellationToken);

            _ = socket.IsClosed.Should().BeTrue();
            _ = pool.GetShardSnapshots(session).Should().BeEmpty();
        }
    }

    [Fact]
    [Trait("Member", "GetWorkspaceShardSnapshots")]
    public async Task GetWorkspaceShardSnapshotsAndGetAllShardSnapshotsFilterByWorkspace()
    {
        FakeTimeProvider timeProvider = new(new DateTimeOffset(2026, 6, 1, 12, 0, 0, TimeSpan.Zero));
        StubWebSocketTransport transport = new();
        StubSubscriptionApiClient apiClient = new();
        TwitchEventSubNotificationDispatcher dispatcher = new(new RecordingEventCoordinator(), timeProvider: timeProvider);

        EventSubConnectionPool pool = new(dispatcher, transport, apiClient, timeProvider);
        await using (pool.ConfigureAwait(true))
        {
            using TwitchSession sessionA = CreateSession("client-a", "token-a");
            using TwitchSession sessionB = CreateSession("client-b", "token-b");
            Guid workspace1 = Guid.NewGuid();
            Guid workspace2 = Guid.NewGuid();

            _ = transport.EnqueueNextConnection("ws-1", 30);
            _ = transport.EnqueueNextConnection("ws-2", 45);
            _ = await pool.SubscribeAsync(CreateFollowRequest(workspace1, sessionA), TestContext.Current.CancellationToken);
            _ = await pool.SubscribeAsync(CreateFollowRequest(workspace2, sessionB), TestContext.Current.CancellationToken);

            IReadOnlyList<EventSubShardSnapshot> ws1Shards = pool.GetWorkspaceShardSnapshots(workspace1);
            IReadOnlyList<EventSubShardSnapshot> ws2Shards = pool.GetWorkspaceShardSnapshots(workspace2);
            IReadOnlyList<EventSubShardSnapshot> allShards = pool.GetAllShardSnapshots();

            _ = ws1Shards.Should().ContainSingle(static s => s.SessionId == "ws-1");
            _ = ws2Shards.Should().ContainSingle(static s => s.SessionId == "ws-2");
            _ = allShards.Select(static s => s.SessionId).Should().BeEquivalentTo(["ws-1", "ws-2"]);
            _ = pool.GetWorkspaceShardSnapshots(Guid.Empty).Should().BeEmpty();
        }
    }

    #endregion UnsubscribeAndDispose

    #region Test Doubles

    private static TwitchSession CreateSession(string clientId, string accessToken) => new()
    {
        CustomClientId = clientId,
        Token = new TwitchToken
        {
            OAuth = accessToken,
            Type = TwitchToken.TokenType.User,
            UserId = "1001",
        },
    };

    private static EventSubSubscriptionRequest CreateFollowRequest(Guid workspaceId, TwitchSession session) => new(
        workspaceId,
        PlatformEventOrigin.Primary,
        "1001",
        "broadcaster",
        session,
        Follow.Type,
        Follow.Version,
        new BroadcasterAndModeratorUserIdCondition { BroadcasterUserId = "1001", ModeratorUserId = "1001" });

    private sealed class StubWebSocketTransport : IEventSubWebSocketTransport
    {
        private readonly Queue<StubWebSocketConnection> _planned = new();

        public List<(int? KeepaliveTimeoutSeconds, Uri? Uri)> ConnectCalls { get; } = [];

        public StubWebSocketConnection EnqueueNextConnection(string sessionId, int keepaliveTimeoutSeconds)
        {
            StubWebSocketConnection conn = new(sessionId, keepaliveTimeoutSeconds);
            this._planned.Enqueue(conn);
            return conn;
        }

        public ValueTask<IEventSubWebSocketConnection> ConnectAsync(
            int? keepaliveTimeoutSeconds = null,
            Uri? uri = null,
            CancellationToken cancellationToken = default)
        {
            this.ConnectCalls.Add((keepaliveTimeoutSeconds, uri));
            StubWebSocketConnection conn = this._planned.Dequeue();
            return ValueTask.FromResult<IEventSubWebSocketConnection>(conn);
        }
    }

    private sealed class StubWebSocketConnection : IEventSubWebSocketConnection
    {
        private readonly Channel<EventSubWebsocketResult> _incoming = Channel.CreateUnbounded<EventSubWebsocketResult>();
        private readonly TaskCompletionSource _closedTcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource _receiveStartedTcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
        /// <summary>
        /// Synchronizes access to <see cref="_receiveCalls"/> and <see cref="_receiveCountWaiters"/>.
        /// </summary>
        private readonly Lock _receiveSync = new();

        /// <summary>
        /// Pending waiters awaiting a target <see cref="ReceiveAsync"/> invocation count.
        /// </summary>
        private readonly List<(int Target, TaskCompletionSource Tcs)> _receiveCountWaiters = [];

        private int _receiveCalls;

        public StubWebSocketConnection(string sessionId, int keepaliveTimeoutSeconds) => _ = this._incoming.Writer.TryWrite(new EventSubWebsocketResult
        {
            IsDuplicate = false,
            Event = new EventSubEvent
            {
                Metadata = new EventMetadata
                {
                    MessageId = Guid.NewGuid(),
                    MessageType = EventMetadata.MessageTypes.SessionWelcome,
                    MessageTimestamp = DateTime.UtcNow,
                },
                Payload = new EventPayload
                {
                    Session = new EventSubSession
                    {
                        Id = sessionId,
                        Status = EventSubSession.ConnectionStatus.Connected,
                        KeepaliveTimeoutSeconds = keepaliveTimeoutSeconds,
                    },
                },
            },
        });

        public bool IsClosed => this._closedTcs.Task.IsCompleted;

        public Task ClosedTask => this._closedTcs.Task;

        public Task ReceiveStartedTask => this._receiveStartedTcs.Task;

        public void EnqueueMessage(EventSubWebsocketResult result) =>
            _ = this._incoming.Writer.TryWrite(result);

        /// <summary>
        /// Waits until <see cref="ReceiveAsync"/> has been entered at least <paramref name="count"/> times.
        /// </summary>
        /// <param name="count">The minimum receive call count to wait for.</param>
        /// <param name="cancellationToken">Token used to cancel the wait.</param>
        public Task WaitForReceiveCountAsync(int count, CancellationToken cancellationToken)
        {
            TaskCompletionSource tcs;
            lock (this._receiveSync)
            {
                if (this._receiveCalls >= count)
                {
                    return Task.CompletedTask;
                }

                tcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
                this._receiveCountWaiters.Add((count, tcs));
            }

            return tcs.Task.WaitAsync(TimeSpan.FromSeconds(5), cancellationToken);
        }

        /// <summary>
        /// Records a receive invocation, signals satisfied waiters, and reads the next stubbed message.
        /// </summary>
        /// <param name="cancellationToken">Token used to cancel the read.</param>
        public async ValueTask<EventSubWebsocketResult> ReceiveAsync(CancellationToken cancellationToken = default)
        {
            bool signalStarted;
            List<TaskCompletionSource>? completedWaiters = null;

            lock (this._receiveSync)
            {
                int count = ++this._receiveCalls;
                signalStarted = count >= 2;

                for (int i = this._receiveCountWaiters.Count - 1; i >= 0; i--)
                {
                    (int target, TaskCompletionSource tcs) = this._receiveCountWaiters[i];
                    if (count >= target)
                    {
                        completedWaiters ??= [];
                        completedWaiters.Add(tcs);
                        this._receiveCountWaiters.RemoveAt(i);
                    }
                }
            }

            if (signalStarted)
            {
                _ = this._receiveStartedTcs.TrySetResult();
            }

            if (completedWaiters is not null)
            {
                foreach (TaskCompletionSource tcs in completedWaiters)
                {
                    _ = tcs.TrySetResult();
                }
            }

            try
            {
                return await this._incoming.Reader.ReadAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException ex)
            {
                return new EventSubWebsocketResult { Exception = ex };
            }
        }

        public ValueTask CloseAsync(
            WebSocketCloseStatus closeStatus,
            string? statusDescription,
            CancellationToken cancellationToken = default)
        {
            _ = this._closedTcs.TrySetResult();
            _ = this._incoming.Writer.TryComplete();
            return ValueTask.CompletedTask;
        }

        public ValueTask DisposeAsync()
        {
            _ = this._closedTcs.TrySetResult();
            _ = this._incoming.Writer.TryComplete();
            return ValueTask.CompletedTask;
        }
    }

    private sealed class StubSubscriptionApiClient : IEventSubSubscriptionApiClient
    {
        public int CostPerSubscription { get; init; } = 1;

        public List<EventSubSubscriptionCreationParameters> CreatedParameters { get; } = [];

        public List<Guid> DeletedIds { get; } = [];

        public ValueTask<ResponseData<EventSubSubscription>?> CreateSubscriptionAsync(
            TwitchSession session,
            EventSubSubscriptionCreationParameters parameters,
            CancellationToken cancellationToken = default)
        {
            this.CreatedParameters.Add(parameters);
            EventSubSubscription subscription = new()
            {
                Id = Guid.NewGuid(),
                Status = EventSubSubscription.SubscriptionStatus.Enabled,
                Type = parameters.Type,
                Version = parameters.Version,
                Condition = parameters.Condition,
                Transport = parameters.Transport,
                Cost = this.CostPerSubscription,
            };

            return ValueTask.FromResult<ResponseData<EventSubSubscription>?>(new ResponseData<EventSubSubscription>
            {
                Status = HttpStatusCode.Accepted,
                Data = [subscription],
                Total = this.CreatedParameters.Count,
            });
        }

        public ValueTask<JsonApiResponse?> DeleteSubscriptionAsync(
            TwitchSession session,
            Guid subscriptionId,
            CancellationToken cancellationToken = default)
        {
            this.DeletedIds.Add(subscriptionId);
            return ValueTask.FromResult<JsonApiResponse?>(new JsonApiResponse
            {
                Status = HttpStatusCode.NoContent,
            });
        }
    }

    private sealed class RecordingEventCoordinator : IPlatformEventCoordinator
    {
        private readonly ConcurrentQueue<TaskCompletionSource<NormalizedPlatformEvent>> _waiters = new();

        public TaskCompletionSource<NormalizedPlatformEvent> ExpectNextEvent()
        {
            TaskCompletionSource<NormalizedPlatformEvent> tcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
            this._waiters.Enqueue(tcs);
            return tcs;
        }

        public ValueTask<PlatformEventProcessingResult> ProcessEventAsync(
            NormalizedPlatformEvent platformEvent,
            CancellationToken cancellationToken = default)
        {
            if (this._waiters.TryDequeue(out TaskCompletionSource<NormalizedPlatformEvent>? waiter))
            {
                _ = waiter.TrySetResult(platformEvent);
            }

            return ValueTask.FromResult(new PlatformEventProcessingResult(Accepted: true));
        }
    }

    #endregion Test Doubles
}
