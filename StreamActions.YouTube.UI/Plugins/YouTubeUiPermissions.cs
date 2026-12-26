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

namespace StreamActions.YouTube.UI.Plugins;

/// <summary>
/// Defines granular web panel permission keys and descriptors for YouTube Live management pages and dashboard widgets.
/// </summary>
public static class YouTubeUiPermissions
{
    #region Private Constants

    /// <summary>
    /// Default designations allowed for YouTube web UI views and channel management.
    /// </summary>
    private const PlatformUserDesignations _broadcasterAndModerator =
        PlatformUserDesignations.Broadcaster | PlatformUserDesignations.Moderator;

    #endregion Private Constants

    #region Public Constants

    /// <summary>
    /// Permission key allowing viewing YouTube Live broadcast status, quota budget, chapters, and recent videos.
    /// </summary>
    public const string UiYouTubeView = "ui.youtube.view";

    /// <summary>
    /// Permission key allowing managing YouTube Live chapter markers and auto-append settings in the web panel.
    /// </summary>
    public const string UiYouTubeManage = "ui.youtube.manage";

    #endregion Public Constants

    #region Public Properties

    /// <summary>
    /// Gets all YouTube web UI <see cref="PermissionDescriptor"/> definitions.
    /// </summary>
    public static IReadOnlyList<PermissionDescriptor> Descriptors { get; } =
    [
        CreateDescriptor(UiYouTubeView, "YouTube: View Live & Chapters", "Allows viewing YouTube Live broadcast status, quota usage, VOD chapters, and latest videos in the web panel."),
        CreateDescriptor(UiYouTubeManage, "YouTube: Manage Live & Chapters", "Allows adding or clearing VOD chapter markers and toggling chapter auto-append on stream end in the web panel."),
    ];

    #endregion Public Properties

    #region Public Methods

    /// <summary>
    /// Registers all YouTube web UI permission descriptors in <paramref name="registry"/>.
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
    /// Creates a UI-category <see cref="PermissionDescriptor"/> with broadcaster and moderator default grants.
    /// </summary>
    /// <param name="key">The permission key.</param>
    /// <param name="displayName">The human-readable display name.</param>
    /// <param name="description">The permission description.</param>
    /// <returns>The constructed <see cref="PermissionDescriptor"/>.</returns>
    private static PermissionDescriptor CreateDescriptor(
        string key,
        string displayName,
        string description) =>
        new(
            Key: key,
            Category: PermissionCategories.Ui,
            DisplayName: displayName,
            Description: description,
            IsGloballyGated: false,
            IsDangerousGlobalFeature: false,
            DefaultAllowedDesignations: _broadcasterAndModerator,
            DefaultState: PermissionState.Inherit);

    #endregion Private Methods
}
