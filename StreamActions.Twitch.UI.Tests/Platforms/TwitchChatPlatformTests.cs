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
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using StreamActions.Common.Net;
using StreamActions.Core;
using StreamActions.Core.Configuration;
using StreamActions.Core.Plugins;
using StreamActions.Twitch.Api.Clips;
using StreamActions.Twitch.Api.Common;
using StreamActions.Twitch.Api.EventSub;
using StreamActions.Twitch.Api.EventSub.Conditions;
using StreamActions.Twitch.EventSub.Common;
using StreamActions.Twitch.OAuth;
using StreamActions.Twitch.UI.Abstractions;
using StreamActions.Twitch.UI.EventSub;
using StreamActions.Twitch.UI.Platforms;
using StreamActions.Twitch.UI.Plugins;
using StreamActions.Twitch.UI.Tests.Infrastructure;
using System.Net;
using System.Net.WebSockets;
using System.Text.Json;
using System.Threading.Channels;
using Xunit;
using TwitchChannelChatMessage = StreamActions.Twitch.EventSub.Channel.Chat.Message;
using TwitchSuspiciousUserMessage = StreamActions.Twitch.EventSub.Channel.SuspiciousUser.MessageEvent;

namespace StreamActions.Twitch.UI.Tests.Platforms;

/// <summary>
/// Offline Kestrel tests for <see cref="TwitchChatPlatform"/> and its DI registration.
/// </summary>
public sealed class TwitchChatPlatformTests
{
    #region Private Constants

    /// <summary>
    /// Test OAuth access token value used for offline Helix mock requests.
    /// </summary>
    private const string _testOAuthToken = "test-oauth-token";

    /// <summary>
    /// Default broadcaster ID returned by the stub session provider.
    /// </summary>
    private const string _broadcasterId = "12345";

    #endregion Private Constants

    #region Metadata

    /// <summary>
    /// Verifies static platform metadata and capability flags exposed by <see cref="TwitchChatPlatform"/>.
    /// </summary>
    [Fact]
    [Trait("Member", "SupportsNativeWarnings")]
    public void PlatformPropertiesExposeExpectedTwitchMetadataAndNativeWarnings()
    {
        using TwitchChatPlatform platform = new(new NullSessionProvider());

        _ = platform.PlatformId.Should().Be("twitch");
        _ = platform.DisplayName.Should().Be("Twitch");
        _ = platform.MaxMessageLength.Should().Be(500);
        _ = platform.SupportsNativeWarnings.Should().BeTrue();
        _ = platform.Capabilities.HasFlag(PlatformCapabilities.Chat).Should().BeTrue();
        _ = platform.Capabilities.HasFlag(PlatformCapabilities.Moderation).Should().BeTrue();
        _ = platform.Capabilities.HasFlag(PlatformCapabilities.Streaming).Should().BeTrue();
        _ = platform.Capabilities.HasFlag(PlatformCapabilities.PlatformManagedSharding).Should().BeTrue();
        _ = platform.Capabilities.HasFlag(PlatformCapabilities.DynamicPlatformShardScaling).Should().BeTrue();
        _ = platform.Capabilities.HasFlag(PlatformCapabilities.WebhookTransport).Should().BeTrue();
    }

    #endregion Metadata

    #region ConnectWorkspaceAsync

    /// <summary>
    /// Verifies that <see cref="TwitchChatPlatform.ConnectWorkspaceAsync"/> and <see cref="TwitchChatPlatform.DisconnectWorkspaceAsync"/> complete cleanly as no-ops.
    /// </summary>
    [Fact]
    [Trait("Member", "ConnectWorkspaceAsync")]
    public async Task ConnectAndDisconnectWorkspaceAsyncCompleteCleanly()
    {
        using TwitchChatPlatform platform = new(new NullSessionProvider());
        Guid workspaceId = Guid.CreateVersion7();

        await platform.ConnectWorkspaceAsync(workspaceId, TestContext.Current.CancellationToken);
        await platform.DisconnectWorkspaceAsync(workspaceId, TestContext.Current.CancellationToken);

        DefaultNodeTopology sinkTopology = new(new NodeBootstrapOptions { Mode = NodeMode.Sink, InstanceId = "sink-0" });
        using TwitchChatPlatform sinkPlatform = new(
            new NullSessionProvider(),
            nodeTopology: sinkTopology,
            shardRouter: new DefaultWorkspaceShardRouter(sinkTopology));
        _ = sinkPlatform.ShouldConnectWorkspace(workspaceId).Should().BeFalse();

        DefaultNodeTopology sourceTopology = new(new NodeBootstrapOptions
        {
            Mode = NodeMode.Source,
            InstanceId = "source-0",
            ShardId = 0,
            TotalShards = 2,
        });
        DefaultWorkspaceShardRouter sourceRouter = new(sourceTopology);
        using TwitchChatPlatform sourcePlatform = new(
            new NullSessionProvider(),
            nodeTopology: sourceTopology,
            shardRouter: sourceRouter);
        _ = sourcePlatform.ShouldConnectWorkspace(workspaceId).Should().Be(sourceRouter.IsWorkspaceOwnedByCurrentNode(workspaceId));
    }

    /// <summary>
    /// Verifies that <see cref="TwitchChatPlatform"/> reacts to <see cref="IPartitionLeaseCoordinator.OwnershipChanged"/>
    /// for the <c>source</c> role by disconnecting released workspaces and connecting newly acquired workspaces.
    /// </summary>
    [Fact]
    [Trait("Member", "HandlePartitionOwnershipChangedAsync")]
    public async Task OwnershipChangedRebalanceDisconnectsReleasedAndConnectsAcquiredWorkspaces()
    {
        StubWebSocketTransport transport = new();
        StubEventSubApiClient apiClient = new();
        EventSubConnectionPool pool = new(new TwitchEventSubNotificationDispatcher(), transport, apiClient, new FakeTimeProvider());
        await using (pool.ConfigureAwait(true))
        {
            using TwitchSession session = CreateSession(new Uri("http://127.0.0.1/helix"), Scope.UserReadChat);
            using StubSessionProvider provider = new(session);
            Guid wsA = Guid.CreateVersion7();
            Guid wsB = Guid.CreateVersion7();
            Dictionary<Guid, int> bucketMap = new()
            {
                [wsA] = 0,
                [wsB] = 1,
            };
            DynamicOwnershipRouter router = new(bucketMap, ownedBuckets: [0]);
            StubPartitionLeaseCoordinator leaseCoordinator = new();

            using TwitchChatPlatform platform = new(
                provider,
                nodeTopology: new DefaultNodeTopology(new NodeBootstrapOptions { Mode = NodeMode.Source, InstanceId = "src-a" }),
                shardRouter: router,
                eventSubPool: pool,
                partitionLeaseCoordinator: leaseCoordinator);

            _ = transport.EnqueueNextConnection("ws-a");
            await platform.ConnectWorkspaceAsync(wsA, TestContext.Current.CancellationToken);
            await platform.ConnectWorkspaceAsync(wsB, TestContext.Current.CancellationToken);
            _ = pool.GetWorkspaceShardSnapshots(wsA).Should().ContainSingle();
            _ = pool.GetWorkspaceShardSnapshots(wsB).Should().BeEmpty();

            router.SetOwnedBuckets([1]);
            _ = transport.EnqueueNextConnection("ws-b");
            await platform.HandlePartitionOwnershipChangedAsync(
                new PartitionOwnershipChangedEventArgs("source", [1], [1], [0]),
                TestContext.Current.CancellationToken);

            _ = pool.GetWorkspaceShardSnapshots(wsA).Should().BeEmpty();
            _ = pool.GetWorkspaceShardSnapshots(wsB).Should().ContainSingle();
        }
    }

