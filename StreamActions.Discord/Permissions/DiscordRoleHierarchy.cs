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

using StreamActions.Common.Attributes;
using StreamActions.Discord.Models;

namespace StreamActions.Discord.Permissions;

/// <summary>
/// Evaluates Discord guild role hierarchy and permission bitmask checks for role management and member moderation.
/// </summary>
[DocParser("Discord Permissions", 285, "https://docs.discord.com/developers/topics/permissions", "discord/DiscordParser")]
public static class DiscordRoleHierarchy
{
    #region Public Methods

    /// <summary>
    /// Determines whether an actor with <paramref name="actorHighestRolePosition"/> can manage a target role at <paramref name="targetRolePosition"/>.
    /// </summary>
    /// <param name="actorHighestRolePosition">The position of the actor's highest assigned role.</param>
    /// <param name="targetRolePosition">The position of the target role being modified, assigned, or removed.</param>
    /// <param name="isGuildOwner">Whether the actor is the guild owner, who bypasses role hierarchy checks.</param>
    /// <param name="hasManageRolesOrAdmin">Whether the actor holds <see cref="DiscordPermissions.ManageRoles"/> or <see cref="DiscordPermissions.Administrator"/>.</param>
    /// <returns><see langword="true"/> if the actor can manage the target role; otherwise, <see langword="false"/>.</returns>
    public static bool CanManageRole(
        int actorHighestRolePosition,
        int targetRolePosition,
        bool isGuildOwner = false,
        bool hasManageRolesOrAdmin = true)
    {
        if (isGuildOwner)
        {
            return true;
        }

        if (!hasManageRolesOrAdmin)
        {
            return false;
        }

        return actorHighestRolePosition > targetRolePosition;
    }

    /// <summary>
    /// Determines whether an actor whose highest role is <paramref name="actorHighestRole"/> can manage <paramref name="targetRole"/>.
    /// </summary>
    /// <param name="actorHighestRole">The actor's highest role in the guild.</param>
    /// <param name="targetRole">The target role to manage.</param>
    /// <param name="isGuildOwner">Whether the actor is the guild owner.</param>
    /// <param name="hasManageRolesOrAdmin">Whether the actor holds <see cref="DiscordPermissions.ManageRoles"/> or <see cref="DiscordPermissions.Administrator"/>.</param>
    /// <returns><see langword="true"/> if the actor can manage <paramref name="targetRole"/>; otherwise, <see langword="false"/>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="actorHighestRole"/> or <paramref name="targetRole"/> is <see langword="null"/>.</exception>
    public static bool CanManageRole(
        DiscordRole actorHighestRole,
        DiscordRole targetRole,
        bool isGuildOwner = false,
        bool hasManageRolesOrAdmin = true)
    {
        ArgumentNullException.ThrowIfNull(actorHighestRole);
        ArgumentNullException.ThrowIfNull(targetRole);

        int actorPosition = actorHighestRole.Position ?? 0;
        int targetPosition = targetRole.Position ?? 0;
        return CanManageRole(actorPosition, targetPosition, isGuildOwner, hasManageRolesOrAdmin);
    }

    /// <summary>
    /// Determines whether an actor can moderate (kick, ban, or time out) a target member based on role hierarchy and guild ownership.
    /// </summary>
    /// <param name="actorHighestRolePosition">The position of the actor's highest role.</param>
    /// <param name="targetHighestRolePosition">The position of the target member's highest role.</param>
    /// <param name="actorIsGuildOwner">Whether the actor is the guild owner.</param>
    /// <param name="targetIsGuildOwner">Whether the target member is the guild owner.</param>
    /// <returns><see langword="true"/> if the actor outranks the target and the target is not the guild owner; otherwise, <see langword="false"/>.</returns>
    public static bool CanModerateMember(
        int actorHighestRolePosition,
        int targetHighestRolePosition,
        bool actorIsGuildOwner = false,
        bool targetIsGuildOwner = false)
    {
        if (targetIsGuildOwner)
        {
            return false;
        }

        if (actorIsGuildOwner)
        {
            return true;
        }

        return actorHighestRolePosition > targetHighestRolePosition;
    }

    /// <summary>
    /// Computes the highest role position held by a member given the guild's role list and the member's assigned role IDs.
    /// </summary>
    /// <param name="guildRoles">All roles defined in the guild.</param>
    /// <param name="memberRoleIds">The role snowflake IDs assigned to the member.</param>
    /// <returns>The highest role position, or <c>0</c> if no matching roles are found.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="guildRoles"/> or <paramref name="memberRoleIds"/> is <see langword="null"/>.</exception>
    public static int GetHighestRolePosition(IEnumerable<DiscordRole> guildRoles, IEnumerable<string> memberRoleIds)
    {
        ArgumentNullException.ThrowIfNull(guildRoles);
        ArgumentNullException.ThrowIfNull(memberRoleIds);

        HashSet<string> assigned = new(memberRoleIds, StringComparer.Ordinal);
        int highest = 0;

        foreach (DiscordRole role in guildRoles)
        {
            if (role.Id is not null && assigned.Contains(role.Id) && (role.Position ?? 0) > highest)
            {
                highest = role.Position ?? 0;
            }
        }

        return highest;
    }

    /// <summary>
    /// Determines whether <paramref name="granted"/> satisfies all flags in <paramref name="required"/>, honoring <see cref="DiscordPermissions.Administrator"/>.
    /// </summary>
    /// <param name="granted">The permission bitmask granted to the user or bot.</param>
    /// <param name="required">The required permission flags.</param>
    /// <returns><see langword="true"/> if authorized; otherwise, <see langword="false"/>.</returns>
    public static bool HasPermission(DiscordPermissions granted, DiscordPermissions required)
    {
        if ((granted & DiscordPermissions.Administrator) != 0)
        {
            return true;
        }

        return (granted & required) == required;
    }

    #endregion Public Methods
}
