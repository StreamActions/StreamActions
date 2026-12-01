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
using StreamActions.Core.Actions;
using StreamActions.Core.Templates;
using StreamActions.Twitch.Api.Common;
using StreamActions.Twitch.OAuth;
using StreamActions.Twitch.UI.Abstractions;
using StreamActions.Twitch.UI.Actions;
using StreamActions.Twitch.UI.Tests.Infrastructure;
using System.Reflection;
using System.Text.Json;
using Xunit;

namespace StreamActions.Twitch.UI.Tests.Actions;

public sealed class TwitchActionBlockActionsTests
{
    #region Private Constants

    /// <summary>
    /// Test OAuth token value used to verify that secrets never leak into action error messages.
    /// </summary>
    private const string _testOAuthSecret = "secret-oauth-token-12345";

    #endregion Private Constants

    #region CreateDefaultActions

    [Fact]
    [Trait("Member", "CreateDefaultActions")]
    public void CreateDefaultActionsRegistersHierarchicalCategoryPaths()
    {
        ActionBlockCatalog catalog = new(
            TwitchActionBlockCatalogFactory.CreateDefaultActions(),
            []);

        IReadOnlyList<ActionCategoryNode> tree = catalog.BuildActionCategoryTree();
        ActionCategoryNode twitchNode = tree.Should().ContainSingle(static n => n.Name == "Twitch").Subject;
        ActionCategoryNode apiNode = twitchNode.Children.Should().ContainSingle(static n => n.Name == "Api").Subject;
        _ = apiNode.Children.Should().Contain(static n => n.Name == "Clips")
            .Which.Actions.Should().ContainSingle(static a => a.ActionId == "twitch.api.clips.create");
        _ = catalog.SearchActions("Clips").Should().ContainSingle(static a => a.ActionId == "twitch.api.clips.create");
    }

    [Fact]
    [Trait("Member", "CreateDefaultActions")]
    public void CreateDefaultActionsExcludesEventSubConduitsExtensionsDropsAndDeleteVideos()
    {
        IReadOnlyList<IPlatformActionHandler> actions = TwitchActionBlockCatalogFactory.CreateDefaultActions();
        IReadOnlyList<string> actionIds = [.. actions.Select(static a => a.ActionId)];

        _ = actionIds.Should().HaveCount(47);
        _ = actionIds.Should().OnlyHaveUniqueItems();
        _ = actionIds.Should().NotContain(static id =>
            id.Contains("eventsub", StringComparison.OrdinalIgnoreCase)
            || id.Contains("conduit", StringComparison.OrdinalIgnoreCase)
            || id.Contains("extension", StringComparison.OrdinalIgnoreCase)
            || id.Contains("drops", StringComparison.OrdinalIgnoreCase)
            || id.Contains("entitlement", StringComparison.OrdinalIgnoreCase)
            || id.Contains("delete_video", StringComparison.OrdinalIgnoreCase)
            || id.Contains("videos.delete", StringComparison.OrdinalIgnoreCase));
    }

    #endregion CreateDefaultActions

    #region ClipsAndStreams

    [Fact]
    [Trait("Member", "ExecuteAsync")]
    public async Task CreateClipActionHandlerInvokesHelixEndpointAndStoresOutputVariable()
    {
        TwitchHelixMockServer server = await TwitchHelixMockServer
            .StartAsync(TestContext.Current.CancellationToken)
            .ConfigureAwait(true);

        await using (server.ConfigureAwait(true))
        {
            server.RegisterHandler("POST", "/helix/clips", async context =>
            {
                context.Response.StatusCode = StatusCodes.Status202Accepted;
                context.Response.ContentType = "application/json";
                await context.Response.WriteAsync("""
                    {"data":[{"id":"clip-999","edit_url":"https://clips.twitch.tv/clip-999/edit"}]}
                    """).ConfigureAwait(false);
            });

            using TwitchSession session = CreateFullScopeSession(server.HelixBaseUri);
            ActionFlowRunner runner = CreateRunner(session, out StubSessionProvider _);

            ActionExecutionTrace trace = await ExecuteSingleBlockAsync(
                runner,
                "twitch.api.clips.create",
                new Dictionary<string, string> { ["title"] = "Epic Play", ["duration"] = "30" },
                outputVariableName: "myClipUrl");

            _ = trace.Succeeded.Should().BeTrue();
            _ = trace.FinalVariables["myClipUrl"].Should().Be("https://clips.twitch.tv/clip-999/edit");
            _ = server.CountRequests("/helix/clips").Should().Be(1);
        }
    }

    [Fact]
    [Trait("Member", "ExecuteAsync")]
    public async Task CreateStreamMarkerActionHandlerInvokesHelixAndStoresMarkerId()
    {
        TwitchHelixMockServer server = await TwitchHelixMockServer
            .StartAsync(TestContext.Current.CancellationToken)
            .ConfigureAwait(true);

        await using (server.ConfigureAwait(true))
        {
            server.RegisterHandler("POST", "/helix/streams/markers", async context =>
            {
                context.Response.StatusCode = StatusCodes.Status200OK;
                context.Response.ContentType = "application/json";
                await context.Response.WriteAsync("""
                    {"data":[{"id":"marker-42","description":"Boss defeated"}]}
                    """).ConfigureAwait(false);
            });

            using TwitchSession session = CreateFullScopeSession(server.HelixBaseUri);
            ActionFlowRunner runner = CreateRunner(session, out StubSessionProvider _);

            ActionExecutionTrace trace = await ExecuteSingleBlockAsync(
                runner,
                "twitch.api.streams.create_marker",
                new Dictionary<string, string> { ["description"] = "Boss defeated" });

            _ = trace.Succeeded.Should().BeTrue();
            _ = trace.FinalVariables["markerId"].Should().Be("marker-42");
            _ = server.CountRequests("/helix/streams/markers").Should().Be(1);
        }
    }

    #endregion ClipsAndStreams

    #region Channels

