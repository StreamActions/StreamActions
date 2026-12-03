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
using StreamActions.Twitch.Api.Common;
using StreamActions.Twitch.OAuth;
using StreamActions.Twitch.UI.Abstractions;
using StreamActions.Twitch.UI.Platforms;
using StreamActions.Twitch.UI.Tests.Infrastructure;
using Xunit;

namespace StreamActions.Twitch.UI.Tests.Platforms;

public sealed class TwitchRaidShoutoutPlatformProviderTests
{
    #region PlatformId

    [Fact]
    [Trait("Member", "PlatformId")]
    public void PlatformIdWhenAccessedReturnsTwitch()
    {
        TwitchRaidShoutoutPlatformProvider provider = new(new NullSessionProvider());

        _ = provider.PlatformId.Should().Be("twitch");
    }

    #endregion PlatformId

    #region SendNativeShoutoutAsync

    [Fact]
    [Trait("Member", "SendNativeShoutoutAsync")]
    public async Task SendNativeShoutoutAsyncWhenHelixReturns204ReturnsSucceeded()
    {
        TwitchHelixMockServer server = await TwitchHelixMockServer
            .StartAsync(TestContext.Current.CancellationToken)
            .ConfigureAwait(true);

        await using (server.ConfigureAwait(true))
        {
            server.RegisterStatusCode("POST", "/chat/shoutouts", StatusCodes.Status204NoContent);

            using TwitchSession session = CreateSession(server.HelixBaseUri, TestContext.Current.CancellationToken);
            using StubSessionProvider sessionProvider = new(session);
            TwitchRaidShoutoutPlatformProvider provider = new(sessionProvider);

            ShoutoutSendResult result = await provider.SendNativeShoutoutAsync(
                Guid.NewGuid(),
                "12345",
                "67890",
                TestContext.Current.CancellationToken);

            _ = result.Succeeded.Should().BeTrue();
            _ = result.IsRateLimited.Should().BeFalse();

            RecordedHelixRequest request = server.RecordedRequests.Should().ContainSingle().Subject;
            _ = request.Method.Should().Be("POST");
            _ = request.Query["from_broadcaster_id"].Should().ContainSingle().Which.Should().Be("12345");
            _ = request.Query["to_broadcaster_id"].Should().ContainSingle().Which.Should().Be("67890");
            _ = request.Query["moderator_id"].Should().ContainSingle().Which.Should().Be("12345");
        }
    }

    [Fact]
    [Trait("Member", "SendNativeShoutoutAsync")]
    public async Task SendNativeShoutoutAsyncWhenHelixReturns429ReturnsIsRateLimitedTrue()
    {
        TwitchHelixMockServer server = await TwitchHelixMockServer
            .StartAsync(TestContext.Current.CancellationToken)
            .ConfigureAwait(true);

        await using (server.ConfigureAwait(true))
        {
            server.RegisterJsonResponse(
                "POST",
                "/chat/shoutouts",
                new
                {
                    status = 429,
                    error = "Too Many Requests",
                    message = "The broadcaster may only shout out another broadcaster once every 2 minutes.",
                },
                StatusCodes.Status429TooManyRequests);

            using TwitchSession session = CreateSession(server.HelixBaseUri, TestContext.Current.CancellationToken);
            using StubSessionProvider sessionProvider = new(session);
            TwitchRaidShoutoutPlatformProvider provider = new(sessionProvider);

            ShoutoutSendResult result = await provider.SendNativeShoutoutAsync(
                Guid.NewGuid(),
                "12345",
                "67890",
                TestContext.Current.CancellationToken);

            _ = result.Succeeded.Should().BeFalse();
            _ = result.IsRateLimited.Should().BeTrue();
            _ = result.ErrorMessage.Should().Contain("2 minutes");
        }
    }

    [Fact]
    [Trait("Member", "SendNativeShoutoutAsync")]
    public async Task SendNativeShoutoutAsyncWhenSessionMissingReturnsFailureResult()
    {
        TwitchRaidShoutoutPlatformProvider provider = new(new NullSessionProvider());

        ShoutoutSendResult result = await provider.SendNativeShoutoutAsync(
            Guid.NewGuid(),
            "12345",
            "67890",
            TestContext.Current.CancellationToken);

        _ = result.Succeeded.Should().BeFalse();
        _ = result.IsRateLimited.Should().BeFalse();
    }

