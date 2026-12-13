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

namespace StreamActions.Twitch.UI.Plugins;

/// <summary>
/// Defines granular web panel permission keys and descriptors for Twitch management pages and dashboard widgets.
/// </summary>
public static class TwitchUiPermissions
{
    #region Private Constants

    /// <summary>
    /// Default designations allowed for Twitch web UI views and channel management.
    /// </summary>
    private const PlatformUserDesignations _broadcasterAndModerator =
        PlatformUserDesignations.Broadcaster | PlatformUserDesignations.Moderator;

    #endregion Private Constants

    #region Public Constants

    /// <summary>
    /// Permission key allowing viewing Twitch EventSub connection and shard diagnostics.
    /// </summary>
    public const string UiTwitchEventSubView = "ui.twitch.eventsub.view";

    /// <summary>
    /// Permission key allowing viewing Twitch Channel Points custom rewards.
    /// </summary>
    public const string UiTwitchChannelPointsView = "ui.twitch.channel_points.view";

    /// <summary>
    /// Permission key allowing creating, updating, pausing, and deleting Twitch Channel Points custom rewards.
    /// </summary>
    public const string UiTwitchChannelPointsManage = "ui.twitch.channel_points.manage";

    /// <summary>
    /// Permission key allowing viewing Twitch Channel Points redemption queues.
    /// </summary>
    public const string UiTwitchRedemptionsView = "ui.twitch.redemptions.view";

    /// <summary>
    /// Permission key allowing fulfilling and refunding Twitch Channel Points redemptions.
    /// </summary>
    public const string UiTwitchRedemptionsManage = "ui.twitch.redemptions.manage";

    /// <summary>
    /// Permission key allowing viewing Twitch Channel Points predictions.
    /// </summary>
    public const string UiTwitchPredictionsView = "ui.twitch.predictions.view";

    /// <summary>
    /// Permission key allowing creating and locking Twitch Channel Points predictions.
    /// </summary>
    public const string UiTwitchPredictionsManage = "ui.twitch.predictions.manage";

    /// <summary>
    /// Permission key allowing resolving or canceling Twitch Channel Points predictions.
    /// </summary>
    public const string UiTwitchPredictionsResolve = "ui.twitch.predictions.resolve";

    /// <summary>
    /// Permission key allowing viewing Twitch native polls.
    /// </summary>
    public const string UiTwitchPollsView = "ui.twitch.polls.view";

    /// <summary>
    /// Permission key allowing creating, terminating, and archiving Twitch native polls.
    /// </summary>
    public const string UiTwitchPollsManage = "ui.twitch.polls.manage";

    #endregion Public Constants

    #region Public Properties

    /// <summary>
    /// Gets all Twitch web UI <see cref="PermissionDescriptor"/> definitions.
    /// </summary>
    public static IReadOnlyList<PermissionDescriptor> Descriptors { get; } =
    [
        CreateDescriptor(UiTwitchEventSubView, "Twitch: View EventSub Status", "Allows viewing Twitch EventSub WebSocket shards and connection status in the web panel."),
        CreateDescriptor(UiTwitchChannelPointsView, "Twitch: View Channel Points Rewards", "Allows viewing custom Channel Points rewards in the web panel."),
        CreateDescriptor(UiTwitchChannelPointsManage, "Twitch: Manage Channel Points Rewards", "Allows creating, editing, enabling, pausing, and deleting custom Channel Points rewards."),
        CreateDescriptor(UiTwitchRedemptionsView, "Twitch: View Redemption Queue", "Allows viewing Twitch Channel Points redemptions in the web panel."),
        CreateDescriptor(UiTwitchRedemptionsManage, "Twitch: Manage Redemptions", "Allows completing and refunding Twitch Channel Points redemptions in the web panel."),
        CreateDescriptor(UiTwitchPredictionsView, "Twitch: View Predictions", "Allows viewing Twitch Channel Points predictions in the web panel."),
        CreateDescriptor(UiTwitchPredictionsManage, "Twitch: Manage Predictions", "Allows creating and locking Twitch Channel Points predictions in the web panel."),
        CreateDescriptor(UiTwitchPredictionsResolve, "Twitch: Resolve Predictions", "Allows resolving winners or canceling and refunding Twitch Channel Points predictions."),
        CreateDescriptor(UiTwitchPollsView, "Twitch: View Native Polls", "Allows viewing Twitch native polls in the web panel."),
        CreateDescriptor(UiTwitchPollsManage, "Twitch: Manage Native Polls", "Allows creating, terminating, and archiving Twitch native polls in the web panel."),
    ];

    #endregion Public Properties

    #region Public Methods

    /// <summary>
    /// Registers all Twitch web UI permission descriptors in <paramref name="registry"/>.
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
