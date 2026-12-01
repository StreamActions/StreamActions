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
using StreamActions.Core.Actions;
using StreamActions.Core.Templates;
using StreamActions.Twitch.Api.Common;
using StreamActions.Twitch.OAuth;
using StreamActions.Twitch.UI.Abstractions;
using StreamActions.Twitch.UI.Actions;
using StreamActions.Twitch.UI.Templates;
using StreamActions.Twitch.UI.Tests.Infrastructure;
using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using Xunit;

namespace StreamActions.Twitch.UI.Tests.Actions;

public sealed class TwitchActionBlockPredicatesTests
{
    #region Private Constants

    /// <summary>
    /// Test OAuth token secret used to verify leases dispose cleanly without leaking credentials.
    /// </summary>
    private const string _testOAuthSecret = "secret-predicate-oauth-token";

    #endregion Private Constants

    #region StreamAndChannelPredicates

    [Fact]
    [Trait("Member", "TryResolveAsync")]
    public async Task StreamAndChannelPredicatesResolveAllLiveStreamChannelFollowerAndSubscriberStates()
    {
        FakeTimeProvider fakeTime = new(new DateTimeOffset(2026, 6, 1, 13, 30, 0, TimeSpan.Zero));
        TwitchHelixMockServer server = await TwitchHelixMockServer
            .StartAsync(TestContext.Current.CancellationToken)
            .ConfigureAwait(true);

        await using (server.ConfigureAwait(true))
        {
            server.RegisterHandler("GET", "/helix/streams", static async ctx =>
            {
                ctx.Response.StatusCode = StatusCodes.Status200OK;
                ctx.Response.ContentType = "application/json";
                await ctx.Response.WriteAsync("""
                    {
                      "data": [
                        {
                          "id": "stream-1",
                          "user_id": "12345",
                          "user_login": "broadcaster",
                          "user_name": "Broadcaster",
                          "game_id": "509658",
                          "game_name": "Just Chatting",
                          "type": "live",
                          "title": "Coding Stream",
                          "tags": ["English", "Programming"],
                          "viewer_count": 321,
                          "started_at": "2026-06-01T12:00:00Z",
                          "language": "en",
                          "is_mature": true
                        }
                      ]
                    }
                    """).ConfigureAwait(false);
            });

            server.RegisterHandler("GET", "/helix/channels", static async ctx =>
            {
                ctx.Response.StatusCode = StatusCodes.Status200OK;
                ctx.Response.ContentType = "application/json";
                await ctx.Response.WriteAsync("""
                    {
                      "data": [
                        {
                          "broadcaster_id": "12345",
                          "broadcaster_login": "broadcaster",
                          "broadcaster_name": "Broadcaster",
                          "game_id": "33214",
                          "game_name": "Fortnite",
                          "broadcaster_language": "en",
                          "title": "Channel Offline Title",
                          "delay": 15,
                          "tags": ["Cozy", "Variety"],
                          "is_branded_content": false
                        }
                      ]
                    }
                    """).ConfigureAwait(false);
            });

            server.RegisterHandler("GET", "/helix/channels/followers", static async ctx =>
            {
                ctx.Response.StatusCode = StatusCodes.Status200OK;
                ctx.Response.ContentType = "application/json";
                await ctx.Response.WriteAsync("""{"total":4200,"data":[]}""").ConfigureAwait(false);
            });

            server.RegisterHandler("GET", "/helix/subscriptions", static async ctx =>
            {
                ctx.Response.StatusCode = StatusCodes.Status200OK;
                ctx.Response.ContentType = "application/json";
                await ctx.Response.WriteAsync("""{"total":185,"points":210,"data":[]}""").ConfigureAwait(false);
            });

            using TwitchSession session = CreateFullReadScopeSession(server.HelixBaseUri);
            using TestHarness harness = CreateHarness(session, fakeTime);
            ActionBlockPredicateContext context = CreatePredicateContext(harness.ServiceProvider);

            _ = (await ResolveAsync(harness.Catalog, "Twitch.Stream.IsLive", context)).Should().Be("true");
            _ = (await ResolveAsync(harness.Catalog, "Twitch.Stream.Title", context)).Should().Be("Coding Stream");
            _ = (await ResolveAsync(harness.Catalog, "Twitch.Stream.Game", context)).Should().Be("Just Chatting");
            _ = (await ResolveAsync(harness.Catalog, "Twitch.Stream.GameId", context)).Should().Be("509658");
            _ = (await ResolveAsync(harness.Catalog, "Twitch.Stream.ViewerCount", context)).Should().Be("321");
            _ = (await ResolveAsync(harness.Catalog, "Twitch.Stream.Language", context)).Should().Be("en");
            _ = (await ResolveAsync(harness.Catalog, "Twitch.Stream.Tags", context)).Should().Be("English, Programming");
            _ = (await ResolveAsync(harness.Catalog, "Twitch.Stream.IsMature", context)).Should().Be("true");
            _ = (await ResolveAsync(harness.Catalog, "Twitch.Stream.UptimeMinutes", context)).Should().Be("90");

            _ = (await ResolveAsync(harness.Catalog, "Twitch.Channel.Title", context)).Should().Be("Channel Offline Title");
            _ = (await ResolveAsync(harness.Catalog, "Twitch.Channel.Game", context)).Should().Be("Fortnite");
            _ = (await ResolveAsync(harness.Catalog, "Twitch.Channel.GameId", context)).Should().Be("33214");
            _ = (await ResolveAsync(harness.Catalog, "Twitch.Channel.Language", context)).Should().Be("en");
            _ = (await ResolveAsync(harness.Catalog, "Twitch.Channel.Delay", context)).Should().Be("15");
            _ = (await ResolveAsync(harness.Catalog, "Twitch.Channel.Tags", context)).Should().Be("Cozy, Variety");
            _ = (await ResolveAsync(harness.Catalog, "Twitch.Channel.IsBrandedContent", context)).Should().Be("false");
            _ = (await ResolveAsync(harness.Catalog, "Twitch.Channel.FollowerCount", context)).Should().Be("4200");
            _ = (await ResolveAsync(harness.Catalog, "Twitch.Channel.SubscriberCount", context)).Should().Be("185");

            _ = server.CountRequests("/helix/streams").Should().Be(1);
            _ = server.CountRequests("/helix/channels").Should().Be(1);
            _ = server.CountRequests("/helix/channels/followers").Should().Be(1);
            _ = server.CountRequests("/helix/subscriptions").Should().Be(1);
        }
    }

