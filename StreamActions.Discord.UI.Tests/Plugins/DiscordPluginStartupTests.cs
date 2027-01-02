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
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using StreamActions.Abstractions.Actions;
using StreamActions.Abstractions.Commands;
using StreamActions.Abstractions.Events;
using StreamActions.Abstractions.Localization;
using StreamActions.Abstractions.Messaging;
using StreamActions.Abstractions.Permissions;
using StreamActions.Abstractions.Platforms;
using StreamActions.Abstractions.Plugins;
using StreamActions.Abstractions.Storage;
using StreamActions.Core;
using StreamActions.Discord.UI.Abstractions;
using StreamActions.Discord.UI.Actions;
using StreamActions.Discord.UI.Components.Widgets;
using StreamActions.Discord.UI.Platforms;
using StreamActions.Discord.UI.Plugins;
using StreamActions.Discord.UI.Services;
using StreamActions.Discord.UI.Tests.TestDoubles;
using StreamActions.Web.Abstractions;
using System.Reflection;
using System.Text.Json;
using Xunit;

namespace StreamActions.Discord.UI.Tests.Plugins;

/// <summary>
/// Unit tests for <see cref="DiscordPluginStartup"/>, <see cref="DiscordPlatformPlugin"/>,
/// <see cref="DiscordPlatformUiModule"/>, assembly dependency purity, and embedded localization resources.
/// </summary>
public sealed class DiscordPluginStartupTests
{
    #region Helper Types

    private sealed class TestPluginHostEnvironment : IPluginHostEnvironment
    {
        public string PluginId => "platform.discord";

        public string? PluginRootDirectory => null;

        public string? PluginDataDirectory => null;

        public bool IsExternalPlugin => false;

        public Version HostApiVersion { get; } = new(1, 0, 0);

        public INodeTopology NodeTopology { get; } = new TestNodeTopology();
    }

    private sealed class TestPluginContext(IServiceProvider services, IEventBus eventBus) : IPluginContext
    {
        public IServiceProvider Services { get; } = services;

        public IEventBus EventBus { get; } = eventBus;

        public ILoggerFactory LoggerFactory => NullLoggerFactory.Instance;
    }

    private sealed class StubPermissionRegistry : IPermissionRegistry
    {
        public List<PermissionDescriptor> Registered { get; } = [];

        public void Register(PermissionDescriptor descriptor) => this.Registered.Add(descriptor);

        public bool Unregister(string key) =>
            this.Registered.RemoveAll(p => string.Equals(p.Key, key, StringComparison.OrdinalIgnoreCase)) > 0;

        public PermissionDescriptor? GetByKey(string key) =>
            this.Registered.FirstOrDefault(p => string.Equals(p.Key, key, StringComparison.OrdinalIgnoreCase));

        public IReadOnlyList<PermissionDescriptor> GetByCategory(string category) =>
            [.. this.Registered.Where(p => string.Equals(p.Category, category, StringComparison.OrdinalIgnoreCase))];

        public IReadOnlyList<PermissionDescriptor> GetAll() => this.Registered;

        public IReadOnlyList<string> GetCategories() =>
            [.. this.Registered.Select(p => p.Category).Distinct(StringComparer.OrdinalIgnoreCase)];
    }

    #endregion Helper Types

    #region ConfigureServices

