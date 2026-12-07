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

namespace StreamActions.Core.Polls;

/// <summary>
/// Built-in core plugin (<c>core.polls</c>) registering <c>!vote</c>, <c>!poll</c> / <c>!bot poll</c>,
/// and the <c>ui.polls.view</c> / <c>ui.polls.manage</c> permissions.
/// </summary>
/// <remarks>
/// <para>
/// Initializes a new instance of the <see cref="PollsPlugin"/> class.
/// </para>
/// </remarks>
/// <param name="voteHandler">Optional explicit <see cref="VoteCommandHandler"/>.</param>
/// <param name="pollHandler">Optional explicit <see cref="PollCommandHandler"/>.</param>
public sealed class PollsPlugin(
    VoteCommandHandler? voteHandler = null,
    PollCommandHandler? pollHandler = null) : IPlugin
{
    /// <summary>
    /// Permission key allowing viewing polls and poll results in the web panel.
    /// </summary>
    public const string UiPollsViewPermissionKey = "ui.polls.view";

    /// <summary>
    /// Permission key allowing creating, editing, opening, locking, unlocking, closing, resetting, and deleting polls.
    /// </summary>
    public const string UiPollsManagePermissionKey = "ui.polls.manage";

    /// <summary>
    /// Optional explicit <see cref="VoteCommandHandler"/> instance.
    /// </summary>
    private readonly VoteCommandHandler? _voteHandler = voteHandler;

    /// <summary>
    /// Optional explicit <see cref="PollCommandHandler"/> instance.
    /// </summary>
    private readonly PollCommandHandler? _pollHandler = pollHandler;

    /// <inheritdoc/>
    public string Id => "core.polls";

    /// <inheritdoc/>
    public string Name => "Polls";

    /// <inheritdoc/>
    public Version Version { get; } = new(1, 0, 0);

    /// <inheritdoc/>
    public ValueTask InitializeAsync(IPluginContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        cancellationToken.ThrowIfCancellationRequested();

        if (context.Services.GetService(typeof(IBuiltInCommandRegistry)) is IBuiltInCommandRegistry registry)
        {
            RegisterIfPresent(registry, this._voteHandler ?? context.Services.GetService(typeof(VoteCommandHandler)) as VoteCommandHandler);
            RegisterIfPresent(registry, this._pollHandler ?? context.Services.GetService(typeof(PollCommandHandler)) as PollCommandHandler);
        }

        if (context.Services.GetService(typeof(IPermissionRegistry)) is IPermissionRegistry permissionRegistry)
        {
            const PlatformUserDesignations broadcasterAndModerator =
                PlatformUserDesignations.Broadcaster | PlatformUserDesignations.Moderator;

            RegisterPermissionIfAbsent(
                permissionRegistry,
                new PermissionDescriptor(
                    UiPollsViewPermissionKey,
                    PermissionCategories.Ui,
                    "View Polls",
                    "Allows viewing workspace polls and option results in the web panel.",
                    DefaultAllowedDesignations: broadcasterAndModerator));

            RegisterPermissionIfAbsent(
                permissionRegistry,
                new PermissionDescriptor(
                    UiPollsManagePermissionKey,
                    PermissionCategories.Ui,
                    "Manage Polls",
                    "Allows creating, editing, opening, locking, unlocking, closing, resetting, and deleting workspace polls.",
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
