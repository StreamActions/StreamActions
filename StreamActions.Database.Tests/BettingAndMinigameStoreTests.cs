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
using StreamActions.Core;
using StreamActions.Core.Betting;
using StreamActions.Core.Entities.Features;
using StreamActions.Core.Minigames;
using StreamActions.Database.Services;
using Xunit;

namespace StreamActions.Database.Tests;

/// <summary>
/// SQLite in-memory persistence tests for <see cref="BettingStore"/>, <see cref="MinigameSettingsStore"/>,
/// and DI registration in <see cref="ServiceCollectionExtensions"/>.
/// </summary>
public sealed class BettingAndMinigameStoreTests
{
    #region BettingStore

    /// <summary>
    /// Verifies that <see cref="BettingStore"/> persists betting pools, options, and wagers,
    /// enforces unique slug and single-wager-per-viewer constraints, evaluates due lock timers on SQLite,
    /// updates wager payouts/refunds, and deletes pools cleanly with <c>NoAction</c> option FK.
    /// </summary>
    [Fact]
    [Trait("Member", "BettingStore")]
    public async Task BettingStore_CrudUniqueConstraintsDueLocksAndDelete_WorkOnSqlite()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using TestSqliteContextFactory factory = new();
        (_, Guid workspaceId) = await factory.SeedWorkspaceAsync(ct);

        BettingStore store = new(factory);
        DateTimeOffset t0 = new(2026, 12, 6, 12, 0, 0, TimeSpan.Zero);

        Guid poolId = Guid.CreateVersion7();
        Guid opt1Id = Guid.CreateVersion7();
        Guid opt2Id = Guid.CreateVersion7();

        WorkspaceBettingPool pool = new()
        {
            Id = poolId,
            WorkspaceId = workspaceId,
            Title = "Boss Clear?",
            Slug = "boss-clear",
            Status = BettingPoolStatus.Open,
            PayoutMode = BettingPayoutMode.Parimutuel,
            MinBetPoints = 10,
            MaxBetPoints = 500,
            LockDurationSeconds = 120,
            LocksAtUtc = t0.AddMinutes(2),
            CreatedAtUtc = t0,
            UpdatedAtUtc = t0,
            Options =
            {
                new WorkspaceBettingOption { Id = opt1Id, WorkspaceId = workspaceId, PoolId = poolId, OptionNumber = 1, Label = "Yes", NormalizedLabel = "yes", FixedOddsMultiplier = 2.0m },
                new WorkspaceBettingOption { Id = opt2Id, WorkspaceId = workspaceId, PoolId = poolId, OptionNumber = 2, Label = "No", NormalizedLabel = "no", FixedOddsMultiplier = 3.0m },
            },
        };

        WorkspaceBettingPool persisted = await store.UpsertPoolAsync(pool, replaceOptions: true, ct);
        _ = persisted.Options.Should().HaveCount(2);

        // Duplicate slug in same workspace fails unique index (WorkspaceId, Slug).
        Func<Task> dupSlug = async () => _ = await store.UpsertPoolAsync(new WorkspaceBettingPool
        {
            Id = Guid.CreateVersion7(),
            WorkspaceId = workspaceId,
            Title = "Duplicate",
            Slug = "boss-clear",
            Status = BettingPoolStatus.Open,
            CreatedAtUtc = t0,
            UpdatedAtUtc = t0,
        }, replaceOptions: true, ct).ConfigureAwait(false);
        _ = await dupSlug.Should().ThrowAsync<DbUpdateException>();

        // Single wager per canonical ViewerProfileId enforced by unique index (PoolId, ViewerProfileId).
        Guid viewerId = Guid.CreateVersion7();
        WorkspaceBettingWager wager = await store.AddWagerAsync(new WorkspaceBettingWager
        {
            Id = Guid.CreateVersion7(),
            WorkspaceId = workspaceId,
            PoolId = poolId,
            OptionId = opt1Id,
            ViewerProfileId = viewerId,
            PlatformId = " TWITCH ",
            PlatformUserId = " U1 ",
            DisplayName = "Bettor1",
            AmountPoints = 100,
            PlacedAtUtc = t0.AddSeconds(10),
            UpdatedAtUtc = t0.AddSeconds(10),
        }, ct);

        _ = wager.PlatformId.Should().Be("twitch");
        _ = wager.PlatformUserId.Should().Be("u1");

        Func<Task> dupWager = async () => _ = await store.AddWagerAsync(new WorkspaceBettingWager
        {
            Id = Guid.CreateVersion7(),
            WorkspaceId = workspaceId,
            PoolId = poolId,
            OptionId = opt2Id,
            ViewerProfileId = viewerId,
            PlatformId = "twitch",
            PlatformUserId = "u1",
            DisplayName = "Bettor1",
            AmountPoints = 50,
            PlacedAtUtc = t0.AddSeconds(20),
            UpdatedAtUtc = t0.AddSeconds(20),
        }, ct).ConfigureAwait(false);
        _ = await dupWager.Should().ThrowAsync<DbUpdateException>();

