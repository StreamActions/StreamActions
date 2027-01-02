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

using Doka.EntityFrameworkCore.MySql;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using StreamActions.Core.Configuration;
using StreamActions.Core.Entities.Auth;
using StreamActions.Core.Entities.Workspaces;
using StreamActions.Database.Providers;
using StreamActions.Database.Services;
using System.Globalization;
using Xunit;

namespace StreamActions.Database.Tests.Migrations;

/// <summary>
/// Verifies EF Core baseline migrations across all database providers, SQLite lifecycle round-trips,
/// pre-migration backups, and expand-and-contract rolling compatibility.
/// </summary>
public sealed class DatabaseMigrationsTests
{
    #region HasPendingModelChanges
    /// <summary>
    /// Verifies that every provider design-time factory (and MariaDB sharing the MySQL context)
    /// produces non-empty migrations, zero pending model changes, and no-tracking defaults.
    /// </summary>
    /// <param name="provider">The database provider under test.</param>
    [Theory]
    [Trait("Member", "HasPendingModelChanges")]
    [InlineData(DatabaseProvider.Sqlite)]
    [InlineData(DatabaseProvider.Postgres)]
    [InlineData(DatabaseProvider.MySql)]
    [InlineData(DatabaseProvider.MariaDb)]
    [InlineData(DatabaseProvider.SqlServer)]
    public void HasPendingModelChanges_WhenComparedToBaselineMigrations_IsFalseWithNonEmptyMigrations(
        DatabaseProvider provider)
    {
        using StreamActionsDbContext context = CreateDesignTimeContext(provider);

        _ = context.ChangeTracker.QueryTrackingBehavior.Should().Be(QueryTrackingBehavior.NoTracking);
        _ = context.Database.GetMigrations().Should().NotBeEmpty();
        _ = context.Database.HasPendingModelChanges().Should().BeFalse();
    }
    #endregion

