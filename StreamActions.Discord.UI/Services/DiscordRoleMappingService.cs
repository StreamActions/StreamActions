/*
 * This file is part of StreamActions.
 * Copyright © 2019-2027 StreamActions Team (streamactions.github.io)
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

using StreamActions.Abstractions.Permissions;
using StreamActions.Abstractions.Platforms;
using StreamActions.Abstractions.Storage;
using StreamActions.Discord.Models;
using StreamActions.Discord.Permissions;
using StreamActions.Discord.UI.Abstractions;
using System.Text.Json;

namespace StreamActions.Discord.UI.Services;

/// <summary>
/// Maps Discord guild role IDs and permission bitfields (<see cref="DiscordPermissions.Administrator"/>,
/// <see cref="DiscordPermissions.ManageGuild"/>, <see cref="DiscordPermissions.ModerateMembers"/>) onto
/// <see cref="PlatformUserDesignations"/>, persists mapped rosters via <see cref="IPlatformRoleRosterSync"/>,
/// and validates role hierarchy safety via <see cref="DiscordRoleHierarchy"/>.
/// </summary>
public sealed class DiscordRoleMappingService
{
    #region Private Constants

    /// <summary>
    /// Key-value table storing Discord role mapping configurations.
    /// </summary>
    private const string _settingsTable = "discord_settings";

    /// <summary>
    /// Key-value section storing Discord role mapping configurations.
    /// </summary>
    private const string _rolesSection = "roles";

    /// <summary>
    /// Key-value variable storing serialized <see cref="DiscordRoleMappingConfig"/>.
    /// </summary>
    private const string _mappingConfigVariable = "mapping_config";

    /// <summary>
    /// Canonical lowercase platform identifier for Discord.
    /// </summary>
    private const string _discordPlatformId = "discord";

    /// <summary>
    /// Cached JSON serializer options.
    /// </summary>
    private static readonly JsonSerializerOptions _jsonOptions = new(JsonSerializerDefaults.Web);

    #endregion Private Constants

    #region Private Fields

    /// <summary>
    /// Workspace key-value store persisting role mapping configuration.
    /// </summary>
    private readonly IWorkspaceKeyValueStore _kvStore;

    /// <summary>
    /// Platform role roster synchronization bridge.
    /// </summary>
    private readonly IPlatformRoleRosterSync _rosterSync;

    #endregion Private Fields

    #region Public Constructors

    /// <summary>
    /// Initializes a new instance of the <see cref="DiscordRoleMappingService"/> class.
    /// </summary>
    /// <param name="kvStore">The workspace key-value store.</param>
    /// <param name="rosterSync">The platform role roster synchronization service.</param>
    public DiscordRoleMappingService(
        IWorkspaceKeyValueStore kvStore,
        IPlatformRoleRosterSync rosterSync)
    {
        ArgumentNullException.ThrowIfNull(kvStore);
        ArgumentNullException.ThrowIfNull(rosterSync);

        this._kvStore = kvStore;
        this._rosterSync = rosterSync;
    }

    #endregion Public Constructors

    #region Public Methods

    /// <summary>
    /// Loads the configured <see cref="DiscordRoleMappingConfig"/> for <paramref name="workspaceId"/>.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The persisted <see cref="DiscordRoleMappingConfig"/>, or a default configuration.</returns>
    public async ValueTask<DiscordRoleMappingConfig> GetConfigAsync(
        Guid workspaceId,
        CancellationToken cancellationToken = default)
    {
        string? json = await this._kvStore
            .GetStringAsync(workspaceId, _settingsTable, _rolesSection, _mappingConfigVariable, ct: cancellationToken)
            .ConfigureAwait(false);

        if (string.IsNullOrWhiteSpace(json))
        {
            return new DiscordRoleMappingConfig([]);
        }

        DiscordRoleMappingConfig? parsed = JsonSerializer.Deserialize<DiscordRoleMappingConfig>(json, _jsonOptions);
        return parsed ?? new DiscordRoleMappingConfig([]);
    }

    /// <summary>
    /// Persists <paramref name="config"/> for <paramref name="workspaceId"/>.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="config">The role mapping configuration to save.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous operation.</returns>
    public ValueTask SaveConfigAsync(
        Guid workspaceId,
        DiscordRoleMappingConfig config,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(config);
        string json = JsonSerializer.Serialize(config, _jsonOptions);
        return this._kvStore.SetAsync(workspaceId, _settingsTable, _rolesSection, _mappingConfigVariable, json, cancellationToken);
    }

    /// <summary>
    /// Computes effective <see cref="PlatformUserDesignations"/> from Discord guild role IDs, permission bitfields,
    /// and guild ownership status.
    /// </summary>
    /// <param name="config">The workspace role mapping configuration.</param>
    /// <param name="memberRoleIds">The Discord role snowflake IDs held by the member.</param>
    /// <param name="memberPermissions">The effective Discord permissions bitmask held by the member.</param>
    /// <param name="isGuildOwner">Whether the member is the guild owner.</param>
    /// <returns>The mapped <see cref="PlatformUserDesignations"/> flags.</returns>
    public static PlatformUserDesignations MapToDesignations(
        DiscordRoleMappingConfig config,
        IReadOnlyCollection<string>? memberRoleIds,
        DiscordPermissions memberPermissions,
        bool isGuildOwner = false)
    {
        ArgumentNullException.ThrowIfNull(config);

        PlatformUserDesignations designations = PlatformUserDesignations.None;

        if (isGuildOwner || (config.MapAdminToBroadcaster && (memberPermissions & DiscordPermissions.Administrator) != 0))
        {
            designations |= PlatformUserDesignations.Broadcaster | PlatformUserDesignations.Moderator;
        }

        if (config.MapModPermissionsToModerator
            && (memberPermissions & (DiscordPermissions.ManageGuild | DiscordPermissions.ModerateMembers)) != 0)
        {
            designations |= PlatformUserDesignations.Moderator;
        }

        if (memberRoleIds is { Count: > 0 } && config.RoleMappings is { Count: > 0 })
        {
            HashSet<string> heldRoles = new(memberRoleIds, StringComparer.Ordinal);
            foreach (DiscordRoleMappingEntry entry in config.RoleMappings)
            {
                if (!string.IsNullOrWhiteSpace(entry.DiscordRoleId) && heldRoles.Contains(entry.DiscordRoleId.Trim()))
                {
                    designations |= entry.MappedDesignations;
                }
            }
        }

        return designations;
    }

    /// <summary>
    /// Computes effective Discord permissions from a member's assigned <paramref name="memberRoleIds"/> and guild <paramref name="guildRoles"/>.
    /// </summary>
    /// <param name="guildRoles">All roles defined in the guild.</param>
    /// <param name="memberRoleIds">The role IDs assigned to the member.</param>
    /// <returns>The combined <see cref="DiscordPermissions"/> bitmask.</returns>
    public static DiscordPermissions ComputeGuildPermissions(
        IEnumerable<DiscordRole> guildRoles,
        IEnumerable<string>? memberRoleIds)
    {
        ArgumentNullException.ThrowIfNull(guildRoles);

        HashSet<string> heldRoles = memberRoleIds is null
            ? new(StringComparer.Ordinal)
            : new(memberRoleIds, StringComparer.Ordinal);

        DiscordPermissions combined = DiscordPermissions.None;
        foreach (DiscordRole role in guildRoles)
        {
            if (role.Id is not null && (heldRoles.Contains(role.Id) || role.Position == 0))
            {
                combined |= role.Permissions ?? DiscordPermissions.None;
            }
        }

        return combined;
    }

    /// <summary>
    /// Evaluates a member's Discord role IDs and permissions and persists the resulting designations to
    /// <see cref="IPlatformRoleRosterSync"/>.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="userId">The member's Discord user snowflake ID.</param>
    /// <param name="username">The member's Discord username.</param>
    /// <param name="memberRoleIds">The Discord role IDs held by the member.</param>
    /// <param name="memberPermissions">The effective Discord permission bitmask held by the member.</param>
    /// <param name="isGuildOwner">Whether the member is the guild owner.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The computed <see cref="PlatformUserDesignations"/> persisted to the roster.</returns>
    public async ValueTask<PlatformUserDesignations> SyncMemberDesignationsAsync(
        Guid workspaceId,
        string userId,
        string? username,
        IReadOnlyCollection<string>? memberRoleIds,
        DiscordPermissions memberPermissions,
        bool isGuildOwner = false,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(userId);

        DiscordRoleMappingConfig config = await this.GetConfigAsync(workspaceId, cancellationToken).ConfigureAwait(false);
        PlatformUserDesignations designations = MapToDesignations(config, memberRoleIds, memberPermissions, isGuildOwner);

        await this._rosterSync
            .UpsertRosterEntryAsync(
                workspaceId,
                _discordPlatformId,
                userId.Trim(),
                username,
                designations,
                cancellationToken)
            .ConfigureAwait(false);

        return designations;
    }

    /// <summary>
    /// Validates whether the bot can manage <paramref name="targetRoleId"/> in the guild hierarchy.
    /// </summary>
    /// <param name="guildRoles">All roles defined in the guild.</param>
    /// <param name="botRoleIds">Role snowflake IDs held by the bot member.</param>
    /// <param name="targetRoleId">Target role snowflake ID to assign or remove.</param>
    /// <param name="botIsGuildOwner">Whether the bot is the guild owner.</param>
    /// <param name="botPermissions">Combined permissions held by the bot.</param>
    /// <returns><see langword="true"/> if the bot can safely manage <paramref name="targetRoleId"/>; otherwise, <see langword="false"/>.</returns>
    public static bool CanManageTargetRole(
        IReadOnlyList<DiscordRole> guildRoles,
        IReadOnlyCollection<string> botRoleIds,
        string targetRoleId,
        bool botIsGuildOwner = false,
        DiscordPermissions? botPermissions = null)
    {
        ArgumentNullException.ThrowIfNull(guildRoles);
        ArgumentNullException.ThrowIfNull(botRoleIds);
        ArgumentException.ThrowIfNullOrWhiteSpace(targetRoleId);

        DiscordRole? targetRole = guildRoles.FirstOrDefault(r => string.Equals(r.Id, targetRoleId.Trim(), StringComparison.Ordinal));
        if (targetRole is null || targetRole.Managed == true)
        {
            return false;
        }

        int botHighestPosition = DiscordRoleHierarchy.GetHighestRolePosition(guildRoles, botRoleIds);
        DiscordPermissions effectivePermissions = botPermissions ?? ComputeGuildPermissions(guildRoles, botRoleIds);
        bool hasManageRolesOrAdmin = DiscordRoleHierarchy.HasPermission(effectivePermissions, DiscordPermissions.ManageRoles);

        return DiscordRoleHierarchy.CanManageRole(
            botHighestPosition,
            targetRole.Position ?? 0,
            botIsGuildOwner,
            hasManageRolesOrAdmin);
    }

    #endregion Public Methods
}
