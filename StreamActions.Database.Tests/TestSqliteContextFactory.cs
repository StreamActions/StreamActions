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

using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using StreamActions.Core.Entities.Auth;
using StreamActions.Core.Entities.Workspaces;
using StreamActions.Database.Interceptors;

namespace StreamActions.Database.Tests;

/// <summary>
/// Test <see cref="IDbContextFactory{TContext}"/> backed by an isolated temporary SQLite database file with WAL mode enabled.
/// </summary>
internal sealed class TestSqliteContextFactory : IDbContextFactory<StreamActionsDbContext>, IDisposable
{

    /// <summary>
    /// Shared Entity Framework Core context options configured for per-context SQLite connections.
    /// </summary>
    private readonly DbContextOptions<StreamActionsDbContext> _options;

    /// <summary>
    /// Initializes a new instance of the <see cref="TestSqliteContextFactory"/> class and creates the database schema.
    /// </summary>
    public TestSqliteContextFactory()
    {
        this.DatabasePath = Path.Combine(Path.GetTempPath(), $"streamactions-test-{Guid.NewGuid():N}.db");
        SqliteConnectionStringBuilder connectionStringBuilder = new()
        {
            DataSource = this.DatabasePath,
            Pooling = false,
        };

        DbContextOptionsBuilder<StreamActionsDbContext> builder = new();
        _ = StreamActionsDbContext.ConfigureDefaultOptions(builder)
            .UseSqlite(connectionStringBuilder.ConnectionString)
            .AddInterceptors(new SqliteConnectionInterceptor());
        this._options = builder.Options;

        using StreamActionsDbContext dbContext = this.CreateDbContext();
        _ = dbContext.Database.EnsureCreated();
    }

    /// <summary>
    /// Gets the temporary SQLite database file path used by this factory.
    /// </summary>
    internal string DatabasePath { get; }

    /// <inheritdoc />
    public StreamActionsDbContext CreateDbContext() => new(this._options);

    /// <summary>
    /// Seeds a root panel user and workspace for integration tests.
    /// </summary>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The created user and workspace identifiers.</returns>
    public async Task<(Guid UserId, Guid WorkspaceId)> SeedWorkspaceAsync(CancellationToken cancellationToken = default)
    {
        Guid userId = Guid.CreateVersion7();
        Guid workspaceId = Guid.CreateVersion7();

        StreamActionsDbContext dbContext = this.CreateDbContext();
        await using (dbContext.ConfigureAwait(false))
        {
            _ = dbContext.PanelUsers.Add(new PanelUser
            {
                Id = userId,
                DisplayName = "Test Broadcaster",
                IsRoot = true,
                IsGlobalAdmin = true,
                CreatedAtUtc = DateTimeOffset.UtcNow,
            });

            _ = dbContext.Workspaces.Add(new Workspace
            {
                Id = workspaceId,
                OwnerUserId = userId,
                Name = "Test Workspace",
                Slug = $"test-workspace-{workspaceId:N}",
                PrimaryPlatformId = "twitch",
                CreatedAtUtc = DateTimeOffset.UtcNow,
            });

            _ = await dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }

        return (userId, workspaceId);
    }

    /// <inheritdoc />
    public void Dispose()
    {
        DeleteFileIfExists(this.DatabasePath);
        DeleteFileIfExists($"{this.DatabasePath}-wal");
        DeleteFileIfExists($"{this.DatabasePath}-shm");
    }

    /// <summary>
    /// Deletes a temporary database or WAL sidecar file if it exists.
    /// </summary>
    /// <param name="path">The file path to delete.</param>
    private static void DeleteFileIfExists(string path)
    {
        if (File.Exists(path))
        {
            File.Delete(path);
        }
    }
}
