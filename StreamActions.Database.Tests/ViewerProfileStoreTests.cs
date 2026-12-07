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
using Microsoft.Extensions.Time.Testing;
using StreamActions.Core.Entities.Features;
using StreamActions.Core.Entities.Permissions;
using StreamActions.Core.Entities.Workspaces;
using StreamActions.Core.Loyalty;
using StreamActions.Core.Moderation;
using StreamActions.Core.Workspaces;
using StreamActions.Database.Services;
using Xunit;

namespace StreamActions.Database.Tests;

public sealed class ViewerProfileStoreTests
{
    #region FlushIdentityUpdatesAsync
    [Fact]
    [Trait("Member", "FlushIdentityUpdatesAsync")]
    public async Task FlushIdentityUpdatesAsync_InsertsMissingAndUpdatesOnlyIdentityColumns()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using TestSqliteContextFactory factory = new();
        (_, Guid workspaceId) = await factory.SeedWorkspaceAsync(ct);
        DateTimeOffset t0 = new(2026, 6, 1, 10, 0, 0, TimeSpan.Zero);
        FakeTimeProvider timeProvider = new(t0);
        ViewerLoyaltyStore store = new(factory, timeProvider);

        await store.FlushIdentityUpdatesAsync([], ct);
        _ = await store.AdjustPointsAsync(workspaceId, "twitch", "u1", 500, ct);
        await store.AddWatchTimeAndXpAsync(workspaceId, "twitch", "u1", 300, 75, ct);

        DateTimeOffset t1 = t0.AddMinutes(10);
        await store.FlushIdentityUpdatesAsync(
        [
            new ViewerIdentityFlushItem(workspaceId, "TWITCH", "U1", "alice_new", "AliceNew", t1),
            new ViewerIdentityFlushItem(workspaceId, "twitch", "u2", "bob", "Bob", t1),
        ], ct);

        ViewerLoyaltyProfile? p1 = await store.GetProfileAsync(workspaceId, "twitch", "u1", ct);
        ViewerLoyaltyProfile? p2 = await store.GetProfileAsync(workspaceId, "twitch", "u2", ct);

        _ = p1.Should().NotBeNull();
        _ = p1!.LastKnownLogin.Should().Be("alice_new");
        _ = p1.LastKnownDisplayName.Should().Be("AliceNew");
        _ = p1.Points.Should().Be(500);
        _ = p1.WatchTimeSeconds.Should().Be(300);
        _ = p1.ChatXp.Should().Be(75);
        _ = p1.UpdatedAtUtc.Should().Be(t1);