    [Fact]
    [Trait("Member", "ExecuteAsync")]
    public async Task ModifyChannelInfoActionHandlerSendsAllSupportedFieldsToHelix()
    {
        TwitchHelixMockServer server = await TwitchHelixMockServer
            .StartAsync(TestContext.Current.CancellationToken)
            .ConfigureAwait(true);

        await using (server.ConfigureAwait(true))
        {
            server.RegisterStatusCode("PATCH", "/helix/channels", StatusCodes.Status204NoContent);

            using TwitchSession session = CreateFullScopeSession(server.HelixBaseUri);
            ActionFlowRunner runner = CreateRunner(session, out StubSessionProvider _);

            ActionExecutionTrace trace = await ExecuteSingleBlockAsync(
                runner,
                "twitch.api.channels.modify",
                new Dictionary<string, string>
                {
                    ["title"] = "Speedrun Attempts",
                    ["gameId"] = "509658",
                    ["broadcasterLanguage"] = "en",
                    ["delay"] = "15",
                    ["tags"] = "Speedrun; NoHit, English",
                    ["contentClassificationLabels"] = "Gambling=true; ProfanityVulgarity=false; DrugsIntoxication",
                    ["isBrandedContent"] = "true",
                });

            _ = trace.Succeeded.Should().BeTrue();
            RecordedHelixRequest request = server.RecordedRequests.Should().ContainSingle(static r => r.Path == "/helix/channels").Subject;
            _ = request.Method.Should().Be("PATCH");
            _ = request.Query["broadcaster_id"].Should().ContainSingle().Which.Should().Be("12345");

            using JsonDocument body = JsonDocument.Parse(request.Body);
            JsonElement root = body.RootElement;
            _ = root.GetProperty("title").GetString().Should().Be("Speedrun Attempts");
            _ = root.GetProperty("game_id").GetString().Should().Be("509658");
            _ = root.GetProperty("broadcaster_language").GetString().Should().Be("en");
            _ = root.GetProperty("delay").GetInt32().Should().Be(15);
            _ = root.GetProperty("is_branded_content").GetBoolean().Should().BeTrue();
            _ = root.GetProperty("tags").EnumerateArray().Select(static e => e.GetString()).Should().Equal("Speedrun", "NoHit", "English");

            JsonElement[] ccls = [.. root.GetProperty("content_classification_labels").EnumerateArray()];
            _ = ccls.Should().HaveCount(3);
            _ = ccls[0].GetProperty("id").GetString().Should().Be("Gambling");
            _ = ccls[0].GetProperty("is_enabled").GetBoolean().Should().BeTrue();
            _ = ccls[1].GetProperty("id").GetString().Should().Be("ProfanityVulgarity");
            _ = ccls[1].GetProperty("is_enabled").GetBoolean().Should().BeFalse();
            _ = ccls[2].GetProperty("id").GetString().Should().Be("DrugsIntoxication");
            _ = ccls[2].GetProperty("is_enabled").GetBoolean().Should().BeTrue();
        }
    }

    #endregion Channels

    #region ChannelPoints

    [Fact]
    [Trait("Member", "ExecuteAsync")]
    public async Task ChannelPointsActionsExecuteCreateUpdateDeleteRedemptionAndToggleOperations()
    {
        TwitchHelixMockServer server = await TwitchHelixMockServer
            .StartAsync(TestContext.Current.CancellationToken)
            .ConfigureAwait(true);

        await using (server.ConfigureAwait(true))
        {
            Guid rewardId = Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa");
            Guid redemption1 = Guid.Parse("bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb");
            Guid redemption2 = Guid.Parse("cccccccc-cccc-cccc-cccc-cccccccccccc");

            server.RegisterHandler("POST", "/helix/channel_points/custom_rewards", async context =>
            {
                context.Response.StatusCode = StatusCodes.Status200OK;
                context.Response.ContentType = "application/json";
                await context.Response.WriteAsync($$"""
                    {"data":[{"id":"{{rewardId:D}}","title":"Hydrate","cost":100}]}
                    """).ConfigureAwait(false);
            });

            server.RegisterHandler("PATCH", "/helix/channel_points/custom_rewards", async context =>
            {
                context.Response.StatusCode = StatusCodes.Status200OK;
                context.Response.ContentType = "application/json";
                await context.Response.WriteAsync($$"""
                    {"data":[{"id":"{{rewardId:D}}","is_enabled":false,"is_paused":true}]}
                    """).ConfigureAwait(false);
            });

            server.RegisterStatusCode("DELETE", "/helix/channel_points/custom_rewards", StatusCodes.Status204NoContent);

            server.RegisterHandler("PATCH", "/helix/channel_points/custom_rewards/redemptions", async context =>
            {
                context.Response.StatusCode = StatusCodes.Status200OK;
                context.Response.ContentType = "application/json";
                await context.Response.WriteAsync($$"""
                    {"data":[{"id":"{{redemption1:D}}","status":"FULFILLED"}]}
                    """).ConfigureAwait(false);
            });

            using TwitchSession session = CreateFullScopeSession(server.HelixBaseUri);
            ActionFlowRunner runner = CreateRunner(session, out StubSessionProvider _);

            ActionExecutionTrace createTrace = await ExecuteSingleBlockAsync(
                runner,
                "twitch.api.channel_points.create_reward",
                new Dictionary<string, string>
                {
                    ["title"] = "Hydrate",
                    ["cost"] = "100",
                    ["prompt"] = "Drink water",
                    ["maxPerStream"] = "5",
                });
            _ = createTrace.Succeeded.Should().BeTrue();
            _ = createTrace.FinalVariables["rewardId"].Should().Be(rewardId.ToString("D"));

            ActionExecutionTrace updateTrace = await ExecuteSingleBlockAsync(
                runner,
                "twitch.api.channel_points.update_reward",
                new Dictionary<string, string>
                {
                    ["rewardId"] = rewardId.ToString("D"),
                    ["cost"] = "250",
                });
            _ = updateTrace.Succeeded.Should().BeTrue();
            _ = updateTrace.FinalVariables["rewardId"].Should().Be(rewardId.ToString("D"));

            ActionExecutionTrace setEnabledTrace = await ExecuteSingleBlockAsync(
                runner,
                "twitch.channel_points.set_enabled",
                new Dictionary<string, string>
                {
                    ["rewardId"] = rewardId.ToString("D"),
                    ["enabled"] = "false",
                });
            _ = setEnabledTrace.Succeeded.Should().BeTrue();
            _ = setEnabledTrace.FinalVariables["rewardId"].Should().Be(rewardId.ToString("D"));

            ActionExecutionTrace setPausedTrace = await ExecuteSingleBlockAsync(
                runner,
                "twitch.channel_points.set_paused",
                new Dictionary<string, string>
                {
                    ["rewardId"] = rewardId.ToString("D"),
                    ["paused"] = "true",
                });
            _ = setPausedTrace.Succeeded.Should().BeTrue();
            _ = setPausedTrace.FinalVariables["rewardId"].Should().Be(rewardId.ToString("D"));

            ActionExecutionTrace redemptionTrace = await ExecuteSingleBlockAsync(
                runner,
                "twitch.api.channel_points.update_redemption",
                new Dictionary<string, string>
                {
                    ["rewardId"] = rewardId.ToString("D"),
                    ["redemptionIds"] = $"{redemption1:D}; {redemption2:D}",
                    ["status"] = "Fulfilled",
                });
            _ = redemptionTrace.Succeeded.Should().BeTrue();
            _ = redemptionTrace.FinalVariables["redemptionStatus"].Should().Be("FULFILLED");

            RecordedHelixRequest redemptionReq = server.RecordedRequests.Should()
                .ContainSingle(static r => r.Path == "/helix/channel_points/custom_rewards/redemptions").Subject;
            _ = redemptionReq.Query["id"].Should().Equal(redemption1.ToString("D"), redemption2.ToString("D"));

            ActionExecutionTrace deleteTrace = await ExecuteSingleBlockAsync(
                runner,
                "twitch.api.channel_points.delete_reward",
                new Dictionary<string, string> { ["rewardId"] = rewardId.ToString("D") });
            _ = deleteTrace.Succeeded.Should().BeTrue();

            IReadOnlyList<RecordedHelixRequest> rewardPatchRequests =
            [
                .. server.RecordedRequests.Where(static r => r.Method == "PATCH" && r.Path == "/helix/channel_points/custom_rewards"),
            ];
            _ = rewardPatchRequests.Should().HaveCount(3);
            _ = rewardPatchRequests[1].Body.Should().Contain("\"is_enabled\":false");
            _ = rewardPatchRequests[2].Body.Should().Contain("\"is_paused\":true");
        }
    }

