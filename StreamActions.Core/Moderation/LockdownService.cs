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
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using StreamActions.Core.Entities.Features;
using StreamActions.Core.Entities.Workspaces;
using StreamActions.Core.Workspaces;
using System.Diagnostics.CodeAnalysis;

namespace StreamActions.Core.Moderation;

/// <summary>
/// Implements emergency chat lockdown management, automatic expiry, platform shield mode toggling, and exemption checks.
/// </summary>
public sealed partial class LockdownService : ILockdownService
{
    /// <summary>
    /// Backing moderation persistence store.
    /// </summary>
    private readonly IModerationStore _moderationStore;

    /// <summary>
    /// Registered chat platforms keyed by normalized platform identifier.
    /// </summary>
    private readonly Dictionary<string, IChatPlatform> _platforms;

    /// <summary>
    /// Optional workspace store used to resolve attached platform channels when omitted.
    /// </summary>
    private readonly IWorkspaceStore? _workspaceStore;

    /// <summary>
    /// Optional event bus for publishing lockdown lifecycle events.
    /// </summary>
    private readonly IEventBus? _eventBus;

    /// <summary>
    /// Optional DI scope factory used to resolve scoped <see cref="IPermissionService"/> instances.
    /// </summary>
    private readonly IServiceScopeFactory? _scopeFactory;

    /// <summary>
    /// Optional direct <see cref="IPermissionService"/> override for unit testing.
    /// </summary>
    private readonly IPermissionService? _permissionService;

    /// <summary>
    /// Time provider used for lockdown timestamps and expiration checks.
    /// </summary>
    private readonly TimeProvider _timeProvider;

