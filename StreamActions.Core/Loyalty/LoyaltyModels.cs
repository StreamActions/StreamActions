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
/// Represents a configured XP level rank tier and optional milestone permission group grant.
/// </summary>
/// <param name="MinLevel">The minimum XP level required to hold this rank tier.</param>
/// <param name="Title">The display rank title.</param>
/// <param name="GrantedGroupId">The optional custom workspace permission group identifier automatically granted when reaching this tier.</param>
public sealed record LoyaltyRankTier(
    int MinLevel,
    string Title,
    Guid? GrantedGroupId = null);

/// <summary>
/// Represents a coalesced viewer identity update queued for write-behind persistence.
/// </summary>
/// <param name="WorkspaceId">The workspace identifier.</param>
/// <param name="PlatformId">The normalized platform identifier.</param>
/// <param name="PlatformUserId">The normalized platform-specific user identifier.</param>
/// <param name="LastKnownLogin">The viewer's latest login handle.</param>
/// <param name="LastKnownDisplayName">The viewer's latest display name.</param>
/// <param name="ObservedAtUtc">The UTC timestamp when the identity change was observed.</param>
public sealed record ViewerIdentityFlushItem(
    Guid WorkspaceId,
    string PlatformId,
    string PlatformUserId,
    string LastKnownLogin,
    string LastKnownDisplayName,
    DateTimeOffset ObservedAtUtc);

/// <summary>
/// Represents coalesced viewer watch-time, chat XP, and activity telemetry deltas queued for write-behind persistence.
/// </summary>
/// <param name="WorkspaceId">The workspace identifier.</param>
/// <param name="PlatformId">The normalized platform identifier.</param>
/// <param name="PlatformUserId">The normalized platform-specific user identifier.</param>
/// <param name="WatchTimeSecondsDelta">The accumulated watch-time delta in seconds.</param>
/// <param name="ChatXpDelta">The accumulated chat XP delta.</param>
/// <param name="LastActivityAtUtc">The latest observed watch or chat activity timestamp, if any.</param>
public sealed record ViewerTelemetryFlushItem(
    Guid WorkspaceId,
    string PlatformId,
    string PlatformUserId,
    long WatchTimeSecondsDelta,
    long ChatXpDelta,
    DateTimeOffset? LastActivityAtUtc);

/// <summary>
/// Represents the outcome of recording a channel follow event for a viewer.
/// </summary>
/// <param name="IsFirstEverFollow"><see langword="true"/> if this is the viewer's first recorded follow in the workspace; otherwise, <see langword="false"/>.</param>
/// <param name="FirstFollowedAtUtc">The preserved UTC timestamp of the viewer's first recorded follow.</param>
/// <param name="Profile">The updated <see cref="ViewerLoyaltyProfile"/> snapshot.</param>
public sealed record FollowRecordResult(
    bool IsFirstEverFollow,
    DateTimeOffset FirstFollowedAtUtc,
    ViewerLoyaltyProfile Profile);

/// <summary>
/// Represents the outcome of an atomic loyalty points transfer between two viewers.
/// </summary>
/// <param name="Succeeded">Whether the transfer succeeded.</param>
/// <param name="FailureReason">The human-readable failure reason when <paramref name="Succeeded"/> is <see langword="false"/>.</param>
/// <param name="FromProfile">The updated sender profile when <paramref name="Succeeded"/> is <see langword="true"/>.</param>
/// <param name="ToProfile">The updated recipient profile when <paramref name="Succeeded"/> is <see langword="true"/>.</param>
public sealed record PointTransferResult(
    bool Succeeded,
    string? FailureReason = null,
    ViewerLoyaltyProfile? FromProfile = null,
    ViewerLoyaltyProfile? ToProfile = null);

/// <summary>
/// Represents the summary of an inactivity points decay sweep.
/// </summary>
/// <param name="AffectedProfilesCount">The number of inactive viewer profiles whose points balance decreased.</param>
/// <param name="TotalPointsDecayed">The total number of points deducted across affected profiles.</param>
public sealed record InactivityDecayResult(
    int AffectedProfilesCount,
    long TotalPointsDecayed);

/// <summary>
/// Represents the outcome of merging a source viewer profile into a target viewer profile.
/// </summary>
/// <param name="SourceExisted">Whether the source viewer profile existed prior to the merge.</param>
/// <param name="MergedProfile">The resulting target <see cref="ViewerLoyaltyProfile"/>, if available.</param>
/// <param name="TransferredGroupCount">The number of custom workspace permission group memberships transferred to the target viewer.</param>
public sealed record ViewerProfileMergeResult(
    bool SourceExisted,
    ViewerLoyaltyProfile? MergedProfile,
    int TransferredGroupCount);

