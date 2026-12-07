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
using StreamActions.Core;
using StreamActions.Core.Engagement;
using StreamActions.Core.Entities.Features;
using StreamActions.Core.Raffles;
using StreamActions.Database.Services;
using Xunit;

namespace StreamActions.Database.Tests;

/// <summary>
/// SQLite in-memory persistence tests for <see cref="RaffleStore"/> and DI registration in <see cref="ServiceCollectionExtensions"/>.
/// </summary>
public sealed class RaffleStoreTests
{
    #region RaffleStore

    /// <summary>
    /// Verifies that <see cref="RaffleStore"/> persists raffles, entries, and winners, enforces unique indexes,
    /// maintains at most one active primary raffle, executes SQLite-safe <see cref="DateTimeOffset"/> queries
    /// for due timers and active winner watches, atomically records first-message winner claims, and cascade-deletes.
    /// </summary>
    [Fact]
    [Trait("Member", "RaffleStore")]
    public async Task RaffleStore_PersistencePrimaryConstraintsTimersWatchesAndCascadeDelete_WorkOnSqlite()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using TestSqliteContextFactory factory = new();
        (_, Guid workspaceId) = await factory.SeedWorkspaceAsync(ct);

        RaffleStore store = new(factory);
        DateTimeOffset t0 = new(2026, 12, 6, 12, 0, 0, TimeSpan.Zero);

        Guid raffleAId = Guid.CreateVersion7();
        WorkspaceRaffle raffleA = new()
        {
            Id = raffleAId,
            WorkspaceId = workspaceId,
            Title = "Raffle A",
            Slug = "raffle-a",
            IsPrimary = true,
            Status = EngagementInstanceStatus.Open,
            Keyword = "win",
            EntryCostPoints = 25,
            MaxEntriesPerViewer = 3,
            MaxTotalTicketsPerViewer = 10,
            WeightStackingMode = RaffleWeightStackingMode.Additive,
            WeightRulesJson = "[]",
            ClosesAtUtc = t0.AddMinutes(5),
            WarningBeforeCloseSeconds = 60,
            CreatedAtUtc = t0,
            UpdatedAtUtc = t0,
        };

        _ = await store.UpsertRaffleAsync(raffleA, ct);

        // Duplicate slug within workspace violates unique index (WorkspaceId, Slug).
        Func<Task> dupSlugAct = async () => _ = await store.UpsertRaffleAsync(new WorkspaceRaffle
        {
            Id = Guid.CreateVersion7(),
            WorkspaceId = workspaceId,
            Title = "Duplicate Slug",
            Slug = "raffle-a",
            Status = EngagementInstanceStatus.Draft,
            CreatedAtUtc = t0,
            UpdatedAtUtc = t0,
        }, ct).ConfigureAwait(false);
        _ = await dupSlugAct.Should().ThrowAsync<DbUpdateException>();

        // Second active primary raffle demotes Raffle A atomically.
        Guid raffleBId = Guid.CreateVersion7();
        _ = await store.UpsertRaffleAsync(new WorkspaceRaffle
        {
            Id = raffleBId,
            WorkspaceId = workspaceId,
            Title = "Raffle B",
            Slug = "raffle-b",
            IsPrimary = true,
            Status = EngagementInstanceStatus.Open,
            CreatedAtUtc = t0.AddSeconds(10),
            UpdatedAtUtc = t0.AddSeconds(10),
        }, ct);

        WorkspaceRaffle? primary = await store.GetPrimaryActiveAsync(workspaceId, includeDetails: false, ct);
        _ = primary.Should().NotBeNull();
        _ = primary!.Id.Should().Be(raffleBId);

        WorkspaceRaffle? reloadedA = await store.GetByIdAsync(workspaceId, raffleAId, includeDetails: true, ct);
        _ = reloadedA!.IsPrimary.Should().BeFalse();

        // Entry upsert and unique index (RaffleId, ViewerProfileId).
        Guid viewerProfileId = Guid.CreateVersion7();
        WorkspaceRaffleEntry entry = await store.UpsertEntryAsync(new WorkspaceRaffleEntry
        {
            Id = Guid.CreateVersion7(),
            WorkspaceId = workspaceId,
            RaffleId = raffleAId,
            ViewerProfileId = viewerProfileId,
            PlatformId = "twitch",
            PlatformUserId = "u1",
            DisplayName = "WinnerViewer",
            PurchasedEntries = 2,
            BonusEntries = 3,
            EffectiveTickets = 5,
            PointsPaid = 50,
            EnteredAtUtc = t0.AddSeconds(20),
            UpdatedAtUtc = t0.AddSeconds(20),
        }, ct);

        Func<Task> dupEntryAct = async () =>
        {
            using StreamActionsDbContext rawDb = factory.CreateDbContext();
            _ = rawDb.WorkspaceRaffleEntries.Add(new WorkspaceRaffleEntry
            {
                Id = Guid.CreateVersion7(),
                WorkspaceId = workspaceId,
                RaffleId = raffleAId,
                ViewerProfileId = viewerProfileId,
                PlatformId = "discord",
                PlatformUserId = "d1",
                DisplayName = "WinnerViewer",
                PurchasedEntries = 1,
                EffectiveTickets = 1,
                EnteredAtUtc = t0,
                UpdatedAtUtc = t0,
            });
            _ = await rawDb.SaveChangesAsync(ct).ConfigureAwait(false);
        };
        _ = await dupEntryAct.Should().ThrowAsync<DbUpdateException>();

