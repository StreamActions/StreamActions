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
using Microsoft.Extensions.Time.Testing;
using StreamActions.Core.Entities.Features;
using StreamActions.Core.Entities.Workspaces;
using StreamActions.Core.Loyalty;
using StreamActions.Core.Security;
using StreamActions.Core.Workspaces;
using StreamActions.Database.Providers;
using StreamActions.Database.Services;
using Xunit;

namespace StreamActions.Database.Tests;

/// <summary>
/// SQLite integration tests for canonical <see cref="WorkspaceViewerProfile"/> / <see cref="WorkspaceViewerIdentity"/>
/// persistence, <see cref="AuditLogService"/>, and <see cref="ViewerIdentityDataMigrationHelper"/>.
/// </summary>
public sealed class ViewerIdentityStoreTests
{
    #region ConnectIdentityAsync

    [Fact]
    [Trait("Member", "ConnectIdentityAsync")]
    public async Task ConnectAndDisconnectIdentity_WithSqlitePersistence_MaintainsCanonicalProfileLeaderboardAndFreshSplit()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using TestSqliteContextFactory factory = new();
        (_, Guid workspaceId) = await factory.SeedWorkspaceAsync(ct);
        DateTimeOffset t0 = new(2026, 8, 10, 12, 0, 0, TimeSpan.Zero);
        FakeTimeProvider timeProvider = new(t0);
        ViewerLoyaltyStore store = new(factory, timeProvider);

        // Create two standalone viewers
        ViewerLoyaltyProfile twitchViewer = await store.GetOrCreateProfileAsync(workspaceId, "twitch", "tw-1", "alice_tw", "AliceTW", ct);
        _ = await store.AdjustPointsAsync(workspaceId, "twitch", "tw-1", 500, ct);
        await store.AddWatchTimeAndXpAsync(workspaceId, "twitch", "tw-1", 300, 75, ct);
        _ = await store.RecordFollowAsync(workspaceId, "twitch", "tw-1", "alice_tw", "AliceTW", t0, ct);

        ViewerLoyaltyProfile standaloneDiscord = await store.GetOrCreateProfileAsync(workspaceId, "discord", "dc-1", "alice_dc", "AliceDC", ct);
        _ = await store.AdjustPointsAsync(workspaceId, "discord", "dc-1", 50, ct);

        ViewerLoyaltyProfile bobViewer = await store.SetPointsAsync(workspaceId, "twitch", "bob-1", 200, ct);
        _ = bobViewer.Should().NotBeNull();

        // Connect standaloneDiscord onto twitchViewer (removes orphaned standalone profile without duplicating balances)
        timeProvider.Advance(TimeSpan.FromHours(1));
        ViewerIdentityLinkResult linkResult = await store.ConnectIdentityAsync(
            workspaceId,
            twitchViewer.Id,
            "discord",
            "dc-1",
            "alice_dc",
            "AliceDC",
            timeProvider.GetUtcNow(),
            ct);

        _ = linkResult.Succeeded.Should().BeTrue();
        _ = linkResult.RemovedOrphanedProfile.Should().BeTrue();
        _ = (await store.GetCanonicalProfileAsync(workspaceId, standaloneDiscord.Id, ct)).Should().BeNull();

        // Both identities resolve to the same canonical profile and balances
        ViewerLoyaltyProfile? resolvedTwitch = await store.GetProfileAsync(workspaceId, "twitch", "tw-1", ct);
        ViewerLoyaltyProfile? resolvedDiscord = await store.GetProfileAsync(workspaceId, "discord", "dc-1", ct);
        _ = resolvedTwitch!.Id.Should().Be(twitchViewer.Id);
        _ = resolvedDiscord!.Id.Should().Be(twitchViewer.Id);
        _ = resolvedDiscord.Points.Should().Be(500L);
        _ = resolvedDiscord.LastKnownLogin.Should().Be("alice_dc");

        // Leaderboard deduplicates linked identities by canonical profile (2 canonical profiles, not 3 identities)
        IReadOnlyList<ViewerLoyaltyProfile> top = await store.GetTopByPointsAsync(workspaceId, 10, ct);
        _ = top.Should().HaveCount(2);
        _ = top.Select(static x => x.Id).Should().Equal(twitchViewer.Id, bobViewer.Id);

