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
using Microsoft.Extensions.Caching.Hybrid;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using StreamActions.Core;
using StreamActions.Core.Configuration;
using StreamActions.Core.Events;
using StreamActions.Core.Localization;
using StreamActions.Core.Plugins;
using StreamActions.Twitch.UI.Abstractions;
using StreamActions.Twitch.UI.Actions;
using StreamActions.Twitch.UI.EventSub;
using StreamActions.Twitch.UI.Platforms;
using StreamActions.Twitch.UI.Plugins;
using StreamActions.Twitch.UI.Services;
using Xunit;
using CoreLocalizationOptions = StreamActions.Core.Configuration.LocalizationOptions;

namespace StreamActions.Twitch.UI.Tests.Plugins;

public sealed class TwitchPluginStartupTests
{
    #region ConfigureServices

    [Fact]
    [Trait("Member", "ConfigureServices")]
    public async Task ConfigureServicesRegistersAllTwitchPluginUiModuleOAuthSessionHistoryTagsAndActions()
    {
        ServiceCollection services = new();
        IConfiguration configuration = new ConfigurationBuilder().Build();
        _ = services.AddLogging();
        _ = services.AddSingleton<IPlatformEventCoordinator>(static _ => new StubPlatformEventCoordinator());
        _ = services.AddScoped<IPlatformSessionCredentialProvider>(static _ => new StubPlatformSessionCredentialProvider());
        _ = services.AddStreamActionsCore(configuration);

        PluginHostEnvironment environment = new(
            "StreamActions.Twitch.UI",
            new DefaultNodeTopology(new NodeBootstrapOptions()));

        new TwitchPluginStartup().ConfigureServices(services, environment);

        ServiceProvider provider = services.BuildServiceProvider(new ServiceProviderOptions
        {
            ValidateScopes = true,
        });
        await using (provider.ConfigureAwait(false))
        {
            IReadOnlyList<IPlugin> plugins = [.. provider.GetServices<IPlugin>()];
            TwitchPlatformPlugin twitchPlugin = plugins.OfType<TwitchPlatformPlugin>().Should().ContainSingle().Subject;
            _ = twitchPlugin.Id.Should().Be("platform.twitch");
            _ = twitchPlugin.Name.Should().Be("Twitch");
            _ = twitchPlugin.RequiredPlatformId.Should().Be("twitch");

            IReadOnlyList<IPlatformUiModule> uiModules = [.. provider.GetServices<IPlatformUiModule>()];
            TwitchPlatformUiModule twitchUi = uiModules.OfType<TwitchPlatformUiModule>().Should().ContainSingle().Subject;
            _ = twitchUi.PlatformId.Should().Be("twitch");
            _ = twitchUi.DisplayName.Should().Be("Twitch");
            _ = twitchUi.LocalizationModule.Should().Be("twitch");
            _ = twitchUi.DisplayNameKey.Should().Be("ui.twitch.displayName");
            _ = ((IPlatformUiModule)twitchUi).ComponentAssembly.Should().BeSameAs(typeof(TwitchPlatformUiModule).Assembly);
            _ = twitchUi.NavCategories.Should().HaveCount(2);
            _ = twitchUi.NavCategories[0].CategoryNameKey.Should().Be("ui.twitch.categories.loyalty");
            _ = twitchUi.NavCategories[1].CategoryNameKey.Should().Be("ui.twitch.categories.connection");
            _ = twitchUi.NavCategories.SelectMany(static c => c.Items).Should().Contain(static item =>
                !string.IsNullOrWhiteSpace(item.RequiredPermission)
                && item.SortOrder > 0
                && !string.IsNullOrWhiteSpace(item.TitleKey));

            IReadOnlyList<UiNavCategory> primaryCats = twitchUi.GetNavigationCategories(PlatformRole.Primary);
            IReadOnlyList<UiNavCategory> simulcastCats = twitchUi.GetNavigationCategories(PlatformRole.SimulcastPeer);
            IReadOnlyList<UiNavCategory> addonCats = twitchUi.GetNavigationCategories(PlatformRole.Addon);
            _ = primaryCats.Should().HaveCount(2);
            _ = primaryCats[0].DefaultExpanded.Should().BeTrue();
            _ = primaryCats[0].Items.Should().HaveCount(4);
            _ = primaryCats[1].DefaultExpanded.Should().BeTrue();
            _ = primaryCats[1].Items.Should().HaveCount(3);
            _ = simulcastCats.Should().HaveCount(2);
            _ = simulcastCats[0].DefaultExpanded.Should().BeFalse();
            _ = simulcastCats[0].Items.Should().HaveCount(4);
            _ = simulcastCats[1].DefaultExpanded.Should().BeFalse();
            _ = simulcastCats[1].Items.Should().HaveCount(3);
            _ = addonCats.Should().ContainSingle();
            _ = addonCats[0].DefaultExpanded.Should().BeFalse();
            _ = addonCats[0].Items.Should().ContainSingle();

            IReadOnlyList<UiDashboardWidgetDescriptor> primaryWidgets = twitchUi.GetDashboardWidgets(PlatformRole.Primary);
            IReadOnlyList<UiDashboardWidgetDescriptor> simulcastWidgets = twitchUi.GetDashboardWidgets(PlatformRole.SimulcastPeer);
            IReadOnlyList<UiDashboardWidgetDescriptor> addonWidgets = twitchUi.GetDashboardWidgets(PlatformRole.Addon);
            _ = primaryWidgets.Should().ContainSingle(static w =>
                w.WidgetId == "twitch-status"
                && w.RequiredPermission == TwitchUiPermissions.UiTwitchEventSubView
                && w.TitleKey == "ui.twitch.widgets.status");
            _ = simulcastWidgets.Should().ContainSingle();
            _ = addonWidgets.Should().BeEmpty();

            IReadOnlyList<IPlatformOAuthProvider> oauthProviders = [.. provider.GetServices<IPlatformOAuthProvider>()];
            TwitchPlatformOAuthProvider twitchOAuth = oauthProviders.OfType<TwitchPlatformOAuthProvider>().Should().ContainSingle().Subject;
            _ = twitchPlugin.RequiredPlatformScopes["twitch"].Should().BeEquivalentTo(twitchOAuth.DefaultBroadcasterScopes);
            _ = provider.GetRequiredService<IOptions<TwitchOAuthEndpointOptions>>().Value.Should().NotBeNull();

            using IServiceScope scope = provider.CreateScope();
            _ = scope.ServiceProvider.GetRequiredService<ITwitchWorkspaceSessionProvider>().Should().BeOfType<TwitchWorkspaceSessionProvider>();
            _ = scope.ServiceProvider.GetRequiredService<ITwitchManagementClient>().Should().BeOfType<TwitchManagementClient>();
            _ = provider.GetRequiredService<ITwitchStreamHistoryProvider>().Should().BeOfType<KeyValueTwitchStreamHistoryProvider>();
            _ = provider.GetRequiredService<TwitchAppTokenCache>().Should().NotBeNull();
            _ = provider.GetRequiredService<TwitchEventSubTransportResolver>().Should().NotBeNull();
            _ = provider.GetRequiredService<TwitchEventSubNotificationDispatcher>().Should().NotBeNull();
            _ = provider.GetRequiredService<EventSubConnectionPool>().Should().NotBeNull();
            _ = provider.GetRequiredService<TwitchEventSubTransportSynchronizer>().Should().NotBeNull();
            TwitchConduitCoordinator conduitCoordinator = provider.GetRequiredService<TwitchConduitCoordinator>();
            _ = provider.GetServices<IPlatformShardParticipant>().OfType<TwitchConduitCoordinator>().Should().ContainSingle().Which.Should().BeSameAs(conduitCoordinator);
            _ = provider.GetRequiredService<IInboundChatMessageIngress>().Should().NotBeNull();
            _ = provider.GetServices<IChatPlatform>().OfType<TwitchChatPlatform>().Should().ContainSingle();
            TwitchEventSubWebhookEndpointMapper webhookMapper = provider.GetServices<IPluginWebhookEndpointMapper>().OfType<TwitchEventSubWebhookEndpointMapper>().Should().ContainSingle().Subject;
            _ = webhookMapper.PluginId.Should().Be("twitch");
            _ = provider.GetServices<IChannelPointRedemptionUpdater>().OfType<TwitchChannelPointRedemptionUpdater>().Should().ContainSingle();
            _ = provider.GetServices<IRaidShoutoutPlatformProvider>().OfType<TwitchRaidShoutoutPlatformProvider>().Should().ContainSingle();
            _ = provider.GetServices<IOutboundChatInterceptor>().OfType<TwitchOutboundChatInterceptor>().Should().ContainSingle();

            IReadOnlyList<ICommandTagHandler> twitchTags =
            [
                .. provider.GetServices<ICommandTagHandler>()
                    .Where(static h => string.Equals(h.PlatformId, "twitch", StringComparison.OrdinalIgnoreCase)),
            ];
            _ = twitchTags.Should().HaveCount(32);

            IReadOnlyList<IPlatformActionHandler> twitchActions =
            [
                .. provider.GetServices<IPlatformActionHandler>()
                    .Where(static a => string.Equals(a.PlatformId, "twitch", StringComparison.OrdinalIgnoreCase)),
            ];
            _ = twitchActions.Should().HaveCount(47);
            _ = twitchActions.Select(static a => a.ActionId).Should().OnlyHaveUniqueItems();
            _ = twitchActions.Should().AllSatisfy(static a =>
                a.RequiredPermissionKey.Should().StartWith("action.twitch."));

            TwitchActionBlockPredicateProvider twitchPredicateProvider = provider
                .GetServices<IActionBlockPredicateProvider>()
                .OfType<TwitchActionBlockPredicateProvider>()
                .Should()
                .ContainSingle()
                .Subject;
            IReadOnlyList<ActionBlockPredicateDescriptor> twitchPredicates = twitchPredicateProvider.GetPredicates();
            _ = twitchPredicates.Should().HaveCount(56);
            _ = twitchPredicates.Select(static p => p.Key).Should().OnlyHaveUniqueItems();

            IActionBlockCatalog catalog = provider.GetRequiredService<IActionBlockCatalog>();
            _ = catalog.GetPredicates().Select(static p => p.Key).Should().Contain(
            [
                "Stream.IsOnline",
                "Twitch.Stream.IsLive",
                "Twitch.Channel.FollowerCount",
                "Twitch.Chat.SlowMode",
                "Twitch.Moderation.ShieldModeActive",
                "Twitch.User.IsVip",
                "Twitch.Poll.IsActive",
                "Twitch.Prediction.IsActive",
                "Twitch.Ads.SnoozeCount",
                "Twitch.ChannelPoints.RewardCost",
                "Twitch.HypeTrain.IsActive",
                "Twitch.Goals.HasActiveGoal",
                "Twitch.Charity.HasActiveCampaign",
                "Twitch.Schedule.IsOnVacation",
                "Twitch.GuestStar.IsSessionActive",
            ]);
            _ = catalog.GetPredicate("Twitch.User.IsVip:alice").Should().NotBeNull();
            _ = catalog.GetPredicate("Twitch.ChannelPoints.RewardIsEnabled:11111111-1111-1111-1111-111111111111").Should().NotBeNull();
        }
    }

