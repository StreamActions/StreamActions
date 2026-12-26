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

using StreamActions.Core.Plugins;

namespace StreamActions.Daemon.Services;

/// <summary>
/// Coordinates graceful daemon shutdown via <see cref="IHostApplicationLifetime.StopApplication"/>
/// after a short flush delay so active UI or HTTP responses can complete cleanly.
/// </summary>
internal sealed partial class HostApplicationRestartCoordinator : IHostRestartCoordinator
{
    /// <summary>
    /// Default delay before invoking <see cref="IHostApplicationLifetime.StopApplication"/>.
    /// </summary>
    private static readonly TimeSpan _defaultFlushDelay = TimeSpan.FromMilliseconds(250);

    /// <summary>
    /// Host application lifetime used to initiate the 3-phase graceful shutdown sequence.
    /// </summary>
    private readonly IHostApplicationLifetime _lifetime;

    /// <summary>
    /// Logger for restart coordination diagnostics.
    /// </summary>
    private readonly ILogger<HostApplicationRestartCoordinator> _logger;

    /// <summary>
    /// Delay waited before invoking <see cref="IHostApplicationLifetime.StopApplication"/>.
    /// </summary>
    private readonly TimeSpan _flushDelay;

    /// <summary>
    /// Atomic flag (<c>0</c> = idle, <c>1</c> = restart requested) ensuring idempotent stop invocation.
    /// </summary>
    private int _restartRequested;

    /// <summary>
    /// Initializes a new instance of the <see cref="HostApplicationRestartCoordinator"/> class for dependency injection.
    /// </summary>
    /// <param name="lifetime">The host application lifetime.</param>
    /// <param name="logger">The logger instance.</param>
    [ActivatorUtilitiesConstructor]
    public HostApplicationRestartCoordinator(
        IHostApplicationLifetime lifetime,
        ILogger<HostApplicationRestartCoordinator> logger)
        : this(lifetime, logger, _defaultFlushDelay)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="HostApplicationRestartCoordinator"/> class with an explicit flush delay.
    /// </summary>
    /// <param name="lifetime">The host application lifetime.</param>
    /// <param name="logger">The logger instance.</param>
    /// <param name="flushDelay">The flush delay before stopping the host.</param>
    internal HostApplicationRestartCoordinator(
        IHostApplicationLifetime lifetime,
        ILogger<HostApplicationRestartCoordinator> logger,
        TimeSpan flushDelay)
    {
        ArgumentNullException.ThrowIfNull(lifetime);
        ArgumentNullException.ThrowIfNull(logger);
        ArgumentOutOfRangeException.ThrowIfLessThan(flushDelay, TimeSpan.Zero);

        this._lifetime = lifetime;
        this._logger = logger;
        this._flushDelay = flushDelay;
    }

    /// <inheritdoc/>
    public bool IsRestartRequested => Volatile.Read(ref this._restartRequested) != 0;

    /// <inheritdoc/>
    public ValueTask RequestGracefulRestartAsync(string reason, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);
        cancellationToken.ThrowIfCancellationRequested();

        if (Interlocked.Exchange(ref this._restartRequested, 1) == 0)
        {
            string trimmedReason = reason.Trim();
            LogRestartRequested(this._logger, trimmedReason);
            _ = this.TriggerStopAfterDelayAsync();
        }

        return ValueTask.CompletedTask;
    }

    /// <summary>
    /// Waits for the configured flush window and invokes <see cref="IHostApplicationLifetime.StopApplication"/>.
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the delayed stop trigger.</returns>
    private async Task TriggerStopAfterDelayAsync()
    {
        try
        {
            if (this._flushDelay > TimeSpan.Zero)
            {
                await Task.Delay(this._flushDelay, this._lifetime.ApplicationStopping).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
            return;
        }

        this._lifetime.StopApplication();
    }

    /// <summary>
    /// Logs a graceful daemon restart request.
    /// </summary>
    /// <param name="logger">The logger instance.</param>
    /// <param name="reason">The diagnostic restart reason.</param>
    [LoggerMessage(Level = LogLevel.Information, Message = "Graceful host restart requested: {Reason}")]
    private static partial void LogRestartRequested(ILogger logger, string reason);
}