    private sealed class DynamicOwnershipRouter(Dictionary<Guid, int> buckets, IEnumerable<int> ownedBuckets) : IWorkspaceShardRouter
    {
        private HashSet<int> _owned = [.. ownedBuckets];

        public void SetOwnedBuckets(IEnumerable<int> newOwned) => this._owned = [.. newOwned];

        public bool IsWorkspaceOwnedByCurrentNode(Guid workspaceId) =>
            buckets.TryGetValue(workspaceId, out int bucket) && this._owned.Contains(bucket);

        public int GetShardForWorkspace(Guid workspaceId) => buckets.GetValueOrDefault(workspaceId);
    }

    private sealed class StubPartitionLeaseCoordinator : IPartitionLeaseCoordinator
    {
        public ShardAssignmentMode AssignmentMode => ShardAssignmentMode.DynamicLease;

        public int VirtualBucketCount => 2;

        public event EventHandler<PartitionOwnershipChangedEventArgs>? OwnershipChanged
        {
            add { }
            remove { }
        }

        public IReadOnlyCollection<int> GetOwnedBuckets(string role) => [];

        public bool IsBucketOwned(string role, int bucketId) => false;

        public long? GetFencingToken(string role, int bucketId) => null;

        public ValueTask TriggerRebalanceAsync(CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
    }

    /// <summary>
    /// Verifies that <see cref="TwitchChatPlatform.ConnectWorkspaceAsync"/> subscribes to chat and suspicious-user topics,
    /// remains idempotent per workspace, and <see cref="TwitchChatPlatform.DisconnectWorkspaceAsync"/> tears down the workspace shards.
    /// </summary>
    [Fact]
    [Trait("Member", "ConnectWorkspaceAsync")]
    public async Task ConnectWorkspaceAsyncWhenChatAndSuspiciousScopesPresentSubscribesIdempotentlyAndDisconnects()
    {
        StubWebSocketTransport transport = new();
        StubEventSubApiClient apiClient = new();
        TwitchEventSubNotificationDispatcher dispatcher = new();
        EventSubConnectionPool pool = new(dispatcher, transport, apiClient, new FakeTimeProvider());
        await using (pool.ConfigureAwait(true))
        {
            _ = transport.EnqueueNextConnection("ws-chat-1");
            using TwitchSession session = CreateSession(
                new Uri("http://127.0.0.1/helix"),
                Scope.UserReadChat,
                Scope.ModeratorReadSuspiciousUsers);
            using StubSessionProvider provider = new(session);
            using TwitchChatPlatform platform = new(provider, eventSubPool: pool);
            Guid workspaceId = Guid.CreateVersion7();

            await platform.ConnectWorkspaceAsync(workspaceId, TestContext.Current.CancellationToken);
            await platform.ConnectWorkspaceAsync(workspaceId, TestContext.Current.CancellationToken);

            _ = apiClient.CreatedParameters.Should().HaveCount(2);
            _ = apiClient.CreatedParameters[0].Type.Should().Be(TwitchChannelChatMessage.Type);
            _ = apiClient.CreatedParameters[0].Version.Should().Be(TwitchChannelChatMessage.Version);
            _ = apiClient.CreatedParameters[0].Condition.Should().BeOfType<BroadcasterAndUserIdCondition>()
                .Which.Should().BeEquivalentTo(new BroadcasterAndUserIdCondition
                {
                    BroadcasterUserId = _broadcasterId,
                    UserId = _broadcasterId,
                });

            _ = apiClient.CreatedParameters[1].Type.Should().Be(TwitchSuspiciousUserMessage.Type);
            _ = apiClient.CreatedParameters[1].Version.Should().Be(TwitchSuspiciousUserMessage.Version);
            _ = apiClient.CreatedParameters[1].Condition.Should().BeOfType<BroadcasterAndModeratorUserIdCondition>()
                .Which.Should().BeEquivalentTo(new BroadcasterAndModeratorUserIdCondition
                {
                    BroadcasterUserId = _broadcasterId,
                    ModeratorUserId = _broadcasterId,
                });

            _ = pool.GetWorkspaceShardSnapshots(workspaceId).Should().ContainSingle();

            await platform.DisconnectWorkspaceAsync(workspaceId, TestContext.Current.CancellationToken);
            _ = pool.GetWorkspaceShardSnapshots(workspaceId).Should().BeEmpty();

            _ = transport.EnqueueNextConnection("ws-chat-2");
            await platform.ConnectWorkspaceAsync(workspaceId, TestContext.Current.CancellationToken);
            _ = apiClient.CreatedParameters.Should().HaveCount(4);
        }
    }