    #endregion StreamAndChannelPredicates

    #region ChatAndModerationPredicates

    [Fact]
    [Trait("Member", "TryResolveAsync")]
    public async Task ChatAndModerationPredicatesResolveSettingsPinnedSharedChatAndShieldMode()
    {
        TwitchHelixMockServer server = await TwitchHelixMockServer
            .StartAsync(TestContext.Current.CancellationToken)
            .ConfigureAwait(true);

        await using (server.ConfigureAwait(true))
        {
            server.RegisterHandler("GET", "/helix/chat/settings", static async ctx =>
            {
                ctx.Response.StatusCode = StatusCodes.Status200OK;
                ctx.Response.ContentType = "application/json";
                await ctx.Response.WriteAsync("""
                    {
                      "data": [
                        {
                          "broadcaster_id": "12345",
                          "slow_mode": true,
                          "slow_mode_wait_time": 10,
                          "follower_mode": true,
                          "follower_mode_duration": 30,
                          "subscriber_mode": false,
                          "emote_mode": true,
                          "unique_chat_mode": true,
                          "non_moderator_chat_delay": true,
                          "non_moderator_chat_delay_duration": 4
                        }
                      ]
                    }
                    """).ConfigureAwait(false);
            });

            server.RegisterHandler("GET", "/helix/shared_chat/session", static async ctx =>
            {
                ctx.Response.StatusCode = StatusCodes.Status200OK;
                ctx.Response.ContentType = "application/json";
                await ctx.Response.WriteAsync("""
                    {
                      "data": [
                        {
                          "session_id": "11111111-1111-1111-1111-111111111111",
                          "host_broadcaster_id": "12345",
                          "participants": []
                        }
                      ]
                    }
                    """).ConfigureAwait(false);
            });

            server.RegisterHandler("GET", "/helix/chat/pins", static async ctx =>
            {
                ctx.Response.StatusCode = StatusCodes.Status200OK;
                ctx.Response.ContentType = "application/json";
                await ctx.Response.WriteAsync("""
                    {
                      "data": [
                        { "message_id": "msg-1", "broadcaster_id": "12345" },
                        { "message_id": "msg-2", "broadcaster_id": "12345" }
                      ]
                    }
                    """).ConfigureAwait(false);
            });

            server.RegisterHandler("GET", "/helix/moderation/shield_mode", static async ctx =>
            {
                ctx.Response.StatusCode = StatusCodes.Status200OK;
                ctx.Response.ContentType = "application/json";
                await ctx.Response.WriteAsync("""
                    {
                      "data": [
                        {
                          "is_active": true,
                          "moderator_id": "12345",
                          "moderator_login": "broadcaster",
                          "moderator_name": "Broadcaster",
                          "last_activated_at": "2026-06-01T12:00:00Z"
                        }
                      ]
                    }
                    """).ConfigureAwait(false);
            });

            using TwitchSession session = CreateFullReadScopeSession(server.HelixBaseUri);
            using TestHarness harness = CreateHarness(session);
            ActionBlockPredicateContext context = CreatePredicateContext(harness.ServiceProvider);

            _ = (await ResolveAsync(harness.Catalog, "Twitch.Chat.SlowMode", context)).Should().Be("true");
            _ = (await ResolveAsync(harness.Catalog, "Twitch.Chat.SlowModeWaitTime", context)).Should().Be("10");
            _ = (await ResolveAsync(harness.Catalog, "Twitch.Chat.FollowerMode", context)).Should().Be("true");
            _ = (await ResolveAsync(harness.Catalog, "Twitch.Chat.FollowerModeDuration", context)).Should().Be("30");
            _ = (await ResolveAsync(harness.Catalog, "Twitch.Chat.SubscriberMode", context)).Should().Be("false");
            _ = (await ResolveAsync(harness.Catalog, "Twitch.Chat.EmoteMode", context)).Should().Be("true");
            _ = (await ResolveAsync(harness.Catalog, "Twitch.Chat.UniqueChatMode", context)).Should().Be("true");
            _ = (await ResolveAsync(harness.Catalog, "Twitch.Chat.NonModeratorChatDelay", context)).Should().Be("true");
            _ = (await ResolveAsync(harness.Catalog, "Twitch.Chat.NonModeratorChatDelayDuration", context)).Should().Be("4");
            _ = (await ResolveAsync(harness.Catalog, "Twitch.Chat.SharedChatActive", context)).Should().Be("true");
            _ = (await ResolveAsync(harness.Catalog, "Twitch.Chat.HasPinnedMessage", context)).Should().Be("true");
            _ = (await ResolveAsync(harness.Catalog, "Twitch.Chat.PinnedMessageCount", context)).Should().Be("2");
            _ = (await ResolveAsync(harness.Catalog, "Twitch.Moderation.ShieldModeActive", context)).Should().Be("true");

            _ = server.CountRequests("/helix/chat/settings").Should().Be(1);
            _ = server.CountRequests("/helix/chat/pins").Should().Be(1);
            _ = server.CountRequests("/helix/shared_chat/session").Should().Be(1);
            _ = server.CountRequests("/helix/moderation/shield_mode").Should().Be(1);
        }
    }

    #endregion ChatAndModerationPredicates

    #region UserPredicates

