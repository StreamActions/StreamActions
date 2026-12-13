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
using StreamActions.Core.Entities.Features;
using StreamActions.Core.SongRequests;
using StreamActions.Database.Services;
using Xunit;

namespace StreamActions.Database.Tests;

/// <summary>
/// SQLite in-memory persistence tests for <see cref="SongRequestStore"/> and DI registration in <see cref="ServiceCollectionExtensions"/>.
/// </summary>
public sealed class SongRequestStoreTests
{
    #region SongRequestStore

    /// <summary>
    /// Verifies that <see cref="SongRequestStore"/> persists settings, queue items ordered by priority and FIFO position,
    /// backup playlist tracks with unique <c>(WorkspaceId, VideoId)</c> constraint, and blocklist entries with unique
    /// <c>(WorkspaceId, EntryType, TargetId)</c> constraint on SQLite.
    /// </summary>
    [Fact]
    [Trait("Member", "SongRequestStore")]
    public async Task SongRequestStore_SettingsQueueBackupAndBlocklist_PersistAndEnforceConstraintsOnSqlite()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using TestSqliteContextFactory factory = new();
        (_, Guid workspaceId) = await factory.SeedWorkspaceAsync(ct);

        FakeTimeProvider fakeTime = new(new DateTimeOffset(2026, 12, 5, 14, 0, 0, TimeSpan.Zero));
        SongRequestStore store = new(factory, fakeTime);

        WorkspaceSongRequestSettings defaults = await store.GetSettingsOrDefaultAsync(workspaceId, ct);
        _ = defaults.IsEnabled.Should().BeTrue();
        _ = defaults.MaxDurationSeconds.Should().Be(480);
        _ = defaults.VoteSkipThreshold.Should().Be(3);

        defaults.MaxDurationSeconds = 300;
        defaults.RequestCostPoints = 50;
        WorkspaceSongRequestSettings savedSettings = await store.UpsertSettingsAsync(defaults, ct);
        _ = savedSettings.MaxDurationSeconds.Should().Be(300);
        _ = savedSettings.RequestCostPoints.Should().Be(50);

        Guid profileId = Guid.CreateVersion7();
        WorkspaceSongQueueItem normalItem = await store.AddQueueItemAsync(new WorkspaceSongQueueItem
        {
            Id = Guid.CreateVersion7(),
            WorkspaceId = workspaceId,
            VideoId = "dQw4w9WgXcQ",
            Title = "Standard Song",
            ChannelId = "ch1",
            ChannelTitle = "Channel 1",
            DurationSeconds = 213,
            RequesterViewerProfileId = profileId,
            RequesterPlatformId = "twitch",
            RequesterPlatformUserId = "u1",
            RequesterDisplayName = "Viewer1",
            PriorityTier = 0,
            Position = await store.GetNextQueuePositionAsync(workspaceId, ct),
            Status = SongQueueItemStatus.Queued,
            RequestedAtUtc = fakeTime.GetUtcNow(),
        }, ct);

        WorkspaceSongQueueItem vipItem = await store.AddQueueItemAsync(new WorkspaceSongQueueItem
        {
            Id = Guid.CreateVersion7(),
            WorkspaceId = workspaceId,
            VideoId = "9bZkp7q19f0",
            Title = "VIP Song",
            ChannelId = "ch2",
            ChannelTitle = "Channel 2",
            DurationSeconds = 252,
            RequesterViewerProfileId = Guid.CreateVersion7(),
            RequesterPlatformId = "twitch",
            RequesterPlatformUserId = "vip1",
            RequesterDisplayName = "VipUser",
            PriorityTier = 2,
            Position = await store.GetNextQueuePositionAsync(workspaceId, ct),
            Status = SongQueueItemStatus.Queued,
            RequestedAtUtc = fakeTime.GetUtcNow().AddSeconds(10),
        }, ct);

        IReadOnlyList<WorkspaceSongQueueItem> ordered = await store.ListQueuedItemsAsync(workspaceId, ct);
        _ = ordered.Should().HaveCount(2);
        _ = ordered[0].Id.Should().Be(vipItem.Id);
        _ = ordered[1].Id.Should().Be(normalItem.Id);

        _ = (await store.CountQueuedByViewerAsync(workspaceId, profileId, "youtube", "yt-linked", ct)).Should().Be(1);
        WorkspaceSongQueueItem? last = await store.GetLastQueuedByViewerAsync(workspaceId, profileId, "youtube", "yt-linked", ct);
        _ = last!.Id.Should().Be(normalItem.Id);

