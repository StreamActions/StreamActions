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

using StreamActions.Core.Entities.Features;

namespace StreamActions.Core.Loyalty;

/// <summary>
/// Extended persistence contract for viewer profile write-behind flushes, identity linking, follow tracking, transfers, decay, merges, and GDPR erasure.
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
    /// Atomically transfers loyalty points between two canonical viewer profiles across platforms within a workspace inside a single transaction.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="fromPlatformId">The sender's platform identifier.</param>
    /// <param name="fromPlatformUserId">The sender's platform-specific user identifier.</param>
    /// <param name="toPlatformId">The recipient's platform identifier.</param>
    /// <param name="toPlatformUserId">The recipient's platform-specific user identifier.</param>
    /// <param name="amount">The positive number of points to transfer.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="PointTransferResult"/> describing the outcome.</returns>
    ValueTask<PointTransferResult> TryTransferPointsAsync(
        Guid workspaceId,
        string fromPlatformId,
        string fromPlatformUserId,
        string toPlatformId,
        string toPlatformUserId,
        long amount,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Resolves the canonical <see cref="WorkspaceViewerProfile"/> identifier for a platform identity, if persisted.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="platformId">The platform identifier.</param>
    /// <param name="platformUserId">The immutable platform-specific user identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The canonical profile identifier, or <see langword="null"/> if not found.</returns>
    ValueTask<Guid?> ResolveProfileIdAsync(
        Guid workspaceId,
        string platformId,
        string platformUserId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Retrieves all <see cref="WorkspaceViewerIdentity"/> records linked to the specified canonical <see cref="WorkspaceViewerProfile"/>.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="viewerProfileId">The canonical viewer profile identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A read-only list of linked <see cref="WorkspaceViewerIdentity"/> snapshots.</returns>
    ValueTask<IReadOnlyList<WorkspaceViewerIdentity>> GetIdentitiesAsync(
        Guid workspaceId,
        Guid viewerProfileId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Retrieves a canonical <see cref="WorkspaceViewerProfile"/> with its linked <see cref="WorkspaceViewerIdentity"/> collection.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="viewerProfileId">The canonical viewer profile identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The detached <see cref="WorkspaceViewerProfile"/>, or <see langword="null"/> if not found.</returns>
    ValueTask<WorkspaceViewerProfile?> GetCanonicalProfileAsync(
        Guid workspaceId,
        Guid viewerProfileId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Transactionally connects a platform identity onto a canonical <see cref="WorkspaceViewerProfile"/>,
    /// re-parenting an unlinked standalone identity and removing its orphaned standalone profile without duplicating balances.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="targetProfileId">The canonical target viewer profile identifier.</param>
    /// <param name="platformId">The normalized platform identifier.</param>
    /// <param name="platformUserId">The normalized platform-specific user identifier.</param>
    /// <param name="login">Optional login handle.</param>
    /// <param name="displayName">Optional display name.</param>
    /// <param name="linkedAtUtc">The UTC timestamp when the link is recorded.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ViewerIdentityLinkResult"/> describing the outcome.</returns>
    ValueTask<ViewerIdentityLinkResult> ConnectIdentityAsync(
        Guid workspaceId,
        Guid targetProfileId,
        string platformId,
        string platformUserId,
        string? login,
        string? displayName,
        DateTimeOffset linkedAtUtc,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Transactionally disconnects a linked platform identity onto a fresh zero-balance canonical <see cref="WorkspaceViewerProfile"/>,
    /// retaining all balances and history on the original canonical profile and promoting a replacement primary identity when needed.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="viewerProfileId">The canonical viewer profile identifier.</param>
    /// <param name="platformId">The normalized platform identifier.</param>
    /// <param name="platformUserId">The normalized platform-specific user identifier.</param>
    /// <param name="unlinkedAtUtc">The UTC timestamp when the unlink is recorded.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ViewerIdentityUnlinkResult"/> describing the outcome.</returns>
    ValueTask<ViewerIdentityUnlinkResult> DisconnectIdentityAsync(
        Guid workspaceId,
        Guid viewerProfileId,
        string platformId,
        string platformUserId,
        DateTimeOffset unlinkedAtUtc,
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