/// <summary>
/// Represents the per-table deletion counts produced by a GDPR viewer data erasure operation.
/// </summary>
/// <param name="ProfilesDeleted">The number of deleted viewer profile rows.</param>
/// <param name="ModerationRecordsDeleted">The number of deleted moderation strike record rows.</param>
/// <param name="ModerationPermitsDeleted">The number of deleted temporary moderation permit rows.</param>
/// <param name="GroupMembershipsDeleted">The number of deleted workspace-scoped permission group membership rows.</param>
/// <param name="PermissionOverridesDeleted">The number of deleted per-user permission override rows.</param>
/// <param name="PlatformRoleRostersDeleted">The number of deleted platform role roster rows.</param>
/// <param name="RedemptionsDeleted">The number of deleted loyalty store redemption rows.</param>
/// <param name="AuditLogsDeleted">The number of deleted viewer-scoped chat command audit log rows.</param>
public sealed record ViewerDataErasureResult(
    int ProfilesDeleted,
    int ModerationRecordsDeleted,
    int ModerationPermitsDeleted,
    int GroupMembershipsDeleted,
    int PermissionOverridesDeleted,
    int PlatformRoleRostersDeleted,
    int RedemptionsDeleted,
    int AuditLogsDeleted)
{
    /// <summary>
    /// Gets the total number of records deleted across all tables.
    /// </summary>
    public int TotalRecordsDeleted =>
        this.ProfilesDeleted
        + this.ModerationRecordsDeleted
        + this.ModerationPermitsDeleted
        + this.GroupMembershipsDeleted
        + this.PermissionOverridesDeleted
        + this.PlatformRoleRostersDeleted
        + this.RedemptionsDeleted
        + this.AuditLogsDeleted;
}

/// <summary>
/// Summarizes the number of dirty identity and telemetry items flushed during a write-behind pass.
/// </summary>
/// <param name="IdentityUpdatesFlushed">The number of viewer identity updates persisted.</param>
/// <param name="TelemetryDeltasFlushed">The number of viewer telemetry delta entries persisted.</param>
public sealed record ViewerProfileFlushSummary(
    int IdentityUpdatesFlushed,
    int TelemetryDeltasFlushed);

/// <summary>
/// Represents an active viewer included in a periodic watch-time and loyalty payout tick.
/// </summary>
/// <param name="PlatformId">The platform identifier.</param>
/// <param name="PlatformUserId">The immutable platform-specific user identifier.</param>
/// <param name="SubscriptionTier">The viewer's current subscription tier.</param>
/// <param name="Login">Optional current login handle.</param>
/// <param name="DisplayName">Optional current display name.</param>
public sealed record ActiveViewerWatchInfo(
    string PlatformId,
    string PlatformUserId,
    SubscriptionTier SubscriptionTier = SubscriptionTier.None,
    string? Login = null,
    string? DisplayName = null);

/// <summary>
/// Summarizes the outcome of awarding a watch-time tick across active viewers in a workspace.
/// </summary>
/// <param name="ViewersProcessed">The number of active viewers processed.</param>
/// <param name="TotalPointsAwarded">The total loyalty points awarded across all viewers.</param>
/// <param name="BasePayoutPoints">The base points payout applied prior to tier multipliers.</param>
/// <param name="WasLoyaltyEnabled">Whether loyalty point payouts were enabled for the workspace.</param>
public sealed record WatchTimeTickResult(
    int ViewersProcessed,
    long TotalPointsAwarded,
    long BasePayoutPoints,
    bool WasLoyaltyEnabled);

/// <summary>
/// Summarizes the outcome of a subscription or gift-subscription loyalty points award.
/// </summary>
/// <param name="Awarded">Whether any loyalty points were awarded.</param>
/// <param name="PointsAwarded">The loyalty points awarded to the primary actor (subscriber or gifter).</param>
/// <param name="Profile">The updated <see cref="ViewerLoyaltyProfile"/> for the primary actor, if modified.</param>
/// <param name="RecipientCount">The number of distinct gift recipients awarded bonus points.</param>
/// <param name="RecipientBonusPointsAwarded">The total bonus points awarded across gift recipients.</param>
public sealed record PointsAwardResult(
    bool Awarded,
    long PointsAwarded,
    ViewerLoyaltyProfile? Profile = null,
    int RecipientCount = 0,
    long RecipientBonusPointsAwarded = 0);

/// <summary>
/// Represents a request to redeem a loyalty store item on behalf of a viewer.
/// </summary>
/// <param name="WorkspaceId">The target workspace identifier.</param>
/// <param name="PlatformId">The originating platform identifier.</param>
/// <param name="PlatformUserId">The immutable platform-specific user identifier of the redeeming viewer.</param>
/// <param name="RedeemerLogin">The redeeming viewer's login handle.</param>
/// <param name="RedeemerDisplayName">The redeeming viewer's display name.</param>
/// <param name="ItemSlug">The slug of the store item to redeem.</param>
/// <param name="UserInput">Optional viewer-supplied message or prompt input.</param>
/// <param name="ChannelId">Optional originating channel identifier.</param>
/// <param name="ChannelName">Optional originating channel name.</param>
/// <param name="ActorDesignations">Optional platform designations held by the redeeming viewer.</param>
public sealed record LoyaltyRedemptionRequest(
    Guid WorkspaceId,
    string PlatformId,
    string PlatformUserId,
    string RedeemerLogin,
    string RedeemerDisplayName,
    string ItemSlug,
    string? UserInput = null,
    string? ChannelId = null,
    string? ChannelName = null,
    PlatformUserDesignations ActorDesignations = PlatformUserDesignations.None);

