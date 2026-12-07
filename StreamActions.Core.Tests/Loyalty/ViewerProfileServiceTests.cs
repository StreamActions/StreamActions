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
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using StreamActions.Core.Entities.Features;
using StreamActions.Core.Entities.Permissions;
using StreamActions.Core.Entities.Workspaces;
using StreamActions.Core.Events;
using StreamActions.Core.Loyalty;
using StreamActions.Core.Permissions;
using StreamActions.Core.Workspaces;
using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using System.Text.Json;
using Xunit;

namespace StreamActions.Core.Tests.Loyalty;

public sealed class ViewerProfileServiceTests
{
    #region ObserveIdentityAsync
    [Fact]
    [Trait("Member", "ObserveIdentityAsync")]
    public async Task ObserveIdentityAsyncWhenPersistedIdentityMatchesLeavesIdentityCleanAndSkipsDbWrites()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Guid workspaceId = Guid.CreateVersion7();
        DateTimeOffset t0 = new(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);
        FakeTimeProvider timeProvider = new(t0);
        FakeViewerProfileStore store = new(timeProvider);
        store.SeedProfile(new ViewerLoyaltyProfile(
            Guid.CreateVersion7(),
            workspaceId,
            "twitch",
            "1001",
            "alice",
            "Alice",
            100,
            600,
            50,
            t0));

        ViewerProfileService service = new(store, new FakeLoyaltySettingsStore(), timeProvider: timeProvider);

        await service.ObserveIdentityAsync(workspaceId, "TWITCH", "1001", "alice", "Alice", ct);
        await service.ObserveIdentityAsync(workspaceId, "twitch", "1001", " ALICE ", " alice ", ct);
        ViewerProfileFlushSummary summary = await service.FlushDirtyEntriesAsync(ct);

