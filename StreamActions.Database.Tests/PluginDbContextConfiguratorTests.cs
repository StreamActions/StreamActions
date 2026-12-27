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

using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using StreamActions.Core.Entities.Auth;
using StreamActions.Core.Entities.Workspaces;
using System.Data.Common;
using System.Diagnostics.CodeAnalysis;
using Xunit;
using EfMigration = Microsoft.EntityFrameworkCore.Migrations.Migration;

namespace StreamActions.Database.Tests;

public sealed class PluginDbContextConfiguratorTests
{
    #region ConfigureAndMigrateAsync

    [Fact]
    [Trait("Member", "ConfigureAndMigrateAsync")]
    public async Task ConfigureAndMigrateAsync_WithSqliteInMemory_CreatesPrefixedPluginTableAndIsolatedMigrationHistoryWithoutBreakingCoreContext()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string dbName = $"plugin_db_test_{Guid.NewGuid():N}";
        string connectionString = $"Data Source={dbName};Mode=Memory;Cache=Shared";

        using SqliteConnection keepAliveConnection = new(connectionString);
        await keepAliveConnection.OpenAsync(ct);

        DbContextOptionsBuilder<StreamActionsDbContext> coreOptionsBuilder = new();
        _ = StreamActionsDbContext.ConfigureDefaultOptions(coreOptionsBuilder)
            .UseSqlite(connectionString);

        StreamActionsDbContext coreDb = new(coreOptionsBuilder.Options);
        await using (coreDb.ConfigureAwait(false))
        {
            _ = await coreDb.Database.EnsureCreatedAsync(ct);

            Guid ownerId = Guid.CreateVersion7();
            Guid workspaceA = Guid.CreateVersion7();
            Guid workspaceB = Guid.CreateVersion7();

            _ = coreDb.PanelUsers.Add(new PanelUser
            {
                Id = ownerId,
                DisplayName = "Owner",
                IsRoot = true,
                IsGlobalAdmin = true,
                CreatedAtUtc = DateTimeOffset.UtcNow,
            });
            coreDb.Workspaces.AddRange(
                new Workspace
                {
                    Id = workspaceA,
                    OwnerUserId = ownerId,
                    Name = "Workspace A",
                    Slug = $"ws-a-{workspaceA:N}",
                    PrimaryPlatformId = "twitch",
                    CreatedAtUtc = DateTimeOffset.UtcNow,
                },
                new Workspace
                {
                    Id = workspaceB,
                    OwnerUserId = ownerId,
                    Name = "Workspace B",
                    Slug = $"ws-b-{workspaceB:N}",
                    PrimaryPlatformId = "twitch",
                    CreatedAtUtc = DateTimeOffset.UtcNow,
                });
            _ = await coreDb.SaveChangesAsync(ct);
        }

        ServiceProvider services = new ServiceCollection().BuildServiceProvider();
        await using (services.ConfigureAwait(false))
        {
            SamplePluginDbContextConfigurator configurator = new();
            await configurator.ConfigureAndMigrateAsync("sqlite", connectionString, services, ct);
        }

        List<string> tables = await QuerySqliteTableNamesAsync(keepAliveConnection, ct);
        _ = tables.Should().Contain("sample_notes_entries");
        _ = tables.Should().Contain("__EFMigrationsHistory_sample_notes");
        _ = tables.Should().Contain("workspaces");

        DbContextOptionsBuilder<SamplePluginDbContext> pluginOptionsBuilder = new();
        _ = pluginOptionsBuilder.UseSqlite(
            connectionString,
            static sqlite => _ = sqlite.MigrationsHistoryTable(SamplePluginDbContextConfigurator.HistoryTableName));

        Guid targetWorkspace = Guid.CreateVersion7();
        Guid otherWorkspace = Guid.CreateVersion7();

        SamplePluginDbContext pluginDb = new(pluginOptionsBuilder.Options);
        await using (pluginDb.ConfigureAwait(false))
        {
            pluginDb.Notes.AddRange(
                new SamplePluginNote
                {
                    Id = Guid.CreateVersion7(),
                    WorkspaceId = targetWorkspace,
                    NoteText = "Workspace scoped note",
                },
                new SamplePluginNote
                {
                    Id = Guid.CreateVersion7(),
                    WorkspaceId = otherWorkspace,
                    NoteText = "Other workspace note",
                });
            _ = await pluginDb.SaveChangesAsync(ct);

            List<SamplePluginNote> scopedNotes = await pluginDb.Notes
                .Where(n => n.WorkspaceId == targetWorkspace)
                .ToListAsync(ct);
            _ = scopedNotes.Should().ContainSingle().Which.NoteText.Should().Be("Workspace scoped note");
        }