        _ = (await store.HasActiveEntryAsync(workspaceId, viewerProfileId, cancellationToken: ct)).Should().BeTrue();

        // AddWinnerAsync atomically marks entry removed from pool and persists winner with ClaimDeadlineUtc.
        WorkspaceRaffleWinner winner = await store.AddWinnerAsync(
            new WorkspaceRaffleWinner
            {
                Id = Guid.CreateVersion7(),
                WorkspaceId = workspaceId,
                RaffleId = raffleAId,
                ViewerProfileId = viewerProfileId,
                PlatformId = "twitch",
                PlatformUserId = "u1",
                DisplayName = "WinnerViewer",
                DrawSequence = 1,
                IsReroll = false,
                ClaimDeadlineUtc = t0.AddMinutes(2),
                DrawnAtUtc = t0.AddMinutes(1),
            },
            removeEntryIdFromPool: entry.Id,
            updatedAtUtc: t0.AddMinutes(1),
            ct);

        WorkspaceRaffle? afterDraw = await store.GetByIdAsync(workspaceId, raffleAId, includeDetails: true, ct);
        _ = afterDraw!.Entries.Should().ContainSingle(static e => e.IsRemovedFromPool);
        _ = afterDraw.Winners.Should().ContainSingle(w => w.Id == winner.Id);

        // SQLite DateTimeOffset in-memory filtering for active winner watches and claim recording.
        IReadOnlyList<WorkspaceRaffleWinner> activeWatches = await store.GetActiveWinnerWatchesAsync(workspaceId, viewerProfileId, t0.AddSeconds(90), ct);
        _ = activeWatches.Should().ContainSingle(w => w.Id == winner.Id);

        IReadOnlyList<WorkspaceRaffleWinner> expiredWatches = await store.GetActiveWinnerWatchesAsync(workspaceId, viewerProfileId, t0.AddMinutes(2), ct);
        _ = expiredWatches.Should().BeEmpty();

        (bool firstClaimUpdated, WorkspaceRaffleWinner? claimed) = await store.RecordWinnerClaimAsync(
            workspaceId,
            winner.Id,
            t0.AddSeconds(95),
            "discord",
            "I am here!",
            ct);
        _ = firstClaimUpdated.Should().BeTrue();
        _ = claimed!.ClaimedPlatformId.Should().Be("discord");
        _ = claimed.ClaimedMessage.Should().Be("I am here!");

        (bool secondClaimUpdated, _) = await store.RecordWinnerClaimAsync(
            workspaceId,
            winner.Id,
            t0.AddSeconds(100),
            "twitch",
            "Second message",
            ct);
        _ = secondClaimUpdated.Should().BeFalse();

        // SQLite DateTimeOffset due timers query.
        IReadOnlyList<WorkspaceRaffle> dueForWarning = await store.GetOpenRafflesWithDueTimersAsync(t0.AddMinutes(4).AddSeconds(30), ct);
        _ = dueForWarning.Should().ContainSingle(r => r.Id == raffleAId);

        IReadOnlyList<WorkspaceRaffle> dueForClose = await store.GetOpenRafflesWithDueTimersAsync(t0.AddMinutes(5), ct);
        _ = dueForClose.Should().ContainSingle(r => r.Id == raffleAId);

        // Delete cascade removes raffle, entries, and winners.
        _ = (await store.DeleteRaffleAsync(workspaceId, raffleAId, ct)).Should().BeTrue();
        _ = (await store.GetByIdAsync(workspaceId, raffleAId, cancellationToken: ct)).Should().BeNull();
        _ = (await store.HasActiveEntryAsync(workspaceId, viewerProfileId, cancellationToken: ct)).Should().BeFalse();
    }

    #endregion

    #region AddStreamActionsDatabase

    /// <summary>
    /// Verifies that <see cref="ServiceCollectionExtensions.AddStreamActionsDatabase"/> and
    /// <see cref="Core.ServiceCollectionExtensions.AddStreamActionsCore"/> wire <see cref="IRaffleStore"/>
    /// and <see cref="IRaffleService"/> without DI issues.
    /// </summary>
    [Fact]
    [Trait("Member", "AddStreamActionsDatabase")]
    public void AddStreamActionsDatabase_WiresRaffleStoreAndRaffleService()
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
        _ = services.AddStreamActionsCore(configuration);
        _ = services.AddStreamActionsDatabase(configuration);

        using ServiceProvider provider = services.BuildServiceProvider();
        IRaffleStore store = provider.GetRequiredService<IRaffleStore>();
        IRaffleService service = provider.GetRequiredService<IRaffleService>();

        _ = store.Should().BeOfType<RaffleStore>();
        _ = service.Should().BeOfType<RaffleService>();
    }

    #endregion
}

