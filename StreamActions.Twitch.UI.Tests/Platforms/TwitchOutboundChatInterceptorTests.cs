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
using StreamActions.Twitch.UI.Actions;
using StreamActions.Twitch.UI.Platforms;
using StreamActions.Twitch.UI.Tests.Infrastructure;
using System.Text.Json;
using Xunit;

namespace StreamActions.Twitch.UI.Tests.Platforms;

/// <summary>
/// Comprehensive tests for <see cref="TwitchOutboundChatInterceptor"/> covering safe <c>/me</c> rewriting,
/// pass-through behavior, strict gate ordering, dry-run previews, and offline Kestrel Helix redirects.
/// </summary>
public sealed class TwitchOutboundChatInterceptorTests
{
    #region Private Constants

    /// <summary>
    /// Test OAuth access token value used for offline Helix mock requests.
    /// </summary>
    private const string _testOAuthToken = "test-oauth-token";

    /// <summary>
    /// Default broadcaster identifier returned by the stub session provider.
    /// </summary>
    private const string _broadcasterId = "12345";

    #endregion Private Constants

    #region PassThroughAndSlashMe

    /// <summary>
    /// Verifies that non-slash messages and unrecognized slash commands return <see cref="OutboundChatInterceptionAction.Allow"/>.
    /// </summary>
    /// <param name="message">The outbound message text.</param>
    [Theory]
    [InlineData("Hello chat!")]
    [InlineData("/unknowncmd arg1")]
    [InlineData("/me")]
    [Trait("Member", "InterceptAsync")]
    public async Task InterceptAsyncWhenNonSlashOrUnknownCommandReturnsAllow(string message)
    {
        TwitchOutboundChatInterceptor interceptor = new(new NullSessionProvider());
        OutboundChatInterceptionContext context = CreateContext(
            message,
            source: OutboundChatMessageSource.CommandReply,
            actor: null);

        OutboundChatInterceptionResult result = await interceptor.InterceptAsync(context, TestContext.Current.CancellationToken);

        _ = result.Action.Should().Be(OutboundChatInterceptionAction.Allow);
        _ = result.ModifiedMessage.Should().BeNull();
    }

    /// <summary>
    /// Verifies that safe <c>/me &lt;text&gt;</c> is rewritten to an IRC ACTION envelope across all sources,
    /// during simulcast, and in both dry-run and live modes.
    /// </summary>
    /// <param name="message">The input <c>/me</c> message.</param>
    /// <param name="source">The outbound message source.</param>
    /// <param name="isDryRun">Whether dry-run mode is active.</param>
    [Theory]
    [InlineData("/me waves hello", OutboundChatMessageSource.General, false)]
    [InlineData("/ME celebrates", OutboundChatMessageSource.CommandReply, true)]
    [InlineData("/Me cheers", OutboundChatMessageSource.Timer, false)]
    [InlineData("/me dances", OutboundChatMessageSource.Script, true)]
    [InlineData("/me claps", OutboundChatMessageSource.ActionBlock, false)]
    [Trait("Member", "InterceptAsync")]
    public async Task InterceptAsyncWhenSafeSlashMeRewritesAcrossAllSourcesAndSimulcast(
        string message,
        OutboundChatMessageSource source,
        bool isDryRun)
    {
        TwitchOutboundChatInterceptor interceptor = new(new NullSessionProvider());
        OutboundChatInterceptionContext context = CreateContext(
            message,
            source: source,
            actor: null,
            isSimulcasting: true,
            isSinglePlatformTarget: false,
            isDryRun: isDryRun);

        OutboundChatInterceptionResult result = await interceptor.InterceptAsync(context, TestContext.Current.CancellationToken);

        _ = result.Action.Should().Be(OutboundChatInterceptionAction.Modify);
        _ = result.ModifiedMessage.Should().Be("\u0001ACTION " + message[4..] + "\u0001");
        _ = result.InterceptorId.Should().Be(TwitchOutboundChatInterceptor.InterceptorIdentifier);
    }

    #endregion PassThroughAndSlashMe

    #region SecurityGatesAndValidation

