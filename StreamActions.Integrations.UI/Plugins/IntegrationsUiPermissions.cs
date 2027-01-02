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

namespace StreamActions.Integrations.UI.Plugins;

/// <summary>
/// Defines granular web panel permission keys and descriptors for external tips, commerce, charity, and social media integrations.
/// </summary>
public static class IntegrationsUiPermissions
{
    #region Private Constants

    /// <summary>
    /// Default designations allowed to view integration status and diagnostics in the web panel.
    /// </summary>
    private const PlatformUserDesignations _broadcasterAndModerator =
        PlatformUserDesignations.Broadcaster | PlatformUserDesignations.Moderator;

    #endregion Private Constants

    #region Public Constants

    /// <summary>
    /// Permission key allowing viewing external integration status, ledgers, and diagnostics in the web panel.
    /// </summary>
    public const string UiIntegrationsView = "ui.integrations.view";

    /// <summary>
    /// Permission key allowing configuring external integration providers, secrets, and preferences in the web panel.
    /// </summary>
    public const string UiIntegrationsManage = "ui.integrations.manage";

    /// <summary>
    /// Permission key allowing dispatching synthetic test events for external integration providers.
    /// </summary>
    public const string UiIntegrationsTestEvents = "ui.integrations.test_events";

    #endregion Public Constants

    #region Public Properties

    /// <summary>
    /// Gets all external integrations web UI <see cref="PermissionDescriptor"/> definitions.
    /// </summary>
    public static IReadOnlyList<PermissionDescriptor> Descriptors { get; } =
    [
        CreateDescriptor(
            UiIntegrationsView,
            "Integrations: View Status & Ledgers",
            "Allows viewing external tips, commerce, charity, and social media integration status, recent activity, and diagnostics in the web panel.",
            _broadcasterAndModerator),
        CreateDescriptor(
            UiIntegrationsManage,
            "Integrations: Manage Providers & Settings",
            "Allows enabling, disabling, and configuring external tipping, commerce, charity, and social media integration providers in the web panel.",
            PlatformUserDesignations.Broadcaster),
        CreateDescriptor(
            UiIntegrationsTestEvents,
            "Integrations: Send Test Events",
            "Allows emitting synthetic test events from external integration providers without affecting persisted ledgers or totals.",
            _broadcasterAndModerator),
    ];

    #endregion Public Properties

    #region Public Methods

    /// <summary>
    /// Registers all external integrations web UI permission descriptors in <paramref name="registry"/>.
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
    /// Creates a UI-category <see cref="PermissionDescriptor"/> with the specified default designation grants.
    /// </summary>
    /// <param name="key">The unique permission key.</param>
    /// <param name="displayName">The human-readable permission name.</param>
    /// <param name="description">The permission description.</param>
    /// <param name="defaultAllowedDesignations">The designations granted access by default.</param>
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
