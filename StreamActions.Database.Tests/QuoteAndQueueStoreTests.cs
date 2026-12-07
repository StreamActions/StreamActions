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
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using StreamActions.Core;
using StreamActions.Core.Engagement;
using StreamActions.Core.Entities.Features;
using StreamActions.Core.Queues;
using StreamActions.Core.Quotes;
using StreamActions.Database.Services;
using Xunit;

namespace StreamActions.Database.Tests;

/// <summary>
/// SQLite in-memory persistence tests for <see cref="QuoteStore"/>, <see cref="ViewerQueueStore"/>,
/// and <see cref="EngagementSettingsStore"/>.
/// </summary>
public sealed class QuoteAndQueueStoreTests
{
    #region QuoteStore

    /// <summary>
    /// Verifies that deleting quotes never renumbers subsequent quotes, never reuses deleted IDs,
    /// and orders all queries by integer <see cref="WorkspaceQuote.QuoteNumber"/> rather than string order.
    /// </summary>
    [Fact]
    [Trait("Member", "QuoteStore")]
    public async Task QuoteStore_AddDeleteSearchAndList_PreservesMonotonicIntegerOrderAndNeverReusesDeletedIds()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using TestSqliteContextFactory factory = new();
        (_, Guid workspaceId) = await factory.SeedWorkspaceAsync(ct);

        QuoteStore quoteStore = new(factory);
        EngagementSettingsStore settingsStore = new(factory);
        DateTimeOffset t0 = new(2026, 12, 1, 12, 0, 0, TimeSpan.Zero);

        List<WorkspaceQuote> added = [];
        for (int i = 1; i <= 11; i++)
        {
            added.Add(await quoteStore.AddQuoteAsync(
                workspaceId,
                $"Match quote number {i}",
                "Streamer",
                i % 2 == 0 ? "Elden Ring" : "Minecraft",
                t0.AddMinutes(i),
                ct));
        }

        _ = added.Select(static q => q.QuoteNumber).Should().Equal(1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11);

        // Delete #2 and #10 -> remaining IDs stay untouched and NextQuoteNumber remains 12.
        _ = (await quoteStore.DeleteQuoteAsync(workspaceId, 2, ct)).Should().BeTrue();
        _ = (await quoteStore.DeleteQuoteAsync(workspaceId, 10, ct)).Should().BeTrue();
        _ = (await quoteStore.DeleteQuoteAsync(workspaceId, 999, ct)).Should().BeFalse();

        WorkspaceQuote twelfth = await quoteStore.AddQuoteAsync(
            workspaceId,
            "Match quote after deletes",
            "Moderator",
            "Halo",
            t0.AddMinutes(20),
            ct);
        _ = twelfth.QuoteNumber.Should().Be(12);

        WorkspaceEngagementSettings settings = await settingsStore.GetOrDefaultAsync(workspaceId, ct);
        _ = settings.NextQuoteNumber.Should().Be(13);

        // ListAsync and SearchAsync must sort numerically (1, 3, 4, ..., 9, 11, 12), never lexicographically ("1", "11", "12", "3").
        IReadOnlyList<WorkspaceQuote> listed = await quoteStore.ListAsync(workspaceId, ct);
        _ = listed.Select(static q => q.QuoteNumber).Should().Equal(1, 3, 4, 5, 6, 7, 8, 9, 11, 12);

        IReadOnlyList<WorkspaceQuote> searched = await quoteStore.SearchAsync(workspaceId, "match quote", ct);
        _ = searched.Select(static q => q.QuoteNumber).Should().Equal(1, 3, 4, 5, 6, 7, 8, 9, 11, 12);