        _ = summary.IdentityUpdatesFlushed.Should().Be(0);
        _ = store.IdentityFlushCallCount.Should().Be(0);
        _ = store.FlushedIdentityItems.Should().BeEmpty();
    }

    [Fact]
    [Trait("Member", "ObserveIdentityAsync")]
    public async Task ObserveIdentityAsyncNewViewerAndSubsequentChangeFlushesOncePerChangeAndSkipsWhenUnchanged()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Guid workspaceId = Guid.CreateVersion7();
        DateTimeOffset t0 = new(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);
        FakeTimeProvider timeProvider = new(t0);
        FakeViewerProfileStore store = new(timeProvider);
        ViewerProfileService service = new(store, new FakeLoyaltySettingsStore(), timeProvider: timeProvider);

        await service.ObserveIdentityAsync(workspaceId, "twitch", "2002", "bob", "Bob", ct);
        ViewerProfileFlushSummary firstFlush = await service.FlushDirtyEntriesAsync(ct);

        _ = firstFlush.IdentityUpdatesFlushed.Should().Be(1);
        _ = store.IdentityFlushCallCount.Should().Be(1);

        // Unchanged second observation -> zero DB writes
        await service.ObserveIdentityAsync(workspaceId, "twitch", "2002", "bob", "Bob", ct);
        ViewerProfileFlushSummary secondFlush = await service.FlushDirtyEntriesAsync(ct);

        _ = secondFlush.IdentityUpdatesFlushed.Should().Be(0);
        _ = store.IdentityFlushCallCount.Should().Be(1);

        // Changed display name -> marks dirty, flushes once, then clean again
        timeProvider.Advance(TimeSpan.FromMinutes(5));
        await service.ObserveIdentityAsync(workspaceId, "twitch", "2002", "bob", "BobRenamed", ct);
        ViewerProfileFlushSummary thirdFlush = await service.FlushDirtyEntriesAsync(ct);

        _ = thirdFlush.IdentityUpdatesFlushed.Should().Be(1);
        _ = store.IdentityFlushCallCount.Should().Be(2);
        _ = store.FlushedIdentityItems[^1].LastKnownDisplayName.Should().Be("BobRenamed");

        ViewerProfileFlushSummary fourthFlush = await service.FlushDirtyEntriesAsync(ct);
        _ = fourthFlush.IdentityUpdatesFlushed.Should().Be(0);
        _ = store.IdentityFlushCallCount.Should().Be(2);
    }
    #endregion

    #region RecordWatchTimeAsync
    [Fact]
    [Trait("Member", "RecordWatchTimeAsync")]
    public async Task RecordWatchTimeAsyncCoalescesDeltasAndSkipsIdentityFlushWhenIdentityUnchanged()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Guid workspaceId = Guid.CreateVersion7();
        DateTimeOffset t0 = new(2026, 6, 2, 18, 0, 0, TimeSpan.Zero);
        FakeTimeProvider timeProvider = new(t0);
        FakeViewerProfileStore store = new(timeProvider);
        store.SeedProfile(new ViewerLoyaltyProfile(
            Guid.CreateVersion7(),
            workspaceId,
            "twitch",
            "3003",
            "charlie",
            "Charlie",
            0,
            120,
            10,
            t0));

        FakeLoyaltySettingsStore settingsStore = new();
        settingsStore.UpsertDirect(new WorkspaceLoyaltySettings
        {
            WorkspaceId = workspaceId,
            IsLoyaltyEnabled = true,
            IsXpEnabled = true,
            XpPerChatMessage = 15,
            XpChatCooldownSeconds = 60,
        });

        ViewerProfileService service = new(store, settingsStore, timeProvider: timeProvider);

        await service.RecordWatchTimeAsync(workspaceId, "twitch", "3003", 60, "charlie", "Charlie", ct);
        timeProvider.Advance(TimeSpan.FromSeconds(30));
        await service.RecordWatchTimeAsync(workspaceId, "twitch", "3003", 90, cancellationToken: ct);
        await service.ObserveChatMessageAsync(workspaceId, "twitch", "3003", "charlie", "Charlie", ct);

        ViewerLoyaltyProfile? effectiveBeforeFlush = await service.GetEffectiveProfileAsync(workspaceId, "twitch", "3003", ct);
        _ = effectiveBeforeFlush.Should().NotBeNull();
        _ = effectiveBeforeFlush!.WatchTimeSeconds.Should().Be(270);
        _ = effectiveBeforeFlush.ChatXp.Should().Be(25);

        ViewerProfileFlushSummary summary = await service.FlushDirtyEntriesAsync(ct);

        _ = summary.IdentityUpdatesFlushed.Should().Be(0);
        _ = summary.TelemetryDeltasFlushed.Should().Be(1);
        _ = store.IdentityFlushCallCount.Should().Be(0);
        _ = store.TelemetryFlushCallCount.Should().Be(1);
        _ = store.FlushedTelemetryItems.Should().ContainSingle();
        _ = store.FlushedTelemetryItems[0].WatchTimeSecondsDelta.Should().Be(150);
        _ = store.FlushedTelemetryItems[0].ChatXpDelta.Should().Be(15);
    }
    #endregion

    #region ObserveChatMessageAsync
    [Fact]
    [Trait("Member", "ObserveChatMessageAsync")]
    public async Task ObserveChatMessageAsyncEnforcesXpCooldownLevelsUpGrantsMilestoneGroupAndPublishesEvent()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Guid workspaceId = Guid.CreateVersion7();
        Guid customGroupId = Guid.CreateVersion7();
        Guid platformGroupId = Guid.CreateVersion7();
        DateTimeOffset t0 = new(2026, 6, 3, 15, 0, 0, TimeSpan.Zero);
        FakeTimeProvider timeProvider = new(t0);
        FakeViewerProfileStore store = new(timeProvider);
        store.SeedProfile(new ViewerLoyaltyProfile(
            Guid.CreateVersion7(),
            workspaceId,
            "twitch",
            "4004",
            "diana",
            "Diana",
            0,
            0,
            90,
            t0));

        FakePermissionStore permissionStore = new();
        permissionStore.AddGroup(new PermissionGroup
        {
            Id = customGroupId,
            WorkspaceId = workspaceId,
            Name = "Regulars",
            MappedPlatformDesignation = null,
        });
        permissionStore.AddGroup(new PermissionGroup
        {
            Id = platformGroupId,
            WorkspaceId = workspaceId,
            Name = "Moderators",
            MappedPlatformDesignation = "moderator",
        });

        string tiersJson = JsonSerializer.Serialize(new LoyaltyRankTier[]
        {
            new(1, "Regular", customGroupId),
            new(2, "Veteran", platformGroupId),
        });

        FakeLoyaltySettingsStore settingsStore = new();
        settingsStore.UpsertDirect(new WorkspaceLoyaltySettings
        {
            WorkspaceId = workspaceId,
            IsLoyaltyEnabled = true,
            IsXpEnabled = true,
            XpPerChatMessage = 10,
            XpChatCooldownSeconds = 60,
            XpBaseRequirement = 100.0,
            XpGrowthFactor = 1.5,
            RankTiersJson = tiersJson,
        });

        using InMemoryEventBus eventBus = new(NullLogger<InMemoryEventBus>.Instance);
        TaskCompletionSource<ViewerLevelUpEvent> levelUpTcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
        using IDisposable sub = eventBus.Subscribe<ViewerLevelUpEvent>((evt, cancellationToken) =>
        {
            _ = levelUpTcs.TrySetResult(evt);
            return ValueTask.CompletedTask;
        });

        ViewerProfileService service = new(store, settingsStore, permissionStore, eventBus, timeProvider);

        // Message 1: 90 + 10 = 100 XP -> Level 0 -> Level 1!
        await service.ObserveChatMessageAsync(workspaceId, "twitch", "4004", "diana", "Diana", ct);

        ViewerLevelUpEvent levelUpEvent = await levelUpTcs.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);
        _ = levelUpEvent.PreviousLevel.Should().Be(0);
        _ = levelUpEvent.NewLevel.Should().Be(1);
        _ = levelUpEvent.TotalChatXp.Should().Be(100);
        _ = levelUpEvent.NewRankTitle.Should().Be("Regular");
        _ = levelUpEvent.GrantedGroupId.Should().Be(customGroupId);
        _ = permissionStore.AddedMembers.Should().ContainSingle(m => m.GroupId == customGroupId && m.PlatformUserId == "4004");

        // Message 2 within 60s cooldown -> zero XP awarded
        timeProvider.Advance(TimeSpan.FromSeconds(30));
        await service.ObserveChatMessageAsync(workspaceId, "twitch", "4004", "diana", "Diana", ct);
        ViewerLoyaltyProfile? duringCooldown = await service.GetEffectiveProfileAsync(workspaceId, "twitch", "4004", ct);
        _ = duringCooldown!.ChatXp.Should().Be(100);

        // Message 3 after cooldown -> 10 XP awarded (total 110)
        timeProvider.Advance(TimeSpan.FromSeconds(31));
        await service.ObserveChatMessageAsync(workspaceId, "twitch", "4004", "diana", "Diana", ct);
        ViewerLoyaltyProfile? afterCooldown = await service.GetEffectiveProfileAsync(workspaceId, "twitch", "4004", ct);
        _ = afterCooldown!.ChatXp.Should().Be(110);
    }
    #endregion

    #region CalculateLevel
    [Fact]
    [Trait("Member", "CalculateLevel")]
    public void CalculateLevelAndGetRequiredXpForLevelMatchExponentialFormula()
    {
        ViewerProfileService service = new();

        _ = service.GetRequiredXpForLevel(0).Should().Be(0);
        _ = service.GetRequiredXpForLevel(1).Should().Be(100);
        _ = service.GetRequiredXpForLevel(2).Should().Be(282);
        _ = service.GetRequiredXpForLevel(3).Should().Be(519);

        _ = service.CalculateLevel(0).Should().Be(0);
        _ = service.CalculateLevel(99).Should().Be(0);
        _ = service.CalculateLevel(100).Should().Be(1);
        _ = service.CalculateLevel(281).Should().Be(1);
        _ = service.CalculateLevel(282).Should().Be(2);
        _ = service.CalculateLevel(519).Should().Be(3);
    }
    #endregion

    #region RecordFollowAsync
    [Fact]
    [Trait("Member", "RecordFollowAsync")]
    public async Task RecordFollowAsyncPreservesPermanentFirstFollowAcrossRepeatsUntilGdprErase()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Guid workspaceId = Guid.CreateVersion7();
        DateTimeOffset t0 = new(2026, 6, 4, 10, 0, 0, TimeSpan.Zero);
        FakeTimeProvider timeProvider = new(t0);
        FakeViewerProfileStore store = new(timeProvider);
        ViewerProfileService service = new(store, new FakeLoyaltySettingsStore(), timeProvider: timeProvider);

        FollowRecordResult first = await service.RecordFollowAsync(workspaceId, "twitch", "5005", "eve", "Eve", t0, ct);
        _ = first.IsFirstEverFollow.Should().BeTrue();
        _ = first.FirstFollowedAtUtc.Should().Be(t0);
        _ = (await service.HasEverFollowedAsync(workspaceId, "twitch", "5005", ct)).Should().BeTrue();

        DateTimeOffset t1 = t0.AddDays(5);
        FollowRecordResult second = await service.RecordFollowAsync(workspaceId, "twitch", "5005", "eve", "Eve", t1, ct);
        _ = second.IsFirstEverFollow.Should().BeFalse();
        _ = second.FirstFollowedAtUtc.Should().Be(t0);

        _ = await service.DeleteViewerDataAsync(workspaceId, "twitch", "5005", ct);
        _ = (await service.HasEverFollowedAsync(workspaceId, "twitch", "5005", ct)).Should().BeFalse();
    }
    #endregion

    #region FlushDirtyEntriesAsync
    [Fact]
    [Trait("Member", "FlushDirtyEntriesAsync")]
    public async Task FlushDirtyEntriesAsyncWhenStoreThrowsRestoresDirtyStateAndTelemetryDeltas()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Guid workspaceId = Guid.CreateVersion7();
        DateTimeOffset t0 = new(2026, 6, 5, 10, 0, 0, TimeSpan.Zero);
        FakeTimeProvider timeProvider = new(t0);
        FakeViewerProfileStore store = new(timeProvider) { ThrowOnTelemetryFlush = true };
        ViewerProfileService service = new(store, new FakeLoyaltySettingsStore(), timeProvider: timeProvider);

        await service.RecordWatchTimeAsync(workspaceId, "twitch", "6006", 120, "frank", "Frank", ct);

        Func<Task> failedFlush = async () => _ = await service.FlushDirtyEntriesAsync(ct).ConfigureAwait(false);
        _ = await failedFlush.Should().ThrowAsync<InvalidOperationException>();

        // Clear fault and retry -> delta must not be lost!
        store.ThrowOnTelemetryFlush = false;
        ViewerProfileFlushSummary retry = await service.FlushDirtyEntriesAsync(ct);

        _ = retry.TelemetryDeltasFlushed.Should().Be(1);
        _ = store.FlushedTelemetryItems.Should().ContainSingle();
        _ = store.FlushedTelemetryItems[0].WatchTimeSecondsDelta.Should().Be(120);
    }

    [Fact]
    [Trait("Member", "MergeViewerProfilesAsync")]
    public async Task MergeViewerProfilesAsyncFlushesFirstAndPublishesPermissionsInvalidated()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Guid workspaceId = Guid.CreateVersion7();
        DateTimeOffset t0 = new(2026, 6, 6, 10, 0, 0, TimeSpan.Zero);
        FakeTimeProvider timeProvider = new(t0);
        FakeViewerProfileStore store = new(timeProvider);
        using InMemoryEventBus eventBus = new(NullLogger<InMemoryEventBus>.Instance);

        TaskCompletionSource<PermissionsInvalidatedEvent> permTcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
        using IDisposable sub = eventBus.Subscribe<PermissionsInvalidatedEvent>((evt, cancellationToken) =>
        {
            _ = permTcs.TrySetResult(evt);
            return ValueTask.CompletedTask;
        });

        ViewerProfileService service = new(store, new FakeLoyaltySettingsStore(), eventBus: eventBus, timeProvider: timeProvider);
        await service.RecordWatchTimeAsync(workspaceId, "twitch", "src", 45, "src_login", "Src", ct);
        await service.RecordWatchTimeAsync(workspaceId, "twitch", "dst", 15, "dst_login", "Dst", ct);

        ViewerProfileMergeResult result = await service.MergeViewerProfilesAsync(workspaceId, "twitch", "src", "twitch", "dst", ct);

        _ = result.SourceExisted.Should().BeTrue();
        _ = store.FlushedTelemetryItems.Should().HaveCount(2);
        PermissionsInvalidatedEvent invalidated = await permTcs.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);
        _ = invalidated.WorkspaceId.Should().Be(workspaceId);
    }

    [Fact]
    [Trait("Member", "GetEffectiveProfileAsync")]
    public async Task LinkedIdentitiesCoalesceTelemetryAndDeduplicateActiveViewersWhilePreservingPerIdentityMetadata()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Guid workspaceId = Guid.CreateVersion7();
        Guid canonicalProfileId = Guid.CreateVersion7();
        DateTimeOffset t0 = new(2026, 6, 6, 12, 0, 0, TimeSpan.Zero);
        FakeTimeProvider timeProvider = new(t0);
        FakeViewerProfileStore store = new(timeProvider);

        store.SeedProfile(new ViewerLoyaltyProfile(
            canonicalProfileId,
            workspaceId,
            "twitch",
            "tw-1",
            "alice_tw",
            "AliceTW",
            100,
            60,
            20,
            t0));
        store.LinkIdentity(workspaceId, canonicalProfileId, "discord", "dc-1", "alice_dc", "AliceDC");

        FakeLoyaltySettingsStore settingsStore = new();
        settingsStore.UpsertDirect(new WorkspaceLoyaltySettings
        {
            WorkspaceId = workspaceId,
            IsLoyaltyEnabled = true,
            IsXpEnabled = true,
            XpPerChatMessage = 10,
            XpChatCooldownSeconds = 60,
        });

        ViewerProfileService service = new(store, settingsStore, timeProvider: timeProvider);

        await service.RecordWatchTimeAsync(workspaceId, "twitch", "tw-1", 40, "alice_tw_new", "AliceTWNew", ct);
        await service.ObserveChatMessageAsync(workspaceId, "twitch", "tw-1", "alice_tw_new", "AliceTWNew", ct);

        // Chat on linked Discord identity within 60s cooldown shares canonical cooldown (0 XP awarded)
        timeProvider.Advance(TimeSpan.FromSeconds(20));
        await service.ObserveChatMessageAsync(workspaceId, "discord", "dc-1", "alice_dc_new", "AliceDCNew", ct);
        await service.RecordWatchTimeAsync(workspaceId, "discord", "dc-1", 50, cancellationToken: ct);

        ViewerLoyaltyProfile? effectiveTwitch = await service.GetEffectiveProfileAsync(workspaceId, "twitch", "tw-1", ct);
        ViewerLoyaltyProfile? effectiveDiscord = await service.GetEffectiveProfileAsync(workspaceId, "discord", "dc-1", ct);

        _ = effectiveTwitch.Should().NotBeNull();
        _ = effectiveDiscord.Should().NotBeNull();
        _ = effectiveTwitch!.Id.Should().Be(canonicalProfileId);
        _ = effectiveDiscord!.Id.Should().Be(canonicalProfileId);
        _ = effectiveTwitch.WatchTimeSeconds.Should().Be(150);
        _ = effectiveDiscord.WatchTimeSeconds.Should().Be(150);
        _ = effectiveTwitch.ChatXp.Should().Be(30);
        _ = effectiveDiscord.ChatXp.Should().Be(30);
        _ = effectiveTwitch.LastKnownLogin.Should().Be("alice_tw_new");
        _ = effectiveDiscord.LastKnownLogin.Should().Be("alice_dc_new");

        // Active viewers are deduplicated by canonical profile
        IReadOnlyList<ViewerLoyaltyProfile> activeViewers = service.GetActiveViewers(workspaceId, TimeSpan.FromMinutes(15));
        _ = activeViewers.Should().ContainSingle();
        _ = activeViewers[0].Id.Should().Be(canonicalProfileId);

        ViewerProfileFlushSummary summary = await service.FlushDirtyEntriesAsync(ct);
        _ = summary.IdentityUpdatesFlushed.Should().Be(2);
        _ = summary.TelemetryDeltasFlushed.Should().Be(2);

        ViewerLoyaltyProfile? persistedAfterFlush = await service.GetEffectiveProfileAsync(workspaceId, "twitch", "tw-1", ct);
        _ = persistedAfterFlush!.WatchTimeSeconds.Should().Be(150);
        _ = persistedAfterFlush.ChatXp.Should().Be(30);
    }

    [Fact]
    [Trait("Member", "MergeViewerProfilesAsync")]
    public async Task MergeViewerProfilesAsyncRejectsSameCanonicalProfileAndWritesAuditLog()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Guid workspaceId = Guid.CreateVersion7();
        Guid canonicalProfileId = Guid.CreateVersion7();
        DateTimeOffset t0 = new(2026, 6, 6, 14, 0, 0, TimeSpan.Zero);
        FakeTimeProvider timeProvider = new(t0);
        FakeViewerProfileStore store = new(timeProvider);
        FakeAuditLogService auditLogService = new();

        store.SeedProfile(new ViewerLoyaltyProfile(canonicalProfileId, workspaceId, "twitch", "tw-1", "alice", "Alice", 200, 60, 20, t0));
        store.LinkIdentity(workspaceId, canonicalProfileId, "discord", "dc-1", "alice_dc", "AliceDC");
        store.SeedProfile(new ViewerLoyaltyProfile(Guid.CreateVersion7(), workspaceId, "youtube", "yt-1", "alice_yt", "AliceYT", 50, 30, 10, t0));

        ViewerProfileService service = new(store, new FakeLoyaltySettingsStore(), timeProvider: timeProvider, auditLogService: auditLogService);

        Func<Task> sameProfileMerge = async () =>
            _ = await service.MergeViewerProfilesAsync(workspaceId, "twitch", "tw-1", "discord", "dc-1", ct).ConfigureAwait(false);
        _ = await sameProfileMerge.Should().ThrowAsync<InvalidOperationException>();
        _ = auditLogService.Entries.Should().BeEmpty();

        ViewerProfileMergeResult merged = await service.MergeViewerProfilesAsync(
            workspaceId,
            "youtube",
            "yt-1",
            "twitch",
            "tw-1",
            AuditSource.WebUI,
            Guid.CreateVersion7(),
            "Moderator",
            ct);

        _ = merged.SourceExisted.Should().BeTrue();
        _ = merged.MergedProfile!.Points.Should().Be(250);
        _ = auditLogService.Entries.Should().ContainSingle();
        _ = auditLogService.Entries[0].ActionType.Should().Be("ViewerProfileMerged");
        _ = auditLogService.Entries[0].Source.Should().Be(AuditSource.WebUI);
        _ = auditLogService.Entries[0].ActorDisplayName.Should().Be("Moderator");
    }
    #endregion

    #region ViewerProfileFlushHostedService
    [Fact]
    [Trait("Member", "ViewerProfileFlushHostedService")]
    public async Task ViewerProfileFlushHostedServiceFlushesPeriodicallyAndOnShutdown()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Guid workspaceId = Guid.CreateVersion7();
        DateTimeOffset t0 = new(2026, 6, 7, 12, 0, 0, TimeSpan.Zero);
        FakeTimeProvider timeProvider = new(t0);
        FakeViewerProfileStore store = new(timeProvider);
        ViewerProfileService service = new(store, new FakeLoyaltySettingsStore(), timeProvider: timeProvider);

        using ViewerProfileFlushHostedService hosted = new(service, timeProvider, flushInterval: TimeSpan.FromSeconds(20));
        TaskCompletionSource periodicFlushTcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
        store.OnTelemetryFlushed = () => _ = periodicFlushTcs.TrySetResult();

        await hosted.StartAsync(ct);
        try
        {
            await service.RecordWatchTimeAsync(workspaceId, "twitch", "u1", 60, "u1", "U1", ct);

            DateTimeOffset deadline = DateTimeOffset.UtcNow.AddSeconds(5);
            while (!periodicFlushTcs.Task.IsCompleted && DateTimeOffset.UtcNow < deadline)
            {
                await Task.Delay(15, ct);
                timeProvider.Advance(TimeSpan.FromSeconds(20));
            }

            await periodicFlushTcs.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);
            _ = store.TelemetryFlushCallCount.Should().BeGreaterThanOrEqualTo(1);

            await service.RecordWatchTimeAsync(workspaceId, "twitch", "u1", 30, cancellationToken: ct);
        }
        finally
        {
            await hosted.StopAsync(ct);
        }

        _ = store.FlushedTelemetryItems.Sum(static x => x.WatchTimeSecondsDelta).Should().Be(90);
    }
    #endregion

    #region Providers
    [Fact]
    [Trait("Member", "GetRankTitleAsync")]
    public async Task LoyaltyRankProviderResolvesRankFromBufferedXpAndLoginFallback()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Guid workspaceId = Guid.CreateVersion7();
        DateTimeOffset t0 = new(2026, 6, 8, 12, 0, 0, TimeSpan.Zero);
        FakeTimeProvider timeProvider = new(t0);
        FakeViewerProfileStore store = new(timeProvider);
        store.SeedProfile(new ViewerLoyaltyProfile(
            Guid.CreateVersion7(),
            workspaceId,
            "twitch",
            "7007",
            "grace",
            "Grace",
            0,
            0,
            280,
            t0));

        FakeLoyaltySettingsStore settingsStore = new();
        settingsStore.UpsertDirect(new WorkspaceLoyaltySettings
        {
            WorkspaceId = workspaceId,
            IsLoyaltyEnabled = true,
            IsXpEnabled = true,
            XpPerChatMessage = 10,
            XpChatCooldownSeconds = 0,
            RankTiersJson = JsonSerializer.Serialize(new LoyaltyRankTier[]
            {
                new(1, "Member"),
                new(2, "Captain"),
            }),
        });

        ViewerProfileService service = new(store, settingsStore, timeProvider: timeProvider);
        LoyaltyRankProvider rankProvider = new(service, settingsStore, store);

        // Seeded 280 XP -> Level 1 ("Member"), add 10 buffered XP -> 290 XP -> Level 2 ("Captain")
        _ = (await rankProvider.GetRankTitleAsync(workspaceId, "twitch", "grace", ct)).Should().Be("Member");
        await service.ObserveChatMessageAsync(workspaceId, "twitch", "7007", "grace", "Grace", ct);
        _ = (await rankProvider.GetRankTitleAsync(workspaceId, "twitch", "grace", ct)).Should().Be("Captain");
    }

    [Fact]
    [Trait("Member", "GetCurrencyNameAsync")]
    public async Task LoyaltySettingsProviderResolvesConfiguredOrDefaultCurrencyNames()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Guid configuredWs = Guid.CreateVersion7();
        Guid defaultWs = Guid.CreateVersion7();
        FakeLoyaltySettingsStore settingsStore = new();
        settingsStore.UpsertDirect(new WorkspaceLoyaltySettings
        {
            WorkspaceId = configuredWs,
            CurrencySingularName = "coin",
            CurrencyPluralName = "coins",
        });

        LoyaltySettingsProvider provider = new(settingsStore);

        (string Singular, string Plural) custom = await provider.GetCurrencyNameAsync(configuredWs, ct);
        (string Singular, string Plural) fallback = await provider.GetCurrencyNameAsync(defaultWs, ct);

        _ = custom.Should().Be(("coin", "coins"));
        _ = fallback.Should().Be(("point", "points"));
    }
    #endregion

    [SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase", Justification = "Test store normalizes keys to lowercase invariant.")]
    private sealed class FakeViewerProfileStore(TimeProvider timeProvider) : IViewerProfileStore
    {
        private readonly ConcurrentDictionary<(Guid, string, string), ViewerLoyaltyProfile> _profiles = new();

        private readonly ConcurrentDictionary<(Guid, string, string), Guid> _identityToProfile = new();

        public int IdentityFlushCallCount { get; private set; }

        public int TelemetryFlushCallCount { get; private set; }

        public bool ThrowOnTelemetryFlush { get; set; }

        public Action? OnTelemetryFlushed { get; set; }

        public List<ViewerIdentityFlushItem> FlushedIdentityItems { get; } = [];

        public List<ViewerTelemetryFlushItem> FlushedTelemetryItems { get; } = [];

        public void SeedProfile(ViewerLoyaltyProfile profile)
        {
            (Guid, string, string) key = (profile.WorkspaceId, profile.PlatformId.ToLowerInvariant(), profile.PlatformUserId.ToLowerInvariant());
            this._profiles[key] = profile;
            this._identityToProfile[key] = profile.Id;
        }

        public void LinkIdentity(Guid workspaceId, Guid targetProfileId, string platformId, string platformUserId, string login, string displayName)
        {
            (Guid, string, string) key = (workspaceId, platformId.Trim().ToLowerInvariant(), platformUserId.Trim().ToLowerInvariant());
            this._identityToProfile[key] = targetProfileId;
            ViewerLoyaltyProfile? canonical = this._profiles.Values.FirstOrDefault(p => p.WorkspaceId == workspaceId && p.Id == targetProfileId);
            if (canonical is not null)
            {
                this._profiles[key] = canonical with
                {
                    PlatformId = key.Item2,
                    PlatformUserId = key.Item3,
                    LastKnownLogin = login.Trim().ToLowerInvariant(),
                    LastKnownDisplayName = displayName.Trim(),
                };
            }
        }

        public ValueTask<ViewerLoyaltyProfile?> GetProfileAsync(Guid workspaceId, string platformId, string platformUserId, CancellationToken cancellationToken = default)
        {
            (Guid, string, string) key = (workspaceId, platformId.Trim().ToLowerInvariant(), platformUserId.Trim().ToLowerInvariant());
            if (!this._profiles.TryGetValue(key, out ViewerLoyaltyProfile? profile))
            {
                return ValueTask.FromResult<ViewerLoyaltyProfile?>(null);
            }

            if (this._identityToProfile.TryGetValue(key, out Guid canonicalId))
            {
                ViewerLoyaltyProfile? canonical = this._profiles.Values.FirstOrDefault(p => p.WorkspaceId == workspaceId && p.Id == canonicalId);
                if (canonical is not null)
                {
                    return ValueTask.FromResult<ViewerLoyaltyProfile?>(canonical with
                    {
                        PlatformId = key.Item2,
                        PlatformUserId = key.Item3,
                        LastKnownLogin = profile.LastKnownLogin,
                        LastKnownDisplayName = profile.LastKnownDisplayName,
                    });
                }
            }

            return ValueTask.FromResult<ViewerLoyaltyProfile?>(profile);
        }

        public ValueTask<ViewerLoyaltyProfile?> GetProfileByLoginAsync(Guid workspaceId, string platformId, string login, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._profiles.Values.FirstOrDefault(p => p.WorkspaceId == workspaceId && p.PlatformId.Equals(platformId.Trim(), StringComparison.InvariantCultureIgnoreCase) && string.Equals(p.LastKnownLogin, login.Trim().ToLowerInvariant(), StringComparison.Ordinal)));

        public ValueTask<ViewerLoyaltyProfile> GetOrCreateProfileAsync(Guid workspaceId, string platformId, string platformUserId, string login, string displayName, CancellationToken cancellationToken = default)
        {
            (Guid, string, string) key = (workspaceId, platformId.Trim().ToLowerInvariant(), platformUserId.Trim().ToLowerInvariant());
            ViewerLoyaltyProfile profile = this._profiles.AddOrUpdate(
                key,
                _ => new ViewerLoyaltyProfile(Guid.CreateVersion7(), workspaceId, key.Item2, key.Item3, login, displayName, 0, 0, 0, timeProvider.GetUtcNow()),
                (_, existing) => existing with { LastKnownLogin = login, LastKnownDisplayName = displayName, UpdatedAtUtc = timeProvider.GetUtcNow() });
            return ValueTask.FromResult(profile);
        }

        public ValueTask<IReadOnlyList<ViewerLoyaltyProfile>> GetTopByPointsAsync(Guid workspaceId, int count = 10, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<ViewerLoyaltyProfile>>([.. this._profiles.Values.Where(x => x.WorkspaceId == workspaceId).OrderByDescending(x => x.Points).Take(count)]);

        public ValueTask<ViewerLoyaltyProfile> AdjustPointsAsync(Guid workspaceId, string platformId, string platformUserId, long delta, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public ValueTask<bool> TrySpendPointsAsync(Guid workspaceId, string platformId, string platformUserId, long cost, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public ValueTask AddWatchTimeAndXpAsync(Guid workspaceId, string platformId, string platformUserId, long watchTimeSecondsDelta, long chatXpDelta, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public ValueTask FlushIdentityUpdatesAsync(IReadOnlyList<ViewerIdentityFlushItem> items, CancellationToken cancellationToken = default)
        {
            this.IdentityFlushCallCount++;
            this.FlushedIdentityItems.AddRange(items);
            foreach (ViewerIdentityFlushItem item in items)
            {
                (Guid, string, string) key = (item.WorkspaceId, item.PlatformId, item.PlatformUserId);
                _ = this._profiles.AddOrUpdate(
                    key,
                    _ => new ViewerLoyaltyProfile(Guid.CreateVersion7(), item.WorkspaceId, item.PlatformId, item.PlatformUserId, item.LastKnownLogin, item.LastKnownDisplayName, 0, 0, 0, item.ObservedAtUtc),
                    (_, existing) => existing with { LastKnownLogin = item.LastKnownLogin, LastKnownDisplayName = item.LastKnownDisplayName, UpdatedAtUtc = item.ObservedAtUtc });
            }

            return ValueTask.CompletedTask;
        }

        public ValueTask FlushTelemetryDeltasAsync(IReadOnlyList<ViewerTelemetryFlushItem> items, CancellationToken cancellationToken = default)
        {
            if (this.ThrowOnTelemetryFlush)
            {
                throw new InvalidOperationException("Simulated store failure.");
            }

            this.TelemetryFlushCallCount++;
            this.FlushedTelemetryItems.AddRange(items);
            foreach (ViewerTelemetryFlushItem item in items)
            {
                (Guid, string, string) key = (item.WorkspaceId, item.PlatformId, item.PlatformUserId);
                Guid canonicalId = this._identityToProfile.GetOrAdd(key, static _ => Guid.CreateVersion7());
                _ = this._profiles.AddOrUpdate(
                    key,
                    _ => new ViewerLoyaltyProfile(canonicalId, item.WorkspaceId, item.PlatformId, item.PlatformUserId, string.Empty, string.Empty, 0, item.WatchTimeSecondsDelta, item.ChatXpDelta, timeProvider.GetUtcNow(), false, null, item.LastActivityAtUtc),
                    (_, existing) => existing with
                    {
                        WatchTimeSeconds = existing.WatchTimeSeconds + item.WatchTimeSecondsDelta,
                        ChatXp = existing.ChatXp + item.ChatXpDelta,
                        LastActivityAtUtc = item.LastActivityAtUtc ?? existing.LastActivityAtUtc,
                    });

                foreach (KeyValuePair<(Guid WorkspaceId, string PlatformId, string PlatformUserId), Guid> pair in this._identityToProfile)
                {
                    if (pair.Key.WorkspaceId == item.WorkspaceId && pair.Value == canonicalId && pair.Key != key && this._profiles.TryGetValue(pair.Key, out ViewerLoyaltyProfile? sibling))
                    {
                        this._profiles[pair.Key] = sibling with
                        {
                            WatchTimeSeconds = sibling.WatchTimeSeconds + item.WatchTimeSecondsDelta,
                            ChatXp = sibling.ChatXp + item.ChatXpDelta,
                            LastActivityAtUtc = item.LastActivityAtUtc ?? sibling.LastActivityAtUtc,
                        };
                    }
                }
            }

            this.OnTelemetryFlushed?.Invoke();
            return ValueTask.CompletedTask;
        }

        public ValueTask<FollowRecordResult> RecordFollowAsync(Guid workspaceId, string platformId, string platformUserId, string? login, string? displayName, DateTimeOffset followedAtUtc, CancellationToken cancellationToken = default)
        {
            (Guid, string, string) key = (workspaceId, platformId.Trim().ToLowerInvariant(), platformUserId.Trim().ToLowerInvariant());
            bool isFirst = false;
            ViewerLoyaltyProfile updated = this._profiles.AddOrUpdate(
                key,
                _ =>
                {
                    isFirst = true;
                    return new ViewerLoyaltyProfile(Guid.CreateVersion7(), workspaceId, key.Item2, key.Item3, login ?? string.Empty, displayName ?? string.Empty, 0, 0, 0, timeProvider.GetUtcNow(), true, followedAtUtc);
                },
                (_, existing) =>
                {
                    isFirst = !existing.HasEverFollowed;
                    return existing with
                    {
                        HasEverFollowed = true,
                        FirstFollowedAtUtc = existing.FirstFollowedAtUtc ?? followedAtUtc,
                    };
                });

            return ValueTask.FromResult(new FollowRecordResult(isFirst, updated.FirstFollowedAtUtc ?? followedAtUtc, updated));
        }

        public ValueTask<bool> HasEverFollowedAsync(Guid workspaceId, string platformId, string platformUserId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._profiles.TryGetValue((workspaceId, platformId.Trim().ToLowerInvariant(), platformUserId.Trim().ToLowerInvariant()), out ViewerLoyaltyProfile? p) && p.HasEverFollowed);

        public ValueTask<ViewerLoyaltyProfile> SetPointsAsync(Guid workspaceId, string platformId, string platformUserId, long points, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public ValueTask<PointTransferResult> TryTransferPointsAsync(Guid workspaceId, string platformId, string fromPlatformUserId, string toPlatformUserId, long amount, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public ValueTask<PointTransferResult> TryTransferPointsAsync(Guid workspaceId, string fromPlatformId, string fromPlatformUserId, string toPlatformId, string toPlatformUserId, long amount, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public ValueTask<Guid?> ResolveProfileIdAsync(Guid workspaceId, string platformId, string platformUserId, CancellationToken cancellationToken = default)
        {
            (Guid, string, string) key = (workspaceId, platformId.Trim().ToLowerInvariant(), platformUserId.Trim().ToLowerInvariant());
            return ValueTask.FromResult(this._identityToProfile.TryGetValue(key, out Guid profileId) ? (Guid?)profileId : null);
        }

        public ValueTask<IReadOnlyList<WorkspaceViewerIdentity>> GetIdentitiesAsync(Guid workspaceId, Guid viewerProfileId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<WorkspaceViewerIdentity>>([]);

        public ValueTask<WorkspaceViewerProfile?> GetCanonicalProfileAsync(Guid workspaceId, Guid viewerProfileId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<WorkspaceViewerProfile?>(null);

        public ValueTask<ViewerIdentityLinkResult> ConnectIdentityAsync(Guid workspaceId, Guid targetProfileId, string platformId, string platformUserId, string? login, string? displayName, DateTimeOffset linkedAtUtc, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public ValueTask<ViewerIdentityUnlinkResult> DisconnectIdentityAsync(Guid workspaceId, Guid viewerProfileId, string platformId, string platformUserId, DateTimeOffset unlinkedAtUtc, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public ValueTask<InactivityDecayResult> ApplyInactivityDecayAsync(Guid workspaceId, DateTimeOffset inactiveBeforeUtc, LoyaltyDecayMode mode, decimal decayValue, long floorPoints, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public ValueTask<ViewerProfileMergeResult> MergeProfilesAsync(Guid workspaceId, string sourcePlatformId, string sourcePlatformUserId, string targetPlatformId, string targetPlatformUserId, CancellationToken cancellationToken = default)
        {
            (Guid, string, string) srcKey = (workspaceId, sourcePlatformId.Trim().ToLowerInvariant(), sourcePlatformUserId.Trim().ToLowerInvariant());
            (Guid, string, string) dstKey = (workspaceId, targetPlatformId.Trim().ToLowerInvariant(), targetPlatformUserId.Trim().ToLowerInvariant());

            if (this._identityToProfile.TryGetValue(srcKey, out Guid srcId)
                && this._identityToProfile.TryGetValue(dstKey, out Guid dstId)
                && srcId == dstId)
            {
                throw new InvalidOperationException("Source and target viewer identities already belong to the same canonical profile.");
            }

            _ = this._profiles.TryRemove(srcKey, out ViewerLoyaltyProfile? src);
            _ = this._identityToProfile.TryRemove(srcKey, out _);
            _ = this._profiles.TryGetValue(dstKey, out ViewerLoyaltyProfile? dst);
            if (src is not null && dst is not null)
            {
                dst = dst with
                {
                    Points = dst.Points + src.Points,
                    WatchTimeSeconds = dst.WatchTimeSeconds + src.WatchTimeSeconds,
                    ChatXp = dst.ChatXp + src.ChatXp,
                };
                this._profiles[dstKey] = dst;
            }

            return ValueTask.FromResult(new ViewerProfileMergeResult(src is not null, dst, 0));
        }

        public ValueTask<ViewerDataErasureResult> DeleteViewerDataAsync(Guid workspaceId, string platformId, string platformUserId, CancellationToken cancellationToken = default)
        {
            bool removed = this._profiles.TryRemove((workspaceId, platformId, platformUserId), out _);
            return ValueTask.FromResult(new ViewerDataErasureResult(removed ? 1 : 0, 0, 0, 0, 0, 0, 0, 0));
        }
    }

    private sealed class FakeLoyaltySettingsStore : ILoyaltySettingsStore
    {
        private readonly Dictionary<Guid, WorkspaceLoyaltySettings> _settings = [];

        public void UpsertDirect(WorkspaceLoyaltySettings settings) => this._settings[settings.WorkspaceId] = settings;

        public ValueTask<WorkspaceLoyaltySettings?> GetAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._settings.GetValueOrDefault(workspaceId));

        public ValueTask<WorkspaceLoyaltySettings> GetOrDefaultAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._settings.TryGetValue(workspaceId, out WorkspaceLoyaltySettings? s) ? s : new WorkspaceLoyaltySettings { WorkspaceId = workspaceId });

        public ValueTask<IReadOnlyList<Guid>> GetAllEnabledWorkspaceIdsAsync(CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<Guid>>([.. this._settings.Values.Where(x => x.IsLoyaltyEnabled).Select(x => x.WorkspaceId)]);

        public ValueTask<WorkspaceLoyaltySettings> UpsertAsync(WorkspaceLoyaltySettings settings, CancellationToken cancellationToken = default)
        {
            this._settings[settings.WorkspaceId] = settings;
            return ValueTask.FromResult(settings);
        }
    }

    private sealed class FakePermissionStore : IPermissionStore
    {
        private readonly List<PermissionGroup> _groups = [];

        public List<PermissionGroupMember> AddedMembers { get; } = [];

        public void AddGroup(PermissionGroup group) => this._groups.Add(group);

        public ValueTask<IReadOnlyList<PermissionGroup>> GetGroupsAsync(Guid? workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<PermissionGroup>>([.. this._groups.Where(g => g.WorkspaceId == workspaceId)]);

        public ValueTask AddGroupMemberAsync(PermissionGroupMember member, CancellationToken cancellationToken = default)
        {
            this.AddedMembers.Add(member);
            return ValueTask.CompletedTask;
        }

        public ValueTask<IReadOnlyList<PermissionGrant>> GetGrantsAsync(Guid groupId, CancellationToken cancellationToken = default) => ValueTask.FromResult<IReadOnlyList<PermissionGrant>>([]);
        public ValueTask<PermissionState> EvaluatePermissionAsync(Guid workspaceId, IReadOnlyCollection<Guid> groupIds, string permissionKey, CancellationToken cancellationToken = default) => ValueTask.FromResult(PermissionState.Inherit);
        public ValueTask<Workspace?> GetWorkspaceAsync(Guid workspaceId, CancellationToken cancellationToken = default) => ValueTask.FromResult<Workspace?>(null);
        public ValueTask<IReadOnlyList<PermissionGroup>> GetGlobalGroupsForWorkspaceAsync(Guid workspaceId, CancellationToken cancellationToken = default) => ValueTask.FromResult<IReadOnlyList<PermissionGroup>>([]);
        public ValueTask AssignWorkspaceToGlobalGroupAsync(Guid workspaceId, Guid globalGroupId, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
        public ValueTask RemoveWorkspaceFromGlobalGroupAsync(Guid workspaceId, Guid globalGroupId, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
        public ValueTask<IReadOnlyList<Guid>> GetUserGroupIdsAsync(Guid workspaceId, string platformId, string platformUserId, CancellationToken cancellationToken = default) => ValueTask.FromResult<IReadOnlyList<Guid>>([]);
        public ValueTask<IReadOnlyList<UserPermissionOverride>> GetUserOverridesAsync(Guid workspaceId, string platformId, string platformUserId, CancellationToken cancellationToken = default) => ValueTask.FromResult<IReadOnlyList<UserPermissionOverride>>([]);
        public ValueTask<WorkspacePlatformRoleRoster?> GetPlatformRoleRosterAsync(Guid workspaceId, string platformId, string platformUserId, CancellationToken cancellationToken = default) => ValueTask.FromResult<WorkspacePlatformRoleRoster?>(null);
        public ValueTask<PermissionGroup> UpsertGroupAsync(PermissionGroup group, CancellationToken cancellationToken = default) => ValueTask.FromResult(group);
        public ValueTask DeleteGroupAsync(Guid groupId, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
        public ValueTask SetGrantAsync(Guid groupId, string permissionKey, PermissionState state, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
        public ValueTask SetGrantsBatchAsync(Guid groupId, IReadOnlyDictionary<string, PermissionState> grants, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
        public ValueTask<PermissionGroup> SeedDefaultGlobalGroupAsync(IReadOnlyCollection<string>? enabledDangerousFeatureKeys = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public ValueTask<IReadOnlyList<PermissionGroupMember>> GetGroupMembersAsync(Guid groupId, CancellationToken cancellationToken = default) => ValueTask.FromResult<IReadOnlyList<PermissionGroupMember>>([]);
        public ValueTask RemoveGroupMemberAsync(Guid groupId, string platformId, string platformUserId, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
        public ValueTask SetUserOverrideAsync(UserPermissionOverride userOverride, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
        public ValueTask UpsertRoleRosterAsync(WorkspacePlatformRoleRoster entry, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
        public ValueTask SeedBuiltInWorkspaceGroupsAsync(Guid workspaceId, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
    }

    private sealed class FakeAuditLogService : IAuditLogService
    {
        public List<WorkspaceAuditLog> Entries { get; } = [];

        public ValueTask RecordAsync(WorkspaceAuditLog entry, CancellationToken cancellationToken = default)
        {
            this.Entries.Add(entry);
            return ValueTask.CompletedTask;
        }

        public ValueTask<IReadOnlyList<WorkspaceAuditLog>> GetRecentAsync(Guid workspaceId, int count = 50, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<WorkspaceAuditLog>>([.. this.Entries.Where(x => x.WorkspaceId == workspaceId).OrderByDescending(x => x.TimestampUtc).Take(count)]);
    }
}
