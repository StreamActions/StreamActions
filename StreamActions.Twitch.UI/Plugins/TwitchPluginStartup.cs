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

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using StreamActions.Abstractions.Actions;
using StreamActions.Abstractions.Messaging;
using StreamActions.Abstractions.Overlays;
using StreamActions.Abstractions.Platforms;
using StreamActions.Abstractions.Plugins;
using StreamActions.Abstractions.Templates;
using StreamActions.Twitch.UI.Abstractions;
using StreamActions.Twitch.UI.Actions;
using StreamActions.Twitch.UI.EventSub;
using StreamActions.Twitch.UI.Overlays;
using StreamActions.Twitch.UI.Platforms;
using StreamActions.Twitch.UI.Services;
using StreamActions.Twitch.UI.Templates;
using StreamActions.Web.Abstractions;

namespace StreamActions.Twitch.UI.Plugins;

/// <summary>
/// First-party <see cref="IPluginStartup"/> registering Twitch OAuth, session, EventSub, stream history, tag, action, platform provider, plugin, and UI module services.
/// </summary>
public sealed class TwitchPluginStartup : IPluginStartup
{
    /// <inheritdoc/>
    public void ConfigureServices(IServiceCollection services, IPluginHostEnvironment environment)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(environment);

        _ = services.AddOptions<TwitchOAuthEndpointOptions>();
        _ = services.AddOptions<EventSubConnectionPoolOptions>();
        _ = services.AddOptions<TwitchEventSubWebhookOptions>();
        _ = services.AddOptions<TwitchConduitCoordinatorOptions>();

        services.TryAddSingleton<TwitchAppTokenCache>();
        services.TryAddSingleton<TwitchPlatformOAuthProvider>();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IPlatformOAuthProvider, TwitchPlatformOAuthProvider>(
            static sp => sp.GetRequiredService<TwitchPlatformOAuthProvider>()));

        services.TryAddScoped<ITwitchWorkspaceSessionProvider, TwitchWorkspaceSessionProvider>();
        services.TryAddScoped<ITwitchManagementClient, TwitchManagementClient>();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IChatPlatform, TwitchChatPlatform>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IOutboundChatInterceptor, TwitchOutboundChatInterceptor>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IChannelPointRedemptionUpdater, TwitchChannelPointRedemptionUpdater>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IRaidShoutoutPlatformProvider, TwitchRaidShoutoutPlatformProvider>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IPlatformContentFeedProvider, TwitchContentFeedProvider>());
        services.TryAddSingleton<TwitchEmoteProvider>();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IEmoteProvider, TwitchEmoteProvider>(
            static sp => sp.GetRequiredService<TwitchEmoteProvider>()));
        services.TryAddSingleton<TwitchCheermoteCatalogService>();
        services.TryAddSingleton<ITwitchStreamHistoryProvider, KeyValueTwitchStreamHistoryProvider>();

        services.TryAddSingleton<TwitchEventSubTransportResolver>();
        services.TryAddSingleton<TwitchEventSubNotificationDispatcher>();
        services.TryAddSingleton<EventSubConnectionPool>();
        services.TryAddSingleton<TwitchEventSubTransportSynchronizer>();
        services.TryAddSingleton<TwitchConduitCoordinator>();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IPlatformShardParticipant, TwitchConduitCoordinator>(
            static sp => sp.GetRequiredService<TwitchConduitCoordinator>()));
        services.TryAddSingleton<TwitchEventSubWebhookEndpointMapper>();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IPluginWebhookEndpointMapper, TwitchEventSubWebhookEndpointMapper>(
            static sp => sp.GetRequiredService<TwitchEventSubWebhookEndpointMapper>()));

        foreach (ICommandTagHandler handler in TwitchTagRegistryFactory.CreateDefaultHandlers())
        {
            services.TryAddEnumerable(ServiceDescriptor.Singleton(handler));
        }

        foreach (IPlatformActionHandler actionHandler in TwitchActionBlockCatalogFactory.CreateDefaultActions())
        {
            services.TryAddEnumerable(ServiceDescriptor.Singleton(actionHandler));
        }

        services.TryAddEnumerable(ServiceDescriptor.Singleton<IActionBlockPredicateProvider, TwitchActionBlockPredicateProvider>());

        services.TryAddSingleton<TwitchPlatformPlugin>();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IPlugin, TwitchPlatformPlugin>(
            static sp => sp.GetRequiredService<TwitchPlatformPlugin>()));

        services.TryAddSingleton<TwitchPlatformUiModule>();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IPlatformUiModule, TwitchPlatformUiModule>(
            static sp => sp.GetRequiredService<TwitchPlatformUiModule>()));
    }
}
