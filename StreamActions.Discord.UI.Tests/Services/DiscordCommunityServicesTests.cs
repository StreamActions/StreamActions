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
using Microsoft.Extensions.Time.Testing;
using StreamActions.Abstractions.Permissions;
using StreamActions.Abstractions.Platforms;
using StreamActions.Discord.Gateway.Events;
using StreamActions.Discord.Interactions;
using StreamActions.Discord.Models;
using StreamActions.Discord.Permissions;
using StreamActions.Discord.RateLimiting;
using StreamActions.Discord.UI.Abstractions;
using StreamActions.Discord.UI.Actions;
using StreamActions.Discord.UI.Plugins;
using StreamActions.Discord.UI.Services;
using StreamActions.Discord.UI.Tests.TestDoubles;
using System.Text.Json;
using Xunit;

namespace StreamActions.Discord.UI.Tests.Services;

/// <summary>
/// Offline unit and Kestrel tests covering <see cref="DiscordRoleMappingService"/>,
/// <see cref="DiscordSlashCommandSyncService"/>, <see cref="DiscordInteractionRouterService"/>,
/// <see cref="DiscordRolePanelService"/>, <see cref="DiscordCommunityAutomationService"/>,
/// <see cref="DiscordWebhookGuardService"/>, <see cref="DiscordMessageCacheService"/>, and
/// <see cref="DiscordAuditLogService"/>.
/// </summary>
public sealed class DiscordCommunityServicesTests
{
    private static readonly string[] _botRoles = ["4100"];
    private static readonly string[] _memberRoles = ["4001"];

    #region Helper Factories

    private static DiscordWorkspaceSessionProvider CreateSessionProvider(
        Guid workspaceId,
        Uri baseUri,
        StubPlatformSessionCredentialProvider? creds = null,
        StubPermissionService? perms = null,
        TimeProvider? clock = null)
    {
        StubPlatformSessionCredentialProvider credProvider = creds ?? new StubPlatformSessionCredentialProvider();
        credProvider.SetDiscordBotCredentials(workspaceId, "111111111111111111", "bot-tok", "999000111222333444");

        return new DiscordWorkspaceSessionProvider(
            credProvider,
            new DiscordRateLimiter(new DiscordRateLimitOptions { TimeProvider = clock ?? TimeProvider.System }),
            perms ?? new StubPermissionService(),
            new DiscordOAuthEndpointOptions { ApiBaseUri = baseUri },
            httpClientFactory: null,
            explicitHttpClient: null,
            timeProvider: clock);
    }

    #endregion Helper Factories

    #region DiscordRoleMappingService

    [Fact]
    [Trait("Member", nameof(DiscordRoleMappingService.SyncMemberDesignationsAsync))]
    public async Task RoleMappingMapsRoleIdsBitfieldsAndPersistsRosterEntryWithHierarchyCheck()
    {
        Guid workspaceId = Guid.NewGuid();
        InMemoryWorkspaceKeyValueStore kvStore = new();
        InMemoryPlatformRoleRosterSync roster = new();
        DiscordRoleMappingService service = new(kvStore, roster);

        DiscordRoleMappingConfig config = new(
            [
                new DiscordRoleMappingEntry("1001", "Mods", PlatformUserDesignations.Moderator),
                new DiscordRoleMappingEntry("1002", "VIPs", PlatformUserDesignations.Vip),
                new DiscordRoleMappingEntry("1003", "Subs", PlatformUserDesignations.Subscriber),
                new DiscordRoleMappingEntry("1004", "Owner", PlatformUserDesignations.Broadcaster),
            ],
            MapAdminToBroadcaster: true,
            MapModPermissionsToModerator: true);
        await service.SaveConfigAsync(workspaceId, config, TestContext.Current.CancellationToken);

        PlatformUserDesignations fromRoles = DiscordRoleMappingService.MapToDesignations(config, ["1002", "1003"], DiscordPermissions.None);
        _ = fromRoles.HasFlag(PlatformUserDesignations.Vip).Should().BeTrue();
        _ = fromRoles.HasFlag(PlatformUserDesignations.Subscriber).Should().BeTrue();

        PlatformUserDesignations fromModPerms = DiscordRoleMappingService.MapToDesignations(config, null, DiscordPermissions.ModerateMembers);
        _ = fromModPerms.HasFlag(PlatformUserDesignations.Moderator).Should().BeTrue();

        PlatformUserDesignations persisted = await service.SyncMemberDesignationsAsync(
            workspaceId,
            "333333333333333333",
            "adminuser",
            memberRoleIds: ["1001"],
            memberPermissions: DiscordPermissions.Administrator,
            isGuildOwner: false,
            cancellationToken: TestContext.Current.CancellationToken);

        _ = persisted.HasFlag(PlatformUserDesignations.Broadcaster).Should().BeTrue();
        _ = persisted.HasFlag(PlatformUserDesignations.Moderator).Should().BeTrue();

        IReadOnlyList<PlatformRoleRosterEntry> entries = await roster.GetRosterAsync(workspaceId, "discord", TestContext.Current.CancellationToken);
        _ = entries.Should().ContainSingle(e => e.PlatformUserId == "333333333333333333" && e.Designations == persisted);

        IReadOnlyList<DiscordRole> hierarchyRoles =
        [
            new DiscordRole { Id = "4001", Name = "Sub", Position = 3, Managed = false },
            new DiscordRole { Id = "4099", Name = "Managed", Position = 3, Managed = true },
            new DiscordRole { Id = "4100", Name = "Bot", Position = 6, Managed = true, Permissions = DiscordPermissions.ManageRoles },
        ];
        _ = DiscordRoleMappingService.CanManageTargetRole(hierarchyRoles, ["4100"], "4001").Should().BeTrue();
        _ = DiscordRoleMappingService.CanManageTargetRole(hierarchyRoles, ["4100"], "4099").Should().BeFalse();
    }

    #endregion DiscordRoleMappingService

    #region DiscordSlashCommandSyncService & DiscordInteractionRouterService

