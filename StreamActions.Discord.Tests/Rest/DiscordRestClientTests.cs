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

using Microsoft.Extensions.Time.Testing;
using StreamActions.Discord.Exceptions;
using StreamActions.Discord.Tests.Infrastructure;
using System.Net;
using System.Text.Json;

namespace StreamActions.Discord.Tests.Rest;

/// <summary>
/// Offline integration tests for <see cref="DiscordRestClient"/> backed by <see cref="DiscordKestrelServerFixture"/>.
/// </summary>
public sealed class DiscordRestClientTests : IClassFixture<DiscordKestrelServerFixture>
{
    #region Private Fields

    /// <summary>
    /// Shared ephemeral Kestrel server fixture.
    /// </summary>
    private readonly DiscordKestrelServerFixture _server;

    /// <summary>
    /// Sample guild snowflake ID.
    /// </summary>
    private const string GuildId = "100000000000000001";

    /// <summary>
    /// Sample channel snowflake ID.
    /// </summary>
    private const string ChannelId = "200000000000000002";

    /// <summary>
    /// Sample message snowflake ID.
    /// </summary>
    private const string MessageId = "300000000000000003";

    /// <summary>
    /// Sample user snowflake ID.
    /// </summary>
    private const string UserId = "400000000000000004";

    /// <summary>
    /// Sample role snowflake ID.
    /// </summary>
    private const string RoleId = "500000000000000005";

    /// <summary>
    /// Sample webhook snowflake ID.
    /// </summary>
    private const string WebhookId = "600000000000000006";

    #endregion Private Fields

    #region Public Constructors

    /// <summary>
    /// Initializes a new instance of the <see cref="DiscordRestClientTests"/> class.
    /// </summary>
    /// <param name="server">The Kestrel loopback server fixture.</param>
    public DiscordRestClientTests(DiscordKestrelServerFixture server)
    {
        this._server = server;
        this._server.Reset();
    }

    #endregion Public Constructors

    #region Messages

    [Fact]
    [Trait("Member", "SendMessageAsync")]
    public async Task MessageEndpoints_SendGetEditDeleteBulkDeletePinAndReactions_WorkEndToEnd()
    {
        this._server.MapJson("POST", $"/api/v10/channels/{ChannelId}/messages", 200, new
        {
            id = MessageId,
            channel_id = ChannelId,
            content = "Hello Discord",
            author = new { id = UserId, username = "bot" }
        });
        this._server.MapJson("GET", $"/api/v10/channels/{ChannelId}/messages/{MessageId}", 200, new
        {
            id = MessageId,
            channel_id = ChannelId,
            content = "Hello Discord"
        });
        this._server.MapJson("PATCH", $"/api/v10/channels/{ChannelId}/messages/{MessageId}", 200, new
        {
            id = MessageId,
            channel_id = ChannelId,
            content = "Edited Discord"
        });
        this._server.MapJson("DELETE", $"/api/v10/channels/{ChannelId}/messages/{MessageId}", 204);
        this._server.MapJson("POST", $"/api/v10/channels/{ChannelId}/messages/bulk-delete", 204);
        this._server.MapJson("PUT", $"/api/v10/channels/{ChannelId}/pins/{MessageId}", 204);
        this._server.MapJson("DELETE", $"/api/v10/channels/{ChannelId}/pins/{MessageId}", 204);
        this._server.MapJson("PUT", $"/api/v10/channels/{ChannelId}/messages/{MessageId}/reactions/👍/@me", 204);
        this._server.MapJson("DELETE", $"/api/v10/channels/{ChannelId}/messages/{MessageId}/reactions/👍/@me", 204);
        this._server.MapJson("DELETE", $"/api/v10/channels/{ChannelId}/messages/{MessageId}/reactions/👍/{UserId}", 204);

        using DiscordRestClient client = this._server.CreateRestClient("my-bot-token");

        DiscordMessage sent = await client.SendMessageAsync(ChannelId, new DiscordCreateMessageRequest
        {
            Content = "Hello Discord",
            Embeds = [new DiscordEmbed { Title = "Notice", Description = "Body" }]
        });
        sent.Id.Should().Be(MessageId);
        this._server.LastRequest!.Headers["Authorization"].Should().Be("Bot my-bot-token");

        DiscordMessage fetched = await client.GetMessageAsync(ChannelId, MessageId);
        fetched.Content.Should().Be("Hello Discord");

        DiscordMessage edited = await client.EditMessageAsync(ChannelId, MessageId, new DiscordEditMessageRequest { Content = "Edited Discord" });
        edited.Content.Should().Be("Edited Discord");

        await client.PinMessageAsync(ChannelId, MessageId, auditLogReason: "Pin rule reminder");
        this._server.LastRequest!.Headers[DiscordApiConstants.AuditLogReasonHeader].Should().Be("Pin%20rule%20reminder");

        await client.UnpinMessageAsync(ChannelId, MessageId, auditLogReason: "Unpin");
        await client.CreateReactionAsync(ChannelId, MessageId, "👍");
        await client.DeleteOwnReactionAsync(ChannelId, MessageId, "👍");
        await client.DeleteUserReactionAsync(ChannelId, MessageId, "👍", UserId);
        await client.BulkDeleteMessagesAsync(ChannelId, [MessageId, "300000000000000004"], auditLogReason: "Cleanup");
        await client.DeleteMessageAsync(ChannelId, MessageId, auditLogReason: "Spam");

        Func<Task> tooFewBulk = () => client.BulkDeleteMessagesAsync(ChannelId, [MessageId]);
        await tooFewBulk.Should().ThrowAsync<ArgumentOutOfRangeException>();
    }