        _ = p2.Should().NotBeNull();
        _ = p2!.LastKnownLogin.Should().Be("bob");
    }
    #endregion

    #region FlushTelemetryDeltasAsync
    [Fact]
    [Trait("Member", "FlushTelemetryDeltasAsync")]
    public async Task FlushTelemetryDeltasAsync_CoalescesAndAtomicallyIncrementsExistingAndMissingRows()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using TestSqliteContextFactory factory = new();
        (_, Guid workspaceId) = await factory.SeedWorkspaceAsync(ct);
        DateTimeOffset t0 = new(2026, 6, 2, 10, 0, 0, TimeSpan.Zero);
        FakeTimeProvider timeProvider = new(t0);
        ViewerLoyaltyStore store = new(factory, timeProvider);

        await store.FlushTelemetryDeltasAsync([], ct);
        _ = await store.GetOrCreateProfileAsync(workspaceId, "twitch", "u1", "alice", "Alice", ct);

        DateTimeOffset act1 = t0.AddMinutes(3);
        DateTimeOffset act2 = t0.AddMinutes(5);
        await store.FlushTelemetryDeltasAsync(
        [
            new ViewerTelemetryFlushItem(workspaceId, "twitch", "u1", 60, 10, act1),
            new ViewerTelemetryFlushItem(workspaceId, "TWITCH", "U1", 120, 20, act2),
            new ViewerTelemetryFlushItem(workspaceId, "twitch", "u_new", 45, 5, act2),
        ], ct);

        ViewerLoyaltyProfile? p1 = await store.GetProfileAsync(workspaceId, "twitch", "u1", ct);
        ViewerLoyaltyProfile? pNew = await store.GetProfileAsync(workspaceId, "twitch", "u_new", ct);

        _ = p1.Should().NotBeNull();
        _ = p1!.WatchTimeSeconds.Should().Be(180);
        _ = p1.ChatXp.Should().Be(30);
        _ = p1.LastActivityAtUtc.Should().Be(act2);

        _ = pNew.Should().NotBeNull();
        _ = pNew!.WatchTimeSeconds.Should().Be(45);
        _ = pNew.ChatXp.Should().Be(5);
    }
    #endregion

    #region RecordFollowAsync
    [Fact]
    [Trait("Member", "RecordFollowAsync")]
    public async Task RecordFollowAsync_IsIdempotentAndPreservesFirstFollowedAtUtc()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using TestSqliteContextFactory factory = new();
        (_, Guid workspaceId) = await factory.SeedWorkspaceAsync(ct);
        DateTimeOffset t0 = new(2026, 6, 3, 12, 0, 0, TimeSpan.Zero);
        ViewerLoyaltyStore store = new(factory, new FakeTimeProvider(t0));

        _ = (await store.HasEverFollowedAsync(workspaceId, "twitch", "u1", ct)).Should().BeFalse();

        FollowRecordResult first = await store.RecordFollowAsync(workspaceId, "twitch", "u1", "alice", "Alice", t0, ct);
        _ = first.IsFirstEverFollow.Should().BeTrue();
        _ = first.FirstFollowedAtUtc.Should().Be(t0);
        _ = first.Profile.HasEverFollowed.Should().BeTrue();
        _ = (await store.HasEverFollowedAsync(workspaceId, "twitch", "u1", ct)).Should().BeTrue();

        FollowRecordResult repeat = await store.RecordFollowAsync(workspaceId, "twitch", "u1", "alice_2", "Alice 2", t0.AddDays(10), ct);
        _ = repeat.IsFirstEverFollow.Should().BeFalse();
        _ = repeat.FirstFollowedAtUtc.Should().Be(t0);
        _ = repeat.Profile.FirstFollowedAtUtc.Should().Be(t0);
        _ = repeat.Profile.LastKnownLogin.Should().Be("alice_2");
    }
    #endregion

    #region TryTransferPointsAsync
    [Fact]
    [Trait("Member", "TryTransferPointsAsync")]
    public async Task TryTransferPointsAsync_TransfersAtomicallyAndRejectsInvalidOrInsufficient()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using TestSqliteContextFactory factory = new();
        (_, Guid workspaceId) = await factory.SeedWorkspaceAsync(ct);
        ViewerLoyaltyStore store = new(factory, TimeProvider.System);

        _ = await store.SetPointsAsync(workspaceId, "twitch", "sender", 100, ct);

        PointTransferResult selfResult = await store.TryTransferPointsAsync(workspaceId, "twitch", "sender", "SENDER", 10, ct);
        PointTransferResult negativeResult = await store.TryTransferPointsAsync(workspaceId, "twitch", "sender", "receiver", -5, ct);
        PointTransferResult insufficientResult = await store.TryTransferPointsAsync(workspaceId, "twitch", "sender", "receiver", 101, ct);
        PointTransferResult successResult = await store.TryTransferPointsAsync(workspaceId, "TWITCH", "sender", "receiver", 40, ct);

        _ = selfResult.Succeeded.Should().BeFalse();
        _ = negativeResult.Succeeded.Should().BeFalse();
        _ = insufficientResult.Succeeded.Should().BeFalse();
        _ = successResult.Succeeded.Should().BeTrue();
        _ = successResult.FromProfile!.Points.Should().Be(60);
        _ = successResult.ToProfile!.Points.Should().Be(40);
    }
    #endregion

    #region ApplyInactivityDecayAsync
    [Fact]
    [Trait("Member", "ApplyInactivityDecayAsync")]
    public async Task ApplyInactivityDecayAsync_AppliesPercentageAndFlatWithFloorWithoutBumpingLastActivity()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using TestSqliteContextFactory factory = new();
        (_, Guid workspaceId) = await factory.SeedWorkspaceAsync(ct);
        DateTimeOffset now = new(2026, 6, 30, 0, 0, 0, TimeSpan.Zero);
        DateTimeOffset oldActivity = now.AddDays(-40);
        DateTimeOffset recentActivity = now.AddDays(-5);
        ViewerLoyaltyStore store = new(factory, new FakeTimeProvider(now));

        _ = await store.SetPointsAsync(workspaceId, "twitch", "inactive_high", 200, ct);
        _ = await store.SetPointsAsync(workspaceId, "twitch", "inactive_low", 25, ct);
        _ = await store.SetPointsAsync(workspaceId, "twitch", "active_user", 200, ct);

        await store.FlushTelemetryDeltasAsync(
        [
            new ViewerTelemetryFlushItem(workspaceId, "twitch", "inactive_high", 0, 0, oldActivity),
            new ViewerTelemetryFlushItem(workspaceId, "twitch", "inactive_low", 0, 0, oldActivity),
            new ViewerTelemetryFlushItem(workspaceId, "twitch", "active_user", 0, 0, recentActivity),
        ], ct);

        DateTimeOffset cutoff = now.AddDays(-30);
        InactivityDecayResult pctResult = await store.ApplyInactivityDecayAsync(workspaceId, cutoff, LoyaltyDecayMode.Percentage, 10m, 20L, ct);

        _ = pctResult.AffectedProfilesCount.Should().Be(2);
        _ = pctResult.TotalPointsDecayed.Should().Be(22L); // 200->180 (20) + 25->23 (2)

        ViewerLoyaltyProfile? highAfterPct = await store.GetProfileAsync(workspaceId, "twitch", "inactive_high", ct);
        ViewerLoyaltyProfile? activeAfterPct = await store.GetProfileAsync(workspaceId, "twitch", "active_user", ct);
        _ = highAfterPct!.Points.Should().Be(180);
        _ = highAfterPct.LastActivityAtUtc.Should().Be(oldActivity);
        _ = activeAfterPct!.Points.Should().Be(200);

        InactivityDecayResult flatResult = await store.ApplyInactivityDecayAsync(workspaceId, cutoff, LoyaltyDecayMode.Flat, 50m, 20L, ct);
        _ = flatResult.AffectedProfilesCount.Should().Be(2);
        _ = (await store.GetProfileAsync(workspaceId, "twitch", "inactive_high", ct))!.Points.Should().Be(130);
        _ = (await store.GetProfileAsync(workspaceId, "twitch", "inactive_low", ct))!.Points.Should().Be(20);
    }
    #endregion

    #region MergeProfilesAsync
    [Fact]
    [Trait("Member", "MergeProfilesAsync")]
    public async Task MergeProfilesAsync_SumsBalancesMergesTimestampsTransfersCustomGroupsWithDeduplicationAndDeletesSource()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using TestSqliteContextFactory factory = new();
        (_, Guid workspaceId) = await factory.SeedWorkspaceAsync(ct);
        DateTimeOffset t0 = new(2026, 6, 1, 10, 0, 0, TimeSpan.Zero);
        ViewerLoyaltyStore store = new(factory, new FakeTimeProvider(t0));

        _ = await store.SetPointsAsync(workspaceId, "twitch", "src", 150, ct);
        _ = await store.SetPointsAsync(workspaceId, "twitch", "dst", 250, ct);
        await store.FlushTelemetryDeltasAsync(
        [
            new ViewerTelemetryFlushItem(workspaceId, "twitch", "src", 100, 40, t0.AddHours(5)),
            new ViewerTelemetryFlushItem(workspaceId, "twitch", "dst", 200, 60, t0.AddHours(2)),
        ], ct);
        _ = await store.RecordFollowAsync(workspaceId, "twitch", "src", "src_user", "Src", t0, ct);

        Guid sharedCustomGroupId = Guid.CreateVersion7();
        Guid sourceOnlyCustomGroupId = Guid.CreateVersion7();
        Guid platformMappedGroupId = Guid.CreateVersion7();

        await using (StreamActionsDbContext db = factory.CreateDbContext())
        {
            db.PermissionGroups.AddRange(
                new PermissionGroup { Id = sharedCustomGroupId, WorkspaceId = workspaceId, Name = "VIP Club", MappedPlatformDesignation = null },
                new PermissionGroup { Id = sourceOnlyCustomGroupId, WorkspaceId = workspaceId, Name = "Founders", MappedPlatformDesignation = null },
                new PermissionGroup { Id = platformMappedGroupId, WorkspaceId = workspaceId, Name = "Moderators", MappedPlatformDesignation = "moderator" });

            db.PermissionGroupMembers.AddRange(
                new PermissionGroupMember { Id = Guid.CreateVersion7(), GroupId = sharedCustomGroupId, PlatformId = "twitch", PlatformUserId = "src", AddedAtUtc = t0 },
                new PermissionGroupMember { Id = Guid.CreateVersion7(), GroupId = sharedCustomGroupId, PlatformId = "twitch", PlatformUserId = "dst", AddedAtUtc = t0 },
                new PermissionGroupMember { Id = Guid.CreateVersion7(), GroupId = sourceOnlyCustomGroupId, PlatformId = "twitch", PlatformUserId = "src", AddedAtUtc = t0 },
                new PermissionGroupMember { Id = Guid.CreateVersion7(), GroupId = platformMappedGroupId, PlatformId = "twitch", PlatformUserId = "src", AddedAtUtc = t0 });

            _ = await db.SaveChangesAsync(ct);
        }

        ViewerProfileMergeResult merge = await store.MergeProfilesAsync(workspaceId, "twitch", "src", "twitch", "dst", ct);

        _ = merge.SourceExisted.Should().BeTrue();
        _ = merge.TransferredGroupCount.Should().Be(1);
        _ = merge.MergedProfile.Should().NotBeNull();
        _ = merge.MergedProfile!.Points.Should().Be(400);
        _ = merge.MergedProfile.WatchTimeSeconds.Should().Be(300);
        _ = merge.MergedProfile.ChatXp.Should().Be(100);
        _ = merge.MergedProfile.HasEverFollowed.Should().BeTrue();
        _ = merge.MergedProfile.FirstFollowedAtUtc.Should().Be(t0);
        _ = merge.MergedProfile.LastActivityAtUtc.Should().Be(t0.AddHours(5));

        ViewerLoyaltyProfile? reparentedSource = await store.GetProfileAsync(workspaceId, "twitch", "src", ct);
        _ = reparentedSource.Should().NotBeNull();
        _ = reparentedSource!.Id.Should().Be(merge.MergedProfile.Id);
        _ = reparentedSource.Points.Should().Be(400);

        await using StreamActionsDbContext verifyDb = factory.CreateDbContext();
        _ = (await verifyDb.WorkspaceViewerProfiles.CountAsync(x => x.WorkspaceId == workspaceId, ct)).Should().Be(1);
        _ = (await verifyDb.WorkspaceViewerIdentities.CountAsync(x => (x.WorkspaceId == workspaceId) && (x.ViewerProfileId == merge.MergedProfile.Id), ct)).Should().Be(2);
        List<PermissionGroupMember> dstMembers = await verifyDb.PermissionGroupMembers
            .Where(m => m.PlatformUserId == "dst")
            .ToListAsync(ct);
        _ = dstMembers.Select(static m => m.GroupId).Should().BeEquivalentTo([sharedCustomGroupId, sourceOnlyCustomGroupId]);
        _ = (await verifyDb.PermissionGroupMembers.CountAsync(m => m.GroupId == sharedCustomGroupId, ct)).Should().Be(1);
    }
    #endregion

    #region DeleteViewerDataAsync
    [Fact]
    [Trait("Member", "DeleteViewerDataAsync")]
    public async Task DeleteViewerDataAsync_ErasesAllViewerRecordsAndLeavesOtherViewersIntact()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using TestSqliteContextFactory factory = new();
        (_, Guid workspaceId) = await factory.SeedWorkspaceAsync(ct);
        DateTimeOffset t0 = new(2026, 6, 10, 12, 0, 0, TimeSpan.Zero);
        ViewerLoyaltyStore store = new(factory, new FakeTimeProvider(t0));

        _ = await store.GetOrCreateProfileAsync(workspaceId, "twitch", "target_u", "target", "Target", ct);
        _ = await store.GetOrCreateProfileAsync(workspaceId, "twitch", "keep_u", "keep", "Keep", ct);

        Guid groupId = Guid.CreateVersion7();
        Guid itemId = Guid.CreateVersion7();

        await using (StreamActionsDbContext db = factory.CreateDbContext())
        {
            _ = db.PermissionGroups.Add(new PermissionGroup { Id = groupId, WorkspaceId = workspaceId, Name = "Custom" });
            db.PermissionGroupMembers.AddRange(
                new PermissionGroupMember { Id = Guid.CreateVersion7(), GroupId = groupId, PlatformId = "twitch", PlatformUserId = "target_u", AddedAtUtc = t0 },
                new PermissionGroupMember { Id = Guid.CreateVersion7(), GroupId = groupId, PlatformId = "twitch", PlatformUserId = "keep_u", AddedAtUtc = t0 });

            _ = db.UserPermissionOverrides.Add(new UserPermissionOverride { Id = Guid.CreateVersion7(), WorkspaceId = workspaceId, PlatformId = "twitch", PlatformUserId = "target_u", PermissionKey = "cmd.x", State = PermissionState.Allow });
            _ = db.WorkspacePlatformRoleRosters.Add(new WorkspacePlatformRoleRoster { Id = Guid.CreateVersion7(), WorkspaceId = workspaceId, PlatformId = "twitch", PlatformUserId = "target_u", UpdatedAtUtc = t0 });
            _ = db.UserModerationRecords.Add(new UserModerationRecord { Id = Guid.CreateVersion7(), WorkspaceId = workspaceId, PlatformId = "twitch", PlatformUserId = "target_u", Username = "target", FilterCategory = ModerationFilterCategory.Links, StrikeCount = 1, UpdatedAtUtc = t0 });
            _ = db.ModerationPermits.Add(new ModerationPermit { Id = Guid.CreateVersion7(), WorkspaceId = workspaceId, PlatformId = "twitch", PlatformUserId = "target_u", ExpiresAtUtc = t0.AddHours(1), GrantedAtUtc = t0 });
            _ = db.WorkspaceLoyaltyStoreItems.Add(new WorkspaceLoyaltyStoreItem { Id = itemId, WorkspaceId = workspaceId, Slug = "sfx", Title = "SFX", CostPoints = 10, RoutineJson = "{}", IsEnabled = true, CreatedAtUtc = t0, UpdatedAtUtc = t0 });
            _ = db.WorkspaceLoyaltyRedemptions.Add(new WorkspaceLoyaltyRedemption { Id = Guid.CreateVersion7(), WorkspaceId = workspaceId, StoreItemId = itemId, ItemSlug = "sfx", ItemTitle = "SFX", PlatformId = "twitch", PlatformUserId = "target_u", RedeemerLogin = "target", RedeemerDisplayName = "Target", CostPoints = 10, Status = LoyaltyRedemptionStatus.Fulfilled, RedeemedAtUtc = t0 });
            db.WorkspaceAuditLogs.AddRange(
                new WorkspaceAuditLog { Id = Guid.CreateVersion7(), WorkspaceId = workspaceId, ActorDisplayName = "target", Source = AuditSource.ChatCommand, ActionType = "CommandRun", EntityId = "target_u", TimestampUtc = t0 },
                new WorkspaceAuditLog { Id = Guid.CreateVersion7(), WorkspaceId = workspaceId, ActorDisplayName = "admin", Source = AuditSource.WebUI, ActionType = "ConfigUpdate", EntityId = "target_u", TimestampUtc = t0 });

            _ = await db.SaveChangesAsync(ct);
        }

        ViewerDataErasureResult erasure = await store.DeleteViewerDataAsync(workspaceId, "TWITCH", "target_u", ct);

        _ = erasure.ProfilesDeleted.Should().Be(1);
        _ = erasure.ModerationRecordsDeleted.Should().Be(1);
        _ = erasure.ModerationPermitsDeleted.Should().Be(1);
        _ = erasure.GroupMembershipsDeleted.Should().Be(1);
        _ = erasure.PermissionOverridesDeleted.Should().Be(1);
        _ = erasure.PlatformRoleRostersDeleted.Should().Be(1);
        _ = erasure.RedemptionsDeleted.Should().Be(1);
        _ = erasure.AuditLogsDeleted.Should().Be(1);
        _ = erasure.TotalRecordsDeleted.Should().Be(8);

        await using StreamActionsDbContext verifyDb = factory.CreateDbContext();
        _ = (await verifyDb.WorkspaceViewerProfiles.CountAsync(x => x.WorkspaceId == workspaceId, ct)).Should().Be(1);
        _ = (await verifyDb.PermissionGroupMembers.CountAsync(x => x.GroupId == groupId, ct)).Should().Be(1);
        _ = (await verifyDb.WorkspaceAuditLogs.CountAsync(x => x.WorkspaceId == workspaceId, ct)).Should().Be(1);
    }
    #endregion
}
