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
using Microsoft.EntityFrameworkCore;
using StreamActions.Core.Entities.Configuration;
using StreamActions.Core.Entities.Workspaces;
using System.Data.Common;
using Xunit;

namespace StreamActions.Database.Tests;

/// <summary>
/// Regression tests for <see cref="TestSqliteContextFactory"/> connection isolation and cleanup.
/// </summary>
public sealed class TestSqliteContextFactoryTests
{
    #region CreateDbContext

    /// <summary>
    /// Verifies that concurrent queries across separate <see cref="TestSqliteContextFactory.CreateDbContext"/> instances
    /// use distinct <see cref="DbConnection"/> instances and do not fail with SQLite Error 5.
    /// </summary>
    [Fact]
    [Trait("Member", "CreateDbContext")]
    public async Task CreateDbContext_WhenQueriedConcurrently_UsesIsolatedConnectionsWithoutError5()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using TestSqliteContextFactory factory = new();
        (_, Guid workspaceId) = await factory.SeedWorkspaceAsync(ct);

        Guid settingsId = Guid.CreateVersion7();
        StreamActionsDbContext seedContext = factory.CreateDbContext();
        await using (seedContext.ConfigureAwait(false))
        {
            _ = seedContext.InstanceSettings.Add(new InstanceSettings
            {
                Id = settingsId,
                AnonymousInstallId = Guid.CreateVersion7(),
            });
            _ = await seedContext.SaveChangesAsync(ct);
        }

        StreamActionsDbContext readerContext = factory.CreateDbContext();
        await using (readerContext.ConfigureAwait(false))
        {
            await readerContext.Database.OpenConnectionAsync(ct);
            DbCommand activeCommand = readerContext.Database.GetDbConnection().CreateCommand();
            await using (activeCommand.ConfigureAwait(false))
            {
                activeCommand.CommandText = "SELECT Id FROM Workspaces;";
                DbDataReader reader = await activeCommand.ExecuteReaderAsync(ct);
                await using (reader.ConfigureAwait(false))
                {
                    _ = await reader.ReadAsync(ct);

                    StreamActionsDbContext concurrentContext = factory.CreateDbContext();
                    await using (concurrentContext.ConfigureAwait(false))
                    {
                        _ = readerContext.Database.GetDbConnection().Should().NotBeSameAs(concurrentContext.Database.GetDbConnection());

                        InstanceSettings? setting = await concurrentContext.InstanceSettings
                            .AsNoTracking()
                            .FirstOrDefaultAsync(s => s.Id == settingsId, ct);
                        _ = setting.Should().NotBeNull();
                    }
                }
            }
        }

        TaskCompletionSource startGate = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Task[] workers = [.. Enumerable.Range(0, 16).Select(async index =>
        {
            await startGate.Task.WaitAsync(ct).ConfigureAwait(false);
            for (int iteration = 0; iteration < 10; iteration++)
            {
                StreamActionsDbContext context = factory.CreateDbContext();
                await using (context.ConfigureAwait(false))
                {
                    if ((index + iteration) % 2 == 0)
                    {
                        Workspace? workspace = await context.Workspaces
                            .AsNoTracking()
                            .FirstOrDefaultAsync(w => w.Id == workspaceId, ct).ConfigureAwait(false);
                        _ = workspace.Should().NotBeNull();
                    }
                    else
                    {
                        InstanceSettings? setting = await context.InstanceSettings
                            .AsNoTracking()
                            .FirstOrDefaultAsync(s => s.Id == settingsId, ct).ConfigureAwait(false);
                        _ = setting.Should().NotBeNull();
                    }
                }
            }
        })];

        startGate.SetResult();
        await Task.WhenAll(workers);
    }

    #endregion

    #region Dispose

    /// <summary>
    /// Verifies that disposing <see cref="TestSqliteContextFactory"/> deletes the temporary database and WAL sidecar files.
    /// </summary>
    [Fact]
    [Trait("Member", "Dispose")]
    public async Task Dispose_DeletesTemporaryDatabaseAndSidecarFiles()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string databasePath;

        using (TestSqliteContextFactory factory = new())
        {
            databasePath = factory.DatabasePath;
            _ = await factory.SeedWorkspaceAsync(ct);
            _ = File.Exists(databasePath).Should().BeTrue();
        }

        _ = File.Exists(databasePath).Should().BeFalse();
        _ = File.Exists($"{databasePath}-wal").Should().BeFalse();
        _ = File.Exists($"{databasePath}-shm").Should().BeFalse();
    }

    #endregion
}
