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
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using StreamActions.Core.Configuration;
using StreamActions.Daemon.Cli;
using StreamActions.Database;
using StreamActions.Database.Providers;
using System.Globalization;
using Xunit;

namespace StreamActions.Daemon.Tests;

/// <summary>
/// Verifies CLI migration flags, <c>--migrate-only</c>, <c>Database:AutoMigrate=false</c>,
/// rolling future-migration tolerance, and empty-migrations startup guards.
/// </summary>
[Collection("SentrySdk")]
public sealed class DatabaseMigrationStartupTests
{
    #region Parse
    /// <summary>
    /// Verifies that <c>--migrate-only</c> and <c>--auto-migrate</c> CLI flags parse into the expected options and overrides.
    /// </summary>
    /// <param name="flag">The <c>--auto-migrate</c> flag form.</param>
    /// <param name="expectedValue">The expected configuration override value.</param>
    [Theory]
    [Trait("Member", "Parse")]
    [InlineData("--auto-migrate", "true")]
    [InlineData("--auto-migrate=true", "true")]
    [InlineData("--auto-migrate=false", "false")]
    public void Parse_WhenMigrateOnlyAndAutoMigrateProvided_MapsOptionsAndOverrides(string flag, string expectedValue)
    {
        DaemonCliOptions parsed = DaemonCliParser.Parse(["--migrate-only", flag]);

        _ = parsed.MigrateOnly.Should().BeTrue();
        _ = parsed.ConfigurationOverrides.Should().Contain(
            new KeyValuePair<string, string?>("Bootstrap:Database:AutoMigrate", expectedValue));
    }
    #endregion