    /// <summary>
    /// Verifies that privileged Twitch slash commands are rejected during simulcast unless targeted to a single platform.
    /// </summary>
    [Fact]
    [Trait("Member", "InterceptAsync")]
    public async Task InterceptAsyncWhenSimulcastingWithoutSinglePlatformTargetRejectsPrivilegedCommand()
    {
        TwitchOutboundChatInterceptor interceptor = new(new NullSessionProvider());
        PlatformUserIdentity broadcaster = new("twitch", _broadcasterId, "streamer", PlatformUserDesignations.Broadcaster);
        OutboundChatInterceptionContext context = CreateContext(
            "/ban troll",
            source: OutboundChatMessageSource.ActionBlock,
            actor: broadcaster,
            isSimulcasting: true,
            isSinglePlatformTarget: false,
            isDryRun: true);

        OutboundChatInterceptionResult result = await interceptor.InterceptAsync(context, TestContext.Current.CancellationToken);

        _ = result.Action.Should().Be(OutboundChatInterceptionAction.Reject);
        _ = result.Summary.Should().Contain("simulcast");
    }

    /// <summary>
    /// Verifies that privileged Twitch slash commands are allowed during simulcast when <c>IsSinglePlatformTarget</c> is <see langword="true"/>.
    /// </summary>
    [Fact]
    [Trait("Member", "InterceptAsync")]
    public async Task InterceptAsyncWhenSimulcastingWithSinglePlatformTargetProceedsToDryRunPreview()
    {
        TwitchOutboundChatInterceptor interceptor = new(new NullSessionProvider());
        PlatformUserIdentity broadcaster = new("twitch", _broadcasterId, "streamer", PlatformUserDesignations.Broadcaster);
        OutboundChatInterceptionContext context = CreateContext(
            "/ban troll spamming",
            source: OutboundChatMessageSource.ActionBlock,
            actor: broadcaster,
            isSimulcasting: true,
            isSinglePlatformTarget: true,
            isDryRun: true);

        OutboundChatInterceptionResult result = await interceptor.InterceptAsync(context, TestContext.Current.CancellationToken);

        _ = result.Action.Should().Be(OutboundChatInterceptionAction.Cancel);
        _ = result.Summary.Should().Contain("[DryRun]").And.Contain(TwitchActionPermissions.ModerationBanUser);
    }

    /// <summary>
    /// Verifies that privileged Twitch slash commands are rejected from non-ActionBlock sources.
    /// </summary>
    /// <param name="source">The non-ActionBlock source.</param>
    [Theory]
    [InlineData(OutboundChatMessageSource.General)]
    [InlineData(OutboundChatMessageSource.CommandReply)]
    [InlineData(OutboundChatMessageSource.Timer)]
    [InlineData(OutboundChatMessageSource.Script)]
    [InlineData(OutboundChatMessageSource.EventAnnouncement)]
    [InlineData(OutboundChatMessageSource.ModerationWarning)]
    [Trait("Member", "InterceptAsync")]
    public async Task InterceptAsyncWhenSourceIsNotActionBlockRejectsPrivilegedCommand(OutboundChatMessageSource source)
    {
        TwitchOutboundChatInterceptor interceptor = new(new NullSessionProvider());
        PlatformUserIdentity broadcaster = new("twitch", _broadcasterId, "streamer", PlatformUserDesignations.Broadcaster);
        OutboundChatInterceptionContext context = CreateContext(
            "/ban troll",
            source: source,
            actor: broadcaster,
            isDryRun: true);

        OutboundChatInterceptionResult result = await interceptor.InterceptAsync(context, TestContext.Current.CancellationToken);

        _ = result.Action.Should().Be(OutboundChatInterceptionAction.Reject);
        _ = result.Summary.Should().Contain("ActionBlock");
    }