    [Fact]
    [Trait("Member", nameof(DiscordSlashCommandSyncService.SyncGuildCommandsAsync))]
    public async Task SlashCommandSyncMergesBridgeAndStandaloneCommandsViaBulkOverwrite()
    {
        string? capturedPayload = null;
        KestrelMockServer mock = await KestrelMockServer.StartAsync(async context =>
        {
            if (context.Request.Method == "PUT" && context.Request.Path.Value!.EndsWith("/commands", StringComparison.Ordinal))
            {
                capturedPayload = context.Items["CapturedBody"]?.ToString();
                await KestrelMockServer.WriteJsonAsync(context, 200, new[]
                {
                    new { id = "71001", application_id = "999000111222333444", name = "dice", description = "Roll dice" },
                    new { id = "71002", application_id = "999000111222333444", name = "shoutout", description = "Custom command: shoutout" },
                }).ConfigureAwait(false);
                return;
            }

            context.Response.StatusCode = 404;
        });

        await using (mock.ConfigureAwait(false))
        {
            Guid workspaceId = Guid.NewGuid();
            InMemoryWorkspaceKeyValueStore kvStore = new();
            DiscordWorkspaceSessionProvider sessionProvider = CreateSessionProvider(workspaceId, mock.BaseUri);
            StubPlatformEngagementBridge bridge = new()
            {
                Commands =
                [
                    new PlatformSlashCommandDescriptor(Guid.NewGuid(), "!shoutout", IsEnabled: true, AllowedPlatforms: ["discord"]),
                    new PlatformSlashCommandDescriptor(Guid.NewGuid(), "!twitchonly", IsEnabled: true, AllowedPlatforms: ["twitch"]),
                ],
            };

            DiscordSlashCommandSyncService syncService = new(kvStore, sessionProvider, bridge);
            await syncService.SaveStandaloneCommandsAsync(
                workspaceId,
                [
                    new DiscordSlashCommandDefinition(
                        Name: "Dice!",
                        Description: "Roll dice",
                        IsEnabled: true,
                        IsEphemeral: true,
                        ActionBlockTriggerId: "discord.slash.dice",
                        Options:
                        [
                            new DiscordSlashCommandOptionDefinition(
                                Name: "sides",
                                Description: "Sides count",
                                OptionType: DiscordApplicationCommandOption.DiscordApplicationCommandOptionTypes.Integer,
                                IsRequired: true,
                                EnableAutocomplete: true),
                        ]),
                ],
                TestContext.Current.CancellationToken);

            IReadOnlyList<DiscordApplicationCommand> synced = await syncService.SyncGuildCommandsAsync(workspaceId, TestContext.Current.CancellationToken);
            _ = synced.Should().HaveCount(2);
            _ = capturedPayload.Should().Contain("\"name\":\"dice\"");
            _ = capturedPayload.Should().Contain("\"name\":\"shoutout\"");
            _ = capturedPayload.Should().NotContain("twitchonly");
        }
    }