    #endregion Messages

    #region Channels

    [Fact]
    [Trait("Member", "ModifyChannelAsync")]
    public async Task ChannelEndpoints_GetModifySlowmodeThreadsAndListGuildChannels_WorkEndToEnd()
    {
        this._server.MapJson("GET", $"/api/v10/channels/{ChannelId}", 200, new
        {
            id = ChannelId,
            guild_id = GuildId,
            type = 0,
            name = "general",
            rate_limit_per_user = 0
        });
        this._server.MapJson("PATCH", $"/api/v10/channels/{ChannelId}", 200, new
        {
            id = ChannelId,
            guild_id = GuildId,
            type = 0,
            name = "general",
            rate_limit_per_user = 15
        });
        this._server.MapJson("POST", $"/api/v10/channels/{ChannelId}/messages/{MessageId}/threads", 201, new
        {
            id = "200000000000000099",
            type = 11,
            name = "Support Thread"
        });
        this._server.MapJson("POST", $"/api/v10/channels/{ChannelId}/threads", 201, new
        {
            id = "200000000000000100",
            type = 12,
            name = "Private Thread"
        });
        this._server.MapJson("GET", $"/api/v10/guilds/{GuildId}/channels", 200, new[]
        {
            new { id = ChannelId, guild_id = GuildId, type = 0, name = "general" }
        });

        using DiscordRestClient client = this._server.CreateRestClient();

        DiscordChannel channel = await client.GetChannelAsync(ChannelId);
        channel.Name.Should().Be("general");

        DiscordChannel slowmodeUpdated = await client.SetChannelSlowmodeAsync(ChannelId, 15, auditLogReason: "Raid protection");
        slowmodeUpdated.RateLimitPerUser.Should().Be(15);
        this._server.LastRequest!.Body.Should().Contain("\"rate_limit_per_user\":15");

        Func<Task> invalidSlowmode = () => client.SetChannelSlowmodeAsync(ChannelId, 30000);
        await invalidSlowmode.Should().ThrowAsync<ArgumentOutOfRangeException>();

        DiscordChannel msgThread = await client.StartThreadFromMessageAsync(ChannelId, MessageId, new DiscordStartThreadRequest { Name = "Support Thread" });
        msgThread.Type.Should().Be(DiscordChannel.DiscordChannelTypes.PublicThread);

        DiscordChannel standaloneThread = await client.StartThreadWithoutMessageAsync(ChannelId, new DiscordStartThreadRequest
        {
            Name = "Private Thread",
            Type = DiscordChannel.DiscordChannelTypes.PrivateThread
        });
        standaloneThread.Type.Should().Be(DiscordChannel.DiscordChannelTypes.PrivateThread);

        IReadOnlyList<DiscordChannel> guildChannels = await client.GetGuildChannelsAsync(GuildId);
        guildChannels.Should().ContainSingle().Which.Id.Should().Be(ChannelId);
    }