        StreamActionsDbContext verifyCoreDb = new(coreOptionsBuilder.Options);
        await using (verifyCoreDb.ConfigureAwait(false))
        {
            int workspaceCount = await verifyCoreDb.Workspaces.CountAsync(ct);
            _ = workspaceCount.Should().Be(2);
        }
    }

    #endregion

    private static async Task<List<string>> QuerySqliteTableNamesAsync(
        SqliteConnection connection,
        CancellationToken cancellationToken)
    {
        List<string> names = [];
        DbCommand cmd = connection.CreateCommand();
        await using (cmd.ConfigureAwait(false))
        {
            cmd.CommandText = "SELECT name FROM sqlite_master WHERE type = 'table';";
            DbDataReader reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                {
                    names.Add(reader.GetString(0));
                }
            }
        }

        return names;
    }

    private sealed class SamplePluginNote
    {
        public Guid Id { get; set; }

        public Guid WorkspaceId { get; set; }

        public string NoteText { get; set; } = string.Empty;
    }

    private sealed class SamplePluginDbContext(DbContextOptions<SamplePluginDbContext> options)
        : DbContext(options)
    {
        public DbSet<SamplePluginNote> Notes => this.Set<SamplePluginNote>();

        protected override void OnModelCreating(ModelBuilder modelBuilder) => _ = modelBuilder.Entity<SamplePluginNote>(static entity =>
                                                                                       {
                                                                                           _ = entity.ToTable("sample_notes_entries");
                                                                                           _ = entity.HasKey(static e => e.Id);
                                                                                           _ = entity.Property(static e => e.WorkspaceId).IsRequired();
                                                                                           _ = entity.Property(static e => e.NoteText).IsRequired().HasMaxLength(200);
                                                                                           _ = entity.HasIndex(static e => e.WorkspaceId);
                                                                                       });
    }

    [DbContext(typeof(SamplePluginDbContext))]
    [Migration("20261128000000_InitialSamplePlugin")]
    [SuppressMessage("Performance", "CA1812:Avoid uninstantiated internal classes", Justification = "Instantiated via reflection by Entity Framework Core migrations.")]
    private sealed class InitialSamplePluginMigration : EfMigration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            _ = migrationBuilder.CreateTable(
                name: "sample_notes_entries",
                columns: static table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    WorkspaceId = table.Column<Guid>(type: "TEXT", nullable: false),
                    NoteText = table.Column<string>(type: "TEXT", maxLength: 200, nullable: false),
                },
                constraints: static table => _ = table.PrimaryKey("PK_sample_notes_entries", static x => x.Id));

            _ = migrationBuilder.CreateIndex(
                name: "IX_sample_notes_entries_WorkspaceId",
                table: "sample_notes_entries",
                column: "WorkspaceId");
        }

        protected override void Down(MigrationBuilder migrationBuilder) =>
            _ = migrationBuilder.DropTable(name: "sample_notes_entries");
    }

    private sealed class SamplePluginDbContextConfigurator : IPluginDbContextConfigurator
    {
        public const string HistoryTableName = "__EFMigrationsHistory_sample_notes";

        public string PluginId => "sample.notes";

        public async ValueTask ConfigureAndMigrateAsync(
            string databaseProvider,
            string connectionString,
            IServiceProvider services,
            CancellationToken cancellationToken = default)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(databaseProvider);
            ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);
            ArgumentNullException.ThrowIfNull(services);

            if (!string.Equals(databaseProvider, "sqlite", StringComparison.OrdinalIgnoreCase))
            {
                throw new NotSupportedException($"Unsupported provider '{databaseProvider}' in test configurator.");
            }

            DbContextOptionsBuilder<SamplePluginDbContext> builder = new();
            _ = builder.UseSqlite(
                connectionString,
                static sqlite => _ = sqlite.MigrationsHistoryTable(HistoryTableName));

            SamplePluginDbContext dbContext = new(builder.Options);
            await using (dbContext.ConfigureAwait(false))
            {
                await dbContext.Database.MigrateAsync(cancellationToken).ConfigureAwait(false);
            }
        }
    }
}