    #endregion ChannelPoints

    #region Chat

    [Fact]
    [Trait("Member", "ExecuteAsync")]
    public async Task ChatActionsExecuteAnnounceShoutoutSettingsAndPinnedMessageFlow()
    {
        TwitchHelixMockServer server = await TwitchHelixMockServer
            .StartAsync(TestContext.Current.CancellationToken)
            .ConfigureAwait(true);

        await using (server.ConfigureAwait(true))
        {
            RegisterUserLookupHandler(server, "partnerstreamer", "67890");
            server.RegisterStatusCode("POST", "/helix/chat/announcements", StatusCodes.Status204NoContent);
            server.RegisterStatusCode("POST", "/helix/chat/shoutouts", StatusCodes.Status204NoContent);
            server.RegisterHandler("PATCH", "/helix/chat/settings", async context =>
            {
                context.Response.StatusCode = StatusCodes.Status200OK;
                context.Response.ContentType = "application/json";
                await context.Response.WriteAsync("""
                    {"data":[{"broadcaster_id":"12345","slow_mode":true,"slow_mode_wait_time":10}]}
                    """).ConfigureAwait(false);
            });
            server.RegisterStatusCode("PUT", "/helix/chat/pins", StatusCodes.Status204NoContent);
            server.RegisterStatusCode("PATCH", "/helix/chat/pins", StatusCodes.Status204NoContent);
            server.RegisterStatusCode("DELETE", "/helix/chat/pins", StatusCodes.Status204NoContent);

            using TwitchSession session = CreateFullScopeSession(server.HelixBaseUri);
            ActionFlowRunner runner = CreateRunner(session, out StubSessionProvider _);

            _ = (await ExecuteSingleBlockAsync(
                runner,
                "twitch.api.chat.announce",
                new Dictionary<string, string> { ["message"] = "Welcome!", ["color"] = "Blue" }))
                .Succeeded.Should().BeTrue();

            _ = (await ExecuteSingleBlockAsync(
                runner,
                "twitch.api.chat.send_shoutout",
                new Dictionary<string, string> { ["toBroadcaster"] = "@partnerstreamer" }))
                .Succeeded.Should().BeTrue();

            RecordedHelixRequest shoutoutReq = server.RecordedRequests.Should().ContainSingle(static r => r.Path == "/helix/chat/shoutouts").Subject;
            _ = shoutoutReq.Query["to_broadcaster_id"].Should().ContainSingle().Which.Should().Be("67890");
            _ = shoutoutReq.Query["moderator_id"].Should().ContainSingle().Which.Should().Be("12345");

            _ = (await ExecuteSingleBlockAsync(
                runner,
                "twitch.api.chat.update_settings",
                new Dictionary<string, string> { ["slowMode"] = "true", ["slowModeWaitTime"] = "10" }))
                .Succeeded.Should().BeTrue();

            ActionExecutionTrace pinTrace = await ExecuteSingleBlockAsync(
                runner,
                "twitch.api.chat.pin_message",
                new Dictionary<string, string> { ["messageId"] = "msg-101", ["durationSeconds"] = "120" });
            _ = pinTrace.Succeeded.Should().BeTrue();
            _ = pinTrace.FinalVariables["pinnedMessageId"].Should().Be("msg-101");

            ActionExecutionTrace updatePinTrace = await ExecuteSingleBlockAsync(
                runner,
                "twitch.api.chat.update_pinned_message",
                new Dictionary<string, string> { ["messageId"] = "msg-101", ["durationSeconds"] = "240" });
            _ = updatePinTrace.Succeeded.Should().BeTrue();
            _ = updatePinTrace.FinalVariables["pinnedMessageId"].Should().Be("msg-101");

            _ = (await ExecuteSingleBlockAsync(
                runner,
                "twitch.api.chat.unpin_message",
                new Dictionary<string, string> { ["messageId"] = "msg-101" }))
                .Succeeded.Should().BeTrue();

            _ = server.CountRequests("/helix/chat/pins").Should().Be(3);
        }
    }

    #endregion Chat

    #region Moderation

