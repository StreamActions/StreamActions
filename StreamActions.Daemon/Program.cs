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

using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using StreamActions.Common;
using StreamActions.Core;
using StreamActions.Core.Auth;
using StreamActions.Core.Configuration;
using StreamActions.Core.Plugins;
using StreamActions.Core.Security;
using StreamActions.Daemon.Cli;
using StreamActions.Daemon.Docs;
using StreamActions.Daemon.Platforms;
using StreamActions.Daemon.Plugins;
using StreamActions.Daemon.Security;
using StreamActions.Daemon.Services;
using StreamActions.Daemon.Telemetry;
using StreamActions.Database;
using StreamActions.Database.Services;
using StreamActions.Discord.UI.Plugins;
using StreamActions.Integrations.UI.Plugins;
using StreamActions.Scripting;
using StreamActions.Scripting.Runtime;
using StreamActions.Twitch.UI.Plugins;
using StreamActions.Web;
using StreamActions.Web.Endpoints;
using StreamActions.Web.Health;
using StreamActions.Web.Hubs;
using StreamActions.YouTube.UI.Plugins;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Net;
using System.Reflection;
using System.Security.Authentication;

namespace StreamActions.Daemon;

/// <summary>
/// Host entrypoint for the StreamActions daemon and integrated web server.
/// </summary>
[SuppressMessage("Design", "CA1515:Consider making public types internal", Justification = "WebApplicationFactory<Program> requires public partial class Program.")]
[SuppressMessage("Design", "CA1052:Static holder types should be Static or NotInheritable", Justification = "WebApplicationFactory<Program> requires non-static partial class Program.")]
public partial class Program
{
    /// <summary>
    /// Application entrypoint.
    /// </summary>
    /// <param name="args">Command-line arguments.</param>
    /// <returns>The process exit code.</returns>
    public static async Task<int> Main(string[] args)
    {
        ArgumentNullException.ThrowIfNull(args);

        DaemonCliOptions cliOptions = DaemonCliParser.Parse(args);
        if (cliOptions.GenerateDocs)
        {
            string outputDir = string.IsNullOrWhiteSpace(cliOptions.GenerateDocsOutputDir)
                ? Path.Combine("docs", "reference", "generated")
                : cliOptions.GenerateDocsOutputDir;
            return await DocsGenerator.RunAsync(
                outputDir,
                cliOptions.VerifyNoChanges,
                Console.Out,
                Console.Error).ConfigureAwait(false);
        }

        if (cliOptions.HealthCheck)
        {
            Uri healthCheckUri = ResolveHealthCheckUri(cliOptions.RemainingArgs);
            return await RunHealthCheckAsync(healthCheckUri).ConfigureAwait(false);
        }

        if (cliOptions.IsExecMode)
        {
            string execCommand = ResolveExecCommandWithRootKeyEnvPassphrase(cliOptions.ExecCommand ?? string.Empty);
            BootstrapOptions ipcBootstrap = DaemonBootstrapConfiguration.BuildPreDatabaseOptions(cliOptions);
            return await LocalIpcCommandClient.ExecuteAsync(
                ipcBootstrap,
                execCommand,
                Console.Out,
                Console.Error).ConfigureAwait(false);
        }

        BootstrapOptions preDbBootstrap = DaemonBootstrapConfiguration.BuildPreDatabaseOptions(cliOptions);
        SecretRedactor preDbRedactor = new();
        if (!string.IsNullOrWhiteSpace(preDbBootstrap.DataProtection.CertificatePassword))
        {
            preDbRedactor.RegisterSecret(preDbBootstrap.DataProtection.CertificatePassword);
        }

        if (!string.IsNullOrWhiteSpace(preDbBootstrap.Node.ClusterSharedSecret))
        {
            preDbRedactor.RegisterSecret(preDbBootstrap.Node.ClusterSharedSecret);
        }

        if (!string.IsNullOrWhiteSpace(preDbBootstrap.MediaStorage.SecretAccessKey))
        {
            preDbRedactor.RegisterSecret(preDbBootstrap.MediaStorage.SecretAccessKey);
        }

        using IDisposable? sentryHandle = SentryBootstrapInitializer.InitializePreDatabase(preDbBootstrap, preDbRedactor);

        try
        {
            WebApplicationBuilder builder = WebApplication.CreateBuilder([.. cliOptions.RemainingArgs]);
            DaemonBootstrapConfiguration.ApplyToConfigurationBuilder(builder.Configuration, cliOptions);
            _ = builder.WebHost.ConfigureKestrel(kestrelOptions =>
            {
                BootstrapOptions serverBootstrap = new();
                builder.Configuration.GetSection(BootstrapOptions.SectionName).Bind(serverBootstrap);
                ServerBootstrapOptions serverLimits = serverBootstrap.Server;

                kestrelOptions.Limits.MaxRequestBodySize = Math.Max(1024L, serverLimits.MaxRequestBodySizeBytes);
                kestrelOptions.Limits.MaxConcurrentConnections = Math.Max(1L, serverLimits.MaxConcurrentConnections);
                kestrelOptions.Limits.MaxConcurrentUpgradedConnections = Math.Max(1L, serverLimits.MaxConcurrentUpgradedConnections);
                kestrelOptions.Limits.RequestHeadersTimeout = TimeSpan.FromSeconds(Math.Max(1, serverLimits.RequestHeadersTimeoutSeconds));
                kestrelOptions.Limits.MaxRequestHeaderCount = Math.Max(1, serverLimits.MaxRequestHeaderCount);
                kestrelOptions.ConfigureHttpsDefaults(static httpsOptions =>
                    httpsOptions.SslProtocols = SslProtocols.None);
            });

            _ = builder.Host.UseWindowsService();
            _ = builder.Host.UseSystemd();

            _ = builder.Host.ConfigureServices((hostContext, services) =>
            {
                BootstrapOptions bootstrap = new();
                hostContext.Configuration.GetSection(BootstrapOptions.SectionName).Bind(bootstrap);

                EnsureBootstrapDirectories(bootstrap);

                _ = services.AddStreamActionsCore(hostContext.Configuration);
                _ = services.AddStreamActionsDatabase(hostContext.Configuration);

                PluginSignatureService signatureService = new();
                PluginArchiveValidator archiveValidator = new(signatureService);
                using PluginTrustedKeyMirror keyMirror = new(Options.Create(bootstrap));
                StartupPluginLoadResult externalLoadResult = StartupPluginLoader.DiscoverAndLoad(
                    bootstrap,
                    signatureService,
                    archiveValidator,
                    keyMirror);

                _ = services.Replace(ServiceDescriptor.Singleton(externalLoadResult.RuntimeRegistry));
                _ = services.Replace(ServiceDescriptor.Singleton<IHostRestartCoordinator, HostApplicationRestartCoordinator>());
                foreach (PluginManifestMetadata manifestMetadata in externalLoadResult.ManifestMetadata)
                {
                    _ = services.AddSingleton(manifestMetadata);
                }

                Assembly[] pluginStartupAssemblies =
                [
                    typeof(CorePluginStartup).Assembly,
                    typeof(TwitchPluginStartup).Assembly,
                    typeof(YouTubePluginStartup).Assembly,
                    typeof(DiscordPluginStartup).Assembly,
                    typeof(IntegrationsPluginStartup).Assembly,
                ];
                Assembly[] webPluginAssemblies =
                [
                    typeof(TwitchPluginStartup).Assembly,
                    typeof(YouTubePluginStartup).Assembly,
                    typeof(DiscordPluginStartup).Assembly,
                    typeof(IntegrationsPluginStartup).Assembly,
                    .. externalLoadResult.PluginAssemblies,
                ];

                _ = services.AddStreamActionsWeb(webPluginAssemblies);
                _ = services.Configure<LocalizationOptions>(locOptions =>
                {
                    if (!string.IsNullOrWhiteSpace(bootstrap.Paths.PluginsDir)
                        && !locOptions.AdditionalLocalesDirectories.Contains(bootstrap.Paths.PluginsDir, StringComparer.OrdinalIgnoreCase))
                    {
                        locOptions.AdditionalLocalesDirectories.Add(bootstrap.Paths.PluginsDir);
                    }

                    foreach (string localesDir in externalLoadResult.LocalesDirectories)
                    {
                        if (!locOptions.AdditionalLocalesDirectories.Contains(localesDir, StringComparer.OrdinalIgnoreCase))
                        {
                            locOptions.AdditionalLocalesDirectories.Add(localesDir);
                        }
                    }

                    foreach (Assembly pluginAssembly in webPluginAssemblies)
                    {
                        if (!locOptions.PluginLocaleAssemblies.Contains(pluginAssembly))
                        {
                            locOptions.PluginLocaleAssemblies.Add(pluginAssembly);
                        }
                    }
                });
                _ = PluginStartupHost.DiscoverAndConfigure(
                    services,
                    pluginStartupAssemblies,
                    bootstrap,
                    externalLoadResult.StartupEntries);
                services.TryAddSingleton<ITwitchSessionLeaseProvider, TwitchUiSessionLeaseProvider>();
                services.TryAddSingleton<IYouTubeScriptVideoProvider, YouTubeUiScriptVideoProvider>();
                _ = services.AddStreamActionsScripting();
                _ = services.AddHttpClient();

                CryptoPostureOptions postureOptions = DataProtectionKeyRingConfigurator.Configure(services, bootstrap);
                foreach (string warning in externalLoadResult.Warnings)
                {
                    if (!postureOptions.AdditionalWarnings.Contains(warning, StringComparer.Ordinal))
                    {
                        postureOptions.AdditionalWarnings.Add(warning);
                    }
                }

                services.TryAddSingleton<IRootKeyManagementService, RootKeyManagementService>();

                _ = services.AddHealthChecks()
                    .AddCheck<DatabaseReadinessHealthCheck>("database", tags: ["ready"])
                    .AddCheck<NodeDrainReadinessHealthCheck>("node_drain", tags: ["ready"]);

                services.TryAddSingleton<ConsoleBootstrapTokenService>();
                services.TryAddSingleton<IBootstrapTokenService>(static sp => sp.GetRequiredService<ConsoleBootstrapTokenService>());
                services.TryAddSingleton<DaemonCommandProcessor>();
                _ = services.AddHostedService<PluginLifecycleHostedService>();
                services.TryAddSingleton<GracefulShutdownLifecycleService>();
                _ = services.AddHostedService(static sp => sp.GetRequiredService<GracefulShutdownLifecycleService>());
                services.TryAddSingleton<SentryBootstrapSyncService>();
                _ = services.AddHostedService(static sp => sp.GetRequiredService<SentryBootstrapSyncService>());
                _ = services.AddHostedService<LocalIpcCommandServer>();
                _ = services.AddHostedService<InteractiveConsoleService>();
                _ = services.AddHostedService<TokenLifecycleHostedService>();
            });

            _ = builder.Logging.Configure(static _ => { });
            if (Enum.TryParse(preDbBootstrap.BootstrapLogLevel, ignoreCase: true, out LogLevel minLevel))
            {
                _ = builder.Logging.SetMinimumLevel(minLevel);
            }

            WebApplication app = builder.Build();

            BootstrapOptions resolvedBootstrap = app.Services.GetRequiredService<IOptions<BootstrapOptions>>().Value;
            ISecretRedactor secretRedactor = app.Services.GetRequiredService<ISecretRedactor>();
            if (!string.IsNullOrWhiteSpace(resolvedBootstrap.DataProtection.CertificatePassword))
            {
                secretRedactor.RegisterSecret(resolvedBootstrap.DataProtection.CertificatePassword);
            }

            if (!string.IsNullOrWhiteSpace(resolvedBootstrap.Node.ClusterSharedSecret))
            {
                secretRedactor.RegisterSecret(resolvedBootstrap.Node.ClusterSharedSecret);
            }

            if (!string.IsNullOrWhiteSpace(resolvedBootstrap.MediaStorage.SecretAccessKey))
            {
                secretRedactor.RegisterSecret(resolvedBootstrap.MediaStorage.SecretAccessKey);
            }

            LogStartupCryptoPosture(app.Services);
            LogStartupExternalPlugins(app.Services);

            int configuredTotalShards = Math.Max(1, resolvedBootstrap.Node.TotalShards);
            if (resolvedBootstrap.Node.HostWebFrontend
                && resolvedBootstrap.Node.Mode is NodeMode.Source or NodeMode.Sink
                && configuredTotalShards > 1)
            {
                ILogger<Program> startupLogger = app.Services.GetRequiredService<ILogger<Program>>();
                LogHostWebIgnoredForMultiShardNode(
                    startupLogger,
                    resolvedBootstrap.Node.Mode,
                    configuredTotalShards);
            }

            bool autoMigrate = cliOptions.MigrateOnly || ResolveAutoMigrate(app.Configuration, resolvedBootstrap);
            await InitializeDatabaseAsync(app.Services, autoMigrate, app.Lifetime.ApplicationStopping).ConfigureAwait(false);
            if (cliOptions.MigrateOnly)
            {
                await ConfigureAndMigratePluginsAsync(app.Services, autoMigrate: true, app.Lifetime.ApplicationStopping).ConfigureAwait(false);
                ILogger<Program> migrationLogger = app.Services.GetRequiredService<ILogger<Program>>();
                LogMigrateOnlyCompleted(migrationLogger);
                await app.DisposeAsync().ConfigureAwait(false);
                return 0;
            }

            await SyncTrustedKeyMirrorFromDatabaseAsync(app.Services, app.Lifetime.ApplicationStopping).ConfigureAwait(false);
            await ConfigureAndMigratePluginsAsync(app.Services, autoMigrate, app.Lifetime.ApplicationStopping).ConfigureAwait(false);

            bool noWeb = cliOptions.NoWeb
                || app.Configuration.GetValue<bool>("NoWeb")
                || app.Configuration.GetValue<bool>("Bootstrap:NoWeb");

            INodeTopology nodeTopology = app.Services.GetRequiredService<INodeTopology>();
            if (nodeTopology.RunsWebFrontend && !noWeb)
            {
                _ = app.MapStreamActionsWeb();
            }
            else
            {
                _ = app.MapHealthChecks("/healthz", new HealthCheckOptions
                {
                    Predicate = static _ => false,
                });
                _ = app.MapHealthChecks("/readyz", new HealthCheckOptions
                {
                    Predicate = static r => r.Tags.Contains("ready"),
                });

                if (nodeTopology.HostsClusterHub)
                {
                    _ = app.UseClusterEventBusAuthentication();
                    _ = app.UseAuthentication();
                    _ = app.UseAuthorization();
                    _ = app.MapClusterEventBusHub();
                }

                if (nodeTopology.RunsPlatformSources)
                {
                    _ = app.UseRateLimiter();
                    _ = app.MapPluginWebhookEndpoints();
                }

                if (resolvedBootstrap.Node.ExposeMetrics)
                {
                    _ = app.MapClusterMetrics();
                }
            }

            await app.RunAsync().ConfigureAwait(false);
            return 0;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _ = SentrySdk.CaptureException(ex);
            throw;
        }
        finally
        {
            await SentrySdk.FlushAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Ensures all configured bootstrap directories exist on disk.
    /// </summary>
    /// <param name="bootstrap">The resolved host bootstrap options.</param>
    private static void EnsureBootstrapDirectories(BootstrapOptions bootstrap)
    {
        _ = Directory.CreateDirectory(bootstrap.Paths.ConfigDir);
        _ = Directory.CreateDirectory(bootstrap.Paths.DataDir);
        _ = Directory.CreateDirectory(bootstrap.Paths.LogDir);
        _ = Directory.CreateDirectory(bootstrap.Paths.PluginsDir);
        _ = Directory.CreateDirectory(bootstrap.Paths.BackupDir);
    }

    /// <summary>
    /// Resolves whether automatic startup migrations are enabled, honoring <c>Bootstrap:Database:AutoMigrate</c> before the <c>Database:AutoMigrate</c> alias.
    /// </summary>
    /// <param name="configuration">The application configuration root.</param>
    /// <param name="bootstrap">The bound bootstrap options.</param>
    /// <returns><see langword="true"/> when pending migrations should be applied automatically; otherwise <see langword="false"/>.</returns>
    internal static bool ResolveAutoMigrate(IConfiguration configuration, BootstrapOptions bootstrap)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(bootstrap);

        if (!string.IsNullOrWhiteSpace(configuration["Bootstrap:Database:AutoMigrate"]))
        {
            return bootstrap.Database.AutoMigrate;
        }

        string? legacyOrFlat = configuration["Database:AutoMigrate"];
        return bool.TryParse(legacyOrFlat, out bool parsed) ? parsed : bootstrap.Database.AutoMigrate;
    }

    /// <summary>
    /// Validates or migrates the database schema on startup, taking a pre-migration backup for SQLite and holding a single open connection across advisory locking and migration execution.
    /// </summary>
    /// <param name="services">The application service provider.</param>
    /// <param name="autoMigrate">Whether pending migrations should be applied automatically instead of failing fast.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A task representing the asynchronous initialization operation.</returns>
    internal static async Task InitializeDatabaseAsync(
        IServiceProvider services,
        bool autoMigrate = true,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(services);

        IDbContextFactory<StreamActionsDbContext> contextFactory = services.GetRequiredService<IDbContextFactory<StreamActionsDbContext>>();
        BootstrapOptions bootstrap = services.GetRequiredService<IOptions<BootstrapOptions>>().Value;
        ILogger<Program> logger = services.GetRequiredService<ILogger<Program>>();

        StreamActionsDbContext dbContext = await contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (dbContext.ConfigureAwait(false))
        {
            IEnumerable<string> allMigrations = dbContext.Database.GetMigrations();
            if (!allMigrations.Any())
            {
                LogNoMigrationsFound(logger);
                throw new InvalidOperationException(
                    "No EF Core database migrations were found for the active database context. Refusing to call EnsureCreated in production.");
            }

            List<string> pendingMigrations = [.. await dbContext.Database.GetPendingMigrationsAsync(cancellationToken).ConfigureAwait(false)];
            if (pendingMigrations.Count == 0)
            {
                return;
            }

            if (!autoMigrate)
            {
                string pendingList = string.Join(", ", pendingMigrations);
                LogPendingCoreMigrationsWithAutoMigrateDisabled(logger, pendingMigrations.Count, pendingList);
                throw new InvalidOperationException(
                    $"Database has {pendingMigrations.Count} pending core migration(s) ({pendingList}), but Database:AutoMigrate is disabled. Run with --migrate-only before starting this node.");
            }

            if (bootstrap.Database.Provider == DatabaseProvider.Sqlite)
            {
                _ = await DatabaseMigrationService.CreateSqlitePreMigrationBackupAsync(
                    dbContext,
                    pendingMigrations[^1],
                    bootstrap.Paths.BackupDir,
                    cancellationToken).ConfigureAwait(false);
            }

            await dbContext.Database.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                await DatabaseMigrationService.AcquireAdvisoryLockAsync(
                    dbContext,
                    bootstrap.Database.Provider,
                    cancellationToken).ConfigureAwait(false);
                try
                {
                    await dbContext.Database.MigrateAsync(cancellationToken).ConfigureAwait(false);
                }
                finally
                {
                    await DatabaseMigrationService.ReleaseAdvisoryLockAsync(
                        dbContext,
                        bootstrap.Database.Provider,
                        CancellationToken.None).ConfigureAwait(false);
                }
            }
            finally
            {
                await dbContext.Database.CloseConnectionAsync().ConfigureAwait(false);
            }
        }
    }

