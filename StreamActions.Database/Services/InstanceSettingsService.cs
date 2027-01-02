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

using Microsoft.EntityFrameworkCore;
using StreamActions.Core.Auth;
using StreamActions.Core.Entities.Configuration;
using StreamActions.Core.Security;
using StreamActions.Core.Workspaces;

namespace StreamActions.Database.Services;

/// <summary>
/// Manages database-persisted <see cref="InstanceSettings"/> with in-memory caching and hot-reload change notifications.
/// </summary>
public sealed class InstanceSettingsService : IInstanceSettingsService, IDisposable
{
    /// <summary>
    /// Cluster cache invalidation tag used for <see cref="InstanceSettings"/> updates.
    /// </summary>
    public const string CacheTag = "instance:settings";

    /// <summary>
    /// The database context factory.
    /// </summary>
    private readonly IDbContextFactory<StreamActionsDbContext> _contextFactory;

    /// <summary>
    /// The time provider used to stamp settings updates.
    /// </summary>
    private readonly TimeProvider _timeProvider;

    /// <summary>
    /// Optional event bus used to publish <see cref="InstanceBroadcastUpdatedEvent"/> and receive <see cref="CacheTagInvalidatedEvent"/> notifications.
    /// </summary>
    private readonly IEventBus? _eventBus;

    /// <summary>
    /// Optional cluster cache invalidator used to broadcast <see cref="CacheTag"/> invalidations across nodes.
    /// </summary>
    private readonly IClusterCacheInvalidator? _clusterCacheInvalidator;

    /// <summary>
    /// Optional node topology used to filter out self-origin cache invalidation events.
    /// </summary>
    private readonly INodeTopology? _nodeTopology;

    /// <summary>
    /// Event bus subscription for cross-node <see cref="CacheTagInvalidatedEvent"/> notifications.
    /// </summary>
    private readonly IDisposable? _cacheInvalidationSubscription;

    /// <summary>
    /// Synchronization gate serializing cache initialization and settings updates.
    /// </summary>
    private readonly SemaphoreSlim _gate = new(1, 1);

    /// <summary>
    /// The cached <see cref="InstanceSettings"/> instance, or <see langword="null"/> if not yet loaded.
    /// </summary>
    private InstanceSettings? _cachedSettings;

    /// <summary>
    /// Initializes a new instance of the <see cref="InstanceSettingsService"/> class.
    /// </summary>
    /// <param name="contextFactory">The database context factory.</param>
    /// <param name="timeProvider">The time provider.</param>
    /// <param name="eventBus">Optional in-process event bus used to publish broadcast banner updates and subscribe to cache invalidation events.</param>
    /// <param name="clusterCacheInvalidator">Optional cluster cache invalidator for cross-node settings eviction.</param>
    /// <param name="nodeTopology">Optional active node topology used to suppress self-origin invalidation events.</param>
    public InstanceSettingsService(
        IDbContextFactory<StreamActionsDbContext> contextFactory,
        TimeProvider timeProvider,
        IEventBus? eventBus = null,
        IClusterCacheInvalidator? clusterCacheInvalidator = null,
        INodeTopology? nodeTopology = null)
    {
        ArgumentNullException.ThrowIfNull(contextFactory);
        ArgumentNullException.ThrowIfNull(timeProvider);

        this._contextFactory = contextFactory;
        this._timeProvider = timeProvider;
        this._eventBus = eventBus;
        this._clusterCacheInvalidator = clusterCacheInvalidator;
        this._nodeTopology = nodeTopology;
        this._cacheInvalidationSubscription = eventBus?.Subscribe<CacheTagInvalidatedEvent>(this.OnCacheTagInvalidatedAsync);
    }

    /// <inheritdoc/>
    public event EventHandler<InstanceSettingsChangedEventArgs>? SettingsChanged;