    #endregion SendNativeShoutoutAsync

    #region GetRandomRecentClipAsync

    [Fact]
    [Trait("Member", "GetRandomRecentClipAsync")]
    public async Task GetRandomRecentClipAsyncWhenClipsReturnedSelectsClipUsingSelectorSeam()
    {
        TwitchHelixMockServer server = await TwitchHelixMockServer
            .StartAsync(TestContext.Current.CancellationToken)
            .ConfigureAwait(true);

        await using (server.ConfigureAwait(true))
        {
            server.RegisterJsonResponse(
                "GET",
                "/clips",
                new
                {
                    data = new[]
                    {
                        new
                        {
                            id = "clip-1",
                            url = "https://clips.twitch.tv/ClipOne",
                            embed_url = "https://clips.twitch.tv/embed?clip=ClipOne",
                            title = "First Clip",
                            duration = 18.5f,
                            created_at = "2026-06-01T10:00:00Z",
                        },
                        new
                        {
                            id = "clip-2",
                            url = "https://clips.twitch.tv/ClipTwo",
                            embed_url = "https://clips.twitch.tv/embed?clip=ClipTwo",
                            title = "Second Clip",
                            duration = 29.0f,
                            created_at = "2026-06-01T11:00:00Z",
                        },
                    },
                });

            using TwitchSession session = CreateSession(server.HelixBaseUri, TestContext.Current.CancellationToken);
            using StubSessionProvider sessionProvider = new(session);
            TwitchRaidShoutoutPlatformProvider provider = new(
                sessionProvider,
                selectClipIndex: static _ => 1);

            PlatformClipInfo? clip = await provider.GetRandomRecentClipAsync(
                Guid.NewGuid(),
                "67890",
                TestContext.Current.CancellationToken);

            _ = clip.Should().NotBeNull();
            _ = clip!.ClipId.Should().Be("clip-2");
            _ = clip.Url.Should().Be(new Uri("https://clips.twitch.tv/ClipTwo"));
            _ = clip.EmbedUrl.Should().Be(new Uri("https://clips.twitch.tv/embed?clip=ClipTwo"));
            _ = clip.Title.Should().Be("Second Clip");
            _ = clip.DurationSeconds.Should().BeApproximately(29.0d, 0.01d);
            _ = clip.CreatedAtUtc.Should().Be(new DateTimeOffset(2026, 6, 1, 11, 0, 0, TimeSpan.Zero));

            RecordedHelixRequest request = server.RecordedRequests.Should().ContainSingle().Subject;
            _ = request.Query["broadcaster_id"].Should().ContainSingle().Which.Should().Be("67890");
            _ = request.Query["first"].Should().ContainSingle().Which.Should().Be("20");
        }
    }

    [Fact]
    [Trait("Member", "GetRandomRecentClipAsync")]
    public async Task GetRandomRecentClipAsyncWhenNoClipsReturnedReturnsNull()
    {
        TwitchHelixMockServer server = await TwitchHelixMockServer
            .StartAsync(TestContext.Current.CancellationToken)
            .ConfigureAwait(true);

        await using (server.ConfigureAwait(true))
        {
            server.RegisterJsonResponse("GET", "/clips", new { data = Array.Empty<object>() });

            using TwitchSession session = CreateSession(server.HelixBaseUri, TestContext.Current.CancellationToken);
            using StubSessionProvider sessionProvider = new(session);
            TwitchRaidShoutoutPlatformProvider provider = new(sessionProvider);

            PlatformClipInfo? clip = await provider.GetRandomRecentClipAsync(
                Guid.NewGuid(),
                "67890",
                TestContext.Current.CancellationToken);

            _ = clip.Should().BeNull();
        }
    }

    #endregion GetRandomRecentClipAsync

    #region GetChannelSummaryAsync