    [Fact]
    [Trait("Member", "ExecuteAsync")]
    public async Task ModerationActionsExecuteBanUnbanWarnDeleteShieldModeAndBlockedTerms()
    {
        TwitchHelixMockServer server = await TwitchHelixMockServer
            .StartAsync(TestContext.Current.CancellationToken)
            .ConfigureAwait(true);

        await using (server.ConfigureAwait(true))
        {
            RegisterUserLookupHandler(server, "troublemaker", "99001");
            server.RegisterHandler("POST", "/helix/moderation/bans", async context =>
            {
                context.Response.StatusCode = StatusCodes.Status200OK;
                context.Response.ContentType = "application/json";
                await context.Response.WriteAsync("""
                    {"data":[{"broadcaster_id":"12345","moderator_id":"12345","user_id":"99001"}]}
                    """).ConfigureAwait(false);
            });
            server.RegisterStatusCode("DELETE", "/helix/moderation/bans", StatusCodes.Status204NoContent);
            server.RegisterHandler("POST", "/helix/moderation/warnings", async context =>
            {
                context.Response.StatusCode = StatusCodes.Status200OK;
                context.Response.ContentType = "application/json";
                await context.Response.WriteAsync("""
                    {"data":[{"broadcaster_id":"12345","moderator_id":"12345","user_id":"99001","reason":"Follow rules"}]}
                    """).ConfigureAwait(false);
            });
            server.RegisterStatusCode("DELETE", "/helix/moderation/chat", StatusCodes.Status204NoContent);
            server.RegisterHandler("PUT", "/helix/moderation/shield_mode", async context =>
            {
                context.Response.StatusCode = StatusCodes.Status200OK;
                context.Response.ContentType = "application/json";
                await context.Response.WriteAsync("""
                    {"data":[{"moderator_id":"12345","is_active":true}]}
                    """).ConfigureAwait(false);
            });
            server.RegisterHandler("POST", "/helix/moderation/blocked_terms", async context =>
            {
                context.Response.StatusCode = StatusCodes.Status200OK;
                context.Response.ContentType = "application/json";
                await context.Response.WriteAsync("""
                    {"data":[{"broadcaster_id":"12345","moderator_id":"12345","id":"term-77","text":"badphrase"}]}
                    """).ConfigureAwait(false);
            });
            server.RegisterStatusCode("DELETE", "/helix/moderation/blocked_terms", StatusCodes.Status204NoContent);

            using TwitchSession session = CreateFullScopeSession(server.HelixBaseUri);
            ActionFlowRunner runner = CreateRunner(session, out StubSessionProvider _);

            _ = (await ExecuteSingleBlockAsync(
                runner,
                "twitch.api.moderation.ban_user",
                new Dictionary<string, string> { ["user"] = "troublemaker", ["durationSeconds"] = "600", ["reason"] = "Spamming" }))
                .Succeeded.Should().BeTrue();

            _ = (await ExecuteSingleBlockAsync(
                runner,
                "twitch.api.moderation.ban_user",
                new Dictionary<string, string> { ["user"] = "99001" }))
                .Succeeded.Should().BeTrue();

            IReadOnlyList<RecordedHelixRequest> banRequests =
            [
                .. server.RecordedRequests.Where(static r => r.Method == "POST" && r.Path == "/helix/moderation/bans"),
            ];
            _ = banRequests.Should().HaveCount(2);
            _ = banRequests[0].Body.Should().Contain("\"duration\":600").And.Contain("\"user_id\":\"99001\"");
            _ = banRequests[1].Body.Should().Contain("\"duration\":null").And.Contain("\"user_id\":\"99001\"");

            _ = (await ExecuteSingleBlockAsync(
                runner,
                "twitch.api.moderation.unban_user",
                new Dictionary<string, string> { ["user"] = "99001" }))
                .Succeeded.Should().BeTrue();

            _ = (await ExecuteSingleBlockAsync(
                runner,
                "twitch.api.moderation.warn_user",
                new Dictionary<string, string> { ["user"] = "99001", ["reason"] = "Follow rules" }))
                .Succeeded.Should().BeTrue();

            ActionExecutionTrace tooLongWarn = await ExecuteSingleBlockAsync(
                runner,
                "twitch.api.moderation.warn_user",
                new Dictionary<string, string> { ["user"] = "99001", ["reason"] = new string('x', 501) });
            _ = tooLongWarn.Succeeded.Should().BeFalse();

            _ = (await ExecuteSingleBlockAsync(
                runner,
                "twitch.api.moderation.delete_messages",
                new Dictionary<string, string> { ["messageId"] = "chat-msg-5" }))
                .Succeeded.Should().BeTrue();

            _ = (await ExecuteSingleBlockAsync(
                runner,
                "twitch.api.moderation.delete_messages",
                new Dictionary<string, string>()))
                .Succeeded.Should().BeTrue();

            _ = (await ExecuteSingleBlockAsync(
                runner,
                "twitch.api.moderation.update_shield_mode",
                new Dictionary<string, string> { ["isActive"] = "true" }))
                .Succeeded.Should().BeTrue();

            ActionExecutionTrace addTermTrace = await ExecuteSingleBlockAsync(
                runner,
                "twitch.api.moderation.add_blocked_term",
                new Dictionary<string, string> { ["text"] = "badphrase" });
            _ = addTermTrace.Succeeded.Should().BeTrue();
            _ = addTermTrace.FinalVariables["blockedTermId"].Should().Be("term-77");

            _ = (await ExecuteSingleBlockAsync(
                runner,
                "twitch.api.moderation.remove_blocked_term",
                new Dictionary<string, string> { ["termId"] = "term-77" }))
                .Succeeded.Should().BeTrue();
        }
    }

    #endregion Moderation

    #region PollsAndPredictions

    [Fact]
    [Trait("Member", "ExecuteAsync")]
    public async Task PollsAndPredictionsActionsCreateEndAndValidateResolvedWinningOutcome()
    {
        TwitchHelixMockServer server = await TwitchHelixMockServer
            .StartAsync(TestContext.Current.CancellationToken)
            .ConfigureAwait(true);

        await using (server.ConfigureAwait(true))
        {
            Guid predictionId = Guid.Parse("11111111-1111-1111-1111-111111111111");
            Guid outcomeId = Guid.Parse("22222222-2222-2222-2222-222222222222");

            server.RegisterHandler("POST", "/helix/polls", async context =>
            {
                context.Response.StatusCode = StatusCodes.Status200OK;
                context.Response.ContentType = "application/json";
                await context.Response.WriteAsync("""
                    {"data":[{"id":"poll-123","title":"Next Game?"}]}
                    """).ConfigureAwait(false);
            });
            server.RegisterHandler("PATCH", "/helix/polls", async context =>
            {
                context.Response.StatusCode = StatusCodes.Status200OK;
                context.Response.ContentType = "application/json";
                await context.Response.WriteAsync("""
                    {"data":[{"id":"poll-123","status":"TERMINATED"}]}
                    """).ConfigureAwait(false);
            });
            server.RegisterHandler("POST", "/helix/predictions", async context =>
            {
                context.Response.StatusCode = StatusCodes.Status200OK;
                context.Response.ContentType = "application/json";
                await context.Response.WriteAsync($$"""
                    {"data":[{"id":"{{predictionId:D}}","title":"Win next match?"}]}
                    """).ConfigureAwait(false);
            });
            server.RegisterHandler("PATCH", "/helix/predictions", async context =>
            {
                context.Response.StatusCode = StatusCodes.Status200OK;
                context.Response.ContentType = "application/json";
                await context.Response.WriteAsync($$"""
                    {"data":[{"id":"{{predictionId:D}}","status":"RESOLVED","winning_outcome_id":"{{outcomeId:D}}"}]}
                    """).ConfigureAwait(false);
            });

            using TwitchSession session = CreateFullScopeSession(server.HelixBaseUri);
            ActionFlowRunner runner = CreateRunner(session, out StubSessionProvider _);

            ActionExecutionTrace createPoll = await ExecuteSingleBlockAsync(
                runner,
                "twitch.api.polls.create",
                new Dictionary<string, string>
                {
                    ["title"] = "Next Game?",
                    ["choices"] = "Option A\nOption B",
                    ["duration"] = "60",
                    ["channelPointsVotingEnabled"] = "true",
                    ["channelPointsPerVote"] = "100",
                });
            _ = createPoll.Succeeded.Should().BeTrue();
            _ = createPoll.FinalVariables["pollId"].Should().Be("poll-123");

            ActionExecutionTrace endPoll = await ExecuteSingleBlockAsync(
                runner,
                "twitch.api.polls.end",
                new Dictionary<string, string> { ["pollId"] = "poll-123", ["status"] = "TERMINATED" });
            _ = endPoll.Succeeded.Should().BeTrue();
            _ = endPoll.FinalVariables["pollId"].Should().Be("poll-123");

            ActionExecutionTrace createPrediction = await ExecuteSingleBlockAsync(
                runner,
                "twitch.api.predictions.create",
                new Dictionary<string, string>
                {
                    ["title"] = "Win next match?",
                    ["outcomes"] = "Yes, No",
                    ["predictionWindowSeconds"] = "120",
                });
            _ = createPrediction.Succeeded.Should().BeTrue();
            _ = createPrediction.FinalVariables["predictionId"].Should().Be(predictionId.ToString("D"));

            ActionExecutionTrace missingOutcome = await ExecuteSingleBlockAsync(
                runner,
                "twitch.api.predictions.end",
                new Dictionary<string, string>
                {
                    ["predictionId"] = predictionId.ToString("D"),
                    ["status"] = "RESOLVED",
                });
            _ = missingOutcome.Succeeded.Should().BeFalse();

            ActionExecutionTrace endPrediction = await ExecuteSingleBlockAsync(
                runner,
                "twitch.api.predictions.end",
                new Dictionary<string, string>
                {
                    ["predictionId"] = predictionId.ToString("D"),
                    ["status"] = "RESOLVED",
                    ["winningOutcomeId"] = outcomeId.ToString("D"),
                });
            _ = endPrediction.Succeeded.Should().BeTrue();
            _ = endPrediction.FinalVariables["predictionId"].Should().Be(predictionId.ToString("D"));
        }
    }