    [Fact]
    [Trait("Member", nameof(DiscordPluginStartup.ConfigureServices))]
    public async Task ConfigureServicesWithCorePassesStrictDiValidationAndWiresAllTriggersAndActions()
    {
        ServiceCollection services = new();
        _ = services.AddLogging();
        _ = services.AddSingleton<IWorkspaceKeyValueStore, InMemoryWorkspaceKeyValueStore>();
        _ = services.AddSingleton<IWorkspacePlatformRegistry, InMemoryWorkspacePlatformRegistry>();
        _ = services.AddSingleton<IPlatformRoleRosterSync, InMemoryPlatformRoleRosterSync>();
        _ = services.AddSingleton<IPlatformEngagementBridge, StubPlatformEngagementBridge>();
        _ = services.AddSingleton<IPlatformModerationEvaluator, StubModerationEvaluator>();
        _ = services.AddSingleton<ILoyaltyRankProvider, StubLoyaltyRankProvider>();
        _ = services.AddSingleton<IPlatformSessionCredentialProvider, StubPlatformSessionCredentialProvider>();
        _ = services.AddSingleton<IOutboundChatDispatcher, RecordingOutboundChatDispatcher>();
        _ = services.AddSingleton<IInboundChatMessageIngress, RecordingInboundChatIngress>();
        _ = services.AddSingleton<IPlatformEventCoordinator, RecordingPlatformEventCoordinator>();
        _ = services.AddSingleton<ICommandDispatcher, TestCommandDispatcher>();
        _ = services.AddSingleton<IStreamActionsLocalizer, TestStreamActionsLocalizer>();
        _ = services.AddSingleton<INodeTopology, TestNodeTopology>();
        _ = services.AddSingleton<IWorkspaceShardRouter>(new TestWorkspaceShardRouter());
        _ = services.AddScoped<IPermissionService, StubPermissionService>();

        _ = services.AddStreamActionsCore(new ConfigurationBuilder().Build());

        DiscordPluginStartup startup = new();
        startup.ConfigureServices(services, new TestPluginHostEnvironment());

        ServiceProvider provider = services.BuildServiceProvider(new ServiceProviderOptions
        {
            ValidateScopes = true,
            ValidateOnBuild = false,
        });
        await using (provider.ConfigureAwait(false))
        {
            _ = provider.GetServices<IPlugin>().Should().ContainSingle(p => p.Id == "platform.discord");
            _ = provider.GetServices<IPlatformUiModule>().Should().ContainSingle(m => m.PlatformId == "discord");
            _ = provider.GetServices<IPlatformOAuthProvider>().Should().ContainSingle(o => o.PlatformId == "discord");
            _ = provider.GetServices<IChatPlatform>().Should().ContainSingle(c => c.PlatformId == "discord");
            IPlatformShardParticipant shardParticipant = provider.GetServices<IPlatformShardParticipant>()
                .Should().ContainSingle(p => p.PlatformId == "discord")
                .Which;
            _ = shardParticipant.Should().BeOfType<DiscordChatPlatform>();
            _ = shardParticipant.SupportsDynamicShardScaling.Should().BeFalse();
            _ = provider.GetServices<IOutboundChatInterceptor>().Should().ContainSingle(i => i.PlatformId == "discord");
            _ = provider.GetServices<IHostedService>().Should().Contain(h => h.GetType().Name == "DiscordBackgroundSyncHostedService");

            IReadOnlyList<IActionBlockTriggerProvider> triggerProviders = [.. provider.GetServices<IActionBlockTriggerProvider>()];
            _ = triggerProviders.Should().Contain(tp => tp.GetType() == typeof(DiscordActionBlockTriggerProvider));

            IActionBlockCatalog catalog = provider.GetRequiredService<IActionBlockCatalog>();
            _ = catalog.GetAllTriggers().Select(t => t.TriggerId).Should().Contain(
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

            IReadOnlyList<IPlatformActionHandler> actionHandlers = [.. provider.GetServices<IPlatformActionHandler>()];
            _ = actionHandlers.Select(a => a.ActionId).Should().Contain(
            [
                "discord.send_embed",
                "discord.reply_interaction",
                "discord.timeout_member",
                "discord.kick_member",
                "discord.ban_member",
                "discord.unban_member",
                "discord.purge_messages",
                "discord.set_slowmode",
                "discord.manage_channel",
                "discord.add_role",
                "discord.remove_role",
                "discord.temp_role",
                "discord.send_webhook",
            ]);

            AsyncServiceScope scope = provider.CreateAsyncScope();
            await using (scope.ConfigureAwait(false))
            {
                _ = scope.ServiceProvider.GetRequiredService<IDiscordWorkspaceSessionProvider>().Should().NotBeNull();
                _ = scope.ServiceProvider.GetRequiredService<IDiscordManagementService>().Should().NotBeNull();
            }
        }
    }

    [Fact]
    [Trait("Member", nameof(DiscordPluginStartup.ConfigureServices))]
    public async Task ConfigureServicesWithRealCorePipelineSingletonsResolvesWithoutCircularDependency()
    {
        ServiceCollection services = new();
        _ = services.AddLogging();
        _ = services.AddStreamActionsCore(new ConfigurationBuilder().Build());
        _ = services.AddSingleton<IWorkspaceKeyValueStore, InMemoryWorkspaceKeyValueStore>();

        DiscordPluginStartup startup = new();
        startup.ConfigureServices(services, new TestPluginHostEnvironment());

        ServiceProvider provider = services.BuildServiceProvider(new ServiceProviderOptions
        {
            ValidateScopes = true,
            ValidateOnBuild = false,
        });
        await using (provider.ConfigureAwait(false))
        {
            IReadOnlyList<IHostedService> hostedServices = [.. provider.GetServices<IHostedService>()];
            _ = hostedServices.Should().Contain(h => h.GetType() == typeof(DiscordBackgroundSyncHostedService));

            IReadOnlyList<IChatPlatform> chatPlatforms = [.. provider.GetServices<IChatPlatform>()];
            _ = chatPlatforms.OfType<DiscordChatPlatform>().Should().ContainSingle();

            _ = provider.GetRequiredService<IOutboundChatDispatcher>().Should().NotBeNull();
            _ = provider.GetRequiredService<IInboundChatMessageIngress>().Should().NotBeNull();
            _ = provider.GetRequiredService<ICommandDispatcher>().Should().NotBeNull();
            _ = provider.GetRequiredService<IPlatformEventCoordinator>().Should().NotBeNull();
            _ = provider.GetRequiredService<IPlatformModerationEvaluator>().Should().NotBeNull();
            _ = provider.GetRequiredService<IPlatformEngagementBridge>().Should().NotBeNull();
            _ = provider.GetRequiredService<DiscordChatRelayService>().Should().NotBeNull();
            _ = provider.GetRequiredService<DiscordCommunityAutomationService>().Should().NotBeNull();
            _ = provider.GetRequiredService<DiscordInteractionRouterService>().Should().NotBeNull();
            _ = provider.GetRequiredService<IDiscordSlashCommandSyncService>().Should().BeOfType<DiscordSlashCommandSyncService>();
        }
    }

    #endregion ConfigureServices

    #region InitializeAsync

    [Fact]
    [Trait("Member", nameof(DiscordPlatformPlugin.InitializeAsync))]
    public async Task InitializeAsyncRegistersUiAndActionPermissions()
    {
        StubPermissionRegistry registry = new();
        ServiceCollection services = new();
        _ = services.AddSingleton<IPermissionRegistry>(registry);
        using ServiceProvider provider = services.BuildServiceProvider();

        DiscordPlatformPlugin plugin = new();
        _ = plugin.Id.Should().Be("platform.discord");
        _ = plugin.Name.Should().Be("Discord");
        _ = plugin.RequiredPlatformId.Should().Be("discord");
        _ = plugin.RequiredPlatformScopes["discord"].Should().Contain(["identify", "guilds"]);

        await plugin.InitializeAsync(new TestPluginContext(provider, new TestEventBus()), TestContext.Current.CancellationToken);

        IReadOnlyList<string> keys = [.. registry.Registered.Select(p => p.Key)];
        _ = keys.Should().Contain(
        [
            DiscordUiPermissions.UiDiscordView,
            DiscordUiPermissions.UiDiscordManage,
            DiscordUiPermissions.UiCommandsActionsDiscordModeration,
            DiscordUiPermissions.UiCommandsActionsDiscordGuildManage,
            DiscordActionPermissions.SendEmbed,
            DiscordActionPermissions.ReplyInteraction,
            DiscordActionPermissions.Timeout,
            DiscordActionPermissions.Kick,
            DiscordActionPermissions.Ban,
            DiscordActionPermissions.Unban,
            DiscordActionPermissions.Purge,
            DiscordActionPermissions.Slowmode,
            DiscordActionPermissions.ManageChannel,
            DiscordActionPermissions.AddRole,
            DiscordActionPermissions.RemoveRole,
            DiscordActionPermissions.TempRole,
            DiscordActionPermissions.WebhookSend,
        ]);

        await plugin.ShutdownAsync(TestContext.Current.CancellationToken);
    }

    #endregion InitializeAsync

    #region GetNavigationCategories & GetDashboardWidgets

    [Fact]
    [Trait("Member", nameof(DiscordPlatformUiModule.GetNavigationCategories))]
    public void PlatformUiModuleSwitchesNavigationAndWidgetsByRole()
    {
        DiscordPlatformUiModule module = new();
        _ = module.PlatformId.Should().Be("discord");
        _ = module.LocalizationModule.Should().Be("discord");

        IReadOnlyList<UiNavCategory> primaryCategories = module.GetNavigationCategories(PlatformRole.Primary);
        _ = primaryCategories.Should().ContainSingle(c => c.DefaultExpanded);
        _ = primaryCategories[0].Items.Select(i => i.Route).Should().Contain(["/discord/server", "/discord/commands", "/discord/moderation"]);

        IReadOnlyList<UiNavCategory> addonCategories = module.GetNavigationCategories(PlatformRole.Addon);
        _ = addonCategories.Should().ContainSingle(c => !c.DefaultExpanded);
        _ = addonCategories[0].Items.Select(i => i.Route).Should().Contain(["/discord/addon", "/discord/server"]);

        IReadOnlyList<UiNavCategory> peerCategories = module.GetNavigationCategories(PlatformRole.SimulcastPeer);
        _ = peerCategories.Should().ContainSingle(c => !c.DefaultExpanded);

        _ = module.GetDashboardWidgets(PlatformRole.Primary)
            .Should().ContainSingle(w => w.ComponentType == typeof(DiscordStatusWidget));
        _ = module.GetDashboardWidgets(PlatformRole.Addon)
            .Should().ContainSingle(w => w.ComponentType == typeof(DiscordAddonStatusWidget));
        _ = module.GetDashboardWidgets(PlatformRole.SimulcastPeer)
            .Should().ContainSingle(w => w.ComponentType == typeof(DiscordAddonStatusWidget));
    }

    #endregion GetNavigationCategories & GetDashboardWidgets

    #region AssemblyPurity & EmbeddedLocales

    [Fact]
    [Trait("Member", nameof(DiscordPluginStartup))]
    public void AssemblyHasZeroProhibitedDependenciesAndContainsEmbeddedLocale()
    {
        Assembly assembly = typeof(DiscordPluginStartup).Assembly;
        string[] referencedNames = [.. assembly.GetReferencedAssemblies().Select(a => a.Name ?? string.Empty)];

        _ = referencedNames.Should().NotContain(n =>
            n.Equals("StreamActions.Core", StringComparison.OrdinalIgnoreCase)
            || n.Equals("StreamActions.Database", StringComparison.OrdinalIgnoreCase)
            || n.Equals("StreamActions.Web", StringComparison.OrdinalIgnoreCase)
            || n.Contains("EntityFramework", StringComparison.OrdinalIgnoreCase));

        string? localeResource = assembly
            .GetManifestResourceNames()
            .FirstOrDefault(r => r.EndsWith("discord.json", StringComparison.OrdinalIgnoreCase));
        _ = localeResource.Should().NotBeNullOrWhiteSpace();

        using Stream? stream = assembly.GetManifestResourceStream(localeResource!);
        _ = stream.Should().NotBeNull();
        using JsonDocument doc = JsonDocument.Parse(stream!);
        _ = doc.RootElement.TryGetProperty("ui", out JsonElement ui).Should().BeTrue();
        _ = ui.TryGetProperty("discord", out _).Should().BeTrue();
    }

    #endregion AssemblyPurity & EmbeddedLocales
}