    /// <summary>
    /// Verifies that unprivileged viewers are rejected and moderators cannot execute broadcaster-only slash commands.
    /// </summary>
    /// <param name="message">The slash command.</param>
    /// <param name="designations">The actor designations.</param>
    [Theory]
    [InlineData("/ban troll", PlatformUserDesignations.None)]
    [InlineData("/ban troll", PlatformUserDesignations.Subscriber | PlatformUserDesignations.Vip)]
    [InlineData("/raid partner", PlatformUserDesignations.Moderator)]
    [InlineData("/unraid", PlatformUserDesignations.Moderator)]
    [InlineData("/commercial 60", PlatformUserDesignations.Moderator)]
    [InlineData("/vip alice", PlatformUserDesignations.Moderator)]
    [InlineData("/unvip alice", PlatformUserDesignations.Moderator)]
    [InlineData("/mod alice", PlatformUserDesignations.Moderator)]
    [InlineData("/unmod alice", PlatformUserDesignations.Moderator)]
    [Trait("Member", "InterceptAsync")]
    public async Task InterceptAsyncWhenActorLacksPrivilegeRejectsPrivilegedCommand(
        string message,
        PlatformUserDesignations designations)
    {
        TwitchOutboundChatInterceptor interceptor = new(new NullSessionProvider());
        PlatformUserIdentity actor = new("twitch", "777", "viewer", designations);
        OutboundChatInterceptionContext context = CreateContext(
            message,
            source: OutboundChatMessageSource.ActionBlock,
            actor: actor,
            isDryRun: true);

        OutboundChatInterceptionResult result = await interceptor.InterceptAsync(context, TestContext.Current.CancellationToken);

        _ = result.Action.Should().Be(OutboundChatInterceptionAction.Reject);
    }

    /// <summary>
    /// Verifies that <see cref="IPermissionService"/> overrides designation defaults when wired.
    /// </summary>
    [Fact]
    [Trait("Member", "InterceptAsync")]
    public async Task InterceptAsyncUsesPermissionServiceWhenAvailable()
    {
        StubPermissionService denyService = new(isAllowed: false, denyReason: "Explicit deny");
        TwitchOutboundChatInterceptor denyInterceptor = new(new NullSessionProvider(), denyService);
        PlatformUserIdentity broadcaster = new("twitch", _broadcasterId, "streamer", PlatformUserDesignations.Broadcaster);

        OutboundChatInterceptionResult denied = await denyInterceptor.InterceptAsync(
            CreateContext("/clear", OutboundChatMessageSource.ActionBlock, broadcaster, isDryRun: true),
            TestContext.Current.CancellationToken);

        _ = denied.Action.Should().Be(OutboundChatInterceptionAction.Reject);
        _ = denied.Summary.Should().Contain("Explicit deny");
        _ = denyService.EvaluatedKeys.Should().ContainSingle().Which.Should().Be(TwitchActionPermissions.ModerationDeleteMessages);

        StubPermissionService allowService = new(isAllowed: true);
        TwitchOutboundChatInterceptor allowInterceptor = new(new NullSessionProvider(), allowService);
        PlatformUserIdentity viewer = new("twitch", "999", "trustedviewer", PlatformUserDesignations.None);

        OutboundChatInterceptionResult allowed = await allowInterceptor.InterceptAsync(
            CreateContext("/clear", OutboundChatMessageSource.ActionBlock, viewer, isDryRun: true),
            TestContext.Current.CancellationToken);

        _ = allowed.Action.Should().Be(OutboundChatInterceptionAction.Cancel);
        _ = allowed.Summary.Should().Contain("[DryRun]");
    }

    /// <summary>
    /// Verifies that missing or invalid arguments reject cleanly with clear error messages before DryRun or HTTP calls.
    /// </summary>
    /// <param name="message">The malformed slash command.</param>
    [Theory]
    [InlineData("/ban")]
    [InlineData("/timeout")]
    [InlineData("/timeout bob 0")]
    [InlineData("/timeout bob 9999999")]
    [InlineData("/unban")]
    [InlineData("/warn bob")]
    [InlineData("/delete")]
    [InlineData("/announce")]
    [InlineData("/shoutout")]
    [InlineData("/slow 1")]
    [InlineData("/slow 999")]
    [InlineData("/followers invalid")]
    [InlineData("/commercial 0")]
    [InlineData("/commercial 500")]
    [InlineData("/raid")]
    [InlineData("/vip")]
    [InlineData("/mod")]
    [Trait("Member", "InterceptAsync")]
    public async Task InterceptAsyncWhenArgumentsInvalidRejectsWithValidationMessage(string message)
    {
        TwitchOutboundChatInterceptor interceptor = new(new NullSessionProvider());
        PlatformUserIdentity broadcaster = new("twitch", _broadcasterId, "streamer", PlatformUserDesignations.Broadcaster);
        OutboundChatInterceptionContext context = CreateContext(
            message,
            source: OutboundChatMessageSource.ActionBlock,
            actor: broadcaster,
            isDryRun: true);

        OutboundChatInterceptionResult result = await interceptor.InterceptAsync(context, TestContext.Current.CancellationToken);

        _ = result.Action.Should().Be(OutboundChatInterceptionAction.Reject);
        _ = result.Summary.Should().NotBeNullOrWhiteSpace();
    }