    [Fact]
    [Trait("Member", nameof(DiscordInteractionRouterService.HandleInteractionAsync))]
    public async Task InteractionRouterHandlesPingAutocompleteDeferredSlashAndEngagementComponents()
    {
        List<string> interactionBodies = [];
        KestrelMockServer mock = await KestrelMockServer.StartAsync(async context =>
        {
            string body = context.Items["CapturedBody"]?.ToString() ?? string.Empty;
            string path = context.Request.Path.Value ?? string.Empty;
            if (!string.IsNullOrEmpty(body))
            {
                interactionBodies.Add($"{context.Request.Method} {path} -> {body}");
            }

            if (path.Contains("/messages/@original", StringComparison.Ordinal) || path.Contains("/webhooks/", StringComparison.Ordinal))
            {
                await KestrelMockServer.WriteJsonAsync(context, 200, new { id = "88001", content = "ok" }).ConfigureAwait(false);
                return;
            }

            context.Response.StatusCode = 204;
        });

        await using (mock.ConfigureAwait(false))
        {
            Guid workspaceId = Guid.NewGuid();
            FakeTimeProvider clock = new(new DateTimeOffset(2026, 6, 15, 12, 0, 0, TimeSpan.Zero));
            InMemoryWorkspaceKeyValueStore kvStore = new();
            InMemoryPlatformRoleRosterSync roster = new();
            DiscordWorkspaceSessionProvider sessionProvider = CreateSessionProvider(workspaceId, mock.BaseUri, clock: clock);
            StubPlatformEngagementBridge engagementBridge = new();
            TestCommandDispatcher commandDispatcher = new();
            DiscordSlashCommandSyncService slashSync = new(kvStore, sessionProvider, engagementBridge);
            await slashSync.SaveStandaloneCommandsAsync(
                workspaceId,
                [
                    new DiscordSlashCommandDefinition(
                        Name: "clipit",
                        Description: "Create highlight",
                        IsEnabled: true,
                        IsEphemeral: true,
                        ActionBlockTriggerId: "discord.slash.clipit"),
                ],
                TestContext.Current.CancellationToken);

            DiscordRoleMappingService roleMapping = new(kvStore, roster);
            DiscordRolePanelService rolePanel = new(kvStore, sessionProvider);
            DiscordInteractionRouterService router = new(
                slashSync,
                rolePanel,
                sessionProvider,
                roleMapping,
                engagementBridge,
                commandDispatcher,
                autocompleteProvider: (_, _, _) => ValueTask.FromResult<IReadOnlyList<DiscordApplicationCommandOptionChoice>>(
                    [new DiscordApplicationCommandOptionChoice { Name = "Choice A", Value = "a" }]),
                triggerHandler: (_, key, _, _) => ValueTask.FromResult<string?>($"Triggered {key}"),
                timeProvider: clock);

            // 1. Ping -> Pong
            await router.HandleInteractionAsync(
                workspaceId,
                new DiscordInteraction { Id = "1", ApplicationId = "999", Token = "t1", Type = DiscordInteraction.DiscordInteractionTypes.Ping },
                TestContext.Current.CancellationToken);

            // 2. Autocomplete
            await router.HandleInteractionAsync(
                workspaceId,
                new DiscordInteraction
                {
                    Id = "2",
                    ApplicationId = "999",
                    Token = "t2",
                    Type = DiscordInteraction.DiscordInteractionTypes.ApplicationCommandAutocomplete,
                    Data = new DiscordInteractionData { Name = "clipit" },
                },
                TestContext.Current.CancellationToken);

            // 3. Application Command -> Defer + Edit Original
            await router.HandleInteractionAsync(
                workspaceId,
                new DiscordInteraction
                {
                    Id = "3",
                    ApplicationId = "999",
                    Token = "t3",
                    Type = DiscordInteraction.DiscordInteractionTypes.ApplicationCommand,
                    Data = new DiscordInteractionData { Name = "clipit" },
                    Member = new DiscordGuildMember { User = new DiscordUser { Id = "333", Username = "viewer1" } },
                },
                TestContext.Current.CancellationToken);

            // 4. Engagement buttons: Queue Join, Raffle Enter, Poll Vote, Loyalty Redeem
            string[] customIds =
            [
                $"{DiscordInteractionRouterService.QueueJoinPrefix}:{Guid.NewGuid():N}",
                $"{DiscordInteractionRouterService.RaffleEnterPrefix}:{Guid.NewGuid():N}",
                $"{DiscordInteractionRouterService.PollVotePrefix}:{Guid.NewGuid():N}:{Guid.NewGuid():N}",
                $"{DiscordInteractionRouterService.StoreRedeemPrefix}:vip-badge",
            ];

            foreach (string cid in customIds)
            {
                await router.HandleInteractionAsync(
                    workspaceId,
                    new DiscordInteraction
                    {
                        Id = "4",
                        ApplicationId = "999",
                        Token = "t4",
                        ChannelId = "222222222222222222",
                        Type = DiscordInteraction.DiscordInteractionTypes.MessageComponent,
                        Data = new DiscordInteractionData { CustomId = cid },
                        Member = new DiscordGuildMember { User = new DiscordUser { Id = "333", Username = "viewer1", GlobalName = "Viewer One" } },
                        Message = new DiscordMessage { Id = "88001", Embeds = [new DiscordEmbed { Title = "Event" }] },
                    },
                    TestContext.Current.CancellationToken);
            }

            _ = engagementBridge.Calls.Should().Contain(c => c.StartsWith("JoinQueue:333", StringComparison.Ordinal));
            _ = engagementBridge.Calls.Should().Contain(c => c.StartsWith("EnterRaffle:333", StringComparison.Ordinal));
            _ = engagementBridge.Calls.Should().Contain(c => c.StartsWith("CastPollVote:333", StringComparison.Ordinal));
            _ = engagementBridge.Calls.Should().Contain("Redeem:333:vip-badge");

            // 5. Unlinked user receives ephemeral account-linking prompt
            engagementBridge.ResolvedViewerProfileId = null;
            await router.HandleInteractionAsync(
                workspaceId,
                new DiscordInteraction
                {
                    Id = "5",
                    ApplicationId = "999",
                    Token = "t5",
                    Type = DiscordInteraction.DiscordInteractionTypes.MessageComponent,
                    Data = new DiscordInteractionData { CustomId = $"{DiscordInteractionRouterService.QueueLeavePrefix}primary" },
                    Member = new DiscordGuildMember { User = new DiscordUser { Id = "9999", Username = "unlinked" } },
                },
                TestContext.Current.CancellationToken);

            _ = interactionBodies.Should().Contain(b => b.Contains("\"type\":5", StringComparison.Ordinal));
            _ = interactionBodies.Should().Contain(b => b.Contains("Triggered discord.slash.clipit", StringComparison.Ordinal));
            _ = interactionBodies.Should().Contain(b => b.Contains("link your Discord account", StringComparison.Ordinal));
        }
    }

