/*
 * This file is part of StreamActions.
 * Copyright © 2019-2027 StreamActions Team (streamactions.github.io)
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
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using StreamActions.Abstractions.Actions;
using StreamActions.Abstractions.Storage;
using StreamActions.Discord.RateLimiting;
using StreamActions.Discord.UI.Abstractions;
using StreamActions.Discord.UI.Actions;
using StreamActions.Discord.UI.Plugins;
using StreamActions.Discord.UI.Services;
using StreamActions.Discord.UI.Tests.TestDoubles;
using Xunit;

namespace StreamActions.Discord.UI.Tests.Actions;

/// <summary>
/// Offline unit and Kestrel REST tests covering all 11 Discord guild triggers in
/// <see cref="DiscordActionBlockTriggerProvider"/> and all 13 <see cref="IPlatformActionHandler"/>s in
/// <see cref="DiscordActionBlockCatalogFactory"/>.
/// </summary>
public sealed class DiscordActionsAndTriggersTests
{
    #region DiscordActionBlockTriggerProvider

    [Fact]
    [Trait("Member", nameof(DiscordActionBlockTriggerProvider.GetTriggers))]
    public void TriggerProviderReturnsAllElevenDiscordGuildTriggersWithOutputSchemas()
    {
        DiscordActionBlockTriggerProvider provider = new();
        IReadOnlyList<ITriggerDescriptor> triggers = provider.GetTriggers();

        _ = triggers.Should().HaveCount(11);
        _ = triggers.Select(t => t.TriggerId).Should().BeEquivalentTo(
        [
            DiscordTriggerIds.MessageEdited,
            DiscordTriggerIds.MessageDeleted,
            DiscordTriggerIds.MessageBulkDeleted,
            DiscordTriggerIds.MemberJoined,
            DiscordTriggerIds.MemberLeft,
            DiscordTriggerIds.MemberRoleChanged,
            DiscordTriggerIds.ReactionAdded,
            DiscordTriggerIds.ReactionRemoved,
            DiscordTriggerIds.ThreadCreated,
            DiscordTriggerIds.VoiceStateUpdated,
            DiscordTriggerIds.AutoModExecuted,
        ]);

        foreach (ITriggerDescriptor trigger in triggers)
        {
            _ = trigger.PlatformId.Should().Be("discord");
            _ = trigger.CategoryPath.Should().NotBeEmpty();
            _ = trigger.OutputParameters.Should().NotBeEmpty();
        }
    }

    #endregion DiscordActionBlockTriggerProvider

    #region DiscordActionBlockCatalogFactory

    [Fact]
    [Trait("Member", nameof(DiscordActionBlockCatalogFactory.CreateDefaultActions))]
    public async Task AllThirteenActionHandlersSupportDryRunAndLiveKestrelExecution()
    {
        Guid workspaceId = Guid.NewGuid();
        const string guildId = "111111111111111111";
        const string channelId = "222222222222222222";
        const string userId = "333333333333333333";
        const string roleId = "444444444444444444";
        const string webhookId = "555555555555555555";

        KestrelMockServer mock = await KestrelMockServer.StartAsync(async context =>
        {
            string path = context.Request.Path.Value ?? string.Empty;
            if (path.Contains("/guilds/", StringComparison.Ordinal) && path.EndsWith("/webhooks", StringComparison.Ordinal))
            {
                await KestrelMockServer.WriteJsonAsync(context, 200, new[]
                {
                    new { id = webhookId, guild_id = guildId, channel_id = channelId, name = "GuildHook", token = "hook-tok" },
                }).ConfigureAwait(false);
                return;
            }

            if (path.Contains("/webhooks/", StringComparison.Ordinal))
            {
                await KestrelMockServer.WriteJsonAsync(context, 200, new { id = "99001", channel_id = channelId, content = "hooked" }).ConfigureAwait(false);
                return;
            }

            if (path.Contains("/messages", StringComparison.Ordinal) && context.Request.Method == "POST" && !path.Contains("bulk-delete", StringComparison.Ordinal))
            {
                await KestrelMockServer.WriteJsonAsync(context, 200, new { id = "88001", channel_id = channelId, content = "embed" }).ConfigureAwait(false);
                return;
            }

            if (path.Contains("/members/", StringComparison.Ordinal) && context.Request.Method == "PATCH")
            {
                await KestrelMockServer.WriteJsonAsync(context, 200, new { user = new { id = userId } }).ConfigureAwait(false);
                return;
            }

            if (path.Contains("/channels/", StringComparison.Ordinal) && context.Request.Method == "PATCH")
            {
                await KestrelMockServer.WriteJsonAsync(context, 200, new { id = channelId, type = 0, name = "general-updated", rate_limit_per_user = 10 }).ConfigureAwait(false);
                return;
            }

            context.Response.StatusCode = 204;
        });

        await using (mock.ConfigureAwait(false))
        {
            FakeTimeProvider clock = new(new DateTimeOffset(2026, 6, 15, 12, 0, 0, TimeSpan.Zero));
            InMemoryWorkspaceKeyValueStore kvStore = new();
            StubPermissionService permissions = new();
            StubPlatformSessionCredentialProvider credentials = new();
            credentials.SetDiscordBotCredentials(workspaceId, guildId, "bot-tok", "999000111222333444");

            DiscordRateLimiter rateLimiter = new(new DiscordRateLimitOptions { TimeProvider = clock });
            DiscordWorkspaceSessionProvider sessionProvider = new(
                credentials,
                rateLimiter,
                permissions,
                new DiscordOAuthEndpointOptions { ApiBaseUri = mock.BaseUri },
                timeProvider: clock);

            ServiceCollection services = new();
            _ = services.AddSingleton<IDiscordWorkspaceSessionProvider>(sessionProvider);
            _ = services.AddSingleton<IWorkspaceKeyValueStore>(kvStore);
            _ = services.AddSingleton<DiscordWebhookGuardService>();
            using ServiceProvider serviceProvider = services.BuildServiceProvider();

            IReadOnlyDictionary<string, IPlatformActionHandler> handlers = DiscordActionBlockCatalogFactory
                .CreateDefaultActions()
                .ToDictionary(a => a.ActionId, StringComparer.OrdinalIgnoreCase);

            _ = handlers.Should().HaveCount(13);

            Dictionary<string, IReadOnlyDictionary<string, string>> sampleInputs = new(StringComparer.OrdinalIgnoreCase)
            {
                ["discord.send_embed"] = new Dictionary<string, string>
                {
                    ["channelId"] = channelId,
                    ["title"] = "Alert",
                    ["description"] = "Stream started!",
                    ["color"] = "#5865F2",
                    ["content"] = "Ping",
                    ["footer"] = "StreamActions",
                },
                ["discord.reply_interaction"] = new Dictionary<string, string>
                {
                    ["interactionToken"] = "tok-int-1",
                    ["content"] = "Done!",
                    ["ephemeral"] = "true",
                    ["mode"] = "followup",
                },
                ["discord.timeout_member"] = new Dictionary<string, string>
                {
                    ["userId"] = userId,
                    ["durationSeconds"] = "120",
                    ["reason"] = "Spam",
                },
                ["discord.kick_member"] = new Dictionary<string, string>
                {
                    ["userId"] = userId,
                    ["reason"] = "Rule violation",
                },
                ["discord.ban_member"] = new Dictionary<string, string>
                {
                    ["userId"] = userId,
                    ["deleteMessageSeconds"] = "600",
                    ["reason"] = "Severe",
                },
                ["discord.unban_member"] = new Dictionary<string, string>
                {
                    ["userId"] = userId,
                    ["reason"] = "Appeal approved",
                },
                ["discord.purge_messages"] = new Dictionary<string, string>
                {
                    ["channelId"] = channelId,
                    ["messageIds"] = "7001,7002",
                    ["reason"] = "Cleanup",
                },
                ["discord.set_slowmode"] = new Dictionary<string, string>
                {
                    ["channelId"] = channelId,
                    ["seconds"] = "10",
                    ["reason"] = "Raid cooldown",
                },
                ["discord.manage_channel"] = new Dictionary<string, string>
                {
                    ["channelId"] = channelId,
                    ["name"] = "general-updated",
                    ["topic"] = "Welcome!",
                    ["rateLimitPerUser"] = "10",
                    ["nsfw"] = "false",
                    ["reason"] = "Rebrand",
                },
                ["discord.add_role"] = new Dictionary<string, string>
                {
                    ["userId"] = userId,
                    ["roleId"] = roleId,
                    ["reason"] = "Promoted",
                },
                ["discord.remove_role"] = new Dictionary<string, string>
                {
                    ["userId"] = userId,
                    ["roleId"] = roleId,
                    ["reason"] = "Demoted",
                },
                ["discord.temp_role"] = new Dictionary<string, string>
                {
                    ["userId"] = userId,
                    ["roleId"] = roleId,
                    ["durationSeconds"] = "1800",
                    ["reason"] = "VIP trial",
                },
                ["discord.send_webhook"] = new Dictionary<string, string>
                {
                    ["webhookId"] = webhookId,
                    ["webhookToken"] = "hook-tok",
                    ["content"] = "Webhook announcement",
                    ["username"] = "Announcer",
                },
            };

            // 1. DryRun pass: every handler returns preview without HTTP traffic
            StubActionExecutionContext dryCtx = new(workspaceId, dryRun: true, serviceProvider, clock);
            foreach ((string actionId, IPlatformActionHandler handler) in handlers)
            {
                _ = handler.Parameters.Should().NotBeNull();
                string? output = await handler.ExecuteAsync(dryCtx, sampleInputs[actionId], TestContext.Current.CancellationToken);
                _ = output.Should().StartWith("[DryRun]");
            }

            _ = mock.CapturedRequests.Should().BeEmpty();

            // 2. Live execution pass against Kestrel HTTP endpoints
            StubActionExecutionContext liveCtx = new(workspaceId, dryRun: false, serviceProvider, clock);
            foreach ((string actionId, IPlatformActionHandler handler) in handlers)
            {
                string? output = await handler.ExecuteAsync(liveCtx, sampleInputs[actionId], TestContext.Current.CancellationToken);
                _ = output.Should().NotBeNull();
            }

            // Verify temporary role expiration was persisted in KV store
            IReadOnlyList<string> tempRoleKeys = await kvStore.GetKeysAsync(
                workspaceId,
                DiscordActionBlockCatalogFactory.TempRolesTable,
                DiscordActionBlockCatalogFactory.TempRolesSection,
                TestContext.Current.CancellationToken);
            _ = tempRoleKeys.Should().Contain($"{userId}:{roleId}");

            // Verify REST endpoints hit
            _ = mock.CapturedRequests.Should().Contain(r => r.Method == "POST" && r.PathAndQuery.Contains($"/channels/{channelId}/messages", StringComparison.Ordinal));
            _ = mock.CapturedRequests.Should().Contain(r => r.Method == "POST" && r.PathAndQuery.Contains("/messages/bulk-delete", StringComparison.Ordinal));
            _ = mock.CapturedRequests.Should().Contain(r => r.Method == "DELETE" && r.PathAndQuery.Contains($"/guilds/{guildId}/members/{userId}", StringComparison.Ordinal));
            _ = mock.CapturedRequests.Should().Contain(r => r.Method == "PUT" && r.PathAndQuery.Contains($"/guilds/{guildId}/members/{userId}/roles/{roleId}", StringComparison.Ordinal));
            _ = mock.CapturedRequests.Should().Contain(r => r.Method == "POST" && r.PathAndQuery.Contains($"/webhooks/{webhookId}/hook-tok", StringComparison.Ordinal));
        }
    }

    #endregion DiscordActionBlockCatalogFactory
}
