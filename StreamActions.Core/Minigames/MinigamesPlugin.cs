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

namespace StreamActions.Core.Minigames;

/// <summary>
/// Built-in core plugin (<c>core.minigames</c>) registering <c>!roll</c>, <c>!slot</c>, <c>!roulette</c>,
/// <c>!8ball</c>, <c>!adventure</c>, and the <c>ui.minigames.manage</c> permission.
/// </summary>
/// <remarks>
/// <para>
/// Initializes a new instance of the <see cref="MinigamesPlugin"/> class.
/// </para>
/// </remarks>
/// <param name="rollHandler">Optional explicit <see cref="RollCommandHandler"/>.</param>
/// <param name="slotHandler">Optional explicit <see cref="SlotCommandHandler"/>.</param>
/// <param name="rouletteHandler">Optional explicit <see cref="RouletteCommandHandler"/>.</param>
/// <param name="eightBallHandler">Optional explicit <see cref="EightBallCommandHandler"/>.</param>
/// <param name="adventureHandler">Optional explicit <see cref="AdventureCommandHandler"/>.</param>
public sealed class MinigamesPlugin(
    RollCommandHandler? rollHandler = null,
    SlotCommandHandler? slotHandler = null,
    RouletteCommandHandler? rouletteHandler = null,
    EightBallCommandHandler? eightBallHandler = null,
    AdventureCommandHandler? adventureHandler = null) : IPlugin
{
    /// <summary>
    /// Permission key allowing managing workspace chat minigame settings.
    /// </summary>
    public const string UiMinigamesManagePermissionKey = "ui.minigames.manage";

    /// <summary>
    /// Optional explicit <see cref="RollCommandHandler"/> instance.
    /// </summary>
    private readonly RollCommandHandler? _rollHandler = rollHandler;

    /// <summary>
    /// Optional explicit <see cref="SlotCommandHandler"/> instance.
    /// </summary>
    private readonly SlotCommandHandler? _slotHandler = slotHandler;

    /// <summary>
    /// Optional explicit <see cref="RouletteCommandHandler"/> instance.
    /// </summary>
    private readonly RouletteCommandHandler? _rouletteHandler = rouletteHandler;

    /// <summary>
    /// Optional explicit <see cref="EightBallCommandHandler"/> instance.
    /// </summary>
    private readonly EightBallCommandHandler? _eightBallHandler = eightBallHandler;

    /// <summary>
    /// Optional explicit <see cref="AdventureCommandHandler"/> instance.
    /// </summary>
    private readonly AdventureCommandHandler? _adventureHandler = adventureHandler;

    /// <inheritdoc/>
    public string Id => "core.minigames";

    /// <inheritdoc/>
    public string Name => "Minigames";

    /// <inheritdoc/>
    public Version Version { get; } = new(1, 0, 0);

    /// <inheritdoc/>
    public ValueTask InitializeAsync(IPluginContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        cancellationToken.ThrowIfCancellationRequested();

        if (context.Services.GetService(typeof(IBuiltInCommandRegistry)) is IBuiltInCommandRegistry registry)
        {
            RegisterIfPresent(registry, this._rollHandler ?? context.Services.GetService(typeof(RollCommandHandler)) as RollCommandHandler);
            RegisterIfPresent(registry, this._slotHandler ?? context.Services.GetService(typeof(SlotCommandHandler)) as SlotCommandHandler);
            RegisterIfPresent(registry, this._rouletteHandler ?? context.Services.GetService(typeof(RouletteCommandHandler)) as RouletteCommandHandler);
            RegisterIfPresent(registry, this._eightBallHandler ?? context.Services.GetService(typeof(EightBallCommandHandler)) as EightBallCommandHandler);
            RegisterIfPresent(registry, this._adventureHandler ?? context.Services.GetService(typeof(AdventureCommandHandler)) as AdventureCommandHandler);
        }

        if (context.Services.GetService(typeof(IPermissionRegistry)) is IPermissionRegistry permissionRegistry
            && permissionRegistry.GetByKey(UiMinigamesManagePermissionKey) is null)
        {
            const PlatformUserDesignations broadcasterAndModerator =
                PlatformUserDesignations.Broadcaster | PlatformUserDesignations.Moderator;

            permissionRegistry.Register(new PermissionDescriptor(
                UiMinigamesManagePermissionKey,
                PermissionCategories.Ui,
                "Manage Minigames",
                "Allows configuring workspace chat minigames (!roll, !slot, !roulette, !8ball, !adventure).",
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
    /// <param name="handler">The handler to register.</param>
    private static void RegisterIfPresent(IBuiltInCommandRegistry registry, IBuiltInCommandHandler? handler)
    {
        if (handler is not null && registry.ResolveByCommandId(handler.CommandId) is null)
        {
            registry.Register(handler);
        }
    }
}