    #region BuildPreDatabaseOptions
    /// <summary>
    /// Verifies that <c>STREAMACTIONS_DATABASE_AUTOMIGRATE</c> binds to <see cref="DatabaseBootstrapOptions.AutoMigrate"/>
    /// and that <c>Bootstrap:Database:AutoMigrate</c> takes precedence over <c>Database:AutoMigrate</c>.
    /// </summary>
    [Fact]
    [Trait("Member", "BuildPreDatabaseOptions")]
    public void BuildPreDatabaseOptions_AndResolveAutoMigrate_RespectPrecedenceAndEnvOverride()
    {
        DaemonCliOptions emptyCli = DaemonCliParser.Parse([]);

        BootstrapOptions envDisabled = DaemonBootstrapConfiguration.BuildPreDatabaseOptions(
            emptyCli,
            static name => string.Equals(name, "STREAMACTIONS_DATABASE_AUTOMIGRATE", StringComparison.Ordinal) ? "false" : null);
        _ = envDisabled.Database.AutoMigrate.Should().BeFalse();

        IConfigurationRoot legacyOnlyConfig = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase)
            {
                ["Database:AutoMigrate"] = "false",
            })
            .Build();
        _ = Program.ResolveAutoMigrate(legacyOnlyConfig, new BootstrapOptions()).Should().BeFalse();

        IConfigurationRoot precedenceConfig = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase)
            {
                ["Database:AutoMigrate"] = "false",
                ["Bootstrap:Database:AutoMigrate"] = "true",
            })
            .Build();
        _ = Program.ResolveAutoMigrate(precedenceConfig, new BootstrapOptions { Database = new DatabaseBootstrapOptions { AutoMigrate = true } })
            .Should().BeTrue();
    }
    #endregion

    #region Main
    /// <summary>
    /// Verifies that <c>--migrate-only</c> executes SQLite migrations, creates a pre-migration backup,
    /// and returns exit code <c>0</c> without starting Kestrel or hosted services.
    /// </summary>
    [Fact]
    [Trait("Member", "Main")]
    public async Task Main_WhenMigrateOnlyFlagProvided_MigratesSqliteAndExitsZero()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using TempMigrationDirectories dirs = new();
        string[] args =
        [
            "--migrate-only",
            $"--config-dir={dirs.ConfigDir}",
            $"--data-dir={dirs.DataDir}",
            $"--log-dir={dirs.LogDir}",
            $"--plugins-dir={dirs.PluginsDir}",
            $"--backup-dir={dirs.BackupDir}",
            "--disable-external-plugins",
            "--Bootstrap:Sentry:Enabled=false",
            "--Bootstrap:Database:AutoMigrate=false",
            $"--Bootstrap:Node:InstanceId=migrate-only-{Guid.NewGuid():N}",
        ];

        int exitCode = await Program.Main(args);

        _ = exitCode.Should().Be(0);

        string dbPath = Path.Combine(dirs.DataDir, "streamactions.db");
        _ = File.Exists(dbPath).Should().BeTrue();
        _ = Directory.GetFiles(dirs.BackupDir, "streamactions.pre-migration-*.db").Should().ContainSingle();

        string connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = dbPath,
            Mode = SqliteOpenMode.ReadOnly,
            Pooling = false,
        }.ConnectionString;
        SqliteConnection connection = new(connectionString);
        await using (connection.ConfigureAwait(false))
        {
            await connection.OpenAsync(ct);
            SqliteCommand command = connection.CreateCommand();
            await using (command.ConfigureAwait(false))
            {
                command.CommandText = "SELECT COUNT(*) FROM __EFMigrationsHistory;";
                long appliedCount = Convert.ToInt64(await command.ExecuteScalarAsync(ct), CultureInfo.InvariantCulture);
                _ = appliedCount.Should().BePositive();
            }
        }
    }
    #endregion

    #region InitializeDatabaseAsync
    /// <summary>
    /// Verifies that <see cref="Program.InitializeDatabaseAsync"/> fails fast with a critical log
    /// when <c>Database:AutoMigrate</c> is disabled and core migrations are pending.
    /// </summary>
    [Fact]
    [Trait("Member", "InitializeDatabaseAsync")]
    public async Task InitializeDatabaseAsync_WhenAutoMigrateDisabledAndCoreMigrationsPending_ThrowsAndLogsCritical()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using TempMigrationDirectories dirs = new();
        CapturingLogger<Program> logger = new();
        ServiceProvider services = BuildSqliteServices(dirs, autoMigrate: false, logger);
        await using (services.ConfigureAwait(false))
        {
            Func<Task> act = () => Program.InitializeDatabaseAsync(services, autoMigrate: false, ct);

            _ = await act.Should().ThrowAsync<InvalidOperationException>()
                .WithMessage("*pending core migration*Database:AutoMigrate is disabled*");
            _ = logger.Entries.Should().Contain(static entry =>
                entry.Level == LogLevel.Critical && entry.Message.Contains("Database:AutoMigrate is disabled", StringComparison.Ordinal));
        }

        string dbPath = Path.Combine(dirs.DataDir, "streamactions.db");
        if (File.Exists(dbPath))
        {
            string connectionString = new SqliteConnectionStringBuilder
            {
                DataSource = dbPath,
                Mode = SqliteOpenMode.ReadOnly,
                Pooling = false,
            }.ConnectionString;
            SqliteConnection connection = new(connectionString);
            await using (connection.ConfigureAwait(false))
            {
                await connection.OpenAsync(ct);
                SqliteCommand command = connection.CreateCommand();
                await using (command.ConfigureAwait(false))
                {
                    command.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name = 'workspaces';";
                    long tableCount = Convert.ToInt64(await command.ExecuteScalarAsync(ct), CultureInfo.InvariantCulture);
                    _ = tableCount.Should().Be(0L);
                }
            }
        }
    }

    /// <summary>
    /// Verifies that <see cref="Program.InitializeDatabaseAsync"/> succeeds when <c>Database:AutoMigrate</c>
    /// is disabled and the database is up to date or contains a future migration history row.
    /// </summary>
    [Fact]
    [Trait("Member", "InitializeDatabaseAsync")]
    public async Task InitializeDatabaseAsync_WhenAutoMigrateDisabledAndFutureMigrationExists_Succeeds()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using TempMigrationDirectories dirs = new();
        CapturingLogger<Program> logger = new();
        ServiceProvider services = BuildSqliteServices(dirs, autoMigrate: false, logger);
        await using (services.ConfigureAwait(false))
        {
            await Program.InitializeDatabaseAsync(services, autoMigrate: true, ct);

            IDbContextFactory<StreamActionsDbContext> factory = services.GetRequiredService<IDbContextFactory<StreamActionsDbContext>>();
            StreamActionsDbContext db = await factory.CreateDbContextAsync(ct);
            await using (db.ConfigureAwait(false))
            {
                _ = await db.Database.ExecuteSqlRawAsync(
                    """
                    INSERT INTO "__EFMigrationsHistory" ("migration_id", "product_version")
                    VALUES ('20990101000000_FutureRollingMigration', '10.0.0');
                    """,
                    ct);
            }

            Func<Task> act = () => Program.InitializeDatabaseAsync(services, autoMigrate: false, ct);
            _ = await act.Should().NotThrowAsync();
            _ = logger.Entries.Should().NotContain(static entry => entry.Level == LogLevel.Critical);
        }
    }

    /// <summary>
    /// Verifies that <see cref="Program.InitializeDatabaseAsync"/> fails fast with a critical log
    /// when no EF Core migrations are discovered instead of calling <c>EnsureCreated</c>.
    /// </summary>
    [Fact]
    [Trait("Member", "InitializeDatabaseAsync")]
    public async Task InitializeDatabaseAsync_WhenNoMigrationsFound_ThrowsAndLogsCritical()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using TempMigrationDirectories dirs = new();
        CapturingLogger<Program> logger = new();
        string dbPath = Path.Combine(dirs.DataDir, "empty-migrations.db");
        string connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = dbPath,
            Pooling = false,
        }.ConnectionString;

        ServiceCollection serviceCollection = new();
        _ = serviceCollection.AddSingleton<ILogger<Program>>(logger);
        _ = serviceCollection.AddSingleton(Options.Create(new BootstrapOptions
        {
            Database = new DatabaseBootstrapOptions
            {
                Provider = DatabaseProvider.Sqlite,
                ConnectionString = connectionString,
            },
            Paths = dirs.ToPathOptions(),
        }));
        _ = serviceCollection.AddSingleton<IDbContextFactory<StreamActionsDbContext>>(
            new EmptyMigrationsDbContextFactory(connectionString));

        ServiceProvider services = serviceCollection.BuildServiceProvider();
        await using (services.ConfigureAwait(false))
        {
            Func<Task> act = () => Program.InitializeDatabaseAsync(services, autoMigrate: true, ct);

            _ = await act.Should().ThrowAsync<InvalidOperationException>()
                .WithMessage("*Refusing to call EnsureCreated*");
            _ = logger.Entries.Should().Contain(static entry =>
                entry.Level == LogLevel.Critical && entry.Message.Contains("EnsureCreated", StringComparison.Ordinal));
        }

        if (File.Exists(dbPath))
        {
            string readOnlyConnectionString = new SqliteConnectionStringBuilder
            {
                DataSource = dbPath,
                Mode = SqliteOpenMode.ReadOnly,
                Pooling = false,
            }.ConnectionString;
            SqliteConnection connection = new(readOnlyConnectionString);
            await using (connection.ConfigureAwait(false))
            {
                await connection.OpenAsync(ct);
                SqliteCommand command = connection.CreateCommand();
                await using (command.ConfigureAwait(false))
                {
                    command.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE type = 'table';";
                    long tableCount = Convert.ToInt64(await command.ExecuteScalarAsync(ct), CultureInfo.InvariantCulture);
                    _ = tableCount.Should().Be(0L);
                }
            }
        }
    }
    #endregion

    #region ConfigureAndMigratePluginsAsync
    /// <summary>
    /// Verifies that <see cref="Program.ConfigureAndMigratePluginsAsync"/> executes plugin configurators
    /// in deterministic case-insensitive <c>PluginId</c> order when automatic migration is enabled.
    /// </summary>
    [Fact]
    [Trait("Member", "ConfigureAndMigratePluginsAsync")]
    public async Task ConfigureAndMigratePluginsAsync_WhenAutoMigrateEnabled_RunsConfiguratorsInSortedOrder()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using TempMigrationDirectories dirs = new();
        List<string> callOrder = [];
        StubPluginDbContextConfigurator zeta = new("plugin.zeta", [], callOrder);
        StubPluginDbContextConfigurator alpha = new("plugin.alpha", [], callOrder);

        ServiceProvider services = BuildPluginServices(dirs, new CapturingLogger<Program>(), alpha, zeta);
        await using (services.ConfigureAwait(false))
        {
            await Program.ConfigureAndMigratePluginsAsync(services, autoMigrate: true, ct);
        }

        _ = callOrder.Should().Equal("plugin.alpha", "plugin.zeta");
    }

    /// <summary>
    /// Verifies that <see cref="Program.ConfigureAndMigratePluginsAsync"/> fails fast with a critical log
    /// and invokes no migrations when <c>Database:AutoMigrate</c> is disabled and any plugin reports pending migrations.
    /// </summary>
    [Fact]
    [Trait("Member", "ConfigureAndMigratePluginsAsync")]
    public async Task ConfigureAndMigratePluginsAsync_WhenAutoMigrateDisabledAndPluginHasPendingMigrations_ThrowsWithoutMigrating()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using TempMigrationDirectories dirs = new();
        List<string> callOrder = [];
        CapturingLogger<Program> logger = new();
        StubPluginDbContextConfigurator alpha = new("plugin.alpha", [], callOrder);
        StubPluginDbContextConfigurator beta = new("plugin.beta", ["20270101000000_AddBetaTable"], callOrder);

        ServiceProvider services = BuildPluginServices(dirs, logger, alpha, beta);
        await using (services.ConfigureAwait(false))
        {
            Func<Task> act = () => Program.ConfigureAndMigratePluginsAsync(services, autoMigrate: false, ct);

            _ = await act.Should().ThrowAsync<InvalidOperationException>()
                .WithMessage("*plugin.beta*20270101000000_AddBetaTable*");
            _ = callOrder.Should().BeEmpty();
            _ = logger.Entries.Should().Contain(static entry =>
                entry.Level == LogLevel.Critical && entry.Message.Contains("plugin.beta", StringComparison.Ordinal));
        }
    }

    /// <summary>
    /// Verifies that <see cref="Program.ConfigureAndMigratePluginsAsync"/> succeeds without invoking
    /// migrations when <c>Database:AutoMigrate</c> is disabled and all plugins report zero pending migrations.
    /// </summary>
    [Fact]
    [Trait("Member", "ConfigureAndMigratePluginsAsync")]
    public async Task ConfigureAndMigratePluginsAsync_WhenAutoMigrateDisabledAndPluginsAreUpToDate_SucceedsWithoutMigrating()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using TempMigrationDirectories dirs = new();
        List<string> callOrder = [];
        CapturingLogger<Program> logger = new();
        StubPluginDbContextConfigurator alpha = new("plugin.alpha", [], callOrder);

        ServiceProvider services = BuildPluginServices(dirs, logger, alpha);
        await using (services.ConfigureAwait(false))
        {
            Func<Task> act = () => Program.ConfigureAndMigratePluginsAsync(services, autoMigrate: false, ct);
            _ = await act.Should().NotThrowAsync();
            _ = callOrder.Should().BeEmpty();
            _ = logger.Entries.Should().NotContain(static entry => entry.Level == LogLevel.Critical);
        }
    }
    #endregion

    /// <summary>
    /// Builds a minimal DI container configured with a non-pooled SQLite <see cref="SqliteStreamActionsDbContext"/> factory.
    /// </summary>
    /// <param name="dirs">Temporary daemon directories.</param>
    /// <param name="autoMigrate">The configured auto-migrate value.</param>
    /// <param name="logger">The capturing logger instance.</param>
    /// <returns>The constructed <see cref="ServiceProvider"/>.</returns>
    private static ServiceProvider BuildSqliteServices(
        TempMigrationDirectories dirs,
        bool autoMigrate,
        ILogger<Program> logger)
    {
        string connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = Path.Combine(dirs.DataDir, "streamactions.db"),
            Pooling = false,
        }.ConnectionString;

        ServiceCollection serviceCollection = new();
        _ = serviceCollection.AddSingleton(logger);
        _ = serviceCollection.AddSingleton(Options.Create(new BootstrapOptions
        {
            Database = new DatabaseBootstrapOptions
            {
                Provider = DatabaseProvider.Sqlite,
                ConnectionString = connectionString,
                AutoMigrate = autoMigrate,
            },
            Paths = dirs.ToPathOptions(),
        }));
        _ = serviceCollection.AddSingleton<IDbContextFactory<StreamActionsDbContext>>(
            new SqliteDbContextFactory(connectionString));
        return serviceCollection.BuildServiceProvider();
    }

    /// <summary>
    /// Builds a minimal DI container containing the provided <see cref="IPluginDbContextConfigurator"/> instances.
    /// </summary>
    /// <param name="dirs">Temporary daemon directories.</param>
    /// <param name="logger">The capturing logger instance.</param>
    /// <param name="configurators">Plugin database configurators to register.</param>
    /// <returns>The constructed <see cref="ServiceProvider"/>.</returns>
    private static ServiceProvider BuildPluginServices(
        TempMigrationDirectories dirs,
        ILogger<Program> logger,
        params IPluginDbContextConfigurator[] configurators)
    {
        ServiceCollection serviceCollection = new();
        _ = serviceCollection.AddSingleton(logger);
        _ = serviceCollection.AddSingleton(Options.Create(new BootstrapOptions
        {
            Database = new DatabaseBootstrapOptions
            {
                Provider = DatabaseProvider.Sqlite,
            },
            Paths = dirs.ToPathOptions(),
        }));

        foreach (IPluginDbContextConfigurator configurator in configurators)
        {
            _ = serviceCollection.AddSingleton(configurator);
        }

        return serviceCollection.BuildServiceProvider();
    }

    /// <summary>
    /// Non-pooled factory producing <see cref="SqliteStreamActionsDbContext"/> instances with real compiled migrations.
    /// </summary>
    /// <param name="connectionString">The SQLite connection string.</param>
    private sealed class SqliteDbContextFactory(string connectionString) : IDbContextFactory<StreamActionsDbContext>
    {
        /// <inheritdoc/>
        public StreamActionsDbContext CreateDbContext()
        {
            DbContextOptionsBuilder<SqliteStreamActionsDbContext> optionsBuilder = new();
            _ = StreamActionsDbContext.ConfigureDefaultOptions(optionsBuilder)
                .UseSqlite(connectionString);
            return new SqliteStreamActionsDbContext(optionsBuilder.Options);
        }

        /// <inheritdoc/>
        public Task<StreamActionsDbContext> CreateDbContextAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(this.CreateDbContext());
    }

    /// <summary>
    /// Non-pooled factory producing base <see cref="StreamActionsDbContext"/> instances with no compiled migrations.
    /// </summary>
    /// <param name="connectionString">The SQLite connection string.</param>
    private sealed class EmptyMigrationsDbContextFactory(string connectionString) : IDbContextFactory<StreamActionsDbContext>
    {
        /// <inheritdoc/>
        public StreamActionsDbContext CreateDbContext()
        {
            DbContextOptionsBuilder<StreamActionsDbContext> optionsBuilder = new();
            _ = StreamActionsDbContext.ConfigureDefaultOptions(optionsBuilder)
                .UseSqlite(connectionString);
            return new StreamActionsDbContext(optionsBuilder.Options);
        }

        /// <inheritdoc/>
        public Task<StreamActionsDbContext> CreateDbContextAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(this.CreateDbContext());
    }

    /// <summary>
    /// Test double implementing <see cref="IPluginDbContextConfigurator"/> with configurable pending migrations.
    /// </summary>
    /// <param name="pluginId">The plugin identifier.</param>
    /// <param name="pendingMigrations">Pending migration identifiers returned by <see cref="GetPendingMigrationsAsync"/>.</param>
    /// <param name="callOrder">Shared list recording the order of <see cref="ConfigureAndMigrateAsync"/> calls.</param>
    private sealed class StubPluginDbContextConfigurator(
        string pluginId,
        IReadOnlyList<string> pendingMigrations,
        List<string> callOrder) : IPluginDbContextConfigurator
    {
        /// <inheritdoc/>
        public string PluginId => pluginId;

        /// <inheritdoc/>
        public Task<IReadOnlyList<string>> GetPendingMigrationsAsync(
            string provider,
            string connectionString,
            IServiceProvider serviceProvider,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(pendingMigrations);

        /// <inheritdoc/>
        public ValueTask ConfigureAndMigrateAsync(
            string databaseProvider,
            string connectionString,
            IServiceProvider services,
            CancellationToken cancellationToken = default)
        {
            callOrder.Add(pluginId);
            return ValueTask.CompletedTask;
        }
    }

    /// <summary>
    /// Captures structured log entries emitted through <see cref="ILogger{TCategoryName}"/>.
    /// </summary>
    /// <typeparam name="T">The logger category type.</typeparam>
    private sealed class CapturingLogger<T> : ILogger<T>
    {
        /// <summary>
        /// Gets the captured log entries.
        /// </summary>
        public List<(LogLevel Level, string Message)> Entries { get; } = [];

        /// <inheritdoc/>
        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        /// <inheritdoc/>
        public bool IsEnabled(LogLevel logLevel) => true;

        /// <inheritdoc/>
        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter) =>
            this.Entries.Add((logLevel, formatter(state, exception)));
    }

    /// <summary>
    /// Creates and disposes isolated temporary directories for daemon migration tests.
    /// </summary>
    private sealed class TempMigrationDirectories : IDisposable
    {
        /// <summary>
        /// Initializes a new instance of the <see cref="TempMigrationDirectories"/> class.
        /// </summary>
        public TempMigrationDirectories()
        {
            this.Root = Path.Combine(Path.GetTempPath(), $"sa-daemon-mig-test-{Guid.NewGuid():N}");
            this.ConfigDir = Path.Combine(this.Root, "config");
            this.DataDir = Path.Combine(this.Root, "data");
            this.LogDir = Path.Combine(this.Root, "logs");
            this.PluginsDir = Path.Combine(this.Root, "plugins");
            this.BackupDir = Path.Combine(this.Root, "backups");
            _ = Directory.CreateDirectory(this.ConfigDir);
            _ = Directory.CreateDirectory(this.DataDir);
            _ = Directory.CreateDirectory(this.LogDir);
            _ = Directory.CreateDirectory(this.PluginsDir);
            _ = Directory.CreateDirectory(this.BackupDir);
        }

        /// <summary>
        /// Gets the root temporary directory path.
        /// </summary>
        public string Root { get; }

        /// <summary>
        /// Gets the temporary configuration directory path.
        /// </summary>
        public string ConfigDir { get; }

        /// <summary>
        /// Gets the temporary data directory path.
        /// </summary>
        public string DataDir { get; }

        /// <summary>
        /// Gets the temporary log directory path.
        /// </summary>
        public string LogDir { get; }

        /// <summary>
        /// Gets the temporary plugins directory path.
        /// </summary>
        public string PluginsDir { get; }

        /// <summary>
        /// Gets the temporary backup directory path.
        /// </summary>
        public string BackupDir { get; }

        /// <summary>
        /// Converts the temporary directory layout into <see cref="PathBootstrapOptions"/>.
        /// </summary>
        /// <returns>The populated <see cref="PathBootstrapOptions"/>.</returns>
        public PathBootstrapOptions ToPathOptions() => new()
        {
            ConfigDir = this.ConfigDir,
            DataDir = this.DataDir,
            LogDir = this.LogDir,
            PluginsDir = this.PluginsDir,
            BackupDir = this.BackupDir,
        };

        /// <inheritdoc/>
        public void Dispose()
        {
            if (!Directory.Exists(this.Root))
            {
                return;
            }

            try
            {
                Directory.Delete(this.Root, recursive: true);
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }
    }
}