    /// <summary>
    /// Verifies that DryRun mode issues zero HTTP requests and zero session acquisitions.
    /// </summary>
    [Fact]
    [Trait("Member", "InterceptAsync")]
    public async Task InterceptAsyncInDryRunDoesNotAcquireSessionOrPerformHttpRequests()
    {
        CountingSessionProvider sessionProvider = new();
        TwitchOutboundChatInterceptor interceptor = new(sessionProvider);
        PlatformUserIdentity mod = new("twitch", "555", "moduser", PlatformUserDesignations.Moderator);
        OutboundChatInterceptionContext context = CreateContext(
            "/timeout 999 300 chill out",
            source: OutboundChatMessageSource.ActionBlock,
            actor: mod,
            isDryRun: true);

        OutboundChatInterceptionResult result = await interceptor.InterceptAsync(context, TestContext.Current.CancellationToken);

        _ = result.Action.Should().Be(OutboundChatInterceptionAction.Cancel);
        _ = result.Summary.Should().Contain("[DryRun]").And.Contain("timeout user '999' for 300s");
        _ = sessionProvider.CallCount.Should().Be(0);
    }

    #endregion SecurityGatesAndValidation

    #region LiveHelixRedirects

    /// <summary>
    /// Verifies live Helix redirection for moderation slash commands (<c>/ban</c>, <c>/timeout</c>, <c>/unban</c>, <c>/untimeout</c>, <c>/warn</c>, <c>/clear</c>, <c>/delete</c>).
    /// </summary>
    [Fact]
    [Trait("Member", "InterceptAsync")]
    public async Task InterceptAsyncRedirectsModerationSlashCommandsToTwitchHelix()
    {
        TwitchHelixMockServer server = await TwitchHelixMockServer
            .StartAsync(TestContext.Current.CancellationToken)
            .ConfigureAwait(true);

        await using (server.ConfigureAwait(true))
        {
            server.RegisterJsonResponse("GET", "/helix/users", new
            {
                data = new[] { new { id = "88888", login = "targetuser", display_name = "TargetUser" } },
            });
            server.RegisterJsonResponse("POST", "/helix/moderation/bans", new
            {
                data = new[] { new { broadcaster_id = _broadcasterId, moderator_id = _broadcasterId, user_id = "88888" } },
            });
            server.RegisterStatusCode("DELETE", "/helix/moderation/bans", StatusCodes.Status204NoContent);
            server.RegisterJsonResponse("POST", "/helix/moderation/warnings", new
            {
                data = new[] { new { broadcaster_id = _broadcasterId, user_id = "88888", moderator_id = _broadcasterId, reason = "watch language" } },
            });
            server.RegisterStatusCode("DELETE", "/helix/moderation/chat", StatusCodes.Status204NoContent);

            using TwitchSession session = CreateSession(
                server.HelixBaseUri,
                Scope.ModeratorManageBannedUsers,
                Scope.ModeratorManageWarnings,
                Scope.ModeratorManageChatMessages);
            using StubSessionProvider sessionProvider = new(session);
            TwitchOutboundChatInterceptor interceptor = new(sessionProvider);
            PlatformUserIdentity mod = new("twitch", "42", "moduser", PlatformUserDesignations.Moderator);
            CancellationToken ct = TestContext.Current.CancellationToken;

            OutboundChatInterceptionResult banRes = await interceptor.InterceptAsync(CreateContext("/ban targetuser bad behavior", OutboundChatMessageSource.ActionBlock, mod), ct);
            _ = banRes.Action.Should().Be(OutboundChatInterceptionAction.Cancel);

            OutboundChatInterceptionResult timeoutDefaultRes = await interceptor.InterceptAsync(CreateContext("/timeout 88888 spam", OutboundChatMessageSource.ActionBlock, mod), ct);
            _ = timeoutDefaultRes.Action.Should().Be(OutboundChatInterceptionAction.Cancel);

            OutboundChatInterceptionResult timeoutExplicitRes = await interceptor.InterceptAsync(CreateContext("/timeout 88888 120 caps", OutboundChatMessageSource.ActionBlock, mod), ct);
            _ = timeoutExplicitRes.Action.Should().Be(OutboundChatInterceptionAction.Cancel);

            OutboundChatInterceptionResult unbanRes = await interceptor.InterceptAsync(CreateContext("/unban 88888", OutboundChatMessageSource.ActionBlock, mod), ct);
            _ = unbanRes.Action.Should().Be(OutboundChatInterceptionAction.Cancel);

            OutboundChatInterceptionResult untimeoutRes = await interceptor.InterceptAsync(CreateContext("/untimeout 88888", OutboundChatMessageSource.ActionBlock, mod), ct);
            _ = untimeoutRes.Action.Should().Be(OutboundChatInterceptionAction.Cancel);

            OutboundChatInterceptionResult warnRes = await interceptor.InterceptAsync(CreateContext("/warn 88888 watch language", OutboundChatMessageSource.ActionBlock, mod), ct);
            _ = warnRes.Action.Should().Be(OutboundChatInterceptionAction.Cancel);

            OutboundChatInterceptionResult clearRes = await interceptor.InterceptAsync(CreateContext("/clear", OutboundChatMessageSource.ActionBlock, mod), ct);
            _ = clearRes.Action.Should().Be(OutboundChatInterceptionAction.Cancel);

            OutboundChatInterceptionResult deleteRes = await interceptor.InterceptAsync(CreateContext("/delete msg-123", OutboundChatMessageSource.ActionBlock, mod), ct);
            _ = deleteRes.Action.Should().Be(OutboundChatInterceptionAction.Cancel);

            IReadOnlyList<RecordedHelixRequest> banPosts = [.. server.RecordedRequests.Where(static r => r.Method == "POST" && r.Path == "/helix/moderation/bans")];
            _ = banPosts.Should().HaveCount(3);
            using (JsonDocument doc1 = JsonDocument.Parse(banPosts[0].Body))
            {
                _ = doc1.RootElement.GetProperty("data").GetProperty("user_id").GetString().Should().Be("88888");
                if (doc1.RootElement.GetProperty("data").TryGetProperty("duration", out JsonElement durationElem))
                {
                    _ = durationElem.ValueKind.Should().Be(JsonValueKind.Null);
                }

                _ = doc1.RootElement.GetProperty("data").GetProperty("reason").GetString().Should().Be("bad behavior");
            }

            using (JsonDocument doc2 = JsonDocument.Parse(banPosts[1].Body))
            {
                _ = doc2.RootElement.GetProperty("data").GetProperty("duration").GetInt32().Should().Be(600);
                _ = doc2.RootElement.GetProperty("data").GetProperty("reason").GetString().Should().Be("spam");
            }

            using (JsonDocument doc3 = JsonDocument.Parse(banPosts[2].Body))
            {
                _ = doc3.RootElement.GetProperty("data").GetProperty("duration").GetInt32().Should().Be(120);
                _ = doc3.RootElement.GetProperty("data").GetProperty("reason").GetString().Should().Be("caps");
            }

            _ = server.RecordedRequests.Where(static r => r.Method == "DELETE" && r.Path == "/helix/moderation/bans").Should().HaveCount(2);
            _ = server.CountRequests("/helix/moderation/warnings").Should().Be(1);

            IReadOnlyList<RecordedHelixRequest> chatDeletes = [.. server.RecordedRequests.Where(static r => r.Method == "DELETE" && r.Path == "/helix/moderation/chat")];
            _ = chatDeletes.Should().HaveCount(2);
            _ = chatDeletes[0].Query.ContainsKey("message_id").Should().BeFalse();
            _ = chatDeletes[1].Query["message_id"].Should().ContainSingle().Which.Should().Be("msg-123");
        }
    }

