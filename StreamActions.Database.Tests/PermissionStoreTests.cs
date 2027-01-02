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
using Microsoft.Extensions.Caching.Hybrid;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using StreamActions.Core.Entities.Permissions;
using StreamActions.Core.Entities.Workspaces;
using StreamActions.Core.Events;
using StreamActions.Core.Permissions;
using StreamActions.Database.Services;
using Xunit;

namespace StreamActions.Database.Tests;

public sealed class PermissionStoreTests
{
    #region SeedBuiltInWorkspaceGroupsAsync
    [Fact]
    [Trait("Member", "SeedBuiltInWorkspaceGroupsAsync")]
    public async Task SeedBuiltInWorkspaceGroupsAsync_WhenCalledTwice_SeedsSevenBuiltInGroupsIdempotently()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using TestSqliteContextFactory factory = new();
        (_, Guid workspaceId) = await factory.SeedWorkspaceAsync(ct);
        using InMemoryEventBus eventBus = new(NullLogger<InMemoryEventBus>.Instance);
        TaskCompletionSource firstEventReceived = new(TaskCreationOptions.RunContinuationsAsynchronously);
        List<PermissionsInvalidatedEvent> events = [];
        using IDisposable sub = eventBus.Subscribe<PermissionsInvalidatedEvent>((evt, cancellationToken) =>
        {
            events.Add(evt);
            _ = firstEventReceived.TrySetResult();
            return ValueTask.CompletedTask;
        });

        PermissionStore store = new(factory, TimeProvider.System, eventBus);

        await store.SeedBuiltInWorkspaceGroupsAsync(workspaceId, ct);
        await store.SeedBuiltInWorkspaceGroupsAsync(workspaceId, ct);

