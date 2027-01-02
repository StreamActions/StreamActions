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

using Microsoft.Extensions.Caching.Hybrid;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using StreamActions.Core.Actions;
using StreamActions.Core.Auth;
using StreamActions.Core.Betting;
using StreamActions.Core.Caching;
using StreamActions.Core.Cluster;
using StreamActions.Core.Commands;
using StreamActions.Core.Configuration;
using StreamActions.Core.Counters;
using StreamActions.Core.Engagement;
using StreamActions.Core.Events;
using StreamActions.Core.Http;
using StreamActions.Core.Localization;
using StreamActions.Core.Loyalty;
using StreamActions.Core.Messaging;
using StreamActions.Core.Migration;
using StreamActions.Core.Migration.Importers;
using StreamActions.Core.Minigames;
using StreamActions.Core.Moderation;
using StreamActions.Core.Obs;
using StreamActions.Core.Overlays;
using StreamActions.Core.Permissions;
using StreamActions.Core.Platforms;
using StreamActions.Core.Plugins;
using StreamActions.Core.Polls;
using StreamActions.Core.Queues;
using StreamActions.Core.Quotes;
using StreamActions.Core.Raffles;
using StreamActions.Core.Scripting;
using StreamActions.Core.Security;
using StreamActions.Core.SongRequests;
using StreamActions.Core.Templates;
using StreamActions.Core.Timers;
using StreamActions.Core.Triggers;
using StreamActions.Core.Updates;
using StreamActions.Core.Workspaces;

namespace StreamActions.Core;

