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

namespace StreamActions.Discord.UI.Plugins;

/// <summary>
/// Defines granular web panel permission keys and descriptors for Discord management pages, dashboard widgets,
/// and command or Action Block authoring permissions.
/// </summary>
public static class DiscordUiPermissions
{
    #region Private Constants

    /// <summary>
    /// Default designations allowed for Discord web UI views and standard management.
    /// </summary>
    private const PlatformUserDesignations _broadcasterAndModerator =
        PlatformUserDesignations.Broadcaster | PlatformUserDesignations.Moderator;

    #endregion Private Constants

    #region Public Constants

    /// <summary>
    /// Permission key allowing viewing Discord guild status, roles, commands, moderation, and add-on sync settings.
    /// </summary>
    public const string UiDiscordView = "ui.discord.view";

    /// <summary>
    /// Permission key allowing managing Discord guild configuration, slash commands, role panels, moderation, and add-on sync settings.
    /// </summary>
    public const string UiDiscordManage = "ui.discord.manage";

    /// <summary>
    /// Permission key allowing authoring or editing command actions and Action Blocks that perform Discord moderation.
    /// </summary>
    public const string UiCommandsActionsDiscordModeration = "ui.commands.actions.discord_moderation";

    /// <summary>
    /// Permission key allowing authoring or editing command actions and Action Blocks that manage Discord channels or webhooks.
    /// </summary>
    public const string UiCommandsActionsDiscordGuildManage = "ui.commands.actions.discord_guild_manage";

    #endregion Public Constants

    #region Public Properties

    /// <summary>
    /// Gets all Discord web UI <see cref="PermissionDescriptor"/> definitions.
    /// </summary>
    public static IReadOnlyList<PermissionDescriptor> Descriptors { get; } =
    [
        CreateDescriptor(
            UiDiscordView,
            "Discord: View Server & Integration",
            "Allows viewing Discord bot status, guild roles, slash commands, moderation rules, and add-on sync configuration in the web panel.",
            _broadcasterAndModerator),
        CreateDescriptor(
            UiDiscordManage,
            "Discord: Manage Server & Integration",
            "Allows configuring Discord guild onboarding, slash commands, role panels, moderation rules, and add-on sync settings in the web panel.",
            _broadcasterAndModerator),
        CreateDescriptor(
            UiCommandsActionsDiscordModeration,
            "Manage Discord Moderation Actions",
            "Allows creating or editing command actions that time out, kick, ban, unban, purge, or slowmode Discord members and channels.",
            PlatformUserDesignations.Broadcaster),
        CreateDescriptor(
            UiCommandsActionsDiscordGuildManage,
            "Manage Discord Guild Actions",
            "Allows creating or editing command actions that modify Discord channels or execute guild-scoped webhooks.",
            PlatformUserDesignations.Broadcaster),
    ];

    #endregion Public Properties

    #region Public Methods

    /// <summary>
    /// Registers all Discord web UI permission descriptors in <paramref name="registry"/>.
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
    /// Creates a UI-category <see cref="PermissionDescriptor"/> with the specified default designations.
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
            Category: PermissionCategories.Ui,
            DisplayName: displayName,
            Description: description,
            IsGloballyGated: false,
            IsDangerousGlobalFeature: false,
            DefaultAllowedDesignations: defaultAllowedDesignations,
            DefaultState: PermissionState.Inherit);

    #endregion Private Methods
}