    #endregion Channels

    #region Guilds

    [Fact]
    [Trait("Member", "TimeoutGuildMemberAsync")]
    public async Task GuildEndpoints_RolesMembersTimeoutsKickAndBan_WorkEndToEnd()
    {
        this._server.MapJson("GET", $"/api/v10/guilds/{GuildId}", 200, new
        {
            id = GuildId,
            name = "Stream Guild",
            approximate_member_count = 420
        });
        this._server.MapJson("GET", $"/api/v10/guilds/{GuildId}/roles", 200, new[]
        {
            new { id = RoleId, name = "Moderator", position = 10, permissions = "8" }
        });
        this._server.MapJson("GET", $"/api/v10/guilds/{GuildId}/members/{UserId}", 200, new
        {
            nick = "ViewerOne",
            roles = new[] { RoleId },
            user = new { id = UserId, username = "viewer" }
        });
        this._server.MapJson("GET", $"/api/v10/guilds/{GuildId}/members", 200, new[]
        {
            new { nick = "ViewerOne", user = new { id = UserId, username = "viewer" } }
        });
        this._server.MapJson("PUT", $"/api/v10/guilds/{GuildId}/members/{UserId}/roles/{RoleId}", 204);
        this._server.MapJson("DELETE", $"/api/v10/guilds/{GuildId}/members/{UserId}/roles/{RoleId}", 204);
        this._server.MapJson("PATCH", $"/api/v10/guilds/{GuildId}/members/{UserId}", 200, new
        {
            communication_disabled_until = "2026-12-27T01:00:00+00:00",
            user = new { id = UserId, username = "viewer" }
        });
        this._server.MapJson("DELETE", $"/api/v10/guilds/{GuildId}/members/{UserId}", 204);
        this._server.MapJson("PUT", $"/api/v10/guilds/{GuildId}/bans/{UserId}", 204);
        this._server.MapJson("DELETE", $"/api/v10/guilds/{GuildId}/bans/{UserId}", 204);

        using DiscordRestClient client = this._server.CreateRestClient();

        DiscordGuild guild = await client.GetGuildAsync(GuildId, withCounts: true);
        guild.ApproximateMemberCount.Should().Be(420);
        this._server.LastRequest!.Query["with_counts"].Should().Be("true");

        IReadOnlyList<DiscordRole> roles = await client.GetGuildRolesAsync(GuildId);
        roles.Should().ContainSingle().Which.Permissions.Should().Be(DiscordPermissions.Administrator);

        DiscordGuildMember member = await client.GetGuildMemberAsync(GuildId, UserId);
        member.Nick.Should().Be("ViewerOne");

        IReadOnlyList<DiscordGuildMember> members = await client.ListGuildMembersAsync(GuildId, limit: 50, after: UserId);
        members.Should().HaveCount(1);
        this._server.LastRequest!.Query["limit"].Should().Be("50");
        this._server.LastRequest!.Query["after"].Should().Be(UserId);

        await client.AddGuildMemberRoleAsync(GuildId, UserId, RoleId, "Promoted");
        await client.RemoveGuildMemberRoleAsync(GuildId, UserId, RoleId, "Demoted");

        DateTimeOffset timeoutUntil = new(2026, 12, 27, 1, 0, 0, TimeSpan.Zero);
        DiscordGuildMember timedOut = await client.TimeoutGuildMemberAsync(GuildId, UserId, timeoutUntil, "Cooldown");
        timedOut.CommunicationDisabledUntil.Should().Be(timeoutUntil);
        this._server.LastRequest!.Body.Should().Contain("communication_disabled_until");

        // Clearing timeout must explicitly send null in JSON.
        _ = await client.TimeoutGuildMemberAsync(GuildId, UserId, communicationDisabledUntil: null, "Cleared");
        this._server.LastRequest!.Body.Should().Contain("\"communication_disabled_until\":null");

        await client.KickGuildMemberAsync(GuildId, UserId, "Kicked");
        await client.BanGuildMemberAsync(GuildId, UserId, deleteMessageSeconds: 3600, auditLogReason: "Banned");
        this._server.LastRequest!.Body.Should().Contain("\"delete_message_seconds\":3600");

        await client.UnbanGuildMemberAsync(GuildId, UserId, "Appealed");

        Func<Task> badBanDuration = () => client.BanGuildMemberAsync(GuildId, UserId, deleteMessageSeconds: 999999);
        await badBanDuration.Should().ThrowAsync<ArgumentOutOfRangeException>();
    }

