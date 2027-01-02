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

namespace StreamActions.Abstractions.Permissions;

/// <summary>
/// Defines Tier 1 global resource consumption quotas applied to a workspace across Action Block flows and ClearScript V8 isolates.
/// </summary>
/// <param name="MaxClearScriptTotalRamBytes">
/// The maximum combined V8 heap memory in bytes across all loaded ClearScript script isolates for the workspace, or <see langword="null"/> when inheriting the baseline quota.
/// </param>
/// <param name="MaxActionBlocksPerFlow">
/// The maximum number of Action Blocks allowed per Task and per root flow execution, or <see langword="null"/> when inheriting the baseline quota.
/// </param>
/// <param name="MaxActionBlockFlowRuntimeSeconds">
/// The maximum wall-clock execution time in seconds for a single root Action Block flow, or <see langword="null"/> when inheriting the baseline quota.
/// </param>
/// <param name="MaxClearScriptBurstRamBytes">
/// The optional transient burst V8 heap allowance in bytes permitted above <see cref="MaxClearScriptTotalRamBytes"/> during active execution before post-run garbage collection, or <see langword="null"/> when inheriting the baseline quota.
/// </param>
/// <param name="MaxMediaFileSizeBytes">
/// The maximum size in bytes allowed for a single uploaded workspace media asset, or <see langword="null"/> when inheriting the baseline quota.
/// </param>
/// <param name="MaxWorkspaceMediaStorageBytes">
/// The maximum total media storage in bytes allowed across all media assets in a workspace, or <see langword="null"/> when inheriting the baseline quota.
/// </param>
/// <param name="MaxOverlaysPerWorkspace">
/// The maximum number of overlays allowed in a workspace, or <see langword="null"/> when inheriting the baseline quota.
/// </param>
/// <param name="MaxComponentsPerOverlay">
/// The maximum number of components allowed per overlay, or <see langword="null"/> when inheriting the baseline quota.
/// </param>
/// <param name="MaxQueuedAnnouncementsPerWorkspace">
/// The maximum number of queued announcements allowed per workspace, or <see langword="null"/> when inheriting the baseline quota.
/// </param>
/// <param name="MaxDiscordRestRequestsPerMinute">
/// The maximum number of Discord REST API requests allowed per workspace per minute, or <see langword="null"/> when inheriting the baseline quota.
/// </param>
/// <param name="MaxDiscordCachedMessages">
/// The maximum number of Discord messages cached in memory per workspace, or <see langword="null"/> when inheriting the baseline quota.
/// </param>
/// <param name="DiscordMessageCacheTtlSeconds">
/// The maximum time-to-live in seconds for cached Discord messages, or <see langword="null"/> when inheriting the baseline quota.
/// </param>
/// <param name="WorkspaceBackupCooldownMinutes">
/// The minimum cooldown in minutes between completed workspace backup jobs, or <see langword="null"/> when inheriting the baseline quota.
/// </param>
/// <param name="MaxReadyBackupsPerWorkspace">
/// The maximum number of ready workspace backup archives retained simultaneously per workspace, or <see langword="null"/> when inheriting the baseline quota.
/// </param>
/// <param name="MaxWorkspaceBackupStorageBytes">
/// The maximum total storage in bytes consumed by ready workspace backup archives per workspace, or <see langword="null"/> when inheriting the baseline quota.
/// </param>
/// <param name="WorkspaceBackupRetentionHours">
/// The retention period in hours before ready workspace backup archives expire, or <see langword="null"/> when inheriting the baseline quota.
/// </param>
/// <param name="MaxKeyValueEntries">
/// The maximum number of key-value datastore entries permitted per workspace, or <see langword="null"/> when inheriting the baseline quota.
/// </param>
/// <param name="MaxKeyValueBytes">
/// The maximum serialized byte size allowed per workspace key-value datastore entry, or <see langword="null"/> when inheriting the baseline quota.
/// </param>
public sealed record WorkspaceResourceQuotas(
    long? MaxClearScriptTotalRamBytes = null,
    int? MaxActionBlocksPerFlow = null,
    int? MaxActionBlockFlowRuntimeSeconds = null,
    long? MaxClearScriptBurstRamBytes = null,
    long? MaxMediaFileSizeBytes = null,
    long? MaxWorkspaceMediaStorageBytes = null,
    int? MaxOverlaysPerWorkspace = null,
    int? MaxComponentsPerOverlay = null,
    int? MaxQueuedAnnouncementsPerWorkspace = null,
    int? MaxDiscordRestRequestsPerMinute = null,
    int? MaxDiscordCachedMessages = null,
    int? DiscordMessageCacheTtlSeconds = null,
    int? WorkspaceBackupCooldownMinutes = null,
    int? MaxReadyBackupsPerWorkspace = null,
    long? MaxWorkspaceBackupStorageBytes = null,
    int? WorkspaceBackupRetentionHours = null,
    int? MaxKeyValueEntries = null,
    int? MaxKeyValueBytes = null)
{
    /// <summary>
    /// Default ClearScript V8 total workspace RAM quota in bytes (16 MB).
    /// </summary>
    public const long DefaultMaxClearScriptTotalRamBytes = 16L * 1024L * 1024L;

    /// <summary>
    /// Default ClearScript V8 transient burst workspace RAM allowance in bytes (8 MB).
    /// </summary>
    public const long DefaultMaxClearScriptBurstRamBytes = 8L * 1024L * 1024L;

    /// <summary>
    /// Default maximum number of Action Blocks allowed per flow (25 blocks).
    /// </summary>
    public const int DefaultMaxActionBlocksPerFlow = 25;

    /// <summary>
    /// Default maximum runtime in seconds for a root Action Block flow (15 seconds).
    /// </summary>
    public const int DefaultMaxActionBlockFlowRuntimeSeconds = 15;

    /// <summary>
    /// Default maximum size in bytes for a single uploaded workspace media file (15 MiB).
    /// </summary>
    public const long DefaultMaxMediaFileSizeBytes = 15L * 1024L * 1024L;

    /// <summary>
    /// Default maximum total media storage quota per workspace in bytes (250 MiB).
    /// </summary>
    public const long DefaultMaxWorkspaceMediaStorageBytes = 250L * 1024L * 1024L;

    /// <summary>
    /// Default maximum number of overlays permitted per workspace (25 overlays).
    /// </summary>
    public const int DefaultMaxOverlaysPerWorkspace = 25;

    /// <summary>
    /// Default maximum number of components permitted per overlay (100 components).
    /// </summary>
    public const int DefaultMaxComponentsPerOverlay = 100;

    /// <summary>
    /// Default maximum number of queued announcements permitted per workspace (250 items).
    /// </summary>
    public const int DefaultMaxQueuedAnnouncementsPerWorkspace = 250;

    /// <summary>
    /// Default maximum number of Discord REST API requests permitted per workspace per minute (120 requests).
    /// </summary>
    public const int DefaultMaxDiscordRestRequestsPerMinute = 120;

    /// <summary>
    /// Default maximum number of Discord messages cached in memory per workspace (1,000 messages).
    /// </summary>
    public const int DefaultMaxDiscordCachedMessages = 1000;

    /// <summary>
    /// Default maximum time-to-live in seconds for cached Discord messages (3,600 seconds).
    /// </summary>
    public const int DefaultDiscordMessageCacheTtlSeconds = 3600;

    /// <summary>
    /// Default minimum cooldown in minutes between workspace backup jobs (10 minutes).
    /// </summary>
    public const int DefaultWorkspaceBackupCooldownMinutes = 10;

    /// <summary>
    /// Default maximum number of ready backup archives retained per workspace (3 backups).
    /// </summary>
    public const int DefaultMaxReadyBackupsPerWorkspace = 3;

    /// <summary>
    /// Default maximum total storage in bytes for ready backup archives per workspace (512 MiB).
    /// </summary>
    public const long DefaultMaxWorkspaceBackupStorageBytes = 512L * 1024L * 1024L;

    /// <summary>
    /// Default retention lifetime in hours for ready workspace backup archives (24 hours).
    /// </summary>
    public const int DefaultWorkspaceBackupRetentionHours = 24;

    /// <summary>
    /// Default maximum number of key-value datastore entries permitted per workspace (10,000 entries).
    /// </summary>
    public const int DefaultMaxKeyValueEntries = 10_000;

    /// <summary>
    /// Default maximum serialized size in bytes for a single workspace key-value entry (256 KiB).
    /// </summary>
    public const int DefaultMaxKeyValueBytes = 256 * 1024;

    /// <summary>
    /// Gets the seeded baseline resource quotas used by the <c>Default Workspace Plan</c> and as the fallback when no assigned global group specifies a positive limit.
    /// </summary>
    public static WorkspaceResourceQuotas DefaultBaseline { get; } = new(
        MaxClearScriptTotalRamBytes: DefaultMaxClearScriptTotalRamBytes,
        MaxActionBlocksPerFlow: DefaultMaxActionBlocksPerFlow,
        MaxActionBlockFlowRuntimeSeconds: DefaultMaxActionBlockFlowRuntimeSeconds,
        MaxClearScriptBurstRamBytes: DefaultMaxClearScriptBurstRamBytes,
        MaxMediaFileSizeBytes: DefaultMaxMediaFileSizeBytes,
        MaxWorkspaceMediaStorageBytes: DefaultMaxWorkspaceMediaStorageBytes,
        MaxOverlaysPerWorkspace: DefaultMaxOverlaysPerWorkspace,
        MaxComponentsPerOverlay: DefaultMaxComponentsPerOverlay,
        MaxQueuedAnnouncementsPerWorkspace: DefaultMaxQueuedAnnouncementsPerWorkspace,
        MaxDiscordRestRequestsPerMinute: DefaultMaxDiscordRestRequestsPerMinute,
        MaxDiscordCachedMessages: DefaultMaxDiscordCachedMessages,
        DiscordMessageCacheTtlSeconds: DefaultDiscordMessageCacheTtlSeconds,
        WorkspaceBackupCooldownMinutes: DefaultWorkspaceBackupCooldownMinutes,
        MaxReadyBackupsPerWorkspace: DefaultMaxReadyBackupsPerWorkspace,
        MaxWorkspaceBackupStorageBytes: DefaultMaxWorkspaceBackupStorageBytes,
        WorkspaceBackupRetentionHours: DefaultWorkspaceBackupRetentionHours,
        MaxKeyValueEntries: DefaultMaxKeyValueEntries,
        MaxKeyValueBytes: DefaultMaxKeyValueBytes);

    /// <summary>
    /// Gets the resolved ClearScript total RAM quota in bytes, falling back to <see cref="DefaultMaxClearScriptTotalRamBytes"/> when unset or non-positive.
    /// </summary>
    public long EffectiveMaxClearScriptTotalRamBytes =>
        this.MaxClearScriptTotalRamBytes is > 0 ? this.MaxClearScriptTotalRamBytes.Value : DefaultMaxClearScriptTotalRamBytes;

    /// <summary>
    /// Gets the resolved ClearScript transient burst RAM allowance in bytes, falling back to <see cref="DefaultMaxClearScriptBurstRamBytes"/> when unset or non-positive.
    /// </summary>
    public long EffectiveMaxClearScriptBurstRamBytes =>
        this.MaxClearScriptBurstRamBytes is > 0 ? this.MaxClearScriptBurstRamBytes.Value : DefaultMaxClearScriptBurstRamBytes;

    /// <summary>
    /// Gets the resolved Action Blocks per flow quota, falling back to <see cref="DefaultMaxActionBlocksPerFlow"/> when unset or non-positive.
    /// </summary>
    public int EffectiveMaxActionBlocksPerFlow =>
        this.MaxActionBlocksPerFlow is > 0 ? this.MaxActionBlocksPerFlow.Value : DefaultMaxActionBlocksPerFlow;

    /// <summary>
    /// Gets the resolved Action Block flow runtime ceiling in seconds, falling back to <see cref="DefaultMaxActionBlockFlowRuntimeSeconds"/> when unset or non-positive.
    /// </summary>
    public int EffectiveMaxActionBlockFlowRuntimeSeconds =>
        this.MaxActionBlockFlowRuntimeSeconds is > 0 ? this.MaxActionBlockFlowRuntimeSeconds.Value : DefaultMaxActionBlockFlowRuntimeSeconds;

    /// <summary>
    /// Gets the resolved single media file size quota in bytes, falling back to <see cref="DefaultMaxMediaFileSizeBytes"/> when unset or non-positive.
    /// </summary>
    public long EffectiveMaxMediaFileSizeBytes =>
        this.MaxMediaFileSizeBytes is > 0 ? this.MaxMediaFileSizeBytes.Value : DefaultMaxMediaFileSizeBytes;

    /// <summary>
    /// Gets the resolved total workspace media storage quota in bytes, falling back to <see cref="DefaultMaxWorkspaceMediaStorageBytes"/> when unset or non-positive.
    /// </summary>
    public long EffectiveMaxWorkspaceMediaStorageBytes =>
        this.MaxWorkspaceMediaStorageBytes is > 0 ? this.MaxWorkspaceMediaStorageBytes.Value : DefaultMaxWorkspaceMediaStorageBytes;

    /// <summary>
    /// Gets the resolved maximum overlays per workspace quota, falling back to <see cref="DefaultMaxOverlaysPerWorkspace"/> when unset or non-positive.
    /// </summary>
    public int EffectiveMaxOverlaysPerWorkspace =>
        this.MaxOverlaysPerWorkspace is > 0 ? this.MaxOverlaysPerWorkspace.Value : DefaultMaxOverlaysPerWorkspace;

    /// <summary>
    /// Gets the resolved maximum components per overlay quota, falling back to <see cref="DefaultMaxComponentsPerOverlay"/> when unset or non-positive.
    /// </summary>
    public int EffectiveMaxComponentsPerOverlay =>
        this.MaxComponentsPerOverlay is > 0 ? this.MaxComponentsPerOverlay.Value : DefaultMaxComponentsPerOverlay;

    /// <summary>
    /// Gets the resolved maximum queued announcements per workspace quota, falling back to <see cref="DefaultMaxQueuedAnnouncementsPerWorkspace"/> when unset or non-positive.
    /// </summary>
    public int EffectiveMaxQueuedAnnouncementsPerWorkspace =>
        this.MaxQueuedAnnouncementsPerWorkspace is > 0 ? this.MaxQueuedAnnouncementsPerWorkspace.Value : DefaultMaxQueuedAnnouncementsPerWorkspace;

    /// <summary>
    /// Gets the resolved maximum Discord REST API requests per minute quota, falling back to <see cref="DefaultMaxDiscordRestRequestsPerMinute"/> when unset or non-positive.
    /// </summary>
    public int EffectiveMaxDiscordRestRequestsPerMinute =>
        this.MaxDiscordRestRequestsPerMinute is > 0 ? this.MaxDiscordRestRequestsPerMinute.Value : DefaultMaxDiscordRestRequestsPerMinute;

    /// <summary>
    /// Gets the resolved maximum cached Discord messages per workspace quota, falling back to <see cref="DefaultMaxDiscordCachedMessages"/> when unset or non-positive.
    /// </summary>
    public int EffectiveMaxDiscordCachedMessages =>
        this.MaxDiscordCachedMessages is > 0 ? this.MaxDiscordCachedMessages.Value : DefaultMaxDiscordCachedMessages;

    /// <summary>
    /// Gets the resolved Discord message cache TTL in seconds, falling back to <see cref="DefaultDiscordMessageCacheTtlSeconds"/> when unset or non-positive.
    /// </summary>
    public int EffectiveDiscordMessageCacheTtlSeconds =>
        this.DiscordMessageCacheTtlSeconds is > 0 ? this.DiscordMessageCacheTtlSeconds.Value : DefaultDiscordMessageCacheTtlSeconds;

    /// <summary>
    /// Gets the resolved workspace backup cooldown in minutes, falling back to <see cref="DefaultWorkspaceBackupCooldownMinutes"/> when unset or non-positive.
    /// </summary>
    public int EffectiveWorkspaceBackupCooldownMinutes =>
        this.WorkspaceBackupCooldownMinutes is > 0 ? this.WorkspaceBackupCooldownMinutes.Value : DefaultWorkspaceBackupCooldownMinutes;

    /// <summary>
    /// Gets the resolved maximum ready backups per workspace quota, falling back to <see cref="DefaultMaxReadyBackupsPerWorkspace"/> when unset or non-positive.
    /// </summary>
    public int EffectiveMaxReadyBackupsPerWorkspace =>
        this.MaxReadyBackupsPerWorkspace is > 0 ? this.MaxReadyBackupsPerWorkspace.Value : DefaultMaxReadyBackupsPerWorkspace;

    /// <summary>
    /// Gets the resolved maximum total workspace backup storage quota in bytes, falling back to <see cref="DefaultMaxWorkspaceBackupStorageBytes"/> when unset or non-positive.
    /// </summary>
    public long EffectiveMaxWorkspaceBackupStorageBytes =>
        this.MaxWorkspaceBackupStorageBytes is > 0 ? this.MaxWorkspaceBackupStorageBytes.Value : DefaultMaxWorkspaceBackupStorageBytes;

    /// <summary>
    /// Gets the resolved workspace backup retention period in hours, falling back to <see cref="DefaultWorkspaceBackupRetentionHours"/> when unset or non-positive.
    /// </summary>
    public int EffectiveWorkspaceBackupRetentionHours =>
        this.WorkspaceBackupRetentionHours is > 0 ? this.WorkspaceBackupRetentionHours.Value : DefaultWorkspaceBackupRetentionHours;

    /// <summary>
    /// Gets the resolved maximum key-value datastore entries per workspace quota, falling back to <see cref="DefaultMaxKeyValueEntries"/> when unset or non-positive.
    /// </summary>
    public int EffectiveMaxKeyValueEntries =>
        this.MaxKeyValueEntries is > 0 ? this.MaxKeyValueEntries.Value : DefaultMaxKeyValueEntries;

    /// <summary>
    /// Gets the resolved maximum serialized byte size per workspace key-value entry, falling back to <see cref="DefaultMaxKeyValueBytes"/> when unset or non-positive.
    /// </summary>
    public int EffectiveMaxKeyValueBytes =>
        this.MaxKeyValueBytes is > 0 ? this.MaxKeyValueBytes.Value : DefaultMaxKeyValueBytes;

    /// <summary>
    /// Resolves effective workspace resource quotas using the most-permissive (<c>MAX</c>) non-null positive quota independently across all supplied quota sets, falling back to <see cref="DefaultBaseline"/>.
    /// </summary>
    /// <param name="quotas">The quota records from assigned Tier 1 global permission groups.</param>
    /// <returns>The resolved <see cref="WorkspaceResourceQuotas"/> with all fields populated.</returns>
    public static WorkspaceResourceQuotas ResolveEffective(IEnumerable<WorkspaceResourceQuotas> quotas)
    {
        ArgumentNullException.ThrowIfNull(quotas);

        long? maxRam = null;
        long? maxBurstRam = null;
        int? maxBlocks = null;
        int? maxRuntimeSeconds = null;
        long? maxMediaFileSize = null;
        long? maxWorkspaceMediaStorage = null;
        int? maxOverlays = null;
        int? maxComponents = null;
        int? maxQueuedAnnouncements = null;
        int? maxDiscordRestRequestsPerMinute = null;
        int? maxDiscordCachedMessages = null;
        int? discordMessageCacheTtlSeconds = null;
        int? workspaceBackupCooldownMinutes = null;
        int? maxReadyBackupsPerWorkspace = null;
        long? maxWorkspaceBackupStorageBytes = null;
        int? workspaceBackupRetentionHours = null;
        int? maxKeyValueEntries = null;
        int? maxKeyValueBytes = null;

        foreach (WorkspaceResourceQuotas quota in quotas)
        {
            if (quota is null)
            {
                continue;
            }

            if (quota.MaxClearScriptTotalRamBytes is > 0)
            {
                maxRam = maxRam.HasValue
                    ? Math.Max(maxRam.Value, quota.MaxClearScriptTotalRamBytes.Value)
                    : quota.MaxClearScriptTotalRamBytes.Value;
            }

            if (quota.MaxClearScriptBurstRamBytes is > 0)
            {
                maxBurstRam = maxBurstRam.HasValue
                    ? Math.Max(maxBurstRam.Value, quota.MaxClearScriptBurstRamBytes.Value)
                    : quota.MaxClearScriptBurstRamBytes.Value;
            }

            if (quota.MaxActionBlocksPerFlow is > 0)
            {
                maxBlocks = maxBlocks.HasValue
                    ? Math.Max(maxBlocks.Value, quota.MaxActionBlocksPerFlow.Value)
                    : quota.MaxActionBlocksPerFlow.Value;
            }

            if (quota.MaxActionBlockFlowRuntimeSeconds is > 0)
            {
                maxRuntimeSeconds = maxRuntimeSeconds.HasValue
                    ? Math.Max(maxRuntimeSeconds.Value, quota.MaxActionBlockFlowRuntimeSeconds.Value)
                    : quota.MaxActionBlockFlowRuntimeSeconds.Value;
            }

            if (quota.MaxMediaFileSizeBytes is > 0)
            {
                maxMediaFileSize = maxMediaFileSize.HasValue
                    ? Math.Max(maxMediaFileSize.Value, quota.MaxMediaFileSizeBytes.Value)
                    : quota.MaxMediaFileSizeBytes.Value;
            }

            if (quota.MaxWorkspaceMediaStorageBytes is > 0)
            {
                maxWorkspaceMediaStorage = maxWorkspaceMediaStorage.HasValue
                    ? Math.Max(maxWorkspaceMediaStorage.Value, quota.MaxWorkspaceMediaStorageBytes.Value)
                    : quota.MaxWorkspaceMediaStorageBytes.Value;
            }

            if (quota.MaxOverlaysPerWorkspace is > 0)
            {
                maxOverlays = maxOverlays.HasValue
                    ? Math.Max(maxOverlays.Value, quota.MaxOverlaysPerWorkspace.Value)
                    : quota.MaxOverlaysPerWorkspace.Value;
            }

            if (quota.MaxComponentsPerOverlay is > 0)
            {
                maxComponents = maxComponents.HasValue
                    ? Math.Max(maxComponents.Value, quota.MaxComponentsPerOverlay.Value)
                    : quota.MaxComponentsPerOverlay.Value;
            }

            if (quota.MaxQueuedAnnouncementsPerWorkspace is > 0)
            {
                maxQueuedAnnouncements = maxQueuedAnnouncements.HasValue
                    ? Math.Max(maxQueuedAnnouncements.Value, quota.MaxQueuedAnnouncementsPerWorkspace.Value)
                    : quota.MaxQueuedAnnouncementsPerWorkspace.Value;
            }

            if (quota.MaxDiscordRestRequestsPerMinute is > 0)
            {
                maxDiscordRestRequestsPerMinute = maxDiscordRestRequestsPerMinute.HasValue
                    ? Math.Max(maxDiscordRestRequestsPerMinute.Value, quota.MaxDiscordRestRequestsPerMinute.Value)
                    : quota.MaxDiscordRestRequestsPerMinute.Value;
            }

            if (quota.MaxDiscordCachedMessages is > 0)
            {
                maxDiscordCachedMessages = maxDiscordCachedMessages.HasValue
                    ? Math.Max(maxDiscordCachedMessages.Value, quota.MaxDiscordCachedMessages.Value)
                    : quota.MaxDiscordCachedMessages.Value;
            }

            if (quota.DiscordMessageCacheTtlSeconds is > 0)
            {
                discordMessageCacheTtlSeconds = discordMessageCacheTtlSeconds.HasValue
                    ? Math.Max(discordMessageCacheTtlSeconds.Value, quota.DiscordMessageCacheTtlSeconds.Value)
                    : quota.DiscordMessageCacheTtlSeconds.Value;
            }

            if (quota.WorkspaceBackupCooldownMinutes is > 0)
            {
                workspaceBackupCooldownMinutes = workspaceBackupCooldownMinutes.HasValue
                    ? Math.Max(workspaceBackupCooldownMinutes.Value, quota.WorkspaceBackupCooldownMinutes.Value)
                    : quota.WorkspaceBackupCooldownMinutes.Value;
            }

            if (quota.MaxReadyBackupsPerWorkspace is > 0)
            {
                maxReadyBackupsPerWorkspace = maxReadyBackupsPerWorkspace.HasValue
                    ? Math.Max(maxReadyBackupsPerWorkspace.Value, quota.MaxReadyBackupsPerWorkspace.Value)
                    : quota.MaxReadyBackupsPerWorkspace.Value;
            }

            if (quota.MaxWorkspaceBackupStorageBytes is > 0)
            {
                maxWorkspaceBackupStorageBytes = maxWorkspaceBackupStorageBytes.HasValue
                    ? Math.Max(maxWorkspaceBackupStorageBytes.Value, quota.MaxWorkspaceBackupStorageBytes.Value)
                    : quota.MaxWorkspaceBackupStorageBytes.Value;
            }

            if (quota.WorkspaceBackupRetentionHours is > 0)
            {
                workspaceBackupRetentionHours = workspaceBackupRetentionHours.HasValue
                    ? Math.Max(workspaceBackupRetentionHours.Value, quota.WorkspaceBackupRetentionHours.Value)
                    : quota.WorkspaceBackupRetentionHours.Value;
            }

            if (quota.MaxKeyValueEntries is > 0)
            {
                maxKeyValueEntries = maxKeyValueEntries.HasValue
                    ? Math.Max(maxKeyValueEntries.Value, quota.MaxKeyValueEntries.Value)
                    : quota.MaxKeyValueEntries.Value;
            }

            if (quota.MaxKeyValueBytes is > 0)
            {
                maxKeyValueBytes = maxKeyValueBytes.HasValue
                    ? Math.Max(maxKeyValueBytes.Value, quota.MaxKeyValueBytes.Value)
                    : quota.MaxKeyValueBytes.Value;
            }
        }

        return new WorkspaceResourceQuotas(
            MaxClearScriptTotalRamBytes: maxRam ?? DefaultMaxClearScriptTotalRamBytes,
            MaxActionBlocksPerFlow: maxBlocks ?? DefaultMaxActionBlocksPerFlow,
            MaxActionBlockFlowRuntimeSeconds: maxRuntimeSeconds ?? DefaultMaxActionBlockFlowRuntimeSeconds,
            MaxClearScriptBurstRamBytes: maxBurstRam ?? DefaultMaxClearScriptBurstRamBytes,
            MaxMediaFileSizeBytes: maxMediaFileSize ?? DefaultMaxMediaFileSizeBytes,
            MaxWorkspaceMediaStorageBytes: maxWorkspaceMediaStorage ?? DefaultMaxWorkspaceMediaStorageBytes,
            MaxOverlaysPerWorkspace: maxOverlays ?? DefaultMaxOverlaysPerWorkspace,
            MaxComponentsPerOverlay: maxComponents ?? DefaultMaxComponentsPerOverlay,
            MaxQueuedAnnouncementsPerWorkspace: maxQueuedAnnouncements ?? DefaultMaxQueuedAnnouncementsPerWorkspace,
            MaxDiscordRestRequestsPerMinute: maxDiscordRestRequestsPerMinute ?? DefaultMaxDiscordRestRequestsPerMinute,
            MaxDiscordCachedMessages: maxDiscordCachedMessages ?? DefaultMaxDiscordCachedMessages,
            DiscordMessageCacheTtlSeconds: discordMessageCacheTtlSeconds ?? DefaultDiscordMessageCacheTtlSeconds,
            WorkspaceBackupCooldownMinutes: workspaceBackupCooldownMinutes ?? DefaultWorkspaceBackupCooldownMinutes,
            MaxReadyBackupsPerWorkspace: maxReadyBackupsPerWorkspace ?? DefaultMaxReadyBackupsPerWorkspace,
            MaxWorkspaceBackupStorageBytes: maxWorkspaceBackupStorageBytes ?? DefaultMaxWorkspaceBackupStorageBytes,
            WorkspaceBackupRetentionHours: workspaceBackupRetentionHours ?? DefaultWorkspaceBackupRetentionHours,
            MaxKeyValueEntries: maxKeyValueEntries ?? DefaultMaxKeyValueEntries,
            MaxKeyValueBytes: maxKeyValueBytes ?? DefaultMaxKeyValueBytes);
    }
}