    /// <inheritdoc/>
    public async ValueTask<InstanceSettings> GetAsync(CancellationToken cancellationToken = default)
    {
        InstanceSettings? cached = Volatile.Read(ref this._cachedSettings);
        if (cached is not null)
        {
            return cached;
        }

        await this._gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            cached = Volatile.Read(ref this._cachedSettings);
            if (cached is not null)
            {
                return cached;
            }

            StreamActionsDbContext dbContext = await this._contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
            await using (dbContext.ConfigureAwait(false))
            {
                InstanceSettings? existing = await dbContext.InstanceSettings
                    .OrderBy(static x => x.Id)
                    .FirstOrDefaultAsync(cancellationToken)
                    .ConfigureAwait(false);

                if (existing is null)
                {
                    existing = new InstanceSettings
                    {
                        Id = Guid.CreateVersion7(),
                        AnonymousInstallId = Guid.NewGuid(),
                        BackupIntervalHours = 24,
                        MaxBackupFiles = 7,
                        InstanceName = AuthPolicyParser.DefaultInstanceName,
                        TotpIssuerName = AuthPolicyParser.DefaultInstanceName,
                        InstanceOAuthAppPolicy = "instance_default",
                        InstanceBotAccountPolicy = "instance_default",
                        StepUpSudoPolicy = StepUpSudoPolicy.Required,
                        MaxGlobalClearScriptRamBytes = null,
                        MaxGlobalClearScriptRamPercent = 25,
                        ClearScriptMemoryPressureHighWatermarkPercent = 85,
                        UpdatedAtUtc = this._timeProvider.GetUtcNow(),
                    };

                    _ = dbContext.InstanceSettings.Add(existing);
                    _ = await dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
                }
                else
                {
                    NormalizeDefaults(existing);
                }

                this._cachedSettings = existing;
                return existing;
            }
        }
        finally
        {
            _ = this._gate.Release();
        }
    }

    /// <inheritdoc/>
    public async ValueTask UpdateAsync(InstanceSettings settings, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(settings);
        if (settings.MaxVerifierTokenLifetimeDays is < VerifierTokenService.MinMaxLifetimeDays or > VerifierTokenService.MaxAllowedLifetimeDays)
        {
            throw new ArgumentOutOfRangeException(
                nameof(settings),
                settings.MaxVerifierTokenLifetimeDays,
                $"MaxVerifierTokenLifetimeDays must be between {VerifierTokenService.MinMaxLifetimeDays} and {VerifierTokenService.MaxAllowedLifetimeDays} days.");
        }

        bool broadcastChanged = false;

        await this._gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            NormalizeDefaults(settings);
            settings.UpdatedAtUtc = this._timeProvider.GetUtcNow();

            StreamActionsDbContext dbContext = await this._contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
            await using (dbContext.ConfigureAwait(false))
            {
                var existingBroadcast = await dbContext.InstanceSettings
                    .Where(x => x.Id == settings.Id)
                    .Select(static x => new
                    {
                        x.BroadcastMessage,
                        x.BroadcastSeverity,
                        x.BroadcastExpiresAtUtc,
                    })
                    .FirstOrDefaultAsync(cancellationToken)
                    .ConfigureAwait(false);

                if (existingBroadcast is not null)
                {
                    broadcastChanged = !string.Equals(existingBroadcast.BroadcastMessage, settings.BroadcastMessage, StringComparison.Ordinal)
                        || existingBroadcast.BroadcastSeverity != settings.BroadcastSeverity
                        || existingBroadcast.BroadcastExpiresAtUtc != settings.BroadcastExpiresAtUtc;
                    _ = dbContext.InstanceSettings.Update(settings);
                }
                else
                {
                    if (settings.Id == Guid.Empty)
                    {
                        settings.Id = Guid.CreateVersion7();
                    }

                    broadcastChanged = !string.IsNullOrWhiteSpace(settings.BroadcastMessage)
                        || settings.BroadcastSeverity != InstanceBroadcastSeverity.Info
                        || settings.BroadcastExpiresAtUtc is not null;
                    _ = dbContext.InstanceSettings.Add(settings);
                }

                _ = await dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
                this._cachedSettings = settings;
            }
        }
        finally
        {
            _ = this._gate.Release();
        }

        this.SettingsChanged?.Invoke(this, new InstanceSettingsChangedEventArgs(settings));

        if (this._clusterCacheInvalidator is not null)
        {
            await this._clusterCacheInvalidator.InvalidateTagAsync(CacheTag, cancellationToken).ConfigureAwait(false);
        }

        if (broadcastChanged && this._eventBus is not null)
        {
            await this._eventBus.PublishAsync(
                new InstanceBroadcastUpdatedEvent(
                    settings.BroadcastMessage,
                    settings.BroadcastSeverity,
                    settings.BroadcastExpiresAtUtc,
                    settings.UpdatedAtUtc),
                cancellationToken).ConfigureAwait(false);
        }
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        this._cacheInvalidationSubscription?.Dispose();
        this._gate.Dispose();
    }

    /// <summary>
    /// Clears the locally cached <see cref="InstanceSettings"/> snapshot when a peer node invalidates <see cref="CacheTag"/>,
    /// reloading and raising <see cref="SettingsChanged"/> when subscribers are attached.
    /// </summary>
    /// <param name="evt">The cluster cache tag invalidation event.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous invalidation handling.</returns>
    private async ValueTask OnCacheTagInvalidatedAsync(CacheTagInvalidatedEvent evt, CancellationToken cancellationToken)
    {
        if (!string.Equals(evt.Tag, CacheTag, StringComparison.Ordinal)
            || (this._nodeTopology is not null
                && string.Equals(evt.OriginInstanceId, this._nodeTopology.InstanceId, StringComparison.Ordinal)))
        {
            return;
        }

        _ = Interlocked.Exchange(ref this._cachedSettings, null);

        if (this.SettingsChanged is null)
        {
            return;
        }

        try
        {
            InstanceSettings reloaded = await this.GetAsync(cancellationToken).ConfigureAwait(false);
            this.SettingsChanged?.Invoke(this, new InstanceSettingsChangedEventArgs(reloaded));
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Expected during host shutdown.
        }
        catch (ObjectDisposedException)
        {
            // Expected if the service was disposed concurrently with an incoming invalidation event.
        }
    }

    /// <summary>
    /// Normalizes branding defaults and clamps ClearScript global memory caps/thresholds into valid ranges.
    /// </summary>
    /// <param name="settings">The instance settings entity to normalize.</param>
    private static void NormalizeDefaults(InstanceSettings settings)
    {
        settings.InstanceName = AuthPolicyParser.ResolveInstanceName(settings);
        settings.TotpIssuerName = AuthPolicyParser.ResolveTotpIssuerName(settings);
        settings.DefaultUiCulture = string.IsNullOrWhiteSpace(settings.DefaultUiCulture)
            ? "en-US"
            : settings.DefaultUiCulture.Trim();
        settings.BroadcastMessage = string.IsNullOrWhiteSpace(settings.BroadcastMessage)
            ? null
            : settings.BroadcastMessage.Trim();
        settings.DismissedUnsignedPluginFingerprint = string.IsNullOrWhiteSpace(settings.DismissedUnsignedPluginFingerprint)
            ? null
            : settings.DismissedUnsignedPluginFingerprint.Trim();
        settings.DpapiRootKeyBackupFingerprint = string.IsNullOrWhiteSpace(settings.DpapiRootKeyBackupFingerprint)
            ? null
            : settings.DpapiRootKeyBackupFingerprint.Trim();
        settings.MaxGlobalClearScriptRamBytes = settings.MaxGlobalClearScriptRamBytes is > 0
            ? settings.MaxGlobalClearScriptRamBytes
            : null;
        settings.MaxGlobalClearScriptRamPercent = Math.Clamp(settings.MaxGlobalClearScriptRamPercent, 1, 90);
        settings.ClearScriptMemoryPressureHighWatermarkPercent = Math.Clamp(settings.ClearScriptMemoryPressureHighWatermarkPercent, 50, 95);
        if (settings.PluginUpdateScanIntervalMinutes <= 0)
        {
            settings.PluginUpdateScanIntervalMinutes = 360;
        }

        settings.AppUpdateScanIntervalMinutes = settings.AppUpdateScanIntervalMinutes <= 0
            ? InstanceSettings.DefaultAppUpdateScanIntervalMinutes
            : Math.Clamp(
                settings.AppUpdateScanIntervalMinutes,
                InstanceSettings.MinAppUpdateScanIntervalMinutes,
                InstanceSettings.MaxAppUpdateScanIntervalMinutes);

        string? trimmedWebhookUrl = settings.PublicWebhookBaseUrl?.Trim().TrimEnd('/');
        settings.PublicWebhookBaseUrl = string.IsNullOrWhiteSpace(trimmedWebhookUrl)
            ? null
            : trimmedWebhookUrl;

        settings.PlatformShardingWorkspaceThreshold = settings.PlatformShardingWorkspaceThreshold <= 0
            ? 2
            : Math.Clamp(settings.PlatformShardingWorkspaceThreshold, 1, 1000);

        settings.TwitchEventSubTransportMode = settings.TwitchEventSubTransportMode?.Trim() switch
        {
            string mode when string.Equals(mode, "Auto", StringComparison.OrdinalIgnoreCase) => "Auto",
            string mode when string.Equals(mode, "WebSocket", StringComparison.OrdinalIgnoreCase) => "WebSocket",
            string mode when string.Equals(mode, "Webhook", StringComparison.OrdinalIgnoreCase) => "Webhook",
            string mode when string.Equals(mode, "ConduitWebSocket", StringComparison.OrdinalIgnoreCase) => "ConduitWebSocket",
            string mode when string.Equals(mode, "ConduitWebhook", StringComparison.OrdinalIgnoreCase) => "ConduitWebhook",
            _ => "Auto",
        };

        if (settings.MaxVerifierTokenLifetimeDays.HasValue)
        {
            settings.MaxVerifierTokenLifetimeDays = Math.Clamp(
                settings.MaxVerifierTokenLifetimeDays.Value,
                VerifierTokenService.MinMaxLifetimeDays,
                VerifierTokenService.MaxAllowedLifetimeDays);
        }

        settings.MaxBackupFiles = Math.Max(1, settings.MaxBackupFiles);
        settings.MaxConcurrentGlobalBackups = Math.Clamp(settings.MaxConcurrentGlobalBackups, 1, 16);
        settings.MaxQueuedGlobalBackups = Math.Clamp(settings.MaxQueuedGlobalBackups, 1, 128);
        settings.MaxGlobalBackupStorageBytes = Math.Max(
            InstanceSettings.MinMaxGlobalBackupStorageBytes,
            settings.MaxGlobalBackupStorageBytes);
        settings.WorkspaceBackupJobTimeoutMinutes = Math.Clamp(settings.WorkspaceBackupJobTimeoutMinutes, 1, 120);
        settings.MaxDatabaseBackupStorageBytes = Math.Max(
            InstanceSettings.MinMaxDatabaseBackupStorageBytes,
            settings.MaxDatabaseBackupStorageBytes);
        settings.AuditLogRetentionDays = Math.Clamp(settings.AuditLogRetentionDays, 7, 3650);
        settings.AccountLockoutThreshold = Math.Clamp(settings.AccountLockoutThreshold, 3, 20);
        settings.AccountLockoutBaseSeconds = Math.Clamp(settings.AccountLockoutBaseSeconds, 10, 3600);
        settings.AccountLockoutMaxSeconds = Math.Clamp(
            settings.AccountLockoutMaxSeconds,
            Math.Max(60, settings.AccountLockoutBaseSeconds),
            86400);
        settings.AccountLockoutFailureWindowMinutes = Math.Clamp(settings.AccountLockoutFailureWindowMinutes, 15, 10080);
    }
}