    #endregion Guilds

    #region AuditLogAndAutoMod

    [Fact]
    [Trait("Member", "GetGuildAuditLogAsync")]
    public async Task AuditLogAndAutoModEndpoints_ReturnTypedRecords()
    {
        this._server.MapJson("GET", $"/api/v10/guilds/{GuildId}/audit-logs", 200, new
        {
            audit_log_entries = new[]
            {
                new { id = "700000000000000007", target_id = UserId, user_id = "400000000000000099", action_type = 22, reason = "Rule violation" }
            }
        });
        this._server.MapJson("GET", $"/api/v10/guilds/{GuildId}/auto-moderation/rules", 200, new[]
        {
            new { id = "800000000000000008", guild_id = GuildId, name = "Block Links", event_type = 1, trigger_type = 1, enabled = true }
        });
        this._server.MapJson("GET", $"/api/v10/guilds/{GuildId}/auto-moderation/rules/800000000000000008", 200, new
        {
            id = "800000000000000008",
            guild_id = GuildId,
            name = "Block Links",
            event_type = 1,
            trigger_type = 1,
            enabled = true
        });

        using DiscordRestClient client = this._server.CreateRestClient();

        DiscordAuditLog auditLog = await client.GetGuildAuditLogAsync(GuildId, userId: "400000000000000099", actionType: 22, limit: 10);
        auditLog.AuditLogEntries.Should().ContainSingle().Which.Reason.Should().Be("Rule violation");
        this._server.LastRequest!.Query["action_type"].Should().Be("22");
        this._server.LastRequest!.Query["limit"].Should().Be("10");

        IReadOnlyList<DiscordAutoModerationRule> rules = await client.ListAutoModerationRulesAsync(GuildId);
        rules.Should().ContainSingle().Which.TriggerType.Should().Be(DiscordAutoModerationRule.DiscordAutoModerationTriggerTypes.Keyword);

        DiscordAutoModerationRule rule = await client.GetAutoModerationRuleAsync(GuildId, "800000000000000008");
        rule.Enabled.Should().BeTrue();
    }

    #endregion AuditLogAndAutoMod

    #region GuildScopedWebhooks