    /// <summary>
    /// Logger used for non-fatal platform shield mode diagnostics.
    /// </summary>
    private readonly ILogger<LockdownService> _logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="LockdownService"/> class for dependency injection.
    /// </summary>
    /// <param name="moderationStore">The moderation persistence store.</param>
    /// <param name="platforms">Optional registered chat platforms.</param>
    /// <param name="workspaceStore">Optional workspace store.</param>
    /// <param name="eventBus">Optional event bus.</param>
    /// <param name="scopeFactory">Optional DI scope factory for resolving <see cref="IPermissionService"/>.</param>
    /// <param name="timeProvider">Optional time provider; defaults to <see cref="TimeProvider.System"/>.</param>
    /// <param name="logger">Optional logger instance.</param>
    [ActivatorUtilitiesConstructor]
    public LockdownService(
        IModerationStore moderationStore,
        IEnumerable<IChatPlatform>? platforms = null,
        IWorkspaceStore? workspaceStore = null,
        IEventBus? eventBus = null,
        IServiceScopeFactory? scopeFactory = null,
        TimeProvider? timeProvider = null,
        ILogger<LockdownService>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(moderationStore);

        this._moderationStore = moderationStore;
        this._platforms = BuildPlatformMap(platforms);
        this._workspaceStore = workspaceStore;
        this._eventBus = eventBus;
        this._scopeFactory = scopeFactory;
        this._timeProvider = timeProvider ?? TimeProvider.System;
        this._logger = logger ?? NullLogger<LockdownService>.Instance;
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="LockdownService"/> class with an explicit <see cref="IPermissionService"/> for unit testing.
    /// </summary>
    /// <param name="moderationStore">The moderation persistence store.</param>
    /// <param name="permissionService">Optional permission service override.</param>
    /// <param name="platforms">Optional registered chat platforms.</param>
    /// <param name="workspaceStore">Optional workspace store.</param>
    /// <param name="eventBus">Optional event bus.</param>
    /// <param name="timeProvider">Optional time provider.</param>
    /// <param name="logger">Optional logger instance.</param>
    internal LockdownService(
        IModerationStore moderationStore,
        IPermissionService? permissionService,
        IEnumerable<IChatPlatform>? platforms = null,
        IWorkspaceStore? workspaceStore = null,
        IEventBus? eventBus = null,
        TimeProvider? timeProvider = null,
        ILogger<LockdownService>? logger = null)
        : this(moderationStore, platforms, workspaceStore, eventBus, scopeFactory: null, timeProvider, logger) =>
        this._permissionService = permissionService;

    /// <inheritdoc />
    public async ValueTask<LockdownStatus> EnableLockdownAsync(
        Guid workspaceId,
        LockdownPolicy policy,
        TimeSpan? duration = null,
        string? reason = null,
        int? timeoutSeconds = null,
        string? platformId = null,
        string? channelId = null,
        CancellationToken cancellationToken = default)
    {
        if (duration.HasValue)
        {
            ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(duration.Value, TimeSpan.Zero);
        }

        if (timeoutSeconds.HasValue)
        {
            ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(timeoutSeconds.Value, 0);
        }

        DateTimeOffset now = this._timeProvider.GetUtcNow();
        WorkspaceModerationSettings settings = await this._moderationStore
            .GetOrCreateSettingsAsync(workspaceId, cancellationToken)
            .ConfigureAwait(false);

        settings.LockdownActive = true;
        settings.LockdownPolicy = policy;
        settings.LockdownTimeoutSeconds = timeoutSeconds ?? Math.Max(1, settings.LockdownTimeoutSeconds);
        settings.LockdownActivatedAtUtc = now;
        settings.LockdownExpiresAtUtc = duration.HasValue ? now.Add(duration.Value) : null;
        settings.LockdownReason = string.IsNullOrWhiteSpace(reason) ? null : reason.Trim();
        settings.UpdatedAtUtc = now;

        WorkspaceModerationSettings persisted = await this._moderationStore
            .UpsertSettingsAsync(settings, cancellationToken)
            .ConfigureAwait(false);

        if (persisted.LockdownActivateShieldMode)
        {
            await this.SetShieldModeAsync(workspaceId, platformId, channelId, isActive: true, cancellationToken)
                .ConfigureAwait(false);
        }

        if (this._eventBus is not null)
        {
            ModerationEvent evt = new(
                workspaceId,
                "lockdown.enabled",
                platformId,
                channelId,
                PlatformUserId: null,
                Username: null,
                FilterCategory: nameof(ModerationFilterCategory.Lockdown),
                MatchedRuleId: null,
                ActionType: policy.ToString(),
                WarningDeliveryMode: null,
                Reason: persisted.LockdownReason ?? $"Lockdown enabled ({policy}).",
                PermitConsumed: false,
                OccurredAtUtc: now);

            await this._eventBus.PublishAsync(evt, cancellationToken).ConfigureAwait(false);
        }

        return ToStatus(persisted);
    }

    /// <inheritdoc />
    public async ValueTask<LockdownStatus> DisableLockdownAsync(
        Guid workspaceId,
        string? platformId = null,
        string? channelId = null,
        CancellationToken cancellationToken = default)
    {
        WorkspaceModerationSettings settings = await this._moderationStore
            .GetOrCreateSettingsAsync(workspaceId, cancellationToken)
            .ConfigureAwait(false);

        return await this.DisableLockdownCoreAsync(
            settings,
            platformId,
            channelId,
            eventReason: "Emergency chat lockdown lifted.",
            cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async ValueTask<LockdownStatus> GetStatusAsync(
        Guid workspaceId,
        CancellationToken cancellationToken = default)
    {
        WorkspaceModerationSettings settings = await this._moderationStore
            .GetOrCreateSettingsAsync(workspaceId, cancellationToken)
            .ConfigureAwait(false);

        return settings.LockdownActive
            && settings.LockdownExpiresAtUtc is DateTimeOffset expiresAt
            && expiresAt <= this._timeProvider.GetUtcNow()
            ? await this.DisableLockdownCoreAsync(
                settings,
                platformId: null,
                channelId: null,
                eventReason: "Emergency chat lockdown expired.",
                cancellationToken).ConfigureAwait(false)
            : ToStatus(settings);
    }

    /// <inheritdoc />
    public async ValueTask<bool> IsExemptFromLockdownAsync(
        IChatMessage message,
        WorkspaceModerationSettings settings,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(message);
        ArgumentNullException.ThrowIfNull(settings);

        PlatformUserDesignations designations = message.Sender.Designations;
        return designations.HasFlag(PlatformUserDesignations.Broadcaster)
            || designations.HasFlag(PlatformUserDesignations.Moderator)
            || await this.HasAnyModerationBypassAsync(message, cancellationToken).ConfigureAwait(false)
            || settings.LockdownPolicy switch
            {
                LockdownPolicy.FollowerOnly => designations.HasFlag(PlatformUserDesignations.Follower),
                LockdownPolicy.SubscriberOnly => designations.HasFlag(PlatformUserDesignations.Subscriber),
                LockdownPolicy.VipOrHigherOnly => designations.HasFlag(PlatformUserDesignations.Vip),
                LockdownPolicy.DeleteAllNonExempt => false,
                LockdownPolicy.TimeoutAllNonExempt => false,
                _ => false,
            };
    }

    /// <summary>
    /// Clears persisted lockdown state, deactivates shield mode if enabled, and publishes <c>lockdown.disabled</c> when lockdown was active.
    /// </summary>
    /// <param name="settings">The loaded workspace moderation settings.</param>
    /// <param name="platformId">Optional target platform identifier.</param>
    /// <param name="channelId">Optional target channel identifier.</param>
    /// <param name="eventReason">Reason included in the published event.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The updated <see cref="LockdownStatus"/>.</returns>
    private async ValueTask<LockdownStatus> DisableLockdownCoreAsync(
        WorkspaceModerationSettings settings,
        string? platformId,
        string? channelId,
        string eventReason,
        CancellationToken cancellationToken)
    {
        bool wasActive = settings.LockdownActive;
        bool shouldDisableShieldMode = wasActive && settings.LockdownActivateShieldMode;

        DateTimeOffset now = this._timeProvider.GetUtcNow();
        settings.LockdownActive = false;
        settings.LockdownActivatedAtUtc = null;
        settings.LockdownExpiresAtUtc = null;
        settings.LockdownReason = null;
        settings.UpdatedAtUtc = now;

        WorkspaceModerationSettings persisted = await this._moderationStore
            .UpsertSettingsAsync(settings, cancellationToken)
            .ConfigureAwait(false);

        if (shouldDisableShieldMode)
        {
            await this.SetShieldModeAsync(settings.WorkspaceId, platformId, channelId, isActive: false, cancellationToken)
                .ConfigureAwait(false);
        }

        if (wasActive && this._eventBus is not null)
        {
            ModerationEvent evt = new(
                settings.WorkspaceId,
                "lockdown.disabled",
                platformId,
                channelId,
                PlatformUserId: null,
                Username: null,
                FilterCategory: nameof(ModerationFilterCategory.Lockdown),
                MatchedRuleId: null,
                ActionType: null,
                WarningDeliveryMode: null,
                Reason: eventReason,
                PermitConsumed: false,
                OccurredAtUtc: now);

            await this._eventBus.PublishAsync(evt, cancellationToken).ConfigureAwait(false);
        }

        return ToStatus(persisted);
    }

    /// <summary>
    /// Checks whether the message sender holds any <c>moderation.bypass_*</c> permission in the workspace.
    /// </summary>
    /// <param name="message">The inbound chat message.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns><see langword="true"/> if any bypass permission is granted; otherwise, <see langword="false"/>.</returns>
    private async ValueTask<bool> HasAnyModerationBypassAsync(
        IChatMessage message,
        CancellationToken cancellationToken)
    {
        AsyncServiceScope? ownedScope = null;
        IPermissionService? permissionService = this._permissionService;

        if (permissionService is null && this._scopeFactory is not null)
        {
            ownedScope = this._scopeFactory.CreateAsyncScope();
            permissionService = ownedScope.Value.ServiceProvider.GetService<IPermissionService>();
        }

        try
        {
            if (permissionService is null)
            {
                return false;
            }

            PlatformUserIdentity actor = message.Sender.ToIdentity();

            return await permissionService
                    .IsAllowedAsync(message.WorkspaceId, actor, BuiltInPermissionKeys.ModerationBypassSpam, cancellationToken)
                    .ConfigureAwait(false)
                || await permissionService
                    .IsAllowedAsync(message.WorkspaceId, actor, BuiltInPermissionKeys.ModerationBypassLinks, cancellationToken)
                    .ConfigureAwait(false)
                || await permissionService
                    .IsAllowedAsync(message.WorkspaceId, actor, BuiltInPermissionKeys.ModerationBypassCaps, cancellationToken)
                    .ConfigureAwait(false);
        }
        finally
        {
            if (ownedScope.HasValue)
            {
                await ownedScope.Value.DisposeAsync().ConfigureAwait(false);
            }
        }
    }

    /// <summary>
    /// Updates platform Shield Mode for explicit or workspace-attached channels.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="platformId">Optional target platform identifier.</param>
    /// <param name="channelId">Optional target channel identifier.</param>
    /// <param name="isActive">Whether Shield Mode should be activated or deactivated.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous operation.</returns>
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Platform shield mode errors must not prevent lockdown state updates.")]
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

        if (!string.IsNullOrWhiteSpace(platformId))
        {
            if (!this._platforms.TryGetValue(platformId.Trim(), out IChatPlatform? platform))
            {
                return;
            }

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
                    LogShieldModeFailed(this._logger, platform.PlatformId, workspaceId, isActive, ex);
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
                    || !this._platforms.TryGetValue(attachment.PlatformId, out IChatPlatform? platform))
                {
                    continue;
                }

                try
                {
                    await platform.SetShieldModeAsync(workspaceId, attachment.PlatformChannelId, isActive, cancellationToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    LogShieldModeFailed(this._logger, platform.PlatformId, workspaceId, isActive, ex);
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
    /// Converts persisted <see cref="WorkspaceModerationSettings"/> into a <see cref="LockdownStatus"/> snapshot.
    /// </summary>
    /// <param name="settings">The workspace moderation settings.</param>
    /// <returns>A <see cref="LockdownStatus"/> record.</returns>
    private static LockdownStatus ToStatus(WorkspaceModerationSettings settings) =>
        new(
            settings.LockdownActive,
            settings.LockdownPolicy,
            Math.Max(1, settings.LockdownTimeoutSeconds),
            settings.LockdownActivatedAtUtc,
            settings.LockdownExpiresAtUtc,
            settings.LockdownReason);

    /// <summary>
    /// Logs a warning when toggling platform shield mode fails.
    /// </summary>
    /// <param name="logger">The logger instance.</param>
    /// <param name="platformId">The platform identifier.</param>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="isActive">The target shield mode state.</param>
    /// <param name="exception">The exception thrown by the platform adapter.</param>
    [LoggerMessage(Level = LogLevel.Warning, Message = "Failed to set Shield Mode ({IsActive}) on platform '{PlatformId}' for workspace {WorkspaceId}.")]
    private static partial void LogShieldModeFailed(ILogger logger, string platformId, Guid workspaceId, bool isActive, Exception exception);
}