/// <summary>
/// Dependency injection registration extensions for <c>StreamActions.Core</c> services.
/// </summary>
public static class ServiceCollectionExtensions
{
    /// <summary>
    /// Registers core StreamActions infrastructure services, configuration options, and caching.
    /// </summary>
    /// <param name="services">The service collection to populate.</param>
    /// <param name="configuration">The application configuration root.</param>
    /// <returns>The updated <see cref="IServiceCollection"/> for chaining.</returns>
    public static IServiceCollection AddStreamActionsCore(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        services.TryAddSingleton(TimeProvider.System);
        _ = services.AddOptions<BootstrapOptions>()
            .Bind(configuration.GetSection(BootstrapOptions.SectionName));
        _ = services.AddOptions<LocalizationOptions>()
            .Bind(configuration.GetSection(LocalizationOptions.SectionName));
        services.TryAddSingleton<ISecretRedactor, SecretRedactor>();
        services.TryAddSingleton<IPqcRuntimeCapabilities, RuntimePqcCapabilities>();
        services.TryAddSingleton<CryptoPostureOptions>();
        services.TryAddSingleton<ICryptoPostureService, CryptoPostureService>();
        services.TryAddSingleton<IEventBus, InMemoryEventBus>();
        services.TryAddSingleton<IEventReplayDeduplicationService, EventReplayDeduplicationService>();
        services.TryAddSingleton<IGiftSubDebounceAggregator, GiftSubDebounceAggregator>();
        services.TryAddSingleton<IChannelPointRedemptionLifecycleService, ChannelPointRedemptionLifecycleService>();
        services.TryAddSingleton<IRaidShoutoutService, RaidShoutoutService>();
        services.TryAddSingleton<IPlatformEventCoordinator, PlatformEventCoordinator>();
        services.TryAddSingleton<StreamLifecycleCoordinatorHostedService>();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IHostedService, StreamLifecycleCoordinatorHostedService>(static sp => sp.GetRequiredService<StreamLifecycleCoordinatorHostedService>()));
        services.TryAddSingleton<INodeTopology, DefaultNodeTopology>();
        services.TryAddSingleton<INodeLifecycleState, NodeLifecycleState>();
        services.TryAddSingleton<IClusterLeaseStore, InMemoryClusterLeaseStore>();
        services.TryAddSingleton<IPlatformConduitStateStore, InMemoryPlatformConduitStateStore>();
        services.TryAddSingleton<IPlatformShardLeaseStore, InMemoryPlatformShardLeaseStore>();
        services.TryAddSingleton<IPlatformShardingSettingsProvider, InstanceSettingsPlatformShardingSettingsProvider>();
        services.TryAddSingleton(static sp => new PlatformShardCoordinatorHostedService(
            sp,
            sp.GetRequiredService<IPlatformShardLeaseStore>(),
            sp.GetRequiredService<INodeTopology>(),
            sp.GetRequiredService<INodeLifecycleState>(),
            sp.GetRequiredService<IOptions<BootstrapOptions>>(),
            sp.GetService<IInstanceSettingsService>(),
            sp.GetService<TimeProvider>(),
            sp.GetService<ILogger<PlatformShardCoordinatorHostedService>>()));
        services.TryAddSingleton<INodeLoadScoreProvider>(static sp => sp.GetRequiredService<PlatformShardCoordinatorHostedService>());
        services.TryAddSingleton<IPlatformShardMetricsProvider>(static sp => sp.GetRequiredService<PlatformShardCoordinatorHostedService>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IHostedService, PlatformShardCoordinatorHostedService>(static sp => sp.GetRequiredService<PlatformShardCoordinatorHostedService>()));
        services.TryAddSingleton<DynamicPartitionLeaseCoordinator>();
        services.TryAddSingleton<IPartitionLeaseCoordinator>(static sp => sp.GetRequiredService<DynamicPartitionLeaseCoordinator>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IHostedService, DynamicPartitionLeaseCoordinator>(static sp => sp.GetRequiredService<DynamicPartitionLeaseCoordinator>()));
        services.TryAddSingleton<IWorkspaceShardRouter, DefaultWorkspaceShardRouter>();
        services.TryAddSingleton<IPluginManager, PluginManager>();
        services.TryAddSingleton<IHostRestartCoordinator, NullHostRestartCoordinator>();
        services.TryAddSingleton<IExternalPluginRuntimeRegistry, ExternalPluginRuntimeRegistry>();
        services.TryAddSingleton<PluginSignatureService>();
        services.TryAddSingleton<PluginArchiveValidator>();
        services.TryAddSingleton<PluginTrustedKeyMirror>();
        services.TryAddSingleton<IPluginRepositoryStore, InMemoryPluginRepositoryStore>();
        services.TryAddSingleton<IPluginStateStore, InMemoryPluginStateStore>();
        services.TryAddSingleton<PluginRepositoryManager>();
        services.TryAddSingleton<IPluginRepositoryManager>(static sp => sp.GetRequiredService<PluginRepositoryManager>());
        services.TryAddSingleton<PluginRepositoryUpdateScanner>();
        services.TryAddSingleton<IPluginRepositoryUpdateScanner>(static sp => sp.GetRequiredService<PluginRepositoryUpdateScanner>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IHostedService, PluginRepositoryUpdateScanner>(static sp => sp.GetRequiredService<PluginRepositoryUpdateScanner>()));
        services.TryAddSingleton<AppUpdateScanner>();
        services.TryAddSingleton<IAppUpdateScanner>(static sp => sp.GetRequiredService<AppUpdateScanner>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IHostedService, AppUpdateScanner>(static sp => sp.GetRequiredService<AppUpdateScanner>()));
        services.TryAddSingleton<IPermissionRegistry, PermissionRegistry>();
        services.TryAddScoped<IPermissionService, PermissionService>();
        services.TryAddScoped<IOAuthClientConfigResolver, OAuthClientConfigResolver>();
        services.TryAddScoped<IPlatformSessionCredentialProvider, PlatformSessionCredentialProvider>();
        services.TryAddScoped<IBotCredentialResolver, BotCredentialResolver>();
        services.TryAddSingleton<IWorkspacePlatformRegistry, WorkspacePlatformRegistry>();
        services.TryAddSingleton<IPlatformRoleRosterSync, PlatformRoleRosterSync>();
        services.TryAddSingleton<IPlatformEngagementBridge, PlatformEngagementBridge>();
        services.TryAddSingleton<IPlatformModerationEvaluator, PlatformModerationEvaluator>();
        services.TryAddSingleton<ITokenLifecycleService, TokenLifecycleService>();
        services.TryAddSingleton<IScopeDriftDetector, ScopeDriftDetector>();
        services.TryAddScoped<IWorkspaceAccessService, WorkspaceAccessService>();
        services.TryAddSingleton<ITotpService, TotpService>();
        services.TryAddScoped<IMfaPolicyService, MfaPolicyService>();
        services.TryAddScoped<IAccountLockoutService, AccountLockoutService>();
        services.TryAddSingleton<IVerifierTokenService, VerifierTokenService>();
        services.TryAddSingleton<IStreamActionsLocalizer>(static sp => new StreamActionsLocalizer(
            sp.GetRequiredService<HybridCache>(),
            sp.GetRequiredService<IOptions<LocalizationOptions>>(),
            sp.GetRequiredService<ILogger<StreamActionsLocalizer>>(),
            sp.GetService<IWorkspaceStore>(),
            sp.GetService<IWorkspaceKeyValueStore>(),
            sp.GetService<IOptions<BootstrapOptions>>(),
            sp.GetService<IPluginManager>,
            sp.GetService<IClusterCacheInvalidator>()));
        services.TryAddSingleton<IStringLocalizer>(static sp => sp.GetRequiredService<IStreamActionsLocalizer>());
        services.TryAddSingleton<ILocalizationCatalogExplorer>(static sp => (ILocalizationCatalogExplorer)sp.GetRequiredService<IStreamActionsLocalizer>());
        services.TryAddSingleton<IWorkspaceLocalizationArchiveService, WorkspaceLocalizationArchiveService>();
        services.TryAddSingleton<IWorkspaceBackupBlobStore>(static sp =>
        {
            IOptions<BootstrapOptions> bootstrapOptions = sp.GetRequiredService<IOptions<BootstrapOptions>>();
            return bootstrapOptions.Value.MediaStorage.Provider == MediaStorageProvider.S3
                ? new S3WorkspaceBackupBlobStore(
                    bootstrapOptions,
                    sp.GetService<HttpClient>(),
                    sp.GetService<TimeProvider>())
                : new LocalFileSystemWorkspaceBackupBlobStore(bootstrapOptions);
        });
        services.TryAddSingleton<WorkspaceBackupService>(static sp => new WorkspaceBackupService(
            sp.GetRequiredService<IWorkspaceBackupBlobStore>(),
            sp.GetRequiredService<TimeProvider>(),
            sp.GetRequiredService<ILogger<WorkspaceBackupService>>(),
            sp.GetService<IWorkspaceBackupJobStore>(),
            sp.GetService<IWorkspaceStore>(),
            sp.GetService<IPermissionStore>(),
            sp.GetService<IInstanceSettingsService>(),
            sp.GetService<IEventBus>(),
            sp.GetService<IAuditLogService>()));
        services.TryAddSingleton<IWorkspaceBackupService>(static sp => sp.GetRequiredService<WorkspaceBackupService>());
        services.TryAddSingleton<WorkspaceBackupWorkerHostedService>(static sp => new WorkspaceBackupWorkerHostedService(
            sp.GetRequiredService<WorkspaceBackupService>(),
            sp.GetRequiredService<IWorkspaceBackupBlobStore>(),
            sp.GetRequiredService<IOptions<BootstrapOptions>>(),
            sp.GetRequiredService<TimeProvider>(),
            sp.GetRequiredService<ILogger<WorkspaceBackupWorkerHostedService>>(),
            sp.GetService<IWorkspaceBackupJobStore>(),
            sp.GetService<IWorkspacePortableArchiveService>()));
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IHostedService, WorkspaceBackupWorkerHostedService>(static sp => sp.GetRequiredService<WorkspaceBackupWorkerHostedService>()));
        services.TryAddSingleton<IHostBoundPortsProvider>(EmptyHostBoundPortsProvider.Instance);
        services.TryAddSingleton<ISafeExternalHttpClient, SafeExternalHttpClient>();
        services.TryAddSingleton<IAuditLogRollbackService, AuditLogRollbackService>();
        services.TryAddSingleton<DefaultStreamStatusProvider>();
        services.TryAddSingleton<StreamSessionTracker>();
        services.TryAddSingleton<IStreamSessionTracker>(static sp => sp.GetRequiredService<StreamSessionTracker>());
        services.TryAddSingleton<IStreamStatusProvider>(static sp => sp.GetRequiredService<StreamSessionTracker>());
        _ = services.AddOptions<OutboundChatDispatcherOptions>();
        services.TryAddSingleton<OutboundChatDispatcher>();
        services.TryAddSingleton<IOutboundChatDispatcher>(static sp => sp.GetRequiredService<OutboundChatDispatcher>());
        services.TryAddSingleton<IOutboundChatInterceptionEvaluator>(static sp => sp.GetRequiredService<OutboundChatDispatcher>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IHostedService, OutboundChatDispatcher>(static sp => sp.GetRequiredService<OutboundChatDispatcher>()));
        _ = services.AddHybridCache();
        services.TryAddSingleton<IClusterCacheInvalidator, ClusterCacheInvalidator>();
        services.TryAddSingleton<ClusterCacheInvalidationHostedService>();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IHostedService, ClusterCacheInvalidationHostedService>(static sp => sp.GetRequiredService<ClusterCacheInvalidationHostedService>()));

        foreach (ICommandTagHandler handler in CoreTagRegistryFactory.CreateDefaultHandlers())
        {
            services.TryAddEnumerable(ServiceDescriptor.Singleton(handler));
        }

        services.TryAddSingleton<ITagRegistry, TagRegistry>();
        services.TryAddSingleton<BotCommandSubCommandHandler>();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IBuiltInCommandHandler, BotCommandSubCommandHandler>(static sp => sp.GetRequiredService<BotCommandSubCommandHandler>()));
        services.TryAddSingleton<BotPluginSubCommandHandler>();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IBuiltInCommandHandler, BotPluginSubCommandHandler>(static sp => sp.GetRequiredService<BotPluginSubCommandHandler>()));
        services.TryAddSingleton<GroupCmdCommandHandler>();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IBuiltInCommandHandler, GroupCmdCommandHandler>(static sp => sp.GetRequiredService<GroupCmdCommandHandler>()));
        services.TryAddSingleton<LurkCommandHandler>();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IBuiltInCommandHandler, LurkCommandHandler>(static sp => sp.GetRequiredService<LurkCommandHandler>()));
        services.TryAddSingleton<UnlurkCommandHandler>();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IBuiltInCommandHandler, UnlurkCommandHandler>(static sp => sp.GetRequiredService<UnlurkCommandHandler>()));
        services.TryAddSingleton<ShoutoutCommandHandler>();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IBuiltInCommandHandler, ShoutoutCommandHandler>(static sp => sp.GetRequiredService<ShoutoutCommandHandler>()));
        services.TryAddSingleton<IBuiltInCommandRegistry, BuiltInCommandRegistry>();
        services.TryAddSingleton<CommandAstCache>();
        services.TryAddSingleton<CommandCooldownTracker>();
        services.TryAddSingleton<ICommandDispatcher, CommandDispatcher>();
        services.TryAddSingleton<IKeywordListenerService, KeywordListenerService>();
        services.TryAddSingleton<ISmartTimerService, SmartTimerService>();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IAdditionalCommandTriggerProvider, TimerCustomCommandTriggerProvider>());
        services.TryAddSingleton<SmartTimerHostedService>();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IHostedService, SmartTimerHostedService>(static sp => sp.GetRequiredService<SmartTimerHostedService>()));
        _ = services.AddOptions<CurrencyExchangeRateOptions>()
            .Bind(configuration.GetSection(CurrencyExchangeRateOptions.SectionName));
        services.TryAddSingleton<ICurrencyExchangeRateService, CurrencyExchangeRateService>();
        services.TryAddSingleton<ICountdownTimerService, CountdownTimerService>();
        services.TryAddSingleton<ILoyaltyStoreCountdownTimerHandler, CountdownTimerLoyaltyStoreHandler>();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IChannelPointRedemptionHandler, CountdownTimerChannelPointHandler>());
        services.TryAddSingleton<CountdownTimerHostedService>();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IHostedService, CountdownTimerHostedService>(static sp => sp.GetRequiredService<CountdownTimerHostedService>()));
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IPlugin, CommandsPlugin>());

        services.TryAddSingleton<IRuntimeExecutionTracker, RuntimeExecutionTracker>();
        foreach (IPlatformActionHandler action in CoreActionBlockCatalogFactory.CreateDefaultActions())
        {
            services.TryAddEnumerable(ServiceDescriptor.Singleton(action));
        }

        foreach (ITriggerDescriptor trigger in CoreActionBlockCatalogFactory.CreateDefaultTriggers())
        {
            services.TryAddEnumerable(ServiceDescriptor.Singleton(trigger));
        }

        services.TryAddEnumerable(ServiceDescriptor.Singleton<IActionBlockPredicateProvider, CoreActionBlockPredicateProvider>());
        services.TryAddSingleton<IActionBlockCatalog, ActionBlockCatalog>();
        services.TryAddSingleton<IActionFlowRunner, ActionFlowRunner>();
        services.TryAddSingleton<ActionBlockTriggerDispatcher>();
        services.TryAddSingleton<IActionBlockTriggerDispatcher>(static sp => sp.GetRequiredService<ActionBlockTriggerDispatcher>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IHostedService, ActionBlockTriggerDispatcher>(static sp => sp.GetRequiredService<ActionBlockTriggerDispatcher>()));
        services.TryAddSingleton<ActionBlockBindingService>();
        services.TryAddSingleton<LegacyTagMigrationConverter>();
        services.TryAddSingleton<SlashCommandMigrationAnalyzer>();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IBotMigrationImporter, PhantomBotDatastoreImporter>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IBotMigrationImporter, StreamlabsChatbotImporter>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IBotMigrationImporter, StreamElementsImporter>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IBotMigrationImporter, NightbotImporter>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IBotMigrationImporter, FirebotImporter>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IBotMigrationImporter, StreamerBotImporter>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IBotMigrationImporter, MixItUpImporter>());
        services.TryAddSingleton<IBotMigrationService, BotMigrationService>();

        services.TryAddSingleton<IModerationStore, InMemoryModerationStore>();
        services.TryAddSingleton<IAnnouncementQueueService, InMemoryAnnouncementQueueService>();
        services.TryAddSingleton<ITimedAnnouncementQueueScheduler, TimedAnnouncementQueueScheduler>();
        services.TryAddSingleton<AlertCommandHandler>();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IBuiltInCommandHandler, AlertCommandHandler>(static sp => sp.GetRequiredService<AlertCommandHandler>()));
        services.TryAddSingleton<IMediaBlobStore>(static sp =>
        {
            IOptions<BootstrapOptions> bootstrapOptions = sp.GetRequiredService<IOptions<BootstrapOptions>>();
            return bootstrapOptions.Value.MediaStorage.Provider == MediaStorageProvider.S3
                ? new S3MediaBlobStore(
                    bootstrapOptions,
                    sp.GetService<HttpClient>(),
                    sp.GetService<TimeProvider>())
                : new LocalFileSystemMediaBlobStore(bootstrapOptions);
        });
        services.TryAddSingleton<IOverlayMediaReferenceTracker, NullOverlayMediaReferenceTracker>();
        services.TryAddSingleton<OverlayCssSanitizer>();
        services.TryAddSingleton<OverlayTemplateRenderer>();
        services.TryAddSingleton<IOverlayCupIconRegistry, OverlayCupIconRegistry>();
        _ = services.AddOptions<EmoteProviderEndpointOptions>()
            .Bind(configuration.GetSection(EmoteProviderEndpointOptions.SectionName));
        services.TryAddSingleton<FrankerFaceZEmoteProvider>();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IEmoteProvider, FrankerFaceZEmoteProvider>(static sp => sp.GetRequiredService<FrankerFaceZEmoteProvider>()));
        services.TryAddSingleton<BetterTtvEmoteProvider>();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IEmoteProvider, BetterTtvEmoteProvider>(static sp => sp.GetRequiredService<BetterTtvEmoteProvider>()));
        services.TryAddSingleton<SevenTvEmoteProvider>();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IEmoteProvider, SevenTvEmoteProvider>(static sp => sp.GetRequiredService<SevenTvEmoteProvider>()));
        services.TryAddSingleton<IEmoteCatalogService, EmoteCatalogService>();
        services.TryAddSingleton<CupCommandHandler>();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IBuiltInCommandHandler, CupCommandHandler>(static sp => sp.GetRequiredService<CupCommandHandler>()));
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IOverlayComponentProvider, BuiltInOverlayComponentProvider>());
        services.TryAddSingleton<IOverlayComponentCatalog, OverlayComponentCatalog>();
        services.TryAddSingleton<ObsWebSocketConnectionManager>();
        services.TryAddSingleton<IObsWebSocketService>(static sp => sp.GetRequiredService<ObsWebSocketConnectionManager>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IHostedService, ObsWebSocketConnectionManager>(static sp => sp.GetRequiredService<ObsWebSocketConnectionManager>()));
        services.TryAddSingleton<IExternalTriggerService, ExternalTriggerService>();
        services.TryAddSingleton<IPermitService, PermitService>();
        services.TryAddSingleton<TldLinkFilter>(static _ => TldLinkFilter.Default);
        services.TryAddSingleton<ModerationPolicyEvaluator>();
        services.TryAddSingleton<ModerationEnforcementExecutor>();
        services.TryAddSingleton<BlocklistSubscriptionService>();
        services.TryAddSingleton<IBlocklistSubscriptionService>(static sp => sp.GetRequiredService<BlocklistSubscriptionService>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IHostedService, BlocklistSubscriptionService>(static sp => sp.GetRequiredService<BlocklistSubscriptionService>()));
        services.TryAddSingleton<ILockdownService, LockdownService>();
        services.TryAddSingleton<IRaidBurstShieldService, RaidBurstShieldService>();
        services.TryAddSingleton<IModerationService, ModerationService>();
        services.TryAddSingleton<IChatMessagePipeline, ChatMessagePipeline>();
        services.TryAddSingleton<IInboundChatMessageIngress>(static sp => (IInboundChatMessageIngress)sp.GetRequiredService<IChatMessagePipeline>());
        services.TryAddSingleton<ClusterChatBridgeHostedService>();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IHostedService, ClusterChatBridgeHostedService>(static sp => sp.GetRequiredService<ClusterChatBridgeHostedService>()));
        services.TryAddSingleton<ModerationEventSubscriptionHostedService>();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IHostedService, ModerationEventSubscriptionHostedService>(static sp => sp.GetRequiredService<ModerationEventSubscriptionHostedService>()));
        services.TryAddSingleton<PermitCommandHandler>();
        services.TryAddSingleton<FilterCommandHandler>();
        services.TryAddSingleton<ForgiveCommandHandler>();
        services.TryAddSingleton<LockdownCommandHandler>();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IBuiltInCommandHandler, PermitCommandHandler>(static sp => sp.GetRequiredService<PermitCommandHandler>()));
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IBuiltInCommandHandler, FilterCommandHandler>(static sp => sp.GetRequiredService<FilterCommandHandler>()));
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IBuiltInCommandHandler, ForgiveCommandHandler>(static sp => sp.GetRequiredService<ForgiveCommandHandler>()));
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IBuiltInCommandHandler, LockdownCommandHandler>(static sp => sp.GetRequiredService<LockdownCommandHandler>()));
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IPlugin, ModerationPlugin>());

        services.TryAddSingleton<IActiveEngagementGuard, ActiveEngagementGuard>();
        services.TryAddSingleton<IEngagementEligibilityEvaluator, EngagementEligibilityEvaluator>();
        services.TryAddSingleton<IEngagementAnnouncementDispatcher, EngagementAnnouncementDispatcher>();
        services.TryAddSingleton<IWorkspaceCommandCollisionChecker>(static sp => new WorkspaceCommandCollisionChecker(
            builtInRegistryAccessor: sp.GetService<IBuiltInCommandRegistry>,
            commandRepository: sp.GetService<ICommandRepository>(),
            scriptStore: sp.GetService<IWorkspaceScriptStore>(),
            additionalProviders: sp.GetServices<IAdditionalCommandTriggerProvider>()));
        services.TryAddSingleton<EngagementTimerWorkerHostedService>();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IHostedService, EngagementTimerWorkerHostedService>(static sp => sp.GetRequiredService<EngagementTimerWorkerHostedService>()));
        services.TryAddSingleton<ViewerProfileService>();
        services.TryAddSingleton<IViewerProfileService>(static sp => sp.GetRequiredService<ViewerProfileService>());
        services.TryAddSingleton<IViewerIdentityService, ViewerIdentityService>();
        services.TryAddSingleton<ViewerProfileFlushHostedService>();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IHostedService, ViewerProfileFlushHostedService>(static sp => sp.GetRequiredService<ViewerProfileFlushHostedService>()));
        services.TryAddSingleton<ILoyaltyRankProvider, LoyaltyRankProvider>();
        services.TryAddSingleton<ILoyaltySettingsProvider, LoyaltySettingsProvider>();
        services.TryAddSingleton<ILoyaltyPointsService, LoyaltyPointsService>();
        services.TryAddSingleton<ILoyaltyStoreService, LoyaltyStoreService>();
        services.TryAddSingleton<ICounterService, CounterService>();
        services.TryAddSingleton<LoyaltyEconomyHostedService>();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IHostedService, LoyaltyEconomyHostedService>(static sp => sp.GetRequiredService<LoyaltyEconomyHostedService>()));
        services.TryAddSingleton<PointsCommandHandler>();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IBuiltInCommandHandler, PointsCommandHandler>(static sp => sp.GetRequiredService<PointsCommandHandler>()));
        services.TryAddSingleton<RedeemCommandHandler>();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IBuiltInCommandHandler, RedeemCommandHandler>(static sp => sp.GetRequiredService<RedeemCommandHandler>()));
        services.TryAddSingleton<UserManagementCommandHandler>();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IBuiltInCommandHandler, UserManagementCommandHandler>(static sp => sp.GetRequiredService<UserManagementCommandHandler>()));
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IPlugin, LoyaltyPlugin>());

        services.TryAddSingleton<IQuoteService, QuoteService>();
        services.TryAddSingleton<QuoteCommandHandler>();
        services.TryAddSingleton<AddQuoteCommandHandler>();
        services.TryAddSingleton<EditQuoteCommandHandler>();
        services.TryAddSingleton<DelQuoteCommandHandler>();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IBuiltInCommandHandler, QuoteCommandHandler>(static sp => sp.GetRequiredService<QuoteCommandHandler>()));
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IBuiltInCommandHandler, AddQuoteCommandHandler>(static sp => sp.GetRequiredService<AddQuoteCommandHandler>()));
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IBuiltInCommandHandler, EditQuoteCommandHandler>(static sp => sp.GetRequiredService<EditQuoteCommandHandler>()));
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IBuiltInCommandHandler, DelQuoteCommandHandler>(static sp => sp.GetRequiredService<DelQuoteCommandHandler>()));
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IPlugin, QuotesPlugin>());

        services.TryAddSingleton<IViewerQueueService, ViewerQueueService>();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IActiveEngagementContributor, ViewerQueueActiveEngagementContributor>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IEngagementAutoCloseParticipant, ViewerQueueAutoCloseParticipant>());
        services.TryAddSingleton<ViewerQueueCategoryWatcherHostedService>();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IHostedService, ViewerQueueCategoryWatcherHostedService>(static sp => sp.GetRequiredService<ViewerQueueCategoryWatcherHostedService>()));
        services.TryAddSingleton<QueueCommandHandler>();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IBuiltInCommandHandler, QueueCommandHandler>(static sp => sp.GetRequiredService<QueueCommandHandler>()));
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IPlugin, QueuesPlugin>());

        services.TryAddSingleton<IPollService, PollService>();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IActiveEngagementContributor, PollActiveEngagementContributor>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IEngagementAutoCloseParticipant, PollAutoCloseParticipant>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IAdditionalCommandTriggerProvider, PollCustomCommandTriggerProvider>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IBareChatMessageInterceptor, PollCustomCommandVoteInterceptor>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IBareChatMessageInterceptor, PollBareChatVoteInterceptor>());
        services.TryAddSingleton<VoteCommandHandler>();
        services.TryAddSingleton<PollCommandHandler>();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IBuiltInCommandHandler, VoteCommandHandler>(static sp => sp.GetRequiredService<VoteCommandHandler>()));
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IBuiltInCommandHandler, PollCommandHandler>(static sp => sp.GetRequiredService<PollCommandHandler>()));
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IPlugin, PollsPlugin>());

        services.TryAddSingleton<IRaffleService, RaffleService>();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IActiveEngagementContributor, RaffleActiveEngagementContributor>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IEngagementAutoCloseParticipant, RaffleAutoCloseParticipant>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IBareChatMessageInterceptor, RaffleWinnerChatCatchInterceptor>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IBareChatMessageInterceptor, RaffleKeywordEntryInterceptor>());
        services.TryAddSingleton<RaffleCommandHandler>();
        services.TryAddSingleton<TicketCommandHandler>();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IBuiltInCommandHandler, RaffleCommandHandler>(static sp => sp.GetRequiredService<RaffleCommandHandler>()));
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IBuiltInCommandHandler, TicketCommandHandler>(static sp => sp.GetRequiredService<TicketCommandHandler>()));
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IPlugin, RafflesPlugin>());

        _ = services.AddOptions<YouTubeDataApiOptions>()
            .Bind(configuration.GetSection(YouTubeDataApiOptions.SectionName));
        services.TryAddSingleton<IYouTubeVideoMetadataResolver, YouTubeVideoMetadataResolver>();
        services.TryAddSingleton<ISongRequestService, SongRequestService>();
        services.TryAddSingleton<SrCommandHandler>();
        services.TryAddSingleton<WrongSongCommandHandler>();
        services.TryAddSingleton<VoteSkipCommandHandler>();
        services.TryAddSingleton<CurrentSongCommandHandler>();
        services.TryAddSingleton<SongListCommandHandler>();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IBuiltInCommandHandler, SrCommandHandler>(static sp => sp.GetRequiredService<SrCommandHandler>()));
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IBuiltInCommandHandler, WrongSongCommandHandler>(static sp => sp.GetRequiredService<WrongSongCommandHandler>()));
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IBuiltInCommandHandler, VoteSkipCommandHandler>(static sp => sp.GetRequiredService<VoteSkipCommandHandler>()));
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IBuiltInCommandHandler, CurrentSongCommandHandler>(static sp => sp.GetRequiredService<CurrentSongCommandHandler>()));
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IBuiltInCommandHandler, SongListCommandHandler>(static sp => sp.GetRequiredService<SongListCommandHandler>()));
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IPlugin, SongRequestsPlugin>());

        services.TryAddSingleton<IBettingService, BettingService>();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IEngagementAutoCloseParticipant, BettingAutoLockParticipant>());
        services.TryAddSingleton<BetCommandHandler>();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IBuiltInCommandHandler, BetCommandHandler>(static sp => sp.GetRequiredService<BetCommandHandler>()));
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IPlugin, BettingPlugin>());

        services.TryAddSingleton<IMinigameRandomSource>(CryptoMinigameRandomSource.Instance);
        services.TryAddSingleton<IMinigameService, MinigameService>();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IEngagementAutoCloseParticipant, AdventureAutoResolveParticipant>());
        services.TryAddSingleton<RollCommandHandler>();
        services.TryAddSingleton<SlotCommandHandler>();
        services.TryAddSingleton<RouletteCommandHandler>();
        services.TryAddSingleton<EightBallCommandHandler>();
        services.TryAddSingleton<AdventureCommandHandler>();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IBuiltInCommandHandler, RollCommandHandler>(static sp => sp.GetRequiredService<RollCommandHandler>()));
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IBuiltInCommandHandler, SlotCommandHandler>(static sp => sp.GetRequiredService<SlotCommandHandler>()));
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IBuiltInCommandHandler, RouletteCommandHandler>(static sp => sp.GetRequiredService<RouletteCommandHandler>()));
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IBuiltInCommandHandler, EightBallCommandHandler>(static sp => sp.GetRequiredService<EightBallCommandHandler>()));
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IBuiltInCommandHandler, AdventureCommandHandler>(static sp => sp.GetRequiredService<AdventureCommandHandler>()));
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IPlugin, MinigamesPlugin>());

        return services;
    }
}