    [Fact]
    [Trait("Member", "ExecuteWebhookAsync")]
    public async Task GuildScopedWebhookEndpoints_ListCreateExecuteEditAndDelete_WorkEndToEnd()
    {
        const string webhookToken = "secret-wh-token";
        this._server.MapJson("GET", $"/api/v10/guilds/{GuildId}/webhooks", 200, new[]
        {
            new { id = WebhookId, guild_id = GuildId, channel_id = ChannelId, name = "Stream Alerts", type = 1 }
        });
        this._server.MapJson("GET", $"/api/v10/channels/{ChannelId}/webhooks", 200, new[]
        {
            new { id = WebhookId, guild_id = GuildId, channel_id = ChannelId, name = "Stream Alerts", type = 1 }
        });
        this._server.MapJson("POST", $"/api/v10/channels/{ChannelId}/webhooks", 200, new
        {
            id = WebhookId,
            guild_id = GuildId,
            channel_id = ChannelId,
            name = "Stream Alerts",
            type = 1,
            token = webhookToken
        });
        this._server.MapJson("POST", $"/api/v10/webhooks/{WebhookId}/{webhookToken}", 200, new
        {
            id = MessageId,
            channel_id = ChannelId,
            webhook_id = WebhookId,
            content = "Stream is live!"
        });
        this._server.MapJson("PATCH", $"/api/v10/webhooks/{WebhookId}/{webhookToken}/messages/{MessageId}", 200, new
        {
            id = MessageId,
            channel_id = ChannelId,
            webhook_id = WebhookId,
            content = "Stream updated!"
        });
        this._server.MapJson("DELETE", $"/api/v10/webhooks/{WebhookId}/{webhookToken}/messages/{MessageId}", 204);
        this._server.MapJson("DELETE", $"/api/v10/webhooks/{WebhookId}", 204);

        using DiscordRestClient client = this._server.CreateRestClient("bot-token");

        IReadOnlyList<DiscordWebhook> guildWebhooks = await client.GetGuildWebhooksAsync(GuildId);
        guildWebhooks.Should().ContainSingle().Which.Id.Should().Be(WebhookId);

        IReadOnlyList<DiscordWebhook> channelWebhooks = await client.GetChannelWebhooksAsync(ChannelId);
        channelWebhooks.Should().ContainSingle();

        DiscordWebhook created = await client.CreateWebhookAsync(ChannelId, new DiscordCreateWebhookRequest { Name = "Stream Alerts" }, "Setup alerts");
        created.Token.Should().Be(webhookToken);

        DiscordMessage? executed = await client.ExecuteWebhookAsync(
            WebhookId,
            webhookToken,
            new DiscordExecuteWebhookRequest { Content = "Stream is live!", Username = "Notifier" },
            wait: true,
            threadId: "200000000000000099");

        executed.Should().NotBeNull();
        executed!.Content.Should().Be("Stream is live!");
        this._server.LastRequest!.Headers.Should().NotContainKey("Authorization", "webhook execution authenticates via token in path");
        this._server.LastRequest!.Query["wait"].Should().Be("true");
        this._server.LastRequest!.Query["thread_id"].Should().Be("200000000000000099");

        DiscordMessage edited = await client.EditWebhookMessageAsync(
            WebhookId,
            webhookToken,
            MessageId,
            new DiscordEditWebhookMessageRequest { Content = "Stream updated!" },
            threadId: "200000000000000099");
        edited.Content.Should().Be("Stream updated!");

        DiscordMessage? noWait = await client.ExecuteWebhookAsync(
            WebhookId,
            webhookToken,
            new DiscordExecuteWebhookRequest { Content = "Fire and forget" },
            wait: false);
        noWait.Should().NotBeNull(); // server returned 200 payload; test 204 below

        this._server.MapJson("POST", $"/api/v10/webhooks/{WebhookId}/{webhookToken}", 204);
        DiscordMessage? emptyNoWait = await client.ExecuteWebhookAsync(
            WebhookId,
            webhookToken,
            new DiscordExecuteWebhookRequest { Content = "204 response" },
            wait: false);
        emptyNoWait.Should().BeNull();

        await client.DeleteWebhookMessageAsync(WebhookId, webhookToken, MessageId, threadId: "200000000000000099");
        await client.DeleteWebhookAsync(WebhookId, "Cleanup");

        Func<Task> blankWhToken = () => client.ExecuteWebhookAsync(WebhookId, " ", new DiscordExecuteWebhookRequest());
        await blankWhToken.Should().ThrowAsync<ArgumentNullException>();
        Func<Task> blankEditWhToken = () => client.EditWebhookMessageAsync(WebhookId, " ", MessageId, new DiscordEditWebhookMessageRequest());
        await blankEditWhToken.Should().ThrowAsync<ArgumentNullException>();
        Func<Task> blankDelWhToken = () => client.DeleteWebhookMessageAsync(WebhookId, " ", MessageId);
        await blankDelWhToken.Should().ThrowAsync<ArgumentNullException>();
    }

    #endregion GuildScopedWebhooks

    #region UsersAndGateway