    /// <summary>
    /// Verifies live Helix redirection for announcements, shoutouts, chat settings, and shield mode commands.
    /// </summary>
    [Fact]
    [Trait("Member", "InterceptAsync")]
    public async Task InterceptAsyncRedirectsChatSettingsAnnounceShoutoutAndShieldToTwitchHelix()
    {
        TwitchHelixMockServer server = await TwitchHelixMockServer
            .StartAsync(TestContext.Current.CancellationToken)
            .ConfigureAwait(true);

        await using (server.ConfigureAwait(true))
        {
            server.RegisterStatusCode("POST", "/helix/chat/announcements", StatusCodes.Status204NoContent);
            server.RegisterStatusCode("POST", "/helix/chat/shoutouts", StatusCodes.Status204NoContent);
            server.RegisterJsonResponse("PATCH", "/helix/chat/settings", new { data = new[] { new { slow_mode = true } } });
            server.RegisterJsonResponse("PUT", "/helix/moderation/shield_mode", new { data = new[] { new { is_active = true } } });

            using TwitchSession session = CreateSession(
                server.HelixBaseUri,
                Scope.ModeratorManageAnnouncements,
                Scope.ModeratorManageShoutouts,
                Scope.ModeratorManageChatSettings,
                Scope.ModeratorManageShieldMode);
            using StubSessionProvider sessionProvider = new(session);
            TwitchOutboundChatInterceptor interceptor = new(sessionProvider);
            PlatformUserIdentity mod = new("twitch", "42", "moduser", PlatformUserDesignations.Moderator);
            CancellationToken ct = TestContext.Current.CancellationToken;

            string[] commands =
            [
                "/announce Hello world",
                "/announceblue Blue alert",
                "/announcegreen Green alert",
                "/announceorange Orange alert",
                "/announcepurple Purple alert",
                "/shoutout 99999",
                "/slow 15",
                "/slowoff",
                "/followers 1h",
                "/followersoff",
                "/subscribers",
                "/subscribersoff",
                "/emoteonly",
                "/emoteonlyoff",
                "/uniquechat",
                "/uniquechatoff",
                "/r9kbeta",
                "/r9kbetaoff",
                "/shield",
                "/shieldoff",
            ];

            foreach (string cmd in commands)
            {
                OutboundChatInterceptionResult res = await interceptor.InterceptAsync(
                    CreateContext(cmd, OutboundChatMessageSource.ActionBlock, mod),
                    ct);
                _ = res.Action.Should().Be(OutboundChatInterceptionAction.Cancel, $"command '{cmd}' should redirect cleanly");
            }

            _ = server.CountRequests("/helix/chat/announcements").Should().Be(5);
            _ = server.CountRequests("/helix/chat/shoutouts").Should().Be(1);
            _ = server.CountRequests("/helix/chat/settings").Should().Be(12);
            _ = server.CountRequests("/helix/moderation/shield_mode").Should().Be(2);

            RecordedHelixRequest announceBlue = server.RecordedRequests.Where(static r => r.Path == "/helix/chat/announcements").ElementAt(1);
            using (JsonDocument doc = JsonDocument.Parse(announceBlue.Body))
            {
                _ = doc.RootElement.GetProperty("color").GetString().Should().Be("blue");
                _ = doc.RootElement.GetProperty("message").GetString().Should().Be("Blue alert");
            }

            RecordedHelixRequest followers1h = server.RecordedRequests.Where(static r => r.Path == "/helix/chat/settings").ElementAt(2);
            using (JsonDocument doc = JsonDocument.Parse(followers1h.Body))
            {
                _ = doc.RootElement.GetProperty("follower_mode").GetBoolean().Should().BeTrue();
                _ = doc.RootElement.GetProperty("follower_mode_duration").GetInt32().Should().Be(60);
            }
        }
    }

