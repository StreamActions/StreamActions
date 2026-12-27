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

using StreamActions.Abstractions.Permissions;
using StreamActions.Abstractions.Platforms;

namespace StreamActions.Discord.UI.Actions;

/// <summary>
/// Defines granular permission keys and descriptors for Discord Action Blocks and privileged slash-command redirects.
/// </summary>
public static class DiscordActionPermissions
{
    #region Private Constants

    /// <summary>
    /// Default designations allowed for standard broadcaster and moderator Discord operations.
    /// </summary>
    private const PlatformUserDesignations _broadcasterAndModerator =
        PlatformUserDesignations.Broadcaster | PlatformUserDesignations.Moderator;

    #endregion Private Constants

    #region Public Constants

    /// <summary>
    /// Permission key for sending rich embeds to Discord channels.
    /// </summary>
    public const string SendEmbed = "action.discord.send_embed";

    /// <summary>
    /// Permission key for replying to or updating Discord interaction responses.
    /// </summary>
    public const string ReplyInteraction = "action.discord.reply_interaction";

    /// <summary>
    /// Permission key for timing out Discord guild members.
    /// </summary>
    public const string Timeout = "action.discord.timeout";

    /// <summary>
    /// Permission key for kicking Discord guild members.
    /// </summary>
    public const string Kick = "action.discord.kick";

    /// <summary>
    /// Permission key for banning Discord guild members.
    /// </summary>
    public const string Ban = "action.discord.ban";

    /// <summary>
    /// Permission key for unbanning Discord guild members.
    /// </summary>
    public const string Unban = "action.discord.unban";

    /// <summary>
    /// Permission key for bulk-deleting messages in Discord channels.
    /// </summary>
    public const string Purge = "action.discord.purge";

    /// <summary>
    /// Permission key for setting slowmode on Discord channels.
    /// </summary>
    public const string Slowmode = "action.discord.slowmode";

    /// <summary>
    /// Permission key for modifying Discord channel settings.
    /// </summary>
    public const string ManageChannel = "action.discord.manage_channel";

    /// <summary>
    /// Permission key for assigning roles to Discord guild members.
    /// </summary>
    public const string AddRole = "action.discord.add_role";

    /// <summary>
    /// Permission key for removing roles from Discord guild members.
    /// </summary>
    public const string RemoveRole = "action.discord.remove_role";

    /// <summary>
    /// Permission key for temporarily assigning roles to Discord guild members.
    /// </summary>
    public const string TempRole = "action.discord.temp_role";

    /// <summary>
    /// Permission key for sending messages via guild-scoped Discord webhooks.
    /// </summary>
    public const string WebhookSend = "action.discord.webhook_send";

    #endregion Public Constants

    #region Public Properties

    /// <summary>
    /// Gets all Discord Action Block <see cref="PermissionDescriptor"/> definitions.
    /// </summary>
    public static IReadOnlyList<PermissionDescriptor> Descriptors { get; } =
    [
        CreateDescriptor(SendEmbed, "Discord: Send Embed", "Allows sending rich embed messages to Discord channels.", _broadcasterAndModerator),
        CreateDescriptor(ReplyInteraction, "Discord: Reply to Interaction", "Allows sending or editing Discord slash command and component interaction responses.", _broadcasterAndModerator),
        CreateDescriptor(Timeout, "Discord: Timeout Member", "Allows temporarily timing out Discord guild members.", _broadcasterAndModerator),
        CreateDescriptor(Kick, "Discord: Kick Member", "Allows kicking members from a Discord guild.", _broadcasterAndModerator),
        CreateDescriptor(Ban, "Discord: Ban Member", "Allows banning members from a Discord guild.", _broadcasterAndModerator),
        CreateDescriptor(Unban, "Discord: Unban Member", "Allows removing bans for users in a Discord guild.", _broadcasterAndModerator),
        CreateDescriptor(Purge, "Discord: Purge Messages", "Allows bulk-deleting messages in a Discord channel.", _broadcasterAndModerator),
        CreateDescriptor(Slowmode, "Discord: Set Channel Slowmode", "Allows configuring slowmode intervals in Discord channels.", _broadcasterAndModerator),
        CreateDescriptor(ManageChannel, "Discord: Manage Channel", "Allows modifying Discord channel name, topic, or slowmode settings.", PlatformUserDesignations.Broadcaster),
        CreateDescriptor(AddRole, "Discord: Add Member Role", "Allows assigning guild roles to Discord members.", _broadcasterAndModerator),
        CreateDescriptor(RemoveRole, "Discord: Remove Member Role", "Allows removing guild roles from Discord members.", _broadcasterAndModerator),
        CreateDescriptor(TempRole, "Discord: Temporary Role", "Allows temporarily assigning guild roles with automatic expiration.", _broadcasterAndModerator),
        CreateDescriptor(WebhookSend, "Discord: Send Webhook Message", "Allows posting messages through validated guild-scoped Discord webhooks.", _broadcasterAndModerator),
    ];

    #endregion Public Properties

    #region Public Methods

    /// <summary>
    /// Registers all Discord Action Block permission descriptors in <paramref name="registry"/>.
    /// </summary>
    /// <param name="registry">The target <see cref="IPermissionRegistry"/>.</param>
    /// <exception cref="ArgumentNullException"><paramref name="registry"/> is <see langword="null"/>.</exception>
    public static void RegisterPermissions(IPermissionRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(registry);

        foreach (PermissionDescriptor descriptor in Descriptors)
        {
            registry.Register(descriptor);
        }
    }

    #endregion Public Methods

    #region Private Methods

    /// <summary>
    /// Creates an action-category <see cref="PermissionDescriptor"/> with the specified metadata and default designations.
    /// </summary>
    /// <param name="key">The permission key.</param>
    /// <param name="displayName">The human-readable display name.</param>
    /// <param name="description">The permission description.</param>
    /// <param name="defaultAllowedDesignations">The default allowed platform designations.</param>
    /// <returns>The constructed <see cref="PermissionDescriptor"/>.</returns>
    private static PermissionDescriptor CreateDescriptor(
        string key,
        string displayName,
        string description,
        PlatformUserDesignations defaultAllowedDesignations) =>
        new(
            Key: key,
            Category: PermissionCategories.Actions,
            DisplayName: displayName,
            Description: description,
            IsGloballyGated: false,
            IsDangerousGlobalFeature: false,
            DefaultAllowedDesignations: defaultAllowedDesignations,
            DefaultState: PermissionState.Inherit);

    #endregion Private Methods
}
