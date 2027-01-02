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
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Caching.Hybrid;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using StreamActions.Core.Betting;
using StreamActions.Core.Configuration;
using StreamActions.Core.Entities.Auth;
using StreamActions.Core.Entities.Configuration;
using StreamActions.Core.Entities.Features;
using StreamActions.Core.Entities.Permissions;
using StreamActions.Core.Entities.Platforms;
using StreamActions.Core.Entities.Workspaces;
using StreamActions.Core.Events;
using StreamActions.Core.Loyalty;
using StreamActions.Core.Migration;
using StreamActions.Core.Overlays;
using StreamActions.Core.Permissions;
using StreamActions.Core.Scripting;
using StreamActions.Core.SongRequests;
using StreamActions.Core.Timers;
using StreamActions.Core.Workspaces;
using StreamActions.Database.Configurations;
using StreamActions.Database.Interceptors;
using StreamActions.Database.Migration;
using StreamActions.Database.Security;
using StreamActions.Database.Services;
using System.Buffers.Binary;
using System.Data;
using System.Data.Common;
using System.Diagnostics.CodeAnalysis;
using System.IO.Compression;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using Xunit;
using XunitTestContext = Xunit.TestContext;

namespace StreamActions.Database.Tests.Services;

/// <summary>
/// Deterministic offline SQLite tests closing remaining line and branch coverage gaps across
/// database stores, migration readers, dependency registration, and JSON value converters.
/// </summary>
public sealed class DatabaseCoverageGroup2Tests
{
    #region SongRequestStore

    /// <summary>
    /// Verifies settings upsert/update, queue item lookup/counting, viewer queries, backup items, and blocklist branches in <see cref="SongRequestStore"/>.
    /// </summary>
    [Fact]
    [Trait("Member", "SongRequestStore")]
    public async Task SongRequestStore_WhenExercisingCrudAndEdgeBranches_HandlesAllPaths()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        using TestSqliteContextFactory factory = new();
        (_, Guid workspaceId) = await factory.SeedWorkspaceAsync(ct);

        SongRequestStore defaultClockStore = new(factory);
        _ = (await defaultClockStore.GetSettingsAsync(workspaceId, ct)).Should().BeNull();
        _ = (await defaultClockStore.GetCurrentPlayingAsync(workspaceId, ct)).Should().BeNull();
        _ = (await defaultClockStore.GetQueueItemByIdAsync(workspaceId, Guid.CreateVersion7(), ct)).Should().BeNull();
        _ = (await defaultClockStore.CountQueuedAsync(workspaceId, ct)).Should().Be(0);
        _ = (await defaultClockStore.GetLastQueuedByViewerAsync(workspaceId, null, "twitch", "u1", ct)).Should().BeNull();

        WorkspaceSongRequestSettings createdSettings = await defaultClockStore.UpsertSettingsAsync(
            new WorkspaceSongRequestSettings
            {
                Id = Guid.Empty,
                WorkspaceId = workspaceId,
                IsEnabled = true,
                MaxDurationSeconds = 300,
                MaxQueueSize = 20,
                UpdatedAtUtc = default,
            },
            ct);
        _ = createdSettings.Id.Should().NotBeEmpty();

        WorkspaceSongRequestSettings? reloadedSettings = await defaultClockStore.GetSettingsAsync(workspaceId, ct);
        _ = reloadedSettings.Should().NotBeNull();

        DateTimeOffset explicitUpdatedAt = new(2026, 8, 1, 10, 0, 0, TimeSpan.Zero);
        WorkspaceSongRequestSettings updatedSettings = await defaultClockStore.UpsertSettingsAsync(
            new WorkspaceSongRequestSettings
            {
                Id = createdSettings.Id,
                WorkspaceId = workspaceId,
                IsEnabled = false,
                MaxDurationSeconds = 420,
                MinViewCount = 500,
                MinLikeToViewRatio = 0.05,
                RequireEmbeddable = false,
                BlockLiveStreams = false,
                BlockAgeRestricted = true,
                MaxQueueSize = 50,
                MaxRequestsPerViewer = 4,
                RequestCostPoints = 100,
                RefundOnWrongSong = false,
                AllowPriorityPromotionForSubscribers = true,
                AllowPriorityPromotionForVips = true,
                VoteSkipThreshold = 5,
                BackupPlaylistEnabled = true,
                BackupPlaylistShuffle = true,
                UpdatedAtUtc = explicitUpdatedAt,
            },
            ct);
        _ = updatedSettings.MaxDurationSeconds.Should().Be(420);
        _ = updatedSettings.VoteSkipThreshold.Should().Be(5);
        _ = updatedSettings.UpdatedAtUtc.Should().Be(explicitUpdatedAt);

        WorkspaceSongQueueItem queued = await defaultClockStore.AddQueueItemAsync(
            new WorkspaceSongQueueItem
            {
                Id = Guid.Empty,
                WorkspaceId = workspaceId,
                VideoId = "vid-001",
                Title = "Track One",
                ChannelId = "ch-001",
                ChannelTitle = "Channel One",
                DurationSeconds = 180,
                RequesterPlatformId = "twitch",
                RequesterPlatformUserId = "u1",
                RequesterDisplayName = "User One",
                Position = 1,
                Status = SongQueueItemStatus.Queued,
                RequestedAtUtc = explicitUpdatedAt,
            },
            ct);
        _ = queued.Id.Should().NotBeEmpty();
        _ = (await defaultClockStore.GetQueueItemByIdAsync(workspaceId, queued.Id, ct)).Should().NotBeNull();
        _ = (await defaultClockStore.CountQueuedAsync(workspaceId, ct)).Should().Be(1);
        _ = (await defaultClockStore.CountQueuedByViewerAsync(workspaceId, null, "twitch", "u1", ct)).Should().Be(1);
        _ = (await defaultClockStore.GetLastQueuedByViewerAsync(workspaceId, null, "twitch", "u1", ct)).Should().NotBeNull();

        Func<Task> missingUpdate = async () => _ = await defaultClockStore.UpdateQueueItemAsync(
            new WorkspaceSongQueueItem
            {
                Id = Guid.CreateVersion7(),
                WorkspaceId = workspaceId,
                VideoId = "missing",
                Title = "Missing",
                RequesterPlatformId = "twitch",
                RequesterPlatformUserId = "u1",
            },
            ct).ConfigureAwait(false);
        _ = await missingUpdate.Should().ThrowAsync<InvalidOperationException>();

        queued.Status = SongQueueItemStatus.Playing;
        _ = await defaultClockStore.UpdateQueueItemAsync(queued, ct);
        _ = (await defaultClockStore.GetCurrentPlayingAsync(workspaceId, ct)).Should().NotBeNull();

        WorkspaceSongBackupItem backup = await defaultClockStore.UpsertBackupItemAsync(
            new WorkspaceSongBackupItem
            {
                Id = Guid.Empty,
                WorkspaceId = workspaceId,
                VideoId = "bak-001",
                Title = "Initial Backup",
                ChannelId = "ch-bak",
                ChannelTitle = "Backup Channel",
                DurationSeconds = 200,
                SortOrder = 1,
                AddedAtUtc = explicitUpdatedAt,
            },
            ct);
        WorkspaceSongBackupItem updatedBackup = await defaultClockStore.UpsertBackupItemAsync(
            new WorkspaceSongBackupItem
            {
                Id = backup.Id,
                WorkspaceId = workspaceId,
                VideoId = "bak-001",
                Title = "Updated Backup",
                ChannelId = "ch-bak-2",
                ChannelTitle = "Backup Channel 2",
                DurationSeconds = 240,
                SortOrder = 2,
                AddedAtUtc = explicitUpdatedAt,
            },
            ct);
        _ = updatedBackup.Title.Should().Be("Updated Backup");
        _ = (await defaultClockStore.RemoveBackupItemAsync(workspaceId, Guid.CreateVersion7(), ct)).Should().BeFalse();
        _ = (await defaultClockStore.RemoveBackupItemAsync(workspaceId, backup.Id, ct)).Should().BeTrue();

        WorkspaceSongBlocklistEntry videoBlock = await defaultClockStore.UpsertBlocklistEntryAsync(
            new WorkspaceSongBlocklistEntry
            {
                Id = Guid.Empty,
                WorkspaceId = workspaceId,
                EntryType = SongBlocklistEntryType.VideoId,
                TargetId = "blocked-vid",
                Reason = "Old reason",
                CreatedAtUtc = explicitUpdatedAt,
            },
            ct);
        WorkspaceSongBlocklistEntry updatedVideoBlock = await defaultClockStore.UpsertBlocklistEntryAsync(
            new WorkspaceSongBlocklistEntry
            {
                Id = videoBlock.Id,
                WorkspaceId = workspaceId,
                EntryType = SongBlocklistEntryType.VideoId,
                TargetId = "blocked-vid",
                Reason = "Updated reason",
                CreatedAtUtc = explicitUpdatedAt,
            },
            ct);
        _ = updatedVideoBlock.Reason.Should().Be("Updated reason");

        _ = await defaultClockStore.UpsertBlocklistEntryAsync(
            new WorkspaceSongBlocklistEntry
            {
                Id = Guid.CreateVersion7(),
                WorkspaceId = workspaceId,
                EntryType = SongBlocklistEntryType.ChannelId,
                TargetId = "blocked-ch",
                Reason = "Channel blocked",
                CreatedAtUtc = explicitUpdatedAt,
            },
            ct);

