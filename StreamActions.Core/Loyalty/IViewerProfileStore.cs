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

namespace StreamActions.Core.Loyalty;

/// <summary>
/// Extended persistence contract for viewer profile write-behind flushes, follow tracking, transfers, decay, merges, and GDPR erasure.
/// </summary>
public interface IViewerProfileStore : IViewerLoyaltyStore
{
    /// <summary>
    /// Persists coalesced viewer identity metadata updates (<c>LastKnownLogin</c>, <c>LastKnownDisplayName</c>, <c>UpdatedAtUtc</c>), inserting missing rows.
    /// </summary>
    /// <param name="items">The batch of identity updates to flush; returns immediately with zero database work when empty.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous flush operation.</returns>
    ValueTask FlushIdentityUpdatesAsync(
        IReadOnlyList<ViewerIdentityFlushItem> items,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Atomically applies coalesced watch-time, chat XP, and last-activity deltas, inserting missing rows.
    /// </summary>
    /// <param name="items">The batch of telemetry deltas to flush; returns immediately with zero database work when empty.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous flush operation.</returns>
    ValueTask FlushTelemetryDeltasAsync(
        IReadOnlyList<ViewerTelemetryFlushItem> items,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Records a channel follow event while permanently preserving <c>HasEverFollowed</c> and <c>FirstFollowedAtUtc</c> once set.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="platformId">The platform identifier.</param>
    /// <param name="platformUserId">The immutable platform-specific user identifier.</param>
    /// <param name="login">The optional current login handle.</param>
    /// <param name="displayName">The optional current display name.</param>
    /// <param name="followedAtUtc">The UTC timestamp when the follow occurred.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="FollowRecordResult"/> describing whether this was the viewer's first recorded follow.</returns>
    ValueTask<FollowRecordResult> RecordFollowAsync(
        Guid workspaceId,
        string platformId,
        string platformUserId,
        string? login,
        string? displayName,
        DateTimeOffset followedAtUtc,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Checks whether a viewer has ever followed the channel within the specified workspace.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="platformId">The platform identifier.</param>
    /// <param name="platformUserId">The immutable platform-specific user identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns><see langword="true"/> if the viewer has ever followed; otherwise, <see langword="false"/>.</returns>
    ValueTask<bool> HasEverFollowedAsync(
        Guid workspaceId,
        string platformId,
        string platformUserId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Sets a viewer's loyalty points balance to an explicit value, creating the profile if missing.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="platformId">The platform identifier.</param>
    /// <param name="platformUserId">The immutable platform-specific user identifier.</param>
    /// <param name="points">The target points balance.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The updated <see cref="ViewerLoyaltyProfile"/> snapshot.</returns>
    ValueTask<ViewerLoyaltyProfile> SetPointsAsync(
        Guid workspaceId,
        string platformId,
        string platformUserId,
        long points,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Atomically transfers loyalty points between two viewers within the same workspace and platform inside a single transaction.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="platformId">The platform identifier.</param>
    /// <param name="fromPlatformUserId">The sender's platform-specific user identifier.</param>
    /// <param name="toPlatformUserId">The recipient's platform-specific user identifier.</param>
    /// <param name="amount">The positive number of points to transfer.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="PointTransferResult"/> describing the outcome.</returns>
    ValueTask<PointTransferResult> TryTransferPointsAsync(
        Guid workspaceId,
        string platformId,
        string fromPlatformUserId,
        string toPlatformUserId,
        long amount,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Applies inactivity points decay to viewers whose last activity precedes <paramref name="inactiveBeforeUtc"/> without modifying <c>LastActivityAtUtc</c>.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="inactiveBeforeUtc">The UTC cutoff timestamp; viewers active at or after this timestamp are exempt.</param>
    /// <param name="mode">The decay calculation mode.</param>
    /// <param name="decayValue">The percentage (<c>0..100</c>) or flat points deduction value.</param>
    /// <param name="floorPoints">The minimum points floor preserved after decay.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>An <see cref="InactivityDecayResult"/> summarizing affected profiles and points decayed.</returns>
    ValueTask<InactivityDecayResult> ApplyInactivityDecayAsync(
        Guid workspaceId,
        DateTimeOffset inactiveBeforeUtc,
        LoyaltyDecayMode mode,
        decimal decayValue,
        long floorPoints,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Merges a source viewer profile into a target viewer profile inside a single transaction, summing balances, merging follow/activity timestamps, transferring custom permission group memberships, and deleting the source profile.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="sourcePlatformId">The source platform identifier.</param>
    /// <param name="sourcePlatformUserId">The source platform-specific user identifier.</param>
    /// <param name="targetPlatformId">The target platform identifier.</param>
    /// <param name="targetPlatformUserId">The target platform-specific user identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ViewerProfileMergeResult"/> summarizing the merge.</returns>
    ValueTask<ViewerProfileMergeResult> MergeProfilesAsync(
        Guid workspaceId,
        string sourcePlatformId,
        string sourcePlatformUserId,
        string targetPlatformId,
        string targetPlatformUserId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Permanently erases all workspace-scoped data associated with a viewer inside a single transaction.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="platformId">The platform identifier.</param>
    /// <param name="platformUserId">The immutable platform-specific user identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ViewerDataErasureResult"/> containing per-table deletion counts.</returns>
    ValueTask<ViewerDataErasureResult> DeleteViewerDataAsync(
        Guid workspaceId,
        string platformId,
        string platformUserId,
        CancellationToken cancellationToken = default);
}