    [Fact]
    [Trait("Member", "TryResolveAsync")]
    public async Task UserPredicatesResolveVipModBannedFollowerAndSubscriptionUsingActorIdentityAndExplicitArg()
    {
        TwitchHelixMockServer server = await TwitchHelixMockServer
            .StartAsync(TestContext.Current.CancellationToken)
            .ConfigureAwait(true);

        await using (server.ConfigureAwait(true))
        {
            server.RegisterHandler("GET", "/helix/users", static async ctx =>
            {
                string login = ctx.Request.Query["login"].FirstOrDefault() ?? string.Empty;
                ctx.Response.StatusCode = StatusCodes.Status200OK;
                ctx.Response.ContentType = "application/json";
                if (string.Equals(login, "bob", StringComparison.OrdinalIgnoreCase))
                {
                    await ctx.Response.WriteAsync("""{"data":[{"id":"77777","login":"bob","display_name":"Bob"}]}""").ConfigureAwait(false);
                    return;
                }

                await ctx.Response.WriteAsync("""{"data":[]}""").ConfigureAwait(false);
            });

            server.RegisterHandler("GET", "/helix/channels/vips", static async ctx =>
            {
                string userId = ctx.Request.Query["user_id"].FirstOrDefault() ?? string.Empty;
                ctx.Response.StatusCode = StatusCodes.Status200OK;
                ctx.Response.ContentType = "application/json";
                string json = userId == "55555"
                    ? """{"data":[{"user_id":"55555","user_login":"alice","user_name":"Alice"}]}"""
                    : """{"data":[]}""";
                await ctx.Response.WriteAsync(json).ConfigureAwait(false);
            });

            server.RegisterHandler("GET", "/helix/moderation/moderators", static async ctx =>
            {
                string userId = ctx.Request.Query["user_id"].FirstOrDefault() ?? string.Empty;
                ctx.Response.StatusCode = StatusCodes.Status200OK;
                ctx.Response.ContentType = "application/json";
                string json = userId == "77777"
                    ? """{"data":[{"user_id":"77777","user_login":"bob","user_name":"Bob"}]}"""
                    : """{"data":[]}""";
                await ctx.Response.WriteAsync(json).ConfigureAwait(false);
            });

            server.RegisterHandler("GET", "/helix/moderation/banned", static async ctx =>
            {
                string userId = ctx.Request.Query["user_id"].FirstOrDefault() ?? string.Empty;
                ctx.Response.StatusCode = StatusCodes.Status200OK;
                ctx.Response.ContentType = "application/json";
                string json = userId == "77777"
                    ? """{"data":[{"user_id":"77777","user_login":"bob","user_name":"Bob"}]}"""
                    : """{"data":[]}""";
                await ctx.Response.WriteAsync(json).ConfigureAwait(false);
            });

            server.RegisterHandler("GET", "/helix/channels/followers", static async ctx =>
            {
                string userId = ctx.Request.Query["user_id"].FirstOrDefault() ?? string.Empty;
                ctx.Response.StatusCode = StatusCodes.Status200OK;
                ctx.Response.ContentType = "application/json";
                string json = userId == "55555"
                    ? """{"total":1,"data":[{"user_id":"55555","user_login":"alice","user_name":"Alice","followed_at":"2026-01-01T00:00:00Z"}]}"""
                    : """{"total":0,"data":[]}""";
                await ctx.Response.WriteAsync(json).ConfigureAwait(false);
            });

            server.RegisterHandler("GET", "/helix/subscriptions/user", static async ctx =>
            {
                string userId = ctx.Request.Query["user_id"].FirstOrDefault() ?? string.Empty;
                ctx.Response.ContentType = "application/json";
                if (userId == "55555")
                {
                    ctx.Response.StatusCode = StatusCodes.Status200OK;
                    await ctx.Response.WriteAsync("""
                        {
                          "data": [
                            {
                              "broadcaster_id": "12345",
                              "broadcaster_login": "broadcaster",
                              "broadcaster_name": "Broadcaster",
                              "is_gift": true,
                              "tier": "2000"
                            }
                          ]
                        }
                        """).ConfigureAwait(false);
                    return;
                }

                ctx.Response.StatusCode = StatusCodes.Status404NotFound;
                await ctx.Response.WriteAsync("""{"error":"Not Found","status":404,"message":"User is not subscribed."}""").ConfigureAwait(false);
            });

            using TwitchSession session = CreateFullReadScopeSession(server.HelixBaseUri);
            using TestHarness harness = CreateHarness(session);
            ActionBlockPredicateContext context = CreatePredicateContext(
                harness.ServiceProvider,
                actorIdentity: new PlatformUserIdentity("twitch", "55555", "alice"));

            // Actor identity ("55555" / alice)
            _ = (await ResolveAsync(harness.Catalog, "Twitch.User.IsVip", context)).Should().Be("true");
            _ = (await ResolveAsync(harness.Catalog, "Twitch.User.IsModerator", context)).Should().Be("false");
            _ = (await ResolveAsync(harness.Catalog, "Twitch.User.IsBanned", context)).Should().Be("false");
            _ = (await ResolveAsync(harness.Catalog, "Twitch.User.IsFollower", context)).Should().Be("true");
            _ = (await ResolveAsync(harness.Catalog, "Twitch.User.IsSubscriber", context)).Should().Be("true");
            _ = (await ResolveAsync(harness.Catalog, "Twitch.User.SubscriptionTier", context)).Should().Be("2000");
            _ = (await ResolveAsync(harness.Catalog, "Twitch.User.IsGiftSubscription", context)).Should().Be("true");

            // Explicit :arg login ("bob" -> resolved via /helix/users to "77777")
            _ = (await ResolveAsync(harness.Catalog, "Twitch.User.IsVip:bob", context)).Should().Be("false");
            _ = (await ResolveAsync(harness.Catalog, "Twitch.User.IsModerator:bob", context)).Should().Be("true");
            _ = (await ResolveAsync(harness.Catalog, "Twitch.User.IsBanned:bob", context)).Should().Be("true");
            _ = (await ResolveAsync(harness.Catalog, "Twitch.User.IsFollower:bob", context)).Should().Be("false");
            _ = (await ResolveAsync(harness.Catalog, "Twitch.User.IsSubscriber:bob", context)).Should().Be("false");
            _ = (await ResolveAsync(harness.Catalog, "Twitch.User.SubscriptionTier:bob", context)).Should().BeNull();
            _ = (await ResolveAsync(harness.Catalog, "Twitch.User.IsGiftSubscription:bob", context)).Should().BeNull();

            // User login resolution for "bob" and actor subscription lookup were both memoized.
            _ = server.CountRequests("/helix/users").Should().Be(1);
            _ = server.CountRequests("/helix/subscriptions/user").Should().Be(2);
        }
    }

