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
using StreamActions.Core.Entities.Workspaces;
using StreamActions.Core.Events;
using StreamActions.Core.Moderation;
using StreamActions.Core.Overlays;
using StreamActions.Core.Workspaces;
using System.Collections.Concurrent;
using Xunit;

namespace StreamActions.Core.Tests.Moderation;

/// <summary>
/// Unit tests for <see cref="LockdownService"/> and <see cref="RaidBurstShieldService"/>.
/// </summary>
public sealed class LockdownAndBurstShieldTests
{
    #region LockdownService

    /// <summary>
    /// Verifies that enabling and disabling lockdown persists state, toggles platform Shield Mode, publishes <see cref="ModerationEvent"/> notifications, and auto-expires after duration.
    /// </summary>
    [Fact]
    [Trait("Member", "EnableLockdownAsync")]
    public async Task EnableLockdownAsyncTimedDurationTogglesShieldModePublishesEventsAndAutoExpires()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        FakeTimeProvider timeProvider = new(new DateTimeOffset(2026, 12, 1, 15, 0, 0, TimeSpan.Zero));
        InMemoryModerationStore store = new(timeProvider);
        RecordingChatPlatform platform = new("twitch");
        InMemoryWorkspaceStore workspaceStore = new();
        Guid workspaceId = Guid.NewGuid();
        workspaceStore.Platforms.Add(new WorkspacePlatform
        {
            Id = Guid.NewGuid(),
            WorkspaceId = workspaceId,
            PlatformId = "twitch",
            PlatformChannelId = "chan-1",
        });

        using InMemoryEventBus eventBus = new(NullLogger<InMemoryEventBus>.Instance);
        ConcurrentQueue<ModerationEvent> events = new();
        TaskCompletionSource twoEventsTcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
        using IDisposable sub = eventBus.Subscribe<ModerationEvent>((evt, token) =>
        {
            events.Enqueue(evt);
            if (events.Count >= 2)
            {
                _ = twoEventsTcs.TrySetResult();
            }

            return ValueTask.CompletedTask;
        });

        LockdownService service = new(
            store,
            [platform],
            workspaceStore,
            eventBus,
            timeProvider: timeProvider);

        LockdownStatus enabled = await service.EnableLockdownAsync(
            workspaceId,
            LockdownPolicy.TimeoutAllNonExempt,
            TimeSpan.FromMinutes(5),
            "Raid incoming",
            timeoutSeconds: 120,
            platformId: "twitch",
            channelId: "chan-1",
            cancellationToken: ct);

        _ = enabled.IsActive.Should().BeTrue();
        _ = enabled.Policy.Should().Be(LockdownPolicy.TimeoutAllNonExempt);
        _ = enabled.TimeoutSeconds.Should().Be(120);
        _ = enabled.ExpiresAtUtc.Should().Be(timeProvider.GetUtcNow().AddMinutes(5));
        _ = platform.ShieldModeChanges.Should().ContainSingle().Which.Should().Be(("chan-1", true));

        timeProvider.Advance(TimeSpan.FromMinutes(5));

        LockdownStatus expired = await service.GetStatusAsync(workspaceId, ct);
        _ = expired.IsActive.Should().BeFalse();
        _ = platform.ShieldModeChanges.Should().Equal([("chan-1", true), ("chan-1", false)]);