        // Active pool and due lock queries work cleanly on SQLite.
        _ = (await store.GetActivePoolAsync(workspaceId, includeDetails: true, ct))!.Id.Should().Be(poolId);
        _ = (await store.GetBySlugAsync(workspaceId, "boss-clear", includeDetails: true, ct))!.Wagers.Should().ContainSingle();
        _ = (await store.GetOpenPoolsWithDueLocksAsync(t0.AddMinutes(1), ct)).Should().BeEmpty();
        _ = (await store.GetOpenPoolsWithDueLocksAsync(t0.AddMinutes(2), ct)).Should().ContainSingle(p => p.Id == poolId);

        // UpdateWagersAsync persists payout and refund updates.
        wager.PayoutPoints = 250;
        wager.IsRefunded = false;
        wager.UpdatedAtUtc = t0.AddMinutes(3);
        await store.UpdateWagersAsync([wager], ct);

        WorkspaceBettingPool? reloaded = await store.GetByIdAsync(workspaceId, poolId, includeDetails: true, ct);
        _ = reloaded!.Wagers.Single().PayoutPoints.Should().Be(250);

        // DeletePoolAsync deletes wagers before options/pool safely on SQLite.
        _ = (await store.DeletePoolAsync(workspaceId, poolId, ct)).Should().BeTrue();
        _ = (await store.DeletePoolAsync(workspaceId, poolId, ct)).Should().BeFalse();

        await using StreamActionsDbContext verifyDb = factory.CreateDbContext();
        _ = (await verifyDb.WorkspaceBettingPools.CountAsync(p => p.Id == poolId, ct)).Should().Be(0);
        _ = (await verifyDb.WorkspaceBettingOptions.CountAsync(o => o.PoolId == poolId, ct)).Should().Be(0);
        _ = (await verifyDb.WorkspaceBettingWagers.CountAsync(w => w.PoolId == poolId, ct)).Should().Be(0);
    }

    #endregion

    #region MinigameSettingsStore

    /// <summary>
    /// Verifies that <see cref="MinigameSettingsStore"/> returns defaults when unconfigured and persists updates cleanly.
    /// </summary>
    [Fact]
    [Trait("Member", "MinigameSettingsStore")]
    public async Task MinigameSettingsStore_GetOrDefaultAndUpsert_PersistsSettings()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using TestSqliteContextFactory factory = new();
        (_, Guid workspaceId) = await factory.SeedWorkspaceAsync(ct);

        FakeTimeProvider fakeTime = new(new DateTimeOffset(2026, 12, 6, 12, 0, 0, TimeSpan.Zero));
        MinigameSettingsStore store = new(factory, fakeTime);

        _ = (await store.GetAsync(workspaceId, ct)).Should().BeNull();
        WorkspaceMinigameSettings defaults = await store.GetOrDefaultAsync(workspaceId, ct);
        _ = defaults.IsEnabled.Should().BeTrue();
        _ = defaults.RollMaxSides.Should().Be(6);
        _ = defaults.AdventureWinChancePercent.Should().Be(55);
        _ = defaults.AdventurePayoutMultiplier.Should().Be(2.0m);

        defaults.RollMaxSides = 20;
        defaults.RollDoublesBonusPoints = 100;
        defaults.AdventureWinChancePercent = 70;
        defaults.AdventurePayoutMultiplier = 2.5m;
        _ = await store.UpsertAsync(defaults, ct);

        fakeTime.Advance(TimeSpan.FromMinutes(1));
        WorkspaceMinigameSettings? loaded = await store.GetAsync(workspaceId, ct);
        _ = loaded.Should().NotBeNull();
        _ = loaded.RollMaxSides.Should().Be(20);
        _ = loaded.RollDoublesBonusPoints.Should().Be(100);
        _ = loaded.AdventureWinChancePercent.Should().Be(70);
        _ = loaded.AdventurePayoutMultiplier.Should().Be(2.5m);
    }

    #endregion

    #region AddStreamActionsDatabase

    /// <summary>
    /// Verifies that <see cref="ServiceCollectionExtensions.AddStreamActionsDatabase"/> registers
    /// <see cref="IBettingStore"/> and <see cref="IMinigameSettingsStore"/> as singletons.
    /// </summary>
    [Fact]
    [Trait("Member", "AddStreamActionsDatabase")]
    public void AddStreamActionsDatabase_RegistersBettingAndMinigameStoresAsSingletons()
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
        _ = services.AddDataProtection();
        _ = services.AddStreamActionsCore(configuration);
        _ = services.AddStreamActionsDatabase(configuration);

        using ServiceProvider provider = services.BuildServiceProvider();
        IBettingStore bettingStore = provider.GetRequiredService<IBettingStore>();
        IMinigameSettingsStore minigameStore = provider.GetRequiredService<IMinigameSettingsStore>();

        _ = bettingStore.Should().BeOfType<BettingStore>();
        _ = minigameStore.Should().BeOfType<MinigameSettingsStore>();
        _ = provider.GetRequiredService<IBettingStore>().Should().BeSameAs(bettingStore);
        _ = provider.GetRequiredService<IMinigameSettingsStore>().Should().BeSameAs(minigameStore);
    }

    #endregion
}