    /// <summary>
    /// Verifies scope gating in <see cref="TwitchChatPlatform.ConnectWorkspaceAsync"/> across null, single-scope, and empty scope collections,
    /// as well as preferring <see cref="TwitchToken.UserId"/> when populated.
    /// </summary>
    [Fact]
    [Trait("Member", "ConnectWorkspaceAsync")]
    public async Task ConnectWorkspaceAsyncRespectsScopeGatingAndTokenUserId()
    {
        StubWebSocketTransport transport = new();
        StubEventSubApiClient apiClient = new();
        EventSubConnectionPool pool = new(new TwitchEventSubNotificationDispatcher(), transport, apiClient, new FakeTimeProvider());
        await using (pool.ConfigureAwait(true))
        {
            _ = transport.EnqueueNextConnection("ws-1");
            using TwitchSession nullScopesSession = new()
            {
                CustomClientId = "twitch-client",
                Token = new TwitchToken
                {
                    OAuth = _testOAuthToken,
                    Type = TwitchToken.TokenType.User,
                    UserId = "mod-777",
                    Scopes = null,
                },
            };
            using StubSessionProvider nullScopesProvider = new(nullScopesSession);
            using TwitchChatPlatform nullScopesPlatform = new(nullScopesProvider, eventSubPool: pool);
            Guid ws1 = Guid.CreateVersion7();

            await nullScopesPlatform.ConnectWorkspaceAsync(ws1, TestContext.Current.CancellationToken);
            _ = apiClient.CreatedParameters.Should().ContainSingle();
            _ = apiClient.CreatedParameters[0].Type.Should().Be(TwitchChannelChatMessage.Type);
            _ = apiClient.CreatedParameters[0].Condition.Should().BeOfType<BroadcasterAndUserIdCondition>()
                .Which.UserId.Should().Be("mod-777");

            _ = transport.EnqueueNextConnection("ws-2");
            using TwitchSession modOnlySession = new()
            {
                CustomClientId = "twitch-client",
                Token = new TwitchToken
                {
                    OAuth = _testOAuthToken,
                    Type = TwitchToken.TokenType.User,
                    UserId = "mod-888",
                    Scopes = [Scope.ModeratorReadSuspiciousUsers],
                },
            };
            using StubSessionProvider modOnlyProvider = new(modOnlySession);
            using TwitchChatPlatform modOnlyPlatform = new(modOnlyProvider, eventSubPool: pool);
            Guid ws2 = Guid.CreateVersion7();

            await modOnlyPlatform.ConnectWorkspaceAsync(ws2, TestContext.Current.CancellationToken);
            _ = apiClient.CreatedParameters.Should().HaveCount(2);
            _ = apiClient.CreatedParameters[1].Type.Should().Be(TwitchSuspiciousUserMessage.Type);
            _ = apiClient.CreatedParameters[1].Condition.Should().BeOfType<BroadcasterAndModeratorUserIdCondition>()
                .Which.ModeratorUserId.Should().Be("mod-888");

            using TwitchSession emptyScopesSession = CreateSession(new Uri("http://127.0.0.1/helix"));
            using StubSessionProvider emptyScopesProvider = new(emptyScopesSession);
            using TwitchChatPlatform emptyScopesPlatform = new(emptyScopesProvider, eventSubPool: pool);

            await emptyScopesPlatform.ConnectWorkspaceAsync(Guid.CreateVersion7(), TestContext.Current.CancellationToken);
            _ = apiClient.CreatedParameters.Should().HaveCount(2);
        }
    }

    /// <summary>
    /// Verifies that <see cref="TwitchChatPlatform.ConnectWorkspaceAsync"/> releases workspace tracking when subscription creation fails so retries succeed.
    /// </summary>
    [Fact]
    [Trait("Member", "ConnectWorkspaceAsync")]
    public async Task ConnectWorkspaceAsyncWhenSubscribeFailsReleasesTrackingForRetry()
    {
        StubWebSocketTransport transport = new();
        StubEventSubApiClient apiClient = new() { FailNextCreateCount = 1 };
        EventSubConnectionPool pool = new(new TwitchEventSubNotificationDispatcher(), transport, apiClient, new FakeTimeProvider());
        await using (pool.ConfigureAwait(true))
        {
            _ = transport.EnqueueNextConnection("ws-retry");
            using TwitchSession session = CreateSession(new Uri("http://127.0.0.1/helix"), Scope.UserReadChat);
            using StubSessionProvider provider = new(session);
            using TwitchChatPlatform platform = new(provider, eventSubPool: pool);
            Guid workspaceId = Guid.CreateVersion7();

            Func<Task> failedConnect = async () => await platform
                .ConnectWorkspaceAsync(workspaceId, TestContext.Current.CancellationToken)
                .ConfigureAwait(false);
            _ = await failedConnect.Should().ThrowAsync<InvalidOperationException>();

            await platform.ConnectWorkspaceAsync(workspaceId, TestContext.Current.CancellationToken);
            _ = apiClient.CreatedParameters.Should().ContainSingle();
            _ = apiClient.CreatedParameters[0].Type.Should().Be(TwitchChannelChatMessage.Type);
        }
    }

    /// <summary>
    /// Verifies that <see cref="TwitchChatPlatform.ConnectWorkspaceAsync"/> skips or returns cleanly for non-owning topology,
    /// missing lease, blank broadcaster ID, and non-user tokens.
    /// </summary>
    [Fact]
    [Trait("Member", "ConnectWorkspaceAsync")]
    public async Task ConnectWorkspaceAsyncWhenTopologySkippedOrSessionInvalidDoesNotSubscribe()
    {
        StubWebSocketTransport transport = new();
        StubEventSubApiClient apiClient = new();
        EventSubConnectionPool pool = new(new TwitchEventSubNotificationDispatcher(), transport, apiClient, new FakeTimeProvider());
        await using (pool.ConfigureAwait(true))
        {
            Guid workspaceId = Guid.CreateVersion7();
            DefaultNodeTopology sinkTopology = new(new NodeBootstrapOptions { Mode = NodeMode.Sink, InstanceId = "sink-0" });
            using TwitchChatPlatform sinkPlatform = new(
                new NullSessionProvider(),
                nodeTopology: sinkTopology,
                shardRouter: new DefaultWorkspaceShardRouter(sinkTopology),
                eventSubPool: pool);
            await sinkPlatform.ConnectWorkspaceAsync(workspaceId, TestContext.Current.CancellationToken);

            using TwitchChatPlatform nullLeasePlatform = new(new NullSessionProvider(), eventSubPool: pool);
            await nullLeasePlatform.ConnectWorkspaceAsync(workspaceId, TestContext.Current.CancellationToken);

            using TwitchSession appSession = new()
            {
                CustomClientId = "twitch-client",
                Token = new TwitchToken
                {
                    OAuth = _testOAuthToken,
                    Type = TwitchToken.TokenType.App,
                },
            };
            using StubSessionProvider appProvider = new(appSession);
            using TwitchChatPlatform appPlatform = new(appProvider, eventSubPool: pool);
            await appPlatform.ConnectWorkspaceAsync(workspaceId, TestContext.Current.CancellationToken);

            using TwitchSession userSession = CreateSession(new Uri("http://127.0.0.1/helix"), Scope.UserReadChat);
            using BlankBroadcasterSessionProvider blankProvider = new(userSession);
            using TwitchChatPlatform blankBroadcasterPlatform = new(blankProvider, eventSubPool: pool);
            await blankBroadcasterPlatform.ConnectWorkspaceAsync(workspaceId, TestContext.Current.CancellationToken);

            _ = transport.ConnectCalls.Should().BeEmpty();
            _ = apiClient.CreatedParameters.Should().BeEmpty();
        }
    }