    #endregion

    #region InitializeAsyncAndShutdownAsync

    [Fact]
    [Trait("Member", "InitializeAsync")]
    public async Task TwitchPlatformPluginInitializeRegistersAllTwitchActionPermissionsWithSafeDefaultDesignations()
    {
        ServiceCollection services = new();
        IConfiguration configuration = new ConfigurationBuilder().Build();
        _ = services.AddLogging();
        _ = services.AddStreamActionsCore(configuration);

        ServiceProvider provider = services.BuildServiceProvider(new ServiceProviderOptions
        {
            ValidateScopes = true,
        });
        await using (provider.ConfigureAwait(false))
        {
            using InMemoryEventBus eventBus = new(NullLogger<InMemoryEventBus>.Instance);
            TwitchPlatformPlugin plugin = new(new TwitchPlatformOAuthProvider());
            PluginManager manager = new([plugin], provider, eventBus, NullLoggerFactory.Instance);

            await manager.InitializeAllAsync(TestContext.Current.CancellationToken);

            IPermissionRegistry registry = provider.GetRequiredService<IPermissionRegistry>();
            IReadOnlyList<IPlatformActionHandler> twitchActions = TwitchActionBlockCatalogFactory.CreateDefaultActions();

            foreach (IPlatformActionHandler handler in twitchActions)
            {
                PermissionDescriptor? descriptor = registry.GetByKey(handler.RequiredPermissionKey);
                _ = descriptor.Should().NotBeNull($"permission '{handler.RequiredPermissionKey}' for '{handler.ActionId}' should be registered");
                _ = descriptor!.Category.Should().Be(PermissionCategories.Actions);
            }

            string[] broadcasterOnlyKeys =
            [
                TwitchActionPermissions.AdsStartCommercial,
                TwitchActionPermissions.AdsSnoozeNext,
                TwitchActionPermissions.RaidsStart,
                TwitchActionPermissions.RaidsCancel,
                TwitchActionPermissions.ChannelsAddVip,
                TwitchActionPermissions.ChannelsRemoveVip,
                TwitchActionPermissions.ModerationAddModerator,
                TwitchActionPermissions.ModerationRemoveModerator,
                TwitchActionPermissions.ScheduleCreateSegment,
                TwitchActionPermissions.ScheduleUpdateSegment,
                TwitchActionPermissions.ScheduleDeleteSegment,
                TwitchActionPermissions.GuestStarUpdateSettings,
                TwitchActionPermissions.GuestStarCreateSession,
                TwitchActionPermissions.GuestStarEndSession,
                TwitchActionPermissions.GuestStarSendInvite,
                TwitchActionPermissions.GuestStarDeleteInvite,
                TwitchActionPermissions.GuestStarAssignSlot,
                TwitchActionPermissions.GuestStarUpdateSlot,
                TwitchActionPermissions.GuestStarDeleteSlot,
                TwitchActionPermissions.GuestStarUpdateSlotSettings,
                TwitchActionPermissions.WhispersSend,
            ];

            foreach (string key in broadcasterOnlyKeys)
            {
                PermissionDescriptor? descriptor = registry.GetByKey(key);
                _ = descriptor.Should().NotBeNull();
                _ = descriptor!.DefaultAllowedDesignations.Should().Be(PlatformUserDesignations.Broadcaster);
                _ = (descriptor.DefaultAllowedDesignations & PlatformUserDesignations.Moderator).Should().Be(PlatformUserDesignations.None);
            }

            PermissionDescriptor? modifyChannel = registry.GetByKey(TwitchActionPermissions.ChannelsModify);
            _ = modifyChannel.Should().NotBeNull();
            _ = modifyChannel!.DefaultAllowedDesignations.Should().Be(PlatformUserDesignations.Broadcaster | PlatformUserDesignations.Moderator);

            foreach (PermissionDescriptor uiDescriptor in TwitchUiPermissions.Descriptors)
            {
                PermissionDescriptor? registered = registry.GetByKey(uiDescriptor.Key);
                _ = registered.Should().NotBeNull($"UI permission '{uiDescriptor.Key}' should be registered");
                _ = registered!.Category.Should().Be(PermissionCategories.Ui);
                _ = registered.DefaultAllowedDesignations.Should().Be(PlatformUserDesignations.Broadcaster | PlatformUserDesignations.Moderator);
            }

            await manager.ShutdownAllAsync(TestContext.Current.CancellationToken);
        }
    }