    [Fact]
    [Trait("Member", "GetGatewayBotAsync")]
    public async Task UserAndGatewayEndpoints_SupportBearerAuthAndGatewayBotInfo()
    {
        this._server.MapJson("GET", "/api/v10/users/@me", 200, new { id = UserId, username = "oauth_user" });
        this._server.MapJson("GET", "/api/v10/users/@me/guilds", 200, new[]
        {
            new { id = GuildId, name = "Creator Guild", owner = true, permissions = "8" }
        });
        this._server.MapJson("GET", "/api/v10/gateway/bot", 200, new
        {
            url = "wss://gateway.discord.gg",
            shards = 4,
            session_start_limit = new { total = 1000, remaining = 999, reset_after = 14400000, max_concurrency = 1 }
        });

        using DiscordRestClient bearerClient = this._server.CreateRestClient("user-bearer-token", DiscordAuthTypes.Bearer);
        DiscordUser user = await bearerClient.GetCurrentUserAsync();
        user.Username.Should().Be("oauth_user");
        this._server.LastRequest!.Headers["Authorization"].Should().Be("Bearer user-bearer-token");

        IReadOnlyList<DiscordGuild> guilds = await bearerClient.GetCurrentUserGuildsAsync(limit: 100, withCounts: true);
        guilds.Should().ContainSingle().Which.Owner.Should().BeTrue();

        DiscordGatewayBotInfo gatewayBot = await bearerClient.GetGatewayBotAsync();
        gatewayBot.Shards.Should().Be(4);
        gatewayBot.Url.Should().Be(new Uri("wss://gateway.discord.gg"));
        gatewayBot.SessionStartLimit!.Remaining.Should().Be(999);
    }

    #endregion UsersAndGateway

    #region RateLimitRetriesAndErrors

