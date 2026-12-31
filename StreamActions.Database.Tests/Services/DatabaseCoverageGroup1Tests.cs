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
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using StreamActions.Core.Configuration;
using StreamActions.Core.Engagement;
using StreamActions.Core.Entities.Features;
using StreamActions.Core.Entities.Permissions;
using StreamActions.Core.Entities.Workspaces;
using StreamActions.Core.Loyalty;
using StreamActions.Core.Moderation;
using StreamActions.Core.Overlays;
using StreamActions.Core.Queues;
using StreamActions.Core.Workspaces;
using StreamActions.Database.Services;
using System.Data.Common;
using Xunit;

namespace StreamActions.Database.Tests.Services;

/// <summary>
/// Deterministic offline SQLite tests closing remaining line and branch coverage gaps across
/// <see cref="DatabaseMigrationService"/>, <see cref="DatabaseAnnouncementQueueService"/>,
/// <see cref="RaffleStore"/>, <see cref="ViewerQueueStore"/>, <see cref="PollStore"/>,
/// <see cref="WorkspaceOverlayService"/>, and <see cref="ViewerLoyaltyStore"/>.
/// </summary>
public sealed class DatabaseCoverageGroup1Tests
{
    #region CreateSqlitePreMigrationBackupAsync

    /// <summary>
    /// Verifies that <see cref="DatabaseMigrationService.CreateSqlitePreMigrationBackupAsync"/> validates arguments,
    /// sanitizes invalid filename characters, escapes single quotes in the destination directory, and creates a readable SQLite snapshot.
    /// </summary>
    [Fact]
    [Trait("Member", "CreateSqlitePreMigrationBackupAsync")]
    public async Task CreateSqlitePreMigrationBackupAsync_WhenValidTargetWithInvalidChars_SanitizesNameAndCreatesBackup()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using TestSqliteContextFactory factory = new();
        (_, Guid workspaceId) = await factory.SeedWorkspaceAsync(ct);