    /// <summary>
    /// Verifies live Helix redirection for broadcaster-gated and stream commands (<c>/raid</c>, <c>/unraid</c>,
    /// <c>/commercial</c>, <c>/marker</c>, <c>/vip</c>, <c>/unvip</c>, <c>/mod</c>, <c>/unmod</c>).
    /// </summary>
    [Fact]
    [Trait("Member", "InterceptAsync")]
    public async Task InterceptAsyncRedirectsBroadcasterAndChannelCommandsToTwitchHelix()
    {
        TwitchHelixMockServer server = await TwitchHelixMockServer
            .StartAsync(TestContext.Current.CancellationToken)
            .ConfigureAwait(true);

        await using (server.ConfigureAwait(true))
        {
            server.RegisterJsonResponse("POST", "/helix/raids", new { data = new[] { new { created_at = "2026-12-01T00:00:00Z", is_mature = false } } });
            server.RegisterStatusCode("DELETE", "/helix/raids", StatusCodes.Status204NoContent);
            server.RegisterJsonResponse("POST", "/helix/channels/commercial", new { data = new[] { new { length = 30, message = "", retry_after = 480 } } });
            server.RegisterJsonResponse("POST", "/helix/streams/markers", new { data = new[] { new { id = "m1" } } });
            server.RegisterStatusCode("POST", "/helix/channels/vips", StatusCodes.Status204NoContent);
            server.RegisterStatusCode("DELETE", "/helix/channels/vips", StatusCodes.Status204NoContent);
            server.RegisterStatusCode("POST", "/helix/moderation/moderators", StatusCodes.Status204NoContent);
            server.RegisterStatusCode("DELETE", "/helix/moderation/moderators", StatusCodes.Status204NoContent);

            using TwitchSession session = CreateSession(
                server.HelixBaseUri,
                Scope.ChannelManageRaids,
                Scope.ChannelEditCommercial,
                Scope.ChannelManageBroadcast,
                Scope.ChannelManageVips,
                Scope.ChannelManageModerators);
            using StubSessionProvider sessionProvider = new(session);
            TwitchOutboundChatInterceptor interceptor = new(sessionProvider);
            PlatformUserIdentity broadcaster = new("twitch", _broadcasterId, "streamer", PlatformUserDesignations.Broadcaster);
            CancellationToken ct = TestContext.Current.CancellationToken;

            string[] commands =
            [
                "/raid 77777",
                "/unraid",
                "/commercial",
                "/marker Boss defeated!",
                "/vip 88888",
                "/unvip 88888",
                "/mod 88888",
                "/unmod 88888",
            ];

            foreach (string cmd in commands)
            {
                OutboundChatInterceptionResult res = await interceptor.InterceptAsync(
                    CreateContext(cmd, OutboundChatMessageSource.ActionBlock, broadcaster),
                    ct);
                _ = res.Action.Should().Be(OutboundChatInterceptionAction.Cancel, $"command '{cmd}' should redirect cleanly");
            }

            _ = server.RecordedRequests.Where(static r => r.Method == "POST" && r.Path == "/helix/raids").Should().ContainSingle();
            _ = server.RecordedRequests.Where(static r => r.Method == "DELETE" && r.Path == "/helix/raids").Should().ContainSingle();
            _ = server.CountRequests("/helix/channels/commercial").Should().Be(1);
            _ = server.CountRequests("/helix/streams/markers").Should().Be(1);
            _ = server.RecordedRequests.Where(static r => r.Method == "POST" && r.Path == "/helix/channels/vips").Should().ContainSingle();
            _ = server.RecordedRequests.Where(static r => r.Method == "DELETE" && r.Path == "/helix/channels/vips").Should().ContainSingle();
            _ = server.RecordedRequests.Where(static r => r.Method == "POST" && r.Path == "/helix/moderation/moderators").Should().ContainSingle();
            _ = server.RecordedRequests.Where(static r => r.Method == "DELETE" && r.Path == "/helix/moderation/moderators").Should().ContainSingle();

            RecordedHelixRequest commercialReq = server.RecordedRequests.Single(static r => r.Path == "/helix/channels/commercial");
            using JsonDocument doc = JsonDocument.Parse(commercialReq.Body);
            _ = doc.RootElement.GetProperty("length").GetInt32().Should().Be(30);
        }
    }