        await twoEventsTcs.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);
        _ = events.Select(static e => e.EventType).Should().Equal(["lockdown.enabled", "lockdown.disabled"]);
    }

    /// <summary>
    /// Verifies that <see cref="LockdownService.IsExemptFromLockdownAsync"/> honors Broadcaster/Moderator roles, <c>moderation.bypass_*</c> permissions, and policy-specific designations.
    /// </summary>
    /// <param name="policy">The active lockdown policy.</param>
    /// <param name="designations">The sender's platform designations.</param>
    /// <param name="expectedExempt">Whether the sender should be exempt.</param>
    [Theory]
    [Trait("Member", "IsExemptFromLockdownAsync")]
    [InlineData(LockdownPolicy.FollowerOnly, PlatformUserDesignations.None, false)]
    [InlineData(LockdownPolicy.FollowerOnly, PlatformUserDesignations.Follower, true)]
    [InlineData(LockdownPolicy.SubscriberOnly, PlatformUserDesignations.Follower, false)]
    [InlineData(LockdownPolicy.SubscriberOnly, PlatformUserDesignations.Subscriber, true)]
    [InlineData(LockdownPolicy.VipOrHigherOnly, PlatformUserDesignations.Subscriber, false)]
    [InlineData(LockdownPolicy.VipOrHigherOnly, PlatformUserDesignations.Vip, true)]
    [InlineData(LockdownPolicy.DeleteAllNonExempt, PlatformUserDesignations.Vip, false)]
    [InlineData(LockdownPolicy.DeleteAllNonExempt, PlatformUserDesignations.Moderator, true)]
    [InlineData(LockdownPolicy.TimeoutAllNonExempt, PlatformUserDesignations.Subscriber, false)]
    [InlineData(LockdownPolicy.TimeoutAllNonExempt, PlatformUserDesignations.Broadcaster, true)]
    public async Task IsExemptFromLockdownAsyncEvaluatesPolicyDesignations(
        LockdownPolicy policy,
        PlatformUserDesignations designations,
        bool expectedExempt)
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        InMemoryModerationStore store = new();
        LockdownService service = new(store);
        Guid workspaceId = Guid.NewGuid();
        WorkspaceModerationSettings settings = new()
        {
            WorkspaceId = workspaceId,
            LockdownActive = true,
            LockdownPolicy = policy,
        };

        ChatMessage message = CreateMessage(workspaceId, "viewer-1", "viewer", designations, "hello");
        bool exempt = await service.IsExemptFromLockdownAsync(message, settings, ct);

        _ = exempt.Should().Be(expectedExempt);
    }

    /// <summary>
    /// Verifies that a user granted <see cref="BuiltInPermissionKeys.ModerationBypassSpam"/> is exempt even under <see cref="LockdownPolicy.DeleteAllNonExempt"/>.
    /// </summary>
    [Fact]
    [Trait("Member", "IsExemptFromLockdownAsync")]
    public async Task IsExemptFromLockdownAsyncUserWithModerationBypassPermissionIsExempt()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        InMemoryModerationStore store = new();
        StubPermissionService permissions = new([BuiltInPermissionKeys.ModerationBypassSpam]);
        LockdownService service = new(store, permissions);
        Guid workspaceId = Guid.NewGuid();

        WorkspaceModerationSettings settings = new()
        {
            WorkspaceId = workspaceId,
            LockdownActive = true,
            LockdownPolicy = LockdownPolicy.DeleteAllNonExempt,
        };

        ChatMessage message = CreateMessage(workspaceId, "trusted-1", "trusted", PlatformUserDesignations.None, "hello");
        bool exempt = await service.IsExemptFromLockdownAsync(message, settings, ct);

        _ = exempt.Should().BeTrue();
    }

    #endregion

    #region RaidBurstShieldService

    /// <summary>
    /// Verifies that reaching the follow burst threshold activates Shield Mode, Lockdown, and follow-scoped <see cref="QueuePauseReason.BurstShield"/> without clobbering <see cref="QueuePauseReason.Manual"/> or <see cref="QueuePauseReason.NoVisibleRenderer"/> holds, and quiet-window recovery clears only <see cref="QueuePauseReason.BurstShield"/>.
    /// </summary>
    [Fact]
    [Trait("Member", "RecordFollowAsync")]
    public async Task RecordFollowAsyncThresholdHitAndQuietRecoveryComposesAndRestoresHoldsWithoutClobberingManualOrRenderer()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        FakeTimeProvider timeProvider = new(new DateTimeOffset(2026, 12, 1, 16, 0, 0, TimeSpan.Zero));
        InMemoryModerationStore store = new(timeProvider);
        InMemoryAnnouncementQueueService queueService = new();
        RecordingChatPlatform platform = new("twitch");
        InMemoryWorkspaceStore workspaceStore = new();
        Guid workspaceId = Guid.NewGuid();

        workspaceStore.Platforms.Add(new WorkspacePlatform
        {
            Id = Guid.NewGuid(),
            WorkspaceId = workspaceId,
            PlatformId = "twitch",
            PlatformChannelId = "chan-1",
        });

        _ = await store.UpsertSettingsAsync(new WorkspaceModerationSettings
        {
            WorkspaceId = workspaceId,
            IsEnabled = true,
            BurstShieldEnabled = true,
            BurstShieldFollowThreshold = 3,
            BurstShieldFollowWindowSeconds = 10,
            BurstShieldQuietRecoverySeconds = 30,
            BurstShieldActivateShieldMode = true,
            BurstShieldActivateLockdown = true,
            LockdownActivateShieldMode = true,
            LockdownPolicy = LockdownPolicy.FollowerOnly,
        }, ct);

        await queueService.SetHoldReasonAsync(workspaceId, QueuePauseReason.Manual, AnnouncementHoldScope.FollowAlerts, cancellationToken: ct);
        await queueService.SetHoldReasonAsync(workspaceId, QueuePauseReason.NoVisibleRenderer, AnnouncementHoldScope.All, cancellationToken: ct);

        using InMemoryEventBus eventBus = new(NullLogger<InMemoryEventBus>.Instance);
        TaskCompletionSource activatedTcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource clearedTcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
        using IDisposable sub = eventBus.Subscribe<ModerationEvent>((evt, token) =>
        {
            if (evt.EventType == "burst_shield.activated")
            {
                _ = activatedTcs.TrySetResult();
            }
            else if (evt.EventType == "burst_shield.cleared")
            {
                _ = clearedTcs.TrySetResult();
            }

            return ValueTask.CompletedTask;
        });

        LockdownService lockdownService = new(store, [platform], workspaceStore, eventBus, timeProvider: timeProvider);
        RaidBurstShieldService burstService = new(
            store,
            queueService,
            lockdownService,
            [platform],
            workspaceStore,
            eventBus,
            timeProvider);

        _ = (await burstService.RecordFollowAsync(workspaceId, "twitch", "chan-1", "f-1", cancellationToken: ct)).IsBurstActive.Should().BeFalse();
        _ = (await burstService.RecordFollowAsync(workspaceId, "twitch", "chan-1", "f-2", cancellationToken: ct)).IsBurstActive.Should().BeFalse();

        BurstShieldEvaluationResult third = await burstService.RecordFollowAsync(workspaceId, "twitch", "chan-1", "f-3", cancellationToken: ct);
        _ = third.IsBurstActive.Should().BeTrue();
        _ = third.NewlyActivated.Should().BeTrue();
        _ = third.FollowCountInWindow.Should().Be(3);

        await activatedTcs.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);

        QueuePauseReason activeFollowHolds = await queueService.GetActiveHoldReasonsAsync(workspaceId, AnnouncementHoldScope.FollowAlerts, cancellationToken: ct);
        _ = activeFollowHolds.Should().HaveFlag(QueuePauseReason.BurstShield);
        _ = activeFollowHolds.Should().HaveFlag(QueuePauseReason.Manual);
        _ = activeFollowHolds.Should().HaveFlag(QueuePauseReason.NoVisibleRenderer);

        _ = (await lockdownService.GetStatusAsync(workspaceId, ct)).IsActive.Should().BeTrue();
        _ = platform.ShieldModeChanges.Should().Contain(("chan-1", true));

        // Before quiet recovery window elapses, recovery returns false.
        timeProvider.Advance(TimeSpan.FromSeconds(20));
        _ = (await burstService.EvaluateRecoveryAsync(workspaceId, "twitch", "chan-1", ct)).Should().BeFalse();

        // After quiet recovery window elapses, only BurstShield is cleared while Manual and NoVisibleRenderer stay intact.
        timeProvider.Advance(TimeSpan.FromSeconds(15));
        _ = (await burstService.EvaluateRecoveryAsync(workspaceId, "twitch", "chan-1", ct)).Should().BeTrue();

        await clearedTcs.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);

        QueuePauseReason postRecoveryHolds = await queueService.GetActiveHoldReasonsAsync(workspaceId, AnnouncementHoldScope.FollowAlerts, cancellationToken: ct);
        _ = postRecoveryHolds.Should().NotHaveFlag(QueuePauseReason.BurstShield);
        _ = postRecoveryHolds.Should().HaveFlag(QueuePauseReason.Manual);
        _ = postRecoveryHolds.Should().HaveFlag(QueuePauseReason.NoVisibleRenderer);
        _ = (await lockdownService.GetStatusAsync(workspaceId, ct)).IsActive.Should().BeFalse();
        _ = platform.ShieldModeChanges.Last().IsActive.Should().BeFalse();
    }

    /// <summary>
    /// Verifies that new-account chat bursts trigger burst protection and auto-punish tracked accounts when <c>BurstShieldAutoPunishAccounts</c> is enabled.
    /// </summary>
    [Fact]
    [Trait("Member", "RecordChatMessageAsync")]
    public async Task RecordChatMessageAsyncNewAccountChatBurstTriggersAndAutoPunishesTrackedAccounts()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        FakeTimeProvider timeProvider = new(new DateTimeOffset(2026, 12, 1, 16, 0, 0, TimeSpan.Zero));
        InMemoryModerationStore store = new(timeProvider);
        InMemoryAnnouncementQueueService queueService = new();
        RecordingChatPlatform platform = new("twitch");
        Guid workspaceId = Guid.NewGuid();

        _ = await store.UpsertSettingsAsync(new WorkspaceModerationSettings
        {
            WorkspaceId = workspaceId,
            IsEnabled = true,
            BurstShieldEnabled = true,
            BurstShieldNewAccountChatThreshold = 2,
            BurstShieldNewAccountChatWindowSeconds = 10,
            BurstShieldNewAccountMaxAgeDays = 7,
            BurstShieldActivateShieldMode = true,
            BurstShieldActivateLockdown = false,
            BurstShieldAutoPunishAccounts = true,
            BurstShieldAutoPunishAction = ModerationActionType.Timeout,
            BurstShieldAutoPunishTimeoutSeconds = 600,
        }, ct);

        RaidBurstShieldService burstService = new(
            store,
            queueService,
            lockdownService: null,
            [platform],
            timeProvider: timeProvider);

        // Veteran account (30 days old) does not count toward new-account chat threshold.
        ChatMessage veteranMsg = CreateMessage(
            workspaceId,
            "vet-1",
            "veteran",
            PlatformUserDesignations.None,
            "hi",
            timeProvider.GetUtcNow().AddDays(-30));
        _ = (await burstService.RecordChatMessageAsync(veteranMsg, cancellationToken: ct)).IsBurstActive.Should().BeFalse();

        ChatMessage newUser1 = CreateMessage(
            workspaceId,
            "bot-1",
            "bot1",
            PlatformUserDesignations.None,
            "raid msg 1",
            timeProvider.GetUtcNow().AddDays(-1));
        ChatMessage newUser2 = CreateMessage(
            workspaceId,
            "bot-2",
            "bot2",
            PlatformUserDesignations.None,
            "raid msg 2",
            timeProvider.GetUtcNow().AddHours(-2));

        _ = (await burstService.RecordChatMessageAsync(newUser1, cancellationToken: ct)).IsBurstActive.Should().BeFalse();
        BurstShieldEvaluationResult second = await burstService.RecordChatMessageAsync(newUser2, cancellationToken: ct);

        _ = second.IsBurstActive.Should().BeTrue();
        _ = second.NewlyActivated.Should().BeTrue();
        _ = second.PunishedAccountCount.Should().Be(2);
        _ = platform.Timeouts.Select(static t => t.UserId).Should().BeEquivalentTo(["bot-1", "bot-2"]);
        _ = platform.Timeouts.Should().OnlyContain(static t => t.Duration == TimeSpan.FromSeconds(600));
    }

    #endregion

    /// <summary>
    /// Creates a test <see cref="ChatMessage"/> instance.
    /// </summary>
    private static ChatMessage CreateMessage(
        Guid workspaceId,
        string userId,
        string username,
        PlatformUserDesignations designations,
        string rawText,
        DateTimeOffset? accountCreatedAtUtc = null)
    {
        ChatUser sender = new("twitch", userId, username, username, designations)
        {
            AccountCreatedAtUtc = accountCreatedAtUtc,
        };
        ChatChannel channel = new(workspaceId, "twitch", "chan-1", "streamer");
        return new ChatMessage(workspaceId, "twitch", Guid.NewGuid().ToString("N"), sender, channel, rawText, DateTimeOffset.UnixEpoch);
    }

    /// <summary>
    /// Stub <see cref="IPermissionService"/> allowing configured permission keys.
    /// </summary>
    private sealed class StubPermissionService(IEnumerable<string> allowedKeys) : IPermissionService
    {
        /// <summary>
        /// Set of allowed permission keys.
        /// </summary>
        private readonly HashSet<string> _allowed = new(allowedKeys, StringComparer.OrdinalIgnoreCase);

        /// <inheritdoc />
        public ValueTask<PermissionEvaluationResult> EvaluateAsync(
            Guid workspaceId,
            PlatformUserIdentity actor,
            string permissionKey,
            CancellationToken cancellationToken = default)
        {
            bool allowed = this._allowed.Contains(permissionKey);
            return ValueTask.FromResult(allowed
                ? new PermissionEvaluationResult(true, PermissionState.Allow, "Stub allow")
                : new PermissionEvaluationResult(false, PermissionState.Deny, "Stub deny"));
        }

        /// <inheritdoc />
        public ValueTask<bool> IsAllowedAsync(
            Guid workspaceId,
            PlatformUserIdentity actor,
            string permissionKey,
            CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._allowed.Contains(permissionKey));

        public ValueTask InvalidateWorkspaceAsync(Guid workspaceId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public ValueTask InvalidateGlobalAsync(CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public ValueTask<PermissionAuditBreakdown> ExplainWorkspacePermissionAsync(Guid workspaceId, string permissionKey, bool viewerIsRootOrGlobalAdmin = true, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public ValueTask<IReadOnlyList<PermissionAuditBreakdown>> ExplainWorkspacePermissionsAsync(Guid workspaceId, bool viewerIsRootOrGlobalAdmin = true, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public ValueTask<PermissionAuditBreakdown> ExplainUserPermissionAsync(Guid workspaceId, PlatformUserIdentity actor, string permissionKey, bool viewerIsRootOrGlobalAdmin = false, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public ValueTask<IReadOnlyList<PermissionAuditBreakdown>> ExplainUserPermissionsAsync(Guid workspaceId, PlatformUserIdentity actor, bool viewerIsRootOrGlobalAdmin = false, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public ValueTask<WorkspaceResourceQuotas> GetEffectiveResourceQuotasAsync(Guid workspaceId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
    }

    /// <summary>
    /// Minimal <see cref="IWorkspaceStore"/> stub returning configured <see cref="WorkspacePlatform"/> attachments.
    /// </summary>
    private sealed class InMemoryWorkspaceStore : IWorkspaceStore
    {
        /// <summary>
        /// Gets the mutable list of configured workspace platforms.
        /// </summary>
        public List<WorkspacePlatform> Platforms { get; } = [];

        /// <inheritdoc />
        public ValueTask<Workspace?> GetByIdAsync(Guid workspaceId, CancellationToken cancellationToken = default) => ValueTask.FromResult<Workspace?>(null);
        /// <inheritdoc />
        public ValueTask<IReadOnlyList<Workspace>> GetByOwnerAsync(Guid ownerUserId, CancellationToken cancellationToken = default) => ValueTask.FromResult<IReadOnlyList<Workspace>>([]);
        /// <inheritdoc />
        public ValueTask<IReadOnlyList<Workspace>> GetAllAsync(CancellationToken cancellationToken = default) => ValueTask.FromResult<IReadOnlyList<Workspace>>([]);
        /// <inheritdoc />
        public ValueTask<Workspace> CreateWorkspaceAsync(Workspace workspace, WorkspacePlatform? primaryPlatform = null, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        /// <inheritdoc />
        public ValueTask<Workspace> UpdateWorkspaceAsync(Workspace workspace, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        /// <inheritdoc />
        public ValueTask<bool> DeleteWorkspaceAsync(Guid workspaceId, CancellationToken cancellationToken = default) => ValueTask.FromResult(false);
        /// <inheritdoc />
        public ValueTask<IReadOnlyList<WorkspacePlatform>> GetPlatformsAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<WorkspacePlatform>>([.. this.Platforms.Where(p => p.WorkspaceId == workspaceId)]);
        /// <inheritdoc />
        public ValueTask<WorkspacePlatform?> GetPlatformAsync(Guid workspaceId, string platformId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this.Platforms.FirstOrDefault(p => p.WorkspaceId == workspaceId && string.Equals(p.PlatformId, platformId, StringComparison.OrdinalIgnoreCase)));
        /// <inheritdoc />
        public ValueTask<WorkspacePlatform> UpsertPlatformAsync(WorkspacePlatform platform, string? plaintextCustomClientSecret = null, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        /// <inheritdoc />
        public ValueTask<WorkspacePlatform> SetCustomOAuthAppAsync(Guid workspaceId, string platformId, string? clientId, string? clientSecret, Uri? redirectUri = null, bool clearClientSecret = false, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        /// <inheritdoc />
        public ValueTask<PlatformOAuthAppCredentials?> GetCustomOAuthAppAsync(Guid workspaceId, string platformId, CancellationToken cancellationToken = default) => ValueTask.FromResult<PlatformOAuthAppCredentials?>(null);
        /// <inheritdoc />
        public ValueTask<bool> RemovePlatformAsync(Guid workspaceId, string platformId, CancellationToken cancellationToken = default) => ValueTask.FromResult(false);
    }

    /// <summary>
    /// Recording <see cref="IChatPlatform"/> test double capturing Shield Mode and timeout invocations.
    /// </summary>
    private sealed class RecordingChatPlatform(string platformId) : IChatPlatform
    {
        /// <summary>
        /// Gets the recorded Shield Mode invocations.
        /// </summary>
        public ConcurrentQueue<(string ChannelId, bool IsActive)> ShieldModeChanges { get; } = new();

        /// <summary>
        /// Gets the recorded timeout invocations.
        /// </summary>
        public ConcurrentQueue<(string UserId, TimeSpan Duration)> Timeouts { get; } = new();

        /// <inheritdoc />
        public string PlatformId { get; } = platformId;

        /// <inheritdoc />
        public string DisplayName => this.PlatformId;

        /// <inheritdoc />
        public PlatformCapabilities Capabilities => PlatformCapabilities.Chat;

        /// <inheritdoc />
        public ValueTask ConnectWorkspaceAsync(Guid workspaceId, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
        /// <inheritdoc />
        public ValueTask DisconnectWorkspaceAsync(Guid workspaceId, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
        /// <inheritdoc />
        public ValueTask SendMessageAsync(Guid workspaceId, string channelId, string message, string? replyToMessageId = null, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc />
        public ValueTask TimeoutUserAsync(Guid workspaceId, string channelId, string platformUserId, TimeSpan duration, string? reason = null, CancellationToken cancellationToken = default)
        {
            this.Timeouts.Enqueue((platformUserId, duration));
            return ValueTask.CompletedTask;
        }

        /// <inheritdoc />
        public ValueTask SetShieldModeAsync(Guid workspaceId, string channelId, bool isActive, CancellationToken cancellationToken = default)
        {
            this.ShieldModeChanges.Enqueue((channelId, isActive));
            return ValueTask.CompletedTask;
        }
    }
}
