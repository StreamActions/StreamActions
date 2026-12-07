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

namespace StreamActions.Core.Queues;

/// <summary>
/// Built-in core plugin (<c>core.queues</c>) registering <c>!queue</c> / <c>!bot queue</c>
/// and the <c>ui.queues.view</c> / <c>ui.queues.manage</c> permissions.
/// </summary>
/// <remarks>
/// <para>
/// Initializes a new instance of the <see cref="QueuesPlugin"/> class.
/// </para>
/// </remarks>
/// <param name="queueHandler">Optional explicit <see cref="QueueCommandHandler"/>.</param>
public sealed class QueuesPlugin(QueueCommandHandler? queueHandler = null) : IPlugin
{
    /// <summary>
    /// Permission key allowing viewing viewer queues in the web panel.
    /// </summary>
    public const string UiQueuesViewPermissionKey = "ui.queues.view";

    /// <summary>
    /// Permission key allowing creating, opening, locking, unlocking, closing, picking, and clearing viewer queues.
    /// </summary>
    public const string UiQueuesManagePermissionKey = "ui.queues.manage";

    /// <summary>
    /// Optional explicit <see cref="QueueCommandHandler"/> instance.
    /// </summary>
    private readonly QueueCommandHandler? _queueHandler = queueHandler;

    /// <inheritdoc/>
    public string Id => "core.queues";

    /// <inheritdoc/>
    public string Name => "Viewer Queues";

    /// <inheritdoc/>
    public Version Version { get; } = new(1, 0, 0);

    /// <inheritdoc/>
    public ValueTask InitializeAsync(IPluginContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        cancellationToken.ThrowIfCancellationRequested();

        if (context.Services.GetService(typeof(IBuiltInCommandRegistry)) is IBuiltInCommandRegistry registry)
        {
            RegisterIfPresent(registry, this._queueHandler ?? context.Services.GetService(typeof(QueueCommandHandler)) as QueueCommandHandler);
        }

        if (context.Services.GetService(typeof(IPermissionRegistry)) is IPermissionRegistry permissionRegistry)
        {
            const PlatformUserDesignations broadcasterAndModerator =
                PlatformUserDesignations.Broadcaster | PlatformUserDesignations.Moderator;

            RegisterPermissionIfAbsent(
                permissionRegistry,
                new PermissionDescriptor(
                    UiQueuesViewPermissionKey,
                    PermissionCategories.Ui,
                    "View Viewer Queues",
                    "Allows viewing viewer queues and waiting lists in the web panel.",
                    DefaultAllowedDesignations: broadcasterAndModerator));

            RegisterPermissionIfAbsent(
                permissionRegistry,
                new PermissionDescriptor(
                    UiQueuesManagePermissionKey,
                    PermissionCategories.Ui,
                    "Manage Viewer Queues",
                    "Allows creating, opening, locking, unlocking, closing, picking, and clearing viewer queues.",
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
