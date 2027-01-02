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
using Microsoft.Extensions.Caching.Hybrid;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using StreamActions.Abstractions.Commands;
using StreamActions.Abstractions.Events;
using StreamActions.Abstractions.Permissions;
using StreamActions.Abstractions.Platforms;
using StreamActions.Abstractions.Plugins;
using StreamActions.Abstractions.Storage;
using StreamActions.Abstractions.Templates;
using StreamActions.Core.Configuration;
using StreamActions.Core.Events;
using StreamActions.Core.Localization;
using StreamActions.Core.Permissions;
using StreamActions.Daemon.Services;
using StreamActions.Integrations.Common;
using StreamActions.Integrations.UI.Endpoints;
using StreamActions.Integrations.UI.Plugins;
using StreamActions.Integrations.UI.Services;
using StreamActions.Integrations.UI.Tests.TestDoubles;
using StreamActions.Web.Abstractions;
using Xunit;
using CoreLocalizationOptions = StreamActions.Core.Configuration.LocalizationOptions;
using XunitTestContext = Xunit.TestContext;

namespace StreamActions.Integrations.UI.Tests.Plugins;

/// <summary>
/// Tests for <see cref="IntegrationsPluginStartup"/> discovery, DI registration, modular plugins, UI module metadata, and embedded locales.
/// </summary>
public sealed class IntegrationsPluginStartupTests
{
    #region DiscoverAndConfigure

    /// <summary>
    /// Verifies that <see cref="PluginStartupHost.DiscoverAndConfigure"/> discovers <see cref="IntegrationsPluginStartup"/>
    /// and registers the tip provider, ledger service, hosted services, webhook mapper, overlay cup helper,
    /// all 15 modular provider plugins, the UI module, and all 11 template tag handlers without DI cycles.
    /// </summary>
    /// <returns>A task representing the asynchronous test execution.</returns>
    [Fact]
    [Trait("Member", "DiscoverAndConfigure")]
    public async Task DiscoverAndConfigure_WhenIntegrationsAssemblyProvided_RegistersAllServicesPluginsUiEndpointsTagsAndPermissions()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        ServiceCollection services = [];
        _ = services.AddLogging();
        _ = services.AddHybridCache();
        _ = services.AddSingleton<IEventBus, InMemoryEventBus>();
        _ = services.AddSingleton<IPermissionRegistry, PermissionRegistry>();
        _ = services.AddSingleton<IWorkspaceKeyValueStore>(static _ => new InMemoryWorkspaceKeyValueStore());

        BootstrapOptions bootstrapOptions = new()
        {
            Paths = new PathBootstrapOptions
            {
                DataDir = Path.Combine(Path.GetTempPath(), $"sa-int-tests-{Guid.NewGuid():N}"),
            },
        };

        IReadOnlyList<IPluginStartup> startups = PluginStartupHost.DiscoverAndConfigure(
            services,
            [typeof(IntegrationsPluginStartup).Assembly],
            bootstrapOptions);

        _ = startups.Should().ContainSingle()
            .Which.Should().BeOfType<IntegrationsPluginStartup>();

        ServiceProvider provider = services.BuildServiceProvider(new ServiceProviderOptions
        {
            ValidateScopes = true,
            ValidateOnBuild = true,
        });

