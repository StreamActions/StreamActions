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
using Microsoft.Extensions.Hosting;
using StreamActions.Abstractions.Actions;
using StreamActions.Abstractions.Commands;
using StreamActions.Abstractions.Messaging;
using StreamActions.Abstractions.Platforms;
using StreamActions.Abstractions.Plugins;
using StreamActions.Abstractions.Templates;
using StreamActions.Web.Abstractions;
using StreamActions.YouTube.UI.Abstractions;
using StreamActions.YouTube.UI.Actions;
using StreamActions.YouTube.UI.Commands;
using StreamActions.YouTube.UI.Platforms;
using StreamActions.YouTube.UI.Services;
using StreamActions.YouTube.UI.Templates;

namespace StreamActions.YouTube.UI.Plugins;

/// <summary>
/// First-party <see cref="IPluginStartup"/> registering YouTube OAuth, quota accounting, session isolation,
/// two-tier broadcast polling, gRPC live chat, chapter tracking, latest videos, Action Blocks, tags, built-in commands,
/// plugin manifest, and Blazor UI module services.
/// </summary>
public sealed class YouTubePluginStartup : IPluginStartup
{
    /// <inheritdoc/>
    public void ConfigureServices(IServiceCollection services, IPluginHostEnvironment environment)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(environment);

        _ = services.AddOptions<YouTubePluginOptions>();
        _ = services.AddOptions<YouTubeOAuthEndpointOptions>();

        services.TryAddSingleton<YouTubePlatformOAuthProvider>();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IPlatformOAuthProvider, YouTubePlatformOAuthProvider>(
            static sp => sp.GetRequiredService<YouTubePlatformOAuthProvider>()));

        services.TryAddSingleton<IYouTubeQuotaBudgetService, YouTubeQuotaBudgetService>();
        services.TryAddScoped<IYouTubeWorkspaceSessionProvider, YouTubeWorkspaceSessionProvider>();
        services.TryAddSingleton<IYouTubeChapterTracker, YouTubeChapterTracker>();
        services.TryAddSingleton<IYouTubeLatestVideosService, YouTubeLatestVideosService>();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IPlatformContentFeedProvider, YouTubeContentFeedProvider>());
        services.TryAddSingleton<YouTubeLiveChatEventNormalizer>();

        services.TryAddSingleton<YouTubeChatPlatform>();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IChatPlatform, YouTubeChatPlatform>(
            static sp => sp.GetRequiredService<YouTubeChatPlatform>()));

        services.TryAddSingleton<IYouTubeBroadcastResolver, YouTubeBroadcastResolver>();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IHostedService, YouTubeBroadcastPollingHostedService>());

        services.TryAddEnumerable(ServiceDescriptor.Singleton<IOutboundChatInterceptor, YouTubeOutboundChatInterceptor>());
        services.TryAddScoped<IYouTubeLiveManagementService, YouTubeLiveManagementService>();

        foreach (IPlatformActionHandler actionHandler in YouTubeActionBlockCatalogFactory.CreateDefaultActions())
        {
            services.TryAddEnumerable(ServiceDescriptor.Singleton(actionHandler));
        }

        services.TryAddEnumerable(ServiceDescriptor.Singleton<IActionBlockPredicateProvider, YouTubeActionBlockPredicateProvider>());

        foreach (ICommandTagHandler tagHandler in YouTubeCommandTagHandlers.CreateDefaultHandlers())
        {
            services.TryAddEnumerable(ServiceDescriptor.Singleton(tagHandler));
        }

        services.TryAddEnumerable(ServiceDescriptor.Singleton<IBuiltInCommandHandler, YouTubeMarkerCommandHandler>());

        services.TryAddSingleton<YouTubePlatformPlugin>();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IPlugin, YouTubePlatformPlugin>(
            static sp => sp.GetRequiredService<YouTubePlatformPlugin>()));

        services.TryAddSingleton<YouTubePlatformUiModule>();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IPlatformUiModule, YouTubePlatformUiModule>(
            static sp => sp.GetRequiredService<YouTubePlatformUiModule>()));
    }
}
