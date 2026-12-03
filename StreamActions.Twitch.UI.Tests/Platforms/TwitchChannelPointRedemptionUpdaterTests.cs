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
using StreamActions.Twitch.Api.ChannelPoints;
using StreamActions.Twitch.Api.Common;
using StreamActions.Twitch.OAuth;
using StreamActions.Twitch.UI.Abstractions;
using StreamActions.Twitch.UI.Platforms;
using StreamActions.Twitch.UI.Tests.Infrastructure;
using System.Text.Json;
using Xunit;

namespace StreamActions.Twitch.UI.Tests.Platforms;

public sealed class TwitchChannelPointRedemptionUpdaterTests
{
    #region PlatformId

    [Fact]
    [Trait("Member", "PlatformId")]
    public void PlatformIdWhenAccessedReturnsTwitch()
    {
        TwitchChannelPointRedemptionUpdater updater = new(new NullSessionProvider());

        _ = updater.PlatformId.Should().Be("twitch");
    }

    #endregion PlatformId

    #region UpdateRedemptionStatusAsync

    [Theory]
    [InlineData(true, "FULFILLED")]
    [InlineData(false, "CANCELED")]
    [Trait("Member", "UpdateRedemptionStatusAsync")]
    public async Task UpdateRedemptionStatusAsyncWhenHelixReturns200SendsExpectedStatusAndReturnsTrue(
        bool fulfill,
        string expectedStatus)
    {
        TwitchHelixMockServer server = await TwitchHelixMockServer
            .StartAsync(TestContext.Current.CancellationToken)
            .ConfigureAwait(true);

        await using (server.ConfigureAwait(true))
        {
            Guid rewardId = Guid.NewGuid();
            Guid redemptionId = Guid.NewGuid();

            server.RegisterJsonResponse(
                "PATCH",
                "/channel_points/custom_rewards/redemptions",
                new
                {
                    data = new[]
                    {
                        new
                        {
                            id = redemptionId.ToString("D"),
                            broadcaster_id = "12345",
                            status = expectedStatus,
                        },
                    },
                });

            using TwitchSession session = CreateSession(server.HelixBaseUri, TestContext.Current.CancellationToken);
            using StubSessionProvider sessionProvider = new(session);
            TwitchChannelPointRedemptionUpdater updater = new(sessionProvider);

            bool updated = await updater.UpdateRedemptionStatusAsync(
                Guid.NewGuid(),
                "12345",
                rewardId,
                redemptionId,
                fulfill,
                TestContext.Current.CancellationToken);

            _ = updated.Should().BeTrue();
            RecordedHelixRequest request = server.RecordedRequests.Should().ContainSingle().Subject;
            _ = request.Method.Should().Be("PATCH");
            _ = request.Query["broadcaster_id"].Should().ContainSingle().Which.Should().Be("12345");
            _ = request.Query["reward_id"].Should().ContainSingle().Which.Should().Be(rewardId.ToString("D"));
            _ = request.Query["id"].Should().ContainSingle().Which.Should().Be(redemptionId.ToString("D"));

            using JsonDocument bodyDoc = JsonDocument.Parse(request.Body);
            _ = bodyDoc.RootElement.GetProperty("status").GetString().Should().Be(expectedStatus);
        }
    }

    [Fact]
    [Trait("Member", "UpdateRedemptionStatusAsync")]
    public async Task UpdateRedemptionStatusAsyncWhenHelixReturns404ReturnsFalse()
    {
        TwitchHelixMockServer server = await TwitchHelixMockServer
            .StartAsync(TestContext.Current.CancellationToken)
            .ConfigureAwait(true);

        await using (server.ConfigureAwait(true))
        {
            server.RegisterStatusCode("PATCH", "/channel_points/custom_rewards/redemptions", StatusCodes.Status404NotFound);

            using TwitchSession session = CreateSession(server.HelixBaseUri, TestContext.Current.CancellationToken);
            using StubSessionProvider sessionProvider = new(session);
            TwitchChannelPointRedemptionUpdater updater = new(sessionProvider);

            bool updated = await updater.UpdateRedemptionStatusAsync(
                Guid.NewGuid(),
                "12345",
                Guid.NewGuid(),
                Guid.NewGuid(),
                fulfill: true,
                TestContext.Current.CancellationToken);

            _ = updated.Should().BeFalse();
        }
    }

