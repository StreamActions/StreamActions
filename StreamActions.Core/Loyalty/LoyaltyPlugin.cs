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

namespace StreamActions.Core.Loyalty;

/// <summary>
/// Built-in core plugin (<c>core.loyalty</c>) registering <c>!points</c>, <c>!redeem</c>, <c>!bot user</c>,
/// and loyalty store / viewer profile management permissions.
/// </summary>
/// <remarks>
/// <para>
/// Initializes a new instance of the <see cref="LoyaltyPlugin"/> class.
/// </para>
/// </remarks>
/// <param name="pointsHandler">Optional explicit <see cref="PointsCommandHandler"/>.</param>
/// <param name="redeemHandler">Optional explicit <see cref="RedeemCommandHandler"/>.</param>
/// <param name="userHandler">Optional explicit <see cref="UserManagementCommandHandler"/>.</param>
public sealed class LoyaltyPlugin(
    PointsCommandHandler? pointsHandler = null,
    RedeemCommandHandler? redeemHandler = null,
    UserManagementCommandHandler? userHandler = null) : IPlugin
{
    /// <summary>
    /// Permission key allowing management of loyalty store items and redemptions in the web panel.
    /// </summary>
    public const string UiLoyaltyStoreManagePermissionKey = "ui.loyalty.store.manage";

    /// <summary>
    /// Permission key allowing merging cross-platform viewer profiles via <c>!bot user merge</c>.
    /// </summary>
    public const string CommandUserMergePermissionKey = "command.user.merge";

    /// <summary>
    /// Permission key allowing permanently erasing viewer data via <c>!bot user erase</c>.
    /// </summary>
    public const string CommandUserErasePermissionKey = "command.user.erase";

    /// <summary>
    /// Optional explicit <see cref="PointsCommandHandler"/> instance.
    /// </summary>
    private readonly PointsCommandHandler? _pointsHandler = pointsHandler;

    /// <summary>
    /// Optional explicit <see cref="RedeemCommandHandler"/> instance.
    /// </summary>
    private readonly RedeemCommandHandler? _redeemHandler = redeemHandler;

    /// <summary>
    /// Optional explicit <see cref="UserManagementCommandHandler"/> instance.
    /// </summary>
    private readonly UserManagementCommandHandler? _userHandler = userHandler;

    /// <inheritdoc/>
    public string Id => "core.loyalty";

    /// <inheritdoc/>
    public string Name => "Loyalty & Viewer Profiles";

    /// <inheritdoc/>
    public Version Version { get; } = new(1, 0, 0);

    /// <inheritdoc/>
    public ValueTask InitializeAsync(IPluginContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        cancellationToken.ThrowIfCancellationRequested();

        if (context.Services.GetService(typeof(IBuiltInCommandRegistry)) is IBuiltInCommandRegistry registry)
        {
            RegisterIfPresent(registry, this._pointsHandler ?? context.Services.GetService(typeof(PointsCommandHandler)) as PointsCommandHandler);
            RegisterIfPresent(registry, this._redeemHandler ?? context.Services.GetService(typeof(RedeemCommandHandler)) as RedeemCommandHandler);
            RegisterIfPresent(registry, this._userHandler ?? context.Services.GetService(typeof(UserManagementCommandHandler)) as UserManagementCommandHandler);
        }

        if (context.Services.GetService(typeof(IPermissionRegistry)) is IPermissionRegistry permissionRegistry)
        {
            const PlatformUserDesignations broadcasterAndModerator =
                PlatformUserDesignations.Broadcaster | PlatformUserDesignations.Moderator;

            RegisterPermissionIfAbsent(
                permissionRegistry,
                new PermissionDescriptor(
                    UiLoyaltyStoreManagePermissionKey,
                    PermissionCategories.Ui,
                    "Manage Loyalty Store",
                    "Allows creating, editing, deleting, and moderating loyalty store items and redemptions.",
                    DefaultAllowedDesignations: broadcasterAndModerator));

            RegisterPermissionIfAbsent(
                permissionRegistry,
                new PermissionDescriptor(
                    CommandUserMergePermissionKey,
                    PermissionCategories.Actions,
                    "Merge Viewer Profiles",
                    "Allows merging cross-platform viewer loyalty profiles and permissions.",
                    DefaultAllowedDesignations: broadcasterAndModerator));

            RegisterPermissionIfAbsent(
                permissionRegistry,
                new PermissionDescriptor(
                    CommandUserErasePermissionKey,
                    PermissionCategories.Actions,
                    "Erase Viewer Data",
                    "Allows permanently erasing all stored workspace data for a viewer.",
                    DefaultAllowedDesignations: PlatformUserDesignations.Broadcaster));
        }

        return ValueTask.CompletedTask;
    }

    /// <inheritdoc/>
    public ValueTask ShutdownAsync(CancellationToken cancellationToken = default) =>
        ValueTask.CompletedTask;

    /// <summary>
    /// Registers a built-in command handler when non-null and not already present in <paramref name="registry"/>.
    /// </summary>
    /// <param name="registry">The target built-in command registry.</param>
    /// <param name="handler">The handler to register, if available.</param>
    private static void RegisterIfPresent(IBuiltInCommandRegistry registry, IBuiltInCommandHandler? handler)
    {
        if (handler is not null && registry.ResolveByCommandId(handler.CommandId) is null)
        {
            registry.Register(handler);
        }
    }

    /// <summary>
    /// Registers a permission descriptor when not already registered in <paramref name="permissionRegistry"/>.
    /// </summary>
    /// <param name="permissionRegistry">The target permission registry.</param>
    /// <param name="descriptor">The descriptor to register.</param>
    private static void RegisterPermissionIfAbsent(IPermissionRegistry permissionRegistry, PermissionDescriptor descriptor)
    {
        if (permissionRegistry.GetByKey(descriptor.Key) is null)
        {
            permissionRegistry.Register(descriptor);
        }
    }
}
