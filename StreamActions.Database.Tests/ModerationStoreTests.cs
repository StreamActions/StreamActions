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
using StreamActions.Core.Entities.Workspaces;
using StreamActions.Core.Moderation;
using StreamActions.Database.Services;
using Xunit;

namespace StreamActions.Database.Tests;

public sealed class ModerationStoreTests
{
    #region GetSettingsAsync
    [Fact]
    [Trait("Member", "GetSettingsAsync")]
    public async Task GetSettingsAsync_WhenNotPersisted_ReturnsNull()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using TestSqliteContextFactory factory = new();
        (_, Guid workspaceId) = await factory.SeedWorkspaceAsync(ct);
        ModerationStore store = new(factory, new FakeTimeProvider());

        WorkspaceModerationSettings? settings = await store.GetSettingsAsync(workspaceId, ct);
        _ = settings.Should().BeNull();
    }
    #endregion

    #region GetOrCreateSettingsAsync
    [Fact]
    [Trait("Member", "GetOrCreateSettingsAsync")]
    public async Task GetOrCreateSettingsAsync_CreatesDefaultAndReturnsExistingWithoutOverwrite()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using TestSqliteContextFactory factory = new();
        (_, Guid workspaceId) = await factory.SeedWorkspaceAsync(ct);
        DateTimeOffset t0 = new(2026, 8, 1, 10, 0, 0, TimeSpan.Zero);
        FakeTimeProvider timeProvider = new(t0);
        ModerationStore store = new(factory, timeProvider);

        WorkspaceModerationSettings created = await store.GetOrCreateSettingsAsync(workspaceId, ct);
        _ = created.WorkspaceId.Should().Be(workspaceId);
        _ = created.IsEnabled.Should().BeTrue();
        _ = created.LinkFilterMode.Should().Be(LinkFilterMode.Strict);
        _ = created.UpdatedAtUtc.Should().Be(t0);

        created.CapsFilterEnabled = true;
        created.CapsMinLength = 25;
        timeProvider.Advance(TimeSpan.FromMinutes(5));
        _ = await store.UpsertSettingsAsync(created, ct);

        timeProvider.Advance(TimeSpan.FromMinutes(10));
        WorkspaceModerationSettings fetched = await store.GetOrCreateSettingsAsync(workspaceId, ct);
        _ = fetched.CapsFilterEnabled.Should().BeTrue();
        _ = fetched.CapsMinLength.Should().Be(25);
        _ = fetched.UpdatedAtUtc.Should().Be(t0);
    }
    #endregion

    #region UpsertSettingsAsync
    [Fact]
    [Trait("Member", "UpsertSettingsAsync")]
    public async Task UpsertSettingsAsync_InsertsAndUpdatesAllFields()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using TestSqliteContextFactory factory = new();
        (_, Guid workspaceId) = await factory.SeedWorkspaceAsync(ct);
        DateTimeOffset t0 = new(2026, 8, 2, 12, 0, 0, TimeSpan.Zero);
        FakeTimeProvider timeProvider = new(t0);
        ModerationStore store = new(factory, timeProvider);

        WorkspaceModerationSettings initial = new()
        {
            WorkspaceId = workspaceId,
            IsEnabled = true,
            LinkFilterEnabled = false,
            LinkFilterMode = LinkFilterMode.Basic,
            AllowedDomainsJson = """["example.com"]""",
            LockdownActive = true,
            LockdownPolicy = LockdownPolicy.TimeoutAllNonExempt,
            LockdownTimeoutSeconds = 120,
            LockdownActivatedAtUtc = t0,
            LockdownExpiresAtUtc = t0.AddMinutes(15),
            LockdownReason = "Raid defense",
            BurstShieldAutoPunishAccounts = true,
            BurstShieldAutoPunishAction = ModerationActionType.PermanentBan,
        };

        WorkspaceModerationSettings inserted = await store.UpsertSettingsAsync(initial, ct);
        _ = inserted.LinkFilterMode.Should().Be(LinkFilterMode.Basic);
        _ = inserted.UpdatedAtUtc.Should().Be(t0);
        _ = inserted.LockdownReason.Should().Be("Raid defense");

        timeProvider.Advance(TimeSpan.FromMinutes(20));
        inserted.LinkFilterMode = LinkFilterMode.Moderate;
        inserted.LockdownActive = false;
        inserted.LockdownReason = null;
        inserted.UpdatedAtUtc = default;

        WorkspaceModerationSettings updated = await store.UpsertSettingsAsync(inserted, ct);
        _ = updated.LinkFilterMode.Should().Be(LinkFilterMode.Moderate);
        _ = updated.LockdownActive.Should().BeFalse();
        _ = updated.LockdownReason.Should().BeNull();
        _ = updated.UpdatedAtUtc.Should().Be(t0.AddMinutes(20));

        WorkspaceModerationSettings? persisted = await store.GetSettingsAsync(workspaceId, ct);
        _ = persisted.Should().NotBeNull();
        _ = persisted.LinkFilterMode.Should().Be(LinkFilterMode.Moderate);
        _ = persisted.AllowedDomainsJson.Should().Be("""["example.com"]""");
        _ = persisted.BurstShieldAutoPunishAction.Should().Be(ModerationActionType.PermanentBan);
    }
    #endregion

    #region FilterRules
    [Fact]
    [Trait("Member", "GetFilterRulesAsync")]
    public async Task FilterRules_CrudAndOrderingByPriorityThenCreatedAt_WorkAcrossWorkspaces()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using TestSqliteContextFactory factory = new();
        (_, Guid workspaceA) = await factory.SeedWorkspaceAsync(ct);
        (_, Guid workspaceB) = await factory.SeedWorkspaceAsync(ct);
        DateTimeOffset t0 = new(2026, 8, 3, 9, 0, 0, TimeSpan.Zero);
        FakeTimeProvider timeProvider = new(t0);
        ModerationStore store = new(factory, timeProvider);

        ModerationFilterRule ruleSecondPriority = await store.UpsertFilterRuleAsync(new ModerationFilterRule
        {
            WorkspaceId = workspaceA,
            Name = "Low priority",
            Category = ModerationFilterCategory.BannedPhrases,
            RuleType = ModerationFilterRuleType.Phrase,
            Pattern = "badword",
            Priority = 20,
            RequiredGamePattern = "Just Chatting",
        }, ct);

        timeProvider.Advance(TimeSpan.FromSeconds(10));
        ModerationFilterRule ruleSamePriorityLater = await store.UpsertFilterRuleAsync(new ModerationFilterRule
        {
            WorkspaceId = workspaceA,
            Name = "High priority later",
            Category = ModerationFilterCategory.Regex,
            RuleType = ModerationFilterRuleType.Regex,
            Pattern = @"\bspam\b",
            Priority = 5,
            CreatedAtUtc = t0.AddMinutes(2),
        }, ct);

        ModerationFilterRule ruleSamePriorityEarlier = await store.UpsertFilterRuleAsync(new ModerationFilterRule
        {
            WorkspaceId = workspaceA,
            Name = "High priority earlier",
            Category = ModerationFilterCategory.Links,
            RuleType = ModerationFilterRuleType.Link,
            Pattern = "evil.example",
            Priority = 5,
            CreatedAtUtc = t0.AddMinutes(1),
        }, ct);

        ModerationFilterRule otherWorkspaceRule = await store.UpsertFilterRuleAsync(new ModerationFilterRule
        {
            WorkspaceId = workspaceB,
            Name = "Other workspace",
            Category = ModerationFilterCategory.BannedPhrases,
            RuleType = ModerationFilterRuleType.Phrase,
            Pattern = "other",
            Priority = 1,
        }, ct);

        IReadOnlyList<ModerationFilterRule> rulesA = await store.GetFilterRulesAsync(workspaceA, ct);
        _ = rulesA.Select(static r => r.Id).Should().Equal(
            ruleSamePriorityEarlier.Id,
            ruleSamePriorityLater.Id,
            ruleSecondPriority.Id);

        ModerationFilterRule? fetchedById = await store.GetFilterRuleByIdAsync(workspaceA, ruleSecondPriority.Id, ct);
        _ = fetchedById.Should().NotBeNull();
        _ = fetchedById!.RequiredGamePattern.Should().Be("Just Chatting");
        _ = (await store.GetFilterRuleByIdAsync(workspaceA, otherWorkspaceRule.Id, ct)).Should().BeNull();

        timeProvider.Advance(TimeSpan.FromMinutes(5));
        ModerationFilterRule updated = await store.UpsertFilterRuleAsync(new ModerationFilterRule
        {
            Id = ruleSecondPriority.Id,
            WorkspaceId = workspaceA,
            Name = "Low priority updated",
            Category = ModerationFilterCategory.BannedPhrases,
            RuleType = ModerationFilterRuleType.Phrase,
            Pattern = "updated-pattern",
            Priority = 1,
        }, ct);
        _ = updated.CreatedAtUtc.Should().Be(ruleSecondPriority.CreatedAtUtc);
        _ = updated.UpdatedAtUtc.Should().Be(t0.AddSeconds(10).AddMinutes(5));

        _ = (await store.DeleteFilterRuleAsync(workspaceA, otherWorkspaceRule.Id, ct)).Should().BeFalse();
        _ = (await store.DeleteFilterRuleAsync(workspaceA, ruleSecondPriority.Id, ct)).Should().BeTrue();
        _ = (await store.DeleteFilterRuleAsync(workspaceA, ruleSecondPriority.Id, ct)).Should().BeFalse();
        _ = (await store.GetFilterRuleByIdAsync(workspaceA, ruleSecondPriority.Id, ct)).Should().BeNull();
    }
    #endregion

    #region UserModerationRecords
    [Fact]
    [Trait("Member", "UpsertUserRecordAsync")]
    public async Task UserRecords_NormalizesIdentifiers_UpsertsByUniqueKey_AndResetsStrikes()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using TestSqliteContextFactory factory = new();
        (_, Guid workspaceId) = await factory.SeedWorkspaceAsync(ct);
        DateTimeOffset t0 = new(2026, 8, 4, 14, 0, 0, TimeSpan.Zero);
        FakeTimeProvider timeProvider = new(t0);
        ModerationStore store = new(factory, timeProvider);

        UserModerationRecord linksRecord = await store.UpsertUserRecordAsync(new UserModerationRecord
        {
            WorkspaceId = workspaceId,
            PlatformId = "  TwItCh ",
            PlatformUserId = " User-ABC ",
            Username = "viewer1",
            FilterCategory = ModerationFilterCategory.Links,
            StrikeCount = 2,
            LastOffenseAtUtc = t0,
            LastActionType = ModerationActionType.Timeout,
        }, ct);

        _ = linksRecord.PlatformId.Should().Be("twitch");
        _ = linksRecord.PlatformUserId.Should().Be("user-abc");

        timeProvider.Advance(TimeSpan.FromMinutes(1));
        UserModerationRecord upsertedByKey = await store.UpsertUserRecordAsync(new UserModerationRecord
        {
            WorkspaceId = workspaceId,
            PlatformId = "twitch",
            PlatformUserId = "USER-ABC",
            Username = "viewer1_renamed",
            FilterCategory = ModerationFilterCategory.Links,
            StrikeCount = 3,
            LastOffenseAtUtc = t0.AddMinutes(1),
            LastActionType = ModerationActionType.Timeout,
        }, ct);

        _ = upsertedByKey.Id.Should().Be(linksRecord.Id);
        _ = upsertedByKey.StrikeCount.Should().Be(3);

        timeProvider.Advance(TimeSpan.FromMinutes(1));
        _ = await store.UpsertUserRecordAsync(new UserModerationRecord
        {
            WorkspaceId = workspaceId,
            PlatformId = "TWITCH",
            PlatformUserId = "user-abc",
            Username = "viewer1_renamed",
            FilterCategory = ModerationFilterCategory.BannedPhrases,
            StrikeCount = 1,
            LastOffenseAtUtc = t0.AddMinutes(2),
            LastActionType = ModerationActionType.WarnOnly,
        }, ct);

        _ = await store.UpsertUserRecordAsync(new UserModerationRecord
        {
            WorkspaceId = workspaceId,
            PlatformId = "youtube",
            PlatformUserId = "yt-999",
            Username = "other",
            FilterCategory = ModerationFilterCategory.Links,
            StrikeCount = 4,
            LastOffenseAtUtc = t0.AddMinutes(2),
            LastActionType = ModerationActionType.Timeout,
        }, ct);

        UserModerationRecord? fetched = await store.GetUserRecordAsync(
            workspaceId,
            "TWITCH",
            " user-abc ",
            ModerationFilterCategory.Links,
            ct);
        _ = fetched.Should().NotBeNull();
        _ = fetched!.Username.Should().Be("viewer1_renamed");
        _ = fetched.StrikeCount.Should().Be(3);

        IReadOnlyList<UserModerationRecord> twitchUserRecords = await store.GetUserRecordsAsync(
            workspaceId,
            platformId: " Twitch ",
            platformUserId: "USER-ABC",
            cancellationToken: ct);
        _ = twitchUserRecords.Should().HaveCount(2);
        _ = twitchUserRecords[0].FilterCategory.Should().Be(ModerationFilterCategory.BannedPhrases);

        int singleCategoryReset = await store.ResetUserStrikesAsync(
            workspaceId,
            " twitch ",
            " USER-ABC ",
            ModerationFilterCategory.Links,
            ct);
        _ = singleCategoryReset.Should().Be(1);

        UserModerationRecord? afterSingleReset = await store.GetUserRecordAsync(
            workspaceId,
            "twitch",
            "user-abc",
            ModerationFilterCategory.Links,
            ct);
        _ = afterSingleReset!.StrikeCount.Should().Be(0);
        _ = afterSingleReset.LastOffenseAtUtc.Should().BeNull();

        int remainingReset = await store.ResetUserStrikesAsync(
            workspaceId,
            "twitch",
            "user-abc",
            filterCategory: null,
            ct);
        _ = remainingReset.Should().Be(1);

        int zeroReset = await store.ResetUserStrikesAsync(workspaceId, "twitch", "user-abc", null, ct);
        _ = zeroReset.Should().Be(0);

        IReadOnlyList<UserModerationRecord> allWorkspaceRecords = await store.GetUserRecordsAsync(workspaceId, cancellationToken: ct);
        _ = allWorkspaceRecords.Should().HaveCount(3);
    }

    [Fact]
    [Trait("Member", "UpsertUserRecordAsync")]
    public async Task UpsertUserRecordAsync_WhenExplicitNewIdMatchesExistingUniqueKey_ReplacesIdCleanly()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using TestSqliteContextFactory factory = new();
        (_, Guid workspaceId) = await factory.SeedWorkspaceAsync(ct);
        ModerationStore store = new(factory, new FakeTimeProvider());

        UserModerationRecord first = await store.UpsertUserRecordAsync(new UserModerationRecord
        {
            WorkspaceId = workspaceId,
            PlatformId = "twitch",
            PlatformUserId = "u1",
            Username = "alice",
            FilterCategory = ModerationFilterCategory.Links,
            StrikeCount = 1,
        }, ct);

        Guid replacementId = Guid.CreateVersion7();
        UserModerationRecord replaced = await store.UpsertUserRecordAsync(new UserModerationRecord
        {
            Id = replacementId,
            WorkspaceId = workspaceId,
            PlatformId = "TWITCH",
            PlatformUserId = " U1 ",
            Username = "alice",
            FilterCategory = ModerationFilterCategory.Links,
            StrikeCount = 2,
        }, ct);

        _ = replaced.Id.Should().Be(replacementId);
        _ = replaced.Id.Should().NotBe(first.Id);
        _ = (await store.GetUserRecordsAsync(workspaceId, cancellationToken: ct)).Should().ContainSingle();
    }
    #endregion

    #region Permits
    [Fact]
    [Trait("Member", "TryConsumePermitAsync")]
    public async Task Permits_SupportsMultiUseConsumption_Expiry_Revocation_AndPruning()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using TestSqliteContextFactory factory = new();
        (_, Guid workspaceA) = await factory.SeedWorkspaceAsync(ct);
        (_, Guid workspaceB) = await factory.SeedWorkspaceAsync(ct);
        DateTimeOffset t0 = new(2026, 8, 5, 16, 0, 0, TimeSpan.Zero);
        FakeTimeProvider timeProvider = new(t0);
        ModerationStore store = new(factory, timeProvider);

        ModerationPermit multiUse = await store.UpsertPermitAsync(new ModerationPermit
        {
            WorkspaceId = workspaceA,
            PlatformId = " TwItCh ",
            PlatformUserId = " User-1 ",
            Username = "viewer1",
            FilterCategory = ModerationFilterCategory.Links,
            RemainingUses = 2,
            ExpiresAtUtc = t0.AddMinutes(10),
            GrantedByUserId = "mod1",
        }, ct);

        ModerationPermit alreadyExpired = await store.UpsertPermitAsync(new ModerationPermit
        {
            WorkspaceId = workspaceA,
            PlatformId = "twitch",
            PlatformUserId = "user-2",
            FilterCategory = ModerationFilterCategory.Links,
            RemainingUses = 1,
            ExpiresAtUtc = t0.AddMinutes(-1),
        }, ct);

        ModerationPermit exhausted = await store.UpsertPermitAsync(new ModerationPermit
        {
            WorkspaceId = workspaceB,
            PlatformId = "twitch",
            PlatformUserId = "user-3",
            FilterCategory = ModerationFilterCategory.Links,
            RemainingUses = 0,
            ExpiresAtUtc = t0.AddMinutes(30),
        }, ct);

        ModerationPermit toRevoke = await store.UpsertPermitAsync(new ModerationPermit
        {
            WorkspaceId = workspaceA,
            PlatformId = "twitch",
            PlatformUserId = "user-4",
            FilterCategory = ModerationFilterCategory.BannedPhrases,
            RemainingUses = 3,
            ExpiresAtUtc = t0.AddMinutes(20),
        }, ct);

        IReadOnlyList<ModerationPermit> active = await store.GetActivePermitsAsync(workspaceA, cancellationToken: ct);
        _ = active.Select(static p => p.Id).Should().Equal(multiUse.Id, toRevoke.Id);

        _ = (await store.TryConsumePermitAsync(workspaceA, "TWITCH", " user-1 ", ModerationFilterCategory.BannedPhrases, cancellationToken: ct)).Should().BeFalse();
        _ = (await store.TryConsumePermitAsync(workspaceA, "TWITCH", " user-1 ", ModerationFilterCategory.Links, cancellationToken: ct)).Should().BeTrue();

        IReadOnlyList<ModerationPermit> afterFirstUse = await store.GetActivePermitsAsync(workspaceA, "twitch", "user-1", cancellationToken: ct);
        _ = afterFirstUse.Should().ContainSingle();
        _ = afterFirstUse[0].RemainingUses.Should().Be(1);

        _ = (await store.TryConsumePermitAsync(workspaceA, "twitch", "user-1", ModerationFilterCategory.Links, cancellationToken: ct)).Should().BeTrue();
        _ = (await store.TryConsumePermitAsync(workspaceA, "twitch", "user-1", ModerationFilterCategory.Links, cancellationToken: ct)).Should().BeFalse();

        _ = (await store.RevokePermitAsync(workspaceB, toRevoke.Id, ct)).Should().BeFalse();
        _ = (await store.RevokePermitAsync(workspaceA, toRevoke.Id, ct)).Should().BeTrue();

        ModerationPermit expiringSoon = await store.UpsertPermitAsync(new ModerationPermit
        {
            WorkspaceId = workspaceA,
            PlatformId = "twitch",
            PlatformUserId = "user-5",
            FilterCategory = ModerationFilterCategory.Links,
            RemainingUses = 1,
            ExpiresAtUtc = t0.AddMinutes(5),
        }, ct);

        timeProvider.Advance(TimeSpan.FromMinutes(6));
        _ = (await store.TryConsumePermitAsync(workspaceA, "twitch", "user-5", ModerationFilterCategory.Links, cancellationToken: ct)).Should().BeFalse();

        int pruned = await store.PruneExpiredPermitsAsync(cancellationToken: ct);
        _ = pruned.Should().Be(3);

        await using StreamActionsDbContext verifyDb = factory.CreateDbContext();
        _ = (await verifyDb.ModerationPermits.CountAsync(ct)).Should().Be(0);
        _ = alreadyExpired.Id.Should().NotBeEmpty();
        _ = exhausted.Id.Should().NotBeEmpty();
        _ = expiringSoon.Id.Should().NotBeEmpty();
    }
    #endregion

    #region BlocklistSubscriptions
    [Fact]
    [Trait("Member", "GetBlocklistSubscriptionsAsync")]
    public async Task BlocklistSubscriptions_HandlesWorkspaceAndInstanceWideScopesAndCrud()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using TestSqliteContextFactory factory = new();
        (_, Guid workspaceA) = await factory.SeedWorkspaceAsync(ct);
        (_, Guid workspaceB) = await factory.SeedWorkspaceAsync(ct);
        DateTimeOffset t0 = new(2026, 8, 6, 8, 0, 0, TimeSpan.Zero);
        FakeTimeProvider timeProvider = new(t0);
        ModerationStore store = new(factory, timeProvider);

        BlocklistSubscription instanceSub = await store.UpsertBlocklistSubscriptionAsync(new BlocklistSubscription
        {
            WorkspaceId = null,
            Name = "Beta Global",
            SourceUrl = "https://example.com/global.txt",
            IsEnabled = true,
            EntryCount = 10,
        }, ct);

        BlocklistSubscription workspaceASub = await store.UpsertBlocklistSubscriptionAsync(new BlocklistSubscription
        {
            WorkspaceId = workspaceA,
            Name = "alpha Workspace A",
            SourceUrl = "https://example.com/a.txt",
            IsEnabled = true,
            ETag = "\"v1\"",
        }, ct);

        BlocklistSubscription workspaceBDisabled = await store.UpsertBlocklistSubscriptionAsync(new BlocklistSubscription
        {
            WorkspaceId = workspaceB,
            Name = "Gamma Disabled B",
            SourceUrl = "https://example.com/b.txt",
            IsEnabled = false,
            LastError = "404",
        }, ct);

        IReadOnlyList<BlocklistSubscription> forAWithGlobal = await store.GetBlocklistSubscriptionsAsync(workspaceA, includeInstanceWide: true, ct);
        _ = forAWithGlobal.Select(static s => s.Id).Should().Equal(workspaceASub.Id, instanceSub.Id);

        IReadOnlyList<BlocklistSubscription> forAOnly = await store.GetBlocklistSubscriptionsAsync(workspaceA, includeInstanceWide: false, ct);
        _ = forAOnly.Select(static s => s.Id).Should().Equal(workspaceASub.Id);

        IReadOnlyList<BlocklistSubscription> instanceOnly = await store.GetBlocklistSubscriptionsAsync(workspaceId: null, includeInstanceWide: true, ct);
        _ = instanceOnly.Select(static s => s.Id).Should().Equal(instanceSub.Id);

        IReadOnlyList<BlocklistSubscription> allEnabled = await store.GetAllEnabledBlocklistSubscriptionsAsync(ct);
        _ = allEnabled.Select(static s => s.Id).Should().Equal(workspaceASub.Id, instanceSub.Id);

        BlocklistSubscription? fetched = await store.GetBlocklistSubscriptionByIdAsync(workspaceBDisabled.Id, ct);
        _ = fetched.Should().NotBeNull();
        _ = fetched!.LastError.Should().Be("404");

        _ = (await store.DeleteBlocklistSubscriptionAsync(workspaceBDisabled.Id, ct)).Should().BeTrue();
        _ = (await store.DeleteBlocklistSubscriptionAsync(workspaceBDisabled.Id, ct)).Should().BeFalse();
        _ = (await store.GetBlocklistSubscriptionByIdAsync(workspaceBDisabled.Id, ct)).Should().BeNull();
    }
    #endregion

    #region CascadeDelete
    [Fact]
    [Trait("Member", "OnModelCreating")]
    public async Task CascadeDelete_WhenWorkspaceDeleted_DeletesWorkspaceModerationEntitiesAndPreservesInstanceBlocklists()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using TestSqliteContextFactory factory = new();
        (_, Guid workspaceId) = await factory.SeedWorkspaceAsync(ct);
        DateTimeOffset t0 = new(2026, 8, 7, 10, 0, 0, TimeSpan.Zero);
        ModerationStore store = new(factory, new FakeTimeProvider(t0));

        _ = await store.GetOrCreateSettingsAsync(workspaceId, ct);
        _ = await store.UpsertFilterRuleAsync(new ModerationFilterRule
        {
            WorkspaceId = workspaceId,
            Name = "Rule 1",
            Pattern = "spam",
        }, ct);
        _ = await store.UpsertUserRecordAsync(new UserModerationRecord
        {
            WorkspaceId = workspaceId,
            PlatformId = "twitch",
            PlatformUserId = "u1",
            Username = "u1",
            FilterCategory = ModerationFilterCategory.Links,
            StrikeCount = 1,
        }, ct);
        _ = await store.UpsertPermitAsync(new ModerationPermit
        {
            WorkspaceId = workspaceId,
            PlatformId = "twitch",
            PlatformUserId = "u1",
            ExpiresAtUtc = t0.AddHours(1),
        }, ct);
        _ = await store.UpsertBlocklistSubscriptionAsync(new BlocklistSubscription
        {
            WorkspaceId = workspaceId,
            Name = "Workspace List",
            SourceUrl = "https://example.com/ws.txt",
        }, ct);
        BlocklistSubscription instanceSub = await store.UpsertBlocklistSubscriptionAsync(new BlocklistSubscription
        {
            WorkspaceId = null,
            Name = "Global List",
            SourceUrl = "https://example.com/global.txt",
        }, ct);

        await using (StreamActionsDbContext deleteContext = factory.CreateDbContext())
        {
            Workspace workspace = await deleteContext.Workspaces
                .AsTracking()
                .FirstAsync(x => x.Id == workspaceId, ct);
            _ = deleteContext.Workspaces.Remove(workspace);
            _ = await deleteContext.SaveChangesAsync(ct);
        }

        await using StreamActionsDbContext verifyContext = factory.CreateDbContext();
        _ = (await verifyContext.WorkspaceModerationSettings.CountAsync(ct)).Should().Be(0);
        _ = (await verifyContext.ModerationFilterRules.CountAsync(ct)).Should().Be(0);
        _ = (await verifyContext.UserModerationRecords.CountAsync(ct)).Should().Be(0);
        _ = (await verifyContext.ModerationPermits.CountAsync(ct)).Should().Be(0);
        _ = (await verifyContext.BlocklistSubscriptions.Select(static s => s.Id).ToListAsync(ct)).Should().Equal(instanceSub.Id);
    }
    #endregion

    #region AddStreamActionsDatabase
    [Fact]
    [Trait("Member", "AddStreamActionsDatabase")]
    public async Task AddStreamActionsDatabase_ReplacesFallbackInMemoryModerationStoreWithModerationStore()
    {
        IConfiguration configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Bootstrap:Database:Provider"] = "Sqlite",
                ["Bootstrap:Database:ConnectionString"] = "Data Source=:memory:",
            })
            .Build();

        ServiceCollection services = new();
        _ = services.AddStreamActionsCore(configuration);
        _ = services.AddStreamActionsDatabase(configuration);

        await using ServiceProvider provider = services.BuildServiceProvider();
        IModerationStore resolved = provider.GetRequiredService<IModerationStore>();
        _ = resolved.Should().BeOfType<ModerationStore>();
    }
    #endregion
}
