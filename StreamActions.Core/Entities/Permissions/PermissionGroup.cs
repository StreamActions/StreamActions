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

using StreamActions.Core.Entities.Workspaces;

namespace StreamActions.Core.Entities.Permissions;

/// <summary>
/// Represents a global or workspace-scoped permission group.
/// </summary>
public sealed class PermissionGroup
{
    /// <summary>
    /// Gets or sets the unique permission group identifier.
    /// </summary>
    public Guid Id { get; set; }

    /// <summary>
    /// Gets or sets the optional <see cref="Workspace"/> identifier; <see langword="null"/> indicates a global group.
    /// </summary>
    public Guid? WorkspaceId { get; set; }

    /// <summary>
    /// Gets or sets the group display name.
    /// </summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the optional platform designation mapped to this group (for example, moderator or VIP).
    /// </summary>
    public string? MappedPlatformDesignation { get; set; }

    /// <summary>
    /// Gets or sets the optional OIDC group claim value mapped to this group.
    /// </summary>
    public string? MappedOidcGroupClaim { get; set; }

    /// <summary>
    /// Gets or sets the optional Tier 1 ClearScript V8 total heap quota in bytes for workspaces assigned to this global group.
    /// </summary>
    public long? MaxClearScriptTotalRamBytes { get; set; }

    /// <summary>
    /// Gets or sets the optional Tier 1 ClearScript V8 transient burst heap allowance in bytes permitted above <see cref="MaxClearScriptTotalRamBytes"/> during active execution.
    /// </summary>
    public long? MaxClearScriptBurstRamBytes { get; set; }

    /// <summary>
    /// Gets or sets the optional Tier 1 maximum Action Blocks per flow quota for workspaces assigned to this global group.
    /// </summary>
    public int? MaxActionBlocksPerFlow { get; set; }

    /// <summary>
    /// Gets or sets the optional Tier 1 maximum runtime in seconds per Action Block flow for workspaces assigned to this global group.
    /// </summary>
    public int? MaxActionBlockFlowRuntimeSeconds { get; set; }

    /// <summary>
    /// Gets or sets the optional Tier 1 maximum single media file size in bytes for workspaces assigned to this global group.
    /// </summary>
    public long? MaxMediaFileSizeBytes { get; set; }

    /// <summary>
    /// Gets or sets the optional Tier 1 maximum total workspace media storage in bytes for workspaces assigned to this global group.
    /// </summary>
    public long? MaxWorkspaceMediaStorageBytes { get; set; }

    /// <summary>
    /// Gets or sets the optional Tier 1 maximum number of overlays per workspace for workspaces assigned to this global group.
    /// </summary>
    public int? MaxOverlaysPerWorkspace { get; set; }

    /// <summary>
    /// Gets or sets the optional Tier 1 maximum number of components per overlay for workspaces assigned to this global group.
    /// </summary>
    public int? MaxComponentsPerOverlay { get; set; }

    /// <summary>
    /// Gets or sets the optional Tier 1 maximum number of queued announcements per workspace for workspaces assigned to this global group.
    /// </summary>
    public int? MaxQueuedAnnouncementsPerWorkspace { get; set; }

    /// <summary>
    /// Gets or sets the optional Tier 1 minimum cooldown in minutes between workspace backup jobs for workspaces assigned to this global group.
    /// </summary>
    public int? WorkspaceBackupCooldownMinutes { get; set; }

    /// <summary>
    /// Gets or sets the optional Tier 1 maximum number of ready workspace backup archives retained per workspace for workspaces assigned to this global group.
    /// </summary>
    public int? MaxReadyBackupsPerWorkspace { get; set; }

    /// <summary>
    /// Gets or sets the optional Tier 1 maximum total storage in bytes consumed by ready backup archives per workspace for workspaces assigned to this global group.
    /// </summary>
    public long? MaxWorkspaceBackupStorageBytes { get; set; }

    /// <summary>
    /// Gets or sets the optional Tier 1 retention lifetime in hours for ready workspace backup archives for workspaces assigned to this global group.
    /// </summary>
    public int? WorkspaceBackupRetentionHours { get; set; }

    /// <summary>
    /// Gets or sets the optional Tier 1 maximum number of key-value datastore entries permitted per workspace for workspaces assigned to this global group.
    /// </summary>
    public int? MaxKeyValueEntries { get; set; }

    /// <summary>
    /// Gets or sets the optional Tier 1 maximum serialized byte size allowed per workspace key-value entry for workspaces assigned to this global group.
    /// </summary>
    public int? MaxKeyValueBytes { get; set; }
}