    #endregion LiveHelixRedirects

    #region Private Helpers

    /// <summary>
    /// Creates an <see cref="OutboundChatInterceptionContext"/> for testing.
    /// </summary>
    private static OutboundChatInterceptionContext CreateContext(
        string message,
        OutboundChatMessageSource source,
        PlatformUserIdentity? actor,
        bool isSimulcasting = false,
        bool isSinglePlatformTarget = true,
        bool isDryRun = false)
    {
        Guid workspaceId = Guid.CreateVersion7();
        OutboundChatMessage original = new(
            workspaceId,
            "twitch",
            _broadcasterId,
            message,
            Source: source,
            TriggeringActor: actor);

        return new OutboundChatInterceptionContext(
            workspaceId,
            "twitch",
            _broadcasterId,
            message,
            original,
            isSimulcasting,
            isSinglePlatformTarget,
            isDryRun);
    }

    /// <summary>
    /// Creates a user-scoped <see cref="TwitchSession"/> configured for <paramref name="helixBaseUri"/>.
    /// </summary>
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

    #region Test Stubs

    /// <summary>
    /// Stub <see cref="ITwitchWorkspaceSessionProvider"/> returning a deterministic lease.
    /// </summary>
    private sealed class StubSessionProvider(TwitchSession session) : ITwitchWorkspaceSessionProvider, IDisposable
    {
        private readonly TwitchWorkspaceSessionLease _lease = new(session, _broadcasterId, "streamer", ownsSession: false);

