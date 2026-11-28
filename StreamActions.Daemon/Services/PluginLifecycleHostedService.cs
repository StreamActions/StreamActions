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

namespace StreamActions.Daemon.Services;

/// <summary>
/// Hosted service that initializes all registered plugins via <see cref="IPluginManager.InitializeAllAsync"/> during host startup.
/// </summary>
/// <remarks>
/// <para>
/// Shutdown is coordinated by <see cref="GracefulShutdownLifecycleService"/> during phase 2/3 of the graceful shutdown pipeline,
/// so <see cref="StopAsync"/> intentionally completes without duplicating plugin shutdown calls.
/// </para>
/// </remarks>
internal sealed partial class PluginLifecycleHostedService : IHostedService
{
    /// <summary>
    /// The plugin manager managing registered plugin lifecycles.
    /// </summary>
    private readonly IPluginManager _pluginManager;

    /// <summary>
    /// Logger instance for plugin lifecycle host diagnostics.
    /// </summary>
    private readonly ILogger<PluginLifecycleHostedService> _logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="PluginLifecycleHostedService"/> class.
    /// </summary>
    /// <param name="pluginManager">The plugin manager.</param>
    /// <param name="logger">The logger instance.</param>
    public PluginLifecycleHostedService(
        IPluginManager pluginManager,
        ILogger<PluginLifecycleHostedService> logger)
    {
        ArgumentNullException.ThrowIfNull(pluginManager);
        ArgumentNullException.ThrowIfNull(logger);

        this._pluginManager = pluginManager;
        this._logger = logger;
    }

    /// <inheritdoc/>
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        LogInitializingPlugins(this._logger, this._pluginManager.Plugins.Count);
        await this._pluginManager.InitializeAllAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc/>
    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    /// <summary>
    /// Logs the start of plugin initialization for registered plugins.
    /// </summary>
    /// <param name="logger">The logger instance.</param>
    /// <param name="pluginCount">The count of active plugins to initialize.</param>
    [LoggerMessage(Level = LogLevel.Information, Message = "Starting lifecycle initialization for {PluginCount} plugin(s).")]
    private static partial void LogInitializingPlugins(ILogger logger, int pluginCount);
}