        IReadOnlyList<PermissionGroup> groups = await store.GetGroupsAsync(workspaceId, ct);
        _ = groups.Should().HaveCount(7);
        _ = groups.Select(static g => (g.Name, g.MappedPlatformDesignation)).Should().BeEquivalentTo(
        [
            ("Broadcaster", "broadcaster"),
            ("Moderator", "moderator"),
            ("VIP", "vip"),
            ("Subscriber", "subscriber"),
            ("Regular", "regular"),
            ("Follower", "follower"),
            ("Everyone", "everyone"),
        ]);
        await firstEventReceived.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);
        _ = events.Should().ContainSingle(e => e.WorkspaceId == workspaceId);

        PermissionGroup broadcasterGroup = groups.Single(static g => g.Name == "Broadcaster");
        PermissionGroup moderatorGroup = groups.Single(static g => g.Name == "Moderator");
        PermissionGroup everyoneGroup = groups.Single(static g => g.Name == "Everyone");
        PermissionGroup vipGroup = groups.Single(static g => g.Name == "VIP");

        IReadOnlyList<PermissionGrant> broadcasterGrants = await store.GetGrantsAsync(broadcasterGroup.Id, ct);
        IReadOnlyList<PermissionGrant> moderatorGrants = await store.GetGrantsAsync(moderatorGroup.Id, ct);
        IReadOnlyList<PermissionGrant> everyoneGrants = await store.GetGrantsAsync(everyoneGroup.Id, ct);
        IReadOnlyList<PermissionGrant> vipGrants = await store.GetGrantsAsync(vipGroup.Id, ct);

        _ = broadcasterGrants.Should().Contain(static g => g.PermissionKey == BuiltInPermissionKeys.UiPermissionsManage && g.State == PermissionState.Allow);
        _ = broadcasterGrants.Should().Contain(static g => g.PermissionKey == BuiltInPermissionKeys.UiPanelAccess && g.State == PermissionState.Allow);
        _ = moderatorGrants.Should().Contain(static g => g.PermissionKey == BuiltInPermissionKeys.UiPanelAccess && g.State == PermissionState.Allow);
        _ = moderatorGrants.Should().NotContain(static g => g.PermissionKey == BuiltInPermissionKeys.UiPermissionsManage);
        _ = everyoneGrants.Should().ContainSingle(static g => g.PermissionKey == BuiltInPermissionKeys.ActionRunCommand && g.State == PermissionState.Allow);
        _ = vipGrants.Should().BeEmpty();

        IReadOnlyList<PermissionGroup> assignedGlobalGroups = await store.GetGlobalGroupsForWorkspaceAsync(workspaceId, ct);
        _ = assignedGlobalGroups.Should().ContainSingle(static g => g.Name == BuiltInPermissionKeys.DefaultWorkspacePlanGroupName);
    }
    #endregion

    #region SeedDefaultGlobalGroupAsync
    [Fact]
    [Trait("Member", "SeedDefaultGlobalGroupAsync")]
    public async Task SeedDefaultGlobalGroupAsync_SeedsStandardGlobalFeaturesToAllowLeavesDangerousAtInheritAndSupportsOptIn()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using TestSqliteContextFactory factory = new();
        using InMemoryEventBus eventBus = new(NullLogger<InMemoryEventBus>.Instance);
        PermissionRegistry registry = new();
        PermissionStore store = new(factory, TimeProvider.System, eventBus, registry);

        PermissionGroup defaultGroup = await store.SeedDefaultGlobalGroupAsync(enabledDangerousFeatureKeys: null, ct);
        _ = defaultGroup.Name.Should().Be(BuiltInPermissionKeys.DefaultWorkspacePlanGroupName);
        _ = defaultGroup.WorkspaceId.Should().BeNull();
        _ = defaultGroup.MaxClearScriptTotalRamBytes.Should().Be(WorkspaceResourceQuotas.DefaultMaxClearScriptTotalRamBytes);
        _ = defaultGroup.MaxClearScriptBurstRamBytes.Should().Be(WorkspaceResourceQuotas.DefaultMaxClearScriptBurstRamBytes);
        _ = defaultGroup.MaxMediaFileSizeBytes.Should().Be(WorkspaceResourceQuotas.DefaultMaxMediaFileSizeBytes);
        _ = defaultGroup.MaxWorkspaceMediaStorageBytes.Should().Be(WorkspaceResourceQuotas.DefaultMaxWorkspaceMediaStorageBytes);
        _ = defaultGroup.MaxOverlaysPerWorkspace.Should().Be(WorkspaceResourceQuotas.DefaultMaxOverlaysPerWorkspace);
        _ = defaultGroup.MaxComponentsPerOverlay.Should().Be(WorkspaceResourceQuotas.DefaultMaxComponentsPerOverlay);
        _ = defaultGroup.MaxQueuedAnnouncementsPerWorkspace.Should().Be(WorkspaceResourceQuotas.DefaultMaxQueuedAnnouncementsPerWorkspace);
        _ = defaultGroup.WorkspaceBackupCooldownMinutes.Should().Be(WorkspaceResourceQuotas.DefaultWorkspaceBackupCooldownMinutes);
        _ = defaultGroup.MaxReadyBackupsPerWorkspace.Should().Be(WorkspaceResourceQuotas.DefaultMaxReadyBackupsPerWorkspace);
        _ = defaultGroup.MaxWorkspaceBackupStorageBytes.Should().Be(WorkspaceResourceQuotas.DefaultMaxWorkspaceBackupStorageBytes);
        _ = defaultGroup.WorkspaceBackupRetentionHours.Should().Be(WorkspaceResourceQuotas.DefaultWorkspaceBackupRetentionHours);
        _ = defaultGroup.MaxKeyValueEntries.Should().Be(WorkspaceResourceQuotas.DefaultMaxKeyValueEntries);
        _ = defaultGroup.MaxKeyValueBytes.Should().Be(WorkspaceResourceQuotas.DefaultMaxKeyValueBytes);

        PermissionGroup customGlobalGroup = await store.UpsertGroupAsync(new PermissionGroup
        {
            Id = Guid.CreateVersion7(),
            Name = "Burst Pro Plan",
            MaxClearScriptTotalRamBytes = 32L * 1024L * 1024L,
            MaxClearScriptBurstRamBytes = 12L * 1024L * 1024L,
            MaxMediaFileSizeBytes = 25L * 1024L * 1024L,
            MaxWorkspaceMediaStorageBytes = 500L * 1024L * 1024L,
            MaxOverlaysPerWorkspace = 50,
            MaxComponentsPerOverlay = 200,
            MaxQueuedAnnouncementsPerWorkspace = 500,
            WorkspaceBackupCooldownMinutes = 30,
            MaxReadyBackupsPerWorkspace = 10,
            MaxWorkspaceBackupStorageBytes = 2L * 1024L * 1024L * 1024L,
            WorkspaceBackupRetentionHours = 72,
            MaxKeyValueEntries = 25_000,
            MaxKeyValueBytes = 512 * 1024,
        }, ct);
        IReadOnlyList<PermissionGroup> persistedGroups = await store.GetGroupsAsync(workspaceId: null, ct);
        PermissionGroup persistedCustom = persistedGroups.Should().ContainSingle(g => g.Id == customGlobalGroup.Id).Which;
        _ = persistedCustom.MaxClearScriptBurstRamBytes.Should().Be(12L * 1024L * 1024L);
        _ = persistedCustom.MaxMediaFileSizeBytes.Should().Be(25L * 1024L * 1024L);
        _ = persistedCustom.MaxWorkspaceMediaStorageBytes.Should().Be(500L * 1024L * 1024L);
        _ = persistedCustom.MaxOverlaysPerWorkspace.Should().Be(50);
        _ = persistedCustom.MaxComponentsPerOverlay.Should().Be(200);
        _ = persistedCustom.MaxQueuedAnnouncementsPerWorkspace.Should().Be(500);
        _ = persistedCustom.WorkspaceBackupCooldownMinutes.Should().Be(30);
        _ = persistedCustom.MaxReadyBackupsPerWorkspace.Should().Be(10);
        _ = persistedCustom.MaxWorkspaceBackupStorageBytes.Should().Be(2L * 1024L * 1024L * 1024L);
        _ = persistedCustom.WorkspaceBackupRetentionHours.Should().Be(72);
        _ = persistedCustom.MaxKeyValueEntries.Should().Be(25_000);
        _ = persistedCustom.MaxKeyValueBytes.Should().Be(512 * 1024);

        IReadOnlyList<PermissionGrant> initialGrants = await store.GetGrantsAsync(defaultGroup.Id, ct);
        IReadOnlyList<PermissionDescriptor> standardGlobal = [.. registry.GetAll().Where(static d => d.IsGloballyGated && !d.IsDangerousGlobalFeature)];
        IReadOnlyList<PermissionDescriptor> dangerousGlobal = [.. registry.GetAll().Where(static d => d.IsGloballyGated && d.IsDangerousGlobalFeature)];

        _ = standardGlobal.Should().HaveCount(15);
        _ = standardGlobal.Should().Contain(static d => d.Key == BuiltInPermissionKeys.FeaturePublicViewerActions);
        _ = standardGlobal.Should().Contain(static d => d.Key == BuiltInPermissionKeys.FeatureOverlaysMediaUpload);
        _ = standardGlobal.Should().Contain(static d => d.Key == BuiltInPermissionKeys.FeatureOverlaysCustomCss);
        _ = dangerousGlobal.Should().HaveCount(10);
        _ = dangerousGlobal.Should().Contain(static d => d.Key == BuiltInPermissionKeys.FeatureOverlaysExternalFonts);
        _ = dangerousGlobal.Should().Contain(static d => d.Key == BuiltInPermissionKeys.FeaturePlatformDiscordStandalone);
        _ = dangerousGlobal.Should().Contain(static d => d.Key == BuiltInPermissionKeys.FeatureDiscordMessageCache);

        foreach (PermissionDescriptor standard in standardGlobal)
        {
            _ = initialGrants.Should().ContainSingle(g => g.PermissionKey == standard.Key && g.State == PermissionState.Allow);
        }

        foreach (PermissionDescriptor dangerous in dangerousGlobal)
        {
            _ = initialGrants.Should().NotContain(g => g.PermissionKey == dangerous.Key);
        }

        // Opt in to 2 dangerous features.
        PermissionGroup updatedGroup = await store.SeedDefaultGlobalGroupAsync(
            [BuiltInPermissionKeys.FeatureScriptingClearScript, BuiltInPermissionKeys.FeatureCustomOidcProvider],
            ct);
        _ = updatedGroup.Id.Should().Be(defaultGroup.Id);

        IReadOnlyList<PermissionGrant> afterOptInGrants = await store.GetGrantsAsync(defaultGroup.Id, ct);
        _ = afterOptInGrants.Should().ContainSingle(static g => g.PermissionKey == BuiltInPermissionKeys.FeatureScriptingClearScript && g.State == PermissionState.Allow);
        _ = afterOptInGrants.Should().ContainSingle(static g => g.PermissionKey == BuiltInPermissionKeys.FeatureCustomOidcProvider && g.State == PermissionState.Allow);
        _ = afterOptInGrants.Should().NotContain(static g => g.PermissionKey == BuiltInPermissionKeys.FeaturePlugins);
        _ = afterOptInGrants.Should().NotContain(static g => g.PermissionKey == BuiltInPermissionKeys.FeaturePlatformDiscordStandalone);
        _ = afterOptInGrants.Should().NotContain(static g => g.PermissionKey == BuiltInPermissionKeys.FeatureDiscordMessageCache);
    }
    #endregion

    #region SetGrantsBatchAsync
    [Fact]
    [Trait("Member", "SetGrantsBatchAsync")]
    public async Task SetGrantsBatchAsync_UpsertsAllGrantsInSingleSaveAndPublishesSingleInvalidationEvent()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using TestSqliteContextFactory factory = new();
        (_, Guid workspaceId) = await factory.SeedWorkspaceAsync(ct);
        using InMemoryEventBus eventBus = new(NullLogger<InMemoryEventBus>.Instance);
        PermissionStore store = new(factory, TimeProvider.System, eventBus);

        TaskCompletionSource upsertEventReceived = new(TaskCreationOptions.RunContinuationsAsynchronously);
        using IDisposable upsertSub = eventBus.Subscribe<PermissionsInvalidatedEvent>((evt, cancellationToken) =>
        {
            if (evt.WorkspaceId == workspaceId)
            {
                _ = upsertEventReceived.TrySetResult();
            }

            return ValueTask.CompletedTask;
        });
        PermissionGroup createdGroup = await store.UpsertGroupAsync(new PermissionGroup
        {
            WorkspaceId = workspaceId,
            Name = "Custom Moderators",
        }, ct);
        await upsertEventReceived.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);

        // Creating a new group creates 0 persisted grant rows.
        _ = (await store.GetGrantsAsync(createdGroup.Id, ct)).Should().BeEmpty();

        TaskCompletionSource batchEventReceived = new(TaskCreationOptions.RunContinuationsAsynchronously);
        List<PermissionsInvalidatedEvent> batchEvents = [];
        using IDisposable sub = eventBus.Subscribe<PermissionsInvalidatedEvent>((evt, cancellationToken) =>
        {
            if (evt.WorkspaceId == workspaceId)
            {
                batchEvents.Add(evt);
                _ = batchEventReceived.TrySetResult();
            }

            return ValueTask.CompletedTask;
        });

        await store.SetGrantsBatchAsync(
            createdGroup.Id,
            new Dictionary<string, PermissionState>
            {
                [BuiltInPermissionKeys.UiPanelAccess] = PermissionState.Allow,
                [BuiltInPermissionKeys.ModerationTimeout] = PermissionState.Allow,
                [BuiltInPermissionKeys.ModerationBan] = PermissionState.Deny,
            },
            ct);

        await batchEventReceived.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);
        _ = batchEvents.Should().ContainSingle();

        IReadOnlyList<PermissionGrant> grants = await store.GetGrantsAsync(createdGroup.Id, ct);
        _ = grants.Should().HaveCount(3);
        _ = grants.Should().ContainSingle(static g => g.PermissionKey == BuiltInPermissionKeys.UiPanelAccess && g.State == PermissionState.Allow);
        _ = grants.Should().ContainSingle(static g => g.PermissionKey == BuiltInPermissionKeys.ModerationTimeout && g.State == PermissionState.Allow);
        _ = grants.Should().ContainSingle(static g => g.PermissionKey == BuiltInPermissionKeys.ModerationBan && g.State == PermissionState.Deny);
    }
    #endregion

    #region UpsertGroupAsync
    [Fact]
    [Trait("Member", "UpsertGroupAsync")]
    public async Task UpsertGroupAsync_CreateUpdateDelete_PersistsAndPublishesInvalidation()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using TestSqliteContextFactory factory = new();
        (_, Guid workspaceId) = await factory.SeedWorkspaceAsync(ct);
        using InMemoryEventBus eventBus = new(NullLogger<InMemoryEventBus>.Instance);
        TaskCompletionSource threeEventsReceived = new(TaskCreationOptions.RunContinuationsAsynchronously);
        List<PermissionsInvalidatedEvent> events = [];
        using IDisposable sub = eventBus.Subscribe<PermissionsInvalidatedEvent>((evt, cancellationToken) =>
        {
            events.Add(evt);
            if (events.Count >= 3)
            {
                _ = threeEventsReceived.TrySetResult();
            }

            return ValueTask.CompletedTask;
        });

        PermissionStore store = new(factory, TimeProvider.System, eventBus);

        PermissionGroup created = await store.UpsertGroupAsync(new PermissionGroup
        {
            WorkspaceId = workspaceId,
            Name = "  Custom Mods  ",
            MappedPlatformDesignation = "moderator",
        }, ct);

        _ = created.Id.Should().NotBe(Guid.Empty);
        _ = created.Name.Should().Be("Custom Mods");

        created.Name = "Senior Mods";
        PermissionGroup updated = await store.UpsertGroupAsync(created, ct);
        _ = updated.Name.Should().Be("Senior Mods");

        IReadOnlyList<PermissionGroup> groups = await store.GetGroupsAsync(workspaceId, ct);
        _ = groups.Should().ContainSingle(g => g.Id == created.Id && g.Name == "Senior Mods");

        await store.DeleteGroupAsync(created.Id, ct);
        _ = (await store.GetGroupsAsync(workspaceId, ct)).Should().BeEmpty();
        await threeEventsReceived.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);
        _ = events.Should().HaveCount(3);
        _ = events.Should().AllSatisfy(e => e.WorkspaceId.Should().Be(workspaceId));
    }
    #endregion

    #region SetGrantAsync
    [Fact]
    [Trait("Member", "SetGrantAsync")]
    public async Task SetGrantAsync_AndEvaluatePermissionAsync_NormalizesKeysAndAppliesDenyPrecedence()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using TestSqliteContextFactory factory = new();
        (_, Guid workspaceId) = await factory.SeedWorkspaceAsync(ct);
        using InMemoryEventBus eventBus = new(NullLogger<InMemoryEventBus>.Instance);
        PermissionStore store = new(factory, TimeProvider.System, eventBus);

        PermissionGroup allowGroup = await store.UpsertGroupAsync(new PermissionGroup
        {
            WorkspaceId = workspaceId,
            Name = "AllowGroup",
        }, ct);
        PermissionGroup denyGroup = await store.UpsertGroupAsync(new PermissionGroup
        {
            WorkspaceId = workspaceId,
            Name = "DenyGroup",
        }, ct);

        await store.SetGrantAsync(allowGroup.Id, "  CMD.Ping ", PermissionState.Allow, ct);
        await store.SetGrantAsync(denyGroup.Id, "cmd.ping", PermissionState.Allow, ct);

        IReadOnlyList<PermissionGrant> grants = await store.GetGrantsAsync(allowGroup.Id, ct);
        _ = grants.Should().ContainSingle(g => g.PermissionKey == "cmd.ping" && g.State == PermissionState.Allow);

        PermissionState allowResult = await store.EvaluatePermissionAsync(workspaceId, [allowGroup.Id], "CMD.PING", ct);
        _ = allowResult.Should().Be(PermissionState.Allow);

        await store.SetGrantAsync(denyGroup.Id, "CMD.PING", PermissionState.Deny, ct);

        PermissionState denyResult = await store.EvaluatePermissionAsync(workspaceId, [allowGroup.Id, denyGroup.Id], "cmd.ping", ct);
        _ = denyResult.Should().Be(PermissionState.Deny);

        PermissionState inheritResult = await store.EvaluatePermissionAsync(workspaceId, [allowGroup.Id], "cmd.unknown", ct);
        _ = inheritResult.Should().Be(PermissionState.Inherit);
    }
    #endregion

    #region AssignWorkspaceToGlobalGroupAsync
    [Fact]
    [Trait("Member", "AssignWorkspaceToGlobalGroupAsync")]
    public async Task AssignWorkspaceToGlobalGroupAsync_AssignAndRemove_WorksIdempotently()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using TestSqliteContextFactory factory = new();
        (_, Guid workspaceId) = await factory.SeedWorkspaceAsync(ct);
        using InMemoryEventBus eventBus = new(NullLogger<InMemoryEventBus>.Instance);
        PermissionStore store = new(factory, TimeProvider.System, eventBus);

        PermissionGroup globalGroup = await store.UpsertGroupAsync(new PermissionGroup
        {
            WorkspaceId = null,
            Name = "Pro Tier",
        }, ct);

        await store.AssignWorkspaceToGlobalGroupAsync(workspaceId, globalGroup.Id, ct);
        await store.AssignWorkspaceToGlobalGroupAsync(workspaceId, globalGroup.Id, ct);

        IReadOnlyList<PermissionGroup> assigned = await store.GetGlobalGroupsForWorkspaceAsync(workspaceId, ct);
        _ = assigned.Should().ContainSingle(g => g.Id == globalGroup.Id);

        await store.RemoveWorkspaceFromGlobalGroupAsync(workspaceId, globalGroup.Id, ct);
        _ = (await store.GetGlobalGroupsForWorkspaceAsync(workspaceId, ct)).Should().BeEmpty();
    }
    #endregion

    #region AddGroupMemberAsync
    [Fact]
    [Trait("Member", "AddGroupMemberAsync")]
    public async Task AddGroupMemberAsync_UpsertAndRemove_NormalizesIdentifiers()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using TestSqliteContextFactory factory = new();
        (_, Guid workspaceId) = await factory.SeedWorkspaceAsync(ct);
        using InMemoryEventBus eventBus = new(NullLogger<InMemoryEventBus>.Instance);
        PermissionStore store = new(factory, TimeProvider.System, eventBus);

        PermissionGroup group = await store.UpsertGroupAsync(new PermissionGroup
        {
            WorkspaceId = workspaceId,
            Name = "VIPs",
        }, ct);

        await store.AddGroupMemberAsync(new PermissionGroupMember
        {
            GroupId = group.Id,
            PlatformId = " Twitch ",
            PlatformUserId = " User123 ",
            LastKnownUsername = " OldName ",
        }, ct);

        await store.AddGroupMemberAsync(new PermissionGroupMember
        {
            GroupId = group.Id,
            PlatformId = "twitch",
            PlatformUserId = "user123",
            LastKnownUsername = " NewName ",
        }, ct);

        IReadOnlyList<PermissionGroupMember> members = await store.GetGroupMembersAsync(group.Id, ct);
        _ = members.Should().ContainSingle(m =>
            m.PlatformId == "twitch"
            && m.PlatformUserId == "user123"
            && m.LastKnownUsername == "newname");

        IReadOnlyList<Guid> userGroups = await store.GetUserGroupIdsAsync(workspaceId, "TWITCH", "USER123", ct);
        _ = userGroups.Should().ContainSingle(id => id == group.Id);

        await store.RemoveGroupMemberAsync(group.Id, "TWITCH", "USER123", ct);
        _ = (await store.GetGroupMembersAsync(group.Id, ct)).Should().BeEmpty();
        _ = (await store.GetUserGroupIdsAsync(workspaceId, "twitch", "user123", ct)).Should().BeEmpty();
    }
    #endregion

    #region SetUserOverrideAsync
    [Fact]
    [Trait("Member", "SetUserOverrideAsync")]
    public async Task SetUserOverrideAsync_Upsert_NormalizesAndUpdatesState()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using TestSqliteContextFactory factory = new();
        (_, Guid workspaceId) = await factory.SeedWorkspaceAsync(ct);
        using InMemoryEventBus eventBus = new(NullLogger<InMemoryEventBus>.Instance);
        PermissionStore store = new(factory, TimeProvider.System, eventBus);

        await store.SetUserOverrideAsync(new UserPermissionOverride
        {
            WorkspaceId = workspaceId,
            PlatformId = "Twitch",
            PlatformUserId = "User42",
            PermissionKey = "CMD.Shoutout",
            State = PermissionState.Allow,
        }, ct);

        await store.SetUserOverrideAsync(new UserPermissionOverride
        {
            WorkspaceId = workspaceId,
            PlatformId = "twitch",
            PlatformUserId = "user42",
            PermissionKey = "cmd.shoutout",
            State = PermissionState.Deny,
        }, ct);

        IReadOnlyList<UserPermissionOverride> overrides = await store.GetUserOverridesAsync(workspaceId, "TWITCH", "USER42", ct);
        _ = overrides.Should().ContainSingle(o =>
            o.PlatformId == "twitch"
            && o.PlatformUserId == "user42"
            && o.PermissionKey == "cmd.shoutout"
            && o.State == PermissionState.Deny);
    }
    #endregion

    #region UpsertRoleRosterAsync
    [Fact]
    [Trait("Member", "UpsertRoleRosterAsync")]
    public async Task UpsertRoleRosterAsync_Upsert_NormalizesAndUpdatesDesignations()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using TestSqliteContextFactory factory = new();
        (_, Guid workspaceId) = await factory.SeedWorkspaceAsync(ct);
        using InMemoryEventBus eventBus = new(NullLogger<InMemoryEventBus>.Instance);
        FakeTimeProvider timeProvider = new(new DateTimeOffset(2026, 11, 14, 12, 0, 0, TimeSpan.Zero));
        PermissionStore store = new(factory, timeProvider, eventBus);

        await store.UpsertRoleRosterAsync(new WorkspacePlatformRoleRoster
        {
            WorkspaceId = workspaceId,
            PlatformId = "Twitch",
            PlatformUserId = "Mod01",
            Username = "ModUser",
            Designations = PlatformUserDesignations.Subscriber,
        }, ct);

        timeProvider.Advance(TimeSpan.FromMinutes(5));

        await store.UpsertRoleRosterAsync(new WorkspacePlatformRoleRoster
        {
            WorkspaceId = workspaceId,
            PlatformId = "twitch",
            PlatformUserId = "mod01",
            Username = "ModUserRenamed",
            Designations = PlatformUserDesignations.Moderator | PlatformUserDesignations.Subscriber,
        }, ct);

        WorkspacePlatformRoleRoster? roster = await store.GetPlatformRoleRosterAsync(workspaceId, "TWITCH", "MOD01", ct);
        _ = roster.Should().NotBeNull();
        _ = roster!.Username.Should().Be("moduserrenamed");
        _ = roster.Designations.Should().Be(PlatformUserDesignations.Moderator | PlatformUserDesignations.Subscriber);
        _ = roster.UpdatedAtUtc.Should().Be(new DateTimeOffset(2026, 11, 14, 12, 5, 0, TimeSpan.Zero));
    }
    #endregion

    #region PermissionServiceEndToEnd
    [Fact]
    [Trait("Member", "EvaluateAsync")]
    public async Task PermissionService_EndToEndWithSqliteStore_EvaluatesGlobalAndWorkspacePermissions()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using TestSqliteContextFactory factory = new();
        (_, Guid workspaceId) = await factory.SeedWorkspaceAsync(ct);
        using InMemoryEventBus eventBus = new(NullLogger<InMemoryEventBus>.Instance);
        PermissionStore store = new(factory, TimeProvider.System, eventBus);

        ServiceCollection services = new();
        _ = services.AddHybridCache();
        using ServiceProvider serviceProvider = services.BuildServiceProvider();
        HybridCache cache = serviceProvider.GetRequiredService<HybridCache>();
        PermissionRegistry registry = new();
        PermissionService permissionService = new(store, registry, cache, eventBus);

        await store.SeedBuiltInWorkspaceGroupsAsync(workspaceId, ct);
        IReadOnlyList<PermissionGroup> workspaceGroups = await store.GetGroupsAsync(workspaceId, ct);
        PermissionGroup modGroup = workspaceGroups.Single(static g => g.Name == "Moderator");

        PermissionGroup globalGroup = await store.UpsertGroupAsync(new PermissionGroup
        {
            WorkspaceId = null,
            Name = "Global Features",
        }, ct);
        await store.AssignWorkspaceToGlobalGroupAsync(workspaceId, globalGroup.Id, ct);
        await store.SetGrantAsync(globalGroup.Id, "feature.commands", PermissionState.Allow, ct);
        await store.SetGrantAsync(modGroup.Id, "feature.commands", PermissionState.Allow, ct);

        await store.UpsertRoleRosterAsync(new WorkspacePlatformRoleRoster
        {
            WorkspaceId = workspaceId,
            PlatformId = "twitch",
            PlatformUserId = "viewer1",
            Username = "viewer1",
            Designations = PlatformUserDesignations.Moderator,
        }, ct);

        PlatformUserIdentity actor = new(
            PlatformId: "twitch",
            PlatformUserId: "viewer1",
            Username: "viewer1",
            Designations: PlatformUserDesignations.None);

        Workspace? workspace = await store.GetWorkspaceAsync(workspaceId, ct);
        _ = workspace.Should().NotBeNull();

        PermissionEvaluationResult allowed = await permissionService.EvaluateAsync(workspaceId, actor, "feature.commands", ct);
        _ = allowed.IsAllowed.Should().BeTrue();

        await store.SetUserOverrideAsync(new UserPermissionOverride
        {
            WorkspaceId = workspaceId,
            PlatformId = "twitch",
            PlatformUserId = "viewer1",
            PermissionKey = "feature.commands",
            State = PermissionState.Deny,
        }, ct);
        await permissionService.InvalidateWorkspaceAsync(workspaceId, ct);

        PermissionEvaluationResult denied = await permissionService.EvaluateAsync(workspaceId, actor, "feature.commands", ct);
        _ = denied.IsAllowed.Should().BeFalse();
        _ = denied.EffectiveState.Should().Be(PermissionState.Deny);
    }
    #endregion
}