    [Fact]
    [Trait("Member", "InitializeAsync")]
    public async Task TwitchPlatformPluginInitializeAndShutdownSucceed()
    {
        ServiceProvider services = new ServiceCollection().BuildServiceProvider();
        await using (services.ConfigureAwait(false))
        {
            using InMemoryEventBus eventBus = new(NullLogger<InMemoryEventBus>.Instance);
            TwitchPlatformPlugin plugin = new(new TwitchPlatformOAuthProvider());
            PluginManager manager = new([plugin], services, eventBus, NullLoggerFactory.Instance);

            await manager.InitializeAllAsync(TestContext.Current.CancellationToken);
            _ = manager.InitializedPluginIds.Should().Contain("platform.twitch");

            await manager.ShutdownAllAsync(TestContext.Current.CancellationToken);
        }
    }

    [Fact]
    [Trait("Member", "InitializeAsync")]
    public async Task TwitchPlatformPluginWhenContextIsNullThrowsArgumentNullException()
    {
        TwitchPlatformPlugin plugin = new();

        Func<Task> action = async () => await plugin.InitializeAsync(null!, TestContext.Current.CancellationToken).ConfigureAwait(false);

        _ = await action.Should().ThrowAsync<ArgumentNullException>();
    }

    [Fact]
    [Trait("Member", "LocalizationModule")]
    public async Task StreamActionsLocalizerDiscoversEmbeddedTwitchUiCatalog()
    {
        ServiceCollection services = new();
        _ = services.AddHybridCache();
        await using ServiceProvider provider = services.BuildServiceProvider();

        CoreLocalizationOptions locOptions = new()
        {
            LocalesDirectory = Path.Combine(Path.GetTempPath(), $"missing-locales-{Guid.NewGuid():N}"),
            DefaultCulture = "en-US",
        };
        locOptions.PluginLocaleAssemblies.Add(typeof(TwitchPlatformUiModule).Assembly);

        StreamActionsLocalizer localizer = new(
            provider.GetRequiredService<HybridCache>(),
            Options.Create(locOptions),
            NullLogger<StreamActionsLocalizer>.Instance);

        TwitchPlatformUiModule uiModule = new();
        string displayName = await localizer.GetUiStringAsync(
            null,
            uiModule.LocalizationModule!,
            uiModule.DisplayNameKey!,
            "en-US",
            TestContext.Current.CancellationToken);
        string channelPointsTitle = await localizer.GetUiStringAsync(
            null,
            uiModule.LocalizationModule!,
            uiModule.NavCategories[0].Items[0].TitleKey!,
            "en-US",
            TestContext.Current.CancellationToken);

        _ = displayName.Should().Be("Twitch");
        _ = channelPointsTitle.Should().Be("Channel Points");
    }

    #endregion

    private sealed class StubPlatformEventCoordinator : IPlatformEventCoordinator
    {
        public ValueTask<PlatformEventProcessingResult> ProcessEventAsync(
            NormalizedPlatformEvent platformEvent,
            CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(new PlatformEventProcessingResult(Accepted: true));
    }

    private sealed class StubPlatformSessionCredentialProvider : IPlatformSessionCredentialProvider
    {
        public ValueTask<PlatformWorkspaceSessionCredentials?> GetSessionCredentialsAsync(
            Guid workspaceId,
            string platformId,
            CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<PlatformWorkspaceSessionCredentials?>(null);

        public ValueTask<PlatformTokenPayload?> RefreshTokenAsync(
            Guid? scopeWorkspaceId,
            string platformId,
            TokenRole role,
            CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<PlatformTokenPayload?>(null);
    }
}