    #endregion ConnectWorkspaceAsync

    #region SendMessageAsync

    /// <summary>
    /// Verifies that <see cref="TwitchChatPlatform.SendMessageAsync"/> throws <see cref="ArgumentException"/> when <c>message</c> is null or whitespace.
    /// </summary>
    /// <param name="message">The invalid message input.</param>
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [Trait("Member", "SendMessageAsync")]
    public async Task SendMessageAsyncWhenMessageIsNullOrWhitespaceThrowsArgumentException(string? message)
    {
        using TwitchChatPlatform platform = new(new NullSessionProvider());

        Func<Task> action = async () => await platform
            .SendMessageAsync(Guid.CreateVersion7(), _broadcasterId, message!, cancellationToken: TestContext.Current.CancellationToken)
            .ConfigureAwait(false);

        _ = await action.Should().ThrowAsync<ArgumentException>();
    }

    /// <summary>
    /// Verifies that <see cref="TwitchChatPlatform.SendMessageAsync"/> returns gracefully when no session lease is available.
    /// </summary>
    [Fact]
    [Trait("Member", "SendMessageAsync")]
    public async Task SendMessageAsyncWhenNoSessionLeaseAvailableCompletesGracefully()
    {
        using TwitchChatPlatform platform = new(new NullSessionProvider());

        await platform.SendMessageAsync(
            Guid.CreateVersion7(),
            _broadcasterId,
            "Hello chat!",
            cancellationToken: TestContext.Current.CancellationToken);
    }

    /// <summary>
    /// Verifies that <see cref="TwitchChatPlatform.SendMessageAsync"/> sends <c>POST /chat/messages</c> with expected payload fields.
    /// </summary>
    [Fact]
    [Trait("Member", "SendMessageAsync")]
    public async Task SendMessageAsyncWhenSessionAvailablePostsToChatMessagesEndpoint()
    {
        TwitchHelixMockServer server = await TwitchHelixMockServer
            .StartAsync(TestContext.Current.CancellationToken)
            .ConfigureAwait(true);

        await using (server.ConfigureAwait(true))
        {
            server.RegisterJsonResponse(
                "POST",
                "/helix/chat/messages",
                new { data = new[] { new { message_id = "msg-1", is_sent = true } } });

            using TwitchSession session = CreateSession(server.HelixBaseUri, Scope.UserWriteChat);
            using StubSessionProvider provider = new(session);
            using TwitchChatPlatform platform = new(provider);

            await platform.SendMessageAsync(
                Guid.CreateVersion7(),
                string.Empty,
                "Hello Twitch!",
                replyToMessageId: "parent-42",
                cancellationToken: TestContext.Current.CancellationToken);

            _ = server.CountRequests("/helix/chat/messages").Should().Be(1);
            RecordedHelixRequest request = server.RecordedRequests.Should().ContainSingle().Subject;
            _ = request.Method.Should().Be("POST");

            using JsonDocument doc = JsonDocument.Parse(request.Body);
            _ = doc.RootElement.GetProperty("broadcaster_id").GetString().Should().Be(_broadcasterId);
            _ = doc.RootElement.GetProperty("sender_id").GetString().Should().Be(_broadcasterId);
            _ = doc.RootElement.GetProperty("message").GetString().Should().Be("Hello Twitch!");
            _ = doc.RootElement.GetProperty("reply_parent_message_id").GetString().Should().Be("parent-42");
        }
    }

    #endregion SendMessageAsync

    #region WarnUserAsync

    /// <summary>
    /// Verifies that <see cref="TwitchChatPlatform.WarnUserAsync"/> invokes <c>POST /moderation/warnings</c> with a clamped reason and returns <see langword="true"/> on 200.
    /// </summary>
    [Fact]
    [Trait("Member", "WarnUserAsync")]
    public async Task WarnUserAsyncWhenReasonExceeds500CharsAndApiReturns200ClampsReasonAndReturnsTrue()
    {
        TwitchHelixMockServer server = await TwitchHelixMockServer
            .StartAsync(TestContext.Current.CancellationToken)
            .ConfigureAwait(true);

        await using (server.ConfigureAwait(true))
        {
            server.RegisterJsonResponse(
                "POST",
                "/helix/moderation/warnings",
                new
                {
                    data = new[]
                    {
                        new
                        {
                            broadcaster_id = _broadcasterId,
                            user_id = "99999",
                            moderator_id = _broadcasterId,
                            reason = new string('w', 500),
                        },
                    },
                });

            using TwitchSession session = CreateSession(server.HelixBaseUri, Scope.ModeratorManageWarnings);
            using StubSessionProvider provider = new(session);
            using TwitchChatPlatform platform = new(provider);
            string longReason = new('w', 650);

            bool result = await platform.WarnUserAsync(
                Guid.CreateVersion7(),
                "channel-777",
                "99999",
                longReason,
                TestContext.Current.CancellationToken);

            _ = result.Should().BeTrue();
            _ = server.CountRequests("/helix/moderation/warnings").Should().Be(1);

            RecordedHelixRequest request = server.RecordedRequests.Should().ContainSingle().Subject;
            _ = request.Method.Should().Be("POST");
            _ = request.Query["broadcaster_id"].Should().ContainSingle().Which.Should().Be("channel-777");
            _ = request.Query["moderator_id"].Should().ContainSingle().Which.Should().Be(_broadcasterId);

            using JsonDocument doc = JsonDocument.Parse(request.Body);
            JsonElement data = doc.RootElement.GetProperty("data");
            _ = data.GetProperty("user_id").GetString().Should().Be("99999");
            string? sentReason = data.GetProperty("reason").GetString();
            _ = sentReason.Should().NotBeNull();
            _ = sentReason.Length.Should().Be(500);
        }
    }

    /// <summary>
    /// Verifies that <see cref="TwitchChatPlatform.WarnUserAsync"/> substitutes the default warning reason when given whitespace.
    /// </summary>
    [Fact]
    [Trait("Member", "WarnUserAsync")]
    public async Task WarnUserAsyncWhenReasonIsWhitespaceUsesDefaultReasonAndReturnsTrue()
    {
        TwitchHelixMockServer server = await TwitchHelixMockServer
            .StartAsync(TestContext.Current.CancellationToken)
            .ConfigureAwait(true);

        await using (server.ConfigureAwait(true))
        {
            server.RegisterJsonResponse(
                "POST",
                "/helix/moderation/warnings",
                new
                {
                    data = new[]
                    {
                        new
                        {
                            broadcaster_id = _broadcasterId,
                            user_id = "99999",
                            moderator_id = _broadcasterId,
                            reason = "Moderation warning",
                        },
                    },
                });

            using TwitchSession session = CreateSession(server.HelixBaseUri, Scope.ModeratorManageWarnings);
            using StubSessionProvider provider = new(session);
            using TwitchChatPlatform platform = new(provider);

            bool result = await platform.WarnUserAsync(
                Guid.CreateVersion7(),
                _broadcasterId,
                "99999",
                "   ",
                TestContext.Current.CancellationToken);

            _ = result.Should().BeTrue();
            RecordedHelixRequest request = server.RecordedRequests.Should().ContainSingle().Subject;
            using JsonDocument doc = JsonDocument.Parse(request.Body);
            _ = doc.RootElement.GetProperty("data").GetProperty("reason").GetString().Should().Be("Moderation warning");
        }
    }

