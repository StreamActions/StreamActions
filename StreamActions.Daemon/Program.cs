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

using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using StreamActions.Core;
using StreamActions.Core.Auth;
using StreamActions.Core.Configuration;
using StreamActions.Core.Plugins;
using StreamActions.Core.Security;
using StreamActions.Daemon.Cli;
using StreamActions.Daemon.Platforms;
using StreamActions.Daemon.Security;
using StreamActions.Daemon.Services;
using StreamActions.Daemon.Telemetry;
using StreamActions.Database;
using StreamActions.Database.Services;
using StreamActions.Scripting;
using StreamActions.Scripting.Runtime;
using StreamActions.Twitch.UI.Plugins;
using StreamActions.Web;
using System.Diagnostics.CodeAnalysis;
using System.Reflection;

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

        using IDisposable? sentryHandle = SentryBootstrapInitializer.InitializePreDatabase(preDbBootstrap, preDbRedactor);

        try
        {
            WebApplicationBuilder builder = WebApplication.CreateBuilder([.. cliOptions.RemainingArgs]);
            DaemonBootstrapConfiguration.ApplyToConfigurationBuilder(builder.Configuration, cliOptions);

            _ = builder.Host.UseWindowsService();
            _ = builder.Host.UseSystemd();

            _ = builder.Host.ConfigureServices((hostContext, services) =>
            {
                BootstrapOptions bootstrap = new();
                hostContext.Configuration.GetSection(BootstrapOptions.SectionName).Bind(bootstrap);

                EnsureBootstrapDirectories(bootstrap);

                _ = services.AddStreamActionsCore(hostContext.Configuration);
                _ = services.AddStreamActionsDatabase(hostContext.Configuration);

                Assembly[] pluginStartupAssemblies =
                [
                    typeof(CorePluginStartup).Assembly,
                    typeof(TwitchPluginStartup).Assembly,
                ];
                Assembly[] webPluginAssemblies =
                [
                    typeof(TwitchPluginStartup).Assembly,
                ];

                _ = services.AddStreamActionsWeb(webPluginAssemblies);
                _ = services.Configure<LocalizationOptions>(locOptions =>
                {
                    if (!string.IsNullOrWhiteSpace(bootstrap.Paths.PluginsDir)
                        && !locOptions.AdditionalLocalesDirectories.Contains(bootstrap.Paths.PluginsDir, StringComparer.OrdinalIgnoreCase))
                    {
                        locOptions.AdditionalLocalesDirectories.Add(bootstrap.Paths.PluginsDir);
                    }

                    foreach (Assembly pluginAssembly in webPluginAssemblies)
                    {
                        if (!locOptions.PluginLocaleAssemblies.Contains(pluginAssembly))
                        {
                            locOptions.PluginLocaleAssemblies.Add(pluginAssembly);
                        }
                    }
                });
                _ = PluginStartupHost.DiscoverAndConfigure(services, pluginStartupAssemblies, bootstrap);
                services.TryAddSingleton<ITwitchSessionLeaseProvider, TwitchUiSessionLeaseProvider>();
                _ = services.AddStreamActionsScripting();
                _ = services.AddHttpClient();

                _ = DataProtectionKeyRingConfigurator.Configure(services, bootstrap);
                services.TryAddSingleton<IRootKeyManagementService, RootKeyManagementService>();

                _ = services.AddHealthChecks()
                    .AddCheck<DatabaseReadinessHealthCheck>("database", tags: ["ready"]);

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
            if (!string.IsNullOrWhiteSpace(resolvedBootstrap.DataProtection.CertificatePassword))
            {
                app.Services.GetRequiredService<ISecretRedactor>().RegisterSecret(resolvedBootstrap.DataProtection.CertificatePassword);
            }

            LogStartupCryptoPosture(app.Services);

            await InitializeDatabaseAsync(app.Services).ConfigureAwait(false);
            await ConfigureAndMigratePluginsAsync(app.Services, app.Lifetime.ApplicationStopping).ConfigureAwait(false);

            bool noWeb = cliOptions.NoWeb
                || app.Configuration.GetValue<bool>("NoWeb")
                || app.Configuration.GetValue<bool>("Bootstrap:NoWeb");

            if (noWeb)
            {
                _ = app.MapHealthChecks("/healthz", new HealthCheckOptions
                {
                    Predicate = static _ => false,
                });
                _ = app.MapHealthChecks("/readyz", new HealthCheckOptions
                {
                    Predicate = static r => r.Tags.Contains("ready"),
                });
            }
            else
            {
                _ = app.MapStreamActionsWeb();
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
    /// Creates or migrates the database schema on startup, taking a pre-migration backup for SQLite when pending migrations exist.
    /// </summary>
    /// <param name="services">The application service provider.</param>
    /// <returns>A task representing the asynchronous initialization operation.</returns>
    private static async Task InitializeDatabaseAsync(IServiceProvider services)
    {
        IDbContextFactory<StreamActionsDbContext> contextFactory = services.GetRequiredService<IDbContextFactory<StreamActionsDbContext>>();
        BootstrapOptions bootstrap = services.GetRequiredService<IOptions<BootstrapOptions>>().Value;

        StreamActionsDbContext dbContext = await contextFactory.CreateDbContextAsync().ConfigureAwait(false);
        await using (dbContext.ConfigureAwait(false))
        {
            IEnumerable<string> allMigrations = dbContext.Database.GetMigrations();
            if (!allMigrations.Any())
            {
                _ = await dbContext.Database.EnsureCreatedAsync().ConfigureAwait(false);
                return;
            }

            List<string> pendingMigrations = [.. await dbContext.Database.GetPendingMigrationsAsync().ConfigureAwait(false)];
            if (pendingMigrations.Count == 0)
            {
                return;
            }

            if (bootstrap.Database.Provider == DatabaseProvider.Sqlite)
            {
                _ = await DatabaseMigrationService.CreateSqlitePreMigrationBackupAsync(
                    dbContext,
                    pendingMigrations[^1],
                    bootstrap.Paths.BackupDir).ConfigureAwait(false);
            }

            await DatabaseMigrationService.AcquireAdvisoryLockAsync(dbContext, bootstrap.Database.Provider).ConfigureAwait(false);
            try
            {
                await dbContext.Database.MigrateAsync().ConfigureAwait(false);
            }
            finally
            {
                await DatabaseMigrationService.ReleaseAdvisoryLockAsync(dbContext, bootstrap.Database.Provider).ConfigureAwait(false);
            }
        }
    }

    /// <summary>
    /// Invokes all registered <see cref="IPluginDbContextConfigurator"/> implementations to configure and migrate plugin schemas.
    /// </summary>
    /// <param name="services">The application service provider.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A task representing the asynchronous plugin database migration operation.</returns>
    [SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase", Justification = "Plugin database configurators expect lowercase provider identifiers such as sqlite or postgres.")]
    private static async Task ConfigureAndMigratePluginsAsync(
        IServiceProvider services,
        CancellationToken cancellationToken)
    {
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
}