    #endregion PollsAndPredictions

    #region AdsAndRaids

    [Fact]
    [Trait("Member", "ExecuteAsync")]
    public async Task AdsAndRaidsActionsExecuteCommercialSnoozeAndRaidLifecycle()
    {
        TwitchHelixMockServer server = await TwitchHelixMockServer
            .StartAsync(TestContext.Current.CancellationToken)
            .ConfigureAwait(true);

        await using (server.ConfigureAwait(true))
        {
            RegisterUserLookupHandler(server, "raidtarget", "55555");
            server.RegisterHandler("POST", "/helix/channels/commercial", async context =>
            {
                context.Response.StatusCode = StatusCodes.Status200OK;
                context.Response.ContentType = "application/json";
                await context.Response.WriteAsync("""
                    {"data":[{"length":60,"retry_after":480,"message":""}]}
                    """).ConfigureAwait(false);
            });
            server.RegisterHandler("POST", "/helix/channels/ads/schedule/snooze", async context =>
            {
                context.Response.StatusCode = StatusCodes.Status200OK;
                context.Response.ContentType = "application/json";
                await context.Response.WriteAsync("""
                    {"data":[{"snooze_count":2,"snooze_refresh_at":"2026-01-01T01:00:00Z","next_ad_at":"2026-01-01T00:35:00Z"}]}
                    """).ConfigureAwait(false);
            });
            server.RegisterHandler("POST", "/helix/raids", async context =>
            {
                context.Response.StatusCode = StatusCodes.Status200OK;
                context.Response.ContentType = "application/json";
                await context.Response.WriteAsync("""
                    {"data":[{"created_at":"2026-01-01T00:00:00Z","is_mature":false}]}
                    """).ConfigureAwait(false);
            });
            server.RegisterStatusCode("DELETE", "/helix/raids", StatusCodes.Status204NoContent);

            using TwitchSession session = CreateFullScopeSession(server.HelixBaseUri);
            ActionFlowRunner runner = CreateRunner(session, out StubSessionProvider _);

            ActionExecutionTrace commercial = await ExecuteSingleBlockAsync(
                runner,
                "twitch.api.ads.start_commercial",
                new Dictionary<string, string> { ["length"] = "60" });
            _ = commercial.Succeeded.Should().BeTrue();
            _ = commercial.FinalVariables["retryAfterSeconds"].Should().Be("480");

            ActionExecutionTrace snooze = await ExecuteSingleBlockAsync(
                runner,
                "twitch.api.ads.snooze_next",
                new Dictionary<string, string>());
            _ = snooze.Succeeded.Should().BeTrue();
            _ = snooze.FinalVariables["nextAdAt"].Should().Be("2026-01-01T00:35:00.0000000Z");

            ActionExecutionTrace startRaid = await ExecuteSingleBlockAsync(
                runner,
                "twitch.api.raids.start",
                new Dictionary<string, string> { ["toBroadcaster"] = "raidtarget" });
            _ = startRaid.Succeeded.Should().BeTrue();

            RecordedHelixRequest raidReq = server.RecordedRequests.Should().ContainSingle(static r => r.Method == "POST" && r.Path == "/helix/raids").Subject;
            _ = raidReq.Query["to_broadcaster_id"].Should().ContainSingle().Which.Should().Be("55555");

            ActionExecutionTrace cancelRaid = await ExecuteSingleBlockAsync(
                runner,
                "twitch.api.raids.cancel",
                new Dictionary<string, string>());
            _ = cancelRaid.Succeeded.Should().BeTrue();
        }
    }

    #endregion AdsAndRaids

    #region PrivilegedAndGuestStar