        vipItem.Status = SongQueueItemStatus.Playing;
        vipItem.StartedAtUtc = fakeTime.GetUtcNow().AddSeconds(20);
        _ = await store.UpdateQueueItemAsync(vipItem, ct);

        WorkspaceSongQueueItem? playing = await store.GetCurrentPlayingAsync(workspaceId, ct);
        _ = playing!.Id.Should().Be(vipItem.Id);

        // Backup playlist items and unique (WorkspaceId, VideoId) enforcement at DB level.
        WorkspaceSongBackupItem backup = await store.UpsertBackupItemAsync(new WorkspaceSongBackupItem
        {
            Id = Guid.CreateVersion7(),
            WorkspaceId = workspaceId,
            VideoId = "3JZ_D3ELwOQ",
            Title = "Backup Track",
            ChannelId = "ch3",
            ChannelTitle = "Channel 3",
            DurationSeconds = 180,
            SortOrder = 1,
            AddedAtUtc = fakeTime.GetUtcNow(),
        }, ct);
        _ = (await store.ListBackupItemsAsync(workspaceId, ct)).Should().ContainSingle(x => x.Id == backup.Id);

        Func<Task> duplicateBackupDbAct = async () =>
        {
            StreamActionsDbContext rawDb = factory.CreateDbContext();
            await using (rawDb.ConfigureAwait(false))
            {
                _ = rawDb.WorkspaceSongBackupItems.Add(new WorkspaceSongBackupItem
                {
                    Id = Guid.CreateVersion7(),
                    WorkspaceId = workspaceId,
                    VideoId = "3JZ_D3ELwOQ",
                    Title = "Duplicate",
                    ChannelId = "ch3",
                    ChannelTitle = "Channel 3",
                    DurationSeconds = 100,
                    SortOrder = 2,
                    AddedAtUtc = fakeTime.GetUtcNow(),
                });
                _ = await rawDb.SaveChangesAsync(ct).ConfigureAwait(false);
            }
        };
        _ = await duplicateBackupDbAct.Should().ThrowAsync<DbUpdateException>();

        // Blocklist entries and unique (WorkspaceId, EntryType, TargetId) enforcement at DB level.
        WorkspaceSongBlocklistEntry blockedVideo = await store.UpsertBlocklistEntryAsync(new WorkspaceSongBlocklistEntry
        {
            Id = Guid.CreateVersion7(),
            WorkspaceId = workspaceId,
            EntryType = SongBlocklistEntryType.VideoId,
            TargetId = "badVideo123",
            Reason = "DMCA",
            CreatedAtUtc = fakeTime.GetUtcNow(),
        }, ct);
        _ = (await store.GetMatchingBlockTypeAsync(workspaceId, "badVideo123", null, ct)).Should().Be(SongBlocklistEntryType.VideoId);

        Func<Task> duplicateBlockDbAct = async () =>
        {
            StreamActionsDbContext rawDb = factory.CreateDbContext();
            await using (rawDb.ConfigureAwait(false))
            {
                _ = rawDb.WorkspaceSongBlocklistEntries.Add(new WorkspaceSongBlocklistEntry
                {
                    Id = Guid.CreateVersion7(),
                    WorkspaceId = workspaceId,
                    EntryType = SongBlocklistEntryType.VideoId,
                    TargetId = "badVideo123",
                    CreatedAtUtc = fakeTime.GetUtcNow(),
                });
                _ = await rawDb.SaveChangesAsync(ct).ConfigureAwait(false);
            }
        };
        _ = await duplicateBlockDbAct.Should().ThrowAsync<DbUpdateException>();

