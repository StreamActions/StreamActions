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

namespace StreamActions.Core.Betting;

/// <summary>
/// Built-in core plugin (<c>core.betting</c>) registering <c>!bet</c> / <c>!bot bet</c>
/// and the <c>ui.betting.view</c> / <c>ui.betting.manage</c> permissions.
/// </summary>
/// <remarks>
/// <para>
/// Initializes a new instance of the <see cref="BettingPlugin"/> class.
/// </para>
/// </remarks>
/// <param name="betHandler">Optional explicit <see cref="BetCommandHandler"/> instance.</param>
public sealed class BettingPlugin(BetCommandHandler? betHandler = null) : IPlugin
{
    /// <summary>
    /// Permission key allowing viewing betting pools, wagers, and payout ratios in the web panel.
    /// </summary>
    public const string UiBettingViewPermissionKey = "ui.betting.view";

    /// <summary>
    /// Permission key allowing opening, locking, resolving, and canceling/refunding betting pools.
    /// </summary>
    public const string UiBettingManagePermissionKey = "ui.betting.manage";

    /// <summary>
    /// Optional explicit <see cref="BetCommandHandler"/> instance.
    /// </summary>
    private readonly BetCommandHandler? _betHandler = betHandler;

    /// <inheritdoc/>
    public string Id => "core.betting";

    /// <inheritdoc/>
    public string Name => "Betting";

    /// <inheritdoc/>
    public Version Version { get; } = new(1, 0, 0);

    /// <inheritdoc/>
    public ValueTask InitializeAsync(IPluginContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        cancellationToken.ThrowIfCancellationRequested();

        if (context.Services.GetService(typeof(IBuiltInCommandRegistry)) is IBuiltInCommandRegistry registry)
        {
            BetCommandHandler? handler = this._betHandler ?? context.Services.GetService(typeof(BetCommandHandler)) as BetCommandHandler;
            if (handler is not null && registry.ResolveByCommandId(handler.CommandId) is null)
            {
                registry.Register(handler);
            }
        }

        if (context.Services.GetService(typeof(IPermissionRegistry)) is IPermissionRegistry permissionRegistry)
        {
            const PlatformUserDesignations broadcasterAndModerator =
                PlatformUserDesignations.Broadcaster | PlatformUserDesignations.Moderator;

            RegisterPermissionIfAbsent(
                permissionRegistry,
                new PermissionDescriptor(
                    UiBettingViewPermissionKey,
                    PermissionCategories.Ui,
                    "View Betting Pools",
                    "Allows viewing workspace betting pools, options, wagers, and payout ratios in the web panel.",
                    DefaultAllowedDesignations: broadcasterAndModerator));

            RegisterPermissionIfAbsent(
                permissionRegistry,
                new PermissionDescriptor(
                    UiBettingManagePermissionKey,
                    PermissionCategories.Ui,
                    "Manage Betting Pools",
                    "Allows opening, locking, resolving, and canceling/refunding workspace betting pools.",
                    DefaultAllowedDesignations: broadcasterAndModerator));
        }

        return ValueTask.CompletedTask;
    }

    /// <inheritdoc/>
    public ValueTask ShutdownAsync(CancellationToken cancellationToken = default) =>
        ValueTask.CompletedTask;

    /// <summary>
    /// Registers a permission descriptor when not already present in <paramref name="permissionRegistry"/>.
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

