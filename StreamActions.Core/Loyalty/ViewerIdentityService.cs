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
using StreamActions.Core.Engagement;
using StreamActions.Core.Entities.Features;
using StreamActions.Core.Entities.Workspaces;
using StreamActions.Core.Workspaces;
using System.Diagnostics.CodeAnalysis;
using System.Text.Json;

namespace StreamActions.Core.Loyalty;

/// <summary>
/// Default implementation of <see cref="IViewerIdentityService"/> enforcing link cooldowns, active-engagement guards,
/// cache coherence, and immutable audit log recording.
/// </summary>
/// <remarks>
/// <para>
/// Initializes a new instance of the <see cref="ViewerIdentityService"/> class.
/// </para>
/// </remarks>
/// <param name="profileStore">Optional viewer profile store.</param>
/// <param name="settingsStore">Optional loyalty settings store.</param>
/// <param name="engagementGuard">Optional active-engagement guard.</param>
/// <param name="viewerProfileService">Optional viewer profile cache service.</param>
/// <param name="auditLogService">Optional audit log service.</param>
/// <param name="eventBus">Optional event bus.</param>
/// <param name="timeProvider">Optional time provider; defaults to <see cref="TimeProvider.System"/>.</param>
[method: ActivatorUtilitiesConstructor]
public sealed class ViewerIdentityService(
    IViewerProfileStore? profileStore = null,
    ILoyaltySettingsStore? settingsStore = null,
    IActiveEngagementGuard? engagementGuard = null,
    IViewerProfileService? viewerProfileService = null,
    IAuditLogService? auditLogService = null,
    IEventBus? eventBus = null,
    TimeProvider? timeProvider = null) : IViewerIdentityService
{
    /// <summary>
    /// Optional persistence store for viewer profiles and identities.
    /// </summary>
    private readonly IViewerProfileStore? _profileStore = profileStore;

    /// <summary>
    /// Optional persistence store for workspace loyalty settings.
    /// </summary>
    private readonly ILoyaltySettingsStore? _settingsStore = settingsStore;

    /// <summary>
    /// Optional active-engagement guard preventing mid-event link/unlink manipulation.
    /// </summary>
    private readonly IActiveEngagementGuard? _engagementGuard = engagementGuard;

    /// <summary>
    /// Optional write-behind viewer profile service for cache flushing and eviction.
    /// </summary>
    private readonly IViewerProfileService? _viewerProfileService = viewerProfileService;

    /// <summary>
    /// Optional audit log service for recording identity link and unlink operations.
    /// </summary>
    private readonly IAuditLogService? _auditLogService = auditLogService;

    /// <summary>
    /// Optional event bus for publishing permission invalidation events.
    /// </summary>
    private readonly IEventBus? _eventBus = eventBus;

    /// <summary>
    /// Time provider used for cooldown evaluation and timestamps.
    /// </summary>
    private readonly TimeProvider _timeProvider = timeProvider ?? TimeProvider.System;

    /// <inheritdoc/>
    public async ValueTask<ViewerIdentityLinkResult> ConnectIdentityAsync(
        Guid workspaceId,
        Guid targetProfileId,
        string platformId,
        string platformUserId,
        string? login = null,
        string? displayName = null,
        Guid? actorUserId = null,
        string? actorDisplayName = null,
        AuditSource auditSource = AuditSource.WebUI,
        CancellationToken cancellationToken = default)
    {
        if (workspaceId == Guid.Empty)
        {
            throw new ArgumentException("Workspace identifier cannot be empty.", nameof(workspaceId));
        }

        if (targetProfileId == Guid.Empty)
        {
            throw new ArgumentException("Target viewer profile identifier cannot be empty.", nameof(targetProfileId));
        }

        (string normalizedPlatform, string normalizedUserId) = NormalizeIdentity(platformId, platformUserId);
        if (this._profileStore is null)
        {
            return new ViewerIdentityLinkResult(false, "No viewer profile store is configured.");
        }

        if (this._viewerProfileService is not null)
        {
            await this._viewerProfileService
                .FlushViewerCacheAsync(workspaceId, targetProfileId, normalizedPlatform, normalizedUserId, cancellationToken)
                .ConfigureAwait(false);
        }

        DateTimeOffset now = this._timeProvider.GetUtcNow();
        WorkspaceLoyaltySettings settings = await this.GetSettingsOrDefaultAsync(workspaceId, cancellationToken).ConfigureAwait(false);

        WorkspaceViewerProfile? targetProfile = await this._profileStore
            .GetCanonicalProfileAsync(workspaceId, targetProfileId, cancellationToken)
            .ConfigureAwait(false);

        if (targetProfile is null)
        {
            return new ViewerIdentityLinkResult(false, "Target viewer profile was not found.");
        }

        Guid? existingProfileId = await this._profileStore
            .ResolveProfileIdAsync(workspaceId, normalizedPlatform, normalizedUserId, cancellationToken)
            .ConfigureAwait(false);

        if (existingProfileId == targetProfileId)
        {
            return new ViewerIdentityLinkResult(false, "This platform identity is already linked to the target profile.");
        }

        WorkspaceViewerIdentity? existingIdentity = null;
        if (existingProfileId.HasValue)
        {
            WorkspaceViewerProfile? sourceProfile = await this._profileStore
                .GetCanonicalProfileAsync(workspaceId, existingProfileId.Value, cancellationToken)
                .ConfigureAwait(false);

            if (sourceProfile is not null)
            {
                if (sourceProfile.Identities.Count > 1)
                {
                    return new ViewerIdentityLinkResult(false, "This platform identity is already linked to another multi-identity profile.");
                }

                existingIdentity = sourceProfile.Identities.FirstOrDefault(i =>
                    string.Equals(i.PlatformId, normalizedPlatform, StringComparison.Ordinal)
                    && string.Equals(i.PlatformUserId, normalizedUserId, StringComparison.Ordinal));
            }
        }

        if (settings.ViewerIdentityLinkCooldownHours > 0)
        {
            TimeSpan cooldown = TimeSpan.FromHours(settings.ViewerIdentityLinkCooldownHours);
            if (targetProfile.LastIdentityUnlinkedAtUtc.HasValue
                && (now - targetProfile.LastIdentityUnlinkedAtUtc.Value) < cooldown)
            {
                return new ViewerIdentityLinkResult(false, "Viewer identity link cooldown is active for this profile.");
            }

            if (existingIdentity?.LastUnlinkedAtUtc is not null
                && (now - existingIdentity.LastUnlinkedAtUtc.Value) < cooldown)
            {
                return new ViewerIdentityLinkResult(false, "Viewer identity link cooldown is active for this identity.");
            }
        }

        if (this._engagementGuard is not null)
        {
            ActiveEngagementCheckResult incomingGuard = await this._engagementGuard
                .EvaluateAsync(
                    workspaceId,
                    existingProfileId ?? Guid.Empty,
                    normalizedPlatform,
                    normalizedUserId,
                    cancellationToken)
                .ConfigureAwait(false);

            if (incomingGuard.IsBlocked)
            {
                return new ViewerIdentityLinkResult(
                    false,
                    incomingGuard.BlockingReason ?? "Viewer identity is currently participating in an active engagement.");
            }

            WorkspaceViewerIdentity? targetPrimary = targetProfile.Identities.FirstOrDefault(static i => i.IsPrimary)
                ?? targetProfile.Identities.FirstOrDefault();

            ActiveEngagementCheckResult targetGuard = await this._engagementGuard
                .EvaluateAsync(
                    workspaceId,
                    targetProfileId,
                    targetPrimary?.PlatformId,
                    targetPrimary?.PlatformUserId,
                    cancellationToken)
                .ConfigureAwait(false);

            if (targetGuard.IsBlocked)
            {
                return new ViewerIdentityLinkResult(
                    false,
                    targetGuard.BlockingReason ?? "Target viewer profile is currently participating in an active engagement.");
            }
        }

        ViewerIdentityLinkResult result = await this._profileStore
            .ConnectIdentityAsync(
                workspaceId,
                targetProfileId,
                normalizedPlatform,
                normalizedUserId,
                login,
                displayName,
                now,
                cancellationToken)
            .ConfigureAwait(false);

        if (!result.Succeeded)
        {
            return result;
        }

        if (this._viewerProfileService is not null)
        {
            this._viewerProfileService.EvictViewerCache(workspaceId, targetProfileId, normalizedPlatform, normalizedUserId);
            if (existingProfileId.HasValue)
            {
                this._viewerProfileService.EvictViewerCache(workspaceId, existingProfileId.Value);
            }
        }

        if (this._auditLogService is not null)
        {
            string beforeJson = JsonSerializer.Serialize(new
            {
                TargetProfileId = targetProfileId,
                PreviousStandaloneProfileId = existingProfileId,
                PlatformId = normalizedPlatform,
                PlatformUserId = normalizedUserId,
            });
            string afterJson = JsonSerializer.Serialize(new
            {
                CanonicalProfileId = targetProfileId,
                PlatformId = normalizedPlatform,
                PlatformUserId = normalizedUserId,
                result.Identity?.NormalizedLogin,
                result.RemovedOrphanedProfile,
            });

            await this._auditLogService.RecordAsync(
                new WorkspaceAuditLog
                {
                    Id = Guid.CreateVersion7(),
                    WorkspaceId = workspaceId,
                    ActorUserId = actorUserId,
                    ActorDisplayName = string.IsNullOrWhiteSpace(actorDisplayName) ? "System" : actorDisplayName.Trim(),
                    Source = auditSource,
                    ActionType = "ViewerIdentityConnected",
                    EntityId = targetProfileId.ToString(),
                    BeforeJsonRedacted = beforeJson,
                    AfterJsonRedacted = afterJson,
                    TimestampUtc = now,
                },
                cancellationToken).ConfigureAwait(false);
        }

        if (this._eventBus is not null)
        {
            await this._eventBus.PublishAsync(new PermissionsInvalidatedEvent(workspaceId), cancellationToken).ConfigureAwait(false);
        }

        return result;
    }

    /// <inheritdoc/>
    public async ValueTask<ViewerIdentityUnlinkResult> DisconnectIdentityAsync(
        Guid workspaceId,
        Guid viewerProfileId,
        string platformId,
        string platformUserId,
        Guid? actorUserId = null,
        string? actorDisplayName = null,
        AuditSource auditSource = AuditSource.WebUI,
        CancellationToken cancellationToken = default)
    {
        if (workspaceId == Guid.Empty)
        {
            throw new ArgumentException("Workspace identifier cannot be empty.", nameof(workspaceId));
        }

        if (viewerProfileId == Guid.Empty)
        {
            throw new ArgumentException("Viewer profile identifier cannot be empty.", nameof(viewerProfileId));
        }

        (string normalizedPlatform, string normalizedUserId) = NormalizeIdentity(platformId, platformUserId);
        if (this._profileStore is null)
        {
            return new ViewerIdentityUnlinkResult(false, "No viewer profile store is configured.");
        }

        if (this._viewerProfileService is not null)
        {
            await this._viewerProfileService
                .FlushViewerCacheAsync(workspaceId, viewerProfileId, normalizedPlatform, normalizedUserId, cancellationToken)
                .ConfigureAwait(false);
        }

        DateTimeOffset now = this._timeProvider.GetUtcNow();
        WorkspaceLoyaltySettings settings = await this.GetSettingsOrDefaultAsync(workspaceId, cancellationToken).ConfigureAwait(false);

        WorkspaceViewerProfile? profile = await this._profileStore
            .GetCanonicalProfileAsync(workspaceId, viewerProfileId, cancellationToken)
            .ConfigureAwait(false);

        if (profile is null)
        {
            return new ViewerIdentityUnlinkResult(false, "Viewer profile was not found.");
        }

        WorkspaceViewerIdentity? identity = profile.Identities.FirstOrDefault(i =>
            string.Equals(i.PlatformId, normalizedPlatform, StringComparison.Ordinal)
            && string.Equals(i.PlatformUserId, normalizedUserId, StringComparison.Ordinal));

        if (identity is null)
        {
            return new ViewerIdentityUnlinkResult(false, "Platform identity is not linked to the specified profile.");
        }

        if (profile.Identities.Count <= 1)
        {
            return new ViewerIdentityUnlinkResult(false, "Cannot disconnect the last remaining identity from a viewer profile.");
        }

        if (settings.ViewerIdentityLinkCooldownHours > 0)
        {
            TimeSpan cooldown = TimeSpan.FromHours(settings.ViewerIdentityLinkCooldownHours);
            if (profile.LastIdentityUnlinkedAtUtc.HasValue
                && (now - profile.LastIdentityUnlinkedAtUtc.Value) < cooldown)
            {
                return new ViewerIdentityUnlinkResult(false, "Viewer identity link cooldown is active for this profile.");
            }

            if ((now - identity.LinkedAtUtc) < cooldown)
            {
                return new ViewerIdentityUnlinkResult(false, "Viewer identity link cooldown is active for this identity.");
            }

            if (profile.Identities.Count == 2)
            {
                DateTimeOffset latestLink = profile.Identities.Max(static i => i.LinkedAtUtc);
                if ((now - latestLink) < cooldown)
                {
                    return new ViewerIdentityUnlinkResult(false, "Viewer identity link cooldown is active for this profile.");
                }
            }
        }

        if (this._engagementGuard is not null)
        {
            ActiveEngagementCheckResult guardResult = await this._engagementGuard
                .EvaluateAsync(workspaceId, viewerProfileId, normalizedPlatform, normalizedUserId, cancellationToken)
                .ConfigureAwait(false);

            if (guardResult.IsBlocked)
            {
                return new ViewerIdentityUnlinkResult(
                    false,
                    guardResult.BlockingReason ?? "Viewer is currently participating in an active engagement.");
            }
        }

        ViewerIdentityUnlinkResult result = await this._profileStore
            .DisconnectIdentityAsync(workspaceId, viewerProfileId, normalizedPlatform, normalizedUserId, now, cancellationToken)
            .ConfigureAwait(false);

        if (!result.Succeeded)
        {
            return result;
        }

        if (this._viewerProfileService is not null)
        {
            this._viewerProfileService.EvictViewerCache(workspaceId, viewerProfileId, normalizedPlatform, normalizedUserId);
            if (result.FreshProfileId.HasValue)
            {
                this._viewerProfileService.EvictViewerCache(workspaceId, result.FreshProfileId.Value);
            }
        }

        if (this._auditLogService is not null)
        {
            string beforeJson = JsonSerializer.Serialize(new
            {
                CanonicalProfileId = viewerProfileId,
                PlatformId = normalizedPlatform,
                PlatformUserId = normalizedUserId,
                WasPrimary = identity.IsPrimary,
            });
            string afterJson = JsonSerializer.Serialize(new
            {
                CanonicalProfileId = viewerProfileId,
                result.FreshProfileId,
                PlatformId = normalizedPlatform,
                PlatformUserId = normalizedUserId,
                PromotedPrimaryIdentityId = result.PromotedPrimaryIdentity?.Id,
            });

            await this._auditLogService.RecordAsync(
                new WorkspaceAuditLog
                {
                    Id = Guid.CreateVersion7(),
                    WorkspaceId = workspaceId,
                    ActorUserId = actorUserId,
                    ActorDisplayName = string.IsNullOrWhiteSpace(actorDisplayName) ? "System" : actorDisplayName.Trim(),
                    Source = auditSource,
                    ActionType = "ViewerIdentityDisconnected",
                    EntityId = viewerProfileId.ToString(),
                    BeforeJsonRedacted = beforeJson,
                    AfterJsonRedacted = afterJson,
                    TimestampUtc = now,
                },
                cancellationToken).ConfigureAwait(false);
        }

        if (this._eventBus is not null)
        {
            await this._eventBus.PublishAsync(new PermissionsInvalidatedEvent(workspaceId), cancellationToken).ConfigureAwait(false);
        }

        return result;
    }

    /// <inheritdoc/>
    public async ValueTask<IReadOnlyList<WorkspaceViewerIdentity>> GetIdentitiesAsync(
        Guid workspaceId,
        Guid viewerProfileId,
        CancellationToken cancellationToken = default) =>
        this._profileStore is null || viewerProfileId == Guid.Empty
            ? []
            : await this._profileStore
                .GetIdentitiesAsync(workspaceId, viewerProfileId, cancellationToken)
                .ConfigureAwait(false);

    /// <inheritdoc/>
    public async ValueTask<Guid?> ResolveProfileIdAsync(
        Guid workspaceId,
        string platformId,
        string platformUserId,
        CancellationToken cancellationToken = default)
    {
        if (this._profileStore is null)
        {
            return null;
        }

        (string normalizedPlatform, string normalizedUserId) = NormalizeIdentity(platformId, platformUserId);
        return await this._profileStore
            .ResolveProfileIdAsync(workspaceId, normalizedPlatform, normalizedUserId, cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>
    /// Retrieves workspace loyalty settings or an in-memory default when no settings store is configured.
    /// </summary>
    private async ValueTask<WorkspaceLoyaltySettings> GetSettingsOrDefaultAsync(
        Guid workspaceId,
        CancellationToken cancellationToken) =>
        this._settingsStore is null
            ? new WorkspaceLoyaltySettings { WorkspaceId = workspaceId }
            : await this._settingsStore.GetOrDefaultAsync(workspaceId, cancellationToken).ConfigureAwait(false);

    /// <summary>
    /// Validates and normalizes platform and platform user identifiers to trimmed lowercase invariant strings.
    /// </summary>
    [SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase", Justification = "StreamActions normalizes platform and user identifiers to lowercase invariant.")]
    private static (string PlatformId, string PlatformUserId) NormalizeIdentity(string platformId, string platformUserId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(platformId);
        ArgumentException.ThrowIfNullOrWhiteSpace(platformUserId);

        return (platformId.Trim().ToLowerInvariant(), platformUserId.Trim().ToLowerInvariant());
    }
}