    [Fact]
    [Trait("Member", nameof(DiscordInteractionRouterService.HandleInteractionAsync))]
    public async Task InteractionRouterHandlesTemplatesCommandDispatcherAutocompleteOptionsAndUnknownComponents()
    {
        List<string> interactionBodies = [];
        KestrelMockServer mock = await KestrelMockServer.StartAsync(async context =>
        {
            string body = context.Items["CapturedBody"]?.ToString() ?? string.Empty;
            if (!string.IsNullOrEmpty(body))
            {
                interactionBodies.Add(body);
            }

            if (context.Request.Path.Value!.Contains("/messages/@original", StringComparison.Ordinal) || context.Request.Path.Value.Contains("/webhooks/", StringComparison.Ordinal))
            {
                await KestrelMockServer.WriteJsonAsync(context, 200, new { id = "88002", content = "ok" }).ConfigureAwait(false);
                return;
            }

            context.Response.StatusCode = 204;
        });

        await using (mock.ConfigureAwait(false))
        {
            Guid workspaceId = Guid.NewGuid();
            InMemoryWorkspaceKeyValueStore kvStore = new();
            InMemoryPlatformRoleRosterSync roster = new();
            DiscordWorkspaceSessionProvider sessionProvider = CreateSessionProvider(workspaceId, mock.BaseUri);
            StubPlatformEngagementBridge engagementBridge = new();
            TestCommandDispatcher commandDispatcher = new();
            DiscordSlashCommandSyncService slashSync = new(kvStore, sessionProvider, engagementBridge);
            await slashSync.SaveStandaloneCommandsAsync(
                workspaceId,
                [
                    new DiscordSlashCommandDefinition(
                        Name: "greet",
                        Description: "Greet user",
                        IsEnabled: true,
                        IsEphemeral: false,
                        ResponseTemplate: "Hello {user} in {channel}: {target}",
                        Options:
                        [
                            new DiscordSlashCommandOptionDefinition(
                                Name: "target",
                                Description: "Target name",
                                OptionType: DiscordApplicationCommandOption.DiscordApplicationCommandOptionTypes.String,
                                EnableAutocomplete: true),
                        ]),
                    new DiscordSlashCommandDefinition(
                        Name: "customcmd",
                        Description: "Dispatch command",
                        IsEnabled: true),
                ],
                TestContext.Current.CancellationToken);

            DiscordRoleMappingService roleMapping = new(kvStore, roster);
            DiscordRolePanelService rolePanel = new(kvStore, sessionProvider);
            DiscordInteractionRouterService router = new(
                slashSync,
                rolePanel,
                sessionProvider,
                roleMapping,
                engagementBridge,
                commandDispatcher);

            // Autocomplete with focused option
            await router.HandleInteractionAsync(
                workspaceId,
                new DiscordInteraction
                {
                    Id = "700000000000000010",
                    ApplicationId = "999",
                    Token = "t-auto",
                    Type = DiscordInteraction.DiscordInteractionTypes.ApplicationCommandAutocomplete,
                    Data = new DiscordInteractionData
                    {
                        Name = "greet",
                        Options =
                        [
                            new DiscordInteractionDataOption
                            {
                                Name = "target",
                                Focused = true,
                                Value = JsonSerializer.SerializeToElement("ali"),
                            },
                        ],
                    },
                },
                TestContext.Current.CancellationToken);

            // Template slash command
            await router.HandleInteractionAsync(
                workspaceId,
                new DiscordInteraction
                {
                    Id = "700000000000000011",
                    ApplicationId = "999",
                    Token = "t-greet",
                    ChannelId = "222222222222222222",
                    Type = DiscordInteraction.DiscordInteractionTypes.ApplicationCommand,
                    Data = new DiscordInteractionData
                    {
                        Name = "greet",
                        Options =
                        [
                            new DiscordInteractionDataOption
                            {
                                Name = "target",
                                Value = JsonSerializer.SerializeToElement("Alice"),
                            },
                        ],
                    },
                    Member = new DiscordGuildMember { User = new DiscordUser { Id = "333", Username = "viewer1" } },
                },
                TestContext.Current.CancellationToken);

            // Command dispatcher slash command
            await router.HandleInteractionAsync(
                workspaceId,
                new DiscordInteraction
                {
                    Id = "700000000000000012",
                    ApplicationId = "999",
                    Token = "t-cmd",
                    ChannelId = "222222222222222222",
                    Type = DiscordInteraction.DiscordInteractionTypes.ApplicationCommand,
                    Data = new DiscordInteractionData { Name = "customcmd" },
                    Member = new DiscordGuildMember { User = new DiscordUser { Id = "333", Username = "viewer1" } },
                },
                TestContext.Current.CancellationToken);

            // Unknown component custom ID triggers ephemeral followup
            await router.HandleInteractionAsync(
                workspaceId,
                new DiscordInteraction
                {
                    Id = "700000000000000013",
                    ApplicationId = "999",
                    Token = "t-unk",
                    Type = DiscordInteraction.DiscordInteractionTypes.MessageComponent,
                    Data = new DiscordInteractionData { CustomId = "sa:unknown:action" },
                    Member = new DiscordGuildMember { User = new DiscordUser { Id = "333", Username = "viewer1" } },
                },
                TestContext.Current.CancellationToken);

            _ = commandDispatcher.Invocations.Should().ContainSingle(i => i.Trigger == "customcmd");
            _ = interactionBodies.Should().Contain(b => b.Contains("Hello", StringComparison.Ordinal) && b.Contains("Alice", StringComparison.Ordinal));
            _ = interactionBodies.Should().Contain(b => b.Contains("Unknown interactive component action.", StringComparison.Ordinal));
        }
    }

    #endregion DiscordSlashCommandSyncService & DiscordInteractionRouterService

    #region DiscordRolePanelService