    /// <summary>
    /// Verifies that <see cref="TwitchChatPlatform.WarnUserAsync"/> returns <see langword="false"/> gracefully when Helix returns an error status code.
    /// </summary>
    /// <param name="statusCode">The HTTP error status returned by the mock Helix server.</param>
    [Theory]
    [InlineData(StatusCodes.Status401Unauthorized)]
    [InlineData(StatusCodes.Status403Forbidden)]
    [InlineData(StatusCodes.Status400BadRequest)]
    [InlineData(StatusCodes.Status404NotFound)]
    [InlineData(StatusCodes.Status409Conflict)]
    [Trait("Member", "WarnUserAsync")]
    public async Task WarnUserAsyncWhenHelixReturnsErrorStatusReturnsFalseGracefully(int statusCode)
    {
        TwitchHelixMockServer server = await TwitchHelixMockServer
            .StartAsync(TestContext.Current.CancellationToken)
            .ConfigureAwait(true);

        await using (server.ConfigureAwait(true))
        {
            server.RegisterJsonResponse(
                "POST",
                "/helix/moderation/warnings",
                new { error = "Error", status = statusCode, message = "Denied" },
                statusCode);

            using TwitchSession session = CreateSession(server.HelixBaseUri, Scope.ModeratorManageWarnings);
            using StubSessionProvider provider = new(session);
            using TwitchChatPlatform platform = new(provider);

            bool result = await platform.WarnUserAsync(
                Guid.CreateVersion7(),
                _broadcasterId,
                "99999",
                "Please follow chat rules",
                TestContext.Current.CancellationToken);

            _ = result.Should().BeFalse();
            _ = server.CountRequests("/helix/moderation/warnings").Should().Be(1);
        }
    }

    /// <summary>
    /// Verifies that <see cref="TwitchChatPlatform.WarnUserAsync"/> returns <see langword="false"/> gracefully when the token lacks the <c>moderator:manage:warnings</c> scope.
    /// </summary>
    [Fact]
    [Trait("Member", "WarnUserAsync")]
    public async Task WarnUserAsyncWhenTokenMissingWarningsScopeReturnsFalseGracefully()
    {
        TwitchHelixMockServer server = await TwitchHelixMockServer
            .StartAsync(TestContext.Current.CancellationToken)
            .ConfigureAwait(true);

        await using (server.ConfigureAwait(true))
        {
            using TwitchSession session = CreateSession(server.HelixBaseUri, Scope.UserWriteChat);
            using StubSessionProvider provider = new(session);
            using TwitchChatPlatform platform = new(provider);

            bool result = await platform.WarnUserAsync(
                Guid.CreateVersion7(),
                _broadcasterId,
                "99999",
                "Please follow chat rules",
                TestContext.Current.CancellationToken);

            _ = result.Should().BeFalse();
            _ = server.RecordedRequests.Should().BeEmpty();
        }
    }

    /// <summary>
    /// Verifies that <see cref="TwitchChatPlatform.WarnUserAsync"/> returns <see langword="false"/> when no session lease is available.
    /// </summary>
    [Fact]
    [Trait("Member", "WarnUserAsync")]
    public async Task WarnUserAsyncWhenNoSessionLeaseAvailableReturnsFalse()
    {
        using TwitchChatPlatform platform = new(new NullSessionProvider());

        bool result = await platform.WarnUserAsync(
            Guid.CreateVersion7(),
            _broadcasterId,
            "99999",
            "Please follow chat rules",
            TestContext.Current.CancellationToken);

        _ = result.Should().BeFalse();
    }

    #endregion WarnUserAsync

    #region DeleteMessageAsync

    /// <summary>
    /// Verifies that <see cref="TwitchChatPlatform.DeleteMessageAsync"/> invokes <c>DELETE /moderation/chat</c> with <c>message_id</c>.
    /// </summary>
    [Fact]
    [Trait("Member", "DeleteMessageAsync")]
    public async Task DeleteMessageAsyncWhenSessionAvailableSendsDeleteModerationChatRequest()
    {
        TwitchHelixMockServer server = await TwitchHelixMockServer
            .StartAsync(TestContext.Current.CancellationToken)
            .ConfigureAwait(true);

        await using (server.ConfigureAwait(true))
        {
            server.RegisterStatusCode("DELETE", "/helix/moderation/chat", StatusCodes.Status204NoContent);

            using TwitchSession session = CreateSession(server.HelixBaseUri, Scope.ModeratorManageChatMessages);
            using StubSessionProvider provider = new(session);
            using TwitchChatPlatform platform = new(provider);

            await platform.DeleteMessageAsync(
                Guid.CreateVersion7(),
                "channel-777",
                "msg-123",
                TestContext.Current.CancellationToken);

            _ = server.CountRequests("/helix/moderation/chat").Should().Be(1);
            RecordedHelixRequest request = server.RecordedRequests.Should().ContainSingle().Subject;
            _ = request.Method.Should().Be("DELETE");
            _ = request.Query["broadcaster_id"].Should().ContainSingle().Which.Should().Be("channel-777");
            _ = request.Query["moderator_id"].Should().ContainSingle().Which.Should().Be(_broadcasterId);
            _ = request.Query["message_id"].Should().ContainSingle().Which.Should().Be("msg-123");
        }
    }

    #endregion DeleteMessageAsync

    #region TimeoutUserAsync

