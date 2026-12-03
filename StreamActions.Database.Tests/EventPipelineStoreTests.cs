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
using Microsoft.Extensions.Caching.Hybrid;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using StreamActions.Core.Entities.Features;
using StreamActions.Core.Events;
using StreamActions.Database.Services;
using Xunit;

namespace StreamActions.Database.Tests;

/// <summary>
/// Integration tests against SQLite for <see cref="EventReplayDeduplicationStore"/>, <see cref="CommandGroupRepository"/>,
/// <see cref="KeywordRepository"/>, <see cref="TimerRepository"/>, and <see cref="WorkspaceEventSettingsStore"/>.
/// </summary>
public sealed class EventPipelineStoreTests
{
    #region EventReplayDeduplicationStore

    [Fact]
    [Trait("Member", "TryRecordAsync")]
    public async Task TryRecordAsync_WhenDuplicateWithinTtlAndExpiredAfterTtl_BehavesDeterministically()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using TestSqliteContextFactory factory = new();
        (_, Guid workspaceId) = await factory.SeedWorkspaceAsync(ct);

        EventReplayDeduplicationStore store = new(factory);
        DateTimeOffset t0 = new(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);

        bool first = await store.TryRecordAsync(workspaceId, "twitch", "evt-1", "follow", t0, t0.AddMinutes(5), ct);
        bool duplicate = await store.TryRecordAsync(workspaceId, "TWITCH", "evt-1", "follow", t0.AddMinutes(2), t0.AddMinutes(7), ct);
        bool afterExpiry = await store.TryRecordAsync(workspaceId, "twitch", "evt-1", "follow", t0.AddMinutes(5), t0.AddMinutes(10), ct);
        int purged = await store.PurgeExpiredAsync(t0.AddMinutes(10), ct);

