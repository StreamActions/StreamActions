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
using Microsoft.Extensions.Options;
using StreamActions.Common.Net;
using StreamActions.Twitch.Api.ChannelPoints;
using StreamActions.Twitch.Api.Common;
using StreamActions.Twitch.Api.EventSub;
using StreamActions.Twitch.Api.EventSub.Conditions;
using StreamActions.Twitch.Api.Polls;
using StreamActions.Twitch.Api.Polls.Objects;
using StreamActions.Twitch.Api.Predictions;
using StreamActions.Twitch.Api.Predictions.Objects;
using StreamActions.Twitch.EventSub.Channel;
using StreamActions.Twitch.EventSub.Common;
using StreamActions.Twitch.OAuth;
using StreamActions.Twitch.UI.Abstractions;
using StreamActions.Twitch.UI.EventSub;
using StreamActions.Twitch.UI.Platforms;
using StreamActions.Twitch.UI.Services;
using StreamActions.Twitch.UI.Tests.Infrastructure;
using System.Diagnostics.CodeAnalysis;
using System.Net;
using System.Net.WebSockets;
using System.Threading.Channels;
using Xunit;

namespace StreamActions.Twitch.UI.Tests.Services;

/// <summary>
/// Integration tests for <see cref="TwitchManagementClient"/> against an ephemeral <see cref="TwitchHelixMockServer"/>.
/// </summary>
public sealed class TwitchManagementClientTests
{
    #region GetConnectionSummaryAsync

    [Fact]
    [Trait("Member", "GetConnectionSummaryAsync")]
    public async Task GetConnectionSummaryAsyncReturnsDisconnectedWhenSessionMissingAndConnectedWithShardsWhenPresent()
    {
        StubEventCoordinator coordinator = new();
        TwitchEventSubNotificationDispatcher dispatcher = new(coordinator);
        StubTransport transport = new();
        StubSubscriptionApiClient subApi = new();
        EventSubConnectionPool pool = new(dispatcher, transport, subApi);
        await using (pool.ConfigureAwait(true))
        {
            Guid workspaceId = Guid.NewGuid();
            TwitchManagementClient disconnectedClient = new(
                new NullSessionProvider(),
                pool,
                poolOptions: Options.Create(new EventSubConnectionPoolOptions()));

            TwitchConnectionSummary disconnected = await disconnectedClient.GetConnectionSummaryAsync(
                workspaceId,
                TestContext.Current.CancellationToken);

            _ = disconnected.IsConnected.Should().BeFalse();
            _ = disconnected.BroadcasterId.Should().BeNull();
            _ = disconnected.Shards.Should().BeEmpty();
            _ = disconnected.MaxSubscriptionsPerShard.Should().Be(100);

            TwitchHelixMockServer server = await TwitchHelixMockServer.StartAsync(TestContext.Current.CancellationToken).ConfigureAwait(true);
            await using (server.ConfigureAwait(true))
            {
                using StubSessionProvider sessionProvider = new(server.HelixBaseUri);
                using TwitchSession poolSession = CreateUserSession(server.HelixBaseUri);
                _ = transport.EnqueueNextConnection("shard-1", 30);
                _ = await pool.SubscribeAsync(
                    new EventSubSubscriptionRequest(
                        workspaceId,
                        PlatformEventOrigin.Primary,
                        "1001",
                        "broadcaster",
                        poolSession,
                        Follow.Type,
                        Follow.Version,
                        new BroadcasterAndModeratorUserIdCondition { BroadcasterUserId = "1001", ModeratorUserId = "1001" }),
                    TestContext.Current.CancellationToken);

                TwitchManagementClient connectedClient = new(sessionProvider, pool);
                TwitchConnectionSummary connected = await connectedClient.GetConnectionSummaryAsync(
                    workspaceId,
                    TestContext.Current.CancellationToken);

                _ = connected.IsConnected.Should().BeTrue();
                _ = connected.BroadcasterId.Should().Be("1001");
                _ = connected.BroadcasterLogin.Should().Be("broadcaster");
                _ = connected.Shards.Should().ContainSingle(static s => s.SessionId == "shard-1");

                await connectedClient.DisconnectEventSubWorkspaceAsync(workspaceId, TestContext.Current.CancellationToken);
                TwitchConnectionSummary afterDisconnect = await connectedClient.GetConnectionSummaryAsync(
                    workspaceId,
                    TestContext.Current.CancellationToken);
                _ = afterDisconnect.Shards.Should().BeEmpty();
            }
        }
    }

    #endregion

    #region ChannelPointsAndRedemptions