    /// <summary>
    /// Invokes all registered <see cref="IPluginDbContextConfigurator"/> implementations to verify or migrate plugin schemas.
    /// </summary>
    /// <param name="services">The application service provider.</param>
    /// <param name="autoMigrate">Whether pending plugin migrations should be applied automatically instead of failing fast.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A task representing the asynchronous plugin database migration operation.</returns>
    [SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase", Justification = "Plugin database configurators expect lowercase provider identifiers such as sqlite or postgres.")]
    internal static async Task ConfigureAndMigratePluginsAsync(
        IServiceProvider services,
        bool autoMigrate = true,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(services);

        List<IPluginDbContextConfigurator> configurators =
        [
            .. services.GetServices<IPluginDbContextConfigurator>()
                .OrderBy(static configurator => configurator.PluginId, StringComparer.OrdinalIgnoreCase),
        ];

        if (configurators.Count == 0)
        {
            return;
        }

        BootstrapOptions bootstrap = services.GetRequiredService<IOptions<BootstrapOptions>>().Value;
        string databaseProvider = bootstrap.Database.Provider.ToString().ToLowerInvariant();
        string connectionString = bootstrap.Database.Provider == DatabaseProvider.Sqlite
            && string.IsNullOrWhiteSpace(bootstrap.Database.ConnectionString)
            ? $"Data Source={Path.Combine(bootstrap.Paths.DataDir, "streamactions.db")}"
            : bootstrap.Database.ConnectionString ?? string.Empty;

        if (!autoMigrate)
        {
            ILogger<Program> logger = services.GetRequiredService<ILogger<Program>>();
            List<string> pendingPluginSummaries = [];
            foreach (IPluginDbContextConfigurator configurator in configurators)
            {
                IReadOnlyList<string> pendingMigrations = await configurator.GetPendingMigrationsAsync(
                    databaseProvider,
                    connectionString,
                    services,
                    cancellationToken).ConfigureAwait(false);
                if (pendingMigrations.Count > 0)
                {
                    string pendingList = string.Join(", ", pendingMigrations);
                    LogPendingPluginMigrationsWithAutoMigrateDisabled(
                        logger,
                        configurator.PluginId,
                        pendingMigrations.Count,
                        pendingList);
                    pendingPluginSummaries.Add($"{configurator.PluginId}: [{pendingList}]");
                }
            }

            if (pendingPluginSummaries.Count > 0)
            {
                throw new InvalidOperationException(
                    $"One or more plugins have pending database migrations ({string.Join("; ", pendingPluginSummaries)}), but Database:AutoMigrate is disabled. Run with --migrate-only before starting this node.");
            }

            return;
        }

        foreach (IPluginDbContextConfigurator configurator in configurators)
        {
            await configurator.ConfigureAndMigrateAsync(
                databaseProvider,
                connectionString,
                services,
                cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Logs a startup summary of the host cryptographic posture and any active fallback or deprecation advisories.
    /// </summary>
    /// <param name="services">The built application service provider.</param>
    private static void LogStartupCryptoPosture(IServiceProvider services)
    {
        CryptoPostureReport posture = services.GetRequiredService<ICryptoPostureService>().GetPosture();
        ILogger<Program> logger = services.GetRequiredService<ILogger<Program>>();

        LogCryptoPostureSummary(
            logger,
            posture.KeyRingProtectionMode,
            posture.DataProtectionPayloadAlgorithm,
            posture.MlKemSupported,
            posture.MlDsaSupported,
            posture.CompositeMlDsaSupported,
            posture.SlhDsaSupported,
            posture.IsNativePqcReady);

        foreach (string warning in posture.Warnings)
        {
            LogCryptoPostureWarning(logger, warning);
        }
    }

    /// <summary>
    /// Logs the startup external plugin runtime registry status (loaded plugins and any verification or load failures).
    /// </summary>
    /// <param name="services">The built application service provider.</param>
    private static void LogStartupExternalPlugins(IServiceProvider services)
    {
        IExternalPluginRuntimeRegistry? registry = services.GetService<IExternalPluginRuntimeRegistry>();
        if (registry is null || registry.Records.Count == 0)
        {
            return;
        }

        ILogger<Program> logger = services.GetRequiredService<ILogger<Program>>();
        foreach (LoadedExternalPluginRecord record in registry.Records)
        {
            if (record.IsLoaded)
            {
                LogExternalPluginStartupLoaded(logger, record.PluginId, record.Version, record.AssemblyName ?? string.Empty, record.IsUnsigned);
            }
            else
            {
                LogExternalPluginStartupFailed(logger, record.PluginId, record.LoadError ?? "Unknown load failure.");
            }
        }
    }

    /// <summary>
    /// Synchronizes the pre-database public trusted key mirror with persisted trusted keys after database initialization.
    /// </summary>
    /// <param name="services">The built application service provider.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A task representing the asynchronous mirror synchronization.</returns>
    private static async Task SyncTrustedKeyMirrorFromDatabaseAsync(
        IServiceProvider services,
        CancellationToken cancellationToken)
    {
        IPluginRepositoryStore? repositoryStore = services.GetService<IPluginRepositoryStore>();
        PluginTrustedKeyMirror? keyMirror = services.GetService<PluginTrustedKeyMirror>();
        if (repositoryStore is null || keyMirror is null)
        {
            return;
        }

        IReadOnlyList<PluginTrustedKey> keys = await repositoryStore
            .GetTrustedKeysAsync(cancellationToken)
            .ConfigureAwait(false);
        await keyMirror.SyncAsync(keys, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Logs the evaluated startup cryptographic posture summary.
    /// </summary>
    /// <param name="logger">The host logger.</param>
    /// <param name="keyRingMode">The active Data Protection key-ring protection mode.</param>
    /// <param name="payloadAlgorithm">The Data Protection payload cipher suite.</param>
    /// <param name="mlKemSupported">Whether ML-KEM is supported natively.</param>
    /// <param name="mlDsaSupported">Whether ML-DSA is supported natively.</param>
    /// <param name="compositeMlDsaSupported">Whether Composite ML-DSA is supported natively.</param>
    /// <param name="slhDsaSupported">Whether SLH-DSA is supported natively.</param>
    /// <param name="isNativePqcReady">Whether both ML-KEM and ML-DSA are supported natively.</param>
    [LoggerMessage(
        Level = LogLevel.Information,
        Message = "Cryptographic posture (NIST IR 8547): KeyRing={KeyRingMode}, Payload={PayloadAlgorithm}, ML-KEM={MlKemSupported}, ML-DSA={MlDsaSupported}, CompositeML-DSA={CompositeMlDsaSupported}, SLH-DSA={SlhDsaSupported}, PqcReady={IsNativePqcReady}.")]
    private static partial void LogCryptoPostureSummary(
        ILogger logger,
        DataProtectionKeyProtectionMode keyRingMode,
        string payloadAlgorithm,
        bool mlKemSupported,
        bool mlDsaSupported,
        bool compositeMlDsaSupported,
        bool slhDsaSupported,
        bool isNativePqcReady);

    /// <summary>
    /// Resolves the loopback <c>/healthz</c> probe URI from <c>--urls</c>, <c>ASPNETCORE_URLS</c>, <c>ASPNETCORE_HTTP_PORTS</c>, or default port <c>8080</c>.
    /// </summary>
    /// <param name="remainingArgs">Unrecognized CLI arguments preserved for host configuration.</param>
    /// <param name="getEnvironmentVariable">Optional environment variable lookup delegate used for testing.</param>
    /// <returns>The resolved loopback HTTP <c>/healthz</c> probe <see cref="Uri"/>.</returns>
    internal static Uri ResolveHealthCheckUri(
        IReadOnlyList<string> remainingArgs,
        Func<string, string?>? getEnvironmentVariable = null)
    {
        ArgumentNullException.ThrowIfNull(remainingArgs);
        Func<string, string?> lookup = getEnvironmentVariable ?? Environment.GetEnvironmentVariable;

        int port = 8080;
        string? cliUrls = TryReadUrlsArgument(remainingArgs);
        if (TryExtractHttpPortFromUrls(cliUrls, out int cliPort))
        {
            port = cliPort;
        }
        else if (TryExtractHttpPortFromUrls(lookup("ASPNETCORE_URLS"), out int envUrlPort))
        {
            port = envUrlPort;
        }
        else if (TryExtractFirstPort(lookup("ASPNETCORE_HTTP_PORTS"), out int envPort))
        {
            port = envPort;
        }

        return Util.BuildUri(new($"http://127.0.0.1:{port}/healthz"));
    }

    /// <summary>
    /// Sends an HTTP GET health probe to <paramref name="healthCheckUri"/> without following redirects using a 5-second timeout.
    /// </summary>
    /// <param name="healthCheckUri">The target loopback <c>/healthz</c> URI.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns><c>0</c> if the endpoint returned <see cref="HttpStatusCode.OK"/>; otherwise <c>1</c>.</returns>
    internal static async Task<int> RunHealthCheckAsync(
        Uri healthCheckUri,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(healthCheckUri);

        using SocketsHttpHandler handler = new()
        {
            AllowAutoRedirect = false,
            ConnectTimeout = TimeSpan.FromSeconds(5),
        };
        using HttpClient httpClient = new(handler)
        {
            Timeout = TimeSpan.FromSeconds(5),
        };

        try
        {
            using HttpResponseMessage response = await httpClient.GetAsync(healthCheckUri, cancellationToken).ConfigureAwait(false);
            return response.StatusCode == HttpStatusCode.OK ? 0 : 1;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or OperationCanceledException)
        {
            return 1;
        }
    }

    /// <summary>
    /// Extracts the last <c>--urls</c> option value from <paramref name="args"/> if present.
    /// </summary>
    /// <param name="args">The command-line argument list to scan.</param>
    /// <returns>The raw URLs value, or <see langword="null"/> if not specified.</returns>
    private static string? TryReadUrlsArgument(IReadOnlyList<string> args)
    {
        string? result = null;
        for (int i = 0; i < args.Count; i++)
        {
            string arg = args[i];
            if (arg.StartsWith("--urls=", StringComparison.OrdinalIgnoreCase))
            {
                result = arg["--urls=".Length..];
            }
            else if (string.Equals(arg, "--urls", StringComparison.OrdinalIgnoreCase) && (i + 1 < args.Count))
            {
                i++;
                result = args[i];
            }
        }

        return result;
    }

    /// <summary>
    /// Extracts the port from the first <c>http://</c> entry in a semicolon-delimited URLs list.
    /// </summary>
    /// <param name="rawUrls">The raw semicolon-delimited URLs string.</param>
    /// <param name="port">When this method returns <see langword="true"/>, contains the extracted TCP port.</param>
    /// <returns><see langword="true"/> if a valid HTTP port was found; otherwise <see langword="false"/>.</returns>
    private static bool TryExtractHttpPortFromUrls(string? rawUrls, out int port)
    {
        if (string.IsNullOrWhiteSpace(rawUrls))
        {
            port = 0;
            return false;
        }

        foreach (string entry in rawUrls.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (!entry.StartsWith("http://", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            string normalized = entry;
            if (normalized.StartsWith("http://+:", StringComparison.OrdinalIgnoreCase)
                || normalized.StartsWith("http://+/", StringComparison.OrdinalIgnoreCase)
                || string.Equals(normalized, "http://+", StringComparison.OrdinalIgnoreCase))
            {
                normalized = string.Concat("http://127.0.0.1", normalized.AsSpan("http://+".Length));
            }
            else if (normalized.StartsWith("http://*:", StringComparison.OrdinalIgnoreCase)
                || normalized.StartsWith("http://*/", StringComparison.OrdinalIgnoreCase)
                || string.Equals(normalized, "http://*", StringComparison.OrdinalIgnoreCase))
            {
                normalized = string.Concat("http://127.0.0.1", normalized.AsSpan("http://*".Length));
            }

            if (Uri.TryCreate(normalized, UriKind.Absolute, out Uri? uri) && uri.Port is > 0 and <= 65535)
            {
                port = uri.Port;
                return true;
            }
        }

        port = 0;
        return false;
    }

    /// <summary>
    /// Extracts the first valid TCP port from a semicolon-delimited ports string such as <c>ASPNETCORE_HTTP_PORTS</c>.
    /// </summary>
    /// <param name="rawPorts">The raw semicolon-delimited ports string.</param>
    /// <param name="port">When this method returns <see langword="true"/>, contains the extracted TCP port.</param>
    /// <returns><see langword="true"/> if a valid TCP port was found; otherwise <see langword="false"/>.</returns>
    private static bool TryExtractFirstPort(string? rawPorts, out int port)
    {
        if (string.IsNullOrWhiteSpace(rawPorts))
        {
            port = 0;
            return false;
        }

        foreach (string entry in rawPorts.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (int.TryParse(entry, NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed)
                && parsed is > 0 and <= 65535)
            {
                port = parsed;
                return true;
            }
        }

        port = 0;
        return false;
    }

    /// <summary>
    /// Appends the <c>STREAMACTIONS_ROOTKEY_PASSPHRASE</c> environment variable value to <c>backup-root-key</c>
    /// or <c>restore-root-key</c> <c>exec</c> commands when only the file path argument was supplied.
    /// </summary>
    /// <param name="command">The raw <c>exec</c> command string.</param>
    /// <returns>The resolved command string to send over local IPC.</returns>
    internal static string ResolveExecCommandWithRootKeyEnvPassphrase(string command)
    {
        IReadOnlyList<string> tokens = DaemonCommandProcessor.TokenizeArguments(command);
        if (tokens.Count == 2
            && (string.Equals(tokens[0], "backup-root-key", StringComparison.OrdinalIgnoreCase)
                || string.Equals(tokens[0], "restore-root-key", StringComparison.OrdinalIgnoreCase)))
        {
            string? envPassphrase = Environment.GetEnvironmentVariable(DaemonCommandProcessor.RootKeyPassphraseEnvVar);
            if (!string.IsNullOrWhiteSpace(envPassphrase))
            {
                return $"{command.TrimEnd()} {DaemonCommandProcessor.QuoteArgument(envPassphrase)}";
            }
        }

        return command;
    }

    /// <summary>
    /// Logs a cryptographic posture advisory warning.
    /// </summary>
    /// <param name="logger">The host logger.</param>
    /// <param name="warning">The advisory warning text.</param>
    [LoggerMessage(
        Level = LogLevel.Warning,
        Message = "Cryptographic posture advisory: {Warning}")]
    private static partial void LogCryptoPostureWarning(ILogger logger, string warning);

    /// <summary>
    /// Logs an external plugin loaded during startup.
    /// </summary>
    /// <param name="logger">The host logger.</param>
    /// <param name="pluginId">The plugin identifier.</param>
    /// <param name="version">The plugin semantic version.</param>
    /// <param name="assemblyName">The loaded entry assembly simple name.</param>
    /// <param name="isUnsigned">Whether the plugin is unsigned.</param>
    [LoggerMessage(
        Level = LogLevel.Information,
        Message = "Startup loaded external plugin '{PluginId}' v{Version} ({AssemblyName}, Unsigned={IsUnsigned}).")]
    private static partial void LogExternalPluginStartupLoaded(
        ILogger logger,
        string pluginId,
        string version,
        string assemblyName,
        bool isUnsigned);

    /// <summary>
    /// Logs a warning when <c>--host-web</c> is enabled on a multi-shard Source or Sink node and must be ignored.
    /// </summary>
    /// <param name="logger">The host logger.</param>
    /// <param name="mode">The configured node mode.</param>
    /// <param name="totalShards">The configured total shard count.</param>
    [LoggerMessage(
        Level = LogLevel.Warning,
        Message = "--host-web is ignored for {Mode} nodes when TotalShards ({TotalShards}) > 1; use dedicated --mode=web nodes behind a load balancer.")]
    private static partial void LogHostWebIgnoredForMultiShardNode(
        ILogger logger,
        NodeMode mode,
        int totalShards);

    /// <summary>
    /// Logs a critical startup error when no EF Core migrations are compiled for the active database context.
    /// </summary>
    /// <param name="logger">The host logger.</param>
    [LoggerMessage(
        Level = LogLevel.Critical,
        Message = "No EF Core database migrations were found for the active database context. Refusing to call EnsureCreated in production.")]
    private static partial void LogNoMigrationsFound(ILogger logger);

    /// <summary>
    /// Logs a critical startup error when core database migrations are pending while <c>Database:AutoMigrate</c> is disabled.
    /// </summary>
    /// <param name="logger">The host logger.</param>
    /// <param name="pendingCount">The number of pending migrations.</param>
    /// <param name="pendingMigrations">The comma-separated pending migration identifiers.</param>
    [LoggerMessage(
        Level = LogLevel.Critical,
        Message = "Database has {PendingCount} pending core migration(s) ({PendingMigrations}), but Database:AutoMigrate is disabled. Run with --migrate-only before starting this node.")]
    private static partial void LogPendingCoreMigrationsWithAutoMigrateDisabled(
        ILogger logger,
        int pendingCount,
        string pendingMigrations);

    /// <summary>
    /// Logs a critical startup error when a plugin has pending database migrations while <c>Database:AutoMigrate</c> is disabled.
    /// </summary>
    /// <param name="logger">The host logger.</param>
    /// <param name="pluginId">The plugin identifier.</param>
    /// <param name="pendingCount">The number of pending plugin migrations.</param>
    /// <param name="pendingMigrations">The comma-separated pending plugin migration identifiers.</param>
    [LoggerMessage(
        Level = LogLevel.Critical,
        Message = "Plugin '{PluginId}' has {PendingCount} pending database migration(s) ({PendingMigrations}), but Database:AutoMigrate is disabled. Run with --migrate-only before starting this node.")]
    private static partial void LogPendingPluginMigrationsWithAutoMigrateDisabled(
        ILogger logger,
        string pluginId,
        int pendingCount,
        string pendingMigrations);

    /// <summary>
    /// Logs completion of <c>--migrate-only</c> mode prior to exiting.
    /// </summary>
    /// <param name="logger">The host logger.</param>
    [LoggerMessage(
        Level = LogLevel.Information,
        Message = "Core and plugin database migrations completed successfully (--migrate-only). Exiting.")]
    private static partial void LogMigrateOnlyCompleted(ILogger logger);

    /// <summary>
    /// Logs an external plugin rejected or failed during startup.
    /// </summary>
    /// <param name="logger">The host logger.</param>
    /// <param name="pluginId">The plugin identifier.</param>
    /// <param name="reason">The diagnostic failure reason.</param>
    [LoggerMessage(
        Level = LogLevel.Warning,
        Message = "Startup rejected external plugin '{PluginId}': {Reason}")]
    private static partial void LogExternalPluginStartupFailed(
        ILogger logger,
        string pluginId,
        string reason);
}
