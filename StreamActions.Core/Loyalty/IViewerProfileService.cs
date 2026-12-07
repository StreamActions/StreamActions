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

using StreamActions.Core.Workspaces;

namespace StreamActions.Core.Loyalty;

/// <summary>
/// Manages write-behind viewer identity and telemetry coalescing, XP leveling, rank promotion,
/// permanent follow tracking, profile merging, and GDPR erasure.
/// </summary>
public interface IViewerProfileService
{
    /// <summary>
    /// Observes a viewer's current login and display name without touching telemetry deltas,
    /// marking identity dirty only when normalized identity values differ from cached or persisted values.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="platformId">The platform identifier.</param>
    /// <param name="platformUserId">The immutable platform-specific user identifier.</param>
    /// <param name="login">The viewer's current login handle.</param>
    /// <param name="displayName">The viewer's current display name.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous observation.</returns>
    ValueTask ObserveIdentityAsync(
        Guid workspaceId,
        string platformId,
        string platformUserId,
        string login,
        string displayName,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Observes an inbound chat message from a viewer, updating identity if changed, recording activity,
    /// awarding chat XP subject to cooldown, and publishing <see cref="ViewerLevelUpEvent"/> plus milestone permission group grants on level-up.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="platformId">The platform identifier.</param>
    /// <param name="platformUserId">The immutable platform-specific user identifier.</param>
    /// <param name="login">The viewer's current login handle.</param>
    /// <param name="displayName">The viewer's current display name.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous observation.</returns>
    ValueTask ObserveChatMessageAsync(
        Guid workspaceId,
        string platformId,
        string platformUserId,
        string login,
        string displayName,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Coalesces watch-time accrual for an active viewer into the write-behind telemetry cache.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="platformId">The platform identifier.</param>
    /// <param name="platformUserId">The immutable platform-specific user identifier.</param>
    /// <param name="watchTimeSecondsDelta">The non-negative watch time seconds accrued.</param>
    /// <param name="login">Optional current login handle.</param>
    /// <param name="displayName">Optional current display name.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous operation.</returns>
    ValueTask RecordWatchTimeAsync(
        Guid workspaceId,
        string platformId,
        string platformUserId,
        long watchTimeSecondsDelta,
        string? login = null,
        string? displayName = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Records a channel follow event while permanently preserving <c>HasEverFollowed</c> and <c>FirstFollowedAtUtc</c>.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="platformId">The platform identifier.</param>
    /// <param name="platformUserId">The immutable platform-specific user identifier.</param>
    /// <param name="login">Optional current login handle.</param>
    /// <param name="displayName">Optional current display name.</param>
    /// <param name="followedAtUtc">The UTC timestamp when the follow occurred.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="FollowRecordResult"/> describing the follow outcome.</returns>
    ValueTask<FollowRecordResult> RecordFollowAsync(
        Guid workspaceId,
        string platformId,
        string platformUserId,
        string? login,
        string? displayName,
        DateTimeOffset followedAtUtc,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Checks whether a viewer has ever followed the channel in the workspace.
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
    /// Retrieves the effective <see cref="ViewerLoyaltyProfile"/> combining persisted state with any un-flushed write-behind cache deltas.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="platformId">The platform identifier.</param>
    /// <param name="platformUserId">The immutable platform-specific user identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The effective <see cref="ViewerLoyaltyProfile"/>, or <see langword="null"/> if no persisted or cached profile exists.</returns>
    ValueTask<ViewerLoyaltyProfile?> GetEffectiveProfileAsync(
        Guid workspaceId,
        string platformId,
        string platformUserId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Calculates the XP level achieved for <paramref name="totalChatXp"/> under the curve <c>BaseXp * Math.Pow(level, GrowthFactor)</c>.
    /// </summary>
    /// <param name="totalChatXp">The total accumulated chat XP.</param>
    /// <param name="baseRequirement">The base XP requirement.</param>
    /// <param name="growthFactor">The exponential growth factor.</param>
    /// <returns>The non-negative integer level.</returns>
    int CalculateLevel(long totalChatXp, double baseRequirement = 100.0, double growthFactor = 1.5);

    /// <summary>
    /// Calculates the cumulative chat XP threshold required to reach <paramref name="level"/> under <c>BaseXp * Math.Pow(level, GrowthFactor)</c>.
    /// </summary>
    /// <param name="level">The target level.</param>
    /// <param name="baseRequirement">The base XP requirement.</param>
    /// <param name="growthFactor">The exponential growth factor.</param>
    /// <returns>The required cumulative chat XP.</returns>
    long GetRequiredXpForLevel(int level, double baseRequirement = 100.0, double growthFactor = 1.5);

    /// <summary>
    /// Resolves the highest configured rank title whose minimum level threshold is at or below <paramref name="level"/>.
    /// </summary>
    /// <param name="level">The viewer's current XP level.</param>
    /// <param name="rankTiersJson">The serialized JSON array of <see cref="LoyaltyRankTier"/> entries.</param>
    /// <returns>The matching rank title, or <see langword="null"/> if none match.</returns>
    string? GetRankTitleForLevel(int level, string? rankTiersJson);

    /// <summary>
    /// Flushes all dirty identity and telemetry cache entries in separate store batches,
    /// skipping the identity flush call completely when zero identity-dirty entries exist.
    /// </summary>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ViewerProfileFlushSummary"/> describing the flushed counts.</returns>
    ValueTask<ViewerProfileFlushSummary> FlushDirtyEntriesAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Flushes source and target cache entries, merges profiles transactionally, evicts cached state, records an audit log entry, and publishes <see cref="PermissionsInvalidatedEvent"/>.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="sourcePlatformId">The source platform identifier.</param>
    /// <param name="sourcePlatformUserId">The source platform user identifier.</param>
    /// <param name="targetPlatformId">The target platform identifier.</param>
    /// <param name="targetPlatformUserId">The target platform user identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ViewerProfileMergeResult"/> summarizing the merge.</returns>
    ValueTask<ViewerProfileMergeResult> MergeViewerProfilesAsync(
        Guid workspaceId,
        string sourcePlatformId,
        string sourcePlatformUserId,
        string targetPlatformId,
        string targetPlatformUserId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Flushes source and target cache entries, merges profiles transactionally, evicts cached state, records an audit log entry with explicit actor metadata, and publishes <see cref="PermissionsInvalidatedEvent"/>.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="sourcePlatformId">The source platform identifier.</param>
    /// <param name="sourcePlatformUserId">The source platform user identifier.</param>
    /// <param name="targetPlatformId">The target platform identifier.</param>
    /// <param name="targetPlatformUserId">The target platform user identifier.</param>
    /// <param name="auditSource">The origin source of the merge action.</param>
    /// <param name="actorUserId">Optional panel user identifier of the actor.</param>
    /// <param name="actorDisplayName">Optional display name of the actor.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ViewerProfileMergeResult"/> summarizing the merge.</returns>
    ValueTask<ViewerProfileMergeResult> MergeViewerProfilesAsync(
        Guid workspaceId,
        string sourcePlatformId,
        string sourcePlatformUserId,
        string targetPlatformId,
        string targetPlatformUserId,
        AuditSource auditSource,
        Guid? actorUserId = null,
        string? actorDisplayName = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Flushes dirty write-behind cache entries matching the specified canonical profile or platform identity.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="profileId">Optional canonical viewer profile identifier to flush.</param>
    /// <param name="platformId">Optional platform identifier to flush.</param>
    /// <param name="platformUserId">Optional platform-specific user identifier to flush.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous flush operation.</returns>
    ValueTask FlushViewerCacheAsync(
        Guid workspaceId,
        Guid? profileId = null,
        string? platformId = null,
        string? platformUserId = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Evicts write-behind cache entries matching the specified canonical profile or platform identity.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="profileId">Optional canonical viewer profile identifier to evict.</param>
    /// <param name="platformId">Optional platform identifier to evict.</param>
    /// <param name="platformUserId">Optional platform-specific user identifier to evict.</param>
    void EvictViewerCache(
        Guid workspaceId,
        Guid? profileId = null,
        string? platformId = null,
        string? platformUserId = null);

    /// <summary>
    /// Evicts cached viewer state, permanently erases all workspace-scoped viewer records transactionally, and publishes <see cref="PermissionsInvalidatedEvent"/>.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="platformId">The platform identifier.</param>
    /// <param name="platformUserId">The immutable platform-specific user identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ViewerDataErasureResult"/> summarizing per-table deletions.</returns>
    ValueTask<ViewerDataErasureResult> DeleteViewerDataAsync(
        Guid workspaceId,
        string platformId,
        string platformUserId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Returns cached viewers within <paramref name="workspaceId"/> whose last observed activity falls within <paramref name="activeWindow"/>.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="activeWindow">The lookback window from current UTC time.</param>
    /// <returns>A read-only list of active <see cref="ViewerLoyaltyProfile"/> snapshots.</returns>
    IReadOnlyList<ViewerLoyaltyProfile> GetActiveViewers(Guid workspaceId, TimeSpan activeWindow);
}