    [Fact]
    [Trait("Member", nameof(DiscordRolePanelService.TryHandleComponentInteractionAsync))]
    public async Task RolePanelPublishesTogglesExclusiveAndBlocksHigherHierarchyRoles()
    {
        List<string> roleMutations = [];
        KestrelMockServer mock = await KestrelMockServer.StartAsync(async context =>
        {
            string path = context.Request.Path.Value ?? string.Empty;
            if (path.EndsWith("/guilds/111111111111111111", StringComparison.Ordinal) && context.Request.Method == "GET")
            {
                await KestrelMockServer.WriteJsonAsync(context, 200, new { id = "111111111111111111", name = "Test Guild", owner_id = "888000" }).ConfigureAwait(false);
                return;
            }

            if (path.EndsWith("/users/@me", StringComparison.Ordinal) && context.Request.Method == "GET")
            {
                await KestrelMockServer.WriteJsonAsync(context, 200, new { id = "999000111222333444", username = "Bot" }).ConfigureAwait(false);
                return;
            }

            if (path.Contains("/guilds/", StringComparison.Ordinal) && path.EndsWith("/roles", StringComparison.Ordinal))
            {
                await KestrelMockServer.WriteJsonAsync(context, 200, new object[]
                {
                    new { id = "4001", name = "Red", position = 3, managed = false },
                    new { id = "4002", name = "Blue", position = 4, managed = false },
                    new { id = "4099", name = "OwnerAdmin", position = 10, managed = false },
                    new { id = "4100", name = "BotRole", position = 6, managed = true, permissions = "268435456", tags = new { bot_id = "999000111222333444" } },
                }).ConfigureAwait(false);
                return;
            }

            if (path.Contains("/members/999000111222333444", StringComparison.Ordinal) && context.Request.Method == "GET")
            {
                await KestrelMockServer.WriteJsonAsync(context, 200, new
                {
                    user = new { id = "999000111222333444", username = "Bot" },
                    roles = _botRoles,
                }).ConfigureAwait(false);
                return;
            }

            if (path.Contains("/messages", StringComparison.Ordinal) && context.Request.Method == "POST")
            {
                await KestrelMockServer.WriteJsonAsync(context, 200, new { id = "66001", channel_id = "222222222222222222" }).ConfigureAwait(false);
                return;
            }

            if (path.Contains("/roles/", StringComparison.Ordinal))
            {
                roleMutations.Add($"{context.Request.Method} {path}");
                context.Response.StatusCode = 204;
                return;
            }

            if (path.Contains("/messages/@original", StringComparison.Ordinal))
            {
                await KestrelMockServer.WriteJsonAsync(context, 200, new { id = "66001" }).ConfigureAwait(false);
                return;
            }

            context.Response.StatusCode = 204;
        });

        await using (mock.ConfigureAwait(false))
        {
            Guid workspaceId = Guid.NewGuid();
            InMemoryWorkspaceKeyValueStore kvStore = new();
            DiscordWorkspaceSessionProvider sessionProvider = CreateSessionProvider(workspaceId, mock.BaseUri);
            DiscordRolePanelService panelService = new(kvStore, sessionProvider);

            DiscordRolePanelConfig panel = new(
                PanelId: "colors",
                ChannelId: "222222222222222222",
                MessageId: null,
                Title: "Color Roles",
                Description: "Pick a color role",
                Mode: DiscordRolePanelModes.SingleChoice,
                Style: DiscordRolePanelStyles.Buttons,
                Options:
                [
                    new DiscordRolePanelOption("4001", "Red"),
                    new DiscordRolePanelOption("4002", "Blue"),
                ]);

            DiscordRolePanelConfig published = await panelService.PublishPanelAsync(workspaceId, panel, TestContext.Current.CancellationToken);
            _ = published.MessageId.Should().Be("66001");

            DiscordWorkspaceSessionLease? lease = await sessionProvider.GetSessionAsync(workspaceId, TestContext.Current.CancellationToken);
            _ = lease.Should().NotBeNull();
            await using (lease!.ConfigureAwait(false))
            {
                DiscordInteraction selectBlueInteraction = new()
                {
                    Id = "700000000000000001",
                    ApplicationId = "999000111222333444",
                    Token = "tok-panel",
                    Type = DiscordInteraction.DiscordInteractionTypes.MessageComponent,
                    Data = new DiscordInteractionData { CustomId = $"{DiscordRolePanelService.CustomIdPrefix}colors:4002" },
                    Member = new DiscordGuildMember { User = new DiscordUser { Id = "333333333333333333" }, Roles = ["4001"] },
                };
                DiscordInteractionLifecycle lifecycle = new(lease.InteractionsClient, selectBlueInteraction, lease.WorkspaceRateLimitKey);

                bool handled = await panelService.TryHandleComponentInteractionAsync(workspaceId, selectBlueInteraction, lifecycle, TestContext.Current.CancellationToken);
                _ = handled.Should().BeTrue();
                _ = roleMutations.Should().Contain(m => m.StartsWith("PUT ", StringComparison.Ordinal) && m.EndsWith("/roles/4002", StringComparison.Ordinal));
                _ = roleMutations.Should().Contain(m => m.StartsWith("DELETE ", StringComparison.Ordinal) && m.EndsWith("/roles/4001", StringComparison.Ordinal));
            }

            // Hierarchy enforcement rejects publishing a panel containing role 4099 (position 10 > bot position 6)
            DiscordRolePanelConfig unsafePanel = panel with
            {
                PanelId = "unsafe",
                Options = [new DiscordRolePanelOption("4099", "Admin")],
            };
            Func<Task> unsafePublish = () => panelService.PublishPanelAsync(workspaceId, unsafePanel, TestContext.Current.CancellationToken).AsTask();
            _ = await unsafePublish.Should().ThrowAsync<InvalidOperationException>().WithMessage("*role hierarchy*");
        }
    }

