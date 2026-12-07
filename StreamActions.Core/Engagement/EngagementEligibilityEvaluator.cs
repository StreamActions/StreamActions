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

using Microsoft.Extensions.DependencyInjection;
using StreamActions.Core.Entities.Features;
using StreamActions.Core.Entities.Workspaces;
using StreamActions.Core.Loyalty;
using StreamActions.Core.Permissions;
using System.Diagnostics.CodeAnalysis;

namespace StreamActions.Core.Engagement;

/// <summary>
/// Default implementation of <see cref="IEngagementEligibilityEvaluator"/> enforcing simulcast <c>AllowedPlatformIds</c>,
/// canonical <see cref="WorkspaceViewerProfile.Points"/> checks, and role/tier/group evaluation via
/// <see cref="IPermissionStore"/>, <see cref="IViewerIdentityService"/>, <see cref="IViewerProfileService"/>, and <see cref="IViewerProfileStore"/>.
/// </summary>
/// <remarks>
/// <para>
/// Initializes a new instance of the <see cref="EngagementEligibilityEvaluator"/> class.
/// </para>
/// </remarks>
/// <param name="permissionStore">Optional permission store.</param>
/// <param name="viewerProfileService">Optional viewer profile service.</param>
/// <param name="viewerIdentityService">Optional viewer identity service.</param>
/// <param name="viewerProfileStore">Optional viewer profile store.</param>
[method: ActivatorUtilitiesConstructor]
public sealed class EngagementEligibilityEvaluator(
    IPermissionStore? permissionStore = null,
    IViewerProfileService? viewerProfileService = null,
    IViewerIdentityService? viewerIdentityService = null,
    IViewerProfileStore? viewerProfileStore = null) : IEngagementEligibilityEvaluator
{
    /// <summary>
    /// Optional permission store used for custom group memberships and persisted platform role rosters.
    /// </summary>
    private readonly IPermissionStore? _permissionStore = permissionStore;

    /// <summary>
    /// Optional write-behind viewer profile service used to read effective canonical loyalty balances.
    /// </summary>
    private readonly IViewerProfileService? _viewerProfileService = viewerProfileService;

    /// <summary>
    /// Optional viewer identity service used to resolve canonical profile identifiers and linked identities.
    /// </summary>
    private readonly IViewerIdentityService? _viewerIdentityService = viewerIdentityService;

    /// <summary>
    /// Optional viewer profile store used as fallback when resolving canonical profiles and linked identities.
    /// </summary>
    private readonly IViewerProfileStore? _viewerProfileStore = viewerProfileStore;

    /// <inheritdoc/>
    [SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase", Justification = "StreamActions normalizes platform and user identifiers to lowercase invariant.")]
    public async ValueTask<EngagementEligibilityResult> EvaluateAsync(
        EngagementEligibilityRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(request.Rules);

        EngagementEligibilityRules rules = request.Rules;
        string incomingPlatformId = string.IsNullOrWhiteSpace(request.PlatformId)
            ? string.Empty
            : request.PlatformId.Trim().ToLowerInvariant();
        string incomingUserId = string.IsNullOrWhiteSpace(request.PlatformUserId)
            ? string.Empty
            : request.PlatformUserId.Trim().ToLowerInvariant();

        HashSet<string> allowedPlatforms = BuildNormalizedSet(rules.AllowedPlatformIds);

        if (!request.IsNonChatChannel
            && allowedPlatforms.Count > 0
            && (string.IsNullOrEmpty(incomingPlatformId) || !allowedPlatforms.Contains(incomingPlatformId)))
        {
            return new EngagementEligibilityResult(
                IsEligible: false,
                FailureReason: "platform_not_allowed");
        }

        (Guid? canonicalProfileId, long currentPoints, List<WorkspaceViewerIdentity> linkedIdentities) =
            await this.ResolveCanonicalViewerAsync(
                request.WorkspaceId,
                incomingPlatformId,
                incomingUserId,
                request.ViewerProfileId,
                cancellationToken).ConfigureAwait(false);

        if (request.IsNonChatChannel && allowedPlatforms.Count > 0)
        {
            bool hasAllowedLinkedIdentity = linkedIdentities.Any(identity =>
                !string.IsNullOrWhiteSpace(identity.PlatformId)
                && allowedPlatforms.Contains(identity.PlatformId.Trim()));

            if (!hasAllowedLinkedIdentity)
            {
                return new EngagementEligibilityResult(
                    IsEligible: false,
                    FailureReason: "linked_platform_required",
                    CanonicalProfileId: canonicalProfileId,
                    CurrentPoints: currentPoints);
            }
        }

        if (!rules.AllowEveryone)
        {
            List<IdentityKey> identitiesToEvaluate = BuildEligibleIdentities(
                request.IsNonChatChannel,
                incomingPlatformId,
                incomingUserId,
                allowedPlatforms,
                linkedIdentities);

            bool isIncomingPlatformAllowedForRuntime = allowedPlatforms.Count == 0
                || (!string.IsNullOrEmpty(incomingPlatformId) && allowedPlatforms.Contains(incomingPlatformId));

            string? audienceFailure = await this.EvaluateAudienceRulesAsync(
                request,
                rules,
                identitiesToEvaluate,
                isIncomingPlatformAllowedForRuntime,
                cancellationToken).ConfigureAwait(false);

            if (audienceFailure is not null)
            {
                return new EngagementEligibilityResult(
                    IsEligible: false,
                    FailureReason: audienceFailure,
                    CanonicalProfileId: canonicalProfileId,
                    CurrentPoints: currentPoints);
            }
        }

        return rules.MinimumPointsBalance is > 0 && currentPoints < rules.MinimumPointsBalance.Value
            ? new EngagementEligibilityResult(
                IsEligible: false,
                FailureReason: "insufficient_points_balance",
                CanonicalProfileId: canonicalProfileId,
                CurrentPoints: currentPoints)
            : request.EntryCostPoints is > 0 && currentPoints < request.EntryCostPoints.Value
            ? new EngagementEligibilityResult(
                IsEligible: false,
                FailureReason: "insufficient_points",
                CanonicalProfileId: canonicalProfileId,
                CurrentPoints: currentPoints)
            : new EngagementEligibilityResult(
            IsEligible: true,
            FailureReason: null,
            CanonicalProfileId: canonicalProfileId,
            CurrentPoints: currentPoints);
    }

    /// <summary>
    /// Resolves the viewer's canonical profile identifier, loyalty points balance, and linked platform identities.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="incomingPlatformId">Normalized incoming platform identifier.</param>
    /// <param name="incomingUserId">Normalized incoming user identifier.</param>
    /// <param name="explicitViewerProfileId">Optional pre-resolved canonical profile identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The resolved canonical profile ID, points balance, and linked identities.</returns>
    private async ValueTask<(Guid? ProfileId, long Points, List<WorkspaceViewerIdentity> Identities)> ResolveCanonicalViewerAsync(
        Guid workspaceId,
        string incomingPlatformId,
        string incomingUserId,
        Guid? explicitViewerProfileId,
        CancellationToken cancellationToken)
    {
        Guid? canonicalProfileId = explicitViewerProfileId is Guid explicitId && explicitId != Guid.Empty
            ? explicitId
            : null;
        long points = 0;
        bool hasPoints = false;
        List<WorkspaceViewerIdentity> linkedIdentities = [];

        if (canonicalProfileId.HasValue)
        {
            if (this._viewerProfileStore is not null)
            {
                WorkspaceViewerProfile? canonical = await this._viewerProfileStore
                    .GetCanonicalProfileAsync(workspaceId, canonicalProfileId.Value, cancellationToken)
                    .ConfigureAwait(false);

                if (canonical is not null)
                {
                    points = canonical.Points;
                    hasPoints = true;
                    linkedIdentities.AddRange(canonical.Identities);
                }
            }

            if (linkedIdentities.Count == 0 && this._viewerIdentityService is not null)
            {
                IReadOnlyList<WorkspaceViewerIdentity> identities = await this._viewerIdentityService
                    .GetIdentitiesAsync(workspaceId, canonicalProfileId.Value, cancellationToken)
                    .ConfigureAwait(false);
                linkedIdentities.AddRange(identities);
            }

            if (!hasPoints && this._viewerProfileService is not null && linkedIdentities.Count > 0)
            {
                WorkspaceViewerIdentity first = linkedIdentities[0];
                ViewerLoyaltyProfile? effective = await this._viewerProfileService
                    .GetEffectiveProfileAsync(workspaceId, first.PlatformId, first.PlatformUserId, cancellationToken)
                    .ConfigureAwait(false);

                if (effective is not null)
                {
                    points = effective.Points;
                }
            }

            return (canonicalProfileId, points, linkedIdentities);
        }

        if (string.IsNullOrEmpty(incomingPlatformId) || string.IsNullOrEmpty(incomingUserId))
        {
            return (null, 0, linkedIdentities);
        }

        if (this._viewerProfileService is not null)
        {
            ViewerLoyaltyProfile? effective = await this._viewerProfileService
                .GetEffectiveProfileAsync(workspaceId, incomingPlatformId, incomingUserId, cancellationToken)
                .ConfigureAwait(false);

            if (effective is not null)
            {
                if (effective.Id != Guid.Empty)
                {
                    canonicalProfileId = effective.Id;
                }

                points = effective.Points;
                hasPoints = true;
            }
        }
        else if (this._viewerProfileStore is not null)
        {
            ViewerLoyaltyProfile? stored = await this._viewerProfileStore
                .GetProfileAsync(workspaceId, incomingPlatformId, incomingUserId, cancellationToken)
                .ConfigureAwait(false);

            if (stored is not null)
            {
                if (stored.Id != Guid.Empty)
                {
                    canonicalProfileId = stored.Id;
                }

                points = stored.Points;
                hasPoints = true;
            }
        }

        if (!canonicalProfileId.HasValue && this._viewerIdentityService is not null)
        {
            canonicalProfileId = await this._viewerIdentityService
                .ResolveProfileIdAsync(workspaceId, incomingPlatformId, incomingUserId, cancellationToken)
                .ConfigureAwait(false);
        }

        if (!canonicalProfileId.HasValue && this._viewerProfileStore is not null)
        {
            canonicalProfileId = await this._viewerProfileStore
                .ResolveProfileIdAsync(workspaceId, incomingPlatformId, incomingUserId, cancellationToken)
                .ConfigureAwait(false);
        }

        if (canonicalProfileId.HasValue)
        {
            if (this._viewerIdentityService is not null)
            {
                IReadOnlyList<WorkspaceViewerIdentity> identities = await this._viewerIdentityService
                    .GetIdentitiesAsync(workspaceId, canonicalProfileId.Value, cancellationToken)
                    .ConfigureAwait(false);
                linkedIdentities.AddRange(identities);
            }
            else if (this._viewerProfileStore is not null)
            {
                WorkspaceViewerProfile? canonical = await this._viewerProfileStore
                    .GetCanonicalProfileAsync(workspaceId, canonicalProfileId.Value, cancellationToken)
                    .ConfigureAwait(false);

                if (canonical is not null)
                {
                    if (!hasPoints)
                    {
                        points = canonical.Points;
                    }

                    linkedIdentities.AddRange(canonical.Identities);
                }
            }
        }

        return (canonicalProfileId, points, linkedIdentities);
    }

    /// <summary>
    /// Evaluates audience role, subscription tier, Discord role, and custom permission group rules
    /// when <see cref="EngagementEligibilityRules.AllowEveryone"/> is <see langword="false"/>.
    /// </summary>
    /// <param name="request">The evaluation request.</param>
    /// <param name="rules">The eligibility rules.</param>
    /// <param name="identitiesToEvaluate">The eligible platform identities to inspect.</param>
    /// <param name="isIncomingPlatformAllowedForRuntime">Whether runtime designations/tier from the incoming channel are eligible.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns><see langword="null"/> when eligible; otherwise, a normalized failure reason string.</returns>
    private async ValueTask<string?> EvaluateAudienceRulesAsync(
        EngagementEligibilityRequest request,
        EngagementEligibilityRules rules,
        List<IdentityKey> identitiesToEvaluate,
        bool isIncomingPlatformAllowedForRuntime,
        CancellationToken cancellationToken)
    {
        bool checkFollower = rules.RequireFollower;
        bool checkVip = rules.RequireVip;
        int minSubTier = rules.MinimumSubscriptionTier is > 0 ? rules.MinimumSubscriptionTier.Value : 0;
        bool checkSubTier = minSubTier > 0;
        HashSet<string> allowedDiscordRoles = BuildNormalizedSet(rules.AllowedDiscordRoleIds);
        bool checkDiscordRoles = allowedDiscordRoles.Count > 0;
        HashSet<Guid> allowedCustomGroups = rules.AllowedCustomGroupIds is { Count: > 0 }
            ? [.. rules.AllowedCustomGroupIds.Where(static g => g != Guid.Empty)]
            : [];
        bool checkCustomGroups = allowedCustomGroups.Count > 0;

        int activeGateCount = (checkFollower ? 1 : 0)
            + (checkVip ? 1 : 0)
            + (checkSubTier ? 1 : 0)
            + (checkDiscordRoles ? 1 : 0)
            + (checkCustomGroups ? 1 : 0);

        if (activeGateCount == 0)
        {
            return "eligibility_not_met";
        }

        PlatformUserDesignations effectiveDesignations = isIncomingPlatformAllowedForRuntime
            ? request.Designations
            : PlatformUserDesignations.None;
        int effectiveSubTier = isIncomingPlatformAllowedForRuntime
            ? Math.Clamp(request.SubscriptionTier ?? 0, 0, 3)
            : 0;

        if (effectiveDesignations.HasFlag(PlatformUserDesignations.Subscriber) && effectiveSubTier < 1)
        {
            effectiveSubTier = 1;
        }

        bool matchedCustomGroup = false;
        if (this._permissionStore is not null)
        {
            foreach (IdentityKey identity in identitiesToEvaluate)
            {
                if (checkFollower || checkVip || checkSubTier)
                {
                    WorkspacePlatformRoleRoster? roster = await this._permissionStore
                        .GetPlatformRoleRosterAsync(request.WorkspaceId, identity.PlatformId, identity.PlatformUserId, cancellationToken)
                        .ConfigureAwait(false);

                    if (roster is not null)
                    {
                        effectiveDesignations |= roster.Designations;
                        if (roster.Designations.HasFlag(PlatformUserDesignations.Subscriber) && effectiveSubTier < 1)
                        {
                            effectiveSubTier = 1;
                        }
                    }
                }

                if (checkCustomGroups && !matchedCustomGroup)
                {
                    IReadOnlyList<Guid> userGroupIds = await this._permissionStore
                        .GetUserGroupIdsAsync(request.WorkspaceId, identity.PlatformId, identity.PlatformUserId, cancellationToken)
                        .ConfigureAwait(false);

                    if (userGroupIds.Any(allowedCustomGroups.Contains))
                    {
                        matchedCustomGroup = true;
                    }
                }
            }
        }

        bool matchedDiscordRole = checkDiscordRoles
            && request.DiscordRoleIds is not null
            && request.DiscordRoleIds.Any(id => !string.IsNullOrWhiteSpace(id) && allowedDiscordRoles.Contains(id.Trim()));

        bool passed = (checkFollower && effectiveDesignations.HasFlag(PlatformUserDesignations.Follower))
            || (checkVip && effectiveDesignations.HasFlag(PlatformUserDesignations.Vip))
            || (checkSubTier && effectiveSubTier >= minSubTier)
            || matchedDiscordRole
            || (checkCustomGroups && matchedCustomGroup);

        if (passed)
        {
            return null;
        }

        if (activeGateCount == 1)
        {
            if (checkFollower)
            {
                return "follower_required";
            }

            if (checkVip)
            {
                return "vip_required";
            }

            if (checkSubTier)
            {
                return "subscription_tier_required";
            }

            if (checkDiscordRoles)
            {
                return "discord_role_required";
            }

            if (checkCustomGroups)
            {
                return "custom_group_required";
            }
        }

        return "eligibility_not_met";
    }

    /// <summary>
    /// Builds the deduplicated list of platform identities eligible for role, tier, and custom group checks.
    /// </summary>
    /// <param name="isNonChatChannel">Whether the participation request originated outside chat.</param>
    /// <param name="incomingPlatformId">Normalized incoming platform identifier.</param>
    /// <param name="incomingUserId">Normalized incoming user identifier.</param>
    /// <param name="allowedPlatforms">Allowed platform identifiers (empty if unrestricted).</param>
    /// <param name="linkedIdentities">All persisted linked identities on the canonical profile.</param>
    /// <returns>A deduplicated list of eligible <see cref="IdentityKey"/> entries.</returns>
    [SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase", Justification = "StreamActions normalizes platform and user identifiers to lowercase invariant.")]
    private static List<IdentityKey> BuildEligibleIdentities(
        bool isNonChatChannel,
        string incomingPlatformId,
        string incomingUserId,
        HashSet<string> allowedPlatforms,
        List<WorkspaceViewerIdentity> linkedIdentities)
    {
        List<IdentityKey> result = [];
        HashSet<IdentityKey> seen = [];

        foreach (WorkspaceViewerIdentity identity in linkedIdentities)
        {
            if (string.IsNullOrWhiteSpace(identity.PlatformId) || string.IsNullOrWhiteSpace(identity.PlatformUserId))
            {
                continue;
            }

            string normalizedPlatform = identity.PlatformId.Trim().ToLowerInvariant();
            if (allowedPlatforms.Count > 0 && !allowedPlatforms.Contains(normalizedPlatform))
            {
                continue;
            }

            IdentityKey key = new(normalizedPlatform, identity.PlatformUserId.Trim().ToLowerInvariant());
            if (seen.Add(key))
            {
                result.Add(key);
            }
        }

        bool shouldIncludeIncomingIdentity = !isNonChatChannel || allowedPlatforms.Count == 0;
        if (shouldIncludeIncomingIdentity
            && !string.IsNullOrEmpty(incomingPlatformId)
            && !string.IsNullOrEmpty(incomingUserId)
            && (allowedPlatforms.Count == 0 || allowedPlatforms.Contains(incomingPlatformId)))
        {
            IdentityKey incomingKey = new(incomingPlatformId, incomingUserId);
            if (seen.Add(incomingKey))
            {
                result.Add(incomingKey);
            }
        }

        return result;
    }

    /// <summary>
    /// Builds a case-insensitive hash set of trimmed non-empty strings from an optional collection.
    /// </summary>
    /// <param name="values">The source string collection.</param>
    /// <returns>A normalized <see cref="HashSet{T}"/>.</returns>
    private static HashSet<string> BuildNormalizedSet(IEnumerable<string>? values)
    {
        HashSet<string> set = new(StringComparer.OrdinalIgnoreCase);
        if (values is null)
        {
            return set;
        }

        foreach (string value in values)
        {
            if (!string.IsNullOrWhiteSpace(value))
            {
                _ = set.Add(value.Trim());
            }
        }

        return set;
    }

    /// <summary>
    /// Case-insensitive composite identity key for deduplicating platform identities.
    /// </summary>
    /// <param name="PlatformId">Normalized platform identifier.</param>
    /// <param name="PlatformUserId">Normalized platform user identifier.</param>
    private readonly record struct IdentityKey(string PlatformId, string PlatformUserId);
}