    [Fact]
    [Trait("Member", "GetChannelSummaryAsync")]
    public async Task GetChannelSummaryAsyncWhenLoginProvidedResolvesUserAndChannelInformation()
    {
        TwitchHelixMockServer server = await TwitchHelixMockServer
            .StartAsync(TestContext.Current.CancellationToken)
            .ConfigureAwait(true);

        await using (server.ConfigureAwait(true))
        {
            server.RegisterJsonResponse(
                "GET",
                "/users",
                new
                {
                    data = new[]
                    {
                        new
                        {
                            id = "67890",
                            login = "raiderfriend",
                            display_name = "RaiderFriend",
                        },
                    },
                });
            server.RegisterJsonResponse(
                "GET",
                "/channels",
                new
                {
                    data = new[]
                    {
                        new
                        {
                            broadcaster_id = "67890",
                            broadcaster_login = "raiderfriend",
                            broadcaster_name = "RaiderFriend",
                            game_name = "Retro",
                            title = "Speedrunning Classics!",
                        },
                    },
                });

            using TwitchSession session = CreateSession(server.HelixBaseUri, TestContext.Current.CancellationToken);
            using StubSessionProvider sessionProvider = new(session);
            TwitchRaidShoutoutPlatformProvider provider = new(sessionProvider);

            PlatformChannelSummary? summary = await provider.GetChannelSummaryAsync(
                Guid.NewGuid(),
                "raiderfriend",
                TestContext.Current.CancellationToken);

            _ = summary.Should().NotBeNull();
            _ = summary!.BroadcasterId.Should().Be("67890");
            _ = summary.BroadcasterLogin.Should().Be("raiderfriend");
            _ = summary.BroadcasterDisplayName.Should().Be("RaiderFriend");
            _ = summary.GameName.Should().Be("Retro");
            _ = summary.Title.Should().Be("Speedrunning Classics!");

            _ = server.RecordedRequests.Should().HaveCount(2);
            _ = server.RecordedRequests[0].Query["login"].Should().ContainSingle().Which.Should().Be("raiderfriend");
            _ = server.RecordedRequests[1].Query["broadcaster_id"].Should().ContainSingle().Which.Should().Be("67890");
        }
    }

    [Fact]
    [Trait("Member", "GetChannelSummaryAsync")]
    public async Task GetChannelSummaryAsyncWhenNumericIdProvidedQueriesUsersById()
    {
        TwitchHelixMockServer server = await TwitchHelixMockServer
            .StartAsync(TestContext.Current.CancellationToken)
            .ConfigureAwait(true);

        await using (server.ConfigureAwait(true))
        {
            server.RegisterJsonResponse(
                "GET",
                "/users",
                new
                {
                    data = new[]
                    {
                        new
                        {
                            id = "67890",
                            login = "raiderfriend",
                            display_name = "RaiderFriend",
                        },
                    },
                });
            server.RegisterJsonResponse(
                "GET",
                "/channels",
                new
                {
                    data = new[]
                    {
                        new
                        {
                            broadcaster_id = "67890",
                            game_name = "Science & Technology",
                            title = "Building Stuff",
                        },
                    },
                });

            using TwitchSession session = CreateSession(server.HelixBaseUri, TestContext.Current.CancellationToken);
            using StubSessionProvider sessionProvider = new(session);
            TwitchRaidShoutoutPlatformProvider provider = new(sessionProvider);

            PlatformChannelSummary? summary = await provider.GetChannelSummaryAsync(
                Guid.NewGuid(),
                "67890",
                TestContext.Current.CancellationToken);

            _ = summary.Should().NotBeNull();
            _ = summary!.BroadcasterId.Should().Be("67890");
            _ = summary.GameName.Should().Be("Science & Technology");
            _ = server.RecordedRequests[0].Query["id"].Should().ContainSingle().Which.Should().Be("67890");
        }
    }

    [Fact]
    [Trait("Member", "GetChannelSummaryAsync")]
    public async Task GetChannelSummaryAsyncWhenUserNotFoundReturnsNull()
    {
        TwitchHelixMockServer server = await TwitchHelixMockServer
            .StartAsync(TestContext.Current.CancellationToken)
            .ConfigureAwait(true);

        await using (server.ConfigureAwait(true))
        {
            server.RegisterJsonResponse("GET", "/users", new { data = Array.Empty<object>() });

            using TwitchSession session = CreateSession(server.HelixBaseUri, TestContext.Current.CancellationToken);
            using StubSessionProvider sessionProvider = new(session);
            TwitchRaidShoutoutPlatformProvider provider = new(sessionProvider);

            PlatformChannelSummary? summary = await provider.GetChannelSummaryAsync(
                Guid.NewGuid(),
                "unknownuser",
                TestContext.Current.CancellationToken);

            _ = summary.Should().BeNull();
        }
    }

    #endregion GetChannelSummaryAsync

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
            Scopes = [Scope.ModeratorManageShoutouts],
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