    [Fact]
    [Trait("Member", nameof(DiscordRolePanelService.TryHandleReactionAsync))]
    public async Task RolePanelSupportsSelectMenuToggleMultiChoiceAndReactionAddRemove()
    {
        List<string> roleMutations = [];
        KestrelMockServer mock = await KestrelMockServer.StartAsync(async context =>
        {
            string path = context.Request.Path.Value ?? string.Empty;
            if (path.EndsWith("/guilds/111111111111111111", StringComparison.Ordinal) && context.Request.Method == "GET")
            {
                await KestrelMockServer.WriteJsonAsync(context, 200, new { id = "111111111111111111", name = "Test Guild", owner_id = "888000" }).ConfigureAwait(false);
                return;
            }

            if (path.EndsWith("/users/@me", StringComparison.Ordinal) && context.Request.Method == "GET")
            {
                await KestrelMockServer.WriteJsonAsync(context, 200, new { id = "999000111222333444", username = "Bot" }).ConfigureAwait(false);
                return;
            }

            if (path.Contains("/guilds/", StringComparison.Ordinal) && path.EndsWith("/roles", StringComparison.Ordinal))
            {
                await KestrelMockServer.WriteJsonAsync(context, 200, new object[]
                {
                    new { id = "4001", name = "Red", position = 3, managed = false },
                    new { id = "4002", name = "Blue", position = 4, managed = false },
                    new { id = "4100", name = "BotRole", position = 6, managed = true, permissions = "268435456" },
                }).ConfigureAwait(false);
                return;
            }

            if (path.Contains("/members/999000111222333444", StringComparison.Ordinal) && context.Request.Method == "GET")
            {
                await KestrelMockServer.WriteJsonAsync(context, 200, new { user = new { id = "999000111222333444" }, roles = _botRoles }).ConfigureAwait(false);
                return;
            }

            if (path.Contains("/members/333", StringComparison.Ordinal) && context.Request.Method == "GET")
            {
                await KestrelMockServer.WriteJsonAsync(context, 200, new { user = new { id = "333" }, roles = _memberRoles }).ConfigureAwait(false);
                return;
            }

            if (path.Contains("/messages", StringComparison.Ordinal) && context.Request.Method == "POST")
            {
                await KestrelMockServer.WriteJsonAsync(context, 200, new { id = "66002", channel_id = "222222222222222222" }).ConfigureAwait(false);
                return;
            }

            if (path.Contains("/roles/", StringComparison.Ordinal))
            {
                roleMutations.Add($"{context.Request.Method} {path}");
                context.Response.StatusCode = 204;
                return;
            }

            if (path.Contains("/messages/@original", StringComparison.Ordinal))
            {
                await KestrelMockServer.WriteJsonAsync(context, 200, new { id = "66002" }).ConfigureAwait(false);
                return;
            }

            context.Response.StatusCode = 204;
        });

        await using (mock.ConfigureAwait(false))
        {
            Guid workspaceId = Guid.NewGuid();
            InMemoryWorkspaceKeyValueStore kvStore = new();
            DiscordWorkspaceSessionProvider sessionProvider = CreateSessionProvider(workspaceId, mock.BaseUri);
            DiscordRolePanelService panelService = new(kvStore, sessionProvider);

            // 1. SelectMenu + MultiChoice
            DiscordRolePanelConfig selectPanel = new(
                PanelId: "multi",
                ChannelId: "222222222222222222",
                MessageId: null,
                Title: "Multi Roles",
                Description: "Select multiple",
                Mode: DiscordRolePanelModes.MultiChoice,
                Style: DiscordRolePanelStyles.SelectMenu,
                Options:
                [
                    new DiscordRolePanelOption("4001", "Red"),
                    new DiscordRolePanelOption("4002", "Blue"),
                ]);
            _ = await panelService.PublishPanelAsync(workspaceId, selectPanel, TestContext.Current.CancellationToken);

            DiscordWorkspaceSessionLease? lease = await sessionProvider.GetSessionAsync(workspaceId, TestContext.Current.CancellationToken);
            _ = lease.Should().NotBeNull();
            await using (lease!.ConfigureAwait(false))
            {
                DiscordInteraction selectInteraction = new()
                {
                    Id = "700000000000000020",
                    ApplicationId = "999000111222333444",
                    Token = "tok-sel",
                    Type = DiscordInteraction.DiscordInteractionTypes.MessageComponent,
                    Data = new DiscordInteractionData
                    {
                        CustomId = $"{DiscordRolePanelService.CustomIdPrefix}multi",
                        Values = ["4002"],
                    },
                    Member = new DiscordGuildMember { User = new DiscordUser { Id = "333" }, Roles = ["4001"] },
                };
                DiscordInteractionLifecycle lifecycle = new(lease.InteractionsClient, selectInteraction, lease.WorkspaceRateLimitKey);
                _ = (await panelService.TryHandleComponentInteractionAsync(workspaceId, selectInteraction, lifecycle, TestContext.Current.CancellationToken)).Should().BeTrue();
            }

            // 2. Reaction panel + Toggle add/remove
            DiscordRolePanelConfig reactionPanel = new(
                PanelId: "reacts",
                ChannelId: "222222222222222222",
                MessageId: null,
                Title: "Reaction Roles",
                Description: "React",
                Mode: DiscordRolePanelModes.Toggle,
                Style: DiscordRolePanelStyles.Reactions,
                Options:
                [
                    new DiscordRolePanelOption("4001", "Red", Emoji: "🔴"),
                    new DiscordRolePanelOption("4002", "Blue", Emoji: "🔵"),
                ]);
            DiscordRolePanelConfig publishedReact = await panelService.PublishPanelAsync(workspaceId, reactionPanel, TestContext.Current.CancellationToken);

            _ = (await panelService.TryHandleReactionAsync(workspaceId, "222222222222222222", publishedReact.MessageId!, "333", "🔵", added: true, TestContext.Current.CancellationToken)).Should().BeTrue();
            _ = (await panelService.TryHandleReactionAsync(workspaceId, "222222222222222222", publishedReact.MessageId!, "333", "🔴", added: false, TestContext.Current.CancellationToken)).Should().BeTrue();

            _ = roleMutations.Should().Contain(m => m.StartsWith("PUT ", StringComparison.Ordinal) && m.EndsWith("/roles/4002", StringComparison.Ordinal));
            _ = roleMutations.Should().Contain(m => m.StartsWith("DELETE ", StringComparison.Ordinal) && m.EndsWith("/roles/4001", StringComparison.Ordinal));
        }
    }

    #endregion DiscordRolePanelService

    #region DiscordCommunityAutomationService, WebhookGuard, MessageCache, AuditLog

