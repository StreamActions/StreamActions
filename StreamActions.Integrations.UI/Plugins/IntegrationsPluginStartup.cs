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

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using StreamActions.Abstractions.Actions;
using StreamActions.Abstractions.Commands;
using StreamActions.Abstractions.Platforms;
using StreamActions.Abstractions.Plugins;
using StreamActions.Abstractions.Templates;
using StreamActions.Integrations.UI.Actions;
using StreamActions.Integrations.UI.Commands;
using StreamActions.Integrations.UI.Endpoints;
using StreamActions.Integrations.UI.Services;
using StreamActions.Integrations.UI.Services.Social;
using StreamActions.Integrations.UI.Services.Webhooks;
using StreamActions.Integrations.UI.Templates;
using StreamActions.Web.Abstractions;

namespace StreamActions.Integrations.UI.Plugins;

/// <summary>
/// First-party <see cref="IPluginStartup"/> registering the external integrations ledger, concrete <see cref="ITipProvider"/>,
/// event subscriber, aggregator deduplication, realtime tip normalization, shared Streamlabs socket coordination,
/// bounded inbound webhook dispatcher and endpoint mapper, overlay cup visual helper, shared social media framework
/// (polling, auto-posting, repost rewards, content feed providers, Action Block handlers, and built-in commands),
/// 11 template tag handlers, 15 modular per-provider <see cref="IPlugin"/> registrations, and Blazor UI module.
/// </summary>
public sealed class IntegrationsPluginStartup : IPluginStartup
{
    /// <inheritdoc/>
    public void ConfigureServices(IServiceCollection services, IPluginHostEnvironment environment)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(environment);

        services.TryAddSingleton<IWorkspaceIntegrationLedgerService, WorkspaceIntegrationLedgerService>();
        services.TryAddSingleton<ITipProvider, WorkspaceTipProvider>();
        services.TryAddSingleton<IWorkspaceAggregatorDeduplicationService, WorkspaceAggregatorDeduplicationService>();
        services.TryAddSingleton<IRealtimeTipNormalizationService, RealtimeTipNormalizationService>();
        services.TryAddSingleton<SharedStreamlabsSocketManager>();
        services.TryAddSingleton<ICharityIntegrationService, CharityIntegrationService>();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IHostedService, IntegrationLedgerEventSubscriber>());

        services.TryAddSingleton<IntegrationWebhookDispatcher>();
        services.TryAddSingleton<IIntegrationWebhookDispatcher>(
            static sp => sp.GetRequiredService<IntegrationWebhookDispatcher>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IHostedService, IntegrationWebhookDispatcher>(
            static sp => sp.GetRequiredService<IntegrationWebhookDispatcher>()));

        services.TryAddEnumerable(ServiceDescriptor.Singleton<IIntegrationWebhookHandler, KofiWebhookHandler>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IIntegrationWebhookHandler, PatreonWebhookHandler>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IIntegrationWebhookHandler, BuyMeACoffeeWebhookHandler>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IIntegrationWebhookHandler, FourthwallWebhookHandler>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IIntegrationWebhookHandler, ThroneWebhookHandler>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IIntegrationWebhookHandler, TiltifyWebhookHandler>());

        services.TryAddEnumerable(ServiceDescriptor.Singleton<IPluginWebhookEndpointMapper, IntegrationWebhookEndpointMapper>());
        services.TryAddSingleton<IIntegrationOverlayCupHelper, IntegrationOverlayCupHelper>();

        services.TryAddSingleton<ISocialWorkspaceConfigStore, SocialWorkspaceConfigStore>();
        services.TryAddSingleton<ISocialWorkspacePlatformResolver, DefaultSocialWorkspacePlatformResolver>();
        services.TryAddSingleton<ISocialRepostRewardService, SocialRepostRewardService>();
        services.TryAddSingleton<ISocialPollerService, SocialPollerService>();
        services.TryAddSingleton<ISocialAutoPostService, SocialAutoPostService>();
        services.TryAddSingleton<IIntegrationsManagementService, IntegrationsManagementService>();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IHostedService, SocialPollerHostedService>());

        services.TryAddEnumerable(ServiceDescriptor.Singleton<IPlatformContentFeedProvider, MastodonContentFeedProvider>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IPlatformContentFeedProvider, BlueskyContentFeedProvider>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IPlatformContentFeedProvider, ThreadsContentFeedProvider>());

        services.TryAddEnumerable(ServiceDescriptor.Singleton<IPlatformActionHandler, MastodonPostStatusActionHandler>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IPlatformActionHandler, BlueskyPostActionHandler>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IPlatformActionHandler, ThreadsPostActionHandler>());

        services.TryAddEnumerable(ServiceDescriptor.Singleton<IBuiltInCommandHandler, SocialBuiltInCommandHandler>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IBuiltInCommandHandler, MastodonBuiltInCommandHandler>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IBuiltInCommandHandler, BlueskyBuiltInCommandHandler>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IBuiltInCommandHandler, ThreadsBuiltInCommandHandler>());

        foreach (ICommandTagHandler tagHandler in IntegrationCommandTagHandlers.CreateDefaultHandlers())
        {
            services.TryAddEnumerable(ServiceDescriptor.Singleton(tagHandler));
        }

        IntegrationProviderPlugins.RegisterAll(services);

        services.TryAddSingleton<IntegrationsPlatformUiModule>();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IPlatformUiModule, IntegrationsPlatformUiModule>(
            static sp => sp.GetRequiredService<IntegrationsPlatformUiModule>()));
    }
}