    [Fact]
    [Trait("Member", "GetCustomRewardsAsync")]
    public async Task ChannelPointsAndRedemptionOperationsCallHelixAndUpdaterCleanly()
    {
        TwitchHelixMockServer server = await TwitchHelixMockServer.StartAsync(TestContext.Current.CancellationToken).ConfigureAwait(true);
        await using (server.ConfigureAwait(true))
        {
            Guid rewardId = Guid.NewGuid();
            Guid redemptionId = Guid.NewGuid();

            ChannelPointsReward sampleReward = new()
            {
                Id = rewardId,
                BroadcasterId = "1001",
                Title = "Hydrate",
                Cost = 100,
                IsEnabled = true,
                IsPaused = false,
            };
            ChannelPointsRedemption sampleRedemption = new()
            {
                Id = redemptionId,
                BroadcasterId = "1001",
                UserId = "2002",
                UserLogin = "viewer1",
                UserName = "Viewer1",
                UserInput = "drink water",
                Status = ChannelPointsRedemption.RedemptionStatus.Unfulfilled,
                Reward = sampleReward,
            };

            server.RegisterJsonResponse("GET", "/channel_points/custom_rewards", new ResponseData<ChannelPointsReward>
            {
                Data = [sampleReward],
            });
            server.RegisterJsonResponse("POST", "/channel_points/custom_rewards", new ResponseData<ChannelPointsReward>
            {
                Data = [sampleReward],
            });
            server.RegisterJsonResponse("PATCH", "/channel_points/custom_rewards", new ResponseData<ChannelPointsReward>
            {
                Data = [sampleReward with { IsPaused = true }],
            });
            server.RegisterStatusCode("DELETE", "/channel_points/custom_rewards", StatusCodes.Status204NoContent);
            server.RegisterJsonResponse("GET", "/channel_points/custom_rewards/redemptions", new ResponseData<ChannelPointsRedemption>
            {
                Data = [sampleRedemption],
            });
            server.RegisterJsonResponse("PATCH", "/channel_points/custom_rewards/redemptions", new ResponseData<ChannelPointsRedemption>
            {
                Data = [sampleRedemption with { Status = ChannelPointsRedemption.RedemptionStatus.Fulfilled }],
            });

            StubEventCoordinator coordinator = new();
            TwitchEventSubNotificationDispatcher dispatcher = new(coordinator);
            EventSubConnectionPool pool = new(dispatcher, new StubTransport(), new StubSubscriptionApiClient());
            await using (pool.ConfigureAwait(true))
            {
                using StubSessionProvider sessionProvider = new(server.HelixBaseUri);
                TwitchChannelPointRedemptionUpdater updater = new(sessionProvider);
                TwitchManagementClient client = new(sessionProvider, pool, updater);
                Guid workspaceId = Guid.NewGuid();

                IReadOnlyList<ChannelPointsReward> rewards = await client.GetCustomRewardsAsync(workspaceId, cancellationToken: TestContext.Current.CancellationToken);
                _ = rewards.Should().ContainSingle(r => r.Id == rewardId);

                ChannelPointsReward? created = await client.CreateCustomRewardAsync(
                    workspaceId,
                    new ChannelPointsRewardCreationParameters { Title = "Hydrate", Cost = 100 },
                    TestContext.Current.CancellationToken);
                _ = created.Should().NotBeNull();

                ChannelPointsReward? updated = await client.UpdateCustomRewardAsync(
                    workspaceId,
                    rewardId,
                    new ChannelPointsRewardUpdateParameters { IsPaused = true },
                    TestContext.Current.CancellationToken);
                _ = updated?.IsPaused.Should().BeTrue();

                IReadOnlyList<ChannelPointsRedemption> redemptions = await client.GetRedemptionsAsync(
                    workspaceId,
                    rewardId,
                    ChannelPointsRedemption.RedemptionStatus.Unfulfilled,
                    TestContext.Current.CancellationToken);
                _ = redemptions.Should().ContainSingle(r => r.Id == redemptionId);

                bool fulfilled = await client.UpdateRedemptionStatusAsync(
                    workspaceId,
                    rewardId,
                    redemptionId,
                    fulfill: true,
                    TestContext.Current.CancellationToken);
                _ = fulfilled.Should().BeTrue();

                bool deleted = await client.DeleteCustomRewardAsync(workspaceId, rewardId, TestContext.Current.CancellationToken);
                _ = deleted.Should().BeTrue();
            }
        }
    }

    #endregion

    #region PredictionsAndPolls

