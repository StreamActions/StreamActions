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
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using StreamActions.Abstractions.Actions;
using StreamActions.Abstractions.Messaging;
using StreamActions.Abstractions.Platforms;
using StreamActions.Abstractions.Plugins;
using StreamActions.Discord.RateLimiting;
using StreamActions.Discord.UI.Abstractions;
using StreamActions.Discord.UI.Actions;
using StreamActions.Discord.UI.Platforms;
using StreamActions.Discord.UI.Services;
using StreamActions.Web.Abstractions;

namespace StreamActions.Discord.UI.Plugins;

/// <summary>
/// First-party <see cref="IPluginStartup"/> registering Discord OAuth, guild onboarding, per-workspace rate-limited
/// bot sessions, sharded Gateway &amp; REST <see cref="IChatPlatform"/>, outbound slash-command interception,
/// role mapping/panels/sync, slash command sync &amp; interaction routing, bounded message caching, audit logging,
/// community automation, live announcements, content feed posting, chat relay, Action Block triggers/handlers,
/// plugin metadata, and Blazor UI module services.
/// </summary>
public sealed class DiscordPluginStartup : IPluginStartup
{
    /// <inheritdoc/>
    public void ConfigureServices(IServiceCollection services, IPluginHostEnvironment environment)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(environment);

        _ = services.AddOptions<DiscordPluginOptions>();
        _ = services.AddOptions<DiscordOAuthEndpointOptions>();

        services.TryAddSingleton(static sp => new DiscordRateLimiter(new DiscordRateLimitOptions
        {
            TimeProvider = sp.GetService<TimeProvider>() ?? TimeProvider.System,
        }));

        services.TryAddSingleton<DiscordPlatformOAuthProvider>();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IPlatformOAuthProvider, DiscordPlatformOAuthProvider>(
            static sp => sp.GetRequiredService<DiscordPlatformOAuthProvider>()));

        services.TryAddScoped<DiscordGuildOnboardingService>();
        services.TryAddScoped<IDiscordWorkspaceSessionProvider, DiscordWorkspaceSessionProvider>();
        services.TryAddScoped<IDiscordManagementService, DiscordManagementService>();

        services.TryAddSingleton<DiscordWebhookGuardService>();
        services.TryAddSingleton<DiscordRoleMappingService>();
        services.TryAddSingleton<DiscordMessageCacheService>();
        services.TryAddSingleton<DiscordAuditLogService>();
        services.TryAddSingleton<DiscordCommunityAutomationService>();
        services.TryAddSingleton<DiscordRolePanelService>();
        services.TryAddSingleton<IDiscordSlashCommandSyncService, DiscordSlashCommandSyncService>();
        services.TryAddSingleton<DiscordInteractionRouterService>();
        services.TryAddSingleton<DiscordRoleSyncService>();
        services.TryAddSingleton<DiscordLiveAnnouncementService>();
        services.TryAddSingleton<DiscordContentFeedPosterService>();
        services.TryAddSingleton<DiscordChatRelayService>();

        services.TryAddSingleton(static sp => new DiscordChatPlatform(
            sp,
            sp.GetRequiredService<IServiceScopeFactory>(),
            sp.GetRequiredService<IWorkspacePlatformRegistry>(),
            sp.GetRequiredService<DiscordMessageCacheService>(),
            sp.GetRequiredService<DiscordAuditLogService>(),
            sp.GetRequiredService<DiscordCommunityAutomationService>(),
            sp.GetRequiredService<DiscordInteractionRouterService>(),
            sp.GetRequiredService<DiscordRolePanelService>(),
            sp.GetRequiredService<DiscordRoleMappingService>(),
            sp.GetService<DiscordChatRelayService>(),
            sp.GetService<INodeTopology>(),
            shardRouter: null,
            sp.GetService<IOptions<DiscordOAuthEndpointOptions>>(),
            sp.GetService<IOptions<DiscordPluginOptions>>(),
            sp.GetService<TimeProvider>(),
            sp.GetService<ILogger<DiscordChatPlatform>>(),
            sp.GetService<IPlatformShardLeaseStore>(),
            partitionLeaseCoordinator: null));
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IChatPlatform, DiscordChatPlatform>(
            static sp => sp.GetRequiredService<DiscordChatPlatform>()));
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IPlatformShardParticipant, DiscordChatPlatform>(
            static sp => sp.GetRequiredService<DiscordChatPlatform>()));

        services.TryAddEnumerable(ServiceDescriptor.Singleton<IOutboundChatInterceptor, DiscordOutboundChatInterceptor>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IHostedService, DiscordBackgroundSyncHostedService>());

        services.TryAddEnumerable(ServiceDescriptor.Singleton<IActionBlockTriggerProvider, DiscordActionBlockTriggerProvider>());
        foreach (IPlatformActionHandler actionHandler in DiscordActionBlockCatalogFactory.CreateDefaultActions())
        {
            services.TryAddEnumerable(ServiceDescriptor.Singleton(actionHandler));
        }

        services.TryAddSingleton<DiscordPlatformPlugin>();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IPlugin, DiscordPlatformPlugin>(
            static sp => sp.GetRequiredService<DiscordPlatformPlugin>()));

        services.TryAddSingleton<DiscordPlatformUiModule>();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IPlatformUiModule, DiscordPlatformUiModule>(
            static sp => sp.GetRequiredService<DiscordPlatformUiModule>()));
    }
}
