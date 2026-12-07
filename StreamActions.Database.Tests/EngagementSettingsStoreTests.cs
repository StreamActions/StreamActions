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
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using StreamActions.Core.Engagement;
using StreamActions.Core.Entities.Features;
using StreamActions.Core.Entities.Workspaces;
using StreamActions.Database.Services;
using Xunit;

namespace StreamActions.Database.Tests;

/// <summary>
/// Persistence and DI tests for <see cref="EngagementSettingsStore"/> and <see cref="WorkspaceEngagementSettings"/>.
/// </summary>
public sealed class EngagementSettingsStoreTests
{
    #region GetOrDefaultAsync

    [Fact]
    [Trait("Member", "GetOrDefaultAsync")]
    public async Task GetOrDefaultAsync_WhenNotPersisted_ReturnsDefaultLimitsOfFive()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using TestSqliteContextFactory factory = new();
        (_, Guid workspaceId) = await factory.SeedWorkspaceAsync(ct);
        DateTimeOffset t0 = new(2026, 7, 1, 12, 0, 0, TimeSpan.Zero);
        EngagementSettingsStore store = new(factory, new FakeTimeProvider(t0));

        _ = (await store.GetAsync(workspaceId, ct)).Should().BeNull();

        WorkspaceEngagementSettings defaults = await store.GetOrDefaultAsync(workspaceId, ct);
        _ = defaults.WorkspaceId.Should().Be(workspaceId);
        _ = defaults.MaxActiveQueues.Should().Be(5);
        _ = defaults.MaxActivePolls.Should().Be(5);
        _ = defaults.MaxActiveRaffles.Should().Be(5);
        _ = defaults.UpdatedAtUtc.Should().Be(t0);
    }

    #endregion

    #region UpsertAsync

    [Fact]
    [Trait("Member", "UpsertAsync")]
    public async Task UpsertAsync_InsertsAndUpdatesSettingsAndCascadesOnWorkspaceDelete()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using TestSqliteContextFactory factory = new();
        (_, Guid workspaceId) = await factory.SeedWorkspaceAsync(ct);
        DateTimeOffset t0 = new(2026, 7, 1, 12, 0, 0, TimeSpan.Zero);
        FakeTimeProvider fakeTime = new(t0);
        EngagementSettingsStore store = new(factory, fakeTime);

        WorkspaceEngagementSettings created = await store.UpsertAsync(
            new WorkspaceEngagementSettings
            {
                WorkspaceId = workspaceId,
                MaxActiveQueues = 3,
                MaxActivePolls = 8,
                MaxActiveRaffles = 2,
            },
            ct);

        _ = created.Id.Should().NotBe(Guid.Empty);
        _ = created.MaxActiveQueues.Should().Be(3);
        _ = created.MaxActivePolls.Should().Be(8);
        _ = created.MaxActiveRaffles.Should().Be(2);
        _ = created.UpdatedAtUtc.Should().Be(t0);

        fakeTime.Advance(TimeSpan.FromMinutes(10));
        WorkspaceEngagementSettings updated = await store.UpsertAsync(
            new WorkspaceEngagementSettings
            {
                WorkspaceId = workspaceId,
                MaxActiveQueues = 10,
                MaxActivePolls = 4,
                MaxActiveRaffles = 6,
            },
            ct);

        _ = updated.Id.Should().Be(created.Id);
        _ = updated.MaxActiveQueues.Should().Be(10);
        _ = updated.MaxActivePolls.Should().Be(4);
        _ = updated.MaxActiveRaffles.Should().Be(6);
        _ = updated.UpdatedAtUtc.Should().Be(t0.AddMinutes(10));

        WorkspaceEngagementSettings? reloaded = await store.GetAsync(workspaceId, ct);
        _ = reloaded.Should().NotBeNull();
        _ = reloaded!.MaxActiveQueues.Should().Be(10);

        await using (StreamActionsDbContext deleteContext = factory.CreateDbContext())
        {
            Workspace workspace = await deleteContext.Workspaces
                .AsTracking()
                .FirstAsync(x => x.Id == workspaceId, ct);
            _ = deleteContext.Workspaces.Remove(workspace);
            _ = await deleteContext.SaveChangesAsync(ct);
        }

        _ = (await store.GetAsync(workspaceId, ct)).Should().BeNull();
    }

    [Fact]
    [Trait("Member", "UpsertAsync")]
    public async Task UpsertAsync_WhenNegativeLimitProvided_ThrowsArgumentOutOfRangeException()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using TestSqliteContextFactory factory = new();
        (_, Guid workspaceId) = await factory.SeedWorkspaceAsync(ct);
        EngagementSettingsStore store = new(factory);

        Func<Task> act = async () => _ = await store.UpsertAsync(
            new WorkspaceEngagementSettings
            {
                WorkspaceId = workspaceId,
                MaxActiveQueues = -1,
            },
            ct).ConfigureAwait(false);

        _ = await act.Should().ThrowAsync<ArgumentOutOfRangeException>();
    }

    #endregion

    #region AddStreamActionsDatabase

    [Fact]
    [Trait("Member", "AddStreamActionsDatabase")]
    public async Task AddStreamActionsDatabase_RegistersEngagementSettingsStore()
    {
        IConfiguration configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Bootstrap:Database:Provider"] = "Sqlite",
                ["Bootstrap:Database:ConnectionString"] = "Data Source=:memory:",
            })
            .Build();

        ServiceCollection services = new();
        _ = services.AddLogging();
        _ = services.AddStreamActionsDatabase(configuration);

        ServiceProvider provider = services.BuildServiceProvider(new ServiceProviderOptions
        {
            ValidateScopes = true,
            ValidateOnBuild = false,
        });

        await using (provider.ConfigureAwait(false))
        {
            IEngagementSettingsStore store = provider.GetRequiredService<IEngagementSettingsStore>();
            _ = store.Should().BeOfType<EngagementSettingsStore>();
        }
    }

    #endregion
}