    [Fact]
    [Trait("Member", nameof(DiscordCommunityAutomationService))]
    public async Task CommunityAutomationModerationAutoModWelcomeLeaveAndStickyHonorExemptionsAndTimers()
    {
        KestrelMockServer mock = await KestrelMockServer.StartAsync(async context =>
        {
            if (context.Request.Method == "POST" && context.Request.Path.Value!.Contains("/messages", StringComparison.Ordinal))
            {
                await KestrelMockServer.WriteJsonAsync(context, 200, new { id = "55002", channel_id = "222222222222222222", content = "ok" }).ConfigureAwait(false);
                return;
            }

            context.Response.StatusCode = 204;
        });

        await using (mock.ConfigureAwait(false))
        {
            Guid workspaceId = Guid.NewGuid();
            FakeTimeProvider clock = new(new DateTimeOffset(2026, 6, 15, 12, 0, 0, TimeSpan.Zero));
            InMemoryWorkspaceKeyValueStore kvStore = new();
            StubPermissionService perms = new();
            DiscordWorkspaceSessionProvider sessionProvider = CreateSessionProvider(workspaceId, mock.BaseUri, perms: perms, clock: clock);
            DiscordMessageCacheService cache = new(perms, clock);
            DiscordAuditLogService audit = new(kvStore, cache, sessionProvider, new DiscordPluginOptions(), clock);
            StubModerationEvaluator modEval = new();
            RecordingPlatformEventCoordinator coordinator = new();
            DiscordCommunityAutomationService automation = new(kvStore, audit, sessionProvider, modEval, coordinator, clock);

            await automation.SaveModerationConfigAsync(
                workspaceId,
                new DiscordModerationConfig
                {
                    Enabled = true,
                    DeleteFlaggedMessages = true,
                    TargetChannelIds = ["222222222222222222"],
                    ExemptChannelIds = ["222222222222222299"],
                    ExemptRoleIds = ["4009"],
                    IngestAutoModEvents = true,
                },
                TestContext.Current.CancellationToken);

            await automation.SaveWelcomeLeaveConfigAsync(
                workspaceId,
                new DiscordWelcomeLeaveConfig
                {
                    WelcomeEnabled = true,
                    WelcomeChannelId = "222222222222222222",
                    WelcomeTemplate = "Welcome {user} ({username}) to {guild}!",
                    LeaveEnabled = true,
                    LeaveChannelId = "222222222222222222",
                    LeaveTemplate = "Goodbye {username}!",
                },
                TestContext.Current.CancellationToken);

            await automation.SaveStickyConfigsAsync(
                workspaceId,
                [
                    new DiscordStickyMessageConfig(
                        ChannelId: "222222222222222222",
                        Content: "Read the rules!",
                        MessageInterval: 2,
                        CooldownSeconds: 30,
                        Enabled: true),
                ],
                TestContext.Current.CancellationToken);

            // Role-exempt message is NOT flagged
            bool exemptRoleFlagged = await automation.ProcessMessageCreatedAsync(
                workspaceId,
                new DiscordMessage
                {
                    Id = "1001",
                    ChannelId = "222222222222222222",
                    Content = "badword",
                    Author = new DiscordUser { Id = "301", Username = "vip" },
                    Member = new DiscordGuildMember { Roles = ["4009"] },
                },
                PlatformUserDesignations.None,
                TestContext.Current.CancellationToken);
            _ = exemptRoleFlagged.Should().BeFalse();

            // Non-exempt badword IS flagged and deleted + strike incremented
            bool flagged = await automation.ProcessMessageCreatedAsync(
                workspaceId,
                new DiscordMessage
                {
                    Id = "1002",
                    ChannelId = "222222222222222222",
                    Content = "badword",
                    Author = new DiscordUser { Id = "302", Username = "spammer" },
                },
                PlatformUserDesignations.None,
                TestContext.Current.CancellationToken);
            _ = flagged.Should().BeTrue();
            _ = (await automation.GetUserStrikeCountAsync(workspaceId, "302", TestContext.Current.CancellationToken)).Should().Be(1);
            _ = mock.CapturedRequests.Should().Contain(r => r.Method == "DELETE" && r.PathAndQuery.Contains("/messages/1002", StringComparison.Ordinal));

            mock.ClearRequests();

            // Native AutoMod ingestion updates strikes and fires trigger WITHOUT issuing a DELETE call
            long autoModStrikes = await automation.IngestAutoModExecutionAsync(
                workspaceId,
                new DiscordAutoModerationActionExecutionEvent
                {
                    GuildId = "111111111111111111",
                    ChannelId = "222222222222222222",
                    UserId = "302",
                    RuleId = "r1",
                    MatchedKeyword = "badword",
                    Content = "badword",
                },
                TestContext.Current.CancellationToken);
            _ = autoModStrikes.Should().Be(2);
            _ = mock.CapturedRequests.Should().NotContain(r => r.Method == "DELETE");
            _ = coordinator.Events.Should().ContainSingle(e => e.EventType == DiscordTriggerIds.AutoModExecuted);

            // Welcome & Leave templates + sticky cooldown with FakeTimeProvider
            await automation.HandleMemberJoinedAsync(workspaceId, new DiscordGuildMemberEvent { GuildId = "111", User = new DiscordUser { Id = "500", Username = "newbie" } }, "Test Guild", TestContext.Current.CancellationToken);
            await automation.HandleMemberLeftAsync(workspaceId, new DiscordGuildMemberRemoveEvent { GuildId = "111", User = new DiscordUser { Id = "500", Username = "newbie" } }, "Test Guild", TestContext.Current.CancellationToken);
            _ = mock.CapturedRequests.Should().Contain(r =>
                r.Body.Contains("Welcome", StringComparison.Ordinal)
                && r.Body.Contains("@500", StringComparison.Ordinal)
                && r.Body.Contains("(newbie) to Test Guild!", StringComparison.Ordinal));
            _ = mock.CapturedRequests.Should().Contain(r => r.Body.Contains("Goodbye newbie!", StringComparison.Ordinal));

            mock.ClearRequests();
            clock.Advance(TimeSpan.FromSeconds(35));
            // One message already counted from exemptRoleFlagged above, so next message reaches interval 2 and posts sticky
            _ = await automation.ProcessMessageCreatedAsync(
                workspaceId,
                new DiscordMessage { Id = "1003", ChannelId = "222222222222222222", Content = "clean chat", Author = new DiscordUser { Id = "303", Username = "ok" } },
                PlatformUserDesignations.None,
                TestContext.Current.CancellationToken);

            _ = mock.CapturedRequests.Should().Contain(r => r.Method == "POST" && r.Body.Contains("Read the rules!", StringComparison.Ordinal));
        }
    }

    [Fact]
    [Trait("Member", nameof(DiscordWebhookGuardService.ValidateGuildWebhookAsync))]
    public async Task WebhookGuardAcceptsGuildWebhookAndRejectsForeignGuildAndArbitraryUrls()
    {
        _ = DiscordWebhookGuardService.ParseDiscordWebhookUrl(new Uri("https://evil.example.com/api/webhooks/123456789012345678/tok")).Should().BeNull();
        (string WebhookId, string WebhookToken)? parsed = DiscordWebhookGuardService.ParseDiscordWebhookUrl(new Uri("https://discord.com/api/webhooks/555555555555555555/hook-tok"));
        _ = parsed.Should().NotBeNull();
        _ = parsed!.Value.WebhookId.Should().Be("555555555555555555");

        KestrelMockServer mock = await KestrelMockServer.StartAsync(async context =>
        {
            if (context.Request.Path.Value!.EndsWith("/webhooks", StringComparison.Ordinal))
            {
                await KestrelMockServer.WriteJsonAsync(context, 200, new[]
                {
                    new { id = "555555555555555555", guild_id = "111111111111111111", channel_id = "222222222222222222", token = "hook-tok" },
                }).ConfigureAwait(false);
                return;
            }

            context.Response.StatusCode = 204;
        });

        await using (mock.ConfigureAwait(false))
        {
            Guid workspaceId = Guid.NewGuid();
            DiscordWorkspaceSessionProvider sessionProvider = CreateSessionProvider(workspaceId, mock.BaseUri);
            DiscordWorkspaceSessionLease? lease = await sessionProvider.GetSessionAsync(workspaceId, TestContext.Current.CancellationToken);
            _ = lease.Should().NotBeNull();
            await using (lease!.ConfigureAwait(false))
            {
                DiscordWebhook valid = await DiscordWebhookGuardService.ValidateGuildWebhookAsync(lease, "555555555555555555", cancellationToken: TestContext.Current.CancellationToken);
                _ = valid.GuildId.Should().Be("111111111111111111");

                Func<Task> foreignCall = () => DiscordWebhookGuardService.ValidateGuildWebhookAsync(lease, "888888888888888888", cancellationToken: TestContext.Current.CancellationToken).AsTask();
                _ = await foreignCall.Should().ThrowAsync<InvalidOperationException>().WithMessage("*does not belong to workspace guild*");
            }
        }
    }