        _ = first.Should().BeTrue();
        _ = duplicate.Should().BeFalse();
        _ = afterExpiry.Should().BeTrue();
        _ = purged.Should().Be(1);
    }

    #endregion

    #region CommandGroupRepository

    [Fact]
    [Trait("Member", "DeleteAsync")]
    public async Task DeleteAsync_WhenCommandGroupDeleted_UngroupsCustomCommandsWithoutDeletingThem()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using TestSqliteContextFactory factory = new();
        (_, Guid workspaceId) = await factory.SeedWorkspaceAsync(ct);

        FakeTimeProvider fakeTime = new(new DateTimeOffset(2026, 6, 1, 12, 0, 0, TimeSpan.Zero));
        CommandGroupRepository groupRepo = new(factory, fakeTime);

        WorkspaceCommandGroup group = await groupRepo.UpsertAsync(
            new WorkspaceCommandGroup
            {
                WorkspaceId = workspaceId,
                Name = "Fun Commands",
                Description = "Chat games",
                DefaultPermissionKey = "group.fun",
                DefaultGlobalCooldownSeconds = 15,
                DefaultUserCooldownSeconds = 45,
                DefaultCostPoints = 25,
                GameRestriction = "Just Chatting",
                SortOrder = 1,
                IsEnabled = true,
            },
            ct);

        WorkspaceCommandGroup? reloaded = await groupRepo.GetByIdAsync(workspaceId, group.Id, ct);
        _ = reloaded.Should().NotBeNull();
        _ = reloaded!.DefaultPermissionKey.Should().Be("group.fun");
        _ = reloaded.DefaultGlobalCooldownSeconds.Should().Be(15);
        _ = reloaded.DefaultUserCooldownSeconds.Should().Be(45);
        _ = reloaded.DefaultCostPoints.Should().Be(25);
        _ = reloaded.GameRestriction.Should().Be("Just Chatting");
        _ = reloaded.IsEnabled.Should().BeTrue();

        reloaded.DefaultPermissionKey = "group.vip";
        reloaded.DefaultGlobalCooldownSeconds = 5;
        reloaded.DefaultUserCooldownSeconds = 10;
        reloaded.DefaultCostPoints = 50;
        reloaded.GameRestriction = "Minecraft";
        reloaded.IsEnabled = false;
        WorkspaceCommandGroup updatedGroup = await groupRepo.UpsertAsync(reloaded, ct);
        _ = updatedGroup.DefaultPermissionKey.Should().Be("group.vip");
        _ = updatedGroup.DefaultGlobalCooldownSeconds.Should().Be(5);
        _ = updatedGroup.DefaultUserCooldownSeconds.Should().Be(10);
        _ = updatedGroup.DefaultCostPoints.Should().Be(50);
        _ = updatedGroup.GameRestriction.Should().Be("Minecraft");
        _ = updatedGroup.IsEnabled.Should().BeFalse();

        using InMemoryEventBus eventBus = new(NullLogger<InMemoryEventBus>.Instance);
        ServiceCollection services = new();
        _ = services.AddHybridCache();
        await using ServiceProvider sp = services.BuildServiceProvider();
        WorkspaceCacheService cache = new(sp.GetRequiredService<HybridCache>());
        CommandRepository commandRepo = new(factory, cache, eventBus);

        CustomCommand cmd = new()
        {
            WorkspaceId = workspaceId,
            CommandGroupId = group.Id,
            Trigger = "!dice",
            AliasesJson = "[]",
            RoutineJson = "{}",
            IsEnabled = true,
        };
        await commandRepo.UpsertAsync(cmd, ct);

        IReadOnlyList<CustomCommand> loadedBeforeDelete = await commandRepo.GetCommandsAsync(workspaceId, ct);
        _ = loadedBeforeDelete.Should().ContainSingle(c => c.CommandGroupId == group.Id);

        await groupRepo.DeleteAsync(workspaceId, group.Id, ct);

        _ = (await groupRepo.GetByIdAsync(workspaceId, group.Id, ct)).Should().BeNull();
        await cache.InvalidateAsync(workspaceId, "commands", ct);
        IReadOnlyList<CustomCommand> loadedAfterDelete = await commandRepo.GetCommandsAsync(workspaceId, ct);
        _ = loadedAfterDelete.Should().ContainSingle(static c => c.Trigger == "!dice" && c.CommandGroupId == null);
    }

    #endregion

    #region KeywordRepository

    [Fact]
    [Trait("Member", "UpsertAsync")]
    public async Task UpsertAsync_WhenKeywordCreatedUpdatedAndDeleted_PersistsCorrectly()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using TestSqliteContextFactory factory = new();
        (_, Guid workspaceId) = await factory.SeedWorkspaceAsync(ct);
        FakeTimeProvider fakeTime = new(new DateTimeOffset(2026, 6, 1, 12, 0, 0, TimeSpan.Zero));
        KeywordRepository repo = new(factory, fakeTime);

        WorkspaceKeyword created = await repo.UpsertAsync(
            new WorkspaceKeyword
            {
                WorkspaceId = workspaceId,
                Name = "Discord Invite",
                Pattern = "!discord",
                IgnoreUserMentions = true,
                GameRestriction = "Software and Game Development",
                RequiredPermissionKey = "keyword.discord",
                RoutineJson = "{}",
                GlobalCooldownSeconds = 10,
                UserCooldownSeconds = 20,
                StreamStatusRequirement = StreamStatusRequirement.OnlineOnly,
            },
            ct);

        _ = created.IgnoreUserMentions.Should().BeTrue();
        _ = created.GameRestriction.Should().Be("Software and Game Development");
        _ = created.RequiredPermissionKey.Should().Be("keyword.discord");

        created.Pattern = "join discord";
        created.IgnoreUserMentions = false;
        created.GameRestriction = "Just Chatting";
        created.RequiredPermissionKey = "keyword.vip";
        created.GlobalCooldownSeconds = 30;
        created.UserCooldownSeconds = 60;
        WorkspaceKeyword updated = await repo.UpsertAsync(created, ct);
        IReadOnlyList<WorkspaceKeyword> all = await repo.GetKeywordsAsync(workspaceId, ct);

        _ = updated.Pattern.Should().Be("join discord");
        _ = updated.IgnoreUserMentions.Should().BeFalse();
        _ = updated.GameRestriction.Should().Be("Just Chatting");
        _ = updated.RequiredPermissionKey.Should().Be("keyword.vip");
        _ = updated.GlobalCooldownSeconds.Should().Be(30);
        _ = updated.UserCooldownSeconds.Should().Be(60);
        _ = all.Should().ContainSingle(k => k.Id == created.Id);

        await repo.DeleteAsync(workspaceId, created.Id, ct);
        _ = (await repo.GetByIdAsync(workspaceId, created.Id, ct)).Should().BeNull();
    }

    #endregion

    #region TimerRepository

    [Fact]
    [Trait("Member", "UpsertAsync")]
    public async Task UpsertAsync_WhenTimerCreatedUpdatedAndDeleted_PersistsCorrectly()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using TestSqliteContextFactory factory = new();
        (_, Guid workspaceId) = await factory.SeedWorkspaceAsync(ct);
        TimerRepository repo = new(factory);

        WorkspaceTimer created = await repo.UpsertAsync(
            new WorkspaceTimer
            {
                WorkspaceId = workspaceId,
                PoolName = "default",
                SelectionMode = TimerSelectionMode.Sequential,
                IntervalSeconds = 300,
                MinChatLinesThreshold = 5,
                RoutineJson = "{}",
                IsEnabled = true,
            },
            ct);

        created.IntervalSeconds = 600;
        WorkspaceTimer updated = await repo.UpsertAsync(created, ct);
        IReadOnlyList<WorkspaceTimer> list = await repo.GetTimersAsync(workspaceId, ct);

        _ = updated.IntervalSeconds.Should().Be(600);
        _ = list.Should().ContainSingle(t => t.Id == created.Id);

        await repo.DeleteAsync(workspaceId, created.Id, ct);
        _ = (await repo.GetByIdAsync(workspaceId, created.Id, ct)).Should().BeNull();
    }

    #endregion

    #region WorkspaceEventSettingsStore

    [Fact]
    [Trait("Member", "UpsertAsync")]
    public async Task UpsertAsync_WhenMissingReturnsDefaultsAndPersistsUpdatedSettings()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using TestSqliteContextFactory factory = new();
        (_, Guid workspaceId) = await factory.SeedWorkspaceAsync(ct);
        FakeTimeProvider fakeTime = new(new DateTimeOffset(2026, 6, 1, 12, 0, 0, TimeSpan.Zero));
        WorkspaceEventSettingsStore store = new(factory, fakeTime);

        WorkspaceEventSettings defaults = await store.GetAsync(workspaceId, ct);
        _ = defaults.GiftSubAnnouncementMode.Should().Be(GiftSubAnnouncementMode.Combined);
        _ = defaults.GiftSubDebounceSeconds.Should().Be(2);
        _ = defaults.LurkSuppressMentions.Should().BeTrue();
        _ = defaults.LurkExcludeFromRandomChatter.Should().BeTrue();
        _ = defaults.TriggerClipOnRaidShoutout.Should().BeTrue();

        defaults.GiftSubAnnouncementMode = GiftSubAnnouncementMode.SingleOnly;
        defaults.DefaultChatSyncMode = AnnouncementChatSyncMode.Independent;
        defaults.PreAirReviewEnabled = true;
        defaults.PreAirReviewDelaySeconds = 10;
        defaults.PreAirReviewCategoriesJson = "[\"resub\",\"cheer\"]";
        defaults.AutoShoutoutOnRaidEnabled = true;
        defaults.AutoShoutoutMinRaidViewers = 5;
        defaults.LurkSuppressMentions = false;
        defaults.LurkExcludeFromRandomChatter = false;
        defaults.LurkMessageTemplate = "Enjoy your lurk, {sender}!";
        defaults.UnlurkMessageTemplate = "Welcome back {sender} after {duration}!";
        defaults.TriggerClipOnRaidShoutout = false;

        _ = await store.UpsertAsync(defaults, ct);
        WorkspaceEventSettings reloaded = await store.GetAsync(workspaceId, ct);

        _ = reloaded.GiftSubAnnouncementMode.Should().Be(GiftSubAnnouncementMode.SingleOnly);
        _ = reloaded.DefaultChatSyncMode.Should().Be(AnnouncementChatSyncMode.Independent);
        _ = reloaded.PreAirReviewEnabled.Should().BeTrue();
        _ = reloaded.PreAirReviewDelaySeconds.Should().Be(10);
        _ = reloaded.AutoShoutoutOnRaidEnabled.Should().BeTrue();
        _ = reloaded.AutoShoutoutMinRaidViewers.Should().Be(5);
        _ = reloaded.LurkSuppressMentions.Should().BeFalse();
        _ = reloaded.LurkExcludeFromRandomChatter.Should().BeFalse();
        _ = reloaded.LurkMessageTemplate.Should().Be("Enjoy your lurk, {sender}!");
        _ = reloaded.UnlurkMessageTemplate.Should().Be("Welcome back {sender} after {duration}!");
        _ = reloaded.TriggerClipOnRaidShoutout.Should().BeFalse();
    }

    #endregion
}
