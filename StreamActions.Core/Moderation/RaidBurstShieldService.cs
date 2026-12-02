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

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using StreamActions.Core.Entities.Features;
using StreamActions.Core.Entities.Workspaces;
using StreamActions.Core.Workspaces;
using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;

namespace StreamActions.Core.Moderation;

/// <summary>
/// Thread-safe sliding-window raid and follow/chat burst shield service using <see cref="TimeProvider"/> and <see cref="Lock"/>.
/// </summary>
public sealed partial class RaidBurstShieldService : IRaidBurstShieldService
{
    /// <summary>
    /// Backing moderation persistence store.
    /// </summary>
    private readonly IModerationStore _moderationStore;

    /// <summary>
    /// Announcement queue hold manager used for composable <see cref="QueuePauseReason.BurstShield"/> holds.
    /// </summary>
    private readonly IAnnouncementQueueService _announcementQueueService;

    /// <summary>
    /// Optional workspace lockdown service activated during burst mitigation.
    /// </summary>
    private readonly ILockdownService? _lockdownService;

    /// <summary>
    /// Registered chat platforms keyed by normalized platform identifier.
    /// </summary>
    private readonly Dictionary<string, IChatPlatform> _platforms;

    /// <summary>
    /// Optional workspace store used to resolve attached platform channels when omitted during recovery.
    /// </summary>
    private readonly IWorkspaceStore? _workspaceStore;

    /// <summary>
    /// Optional event bus for publishing <c>burst_shield.activated</c> and <c>burst_shield.cleared</c> events.
    /// </summary>
    private readonly IEventBus? _eventBus;

    /// <summary>
    /// Time provider used for sliding windows and quiet-recovery timing.
    /// </summary>
    private readonly TimeProvider _timeProvider;

    /// <summary>
    /// Logger used for non-fatal burst mitigation diagnostics.
    /// </summary>
    private readonly ILogger<RaidBurstShieldService> _logger;

    /// <summary>
    /// Per-workspace sliding window and burst state keyed by workspace identifier.
    /// </summary>
    private readonly ConcurrentDictionary<Guid, WorkspaceBurstState> _states = new();

    /// <summary>
    /// Initializes a new instance of the <see cref="RaidBurstShieldService"/> class.
    /// </summary>
    /// <param name="moderationStore">The moderation persistence store.</param>
    /// <param name="announcementQueueService">The announcement queue hold service.</param>
    /// <param name="lockdownService">Optional workspace lockdown service.</param>
    /// <param name="platforms">Optional registered chat platforms.</param>
    /// <param name="workspaceStore">Optional workspace store.</param>
    /// <param name="eventBus">Optional event bus.</param>
    /// <param name="timeProvider">Optional time provider; defaults to <see cref="TimeProvider.System"/>.</param>
    /// <param name="logger">Optional logger instance.</param>
    public RaidBurstShieldService(
        IModerationStore moderationStore,
        IAnnouncementQueueService announcementQueueService,
        ILockdownService? lockdownService = null,
        IEnumerable<IChatPlatform>? platforms = null,
        IWorkspaceStore? workspaceStore = null,
        IEventBus? eventBus = null,
        TimeProvider? timeProvider = null,
        ILogger<RaidBurstShieldService>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(moderationStore);
        ArgumentNullException.ThrowIfNull(announcementQueueService);

        this._moderationStore = moderationStore;
        this._announcementQueueService = announcementQueueService;
        this._lockdownService = lockdownService;
        this._platforms = BuildPlatformMap(platforms);
        this._workspaceStore = workspaceStore;
        this._eventBus = eventBus;
        this._timeProvider = timeProvider ?? TimeProvider.System;
        this._logger = logger ?? NullLogger<RaidBurstShieldService>.Instance;
    }