        string tempRoot = CreateTempDirectory("sa-mig-backup-'quoted'");
        try
        {
            char invalidChar = Path.GetInvalidFileNameChars().First(static c => c != '\0');
            string rawTarget = $"2026{invalidChar}InitSchema";

            await using StreamActionsDbContext db = factory.CreateDbContext();
            string backupPath = await DatabaseMigrationService.CreateSqlitePreMigrationBackupAsync(db, rawTarget, tempRoot, ct);

            _ = Path.GetFileName(backupPath).Should().Be("streamactions.pre-migration-2026_InitSchema.db");
            _ = File.Exists(backupPath).Should().BeTrue();

            SqliteConnectionStringBuilder verifyBuilder = new()
            {
                DataSource = backupPath,
                Mode = SqliteOpenMode.ReadOnly,
                Pooling = false,
            };
            SqliteConnection verifyConnection = new(verifyBuilder.ConnectionString);
            await using (verifyConnection.ConfigureAwait(false))
            {
                await verifyConnection.OpenAsync(ct);
                SqliteCommand command = verifyConnection.CreateCommand();
                await using (command.ConfigureAwait(false))
                {
                    command.CommandText = "SELECT COUNT(*) FROM workspaces WHERE id = $id;";
                    _ = command.Parameters.AddWithValue("$id", workspaceId.ToString().ToUpperInvariant());
                    long count = Convert.ToInt64(await command.ExecuteScalarAsync(ct), System.Globalization.CultureInfo.InvariantCulture);
                    _ = count.Should().Be(1L);
                }
            }

            Func<Task> nullDb = async () => _ = await DatabaseMigrationService.CreateSqlitePreMigrationBackupAsync(null!, "Init", tempRoot, ct).ConfigureAwait(false);
            Func<Task> blankTarget = async () => _ = await DatabaseMigrationService.CreateSqlitePreMigrationBackupAsync(db, "   ", tempRoot, ct).ConfigureAwait(false);
            Func<Task> blankDir = async () => _ = await DatabaseMigrationService.CreateSqlitePreMigrationBackupAsync(db, "Init", "   ", ct).ConfigureAwait(false);

            _ = await nullDb.Should().ThrowAsync<ArgumentNullException>();
            _ = await blankTarget.Should().ThrowAsync<ArgumentException>();
            _ = await blankDir.Should().ThrowAsync<ArgumentException>();
        }
        finally
        {
            TryDeleteDirectory(tempRoot);
        }
    }

    #endregion

    #region AcquireAdvisoryLockAsync

    /// <summary>
    /// Verifies that <see cref="DatabaseMigrationService.AcquireAdvisoryLockAsync"/> and
    /// <see cref="DatabaseMigrationService.ReleaseAdvisoryLockAsync"/> handle SQLite no-ops,
    /// issue expected SQL for server providers, and reject null contexts or unknown providers.
    /// </summary>
    [Fact]
    [Trait("Member", "AcquireAdvisoryLockAsync")]
    public async Task AcquireAdvisoryLockAsync_AndRelease_CoversAllProvidersAndGuards()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        SuppressingNonQueryInterceptor interceptor = new();
        SqliteConnection connection = new("Data Source=:memory:");
        await using (connection.ConfigureAwait(false))
        {
            await connection.OpenAsync(ct);

            DbContextOptions<StreamActionsDbContext> options = (DbContextOptions<StreamActionsDbContext>)StreamActionsDbContext.ConfigureDefaultOptions(new DbContextOptionsBuilder<StreamActionsDbContext>())
                .UseSqlite(connection)
                .AddInterceptors(interceptor)
                .Options;

            StreamActionsDbContext db = new(options);
            await using (db.ConfigureAwait(false))
            {
                // SQLite is a no-op for both acquire and release.
                await DatabaseMigrationService.AcquireAdvisoryLockAsync(db, DatabaseProvider.Sqlite, ct);
                await DatabaseMigrationService.ReleaseAdvisoryLockAsync(db, DatabaseProvider.Sqlite, ct);
                _ = interceptor.CapturedSql.Should().BeEmpty();

                // Server providers emit the expected advisory lock SQL.
                await DatabaseMigrationService.AcquireAdvisoryLockAsync(db, DatabaseProvider.Postgres, ct);
                await DatabaseMigrationService.ReleaseAdvisoryLockAsync(db, DatabaseProvider.Postgres, ct);
                await DatabaseMigrationService.AcquireAdvisoryLockAsync(db, DatabaseProvider.MySql, ct);
                await DatabaseMigrationService.ReleaseAdvisoryLockAsync(db, DatabaseProvider.MySql, ct);
                await DatabaseMigrationService.AcquireAdvisoryLockAsync(db, DatabaseProvider.MariaDb, ct);
                await DatabaseMigrationService.ReleaseAdvisoryLockAsync(db, DatabaseProvider.MariaDb, ct);
                await DatabaseMigrationService.AcquireAdvisoryLockAsync(db, DatabaseProvider.SqlServer, ct);
                await DatabaseMigrationService.ReleaseAdvisoryLockAsync(db, DatabaseProvider.SqlServer, ct);

                _ = interceptor.CapturedSql.Should().Equal(
                    "SELECT pg_advisory_lock(8472910452839104);",
                    "SELECT pg_advisory_unlock(8472910452839104);",
                    "SELECT GET_LOCK('streamactions_migration_lock', 30);",
                    "SELECT RELEASE_LOCK('streamactions_migration_lock');",
                    "SELECT GET_LOCK('streamactions_migration_lock', 30);",
                    "SELECT RELEASE_LOCK('streamactions_migration_lock');",
                    "EXEC sp_getapplock @Resource = 'streamactions_migration_lock', @LockMode = 'Exclusive', @LockOwner = 'Session', @LockTimeout = 30000;",
                    "EXEC sp_releaseapplock @Resource = 'streamactions_migration_lock', @LockOwner = 'Session';");

                Func<Task> nullAcquire = async () => await DatabaseMigrationService.AcquireAdvisoryLockAsync(null!, DatabaseProvider.Sqlite, ct).ConfigureAwait(false);
                Func<Task> nullRelease = async () => await DatabaseMigrationService.ReleaseAdvisoryLockAsync(null!, DatabaseProvider.Sqlite, ct).ConfigureAwait(false);
                Func<Task> invalidAcquire = async () => await DatabaseMigrationService.AcquireAdvisoryLockAsync(db, (DatabaseProvider)999, ct).ConfigureAwait(false);
                Func<Task> invalidRelease = async () => await DatabaseMigrationService.ReleaseAdvisoryLockAsync(db, (DatabaseProvider)999, ct).ConfigureAwait(false);

                _ = await nullAcquire.Should().ThrowAsync<ArgumentNullException>();
                _ = await nullRelease.Should().ThrowAsync<ArgumentNullException>();
                _ = await invalidAcquire.Should().ThrowAsync<ArgumentOutOfRangeException>();
                _ = await invalidRelease.Should().ThrowAsync<ArgumentOutOfRangeException>();
            }
        }
    }

    #endregion

    #region DatabaseAnnouncementQueueService

    /// <summary>
    /// Verifies policy retrieval defaults and channel-policy filtering excluding follow-scope hold rows.
    /// </summary>
    [Fact]
    [Trait("Member", "GetChannelPoliciesAsync")]
    public async Task GetWorkspaceAndChannelPolicies_ReturnsDefaultsThenConfiguredPoliciesWithoutFollowScopeRows()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        DateTimeOffset t0 = new(2026, 9, 1, 12, 0, 0, TimeSpan.Zero);
        FakeTimeProvider fakeTime = new(t0);
        using TestSqliteContextFactory factory = new();
        (_, Guid workspaceId) = await factory.SeedWorkspaceAsync(ct);

        using DatabaseAnnouncementQueueService service = new(factory, timeProvider: fakeTime);

        // No rows yet -> default policy snapshots and TTS unmuted.
        AnnouncementQueuePolicy defaultPolicy = await service.GetWorkspacePolicyAsync(workspaceId, ct);
        _ = defaultPolicy.WorkspaceId.Should().Be(workspaceId);
        IReadOnlyList<AnnouncementQueuePolicy> initialChannels = await service.GetChannelPoliciesAsync(workspaceId, ct);
        _ = initialChannels.Should().ContainSingle(p => p.WorkspaceId == workspaceId);
        _ = (await service.IsTtsMutedAsync(workspaceId, ct)).Should().BeFalse();

        // Configure default policy, secondary channel policy, and a follow-scoped hold row.
        await service.ConfigureWorkspacePolicyAsync(
            new AnnouncementQueuePolicy(
                workspaceId,
                DefaultChatSyncMode: AnnouncementChatSyncMode.OverlayOnly,
                PreAirReviewEnabled: true,
                PreAirReviewDelaySeconds: 15,
                PreAirReviewCategories: ["resub"],
                PerCategoryReviewDelaySeconds: new Dictionary<string, int> { ["cheer"] = 45 },
                MaxQueuedItemsPerWorkspace: 50,
                MaxModerationHeldItemsPerWorkspace: 20,
                InterAlertDelayMs: 250,
                OverflowPolicy: AnnouncementOverflowPolicy.CoalesceSummary,
                ItemTtlSeconds: 600),
            ct);
        await service.ConfigureWorkspacePolicyAsync(
            new AnnouncementQueuePolicy(workspaceId, ChannelName: "  ALT-CHANNEL ", InterAlertDelayMs: 100),
            ct);
        await service.SetHoldReasonAsync(workspaceId, QueuePauseReason.BurstShield, AnnouncementHoldScope.FollowAlerts, "alt-channel", ct);

        AnnouncementQueuePolicy loadedDefault = await service.GetWorkspacePolicyAsync(workspaceId, ct);
        _ = loadedDefault.DefaultChatSyncMode.Should().Be(AnnouncementChatSyncMode.OverlayOnly);
        _ = loadedDefault.PreAirReviewCategories.Should().Equal("resub");
        _ = loadedDefault.PerCategoryReviewDelaySeconds.Should().ContainKey("cheer").WhoseValue.Should().Be(45);

        IReadOnlyList<AnnouncementQueuePolicy> channelPolicies = await service.GetChannelPoliciesAsync(workspaceId, ct);
        _ = channelPolicies.Select(static p => p.ChannelName).Should().Equal("alt-channel", "default");

        // Double dispose is a safe no-op.
        service.Dispose();
    }

    /// <summary>
    /// Verifies no-op pause reasons, manual pause clearing with null/past timestamps, channel-scoped holds,
    /// and offline/online state creation on a brand-new workspace.
    /// </summary>
    [Fact]
    [Trait("Member", "SetManualPauseUntilAsync")]
    public async Task HoldAndOfflineEdgeCases_NoOpReasonsManualPauseClearAndInitialOfflineStates_WorkCorrectly()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        DateTimeOffset t0 = new(2026, 9, 2, 12, 0, 0, TimeSpan.Zero);
        FakeTimeProvider fakeTime = new(t0);
        using TestSqliteContextFactory factory = new();
        (_, Guid wsOnlineFirst) = await factory.SeedWorkspaceAsync(ct);
        (_, Guid wsOfflineFirst) = await factory.SeedWorkspaceAsync(ct);

        using DatabaseAnnouncementQueueService service = new(factory, timeProvider: fakeTime);

        // NotifyStreamOnlineAsync and NotifyStreamOfflineAsync on empty workspaces create default state rows.
        await service.NotifyStreamOnlineAsync(wsOnlineFirst, ct);
        await service.NotifyStreamOfflineAsync(wsOfflineFirst, postStreamGracePeriodMinutes: 5, ct);

        // None hold reasons are no-ops.
        await service.SetHoldReasonAsync(wsOnlineFirst, QueuePauseReason.None, cancellationToken: ct);
        await service.ClearHoldReasonAsync(wsOnlineFirst, QueuePauseReason.None, cancellationToken: ct);
        _ = (await service.GetActiveHoldReasonsAsync(wsOnlineFirst, cancellationToken: ct)).Should().Be(QueuePauseReason.None);

        // Manual pause with channel scope: set future, repeat same value (no-op), clear via past, then set and clear via null.
        await service.SetManualPauseUntilAsync(wsOnlineFirst, t0.AddMinutes(10), "subchannel", ct);
        await service.SetManualPauseUntilAsync(wsOnlineFirst, t0.AddMinutes(10), "subchannel", ct);
        _ = (await service.GetActiveHoldReasonsAsync(wsOnlineFirst, AnnouncementHoldScope.Channel, "subchannel", ct))
            .Should().Be(QueuePauseReason.Manual);
        _ = (await service.GetActiveHoldReasonsAsync(wsOnlineFirst, AnnouncementHoldScope.FollowAlerts, "subchannel", ct))
            .Should().Be(QueuePauseReason.Manual);

        await service.SetManualPauseUntilAsync(wsOnlineFirst, t0.AddSeconds(-1), "subchannel", ct);
        _ = (await service.GetActiveHoldReasonsAsync(wsOnlineFirst, AnnouncementHoldScope.Channel, "subchannel", ct))
            .Should().Be(QueuePauseReason.None);

        await service.SetManualPauseUntilAsync(wsOnlineFirst, t0.AddMinutes(5), cancellationToken: ct);
        await service.SetManualPauseUntilAsync(wsOnlineFirst, resumeAtUtc: null, cancellationToken: ct);
        _ = (await service.GetActiveHoldReasonsAsync(wsOnlineFirst, cancellationToken: ct)).Should().Be(QueuePauseReason.None);

        // Clearing a hold also triggers pending item expiration transitions.
        await service.ConfigureWorkspacePolicyAsync(new AnnouncementQueuePolicy(wsOnlineFirst, ItemTtlSeconds: 10), ct);
        await service.SetManualPauseUntilAsync(wsOnlineFirst, t0.AddMinutes(5), cancellationToken: ct);
        AnnouncementEnqueueResult expiring = await service.EnqueueAsync(
            new AnnouncementEnqueueRequest(wsOnlineFirst, "twitch", "ch1", "follow", OverlayMessage: "Expires"),
            ct);
        fakeTime.Advance(TimeSpan.FromSeconds(15));
        await service.ClearHoldReasonAsync(wsOnlineFirst, QueuePauseReason.Manual, cancellationToken: ct);
        _ = (await service.GetItemsAsync(wsOnlineFirst, AnnouncementItemStatus.Expired, ct))
            .Should().ContainSingle(x => x.ItemId == expiring.ItemId);

        // Enqueue on AutoDiscardImmediately while offline drops immediately; offline held item past grace expires immediately.
        await service.ConfigureWorkspacePolicyAsync(
            new AnnouncementQueuePolicy(wsOfflineFirst, StreamOfflinePolicy: StreamOfflinePolicy.AutoDiscardImmediately),
            ct);
        AnnouncementEnqueueResult autoDiscarded = await service.EnqueueAsync(
            new AnnouncementEnqueueRequest(wsOfflineFirst, "twitch", "ch1", "follow", OverlayMessage: "Dropped offline"),
            ct);
        _ = autoDiscarded.WasDropped.Should().BeTrue();
        _ = autoDiscarded.Status.Should().Be(AnnouncementItemStatus.Dropped);

        fakeTime.Advance(TimeSpan.FromMinutes(10));
        AnnouncementEnqueueResult expiredHeld = await service.EnqueueAsync(
            new AnnouncementEnqueueRequest(wsOfflineFirst, "twitch", "ch1", "cheer", OverlayMessage: "Late held", IsModerationHeld: true),
            ct);
        _ = expiredHeld.Status.Should().Be(AnnouncementItemStatus.Expired);
    }

    /// <summary>
    /// Verifies scoped <see cref="IModerationService"/> resolution, metadata lookup, moderation-screened bypass,
    /// test alert rejection under non-manual hold, <see cref="AnnouncementOverflowPolicy.CoalesceSummary"/> with coupled chat
    /// and non-follow overflow, active quota eviction by held items, and review delay mismatch helpers.
    /// </summary>
    [Fact]
    [Trait("Member", "EnqueueAsync")]
    public async Task EnqueueAsync_ScopedModerationMetadataCoalesceAndActiveQuotaEviction_CoversRemainingBranches()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        DateTimeOffset t0 = new(2026, 9, 3, 12, 0, 0, TimeSpan.Zero);
        FakeTimeProvider fakeTime = new(t0);
        using TestSqliteContextFactory factory = new();
        (_, Guid wsId) = await factory.SeedWorkspaceAsync(ct);

        Guid matchedRuleId = Guid.CreateVersion7();
        using ServiceProvider scopedProvider = new ServiceCollection()
            .AddScoped<IModerationService>(_ => new ConfigurableModerationService(matchedRuleId))
            .BuildServiceProvider();

        using DatabaseAnnouncementQueueService service = new(
            factory,
            scopeFactory: scopedProvider.GetRequiredService<IServiceScopeFactory>(),
            timeProvider: fakeTime);

        await service.ConfigureWorkspacePolicyAsync(
            new AnnouncementQueuePolicy(
                wsId,
                PreAirReviewEnabled: true,
                PreAirReviewDelaySeconds: 30,
                PreAirReviewCategories: [],
                PerCategoryReviewDelaySeconds: new Dictionary<string, int> { ["special"] = 20 },
                MaxQueuedItemsPerWorkspace: 2,
                MaxModerationHeldItemsPerWorkspace: 5,
                OverflowPolicy: AnnouncementOverflowPolicy.CoalesceSummary,
                InterAlertDelayMs: 0),
            ct);

        // Non-manual hold blocks test alerts even when BypassManualPauseOnTest is true.
        await service.SetHoldReasonAsync(wsId, QueuePauseReason.SceneRule, cancellationToken: ct);
        AnnouncementEnqueueResult blockedTest = await service.EnqueueAsync(
            new AnnouncementEnqueueRequest(wsId, "twitch", "ch1", "follow", OverlayMessage: "Blocked test", IsTest: true, BypassManualPauseOnTest: true),
            ct);
        _ = blockedTest.WasDropped.Should().BeTrue();
        _ = blockedTest.Status.Should().Be(AnnouncementItemStatus.Dropped);

        // Already-screened metadata skips scoped moderation service.
        AnnouncementEnqueueResult screenedFollow = await service.EnqueueAsync(
            new AnnouncementEnqueueRequest(
                wsId,
                "twitch",
                "ch1",
                "follow",
                ActorDisplayName: "blocked_name",
                OverlayMessage: "Screened follow",
                ChatMessageText: "Screened follow chat",
                ChannelName: "alt",
                Metadata: new Dictionary<string, string>
                {
                    ["moderation_screened"] = "true",
                    ["GAMECATEGORY"] = "Chess",
                }),
            ct);
        _ = screenedFollow.Status.Should().Be(AnnouncementItemStatus.Queued);

        // Second follow fills capacity (MaxQueuedItemsPerWorkspace = 2).
        _ = await service.EnqueueAsync(
            new AnnouncementEnqueueRequest(wsId, "twitch", "ch1", "follow", OverlayMessage: "Follow 2", ChatMessageText: "Follow 2 chat"),
            ct);

        // Non-follow ("raid" -> priority 2) triggers CoalesceSummary merging the two queued follows including coupled chat JSON.
        AnnouncementEnqueueResult raid = await service.EnqueueAsync(
            new AnnouncementEnqueueRequest(
                wsId,
                "twitch",
                "ch1",
                "raid",
                OverlayMessage: "Raid!",
                Metadata: new Dictionary<string, string> { ["categoryName"] = "Chess", ["title"] = "Live" }),
            ct);
        _ = raid.Status.Should().Be(AnnouncementItemStatus.Queued);

        IReadOnlyList<AnnouncementQueueItem> queuedAfterRaid = await service.GetItemsAsync(wsId, AnnouncementItemStatus.Queued, ct);
        _ = queuedAfterRaid.Should().Contain(static x => x.OverlayMessage == "2 new follows");

        // Follow arriving while queue is full coalesces again and parses existing coalesced_count metadata.
        AnnouncementEnqueueResult coalescedAgain = await service.EnqueueAsync(
            new AnnouncementEnqueueRequest(wsId, "twitch", "ch1", "follow", OverlayMessage: "Follow 3"),
            ct);
        _ = coalescedAgain.Item!.OverlayMessage.Should().Be("3 new follows");

        // Held item evaluated via IServiceScopeFactory -> IModerationService with MatchedRuleName = null and FilterCategory = null.
        // Also exercises EnforceTotalActiveQuota evicting queued items when queue is full.
        AnnouncementEnqueueResult held = await service.EnqueueAsync(
            new AnnouncementEnqueueRequest(
                wsId,
                "twitch",
                "ch1",
                "cheer",
                ActorDisplayName: "blocked_viewer",
                OverlayMessage: "Held cheer",
                Metadata: new Dictionary<string, string> { ["categoryName"] = "Chess", ["TITLE"] = "Stream" }),
            ct);
        _ = held.Status.Should().Be(AnnouncementItemStatus.HeldForModeration);
        _ = held.Item!.MatchedModerationRule.Should().Be(matchedRuleId.ToString("D"));
        _ = held.Item.ModerationFilterCategory.Should().BeNull();

        // Fill capacity solely with PendingReview items, then enqueue clean item -> TryMakeRoomForCleanItem returns false and drops incoming.
        _ = await service.ClearQueuedAsync(wsId, ct);
        _ = await service.EnqueueAsync(new AnnouncementEnqueueRequest(wsId, "twitch", "ch1", "special", OverlayMessage: "Rev 1"), ct);
        AnnouncementEnqueueResult droppedOverflow = await service.EnqueueAsync(new AnnouncementEnqueueRequest(wsId, "twitch", "ch1", "bits", OverlayMessage: "Overflow bits"), ct);
        _ = droppedOverflow.WasDropped.Should().BeTrue();
        _ = droppedOverflow.Status.Should().Be(AnnouncementItemStatus.Dropped);
    }

    /// <summary>
    /// Verifies <see cref="DatabaseAnnouncementQueueService.ReorderItemAsync"/>, <see cref="DatabaseAnnouncementQueueService.PlayNextNowAsync"/>,
    /// <see cref="DatabaseAnnouncementQueueService.ReplayItemAsync"/>, <see cref="DatabaseAnnouncementQueueService.SkipCurrentAsync"/>,
    /// <see cref="DatabaseAnnouncementQueueService.AcknowledgePlaybackCompletedAsync"/>, <see cref="DatabaseAnnouncementQueueService.HandleMidPlaybackHiddenAsync"/>,
    /// <see cref="DatabaseAnnouncementQueueService.ApproveItemWithAuditAsync"/>, and <see cref="DatabaseAnnouncementQueueService.RejectItemWithAuditAsync"/> edge cases.
    /// </summary>
    [Fact]
    [Trait("Member", "ReorderItemAsync")]
    public async Task QueueOperations_ReorderPlayNextStripRedactionAndNotFoundGuards_WorkCorrectly()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        DateTimeOffset t0 = new(2026, 9, 4, 12, 0, 0, TimeSpan.Zero);
        FakeTimeProvider fakeTime = new(t0);
        using TestSqliteContextFactory factory = new();
        (_, Guid wsId) = await factory.SeedWorkspaceAsync(ct);

        RecordingOverlay overlay = new();
        RecordingChat chat = new();
        AuditLogService auditLogService = new(factory, timeProvider: fakeTime);
        using DatabaseAnnouncementQueueService service = new(
            factory,
            overlay,
            chat,
            auditLogService: auditLogService,
            timeProvider: fakeTime);

        await service.ConfigureWorkspacePolicyAsync(
            new AnnouncementQueuePolicy(
                wsId,
                PreAirReviewEnabled: true,
                PreAirReviewDelaySeconds: 60,
                PreAirReviewCategories: ["resub"],
                InterAlertDelayMs: 0),
            ct);

        // Not-found guards on empty queue.
        Guid unknownId = Guid.CreateVersion7();
        _ = (await service.SkipCurrentAsync(wsId, ct)).Should().BeFalse();
        _ = (await service.ReorderItemAsync(wsId, unknownId, 0, ct)).Should().BeFalse();
        _ = (await service.PlayNextNowAsync(wsId, unknownId, ct)).Should().BeFalse();
        _ = (await service.ReplayItemAsync(wsId, unknownId, ct)).Should().BeFalse();
        _ = (await service.AcknowledgePlaybackCompletedAsync(wsId, unknownId, ct)).Should().BeFalse();
        _ = (await service.ApproveItemWithAuditAsync(wsId, unknownId, cancellationToken: ct)).Should().BeFalse();
        _ = (await service.RejectItemWithAuditAsync(wsId, unknownId, cancellationToken: ct)).Should().BeFalse();

        // Pause and enqueue 3 items, then force equal SortOrder on two rows to exercise tie-breaking bump.
        await service.SetHoldReasonAsync(wsId, QueuePauseReason.Manual, cancellationToken: ct);
        AnnouncementEnqueueResult q1 = await service.EnqueueAsync(new AnnouncementEnqueueRequest(wsId, "twitch", "ch1", "follow", OverlayMessage: "Q1"), ct);
        AnnouncementEnqueueResult q2 = await service.EnqueueAsync(new AnnouncementEnqueueRequest(wsId, "twitch", "ch1", "follow", OverlayMessage: "Q2"), ct);
        AnnouncementEnqueueResult q3 = await service.EnqueueAsync(new AnnouncementEnqueueRequest(wsId, "twitch", "ch1", "follow", OverlayMessage: "Q3"), ct);

        await using (StreamActionsDbContext rawDb = factory.CreateDbContext())
        {
            List<WorkspaceAnnouncementQueueItem> rows = await rawDb.WorkspaceAnnouncementQueueItems
                .AsTracking()
                .Where(x => x.WorkspaceId == wsId)
                .ToListAsync(ct);
            foreach (WorkspaceAnnouncementQueueItem row in rows)
            {
                row.SortOrder = 10;
            }

            _ = await rawDb.SaveChangesAsync(ct);
        }

        // Same-index reorder is a true no-op; moving q3 to index 0 normalizes strictly increasing SortOrder.
        _ = (await service.ReorderItemAsync(wsId, q1.ItemId, 0, ct)).Should().BeTrue();
        _ = (await service.ReorderItemAsync(wsId, q3.ItemId, 0, ct)).Should().BeTrue();
        _ = (await service.GetItemsAsync(wsId, AnnouncementItemStatus.Queued, ct))
            .Select(static x => x.ItemId)
            .Should().Equal(q3.ItemId, q1.ItemId, q2.ItemId);

        // PlayNextNowAsync starts q3, then q1 preempts q3 as Completed.
        _ = (await service.PlayNextNowAsync(wsId, q3.ItemId, ct)).Should().BeTrue();
        _ = (await service.PlayNextNowAsync(wsId, q1.ItemId, ct)).Should().BeTrue();
        _ = (await service.GetItemsAsync(wsId, AnnouncementItemStatus.Completed, ct))
            .Should().ContainSingle(x => x.ItemId == q3.ItemId);

        // HandleMidPlaybackHiddenAsync ignores items targeting a different overlay ID.
        Guid targetOverlay = Guid.CreateVersion7();
        Guid otherOverlay = Guid.CreateVersion7();
        AnnouncementEnqueueResult targeted = await service.EnqueueAsync(
            new AnnouncementEnqueueRequest(wsId, "twitch", "other-ch", "sub", OverlayMessage: "Targeted", TargetOverlayIds: [targetOverlay]),
            ct);
        _ = (await service.PlayNextNowAsync(wsId, targeted.ItemId, ct)).Should().BeTrue();
        _ = (await service.HandleMidPlaybackHiddenAsync(wsId, otherOverlay, ct)).Should().Be(0);

        // ApproveItemWithAuditAsync stripping empty viewer text, full-match text, and coupled chat text.
        await service.ClearHoldReasonAsync(wsId, QueuePauseReason.Manual, cancellationToken: ct);
        AnnouncementEnqueueResult blankViewer = await service.EnqueueAsync(
            new AnnouncementEnqueueRequest(wsId, "twitch", "ch1", "resub", ViewerMessageText: "   ", OverlayMessage: "Base only"),
            ct);
        AnnouncementEnqueueResult exactChat = await service.EnqueueAsync(
            new AnnouncementEnqueueRequest(wsId, "twitch", "ch1", "resub", ViewerMessageText: "secret", OverlayMessage: "secret", ChatMessageText: "secret"),
            ct);
        AnnouncementEnqueueResult nullOverlay = await service.EnqueueAsync(
            new AnnouncementEnqueueRequest(wsId, "twitch", "ch1", "resub", ViewerMessageText: "secret", OverlayMessage: null, ChatMessageText: "chat only"),
            ct);
        _ = (await service.ApproveItemWithAuditAsync(wsId, blankViewer.ItemId, stripViewerMessage: true, moderatorDisplayName: "ChatMod", cancellationToken: ct)).Should().BeTrue();
        _ = (await service.ApproveItemWithAuditAsync(wsId, exactChat.ItemId, stripViewerMessage: true, cancellationToken: ct)).Should().BeTrue();
        _ = (await service.ApproveItemWithAuditAsync(wsId, nullOverlay.ItemId, stripViewerMessage: true, cancellationToken: ct)).Should().BeTrue();

        // Exercise DropLowestPriority with a default-priority category ("custom_event" -> rank 2).
        await service.ConfigureWorkspacePolicyAsync(
            new AnnouncementQueuePolicy(wsId, MaxQueuedItemsPerWorkspace: 1, OverflowPolicy: AnnouncementOverflowPolicy.DropLowestPriority),
            ct);
        await service.SetHoldReasonAsync(wsId, QueuePauseReason.Manual, cancellationToken: ct);
        _ = await service.EnqueueAsync(new AnnouncementEnqueueRequest(wsId, "twitch", "ch1", "custom_event", OverlayMessage: "Custom 1"), ct);
        _ = await service.EnqueueAsync(new AnnouncementEnqueueRequest(wsId, "twitch", "ch1", "custom_event", OverlayMessage: "Custom 2"), ct);

        IReadOnlyList<WorkspaceAuditLog> audits = await auditLogService.GetRecentAsync(wsId, 10, ct);
        _ = audits.Should().Contain(static a => a.Source == AuditSource.ChatCommand && a.ActorDisplayName == "ChatMod");
        _ = audits.Should().Contain(static a => a.Source == AuditSource.System && a.ActorDisplayName == "System");
    }

    /// <summary>
    /// Verifies that dispatch failures are isolated and logged while caller-requested cancellation propagates
    /// across immediate chat, overlay alert file/text, and coupled chat dispatch paths.
    /// </summary>
    [Fact]
    [Trait("Member", "EnqueueAsync")]
    public async Task ExecuteDispatchesAsync_LogsNonFatalErrorsAndPropagatesCancellation()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        DateTimeOffset t0 = new(2026, 9, 5, 12, 0, 0, TimeSpan.Zero);
        FakeTimeProvider fakeTime = new(t0);
        using TestSqliteContextFactory factory = new();
        (_, Guid wsId) = await factory.SeedWorkspaceAsync(ct);

        ThrowingOverlay overlay = new();
        ThrowingChat chat = new();
        using DatabaseAnnouncementQueueService service = new(factory, overlay, chat, logger: NullLogger<DatabaseAnnouncementQueueService>.Instance, timeProvider: fakeTime);
        await service.ConfigureWorkspacePolicyAsync(new AnnouncementQueuePolicy(wsId, InterAlertDelayMs: 0), ct);

        // Non-fatal exceptions in immediate chat, overlay file dispatch, and coupled chat are logged and isolated.
        AnnouncementEnqueueResult fileRes = await service.EnqueueAsync(
            new AnnouncementEnqueueRequest(wsId, "twitch", "ch1", "sub", OverlayFile: "alert.webm", OverlayMessage: "Sub!", ChatMessageText: "Sub chat"),
            ct);
        _ = fileRes.DispatchedImmediately.Should().BeTrue();

        AnnouncementEnqueueResult immRes = await service.EnqueueAsync(
            new AnnouncementEnqueueRequest(wsId, "twitch", "ch1", "follow", OverlayMessage: "Follow!", ChatMessageText: "Follow chat", ChatSyncMode: AnnouncementChatSyncMode.OverlayOnly),
            ct);
        _ = immRes.Status.Should().Be(AnnouncementItemStatus.Queued);

        // Caller cancellation inside immediate chat dispatcher propagates OperationCanceledException.
        using (CancellationTokenSource cts = CancellationTokenSource.CreateLinkedTokenSource(ct))
        {
            chat.CancelOnCall = cts;
            overlay.CancelOnCall = null;
            Func<Task> cancelChatAct = async () => _ = await service.EnqueueAsync(
                new AnnouncementEnqueueRequest(wsId, "twitch", "ch2", "follow", OverlayMessage: "C1", ChatMessageText: "Cancel me", ChatSyncMode: AnnouncementChatSyncMode.OverlayOnly, ChannelName: "ch2"),
                cts.Token).ConfigureAwait(false);
            _ = await cancelChatAct.Should().ThrowAsync<OperationCanceledException>();
        }

        // Caller cancellation inside overlay dispatcher propagates OperationCanceledException.
        using (CancellationTokenSource cts = CancellationTokenSource.CreateLinkedTokenSource(ct))
        {
            chat.CancelOnCall = null;
            overlay.CancelOnCall = cts;
            Func<Task> cancelOverlayAct = async () => _ = await service.EnqueueAsync(
                new AnnouncementEnqueueRequest(wsId, "twitch", "ch3", "sub", OverlayFile: "x.webm", OverlayMessage: "Cancel overlay", ChannelName: "ch3"),
                cts.Token).ConfigureAwait(false);
            _ = await cancelOverlayAct.Should().ThrowAsync<OperationCanceledException>();
        }

        // Caller cancellation inside coupled chat dispatcher propagates OperationCanceledException.
        using (CancellationTokenSource cts = CancellationTokenSource.CreateLinkedTokenSource(ct))
        {
            overlay.CancelOnCall = null;
            chat.CancelOnCall = cts;
            Func<Task> cancelCoupledAct = async () => _ = await service.EnqueueAsync(
                new AnnouncementEnqueueRequest(wsId, "twitch", "ch4", "sub", OverlayMessage: "Coupled", ChatMessageText: "Cancel coupled", ChatSyncMode: AnnouncementChatSyncMode.Coupled, ChannelName: "ch4"),
                cts.Token).ConfigureAwait(false);
            _ = await cancelCoupledAct.Should().ThrowAsync<OperationCanceledException>();
        }
    }

    #endregion

    #region RaffleStore

    /// <summary>
    /// Verifies remaining <see cref="RaffleStore"/> queries, auto-ID generation, update paths,
    /// winner listing, batch entry updates, and guard branches.
    /// </summary>
    [Fact]
    [Trait("Member", "RaffleStore")]
    public async Task RaffleStore_SlugListCountSetPrimaryUpdateAndWinnerHistory_CoverRemainingBranches()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using TestSqliteContextFactory factory = new();
        (_, Guid wsId) = await factory.SeedWorkspaceAsync(ct);
        (_, Guid otherWsId) = await factory.SeedWorkspaceAsync(ct);
        RaffleStore store = new(factory);
        DateTimeOffset t0 = new(2026, 9, 10, 12, 0, 0, TimeSpan.Zero);

        _ = (await store.GetPrimaryActiveAsync(wsId, cancellationToken: ct)).Should().BeNull();
        _ = (await store.GetBySlugAsync(wsId, "missing", cancellationToken: ct)).Should().BeNull();
        _ = (await store.SetPrimaryAsync(wsId, Guid.CreateVersion7(), t0, ct)).Should().BeNull();
        _ = (await store.DeleteRaffleAsync(wsId, Guid.CreateVersion7(), ct)).Should().BeFalse();
        _ = (await store.RecordWinnerClaimAsync(wsId, Guid.CreateVersion7(), t0, "twitch", "hi", ct)).Should().Be((false, null));
        _ = (await store.GetActiveWinnerWatchesAsync(Guid.Empty, Guid.CreateVersion7(), t0, ct)).Should().BeEmpty();
        _ = (await store.HasActiveEntryAsync(wsId, Guid.Empty, " ", " ", ct)).Should().BeFalse();
        await store.UpdateEntriesAsync([], ct);

        Func<Task> blankSlugAct = async () => _ = await store.GetBySlugAsync(wsId, "   ", cancellationToken: ct).ConfigureAwait(false);
        _ = await blankSlugAct.Should().ThrowAsync<ArgumentException>();

        // Upsert with Guid.Empty auto-generates an ID; Draft with IsPrimary does not conflict.
        WorkspaceRaffle created = await store.UpsertRaffleAsync(new WorkspaceRaffle
        {
            Id = Guid.Empty,
            WorkspaceId = wsId,
            Title = "First Raffle",
            Slug = "first-raffle",
            IsPrimary = true,
            Status = EngagementInstanceStatus.Open,
            CreatedAtUtc = t0,
            UpdatedAtUtc = t0,
        }, ct);
        _ = created.Id.Should().NotBeEmpty();

        WorkspaceRaffle draft = await store.UpsertRaffleAsync(new WorkspaceRaffle
        {
            Id = Guid.Empty,
            WorkspaceId = wsId,
            Title = "Draft Raffle",
            Slug = "draft-raffle",
            IsPrimary = true,
            Status = EngagementInstanceStatus.Draft,
            CreatedAtUtc = t0.AddSeconds(5),
            UpdatedAtUtc = t0.AddSeconds(5),
        }, ct);
        WorkspaceRaffle closed = await store.UpsertRaffleAsync(new WorkspaceRaffle
        {
            Id = Guid.Empty,
            WorkspaceId = wsId,
            Title = "Closed Raffle",
            Slug = "closed-raffle",
            Status = EngagementInstanceStatus.Closed,
            CreatedAtUtc = t0.AddSeconds(10),
            UpdatedAtUtc = t0.AddSeconds(10),
        }, ct);
        _ = await store.UpsertRaffleAsync(new WorkspaceRaffle
        {
            Id = Guid.Empty,
            WorkspaceId = otherWsId,
            Title = "Other WS Raffle",
            Slug = "other-raffle",
            Status = EngagementInstanceStatus.Open,
            CreatedAtUtc = t0,
            UpdatedAtUtc = t0,
        }, ct);

        // Update existing raffle via CopyRaffleProperties.
        created.Title = "First Raffle Updated";
        created.Status = EngagementInstanceStatus.Locked;
        created.UpdatedAtUtc = t0.AddMinutes(1);
        WorkspaceRaffle updated = await store.UpsertRaffleAsync(created, ct);
        _ = updated.Title.Should().Be("First Raffle Updated");

        _ = (await store.GetBySlugAsync(wsId, "  FIRST-RAFFLE ", includeDetails: false, ct))!.Id.Should().Be(created.Id);
        _ = (await store.GetExistingSlugsAsync(wsId, ct)).Should().BeEquivalentTo(["first-raffle", "draft-raffle", "closed-raffle"]);
        _ = (await store.CountActiveAsync(wsId, ct)).Should().Be(1);
        _ = (await store.ListByWorkspaceAsync(wsId, includeClosed: true, includeDetails: true, ct)).Should().HaveCount(3);
        _ = (await store.ListByWorkspaceAsync(wsId, includeClosed: false, includeDetails: false, ct)).Select(static r => r.Id).Should().NotContain(closed.Id);

        // SetPrimaryAsync demotes previous active primary.
        WorkspaceRaffle? promoted = await store.SetPrimaryAsync(wsId, draft.Id, t0.AddMinutes(2), ct);
        _ = promoted!.IsPrimary.Should().BeTrue();
        _ = (await store.GetByIdAsync(wsId, created.Id, includeDetails: false, ct))!.IsPrimary.Should().BeFalse();

        // UpsertEntryAsync auto-generates ID, updates existing entry, and UpdateEntriesAsync batch-updates.
        Guid viewerId = Guid.CreateVersion7();
        WorkspaceRaffleEntry entry = await store.UpsertEntryAsync(new WorkspaceRaffleEntry
        {
            Id = Guid.Empty,
            WorkspaceId = wsId,
            RaffleId = created.Id,
            ViewerProfileId = viewerId,
            PlatformId = "twitch",
            PlatformUserId = "u1",
            DisplayName = "V1",
            PurchasedEntries = 1,
            EffectiveTickets = 1,
            EnteredAtUtc = t0,
            UpdatedAtUtc = t0,
        }, ct);
        entry.BonusEntries = 2;
        entry.EffectiveTickets = 3;
        entry.UpdatedAtUtc = t0.AddMinutes(3);
        WorkspaceRaffleEntry updatedEntry = await store.UpsertEntryAsync(entry, ct);
        _ = updatedEntry.EffectiveTickets.Should().Be(3);

        updatedEntry.PointsRefunded = true;
        await store.UpdateEntriesAsync([updatedEntry, new WorkspaceRaffleEntry { Id = Guid.CreateVersion7() }], ct);
        _ = (await store.HasActiveEntryAsync(wsId, Guid.Empty, " TWITCH ", " U1 ", ct)).Should().BeTrue();

        // AddWinnerAsync with Guid.Empty ID, null updatedAtUtc, and unknown removal ID.
        WorkspaceRaffleWinner w1 = await store.AddWinnerAsync(new WorkspaceRaffleWinner
        {
            Id = Guid.Empty,
            WorkspaceId = wsId,
            RaffleId = created.Id,
            ViewerProfileId = viewerId,
            PlatformId = "twitch",
            PlatformUserId = "u1",
            DisplayName = "V1",
            DrawSequence = 1,
            DrawnAtUtc = t0.AddMinutes(4),
        }, removeEntryIdFromPool: Guid.CreateVersion7(), updatedAtUtc: null, ct);
        WorkspaceRaffleWinner w2 = await store.AddWinnerAsync(new WorkspaceRaffleWinner
        {
            Id = Guid.Empty,
            WorkspaceId = wsId,
            RaffleId = created.Id,
            ViewerProfileId = Guid.CreateVersion7(),
            PlatformId = "twitch",
            PlatformUserId = "u2",
            DisplayName = "V2",
            DrawSequence = 2,
            DrawnAtUtc = t0.AddMinutes(5),
        }, removeEntryIdFromPool: null, updatedAtUtc: null, ct);

        IReadOnlyList<WorkspaceRaffleWinner> winners = await store.ListWinnersByWorkspaceAsync(wsId, ct);
        _ = winners.Select(static w => w.Id).Should().Equal(w2.Id, w1.Id);
    }

    #endregion

    #region ViewerQueueStore

    /// <summary>
    /// Verifies remaining <see cref="ViewerQueueStore"/> CRUD, slug queries, primary promotion,
    /// entry updates, auto-activation candidates, and guard branches.
    /// </summary>
    [Fact]
    [Trait("Member", "ViewerQueueStore")]
    public async Task ViewerQueueStore_SlugListCountSetPrimaryEntriesAndAutoActivate_CoverRemainingBranches()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using TestSqliteContextFactory factory = new();
        (_, Guid wsId) = await factory.SeedWorkspaceAsync(ct);
        ViewerQueueStore store = new(factory);
        DateTimeOffset t0 = new(2026, 9, 11, 12, 0, 0, TimeSpan.Zero);

        _ = (await store.GetByIdAsync(wsId, Guid.CreateVersion7(), includeEntries: false, ct)).Should().BeNull();
        _ = (await store.GetBySlugAsync(wsId, "missing", cancellationToken: ct)).Should().BeNull();
        _ = (await store.GetPrimaryActiveAsync(wsId, includeEntries: true, ct)).Should().BeNull();
        _ = (await store.SetPrimaryAsync(wsId, Guid.CreateVersion7(), t0, ct)).Should().BeNull();
        _ = (await store.HasActiveWaitingEntryAsync(wsId, Guid.Empty, " ", " ", ct)).Should().BeFalse();
        await store.UpdateEntriesAsync([], ct);

        Func<Task> blankSlugAct = async () => _ = await store.GetBySlugAsync(wsId, " ", cancellationToken: ct).ConfigureAwait(false);
        _ = await blankSlugAct.Should().ThrowAsync<ArgumentException>();

        WorkspaceViewerQueue q1 = await store.UpsertQueueAsync(new WorkspaceViewerQueue
        {
            Id = Guid.Empty,
            WorkspaceId = wsId,
            Title = "Main Queue",
            Slug = "main-queue",
            IsPrimary = true,
            Status = EngagementInstanceStatus.Open,
            CreatedAtUtc = t0,
            UpdatedAtUtc = t0,
        }, ct);
        WorkspaceViewerQueue qAuto = await store.UpsertQueueAsync(new WorkspaceViewerQueue
        {
            Id = Guid.Empty,
            WorkspaceId = wsId,
            Title = "Category Queue",
            Slug = "category-queue",
            IsPrimary = true,
            Status = EngagementInstanceStatus.Draft,
            AutoActivateOnCategoryMatch = true,
            BoundGameCategory = "Chess",
            NormalizedBoundGameCategory = "chess",
            CreatedAtUtc = t0.AddSeconds(5),
            UpdatedAtUtc = t0.AddSeconds(5),
        }, ct);
        WorkspaceViewerQueue qClosed = await store.UpsertQueueAsync(new WorkspaceViewerQueue
        {
            Id = Guid.Empty,
            WorkspaceId = wsId,
            Title = "Closed Queue",
            Slug = "closed-queue",
            Status = EngagementInstanceStatus.Closed,
            CreatedAtUtc = t0.AddSeconds(10),
            UpdatedAtUtc = t0.AddSeconds(10),
        }, ct);

        // Update existing queue via CopyQueueProperties.
        q1.Title = "Main Queue Renamed";
        q1.UpdatedAtUtc = t0.AddMinutes(1);
        WorkspaceViewerQueue q1Updated = await store.UpsertQueueAsync(q1, ct);
        _ = q1Updated.Title.Should().Be("Main Queue Renamed");

        _ = (await store.GetBySlugAsync(wsId, "MAIN-QUEUE", includeEntries: true, ct))!.Id.Should().Be(q1.Id);
        _ = (await store.GetBySlugAsync(wsId, "main-queue", includeEntries: false, ct))!.Id.Should().Be(q1.Id);
        _ = (await store.GetExistingSlugsAsync(wsId, ct)).Should().BeEquivalentTo(["main-queue", "category-queue", "closed-queue"]);
        _ = (await store.CountActiveAsync(wsId, ct)).Should().Be(1);
        _ = (await store.ListByWorkspaceAsync(wsId, includeClosed: true, includeEntries: true, ct)).Should().HaveCount(3);
        _ = (await store.ListByWorkspaceAsync(wsId, includeClosed: false, includeEntries: false, ct)).Select(static q => q.Id).Should().NotContain(qClosed.Id);
        _ = (await store.GetAutoActivateCandidatesAsync(wsId, ct)).Should().ContainSingle(q => q.Id == qAuto.Id);

        WorkspaceViewerQueue? promoted = await store.SetPrimaryAsync(wsId, qAuto.Id, t0.AddMinutes(2), ct);
        _ = promoted!.IsPrimary.Should().BeTrue();
        _ = (await store.GetByIdAsync(wsId, q1.Id, includeEntries: false, ct))!.IsPrimary.Should().BeFalse();

        // AddEntryAsync with Guid.Empty, UpdateEntryAsync (found + missing), UpdateEntriesAsync.
        WorkspaceViewerQueueEntry entry = await store.AddEntryAsync(new WorkspaceViewerQueueEntry
        {
            Id = Guid.Empty,
            WorkspaceId = wsId,
            QueueId = q1.Id,
            PlatformId = "twitch",
            PlatformUserId = "u1",
            DisplayName = "Player1",
            Position = 1,
            Status = ViewerQueueEntryStatus.Waiting,
            JoinedAtUtc = t0,
            UpdatedAtUtc = t0,
        }, ct);
        entry.Note = "Updated note";
        entry.Position = 3;
        entry.PointsRefunded = true;
        WorkspaceViewerQueueEntry updatedEntry = await store.UpdateEntryAsync(entry, ct);
        _ = updatedEntry.Note.Should().Be("Updated note");

        updatedEntry.Status = ViewerQueueEntryStatus.Picked;
        updatedEntry.PickedAtUtc = t0.AddMinutes(3);
        await store.UpdateEntriesAsync([updatedEntry, new WorkspaceViewerQueueEntry { Id = Guid.CreateVersion7() }], ct);

        WorkspaceViewerQueue? reloaded = await store.GetByIdAsync(wsId, q1.Id, includeEntries: true, ct);
        _ = reloaded!.Entries.Should().ContainSingle(static e => e.Status == ViewerQueueEntryStatus.Picked);

        Func<Task> missingEntryAct = async () => _ = await store.UpdateEntryAsync(new WorkspaceViewerQueueEntry
        {
            Id = Guid.CreateVersion7(),
            QueueId = q1.Id,
        }, ct).ConfigureAwait(false);
        _ = await missingEntryAct.Should().ThrowAsync<InvalidOperationException>();
    }

    #endregion

    #region PollStore

    /// <summary>
    /// Verifies remaining <see cref="PollStore"/> queries, auto-ID generation, option synchronization
    /// with stale-vote cleanup, primary promotion, vote replacement edge cases, and guard branches.
    /// </summary>
    [Fact]
    [Trait("Member", "PollStore")]
    public async Task PollStore_SlugListCountSetPrimaryAndOptionSync_CoverRemainingBranches()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using TestSqliteContextFactory factory = new();
        (_, Guid wsId) = await factory.SeedWorkspaceAsync(ct);
        PollStore store = new(factory);
        DateTimeOffset t0 = new(2026, 9, 12, 12, 0, 0, TimeSpan.Zero);

        _ = (await store.GetByIdAsync(wsId, Guid.CreateVersion7(), includeDetails: false, ct)).Should().BeNull();
        _ = (await store.GetBySlugAsync(wsId, "missing", cancellationToken: ct)).Should().BeNull();
        _ = (await store.GetPrimaryActiveAsync(wsId, includeDetails: true, ct)).Should().BeNull();
        _ = (await store.SetPrimaryAsync(wsId, Guid.CreateVersion7(), t0, ct)).Should().BeNull();
        _ = (await store.ResetVotesAsync(wsId, Guid.CreateVersion7(), t0, ct)).Should().BeNull();
        _ = (await store.HasActiveVoteAsync(wsId, Guid.Empty, " ", " ", ct)).Should().BeFalse();

        Func<Task> blankSlugAct = async () => _ = await store.GetBySlugAsync(wsId, " ", cancellationToken: ct).ConfigureAwait(false);
        _ = await blankSlugAct.Should().ThrowAsync<ArgumentException>();

        // Upsert poll and options with Guid.Empty auto-generates IDs.
        WorkspacePoll p1 = await store.UpsertPollAsync(new WorkspacePoll
        {
            Id = Guid.Empty,
            WorkspaceId = wsId,
            Title = "Best Mode",
            Slug = "best-mode",
            IsPrimary = true,
            Status = EngagementInstanceStatus.Open,
            CreatedAtUtc = t0,
            UpdatedAtUtc = t0,
            Options =
            {
                new WorkspacePollOption { Id = Guid.Empty, OptionNumber = 1, Label = "A", NormalizedLabel = "a" },
                new WorkspacePollOption { Id = Guid.Empty, OptionNumber = 2, Label = "B", NormalizedLabel = "b" },
            },
        }, replaceOptions: false, ct);

        WorkspacePoll pDraft = await store.UpsertPollAsync(new WorkspacePoll
        {
            Id = Guid.Empty,
            WorkspaceId = wsId,
            Title = "Draft Poll",
            Slug = "draft-poll",
            IsPrimary = true,
            Status = EngagementInstanceStatus.Draft,
            CreatedAtUtc = t0.AddSeconds(5),
            UpdatedAtUtc = t0.AddSeconds(5),
        }, replaceOptions: false, ct);

        WorkspacePoll pClosed = await store.UpsertPollAsync(new WorkspacePoll
        {
            Id = Guid.Empty,
            WorkspaceId = wsId,
            Title = "Closed Poll",
            Slug = "closed-poll",
            Status = EngagementInstanceStatus.Closed,
            CreatedAtUtc = t0.AddSeconds(10),
            UpdatedAtUtc = t0.AddSeconds(10),
        }, replaceOptions: false, ct);

        // Cast a vote on Option 2 with Guid.Empty and blank platform metadata.
        Guid removedOptionId = p1.Options.Single(static o => o.OptionNumber == 2).Id;
        Guid viewerId = Guid.CreateVersion7();
        await store.ReplaceViewerVotesAsync(
            p1.Id,
            viewerId,
            " ",
            " ",
            [
                new WorkspacePollVote
                {
                    Id = Guid.Empty,
                    WorkspaceId = wsId,
                    PollId = p1.Id,
                    OptionId = removedOptionId,
                    ViewerProfileId = viewerId,
                    PlatformId = "twitch",
                    PlatformUserId = "u1",
                    DisplayName = "V1",
                    VotedAtUtc = t0,
                    UpdatedAtUtc = t0,
                },
            ],
            ct);

        // Update poll without replacing options (CopyPollProperties).
        p1.Title = "Best Mode Updated";
        _ = await store.UpsertPollAsync(p1, replaceOptions: false, ct);

        // Update poll replacing options: rename #1, remove #2 (drops stale vote), add #3 with empty ID.
        p1.Options.Clear();
        p1.Options.Add(new WorkspacePollOption { OptionNumber = 1, Label = "Alpha+", NormalizedLabel = "alpha+" });
        p1.Options.Add(new WorkspacePollOption { Id = Guid.Empty, OptionNumber = 3, Label = "Gamma", NormalizedLabel = "gamma" });
        WorkspacePoll synced = await store.UpsertPollAsync(p1, replaceOptions: true, ct);
        _ = synced.Options.Select(static o => o.Label).Should().Equal("Alpha+", "Gamma");
        _ = synced.Votes.Should().BeEmpty();

        _ = (await store.GetBySlugAsync(wsId, "BEST-MODE", includeDetails: true, ct))!.Id.Should().Be(p1.Id);
        _ = (await store.GetExistingSlugsAsync(wsId, ct)).Should().BeEquivalentTo(["best-mode", "draft-poll", "closed-poll"]);
        _ = (await store.CountActiveAsync(wsId, ct)).Should().Be(1);
        _ = (await store.ListByWorkspaceAsync(wsId, includeClosed: true, includeDetails: true, ct)).Should().HaveCount(3);
        _ = (await store.ListByWorkspaceAsync(wsId, includeClosed: false, includeDetails: false, ct)).Select(static p => p.Id).Should().NotContain(pClosed.Id);

        WorkspacePoll? promoted = await store.SetPrimaryAsync(wsId, pDraft.Id, t0.AddMinutes(1), ct);
        _ = promoted!.IsPrimary.Should().BeTrue();
        WorkspacePoll? demoted = await store.GetByIdAsync(wsId, p1.Id, includeDetails: false, ct);
        _ = demoted!.IsPrimary.Should().BeFalse();
        _ = demoted.RequireCommandToVote.Should().BeTrue();
    }

    #endregion

    #region WorkspaceOverlayService

    /// <summary>
    /// Verifies input validation, slug collision/normalization, external font sanitization, variation templates,
    /// quota override paths, JSON export/import error handling, and deep media asset reference scanning.
    /// </summary>
    [Fact]
    [Trait("Member", "WorkspaceOverlayService")]
    public async Task WorkspaceOverlayService_ValidationFontsDuplicatesImportExportAndRefScanning_CoverRemainingBranches()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        DateTimeOffset t0 = new(2026, 9, 15, 12, 0, 0, TimeSpan.Zero);
        FakeTimeProvider fakeTime = new(t0);
        using TestSqliteContextFactory factory = new();
        (_, Guid wsId) = await factory.SeedWorkspaceAsync(ct);

        OverlayCssSanitizer sanitizer = new();
        OverlayComponentCatalog catalog = new([new BuiltInOverlayComponentProvider()]);

        // Direct internal constructor with IPermissionService override.
        using WorkspaceOverlayService overrideService = new(
            factory,
            sanitizer,
            catalog,
            fakeTime,
            new FixedOverlayQuotaPermissionService(maxOverlays: 10, maxComponents: 1));

        // Scope factory without IPermissionService falls back to default baseline quotas.
        using ServiceProvider emptySp = new ServiceCollection().BuildServiceProvider();
        using WorkspaceOverlayService noPermService = new(
            factory,
            sanitizer,
            catalog,
            fakeTime,
            emptySp.GetRequiredService<IServiceScopeFactory>());

        // No scope factory falls back to default baseline quotas.
        using WorkspaceOverlayService bareService = new(factory, sanitizer, catalog, fakeTime, scopeFactory: null);

        // CreateAsync validation guards.
        _ = (await bareService.CreateAsync(new OverlayCreateRequest(Guid.Empty, "X"), ct)).Status.Should().Be(OverlaySaveStatus.InvalidInput);
        _ = (await bareService.CreateAsync(new OverlayCreateRequest(wsId, "   "), ct)).Status.Should().Be(OverlaySaveStatus.InvalidInput);
        _ = (await bareService.CreateAsync(new OverlayCreateRequest(wsId, "X", Slug: "!!!"), ct)).Status.Should().Be(OverlaySaveStatus.InvalidInput);
        _ = (await bareService.GetBySlugAsync(wsId, "   ", ct)).Should().BeNull();
        _ = (await bareService.GetBySlugAsync(wsId, "---", ct)).Should().BeNull();
        _ = (await bareService.DeleteAsync(wsId, Guid.CreateVersion7(), ct)).Should().BeFalse();
        _ = (await bareService.DuplicateAsync(wsId, Guid.CreateVersion7(), cancellationToken: ct)).Status.Should().Be(OverlaySaveStatus.NotFound);
        _ = (await bareService.GetReferencingOverlaysAsync(Guid.Empty, Guid.CreateVersion7(), ct)).Should().BeEmpty();

        // Create overlay with non-alphanumeric name ("overlay" fallback), long name truncation, empty component ID, unknown component type, variation template, and font URL filtering.
        OverlaySaveResult created = await noPermService.CreateAsync(
            new OverlayCreateRequest(
                wsId,
                "***",
                Slug: null,
                CustomCss: ".box { color: #fff; }",
                ExternalFontUrls:
                [
                    " ",
                    "https://fonts.googleapis.com/css2?family=Inter",
                    "https://evil.example/font.css",
                    "http://fonts.gstatic.com/insecure.woff2",
                    "https://user:pass@fonts.googleapis.com/bad",
                ],
                AllowExternalFonts: true,
                Definition: new OverlayDefinitionDocument
                {
                    Components =
                    [
                        new OverlayComponentDefinition
                        {
                            Id = Guid.Empty,
                            ComponentType = "unknown_widget",
                            Name = "Custom",
                            TextTemplate = "{unknown_var}",
                            Variations =
                            [
                                new OverlayVariationRule
                                {
                                    Id = Guid.CreateVersion7(),
                                    Name = "Var",
                                    TriggerEventType = "follow",
                                    TextTemplate = "Hello {username}",
                                },
                            ],
                        },
                    ],
                }),
            ct);
        _ = created.Succeeded.Should().BeTrue();
        _ = created.Overlay!.Slug.Should().Be("overlay");
        _ = created.Overlay.ExternalFontUrlsJson.Should().Contain("fonts.googleapis.com").And.NotContain("evil.example");

        // Duplicate slug rejected on CreateAsync.
        _ = (await bareService.CreateAsync(new OverlayCreateRequest(wsId, "Dup", Slug: "overlay"), ct)).Status.Should().Be(OverlaySaveStatus.DuplicateSlug);

        // SaveAsync validation guards and duplicate slug conflict.
        OverlaySaveResult second = await bareService.CreateAsync(new OverlayCreateRequest(wsId, "Second Overlay", Slug: "second-overlay"), ct);
        _ = (await bareService.SaveAsync(new OverlaySaveRequest(Guid.Empty, second.Overlay!.Id, 1, "X"), ct)).Status.Should().Be(OverlaySaveStatus.InvalidInput);
        _ = (await bareService.SaveAsync(new OverlaySaveRequest(wsId, second.Overlay.Id, 1, " "), ct)).Status.Should().Be(OverlaySaveStatus.InvalidInput);
        _ = (await bareService.SaveAsync(new OverlaySaveRequest(wsId, second.Overlay.Id, 1, "X", Width: 0, Height: 100), ct)).Status.Should().Be(OverlaySaveStatus.InvalidDimensions);
        _ = (await bareService.SaveAsync(new OverlaySaveRequest(wsId, second.Overlay.Id, 1, "X", Slug: "!!!"), ct)).Status.Should().Be(OverlaySaveStatus.InvalidInput);
        _ = (await bareService.SaveAsync(new OverlaySaveRequest(wsId, Guid.CreateVersion7(), 1, "X"), ct)).Status.Should().Be(OverlaySaveStatus.NotFound);
        _ = (await bareService.SaveAsync(new OverlaySaveRequest(wsId, second.Overlay.Id, 1, "X", Slug: "overlay"), ct)).Status.Should().Be(OverlaySaveStatus.DuplicateSlug);

        // Override quota blocks SaveAsync and DuplicateAsync when component count exceeds 1.
        _ = (await overrideService.SaveAsync(
            new OverlaySaveRequest(
                wsId,
                second.Overlay.Id,
                1,
                "Too Many",
                Definition: new OverlayDefinitionDocument
                {
                    Components =
                    [
                        new OverlayComponentDefinition { Id = Guid.CreateVersion7(), ComponentType = "text_label", Name = "1" },
                        new OverlayComponentDefinition { Id = Guid.CreateVersion7(), ComponentType = "text_label", Name = "2" },
                    ],
                }),
            ct)).Status.Should().Be(OverlaySaveStatus.ComponentQuotaExceeded);

        OverlaySaveResult twoComp = await bareService.CreateAsync(
            new OverlayCreateRequest(
                wsId,
                new string('A', 150),
                Definition: new OverlayDefinitionDocument
                {
                    Components =
                    [
                        new OverlayComponentDefinition { Id = Guid.CreateVersion7(), ComponentType = "text_label", Name = "1" },
                        new OverlayComponentDefinition { Id = Guid.CreateVersion7(), ComponentType = "text_label", Name = "2" },
                    ],
                }),
            ct);
        _ = twoComp.Overlay!.Name.Should().HaveLength(128);
        _ = (await overrideService.DuplicateAsync(wsId, twoComp.Overlay.Id, cancellationToken: ct)).Status.Should().Be(OverlaySaveStatus.ComponentQuotaExceeded);

        // DuplicateAsync suffix collision loop (-2, -3) and explicit name.
        OverlaySaveResult d1 = await bareService.DuplicateAsync(wsId, created.Overlay.Id, "Copy Name", ct);
        OverlaySaveResult d2 = await bareService.DuplicateAsync(wsId, created.Overlay.Id, "Copy Name", ct);
        OverlaySaveResult d3 = await bareService.DuplicateAsync(wsId, created.Overlay.Id, "Copy Name", ct);
        _ = d1.Overlay!.Slug.Should().Be("copy-name");
        _ = d2.Overlay!.Slug.Should().Be("copy-name-2");
        _ = d3.Overlay!.Slug.Should().Be("copy-name-3");

        // ExportJsonAsync (including external fonts + missing KeyNotFoundException) and ImportJsonAsync guards + slugOverride.
        Func<Task> exportMissing = async () => _ = await bareService.ExportJsonAsync(wsId, Guid.CreateVersion7(), ct).ConfigureAwait(false);
        _ = await exportMissing.Should().ThrowAsync<KeyNotFoundException>();

        string exported = await bareService.ExportJsonAsync(wsId, created.Overlay.Id, ct);
        _ = (await bareService.ImportJsonAsync(wsId, " ", cancellationToken: ct)).Status.Should().Be(OverlaySaveStatus.InvalidInput);
        _ = (await bareService.ImportJsonAsync(wsId, "{bad-json", cancellationToken: ct)).Status.Should().Be(OverlaySaveStatus.InvalidInput);
        _ = (await bareService.ImportJsonAsync(wsId, "{\"name\":\"\"}", cancellationToken: ct)).Status.Should().Be(OverlaySaveStatus.InvalidInput);
        OverlaySaveResult imported = await bareService.ImportJsonAsync(wsId, exported, "imported-copy", ct);
        _ = imported.Succeeded.Should().BeTrue();
        _ = imported.Overlay!.Slug.Should().Be("imported-copy");

        // Deep media asset reference scanning: canvas CSS, corrupt DefinitionJson, component CSS, AudioAssetId, empty/corrupt/array/object/scalar ConfigJson.
        Guid assetId = Guid.CreateVersion7();
        string assetText = assetId.ToString("D");
        await using (StreamActionsDbContext db = factory.CreateDbContext())
        {
            db.WorkspaceOverlays.AddRange(
                new WorkspaceOverlay { Id = Guid.CreateVersion7(), WorkspaceId = wsId, Name = "RefCanvasCss", Slug = "ref-css", CustomCss = $"/* {assetText} */", DefinitionJson = "{}", CreatedAtUtc = t0, UpdatedAtUtc = t0 },
                new WorkspaceOverlay { Id = Guid.CreateVersion7(), WorkspaceId = wsId, Name = "RefCorruptDef", Slug = "ref-corrupt-def", DefinitionJson = $"corrupt {assetText}", CreatedAtUtc = t0, UpdatedAtUtc = t0 },
                new WorkspaceOverlay
                {
                    Id = Guid.CreateVersion7(),
                    WorkspaceId = wsId,
                    Name = "RefCompCss",
                    Slug = "ref-comp-css",
                    DefinitionJson = OverlayJson.SerializeDefinition(new OverlayDefinitionDocument
                    {
                        Components = [new OverlayComponentDefinition { Id = Guid.CreateVersion7(), ComponentType = "text_label", Name = "C", CustomCss = $"/* {assetText} */" }],
                    }),
                    CreatedAtUtc = t0,
                    UpdatedAtUtc = t0,
                },
                new WorkspaceOverlay
                {
                    Id = Guid.CreateVersion7(),
                    WorkspaceId = wsId,
                    Name = "RefAudio",
                    Slug = "ref-audio",
                    DefinitionJson = OverlayJson.SerializeDefinition(new OverlayDefinitionDocument
                    {
                        Components =
                        [
                            new OverlayComponentDefinition
                            {
                                Id = Guid.CreateVersion7(),
                                ComponentType = "alert_box",
                                Name = "A",
                                ConfigJson = "   ",
                                Variations = [new OverlayVariationRule { Id = Guid.CreateVersion7(), Name = "V", TriggerEventType = "sub", AudioAssetId = assetId }],
                            },
                        ],
                    }),
                    CreatedAtUtc = t0,
                    UpdatedAtUtc = t0,
                },
                new WorkspaceOverlay
                {
                    Id = Guid.CreateVersion7(),
                    WorkspaceId = wsId,
                    Name = "RefCorruptConfig",
                    Slug = "ref-corrupt-cfg",
                    DefinitionJson = OverlayJson.SerializeDefinition(new OverlayDefinitionDocument
                    {
                        Components = [new OverlayComponentDefinition { Id = Guid.CreateVersion7(), ComponentType = "text_label", Name = "C", ConfigJson = $"not-json-{assetText}" }],
                    }),
                    CreatedAtUtc = t0,
                    UpdatedAtUtc = t0,
                },
                new WorkspaceOverlay
                {
                    Id = Guid.CreateVersion7(),
                    WorkspaceId = wsId,
                    Name = "RefArrayConfig",
                    Slug = "ref-arr-cfg",
                    DefinitionJson = OverlayJson.SerializeDefinition(new OverlayDefinitionDocument
                    {
                        Components = [new OverlayComponentDefinition { Id = Guid.CreateVersion7(), ComponentType = "text_label", Name = "C", ConfigJson = $"{{\"items\":[1,false,\"{assetText}\"]}}" }],
                    }),
                    CreatedAtUtc = t0,
                    UpdatedAtUtc = t0,
                },
                new WorkspaceOverlay
                {
                    Id = Guid.CreateVersion7(),
                    WorkspaceId = wsId,
                    Name = "NoRef",
                    Slug = "no-ref",
                    DefinitionJson = OverlayJson.SerializeDefinition(new OverlayDefinitionDocument
                    {
                        Components =
                        [
                            new OverlayComponentDefinition { Id = Guid.CreateVersion7(), ComponentType = "text_label", Name = "C", ConfigJson = "{\"items\":[1,true],\"nested\":{\"k\":\"v\"}}" },
                            new OverlayComponentDefinition { Id = Guid.CreateVersion7(), ComponentType = "text_label", Name = "Empty", ConfigJson = "   " },
                        ],
                    }),
                    CreatedAtUtc = t0,
                    UpdatedAtUtc = t0,
                });
            _ = await db.SaveChangesAsync(ct);
        }

        IReadOnlyList<OverlayMediaReference> refs = await bareService.GetReferencingOverlaysAsync(wsId, assetId, ct);
        _ = refs.Select(static r => r.OverlayName).Should().BeEquivalentTo(
            ["RefCanvasCss", "RefCorruptDef", "RefCompCss", "RefAudio", "RefCorruptConfig", "RefArrayConfig"]);
    }

    #endregion

    #region ViewerLoyaltyStore

    /// <summary>
    /// Verifies remaining <see cref="ViewerLoyaltyStore"/> branches across identity lookup, linking/unlinking guards,
    /// point updates/transfers, flush coalescing, follow idempotency, inactivity decay, merges, and multi-identity erasure.
    /// </summary>
    [Fact]
    [Trait("Member", "MergeProfilesAsync")]
    public async Task ViewerLoyaltyStore_RemainingEdgeCasesAcrossIdentityTransferFlushDecayMergeAndErasure_WorkCorrectly()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        DateTimeOffset t0 = new(2026, 9, 20, 12, 0, 0, TimeSpan.Zero);
        FakeTimeProvider fakeTime = new(t0);
        using TestSqliteContextFactory factory = new();
        (_, Guid wsId) = await factory.SeedWorkspaceAsync(ct);
        (_, Guid emptyGroupWsId) = await factory.SeedWorkspaceAsync(ct);

        ViewerLoyaltyStore store = new(factory, fakeTime);

        // Guard branches returning null/empty.
        _ = (await store.ResolveProfileIdAsync(wsId, "twitch", "missing", ct)).Should().BeNull();
        _ = (await store.GetIdentitiesAsync(wsId, Guid.Empty, ct)).Should().BeEmpty();
        _ = (await store.GetCanonicalProfileAsync(wsId, Guid.Empty, ct)).Should().BeNull();

        // SetPointsAsync updates existing profile.
        ViewerLoyaltyProfile created = await store.SetPointsAsync(wsId, "twitch", "u1", 100, ct);
        _ = (await store.ResolveProfileIdAsync(wsId, "TWITCH", "U1", ct)).Should().Be(created.Id);
        fakeTime.Advance(TimeSpan.FromMinutes(1));
        ViewerLoyaltyProfile updatedPts = await store.SetPointsAsync(wsId, "twitch", "u1", 250, ct);
        _ = updatedPts.Points.Should().Be(250);

        // ConnectIdentityAsync failure guards and linking with null login/displayName.
        _ = (await store.ConnectIdentityAsync(wsId, Guid.CreateVersion7(), "discord", "d1", null, null, t0, ct)).Succeeded.Should().BeFalse();
        _ = (await store.ConnectIdentityAsync(wsId, created.Id, "twitch", "u1", null, null, t0, ct)).Succeeded.Should().BeFalse();
        _ = (await store.ConnectIdentityAsync(wsId, created.Id, "discord", "d1", null, null, t0, ct)).Succeeded.Should().BeTrue();

        ViewerLoyaltyProfile other = await store.SetPointsAsync(wsId, "youtube", "y1", 50, ct);
        _ = (await store.ConnectIdentityAsync(wsId, other.Id, "discord", "d1", "x", "X", t0, ct)).Succeeded.Should().BeFalse();

        // DisconnectIdentityAsync failure guards.
        _ = (await store.DisconnectIdentityAsync(wsId, Guid.CreateVersion7(), "twitch", "u1", t0, ct)).Succeeded.Should().BeFalse();
        _ = (await store.DisconnectIdentityAsync(wsId, created.Id, "kick", "missing", t0, ct)).Succeeded.Should().BeFalse();
        _ = (await store.DisconnectIdentityAsync(wsId, other.Id, "youtube", "y1", t0, ct)).Succeeded.Should().BeFalse();

        // TryTransferPointsAsync missing sender.
        _ = (await store.TryTransferPointsAsync(wsId, "twitch", "nonexistent", "twitch", "u1", 10, ct)).Succeeded.Should().BeFalse();

        // FlushIdentityUpdatesAsync with default ObservedAtUtc and out-of-order duplicates.
        await store.FlushIdentityUpdatesAsync(
        [
            new ViewerIdentityFlushItem(wsId, "twitch", "u1", "latest", "Latest", t0.AddMinutes(5)),
            new ViewerIdentityFlushItem(wsId, "twitch", "u1", "older", "Older", t0.AddMinutes(1)),
            new ViewerIdentityFlushItem(wsId, "twitch", "default_ts", "def", "Def", default),
        ], ct);
        _ = (await store.GetProfileAsync(wsId, "twitch", "u1", ct))!.LastKnownLogin.Should().Be("latest");

        // FlushTelemetryDeltasAsync with only no-op rows, plus older activity timestamp ignored.
        await store.FlushTelemetryDeltasAsync(
            [new ViewerTelemetryFlushItem(wsId, "twitch", "u1", 0, 0, null)],
            ct);
        await store.FlushTelemetryDeltasAsync(
        [
            new ViewerTelemetryFlushItem(wsId, "twitch", "u1", 10, 5, t0.AddMinutes(10)),
            new ViewerTelemetryFlushItem(wsId, "twitch", "u1", 0, 0, t0.AddMinutes(2)),
        ], ct);
        _ = (await store.GetProfileAsync(wsId, "twitch", "u1", ct))!.LastActivityAtUtc.Should().Be(t0.AddMinutes(10));

        // RecordFollowAsync repeat with null and unchanged metadata.
        _ = await store.RecordFollowAsync(wsId, "twitch", "follower", "f_login", "F Display", t0, ct);
        FollowRecordResult repeatNull = await store.RecordFollowAsync(wsId, "twitch", "follower", null, null, t0.AddMinutes(5), ct);
        _ = repeatNull.IsFirstEverFollow.Should().BeFalse();
        FollowRecordResult repeatSame = await store.RecordFollowAsync(wsId, "twitch", "follower", "f_login", "F Display", t0.AddMinutes(6), ct);
        _ = repeatSame.IsFirstEverFollow.Should().BeFalse();

        // ApplyInactivityDecayAsync edge cases: 0 value, invalid mode, floor-rounding to 0, null LastActivityAtUtc.
        _ = (await store.ApplyInactivityDecayAsync(wsId, t0.AddDays(1), LoyaltyDecayMode.Flat, 0m, 0L, ct))
            .Should().Be(new InactivityDecayResult(0, 0L));
        Func<Task> badModeAct = async () => _ = await store.ApplyInactivityDecayAsync(wsId, t0.AddDays(10), (LoyaltyDecayMode)999, 10m, 0L, ct).ConfigureAwait(false);
        _ = await badModeAct.Should().ThrowAsync<ArgumentOutOfRangeException>();

        _ = await store.SetPointsAsync(wsId, "twitch", "tiny", 5, ct);
        InactivityDecayResult roundedZero = await store.ApplyInactivityDecayAsync(wsId, t0.AddDays(10), LoyaltyDecayMode.Percentage, 1m, 0L, ct);
        _ = roundedZero.AffectedProfilesCount.Should().BeGreaterThanOrEqualTo(1);

        // MergeProfilesAsync: same identity throws, missing source (with and without target), source-only creates target.
        Func<Task> sameIdentityAct = async () => _ = await store.MergeProfilesAsync(wsId, "twitch", "u1", "TWITCH", "U1", ct).ConfigureAwait(false);
        _ = await sameIdentityAct.Should().ThrowAsync<ArgumentException>();

        _ = (await store.MergeProfilesAsync(wsId, "twitch", "no_src", "twitch", "no_dst", ct)).SourceExisted.Should().BeFalse();
        _ = (await store.MergeProfilesAsync(wsId, "twitch", "no_src", "twitch", "u1", ct)).SourceExisted.Should().BeFalse();

        _ = await store.RecordFollowAsync(wsId, "twitch", "src_only", "srclogin", "SrcDisplay", t0, ct);
        _ = await store.SetPointsAsync(wsId, "twitch", "src_only", 77, ct);
        ViewerProfileMergeResult createdTarget = await store.MergeProfilesAsync(wsId, "twitch", "src_only", "youtube", "new_dst", ct);
        _ = createdTarget.SourceExisted.Should().BeTrue();
        _ = createdTarget.MergedProfile!.Points.Should().Be(77);

        // Merge where target has blank login/displayName and source has values + Earliest/LatestTimestamp branches.
        _ = await store.SetPointsAsync(wsId, "twitch", "blank_dst", 10, ct);
        _ = await store.RecordFollowAsync(wsId, "twitch", "full_src", "full_login", "Full Name", t0.AddHours(1), ct);
        await store.FlushTelemetryDeltasAsync([new ViewerTelemetryFlushItem(wsId, "twitch", "full_src", 1, 1, t0.AddHours(2))], ct);
        ViewerProfileMergeResult filledTarget = await store.MergeProfilesAsync(wsId, "twitch", "full_src", "twitch", "blank_dst", ct);
        _ = filledTarget.MergedProfile!.LastKnownLogin.Should().Be("full_login");
        _ = filledTarget.MergedProfile.FirstFollowedAtUtc.Should().Be(t0.AddHours(1));

        // Cover remaining EarliestTimestamp / LatestTimestamp branches (target earlier/later/only).
        _ = await store.RecordFollowAsync(wsId, "twitch", "ts_src", "ts_s", "TS S", t0.AddHours(3), ct);
        _ = await store.RecordFollowAsync(wsId, "twitch", "ts_dst", "ts_d", "TS D", t0.AddHours(1), ct);
        await store.FlushTelemetryDeltasAsync([new ViewerTelemetryFlushItem(wsId, "twitch", "ts_dst", 1, 1, t0.AddHours(4))], ct);
        ViewerProfileMergeResult tsMerged = await store.MergeProfilesAsync(wsId, "twitch", "ts_src", "twitch", "ts_dst", ct);
        _ = tsMerged.MergedProfile!.FirstFollowedAtUtc.Should().Be(t0.AddHours(1));
        _ = tsMerged.MergedProfile.LastActivityAtUtc.Should().Be(t0.AddHours(4));

        _ = await store.SetPointsAsync(wsId, "twitch", "f_only_src", 5, ct);
        _ = await store.RecordFollowAsync(wsId, "twitch", "f_only_dst", "fo_d", "FO D", t0.AddHours(2), ct);
        ViewerProfileMergeResult targetFollowOnly = await store.MergeProfilesAsync(wsId, "twitch", "f_only_src", "twitch", "f_only_dst", ct);
        _ = targetFollowOnly.MergedProfile!.FirstFollowedAtUtc.Should().Be(t0.AddHours(2));

        // Merge with custom group membership updating LastKnownUsername when target has non-empty login.
        Guid customGroupId = Guid.CreateVersion7();
        await using (StreamActionsDbContext db = factory.CreateDbContext())
        {
            _ = db.PermissionGroups.Add(new PermissionGroup { Id = customGroupId, WorkspaceId = wsId, Name = "MergeGroup", MappedPlatformDesignation = null });
            _ = db.PermissionGroupMembers.Add(new PermissionGroupMember { Id = Guid.CreateVersion7(), GroupId = customGroupId, PlatformId = "twitch", PlatformUserId = "grp_src", AddedAtUtc = t0 });
            _ = await db.SaveChangesAsync(ct);
        }

        _ = await store.GetOrCreateProfileAsync(wsId, "twitch", "grp_src", "gs", "GS", ct);
        _ = await store.GetOrCreateProfileAsync(wsId, "twitch", "grp_dst", "gd_login", "GD", ct);
        _ = (await store.MergeProfilesAsync(wsId, "twitch", "grp_src", "twitch", "grp_dst", ct)).TransferredGroupCount.Should().Be(1);

        // DeleteViewerDataAsync: primary identity on multi-identity profile promotes secondary; Guid platformUserId; empty groups workspace.
        ViewerDataErasureResult multiErase = await store.DeleteViewerDataAsync(wsId, "twitch", "u1", ct);
        _ = multiErase.ProfilesDeleted.Should().Be(0);
        IReadOnlyList<WorkspaceViewerIdentity> remaining = await store.GetIdentitiesAsync(wsId, created.Id, ct);
        _ = remaining.Should().ContainSingle(static i => i.PlatformId == "discord" && i.IsPrimary);

        string guidUser = Guid.CreateVersion7().ToString("D");
        _ = await store.SetPointsAsync(emptyGroupWsId, "twitch", guidUser, 5, ct);
        ViewerDataErasureResult emptyGroupErase = await store.DeleteViewerDataAsync(emptyGroupWsId, "twitch", guidUser, ct);
        _ = emptyGroupErase.ProfilesDeleted.Should().Be(1);
        _ = emptyGroupErase.GroupMembershipsDeleted.Should().Be(0);
    }

    #endregion

    /// <summary>
    /// Creates an isolated temporary directory path.
    /// </summary>
    /// <param name="prefix">The directory name prefix.</param>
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
    /// <param name="path">The directory path to delete.</param>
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
    /// EF Core command interceptor that captures and suppresses non-query SQL statements for offline provider tests.
    /// </summary>
    private sealed class SuppressingNonQueryInterceptor : DbCommandInterceptor
    {
        /// <summary>
        /// Gets the captured SQL command texts in execution order.
        /// </summary>
        public List<string> CapturedSql { get; } = [];

        /// <inheritdoc />
        public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<int> result,
            CancellationToken cancellationToken = default)
        {
            this.CapturedSql.Add(command.CommandText);
            return ValueTask.FromResult(InterceptionResult<int>.SuppressWithResult(0));
        }
    }

    /// <summary>
    /// Stub moderation service returning a rule-ID-only block verdict for names containing <c>blocked</c>.
    /// </summary>
    /// <param name="matchedRuleId">The rule identifier returned on block verdicts.</param>
    private sealed class ConfigurableModerationService(Guid matchedRuleId) : IModerationService
    {
        /// <inheritdoc />
        public ValueTask<ModerationResult> EvaluateAndEnforceMessageAsync(
            IChatMessage message,
            string? currentGame = null,
            string? currentTitle = null,
            bool isSuspiciousUser = false,
            CancellationToken cancellationToken = default) => throw new NotImplementedException();

        /// <inheritdoc />
        public ValueTask<ModerationSimulationResult> SimulateAsync(
            Guid workspaceId,
            string sampleText,
            string? currentGame = null,
            string? currentTitle = null,
            bool isFirstMessage = false,
            int? accountAgeDays = null,
            bool isSuspiciousUser = false,
            CancellationToken cancellationToken = default) => throw new NotImplementedException();

        /// <inheritdoc />
        public ValueTask<AlertPayloadModerationResult> EvaluateAlertPayloadAsync(
            Guid workspaceId,
            string? actorDisplayName,
            string? viewerMessageText,
            string eventCategory,
            string? currentGame = null,
            string? currentTitle = null,
            CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(
                actorDisplayName?.Contains("blocked", StringComparison.OrdinalIgnoreCase) == true
                    ? new AlertPayloadModerationResult
                    {
                        IsAllowed = false,
                        MatchedRuleId = matchedRuleId,
                        MatchedRuleName = null,
                        FilterCategory = null,
                        Reason = "Blocked by rule ID",
                    }
                    : new AlertPayloadModerationResult { IsAllowed = true });

        /// <inheritdoc />
        public ValueTask<int> ResetUserStrikesAsync(
            Guid workspaceId,
            string platformId,
            string platformUserId,
            ModerationFilterCategory? category = null,
            string? forgivenByUserId = null,
            CancellationToken cancellationToken = default) => ValueTask.FromResult(0);

        /// <inheritdoc />
        public FilterValidationResult ValidateFilterRule(ModerationFilterRule rule) => FilterValidationResult.Valid();

        /// <inheritdoc />
        public void InvalidateWorkspaceCache(Guid workspaceId)
        {
        }
    }

    /// <summary>
    /// No-op overlay alert dispatcher used in queue management tests.
    /// </summary>
    private sealed class RecordingOverlay : IOverlayAlertDispatcher
    {
        /// <inheritdoc />
        public ValueTask DispatchAlertAsync(
            Guid workspaceId,
            string file,
            double durationSeconds = 5,
            double volume = 1,
            string? css = null,
            string? message = null,
            CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc />
        public ValueTask DispatchAlertTextAsync(
            Guid workspaceId,
            string message,
            double durationSeconds = 5,
            string? css = null,
            CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc />
        public ValueTask DispatchSoundAsync(
            Guid workspaceId,
            string hook,
            double volume = 1,
            CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
    }

    /// <summary>
    /// No-op outbound chat dispatcher used in queue management tests.
    /// </summary>
    private sealed class RecordingChat : IOutboundChatDispatcher
    {
        /// <inheritdoc />
        public ValueTask EnqueueAsync(OutboundChatMessage message, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
    }

    /// <summary>
    /// Overlay alert dispatcher that throws or cancels on demand to verify fault isolation and cancellation propagation.
    /// </summary>
    private sealed class ThrowingOverlay : IOverlayAlertDispatcher
    {
        /// <summary>
        /// Gets or sets the cancellation source to cancel before throwing <see cref="OperationCanceledException"/>.
        /// </summary>
        public CancellationTokenSource? CancelOnCall { get; set; }

        /// <inheritdoc />
        public async ValueTask DispatchAlertAsync(
            Guid workspaceId,
            string file,
            double durationSeconds = 5,
            double volume = 1,
            string? css = null,
            string? message = null,
            CancellationToken cancellationToken = default)
        {
            if (this.CancelOnCall is not null)
            {
                await this.CancelOnCall.CancelAsync().ConfigureAwait(false);
                throw new OperationCanceledException(this.CancelOnCall.Token);
            }

            throw new InvalidOperationException("Overlay dispatch failed.");
        }

        /// <inheritdoc />
        public ValueTask DispatchAlertTextAsync(
            Guid workspaceId,
            string message,
            double durationSeconds = 5,
            string? css = null,
            CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("Overlay text dispatch failed.");

        /// <inheritdoc />
        public ValueTask DispatchSoundAsync(
            Guid workspaceId,
            string hook,
            double volume = 1,
            CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
    }

    /// <summary>
    /// Outbound chat dispatcher that throws or cancels on demand to verify fault isolation and cancellation propagation.
    /// </summary>
    private sealed class ThrowingChat : IOutboundChatDispatcher
    {
        /// <summary>
        /// Gets or sets the cancellation source to cancel before throwing <see cref="OperationCanceledException"/>.
        /// </summary>
        public CancellationTokenSource? CancelOnCall { get; set; }

        /// <inheritdoc />
        public async ValueTask EnqueueAsync(OutboundChatMessage message, CancellationToken cancellationToken = default)
        {
            if (this.CancelOnCall is not null)
            {
                await this.CancelOnCall.CancelAsync().ConfigureAwait(false);
                throw new OperationCanceledException(this.CancelOnCall.Token);
            }

            throw new InvalidOperationException("Chat dispatch failed.");
        }
    }

    /// <summary>
    /// Stub permission service returning fixed overlay quotas.
    /// </summary>
    /// <param name="maxOverlays">Maximum overlays per workspace.</param>
    /// <param name="maxComponents">Maximum components per overlay.</param>
    private sealed class FixedOverlayQuotaPermissionService(int maxOverlays, int maxComponents) : IPermissionService
    {
        /// <inheritdoc />
        public ValueTask<PermissionEvaluationResult> EvaluateAsync(
            Guid workspaceId,
            PlatformUserIdentity actor,
            string permissionKey,
            CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(new PermissionEvaluationResult(true, PermissionState.Allow, "Allowed"));

        /// <inheritdoc />
        public ValueTask<bool> IsAllowedAsync(
            Guid workspaceId,
            PlatformUserIdentity actor,
            string permissionKey,
            CancellationToken cancellationToken = default) => ValueTask.FromResult(true);

        /// <inheritdoc />
        public ValueTask<WorkspaceResourceQuotas> GetEffectiveResourceQuotasAsync(
            Guid workspaceId,
            CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(new WorkspaceResourceQuotas(
                MaxOverlaysPerWorkspace: maxOverlays,
                MaxComponentsPerOverlay: maxComponents));

        /// <inheritdoc />
        public ValueTask<PermissionAuditBreakdown> ExplainWorkspacePermissionAsync(
            Guid workspaceId,
            string permissionKey,
            bool viewerIsRootOrGlobalAdmin = true,
            CancellationToken cancellationToken = default) => throw new NotImplementedException();

        /// <inheritdoc />
        public ValueTask<IReadOnlyList<PermissionAuditBreakdown>> ExplainWorkspacePermissionsAsync(
            Guid workspaceId,
            bool viewerIsRootOrGlobalAdmin = true,
            CancellationToken cancellationToken = default) => throw new NotImplementedException();

        /// <inheritdoc />
        public ValueTask<PermissionAuditBreakdown> ExplainUserPermissionAsync(
            Guid workspaceId,
            PlatformUserIdentity actor,
            string permissionKey,
            bool viewerIsRootOrGlobalAdmin = false,
            CancellationToken cancellationToken = default) => throw new NotImplementedException();

        /// <inheritdoc />
        public ValueTask<IReadOnlyList<PermissionAuditBreakdown>> ExplainUserPermissionsAsync(
            Guid workspaceId,
            PlatformUserIdentity actor,
            bool viewerIsRootOrGlobalAdmin = false,
            CancellationToken cancellationToken = default) => throw new NotImplementedException();

        /// <inheritdoc />
        public ValueTask InvalidateWorkspaceAsync(Guid workspaceId, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc />
        public ValueTask InvalidateGlobalAsync(CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
    }
}