    #endregion UserPredicates

    #region PollsPredictionsAdsRewardsAndEngagementPredicates

    [Fact]
    [Trait("Member", "TryResolveAsync")]
    public async Task PollsPredictionsAdsChannelPointsAndEngagementPredicatesResolveAllEndpoints()
    {
        FakeTimeProvider fakeTime = new(new DateTimeOffset(2026, 6, 1, 14, 0, 0, TimeSpan.Zero));
        TwitchHelixMockServer server = await TwitchHelixMockServer
            .StartAsync(TestContext.Current.CancellationToken)
            .ConfigureAwait(true);

        await using (server.ConfigureAwait(true))
        {
            Guid rewardId = Guid.Parse("aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee");

            server.RegisterHandler("GET", "/helix/polls", static async ctx =>
            {
                ctx.Response.StatusCode = StatusCodes.Status200OK;
                ctx.Response.ContentType = "application/json";
                await ctx.Response.WriteAsync("""
                    {
                      "data": [
                        {
                          "id": "poll-1",
                          "broadcaster_id": "12345",
                          "title": "Next Game?",
                          "status": "ACTIVE"
                        }
                      ]
                    }
                    """).ConfigureAwait(false);
            });

            server.RegisterHandler("GET", "/helix/predictions", static async ctx =>
            {
                ctx.Response.StatusCode = StatusCodes.Status200OK;
                ctx.Response.ContentType = "application/json";
                await ctx.Response.WriteAsync("""
                    {
                      "data": [
                        {
                          "id": "11111111-2222-3333-4444-555555555555",
                          "broadcaster_id": "12345",
                          "title": "Win this match?",
                          "status": "LOCKED"
                        }
                      ]
                    }
                    """).ConfigureAwait(false);
            });

            server.RegisterHandler("GET", "/helix/channels/ads", static async ctx =>
            {
                ctx.Response.StatusCode = StatusCodes.Status200OK;
                ctx.Response.ContentType = "application/json";
                await ctx.Response.WriteAsync("""
                    {
                      "data": [
                        {
                          "snooze_count": 3,
                          "preroll_free_time": 1800,
                          "next_ad_at": "2026-06-01T14:45:00Z"
                        }
                      ]
                    }
                    """).ConfigureAwait(false);
            });

            server.RegisterHandler("GET", "/helix/channel_points/custom_rewards", async ctx =>
            {
                ctx.Response.StatusCode = StatusCodes.Status200OK;
                ctx.Response.ContentType = "application/json";
                await ctx.Response.WriteAsync($$"""
                    {
                      "data": [
                        {
                          "id": "{{rewardId:D}}",
                          "broadcaster_id": "12345",
                          "title": "Hydrate",
                          "cost": 500,
                          "is_enabled": true,
                          "is_paused": false,
                          "is_in_stock": true
                        }
                      ]
                    }
                    """).ConfigureAwait(false);
            });

            server.RegisterHandler("GET", "/helix/hypetrain/status", static async ctx =>
            {
                ctx.Response.StatusCode = StatusCodes.Status200OK;
                ctx.Response.ContentType = "application/json";
                await ctx.Response.WriteAsync("""
                    {
                      "data": [
                        {
                          "current": {
                            "id": "ht-1",
                            "level": 4
                          }
                        }
                      ]
                    }
                    """).ConfigureAwait(false);
            });

            server.RegisterHandler("GET", "/helix/goals", static async ctx =>
            {
                ctx.Response.StatusCode = StatusCodes.Status200OK;
                ctx.Response.ContentType = "application/json";
                await ctx.Response.WriteAsync("""{"data":[{"id":"goal-1","type":"follower","current_amount":50,"target_amount":100}]}""").ConfigureAwait(false);
            });

            server.RegisterHandler("GET", "/helix/charity/campaigns", static async ctx =>
            {
                ctx.Response.StatusCode = StatusCodes.Status200OK;
                ctx.Response.ContentType = "application/json";
                await ctx.Response.WriteAsync("""{"data":[{"id":"charity-1","charity_name":"Example Charity"}]}""").ConfigureAwait(false);
            });

            server.RegisterHandler("GET", "/helix/schedule", static async ctx =>
            {
                ctx.Response.StatusCode = StatusCodes.Status200OK;
                ctx.Response.ContentType = "application/json";
                await ctx.Response.WriteAsync("""
                    {
                      "data": {
                        "broadcaster_id": "12345",
                        "vacation": {
                          "start_time": "2026-06-01T12:00:00Z",
                          "end_time": "2026-06-02T12:00:00Z"
                        }
                      }
                    }
                    """).ConfigureAwait(false);
            });

            server.RegisterHandler("GET", "/helix/guest_star/session", static async ctx =>
            {
                ctx.Response.StatusCode = StatusCodes.Status200OK;
                ctx.Response.ContentType = "application/json";
                await ctx.Response.WriteAsync("""{"data":[{"id":"gs-1","guests":[]}]}""").ConfigureAwait(false);
            });

            using TwitchSession session = CreateFullReadScopeSession(server.HelixBaseUri);
            using TestHarness harness = CreateHarness(session, fakeTime);
            ActionBlockPredicateContext context = CreatePredicateContext(
                harness.ServiceProvider,
                payload: new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase)
                {
                    ["rewardId"] = rewardId.ToString("D"),
                });

            _ = (await ResolveAsync(harness.Catalog, "Twitch.Poll.IsActive", context)).Should().Be("true");
            _ = (await ResolveAsync(harness.Catalog, "Twitch.Poll.Title", context)).Should().Be("Next Game?");

            _ = (await ResolveAsync(harness.Catalog, "Twitch.Prediction.IsActive", context)).Should().Be("false");
            _ = (await ResolveAsync(harness.Catalog, "Twitch.Prediction.Status", context)).Should().Be("Locked");
            _ = (await ResolveAsync(harness.Catalog, "Twitch.Prediction.Title", context)).Should().Be("Win this match?");

            _ = (await ResolveAsync(harness.Catalog, "Twitch.Ads.SnoozeCount", context)).Should().Be("3");
            _ = (await ResolveAsync(harness.Catalog, "Twitch.Ads.PrerollFreeTimeSeconds", context)).Should().Be("1800");
            _ = (await ResolveAsync(harness.Catalog, "Twitch.Ads.NextAdAt", context)).Should().Be("2026-06-01T14:45:00.0000000+00:00");

            // Channel points resolved both via payload rewardId and explicit :rewardId
            _ = (await ResolveAsync(harness.Catalog, "Twitch.ChannelPoints.RewardIsEnabled", context)).Should().Be("true");
            _ = (await ResolveAsync(harness.Catalog, $"Twitch.ChannelPoints.RewardIsPaused:{rewardId:D}", context)).Should().Be("false");
            _ = (await ResolveAsync(harness.Catalog, $"Twitch.ChannelPoints.RewardIsInStock:{rewardId:D}", context)).Should().Be("true");
            _ = (await ResolveAsync(harness.Catalog, "Twitch.ChannelPoints.RewardCost", context)).Should().Be("500");

            _ = (await ResolveAsync(harness.Catalog, "Twitch.HypeTrain.IsActive", context)).Should().Be("true");
            _ = (await ResolveAsync(harness.Catalog, "Twitch.HypeTrain.Level", context)).Should().Be("4");
            _ = (await ResolveAsync(harness.Catalog, "Twitch.Goals.HasActiveGoal", context)).Should().Be("true");
            _ = (await ResolveAsync(harness.Catalog, "Twitch.Charity.HasActiveCampaign", context)).Should().Be("true");
            _ = (await ResolveAsync(harness.Catalog, "Twitch.Schedule.IsOnVacation", context)).Should().Be("true");
            _ = (await ResolveAsync(harness.Catalog, "Twitch.GuestStar.IsSessionActive", context)).Should().Be("true");

            _ = server.CountRequests("/helix/channel_points/custom_rewards").Should().Be(1);
            _ = server.CountRequests("/helix/hypetrain/status").Should().Be(1);
        }
    }

    #endregion PollsPredictionsAdsRewardsAndEngagementPredicates

    #region MemoizationAndDispatcherIntegration

    [Fact]
    [Trait("Member", "DispatchEventTriggerAsync")]
    public async Task ActionBlockTriggerDispatcherEvaluatesFiveTwitchChatPredicatesWithSingleHelixRequestAndSupportsHelixTag()
    {
        TwitchHelixMockServer server = await TwitchHelixMockServer
            .StartAsync(TestContext.Current.CancellationToken)
            .ConfigureAwait(true);

        await using (server.ConfigureAwait(true))
        {
            server.RegisterHandler("GET", "/helix/chat/settings", static async ctx =>
            {
                ctx.Response.StatusCode = StatusCodes.Status200OK;
                ctx.Response.ContentType = "application/json";
                await ctx.Response.WriteAsync("""
                    {
                      "data": [
                        {
                          "broadcaster_id": "12345",
                          "slow_mode": true,
                          "slow_mode_wait_time": 5,
                          "follower_mode": true,
                          "follower_mode_duration": 10,
                          "subscriber_mode": false
                        }
                      ]
                    }
                    """).ConfigureAwait(false);
            });

            server.RegisterHandler("GET", "/helix/streams", static async ctx =>
            {
                ctx.Response.StatusCode = StatusCodes.Status200OK;
                ctx.Response.ContentType = "application/json";
                await ctx.Response.WriteAsync("""
                    {
                      "data": [
                        {
                          "id": "stream-9",
                          "user_id": "12345",
                          "user_login": "broadcaster",
                          "game_name": "Elden Ring",
                          "title": "Boss Rush"
                        }
                      ]
                    }
                    """).ConfigureAwait(false);
            });

            using TwitchSession session = CreateFullReadScopeSession(server.HelixBaseUri);
            using TestHarness harness = CreateHarness(session);

            WorkspaceActionBlockTask task = await harness.ActionBlockStore.UpsertTaskAsync(new WorkspaceActionBlockTask
            {
                Id = Guid.CreateVersion7(),
                WorkspaceId = harness.WorkspaceId,
                Name = "Chat Guarded Response",
                Blocks =
                [
                    new IfActionBlock(
                        new ActionBlockConditionGroup(
                        [
                            new("Twitch.Stream.Title", ActionBlockComparisonOperator.Equals, "Boss Rush"),
                        ]),
                        ThenBlocks: [new SendMessageActionBlock("Matched Elden Ring chat guard!")]),
                ],
            }, TestContext.Current.CancellationToken);

            _ = await harness.ActionBlockStore.UpsertProfileAsync(new WorkspaceActionBlockProfile
            {
                Id = Guid.CreateVersion7(),
                WorkspaceId = harness.WorkspaceId,
                Name = "Five Chat Clauses Plus Helix Game Tag",
                IsEnabled = true,
                AttachedTaskId = task.Id,
                Trigger = new ProfileTriggerDefinition
                {
                    TriggerId = BuiltInTriggerIds.ChatMessage,
                    PlatformId = "twitch",
                },
                Predicates = new ActionBlockConditionGroup(
                [
                    new("Twitch.Chat.SlowMode", ActionBlockComparisonOperator.Equals, "true", ActionBlockLogicalCombinator.And),
                    new("Twitch.Chat.SlowModeWaitTime", ActionBlockComparisonOperator.GreaterThanOrEqual, "5", ActionBlockLogicalCombinator.And),
                    new("Twitch.Chat.FollowerMode", ActionBlockComparisonOperator.Equals, "true", ActionBlockLogicalCombinator.And),
                    new("Twitch.Chat.FollowerModeDuration", ActionBlockComparisonOperator.Equals, "10", ActionBlockLogicalCombinator.And),
                    new("Twitch.Chat.SubscriberMode", ActionBlockComparisonOperator.Equals, "false", ActionBlockLogicalCombinator.And),
                    new("{game}", ActionBlockComparisonOperator.Equals, "Elden Ring"),
                ]),
            }, TestContext.Current.CancellationToken);

            IReadOnlyList<ActionExecutionTrace> traces = await harness.TriggerDispatcher.DispatchEventTriggerAsync(
                new ActionBlockTriggerEvent(
                    harness.WorkspaceId,
                    BuiltInTriggerIds.ChatMessage,
                    "twitch",
                    "12345",
                    "broadcaster",
                    new PlatformUserIdentity("twitch", "999", "viewer"),
                    Message: null,
                    new Dictionary<string, string>
                    {
                        ["senderLogin"] = "viewer",
                        ["message"] = "hello!",
                    }),
                TestContext.Current.CancellationToken);

            _ = traces.Should().ContainSingle().Which.Succeeded.Should().BeTrue();
            _ = harness.SentMessages.Should().ContainSingle().Which.Message.Should().Be("Matched Elden Ring chat guard!");
            _ = server.CountRequests("/helix/chat/settings").Should().Be(1);
            _ = server.CountRequests("/helix/streams").Should().Be(2); // 1 for {game} in Profile + 1 for IfActionBlock
        }
    }

    #endregion MemoizationAndDispatcherIntegration

    #region GracefulDegradation

    [Fact]
    [Trait("Member", "TryResolveAsync")]
    public async Task PredicatesDegradeGracefullyAndDisposeLeaseWhenScopesMissingOrSessionUnavailable()
    {
        TwitchHelixMockServer server = await TwitchHelixMockServer
            .StartAsync(TestContext.Current.CancellationToken)
            .ConfigureAwait(true);

        await using (server.ConfigureAwait(true))
        {
            using TwitchSession emptyScopeSession = new()
            {
                CustomBaseUri = server.HelixBaseUri,
                CustomClientId = "twitch-client",
                Token = new TwitchToken
                {
                    OAuth = _testOAuthSecret,
                    Type = TwitchToken.TokenType.User,
                    UserId = "12345",
                    Scopes = [],
                },
            };

            TrackingSessionProvider sessionProvider = new(emptyScopeSession);
            ServiceCollection services = new();
            _ = services.AddSingleton<ITwitchWorkspaceSessionProvider>(sessionProvider);
            using ServiceProvider sp = services.BuildServiceProvider();

            TwitchActionBlockPredicateProvider provider = new();
            ActionBlockPredicateContext context = CreatePredicateContext(sp);

            // Missing scopes must return Handled(null) cleanly without throwing or leaking OAuth tokens.
            ActionBlockPredicateResolution adsRes = await provider.TryResolveAsync("Twitch.Ads.SnoozeCount", context, TestContext.Current.CancellationToken);
            _ = adsRes.Handled.Should().BeTrue();
            _ = adsRes.Value.Should().BeNull();

            ActionBlockPredicateResolution chatRes = await provider.TryResolveAsync("Twitch.Chat.SlowMode", context, TestContext.Current.CancellationToken);
            _ = chatRes.Handled.Should().BeTrue();
            _ = chatRes.Value.Should().BeNull();

            ActionBlockPredicateResolution shieldRes = await provider.TryResolveAsync("Twitch.Moderation.ShieldModeActive", context, TestContext.Current.CancellationToken);
            _ = shieldRes.Handled.Should().BeTrue();
            _ = shieldRes.Value.Should().BeNull();

            _ = sessionProvider.CreatedLeases.Should().HaveCount(3);
            _ = sessionProvider.CreatedLeases.Should().AllSatisfy(static lease => IsLeaseDisposed(lease).Should().BeTrue());

            // Missing session provider / null lease degrades cleanly without throwing.
            using ServiceProvider emptySp = new ServiceCollection().BuildServiceProvider();
            ActionBlockPredicateContext noSessionContext = new()
            {
                WorkspaceId = Guid.CreateVersion7(),
                PlatformId = "twitch",
                ServiceProvider = emptySp,
            };

            ActionBlockPredicateResolution noSessionRes = await provider.TryResolveAsync("Twitch.Stream.IsLive", noSessionContext, TestContext.Current.CancellationToken);
            _ = noSessionRes.Handled.Should().BeTrue();
            _ = noSessionRes.Value.Should().BeNull();

            // Null session returned by provider degrades cleanly.
            ServiceCollection nullServices = new();
            _ = nullServices.AddSingleton<ITwitchWorkspaceSessionProvider>(new NullSessionProvider());
            using ServiceProvider nullSp = nullServices.BuildServiceProvider();
            ActionBlockPredicateResolution nullLeaseRes = await provider.TryResolveAsync(
                "Twitch.Channel.Title",
                CreatePredicateContext(nullSp),
                TestContext.Current.CancellationToken);
            _ = nullLeaseRes.Handled.Should().BeTrue();
            _ = nullLeaseRes.Value.Should().BeNull();
        }
    }

    #endregion GracefulDegradation

    #region Private Helpers

    /// <summary>
    /// Resolves a predicate key via <paramref name="catalog"/> and asserts it was handled.
    /// </summary>
    private static async Task<string?> ResolveAsync(
        ActionBlockCatalog catalog,
        string key,
        ActionBlockPredicateContext context)
    {
        ActionBlockPredicateResolution resolution = await catalog
            .TryResolvePredicateAsync(key, context, TestContext.Current.CancellationToken)
            .ConfigureAwait(false);
        _ = resolution.Handled.Should().BeTrue($"predicate '{key}' should be handled");
        return resolution.Value;
    }

    /// <summary>
    /// Creates an <see cref="ActionBlockPredicateContext"/> bound to <paramref name="serviceProvider"/>.
    /// </summary>
    private static ActionBlockPredicateContext CreatePredicateContext(
        IServiceProvider serviceProvider,
        PlatformUserIdentity? actorIdentity = null,
        IReadOnlyDictionary<string, string?>? payload = null) =>
        new()
        {
            WorkspaceId = Guid.Parse("22222222-2222-2222-2222-222222222222"),
            PlatformId = "twitch",
            ActorIdentity = actorIdentity,
            Payload = payload ?? new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase),
            ServiceProvider = serviceProvider,
        };

    /// <summary>
    /// Creates a <see cref="TwitchSession"/> granted all read scopes needed for the Twitch predicate catalog.
    /// </summary>
    private static TwitchSession CreateFullReadScopeSession(Uri helixBaseUri) =>
        new()
        {
            CustomBaseUri = helixBaseUri,
            CustomClientId = "twitch-client",
            Token = new TwitchToken
            {
                OAuth = _testOAuthSecret,
                Type = TwitchToken.TokenType.User,
                UserId = "12345",
                Login = "broadcaster",
                Scopes =
                [
                    Scope.ChannelReadSubscriptions,
                    Scope.UserReadSubscriptions,
                    Scope.ModeratorReadFollowers,
                    Scope.ModeratorReadChatSettings,
                    Scope.ModeratorReadChatMessages,
                    Scope.ModeratorReadShieldMode,
                    Scope.ChannelReadVips,
                    Scope.ModerationRead,
                    Scope.ChannelReadPolls,
                    Scope.ChannelReadPredictions,
                    Scope.ChannelReadAds,
                    Scope.ChannelReadRedemptions,
                    Scope.ChannelReadHypeTrain,
                    Scope.ChannelReadGoals,
                    Scope.ChannelReadCharity,
                    Scope.ChannelReadGuestStar,
                ],
            },
        };

    /// <summary>
    /// Creates an isolated test harness wiring <see cref="ActionBlockCatalog"/>, <see cref="ActionFlowRunner"/>, and <see cref="ActionBlockTriggerDispatcher"/>.
    /// </summary>
    [SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope", Justification = "Ownership of ServiceProvider and ActionBlockTriggerDispatcher is transferred to TestHarness.")]
    private static TestHarness CreateHarness(TwitchSession session, TimeProvider? timeProvider = null)
    {
        TimeProvider effectiveTime = timeProvider ?? TimeProvider.System;
        TrackingSessionProvider sessionProvider = new(session);
        ServiceCollection services = new();
        _ = services.AddSingleton<ITwitchWorkspaceSessionProvider>(sessionProvider);
        _ = services.AddSingleton(effectiveTime);

        ServiceProvider rootProvider = services.BuildServiceProvider();
        IServiceScopeFactory scopeFactory = rootProvider.GetRequiredService<IServiceScopeFactory>();

        ActionBlockCatalog catalog = new(
            [.. CoreActionBlockCatalogFactory.CreateDefaultActions(), .. TwitchActionBlockCatalogFactory.CreateDefaultActions()],
            CoreActionBlockCatalogFactory.CreateDefaultTriggers(),
            [new CoreActionBlockPredicateProvider(), new TwitchActionBlockPredicateProvider(effectiveTime)]);

        TagRegistry tagRegistry = new(
        [
            .. CoreTagRegistryFactory.CreateDefaultHandlers(),
            .. TwitchTagRegistryFactory.CreateDefaultHandlers(),
        ]);

        InMemoryActionBlockStore store = new();
        ConcurrentQueue<OutboundChatMessage> sentMessages = new();
        RecordingOutboundDispatcher outbound = new(sentMessages);

        ActionFlowRunner flowRunner = new(
            catalog,
            tagRegistry,
            new RuntimeExecutionTracker(),
            actionBlockStore: store,
            outboundChatDispatcher: outbound,
            scopeFactory: scopeFactory,
            serviceProvider: rootProvider,
            timeProvider: effectiveTime);

        ActionBlockTriggerDispatcher triggerDispatcher = new(
            flowRunner,
            tagRegistry,
            actionBlockStore: store,
            scopeFactory: scopeFactory,
            timeProvider: effectiveTime,
            catalog: catalog);

        return new TestHarness(
            Guid.Parse("22222222-2222-2222-2222-222222222222"),
            rootProvider,
            catalog,
            store,
            flowRunner,
            triggerDispatcher,
            sentMessages);
    }

    /// <summary>
    /// Inspects whether a <see cref="TwitchWorkspaceSessionLease"/> has been disposed.
    /// </summary>
    private static bool IsLeaseDisposed(TwitchWorkspaceSessionLease lease)
    {
        FieldInfo? field = typeof(TwitchWorkspaceSessionLease).GetField("_disposed", BindingFlags.Instance | BindingFlags.NonPublic);
        return field is not null && (bool)(field.GetValue(lease) ?? false);
    }

    #endregion Private Helpers

    #region Test Stubs

    /// <summary>
    /// Disposable test harness owning DI services and Action Block runtime instances.
    /// </summary>
    private sealed record TestHarness(
        Guid WorkspaceId,
        ServiceProvider ServiceProvider,
        ActionBlockCatalog Catalog,
        InMemoryActionBlockStore ActionBlockStore,
        ActionFlowRunner FlowRunner,
        ActionBlockTriggerDispatcher TriggerDispatcher,
        ConcurrentQueue<OutboundChatMessage> SentMessages) : IDisposable
    {
        /// <inheritdoc/>
        public void Dispose()
        {
            this.TriggerDispatcher.Dispose();
            this.ServiceProvider.Dispose();
        }
    }

    /// <summary>
    /// Session provider tracking every leased <see cref="TwitchWorkspaceSessionLease"/> to assert disposal.
    /// </summary>
    private sealed class TrackingSessionProvider(TwitchSession session) : ITwitchWorkspaceSessionProvider
    {
        /// <summary>
        /// Gets all created session leases.
        /// </summary>
        public ConcurrentQueue<TwitchWorkspaceSessionLease> CreatedLeases { get; } = new();

        /// <inheritdoc/>
        [SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope", Justification = "Ownership of the returned TwitchWorkspaceSessionLease is transferred to the caller.")]
        public ValueTask<TwitchWorkspaceSessionLease?> GetSessionAsync(Guid workspaceId, CancellationToken cancellationToken = default)
        {
            TwitchWorkspaceSessionLease lease = new(session, "12345", "broadcaster", ownsSession: false);
            this.CreatedLeases.Enqueue(lease);
            return ValueTask.FromResult<TwitchWorkspaceSessionLease?>(lease);
        }
    }

    /// <summary>
    /// Session provider returning <see langword="null"/> for graceful degradation testing.
    /// </summary>
    private sealed class NullSessionProvider : ITwitchWorkspaceSessionProvider
    {
        /// <inheritdoc/>
        [SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope", Justification = "Ownership of the returned TwitchWorkspaceSessionLease is transferred to the caller.")]
        public ValueTask<TwitchWorkspaceSessionLease?> GetSessionAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<TwitchWorkspaceSessionLease?>(null);
    }

    /// <summary>
    /// Recording <see cref="IOutboundChatDispatcher"/> capturing messages dispatched by Action Block tasks.
    /// </summary>
    private sealed class RecordingOutboundDispatcher(ConcurrentQueue<OutboundChatMessage> queue) : IOutboundChatDispatcher
    {
        /// <inheritdoc/>
        public ValueTask EnqueueAsync(OutboundChatMessage message, CancellationToken cancellationToken = default)
        {
            queue.Enqueue(message);
            return ValueTask.CompletedTask;
        }
    }

    /// <summary>
    /// In-memory <see cref="IActionBlockStore"/> for offline Action Block dispatcher tests.
    /// </summary>
    private sealed class InMemoryActionBlockStore : IActionBlockStore
    {
        /// <summary>Stored tasks keyed by identifier.</summary>
        private readonly ConcurrentDictionary<Guid, WorkspaceActionBlockTask> _tasks = new();

        /// <summary>Stored profiles keyed by identifier.</summary>
        private readonly ConcurrentDictionary<Guid, WorkspaceActionBlockProfile> _profiles = new();

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<WorkspaceActionBlockTask>> GetTasksAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<WorkspaceActionBlockTask>>([.. this._tasks.Values.Where(t => t.WorkspaceId == workspaceId)]);

        /// <inheritdoc/>
        public ValueTask<WorkspaceActionBlockTask?> GetTaskByIdAsync(Guid workspaceId, Guid taskId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._tasks.TryGetValue(taskId, out WorkspaceActionBlockTask? t) && t.WorkspaceId == workspaceId ? t : null);

        /// <inheritdoc/>
        public ValueTask<WorkspaceActionBlockTask?> GetTaskByNameAsync(Guid workspaceId, string name, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._tasks.Values.FirstOrDefault(t => t.WorkspaceId == workspaceId && string.Equals(t.Name, name, StringComparison.OrdinalIgnoreCase)));

        /// <inheritdoc/>
        public ValueTask<WorkspaceActionBlockTask> UpsertTaskAsync(WorkspaceActionBlockTask task, CancellationToken cancellationToken = default)
        {
            if (task.Id == Guid.Empty)
            {
                task.Id = Guid.CreateVersion7();
            }

            this._tasks[task.Id] = task;
            return ValueTask.FromResult(task);
        }

        /// <inheritdoc/>
        public ValueTask<bool> DeleteTaskAsync(Guid workspaceId, Guid taskId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._tasks.TryGetValue(taskId, out WorkspaceActionBlockTask? t) && t.WorkspaceId == workspaceId && this._tasks.TryRemove(taskId, out _));

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<WorkspaceActionBlockProfile>> GetProfilesAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<WorkspaceActionBlockProfile>>([.. this._profiles.Values.Where(p => p.WorkspaceId == workspaceId)]);

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<WorkspaceActionBlockProfile>> GetAllProfilesAsync(CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<WorkspaceActionBlockProfile>>([.. this._profiles.Values]);

        /// <inheritdoc/>
        public ValueTask<WorkspaceActionBlockProfile?> GetProfileByIdAsync(Guid workspaceId, Guid profileId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._profiles.TryGetValue(profileId, out WorkspaceActionBlockProfile? p) && p.WorkspaceId == workspaceId ? p : null);

        /// <inheritdoc/>
        public ValueTask<WorkspaceActionBlockProfile?> GetProfileByNameAsync(Guid workspaceId, string name, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._profiles.Values.FirstOrDefault(p => p.WorkspaceId == workspaceId && string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase)));

        /// <inheritdoc/>
        public ValueTask<WorkspaceActionBlockProfile> UpsertProfileAsync(WorkspaceActionBlockProfile profile, CancellationToken cancellationToken = default)
        {
            if (profile.Id == Guid.Empty)
            {
                profile.Id = Guid.CreateVersion7();
            }

            this._profiles[profile.Id] = profile;
            return ValueTask.FromResult(profile);
        }

        /// <inheritdoc/>
        public ValueTask<bool> SetProfileEnabledAsync(Guid workspaceId, Guid profileId, bool isEnabled, CancellationToken cancellationToken = default)
        {
            if (this._profiles.TryGetValue(profileId, out WorkspaceActionBlockProfile? profile) && profile.WorkspaceId == workspaceId)
            {
                profile.IsEnabled = isEnabled;
                return ValueTask.FromResult(true);
            }

            return ValueTask.FromResult(false);
        }

        /// <inheritdoc/>
        public ValueTask<bool> DeleteProfileAsync(Guid workspaceId, Guid profileId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._profiles.TryGetValue(profileId, out WorkspaceActionBlockProfile? p) && p.WorkspaceId == workspaceId && this._profiles.TryRemove(profileId, out _));
    }

    #endregion Test Stubs
}
