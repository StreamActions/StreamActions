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

namespace StreamActions.Core.Moderation;

/// <summary>
/// Provides persistence operations for workspace moderation settings, filter rules, user strike records, temporary permits, and blocklist subscriptions.
/// </summary>
/// <remarks>
/// <para>
/// Implementations must normalize <c>PlatformId</c> and <c>PlatformUserId</c> arguments using <c>.Trim().ToLowerInvariant()</c> for consistent cross-provider lookups.
/// </para>
/// </remarks>
public interface IModerationStore
{
    /// <summary>
    /// Retrieves moderation settings for the specified workspace, or <see langword="null"/> if none have been persisted yet.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The workspace moderation settings, or <see langword="null"/> if not found.</returns>
    ValueTask<WorkspaceModerationSettings?> GetSettingsAsync(Guid workspaceId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Retrieves existing moderation settings for the specified workspace, or creates and returns default settings if none exist.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The existing or newly created <see cref="WorkspaceModerationSettings"/>.</returns>
    ValueTask<WorkspaceModerationSettings> GetOrCreateSettingsAsync(Guid workspaceId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Inserts or updates moderation settings for a workspace.
    /// </summary>
    /// <param name="settings">The settings entity to persist.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The persisted <see cref="WorkspaceModerationSettings"/>.</returns>
    ValueTask<WorkspaceModerationSettings> UpsertSettingsAsync(WorkspaceModerationSettings settings, CancellationToken cancellationToken = default);

    /// <summary>
    /// Retrieves all moderation filter rules configured for the specified workspace, ordered by priority ascending.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A read-only list of <see cref="ModerationFilterRule"/> entries.</returns>
    ValueTask<IReadOnlyList<ModerationFilterRule>> GetFilterRulesAsync(Guid workspaceId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Retrieves a moderation filter rule by its identifier within a workspace.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="ruleId">The filter rule identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The matching filter rule, or <see langword="null"/> if not found.</returns>
    ValueTask<ModerationFilterRule?> GetFilterRuleByIdAsync(Guid workspaceId, Guid ruleId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Inserts or updates a moderation filter rule.
    /// </summary>
    /// <param name="rule">The filter rule entity to persist.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The persisted <see cref="ModerationFilterRule"/>.</returns>
    ValueTask<ModerationFilterRule> UpsertFilterRuleAsync(ModerationFilterRule rule, CancellationToken cancellationToken = default);

    /// <summary>
    /// Deletes a moderation filter rule from a workspace.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="ruleId">The filter rule identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns><see langword="true"/> if a matching rule was deleted; otherwise, <see langword="false"/>.</returns>
    ValueTask<bool> DeleteFilterRuleAsync(Guid workspaceId, Guid ruleId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Retrieves a user's moderation strike record for a specific filter category in a workspace.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="platformId">The platform identifier.</param>
    /// <param name="platformUserId">The platform-specific user identifier.</param>
    /// <param name="filterCategory">The moderation filter category.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The matching <see cref="UserModerationRecord"/>, or <see langword="null"/> if none exists.</returns>
    ValueTask<UserModerationRecord?> GetUserRecordAsync(
        Guid workspaceId,
        string platformId,
        string platformUserId,
        ModerationFilterCategory filterCategory,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Retrieves moderation strike records for a workspace, optionally filtered by platform and user identifier.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="platformId">Optional platform identifier filter.</param>
    /// <param name="platformUserId">Optional platform-specific user identifier filter.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A read-only list of matching <see cref="UserModerationRecord"/> entries.</returns>
    ValueTask<IReadOnlyList<UserModerationRecord>> GetUserRecordsAsync(
        Guid workspaceId,
        string? platformId = null,
        string? platformUserId = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Inserts or updates a user's per-category moderation strike record.
    /// </summary>
    /// <param name="record">The strike record entity to persist.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The persisted <see cref="UserModerationRecord"/>.</returns>
    ValueTask<UserModerationRecord> UpsertUserRecordAsync(UserModerationRecord record, CancellationToken cancellationToken = default);

    /// <summary>
    /// Resets accumulated strikes to zero for a user in a workspace, optionally scoped to a single filter category.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="platformId">The platform identifier.</param>
    /// <param name="platformUserId">The platform-specific user identifier.</param>
    /// <param name="filterCategory">Optional filter category to reset; when <see langword="null"/>, resets all categories for the user.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The number of user moderation records whose strikes were reset.</returns>
    ValueTask<int> ResetUserStrikesAsync(
        Guid workspaceId,
        string platformId,
        string platformUserId,
        ModerationFilterCategory? filterCategory = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Retrieves active (non-expired, remaining-uses &gt; 0) moderation permits for a workspace.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="platformId">Optional platform identifier filter.</param>
    /// <param name="platformUserId">Optional platform-specific user identifier filter.</param>
    /// <param name="utcNow">Optional evaluation timestamp; defaults to current UTC time when <see langword="null"/>.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A read-only list of active <see cref="ModerationPermit"/> entries.</returns>
    ValueTask<IReadOnlyList<ModerationPermit>> GetActivePermitsAsync(
        Guid workspaceId,
        string? platformId = null,
        string? platformUserId = null,
        DateTimeOffset? utcNow = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Inserts or updates a temporary moderation permit.
    /// </summary>
    /// <param name="permit">The permit entity to persist.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The persisted <see cref="ModerationPermit"/>.</returns>
    ValueTask<ModerationPermit> UpsertPermitAsync(ModerationPermit permit, CancellationToken cancellationToken = default);

    /// <summary>
    /// Attempts to consume one use of an active permit matching the specified user and filter category, deleting the permit when uses reach zero.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="platformId">The platform identifier.</param>
    /// <param name="platformUserId">The platform-specific user identifier.</param>
    /// <param name="filterCategory">The filter category being bypassed.</param>
    /// <param name="utcNow">Optional evaluation timestamp; defaults to current UTC time when <see langword="null"/>.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns><see langword="true"/> if an active permit was found and consumed; otherwise, <see langword="false"/>.</returns>
    ValueTask<bool> TryConsumePermitAsync(
        Guid workspaceId,
        string platformId,
        string platformUserId,
        ModerationFilterCategory filterCategory,
        DateTimeOffset? utcNow = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Revokes and deletes a moderation permit by its identifier within a workspace.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="permitId">The permit identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns><see langword="true"/> if a matching permit was revoked; otherwise, <see langword="false"/>.</returns>
    ValueTask<bool> RevokePermitAsync(Guid workspaceId, Guid permitId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Removes expired or exhausted moderation permits across all workspaces.
    /// </summary>
    /// <param name="utcNow">Optional evaluation timestamp; defaults to current UTC time when <see langword="null"/>.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The number of expired or exhausted permits removed.</returns>
    ValueTask<int> PruneExpiredPermitsAsync(DateTimeOffset? utcNow = null, CancellationToken cancellationToken = default);

    /// <summary>
    /// Retrieves blocklist subscriptions for the specified workspace (or instance-wide when <paramref name="workspaceId"/> is <see langword="null"/>).
    /// </summary>
    /// <param name="workspaceId">The workspace identifier, or <see langword="null"/> to retrieve only instance-wide subscriptions.</param>
    /// <param name="includeInstanceWide">When <paramref name="workspaceId"/> is provided, whether to also include instance-wide (<c>WorkspaceId == null</c>) subscriptions.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A read-only list of matching <see cref="BlocklistSubscription"/> entries.</returns>
    ValueTask<IReadOnlyList<BlocklistSubscription>> GetBlocklistSubscriptionsAsync(
        Guid? workspaceId,
        bool includeInstanceWide = true,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Retrieves all enabled blocklist subscriptions across all workspaces and instance-wide scope.
    /// </summary>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A read-only list of enabled <see cref="BlocklistSubscription"/> entries.</returns>
    ValueTask<IReadOnlyList<BlocklistSubscription>> GetAllEnabledBlocklistSubscriptionsAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Retrieves a blocklist subscription by its unique identifier.
    /// </summary>
    /// <param name="subscriptionId">The subscription identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The matching <see cref="BlocklistSubscription"/>, or <see langword="null"/> if not found.</returns>
    ValueTask<BlocklistSubscription?> GetBlocklistSubscriptionByIdAsync(Guid subscriptionId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Inserts or updates a blocklist subscription.
    /// </summary>
    /// <param name="subscription">The subscription entity to persist.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The persisted <see cref="BlocklistSubscription"/>.</returns>
    ValueTask<BlocklistSubscription> UpsertBlocklistSubscriptionAsync(BlocklistSubscription subscription, CancellationToken cancellationToken = default);

    /// <summary>
    /// Deletes a blocklist subscription by its unique identifier.
    /// </summary>
    /// <param name="subscriptionId">The subscription identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns><see langword="true"/> if a matching subscription was deleted; otherwise, <see langword="false"/>.</returns>
    ValueTask<bool> DeleteBlocklistSubscriptionAsync(Guid subscriptionId, CancellationToken cancellationToken = default);
}
