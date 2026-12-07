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

namespace StreamActions.Core.Raffles;

/// <summary>
/// Built-in core plugin (<c>core.raffles</c>) registering <c>!raffle</c> / <c>!bot raffle</c>,
/// <c>!ticket</c> / <c>!bot ticket</c>, and the <c>ui.raffles.view</c> / <c>ui.raffles.manage</c> permissions.
/// </summary>
/// <remarks>
/// <para>
/// Initializes a new instance of the <see cref="RafflesPlugin"/> class.
/// </para>
/// </remarks>
/// <param name="raffleHandler">Optional explicit <see cref="RaffleCommandHandler"/>.</param>
/// <param name="ticketHandler">Optional explicit <see cref="TicketCommandHandler"/>.</param>
public sealed class RafflesPlugin(
    RaffleCommandHandler? raffleHandler = null,
    TicketCommandHandler? ticketHandler = null) : IPlugin
{
    /// <summary>
    /// Permission key allowing viewing raffles, entrants, and winner chat catch feeds in the web panel.
    /// </summary>
    public const string UiRafflesViewPermissionKey = "ui.raffles.view";

    /// <summary>
    /// Permission key allowing creating, editing, opening, locking, unlocking, drawing, rerolling, canceling, closing, and deleting raffles.
    /// </summary>
    public const string UiRafflesManagePermissionKey = "ui.raffles.manage";

    /// <summary>
    /// Optional explicit <see cref="RaffleCommandHandler"/> instance.
    /// </summary>
    private readonly RaffleCommandHandler? _raffleHandler = raffleHandler;

    /// <summary>
    /// Optional explicit <see cref="TicketCommandHandler"/> instance.
    /// </summary>
    private readonly TicketCommandHandler? _ticketHandler = ticketHandler;

    /// <inheritdoc/>
    public string Id => "core.raffles";

    /// <inheritdoc/>
    public string Name => "Raffles";

    /// <inheritdoc/>
    public Version Version { get; } = new(1, 0, 0);

    /// <inheritdoc/>
    public ValueTask InitializeAsync(IPluginContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        cancellationToken.ThrowIfCancellationRequested();

        if (context.Services.GetService(typeof(IBuiltInCommandRegistry)) is IBuiltInCommandRegistry registry)
        {
            RegisterIfPresent(registry, this._raffleHandler ?? context.Services.GetService(typeof(RaffleCommandHandler)) as RaffleCommandHandler);
            RegisterIfPresent(registry, this._ticketHandler ?? context.Services.GetService(typeof(TicketCommandHandler)) as TicketCommandHandler);
        }

        if (context.Services.GetService(typeof(IPermissionRegistry)) is IPermissionRegistry permissionRegistry)
        {
            const PlatformUserDesignations broadcasterAndModerator =
                PlatformUserDesignations.Broadcaster | PlatformUserDesignations.Moderator;

            RegisterPermissionIfAbsent(
                permissionRegistry,
                new PermissionDescriptor(
                    UiRafflesViewPermissionKey,
                    PermissionCategories.Ui,
                    "View Raffles",
                    "Allows viewing workspace raffles, ticket entrants, and winner feeds in the web panel.",
                    DefaultAllowedDesignations: broadcasterAndModerator));

            RegisterPermissionIfAbsent(
                permissionRegistry,
                new PermissionDescriptor(
                    UiRafflesManagePermissionKey,
                    PermissionCategories.Ui,
                    "Manage Raffles",
                    "Allows creating, editing, opening, locking, unlocking, drawing, rerolling, canceling, closing, and deleting workspace raffles.",
                    DefaultAllowedDesignations: broadcasterAndModerator));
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

