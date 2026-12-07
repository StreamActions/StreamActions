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
/// Coordinates loyalty point balances, tiered subscription multipliers, watch-time ticks,
/// subscription/gift-sub bonuses, atomic transfers, and inactivity decay.
/// </summary>
public interface ILoyaltyPointsService
{
    /// <summary>
    /// Retrieves a viewer's current loyalty points balance within a workspace.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="platformId">The platform identifier.</param>
    /// <param name="platformUserId">The immutable platform-specific user identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The viewer's current points balance, or <c>0</c> if no profile exists.</returns>
    ValueTask<long> GetBalanceAsync(
        Guid workspaceId,
        string platformId,
        string platformUserId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Awards a non-negative number of loyalty points to a viewer.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="platformId">The platform identifier.</param>
    /// <param name="platformUserId">The immutable platform-specific user identifier.</param>
    /// <param name="amount">The non-negative number of points to add.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The updated <see cref="ViewerLoyaltyProfile"/>.</returns>
    ValueTask<ViewerLoyaltyProfile> AddPointsAsync(
        Guid workspaceId,
        string platformId,
        string platformUserId,
        long amount,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Deducts a non-negative number of loyalty points from a viewer, clamping the resulting balance at <c>0</c>.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="platformId">The platform identifier.</param>
    /// <param name="platformUserId">The immutable platform-specific user identifier.</param>
    /// <param name="amount">The non-negative number of points to deduct.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The updated <see cref="ViewerLoyaltyProfile"/>.</returns>
    ValueTask<ViewerLoyaltyProfile> TakePointsAsync(
        Guid workspaceId,
        string platformId,
        string platformUserId,
        long amount,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Sets a viewer's loyalty points balance to an explicit non-negative value.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="platformId">The platform identifier.</param>
    /// <param name="platformUserId">The immutable platform-specific user identifier.</param>
    /// <param name="points">The non-negative target points balance.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The updated <see cref="ViewerLoyaltyProfile"/>.</returns>
    ValueTask<ViewerLoyaltyProfile> SetPointsAsync(
        Guid workspaceId,
        string platformId,
        string platformUserId,
        long points,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Awards <paramref name="amount"/> loyalty points to all viewers active within <paramref name="activeWindow"/>.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="amount">The non-negative number of points to award each active viewer.</param>
    /// <param name="activeWindow">Optional activity lookback window; defaults to 15 minutes.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The number of active viewers awarded points.</returns>
    ValueTask<int> GiveAllActiveAsync(
        Guid workspaceId,
        long amount,
        TimeSpan? activeWindow = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Atomically transfers loyalty points between two viewers on the same platform within a workspace.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="platformId">The platform identifier.</param>
    /// <param name="fromPlatformUserId">The sender's platform user identifier.</param>
    /// <param name="toPlatformUserId">The recipient's platform user identifier.</param>
    /// <param name="amount">The number of points to transfer.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="PointTransferResult"/> describing the outcome.</returns>
    ValueTask<PointTransferResult> TransferPointsAsync(
        Guid workspaceId,
        string platformId,
        string fromPlatformUserId,
        string toPlatformUserId,
        long amount,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Atomically transfers loyalty points between two viewers on the same platform within a workspace,
    /// enforcing portal-transfer policies, configured amount bounds, linked-identity self-transfer checks, and cooldowns.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="platformId">The platform identifier.</param>
    /// <param name="fromPlatformUserId">The sender's platform user identifier.</param>
    /// <param name="toPlatformUserId">The recipient's platform user identifier.</param>
    /// <param name="amount">The number of points to transfer.</param>
    /// <param name="isPortalTransfer">Whether the transfer originated from the public viewer portal.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="PointTransferResult"/> describing the outcome.</returns>
    ValueTask<PointTransferResult> TransferPointsAsync(
        Guid workspaceId,
        string platformId,
        string fromPlatformUserId,
        string toPlatformUserId,
        long amount,
        bool isPortalTransfer,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Atomically transfers loyalty points between two viewers across platforms within a workspace,
    /// resolving canonical profiles across linked identities and enforcing transfer policies and cooldowns.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="fromPlatformId">The sender's platform identifier.</param>
    /// <param name="fromPlatformUserId">The sender's platform user identifier.</param>
    /// <param name="toPlatformId">The recipient's platform identifier.</param>
    /// <param name="toPlatformUserId">The recipient's platform user identifier.</param>
    /// <param name="amount">The number of points to transfer.</param>
    /// <param name="isPortalTransfer">Whether the transfer originated from the public viewer portal.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="PointTransferResult"/> describing the outcome.</returns>
    ValueTask<PointTransferResult> TransferPointsAsync(
        Guid workspaceId,
        string fromPlatformId,
        string fromPlatformUserId,
        string toPlatformId,
        string toPlatformUserId,
        long amount,
        bool isPortalTransfer = false,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Retrieves the top viewer loyalty profiles in a workspace ordered by points descending.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="count">The maximum number of profiles to return.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A read-only list of top <see cref="ViewerLoyaltyProfile"/> entries.</returns>
    ValueTask<IReadOnlyList<ViewerLoyaltyProfile>> GetLeaderboardAsync(
        Guid workspaceId,
        int count = 10,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Calculates the non-negative points payout multiplier for <paramref name="tier"/> from <paramref name="settings"/>.
    /// </summary>
    /// <param name="tier">The viewer's subscription tier.</param>
    /// <param name="settings">The workspace loyalty settings.</param>
    /// <returns>The multiplier floored at <c>0</c>.</returns>
    decimal CalculateTierMultiplier(SubscriptionTier tier, WorkspaceLoyaltySettings settings);

    /// <summary>
    /// Parses a raw platform subscription tier token (such as <c>"1000"</c>, <c>"1"</c>, or <c>"tier1"</c>) into <see cref="SubscriptionTier"/>.
    /// </summary>
    /// <param name="rawTier">The raw tier string.</param>
    /// <returns>The parsed <see cref="SubscriptionTier"/>, or <see cref="SubscriptionTier.None"/> when unrecognized.</returns>
    SubscriptionTier ParseSubscriptionTier(string? rawTier);

    /// <summary>
    /// Records watch-time telemetry for <paramref name="viewers"/> and awards tiered loyalty points when loyalty is enabled.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="viewers">The active viewers observed during the tick.</param>
    /// <param name="isStreamOnline">Whether the stream is currently online.</param>
    /// <param name="elapsedSeconds">The elapsed watch-time duration in seconds.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="WatchTimeTickResult"/> summarizing processed viewers and awarded points.</returns>
    ValueTask<WatchTimeTickResult> AwardWatchTimeTickAsync(
        Guid workspaceId,
        IReadOnlyList<ActiveViewerWatchInfo> viewers,
        bool isStreamOnline,
        long elapsedSeconds,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Awards tiered loyalty bonus points for a new subscription or resubscription event.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="platformId">The platform identifier.</param>
    /// <param name="platformUserId">The subscriber's platform user identifier.</param>
    /// <param name="tier">The subscription tier.</param>
    /// <param name="isResub"><see langword="true"/> for a resubscription; <see langword="false"/> for an initial subscription.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="PointsAwardResult"/> describing the award.</returns>
    ValueTask<PointsAwardResult> AwardSubscriptionBonusAsync(
        Guid workspaceId,
        string platformId,
        string platformUserId,
        SubscriptionTier tier,
        bool isResub,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Awards tiered loyalty bonus points to a gift subscription giver and optionally to distinct gift recipients.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="platformId">The platform identifier.</param>
    /// <param name="giverPlatformUserId">The gift giver's platform user identifier.</param>
    /// <param name="giftCount">The number of subscriptions gifted.</param>
    /// <param name="tier">The gifted subscription tier.</param>
    /// <param name="recipientPlatformUserIds">Optional list of recipient platform user identifiers.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="PointsAwardResult"/> summarizing giver and recipient awards.</returns>
    ValueTask<PointsAwardResult> AwardGiftSubBonusAsync(
        Guid workspaceId,
        string platformId,
        string giverPlatformUserId,
        int giftCount,
        SubscriptionTier tier,
        IReadOnlyList<string>? recipientPlatformUserIds = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Applies configured inactivity points decay for a single workspace.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>An <see cref="InactivityDecayResult"/> summarizing affected profiles and decayed points.</returns>
    ValueTask<InactivityDecayResult> ApplyInactivityDecayAsync(
        Guid workspaceId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Applies configured inactivity points decay across all loyalty-enabled workspaces.
    /// </summary>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>An <see cref="InactivityDecayResult"/> aggregating affected profiles and decayed points across workspaces.</returns>
    ValueTask<InactivityDecayResult> ApplyInactivityDecayAllWorkspacesAsync(
        CancellationToken cancellationToken = default);
}