    [Fact]
    [Trait("Member", "UpdateRedemptionStatusAsync")]
    public async Task UpdateRedemptionStatusAsyncWhenSessionUnavailableReturnsFalse()
    {
        TwitchChannelPointRedemptionUpdater updater = new(new NullSessionProvider());

        bool updated = await updater.UpdateRedemptionStatusAsync(
            Guid.NewGuid(),
            "12345",
            Guid.NewGuid(),
            Guid.NewGuid(),
            fulfill: true,
            TestContext.Current.CancellationToken);

        _ = updated.Should().BeFalse();
    }

    [Fact]
    [Trait("Member", "UpdateRedemptionStatusAsync")]
    public async Task UpdateRedemptionStatusAsyncWhenDelegateInjectedUsesInjectedDelegateAndScopesParameters()
    {
        Guid workspaceId = Guid.NewGuid();
        Guid rewardId = Guid.NewGuid();
        Guid redemptionId = Guid.NewGuid();
        string? capturedBroadcaster = null;
        Guid capturedReward = Guid.Empty;
        IReadOnlyList<Guid>? capturedIds = null;
        ChannelPointsRedemption.RedemptionStatus? capturedStatus = null;

        using TwitchSession session = CreateSession(new Uri("http://127.0.0.1/helix/"), TestContext.Current.CancellationToken);
        using StubSessionProvider sessionProvider = new(session);
        TwitchChannelPointRedemptionUpdater updater = new(
            sessionProvider,
            (twitchSession, ids, broadcasterId, reward, parameters) =>
            {
                capturedBroadcaster = broadcasterId;
                capturedReward = reward;
                capturedIds = [.. ids];
                capturedStatus = parameters.Status;
                return Task.FromResult<ResponseData<ChannelPointsRedemption>?>(new ResponseData<ChannelPointsRedemption>
                {
                    Status = System.Net.HttpStatusCode.OK,
                });
            });

        bool updated = await updater.UpdateRedemptionStatusAsync(
            workspaceId,
            string.Empty,
            rewardId,
            redemptionId,
            fulfill: false,
            TestContext.Current.CancellationToken);

        _ = updated.Should().BeTrue();
        _ = capturedBroadcaster.Should().Be("12345");
        _ = capturedReward.Should().Be(rewardId);
        _ = capturedIds.Should().ContainSingle().Which.Should().Be(redemptionId);
        _ = capturedStatus.Should().Be(ChannelPointsRedemption.RedemptionStatus.Canceled);
    }

    #endregion UpdateRedemptionStatusAsync

    #region Test Doubles

    private static TwitchSession CreateSession(Uri helixBaseUri, CancellationToken cancellationToken) => new()
    {
        CustomBaseUri = helixBaseUri,
        CustomClientId = "test-client-id",
        CancellationToken = cancellationToken,
        Token = new TwitchToken
        {
            OAuth = "test-user-token",
            Type = TwitchToken.TokenType.User,
            UserId = "12345",
            Scopes = [Scope.ChannelManageRedemptions],
        },
    };

    private sealed class NullSessionProvider : ITwitchWorkspaceSessionProvider
    {
        public ValueTask<TwitchWorkspaceSessionLease?> GetSessionAsync(
            Guid workspaceId,
            CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<TwitchWorkspaceSessionLease?>(null);
    }

    private sealed class StubSessionProvider(TwitchSession session) : ITwitchWorkspaceSessionProvider, IDisposable
    {
        private readonly TwitchWorkspaceSessionLease _lease = new(session, "12345", "host", ownsSession: false);

        public ValueTask<TwitchWorkspaceSessionLease?> GetSessionAsync(
            Guid workspaceId,
            CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<TwitchWorkspaceSessionLease?>(this._lease);

        public void Dispose() => this._lease.Dispose();
    }

    #endregion Test Doubles
}