        await using (provider.ConfigureAwait(true))
        {
            _ = provider.GetRequiredService<IWorkspaceIntegrationLedgerService>()
                .Should().BeOfType<WorkspaceIntegrationLedgerService>();
            _ = provider.GetRequiredService<ITipProvider>()
                .Should().BeOfType<WorkspaceTipProvider>();
            _ = provider.GetRequiredService<IIntegrationWebhookDispatcher>()
                .Should().BeOfType<IntegrationWebhookDispatcher>();
            _ = provider.GetRequiredService<IIntegrationOverlayCupHelper>()
                .Should().BeOfType<IntegrationOverlayCupHelper>();

            IReadOnlyList<IHostedService> hostedServices = [.. provider.GetServices<IHostedService>()];
            _ = hostedServices.OfType<IntegrationLedgerEventSubscriber>().Should().ContainSingle();
            _ = hostedServices.OfType<IntegrationWebhookDispatcher>().Should().ContainSingle();

            IReadOnlyList<IPluginWebhookEndpointMapper> endpointMappers = [.. provider.GetServices<IPluginWebhookEndpointMapper>()];
            IntegrationWebhookEndpointMapper webhookMapper = endpointMappers.OfType<IntegrationWebhookEndpointMapper>().Should().ContainSingle().Subject;
            _ = webhookMapper.PluginId.Should().Be("integrations");

            IReadOnlyList<IntegrationProviderPluginBase> integrationPlugins =
            [
                .. provider.GetServices<IPlugin>().OfType<IntegrationProviderPluginBase>(),
            ];
            string[] expectedPluginIds = [.. IntegrationProviderIds.All.Select(static id => $"integration.{id}")];
            _ = integrationPlugins.Should().HaveCount(15);
            _ = integrationPlugins.Select(static p => p.Id).Should().BeEquivalentTo(expectedPluginIds);

            IPermissionRegistry permissionRegistry = provider.GetRequiredService<IPermissionRegistry>();
            TestPluginContext pluginContext = new(provider, provider.GetRequiredService<IEventBus>());
            foreach (IntegrationProviderPluginBase plugin in integrationPlugins)
            {
                await plugin.InitializeAsync(pluginContext, ct);
                await plugin.ShutdownAsync(ct);
            }

            foreach (PermissionDescriptor descriptor in IntegrationsUiPermissions.Descriptors)
            {
                _ = permissionRegistry.GetByKey(descriptor.Key).Should().NotBeNull($"permission '{descriptor.Key}' must be registered");
            }

            IntegrationsPlatformUiModule uiModule = provider.GetServices<IPlatformUiModule>()
                .OfType<IntegrationsPlatformUiModule>()
                .Should().ContainSingle()
                .Subject;
            _ = uiModule.PlatformId.Should().Be("integrations");
            _ = uiModule.DisplayName.Should().Be("Integrations");
            _ = uiModule.LocalizationModule.Should().Be("integrations");
            _ = uiModule.DisplayNameKey.Should().Be("ui.integrations.displayName");
            _ = uiModule.GetNavigationCategories(PlatformRole.Primary)
                .SelectMany(static c => c.Items)
                .Select(static i => i.Route)
                .Should().BeEquivalentTo(["/integrations/tips", "/integrations/charity", "/integrations/social"]);
            _ = uiModule.GetDashboardWidgets(PlatformRole.Primary)
                .Should().ContainSingle(static w => w.WidgetId == "integrations-diagnostics");

            IReadOnlyList<ICommandTagHandler> tagHandlers = [.. provider.GetServices<ICommandTagHandler>()];
            _ = tagHandlers.Select(static h => h.TagName).Should().Contain(
            [
                "last_charity_donation",
                "charity_total",
                "charity_goal",
                "last_merch",
                "last_wishlist_gift",
                "social_last_post",
                "social_last_mention",
                "social_last_repost",
                "mastodon_last_post",
                "bluesky_last_post",
                "threads_last_post",
            ]);
            _ = tagHandlers.Should().HaveCount(11);
        }
    }

    #endregion DiscoverAndConfigure

    #region LocalizationModule

    /// <summary>
    /// Verifies that <see cref="StreamActionsLocalizer"/> discovers and resolves the embedded <c>locales/en-US/integrations.json</c> catalog.
    /// </summary>
    /// <returns>A task representing the asynchronous test execution.</returns>
    [Fact]
    [Trait("Member", "LocalizationModule")]
    public async Task StreamActionsLocalizer_WhenIntegrationsUiAssemblyRegistered_ResolvesEmbeddedEnUsCatalog()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        ServiceCollection services = [];
        _ = services.AddHybridCache();
        await using ServiceProvider provider = services.BuildServiceProvider();

        CoreLocalizationOptions locOptions = new()
        {
            LocalesDirectory = Path.Combine(Path.GetTempPath(), $"missing-locales-{Guid.NewGuid():N}"),
            DefaultCulture = "en-US",
        };
        locOptions.PluginLocaleAssemblies.Add(typeof(IntegrationsPlatformUiModule).Assembly);

        StreamActionsLocalizer localizer = new(
            provider.GetRequiredService<HybridCache>(),
            Options.Create(locOptions),
            NullLogger<StreamActionsLocalizer>.Instance);

        IntegrationsPlatformUiModule uiModule = new();
        string displayName = await localizer.GetUiStringAsync(null, uiModule.LocalizationModule!, uiModule.DisplayNameKey!, "en-US", ct);
        string tipsTitle = await localizer.GetUiStringAsync(null, uiModule.LocalizationModule!, uiModule.NavCategories[0].Items[0].TitleKey!, "en-US", ct);
        string charityTitle = await localizer.GetUiStringAsync(null, uiModule.LocalizationModule!, uiModule.NavCategories[1].Items[0].TitleKey!, "en-US", ct);
        string socialTitle = await localizer.GetUiStringAsync(null, uiModule.LocalizationModule!, uiModule.NavCategories[2].Items[0].TitleKey!, "en-US", ct);
        string widgetTitle = await localizer.GetUiStringAsync(null, uiModule.LocalizationModule!, uiModule.DashboardWidgets[0].TitleKey!, "en-US", ct);

        _ = displayName.Should().Be("Integrations");
        _ = tipsTitle.Should().Be("Tips & Commerce");
        _ = charityTitle.Should().Be("Charity Campaigns");
        _ = socialTitle.Should().Be("Social Media");
        _ = widgetTitle.Should().Be("Integrations Diagnostics");
    }

    #endregion LocalizationModule
}
