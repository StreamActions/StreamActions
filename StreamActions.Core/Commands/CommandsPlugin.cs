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
namespace StreamActions.Core.Commands;

/// <summary>
/// Built-in core plugin (<c>core.commands</c>) providing custom command management (<c>!bot command</c>), group command listing (<c>!bot groupcmd</c>), lurk tracking (<c>!lurk</c>/<c>!unlurk</c>), and channel shoutouts (<c>!so</c>/<c>!shoutout</c>).
/// </summary>
/// <remarks>
/// <para>
/// Initializes a new instance of the <see cref="CommandsPlugin"/> class.
/// </para>
/// </remarks>
/// <param name="commandHandler">Optional <see cref="BotCommandSubCommandHandler"/> resolved from DI.</param>
/// <param name="groupCmdHandler">Optional <see cref="GroupCmdCommandHandler"/> resolved from DI.</param>
/// <param name="lurkHandler">Optional <see cref="LurkCommandHandler"/> resolved from DI.</param>
/// <param name="unlurkHandler">Optional <see cref="UnlurkCommandHandler"/> resolved from DI.</param>
/// <param name="shoutoutHandler">Optional <see cref="ShoutoutCommandHandler"/> resolved from DI.</param>
/// <param name="pluginHandler">Optional <see cref="BotPluginSubCommandHandler"/> resolved from DI.</param>
public sealed class CommandsPlugin(
    BotCommandSubCommandHandler? commandHandler = null,
    GroupCmdCommandHandler? groupCmdHandler = null,
    LurkCommandHandler? lurkHandler = null,
    UnlurkCommandHandler? unlurkHandler = null,
    ShoutoutCommandHandler? shoutoutHandler = null,
    BotPluginSubCommandHandler? pluginHandler = null) : IPlugin
{
    /// <summary>
    /// Optional explicit command management sub-command handler instance.
    /// </summary>
    private readonly BotCommandSubCommandHandler? _commandHandler = commandHandler;

    /// <summary>
    /// Optional explicit group command listing handler instance.
    /// </summary>
    private readonly GroupCmdCommandHandler? _groupCmdHandler = groupCmdHandler;

    /// <summary>
    /// Optional explicit lurk command handler instance.
    /// </summary>
    private readonly LurkCommandHandler? _lurkHandler = lurkHandler;

    /// <summary>
    /// Optional explicit unlurk command handler instance.
    /// </summary>
    private readonly UnlurkCommandHandler? _unlurkHandler = unlurkHandler;

    /// <summary>
    /// Optional explicit shoutout command handler instance.
    /// </summary>
    private readonly ShoutoutCommandHandler? _shoutoutHandler = shoutoutHandler;

    /// <summary>
    /// Optional explicit plugin management sub-command handler instance.
    /// </summary>
    private readonly BotPluginSubCommandHandler? _pluginHandler = pluginHandler;

    /// <inheritdoc/>
    public string Id => "core.commands";

    /// <inheritdoc/>
    public string Name => "Commands";

    /// <inheritdoc/>
    public Version Version { get; } = new(1, 0, 0);

    /// <inheritdoc/>
    public ValueTask InitializeAsync(IPluginContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        cancellationToken.ThrowIfCancellationRequested();

        if (context.Services.GetService(typeof(IBuiltInCommandRegistry)) is IBuiltInCommandRegistry registry)
        {
            RegisterIfPresent(registry, this._commandHandler ?? context.Services.GetService(typeof(BotCommandSubCommandHandler)) as BotCommandSubCommandHandler);
            RegisterIfPresent(registry, this._groupCmdHandler ?? context.Services.GetService(typeof(GroupCmdCommandHandler)) as GroupCmdCommandHandler);
            RegisterIfPresent(registry, this._lurkHandler ?? context.Services.GetService(typeof(LurkCommandHandler)) as LurkCommandHandler);
            RegisterIfPresent(registry, this._unlurkHandler ?? context.Services.GetService(typeof(UnlurkCommandHandler)) as UnlurkCommandHandler);
            RegisterIfPresent(registry, this._shoutoutHandler ?? context.Services.GetService(typeof(ShoutoutCommandHandler)) as ShoutoutCommandHandler);
            RegisterIfPresent(registry, this._pluginHandler ?? context.Services.GetService(typeof(BotPluginSubCommandHandler)) as BotPluginSubCommandHandler);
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
}