    [Fact]
    [Trait("Member", nameof(DiscordMessageCacheService.CacheMessageAsync))]
    public async Task MessageCacheAndAuditLogCorrelateModDeletesAndEnforceCapacityTtlAndExclusions()
    {
        Guid workspaceId = Guid.NewGuid();
        FakeTimeProvider clock = new(new DateTimeOffset(2026, 6, 15, 12, 0, 0, TimeSpan.Zero));
        StubPermissionService perms = new()
        {
            Quotas = WorkspaceResourceQuotas.DefaultBaseline with
            {
                MaxDiscordCachedMessages = 2,
                DiscordMessageCacheTtlSeconds = 60,
            },
        };
        DiscordMessageCacheService cache = new(perms, clock);

        // Excluded channel is skipped
        bool excluded = await cache.CacheMessageAsync(
            workspaceId,
            new DiscordMessage { Id = "1", ChannelId = "999", Content = "secret" },
            excludedChannelIds: ["999"],
            cancellationToken: TestContext.Current.CancellationToken);
        _ = excluded.Should().BeFalse();

        // Capacity eviction at 2
        _ = await cache.CacheMessageAsync(workspaceId, new DiscordMessage { Id = "10", ChannelId = "222", GuildId = "111", Content = "first", Author = new DiscordUser { Id = "u1", Username = "u1" } }, cancellationToken: TestContext.Current.CancellationToken);
        _ = await cache.CacheMessageAsync(workspaceId, new DiscordMessage { Id = "11", ChannelId = "222", GuildId = "111", Content = "second", Author = new DiscordUser { Id = "u1", Username = "u1" } }, cancellationToken: TestContext.Current.CancellationToken);
        _ = await cache.CacheMessageAsync(workspaceId, new DiscordMessage { Id = "12", ChannelId = "222", GuildId = "111", Content = "third", Author = new DiscordUser { Id = "u1", Username = "u1" } }, cancellationToken: TestContext.Current.CancellationToken);
        _ = cache.TryGetMessage(workspaceId, "10").Should().BeNull();
        _ = cache.GetCachedCount(workspaceId).Should().Be(2);

        // AuditLog correlation between GUILD_AUDIT_LOG_ENTRY_CREATE and MESSAGE_DELETE
        List<string> auditBodies = [];
        KestrelMockServer mock = await KestrelMockServer.StartAsync(async context =>
        {
            auditBodies.Add(context.Items["CapturedBody"]?.ToString() ?? string.Empty);
            await KestrelMockServer.WriteJsonAsync(context, 200, new { id = "99001" }).ConfigureAwait(false);
        });

        await using (mock.ConfigureAwait(false))
        {
            InMemoryWorkspaceKeyValueStore kvStore = new();
            DiscordWorkspaceSessionProvider sessionProvider = CreateSessionProvider(workspaceId, mock.BaseUri, perms: perms, clock: clock);
            DiscordAuditLogService auditLog = new(kvStore, cache, sessionProvider, new DiscordPluginOptions(), clock);
            await auditLog.SaveConfigAsync(
                workspaceId,
                new DiscordAuditLogConfig { Enabled = true, AuditChannelId = "222222222222222222", LogMessageEdits = true, LogMessageDeletes = true, LogMemberEvents = true },
                TestContext.Current.CancellationToken);

            auditLog.RecordAuditLogEntry(new DiscordGuildAuditLogEntryCreateEvent
            {
                GuildId = "111",
                ActionType = 72,
                TargetId = "u1",
                UserId = "mod-99",
                Reason = "Off-topic",
                Options = new Dictionary<string, string> { ["channel_id"] = "222" },
            });

            await auditLog.LogMessageDeletedAsync(
                workspaceId,
                new DiscordMessageDeleteEvent { GuildId = "111", ChannelId = "222", Id = "11" },
                TestContext.Current.CancellationToken);

            await auditLog.LogMessageDeletedAsync(
                workspaceId,
                new DiscordMessageDeleteEvent { GuildId = "111", ChannelId = "222", Id = "12" },
                TestContext.Current.CancellationToken);

            _ = auditBodies.Should().Contain(b =>
                b.Contains("Moderator Deletion by", StringComparison.Ordinal)
                && b.Contains("mod-99", StringComparison.Ordinal)
                && b.Contains("Off-topic", StringComparison.Ordinal));
            _ = auditBodies.Should().Contain(b => b.Contains("User Self-Deletion", StringComparison.Ordinal));
        }

        // TTL expiry clears remaining cached messages after 60s
        _ = await cache.CacheMessageAsync(workspaceId, new DiscordMessage { Id = "20", ChannelId = "222", Content = "ttl" }, cancellationToken: TestContext.Current.CancellationToken);
        clock.Advance(TimeSpan.FromSeconds(65));
        _ = cache.TryGetMessage(workspaceId, "20").Should().BeNull();
    }

    #endregion DiscordCommunityAutomationService, WebhookGuard, MessageCache, AuditLog
}