        _ = (await defaultClockStore.GetMatchingBlockTypeAsync(workspaceId, "blocked-vid", null, ct))
            .Should().Be(SongBlocklistEntryType.VideoId);
        _ = (await defaultClockStore.GetMatchingBlockTypeAsync(workspaceId, "safe-vid", " blocked-ch ", ct))
            .Should().Be(SongBlocklistEntryType.ChannelId);
        _ = (await defaultClockStore.GetMatchingBlockTypeAsync(workspaceId, "safe-vid", "safe-ch", ct))
            .Should().BeNull();
        _ = (await defaultClockStore.GetMatchingBlockTypeAsync(workspaceId, "safe-vid", "   ", ct))
            .Should().BeNull();
        _ = (await defaultClockStore.RemoveBlocklistEntryAsync(workspaceId, Guid.CreateVersion7(), ct)).Should().BeFalse();
        _ = (await defaultClockStore.RemoveBlocklistEntryAsync(workspaceId, videoBlock.Id, ct)).Should().BeTrue();
    }

    #endregion

    #region BettingStore

    /// <summary>
    /// Verifies pool creation, option replacement with wagers, slug lookup, list filtering, wager updates, and deletion in <see cref="BettingStore"/>.
    /// </summary>
    [Fact]
    [Trait("Member", "BettingStore")]
    public async Task BettingStore_WhenExercisingPoolLifecycleAndDetailsOptions_HandlesAllPaths()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        using TestSqliteContextFactory factory = new();
        (_, Guid workspaceId) = await factory.SeedWorkspaceAsync(ct);

        BettingStore store = new(factory);
        DateTimeOffset now = new(2026, 8, 2, 12, 0, 0, TimeSpan.Zero);

        _ = (await store.GetByIdAsync(workspaceId, Guid.CreateVersion7(), includeDetails: false, ct)).Should().BeNull();
        _ = (await store.GetBySlugAsync(workspaceId, "missing-pool", includeDetails: false, ct)).Should().BeNull();
        _ = (await store.GetActivePoolAsync(workspaceId, includeDetails: false, ct)).Should().BeNull();
        _ = (await store.DeletePoolAsync(workspaceId, Guid.CreateVersion7(), ct)).Should().BeFalse();
        await store.UpdateWagersAsync([], ct);

        WorkspaceBettingPool created = await store.UpsertPoolAsync(
            new WorkspaceBettingPool
            {
                Id = Guid.Empty,
                WorkspaceId = workspaceId,
                Title = "Match One",
                Slug = "match-one",
                Status = BettingPoolStatus.Open,
                PayoutMode = BettingPayoutMode.Parimutuel,
                MinBetPoints = 10,
                MaxBetPoints = 500,
                CreatedAtUtc = now,
                UpdatedAtUtc = now,
                Options =
                {
                    new WorkspaceBettingOption
                    {
                        Id = Guid.Empty,
                        OptionNumber = 1,
                        Label = "Alpha",
                        NormalizedLabel = "alpha",
                    },
                    new WorkspaceBettingOption
                    {
                        Id = Guid.Empty,
                        OptionNumber = 2,
                        Label = "Beta",
                        NormalizedLabel = "beta",
                    },
                },
            },
            replaceOptions: false,
            ct);

        _ = created.Id.Should().NotBeEmpty();
        _ = created.Options.Should().HaveCount(2);

        WorkspaceBettingWager wager = await store.AddWagerAsync(
            new WorkspaceBettingWager
            {
                Id = Guid.Empty,
                WorkspaceId = workspaceId,
                PoolId = created.Id,
                OptionId = created.Options.First().Id,
                PlatformId = " Twitch ",
                PlatformUserId = " U1 ",
                DisplayName = "User One",
                AmountPoints = 50,
                PlacedAtUtc = now,
                UpdatedAtUtc = now,
            },
            ct);
        _ = wager.Id.Should().NotBeEmpty();
        _ = wager.PlatformId.Should().Be("twitch");

        _ = (await store.GetByIdAsync(workspaceId, created.Id, includeDetails: false, ct))!.Options.Should().BeEmpty();
        _ = (await store.GetBySlugAsync(workspaceId, "match-one", includeDetails: false, ct))!.Options.Should().BeEmpty();
        _ = (await store.GetActivePoolAsync(workspaceId, includeDetails: false, ct)).Should().NotBeNull();
        _ = (await store.GetExistingSlugsAsync(workspaceId, ct)).Should().Contain("match-one");

        // Replace options while a wager references an existing option.
        created.Title = "Match One Updated";
        created.UpdatedAtUtc = now.AddMinutes(5);
        created.Options.Clear();
        created.Options.Add(new WorkspaceBettingOption
        {
            Id = Guid.CreateVersion7(),
            OptionNumber = 1,
            Label = "Gamma",
            NormalizedLabel = "gamma",
        });
        created.Options.Add(new WorkspaceBettingOption
        {
            Id = Guid.CreateVersion7(),
            OptionNumber = 2,
            Label = "Delta",
            NormalizedLabel = "delta",
        });
        WorkspaceBettingPool replaced = await store.UpsertPoolAsync(created, replaceOptions: true, ct);
        _ = replaced.Options.Select(static o => o.Label).Should().Equal("Gamma", "Delta");
        _ = replaced.Wagers.Should().BeEmpty();

        WorkspaceBettingPool closedPool = await store.UpsertPoolAsync(
            new WorkspaceBettingPool
            {
                Id = Guid.CreateVersion7(),
                WorkspaceId = workspaceId,
                Title = "Closed Match",
                Slug = "closed-match",
                Status = BettingPoolStatus.Resolved,
                CreatedAtUtc = now.AddMinutes(-10),
                UpdatedAtUtc = now.AddMinutes(-1),
                ResolvedAtUtc = now.AddMinutes(-1),
                Options =
                {
                    new WorkspaceBettingOption
                    {
                        Id = Guid.CreateVersion7(),
                        OptionNumber = 1,
                        Label = "Yes",
                        NormalizedLabel = "yes",
                    },
                },
            },
            replaceOptions: false,
            ct);

        _ = (await store.ListPoolsAsync(workspaceId, includeClosed: false, includeDetails: false, ct))
            .Should().ContainSingle(p => p.Id == replaced.Id);
        _ = (await store.ListPoolsAsync(workspaceId, includeClosed: true, includeDetails: true, ct))
            .Should().HaveCount(2);

        _ = await store.AddWagerAsync(
            new WorkspaceBettingWager
            {
                Id = Guid.CreateVersion7(),
                WorkspaceId = workspaceId,
                PoolId = closedPool.Id,
                OptionId = closedPool.Options.First().Id,
                PlatformId = "twitch",
                PlatformUserId = "u2",
                DisplayName = "User Two",
                AmountPoints = 25,
                PlacedAtUtc = now,
                UpdatedAtUtc = now,
            },
            ct);
        _ = (await store.DeletePoolAsync(workspaceId, closedPool.Id, ct)).Should().BeTrue();
        _ = (await store.DeletePoolAsync(workspaceId, replaced.Id, ct)).Should().BeTrue();
    }

    #endregion

    #region OverlayCupService

    /// <summary>
    /// Verifies validation guards, GUID/slug lookup, asset checks, corrupt JSON recovery, preset normalization, listing, clearing, and event-bus fault isolation in <see cref="OverlayCupService"/>.
    /// </summary>
    [Fact]
    [Trait("Member", "OverlayCupService")]
    public async Task OverlayCupService_WhenExercisingValidationAssetsAndFaultIsolation_HandlesAllPaths()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        using TestSqliteContextFactory factory = new();
        (_, Guid workspaceId) = await factory.SeedWorkspaceAsync(ct);

        using OverlayCupService defaultService = new(factory);
        _ = (await defaultService.GetCupStateAsync(Guid.Empty, "cup", ct)).Should().BeNull();
        _ = (await defaultService.GetCupStateAsync(workspaceId, "   ", ct)).Should().BeNull();
        _ = (await defaultService.ListCupsAsync(Guid.Empty, ct)).Should().BeEmpty();
        _ = (await defaultService.ListCupsAsync(workspaceId, ct)).Should().BeEmpty();
        _ = (await defaultService.ClearCupAsync(Guid.Empty, "cup", ct)).Should().BeNull();
        _ = (await defaultService.ClearCupAsync(workspaceId, "   ", ct)).Should().BeNull();
        _ = (await defaultService.ClearCupAsync(workspaceId, "missing-cup", ct)).Should().BeNull();

        _ = (await defaultService.DropTokensAsync(
            new CupDropRequest(Guid.Empty, "cup", [new CupTokenVisual(ProviderIconKey: "builtin:coin")]),
            ct)).Accepted.Should().BeFalse();
        _ = (await defaultService.DropTokensAsync(
            new CupDropRequest(workspaceId, "   ", [new CupTokenVisual(ProviderIconKey: "builtin:coin")]),
            ct)).Accepted.Should().BeFalse();
        _ = (await defaultService.DropTokensAsync(
            new CupDropRequest(workspaceId, "cup", []),
            ct)).Accepted.Should().BeFalse();
        _ = (await defaultService.DropTokensAsync(
            new CupDropRequest(workspaceId, "!!!bad!!!", [new CupTokenVisual(ProviderIconKey: "builtin:coin")]),
            ct)).Accepted.Should().BeFalse();
        _ = (await defaultService.DropTokensAsync(
            new CupDropRequest(workspaceId, "valid-cup", [new CupTokenVisual(ProviderIconKey: "builtin:coin", TintColor: "not-a-color")]),
            ct)).Accepted.Should().BeFalse();
        _ = (await defaultService.DropTokensAsync(
            new CupDropRequest(workspaceId, "valid-cup", [new CupTokenVisual()]),
            ct)).Accepted.Should().BeFalse();

        Func<Task> emptyWsCfg = async () => _ = await defaultService.ConfigureCupAsync(new CupConfigureRequest(Guid.Empty, "cup"), ct).ConfigureAwait(false);
        Func<Task> blankSlugCfg = async () => _ = await defaultService.ConfigureCupAsync(new CupConfigureRequest(workspaceId, "  "), ct).ConfigureAwait(false);
        Func<Task> badSlugCfg = async () => _ = await defaultService.ConfigureCupAsync(new CupConfigureRequest(workspaceId, "!!!"), ct).ConfigureAwait(false);
        Func<Task> missingBgCfg = async () => _ = await defaultService.ConfigureCupAsync(
            new CupConfigureRequest(workspaceId, "cup", BackgroundAssetId: Guid.CreateVersion7()),
            ct).ConfigureAwait(false);
        Func<Task> missingFgCfg = async () => _ = await defaultService.ConfigureCupAsync(
            new CupConfigureRequest(workspaceId, "cup", ForegroundAssetId: Guid.CreateVersion7()),
            ct).ConfigureAwait(false);

        _ = await emptyWsCfg.Should().ThrowAsync<ArgumentException>();
        _ = await blankSlugCfg.Should().ThrowAsync<ArgumentException>();
        _ = await badSlugCfg.Should().ThrowAsync<ArgumentException>();
        _ = await missingBgCfg.Should().ThrowAsync<ArgumentException>();
        _ = await missingFgCfg.Should().ThrowAsync<ArgumentException>();

        Guid bgId = Guid.CreateVersion7();
        Guid fgId = Guid.CreateVersion7();
        Guid overlayId = Guid.CreateVersion7();
        Guid componentId = Guid.CreateVersion7();
        await using (StreamActionsDbContext db = factory.CreateDbContext())
        {
            db.WorkspaceMediaAssets.AddRange(
                new WorkspaceMediaAsset
                {
                    Id = bgId,
                    WorkspaceId = workspaceId,
                    VfsPath = "cup/bg.png",
                    DisplayName = "Background",
                    MimeType = "image/png",
                    SizeBytes = 64,
                    Sha256 = new string('a', 64),
                    CreatedAtUtc = DateTimeOffset.UtcNow,
                },
                new WorkspaceMediaAsset
                {
                    Id = fgId,
                    WorkspaceId = workspaceId,
                    VfsPath = "cup/fg.png",
                    DisplayName = "Foreground",
                    MimeType = "image/png",
                    SizeBytes = 64,
                    Sha256 = new string('b', 64),
                    CreatedAtUtc = DateTimeOffset.UtcNow,
                });
            _ = await db.SaveChangesAsync(ct);
        }

        CupStateSnapshot configured = await defaultService.ConfigureCupAsync(
            new CupConfigureRequest(
                WorkspaceId: workspaceId,
                CupSlugOrId: "main-cup",
                OverlayId: overlayId,
                ComponentId: componentId,
                MaxActiveBodies: 10,
                MaxTokensPerDrop: 5,
                OverflowBehavior: CupOverflowBehavior.SpillOver,
                ContainerPreset: "unknown-preset",
                BackgroundAssetId: bgId,
                ForegroundAssetId: fgId),
            ct);
        _ = configured.ContainerPreset.Should().Be("pint");
        _ = configured.BackgroundAssetId.Should().Be(bgId);
        _ = configured.ForegroundAssetId.Should().Be(fgId);

        // Lookup by persisted GUID and by non-matching GUID (falls back to slug lookup).
        _ = (await defaultService.GetCupStateAsync(workspaceId, configured.CupId.ToString("D"), ct)).Should().NotBeNull();
        _ = (await defaultService.GetCupStateAsync(workspaceId, Guid.CreateVersion7().ToString("D"), ct)).Should().BeNull();
        _ = (await defaultService.ListCupsAsync(workspaceId, ct)).Should().ContainSingle();

        // Corrupt TokensJson and drop token with valid hex tint and media asset.
        await using (StreamActionsDbContext db = factory.CreateDbContext())
        {
            WorkspaceOverlayCupState row = await db.WorkspaceOverlayCupStates.AsTracking().SingleAsync(x => x.Id == configured.CupId, ct);
            row.TokensJson = "{corrupt";
            _ = await db.SaveChangesAsync(ct);
        }

        using OverlayCupService throwingBusService = new(factory, new OverlayCupIconRegistry(), new ThrowingEventBus());
        CupDropResult dropResult = await throwingBusService.DropTokensAsync(
            new CupDropRequest(
                WorkspaceId: workspaceId,
                CupSlugOrId: configured.CupId.ToString("D"),
                Tokens:
                [
                    new CupTokenVisual(MediaAssetId: bgId, TintColor: "#AABBCC", Label: " Asset Token "),
                ],
                MaxTokensPerDropOverride: 2),
            ct);
        _ = dropResult.Accepted.Should().BeTrue();
        _ = dropResult.DroppedTokens.Should().ContainSingle().Which.ResolvedImageUrl.Should().StartWith($"/overlay/{overlayId:D}/media/");

        // Clear optional GUID links by passing Guid.Empty.
        CupStateSnapshot clearedLinks = await defaultService.ConfigureCupAsync(
            new CupConfigureRequest(
                WorkspaceId: workspaceId,
                CupSlugOrId: "main-cup",
                OverlayId: Guid.Empty,
                ComponentId: Guid.Empty,
                BackgroundAssetId: Guid.Empty,
                ForegroundAssetId: Guid.Empty),
            ct);
        _ = clearedLinks.OverlayId.Should().BeNull();
        _ = clearedLinks.ComponentId.Should().BeNull();
        _ = clearedLinks.BackgroundAssetId.Should().BeNull();
        _ = clearedLinks.ForegroundAssetId.Should().BeNull();

        CupStateSnapshot? cleared = await defaultService.ClearCupAsync(workspaceId, "main-cup", ct);
        _ = cleared.Should().NotBeNull();
        _ = cleared.ActiveTokens.Should().BeEmpty();
    }

    #endregion

    #region WorkspacePortableArchiveService

    /// <summary>
    /// Verifies missing-blob exports, quota/hash/format import errors, counters/key-values, and overlay JSON/CSS GUID remapping in <see cref="WorkspacePortableArchiveService"/>.
    /// </summary>
    [Fact]
    [Trait("Member", "WorkspacePortableArchiveService")]
    public async Task WorkspacePortableArchiveService_WhenExercisingMediaErrorsAndOverlayRemapping_HandlesAllPaths()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        string tempRoot = CreateTempDirectory("sa-archive-cov");
        try
        {
            using TestSqliteContextFactory factory = new();
            (_, Guid sourceWsId) = await factory.SeedWorkspaceAsync(ct);
            (_, Guid targetWsId) = await factory.SeedWorkspaceAsync(ct);
            FakeTimeProvider clock = new(new DateTimeOffset(2026, 8, 3, 9, 0, 0, TimeSpan.Zero));
            using InMemoryEventBus eventBus = new(NullLogger<InMemoryEventBus>.Instance);
            PermissionStore permissionStore = new(factory, clock, eventBus);
            InstanceSettingsService settingsService = new(factory, clock, eventBus);
            LocalFileSystemMediaBlobStore blobStore = CreateBlobStore(tempRoot);

            Guid oldAssetId = Guid.CreateVersion7();
            Guid existingAssetId = Guid.CreateVersion7();
            string missingSha = new('f', 64);

            await using (StreamActionsDbContext db = factory.CreateDbContext())
            {
                _ = db.WorkspaceMediaAssets.Add(new WorkspaceMediaAsset
                {
                    Id = oldAssetId,
                    WorkspaceId = sourceWsId,
                    VfsPath = "missing/blob.png",
                    DisplayName = "Missing Blob",
                    MimeType = "image/png",
                    SizeBytes = 64,
                    Sha256 = missingSha,
                    CreatedAtUtc = clock.GetUtcNow(),
                });
                _ = db.WorkspaceMediaAssets.Add(new WorkspaceMediaAsset
                {
                    Id = existingAssetId,
                    WorkspaceId = targetWsId,
                    VfsPath = "existing/same.png",
                    DisplayName = "Existing",
                    MimeType = "image/png",
                    SizeBytes = 64,
                    Sha256 = new string('c', 64),
                    CreatedAtUtc = clock.GetUtcNow(),
                });
                _ = await db.SaveChangesAsync(ct);
            }

            WorkspacePortableArchiveService service = new(factory, clock, blobStore, permissionStore, settingsService);
            WorkspacePortableArchive exported = await service.ExportAsync(sourceWsId, new WorkspaceBackupOptions { IncludeMediaAssets = true }, ct);
            _ = exported.ArchiveScope.Should().Be(BackupArchiveScope.Workspace);

            Func<Task> missingWorkspaceImport = async () => await service.ImportAsync(Guid.CreateVersion7(), exported, ct).ConfigureAwait(false);
            _ = await missingWorkspaceImport.Should().ThrowAsync<KeyNotFoundException>();

            // Null manifest payload inside ZIP archive.
            using MemoryStream nullZip = new();
            using (ZipArchive z = new(nullZip, ZipArchiveMode.Create, leaveOpen: true))
            {
                ZipArchiveEntry e = z.CreateEntry(WorkspacePortableArchiveService.WorkspaceManifestEntryName);
                Stream s = await e.OpenAsync(ct).ConfigureAwait(true);
                await using (s.ConfigureAwait(false))
                {
                    byte[] nullJson = Encoding.UTF8.GetBytes("null");
                    await s.WriteAsync(nullJson, ct);
                }
            }

            nullZip.Position = 0;
            Func<Task> nullZipImport = async () => _ = await service.ImportWorkspaceZipAsync(targetWsId, nullZip, cancellationToken: ct).ConfigureAwait(false);
            _ = await nullZipImport.Should().ThrowAsync<InvalidDataException>();

            // Invalid VFS path.
            Func<Task> invalidPathImport = async () => await service.ImportAsync(targetWsId, new WorkspacePortableArchive
            {
                SourceWorkspaceId = sourceWsId,
                MediaAssets = [new PortableMediaAssetDto { OriginalAssetId = Guid.CreateVersion7(), VfsPath = "../escape.png", Sha256 = new string('a', 64) }],
            }, ct).ConfigureAwait(false);
            _ = await invalidPathImport.Should().ThrowAsync<InvalidDataException>();

            static MemoryStream BuildMediaZip(WorkspacePortableArchive manifest, string shaKey, byte[] blobBytes)
            {
                MemoryStream ms = new();
                using (ZipArchive zip = new(ms, ZipArchiveMode.Create, leaveOpen: true))
                {
                    ZipArchiveEntry manifestEntry = zip.CreateEntry(WorkspacePortableArchiveService.WorkspaceManifestEntryName);
                    using (Stream entryStream = manifestEntry.Open())
                    {
                        System.Text.Json.JsonSerializer.Serialize(entryStream, manifest, System.Text.Json.JsonSerializerOptions.Web);
                    }

                    ZipArchiveEntry blobEntry = zip.CreateEntry($"blobs/{shaKey}");
                    using Stream blobStream = blobEntry.Open();
                    blobStream.Write(blobBytes, 0, blobBytes.Length);
                }

                ms.Position = 0;
                return ms;
            }

            // SHA-256 mismatch.
            byte[] pngBytes = CreatePngPayload(80, 16, 16);
            string pngSha = Convert.ToHexStringLower(SHA256.HashData(pngBytes));
            using (MemoryStream badHashZip = BuildMediaZip(new WorkspacePortableArchive
            {
                SourceWorkspaceId = sourceWsId,
                MediaAssets = [new PortableMediaAssetDto { OriginalAssetId = Guid.CreateVersion7(), VfsPath = "bad/hash.png", MimeType = "image/png", Sha256 = new string('d', 64) }],
            }, new string('d', 64), pngBytes))
            {
                Func<Task> badHashImport = async () => _ = await service.ImportWorkspaceZipAsync(targetWsId, badHashZip, cancellationToken: ct).ConfigureAwait(false);
                _ = await badHashImport.Should().ThrowAsync<InvalidDataException>();
            }

            // Invalid media format sniff.
            byte[] invalidBytes = Encoding.UTF8.GetBytes("not-a-valid-png-header-at-all");
            string invalidSha = Convert.ToHexStringLower(SHA256.HashData(invalidBytes));
            using (MemoryStream badFmtZip = BuildMediaZip(new WorkspacePortableArchive
            {
                SourceWorkspaceId = sourceWsId,
                MediaAssets = [new PortableMediaAssetDto { OriginalAssetId = Guid.CreateVersion7(), VfsPath = "bad/fmt.png", MimeType = "image/png", Sha256 = invalidSha }],
            }, invalidSha, invalidBytes))
            {
                Func<Task> badFormatImport = async () => _ = await service.ImportWorkspaceZipAsync(targetWsId, badFmtZip, cancellationToken: ct).ConfigureAwait(false);
                _ = await badFormatImport.Should().ThrowAsync<InvalidDataException>();
            }

            // Quota checks: file size, workspace quota, and global quota.
            PermissionGroup tightGroup = await permissionStore.UpsertGroupAsync(new PermissionGroup
            {
                Id = Guid.CreateVersion7(),
                Name = "Archive Tight Quota",
                MaxMediaFileSizeBytes = 70,
                MaxWorkspaceMediaStorageBytes = 500,
            }, ct);
            await permissionStore.AssignWorkspaceToGlobalGroupAsync(targetWsId, tightGroup.Id, ct);

            using (MemoryStream tooLargeZip = BuildMediaZip(new WorkspacePortableArchive
            {
                SourceWorkspaceId = sourceWsId,
                MediaAssets = [new PortableMediaAssetDto { OriginalAssetId = Guid.CreateVersion7(), VfsPath = "quota/file.png", MimeType = "image/png", Sha256 = pngSha }],
            }, pngSha, pngBytes))
            {
                Func<Task> fileTooLargeImport = async () => _ = await service.ImportWorkspaceZipAsync(targetWsId, tooLargeZip, cancellationToken: ct).ConfigureAwait(false);
                _ = await fileTooLargeImport.Should().ThrowAsync<InvalidOperationException>();
            }

            tightGroup.MaxMediaFileSizeBytes = 500;
            tightGroup.MaxWorkspaceMediaStorageBytes = 100;
            _ = await permissionStore.UpsertGroupAsync(tightGroup, ct);
            using (MemoryStream wsQuotaZip = BuildMediaZip(new WorkspacePortableArchive
            {
                SourceWorkspaceId = sourceWsId,
                MediaAssets = [new PortableMediaAssetDto { OriginalAssetId = Guid.CreateVersion7(), VfsPath = "quota/ws.png", MimeType = "image/png", Sha256 = pngSha }],
            }, pngSha, pngBytes))
            {
                Func<Task> wsQuotaImport = async () => _ = await service.ImportWorkspaceZipAsync(targetWsId, wsQuotaZip, cancellationToken: ct).ConfigureAwait(false);
                _ = await wsQuotaImport.Should().ThrowAsync<InvalidOperationException>();
            }

            tightGroup.MaxWorkspaceMediaStorageBytes = 500;
            _ = await permissionStore.UpsertGroupAsync(tightGroup, ct);
            InstanceSettings settings = await settingsService.GetAsync(ct);
            settings.MaxGlobalMediaStorageBytes = 100;
            await settingsService.UpdateAsync(settings, ct);
            using (MemoryStream globalQuotaZip = BuildMediaZip(new WorkspacePortableArchive
            {
                SourceWorkspaceId = sourceWsId,
                MediaAssets = [new PortableMediaAssetDto { OriginalAssetId = Guid.CreateVersion7(), VfsPath = "quota/global.png", MimeType = "image/png", Sha256 = pngSha }],
            }, pngSha, pngBytes))
            {
                Func<Task> globalQuotaImport = async () => _ = await service.ImportWorkspaceZipAsync(targetWsId, globalQuotaZip, cancellationToken: ct).ConfigureAwait(false);
                _ = await globalQuotaImport.Should().ThrowAsync<InvalidOperationException>();
            }

            // Restore ample quotas and import counters, key-value entries, unmapped identity, existing asset path, and complex overlay JSON/CSS remapping.
            tightGroup.MaxWorkspaceMediaStorageBytes = 10_000;
            _ = await permissionStore.UpsertGroupAsync(tightGroup, ct);
            settings.MaxGlobalMediaStorageBytes = null;
            await settingsService.UpdateAsync(settings, ct);

            Guid remappedProfileId = Guid.CreateVersion7();
            Guid remappedSourceAssetId = Guid.CreateVersion7();
            OverlayDefinitionDocument overlayDoc = new()
            {
                Components =
                [
                    new OverlayComponentDefinition
                    {
                        Id = Guid.CreateVersion7(),
                        ComponentType = "alert_box",
                        Name = "Alert",
                        X = 0,
                        Y = 0,
                        Width = 200,
                        Height = 100,
                        ZIndex = 1,
                        IsVisible = true,
                        IsLocked = false,
                        ConfigJson = $"{{\"asset\":\"{remappedSourceAssetId:D}\",\"items\":[\"{remappedSourceAssetId:D}\",\"/api/workspaces/{sourceWsId:D}/media/{remappedSourceAssetId:D}\",42,null],\"empty\":null}}",
                        CustomCss = $"background:url(/api/workspaces/{sourceWsId:D}/media/{remappedSourceAssetId:D});",
                        Variations =
                        [
                            new OverlayVariationRule
                            {
                                Id = Guid.CreateVersion7(),
                                Name = "Default",
                                TriggerEventType = "cheer",
                                MediaAssetId = remappedSourceAssetId,
                                AudioAssetId = remappedSourceAssetId,
                            },
                        ],
                    },
                    new OverlayComponentDefinition
                    {
                        Id = Guid.CreateVersion7(),
                        ComponentType = "custom_text",
                        Name = "BadJson",
                        X = 0,
                        Y = 0,
                        Width = 100,
                        Height = 50,
                        ZIndex = 2,
                        IsVisible = true,
                        IsLocked = false,
                        ConfigJson = "{invalid-json",
                        CustomCss = null,
                        Variations = [],
                    },
                    new OverlayComponentDefinition
                    {
                        Id = Guid.CreateVersion7(),
                        ComponentType = "custom_text",
                        Name = "NullJson",
                        X = 0,
                        Y = 0,
                        Width = 100,
                        Height = 50,
                        ZIndex = 3,
                        IsVisible = true,
                        IsLocked = false,
                        ConfigJson = "null",
                        CustomCss = string.Empty,
                        Variations = [],
                    },
                    new OverlayComponentDefinition
                    {
                        Id = Guid.CreateVersion7(),
                        ComponentType = "custom_text",
                        Name = "EmptyJson",
                        X = 0,
                        Y = 0,
                        Width = 100,
                        Height = 50,
                        ZIndex = 4,
                        IsVisible = true,
                        IsLocked = false,
                        ConfigJson = "   ",
                        CustomCss = null,
                        Variations = [],
                    },
                ],
            };

            using MemoryStream importZip = BuildMediaZip(new WorkspacePortableArchive
            {
                SourceWorkspaceId = sourceWsId,
                Counters =
                [
                    new PortableCounterDto { CounterName = "Deaths", CurrentValue = 7, UpdatedAtUtc = clock.GetUtcNow() },
                ],
                ViewerProfiles =
                [
                    new PortableViewerProfileDto { OriginalProfileId = remappedProfileId, LastKnownLogin = "Alice", LastKnownDisplayName = "Alice", UpdatedAtUtc = clock.GetUtcNow() },
                ],
                ViewerIdentities =
                [
                    new PortableViewerIdentityDto { OriginalProfileId = Guid.CreateVersion7(), PlatformId = "twitch", PlatformUserId = "orphan", NormalizedLogin = "orphan", DisplayName = "Orphan" },
                    new PortableViewerIdentityDto { OriginalProfileId = remappedProfileId, PlatformId = "twitch", PlatformUserId = "alice1", NormalizedLogin = "alice", DisplayName = "Alice", IsPrimary = true },
                ],
                KeyValueEntries =
                [
                    new PortableKeyValueEntryDto { TableName = "Settings", Section = "General", Variable = "Greeting", Value = "Hello" },
                ],
                MediaAssets =
                [
                    new PortableMediaAssetDto { OriginalAssetId = Guid.CreateVersion7(), VfsPath = "existing/same.png", MimeType = "image/png", Sha256 = new string('c', 64) },
                    new PortableMediaAssetDto { OriginalAssetId = remappedSourceAssetId, VfsPath = "imported/alert.png", DisplayName = "   ", MimeType = "   ", SizeBytes = pngBytes.Length, Sha256 = pngSha },
                ],
                Overlays =
                [
                    new PortableOverlayDto
                    {
                        Name = new string('X', 150),
                        Slug = "remapped-overlay",
                        Width = 1920,
                        Height = 1080,
                        DefinitionJson = OverlayJson.SerializeDefinition(overlayDoc),
                        CustomCss = $"url(/api/workspaces/{sourceWsId:D}/media/{remappedSourceAssetId:D})",
                        EditorReferenceAssetId = remappedSourceAssetId,
                    },
                    new PortableOverlayDto
                    {
                        Name = "EmptyDef",
                        Slug = "empty-def",
                        Width = 1280,
                        Height = 720,
                        DefinitionJson = "   ",
                    },
                    new PortableOverlayDto
                    {
                        Name = "CorruptDef",
                        Slug = "corrupt-def",
                        Width = 1280,
                        Height = 720,
                        DefinitionJson = "{corrupt",
                    },
                ],
            }, pngSha, pngBytes);
            _ = await service.ImportWorkspaceZipAsync(targetWsId, importZip, cancellationToken: ct);

            // Also cover same-workspace overlay import with empty asset map.
            await service.ImportAsync(targetWsId, new WorkspacePortableArchive
            {
                SourceWorkspaceId = targetWsId,
                Overlays =
                [
                    new PortableOverlayDto { Name = "SameWs", Slug = "same-ws", Width = 800, Height = 600, DefinitionJson = "{}" },
                ],
            }, ct);

            await using StreamActionsDbContext verifyDb = factory.CreateDbContext();
            _ = (await verifyDb.WorkspaceCounters.AnyAsync(x => x.WorkspaceId == targetWsId && x.CounterName == "deaths", ct)).Should().BeTrue();
            _ = (await verifyDb.WorkspaceKeyValueEntries.AnyAsync(x => x.WorkspaceId == targetWsId && x.Variable == "greeting", ct)).Should().BeTrue();
            WorkspaceOverlay remappedOverlay = await verifyDb.WorkspaceOverlays.SingleAsync(x => x.WorkspaceId == targetWsId && x.Slug == "remapped-overlay", ct);
            _ = remappedOverlay.Name.Should().HaveLength(128);
            _ = remappedOverlay.EditorReferenceAssetId.Should().NotBe(remappedSourceAssetId);
            _ = remappedOverlay.DefinitionJson.Should().NotContain(remappedSourceAssetId.ToString("D"));
        }
        finally
        {
            TryDeleteDirectory(tempRoot);
        }
    }

    #endregion

    #region PlatformCredentialStore

    /// <summary>
    /// Verifies listing, upsert update, status transitions, revocation/mismatch early returns, invalid/null JSON decryption handling, and deletion in <see cref="PlatformCredentialStore"/>.
    /// </summary>
    [Fact]
    [Trait("Member", "PlatformCredentialStore")]
    public async Task PlatformCredentialStore_WhenExercisingLifecycleAndCorruptPayloads_HandlesAllPaths()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        using TestSqliteContextFactory factory = new();
        (_, Guid workspaceId) = await factory.SeedWorkspaceAsync(ct);

        EphemeralDataProtectionProvider dpProvider = new();
        SecretProtectionService protection = new(dpProvider, NullLogger<SecretProtectionService>.Instance);
        FakeTimeProvider clock = new(new DateTimeOffset(2026, 8, 4, 8, 0, 0, TimeSpan.Zero));
        PlatformCredentialStore store = new(factory, protection, clock);

        _ = (await store.TryGetTokenAsync(workspaceId, "twitch", TokenRole.BotChat, ct))
            .Should().Be((false, CredentialStatus.Revoked, null));
        _ = (await store.UpdateStatusAsync(workspaceId, "twitch", TokenRole.BotChat, CredentialStatus.Revoked, ct)).Should().BeFalse();
        _ = (await store.DeleteTokenAsync(workspaceId, "twitch", TokenRole.BotChat, ct)).Should().BeFalse();

        PlatformCredential created = await store.SaveTokenAsync(
            workspaceId,
            "Twitch",
            TokenRole.BotChat,
            new PlatformTokenPayload("tok-1", "ref-1", clock.GetUtcNow().AddHours(1), ["chat:read"]),
            CredentialStatus.Active,
            ct);
        _ = created.PlatformId.Should().Be("twitch");

        _ = await store.SaveTokenAsync(
            workspaceId,
            "twitch",
            TokenRole.BotChat,
            new PlatformTokenPayload("tok-2", "ref-2", clock.GetUtcNow().AddHours(2), ["chat:read"]),
            CredentialStatus.Active,
            ct);

        IReadOnlyList<PlatformCredential> workspaceCreds = await store.GetCredentialsForWorkspaceAsync(workspaceId, ct);
        _ = workspaceCreds.Should().ContainSingle();

        _ = (await store.UpdateStatusAsync(workspaceId, "twitch", TokenRole.BotChat, CredentialStatus.Revoked, ct)).Should().BeTrue();
        (bool foundRevoked, CredentialStatus revokedStatus, PlatformTokenPayload? revokedPayload) =
            await store.TryGetTokenAsync(workspaceId, "twitch", TokenRole.BotChat, ct);
        _ = foundRevoked.Should().BeTrue();
        _ = revokedStatus.Should().Be(CredentialStatus.Revoked);
        _ = revokedPayload.Should().BeNull();

        // Corrupt decrypted payload: invalid JSON.
        string badJsonCipher = protection.ProtectWorkspaceToken(workspaceId, "twitch", TokenRole.BotChat, "{not-json");
        await using (StreamActionsDbContext db = factory.CreateDbContext())
        {
            PlatformCredential row = await db.PlatformCredentials.AsTracking().SingleAsync(x => x.Id == created.Id, ct);
            row.EncryptedTokenJson = badJsonCipher;
            row.Status = CredentialStatus.Active;
            _ = await db.SaveChangesAsync(ct);
        }

        (bool foundBadJson, CredentialStatus badJsonStatus, PlatformTokenPayload? badJsonPayload) =
            await store.TryGetTokenAsync(workspaceId, "twitch", TokenRole.BotChat, ct);
        _ = foundBadJson.Should().BeTrue();
        _ = badJsonStatus.Should().Be(CredentialStatus.KeyRingMismatchRequiresReauth);
        _ = badJsonPayload.Should().BeNull();

        // Corrupt decrypted payload: JSON "null".
        string nullJsonCipher = protection.ProtectWorkspaceToken(workspaceId, "twitch", TokenRole.BotChat, "null");
        await using (StreamActionsDbContext db = factory.CreateDbContext())
        {
            PlatformCredential row = await db.PlatformCredentials.AsTracking().SingleAsync(x => x.Id == created.Id, ct);
            row.EncryptedTokenJson = nullJsonCipher;
            row.Status = CredentialStatus.Active;
            _ = await db.SaveChangesAsync(ct);
        }

        (bool foundNullJson, CredentialStatus nullJsonStatus, PlatformTokenPayload? nullJsonPayload) =
            await store.TryGetTokenAsync(workspaceId, "twitch", TokenRole.BotChat, ct);
        _ = foundNullJson.Should().BeTrue();
        _ = nullJsonStatus.Should().Be(CredentialStatus.KeyRingMismatchRequiresReauth);
        _ = nullJsonPayload.Should().BeNull();

        _ = (await store.DeleteTokenAsync(workspaceId, "twitch", TokenRole.BotChat, ct)).Should().BeTrue();
    }

    #endregion

    #region CountdownTimerStore

    /// <summary>
    /// Verifies due-candidate listing, ID/slug/name lookups, upserts, trigger updates/deletes, and history entries in <see cref="CountdownTimerStore"/>.
    /// </summary>
    [Fact]
    [Trait("Member", "CountdownTimerStore")]
    public async Task CountdownTimerStore_WhenExercisingCrudTriggersAndHistory_HandlesAllPaths()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        using TestSqliteContextFactory factory = new();
        (_, Guid workspaceId) = await factory.SeedWorkspaceAsync(ct);

        CountdownTimerStore store = new(factory);
        DateTimeOffset now = new(2026, 8, 5, 12, 0, 0, TimeSpan.Zero);

        _ = (await store.GetTimerBySlugOrNameAsync(workspaceId, "   ", ct)).Should().BeNull();
        _ = (await store.DeleteTimerAsync(workspaceId, Guid.CreateVersion7(), ct)).Should().BeFalse();

        WorkspaceCountdownTimer created = await store.UpsertTimerAsync(
            new WorkspaceCountdownTimer
            {
                Id = Guid.Empty,
                WorkspaceId = workspaceId,
                Name = "Subathon Timer",
                TimerSlug = "Subathon",
                InitialDurationSeconds = 3600,
                RunStatus = CountdownTimerRunStatus.Running,
                SessionState = CountdownTimerSessionState.ActiveInUse,
                CreatedAtUtc = now,
                UpdatedAtUtc = now,
            },
            ct);
        _ = created.Id.Should().NotBeEmpty();

        created.Name = "Subathon Renamed";
        created.InitialDurationSeconds = 7200;
        created.SessionState = CountdownTimerSessionState.PreStreamBuffering;
        created.UpdatedAtUtc = now.AddMinutes(1);
        WorkspaceCountdownTimer updated = await store.UpsertTimerAsync(created, ct);
        _ = updated.InitialDurationSeconds.Should().Be(7200);

        _ = (await store.ListDueCandidateTimersAsync(ct)).Should().ContainSingle(t => t.Id == created.Id);
        _ = (await store.GetTimerByIdAsync(workspaceId, created.Id, ct)).Should().NotBeNull();
        _ = (await store.GetTimerBySlugOrNameAsync(workspaceId, "subathon", ct)).Should().NotBeNull();
        _ = (await store.GetTimerBySlugOrNameAsync(workspaceId, "SUBATHON RENAMED", ct)).Should().NotBeNull();

        WorkspaceCountdownTimerPlatformTrigger trigger = await store.UpsertPlatformTriggerAsync(
            new WorkspaceCountdownTimerPlatformTrigger
            {
                Id = Guid.Empty,
                WorkspaceId = workspaceId,
                TimerId = created.Id,
                PlatformId = " Twitch ",
                IsEnabled = true,
                ConfigJson = "{\"sub\":60}",
                UpdatedAtUtc = now,
            },
            ct);
        trigger.IsEnabled = false;
        trigger.ConfigJson = "{\"sub\":120}";
        _ = await store.UpsertPlatformTriggerAsync(trigger, ct);

        _ = (await store.DeletePlatformTriggerAsync(workspaceId, created.Id, "youtube", ct)).Should().BeFalse();
        _ = (await store.DeletePlatformTriggerAsync(workspaceId, created.Id, "twitch", ct)).Should().BeTrue();

        await store.AddHistoryEntryAsync(
            new WorkspaceCountdownTimerHistoryEntry
            {
                Id = Guid.Empty,
                WorkspaceId = workspaceId,
                TimerId = created.Id,
                TimestampUtc = now,
                Origin = "ManualPanel",
                EventType = "adjust",
                EventDescription = "Added time",
                AppliedDeltaSeconds = 60,
            },
            ct);
        _ = (await store.GetHistoryAsync(workspaceId, created.Id, 10, ct)).Should().ContainSingle();
        _ = (await store.DeleteTimerAsync(workspaceId, created.Id, ct)).Should().BeTrue();
    }

    #endregion

    #region DatabaseClusterLeaseStore

    /// <summary>
    /// Verifies heartbeat updates, custom role normalization, lease rejection paths, and concurrent-insert <see cref="DbUpdateException"/> recovery in <see cref="DatabaseClusterLeaseStore"/>.
    /// </summary>
    [Fact]
    [Trait("Member", "DatabaseClusterLeaseStore")]
    public async Task DatabaseClusterLeaseStore_WhenExercisingUpdateAndConcurrencyRecovery_HandlesAllPaths()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        using TestSqliteContextFactory factory = new();
        DateTimeOffset now = new(2026, 8, 6, 12, 0, 0, TimeSpan.Zero);

        DatabaseClusterLeaseStore store = new(factory);
        ClusterNodeEntity node = new()
        {
            InstanceId = "node-alpha",
            Mode = NodeMode.AllInOne,
            RunsWebFrontend = true,
            HostsClusterHub = true,
            HubPeerUrl = "https://alpha.local",
            SoftwareVersion = "1.0.0",
            IsDraining = false,
            LoadScore = 10,
            StartedAtUtc = now,
            LastHeartbeatUtc = now,
        };
        await store.UpsertNodeHeartbeatAsync(node, ct);

        // Exercise direct update path (updated > 0).
        node.LoadScore = 25;
        node.LastHeartbeatUtc = now.AddSeconds(10);
        await store.UpsertNodeHeartbeatAsync(node, ct);

        // Exercise EnsurePartitionRowsAsync with custom role and idempotent re-run.
        await store.EnsurePartitionRowsAsync("worker", 2, now, ct);
        await store.EnsurePartitionRowsAsync("worker", 2, now.AddSeconds(1), ct);
        _ = (await store.GetPartitionLeasesAsync("WORKER", ct)).Should().HaveCount(2);

        // Exercise TryAcquireLeaseAsync missing row, mismatched fencing token, and already-owned unexpired row.
        _ = (await store.TryAcquireLeaseAsync("worker", 99, "node-alpha", 0, now, now.AddMinutes(1), ct)).Should().BeNull();
        _ = (await store.TryAcquireLeaseAsync("worker", 0, "node-alpha", 42, now, now.AddMinutes(1), ct)).Should().BeNull();
        long? token = await store.TryAcquireLeaseAsync("worker", 0, "node-alpha", 0, now, now.AddMinutes(5), ct);
        _ = token.Should().Be(1L);
        _ = (await store.TryAcquireLeaseAsync("worker", 0, "node-beta", 1L, now.AddMinutes(1), now.AddMinutes(6), ct)).Should().BeNull();

        // Trigger DbUpdateException race recovery for both UpsertNodeHeartbeatAsync and EnsurePartitionRowsAsync.
        ConflictInjectingSaveInterceptor raceInterceptor = new(factory.DatabasePath);
        using InterceptedSqliteContextFactory racedFactory = new(factory.DatabasePath, raceInterceptor);
        DatabaseClusterLeaseStore racedStore = new(racedFactory);

        raceInterceptor.PendingAction = async innerCt =>
        {
            StreamActionsDbContext otherDb = factory.CreateDbContext();
            await using (otherDb.ConfigureAwait(false))
            {
                _ = otherDb.ClusterNodes.Add(new ClusterNodeEntity
                {
                    InstanceId = "node-race",
                    Mode = NodeMode.Source,
                    StartedAtUtc = now,
                    LastHeartbeatUtc = now,
                });
                _ = await otherDb.SaveChangesAsync(innerCt).ConfigureAwait(false);
            }
        };
        await racedStore.UpsertNodeHeartbeatAsync(new ClusterNodeEntity
        {
            InstanceId = "node-race",
            Mode = NodeMode.Sink,
            LoadScore = 77,
            StartedAtUtc = now,
            LastHeartbeatUtc = now.AddSeconds(5),
        }, ct);

        raceInterceptor.PendingAction = async innerCt =>
        {
            StreamActionsDbContext otherDb = factory.CreateDbContext();
            await using (otherDb.ConfigureAwait(false))
            {
                _ = otherDb.ClusterPartitionLeases.Add(new ClusterPartitionLeaseEntity
                {
                    Role = "RACE",
                    BucketId = 0,
                    FencingToken = 0,
                    LeaseAcquiredAtUtc = now,
                    LeaseExpiresAtUtc = now,
                    UpdatedAtUtc = now,
                });
                _ = await otherDb.SaveChangesAsync(innerCt).ConfigureAwait(false);
            }
        };
        await racedStore.EnsurePartitionRowsAsync("race", 2, now, ct);

        _ = (await store.GetPartitionLeasesAsync("race", ct)).Should().HaveCount(2);
    }

    #endregion

    #region ExternalOidcProviderStore

    /// <summary>
    /// Verifies listing, updating, slug/workspace re-encryption, corrupt-secret refusal, missing-secret guard, and deletion in <see cref="ExternalOidcProviderStore"/>.
    /// </summary>
    [Fact]
    [Trait("Member", "ExternalOidcProviderStore")]
    public async Task ExternalOidcProviderStore_WhenExercisingUpdateReencryptionAndDelete_HandlesAllPaths()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        using TestSqliteContextFactory factory = new();
        (_, Guid workspaceId) = await factory.SeedWorkspaceAsync(ct);

        SecretProtectionService protection = new(new EphemeralDataProtectionProvider(), NullLogger<SecretProtectionService>.Instance);
        ExternalOidcProviderStore store = new(factory, protection);

        Func<Task> missingSecretCreate = async () => _ = await store.UpsertAsync(
            new ExternalOidcProvider
            {
                WorkspaceId = workspaceId,
                Slug = "new-oidc",
                DisplayName = "New",
                AuthorityUrl = "https://idp.example.com",
                ClientId = "cid",
            },
            null,
            ct).ConfigureAwait(false);
        _ = await missingSecretCreate.Should().ThrowAsync<ArgumentException>();

        ExternalOidcProvider created = await store.UpsertAsync(
            new ExternalOidcProvider
            {
                Id = Guid.Empty,
                WorkspaceId = workspaceId,
                Slug = "SSO",
                DisplayName = "Main SSO",
                AuthorityUrl = "https://idp.example.com",
                ClientId = "cid-1",
                ScopesJson = "   ",
                GroupClaimType = "   ",
                IsEnabled = true,
            },
            "secret-v1",
            ct);
        _ = created.ScopesJson.Should().Be("[]");
        _ = created.GroupClaimType.Should().BeNull();

        _ = (await store.GetProvidersAsync(workspaceId, enabledOnly: false, ct)).Should().ContainSingle();
        _ = (await store.GetProvidersAsync(workspaceId, enabledOnly: true, ct)).Should().ContainSingle();

        // Update by (workspaceId, slug) with empty ID and a new secret.
        ExternalOidcProvider updatedBySlug = await store.UpsertAsync(
            new ExternalOidcProvider
            {
                Id = Guid.Empty,
                WorkspaceId = workspaceId,
                Slug = "sso",
                DisplayName = "Main SSO V2",
                AuthorityUrl = "https://idp.example.com",
                ClientId = "cid-2",
                ScopesJson = "[\"openid\"]",
                GroupClaimType = "groups",
                IsEnabled = false,
            },
            "secret-v2",
            ct);
        _ = updatedBySlug.Id.Should().Be(created.Id);
        _ = (await store.GetProvidersAsync(workspaceId, enabledOnly: true, ct)).Should().BeEmpty();

        // Update slug without providing a plaintext secret (re-encrypts existing secret).
        ExternalOidcProvider renamed = await store.UpsertAsync(
            new ExternalOidcProvider
            {
                Id = created.Id,
                WorkspaceId = workspaceId,
                Slug = "sso-renamed",
                DisplayName = "Renamed SSO",
                AuthorityUrl = "https://idp.example.com",
                ClientId = "cid-2",
            },
            null,
            ct);
        _ = renamed.Slug.Should().Be("sso-renamed");
        (bool secretOk, string? secretVal, _) = await store.TryGetClientSecretAsync(created.Id, ct);
        _ = secretOk.Should().BeTrue();
        _ = secretVal.Should().Be("secret-v2");

        // Corrupt stored ciphertext and ensure renaming without a replacement secret throws.
        await using (StreamActionsDbContext db = factory.CreateDbContext())
        {
            ExternalOidcProvider row = await db.ExternalOidcProviders.AsTracking().SingleAsync(x => x.Id == created.Id, ct);
            row.EncryptedClientSecret = "corrupt-ciphertext";
            _ = await db.SaveChangesAsync(ct);
        }

        Func<Task> renameUndecryptable = async () => _ = await store.UpsertAsync(
            new ExternalOidcProvider
            {
                Id = created.Id,
                WorkspaceId = workspaceId,
                Slug = "sso-other",
                DisplayName = "Broken",
                AuthorityUrl = "https://idp.example.com",
                ClientId = "cid-2",
            },
            null,
            ct).ConfigureAwait(false);
        _ = await renameUndecryptable.Should().ThrowAsync<InvalidOperationException>();

        // Clear EncryptedClientSecret to test TryGetClientSecretAsync guard.
        await using (StreamActionsDbContext db = factory.CreateDbContext())
        {
            ExternalOidcProvider row = await db.ExternalOidcProviders.AsTracking().SingleAsync(x => x.Id == created.Id, ct);
            row.EncryptedClientSecret = string.Empty;
            _ = await db.SaveChangesAsync(ct);
        }

        _ = (await store.TryGetClientSecretAsync(created.Id, ct)).Success.Should().BeFalse();
        _ = (await store.TryGetClientSecretAsync(Guid.CreateVersion7(), ct)).Success.Should().BeFalse();
        _ = (await store.DeleteAsync(Guid.CreateVersion7(), ct)).Should().BeFalse();
        _ = (await store.DeleteAsync(created.Id, ct)).Should().BeTrue();
    }

    #endregion

    #region PermissionStore

    /// <summary>
    /// Verifies roster lookup, empty-group evaluation, batch grant updates, member/roster defaults, named built-in group matching, and default global plan backfill in <see cref="PermissionStore"/>.
    /// </summary>
    [Fact]
    [Trait("Member", "PermissionStore")]
    public async Task PermissionStore_WhenExercisingBatchGrantsRoleRostersAndSeeding_HandlesAllPaths()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        using TestSqliteContextFactory factory = new();
        (_, Guid workspaceId) = await factory.SeedWorkspaceAsync(ct);

        FakeTimeProvider clock = new(new DateTimeOffset(2026, 8, 7, 12, 0, 0, TimeSpan.Zero));
        using InMemoryEventBus eventBus = new(NullLogger<InMemoryEventBus>.Instance);
        PermissionRegistry registry = new();
        registry.Register(new PermissionDescriptor(
            Key: "danger.test",
            Category: "System",
            DisplayName: "Dangerous Test",
            Description: "Test dangerous global feature.",
            IsGloballyGated: true,
            IsDangerousGlobalFeature: true,
            DefaultAllowedDesignations: PlatformUserDesignations.None));
        registry.Register(new PermissionDescriptor(
            Key: "custom.orphan",
            Category: "Commands",
            DisplayName: "Orphan",
            Description: "No group designation.",
            IsGloballyGated: false,
            IsDangerousGlobalFeature: false,
            DefaultAllowedDesignations: PlatformUserDesignations.Regular));

        PermissionStore store = new(factory, clock, eventBus, registry);

        _ = (await store.EvaluatePermissionAsync(workspaceId, [], "cmd.test", ct)).Should().Be(PermissionState.Inherit);

        PermissionGroup customGroup = await store.UpsertGroupAsync(new PermissionGroup
        {
            Id = Guid.Empty,
            WorkspaceId = workspaceId,
            Name = "Moderator",
            MappedPlatformDesignation = null,
            MappedOidcGroupClaim = "  staff  ",
        }, ct);
        _ = customGroup.MappedOidcGroupClaim.Should().Be("staff");

        await store.SetGrantsBatchAsync(customGroup.Id, new Dictionary<string, PermissionState>(), ct);
        await store.SetGrantsBatchAsync(customGroup.Id, new Dictionary<string, PermissionState> { ["cmd.alpha"] = PermissionState.Allow }, ct);
        await store.SetGrantsBatchAsync(customGroup.Id, new Dictionary<string, PermissionState> { ["cmd.alpha"] = PermissionState.Deny, ["cmd.beta"] = PermissionState.Allow }, ct);

        await store.AddGroupMemberAsync(new PermissionGroupMember
        {
            Id = Guid.CreateVersion7(),
            GroupId = customGroup.Id,
            PlatformId = "twitch",
            PlatformUserId = "m1",
            LastKnownUsername = "  Alice  ",
            AddedAtUtc = clock.GetUtcNow(),
        }, ct);

        await store.SetUserOverrideAsync(new UserPermissionOverride
        {
            Id = Guid.CreateVersion7(),
            WorkspaceId = workspaceId,
            PlatformId = "twitch",
            PlatformUserId = "m1",
            PermissionKey = "cmd.alpha",
            State = PermissionState.Allow,
        }, ct);

        await store.UpsertRoleRosterAsync(new WorkspacePlatformRoleRoster
        {
            Id = Guid.CreateVersion7(),
            WorkspaceId = workspaceId,
            PlatformId = "twitch",
            PlatformUserId = "m1",
            Username = "   ",
            Designations = PlatformUserDesignations.Moderator,
            UpdatedAtUtc = clock.GetUtcNow(),
        }, ct);
        _ = (await store.GetPlatformRoleRosterByPlatformAsync(workspaceId, "twitch", ct)).Should().ContainSingle();

        // Seed built-in groups when "Moderator" already exists without MappedPlatformDesignation.
        await store.SeedBuiltInWorkspaceGroupsAsync(workspaceId, ct);

        // Null out quotas on Default Workspace Plan and deny danger.test, then re-seed with whitespace + unknown + dangerous keys.
        PermissionGroup defaultGlobal = (await store.GetGlobalGroupsForWorkspaceAsync(workspaceId, ct))
            .Single(static g => g.Name == BuiltInPermissionKeys.DefaultWorkspacePlanGroupName);
        await using (StreamActionsDbContext db = factory.CreateDbContext())
        {
            PermissionGroup tracked = await db.PermissionGroups.AsTracking().SingleAsync(x => x.Id == defaultGlobal.Id, ct);
            tracked.MaxClearScriptTotalRamBytes = null;
            tracked.MaxClearScriptBurstRamBytes = null;
            tracked.MaxActionBlocksPerFlow = null;
            tracked.MaxActionBlockFlowRuntimeSeconds = null;
            tracked.MaxMediaFileSizeBytes = null;
            tracked.MaxWorkspaceMediaStorageBytes = null;
            tracked.MaxOverlaysPerWorkspace = null;
            tracked.MaxComponentsPerOverlay = null;
            tracked.MaxQueuedAnnouncementsPerWorkspace = null;
            _ = db.PermissionGrants.Add(new PermissionGrant
            {
                Id = Guid.CreateVersion7(),
                GroupId = defaultGlobal.Id,
                PermissionKey = "danger.test",
                State = PermissionState.Deny,
            });
            _ = await db.SaveChangesAsync(ct);
        }

        PermissionGroup reseeded = await store.SeedDefaultGlobalGroupAsync(["   ", "unknown.key", "danger.test"], ct);
        _ = reseeded.MaxActionBlocksPerFlow.Should().Be(WorkspaceResourceQuotas.DefaultMaxActionBlocksPerFlow);
        IReadOnlyList<PermissionGrant> defaultGrants = await store.GetGrantsAsync(reseeded.Id, ct);
        _ = defaultGrants.Should().Contain(g => g.PermissionKey == "danger.test" && g.State == PermissionState.Allow);
    }

    #endregion

    #region ActionBlockStore

    /// <summary>
    /// Verifies task and profile CRUD, lookup guards, enable toggling, and deletion in <see cref="ActionBlockStore"/>.
    /// </summary>
    [Fact]
    [Trait("Member", "ActionBlockStore")]
    public async Task ActionBlockStore_WhenExercisingTaskAndProfileLifecycle_HandlesAllPaths()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        using TestSqliteContextFactory factory = new();
        (_, Guid workspaceId) = await factory.SeedWorkspaceAsync(ct);

        ServiceCollection cacheServices = new();
        _ = cacheServices.AddHybridCache();
        using ServiceProvider cacheSp = cacheServices.BuildServiceProvider();
        WorkspaceCacheService cacheService = new(cacheSp.GetRequiredService<HybridCache>());
        using InMemoryEventBus eventBus = new(NullLogger<InMemoryEventBus>.Instance);
        PermissionStore permissionStore = new(factory, TimeProvider.System, eventBus);
        ActionBlockStore store = new(factory, cacheService, permissionStore);

        _ = (await store.GetTaskByNameAsync(workspaceId, "   ", ct)).Should().BeNull();
        _ = (await store.GetProfileByNameAsync(workspaceId, "   ", ct)).Should().BeNull();
        _ = (await store.DeleteTaskAsync(workspaceId, Guid.CreateVersion7(), ct)).Should().BeFalse();
        _ = (await store.DeleteProfileAsync(workspaceId, Guid.CreateVersion7(), ct)).Should().BeFalse();
        _ = (await store.SetProfileEnabledAsync(workspaceId, Guid.CreateVersion7(), false, ct)).Should().BeFalse();

        WorkspaceActionBlockTask task = await store.UpsertTaskAsync(new WorkspaceActionBlockTask
        {
            Id = Guid.Empty,
            WorkspaceId = workspaceId,
            Name = "Welcome Task",
            IsEnabled = true,
            Blocks = [new SendMessageActionBlock("hi")],
        }, ct);
        task.Name = "Welcome Task V2";
        WorkspaceActionBlockTask updatedTask = await store.UpsertTaskAsync(task, ct);
        _ = (await store.GetTaskByIdAsync(workspaceId, updatedTask.Id, ct)).Should().NotBeNull();
        _ = (await store.GetTaskByNameAsync(workspaceId, "welcome task v2", ct)).Should().NotBeNull();

        WorkspaceActionBlockProfile profile = await store.UpsertProfileAsync(new WorkspaceActionBlockProfile
        {
            Id = Guid.Empty,
            WorkspaceId = workspaceId,
            Name = "On Command",
            IsEnabled = true,
            Trigger = new ProfileTriggerDefinition { TriggerId = "chat.command", CommandTrigger = "hi" },
            Predicates = null,
            AttachedTaskId = updatedTask.Id,
        }, ct);
        profile.Name = "On Command V2";
        profile.Predicates = new ActionBlockConditionGroup([], null, false);
        _ = await store.UpsertProfileAsync(profile, ct);

        _ = (await store.GetAllProfilesAsync(ct)).Should().ContainSingle(p => p.Id == profile.Id);
        _ = (await store.GetProfileByNameAsync(workspaceId, "on command v2", ct)).Should().NotBeNull();
        _ = (await store.SetProfileEnabledAsync(workspaceId, profile.Id, false, ct)).Should().BeTrue();
        _ = (await store.DeleteProfileAsync(workspaceId, profile.Id, ct)).Should().BeTrue();
        _ = (await store.DeleteTaskAsync(workspaceId, updatedTask.Id, ct)).Should().BeTrue();
    }

    #endregion

    #region WorkspaceCommandPermissionTracker

    /// <summary>
    /// Verifies script command permission sync, designation seeding, blank/duplicate skipping, and orphan cleanup across commands, scripts, and timers in <see cref="WorkspaceCommandPermissionTracker"/>.
    /// </summary>
    [Fact]
    [Trait("Member", "WorkspaceCommandPermissionTracker")]
    public async Task WorkspaceCommandPermissionTracker_WhenSyncingAndCleaningTriggers_HandlesAllReferenceSources()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        using TestSqliteContextFactory factory = new();
        (_, Guid ws1) = await factory.SeedWorkspaceAsync(ct);
        (_, Guid ws2) = await factory.SeedWorkspaceAsync(ct);

        using InMemoryEventBus eventBus = new(NullLogger<InMemoryEventBus>.Instance);
        PermissionRegistry registry = new();
        PermissionStore permissionStore = new(factory, TimeProvider.System, eventBus, registry);
        await permissionStore.SeedBuiltInWorkspaceGroupsAsync(ws1, ct);
        _ = await permissionStore.UpsertGroupAsync(new PermissionGroup
        {
            Id = Guid.CreateVersion7(),
            WorkspaceId = ws1,
            Name = "No Designation",
            MappedPlatformDesignation = "not-a-flag",
        }, ct);

        WorkspaceCommandPermissionTracker tracker = new(factory, permissionStore, registry);

        // Seed existing custom command, script, and timer triggers across ws1 and ws2.
        await using (StreamActionsDbContext db = factory.CreateDbContext())
        {
            _ = db.CustomCommands.Add(new CustomCommand
            {
                Id = Guid.CreateVersion7(),
                WorkspaceId = ws1,
                Trigger = "keptcmd",
                RoutineJson = "{}",
            });
            _ = db.WorkspaceScripts.Add(new WorkspaceScript
            {
                Id = Guid.CreateVersion7(),
                WorkspaceId = ws1,
                Path = "a.js",
                Code = "",
                RegisteredCommands = [new ScriptCommandRegistration("keptscript", PlatformUserDesignations.Everyone)],
            });
            _ = db.WorkspaceTimers.Add(new WorkspaceTimer
            {
                Id = Guid.CreateVersion7(),
                WorkspaceId = ws2,
                PoolName = "pool",
                CommandTrigger = "otherws",
                RoutineJson = "{}",
            });
            _ = await db.SaveChangesAsync(ct);
        }

        await tracker.SyncScriptCommandPermissionsAsync(
            ws1,
            previousTriggers: ["oldorphan", "keptcmd", "keptscript", "otherws"],
            currentRegistrations:
            [
                new ScriptCommandRegistration("   ", PlatformUserDesignations.Everyone),
                new ScriptCommandRegistration("newcmd", PlatformUserDesignations.None),
                new ScriptCommandRegistration("modcmd", PlatformUserDesignations.Moderator),
            ],
            ct);

        // Re-sync when modcmd already has explicit grant (hits early return).
        await tracker.SyncScriptCommandPermissionsAsync(
            ws1,
            previousTriggers: [],
            currentRegistrations:
            [
                new ScriptCommandRegistration("modcmd", PlatformUserDesignations.Moderator),
            ],
            ct);

        _ = (await tracker.CleanupOrphanedCommandPermissionsAsync(ws1, ["   "], ct)).Should().BeEmpty();
        IReadOnlyList<string> removed = await tracker.CleanupOrphanedCommandPermissionsAsync(
            ws1,
            ["otherws", "keptcmd", "keptscript", "oldorphan"],
            ct);
        _ = removed.Should().Contain("command.otherws").And.Contain("command.oldorphan");
        _ = removed.Should().NotContain("command.keptcmd").And.NotContain("command.keptscript");
    }

    #endregion

    #region WorkspaceMediaAssetService

    /// <summary>
    /// Verifies listing, invalid-path lookups, upload validation rejections, delete-not-found, and default global quota fallback in <see cref="WorkspaceMediaAssetService"/>.
    /// </summary>
    [Fact]
    [Trait("Member", "WorkspaceMediaAssetService")]
    public async Task WorkspaceMediaAssetService_WhenExercisingListingAndValidationGuards_HandlesAllPaths()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        string tempRoot = CreateTempDirectory("sa-media-cov2");
        try
        {
            using TestSqliteContextFactory factory = new();
            (_, Guid workspaceId) = await factory.SeedWorkspaceAsync(ct);
            using InMemoryEventBus eventBus = new(NullLogger<InMemoryEventBus>.Instance);
            FakeTimeProvider clock = new(new DateTimeOffset(2026, 8, 8, 12, 0, 0, TimeSpan.Zero));
            PermissionStore permissionStore = new(factory, clock, eventBus);
            InstanceSettingsService settingsService = new(factory, clock, eventBus);
            LocalFileSystemMediaBlobStore blobStore = CreateBlobStore(tempRoot);
            using WorkspaceMediaAssetService service = new(factory, blobStore, permissionStore, settingsService, new NoOpOverlayMediaReferenceTracker(), clock);

            _ = (await service.ListAsync(workspaceId, ct)).Should().BeEmpty();
            _ = (await service.GetByPathAsync(workspaceId, "../invalid.png", ct)).Should().BeNull();
            _ = (await service.DeleteAsync(workspaceId, Guid.CreateVersion7(), false, ct)).Status.Should().Be(MediaDeleteStatus.NotFound);

            _ = (await service.UploadAsync(new MediaUploadRequest(Guid.Empty, "a.png", null, "image/png", new MemoryStream([1])), ct))
                .Status.Should().Be(MediaUploadStatus.InvalidPath);
            _ = (await service.UploadAsync(new MediaUploadRequest(workspaceId, "../a.png", null, "image/png", new MemoryStream([1])), ct))
                .Status.Should().Be(MediaUploadStatus.InvalidPath);
            _ = (await service.UploadAsync(new MediaUploadRequest(workspaceId, "big.png", null, "image/png", new MemoryStream([1]), DeclaredLengthBytes: long.MaxValue), ct))
                .Status.Should().Be(MediaUploadStatus.FileTooLarge);
            _ = (await service.UploadAsync(new MediaUploadRequest(workspaceId, "empty.png", null, "image/png", new MemoryStream()), ct))
                .Status.Should().Be(MediaUploadStatus.InvalidFormat);
            _ = (await service.UploadAsync(new MediaUploadRequest(workspaceId, "bad.png", null, "image/png", new MemoryStream(Encoding.UTF8.GetBytes("bad"))), ct))
                .Status.Should().Be(MediaUploadStatus.InvalidFormat);

            byte[] png = CreatePngPayload(64, 8, 8);
            MediaUploadResult uploaded = await service.UploadAsync(
                new MediaUploadRequest(workspaceId, "valid/long.png", new string('N', 300), "image/png", new MemoryStream(png)),
                ct);
            _ = uploaded.Succeeded.Should().BeTrue();
            _ = uploaded.Asset!.DisplayName.Should().HaveLength(256);

            _ = (await service.UploadAsync(
                new MediaUploadRequest(workspaceId, "valid/long.png", null, "image/png", new MemoryStream(png)),
                ct)).Status.Should().Be(MediaUploadStatus.DuplicatePath);
            _ = (await service.ListAsync(workspaceId, ct)).Should().ContainSingle();
            _ = (await service.GetStorageSummaryAsync(workspaceId, ct)).GlobalQuotaBytes.Should().Be(InstanceSettings.DefaultMaxGlobalMediaStorageBytes);
        }
        finally
        {
            TryDeleteDirectory(tempRoot);
        }
    }

    #endregion

    #region LoyaltySettingsStore

    /// <summary>
    /// Verifies default clock construction, blank-name normalization, and full update copying in <see cref="LoyaltySettingsStore"/>.
    /// </summary>
    [Fact]
    [Trait("Member", "LoyaltySettingsStore")]
    public async Task LoyaltySettingsStore_WhenCreatingWithDefaultsAndUpdating_PersistsAllFields()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        using TestSqliteContextFactory factory = new();
        (_, Guid workspaceId) = await factory.SeedWorkspaceAsync(ct);

        LoyaltySettingsStore store = new(factory);
        WorkspaceLoyaltySettings created = await store.UpsertAsync(new WorkspaceLoyaltySettings
        {
            Id = Guid.Empty,
            WorkspaceId = workspaceId,
            IsLoyaltyEnabled = true,
            CurrencySingularName = "   ",
            CurrencyPluralName = "   ",
            RankTiersJson = "   ",
            UpdatedAtUtc = default,
        }, ct);
        _ = created.CurrencySingularName.Should().Be("point");
        _ = created.CurrencyPluralName.Should().Be("points");
        _ = created.RankTiersJson.Should().Be("[]");

        DateTimeOffset explicitAt = new(2026, 8, 9, 12, 0, 0, TimeSpan.Zero);
        WorkspaceLoyaltySettings updated = await store.UpsertAsync(new WorkspaceLoyaltySettings
        {
            Id = created.Id,
            WorkspaceId = workspaceId,
            IsLoyaltyEnabled = false,
            CurrencySingularName = " coin ",
            CurrencyPluralName = " coins ",
            OnlineTickIntervalSeconds = 120,
            OfflineTickIntervalSeconds = 600,
            OnlineBasePayoutPoints = 15,
            OfflineBasePayoutPoints = 3,
            Tier1Multiplier = 1.5m,
            Tier2Multiplier = 2.0m,
            Tier3Multiplier = 3.0m,
            SubBaseAwardPoints = 100,
            ResubBaseAwardPoints = 120,
            GiftSubGiverPointsPerSub = 50,
            AwardGiftSubRecipientBonus = true,
            GiftSubRecipientBonusPoints = 25,
            InactivityDecayEnabled = true,
            InactivityDecayDays = 30,
            InactivityDecayMode = LoyaltyDecayMode.Percentage,
            InactivityDecayValue = 5,
            InactivityDecayFloorPoints = 10,
            InactivityDecayIntervalHours = 24,
            IsXpEnabled = true,
            XpPerChatMessage = 10,
            XpChatCooldownSeconds = 30,
            XpBaseRequirement = 200,
            XpGrowthFactor = 1.25,
            AnnounceLevelUpInChat = true,
            RankTiersJson = "[{\"name\":\"Bronze\"}]",
            ViewerIdentityLinkCooldownHours = 12,
            AllowPointTransfers = true,
            AllowPortalPointTransfers = true,
            MinPointTransferAmount = 5,
            MaxPointTransferAmount = 500,
            PointTransferCooldownSeconds = 60,
            UpdatedAtUtc = explicitAt,
        }, ct);
        _ = updated.CurrencySingularName.Should().Be("coin");
        _ = updated.RankTiersJson.Should().Be("[{\"name\":\"Bronze\"}]");
        _ = updated.UpdatedAtUtc.Should().Be(explicitAt);
    }

    #endregion

    #region WorkspaceEventSettingsStore

    /// <summary>
    /// Verifies default clock construction, blank JSON defaulting, and update paths in <see cref="WorkspaceEventSettingsStore"/>.
    /// </summary>
    [Fact]
    [Trait("Member", "WorkspaceEventSettingsStore")]
    public async Task WorkspaceEventSettingsStore_WhenCreatingAndUpdating_NormalizesCategoriesJson()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        using TestSqliteContextFactory factory = new();
        (_, Guid workspaceId) = await factory.SeedWorkspaceAsync(ct);

        WorkspaceEventSettingsStore store = new(factory);
        WorkspaceEventSettings created = await store.UpsertAsync(new WorkspaceEventSettings
        {
            WorkspaceId = workspaceId,
            PreAirReviewCategoriesJson = "   ",
        }, ct);
        _ = created.PreAirReviewCategoriesJson.Should().Be("[]");

        WorkspaceEventSettings updatedBlank = await store.UpsertAsync(new WorkspaceEventSettings
        {
            WorkspaceId = workspaceId,
            GiftSubDebounceSeconds = 20,
            PreAirReviewCategoriesJson = "   ",
            AutoShoutoutOnRaidEnabled = true,
            AutoShoutoutMinRaidViewers = 5,
        }, ct);
        _ = updatedBlank.PreAirReviewCategoriesJson.Should().Be("[]");
        _ = updatedBlank.GiftSubDebounceSeconds.Should().Be(20);

        WorkspaceEventSettings updatedCustom = await store.UpsertAsync(new WorkspaceEventSettings
        {
            WorkspaceId = workspaceId,
            PreAirReviewCategoriesJson = "[\"raid\"]",
            LurkSuppressMentions = false,
            TriggerClipOnRaidShoutout = true,
        }, ct);
        _ = updatedCustom.PreAirReviewCategoriesJson.Should().Be("[\"raid\"]");
    }

    #endregion

    #region LoyaltyStoreRepository

    /// <summary>
    /// Verifies item insert/update by ID and slug, redemption creation defaults, single lookup, and zero-limit pagination in <see cref="LoyaltyStoreRepository"/>.
    /// </summary>
    [Fact]
    [Trait("Member", "LoyaltyStoreRepository")]
    public async Task LoyaltyStoreRepository_WhenExercisingItemUpdatesAndRedemptionQueries_HandlesAllPaths()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        using TestSqliteContextFactory factory = new();
        (_, Guid workspaceId) = await factory.SeedWorkspaceAsync(ct);

        LoyaltyStoreRepository repo = new(factory);
        DateTimeOffset now = new(2026, 8, 10, 12, 0, 0, TimeSpan.Zero);

        WorkspaceLoyaltyStoreItem created = await repo.UpsertItemAsync(new WorkspaceLoyaltyStoreItem
        {
            Id = Guid.Empty,
            WorkspaceId = workspaceId,
            Slug = "Hydrate",
            Title = "Hydrate!",
            Description = null!,
            RoutineJson = string.Empty,
            CostPoints = 100,
        }, ct);
        _ = created.RoutineJson.Should().Be("{}");

        WorkspaceLoyaltyStoreItem updatedById = await repo.UpsertItemAsync(new WorkspaceLoyaltyStoreItem
        {
            Id = created.Id,
            WorkspaceId = workspaceId,
            Slug = "hydrate",
            Title = "Hydrate Updated",
            Description = "Drink water",
            RoutineJson = "{\"msg\":\"drink\"}",
            CostPoints = 150,
            CreatedAtUtc = now,
            UpdatedAtUtc = now,
        }, ct);
        _ = updatedById.Title.Should().Be("Hydrate Updated");

        WorkspaceLoyaltyStoreItem updatedBySlug = await repo.UpsertItemAsync(new WorkspaceLoyaltyStoreItem
        {
            Id = Guid.Empty,
            WorkspaceId = workspaceId,
            Slug = "HYDRATE",
            Title = "Hydrate By Slug",
            Description = null!,
            RoutineJson = string.Empty,
            CostPoints = 200,
        }, ct);
        _ = updatedBySlug.Id.Should().Be(created.Id);
        _ = updatedBySlug.Title.Should().Be("Hydrate By Slug");

        WorkspaceLoyaltyRedemption redemption = await repo.CreateRedemptionAsync(new WorkspaceLoyaltyRedemption
        {
            Id = Guid.Empty,
            WorkspaceId = workspaceId,
            StoreItemId = created.Id,
            ItemSlug = null!,
            ItemTitle = null!,
            PlatformId = " Twitch ",
            PlatformUserId = " U1 ",
            RedeemerLogin = null!,
            RedeemerDisplayName = null!,
            CostPoints = 200,
            RedeemedAtUtc = default,
        }, ct);
        _ = (await repo.GetRedemptionByIdAsync(workspaceId, redemption.Id, ct)).Should().NotBeNull();
        _ = (await repo.GetRedemptionByIdAsync(workspaceId, Guid.CreateVersion7(), ct)).Should().BeNull();
        _ = (await repo.GetRedemptionsAsync(workspaceId, null, limit: 0, ct)).Should().BeEmpty();
    }

    #endregion

    #region EventReplayDeduplicationStore

    /// <summary>
    /// Verifies empty purge results and <see cref="DbUpdateException"/> race handling for unexpired and expired duplicate rows in <see cref="EventReplayDeduplicationStore"/>.
    /// </summary>
    [Fact]
    [Trait("Member", "EventReplayDeduplicationStore")]
    public async Task EventReplayDeduplicationStore_WhenHandlingEmptyPurgeAndUniqueRaces_HandlesAllPaths()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        using TestSqliteContextFactory factory = new();
        (_, Guid workspaceId) = await factory.SeedWorkspaceAsync(ct);
        DateTimeOffset now = new(2026, 8, 11, 12, 0, 0, TimeSpan.Zero);

        EventReplayDeduplicationStore store = new(factory);
        _ = (await store.PurgeExpiredAsync(now, ct)).Should().Be(0);

        ConflictInjectingSaveInterceptor raceInterceptor = new(factory.DatabasePath);
        using InterceptedSqliteContextFactory racedFactory = new(factory.DatabasePath, raceInterceptor);
        EventReplayDeduplicationStore racedStore = new(racedFactory);

        raceInterceptor.PendingAction = async innerCt =>
        {
            StreamActionsDbContext otherDb = factory.CreateDbContext();
            await using (otherDb.ConfigureAwait(false))
            {
                _ = otherDb.ProcessedPlatformEvents.Add(new ProcessedPlatformEvent
                {
                    Id = Guid.CreateVersion7(),
                    WorkspaceId = workspaceId,
                    PlatformId = "twitch",
                    MessageId = "msg-unexpired",
                    EventType = "sub",
                    ProcessedAtUtc = now,
                    ExpiresAtUtc = now.AddMinutes(10),
                });
                _ = await otherDb.SaveChangesAsync(innerCt).ConfigureAwait(false);
            }
        };
        _ = (await racedStore.TryRecordAsync(workspaceId, "twitch", "msg-unexpired", "sub", now, now.AddMinutes(10), ct))
            .Should().BeFalse();

        raceInterceptor.PendingAction = async innerCt =>
        {
            StreamActionsDbContext otherDb = factory.CreateDbContext();
            await using (otherDb.ConfigureAwait(false))
            {
                _ = otherDb.ProcessedPlatformEvents.Add(new ProcessedPlatformEvent
                {
                    Id = Guid.CreateVersion7(),
                    WorkspaceId = workspaceId,
                    PlatformId = "twitch",
                    MessageId = "msg-expired",
                    EventType = "sub",
                    ProcessedAtUtc = now.AddMinutes(-20),
                    ExpiresAtUtc = now.AddMinutes(-5),
                });
                _ = await otherDb.SaveChangesAsync(innerCt).ConfigureAwait(false);
            }
        };
        Func<Task> expiredRaceThrows = async () => _ = await racedStore.TryRecordAsync(
            workspaceId,
            "twitch",
            "msg-expired",
            "sub",
            now,
            now.AddMinutes(10),
            ct).ConfigureAwait(false);
        _ = await expiredRaceThrows.Should().ThrowAsync<DbUpdateException>();
    }

    #endregion

    #region WorkspaceScriptStore

    /// <summary>
    /// Verifies script listing, permanent-load query, ID/path lookup, command normalization, updates, deletion, and VFS path validation in <see cref="WorkspaceScriptStore"/>.
    /// </summary>
    [Fact]
    [Trait("Member", "WorkspaceScriptStore")]
    public async Task WorkspaceScriptStore_WhenExercisingCrudAndPathValidation_HandlesAllPaths()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        using TestSqliteContextFactory factory = new();
        (_, Guid workspaceId) = await factory.SeedWorkspaceAsync(ct);

        ServiceCollection cacheServices = new();
        _ = cacheServices.AddHybridCache();
        using ServiceProvider cacheSp = cacheServices.BuildServiceProvider();
        WorkspaceCacheService cacheService = new(cacheSp.GetRequiredService<HybridCache>());
        using InMemoryEventBus eventBus = new(NullLogger<InMemoryEventBus>.Instance);
        PermissionRegistry registry = new();
        PermissionStore permissionStore = new(factory, TimeProvider.System, eventBus, registry);
        WorkspaceCommandPermissionTracker tracker = new(factory, permissionStore, registry);
        WorkspaceScriptStore store = new(factory, cacheService, tracker);

        _ = (await store.GetByPathAsync(workspaceId, "   ", ct)).Should().BeNull();
        _ = (await store.DeleteAsync(workspaceId, Guid.CreateVersion7(), ct)).Should().BeFalse();

        Action emptyPath = static () => _ = WorkspaceScriptStore.NormalizeVfsPath("///");
        Action traversalPath = static () => _ = WorkspaceScriptStore.NormalizeVfsPath("scripts/../evil.js");
        _ = emptyPath.Should().Throw<ArgumentException>();
        _ = traversalPath.Should().Throw<ArgumentException>();

        WorkspaceScript created = await store.UpsertAsync(new WorkspaceScript
        {
            Id = Guid.Empty,
            WorkspaceId = workspaceId,
            Path = "Commands\\Hello.js",
            Code = "console.log('hi');",
            IsEnabled = true,
            IsPermanentlyLoaded = true,
            RegisteredCommands =
            [
                new ScriptCommandRegistration("   ", PlatformUserDesignations.Everyone),
                new ScriptCommandRegistration("hello", PlatformUserDesignations.Everyone, -5, -1),
                new ScriptCommandRegistration("HELLO", PlatformUserDesignations.Moderator),
            ],
        }, ct);

        _ = (await store.GetScriptsAsync(workspaceId, ct)).Should().ContainSingle();
        _ = (await store.GetPermanentlyLoadedScriptsAsync(ct)).Should().ContainSingle(s => s.Id == created.Id);
        _ = (await store.GetByIdAsync(workspaceId, created.Id, ct)).Should().NotBeNull();
        _ = (await store.GetByPathAsync(workspaceId, "commands/hello.js", ct)).Should().NotBeNull();

        created.Code = "console.log('v2');";
        created.RegisteredCommands = [new ScriptCommandRegistration("hello2", PlatformUserDesignations.Everyone)];
        WorkspaceScript updated = await store.UpsertAsync(created, ct);
        _ = updated.Code.Should().Be("console.log('v2');");
        _ = (await store.DeleteAsync(workspaceId, updated.Id, ct)).Should().BeTrue();
    }

    #endregion

    #region VerifierTokenStore

    /// <summary>
    /// Verifies empty-ID creation, blank-hash lookup, and missing-token rotation in <see cref="VerifierTokenStore"/>.
    /// </summary>
    [Fact]
    [Trait("Member", "VerifierTokenStore")]
    public async Task VerifierTokenStore_WhenExercisingEdgeBranches_HandlesAllPaths()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        using TestSqliteContextFactory factory = new();
        (_, Guid workspaceId) = await factory.SeedWorkspaceAsync(ct);

        VerifierTokenStore store = new(factory);
        WorkspaceVerifierToken created = await store.CreateAsync(new WorkspaceVerifierToken
        {
            Id = Guid.Empty,
            WorkspaceId = workspaceId,
            Name = "CLI Token",
            TokenHashSha256 = new string('1', 64),
            ScopesJson = "[]",
            CreatedAtUtc = DateTimeOffset.UtcNow,
        }, ct);
        _ = created.Id.Should().NotBeEmpty();
        _ = (await store.GetByHashAsync("   ", ct)).Should().BeNull();
        _ = (await store.RotateAsync(workspaceId, Guid.CreateVersion7(), new string('2', 64), null, ct)).Should().BeNull();
    }

    #endregion

    #region DatabasePluginRepositoryStore

    /// <summary>
    /// Verifies default clock construction, repository updates, fetch-state truncation, and trusted key updates in <see cref="DatabasePluginRepositoryStore"/>.
    /// </summary>
    [Fact]
    [Trait("Member", "DatabasePluginRepositoryStore")]
    public async Task DatabasePluginRepositoryStore_WhenExercisingUpdatesAndTruncation_HandlesAllPaths()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        using TestSqliteContextFactory factory = new();
        DatabasePluginRepositoryStore store = new(factory);
        DateTimeOffset fetchedAt = new(2026, 8, 12, 12, 0, 0, TimeSpan.Zero);

        await store.UpdateRepositoryFetchStateAsync("missing-repo", "etag", fetchedAt, "err", ct);

        await store.AddOrUpdateRepositoryAsync(new PluginRepositorySource("Official", "Official Repo", "https://plugins.example.com/index.json", true, false, null, null), ct);
        await store.AddOrUpdateRepositoryAsync(new PluginRepositorySource("official", "Official Repo V2", "https://plugins.example.com/v2.json", true, true, "etag-2", fetchedAt), ct);
        await store.UpdateRepositoryFetchStateAsync("official", "etag-3", fetchedAt.AddMinutes(5), new string('E', 1200), ct);

        IReadOnlyList<PluginRepositorySource> repos = await store.GetRepositoriesAsync(ct);
        _ = repos.Should().ContainSingle().Which.ETag.Should().Be("etag-3");

        await store.AddOrUpdateTrustedKeyAsync(new PluginTrustedKey("key-1", "pub-1", "ECDSA", "PEM-1", false, null, "initial"), ct);
        await store.AddOrUpdateTrustedKeyAsync(new PluginTrustedKey("key-1", "pub-2", "ML-DSA", "PEM-2", true, fetchedAt, "   "), ct);
        IReadOnlyList<PluginTrustedKey> keys = await store.GetTrustedKeysAsync(ct);
        _ = keys.Should().ContainSingle().Which.Notes.Should().BeNull();
    }

    #endregion

    #region DatabaseDatastoreReader

    /// <summary>
    /// Verifies SQLite row reading with UTF-8 and binary BLOB decoding, table filtering, invalid kind/filter guards, sanitized driver failures, and helper formatting in <see cref="DatabaseDatastoreReader"/>.
    /// </summary>
    [Fact]
    [Trait("Member", "DatabaseDatastoreReader")]
    public async Task DatabaseDatastoreReader_WhenExercisingSqliteProviderGuardsAndHelpers_HandlesAllPaths()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        string dbPath = Path.Combine(Path.GetTempPath(), $"sa-pb-reader-{Guid.NewGuid():N}.db");
        try
        {
            SqliteConnectionStringBuilder csb = new() { DataSource = dbPath, Pooling = false };
            SqliteConnection conn = new(csb.ToString());
            await using (conn.ConfigureAwait(false))
            {
                await conn.OpenAsync(ct);
                SqliteCommand cmd = conn.CreateCommand();
                await using (cmd.ConfigureAwait(false))
                {
                    cmd.CommandText = """
                        CREATE TABLE phantombot_settings (k TEXT, txt_utf8 BLOB, bin_raw BLOB, num INTEGER, flt REAL, empty_val TEXT);
                        CREATE TABLE other_table (x TEXT);
                        INSERT INTO phantombot_settings (k, txt_utf8, bin_raw, num, flt, empty_val) VALUES ($k, $u, $b, 42, 3.5, NULL);
                        """;
                    _ = cmd.Parameters.AddWithValue("$k", "greeting");
                    _ = cmd.Parameters.AddWithValue("$u", Encoding.UTF8.GetBytes("hello-utf8"));
                    _ = cmd.Parameters.AddWithValue("$b", new byte[] { 0xFF, 0xFE, 0x80 });
                    _ = await cmd.ExecuteNonQueryAsync(ct);
                }
            }

            DatabaseDatastoreReader reader = new();
            List<ImportedTableRow> rows = [];
            await foreach (ImportedTableRow row in reader.ReadTablesAsync(LiveDatabaseKind.Sqlite, dbPath, ["phantombot_settings"], ct))
            {
                rows.Add(row);
            }

            _ = rows.Should().ContainSingle();
            _ = rows[0].Values["txt_utf8"].Should().Be("hello-utf8");
            _ = rows[0].Values["bin_raw"].Should().Be(Convert.ToBase64String([0xFF, 0xFE, 0x80]));
            _ = rows[0].Values["num"].Should().Be("42");
            _ = rows[0].Values["empty_val"].Should().BeNull();

            Action invalidKind = () => _ = reader.ReadTablesAsync((LiveDatabaseKind)999, dbPath, null, ct);
            _ = invalidKind.Should().Throw<ArgumentOutOfRangeException>();

            // Exercise sanitized error handling for MySQL and PostgreSQL without connecting to live servers.
            Func<Task> invalidMySql = async () =>
            {
                await foreach (ImportedTableRow _ in reader.ReadTablesAsync(LiveDatabaseKind.MySql, "Server=127.0.0.1;Port=99999;Password=SuperSecretPassword;", null, ct).ConfigureAwait(false))
                {
                }
            };
            _ = (await invalidMySql.Should().ThrowAsync<InvalidOperationException>())
                .And.Message.Should().NotContain("SuperSecretPassword");

            Func<Task> invalidPostgres = async () =>
            {
                await foreach (ImportedTableRow _ in reader.ReadTablesAsync(LiveDatabaseKind.PostgreSql, "Host=127.0.0.1;Port=99999;Password=SuperSecretPassword;", null, ct).ConfigureAwait(false))
                {
                }
            };
            _ = (await invalidPostgres.Should().ThrowAsync<InvalidOperationException>())
                .And.Message.Should().NotContain("SuperSecretPassword");

            // Exercise OperationCanceledException propagation in OpenSanitizedAsync and FormatColumnValue/DiscoverTablesAsync/ReadSingleTableRowsAsync edge cases via reflection.
            using CancellationTokenSource canceled = new();
            await canceled.CancelAsync();
            Func<Task> canceledSqlite = async () =>
            {
                await foreach (ImportedTableRow _ in reader.ReadSqliteFileAsync(dbPath, null, canceled.Token).ConfigureAwait(false))
                {
                }
            };
            _ = await canceledSqlite.Should().ThrowAsync<OperationCanceledException>();

            MethodInfo formatMethod = typeof(DatabaseDatastoreReader).GetMethod("FormatColumnValue", BindingFlags.NonPublic | BindingFlags.Static)!;
            _ = formatMethod.Invoke(null, [true]).Should().Be("true");
            _ = formatMethod.Invoke(null, [false]).Should().Be("false");
            DateTime dt = new(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc);
            _ = formatMethod.Invoke(null, [dt]).Should().Be(dt.ToString("O", System.Globalization.CultureInfo.InvariantCulture));
            DateTimeOffset dto = new(2026, 1, 2, 3, 4, 5, TimeSpan.Zero);
            _ = formatMethod.Invoke(null, [dto]).Should().Be(dto.ToString("O", System.Globalization.CultureInfo.InvariantCulture));
            _ = formatMethod.Invoke(null, [12.5m]).Should().Be("12.5");
            _ = formatMethod.Invoke(null, [new NullStringObject()]).Should().Be(string.Empty);

            MethodInfo discoverMethod = typeof(DatabaseDatastoreReader).GetMethod("DiscoverTablesAsync", BindingFlags.NonPublic | BindingFlags.Static)!;
            using StubDbDataReader stubReader = new([DBNull.Value, "other_table", "phantombot_ok"]);
            using StubDbConnection dbNullConn = new(stubReader);
            ValueTask<List<string>> discoveredTask = (ValueTask<List<string>>)discoverMethod.Invoke(null, [dbNullConn, "SELECT 1;", null, "TestEngine", ct])!;
            _ = (await discoveredTask.ConfigureAwait(true)).Should().Equal("phantombot_ok");

            using StubDbConnection throwingConn = new(throwOnExecute: new InvalidOperationException("secret-leak"));
            Func<Task> discoverError = async () => _ = await ((ValueTask<List<string>>)discoverMethod.Invoke(null, [throwingConn, "SELECT 1;", null, "TestEngine", ct])!).ConfigureAwait(false);
            _ = (await discoverError.Should().ThrowAsync<InvalidOperationException>()).And.Message.Should().NotContain("secret-leak");

            using StubDbConnection cancelingConn = new(throwOnExecute: new OperationCanceledException(canceled.Token));
            Func<Task> discoverCancel = async () => _ = await ((ValueTask<List<string>>)discoverMethod.Invoke(null, [cancelingConn, "SELECT 1;", null, "TestEngine", canceled.Token])!).ConfigureAwait(false);
            _ = await discoverCancel.Should().ThrowAsync<OperationCanceledException>();

            MethodInfo readSingleMethod = typeof(DatabaseDatastoreReader).GetMethod("ReadSingleTableRowsAsync", BindingFlags.NonPublic | BindingFlags.Static)!;
            Func<Task> invalidTableRead = async () =>
            {
                IAsyncEnumerable<ImportedTableRow> stream = (IAsyncEnumerable<ImportedTableRow>)readSingleMethod.Invoke(null, [dbNullConn, "bad_table", "SELECT 1;", ct])!;
                await foreach (ImportedTableRow _ in stream.ConfigureAwait(false))
                {
                }
            };
            _ = await invalidTableRead.Should().ThrowAsync<ArgumentException>();
        }
        finally
        {
            if (File.Exists(dbPath))
            {
                File.Delete(dbPath);
            }
        }
    }

    #endregion

    #region ServiceCollectionExtensions

    /// <summary>
    /// Verifies all <see cref="DatabaseProvider"/> branches, forwarding context factory resolution, and missing connection string errors in <see cref="ServiceCollectionExtensions.AddStreamActionsDatabase"/>.
    /// </summary>
    [Fact]
    [Trait("Member", "AddStreamActionsDatabase")]
    public async Task AddStreamActionsDatabase_WhenConfiguredForEachProvider_RegistersFactoryOrThrows()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        string tempRoot = CreateTempDirectory("sa-di-cov");
        try
        {
            // SQLite with blank connection string (falls back to Paths:DataDir) and ForwardingDbContextFactory invocation.
            ServiceCollection sqliteDefaultServices = new();
            IConfiguration sqliteDefaultConfig = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["Bootstrap:Database:Provider"] = nameof(DatabaseProvider.Sqlite),
                    ["Bootstrap:Database:ConnectionString"] = "   ",
                    ["Bootstrap:Paths:DataDir"] = tempRoot,
                })
                .Build();
            _ = sqliteDefaultServices.AddStreamActionsDatabase(sqliteDefaultConfig);
            using (ServiceProvider sp = sqliteDefaultServices.BuildServiceProvider())
            {
                IDbContextFactory<StreamActionsDbContext> factory = sp.GetRequiredService<IDbContextFactory<StreamActionsDbContext>>();
                StreamActionsDbContext syncCtx = factory.CreateDbContext();
                await using (syncCtx.ConfigureAwait(true))
                {
                    StreamActionsDbContext asyncCtx = await factory.CreateDbContextAsync(ct).ConfigureAwait(true);
                    await using (asyncCtx.ConfigureAwait(true))
                    {
                        _ = syncCtx.Should().NotBeNull();
                        _ = asyncCtx.Should().NotBeNull();
                    }
                }
            }

            // Server providers with valid connection strings register without connecting.
            (DatabaseProvider Provider, string ConnectionString)[] serverProviders =
            [
                (DatabaseProvider.Postgres, "Host=localhost;Database=sa;Username=sa;Password=sa"),
                (DatabaseProvider.MySql, "Server=localhost;Database=sa;User=sa;Password=sa"),
                (DatabaseProvider.MariaDb, "Server=localhost;Database=sa;User=sa;Password=sa"),
                (DatabaseProvider.SqlServer, "Server=localhost;Database=sa;User Id=sa;Password=sa;TrustServerCertificate=True"),
            ];

            foreach ((DatabaseProvider provider, string connectionString) in serverProviders)
            {
                ServiceCollection services = new();
                IConfiguration config = new ConfigurationBuilder()
                    .AddInMemoryCollection(new Dictionary<string, string?>
                    {
                        ["Bootstrap:Database:Provider"] = provider.ToString(),
                        ["Bootstrap:Database:ConnectionString"] = connectionString,
                    })
                    .Build();
                _ = services.AddStreamActionsDatabase(config);
                using ServiceProvider sp = services.BuildServiceProvider();
                _ = sp.GetRequiredService<IDbContextFactory<StreamActionsDbContext>>().Should().NotBeNull();

                ServiceCollection missingServices = new();
                IConfiguration missingConfig = new ConfigurationBuilder()
                    .AddInMemoryCollection(new Dictionary<string, string?>
                    {
                        ["Bootstrap:Database:Provider"] = provider.ToString(),
                        ["Bootstrap:Database:ConnectionString"] = "   ",
                    })
                    .Build();
                Action missingConn = () => _ = missingServices.AddStreamActionsDatabase(missingConfig);
                _ = missingConn.Should().Throw<InvalidOperationException>();
            }

            ServiceCollection invalidServices = new();
            IConfiguration invalidConfig = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["Bootstrap:Database:Provider"] = "999",
                })
                .Build();
            Action unsupportedProvider = () => _ = invalidServices.AddStreamActionsDatabase(invalidConfig);
            _ = unsupportedProvider.Should().Throw<InvalidOperationException>();
        }
        finally
        {
            TryDeleteDirectory(tempRoot);
        }
    }

    #endregion

    #region JsonValueConverters

    /// <summary>
    /// Verifies dictionary serialization, blank/null deserialization, ordinal equality branches, order-independent hashing, and snapshotting in <see cref="JsonValueConverters"/>.
    /// </summary>
    [Fact]
    [Trait("Member", "JsonValueConverters")]
    public void JsonValueConverters_WhenConvertingAndComparingDictionaries_HandlesAllEdgeCases()
    {
        Func<Dictionary<string, string>, string> toProvider = JsonValueConverters.StringDictionaryConverter.ConvertToProviderTyped;
        Func<string, Dictionary<string, string>> fromProvider = JsonValueConverters.StringDictionaryConverter.ConvertFromProviderTyped;

        Dictionary<string, string> sampleA = new(StringComparer.Ordinal) { ["b"] = "2", ["a"] = "1" };
        Dictionary<string, string> sampleB = new(StringComparer.Ordinal) { ["a"] = "1", ["b"] = "2" };
        Dictionary<string, string> sampleDiffVal = new(StringComparer.Ordinal) { ["a"] = "1", ["b"] = "9" };
        Dictionary<string, string> sampleDiffCount = new(StringComparer.Ordinal) { ["a"] = "1" };

        string json = toProvider(sampleA);
        _ = fromProvider(json).Should().BeEquivalentTo(sampleA);
        _ = fromProvider("   ").Should().BeEmpty();
        _ = fromProvider("null").Should().BeEmpty();

        _ = JsonValueConverters.StringDictionaryComparer.Snapshot(sampleA).Should().NotBeSameAs(sampleA).And.BeEquivalentTo(sampleA);
        _ = JsonValueConverters.StringDictionaryComparer.GetHashCode(sampleA)
            .Should().Be(JsonValueConverters.StringDictionaryComparer.GetHashCode(sampleB));
        _ = JsonValueConverters.StringDictionaryComparer.Equals(sampleA, sampleA).Should().BeTrue();
        _ = JsonValueConverters.StringDictionaryComparer.Equals(null, null).Should().BeTrue();
        _ = JsonValueConverters.StringDictionaryComparer.Equals(sampleA, null).Should().BeFalse();
        _ = JsonValueConverters.StringDictionaryComparer.Equals(null, sampleA).Should().BeFalse();
        _ = JsonValueConverters.StringDictionaryComparer.Equals(sampleA, sampleDiffCount).Should().BeFalse();
        _ = JsonValueConverters.StringDictionaryComparer.Equals(sampleA, sampleDiffVal).Should().BeFalse();
        _ = JsonValueConverters.StringDictionaryComparer.Equals(sampleA, sampleB).Should().BeTrue();
    }

    #endregion

    /// <summary>
    /// Creates an isolated temporary directory path.
    /// </summary>
    /// <param name="prefix">Directory name prefix.</param>
    /// <returns>The created directory path.</returns>
    private static string CreateTempDirectory(string prefix)
    {
        string path = Path.Combine(Path.GetTempPath(), $"{prefix}-{Guid.NewGuid():N}");
        _ = Directory.CreateDirectory(path);
        return path;
    }

    /// <summary>
    /// Deletes a temporary directory on a best-effort basis.
    /// </summary>
    /// <param name="path">Directory path to delete.</param>
    private static void TryDeleteDirectory(string path)
    {
        try
        {
            if (Directory.Exists(path))
            {
                Directory.Delete(path, recursive: true);
            }
        }
        catch (IOException)
        {
        }
    }

    /// <summary>
    /// Creates a <see cref="LocalFileSystemMediaBlobStore"/> rooted at <paramref name="tempRoot"/>.
    /// </summary>
    /// <param name="tempRoot">Temporary root directory.</param>
    /// <returns>The configured blob store.</returns>
    private static LocalFileSystemMediaBlobStore CreateBlobStore(string tempRoot) =>
        new(Options.Create(new BootstrapOptions
        {
            Paths = new PathBootstrapOptions { DataDir = tempRoot },
        }));

    /// <summary>
    /// Builds a valid PNG header payload with the specified total length and dimensions.
    /// </summary>
    /// <param name="totalLength">Total byte length (&gt;= 32).</param>
    /// <param name="width">Image width in IHDR.</param>
    /// <param name="height">Image height in IHDR.</param>
    /// <returns>The PNG payload bytes.</returns>
    private static byte[] CreatePngPayload(int totalLength, uint width, uint height)
    {
        byte[] bytes = new byte[totalLength];
        byte[] sig = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];
        sig.CopyTo(bytes, 0);
        BinaryPrimitives.WriteUInt32BigEndian(bytes.AsSpan(8, 4), 13);
        "IHDR"u8.CopyTo(bytes.AsSpan(12, 4));
        BinaryPrimitives.WriteUInt32BigEndian(bytes.AsSpan(16, 4), width);
        BinaryPrimitives.WriteUInt32BigEndian(bytes.AsSpan(20, 4), height);
        return bytes;
    }

    /// <summary>
    /// No-op overlay media reference tracker used by offline media service tests.
    /// </summary>
    private sealed class NoOpOverlayMediaReferenceTracker : IOverlayMediaReferenceTracker
    {
        /// <inheritdoc />
        public ValueTask<IReadOnlyList<OverlayMediaReference>> GetReferencingOverlaysAsync(
            Guid workspaceId,
            Guid mediaAssetId,
            CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<OverlayMediaReference>>([]);
    }

    /// <summary>
    /// Event bus implementation whose <see cref="PublishAsync{TEvent}"/> always throws to test fault isolation.
    /// </summary>
    private sealed class ThrowingEventBus : IEventBus
    {
        /// <inheritdoc />
        public IDisposable Subscribe<TEvent>(Func<TEvent, CancellationToken, ValueTask> handler)
            where TEvent : class => NoopSubscription.Instance;

        /// <inheritdoc />
        public ValueTask PublishAsync<TEvent>(TEvent eventData, CancellationToken cancellationToken = default)
            where TEvent : class => throw new InvalidOperationException("Simulated event bus failure.");

        /// <summary>
        /// No-op disposable subscription token.
        /// </summary>
        private sealed class NoopSubscription : IDisposable
        {
            /// <summary>
            /// Shared singleton instance.
            /// </summary>
            public static NoopSubscription Instance { get; } = new();

            /// <inheritdoc />
            public void Dispose()
            {
            }
        }
    }

    /// <summary>
    /// Save-changes interceptor that injects a one-shot conflicting write prior to saving to deterministically trigger <see cref="DbUpdateException"/> recovery branches.
    /// </summary>
    /// <param name="databasePath">Path to the shared SQLite test database file.</param>
    private sealed class ConflictInjectingSaveInterceptor(string databasePath) : SaveChangesInterceptor
    {
        /// <summary>
        /// Gets the shared SQLite database path (kept for diagnostics).
        /// </summary>
        public string DatabasePath { get; } = databasePath;

        /// <summary>
        /// Gets or sets a one-shot callback invoked once before the next save operation.
        /// </summary>
        public Func<CancellationToken, Task>? PendingAction { get; set; }

        /// <inheritdoc />
        public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData,
            InterceptionResult<int> result,
            CancellationToken cancellationToken = default)
        {
            Func<CancellationToken, Task>? action = this.PendingAction;
            this.PendingAction = null;
            if (action is not null)
            {
                await action(cancellationToken).ConfigureAwait(false);
            }

            return result;
        }
    }

    /// <summary>
    /// SQLite context factory pointing at an existing database file with an additional EF Core interceptor attached.
    /// </summary>
    private sealed class InterceptedSqliteContextFactory : IDbContextFactory<StreamActionsDbContext>, IDisposable
    {
        /// <summary>
        /// Configured options with the extra interceptor.
        /// </summary>
        private readonly DbContextOptions<StreamActionsDbContext> _options;

        /// <summary>
        /// Initializes a new instance of the <see cref="InterceptedSqliteContextFactory"/> class.
        /// </summary>
        /// <param name="databasePath">Path to the existing SQLite database file.</param>
        /// <param name="interceptor">Interceptor attached to created contexts.</param>
        public InterceptedSqliteContextFactory(string databasePath, IInterceptor interceptor)
        {
            SqliteConnectionStringBuilder csb = new() { DataSource = databasePath, Pooling = false };
            DbContextOptionsBuilder<StreamActionsDbContext> builder = new();
            _ = StreamActionsDbContext.ConfigureDefaultOptions(builder)
                .UseSqlite(csb.ConnectionString)
                .AddInterceptors(new SqliteConnectionInterceptor(), interceptor);
            this._options = builder.Options;
        }

        /// <inheritdoc />
        public StreamActionsDbContext CreateDbContext() => new(this._options);

        /// <inheritdoc />
        public void Dispose()
        {
        }
    }

    /// <summary>
    /// Test helper object whose <see cref="ToString"/> returns <see langword="null"/>.
    /// </summary>
    private sealed class NullStringObject
    {
        /// <inheritdoc />
        public override string? ToString() => null;
    }

    /// <summary>
    /// Minimal ADO.NET connection stub used to test private table-discovery branches offline.
    /// </summary>
    /// <param name="reader">Optional reader returned by commands.</param>
    /// <param name="throwOnExecute">Optional exception thrown by command execution.</param>
    private sealed class StubDbConnection(DbDataReader? reader = null, Exception? throwOnExecute = null) : DbConnection
    {
        /// <inheritdoc />
        [AllowNull]
        public override string ConnectionString { get; set; } = string.Empty;

        /// <inheritdoc />
        public override string Database => "stub";

        /// <inheritdoc />
        public override string DataSource => "stub";

        /// <inheritdoc />
        public override string ServerVersion => "1.0";

        /// <inheritdoc />
        public override ConnectionState State => ConnectionState.Open;

        /// <inheritdoc />
        public override void ChangeDatabase(string databaseName)
        {
        }

        /// <inheritdoc />
        public override void Close()
        {
        }

        /// <inheritdoc />
        public override void Open()
        {
        }

        /// <inheritdoc />
        protected override DbTransaction BeginDbTransaction(IsolationLevel isolationLevel) => throw new NotSupportedException();

        /// <inheritdoc />
        protected override DbCommand CreateDbCommand() => new StubDbCommand(reader, throwOnExecute);
    }

    /// <summary>
    /// Minimal ADO.NET command stub returning a preset <see cref="DbDataReader"/> or throwing a preset exception.
    /// </summary>
    /// <param name="reader">Optional preset reader.</param>
    /// <param name="throwOnExecute">Optional preset exception.</param>
    private sealed class StubDbCommand(DbDataReader? reader, Exception? throwOnExecute) : DbCommand
    {
        /// <inheritdoc />
        [AllowNull]
        public override string CommandText { get; set; } = string.Empty;

        /// <inheritdoc />
        public override int CommandTimeout { get; set; }

        /// <inheritdoc />
        public override CommandType CommandType { get; set; }

        /// <inheritdoc />
        public override bool DesignTimeVisible { get; set; }

        /// <inheritdoc />
        public override UpdateRowSource UpdatedRowSource { get; set; }

        /// <inheritdoc />
        protected override DbConnection? DbConnection { get; set; }

        /// <inheritdoc />
        protected override DbParameterCollection DbParameterCollection => throw new NotSupportedException();

        /// <inheritdoc />
        protected override DbTransaction? DbTransaction { get; set; }

        /// <inheritdoc />
        public override void Cancel()
        {
        }

        /// <inheritdoc />
        public override int ExecuteNonQuery() => throw new NotSupportedException();

        /// <inheritdoc />
        public override object? ExecuteScalar() => throw new NotSupportedException();

        /// <inheritdoc />
        public override void Prepare()
        {
        }

        /// <inheritdoc />
        protected override DbParameter CreateDbParameter() => throw new NotSupportedException();

        /// <inheritdoc />
        protected override DbDataReader ExecuteDbDataReader(CommandBehavior behavior) =>
            throwOnExecute is not null ? throw throwOnExecute : reader ?? throw new InvalidOperationException("No reader configured.");
    }

    /// <summary>
    /// Single-column ADO.NET data reader stub yielding configured cell values.
    /// </summary>
    /// <param name="values">Values yielded sequentially for column 0.</param>
    private sealed class StubDbDataReader(IReadOnlyList<object> values) : DbDataReader
    {
        /// <summary>
        /// Current zero-based row index.
        /// </summary>
        private int _index = -1;

        /// <inheritdoc />
        public override int FieldCount => 1;

        /// <inheritdoc />
        public override int Depth => 0;

        /// <inheritdoc />
        public override bool HasRows => values.Count > 0;

        /// <inheritdoc />
        public override bool IsClosed => false;

        /// <inheritdoc />
        public override int RecordsAffected => -1;

        /// <inheritdoc />
        public override object this[int ordinal] => this.GetValue(ordinal);

        /// <inheritdoc />
        public override object this[string name] => this.GetValue(0);

        /// <inheritdoc />
        public override bool GetBoolean(int ordinal) => (bool)values[this._index];

        /// <inheritdoc />
        public override byte GetByte(int ordinal) => (byte)values[this._index];

        /// <inheritdoc />
        public override long GetBytes(int ordinal, long dataOffset, byte[]? buffer, int bufferOffset, int length) => throw new NotSupportedException();

        /// <inheritdoc />
        public override char GetChar(int ordinal) => (char)values[this._index];

        /// <inheritdoc />
        public override long GetChars(int ordinal, long dataOffset, char[]? buffer, int bufferOffset, int length) => throw new NotSupportedException();

        /// <inheritdoc />
        public override string GetDataTypeName(int ordinal) => "TEXT";

        /// <inheritdoc />
        public override DateTime GetDateTime(int ordinal) => (DateTime)values[this._index];

        /// <inheritdoc />
        public override decimal GetDecimal(int ordinal) => (decimal)values[this._index];

        /// <inheritdoc />
        public override double GetDouble(int ordinal) => (double)values[this._index];

        /// <inheritdoc />
        public override Type GetFieldType(int ordinal) => typeof(string);

        /// <inheritdoc />
        public override float GetFloat(int ordinal) => (float)values[this._index];

        /// <inheritdoc />
        public override Guid GetGuid(int ordinal) => (Guid)values[this._index];

        /// <inheritdoc />
        public override short GetInt16(int ordinal) => (short)values[this._index];

        /// <inheritdoc />
        public override int GetInt32(int ordinal) => (int)values[this._index];

        /// <inheritdoc />
        public override long GetInt64(int ordinal) => (long)values[this._index];

        /// <inheritdoc />
        public override string GetName(int ordinal) => "name";

        /// <inheritdoc />
        public override int GetOrdinal(string name) => 0;

        /// <inheritdoc />
        public override string GetString(int ordinal) => (string)values[this._index];

        /// <inheritdoc />
        public override object GetValue(int ordinal) => values[this._index];

        /// <inheritdoc />
        public override int GetValues(object[] valuesArray)
        {
            valuesArray[0] = values[this._index];
            return 1;
        }

        /// <inheritdoc />
        public override bool IsDBNull(int ordinal) => values[this._index] is DBNull;

        /// <inheritdoc />
        public override bool NextResult() => false;

        /// <inheritdoc />
        public override bool Read() => ++this._index < values.Count;

        /// <inheritdoc />
        public override System.Collections.IEnumerator GetEnumerator() => values.GetEnumerator();
    }
}