    /// <summary>
    /// Verifies that <see cref="TwitchChatPlatform.TimeoutUserAsync"/> invokes <c>POST /moderation/bans</c> with duration clamped to <c>[1, 1_209_600]</c> and reason clamped to 500 characters.
    /// </summary>
    /// <param name="inputSeconds">The requested timeout duration in seconds.</param>
    /// <param name="expectedClampedSeconds">The expected clamped duration sent to Helix.</param>
    [Theory]
    [InlineData(0, 1)]
    [InlineData(300, 300)]
    [InlineData(2_500_000, 1_209_600)]
    [Trait("Member", "TimeoutUserAsync")]
    public async Task TimeoutUserAsyncClampsDurationAndReasonAndPostsBanRequest(
        int inputSeconds,
        long expectedClampedSeconds)
    {
        TwitchHelixMockServer server = await TwitchHelixMockServer
            .StartAsync(TestContext.Current.CancellationToken)
            .ConfigureAwait(true);

        await using (server.ConfigureAwait(true))
        {
            server.RegisterJsonResponse(
                "POST",
                "/helix/moderation/bans",
                new
                {
                    data = new[]
                    {
                        new
                        {
                            broadcaster_id = _broadcasterId,
                            moderator_id = _broadcasterId,
                            user_id = "99999",
                            created_at = DateTime.UtcNow,
                            end_time = DateTime.UtcNow.AddSeconds(expectedClampedSeconds),
                        },
                    },
                });

            using TwitchSession session = CreateSession(server.HelixBaseUri, Scope.ModeratorManageBannedUsers);
            using StubSessionProvider provider = new(session);
            using TwitchChatPlatform platform = new(provider);
            string longReason = new('t', 600);

            await platform.TimeoutUserAsync(
                Guid.CreateVersion7(),
                _broadcasterId,
                "99999",
                TimeSpan.FromSeconds(inputSeconds),
                longReason,
                TestContext.Current.CancellationToken);

            _ = server.CountRequests("/helix/moderation/bans").Should().Be(1);
            RecordedHelixRequest request = server.RecordedRequests.Should().ContainSingle().Subject;
            _ = request.Method.Should().Be("POST");
            _ = request.Query["broadcaster_id"].Should().ContainSingle().Which.Should().Be(_broadcasterId);
            _ = request.Query["moderator_id"].Should().ContainSingle().Which.Should().Be(_broadcasterId);

            using JsonDocument doc = JsonDocument.Parse(request.Body);
            JsonElement data = doc.RootElement.GetProperty("data");
            _ = data.GetProperty("user_id").GetString().Should().Be("99999");
            _ = data.GetProperty("duration").GetInt64().Should().Be(expectedClampedSeconds);
            string? sentReason = data.GetProperty("reason").GetString();
            _ = sentReason.Should().NotBeNull();
            _ = sentReason.Length.Should().Be(500);
        }
    }

    #endregion TimeoutUserAsync

    #region BanUserAsync

    /// <summary>
    /// Verifies that <see cref="TwitchChatPlatform.BanUserAsync"/> invokes <c>POST /moderation/bans</c> without a duration and with a clamped reason.
    /// </summary>
    [Fact]
    [Trait("Member", "BanUserAsync")]
    public async Task BanUserAsyncPostsBanRequestWithoutDuration()
    {
        TwitchHelixMockServer server = await TwitchHelixMockServer
            .StartAsync(TestContext.Current.CancellationToken)
            .ConfigureAwait(true);

        await using (server.ConfigureAwait(true))
        {
            server.RegisterJsonResponse(
                "POST",
                "/helix/moderation/bans",
                new
                {
                    data = new[]
                    {
                        new
                        {
                            broadcaster_id = _broadcasterId,
                            moderator_id = _broadcasterId,
                            user_id = "99999",
                            created_at = DateTime.UtcNow,
                        },
                    },
                });

            using TwitchSession session = CreateSession(server.HelixBaseUri, Scope.ModeratorManageBannedUsers);
            using StubSessionProvider provider = new(session);
            using TwitchChatPlatform platform = new(provider);

            await platform.BanUserAsync(
                Guid.CreateVersion7(),
                _broadcasterId,
                "99999",
                new string('b', 550),
                TestContext.Current.CancellationToken);

            _ = server.CountRequests("/helix/moderation/bans").Should().Be(1);
            RecordedHelixRequest request = server.RecordedRequests.Should().ContainSingle().Subject;
            _ = request.Method.Should().Be("POST");

            using JsonDocument doc = JsonDocument.Parse(request.Body);
            JsonElement data = doc.RootElement.GetProperty("data");
            _ = data.GetProperty("user_id").GetString().Should().Be("99999");
            if (data.TryGetProperty("duration", out JsonElement durationElement))
            {
                _ = durationElement.ValueKind.Should().Be(JsonValueKind.Null);
            }

            string? sentReason = data.GetProperty("reason").GetString();
            _ = sentReason.Should().NotBeNull();
            _ = sentReason.Length.Should().Be(500);
        }
    }

    #endregion BanUserAsync

    #region SetShieldModeAsync

    /// <summary>
    /// Verifies that <see cref="TwitchChatPlatform.SetShieldModeAsync"/> invokes <c>PUT /moderation/shield_mode</c> with <c>is_active</c>.
    /// </summary>
    /// <param name="isActive">The Shield Mode activation flag.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    [Trait("Member", "SetShieldModeAsync")]
    public async Task SetShieldModeAsyncSendsPutShieldModeRequestWithExpectedFlag(bool isActive)
    {
        TwitchHelixMockServer server = await TwitchHelixMockServer
            .StartAsync(TestContext.Current.CancellationToken)
            .ConfigureAwait(true);

        await using (server.ConfigureAwait(true))
        {
            server.RegisterJsonResponse(
                "PUT",
                "/helix/moderation/shield_mode",
                new
                {
                    data = new[]
                    {
                        new
                        {
                            is_active = isActive,
                            moderator_id = _broadcasterId,
                            moderator_name = "broadcaster",
                            moderator_login = "broadcaster",
                        },
                    },
                });

            using TwitchSession session = CreateSession(server.HelixBaseUri, Scope.ModeratorManageShieldMode);
            using StubSessionProvider provider = new(session);
            using TwitchChatPlatform platform = new(provider);

            await platform.SetShieldModeAsync(
                Guid.CreateVersion7(),
                _broadcasterId,
                isActive,
                TestContext.Current.CancellationToken);

            _ = server.CountRequests("/helix/moderation/shield_mode").Should().Be(1);
            RecordedHelixRequest request = server.RecordedRequests.Should().ContainSingle().Subject;
            _ = request.Method.Should().Be("PUT");
            _ = request.Query["broadcaster_id"].Should().ContainSingle().Which.Should().Be(_broadcasterId);
            _ = request.Query["moderator_id"].Should().ContainSingle().Which.Should().Be(_broadcasterId);

            using JsonDocument doc = JsonDocument.Parse(request.Body);
            _ = doc.RootElement.GetProperty("is_active").GetBoolean().Should().Be(isActive);
        }
    }

    #endregion SetShieldModeAsync

    #region DependencyInjection