        // FlushIdentityUpdatesAsync updates only the specific identity's login/displayName without clobbering sibling
        DateTimeOffset tFlush = timeProvider.GetUtcNow().AddMinutes(10);
        await store.FlushIdentityUpdatesAsync(
        [
            new ViewerIdentityFlushItem(workspaceId, "discord", "dc-1", "alice_dc_v2", "AliceDCV2", tFlush),
        ], ct);
        _ = (await store.GetProfileAsync(workspaceId, "discord", "dc-1", ct))!.LastKnownLogin.Should().Be("alice_dc_v2");
        _ = (await store.GetProfileAsync(workspaceId, "twitch", "tw-1", ct))!.LastKnownLogin.Should().Be("alice_tw");

        // Disconnect primary twitch:tw-1 -> promotes discord:dc-1, retains balances on canonical, moves twitch:tw-1 to fresh 0-balance profile
        timeProvider.Advance(TimeSpan.FromHours(25));
        DateTimeOffset unlinkTime = timeProvider.GetUtcNow();
        ViewerIdentityUnlinkResult unlinkResult = await store.DisconnectIdentityAsync(
            workspaceId,
            twitchViewer.Id,
            "twitch",
            "tw-1",
            unlinkTime,
            ct);

        _ = unlinkResult.Succeeded.Should().BeTrue();
        _ = unlinkResult.PromotedPrimaryIdentity!.PlatformId.Should().Be("discord");
        _ = unlinkResult.PromotedPrimaryIdentity.IsPrimary.Should().BeTrue();

        ViewerLoyaltyProfile? freshTwitch = await store.GetProfileAsync(workspaceId, "twitch", "tw-1", ct);
        _ = freshTwitch!.Id.Should().Be(unlinkResult.FreshProfileId!.Value);
        _ = freshTwitch.Points.Should().Be(0L);
        _ = freshTwitch.WatchTimeSeconds.Should().Be(0L);
        _ = freshTwitch.ChatXp.Should().Be(0L);
        _ = freshTwitch.HasEverFollowed.Should().BeFalse();

        // Subsequent activity on unlinked Twitch starts from 0 while canonical Discord retains 500
        _ = await store.AdjustPointsAsync(workspaceId, "twitch", "tw-1", 15, ct);
        _ = (await store.GetProfileAsync(workspaceId, "twitch", "tw-1", ct))!.Points.Should().Be(15L);
        _ = (await store.GetProfileAsync(workspaceId, "discord", "dc-1", ct))!.Points.Should().Be(500L);