    /// <inheritdoc />
    public ValueTask<BurstShieldEvaluationResult> RecordFollowAsync(
        Guid workspaceId,
        string platformId,
        string channelId,
        string platformUserId,
        string? username = null,
        DateTimeOffset? occurredAtUtc = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(platformId);
        ArgumentException.ThrowIfNullOrWhiteSpace(channelId);
        ArgumentException.ThrowIfNullOrWhiteSpace(platformUserId);

        DateTimeOffset timestamp = occurredAtUtc ?? this._timeProvider.GetUtcNow();
        TrackedBurstAccount account = new(
            timestamp,
            platformId.Trim(),
            channelId.Trim(),
            platformUserId.Trim(),
            username);

        return this.EvaluateEventAsync(workspaceId, account, isFollowEvent: true, cancellationToken);
    }

    /// <inheritdoc />
    public async ValueTask<BurstShieldEvaluationResult> RecordChatMessageAsync(
        IChatMessage message,
        int? accountAgeDays = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(message);

        if (message.Sender.Designations.HasFlag(PlatformUserDesignations.Broadcaster)
            || message.Sender.Designations.HasFlag(PlatformUserDesignations.Moderator))
        {
            BurstShieldStatus current = this.GetStatus(message.WorkspaceId);
            return new BurstShieldEvaluationResult(
                current.IsActive,
                NewlyActivated: false,
                current.RecentFollowCount,
                current.RecentNewAccountChatCount,
                PunishedAccountCount: 0);
        }

        DateTimeOffset now = this._timeProvider.GetUtcNow();
        int? resolvedAgeDays = accountAgeDays;
        if (!resolvedAgeDays.HasValue && message.Sender.AccountCreatedAtUtc is DateTimeOffset createdAt)
        {
            resolvedAgeDays = Math.Max(0, (int)Math.Floor((now - createdAt).TotalDays));
        }

        WorkspaceModerationSettings settings = await this._moderationStore
            .GetOrCreateSettingsAsync(message.WorkspaceId, cancellationToken)
            .ConfigureAwait(false);

        if (!settings.IsEnabled
            || !settings.BurstShieldEnabled
            || !resolvedAgeDays.HasValue
            || resolvedAgeDays.Value >= settings.BurstShieldNewAccountMaxAgeDays)
        {
            BurstShieldStatus status = this.GetStatus(message.WorkspaceId);
            return new BurstShieldEvaluationResult(
                status.IsActive,
                NewlyActivated: false,
                status.RecentFollowCount,
                status.RecentNewAccountChatCount,
                PunishedAccountCount: 0);
        }

        TrackedBurstAccount account = new(
            now,
            message.PlatformId,
            message.Channel.ChannelId,
            message.Sender.PlatformUserId,
            message.Sender.Username);

        return await this.EvaluateEventAsync(
            message.WorkspaceId,
            account,
            isFollowEvent: false,
            settings,
            cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async ValueTask<bool> EvaluateRecoveryAsync(
        Guid workspaceId,
        string? platformId = null,
        string? channelId = null,
        CancellationToken cancellationToken = default)
    {
        if (!this._states.TryGetValue(workspaceId, out WorkspaceBurstState? state))
        {
            return false;
        }

        DateTimeOffset? lastTriggerAtUtc;
        lock (state.SyncLock)
        {
            if (!state.IsActive)
            {
                return false;
            }

            lastTriggerAtUtc = state.LastTriggerAtUtc;
        }

        WorkspaceModerationSettings settings = await this._moderationStore
            .GetOrCreateSettingsAsync(workspaceId, cancellationToken)
            .ConfigureAwait(false);

        DateTimeOffset now = this._timeProvider.GetUtcNow();
        TimeSpan quietWindow = TimeSpan.FromSeconds(Math.Max(1, settings.BurstShieldQuietRecoverySeconds));

        return lastTriggerAtUtc.HasValue && (now - lastTriggerAtUtc.Value) >= quietWindow && await this.ClearBurstShieldAsync(workspaceId, platformId, channelId, cancellationToken)
                .ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async ValueTask<bool> ClearBurstShieldAsync(
        Guid workspaceId,
        string? platformId = null,
        string? channelId = null,
        CancellationToken cancellationToken = default)
    {
        if (!this._states.TryGetValue(workspaceId, out WorkspaceBurstState? state))
        {
            return false;
        }

        bool disableShieldMode;
        bool disableLockdown;
        string? resolvedPlatformId;
        string? resolvedChannelId;

        lock (state.SyncLock)
        {
            if (!state.IsActive)
            {
                return false;
            }

            disableShieldMode = state.ShieldModeActivatedByBurst;
            disableLockdown = state.LockdownActivatedByBurst;
            resolvedPlatformId = !string.IsNullOrWhiteSpace(platformId) ? platformId.Trim() : state.LastPlatformId;
            resolvedChannelId = !string.IsNullOrWhiteSpace(channelId) ? channelId.Trim() : state.LastChannelId;

            state.IsActive = false;
            state.ActivatedAtUtc = null;
            state.LastTriggerAtUtc = null;
            state.ShieldModeActivatedByBurst = false;
            state.LockdownActivatedByBurst = false;
            state.FollowEvents.Clear();
            state.NewAccountChatEvents.Clear();
            state.PunishedAccounts.Clear();
        }

        await this._announcementQueueService
            .ClearHoldReasonAsync(
                workspaceId,
                QueuePauseReason.BurstShield,
                AnnouncementHoldScope.FollowAlerts,
                cancellationToken: cancellationToken)
            .ConfigureAwait(false);

        if (disableLockdown && this._lockdownService is not null)
        {
            _ = await this._lockdownService
                .DisableLockdownAsync(workspaceId, resolvedPlatformId, resolvedChannelId, cancellationToken)
                .ConfigureAwait(false);
        }

        if (disableShieldMode)
        {
            await this.SetShieldModeAsync(workspaceId, resolvedPlatformId, resolvedChannelId, isActive: false, cancellationToken)
                .ConfigureAwait(false);
        }

        if (this._eventBus is not null)
        {
            ModerationEvent clearedEvent = new(
                workspaceId,
                "burst_shield.cleared",
                resolvedPlatformId,
                resolvedChannelId,
                PlatformUserId: null,
                Username: null,
                FilterCategory: nameof(ModerationFilterCategory.Lockdown),
                MatchedRuleId: null,
                ActionType: null,
                WarningDeliveryMode: null,
                Reason: "Raid/follow burst shield cleared.",
                PermitConsumed: false,
                OccurredAtUtc: this._timeProvider.GetUtcNow());

            await this._eventBus.PublishAsync(clearedEvent, cancellationToken).ConfigureAwait(false);
        }

        return true;
    }

    /// <inheritdoc />
    public BurstShieldStatus GetStatus(Guid workspaceId)
    {
        if (!this._states.TryGetValue(workspaceId, out WorkspaceBurstState? state))
        {
            return new BurstShieldStatus(false, null, null, 0, 0);
        }

        lock (state.SyncLock)
        {
            return new BurstShieldStatus(
                state.IsActive,
                state.ActivatedAtUtc,
                state.LastTriggerAtUtc,
                state.FollowEvents.Count,
                state.NewAccountChatEvents.Count);
        }
    }

    /// <summary>
    /// Loads workspace settings and delegates burst window evaluation.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="account">The tracked event account.</param>
    /// <param name="isFollowEvent"><see langword="true"/> for a follow event; <see langword="false"/> for a new-account chat event.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The evaluation result.</returns>
    private async ValueTask<BurstShieldEvaluationResult> EvaluateEventAsync(
        Guid workspaceId,
        TrackedBurstAccount account,
        bool isFollowEvent,
        CancellationToken cancellationToken)
    {
        WorkspaceModerationSettings settings = await this._moderationStore
            .GetOrCreateSettingsAsync(workspaceId, cancellationToken)
            .ConfigureAwait(false);

        return await this.EvaluateEventAsync(workspaceId, account, isFollowEvent, settings, cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>
    /// Records an event in the workspace sliding window and activates burst mitigations when thresholds are met.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="account">The tracked event account.</param>
    /// <param name="isFollowEvent"><see langword="true"/> for a follow event; <see langword="false"/> for a new-account chat event.</param>
    /// <param name="settings">The loaded workspace moderation settings.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The evaluation result.</returns>
    private async ValueTask<BurstShieldEvaluationResult> EvaluateEventAsync(
        Guid workspaceId,
        TrackedBurstAccount account,
        bool isFollowEvent,
        WorkspaceModerationSettings settings,
        CancellationToken cancellationToken)
    {
        if (!settings.IsEnabled || !settings.BurstShieldEnabled)
        {
            BurstShieldStatus status = this.GetStatus(workspaceId);
            return new BurstShieldEvaluationResult(
                status.IsActive,
                NewlyActivated: false,
                status.RecentFollowCount,
                status.RecentNewAccountChatCount,
                PunishedAccountCount: 0);
        }

        WorkspaceBurstState state = this._states.GetOrAdd(workspaceId, static _ => new WorkspaceBurstState());
        DateTimeOffset now = this._timeProvider.GetUtcNow();
        DateTimeOffset referenceTime = account.Timestamp > now ? account.Timestamp : now;

        TimeSpan followWindow = TimeSpan.FromSeconds(Math.Max(1, settings.BurstShieldFollowWindowSeconds));
        TimeSpan chatWindow = TimeSpan.FromSeconds(Math.Max(1, settings.BurstShieldNewAccountChatWindowSeconds));
        int followThreshold = Math.Max(1, settings.BurstShieldFollowThreshold);
        int chatThreshold = Math.Max(1, settings.BurstShieldNewAccountChatThreshold);

        bool newlyActivated = false;
        bool isActive;
        int followCount;
        int chatCount;
        List<TrackedBurstAccount>? accountsToPunish = null;

        lock (state.SyncLock)
        {
            PruneExpired(state.FollowEvents, referenceTime - followWindow);
            PruneExpired(state.NewAccountChatEvents, referenceTime - chatWindow);

            if (isFollowEvent)
            {
                state.FollowEvents.Enqueue(account);
            }
            else
            {
                state.NewAccountChatEvents.Enqueue(account);
            }

            followCount = state.FollowEvents.Count;
            chatCount = state.NewAccountChatEvents.Count;

            bool thresholdExceeded = followCount >= followThreshold || chatCount >= chatThreshold;
            if (thresholdExceeded)
            {
                if (!state.IsActive)
                {
                    newlyActivated = true;
                    state.IsActive = true;
                    state.ActivatedAtUtc = referenceTime;
                    state.ShieldModeActivatedByBurst = settings.BurstShieldActivateShieldMode;
                    state.LockdownActivatedByBurst = settings.BurstShieldActivateLockdown && this._lockdownService is not null;
                }

                state.LastTriggerAtUtc = referenceTime;
                state.LastPlatformId = account.PlatformId;
                state.LastChannelId = account.ChannelId;
            }
            else if (state.IsActive)
            {
                state.LastTriggerAtUtc = referenceTime;
                state.LastPlatformId = account.PlatformId;
                state.LastChannelId = account.ChannelId;
            }

            isActive = state.IsActive;

            if (isActive && settings.BurstShieldAutoPunishAccounts)
            {
                accountsToPunish = CollectUnpunishedAccounts(state);
            }
        }

        if (newlyActivated)
        {
            string triggerReason = followCount >= followThreshold
                ? $"Follow burst detected ({followCount} follows in {settings.BurstShieldFollowWindowSeconds}s)."
                : $"New-account chat burst detected ({chatCount} messages in {settings.BurstShieldNewAccountChatWindowSeconds}s).";

            if (settings.BurstShieldActivateShieldMode)
            {
                await this.SetShieldModeAsync(workspaceId, account.PlatformId, account.ChannelId, isActive: true, cancellationToken)
                    .ConfigureAwait(false);
            }

            if (settings.BurstShieldActivateLockdown && this._lockdownService is not null)
            {
                _ = await this._lockdownService.EnableLockdownAsync(
                    workspaceId,
                    settings.LockdownPolicy,
                    duration: null,
                    reason: triggerReason,
                    timeoutSeconds: settings.LockdownTimeoutSeconds,
                    platformId: account.PlatformId,
                    channelId: account.ChannelId,
                    cancellationToken: cancellationToken).ConfigureAwait(false);
            }

            await this._announcementQueueService
                .SetHoldReasonAsync(
                    workspaceId,
                    QueuePauseReason.BurstShield,
                    AnnouncementHoldScope.FollowAlerts,
                    cancellationToken: cancellationToken)
                .ConfigureAwait(false);

            if (this._eventBus is not null)
            {
                ModerationEvent activatedEvent = new(
                    workspaceId,
                    "burst_shield.activated",
                    account.PlatformId,
                    account.ChannelId,
                    PlatformUserId: null,
                    Username: null,
                    FilterCategory: nameof(ModerationFilterCategory.Lockdown),
                    MatchedRuleId: null,
                    ActionType: settings.BurstShieldAutoPunishAccounts ? settings.BurstShieldAutoPunishAction.ToString() : null,
                    WarningDeliveryMode: null,
                    Reason: triggerReason,
                    PermitConsumed: false,
                    OccurredAtUtc: referenceTime);

                await this._eventBus.PublishAsync(activatedEvent, cancellationToken).ConfigureAwait(false);
            }
        }

        int punishedCount = 0;
        if (accountsToPunish is { Count: > 0 })
        {
            punishedCount = await this.PunishBurstAccountsAsync(workspaceId, settings, accountsToPunish, cancellationToken)
                .ConfigureAwait(false);
        }

        return new BurstShieldEvaluationResult(
            isActive,
            newlyActivated,
            followCount,
            chatCount,
            punishedCount);
    }

    /// <summary>
    /// Removes expired events older than <paramref name="cutoffUtc"/> from the front of <paramref name="queue"/>.
    /// </summary>
    /// <param name="queue">The sliding window queue.</param>
    /// <param name="cutoffUtc">The earliest timestamp retained in the window.</param>
    private static void PruneExpired(Queue<TrackedBurstAccount> queue, DateTimeOffset cutoffUtc)
    {
        while (queue.Count > 0 && queue.Peek().Timestamp < cutoffUtc)
        {
            _ = queue.Dequeue();
        }
    }

    /// <summary>
    /// Collects tracked accounts from active burst windows that have not yet been punished during the current burst.
    /// </summary>
    /// <param name="state">The locked workspace burst state.</param>
    /// <returns>The list of newly queued accounts to punish.</returns>
    private static List<TrackedBurstAccount> CollectUnpunishedAccounts(WorkspaceBurstState state)
    {
        List<TrackedBurstAccount> targets = [];

        foreach (TrackedBurstAccount account in state.FollowEvents)
        {
            AccountKey key = new(account.PlatformId, account.ChannelId, account.PlatformUserId);
            if (state.PunishedAccounts.Add(key))
            {
                targets.Add(account);
            }
        }

        foreach (TrackedBurstAccount account in state.NewAccountChatEvents)
        {
            AccountKey key = new(account.PlatformId, account.ChannelId, account.PlatformUserId);
            if (state.PunishedAccounts.Add(key))
            {
                targets.Add(account);
            }
        }

        return targets;
    }

    /// <summary>
    /// Applies configured automatic burst punishment (<see cref="ModerationActionType.Timeout"/> or <see cref="ModerationActionType.PermanentBan"/>) to tracked accounts.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="settings">The workspace moderation settings.</param>
    /// <param name="accounts">The tracked burst accounts to punish.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The number of accounts punished.</returns>
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Platform enforcement failure on a single burst account must not abort remaining mitigations.")]
    private async ValueTask<int> PunishBurstAccountsAsync(
        Guid workspaceId,
        WorkspaceModerationSettings settings,
        IReadOnlyList<TrackedBurstAccount> accounts,
        CancellationToken cancellationToken)
    {
        const string reason = "Automated raid/follow burst protection.";
        int punished = 0;

        foreach (TrackedBurstAccount account in accounts)
        {
            if (!this._platforms.TryGetValue(account.PlatformId, out IChatPlatform? platform))
            {
                continue;
            }

            try
            {
                switch (settings.BurstShieldAutoPunishAction)
                {
                    case ModerationActionType.PermanentBan:
                        await platform
                            .BanUserAsync(workspaceId, account.ChannelId, account.PlatformUserId, reason, cancellationToken)
                            .ConfigureAwait(false);
                        punished++;
                        break;

                    case ModerationActionType.Timeout:
                        TimeSpan duration = TimeSpan.FromSeconds(Math.Max(1, settings.BurstShieldAutoPunishTimeoutSeconds));
                        await platform
                            .TimeoutUserAsync(workspaceId, account.ChannelId, account.PlatformUserId, duration, reason, cancellationToken)
                            .ConfigureAwait(false);
                        punished++;
                        break;
                    case ModerationActionType.None:
                        break;
                    case ModerationActionType.WarnOnly:
                        break;
                    case ModerationActionType.DeleteOnly:
                        break;
                    case ModerationActionType.DeleteAndWarn:
                        break;
                    default:
                        break;
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                LogBurstAccountPunishFailed(this._logger, account.PlatformUserId, workspaceId, ex);
            }
        }

        return punished;
    }

    /// <summary>
    /// Sets platform Shield Mode for explicit or workspace-attached channels.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="platformId">Optional target platform identifier.</param>
    /// <param name="channelId">Optional target channel identifier.</param>
    /// <param name="isActive">Whether Shield Mode should be activated or deactivated.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous operation.</returns>
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Platform shield mode errors must not prevent burst shield state updates.")]
    private async ValueTask SetShieldModeAsync(
        Guid workspaceId,
        string? platformId,
        string? channelId,
        bool isActive,
        CancellationToken cancellationToken)
    {
        if (this._platforms.Count == 0)
        {
            return;
        }

        if (!string.IsNullOrWhiteSpace(platformId) && this._platforms.TryGetValue(platformId.Trim(), out IChatPlatform? platform))
        {
            string? resolvedChannelId = channelId;
            if (string.IsNullOrWhiteSpace(resolvedChannelId) && this._workspaceStore is not null)
            {
                WorkspacePlatform? attachment = await this._workspaceStore
                    .GetPlatformAsync(workspaceId, platform.PlatformId, cancellationToken)
                    .ConfigureAwait(false);
                resolvedChannelId = attachment?.PlatformChannelId;
            }

            if (!string.IsNullOrWhiteSpace(resolvedChannelId))
            {
                try
                {
                    await platform.SetShieldModeAsync(workspaceId, resolvedChannelId, isActive, cancellationToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    LogBurstShieldModeFailed(this._logger, platform.PlatformId, workspaceId, isActive, ex);
                }
            }

            return;
        }

        if (this._workspaceStore is not null)
        {
            IReadOnlyList<WorkspacePlatform> attachments = await this._workspaceStore
                .GetPlatformsAsync(workspaceId, cancellationToken)
                .ConfigureAwait(false);

            foreach (WorkspacePlatform attachment in attachments)
            {
                if (string.IsNullOrWhiteSpace(attachment.PlatformChannelId)
                    || !this._platforms.TryGetValue(attachment.PlatformId, out IChatPlatform? attachedPlatform))
                {
                    continue;
                }

                try
                {
                    await attachedPlatform.SetShieldModeAsync(workspaceId, attachment.PlatformChannelId, isActive, cancellationToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    LogBurstShieldModeFailed(this._logger, attachedPlatform.PlatformId, workspaceId, isActive, ex);
                }
            }
        }
    }

    /// <summary>
    /// Builds a case-insensitive lookup dictionary from registered <see cref="IChatPlatform"/> adapters.
    /// </summary>
    /// <param name="platforms">Optional platform collection.</param>
    /// <returns>A platform dictionary keyed by <see cref="IChatPlatform.PlatformId"/>.</returns>
    private static Dictionary<string, IChatPlatform> BuildPlatformMap(IEnumerable<IChatPlatform>? platforms)
    {
        Dictionary<string, IChatPlatform> map = new(StringComparer.OrdinalIgnoreCase);
        if (platforms is null)
        {
            return map;
        }

        foreach (IChatPlatform platform in platforms)
        {
            if (platform is not null && !string.IsNullOrWhiteSpace(platform.PlatformId))
            {
                map[platform.PlatformId.Trim()] = platform;
            }
        }

        return map;
    }

    /// <summary>
    /// Logs a warning when punishing a burst-participating account fails.
    /// </summary>
    /// <param name="logger">The logger instance.</param>
    /// <param name="platformUserId">The target user identifier.</param>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="exception">The exception thrown by the platform adapter.</param>
    [LoggerMessage(Level = LogLevel.Warning, Message = "Failed to auto-punish burst account '{PlatformUserId}' in workspace {WorkspaceId}.")]
    private static partial void LogBurstAccountPunishFailed(ILogger logger, string platformUserId, Guid workspaceId, Exception exception);

    /// <summary>
    /// Logs a warning when toggling platform shield mode during burst mitigation fails.
    /// </summary>
    /// <param name="logger">The logger instance.</param>
    /// <param name="platformId">The platform identifier.</param>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="isActive">The target shield mode state.</param>
    /// <param name="exception">The exception thrown by the platform adapter.</param>
    [LoggerMessage(Level = LogLevel.Warning, Message = "Failed to update Shield Mode ({IsActive}) during burst mitigation on '{PlatformId}' for workspace {WorkspaceId}.")]
    private static partial void LogBurstShieldModeFailed(ILogger logger, string platformId, Guid workspaceId, bool isActive, Exception exception);

    /// <summary>
    /// Per-workspace mutable burst tracking state protected by <see cref="Lock"/>.
    /// </summary>
    private sealed class WorkspaceBurstState
    {
        /// <summary>
        /// Gets the synchronization lock protecting all fields on this instance.
        /// </summary>
        public Lock SyncLock { get; } = new();

        /// <summary>
        /// Gets the sliding window queue of recent follow events.
        /// </summary>
        public Queue<TrackedBurstAccount> FollowEvents { get; } = [];

        /// <summary>
        /// Gets the sliding window queue of recent new-account chat events.
        /// </summary>
        public Queue<TrackedBurstAccount> NewAccountChatEvents { get; } = [];

        /// <summary>
        /// Gets the set of accounts already punished during the active burst window.
        /// </summary>
        public HashSet<AccountKey> PunishedAccounts { get; } = [];

        /// <summary>
        /// Gets or sets a value indicating whether burst mitigation is currently active.
        /// </summary>
        public bool IsActive { get; set; }

        /// <summary>
        /// Gets or sets the UTC timestamp when the current burst activated.
        /// </summary>
        public DateTimeOffset? ActivatedAtUtc { get; set; }

        /// <summary>
        /// Gets or sets the UTC timestamp of the most recent burst-threshold hit.
        /// </summary>
        public DateTimeOffset? LastTriggerAtUtc { get; set; }

        /// <summary>
        /// Gets or sets a value indicating whether platform shield mode was activated by this burst.
        /// </summary>
        public bool ShieldModeActivatedByBurst { get; set; }

        /// <summary>
        /// Gets or sets a value indicating whether workspace lockdown was activated by this burst.
        /// </summary>
        public bool LockdownActivatedByBurst { get; set; }

        /// <summary>
        /// Gets or sets the most recently observed platform identifier for this burst.
        /// </summary>
        public string? LastPlatformId { get; set; }

        /// <summary>
        /// Gets or sets the most recently observed channel identifier for this burst.
        /// </summary>
        public string? LastChannelId { get; set; }
    }

    /// <summary>
    /// Tracked account participation record stored in burst sliding windows.
    /// </summary>
    /// <param name="Timestamp">The UTC timestamp when the event was recorded.</param>
    /// <param name="PlatformId">The platform identifier.</param>
    /// <param name="ChannelId">The channel identifier.</param>
    /// <param name="PlatformUserId">The platform user identifier.</param>
    /// <param name="Username">Optional username.</param>
    private sealed record TrackedBurstAccount(
        DateTimeOffset Timestamp,
        string PlatformId,
        string ChannelId,
        string PlatformUserId,
        string? Username);

    /// <summary>
    /// Deduplication key identifying a punished platform user within a channel.
    /// </summary>
    /// <param name="PlatformId">The platform identifier.</param>
    /// <param name="ChannelId">The channel identifier.</param>
    /// <param name="PlatformUserId">The platform user identifier.</param>
    private readonly record struct AccountKey(string PlatformId, string ChannelId, string PlatformUserId);
}
