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

namespace StreamActions.Core.Moderation;

/// <summary>
/// Built-in core plugin (<c>core.moderation</c>) registering <c>!bot permit</c>, <c>!bot filter</c>, <c>!bot forgive</c>, and <c>!bot lockdown</c>.
/// </summary>
/// <remarks>
/// <para>
/// Initializes a new instance of the <see cref="ModerationPlugin"/> class.
/// </para>
/// </remarks>
/// <param name="permitHandler">Optional explicit <see cref="PermitCommandHandler"/>.</param>
/// <param name="filterHandler">Optional explicit <see cref="FilterCommandHandler"/>.</param>
/// <param name="forgiveHandler">Optional explicit <see cref="ForgiveCommandHandler"/>.</param>
/// <param name="lockdownHandler">Optional explicit <see cref="LockdownCommandHandler"/>.</param>
public sealed class ModerationPlugin(
    PermitCommandHandler? permitHandler = null,
    FilterCommandHandler? filterHandler = null,
    ForgiveCommandHandler? forgiveHandler = null,
    LockdownCommandHandler? lockdownHandler = null) : IPlugin
{
    /// <summary>
    /// Optional explicit <see cref="PermitCommandHandler"/> instance.
    /// </summary>
    private readonly PermitCommandHandler? _permitHandler = permitHandler;

    /// <summary>
    /// Optional explicit <see cref="FilterCommandHandler"/> instance.
    /// </summary>
    private readonly FilterCommandHandler? _filterHandler = filterHandler;

    /// <summary>
    /// Optional explicit <see cref="ForgiveCommandHandler"/> instance.
    /// </summary>
    private readonly ForgiveCommandHandler? _forgiveHandler = forgiveHandler;

    /// <summary>
    /// Optional explicit <see cref="LockdownCommandHandler"/> instance.
    /// </summary>
    private readonly LockdownCommandHandler? _lockdownHandler = lockdownHandler;

    /// <inheritdoc />
    public string Id => "core.moderation";

    /// <inheritdoc />
    public string Name => "Moderation";

    /// <inheritdoc />
    public Version Version { get; } = new(1, 0, 0);

    /// <inheritdoc />
    public ValueTask InitializeAsync(IPluginContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        cancellationToken.ThrowIfCancellationRequested();

        if (context.Services.GetService(typeof(IBuiltInCommandRegistry)) is IBuiltInCommandRegistry registry)
        {
            RegisterIfPresent(registry, this._permitHandler ?? context.Services.GetService(typeof(PermitCommandHandler)) as PermitCommandHandler);
            RegisterIfPresent(registry, this._filterHandler ?? context.Services.GetService(typeof(FilterCommandHandler)) as FilterCommandHandler);
            RegisterIfPresent(registry, this._forgiveHandler ?? context.Services.GetService(typeof(ForgiveCommandHandler)) as ForgiveCommandHandler);
            RegisterIfPresent(registry, this._lockdownHandler ?? context.Services.GetService(typeof(LockdownCommandHandler)) as LockdownCommandHandler);
        }

        return ValueTask.CompletedTask;
    }

    /// <inheritdoc />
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