    /// <summary>
    /// Verifies that <see cref="TwitchPluginStartup"/> registers <see cref="TwitchChatPlatform"/> as a singleton <see cref="IChatPlatform"/> without captive-scope violations.
    /// </summary>
    [Fact]
    [Trait("Member", "ConfigureServices")]
    public async Task TwitchPluginStartupRegistersTwitchChatPlatformAsSingletonWithoutScopeValidationErrors()
    {
        ServiceCollection services = new();
        IConfiguration configuration = new ConfigurationBuilder().Build();
        _ = services.AddLogging();
        _ = services.AddScoped<IPlatformSessionCredentialProvider>(static _ => new NullCredentialProvider());
        _ = services.AddStreamActionsCore(configuration);

        PluginHostEnvironment environment = new(
            "StreamActions.Twitch.UI",
            new DefaultNodeTopology(new NodeBootstrapOptions()));

        new TwitchPluginStartup().ConfigureServices(services, environment);

        ServiceProvider provider = services.BuildServiceProvider(new ServiceProviderOptions
        {
            ValidateScopes = true,
        });

        await using (provider.ConfigureAwait(false))
        {
            IReadOnlyList<IChatPlatform> platforms = [.. provider.GetServices<IChatPlatform>()];
            TwitchChatPlatform twitchPlatform = platforms.OfType<TwitchChatPlatform>().Should().ContainSingle().Subject;

            bool result = await twitchPlatform.WarnUserAsync(
                Guid.CreateVersion7(),
                _broadcasterId,
                "99999",
                "Scope check",
                TestContext.Current.CancellationToken);

            _ = result.Should().BeFalse();
        }
    }

    #endregion DependencyInjection

    #region Private Helpers

    /// <summary>
    /// Creates a user-scoped <see cref="TwitchSession"/> configured for <paramref name="helixBaseUri"/> with <paramref name="scopes"/>.
    /// </summary>
    /// <param name="helixBaseUri">The mock Helix server base URI.</param>
    /// <param name="scopes">The OAuth scopes granted to the session token.</param>
    /// <returns>A configured <see cref="TwitchSession"/>.</returns>
    private static TwitchSession CreateSession(Uri helixBaseUri, params Scope[] scopes) =>
        new()
        {
            CustomBaseUri = helixBaseUri,
            CustomClientId = "twitch-client",
            Token = new TwitchToken
            {
                OAuth = _testOAuthToken,
                Type = TwitchToken.TokenType.User,
                Scopes = [.. scopes],
            },
        };

    #endregion Private Helpers

    #region ContentFeedProvider

    /// <summary>
    /// Verifies that <see cref="TwitchContentFeedProvider"/> degrades gracefully to empty when unconfigured and maps Twitch clips when available.
    /// </summary>
    [Fact]
    [Trait("Member", "GetLatestItemsAsync")]
    public async Task TwitchContentFeedProviderReturnsEmptyWhenUnconfiguredAndMapsClipsWhenConfigured()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Guid workspaceId = Guid.NewGuid();

        TwitchContentFeedProvider unconfigured = new(new NullSessionProvider());
        IReadOnlyList<PlatformContentFeedItem> emptyItems = await unconfigured.GetLatestItemsAsync(workspaceId, maxResults: 5, ct);
        _ = unconfigured.PlatformId.Should().Be("twitch");
        _ = emptyItems.Should().BeEmpty();

        DateTime createdUtc = new(2026, 6, 15, 19, 30, 0, DateTimeKind.Utc);
        using TwitchSession session = CreateSession(new Uri("http://127.0.0.1/helix"));
        using StubSessionProvider sessionProvider = new(session);

        TwitchContentFeedProvider configured = new(
            sessionProvider,
            getClips: (s, broadcasterId, first) =>
            {
                _ = s;
                _ = broadcasterId.Should().Be("12345");
                _ = first.Should().Be(3);
                return Task.FromResult<ResponseData<Clip>?>(new ResponseData<Clip>
                {
                    Status = HttpStatusCode.OK,
                    Data =
                    [
                        new Clip
                        {
                            Id = "clip-1",
                            Title = "Clutch Play",
                            Url = new Uri("https://clips.twitch.tv/ClutchPlay"),
                            ThumbnailUrl = new Uri("https://clips-media-assets2.twitch.tv/thumb.jpg"),
                            BroadcasterName = "Streamer",
                            CreatedAt = createdUtc,
                        },
                    ],
                });
            });

        IReadOnlyList<PlatformContentFeedItem> items = await configured.GetLatestItemsAsync(workspaceId, maxResults: 3, ct);
        _ = items.Should().ContainSingle();
        PlatformContentFeedItem item = items[0];
        _ = item.PlatformId.Should().Be("twitch");
        _ = item.ContentId.Should().Be("clip-1");
        _ = item.Title.Should().Be("Clutch Play");
        _ = item.Url.Should().Be(new Uri("https://clips.twitch.tv/ClutchPlay"));
        _ = item.PublishedAtUtc.Should().Be(new DateTimeOffset(createdUtc, TimeSpan.Zero));
        _ = item.AuthorName.Should().Be("Streamer");
        _ = item.ContentType.Should().Be("clip");
    }

    #endregion ContentFeedProvider

    #region Test Stubs

    /// <summary>
    /// Stub <see cref="ITwitchWorkspaceSessionProvider"/> returning a deterministic lease for <see cref="TwitchChatPlatformTests"/>.
    /// </summary>
    private sealed class StubSessionProvider(TwitchSession session) : ITwitchWorkspaceSessionProvider, IDisposable
    {
        /// <summary>
        /// Gets the underlying lease returned by this provider.
        /// </summary>
        private readonly TwitchWorkspaceSessionLease _lease = new(session, _broadcasterId, "broadcaster", ownsSession: false);

        /// <inheritdoc/>
        public ValueTask<TwitchWorkspaceSessionLease?> GetSessionAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<TwitchWorkspaceSessionLease?>(this._lease);

        /// <inheritdoc/>
        public void Dispose() => this._lease.Dispose();
    }

    /// <summary>
    /// Stub <see cref="ITwitchWorkspaceSessionProvider"/> that always returns <see langword="null"/>.
    /// </summary>
    private sealed class NullSessionProvider : ITwitchWorkspaceSessionProvider
    {
        /// <inheritdoc/>
        public ValueTask<TwitchWorkspaceSessionLease?> GetSessionAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<TwitchWorkspaceSessionLease?>(null);
    }

    /// <summary>
    /// Stub <see cref="ITwitchWorkspaceSessionProvider"/> returning a blank broadcaster ID for <see cref="TwitchChatPlatformTests"/>.
    /// </summary>
    private sealed class BlankBroadcasterSessionProvider(TwitchSession session) : ITwitchWorkspaceSessionProvider, IDisposable
    {
        /// <summary>
        /// Gets the underlying lease with a blank broadcaster identifier.
        /// </summary>
        private readonly TwitchWorkspaceSessionLease _lease = new(session, string.Empty, "broadcaster", ownsSession: false);