    [Fact]
    [Trait("Member", "ExecuteAsync")]
    public async Task PrivilegedVipModeratorScheduleGuestStarAndWhisperActionsExecuteAgainstHelix()
    {
        TwitchHelixMockServer server = await TwitchHelixMockServer
            .StartAsync(TestContext.Current.CancellationToken)
            .ConfigureAwait(true);

        await using (server.ConfigureAwait(true))
        {
            RegisterUserLookupHandler(server, "guestuser", "88888");
            server.RegisterStatusCode("POST", "/helix/channels/vips", StatusCodes.Status204NoContent);
            server.RegisterStatusCode("DELETE", "/helix/channels/vips", StatusCodes.Status204NoContent);
            server.RegisterStatusCode("POST", "/helix/moderation/moderators", StatusCodes.Status204NoContent);
            server.RegisterStatusCode("DELETE", "/helix/moderation/moderators", StatusCodes.Status204NoContent);

            server.RegisterHandler("POST", "/helix/schedule/segment", async context =>
            {
                context.Response.StatusCode = StatusCodes.Status200OK;
                context.Response.ContentType = "application/json";
                await context.Response.WriteAsync("""
                    {"data":{"segments":[{"id":"seg-10","title":"Co-op Stream"}]}}
                    """).ConfigureAwait(false);
            });
            server.RegisterHandler("PATCH", "/helix/schedule/segment", async context =>
            {
                context.Response.StatusCode = StatusCodes.Status200OK;
                context.Response.ContentType = "application/json";
                await context.Response.WriteAsync("""
                    {"data":{"segments":[{"id":"seg-10","title":"Updated Stream"}]}}
                    """).ConfigureAwait(false);
            });
            server.RegisterStatusCode("DELETE", "/helix/schedule/segment", StatusCodes.Status204NoContent);

            server.RegisterStatusCode("PATCH", "/helix/guest_star/channel_settings", StatusCodes.Status204NoContent);
            server.RegisterHandler("POST", "/helix/guest_star/session", async context =>
            {
                context.Response.StatusCode = StatusCodes.Status200OK;
                context.Response.ContentType = "application/json";
                await context.Response.WriteAsync("""
                    {"data":[{"id":"gs-sess-1","guests":[]}]}
                    """).ConfigureAwait(false);
            });
            server.RegisterHandler("DELETE", "/helix/guest_star/session", async context =>
            {
                context.Response.StatusCode = StatusCodes.Status200OK;
                context.Response.ContentType = "application/json";
                await context.Response.WriteAsync("""
                    {"data":[{"id":"gs-sess-1","guests":[]}]}
                    """).ConfigureAwait(false);
            });
            server.RegisterStatusCode("POST", "/helix/guest_star/invites", StatusCodes.Status204NoContent);
            server.RegisterStatusCode("DELETE", "/helix/guest_star/invites", StatusCodes.Status204NoContent);
            server.RegisterStatusCode("POST", "/helix/guest_star/slot", StatusCodes.Status204NoContent);
            server.RegisterStatusCode("PATCH", "/helix/guest_star/slot", StatusCodes.Status204NoContent);
            server.RegisterStatusCode("DELETE", "/helix/guest_star/slot", StatusCodes.Status204NoContent);
            server.RegisterStatusCode("PATCH", "/helix/guest_star/slot_settings", StatusCodes.Status204NoContent);
            server.RegisterStatusCode("POST", "/helix/whispers", StatusCodes.Status204NoContent);

            using TwitchSession session = CreateFullScopeSession(server.HelixBaseUri);
            ActionFlowRunner runner = CreateRunner(session, out StubSessionProvider _);

            _ = (await ExecuteSingleBlockAsync(runner, "twitch.api.channels.add_vip", new Dictionary<string, string> { ["user"] = "guestuser" })).Succeeded.Should().BeTrue();
            _ = (await ExecuteSingleBlockAsync(runner, "twitch.api.channels.remove_vip", new Dictionary<string, string> { ["user"] = "88888" })).Succeeded.Should().BeTrue();
            _ = (await ExecuteSingleBlockAsync(runner, "twitch.api.moderation.add_moderator", new Dictionary<string, string> { ["user"] = "guestuser" })).Succeeded.Should().BeTrue();
            _ = (await ExecuteSingleBlockAsync(runner, "twitch.api.moderation.remove_moderator", new Dictionary<string, string> { ["user"] = "88888" })).Succeeded.Should().BeTrue();

            ActionExecutionTrace createSeg = await ExecuteSingleBlockAsync(
                runner,
                "twitch.api.schedule.create_segment",
                new Dictionary<string, string>
                {
                    ["startTime"] = "2026-12-10T18:00:00Z",
                    ["timezone"] = "America/New_York",
                    ["duration"] = "120",
                    ["isRecurring"] = "false",
                    ["title"] = "Co-op Stream",
                });
            _ = createSeg.Succeeded.Should().BeTrue();
            _ = createSeg.FinalVariables["segmentId"].Should().Be("seg-10");

            ActionExecutionTrace updateSeg = await ExecuteSingleBlockAsync(
                runner,
                "twitch.api.schedule.update_segment",
                new Dictionary<string, string> { ["segmentId"] = "seg-10", ["title"] = "Updated Stream" });
            _ = updateSeg.Succeeded.Should().BeTrue();
            _ = updateSeg.FinalVariables["segmentId"].Should().Be("seg-10");

            _ = (await ExecuteSingleBlockAsync(runner, "twitch.api.schedule.delete_segment", new Dictionary<string, string> { ["segmentId"] = "seg-10" })).Succeeded.Should().BeTrue();

            _ = (await ExecuteSingleBlockAsync(
                runner,
                "twitch.api.guest_star.update_settings",
                new Dictionary<string, string> { ["slotCount"] = "4", ["groupLayout"] = "Screenshare" })).Succeeded.Should().BeTrue();

            ActionExecutionTrace gsCreate = await ExecuteSingleBlockAsync(runner, "twitch.api.guest_star.create_session", new Dictionary<string, string>());
            _ = gsCreate.Succeeded.Should().BeTrue();
            _ = gsCreate.FinalVariables["sessionId"].Should().Be("gs-sess-1");

            _ = (await ExecuteSingleBlockAsync(runner, "twitch.api.guest_star.send_invite", new Dictionary<string, string> { ["sessionId"] = "gs-sess-1", ["guest"] = "guestuser" })).Succeeded.Should().BeTrue();
            _ = (await ExecuteSingleBlockAsync(runner, "twitch.api.guest_star.assign_slot", new Dictionary<string, string> { ["sessionId"] = "gs-sess-1", ["guest"] = "88888", ["slotId"] = "1" })).Succeeded.Should().BeTrue();
            _ = (await ExecuteSingleBlockAsync(runner, "twitch.api.guest_star.update_slot_settings", new Dictionary<string, string> { ["sessionId"] = "gs-sess-1", ["slotId"] = "1", ["isAudioEnabled"] = "true", ["volume"] = "80" })).Succeeded.Should().BeTrue();
            _ = (await ExecuteSingleBlockAsync(runner, "twitch.api.guest_star.update_slot", new Dictionary<string, string> { ["sessionId"] = "gs-sess-1", ["sourceSlotId"] = "1", ["destinationSlotId"] = "2" })).Succeeded.Should().BeTrue();
            _ = (await ExecuteSingleBlockAsync(runner, "twitch.api.guest_star.delete_slot", new Dictionary<string, string> { ["sessionId"] = "gs-sess-1", ["guest"] = "88888", ["slotId"] = "2", ["shouldReinviteGuest"] = "false" })).Succeeded.Should().BeTrue();
            _ = (await ExecuteSingleBlockAsync(runner, "twitch.api.guest_star.delete_invite", new Dictionary<string, string> { ["sessionId"] = "gs-sess-1", ["guest"] = "88888" })).Succeeded.Should().BeTrue();
            _ = (await ExecuteSingleBlockAsync(runner, "twitch.api.guest_star.end_session", new Dictionary<string, string> { ["sessionId"] = "gs-sess-1" })).Succeeded.Should().BeTrue();

            _ = (await ExecuteSingleBlockAsync(
                runner,
                "twitch.api.whispers.send",
                new Dictionary<string, string> { ["toUser"] = "guestuser", ["message"] = "Hello!" })).Succeeded.Should().BeTrue();

            _ = server.CountRequests("/helix/whispers").Should().Be(1);
            _ = server.CountRequests("/helix/guest_star/slot").Should().Be(3);
        }
    }

    #endregion PrivilegedAndGuestStar

    #region ValidationAndLeaseDisposal