    #region MigrateAsync
    /// <summary>
    /// Verifies an offline SQLite <c>0 -> Latest -> 0 -> Latest</c> migration lifecycle and confirms
    /// <see cref="DatabaseMigrationService.CreateSqlitePreMigrationBackupAsync"/> captures a readable snapshot.
    /// </summary>
    [Fact]
    [Trait("Member", "MigrateAsync")]
    public async Task MigrateAsync_WhenRunOnSqlite_AppliesRevertsReappliesAndCreatesBackup()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string tempRoot = Path.Combine(Path.GetTempPath(), $"sa-mig-lifecycle-{Guid.NewGuid():N}");
        string dbPath = Path.Combine(tempRoot, "streamactions.db");
        string backupDir = Path.Combine(tempRoot, "backups");
        string connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = dbPath,
            Pooling = false,
        }.ConnectionString;

        _ = Directory.CreateDirectory(tempRoot);
        try
        {
            DbContextOptionsBuilder<SqliteStreamActionsDbContext> optionsBuilder = new();
            _ = StreamActionsDbContext.ConfigureDefaultOptions(optionsBuilder)
                .UseSqlite(connectionString);

            SqliteStreamActionsDbContext db = new(optionsBuilder.Options);
            await using (db.ConfigureAwait(false))
            {
                IMigrator migrator = db.GetService<IMigrator>();
                string[] expectedMigrations = [.. db.Database.GetMigrations()];
                _ = expectedMigrations.Should().NotBeEmpty();

                await migrator.MigrateAsync(null, ct);
                _ = (await db.Database.GetAppliedMigrationsAsync(ct)).Should().Equal(expectedMigrations);
                _ = (await db.Database.GetPendingMigrationsAsync(ct)).Should().BeEmpty();

                Guid userId = Guid.CreateVersion7();
                Guid workspaceId = Guid.CreateVersion7();
                _ = db.PanelUsers.Add(new PanelUser
                {
                    Id = userId,
                    DisplayName = "Migration Test Broadcaster",
                    IsRoot = true,
                    IsGlobalAdmin = true,
                    CreatedAtUtc = DateTimeOffset.UtcNow,
                });
                _ = db.Workspaces.Add(new Workspace
                {
                    Id = workspaceId,
                    OwnerUserId = userId,
                    Name = "Migration Lifecycle Workspace",
                    Slug = $"mig-{workspaceId:N}",
                    CreatedAtUtc = DateTimeOffset.UtcNow,
                });
                _ = await db.SaveChangesAsync(ct);

                string backupPath = await DatabaseMigrationService.CreateSqlitePreMigrationBackupAsync(
                    db,
                    "PostBaselineSnapshot",
                    backupDir,
                    ct);
                _ = File.Exists(backupPath).Should().BeTrue();

                string backupConnectionString = new SqliteConnectionStringBuilder
                {
                    DataSource = backupPath,
                    Mode = SqliteOpenMode.ReadOnly,
                    Pooling = false,
                }.ConnectionString;
                SqliteConnection verifyConnection = new(backupConnectionString);
                await using (verifyConnection.ConfigureAwait(false))
                {
                    await verifyConnection.OpenAsync(ct);
                    SqliteCommand command = verifyConnection.CreateCommand();
                    await using (command.ConfigureAwait(false))
                    {
                        command.CommandText = "SELECT COUNT(*) FROM workspaces WHERE id = $id;";
                        _ = command.Parameters.AddWithValue("$id", workspaceId.ToString().ToUpperInvariant());
                        long workspaceCount = Convert.ToInt64(await command.ExecuteScalarAsync(ct), CultureInfo.InvariantCulture);
                        _ = workspaceCount.Should().Be(1L);

                        command.CommandText = "SELECT COUNT(*) FROM __EFMigrationsHistory;";
                        command.Parameters.Clear();
                        long historyCount = Convert.ToInt64(await command.ExecuteScalarAsync(ct), CultureInfo.InvariantCulture);
                        _ = historyCount.Should().Be(expectedMigrations.Length);
                    }
                }

                await migrator.MigrateAsync("0", ct);
                _ = (await db.Database.GetAppliedMigrationsAsync(ct)).Should().BeEmpty();
                _ = (await db.Database.GetPendingMigrationsAsync(ct)).Should().Equal(expectedMigrations);

                await migrator.MigrateAsync(null, ct);
                _ = (await db.Database.GetAppliedMigrationsAsync(ct)).Should().Equal(expectedMigrations);
                _ = (await db.Database.GetPendingMigrationsAsync(ct)).Should().BeEmpty();
            }
        }
        finally
        {
            TryDeleteDirectory(tempRoot);
        }
    }
    #endregion

    #region ExpandAndContract
    /// <summary>
    /// Verifies that an older <c>N-1</c> model operates cleanly against an expanded SQLite schema
    /// containing an extra nullable column and a future migration history row, with idempotent data backfill.
    /// </summary>
    [Fact]
    [Trait("Member", "ExpandAndContract")]
    public async Task ExpandAndContract_WhenOlderModelReadsExpandedSchemaWithFutureMigration_SucceedsAndBackfillsIdempotently()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string tempRoot = Path.Combine(Path.GetTempPath(), $"sa-mig-expand-{Guid.NewGuid():N}");
        string dbPath = Path.Combine(tempRoot, "expand-contract.db");
        string connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = dbPath,
            Pooling = false,
        }.ConnectionString;

        _ = Directory.CreateDirectory(tempRoot);
        try
        {
            SqliteConnection setupConnection = new(connectionString);
            await using (setupConnection.ConfigureAwait(false))
            {
                await setupConnection.OpenAsync(ct);
                SqliteCommand command = setupConnection.CreateCommand();
                await using (command.ConfigureAwait(false))
                {
                    command.CommandText = """
                    CREATE TABLE "__EFMigrationsHistory" (
                        "migration_id" TEXT NOT NULL CONSTRAINT "PK___EFMigrationsHistory" PRIMARY KEY,
                        "product_version" TEXT NOT NULL
                    );
                    INSERT INTO "__EFMigrationsHistory" ("migration_id", "product_version")
                    VALUES ('20990101000000_FutureExpandMigration', '10.0.0');

                    CREATE TABLE "expand_contract_items" (
                        "id" TEXT NOT NULL CONSTRAINT "PK_expand_contract_items" PRIMARY KEY,
                        "name" TEXT NOT NULL,
                        "is_active" INTEGER NOT NULL,
                        "expanded_notes" TEXT NULL
                    );
                    INSERT INTO "expand_contract_items" ("id", "name", "is_active", "expanded_notes")
                    VALUES
                        ('11111111-1111-1111-1111-111111111111', 'Alpha', 1, NULL),
                        ('22222222-2222-2222-2222-222222222222', 'Beta', 1, 'Preset');
                    """;
                    _ = await command.ExecuteNonQueryAsync(ct);
                }
            }

            DbContextOptions<TestExpandContractDbContext> options = new DbContextOptionsBuilder<TestExpandContractDbContext>()
                .UseSqlite(connectionString)
                .UseSnakeCaseNamingConvention()
                .Options;

            TestExpandContractDbContext olderContext = new(options);
            await using (olderContext.ConfigureAwait(false))
            {
                _ = (await olderContext.Database.GetPendingMigrationsAsync(ct)).Should().BeEmpty();

                List<TestExpandContractItem> items = await olderContext.Items
                    .OrderBy(static item => item.Name)
                    .ToListAsync(ct);
                _ = items.Should().HaveCount(2);
                _ = items.Select(static item => item.Name).Should().Equal("Alpha", "Beta");

                _ = olderContext.Items.Add(new TestExpandContractItem
                {
                    Id = Guid.Parse("33333333-3333-3333-3333-333333333333"),
                    Name = "Gamma",
                    IsActive = true,
                });
                _ = await olderContext.SaveChangesAsync(ct);

                const string backfillSql = """
                    UPDATE "expand_contract_items"
                    SET "expanded_notes" = "name"
                    WHERE "expanded_notes" IS NULL;
                    """;
                _ = await olderContext.Database.ExecuteSqlRawAsync(backfillSql, ct);
                _ = await olderContext.Database.ExecuteSqlRawAsync(backfillSql, ct);
            }

            SqliteConnection verifyConnection = new(connectionString);
            await using (verifyConnection.ConfigureAwait(false))
            {
                await verifyConnection.OpenAsync(ct);
                SqliteCommand verifyCommand = verifyConnection.CreateCommand();
                await using (verifyCommand.ConfigureAwait(false))
                {
                    verifyCommand.CommandText = """
                        SELECT "name", "expanded_notes"
                        FROM "expand_contract_items"
                        ORDER BY "name";
                        """;
                    List<(string Name, string? Notes)> rows = [];
                    SqliteDataReader reader = await verifyCommand.ExecuteReaderAsync(ct);
                    await using (reader.ConfigureAwait(false))
                    {
                        while (await reader.ReadAsync(ct))
                        {
                            rows.Add((reader.GetString(0), await reader.IsDBNullAsync(1, ct) ? null : reader.GetString(1)));
                        }
                    }

                    _ = rows.Should().Equal(
                        ("Alpha", "Alpha"),
                        ("Beta", "Preset"),
                        ("Gamma", "Gamma"));
                }
            }
        }
        finally
        {
            TryDeleteDirectory(tempRoot);
        }
    }

    /// <summary>
    /// Verifies that the real <see cref="SqliteStreamActionsDbContext"/> tolerates an extra future
    /// migration row in <c>__EFMigrationsHistory</c> with zero pending migrations.
    /// </summary>
    [Fact]
    [Trait("Member", "ExpandAndContract")]
    public async Task ExpandAndContract_WhenRealSqliteDbContainsFutureMigrationHistoryRow_ReportsNoPendingMigrations()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string tempRoot = Path.Combine(Path.GetTempPath(), $"sa-mig-future-{Guid.NewGuid():N}");
        string dbPath = Path.Combine(tempRoot, "streamactions.db");
        string connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = dbPath,
            Pooling = false,
        }.ConnectionString;

        _ = Directory.CreateDirectory(tempRoot);
        try
        {
            DbContextOptionsBuilder<SqliteStreamActionsDbContext> optionsBuilder = new();
            _ = StreamActionsDbContext.ConfigureDefaultOptions(optionsBuilder)
                .UseSqlite(connectionString);

            SqliteStreamActionsDbContext db = new(optionsBuilder.Options);
            await using (db.ConfigureAwait(false))
            {
                await db.Database.MigrateAsync(ct);
                _ = await db.Database.ExecuteSqlRawAsync(
                    """
                    INSERT INTO "__EFMigrationsHistory" ("migration_id", "product_version")
                    VALUES ('20990101000000_FutureSchemaExpand', '10.0.0');
                    """,
                    ct);

                _ = (await db.Database.GetPendingMigrationsAsync(ct)).Should().BeEmpty();
                _ = (await db.Workspaces.CountAsync(ct)).Should().Be(0);
            }
        }
        finally
        {
            TryDeleteDirectory(tempRoot);
        }
    }
    #endregion

    /// <summary>
    /// Instantiates the provider context through its offline design-time factory (or MariaDB version override for the shared MySQL context).
    /// </summary>
    /// <param name="provider">The database provider.</param>
    /// <returns>The created <see cref="StreamActionsDbContext"/>.</returns>
    private static StreamActionsDbContext CreateDesignTimeContext(DatabaseProvider provider) => provider switch
    {
        DatabaseProvider.Sqlite => new SqliteDesignTimeDbContextFactory().CreateDbContext([]),
        DatabaseProvider.Postgres => new PostgresDesignTimeDbContextFactory().CreateDbContext([]),
        DatabaseProvider.MySql => new MySqlDesignTimeDbContextFactory().CreateDbContext([]),
        DatabaseProvider.MariaDb => CreateMariaDbContext(),
        DatabaseProvider.SqlServer => new SqlServerDesignTimeDbContextFactory().CreateDbContext([]),
        _ => throw new ArgumentOutOfRangeException(nameof(provider), provider, "Unsupported database provider."),
    };

    /// <summary>
    /// Creates a <see cref="MySqlStreamActionsDbContext"/> targeting MariaDB 11.8 using an explicit offline server version.
    /// </summary>
    /// <returns>The configured MariaDB <see cref="MySqlStreamActionsDbContext"/>.</returns>
    private static MySqlStreamActionsDbContext CreateMariaDbContext()
    {
        DbContextOptionsBuilder<MySqlStreamActionsDbContext> optionsBuilder = new();
        _ = StreamActionsDbContext.ConfigureDefaultOptions(optionsBuilder)
            .UseMySql(
                "Server=localhost;Database=streamactions_design;Uid=streamactions",
                MySqlServerVersion.MariaDb(new Version(11, 8, 0)));
        return new MySqlStreamActionsDbContext(optionsBuilder.Options);
    }

    /// <summary>
    /// Removes a temporary test directory on a best-effort basis.
    /// </summary>
    /// <param name="path">The directory path to delete.</param>
    private static void TryDeleteDirectory(string path)
    {
        if (!Directory.Exists(path))
        {
            return;
        }

        try
        {
            Directory.Delete(path, recursive: true);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    /// <summary>
    /// Synthetic older-version context modeling only the original columns of <c>expand_contract_items</c>.
    /// </summary>
    /// <param name="options">The context options.</param>
    private sealed class TestExpandContractDbContext(DbContextOptions<TestExpandContractDbContext> options)
        : DbContext(options)
    {
        /// <summary>
        /// Gets the expand-and-contract test items table.
        /// </summary>
        public DbSet<TestExpandContractItem> Items => this.Set<TestExpandContractItem>();

        /// <inheritdoc/>
        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            ArgumentNullException.ThrowIfNull(modelBuilder);

            _ = modelBuilder.Entity<TestExpandContractItem>(static entity =>
            {
                _ = entity.ToTable("expand_contract_items");
                _ = entity.HasKey(static item => item.Id);
                _ = entity.Property(static item => item.Name).IsRequired();
                _ = entity.Property(static item => item.IsActive).IsRequired();
            });
        }
    }

    /// <summary>
    /// Synthetic entity representing the pre-expansion shape of a row in <c>expand_contract_items</c>.
    /// </summary>
    private sealed class TestExpandContractItem
    {
        /// <summary>
        /// Gets or sets the unique row identifier.
        /// </summary>
        public Guid Id { get; set; }

        /// <summary>
        /// Gets or sets the item name.
        /// </summary>
        public string Name { get; set; } = string.Empty;

        /// <summary>
        /// Gets or sets a value indicating whether the item is active.
        /// </summary>
        public bool IsActive { get; set; }
    }
}