        /// <inheritdoc/>
        public ValueTask<TwitchWorkspaceSessionLease?> GetSessionAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<TwitchWorkspaceSessionLease?>(this._lease);

        /// <inheritdoc/>
        public void Dispose() => this._lease.Dispose();
    }

    /// <summary>
    /// Stub EventSub WebSocket transport returning queued connections for <see cref="TwitchChatPlatformTests"/>.
    /// </summary>
    private sealed class StubWebSocketTransport : IEventSubWebSocketTransport
    {
        /// <summary>
        /// Queue of pre-configured WebSocket connections.
        /// </summary>
        private readonly Queue<StubWebSocketConnection> _connections = new();

        /// <summary>
        /// Gets the URIs passed to <see cref="ConnectAsync"/>.
        /// </summary>
        public List<Uri?> ConnectCalls { get; } = [];

        /// <summary>
        /// Enqueues a stub WebSocket connection returning an initial welcome message.
        /// </summary>
        /// <param name="sessionId">The EventSub WebSocket session ID.</param>
        /// <returns>The enqueued stub connection.</returns>
        public StubWebSocketConnection EnqueueNextConnection(string sessionId)
        {
            StubWebSocketConnection connection = new(sessionId);
            this._connections.Enqueue(connection);
            return connection;
        }

        /// <inheritdoc/>
        public ValueTask<IEventSubWebSocketConnection> ConnectAsync(
            int? keepaliveTimeoutSeconds,
            Uri? uri = null,
            CancellationToken cancellationToken = default)
        {
            this.ConnectCalls.Add(uri);
            if (this._connections.Count == 0)
            {
                throw new InvalidOperationException("No stub WebSocket connection queued.");
            }

            StubWebSocketConnection conn = this._connections.Dequeue();
            return ValueTask.FromResult<IEventSubWebSocketConnection>(conn);
        }
    }

    /// <summary>
    /// Stub EventSub WebSocket connection emitting a <c>session_welcome</c> message then blocking until closed.
    /// </summary>
    private sealed class StubWebSocketConnection(string sessionId) : IEventSubWebSocketConnection
    {
        /// <summary>
        /// Channel backing queued incoming EventSub messages.
        /// </summary>
        private readonly Channel<EventSubWebsocketResult> _incoming = CreateWelcomeChannel(sessionId);

        /// <summary>
        /// Creates a pre-seeded incoming message channel containing <c>session_welcome</c>.
        /// </summary>
        /// <param name="sessionId">The EventSub session ID.</param>
        /// <returns>The initialized channel.</returns>
        private static Channel<EventSubWebsocketResult> CreateWelcomeChannel(string sessionId)
        {
            Channel<EventSubWebsocketResult> channel = Channel.CreateUnbounded<EventSubWebsocketResult>();
            _ = channel.Writer.TryWrite(new EventSubWebsocketResult
            {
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
                            KeepaliveTimeoutSeconds = 30,
                        },
                    },
                },
            });
            return channel;
        }

        /// <inheritdoc/>
        public async ValueTask<EventSubWebsocketResult> ReceiveAsync(CancellationToken cancellationToken = default)
        {
            try
            {
                return await this._incoming.Reader.ReadAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException ex)
            {
                return new EventSubWebsocketResult { Exception = ex };
            }
        }

        /// <inheritdoc/>
        public ValueTask CloseAsync(
            WebSocketCloseStatus closeStatus,
            string? statusDescription,
            CancellationToken cancellationToken = default)
        {
            _ = this._incoming.Writer.TryComplete();
            return ValueTask.CompletedTask;
        }

        /// <inheritdoc/>
        public ValueTask DisposeAsync()
        {
            _ = this._incoming.Writer.TryComplete();
            return ValueTask.CompletedTask;
        }
    }

    /// <summary>
    /// Stub Helix EventSub subscription API client recording subscription creation requests.
    /// </summary>
    private sealed class StubEventSubApiClient : IEventSubSubscriptionApiClient
    {
        /// <summary>
        /// Gets or sets the number of upcoming <see cref="CreateSubscriptionAsync"/> calls that return a failure status.
        /// </summary>
        public int FailNextCreateCount { get; set; }

        /// <summary>
        /// Gets the recorded subscription creation parameter payloads.
        /// </summary>
        public List<EventSubSubscriptionCreationParameters> CreatedParameters { get; } = [];

        /// <inheritdoc/>
        public ValueTask<ResponseData<EventSubSubscription>?> CreateSubscriptionAsync(
            TwitchSession session,
            EventSubSubscriptionCreationParameters parameters,
            CancellationToken cancellationToken = default)
        {
            if (this.FailNextCreateCount > 0)
            {
                this.FailNextCreateCount--;
                return ValueTask.FromResult<ResponseData<EventSubSubscription>?>(new ResponseData<EventSubSubscription>
                {
                    Status = HttpStatusCode.BadRequest,
                });
            }

            this.CreatedParameters.Add(parameters);
            EventSubSubscription subscription = new()
            {
                Id = Guid.NewGuid(),
                Status = EventSubSubscription.SubscriptionStatus.Enabled,
                Type = parameters.Type,
                Version = parameters.Version,
                Condition = parameters.Condition,
                Transport = parameters.Transport,
                Cost = 1,
            };

            return ValueTask.FromResult<ResponseData<EventSubSubscription>?>(new ResponseData<EventSubSubscription>
            {
                Status = HttpStatusCode.Accepted,
                Data = [subscription],
                Total = this.CreatedParameters.Count,
            });
        }

        /// <inheritdoc/>
        public ValueTask<JsonApiResponse?> DeleteSubscriptionAsync(
            TwitchSession session,
            Guid subscriptionId,
            CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<JsonApiResponse?>(new JsonApiResponse
            {
                Status = HttpStatusCode.NoContent,
            });
    }

    /// <summary>
    /// Stub <see cref="IPlatformSessionCredentialProvider"/> returning <see langword="null"/> for DI validation tests.
    /// </summary>
    private sealed class NullCredentialProvider : IPlatformSessionCredentialProvider
    {
        /// <inheritdoc/>
        public ValueTask<PlatformWorkspaceSessionCredentials?> GetSessionCredentialsAsync(
            Guid workspaceId,
            string platformId,
            CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<PlatformWorkspaceSessionCredentials?>(null);

        /// <inheritdoc/>
        public ValueTask<PlatformTokenPayload?> RefreshTokenAsync(
            Guid? scopeWorkspaceId,
            string platformId,
            TokenRole role,
            CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<PlatformTokenPayload?>(null);
    }

    #endregion Test Stubs
}