    [Fact]
    [Trait("Member", "ExecuteAsync")]
    public async Task ValidationErrorDisposesLeaseAndDoesNotLeakOAuthToken()
    {
        TwitchHelixMockServer server = await TwitchHelixMockServer
            .StartAsync(TestContext.Current.CancellationToken)
            .ConfigureAwait(true);

        await using (server.ConfigureAwait(true))
        {
            using TwitchSession session = CreateFullScopeSession(server.HelixBaseUri);
            using StubSessionProvider provider = new(session, ownsSession: true);
            ActionFlowRunner runner = CreateRunner(provider);

            ActionExecutionTrace trace = await ExecuteSingleBlockAsync(
                runner,
                "twitch.api.channels.modify",
                new Dictionary<string, string>());

            _ = trace.Succeeded.Should().BeFalse();
            _ = trace.FailureReason.Should().NotBeNullOrWhiteSpace();
            _ = trace.FailureReason.Should().NotContain(_testOAuthSecret);
            _ = IsLeaseDisposed(provider.Lease).Should().BeTrue();
        }
    }

    [Fact]
    [Trait("Member", "ExecuteAsync")]
    public async Task HelixErrorDisposesLeaseAndDoesNotLeakOAuthToken()
    {
        TwitchHelixMockServer server = await TwitchHelixMockServer
            .StartAsync(TestContext.Current.CancellationToken)
            .ConfigureAwait(true);

        await using (server.ConfigureAwait(true))
        {
            server.RegisterHandler("POST", "/helix/whispers", async context =>
            {
                context.Response.StatusCode = StatusCodes.Status403Forbidden;
                context.Response.ContentType = "application/json";
                await context.Response.WriteAsync("""
                    {"error":"Forbidden","status":403,"message":"Verified phone required"}
                    """).ConfigureAwait(false);
            });

            using TwitchSession session = CreateFullScopeSession(server.HelixBaseUri);
            using StubSessionProvider provider = new(session, ownsSession: true);
            ActionFlowRunner runner = CreateRunner(provider);

            ActionExecutionTrace trace = await ExecuteSingleBlockAsync(
                runner,
                "twitch.api.whispers.send",
                new Dictionary<string, string> { ["toUser"] = "88888", ["message"] = "Test" });

            _ = trace.Succeeded.Should().BeFalse();
            _ = trace.FailureReason.Should().Contain("403");
            _ = trace.FailureReason.Should().NotContain(_testOAuthSecret);
            _ = IsLeaseDisposed(provider.Lease).Should().BeTrue();
        }
    }

    [Fact]
    [Trait("Member", "ExecuteAsync")]
    public async Task UnknownLoginLookupThrowsWithoutLeakingTokenAndDisposesLease()
    {
        TwitchHelixMockServer server = await TwitchHelixMockServer
            .StartAsync(TestContext.Current.CancellationToken)
            .ConfigureAwait(true);

        await using (server.ConfigureAwait(true))
        {
            server.RegisterHandler("GET", "/helix/users", async context =>
            {
                context.Response.StatusCode = StatusCodes.Status200OK;
                context.Response.ContentType = "application/json";
                await context.Response.WriteAsync("""{"data":[]}""").ConfigureAwait(false);
            });

            using TwitchSession session = CreateFullScopeSession(server.HelixBaseUri);
            using StubSessionProvider provider = new(session, ownsSession: true);
            ActionFlowRunner runner = CreateRunner(provider);

            ActionExecutionTrace trace = await ExecuteSingleBlockAsync(
                runner,
                "twitch.api.channels.add_vip",
                new Dictionary<string, string> { ["user"] = "nonexistentuser" });

            _ = trace.Succeeded.Should().BeFalse();
            _ = trace.FailureReason.Should().Contain("nonexistentuser");
            _ = trace.FailureReason.Should().NotContain(_testOAuthSecret);
            _ = IsLeaseDisposed(provider.Lease).Should().BeTrue();
        }
    }

    #endregion ValidationAndLeaseDisposal

    #region Private Helpers

    /// <summary>
    /// Creates a user-scoped <see cref="TwitchSession"/> targeting <paramref name="helixBaseUri"/> with all mutation scopes.
    /// </summary>
    /// <param name="helixBaseUri">The mock Helix server base URI.</param>
    /// <returns>The configured <see cref="TwitchSession"/>.</returns>
    private static TwitchSession CreateFullScopeSession(Uri helixBaseUri) =>
        new()
        {
            CustomBaseUri = helixBaseUri,
            CustomClientId = "twitch-client",
            Token = new TwitchToken
            {
                OAuth = _testOAuthSecret,
                Type = TwitchToken.TokenType.User,
                Scopes =
                [
                    Scope.ClipsEdit,
                    Scope.ChannelManageBroadcast,
                    Scope.ChannelManageRedemptions,
                    Scope.ChannelManagePolls,
                    Scope.ChannelManagePredictions,
                    Scope.ChannelEditCommercial,
                    Scope.ChannelManageAds,
                    Scope.ChannelManageRaids,
                    Scope.ChannelManageVips,
                    Scope.ChannelManageModerators,
                    Scope.ChannelManageSchedule,
                    Scope.ChannelManageGuestStar,
                    Scope.ModeratorManageAnnouncements,
                    Scope.ModeratorManageShoutouts,
                    Scope.ModeratorManageChatSettings,
                    Scope.ModeratorManageChatMessages,
                    Scope.ModeratorManageBannedUsers,
                    Scope.ModeratorManageWarnings,
                    Scope.ModeratorManageShieldMode,
                    Scope.ModeratorManageBlockedTerms,
                    Scope.UserManageWhispers,
                ],
            },
        };

    /// <summary>
    /// Creates an <see cref="ActionFlowRunner"/> wired with the default Twitch Action Block catalog and stub session provider.
    /// </summary>
    /// <param name="session">The test <see cref="TwitchSession"/>.</param>
    /// <param name="provider">Receives the created <see cref="StubSessionProvider"/>.</param>
    /// <param name="ownsSession">Whether the lease owns and disposes <paramref name="session"/>.</param>
    /// <returns>The configured <see cref="ActionFlowRunner"/>.</returns>
    private static ActionFlowRunner CreateRunner(
        TwitchSession session,
        out StubSessionProvider provider,
        bool ownsSession = false)
    {
        provider = new StubSessionProvider(session, ownsSession);
        return CreateRunner(provider);
    }

    /// <summary>
    /// Creates an <see cref="ActionFlowRunner"/> wired with the default Twitch Action Block catalog and <paramref name="provider"/>.
    /// </summary>
    /// <param name="provider">The session provider instance.</param>
    /// <returns>The configured <see cref="ActionFlowRunner"/>.</returns>
    private static ActionFlowRunner CreateRunner(ITwitchWorkspaceSessionProvider provider)
    {
        ServiceCollection services = new();
        _ = services.AddSingleton(provider);
        ServiceProvider sp = services.BuildServiceProvider();

        ActionBlockCatalog catalog = new(TwitchActionBlockCatalogFactory.CreateDefaultActions(), []);
        return new ActionFlowRunner(
            catalog,
            new TagRegistry(CoreTagRegistryFactory.CreateDefaultHandlers()),
            new RuntimeExecutionTracker(),
            actionBlockStore: new EmptyActionBlockStore(),
            scopeFactory: null,
            serviceProvider: sp);
    }