    [Fact]
    [Trait("Member", "ExecuteWithRateLimitAsync")]
    public async Task RestClient_When429Returned_RetriesAfterDelayAndThrowsOnNon429Error()
    {
        FakeTimeProvider timeProvider = new();
        int attempt = 0;

        this._server.MapRoute("GET", "/api/v10/users/@me", async context =>
        {
            attempt++;
            if (attempt == 1)
            {
                context.Response.StatusCode = 429;
                context.Response.Headers["Retry-After"] = "2";
                context.Response.Headers["X-RateLimit-Bucket"] = "users-me";
                context.Response.ContentType = "application/json";
                await context.Response.WriteAsync(JsonSerializer.Serialize(new
                {
                    message = "You are being rate limited.",
                    retry_after = 2.0,
                    global = false
                })).ConfigureAwait(false);
                return;
            }

            context.Response.StatusCode = 200;
            context.Response.ContentType = "application/json";
            await context.Response.WriteAsync("{\"id\":\"400000000000000004\",\"username\":\"recovered\"}").ConfigureAwait(false);
        });

        using DiscordRestClient client = this._server.CreateRestClient(timeProvider: timeProvider);
        Task<DiscordUser> requestTask = client.GetCurrentUserAsync();

        // Wait until first 429 response has been received, then advance FakeTimeProvider until retry completes.
        for (int spin = 0; spin < 50 && attempt == 0; spin++)
        {
            await Task.Delay(10);
        }

        requestTask.IsCompleted.Should().BeFalse();

        System.Diagnostics.Stopwatch sw = System.Diagnostics.Stopwatch.StartNew();
        while (!requestTask.IsCompleted && sw.Elapsed < TimeSpan.FromSeconds(5))
        {
            timeProvider.Advance(TimeSpan.FromMilliseconds(500));
            await Task.Delay(25);
        }

        DiscordUser recovered = await requestTask.WaitAsync(TimeSpan.FromSeconds(3));
        recovered.Username.Should().Be("recovered");
        attempt.Should().Be(2);

        this._server.MapJson("GET", "/api/v10/users/@me", 403, new { code = 50013, message = "Missing Permissions" });
        Func<Task> forbiddenAct = () => client.GetCurrentUserAsync();
        await forbiddenAct.Should().ThrowAsync<DiscordApiException>()
            .Where(ex => ex.StatusCode == HttpStatusCode.Forbidden && ex.DiscordCode == 50013);

        // Exhausting 429 retries throws DiscordApiException with TooManyRequests.
        this._server.MapJson("GET", "/api/v10/users/@me", 429, new { message = "Rate limited", retry_after = 1.0, global = false });
        using DiscordRestClient zeroRetryClient = new(new DiscordRestClientOptions
        {
            BaseUri = this._server.ApiBaseUri,
            Token = "tok",
            RateLimiter = new DiscordRateLimiter(new DiscordRateLimitOptions { MaxRateLimitRetries = 0 })
        });
        Func<Task> exhaustedAct = () => zeroRetryClient.GetCurrentUserAsync();
        await exhaustedAct.Should().ThrowAsync<DiscordApiException>().Where(e => e.StatusCode == HttpStatusCode.TooManyRequests);

        // Default constructor & custom HttpClient constructor paths
        using HttpClient customHttp = new();
        using DiscordRestClient customClient = new(new DiscordRestClientOptions { HttpClient = customHttp });
        customClient.BaseUri.Should().Be(new Uri(DiscordApiConstants.DefaultApiBaseAddress));
        customClient.RateLimiter.Should().NotBeNull();

        using DiscordRestClient defaultClient = new();
        defaultClient.BaseUri.Should().Be(new Uri(DiscordApiConstants.DefaultApiBaseAddress));

        // Additional validation guards
        Func<Task> badGuildLimit = () => client.GetCurrentUserGuildsAsync(limit: 500);
        await badGuildLimit.Should().ThrowAsync<ArgumentOutOfRangeException>();
        Func<Task> badMemberLimit = () => client.ListGuildMembersAsync(GuildId, limit: 2000);
        await badMemberLimit.Should().ThrowAsync<ArgumentOutOfRangeException>();
        Func<Task> badAuditLimit = () => client.GetGuildAuditLogAsync(GuildId, limit: 200);
        await badAuditLimit.Should().ThrowAsync<ArgumentOutOfRangeException>();
        Func<Task> blankReaction = () => client.CreateReactionAsync(ChannelId, MessageId, " ");
        await blankReaction.Should().ThrowAsync<ArgumentNullException>();
        Func<Task> blankOwnReaction = () => client.DeleteOwnReactionAsync(ChannelId, MessageId, " ");
        await blankOwnReaction.Should().ThrowAsync<ArgumentNullException>();
        Func<Task> blankUserReaction = () => client.DeleteUserReactionAsync(ChannelId, MessageId, " ", UserId);
        await blankUserReaction.Should().ThrowAsync<ArgumentNullException>();

        this._server.MapJson("GET", "/api/v10/users/@me/guilds", 200, Array.Empty<object>());
        this._server.MapJson("GET", $"/api/v10/guilds/{GuildId}/audit-logs", 200, new { audit_log_entries = Array.Empty<object>() });
        this._server.MapJson("GET", $"/api/v10/guilds/{GuildId}", 200, new { id = GuildId, name = "G" });
        this._server.MapJson("GET", $"/api/v10/guilds/{GuildId}/members", 200, Array.Empty<object>());
        this._server.MapJson("PUT", $"/api/v10/guilds/{GuildId}/bans/{UserId}", 204);

        _ = await client.GetCurrentUserGuildsAsync(before: GuildId, after: GuildId, limit: 10);
        _ = await client.GetCurrentUserGuildsAsync();
        _ = await client.GetGuildAuditLogAsync(GuildId, before: "700000000000000001", after: "700000000000000000");
        _ = await client.GetGuildAuditLogAsync(GuildId);
        _ = await client.GetGuildAsync(GuildId, withCounts: false);
        _ = await client.ListGuildMembersAsync(GuildId);
        await client.BanGuildMemberAsync(GuildId, UserId);

        // Non-JSON error body and empty error body hit fallback error formatting branches.
        this._server.MapRoute("GET", "/api/v10/users/@me", async ctx =>
        {
            ctx.Response.StatusCode = 502;
            await ctx.Response.WriteAsync("Bad Gateway HTML").ConfigureAwait(false);
        });
        Func<Task> badGateway = () => client.GetCurrentUserAsync();
        await badGateway.Should().ThrowAsync<DiscordApiException>().Where(e => e.StatusCode == HttpStatusCode.BadGateway);

        this._server.MapJson("GET", "/api/v10/users/@me", 500);
        Func<Task> emptyServerError = () => client.GetCurrentUserAsync();
        await emptyServerError.Should().ThrowAsync<DiscordApiException>().Where(e => e.StatusCode == HttpStatusCode.InternalServerError);

        // 200 OK with empty body on a required-body endpoint throws DiscordApiException.
        this._server.MapJson("GET", "/api/v10/users/@me", 200);
        Func<Task> emptySuccess = () => client.GetCurrentUserAsync();
        await emptySuccess.Should().ThrowAsync<DiscordApiException>();
    }

    #endregion RateLimitRetriesAndErrors
}