        WorkspaceQuote? edited = await quoteStore.EditQuoteAsync(workspaceId, 11, "Edited eleventh quote", ct);
        _ = edited.Should().NotBeNull();
        _ = edited.Text.Should().Be("Edited eleventh quote");
        _ = (await quoteStore.GetByNumberAsync(workspaceId, 2, ct)).Should().BeNull();
    }

    #endregion

    #region ViewerQueueStore

    /// <summary>
    /// Verifies that <see cref="ViewerQueueStore"/> enforces at most one active primary queue per workspace,
    /// returns entries in FIFO position order, tracks active waiting entries for <see cref="IActiveEngagementContributor"/>,
    /// and returns due auto-close timers cleanly on SQLite.
    /// </summary>
    [Fact]
    [Trait("Member", "ViewerQueueStore")]
    public async Task ViewerQueueStore_PrimaryEntriesAndDueTimers_PersistAndQueryAccurately()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using TestSqliteContextFactory factory = new();
        (_, Guid workspaceId) = await factory.SeedWorkspaceAsync(ct);

        ViewerQueueStore store = new(factory);
        DateTimeOffset t0 = new(2026, 12, 1, 15, 0, 0, TimeSpan.Zero);

        Guid queueAId = Guid.CreateVersion7();
        Guid queueBId = Guid.CreateVersion7();

        _ = await store.UpsertQueueAsync(new WorkspaceViewerQueue
        {
            Id = queueAId,
            WorkspaceId = workspaceId,
            Title = "Queue A",
            Slug = "queue-a",
            IsPrimary = true,
            Status = EngagementInstanceStatus.Open,
            ClosesAtUtc = t0.AddMinutes(5),
            WarningBeforeCloseSeconds = 60,
            CreatedAtUtc = t0,
            UpdatedAtUtc = t0,
        }, ct);

        _ = await store.UpsertQueueAsync(new WorkspaceViewerQueue
        {
            Id = queueBId,
            WorkspaceId = workspaceId,
            Title = "Queue B",
            Slug = "queue-b",
            IsPrimary = true,
            Status = EngagementInstanceStatus.Open,
            AutoActivateOnCategoryMatch = true,
            CreatedAtUtc = t0,
            UpdatedAtUtc = t0,
        }, ct);

        // Only Queue B should remain primary active.
        WorkspaceViewerQueue? primary = await store.GetPrimaryActiveAsync(workspaceId, includeEntries: false, ct);
        _ = primary.Should().NotBeNull();
        _ = primary!.Id.Should().Be(queueBId);

        WorkspaceViewerQueue? reloadedA = await store.GetByIdAsync(workspaceId, queueAId, includeEntries: false, ct);
        _ = reloadedA!.IsPrimary.Should().BeFalse();

        // Add entries out of position order and verify GetByIdAsync returns FIFO order.
        Guid viewerProfileId = Guid.CreateVersion7();
        _ = await store.AddEntryAsync(new WorkspaceViewerQueueEntry
        {
            Id = Guid.CreateVersion7(),
            WorkspaceId = workspaceId,
            QueueId = queueAId,
            PlatformId = "twitch",
            PlatformUserId = "u2",
            DisplayName = "Second",
            Position = 2,
            Status = ViewerQueueEntryStatus.Waiting,
            JoinedAtUtc = t0.AddSeconds(20),
            UpdatedAtUtc = t0.AddSeconds(20),
        }, ct);

        _ = await store.AddEntryAsync(new WorkspaceViewerQueueEntry
        {
            Id = Guid.CreateVersion7(),
            WorkspaceId = workspaceId,
            QueueId = queueAId,
            ViewerProfileId = viewerProfileId,
            PlatformId = "twitch",
            PlatformUserId = "u1",
            DisplayName = "First",
            Position = 1,
            Status = ViewerQueueEntryStatus.Waiting,
            JoinedAtUtc = t0.AddSeconds(10),
            UpdatedAtUtc = t0.AddSeconds(10),
        }, ct);

        WorkspaceViewerQueue? withEntries = await store.GetByIdAsync(workspaceId, queueAId, includeEntries: true, ct);
        _ = withEntries!.Entries.Select(static e => e.DisplayName).Should().Equal("First", "Second");

        // HasActiveWaitingEntryAsync matches canonical ViewerProfileId and platform identity.
        _ = (await store.HasActiveWaitingEntryAsync(workspaceId, viewerProfileId, null, null, ct)).Should().BeTrue();
        _ = (await store.HasActiveWaitingEntryAsync(workspaceId, Guid.Empty, "twitch", "u2", ct)).Should().BeTrue();
        _ = (await store.HasActiveWaitingEntryAsync(workspaceId, Guid.NewGuid(), "twitch", "unknown", ct)).Should().BeFalse();

        // Due timer query detects warning window and expiration on SQLite without translation errors.
        IReadOnlyList<WorkspaceViewerQueue> earlyTimers = await store.GetOpenQueuesWithDueTimersAsync(t0.AddMinutes(1), ct);
        _ = earlyTimers.Should().BeEmpty();

        IReadOnlyList<WorkspaceViewerQueue> warningTimers = await store.GetOpenQueuesWithDueTimersAsync(t0.AddMinutes(4).AddSeconds(30), ct);
        _ = warningTimers.Should().ContainSingle(q => q.Id == queueAId);

        IReadOnlyList<WorkspaceViewerQueue> expiredTimers = await store.GetOpenQueuesWithDueTimersAsync(t0.AddMinutes(5), ct);
        _ = expiredTimers.Should().ContainSingle(q => q.Id == queueAId);
    }

    #endregion

    #region AddStreamActionsDatabase

    /// <summary>
    /// Verifies that <see cref="ServiceCollectionExtensions.AddStreamActionsDatabase"/> registers
    /// <see cref="IQuoteStore"/> and <see cref="IViewerQueueStore"/> as singletons.
    /// </summary>
    [Fact]
    [Trait("Member", "AddStreamActionsDatabase")]
    public void AddStreamActionsDatabase_RegistersQuoteAndQueueStoresAsSingletons()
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
        IQuoteStore quoteStore = provider.GetRequiredService<IQuoteStore>();
        IViewerQueueStore queueStore = provider.GetRequiredService<IViewerQueueStore>();

        _ = quoteStore.Should().BeOfType<QuoteStore>();
        _ = queueStore.Should().BeOfType<ViewerQueueStore>();
        _ = provider.GetRequiredService<IQuoteStore>().Should().BeSameAs(quoteStore);
        _ = provider.GetRequiredService<IViewerQueueStore>().Should().BeSameAs(queueStore);
    }

    #endregion
}