    [Fact]
    [Trait("Member", "GetPredictionsAsync")]
    public async Task PredictionsAndPollsOperationsCallHelixWithWorkspaceBroadcasterId()
    {
        TwitchHelixMockServer server = await TwitchHelixMockServer.StartAsync(TestContext.Current.CancellationToken).ConfigureAwait(true);
        await using (server.ConfigureAwait(true))
        {
            Guid predictionId = Guid.NewGuid();
            Guid outcomeBlueId = Guid.NewGuid();
            Guid outcomePinkId = Guid.NewGuid();

            Prediction activePrediction = new()
            {
                Id = predictionId,
                BroadcasterId = "1001",
                Title = "Win?",
                PredictionWindowSeconds = 120,
                Status = Prediction.PredictionStatus.Active,
                Outcomes =
                [
                    new PredictionOutcome { Id = outcomeBlueId, Title = "Yes", Color = PredictionOutcome.PredictionOutcomeColors.Blue, Users = 2, ChannelPoints = 500 },
                    new PredictionOutcome { Id = outcomePinkId, Title = "No", Color = PredictionOutcome.PredictionOutcomeColors.Pink, Users = 1, ChannelPoints = 200 },
                ],
            };

            Poll activePoll = new()
            {
                Id = "poll-123",
                BroadcasterId = "1001",
                Title = "Next Map?",
                DurationSeconds = 60,
                Status = Poll.PollStatus.Active,
                ChannelPointsVotingEnabled = true,
                ChannelPointsPerVote = 250,
                Choices =
                [
                    new PollChoice { Id = "c1", Title = "Alpha", Votes = 10, ChannelPointsVotes = 4 },
                    new PollChoice { Id = "c2", Title = "Beta", Votes = 5, ChannelPointsVotes = 1 },
                ],
            };

            server.RegisterJsonResponse("GET", "/predictions", new ResponseData<Prediction> { Data = [activePrediction] });
            server.RegisterJsonResponse("POST", "/predictions", new ResponseData<Prediction> { Data = [activePrediction] });
            server.RegisterJsonResponse("PATCH", "/predictions", new ResponseData<Prediction>
            {
                Data = [activePrediction with { Status = Prediction.PredictionStatus.Resolved, WinningOutcomeId = outcomeBlueId }],
            });

            server.RegisterJsonResponse("GET", "/polls", new ResponseData<Poll> { Data = [activePoll] });
            server.RegisterJsonResponse("POST", "/polls", new ResponseData<Poll> { Data = [activePoll] });
            server.RegisterJsonResponse("PATCH", "/polls", new ResponseData<Poll>
            {
                Data = [activePoll with { Status = Poll.PollStatus.Terminated }],
            });

            StubEventCoordinator coordinator = new();
            TwitchEventSubNotificationDispatcher dispatcher = new(coordinator);
            EventSubConnectionPool pool = new(dispatcher, new StubTransport(), new StubSubscriptionApiClient());
            await using (pool.ConfigureAwait(true))
            {
                using StubSessionProvider sessionProvider = new(server.HelixBaseUri);
                TwitchManagementClient client = new(sessionProvider, pool);
                Guid workspaceId = Guid.NewGuid();

                IReadOnlyList<Prediction> predictions = await client.GetPredictionsAsync(workspaceId, TestContext.Current.CancellationToken);
                _ = predictions.Should().ContainSingle(p => p.Id == predictionId);

                Prediction? createdPred = await client.CreatePredictionAsync(
                    workspaceId,
                    new PredictionCreationParameters
                    {
                        Title = "Win?",
                        PredictionWindowSeconds = 120,
                        Outcomes = [new PredictionCreationOutcome { Title = "Yes" }, new PredictionCreationOutcome { Title = "No" }],
                    },
                    TestContext.Current.CancellationToken);
                _ = createdPred?.Id.Should().Be(predictionId);

                Prediction? resolvedPred = await client.EndPredictionAsync(
                    workspaceId,
                    predictionId,
                    Prediction.PredictionStatus.Resolved,
                    outcomeBlueId,
                    TestContext.Current.CancellationToken);
                _ = resolvedPred?.Status.Should().Be(Prediction.PredictionStatus.Resolved);

                IReadOnlyList<Poll> polls = await client.GetPollsAsync(workspaceId, TestContext.Current.CancellationToken);
                _ = polls.Should().ContainSingle(p => p.Id == "poll-123");

                Poll? createdPoll = await client.CreatePollAsync(
                    workspaceId,
                    new PollCreationParameters
                    {
                        Title = "Next Map?",
                        Duration = 60,
                        Choices = [new PollCreationChoice { Title = "Alpha" }, new PollCreationChoice { Title = "Beta" }],
                        ChannelPointsVotingEnabled = true,
                        ChannelPointsPerVote = 250,
                    },
                    TestContext.Current.CancellationToken);
                _ = createdPoll?.Id.Should().Be("poll-123");

                Poll? endedPoll = await client.EndPollAsync(
                    workspaceId,
                    "poll-123",
                    Poll.PollStatus.Terminated,
                    TestContext.Current.CancellationToken);
                _ = endedPoll?.Status.Should().Be(Poll.PollStatus.Terminated);
            }
        }
    }