/// <summary>
/// Represents the outcome of processing a loyalty store redemption request.
/// </summary>
/// <param name="Succeeded">Whether the redemption succeeded (either fulfilled or held for moderation).</param>
/// <param name="Outcome">The detailed <see cref="LoyaltyRedemptionOutcome"/>.</param>
/// <param name="Item">The resolved store item, if found.</param>
/// <param name="Redemption">The persisted redemption record, if created.</param>
/// <param name="PointsSpent">The point cost associated with the item.</param>
/// <param name="RemainingBalance">The viewer's remaining loyalty points balance after processing, if known.</param>
/// <param name="PointsRefunded">Whether spent points were automatically refunded due to cancellation or failure.</param>
/// <param name="RetryAfter">Remaining cooldown duration when rejected due to an active cooldown.</param>
/// <param name="RenderedReply">Optional rendered chat reply text produced by a template routine.</param>
/// <param name="FailureReason">Optional human-readable explanation when rejected, held, or failed.</param>
public sealed record LoyaltyRedemptionResult(
    bool Succeeded,
    LoyaltyRedemptionOutcome Outcome,
    WorkspaceLoyaltyStoreItem? Item = null,
    WorkspaceLoyaltyRedemption? Redemption = null,
    long PointsSpent = 0,
    long? RemainingBalance = null,
    bool PointsRefunded = false,
    TimeSpan? RetryAfter = null,
    string? RenderedReply = null,
    string? FailureReason = null);

/// <summary>
/// Represents the outcome of manually refunding a loyalty store redemption.
/// </summary>
/// <param name="Succeeded">Whether the redemption transitioned to <see cref="LoyaltyRedemptionStatus.Refunded"/> and points were credited.</param>
/// <param name="AlreadyRefunded">Whether the redemption was already in a refunded or cancelled state.</param>
/// <param name="NotFound">Whether no matching redemption existed in the workspace.</param>
/// <param name="PointsRefunded">The number of points refunded to the viewer.</param>
/// <param name="Redemption">The resulting <see cref="WorkspaceLoyaltyRedemption"/> record, if found.</param>
/// <param name="FailureReason">Optional human-readable failure reason when <paramref name="Succeeded"/> is <see langword="false"/>.</param>
public sealed record LoyaltyRefundResult(
    bool Succeeded,
    bool AlreadyRefunded = false,
    bool NotFound = false,
    long PointsRefunded = 0,
    WorkspaceLoyaltyRedemption? Redemption = null,
    string? FailureReason = null);

/// <summary>
/// Represents the outcome of connecting an alternate platform identity to a canonical <see cref="WorkspaceViewerProfile"/>.
/// </summary>
/// <param name="Succeeded">Whether the identity was connected successfully.</param>
/// <param name="FailureReason">Optional human-readable explanation when <paramref name="Succeeded"/> is <see langword="false"/>.</param>
/// <param name="CanonicalProfileId">The canonical <see cref="WorkspaceViewerProfile"/> identifier.</param>
/// <param name="Identity">The resulting <see cref="WorkspaceViewerIdentity"/> snapshot when <paramref name="Succeeded"/> is <see langword="true"/>.</param>
/// <param name="RemovedOrphanedProfile">Whether an unlinked standalone profile was removed during re-parenting.</param>
public sealed record ViewerIdentityLinkResult(
    bool Succeeded,
    string? FailureReason = null,
    Guid? CanonicalProfileId = null,
    WorkspaceViewerIdentity? Identity = null,
    bool RemovedOrphanedProfile = false);

/// <summary>
/// Represents the outcome of disconnecting a linked platform identity from a canonical <see cref="WorkspaceViewerProfile"/>.
/// </summary>
/// <param name="Succeeded">Whether the identity was disconnected successfully.</param>
/// <param name="FailureReason">Optional human-readable explanation when <paramref name="Succeeded"/> is <see langword="false"/>.</param>
/// <param name="CanonicalProfileId">The original canonical <see cref="WorkspaceViewerProfile"/> identifier retaining all balances and history.</param>
/// <param name="FreshProfileId">The fresh zero-balance <see cref="WorkspaceViewerProfile"/> identifier created for the disconnected identity.</param>
/// <param name="Identity">The disconnected <see cref="WorkspaceViewerIdentity"/> snapshot moved onto the fresh profile.</param>
/// <param name="PromotedPrimaryIdentity">The remaining identity promoted to <c>IsPrimary = true</c> if the disconnected identity was previously primary.</param>
public sealed record ViewerIdentityUnlinkResult(
    bool Succeeded,
    string? FailureReason = null,
    Guid? CanonicalProfileId = null,
    Guid? FreshProfileId = null,
    WorkspaceViewerIdentity? Identity = null,
    WorkspaceViewerIdentity? PromotedPrimaryIdentity = null);