        _ = (await store.RemoveBackupItemAsync(workspaceId, backup.Id, ct)).Should().BeTrue();
        _ = (await store.RemoveBlocklistEntryAsync(workspaceId, blockedVideo.Id, ct)).Should().BeTrue();
        _ = (await store.ListBackupItemsAsync(workspaceId, ct)).Should().BeEmpty();
        _ = (await store.ListBlocklistAsync(workspaceId, ct)).Should().BeEmpty();
    }

    /// <summary>
    /// Verifies that <see cref="SongRequestStore.GetRecentHistoryAsync"/> returns only <see cref="SongQueueItemStatus.Played"/>
    /// and <see cref="SongQueueItemStatus.Skipped"/> items for the workspace ordered newest-first and clamped to <c>1..100</c>.
    /// </summary>
    [Fact]
    [Trait("Member", "GetRecentHistoryAsync")]
    public async Task GetRecentHistoryAsync_FiltersPlayedAndSkippedOrdersNewestFirstAndClampsLimit()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using TestSqliteContextFactory factory = new();
        (_, Guid workspaceId) = await factory.SeedWorkspaceAsync(ct);
        (_, Guid otherWorkspaceId) = await factory.SeedWorkspaceAsync(ct);

        DateTimeOffset t0 = new(2026, 12, 5, 14, 0, 0, TimeSpan.Zero);
        FakeTimeProvider fakeTime = new(t0);
        SongRequestStore store = new(factory, fakeTime);

        WorkspaceSongQueueItem CreateItem(Guid wsId, string videoId, int pos, SongQueueItemStatus status, DateTimeOffset? completedAt) =>
            new()
            {
                Id = Guid.CreateVersion7(),
                WorkspaceId = wsId,
                VideoId = videoId,
                Title = $"Song {videoId}",
                ChannelId = "ch1",
                ChannelTitle = "Channel 1",
                DurationSeconds = 180,
                RequesterPlatformId = "twitch",
                RequesterPlatformUserId = "u1",
                RequesterDisplayName = "Viewer1",
                PriorityTier = 0,
                Position = pos,
                Status = status,
                RequestedAtUtc = t0.AddMinutes(pos),
                CompletedAtUtc = completedAt,
            };

        _ = await store.AddQueueItemAsync(CreateItem(workspaceId, "playedOld01", 1, SongQueueItemStatus.Played, t0.AddMinutes(5)), ct);
        _ = await store.AddQueueItemAsync(CreateItem(workspaceId, "removed0002", 2, SongQueueItemStatus.Removed, t0.AddMinutes(10)), ct);
        _ = await store.AddQueueItemAsync(CreateItem(workspaceId, "skipped0003", 3, SongQueueItemStatus.Skipped, t0.AddMinutes(15)), ct);
        _ = await store.AddQueueItemAsync(CreateItem(workspaceId, "playing0004", 4, SongQueueItemStatus.Playing, null), ct);
        _ = await store.AddQueueItemAsync(CreateItem(workspaceId, "queued00005", 5, SongQueueItemStatus.Queued, null), ct);
        _ = await store.AddQueueItemAsync(CreateItem(workspaceId, "playedNew06", 6, SongQueueItemStatus.Played, t0.AddMinutes(20)), ct);
        _ = await store.AddQueueItemAsync(CreateItem(otherWorkspaceId, "otherWs0007", 1, SongQueueItemStatus.Played, t0.AddMinutes(30)), ct);

        IReadOnlyList<WorkspaceSongQueueItem> history = await store.GetRecentHistoryAsync(workspaceId, 25, ct);
        _ = history.Select(static x => x.VideoId).Should().Equal("playedNew06", "skipped0003", "playedOld01");

        IReadOnlyList<WorkspaceSongQueueItem> clampedZero = await store.GetRecentHistoryAsync(workspaceId, 0, ct);
        _ = clampedZero.Select(static x => x.VideoId).Should().Equal("playedNew06");

        IReadOnlyList<WorkspaceSongQueueItem> limited = await store.GetRecentHistoryAsync(workspaceId, 2, ct);
        _ = limited.Select(static x => x.VideoId).Should().Equal("playedNew06", "skipped0003");
    }

    #endregion

    #region AddStreamActionsDatabase

    /// <summary>
    /// Verifies that <see cref="ServiceCollectionExtensions.AddStreamActionsDatabase"/> registers
    /// <see cref="ISongRequestStore"/> as a singleton backed by <see cref="SongRequestStore"/>.
    /// </summary>
    [Fact]
    [Trait("Member", "AddStreamActionsDatabase")]
    public void AddStreamActionsDatabase_RegistersSongRequestStoreAsSingleton()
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
        ISongRequestStore store = provider.GetRequiredService<ISongRequestStore>();

        _ = store.Should().BeOfType<SongRequestStore>();
        _ = provider.GetRequiredService<ISongRequestStore>().Should().BeSameAs(store);
    }

    #endregion
}