    #endregion

    #region Test Doubles

    private static TwitchSession CreateUserSession(Uri helixBaseUri) => new()
    {
        CustomClientId = "client-1",
        CustomBaseUri = helixBaseUri,
        Token = new TwitchToken
        {
            OAuth = "token-1",
            Type = TwitchToken.TokenType.User,
            UserId = "1001",
            Scopes =
            [
                Scope.ChannelReadRedemptions,
                Scope.ChannelManageRedemptions,
                Scope.ChannelReadPredictions,
                Scope.ChannelManagePredictions,
                Scope.ChannelReadPolls,
                Scope.ChannelManagePolls,
            ],
        },
    };

    private sealed class NullSessionProvider : ITwitchWorkspaceSessionProvider
    {
        [SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope", Justification = "Lease ownership transfers to the caller.")]
        public ValueTask<TwitchWorkspaceSessionLease?> GetSessionAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<TwitchWorkspaceSessionLease?>(null);
    }

    private sealed class StubSessionProvider(Uri helixBaseUri) : ITwitchWorkspaceSessionProvider, IDisposable
    {
        private readonly TwitchSession _session = CreateUserSession(helixBaseUri);

        [SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope", Justification = "Lease ownership transfers to the caller.")]
        public ValueTask<TwitchWorkspaceSessionLease?> GetSessionAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<TwitchWorkspaceSessionLease?>(new TwitchWorkspaceSessionLease(
                this._session,
                "1001",
                "broadcaster",
                ownsSession: false));

        public void Dispose() => this._session.Dispose();
    }

    private sealed class StubEventCoordinator : IPlatformEventCoordinator
    {
        public ValueTask<PlatformEventProcessingResult> ProcessEventAsync(
            NormalizedPlatformEvent platformEvent,
            CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(new PlatformEventProcessingResult(Accepted: true));
    }

    private sealed class StubTransport : IEventSubWebSocketTransport
    {
        private readonly Queue<StubConnection> _connections = new();

        public StubConnection EnqueueNextConnection(string sessionId, int keepaliveSeconds)
        {
            StubConnection conn = new(sessionId, keepaliveSeconds);
            this._connections.Enqueue(conn);
            return conn;
        }

        public ValueTask<IEventSubWebSocketConnection> ConnectAsync(
            int? keepaliveTimeoutSeconds = null,
            Uri? uri = null,
            CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IEventSubWebSocketConnection>(this._connections.Dequeue());
    }

    private sealed class StubConnection : IEventSubWebSocketConnection
    {
        private readonly Channel<EventSubWebsocketResult> _incoming = Channel.CreateUnbounded<EventSubWebsocketResult>();

        public StubConnection(string sessionId, int keepaliveSeconds) =>
            _ = this._incoming.Writer.TryWrite(new EventSubWebsocketResult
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
                            KeepaliveTimeoutSeconds = keepaliveSeconds,
                        },
                    },
                },
            });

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

        public ValueTask CloseAsync(WebSocketCloseStatus closeStatus, string? statusDescription, CancellationToken cancellationToken = default)
        {
            _ = this._incoming.Writer.TryComplete();
            return ValueTask.CompletedTask;
        }

        public ValueTask DisposeAsync()
        {
            _ = this._incoming.Writer.TryComplete();
            return ValueTask.CompletedTask;
        }
    }

    private sealed class StubSubscriptionApiClient : IEventSubSubscriptionApiClient
    {
        public ValueTask<ResponseData<EventSubSubscription>?> CreateSubscriptionAsync(
            TwitchSession session,
            EventSubSubscriptionCreationParameters parameters,
            CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<ResponseData<EventSubSubscription>?>(new ResponseData<EventSubSubscription>
            {
                Status = HttpStatusCode.Accepted,
                Data =
                [
                    new EventSubSubscription
                    {
                        Id = Guid.NewGuid(),
                        Status = EventSubSubscription.SubscriptionStatus.Enabled,
                        Type = parameters.Type,
                        Version = parameters.Version,
                        Condition = parameters.Condition,
                        Transport = parameters.Transport,
                        Cost = 1,
                    },
                ],
                Total = 1,
            });

        public ValueTask<JsonApiResponse?> DeleteSubscriptionAsync(
            TwitchSession session,
            Guid subscriptionId,
            CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<JsonApiResponse?>(new JsonApiResponse { Status = HttpStatusCode.NoContent });
    }

    #endregion
}
