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

namespace StreamActions.Core.Moderation;

/// <summary>
/// Represents the current raid and follow/chat burst-shield status for a workspace.
/// </summary>
/// <param name="IsActive"><see langword="true"/> if burst-shield protection is currently active; otherwise, <see langword="false"/>.</param>
/// <param name="ActivatedAtUtc">The UTC timestamp when the current burst shield activated, if active.</param>
/// <param name="LastTriggerAtUtc">The UTC timestamp of the most recent burst-threshold hit, if active.</param>
/// <param name="RecentFollowCount">The number of follow events currently tracked within the sliding window.</param>
/// <param name="RecentNewAccountChatCount">The number of new-account chat messages currently tracked within the sliding window.</param>
public sealed record BurstShieldStatus(
    bool IsActive,
    DateTimeOffset? ActivatedAtUtc,
    DateTimeOffset? LastTriggerAtUtc,
    int RecentFollowCount,
    int RecentNewAccountChatCount);

/// <summary>
/// Summarizes the outcome of recording a follow or new-account chat event in <see cref="IRaidBurstShieldService"/>.
/// </summary>
/// <param name="IsBurstActive"><see langword="true"/> if burst-shield protection is active after this event.</param>
/// <param name="NewlyActivated"><see langword="true"/> if this event caused the burst shield to transition from inactive to active.</param>
/// <param name="FollowCountInWindow">Current follow event count inside the workspace sliding window.</param>
/// <param name="NewAccountChatCountInWindow">Current new-account chat event count inside the workspace sliding window.</param>
/// <param name="PunishedAccountCount">The number of tracked burst accounts punished during this evaluation.</param>
public sealed record BurstShieldEvaluationResult(
    bool IsBurstActive,
    bool NewlyActivated,
    int FollowCountInWindow,
    int NewAccountChatCountInWindow,
    int PunishedAccountCount);

/// <summary>
/// Detects sudden follow and new-account chat bursts and coordinates automated Shield Mode, lockdown, follow-alert holds, and quiet-window recovery.
/// </summary>
public interface IRaidBurstShieldService
{
    /// <summary>
    /// Records an incoming platform follow event and evaluates whether the follow burst threshold has been reached.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="platformId">The platform identifier.</param>
    /// <param name="channelId">The channel identifier.</param>
    /// <param name="platformUserId">The follower's platform user identifier.</param>
    /// <param name="username">Optional follower username.</param>
    /// <param name="occurredAtUtc">Optional event timestamp; defaults to current UTC time.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="BurstShieldEvaluationResult"/> summarizing the window state and any triggered protections.</returns>
    ValueTask<BurstShieldEvaluationResult> RecordFollowAsync(
        Guid workspaceId,
        string platformId,
        string channelId,
        string platformUserId,
        string? username = null,
        DateTimeOffset? occurredAtUtc = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Records an inbound chat message from a user and evaluates whether the new-account chat burst threshold has been reached.
    /// </summary>
    /// <param name="message">The inbound chat message.</param>
    /// <param name="accountAgeDays">Optional explicit account age in days; falls back to <see cref="IChatUser.AccountCreatedAtUtc"/> when omitted.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="BurstShieldEvaluationResult"/> summarizing the window state and any triggered protections.</returns>
    ValueTask<BurstShieldEvaluationResult> RecordChatMessageAsync(
        IChatMessage message,
        int? accountAgeDays = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Checks whether the workspace burst shield has remained quiet past <c>BurstShieldQuietRecoverySeconds</c> and automatically recovers if so.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="platformId">Optional platform identifier for disengaging shield mode.</param>
    /// <param name="channelId">Optional channel identifier for disengaging shield mode.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns><see langword="true"/> if an active burst shield was recovered and cleared; otherwise, <see langword="false"/>.</returns>
    ValueTask<bool> EvaluateRecoveryAsync(
        Guid workspaceId,
        string? platformId = null,
        string? channelId = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Manually clears an active burst shield, releasing only the follow-scoped <see cref="QueuePauseReason.BurstShield"/> hold and disengaging auto-activated protections.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="platformId">Optional platform identifier for disengaging shield mode.</param>
    /// <param name="channelId">Optional channel identifier for disengaging shield mode.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns><see langword="true"/> if an active burst shield was cleared; otherwise, <see langword="false"/>.</returns>
    ValueTask<bool> ClearBurstShieldAsync(
        Guid workspaceId,
        string? platformId = null,
        string? channelId = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Returns a snapshot of the current burst-shield status for <paramref name="workspaceId"/>.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <returns>The current <see cref="BurstShieldStatus"/>.</returns>
    BurstShieldStatus GetStatus(Guid workspaceId);
}