        /// <inheritdoc/>
        public ValueTask<TwitchWorkspaceSessionLease?> GetSessionAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<TwitchWorkspaceSessionLease?>(this._lease);

        /// <inheritdoc/>
        public void Dispose() => this._lease.Dispose();
    }

    /// <summary>
    /// Stub <see cref="ITwitchWorkspaceSessionProvider"/> returning <see langword="null"/>.
    /// </summary>
    private sealed class NullSessionProvider : ITwitchWorkspaceSessionProvider
    {
        /// <inheritdoc/>
        public ValueTask<TwitchWorkspaceSessionLease?> GetSessionAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<TwitchWorkspaceSessionLease?>(null);
    }

    /// <summary>
    /// Stub <see cref="ITwitchWorkspaceSessionProvider"/> counting acquisition attempts.
    /// </summary>
    private sealed class CountingSessionProvider : ITwitchWorkspaceSessionProvider
    {
        /// <summary>Gets the number of session lookups.</summary>
        public int CallCount { get; private set; }

        /// <inheritdoc/>
        public ValueTask<TwitchWorkspaceSessionLease?> GetSessionAsync(Guid workspaceId, CancellationToken cancellationToken = default)
        {
            this.CallCount++;
            return ValueTask.FromResult<TwitchWorkspaceSessionLease?>(null);
        }
    }

    /// <summary>
    /// Stub <see cref="IPermissionService"/> returning a fixed evaluation decision.
    /// </summary>
    private sealed class StubPermissionService(bool isAllowed, string? denyReason = null) : IPermissionService
    {
        /// <summary>Gets all evaluated permission keys.</summary>
        public List<string> EvaluatedKeys { get; } = [];

        /// <inheritdoc/>
        public ValueTask<PermissionEvaluationResult> EvaluateAsync(
            Guid workspaceId,
            PlatformUserIdentity actor,
            string permissionKey,
            CancellationToken cancellationToken = default)
        {
            this.EvaluatedKeys.Add(permissionKey);
            return ValueTask.FromResult(new PermissionEvaluationResult(
                isAllowed,
                isAllowed ? PermissionState.Allow : PermissionState.Deny,
                denyReason ?? (isAllowed ? "Allowed" : "Denied")));
        }

        /// <inheritdoc/>
        public ValueTask<bool> IsAllowedAsync(Guid workspaceId, PlatformUserIdentity actor, string permissionKey, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(isAllowed);

        /// <inheritdoc/>
        public ValueTask<WorkspaceResourceQuotas> GetEffectiveResourceQuotasAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(WorkspaceResourceQuotas.DefaultBaseline);

        /// <inheritdoc/>
        public ValueTask InvalidateWorkspaceAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.CompletedTask;

        /// <inheritdoc/>
        public ValueTask InvalidateGlobalAsync(CancellationToken cancellationToken = default) =>
            ValueTask.CompletedTask;

        /// <inheritdoc/>
        public ValueTask<PermissionAuditBreakdown> ExplainWorkspacePermissionAsync(Guid workspaceId, string permissionKey, bool viewerIsRootOrGlobalAdmin = true, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<PermissionAuditBreakdown>> ExplainWorkspacePermissionsAsync(Guid workspaceId, bool viewerIsRootOrGlobalAdmin = true, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<PermissionAuditBreakdown> ExplainUserPermissionAsync(Guid workspaceId, PlatformUserIdentity actor, string permissionKey, bool viewerIsRootOrGlobalAdmin = false, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<PermissionAuditBreakdown>> ExplainUserPermissionsAsync(Guid workspaceId, PlatformUserIdentity actor, bool viewerIsRootOrGlobalAdmin = false, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }

    #endregion Test Stubs
}