        WorkspaceViewerProfile? canonicalAfterUnlink = await store.GetCanonicalProfileAsync(workspaceId, twitchViewer.Id, ct);
        _ = canonicalAfterUnlink!.LastIdentityUnlinkedAtUtc.Should().Be(unlinkTime);
    }

    [Fact]
    [Trait("Member", "ConnectIdentityAsync")]
    public async Task WorkspaceViewerIdentities_UniqueConstraint_EnforcesUniqueWorkspacePlatformUser()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using TestSqliteContextFactory factory = new();
        (_, Guid workspaceId) = await factory.SeedWorkspaceAsync(ct);
        DateTimeOffset now = DateTimeOffset.UtcNow;

        Guid profileA = Guid.CreateVersion7();
        Guid profileB = Guid.CreateVersion7();

        await using (StreamActionsDbContext db = factory.CreateDbContext())
        {
            db.WorkspaceViewerProfiles.AddRange(
                new WorkspaceViewerProfile { Id = profileA, WorkspaceId = workspaceId, UpdatedAtUtc = now },
                new WorkspaceViewerProfile { Id = profileB, WorkspaceId = workspaceId, UpdatedAtUtc = now });
            _ = db.WorkspaceViewerIdentities.Add(new WorkspaceViewerIdentity
            {
                Id = Guid.CreateVersion7(),
                WorkspaceId = workspaceId,
                ViewerProfileId = profileA,
                PlatformId = "twitch",
                PlatformUserId = "dup-1",
                IsPrimary = true,
                LinkedAtUtc = now,
            });
            _ = await db.SaveChangesAsync(ct);
        }

        await using StreamActionsDbContext dupDb = factory.CreateDbContext();
        _ = dupDb.WorkspaceViewerIdentities.Add(new WorkspaceViewerIdentity
        {
            Id = Guid.CreateVersion7(),
            WorkspaceId = workspaceId,
            ViewerProfileId = profileB,
            PlatformId = "twitch",
            PlatformUserId = "dup-1",
            IsPrimary = true,
            LinkedAtUtc = now,
        });

        Func<Task> saveDuplicate = async () => _ = await dupDb.SaveChangesAsync(ct).ConfigureAwait(false);
        _ = await saveDuplicate.Should().ThrowAsync<DbUpdateException>();
    }

    #endregion

    #region TryTransferPointsAsync

    [Fact]
    [Trait("Member", "TryTransferPointsAsync")]
    public async Task TryTransferPointsAsync_CrossPlatformAndLinkedIdentitySelfTransfer_WorksAsExpected()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using TestSqliteContextFactory factory = new();
        (_, Guid workspaceId) = await factory.SeedWorkspaceAsync(ct);
        DateTimeOffset t0 = new(2026, 8, 11, 10, 0, 0, TimeSpan.Zero);
        ViewerLoyaltyStore store = new(factory, new FakeTimeProvider(t0));

        ViewerLoyaltyProfile alice = await store.SetPointsAsync(workspaceId, "twitch", "alice-tw", 300, ct);
        _ = await store.ConnectIdentityAsync(workspaceId, alice.Id, "discord", "alice-dc", "alice_dc", "AliceDC", t0, ct);
        _ = await store.SetPointsAsync(workspaceId, "discord", "bob-dc", 40, ct);

        // Self-transfer across linked identities rejected
        PointTransferResult selfResult = await store.TryTransferPointsAsync(workspaceId, "twitch", "alice-tw", "discord", "alice-dc", 50, ct);
        _ = selfResult.Succeeded.Should().BeFalse();

        // Cross-platform transfer to another viewer succeeds
        PointTransferResult crossResult = await store.TryTransferPointsAsync(workspaceId, "twitch", "alice-tw", "discord", "bob-dc", 120, ct);
        _ = crossResult.Succeeded.Should().BeTrue();
        _ = crossResult.FromProfile!.Points.Should().Be(180L);
        _ = crossResult.ToProfile!.Points.Should().Be(160L);
        _ = (await store.GetProfileAsync(workspaceId, "discord", "alice-dc", ct))!.Points.Should().Be(180L);
    }

    #endregion

    #region MergeProfilesAsync

    [Fact]
    [Trait("Member", "MergeProfilesAsync")]
    public async Task MergeProfilesAsync_ReparentsAllLinkedIdentitiesAndRejectsSameCanonicalProfile()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using TestSqliteContextFactory factory = new();
        (_, Guid workspaceId) = await factory.SeedWorkspaceAsync(ct);
        DateTimeOffset t0 = new(2026, 8, 12, 10, 0, 0, TimeSpan.Zero);
        ViewerLoyaltyStore store = new(factory, new FakeTimeProvider(t0));

        ViewerLoyaltyProfile source = await store.SetPointsAsync(workspaceId, "discord", "src-dc", 150, ct);
        _ = await store.ConnectIdentityAsync(workspaceId, source.Id, "youtube", "src-yt", "src_yt", "SrcYT", t0, ct);
        ViewerLoyaltyProfile target = await store.SetPointsAsync(workspaceId, "twitch", "dst-tw", 250, ct);

        // Merging two identities already on the same canonical profile throws
        Func<Task> sameCanonicalMerge = async () =>
            _ = await store.MergeProfilesAsync(workspaceId, "discord", "src-dc", "youtube", "src-yt", ct).ConfigureAwait(false);
        _ = await sameCanonicalMerge.Should().ThrowAsync<InvalidOperationException>();

        // Merging source into target re-parents BOTH discord:src-dc and youtube:src-yt onto target
        ViewerProfileMergeResult result = await store.MergeProfilesAsync(workspaceId, "discord", "src-dc", "twitch", "dst-tw", ct);
        _ = result.SourceExisted.Should().BeTrue();
        _ = result.MergedProfile!.Points.Should().Be(400L);

        _ = (await store.GetCanonicalProfileAsync(workspaceId, source.Id, ct)).Should().BeNull();
        IReadOnlyList<WorkspaceViewerIdentity> targetIdentities = await store.GetIdentitiesAsync(workspaceId, target.Id, ct);
        _ = targetIdentities.Select(static i => i.PlatformId).Should().BeEquivalentTo(["twitch", "discord", "youtube"]);
        _ = targetIdentities.Single(static i => i.IsPrimary).PlatformId.Should().Be("twitch");
    }

    #endregion

    #region AuditLogService

    [Fact]
    [Trait("Member", "RecordAsync")]
    public async Task AuditLogService_RecordAndGetRecentAsync_RedactsOrdersAndIsolatesWorkspaces()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using TestSqliteContextFactory factory = new();
        (Guid panelUserId, Guid workspaceA) = await factory.SeedWorkspaceAsync(ct);
        (_, Guid workspaceB) = await factory.SeedWorkspaceAsync(ct);
        DateTimeOffset t0 = new(2026, 8, 13, 10, 0, 0, TimeSpan.Zero);
        FakeTimeProvider timeProvider = new(t0);
        SecretRedactor redactor = new();
        redactor.RegisterSecret("super_secret_token_123");
        AuditLogService service = new(factory, redactor, timeProvider);

        await service.RecordAsync(new WorkspaceAuditLog
        {
            WorkspaceId = workspaceA,
            ActorUserId = panelUserId,
            ActorDisplayName = "Owner",
            Source = AuditSource.WebUI,
            ActionType = "FirstAction",
            AfterJsonRedacted = "{\"token\":\"super_secret_token_123\"}",
            TimestampUtc = t0,
        }, ct);

        await service.RecordAsync(new WorkspaceAuditLog
        {
            WorkspaceId = workspaceA,
            ActorDisplayName = "Moderator",
            Source = AuditSource.ChatCommand,
            ActionType = "SecondAction",
            TimestampUtc = t0.AddMinutes(5),
        }, ct);

        await service.RecordAsync(new WorkspaceAuditLog
        {
            WorkspaceId = workspaceB,
            ActorDisplayName = "Other",
            Source = AuditSource.System,
            ActionType = "OtherWorkspaceAction",
            TimestampUtc = t0.AddMinutes(10),
        }, ct);

        IReadOnlyList<WorkspaceAuditLog> recentA = await service.GetRecentAsync(workspaceA, 10, ct);
        _ = recentA.Should().HaveCount(2);
        _ = recentA[0].ActionType.Should().Be("SecondAction");
        _ = recentA[1].ActionType.Should().Be("FirstAction");
        _ = recentA[1].AfterJsonRedacted.Should().NotContain("super_secret_token_123");
    }

    #endregion

    #region ViewerIdentityDataMigrationHelper

    [Fact]
    [Trait("Member", "MigrateLegacyViewerProfilesAsync")]
    public async Task MigrateLegacyViewerProfilesAsync_MigratesDeterministicallyAndIdempotently()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;

        // 1. Verify no-op on current schema without legacy platform_id/platform_user_id columns
        using (TestSqliteContextFactory currentFactory = new())
        {
            await using StreamActionsDbContext currentDb = currentFactory.CreateDbContext();
            int currentCount = await ViewerIdentityDataMigrationHelper.MigrateLegacyViewerProfilesAsync(currentDb, cancellationToken: ct);
            _ = currentCount.Should().Be(0);
        }

        // 2. Verify migration from a pre-split legacy SQLite schema
        SqliteConnection connection = new("Data Source=:memory:");
        await using (connection.ConfigureAwait(false))
        {
            await connection.OpenAsync(ct);

            DbContextOptions<SqliteStreamActionsDbContext> options = new DbContextOptionsBuilder<SqliteStreamActionsDbContext>()
                .UseSqlite(connection)
                .UseSnakeCaseNamingConvention()
                .Options;

            Guid workspaceId = Guid.CreateVersion7();
            Guid profile1 = Guid.CreateVersion7();
            Guid profile2 = Guid.CreateVersion7();

            SqliteStreamActionsDbContext setupDb = new(options);
            await using (setupDb.ConfigureAwait(false))
            {
                _ = await setupDb.Database.ExecuteSqlRawAsync(
                    """
                    CREATE TABLE workspaces (id TEXT PRIMARY KEY);
                    CREATE TABLE workspace_viewer_profiles (
                        id TEXT NOT NULL PRIMARY KEY,
                        workspace_id TEXT NOT NULL,
                        platform_id TEXT NOT NULL,
                        platform_user_id TEXT NOT NULL,
                        last_known_login TEXT NOT NULL,
                        last_known_display_name TEXT NOT NULL,
                        points INTEGER NOT NULL,
                        watch_time_seconds INTEGER NOT NULL,
                        chat_xp INTEGER NOT NULL,
                        has_ever_followed INTEGER NOT NULL,
                        first_followed_at_utc TEXT NULL,
                        last_activity_at_utc TEXT NULL,
                        last_identity_unlinked_at_utc TEXT NULL,
                        updated_at_utc TEXT NOT NULL
                    );
                    CREATE TABLE workspace_viewer_identities (
                        id TEXT NOT NULL PRIMARY KEY,
                        workspace_id TEXT NOT NULL,
                        viewer_profile_id TEXT NOT NULL,
                        platform_id TEXT NOT NULL,
                        platform_user_id TEXT NOT NULL,
                        normalized_login TEXT NOT NULL,
                        display_name TEXT NOT NULL,
                        is_primary INTEGER NOT NULL,
                        linked_at_utc TEXT NOT NULL,
                        last_unlinked_at_utc TEXT NULL
                    );
                    CREATE UNIQUE INDEX ix_workspace_viewer_identities_ws_plat_uid
                        ON workspace_viewer_identities (workspace_id, platform_id, platform_user_id);
                    """,
                    ct);

                _ = await setupDb.Database.ExecuteSqlRawAsync(
                    "INSERT INTO workspaces (id) VALUES ({0});",
                    [workspaceId.ToString()],
                    ct);
                _ = await setupDb.Database.ExecuteSqlRawAsync(
                    """
                    INSERT INTO workspace_viewer_profiles VALUES (
                        {0}, {1}, 'Twitch', 'U-100', 'Alice_Login', 'AliceDisplay',
                        250, 1200, 80, 1, '2026-01-01T00:00:00+00:00', '2026-01-10T00:00:00+00:00', NULL, '2026-01-10T12:00:00+00:00'
                    );
                    """,
                    [profile1.ToString(), workspaceId.ToString()],
                    ct);
                _ = await setupDb.Database.ExecuteSqlRawAsync(
                    """
                    INSERT INTO workspace_viewer_profiles VALUES (
                        {0}, {1}, 'DISCORD', 'D-200', 'Bob_DC', 'BobDC',
                        90, 600, 20, 0, NULL, NULL, NULL, '2026-01-11T08:00:00+00:00'
                    );
                    """,
                    [profile2.ToString(), workspaceId.ToString()],
                    ct);
            }

            SqliteStreamActionsDbContext migrationDb = new(options);
            await using (migrationDb.ConfigureAwait(false))
            {
                int firstRun = await ViewerIdentityDataMigrationHelper.MigrateLegacyViewerProfilesAsync(migrationDb, cancellationToken: ct);
                _ = firstRun.Should().Be(2);

                int secondRun = await ViewerIdentityDataMigrationHelper.MigrateLegacyViewerProfilesAsync(migrationDb, cancellationToken: ct);
                _ = secondRun.Should().Be(0);

                List<WorkspaceViewerIdentity> migrated = await migrationDb.WorkspaceViewerIdentities
                    .OrderBy(static x => x.PlatformId)
                    .ToListAsync(ct);

                _ = migrated.Should().HaveCount(2);
                _ = migrated[0].PlatformId.Should().Be("discord");
                _ = migrated[0].PlatformUserId.Should().Be("d-200");
                _ = migrated[0].NormalizedLogin.Should().Be("bob_dc");
                _ = migrated[0].DisplayName.Should().Be("BobDC");
                _ = migrated[0].ViewerProfileId.Should().Be(profile2);
                _ = migrated[0].IsPrimary.Should().BeTrue();
                _ = migrated[0].LinkedAtUtc.Should().Be(new DateTimeOffset(2026, 1, 11, 8, 0, 0, TimeSpan.Zero));

                _ = migrated[1].PlatformId.Should().Be("twitch");
                _ = migrated[1].PlatformUserId.Should().Be("u-100");
                _ = migrated[1].NormalizedLogin.Should().Be("alice_login");
                _ = migrated[1].DisplayName.Should().Be("AliceDisplay");
                _ = migrated[1].ViewerProfileId.Should().Be(profile1);
                _ = migrated[1].IsPrimary.Should().BeTrue();
                _ = migrated[1].LinkedAtUtc.Should().Be(new DateTimeOffset(2026, 1, 10, 12, 0, 0, TimeSpan.Zero));
            }
        }
    }

    #endregion
}