    /// <summary>
    /// Executes a single-block Action Block task via <paramref name="runner"/>.
    /// </summary>
    /// <param name="runner">The action flow runner.</param>
    /// <param name="actionId">The target action identifier.</param>
    /// <param name="parameters">The block parameters.</param>
    /// <param name="outputVariableName">Optional output variable override.</param>
    /// <returns>The resulting <see cref="ActionExecutionTrace"/>.</returns>
    private static async Task<ActionExecutionTrace> ExecuteSingleBlockAsync(
        ActionFlowRunner runner,
        string actionId,
        IReadOnlyDictionary<string, string> parameters,
        string? outputVariableName = null)
    {
        Guid wsId = Guid.CreateVersion7();
        WorkspaceActionBlockTask task = new()
        {
            Id = Guid.CreateVersion7(),
            WorkspaceId = wsId,
            Name = actionId,
            Blocks =
            [
                new PlatformActionBlock(
                    actionId,
                    parameters,
                    OutputVariableName: outputVariableName),
            ],
        };

        return await runner.ExecuteAsync(
            new ActionExecutionRequest
            {
                WorkspaceId = wsId,
                TaskOverride = task,
                DryRun = true,
            },
            TestContext.Current.CancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Registers a <c>GET /helix/users</c> mock handler returning <paramref name="userId"/> when queried for <paramref name="login"/>.
    /// </summary>
    /// <param name="server">The mock Helix server.</param>
    /// <param name="login">The expected user login.</param>
    /// <param name="userId">The returned user ID.</param>
    private static void RegisterUserLookupHandler(TwitchHelixMockServer server, string login, string userId) =>
        server.RegisterHandler("GET", "/helix/users", async context =>
        {
            string requestedLogin = context.Request.Query["login"].FirstOrDefault() ?? string.Empty;
            context.Response.StatusCode = StatusCodes.Status200OK;
            context.Response.ContentType = "application/json";

            if (string.Equals(requestedLogin, login, StringComparison.OrdinalIgnoreCase))
            {
                await context.Response.WriteAsync($$"""
                    {"data":[{"id":"{{userId}}","login":"{{login}}","display_name":"{{login}}"}]}
                    """).ConfigureAwait(false);
                return;
            }

            await context.Response.WriteAsync("""{"data":[]}""").ConfigureAwait(false);
        });

    /// <summary>
    /// Inspects whether a <see cref="TwitchWorkspaceSessionLease"/> has been disposed.
    /// </summary>
    /// <param name="lease">The lease instance.</param>
    /// <returns><see langword="true"/> if disposed; otherwise, <see langword="false"/>.</returns>
    private static bool IsLeaseDisposed(TwitchWorkspaceSessionLease lease)
    {
        FieldInfo? field = typeof(TwitchWorkspaceSessionLease).GetField("_disposed", BindingFlags.Instance | BindingFlags.NonPublic);
        return field is not null && (bool)(field.GetValue(lease) ?? false);
    }

    #endregion Private Helpers

    #region Test Stubs

    /// <summary>
    /// Stub <see cref="ITwitchWorkspaceSessionProvider"/> returning a deterministic lease.
    /// </summary>
    private sealed class StubSessionProvider(TwitchSession session, bool ownsSession = false) : ITwitchWorkspaceSessionProvider, IDisposable
    {
        /// <summary>
        /// Gets the underlying lease returned by this provider.
        /// </summary>
        public TwitchWorkspaceSessionLease Lease { get; } = new(session, "12345", "broadcaster", ownsSession);

        /// <inheritdoc/>
        public ValueTask<TwitchWorkspaceSessionLease?> GetSessionAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<TwitchWorkspaceSessionLease?>(this.Lease);

        /// <inheritdoc/>
        public void Dispose() => this.Lease.Dispose();
    }

    /// <summary>
    /// Empty <see cref="IActionBlockStore"/> stub for unit test execution.
    /// </summary>
    private sealed class EmptyActionBlockStore : Core.Actions.IActionBlockStore
    {
        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<WorkspaceActionBlockTask>> GetTasksAsync(Guid workspaceId, CancellationToken cancellationToken = default) => ValueTask.FromResult<IReadOnlyList<WorkspaceActionBlockTask>>([]);

        /// <inheritdoc/>
        public ValueTask<WorkspaceActionBlockTask?> GetTaskByIdAsync(Guid workspaceId, Guid taskId, CancellationToken cancellationToken = default) => ValueTask.FromResult<WorkspaceActionBlockTask?>(null);

        /// <inheritdoc/>
        public ValueTask<WorkspaceActionBlockTask?> GetTaskByNameAsync(Guid workspaceId, string name, CancellationToken cancellationToken = default) => ValueTask.FromResult<WorkspaceActionBlockTask?>(null);

        /// <inheritdoc/>
        public ValueTask<WorkspaceActionBlockTask> UpsertTaskAsync(WorkspaceActionBlockTask task, CancellationToken cancellationToken = default) => ValueTask.FromResult(task);

        /// <inheritdoc/>
        public ValueTask<bool> DeleteTaskAsync(Guid workspaceId, Guid taskId, CancellationToken cancellationToken = default) => ValueTask.FromResult(false);

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<WorkspaceActionBlockProfile>> GetProfilesAsync(Guid workspaceId, CancellationToken cancellationToken = default) => ValueTask.FromResult<IReadOnlyList<WorkspaceActionBlockProfile>>([]);

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<WorkspaceActionBlockProfile>> GetAllProfilesAsync(CancellationToken cancellationToken = default) => ValueTask.FromResult<IReadOnlyList<WorkspaceActionBlockProfile>>([]);

        /// <inheritdoc/>
        public ValueTask<WorkspaceActionBlockProfile?> GetProfileByIdAsync(Guid workspaceId, Guid profileId, CancellationToken cancellationToken = default) => ValueTask.FromResult<WorkspaceActionBlockProfile?>(null);

        /// <inheritdoc/>
        public ValueTask<WorkspaceActionBlockProfile?> GetProfileByNameAsync(Guid workspaceId, string name, CancellationToken cancellationToken = default) => ValueTask.FromResult<WorkspaceActionBlockProfile?>(null);

        /// <inheritdoc/>
        public ValueTask<WorkspaceActionBlockProfile> UpsertProfileAsync(WorkspaceActionBlockProfile profile, CancellationToken cancellationToken = default) => ValueTask.FromResult(profile);

        /// <inheritdoc/>
        public ValueTask<bool> SetProfileEnabledAsync(Guid workspaceId, Guid profileId, bool isEnabled, CancellationToken cancellationToken = default) => ValueTask.FromResult(false);

        /// <inheritdoc/>
        public ValueTask<bool> DeleteProfileAsync(Guid workspaceId, Guid profileId, CancellationToken cancellationToken = default) => ValueTask.FromResult(false);
    }

    #endregion Test Stubs
}
